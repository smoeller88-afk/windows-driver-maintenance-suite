using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DriverSuite.Core.History;
using DriverSuite.Windows.Sources;

namespace DriverSuite.Windows.Drivers;

/// <summary>Lädt und installiert ein einzelnes Treiberupdate über die Windows Update Agent API. Kein automatischer Neustart.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsUpdateInstaller
{
    public sealed record WuInstallResult(InstallOutcome Outcome, bool RebootRequired, int? HResult, string Message);

    public static Task<WuInstallResult> InstallAsync(string updateId, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<WuInstallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            try { tcs.TrySetResult(Install(updateId, ct)); }
            catch (COMException ex) { tcs.TrySetResult(new(InstallOutcome.Failed, false, ex.HResult, WindowsUpdateDriverSource.DescribeWuError(ex.HResult))); }
            catch (Exception ex) { tcs.TrySetResult(new(InstallOutcome.Failed, false, ex.HResult, ex.Message)); }
        }) { IsBackground = true, Name = "WUA-Installation" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    private static WuInstallResult Install(string updateId, CancellationToken ct)
    {
        if (!Guid.TryParse(updateId, out _)) return new(InstallOutcome.Failed, false, null, "Ungültige Update-ID.");
        dynamic session = WindowsUpdateDriverSource.CreateSession();
        dynamic searcher = session.CreateUpdateSearcher();
        dynamic found = searcher.Search($"UpdateID='{updateId}'");
        if (found.Updates.Count == 0) return new(InstallOutcome.NotApplicable, false, null, "Das Update wird von Windows Update nicht mehr angeboten.");
        dynamic update = found.Updates.Item(0);
        if (!(bool)update.EulaAccepted)
            return new(InstallOutcome.Skipped, false, null, "Dieses Update erfordert die Zustimmung zu Lizenzbedingungen. Bitte über die Windows-Einstellungen installieren.");
        if ((bool)update.InstallationBehavior.CanRequestUserInput)
            return new(InstallOutcome.Skipped, false, null, "Dieses Update benötigt Benutzereingaben und wird nicht unbeaufsichtigt installiert.");

        ct.ThrowIfCancellationRequested();
        dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!;
        coll.Add(update);
        dynamic downloader = session.CreateUpdateDownloader();
        downloader.Updates = coll;
        dynamic dl = downloader.Download();
        int dlCode = dl.ResultCode;
        if (dlCode is not (2 or 3)) return new(InstallOutcome.Failed, false, (int)dl.HResult, $"Download über Windows Update fehlgeschlagen ({ResultText(dlCode)}).");

        ct.ThrowIfCancellationRequested();
        dynamic installer = session.CreateUpdateInstaller();
        installer.Updates = coll;
        installer.AllowSourcePrompts = false;
        dynamic res = installer.Install();
        int code = res.ResultCode;
        bool reboot = res.RebootRequired;
        int hr = res.GetUpdateResult(0).HResult;
        return code switch
        {
            2 => new(reboot ? InstallOutcome.SuccessRebootRequired : InstallOutcome.Success, reboot, hr, reboot ? "Installiert. Neustart erforderlich." : "Installiert."),
            3 => new(InstallOutcome.SuccessRebootRequired, reboot, hr, "Mit Warnungen installiert."),
            5 => new(InstallOutcome.Cancelled, false, hr, "Installation abgebrochen."),
            _ => new(InstallOutcome.Failed, false, hr, $"Installation fehlgeschlagen ({ResultText(code)}, {WindowsUpdateDriverSource.DescribeWuError(hr)})"),
        };
    }

    private static string ResultText(int c) => c switch
    {
        0 => "nicht gestartet", 1 => "läuft", 2 => "erfolgreich", 3 => "erfolgreich mit Fehlern", 4 => "fehlgeschlagen", 5 => "abgebrochen", _ => c.ToString(),
    };
}
