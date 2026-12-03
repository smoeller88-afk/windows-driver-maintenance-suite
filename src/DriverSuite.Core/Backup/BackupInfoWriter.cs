using System.Globalization;
using System.Text;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Identification;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Backup;

/// <summary>Schreibt die lesbaren Begleitdateien einer Sicherung (Hardware-IDs, Treiberversionen, Herstellerinfos).</summary>
public static class BackupInfoWriter
{
    public static void WriteAll(BackupLayout layout, BackupManifest manifest)
    {
        layout.Create();
        var utf8 = new UTF8Encoding(true); // BOM, damit Excel Umlaute korrekt anzeigt
        File.WriteAllText(layout.Manifest, manifest.ToJson(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(layout.HardwareInfo, "system.json"),
            System.Text.Json.JsonSerializer.Serialize(manifest.System, BackupManifest.JsonOptions), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(layout.HardwareInfo, "geraete.json"),
            System.Text.Json.JsonSerializer.Serialize(manifest.Devices, BackupManifest.JsonOptions), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(layout.HardwareInfo, "geraete.txt"), DeviceText(manifest), utf8);

        var ids = new StringBuilder("Kategorie;Gerät;Instanz-ID;Hardware-IDs;Kompatible IDs;Problemcode\r\n");
        foreach (var d in manifest.Devices.OrderBy(d => d.Category).ThenBy(d => d.DisplayName))
            ids.Append(Csv(DeviceClassifier.CategoryDisplayName(d.Category), d.DisplayName, d.InstanceId,
                string.Join(" | ", d.HardwareIds), string.Join(" | ", d.CompatibleIds), d.ProblemCode.ToString(CultureInfo.InvariantCulture)));
        File.WriteAllText(Path.Combine(layout.HardwareIds, "hardware_ids.csv"), ids.ToString(), utf8);

        var ver = new StringBuilder("Gerät;Kategorie;Version;Datum;Anbieter;INF;Gesichert\r\n");
        var savedInfs = manifest.Packages.Where(p => p.PublishedName is not null).Select(p => p.PublishedName!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var d in manifest.Devices.Where(d => d.Driver is not null).OrderBy(d => d.DisplayName))
            ver.Append(Csv(d.DisplayName, DeviceClassifier.CategoryDisplayName(d.Category), d.Driver!.Version ?? "", d.Driver.Date?.ToString("dd.MM.yyyy") ?? "",
                d.Driver.Provider ?? "", d.Driver.InfName ?? "",
                d.Driver.InfName is { } inf ? (savedInfs.Contains(inf) ? "ja" : d.Driver.IsInbox == true ? "Windows-Bordtreiber" : "nein") : ""));
        File.WriteAllText(Path.Combine(layout.DriverVersions, "treiberversionen.csv"), ver.ToString(), utf8);

        var pkg = new StringBuilder("Paket;Ordner;Anbieter;Klasse;Version;Datum;Signatur;Netzwerk;Geräte\r\n");
        foreach (var p in manifest.Packages)
            pkg.Append(Csv(p.OriginalInfName ?? p.PublishedName ?? p.Id, p.Folder, p.Provider ?? "", p.Class ?? "", p.Version ?? "",
                p.Date?.ToString("dd.MM.yyyy") ?? "", p.Signature.ToString(), p.IsNetwork ? "ja" : "nein", string.Join(" | ", p.DeviceNames)));
        File.WriteAllText(Path.Combine(layout.DriverVersions, "gesicherte_pakete.csv"), pkg.ToString(), utf8);

        File.WriteAllText(Path.Combine(layout.VendorInfo, "hersteller.txt"), VendorText(manifest), utf8);
    }

    private static string DeviceText(BackupManifest m)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Sicherung vom {m.CreatedAt:dd.MM.yyyy HH:mm}");
        sb.AppendLine($"PC: {m.System.Manufacturer} {m.System.Model} ({m.System.ComputerName})");
        sb.AppendLine($"Windows: {m.System.Os.ProductName} {m.System.Os.DisplayVersion} Build {m.System.Os.Build}.{m.System.Os.Ubr} {m.System.Os.Architecture}");
        sb.AppendLine();
        foreach (var g in m.Devices.GroupBy(d => d.Category).OrderBy(g => g.Key))
        {
            sb.AppendLine($"== {DeviceClassifier.CategoryDisplayName(g.Key)} ==");
            foreach (var d in g.OrderBy(d => d.DisplayName))
            {
                sb.AppendLine($"  {d.DisplayName}");
                sb.AppendLine($"    {d.HardwareIds.FirstOrDefault() ?? d.InstanceId}");
                if (d.Driver is { } drv) sb.AppendLine($"    Treiber {drv.Version} vom {drv.Date:dd.MM.yyyy} ({drv.Provider}, {drv.InfName})");
                if (d.ProblemCode != 0) sb.AppendLine($"    Problem: {DeviceProblemCodes.Describe(d.ProblemCode)}");
            }
        }
        return sb.ToString();
    }

    private static string VendorText(BackupManifest m)
    {
        var s = m.System;
        var sb = new StringBuilder();
        sb.AppendLine("Herstellerinformationen – für die spätere Suche nach aktuellen Treibern");
        sb.AppendLine();
        sb.AppendLine($"PC-Hersteller:      {s.Manufacturer}");
        sb.AppendLine($"PC-Modell:          {s.Model}   (SKU: {s.SystemSku}, Familie: {s.SystemFamily})");
        sb.AppendLine($"Seriennummer:       {s.SerialNumber}");
        sb.AppendLine($"Mainboard:          {s.BaseBoardManufacturer} {s.BaseBoardProduct} {s.BaseBoardVersion}");
        sb.AppendLine($"BIOS/UEFI:          {s.BiosVendor} {s.BiosVersion} vom {s.BiosDate:dd.MM.yyyy} (nur Information – wird nicht verändert)");
        sb.AppendLine($"Prozessor:          {s.ProcessorName}");
        sb.AppendLine($"Bauform:            {(s.IsPortable ? "Notebook/Tablet" : "Desktop")}");
        sb.AppendLine();
        sb.AppendLine("Offizielle Support-Seiten:");
        var vendors = new List<OfficialVendor?> { VendorRegistry.FindByName(s.Manufacturer), VendorRegistry.FindByName(s.BaseBoardManufacturer) };
        foreach (var d in m.Devices)
            if (d.HardwareIds.Select(HardwareId.Parse).FirstOrDefault(h => h.Bus is "PCI" or "HDAUDIO")?.VendorId is { } v)
                vendors.Add(VendorRegistry.Find(v));
        foreach (var v in vendors.Where(v => v is not null).Distinct())
            sb.AppendLine($"  {v!.Name,-12} {v.SupportUrl}");
        return sb.ToString();
    }

    private static string Csv(params string[] fields) =>
        string.Join(";", fields.Select(f => f.Contains(';') || f.Contains('"') || f.Contains('\n') ? "\"" + f.Replace("\"", "\"\"") + "\"" : f)) + "\r\n";
}
