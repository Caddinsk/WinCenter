# Generates high-DPI assets/logo.png (512px) and multi-resolution assets/icon.ico (256..16px)
# Uses 512px supersampled vector rendering so every size looks razor-sharp and full-sized.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$assetsDir = Join-Path $root "assets"
New-Item -ItemType Directory -Force -Path $assetsDir | Out-Null

function New-RoundedRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $d = $r * 2
  $p.AddArc($x, $y, $d, $d, 180, 90)
  $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
  $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
  $p.CloseFigure()
  return $p
}

function Render-Master512 {
  $size = 512
  $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)

  $s = [float]$size
  # Full-bleed footprint (tiny 2% inset for clean anti-aliased edge -> looks big & crisp on Taskbar/Desktop!)
  $pad = $s * 0.02
  $box = $s - ($pad * 2)
  $rad = $box * 0.23

  # 1. Deep noir obsidian squircle with subtle depth gradient
  $pathBg = New-RoundedRectPath $pad $pad $box $box $rad
  $bgRect = New-Object System.Drawing.RectangleF($pad, $pad, $box, $box)
  $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    $bgRect,
    [System.Drawing.Color]::FromArgb(255, 22, 23, 30),
    [System.Drawing.Color]::FromArgb(255, 6, 6, 9),
    135.0
  )
  $g.FillPath($bgBrush, $pathBg)

  # 2. Refined electric cyan ambient glow inside top-right + subtle bottom-left rim depth
  $g.SetClip($pathBg)
  $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
  $glowPath.AddEllipse($s * 0.18, -$s * 0.18, $s * 1.05, $s * 1.05)
  $pgb = New-Object System.Drawing.Drawing2D.PathGradientBrush($glowPath)
  $pgb.CenterColor = [System.Drawing.Color]::FromArgb(72, 0, 212, 255)
  $pgb.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 0, 212, 255))
  $g.FillPath($pgb, $glowPath)

  # Crisp micro-dot accents echoing the dot-matrix theme
  $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(65, 255, 255, 255))
  $ds = 8.0
  foreach ($pt in @(@(0.15,0.17), @(0.24,0.17), @(0.15,0.26), @(0.80,0.72), @(0.80,0.81), @(0.71,0.81))) {
    $g.FillRectangle($dotBrush, [float]($s * $pt[0]), [float]($s * $pt[1]), [float]$ds, [float]$ds)
  }
  $dotBrush.Dispose()
  $g.ResetClip()

  # 3. Clean sleek dark-silver outer border (crisp on both light and dark backgrounds)
  $rimPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(140, 120, 165, 195), 10.0)
  $g.DrawPath($rimPen, $pathBg)

  # 4. Bold, commanding geometric lightning emblem (larger proportions for instant readability!)
  $boltPts = @(
    (New-Object System.Drawing.PointF([float]($s * 0.58), [float]($s * 0.13))),
    (New-Object System.Drawing.PointF([float]($s * 0.22), [float]($s * 0.54))),
    (New-Object System.Drawing.PointF([float]($s * 0.48), [float]($s * 0.54))),
    (New-Object System.Drawing.PointF([float]($s * 0.41), [float]($s * 0.87))),
    (New-Object System.Drawing.PointF([float]($s * 0.78), [float]($s * 0.44))),
    (New-Object System.Drawing.PointF([float]($s * 0.52), [float]($s * 0.44)))
  )
  $boltPath = New-Object System.Drawing.Drawing2D.GraphicsPath
  $boltPath.AddPolygon($boltPts)

  # Soft cyan glow around bolt
  $haloPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(90, 0, 212, 255), 22.0)
  $haloPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
  $g.DrawPath($haloPen, $boltPath)
  $haloPen.Dispose()

  # Razor-sharp pure white -> crisp ice-cyan bolt fill
  $boltBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.RectangleF(0, ($s * 0.12), $s, ($s * 0.76))),
    [System.Drawing.Color]::FromArgb(255, 255, 255, 255),
    [System.Drawing.Color]::FromArgb(255, 185, 245, 255),
    90.0
  )
  $g.FillPath($boltBrush, $boltPath)

  # Signature electric cyan node
  $nodeR = $s * 0.058
  $cyanBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0, 212, 255))
  $g.FillEllipse($cyanBrush, [float]($s * 0.72 - $nodeR), [float]($s * 0.74 - $nodeR), [float]($nodeR * 2), [float]($nodeR * 2))

  $cyanBrush.Dispose(); $boltBrush.Dispose(); $boltPath.Dispose()
  $rimPen.Dispose(); $pgb.Dispose(); $glowPath.Dispose(); $bgBrush.Dispose(); $pathBg.Dispose()
  $g.Dispose()
  return $bmp
}

function Resize-HighQuality([System.Drawing.Bitmap]$src, [int]$targetSize) {
  $dst = New-Object System.Drawing.Bitmap($targetSize, $targetSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($dst)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)
  $g.DrawImage($src, 0, 0, $targetSize, $targetSize)
  $g.Dispose()
  return $dst
}

$master = Render-Master512
$logoPath = Join-Path $assetsDir "logo.png"
$master.Save($logoPath, [System.Drawing.Imaging.ImageFormat]::Png)

# Highest resolution FIRST so any loader that grabs frame 0 gets crisp 256x256!
$sizes = @(256, 128, 64, 48, 32, 24, 16)
$pngBlobs = @()
foreach ($sz in $sizes) {
  $b = Resize-HighQuality $master $sz
  $ms = New-Object System.IO.MemoryStream
  $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $pngBlobs += ,($ms.ToArray())
  $ms.Dispose(); $b.Dispose()
}
$master.Dispose()

$icoPath = Join-Path $assetsDir "icon.ico"
$fs = New-Object System.IO.FileStream($icoPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $sz = $sizes[$i]
  $bytes = $pngBlobs[$i]
  $dim = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
  $bw.Write($dim)
  $bw.Write($dim)
  $bw.Write([byte]0)
  $bw.Write([byte]0)
  $bw.Write([uint16]1)
  $bw.Write([uint16]32)
  $bw.Write([uint32]$bytes.Length)
  $bw.Write([uint32]$offset)
  $offset += $bytes.Length
}
for ($i = 0; $i -lt $sizes.Count; $i++) { $bw.Write($pngBlobs[$i]) }
$bw.Close(); $fs.Close()

Write-Output "Generated crisp 512px logo.png + 256..16px icon.ico ($( (Get-Item $icoPath).Length ) bytes)"
