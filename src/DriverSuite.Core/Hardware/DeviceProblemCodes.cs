namespace DriverSuite.Core.Hardware;

public enum ProblemSeverity { None, Info, Warning, Error }

/// <summary>
/// Geräte-Manager-Problemcodes (CM_PROB_* aus cfg.h) mit verstaendlicher Beschreibung.
/// Quelle der Codes: Microsoft-Dokumentation "Device Manager error messages".
/// </summary>
public static class DeviceProblemCodes
{
    public const uint NotConfigured = 1;
    public const uint FailedStart = 10;
    public const uint Disabled = 22;
    public const uint FailedInstall = 28;
    public const uint HardwareDisabled = 29;
    public const uint FailedAdd = 31;
    public const uint DriverFailedLoad = 39;
    public const uint DeviceNotThere = 24;
    public const uint DriverFailedPriorUnload = 38;
    public const uint FailedPostStart = 43;
    public const uint UnsignedDriver = 52;
    public const uint Reinstall = 18;
    public const uint NeedRestart = 14;
    public const uint Phantom = 45;

    private static readonly Dictionary<uint, (string Text, ProblemSeverity Severity, bool DriverRelated)> Map = new()
    {
        [1] = ("Das Gerät ist nicht richtig konfiguriert.", ProblemSeverity.Error, true),
        [3] = ("Der Treiber ist möglicherweise beschädigt oder es fehlt Arbeitsspeicher.", ProblemSeverity.Error, true),
        [9] = ("Windows kann das Gerät nicht identifizieren (ungültige Hardware-ID).", ProblemSeverity.Error, false),
        [10] = ("Das Gerät kann nicht gestartet werden.", ProblemSeverity.Error, true),
        [12] = ("Es sind nicht genügend freie Ressourcen vorhanden.", ProblemSeverity.Error, false),
        [14] = ("Das Gerät benötigt einen Neustart.", ProblemSeverity.Warning, false),
        [16] = ("Windows kann nicht alle Ressourcen des Geräts identifizieren.", ProblemSeverity.Warning, false),
        [18] = ("Die Treiber für dieses Gerät müssen neu installiert werden.", ProblemSeverity.Error, true),
        [19] = ("Die Konfigurationsdaten in der Registrierung sind unvollständig oder beschädigt.", ProblemSeverity.Error, true),
        [21] = ("Windows entfernt dieses Gerät.", ProblemSeverity.Info, false),
        [22] = ("Das Gerät ist deaktiviert.", ProblemSeverity.Info, false),
        [24] = ("Das Gerät ist nicht vorhanden oder funktioniert nicht richtig.", ProblemSeverity.Warning, false),
        [28] = ("Die Treiber für dieses Gerät sind nicht installiert.", ProblemSeverity.Error, true),
        [29] = ("Das Gerät ist in der Firmware (BIOS/UEFI) deaktiviert.", ProblemSeverity.Info, false),
        [31] = ("Windows kann die Treiber für dieses Gerät nicht laden.", ProblemSeverity.Error, true),
        [32] = ("Ein für das Gerät benötigter Dienst ist deaktiviert.", ProblemSeverity.Warning, true),
        [33] = ("Windows kann die benötigten Ressourcen nicht bestimmen.", ProblemSeverity.Error, false),
        [34] = ("Windows kann die Einstellungen des Geräts nicht bestimmen.", ProblemSeverity.Error, false),
        [35] = ("Der Firmware fehlen Informationen zur Konfiguration des Geräts.", ProblemSeverity.Error, false),
        [36] = ("Das Gerät fordert einen PCI-Interrupt an, der als ISA konfiguriert ist.", ProblemSeverity.Error, false),
        [37] = ("Der Gerätetreiber konnte nicht initialisiert werden.", ProblemSeverity.Error, true),
        [38] = ("Eine vorherige Instanz des Treibers ist noch geladen.", ProblemSeverity.Warning, true),
        [39] = ("Der Treiber ist beschädigt oder fehlt.", ProblemSeverity.Error, true),
        [40] = ("Der Dienstschlüssel in der Registrierung fehlt oder ist fehlerhaft.", ProblemSeverity.Error, true),
        [41] = ("Der Treiber wurde geladen, das Gerät wurde aber nicht gefunden.", ProblemSeverity.Error, true),
        [42] = ("Ein doppeltes Gerät wurde erkannt.", ProblemSeverity.Error, false),
        [43] = ("Windows hat das Gerät angehalten, da es Probleme gemeldet hat.", ProblemSeverity.Error, true),
        [44] = ("Eine Anwendung oder ein Dienst hat das Gerät heruntergefahren.", ProblemSeverity.Warning, false),
        [45] = ("Das Gerät ist derzeit nicht angeschlossen.", ProblemSeverity.None, false),
        [46] = ("Windows wird gerade heruntergefahren.", ProblemSeverity.Info, false),
        [47] = ("Das Gerät wurde für das sichere Entfernen vorbereitet.", ProblemSeverity.Info, false),
        [48] = ("Der Treiber wurde wegen bekannter Probleme blockiert.", ProblemSeverity.Error, true),
        [49] = ("Die Systemstruktur der Registrierung ist zu groß.", ProblemSeverity.Error, false),
        [50] = ("Windows kann nicht alle Geräteeigenschaften anwenden.", ProblemSeverity.Warning, true),
        [51] = ("Das Gerät wartet auf ein anderes Gerät.", ProblemSeverity.Info, false),
        [52] = ("Die digitale Signatur des Treibers kann nicht überprüft werden.", ProblemSeverity.Error, true),
        [53] = ("Das Gerät ist für den Kernel-Debugger reserviert.", ProblemSeverity.Info, false),
        [54] = ("Das Gerät ist ausgefallen und wird zurückgesetzt.", ProblemSeverity.Warning, false),
        [56] = ("Windows konfiguriert das Gerät noch.", ProblemSeverity.Info, false),
    };

    public static string Describe(uint code) =>
        code == 0 ? "Das Gerät funktioniert ordnungsgemäß."
        : Map.TryGetValue(code, out var e) ? $"{e.Text} (Code {code})"
        : $"Unbekannter Geräteproblemcode {code}.";

    public static ProblemSeverity Severity(uint code) =>
        code == 0 ? ProblemSeverity.None : Map.TryGetValue(code, out var e) ? e.Severity : ProblemSeverity.Warning;

    /// <summary>Kann das Problem typischerweise durch einen (anderen) Treiber behoben werden?</summary>
    public static bool IsDriverRelated(uint code) => Map.TryGetValue(code, out var e) && e.DriverRelated;
}
