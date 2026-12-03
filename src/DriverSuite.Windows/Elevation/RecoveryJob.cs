using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DriverSuite.Core.Backup;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Models;
using DriverSuite.Windows.Backup;
using DriverSuite.Windows.Hardware;
using DriverSuite.Windows.Platform;

namespace DriverSuite.Windows.Elevation;

public enum RecoveryJobKind { CreateBackup, Restore }

/// <summary>Auftrag für den erhöhten Hilfsprozess: Treibersicherung erstellen oder wiederherstellen.</summary>
public sealed class RecoveryJob
{
    public required string JobId { get; init; }
    public required RecoveryJobKind Kind { get; init; }
    // Sicherung erstellen:
    public string? DestinationRoot { get; init; }
    public BackupKind BackupKind { get; init; } = BackupKind.Full;
    public bool NetworkOnly { get; init; }
    public string? LauncherSourceExe { get; init; }
    // Wiederherstellen:
    public string? BackupRoot { get; init; }
    public List<string> SelectedPackageIds { get; init; } = [];
    public bool NetworkFirst { get; init; } = true;
    public string? HistoryFile { get; init; }
}

public sealed class RecoveryJobResult
{
    public required string JobId { get; init; }
    public bool Success { get; set; }
    public string? Error { get; set; }
    public string? BackupRoot { get; set; }
    public int PackageCount { get; set; }
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public List<string> Warnings { get; set; } = [];
    public List<RestoreItemResult> RestoreItems { get; set; } = [];
    public bool AnyRebootRequired { get; set; }
    public string? ReportPath { get; set; }
}

/// <summary>Startet Sicherungs-/Wiederherstellungsaufträge im erhöhten Hilfsprozess (eine UAC-Abfrage).</summary>
[SupportedOSPlatform("windows")]
public static class RecoveryElevation
{
    public const string RecoveryArgument = "--recovery";

