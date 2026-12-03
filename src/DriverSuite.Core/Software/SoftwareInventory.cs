namespace DriverSuite.Core.Software;

/// <summary>Rohdaten eines „Uninstall"-Registrierungseintrags (von der Windows-Schicht gefüllt).</summary>
public sealed record UninstallEntry
{
    public string? DisplayName { get; init; }
    public string? DisplayVersion { get; init; }
    public string? Publisher { get; init; }
    public string? InstallLocation { get; init; }
    public string? KeyName { get; init; }
    public string? ParentKeyName { get; init; }
    public int SystemComponent { get; init; }
    public int WindowsInstaller { get; init; }
    public bool HasUninstallString { get; init; }
    public string? ReleaseType { get; init; }
}

/// <summary>
/// Stellt aus Roh-Registrierungseinträgen die Liste installierter Programme zusammen und reichert sie
/// mit winget-Daten an. Reine Logik ohne Windows-Aufrufe – daher testbar.
/// </summary>
public static class SoftwareInventory
{
    public static IReadOnlyList<InstalledApp> FromUninstall(IEnumerable<UninstallEntry> entries)
    {
        var byKey = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            var name = e.DisplayName?.Trim();
            if (string.IsNullOrEmpty(name)) continue;            // namenlose Einträge überspringen
            if (!e.HasUninstallString && e.WindowsInstaller == 0) continue; // kein deinstallierbares Programm

            var app = new InstalledApp
            {
                Name = name,
                Id = e.KeyName,
                Version = Clean(e.DisplayVersion),
                Publisher = Clean(e.Publisher),
                Source = SoftwareSource.Registry,
                InstallLocation = Clean(e.InstallLocation),
                IsSystemComponent = IsSystemComponent(e),
            };
            // Nach Name+Version deduplizieren (HKLM 32/64 + HKCU liefern oft Dubletten).
            var dedup = $"{name}\u0001{app.Version}";
            byKey[dedup] = app;
        }
        return byKey.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static bool IsSystemComponent(UninstallEntry e)
    {
        if (e.SystemComponent != 0) return true;
        if (!string.IsNullOrEmpty(e.ParentKeyName)) return true;      // Teil eines größeren Pakets
        if (string.Equals(e.ReleaseType, "Security Update", StringComparison.OrdinalIgnoreCase)
            || string.Equals(e.ReleaseType, "Update", StringComparison.OrdinalIgnoreCase)
            || string.Equals(e.ReleaseType, "Hotfix", StringComparison.OrdinalIgnoreCase)) return true;
        var n = e.DisplayName ?? "";
        if (n.StartsWith("KB", StringComparison.OrdinalIgnoreCase) && n.Length > 2 && char.IsDigit(n[2])) return true;
        if (n.Contains("Update for Microsoft", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Reichert die installierten Programme mit winget-Ids an (Zuordnung über den Namen).</summary>
    public static IReadOnlyList<InstalledApp> EnrichWithWinget(IReadOnlyList<InstalledApp> apps, IReadOnlyList<WingetRow> wingetList)
    {
        var byName = new Dictionary<string, WingetRow>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var r in wingetList) if (r.Name.Length > 0 && r.Id.Length > 0) byName.TryAdd(r.Name, r);

        return apps.Select(a =>
        {
            if (a.Id is { Length: > 0 } && a.Source == SoftwareSource.Winget) return a;
            if (byName.TryGetValue(a.Name, out var r))
                return new InstalledApp
                {
                    Name = a.Name, Id = r.Id, Version = a.Version ?? NullIfEmpty(r.Version), Publisher = a.Publisher,
                    Source = SoftwareSource.Winget, InstallLocation = a.InstallLocation, IsSystemComponent = a.IsSystemComponent,
                };
            return a;
        }).ToList();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;
}
