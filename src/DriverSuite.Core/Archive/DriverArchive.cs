using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DriverSuite.Core.Backup;

namespace DriverSuite.Core.Archive;

/// <summary>Eine zu exportierende Quelle: ein Ordner mit genau einem Treiberpaket (eine INF + zugehörige Dateien).</summary>
public sealed record ArchiveSource(string Name, string FolderPath, string InfFileName, string? Provider = null, string? Version = null);

public sealed class ArchivePackageEntry
{
    public required string Name { get; init; }
    public required string Folder { get; init; }
    public required string InfFile { get; init; }
    public string? Provider { get; init; }
    public string? Version { get; init; }
    public int FileCount { get; init; }
    public long SizeBytes { get; init; }
}

public sealed class ArchiveManifest
{
    public int FormatVersion { get; init; } = 1;
    public string Tool { get; init; } = "DriverSuite";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public List<ArchivePackageEntry> Packages { get; init; } = [];

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static ArchiveManifest FromJson(string json) => JsonSerializer.Deserialize<ArchiveManifest>(json, JsonOptions) ?? new ArchiveManifest();
}

public enum ImportDecision { Imported, Duplicate, Corrupt, NoInf, Error }

public sealed record ImportResult(string Name, ImportDecision Decision, string Reason);

public sealed class ImportReport
{
    public List<ImportResult> Results { get; } = [];
    public int ImportedCount => Results.Count(r => r.Decision == ImportDecision.Imported);
    public bool AnyProblem => Results.Any(r => r.Decision is ImportDecision.Corrupt or ImportDecision.Error or ImportDecision.NoInf);
}

/// <summary>
/// Import und Export von Treiberpaketen als portables ZIP-Archiv mit Manifest und SHA-256-Prüfsummen.
/// Reine Dateisystem-/Zip-Logik ohne Windows-Aufrufe – daher auch unter Linux testbar.
/// Ein exportiertes Archiv enthält: Treiberpakete/&lt;Paket&gt;/… , paket.json , pruefsummen.sha256
/// </summary>
public static class DriverArchive
{
    public const string PackagesRoot = "Treiberpakete";
    public const string ManifestName = "paket.json";
    public const string ChecksumName = "pruefsummen.sha256";

