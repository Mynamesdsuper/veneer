# Packs the pictures of Veneer's logo into src/Veneer.App/veneer.ico and copies the largest to docs/logo.png. The app draws
# them (src/Veneer.App/BrandMark.cs, the only drawing of the logo). Original artwork, MIT like the code.
# Usage (from the repository root): draw them with a Debug build, then pack them:
#   Veneer.App.exe --keep-taskbar --self-test "logo:C|/some/folder,quit"
#   pwsh -File tools/app-icon/make-icon.ps1 -From C:/some/folder
param([Parameter(Mandatory)][string]$From)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$From = Resolve-Path -LiteralPath $From

# An .ico file with PNG-compressed images (supported since Windows Vista).
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = $sizes | ForEach-Object { , [System.IO.File]::ReadAllBytes((Join-Path $From "logo-$_.png")) }
$file = New-Object System.IO.MemoryStream
$wr = New-Object System.IO.BinaryWriter $file
$wr.Write([uint16]0); $wr.Write([uint16]1); $wr.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $images[$i].Length
    $wr.Write([byte]($sz % 256)); $wr.Write([byte]($sz % 256)); $wr.Write([byte]0); $wr.Write([byte]0)
    $wr.Write([uint16]1); $wr.Write([uint16]32); $wr.Write([uint32]$len); $wr.Write([uint32]$offset)
    $offset += $len
}
foreach ($img in $images) { $wr.Write($img) }
$wr.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $root 'src/Veneer.App/veneer.ico'), $file.ToArray())
Copy-Item (Join-Path $From 'logo-256.png') (Join-Path $root 'docs/logo.png')
'veneer.ico {0:N0} KB, logo.png {1:N0} KB' -f ($file.Length / 1KB), ($images[-1].Length / 1KB)
