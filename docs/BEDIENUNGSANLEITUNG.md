# DriverSuite – Bedienungsanleitung

DriverSuite ist eine native Windows-Anwendung (Windows 10/11, 64-Bit) zur Hardware- und Treiberanalyse,
Treibersicherung und -wiederherstellung, Softwareverwaltung und Windows-Update-Verwaltung.

## Installation und Start

Es gibt drei Varianten:

- **Installierte Version**: `DriverSuite-Setup.msi` ausführen. Installiert die Programme nach
  „Programme\DriverSuite" und legt Startmenü-Einträge an. Start über **Startmenü → DriverSuite**.
- **Portable Version**: `DriverSuite_Portabel.zip` entpacken und `DriverSuite.exe` starten. Alle Daten
  (Einstellungen, Protokolle, Downloads) liegen im Unterordner `Daten` neben der EXE – ideal für den
  USB-Stick.
- **USB-Wiederherstellung**: `Wiederherstellung_Starten.exe` – läuft eigenständig, auch auf frisch
  installiertem Windows (siehe unten).

Für Installationen und Sicherungen fragt Windows einmal nach Administratorrechten (UAC). Es werden keine
Neustarts erzwungen und keine Windows-/Unternehmenseinstellungen verändert.

## Oberfläche

Die linke Navigation führt zu allen Bereichen. Oben rechts in **Einstellungen** lässt sich das **Design**
umschalten (modernes Windows-11-Design, professionelles IT-Administrator-Design, einfaches Benutzerdesign) –
alle Funktionen sind in jedem Design verfügbar.

### Dashboard
Überblick: fehlende, fehlerhafte, veraltete Treiber und empfohlene/optionale Updates auf einen Blick.

### Hardwareübersicht
Alle erkannten Geräte mit Klasse, Hardware-IDs, installiertem Treiber und Status.

### Treiberverwaltung
Sucht in offiziellen Quellen (Windows Update, Microsoft Update-Katalog, lokale Archive) nach passenden
Treibern. Vor jeder Installation wird der bisherige Treiber gesichert; ein Wiederherstellungspunkt wird
angelegt (sofern der Computerschutz aktiv ist). Nur eindeutig passende Treiber werden vorausgewählt.

### PC Health Check
Prüft Geräte, Treiber und den Windows-Systemzustand (Neustart, Speicher, Dienste, Computerschutz, Festplatte)
und nennt zu jedem Befund verständliche **Lösungsvorschläge**. Funktioniert auch offline. Über diesen Bereich
lassen sich außerdem **Treiberpakete exportieren und importieren** (als geprüftes ZIP-Archiv).

### Software
Zeigt installierte Programme und – über den Windows-Paket-Manager **winget** – verfügbare Updates. Einzelne
oder mehrere Programme können gesammelt aktualisiert werden.

### Windows-Updates
Sucht Windows-Updates über die offizielle Schnittstelle und ordnet sie ein (Sicherheit, Qualität, Funktion,
.NET, Defender, optional). **Funktionsupdates** werden nur nach ausdrücklicher Zustimmung installiert.

### Neuinstallation vorbereiten
Erstellt vor einer Windows-Neuinstallation eine **Treibersicherung** auf einem USB-Stick: entweder eine
vollständige Sicherung oder ein reines **Netzwerk-Notfallpaket** (damit nach der Neuinstallation zuerst wieder
Internet da ist). Die Sicherung enthält Treiberpakete, Hardwareinformationen, Prüfsummen, einen HTML-Bericht
und den eigenständigen Wiederherstellungsstarter.

### USB-Wiederherstellung
Nach einer Neuinstallation den USB-Stick einstecken und `Wiederherstellung_Starten.exe` **direkt vom Stick**
starten. Das Programm findet die Sicherung, gleicht sie mit der aktuellen Hardware ab und spielt die passenden
Treiber ein (Netzwerk zuerst). Beschädigte oder unpassende Pakete werden erkannt und nicht installiert.

### Downloadübersicht
Zeigt die heruntergeladenen Treiberpakete; der Downloadordner lässt sich direkt öffnen.

### Updatehistorie / Protokolle
Alle Installationen und Ereignisse werden protokolliert (Text und JSON) und sind hier einsehbar.

### Einstellungen
Design, Installationsmodus, **Offline-Modus**, Treiberquellen, Sicherung vor Updates, Wiederherstellungspunkt
und lokale Treiberarchive. Außerdem die optionalen **KI-Erklärungen** (siehe unten).

### KI-Erklärungen (lokal, optional)
Die Funktion „KI-Erklärungen" ist optional und standardmäßig ausgeschaltet. Ist sie eingeschaltet, formuliert ein
**lokales Ollama-Modell** die Erklärungen und Lösungsvorschläge (vor allem im PC Health Check und in der
Treiberanalyse) in verständlicher Sprache. Sie arbeitet **strikt lokal**: es werden keine Daten an die Cloud oder
nach außen gesendet, und sie funktioniert auch im Offline-Modus. Das Modell ist **rein beschreibend** – es trifft
keine Installations- oder Systementscheidungen; die Treiberauswahl bleibt vollständig bei der festen, geprüften Logik.

Voraussetzung ist ein lokal installiertes [Ollama](https://ollama.com) mit einem geladenen Modell (z. B.
`ollama pull llama3.1`). In den Einstellungen lassen sich Endpunkt (Standard `http://localhost:11434`, nur lokale
Adressen) und Modellname anpassen und die Verfügbarkeit prüfen. Ist Ollama nicht installiert oder nicht erreichbar,
verwendet die Software **nahtlos die bisherigen festen Erklärtexte** und zeigt den Status
„KI-Erklärungen: lokal verfügbar / nicht verfügbar". In der Kommandozeile: `DriverSuite.Cli.exe ai-status` sowie
`DriverSuite.Cli.exe health --ai`.

## Kommandozeile (DriverSuite.Cli.exe)

Für Automatisierung und Diagnose, z. B.:

```bat
DriverSuite.Cli.exe scan --html bericht.html      rem Hardware auslesen (ohne Änderungen)
DriverSuite.Cli.exe analyze --offline             rem Treiber offline analysieren
DriverSuite.Cli.exe health --html gesundheit.html rem PC Health Check
DriverSuite.Cli.exe backup --dest D:\Backup       rem Treibersicherung (Admin)
DriverSuite.Cli.exe software                       rem installierte Programme + Updates
DriverSuite.Cli.exe winupdate --install --security-only  rem Sicherheitsupdates (Admin)
```

`DriverSuite.Cli.exe --help` zeigt alle Befehle.

## Sicherheit

- Nur offizielle Quellen; nur signierte Treiber; Prüfsummen werden verifiziert.
- Unklare Hardware-Zuordnung ⇒ keine automatische Installation.
- Firmware/BIOS wird erkannt, aber nicht ohne ausdrückliche Zustimmung verändert.
- Keine erzwungenen Neustarts; Unternehmensrichtlinien bleiben unangetastet; alles wird protokolliert.
