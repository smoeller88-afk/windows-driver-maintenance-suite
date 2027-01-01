using System.Net.NetworkInformation;

namespace DriverSuite.Core.Net;

public enum ConnectivityState { Offline, LocalOnly, Internet }

/// <summary>Prüft schnell und ohne Hängen, ob eine Internetverbindung besteht.</summary>
public sealed class ConnectivityChecker
{
    /// <summary>
    /// Microsofts offizieller Konnektivitätstest (NCSI). Windows selbst ruft ihn per <b>http</b> auf:
    /// Unter https liefert der Host kein passendes Zertifikat, die TLS-Prüfung schlägt dort immer fehl.
    /// </summary>
    public static readonly Uri ProbeUrl = new("http://www.msftconnecttest.com/connecttest.txt");

    /// <summary>Erwarteter Inhalt der NCSI-Antwort. Weicht er ab, hängt z. B. ein Captive Portal davor.</summary>
    public const string ProbeContent = "Microsoft Connect Test";

    /// <summary>
    /// Zweite Probe über https zu einer Quelle, die die Suite ohnehin nutzt. Hilft, wenn http
    /// (Port 80) gesperrt ist, https aber funktioniert.
    /// </summary>
    public static readonly Uri FallbackProbeUrl = new("https://www.catalog.update.microsoft.com/");

    private readonly HttpClient _http;
    private readonly Func<bool> _networkAvailable;

    public ConnectivityChecker(HttpClient http) : this(http, IsAnyNetworkUp) { }

    /// <summary>Für Tests: Netzwerkschnittstellen-Prüfung austauschbar.</summary>
    public ConnectivityChecker(HttpClient http, Func<bool> networkAvailable)
    {
        _http = http;
        _networkAvailable = networkAvailable;
    }

    public async Task<ConnectivityState> CheckAsync(TimeSpan timeout, CancellationToken ct)
    {
        if (!_networkAvailable()) return ConnectivityState.Offline;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        if (await ProbeNcsiAsync(cts.Token).ConfigureAwait(false)) return ConnectivityState.Internet;
        ct.ThrowIfCancellationRequested();
        if (await ProbeFallbackAsync(cts.Token).ConfigureAwait(false)) return ConnectivityState.Internet;
        ct.ThrowIfCancellationRequested();
        return ConnectivityState.LocalOnly;
    }

    private async Task<bool> ProbeNcsiAsync(CancellationToken token)
    {
        try
        {
            using var resp = await _http.GetAsync(ProbeUrl, HttpCompletionOption.ResponseContentRead, token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return false;
            var body = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            return body.Trim().StartsWith(ProbeContent, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return false; }
    }

    private async Task<bool> ProbeFallbackAsync(CancellationToken token)
    {
        try
        {
            // Jede Antwort über eine gültige TLS-Verbindung beweist, dass das Internet erreichbar ist.
            using var resp = await _http.GetAsync(FallbackProbeUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return false; }
    }

    private static bool IsAnyNetworkUp()
    {
        try
        {
            return NetworkInterface.GetIsNetworkAvailable() && NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel));
        }
        catch (NetworkInformationException) { return true; }
    }
}
