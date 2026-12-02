using DriverSuite.Core.Hardware;
using DriverSuite.Core.Identification;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Tests;

public class HardwareIdTests
{
    [Fact]
    public void ParsesPciIdWithSubsystem()
    {
        var id = HardwareId.Parse(@"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043&REV_03");
        Assert.Equal("PCI", id.Bus);
        Assert.Equal("8086", id.VendorId);
        Assert.Equal("15F3", id.DeviceId);
        Assert.Equal("86721043", id.SubsystemId);
        Assert.Equal("1043", id.SubsystemVendorId);
        Assert.Equal("8672", id.SubsystemDeviceId);
        Assert.Equal("03", id.Revision);
        Assert.True(id.IsSpecific);
    }

    [Fact]
    public void ParsesUsbInterfaceId()
    {
        var id = HardwareId.Parse(@"USB\VID_046D&PID_C52B&REV_1211&MI_02");
        Assert.Equal("USB", id.Bus);
        Assert.Equal("046D", id.VendorId);
        Assert.Equal("C52B", id.DeviceId);
        Assert.Equal("02", id.Interface);
        Assert.False(id.HasSubsystem);
    }

    [Fact]
    public void ParsesHdAudioAndAcpi()
    {
        var hda = HardwareId.Parse(@"HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_1043874F&REV_1001");
        Assert.Equal(("10EC", "0897", "1043874F"), (hda.VendorId, hda.DeviceId, hda.SubsystemId));
        var acpi = HardwareId.Parse(@"ACPI\INT33A1");
        Assert.Equal(("INT", "33A1"), (acpi.VendorId, acpi.DeviceId));
        var generic = HardwareId.Parse(@"ACPI\PNP0C0A");
        Assert.Equal("PNP", generic.VendorId);
    }

    [Fact]
    public void IdComparisonIsCaseInsensitive() =>
        Assert.True(HardwareId.IdEquals(@"pci\ven_8086&dev_15f3", @"PCI\VEN_8086&DEV_15F3"));

    [Fact]
    public void EmbeddedPciDatabaseIdentifiesIntelI225()
    {
        var db = IdsDatabase.Pci;
        Assert.True(db.VendorCount > 1000);
        Assert.Contains("Intel", db.Vendor("8086"));
        Assert.Contains("I225", db.Device("8086", "15F3"));
    }

    [Fact]
    public void EmbeddedUsbDatabaseIdentifiesLogitech()
    {
        Assert.Contains("Logitech", IdsDatabase.Usb.Vendor("046d"));
        Assert.NotNull(IdsDatabase.Usb.Device("046d", "c52b"));
    }

    [Fact]
    public void IdentifiesUnknownDeviceWithHighConfidence()
    {
        var d = TestData.IntelI225();
        var ident = DeviceIdentifier.Identify(d);
        Assert.Equal("8086", ident.VendorId);
        Assert.Contains("I225", ident.DeviceName);
        Assert.True(ident.Confidence >= IdentificationConfidence.Medium);
    }

    [Fact]
    public void DeviceWithoutIdsIsNotIdentifiable()
    {
        var ident = DeviceIdentifier.Identify([], []);
        Assert.Equal(IdentificationConfidence.None, ident.Confidence);
        var generic = DeviceIdentifier.Identify([@"ROOT\LEGACY_FOO"], []);
        Assert.Equal(IdentificationConfidence.Low, generic.Confidence);
    }

    [Theory]
    [InlineData(71, "Intel(R) Wi-Fi 6E AX211 160MHz", DeviceCategory.NetworkWireless)]
    [InlineData(6, "Realtek PCIe GbE Family Controller", DeviceCategory.NetworkEthernet)]
    [InlineData(null, "Intel(R) Wireless-AC 9560", DeviceCategory.NetworkWireless)]
    public void ClassifiesNetworkAdapters(int? ifType, string name, DeviceCategory expected)
    {
        var d = new DeviceInfo
        {
            InstanceId = "PCI\\X", Description = name, ClassName = "Net", ClassGuid = DeviceClassifier.Net, NetworkIfType = ifType,
            HardwareIds = [@"PCI\VEN_8086&DEV_0000"], Driver = new InstalledDriverInfo { InfName = "oem1.inf" },
        };
        Assert.Equal(expected, DeviceClassifier.Classify(d));
    }

    [Fact]
    public void ClassifiesDeviceWithoutClassAsUnknown()
    {
        var d = new DeviceInfo { InstanceId = "PCI\\Y", HardwareIds = [@"PCI\VEN_10EC&DEV_5260"] };
        Assert.Equal(DeviceCategory.Unknown, DeviceClassifier.Classify(d));
    }

    [Fact]
    public void ProblemCodesAreDescribed()
    {
        Assert.Contains("nicht installiert", DeviceProblemCodes.Describe(28));
        Assert.True(DeviceProblemCodes.IsDriverRelated(43));
        Assert.False(DeviceProblemCodes.IsDriverRelated(22));
        Assert.Equal(ProblemSeverity.Error, DeviceProblemCodes.Severity(52));
    }
}
