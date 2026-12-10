param(
    [string]$OutPng = (Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) 'assets\logo.png'),
    [string]$OutIco = (Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) 'assets\app.ico')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$outDir = Split-Path -Parent $OutPng
if (-not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

function New-RoundedRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-RadialGlowBrush([float]$cx, [float]$cy, [float]$r, [System.Drawing.Color]$centerColor) {
    $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
    $gp.AddEllipse($cx - $r, $cy - $r, $r * 2, $r * 2)
    $pgb = New-Object System.Drawing.Drawing2D.PathGradientBrush($gp)
    $pgb.CenterColor = $centerColor
    $pgb.SurroundColors = @([System.Drawing.Color]::FromArgb(0, $centerColor.R, $centerColor.G, $centerColor.B))
    $gp.Dispose()
    return $pgb
}

$hi = New-Object System.Drawing.Bitmap(1024, 1024, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
try {
    $g = [System.Drawing.Graphics]::FromImage($hi)
    try {
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

        # 1. Rounded-squircle dark metallic obsidian badge
        $badgeRect = New-Object System.Drawing.RectangleF(28, 28, 968, 968)
        $badgePath = New-RoundedRectPath $badgeRect.X $badgeRect.Y $badgeRect.Width $badgeRect.Height 220
        try {
            $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
                (New-Object System.Drawing.PointF(120, 40)),
                (New-Object System.Drawing.PointF(920, 984)),
                [System.Drawing.Color]::FromArgb(255, 34, 40, 56),
                [System.Drawing.Color]::FromArgb(255, 12, 14, 20))
            try {
                $g.FillPath($bgBrush, $badgePath)
            } finally {
                $bgBrush.Dispose()
            }

            $g.SetClip($badgePath)

            # Subtle split ambient glows inside the badge
            $amberGlow = New-RadialGlowBrush 320 512 420 ([System.Drawing.Color]::FromArgb(46, 245, 158, 11))
            try {
                $g.FillEllipse($amberGlow, -100, 92, 840, 840)
            } finally {
                $amberGlow.Dispose()
            }

            $emeraldGlow = New-RadialGlowBrush 704 512 420 ([System.Drawing.Color]::FromArgb(46, 34, 197, 94))
            try {
                $g.FillEllipse($emeraldGlow, 284, 92, 840, 840)
            } finally {
                $emeraldGlow.Dispose()
            }

            # Top subtle specular sheen
            $sheenBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
                (New-Object System.Drawing.PointF(512, 28)),
                (New-Object System.Drawing.PointF(512, 460)),
                [System.Drawing.Color]::FromArgb(28, 255, 255, 255),
                [System.Drawing.Color]::FromArgb(0, 255, 255, 255))
            try {
                $g.FillRectangle($sheenBrush, 28, 28, 968, 432)
            } finally {
                $sheenBrush.Dispose()
            }

            # 2. Dual power-mode split ring (radius 325, stroke 42)
            $ringRect = New-Object System.Drawing.RectangleF(187, 187, 650, 650)

            # Soft outer bloom behind left & right arcs
            $leftBloomPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(55, 245, 158, 11), 76)
            $leftBloomPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $leftBloomPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            try {
                $g.DrawArc($leftBloomPen, $ringRect, 122, 116)
            } finally {
                $leftBloomPen.Dispose()
            }

            $rightBloomPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(55, 34, 197, 94), 76)
            $rightBloomPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $rightBloomPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            try {
                $g.DrawArc($rightBloomPen, $ringRect, 302, 116)
            } finally {
                $rightBloomPen.Dispose()
            }

            # Crisp left amber arc
            $leftGrad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
                (New-Object System.Drawing.PointF(187, 220)),
                (New-Object System.Drawing.PointF(420, 820)),
                [System.Drawing.Color]::FromArgb(255, 252, 211, 77),
                [System.Drawing.Color]::FromArgb(255, 245, 158, 11))
            $leftPen = New-Object System.Drawing.Pen($leftGrad, 42)
            $leftPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $leftPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            try {
                $g.DrawArc($leftPen, $ringRect, 122, 116)
            } finally {
                $leftPen.Dispose()
                $leftGrad.Dispose()
            }

            # Crisp right emerald arc
            $rightGrad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
                (New-Object System.Drawing.PointF(604, 220)),
                (New-Object System.Drawing.PointF(837, 820)),
                [System.Drawing.Color]::FromArgb(255, 110, 231, 183),
                [System.Drawing.Color]::FromArgb(255, 34, 197, 94))
            $rightPen = New-Object System.Drawing.Pen($rightGrad, 42)
            $rightPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $rightPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            try {
                $g.DrawArc($rightPen, $ringRect, 302, 116)
            } finally {
                $rightPen.Dispose()
                $rightGrad.Dispose()
            }

            # 3. Centerpiece geometric katana-lightning blade
            [System.Drawing.PointF[]]$bladePts = @(
                (New-Object System.Drawing.PointF(628, 175)),
                (New-Object System.Drawing.PointF(364, 524)),
                (New-Object System.Drawing.PointF(504, 524)),
                (New-Object System.Drawing.PointF(396, 849)),
                (New-Object System.Drawing.PointF(660, 496)),
                (New-Object System.Drawing.PointF(520, 496))
            )

            # Soft drop shadow
            $shadowPts = @()
            foreach ($pt in $bladePts) {
                $shadowPts += (New-Object System.Drawing.PointF(($pt.X + 8), ($pt.Y + 14)))
            }
            $shadowBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(140, 0, 0, 0))
            try {
                $g.FillPolygon($shadowBrush, $shadowPts)
            } finally {
                $shadowBrush.Dispose()
            }

            # Main blade gradient fill (bright amber-white to emerald-silver)
            $bladeGrad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
                (New-Object System.Drawing.PointF(364, 512)),
                (New-Object System.Drawing.PointF(660, 512)),
                [System.Drawing.Color]::FromArgb(255, 254, 240, 138),
                [System.Drawing.Color]::FromArgb(255, 167, 243, 208))
            try {
                $g.FillPolygon($bladeGrad, $bladePts)
            } finally {
                $bladeGrad.Dispose()
            }

            # Right-side crisp metallic bevel facet for 3D katana edge sharpness
            [System.Drawing.PointF[]]$facetPts = @(
                (New-Object System.Drawing.PointF(628, 175)),
                (New-Object System.Drawing.PointF(514, 510)),
                (New-Object System.Drawing.PointF(396, 849)),
                (New-Object System.Drawing.PointF(660, 496)),
                (New-Object System.Drawing.PointF(520, 496))
            )
            $facetBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(95, 255, 255, 255))
            try {
                $g.FillPolygon($facetBrush, $facetPts)
            } finally {
                $facetBrush.Dispose()
            }

            # Gleaming white-silver central spine highlight
            $spinePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(220, 255, 255, 255), 8)
            $spinePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $spinePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            try {
                $g.DrawLine($spinePen, 616, 198, 514, 498)
                $g.DrawLine($spinePen, 514, 520, 408, 826)
            } finally {
                $spinePen.Dispose()
            }

            $g.ResetClip()

            # Crisp metallic outer bevel rim
            $rimBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
                (New-Object System.Drawing.PointF(100, 28)),
                (New-Object System.Drawing.PointF(924, 996)),
                [System.Drawing.Color]::FromArgb(255, 100, 112, 140),
                [System.Drawing.Color]::FromArgb(255, 37, 43, 59))
            $rimPen = New-Object System.Drawing.Pen($rimBrush, 8)
            try {
                $g.DrawPath($rimPen, $badgePath)
            } finally {
                $rimPen.Dispose()
                $rimBrush.Dispose()
            }
        } finally {
            $badgePath.Dispose()
        }
    } finally {
        $g.Dispose()
    }

    # Downsample to 256x256 PNG
    $bmp256 = New-Object System.Drawing.Bitmap(256, 256, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $g256 = [System.Drawing.Graphics]::FromImage($bmp256)
        try {
            $g256.Clear([System.Drawing.Color]::Transparent)
            $g256.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $g256.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g256.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $g256.DrawImage($hi, 0, 0, 256, 256)
        } finally {
            $g256.Dispose()
        }
        $bmp256.Save($OutPng, [System.Drawing.Imaging.ImageFormat]::Png)

        # Pack multi-size PNG-in-ICO
        $sizes = @(16, 24, 32, 48, 64, 128, 256)
        $pngBlobs = @()
        foreach ($sz in $sizes) {
            $ms = New-Object System.IO.MemoryStream
            if ($sz -eq 256) {
                $bmp256.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            } else {
                $sub = New-Object System.Drawing.Bitmap($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
                try {
                    $gs = [System.Drawing.Graphics]::FromImage($sub)
                    try {
                        $gs.Clear([System.Drawing.Color]::Transparent)
                        $gs.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
                        $gs.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                        $gs.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                        $gs.DrawImage($hi, 0, 0, $sz, $sz)
                    } finally {
                        $gs.Dispose()
                    }
                    $sub.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
                } finally {
                    $sub.Dispose()
                }
            }
            $pngBlobs += ,($ms.ToArray())
            $ms.Dispose()
        }

        $fs = [System.IO.File]::Create($OutIco)
        $bw = New-Object System.IO.BinaryWriter($fs)
        try {
            $bw.Write([uint16]0)
            $bw.Write([uint16]1)
            $bw.Write([uint16]$sizes.Count)

            $offset = 6 + (16 * $sizes.Count)
            for ($i = 0; $i -lt $sizes.Count; $i++) {
                $sz = $sizes[$i]
                $blob = $pngBlobs[$i]
                [byte]$dimByte = if ($sz -ge 256) { 0 } else { [byte]$sz }
                $bw.Write($dimByte)
                $bw.Write($dimByte)
                $bw.Write([byte]0)
                $bw.Write([byte]0)
                $bw.Write([uint16]1)
                $bw.Write([uint16]32)
                $bw.Write([uint32]$blob.Length)
                $bw.Write([uint32]$offset)
                $offset += $blob.Length
            }
            foreach ($blob in $pngBlobs) {
                $bw.Write($blob)
            }
        } finally {
            $bw.Dispose()
            $fs.Dispose()
        }
    } finally {
        $bmp256.Dispose()
    }
} finally {
    $hi.Dispose()
}

$testImg = [System.Drawing.Image]::FromFile($OutPng)
$testImgSize = "$($testImg.Width)x$($testImg.Height)"
$testImg.Dispose()

$testIco = New-Object System.Drawing.Icon($OutIco)
$testIcoSize = "$($testIco.Width)x$($testIco.Height)"
$testIco.Dispose()

Write-Output "Generated PNG ($testImgSize): $OutPng"
Write-Output "Generated ICO ($testIcoSize): $OutIco"
