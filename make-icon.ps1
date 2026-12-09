# Genera corbolmusic.ico (multi-risoluzione, PNG interni) e un'anteprima icon-preview.png
# Disegno: quadrato arrotondato con gradiente magenta -> viola come le altre app Corbol, pentagramma tenue
# e due crome bianche unite dalla travatura.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function P([double]$x, [double]$y) { return New-Object System.Drawing.PointF ([float]$x), ([float]$y) }

# Testa di nota: ellisse inclinata con centro (cx, cy)
function Add-NoteHead($path, [double]$cx, [double]$cy, [double]$rx, [double]$ry) {
    $e = New-Object System.Drawing.Drawing2D.GraphicsPath
    $e.AddEllipse([float]($cx - $rx), [float]($cy - $ry), [float](2 * $rx), [float](2 * $ry))
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.RotateAt(-22, (P $cx $cy))
    $e.Transform($m)
    $path.AddPath($e, $false)
}

function New-IconBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    $m = [Math]::Max(0.5, $s * 0.03)
    $w = $s - 2 * $m
    $rect = New-Object System.Drawing.RectangleF $m, $m, $w, $w
    $bg = New-RoundRect $m $m $w $w ($s * 0.22)

    # Sfondo: magenta in alto a sinistra, viola in basso a destra, con il riflesso chiaro in alto come le altre
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect,
        ([System.Drawing.Color]::FromArgb(255, 236, 72, 153)),
        ([System.Drawing.Color]::FromArgb(255, 124, 58, 237)), 45.0
    $g.FillPath($grad, $bg)
    $hl = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect,
        ([System.Drawing.Color]::FromArgb(60, 255, 255, 255)),
        ([System.Drawing.Color]::FromArgb(0, 255, 255, 255)), 90.0
    $g.FillPath($hl, $bg)

    # Pentagramma tenue (solo dove si distingue)
    if ($s -ge 32) {
        $g.SetClip($bg)
        $staff = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(55, 255, 255, 255)), ([Math]::Max(1.0, $s * 0.014))
        for ($i = 0; $i -lt 5; $i++) {
            $y = $s * (0.30 + 0.105 * $i)
            $g.DrawLine($staff, (P ($s * 0.10) $y), (P ($s * 0.90) $y))
        }
        $g.ResetClip()
    }

    # Due crome unite dalla travatura: teste in basso, gambi a destra delle teste, travatura inclinata
    $rx = $s * 0.115; $ry = $s * 0.083
    $h1x = $s * 0.33; $h1y = $s * 0.72      # prima nota (più in basso)
    $h2x = $s * 0.66; $h2y = $s * 0.63      # seconda nota (più in alto)
    $stemW = [Math]::Max(1.2, $s * 0.055)
    $s1x = $h1x + $rx * 0.86; $s2x = $h2x + $rx * 0.86
    $top1 = $s * 0.27; $top2 = $s * 0.18     # cima dei gambi (la travatura sale verso destra)
    $beamH = [Math]::Max(1.5, $s * 0.10)

    $notes = New-Object System.Drawing.Drawing2D.GraphicsPath
    $notes.FillMode = 'Winding'
    Add-NoteHead $notes $h1x $h1y $rx $ry
    Add-NoteHead $notes $h2x $h2y $rx $ry
    $notes.AddRectangle((New-Object System.Drawing.RectangleF ([float]($s1x - $stemW)), ([float]$top1), ([float]$stemW), ([float]($h1y - $top1 - $ry * 0.3))))
    $notes.AddRectangle((New-Object System.Drawing.RectangleF ([float]($s2x - $stemW)), ([float]$top2), ([float]$stemW), ([float]($h2y - $top2 - $ry * 0.3))))
    $beam = [System.Drawing.PointF[]]@((P ($s1x - $stemW) $top1), (P $s2x $top2), (P $s2x ($top2 + $beamH)), (P ($s1x - $stemW) ($top1 + $beamH)))
    $notes.AddPolygon($beam)

    # Ombra morbida sotto le note per staccarle dal fondo
    if ($s -ge 24) {
        $sh = $notes.Clone()
        $mt = New-Object System.Drawing.Drawing2D.Matrix
        $mt.Translate([float]($s * 0.012), [float]($s * 0.025))
        $sh.Transform($mt)
        $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(70, 60, 10, 90))), $sh)
    }
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)), $notes)

    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $b = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $b.Dispose()
}

# Scrive il file .ico
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $pngs[$i]
    $bw.Write([byte]($s % 256)); $bw.Write([byte]($s % 256))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$d.Length); $bw.Write([UInt32]$offset)
    $offset += $d.Length
}
foreach ($d in $pngs) { $bw.Write($d) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $dir 'corbolmusic.ico'), $out.ToArray())

# Anteprima: tutte le dimensioni affiancate su sfondo chiaro e scuro
$pw = 20; foreach ($s in $sizes) { $pw += $s + 20 }
$prev = New-Object System.Drawing.Bitmap $pw, 620
$pg = [System.Drawing.Graphics]::FromImage($prev)
$pg.Clear([System.Drawing.Color]::FromArgb(245, 245, 245))
$pg.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(32, 32, 32))), 0, 310, $pw, 310)
$x = 20
foreach ($s in $sizes) {
    $b = New-IconBitmap $s
    $pg.DrawImage($b, $x, 290 - $s); $pg.DrawImage($b, $x, 600 - $s)
    $x += $s + 20; $b.Dispose()
}
$prev.Save((Join-Path $dir 'icon-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png)
Write-Output "Creati corbolmusic.ico e icon-preview.png"
