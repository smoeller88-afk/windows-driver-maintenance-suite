using DriverSuite.Core.WindowsUpdates;

namespace DriverSuite.Core.Tests;

public class WindowsUpdateTests
{
    private static WuRawUpdate Raw(string title, string[] cats, bool browseOnly = false, int? sev = null, bool mandatory = false) =>
        new() { UpdateId = Guid.NewGuid().ToString(), Title = title, Categories = cats, BrowseOnly = browseOnly, MsrcSeverityRank = sev, IsMandatory = mandatory };

    [Fact]
    public void ClassifiesSecurityQualityFeatureDefenderDotNet()
    {
        Assert.Equal(WuKind.Security, WindowsUpdateClassifier.Classify(Raw("2024-01 Security Update", ["Security Updates"])).Kind);
        Assert.Equal(WuKind.Quality, WindowsUpdateClassifier.Classify(Raw("2024-01 Cumulative Update for Windows 11", ["Updates"])).Kind);
        Assert.Equal(WuKind.Feature, WindowsUpdateClassifier.Classify(Raw("Feature update to Windows 11 24H2", ["Upgrades"])).Kind);
        Assert.Equal(WuKind.Defender, WindowsUpdateClassifier.Classify(Raw("Security Intelligence Update for Microsoft Defender Antivirus", ["Definition Updates"])).Kind);
        Assert.Equal(WuKind.DotNet, WindowsUpdateClassifier.Classify(Raw("2024-01 .NET Framework Update", ["Updates"])).Kind);
    }

    [Fact]
    public void SecurityDetectedByMsrcSeverity()
    {
        var item = WindowsUpdateClassifier.Classify(Raw("Some patch", ["Updates"], sev: 4));
        Assert.True(item.IsSecurity);
        Assert.Equal(WuKind.Security, item.Kind);
    }

    [Fact]
    public void BrowseOnlyIsOptionalUnlessMandatory()
    {
        Assert.True(WindowsUpdateClassifier.Classify(Raw("Optional preview", ["Updates"], browseOnly: true)).IsOptional);
        Assert.False(WindowsUpdateClassifier.Classify(Raw("Mandatory", ["Updates"], browseOnly: true, mandatory: true)).IsOptional);
    }

    [Fact]
    public void FeatureUpdateRequiresConsent()
    {
        var feature = WindowsUpdateClassifier.Classify(Raw("Feature update to Windows 11", ["Upgrades"]));
        Assert.True(feature.RequiresConsent);
    }

    [Fact]
    public void PlannerHoldsFeatureUpdatesForConsent()
    {
        var items = WindowsUpdateClassifier.ClassifyAll(
        [
            Raw("Security Update", ["Security Updates"]),
            Raw("Cumulative Update", ["Updates"]),
            Raw("Feature update to Windows 11 24H2", ["Upgrades"]),
            Raw("Optional preview", ["Updates"], browseOnly: true),
        ]);

        var plan = WindowsUpdatePlanner.Plan(items, new WindowsUpdateSelectionOptions());
        Assert.Single(plan.NeedsConsent);              // Funktionsupdate
        Assert.Contains(plan.ToInstall, u => u.Kind == WuKind.Security);
        Assert.Contains(plan.ToInstall, u => u.Kind == WuKind.Quality);
        Assert.DoesNotContain(plan.ToInstall, u => u.IsOptional);  // optional standardmäßig zurückgestellt
        // Sicherheitsupdate zuerst.
        Assert.Equal(WuKind.Security, plan.ToInstall[0].Kind);
    }

    [Fact]
    public void SecurityOnlyDefersNonSecurity()
    {
        var items = WindowsUpdateClassifier.ClassifyAll([Raw("Security Update", ["Security Updates"]), Raw("Cumulative Update", ["Updates"])]);
        var plan = WindowsUpdatePlanner.Plan(items, new WindowsUpdateSelectionOptions { SecurityOnly = true });
        Assert.Single(plan.ToInstall);
        Assert.True(plan.ToInstall[0].IsSecurity);
    }

    [Fact]
    public void IncludeFeatureUpdatesInstallsThem()
    {
        var items = WindowsUpdateClassifier.ClassifyAll([Raw("Feature update to Windows 11", ["Upgrades"])]);
        var plan = WindowsUpdatePlanner.Plan(items, new WindowsUpdateSelectionOptions { IncludeFeatureUpdates = true });
        Assert.Single(plan.ToInstall);
        Assert.Empty(plan.NeedsConsent);
    }
}
