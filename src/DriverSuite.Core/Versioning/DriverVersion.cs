using System.Globalization;

namespace DriverSuite.Core.Versioning;

/// <summary>
/// Treiberversion im Windows-Format w.x.y.z (jeweils 0–65535).
/// Fehlende Teile werden als 0 behandelt, wie es auch Windows bei DriverVer tut.
/// </summary>
public readonly record struct DriverVersion(ushort Major, ushort Minor, ushort Build, ushort Revision) : IComparable<DriverVersion>
{
    public static bool TryParse(string? text, out DriverVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split('.');
        if (parts.Length is < 1 or > 4) return false;
        Span<ushort> v = stackalloc ushort[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!ushort.TryParse(parts[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out v[i])) return false;
        }
        version = new DriverVersion(v[0], v[1], v[2], v[3]);
        return true;
    }

    public static DriverVersion? ParseOrNull(string? text) => TryParse(text, out var v) ? v : null;

    public ulong ToUInt64() => ((ulong)Major << 48) | ((ulong)Minor << 32) | ((ulong)Build << 16) | Revision;

    public int CompareTo(DriverVersion other) => ToUInt64().CompareTo(other.ToUInt64());
    public static bool operator <(DriverVersion a, DriverVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(DriverVersion a, DriverVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(DriverVersion a, DriverVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(DriverVersion a, DriverVersion b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Build}.{Revision}";
}

public static class DriverDate
{
    /// <summary>Liest das DriverVer-Datum im Format mm/dd/yyyy (INF) oder ISO.</summary>
    public static DateTime? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string[] formats = ["M/d/yyyy", "MM/dd/yyyy", "M-d-yyyy", "MM-dd-yyyy", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "dd.MM.yyyy", "d.M.yyyy"];
        return DateTime.TryParseExact(text.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? DateTime.SpecifyKind(d.Date, DateTimeKind.Utc)
            : null;
    }
}
