# Zeichnet das App-Icon (Pommestuete) und schreibt app\app.ico mit mehreren Groessen (PNG-Eintraege).
# Nur noetig, wenn das Icon geaendert werden soll; app.ico liegt im Repo.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$out = Join-Path $root 'app\app.ico'

function New-IconPng([int]$n) {
    $bmp = New-Object Drawing.Bitmap($n, $n, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([Drawing.Color]::Transparent)
    $s = $n / 64.0
    function Pt([double]$x, [double]$y) { New-Object Drawing.PointF(($x * $s), ($y * $s)) }
    # Hintergrund: abgerundetes dunkles Quadrat
    $r = 12 * $s; $w = $n - 1
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, 2 * $r, 2 * $r, 180, 90); $path.AddArc($w - 2 * $r, 0, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($w - 2 * $r, $w - 2 * $r, 2 * $r, 2 * $r, 0, 90); $path.AddArc(0, $w - 2 * $r, 2 * $r, 2 * $r, 90, 90); $path.CloseFigure()
    $bg = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(43, 45, 49)); $g.FillPath($bg, $path)
    # Pommes (gelbe Staebchen, leicht gefaechert)
    $fry = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(250, 196, 60))
    $fryDark = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(232, 160, 36))
    $sticks = @(
        @(14, 16, 21, 14, 26, 40, 19, 40), @(24, 9, 31, 9, 31, 40, 25, 40), @(33, 12, 40, 13, 38, 40, 32, 40),
        @(42, 17, 49, 20, 44, 40, 38, 40), @(19, 22, 24, 21, 27, 40, 22, 40), @(37, 20, 42, 21, 40, 40, 35, 40)
    )
    for ($i = 0; $i -lt $sticks.Count; $i++) {
        $p = $sticks[$i]
        $pts = [Drawing.PointF[]]@((Pt $p[0] $p[1]), (Pt $p[2] $p[3]), (Pt $p[4] $p[5]), (Pt $p[6] $p[7]))
        $g.FillPolygon($(if ($i -ge 4) { $fryDark } else { $fry }), $pts)
    }
    # Tuete (rot, nach unten schmaler) mit hellem Streifen
    $red = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(218, 55, 60))
    $g.FillPolygon($red, [Drawing.PointF[]]@((Pt 13 32), (Pt 51 32), (Pt 45 56), (Pt 19 56)))
    $light = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(240, 110, 112))
    $g.FillPolygon($light, [Drawing.PointF[]]@((Pt 28.5 32), (Pt 35.5 32), (Pt 34.5 56), (Pt 29.5 56)))
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($n in $sizes) { , (New-IconPng $n) }
$fs = [IO.File]::Create($out)
$bw = New-Object IO.BinaryWriter($fs)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $n = $sizes[$i]; $len = $pngs[$i].Length
    $bw.Write([byte]$(if ($n -ge 256) { 0 } else { $n })); $bw.Write([byte]$(if ($n -ge 256) { 0 } else { $n }))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Dispose(); $fs.Dispose()
Write-Host "$out geschrieben ($($sizes -join ', ') px)"
