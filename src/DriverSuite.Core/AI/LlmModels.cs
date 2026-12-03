namespace DriverSuite.Core.AI;

/// <summary>Konfiguration des optionalen lokalen KI-Moduls (Ollama).</summary>
public sealed class LlmOptions
{
    /// <summary>KI-Erklärungen aktiviert (Standard: aus – ausdrückliche Zustimmung).</summary>
    public bool Enabled { get; init; }

    /// <summary>Lokaler Ollama-Endpunkt. Standard: http://localhost:11434.</summary>
    public string Endpoint { get; init; } = "http://localhost:11434";

    /// <summary>Modellname (muss in Ollama vorhanden sein, z. B. per "ollama pull").</summary>
    public string Model { get; init; } = "llama3.1";

    /// <summary>Zeitlimit je Anfrage in Sekunden.</summary>
    public int TimeoutSeconds { get; init; } = 30;

    /// <summary>
    /// Erlaubt ausdrücklich einen Nicht-Loopback-Endpunkt. Standard: false, damit keine Daten den
    /// Rechner verlassen (nur localhost/127.0.0.1/::1).
    /// </summary>
    public bool AllowNonLocalEndpoint { get; init; }
}

/// <summary>Verfügbarkeit des lokalen KI-Moduls.</summary>
public enum LlmAvailability
{
    /// <summary>In den Einstellungen abgeschaltet.</summary>
    Disabled,
    /// <summary>Lokal erreichbar.</summary>
    Available,
    /// <summary>Aktiviert, aber nicht erreichbar/installiert.</summary>
    Unavailable,
}

/// <summary>Woher ein Erklärungstext stammt.</summary>
public enum AdviceSource
{
    /// <summary>Fester, regelbasierter Text (immer verfügbar).</summary>
    RuleBased,
    /// <summary>Vom lokalen KI-Modell formuliert.</summary>
    LocalAi,
}

/// <summary>Eine verständliche Erklärung samt Herkunft.</summary>
public sealed record AdviceResult(string Text, AdviceSource Source)
{
    public bool FromAi => Source == AdviceSource.LocalAi;
}

/// <summary>Ergebnis einer Textgenerierung durch das lokale Modell.</summary>
public sealed record LlmGenerateResult(bool Success, string? Text, string? Error);
