using System.Globalization;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;

namespace DriverSuite.Recovery;

[SupportedOSPlatform("windows")]
public partial class MainWindow : Window
{
    private readonly RecoveryViewModel _vm = new();

    public MainWindow()
    {
        Resources.Add("BoolVis", new BooleanToVisibilityConverter());
        Resources.Add("NullVis", new NullToVisibilityConverter());
        InitializeComponent();
        DataContext = _vm;
        Loaded += async (_, _) => await _vm.SearchBackupsAsync();
    }

    private async void OnSearch(object s, RoutedEventArgs e) => await _vm.SearchBackupsAsync();
    private async void OnAnalyze(object s, RoutedEventArgs e) => await _vm.AnalyzeAsync();
    private async void OnRestoreAll(object s, RoutedEventArgs e) => await _vm.RestoreAsync(onlyNetwork: false);
    private async void OnRestoreNetwork(object s, RoutedEventArgs e) => await _vm.RestoreAsync(onlyNetwork: true);
    private void OnCancel(object s, RoutedEventArgs e) => _vm.Cancel();

    private void OnPickFolder(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Ordner mit der Treibersicherung (PC_Treiber_Backup) auswählen" };
        if (dlg.ShowDialog() == true) _vm.SelectManualFolder(dlg.FolderName);
    }
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value is null || (value is string s && s.Length == 0) ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
