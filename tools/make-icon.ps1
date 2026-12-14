# Draws the extension icon and writes src\icon.png (128 px, shown in the
# extension list) and preview.png (200 px, shown on the details page / Marketplace).
# Run again after changing the design; -SheetPath also writes a contact sheet for checking small sizes.
param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\src'),
    [string]$SheetPath,
    [switch]$Ring
)

Add-Type -AssemblyName System.Drawing

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-RoundPen([System.Drawing.Color]$color, [float]$width) {
    $pen = New-Object System.Drawing.Pen $color, $width
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    return $pen
}

function Resize-Bitmap([System.Drawing.Bitmap]$source, [int]$size) {
    $target = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($target)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.DrawImage($source, 0, 0, $size, $size)
    $g.Dispose()
    return $target
}

# Drawn large and scaled down, which gives much cleaner edges than drawing small.
$S = 1024
$slateLight   = [System.Drawing.Color]::FromArgb(255, 49, 56, 72)
$slateDark    = [System.Drawing.Color]::FromArgb(255, 22, 25, 33)
$commentGreen = [System.Drawing.Color]::FromArgb(255, 116, 201, 107)   # the editor's comment colour, brightened
$coral        = [System.Drawing.Color]::FromArgb(255, 255, 104, 96)

$master = New-Object System.Drawing.Bitmap $S, $S, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($master)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.Clear([System.Drawing.Color]::Transparent)

# Background tile: editor-dark slate.
$tile = New-RoundedRect 0 0 $S $S 210
$gradient = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $S, $S), $slateLight, $slateDark
$g.FillPath($gradient, $tile)

if ($Ring) {
    # "//" inside a prohibition ring.
    $ink = New-RoundPen $commentGreen 84
    $g.DrawLine($ink, 385, 690, 505, 335)
    $g.DrawLine($ink, 545, 690, 665, 335)
    $g.DrawLine((New-RoundPen $slateDark 124), 280, 280, 744, 744)
    $ringPen = New-Object System.Drawing.Pen $coral, 68
    $g.DrawEllipse($ringPen, 184, 184, 656, 656)
    $g.DrawLine((New-RoundPen $coral 68), 280, 280, 744, 744)
}
else {
    # "//" in comment green, with a mute slash across it. The slash gets a dark edge so it reads as
    # lying on top of the glyph rather than as a third stroke of it.
    $ink = New-RoundPen $commentGreen 104
    $g.DrawLine($ink, 300, 745, 490, 280)
    $g.DrawLine($ink, 540, 745, 730, 280)
    $g.DrawLine((New-RoundPen $slateDark 128), 205, 250, 820, 775)
    $g.DrawLine((New-RoundPen $coral 66), 205, 250, 820, 775)
}
$g.Dispose()

New-Item -ItemType Directory -Force $OutDir | Out-Null
$outDirFull = (Resolve-Path $OutDir).Path
foreach ($target in @(@('icon.png', 128), @('preview.png', 200))) {
    $scaled = Resize-Bitmap $master $target[1]
    $scaled.Save((Join-Path $outDirFull $target[0]), [System.Drawing.Imaging.ImageFormat]::Png)
    $scaled.Dispose()
    "wrote $(Join-Path $outDirFull $target[0]) ($($target[1]) px)"
}

if ($SheetPath) {
    # 256, 128, 48, 32 and 16 px side by side on a dark and a light strip.
    $sizes = 256, 128, 48, 32, 16
    $sheet = New-Object System.Drawing.Bitmap 620, 600
    $sg = [System.Drawing.Graphics]::FromImage($sheet)
    $sg.Clear([System.Drawing.Color]::FromArgb(255, 31, 31, 31))
    $sg.FillRectangle([System.Drawing.Brushes]::WhiteSmoke, 0, 300, 620, 300)
    foreach ($rowY in 20, 320) {
        $x = 20
        foreach ($size in $sizes) {
            $scaled = Resize-Bitmap $master $size
            $sg.DrawImage($scaled, $x, $rowY, $size, $size)
            $scaled.Dispose()
            $x += $size + 24
        }
    }
    $sg.Dispose()
    $sheet.Save($SheetPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
    "wrote contact sheet $SheetPath"
}

$master.Dispose()
