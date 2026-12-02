using DriverSuite.Core.Install;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Sources;
using DriverSuite.Core.Versioning;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

public class CatalogAndSourceTests
{
    [Fact]
    public void ParsesCatalogSearchResults()
    {
        var html = File.ReadAllText(Fixture("catalog", "search_de.html"));
        var entries = MicrosoftUpdateCatalogParser.ParseSearchResults(html);
        Assert.Equal(2, entries.Count);
        var e = entries[0];
        Assert.Equal("027e8668-e62d-411f-a4a8-7ad2a44d8d09", e.UpdateId);
        Assert.Equal("Intel Net Driver Update (2.1.5.10)", e.Title);
        Assert.Equal("Drivers (Networking)", e.Classification);
        Assert.Equal(new DriverVersion(2, 1, 5, 10), e.Version);
        Assert.Equal(new DateTime(2025, 12, 28), e.LastUpdated);
        Assert.Equal(386103, e.SizeBytes);
        Assert.Equal(2, e.Products.Count);
        Assert.Equal("Windows 11 Client, version 24H2 and later, Servicing Drivers", e.Products[0]);
        Assert.Contains("Upgrade & Servicing", e.Products[1]);
    }

    [Fact]
    public void ParsesCatalogDownloadDialog()
    {
        var files = MicrosoftUpdateCatalogParser.ParseDownloadDialog(File.ReadAllText(Fixture("catalog", "downloaddialog.html")));
        var f = Assert.Single(files);
        Assert.StartsWith("https://catalog.s.download.windowsupdate.com/", f.Url);
        Assert.Equal("RtlFe5aDlnSi4UzCBdNZVGK1rxncoGZUnEYeLWdMkaA=", f.Sha256Base64);
        Assert.Equal("n0+3Qkc63id0ju6G++YPKVM82Io=", f.Sha1Base64);
        Assert.Equal(32, Convert.FromBase64String(f.Sha256Base64!).Length);
    }

    [Theory]
    [InlineData("Windows 11 Client, version 24H2 and later, Servicing Drivers", 26100, true)]
    [InlineData("Windows 11 Client, version 24H2 and later, Servicing Drivers", 22631, false)]
    [InlineData("Windows 11 Client, version 24H2 and later, Servicing Drivers", 19045, false)]
    [InlineData("Windows 10, version 1903 and later, Servicing Drivers", 19045, true)]
    [InlineData("Windows 10, version 1903 and later, Servicing Drivers", 26100, true)]
    [InlineData("Windows 10 and later drivers", 22631, true)]
    [InlineData("Windows 10, version 1809, Servicing Drivers", 19045, false)]
    public void CatalogProductApplicability(string product, int build, bool expected)
    {
        var os = new OsInfo { Major = 10, Build = build, Architecture = "amd64" };
        Assert.Equal(expected, MicrosoftUpdateCatalogParser.AppliesTo([product], os));
    }

    [Fact]
    public void UnrecognizedProductsAreUndetermined() =>
        Assert.Null(MicrosoftUpdateCatalogParser.AppliesTo(["Windows Server 2022"], Win11_24H2));

    [Fact]
    public void CatalogQueriesAreSpecificFirstAndWithoutRevision()
    {
        var q = MicrosoftUpdateCatalogSource.QueriesFor(IntelI225());
        Assert.Equal([@"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043", @"PCI\VEN_8086&DEV_15F3"], q);
    }

