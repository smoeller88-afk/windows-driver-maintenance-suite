# Offene Punkte und bekannte Grenzen (Stand Phase 5)

## Nicht in der Entwicklungsumgebung testbar
- Alle Windows-spezifischen Teile (SetupAPI, WMI, WinVerifyTrust, pnputil inkl. `/export-driver`, Windows Update Agent,
  UAC-Hilfsprozess, WPF-Oberfläche inkl. der drei Designs, eigenständiger USB-Starter, Systemzustands-Erfassung,
  Registry-Software-Erkennung, winget-Aufrufe) wurden **kompiliert, aber nicht ausgeführt**. Die Entwicklungsumgebung ist
  Linux. Abnahme laut `TESTANLEITUNG_PHASE1.md` … `TESTANLEITUNG_PHASE5.md`.
- **MSI-Installer**: Das WiX-Toolset unterstützt offiziell nur Windows; die MSI ließ sich in der Linux-Cloud nicht
  erzeugen. Die vollständige Installer-Quelle und ein Build-Skript sind enthalten (`installer/`), die MSI wird auf Windows
  gebaut. Die portable App und der USB-Starter werden dagegen direkt von `build.sh`/`build.ps1` erzeugt.
- Die drei Designs sind als ResourceDictionaries umgesetzt und werden zur Laufzeit per DynamicResource umgeschaltet; die
  tatsächliche Darstellung ist auf echter Hardware noch zu prüfen.
- Die plattformneutrale Logik (INF-Abgleich, Sicherung/Prüfsummen, Wiederherstellungs-/Update-Planer, Hardware-Vergleich,
  PC-Health-Check, Treiberpaket-Import/-Export, Sicherungsinventar, winget-Ausgabe-Parser, Windows-Update-Klassifizierung)
  ist auf Linux per Unit-Tests abgesichert (129 Tests grün).
- Der winget-Ausgabe-Parser wurde mit realistischen Tabellenausgaben getestet; der tatsächliche winget-Aufruf und die
  WUA-Installation sind auf echter Hardware noch zu verifizieren. winget muss vorhanden sein (App Installer), sonst
  entfällt die Programm-Update-Prüfung mit deutlichem Hinweis.
- Der PC Health Check liest den Systemzustand bewusst nur so weit aus, wie es sicher und zuverlässig möglich ist;
  nicht ermittelbare Werte erzeugen keinen Befund (kein Raten). SMART-Status und Dienstlage sind auf echter Hardware
  noch zu verifizieren.
- Der Microsoft Update-Katalog war aus der Entwicklungsumgebung nicht erreichbar; der Parser wurde mit echten, auf einem
  Windows-PC abgerufenen Antworten getestet.

## Funktional offen
- **Herstellerkataloge** (Stand/Details in `docs/HERSTELLERQUELLEN.md`): **Dell** ist über den offiziellen,
  maschinenlesbaren Katalog (CatalogPC) angebunden (Fund + Abgleich über Modell/Hardware-ID + offizielle Download-URL).
  Dell-/Herstellerpakete sind **EXE-Installer** und werden in dieser Version **nicht unbeaufsichtigt** ausgeführt,
  sondern mit offizieller Download-Quelle angeboten; die unbeaufsichtigte Installation (Silent-Switches/INF-Extraktion)
  ist auf echter Hardware zu verifizieren. **Intel/AMD/NVIDIA/HP/Lenovo**: bewusst **nicht geraten** – es gibt keine
  stabile, offiziell dokumentierte Hardware-ID→INF-Schnittstelle für eine unbeaufsichtigte Installation; stattdessen
  wird die offizielle Supportseite angeboten (ehrliche Einordnung in `VendorSupportInfo`). Das Abrufen/Entpacken des
  Dell-CAB ist Windows-spezifisch und auf echter Hardware zu verifizieren; die Parser-/Abgleichlogik ist plattformneutral
  per Unit-Test abgesichert.
- **Firmware/BIOS**: wird erkannt und markiert, aber in Phase 1 bewusst nicht installiert (erst mit eigenem Zustimmungsdialog).
- **Bekannte Kompatibilitätsprobleme** einzelner Treiber: Windows Update berücksichtigt Microsofts Sperrlisten bereits;
  eine eigene Datenbank gibt es noch nicht.
- **Drei Designs, vollständige Oberfläche, Installer**: in Phase 5 umgesetzt (umschaltbare Designs Windows11/Admin/Simple,
  Downloadübersicht, vollständige Navigation, WiX-MSI-Projekt + portable App + USB-Starter, Bedienungsanleitung). MSIX
  kann aus denselben Dateien auf Windows erzeugt werden (nicht enthalten; MSI deckt die Installer-Vorgabe ab).
- **Treibersicherung/Neuinstallations-Assistent/USB-Starter**: in Phase 2 umgesetzt (Vollsicherung, Netzwerk-Notfallpaket,
  SHA-256-Integritätsprüfung, Wiederherstellungsplaner, eigenständiger `Wiederherstellung_Starten.exe`). Noch offen: Abnahme
  auf echter Hardware sowie ein echter USB-Durchlauf nach einer Windows-Neuinstallation.
- **Offline-Modus, PC Health Check, Sicherungsprüfung, Treiberpaket-Import/-Export**: in Phase 3 umgesetzt. Noch offen:
  Abnahme auf echter Hardware (Systemzustands-Erfassung) laut `TESTANLEITUNG_PHASE3.md`.
- **Softwareverwaltung (winget) und Windows-Update-Verwaltung (WUA)**: in Phase 4 umgesetzt (installierte Programme,
  verfügbare Updates, Einzel-/Sammelupdate; Windows-Update-Suche/-Installation mit Klassifizierung, Funktionsupdates nur
  nach Zustimmung). Noch offen: Abnahme auf echter Hardware laut `TESTANLEITUNG_PHASE4.md`. Herstellerinstaller außerhalb
  von winget (siehe oben) bleiben bewusst außen vor.
- Windows erstellt höchstens einen Wiederherstellungspunkt pro 24 Stunden; ist der Computerschutz aus, wird nur ein Hinweis protokolliert.
- Windows-Update-Treiber mit Lizenzbedingungen (selten) werden nicht unbeaufsichtigt installiert, sondern mit Hinweis übersprungen.
