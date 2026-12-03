using System.Runtime.Versioning;
using System.Text;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Archive;
using DriverSuite.Core.Backup;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Health;
using DriverSuite.Core.Software;
using DriverSuite.Core.WindowsUpdates;
using DriverSuite.Core.Inf;
using DriverSuite.Core.Install;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Reports;
using DriverSuite.Core.Settings;
using DriverSuite.Core.Sources;
using DriverSuite.Windows;
using DriverSuite.Windows.Elevation;
using DriverSuite.Windows.Platform;
using DriverSuite.Core.Backup;
using DriverSuite.Windows.Backup;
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
        if (Has(args, "--offline")) settings.OfflineMode = true;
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
                "backup" => await BackupAsync(service, args, cts.Token),
                "netbackup" => await BackupAsync(service, args.Append("--network-only").ToArray(), cts.Token),
                "verify-backup" => await VerifyBackupAsync(args, cts.Token),
                "restore" => await RestoreAsync(service, args, cts.Token),
                "health" => await HealthAsync(service, args, cts.Token),
                "list-backups" => await ListBackupsAsync(service, cts.Token),
                "export-drivers" => await ExportDriversAsync(service, args, cts.Token),
                "import-drivers" => await ImportDriversAsync(args, cts.Token),
                "software" => await SoftwareAsync(service, args, cts.Token),
                "update-software" => await UpdateSoftwareAsync(service, args, cts.Token),
                "winupdate" => await WinUpdateAsync(service, args, cts.Token),
                "ai-status" => await AiStatusAsync(service, cts.Token),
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

    private static async Task<int> BackupAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        if (!ElevatedAgent.IsElevated) Console.WriteLine("Hinweis: Für den Treiberexport werden Administratorrechte benötigt. Bitte die Eingabeaufforderung als Administrator starten.");
        var dest = Values(args, "--dest").FirstOrDefault() ?? Directory.GetCurrentDirectory();
        var networkOnly = Has(args, "--network-only");
        var scan = await service.ScanAsync(ct);
        PrintSystem(scan.System);
        var launcher = FindLauncher();
        var options = new BackupOptions(networkOnly ? BackupKind.NetworkEmergency : BackupKind.Full, networkOnly, launcher is not null);
        Console.WriteLine($"Sichere {(networkOnly ? "Netzwerk-" : "")}Treiber nach {dest} …");
        var svc = new DriverBackupService(service.Log);
        var result = await svc.CreateAsync(dest, scan.System, scan.Devices, launcher,
            options, new Progress<BackupProgress>(p => Console.WriteLine($"  {p.Text}")), ct);
        foreach (var w in result.Warnings) Console.WriteLine("  ! " + w);
        if (!result.Success) { Console.Error.WriteLine("Sicherung fehlgeschlagen: " + result.Error); return 5; }
        Console.WriteLine($"Fertig: {result.Manifest.Packages.Count} Pakete, {result.ExportedFiles} Dateien, {result.TotalBytes / 1024 / 1024} MB.");
        Console.WriteLine($"Ordner: {result.RootFolder}");
        Console.WriteLine($"Bericht: {Path.Combine(result.RootFolder, BackupLayout.ReportFileName)}");
        if (launcher is null) Console.WriteLine("Hinweis: Wiederherstellung_Starten.exe wurde nicht gefunden (neben der CLI ablegen), daher nicht mitkopiert.");
        return 0;
    }

    private static async Task<int> VerifyBackupAsync(string[] args, CancellationToken ct)
    {
        var folder = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-'));
        if (folder is null) { Console.Error.WriteLine("Pfad zur Sicherung fehlt."); return 2; }
        if (!BackupLayout.LooksLikeBackup(folder)) { var f = BackupLayout.FindBackups(folder); if (f.Count > 0) folder = f[0]; }
        var layout = new BackupLayout(folder);
        if (!BackupLayout.LooksLikeBackup(folder)) { Console.Error.WriteLine("Keine gültige Treibersicherung gefunden."); return 2; }
        var manifest = BackupManifest.Load(layout);
        Console.WriteLine($"Sicherung vom {manifest.CreatedAt:dd.MM.yyyy HH:mm} – {manifest.System.Manufacturer} {manifest.System.Model}");
        Console.WriteLine($"{manifest.Packages.Count} Pakete ({manifest.Packages.Count(p => p.IsNetwork)} Netzwerk), {manifest.Devices.Count} Geräte erfasst.");
        Console.WriteLine("Prüfe Prüfsummen …");
        var report = await ChecksumManifest.VerifyAsync(layout, null, new Progress<string>(s => Console.WriteLine("  " + s)), ct);
        if (report.ChecksumFileMissing) { Console.WriteLine("Keine Prüfsummendatei vorhanden – Integrität nicht automatisch prüfbar."); return 1; }
        if (report.IsIntact) { Console.WriteLine($"OK: {report.FilesChecked} Dateien geprüft, alle unverändert."); return 0; }
        Console.WriteLine($"ACHTUNG: {report.Issues.Count} Problem(e):");
        foreach (var i in report.Issues.Take(50)) Console.WriteLine($"  {(i.Problem == FileIntegrity.Missing ? "fehlt" : "verändert")}: {i.RelativePath}");
        return 7;
    }

    private static async Task<int> RestoreAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        if (!ElevatedAgent.IsElevated) Console.WriteLine("Hinweis: Für die Installation werden Administratorrechte benötigt. Bitte als Administrator ausführen.");
        var folder = Values(args, "--backup").FirstOrDefault();
        if (folder is null) { Console.Error.WriteLine("--backup \"Ordner\" fehlt."); return 2; }
        var controller = new RecoveryController(service.Log);
        var backup = await controller.LoadAsync(folder, new Progress<BackupProgress>(p => Console.WriteLine("  " + p.Text)), ct);
        var current = controller.ScanCurrentHardware(ct);
        var plan = controller.BuildPlan(backup, current);
        var install = plan.ToInstall.Where(p => !Has(args, "--network") || p.IsNetwork).ToList();
        Console.WriteLine($"\nAktueller PC: {plan.Comparison.CurrentComputer}");
        Console.WriteLine($"{install.Count} passende Treiber ({install.Count(p => p.IsNetwork)} Netzwerk):");
        foreach (var p in install) Console.WriteLine($"  {(p.IsNetwork ? "[Netz] " : "")}{string.Join(", ", p.NeededMatches.Select(m => m.Device.DisplayName).Distinct())}: {p.Package.OriginalInfName} {p.Package.Version}");
        if (install.Count == 0) return 0;
        if (!Has(args, "--yes")) { Console.Write("Diese Treiber installieren? [j/N] "); if (!string.Equals(Console.ReadLine()?.Trim(), "j", StringComparison.OrdinalIgnoreCase)) return 0; }
        var svc = new DriverRestoreService(service.Log);
        var result = await svc.RestoreAsync(backup.Layout, plan, install, current.System.Os, service.Paths.HistoryFile, backup.Layout.Logs,
            new Progress<BackupProgress>(p => Console.WriteLine($"  {p.Text}")), ct);
        foreach (var it in result.Items) Console.WriteLine($"  {(it.Outcome is Core.History.InstallOutcome.Success or Core.History.InstallOutcome.SuccessRebootRequired ? "OK" : "FEHLER")}: {it.DeviceName} – {it.Message}");
        Console.WriteLine($"{result.Installed} von {install.Count} installiert.");
        if (result.AnyRebootRequired) Console.WriteLine("Ein Neustart ist erforderlich. Bitte selbst neu starten.");
        if (result.ReportPath is not null) Console.WriteLine("Bericht: " + result.ReportPath);
        return result.Installed == install.Count ? 0 : 6;
    }

    private static async Task<int> HealthAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        var scan = await service.ScanAsync(ct);
        PrintSystem(scan.System);
        if (service.Settings.OfflineMode) Console.WriteLine("Offline-Modus: keine Online-Quellen, nur lokale Archive/Sicherungen.");
        var status = new Progress<string>(s => Console.WriteLine("  · " + s));
        var analysis = await service.AnalyzeAsync(scan, status, ct);
        var report = await service.HealthCheckAsync(analysis.Analyses, status, ct);

        Console.WriteLine();
        Console.WriteLine(report.Headline);
        Console.WriteLine($"Probleme: {report.CountOf(ProblemSeverity.Error)}  Hinweise: {report.CountOf(ProblemSeverity.Warning)}  Infos: {report.CountOf(ProblemSeverity.Info)}");

        var useAi = Has(args, "--ai");
        DriverSuite.Core.AI.LlmAdvisor? advisor = null;
        if (useAi)
        {
            var (state, detail) = await service.CheckAiAsync(ct);
            Console.WriteLine($"KI-Erklärungen: {(state == DriverSuite.Core.AI.LlmAvailability.Available ? "lokal verfügbar (" + service.Settings.AiModel + ")" : state == DriverSuite.Core.AI.LlmAvailability.Disabled ? "abgeschaltet" : "nicht verfügbar" + (detail is null ? "" : " – " + detail))}");
            if (state == DriverSuite.Core.AI.LlmAvailability.Available) advisor = service.CreateAdvisor();
        }

        foreach (var f in report.Findings)
        {
            var tag = f.Severity switch { ProblemSeverity.Error => "[PROBLEM]", ProblemSeverity.Warning => "[HINWEIS]", _ => "[INFO]" };
            Console.WriteLine($"\n{tag} {f.Title}");
            if (advisor is not null)
            {
                var advice = await advisor.ExplainFindingAsync(f, ct);
                Console.WriteLine($"  {advice.Text}{(advice.FromAi ? "  [KI]" : "")}");
            }
            else
            {
                Console.WriteLine($"  {f.Description}");
                foreach (var s in f.Suggestions) Console.WriteLine($"   → {s}");
            }
        }

        var html = Values(args, "--html").FirstOrDefault();
        if (html is not null) { await File.WriteAllTextAsync(html, HealthReportHtml.Build(report), ct); Console.WriteLine("\nBericht: " + Path.GetFullPath(html)); }
        return report.Overall == ProblemSeverity.Error ? 3 : 0;
    }

    private static async Task<int> AiStatusAsync(DriverUpdateService service, CancellationToken ct)
    {
        Console.WriteLine($"KI-Erklärungen in den Einstellungen: {(service.Settings.UseLocalAi ? "eingeschaltet" : "ausgeschaltet")}");
        Console.WriteLine($"Endpunkt: {service.Settings.AiEndpoint}   Modell: {service.Settings.AiModel}");
        var (state, detail) = await service.CheckAiAsync(ct);
        Console.WriteLine(state switch
        {
            DriverSuite.Core.AI.LlmAvailability.Available => "Status: lokal verfügbar – KI-Erklärungen werden genutzt.",
            DriverSuite.Core.AI.LlmAvailability.Disabled => "Status: abgeschaltet – es werden die festen, regelbasierten Texte verwendet.",
            _ => "Status: nicht verfügbar – es werden die festen, regelbasierten Texte verwendet." + (detail is null ? "" : " (" + detail + ")"),
        });
        return 0;
    }

    private static async Task<int> ListBackupsAsync(DriverUpdateService service, CancellationToken ct)
    {
        Console.WriteLine("Suche vorhandene Treibersicherungen …");
        var entries = await service.ScanBackupsAsync(new Progress<string>(s => Console.WriteLine("  · " + s)), ct);
        if (entries.Count == 0) { Console.WriteLine("Keine Sicherung gefunden."); return 0; }
        foreach (var e in entries)
            Console.WriteLine($"  {(e.Intact ? "OK " : "DEFEKT")} [{e.Kind}] {e.CreatedAt:dd.MM.yyyy HH:mm} · {e.PackageCount} Paket(e) · {e.Root}{(e.Problem is null ? "" : " – " + e.Problem)}");
        return entries.Any(e => !e.Intact) ? 6 : 0;
    }

    private static async Task<int> ExportDriversAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        var from = Values(args, "--from").FirstOrDefault() ?? service.Paths.Backups;
        var outPath = Values(args, "--out").FirstOrDefault();
        if (outPath is null) { Console.Error.WriteLine("--out \"archiv.zip\" fehlt."); return 2; }
        if (!Directory.Exists(from)) { Console.Error.WriteLine("Quellordner fehlt: " + from); return 2; }

        // Jeder Ordner mit genau einer INF ist ein Paket.
        var sources = new List<ArchiveSource>();
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories).Prepend(from))
        {
            var inf = Directory.EnumerateFiles(dir, "*.inf", SearchOption.TopDirectoryOnly).FirstOrDefault();
            if (inf is null) continue;
            sources.Add(new ArchiveSource(Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)), dir, Path.GetFileName(inf)));
        }
        if (sources.Count == 0) { Console.Error.WriteLine("Keine Treiberpakete (INF) unter " + from + " gefunden."); return 2; }

        var manifest = await DriverArchive.ExportAsync(sources, outPath, new Progress<string>(s => Console.WriteLine("  · " + s)), ct);
        Console.WriteLine($"{manifest.Packages.Count} Paket(e) exportiert nach {Path.GetFullPath(outPath)}");
        return 0;
    }

    private static async Task<int> ImportDriversAsync(string[] args, CancellationToken ct)
    {
        var archive = Values(args, "--archive").FirstOrDefault() ?? (args.Length > 1 && !args[1].StartsWith('-') ? args[1] : null);
        if (archive is null) { Console.Error.WriteLine("--archive \"archiv.zip\" fehlt."); return 2; }
        var into = Values(args, "--into").FirstOrDefault() ?? Path.Combine(Directory.GetCurrentDirectory(), "Treiberarchiv");

        var report = await DriverArchive.ImportAsync(archive, into, new Progress<string>(s => Console.WriteLine("  · " + s)), ct);
        foreach (var r in report.Results) Console.WriteLine($"  {r.Decision}: {r.Name} – {r.Reason}");
        Console.WriteLine($"{report.ImportedCount} Paket(e) importiert nach {Path.GetFullPath(into)}");
        Console.WriteLine("Hinweis: Diesen Ordner in den Einstellungen als lokales Treiberarchiv eintragen, dann ist er auch offline nutzbar.");
        return report.AnyProblem ? 6 : 0;
    }

    private static async Task<int> SoftwareAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        Console.WriteLine("Lese installierte Programme …");
        var apps = await service.GetInstalledSoftwareAsync(ct);
        var shown = apps.Where(a => Has(args, "--all") || !a.IsSystemComponent).ToList();
        Console.WriteLine($"{shown.Count} Programme ({apps.Count - shown.Count} Systemkomponenten ausgeblendet; --all zeigt alle):");
        foreach (var a in shown.Take(Has(args, "--all") ? int.MaxValue : 200))
            Console.WriteLine($"  {a.Name}  {a.Version}  [{a.Publisher}]{(a.Source == SoftwareSource.Winget ? "  winget:" + a.Id : "")}");

        if (!service.WingetAvailable) { Console.WriteLine("\nHinweis: winget (Windows-Paket-Manager) nicht gefunden – keine Update-Prüfung möglich."); return 0; }
        if (service.Settings.OfflineMode) { Console.WriteLine("\nOffline-Modus: keine Update-Prüfung."); return 0; }
        Console.WriteLine("\nSuche verfügbare Programm-Updates (winget) …");
        var upd = await service.GetSoftwareUpdatesAsync(ct);
        Console.WriteLine($"{upd.Count} Update(s) verfügbar:");
        foreach (var u in upd) Console.WriteLine($"  {u.Name}  {u.CurrentVersion} → {u.AvailableVersion}  ({u.Id})");
        return upd.Count > 0 ? 3 : 0;
    }

    private static async Task<int> UpdateSoftwareAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        if (!service.WingetAvailable) { Console.Error.WriteLine("winget ist nicht verfügbar."); return 2; }
        var id = Values(args, "--id").FirstOrDefault();
        var updates = await service.GetSoftwareUpdatesAsync(ct);
        var targets = id is not null ? updates.Where(u => string.Equals(u.Id, id, StringComparison.OrdinalIgnoreCase)).ToList()
                     : Has(args, "--all") ? updates.Where(u => u.CanAutoUpdate).ToList()
                     : [];
        if (targets.Count == 0) { Console.WriteLine("Keine passenden Updates. Nutzen Sie --id <winget-Id> oder --all."); return 0; }

        Console.WriteLine($"{targets.Count} Programm(e) werden über winget aktualisiert:");
        foreach (var t in targets) Console.WriteLine($"  {t.Name}  {t.CurrentVersion} → {t.AvailableVersion}");
        if (!Has(args, "--yes")) { Console.Write("Fortfahren? [j/N] "); if (!string.Equals(Console.ReadLine()?.Trim(), "j", StringComparison.OrdinalIgnoreCase)) return 0; }

        int ok = 0;
        foreach (var t in targets)
        {
            Console.WriteLine($"→ {t.Name} …");
            var (success, msg) = await service.UpgradeSoftwareAsync(t.Id, ct);
            Console.WriteLine($"   {(success ? "OK" : "FEHLER")}: {msg}");
            if (success) ok++;
        }
        Console.WriteLine($"{ok} von {targets.Count} aktualisiert.");
        return ok == targets.Count ? 0 : 6;
    }

    private static async Task<int> WinUpdateAsync(DriverUpdateService service, string[] args, CancellationToken ct)
    {
        if (service.Settings.OfflineMode) { Console.WriteLine("Offline-Modus: Windows-Update-Suche nicht möglich."); return 0; }
        Console.WriteLine("Suche Windows-Updates (kann einige Minuten dauern) …");
        var updates = await service.SearchWindowsUpdatesAsync(ct);
        Console.WriteLine($"\n{updates.Count} Update(s) gefunden:");
        foreach (var u in updates)
            Console.WriteLine($"  [{u.KindLabel}]{(u.IsSecurity ? " (Sicherheit)" : "")}{(u.IsOptional ? " (optional)" : "")}{(u.RequiresConsent ? " (Zustimmung nötig)" : "")}  {u.Title}  {Size(u.SizeBytes)}");

        if (!Has(args, "--install")) return updates.Count > 0 ? 3 : 0;

        var options = new WindowsUpdateSelectionOptions
        {
            SecurityOnly = Has(args, "--security-only"),
            IncludeOptional = Has(args, "--include-optional"),
            IncludeFeatureUpdates = Has(args, "--feature"),
        };
        var plan = WindowsUpdatePlanner.Plan(updates, options);
        Console.WriteLine($"\n{plan.ToInstall.Count} Update(s) werden installiert ({Size(plan.TotalDownloadBytes)}).");
        if (plan.NeedsConsent.Count > 0) Console.WriteLine($"{plan.NeedsConsent.Count} Funktionsupdate(s) übersprungen (nur mit --feature und Zustimmung).");
        if (plan.ToInstall.Count == 0) return 0;
        if (!Has(args, "--yes")) { Console.Write("Installieren? [j/N] "); if (!string.Equals(Console.ReadLine()?.Trim(), "j", StringComparison.OrdinalIgnoreCase)) return 0; }
        if (!ElevatedAgent.IsElevated) Console.WriteLine("Hinweis: Für die Installation werden Administratorrechte benötigt.");

        var summary = await service.InstallWindowsUpdatesAsync(updates, options, new Progress<string>(s => Console.WriteLine("  · " + s)), ct);
        foreach (var it in summary.Items) Console.WriteLine($"  {(it.Success ? "OK" : "FEHLER")}: {it.Title} – {it.Message}");
        Console.WriteLine($"{summary.Installed} von {plan.ToInstall.Count} installiert.");
        if (summary.AnyRebootRequired) Console.WriteLine("Ein Neustart ist erforderlich. Bitte selbst neu starten.");
        return summary.Installed == plan.ToInstall.Count ? 0 : 6;
    }

    private static string Size(long bytes) => bytes <= 0 ? "" : $"{bytes / (1024.0 * 1024):0.#} MB";

    private static string? FindLauncher()
    {
        var dir = AppContext.BaseDirectory;
        foreach (var name in new[] { BackupLayout.LauncherFileName, "Wiederherstellung_Starten.exe" })
        {
            var p = Path.Combine(dir, name);
            if (File.Exists(p)) return p;
        }
        return null;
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
          backup   [--dest ordner] [--network-only]       Alle Treiber sichern (Neuinstallations-Backup, benötigt Admin)
          netbackup [--dest ordner]                        Nur Netzwerk-Treiber sichern (Notfallpaket)
          verify-backup ordner                            Integrität einer Treibersicherung prüfen (Prüfsummen)
          restore  --backup ordner [--network] [--yes]     Passende Treiber aus einer Sicherung installieren (benötigt Admin)
          health   [--offline] [--html datei] [--ai]        PC Health Check: Geräte, Treiber, Systemzustand, Lösungsvorschläge (--ai: lokale KI-Erklärungen, Fallback auf feste Texte)
          ai-status                                        Verfügbarkeit der lokalen KI-Erklärungen (Ollama) anzeigen
          list-backups                                     Vorhandene Treibersicherungen suchen und Integrität prüfen
          export-drivers --from ordner --out archiv.zip    Treiberpakete als portables Archiv (mit Prüfsummen) exportieren
          import-drivers --archive archiv.zip [--into ord] Treiberpakete aus einem Archiv prüfen und importieren
          software [--all]                                 Installierte Programme und verfügbare Updates (winget) anzeigen
          update-software [--id Id | --all] [--yes]        Programme über winget aktualisieren
          winupdate [--install] [--security-only]          Windows-Updates suchen/installieren (Funktionsupdates nur mit --feature)
                    [--include-optional] [--feature] [--yes]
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
