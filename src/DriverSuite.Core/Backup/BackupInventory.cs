using DriverSuite.Core.Health;

namespace DriverSuite.Core.Backup;

/// <summary>Zustand einer einzelnen gefundenen Treibersicherung.</summary>
public sealed record BackupEntry(string Root, BackupKind Kind, DateTimeOffset CreatedAt, int PackageCount, bool Intact, string? Problem);

/// <summary>
/// Durchsucht übergebene Ordner/Laufwerke nach Treibersicherungen und prüft ihre Integrität (SHA-256).
/// Reine Dateisystemlogik – ohne Windows testbar. Die Laufwerksauswahl übernimmt die Windows-Schicht.
/// </summary>
public static class BackupInventory
{
    public static async Task<IReadOnlyList<BackupEntry>> ScanAsync(IEnumerable<string> searchRoots,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var entries = new List<BackupEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in searchRoots)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var backupRoot in BackupLayout.FindBackups(root))
            {
                if (!seen.Add(backupRoot)) continue;
                progress?.Report($"Prüfe Sicherung {backupRoot} …");
                entries.Add(await InspectAsync(backupRoot, ct));
            }
        }
        return entries;
    }

    public static async Task<BackupEntry> InspectAsync(string backupRoot, CancellationToken ct = default)
    {
        var layout = new BackupLayout(backupRoot);
        BackupManifest manifest;
        try { manifest = BackupManifest.Load(layout); }
        catch (Exception ex) { return new BackupEntry(backupRoot, BackupKind.Full, default, 0, false, "Manifest nicht lesbar: " + ex.Message); }

        var integrity = await ChecksumManifest.VerifyAsync(layout, null, null, ct);
        string? problem = integrity.ChecksumFileMissing ? "Keine Prüfsummendatei vorhanden."
            : integrity.Issues.Count > 0 ? $"{integrity.Issues.Count} Datei(en) fehlen oder sind verändert."
            : null;
        bool intact = problem is null;
        return new BackupEntry(backupRoot, manifest.Kind, manifest.CreatedAt, manifest.Packages.Count, intact, problem);
    }

    /// <summary>Fasst die gefundenen Sicherungen für den PC Health Check zusammen.</summary>
    public static BackupAvailability Summarize(IReadOnlyList<BackupEntry> entries) => new()
    {
        BackupCount = entries.Count,
        IntactCount = entries.Count(e => e.Intact),
        DamagedCount = entries.Count(e => !e.Intact),
        NewestBackup = entries.Count > 0 ? entries.Max(e => e.CreatedAt).LocalDateTime : null,
        HasNetworkEmergency = entries.Any(e => e.Intact && (e.Kind == BackupKind.NetworkEmergency || e.Kind == BackupKind.Full)),
        Locations = entries.Select(e => e.Root).ToList(),
    };
}
