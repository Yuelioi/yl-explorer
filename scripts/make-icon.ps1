using namespace System.Windows.Media
using namespace System.Windows.Media.Imaging
using namespace System.IO

# Render the logo's filled paths at each target size. Only icon authors need
# this script. Both dotnet and NSIS use the checked-in app.ico directly.
[CmdletBinding()]
param([string]$ExportDirectory)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore
$app = Join-Path $PSScriptRoot '..\src\YL-Explorer'
$sizes = 16,20,24,25,28,30,32,35,36,40,44,48,50,60,64,72,80,96,128,256

function New-LogoDrawing([string]$File) {
    [xml]$svg = Get-Content -Raw -LiteralPath $File
    $gradient = $svg.svg.defs.linearGradient
    $cover = [LinearGradientBrush]::new()
    $cover.StartPoint = [Windows.Point]::new($gradient.x1, $gradient.y1)
    $cover.EndPoint = [Windows.Point]::new($gradient.x2, $gradient.y2)
    foreach ($stop in $gradient.stop) {
        $color = [ColorConverter]::ConvertFromString($stop.'stop-color')
        $cover.GradientStops.Add([GradientStop]::new($color, $stop.offset))
    }
    $drawing = [DrawingVisual]::new()
    $dc = $drawing.RenderOpen()
    try {
        foreach ($path in $svg.svg.path) {
            $fill = if ($path.fill -eq "url(#$($gradient.id))") { $cover } else { [Brush]$path.fill }
            $dc.DrawGeometry($fill, $null, [Geometry]::Parse($path.d))
        }
    } finally { $dc.Close() }
    return $drawing
}

function Get-LogoPng([DrawingVisual]$Drawing, [int]$Size) {
    $scale = $Size / $Drawing.ContentBounds.Width
    $Drawing.Transform = [ScaleTransform]::new($scale, $scale)
    $bitmap = [RenderTargetBitmap]::new($Size, $Size, 96, 96, [PixelFormats]::Pbgra32)
    $bitmap.Render($Drawing)
    $encoder = [PngBitmapEncoder]::new()
    $encoder.Frames.Add([BitmapFrame]::Create($bitmap))
    $stream = [MemoryStream]::new()
    try {
        $encoder.Save($stream)
        return ,$stream.ToArray()
    } finally { $stream.Dispose() }
}

$logo = New-LogoDrawing (Join-Path $app 'app.svg')
# The small drawing aligns the paper edge and folder tab with the pixel grid.
$small = New-LogoDrawing (Join-Path $app 'app-small.svg')
$images = foreach ($size in $sizes) {
    if ($size -le 25) { Get-LogoPng $small $size }
    else { Get-LogoPng $logo $size }
}
$data = [MemoryStream]::new()
$writer = [BinaryWriter]::new($data)
try {
    # ICONDIR and ICONDIRENTRY. A zero width/height byte denotes 256 pixels.
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $side = $sizes[$i] % 256
        $writer.Write([byte[]]($side,$side,0,0,1,0,32,0))
        $writer.Write([uint32]$images[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($png in $images) { $writer.Write([byte[]]$png) }
    [File]::WriteAllBytes((Join-Path $app 'app.ico'), $data.ToArray())
} finally { $writer.Dispose() }

if ($ExportDirectory) {
    $dest = [Directory]::CreateDirectory($ExportDirectory).FullName
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        [File]::WriteAllBytes((Join-Path $dest "app-$($sizes[$i]).png"), $images[$i])
    }
    foreach ($size in 180,192,512,1024) {
        [File]::WriteAllBytes((Join-Path $dest "app-$size.png"), (Get-LogoPng $logo $size))
    }
}
