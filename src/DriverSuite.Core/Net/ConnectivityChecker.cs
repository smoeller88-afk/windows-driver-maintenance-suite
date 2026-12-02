using System.Net.NetworkInformation;

namespace DriverSuite.Core.Net;

public enum ConnectivityState { Offline, LocalOnly, Internet }

/// <summary>Prüft schnell und ohne Hängen, ob eine Internetverbindung besteht.</summary>
public sealed class ConnectivityChecker(HttpClient http)
{
    /// <summary>Microsofts offizieller Konnektivitätstest (NCSI).</summary>
    public static readonly Uri ProbeUrl = new("https://www.msftconnecttest.com/connecttest.txt");

    public async Task<ConnectivityState> CheckAsync(TimeSpan timeout, CancellationToken ct)
    {
        bool anyUp;
        try
        {
            anyUp = NetworkInterface.GetIsNetworkAvailable() && NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel));
        }
        catch (NetworkInformationException) { anyUp = true; }
        if (!anyUp) return ConnectivityState.Offline;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var resp = await http.GetAsync(ProbeUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode ? ConnectivityState.Internet : ConnectivityState.LocalOnly;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return ConnectivityState.LocalOnly;
        }
    }
}
