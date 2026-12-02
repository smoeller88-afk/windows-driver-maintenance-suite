using DriverSuite.Core.Inf;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Install;

public sealed record PackageConfirmation(bool Confirmed, string? InfPath, InfMatch? Match, InfDriverPackage? Package, string Message);

/// <summary>
/// Bestätigt nach dem Download/Entpacken, dass ein Paket tatsächlich eine INF enthält,
/// die die Hardware-ID des Geräts für dieses Betriebssystem unterstützt.
/// Ohne Bestätigung wird nicht installiert (Sicherheitsregel 13).
/// </summary>
public static class PackageConfirmer
{
    public static PackageConfirmation Confirm(DeviceInfo device, OsInfo os, string extractedFolder)
    {
        if (!Directory.Exists(extractedFolder))
            return new(false, null, null, null, "Entpackter Paketordner nicht gefunden.");
        var infs = Directory.EnumerateFiles(extractedFolder, "*.inf", new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive }).ToList();
        if (infs.Count == 0) return new(false, null, null, null, "Das Paket enthält keine INF-Datei (kein installierbarer Treiber).");

        PackageConfirmation? best = null;
        var declaredButNotApplicable = false;
        foreach (var inf in infs)
        {
            InfDriverPackage pkg;
            try { pkg = InfDriverPackage.Load(inf); }
            catch (Exception ex) { best ??= new(false, inf, null, null, $"INF nicht lesbar: {ex.Message}"); continue; }

            var models = pkg.GetModels(os);
            var m = DriverMatcher.Match(device, models);
            if (m is null)
            {
                // Hinweis, falls die ID nur für andere Windows-Versionen/Architekturen deklariert ist
                var anyOs = new OsInfo { Architecture = os.Architecture, Major = 99, Build = 99999, ProductType = os.ProductType };
                if (DriverMatcher.Match(device, pkg.GetModels(anyOs)) is not null) declaredButNotApplicable = true;
                continue;
            }
            var catalog = pkg.CatalogFileFor(os);
            if (string.IsNullOrWhiteSpace(catalog) || !File.Exists(Path.Combine(Path.GetDirectoryName(inf)!, catalog)))
            {
                best ??= new(false, inf, m, pkg, "Das Paket enthält keine Katalogdatei (.cat). Unsignierte Pakete werden nicht installiert.");
                continue;
            }
            if (best is null || !best.Confirmed || (best.Match is { } bm && m.Rank < bm.Rank))
                best = new(true, inf, m, pkg, $"Paket bestätigt: {Path.GetFileName(inf)} unterstützt {m.MatchedDeviceId}.");
        }
        return best ?? new(false, null, null, null, declaredButNotApplicable
            ? "Das Paket unterstützt dieses Gerät nur unter einer anderen Windows-Version. Installation abgelehnt."
            : "Keine INF im Paket unterstützt die Hardware-IDs dieses Geräts. Installation abgelehnt.");
    }
}
