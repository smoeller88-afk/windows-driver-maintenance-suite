# DriverSuite – PC-Treiber- und Wartungssoftware für Windows 10/11 (64-Bit)

Native Windows-Anwendung zur Hardwareanalyse, Treiberverwaltung, Treibersicherung und -wiederherstellung.
Entwicklung in fünf Phasen; dieser Stand ist **Phase 1: technische Grundlage und Treiberverwaltung**.

## Stand Phase 1

| Funktion | Status |
|---|---|
| Hardwareerkennung über SetupAPI (alle Geräteklassen, Hardware-/kompatible IDs, Instanz-ID, Problemcodes) | implementiert, Build ok, **auf echter Hardware noch zu testen** |
| PC-/Mainboard-/BIOS-/Windows-Daten über WMI | implementiert, auf echter Hardware zu testen |
| Identifikation unbekannter Geräte (PCI/USB-ID-Datenbank, Vertrauensstufe) | implementiert und getestet (Unit-Tests) |
| Erkennung fehlender, fehlerhafter, veralteter Treiber, empfohlene/optionale Updates | implementiert und getestet (Unit-Tests) |
| INF-Auswertung inkl. Windows-Versions-/Architektur-Abschnitten | implementiert und getestet |
| Quelle Windows Update (WUA) | implementiert, auf echter Hardware zu testen |
| Quelle Microsoft Update-Katalog | Parser mit echten Katalogantworten getestet; Online-Ablauf auf Windows zu testen |
| Quelle lokales Treiberarchiv (offline) | implementiert und getestet |
| Download mit HTTPS-/Host-Allowlist, SHA-256, Wiederaufnahme, Wiederholung, Abbruch | implementiert und getestet |
| Signatur- und Integritätsprüfung (WinVerifyTrust, Katalogmitgliedschaft) | implementiert, auf Windows zu testen |
| Installation über pnputil / Windows Update, Sicherung des alten Treibers, Wiederherstellungspunkt | implementiert, auf Windows zu testen |
| Fortschritt, Abbruch, Protokolle (Text + JSON), Treiberhistorie | implementiert |
| WPF-Oberfläche (Dashboard, Hardware, Treiberverwaltung, Fortschritt, Historie, Protokolle, Einstellungen) | implementiert, Build ok, auf Windows zu testen |
| Kommandozeile `DriverSuite.Cli.exe` (scan, analyze, install, verify, inf) | implementiert |

Herstellerspezifische Kataloge (Dell, HP, Lenovo, NVIDIA, AMD, Intel) sind **noch nicht** angebunden; in Phase 1 werden
deren Treiber nur gefunden, soweit sie über Windows Update bzw. den Microsoft Update-Katalog veröffentlicht sind
(das ist bei den meisten OEM- und Chipherstellern der Fall). Siehe `docs/OFFENE_PUNKTE.md`.

## Bauen

Voraussetzung: .NET 10 SDK. Unter Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Ergebnis in `artifacts\`: `DriverSuite\DriverSuite.exe` (Oberfläche), `DriverSuite\DriverSuite.Cli.exe` (Kommandozeile),
`DriverSuite_Portabel.zip` (portable Variante: Daten liegen neben der EXE). Ein Installer folgt in Phase 5.

## Testen auf einem echten Windows-PC (Abnahme Phase 1)

Siehe `docs/TESTANLEITUNG_PHASE1.md`.

## Dokumentation

- `docs/ARCHITEKTUR.md` – Aufbau, Technologieentscheidungen, Sicherheitsregeln
- `docs/TESTANLEITUNG_PHASE1.md` – Schritte für den Test auf echter Hardware
- `docs/OFFENE_PUNKTE.md` – bekannte Grenzen und offene Punkte
