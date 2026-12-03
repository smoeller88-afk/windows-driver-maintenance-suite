using DriverSuite.Core.Hardware;

namespace DriverSuite.Core.Health;

public enum HealthCategory
{
    FaultyDevice,
    MissingDriver,
    OutdatedDriver,
    UnknownDevice,
    DriverSignature,
    SystemState,
    DiskSpace,
    Backup,
    Connectivity,
}

/// <summary>Ein einzelner, verständlich formulierter Befund mit konkreten Lösungsvorschlägen.</summary>
public sealed class HealthFinding
{
    public required HealthCategory Category { get; init; }
    public required ProblemSeverity Severity { get; init; }
    /// <summary>Kurze Überschrift, z. B. „Treiber fehlt: Netzwerkadapter".</summary>
    public required string Title { get; init; }
    /// <summary>Verständliche Erklärung in Alltagssprache.</summary>
    public required string Description { get; init; }
    /// <summary>Konkrete, umsetzbare Lösungsvorschläge.</summary>
    public List<string> Suggestions { get; init; } = [];
    /// <summary>Betroffenes Gerät/Objekt, falls zutreffend.</summary>
    public string? Subject { get; init; }
}

/// <summary>Gesamtergebnis des PC Health Checks.</summary>
public sealed class HealthReport
{
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public List<HealthFinding> Findings { get; } = [];
    public bool OfflineMode { get; init; }

    public int DeviceCount { get; init; }
    public int PresentDeviceCount { get; init; }

    /// <summary>Schlechteste Einzelbewertung = Gesamtbewertung.</summary>
    public ProblemSeverity Overall =>
        Findings.Count == 0 ? ProblemSeverity.None : Findings.Max(f => f.Severity);

    public int CountOf(ProblemSeverity s) => Findings.Count(f => f.Severity == s);

    public string Headline => Overall switch
    {
        ProblemSeverity.Error => "Es wurden Probleme gefunden, die Aufmerksamkeit erfordern.",
        ProblemSeverity.Warning => "Der PC funktioniert, es gibt aber Hinweise zur Beachtung.",
        ProblemSeverity.Info => "Der PC ist in Ordnung; einige Hinweise liegen vor.",
        _ => "Keine Probleme gefunden – der PC ist in einem guten Zustand.",
    };
}
