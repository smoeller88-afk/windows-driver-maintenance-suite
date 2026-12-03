using System.Management;
using System.Runtime.Versioning;
using DriverSuite.Core.Health;
using Microsoft.Win32;

namespace DriverSuite.Windows.Platform;

/// <summary>
/// Erfasst den Windows-Systemzustand (Neustart ausstehend, Speicher, Dienste, Computerschutz, Datenträger-SMART)
/// für den PC Health Check. Jede Einzelabfrage ist gekapselt: schlägt sie fehl, bleibt das Feld <c>null</c>
/// („nicht ermittelbar"), damit daraus kein Falschbefund entsteht.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SystemStateCollector
{
    public static SystemState Collect()
    {
        return new SystemState
        {
            RebootPending = Try(() => RebootPending()),
            SystemDriveFreeBytes = Try(() => (long?)SystemDrive().AvailableFreeSpace),
            SystemDriveTotalBytes = Try(() => (long?)SystemDrive().TotalSize),
            WindowsUpdateServiceAvailable = Try(() => ServiceUsable("wuauserv")),
            DeviceInstallServiceAvailable = Try(() => ServiceUsable("DeviceInstall") ?? ServiceUsable("PlugPlay")),
            SystemProtectionEnabled = Try(() => SystemProtectionEnabled()),
            LastRestorePoint = Try(() => LastRestorePoint()),
            DiskHealthWarning = Try(() => DiskHealthWarning()),
            InternetAvailable = Try(() => (bool?)System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable()),
        };
    }

    private static DriveInfo SystemDrive() => new(Path.GetPathRoot(Environment.SystemDirectory)!);

    private static bool? RebootPending()
    {
        bool KeyExists(string path) { using var k = Registry.LocalMachine.OpenSubKey(path); return k is not null; }
        if (KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) return true;
        if (KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) return true;
        using var sm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
        if (sm?.GetValue("PendingFileRenameOperations") is string[] { Length: > 0 }) return true;
        return false;
    }

    /// <summary>Dienst vorhanden und nicht deaktiviert (also nutzbar/startbar)?</summary>
    private static bool? ServiceUsable(string name)
    {
        using var searcher = new ManagementObjectSearcher($"SELECT StartMode, State FROM Win32_Service WHERE Name='{name}'");
        foreach (var o in searcher.Get())
        {
            var startMode = o["StartMode"] as string;
            using (o) return !string.Equals(startMode, "Disabled", StringComparison.OrdinalIgnoreCase);
        }
        return null; // Dienst nicht gefunden
    }

    private static bool? SystemProtectionEnabled()
    {
        // Aktiv, wenn für das Systemlaufwerk mindestens ein Wiederherstellungspunkt existiert oder RPSessionInterval > 0.
        using var cfg = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore");
        if (cfg?.GetValue("RPSessionInterval") is int ri) return ri > 0;
        return LastRestorePoint() is not null ? true : (bool?)null;
    }

    private static DateTime? LastRestorePoint()
    {
        using var searcher = new ManagementObjectSearcher(@"\\.\root\default", "SELECT CreationTime FROM SystemRestore");
        DateTime? newest = null;
        foreach (var o in searcher.Get())
        {
            using (o)
            {
                if (o["CreationTime"] is string s && TryParseWmiDate(s, out var dt))
                    if (newest is null || dt > newest) newest = dt;
            }
        }
        return newest;
    }

    private static bool? DiskHealthWarning()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"\\.\root\wmi", "SELECT PredictFailure FROM MSStorageDriver_FailurePredictStatus");
            foreach (var o in searcher.Get())
                using (o)
                    if (o["PredictFailure"] is bool b && b) return true;
            return false;
        }
        catch { return null; }
    }

    private static bool TryParseWmiDate(string s, out DateTime dt)
    {
        // WMI CIM_DATETIME: yyyyMMddHHmmss.ffffff±UUU
        dt = default;
        if (s.Length < 14) return false;
        return DateTime.TryParseExact(s[..14], "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.None, out dt);
    }

    private static T? Try<T>(Func<T?> f)
    {
        try { return f(); } catch { return default; }
    }
}
