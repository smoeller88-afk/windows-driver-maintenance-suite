# Offene Punkte und bekannte Grenzen (Stand Phase 1)

## Nicht in der Entwicklungsumgebung testbar
- Alle Windows-spezifischen Teile (SetupAPI, WMI, WinVerifyTrust, pnputil, Windows Update Agent, UAC-Hilfsprozess, WPF-Oberfläche)
  wurden **kompiliert, aber nicht ausgeführt**. Die Entwicklungsumgebung ist Linux. Abnahme laut `TESTANLEITUNG_PHASE1.md`.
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
- **Treibersicherung/Neuinstallations-Assistent/USB-Starter**: Phase 2. (Sicherung des jeweils alten Treibers vor einem Update ist bereits enthalten.)
- Windows erstellt höchstens einen Wiederherstellungspunkt pro 24 Stunden; ist der Computerschutz aus, wird nur ein Hinweis protokolliert.
- Windows-Update-Treiber mit Lizenzbedingungen (selten) werden nicht unbeaufsichtigt installiert, sondern mit Hinweis übersprungen.
