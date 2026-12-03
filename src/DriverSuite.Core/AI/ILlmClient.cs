namespace DriverSuite.Core.AI;

/// <summary>
/// Minimaler lokaler Textgenerator (z. B. Ollama). Rein beschreibend – trifft keine
/// Entscheidungen und löst keine Aktionen aus.
/// </summary>
public interface ILlmClient
{
    /// <summary>Ist der lokale Endpunkt erreichbar? Muss schnell und ohne Ausnahme zurückkehren.</summary>
    Task<bool> IsAvailableAsync(CancellationToken ct);

    /// <summary>Erzeugt Text aus einer System- und einer Benutzeranweisung.</summary>
    Task<LlmGenerateResult> GenerateAsync(string systemPrompt, string userPrompt, CancellationToken ct);
}
