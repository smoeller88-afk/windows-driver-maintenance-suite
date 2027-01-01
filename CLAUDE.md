# DriverSuite: Regeln für Claude

Windows-Programm für Treiber, Sicherung und PC-Check (C#, .NET 10, WPF). Sprache in Oberfläche, Doku, Commits und PRs: Deutsch, mit echten Umlauten.

## Bauen und testen
- `dotnet build DriverSuite.slnx -c Release`, läuft auch unter Linux
- `dotnet test tests/DriverSuite.Core.Tests -c Release`
- Fertige EXEs: `build.ps1` (Windows) oder `build.sh`
- Nur `DriverSuite.Core` ist durch Unit-Tests abgedeckt. WPF, WMI, SetupAPI, pnputil und UAC lassen sich nur auf einem echten Windows-PC prüfen. Nie als getestet melden, was nur gebaut wurde.

## Sicherheitsregeln
Verbindlich ist `docs/ARCHITEKTUR.md`, Abschnitt „Sicherheitsregeln“. Keine Änderung darf sie lockern. Muss eine Regel sich ändern, erst Stefan fragen.

## Ordnung auf GitHub
- Ein Thema, ein Branch, ein PR. Neue Branches gehen von `main` aus, nicht von einem offenen PR.
- Vor einem neuen PR die offenen ansehen: Gehört die Änderung dorthin, dort weiterarbeiten.
- In `main` mergen, PRs schließen und Branches löschen nur nach Stefans Okay.
- Gestapelte PRs von unten nach oben mit Merge-Commit mergen, nicht mit Squash. Den nächsten PR auf `main` umstellen, bevor der Branch darunter gelöscht wird.
- Das Repository ist öffentlich: keine Zugangsdaten, Gerätenamen, Seriennummern oder Protokolle von echten PCs einchecken.

## Agenten (`.claude/agents/`)
- `pr-ordner`: Überblick über PRs und Branches, Merge-Reihenfolge
- `sicherheits-pruefer`: vor jedem Merge, der Download, Signatur, Installation, Wiederherstellung oder Adminrechte berührt
- `test-pruefer`: baut, testet und findet Lücken in den Tests
