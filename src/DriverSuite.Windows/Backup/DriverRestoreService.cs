using System.Runtime.Versioning;
using DriverSuite.Core.Backup;
using DriverSuite.Core.History;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Models;
using DriverSuite.Core.Restore;
using DriverSuite.Windows.Drivers;
using DriverSuite.Windows.Hardware;
using DriverSuite.Windows.Platform;
using DriverSuite.Windows.Security;

namespace DriverSuite.Windows.Backup;

public sealed record RestoreItemResult(string DeviceName, string PackageName, bool Network, InstallOutcome Outcome, bool RebootRequired, string Message);

public sealed record RestoreResult(IReadOnlyList<RestoreItemResult> Items, bool AnyRebootRequired, string? ReportPath)
{
    public int Installed => Items.Count(i => i.Outcome is InstallOutcome.Success or InstallOutcome.SuccessRebootRequired);
    public int NetworkInstalled => Items.Count(i => i.Network && i.Outcome is InstallOutcome.Success or InstallOutcome.SuccessRebootRequired);
}

/// <summary>
/// Installiert ausgewählte Treiber aus einer Sicherung. Vor jeder Installation werden erneut
/// Prüfsumme (sofern vorhanden) und Signatur des Pakets kontrolliert. Netzwerk-Treiber zuerst.
/// Benötigt Administratorrechte. Es wird kein Neustart ausgelöst.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DriverRestoreService(AppLog log)
{
    public async Task<RestoreResult> RestoreAsync(BackupLayout layout, RestorePlan plan, IEnumerable<PackagePlan> selected,
        OsInfo os, string? historyFile, string? reportFolder, IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        var items = new List<RestoreItemResult>();
        var history = historyFile is not null ? new DriverHistoryStore(historyFile) : null;
        // Netzwerk zuerst, damit danach ggf. online aktuellere Treiber geholt werden können.
        var list = selected.OrderByDescending(p => p.IsNetwork).ThenBy(p => p.Package.Category).ToList();

        for (var i = 0; i < list.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var pp = list[i];
            var pkg = pp.Package;
            var devName = string.Join(", ", pp.NeededMatches.Select(m => m.Device.DisplayName).DefaultIfEmpty(pkg.DeviceNames.FirstOrDefault() ?? pkg.Id).Distinct());
            progress?.Report(new("restore", $"{(pkg.IsNetwork ? "[Netzwerk] " : "")}{devName}: {pkg.OriginalInfName}", (double)i / list.Count));

            var infPath = pp.InfPath ?? Path.Combine(layout.Root, pkg.InfFile.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(infPath)) { Add(items, pkg, devName, InstallOutcome.Failed, false, "Treiberdatei in der Sicherung nicht gefunden."); continue; }

            // Integrität dieses Pakets erneut prüfen
            var integ = await ChecksumManifest.VerifyAsync(layout, [pkg.Folder], null, ct).ConfigureAwait(false);
            if (!integ.ChecksumFileMissing && integ.Issues.Count > 0)
            {
                log.Error(LogCategory.Restore, $"Integritätsfehler bei {pkg.OriginalInfName}: {integ.Issues.Count} Datei(en) verändert/fehlen.");
                Add(items, pkg, devName, InstallOutcome.Failed, false, "Abgelehnt: Prüfsumme der Treiberdateien stimmt nicht.");
                continue;
            }
            var sig = SignatureVerifier.VerifyDriverPackage(infPath, os);
            log.Write(sig.Valid ? LogLevel.Info : LogLevel.Error, LogCategory.Signature, $"{pkg.OriginalInfName}: {sig.Message}", sig.Signer, sig.ErrorCode);
            if (!sig.Valid) { Add(items, pkg, devName, InstallOutcome.Failed, false, "Abgelehnt: " + sig.Message); continue; }

            progress?.Report(new("restore", $"Installiere {pkg.OriginalInfName} …", (double)(i + 0.5) / list.Count));
            var p = await PnpUtil.AddAndInstallAsync(infPath, ct).ConfigureAwait(false);
            log.Write(p.Outcome == InstallOutcome.Failed ? LogLevel.Error : LogLevel.Info, LogCategory.Restore, $"{pkg.OriginalInfName}: {p.Message}", p.RawOutput.Trim(), p.ExitCode);
            Add(items, pkg, devName, p.Outcome, p.RebootRequired, p.Message);

            history?.Append(new DriverHistoryEntry
            {
                DeviceName = devName, DeviceInstanceId = pp.NeededMatches.FirstOrDefault()?.Device.InstanceId ?? pkg.DeviceInstanceIds.FirstOrDefault() ?? "",
                HardwareId = pp.NeededMatches.FirstOrDefault()?.MatchedId, NewVersion = pkg.Version, NewDate = pkg.Date, Provider = pkg.Provider,
                Source = "Treibersicherung (" + Path.GetFileName(layout.Root) + ")", PublishedInf = p.PublishedName, Outcome = p.Outcome,
                ErrorCode = p.Outcome == InstallOutcome.Failed ? p.ExitCode : null, ErrorMessage = p.Outcome == InstallOutcome.Failed ? p.Message : null,
                RebootRequired = p.RebootRequired, BackupPath = layout.Root,
            });
        }

        string? reportPath = null;
        if (reportFolder is not null)
        {
            try
            {
                Directory.CreateDirectory(reportFolder);
                reportPath = Path.Combine(reportFolder, $"Wiederherstellung_{DateTime.Now:yyyyMMdd_HHmmss}.html");
                var results = items.Select(it => (it.DeviceName, it.PackageName, it.Message, it.Outcome is InstallOutcome.Success or InstallOutcome.SuccessRebootRequired, it.RebootRequired)).ToList();
                await File.WriteAllTextAsync(reportPath, BackupReport.BuildRestoreReport(plan, results), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Warn(LogCategory.Restore, "Bericht konnte nicht geschrieben werden: " + ex.Message); }
        }
        return new RestoreResult(items, items.Any(i => i.RebootRequired), reportPath);
    }

    private static void Add(List<RestoreItemResult> list, BackupPackage pkg, string dev, InstallOutcome o, bool reboot, string msg) =>
        list.Add(new RestoreItemResult(dev, pkg.OriginalInfName ?? pkg.Id, pkg.IsNetwork, o, reboot, msg));
}
