# Testanleitung Phase 1 (echter Windows-10/11-PC, 64-Bit)

Diese Tests konnten in der Linux-Entwicklungsumgebung **nicht** ausgeführt werden und müssen auf echter Hardware laufen.
Die Schritte 1–3 verändern nichts am System.

## 1. Hardwareerkennung (nur lesen)

```bat
DriverSuite.Cli.exe scan --html scan.html --json scan.json
```

Prüfen: Anzahl der Geräte ungefähr wie im Geräte-Manager (Ansicht „Ausgeblendete Geräte“ aus); Geräte mit gelbem
Ausrufezeichen erscheinen als „Treiber fehlt“ bzw. „Fehlerhaft“ mit Code; Treiberversion/-datum stimmen mit
Geräte-Manager → Eigenschaften → Treiber überein; LAN/WLAN/Bluetooth werden richtig eingeordnet.

## 2. Treiberanalyse mit offiziellen Quellen (nur lesen)

```bat
DriverSuite.Cli.exe analyze --html analyse.html
DriverSuite.Cli.exe analyze --all
```

Prüfen: Abschnitt „Quelle …“ zeigt Treffer für Windows Update und Microsoft Update-Katalog; Empfehlungen passen zur
Hardware; keine Downgrades. Optional ohne Internet wiederholen (WLAN aus / Kabel ziehen): Programm darf nicht hängen,
Online-Quellen werden als „übersprungen“ gemeldet.

## 3. Signaturprüfung (nur lesen)

```bat
DriverSuite.Cli.exe verify C:\Windows\INF\netrtwlane.inf
```
(Ein beliebiges vorhandenes Paket aus `C:\Windows\System32\DriverStore\FileRepository\…\*.inf` verwenden.) Erwartet: „GÜLTIG“.
Gegenprobe: Paket in einen Ordner kopieren, eine `.sys`-Datei um ein Byte verändern → „UNGÜLTIG“.

## 4. Oberfläche

`DriverSuite.exe` starten → Dashboard zeigt PC-Daten und Zähler; „Nur analysieren“ ausführen; Treiberverwaltung filtern;
Gerät anklicken → Details mit Hardware-IDs; Bericht exportieren.

## 5. Installation (verändert das System – bewusst ausführen)

Am besten an einem Gerät mit fehlendem oder veraltetem Treiber. Vorher wird der alte Treiber gesichert
(Ordner „Treibersicherungen“) und – falls der Computerschutz aktiv ist – ein Wiederherstellungspunkt angefordert.

```bat
DriverSuite.Cli.exe install --device "PCI\VEN_....\..."
```
oder in der Oberfläche auswählen → „Ausgewählte Treiber installieren“. Erwartet: genau eine UAC-Abfrage,
Fortschritt, Eintrag in der Updatehistorie, Hinweis bei Neustartbedarf, **kein** automatischer Neustart.

Protokolle: `%LOCALAPPDATA%\DriverSuite\Protokolle` (portabel: `Daten\Protokolle` neben der EXE).
