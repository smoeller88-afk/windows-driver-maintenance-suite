using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using DriverSuite.Core.Models;
using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Sources;

public sealed record CatalogEntry(
    string UpdateId,
    string Title,
    IReadOnlyList<string> Products,
    string Classification,
    DateTime? LastUpdated,
    DriverVersion? Version,
    long? SizeBytes);

public sealed record CatalogFile(string Url, string? Sha1Base64, string? Sha256Base64, string FileName);

/// <summary>
/// Parser für die HTML-Antworten des Microsoft Update-Katalogs (Search.aspx, DownloadDialog.aspx).
/// Bewusst tolerant gegenüber Sprache (de/en) und Leerraum.
/// </summary>
public static partial class MicrosoftUpdateCatalogParser
{
    public static IReadOnlyList<CatalogEntry> ParseSearchResults(string html)
    {
        var list = new List<CatalogEntry>();
        foreach (Match row in RowRegex().Matches(html))
        {
            var id = row.Groups["id"].Value;
            var body = row.Groups["body"].Value;
            string Cell(int c)
            {
                var m = Regex.Match(body, $@"id=""{Regex.Escape(id)}_C{c}_R\d+""[^>]*>(?<v>.*?)</td>", RegexOptions.Singleline);
                return m.Success ? Clean(m.Groups["v"].Value) : string.Empty;
            }
            var title = Cell(1);
            if (title.Length == 0) continue;
            var products = Cell(2);
            var sizeMatch = Regex.Match(body, $@"id=""{Regex.Escape(id)}_originalSize""[^>]*>(\d+)<");
            list.Add(new CatalogEntry(
                id,
                title,
                SplitProducts(products),
                Cell(3),
                ParseDate(Cell(4)),
                DriverVersion.ParseOrNull(Cell(5)),
                sizeMatch.Success ? long.Parse(sizeMatch.Groups[1].Value, CultureInfo.InvariantCulture) : null));
        }
        return list;
    }

    public static IReadOnlyList<CatalogFile> ParseDownloadDialog(string html)
    {
        var files = new Dictionary<string, Dictionary<string, string>>();
        foreach (Match m in DownloadFieldRegex().Matches(html))
        {
            var key = m.Groups["u"].Value + ":" + m.Groups["f"].Value;
            if (!files.TryGetValue(key, out var d)) files[key] = d = new(StringComparer.OrdinalIgnoreCase);
            d[m.Groups["prop"].Value] = m.Groups["v"].Value;
        }
        return files.Values
            .Where(d => d.ContainsKey("url"))
            .Select(d => new CatalogFile(d["url"], d.GetValueOrDefault("digest"), d.GetValueOrDefault("sha256"),
                d.GetValueOrDefault("fileName") ?? Path.GetFileName(new Uri(d["url"]).AbsolutePath)))
            .ToList();
    }

    /// <summary>
    /// Prüft anhand der Produktliste ("Windows 11 Client, version 24H2 and later, Servicing Drivers"),
    /// ob ein Eintrag für das Betriebssystem gedacht ist. null = nicht bestimmbar.
    /// </summary>
    public static bool? AppliesTo(IReadOnlyList<string> products, OsInfo os)
    {
        bool anyRecognized = false;
        foreach (var p in products)
        {
            var isWin11 = p.Contains("Windows 11", StringComparison.OrdinalIgnoreCase);
            var isWin10 = p.Contains("Windows 10", StringComparison.OrdinalIgnoreCase);
            var genericClient = p.StartsWith("Windows - Client", StringComparison.OrdinalIgnoreCase);
            if (!isWin10 && !isWin11 && !genericClient) continue;
            anyRecognized = true;
            var minBuild = MinBuildFromProduct(p, isWin11);
            var andLater = p.Contains("and later", StringComparison.OrdinalIgnoreCase) || p.Contains("und höher", StringComparison.OrdinalIgnoreCase) || !p.Contains("version", StringComparison.OrdinalIgnoreCase);
            if (isWin11 && !os.IsWindows11) continue;
            if (isWin10 && os.IsWindows11 && !andLater) continue;
            if (minBuild is null) return true;
            if (andLater ? os.Build >= minBuild : BuildFamily(os.Build) == BuildFamily(minBuild.Value)) return true;
        }
        return anyRecognized ? false : null;
    }

    private static readonly Dictionary<string, int> Win10Versions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1507"] = 10240, ["1511"] = 10586, ["1607"] = 14393, ["1703"] = 15063, ["1709"] = 16299, ["1803"] = 17134,
        ["1809"] = 17763, ["1903"] = 18362, ["1909"] = 18363, ["2004"] = 19041, ["20H2"] = 19042, ["21H1"] = 19043,
        ["21H2"] = 19044, ["22H2"] = 19045,
    };
    private static readonly Dictionary<string, int> Win11Versions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["21H2"] = 22000, ["22H2"] = 22621, ["23H2"] = 22631, ["24H2"] = 26100, ["25H2"] = 26200,
    };

    private static int? MinBuildFromProduct(string product, bool win11)
    {
        var m = Regex.Match(product, @"version\s+(\w{4})", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var key = m.Groups[1].Value;
        var generic = product.StartsWith("Windows - Client", StringComparison.OrdinalIgnoreCase);
        if (win11 || generic) { if (Win11Versions.TryGetValue(key, out var b)) return b; }
        return Win10Versions.TryGetValue(key, out var b10) ? b10 : null;
    }

    // Windows 10 19041–19045 teilen sich eine Codebasis, ebenso 22621/22631 und 26100/26200.
    private static int BuildFamily(int build) => build switch
    {
        >= 19041 and <= 19045 => 19041,
        22621 or 22631 => 22621,
        26100 or 26200 => 26100,
        _ => build,
    };

    public static IReadOnlyList<string> SplitProducts(string products)
    {
        // Produkte sind kommagetrennt, enthalten aber selbst Kommas ("Windows 11 Client, version 24H2 and later, Servicing Drivers").
        // Zusammengehörige Teile werden wieder vereint: neue Produkte beginnen mit "Windows".
        var parts = products.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        var result = new List<string>();
        foreach (var p in parts)
        {
            if (p.StartsWith("Windows", StringComparison.OrdinalIgnoreCase) || result.Count == 0) result.Add(p);
            else result[^1] += ", " + p;
        }
        return result;
    }

    private static DateTime? ParseDate(string s)
    {
        string[] formats = ["M/d/yyyy", "d.M.yyyy", "dd.MM.yyyy", "yyyy-MM-dd"];
        return DateTime.TryParseExact(s.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d.Date : null;
    }

    private static string Clean(string html) =>
        WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, "<[^>]+>", " "), @"\s+", " ")).Trim();

    [GeneratedRegex(@"<tr\s+id=""(?<id>[0-9a-fA-F\-]{36})_R\d+""[^>]*>(?<body>.*?)</tr>", RegexOptions.Singleline)]
    private static partial Regex RowRegex();

    [GeneratedRegex(@"downloadInformation\[(?<u>\d+)\]\.files\[(?<f>\d+)\]\.(?<prop>\w+)\s*=\s*'(?<v>[^']*)'")]
    private static partial Regex DownloadFieldRegex();
}
