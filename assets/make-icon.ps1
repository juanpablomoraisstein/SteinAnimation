# Generates assets/SteinAnimation.ico (multi-resolution, PNG-compressed frames) and assets/icon-256.png.
# Run from the repository root: powershell -ExecutionPolicy Bypass -File assets/make-icon.ps1
Add-Type -AssemblyName System.Drawing

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0

    # Rounded square background with a violet-to-teal gradient.
    $r = 56 * $s
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $r, $r, 180, 90)
    $path.AddArc($size - $r - 1, 0, $r, $r, 270, 90)
    $path.AddArc($size - $r - 1, $size - $r - 1, $r, $r, 0, 90)
    $path.AddArc(0, $size - $r - 1, $r, $r, 90, 90)
    $path.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 107, 78, 255)), ([System.Drawing.Color]::FromArgb(255, 0, 183, 195)), 60.0
    $g.FillPath($bg, $path)

    # Genie shape: a window at the top whose sides curve down into a narrow point.
    $genie = New-Object System.Drawing.Drawing2D.GraphicsPath
    $top = 52 * $s; $left = 52 * $s; $right = 204 * $s; $bottom = 212 * $s
    $tipL = 128 * $s - 10 * $s; $tipR = 128 * $s + 10 * $s
    $genie.StartFigure()
    $genie.AddLine($left, $top, $right, $top)
    $genie.AddBezier($right, $top, $right, 140 * $s, $tipR, 130 * $s, $tipR, $bottom)
    $genie.AddLine($tipR, $bottom, $tipL, $bottom)
    $genie.AddBezier($tipL, $bottom, $tipL, 130 * $s, $left, 140 * $s, $left, $top)
    $genie.CloseFigure()
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(245, 255, 255, 255))
    $g.FillPath($white, $genie)

    # Title bar band.
    $band = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 107, 78, 255))
    $g.FillRectangle($band, $left, $top, $right - $left, 22 * $s)
    # Taskbar line.
    $bar = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(200, 255, 255, 255))
    $g.FillRectangle($bar, 88 * $s, 220 * $s, 80 * $s, 10 * $s)
    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @()
foreach ($size in $sizes) {
    $bmp = New-IconBitmap $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256) { $bmp.Save((Join-Path $PSScriptRoot "icon-256.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    $pngs += , $ms.ToArray()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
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
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "SteinAnimation.ico"), $out.ToArray())
Write-Output "Icon written."
