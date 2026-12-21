<#
Desenha o ícone do PbiQuality: círculo amarelo com contorno âmbar (para não sumir na barra de tarefas clara) e visto escuro.
Gera o .ico do programa e o icon.png do botão no Power BI, que a barra de título também usa. Só precisa rodar de novo se o desenho mudar.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Tamanho, diâmetro do círculo, contorno e traço do visto: os pequenos têm medidas próprias para continuarem legíveis.
$shapes = @(
    @(16, 16, 1, 2), @(20, 18, 1, 2), @(24, 22, 1, 3), @(32, 30, 1, 3),
    @(40, 38, 1.5, 4), @(48, 44, 2, 5), @(64, 60, 2, 7), @(256, 240, 6, 28))

function New-IconPng([double[]]$shape) {
    $size, $circle, $line, $stroke = $shape
    $bitmap = New-Object Drawing.Bitmap ([int]$size), ([int]$size), ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $start = ($size - $circle) / 2
    $border = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#8A6D00'))
    $fill = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#F2C811'))
    $g.FillEllipse($border, [float]$start, [float]$start, [float]$circle, [float]$circle)
    $inner = $circle - 2 * $line
    $g.FillEllipse($fill, [float]($start + $line), [float]($start + $line), [float]$inner, [float]$inner)
    $pen = New-Object Drawing.Pen ([Drawing.ColorTranslator]::FromHtml('#1B1B1B')), ([float]$stroke)
    $pen.StartCap = $pen.EndCap = 'Round'
    $pen.LineJoin = 'Round'
    # Nos menores, pontos em pixels inteiros: em frações, o traço sai borrado.
    $check = switch ([int]$size) {
        16 { @(@(4, 8), @(7, 11), @(12, 6)) }
        20 { @(@(5, 10), @(8, 13), @(14, 7)) }
        default { @(0.27, 0.52), @(0.43, 0.68), @(0.73, 0.35) | ForEach-Object { , @(($start + $_[0] * $circle), ($start + $_[1] * $circle)) } }
    }
    $points = $check | ForEach-Object { New-Object Drawing.PointF ([float]$_[0]), ([float]$_[1]) }
    $g.DrawLines($pen, [Drawing.PointF[]]$points)
    $stream = New-Object IO.MemoryStream
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bitmap.Dispose()
    return , $stream.ToArray()
}

# Imagem clássica do .ico (BMP de 32 bits, de baixo para cima, mais a máscara): partes do Windows não leem PNG nos tamanhos pequenos.
function ConvertTo-IconBitmap([byte[]]$png, [int]$size) {
    $bitmap = New-Object Drawing.Bitmap (New-Object IO.MemoryStream (, $png))
    $stream = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $stream
    $w.Write([uint32]40); $w.Write([int]$size); $w.Write([int](2 * $size)); $w.Write([uint16]1); $w.Write([uint16]32)
    1..6 | ForEach-Object { $w.Write([uint32]0) }
    for ($y = $size - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $size; $x++) { $w.Write([int]$bitmap.GetPixel($x, $y).ToArgb()) }
    }
    $w.Write((New-Object byte[] ([int][Math]::Ceiling($size / 32) * 4 * $size)))
    $bitmap.Dispose()
    return , $stream.ToArray()
}

$images = @{}
foreach ($shape in $shapes) { $images[[int]$shape[0]] = New-IconPng $shape }

$assets = Join-Path $PSScriptRoot '..\src\PbiQuality.App\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null
$sizes = $shapes | ForEach-Object { [int]$_[0] }

# Formato .ico: cabeçalho, uma entrada de 16 bytes por imagem e as imagens (só a de 256 em PNG).
$entries = @{}
foreach ($size in $sizes) { $entries[$size] = if ($size -ge 256) { $images[$size] } else { ConvertTo-IconBitmap $images[$size] $size } }
$file = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $file
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($size in $sizes) {
    $side = if ($size -ge 256) { 0 } else { $size }
    $w.Write([byte]$side); $w.Write([byte]$side); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$entries[$size].Length); $w.Write([uint32]$offset)
    $offset += $entries[$size].Length
}
foreach ($size in $sizes) { $w.Write([byte[]]$entries[$size]) }
[IO.File]::WriteAllBytes((Join-Path $assets 'PbiQuality.ico'), $file.ToArray())
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'icon.png'), $images[32])
Write-Host "Ícones gerados: $($sizes -join ', ') px."
