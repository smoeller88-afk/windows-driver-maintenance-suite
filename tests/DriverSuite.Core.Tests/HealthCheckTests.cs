using DriverSuite.Core.Analysis;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Health;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

public class HealthCheckTests
{
    private const string SubsysId = @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043";

    [Fact]
    public void MissingDriverBecomesError()
    {
        var a = DriverAnalyzer.AnalyzeDevice(IntelI225(driver: null, problem: 28), []);
        Assert.Equal(DriverStatus.Missing, a.Status);

        var report = HealthCheck.Evaluate([a]);
        var f = Assert.Single(report.Findings, x => x.Category == HealthCategory.MissingDriver);
        Assert.Equal(ProblemSeverity.Error, f.Severity);
        Assert.NotEmpty(f.Suggestions);
        Assert.Equal(ProblemSeverity.Error, report.Overall);
    }

    [Fact]
    public void FaultyDeviceBecomesError()
    {
        var dev = IntelI225(Driver("2.1.5.10", new(2025, 3, 14)), problem: DeviceProblemCodes.FailedStart);
        var a = DriverAnalyzer.AnalyzeDevice(dev, [Candidate(dev, "2.1.5.10", new(2025, 3, 14), SubsysId)]);
        Assert.Equal(DriverStatus.Faulty, a.Status);

        var report = HealthCheck.Evaluate([a]);
        Assert.Contains(report.Findings, x => x.Category == HealthCategory.FaultyDevice && x.Severity == ProblemSeverity.Error);
    }

    [Fact]
    public void HealthyDeviceAndBackupProduceNoProblem()
    {
        var dev = IntelI225(Driver("2.1.5.10", new(2025, 3, 14)));
        var a = DriverAnalyzer.AnalyzeDevice(dev, [Candidate(dev, "2.1.5.10", new(2025, 3, 14), SubsysId)]);
        Assert.Equal(DriverStatus.UpToDate, a.Status);

        var backups = new BackupAvailability { BackupCount = 1, IntactCount = 1, HasNetworkEmergency = true };
        var report = HealthCheck.Evaluate([a], new SystemState { RebootPending = false }, backups);
        Assert.DoesNotContain(report.Findings, f => f.Severity == ProblemSeverity.Error);
        Assert.DoesNotContain(report.Findings, f => f.Category == HealthCategory.Backup);
    }

    [Fact]
    public void SystemStateProblemsAreReported()
    {
        var s = new SystemState
        {
            RebootPending = true,
            SystemDriveFreeBytes = 1L * 1024 * 1024 * 1024, // 1 GiB
            SystemDriveTotalBytes = 256L * 1024 * 1024 * 1024,
            WindowsUpdateServiceAvailable = false,
            DiskHealthWarning = true,
        };
        var report = HealthCheck.Evaluate([], s, BackupAvailability.None);

        Assert.Contains(report.Findings, f => f.Category == HealthCategory.SystemState && f.Title.Contains("Neustart"));
        Assert.Contains(report.Findings, f => f.Category == HealthCategory.DiskSpace && f.Severity == ProblemSeverity.Error);
        Assert.Contains(report.Findings, f => f.Title.Contains("Windows-Update-Dienst"));
        Assert.Contains(report.Findings, f => f.Title.Contains("SMART"));
        // Keine Sicherung → Info-Befund.
        Assert.Contains(report.Findings, f => f.Category == HealthCategory.Backup);
        Assert.Equal(ProblemSeverity.Error, report.Overall);
    }

    [Fact]
    public void UnknownSystemStateCreatesNoFinding()
    {
        // Alle Felder null (nicht ermittelbar) → keine Systembefunde, nur der Backup-Hinweis.
        var report = HealthCheck.Evaluate([], new SystemState(), new BackupAvailability { BackupCount = 1, IntactCount = 1, HasNetworkEmergency = true });
        Assert.Empty(report.Findings);
        Assert.Equal(ProblemSeverity.None, report.Overall);
    }

    [Fact]
    public void FindingsAreSortedBySeverity()
    {
        var missing = DriverAnalyzer.AnalyzeDevice(IntelI225(driver: null, problem: 28), []);
        var report = HealthCheck.Evaluate([missing], new SystemState { SystemProtectionEnabled = false }, BackupAvailability.None);
        // Erstes Element = schwerster Befund.
        Assert.Equal(report.Findings.Max(f => f.Severity), report.Findings[0].Severity);
    }

    [Fact]
    public void HtmlReportContainsHeadlineAndSuggestions()
    {
        var a = DriverAnalyzer.AnalyzeDevice(IntelI225(driver: null, problem: 28), []);
        var report = HealthCheck.Evaluate([a]);
        var html = HealthReportHtml.Build(report);
        Assert.Contains("PC Health Check", html);
        Assert.Contains("Lösungsvorschläge", html);
        Assert.DoesNotContain("<script", html);
    }
}
