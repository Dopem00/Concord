# Concord Companion's MO2 archive from a clean build: release\ConcordCompanion-<version>.zip (companion\README.md, "Package").
#   1. removes <BuildRoot>\out\ConcordCompanion\build (vcpkg_installed stays: its packages come from the local binary cache)
#   2. builds with <BuildRoot>\build_plugin.ps1 (VS 2022 + Ninja + vcpkg, ~3 min); the version is Concord's (CMakeLists.txt
#      reads src\Concord\Concord.csproj)
#   3. `concord companion package`: the DLL + companion\README.md + LICENSE + NOTICE + THIRD-PARTY-NOTICES.md, checked (layout, exports, the version inside the
#      DLL, no build paths, the README's requirements); it refuses a DLL of another version
# <BuildRoot>: -BuildRoot, else CONCORD_BUILD_ROOT, else a "Build" folder beside this repository. build_plugin.ps1 is your own
# CMake + vcpkg driver (not part of this repository): it takes -Name, -Source and -Triplet and leaves the DLL in
# <BuildRoot>\out\<Name>\build with configure.log and build.log beside it.
# -NoBuild packages the DLL that is there. Run it in PowerShell (from bash: powershell -ExecutionPolicy Bypass -File ...).
# Nothing goes into MO2: the archive is installed into a NEW profile, with the user, when they say "apply".
param([switch]$NoBuild, [string]$BuildRoot = $env:CONCORD_BUILD_ROOT)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
if (-not $BuildRoot) { $BuildRoot = Join-Path (Split-Path $root) "Build" }
$out = Join-Path $BuildRoot "out\ConcordCompanion"
$dll = Join-Path $out "build\ConcordCompanion.dll"
if (-not $NoBuild) {
    $driver = Join-Path $BuildRoot "build_plugin.ps1"
    if (-not (Test-Path $driver)) { throw "no $driver - pass -BuildRoot (or set CONCORD_BUILD_ROOT) to the folder that holds your build_plugin.ps1" }
    if (Test-Path (Join-Path $out "build")) { Remove-Item -Recurse -Force (Join-Path $out "build") }
    # CMakeLists.txt finds CommonLibVR in the build root through CONCORD_BUILD_ROOT: a -BuildRoot passed here must reach it
    # too (guifinal1221: publish.ps1 -BuildRoot alone looked beside the repository copy and stopped)
    $env:CONCORD_BUILD_ROOT = $BuildRoot
    $global:LASTEXITCODE = 0
    & $driver -Name ConcordCompanion -Source (Join-Path $root "companion") -Triplet x64-windows-static | Out-Null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $dll)) { throw "the companion build failed - see $out\configure.log and $out\build.log" }
    $warnings = @(Select-String -Path (Join-Path $out "build.log") -Pattern ": warning ").Count
    Write-Output "built $dll ($((Get-Item $dll).Length) bytes, $warnings warning(s))"
}
dotnet build (Join-Path $root "src\Concord\Concord.csproj") -c Release -nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "concord did not build (tools/check.sh shows why)" }
dotnet (Join-Path $root "src\Concord\bin\Release\net10.0\concord.dll") companion package --dll $dll --repo $root
if ($LASTEXITCODE -ne 0) { throw "not packaged" }
