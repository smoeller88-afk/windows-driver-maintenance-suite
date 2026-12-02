using CommunityToolkit.Mvvm.ComponentModel;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Security;

namespace DriverSuite.App.ViewModels;

/// <summary>Eine Zeile der Geräte-/Treiberliste.</summary>
public sealed partial class DeviceRowViewModel : ObservableObject
{
    public DeviceRowViewModel(DeviceAnalysis analysis)
    {
        Analysis = analysis;
        _isSelected = analysis.AutoInstallAllowed && analysis.Status is DriverStatus.Missing or DriverStatus.Faulty or DriverStatus.Outdated or DriverStatus.UpdateRecommended;
    }

    public DeviceAnalysis Analysis { get; }
    public DeviceInfo Device => Analysis.Device;

    [ObservableProperty] private bool _isSelected;

    public string Name => Device.DisplayName;
    public string Category => DeviceClassifier.CategoryDisplayName(Device.Category);
    public DeviceCategory CategoryKind => Device.Category;
    public DriverStatus Status => Analysis.Status;
    public string StatusText => DriverAnalyzer.StatusDisplayName(Analysis.Status);
    public string Manufacturer => Device.Manufacturer ?? Analysis.Identification.VendorName ?? "";
    public string InstalledVersion => Device.Driver?.Version ?? "–";
    public string InstalledDate => Device.Driver?.Date?.ToString("dd.MM.yyyy") ?? "";
    public string InstalledProvider => Device.Driver?.Provider ?? "";
    public string InfName => Device.Driver?.InfName ?? "";
    public string HardwareId => Device.HardwareIds.FirstOrDefault() ?? Device.InstanceId;
    public string Recommendation => Analysis.Recommended is { } r ? $"{r.Version} ({r.Date:dd.MM.yyyy}) – {r.SourceName}" : "";
    public bool CanInstall => Analysis.Recommended is not null && !Analysis.RequiresExplicitConsent;
    public string ProblemText => DeviceProblemCodes.Describe(Device.ProblemCode);

    /// <summary>Ausführliche technische Details für das Detailfenster.</summary>
    public string Details
    {
        get
        {
            var d = Device;
            var lines = new List<string>
            {
                $"Gerät: {d.DisplayName}",
                $"Kategorie: {Category}   Klasse: {d.ClassName} {d.ClassGuid}",
                $"Hersteller (laut Treiber): {d.Manufacturer}",
                $"Identifikation: {Analysis.Identification.Explanation} (Sicherheit: {Analysis.Identification.Confidence})",
                $"Status: {StatusText} – {ProblemText}",
                $"Instanz-ID: {d.InstanceId}",
                $"Ort: {d.LocationInfo}",
                $"Dienst: {d.Service}",
                "",
                "Hardware-IDs:",
            };
            lines.AddRange(d.HardwareIds.Select(i => "  " + i));
            lines.Add("Kompatible IDs:");
            lines.AddRange(d.CompatibleIds.Select(i => "  " + i));
            lines.Add("");
            if (d.Driver is { } drv)
            {
                lines.Add($"Installierter Treiber: {drv.Version} vom {drv.Date:dd.MM.yyyy}");
                lines.Add($"  Anbieter: {drv.Provider}   INF: {drv.InfName} [{drv.InfSection}]");
                lines.Add($"  Zugeordnet über: {drv.MatchingDeviceId}   Rang: 0x{drv.Rank:X}   {(drv.IsInbox == true ? "Windows-Bordtreiber" : "Drittanbieter-/OEM-Paket")}");
            }
            else lines.Add("Kein Treiber installiert.");
            lines.Add("");
            lines.Add($"Gefundene Treiber ({Analysis.Candidates.Count}):");
            foreach (var c in Analysis.Candidates)
                lines.Add($"  {(ReferenceEquals(c, Analysis.Recommended) ? "► " : "  ")}{c.Title} | {c.Version} | {c.Date:dd.MM.yyyy} | {c.SourceName} | {DescribeMatch(c)} | {SignerClassifier.Describe(c.Signature)}");
            if (Analysis.Notes.Count > 0) { lines.Add(""); lines.Add("Hinweise:"); lines.AddRange(Analysis.Notes.Select(n => "  • " + n)); }
            if (Analysis.AutoInstallBlockedReason is { } b) lines.Add("  • Keine automatische Installation: " + b);
            return string.Join(Environment.NewLine, lines);
        }
    }

    private static string DescribeMatch(DriverCandidate c) => c.MatchKind switch
    {
        MatchKind.HardwareIdWithSubsystem => "exakte OEM-ID",
        MatchKind.HardwareId => "exakte Hardware-ID",
        MatchKind.CompatibleId => "nur kompatible ID",
        _ => "wird nach Download geprüft",
    };
}
