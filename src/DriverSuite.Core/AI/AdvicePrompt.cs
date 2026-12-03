using System.Text;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Health;
using DriverSuite.Core.Matching;

namespace DriverSuite.Core.AI;

/// <summary>
/// Baut die Anweisungen für das lokale Modell. Rein beschreibend: das Modell erklärt nur,
/// es entscheidet und installiert nichts. Es bekommt ausschließlich die bereits ermittelten Fakten.
/// </summary>
public static class AdvicePrompt
{
    /// <summary>Systemanweisung – legt Rolle und harte Grenzen fest.</summary>
    public const string System =
        "Du bist ein hilfsbereiter Assistent in einer Windows-Treiber- und Wartungssoftware. " +
        "Erkläre dem Benutzer auf Deutsch verständlich, was ein Befund bedeutet und was er konkret tun kann. " +
        "Fasse dich kurz (höchstens vier Sätze) und vermeide Fachjargon. " +
        "Triff KEINE Entscheidungen, führe KEINE Aktionen aus und fordere nicht dazu auf, Sicherheitswarnungen zu umgehen. " +
        "Erfinde keine Geräte, Treiberversionen oder Fakten – verwende ausschließlich die angegebenen Informationen. " +
        "Antworte nur mit der Erklärung, ohne Vor- oder Nachspann.";

    /// <summary>Benutzeranweisung für einen PC-Health-Check-Befund.</summary>
    public static string ForFinding(HealthFinding f)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Befund: {f.Title}");
        sb.AppendLine($"Schweregrad: {f.Severity}");
        if (!string.IsNullOrWhiteSpace(f.Subject)) sb.AppendLine($"Betroffen: {f.Subject}");
        sb.AppendLine($"Beschreibung: {f.Description}");
        if (f.Suggestions.Count > 0)
            sb.AppendLine("Bekannte Lösungsschritte: " + string.Join("; ", f.Suggestions));
        sb.Append("Formuliere daraus eine verständliche Erklärung mit konkreten, sicheren Handlungsempfehlungen.");
        return sb.ToString();
    }

    /// <summary>Benutzeranweisung für eine Geräte-/Treiberanalyse.</summary>
    public static string ForDevice(DeviceAnalysis a)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Gerät: {a.Device.DisplayName}");
        sb.AppendLine($"Status: {DriverAnalyzer.StatusDisplayName(a.Status)}");
        if (a.Device.Driver is { } d)
            sb.AppendLine($"Installierter Treiber: Version {d.Version ?? "unbekannt"}, Datum {(d.Date?.ToString("yyyy-MM-dd") ?? "unbekannt")}, Anbieter {d.Provider ?? "unbekannt"}.");
        else
            sb.AppendLine("Installierter Treiber: keiner.");
        if (a.Recommended is { } r)
            sb.AppendLine($"Gefundener Treiber aus offizieller Quelle: {r.Title}, Version {r.Version?.ToString() ?? "unbekannt"}, Quelle {r.SourceName}" +
                          (r.MatchKind == MatchKind.CompatibleId ? " (passt nur über eine generische ID)." : "."));
        if (a.Notes.Count > 0) sb.AppendLine("Hinweise: " + string.Join(" ", a.Notes));
        if (!string.IsNullOrWhiteSpace(a.AutoInstallBlockedReason))
            sb.AppendLine("Grund gegen automatische Installation: " + a.AutoInstallBlockedReason);
        sb.Append("Erkläre dem Benutzer verständlich, was das für sein Gerät bedeutet und was er tun kann.");
        return sb.ToString();
    }
}
