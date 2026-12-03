# Architektur und Technologieentscheidungen

## Technologie

| Entscheidung | Begründung |
|---|---|
| **C# / .NET 10 (LTS)** | Langzeit-Support bis Nov. 2028, direkter Zugriff auf Win32 (P/Invoke), COM (Windows Update Agent) und WMI. |
| **WPF** statt WinUI 3 | WPF läuft ohne zusätzliches Windows App SDK/MSIX auf jedem Windows 10/11 und lässt sich als **eine eigenständige EXE** veröffentlichen. Das ist für den USB-Wiederherstellungsstarter (Phase 2) zwingend und vereinfacht auch die portable Hauptanwendung. |
| **Eigenständige Single-File-EXE (win-x64)** | Keine installierte .NET-Laufzeit nötig – funktioniert auch auf einem frisch installierten Windows. |
| **Windows-Bordmittel statt Fremdwerkzeuge** | SetupAPI/CfgMgr32 (Geräte), WMI/CIM (Systemdaten), WinVerifyTrust/CryptCATAdmin (Signaturen), `pnputil.exe` (Installation/Export), Windows Update Agent API (Windows Update). |

## Projekte

```
src/
  DriverSuite.Core      plattformneutral, unter Linux und Windows getestet
    Hardware/           Hardware-ID-Parser, Geräteklassifizierung, Problemcodes (CM_PROB_*)
    Identification/     pci.ids/usb.ids-Datenbank, Geräteidentifikation, Herstellerverzeichnis (offizielle Domains)
    Inf/                INF-Parser inkl. Plattformerweiterungen (NTamd64.10.0...19041), Strings, Fortsetzungszeilen
    Matching/           Treiberkandidaten, Rangberechnung wie Windows (Hardware-ID vor kompatibler ID)
    Analysis/           Treiberanalyse und Sicherheitsregeln für automatische Installation
    Sources/            Quellen-Schnittstelle, Microsoft Update-Katalog, lokale Treiberarchive
    Download/           Download mit Allowlist, HTTPS-Pflicht, Prüfsumme, Wiederaufnahme, Wiederholung
    Install/            Installationsauftrag (serialisierbar), Paketbestätigung, pnputil-Rückgabecodes
    Logging/ History/   Text- und JSON-Protokolle, Treiberhistorie (JSON-Lines)
    Settings/ Reports/  Einstellungen, portabler Modus, JSON-/HTML-Berichte
  DriverSuite.Windows   Windows-Anbindung (nur Windows)
    Hardware/           SetupApiDeviceEnumerator (DEVPKEY_Device_*, DEVPKEY_Device_Driver*)
    Platform/           WMI-Systeminfo, Prozessstart mit Zeitlimit, Wiederherstellungspunkt
    Security/           SignatureVerifier: Authenticode, Katalogsignatur, Katalog-Mitgliedschaft jeder Paketdatei
    Sources/            WindowsUpdateDriverSource (WUA-COM)
    Drivers/            pnputil, CAB-Entpacken (SetupIterateCabinet), WU-Installation, Installationsablauf
    Elevation/          erhöhter Hilfsprozess (UAC "runas") mit Named-Pipe-Fortschritt
    DriverUpdateService Ablaufsteuerung für Oberfläche und Kommandozeile
  DriverSuite.App       WPF-Oberfläche (MVVM)
  DriverSuite.Cli       Kommandozeile für Diagnose und Abnahmetests
tests/
  DriverSuite.Core.Tests
```

Geplante weitere Projekte (eigene Phasen): `DriverSuite.Recovery` (Wiederherstellung_Starten.exe, Phase 2, bewusst
ohne Abhängigkeit zur WPF-Hauptanwendung, nur zu Core/Windows), Software- und Windows-Update-Module (Phase 4).

## Ablauf einer Treiberaktualisierung

