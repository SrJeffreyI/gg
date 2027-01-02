param(
    [string]$OutPath = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "Compilador C# (.NET Framework 4.x) não encontrado em: $csc"
}

$assetsDir = Join-Path $root "assets"
if (-not (Test-Path $assetsDir)) { New-Item -ItemType Directory -Path $assetsDir | Out-Null }
$iconPath = Join-Path $assetsDir "gg.ico"
$logoPath = Join-Path $assetsDir "gg_logo.png"

Add-Type -AssemblyName System.Drawing

if (Test-Path $logoPath) {
    # Generate crisp multi-resolution PNG-in-ICO (16, 32, 48, 64, 256 px) from assets\gg_logo.png
    $srcImg = [System.Drawing.Image]::FromFile($logoPath)
    $sizes = @(16, 32, 48, 64, 256)
    $pngList = New-Object System.Collections.ArrayList

    foreach ($sz in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap($sz, $sz)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        # Clean rounded square clip for Desktop / Taskbar polish
        $rad = [Math]::Max(2, [int]($sz * 0.18))
        $clipPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        $clipPath.AddArc(0, 0, $rad * 2, $rad * 2, 180, 90)
        $clipPath.AddArc($sz - $rad * 2, 0, $rad * 2, $rad * 2, 270, 90)
        $clipPath.AddArc($sz - $rad * 2, $sz - $rad * 2, $rad * 2, $rad * 2, 0, 90)
        $clipPath.AddArc(0, $sz - $rad * 2, $rad * 2, $rad * 2, 90, 90)
        $clipPath.CloseFigure()
        $g.SetClip($clipPath)
        $g.DrawImage($srcImg, 0, 0, $sz, $sz)
        $g.ResetClip()

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        [void]$pngList.Add(@{ Size = $sz; Bytes = $ms.ToArray() })
        $ms.Dispose()
        $clipPath.Dispose()
        $g.Dispose()
        $bmp.Dispose()
    }
    $srcImg.Dispose()

    $icoStream = New-Object System.IO.FileStream($iconPath, [System.IO.FileMode]::Create)
    $bw = New-Object System.IO.BinaryWriter($icoStream)
    $bw.Write([UInt16]0)                 # Reserved
    $bw.Write([UInt16]1)                 # Type: ICO
    $bw.Write([UInt16]$pngList.Count)    # Image count

    $offset = 6 + (16 * $pngList.Count)
    foreach ($entry in $pngList) {
        $dim = if ($entry.Size -ge 256) { [Byte]0 } else { [Byte]$entry.Size }
        $bw.Write($dim)
        $bw.Write($dim)
        $bw.Write([Byte]0)               # Color palette
        $bw.Write([Byte]0)               # Reserved
        $bw.Write([UInt16]1)             # Planes
        $bw.Write([UInt16]32)            # Bits per pixel
        $bw.Write([UInt32]$entry.Bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $entry.Bytes.Length
    }
    foreach ($entry in $pngList) {
        $bw.Write($entry.Bytes)
    }
    $bw.Close()
    $icoStream.Close()
} else {
    throw "Logo não encontrada em: $logoPath"
}

# Compile single-file standalone gg.exe (or staged output path when -OutPath is passed)
$isStaged = -not [string]::IsNullOrWhiteSpace($OutPath)
$outExe = if ($isStaged) { $OutPath } else { Join-Path $root "gg.exe" }
if (-not $isStaged) {
    Get-Process -Name "gg" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-Process -Name "Velox" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 300
} else {
    $outDir = Split-Path -Parent $outExe
    if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
}

$sources = Get-ChildItem (Join-Path $root "src") -Filter "*.cs" -Recurse | ForEach-Object { $_.FullName }
$manifestPath = Join-Path $root "assets\velox.manifest"
$wpfDir = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\WPF"

Write-Host "Compilando gg v3.8.2 (Logo Oficial gg + Visual Nativo Configuracoes do Windows)..." -ForegroundColor Cyan

& $csc /nologo /target:winexe /optimize+ /platform:x64 `
    /win32icon:$iconPath `
    /win32manifest:$manifestPath `
    /resource:"$logoPath,velox.gg_logo.png" `
    /out:$outExe `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Xml.dll `
    /r:System.Management.dll `
    /r:System.ServiceProcess.dll `
    /r:System.Web.Extensions.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Xaml.dll `
    /r:"$wpfDir\WindowsBase.dll" `
    /r:"$wpfDir\PresentationCore.dll" `
    /r:"$wpfDir\PresentationFramework.dll" `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Falha na compilação do gg!"
}

Write-Host "Build standalone concluído: $outExe ($([math]::Round((Get-Item $outExe).Length / 1KB, 1)) KB)" -ForegroundColor Green
