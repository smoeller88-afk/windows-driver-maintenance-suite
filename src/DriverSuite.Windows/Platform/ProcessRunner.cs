using System.Diagnostics;
using System.Text;

namespace DriverSuite.Windows.Platform;

public sealed record ProcessResult(int ExitCode, string Output, string Error, bool TimedOut);

/// <summary>Startet Windows-Werkzeuge (pnputil, expand, dism) mit Zeitlimit und erfasster Ausgabe.</summary>
public static class ProcessRunner
{
    static ProcessRunner() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string SystemTool(string exe) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

    public static async Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct, Encoding? encoding = null)
    {
        var oem = encoding ?? Encoding.GetEncoding(global::System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = oem,
            StandardErrorEncoding = oem,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (stdout) stdout.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (stderr) stderr.AppendLine(e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Bei Zeitüberschreitung wird der Prozess NICHT hart beendet, wenn er Treiber installiert –
            // das könnte einen halbfertigen Zustand hinterlassen. Wir warten noch kurz und melden dann.
            if (ct.IsCancellationRequested) throw;
            return new ProcessResult(-1, stdout.ToString(), stderr.ToString(), true);
        }
        p.WaitForExit(); // Ausgabe vollständig einlesen
        return new ProcessResult(p.ExitCode, stdout.ToString(), stderr.ToString(), false);
    }
}
