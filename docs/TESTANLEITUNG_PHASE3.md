# Testanleitung Phase 3 (echter Windows-10/11-PC, 64-Bit)

Phase 3 liefert den **Offline-Modus**, den **PC Health Check**, die **Prüfung vorhandener Sicherungen** und
den **Import/Export von Treiberpaketen**. Diese Tests konnten in der Linux-Entwicklungsumgebung **nicht**
ausgeführt werden und müssen auf echter Hardware laufen. Alle Schritte sind rein lesend bzw. verändern nur
die von Ihnen gewählten Zielordner – es wird nichts am Treiberbestand des Systems geändert.

## 1. PC Health Check (ändert nichts)

```bat
DriverSuite.Cli.exe health --html gesundheit.html
```

Oder in der Oberfläche: **DriverSuite.exe → „PC Health Check" → „PC jetzt prüfen"**.

Prüfen:
- Die Gesamtbewertung (Probleme/Hinweise/Infos) passt zum tatsächlichen Zustand (z. B. Geräte mit gelbem
  Ausrufezeichen im Geräte-Manager erscheinen als Problem „Treiber fehlt" / „Gerät meldet einen Fehler").
- Jeder Befund ist verständlich formuliert und nennt **konkrete Lösungsvorschläge**.
- Der Windows-Systemzustand wird berücksichtigt: ausstehender Neustart, wenig Speicher auf C:,
  Windows-Update-/Geräteinstallationsdienst, Computerschutz, SMART-Warnung der Festplatte.
- `gesundheit.html` öffnet sich und zeigt denselben Bericht übersichtlich.

## 2. Offline-Modus (ändert nichts)

```bat
DriverSuite.Cli.exe health --offline
DriverSuite.Cli.exe analyze --offline
```

Oder in der Oberfläche: **Einstellungen → „Offline-Modus"** einschalten und speichern.

Prüfen: Es werden **keine** Online-Quellen abgefragt (Windows Update / Microsoft Update-Katalog sind aus),
nur lokale Archive/Sicherungen werden genutzt. Der Health Check und die Sicherungsprüfung funktionieren ohne
Internet vollständig (Abnahmekriterium der Phase).

## 3. Prüfung vorhandener Sicherungen (ändert nichts)

```bat
DriverSuite.Cli.exe list-backups
```

Prüfen: Alle an angeschlossenen Laufwerken (inkl. USB-Stick) vorhandenen Treibersicherungen werden gefunden,
mit Art, Datum, Paketanzahl und Integrität (OK/DEFEKT). Danach bewusst eine Datei in einer Sicherung
verändern und erneut prüfen – die betroffene Sicherung muss als DEFEKT gemeldet werden.

## 4. Treiberpakete exportieren und importieren

```bat
DriverSuite.Cli.exe export-drivers --from D:\PC_Treiber_Backup --out D:\Treiberpakete.zip
DriverSuite.Cli.exe import-drivers --archive D:\Treiberpakete.zip --into C:\Treiberarchiv
```

Oder in der Oberfläche über „PC Health Check" → „Treiberpakete exportieren/importieren".

Prüfen:
- Der Export erzeugt ein ZIP mit Manifest (`paket.json`) und SHA-256-Prüfsummen (`pruefsummen.sha256`).
- Der Import prüft vor dem Entpacken **jede Prüfsumme** und lehnt beschädigte oder INF-lose Pakete ab;
  bereits vorhandene Pakete werden als „Duplikat" übersprungen.
- Den Zielordner anschließend in den Einstellungen als lokales Treiberarchiv eintragen – dann stehen die
  Pakete auch im Offline-Modus zur Installation bereit.
