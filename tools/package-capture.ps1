# Concord Capture's MO2 archive: release\ConcordCapture-<version>.zip (companion-mo2\README.md, "Install").
#   1. runs the engine's Python tests with py -3.12 (MO2 2.5's Python); -NoTest skips them
#   2. zips companion-mo2\concord\concord_capture\ (plugin + vendored engine, no __pycache__) with README.md, VENDORED.txt, LICENSE and NOTICE
#      inside the plugin folder, so the archive's one top folder is what goes into <MO2 folder>\plugins
# The version is the plugin's own VERSION in concord\concord_capture\__init__.py. Nothing goes into MO2.
# Run it in PowerShell (from bash: powershell -ExecutionPolicy Bypass -File tools/package-capture.ps1).
param([switch]$NoTest)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$src = Join-Path $root "companion-mo2"
$init = Get-Content (Join-Path $src "concord\concord_capture\__init__.py") -Raw
if ($init -notmatch 'VERSION = \((\d+), (\d+), (\d+)\)') { throw "no VERSION in concord\concord_capture\__init__.py" }
$version = "$($Matches[1]).$($Matches[2]).$($Matches[3])"
if (-not $NoTest) {
    $global:LASTEXITCODE = 0
    & py -3.12 -m unittest discover -s (Join-Path $src "tests") -p "test_*.py" 2>&1 | Select-Object -Last 3
    if ($LASTEXITCODE -ne 0) { throw "the engine's tests failed (py -3.12; MO2 2.5 embeds Python 3.12)" }
}
$stage = Join-Path ([IO.Path]::GetTempPath()) ("concord-capture-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$plugin = Join-Path $stage "concord_capture"
Copy-Item -Recurse (Join-Path $src "concord\concord_capture") $plugin
Get-ChildItem $plugin -Recurse -Directory -Filter "__pycache__" | Remove-Item -Recurse -Force
foreach ($f in @("README.md", "VENDORED.txt")) { Copy-Item (Join-Path $src $f) $plugin }
foreach ($f in @("LICENSE", "NOTICE")) { Copy-Item (Join-Path $root $f) $plugin }
$out = Join-Path $root "release"
New-Item -ItemType Directory -Force $out | Out-Null
$zip = Join-Path $out "ConcordCapture-$version.zip"
if (Test-Path $zip) { throw "$zip exists already - raise VERSION or move the old archive" }
Compress-Archive -Path $plugin -DestinationPath $zip
Remove-Item -Recurse -Force $stage
Write-Output "packaged $zip ($((Get-Item $zip).Length) bytes)"
