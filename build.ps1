<#
  Erstellt die auslieferbaren Windows-Programme (64-Bit, eigenständig, ohne installierte .NET-Laufzeit lauffähig).
  Voraussetzung: .NET 10 SDK (https://dotnet.microsoft.com/download/dotnet/10.0)
  Aufruf:  powershell -ExecutionPolicy Bypass -File .\build.ps1
#>
param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$out = Join-Path $root "artifacts"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue

dotnet test "$root\tests\DriverSuite.Core.Tests" -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "Tests fehlgeschlagen" }

$common = @("-c", $Configuration, "-r", "win-x64", "--self-contained", "true",
            "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true", "-p:EnableCompressionInSingleFile=true",
            "-p:DebugType=none")
dotnet publish "$root\src\DriverSuite.App" @common -o "$out\DriverSuite"
dotnet publish "$root\src\DriverSuite.Cli" @common -o "$out\DriverSuite"
# Eigenständiger USB-Wiederherstellungsstarter
dotnet publish "$root\src\DriverSuite.Recovery" @common -o "$out\DriverSuite"

# Portable Variante: identische Programme + portable.flag (Daten neben der EXE)
Copy-Item "$out\DriverSuite" "$out\DriverSuite_Portabel" -Recurse
New-Item "$out\DriverSuite_Portabel\portable.flag" -ItemType File | Out-Null
Compress-Archive "$out\DriverSuite_Portabel\*" "$out\DriverSuite_Portabel.zip"
Write-Host "Fertig: $out"
