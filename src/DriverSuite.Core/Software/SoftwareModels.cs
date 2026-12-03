namespace DriverSuite.Core.Software;

public enum SoftwareSource { Registry, Msix, Winget, WindowsUpdate, Unknown }

/// <summary>Ein installiertes Programm.</summary>
public sealed class InstalledApp
{
    public required string Name { get; init; }
    /// <summary>Stabile Kennung: winget-Id, MSIX-Family-Name oder Uninstall-Schlüssel/ProductCode.</summary>
    public string? Id { get; init; }
    public string? Version { get; init; }
    public string? Publisher { get; init; }
    public SoftwareSource Source { get; init; } = SoftwareSource.Unknown;
    public string? InstallLocation { get; init; }
    /// <summary>true = Windows-/Systemkomponente oder Teil eines größeren Pakets (standardmäßig ausgeblendet).</summary>
    public bool IsSystemComponent { get; init; }
}

/// <summary>Ein verfügbares Programm-Update (aus einer offiziellen Quelle, i. d. R. winget).</summary>
public sealed class AppUpdate
{
    public required string Name { get; init; }
    public required string Id { get; init; }
    public string? CurrentVersion { get; init; }
    public string? AvailableVersion { get; init; }
    public SoftwareSource Source { get; init; } = SoftwareSource.Winget;
    /// <summary>Quelle, über die winget aktualisiert (z. B. "winget" oder "msstore").</summary>
    public string? WingetSource { get; init; }

    /// <summary>Automatisches, unbeaufsichtigtes Update möglich? Nur wenn eine Paketquelle bekannt ist und die Version bekannt ist.</summary>
    public bool CanAutoUpdate => !string.IsNullOrWhiteSpace(Id)
        && !string.Equals(AvailableVersion, "Unbekannt", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(AvailableVersion);
}
