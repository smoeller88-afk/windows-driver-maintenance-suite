namespace DriverSuite.Core.Health;

/// <summary>
/// Plattformneutrale Momentaufnahme des Windows-Systemzustands. Die Windows-Schicht füllt die Felder;
/// alles ist bewusst nullbar (<c>null</c> = „nicht ermittelbar"), damit aus unbekannten Werten keine
/// Falschbefunde entstehen. Die Bewertung findet in <see cref="HealthCheck"/> statt und ist damit
/// ohne Windows testbar.
/// </summary>
public sealed class SystemState
{
    /// <summary>Steht ein Neustart aus (ausstehende Treiber-/Update-Installation)?</summary>
    public bool? RebootPending { get; init; }

    /// <summary>Freier Speicher auf dem Systemlaufwerk in Bytes.</summary>
    public long? SystemDriveFreeBytes { get; init; }
    /// <summary>Gesamtgröße des Systemlaufwerks in Bytes.</summary>
    public long? SystemDriveTotalBytes { get; init; }

    /// <summary>Läuft der Windows-Update-Dienst (wuauserv) bzw. ist er startbar (nicht deaktiviert)?</summary>
    public bool? WindowsUpdateServiceAvailable { get; init; }
    /// <summary>Läuft der Dienst „Plug &amp; Play" / Geräteinstallationsdienst?</summary>
    public bool? DeviceInstallServiceAvailable { get; init; }

    /// <summary>Ist der Computerschutz (Systemwiederherstellung) auf dem Systemlaufwerk aktiv?</summary>
    public bool? SystemProtectionEnabled { get; init; }
    /// <summary>Zeitpunkt des jüngsten Wiederherstellungspunkts, falls bekannt.</summary>
    public DateTime? LastRestorePoint { get; init; }

    /// <summary>Meldet SMART für mindestens eine Festplatte einen Fehler/Vorfehler?</summary>
    public bool? DiskHealthWarning { get; init; }

    /// <summary>Ist eine Internetverbindung vorhanden? (Für den Offline-Modus-Hinweis.)</summary>
    public bool? InternetAvailable { get; init; }

    public double? SystemDriveFreePercent =>
        SystemDriveFreeBytes is { } f && SystemDriveTotalBytes is { } t && t > 0 ? 100.0 * f / t : null;
}

/// <summary>Ergebnis der Suche nach vorhandenen Treibersicherungen (für den Offline-Gesundheitscheck).</summary>
public sealed class BackupAvailability
{
    public int BackupCount { get; init; }
    public int IntactCount { get; init; }
    public int DamagedCount { get; init; }
    public DateTime? NewestBackup { get; init; }
    public bool HasNetworkEmergency { get; init; }
    public List<string> Locations { get; init; } = [];

    public bool Any => BackupCount > 0;
    public static BackupAvailability None => new();
}
