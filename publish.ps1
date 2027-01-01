# Publish Concord into dist\ even while a Concord MCP server runs from it.
# A running exe/dll cannot be overwritten on Windows, but it can be renamed: locked files are moved aside to
# *.old-<time> (the running server keeps its handle), the new build is copied in, and old copies that are no longer
# in use go to the Recycle Bin. New server starts use the new build.
# -Package also writes release\Concord-<version>.zip, the one download, with .NET inside (the user, 23 Dec: nothing to
# install first): concord.exe (the MCP server is concord.exe mcp) and ConcordDesktop.exe, both published --self-contained
# for -Runtime (win-x64 by default; another one is in the zip's name) into ONE folder, so the .NET files are there once
# (about 50 MB zipped; with a copy for each it was 86), the licences of .NET in licenses\dotnet\, the Claude Code plugin
# and skills, the window's readme, README, LICENSE, CHANGELOG and THIRD-PARTY-NOTICES.
# No .pdb files and no archive (tools\check-package.ps1: Nexus locked 0.2.3 for the zip inside). Everything sits in one Concord\ folder at the top of the zip.
# In that folder a person sees the two programs, the texts and plugin\, tools\ and licenses\. The other files
# (about 240) are in app\, with both programs once more: they start each other from there. The two at the top are the same
# starters, told to load app\concord.dll and app\ConcordDesktop.dll.
# The .NET inside is the runtime pack of the SDK that builds it: a .NET security fix reaches users with a new build.
# -Package -NoRuntime writes the small package instead (5 MB; it needs the .NET 10 Desktop Runtime on the PC) to
# release\small\Concord-<version>.zip. It is not a second download for people to choose from.
# dist\ is the framework-dependent build either way: the MCP server there runs on this PC's own .NET.
# The companion: when its build root is there (-BuildRoot, else CONCORD_BUILD_ROOT, else a "Build" folder beside this
# repository, holding build_plugin.ps1), -Package builds release\ConcordCompanion-<version>.zip first with
# tools\package-companion.ps1 (as 0.1.x did), and a failed build stops the package. It stays in release\ as a download of its
# own and never goes into Concord's zip. Without a build root it says so; -RequireCompanion makes that an error (the release
# pages name the companion zip: Grok p369).
# Concord Capture (companion-mo2) is not in it: it has not run in a real Mod Organizer yet (guifix2_1221).
# The button for Mod Organizer is (mo2-plugin\concord, from companion-mo2\concord): `concord connect mo2` copies it.
# -Desktop is kept for old command lines: the window is in the one download now, so it only says so.
# -SelfContained is kept for old command lines: -Package has .NET inside now.
# A package for the public is looked through for private names first (tools\check-names.ps1: CONCORD_PRIVATE_NAMES names a file
# with the words). Without that file it is refused. -Private makes a package of your own without the look; its zip says so.
# -DryRun prints the dotnet publish command lines and the zip path and stops: nothing is built, copied or removed.
param([string]$Configuration = "Release", [switch]$Package, [switch]$Desktop, [switch]$RequireCompanion, [string]$BuildRoot = $env:CONCORD_BUILD_ROOT,
    [switch]$SelfContained, [switch]$NoRuntime, [switch]$Private, [ValidateSet("win-x64", "win-x86", "win-arm64")][string]$Runtime = "win-x64", [switch]$DryRun)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dist = Join-Path $root "dist"
