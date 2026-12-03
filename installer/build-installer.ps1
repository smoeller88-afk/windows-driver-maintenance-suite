# Baut das MSI-Installationspaket von DriverSuite (nur auf Windows).
# 1) Hauptbuild ausfuehren, falls artifacts noch fehlen.
# 2) MSI mit der WiX-Toolset-CLI erzeugen.
#
# Voraussetzung: .NET 10 SDK und die WiX-CLI (einmalig: dotnet tool install --global wix --version 5.0.2).
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

if (-not (Test-Path "$root\artifacts\DriverSuite\DriverSuite.exe")) {
    Write-Host "Fuehre Hauptbuild aus (build.ps1) ..."
    powershell -ExecutionPolicy Bypass -File "$root\build.ps1"
}

$out = "$root\artifacts\DriverSuite-Setup.msi"
Write-Host "Erzeuge MSI: $out"
wix build "$root\installer\Product.wxs" -d "SourceDir=$root\artifacts\DriverSuite" -o $out
Write-Host "Fertig: $out"
