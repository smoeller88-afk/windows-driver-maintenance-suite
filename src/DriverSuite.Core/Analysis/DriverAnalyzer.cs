using DriverSuite.Core.Hardware;
using DriverSuite.Core.Identification;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Analysis;

public enum DriverStatus
{
    /// <summary>Treiber installiert, keine neuere passende Version bekannt.</summary>
    UpToDate,
    /// <summary>Kein Treiber installiert.</summary>
    Missing,
    /// <summary>Treiber installiert, Gerät meldet einen treiberbezogenen Fehler.</summary>
    Faulty,
    /// <summary>Deutlich neuerer passender Treiber verfügbar (≥ 12 Monate oder generischer Microsoft-Treiber statt Herstellertreiber).</summary>
    Outdated,
    /// <summary>Neuerer, gleichwertig oder besser passender Treiber verfügbar.</summary>
    UpdateRecommended,
    /// <summary>Neuerer Treiber verfügbar, aber weniger spezifisch, als optional markiert oder unsichere Datumslage.</summary>
    UpdateOptional,
    /// <summary>Gerät kann nicht sicher identifiziert werden.</summary>
    Uncertain,
    /// <summary>Gerät ist nicht angeschlossen (Phantomgerät).</summary>
    NotPresent,
    /// <summary>Gerät benötigt keinen eigenen Treiber oder ist deaktiviert.</summary>
    NotApplicable,
}

public sealed class DeviceAnalysis
{
    public required DeviceInfo Device { get; init; }
    public required DeviceIdentification Identification { get; init; }
    public DriverStatus Status { get; set; }
    public List<DriverCandidate> Candidates { get; } = [];
    public DriverCandidate? Recommended { get; set; }
    public List<string> Notes { get; } = [];
    public bool AutoInstallAllowed { get; set; }
    public string? AutoInstallBlockedReason { get; set; }
    /// <summary>Firmware/BIOS: nur mit ausdrücklicher Zustimmung.</summary>
    public bool RequiresExplicitConsent { get; set; }

    public bool NeedsAttention => Status is DriverStatus.Missing or DriverStatus.Faulty or DriverStatus.Outdated
        or DriverStatus.UpdateRecommended or DriverStatus.Uncertain;
}

public sealed class AnalysisOptions
{
    /// <summary>Ab diesem Altersunterschied gilt ein Treiber als veraltet.</summary>
    public TimeSpan OutdatedThreshold { get; init; } = TimeSpan.FromDays(365);
    public bool IncludeNotPresentDevices { get; init; }
}

