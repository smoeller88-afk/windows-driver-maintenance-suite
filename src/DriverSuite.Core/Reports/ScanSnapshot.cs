using System.Text.Json;
using System.Text.Json.Serialization;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Reports;

/// <summary>Serialisierbares Ergebnis einer Systemanalyse (Grundlage für Berichte und spätere Backups).</summary>
public sealed class ScanSnapshot
{
    public string Tool { get; init; } = "DriverSuite";
    public string ToolVersion { get; init; } = typeof(ScanSnapshot).Assembly.GetName().Version?.ToString() ?? "0";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public required SystemInfo System { get; init; }
    public required IReadOnlyList<DeviceInfo> Devices { get; init; }
    public IReadOnlyList<DeviceAnalysisSummary> Analysis { get; init; } = [];
    public IReadOnlyList<string> SourceMessages { get; init; } = [];

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static ScanSnapshot? FromJson(string json) => JsonSerializer.Deserialize<ScanSnapshot>(json, JsonOptions);
}

public sealed record DeviceAnalysisSummary(
    string InstanceId,
    string Name,
    string Category,
    string Status,
    string Identification,
    string? InstalledVersion,
    DateTime? InstalledDate,
    string? InstalledProvider,
    string? RecommendedTitle,
    string? RecommendedVersion,
    DateTime? RecommendedDate,
    string? RecommendedSource,
    bool AutoInstallAllowed,
    string? BlockedReason,
    IReadOnlyList<string> Notes)
{
    public static DeviceAnalysisSummary From(DeviceAnalysis a) => new(
        a.Device.InstanceId,
        a.Device.DisplayName,
        Hardware.DeviceClassifier.CategoryDisplayName(a.Device.Category),
        DriverAnalyzer.StatusDisplayName(a.Status),
        a.Identification.Explanation,
        a.Device.Driver?.Version,
        a.Device.Driver?.Date,
        a.Device.Driver?.Provider,
        a.Recommended?.Title,
        a.Recommended?.Version?.ToString(),
        a.Recommended?.Date,
        a.Recommended?.SourceName,
        a.AutoInstallAllowed,
        a.AutoInstallBlockedReason,
        a.Notes);
}
