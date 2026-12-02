using System.Text.Json;

namespace DriverSuite.Core.History;

public enum InstallOutcome { Success, SuccessRebootRequired, NotApplicable, Failed, Cancelled, Skipped }

/// <summary>Ein Eintrag der Treiberhistorie (Spezifikation 3.3).</summary>
public sealed record DriverHistoryEntry
{
    public DateTimeOffset Time { get; init; } = DateTimeOffset.Now;
    public required string DeviceName { get; init; }
    public required string DeviceInstanceId { get; init; }
    public string? HardwareId { get; init; }
    public string? OldVersion { get; init; }
    public DateTime? OldDate { get; init; }
    public string? OldInf { get; init; }
    public string? NewVersion { get; init; }
    public DateTime? NewDate { get; init; }
    public string? Provider { get; init; }
    public required string Source { get; init; }
    public string? PublishedInf { get; init; }
    public InstallOutcome Outcome { get; init; }
    public int? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public bool RebootRequired { get; init; }
    public string? BackupPath { get; init; }
}

/// <summary>Speichert die Historie als JSON-Lines (robust gegen Abbrüche: jede Zeile ist vollständig).</summary>
public sealed class DriverHistoryStore(string filePath)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private readonly object _lock = new();
    public string FilePath => filePath;

    public void Append(DriverHistoryEntry entry)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
            File.AppendAllText(filePath, JsonSerializer.Serialize(entry, Options) + "\n");
        }
    }

    public IReadOnlyList<DriverHistoryEntry> ReadAll()
    {
        lock (_lock)
        {
            if (!File.Exists(filePath)) return [];
            var list = new List<DriverHistoryEntry>();
            foreach (var line in File.ReadLines(filePath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try { if (JsonSerializer.Deserialize<DriverHistoryEntry>(line, Options) is { } e) list.Add(e); }
                catch (JsonException) { /* unvollständige Zeile nach Absturz überspringen */ }
            }
            return list.OrderByDescending(e => e.Time).ToList();
        }
    }
}
