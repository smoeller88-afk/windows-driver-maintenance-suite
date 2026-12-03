using System.Runtime.Versioning;
using DriverSuite.Core.Backup;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Models;
using DriverSuite.Core.Net;
using DriverSuite.Core.Restore;
using DriverSuite.Windows.Hardware;
using DriverSuite.Windows.Platform;

namespace DriverSuite.Windows.Backup;

public sealed record LoadedBackup(BackupLayout Layout, BackupManifest Manifest, IntegrityReport Integrity, BackupLocation Location);

/// <summary>
/// Gemeinsame Ablauflogik für die Wiederherstellung – verwendet vom eigenständigen USB-Starter
/// und von der Hauptanwendung. Enthält keine Oberfläche.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RecoveryController(AppLog log)
{
    private readonly SetupApiDeviceEnumerator _enumerator = new();

    public IReadOnlyList<BackupLocation> FindBackups() => RemovableDrives.FindBackups();

    public async Task<LoadedBackup> LoadAsync(string backupRoot, IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        var location = RemovableDrives.FindBackups(removableFirst: false).FirstOrDefault(l => string.Equals(l.BackupRoot, Path.GetFullPath(backupRoot), StringComparison.OrdinalIgnoreCase))
                       ?? new BackupLocation(Path.GetFullPath(backupRoot), Path.GetPathRoot(Path.GetFullPath(backupRoot)) ?? backupRoot, null, false, 0, 0);
        var layout = new BackupLayout(backupRoot);
        progress?.Report(new("laden", "Lese Sicherungsbeschreibung …", 0.1));
        var manifest = BackupManifest.Load(layout);
        log.Info(LogCategory.Restore, $"Sicherung geladen: {manifest.Packages.Count} Pakete, erstellt am {manifest.CreatedAt:dd.MM.yyyy} auf {manifest.System.Manufacturer} {manifest.System.Model}.");
        progress?.Report(new("pruefen", "Prüfe Integrität der Sicherung (Prüfsummen) …", 0.3));
        var integrity = await ChecksumManifest.VerifyAsync(layout, null, new Progress<string>(s => progress?.Report(new("pruefen", s, 0.5))), ct).ConfigureAwait(false);
        if (integrity.ChecksumFileMissing) log.Warn(LogCategory.Restore, "Keine Prüfsummendatei gefunden – Integrität kann nicht automatisch bestätigt werden.");
        else if (!integrity.IsIntact) log.Warn(LogCategory.Restore, $"Integritätsprüfung: {integrity.Issues.Count} Datei(en) fehlen oder wurden verändert.");
        else log.Info(LogCategory.Restore, $"Integrität bestätigt ({integrity.FilesChecked} Dateien).");
        return new LoadedBackup(layout, manifest, integrity, location);
    }

    public ScanResult ScanCurrentHardware(CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var system = WmiSystemInfoProvider.Read();
        var devices = _enumerator.Enumerate(includeNotPresent: false);
        log.Info(LogCategory.Hardware, $"Aktuelle Hardware: {devices.Count} Geräte, {system.Os.FriendlyName}.");
        return new ScanResult(system, devices, sw.Elapsed);
    }

    public RestorePlan BuildPlan(LoadedBackup backup, ScanResult current) =>
        RestorePlanner.Plan(backup.Layout, backup.Manifest, current.Devices, current.System, backup.Integrity, networkFirst: true);

    public async Task<ConnectivityState> CheckConnectivityAsync(CancellationToken ct)
    {
        using var http = new HttpClient();
        return await new ConnectivityChecker(http).CheckAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
    }
}