/// <summary>
/// Kernlogik der Treiberanalyse. Vergleicht installierte Treiber mit Kandidaten aus
/// offiziellen Quellen und entscheidet nach festen Sicherheitsregeln, ob eine
/// automatische Installation zulässig ist.
/// </summary>
public static class DriverAnalyzer
{
    public static IReadOnlyList<DeviceAnalysis> Analyze(
        IEnumerable<DeviceInfo> devices, IEnumerable<DriverCandidate> candidates, AnalysisOptions? options = null)
    {
        options ??= new AnalysisOptions();
        var byDevice = candidates.GroupBy(c => c.DeviceInstanceId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var list = new List<DeviceAnalysis>();
        foreach (var d in devices)
        {
            if (!d.IsPresent && !options.IncludeNotPresentDevices) continue;
            list.Add(AnalyzeDevice(d, byDevice.GetValueOrDefault(d.InstanceId) ?? [], options));
        }
        return list;
    }

    public static DeviceAnalysis AnalyzeDevice(DeviceInfo device, IReadOnlyList<DriverCandidate> candidates, AnalysisOptions? options = null)
    {
        options ??= new AnalysisOptions();
        if (device.Category == DeviceCategory.Other) device.Category = DeviceClassifier.Classify(device);
        var ident = DeviceIdentifier.Identify(device);
        var a = new DeviceAnalysis { Device = device, Identification = ident };

        if (!device.IsPresent || device.ProblemCode == DeviceProblemCodes.Phantom)
        {
            a.Status = DriverStatus.NotPresent;
            a.Notes.Add("Gerät ist derzeit nicht angeschlossen.");
            return a;
        }

        // Kandidaten bereinigen und bewerten
        foreach (var c in candidates)
        {
            if (c.MatchedId is { } mid && c.MatchKind != MatchKind.Unconfirmed)
            {
                var r = DriverMatcher.RankOf(device, mid);
                if (r is null) continue; // passt nicht zu diesem Gerät → verwerfen
                c.MatchRank = r.Value;
                c.MatchKind = DriverMatcher.KindOf(device, mid, r.Value);
            }
            if (c.OsApplicable == false) continue;
            if (c.Signature is SignatureState.Unsigned or SignatureState.Invalid)
            {
                a.Notes.Add($"Treiber \"{c.Title}\" verworfen: keine gültige Signatur.");
                continue;
            }
            a.Candidates.Add(c);
        }
        a.Candidates.Sort(CompareCandidates);

        var installedVersion = DriverVersion.ParseOrNull(device.Driver?.Version);
        var installedDate = device.Driver?.Date;
        var installedRank = DriverMatcher.InstalledRank(device);

        // Neuere Kandidaten: keine Downgrades.
        var newer = a.Candidates.Where(c => IsNewer(c, installedVersion, installedDate)).ToList();
        var best = newer.FirstOrDefault();

        // Status bestimmen
        var hasDriver = device.HasDriver;
        var problem = device.ProblemCode;
        if (problem == DeviceProblemCodes.Disabled || problem == DeviceProblemCodes.HardwareDisabled)
        {
            a.Status = DriverStatus.NotApplicable;
            a.Notes.Add(DeviceProblemCodes.Describe(problem));
            return a;
        }

        if (!hasDriver && (problem == DeviceProblemCodes.FailedInstall || problem == DeviceProblemCodes.NotConfigured || device.Category == DeviceCategory.Unknown))
        {
            a.Status = ident.Confidence <= IdentificationConfidence.Low ? DriverStatus.Uncertain : DriverStatus.Missing;
            best = a.Candidates.FirstOrDefault();
            a.Notes.Add(DeviceProblemCodes.Describe(problem == 0 ? DeviceProblemCodes.FailedInstall : problem));
        }
        else if (!hasDriver)
        {
            a.Status = DriverStatus.NotApplicable;
            a.Notes.Add("Für dieses Gerät ist kein eigener Treiber erforderlich.");
            return a;
        }
        else if (problem != 0 && DeviceProblemCodes.IsDriverRelated(problem))
        {
            a.Status = DriverStatus.Faulty;
            a.Notes.Add(DeviceProblemCodes.Describe(problem));
            // Bei fehlerhaftem Treiber darf auch ein gleich alter, aber anderer passender Treiber helfen.
            best ??= a.Candidates.FirstOrDefault(c => !IsOlder(c, installedVersion, installedDate));
        }
        else if (best is null)
        {
            a.Status = DriverStatus.UpToDate;
            if (problem != 0) a.Notes.Add(DeviceProblemCodes.Describe(problem));
        }
        else
        {
            var lessSpecific = installedRank is { } ir && best.MatchRank > ir && best.MatchKind != MatchKind.Unconfirmed;
            var dateUnclear = best.Date is null || installedDate is null || best.Date < installedDate;
            var genericToVendor = device.Driver?.IsInbox == true && best.Provider is { } p && !p.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
            if (lessSpecific)
            {
                a.Status = DriverStatus.UpdateOptional;
                a.Notes.Add("Der installierte Treiber passt genauer zu diesem Gerät (z. B. OEM-spezifisch). Die neuere Version ist allgemeiner und wird nur optional angeboten.");
            }
            else if (best.MarkedOptional)
            {
                a.Status = DriverStatus.UpdateOptional;
                a.Notes.Add("Die Quelle kennzeichnet dieses Update als optional.");
            }
            else if (best.Version is not null && installedVersion is not null && best.Version > installedVersion && dateUnclear && best.Source != DriverSourceKind.WindowsUpdate)
            {
                a.Status = DriverStatus.UpdateOptional;
                // Datumslage genau benennen: unbekannt ≠ "nicht neuer".
                a.Notes.Add(best.Date is null
                    ? "Höhere Versionsnummer gefunden; das Treiberdatum wird erst nach dem Download aus der INF bestätigt. Vorsichtshalber nur optional."
                    : installedDate is null
                        ? "Höhere Versionsnummer gefunden; das Datum des installierten Treibers ist unbekannt. Vorsichtshalber nur optional."
                        : "Höhere Versionsnummer, aber das Treiberdatum ist nicht neuer als beim installierten Treiber. Bitte manuell prüfen.");
            }
            else if (genericToVendor || (best.Date is { } bd && installedDate is { } id && bd - id >= options.OutdatedThreshold))
            {
                a.Status = DriverStatus.Outdated;
            }
            else
            {
                a.Status = DriverStatus.UpdateRecommended;
            }
            if (problem != 0) a.Notes.Add(DeviceProblemCodes.Describe(problem));
        }

        a.Recommended = best;
        EvaluateAutoInstall(a, installedVersion, installedDate);
        return a;
    }

    /// <summary>Sicherheitsregeln für eine automatische Installation.</summary>
    private static void EvaluateAutoInstall(DeviceAnalysis a, DriverVersion? installedVersion, DateTime? installedDate)
    {
        var c = a.Recommended;
        string? block = null;
        if (c is null) block = "Kein passender Treiber aus einer offiziellen Quelle gefunden.";
        else if (c.IsFirmware || a.Device.Category == DeviceCategory.Firmware)
        {
            a.RequiresExplicitConsent = true;
            block = "Firmware-/BIOS-Updates werden nie automatisch installiert. Ausdrückliche Zustimmung erforderlich.";
        }
        else if (a.Status is DriverStatus.Uncertain)
            block = "Das Gerät ist nicht eindeutig identifiziert. Es wird kein Treiber automatisch installiert.";
        else if (a.Identification.Confidence < IdentificationConfidence.Medium)
            block = "Die Hardwarezuordnung ist unsicher.";
        else if (a.Status is DriverStatus.UpdateOptional)
            block = "Optionales Update – nur nach Auswahl durch den Benutzer.";
        else if (c.MatchKind == MatchKind.CompatibleId)
            block = "Der Treiber passt nur über eine generische kompatible ID.";
        else if (c.OsApplicable is null && c.Source != DriverSourceKind.WindowsUpdate && c.MatchKind == MatchKind.Unconfirmed)
            block = null; // wird nach dem Download über die INF bestätigt (siehe Installationsablauf)
        else if (c.Version is { } cv && installedVersion is { } iv && cv < iv)
            block = "Downgrade – wird nicht automatisch durchgeführt.";

        a.AutoInstallAllowed = block is null;
        a.AutoInstallBlockedReason = block;
    }

    /// <summary>Sortierung wie Windows: bester Rang, dann neuestes Datum, dann höchste Version; WU/Katalog vor lokalen Quellen bei Gleichstand.</summary>
    public static int CompareCandidates(DriverCandidate x, DriverCandidate y)
    {
        var r = Rank(x).CompareTo(Rank(y));
        if (r != 0) return r;
        var d = (y.Date ?? DateTime.MinValue).CompareTo(x.Date ?? DateTime.MinValue);
        if (d != 0) return d;
        var v = (y.Version?.ToUInt64() ?? 0).CompareTo(x.Version?.ToUInt64() ?? 0);
        if (v != 0) return v;
        return SourcePriority(x.Source).CompareTo(SourcePriority(y.Source));

        static int Rank(DriverCandidate c) => c.MatchKind == MatchKind.Unconfirmed ? DriverMatcher.CompatibleIdOffset - 1 : c.MatchRank;
    }

    private static int SourcePriority(DriverSourceKind k) => k switch
    {
        DriverSourceKind.LocalRepository => 0, // gesicherter Originaltreiber hat Vorrang (siehe Neuinstallations-Assistent)
        DriverSourceKind.Vendor => 1,
        DriverSourceKind.WindowsUpdate => 2,
        DriverSourceKind.MicrosoftUpdateCatalog => 3,
        _ => 9,
    };

    public static bool IsNewer(DriverCandidate c, DriverVersion? installedVersion, DateTime? installedDate)
    {
        if (installedVersion is null && installedDate is null) return true;
        if (c.Version is { } v && installedVersion is { } iv)
        {
            // Höhere Version gilt als neuer; ein widersprüchliches Datum wird später als "optional" eingestuft.
            if (v > iv) return true;
            if (v < iv) return false;
            return c.Date is { } d && installedDate is { } id && d > id;
        }
        return c.Date is { } cd && installedDate is { } idt && cd > idt;
    }

    private static bool IsOlder(DriverCandidate c, DriverVersion? installedVersion, DateTime? installedDate) =>
        c.Version is { } v && installedVersion is { } iv && v < iv;

    public static string StatusDisplayName(DriverStatus s) => s switch
    {
        DriverStatus.UpToDate => "Aktuell",
        DriverStatus.Missing => "Treiber fehlt",
        DriverStatus.Faulty => "Fehlerhaft",
        DriverStatus.Outdated => "Veraltet",
        DriverStatus.UpdateRecommended => "Update empfohlen",
        DriverStatus.UpdateOptional => "Optionales Update",
        DriverStatus.Uncertain => "Nicht eindeutig identifiziert",
        DriverStatus.NotPresent => "Nicht angeschlossen",
        DriverStatus.NotApplicable => "Kein Treiber nötig / deaktiviert",
        _ => s.ToString(),
    };
}
