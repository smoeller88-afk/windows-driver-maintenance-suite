using System.Collections.ObjectModel;
using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DriverSuite.Core.WindowsUpdates;
using DriverSuite.Windows;

namespace DriverSuite.App.ViewModels;

public sealed partial class WuRow : ObservableObject
{
    public required WindowsUpdateItem Item { get; init; }
    public string Title => Item.Title;
    public string Kind => Item.KindLabel + (Item.IsOptional ? " (optional)" : "") + (Item.RequiresConsent ? " – Zustimmung nötig" : "");
    public string Size => Item.SizeBytes > 0 ? $"{Item.SizeBytes / (1024.0 * 1024):0.#} MB" : "";
    // Funktionsupdates standardmäßig nicht ausgewählt (brauchen ausdrückliche Zustimmung).
    [ObservableProperty] private bool _selected;
    [ObservableProperty] private string _state = "";
    public WuRow() { }
}

/// <summary>Windows-Update-Verwaltung über die Windows Update Agent API. Funktionsupdates nur mit Zustimmung.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsUpdateViewModel : ObservableObject
{
    private readonly DriverUpdateService _service;
    public WindowsUpdateViewModel(DriverUpdateService service) => _service = service;

    public ObservableCollection<WuRow> Updates { get; } = [];
    public ObservableCollection<string> ProgressLines { get; } = [];

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SearchCommand), nameof(InstallCommand))]
    private bool _busy;
    public bool NotBusy => !Busy;
    [ObservableProperty] private string _status = "Sucht Windows-Updates über die offizielle Windows-Update-Schnittstelle. Funktionsupdates werden nur nach ausdrücklicher Zustimmung installiert.";
    [ObservableProperty] private bool _indeterminate;
    [ObservableProperty] private bool _securityOnly;
    [ObservableProperty] private bool _includeOptional;
    [ObservableProperty] private bool _rebootHint;

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task SearchAsync()
    {
        Busy = true; Indeterminate = true; Updates.Clear(); RebootHint = false;
        try
        {
            if (_service.Settings.OfflineMode) { Status = "Offline-Modus: keine Windows-Update-Suche."; return; }
            var items = await _service.SearchWindowsUpdatesAsync(CancellationToken.None);
            foreach (var i in items) Updates.Add(new WuRow { Item = i, Selected = !i.RequiresConsent && !i.IsOptional });
            Status = $"{Updates.Count} Update(s) gefunden.";
        }
        catch (Exception ex) { Status = "Fehler: " + ex.Message; }
        finally { Busy = false; Indeterminate = false; }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task InstallAsync()
    {
        var chosen = Updates.Where(u => u.Selected).Select(u => u.Item).ToList();
        if (chosen.Count == 0) { Status = "Keine Updates ausgewählt."; return; }
        // Ausdrückliche Zustimmung zu Funktionsupdates nur, wenn der Nutzer ein solches selbst ausgewählt hat.
        bool includeFeature = chosen.Any(u => u.RequiresConsent);

        Busy = true; Indeterminate = true; ProgressLines.Clear();
        try
        {
            var options = new WindowsUpdateSelectionOptions
            {
                SecurityOnly = SecurityOnly,
                IncludeOptional = IncludeOptional || chosen.Any(u => u.IsOptional),
                IncludeFeatureUpdates = includeFeature,
            };
            var progress = new Progress<string>(s => { ProgressLines.Add(s); Status = s; });
            var summary = await _service.InstallWindowsUpdatesAsync(chosen, options, progress, CancellationToken.None);
            foreach (var it in summary.Items) ProgressLines.Add($"{(it.Success ? "OK" : "FEHLER")}: {it.Title} – {it.Message}");
            Status = $"{summary.Installed} von {chosen.Count} installiert.";
            RebootHint = summary.AnyRebootRequired;
        }
        catch (Exception ex) { Status = "Fehler: " + ex.Message; }
        finally { Busy = false; Indeterminate = false; }
    }
}
