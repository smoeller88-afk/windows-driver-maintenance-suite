using System.Net;
using System.Runtime.Versioning;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Download;
using DriverSuite.Core.Install;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Net;
using DriverSuite.Core.Settings;
using DriverSuite.Core.Sources;
using DriverSuite.Windows.Drivers;
using DriverSuite.Windows.Elevation;
using DriverSuite.Windows.Hardware;
using DriverSuite.Windows.Platform;
using DriverSuite.Windows.Security;
using DriverSuite.Windows.Backup;
using DriverSuite.Windows.Sources;

namespace DriverSuite.Windows;

public sealed record ScanResult(SystemInfo System, IReadOnlyList<DeviceInfo> Devices, TimeSpan Duration);

public sealed record AnalysisResult(
    IReadOnlyList<DeviceAnalysis> Analyses,
    IReadOnlyList<SourceSearchResult> Sources,
    ConnectivityState Connectivity);

public sealed record PreparedInstall(DeviceAnalysis Analysis, InstallTask? Task, string Message);

/// <summary>
/// Ablaufsteuerung der Treiberverwaltung für Oberfläche und Kommandozeile:
/// Scan → Quellen abfragen → Analyse → Vorbereiten (Download, Entpacken, Bestätigen, Signatur) → Installieren.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DriverUpdateService : IDisposable
{
    private readonly AppPaths _paths;
    private readonly AppLog _log;
    private readonly HttpClient _http;
    private readonly SetupApiDeviceEnumerator _enumerator = new();

    public AppSettings Settings { get; set; }
    public AppLog Log => _log;
    public AppPaths Paths => _paths;

    public DriverUpdateService(AppPaths paths, AppSettings settings, AppLog log)
    {
        _paths = paths;
        Settings = settings;
        _log = log;
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DriverSuite/0.1 (Windows)");
    }

    public Task<ScanResult> ScanAsync(CancellationToken ct) => Task.Run(() =>
    {
        var sw = global::System.Diagnostics.Stopwatch.StartNew();
        _log.Info(LogCategory.SystemAnalysis, "Systemanalyse gestartet.");
        var sys = WmiSystemInfoProvider.Read();
        ct.ThrowIfCancellationRequested();
        var devices = _enumerator.Enumerate(includeNotPresent: false);
        _log.Info(LogCategory.Hardware, $"{devices.Count} Geräte erkannt. System: {sys.Manufacturer} {sys.Model}, {sys.Os.FriendlyName}");
        foreach (var d in devices.Where(d => d.ProblemCode != 0))
            _log.Warn(LogCategory.Hardware, $"Gerät mit Problem: {d.DisplayName} – {Core.Hardware.DeviceProblemCodes.Describe(d.ProblemCode)}", d.InstanceId, (int)d.ProblemCode);
        return new ScanResult(sys, devices, sw.Elapsed);
    }, ct);

    public async Task<ConnectivityState> CheckConnectivityAsync(CancellationToken ct) =>
        await new ConnectivityChecker(_http).CheckAsync(TimeSpan.FromSeconds(6), ct).ConfigureAwait(false);

    public IReadOnlyList<IDriverSource> BuildSources()
    {
        var list = new List<IDriverSource>();
        if (Settings.EffectiveUseWindowsUpdate) list.Add(new WindowsUpdateDriverSource());
        if (Settings.EffectiveUseMicrosoftUpdateCatalog) list.Add(new MicrosoftUpdateCatalogSource(_http, Settings.MaxCatalogQueries));
        if (Settings.EffectiveUseVendorCatalogs)
        {
            var catalogs = BuildVendorCatalogs();
            if (catalogs.Count > 0) list.Add(new Core.Sources.Vendor.VendorCatalogSource(_http, catalogs));
        }
        if (Settings.UseLocalRepositories)
            foreach (var f in Settings.LocalRepositoryFolders.Where(Directory.Exists))
                list.Add(new LocalRepositorySource(f));
        return list;
    }

    /// <summary>Offizielle Hersteller-/OEM-Kataloge, die für dieses System zuständig sind.</summary>
    private IReadOnlyList<Core.Sources.Vendor.IVendorCatalog> BuildVendorCatalogs() =>
    [
        new Sources.DellCommandUpdateCatalog(Path.Combine(_paths.Downloads, "Herstellerkataloge", "Dell")),
        // Weitere OEM-Kataloge (Lenovo/HP) folgen nach Verifikation auf echter Hardware – siehe docs/HERSTELLERQUELLEN.md.
    ];

    public async Task<AnalysisResult> AnalyzeAsync(ScanResult scan, IProgress<string>? status, CancellationToken ct)
    {
        var connectivity = await CheckConnectivityAsync(ct).ConfigureAwait(false);
        _log.Info(LogCategory.DriverSearch, connectivity == ConnectivityState.Internet
            ? "Internetverbindung vorhanden – Online-Quellen werden abgefragt."
            : "Keine Internetverbindung – nur lokale Quellen werden verwendet.");
        var ctx = new DriverSearchContext { Devices = scan.Devices, System = scan.System, Status = status };
        var sources = await DriverSourceAggregator.SearchAllAsync(BuildSources(), ctx, connectivity == ConnectivityState.Internet, TimeSpan.FromMinutes(6), ct).ConfigureAwait(false);
        foreach (var s in sources)
            _log.Write(s.Error is null ? LogLevel.Info : LogLevel.Warning, LogCategory.Source,
                $"{s.SourceName}: {s.Candidates.Count} Treffer in {s.Duration.TotalSeconds:0.0} s{(s.Error is null ? "" : " – " + s.Error)}");
        var analyses = DriverAnalyzer.Analyze(scan.Devices, sources.SelectMany(s => s.Candidates));
        foreach (var a in analyses.Where(a => a.NeedsAttention))
            _log.Info(LogCategory.DriverSearch, $"{a.Device.DisplayName}: {DriverAnalyzer.StatusDisplayName(a.Status)}" +
                (a.Recommended is { } r ? $" → {r.Title} {r.Version} ({r.SourceName})" : ""), a.AutoInstallBlockedReason);
        return new AnalysisResult(analyses, sources, connectivity);
    }

    /// <summary>
    /// Bereitet die Installation vor: lädt Katalogpakete (mit Prüfsumme) herunter, prüft die Authenticode-Signatur,
    /// entpackt, bestätigt die Hardware-ID-Zuordnung über die INF und prüft die Paketsignatur.
    /// </summary>
    public async Task<IReadOnlyList<PreparedInstall>> PrepareAsync(IEnumerable<(DeviceAnalysis Analysis, DriverCandidate Candidate)> selection,
        OsInfo os, IProgress<InstallProgressMessage>? progress, CancellationToken ct)
    {
        var prepared = new List<PreparedInstall>();
        var catalog = new MicrosoftUpdateCatalogSource(_http);
        var downloader = new DownloadManager(_http);
        var items = selection.ToList();
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (a, c) = items[i];
            var device = a.Device;
            progress?.Report(new(device.InstanceId, "prepare", $"Bereite vor: {device.DisplayName}", (double)i / items.Count));
            try
            {
                if (c.IsFirmware)
                {
                    prepared.Add(new(a, null, "Firmware-/BIOS-Updates werden in dieser Version nicht über die Treiberverwaltung installiert."));
                    continue;
                }
                switch (c.Source)
                {
                    case DriverSourceKind.WindowsUpdate:
                        prepared.Add(new(a, NewTask(a, c, null), "Bereit (Windows Update)."));
                        break;

                    case DriverSourceKind.LocalRepository:
                    {
                        var sig = SignatureVerifier.VerifyDriverPackage(c.LocalInfPath!, os);
                        _log.Write(sig.Valid ? LogLevel.Info : LogLevel.Error, LogCategory.Signature, $"{c.LocalInfPath}: {sig.Message}", sig.Signer, sig.ErrorCode);
                        c.Signature = sig.State; c.SignerName = sig.Signer;
                        prepared.Add(sig.Valid ? new(a, NewTask(a, c, c.LocalInfPath), "Bereit – " + sig.Message) : new(a, null, "Abgelehnt – " + sig.Message));
                        break;
                    }

                    case DriverSourceKind.MicrosoftUpdateCatalog:
                    {
                        var files = await catalog.GetDownloadFilesAsync(c.UpdateId!, ct).ConfigureAwait(false);
                        var file = files.FirstOrDefault();
                        if (file is null) { prepared.Add(new(a, null, "Keine Downloaddatei im Katalog gefunden.")); break; }
                        var folder = Path.Combine(_paths.Downloads, c.UpdateId!);
                        var target = Path.Combine(folder, Path.GetFileName(file.FileName));
                        _log.Info(LogCategory.Download, $"Download: {file.Url}");
                        var dl = await downloader.DownloadAsync(new DownloadRequest(new Uri(file.Url), target, file.Sha256Base64, file.Sha1Base64, c.SizeBytes),
                            new Progress<DownloadProgress>(p => progress?.Report(new(device.InstanceId, "download", $"Download {p.BytesReceived / 1024:N0} KB", p.Fraction))), ct).ConfigureAwait(false);
                        if (!dl.Success) { _log.Error(LogCategory.Download, $"Download fehlgeschlagen: {dl.Error}", file.Url); prepared.Add(new(a, null, "Download fehlgeschlagen: " + dl.Error)); break; }
                        _log.Info(LogCategory.Download, $"Download abgeschlossen, SHA-256 bestätigt ({dl.Attempts} Versuch(e)).", target);

                        var cabSig = SignatureVerifier.VerifyFile(target);
                        _log.Write(cabSig.Valid ? LogLevel.Info : LogLevel.Error, LogCategory.Signature, $"Download-Signatur: {cabSig.Message}", cabSig.Signer, cabSig.ErrorCode);
                        if (!cabSig.Valid) { prepared.Add(new(a, null, "Abgelehnt – Download nicht gültig signiert: " + cabSig.Message)); break; }

                        var extractDir = Path.Combine(folder, "entpackt");
                        if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
                        var (xok, xmsg) = await CabExtractor.ExtractAsync(target, extractDir, ct).ConfigureAwait(false);
                        if (!xok) { prepared.Add(new(a, null, xmsg)); break; }

                        var confirm = PackageConfirmer.Confirm(device, os, extractDir);
                        _log.Write(confirm.Confirmed ? LogLevel.Info : LogLevel.Warning, LogCategory.DriverSearch, $"{device.DisplayName}: {confirm.Message}");
                        if (!confirm.Confirmed) { prepared.Add(new(a, null, confirm.Message)); break; }

                        var pkgSig = SignatureVerifier.VerifyDriverPackage(confirm.InfPath!, os);
                        _log.Write(pkgSig.Valid ? LogLevel.Info : LogLevel.Error, LogCategory.Signature, $"Paketsignatur: {pkgSig.Message}", pkgSig.Signer, pkgSig.ErrorCode);
                        if (!pkgSig.Valid) { prepared.Add(new(a, null, "Abgelehnt – " + pkgSig.Message)); break; }

                        // Nach Bestätigung die echten INF-Daten übernehmen und Downgrade erneut ausschließen
                        c.LocalInfPath = confirm.InfPath; c.MatchedId = confirm.Match!.MatchedDeviceId; c.MatchKind = confirm.Match.Kind;
                        var installed = Core.Versioning.DriverVersion.ParseOrNull(device.Driver?.Version);
                        if (confirm.Package!.Version is { } pv && installed is { } iv && pv <= iv && device.ProblemCode == 0)
                        {
                            prepared.Add(new(a, null, $"Paketversion {pv} ist nicht neuer als die installierte Version {iv} – übersprungen."));
                            break;
                        }
                        if (confirm.Match.Kind == MatchKind.CompatibleId && !a.Status.Equals(DriverStatus.Missing))
                        {
                            prepared.Add(new(a, null, "Paket passt nur über eine generische ID – nicht installiert."));
                            break;
                        }
                        prepared.Add(new(a, NewTask(a, c, confirm.InfPath, confirm.Package.Version?.ToString(), confirm.Package.Date), $"Bereit – {pkgSig.Message}"));
                        break;
                    }

                    case DriverSourceKind.Vendor:
                    {
                        // Herstellerkataloge liefern EXE-Installer. Diese werden in dieser Version bewusst NICHT
                        // unbeaufsichtigt ausgeführt (Sicherheit, auf echter Hardware noch nicht verifiziert),
                        // sondern dem Benutzer mit offizieller Download-Quelle angeboten. Siehe docs/HERSTELLERQUELLEN.md.
                        var art = c.VendorInstaller == Core.Sources.Vendor.VendorInstallerKind.Inf ? "INF-Paket" : "Hersteller-Installer (EXE)";
                        _log.Info(LogCategory.DriverSearch, $"Herstellertreiber gefunden ({c.Provider}): {c.Title} {c.Version} – {c.DownloadUrl}");
                        prepared.Add(new(a, null,
                            $"Offizieller {c.Provider}-Treiber gefunden: {c.Title} {c.Version}. Dieses {art} wird in dieser Version nicht unbeaufsichtigt installiert – bitte über das offizielle Hersteller-Setup einspielen. Download: {c.DownloadUrl}"));
                        break;
                    }

                    default:
                        prepared.Add(new(a, null, "Quelle wird für die Installation nicht unterstützt."));
                        break;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _log.Error(LogCategory.Download, $"Vorbereitung fehlgeschlagen: {device.DisplayName}", ex.ToString());
                prepared.Add(new(a, null, "Fehler: " + ex.Message));
            }
        }
        return prepared;
    }

    private InstallTask NewTask(DeviceAnalysis a, DriverCandidate c, string? infPath, string? version = null, DateTime? date = null) => new()
    {
        TaskId = Guid.NewGuid().ToString("N"),
        DeviceInstanceId = a.Device.InstanceId,
        DeviceName = a.Device.DisplayName,
        Source = c.Source,
        Title = c.Title,
        Version = version ?? c.Version?.ToString(),
        Date = date ?? c.Date,
        Provider = c.Provider,
        MatchedId = c.MatchedId,
        InfPath = infPath,
        UpdateId = c.Source == DriverSourceKind.WindowsUpdate ? c.UpdateId : null,
        OldVersion = a.Device.Driver?.Version,
        OldDate = a.Device.Driver?.Date,
        OldInf = a.Device.Driver?.InfName,
        BackupCurrentDriver = Settings.BackupDriverBeforeUpdate,
    };

    public Task<InstallJobResult> InstallAsync(IReadOnlyList<InstallTask> tasks, OsInfo os, IProgress<InstallProgressMessage>? progress, CancellationToken ct)
    {
        var job = new InstallJob
        {
            JobId = DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6],
            Tasks = tasks.ToList(),
            CreateRestorePoint = Settings.CreateRestorePointBeforeInstall,
            BackupFolder = Settings.BackupFolder ?? _paths.Backups,
            LogFolder = _paths.Logs,
            HistoryFile = _paths.HistoryFile,
        };
        _log.Info(LogCategory.Installation, $"Installationsauftrag {job.JobId} mit {tasks.Count} Treiber(n).");
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Programmpfad unbekannt.");
        return ElevatedAgent.RunJobAsync(job, _paths.Jobs, exe, _log, os, progress, ct);
    }

    /// <summary>Pfad zum Wiederherstellungsstarter (neben der EXE), zum Mitkopieren in die Sicherung.</summary>
    public string? FindRecoveryLauncher()
    {
        foreach (var name in new[] { Core.Backup.BackupLayout.LauncherFileName, "Wiederherstellung_Starten.exe" })
        {
            var p = Path.Combine(AppContext.BaseDirectory, name);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public RecoveryController CreateRecoveryController() => new(_log);

    /// <summary>Erstellt eine Treibersicherung über den erhöhten Hilfsprozess (eine UAC-Abfrage).</summary>
    public Task<Elevation.RecoveryJobResult> CreateBackupAsync(string destinationRoot, bool networkOnly, IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        var job = new Elevation.RecoveryJob
        {
            JobId = DateTime.Now.ToString("yyyyMMdd_HHmmss"),
            Kind = Elevation.RecoveryJobKind.CreateBackup,
            DestinationRoot = destinationRoot,
            BackupKind = networkOnly ? Core.Backup.BackupKind.NetworkEmergency : Core.Backup.BackupKind.Full,
            NetworkOnly = networkOnly,
            LauncherSourceExe = FindRecoveryLauncher(),
        };
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Programmpfad unbekannt.");
        return Elevation.RecoveryElevation.RunAsync(job, _paths.Jobs, exe, _log, progress, ct);
    }

    /// <summary>Installiert ausgewählte Treiber aus einer Sicherung über den erhöhten Hilfsprozess.</summary>
    public Task<Elevation.RecoveryJobResult> RestoreAsync(string backupRoot, IEnumerable<string> packageIds, IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        var job = new Elevation.RecoveryJob
        {
            JobId = DateTime.Now.ToString("yyyyMMdd_HHmmss"),
            Kind = Elevation.RecoveryJobKind.Restore,
            BackupRoot = backupRoot,
            SelectedPackageIds = packageIds.ToList(),
            HistoryFile = _paths.HistoryFile,
        };
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Programmpfad unbekannt.");
        return Elevation.RecoveryElevation.RunAsync(job, _paths.Jobs, exe, _log, progress, ct);
    }

    /// <summary>Durchsucht die verfügbaren Laufwerke nach Treibersicherungen und prüft ihre Integrität.</summary>
    public Task<IReadOnlyList<Core.Backup.BackupEntry>> ScanBackupsAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var roots = new List<string>();
        try { roots.AddRange(Core.Backup.RemovableDrives.WritableDrives().Select(d => d.DriveRoot)); } catch { }
        roots.Add(_paths.Backups);
        if (Settings.BackupFolder is { Length: > 0 } bf) roots.Add(bf);
        return Core.Backup.BackupInventory.ScanAsync(roots.Distinct(StringComparer.OrdinalIgnoreCase), progress, ct);
    }

    /// <summary>
    /// Führt den PC Health Check aus: bewertet die übergebenen Geräteanalysen zusammen mit dem Windows-Systemzustand
    /// und den gefundenen Sicherungen. Funktioniert auch offline.
    /// </summary>
    public async Task<Core.Health.HealthReport> HealthCheckAsync(IReadOnlyList<DeviceAnalysis> analyses, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report("Erfasse Systemzustand …");
        var state = Platform.SystemStateCollector.Collect();
        progress?.Report("Suche vorhandene Sicherungen …");
        var backups = await ScanBackupsAsync(progress, ct);
        var availability = Core.Backup.BackupInventory.Summarize(backups);
        return Core.Health.HealthCheck.Evaluate(analyses, state, availability, Settings.OfflineMode);
    }

    // ---------- Phase 4: Softwareverwaltung ----------
    private Software.WingetService? _winget;
    private Software.WingetService Winget => _winget ??= new Software.WingetService(_log);

    public bool WingetAvailable => Software.WingetService.IsAvailable;

    /// <summary>Liest installierte Programme (Registry) und reichert sie mit winget-Ids an.</summary>
    public async Task<IReadOnlyList<Core.Software.InstalledApp>> GetInstalledSoftwareAsync(CancellationToken ct)
    {
        var apps = await Task.Run(Software.InstalledSoftwareProvider.Read, ct);
        if (!Settings.OfflineMode && WingetAvailable)
        {
            try { apps = Core.Software.SoftwareInventory.EnrichWithWinget(apps, await Winget.ListAsync(ct)); } catch { }
        }
        return apps;
    }

    /// <summary>Verfügbare Programm-Updates über winget. Im Offline-Modus leer.</summary>
    public Task<IReadOnlyList<Core.Software.AppUpdate>> GetSoftwareUpdatesAsync(CancellationToken ct) =>
        Settings.OfflineMode ? Task.FromResult<IReadOnlyList<Core.Software.AppUpdate>>([]) : Winget.GetUpgradesAsync(ct);

    public Task<(bool Success, string Message)> UpgradeSoftwareAsync(string id, CancellationToken ct) => Winget.UpgradeAsync(id, ct);

    // ---------- Phase 4: Windows-Updates ----------
    private Software.WindowsUpdateManager? _wu;
    private Software.WindowsUpdateManager Wu => _wu ??= new Software.WindowsUpdateManager(_log);

    public Task<IReadOnlyList<Core.WindowsUpdates.WindowsUpdateItem>> SearchWindowsUpdatesAsync(CancellationToken ct) => Wu.SearchAsync(ct);

    /// <summary>Installiert Windows-Updates gemäß Plan. Funktionsupdates nur, wenn im Plan ausdrücklich freigegeben.</summary>
    public async Task<Software.WuInstallSummary> InstallWindowsUpdatesAsync(IReadOnlyList<Core.WindowsUpdates.WindowsUpdateItem> all,
        Core.WindowsUpdates.WindowsUpdateSelectionOptions options, IProgress<string>? progress, CancellationToken ct)
    {
        var plan = Core.WindowsUpdates.WindowsUpdatePlanner.Plan(all, options);
        return await Wu.InstallAsync(plan.ToInstall, progress, ct);
    }

    public void Dispose() => _http.Dispose();
}
