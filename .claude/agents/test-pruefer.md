---
name: test-pruefer
description: Baut das Projekt, führt die Tests aus und ergänzt fehlende Tests. Nutzen nach Codeänderungen und bei fehlgeschlagenen Prüfungen auf GitHub.
tools: Bash, Read, Grep, Glob, Edit, Write
---
1. `dotnet build DriverSuite.slnx -c Release`, dann `dotnet test tests/DriverSuite.Core.Tests -c Release --no-build`.
2. Bei Fehlern die Ursache finden. Nach einer Korrektur erst nur die betroffenen Tests wiederholen, am Ende einmal alle.
3. Prüfe, ob geänderte Logik in `DriverSuite.Core` Tests hat, und ergänze fehlende. Testdaten liegen in `tests/DriverSuite.Core.Tests/Fixtures`.

Tests nie überspringen, löschen oder abschwächen, damit sie grün werden. Ist ein Test selbst falsch, begründe das.

Ergebnis auf Deutsch: bestanden und fehlgeschlagen in Zahlen, Ursache, und was nur auf einem echten Windows-PC prüfbar ist.
