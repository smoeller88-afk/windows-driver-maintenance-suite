#!/usr/bin/env bash
# Plattformübergreifender Build (Linux/macOS/Windows) – erzeugt dieselben win-x64-EXEs wie build.ps1.
set -euo pipefail
cd "$(dirname "$0")"
OUT=artifacts
rm -rf "$OUT"
dotnet test tests/DriverSuite.Core.Tests -c Release
COMMON=(-c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none)
dotnet publish src/DriverSuite.App "${COMMON[@]}" -o "$OUT/DriverSuite"
dotnet publish src/DriverSuite.Cli "${COMMON[@]}" -o "$OUT/DriverSuite"
# Eigenständiger USB-Wiederherstellungs-Starter (läuft unabhängig von der Hauptanwendung).
dotnet publish src/DriverSuite.Recovery "${COMMON[@]}" -o "$OUT/DriverSuite"
cp -r "$OUT/DriverSuite" "$OUT/DriverSuite_Portabel"
touch "$OUT/DriverSuite_Portabel/portable.flag"
(cd "$OUT/DriverSuite_Portabel" && zip -qr ../DriverSuite_Portabel.zip .)
echo "Fertig: $OUT"
