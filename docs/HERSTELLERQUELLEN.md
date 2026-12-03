# Offizielle Herstellerquellen (OEM-/Chiphersteller-Treiber)

Ziel laut Vorgabe: die Suite soll die **Original-Herstellertreiber** nutzen. Treiber werden ausschließlich aus
**offiziellen, maschinenlesbaren Katalogen** der Hersteller bezogen, über Hardware-ID bzw. Modell abgeglichen und
mit denselben Sicherheitsregeln wie die übrigen Quellen behandelt (Signatur-/Integritätsprüfung, keine unsichere
Installation, nichts aus inoffiziellen Drittseiten).

## Stand der Anbindung (ehrlich)

| Hersteller | Anbindung | Grundlage / Einschränkung |
|---|---|---|
| **Dell** | ✅ Offizieller Katalog | Dell-Command-Update-Katalog `CatalogPC.cab` (downloads.dell.com). Abgleich über Modell (`systemID`) **und** Hardware-ID (`PnPID`). Pakete sind EXE-Installer (siehe unten). |
| Intel | ⚠️ Nur Supportseite | Kein offizieller, maschinenlesbarer „Treiber nach Hardware-ID"-Katalog mit dokumentierter **unbeaufsichtigter INF-Installation**; Intel verteilt EXE-Installer (Intel DSA). Offizielle Supportseite wird verlinkt. |
| AMD | ⚠️ Nur Supportseite | Keine offizielle öffentliche Katalog-API; EXE-Installer. Offizielle Supportseite wird verlinkt. |
| NVIDIA | ⚠️ Nur Supportseite | Offizielle Treibersuche liefert EXE-Installer; eine stabile, dokumentierte Hardware-ID→INF-Schnittstelle fehlt. Offizielle Treiberseite anhand der erkannten GPU. |
| HP | ⚠️ Nur Supportseite | HP-SoftPaq-Katalog ist CVA-/EXE-zentriert; verlässliche automatische Anbindung erfordert Verifikation auf echter Hardware. |
| Lenovo | ⚠️ Nur Supportseite | Offizieller MTM-Katalog vorhanden (EXE-Installer); verlässliche Anbindung erst nach Verifikation auf echter Hardware. |

„✅" = automatischer Abgleich aus einem offiziellen Katalog. „⚠️" = die offizielle Supportseite des Herstellers wird
dem Benutzer angeboten, es wird aber (noch) kein automatischer Katalog ausgewertet. Diese Einordnung ist in
`DriverSuite.Core.Sources.Vendor.VendorSupportInfo` hinterlegt und wird im Programm angezeigt.

## Warum nicht mehr „voll" angebunden?

Intel/AMD/NVIDIA sowie die OEM-Kataloge liefern ihre Treiber als **EXE-Installer** mit herstellereigenen
(teils undokumentierten) Silent-Parametern – nicht als reine INF-Pakete. Eine **unbeaufsichtigte** Installation
solcher EXE-Installer lässt sich nicht seriös ohne Test auf echter Hardware umsetzen und würde ohne dokumentierte,
offizielle Schnittstelle auf Raten hinauslaufen. Das wäre gegen die Vorgabe („nichts raten, Einschränkungen ehrlich
dokumentieren"). Deshalb:

- **Dell** ist über den offiziellen, maschinenlesbaren Katalog **angebunden** (Fund + Abgleich + offizielle
  Download-URL + Katalog-Prüfsumme).
- Gefundene Herstellerpakete werden als **EXE-Installer** gekennzeichnet und in dieser Version **nicht
  unbeaufsichtigt ausgeführt**, sondern mit offizieller Download-Quelle zur Installation über das Hersteller-Setup
  angeboten. Die automatische, unbeaufsichtigte Installation (Silent-Switches, INF-Extraktion) ist der nächste
  Schritt und auf echter Hardware zu verifizieren.
- Für die übrigen Hersteller wird die **offizielle Supportseite** angeboten, bis ihre Kataloge verifiziert angebunden
  sind.

## Technische Umsetzung

- `DriverSuite.Core.Sources.Vendor` – plattformneutral und per Unit-Tests abgesichert:
  - `IVendorCatalog`, `VendorDriverPackage`, `VendorInstallerKind`
  - `DellCatalogParser` – parst den Dell-Katalog (namensraum-tolerant), Abgleich über `systemID`
  - `VendorCatalogSource : IDriverSource` – erzeugt Kandidaten (Quelle `Vendor`) für Geräte mit passender Hardware-ID
  - `VendorSupportInfo` – ehrliche Statusübersicht und offizielle Supportlinks
- `DriverSuite.Windows.Sources.DellCommandUpdateCatalog` – lädt/entpackt `CatalogPC.cab` (Windows-CAB) und nutzt den
  Core-Parser. Tagescache. Nur für Dell-Systeme aktiv. Das Abrufen/Entpacken ist Windows-spezifisch und auf echter
  Hardware zu verifizieren; die Parser-/Abgleichlogik ist plattformneutral getestet.
- In den Einstellungen über „offizielle Herstellerkataloge verwenden" ein-/ausschaltbar; im Offline-Modus inaktiv.
