using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DriverSuite.Core.Install;
using DriverSuite.Core.Logging;
using DriverSuite.Windows.Drivers;
using DriverSuite.Windows.Platform;

namespace DriverSuite.Windows.Elevation;

/// <summary>
/// Berechtigungsstrategie: Die Anwendung läuft mit normalen Rechten. Nur privilegierte Vorgänge
/// (Treiberinstallation, Wiederherstellungspunkt) laufen in einem Hilfsprozess, der über den
/// regulären UAC-Dialog (Verb "runas") gestartet wird – einmal pro Installationsauftrag,
/// egal wie viele Treiber er enthält. Keine UAC-Umgehung.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ElevatedAgent
{
    public const string AgentArgument = "--agent";
    internal static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public static bool IsElevated
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>Startet einen Auftrag: direkt, falls bereits erhöht, sonst über einen erhöhten Hilfsprozess.</summary>
    public static async Task<InstallJobResult> RunJobAsync(InstallJob job, string jobFolder, string agentExecutable, AppLog log,
        global::DriverSuite.Core.Models.OsInfo os, IProgress<InstallProgressMessage>? progress, CancellationToken ct)
    {
        if (IsElevated)
        {
            log.Info(LogCategory.Elevation, "Prozess hat bereits Administratorrechte – Installation läuft direkt.");
            return await new DriverInstallExecutor(log, os).ExecuteAsync(job, progress, ct).ConfigureAwait(false);
        }

        Directory.CreateDirectory(jobFolder);
        var jobPath = Path.Combine(jobFolder, $"job_{job.JobId}.json");
        var resultPath = jobPath + ".result.json";
        await File.WriteAllTextAsync(jobPath, JsonSerializer.Serialize(job, Json), ct).ConfigureAwait(false);
        var pipeName = "DriverSuite_" + Guid.NewGuid().ToString("N");

        await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var psi = new ProcessStartInfo(agentExecutable)
        {
            UseShellExecute = true,
            Verb = "runas", // regulärer UAC-Dialog
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        psi.ArgumentList.Add(AgentArgument);
        psi.ArgumentList.Add("--job");
        psi.ArgumentList.Add(jobPath);
        psi.ArgumentList.Add("--pipe");
        psi.ArgumentList.Add(pipeName);

        Process? proc;
        try
        {
            log.Info(LogCategory.Elevation, "Fordere Administratorrechte über die Windows-Benutzerkontensteuerung an.");
            proc = Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            log.Warn(LogCategory.Elevation, "Administratorrechte wurden nicht erteilt. Es wurde nichts installiert.");
            return new InstallJobResult { JobId = job.JobId, FatalError = "Administratorrechte wurden nicht erteilt (UAC abgelehnt). Es wurde nichts verändert." };
        }
        if (proc is null) return new InstallJobResult { JobId = job.JobId, FatalError = "Hilfsprozess konnte nicht gestartet werden." };

        using (proc)
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var exitTask = proc.WaitForExitAsync(CancellationToken.None);
            var connectTask = pipe.WaitForConnectionAsync(connectCts.Token);
            if (await Task.WhenAny(connectTask, exitTask).ConfigureAwait(false) == connectTask && connectTask.IsCompletedSuccessfully)
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
                using var reg = ct.Register(() => { try { writer.WriteLine("cancel"); } catch (IOException) { } catch (ObjectDisposedException) { } });
                string? line;
                while ((line = await reader.ReadLineAsync(CancellationToken.None).ConfigureAwait(false)) is not null)
                {
                    try { if (JsonSerializer.Deserialize<InstallProgressMessage>(line, Json) is { } msg) progress?.Report(msg); }
                    catch (JsonException) { }
                }
            }
            else
            {
                connectCts.Cancel();
            }
            await exitTask.ConfigureAwait(false);
        }

        try
        {
            if (File.Exists(resultPath))
                return JsonSerializer.Deserialize<InstallJobResult>(await File.ReadAllTextAsync(resultPath, CancellationToken.None).ConfigureAwait(false), Json)
                       ?? new InstallJobResult { JobId = job.JobId, FatalError = "Ergebnisdatei leer." };
        }
        catch (JsonException ex) { return new InstallJobResult { JobId = job.JobId, FatalError = "Ergebnis nicht lesbar: " + ex.Message }; }
        finally
        {
            TryDelete(jobPath);
            TryDelete(resultPath);
        }
        return new InstallJobResult { JobId = job.JobId, FatalError = "Der Hilfsprozess hat kein Ergebnis geliefert. Details im Protokoll." };
    }

    /// <summary>Einstiegspunkt im erhöhten Hilfsprozess.</summary>
    public static async Task<int> AgentMainAsync(string[] args, string logFolder)
    {
        if (args.Contains(RecoveryElevation.RecoveryArgument))
            return await RecoveryElevation.AgentMainAsync(args, logFolder).ConfigureAwait(false);
        string? jobPath = null, pipeName = null;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--job") jobPath = args[i + 1];
            if (args[i] == "--pipe") pipeName = args[i + 1];
        }
        using var log = new AppLog(logFolder);
        if (jobPath is null || !File.Exists(jobPath)) { log.Error(LogCategory.Elevation, "Agent: Auftragsdatei fehlt."); return 2; }
        if (!IsElevated) { log.Error(LogCategory.Elevation, "Agent: keine Administratorrechte."); return 5; }

        var job = JsonSerializer.Deserialize<InstallJob>(await File.ReadAllTextAsync(jobPath), Json)!;
        using var cts = new CancellationTokenSource();
        NamedPipeClientStream? pipe = null;
        StreamWriter? writer = null;
        if (pipeName is not null)
        {
            try
            {
                pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(10_000);
                writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                var reader = new StreamReader(pipe, Encoding.UTF8);
                _ = Task.Run(async () =>
                {
                    try { while (await reader.ReadLineAsync() is { } l) if (l == "cancel") cts.Cancel(); }
                    catch (IOException) { }
                });
            }
            catch (Exception ex) when (ex is TimeoutException or IOException) { pipe = null; writer = null; }
        }

        var gate = new object();
        var progress = new SyncProgress<InstallProgressMessage>(m =>
        {
            if (writer is null) return;
            lock (gate) { try { writer.WriteLine(JsonSerializer.Serialize(m, Json)); } catch (IOException) { } }
        });

        InstallJobResult result;
        try
        {
            var os = WmiSystemInfoProvider.Read().Os;
            result = await new DriverInstallExecutor(log, os).ExecuteAsync(job, progress, cts.Token);
        }
        catch (Exception ex)
        {
            log.Error(LogCategory.Elevation, "Agent: unerwarteter Fehler", ex.ToString());
            result = new InstallJobResult { JobId = job.JobId, FatalError = ex.Message };
        }
        await File.WriteAllTextAsync(jobPath + ".result.json", JsonSerializer.Serialize(result, Json));
        writer?.Dispose();
        pipe?.Dispose();
        return 0;
    }

    private static void TryDelete(string p) { try { File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    /// <summary>IProgress ohne SynchronizationContext (meldet sofort im aufrufenden Thread).</summary>
    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }
}