    [Fact]
    public async Task LocalRepositoryFindsMatchingPackage()
    {
        var dir = Directory.CreateTempSubdirectory("repo");
        try
        {
            var sub = Directory.CreateDirectory(Path.Combine(dir.FullName, "Netzwerk", "Intel"));
            File.Copy(Fixture("inf", "netdemo.inf"), Path.Combine(sub.FullName, "netdemo.inf"));
            File.WriteAllText(Path.Combine(dir.FullName, "kaputt.inf"), "\0\0\0");
            var device = IntelI225(null, 28);
            var src = new LocalRepositorySource(dir.FullName);
            var result = await src.FindAsync(new DriverSearchContext { Devices = [device], System = new SystemInfo { Os = Win11_24H2 } }, CancellationToken.None);
            var c = Assert.Single(result);
            Assert.Equal(DriverSourceKind.LocalRepository, c.Source);
            Assert.Equal(MatchKind.HardwareIdWithSubsystem, c.MatchKind);
            Assert.Equal(SignatureState.NotVerified, c.Signature);
            Assert.EndsWith("netdemo.inf", c.LocalInfPath);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task AggregatorSkipsOnlineSourcesWhenOffline()
    {
        var online = new FakeSource(requiresInternet: true);
        var results = await DriverSourceAggregator.SearchAllAsync([online], new DriverSearchContext { Devices = [], System = new SystemInfo() }, online: false, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.False(online.Called);
        Assert.Contains("Keine Internetverbindung", results[0].Error);
    }

    [Fact]
    public async Task AggregatorIsolatesFailuresAndTimeouts()
    {
        var failing = new FakeSource(requiresInternet: false, throwError: true);
        var hanging = new FakeSource(requiresInternet: false, hang: true);
        var results = await DriverSourceAggregator.SearchAllAsync([failing, hanging], new DriverSearchContext { Devices = [], System = new SystemInfo() }, true, TimeSpan.FromMilliseconds(300), CancellationToken.None);
        Assert.Contains("kaputt", results[0].Error);
        Assert.Contains("Zeitüberschreitung", results[1].Error);
    }

    [Fact]
    public void PackageConfirmerRequiresCatalogFile()
    {
        var dir = Directory.CreateTempSubdirectory("pkg");
        try
        {
            File.Copy(Fixture("inf", "netdemo.inf"), Path.Combine(dir.FullName, "netdemo.inf"));
            var r = PackageConfirmer.Confirm(IntelI225(null, 28), Win11_24H2, dir.FullName);
            Assert.False(r.Confirmed);
            Assert.Contains("Katalogdatei", r.Message);

            File.WriteAllText(Path.Combine(dir.FullName, "netdemo.cat"), "x");
            r = PackageConfirmer.Confirm(IntelI225(null, 28), Win11_24H2, dir.FullName);
            Assert.True(r.Confirmed, r.Message);
            Assert.Equal(@"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043", r.Match!.MatchedDeviceId);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void PackageConfirmerRejectsPackageForOtherHardwareOrWindowsVersion()
    {
        var dir = Directory.CreateTempSubdirectory("pkg");
        try
        {
            File.Copy(Fixture("inf", "netdemo.inf"), Path.Combine(dir.FullName, "netdemo.inf"));
            File.WriteAllText(Path.Combine(dir.FullName, "netdemo.cat"), "x");
            var realtek = new DeviceInfo { InstanceId = "PCI\\R", HardwareIds = [@"PCI\VEN_10EC&DEV_8125"] };
            Assert.False(PackageConfirmer.Confirm(realtek, Win11_24H2, dir.FullName).Confirmed);

            // I226 nur im Windows-11-24H2-Abschnitt deklariert
            var i226 = new DeviceInfo { InstanceId = "PCI\\I226", HardwareIds = [@"PCI\VEN_8086&DEV_125C&SUBSYS_00001043"], CompatibleIds = [@"PCI\VEN_8086&DEV_125C"] };
            var r = PackageConfirmer.Confirm(i226, Win10_22H2, dir.FullName);
            Assert.False(r.Confirmed);
            Assert.Contains("anderen Windows-Version", r.Message);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void PackageWithoutInfIsRejected()
    {
        var dir = Directory.CreateTempSubdirectory("pkg");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "setup.exe"), "MZ");
            Assert.Contains("keine INF", PackageConfirmer.Confirm(IntelI225(), Win11_24H2, dir.FullName).Message);
        }
        finally { dir.Delete(true); }
    }

    private sealed class FakeSource(bool requiresInternet, bool throwError = false, bool hang = false) : IDriverSource
    {
        public bool Called { get; private set; }
        public string Name => "Fake";
        public DriverSourceKind Kind => DriverSourceKind.Vendor;
        public bool RequiresInternet => requiresInternet;
        public async Task<IReadOnlyList<DriverCandidate>> FindAsync(DriverSearchContext context, CancellationToken ct)
        {
            Called = true;
            if (throwError) throw new InvalidOperationException("kaputt");
            if (hang) await Task.Delay(Timeout.Infinite, ct);
            return [];
        }
    }
}
