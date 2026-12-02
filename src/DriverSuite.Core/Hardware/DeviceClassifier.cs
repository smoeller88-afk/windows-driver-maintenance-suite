using DriverSuite.Core.Models;

namespace DriverSuite.Core.Hardware;

/// <summary>Ordnet Geräte anhand von Klassen-GUID, Hardware-IDs und Namen einer Kategorie zu.</summary>
public static class DeviceClassifier
{
    // Geräteklassen-GUIDs (devguid.h)
    public static readonly Guid Display = new("4d36e968-e325-11ce-bfc1-08002be10318");
    public static readonly Guid Net = new("4d36e972-e325-11ce-bfc1-08002be10318");
    public static readonly Guid Bluetooth = new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");
    public static readonly Guid Media = new("4d36e96c-e325-11ce-bfc1-08002be10318");
    public static readonly Guid AudioEndpoint = new("c166523c-fe0c-4a94-a586-f1a80cfbbf3e");
    public static readonly Guid Usb = new("36fc9e60-c465-11cf-8056-444553540000");
    public static readonly Guid UsbDevice = new("88bae032-5a81-49f0-bc3d-a4ff138216d6");
    public static readonly Guid HdcIde = new("4d36e96a-e325-11ce-bfc1-08002be10318");
    public static readonly Guid Scsi = new("4d36e97b-e325-11ce-bfc1-08002be10318");
    public static readonly Guid DiskDrive = new("4d36e967-e325-11ce-bfc1-08002be10318");
    public static readonly Guid SdHost = new("a0a588a4-c46f-4b37-b7ea-c82fe89870c6");
    public static readonly Guid Keyboard = new("4d36e96b-e325-11ce-bfc1-08002be10318");
    public static readonly Guid Mouse = new("4d36e96f-e325-11ce-bfc1-08002be10318");
    public static readonly Guid Hid = new("745a17a0-74d3-11d0-b6fe-00a0c90f57da");
    public static readonly Guid Camera = new("ca3e7ab9-b4c3-4ae6-8251-579ef933890f");
    public static readonly Guid Image = new("6bdd1fc6-810f-11d0-bec7-08002be2092f");
    public static readonly Guid Printer = new("4d36e979-e325-11ce-bfc1-08002be10318");
    public static readonly Guid PrintQueue = new("1ed2bbf9-11f0-4084-b21f-ad83a8e6dcdc");
    public static readonly Guid Monitor = new("4d36e96e-e325-11ce-bfc1-08002be10318");
    public static readonly Guid System = new("4d36e97d-e325-11ce-bfc1-08002be10318");
    public static readonly Guid Processor = new("50127dc3-0f36-415e-a6cc-4cb3be910b65");
    public static readonly Guid Firmware = new("f2e7dd72-6468-4e36-b6f1-6488f42c1b52");
    public static readonly Guid Battery = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");
    public static readonly Guid SoftwareDevice = new("62f9c741-b25a-46ce-b54c-9bccce08b6f2");
    public static readonly Guid SoftwareComponent = new("5c4c3332-344d-483c-8739-259e934c9cc8");
    public static readonly Guid Extension = new("e2f84ce7-8efa-411c-aa69-97454ca4cb57");
    public static readonly Guid Unknown = new("4d36e97e-e325-11ce-bfc1-08002be10318");
    public static readonly Guid SmartCardReader = new("50dd5230-ba8a-11d1-bf5d-0000f805f530");

    /// <summary>NDIS ifType-Werte (ipifcons.h).</summary>
    public const int IfTypeEthernet = 6;
    public const int IfTypeWireless = 71;

