# Draws Veneer's logo (mark 1: a white rounded V on a rounded square with a diagonal Sage gradient) into
# src/Veneer.App/veneer.ico, or into one PNG with -Png (e.g. docs/logo.png). Original artwork, MIT like the code.
# The geometry (a 64-unit box) and the Sage colors must stay in step with src/Veneer.App/BrandMark.cs and
# IdentityPalette (Veneer.Core), which draw the same mark in the app.
# Usage (from the repository root):
#   pwsh -File tools/app-icon/make-icon.ps1
#   pwsh -File tools/app-icon/make-icon.ps1 -Png docs/logo.png -Size 256
param(
    [string]$Out = (Join-Path $PSScriptRoot '../../src/Veneer.App/veneer.ico'),
    [string]$Png,
    [int]$Size = 256)

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function New-IconImage([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 64.0
    # Rounded square x = 2..62, radius 16.
    $x = 2 * $k; $w = 60 * $k; $d = 32 * $k
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $x, $d, $d, 180, 90); $path.AddArc($x + $w - $d, $x, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $x + $w - $d, $d, $d, 0, 90); $path.AddArc($x, $x + $w - $d, $d, $d, 90, 90); $path.CloseFigure()
    # Sage: #55A098 top left to #3F857E bottom right (IdentityPalette, tone style).
    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0, 0)), ([System.Drawing.PointF]::new($s, $s)),
        ([System.Drawing.Color]::FromArgb(255, 0x55, 0xA0, 0x98)), ([System.Drawing.Color]::FromArgb(255, 0x3F, 0x85, 0x7E))
    $g.FillPath($fill, $path)
    # The V: (21,22) to (32,44) to (43,22), stroke 5 with round ends, never thinner than 1.6 px.
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([float][Math]::Max(1.6, 5 * $k))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new(21 * $k, 22 * $k), [System.Drawing.PointF]::new(32 * $k, 44 * $k), [System.Drawing.PointF]::new(43 * $k, 22 * $k)))
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pen.Dispose(); $fill.Dispose(); $path.Dispose(); $g.Dispose(); $bmp.Dispose()
    return , $ms.ToArray()
}

function Resolve-Out([string]$p) { Resolve-Path -LiteralPath (Split-Path $p) | Join-Path -ChildPath (Split-Path $p -Leaf) }

if ($Png) {
    $bytes = New-IconImage $Size
    [System.IO.File]::WriteAllBytes((Resolve-Out $Png), $bytes)
    '{0} {1:N0} KB' -f (Split-Path $Png -Leaf), ($bytes.Length / 1KB)
    return
}

# An .ico file with PNG-compressed images (supported since Windows Vista).
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = $sizes | ForEach-Object { , (New-IconImage $_) }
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
[System.IO.File]::WriteAllBytes((Resolve-Out $Out), $file.ToArray())
'{0} {1:N0} KB' -f (Split-Path $Out -Leaf), ($file.Length / 1KB)
