using System.Text.RegularExpressions;

namespace DriverSuite.Core.Hardware;

/// <summary>
/// Zerlegt Windows-Hardware-IDs wie
/// PCI\VEN_8086&amp;DEV_15F3&amp;SUBSYS_86721043&amp;REV_03,
/// USB\VID_046D&amp;PID_C52B&amp;MI_00 oder HDAUDIO\FUNC_01&amp;VEN_10EC&amp;DEV_0897&amp;SUBSYS_1043874F.
/// </summary>
public sealed partial record HardwareId
{
    public required string Raw { get; init; }
    public required string Bus { get; init; }
    public string? VendorId { get; init; }
    public string? DeviceId { get; init; }
    /// <summary>SUBSYS-Feld (8 Hex-Zeichen: Subsystem-Device + Subsystem-Vendor).</summary>
    public string? SubsystemId { get; init; }
    public string? SubsystemVendorId => SubsystemId is { Length: 8 } s ? s[4..] : null;
    public string? SubsystemDeviceId => SubsystemId is { Length: 8 } s ? s[..4] : null;
    public string? Revision { get; init; }
    public string? Interface { get; init; }
    public string? ClassCode { get; init; }

    public bool HasSubsystem => SubsystemId is not null;

    /// <summary>Ist die ID spezifisch genug, um ein Geraet eindeutig zu identifizieren?</summary>
    public bool IsSpecific => VendorId is not null && DeviceId is not null;

    public static HardwareId Parse(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var trimmed = raw.Trim();
        var sep = trimmed.IndexOf('\\');
        var bus = sep > 0 ? trimmed[..sep].ToUpperInvariant() : trimmed.ToUpperInvariant();
        var rest = sep > 0 ? trimmed[(sep + 1)..] : string.Empty;

        string? Field(params string[] keys)
        {
            foreach (var key in keys)
            {
                var m = Regex.Match(rest, $@"(?:^|&){key}_([0-9A-Za-z]+)", RegexOptions.IgnoreCase);
                if (m.Success) return m.Groups[1].Value.ToUpperInvariant();
            }
            return null;
        }

        string? vendor = Field("VEN", "VID");
        string? device = Field("DEV", "PID");
        // ACPI-IDs wie ACPI\VEN_INT&DEV_33A1 oder ACPI\INT33A1
        if (bus == "ACPI" && vendor is null && rest.Length >= 7 && !rest.Contains('&'))
        {
            var m = AcpiShortId().Match(rest);
            if (m.Success) { vendor = m.Groups[1].Value.ToUpperInvariant(); device = m.Groups[2].Value.ToUpperInvariant(); }
        }

        return new HardwareId
        {
            Raw = trimmed,
            Bus = bus,
            VendorId = vendor,
            DeviceId = device,
            SubsystemId = Field("SUBSYS"),
            Revision = Field("REV"),
            Interface = Field("MI"),
            ClassCode = Field("CC"),
        };
    }

    /// <summary>Vergleicht zwei IDs wie Windows: ohne Beachtung der Gross-/Kleinschreibung.</summary>
    public static bool IdEquals(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^([A-Z]{3,4})([0-9A-F]{4})$", RegexOptions.IgnoreCase)]
    private static partial Regex AcpiShortId();
}
