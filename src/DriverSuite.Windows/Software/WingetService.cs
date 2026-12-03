using System.Runtime.Versioning;
using System.Text;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Software;
using DriverSuite.Windows.Platform;

namespace DriverSuite.Windows.Software;

/// <summary>
/// Offizielle Update-Schnittstelle für Anwendungen: der Windows-Paket-Manager (winget).
/// Liest installierte Pakete und verfügbare Updates und führt Aktualisierungen über winget durch.
/// Es werden keine stillen Änderungen an Quellen/Richtlinien vorgenommen – nur die üblichen
/// Zustimmungsflags, damit winget nicht interaktiv blockiert.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WingetService(AppLog log)
{
    private static readonly string[] CommonFlags =
        ["--accept-source-agreements", "--disable-interactivity"];

    public static bool IsAvailable => FindWinget() is not null;

    public async Task<IReadOnlyList<AppUpdate>> GetUpgradesAsync(CancellationToken ct)
    {
        var r = await RunAsync(["upgrade", "--include-unknown", .. CommonFlags], TimeSpan.FromMinutes(3), ct);
        if (r is null) return [];
        return WingetParser.ParseUpgrades(r.Output);
    }

    public async Task<IReadOnlyList<WingetRow>> ListAsync(CancellationToken ct)
    {
        var r = await RunAsync(["list", .. CommonFlags], TimeSpan.FromMinutes(3), ct);
        return r is null ? [] : WingetParser.Parse(r.Output);
    }

    /// <summary>Aktualisiert ein Programm. Gibt (Erfolg, Meldung) zurück. Keine erzwungenen Neustarts.</summary>
    public async Task<(bool Success, string Message)> UpgradeAsync(string id, CancellationToken ct)
    {
        log.Info(LogCategory.General, $"winget: Aktualisiere {id} …");
        var r = await RunAsync(["upgrade", "--id", id, "--exact", "--silent",
            "--accept-package-agreements", .. CommonFlags], TimeSpan.FromMinutes(20), ct);
        if (r is null) return (false, "winget ist nicht verfügbar.");
        bool ok = r.ExitCode == 0;
        log.Write(ok ? LogLevel.Info : LogLevel.Warning, LogCategory.General, $"winget {id}: Exit {r.ExitCode}");
        return (ok, ok ? "Aktualisiert." : $"winget meldete Exit-Code {r.ExitCode}. {FirstLine(r.Error.Length > 0 ? r.Error : r.Output)}");
    }

    private async Task<ProcessResult?> RunAsync(IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var exe = FindWinget();
        if (exe is null) { log.Warn(LogCategory.General, "winget (Windows-Paket-Manager) wurde nicht gefunden."); return null; }
        try { return await ProcessRunner.RunAsync(exe, args, timeout, ct, Encoding.UTF8); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { log.Warn(LogCategory.General, "winget-Aufruf fehlgeschlagen: " + ex.Message); return null; }
    }

    private static string? _cached;
    private static string? FindWinget()
    {
        if (_cached is not null) return _cached;
        // 1) über PATH
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try { var p = Path.Combine(dir, "winget.exe"); if (File.Exists(p)) return _cached = p; } catch { }
        }
        // 2) im WindowsApps-Ordner (App-Installer)
        try
        {
            var apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
            if (File.Exists(apps)) return _cached = apps;
        }
        catch { }
        return null;
    }

    private static string FirstLine(string s)
    {
        var line = s.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return line ?? "";
    }
}
