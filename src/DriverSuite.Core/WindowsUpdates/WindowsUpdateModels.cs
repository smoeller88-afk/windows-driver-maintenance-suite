namespace DriverSuite.Core.WindowsUpdates;

/// <summary>Rohbeschreibung eines Windows-Updates, von der Windows-Schicht (WUA) gefüllt.</summary>
public sealed record WuRawUpdate
{
    public required string UpdateId { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<string> Categories { get; init; } = [];
    public IReadOnlyList<string> KbArticleIds { get; init; } = [];
    public bool IsMandatory { get; init; }
    /// <summary>BrowseOnly = optionales Update, das nicht automatisch angeboten wird.</summary>
    public bool BrowseOnly { get; init; }
    public long MaxDownloadBytes { get; init; }
    public int? MsrcSeverityRank { get; init; }     // 0=keine,1=niedrig,2=mittel,3=hoch,4=kritisch
    public bool RebootRequired { get; init; }
}

public enum WuKind { Security, Quality, Feature, Driver, Defender, DotNet, Other }

/// <summary>Klassifiziertes, anzeigbares Windows-Update.</summary>
public sealed class WindowsUpdateItem
{
    public required string UpdateId { get; init; }
    public required string Title { get; init; }
    public WuKind Kind { get; init; }
    public bool IsSecurity { get; init; }
    public bool IsOptional { get; init; }
    public bool RebootRequired { get; init; }
    public long SizeBytes { get; init; }
    public IReadOnlyList<string> KbArticleIds { get; init; } = [];

    /// <summary>Funktionsupdates (große Feature-/Versions-Upgrades) nur nach ausdrücklicher Zustimmung.</summary>
    public bool RequiresConsent => Kind == WuKind.Feature;

    public string KindLabel => Kind switch
    {
        WuKind.Security => "Sicherheitsupdate",
        WuKind.Quality => "Qualitätsupdate",
        WuKind.Feature => "Funktionsupdate",
        WuKind.Driver => "Treiberupdate",
        WuKind.Defender => "Defender-Update",
        WuKind.DotNet => ".NET-Update",
        _ => "Update",
    };
}