    /// <summary>Exportiert die angegebenen Pakete in ein ZIP-Archiv.</summary>
    public static async Task<ArchiveManifest> ExportAsync(IEnumerable<ArchiveSource> sources, string zipPath,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var manifest = new ArchiveManifest();
        var checksums = new List<(string Path, string Hash)>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
        if (File.Exists(zipPath)) File.Delete(zipPath);

        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var src in sources)
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(src.FolderPath))
                    throw new DirectoryNotFoundException($"Quellordner fehlt: {src.FolderPath}");

                var safe = UniqueName(BackupLayout.SafeName(src.Name), usedNames);
                progress?.Report($"Exportiere {src.Name} …");
                long size = 0; int files = 0;

                foreach (var file in Directory.EnumerateFiles(src.FolderPath, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                {
                    ct.ThrowIfCancellationRequested();
                    var rel = Path.GetRelativePath(src.FolderPath, file).Replace('\\', '/');
                    var entryPath = $"{PackagesRoot}/{safe}/{rel}";
                    zip.CreateEntryFromFile(file, entryPath, CompressionLevel.Optimal);
                    checksums.Add((entryPath, await HashFileAsync(file, ct)));
                    size += new FileInfo(file).Length;
                    files++;
                }

                manifest.Packages.Add(new ArchivePackageEntry
                {
                    Name = src.Name,
                    Folder = $"{PackagesRoot}/{safe}",
                    InfFile = $"{PackagesRoot}/{safe}/{src.InfFileName}",
                    Provider = src.Provider,
                    Version = src.Version,
                    FileCount = files,
                    SizeBytes = size,
                });
            }

            WriteText(zip, ManifestName, manifest.ToJson());
            var sb = new StringBuilder();
            foreach (var (path, hash) in checksums) sb.Append(hash).Append(" *").Append(path).Append('\n');
            WriteText(zip, ChecksumName, sb.ToString());
        }

        progress?.Report($"Export fertig: {manifest.Packages.Count} Paket(e).");
        return manifest;
    }

    /// <summary>Importiert Pakete aus einem ZIP-Archiv in einen lokalen Archivordner, nach Prüfsummen- und INF-Prüfung.</summary>
    public static async Task<ImportReport> ImportAsync(string zipPath, string destArchiveFolder,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!File.Exists(zipPath)) throw new FileNotFoundException("Archiv nicht gefunden.", zipPath);
        var report = new ImportReport();
        Directory.CreateDirectory(destArchiveFolder);

        using var zip = ZipFile.OpenRead(zipPath);

        var manifestEntry = zip.GetEntry(ManifestName);
        if (manifestEntry is null) { report.Results.Add(new ImportResult(Path.GetFileName(zipPath), ImportDecision.Error, "Kein gültiges DriverSuite-Archiv (paket.json fehlt).")); return report; }
        var manifest = ArchiveManifest.FromJson(await ReadTextAsync(manifestEntry, ct));
        var checksums = ParseChecksums(zip.GetEntry(ChecksumName) is { } ce ? await ReadTextAsync(ce, ct) : "");

        foreach (var pkg in manifest.Packages)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Prüfe {pkg.Name} …");
            var prefix = pkg.Folder.TrimEnd('/') + "/";
            var entries = zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && e.Name.Length > 0).ToList();

            if (entries.Count == 0) { report.Results.Add(new ImportResult(pkg.Name, ImportDecision.Error, "Paketdateien fehlen im Archiv.")); continue; }
            if (zip.GetEntry(pkg.InfFile) is null) { report.Results.Add(new ImportResult(pkg.Name, ImportDecision.NoInf, "Keine INF im Paket – wird nicht importiert.")); continue; }

            // Prüfsummen vor dem Entpacken verifizieren.
            var corrupt = false;
            foreach (var e in entries)
            {
                if (!checksums.TryGetValue(e.FullName, out var expected)) { corrupt = true; break; }
                string actual;
                using (var s = e.Open()) actual = await HashStreamAsync(s, ct);
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) { corrupt = true; break; }
            }
            if (corrupt) { report.Results.Add(new ImportResult(pkg.Name, ImportDecision.Corrupt, "Prüfsumme stimmt nicht – Paket beschädigt, nicht importiert.")); continue; }

            var targetDir = Path.Combine(destArchiveFolder, BackupLayout.SafeName(pkg.Name));
            if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
            { report.Results.Add(new ImportResult(pkg.Name, ImportDecision.Duplicate, "Paket ist bereits im Archiv vorhanden.")); continue; }

            Directory.CreateDirectory(targetDir);
            foreach (var e in entries)
            {
                var rel = e.FullName[prefix.Length..];
                var outPath = SafeCombine(targetDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                e.ExtractToFile(outPath, overwrite: true);
            }
            report.Results.Add(new ImportResult(pkg.Name, ImportDecision.Imported, $"{entries.Count} Datei(en) importiert."));
        }

        progress?.Report($"Import fertig: {report.ImportedCount} Paket(e) importiert.");
        return report;
    }

    private static string UniqueName(string baseName, HashSet<string> used)
    {
        var name = baseName; int i = 2;
        while (!used.Add(name)) name = $"{baseName}_{i++}";
        return name;
    }

    /// <summary>Verhindert Zip-Slip: der Zielpfad muss innerhalb des Zielordners bleiben.</summary>
    private static string SafeCombine(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        var rootFull = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootFull, StringComparison.Ordinal))
            throw new IOException($"Ungültiger Pfad im Archiv: {relative}");
        return full;
    }

    private static Dictionary<string, string> ParseChecksums(string content)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var sep = line.IndexOf(" *", StringComparison.Ordinal);
            if (sep <= 0) continue;
            map[line[(sep + 2)..]] = line[..sep].Trim();
        }
        return map;
    }

    private static void WriteText(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(text);
    }

    private static async Task<string> ReadTextAsync(ZipArchiveEntry entry, CancellationToken ct)
    {
        using var r = new StreamReader(entry.Open(), Encoding.UTF8);
        return await r.ReadToEndAsync(ct);
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken ct)
    {
        await using var s = File.OpenRead(path);
        return await HashStreamAsync(s, ct);
    }

    private static async Task<string> HashStreamAsync(Stream s, CancellationToken ct)
    {
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(s, ct);
        return Convert.ToHexStringLower(hash);
    }
}
