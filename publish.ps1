# Publish Concord into dist\ even while a Concord MCP server runs from it.
# A running exe/dll cannot be overwritten on Windows, but it can be renamed: locked files are moved aside to
# *.old-<time> (the running server keeps its handle), the new build is copied in, and old copies that are no longer
# in use go to the Recycle Bin. New server starts use the new build.
# -Package also writes release\Concord-<version>.zip: the published files (framework-dependent - users install the .NET 10
# runtime themselves), the Claude Code plugin, README, LICENSE, CHANGELOG and THIRD-PARTY-NOTICES, and companion\ with
# release\ConcordCompanion-<version>.zip when tools\package-companion.ps1 made it. No .pdb files.
param([string]$Configuration = "Release", [switch]$Package)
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
    # Concord Companion's MO2 archive (tools\package-companion.ps1) rides along as companion\, checked again, when it is
    # there for this version
    $companion = Join-Path $release "ConcordCompanion-$version.zip"
    if (Test-Path $companion) {
        dotnet (Join-Path $stage "concord.dll") companion check $companion --repo $root | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "$companion fails its check (concord companion check shows why)" }
        New-Item -ItemType Directory -Force (Join-Path $pack "companion") | Out-Null
        Copy-Item $companion (Join-Path $pack "companion")
    } else { Write-Output "no $companion - the package goes without the companion (tools\package-companion.ps1 makes it)" }
    $zip = Join-Path $release "Concord-$version.zip"
    if (Test-Path $zip) { Remove-Item -Force $zip }
    # entry by entry with "/" separators: Windows PowerShell 5 (Compress-Archive, ZipFile) writes "\" into entry names,
    # which the zip format does not allow
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $stream = [System.IO.File]::Open($zip, [System.IO.FileMode]::Create)
    $archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
    foreach ($f in Get-ChildItem $pack -Recurse -File) {
        $entry = $f.FullName.Substring($pack.Length + 1).Replace([char]92, [char]47)
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
    $archive.Dispose(); $stream.Dispose()
    Remove-Item -Recurse -Force $pack
    Write-Output "packaged $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
}
Remove-Item -Recurse -Force $stage
Write-Output "published $copied files to $dist ($moved in use, moved aside; $cleaned old copies sent to the Recycle Bin)"
