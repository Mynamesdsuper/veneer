# Signs a release that the Release workflow left as a draft: downloads its zip, checks it against the
# .sha256 the workflow wrote, signs it with the key on this PC and uploads the .sig to the same draft.
# Usage: pwsh -File tools/release-signing/sign-release.ps1 v0.2.0 [-Key <key file>]
param(
    [Parameter(Mandatory)][string]$Tag,
    [string]$Key
)
$ErrorActionPreference = 'Stop'
if ($Tag -notmatch '^v(\d+\.\d+\.\d+)$') { throw "Tag '$Tag' is not vMAJOR.MINOR.PATCH" }
$zip = "Veneer-$($Matches[1])-win-x64.zip"
$work = Join-Path ([IO.Path]::GetTempPath()) "veneer-sign-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $work | Out-Null
try {
    gh release download $Tag --pattern $zip --pattern "$zip.sha256" --dir $work
    if ($LASTEXITCODE) { throw "could not download $zip from release $Tag" }
    $expected = ((Get-Content (Join-Path $work "$zip.sha256") -Raw) -split '\s+')[0]
    $actual = (Get-FileHash (Join-Path $work $zip) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expected -ne $actual) { throw "$zip does not match its .sha256: $actual, expected $expected" }

    $signArgs = @('sign', (Join-Path $work $zip))
    if ($Key) { $signArgs += $Key }
    dotnet run --project $PSScriptRoot -c Release -- @signArgs
    if ($LASTEXITCODE) { throw 'signing failed' }

    gh release upload $Tag (Join-Path $work "$zip.sig") --clobber
    if ($LASTEXITCODE) { throw "could not upload $zip.sig to release $Tag" }
    Write-Host "Done: $zip.sig is on release $Tag. Check the release page, then publish it."
}
finally {
    Remove-Item -Recurse -Force $work
}
