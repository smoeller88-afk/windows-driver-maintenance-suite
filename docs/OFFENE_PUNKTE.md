# Offene Punkte und bekannte Grenzen (Stand Phase 3)

## Nicht in der Entwicklungsumgebung testbar
- Alle Windows-spezifischen Teile (SetupAPI, WMI, WinVerifyTrust, pnputil inkl. `/export-driver`, Windows Update Agent,
  UAC-Hilfsprozess, WPF-Oberfläche, eigenständiger USB-Starter `Wiederherstellung_Starten.exe`, Systemzustands-Erfassung
  für den PC Health Check) wurden **kompiliert, aber nicht ausgeführt**. Die Entwicklungsumgebung ist Linux. Abnahme laut
  `TESTANLEITUNG_PHASE1.md`, `TESTANLEITUNG_PHASE2.md` und `TESTANLEITUNG_PHASE3.md`.
- Die plattformneutrale Logik (INF-Abgleich, Sicherungslayout, SHA-256-Prüfsummen, Wiederherstellungsplaner,
  Hardware-Vergleich, PC-Health-Check-Bewertung, Treiberpaket-Import/-Export, Sicherungsinventar) ist auf Linux per
  Unit-Tests abgesichert (115 Tests grün).
- Der PC Health Check liest den Systemzustand bewusst nur so weit aus, wie es sicher und zuverlässig möglich ist;
  nicht ermittelbare Werte erzeugen keinen Befund (kein Raten). SMART-Status und Dienstlage sind auf echter Hardware
  noch zu verifizieren.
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
- **Offline-Modus, PC Health Check, Sicherungsprüfung, Treiberpaket-Import/-Export**: in Phase 3 umgesetzt. Noch offen:
  Abnahme auf echter Hardware (Systemzustands-Erfassung) laut `TESTANLEITUNG_PHASE3.md`.
- Windows erstellt höchstens einen Wiederherstellungspunkt pro 24 Stunden; ist der Computerschutz aus, wird nur ein Hinweis protokolliert.
- Windows-Update-Treiber mit Lizenzbedingungen (selten) werden nicht unbeaufsichtigt installiert, sondern mit Hinweis übersprungen.
