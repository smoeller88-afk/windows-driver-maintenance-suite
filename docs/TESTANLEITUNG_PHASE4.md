# Testanleitung Phase 4 (echter Windows-10/11-PC, 64-Bit)

Phase 4 liefert die **Softwareverwaltung** (installierte Programme + Updates über winget) und die
**Windows-Update-Verwaltung** (über die Windows Update Agent API). Diese Tests konnten in der
Linux-Entwicklungsumgebung **nicht** ausgeführt werden und müssen auf echter Hardware laufen.
Es werden keine Neustarts erzwungen und keine Unternehmensrichtlinien verändert.

## 1. Installierte Programme und Updates (lesend)

```bat
DriverSuite.Cli.exe software
DriverSuite.Cli.exe software --all
```

Oder in der Oberfläche: **DriverSuite.exe → „Software" → „Programme und Updates suchen"**.

Prüfen:
- Die Liste entspricht ungefähr „Apps & Features"; Hersteller und Versionen stimmen. `--all` zeigt auch
  Systemkomponenten/Updates, standardmäßig sind diese ausgeblendet.
- Ist winget (Windows-Paket-Manager, aus dem „App Installer") vorhanden, werden verfügbare Updates mit
  „aktuell → verfügbar" angezeigt. Fehlt winget, erscheint ein deutlicher Hinweis statt eines Fehlers.

## 2. Programme aktualisieren

```bat
DriverSuite.Cli.exe update-software --id Mozilla.Firefox
DriverSuite.Cli.exe update-software --all --yes
```

Oder in der Oberfläche über „Software": Updates ankreuzen → „Ausgewählte Updates installieren".

Prüfen: Die Aktualisierung läuft über winget mit den offiziellen Quellen; das Ergebnis (OK/Fehler) wird je
Programm gemeldet und protokolliert. Es wird nichts installiert, wofür keine Paketquelle/Version bekannt ist.

## 3. Windows-Updates suchen (lesend)

```bat
DriverSuite.Cli.exe winupdate
```

Oder in der Oberfläche: **„Windows-Updates" → „Nach Updates suchen"**.

Prüfen:
- Windows-Version/Build werden erkannt; die gefundenen Updates sind korrekt eingeordnet:
  **Sicherheitsupdate, Qualitätsupdate, Funktionsupdate, .NET-, Defender-Update, optional**.
- **Funktionsupdates** sind als „Zustimmung nötig" markiert und **nicht** vorausgewählt.

## 4. Windows-Updates installieren (benötigt Admin)

```bat
DriverSuite.Cli.exe winupdate --install --security-only
DriverSuite.Cli.exe winupdate --install --include-optional
rem Funktionsupdate nur mit ausdrücklicher Zustimmung:
DriverSuite.Cli.exe winupdate --install --feature
```

Prüfen:
- Ohne `--feature` werden Funktionsupdates übersprungen (Meldung „benötigt ausdrückliche Zustimmung").
- Updates mit Lizenzbedingungen oder Benutzereingaben werden nicht unbeaufsichtigt installiert, sondern mit
  Hinweis übersprungen.
- Der Fortschritt wird angezeigt, Fehler werden protokolliert, und ein nötiger **Neustart wird gemeldet,
  aber nicht erzwungen**.
