using System.Net.Http;
using DriverSuite.Core.Matching;

namespace DriverSuite.Core.Sources.Vendor;

/// <summary>
/// Treiberquelle über offizielle Hersteller-/OEM-Kataloge. Fragt die für das System zuständigen
/// Kataloge ab und erzeugt Kandidaten für Geräte, deren Hardware-ID ein Katalogpaket adressiert.
/// Die eigentliche Zuordnung wird – wie bei den anderen Quellen – vor einer Installation bestätigt.
/// </summary>
public sealed class VendorCatalogSource(HttpClient http, IReadOnlyList<IVendorCatalog> catalogs) : IDriverSource
{
    public string Name => "Offizielle Herstellerkataloge";
    public DriverSourceKind Kind => DriverSourceKind.Vendor;
    public bool RequiresInternet => true;

    public async Task<IReadOnlyList<DriverCandidate>> FindAsync(DriverSearchContext context, CancellationToken ct)
    {
        var results = new List<DriverCandidate>();
        foreach (var catalog in catalogs.Where(c => c.AppliesTo(context.System)))
        {
            ct.ThrowIfCancellationRequested();
            context.Status?.Report($"Herstellerkatalog: {catalog.Vendor}");
            IReadOnlyList<VendorDriverPackage> packages;
            try { packages = await catalog.QueryAsync(context, http, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                context.Status?.Report($"{catalog.Vendor}-Katalog nicht abrufbar: {ex.Message}");
                continue;
            }
            foreach (var pkg in packages)
                results.AddRange(ToCandidates(pkg, context));
        }
        return results;
    }

    /// <summary>Wandelt ein Katalogpaket in Gerätekandidaten um – nur für Geräte mit passender Hardware-ID.</summary>
    public static IEnumerable<DriverCandidate> ToCandidates(VendorDriverPackage pkg, DriverSearchContext context)
    {
        foreach (var device in context.Devices)
        {
            if (!device.IsPresent) continue;
            int? bestRank = null;
            string? bestId = null;
            foreach (var pnp in pkg.PnpIds)
            {
                var r = DriverMatcher.RankOf(device, pnp);
                if (r is not null && (bestRank is null || r < bestRank)) { bestRank = r; bestId = pnp; }
            }
            if (bestRank is null || bestId is null) continue;
            yield return new DriverCandidate
            {
                DeviceInstanceId = device.InstanceId,
                Source = DriverSourceKind.Vendor,
                SourceName = $"{pkg.Vendor} (offizieller Katalog)",
                Title = pkg.Title,
                Provider = pkg.Vendor,
                Version = pkg.Version,
                Date = pkg.ReleaseDate,
                DriverClass = pkg.Category,
                MatchedId = bestId,
                MatchKind = DriverMatcher.KindOf(device, bestId, bestRank.Value),
                MatchRank = bestRank.Value,
                OsApplicable = true,
                Signature = SignatureState.NotVerified,
                DownloadUrl = pkg.DownloadUrl.ToString(),
                Md5Hex = pkg.Md5Hex,
                Sha256Base64 = pkg.Sha256Base64,
                SizeBytes = pkg.SizeBytes,
                VendorInstaller = pkg.InstallerKind,
                SilentInstallArgs = pkg.SilentInstallArgs,
                InfoUrl = pkg.InfoUrl,
            };
        }
    }
}
