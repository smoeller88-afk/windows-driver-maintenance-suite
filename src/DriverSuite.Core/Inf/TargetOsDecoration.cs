using DriverSuite.Core.Models;

namespace DriverSuite.Core.Inf;

/// <summary>
/// INF-Plattformerweiterung: NT[Architektur][.[OSMajor][.[OSMinor][.[ProductType][.[SuiteMask][.[BuildNumber]]]]]]
/// Beispiel: NTamd64.10.0...19041 (Windows 10 2004 und neuer, x64).
/// </summary>
public sealed record TargetOsDecoration(string Raw, string? Architecture, int? Major, int? Minor, int? ProductType, int? SuiteMask, int? Build)
{
    public static TargetOsDecoration? Parse(string raw)
    {
        var s = raw.Trim();
        if (!s.StartsWith("NT", StringComparison.OrdinalIgnoreCase)) return null;
        var parts = s.Split('.');
        var archPart = parts[0][2..].ToLowerInvariant();
        string? arch = archPart switch
        {
            "" => null,
            "amd64" or "x86" or "arm64" or "arm" or "ia64" => archPart,
            _ => "invalid",
        };
        if (arch == "invalid") return null;
        int? P(int i)
        {
            if (parts.Length <= i || parts[i].Length == 0) return null;
            var t = parts[i];
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(t[2..], System.Globalization.NumberStyles.HexNumber, null, out var h) ? h : null;
            return int.TryParse(t, out var v) ? v : null;
        }
        return new TargetOsDecoration(s, arch, P(1), P(2), P(3), P(4), P(5));
    }

    /// <summary>Gilt diese Erweiterung für das angegebene Betriebssystem?</summary>
    public bool AppliesTo(OsInfo os)
    {
        if (Architecture is null)
        {
            // Undekorierte NT-Abschnitte werden unter 64-Bit-Windows für Models nicht verwendet.
            if (os.Architecture != "x86") return false;
        }
        else if (!string.Equals(Architecture, os.Architecture, StringComparison.OrdinalIgnoreCase)) return false;

        if (Major is { } maj)
        {
            if (os.Major < maj) return false;
            if (os.Major == maj && Minor is { } min && os.Minor < min) return false;
        }
        if (ProductType is { } pt && pt != os.ProductType) return false;
        if (Build is { } b && os.Build < b) return false;
        return true;
    }

    /// <summary>Spezifität für die Auswahl der am besten passenden Erweiterung.</summary>
    public (int, int, int, int, int) SortKey => (Major ?? 0, Minor ?? 0, Build ?? 0, ProductType is null ? 0 : 1, Architecture is null ? 0 : 1);
}
