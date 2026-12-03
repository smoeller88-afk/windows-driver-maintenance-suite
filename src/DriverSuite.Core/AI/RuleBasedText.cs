using DriverSuite.Core.Analysis;
using DriverSuite.Core.Health;

namespace DriverSuite.Core.AI;

/// <summary>
/// Die bestehenden, festen Erklärtexte. Dienen als Fallback, wenn das lokale KI-Modul
/// abgeschaltet oder nicht erreichbar ist – und sind damit immer verfügbar.
/// </summary>
public static class RuleBasedText
{
    public static string ForFinding(HealthFinding f)
    {
        var text = f.Description;
        if (f.Suggestions.Count > 0)
            text += "\n\nEmpfohlene Schritte:\n" + string.Join("\n", f.Suggestions.Select(s => "• " + s));
        return text;
    }

    public static string ForDevice(DeviceAnalysis a)
    {
        var parts = new List<string> { $"{a.Device.DisplayName}: {DriverAnalyzer.StatusDisplayName(a.Status)}." };
        if (a.Recommended is { } r)
            parts.Add($"Empfohlen aus offizieller Quelle: {r.Title} {r.Version} ({r.SourceName}).");
        parts.AddRange(a.Notes);
        if (!string.IsNullOrWhiteSpace(a.AutoInstallBlockedReason))
            parts.Add(a.AutoInstallBlockedReason!);
        return string.Join(" ", parts);
    }
}
