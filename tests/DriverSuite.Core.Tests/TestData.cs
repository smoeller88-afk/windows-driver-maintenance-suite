using DriverSuite.Core.Hardware;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Tests;

internal static class TestData
{
    public static string Fixture(params string[] parts) => Path.Combine([AppContext.BaseDirectory, "Fixtures", .. parts]);

    public static readonly OsInfo Win10_22H2 = new() { Major = 10, Build = 19045, Ubr = 5000, Architecture = "amd64", DisplayVersion = "22H2" };
    public static readonly OsInfo Win11_24H2 = new() { Major = 10, Build = 26100, Ubr = 2000, Architecture = "amd64", DisplayVersion = "24H2" };
    public static readonly OsInfo Win11_23H2 = new() { Major = 10, Build = 22631, Ubr = 2000, Architecture = "amd64", DisplayVersion = "23H2" };

    public const string AsusI225Hwid = @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043&REV_03";

    public static DeviceInfo IntelI225(InstalledDriverInfo? driver = null, uint problem = 0) => new()
    {
        InstanceId = @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043&REV_03\6&1234&0&00E0",
        Description = "Intel(R) Ethernet Controller (3) I225-V",
        ClassName = "Net",
        ClassGuid = DeviceClassifier.Net,
        NetworkIfType = 6,
        HardwareIds =
        [
            AsusI225Hwid,
            @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043",
            @"PCI\VEN_8086&DEV_15F3&CC_020000",
            @"PCI\VEN_8086&DEV_15F3&CC_0200",
        ],
        CompatibleIds = [@"PCI\VEN_8086&DEV_15F3&REV_03", @"PCI\VEN_8086&DEV_15F3", @"PCI\VEN_8086&CC_020000", @"PCI\VEN_8086", @"PCI\CC_020000", @"PCI\CC_0200"],
        ProblemCode = problem,
        Driver = driver,
    };

    public static InstalledDriverInfo Driver(string version, DateTime date, string matching = @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043", string provider = "Intel", string inf = "oem12.inf") => new()
    {
        Version = version, Date = date, Provider = provider, InfName = inf, MatchingDeviceId = matching, IsInbox = !inf.StartsWith("oem"),
    };

    public static DriverCandidate Candidate(DeviceInfo d, string version, DateTime? date, string matchedId,
        DriverSourceKind source = DriverSourceKind.WindowsUpdate, SignatureState sig = SignatureState.WindowsUpdateTrusted, bool firmware = false, bool optional = false) => new()
    {
        DeviceInstanceId = d.InstanceId,
        Source = source,
        SourceName = source.ToString(),
        Title = "Intel - Net - " + version,
        Provider = "Intel",
        Version = DriverVersion.ParseOrNull(version),
        Date = date,
        MatchedId = matchedId,
        MatchKind = MatchKind.HardwareId,
        Signature = sig,
        OsApplicable = true,
        IsFirmware = firmware,
        MarkedOptional = optional,
    };
}
