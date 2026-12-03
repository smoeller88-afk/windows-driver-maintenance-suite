using DriverSuite.Core.Backup;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Models;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Restore;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

public class RestorePlannerTests
{
    /// <summary>Baut eine echte kleine Sicherung mit der Netzwerk-Test-INF und gibt Layout + Manifest zurück.</summary>
    private static (BackupLayout Layout, BackupManifest Manifest, DirectoryInfo Dir) BuildBackup(bool withChecksums = true, bool corruptAfter = false)
    {
        var dir = Directory.CreateTempSubdirectory("restore");
        var layout = new BackupLayout(Path.Combine(dir.FullName, BackupLayout.RootFolderName));
        layout.Create();
        var pkgDir = Path.Combine(layout.NetworkDrivers, "oem7_Intel");
        Directory.CreateDirectory(pkgDir);
        var infDest = Path.Combine(pkgDir, "netdemo.inf");
        File.Copy(Fixture("inf", "netdemo.inf"), infDest);
        File.WriteAllText(Path.Combine(pkgDir, "netdemo.cat"), "catalog");
        File.WriteAllText(Path.Combine(pkgDir, "netdemo.sys"), "treiber");
        var manifest = new BackupManifest
        {
            System = new SystemInfo { Manufacturer = "ASUS", Model = "ROG STRIX", BaseBoardProduct = "B650", Os = Win11_24H2 },
            Devices = [IntelI225(Driver("2.1.4.0", new(2024, 6, 1)))],
            Packages =
            [
                new BackupPackage
                {
                    Id = "oem7", Folder = "Netzwerk_Notfalltreiber/oem7_Intel", InfFile = "Netzwerk_Notfalltreiber/oem7_Intel/netdemo.inf",
                    OriginalInfName = "netdemo.inf", Provider = "Intel", Class = "Net", Version = "2.1.5.10", Date = new DateTime(2025, 3, 14),
                    Category = DeviceCategory.NetworkEthernet, IsNetwork = true, Signature = SignatureState.WhqlSigned, DeviceNames = ["Intel I225-V"],
                },
            ],
        };
        BackupInfoWriter.WriteAll(layout, manifest);
        if (withChecksums) ChecksumManifest.WriteAsync(layout, null, default).GetAwaiter().GetResult();
        if (corruptAfter) File.WriteAllText(Path.Combine(pkgDir, "netdemo.sys"), "VERAENDERT nach der Sicherung!!!");
        return (layout, manifest, dir);
    }

