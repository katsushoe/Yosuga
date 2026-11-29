param(
    [string]$Source = (Join-Path $PSScriptRoot 'yosuga-icon.png'),
    [string]$Output = (Join-Path $PSScriptRoot 'yosuga.ico')
)

# Builds a multi-resolution Windows icon from the square master PNG.
# The artwork is trimmed to its opaque bounds and centered so small sizes use every pixel.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$master = [System.Drawing.Bitmap]::FromFile($Source)
try {
    $data = $master.LockBits([System.Drawing.Rectangle]::new(0, 0, $master.Width, $master.Height),
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = [byte[]]::new($data.Stride * $data.Height)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $master.UnlockBits($data)
    $left = $master.Width; $top = $master.Height; $right = -1; $bottom = -1
    for ($y = 0; $y -lt $master.Height; $y++) {
        $row = $y * $data.Stride
        for ($x = 0; $x -lt $master.Width; $x++) {
            if ($bytes[$row + $x * 4 + 3] -gt 8) {
                if ($x -lt $left) { $left = $x }; if ($x -gt $right) { $right = $x }
                if ($y -lt $top) { $top = $y }; if ($y -gt $bottom) { $bottom = $y }
            }
        }
    }
    if ($right -lt 0) { throw 'The source image has no opaque pixels.' }
    $bounds = [System.Drawing.Rectangle]::new($left, $top, $right - $left + 1, $bottom - $top + 1)

    $images = foreach ($size in $sizes) {
        # 1 px margin at small sizes, ~4% at large sizes, so the outline is never clipped.
        $margin = [Math]::Max(1, [Math]::Round($size * 0.04))
        $scale = [Math]::Min(($size - 2 * $margin) / $bounds.Width, ($size - 2 * $margin) / $bounds.Height)
        $width = $bounds.Width * $scale; $height = $bounds.Height * $scale
        $target = [System.Drawing.RectangleF]::new(($size - $width) / 2, ($size - $height) / 2, $width, $height)
        $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $canvas = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $canvas.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $canvas.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $canvas.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $canvas.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $canvas.DrawImage($master, $target, [System.Drawing.RectangleF]$bounds, [System.Drawing.GraphicsUnit]::Pixel)
        } finally { $canvas.Dispose() }
        $stream = [System.IO.MemoryStream]::new()
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
        [pscustomobject]@{ Size = $size; Png = $stream.ToArray() }
    }
} finally { $master.Dispose() }

# ICO container: ICONDIR, one ICONDIRENTRY per image, then PNG-compressed image data.
$file = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($file)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $dimension = if ($image.Size -ge 256) { 0 } else { $image.Size }
    $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
    $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$image.Png.Length); $writer.Write([uint32]$offset)
    $offset += $image.Png.Length
}
foreach ($image in $images) { $writer.Write($image.Png) }
$writer.Flush()
[System.IO.File]::WriteAllBytes($Output, $file.ToArray())
$writer.Dispose()
Get-Item -LiteralPath $Output
