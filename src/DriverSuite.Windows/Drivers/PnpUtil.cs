using System.Runtime.Versioning;
using DriverSuite.Core.History;
using DriverSuite.Core.Install;
using DriverSuite.Windows.Platform;

namespace DriverSuite.Windows.Drivers;

/// <summary>
/// Offizielles Windows-Werkzeug pnputil.exe (Windows 10 1607+) für das Hinzufügen,
/// Installieren und Exportieren von Treiberpaketen. Ausgewertet wird der Rückgabecode,
/// nicht der (sprachabhängige) Ausgabetext.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PnpUtil
{
    private static string Exe => ProcessRunner.SystemTool("pnputil.exe");

    public sealed record PnpResult(int ExitCode, InstallOutcome Outcome, bool RebootRequired, string Message, string RawOutput, string? PublishedName);

    /// <summary>Fügt ein Paket dem Treiberspeicher hinzu und installiert es auf passenden Geräten.</summary>
    public static async Task<PnpResult> AddAndInstallAsync(string infPath, CancellationToken ct)
    {
        var r = await ProcessRunner.RunAsync(Exe, ["/add-driver", infPath, "/install"], TimeSpan.FromMinutes(15), ct).ConfigureAwait(false);
        if (r.TimedOut)
            return new(-1, InstallOutcome.Failed, false, "Zeitüberschreitung bei pnputil (15 min). Bitte Gerätestatus prüfen.", r.Output, null);
        var (outcome, reboot, text) = PnpUtilExitCodes.Interpret(r.ExitCode);
        return new(r.ExitCode, outcome, reboot, text, r.Output + r.Error, ParsePublishedName(r.Output));
    }

    /// <summary>Exportiert ein installiertes Paket (oemNN.inf) in einen Ordner (Sicherung vor Update).</summary>
    public static async Task<(bool Success, string Message)> ExportDriverAsync(string publishedInf, string destination, CancellationToken ct)
    {
        Directory.CreateDirectory(destination);
        var r = await ProcessRunner.RunAsync(Exe, ["/export-driver", publishedInf, destination], TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);
        return r.ExitCode == 0
            ? (true, $"Treiber {publishedInf} gesichert nach {destination}.")
            : (false, $"Sicherung von {publishedInf} fehlgeschlagen (Code {r.ExitCode}): {r.Output.Trim()}");
    }

    /// <summary>Liest den veröffentlichten Namen (oemNN.inf) sprachunabhängig aus der Ausgabe.</summary>
    internal static string? ParsePublishedName(string output)
    {
        var m = global::System.Text.RegularExpressions.Regex.Match(output, @"\boem\d+\.inf\b", global::System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }
}
