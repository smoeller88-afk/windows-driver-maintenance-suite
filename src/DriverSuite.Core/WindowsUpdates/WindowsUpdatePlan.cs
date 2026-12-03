namespace DriverSuite.Core.WindowsUpdates;

public sealed class WindowsUpdateSelectionOptions
{
    /// <summary>Nur Sicherheitsupdates auswählen.</summary>
    public bool SecurityOnly { get; init; }
    /// <summary>Optionale Updates einbeziehen.</summary>
    public bool IncludeOptional { get; init; }
    /// <summary>Funktionsupdates einbeziehen – nur mit ausdrücklicher Zustimmung.</summary>
    public bool IncludeFeatureUpdates { get; init; }
}

/// <summary>Plan für die Windows-Update-Installation: trennt automatisch Installierbares von zustimmungspflichtigem.</summary>
public sealed class WindowsUpdatePlan
{
    public List<WindowsUpdateItem> ToInstall { get; } = [];
    /// <summary>Funktionsupdates, die nur nach ausdrücklicher Zustimmung installiert werden.</summary>
    public List<WindowsUpdateItem> NeedsConsent { get; } = [];
    public List<WindowsUpdateItem> Deferred { get; } = [];

    public bool AnyRebootExpected => ToInstall.Any(u => u.RebootRequired);
    public long TotalDownloadBytes => ToInstall.Sum(u => u.SizeBytes);
}

public static class WindowsUpdatePlanner
{
    /// <summary>
    /// Wählt aus allen gefundenen Updates die zu installierenden aus. Funktionsupdates landen in
    /// <see cref="WindowsUpdatePlan.NeedsConsent"/>, außer sie wurden ausdrücklich freigegeben.
    /// Sicherheitsupdates werden zuerst eingeplant.
    /// </summary>
    public static WindowsUpdatePlan Plan(IReadOnlyList<WindowsUpdateItem> updates, WindowsUpdateSelectionOptions options)
    {
        var plan = new WindowsUpdatePlan();
        foreach (var u in updates.OrderByDescending(u => u.IsSecurity).ThenBy(u => (int)u.Kind))
        {
            if (u.Kind == WuKind.Feature)
            {
                if (options.IncludeFeatureUpdates) plan.ToInstall.Add(u);
                else plan.NeedsConsent.Add(u);
                continue;
            }
            if (options.SecurityOnly && !u.IsSecurity) { plan.Deferred.Add(u); continue; }
            if (u.IsOptional && !options.IncludeOptional) { plan.Deferred.Add(u); continue; }
            plan.ToInstall.Add(u);
        }
        return plan;
    }
}
