using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DriverSuite.Windows.Native;
using DriverSuite.Windows.Platform;

namespace DriverSuite.Windows.Drivers;

/// <summary>Entpackt CAB-Dateien über SetupIterateCabinet (Windows SetupAPI); Fallback: expand.exe.</summary>
[SupportedOSPlatform("windows")]
public static class CabExtractor
{
    // FILE_IN_CABINET_INFO_W: PCWSTR, DWORD FileSize, DWORD Win32Error, WORD DosDate, WORD DosTime, WORD DosAttribs, WCHAR FullTargetName[MAX_PATH]
    private static readonly int FullTargetNameOffset = IntPtr.Size + 4 + 4 + 2 + 2 + 2;
    private const int MaxPath = 260;

    public static async Task<(bool Success, string Message)> ExtractAsync(string cabPath, string destination, CancellationToken ct)
    {
        Directory.CreateDirectory(destination);
        var destFull = Path.GetFullPath(destination);
        string? error = null;
        var count = 0;
        try
        {
            SetupApi.PSP_FILE_CALLBACK cb = (ctx, notification, p1, p2) =>
            {
                if (notification == SetupApi.SPFILENOTIFY_FILEINCABINET)
                {
                    var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p1)) ?? "";
                    var target = Path.GetFullPath(Path.Combine(destFull, name.Replace('/', '\\')));
                    // Schutz vor Pfadmanipulation ("..\" oder absolute Pfade im Archiv)
                    if (!target.StartsWith(destFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || target.Length >= MaxPath)
                    {
                        error ??= $"Ungültiger oder zu langer Pfad im Archiv: {name}";
                        return SetupApi.FILEOP_SKIP;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var chars = (target + "\0").ToCharArray();
                    Marshal.Copy(chars, 0, p1 + FullTargetNameOffset, chars.Length);
                    count++;
                    return SetupApi.FILEOP_DOIT;
                }
                if (notification == SetupApi.SPFILENOTIFY_NEEDNEWCABINET) return 0x0D; // ERROR_INVALID_DATA – mehrteilige CABs nicht unterstützt
                return 0; // NO_ERROR
            };
            var ok = SetupApi.SetupIterateCabinet(cabPath, 0, cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            if (ok && error is null && count > 0) return (true, $"{count} Datei(en) entpackt.");
            if (!ok) error ??= new Win32Exception(Marshal.GetLastWin32Error()).Message;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException) { error = ex.Message; }

        // Fallback mit dem Windows-Bordmittel expand.exe
        var r = await ProcessRunner.RunAsync(ProcessRunner.SystemTool("expand.exe"), ["-F:*", cabPath, destFull], TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
        if (r.ExitCode == 0 && Directory.EnumerateFiles(destFull, "*", SearchOption.AllDirectories).Any())
            return (true, "Mit expand.exe entpackt.");
        return (false, $"CAB konnte nicht entpackt werden: {error ?? r.Output.Trim()}");
    }
}
