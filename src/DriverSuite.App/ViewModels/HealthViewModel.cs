using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DriverSuite.Core.Archive;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Health;
using DriverSuite.Windows;
using Microsoft.Win32;

namespace DriverSuite.App.ViewModels;

/// <summary>Anzeige eines einzelnen Health-Check-Befunds.</summary>
public sealed class FindingRow
{
    public required string Severity { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Suggestions { get; init; }
    public required string Color { get; init; }
}

/// <summary>PC Health Check, Prüfung vorhandener Sicherungen und Import/Export von Treiberpaketen.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class HealthViewModel : ObservableObject
{
    private readonly DriverUpdateService _service;
    private HealthReport? _report;

    public HealthViewModel(DriverUpdateService service) => _service = service;

    public ObservableCollection<FindingRow> Findings { get; } = [];
    public ObservableCollection<string> ProgressLines { get; } = [];

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(SaveReportCommand), nameof(ExportDriversCommand), nameof(ImportDriversCommand))]
    private bool _busy;
    public bool NotBusy => !Busy;
    [ObservableProperty] private string _status = "Prüft Geräte, Treiber und den Windows-Systemzustand und gibt konkrete Lösungsvorschläge. Funktioniert auch offline.";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _indeterminate;
    [ObservableProperty] private bool _hasReport;

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RunAsync()
    {
        Busy = true; Indeterminate = true; Findings.Clear(); ProgressLines.Clear(); HasReport = false;
        var progress = new Progress<string>(s => { ProgressLines.Add(s); Status = s; });
        try
        {
            var scan = await _service.ScanAsync(CancellationToken.None);
            var analysis = await _service.AnalyzeAsync(scan, progress, CancellationToken.None);
            _report = await _service.HealthCheckAsync(analysis.Analyses, progress, CancellationToken.None);
            foreach (var f in _report.Findings) Findings.Add(ToRow(f));
            Summary = $"{_report.Headline}  (Probleme: {_report.CountOf(ProblemSeverity.Error)}, Hinweise: {_report.CountOf(ProblemSeverity.Warning)}, Infos: {_report.CountOf(ProblemSeverity.Info)})";
            Status = _report.OfflineMode ? "Fertig (Offline-Modus)." : "Fertig.";
            HasReport = true;
        }
        catch (Exception ex) { Status = "Fehler: " + ex.Message; }
        finally { Busy = false; Indeterminate = false; }
    }

    [RelayCommand(CanExecute = nameof(HasReport))]
    private void SaveReport()
    {
        if (_report is null) return;
        var dlg = new SaveFileDialog { FileName = "PC_Health_Check.html", Filter = "HTML-Bericht|*.html" };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, HealthReportHtml.Build(_report));
        Status = "Bericht gespeichert: " + dlg.FileName;
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ExportDriversAsync()
    {
        var pick = new OpenFolderDialog { Title = "Ordner mit Treiberpaketen (INF) wählen" };
        if (pick.ShowDialog() != true) return;
        var save = new SaveFileDialog { FileName = "Treiberpakete.zip", Filter = "Treiberarchiv|*.zip" };
        if (save.ShowDialog() != true) return;

        Busy = true; Indeterminate = true;
        var progress = new Progress<string>(s => { ProgressLines.Add(s); Status = s; });
        try
        {
            var sources = new List<ArchiveSource>();
            foreach (var dir in Directory.EnumerateDirectories(pick.FolderName, "*", SearchOption.AllDirectories).Prepend(pick.FolderName))
            {
                var inf = Directory.EnumerateFiles(dir, "*.inf", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (inf is not null) sources.Add(new ArchiveSource(Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)), dir, Path.GetFileName(inf)));
            }
            if (sources.Count == 0) { Status = "Keine Treiberpakete (INF) im gewählten Ordner gefunden."; return; }
            var m = await DriverArchive.ExportAsync(sources, save.FileName, progress, CancellationToken.None);
            Status = $"{m.Packages.Count} Paket(e) exportiert: {save.FileName}";
        }
        catch (Exception ex) { Status = "Fehler beim Export: " + ex.Message; }
        finally { Busy = false; Indeterminate = false; }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ImportDriversAsync()
    {
        var open = new OpenFileDialog { Title = "Treiberarchiv wählen", Filter = "Treiberarchiv|*.zip" };
        if (open.ShowDialog() != true) return;
        var into = new OpenFolderDialog { Title = "Zielordner für das lokale Treiberarchiv wählen" };
        if (into.ShowDialog() != true) return;

        Busy = true; Indeterminate = true;
        var progress = new Progress<string>(s => { ProgressLines.Add(s); Status = s; });
        try
        {
            var report = await DriverArchive.ImportAsync(open.FileName, into.FolderName, progress, CancellationToken.None);
            foreach (var r in report.Results) ProgressLines.Add($"{r.Decision}: {r.Name} – {r.Reason}");
            Status = $"{report.ImportedCount} Paket(e) importiert nach {into.FolderName}. Ordner in den Einstellungen als lokales Archiv eintragen, um ihn offline zu nutzen.";
        }
        catch (Exception ex) { Status = "Fehler beim Import: " + ex.Message; }
        finally { Busy = false; Indeterminate = false; }
    }

    private static FindingRow ToRow(HealthFinding f) => new()
    {
        Severity = f.Severity switch { ProblemSeverity.Error => "Problem", ProblemSeverity.Warning => "Hinweis", _ => "Info" },
        Title = f.Title,
        Description = f.Description,
        Suggestions = f.Suggestions.Count == 0 ? "" : "• " + string.Join("\n• ", f.Suggestions),
        Color = f.Severity switch { ProblemSeverity.Error => "#C42B1C", ProblemSeverity.Warning => "#9D5D00", _ => "#005FB8" },
    };
}
