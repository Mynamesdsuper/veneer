# Makes the two static Nunito weights Veneer ships (src/Veneer.App/Fonts) from the official variable font.
# Upstream (googlefonts/nunito) publishes only the variable font, and WPF reads only its default instance, so the
# Regular (400) and SemiBold (600) instances are cut with fontTools. Nunito is SIL OFL 1.1 with no Reserved Font
# Name, so the instances keep the name. fontTools lives in a throwaway venv under %TEMP%: nothing is installed.
# Usage (from the repository root): pwsh -File tools/fonts/make-nunito.ps1
param([string]$Out = (Join-Path $PSScriptRoot '../../src/Veneer.App/Fonts'))
$ErrorActionPreference = 'Stop'

$commit = '8c6a9bb9732545b9ed53f29ec5e1ab0ff53c4e6f' # googlefonts/nunito main, 2025-02-26
$files = @{
    'fonts/variable/Nunito%5Bwght%5D.ttf' = @{ Name = 'Nunito-wght.ttf'; Sha256 = 'BB55A5CA5C2042335B3991AF27C4D0705D0EF41CAC6164AC737FD8F2A1E85207' }
    'OFL.txt'                             = @{ Name = 'OFL.txt'; Sha256 = '580DF76C95A1EC5AB878CEB25BB3D85C6A076804E9C970C8C6972AEA775FDF65' }
}

$work = Join-Path ([IO.Path]::GetTempPath()) "veneer-nunito-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    foreach ($path in $files.Keys) {
        $file = Join-Path $work $files[$path].Name
        Invoke-WebRequest "https://raw.githubusercontent.com/googlefonts/nunito/$commit/$path" -OutFile $file
        $hash = (Get-FileHash $file -Algorithm SHA256).Hash
        if ($hash -ne $files[$path].Sha256) { throw "$path changed upstream: SHA-256 $hash" }
    }

    python -m venv (Join-Path $work 'venv')
    $py = Join-Path $work 'venv/Scripts/python.exe'
    & $py -m pip install --quiet --disable-pip-version-check fonttools==4.55.3
    New-Item -ItemType Directory -Force $Out | Out-Null
    foreach ($weight in @(@{ Value = 400; Name = 'Regular' }, @{ Value = 600; Name = 'SemiBold' })) {
        & $py -m fontTools.varLib.instancer (Join-Path $work 'Nunito-wght.ttf') "wght=$($weight.Value)" --update-name-table `
            --output (Join-Path $Out "Nunito-$($weight.Name).ttf")
        if ($LASTEXITCODE -ne 0) { throw "instancer failed for $($weight.Name)" }
    }
    Copy-Item (Join-Path $work 'OFL.txt') (Join-Path $Out 'OFL.txt') -Force
    Get-ChildItem $Out | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.Name }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
