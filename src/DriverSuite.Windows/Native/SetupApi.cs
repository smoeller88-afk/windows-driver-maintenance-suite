using System.Runtime.InteropServices;

namespace DriverSuite.Windows.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct SP_DEVINFO_DATA
{
    public uint cbSize;
    public Guid ClassGuid;
    public uint DevInst;
    public IntPtr Reserved;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DEVPROPKEY
{
    public Guid fmtid;
    public uint pid;
    public DEVPROPKEY(string guid, uint pid) { fmtid = new Guid(guid); this.pid = pid; }
}

internal static class DevPropKeys
{
    private const string DeviceGuid = "a45c254e-df1c-4efd-8020-67d146a850e0";
    private const string DriverGuid = "a8b865dd-2e3d-4094-ad97-e593a70c75d6";
    private const string StatusGuid = "4340a6c5-93fa-4706-972c-7b648008a5a7";

    public static readonly DEVPROPKEY DeviceDesc = new(DeviceGuid, 2);
    public static readonly DEVPROPKEY HardwareIds = new(DeviceGuid, 3);
    public static readonly DEVPROPKEY CompatibleIds = new(DeviceGuid, 4);
    public static readonly DEVPROPKEY Service = new(DeviceGuid, 6);
    public static readonly DEVPROPKEY Class = new(DeviceGuid, 9);
    public static readonly DEVPROPKEY ClassGuid = new(DeviceGuid, 10);
    public static readonly DEVPROPKEY Driver = new(DeviceGuid, 11);
    public static readonly DEVPROPKEY Manufacturer = new(DeviceGuid, 13);
    public static readonly DEVPROPKEY FriendlyName = new(DeviceGuid, 14);
    public static readonly DEVPROPKEY LocationInfo = new(DeviceGuid, 15);
    public static readonly DEVPROPKEY EnumeratorName = new(DeviceGuid, 24);

    public static readonly DEVPROPKEY DevNodeStatus = new(StatusGuid, 2);
    public static readonly DEVPROPKEY ProblemCode = new(StatusGuid, 3);

    public static readonly DEVPROPKEY IsPresent = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 5);

    public static readonly DEVPROPKEY DriverDate = new(DriverGuid, 2);
    public static readonly DEVPROPKEY DriverVersion = new(DriverGuid, 3);
    public static readonly DEVPROPKEY DriverDesc = new(DriverGuid, 4);
    public static readonly DEVPROPKEY DriverInfPath = new(DriverGuid, 5);
    public static readonly DEVPROPKEY DriverInfSection = new(DriverGuid, 6);
    public static readonly DEVPROPKEY MatchingDeviceId = new(DriverGuid, 8);
    public static readonly DEVPROPKEY DriverProvider = new(DriverGuid, 9);
    public static readonly DEVPROPKEY DriverRank = new(DriverGuid, 14);
}

internal static class DevPropType
{
    public const uint Uint32 = 0x07;
    public const uint Guid = 0x0D;
    public const uint FileTime = 0x10;
    public const uint Boolean = 0x11;
    public const uint String = 0x12;
    public const uint StringList = 0x2012;
}

internal static partial class SetupApi
{
    public const uint DIGCF_PRESENT = 0x2;
    public const uint DIGCF_ALLCLASSES = 0x4;
    public const int ERROR_NO_MORE_ITEMS = 259;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;
    public const int ERROR_NOT_FOUND = 1168;

    public static readonly IntPtr InvalidHandle = new(-1);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA data, char* buffer, int bufferSize, out int requiredSize);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool SetupDiGetDeviceProperty(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key,
        out uint propertyType, byte* buffer, uint bufferSize, out uint requiredSize, uint flags);

    // Kabinettdateien (CAB) entpacken
    public const uint SPFILENOTIFY_FILEINCABINET = 0x11;
    public const uint SPFILENOTIFY_FILEEXTRACTED = 0x13;
    public const uint SPFILENOTIFY_NEEDNEWCABINET = 0x12;
    public const uint FILEOP_SKIP = 2;
    public const uint FILEOP_DOIT = 1;
    public const uint FILEOP_ABORT = 0;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate uint PSP_FILE_CALLBACK(IntPtr context, uint notification, IntPtr param1, IntPtr param2);

    [DllImport("setupapi.dll", EntryPoint = "SetupIterateCabinetW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupIterateCabinet(string cabinetFile, uint reserved, PSP_FILE_CALLBACK msgHandler, IntPtr context);
}
