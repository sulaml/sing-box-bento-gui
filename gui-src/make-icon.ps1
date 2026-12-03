# Rebuilds ..\icons\app.ico and ..\icons\app-off.ico from ..\icons\app.png (and optional app-off.png).
# Pure Windows .NET System.Drawing (zero external dependencies).
# Usage: powershell -ExecutionPolicy Bypass -File make-icon.ps1
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$src = $PSScriptRoot
$icons = Join-Path (Split-Path $src -Parent) "icons"
$appPng = Join-Path $icons "app.png"
$offPng = Join-Path $icons "app-off.png"
if (-not (Test-Path $appPng)) { throw "Missing source icon PNG: $appPng" }

function Resize-HighQuality([System.Drawing.Image]$img, [int]$S, [double]$padRatio) {
    $bmp = New-Object System.Drawing.Bitmap($S, $S, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"
    $g.InterpolationMode = "HighQualityBicubic"
    $g.PixelOffsetMode = "HighQuality"
    $g.Clear([System.Drawing.Color]::Transparent)
    $pad = if ($S -ge 32) { [int][math]::Round($S * $padRatio) } else { 0 }
    $inner = $S - $pad * 2
    $g.DrawImage($img, $pad, $pad, $inner, $inner)
    $g.Dispose()
    return $bmp
}

function Convert-ToMutedGray([System.Drawing.Image]$img) {
    $bmp = New-Object System.Drawing.Bitmap($img.Width, $img.Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix(@(
        @(0.30, 0.30, 0.30, 0, 0),
        @(0.55, 0.55, 0.55, 0, 0),
        @(0.15, 0.15, 0.15, 0, 0),
        @(0,    0,    0,    1, 0),
        @(-0.04,-0.04,-0.04,0, 1)
    ))
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $g.DrawImage($img, (New-Object System.Drawing.Rectangle(0, 0, $img.Width, $img.Height)), 0, 0, $img.Width, $img.Height, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $g.Dispose()
    return $bmp
}

function Get-PngBytes($bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return ,$ms.ToArray()
}

function Get-DibBytes($bmp) {
    $S = $bmp.Width
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([int]40); $bw.Write([int]$S); $bw.Write([int]($S * 2))
    $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]0)
    $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    $data = $bmp.LockBits((New-Object System.Drawing.Rectangle(0, 0, $S, $S)),
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $row = New-Object byte[] ($S * 4)
    for ($y = $S - 1; $y -ge 0; $y--) {
        [System.Runtime.InteropServices.Marshal]::Copy([IntPtr]($data.Scan0.ToInt64() + $y * $data.Stride), $row, 0, $row.Length)
        $bw.Write($row)
    }
    $bmp.UnlockBits($data)
    $maskRow = [int]([math]::Ceiling($S / 32.0) * 4)
    $bw.Write((New-Object byte[] ($maskRow * $S)))
    $bw.Flush()
    return ,$ms.ToArray()
}

function Write-Ico([System.Drawing.Image]$srcImg, [string]$outPath) {
    $sizes = 16, 20, 24, 32, 40, 48, 64, 256
    $blobs = @()
    foreach ($s in $sizes) {
        $pad = if ($s -ge 48) { 0.035 } elseif ($s -ge 32) { 0.02 } else { 0.0 }
        $b = Resize-HighQuality $srcImg $s $pad
        if ($s -eq 256) { $blobs += ,(Get-PngBytes $b) } else { $blobs += ,(Get-DibBytes $b) }
        $b.Dispose()
    }
    $fs = [System.IO.File]::Create($outPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $dim = if ($s -ge 256) { 0 } else { $s }
        $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([int16]1); $bw.Write([int16]32)
        $bw.Write([int]$blobs[$i].Length); $bw.Write([int]$offset)
        $offset += $blobs[$i].Length
    }
    foreach ($blob in $blobs) { $bw.Write($blob) }
    $bw.Flush(); $fs.Close()
}

$imgOn = [System.Drawing.Image]::FromFile($appPng)
Write-Ico $imgOn (Join-Path $icons "app.ico")

if (Test-Path $offPng) {
    $imgOff = [System.Drawing.Image]::FromFile($offPng)
    Write-Ico $imgOff (Join-Path $icons "app-off.ico")
    $imgOff.Dispose()
} else {
    $imgOff = Convert-ToMutedGray $imgOn
    Write-Ico $imgOff (Join-Path $icons "app-off.ico")
    $imgOff.Dispose()
}
$imgOn.Dispose()
Write-Host "OK -> $icons\app.ico, app-off.ico"
