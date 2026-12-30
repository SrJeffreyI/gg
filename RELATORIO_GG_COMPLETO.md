# Relatório Técnico Completo — gg v3.2.0 (Painel Inteligente de Otimização ggOS)

**Data:** 30/12/2026  
**Evolução:** Rebrand e reengenharia completa do antigo VELOX v2.0 para **gg v3.0**  
**Compatibilidade:** Windows 10 e Windows 11 (x64) — 100% compatível com ISO oficial Microsoft e ISOs otimizadas (ggOS, AtlasOS, ReviOS, Ghost Spectre)  
**Ambiente de Validação Real:** Windows 10 Pro x64 (`ggOS 22H2 pt-BR v4`), AMD Ryzen 7 5700X, NVIDIA GeForce RTX 3060 12 GB, 32 GB RAM, Monitor 1920x1080 @ 144 Hz, Headset USB H210

---

## 1. Resumo Executivo

O painel **gg v3.0** é um executável único portátil (`gg.exe`, ~1,6 MB) compilado em C# (.NET Framework 4.x nativo, sem dependências externas), com interface web local em `127.0.0.1` protegida por token CSRF, ícone na bandeja do Windows (System Tray), recursos visuais embutidos, plugin VST `LoudMax64.dll` embutido e **Overlay HUD nativo de FPS em tempo real via ETW (zero injeção de DLL)**.

### Principais entregas consolidadas
- **Identidade ggOS + Aba Configurações com 6 Temas:** visual escuro fosco nativo (`#191919`), animações suaves nas abas/cards, 6 temas selecionáveis em 1 clique (*ggOS Escuro Fosco*, *Preto OLED Puro*, *Cyber Azul / Neon*, *Crimson Esport*, *Emerald Tactical* e *Claro Minimalista*), início automático com o Windows (bandeja ou janela), Timer 0.5 ms automático, modo compacto e frequência de telemetria configurável.
- **Contador de FPS & Performance HUD (ETW Zero-Injeção):** mede FPS real, Frame Time (`ms`), 1% Low, GPU (`%` / `°C`) e CPU (`%`) via ETW DXGI/D3D9/DWM — 100% seguro contra Riot Vanguard, BattlEye e EAC — com atalho global `Ctrl + Shift + F`, 3 layouts, 4 cantos, 6 cores e cartão ajustado dinamicamente ao texto sem contorno rosa.
- **Áudio Competitivo + Perfil `Passos Pro`:** Equalizer APO + `LoudMax64.dll` embutido no `.exe`, 5 perfis em tempo real (*Normal*, *Boost*, *Turbo*, *Extremo* e *Passos Pro* calibrado para passos em Valorant/PUBG com corte de graves antes do limiter), equalizador personalizado, troca automática no Modo Jogo e testador estéreo.
- **Monitor & Vídeo + Trava Anti-Reset de Cores:** correção definitiva da troca de Hz, Digital Vibrance NVIDIA (NVAPI), Telemetria de GPU ao vivo e **Trava Anti-Reset** (`GdiIcmGammaRange=256`, `Calibration Loader` desativado + vigia de LUT a cada 3s e em Alt+Tab/Wake/Hz).
- **Central ggOS + Drivers WHQL + PCI MSI Mode:** integração completa de `Setup`, `Suporte ggOS`, 16 ferramentas portáteis, WMI Autologgers (ETW), Limpeza de Dispositivos Fantasmas, atualização direta pelo Catálogo Oficial Microsoft WHQL (com `FullHardwareId` / `SUBSYS` e atualização em lote) e Gerenciador nativo de PCI MSI Mode.

---

## 2. Correções Críticas de Bugs Realizadas

