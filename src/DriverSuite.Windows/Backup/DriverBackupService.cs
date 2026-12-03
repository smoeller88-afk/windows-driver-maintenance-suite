using System.Runtime.Versioning;
using DriverSuite.Core.Backup;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Inf;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Versioning;
using DriverSuite.Windows.Drivers;
using DriverSuite.Windows.Hardware;
using DriverSuite.Windows.Platform;
using DriverSuite.Windows.Security;

namespace DriverSuite.Windows.Backup;

public sealed record BackupOptions(BackupKind Kind = BackupKind.Full, bool NetworkOnly = false, bool IncludeLauncher = true);

public sealed record BackupProgress(string Stage, string Text, double? Fraction);

public sealed record BackupResult(bool Success, BackupManifest Manifest, string RootFolder, int ExportedFiles, long TotalBytes, string? Error, IReadOnlyList<string> Warnings);

/// <summary>
/// Erstellt eine vollständige, von der Windows-Installation unabhängige Treibersicherung:
/// exportiert alle Drittanbieter-Treiberpakete per `pnputil /export-driver`, legt sie nach
/// Kategorie ab (Netzwerk separat), prüft Signaturen, schreibt Begleitdateien, Prüfsummen und Bericht.
/// Benötigt Administratorrechte (Treiberspeicher-Export).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DriverBackupService(AppLog log)
{
    /// <summary>Freier Speicher, der zusätzlich zur geschätzten Paketgröße verfügbar sein muss.</summary>
    public const long SpaceReserveBytes = 100L * 1024 * 1024;

    public async Task<BackupResult> CreateAsync(string destinationRoot, SystemInfo system, IReadOnlyList<DeviceInfo> devices,
        string? launcherSourceExe, BackupOptions options, IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        var warnings = new List<string>();
        var layout = new BackupLayout(Path.Combine(destinationRoot, BackupLayout.RootFolderName));
        progress?.Report(new("vorbereiten", "Prüfe Zielordner und Speicherplatz …", 0));

        // Nur Geräte mit exportierbarem Drittanbieter-Treiber (oemNN.inf). Windows-Bordtreiber kommen mit dem frischen Windows.
        var present = devices.Where(d => d.IsPresent && d.HasDriver).ToList();
        var byInf = present
            .Where(d => d.Driver!.InfName is { } inf && inf.StartsWith("oem", StringComparison.OrdinalIgnoreCase))
            .GroupBy(d => d.Driver!.InfName!, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (options.NetworkOnly || options.Kind == BackupKind.NetworkEmergency)
            byInf = byInf.Where(g => g.Any(d => DeviceClassifier.IsNetworkCategory(d.Category))).ToList();

        foreach (var d in present.Where(d => d.Driver!.IsInbox == true && d.ProblemCode == 0))
        { /* Bordtreiber: kein Export nötig */ }

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(destinationRoot))!);
            if (drive.IsReady && drive.AvailableFreeSpace < SpaceReserveBytes)
                return new(false, Empty(system), layout.Root, 0, 0, $"Zu wenig freier Speicher auf {drive.Name} ({drive.AvailableFreeSpace / 1024 / 1024} MB frei).", warnings);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { warnings.Add("Freier Speicher konnte nicht geprüft werden: " + ex.Message); }

        layout.Create();
        var packages = new List<BackupPackage>();
        var skipped = new List<SkippedPackage>();
        long totalBytes = 0;
        var count = 0;

        for (var i = 0; i < byInf.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var group = byInf[i];
            var inf = group.Key;
            var sample = group.First();
            var isNetwork = group.Any(d => DeviceClassifier.IsNetworkCategory(d.Category));
            var category = group.Select(d => d.Category).FirstOrDefault(c => c != DeviceCategory.Other);
            progress?.Report(new("export", $"Sichere Treiber {inf} ({sample.Driver!.Provider}) …", (double)i / Math.Max(1, byInf.Count)));

            var baseFolder = isNetwork ? layout.NetworkDrivers : Path.Combine(layout.Drivers, SafeCategory(category));
            var folderName = $"{Path.GetFileNameWithoutExtension(inf)}_{BackupLayout.SafeName(sample.Driver!.Provider ?? sample.DisplayName, 30)}";
            var dest = Path.Combine(baseFolder, folderName);

            var (ok, msg) = await PnpUtil.ExportDriverAsync(inf, dest, ct).ConfigureAwait(false);
            if (!ok)
            {
                log.Warn(LogCategory.Backup, msg);
                skipped.Add(new SkippedPackage(inf, msg));
                warnings.Add($"{inf}: {msg}");
                continue;
            }

            var exportedInf = Directory.EnumerateFiles(dest, "*.inf", SearchOption.AllDirectories).FirstOrDefault();
            if (exportedInf is null) { skipped.Add(new SkippedPackage(inf, "Export enthielt keine INF.")); continue; }

            var sig = SignatureVerifier.VerifyDriverPackage(exportedInf, system.Os);
            var files = Directory.GetFiles(dest, "*", SearchOption.AllDirectories);
            var size = files.Sum(f => new FileInfo(f).Length);
            totalBytes += size;
            count += files.Length;

            InfDriverPackage? pkg = null;
            try { pkg = InfDriverPackage.Load(exportedInf); } catch { /* Begleitdaten optional */ }

            packages.Add(new BackupPackage
            {
                Id = Path.GetFileNameWithoutExtension(inf),
                Folder = NormRel(layout.Root, dest),
                InfFile = NormRel(layout.Root, exportedInf),
                PublishedName = inf,
                OriginalInfName = pkg?.InfPath is not null ? Path.GetFileName(pkg.InfPath) : inf,
                Provider = sample.Driver.Provider ?? pkg?.Provider,
                Class = sample.ClassName ?? pkg?.Class,
                ClassGuid = sample.ClassGuid ?? pkg?.ClassGuid,
                Version = sample.Driver.Version ?? pkg?.Version?.ToString(),
                Date = sample.Driver.Date ?? pkg?.Date,
                Category = category,
                IsNetwork = isNetwork,
                Signature = sig.State,
                Signer = sig.Signer,
                SizeBytes = size,
                FileCount = files.Length,
                DeviceInstanceIds = group.Select(d => d.InstanceId).ToList(),
                DeviceNames = group.Select(d => d.DisplayName).Distinct().ToList(),
                MatchedHardwareIds = group.Select(d => d.Driver!.MatchingDeviceId ?? d.HardwareIds.FirstOrDefault() ?? "").Where(s => s.Length > 0).Distinct().ToList(),
            });
            log.Info(LogCategory.Backup, $"Gesichert: {inf} → {dest} ({files.Length} Dateien, {size / 1024} KB, {sig.State})");
        }

        var manifest = new BackupManifest
        {
            Kind = options.Kind,
            System = system,
            Devices = present.Concat(devices.Where(d => !d.IsPresent)).ToList(),
            Packages = packages,
            Skipped = skipped,
            ProblemDevices = devices.Where(d => d.IsPresent && (!d.HasDriver || d.ProblemCode != 0)).Select(d => $"{d.DisplayName}: {DeviceProblemCodes.Describe(d.ProblemCode)}").ToList(),
        };

        progress?.Report(new("begleitdateien", "Schreibe Hardwareinformationen und Berichte …", 0.9));
        BackupInfoWriter.WriteAll(layout, manifest);
        await File.WriteAllTextAsync(layout.Report, BackupReport.Build(manifest, count), ct).ConfigureAwait(false);

        if (options.IncludeLauncher && launcherSourceExe is not null && File.Exists(launcherSourceExe))
        {
            try { File.Copy(launcherSourceExe, layout.Launcher, overwrite: true); log.Info(LogCategory.Backup, "Wiederherstellungsstarter auf das Ziel kopiert."); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warnings.Add("Wiederherstellungsstarter konnte nicht kopiert werden: " + ex.Message); }
        }
        else if (options.IncludeLauncher)
            warnings.Add("Wiederherstellung_Starten.exe wurde nicht gefunden und nicht mitkopiert.");

        progress?.Report(new("pruefsummen", "Berechne Prüfsummen zur Integritätssicherung …", 0.95));
        var hashed = await ChecksumManifest.WriteAsync(layout, new Progress<string>(s => progress?.Report(new("pruefsummen", s, 0.97))), ct).ConfigureAwait(false);
        log.Info(LogCategory.Backup, $"Sicherung abgeschlossen: {packages.Count} Pakete, {count} Dateien, {totalBytes / 1024 / 1024} MB, {hashed} Prüfsummen.");

        // Selbstkontrolle: Sicherung sofort verifizieren
        var integrity = await ChecksumManifest.VerifyAsync(layout, null, null, ct).ConfigureAwait(false);
        if (!integrity.IsIntact) warnings.Add($"Integritätskontrolle direkt nach der Sicherung fand {integrity.Issues.Count} Abweichung(en).");

        progress?.Report(new("fertig", "Sicherung abgeschlossen.", 1));
        return new(packages.Count > 0 || byInf.Count == 0, manifest, layout.Root, count, totalBytes, null, warnings);
    }

    private static string SafeCategory(DeviceCategory c) => BackupLayout.SafeName(DeviceClassifier.CategoryDisplayName(c), 40);
    private static string NormRel(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
    private static BackupManifest Empty(SystemInfo s) => new() { System = s };
}