1. **Erkennung** – SetupAPI liefert alle Geräteknoten mit Hardware-/kompatiblen IDs, Problemcode, installiertem Treiber
   (Version, Datum, Anbieter, INF, zugeordnete ID, Rang). WMI liefert PC-, Mainboard-, BIOS- und Windows-Daten.
2. **Quellen** – Windows Update (vom System für diesen PC ausgewählt, Microsoft-signiert), Microsoft Update-Katalog
   (Suche nach Hardware-ID), lokale Archive (INF-Abgleich). Ohne Internet werden Online-Quellen übersprungen, nicht abgewartet.
3. **Analyse** – Rangfolge wie Windows: spezifischste ID → neuestes Datum → höchste Version. Kein Downgrade.
   Generischer Treiber ersetzt nie automatisch einen genauer passenden OEM-Treiber (SUBSYS).
4. **Vorbereitung** – Katalog-Download nur von offiziellen Microsoft-Hosts, nur HTTPS, SHA-256 aus dem Katalog muss
   stimmen; danach Authenticode-Prüfung der CAB, Entpacken, Bestätigung über die INF (Hardware-ID + Plattformerweiterung),
   Katalogsignatur und Mitgliedschaft jeder Paketdatei im Katalog.
5. **Installation** – im erhöhten Hilfsprozess: Signatur erneut prüfen, alten Treiber per `pnputil /export-driver` sichern,
   `pnputil /add-driver … /install`, Gerät neu einlesen, Historie schreiben. Kein Neustart, nur Hinweis.

## Sicherheitsregeln (fest im Code)

| Regel | Umsetzung |
|---|---|
| Keine unsignierten/manipulierten Treiber | `SignatureVerifier.VerifyDriverPackage` + Windows-eigene Prüfung durch pnputil; Kandidaten mit ungültiger Signatur werden verworfen |
| Keine dubiosen Quellen | `DownloadPolicy`: nur HTTPS, nur Hosts aus `VendorRegistry`, Weiterleitungen werden geprüft, Prüfsumme Pflicht |
| Unklare Zuordnung → keine Automatik | `DriverAnalyzer.EvaluateAutoInstall`, `PackageConfirmer` |
| Firmware/BIOS nur mit Zustimmung | Firmware-Kandidaten werden markiert und in Phase 1 gar nicht installiert |
| Keine UAC-Umgehung | Manifest `asInvoker`; privilegierte Schritte über regulären UAC-Dialog (`runas`), einmal pro Auftrag |
| Keine Neustarts | Es gibt keinen Code, der neu startet; Neustartbedarf wird angezeigt und protokolliert |
| Richtlinien respektieren | WUA mit Standard-Serverauswahl (Windows Update bzw. WSUS laut Richtlinie); keine Änderung von Einstellungen; Computerschutz wird nicht aktiviert |
| Alles protokollieren | `AppLog` (Text + JSON) und `DriverHistoryStore` |

## Auslieferung und Installer (Phase 5)

- **Designs**: drei umschaltbare ResourceDictionaries unter `src/DriverSuite.App/Themes/` (Windows11, Admin, Simple);
  `ThemeManager` tauscht zur Laufzeit das erste zusammengeführte Wörterbuch; Oberfläche nutzt `DynamicResource`.
- **Portable App + USB-Starter**: werden direkt von `build.ps1`/`build.sh` erzeugt (`artifacts/DriverSuite`,
  `DriverSuite_Portabel.zip`).
- **MSI-Installer**: WiX-Toolset v5 unter `installer/` (`Product.wxs`, `DriverSuite.Installer.wixproj`).
  Einmalig die CLI installieren: `dotnet tool install --global wix --version 5.0.2`. Bauen auf Windows:
  `installer\build-installer.ps1`. WiX unterstützt offiziell nur Windows – in der Linux-Cloud ist der MSI-Build
  nicht möglich (siehe `docs/OFFENE_PUNKTE.md`).
