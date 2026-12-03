using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Sources;
using DriverSuite.Core.Sources.Vendor;
using DriverSuite.Core.Versioning;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

public class VendorSourceTests
{
    private static IReadOnlyList<VendorDriverPackage> ParseFixture() =>
        DellCatalogParser.Parse(File.ReadAllText(Fixture("vendor", "dell_catalog.xml")));

    [Fact]
    public void ParsesOnlyDriverComponents()
    {
        var pkgs = ParseFixture();
        // BIOS-Komponente wird ausgeklammert → nur die beiden Treiber.
        Assert.Equal(2, pkgs.Count);
        Assert.DoesNotContain(pkgs, p => p.Title.Contains("BIOS", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ParsesPackageFields()
    {
        var p = ParseFixture().Single(x => x.Title.StartsWith("Intel UHD"));
        Assert.Equal("Dell", p.Vendor);
        Assert.Equal(new DriverVersion(27, 20, 100, 8853), p.Version);
        Assert.Equal(new DateTime(2024, 3, 15), p.ReleaseDate);
        Assert.Equal("Video", p.Category);
        Assert.Equal("https://downloads.dell.com/FOLDER/intel-uhd.exe", p.DownloadUrl.ToString());
        Assert.Equal(VendorInstallerKind.Exe, p.InstallerKind);
        Assert.Equal("0123abcd456789", p.Md5Hex);
        Assert.Equal(123456, p.SizeBytes);
        Assert.Contains(@"PCI\VEN_8086&DEV_9A60", p.PnpIds);
        Assert.Contains("0ABF", p.SupportedSystemIds);
    }

    [Fact]
    public void AppliesToSystemMatchesBySystemId()
    {
        var intel = ParseFixture().Single(x => x.Title.StartsWith("Intel UHD"));
        var realtek = ParseFixture().Single(x => x.Title.StartsWith("Realtek"));
        var dell5420 = new SystemInfo { Manufacturer = "Dell Inc.", Model = "Latitude 5420", SystemSku = "0ABF" };
        Assert.True(DellCatalogParser.AppliesToSystem(intel, dell5420));
        Assert.False(DellCatalogParser.AppliesToSystem(realtek, dell5420)); // gehört zu OptiPlex 0C01
        Assert.False(DellCatalogParser.AppliesToSystem(intel, new SystemInfo { Manufacturer = "Dell Inc." })); // SKU unbekannt
    }

    [Fact]
    public void ToCandidatesMatchesDeviceByHardwareId()
    {
        var intel = ParseFixture().Single(x => x.Title.StartsWith("Intel UHD"));
        var gpu = new DeviceInfo
        {
            InstanceId = @"PCI\VEN_8086&DEV_9A60\3&11",
            Description = "Intel UHD Graphics",
            HardwareIds = [@"PCI\VEN_8086&DEV_9A60&SUBSYS_0ABF1028", @"PCI\VEN_8086&DEV_9A60"],
        };
        var other = IntelI225(); // passt nicht zu DEV_9A60
        var ctx = new DriverSearchContext { Devices = [gpu, other], System = new SystemInfo { Os = Win11_24H2 } };

        var candidates = VendorCatalogSource.ToCandidates(intel, ctx).ToList();
        var c = Assert.Single(candidates);
        Assert.Equal(gpu.InstanceId, c.DeviceInstanceId);
        Assert.Equal(DriverSourceKind.Vendor, c.Source);
        Assert.Equal(@"PCI\VEN_8086&DEV_9A60", c.MatchedId);
        Assert.Equal("https://downloads.dell.com/FOLDER/intel-uhd.exe", c.DownloadUrl);
        Assert.Equal(VendorInstallerKind.Exe, c.VendorInstaller);
        Assert.Equal(SignatureState.NotVerified, c.Signature);
    }

    [Fact]
    public async Task SourceAggregatesApplicableCatalogsOnly()
    {
        var dellSystem = new SystemInfo { Manufacturer = "Dell Inc.", SystemSku = "0ABF", Os = Win11_24H2 };
        var gpu = new DeviceInfo { InstanceId = "PCI\\X", HardwareIds = [@"PCI\VEN_8086&DEV_9A60"] };
        var src = new VendorCatalogSource(new HttpClient(), [new FakeCatalog(ParseFixture())]);
        var result = await src.FindAsync(new DriverSearchContext { Devices = [gpu], System = dellSystem }, CancellationToken.None);
        Assert.Contains(result, c => c.MatchedId == @"PCI\VEN_8086&DEV_9A60");

        // Nicht-Dell-System: Katalog ist nicht zuständig → keine Treffer.
        var hp = new SystemInfo { Manufacturer = "HP", Os = Win11_24H2 };
        var none = await src.FindAsync(new DriverSearchContext { Devices = [gpu], System = hp }, CancellationToken.None);
        Assert.Empty(none);
    }

    [Fact]
    public void VendorStatusesAreHonest()
    {
        var dell = VendorSupportInfo.Statuses.Single(s => s.Vendor == "Dell");
        Assert.Equal(VendorConnection.OfficialCatalog, dell.Connection);
        foreach (var v in new[] { "Intel", "AMD", "NVIDIA" })
            Assert.Equal(VendorConnection.SupportPageOnly, VendorSupportInfo.Statuses.Single(s => s.Vendor == v).Connection);
    }

    [Fact]
    public void VendorForDeviceReturnsOfficialSupportUrl()
    {
        var status = VendorSupportInfo.ForDevice(IntelI225());
        Assert.NotNull(status);
        Assert.Equal("Intel", status!.Vendor);
        Assert.False(string.IsNullOrWhiteSpace(status.SupportUrl));
    }

    private sealed class FakeCatalog(IReadOnlyList<VendorDriverPackage> packages) : IVendorCatalog
    {
        public string Vendor => "Dell";
        public bool AppliesTo(SystemInfo system) => system.Manufacturer?.Contains("Dell", StringComparison.OrdinalIgnoreCase) == true;
        public Task<IReadOnlyList<VendorDriverPackage>> QueryAsync(DriverSearchContext context, HttpClient http, CancellationToken ct) =>
            Task.FromResult(packages.Where(p => DellCatalogParser.AppliesToSystem(p, context.System)).ToList() as IReadOnlyList<VendorDriverPackage>);
    }
}
