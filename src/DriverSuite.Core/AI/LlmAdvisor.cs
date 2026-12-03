using DriverSuite.Core.Analysis;
using DriverSuite.Core.Health;

namespace DriverSuite.Core.AI;

/// <summary>
/// Formuliert verständliche Erklärungen. Nutzt – wenn aktiviert und lokal erreichbar – ein lokales
/// Modell über Ollama; andernfalls nahtlos die bestehenden regelbasierten Texte (Fallback).
/// Das Modell ist rein beschreibend und trifft keine Installations- oder Systementscheidungen.
/// </summary>
public sealed class LlmAdvisor
{
    private readonly ILlmClient? _client;

    /// <summary>true, wenn überhaupt ein lokales Modell angebunden ist (sonst immer Fallback).</summary>
    public bool Enabled => _client is not null;

    /// <param name="client">Lokaler Textgenerator oder null – null bedeutet: immer regelbasierter Fallback.</param>
    public LlmAdvisor(ILlmClient? client) => _client = client;

    public Task<AdviceResult> ExplainFindingAsync(HealthFinding finding, CancellationToken ct = default) =>
        TryGenerateAsync(AdvicePrompt.ForFinding(finding), RuleBasedText.ForFinding(finding), ct);

    public Task<AdviceResult> ExplainDeviceAsync(DeviceAnalysis analysis, CancellationToken ct = default) =>
        TryGenerateAsync(AdvicePrompt.ForDevice(analysis), RuleBasedText.ForDevice(analysis), ct);

    private async Task<AdviceResult> TryGenerateAsync(string userPrompt, string fallback, CancellationToken ct)
    {
        if (_client is null) return new(fallback, AdviceSource.RuleBased);
        try
        {
            var r = await _client.GenerateAsync(AdvicePrompt.System, userPrompt, ct).ConfigureAwait(false);
            if (r.Success && !string.IsNullOrWhiteSpace(r.Text))
                return new(r.Text!, AdviceSource.LocalAi);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* jeder Fehler → nahtloser Fallback */ }
        return new(fallback, AdviceSource.RuleBased);
    }
}
