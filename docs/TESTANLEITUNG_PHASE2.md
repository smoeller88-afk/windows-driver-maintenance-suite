# Testanleitung Phase 2 (echter Windows-10/11-PC, 64-Bit)

Phase 2 liefert den **Neuinstallations-Assistenten** (Treibersicherung) und die **eigenständige
USB-Wiederherstellung** (`Wiederherstellung_Starten.exe`). Diese Tests konnten in der Linux-Entwicklungs-
umgebung **nicht** ausgeführt werden und müssen auf echter Hardware laufen. Schritte mit „(ändert nichts)“
sind rein lesend; Sicherung und Wiederherstellung benötigen Administratorrechte (einmalige UAC-Abfrage pro Job).

## 1. Vollständige Treibersicherung erstellen (benötigt Admin)

```bat
DriverSuite.Cli.exe backup --dest D:\PC_Treiber_Backup
```

Oder in der Oberfläche: **DriverSuite.exe → „Neuinstallation vorbereiten“ → Ziel wählen → Sicherung starten**.

Prüfen:
- Ordner `PC_Treiber_Backup\` entsteht mit Unterordnern `Treiber\`, `Netzwerk_Notfalltreiber\`,
  `Hardwareinformationen\`, `Hardware_IDs\`, `Treiberversionen\`, `Herstellerinformationen\`,
  `Backup_Informationen\`, `Protokolle\`.
- `pnputil /export-driver` wurde je Drittanbieter-Paket genutzt; jeder Paketordner enthält INF, CAT und Dateien.
- `Pruefsummen.sha256` (SHA-256-Manifest) und `Sicherung.json` (Manifest) sind vorhanden.
- `Wiederherstellungsbericht.html` öffnet sich und listet alle gesicherten Pakete mit Version/Datum/Signatur.
- Die eigenständige `Wiederherstellung_Starten.exe` liegt im Wurzelordner der Sicherung (für den USB-Stick).

## 2. Nur Netzwerk-Notfallpaket sichern (benötigt Admin)

```bat
DriverSuite.Cli.exe netbackup --dest D:\PC_Treiber_Backup
```

Prüfen: Nur LAN/WLAN-Treiber werden nach `Netzwerk_Notfalltreiber\` gesichert — damit nach einer
Neuinstallation zuerst wieder Internet verfügbar ist.

## 3. Integrität einer Sicherung prüfen (ändert nichts)

```bat
DriverSuite.Cli.exe verify-backup D:\PC_Treiber_Backup
```

Prüfen: Meldet „Alle Prüfsummen korrekt“. Danach bewusst eine `.sys`-Datei in einem Paketordner verändern
und erneut prüfen — es muss die betroffene Datei als „verändert“ melden.

## 4. USB-Wiederherstellung auf frisch installiertem Windows (benötigt Admin)

Die Sicherung auf einen USB-Stick kopieren, am Zielrechner einstecken und `Wiederherstellung_Starten.exe`
**direkt vom Stick** starten (nicht die Hauptanwendung). Die UAC-Abfrage bestätigen.

Prüfen:
- Das Fenster „TREIBER VOM USB-STICK WIEDERHERSTELLEN“ erscheint und findet die Sicherung automatisch.
- Vor der Installation wird ein Plan gezeigt: Netzwerk zuerst; je Paket die Entscheidung
  (Installieren / bereits aktuell / nicht benötigt / inkompatibel / beschädigt / nicht signiert).
- Nur sichere Zuordnungen (echte Hardware-ID, nicht nur generische ID) sind vorausgewählt.
- Nach Bestätigung werden die Treiber per `pnputil /add-driver /install` eingespielt; keine erzwungenen
  Neustarts; ein `Wiederherstellungsbericht` dokumentiert das Ergebnis.

## 5. Abgleich bei abweichender Hardware (ändert nichts außer gewählten Treibern)

Eine Sicherung von PC A auf PC B (andere Hardware) testen.

Prüfen: Pakete, deren Gerät auf PC B fehlt, erscheinen als „nicht benötigt“; Pakete, die das Gerät nur
unter einer anderen Windows-Version unterstützen, als „inkompatibel“. Es wird nichts installiert, was nicht
eindeutig passt.
