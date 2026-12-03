using DriverSuite.Core.Analysis;
using DriverSuite.Core.Health;
using DriverSuite.Core.Identification;
using DriverSuite.Core.Matching;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

/// <summary>
/// Belegt die Glättung zweier Unschärfen aus dem Hardware-Testlauf:
/// (1) „Datum unbekannt" wird nicht mehr als „nicht neuer" formuliert;
/// (2) der PC Health Check widerspricht der Analyse nicht mehr, wenn eine automatische
/// Installation blockiert ist.
/// </summary>
public class ConsistencyFixTests
{
    [Fact]
    public void CatalogCandidateWithoutDateSaysDateIsConfirmedAfterDownload()
    {
        var dev = IntelI225(Driver("1.0.0.0", new DateTime(2020, 1, 1)));
        var cand = Candidate(dev, "2.0.0.0", null, @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043",
            source: DriverSourceKind.MicrosoftUpdateCatalog, sig: SignatureState.NotVerified);

        var a = DriverAnalyzer.AnalyzeDevice(dev, [cand]);

        Assert.Equal(DriverStatus.UpdateOptional, a.Status);
        Assert.Contains(a.Notes, n => n.Contains("nach dem Download", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(a.Notes, n => n.Contains("ist nicht neuer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CatalogCandidateWithOlderDateStillSaysNotNewer()
    {
        var dev = IntelI225(Driver("1.0.0.0", new DateTime(2023, 1, 1)));
        var cand = Candidate(dev, "2.0.0.0", new DateTime(2020, 1, 1), @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043",
            source: DriverSourceKind.MicrosoftUpdateCatalog, sig: SignatureState.NotVerified);

        var a = DriverAnalyzer.AnalyzeDevice(dev, [cand]);

        Assert.Equal(DriverStatus.UpdateOptional, a.Status);
        Assert.Contains(a.Notes, n => n.Contains("nicht neuer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void HealthDoesNotRecommendInstallWhenAutoInstallBlocked()
    {
        var a = BlockedUpdateAnalysis("Die Hardwarezuordnung ist unsicher.");
        var report = HealthCheck.Evaluate([a]);

        var finding = report.Findings.Single(f => f.Category == HealthCategory.OutdatedDriver);
        Assert.Contains(finding.Suggestions, s => s.Contains("Die Hardwarezuordnung ist unsicher"));
        Assert.DoesNotContain(finding.Suggestions, s => s.Contains("Empfohlenen Treiber", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void HealthStillRecommendsInstallWhenAllowed()
    {
        var a = BlockedUpdateAnalysis(null);
        a.AutoInstallAllowed = true;
        var report = HealthCheck.Evaluate([a]);

        var finding = report.Findings.Single(f => f.Category == HealthCategory.OutdatedDriver);
        Assert.Contains(finding.Suggestions, s => s.Contains("Empfohlenen Treiber", StringComparison.OrdinalIgnoreCase));
    }

    private static DeviceAnalysis BlockedUpdateAnalysis(string? blockedReason)
    {
        var dev = IntelI225(Driver("1.0.0.0", new DateTime(2020, 1, 1)));
        var a = new DeviceAnalysis { Device = dev, Identification = DeviceIdentifier.Identify(dev) };
        a.Status = DriverStatus.UpdateRecommended;
        a.Recommended = Candidate(dev, "2.0.0.0", new DateTime(2024, 1, 1), @"PCI\VEN_8086&DEV_15F3&SUBSYS_86721043");
        a.AutoInstallAllowed = blockedReason is null;
        a.AutoInstallBlockedReason = blockedReason;
        return a;
    }
}
