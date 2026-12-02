using System.Runtime.Versioning;
using System.Text;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Inf;
using DriverSuite.Core.Install;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Reports;
using DriverSuite.Core.Settings;
using DriverSuite.Core.Sources;
using DriverSuite.Windows;
using DriverSuite.Windows.Elevation;
using DriverSuite.Windows.Platform;
using DriverSuite.Windows.Security;

[assembly: SupportedOSPlatform("windows")]

namespace DriverSuite.Cli;

/// <summary>
/// Kommandozeilenwerkzeug für Diagnose und Abnahmetests:
///   DriverSuite.Cli scan     [--json datei] [--html datei]
///   DriverSuite.Cli analyze  [--offline] [--repo ordner]... [--json datei] [--html datei] [--all]
///   DriverSuite.Cli install  --device "INSTANZ-ID" [--yes] [--offline] [--repo ordner]...
///   DriverSuite.Cli verify   pfad\zum\treiber.inf
///   DriverSuite.Cli inf      pfad\zum\treiber.inf
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var paths = new AppPaths();
        paths.EnsureCreated();
        if (args.Length > 0 && args[0] == ElevatedAgent.AgentArgument)
            return await ElevatedAgent.AgentMainAsync(args, paths.Logs);

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp();
            return 0;
        }

        using var log = new AppLog(paths.Logs);
        var settings = AppSettings.Load(paths.SettingsFile);
        var repos = Values(args, "--repo");
        if (repos.Count > 0) { settings.LocalRepositoryFolders = repos; settings.UseLocalRepositories = true; }
        if (Has(args, "--offline")) { settings.UseWindowsUpdate = false; settings.UseMicrosoftUpdateCatalog = false; }
        using var service = new DriverUpdateService(paths, settings, log);
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); Console.WriteLine("Abbruch angefordert …"); };

        try
        {
            return args[0] switch
            {
                "scan" => await ScanAsync(service, args, cts.Token),
                "analyze" => await AnalyzeAsync(service, args, cts.Token),
                "install" => await InstallAsync(service, args, cts.Token),
                "verify" => Verify(args),
                "inf" => ShowInf(args),
                _ => Unknown(args[0]),
            };
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Abgebrochen.");
            return 130;
        }
        catch (Exception ex)
        {
            log.Error(LogCategory.General, "Unerwarteter Fehler in der Kommandozeile", ex.ToString());
            Console.Error.WriteLine($"Fehler: {ex.Message}");
            Console.Error.WriteLine($"Details im Protokoll: {log.TextLogPath(DateTimeOffset.Now)}");
            return 1;
        }
    }

    private static async Task<int> ScanAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        var scan = await service.ScanAsync(ct);
        PrintSystem(scan.System);
        var analyses = DriverAnalyzer.Analyze(scan.Devices, []);
        PrintDevices(analyses, all: true);
        await WriteOutputs(args, scan, analyses, []);
        return 0;
    }

    private static async Task<int> AnalyzeAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        var scan = await service.ScanAsync(ct);
        PrintSystem(scan.System);
        Console.WriteLine("Suche in offiziellen Treiberquellen … (kann einige Minuten dauern)");
        var status = new Progress<string>(s => Console.WriteLine("  · " + s));
        var result = await service.AnalyzeAsync(scan, status, ct);
        Console.WriteLine();
        Console.WriteLine($"Verbindung: {result.Connectivity}");
        foreach (var s in result.Sources)
            Console.WriteLine($"  Quelle {s.SourceName}: {s.Candidates.Count} Treffer{(s.Error is null ? "" : " – " + s.Error)}");
        Console.WriteLine();
        PrintDevices(result.Analyses, Has(args, "--all"));
        await WriteOutputs(args, scan, result.Analyses, result.Sources.Select(s => $"{s.SourceName}: {s.Candidates.Count} Treffer{(s.Error is null ? "" : " – " + s.Error)}").ToList());
        return result.Analyses.Any(a => a.Status is DriverStatus.Missing or DriverStatus.Faulty) ? 3 : 0;
    }

    private static async Task<int> InstallAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        var deviceId = Values(args, "--device").FirstOrDefault();
        if (deviceId is null) { Console.Error.WriteLine("--device \"INSTANZ-ID\" fehlt."); return 2; }
        var scan = await service.ScanAsync(ct);
        var result = await service.AnalyzeAsync(scan, new Progress<string>(s => Console.WriteLine("  · " + s)), ct);
        var a = result.Analyses.FirstOrDefault(x => x.Device.InstanceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
        if (a is null) { Console.Error.WriteLine("Gerät nicht gefunden."); return 2; }
        Console.WriteLine($"{a.Device.DisplayName}: {DriverAnalyzer.StatusDisplayName(a.Status)}");
        if (a.Recommended is null) { Console.WriteLine("Kein passender Treiber gefunden."); return 0; }
        Console.WriteLine($"Vorschlag: {a.Recommended.Title} {a.Recommended.Version} ({a.Recommended.SourceName})");
        if (!a.AutoInstallAllowed) Console.WriteLine($"Hinweis: {a.AutoInstallBlockedReason}");
        if (a.RequiresExplicitConsent) { Console.WriteLine("Firmware/BIOS wird über dieses Werkzeug nicht installiert."); return 0; }
        if (!Has(args, "--yes"))
        {
            Console.Write("Diesen Treiber installieren? [j/N] ");
            if (!string.Equals(Console.ReadLine()?.Trim(), "j", StringComparison.OrdinalIgnoreCase)) return 0;
        }
        var prepared = await service.PrepareAsync([(a, a.Recommended)], scan.System.Os, new Progress<InstallProgressMessage>(m => Console.WriteLine($"  {m.Text}")), ct);
        foreach (var p in prepared) Console.WriteLine($"Vorbereitung: {p.Message}");
        var tasks = prepared.Where(p => p.Task is not null).Select(p => p.Task!).ToList();
        if (tasks.Count == 0) return 4;
        var jr = await service.InstallAsync(tasks, scan.System.Os, new Progress<InstallProgressMessage>(m => Console.WriteLine($"  [{m.Stage}] {m.Text}")), ct);
        if (jr.FatalError is not null) { Console.Error.WriteLine(jr.FatalError); return 5; }
        if (jr.RestorePointMessage is not null) Console.WriteLine(jr.RestorePointMessage);
        foreach (var r in jr.Results) Console.WriteLine($"Ergebnis: {r.Outcome} – {r.Message}");
        if (jr.AnyRebootRequired) Console.WriteLine("Ein Neustart ist erforderlich. Bitte starten Sie den PC zu einem passenden Zeitpunkt selbst neu.");
        return jr.Results.All(r => r.Outcome is Core.History.InstallOutcome.Success or Core.History.InstallOutcome.SuccessRebootRequired) ? 0 : 6;
    }

    private static int Verify(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("Pfad zur INF fehlt."); return 2; }
        var os = WmiSystemInfoProvider.Read().Os;
        var r = SignatureVerifier.VerifyDriverPackage(args[1], os);
        Console.WriteLine($"{(r.Valid ? "GÜLTIG" : "UNGÜLTIG")}: {r.Message}");
        if (r.Signer is not null) Console.WriteLine($"Signiert von: {r.Signer}");
        return r.Valid ? 0 : 7;
    }

    private static int ShowInf(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("Pfad zur INF fehlt."); return 2; }
        var os = WmiSystemInfoProvider.Read().Os;
        var pkg = InfDriverPackage.Load(args[1]);
        Console.WriteLine($"Klasse: {pkg.Class} {pkg.ClassGuid}\nAnbieter: {pkg.Provider}\nVersion: {pkg.Version} vom {pkg.Date:dd.MM.yyyy}\nKatalog: {pkg.CatalogFileFor(os)}");
        Console.WriteLine($"Plattformen: {string.Join(", ", pkg.DeclaredDecorations)}");
        var models = pkg.GetModels(os);
        Console.WriteLine($"{models.Count} Modelle für {os.FriendlyName}:");
        foreach (var m in models) Console.WriteLine($"  {m.HardwareId}  {m.Description}  [{m.ModelsSection}]");
        return 0;
    }

    private static void PrintSystem(Core.Models.SystemInfo s)
    {
        Console.WriteLine($"Computer:  {s.ComputerName} – {s.Manufacturer} {s.Model}{(s.IsPortable ? " (Notebook)" : "")}");
        Console.WriteLine($"Mainboard: {s.BaseBoardManufacturer} {s.BaseBoardProduct}   BIOS: {s.BiosVendor} {s.BiosVersion} ({s.BiosDate:dd.MM.yyyy})");
        Console.WriteLine($"System:    {s.Os.ProductName} {s.Os.DisplayVersion}, Build {s.Os.Build}.{s.Os.Ubr}, {s.Os.Architecture}");
        Console.WriteLine($"CPU:       {s.ProcessorName}");
        Console.WriteLine();
    }

    private static void PrintDevices(IReadOnlyList<DeviceAnalysis> analyses, bool all)
    {
        foreach (var group in analyses.Where(a => all || a.NeedsAttention || a.Status == DriverStatus.UpdateOptional)
                     .GroupBy(a => a.Device.Category).OrderBy(g => g.Key))
        {
            Console.WriteLine($"== {DeviceClassifier.CategoryDisplayName(group.Key)} ==");
            foreach (var a in group.OrderBy(a => a.Device.DisplayName))
            {
                var d = a.Device;
                Console.WriteLine($"  [{DriverAnalyzer.StatusDisplayName(a.Status)}] {d.DisplayName}");
                Console.WriteLine($"      ID: {d.HardwareIds.FirstOrDefault() ?? d.InstanceId}");
                if (d.Driver is { } drv) Console.WriteLine($"      Treiber: {drv.Version} vom {drv.Date:dd.MM.yyyy}, {drv.Provider}, {drv.InfName}");
                if (a.Status is DriverStatus.Missing or DriverStatus.Uncertain) Console.WriteLine($"      Identifikation: {a.Identification.Explanation}");
                if (a.Recommended is { } r) Console.WriteLine($"      Empfehlung: {r.Title} {r.Version} {r.Date:dd.MM.yyyy} ({r.SourceName}){(a.AutoInstallAllowed ? "" : " – " + a.AutoInstallBlockedReason)}");
                foreach (var n in a.Notes) Console.WriteLine($"      Hinweis: {n}");
            }
        }
        var counts = analyses.GroupBy(a => a.Status).OrderBy(g => g.Key).Select(g => $"{DriverAnalyzer.StatusDisplayName(g.Key)}: {g.Count()}");
        Console.WriteLine();
        Console.WriteLine($"{analyses.Count} Geräte – " + string.Join(", ", counts));
    }

    private static async Task WriteOutputs(string[] args, ScanResult scan, IReadOnlyList<DeviceAnalysis> analyses, IReadOnlyList<string> sourceMessages)
    {
        var snap = new ScanSnapshot
        {
            System = scan.System,
            Devices = scan.Devices,
            Analysis = analyses.Select(DeviceAnalysisSummary.From).ToList(),
            SourceMessages = sourceMessages,
        };
        if (Values(args, "--json").FirstOrDefault() is { } json) { await File.WriteAllTextAsync(json, snap.ToJson()); Console.WriteLine($"JSON gespeichert: {json}"); }
        if (Values(args, "--html").FirstOrDefault() is { } html) { await File.WriteAllTextAsync(html, HtmlReport.Build(snap, analyses)); Console.WriteLine($"HTML-Bericht gespeichert: {html}"); }
    }

    private static int Unknown(string cmd) { Console.Error.WriteLine($"Unbekannter Befehl: {cmd}"); PrintHelp(); return 2; }

    private static void PrintHelp() => Console.WriteLine("""
        DriverSuite Kommandozeile – Hardware- und Treiberanalyse

          scan     [--json datei] [--html datei]          Hardware und installierte Treiber auslesen (offline, ohne Änderungen)
          analyze  [--offline] [--repo ordner]... [--all] Treiberquellen abfragen, fehlende/veraltete Treiber ermitteln
                   [--json datei] [--html datei]
          install  --device "INSTANZ-ID" [--yes]           Empfohlenen Treiber für ein Gerät installieren (UAC-Abfrage)
          verify   treiber.inf                            Signatur und Integrität eines Treiberpakets prüfen
          inf      treiber.inf                            Unterstützte Hardware-IDs eines Pakets für dieses Windows anzeigen
        """);

    private static bool Has(string[] args, string flag) => args.Contains(flag, StringComparer.OrdinalIgnoreCase);
    private static List<string> Values(string[] args, string flag)
    {
        var list = new List<string>();
        for (var i = 0; i < args.Length - 1; i++) if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) list.Add(args[i + 1]);
        return list;
    }
}
