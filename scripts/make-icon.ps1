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

    # Keyboard body: dark shell
    $body = New-RoundedPath (10 * $s) (52 * $s) (236 * $s) (152 * $s) (44 * $s) (44 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 32, 38, 52))), $body)

    # Keys: three rows over a space bar; small sizes get fewer, larger keys so they stay readable
    $cols = if ($size -ge 48) { 5 } elseif ($size -ge 24) { 4 } else { 3 }
    $rows = if ($size -ge 24) { 2 } else { 1 }
    $left = 30.0; $top = 70.0; $width = 196.0; $gap = if ($size -ge 48) { 10.0 } else { 14.0 }
    $rowH = if ($rows -eq 2) { 34.0 } else { 62.0 }
    $keyW = ($width - $gap * ($cols - 1)) / $cols
    $blue = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 70, 150, 245))
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $round = [Math]::Max(1.0, 12 * $s)
    for ($r = 0; $r -lt $rows; $r++) {
        for ($c = 0; $c -lt $cols; $c++) {
            $key = New-RoundedPath (($left + $c * ($keyW + $gap)) * $s) (($top + $r * ($rowH + $gap)) * $s) ($keyW * $s) ($rowH * $s) $round $round
            $brush = if ($r -eq 0 -and $c -eq $cols - 1) { $white } else { $blue }   # one key stands out: the remapped one
            $g.FillPath($brush, $key)
        }
    }
    $spaceTop = $top + $rows * ($rowH + $gap)
    $space = New-RoundedPath (($left + $keyW + $gap) * $s) ($spaceTop * $s) (($width - 2 * ($keyW + $gap)) * $s) ((186 - $spaceTop) * $s) $round $round
    $g.FillPath($blue, $space)
    if ($size -ge 48) {
        $g.FillPath($blue, (New-RoundedPath ($left * $s) ($spaceTop * $s) ($keyW * $s) ((186 - $spaceTop) * $s) $round $round))
        $g.FillPath($blue, (New-RoundedPath (($left + $width - $keyW) * $s) ($spaceTop * $s) ($keyW * $s) ((186 - $spaceTop) * $s) $round $round))
    }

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
