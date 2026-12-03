using System.Runtime.Versioning;
using DriverSuite.Core.Software;
using Microsoft.Win32;

namespace DriverSuite.Windows.Software;

/// <summary>Liest installierte Programme aus den „Uninstall"-Registrierungsschlüsseln (HKLM 64/32-Bit und HKCU).</summary>
[SupportedOSPlatform("windows")]
public static class InstalledSoftwareProvider
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string WowUninstallPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<InstalledApp> Read()
    {
        var entries = new List<UninstallEntry>();
        Collect(Registry.LocalMachine, UninstallPath, entries);
        Collect(Registry.LocalMachine, WowUninstallPath, entries);
        Collect(Registry.CurrentUser, UninstallPath, entries);
        return SoftwareInventory.FromUninstall(entries);
    }

    private static void Collect(RegistryKey hive, string path, List<UninstallEntry> entries)
    {
        using var root = hive.OpenSubKey(path);
        if (root is null) return;
        foreach (var subName in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(subName);
            if (k is null) continue;
            string? S(string v) => k.GetValue(v) as string;
            int I(string v) => k.GetValue(v) is int i ? i : 0;
            entries.Add(new UninstallEntry
            {
                DisplayName = S("DisplayName"),
                DisplayVersion = S("DisplayVersion"),
                Publisher = S("Publisher"),
                InstallLocation = S("InstallLocation"),
                KeyName = subName,
                ParentKeyName = S("ParentKeyName"),
                SystemComponent = I("SystemComponent"),
                WindowsInstaller = I("WindowsInstaller"),
                HasUninstallString = S("UninstallString") is { Length: > 0 },
                ReleaseType = S("ReleaseType"),
            });
        }
    }
}
