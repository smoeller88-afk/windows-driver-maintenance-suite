using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DriverSuite.Windows;

namespace DriverSuite.App.ViewModels;

public sealed record DownloadRow(string Name, string Size, string Modified, string FullPath);

/// <summary>Downloadübersicht: zeigt die vom Programm heruntergeladenen Treiberpakete im Downloadordner.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class DownloadsViewModel : ObservableObject
{
    private readonly DriverUpdateService _service;
    public DownloadsViewModel(DriverUpdateService service) { _service = service; Refresh(); }

    public ObservableCollection<DownloadRow> Downloads { get; } = [];
    [ObservableProperty] private string _status = "";
    public string Folder => _service.Paths.Downloads;

    [RelayCommand]
    private void Refresh()
    {
        Downloads.Clear();
        long total = 0;
        try
        {
            var dir = _service.Paths.Downloads;
            if (Directory.Exists(dir))
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)
                             .OrderByDescending(f => f.LastWriteTime))
                {
                    Downloads.Add(new DownloadRow(f.Name, FormatSize(f.Length), f.LastWriteTime.ToString("dd.MM.yyyy HH:mm"), f.FullName));
                    total += f.Length;
                }
            Status = Downloads.Count == 0
                ? "Noch keine Downloads. Heruntergeladene Treiberpakete erscheinen hier."
                : $"{Downloads.Count} Datei(en), insgesamt {FormatSize(total)}. Ordner: {dir}";
        }
        catch (Exception ex) { Status = "Fehler: " + ex.Message; }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_service.Paths.Downloads);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_service.Paths.Downloads}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Status = "Ordner konnte nicht geöffnet werden: " + ex.Message; }
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024):0.0} MB" :
        bytes >= 1024 ? $"{bytes / 1024.0:0.0} KB" : $"{bytes} B";
}
