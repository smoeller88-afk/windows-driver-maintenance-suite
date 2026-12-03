using System.Runtime.Versioning;
using DriverSuite.Core.Models;
using DriverSuite.Core.Sources;
using DriverSuite.Core.Sources.Vendor;
using DriverSuite.Windows.Drivers;

namespace DriverSuite.Windows.Sources;

/// <summary>
/// Offizieller Dell-Command-Update-Katalog (CatalogPC.cab von downloads.dell.com). Lädt und entpackt
/// den Katalog (Windows-CAB) und parst ihn mit dem plattformneutralen <see cref="DellCatalogParser"/>.
/// Der Katalog wird für 24 h zwischengespeichert. Nur für Dell-Systeme aktiv.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DellCommandUpdateCatalog(string cacheFolder) : IVendorCatalog
{
    public const string CatalogUrl = "https://downloads.dell.com/catalog/CatalogPC.cab";

    public string Vendor => "Dell";

    public bool AppliesTo(SystemInfo system) =>
        system.Manufacturer?.Contains("Dell", StringComparison.OrdinalIgnoreCase) == true;

    public async Task<IReadOnlyList<VendorDriverPackage>> QueryAsync(DriverSearchContext context, HttpClient http, CancellationToken ct)
    {
        Directory.CreateDirectory(cacheFolder);
        var cab = Path.Combine(cacheFolder, "CatalogPC.cab");
        if (!File.Exists(cab) || DateTime.UtcNow - File.GetLastWriteTimeUtc(cab) > TimeSpan.FromHours(24))
        {
            using var resp = await http.GetAsync(CatalogUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            await using var fs = new FileStream(cab, FileMode.Create, FileAccess.Write, FileShare.None);
            await resp.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
        }

        var extractDir = Path.Combine(cacheFolder, "extract");
        if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
        var (ok, msg) = await CabExtractor.ExtractAsync(cab, extractDir, ct).ConfigureAwait(false);
        if (!ok) throw new InvalidOperationException("Dell-Katalog konnte nicht entpackt werden: " + msg);

        var xmlPath = Directory.EnumerateFiles(extractDir, "*.xml", SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new FileNotFoundException("Keine Katalog-XML im Dell-CAB gefunden.");
        var xml = await File.ReadAllTextAsync(xmlPath, ct).ConfigureAwait(false);

        // Nur Pakete, die zum erkannten Modell (systemID) passen – reduziert die große Katalogmenge deutlich.
        return DellCatalogParser.Parse(xml)
            .Where(p => DellCatalogParser.AppliesToSystem(p, context.System))
            .ToList();
    }
}
