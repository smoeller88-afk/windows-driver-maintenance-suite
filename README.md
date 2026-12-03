# DriverSuite – PC-Treiber- und Wartungssoftware für Windows 10/11 (64-Bit)

Native Windows-Anwendung zur Hardwareanalyse, Treiberverwaltung, Treibersicherung und -wiederherstellung,
Softwareverwaltung und Windows-Update-Verwaltung – mit eigenständigem USB-Wiederherstellungsstarter.

Entwicklung in fünf Phasen, **alle fünf Phasen umgesetzt**. Die plattformneutrale Logik ist per Unit-Tests
auf Linux abgesichert (133 Tests); die Windows-spezifischen Teile sind kompiliert und müssen auf echter
Hardware abgenommen werden (siehe `docs/TESTANLEITUNG_PHASE1.md` … `PHASE5.md`).

## Funktionen

| Bereich | Inhalt |
|---|---|
| Hardwareerkennung | SetupAPI/WMI: alle Geräteklassen, Hardware-/kompatible IDs, Problemcodes, PC-/BIOS-/Windows-Daten |
| Treiberverwaltung | Quellen Windows Update, Microsoft Update-Katalog, lokale Archive; Signatur-/Integritätsprüfung; Installation über pnputil/WUA mit Sicherung und Wiederherstellungspunkt |
| Neuinstallations-Assistent | Vollsicherung + Netzwerk-Notfallpaket mit SHA-256-Prüfsummen und HTML-Bericht |
| USB-Wiederherstellung | Eigenständiger `Wiederherstellung_Starten.exe`, Abgleich mit aktueller Hardware, Netzwerk zuerst |
| PC Health Check | Geräte-, Treiber- und Systemzustand mit verständlichen Lösungsvorschlägen; Offline-fähig |
| Offline-Modus | Prüfung/Sicherung/Wiederherstellung ohne Internet; Treiberpaket-Import/-Export (geprüftes ZIP) |
| Softwareverwaltung | Installierte Programme + Updates über winget (einzeln/gesammelt) |
| Windows-Updates | WUA-Suche/-Installation, Klassifizierung (Sicherheit/Qualität/Funktion/.NET/Defender/optional); Funktionsupdates nur mit Zustimmung |
| KI-Erklärungen | Optional: verständliche Erklärungen/Lösungsvorschläge über ein lokales Ollama-Modell; strikt lokal, rein beschreibend, nahtlicher Fallback auf feste Texte |
| Oberfläche | Vollständige Navigation inkl. Downloadübersicht, Fortschritt, Historie, Protokolle, Einstellungen |
| Designs | Drei umschaltbare Designs: Windows 11, IT-Administrator, Einfach |
| Kommandozeile | `DriverSuite.Cli.exe` (scan, analyze, install, backup, restore, health, software, winupdate, …) |

## Bauen

Voraussetzung: .NET 10 SDK.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1     # Windows
./build.sh                                               # Linux/macOS (Cross-Build der win-x64-EXEs)
```

Ergebnis in `artifacts\DriverSuite\`: `DriverSuite.exe` (Oberfläche), `DriverSuite.Cli.exe` (Kommandozeile),
`Wiederherstellung_Starten.exe` (USB-Starter) sowie `DriverSuite_Portabel.zip` (portable Variante).

### Installer (MSI)

Auf Windows, nach dem Hauptbuild:

```powershell
installer\build-installer.ps1        # erzeugt artifacts\DriverSuite-Setup.msi (benötigt die WiX-CLI)
```

Das WiX-Toolset unterstützt nur Windows; die Installer-Quelle liegt in `installer\`. Siehe `docs/OFFENE_PUNKTE.md`.

## Dokumentation

- `docs/BEDIENUNGSANLEITUNG.md` – Bedienungsanleitung für Anwender
- `docs/ARCHITEKTUR.md` – Aufbau, Technologieentscheidungen, Sicherheitsregeln
- `docs/TESTANLEITUNG_PHASE1.md` … `PHASE5.md` – Abnahme auf echter Hardware
- `docs/OFFENE_PUNKTE.md` – bekannte Grenzen und offene Punkte
