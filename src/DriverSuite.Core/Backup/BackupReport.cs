using System.Net;
using System.Text;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Restore;

namespace DriverSuite.Core.Backup;

/// <summary>Eigenständiger HTML-Bericht einer Treibersicherung (Wiederherstellungsbericht.html).</summary>
public static class BackupReport
{
    public static string Build(BackupManifest m, int exportedFiles = 0)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sys = m.System;
        var sb = new StringBuilder();
        var kind = m.Kind switch { BackupKind.NetworkEmergency => "Netzwerk-Notfallpaket", BackupKind.Selection => "Auswahl-Sicherung", _ => "Vollständige Treibersicherung" };
        sb.Append($$"""
<!doctype html><html lang="de"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Wiederherstellungsbericht</title>
<style>
body{font-family:"Segoe UI",system-ui,sans-serif;margin:24px;color:#1b1b1b;background:#fafafa}
h1{font-size:23px;margin:0 0 4px}h2{font-size:17px;margin-top:26px;border-bottom:1px solid #ddd;padding-bottom:4px}
.meta{color:#555;font-size:13px}table{border-collapse:collapse;width:100%;font-size:13px;background:#fff}
th,td{border:1px solid #e1e1e1;padding:5px 7px;text-align:left;vertical-align:top}th{background:#f0f0f0}
.cards{display:flex;flex-wrap:wrap;gap:10px;margin:8px 0}.card{background:#fff;border:1px solid #e1e1e1;border-radius:6px;padding:10px 14px;min-width:140px}
.card b{display:block;font-size:24px}code{font-size:12px;word-break:break-all}.net{color:#005fb8;font-weight:600}
.warn{color:#9d5d00}.bad{color:#c42b1c}
</style></head><body>
<h1>Wiederherstellungsbericht – {{E(kind)}}</h1>
<div class="meta">Erstellt am {{m.CreatedAt:dd.MM.yyyy HH:mm}} mit {{E(m.Tool)}} {{E(m.ToolVersion)}}</div>
<div class="cards">
  <div class="card"><b>{{m.Devices.Count}}</b>Geräte erfasst</div>
  <div class="card"><b>{{m.Packages.Count}}</b>Treiberpakete gesichert</div>
  <div class="card"><b>{{m.Packages.Count(p => p.IsNetwork)}}</b>Netzwerk-Treiber</div>
  <div class="card"><b>{{(exportedFiles > 0 ? exportedFiles : m.Packages.Sum(p => p.FileCount))}}</b>Dateien exportiert</div>
  <div class="card"><b>{{m.ProblemDevices.Count}}</b>Problemgeräte</div>
</div>
<h2>Dieser Computer</h2>
<table>
<tr><th>Hersteller / Modell</th><td>{{E(sys.Manufacturer)}} {{E(sys.Model)}}</td><th>Mainboard</th><td>{{E(sys.BaseBoardManufacturer)}} {{E(sys.BaseBoardProduct)}}</td></tr>
<tr><th>Windows</th><td>{{E(sys.Os.ProductName)}} {{E(sys.Os.DisplayVersion)}} – Build {{sys.Os.Build}}.{{sys.Os.Ubr}} ({{E(sys.Os.Architecture)}})</td><th>BIOS/UEFI</th><td>{{E(sys.BiosVendor)}} {{E(sys.BiosVersion)}} ({{sys.BiosDate:dd.MM.yyyy}})</td></tr>
<tr><th>Prozessor</th><td>{{E(sys.ProcessorName)}}</td><th>Seriennummer</th><td>{{E(sys.SerialNumber)}}</td></tr>
</table>
<h2>Gesicherte Treiberpakete</h2>
<table><tr><th>Paket</th><th>Klasse</th><th>Version</th><th>Datum</th><th>Signatur</th><th>Geräte</th></tr>
""");
        foreach (var p in m.Packages.OrderByDescending(p => p.IsNetwork).ThenBy(p => p.Category))
            sb.Append($"<tr><td>{(p.IsNetwork ? "<span class=\"net\">◆</span> " : "")}{E(p.OriginalInfName ?? p.PublishedName)}<br><small>{E(p.Provider)}</small></td>")
              .Append($"<td>{E(p.Class)}</td><td>{E(p.Version)}</td><td>{p.Date:dd.MM.yyyy}</td><td>{E(Security.SignerClassifier.Describe(p.Signature))}</td>")
              .Append($"<td>{E(string.Join(", ", p.DeviceNames))}</td></tr>");
        sb.Append("</table>");

        if (m.Skipped.Count > 0)
        {
            sb.Append("<h2>Nicht gesicherte Pakete</h2><table><tr><th>Paket</th><th>Grund</th></tr>");
            foreach (var s in m.Skipped) sb.Append($"<tr><td>{E(s.Name)}</td><td class=\"warn\">{E(s.Reason)}</td></tr>");
            sb.Append("</table>");
        }

        sb.Append("<h2>Alle erfassten Geräte</h2><table><tr><th>Kategorie</th><th>Gerät</th><th>Treiber</th><th>Hardware-ID</th></tr>");
        foreach (var d in m.Devices.OrderBy(d => d.Category).ThenBy(d => d.DisplayName))
        {
            var drv = d.Driver is null ? "<span class=\"bad\">kein Treiber</span>" : $"{E(d.Driver.Version)} ({d.Driver.Date:dd.MM.yyyy}) {E(d.Driver.Provider)}";
            sb.Append($"<tr><td>{E(DeviceClassifier.CategoryDisplayName(d.Category))}</td><td>{E(d.DisplayName)}</td><td>{drv}</td><td><code>{E(d.HardwareIds.FirstOrDefault())}</code></td></tr>");
        }
        sb.Append("</table>");
        sb.Append("<h2>Hinweise zur Wiederherstellung</h2><ul>")
          .Append("<li>Nach einer Windows-Neuinstallation den USB-Stick anschließen und <code>Wiederherstellung_Starten.exe</code> öffnen.</li>")
          .Append("<li>Netzwerk-Treiber (◆) werden zuerst angeboten, damit schnell wieder Internet verfügbar ist.</li>")
          .Append("<li>Es werden nur Treiber installiert, die zur dann erkannten Hardware passen und deren Prüfsumme stimmt.</li>")
          .Append("<li>Die Integrität dieser Sicherung lässt sich jederzeit über die Prüfsummen (Backup_Informationen/pruefsummen.sha256) kontrollieren.</li></ul>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    /// <summary>Kurzbericht nach einer Wiederherstellung.</summary>
    public static string BuildRestoreReport(RestorePlan plan, IReadOnlyList<(string Device, string Package, string Result, bool Ok, bool Reboot)> results)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sb = new StringBuilder();
        sb.Append($$"""
<!doctype html><html lang="de"><head><meta charset="utf-8"><title>Wiederherstellung – Bericht</title>
<style>body{font-family:"Segoe UI",sans-serif;margin:24px}table{border-collapse:collapse;width:100%}th,td{border:1px solid #ddd;padding:5px}.ok{color:#0f7b0f}.bad{color:#c42b1c}</style></head><body>
<h1>Bericht der Treiberwiederherstellung</h1>
<div>Erstellt am {{DateTime.Now:dd.MM.yyyy HH:mm}} · Sicherung vom {{plan.Manifest.CreatedAt:dd.MM.yyyy}}</div>
<p>Ursprünglicher PC: {{E(plan.Comparison.BackupComputer)}}<br>Aktueller PC: {{E(plan.Comparison.CurrentComputer)}}</p>
<table><tr><th>Gerät</th><th>Treiber</th><th>Ergebnis</th></tr>
""");
        foreach (var r in results)
            sb.Append($"<tr><td>{E(r.Device)}</td><td>{E(r.Package)}</td><td class=\"{(r.Ok ? "ok" : "bad")}\">{E(r.Result)}{(r.Reboot ? " (Neustart nötig)" : "")}</td></tr>");
        sb.Append("</table>");
        if (plan.UncoveredDevices.Count > 0)
        {
            sb.Append("<h2>Geräte, für die kein Treiber in der Sicherung war</h2><ul>");
            foreach (var d in plan.UncoveredDevices) sb.Append($"<li>{E(d.DisplayName)} – bitte später über die Hauptanwendung aktuelle Treiber suchen</li>");
            sb.Append("</ul>");
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