    public static DeviceCategory Classify(DeviceInfo d)
    {
        var name = (d.DisplayName + " " + d.Description).ToLowerInvariant();
        var ids = d.AllIds.Select(i => i.ToUpperInvariant()).ToList();
        var g = d.ClassGuid;

        if (g is null || g == Unknown || (string.IsNullOrEmpty(d.ClassName) && !d.HasDriver))
            return DeviceCategory.Unknown;
        if (g == Firmware) return DeviceCategory.Firmware;
        if (g == Display) return DeviceCategory.Display;
        if (g == Monitor) return DeviceCategory.Monitor;
        if (g == Bluetooth) return DeviceCategory.Bluetooth;
        if (g == Net)
        {
            if (d.NetworkIfType == IfTypeWireless || ContainsAny(name, "wireless", "wi-fi", "wifi", "wlan", "802.11"))
                return DeviceCategory.NetworkWireless;
            if (ContainsAny(name, "bluetooth")) return DeviceCategory.Bluetooth;
            if (d.NetworkIfType == IfTypeEthernet || ContainsAny(name, "ethernet", "gbe", "lan ", "family controller", "2.5g", "network connection"))
                return ids.Any(i => i.StartsWith("PCI\\") || i.StartsWith("USB\\")) ? DeviceCategory.NetworkEthernet : DeviceCategory.NetworkOther;
            return DeviceCategory.NetworkOther;
        }
        if (g == Media || g == AudioEndpoint) return DeviceCategory.Audio;
        if (g == Camera) return DeviceCategory.Camera;
        if (g == Image) return ContainsAny(name, "camera", "webcam", "kamera") ? DeviceCategory.Camera : DeviceCategory.Scanner;
        if (g == Printer || g == PrintQueue) return DeviceCategory.Printer;
        if (g == SdHost || g == SmartCardReader || ContainsAny(name, "card reader", "kartenleser", "cardreader")) return DeviceCategory.CardReader;
        if (g == HdcIde || g == Scsi) return DeviceCategory.StorageController;
        if (g == DiskDrive) return DeviceCategory.Disk;
        if (g == Usb || g == UsbDevice) return DeviceCategory.Usb;
        if (g == Keyboard) return DeviceCategory.Keyboard;
        if (g == Mouse) return ContainsAny(name, "touchpad", "trackpad", "precision") ? DeviceCategory.Touchpad : DeviceCategory.Mouse;
        if (g == Hid) return ContainsAny(name, "touchpad", "trackpad", "precision touch", "i2c hid") ? DeviceCategory.Touchpad : DeviceCategory.HumanInterface;
        if (g == Processor) return DeviceCategory.Processor;
        if (g == Battery) return DeviceCategory.Battery;
        if (g == SoftwareDevice || g == SoftwareComponent || g == Extension) return DeviceCategory.SoftwareDevice;
        if (g == System)
        {
            // Chipsatz: PCI-Bridges, SMBus, LPC, Management Engine, Root Ports.
            if (ids.Any(i => i.Contains("CC_0601") || i.Contains("CC_0604") || i.Contains("CC_0605") || i.Contains("CC_0C05") || i.Contains("CC_0780") || i.Contains("CC_0600"))
                || ContainsAny(name, "chipset", "smbus", "lpc", "management engine", "serial io", "pci express root", "host bridge", "psp", "gpio"))
                return DeviceCategory.Chipset;
            return DeviceCategory.System;
        }
        return DeviceCategory.Other;
    }

    public static bool IsNetworkCategory(DeviceCategory c) =>
        c is DeviceCategory.NetworkEthernet or DeviceCategory.NetworkWireless or DeviceCategory.Bluetooth;

    public static string CategoryDisplayName(DeviceCategory c) => c switch
    {
        DeviceCategory.Unknown => "Unbekannte Geräte",
        DeviceCategory.System => "Systemgeräte",
        DeviceCategory.Chipset => "Chipsatz und Mainboard",
        DeviceCategory.Processor => "Prozessor",
        DeviceCategory.Display => "Grafikkarten",
        DeviceCategory.Monitor => "Monitore",
        DeviceCategory.NetworkEthernet => "LAN / Ethernet",
        DeviceCategory.NetworkWireless => "WLAN",
        DeviceCategory.NetworkOther => "Weitere Netzwerkgeräte",
        DeviceCategory.Bluetooth => "Bluetooth",
        DeviceCategory.Audio => "Audio",
        DeviceCategory.Usb => "USB-Controller und -Geräte",
        DeviceCategory.StorageController => "Speichercontroller (SATA/AHCI/NVMe/RAID)",
        DeviceCategory.Disk => "Laufwerke",
        DeviceCategory.CardReader => "Kartenleser",
        DeviceCategory.Keyboard => "Tastaturen",
        DeviceCategory.Mouse => "Mäuse",
        DeviceCategory.Touchpad => "Touchpads",
        DeviceCategory.HumanInterface => "Eingabegeräte (HID)",
        DeviceCategory.Camera => "Kameras und Webcams",
        DeviceCategory.Printer => "Drucker",
        DeviceCategory.Scanner => "Scanner",
        DeviceCategory.Firmware => "Firmware (BIOS/UEFI)",
        DeviceCategory.Battery => "Akkus",
        DeviceCategory.SoftwareDevice => "Softwaregeräte",
        _ => "Sonstige Geräte",
    };

    private static bool ContainsAny(string haystack, params string[] needles) =>
        needles.Any(n => haystack.Contains(n, StringComparison.OrdinalIgnoreCase));
}
