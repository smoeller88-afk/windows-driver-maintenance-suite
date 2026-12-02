using DriverSuite.Core.History;
using DriverSuite.Core.Matching;

namespace DriverSuite.Core.Install;

/// <summary>Eine einzelne Installationsaufgabe (serialisierbar, wird an den erhöhten Prozess übergeben).</summary>
public sealed class InstallTask
{
    public required string TaskId { get; init; }
    public required string DeviceInstanceId { get; init; }
    public required string DeviceName { get; init; }
    public required DriverSourceKind Source { get; init; }
    public required string Title { get; init; }
    public string? Version { get; init; }
    public DateTime? Date { get; init; }
    public string? Provider { get; init; }
    public string? MatchedId { get; init; }
    /// <summary>Für INF-Pakete: Pfad zur geprüften INF-Datei.</summary>
    public string? InfPath { get; init; }
    /// <summary>Für Windows Update: Update-ID (WUA).</summary>
    public string? UpdateId { get; init; }
    public string? OldVersion { get; init; }
    public DateTime? OldDate { get; init; }
    public string? OldInf { get; init; }
    public bool BackupCurrentDriver { get; init; } = true;
}

public sealed class InstallJob
{
    public required string JobId { get; init; }
    public List<InstallTask> Tasks { get; init; } = [];
    public bool CreateRestorePoint { get; init; }
    public string? BackupFolder { get; init; }
    public string? LogFolder { get; init; }
    public string? HistoryFile { get; init; }
}

public sealed class InstallTaskResult
{
    public required string TaskId { get; init; }
    public InstallOutcome Outcome { get; set; }
    public int? ExitCode { get; set; }
    public string? Message { get; set; }
    public bool RebootRequired { get; set; }
    public string? PublishedInf { get; set; }
    public string? BackupPath { get; set; }
    public string? NewVersionAfterInstall { get; set; }
}

public sealed class InstallJobResult
{
    public required string JobId { get; init; }
    public List<InstallTaskResult> Results { get; init; } = [];
    public bool RestorePointCreated { get; set; }
    public string? RestorePointMessage { get; set; }
    public bool AnyRebootRequired => Results.Any(r => r.RebootRequired);
    public string? FatalError { get; set; }
}

/// <summary>Fortschrittsmeldung des Installationsprozesses (wird über die Pipe übertragen).</summary>
public sealed record InstallProgressMessage(string? TaskId, string Stage, string Text, double? Fraction);

/// <summary>Auswertung der Rückgabewerte von pnputil.exe (Win32-Fehlercodes).</summary>
public static class PnpUtilExitCodes
{
    public const int Success = 0;
    public const int ErrorNoMoreItems = 259;           // kein passendes / neueres Gerät
    public const int SuccessRebootRequired = 3010;     // ERROR_SUCCESS_REBOOT_REQUIRED
    public const int SuccessRebootInitiated = 1641;
    public const int AccessDenied = 5;
    public const int FileNotFound = 2;
    public const int ErrorInvalidParameter = 87;
    public const int NoCatalogForFile = unchecked((int)0x800B0100); // TRUST_E_NOSIGNATURE
    public const int ErrorAuthenticodeUntrusted = unchecked((int)0xE0000242);
    public const int ErrorNoDriverSelected = unchecked((int)0xE0000203);

    public static (InstallOutcome Outcome, bool Reboot, string Text) Interpret(int exitCode) => exitCode switch
    {
        Success => (InstallOutcome.Success, false, "Treiber erfolgreich installiert."),
        SuccessRebootRequired or SuccessRebootInitiated => (InstallOutcome.SuccessRebootRequired, true, "Treiber installiert. Ein Neustart ist erforderlich, damit er aktiv wird."),
        ErrorNoMoreItems => (InstallOutcome.NotApplicable, false, "Treiber wurde dem Treiberspeicher hinzugefügt, aber Windows hat ihn für kein Gerät als besser bewertet (bereits aktuell oder nicht zutreffend)."),
        AccessDenied => (InstallOutcome.Failed, false, "Zugriff verweigert – Administratorrechte erforderlich."),
        FileNotFound => (InstallOutcome.Failed, false, "Treiberdatei nicht gefunden."),
        NoCatalogForFile or ErrorAuthenticodeUntrusted => (InstallOutcome.Failed, false, "Die Treibersignatur ist ungültig oder nicht vertrauenswürdig. Installation abgelehnt."),
        ErrorNoDriverSelected => (InstallOutcome.Failed, false, "Kein passender Treiber im Paket für dieses Gerät."),
        _ => (InstallOutcome.Failed, false, $"Installation fehlgeschlagen (Fehlercode {exitCode}, 0x{exitCode:X8})."),
    };
}
