using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DriverSuite.Core.Logging;
using DriverSuite.Core.WindowsUpdates;
using DriverSuite.Windows.Sources;

namespace DriverSuite.Windows.Software;

public sealed record WuInstallItem(string UpdateId, string Title, bool Success, bool RebootRequired, string Message);

public sealed class WuInstallSummary
{
    public List<WuInstallItem> Items { get; } = [];
    public int Installed => Items.Count(i => i.Success);
    public bool AnyRebootRequired => Items.Any(i => i.RebootRequired);
}

/// <summary>
/// Verwaltung von Windows- und Software-Updates über die Windows Update Agent API (WUA, COM).
/// Verwendet die vom System konfigurierte Updatequelle (Windows Update bzw. WSUS laut Unternehmensrichtlinie)
/// und verändert keine Windows-Update-Einstellungen. Funktionsupdates werden nur mit ausdrücklicher Zustimmung
/// installiert; es werden keine Neustarts erzwungen.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsUpdateManager(AppLog log)
{
    /// <summary>Sucht verfügbare Nicht-Treiber-Updates und klassifiziert sie.</summary>
    public Task<IReadOnlyList<WindowsUpdateItem>> SearchAsync(CancellationToken ct)
        => OnStaThread(() => WindowsUpdateClassifier.ClassifyAll(SearchRaw(ct)), ct);

    /// <summary>Lädt und installiert die ausgewählten Updates. Keine erzwungenen Neustarts.</summary>
    public Task<WuInstallSummary> InstallAsync(IReadOnlyList<WindowsUpdateItem> updates, IProgress<string>? progress, CancellationToken ct)
        => OnStaThread(() => Install(updates, progress, ct), ct);

    private IReadOnlyList<WuRawUpdate> SearchRaw(CancellationToken ct)
    {
        var list = new List<WuRawUpdate>();
        dynamic session = WindowsUpdateDriverSource.CreateSession();
        dynamic searcher = session.CreateUpdateSearcher();
        searcher.Online = true;
        dynamic result;
        try { result = searcher.Search("IsInstalled=0 and IsHidden=0 and Type='Software'"); }
        catch (COMException ex) { throw new InvalidOperationException(WindowsUpdateDriverSource.DescribeWuError(ex.HResult), ex); }

        int count = result.Updates.Count;
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            dynamic u = result.Updates.Item(i);
            var cats = new List<string>();
            try { for (int c = 0; c < u.Categories.Count; c++) cats.Add((string)u.Categories.Item(c).Name); } catch { }
            var kbs = new List<string>();
            try { for (int k = 0; k < u.KBArticleIDs.Count; k++) kbs.Add("KB" + (string)u.KBArticleIDs.Item(k)); } catch { }

            list.Add(new WuRawUpdate
            {
                UpdateId = u.Identity.UpdateID,
                Title = (string)(u.Title ?? ""),
                Categories = cats,
                KbArticleIds = kbs,
                IsMandatory = TryBool(() => (bool)u.IsMandatory),
                BrowseOnly = TryBool(() => (bool)u.BrowseOnly),
                MaxDownloadBytes = TryLong(() => (long)u.MaxDownloadSize),
                MsrcSeverityRank = SeverityRank(TryStr(() => (string)u.MsrcSeverity)),
                RebootRequired = TryBool(() => (int)u.InstallationBehavior.RebootBehavior != 0), // 0 = kein Neustart nötig
            });
        }
        return list;
    }

    private WuInstallSummary Install(IReadOnlyList<WindowsUpdateItem> updates, IProgress<string>? progress, CancellationToken ct)
    {
        var summary = new WuInstallSummary();
        dynamic session = WindowsUpdateDriverSource.CreateSession();
        dynamic searcher = session.CreateUpdateSearcher();

        foreach (var item in updates)
        {
            ct.ThrowIfCancellationRequested();
            if (item.RequiresConsent) { summary.Items.Add(new(item.UpdateId, item.Title, false, false, "Funktionsupdate übersprungen – benötigt ausdrückliche Zustimmung.")); continue; }
            progress?.Report($"Suche {item.Title} …");
            dynamic found = searcher.Search($"UpdateID='{item.UpdateId}'");
            if (found.Updates.Count == 0) { summary.Items.Add(new(item.UpdateId, item.Title, false, false, "Wird nicht mehr angeboten.")); continue; }
            dynamic update = found.Updates.Item(0);

            if (!(bool)update.EulaAccepted) { summary.Items.Add(new(item.UpdateId, item.Title, false, false, "Erfordert Zustimmung zu Lizenzbedingungen – bitte über Windows-Einstellungen installieren.")); continue; }
            if ((bool)update.InstallationBehavior.CanRequestUserInput) { summary.Items.Add(new(item.UpdateId, item.Title, false, false, "Benötigt Benutzereingaben – nicht unbeaufsichtigt installierbar.")); continue; }

            dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!;
            coll.Add(update);
            progress?.Report($"Lädt {item.Title} …");
            dynamic downloader = session.CreateUpdateDownloader();
            downloader.Updates = coll;
            dynamic dl = downloader.Download();
            if ((int)dl.ResultCode is not (2 or 3)) { summary.Items.Add(new(item.UpdateId, item.Title, false, false, "Download fehlgeschlagen.")); continue; }

            ct.ThrowIfCancellationRequested();
            progress?.Report($"Installiert {item.Title} …");
            dynamic installer = session.CreateUpdateInstaller();
            installer.Updates = coll;
            installer.AllowSourcePrompts = false;
            dynamic res = installer.Install();
            int code = res.ResultCode;
            bool reboot = (bool)res.RebootRequired;
            bool ok = code is 2 or 3;
            log.Write(ok ? LogLevel.Info : LogLevel.Warning, LogCategory.Installation, $"Windows-Update {item.Title}: Code {code}");
            summary.Items.Add(new(item.UpdateId, item.Title, ok, reboot, ok ? (reboot ? "Installiert – Neustart erforderlich." : "Installiert.") : "Installation fehlgeschlagen."));
        }
        return summary;
    }

    private static Task<T> OnStaThread<T>(Func<T> work, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { try { tcs.TrySetResult(work()); } catch (Exception ex) { tcs.TrySetException(ex); } })
        { IsBackground = true, Name = "WUA" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ct.Register(() => tcs.TrySetCanceled(ct));
        return tcs.Task;
    }

    private static int SeverityRank(string? s) => (s ?? "").ToLowerInvariant() switch
    {
        "critical" => 4, "important" => 3, "moderate" => 2, "low" => 1, _ => 0,
    };

    private static bool TryBool(Func<bool> f) { try { return f(); } catch { return false; } }
    private static long TryLong(Func<long> f) { try { return f(); } catch { return 0; } }
    private static string? TryStr(Func<string> f) { try { return f(); } catch { return null; } }
}
