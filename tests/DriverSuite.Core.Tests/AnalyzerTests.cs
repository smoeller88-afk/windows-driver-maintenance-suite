using DriverSuite.Core.Analysis;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

public class AnalyzerTests
{
    private const string SubsysId = @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043";
    private const string GenericId = @"PCI\VEN_8086&DEV_15F3";

    [Fact]
    public void DeviceWithoutDriverIsMissingAndInstallable()
    {
        var d = IntelI225(driver: null, problem: DeviceProblemCodes.FailedInstall);
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "2.1.5.10", new(2025, 3, 14), SubsysId)]);
        Assert.Equal(DriverStatus.Missing, a.Status);
        Assert.NotNull(a.Recommended);
        Assert.True(a.AutoInstallAllowed, a.AutoInstallBlockedReason);
    }

    [Fact]
    public void MissingDriverWithoutCandidateIsReportedWithoutAutoInstall()
    {
        var d = IntelI225(driver: null, problem: DeviceProblemCodes.FailedInstall);
        var a = DriverAnalyzer.AnalyzeDevice(d, []);
        Assert.Equal(DriverStatus.Missing, a.Status);
        Assert.False(a.AutoInstallAllowed);
    }

    [Fact]
    public void CurrentDriverIsUpToDateWhenNoNewerCandidate()
    {
        var d = IntelI225(Driver("2.1.5.10", new(2025, 3, 14)));
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "2.1.5.10", new(2025, 3, 14), SubsysId), Candidate(d, "1.0.2.14", new(2024, 1, 1), SubsysId)]);
        Assert.Equal(DriverStatus.UpToDate, a.Status);
        Assert.Null(a.Recommended);
    }

    [Fact]
    public void NeverRecommendsDowngrade()
    {
        var d = IntelI225(Driver("2.1.5.10", new(2025, 3, 14)));
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "1.0.2.14", new(2026, 1, 1), SubsysId)]);
        Assert.Equal(DriverStatus.UpToDate, a.Status);
    }

    [Fact]
    public void NewerDriverWithinAYearIsRecommended()
    {
        var d = IntelI225(Driver("2.1.4.3", new(2025, 1, 10)));
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "2.1.5.10", new(2025, 3, 14), SubsysId)]);
        Assert.Equal(DriverStatus.UpdateRecommended, a.Status);
        Assert.True(a.AutoInstallAllowed);
    }

    [Fact]
    public void DriverOlderThanThresholdIsOutdated()
    {
        var d = IntelI225(Driver("1.0.2.14", new(2022, 1, 10)));
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "2.1.5.10", new(2025, 3, 14), SubsysId)]);
        Assert.Equal(DriverStatus.Outdated, a.Status);
    }

    [Fact]
    public void GenericCandidateDoesNotReplaceOemSpecificDriverAutomatically()
    {
        // Installiert: OEM-Treiber über SUBSYS-ID; angeboten: generischer Treiber über kompatible ID.
        var d = IntelI225(Driver("2.1.4.3", new(2025, 1, 10), matching: SubsysId));
        var c = Candidate(d, "2.1.5.10", new(2025, 3, 14), GenericId);
        var a = DriverAnalyzer.AnalyzeDevice(d, [c]);
        Assert.Equal(DriverStatus.UpdateOptional, a.Status);
        Assert.False(a.AutoInstallAllowed);
        Assert.Equal(MatchKind.CompatibleId, c.MatchKind);
    }

    [Fact]
    public void FaultyDeviceIsDetected()
    {
        var d = IntelI225(Driver("2.1.5.10", new(2025, 3, 14)), problem: 43);
        var a = DriverAnalyzer.AnalyzeDevice(d, []);
        Assert.Equal(DriverStatus.Faulty, a.Status);
        Assert.Contains(a.Notes, n => n.Contains("Code 43"));
    }

    [Fact]
    public void UnsignedCandidatesAreDiscarded()
    {
        var d = IntelI225(Driver("1.0.0.0", new(2020, 1, 1)));
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "9.0.0.0", new(2026, 1, 1), SubsysId, DriverSourceKind.LocalRepository, SignatureState.Unsigned)]);
        Assert.Equal(DriverStatus.UpToDate, a.Status);
        Assert.Empty(a.Candidates);
        Assert.Contains(a.Notes, n => n.Contains("Signatur"));
    }

    [Fact]
    public void CandidateForOtherDeviceIdIsIgnored()
    {
        var d = IntelI225(Driver("1.0.0.0", new(2020, 1, 1)));
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "9.0.0.0", new(2026, 1, 1), @"PCI\VEN_10EC&DEV_8125")]);
        Assert.Empty(a.Candidates);
    }

    [Fact]
    public void FirmwareRequiresExplicitConsent()
    {
        var d = IntelI225(Driver("1.0.0.0", new(2020, 1, 1)));
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "2.0.0.0", new(2026, 1, 1), SubsysId, firmware: true)]);
        Assert.True(a.RequiresExplicitConsent);
        Assert.False(a.AutoInstallAllowed);
    }

    [Fact]
    public void OptionalWindowsUpdateIsNotAutoInstalled()
    {
        var d = IntelI225(Driver("1.0.0.0", new(2025, 1, 1)));
        var a = DriverAnalyzer.AnalyzeDevice(d, [Candidate(d, "2.0.0.0", new(2025, 6, 1), SubsysId, optional: true)]);
        Assert.Equal(DriverStatus.UpdateOptional, a.Status);
        Assert.False(a.AutoInstallAllowed);
    }

    [Fact]
    public void HigherVersionWithOlderDateFromCatalogIsOnlyOptional()
    {
        var d = IntelI225(Driver("2.0.0.0", new(2025, 6, 1)));
        var c = Candidate(d, "2.0.0.5", new(2024, 1, 1), SubsysId, DriverSourceKind.MicrosoftUpdateCatalog, SignatureState.NotVerified);
        var a = DriverAnalyzer.AnalyzeDevice(d, [c]);
        Assert.Equal(DriverStatus.UpdateOptional, a.Status);
    }

    [Fact]
    public void UnknownDeviceWithoutUsableIdsIsUncertain()
    {
        var d = new DeviceInfo { InstanceId = @"ROOT\UNKNOWN\0000", HardwareIds = [@"ROOT\SOMETHING"], ProblemCode = 28 };
        var a = DriverAnalyzer.AnalyzeDevice(d, []);
        Assert.Equal(DriverStatus.Uncertain, a.Status);
        Assert.False(a.AutoInstallAllowed);
    }

    [Fact]
    public void DisabledAndNotPresentDevicesAreNotFlagged()
    {
        var disabled = IntelI225(Driver("1.0.0.0", new(2020, 1, 1)), problem: 22);
        Assert.Equal(DriverStatus.NotApplicable, DriverAnalyzer.AnalyzeDevice(disabled, []).Status);
        var gone = new DeviceInfo { InstanceId = "USB\\X", IsPresent = false, HardwareIds = ["USB\\VID_1234&PID_5678"] };
        Assert.Empty(DriverAnalyzer.Analyze([gone], []));
    }

    [Fact]
    public void CandidatesAreRankedLikeWindows()
    {
        var d = IntelI225(null, 28);
        var generic = Candidate(d, "3.0.0.0", new(2026, 1, 1), GenericId);
        var oem = Candidate(d, "2.0.0.0", new(2025, 1, 1), SubsysId);
        var a = DriverAnalyzer.AnalyzeDevice(d, [generic, oem]);
        Assert.Same(oem, a.Recommended); // spezifischere ID schlägt neueres Datum
    }

    [Fact]
    public void LocalBackupWinsTieAgainstOnlineSource()
    {
        var d = IntelI225(null, 28);
        var online = Candidate(d, "2.0.0.0", new(2025, 1, 1), SubsysId, DriverSourceKind.MicrosoftUpdateCatalog, SignatureState.NotVerified);
        var local = Candidate(d, "2.0.0.0", new(2025, 1, 1), SubsysId, DriverSourceKind.LocalRepository, SignatureState.NotVerified);
        var a = DriverAnalyzer.AnalyzeDevice(d, [online, local]);
        Assert.Same(local, a.Recommended);
    }
}
