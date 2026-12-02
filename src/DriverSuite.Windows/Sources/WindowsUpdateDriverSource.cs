using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Sources;
using DriverSuite.Core.Versioning;

namespace DriverSuite.Windows.Sources;

/// <summary>
/// Offizielle Quelle: Windows Update über die Windows Update Agent API (COM "Microsoft.Update.Session").
/// Verwendet die vom System konfigurierte Updatequelle (Windows Update oder WSUS laut Unternehmensrichtlinie)
/// und verändert keine Windows-Update-Einstellungen.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsUpdateDriverSource : IDriverSource
{
    public const string ClientId = "DriverSuite";
    public string Name => "Windows Update";
    public DriverSourceKind Kind => DriverSourceKind.WindowsUpdate;
    public bool RequiresInternet => true;

    public Task<IReadOnlyList<DriverCandidate>> FindAsync(DriverSearchContext context, CancellationToken ct)
    {
        // WUA-COM-Objekte benötigen einen STA-Thread; die Suche kann einige Minuten dauern.
        var tcs = new TaskCompletionSource<IReadOnlyList<DriverCandidate>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { tcs.TrySetResult(Search(context)); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        }) { IsBackground = true, Name = "WUA-Suche" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ct.Register(() => tcs.TrySetCanceled(ct));
        return tcs.Task;
    }

    private IReadOnlyList<DriverCandidate> Search(DriverSearchContext context)
    {
        var results = new List<DriverCandidate>();
        dynamic session = CreateSession();
        dynamic searcher = session.CreateUpdateSearcher();
        searcher.Online = true;
        context.Status?.Report("Windows Update: Suche nach Treiberupdates …");
        dynamic searchResult;
        try
        {
            searchResult = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException(DescribeWuError(ex.HResult), ex);
        }
        int count = searchResult.Updates.Count;
        for (var i = 0; i < count; i++)
        {
            dynamic u = searchResult.Updates.Item(i);
            string hwid = u.DriverHardwareID ?? "";
            string title = u.Title ?? "";
            DateTime? date = null;
            try { date = ((DateTime)u.DriverVerDate).Date; } catch (Exception) { /* Eigenschaft fehlt bei manchen Updates */ }
            bool browseOnly = false;
            try { browseOnly = (bool)u.BrowseOnly; } catch (Exception) { }
            string updateId = u.Identity.UpdateID;
            string? provider = TryGet(() => (string)u.DriverProvider);
            string? driverClass = TryGet(() => (string)u.DriverClass);
            var version = ParseVersionFromTitle(title);
            var isFirmware = string.Equals(driverClass, "Firmware", StringComparison.OrdinalIgnoreCase) || title.Contains("Firmware", StringComparison.OrdinalIgnoreCase);

            foreach (var d in context.Devices)
            {
                var rank = DriverMatcher.RankOf(d, hwid);
                if (rank is null) continue;
                results.Add(new DriverCandidate
                {
                    DeviceInstanceId = d.InstanceId,
                    Source = DriverSourceKind.WindowsUpdate,
                    SourceName = Name,
                    Title = title,
                    Provider = provider,
                    Version = version,
                    Date = date,
                    DriverClass = driverClass,
                    MatchedId = hwid,
                    MatchRank = rank.Value,
                    MatchKind = DriverMatcher.KindOf(d, hwid, rank.Value),
                    OsApplicable = true,
                    Signature = SignatureState.WindowsUpdateTrusted,
                    IsFirmware = isFirmware,
                    MarkedOptional = browseOnly,
                    UpdateId = updateId,
                });
            }
        }
        return results;
    }

    internal static dynamic CreateSession()
    {
        var type = Type.GetTypeFromProgID("Microsoft.Update.Session")
                   ?? throw new InvalidOperationException("Windows Update Agent ist nicht verfügbar.");
        dynamic session = Activator.CreateInstance(type)!;
        session.ClientApplicationID = ClientId;
        return session;
    }

    /// <summary>Treibertitel bei Windows Update: "Hersteller - Klasse - 1.2.3.4" oder "... (1.2.3.4)".</summary>
    public static DriverVersion? ParseVersionFromTitle(string title)
    {
        var m = VersionRegex().Match(title);
        return m.Success ? DriverVersion.ParseOrNull(m.Value) : null;
    }

    public static string DescribeWuError(int hr) => unchecked((uint)hr) switch
    {
        0x8024402C or 0x80072EE7 or 0x80072EFD or 0x80072EFE => "Windows Update ist nicht erreichbar (keine Internetverbindung oder Proxy-Problem).",
        0x8024002E => "Der Zugriff auf Windows Update ist durch eine Richtlinie deaktiviert.",
        0x80240438 or 0x8024500C => "Der Zugriff auf Windows Update wird durch eine Richtlinie oder den Dienst blockiert.",
        0x80070422 => "Der Windows Update-Dienst ist deaktiviert.",
        0x8024001E => "Der Vorgang wurde abgebrochen.",
        var u => $"Windows Update meldet Fehler 0x{u:X8}.",
    };

    private static T? TryGet<T>(Func<T> f) where T : class { try { return f(); } catch (Exception) { return null; } }

    [GeneratedRegex(@"\d+\.\d+\.\d+\.\d+(?!.*\d+\.\d+\.\d+\.\d+)")]
    private static partial Regex VersionRegex();
}
