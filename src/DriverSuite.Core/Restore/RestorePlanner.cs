using DriverSuite.Core.Backup;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Inf;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Restore;

public enum PackageDecision
{
    /// <summary>Passt zu mindestens einem aktuellen Gerät und wird benötigt.</summary>
    Install,
    /// <summary>Passt, aber ein gleich neuer oder neuerer, mindestens ebenso passender Treiber ist bereits installiert.</summary>
    AlreadyInstalled,
    /// <summary>Kein aktuell vorhandenes Gerät passt (Hardware nicht mehr vorhanden).</summary>
    NotNeeded,
    /// <summary>Paket unterstützt diese Windows-Version/Architektur nicht.</summary>
    Incompatible,
    /// <summary>Prüfsummen stimmen nicht oder Dateien fehlen.</summary>
    Corrupt,
    /// <summary>Paket war beim Sichern nicht gültig signiert.</summary>
    Untrusted,
    /// <summary>INF fehlt oder ist nicht lesbar.</summary>
    Unreadable,
}

public sealed record DeviceMatch(DeviceInfo Device, string MatchedId, int Rank, MatchKind Kind, bool Needed, string Reason);

public sealed class PackagePlan
{
    public required BackupPackage Package { get; init; }
    public PackageDecision Decision { get; set; }
    public string Reason { get; set; } = "";
    public List<DeviceMatch> Matches { get; } = [];
    public string? InfPath { get; set; }
    /// <summary>Vorauswahl: nur sichere Zuordnungen (Hardware-ID, nicht nur generische ID).</summary>
    public bool Preselected { get; set; }
    public bool IsNetwork => Package.IsNetwork;
    public IEnumerable<DeviceMatch> NeededMatches => Matches.Where(m => m.Needed);
}

public sealed class HardwareComparison
{
    public bool SameComputerModel { get; init; }
    public string BackupComputer { get; init; } = "";
    public string CurrentComputer { get; init; } = "";
    public string BackupWindows { get; init; } = "";
    public string CurrentWindows { get; init; } = "";
    public List<string> NewDevices { get; init; } = [];
    public List<string> MissingDevices { get; init; } = [];
}

public sealed class RestorePlan
{
    public required BackupManifest Manifest { get; init; }
    public required HardwareComparison Comparison { get; init; }
    public List<PackagePlan> Packages { get; } = [];
    /// <summary>Aktuelle Geräte ohne Treiber, für die die Sicherung keinen passenden Treiber enthält.</summary>
    public List<DeviceInfo> UncoveredDevices { get; } = [];
    public IEnumerable<PackagePlan> ToInstall => Packages.Where(p => p.Decision == PackageDecision.Install);
}

