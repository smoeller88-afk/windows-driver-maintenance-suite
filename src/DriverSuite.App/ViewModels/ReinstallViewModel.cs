using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DriverSuite.Core.Backup;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Restore;
using DriverSuite.Windows;
using DriverSuite.Windows.Backup;
using Microsoft.Win32;

namespace DriverSuite.App.ViewModels;

/// <summary>Neuinstallations-Assistent: Treibersicherung erstellen und von USB wiederherstellen.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class ReinstallViewModel : ObservableObject
{
    private readonly DriverUpdateService _service;
    private readonly RecoveryController _controller;
    private LoadedBackup? _backup;
    private ScanResult? _current;
    private RestorePlan? _plan;
    private CancellationTokenSource? _cts;

    public ReinstallViewModel(DriverUpdateService service)
    {
        _service = service;
        _controller = service.CreateRecoveryController();
        RefreshDrives();
    }

    public ObservableCollection<BackupLocation> WritableDrives { get; } = [];
    public ObservableCollection<BackupLocation> FoundBackups { get; } = [];
    public ObservableCollection<PackageRow> Packages { get; } = [];
    public ObservableCollection<string> ProgressLines { get; } = [];

    [ObservableProperty] private BackupLocation? _selectedDrive;
    [ObservableProperty] private BackupLocation? _selectedBackup;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CreateBackupCommand), nameof(CreateNetworkBackupCommand), nameof(AnalyzeBackupCommand), nameof(RestoreSelectedCommand))]
    private bool _busy;
    public bool NotBusy => !Busy;
    [ObservableProperty] private string _status = "Erstellen Sie vor einer Windows-Neuinstallation eine Treibersicherung auf einem USB-Stick.";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _indeterminate;
    [ObservableProperty] private string _backupInfo = "";
    [ObservableProperty] private string _hardwareInfo = "";
    [ObservableProperty] private string? _warning;
    [ObservableProperty] private string? _rebootHint;
    [ObservableProperty] private bool _planReady;
    [ObservableProperty] private string _launcherInfo = "";

    [RelayCommand]
    private void RefreshDrives()
    {
        WritableDrives.Clear();
        foreach (var d in RemovableDrives.WritableDrives()) WritableDrives.Add(d);
        SelectedDrive = WritableDrives.FirstOrDefault(d => d.IsRemovable) ?? WritableDrives.FirstOrDefault();
        LauncherInfo = _service.FindRecoveryLauncher() is { } l
            ? $"Der Wiederherstellungsstarter ({Path.GetFileName(l)}) wird in die Sicherung kopiert."
            : "Hinweis: Wiederherstellung_Starten.exe liegt nicht neben dem Programm und kann nicht in die Sicherung kopiert werden. Verwenden Sie das vollständige Paket.";
    }

    private bool CanBackup() => NotBusy && SelectedDrive is not null;

    [RelayCommand(CanExecute = nameof(CanBackup))]
    private Task CreateBackup() => BackupAsync(networkOnly: false);

    [RelayCommand(CanExecute = nameof(CanBackup))]
    private Task CreateNetworkBackup() => BackupAsync(networkOnly: true);

    private async Task BackupAsync(bool networkOnly)
    {
        if (SelectedDrive is null) return;
        var what = networkOnly ? "Netzwerk-Notfallpaket" : "vollständige Treibersicherung";
        if (MessageBox.Show($"Es wird eine {what} auf {SelectedDrive.DriveRoot} erstellt. Windows fragt einmalig nach Administratorrechten (für den Treiberexport). Fortfahren?",
            "Treibersicherung", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunAsync($"Erstelle {what} …", async ct =>
        {
            ProgressLines.Clear();
            var progress = new Progress<BackupProgress>(p => { ProgressLines.Add($"{DateTime.Now:HH:mm:ss}  {p.Text}"); Status = p.Text; if (p.Fraction is { } f) { Indeterminate = false; Progress = f * 100; } });
            var result = await _service.CreateBackupAsync(SelectedDrive.DriveRoot, networkOnly, progress, ct);
            if (result.Error is not null) { Status = result.Error; ProgressLines.Add("Fehler: " + result.Error); return; }
            foreach (var w in result.Warnings) ProgressLines.Add("! " + w);
            Status = $"Sicherung erstellt: {result.PackageCount} Pakete, {result.FileCount} Dateien, {result.TotalBytes / 1024 / 1024} MB auf {result.BackupRoot}.";
            ProgressLines.Add(Status);
            if (result.BackupRoot is not null && Directory.Exists(result.BackupRoot))
                Process.Start(new ProcessStartInfo(result.BackupRoot) { UseShellExecute = true });
        });
    }

    // ---------- USB-Wiederherstellung ----------
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task SearchBackups()
    {
        await RunAsync("Suche Sicherungen auf angeschlossenen Datenträgern …", async ct =>
        {
            var found = await Task.Run(() => _controller.FindBackups(), ct);
            FoundBackups.Clear();
            foreach (var b in found) FoundBackups.Add(b);
            SelectedBackup = FoundBackups.FirstOrDefault();
            Status = found.Count == 0 ? "Keine Sicherung gefunden. USB-Stick anschließen oder Ordner manuell wählen." : $"{found.Count} Sicherung(en) gefunden.";
        });
    }

    [RelayCommand]
    private void PickBackupFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Ordner mit der Treibersicherung (PC_Treiber_Backup) wählen" };
        if (dlg.ShowDialog() != true) return;
        var folder = dlg.FolderName;
        if (!BackupLayout.LooksLikeBackup(folder) && BackupLayout.FindBackups(folder) is { Count: > 0 } sub) folder = sub[0];
        if (!BackupLayout.LooksLikeBackup(folder)) { Status = "Kein gültiges Backup in diesem Ordner."; return; }
        var loc = new BackupLocation(Path.GetFullPath(folder), Path.GetPathRoot(folder) ?? folder, null, false, 0, 0);
        if (!FoundBackups.Any(b => string.Equals(b.BackupRoot, loc.BackupRoot, StringComparison.OrdinalIgnoreCase))) FoundBackups.Add(loc);
        SelectedBackup = FoundBackups.First(b => string.Equals(b.BackupRoot, loc.BackupRoot, StringComparison.OrdinalIgnoreCase));
    }

    private bool CanAnalyze() => NotBusy && SelectedBackup is not null;

    [RelayCommand(CanExecute = nameof(CanAnalyze))]
    private async Task AnalyzeBackup()
    {
        if (SelectedBackup is null) return;
        await RunAsync("Lade Sicherung und prüfe Integrität …", async ct =>
        {
            var progress = new Progress<BackupProgress>(p => { Status = p.Text; if (p.Fraction is { } f) { Indeterminate = false; Progress = f * 100; } });
            _backup = await _controller.LoadAsync(SelectedBackup.BackupRoot, progress, ct);
            var m = _backup.Manifest;
            BackupInfo = $"Vom {m.CreatedAt:dd.MM.yyyy HH:mm} · {m.System.Manufacturer} {m.System.Model} · {m.System.Os.FriendlyName}\n" +
                         $"{m.Packages.Count} Pakete ({m.Packages.Count(p => p.IsNetwork)} Netzwerk) · " +
                         (_backup.Integrity.ChecksumFileMissing ? "keine Prüfsummen" : _backup.Integrity.IsIntact ? "Integrität OK" : $"{_backup.Integrity.Issues.Count} beschädigt");
            _current = await Task.Run(() => _controller.ScanCurrentHardware(ct), ct);
            _plan = _controller.BuildPlan(_backup, _current);
            var c = _plan.Comparison;
            HardwareInfo = $"Aktuell: {c.CurrentComputer} · {c.CurrentWindows}\n" + (c.SameComputerModel ? "Gleiches PC-Modell." : "Anderes PC-Modell – nur passende Treiber werden angeboten.");
            Packages.Clear();
            foreach (var pp in _plan.Packages) Packages.Add(new PackageRow(pp));
            PlanReady = true;
            Warning = _backup.Integrity is { ChecksumFileMissing: false, IsIntact: false } ? $"Achtung: {_backup.Integrity.Issues.Count} Datei(en) beschädigt – betroffene Treiber werden übersprungen." : null;
            var n = _plan.ToInstall.Count();
            Status = n == 0 ? "Keine passenden Treiber zur Installation (eventuell alles aktuell)." : $"{n} passende Treiber ({_plan.ToInstall.Count(p => p.IsNetwork)} Netzwerk). Netzwerk zuerst.";
        });
    }

    private bool CanRestore() => NotBusy && PlanReady;

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreSelected()
    {
        if (_backup is null || _plan is null) return;
        var ids = Packages.Where(r => r.Selected && r.CanSelect).Select(r => r.Plan.Package.Id).ToList();
        if (ids.Count == 0) { MessageBox.Show("Bitte mindestens einen Treiber auswählen.", "Wiederherstellung", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (MessageBox.Show($"{ids.Count} Treiber werden installiert. Prüfsumme und Signatur werden vorher kontrolliert. Eine UAC-Abfrage, kein automatischer Neustart.\n\nFortfahren?",
            "Treiber wiederherstellen", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunAsync("Stelle Treiber wieder her …", async ct =>
        {
            ProgressLines.Clear(); RebootHint = null;
            var progress = new Progress<BackupProgress>(p => { ProgressLines.Add($"{DateTime.Now:HH:mm:ss}  {p.Text}"); Status = p.Text; if (p.Fraction is { } f) { Indeterminate = false; Progress = f * 100; } });
            var result = await _service.RestoreAsync(_backup.Layout.Root, ids, progress, ct);
            if (result.Error is not null) { Status = result.Error; ProgressLines.Add("Fehler: " + result.Error); return; }
            foreach (var it in result.RestoreItems)
                ProgressLines.Add($"{(it.Outcome is Core.History.InstallOutcome.Success or Core.History.InstallOutcome.SuccessRebootRequired ? "✔" : "✖")} {it.DeviceName}: {it.Message}");
            if (result.AnyRebootRequired) RebootHint = "Mindestens ein Treiber benötigt einen Neustart. Bitte selbst neu starten.";
            var ok = result.RestoreItems.Count(i => i.Outcome is Core.History.InstallOutcome.Success or Core.History.InstallOutcome.SuccessRebootRequired);
            Status = $"Fertig: {ok} von {ids.Count} Treibern installiert." + (result.ReportPath is not null ? $" Bericht: {result.ReportPath}" : "");
            // Erneut prüfen, was noch fehlt.
            _current = await Task.Run(() => _controller.ScanCurrentHardware(ct), ct);
            _plan = _controller.BuildPlan(_backup, _current);
            Packages.Clear();
            foreach (var pp in _plan.Packages) Packages.Add(new PackageRow(pp));
        });
    }

    [RelayCommand]
    private void Cancel() { _cts?.Cancel(); Status = "Abbruch angefordert …"; }

    private async Task RunAsync(string text, Func<CancellationToken, Task> action)
    {
        if (Busy) return;
        Busy = true; Indeterminate = true; Status = text;
        _cts = new CancellationTokenSource();
        try { await action(_cts.Token); }
        catch (OperationCanceledException) { Status = "Abgebrochen."; }
        catch (Exception ex)
        {
            _service.Log.Error(LogCategory.General, "Fehler: " + text, ex.ToString());
            Status = "Fehler: " + ex.Message;
            MessageBox.Show(ex.Message + "\n\nDetails im Protokoll.", "DriverSuite", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { Busy = false; Indeterminate = false; Progress = 0; _cts?.Dispose(); _cts = null; }
    }
}

/// <summary>Zeile der Treiberliste in der USB-Wiederherstellung.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class PackageRow(PackagePlan plan) : ObservableObject
{
    public PackagePlan Plan { get; } = plan;
    [ObservableProperty] private bool _selected = plan.Preselected;
    public bool CanSelect => Plan.Decision == PackageDecision.Install;
    public string Name => Plan.Package.OriginalInfName ?? Plan.Package.Id;
    public string Version => Plan.Package.Version ?? "";
    public bool IsNetwork => Plan.IsNetwork;
    public string Device => string.Join(", ", Plan.NeededMatches.Select(m => m.Device.DisplayName).DefaultIfEmpty(string.Join(", ", Plan.Package.DeviceNames)).Distinct());
    public string DecisionText => Plan.Decision switch
    {
        PackageDecision.Install => "Wird installiert",
        PackageDecision.AlreadyInstalled => "Bereits aktuell",
        PackageDecision.NotNeeded => "Hardware nicht vorhanden",
        PackageDecision.Incompatible => "Nicht kompatibel",
        PackageDecision.Corrupt => "Beschädigt",
        PackageDecision.Untrusted => "Nicht signiert",
        _ => "Nicht lesbar",
    };
    public string Reason => Plan.Reason;
}
