using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Matching;

public enum DriverSourceKind
{
    /// <summary>Windows Update (Windows Update Agent API) – Microsoft-signiert, von Windows für diesen PC ausgewählt.</summary>
    WindowsUpdate,
    /// <summary>Microsoft Update-Katalog (catalog.update.microsoft.com).</summary>
    MicrosoftUpdateCatalog,
    /// <summary>Lokales Treiberarchiv / Ordner mit INF-Paketen (offline).</summary>
    LocalRepository,
    /// <summary>Offizielle Herstellerquelle (OEM-/Chiphersteller-Katalog).</summary>
    Vendor,
}

public enum MatchKind
{
    /// <summary>Exakte Hardware-ID inkl. Subsystem (OEM-spezifisch).</summary>
    HardwareIdWithSubsystem,
    /// <summary>Exakte Hardware-ID ohne Subsystem.</summary>
    HardwareId,
    /// <summary>Nur über eine kompatible (generische) ID.</summary>
    CompatibleId,
    /// <summary>Quelle liefert noch keine bestätigte ID (z. B. Katalogsuche vor dem Download).</summary>
    Unconfirmed,
}

public enum SignatureState
{
    /// <summary>Noch nicht geprüft – Installation erst nach erfolgreicher Prüfung.</summary>
    NotVerified,
    /// <summary>Durch Windows Hardware Compatibility Publisher (WHQL) signiert.</summary>
    WhqlSigned,
    /// <summary>Gültige Authenticode-Signatur eines vertrauenswürdigen Herausgebers (Attestation/Hersteller).</summary>
    TrustedSigned,
    /// <summary>Microsoft liefert und signiert über Windows Update; Windows prüft bei Installation.</summary>
    WindowsUpdateTrusted,
    Unsigned,
    Invalid,
}

/// <summary>Ein möglicher Treiber für ein konkretes Gerät aus einer bestimmten Quelle.</summary>
public sealed class DriverCandidate
{
    public required string DeviceInstanceId { get; init; }
    public required DriverSourceKind Source { get; init; }
    public required string SourceName { get; init; }
    public required string Title { get; init; }
    public string? Provider { get; init; }
    public DriverVersion? Version { get; init; }
    public DateTime? Date { get; init; }
    public string? DriverClass { get; init; }
    public string? MatchedId { get; set; }
    public MatchKind MatchKind { get; set; }
    /// <summary>Position der passenden ID in der Geräte-ID-Liste (Hardware-IDs zuerst). Kleiner ist besser.</summary>
    public int MatchRank { get; set; } = int.MaxValue;
    public bool? OsApplicable { get; set; }
    public SignatureState Signature { get; set; }
    public string? SignerName { get; set; }
    public bool IsFirmware { get; init; }
    /// <summary>Von der Quelle als optional gekennzeichnet (z. B. Windows Update "BrowseOnly").</summary>
    public bool MarkedOptional { get; init; }

    // Quellenspezifische Bezugsdaten
    public string? LocalInfPath { get; set; }
    public string? UpdateId { get; init; }
    public string? DownloadUrl { get; set; }
    public string? Sha256Base64 { get; set; }
    public string? Sha1Base64 { get; set; }
    /// <summary>MD5 (hex) aus einem Herstellerkatalog, falls vorhanden (nur Integritätshinweis).</summary>
    public string? Md5Hex { get; set; }
    /// <summary>Art des Herstellerpakets (nur für Quelle "Vendor").</summary>
    public Sources.Vendor.VendorInstallerKind? VendorInstaller { get; init; }
    /// <summary>Offiziell dokumentierte Silent-Parameter eines Hersteller-EXE (sonst null).</summary>
    public string? SilentInstallArgs { get; init; }
    /// <summary>Offizielle Hersteller-/Supportseite zum Paket.</summary>
    public string? InfoUrl { get; init; }
    public long? SizeBytes { get; init; }
    public IReadOnlyList<string> Products { get; init; } = [];
    public string? Classification { get; init; }
    public string? InfSection { get; set; }

    public bool IsDownloaded => LocalInfPath is not null;

    public override string ToString() => $"{Title} {Version} ({SourceName})";
}
