# Testanleitung Phase 5 (echter Windows-10/11-PC, 64-Bit)

Phase 5 vervollständigt die Oberfläche, bringt die drei umschaltbaren Designs und die auslieferbaren Pakete
(Installer, portable App, USB-Starter). Diese Tests konnten in der Linux-Entwicklungsumgebung **nicht**
ausgeführt werden und müssen auf echter Hardware laufen.

## 1. Vollständige Oberfläche

In der linken Navigation sind alle Bereiche erreichbar: Dashboard, Hardwareübersicht, Treiberverwaltung,
PC Health Check, Software, Windows-Updates, Neuinstallation, USB-Wiederherstellung, Downloads,
Installationsfortschritt, Updatehistorie, Protokolle, Einstellungen.

Prüfen: Jeder Bereich öffnet sich und zeigt echte Inhalte (keine leeren/Platzhalterseiten).

## 2. Drei Designs

**Einstellungen → Design**: nacheinander „Windows11", „Admin" und „Simple" wählen.

Prüfen:
- Das Design wird **sofort als Vorschau** angewandt (Farben, Schrift, Navigation, Karten).
- **Alle Funktionen** bleiben in jedem Design verfügbar und bedienbar.
- Nach „Einstellungen speichern" und Neustart ist das gewählte Design weiterhin aktiv.

## 3. Auslieferbare Pakete

- **Installer**: `DriverSuite-Setup.msi` auf einem Testrechner installieren → Startmenü-Einträge „DriverSuite"
  und „USB-Wiederherstellung" vorhanden; Programm startet; Deinstallation über „Apps & Features" möglich.
  Bauen auf Windows: `installer\build-installer.ps1` (benötigt die WiX-CLI, siehe `docs/ARCHITEKTUR.md`).
- **Portable App**: `DriverSuite_Portabel.zip` entpacken, `DriverSuite.exe` starten → Daten liegen im
  Unterordner `Daten` neben der EXE.
- **USB-Starter**: `Wiederherstellung_Starten.exe` startet eigenständig.

## 4. Gesamttests unter Windows 10 und Windows 11

Besonders zu prüfen (laut Vorgabe):
- **Treibersicherung** (vollständig + Netzwerk-Notfallpaket), siehe `TESTANLEITUNG_PHASE2.md`.
- **USB-Wiederherstellung** nach einer Neuinstallation.
- **Offline-Betrieb** (Offline-Modus, lokales Archiv), siehe `TESTANLEITUNG_PHASE3.md`.
- **Treiberinstallation** aus offiziellen Quellen, siehe `TESTANLEITUNG_PHASE1.md`.

Jeweils auf einem Windows-10- und einem Windows-11-System durchführen.

## Hinweis zum Installer-Build in der Cloud

Das WiX-Toolset unterstützt offiziell nur Windows. In der Linux-Cloud-Umgebung ließ sich die MSI daher nicht
erzeugen (WiX meldet „undefined behavior" auf Nicht-Windows und bricht die Verzeichnisauflösung ab). Die
vollständige Installer-Quelle (`installer\Product.wxs`, `installer\DriverSuite.Installer.wixproj`) und ein
Build-Skript (`installer\build-installer.ps1`) sind enthalten; die MSI wird auf einem Windows-System erzeugt.
