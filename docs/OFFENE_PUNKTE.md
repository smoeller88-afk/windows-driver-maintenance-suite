# Offene Punkte und bekannte Grenzen (Stand Phase 2)

## Nicht in der Entwicklungsumgebung testbar
- Alle Windows-spezifischen Teile (SetupAPI, WMI, WinVerifyTrust, pnputil inkl. `/export-driver`, Windows Update Agent,
  UAC-Hilfsprozess, WPF-Oberfläche, eigenständiger USB-Starter `Wiederherstellung_Starten.exe`)
  wurden **kompiliert, aber nicht ausgeführt**. Die Entwicklungsumgebung ist Linux. Abnahme laut
  `TESTANLEITUNG_PHASE1.md` und `TESTANLEITUNG_PHASE2.md`.
- Die plattformneutrale Logik (INF-Abgleich, Sicherungslayout, SHA-256-Prüfsummen, Wiederherstellungsplaner,
  Hardware-Vergleich) ist auf Linux per Unit-Tests abgesichert (97 Tests grün).
- Der Microsoft Update-Katalog war aus der Entwicklungsumgebung nicht erreichbar; der Parser wurde mit echten, auf einem
  Windows-PC abgerufenen Antworten getestet.

## Funktional offen
- **Herstellerkataloge** (Dell Command Update-Katalog, HP SoftPaq/HPIA, Lenovo-Kataloge, Intel/AMD/NVIDIA): noch nicht angebunden.
  Diese Hersteller verteilen Treiber in EXE-Installern mit eigenen Silent-Parametern; sie werden in einer späteren Phase
  über ihre offiziellen, maschinenlesbaren Kataloge eingebunden – nur dort, wo eine unbeaufsichtigte Installation offiziell
  dokumentiert ist. Bis dahin werden nur INF-basierte Pakete (Windows Update, Katalog, lokale Archive) installiert.
- **Firmware/BIOS**: wird erkannt und markiert, aber in Phase 1 bewusst nicht installiert (erst mit eigenem Zustimmungsdialog).
- **Bekannte Kompatibilitätsprobleme** einzelner Treiber: Windows Update berücksichtigt Microsofts Sperrlisten bereits;
  eine eigene Datenbank gibt es noch nicht.
- **Drei Designs, Installer (MSI/MSIX)**: Phase 5.
- **Treibersicherung/Neuinstallations-Assistent/USB-Starter**: in Phase 2 umgesetzt (Vollsicherung, Netzwerk-Notfallpaket,
  SHA-256-Integritätsprüfung, Wiederherstellungsplaner, eigenständiger `Wiederherstellung_Starten.exe`). Noch offen: Abnahme
  auf echter Hardware sowie ein echter USB-Durchlauf nach einer Windows-Neuinstallation.
- Windows erstellt höchstens einen Wiederherstellungspunkt pro 24 Stunden; ist der Computerschutz aus, wird nur ein Hinweis protokolliert.
- Windows-Update-Treiber mit Lizenzbedingungen (selten) werden nicht unbeaufsichtigt installiert, sondern mit Hinweis übersprungen.
