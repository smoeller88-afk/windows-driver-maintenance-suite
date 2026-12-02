using DriverSuite.Core.Hardware;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Identification;

public enum IdentificationConfidence
{
    /// <summary>Keine verwertbare Hardware-ID.</summary>
    None,
    /// <summary>Nur Hersteller bekannt oder nur generische kompatible ID.</summary>
    Low,
    /// <summary>Hersteller und Gerät bekannt.</summary>
    Medium,
    /// <summary>Hersteller, Gerät und Subsystem (OEM-Variante) bekannt.</summary>
    High,
}

public sealed record DeviceIdentification(
    string? VendorId,
    string? VendorName,
    string? DeviceId,
    string? DeviceName,
    string? SubsystemName,
    string? Bus,
    IdentificationConfidence Confidence,
    string Explanation);

/// <summary>Identifiziert (auch unbekannte) Geräte anhand ihrer Hardware-IDs.</summary>
public static class DeviceIdentifier
{
    public static DeviceIdentification Identify(DeviceInfo device) => Identify(device.HardwareIds, device.CompatibleIds);

    public static DeviceIdentification Identify(IReadOnlyList<string> hardwareIds, IReadOnlyList<string> compatibleIds)
    {
        var parsed = hardwareIds.Select(HardwareId.Parse).ToList();
        var best = parsed.FirstOrDefault(p => p.IsSpecific && p.HasSubsystem) ?? parsed.FirstOrDefault(p => p.IsSpecific);
        if (best is null)
        {
            var compat = compatibleIds.Select(HardwareId.Parse).FirstOrDefault();
            return new(null, null, null, null, null, compat?.Bus ?? parsed.FirstOrDefault()?.Bus,
                hardwareIds.Count == 0 ? IdentificationConfidence.None : IdentificationConfidence.Low,
                hardwareIds.Count == 0
                    ? "Das Gerät meldet keine Hardware-ID. Eine sichere Zuordnung ist nicht möglich."
                    : "Die Hardware-ID enthält keine Hersteller-/Gerätekennung. Eine sichere Treiberzuordnung ist nicht möglich.");
        }

        var db = best.Bus switch
        {
            "PCI" or "HDAUDIO" => IdsDatabase.Pci,
            "USB" or "USBSTOR" or "HID" when best.VendorId?.Length == 4 => IdsDatabase.Usb,
            _ => null,
        };
        string? vendorName = null, deviceName = null, subName = null;
        if (db is not null && best.VendorId is { Length: 4 } v)
        {
            vendorName = db.Vendor(v);
            if (best.DeviceId is { Length: 4 } dId)
            {
                deviceName = db.Device(v, dId);
                if (best.SubsystemVendorId is { } sv && best.SubsystemDeviceId is { } sd)
                    subName = db.Subsystem(v, dId, sv, sd);
            }
        }
        vendorName ??= VendorRegistry.Find(best.VendorId)?.Name;

        var confidence = (vendorName, deviceName, best.HasSubsystem) switch
        {
            (not null, not null, true) => IdentificationConfidence.High,
            (not null, not null, false) => IdentificationConfidence.Medium,
            (not null, null, _) => IdentificationConfidence.Low,
            _ => IdentificationConfidence.Low,
        };
        // Für die Treiberauswahl zählt die exakte Hardware-ID. Auch ohne Datenbankeintrag ist eine
        // vollständige VEN/DEV(+SUBSYS)-ID eindeutig genug, um Treiber-INFs exakt abzugleichen.
        if (confidence == IdentificationConfidence.Low && best.IsSpecific)
            confidence = IdentificationConfidence.Medium;

        var text = deviceName is not null
            ? $"{vendorName} {deviceName}{(subName is not null ? $" ({subName})" : "")}"
            : vendorName is not null
                ? $"Gerät von {vendorName} (Gerätekennung {best.DeviceId} nicht in der Datenbank)"
                : $"Hersteller {best.VendorId} / Gerät {best.DeviceId} nicht in der Datenbank";
        return new(best.VendorId, vendorName, best.DeviceId, deviceName, subName, best.Bus, confidence, text);
    }
}
