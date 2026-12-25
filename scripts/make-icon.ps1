# Generates assets/app.ico (16-256 px) from vector drawing code. Run once; the .ico is committed.
param([string]$Out = (Join-Path $PSScriptRoot '..\assets\app.ico'))

Add-Type -AssemblyName System.Drawing

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$rTop, [single]$rBottom) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, $rTop, $rTop, 180, 90); $p.AddArc($x + $w - $rTop, $y, $rTop, $rTop, 270, 90)
    $p.AddArc($x + $w - $rBottom, $y + $h - $rBottom, $rBottom, $rBottom, 0, 90); $p.AddArc($x, $y + $h - $rBottom, $rBottom, $rBottom, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0

    # Mouse body: dark shell
    $body = New-RoundedPath (62 * $s) (14 * $s) (132 * $s) (228 * $s) (128 * $s) (132 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 32, 38, 52))), $body)

    # Inner surface: blue gradient
    $inner = New-RoundedPath (74 * $s) (26 * $s) (108 * $s) (204 * $s) (106 * $s) (108 * $s)
    $rect = New-Object System.Drawing.RectangleF (74 * $s), (26 * $s), (108 * $s), (204 * $s)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 86, 170, 255)), ([System.Drawing.Color]::FromArgb(255, 38, 104, 214)), 90.0
    $g.FillPath($grad, $inner)

    # Button split and the line under the buttons
    $dark = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 32, 38, 52)), ([Math]::Max(1.2, 9 * $s))
    $g.DrawLine($dark, 128 * $s, 26 * $s, 128 * $s, 112 * $s)
    if ($size -ge 32) { $g.DrawLine($dark, 74 * $s, 112 * $s, 182 * $s, 112 * $s) }

    # Wheel
    $wheelBack = New-RoundedPath (111 * $s) (44 * $s) (34 * $s) (58 * $s) (30 * $s) (30 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 32, 38, 52))), $wheelBack)
    $wheel = New-RoundedPath (119 * $s) (52 * $s) (18 * $s) (42 * $s) (16 * $s) (16 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 255, 255))), $wheel)

    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @()
foreach ($sz in $sizes) {
    $bmp = New-IconBitmap $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $images += , $ms.ToArray()
    $bmp.Dispose()
}

$fs = [System.IO.File]::Create((Resolve-Path -LiteralPath (Split-Path $Out) | ForEach-Object { Join-Path $_ (Split-Path $Out -Leaf) }))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $dim = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([Byte]$dim); $bw.Write([Byte]$dim); $bw.Write([Byte]0); $bw.Write([Byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$images[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Close()

# Also export a PNG for the README
$png = New-IconBitmap 256
$png.Save((Join-Path (Split-Path $Out) 'icon-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$png.Dispose()
Write-Host "Icon written to $Out"