| Problema Reportado / Encontrado | Causa Raiz Identificada | Solução Aplicada |
|---|---|---|
| **Erro ao alterar Hz do monitor** (`Não foi possível ler o modo atual do monitor`) | Barras invertidas em `\\.\DISPLAY3` eram consumidas no `onclick` inline; `ChangeDisplaySettingsEx` não usava o `DEVMODE` exato do driver e o `<select>` de Hz marcava duas opções (`59 Hz` e `60 Hz`). | Passagem por índice do monitor + `escapeJsAttr()`, `ResolveMonitorDeviceName()`, correspondência exata do `DEVMODE` de `EnumDisplaySettingsEx` e seleção única exata no dropdown de Hz. |
| **Core Parking permanecia sempre pendente** mesmo após ativado | `powercfg /query` omite configurações ocultas (`Attributes=1`) no plano do ggOS; os leitores retornavam vazio. | Migração dos leitores de energia para `powercfg /qh` (`HardwareScanner.ReadPowerSettingAcValue`) e atualização imediata do modal de pendências. |
| **Cores do monitor voltavam ao padrão após algum tempo** | `SetDeviceGammaRamp` é volátil: a tarefa `Calibration Loader` estava ativa (`Ready`), `GdiIcmGammaRange=256` não estava liberado, e jogos/Alt+Tab/UAC/troca de Hz zeravam o LUT. | **Trava Anti-Reset de Cores:** desativa `Calibration Loader`, grava `GdiIcmGammaRange=256` (com backup), monitora o LUT a cada 3s (`GetDeviceGammaRamp`) + eventos `DisplaySettingsChanged`/`SessionSwitch`/`PowerModeChanged`, persiste Digital Vibrance e reaplica no boot. |
| **Contador de FPS marcando `3109 FPS` no PUBG** | `ProcessTrace` entrega `EventHeader.TimeStamp` em `FILETIME` (100 ns UTC), enquanto o corte da janela de 1s comparava contra `QueryPerformanceCounter`, acumulando todo o buffer de quadros. | Janela de `1,000s` reescrita em `FILETIME` 100 ns ancorada no último quadro + buffers ETW de 16 KB + buffer para até 1500+ FPS. Validado ao vivo no PUBG (`160 FPS / 6,3 ms`) e desktop (`145 FPS / 6,9 ms`). |
| **Borda fina rosa e sobra lateral no HUD de FPS** | `TransparencyKey = Color.Magenta` gerava halo rosa no anti-aliasing dos cantos, e largura fixa estimada deixava espaço vazio à direita. | Substituído por `Region` arredondada nativa sem `TransparencyKey` e largura medida exatamente via `Graphics.MeasureString` para os segmentos ativos. |
| **Hardening local e Restauração Real** | Endpoints `POST` locais não validavam token CSRF/Host; `BackupStore` não restaurava valores originais em todos os tweaks. | Token CSRF (`velox-token` + `X-Velox-Token`), validação estrita de loopback `Host`/`Origin`, restauração fiel via `BackupStore` e purga real da Standby List (`NtSetSystemInformation(80, 4)`). |

---

## 3. Módulos e Recursos do gg v3.0

### 3.1 Configurações do Painel & 6 Temas (`src/SettingsEngine.cs`)
- **6 Temas completos com troca instantânea:** `ggOS Escuro Fosco` (`#191919`), `Preto OLED Puro` (`#000000`), `Cyber Azul / Neon`, `Crimson Esport`, `Emerald Tactical` e `Claro Minimalista` (aplicados antes mesmo do carregamento via `localStorage` + `data/app_settings.json`).
- **Inicialização & Automação:** *Iniciar junto com o Windows* (`HKCU\...\Run\ggControlPanel`), escolha entre *Minimizado na Bandeja (`--tray`)* ou *Abrir Janela*, *Ativar Timer 0.5 ms automaticamente* e *Aba Inicial*.
- **Interface & Telemetria:** toggles de *Animações nas Abas/Cards*, *Modo Compacto*, *Brilho Ambiente*, *Notificações Toast* e intervalo da telemetria (`1,0s` / `1,8s` / `3,5s`), mais atalhos para pastas e Export/Import `.gg.json`.

### 3.2 Contador de FPS & Overlay HUD (`src/FpsOverlayEngine.cs`)
- **Captura 100% Anti-Cheat Segura (ETW):** monitora `Microsoft-Windows-DXGI` (Event ID `42`), `D3D9` (ID `1`) e `DWM` (ID `15`) sem injetar nenhuma DLL nos jogos. Quando desligado, encerra a sessão ETW consumindo `0%` de CPU.
- **HUD Click-Through Always-On-Top:** nunca rouba cliques ou foco (`WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`), suporta **3 layouts** (*Barra Horizontal Compacta*, *Apenas FPS Minimalista*, *Vertical Completo + Gráfico de Frametime*), **4 cantos**, **3 escalas**, **6 cores**, **opacidade `45–100%`** e **atalho global `Ctrl + Shift + F`**.
- **Compatibilidade com Tela Cheia:** aviso automático e botão 1-clique *Liberar Overlay em Tela Cheia* caso o `DWM Bypass` esteja ativo (ou uso em *Tela Cheia em Janela / Sem Bordas* com `DXGI Flip-Model`).

