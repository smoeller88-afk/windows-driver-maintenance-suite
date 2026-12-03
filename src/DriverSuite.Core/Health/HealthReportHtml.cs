using System.Net;
using System.Text;
using DriverSuite.Core.Hardware;

namespace DriverSuite.Core.Health;

/// <summary>Eigenständiger, verständlicher HTML-Bericht des PC Health Checks.</summary>
public static class HealthReportHtml
{
    public static string Build(HealthReport r)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        string cls = r.Overall switch { ProblemSeverity.Error => "bad", ProblemSeverity.Warning => "warn", ProblemSeverity.Info => "info", _ => "ok" };

        var sb = new StringBuilder();
        sb.Append($$"""
<!doctype html><html lang="de"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>PC Health Check</title>
<style>
body{font-family:"Segoe UI",system-ui,sans-serif;margin:24px;color:#1b1b1b;background:#fafafa}
h1{font-size:23px;margin:0 0 4px}.meta{color:#555;font-size:13px}
.summary{font-size:16px;font-weight:600;margin:14px 0;padding:10px 14px;border-radius:6px;border:1px solid #e1e1e1;background:#fff}
.ok{color:#0f7b0f}.info{color:#005fb8}.warn{color:#9d5d00}.bad{color:#c42b1c}
.cards{display:flex;flex-wrap:wrap;gap:10px;margin:8px 0}
.card{background:#fff;border:1px solid #e1e1e1;border-radius:6px;padding:10px 14px;min-width:90px;text-align:center}
.card b{display:block;font-size:24px}
.finding{background:#fff;border:1px solid #e1e1e1;border-left-width:5px;border-radius:6px;padding:10px 14px;margin:10px 0}
.finding.bad{border-left-color:#c42b1c}.finding.warn{border-left-color:#9d5d00}.finding.info{border-left-color:#005fb8}
.finding h3{margin:0 0 4px;font-size:15px}.finding p{margin:4px 0}
ul{margin:6px 0 0 18px;padding:0}li{margin:2px 0}
.sev{font-size:12px;text-transform:uppercase;letter-spacing:.5px}
</style></head><body>
<h1>PC Health Check</h1>
<div class="meta">Erstellt am {{r.CreatedAt:dd.MM.yyyy HH:mm}}{{(r.OfflineMode ? " · Offline-Modus" : "")}} · {{r.PresentDeviceCount}} von {{r.DeviceCount}} Geräten angeschlossen</div>
<div class="summary {{cls}}">{{E(r.Headline)}}</div>
<div class="cards">
<div class="card"><b class="bad">{{r.CountOf(ProblemSeverity.Error)}}</b>Probleme</div>
<div class="card"><b class="warn">{{r.CountOf(ProblemSeverity.Warning)}}</b>Hinweise</div>
<div class="card"><b class="info">{{r.CountOf(ProblemSeverity.Info)}}</b>Infos</div>
</div>

""");
        if (r.Findings.Count == 0)
            sb.Append("<p class=\"ok\">Es wurden keine Auffälligkeiten festgestellt.</p>\n");

        foreach (var f in r.Findings)
        {
            string fc = f.Severity switch { ProblemSeverity.Error => "bad", ProblemSeverity.Warning => "warn", _ => "info" };
            string label = f.Severity switch { ProblemSeverity.Error => "Problem", ProblemSeverity.Warning => "Hinweis", _ => "Info" };
            sb.Append($"<div class=\"finding {fc}\"><div class=\"sev {fc}\">{label}</div>");
            sb.Append($"<h3>{E(f.Title)}</h3><p>{E(f.Description)}</p>");
            if (f.Suggestions.Count > 0)
            {
                sb.Append("<p><b>Lösungsvorschläge:</b></p><ul>");
                foreach (var s in f.Suggestions) sb.Append($"<li>{E(s)}</li>");
                sb.Append("</ul>");
            }
            sb.Append("</div>\n");
        }

        sb.Append("</body></html>");
        return sb.ToString();
    }
}
