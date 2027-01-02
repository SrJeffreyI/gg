$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

# 1. Build latest standalone gg.exe
& (Join-Path $root "build.ps1")

# 2. Prepare clean dist/ structure
$distDir = Join-Path $root "dist"
$pkgDir  = Join-Path $distDir "gg_Portable"
$zipPath = Join-Path $distDir "gg_Portable.zip"

if (Test-Path $pkgDir)  { Remove-Item $pkgDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Path $pkgDir -Force | Out-Null

# 3. Copy standalone executable + external LoudMax64.dll asset (avoids AV dropper heuristic on Windows 11)
Copy-Item (Join-Path $root "gg.exe") (Join-Path $pkgDir "gg.exe") -Force
Copy-Item (Join-Path $root "gg.exe") (Join-Path $distDir "gg.exe") -Force
$loudMaxSrc = Join-Path $root "assets\LoudMax64.dll"
if (Test-Path $loudMaxSrc) {
    $pkgAssets = Join-Path $pkgDir "assets"
    New-Item -ItemType Directory -Path $pkgAssets -Force | Out-Null
    Copy-Item $loudMaxSrc (Join-Path $pkgAssets "LoudMax64.dll") -Force
}

# 4. Create clean Admin launcher inside portable folder & root
$batContent = @"
@echo off
title gg - Painel Inteligente de Otimizacao ggOS
cd /d "%~dp0"
echo Iniciando gg como Administrador...
powershell -NoProfile -Command "Start-Process -FilePath '%~dp0gg.exe' -Verb RunAs"
"@
Set-Content -Path (Join-Path $pkgDir "Iniciar gg (Admin).bat") -Value $batContent -Encoding ASCII
Set-Content -Path (Join-Path $root "Iniciar gg.bat") -Value $batContent -Encoding ASCII

# 5. Create concise LEIA-ME.txt
$readmeContent = @"
============================================================
  gg — Painel Inteligente de Otimizacao ggOS (Windows 10/11)
============================================================

COMO USAR EM QUALQUER PC (100% PORTATIL):
1. Extraia este ZIP em qualquer pasta (ou copie apenas o gg.exe).
2. De um duplo clique direto em "gg.exe" — ele ja solicita e inicia
   automaticamente em Modo Administrador!
3. Interface 100% Nativa Windows (WPF / DirectX) — NAO precisa de
   WebView2, Microsoft Edge, Chrome, Node.js ou qualquer navegador!

RECURSOS INCLUSOS:
- Visual escuro nativo ggOS (#191919) com animacoes suaves nas abas
- Telemetria ao vivo de CPU, RAM e GPU NVIDIA (Uso %, Temp C e Fan RPM)
- Audio Competitivo (PUBG/FPS): Equalizer APO + LoudMax64 embutido no .exe,
  4 perfis instantaneos (Normal, Boost, Turbo, Extremo), equalizador custom,
  troca automatica no Modo Jogo e testador estereo de passos (2-4 kHz)
- Central ggOS completa: Anti-Cheat (Vanguard/PUBG/FACEIT + VBS/HVCI),
  Recursos, WMI Autologgers (ETW), Limpeza de Dispositivos Fantasmas,
  Win32PrioritySeparation, Boot/BCD, Reparos e 16 Ferramentas portateis
- Otimizacao Total em 1 Clique (Modo Seguro e Competitivo Extremo)
- Launchers & Apps: otimizador dedicado para Steam, Discord (HW Accel OFF,
  Audio Ducking 80% OFF), Epic Games, Spotify, Navegadores e Modo Foco
- Otimizacoes avancadas Windows: MPO OFF, PCIe ASPM OFF, CPU Turbo Boost
  Agressivo, Hiberboot OFF, Delivery Optimization P2P OFF, MMCSS e Nagle
- Mouse & Teclado: Timer Resolution 0.5ms, Medidor de Jitter do Timer,
  PCI MSI Mode Manager (GPU/USB/Rede), Raw 1:1, MarkC e Polling Rate (Hz)
- Monitor & Video: Resolucao/Hz maximo, Digital Vibrance NVIDIA (NVAPI),
  Gamma/Cores e testes nativos DirectX de fluidez / Dead Pixel
- Limpeza & Debloat: Temporarios, Shader Cache GPU (NVIDIA/AMD/DX),
  Otimizacao SSD (ReTrim), Standby RAM, Startup e Debloater AppX/UWP
- System Tray (Bandeja do Windows) + Rastreador de Reinicio Pendente +
  Exportar/Importar configuracao (.gg.json) para levar para outro PC

SEGURANCA:
- Todo ajuste salva o valor original em "data\backup_state.json".
- Voce pode criar Pontos de Restauracao do Windows e reverter tudo
  com 1 clique na aba "Seguranca & Backup".
"@
Set-Content -Path (Join-Path $pkgDir "LEIA-ME.txt") -Value $readmeContent -Encoding UTF8

# 6. Zip portable package
Compress-Archive -Path "$pkgDir\*" -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host ""
Write-Host "=== EMPACOTAMENTO CONCLUIDO ===" -ForegroundColor Green
Write-Host "ZIP Portatil : $zipPath ($([math]::Round((Get-Item $zipPath).Length / 1KB, 1)) KB)" -ForegroundColor Cyan
Write-Host "EXE Unico    : $(Join-Path $distDir 'gg.exe') ($([math]::Round((Get-Item (Join-Path $distDir 'gg.exe')).Length / 1KB, 1)) KB)" -ForegroundColor Cyan
Write-Host "Pasta Pronta : $pkgDir" -ForegroundColor Cyan
