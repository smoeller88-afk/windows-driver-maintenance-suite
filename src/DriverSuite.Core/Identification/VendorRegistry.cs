namespace DriverSuite.Core.Identification;

/// <summary>Offizielle Hersteller mit ihren Support-Seiten und vertrauenswürdigen Download-Domains.</summary>
public sealed record OfficialVendor(
    string Name,
    IReadOnlyList<string> PciVendorIds,
    string SupportUrl,
    IReadOnlyList<string> TrustedDownloadHosts);

public static class VendorRegistry
{
    public static IReadOnlyList<OfficialVendor> All { get; } =
    [
        new("Microsoft", ["1414"], "https://www.catalog.update.microsoft.com/",
            ["catalog.s.download.windowsupdate.com", "download.windowsupdate.com", "catalog.sf.dl.delivery.mp.microsoft.com", "download.microsoft.com"]),
        new("Intel", ["8086", "8087"], "https://www.intel.de/content/www/de/de/support/detect.html",
            ["downloadmirror.intel.com", "downloadcenter.intel.com"]),
        new("AMD", ["1002", "1022"], "https://www.amd.com/de/support/download/drivers.html",
            ["drivers.amd.com"]),
        new("NVIDIA", ["10DE"], "https://www.nvidia.com/de-de/drivers/",
            ["us.download.nvidia.com", "international.download.nvidia.com", "download.nvidia.com"]),
        new("Realtek", ["10EC", "0BDA"], "https://www.realtek.com/Download/Index",
            ["download.realtek.com"]),
        new("Qualcomm", ["17CB", "168C", "0CF3"], "https://www.qualcomm.com/support",
            []),
        new("Broadcom", ["14E4", "0A5C"], "https://www.broadcom.com/support/download-search",
            ["docs.broadcom.com"]),
        new("MediaTek", ["14C3", "0E8D"], "https://www.mediatek.com/",
            []),
        new("Marvell", ["11AB", "1B4B"], "https://www.marvell.com/support.html", []),
        new("ASMedia", ["1B21"], "https://www.asmedia.com.tw/", []),
        new("Samsung", ["144D", "04E8"], "https://semiconductor.samsung.com/consumer-storage/support/tools/", ["download.semiconductor.samsung.com"]),
        new("ASUS", ["1043"], "https://www.asus.com/de/support/", ["dlcdnets.asus.com"]),
        new("MSI", ["1462"], "https://de.msi.com/support/download", ["download.msi.com"]),
        new("Gigabyte", ["1458"], "https://www.gigabyte.com/de/Support", ["download.gigabyte.com"]),
        new("ASRock", ["1849"], "https://www.asrock.com/support/index.de.asp", ["download.asrock.com"]),
        new("Dell", ["1028"], "https://www.dell.com/support/home/de-de", ["downloads.dell.com", "dl.dell.com"]),
        new("HP", ["103C"], "https://support.hp.com/de-de/drivers", ["ftp.hp.com", "ftp.ext.hp.com", "hpia.hpcloud.hp.com"]),
        new("Lenovo", ["17AA"], "https://pcsupport.lenovo.com/de/de", ["download.lenovo.com"]),
        new("Acer", ["1025"], "https://www.acer.com/de-de/support/drivers-and-manuals", ["global-download.acer.com"]),
        new("Logitech", ["046D"], "https://support.logi.com/", ["download01.logi.com"]),
        new("Synaptics", ["06CB"], "https://www.synaptics.com/", []),
        new("ELAN", ["04F3"], "https://www.emc.com.tw/", []),
        new("Creative", ["1102"], "https://support.creative.com/", []),
    ];

    public static OfficialVendor? Find(string? pciVendorId) =>
        pciVendorId is null ? null :
        All.FirstOrDefault(v => v.PciVendorIds.Contains(pciVendorId, StringComparer.OrdinalIgnoreCase));

    public static OfficialVendor? FindByName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null :
        All.FirstOrDefault(v => name.Contains(v.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Alle offiziellen Download-Hosts (Allowlist für den Download-Manager).</summary>
    public static IReadOnlySet<string> TrustedHosts { get; } =
        All.SelectMany(v => v.TrustedDownloadHosts).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
