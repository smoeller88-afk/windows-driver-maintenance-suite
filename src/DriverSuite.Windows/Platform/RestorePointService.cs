using System.Management;
using System.Runtime.Versioning;

namespace DriverSuite.Windows.Platform;

/// <summary>
/// Erstellt einen Systemwiederherstellungspunkt (WMI SystemRestore.CreateRestorePoint).
/// Ändert KEINE Einstellungen: Ist der Computerschutz deaktiviert, wird das nur gemeldet.
/// Hinweis: Windows erstellt standardmäßig höchstens einen Punkt pro 24 Stunden.
/// </summary>
[SupportedOSPlatform("windows")]
public static class RestorePointService
{
    private const int DeviceDriverInstall = 10;
    private const int BeginSystemChange = 100;

    public static (bool Success, string Message) Create(string description)
    {
        try
        {
            using var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null);
            using var inParams = cls.GetMethodParameters("CreateRestorePoint");
            inParams["Description"] = description;
            inParams["RestorePointType"] = DeviceDriverInstall;
            inParams["EventType"] = BeginSystemChange;
            using var result = cls.InvokeMethod("CreateRestorePoint", inParams, null);
            var rv = Convert.ToUInt32(result?["ReturnValue"] ?? 1u);
            return rv == 0
                ? (true, "Wiederherstellungspunkt angefordert. (Windows legt höchstens einen Punkt pro 24 Stunden an.)")
                : (false, rv == 0x80070422 || rv == 1058
                    ? "Der Computerschutz ist deaktiviert. Es wurde kein Wiederherstellungspunkt erstellt; die Einstellung wurde nicht verändert."
                    : $"Wiederherstellungspunkt konnte nicht erstellt werden (Rückgabewert {rv}).");
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or global::System.Runtime.InteropServices.COMException)
        {
            return (false, "Wiederherstellungspunkt nicht möglich: " + ex.Message);
        }
    }
}
