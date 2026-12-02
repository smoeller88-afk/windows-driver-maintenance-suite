using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DriverSuite.Core.Models;
using Microsoft.Win32;

namespace DriverSuite.Windows.Platform;

/// <summary>Systeminformationen über WMI/CIM (root\cimv2) und die Registrierung.</summary>
[SupportedOSPlatform("windows")]
public static class WmiSystemInfoProvider
{
    public static SystemInfo Read()
    {
        var cs = First("SELECT Manufacturer, Model, SystemSKUNumber, SystemFamily, TotalPhysicalMemory, PCSystemType FROM Win32_ComputerSystem");
        var bb = First("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard");
        var bios = First("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate, SerialNumber FROM Win32_BIOS");
        var cpu = First("SELECT Name FROM Win32_Processor");
        var os = First("SELECT Caption, BuildNumber, ProductType FROM Win32_OperatingSystem");
        var enclosure = First("SELECT ChassisTypes FROM Win32_SystemEnclosure");

        var chassis = enclosure?["ChassisTypes"] as ushort[] ?? [];
        // 8–14, 30–32 = tragbare Bauformen (Laptop, Notebook, Tablet, Convertible …)
        var portable = chassis.Any(c => c is >= 8 and <= 14 or >= 30 and <= 32) || Convert.ToInt32(cs?["PCSystemType"] ?? 0) == 2;

        using var cv = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        int.TryParse(cv?.GetValue("CurrentBuildNumber") as string ?? os?["BuildNumber"] as string, out var build);
        var ubr = cv?.GetValue("UBR") is int u ? u : 0;
        var arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => "amd64",
        };

        return new SystemInfo
        {
            ComputerName = Environment.MachineName,
            Manufacturer = Str(cs, "Manufacturer"),
            Model = Str(cs, "Model"),
            SystemSku = Str(cs, "SystemSKUNumber"),
            SystemFamily = Str(cs, "SystemFamily"),
            TotalMemoryBytes = cs?["TotalPhysicalMemory"] is ulong mem ? mem : null,
            BaseBoardManufacturer = Str(bb, "Manufacturer"),
            BaseBoardProduct = Str(bb, "Product"),
            BaseBoardVersion = Str(bb, "Version"),
            BiosVendor = Str(bios, "Manufacturer"),
            BiosVersion = Str(bios, "SMBIOSBIOSVersion"),
            BiosDate = bios?["ReleaseDate"] is string rd && rd.Length >= 8 ? SafeDmtf(rd) : null,
            SerialNumber = Str(bios, "SerialNumber"),
            ProcessorName = Str(cpu, "Name"),
            IsPortable = portable,
            Os = new OsInfo
            {
                ProductName = Str(os, "Caption") ?? cv?.GetValue("ProductName") as string,
                Edition = cv?.GetValue("EditionID") as string,
                DisplayVersion = cv?.GetValue("DisplayVersion") as string ?? cv?.GetValue("ReleaseId") as string,
                Major = Environment.OSVersion.Version.Major,
                Minor = Environment.OSVersion.Version.Minor,
                Build = build,
                Ubr = ubr,
                Architecture = arch,
                ProductType = Convert.ToInt32(os?["ProductType"] ?? 1),
            },
        };
    }

    private static DateTime? SafeDmtf(string s)
    {
        try { return ManagementDateTimeConverter.ToDateTime(s).Date; } catch (ArgumentOutOfRangeException) { return null; }
    }

    private static string? Str(ManagementBaseObject? o, string prop)
    {
        try
        {
            var v = o?[prop]?.ToString()?.Trim();
            return string.IsNullOrEmpty(v) || v.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase)
                || v.Equals("Default string", StringComparison.OrdinalIgnoreCase) || v.Equals("System Product Name", StringComparison.OrdinalIgnoreCase)
                ? null : v;
        }
        catch (ManagementException) { return null; }
    }

    private static ManagementBaseObject? First(string query)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\cimv2", query);
            searcher.Options.Timeout = TimeSpan.FromSeconds(20);
            foreach (var o in searcher.Get()) return o;
        }
        catch (ManagementException) { }
        catch (COMException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
}
