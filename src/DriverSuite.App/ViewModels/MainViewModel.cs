using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DriverSuite.Core.AI;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.History;
using DriverSuite.Core.Install;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Net;
using DriverSuite.Core.Reports;
using DriverSuite.Core.Settings;
using DriverSuite.Windows;
using Microsoft.Win32;

namespace DriverSuite.App.ViewModels;

public enum Page { Dashboard, Hardware, Drivers, Health, Software, WindowsUpdates, Reinstall, UsbRestore, Downloads, Progress, History, Logs, Settings }

public enum DriverFilter { All, NeedsAction, Missing, Faulty, Outdated, Updates, Uncertain }

public sealed record NavEntry(Page Page, string Title, string Icon);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly DriverUpdateService _service;
    private CancellationTokenSource? _cts;
    private ScanResult? _scan;

    public MainViewModel(DriverUpdateService service)
    {
        _service = service;
        DevicesView = CollectionViewSource.GetDefaultView(Devices);
        DevicesView.Filter = o => o is DeviceRowViewModel r && MatchesFilter(r);
        DevicesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DeviceRowViewModel.Category)));
        HardwareView = new ListCollectionView(Devices);
        HardwareView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DeviceRowViewModel.Category)));
        HardwareView.SortDescriptions.Add(new SortDescription(nameof(DeviceRowViewModel.CategoryKind), ListSortDirection.Ascending));
        Reinstall = new ReinstallViewModel(service);
        Health = new HealthViewModel(service);
        Software = new SoftwareViewModel(service);
        WindowsUpdates = new WindowsUpdateViewModel(service);
        Downloads = new DownloadsViewModel(service);
        _service.Log.EntryWritten += e => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            LogEntries.Insert(0, e);
            while (LogEntries.Count > 1500) LogEntries.RemoveAt(LogEntries.Count - 1);
        });
        foreach (var e in _service.Log.Recent.Reverse()) LogEntries.Add(e);
        LoadSettingsIntoProperties();
        ReloadHistory();
        _selectedNav = Navigation[0];
    }

    public ReinstallViewModel Reinstall { get; }
    public HealthViewModel Health { get; }
    public SoftwareViewModel Software { get; }
    public WindowsUpdateViewModel WindowsUpdates { get; }
    public DownloadsViewModel Downloads { get; }

    public IReadOnlyList<NavEntry> Navigation { get; } =
    [
        new(Page.Dashboard, "Dashboard", ""),
        new(Page.Hardware, "Hardwareübersicht", ""),
        new(Page.Drivers, "Treiberverwaltung", ""),
        new(Page.Health, "PC Health Check", ""),
        new(Page.Software, "Software", ""),
        new(Page.WindowsUpdates, "Windows-Updates", ""),
        new(Page.Reinstall, "Neuinstallation", ""),
        new(Page.UsbRestore, "USB-Wiederherstellung", ""),
        new(Page.Downloads, "Downloads", ""),
        new(Page.Progress, "Installationsfortschritt", ""),
        new(Page.History, "Updatehistorie", ""),
        new(Page.Logs, "Protokolle", ""),
        new(Page.Settings, "Einstellungen", ""),
    ];

    [ObservableProperty] private NavEntry? _selectedNav;
    partial void OnSelectedNavChanged(NavEntry? value) { if (value is not null) CurrentPage = value.Page; }
    [ObservableProperty] private Page _currentPage = Page.Dashboard;
    partial void OnCurrentPageChanged(Page value) => SelectedNav = Navigation.First(n => n.Page == value);

    public ObservableCollection<DeviceRowViewModel> Devices { get; } = [];
    public ICollectionView DevicesView { get; }
    public ListCollectionView HardwareView { get; }
    public ObservableCollection<LogEntry> LogEntries { get; } = [];
    public ObservableCollection<DriverHistoryEntry> History { get; } = [];
    public ObservableCollection<string> ProgressLines { get; } = [];
    public ObservableCollection<string> SourceMessages { get; } = [];

    [ObservableProperty] private DeviceRowViewModel? _selectedDevice;
    [ObservableProperty] private DriverFilter _filter = DriverFilter.NeedsAction;
    partial void OnFilterChanged(DriverFilter value) => DevicesView.Refresh();

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ScanHardwareCommand), nameof(AnalyzeCommand), nameof(InstallSelectedCommand), nameof(AnalyzeAndUpdateCommand))]
    private bool _isBusy;
    [ObservableProperty] private string _statusText = "Bereit. Starten Sie die Analyse über das Dashboard.";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private bool _progressIndeterminate;
    [ObservableProperty] private string? _offlineHint;
    [ObservableProperty] private string? _rebootHint;
    [ObservableProperty] private string _lastScanText = "Noch keine Analyse durchgeführt";

    // Systeminfo
    [ObservableProperty] private string _systemTitle = "–";
    [ObservableProperty] private string _systemOs = "–";
    [ObservableProperty] private string _systemBoard = "–";
    [ObservableProperty] private string _systemBios = "–";
    [ObservableProperty] private string _systemCpu = "–";

    // Zähler
    [ObservableProperty] private int _countDevices;
    [ObservableProperty] private int _countMissing;
    [ObservableProperty] private int _countFaulty;
    [ObservableProperty] private int _countOutdated;
    [ObservableProperty] private int _countUpdates;
    [ObservableProperty] private int _countOptional;
    [ObservableProperty] private int _countUncertain;
    [ObservableProperty] private int _countFailedInstalls;
    [ObservableProperty] private bool _analysisDone;

    public void OnStarted()
    {
        // Beim Start immer nur lesen; Installationen beim Start nur im ausdrücklich gewählten Vollautomatik-Modus.
        if (!_service.Settings.AutoScanOnStart) ScanHardwareCommand.Execute(null);
        else if (_service.Settings.InstallMode == InstallMode.FullyAutomatic) AnalyzeAndUpdateCommand.Execute(null);
        else AnalyzeCommand.Execute(null);
    }

    private bool NotBusy() => !IsBusy;

    /// <summary>Nur Hardware und installierte Treiber lesen (schnell, offline).</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ScanHardwareAsync()
    {
        await RunBusyAsync("Hardware wird erkannt …", async ct =>
        {
            _scan = await _service.ScanAsync(ct);
            ApplySystem(_scan);
            ApplyAnalyses(DriverAnalyzer.Analyze(_scan.Devices, []));
            AnalysisDone = false;
            StatusText = $"{_scan.Devices.Count} Geräte erkannt ({_scan.Duration.TotalSeconds:0.0} s). Für die Suche nach Treibern „Treiber suchen“ wählen.";
        });
    }

    /// <summary>Hardware erkennen und offizielle Quellen abfragen.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task AnalyzeAsync() => RunAnalysisAsync(installAfterwards: false);

    /// <summary>Hauptschaltfläche: COMPUTER ANALYSIEREN UND TREIBER AKTUALISIEREN.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task AnalyzeAndUpdateAsync() => RunAnalysisAsync(installAfterwards: true);

    private async Task RunAnalysisAsync(bool installAfterwards)
    {
        var ok = false;
        await RunBusyAsync("Analysiere Computer …", async ct =>
        {
            _scan = await _service.ScanAsync(ct);
            ApplySystem(_scan);
            StatusText = "Frage offizielle Treiberquellen ab (Windows Update, Microsoft Update-Katalog, lokale Archive) …";
            var status = new Progress<string>(s => StatusText = s);
            var result = await _service.AnalyzeAsync(_scan, status, ct);
            OfflineHint = result.Connectivity == ConnectivityState.Internet ? null
                : "Keine Internetverbindung: Es wurden nur lokale Treiberarchive durchsucht. Hardwareerkennung, Analyse, lokale Installation und Protokolle funktionieren offline. Online-Quellen (Windows Update, Microsoft Update-Katalog) benötigen Internet.";
            SourceMessages.Clear();
            foreach (var s in result.Sources) SourceMessages.Add($"{s.SourceName}: {s.Candidates.Count} Treffer{(s.Error is null ? "" : " – " + s.Error)}");
            ApplyAnalyses(result.Analyses);
            AnalysisDone = true;
            LastScanText = $"Letzte Analyse: {DateTime.Now:dd.MM.yyyy HH:mm}";
            StatusText = $"Analyse abgeschlossen: {CountMissing} fehlend, {CountFaulty} fehlerhaft, {CountOutdated} veraltet, {CountUpdates} Updates empfohlen.";
            ok = true;
        });
        if (!ok) return;
        Filter = DriverFilter.NeedsAction;
        CurrentPage = Page.Drivers;
        if (installAfterwards)
        {
            var auto = Devices.Where(d => d.IsSelected && d.Analysis.AutoInstallAllowed).ToList();
            if (auto.Count == 0) { StatusText += " Keine Treiber zur automatischen Installation."; return; }
            var mode = _service.Settings.InstallMode;
            if (mode == InstallMode.AskEveryTime && !Confirm(auto)) return;
            await InstallAsync(auto);
        }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task InstallSelectedAsync()
    {
        var selected = Devices.Where(d => d.IsSelected && d.CanInstall).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("Bitte wählen Sie mindestens ein Gerät mit gefundenem Treiber aus.", "Treiberinstallation", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!Confirm(selected)) return;
        await InstallAsync(selected);
    }

    [RelayCommand]
    private void SelectAllRecommended()
    {
        foreach (var d in Devices) d.IsSelected = d.CanInstall && d.Analysis.AutoInstallAllowed;
    }

    [RelayCommand]
    private void SelectNone() { foreach (var d in Devices) d.IsSelected = false; }

    private static bool Confirm(IReadOnlyList<DeviceRowViewModel> rows)
    {
        var lines = rows.Select(r => $"• {r.Name}: {r.Analysis.Recommended?.Title} {r.Analysis.Recommended?.Version}" +
                                     (r.Analysis.AutoInstallAllowed ? "" : $"\n    Achtung: {r.Analysis.AutoInstallBlockedReason}"));
        var text = $"Folgende Treiber werden aus offiziellen Quellen installiert:\n\n{string.Join("\n", lines)}\n\n" +
                   "Vorher werden Signatur und Hardwarezuordnung geprüft und – falls möglich – der aktuelle Treiber gesichert. " +
                   "Windows fragt einmalig nach Administratorrechten. Es erfolgt kein automatischer Neustart.\n\nFortfahren?";
        return MessageBox.Show(text, "Treiber installieren", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private async Task InstallAsync(IReadOnlyList<DeviceRowViewModel> rows)
    {
        if (_scan is null) return;
        CurrentPage = Page.Progress;
        ProgressLines.Clear();
        RebootHint = null;
        await RunBusyAsync("Bereite Installation vor …", async ct =>
        {
            var progress = new Progress<InstallProgressMessage>(m =>
            {
                ProgressLines.Add($"{DateTime.Now:HH:mm:ss}  {m.Text}");
                if (m.Fraction is { } f) { ProgressIndeterminate = false; ProgressValue = f * 100; }
                StatusText = m.Text;
            });
            var prepared = await _service.PrepareAsync(rows.Select(r => (r.Analysis, r.Analysis.Recommended!)), _scan.System.Os, progress, ct);
            foreach (var p in prepared) ProgressLines.Add($"• {p.Analysis.Device.DisplayName}: {p.Message}");
            var tasks = prepared.Where(p => p.Task is not null).Select(p => p.Task!).ToList();
            if (tasks.Count == 0) { StatusText = "Kein Treiber konnte sicher vorbereitet werden. Details siehe oben."; return; }

            ProgressLines.Add($"Starte Installation von {tasks.Count} Treiber(n). Bitte bestätigen Sie die Windows-Sicherheitsabfrage.");
            var result = await _service.InstallAsync(tasks, _scan.System.Os, progress, ct);
            if (result.FatalError is not null) { ProgressLines.Add("Fehler: " + result.FatalError); StatusText = result.FatalError; return; }
            if (result.RestorePointMessage is not null) ProgressLines.Add(result.RestorePointMessage);
            foreach (var r in result.Results)
            {
                var t = tasks.First(x => x.TaskId == r.TaskId);
                ProgressLines.Add($"{(r.Outcome is InstallOutcome.Success or InstallOutcome.SuccessRebootRequired ? "✔" : "✖")} {t.DeviceName}: {r.Message}");
            }
            if (result.AnyRebootRequired)
                RebootHint = "Mindestens ein Treiber benötigt einen Neustart. Bitte speichern Sie Ihre Arbeit und starten Sie den PC zu einem passenden Zeitpunkt selbst neu.";
            var okCount = result.Results.Count(r => r.Outcome is InstallOutcome.Success or InstallOutcome.SuccessRebootRequired);
            StatusText = $"Installation beendet: {okCount} von {tasks.Count} erfolgreich.";
        });
        ReloadHistory();
        // Erneut prüfen, welche Geräte noch Treiber benötigen (ohne Online-Abfrage, schnell).
        if (_scan is not null) await ScanHardwareAsync();
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        StatusText = "Abbruch angefordert – laufende Einzelinstallationen werden sicher beendet.";
    }

    [RelayCommand]
    private void SetFilter(DriverFilter f) => Filter = f;

    [RelayCommand]
    private void Navigate(Page p) => CurrentPage = p;

    [RelayCommand]
    private async Task ExportReportAsync()
    {
        if (_scan is null) return;
        var dlg = new SaveFileDialog
        {
            FileName = $"Treiberbericht_{Environment.MachineName}_{DateTime.Now:yyyyMMdd_HHmm}",
            Filter = "HTML-Bericht (*.html)|*.html|Technische Daten (*.json)|*.json",
            InitialDirectory = _service.Paths.Reports,
        };
        if (dlg.ShowDialog() != true) return;
        var analyses = Devices.Select(d => d.Analysis).ToList();
        var snap = new ScanSnapshot
        {
            System = _scan.System,
            Devices = _scan.Devices,
            Analysis = analyses.Select(DeviceAnalysisSummary.From).ToList(),
            SourceMessages = SourceMessages.ToList(),
        };
        try
        {
            await File.WriteAllTextAsync(dlg.FileName, dlg.FilterIndex == 2 ? snap.ToJson() : HtmlReport.Build(snap, analyses));
            StatusText = $"Bericht gespeichert: {dlg.FileName}";
            if (dlg.FilterIndex == 1) Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Bericht konnte nicht gespeichert werden: " + ex.Message, "Bericht", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void OpenLogFolder() => Process.Start(new ProcessStartInfo(_service.Paths.Logs) { UseShellExecute = true });

    [RelayCommand]
    private void OpenBackupFolder() => Process.Start(new ProcessStartInfo(_service.Settings.BackupFolder ?? _service.Paths.Backups) { UseShellExecute = true });

    [RelayCommand]
    private void ReloadHistory()
    {
        History.Clear();
        foreach (var h in new DriverHistoryStore(_service.Paths.HistoryFile).ReadAll()) History.Add(h);
        CountFailedInstalls = History.Count(h => h.Outcome == InstallOutcome.Failed && h.Time > DateTimeOffset.Now.AddDays(-30));
    }

    // ---------- Einstellungen ----------
    public IReadOnlyList<InstallMode> InstallModes { get; } = Enum.GetValues<InstallMode>();
    public IReadOnlyList<AppTheme> Themes { get; } = Enum.GetValues<AppTheme>();
    [ObservableProperty] private InstallMode _settingInstallMode;
    [ObservableProperty] private AppTheme _settingTheme;
    partial void OnSettingThemeChanged(AppTheme value) => ThemeManager.Apply(value);  // Vorschau sofort
    [ObservableProperty] private bool _settingOfflineMode;
    [ObservableProperty] private bool _settingUseWindowsUpdate;
    [ObservableProperty] private bool _settingUseCatalog;
    [ObservableProperty] private bool _settingUseLocal;
    [ObservableProperty] private bool _settingBackupBeforeUpdate;
    [ObservableProperty] private bool _settingRestorePoint;
    [ObservableProperty] private bool _settingAutoScan;
    public ObservableCollection<string> SettingRepositories { get; } = [];
    [ObservableProperty] private string? _selectedRepository;
    [ObservableProperty] private string _settingsInfo = "";

    // KI-Erklärungen (lokal, Ollama)
    [ObservableProperty] private bool _settingUseLocalAi;
    [ObservableProperty] private string _settingAiEndpoint = "http://localhost:11434";
    [ObservableProperty] private string _settingAiModel = "llama3.1";
    [ObservableProperty] private string _aiStatusText = "KI-Erklärungen: nicht geprüft";

    private void LoadSettingsIntoProperties()
    {
        var s = _service.Settings;
        SettingInstallMode = s.InstallMode;
        SettingTheme = s.Theme;
        SettingOfflineMode = s.OfflineMode;
        SettingUseWindowsUpdate = s.UseWindowsUpdate;
        SettingUseCatalog = s.UseMicrosoftUpdateCatalog;
        SettingUseLocal = s.UseLocalRepositories;
        SettingBackupBeforeUpdate = s.BackupDriverBeforeUpdate;
        SettingRestorePoint = s.CreateRestorePointBeforeInstall;
        SettingAutoScan = s.AutoScanOnStart;
        SettingUseLocalAi = s.UseLocalAi;
        SettingAiEndpoint = s.AiEndpoint;
        SettingAiModel = s.AiModel;
        AiStatusText = s.UseLocalAi ? "KI-Erklärungen: eingeschaltet (noch nicht geprüft)" : "KI-Erklärungen: ausgeschaltet – es werden feste Texte verwendet.";
        SettingRepositories.Clear();
        foreach (var r in s.LocalRepositoryFolders) SettingRepositories.Add(r);
        SettingsInfo = $"Datenordner: {_service.Paths.DataRoot}{(_service.Paths.IsPortable ? " (portabler Modus)" : "")}";
    }

    [RelayCommand]
    private void SaveSettings()
    {
        var s = _service.Settings;
        s.InstallMode = SettingInstallMode;
        s.Theme = SettingTheme;
        s.OfflineMode = SettingOfflineMode;
        s.UseWindowsUpdate = SettingUseWindowsUpdate;
        s.UseMicrosoftUpdateCatalog = SettingUseCatalog;
        s.UseLocalRepositories = SettingUseLocal;
        s.BackupDriverBeforeUpdate = SettingBackupBeforeUpdate;
        s.CreateRestorePointBeforeInstall = SettingRestorePoint;
        s.AutoScanOnStart = SettingAutoScan;
        s.UseLocalAi = SettingUseLocalAi;
        s.AiEndpoint = string.IsNullOrWhiteSpace(SettingAiEndpoint) ? "http://localhost:11434" : SettingAiEndpoint.Trim();
        s.AiModel = string.IsNullOrWhiteSpace(SettingAiModel) ? "llama3.1" : SettingAiModel.Trim();
        s.LocalRepositoryFolders = SettingRepositories.ToList();
        try
        {
            s.Save(_service.Paths.SettingsFile);
            _service.Log.Info(LogCategory.General, "Einstellungen gespeichert.");
            StatusText = "Einstellungen gespeichert.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Einstellungen konnten nicht gespeichert werden: " + ex.Message, "Einstellungen", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void AddRepository()
    {
        var dlg = new OpenFolderDialog { Title = "Ordner mit Treiberpaketen (INF) auswählen – z. B. USB-Stick oder Netzlaufwerk" };
        if (dlg.ShowDialog() == true && !SettingRepositories.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase))
            SettingRepositories.Add(dlg.FolderName);
    }

    [RelayCommand]
    private void RemoveRepository()
    {
        if (SelectedRepository is not null) SettingRepositories.Remove(SelectedRepository);
    }

    [RelayCommand]
    private async Task CheckAiAsync()
    {
        // Prüft gegen die aktuell eingetragenen (noch nicht gespeicherten) Werte.
        var probe = new DriverUpdateService(_service.Paths, new AppSettings
        {
            UseLocalAi = true,
            AiEndpoint = string.IsNullOrWhiteSpace(SettingAiEndpoint) ? "http://localhost:11434" : SettingAiEndpoint.Trim(),
            AiModel = SettingAiModel,
        }, _service.Log);
        try
        {
            AiStatusText = "KI-Erklärungen: wird geprüft …";
            var (state, detail) = await probe.CheckAiAsync(CancellationToken.None);
            AiStatusText = state switch
            {
                LlmAvailability.Available => $"KI-Erklärungen: lokal verfügbar ({SettingAiModel}).",
                LlmAvailability.Disabled => "KI-Erklärungen: ausgeschaltet – es werden feste Texte verwendet.",
                _ => "KI-Erklärungen: nicht verfügbar – es werden feste Texte verwendet." + (detail is null ? "" : " (" + detail + ")"),
            };
        }
        finally { probe.Dispose(); }
    }

    // ---------- Hilfen ----------
    private void ApplySystem(ScanResult scan)
    {
        var s = scan.System;
        SystemTitle = $"{s.Manufacturer} {s.Model}".Trim() is { Length: > 0 } t ? t + (s.IsPortable ? " (Notebook)" : "") : s.ComputerName ?? "–";
        SystemOs = $"{s.Os.ProductName} {s.Os.DisplayVersion} – Build {s.Os.Build}.{s.Os.Ubr} ({s.Os.Architecture})";
        SystemBoard = $"{s.BaseBoardManufacturer} {s.BaseBoardProduct} {s.BaseBoardVersion}".Trim();
        SystemBios = $"{s.BiosVendor} {s.BiosVersion} ({s.BiosDate:dd.MM.yyyy}) – nur zur Information";
        SystemCpu = s.ProcessorName ?? "–";
    }

    private void ApplyAnalyses(IReadOnlyList<DeviceAnalysis> analyses)
    {
        Devices.Clear();
        foreach (var a in analyses.OrderBy(a => a.Device.Category).ThenBy(a => a.Device.DisplayName)) Devices.Add(new DeviceRowViewModel(a));
        CountDevices = analyses.Count;
        CountMissing = analyses.Count(a => a.Status == DriverStatus.Missing);
        CountFaulty = analyses.Count(a => a.Status == DriverStatus.Faulty);
        CountOutdated = analyses.Count(a => a.Status == DriverStatus.Outdated);
        CountUpdates = analyses.Count(a => a.Status == DriverStatus.UpdateRecommended);
        CountOptional = analyses.Count(a => a.Status == DriverStatus.UpdateOptional);
        CountUncertain = analyses.Count(a => a.Status == DriverStatus.Uncertain);
        DevicesView.Refresh();
    }

    private bool MatchesFilter(DeviceRowViewModel r) => Filter switch
    {
        DriverFilter.All => true,
        DriverFilter.NeedsAction => r.Analysis.NeedsAttention || r.Status == DriverStatus.UpdateOptional,
        DriverFilter.Missing => r.Status == DriverStatus.Missing,
        DriverFilter.Faulty => r.Status == DriverStatus.Faulty,
        DriverFilter.Outdated => r.Status == DriverStatus.Outdated,
        DriverFilter.Updates => r.Status is DriverStatus.UpdateRecommended or DriverStatus.UpdateOptional or DriverStatus.Outdated,
        DriverFilter.Uncertain => r.Status == DriverStatus.Uncertain,
        _ => true,
    };

    private async Task RunBusyAsync(string text, Func<CancellationToken, Task> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        ProgressIndeterminate = true;
        StatusText = text;
        _cts = new CancellationTokenSource();
        try
        {
            await action(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Vorgang abgebrochen.";
            _service.Log.Warn(LogCategory.General, "Vorgang vom Benutzer abgebrochen.");
        }
        catch (Exception ex)
        {
            _service.Log.Error(LogCategory.General, "Vorgang fehlgeschlagen: " + text, ex.ToString());
            StatusText = "Fehler: " + ex.Message;
            MessageBox.Show($"Der Vorgang ist fehlgeschlagen:\n\n{ex.Message}\n\nDetails stehen im Protokoll.", "DriverSuite", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            IsBusy = false;
            ProgressIndeterminate = false;
            ProgressValue = 0;
            _cts.Dispose();
            _cts = null;
        }
    }
}
