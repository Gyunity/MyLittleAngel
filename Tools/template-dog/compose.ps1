# Draws one sheet from a JSON spec (UTF-8). Labels live in the JSON so this file stays ASCII for PowerShell 5.1.
param([Parameter(Mandatory = $true)][string]$Spec)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$s = [IO.File]::ReadAllText($Spec, [Text.Encoding]::UTF8) | ConvertFrom-Json
foreach ($sheet in $s.sheets) {
    $bmp = New-Object System.Drawing.Bitmap ([int]$sheet.w), ([int]$sheet.h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.ColorTranslator]::FromHtml('#8d9096'))
    foreach ($i in $sheet.items) {
        if ($i.kind -eq 'text') {
            $font = New-Object System.Drawing.Font 'Malgun Gothic', ([single]$i.size), ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
            $fmt = New-Object System.Drawing.StringFormat
            if ($i.center) { $fmt.Alignment = 'Center' }
            $box = New-Object System.Drawing.RectangleF ([single]$i.x), ([single]$i.y), ([single]$i.w), ([single]($i.size * 1.6))
            $g.DrawString($i.text, $font, [System.Drawing.Brushes]::White, $box, $fmt)
            $font.Dispose()
        }
        elseif ($i.kind -eq 'image') {
            $im = [System.Drawing.Image]::FromFile($i.file)
            if ($i.rotate -eq 90) { $im.RotateFlip('Rotate90FlipNone') }
            $c = $i.crop; if (-not $c) { $c = 0, 0, 1, 1 }
            $sx = $c[0] * $im.Width; $sy = $c[1] * $im.Height; $sw = ($c[2] - $c[0]) * $im.Width; $sh = ($c[3] - $c[1]) * $im.Height
            $k = [Math]::Min($i.w / $sw, $i.h / $sh)
            $dw = $sw * $k; $dh = $sh * $k
            $dst = New-Object System.Drawing.RectangleF ([single]($i.x + ($i.w - $dw) / 2)), ([single]($i.y + ($i.h - $dh) / 2)), ([single]$dw), ([single]$dh)
            $src = New-Object System.Drawing.RectangleF ([single]$sx), ([single]$sy), ([single]$sw), ([single]$sh)
            $g.DrawImage($im, $dst, $src, [System.Drawing.GraphicsUnit]::Pixel)
            $im.Dispose()
        }
        elseif ($i.kind -eq 'grid') {
            $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(150, 255, 60, 60)), 1
            foreach ($f in 0.25, 0.5, 0.75) {
                $g.DrawLine($pen, [single]$i.x, [single]($i.y + $i.h * $f), [single]($i.x + $i.w), [single]($i.y + $i.h * $f))
                $g.DrawLine($pen, [single]($i.x + $i.w * $f), [single]$i.y, [single]($i.x + $i.w * $f), [single]($i.y + $i.h))
            }
            $pen.Dispose()
        }
    }
    $g.Dispose()
    $bmp.Save($sheet.out, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}
'COMPOSE_OK'
