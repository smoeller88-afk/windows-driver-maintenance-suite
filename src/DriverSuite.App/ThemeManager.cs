using System.Windows;
using DriverSuite.Core.Settings;

namespace DriverSuite.App;

/// <summary>Tauscht zur Laufzeit das Oberflächendesign (Design 1–3). Alle Funktionen bleiben in jedem Design verfügbar.</summary>
public static class ThemeManager
{
    private static readonly IReadOnlyDictionary<AppTheme, string> Sources = new Dictionary<AppTheme, string>
    {
        [AppTheme.Windows11] = "Themes/Windows11.xaml",
        [AppTheme.Admin] = "Themes/Admin.xaml",
        [AppTheme.Simple] = "Themes/Simple.xaml",
    };

    public static AppTheme Current { get; private set; } = AppTheme.Windows11;

    /// <summary>Wendet ein Design an, indem das erste zusammengeführte ResourceDictionary ausgetauscht wird.</summary>
    public static void Apply(AppTheme theme)
    {
        var app = Application.Current;
        if (app is null) return;
        var uri = new Uri(Sources.TryGetValue(theme, out var s) ? s : Sources[AppTheme.Windows11], UriKind.Relative);
        var dict = new ResourceDictionary { Source = uri };

        var merged = app.Resources.MergedDictionaries;
        if (merged.Count == 0) merged.Add(dict);
        else merged[0] = dict;   // Index 0 ist das Designwörterbuch (siehe App.xaml).
        Current = theme;
    }
}
