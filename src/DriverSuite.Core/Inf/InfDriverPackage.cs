using DriverSuite.Core.Models;
using DriverSuite.Core.Versioning;

namespace DriverSuite.Core.Inf;

/// <summary>Ein Modelleintrag (Gerät) aus einer INF-Datei.</summary>
public sealed record InfModel(string Description, string InstallSection, string HardwareId, IReadOnlyList<string> CompatibleIds, string ModelsSection, string? Decoration);

/// <summary>
/// Ausgewertete Sicht auf ein Treiberpaket (INF): Kopfdaten und alle für ein
/// Zielbetriebssystem gültigen Hardware-IDs.
/// </summary>
public sealed class InfDriverPackage
{
    public required InfFile Inf { get; init; }
    public string? InfPath => Inf.Path;
    public string? Class { get; init; }
    public Guid? ClassGuid { get; init; }
    public string? Provider { get; init; }
    public DriverVersion? Version { get; init; }
    public DateTime? Date { get; init; }
    public string? CatalogFile { get; init; }
    public IReadOnlyList<string> Manufacturers { get; init; } = [];

    public static InfDriverPackage Load(string path) => From(InfFile.Load(path));

    public static InfDriverPackage From(InfFile inf)
    {
        var driverVer = inf.GetValue("Version", "DriverVer");
        DriverVersion? version = null;
        DateTime? date = null;
        if (driverVer is not null)
        {
            var parts = driverVer.Split(',', 2);
            date = DriverDate.Parse(parts[0]);
            if (parts.Length > 1) version = DriverVersion.ParseOrNull(parts[1].Trim());
        }
        Guid? guid = Guid.TryParse(inf.GetValue("Version", "ClassGuid")?.Trim('{', '}', ' '), out var g) ? g : null;
        return new InfDriverPackage
        {
            Inf = inf,
            Class = inf.GetValue("Version", "Class"),
            ClassGuid = guid,
            Provider = inf.GetValue("Version", "Provider"),
            Version = version,
            Date = date,
            CatalogFile = inf.GetValue("Version", "CatalogFile"),
            Manufacturers = inf.Section("Manufacturer").Select(l => inf.Expand(l.Key ?? "")).Where(s => s.Length > 0).ToList(),
        };
    }

    /// <summary>Katalogdatei für die gegebene Architektur (CatalogFile.NTamd64 hat Vorrang).</summary>
    public string? CatalogFileFor(OsInfo os) =>
        Inf.GetValue("Version", $"CatalogFile.NT{os.Architecture}") ?? Inf.GetValue("Version", "CatalogFile.NT") ?? CatalogFile;

    /// <summary>
    /// Ermittelt alle Modelle, die unter dem angegebenen Betriebssystem installiert werden können.
    /// Pro Hersteller wird – wie von Windows – die spezifischste passende Plattformerweiterung gewählt.
    /// </summary>
    public IReadOnlyList<InfModel> GetModels(OsInfo os)
    {
        var result = new List<InfModel>();
        foreach (var line in Inf.Section("Manufacturer"))
        {
            if (line.Values.Count == 0) continue;
            var baseName = line.Values[0].Trim();
            var decorations = line.Values.Skip(1)
                .Select(d => TargetOsDecoration.Parse(d))
                .Where(d => d is not null && d.AppliesTo(os))
                .Select(d => d!)
                .OrderByDescending(d => d.SortKey)
                .ToList();

            string sectionName;
            string? decoration = null;
            if (decorations.Count > 0)
            {
                decoration = decorations[0].Raw;
                sectionName = $"{baseName}.{decoration}";
            }
            else if (line.Values.Count == 1 && os.Architecture == "x86")
            {
                sectionName = baseName;
            }
            else continue; // Kein passender Abschnitt für dieses Betriebssystem.

            foreach (var model in Inf.Section(sectionName))
            {
                if (model.Key is null || model.Values.Count < 2) continue;
                var ids = model.Values.Skip(1).Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
                if (ids.Count == 0) continue;
                result.Add(new InfModel(Inf.Expand(model.Key), model.Values[0].Trim(), ids[0], ids.Skip(1).ToList(), sectionName, decoration));
            }
        }
        return result;
    }

    /// <summary>
    /// Alle Modelle aus sämtlichen in [Manufacturer] genannten Abschnitten, unabhängig vom Betriebssystem.
    /// Dient dazu, ein Gerät zu erkennen, das das Paket zwar grundsätzlich unterstützt, aber nur für eine
    /// andere Windows-Version/Architektur (dann: inkompatibel statt "nicht benötigt").
    /// </summary>
    public IReadOnlyList<InfModel> GetAllModels()
    {
        var result = new List<InfModel>();
        foreach (var line in Inf.Section("Manufacturer"))
        {
            if (line.Values.Count == 0) continue;
            var baseName = line.Values[0].Trim();
            var sections = new List<(string Name, string? Decoration)> { (baseName, null) };
            foreach (var d in line.Values.Skip(1).Select(v => v.Trim()).Where(v => v.Length > 0))
                sections.Add(($"{baseName}.{d}", d));

            foreach (var (sectionName, decoration) in sections)
                foreach (var model in Inf.Section(sectionName))
                {
                    if (model.Key is null || model.Values.Count < 2) continue;
                    var ids = model.Values.Skip(1).Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
                    if (ids.Count == 0) continue;
                    result.Add(new InfModel(Inf.Expand(model.Key), model.Values[0].Trim(), ids[0], ids.Skip(1).ToList(), sectionName, decoration));
                }
        }
        return result;
    }

    /// <summary>Alle Plattformerweiterungen, die in [Manufacturer] genannt werden (zur Diagnose).</summary>
    public IReadOnlyList<string> DeclaredDecorations =>
        Inf.Section("Manufacturer").SelectMany(l => l.Values.Skip(1)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Dateien, die laut INF zum Paket gehören (SourceDisksFiles, architekturspezifisch ergänzt).</summary>
    public IReadOnlyList<string> GetSourceFiles(OsInfo os)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sec in new[] { "SourceDisksFiles", $"SourceDisksFiles.{os.Architecture}" })
            foreach (var l in Inf.Section(sec))
                if (l.Key is { Length: > 0 } k) names.Add(Inf.Expand(k));
        return names.ToList();
    }
}
