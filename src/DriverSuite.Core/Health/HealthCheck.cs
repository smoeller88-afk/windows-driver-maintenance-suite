using DriverSuite.Core.Analysis;
using DriverSuite.Core.Hardware;

namespace DriverSuite.Core.Health;

/// <summary>
/// PC Health Check: bewertet Gerätezustand, Treiberlage und Windows-Systemzustand und erzeugt
/// verständliche Befunde mit konkreten Lösungsvorschlägen. Reine Logik, ohne Windows-Aufrufe –
/// alle Rohdaten werden übergeben, daher vollständig per Unit-Test prüfbar.
/// </summary>
public static class HealthCheck
{
    /// <summary>Unter diesem Anteil freien Speichers auf dem Systemlaufwerk gibt es einen Hinweis/Fehler.</summary>
    public const double LowDiskWarnPercent = 15.0;
    public const double LowDiskErrorPercent = 5.0;
    public const long LowDiskErrorBytes = 2L * 1024 * 1024 * 1024; // 2 GiB

    public static HealthReport Evaluate(
        IReadOnlyList<DeviceAnalysis> analyses,
        SystemState? system = null,
        BackupAvailability? backups = null,
        bool offlineMode = false)
    {
        var present = analyses.Where(a => a.Device.IsPresent).ToList();
        var report = new HealthReport
        {
            OfflineMode = offlineMode,
            DeviceCount = analyses.Count,
            PresentDeviceCount = present.Count,
        };

        foreach (var a in present)
            AddDeviceFindings(report, a);

        AddSystemFindings(report, system);
        AddBackupFindings(report, backups ?? BackupAvailability.None);

        // Sortierung: schwerste zuerst, dann nach Kategorie, dann Titel – für einen stabilen Bericht.
        report.Findings.Sort((x, y) =>
        {
            int bySev = ((int)y.Severity).CompareTo((int)x.Severity);
            if (bySev != 0) return bySev;
            int byCat = x.Category.CompareTo(y.Category);
            return byCat != 0 ? byCat : string.CompareOrdinal(x.Title, y.Title);
        });
        return report;
    }

