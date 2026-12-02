using System.IO.Compression;
using System.Reflection;

namespace DriverSuite.Core.Identification;

/// <summary>
/// Parser für die Formate pci.ids und usb.ids (Hersteller → Gerät → Subsystem).
/// Die Datenbanken werden komprimiert eingebettet (Lizenz: GPLv2+ oder BSD-3, siehe THIRD_PARTY_NOTICES.md).
/// </summary>
public sealed class IdsDatabase
{
    private readonly Dictionary<string, string> _vendors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _subsystems = new(StringComparer.OrdinalIgnoreCase);

    public string? Version { get; private set; }
    public int VendorCount => _vendors.Count;
    public int DeviceCount => _devices.Count;

    public static IdsDatabase Parse(TextReader reader)
    {
        var db = new IdsDatabase();
        string? vendor = null, device = null;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("#"))
            {
                if (db.Version is null && line.Contains("Version:"))
                    db.Version = line[(line.IndexOf("Version:", StringComparison.Ordinal) + 8)..].Trim();
                continue;
            }
            if (line.Length == 0) continue;
            // Ab der ersten Klassen-/Sprachliste ("C ", "AT ", "HID " ...) endet der Herstellerteil.
            if (!line.StartsWith('\t') && line.Length > 2 && !IsHex4(line.AsSpan(0, 4))) { vendor = null; continue; }

            if (line.StartsWith("\t\t"))
            {
                if (vendor is null || device is null) continue;
                var body = line[2..];
                // "ssvv ssdd  Name"
                if (body.Length > 10 && IsHex4(body.AsSpan(0, 4)) && IsHex4(body.AsSpan(5, 4)))
                    db._subsystems[$"{vendor}:{device}:{body[..4]}:{body[5..9]}"] = body[9..].Trim();
            }
            else if (line.StartsWith('\t'))
            {
                if (vendor is null) continue;
                var body = line[1..];
                if (body.Length > 5 && IsHex4(body.AsSpan(0, 4)))
                {
                    device = body[..4];
                    db._devices[$"{vendor}:{device}"] = body[4..].Trim();
                }
            }
            else if (IsHex4(line.AsSpan(0, 4)))
            {
                vendor = line[..4];
                device = null;
                db._vendors[vendor] = line[4..].Trim();
            }
        }
        return db;
    }

    public static IdsDatabase LoadEmbedded(string logicalName)
    {
        var asm = typeof(IdsDatabase).Assembly;
        using var stream = asm.GetManifestResourceStream(logicalName)
            ?? throw new InvalidOperationException($"Ressource {logicalName} fehlt.");
        using var gz = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(gz);
        return Parse(reader);
    }

    private static readonly Lazy<IdsDatabase> PciLazy = new(() => LoadEmbedded("DriverSuite.Core.pci.ids.gz"));
    private static readonly Lazy<IdsDatabase> UsbLazy = new(() => LoadEmbedded("DriverSuite.Core.usb.ids.gz"));
    public static IdsDatabase Pci => PciLazy.Value;
    public static IdsDatabase Usb => UsbLazy.Value;

    public string? Vendor(string vendorId) => _vendors.GetValueOrDefault(vendorId);
    public string? Device(string vendorId, string deviceId) => _devices.GetValueOrDefault($"{vendorId}:{deviceId}");
    public string? Subsystem(string vendorId, string deviceId, string subVendor, string subDevice) =>
        _subsystems.GetValueOrDefault($"{vendorId}:{deviceId}:{subVendor}:{subDevice}");

    private static bool IsHex4(ReadOnlySpan<char> s) => s.Length == 4 && s.IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
}
