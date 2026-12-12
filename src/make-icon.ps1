# Draws icon.ico (arrow pressing into a folder). Optional -Preview writes a PNG sheet.
param([string]$Preview)
Add-Type -AssemblyName System.Drawing

function New-RoundRect($x, $y, $w, $h, $r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return , $p
}

function New-Brush($hex) { New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($hex)) }
function New-Gradient($top, $bottom, $c1, $c2) {
    New-Object Drawing.Drawing2D.LinearGradientBrush((New-Object Drawing.PointF(0, $top)), (New-Object Drawing.PointF(0, $bottom)),
        [Drawing.ColorTranslator]::FromHtml($c1), [Drawing.ColorTranslator]::FromHtml($c2))
}

# Master drawing: an arrow pressing into a folder (256-unit canvas at 4x)
$big = New-Object Drawing.Bitmap 1024, 1024
$g = [Drawing.Graphics]::FromImage($big)
$g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.ScaleTransform(4, 4)

# Folder back, paper, front
$g.FillPath((New-Brush '#0B4FA8'), (New-RoundRect 16 70 110 70 18))
$g.FillPath((New-Brush '#0B4FA8'), (New-RoundRect 16 88 224 130 18))
$g.FillPath((New-Brush '#FFFFFF'), (New-RoundRect 34 100 188 90 10))
$g.FillPath((New-Gradient 118 242 '#45B4FF' '#1467D6'), (New-RoundRect 8 120 240 120 24))

# Arrow with a white outline, plus two speed bars above it
$arrow = New-Object 'Drawing.PointF[]' 7
$n = 0
foreach ($p in @(104, 74), @(152, 74), @(152, 138), @(190, 138), @(128, 206), @(66, 138), @(104, 138)) { $arrow[$n++] = New-Object Drawing.PointF($p[0], $p[1]) }
$outline = New-Object Drawing.Pen([Drawing.Color]::White, 26); $outline.LineJoin = 'Round'
$edge = New-Object Drawing.Pen((New-Gradient 60 220 '#FFC533' '#FF8A1F'), 8); $edge.LineJoin = 'Round'
$fill = New-Gradient 60 220 '#FFC533' '#FF8A1F'
$g.DrawPolygon($outline, $arrow); $g.FillPolygon($fill, $arrow); $g.DrawPolygon($edge, $arrow)
$g.FillPath((New-Brush '#FFC533'), (New-RoundRect 100 14 56 12 6))
$g.FillPath((New-Brush '#FFC533'), (New-RoundRect 100 36 56 16 7))
$g.Dispose()

function Resize-Master($size) {
    $b = New-Object Drawing.Bitmap $size, $size
    $q = [Drawing.Graphics]::FromImage($b)
    $q.InterpolationMode = 'HighQualityBicubic'; $q.PixelOffsetMode = 'HighQuality'
    $q.DrawImage($big, 0, 0, $size, $size); $q.Dispose()
    return $b
}

# 256px is stored as PNG, smaller sizes as classic 32-bit bitmaps (WinForms cannot draw small PNG entries)
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$blobs = foreach ($s in $sizes) {
    $b = Resize-Master $s
    $m = New-Object IO.MemoryStream
    if ($s -eq 256) { $b.Save($m, [Drawing.Imaging.ImageFormat]::Png) }
    else {
        $w = New-Object IO.BinaryWriter $m
        $mask = [int]([Math]::Ceiling($s / 32) * 4 * $s)
        $w.Write([int]40); $w.Write([int]$s); $w.Write([int](2 * $s)); $w.Write([int16]1); $w.Write([int16]32)
        $w.Write([int]0); $w.Write([int](4 * $s * $s + $mask)); 1..4 | ForEach-Object { $w.Write([int]0) }
        for ($y = $s - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $s; $x++) { $w.Write($b.GetPixel($x, $y).ToArgb()) } }
        $w.Write((New-Object byte[] $mask)); $w.Flush()
    }
    , $m.ToArray()
}
$out = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $out
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $w.Write([byte]($sizes[$i] % 256)); $w.Write([byte]($sizes[$i] % 256)); $w.Write([int16]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$blobs[$i].Length); $w.Write([int]$offset)
    $offset += $blobs[$i].Length
}
foreach ($b in $blobs) { $w.Write([byte[]]$b) }
$w.Flush()
[IO.File]::WriteAllBytes("$PSScriptRoot\icon.ico", $out.ToArray())

if ($Preview) {
    $sheet = New-Object Drawing.Bitmap 480, 280
    $q = [Drawing.Graphics]::FromImage($sheet); $q.Clear([Drawing.Color]::White); $x = 10
    foreach ($s in 256, 64, 48, 32, 16) { $q.DrawImage((Resize-Master $s), $x, 10, $s, $s); $x += $s + 10 }
    $sheet.Save($Preview)
}
