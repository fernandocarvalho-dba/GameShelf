# Generates Assets\icon.ico (and icon-preview.png): a stylized arcade joystick.
# Run: powershell -File make-icon.ps1
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function C([string]$hex, [int]$a = 255) {
    $c = [System.Drawing.ColorTranslator]::FromHtml($hex)
    return [System.Drawing.Color]::FromArgb($a, $c.R, $c.G, $c.B)
}

function GradBrush($x, $y, $w, $h, $c1, $c2, [float]$angle = 90) {
    $rect = New-Object System.Drawing.RectangleF($x, $y, $w, $h)
    return New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $c1, $c2, $angle)
}

# Draws the icon on a 256x256 canvas scaled to $size so small sizes stay crisp.
function Render([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($size / 256.0, $size / 256.0)

    # tile
    $tile = RoundRect 8 8 240 240 56
    $g.FillPath((GradBrush 8 8 240 240 (C '#3A4F8C') (C '#141B2E') 90), $tile)
    $g.DrawPath((New-Object System.Drawing.Pen((C '#FFFFFF' 40), 3)), $tile)

    # base shadow
    $g.FillEllipse((New-Object System.Drawing.SolidBrush((C '#000000' 90))), 46, 188, 164, 40)

    # base plate
    $plate = RoundRect 44 150 168 70 26
    $g.FillPath((GradBrush 44 150 168 70 (C '#6FB6FF') (C '#2F6FD1') 90), $plate)
    $g.DrawPath((New-Object System.Drawing.Pen((C '#FFFFFF' 70), 3)), $plate)

    # buttons on the plate
    $g.FillEllipse((GradBrush 66 172 26 26 (C '#FFE27A') (C '#F2A91E') 90), 66, 172, 26, 26)
    $g.FillEllipse((GradBrush 98 180 22 22 (C '#FFFFFF') (C '#B8C4DA') 90), 98, 180, 22, 22)
    $g.FillEllipse((GradBrush 164 176 26 26 (C '#FF8A7A') (C '#D8362A') 90), 164, 176, 26, 26)

    # shaft
    $g.FillRectangle((GradBrush 118 86 20 74 (C '#FFFFFF') (C '#9AA7C0') 0), 118, 86, 20, 74)
    # shaft socket
    $g.FillEllipse((New-Object System.Drawing.SolidBrush((C '#1B2540'))), 106, 146, 44, 18)
    $g.FillEllipse((GradBrush 106 142 44 18 (C '#C9D4EA') (C '#7D8AA8') 90), 106, 142, 44, 18)

    # ball
    $g.FillEllipse((GradBrush 82 22 92 92 (C '#FF7A5C') (C '#C4231B') 90), 82, 22, 92, 92)
    $g.DrawEllipse((New-Object System.Drawing.Pen((C '#7A0F0A' 120), 2)), 82, 22, 92, 92)
    # ball highlight
    $g.FillEllipse((New-Object System.Drawing.SolidBrush((C '#FFFFFF' 150))), 98, 32, 34, 22)

    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = Render $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    if ($s -eq 256) { $bmp.Save((Join-Path $here 'icon-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
}

# ICO container with PNG-compressed images
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
[System.IO.File]::WriteAllBytes((Join-Path $here 'icon.ico'), $out.ToArray())
"icon.ico written: " + (Get-Item (Join-Path $here 'icon.ico')).Length + " bytes"
