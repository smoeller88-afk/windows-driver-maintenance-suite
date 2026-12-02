using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Models;
using DriverSuite.Windows.Native;
using Microsoft.Win32;

namespace DriverSuite.Windows.Hardware;

/// <summary>
/// Liest alle Geräteknoten über die Windows SetupAPI (dieselbe Datenbasis wie der Geräte-Manager),
/// inklusive Hardware-/kompatibler IDs, Problemcodes und Treiberdaten (DEVPKEY_Device_Driver*).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SetupApiDeviceEnumerator
{
    /// <param name="includeNotPresent">Auch nicht angeschlossene (Phantom-)Geräte zurückgeben.</param>
    public IReadOnlyList<DeviceInfo> Enumerate(bool includeNotPresent = false)
    {
        var flags = SetupApi.DIGCF_ALLCLASSES | (includeNotPresent ? 0 : SetupApi.DIGCF_PRESENT);
        var set = SetupApi.SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, flags);
        if (set == SetupApi.InvalidHandle) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetupDiGetClassDevs fehlgeschlagen.");
        var list = new List<DeviceInfo>();
        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            for (uint i = 0; SetupApi.SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                try { list.Add(Read(set, ref data)); }
                catch (Exception ex) when (ex is Win32Exception or ArgumentException or FormatException)
                {
                    // Ein defekter Geräteknoten darf die Gesamtanalyse nicht verhindern.
                }
                data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            }
            var err = Marshal.GetLastWin32Error();
            if (err != 0 && err != SetupApi.ERROR_NO_MORE_ITEMS) throw new Win32Exception(err);
        }
        finally
        {
            SetupApi.SetupDiDestroyDeviceInfoList(set);
        }
        return list;
    }

    /// <summary>Liest ein einzelnes Gerät erneut (z. B. zur Kontrolle nach einer Installation).</summary>
    public DeviceInfo? Find(string instanceId) =>
        Enumerate(includeNotPresent: true).FirstOrDefault(d => string.Equals(d.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

    private static DeviceInfo Read(IntPtr set, ref SP_DEVINFO_DATA data)
    {
        var instanceId = GetInstanceId(set, ref data);
        var driverKey = GetString(set, ref data, DevPropKeys.Driver);
        var infPath = GetString(set, ref data, DevPropKeys.DriverInfPath);
        InstalledDriverInfo? driver = null;
        if (!string.IsNullOrEmpty(infPath) || !string.IsNullOrEmpty(driverKey))
        {
            driver = new InstalledDriverInfo
            {
                Version = GetString(set, ref data, DevPropKeys.DriverVersion),
                Date = GetFileTime(set, ref data, DevPropKeys.DriverDate),
                Provider = GetString(set, ref data, DevPropKeys.DriverProvider),
                InfName = infPath,
                InfSection = GetString(set, ref data, DevPropKeys.DriverInfSection),
                MatchingDeviceId = GetString(set, ref data, DevPropKeys.MatchingDeviceId),
                Rank = GetUInt32(set, ref data, DevPropKeys.DriverRank),
                Description = GetString(set, ref data, DevPropKeys.DriverDesc),
                IsInbox = infPath is null ? null : !infPath.StartsWith("oem", StringComparison.OrdinalIgnoreCase),
            };
        }

        var classGuid = GetGuid(set, ref data, DevPropKeys.ClassGuid);
        var device = new DeviceInfo
        {
            InstanceId = instanceId,
            FriendlyName = GetString(set, ref data, DevPropKeys.FriendlyName),
            Description = GetString(set, ref data, DevPropKeys.DeviceDesc),
            Manufacturer = GetString(set, ref data, DevPropKeys.Manufacturer),
            ClassName = GetString(set, ref data, DevPropKeys.Class),
            ClassGuid = classGuid,
            Service = GetString(set, ref data, DevPropKeys.Service),
            Enumerator = GetString(set, ref data, DevPropKeys.EnumeratorName),
            LocationInfo = GetString(set, ref data, DevPropKeys.LocationInfo),
            HardwareIds = GetStringList(set, ref data, DevPropKeys.HardwareIds),
            CompatibleIds = GetStringList(set, ref data, DevPropKeys.CompatibleIds),
            IsPresent = GetBool(set, ref data, DevPropKeys.IsPresent) ?? true,
            StatusFlags = GetUInt32(set, ref data, DevPropKeys.DevNodeStatus) ?? 0,
            ProblemCode = GetUInt32(set, ref data, DevPropKeys.ProblemCode) ?? 0,
            NetworkIfType = classGuid == DeviceClassifier.Net && driverKey is not null ? ReadIfType(driverKey) : null,
            Driver = driver,
        };
        device.Category = DeviceClassifier.Classify(device);
        return device;
    }

    private static int? ReadIfType(string driverKey)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + driverKey);
            var v = key?.GetValue("*IfType");
            return v switch
            {
                int i => i,
                string s when int.TryParse(s, out var p) => p,
                _ => null,
            };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return null; }
    }

    private static unsafe string GetInstanceId(IntPtr set, ref SP_DEVINFO_DATA data)
    {
        var buffer = stackalloc char[1024];
        if (!SetupApi.SetupDiGetDeviceInstanceId(set, ref data, buffer, 1024, out var req))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return new string(buffer, 0, Math.Max(0, req - 1));
    }

    private static unsafe byte[]? GetRaw(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key, out uint type)
    {
        var k = key;
        SetupApi.SetupDiGetDeviceProperty(set, ref data, ref k, out type, null, 0, out var size, 0);
        var err = Marshal.GetLastWin32Error();
        if (err != SetupApi.ERROR_INSUFFICIENT_BUFFER || size == 0) return null;
        var buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            if (!SetupApi.SetupDiGetDeviceProperty(set, ref data, ref k, out type, p, size, out _, 0)) return null;
        }
        return buffer;
    }

    private static string? GetString(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var raw = GetRaw(set, ref data, key, out var type);
        if (raw is null || type != DevPropType.String) return null;
        var s = Encoding.Unicode.GetString(raw).TrimEnd('\0');
        return s.Length == 0 ? null : s;
    }

    private static IReadOnlyList<string> GetStringList(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var raw = GetRaw(set, ref data, key, out var type);
        if (raw is null || type != DevPropType.StringList) return [];
        return Encoding.Unicode.GetString(raw).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static uint? GetUInt32(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var raw = GetRaw(set, ref data, key, out var type);
        return raw is { Length: >= 4 } && type == DevPropType.Uint32 ? BitConverter.ToUInt32(raw, 0) : null;
    }

    private static bool? GetBool(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var raw = GetRaw(set, ref data, key, out var type);
        return raw is { Length: >= 1 } && type == DevPropType.Boolean ? raw[0] != 0 : null;
    }

    private static Guid? GetGuid(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var raw = GetRaw(set, ref data, key, out var type);
        return raw is { Length: 16 } && type == DevPropType.Guid ? new Guid(raw) : null;
    }

    private static DateTime? GetFileTime(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var raw = GetRaw(set, ref data, key, out var type);
        if (raw is not { Length: 8 } || type != DevPropType.FileTime) return null;
        var ft = BitConverter.ToInt64(raw, 0);
        return ft <= 0 ? null : DateTime.FromFileTimeUtc(ft).Date;
    }
}
