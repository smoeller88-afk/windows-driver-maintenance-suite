using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using DriverSuite.Windows.Platform;

namespace DriverSuite.Windows.Drivers;

/// <summary>Ein Eintrag aus `pnputil /enum-drivers` (ein im Treiberspeicher veröffentlichtes Drittanbieterpaket).</summary>
public sealed record EnumeratedDriver(string PublishedName, string? OriginalName, string? Provider, string? ClassName, Guid? ClassGuid, string? Version, DateTime? Date, string? Signer);

/// <summary>
/// Liest den Treiberspeicher über `pnputil /enum-drivers`. Die Auswertung erfolgt feldweise anhand
/// der Werte (oemNN.inf, Datumsformat, GUID), nicht anhand der sprachabhängigen Beschriftungen.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class PnpUtilEnum
{
    public static async Task<IReadOnlyList<EnumeratedDriver>> ListAsync(CancellationToken ct)
    {
        var r = await ProcessRunner.RunAsync(ProcessRunner.SystemTool("pnputil.exe"), ["/enum-drivers"], TimeSpan.FromMinutes(3), ct).ConfigureAwait(false);
        return Parse(r.Output);
    }

    public static IReadOnlyList<EnumeratedDriver> Parse(string output)
    {
        var list = new List<EnumeratedDriver>();
        foreach (var block in Regex.Split(output, @"\r?\n\r?\n"))
        {
            var published = OemInf().Match(block);
            if (!published.Success) continue;
            var lines = block.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

            // Reihenfolge laut pnputil: Published Name, Original Name, Provider Name, Class Name, Class GUID, Driver Version, Signer Name
            string? original = null, provider = null, className = null, version = null, signer = null;
            Guid? guid = null; DateTime? date = null;
            foreach (var line in lines.Skip(1))
            {
                var parts = line.Split(':', 2);
                if (parts.Length < 2) continue;
                var v = parts[1].Trim();
                if (guid is null && Guid.TryParse(v.Trim('{', '}'), out var g)) { guid = g; continue; }
                var dv = DriverVerLine().Match(v);
                if (dv.Success) { date = ParseDate(dv.Groups[1].Value); version = dv.Groups[2].Value; continue; }
                if (v.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) && original is null) { original = v; continue; }
                if (provider is null) provider = v;
                else if (className is null) className = v;
                else signer ??= v;
            }
            list.Add(new EnumeratedDriver(published.Value.ToLowerInvariant(), original, provider, className, guid, version, date, signer));
        }
        return list;
    }

    private static DateTime? ParseDate(string s) =>
        DateTime.TryParse(s, System.Globalization.CultureInfo.CurrentCulture, System.Globalization.DateTimeStyles.None, out var d)
        || DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? d.Date : null;

    [GeneratedRegex(@"\boem\d+\.inf\b", RegexOptions.IgnoreCase)]
    private static partial Regex OemInf();

    [GeneratedRegex(@"(\d{1,2}[./]\d{1,2}[./]\d{4})\s+(\d+\.\d+\.\d+\.\d+)")]
    private static partial Regex DriverVerLine();
}
