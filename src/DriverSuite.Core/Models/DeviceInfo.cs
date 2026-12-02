namespace DriverSuite.Core.Models;

/// <summary>
/// Ein im System erkanntes Geraet (Geraeteknoten). Wird von der Windows-Schicht
/// ueber SetupAPI/CfgMgr32 befuellt und ist serialisierbar (Backups, Berichte).
/// </summary>
public sealed class DeviceInfo
{
    public required string InstanceId { get; init; }
    public string? FriendlyName { get; init; }
    public string? Description { get; init; }
    public string? Manufacturer { get; init; }
    public string? ClassName { get; init; }
    public Guid? ClassGuid { get; init; }
    public string? Service { get; init; }
    public string? Enumerator { get; init; }
    public string? LocationInfo { get; init; }
    public IReadOnlyList<string> HardwareIds { get; init; } = [];
    public IReadOnlyList<string> CompatibleIds { get; init; } = [];
    public bool IsPresent { get; init; } = true;

    /// <summary>Geraeteknotenstatus (DN_* Flags aus cfg.h).</summary>
    public uint StatusFlags { get; init; }

    /// <summary>Problemcode (CM_PROB_*). 0 = kein Problem.</summary>
    public uint ProblemCode { get; init; }

    /// <summary>NDIS-Schnittstellentyp aus dem Treiberschluessel (*IfType), nur fuer Netzwerkgeraete.</summary>
    public int? NetworkIfType { get; init; }

    /// <summary>Installierter Treiber oder null, wenn kein Treiber installiert ist.</summary>
    public InstalledDriverInfo? Driver { get; init; }

    public DeviceCategory Category { get; set; } = DeviceCategory.Other;

    public string DisplayName =>
        !string.IsNullOrWhiteSpace(FriendlyName) ? FriendlyName!
        : !string.IsNullOrWhiteSpace(Description) ? Description!
        : InstanceId;

    public bool HasDriver => Driver is not null && !string.IsNullOrEmpty(Driver.InfName);

    /// <summary>Alle IDs in der Reihenfolge, die Windows fuer das Ranking verwendet.</summary>
    public IEnumerable<string> AllIds => HardwareIds.Concat(CompatibleIds);
}

/// <summary>Informationen zum aktuell installierten Treiber eines Geraets.</summary>
public sealed class InstalledDriverInfo
{
    public string? Version { get; init; }
    public DateTime? Date { get; init; }
    public string? Provider { get; init; }
    /// <summary>INF-Name im Treiberspeicher, z. B. oem42.inf.</summary>
    public string? InfName { get; init; }
    public string? InfSection { get; init; }
    /// <summary>Die Hardware-ID, ueber die Windows den Treiber zugeordnet hat.</summary>
    public string? MatchingDeviceId { get; init; }
    /// <summary>Treiberrang (DEVPKEY_Device_DriverRank). Kleiner ist besser.</summary>
    public uint? Rank { get; init; }
    public string? Description { get; init; }
    public bool? IsInbox { get; init; }
    public string? SignerName { get; init; }
}

public enum DeviceCategory
{
    Other,
    Unknown,
    System,
    Chipset,
    Processor,
    Display,
    Monitor,
    NetworkEthernet,
    NetworkWireless,
    NetworkOther,
    Bluetooth,
    Audio,
    Usb,
    StorageController,
    Disk,
    CardReader,
    Keyboard,
    Mouse,
    Touchpad,
    HumanInterface,
    Camera,
    Printer,
    Scanner,
    Firmware,
    Battery,
    SoftwareDevice,
}
