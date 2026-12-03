using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Sources.Vendor;

/// <summary>Art des Installationspakets einer Herstellerquelle.</summary>
public enum VendorInstallerKind
{
    /// <summary>INF-basiertes Paket – über pnputil installierbar.</summary>
    Inf,
    /// <summary>Ausführbarer Hersteller-Installer (EXE), ggf. mit dokumentierten Silent-Parametern.</summary>
    Exe,
    /// <summary>Unbekannt.</summary>
    Unknown,
}

/// <summary>
/// Ein Treiberpaket aus einem offiziellen Hersteller-/OEM-Katalog. Enthält die offizielle
/// Download-URL und – soweit der Katalog sie liefert – eine Prüfsumme. Die tatsächliche
/// Hardware-Zuordnung wird (wie bei den anderen Quellen) vor einer Installation bestätigt.
/// </summary>
public sealed class VendorDriverPackage
{
    public required string Vendor { get; init; }
    public required string Title { get; init; }
    public DriverVersion? Version { get; init; }
    public DateTime? ReleaseDate { get; init; }
    public string? Category { get; init; }
    public required Uri DownloadUrl { get; init; }
    public VendorInstallerKind InstallerKind { get; init; } = VendorInstallerKind.Unknown;
    /// <summary>Offiziell dokumentierte Silent-Parameter (nur gesetzt, wenn der Hersteller sie dokumentiert).</summary>
    public string? SilentInstallArgs { get; init; }
    /// <summary>MD5 (hex) aus dem Katalog, falls vorhanden – dient nur als Integritätshinweis des Katalogs.</summary>
    public string? Md5Hex { get; init; }
    public string? Sha256Base64 { get; init; }
    public long? SizeBytes { get; init; }
    /// <summary>Von diesem Paket adressierte Hardware-IDs (PnP-IDs), falls der Katalog sie nennt.</summary>
    public IReadOnlyList<string> PnpIds { get; init; } = [];
    /// <summary>Vom Katalog genannte OEM-System-IDs (z. B. Dell systemID / Lenovo MTM), für modellbasierten Abgleich.</summary>
    public IReadOnlyList<string> SupportedSystemIds { get; init; } = [];
    public string? InfoUrl { get; init; }
}
