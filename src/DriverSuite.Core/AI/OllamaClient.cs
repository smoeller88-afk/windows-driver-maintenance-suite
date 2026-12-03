using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriverSuite.Core.AI;

/// <summary>
/// Spricht die lokale Ollama-HTTP-API an (/api/tags zum Prüfen, /api/generate zum Erzeugen).
/// Standardmäßig ausschließlich Loopback-Endpunkte, damit keine Daten den Rechner verlassen.
/// Rein beschreibend – trifft keine Entscheidungen.
/// </summary>
public sealed class OllamaClient : ILlmClient
{
    private readonly HttpClient _http;
    private readonly LlmOptions _options;
    private readonly Uri _baseUri;

    public OllamaClient(HttpClient http, LlmOptions options)
    {
        _http = http;
        _options = options;
        if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException($"Ungültiger KI-Endpunkt: {options.Endpoint}");
        if (!options.AllowNonLocalEndpoint && !uri.IsLoopback)
            throw new InvalidOperationException(
                $"KI-Endpunkt {uri.Host} ist nicht lokal. Aus Datenschutzgründen abgelehnt – es sind nur localhost/127.0.0.1/::1 erlaubt.");
        _baseUri = uri;
    }

    public async Task<bool> IsAvailableAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.TimeoutSeconds, 2, 10)));
            using var resp = await _http.GetAsync(new Uri(_baseUri, "api/tags"), cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return false; }
    }

    public async Task<LlmGenerateResult> GenerateAsync(string systemPrompt, string userPrompt, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(_options.TimeoutSeconds, 5)));
            var payload = new OllamaGenerateRequest
            {
                Model = _options.Model,
                System = systemPrompt,
                Prompt = userPrompt,
                Stream = false,
            };
            using var resp = await _http.PostAsJsonAsync(new Uri(_baseUri, "api/generate"), payload, OllamaJson.Options, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new(false, null, $"Ollama antwortete mit HTTP {(int)resp.StatusCode}.");
            var result = await resp.Content.ReadFromJsonAsync<OllamaGenerateResponse>(OllamaJson.Options, cts.Token).ConfigureAwait(false);
            var text = result?.Response?.Trim();
            return string.IsNullOrWhiteSpace(text)
                ? new(false, null, "Leere Antwort vom lokalen Modell.")
                : new(true, text, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new(false, null, "Zeitüberschreitung bei der KI-Anfrage."); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
        {
            return new(false, null, ex.Message);
        }
    }

    private sealed class OllamaGenerateRequest
    {
        [JsonPropertyName("model")] public string Model { get; set; } = "";
        [JsonPropertyName("system")] public string System { get; set; } = "";
        [JsonPropertyName("prompt")] public string Prompt { get; set; } = "";
        [JsonPropertyName("stream")] public bool Stream { get; set; }
    }

    private sealed class OllamaGenerateResponse
    {
        [JsonPropertyName("response")] public string? Response { get; set; }
        [JsonPropertyName("done")] public bool Done { get; set; }
    }

    private static class OllamaJson
    {
        public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    }
}
