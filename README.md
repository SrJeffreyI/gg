# gg — Painel Inteligente de Otimização Windows (ggOS Control Panel)

[![Versão](https://img.shields.io/github/v/release/SrJeffreyI/gg?style=flat-square&color=22C55E&label=Release)](https://github.com/SrJeffreyI/gg/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/SrJeffreyI/gg/total?style=flat-square&color=52525B&label=Downloads)](https://github.com/SrJeffreyI/gg/releases)
[![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-191919?style=flat-square)](https://srjeffreyi.github.io/gg/)

**Site Oficial & Download:** [https://srjeffreyi.github.io/gg/](https://srjeffreyi.github.io/gg/)

O **gg** é um painel portátil e nativo em C# (.NET Framework 4.x x64, zero dependências externas) desenvolvido para diagnóstico completo de hardware, redução de input lag, otimização segura do Windows 10/11, monitoramento de FPS em tempo real sem injeção de DLL e áudio competitivo.

---

## 📸 Capturas de Tela (`v3.4.1`)

| Visão Geral & Telemetria em Tempo Real | Central ggOS (Anti-Cheat, Setup & Suporte) |
| :---: | :---: |
| ![Visão Geral](./screenshots/01_visao_geral.png) | ![Central ggOS](./screenshots/02_central_ggos.png) |

| Otimizações do Windows (Controle Granular) | Áudio Competitivo (Equalizer APO + LoudMax64) |
| :---: | :---: |
| ![Otimizações do Windows](./screenshots/03_otimizacoes.png) | ![Áudio Competitivo](./screenshots/04_audio_competitivo.png) |

---

## Principais Recursos

- **Atualização Automática via GitHub Releases (Sem Fechar a Janela):** qualquer PC com o `gg` detecta novas versões automaticamente, baixa o pacote, faz troca atômica do executável na mesma porta e recarrega a mesma janela preservando todas as configurações.
- **Contador de FPS & Performance HUD (ETW Zero-Injeção):** captura FPS real, Frame Time (`ms`), 1% Low, GPU (`%`/`°C` via NVAPI) e CPU (`%`) usando ETW nativo (`DXGI` / `D3D9` / `DWM`) — **100% seguro contra Riot Vanguard, BattlEye e Easy Anti-Cheat**. Atalho global `Ctrl + Shift + F`, 3 layouts, 4 cantos, 6 cores e opacidade ajustável.
- **Áudio Competitivo (PUBG / Valorant / FPS):** integração com Equalizer APO + `LoudMax64.dll`, 5 perfis instantâneos sem reiniciar o jogo (*Normal*, *Boost*, *Turbo*, *Extremo* e *Passos Pro* com corte de graves antes do limiter e pico cirúrgico de passos em `2–4 kHz`), equalizador customizado, troca automática no Modo Jogo e testador estéreo.
- **Monitor & Vídeo + Trava Anti-Reset de Cores:** troca exata de resolução/Hz, Digital Vibrance NVIDIA (NVAPI), perfis de cor/gamma e **Trava Anti-Reset** (`GdiIcmGammaRange=256`, desativação do `Calibration Loader` e vigia de LUT a cada 3s + Alt+Tab/Wake/Hz).
- **Drivers & GPU (WHQL + PCI MSI Mode):** busca e instalação direta pelo Catálogo Oficial Microsoft WHQL (com `FullHardwareId` / `SUBSYS` e atualização em lote), além de Gerenciador nativo de PCI MSI Mode para GPU, Ethernet, Áudio HD e USB xHCI.
- **Central ggOS:** controles de Anti-Cheat (VBS/HVCI, DEP/NX, Mitigações Valorant/PUBG/FACEIT, UAC), Recursos do Windows, `Win32PrioritySeparation`, Boot/BCD, WMI Autologgers (ETW), Limpeza de Dispositivos Fantasmas e lançador de ferramentas portáteis.
- **Configurações, 6 Temas & Bandeja do Windows:** 6 temas (*ggOS Escuro Fosco*, *Preto OLED Puro*, *Cyber Azul*, *Crimson Esport*, *Emerald Tactical* e *Claro Minimalista*), início minimizado na bandeja com o Windows, animações, modo compacto e exportação/importação `.gg.json`.
- **Suporte, Auto-Diagnóstico & Log de Erros:** captura automática de erros de backend/frontend em `data/error_log.json`, auto-diagnóstico de 8 pontos e exportação de relatório `.txt` em 1 clique.

---

## Como Usar (100% Portátil)

1. Baixe o **`gg_Portable.zip`** na [página oficial](https://srjeffreyi.github.io/gg/) ou na aba [Releases](https://github.com/SrJeffreyI/gg/releases/latest).
2. Extraia em uma pasta (ex.: `C:\gg\`) e dê um duplo clique em **`gg.exe`**.
3. Não precisa instalar Python, Node.js ou runtimes adicionais — funciona em qualquer **Windows 10 ou Windows 11 (64 bits)**.

---

## Como Compilar do Código-Fonte

Requisitos: apenas Windows 10/11 (usa o compilador nativo `.NET Framework 4.x csc.exe` já presente no sistema).

```powershell
# Compilar apenas gg.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1

# Compilar e gerar dist\gg_Portable.zip
powershell -ExecutionPolicy Bypass -File .\package.ps1
```

## Segurança e Transparência

- Todo ajuste de registro, serviço ou plano de energia grava o valor original em `data/backup_state.json` com reversão em 1 clique na aba **Segurança & Backup**.
- A interface web local escuta exclusivamente em `127.0.0.1` com validação estrita de `Host`/`Origin` e token de sessão CSRF (`X-Velox-Token`).
- `LoudMax64.dll` é distribuído separadamente em `assets\LoudMax64.dll` dentro do `gg_Portable.zip` (nunca embutido no `.exe`).