    [Fact]
    public async Task InstallsNewerBackupDriverForPresentDevice()
    {
        var (layout, manifest, dir) = BuildBackup();
        try
        {
            var current = IntelI225(Driver("2.1.4.0", new(2024, 6, 1))); // älter als Sicherung (2.1.5.10)
            var integrity = await ChecksumManifest.VerifyAsync(layout, null, null, default);
            var plan = RestorePlanner.Plan(layout, manifest, [current], new SystemInfo { Os = Win11_24H2 }, integrity);
            var pp = Assert.Single(plan.Packages);
            Assert.Equal(PackageDecision.Install, pp.Decision);
            Assert.True(pp.Preselected);
            Assert.True(pp.IsNetwork);
            Assert.Single(plan.ToInstall);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task InstallsForDeviceWithoutDriver()
    {
        var (layout, manifest, dir) = BuildBackup();
        try
        {
            var current = IntelI225(driver: null, problem: DeviceProblemCodes.FailedInstall);
            var integrity = await ChecksumManifest.VerifyAsync(layout, null, null, default);
            var plan = RestorePlanner.Plan(layout, manifest, [current], new SystemInfo { Os = Win11_24H2 }, integrity);
            Assert.Equal(PackageDecision.Install, plan.Packages[0].Decision);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task SkipsWhenInstalledDriverIsNewer()
    {
        var (layout, manifest, dir) = BuildBackup();
        try
        {
            var current = IntelI225(Driver("3.0.0.0", new(2026, 1, 1)));
            var plan = RestorePlanner.Plan(layout, manifest, [current], new SystemInfo { Os = Win11_24H2 }, await ChecksumManifest.VerifyAsync(layout, null, null, default));
            Assert.Equal(PackageDecision.AlreadyInstalled, plan.Packages[0].Decision);
            Assert.Empty(plan.ToInstall);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task SkipsWhenHardwareNotPresent()
    {
        var (layout, manifest, dir) = BuildBackup();
        try
        {
            var other = new DeviceInfo { InstanceId = "PCI\\X", HardwareIds = [@"PCI\VEN_10DE&DEV_2560"], ClassGuid = DeviceClassifier.Display, Driver = new InstalledDriverInfo { InfName = "oem1.inf" } };
            var plan = RestorePlanner.Plan(layout, manifest, [other], new SystemInfo { Os = Win11_24H2 }, await ChecksumManifest.VerifyAsync(layout, null, null, default));
            Assert.Equal(PackageDecision.NotNeeded, plan.Packages[0].Decision);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task CorruptPackageIsNotInstalled()
    {
        var (layout, manifest, dir) = BuildBackup(corruptAfter: true);
        try
        {
            var current = IntelI225(driver: null, problem: DeviceProblemCodes.FailedInstall);
            var integrity = await ChecksumManifest.VerifyAsync(layout, null, null, default);
            Assert.False(integrity.IsIntact);
            var plan = RestorePlanner.Plan(layout, manifest, [current], new SystemInfo { Os = Win11_24H2 }, integrity);
            Assert.Equal(PackageDecision.Corrupt, plan.Packages[0].Decision);
            Assert.Empty(plan.ToInstall);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task UnsignedPackageIsRejected()
    {
        var (layout, manifest, dir) = BuildBackup();
        try
        {
            var pkg = manifest.Packages[0];
            var unsigned = new BackupManifest { System = manifest.System, Devices = manifest.Devices, Packages = [CloneWithSignature(pkg, SignatureState.Unsigned)] };
            var current = IntelI225(driver: null, problem: 28);
            var plan = RestorePlanner.Plan(layout, unsigned, [current], new SystemInfo { Os = Win11_24H2 }, await ChecksumManifest.VerifyAsync(layout, null, null, default));
            Assert.Equal(PackageDecision.Untrusted, plan.Packages[0].Decision);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task IncompatibleWhenPackageHasNoSectionForOs()
    {
        var (layout, manifest, dir) = BuildBackup();
        try
        {
            // I226 (DEV_125C) ist nur im Win11-Abschnitt deklariert; unter Win10 inkompatibel.
            var i226 = new DeviceInfo { InstanceId = "PCI\\I226", ClassGuid = DeviceClassifier.Net, NetworkIfType = 6,
                HardwareIds = [@"PCI\VEN_8086&DEV_125C&SUBSYS_00001043", @"PCI\VEN_8086&DEV_125C"], ProblemCode = 28 };
            var win10manifest = new BackupManifest { System = manifest.System, Devices = [i226], Packages = manifest.Packages };
            var plan = RestorePlanner.Plan(layout, win10manifest, [i226], new SystemInfo { Os = Win10_22H2 }, await ChecksumManifest.VerifyAsync(layout, null, null, default));
            Assert.Equal(PackageDecision.Incompatible, plan.Packages[0].Decision);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task HardwareComparisonDetectsModelAndDeviceChanges()
    {
        var (layout, manifest, dir) = BuildBackup();
        try
        {
            var current = IntelI225(driver: null, problem: 28);
            var otherSystem = new SystemInfo { Manufacturer = "MSI", Model = "Z790", BaseBoardProduct = "Z790", Os = Win11_24H2 };
            var plan = RestorePlanner.Plan(layout, manifest, [current], otherSystem, await ChecksumManifest.VerifyAsync(layout, null, null, default));
            Assert.False(plan.Comparison.SameComputerModel);
            Assert.Contains("MSI", plan.Comparison.CurrentComputer);
            Assert.Contains("ASUS", plan.Comparison.BackupComputer);
        }
        finally { dir.Delete(true); }
    }

    private static BackupPackage CloneWithSignature(BackupPackage p, SignatureState s) => new()
    {
        Id = p.Id, Folder = p.Folder, InfFile = p.InfFile, OriginalInfName = p.OriginalInfName, Provider = p.Provider, Class = p.Class,
        Version = p.Version, Date = p.Date, Category = p.Category, IsNetwork = p.IsNetwork, Signature = s, DeviceNames = p.DeviceNames,
    };
}
