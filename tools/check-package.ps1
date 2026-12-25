# No archive inside the package: Nexus locks a file that holds one (the 0.2.3 zip, 25 Dec 2026, for companion\ConcordCompanion-0.2.3.zip).
# check-package.ps1 PATH: a folder or a finished .zip. Names every archive in it and ends with 1; ends with 0 when there is none.
# It looks at the name and at the first bytes, so a renamed archive is found too. Changes nothing. publish.ps1 -Package runs it
# on the folder before it zips, and on the zip.
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = "Stop"
$ends = @(".zip", ".7z", ".rar", ".gz", ".cab", ".bsa", ".ba2", ".tar", ".tgz", ".bz2", ".xz", ".zst", ".fomod")
# the first bytes of zip, 7z, rar, gz, cab, bsa, ba2, xz, bz2 and zst; a tar has its mark at byte 257
$starts = @("504B0304", "504B0506", "377ABCAF271C", "526172211A07", "1F8B08", "4D534346", "42534100", "42544458", "FD377A585A00", "425A68", "28B52FFD")
function Test-Archive([string]$name, [System.IO.Stream]$stream) {
    if ([System.IO.Path]::GetExtension($name) -in $ends) { return $true }
    $bytes = New-Object byte[] 262
    $n = 0
    while ($n -lt 262 -and ($got = $stream.Read($bytes, $n, 262 - $n)) -gt 0) { $n += $got }
    if ($n -eq 262 -and [System.Text.Encoding]::ASCII.GetString($bytes, 257, 5) -ceq "ustar") { return $true }
    $hex = [System.BitConverter]::ToString($bytes, 0, [Math]::Min($n, 8)).Replace("-", "")
    foreach ($s in $starts) { if ($hex.StartsWith($s, [System.StringComparison]::Ordinal)) { return $true } }
    return $false
}
$found = @()
$looked = 0
$full = (Resolve-Path -LiteralPath $Path).ProviderPath
if (Test-Path -LiteralPath $full -PathType Container) {
    foreach ($f in Get-ChildItem -LiteralPath $full -Recurse -File -Force) {
        $looked++
        $s = [System.IO.File]::OpenRead($f.FullName)
        try { if (Test-Archive $f.Name $s) { $found += $f.FullName.Substring($full.Length).TrimStart("\") } } finally { $s.Dispose() }
    }
} else {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($full)
    try {
        foreach ($e in $archive.Entries) {
            if ($e.FullName.EndsWith("/")) { continue }
            $looked++
            $s = $e.Open()
            try { if (Test-Archive $e.Name $s) { $found += $e.FullName } } finally { $s.Dispose() }
        }
    } finally { $archive.Dispose() }
}
if ($looked -eq 0) { Write-Output "nothing to look at in $Path"; exit 1 }
if ($found.Count -gt 0) {
    Write-Output "an archive inside the package, Nexus locks such a file:"
    $found | ForEach-Object { Write-Output "  $_" }
    exit 1
}
Write-Output "no archive among $looked files"
exit 0
