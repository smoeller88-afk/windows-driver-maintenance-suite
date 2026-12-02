using System.Net;
using System.Text;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Hardware;

namespace DriverSuite.Core.Reports;

/// <summary>Erzeugt einen eigenständigen HTML-Bericht (ohne externe Abhängigkeiten).</summary>
public static class HtmlReport
{
    public static string Build(ScanSnapshot snap, IReadOnlyList<DeviceAnalysis> analyses, string title = "Treiber- und Hardwarebericht")
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sys = snap.System;
        var sb = new StringBuilder();
        sb.Append($$"""
<!doctype html><html lang="de"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>{{E(title)}}</title>
<style>
body{font-family:"Segoe UI",system-ui,sans-serif;margin:24px;color:#1b1b1b;background:#fafafa}
h1{font-size:22px;margin:0 0 4px} h2{font-size:17px;margin-top:28px;border-bottom:1px solid #ddd;padding-bottom:4px}
.meta{color:#555;font-size:13px} table{border-collapse:collapse;width:100%;font-size:13px;background:#fff}
th,td{border:1px solid #e1e1e1;padding:5px 7px;text-align:left;vertical-align:top} th{background:#f0f0f0}
.s-Missing,.s-Faulty{color:#b00020;font-weight:600}.s-Outdated,.s-UpdateRecommended{color:#9a5b00;font-weight:600}
.s-Uncertain{color:#6a1b9a;font-weight:600}.s-UpToDate{color:#1b5e20}
.cards{display:flex;flex-wrap:wrap;gap:10px}.card{background:#fff;border:1px solid #e1e1e1;border-radius:6px;padding:10px 14px;min-width:150px}
.card b{display:block;font-size:22px} code{font-size:12px;word-break:break-all}
</style></head><body>
<h1>{{E(title)}}</h1>
<div class="meta">Erstellt am {{snap.CreatedAt:dd.MM.yyyy HH:mm}} mit {{E(snap.Tool)}} {{E(snap.ToolVersion)}}</div>
<h2>System</h2>
<table>
<tr><th>Computer</th><td>{{E(sys.ComputerName)}}</td><th>Hersteller / Modell</th><td>{{E(sys.Manufacturer)}} {{E(sys.Model)}}</td></tr>
<tr><th>Mainboard</th><td>{{E(sys.BaseBoardManufacturer)}} {{E(sys.BaseBoardProduct)}} {{E(sys.BaseBoardVersion)}}</td><th>BIOS (nur Information)</th><td>{{E(sys.BiosVendor)}} {{E(sys.BiosVersion)}} {{sys.BiosDate:dd.MM.yyyy}}</td></tr>
<tr><th>Betriebssystem</th><td>{{E(sys.Os.ProductName)}} {{E(sys.Os.DisplayVersion)}} – Build {{sys.Os.Build}}.{{sys.Os.Ubr}} ({{E(sys.Os.Architecture)}})</td><th>Prozessor</th><td>{{E(sys.ProcessorName)}}</td></tr>
</table>
""");
        var groups = analyses.GroupBy(a => a.Status).ToDictionary(g => g.Key, g => g.Count());
        sb.Append("<h2>Zusammenfassung</h2><div class=\"cards\">");
        sb.Append($"<div class=\"card\"><b>{analyses.Count}</b>Geräte analysiert</div>");
        foreach (var s in new[] { DriverStatus.Missing, DriverStatus.Faulty, DriverStatus.Outdated, DriverStatus.UpdateRecommended, DriverStatus.UpdateOptional, DriverStatus.Uncertain, DriverStatus.UpToDate })
            sb.Append($"<div class=\"card\"><b>{groups.GetValueOrDefault(s)}</b>{E(DriverAnalyzer.StatusDisplayName(s))}</div>");
        sb.Append("</div>");

        sb.Append("<h2>Geräte und Treiber</h2><table><tr><th>Kategorie</th><th>Gerät</th><th>Status</th><th>Installierter Treiber</th><th>Empfehlung</th><th>Hardware-ID</th><th>Hinweise</th></tr>");
        foreach (var a in analyses.OrderBy(a => a.Status is DriverStatus.UpToDate or DriverStatus.NotApplicable ? 1 : 0).ThenBy(a => a.Device.Category).ThenBy(a => a.Device.DisplayName))
        {
            var d = a.Device;
            var drv = d.Driver is null ? "–" : $"{E(d.Driver.Version)} ({d.Driver.Date:dd.MM.yyyy})<br>{E(d.Driver.Provider)}<br><code>{E(d.Driver.InfName)}</code>";
            var rec = a.Recommended is null ? "–" : $"{E(a.Recommended.Title)}<br>{E(a.Recommended.Version?.ToString())} {a.Recommended.Date:dd.MM.yyyy}<br><i>{E(a.Recommended.SourceName)}</i>";
            sb.Append($"<tr><td>{E(DeviceClassifier.CategoryDisplayName(d.Category))}</td><td>{E(d.DisplayName)}<br><small>{E(a.Identification.Explanation)}</small></td>")
              .Append($"<td class=\"s-{a.Status}\">{E(DriverAnalyzer.StatusDisplayName(a.Status))}</td><td>{drv}</td><td>{rec}</td>")
              .Append($"<td><code>{E(d.HardwareIds.FirstOrDefault())}</code></td><td>{E(string.Join(" ", a.Notes.Concat(a.AutoInstallBlockedReason is null ? [] : [a.AutoInstallBlockedReason])))}</td></tr>");
        }
        sb.Append("</table>");
        if (snap.SourceMessages.Count > 0)
        {
            sb.Append("<h2>Treiberquellen</h2><ul>");
            foreach (var m in snap.SourceMessages) sb.Append($"<li>{E(m)}</li>");
            sb.Append("</ul>");
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
