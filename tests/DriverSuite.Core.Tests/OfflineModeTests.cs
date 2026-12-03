using DriverSuite.Core.Settings;

namespace DriverSuite.Core.Tests;

public class OfflineModeTests
{
    [Fact]
    public void OfflineModeDisablesOnlineSources()
    {
        var s = new AppSettings { UseWindowsUpdate = true, UseMicrosoftUpdateCatalog = true, OfflineMode = true };
        Assert.False(s.EffectiveUseWindowsUpdate);
        Assert.False(s.EffectiveUseMicrosoftUpdateCatalog);
    }

    [Fact]
    public void OnlineModeKeepsConfiguredSources()
    {
        var s = new AppSettings { UseWindowsUpdate = true, UseMicrosoftUpdateCatalog = false, OfflineMode = false };
        Assert.True(s.EffectiveUseWindowsUpdate);
        Assert.False(s.EffectiveUseMicrosoftUpdateCatalog);
    }

    [Fact]
    public void OfflineModeRoundTripsThroughJson()
    {
        var path = Path.Combine(Path.GetTempPath(), "ds-offline-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            new AppSettings { OfflineMode = true }.Save(path);
            Assert.True(AppSettings.Load(path).OfflineMode);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Theory]
    [InlineData(AppTheme.Windows11)]
    [InlineData(AppTheme.Admin)]
    [InlineData(AppTheme.Simple)]
    public void ThemeRoundTripsThroughJson(AppTheme theme)
    {
        var path = Path.Combine(Path.GetTempPath(), "ds-theme-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            new AppSettings { Theme = theme }.Save(path);
            Assert.Equal(theme, AppSettings.Load(path).Theme);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void DefaultThemeIsWindows11()
    {
        Assert.Equal(AppTheme.Windows11, new AppSettings().Theme);
    }
}
