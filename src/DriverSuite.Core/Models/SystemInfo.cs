namespace DriverSuite.Core.Models;

/// <summary>Allgemeine Systeminformationen (WMI/Registry).</summary>
public sealed class SystemInfo
{
    public string? ComputerName { get; init; }
    public string? Manufacturer { get; init; }
    public string? Model { get; init; }
    public string? SystemSku { get; init; }
    public string? SystemFamily { get; init; }
    public string? BaseBoardManufacturer { get; init; }
    public string? BaseBoardProduct { get; init; }
    public string? BaseBoardVersion { get; init; }
    public string? BiosVendor { get; init; }
    public string? BiosVersion { get; init; }
    public DateTime? BiosDate { get; init; }
    public string? SerialNumber { get; init; }
    public string? ProcessorName { get; init; }
    public ulong? TotalMemoryBytes { get; init; }
    public bool IsPortable { get; init; }
    public OsInfo Os { get; init; } = new();
}

public sealed class OsInfo
{
    public string? ProductName { get; init; }
    public string? Edition { get; init; }
    public string? DisplayVersion { get; init; }
    public int Major { get; init; } = 10;
    public int Minor { get; init; }
    public int Build { get; init; }
    public int Ubr { get; init; }
    /// <summary>amd64, arm64 oder x86.</summary>
    public string Architecture { get; init; } = "amd64";
    /// <summary>1 = Workstation, 2 = Domaenencontroller, 3 = Server.</summary>
    public int ProductType { get; init; } = 1;
    public bool IsWindows11 => Major == 10 && Build >= 22000;
    public string FriendlyName => $"{(IsWindows11 ? "Windows 11" : "Windows 10")} {DisplayVersion} (Build {Build}.{Ubr}, {Architecture})".Replace("  ", " ");
}
