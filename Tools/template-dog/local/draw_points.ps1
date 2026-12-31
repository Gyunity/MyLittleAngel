# Draws one check sheet per test from points.json. Korean text lives in the JSON so this file stays ASCII for PowerShell 5.1.
param([Parameter(Mandatory = $true)][string]$Points, [Parameter(Mandatory = $true)][string]$Dir)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$P = [IO.File]::ReadAllText($Points, [Text.Encoding]::UTF8) | ConvertFrom-Json
$dogs = "$env:USERPROFILE\AppData\LocalLow\Gyunity\MyLittleAngel\dogs"
$views = @{ 1 = "$dogs\20261212-022840-e8cf\preview\view_"; 2 = "$dogs\20261223-022739-6c5c\preview\fix2_view_"; 3 = "$dogs\20261212-022316-8a10\preview\view_" }
$num = @{ front = 1; side = 2; back = 3 }
$hex = '#ff3b30', '#ffd60a', '#32d74b', '#0a84ff', '#ff5cf4', '#ff9f0a', '#64e8ff', '#b388ff', '#c6ff00', '#ff8a80'
$fonts = @{}
function Get-Font($size) { if (-not $fonts[$size]) { $fonts[$size] = New-Object Drawing.Font 'Malgun Gothic', $size, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel) }; $fonts[$size] }

# Bounding box of the points, padded, so both pictures are framed the same way
function Get-Frame($pts, $k, $w, $h) {
    $xs = $pts | ForEach-Object { $_[$k][0] }; $ys = $pts | ForEach-Object { $_[$k][1] }
    $x0 = ($xs | Measure-Object -Minimum).Minimum; $x1 = ($xs | Measure-Object -Maximum).Maximum
    $y0 = ($ys | Measure-Object -Minimum).Minimum; $y1 = ($ys | Measure-Object -Maximum).Maximum
    $px = ($x1 - $x0) * 0.12; $py = ($y1 - $y0) * 0.07
    , @([Math]::Max(0, $x0 - $px), [Math]::Max(0, $y0 - $py), [Math]::Min($w, $x1 + $px), [Math]::Min($h, $y1 + $py))
}

function Draw-Panel($g, $file, $pts, $k, $box, $x, $y, $w, $h, $big) {
    $im = New-Object Drawing.Bitmap $file
    if (-not $box) { $box = Get-Frame $pts $k $im.Width $im.Height }
    $bw = $box[2] - $box[0]; $bh = $box[3] - $box[1]; $s = [Math]::Min($w / $bw, $h / $bh)
    $ox = $x + ($w - $bw * $s) / 2; $oy = $y + ($h - $bh * $s) / 2
    $dst = New-Object Drawing.RectangleF ([single]$ox), ([single]$oy), ([single]($bw * $s)), ([single]($bh * $s))
    $src = New-Object Drawing.RectangleF ([single]$box[0]), ([single]$box[1]), ([single]$bw), ([single]$bh)
    $g.DrawImage($im, $dst, $src, [Drawing.GraphicsUnit]::Pixel); $im.Dispose()
    $cx = ($pts | ForEach-Object { $_[$k][0] } | Measure-Object -Average).Average
    $cy = ($pts | ForEach-Object { $_[$k][1] } | Measure-Object -Average).Average
    foreach ($q in $pts) {
        $a = $q[$k][0]; $b = $q[$k][1]
        if ($a -lt $box[0] -or $a -gt $box[2] -or $b -lt $box[1] -or $b -gt $box[3]) { continue }
        $u = $ox + ($a - $box[0]) * $s; $v = $oy + ($b - $box[1]) * $s
        $col = [Drawing.ColorTranslator]::FromHtml($hex[($q[0] - 1) % 10])
        $pen = New-Object Drawing.Pen $col, 3; $dark = New-Object Drawing.Pen ([Drawing.Color]::Black), 6
        # The label sits outward from the body centre so it does not hide the spot
        $dx = $a - $cx; $dy = $b - $cy; $l = [Math]::Max(1, [Math]::Sqrt($dx * $dx + $dy * $dy))
        $r = $(if ($big) { 46 } else { 34 }); $lx = $u + $dx / $l * $r; $ly = $v + $dy / $l * $r
        # Nose, mouth and chin labels go sideways or down so the nose itself stays visible
        $far = $(if ($big) { 120 } else { 62 })
        if ($q[0] -eq 3) { $lx = $u + $far; $ly = $v } elseif ($q[0] -eq 4) { $lx = $u - $far; $ly = $v } elseif ($q[0] -eq 5 -and $q[3][1] -gt 500) { $lx = $u + $far; $ly = $v }
        $lx = [Math]::Min([Math]::Max($lx, $x + 20), $x + $w - 20); $ly = [Math]::Min([Math]::Max($ly, $y + 16), $y + $h - 16)
        foreach ($d in $dark, $pen) {
            $g.DrawLine($d, [single]$u, [single]$v, [single]$lx, [single]$ly)
            $g.DrawLine($d, [single]($u - 9), [single]$v, [single]($u + 9), [single]$v); $g.DrawLine($d, [single]$u, [single]($v - 9), [single]$u, [single]($v + 9))
        }
        $f = Get-Font $(if ($big) { 26 } else { 22 }); $t = "$($q[0])"; $m = $g.MeasureString($t, $f)
        $g.FillRectangle((New-Object Drawing.SolidBrush $col), [single]($lx - $m.Width / 2 + 2), [single]($ly - $m.Height / 2 + 2), [single]($m.Width - 4), [single]($m.Height - 4))
        $g.DrawString($t, $f, [Drawing.Brushes]::Black, [single]($lx - $m.Width / 2), [single]($ly - $m.Height / 2))
    }
}

