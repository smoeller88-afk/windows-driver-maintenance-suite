using System.Runtime.Versioning;
using DriverSuite.Core.History;
using DriverSuite.Core.Install;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Windows.Hardware;
using DriverSuite.Windows.Platform;
using DriverSuite.Windows.Security;

namespace DriverSuite.Windows.Drivers;

/// <summary>
/// Führt einen Installationsauftrag aus (läuft im erhöhten Prozess). Reihenfolge je Treiber:
/// Signatur erneut prüfen → aktuellen Treiber sichern → über pnputil bzw. Windows Update installieren →
/// Gerät neu einlesen → Historie schreiben. Abbruch ist nur zwischen zwei Treibern möglich,
/// damit kein Treiber halb installiert zurückbleibt. Es wird nie ein Neustart ausgelöst.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DriverInstallExecutor(AppLog log, OsInfo os)
{
    public async Task<InstallJobResult> ExecuteAsync(InstallJob job, IProgress<InstallProgressMessage>? progress, CancellationToken ct)
    {
        var result = new InstallJobResult { JobId = job.JobId };
        var history = job.HistoryFile is not null ? new DriverHistoryStore(job.HistoryFile) : null;
        var enumerator = new SetupApiDeviceEnumerator();

        if (job.CreateRestorePoint)
        {
            progress?.Report(new(null, "restorepoint", "Erstelle Systemwiederherstellungspunkt …", null));
            var (ok, msg) = RestorePointService.Create("DriverSuite: Treiberinstallation");
            result.RestorePointCreated = ok;
            result.RestorePointMessage = msg;
            log.Write(ok ? LogLevel.Info : LogLevel.Warning, LogCategory.Installation, msg);
        }

        for (var i = 0; i < job.Tasks.Count; i++)
        {
            var task = job.Tasks[i];
            var r = new InstallTaskResult { TaskId = task.TaskId };
            result.Results.Add(r);
            if (ct.IsCancellationRequested)
            {
                r.Outcome = InstallOutcome.Cancelled;
                r.Message = "Vom Benutzer abgebrochen (vor Beginn dieses Treibers).";
                continue;
            }
            double Frac(double inner) => (i + inner) / job.Tasks.Count;
            progress?.Report(new(task.TaskId, "start", $"{task.DeviceName}: {task.Title}", Frac(0)));
            log.Info(LogCategory.Installation, $"Installation gestartet: {task.DeviceName} – {task.Title} {task.Version} ({task.Source})", task.DeviceInstanceId);

            try
            {
                if (task.Source == DriverSourceKind.WindowsUpdate)
                {
                    progress?.Report(new(task.TaskId, "install", "Lade und installiere über Windows Update …", Frac(0.3)));
                    var wu = await WindowsUpdateInstaller.InstallAsync(task.UpdateId!, CancellationToken.None).ConfigureAwait(false);
                    r.Outcome = wu.Outcome; r.RebootRequired = wu.RebootRequired; r.ExitCode = wu.HResult; r.Message = wu.Message;
                }
                else
                {
                    if (task.InfPath is null || !File.Exists(task.InfPath))
                        throw new InvalidOperationException("Treiberpaket nicht gefunden.");
                    progress?.Report(new(task.TaskId, "verify", "Prüfe Signatur und Paketintegrität …", Frac(0.1)));
                    var sig = SignatureVerifier.VerifyDriverPackage(task.InfPath, os);
                    log.Write(sig.Valid ? LogLevel.Info : LogLevel.Error, LogCategory.Signature, $"{Path.GetFileName(task.InfPath)}: {sig.Message}", sig.Signer, sig.ErrorCode);
                    if (!sig.Valid)
                    {
                        r.Outcome = InstallOutcome.Failed; r.Message = "Abgelehnt: " + sig.Message; r.ExitCode = sig.ErrorCode;
                    }
                    else
                    {
                        if (task.BackupCurrentDriver && task.OldInf is { } oldInf && oldInf.StartsWith("oem", StringComparison.OrdinalIgnoreCase) && job.BackupFolder is not null)
                        {
                            progress?.Report(new(task.TaskId, "backup", $"Sichere aktuellen Treiber {oldInf} …", Frac(0.25)));
                            var dest = Path.Combine(job.BackupFolder, $"{DateTime.Now:yyyyMMdd_HHmmss}_{Sanitize(task.DeviceName)}_{Path.GetFileNameWithoutExtension(oldInf)}");
                            var (bok, bmsg) = await PnpUtil.ExportDriverAsync(oldInf, dest, CancellationToken.None).ConfigureAwait(false);
                            log.Write(bok ? LogLevel.Info : LogLevel.Warning, LogCategory.Backup, bmsg);
                            if (bok) r.BackupPath = dest;
                        }
                        progress?.Report(new(task.TaskId, "install", "Installiere Treiber (pnputil) …", Frac(0.5)));
                        var p = await PnpUtil.AddAndInstallAsync(task.InfPath, CancellationToken.None).ConfigureAwait(false);
                        r.Outcome = p.Outcome; r.RebootRequired = p.RebootRequired; r.ExitCode = p.ExitCode; r.Message = p.Message; r.PublishedInf = p.PublishedName;
                        log.Write(p.Outcome is InstallOutcome.Failed ? LogLevel.Error : LogLevel.Info, LogCategory.Installation, p.Message, p.RawOutput.Trim(), p.ExitCode);
                    }
                }

                // Kontrolle: Gerät neu einlesen
                progress?.Report(new(task.TaskId, "check", "Prüfe Ergebnis …", Frac(0.9)));
                var after = enumerator.Find(task.DeviceInstanceId);
                r.NewVersionAfterInstall = after?.Driver?.Version;
                if (r.Outcome == InstallOutcome.NotApplicable && after?.Driver?.Version is { } nv && nv == task.Version)
                {
                    r.Outcome = InstallOutcome.Success;
                    r.Message = "Treiber ist installiert.";
                }
                if (r.Outcome == InstallOutcome.Success && after?.ProblemCode == Core.Hardware.DeviceProblemCodes.NeedRestart)
                {
                    r.Outcome = InstallOutcome.SuccessRebootRequired; r.RebootRequired = true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                r.Outcome = InstallOutcome.Failed;
                r.Message = ex.Message;
                log.Error(LogCategory.Installation, $"Installation fehlgeschlagen: {task.DeviceName}", ex.ToString());
            }

            if (r.RebootRequired) log.Warn(LogCategory.Reboot, $"Neustart erforderlich nach Installation von {task.Title}. Es wird kein automatischer Neustart durchgeführt.");
            progress?.Report(new(task.TaskId, "done", r.Message ?? r.Outcome.ToString(), Frac(1)));
            history?.Append(new DriverHistoryEntry
            {
                DeviceName = task.DeviceName,
                DeviceInstanceId = task.DeviceInstanceId,
                HardwareId = task.MatchedId,
                OldVersion = task.OldVersion,
                OldDate = task.OldDate,
                OldInf = task.OldInf,
                NewVersion = r.NewVersionAfterInstall ?? task.Version,
                NewDate = task.Date,
                Provider = task.Provider,
                Source = task.Source.ToString(),
                PublishedInf = r.PublishedInf,
                Outcome = r.Outcome,
                ErrorCode = r.Outcome == InstallOutcome.Failed ? r.ExitCode : null,
                ErrorMessage = r.Outcome == InstallOutcome.Failed ? r.Message : null,
                RebootRequired = r.RebootRequired,
                BackupPath = r.BackupPath,
            });
        }
        return result;
    }

    private static string Sanitize(string s)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(s.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        return clean.Length > 40 ? clean[..40] : clean;
    }
}
