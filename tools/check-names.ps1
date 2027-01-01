# A public package carries no name of anybody's own mod list. Usage: check-names.ps1 FOLDER
# The words to look for stand in a text file outside this repository, one in each line ("#" starts a note), and the
# environment variable CONCORD_PRIVATE_NAMES names that file (tests\PrivateNames.cs; CONCORD_PRIVACY_TERMS="one;two" works too).
# Two tests look for them: in the programs in FOLDER, and in the source beside this script, disguised spellings too. Exit 1 when one is there, and also when the test had no words: then nobody looked.
# -Tests FILE: a built Concord.Tests.dll to run instead of building it. Changes nothing. publish.ps1 -Package runs it.
param([Parameter(Mandatory = $true)][string]$Folder, [string]$Tests, [string]$Configuration = "Release")
$ErrorActionPreference = "Stop"
$test = "_carry_no_private_names"
$env:CONCORD_PUBLIC_BINARIES = (Resolve-Path -LiteralPath $Folder).Path
try {
    if ($Tests) { $said = & dotnet $Tests $test | Out-String }
    else { $said = & dotnet run --project (Join-Path $PSScriptRoot "..\tests\Concord.Tests") -c $Configuration -- $test | Out-String }
    $code = $LASTEXITCODE
} finally { Remove-Item Env:\CONCORD_PUBLIC_BINARIES }
if ($code -eq 0 -and $said -match "(?m)^2 passed, 0 failed, of 2\s*$") { Write-Output "no private name in $Folder"; exit 0 }
Write-Output $said.Trim()
Write-Output "not for the public: the look for private names found one or did not happen (see above)"
exit 1
