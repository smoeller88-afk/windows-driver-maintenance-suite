using DriverSuite.Core.Inf;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Tests;

public class VersionAndInfTests
{
    [Theory]
    [InlineData("10.0.19041.1", "9.99.999.9999", 1)]
    [InlineData("31.0.101.5186", "31.0.101.5186", 0)]
    [InlineData("1.2", "1.2.0.0", 0)]
    [InlineData("6.0.9600.17", "6.0.10000.0", -1)]
    public void ComparesVersionsNumerically(string a, string b, int expected)
    {
        Assert.True(DriverVersion.TryParse(a, out var va));
        Assert.True(DriverVersion.TryParse(b, out var vb));
        Assert.Equal(expected, Math.Sign(va.CompareTo(vb)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.x")]
    [InlineData("70000.1")]
    public void RejectsInvalidVersions(string v) => Assert.False(DriverVersion.TryParse(v, out _));

    [Fact]
    public void ParsesInfHeaderWithCommentsAndStrings()
    {
        var pkg = InfDriverPackage.Load(TestData.Fixture("inf", "netdemo.inf"));
        Assert.Equal("Net", pkg.Class);
        Assert.Equal(new Guid("4d36e972-e325-11ce-bfc1-08002be10318"), pkg.ClassGuid);
        Assert.Equal("Intel", pkg.Provider);
        Assert.Equal(new DriverVersion(2, 1, 5, 10), pkg.Version);
        Assert.Equal(new DateTime(2025, 3, 14), pkg.Date);
        Assert.Equal("netdemo.cat", pkg.CatalogFileFor(TestData.Win11_24H2));
        Assert.Contains("netdemo.sys", pkg.GetSourceFiles(TestData.Win11_24H2));
    }

    [Fact]
    public void SelectsMostSpecificDecorationForWindows11()
    {
        var pkg = InfDriverPackage.Load(TestData.Fixture("inf", "netdemo.inf"));
        var models = pkg.GetModels(TestData.Win11_24H2);
        Assert.All(models, m => Assert.Equal("Intel.NTamd64.10.0...26100", m.ModelsSection));
        Assert.Contains(models, m => m.HardwareId == @"PCI\VEN_8086&DEV_125C");
        var asus = Assert.Single(models, m => m.HardwareId.Contains("SUBSYS"));
        Assert.Equal("Intel(R) Ethernet Controller I225-V (ASUS); Sonderzeichen", asus.Description);
    }

    [Fact]
    public void SelectsWindows10SectionAndHandlesLineContinuation()
    {
        var pkg = InfDriverPackage.Load(TestData.Fixture("inf", "netdemo.inf"));
        var models = pkg.GetModels(TestData.Win10_22H2);
        Assert.All(models, m => Assert.Equal("Intel.NTamd64.10.0...19041", m.ModelsSection));
        Assert.Equal(2, models.Count);
        Assert.Contains(models, m => m.HardwareId == @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043");
        Assert.DoesNotContain(models, m => m.HardwareId == @"PCI\VEN_8086&DEV_125C");
    }

    [Fact]
    public void UndecoratedModelsAreNotUsedOn64BitWindows()
    {
        var pkg = InfDriverPackage.Load(TestData.Fixture("inf", "x86only.inf"));
        Assert.Empty(pkg.GetModels(TestData.Win11_24H2));
        Assert.Single(pkg.GetModels(new OsInfo { Major = 10, Build = 19045, Architecture = "x86" }));
    }

    [Fact]
    public void DecorationRulesFollowMicrosoftSpecification()
    {
        var d = TargetOsDecoration.Parse("NTamd64.10.0...22000")!;
        Assert.Equal(("amd64", 10, 0, 22000), (d.Architecture, d.Major!.Value, d.Minor!.Value, d.Build!.Value));
        Assert.True(d.AppliesTo(TestData.Win11_24H2));
        Assert.False(d.AppliesTo(TestData.Win10_22H2));
        Assert.False(TargetOsDecoration.Parse("NTarm64")!.AppliesTo(TestData.Win11_24H2));
        Assert.Null(TargetOsDecoration.Parse("NTfoo"));
        Assert.False(TargetOsDecoration.Parse("NTamd64.10.0.3")!.AppliesTo(TestData.Win11_24H2)); // ProductType 3 = Server
    }

    [Fact]
    public void ParsesUtf16Inf()
    {
        var text = "[Version]\r\nClass=Display\r\nDriverVer=07/01/2024,32.0.15.6094\r\n";
        var bytes = new byte[] { 0xFF, 0xFE }.Concat(System.Text.Encoding.Unicode.GetBytes(text)).ToArray();
        var pkg = InfDriverPackage.From(InfFile.Parse(InfFile.Decode(bytes)));
        Assert.Equal("Display", pkg.Class);
        Assert.Equal(new DriverVersion(32, 0, 15, 6094), pkg.Version);
    }

    [Fact]
    public void MatcherPrefersSubsystemSpecificModel()
    {
        var pkg = InfDriverPackage.Load(TestData.Fixture("inf", "netdemo.inf"));
        var device = TestData.IntelI225();
        var m = DriverMatcher.Match(device, pkg.GetModels(TestData.Win11_24H2))!;
        Assert.Equal(@"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043", m.MatchedDeviceId);
        Assert.Equal(1, m.Rank);
        Assert.Equal(MatchKind.HardwareIdWithSubsystem, m.Kind);
    }

    [Fact]
    public void MatcherRanksCompatibleIdsBehindHardwareIds()
    {
        var device = TestData.IntelI225();
        Assert.Equal(1, DriverMatcher.RankOf(device, @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043"));
        Assert.Equal(DriverMatcher.CompatibleIdOffset + 1, DriverMatcher.RankOf(device, @"PCI\VEN_8086&DEV_15F3"));
        Assert.Null(DriverMatcher.RankOf(device, @"PCI\VEN_10EC&DEV_8125"));
    }
}