foreach ($t in $P.tests) {
    $W = 2400; $L = $P.text; $sheet = New-Object Drawing.Bitmap $W, 3560; $g = [Drawing.Graphics]::FromImage($sheet)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([Drawing.ColorTranslator]::FromHtml('#5b6470'))
    $g.DrawString($t.title, (Get-Font 48), [Drawing.Brushes]::White, 30, 16)
    $g.DrawString($L.guide, (Get-Font 28), [Drawing.Brushes]::White, 1000, 32)
    $legend = {
        param($pts, $x, $y, $w)
        $f = Get-Font 22; $u = $x
        foreach ($q in $pts) {
            $s = "$($q[0]) $($q[1])"; $m = $g.MeasureString($s, $f).Width + 14
            if ($u + $m -gt $x + $w) { $u = $x; $y += 32 }
            $g.DrawString($s, $f, (New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($hex[($q[0] - 1) % 10]))), [single]$u, [single]$y); $u += $m
        }
    }
    $pair = {
        param($view, $x, $y, $w, $h, $zoom)
        $pts = $t.$view; $img = "$($views[[int]$t.id])$($num[$view]).png"; $tpl = "$Dir\test$($t.id)_template_$view.png"
        $a = $null; $b = $null; $tag = $L.$view
        if ($zoom) { $a = $t.zoom.$view[0]; $b = $t.zoom.$view[1]; $tag += ' ' + $L.zoom }
        $g.DrawString("$tag : $($L.image)", (Get-Font 28), [Drawing.Brushes]::White, [single]($x + 10), [single]$y)
        $g.DrawString("$tag : $($L.template)", (Get-Font 28), [Drawing.Brushes]::White, [single]($x + $w / 2 + 10), [single]$y)
        Draw-Panel $g $img $pts 2 $a ($x + 5) ($y + 44) ($w / 2 - 10) $h $zoom
        Draw-Panel $g $tpl $pts 3 $b ($x + $w / 2 + 5) ($y + 44) ($w / 2 - 10) $h $zoom
    }
    & $pair 'front' 0 90 1200 520 $true
    & $pair 'side' 1200 90 1200 520 $true
    & $pair 'side' 0 690 2400 960 $false
    & $legend $t.side 20 1710 2360
    & $pair 'front' 0 1810 1200 1480 $false
    & $pair 'back' 1200 1810 1200 1480 $false
    & $legend $t.front 20 3360 1160
    & $legend $t.back 1220 3360 1160
    $line = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(120, 255, 255, 255)), 2
    $g.DrawLine($line, 1200, 90, 1200, 670); $g.DrawLine($line, 0, 675, 2400, 675); $g.DrawLine($line, 0, 1795, 2400, 1795); $g.DrawLine($line, 1200, 1795, 1200, 3560)
    $out = "$Dir\test$($t.id)_points_check.png"
    $sheet.Save($out, [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $sheet.Dispose(); $out
}
