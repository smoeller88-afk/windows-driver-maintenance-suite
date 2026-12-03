using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Windows;
using DriverSuite.Core.Backup;
using DriverSuite.Core.History;
using DriverSuite.Windows.Hardware;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Net;
using DriverSuite.Core.Restore;
using DriverSuite.Core.Settings;
using DriverSuite.Windows;
using DriverSuite.Windows.Backup;

namespace DriverSuite.Recovery;

/// <summary>
/// Steuerung des eigenständigen Wiederherstellungsstarters. Bewusst ohne MVVM-Bibliothek,
/// damit das Paket klein und von der Hauptanwendung unabhängig bleibt.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RecoveryViewModel : INotifyPropertyChanged
{
    private readonly RecoveryController _controller;
    private readonly AppLog _log;
    private readonly AppPaths _paths;
    private LoadedBackup? _backup;
    private ScanResult? _current;
    private RestorePlan? _plan;
    private CancellationTokenSource? _cts;

    public RecoveryViewModel()
    {
        _paths = new AppPaths();
        _paths.EnsureCreated();
        _log = new AppLog(_paths.Logs);
        _controller = new RecoveryController(_log);
        _log.Info(LogCategory.General, "Wiederherstellungsstarter gestartet.");
    }

    public ObservableCollection<BackupLocation> Backups { get; } = [];
    public ObservableCollection<PackageRow> Packages { get; } = [];
    public ObservableCollection<string> ProgressLines { get; } = [];

    private BackupLocation? _selectedBackup;
    public BackupLocation? SelectedBackup { get => _selectedBackup; set { _selectedBackup = value; Raise(); } }

    private string _status = "Bitte USB-Stick mit Treibersicherung anschließen und auf „Sicherungen suchen“ klicken.";
    public string Status { get => _status; set { _status = value; Raise(); } }
    private bool _busy; public bool Busy { get => _busy; set { _busy = value; Raise(); Raise(nameof(NotBusy)); } }
    public bool NotBusy => !_busy;
    private double _progress; public double Progress { get => _progress; set { _progress = value; Raise(); } }
    private bool _indeterminate; public bool Indeterminate { get => _indeterminate; set { _indeterminate = value; Raise(); } }

    private string _backupInfo = ""; public string BackupInfo { get => _backupInfo; set { _backupInfo = value; Raise(); } }
    private string _hardwareInfo = ""; public string HardwareInfo { get => _hardwareInfo; set { _hardwareInfo = value; Raise(); } }
    private string? _warning; public string? Warning { get => _warning; set { _warning = value; Raise(); } }
    private string? _rebootHint; public string? RebootHint { get => _rebootHint; set { _rebootHint = value; Raise(); } }
    private bool _planReady; public bool PlanReady { get => _planReady; set { _planReady = value; Raise(); } }

    public async Task SearchBackupsAsync()
    {
        await RunAsync("Suche Sicherungen auf angeschlossenen Datenträgern …", async ct =>
        {
            var found = await Task.Run(() => _controller.FindBackups(), ct);
            Backups.Clear();
            foreach (var b in found) Backups.Add(b);
            SelectedBackup = Backups.FirstOrDefault();
            Status = found.Count == 0
                ? "Keine Treibersicherung gefunden. Ist der richtige USB-Stick angeschlossen? Sie können den Ordner auch manuell auswählen."
                : $"{found.Count} Sicherung(en) gefunden. Bitte auswählen und analysieren.";
        });
    }

    public void SelectManualFolder(string folder)
    {
        if (!BackupLayout.LooksLikeBackup(folder) && BackupLayout.FindBackups(folder) is { Count: > 0 } sub) folder = sub[0];
        if (!BackupLayout.LooksLikeBackup(folder)) { Status = "In diesem Ordner wurde keine gültige Treibersicherung gefunden."; return; }
        var loc = new BackupLocation(Path.GetFullPath(folder), Path.GetPathRoot(folder) ?? folder, null, false, 0, 0);
        if (!Backups.Any(b => string.Equals(b.BackupRoot, loc.BackupRoot, StringComparison.OrdinalIgnoreCase))) Backups.Add(loc);
        SelectedBackup = Backups.First(b => string.Equals(b.BackupRoot, loc.BackupRoot, StringComparison.OrdinalIgnoreCase));
    }

    public async Task AnalyzeAsync()
    {
        if (SelectedBackup is null) { Status = "Bitte zuerst eine Sicherung auswählen."; return; }
        await RunAsync("Lade Sicherung und prüfe Integrität …", async ct =>
        {
            var progress = new Progress<BackupProgress>(p => { Status = p.Text; if (p.Fraction is { } f) { Indeterminate = false; Progress = f * 100; } });
            _backup = await _controller.LoadAsync(SelectedBackup.BackupRoot, progress, ct);
            var m = _backup.Manifest;
            BackupInfo = $"Sicherung vom {m.CreatedAt:dd.MM.yyyy HH:mm}\nUrsprünglicher PC: {m.System.Manufacturer} {m.System.Model}\nWindows: {m.System.Os.FriendlyName}\n" +
                         $"{m.Packages.Count} Treiberpakete ({m.Packages.Count(p => p.IsNetwork)} Netzwerk)\n" +
                         (_backup.Integrity.ChecksumFileMissing ? "Keine Prüfsummen vorhanden" :
                          _backup.Integrity.IsIntact ? $"Integrität bestätigt ({_backup.Integrity.FilesChecked} Dateien)" :
                          $"ACHTUNG: {_backup.Integrity.Issues.Count} Datei(en) beschädigt/fehlen");

            Status = "Analysiere aktuelle Hardware …";
            _current = await Task.Run(() => _controller.ScanCurrentHardware(ct), ct);
            _plan = _controller.BuildPlan(_backup, _current);
            var c = _plan.Comparison;
            HardwareInfo = $"Aktueller PC: {c.CurrentComputer}\nWindows: {c.CurrentWindows}\n" +
                           (c.SameComputerModel ? "Gleiches PC-Modell wie die Sicherung." : "Anderes/geändertes PC-Modell – es werden nur passende Treiber angeboten.") +
                           (c.NewDevices.Count > 0 ? $"\nNeue Geräte: {c.NewDevices.Count}" : "") + (c.MissingDevices.Count > 0 ? $"\nNicht mehr vorhanden: {c.MissingDevices.Count}" : "");

            Packages.Clear();
            foreach (var pp in _plan.Packages) Packages.Add(new PackageRow(pp));
            var installable = _plan.ToInstall.Count();
            PlanReady = true;
            var connectivity = await _controller.CheckConnectivityAsync(ct);
            Warning = BuildWarning(connectivity);
            Status = installable == 0
                ? "Es wurden keine passenden Treiber zur Installation gefunden (eventuell ist bereits alles aktuell)."
                : $"{installable} passende Treiber gefunden ({_plan.ToInstall.Count(p => p.IsNetwork)} Netzwerk). Netzwerk-Treiber werden zuerst installiert.";
        });
    }

    public async Task RestoreAsync(bool onlyNetwork)
    {
        if (_plan is null || _backup is null || _current is null) return;
        var selected = Packages.Where(r => r.Selected && r.Plan.Decision == PackageDecision.Install && (!onlyNetwork || r.Plan.IsNetwork)).Select(r => r.Plan).ToList();
        if (selected.Count == 0) { Status = "Keine Treiber ausgewählt."; return; }
        if (MessageBox.Show($"{selected.Count} Treiber werden jetzt installiert. Vorher werden Prüfsumme und Signatur kontrolliert. Es erfolgt kein automatischer Neustart.\n\nFortfahren?",
            "Treiber wiederherstellen", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        await RunAsync("Stelle Treiber wieder her …", async ct =>
        {
            ProgressLines.Clear();
            RebootHint = null;
            var progress = new Progress<BackupProgress>(p => { ProgressLines.Add($"{DateTime.Now:HH:mm:ss}  {p.Text}"); Status = p.Text; if (p.Fraction is { } f) { Indeterminate = false; Progress = f * 100; } });
            var svc = new DriverRestoreService(_log);
            var result = await svc.RestoreAsync(_backup.Layout, _plan, selected, _current.System.Os, _paths.HistoryFile, _backup.Layout.Logs, progress, ct);
            foreach (var it in result.Items)
                ProgressLines.Add($"{(it.Outcome is InstallOutcome.Success or InstallOutcome.SuccessRebootRequired ? "✔" : "✖")} {it.DeviceName}: {it.Message}");
            if (result.AnyRebootRequired) RebootHint = "Mindestens ein Treiber benötigt einen Neustart. Bitte starten Sie den PC selbst neu.";
            // Nach der Wiederherstellung erneut prüfen, welche Geräte noch Treiber brauchen.
            _current = await Task.Run(() => _controller.ScanCurrentHardware(ct), ct);
            _plan = _controller.BuildPlan(_backup, _current);
            Packages.Clear();
            foreach (var pp in _plan.Packages) Packages.Add(new PackageRow(pp));
            var net = result.NetworkInstalled;
            Status = $"Fertig: {result.Installed} von {selected.Count} Treibern installiert" + (net > 0 ? $", davon {net} Netzwerk-Treiber. Internetverbindung sollte nun möglich sein." : ".") +
                     (result.ReportPath is not null ? $" Bericht: {result.ReportPath}" : "");
        });
    }

    private string? BuildWarning(ConnectivityState c)
    {
        var parts = new List<string>();
        if (_backup is { Integrity.ChecksumFileMissing: false, Integrity.IsIntact: false })
            parts.Add($"Die Sicherung ist teilweise beschädigt ({_backup.Integrity.Issues.Count} Datei[en]). Betroffene Treiber werden nicht installiert.");
        if (c != ConnectivityState.Internet)
            parts.Add("Keine Internetverbindung. Die Wiederherstellung funktioniert vollständig offline. Netzwerk-Treiber werden zuerst installiert, damit danach wieder Internet verfügbar ist.");
        return parts.Count > 0 ? string.Join("\n", parts) : null;
    }

    public void Cancel() { _cts?.Cancel(); Status = "Abbruch angefordert …"; }

    private async Task RunAsync(string text, Func<CancellationToken, Task> action)
    {
        if (Busy) return;
        Busy = true; Indeterminate = true; Status = text;
        _cts = new CancellationTokenSource();
        try { await action(_cts.Token); }
        catch (OperationCanceledException) { Status = "Vorgang abgebrochen."; }
        catch (Exception ex)
        {
            _log.Error(LogCategory.General, "Fehler: " + text, ex.ToString());
            Status = "Fehler: " + ex.Message;
            MessageBox.Show(ex.Message + "\n\nDetails stehen im Protokoll.", "Wiederherstellung", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { Busy = false; Indeterminate = false; Progress = 0; _cts?.Dispose(); _cts = null; }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

[SupportedOSPlatform("windows")]
public sealed class PackageRow(PackagePlan plan) : INotifyPropertyChanged
{
    public PackagePlan Plan { get; } = plan;
    private bool _selected = plan.Preselected;
    public bool Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }
    public bool CanSelect => Plan.Decision == PackageDecision.Install;
    public string Name => Plan.Package.OriginalInfName ?? Plan.Package.Id;
    public string Provider => Plan.Package.Provider ?? "";
    public string Version => Plan.Package.Version ?? "";
    public string Category => Core.Hardware.DeviceClassifier.CategoryDisplayName(Plan.Package.Category);
    public bool IsNetwork => Plan.IsNetwork;
    public string Device => string.Join(", ", Plan.NeededMatches.Select(m => m.Device.DisplayName).DefaultIfEmpty(string.Join(", ", Plan.Package.DeviceNames)).Distinct());
    public string DecisionText => Plan.Decision switch
    {
        PackageDecision.Install => "Wird installiert",
        PackageDecision.AlreadyInstalled => "Bereits aktuell",
        PackageDecision.NotNeeded => "Hardware nicht vorhanden",
        PackageDecision.Incompatible => "Nicht kompatibel",
        PackageDecision.Corrupt => "Beschädigt – übersprungen",
        PackageDecision.Untrusted => "Nicht signiert – übersprungen",
        _ => "Nicht lesbar",
    };
    public string Reason => Plan.Reason;
    public event PropertyChangedEventHandler? PropertyChanged;
}