    private static void AddDeviceFindings(HealthReport report, DeviceAnalysis a)
    {
        var dev = a.Device;
        var name = dev.DisplayName;

        switch (a.Status)
        {
            case DriverStatus.Missing:
                report.Findings.Add(new HealthFinding
                {
                    Category = HealthCategory.MissingDriver,
                    Severity = ProblemSeverity.Error,
                    Title = $"Treiber fehlt: {name}",
                    Subject = name,
                    Description = "Für dieses Gerät ist kein Treiber installiert, deshalb funktioniert es nicht.",
                    Suggestions = MissingSuggestions(a),
                });
                break;

            case DriverStatus.Faulty:
                report.Findings.Add(new HealthFinding
                {
                    Category = HealthCategory.FaultyDevice,
                    Severity = ProblemSeverity.Error,
                    Title = $"Gerät meldet einen Fehler: {name}",
                    Subject = name,
                    Description = DeviceProblemCodes.Describe(dev.ProblemCode),
                    Suggestions = FaultySuggestions(a),
                });
                break;

            case DriverStatus.Outdated:
                report.Findings.Add(new HealthFinding
                {
                    Category = HealthCategory.OutdatedDriver,
                    Severity = ProblemSeverity.Warning,
                    Title = $"Treiber veraltet: {name}",
                    Subject = name,
                    Description = "Ein deutlich neuerer, passender Treiber ist verfügbar.",
                    Suggestions = UpdateSuggestions(a, report.OfflineMode),
                });
                break;

            case DriverStatus.UpdateRecommended:
                report.Findings.Add(new HealthFinding
                {
                    Category = HealthCategory.OutdatedDriver,
                    Severity = ProblemSeverity.Info,
                    Title = $"Treiber-Update empfohlen: {name}",
                    Subject = name,
                    Description = "Ein neuerer, mindestens ebenso gut passender Treiber ist verfügbar.",
                    Suggestions = UpdateSuggestions(a, report.OfflineMode),
                });
                break;

            case DriverStatus.Uncertain:
                report.Findings.Add(new HealthFinding
                {
                    Category = HealthCategory.UnknownDevice,
                    Severity = ProblemSeverity.Warning,
                    Title = $"Unbekanntes Gerät: {name}",
                    Subject = name,
                    Description = "Das Gerät konnte nicht sicher identifiziert werden, daher wird kein Treiber automatisch zugeordnet.",
                    Suggestions =
                    [
                        "Hardware-IDs prüfen und beim Gerätehersteller nachsehen.",
                        "Gerät nur bewusst und mit passendem Herstellertreiber einrichten – keine automatische Installation.",
                    ],
                });
                break;
        }

        // Signaturhinweis unabhängig vom Status: nicht signierter installierter Treiber.
        if (dev.ProblemCode == DeviceProblemCodes.UnsignedDriver)
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.DriverSignature,
                Severity = ProblemSeverity.Error,
                Title = $"Treibersignatur nicht prüfbar: {name}",
                Subject = name,
                Description = "Die digitale Signatur des Treibers kann nicht überprüft werden.",
                Suggestions =
                [
                    "Nur signierte Originaltreiber des Herstellers verwenden.",
                    "Treiber neu installieren; keine Signaturprüfung abschalten.",
                ],
            });
    }

    private static List<string> MissingSuggestions(DeviceAnalysis a)
    {
        var list = new List<string>();
        if (a.Recommended is not null)
            list.Add("Passenden Treiber aus einer gefundenen Quelle installieren (im Programm vorausgewählt).");
        list.Add("Falls vorhanden: Treiber aus einer Sicherung oder dem lokalen Archiv einspielen (auch offline möglich).");
        if (a.Recommended is null)
            list.Add("Keine automatische Zuordnung – Treiber bewusst beim Gerätehersteller suchen.");
        return list;
    }

    private static List<string> FaultySuggestions(DeviceAnalysis a)
    {
        var list = new List<string>();
        if (DeviceProblemCodes.IsDriverRelated(a.Device.ProblemCode))
        {
            list.Add("Gesicherten Originaltreiber erneut einspielen oder passenden Treiber neu installieren.");
            list.Add("Nach der Installation prüfen, ob das Gerät wieder fehlerfrei startet.");
        }
        if (a.Device.ProblemCode == DeviceProblemCodes.Disabled || a.Device.ProblemCode == DeviceProblemCodes.HardwareDisabled)
            list.Add("Gerät ist deaktiviert – im Geräte-Manager bzw. BIOS/UEFI wieder aktivieren.");
        if (a.Device.ProblemCode == DeviceProblemCodes.NeedRestart)
            list.Add("Computer neu starten, damit die Änderung wirksam wird.");
        if (list.Count == 0)
            list.Add("Gerät prüfen; bei fortbestehendem Fehler Herstellerunterstützung hinzuziehen.");
        return list;
    }

    private static List<string> UpdateSuggestions(DeviceAnalysis a, bool offline)
    {
        // Konsistent zur Analyse: ist eine automatische Installation blockiert (z. B. unsichere
        // Hardwarezuordnung oder nur optionales Update), nicht zur direkten Installation raten,
        // sondern den Grund nennen und eine bewusste manuelle Prüfung empfehlen.
        if (!a.AutoInstallAllowed && a.AutoInstallBlockedReason is { Length: > 0 } reason)
            return
            [
                "Dieses Update wird nicht automatisch installiert: " + reason,
                "Vor einer manuellen Installation die Hardwarezuordnung prüfen und möglichst den passenden Originaltreiber des Geräteherstellers verwenden.",
                "Vor jeder Treiberänderung wird der bisherige Treiber automatisch gesichert – ein Rückgängigmachen bleibt möglich.",
            ];

        var list = new List<string>();
        if (offline)
            list.Add("Offline-Modus aktiv: Update aus dem lokalen Archiv oder einer Sicherung einspielen.");
        else
            list.Add("Empfohlenen Treiber aus einer offiziellen Quelle (Windows Update / Microsoft Update-Katalog) installieren.");
        list.Add("Vor dem Update wird der bisherige Treiber automatisch gesichert – ein Rückgängigmachen bleibt möglich.");
        return list;
    }

    private static void AddSystemFindings(HealthReport report, SystemState? s)
    {
        if (s is null) return;

        if (s.RebootPending == true)
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.SystemState,
                Severity = ProblemSeverity.Warning,
                Title = "Neustart ausstehend",
                Description = "Es sind Änderungen vorgemerkt, die erst nach einem Neustart vollständig wirksam werden.",
                Suggestions = ["Computer bei nächster Gelegenheit neu starten.", "Vor weiteren Installationen neu starten, um Konflikte zu vermeiden."],
            });

        if (s.SystemDriveFreeBytes is { } free && s.SystemDriveTotalBytes is { })
        {
            var pct = s.SystemDriveFreePercent ?? 100;
            if (pct <= LowDiskErrorPercent || free <= LowDiskErrorBytes)
                report.Findings.Add(DiskFinding(ProblemSeverity.Error, free, pct,
                    "Der freie Speicher auf dem Systemlaufwerk ist sehr knapp. Updates und Sicherungen können fehlschlagen."));
            else if (pct <= LowDiskWarnPercent)
                report.Findings.Add(DiskFinding(ProblemSeverity.Warning, free, pct,
                    "Der freie Speicher auf dem Systemlaufwerk wird knapp."));
        }

        if (s.WindowsUpdateServiceAvailable == false)
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.SystemState,
                Severity = ProblemSeverity.Warning,
                Title = "Windows-Update-Dienst nicht verfügbar",
                Description = "Der Windows-Update-Dienst ist deaktiviert oder nicht startbar, daher sind Online-Treiberquellen nicht nutzbar.",
                Suggestions = ["Dienst „Windows Update“ (wuauserv) auf Starttyp „Manuell“ oder „Automatisch“ setzen.", "Alternativ Treiber offline aus einer Sicherung/Archiv einspielen."],
            });

        if (s.DeviceInstallServiceAvailable == false)
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.SystemState,
                Severity = ProblemSeverity.Warning,
                Title = "Geräteinstallationsdienst nicht verfügbar",
                Description = "Der für die Treiberinstallation benötigte Dienst ist nicht startbar.",
                Suggestions = ["Dienst „Geräteinstallation“ / „Plug & Play“ aktivieren.", "Computer neu starten und erneut prüfen."],
            });

        if (s.SystemProtectionEnabled == false)
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.SystemState,
                Severity = ProblemSeverity.Info,
                Title = "Computerschutz ausgeschaltet",
                Description = "Die Systemwiederherstellung ist für das Systemlaufwerk deaktiviert, daher können vor Änderungen keine Wiederherstellungspunkte angelegt werden.",
                Suggestions = ["Computerschutz für das Laufwerk C: einschalten, um Wiederherstellungspunkte zu ermöglichen."],
            });

        if (s.DiskHealthWarning == true)
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.SystemState,
                Severity = ProblemSeverity.Error,
                Title = "Festplatte meldet einen Zustandswarnhinweis (SMART)",
                Description = "Mindestens eine Festplatte meldet über SMART einen Vor- oder Fehlerzustand. Datenverlust ist möglich.",
                Suggestions = ["Wichtige Daten sofort sichern.", "Datenträgerzustand mit einem Herstellertool prüfen und das Laufwerk ggf. tauschen."],
            });
    }

    private static HealthFinding DiskFinding(ProblemSeverity sev, long freeBytes, double pct, string desc) => new()
    {
        Category = HealthCategory.DiskSpace,
        Severity = sev,
        Title = "Wenig freier Speicher auf dem Systemlaufwerk",
        Description = $"{desc} Frei: {freeBytes / (1024.0 * 1024 * 1024):0.0} GB ({pct:0}%).",
        Suggestions = ["Datenträgerbereinigung ausführen und nicht benötigte Dateien entfernen.", "Downloads/Sicherungen auf ein anderes Laufwerk auslagern."],
    };

    private static void AddBackupFindings(HealthReport report, BackupAvailability b)
    {
        if (!b.Any)
        {
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.Backup,
                Severity = ProblemSeverity.Info,
                Title = "Keine Treibersicherung gefunden",
                Description = "Es wurde keine Treibersicherung gefunden. Ohne Sicherung lässt sich nach einer Neuinstallation nicht offline wiederherstellen.",
                Suggestions = ["Eine vollständige Treibersicherung anlegen.", "Mindestens ein Netzwerk-Notfallpaket auf einen USB-Stick sichern."],
            });
            return;
        }

        if (b.DamagedCount > 0)
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.Backup,
                Severity = ProblemSeverity.Warning,
                Title = "Beschädigte Treibersicherung gefunden",
                Description = $"{b.DamagedCount} von {b.BackupCount} gefundenen Sicherungen sind unvollständig oder verändert (Prüfsumme stimmt nicht).",
                Suggestions = ["Betroffene Sicherung neu erstellen.", "Nur unversehrte Sicherungen zur Wiederherstellung verwenden."],
            });

        if (!b.HasNetworkEmergency)
            report.Findings.Add(new HealthFinding
            {
                Category = HealthCategory.Backup,
                Severity = ProblemSeverity.Info,
                Title = "Kein Netzwerk-Notfallpaket vorhanden",
                Description = "Es gibt eine Sicherung, aber kein reines Netzwerk-Notfallpaket. Nach einer Neuinstallation ist dann ggf. zuerst kein Internet verfügbar.",
                Suggestions = ["Ein Netzwerk-Notfallpaket (nur LAN/WLAN-Treiber) zusätzlich sichern."],
            });
    }
}