    public static async Task<RecoveryJobResult> RunAsync(RecoveryJob job, string jobFolder, string agentExe, AppLog log,
        IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        if (ElevatedAgent.IsElevated)
            return await ExecuteAsync(job, log, progress, ct).ConfigureAwait(false);

        Directory.CreateDirectory(jobFolder);
        var jobPath = Path.Combine(jobFolder, $"recovery_{job.JobId}.json");
        var resultPath = jobPath + ".result.json";
        await File.WriteAllTextAsync(jobPath, JsonSerializer.Serialize(job, ElevatedAgent.Json), ct).ConfigureAwait(false);
        var pipeName = "DriverSuiteRec_" + Guid.NewGuid().ToString("N");

        await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var psi = new ProcessStartInfo(agentExe) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        psi.ArgumentList.Add(ElevatedAgent.AgentArgument);
        psi.ArgumentList.Add(RecoveryArgument);
        psi.ArgumentList.Add("--job"); psi.ArgumentList.Add(jobPath);
        psi.ArgumentList.Add("--pipe"); psi.ArgumentList.Add(pipeName);

        Process? proc;
        try { log.Info(LogCategory.Elevation, "Fordere Administratorrechte für die Treibersicherung/-wiederherstellung an."); proc = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { return new RecoveryJobResult { JobId = job.JobId, Error = "Administratorrechte wurden nicht erteilt. Es wurde nichts verändert." }; }
        if (proc is null) return new RecoveryJobResult { JobId = job.JobId, Error = "Hilfsprozess konnte nicht gestartet werden." };

        using (proc)
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var exitTask = proc.WaitForExitAsync(CancellationToken.None);
            var connectTask = pipe.WaitForConnectionAsync(connectCts.Token);
            if (await Task.WhenAny(connectTask, exitTask).ConfigureAwait(false) == connectTask && connectTask.IsCompletedSuccessfully)
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                string? line;
                while ((line = await reader.ReadLineAsync(CancellationToken.None).ConfigureAwait(false)) is not null)
                    try { if (JsonSerializer.Deserialize<BackupProgress>(line, ElevatedAgent.Json) is { } m) progress?.Report(m); } catch (JsonException) { }
            }
            else connectCts.Cancel();
            await exitTask.ConfigureAwait(false);
        }
        try
        {
            if (File.Exists(resultPath))
                return JsonSerializer.Deserialize<RecoveryJobResult>(await File.ReadAllTextAsync(resultPath, CancellationToken.None).ConfigureAwait(false), ElevatedAgent.Json)
                       ?? new RecoveryJobResult { JobId = job.JobId, Error = "Ergebnis leer." };
        }
        catch (JsonException ex) { return new RecoveryJobResult { JobId = job.JobId, Error = "Ergebnis nicht lesbar: " + ex.Message }; }
        finally { TryDelete(jobPath); TryDelete(resultPath); }
        return new RecoveryJobResult { JobId = job.JobId, Error = "Der Hilfsprozess hat kein Ergebnis geliefert." };
    }

    /// <summary>Im erhöhten Hilfsprozess ausgeführt.</summary>
    public static async Task<int> AgentMainAsync(string[] args, string logFolder)
    {
        string? jobPath = null, pipeName = null;
        for (var i = 0; i < args.Length - 1; i++) { if (args[i] == "--job") jobPath = args[i + 1]; if (args[i] == "--pipe") pipeName = args[i + 1]; }
        using var log = new AppLog(logFolder);
        if (jobPath is null || !File.Exists(jobPath) || !ElevatedAgent.IsElevated) return 5;
        var job = JsonSerializer.Deserialize<RecoveryJob>(await File.ReadAllTextAsync(jobPath), ElevatedAgent.Json)!;

        NamedPipeClientStream? pipe = null; StreamWriter? writer = null; var gate = new object();
        if (pipeName is not null)
        {
            try { pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.Asynchronous); await pipe.ConnectAsync(10_000); writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true }; }
            catch (Exception ex) when (ex is TimeoutException or IOException) { pipe = null; }
        }
        var progress = new SyncProgress<BackupProgress>(m => { if (writer is not null) lock (gate) { try { writer.WriteLine(JsonSerializer.Serialize(m, ElevatedAgent.Json)); } catch (IOException) { } } });
        RecoveryJobResult result;
        try { result = await ExecuteAsync(job, log, progress, CancellationToken.None); }
        catch (Exception ex) { log.Error(LogCategory.Elevation, "Recovery-Agent-Fehler", ex.ToString()); result = new RecoveryJobResult { JobId = job.JobId, Error = ex.Message }; }
        await File.WriteAllTextAsync(jobPath + ".result.json", JsonSerializer.Serialize(result, ElevatedAgent.Json));
        writer?.Dispose(); pipe?.Dispose();
        return 0;
    }

    private static async Task<RecoveryJobResult> ExecuteAsync(RecoveryJob job, AppLog log, IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        var res = new RecoveryJobResult { JobId = job.JobId };
        var controller = new RecoveryController(log);
        var scan = controller.ScanCurrentHardware(ct);
        if (job.Kind == RecoveryJobKind.CreateBackup)
        {
            var svc = new DriverBackupService(log);
            var options = new BackupOptions(job.BackupKind, job.NetworkOnly, job.LauncherSourceExe is not null);
            var r = await svc.CreateAsync(job.DestinationRoot!, scan.System, scan.Devices, job.LauncherSourceExe, options, progress, ct).ConfigureAwait(false);
            res.Success = r.Success; res.Error = r.Error; res.BackupRoot = r.RootFolder; res.PackageCount = r.Manifest.Packages.Count;
            res.FileCount = r.ExportedFiles; res.TotalBytes = r.TotalBytes; res.Warnings = r.Warnings.ToList();
        }
        else
        {
            var backup = await controller.LoadAsync(job.BackupRoot!, progress, ct).ConfigureAwait(false);
            var plan = controller.BuildPlan(backup, scan);
            var selected = plan.Packages.Where(p => p.Decision == Core.Restore.PackageDecision.Install
                && (job.SelectedPackageIds.Count == 0 || job.SelectedPackageIds.Contains(p.Package.Id))).ToList();
            var svc = new DriverRestoreService(log);
            var r = await svc.RestoreAsync(backup.Layout, plan, selected, scan.System.Os, job.HistoryFile, backup.Layout.Logs, progress, ct).ConfigureAwait(false);
            res.Success = true; res.RestoreItems = r.Items.ToList(); res.AnyRebootRequired = r.AnyRebootRequired; res.ReportPath = r.ReportPath; res.BackupRoot = backup.Layout.Root;
        }
        return res;
    }

    private static void TryDelete(string p) { try { File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    private sealed class SyncProgress<T>(Action<T> a) : IProgress<T> { public void Report(T v) => a(v); }
}
