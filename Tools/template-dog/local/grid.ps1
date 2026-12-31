# 그림 여러 장을 표로 붙인다. spec.json: {out, cell, cols: [이름], rows: [이름], files: [[...]]}
param([string]$Spec)
Add-Type -AssemblyName System.Drawing
$j = [IO.File]::ReadAllText($Spec) | ConvertFrom-Json
$c = [int]$j.cell; $left = 130; $head = 40
$bmp = New-Object Drawing.Bitmap ($left + $c * $j.cols.Count), ($head + $c * $j.rows.Count)
$g = [Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = 'HighQualityBicubic'
$g.Clear([Drawing.Color]::FromArgb(120, 126, 134))
$font = New-Object Drawing.Font 'Malgun Gothic', 14
for ($x = 0; $x -lt $j.cols.Count; $x++) { $g.DrawString($j.cols[$x], $font, [Drawing.Brushes]::White, $left + $x * $c + 6, 6) }
for ($y = 0; $y -lt $j.rows.Count; $y++) {
    $box = New-Object Drawing.RectangleF 4, ($head + $y * $c + 8), ($left - 8), ($c - 16)
    $g.DrawString($j.rows[$y], $font, [Drawing.Brushes]::White, $box)
    for ($x = 0; $x -lt $j.cols.Count; $x++) {
        $im = [Drawing.Image]::FromFile($j.files[$y][$x])
        $g.DrawImage($im, $left + $x * $c, $head + $y * $c, $c, $c); $im.Dispose()
    }
}
$bmp.Save($j.out); $g.Dispose(); $bmp.Dispose()
'GRID_OK'
