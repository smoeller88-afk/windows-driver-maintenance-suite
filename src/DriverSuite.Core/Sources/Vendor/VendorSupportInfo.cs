using DriverSuite.Core.Hardware;
using DriverSuite.Core.Identification;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Sources.Vendor;

/// <summary>Grad der Anbindung einer Herstellerquelle.</summary>
public enum VendorConnection
{
    /// <summary>Offizieller, maschinenlesbarer Katalog angebunden (automatischer Abgleich).</summary>
    OfficialCatalog,
    /// <summary>Nur offizielle Supportseite verlinkt (noch kein automatischer Katalog).</summary>
    SupportPageOnly,
    /// <summary>Keine offizielle Quelle verfügbar.</summary>
    NotAvailable,
}

public sealed record VendorStatus(string Vendor, VendorConnection Connection, string? SupportUrl, string Note);

/// <summary>
/// Ehrliche Einordnung der Herstelleranbindung: welche Hersteller über einen offiziellen,
/// maschinenlesbaren Katalog angebunden sind und welche (noch) nur über ihre offizielle Supportseite.
/// Komponenten-Hersteller (Intel/AMD/NVIDIA) liefern ihre Treiber in EXE-Installern ohne dokumentierte,
/// stabile Hardware-ID→INF-Schnittstelle für eine unbeaufsichtigte Installation – das ist hier bewusst
/// nicht erraten, sondern als Einschränkung benannt.
/// </summary>
public static class VendorSupportInfo
{
    public static IReadOnlyList<VendorStatus> Statuses { get; } =
    [
        new("Dell", VendorConnection.OfficialCatalog, "https://www.dell.com/support/home/de-de",
            "Offizieller Dell-Command-Update-Katalog (CatalogPC): Abgleich über Modell (systemID) und Hardware-ID (PnPID)."),
        new("Intel", VendorConnection.SupportPageOnly, "https://www.intel.de/content/www/de/de/support/detect.html",
            "Kein offizieller, maschinenlesbarer Treiber-nach-Hardware-ID-Katalog mit unbeaufsichtigter INF-Installation; Intel verteilt EXE-Installer (Intel DSA). Vorerst nur offizielle Supportseite."),
        new("AMD", VendorConnection.SupportPageOnly, "https://www.amd.com/de/support",
            "Keine offizielle öffentliche Katalog-API; AMD verteilt EXE-Installer. Vorerst nur offizielle Supportseite."),
        new("NVIDIA", VendorConnection.SupportPageOnly, "https://www.nvidia.com/de-de/drivers/",
            "Offizielle Treibersuche liefert EXE-Installer; eine stabile, dokumentierte Hardware-ID→INF-Schnittstelle fehlt. Vorerst offizielle Treiberseite anhand der erkannten GPU."),
        new("HP", VendorConnection.SupportPageOnly, "https://support.hp.com/de-de/drivers",
            "HP-SoftPaq-Katalog ist CVA-/EXE-zentriert; eine verlässliche automatische Anbindung erfordert Verifikation auf echter Hardware. Vorerst nur offizielle Supportseite."),
        new("Lenovo", VendorConnection.SupportPageOnly, "https://pcsupport.lenovo.com/de/de",
            "Offizieller MTM-Katalog vorhanden (EXE-Installer); verlässliche Anbindung erst nach Verifikation auf echter Hardware. Vorerst nur offizielle Supportseite."),
    ];

    /// <summary>Status zum PC-Hersteller (OEM) des Systems.</summary>
    public static VendorStatus? ForSystem(SystemInfo system) =>
        string.IsNullOrWhiteSpace(system.Manufacturer) ? null
        : Statuses.FirstOrDefault(s => system.Manufacturer!.Contains(s.Vendor, StringComparison.OrdinalIgnoreCase));

    /// <summary>Offizielle Hersteller-Supportseite zu einem Gerät (nach PCI-Vendor-ID).</summary>
    public static VendorStatus? ForDevice(DeviceInfo device)
    {
        foreach (var raw in device.HardwareIds)
        {
            var v = VendorRegistry.Find(HardwareId.Parse(raw).VendorId);
            if (v is null) continue;
            return Statuses.FirstOrDefault(s => string.Equals(s.Vendor, v.Name, StringComparison.OrdinalIgnoreCase))
                   ?? new VendorStatus(v.Name, VendorConnection.SupportPageOnly, v.SupportUrl, "Offizielle Supportseite des Herstellers.");
        }
        return null;
    }
}