$stage = Join-Path $root "obj\publish-stage"
if (($SelfContained -or $NoRuntime -or $Private) -and -not $Package) { throw "-SelfContained, -NoRuntime and -Private are about the package: pass them with -Package" }
if ($SelfContained -and $NoRuntime) { throw "-SelfContained (.NET inside) and -NoRuntime (without it) are opposites" }
$mainArgs = @("publish", (Join-Path $root "src\Concord\Concord.csproj"), "-c", $Configuration, "-o", $stage, "-v", "q", "-nologo")
# the package's two publishes: .NET inside, loose files (no single file) and English only, so one copy of .NET serves both
$scArgs = @("-p:SatelliteResourceLanguages=en", "--self-contained", "true", "-r", $Runtime)
$cstage = Join-Path $root "obj\concord-stage"
$packArgs = @("publish", (Join-Path $root "src\Concord\Concord.csproj"), "-c", $Configuration, "-o", $cstage, "-v", "q", "-nologo") + $scArgs
$dstage = Join-Path $root "obj\desktop-stage"
$desktopArgs = @("publish", (Join-Path $root "src\Concord.Desktop\Concord.Desktop.csproj"), "-c", $Configuration, "-o", $dstage, "-v", "q", "-nologo")
if (-not $NoRuntime) { $desktopArgs += @("-p:PublishSingleFile=false") + $scArgs }
$version = ([xml](Get-Content (Join-Path $root "src\Concord\Concord.csproj"))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$release = Join-Path $root "release"
$own = if ($Private) { "-private" } else { "" }
$zip = if ($NoRuntime) { Join-Path $release "small\Concord-$version$own.zip" }
    elseif ($Runtime -eq "win-x64") { Join-Path $release "Concord-$version$own.zip" }
    else { Join-Path $release "Concord-$version-$Runtime$own.zip" }
if ($DryRun) {
    Write-Output "dry run: nothing is built, copied or removed"
    Write-Output ("publish: dotnet " + ($mainArgs -join " "))
    Write-Output "copy: $stage -> $dist"
    if ($Package) {
        if (-not $NoRuntime) { Write-Output ("publish: dotnet " + ($packArgs -join " ")) }
        Write-Output ("publish: dotnet " + ($desktopArgs -join " "))
        Write-Output "zip: $zip"
        if (-not $Private) { Write-Output "names: tools\check-names.ps1 looks for the words of CONCORD_PRIVATE_NAMES, and without them there is no package" }
    }
    return
}
if ($Package -and -not $Private -and -not $env:CONCORD_PRIVACY_TERMS -and -not ($env:CONCORD_PRIVATE_NAMES -and (Test-Path -LiteralPath $env:CONCORD_PRIVATE_NAMES -PathType Leaf))) {
    throw "a package for the public needs the list of private names: let CONCORD_PRIVATE_NAMES name a text file outside this repository, one word in each line. For a package of your own pass -Private"
}
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
dotnet @mainArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
$moved = 0; $copied = 0; $cleaned = 0
New-Item -ItemType Directory -Force $dist | Out-Null
$stamp = Get-Date -Format "yyyyMMddHHmmss"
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
foreach ($old in Get-ChildItem $dist -Recurse -File -Filter "*.old-*") {
    try { [System.IO.File]::Open($old.FullName, "Open", "ReadWrite", "None").Dispose() } catch { continue }
    try {
        [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($old.FullName, [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
            [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
        $cleaned++
    } catch { }
}
if ($Package) {
    $pack = Join-Path $root "obj\package-stage"
    if (Test-Path $pack) { Remove-Item -Recurse -Force $pack }
    New-Item -ItemType Directory -Force $pack, (Split-Path $zip) | Out-Null
    if ($NoRuntime) { Copy-Item (Join-Path $stage "*") $pack -Recurse }
    else {
        if (Test-Path $cstage) { Remove-Item -Recurse -Force $cstage }
        dotnet @packArgs
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish with .NET inside failed" }
        Copy-Item (Join-Path $cstage "*") $pack -Recurse
        Remove-Item -Recurse -Force $cstage
    }
    Get-ChildItem $pack -Recurse -File -Filter "*.pdb" | Remove-Item -Force
    Copy-Item (Join-Path $root "plugin") (Join-Path $pack "plugin") -Recurse
    foreach ($f in "README.md", "LICENSE", "NOTICE", "CHANGELOG.md", "THIRD-PARTY-NOTICES.md") { Copy-Item (Join-Path $root $f) $pack }
    # docs\ is not in the zip: its README shows the pictures from GitHub
    $readme = Join-Path $pack "README.md"
    [IO.File]::WriteAllText($readme, [IO.File]::ReadAllText($readme).Replace("](docs/", "](https://raw.githubusercontent.com/Dopem00/Concord/main/docs/"))
    # the window: ConcordDesktop.exe beside concord.exe, and its readme (it needs the WebView2 Runtime, checked on start).
    # Its licence is the same GPL-3.0-or-later and its other parts are in THIRD-PARTY-NOTICES.md at the top.
    if (Test-Path $dstage) { Remove-Item -Recurse -Force $dstage }
    dotnet @desktopArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of Concord Desktop failed" }
    Get-ChildItem $dstage -Recurse -File -Filter "*.pdb" | Remove-Item -Force
    # both bring .NET, the same files once. These two are small stand-ins in plain .NET and the real ones in its Desktop
    # part, with a higher version: the window's are kept
    $desktopWins = @("Microsoft.VisualBasic.dll", "System.Drawing.dll")
    foreach ($f in Get-ChildItem $dstage -Recurse -File) {
        $rel = $f.FullName.Substring($dstage.Length + 1)
        $there = Join-Path $pack $rel
        if (Test-Path $there) {
            if ((Get-FileHash $there).Hash -eq (Get-FileHash $f.FullName).Hash) { continue }
            if ($NoRuntime -or $rel -notin $desktopWins) { throw "the window's $rel would replace a file of the main files" }
        }
        New-Item -ItemType Directory -Force (Split-Path (Join-Path $pack $rel)) | Out-Null
        Copy-Item $f.FullName (Join-Path $pack $rel)
    }
    Copy-Item (Join-Path $root "src\Concord.Desktop\README-Desktop.txt"), (Join-Path $root "src\Concord.Desktop\REMOVE.txt") $pack
    if (-not $NoRuntime) {
        # .NET's own licence and notices, from the runtime packs just published (the deps file names their version)
        $packs = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE ".nuget\packages" }
        $deps = Get-Content -Raw (Join-Path $dstage "ConcordDesktop.deps.json")
        foreach ($name in "Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App") {
            if ($deps -notmatch ("runtimepack\." + [regex]::Escape("$name.Runtime.$Runtime") + "/([0-9][^""]*)")) { throw "ConcordDesktop.deps.json names no $name runtime pack" }
            $from = Join-Path $packs ("$name.Runtime.$Runtime".ToLowerInvariant() + "\" + $Matches[1])
            $texts = @(Get-ChildItem $from -File | Where-Object { $_.Name -match "^(LICENSE|THIRD-PARTY-NOTICES)(\.txt)?$" })
            if (-not ($texts | Where-Object { $_.Name -like "LICENSE*" })) { throw "no licence text in $from" }
            $to = Join-Path $pack "licenses\dotnet\$name"
            New-Item -ItemType Directory -Force $to | Out-Null
            foreach ($x in $texts) { Copy-Item $x.FullName (Join-Path $to ([System.IO.Path]::GetFileNameWithoutExtension($x.Name) + ".txt")) }
        }
    }
    Remove-Item -Recurse -Force $dstage
    # Concord Companion's MO2 archive: built here when the build root is there (a failed build throws), else only with
    # -RequireCompanion an error; checked again, and it stays in release\ as its own download, never inside Concord's zip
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
        Write-Output "$companion is a download of its own: upload it beside Concord's zip"
    } else { Write-Output "no $companion - there is no companion to upload beside this package" }
    if (-not $NoRuntime) {
        $app = Join-Path $pack "app"
        New-Item -ItemType Directory -Force $app | Out-Null
        $onTop = @("app", "plugin", "tools", "licenses", "README.md", "README-Desktop.txt", "REMOVE.txt", "LICENSE", "NOTICE", "CHANGELOG.md", "THIRD-PARTY-NOTICES.md")
        Get-ChildItem $pack | Where-Object { $_.Name -notin $onTop } | Move-Item -Destination $app
        # a starter holds the name of the file it loads, with room for a longer one (the SDK writes it the same way)
        $latin = [System.Text.Encoding]::GetEncoding(28591)
        foreach ($name in "concord", "ConcordDesktop") {
            $bytes = [System.IO.File]::ReadAllBytes((Join-Path $app "$name.exe"))
            $old = "$name.dll" + ([string][char]0) * 64
            $text = $latin.GetString($bytes)
            $at = $text.IndexOf($old, [System.StringComparison]::Ordinal)
            if ($at -lt 0 -or $text.IndexOf($old, $at + 1, [System.StringComparison]::Ordinal) -ge 0) { throw "$name.exe does not name $name.dll once" }
            $new = $latin.GetBytes("app\$name.dll")
            [System.Array]::Copy($new, 0, $bytes, $at, $new.Length)
            [System.IO.File]::WriteAllBytes((Join-Path $pack "$name.exe"), $bytes)
        }
        & (Join-Path $pack "concord.exe") help | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "the concord.exe at the top of the package does not start app\concord.dll" }
    }
    $check = Join-Path $root "tools\check-package.ps1"
    & $check $pack
    if ($LASTEXITCODE -ne 0) { throw "the package holds an archive (named above): nothing was zipped" }
    if (-not $Private) {
        & (Join-Path $root "tools\check-names.ps1") $pack -Configuration $Configuration
        if ($LASTEXITCODE -ne 0) { throw "the look for private names did not pass (see above): nothing was zipped" }
    }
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
    & $check $zip
    if ($LASTEXITCODE -ne 0) { Remove-Item -Force $zip; throw "the zip failed its check (named above) and was removed" }
    Remove-Item -Recurse -Force $pack
    Write-Output "packaged $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
}
if ($Desktop) { Write-Output "-Desktop: the window is in the one download now (-Package writes Concord-<version>.zip with it)" }
Remove-Item -Recurse -Force $stage
Write-Output "published $copied files to $dist ($moved in use, moved aside; $cleaned old copies sent to the Recycle Bin)"