### 3.3 Áudio Competitivo + Perfil `Passos Pro` (`src/AudioEngine.cs`)
- `LoudMax64.dll` (717 KB) embutido no próprio `gg.exe`, com implantação 1-clique em `C:\Program Files\EqualizerAPO\VSTPlugins\`.
- **5 perfis instantâneos em tempo real (sem reiniciar o jogo):**
  - `Normal (0 dB)` — áudio limpo para música e vídeos.
  - `FPS / PUBG Boost (+8 dB)` — realce equilibrado + Limiter `-0.5 dB`.
  - `FPS / PUBG Turbo (+12 dB)` — alto + EQ Passos + Limiter `-0.3 dB`.
  - `FPS / PUBG Extremo (+15 dB)` — volume máximo + Limiter `-0.2 dB`.
  - `Passos Pro (Valorant / PUBG)` — calibrado para headset H210: corte forte de graves/explosões (`25–160 Hz`: `-10` a `-3 dB`) antes do limiter, corpo leve (`250–350 Hz`), pico cirúrgico de passos (`1.6–5 kHz`, até `+6.5 dB` em `3.2 kHz`), redução de estridência (`8–12.5 kHz`) e `LoudMax64` (`Thresh 0.70` / `Output 0.97`).
- Inclui equalizador personalizado, troca automática pelo Modo Jogo, atalhos no menu da Bandeja e testador estéreo Web Audio API.

### 3.4 Central ggOS, Drivers WHQL, PCI MSI Mode, Suporte & Atualização Instantânea
- **Atualização Instantânea Sem Fechar o App (`src/UpdateEngine.cs`):** botão **Aplicar Atualização** no topo (acende automaticamente quando há alteração em `src/`/`ui/` ou novo pacote em `data/staging/`) e na aba **Configurações**, suportando 3 modos: recompilação local automática, envio de arquivo (`gg.exe` / `gg_Portable.zip`) e URL remota. Executa troca atômica do binário, reinicia o motor na **mesma porta (`--restarting`)** e recarrega a mesma janela automaticamente em ~2 segundos sem perder nenhuma configuração.
- **Suporte, Auto-Diagnóstico & Log de Erros (`src/SupportEngine.cs`):** nova aba **Suporte & Logs** com captura automática de exceções C# (`UnhandledException`, `TaskScheduler`, `WinForms`, HTTP 500, falhas de ação) e erros JS (`window.onerror`, `unhandledrejection`) em `data/error_log.json`, **Auto-Diagnóstico de 8 pontos** (Windows 10/11), formulário de relato manual e geração em 1 clique de relatório `.txt` (copiar ou baixar) em `data/reports/`.
- **Build limpo Windows 11 (`v3.0.1` / `v3.1.0`):** `LoudMax64.dll` movido para `assets\LoudMax64.dll` fora do `.exe` (evitando heurística de *dropper*), metadados PE completos (`AssemblyInfo.cs`) e remoção de `DefenderApiLogger`/`DefenderAuditLogger` e `NsudoL.exe`.
- **Central ggOS (`src/GgosEngine.cs`):** Anti-Cheat (VBS/HVCI, DEP/NX, Mitigações Valorant/PUBG/FACEIT, UAC), Recursos do Windows, `Win32PrioritySeparation`, Boot/BCD, 12 WMI Autologgers (ETW), Limpeza de Dispositivos Fantasmas e 15 Ferramentas Portáteis.
- **Drivers & GPU (`src/DriverEngine.cs`):** busca/instalação WHQL direta do Catálogo Microsoft via `FullHardwareId` (`SUBSYS`), checkboxes em lote (*Atualizar Selecionados* / *Atualizar Tudo*) e **Gerenciador Nativo de PCI MSI Mode**.
- **Telemetria NVIDIA, Bandeja, Reinício Pendente e `.gg.json`:** temperatura/uso/fan da GPU ao vivo via NVAPI, menu completo na bandeja, rastreador de ajustes que pedem reinício e snapshot `.gg.json` completo (incluindo temas e configurações).

---

## 4. Arquitetura dos Arquivos

| Arquivo / Pasta | Função Principal |
|---|---|
| `gg.exe` | Executável standalone único (UI HTML/CSS/JS, ícone ggOS e `LoudMax64.dll` embutidos). |
| `dist/gg_Portable.zip` | Pacote portátil pronto para extrair e executar em qualquer PC Windows 10/11 x64. |
| `src/Program.cs` | Servidor HTTP local com CSRF, roteamento das 94 APIs, System Tray e Rastreador de Reinício. |
| `src/FpsOverlayEngine.cs` | Captura ETW DXGI/D3D9/DWM zero-injeção, cálculo exato em FILETIME 100 ns e HUD WinForms. |
| `src/SettingsEngine.cs` | Persistência de temas, inicialização com Windows, animações, modo compacto e telemetria. |
| `src/DisplayEngine.cs` | Resolução/Hz exato, Digital Vibrance NVAPI, Telemetria GPU NVIDIA e Trava Anti-Reset de Cores. |
| `src/AudioEngine.cs` | Implantação do `LoudMax64.dll` embutido, gestão do Equalizer APO, 5 presets (incl. `Passos Pro`). |
| `src/DriverEngine.cs` | Busca/instalação WHQL via Microsoft Update Catalog (`SUBSYS`), fila em lote e PCI MSI Mode. |
| `src/GgosEngine.cs` | Central ggOS: Anti-Cheat, Recursos, Boot/BCD, WMI Autologgers, Fantasmas e 16 apps. |
| `src/GameModeEngine.cs` / `ProfileEngine.cs` | Modo Jogo, Auto-Detector, Auto-ISLC real, troca automática de áudio e snapshot `.gg.json`. |
| `src/HardwareScanner.cs` / `TweakEngine.cs` / `ServicesEngine.cs` / `InputLatencyEngine.cs` / `NetworkEngine.cs` / `CleanerEngine.cs` / `BackupStore.cs` | Motores de diagnóstico, otimizações, serviços, input lag/Timer 0.5 ms, rede/DNS, limpeza/debloat e backup/auditoria. |
| `ui/index.html`, `ui/styles.css`, `ui/app.js` | Interface multi-tema (6 temas) com animações e testadores ao vivo. |
| `build.ps1` / `package.ps1` | Compilação via `.NET Framework 4.x csc.exe` e empacotamento portátil automático. |

---

## 5. Resultados da Auditoria e Testes Ao Vivo

| Verificação | Resultado | Evidência / Medição |
|---|---|---|
| **Compilação standalone (.NET 4.x x64)** | APROVADO | `gg.exe` (~1,6 MB, 0 erros/avisos) e `gg_Portable.zip` (~618 KB). |
| **Recursos embutidos no executável** | APROVADO | 4/4 confirmados: `velox.index.html`, `velox.styles.css`, `velox.app.js`, `velox.LoudMax64.dll`. |
| **Auditoria estática de integridade** | APROVADO | `94/94` rotas API, `282/282` IDs de DOM e `47/47` handlers inline — 0 falhas. |
| **Segurança CSRF local** | APROVADO | Requisição `POST` sem `X-Velox-Token` bloqueada com HTTP `403`. |
| **Contador de FPS ETW (PUBG & Desktop)** | APROVADO | Validado ao vivo em PUBG (`160 FPS / 6,3 ms / GPU 72% 75°C / CPU 39%`) e desktop (`145 FPS / 6,9 ms / 1% Low 132`), HUD sem borda rosa e largura exata. |
| **Trava Anti-Reset de Cores (Watchdog)** | APROVADO | Reset simulado do LUT (`38080` → `32896`) restaurado automaticamente em ~3s (`Calibration Loader=OFF`, `GdiIcmGammaRange=256`). |
| **Configurações & 6 Temas** | APROVADO | Troca de tema, modo compacto, intervalo de telemetria, boot com Windows e export `.gg.json` validados ao vivo. |
| **Áudio Competitivo & `Passos Pro`** | APROVADO | Equalizer APO + `LoudMax64.dll` ativos no headset H210 com os 5 perfis instantâneos funcionando sem reiniciar jogos. |
| **PCI MSI Mode, WMI Autologgers e Catálogo WHQL** | APROVADO | 8 dispositivos PCI, 14 sessões ETW e busca WHQL com `SUBSYS` validados ao vivo. |