/// <summary>
/// Gleicht eine Treibersicherung mit der aktuell erkannten Hardware ab. Es werden nur Treiber vorgesehen,
/// deren INF die Hardware-ID eines vorhandenen Geräts für das aktuelle Windows unterstützt.
/// </summary>
public static class RestorePlanner
{
    public static RestorePlan Plan(BackupLayout layout, BackupManifest manifest, IReadOnlyList<DeviceInfo> currentDevices, SystemInfo current,
        IntegrityReport? integrity, bool networkFirst = true)
    {
        var present = currentDevices.Where(d => d.IsPresent).ToList();
        var plan = new RestorePlan { Manifest = manifest, Comparison = Compare(manifest, present, current) };

        foreach (var pkg in manifest.Packages)
        {
            var pp = new PackagePlan { Package = pkg };
            plan.Packages.Add(pp);
            var infPath = Path.Combine(layout.Root, pkg.InfFile.Replace('/', Path.DirectorySeparatorChar));
            pp.InfPath = infPath;

            if (integrity is { ChecksumFileMissing: false } && integrity.Affects(pkg.Folder))
            { Set(pp, PackageDecision.Corrupt, "Dateien des Pakets fehlen oder wurden verändert (Prüfsumme stimmt nicht)."); continue; }
            if (pkg.Signature is SignatureState.Unsigned or SignatureState.Invalid)
            { Set(pp, PackageDecision.Untrusted, "Das Paket war beim Sichern nicht gültig signiert."); continue; }
            if (!File.Exists(infPath)) { Set(pp, PackageDecision.Unreadable, "INF-Datei fehlt."); continue; }

            InfDriverPackage inf;
            try { inf = InfDriverPackage.Load(infPath); }
            catch (Exception ex) { Set(pp, PackageDecision.Unreadable, "INF nicht lesbar: " + ex.Message); continue; }

            var models = inf.GetModels(current.Os);
            if (models.Count == 0)
            { Set(pp, PackageDecision.Incompatible, $"Das Paket enthält keinen Abschnitt für {current.Os.FriendlyName}."); continue; }

            var pkgVersion = inf.Version ?? DriverVersion.ParseOrNull(pkg.Version);
            foreach (var device in present)
            {
                var m = DriverMatcher.Match(device, models);
                if (m is null) continue;
                var (needed, reason) = Evaluate(device, m, pkgVersion, inf.Date ?? pkg.Date);
                pp.Matches.Add(new DeviceMatch(device, m.MatchedDeviceId, m.Rank, m.Kind, needed, reason));
            }

            if (pp.Matches.Count == 0)
            {
                // Unterscheidung: Gerät ist vorhanden, wird vom Paket aber nur für eine andere Windows-Version
                // unterstützt (inkompatibel) – gegenüber "Gerät nicht mehr vorhanden" (nicht benötigt).
                var allModels = inf.GetAllModels();
                var supportedForOtherOs = allModels.Count > models.Count
                    && present.Any(device => DriverMatcher.Match(device, allModels) is not null);
                if (supportedForOtherOs)
                    Set(pp, PackageDecision.Incompatible, $"Ein vorhandenes Gerät wird vom Paket unterstützt, aber nicht für {current.Os.FriendlyName}.");
                else
                    Set(pp, PackageDecision.NotNeeded, "Keines der aktuell angeschlossenen Geräte passt zu diesem Treiber.");
            }
            else if (!pp.Matches.Any(m => m.Needed)) Set(pp, PackageDecision.AlreadyInstalled, pp.Matches[0].Reason);
            else
            {
                Set(pp, PackageDecision.Install, string.Join(" ", pp.NeededMatches.Select(m => $"{m.Device.DisplayName}: {m.Reason}").Distinct()));
                pp.Preselected = pp.NeededMatches.Any(m => m.Kind != MatchKind.CompatibleId);
            }
        }

        // Netzwerk zuerst, damit schnell wieder eine Internetverbindung besteht.
        var ordered = plan.Packages
            .OrderBy(p => p.Decision == PackageDecision.Install ? 0 : 1)
            .ThenBy(p => networkFirst && p.IsNetwork ? 0 : 1)
            .ThenBy(p => p.Package.Category)
            .ToList();
        plan.Packages.Clear();
        plan.Packages.AddRange(ordered);

        var covered = plan.ToInstall.SelectMany(p => p.NeededMatches).Select(m => m.Device.InstanceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        plan.UncoveredDevices.AddRange(present.Where(d => !d.HasDriver && d.ProblemCode is DeviceProblemCodes.FailedInstall or DeviceProblemCodes.NotConfigured
                                                          && !covered.Contains(d.InstanceId)));
        return plan;
    }

    private static (bool Needed, string Reason) Evaluate(DeviceInfo device, InfMatch m, DriverVersion? pkgVersion, DateTime? pkgDate)
    {
        if (!device.HasDriver)
            return (true, m.Kind == MatchKind.CompatibleId
                ? "Treiber fehlt; Paket passt nur über eine generische ID (bitte bewusst auswählen)."
                : "Treiber fehlt – gesicherter Originaltreiber passt.");
        if (device.ProblemCode != 0 && DeviceProblemCodes.IsDriverRelated(device.ProblemCode) && m.Kind != MatchKind.CompatibleId)
            return (true, "Gerät meldet einen Treiberfehler – gesicherter Originaltreiber passt.");

        var installedVersion = DriverVersion.ParseOrNull(device.Driver!.Version);
        var installedRank = DriverMatcher.InstalledRank(device);
        if (m.Kind == MatchKind.CompatibleId)
            return (false, "Installierter Treiber vorhanden; Paket passt nur generisch.");
        if (installedRank is { } ir && ir < m.Rank)
            return (false, "Installierter Treiber passt genauer zum Gerät.");
        if (pkgVersion is { } pv && installedVersion is { } iv)
        {
            if (pv > iv) return (true, $"Gesicherte Version {pv} ist neuer als installierte {iv}.");
            if (pv < iv) return (false, $"Installierte Version {iv} ist neuer – kein Downgrade.");
            return (false, $"Version {iv} ist bereits installiert.");
        }
        if (device.Driver.IsInbox == true)
            return (true, "Aktuell nur Windows-Standardtreiber – gesicherter Originaltreiber wird bevorzugt.");
        return (pkgDate is { } pd && device.Driver.Date is { } id && pd > id)
            ? (true, "Gesicherter Treiber ist neuer.")
            : (false, "Ein gleichwertiger Treiber ist bereits installiert.");
    }

    private static void Set(PackagePlan p, PackageDecision d, string reason) { p.Decision = d; p.Reason = reason; }

    public static HardwareComparison Compare(BackupManifest manifest, IReadOnlyList<DeviceInfo> present, SystemInfo current)
    {
        static string Key(DeviceInfo d) => d.HardwareIds.FirstOrDefault() ?? d.InstanceId;
        var before = manifest.Devices.Where(d => d.IsPresent && IsHardware(d)).GroupBy(Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var now = present.Where(IsHardware).GroupBy(Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var b = manifest.System;
        return new HardwareComparison
        {
            SameComputerModel = string.Equals(b.Manufacturer, current.Manufacturer, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(b.Model, current.Model, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(b.BaseBoardProduct, current.BaseBoardProduct, StringComparison.OrdinalIgnoreCase),
            BackupComputer = $"{b.Manufacturer} {b.Model} / {b.BaseBoardManufacturer} {b.BaseBoardProduct}".Trim(),
            CurrentComputer = $"{current.Manufacturer} {current.Model} / {current.BaseBoardManufacturer} {current.BaseBoardProduct}".Trim(),
            BackupWindows = b.Os.FriendlyName,
            CurrentWindows = current.Os.FriendlyName,
            NewDevices = now.Where(kv => !before.ContainsKey(kv.Key)).Select(kv => kv.Value.DisplayName).OrderBy(n => n).ToList(),
            MissingDevices = before.Where(kv => !now.ContainsKey(kv.Key)).Select(kv => kv.Value.DisplayName).OrderBy(n => n).ToList(),
        };
    }

    private static bool IsHardware(DeviceInfo d)
    {
        var bus = d.HardwareIds.Count > 0 ? HardwareId.Parse(d.HardwareIds[0]).Bus : "";
        return bus is "PCI" or "USB" or "HDAUDIO" or "ACPI" or "HID" or "BTHENUM" or "INTELAUDIO";
    }
}
