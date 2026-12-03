using System.Net;
using DriverSuite.Core.Net;

namespace DriverSuite.Core.Tests;

public class ConnectivityCheckerTests
{
    /// <summary>Beantwortet Anfragen je nach URL, ohne echtes Netzwerk.</summary>
    private sealed class FakeHandler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request.RequestUri!));
        }
    }

    private static HttpResponseMessage Ok(string body = "") =>
        new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static async Task<(ConnectivityState State, FakeHandler Handler)> RunAsync(Func<Uri, HttpResponseMessage> respond, bool networkUp = true)
    {
        var handler = new FakeHandler(respond);
        using var http = new HttpClient(handler);
        var state = await new ConnectivityChecker(http, () => networkUp).CheckAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        return (state, handler);
    }

    [Fact]
    public void ProbeUsesHttpLikeWindowsNcsi()
    {
        // Unter https liefert www.msftconnecttest.com kein gültiges Zertifikat → Probe muss http sein.
        Assert.Equal(Uri.UriSchemeHttp, ConnectivityChecker.ProbeUrl.Scheme);
        Assert.Equal(Uri.UriSchemeHttps, ConnectivityChecker.FallbackProbeUrl.Scheme);
    }

    [Fact]
    public async Task NcsiAnswerMeansInternet()
    {
        var (state, handler) = await RunAsync(_ => Ok("Microsoft Connect Test"));
        Assert.Equal(ConnectivityState.Internet, state);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TlsFailureOnNcsiFallsBackToHttpsProbe()
    {
        var (state, _) = await RunAsync(u => u == ConnectivityChecker.ProbeUrl
            ? throw new HttpRequestException("Vertrauensstellung für SSL/TLS-Kanal konnte nicht hergestellt werden.")
            : new HttpResponseMessage(HttpStatusCode.Forbidden));
        Assert.Equal(ConnectivityState.Internet, state);
    }

    [Fact]
    public async Task CaptivePortalContentDoesNotCountAsNcsiSuccess()
    {
        var (state, handler) = await RunAsync(u => u == ConnectivityChecker.ProbeUrl
            ? Ok("<html>Bitte im Hotel-WLAN anmelden</html>")
            : throw new HttpRequestException("Zertifikat ungültig"));
        Assert.Equal(ConnectivityState.LocalOnly, state);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task AllProbesFailingMeansLocalOnly()
    {
        var (state, _) = await RunAsync(_ => throw new HttpRequestException("Keine Route"));
        Assert.Equal(ConnectivityState.LocalOnly, state);
    }

    [Fact]
    public async Task NoNetworkInterfaceMeansOfflineWithoutRequests()
    {
        var (state, handler) = await RunAsync(_ => Ok("Microsoft Connect Test"), networkUp: false);
        Assert.Equal(ConnectivityState.Offline, state);
        Assert.Empty(handler.Requests);
    }
}
