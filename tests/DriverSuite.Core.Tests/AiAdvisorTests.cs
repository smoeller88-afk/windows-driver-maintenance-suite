using System.Net;
using System.Text;
using DriverSuite.Core.AI;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Health;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

public class AiAdvisorTests
{
    private static HealthFinding SampleFinding() => new()
    {
        Category = HealthCategory.MissingDriver,
        Severity = ProblemSeverity.Error,
        Title = "Treiber fehlt: Netzwerkadapter",
        Description = "Für den Netzwerkadapter ist kein Treiber installiert.",
        Subject = "Intel I225-V",
        Suggestions = { "Netzwerk-Notfallpaket einspielen", "Treiber aus offizieller Quelle installieren" },
    };

    // ---------- Fallback-Verhalten (Kernanforderung) ----------

    [Fact]
    public async Task NullClientAlwaysUsesRuleBasedFallback()
    {
        var advisor = new LlmAdvisor(null);
        Assert.False(advisor.Enabled);
        var r = await advisor.ExplainFindingAsync(SampleFinding());
        Assert.Equal(AdviceSource.RuleBased, r.Source);
        Assert.Contains("kein Treiber installiert", r.Text);
        Assert.Contains("Netzwerk-Notfallpaket", r.Text); // Vorschläge enthalten
    }

    [Fact]
    public async Task UnavailableClientFallsBackSeamlessly()
    {
        var advisor = new LlmAdvisor(new FakeClient { Available = false, Result = new(false, null, "nicht erreichbar") });
        var r = await advisor.ExplainFindingAsync(SampleFinding());
        Assert.Equal(AdviceSource.RuleBased, r.Source);
        Assert.Contains("kein Treiber installiert", r.Text);
    }

    [Fact]
    public async Task ThrowingClientFallsBackWithoutError()
    {
        var advisor = new LlmAdvisor(new FakeClient { Throw = true });
        var r = await advisor.ExplainFindingAsync(SampleFinding());
        Assert.Equal(AdviceSource.RuleBased, r.Source);
    }

    [Fact]
    public async Task SuccessfulClientProducesAiAdvice()
    {
        var advisor = new LlmAdvisor(new FakeClient { Result = new(true, "Dein Netzwerkadapter hat keinen Treiber – das erklärt die fehlende Internetverbindung.", null) });
        var r = await advisor.ExplainFindingAsync(SampleFinding());
        Assert.Equal(AdviceSource.LocalAi, r.Source);
        Assert.True(r.FromAi);
        Assert.StartsWith("Dein Netzwerkadapter", r.Text);
    }

    [Fact]
    public async Task EmptyAiResponseFallsBack()
    {
        var advisor = new LlmAdvisor(new FakeClient { Result = new(true, "   ", null) });
        var r = await advisor.ExplainDeviceAsync(SampleAnalysis());
        Assert.Equal(AdviceSource.RuleBased, r.Source);
    }

    [Fact]
    public async Task DeviceExplanationFallbackMentionsStatus()
    {
        var r = await new LlmAdvisor(null).ExplainDeviceAsync(SampleAnalysis());
        Assert.Equal(AdviceSource.RuleBased, r.Source);
        Assert.Contains("Treiber fehlt", r.Text);
    }

    // ---------- Endpunkt-Schutz (nur lokal) ----------

    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("http://127.0.0.1:11434")]
    [InlineData("http://[::1]:11434")]
    public void LoopbackEndpointsAreAccepted(string endpoint)
    {
        using var http = new HttpClient(new StubHandler("{}"));
        var client = new OllamaClient(http, new LlmOptions { Endpoint = endpoint });
        Assert.NotNull(client);
    }

    [Fact]
    public void NonLocalEndpointIsRejectedByDefault()
    {
        using var http = new HttpClient(new StubHandler("{}"));
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new OllamaClient(http, new LlmOptions { Endpoint = "http://192.168.1.50:11434" }));
        Assert.Contains("nicht lokal", ex.Message);
    }

    [Fact]
    public void NonLocalEndpointAllowedWhenExplicitlyOptedIn()
    {
        using var http = new HttpClient(new StubHandler("{}"));
        var client = new OllamaClient(http, new LlmOptions { Endpoint = "http://192.168.1.50:11434", AllowNonLocalEndpoint = true });
        Assert.NotNull(client);
    }

    [Fact]
    public void InvalidEndpointThrows()
    {
        using var http = new HttpClient(new StubHandler("{}"));
        Assert.Throws<ArgumentException>(() => new OllamaClient(http, new LlmOptions { Endpoint = "not-a-url" }));
    }

    // ---------- HTTP-Schicht (ohne echten Server) ----------

    [Fact]
    public async Task OllamaClientParsesGenerateResponse()
    {
        var handler = new StubHandler("{\"response\":\"Hallo Welt\",\"done\":true}");
        using var http = new HttpClient(handler);
        var client = new OllamaClient(http, new LlmOptions { Endpoint = "http://localhost:11434", Model = "qwen2.5-coder" });
        var r = await client.GenerateAsync("sys", "frage", CancellationToken.None);
        Assert.True(r.Success);
        Assert.Equal("Hallo Welt", r.Text);
        Assert.Equal("/api/generate", handler.LastPath);
    }

    [Fact]
    public async Task OllamaClientReportsHttpError()
    {
        using var http = new HttpClient(new StubHandler("", HttpStatusCode.ServiceUnavailable));
        var client = new OllamaClient(http, new LlmOptions { Endpoint = "http://localhost:11434" });
        var r = await client.GenerateAsync("sys", "frage", CancellationToken.None);
        Assert.False(r.Success);
        Assert.Contains("503", r.Text ?? r.Error);
    }

    [Fact]
    public async Task OllamaClientAvailabilityReflectsServer()
    {
        using var ok = new HttpClient(new StubHandler("{}"));
        Assert.True(await new OllamaClient(ok, new LlmOptions { Endpoint = "http://localhost:11434" }).IsAvailableAsync(CancellationToken.None));

        using var down = new HttpClient(new StubHandler("", HttpStatusCode.InternalServerError));
        Assert.False(await new OllamaClient(down, new LlmOptions { Endpoint = "http://localhost:11434" }).IsAvailableAsync(CancellationToken.None));
    }

    // ---------- Prompt enthält nur gegebene Fakten ----------

    [Fact]
    public void PromptContainsFactsAndGuardrails()
    {
        Assert.Contains("KEINE", AdvicePrompt.System); // keine Entscheidungen/Aktionen
        var p = AdvicePrompt.ForFinding(SampleFinding());
        Assert.Contains("Treiber fehlt: Netzwerkadapter", p);
        Assert.Contains("Intel I225-V", p);
    }

    private static DeviceAnalysis SampleAnalysis()
    {
        var device = IntelI225(problem: 28); // kein Treiber installiert
        return DriverAnalyzer.AnalyzeDevice(device, []);
    }

    private sealed class FakeClient : ILlmClient
    {
        public bool Available { get; init; } = true;
        public bool Throw { get; init; }
        public LlmGenerateResult Result { get; init; } = new(true, "ok", null);
        public Task<bool> IsAvailableAsync(CancellationToken ct) => Task.FromResult(Available);
        public Task<LlmGenerateResult> GenerateAsync(string systemPrompt, string userPrompt, CancellationToken ct)
        {
            if (Throw) throw new InvalidOperationException("Modellfehler");
            return Task.FromResult(Result);
        }
    }

    private sealed class StubHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string? LastPath { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastPath = request.RequestUri?.AbsolutePath;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}
