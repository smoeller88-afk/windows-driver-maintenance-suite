using System.Text.Json;
using System.Text.Json.Serialization;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Backup;

public enum BackupKind { Full, NetworkEmergency, Selection }

/// <summary>Ein gesichertes Treiberpaket.</summary>
public sealed class BackupPackage
{
    public required string Id { get; init; }
    /// <summary>Ordner relativ zur Sicherungswurzel, z. B. "Treiber/Display/oem12_nvhdc".</summary>
    public required string Folder { get; init; }
    /// <summary>INF-Datei relativ zur Sicherungswurzel.</summary>
    public required string InfFile { get; init; }
    public string? PublishedName { get; init; }
    public string? OriginalInfName { get; init; }
    public string? Provider { get; init; }
    public string? Class { get; init; }
    public Guid? ClassGuid { get; init; }
    public string? Version { get; init; }
    public DateTime? Date { get; init; }
    public DeviceCategory Category { get; init; }
    public bool IsNetwork { get; init; }
    public SignatureState Signature { get; init; }
    public string? Signer { get; init; }
    public long SizeBytes { get; init; }
    public int FileCount { get; init; }
    /// <summary>Geräte, die beim Sichern diesen Treiber verwendet haben.</summary>
    public List<string> DeviceInstanceIds { get; init; } = [];
    public List<string> DeviceNames { get; init; } = [];
    /// <summary>Hardware-IDs, über die die Geräte zugeordnet waren.</summary>
    public List<string> MatchedHardwareIds { get; init; } = [];
}

public sealed class BackupManifest
{
    public int FormatVersion { get; init; } = 1;
    public string Tool { get; init; } = "DriverSuite";
    public string ToolVersion { get; init; } = typeof(BackupManifest).Assembly.GetName().Version?.ToString() ?? "0";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public BackupKind Kind { get; init; }
    public required SystemInfo System { get; init; }
    public List<DeviceInfo> Devices { get; init; } = [];
    public List<BackupPackage> Packages { get; init; } = [];
    /// <summary>Pakete, die nicht gesichert werden konnten (Name, Grund).</summary>
    public List<SkippedPackage> Skipped { get; init; } = [];
    /// <summary>Geräte ohne Treiber oder mit Fehler zum Zeitpunkt der Sicherung.</summary>
    public List<string> ProblemDevices { get; init; } = [];

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static BackupManifest FromJson(string json) =>
        JsonSerializer.Deserialize<BackupManifest>(json, JsonOptions) ?? throw new InvalidDataException("Sicherungsbeschreibung ist leer.");

    public static BackupManifest Load(BackupLayout layout)
    {
        try { return FromJson(File.ReadAllText(layout.Manifest)); }
        catch (JsonException ex) { throw new InvalidDataException("Die Sicherungsbeschreibung (backup.json) ist beschädigt: " + ex.Message, ex); }
    }
}

public sealed record SkippedPackage(string Name, string Reason);
