using System.Net.Http;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Sources.Vendor;

/// <summary>
/// Ein offizieller Hersteller-/OEM-Treiberkatalog. Implementierungen rufen ausschließlich
/// offizielle, maschinenlesbare Kataloge der Hersteller ab.
/// </summary>
public interface IVendorCatalog
{
    /// <summary>Herstellername (z. B. "Dell").</summary>
    string Vendor { get; }

    /// <summary>Ist dieser Katalog für dieses System zuständig (anhand des PC-Herstellers)?</summary>
    bool AppliesTo(SystemInfo system);

    /// <summary>Fragt den Katalog ab und liefert passende Treiberpakete für das System und seine Geräte.</summary>
    Task<IReadOnlyList<VendorDriverPackage>> QueryAsync(DriverSearchContext context, HttpClient http, CancellationToken ct);
}
