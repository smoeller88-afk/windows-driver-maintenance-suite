using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DriverSuite.Core.Backup;

public enum FileIntegrity { Ok, Missing, Modified }

public sealed record IntegrityIssue(string RelativePath, FileIntegrity Problem);

public sealed record IntegrityReport(int FilesChecked, IReadOnlyList<IntegrityIssue> Issues, bool ChecksumFileMissing)
{
    public bool IsIntact => !ChecksumFileMissing && Issues.Count == 0;
    public bool Affects(string relativeFolder) =>
        Issues.Any(i => i.RelativePath.StartsWith(Normalize(relativeFolder).TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
    internal static string Normalize(string p) => p.Replace('\\', '/');
}

/// <summary>
/// SHA-256-Prüfsummen aller Sicherungsdateien im verbreiteten "sha256sum"-Format
/// (&lt;hex&gt; *&lt;pfad&gt;), damit die Sicherung auch mit Fremdwerkzeugen geprüft werden kann.
/// </summary>
public static class ChecksumManifest
{
    /// <summary>Dateien, die nicht in die Prüfsummen aufgenommen werden (werden nachträglich geschrieben).</summary>
    private static bool IsExcluded(string rel) =>
        rel.Equals("Backup_Informationen/" + BackupLayout.ChecksumFileName, StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith("Protokolle/", StringComparison.OrdinalIgnoreCase)
        || rel.Equals(BackupLayout.ReportFileName, StringComparison.OrdinalIgnoreCase);

    public static async Task<int> WriteAsync(BackupLayout layout, IProgress<string>? progress, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(layout.Root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var rel = IntegrityReport.Normalize(Path.GetRelativePath(layout.Root, file));
            if (IsExcluded(rel)) continue;
            sb.Append(await HashAsync(file, ct).ConfigureAwait(false)).Append(" *").Append(rel).Append('\n');
            if (++count % 200 == 0) progress?.Report($"Prüfsummen: {count} Dateien …");
        }
        Directory.CreateDirectory(layout.BackupInfo);
        await File.WriteAllTextAsync(layout.Checksums, sb.ToString(), new UTF8Encoding(false), ct).ConfigureAwait(false);
        return count;
    }

    public static IReadOnlyDictionary<string, string> Read(string checksumFile)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadLines(checksumFile))
        {
            if (line.Length < 66) continue;
            var hash = line[..64];
            var rest = line[64..].TrimStart(' ');
            if (rest.StartsWith('*')) rest = rest[1..];
            if (hash.All(Uri.IsHexDigit)) map[IntegrityReport.Normalize(rest)] = hash.ToLowerInvariant();
        }
        return map;
    }

    /// <summary>Prüft alle (oder nur die unter <paramref name="onlyFolders"/> liegenden) Dateien.</summary>
    public static async Task<IntegrityReport> VerifyAsync(BackupLayout layout, IEnumerable<string>? onlyFolders, IProgress<string>? progress, CancellationToken ct)
    {
        if (!File.Exists(layout.Checksums)) return new IntegrityReport(0, [], ChecksumFileMissing: true);
        var expected = Read(layout.Checksums);
        var prefixes = onlyFolders?.Select(f => IntegrityReport.Normalize(f).TrimEnd('/') + "/").ToList();
        var issues = new List<IntegrityIssue>();
        var checkedCount = 0;
        foreach (var (rel, hash) in expected)
        {
            ct.ThrowIfCancellationRequested();
            if (prefixes is not null && !prefixes.Any(p => rel.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
            var path = Path.Combine(layout.Root, rel.Replace('/', Path.DirectorySeparatorChar));
            checkedCount++;
            if (!File.Exists(path)) { issues.Add(new(rel, FileIntegrity.Missing)); continue; }
            if (!string.Equals(await HashAsync(path, ct).ConfigureAwait(false), hash, StringComparison.OrdinalIgnoreCase))
                issues.Add(new(rel, FileIntegrity.Modified));
            if (checkedCount % 200 == 0) progress?.Report($"Integritätsprüfung: {checkedCount} Dateien …");
        }
        return new IntegrityReport(checkedCount, issues, false);
    }

    public static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLower(CultureInfo.InvariantCulture);
    }
}
