using System.Xml.Linq;
using DriverSuite.Core.Models;
using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Sources.Vendor;

/// <summary>
/// Parst den offiziellen Dell-Command-Update-Katalog (SoftwareComponents aus CatalogPC.xml).
/// Rein funktional und daher unter Linux testbar; das Abrufen/Entpacken des CAB-Katalogs
/// erfolgt in der Windows-Schicht.
/// </summary>
public static class DellCatalogParser
{
    private const string DefaultBase = "downloads.dell.com";

    /// <summary>Liest alle Treiber-SoftwareComponents aus dem Katalog-XML.</summary>
    public static IReadOnlyList<VendorDriverPackage> Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var manifest = doc.Root ?? throw new FormatException("Leerer Dell-Katalog.");
        var baseLocation = (string?)manifest.Attribute("baseLocation");
        if (string.IsNullOrWhiteSpace(baseLocation)) baseLocation = DefaultBase;

        var list = new List<VendorDriverPackage>();
        foreach (var sc in Descendants(manifest, "SoftwareComponent"))
        {
            var componentType = ElementDisplayValue(sc, "ComponentType");
            // Nur Treiber; Firmware/BIOS/Anwendungen hier bewusst ausklammern (nur mit Zustimmung bzw. außerhalb).
            if (!string.Equals(componentType, "DRVR", StringComparison.OrdinalIgnoreCase)) continue;

            var path = (string?)sc.Attribute("path");
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (!Uri.TryCreate($"https://{baseLocation.TrimEnd('/')}/{path.TrimStart('/')}", UriKind.Absolute, out var url)) continue;

            var pnpIds = Descendants(sc, "PnPID")
                .Select(e => ((string?)e)?.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var systemIds = Descendants(sc, "Model")
                .Select(m => (string?)m.Attribute("systemID"))
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.ToUpperInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            list.Add(new VendorDriverPackage
            {
                Vendor = "Dell",
                Title = DisplayOf(sc, "Name") ?? Path.GetFileName(path),
                Version = DriverVersion.ParseOrNull((string?)sc.Attribute("vendorVersion") ?? (string?)sc.Attribute("dellVersion")),
                ReleaseDate = ParseDate((string?)sc.Attribute("dateTime")),
                Category = DisplayOf(sc, "Category"),
                DownloadUrl = url,
                InstallerKind = VendorInstallerKind.Exe,
                Md5Hex = (string?)sc.Attribute("hashMD5"),
                SizeBytes = long.TryParse((string?)sc.Attribute("size"), out var sz) ? sz : null,
                PnpIds = pnpIds,
                SupportedSystemIds = systemIds,
                InfoUrl = "https://www.dell.com/support/home/de-de",
            });
        }
        return list;
    }

    /// <summary>true, wenn das Paket für das angegebene OEM-System gilt (systemID-Abgleich; leer = keine Einschränkung).</summary>
    public static bool AppliesToSystem(VendorDriverPackage pkg, SystemInfo system)
    {
        if (pkg.SupportedSystemIds.Count == 0) return true;
        var sku = system.SystemSku?.Trim();
        if (string.IsNullOrWhiteSpace(sku)) return false;
        // Dell systemID ist i. d. R. ein 4-stelliger Code, der im SKU vorkommt.
        return pkg.SupportedSystemIds.Any(id =>
            sku.Contains(id, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(id, sku, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<XElement> Descendants(XElement root, string localName) =>
        root.Descendants().Where(e => string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase));

    private static XElement? Child(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Wert aus &lt;X&gt;&lt;Display&gt;…&lt;/Display&gt;&lt;/X&gt; (deutsche/englische Anzeige).</summary>
    private static string? DisplayOf(XElement parent, string localName)
    {
        var el = Child(parent, localName);
        if (el is null) return null;
        var display = Child(el, "Display");
        return (display is not null ? (string?)display : (string?)el)?.Trim();
    }

    /// <summary>Attributwert "value" eines Kindelements (z. B. ComponentType value="DRVR").</summary>
    private static string? ElementDisplayValue(XElement parent, string localName) =>
        (string?)Child(parent, localName)?.Attribute("value");

    private static DateTime? ParseDate(string? s) =>
        DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Date : null;
}
