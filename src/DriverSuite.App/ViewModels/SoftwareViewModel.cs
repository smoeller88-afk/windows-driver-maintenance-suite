using System.Collections.ObjectModel;
using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DriverSuite.Core.Software;
using DriverSuite.Windows;

namespace DriverSuite.App.ViewModels;

public sealed partial class AppUpdateRow : ObservableObject
{
    public required AppUpdate Update { get; init; }
    public string Name => Update.Name;
    public string Change => $"{Update.CurrentVersion} → {Update.AvailableVersion}";
    public string Id => Update.Id;
    [ObservableProperty] private bool _selected = true;
    [ObservableProperty] private string _state = "";
}

/// <summary>Softwareverwaltung: installierte Programme und verfügbare Updates über winget.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class SoftwareViewModel : ObservableObject
{
    private readonly DriverUpdateService _service;
    public SoftwareViewModel(DriverUpdateService service) => _service = service;

    public ObservableCollection<InstalledApp> InstalledApps { get; } = [];
    public ObservableCollection<AppUpdateRow> Updates { get; } = [];

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(UpdateSelectedCommand))]
    private bool _busy;
    public bool NotBusy => !Busy;
    [ObservableProperty] private bool _showSystemComponents;
    [ObservableProperty] private string _status = "Zeigt installierte Programme und verfügbare Updates (über den Windows-Paket-Manager winget).";
    [ObservableProperty] private bool _indeterminate;
    [ObservableProperty] private string _wingetHint = "";

    partial void OnShowSystemComponentsChanged(bool value) => _ = RefreshAsync();

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RefreshAsync()
    {
        Busy = true; Indeterminate = true;
        try
        {
            WingetHint = _service.WingetAvailable ? "" : "winget (Windows-Paket-Manager) wurde nicht gefunden – Updates können nicht geprüft werden. App-Installer aus dem Microsoft Store installieren.";
            var apps = await _service.GetInstalledSoftwareAsync(CancellationToken.None);
            InstalledApps.Clear();
            foreach (var a in apps.Where(a => ShowSystemComponents || !a.IsSystemComponent)) InstalledApps.Add(a);
            Status = $"{InstalledApps.Count} Programme.";

            Updates.Clear();
            if (_service.WingetAvailable && !_service.Settings.OfflineMode)
            {
                var upd = await _service.GetSoftwareUpdatesAsync(CancellationToken.None);
                foreach (var u in upd) Updates.Add(new AppUpdateRow { Update = u });
                Status = $"{InstalledApps.Count} Programme, {Updates.Count} Update(s) verfügbar.";
            }
            else if (_service.Settings.OfflineMode) Status += " Offline-Modus: keine Update-Prüfung.";
        }
        catch (Exception ex) { Status = "Fehler: " + ex.Message; }
        finally { Busy = false; Indeterminate = false; }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task UpdateSelectedAsync()
    {
        var selected = Updates.Where(u => u.Selected).ToList();
        if (selected.Count == 0) { Status = "Keine Updates ausgewählt."; return; }
        Busy = true; Indeterminate = true;
        int ok = 0;
        try
        {
            foreach (var row in selected)
            {
                row.State = "wird aktualisiert …"; Status = $"Aktualisiere {row.Name} …";
                var (success, msg) = await _service.UpgradeSoftwareAsync(row.Id, CancellationToken.None);
                row.State = msg;
                if (success) ok++;
            }
            Status = $"{ok} von {selected.Count} aktualisiert.";
        }
        catch (Exception ex) { Status = "Fehler: " + ex.Message; }
        finally { Busy = false; Indeterminate = false; }
    }
}
