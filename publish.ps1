# Publish Concord into dist\ even while a Concord MCP server runs from it.
# A running exe/dll cannot be overwritten on Windows, but it can be renamed: locked files are moved aside to
# *.old-<time> (the running server keeps its handle), the new build is copied in, and old copies that are no longer
# in use go to the Recycle Bin. New server starts use the new build.
# -Package also writes release\Concord-<version>.zip, the one download (the user, 21 Dec): the published files
# (framework-dependent - users install the .NET 10 runtime themselves; the MCP server is concord.exe mcp), the Claude Code
# plugin and skills, the window (ConcordDesktop.exe and its readme), README, LICENSE, CHANGELOG and THIRD-PARTY-NOTICES,
# and companion\ with release\ConcordCompanion-<version>.zip. No .pdb files. Everything sits in one Concord\ folder at the
# top of the zip.
# The companion: when its build root is there (-BuildRoot, else CONCORD_BUILD_ROOT, else a "Build" folder beside this
# repository, holding build_plugin.ps1), -Package builds release\ConcordCompanion-<version>.zip first with
# tools\package-companion.ps1 (as 0.1.x did), and a failed build stops the package. Without a build root it says so and the
# package goes without it; -RequireCompanion makes that an error (the release pages name the companion zip: Grok p369).
# Concord Capture (companion-mo2) is not in it: it has not run in a real Mod Organizer yet (guifix2_1221).
# -Desktop is kept for old command lines: the window is in the one download now, so it only says so.
param([string]$Configuration = "Release", [switch]$Package, [switch]$Desktop, [switch]$RequireCompanion, [string]$BuildRoot = $env:CONCORD_BUILD_ROOT)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dist = Join-Path $root "dist"
$stage = Join-Path $root "obj\publish-stage"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
dotnet publish (Join-Path $root "src\Concord\Concord.csproj") -c $Configuration -o $stage -v q -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
New-Item -ItemType Directory -Force $dist | Out-Null
$stamp = Get-Date -Format "yyyyMMddHHmmss"
$moved = 0; $copied = 0
foreach ($file in Get-ChildItem $stage -Recurse -File) {
    # (inside catch, $_ is the error record - so the source path is held in $src)
    $src = $file.FullName
    $target = Join-Path $dist $src.Substring($stage.Length + 1)
    New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
    if (Test-Path $target) {
        try { Copy-Item $src $target -Force }
        catch { Rename-Item $target "$target.old-$stamp"; Copy-Item $src $target; $moved++ }
    } else { Copy-Item $src $target }
    $copied++
}
# old copies whose server has exited go to the Recycle Bin (never a permanent delete). A copy still in use is skipped
# before the shell sees it: the shell would show an error dialog for it and stop the script.
Add-Type -AssemblyName Microsoft.VisualBasic
$cleaned = 0
foreach ($old in Get-ChildItem $dist -Recurse -File -Filter "*.old-*") {
    try { [System.IO.File]::Open($old.FullName, "Open", "ReadWrite", "None").Dispose() } catch { continue }
    try {
        [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($old.FullName, [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
            [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
        $cleaned++
    } catch { }
}
if ($Package) {
    $version = ([xml](Get-Content (Join-Path $root "src\Concord\Concord.csproj"))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    $release = Join-Path $root "release"
    $pack = Join-Path $root "obj\package-stage"
    if (Test-Path $pack) { Remove-Item -Recurse -Force $pack }
    New-Item -ItemType Directory -Force $pack, $release | Out-Null
    Copy-Item (Join-Path $stage "*") $pack -Recurse
    Get-ChildItem $pack -Recurse -File -Filter "*.pdb" | Remove-Item -Force
    Copy-Item (Join-Path $root "plugin") (Join-Path $pack "plugin") -Recurse
    foreach ($f in "README.md", "LICENSE", "NOTICE", "CHANGELOG.md", "THIRD-PARTY-NOTICES.md") { Copy-Item (Join-Path $root $f) $pack }
    # the window: ConcordDesktop.exe as one file (the web UI and WebView2Loader.dll inside; needs the .NET 10 Desktop
    # Runtime and the WebView2 Runtime, WebView2 checked on start) beside concord.exe, and its readme. Its licence is
    # the same GPL-3.0-or-later and its other parts are in THIRD-PARTY-NOTICES.md at the top.
    $dstage = Join-Path $root "obj\desktop-stage"
    if (Test-Path $dstage) { Remove-Item -Recurse -Force $dstage }
    dotnet publish (Join-Path $root "src\Concord.Desktop\Concord.Desktop.csproj") -c $Configuration -o $dstage -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of Concord Desktop failed" }
    Get-ChildItem $dstage -Recurse -File -Filter "*.pdb" | Remove-Item -Force
    foreach ($f in Get-ChildItem $dstage -Recurse -File) {
        $rel = $f.FullName.Substring($dstage.Length + 1)
        if (Test-Path (Join-Path $pack $rel)) { throw "the window's $rel would replace a file of the main files" }
        New-Item -ItemType Directory -Force (Split-Path (Join-Path $pack $rel)) | Out-Null
        Copy-Item $f.FullName (Join-Path $pack $rel)
    }
    Copy-Item (Join-Path $root "src\Concord.Desktop\README-Desktop.txt") $pack
    Remove-Item -Recurse -Force $dstage
    # Concord Companion's MO2 archive: built here when the build root is there (a failed build throws), else only with
    # -RequireCompanion an error; it rides along as companion\, checked again, and stays in release\ as its own download
    $companion = Join-Path $release "ConcordCompanion-$version.zip"
    if (-not $BuildRoot) { $BuildRoot = Join-Path (Split-Path $root) "Build" }
    if (Test-Path (Join-Path $BuildRoot "build_plugin.ps1")) {
        if (Test-Path $companion) { Remove-Item -Force $companion }
        & (Join-Path $root "tools\package-companion.ps1") -BuildRoot $BuildRoot
        if (-not (Test-Path $companion)) { throw "tools\package-companion.ps1 made no $companion" }
        Write-Output "built $companion"
    } elseif ($RequireCompanion) {
        throw "-RequireCompanion: the companion cannot be built here - no build_plugin.ps1 in $BuildRoot (pass -BuildRoot or set CONCORD_BUILD_ROOT)"
    } else { Write-Output "no companion build root ($BuildRoot\build_plugin.ps1) - the companion is not built here" }
    if (Test-Path $companion) {
        dotnet (Join-Path $stage "concord.dll") companion check $companion --repo $root | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "$companion fails its check (concord companion check shows why)" }
        New-Item -ItemType Directory -Force (Join-Path $pack "companion") | Out-Null
        Copy-Item $companion (Join-Path $pack "companion")
    } else { Write-Output "no $companion - the package goes without the companion" }
    $zip = Join-Path $release "Concord-$version.zip"
    if (Test-Path $zip) { Remove-Item -Force $zip }
    # entry by entry with "/" separators: Windows PowerShell 5 (Compress-Archive, ZipFile) writes "\" into entry names,
    # which the zip format does not allow
    # every entry sits in one Concord\ folder at the top, so the zip unzips to a folder people drag wherever they like (the user, 21 Dec)
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $stream = [System.IO.File]::Open($zip, [System.IO.FileMode]::Create)
    $archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
    foreach ($f in Get-ChildItem $pack -Recurse -File) {
        $entry = "Concord/" + $f.FullName.Substring($pack.Length + 1).Replace([char]92, [char]47)
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
    $archive.Dispose(); $stream.Dispose()
    Remove-Item -Recurse -Force $pack
    Write-Output "packaged $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
}
if ($Desktop) { Write-Output "-Desktop: the window is in the one download now (-Package writes Concord-<version>.zip with it)" }
Remove-Item -Recurse -Force $stage
Write-Output "published $copied files to $dist ($moved in use, moved aside; $cleaned old copies sent to the Recycle Bin)"
