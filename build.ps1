param(
    [string]$OutPath = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "Compilador C# (.NET Framework 4.x) não encontrado em: $csc"
}

# Generate crisp ggOS matte dark .ico file using native System.Drawing
$assetsDir = Join-Path $root "assets"
if (-not (Test-Path $assetsDir)) { New-Item -ItemType Directory -Path $assetsDir | Out-Null }
$iconPath = Join-Path $assetsDir "gg.ico"

Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(64, 64)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
$g.Clear([System.Drawing.Color]::Transparent)

# Rounded ggOS matte charcoal tile (#191919 -> #111111)
$bgPath = New-Object System.Drawing.Drawing2D.GraphicsPath
$r = 14
$bgPath.AddArc(2, 2, $r*2, $r*2, 180, 90)
$bgPath.AddArc(62 - $r*2, 2, $r*2, $r*2, 270, 90)
$bgPath.AddArc(62 - $r*2, 62 - $r*2, $r*2, $r*2, 0, 90)
$bgPath.AddArc(2, 62 - $r*2, $r*2, $r*2, 90, 90)
$bgPath.CloseFigure()

$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, 0)),
    (New-Object System.Drawing.Point(64, 64)),
    [System.Drawing.Color]::FromArgb(255, 32, 32, 32),
    [System.Drawing.Color]::FromArgb(255, 17, 17, 17)
)
$g.FillPath($bgBrush, $bgPath)

$borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(230, 113, 113, 122), 2.2)
$g.DrawPath($borderPen, $bgPath)

# Crisp white geometric "gg" monogram
$font = New-Object System.Drawing.Font("Segoe UI", 26, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$sf = New-Object System.Drawing.StringFormat
$sf.Alignment = [System.Drawing.StringAlignment]::Center
$sf.LineAlignment = [System.Drawing.StringAlignment]::Center
$textBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 244, 244, 245))
$rect = New-Object System.Drawing.RectangleF(0, -2, 64, 64)
$g.DrawString("gg", $font, $textBrush, $rect, $sf)

# Save valid PNG-in-ICO header (supported on all Windows Vista/7/10/11)
$pngStream = New-Object System.IO.MemoryStream
$bmp.Save($pngStream, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $pngStream.ToArray()

$icoStream = New-Object System.IO.FileStream($iconPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($icoStream)
$bw.Write([UInt16]0)        # Reserved
$bw.Write([UInt16]1)        # Type: ICO
$bw.Write([UInt16]1)        # Image count
$bw.Write([Byte]64)         # Width
$bw.Write([Byte]64)         # Height
$bw.Write([Byte]0)          # Color palette
$bw.Write([Byte]0)          # Reserved
$bw.Write([UInt16]1)        # Planes
$bw.Write([UInt16]32)       # Bits per pixel
$bw.Write([UInt32]$pngBytes.Length)
$bw.Write([UInt32]22)       # Offset to image data
$bw.Write($pngBytes)
$bw.Close()
$icoStream.Close()
$font.Dispose()
$textBrush.Dispose()
$g.Dispose()
$bmp.Dispose()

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

$sources = Get-ChildItem (Join-Path $root "src") -Filter "*.cs" | ForEach-Object { $_.FullName }
$uiHtml = Join-Path $root "ui\index.html"
$uiCss  = Join-Path $root "ui\styles.css"
$uiJs   = Join-Path $root "ui\app.js"
$loudMaxDll = Join-Path $root "assets\LoudMax64.dll"
$manifestPath = Join-Path $root "assets\velox.manifest"

Write-Host "Compilando gg v3.4.1 (Painel ggOS Standalone Admin com Auto-Update GitHub Releases)..." -ForegroundColor Cyan

# Keep LoudMax64.dll external in assets\LoudMax64.dll (embedding raw native PE DLLs inside .NET resources triggers AV dropper heuristics!)
$resArgs = @(
    "/resource:$uiHtml,velox.index.html",
    "/resource:$uiCss,velox.styles.css",
    "/resource:$uiJs,velox.app.js"
)

& $csc /nologo /target:winexe /optimize+ /platform:x64 `
    /win32icon:$iconPath `
    /win32manifest:$manifestPath `
    /out:$outExe `
    $resArgs `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Xml.dll `
    /r:System.Management.dll `
    /r:System.ServiceProcess.dll `
    /r:System.Web.Extensions.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Falha na compilação do gg!"
}

Write-Host "Build standalone concluído: $outExe ($([math]::Round((Get-Item $outExe).Length / 1KB, 1)) KB)" -ForegroundColor Green
