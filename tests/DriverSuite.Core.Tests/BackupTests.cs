using DriverSuite.Core.Backup;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

public class BackupTests
{
    private static BackupLayout TempLayout(out DirectoryInfo dir)
    {
        dir = Directory.CreateTempSubdirectory("bk");
        return new BackupLayout(Path.Combine(dir.FullName, BackupLayout.RootFolderName));
    }

    [Fact]
    public void LayoutCreatesAllFoldersAndIsDetected()
    {
        var layout = TempLayout(out var dir);
        try
        {
            layout.Create();
            Assert.All(layout.AllFolders, f => Assert.True(Directory.Exists(f)));
            Assert.False(BackupLayout.LooksLikeBackup(layout.Root));
            File.WriteAllText(layout.Manifest, "{}");
            Assert.True(BackupLayout.LooksLikeBackup(layout.Root));
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("Intel(R) Ethernet / I225-V", "Intel_R_Ethernet_I225-V")]
    [InlineData("  ", "Treiber")]
    [InlineData("a:b*c?", "a_b_c")]
    public void SafeNameSanitizes(string input, string expected) => Assert.Equal(expected, BackupLayout.SafeName(input));

    [Fact]
    public void FindBackupsLocatesNestedBackup()
    {
        var root = Directory.CreateTempSubdirectory("drive");
        try
        {
            var layout = new BackupLayout(Path.Combine(root.FullName, "irgendwo", BackupLayout.RootFolderName));
            layout.Create();
            File.WriteAllText(layout.Manifest, "{}");
            var found = BackupLayout.FindBackups(root.FullName);
            Assert.Single(found);
            Assert.Equal(layout.Root, found[0]);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ChecksumWriteAndVerifyDetectsTampering()
    {
        var layout = TempLayout(out var dir);
        try
        {
            layout.Create();
            var f1 = Path.Combine(layout.Drivers, "a.sys");
            var f2 = Path.Combine(layout.NetworkDrivers, "net.sys");
            File.WriteAllText(f1, "hallo welt");
            File.WriteAllText(f2, "netzwerk");
            var n = await ChecksumManifest.WriteAsync(layout, null, default);
            Assert.Equal(2, n);

            var intact = await ChecksumManifest.VerifyAsync(layout, null, null, default);
            Assert.True(intact.IsIntact);
            Assert.Equal(2, intact.FilesChecked);

            File.WriteAllText(f1, "manipuliert!!");
            File.Delete(f2);
            var broken = await ChecksumManifest.VerifyAsync(layout, null, null, default);
            Assert.False(broken.IsIntact);
            Assert.Contains(broken.Issues, i => i.Problem == FileIntegrity.Modified && i.RelativePath.EndsWith("a.sys"));
            Assert.Contains(broken.Issues, i => i.Problem == FileIntegrity.Missing && i.RelativePath.EndsWith("net.sys"));
            Assert.True(broken.Affects("Treiber"));
            Assert.True(broken.Affects("Netzwerk_Notfalltreiber"));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task VerifyReportsMissingChecksumFile()
    {
        var layout = TempLayout(out var dir);
        try { layout.Create(); var r = await ChecksumManifest.VerifyAsync(layout, null, null, default); Assert.True(r.ChecksumFileMissing); Assert.False(r.IsIntact); }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task VerifyCanScopeToOneFolder()
    {
        var layout = TempLayout(out var dir);
        try
        {
            layout.Create();
            File.WriteAllText(Path.Combine(layout.Drivers, "a.sys"), "x");
            File.WriteAllText(Path.Combine(layout.NetworkDrivers, "n.sys"), "y");
            await ChecksumManifest.WriteAsync(layout, null, default);
            File.WriteAllText(Path.Combine(layout.Drivers, "a.sys"), "verändert");
            var scoped = await ChecksumManifest.VerifyAsync(layout, ["Netzwerk_Notfalltreiber"], null, default);
            Assert.True(scoped.IsIntact);
            Assert.Equal(1, scoped.FilesChecked);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void ManifestRoundTrips()
    {
        var m = new BackupManifest
        {
            Kind = BackupKind.NetworkEmergency,
            System = new SystemInfo { Manufacturer = "ASUS", Model = "ROG", Os = Win11_24H2 },
            Devices = [IntelI225(Driver("2.1.5.10", new(2025, 3, 14)))],
            Packages = [new BackupPackage { Id = "oem12", Folder = "Netzwerk_Notfalltreiber/oem12", InfFile = "Netzwerk_Notfalltreiber/oem12/net.inf", IsNetwork = true, Signature = SignatureState.WhqlSigned, Category = DeviceCategory.NetworkEthernet, DeviceNames = ["Intel I225-V"] }],
        };
        var back = BackupManifest.FromJson(m.ToJson());
        Assert.Equal(BackupKind.NetworkEmergency, back.Kind);
        Assert.Single(back.Packages);
        Assert.True(back.Packages[0].IsNetwork);
        Assert.Equal("Intel I225-V", back.Packages[0].DeviceNames[0]);
    }

    [Fact]
    public void BackupReportEscapesAndIncludesCounts()
    {
        var m = new BackupManifest
        {
            System = new SystemInfo { Manufacturer = "<b>ACME</b>", Model = "X", Os = Win11_24H2 },
            Devices = [IntelI225(Driver("1.0", new(2024, 1, 1)))],
            Packages = [new BackupPackage { Id = "oem1", Folder = "Treiber/oem1", InfFile = "Treiber/oem1/x.inf", IsNetwork = true, Category = DeviceCategory.NetworkWireless, OriginalInfName = "netwtw.inf", DeviceNames = ["WLAN"] }],
        };
        var html = BackupReport.Build(m);
        Assert.DoesNotContain("<b>ACME</b>", html);
        Assert.Contains("&lt;b&gt;ACME", html);
        Assert.Contains("netwtw.inf", html);
        Assert.Contains("1</b>Netzwerk-Treiber", html);
    }
}
