namespace DriverSuite.Core.WindowsUpdates;

/// <summary>
/// Klassifiziert Windows-Updates anhand ihrer Kategorien und Eigenschaften. Reine Logik, ohne Windows –
/// damit sind Erkennung von Sicherheits-, Qualitäts-, Funktions-, Defender- und .NET-Updates testbar.
/// </summary>
public static class WindowsUpdateClassifier
{
    public static WindowsUpdateItem Classify(WuRawUpdate u)
    {
        var cats = u.Categories;
        bool Has(string needle) => cats.Any(c => c.Contains(needle, StringComparison.OrdinalIgnoreCase))
                                   || u.Title.Contains(needle, StringComparison.OrdinalIgnoreCase);

        bool isDefender = Has("Defender") || Has("Antivirus") || Has("Antimalware") || Has("Security Intelligence");
        bool isDotNet = Has(".NET") || Has("dotnet");
        bool isDriver = cats.Any(c => c.Equals("Drivers", StringComparison.OrdinalIgnoreCase));
        bool isFeature = cats.Any(c => c.Contains("Feature Pack", StringComparison.OrdinalIgnoreCase)
                                       || c.Contains("Upgrades", StringComparison.OrdinalIgnoreCase))
                         || u.Title.Contains("Feature update", StringComparison.OrdinalIgnoreCase)
                         || u.Title.Contains("Funktionsupdate", StringComparison.OrdinalIgnoreCase);
        bool isSecurity = cats.Any(c => c.Contains("Security Updates", StringComparison.OrdinalIgnoreCase)
                                        || c.Contains("Critical Updates", StringComparison.OrdinalIgnoreCase))
                          || u.Title.Contains("Security Update", StringComparison.OrdinalIgnoreCase)
                          || u.MsrcSeverityRank is > 0;
        bool isQuality = !isFeature && (cats.Any(c => c.Contains("Updates", StringComparison.OrdinalIgnoreCase))
                                        || u.Title.Contains("Cumulative Update", StringComparison.OrdinalIgnoreCase));

        // Priorität der Einordnung: Funktion > Sicherheit > Defender > .NET > Qualität > Treiber > Sonstiges.
        WuKind kind =
            isFeature ? WuKind.Feature :
            isSecurity ? WuKind.Security :
            isDefender ? WuKind.Defender :
            isDotNet ? WuKind.DotNet :
            isQuality ? WuKind.Quality :
            isDriver ? WuKind.Driver :
            WuKind.Other;

        return new WindowsUpdateItem
        {
            UpdateId = u.UpdateId,
            Title = u.Title,
            Kind = kind,
            IsSecurity = isSecurity,
            IsOptional = u.BrowseOnly && !u.IsMandatory,
            RebootRequired = u.RebootRequired,
            SizeBytes = u.MaxDownloadBytes,
            KbArticleIds = u.KbArticleIds,
        };
    }

    public static IReadOnlyList<WindowsUpdateItem> ClassifyAll(IEnumerable<WuRawUpdate> updates) =>
        updates.Select(Classify).ToList();
}
