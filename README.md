# gg — Painel Nativo de Otimização Windows & ggOS

[![Versão](https://img.shields.io/github/v/release/SrJeffreyI/gg?style=flat-square&color=22C55E&label=Release)](https://github.com/SrJeffreyI/gg/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/SrJeffreyI/gg/total?style=flat-square&color=52525B&label=Downloads)](https://github.com/SrJeffreyI/gg/releases)
[![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-191919?style=flat-square)](https://srjeffreyi.github.io/gg/)

**Site Oficial & Download:** [https://srjeffreyi.github.io/gg/](https://srjeffreyi.github.io/gg/)

O **gg** é um painel **100% nativo em C# + WPF (DirectX)** (`.NET Framework 4.x x64`, executável único portátil, **zero dependência de WebView2, Microsoft Edge, Chrome ou servidor HTTP local**), desenvolvido para diagnóstico completo de hardware, redução de input lag, otimização segura do Windows 10/11 e ggOS, otimização de launchers gamers, monitoramento de FPS sem injeção de DLL e áudio competitivo.

---

## 📸 Captura de Tela (`v3.8.2` — Interface Nativa WPF)

![Visão Geral — Interface Nativa Configurações do Windows](./screenshots/01_visao_geral.png)

---

## Principais Recursos (`v3.8.2`)

- **Interface 100% Nativa Windows (WPF / DirectX — Zero WebView2):** abre instantaneamente em qualquer Windows 10/11 ou **ggOS recém-instalado**, sem precisar de Edge, WebView2, Chrome, Brave ou porta local aberta.
- **Visual Fiel às Configurações do Windows + Sincronização em Tempo Real:** segue automaticamente o modo **Claro/Escuro** e a **Cor de Destaque** configurada em *Personalização → Cores* do Windows (com atualização instantânea ao vivo), além dos temas *Windows Escuro*, *Windows Claro*, *ggOS Escuro Fosco* e *Preto OLED Puro*.
- **Otimização Total em 1 Clique (Modo Seguro e Competitivo Extremo):** aplica em sequência com barra de progresso e comparativo de Score antes/depois: Otimizações Windows (MPO OFF, PCIe ASPM OFF, Turbo Boost CPU, Hiberboot OFF, Delivery Optimization P2P OFF, MMCSS, Nagle, Widgets OFF), Pack Zero Input Lag + Timer 0.5 ms, Serviços, Placa de Rede, Launchers/Apps e Limpeza de Temporários/RAM.
- **Launchers & Apps Gamers:** otimizador dedicado para **Steam** (GPU WebViews OFF + cache), **Discord** (Aceleração de Hardware OFF + Audio Ducking 80% OFF + GPUCache), **Epic Games** (WebCache + auto-start), **Spotify**, **Navegadores (Chrome/Brave/Edge Background OFF)** e **Modo Foco** (fecha launchers ociosos + libera RAM).
- **Mouse, Teclado & Input Lag:** Timer Resolution 0.5 ms, Medidor de Jitter do Timer (`Sleep(1)`), **PCI MSI Mode Manager** (com 1-clique para GPU/USB/Rede), Mira Raw 1:1, MarkC, **Medidor Nativo de Polling Rate (Hz)** e **Teste de Tempo de Reação (ms)**.
- **Contador de FPS & Performance HUD (ETW Zero-Injeção):** captura FPS real, Frame Time (`ms`), 1% Low, GPU (`%`/`°C` via NVAPI) e CPU (`%`) usando ETW nativo — **100% seguro contra Riot Vanguard, BattlEye e Easy Anti-Cheat** (`Ctrl + Shift + F`).
- **Áudio Competitivo (PUBG / Valorant / FPS):** integração com Equalizer APO + `LoudMax64.dll`, 5 perfis instantâneos (*Normal*, *Boost*, *Turbo*, *Extremo* e *Passos Pro* 2–4 kHz), bloqueio de redução de 80% em chamadas (Discord/TS) e sintetizador estéreo nativo de passos.
- **Monitor & Vídeo + Trava Anti-Reset de Cores:** resolução/Hz máximo, Digital Vibrance NVIDIA (NVAPI), Gamma LUT, **Teste Nativo DirectX de Fluidez/Hz** e **Teste Dead Pixel em tela cheia**.
- **Rede & DNS + Limpeza & Debloat:** Benchmark de DNS ao vivo, **Ping para Servidores de Jogos BR**, limpeza de temporários, **Shader Cache GPU (NVIDIA/AMD/DX)**, **Otimizar SSD (ReTrim C:)**, Startup com busca e Debloater AppX/UWP.
- **Central ggOS 22H2 PT-BR:** Preset Anti-Cheat 1-Clique (Valorant/PUBG/FACEIT + VBS/HVCI + DEP/NX), Recursos, `Win32PrioritySeparation`, Boot/BCD, WMI Autologgers (ETW), Reparos, Ferramentas Portáteis com busca e **Auto-Update via GitHub Releases**.

---

## Como Usar (100% Portátil)

1. Baixe o **`gg_Portable.zip`** na [página oficial](https://srjeffreyi.github.io/gg/) ou na aba [Releases](https://github.com/SrJeffreyI/gg/releases/latest).
2. Extraia em uma pasta (ex.: `C:\gg\`) e dê um duplo clique em **`gg.exe`**.
3. **Zero dependências:** não precisa de WebView2, navegador, Python, Node.js ou qualquer runtime extra — funciona em qualquer **Windows 10 ou Windows 11 (64 bits)**.

---

## Como Compilar do Código-Fonte

Requisitos: apenas Windows 10/11 (usa o compilador nativo `.NET Framework 4.x csc.exe` + assemblies WPF já presentes no sistema).

```powershell
# Compilar apenas gg.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1

# Compilar e gerar dist\gg_Portable.zip
powershell -ExecutionPolicy Bypass -File .\package.ps1
```

## Segurança e Transparência

- Todo ajuste de registro, serviço ou plano de energia grava o valor original em `data/backup_state.json` com reversão em 1 clique.
- Aplicativo 100% nativo em processo único (não abre nenhuma porta TCP local nem servidor HTTP).
- `LoudMax64.dll` é distribuído separadamente em `assets\LoudMax64.dll` dentro do `gg_Portable.zip` (nunca embutido no `.exe`).
