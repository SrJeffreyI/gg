using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class GgosEngine
    {
        private const string SupportDir = @"C:\Program Files\GGOS";
        private const string WinOptDir = @"C:\Program Files\Windows Optimization";

        private static string SetupDir
        {
            get
            {
                string ggSetup = Path.Combine(SupportDir, "Setup");
                if (Directory.Exists(ggSetup)) return ggSetup;
                string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string p = Path.Combine(desk, "Setup");
                if (Directory.Exists(p)) return p;
                string pub = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Setup");
                return Directory.Exists(pub) ? pub : ggSetup;
            }
        }

        private static readonly byte[] MitValorantBytes = HexToBytes("232222222223222222222222222222222222222222222222");
        private static readonly byte[] MitClassicBytes = HexToBytes("222222222222222222222222222222222222222222222222");

        public static GgosStatusResponse GetStatus()
        {
            GgosStatusResponse resp = new GgosStatusResponse();
            string bcdOut = CommandRunner.Run("bcdedit.exe", "/enum {current}", 5000);

            resp.AntiCheat = ReadAntiCheatStatus(bcdOut);
            resp.Boot = ReadBootState(bcdOut);
            resp.Features = BuildFeatureToggles();
            resp.Advanced = BuildAdvancedToggles();
            resp.UiTweaks = BuildUiToggles();
            resp.NetflixPatchActive = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\PEAUTH", "Start", 3) == 2;
            resp.SetupItems = BuildSetupItems();
            resp.OptTools = BuildOptTools();
            return resp;
        }

        private static GgosAntiCheatStatus ReadAntiCheatStatus(string bcdOut)
        {
            GgosAntiCheatStatus ac = new GgosAntiCheatStatus();
            ac.OemModel = HardwareScanner.ReadString(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation", "Model", "");
            ac.SupportDirExists = Directory.Exists(SupportDir);
            ac.SetupDirExists = Directory.Exists(SetupDir);
            ac.IsGgosDetected = ac.SupportDirExists || ac.OemModel.IndexOf("ggOS", StringComparison.OrdinalIgnoreCase) >= 0;
            ac.DevconAvailable = !string.IsNullOrEmpty(FindToolExe("devcon.exe"));

            // DEP/NX from bcdedit
            string nxVal = ExtractBcdValue(bcdOut, "nx");
            if (nxVal.Equals("AlwaysOff", StringComparison.OrdinalIgnoreCase)) ac.DepNxMode = "AlwaysOff";
            else if (nxVal.Equals("OptIn", StringComparison.OrdinalIgnoreCase)) ac.DepNxMode = "OptIn";
            else if (nxVal.Equals("OptOut", StringComparison.OrdinalIgnoreCase)) ac.DepNxMode = "OptOut";
            else if (nxVal.Equals("AlwaysOn", StringComparison.OrdinalIgnoreCase)) ac.DepNxMode = "AlwaysOn";
            else ac.DepNxMode = "Padrão (OptIn)";

            // Hypervisor launch type
            string hvVal = ExtractBcdValue(bcdOut, "hypervisorlaunchtype");
            ac.HypervisorAuto = hvVal.Equals("Auto", StringComparison.OrdinalIgnoreCase);

            // CFG & MitigationOptions
            ac.CfgEnabled = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "EnableCfg", 1) == 1;
            byte[] mitBytes = ReadBinary(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationOptions");
            if (mitBytes == null || mitBytes.Length == 0)
            {
                ac.MitigationProfile = "windows_default";
            }
            else if (BytesMatchPrefix(mitBytes, MitValorantBytes))
            {
                ac.MitigationProfile = "valorant_pubg";
            }
            else if (BytesMatchPrefix(mitBytes, MitClassicBytes))
            {
                ac.MitigationProfile = "ggos_classic";
            }
            else
            {
                ac.MitigationProfile = "custom";
            }

            // VBS & HVCI
            int polBlock = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", "EnableVirtualizationBasedSecurity", -1);
            int vbsReg = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0);
            int hvciReg = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0);
            ac.VbsEnabled = vbsReg == 1 && polBlock != 0;
            ac.HvciEnabled = hvciReg == 1 && polBlock != 0;
            ac.VbsRunning = QueryVbsRunning();

            // TPM & Secure Boot
            int tpmStart = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\TPM", "Start", 4);
            ac.TpmServiceReady = tpmStart != 4;
            ac.SecureBootEnabled = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 0) == 1;

            // UAC
            ac.UacEnabled = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 1) == 1;
            return ac;
        }

        private static bool QueryVbsRunning()
        {
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\Microsoft\Windows\DeviceGuard");
                scope.Connect();
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard")))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        if (obj["VirtualizationBasedSecurityStatus"] != null)
                            return Convert.ToInt32(obj["VirtualizationBasedSecurityStatus"]) == 2;
                    }
                }
            }
            catch { }
            return false;
        }

        private static GgosBootState ReadBootState(string bcdOut)
        {
            GgosBootState b = new GgosBootState();
            int w32 = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 2);
            b.Win32PriorityHex = "0x" + unchecked((uint)w32).ToString("X");

            string upt = ExtractBcdValue(bcdOut, "useplatformtick");
            b.UsePlatformTick = upt.Equals("Yes", StringComparison.OrdinalIgnoreCase);

            string tsc = ExtractBcdValue(bcdOut, "tscsyncpolicy");
            if (tsc.Equals("Enhanced", StringComparison.OrdinalIgnoreCase)) b.TscSyncPolicy = "enhanced";
            else if (tsc.Equals("Legacy", StringComparison.OrdinalIgnoreCase)) b.TscSyncPolicy = "legacy";
            else b.TscSyncPolicy = "default";

            string bm = ExtractBcdValue(bcdOut, "bootmenupolicy");
            b.BootMenuPolicy = bm.Equals("Legacy", StringComparison.OrdinalIgnoreCase) ? "legacy" : "standard";

            b.TcpAutotuning = ReadTcpAutotuning();
            return b;
        }

        private static string ReadTcpAutotuning()
        {
            try
            {
                string outStr = CommandRunner.Run("netsh", "int tcp show global", 4000);
                foreach (string line in outStr.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string low = line.ToLowerInvariant();
                    if (low.Contains("autotuning") || low.Contains("ajuste automático da janela") || low.Contains("ajuste automatico da janela"))
                    {
                        int c = line.IndexOf(':');
                        if (c >= 0)
                        {
                            string v = line.Substring(c + 1).Trim().ToLowerInvariant();
                            if (v.Contains("disabled") || v.Contains("desabilitado")) return "disabled";
                            return "normal";
                        }
                    }
                }
            }
            catch { }
            return "normal";
        }

        private static List<GgosToggleItem> BuildFeatureToggles()
        {
            List<GgosToggleItem> list = new List<GgosToggleItem>();

            // 1. Bluetooth
            bool btOn = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\bthserv", "Start", 4) != 4;
            list.Add(MakeToggle("ggos_bluetooth", "features", "Conectividade", "Bluetooth (Serviços, Drivers & Dispositivos)",
                "Ativa ou desativa completamente a pilha Bluetooth (bthserv, BTAGService, BthAvctpSvc, BluetoothUserService, 11 drivers BTH e devcon =Bluetooth).",
                "Bluetooth\\bluetooth-ativar / desativar-padrao.bat",
                btOn ? "Bluetooth Ativado" : "Desativado (Padrão ggOS)", btOn, "Ativado", "Desativado", true, "Seguro"));

            // 2. Wi-Fi
            bool wifiOn = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\WlanSvc", "Start", 4) != 4;
            list.Add(MakeToggle("ggos_wifi", "features", "Conectividade", "Wi-Fi / WLAN (WlanSvc + vwififlt)",
                "Ativa ou desativa os serviços e filtros de rede sem fio Wi-Fi (ideal desativar em Desktops conectados apenas no cabo Ethernet).",
                "Wi-Fi\\wifi-ativar / wifi-desativar.bat",
                wifiOn ? "Wi-Fi Ativado" : "Desativado (Só Cabo)", wifiOn, "Ativado", "Desativado", true, "Seguro"));

            // 3. Impressão
            bool printOn = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Spooler", "Start", 4) != 4;
            list.Add(MakeToggle("ggos_printing", "features", "Hardware", "Impressão & Impressoras (Spooler + PrintNotify)",
                "Ativa ou desativa a fila de impressão, PrintNotify, PrintWorkflowUserSvc e classes PnP =Printer / =PrintQueue.",
                "Impressao (Impressoras)\\impressao-ativar / desativar-padrao.bat",
                printOn ? "Impressão Ativa" : "Desativada (Padrão ggOS)", printOn, "Ativada", "Desativada", true, "Seguro"));

            // 4. VPN e PPPoE
            bool vpnOn = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\RasMan", "Start", 4) != 4;
            list.Add(MakeToggle("ggos_vpn", "features", "Rede", "Conexões VPN & PPPoE (RasMan + Drivers RAS)",
                "Ativa ou desativa o suporte a conexões VPN (PPTP, L2TP, SSTP, AgileVPN) e discagem PPPoE no Windows.",
                "Conexoes VPN e PPPoE\\vpn-e-pppoe-ativar / desativar-padrao.bat",
                vpnOn ? "VPN/PPPoE Ativo" : "Desativado (Padrão ggOS)", vpnOn, "Ativo", "Desativado", true, "Seguro"));

            // 5. SMB / Rede Local
            bool smbOn = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\LanmanWorkstation", "Start", 4) != 4;
            list.Add(MakeToggle("ggos_smb", "features", "Rede", "Rede Local & Compartilhamento de Pastas (SMB / Lanman)",
                "Ativa ou desativa LanmanWorkstation, rdbss, KSecPkg e AutoShare para acessar pastas compartilhadas na rede local.",
                "Rede Local e Compartilhamento (SMB)\\smb-ativar / desativar-padrao.bat",
                smbOn ? "SMB Ativado" : "Desativado (Padrão ggOS)", smbOn, "Ativo", "Desativado", true, "Seguro"));

            // 6. Notificações Gerais (sempre preservando NVIDIA App + 0 alertas Segurança)
            bool notifOn = HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0) == 1 &&
                           HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter", 1) == 0;
            list.Add(MakeToggle("ggos_notifications", "features", "Sistema", "Notificações Gerais do Windows (Sem Alertas de Segurança)",
                "Liga ou silencia a Central de Ações e toasts mantendo SEMPRE o WpnUserService ativo (compatibilidade total com NVIDIA App) e alertas da Central de Segurança silenciados.",
                "Notificacoes\\notificacoes-ativar-sem-alerta-seguranca / desativar-padrao.bat",
                notifOn ? "Notificações Ativas (Segurança Silenciada)" : "Silenciadas (Padrão ggOS v3)", notifOn, "Ativas", "Silenciadas", true, "Seguro"));

            // 7. FSE & GameBar (Ativado = FSE ggOS / GameBar OFF)
            bool fseGgos = HardwareScanner.ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 0) == 1 &&
                           HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 1) == 0;
            list.Add(MakeToggle("ggos_fse_gamebar", "features", "Jogos", "Tela Cheia Exclusiva (FSE) & Xbox GameBar OFF",
                "Ativado aplica o perfil ggOS (prioriza Tela Cheia Exclusiva e desliga Xbox GameBar/GameDVR). Desativado permite a Xbox GameBar (útil para Xbox Game Pass / Ryzen X3D).",
                "Tela Cheia Exclusiva (FSE e GameBar)\\ativar-fse-desativar-gamebar-padrao.reg",
                fseGgos ? "FSE ggOS + GameBar OFF" : "GameBar Permitida", fseGgos, "FSE ggOS", "GameBar ON", false, "Seguro"));

            // 8. Armazenamento SSD vs HDD (Ativado = Otimização SSD padrão ggOS)
            bool ssdMode = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher", 3) == 0 &&
                           HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SysMain", "Start", 2) == 4;
            list.Add(MakeToggle("ggos_storage_ssd", "features", "Armazenamento", "Perfil Armazenamento SSD (Prefetch/SysMain/FontCache OFF)",
                "Ativado aplica o perfil SSD padrão ggOS (TRIM ativo, Prefetch/Superfetch/SysMain/FontCache desativados). Desativado aplica o perfil HDD mecânico.",
                "Armazenamento (SSD e HDD)\\otimizacao-ssd-padrao / otimizacao-hdd.reg",
                ssdMode ? "Modo SSD (Padrão ggOS)" : "Modo HDD Mecânico", ssdMode, "SSD", "HDD", true, "Seguro"));

            // 9. Diagnóstico & Solução de Problemas do Windows
            bool diagOn = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\DPS", "Start", 4) != 4;
            list.Add(MakeToggle("ggos_diagnostics", "features", "Diagnóstico", "Solução de Problemas & Diagnóstico Windows (DPS + DiagLog)",
                "Ativa ou desativa o serviço DPS, NoInteractiveServices e Autologger\\DiagLog (ative temporariamente se precisar rodar os solucionadores nativos do Windows).",
                "Solucao de Problemas\\solucao-problemas-windows-ativar / desativar.bat",
                diagOn ? "Diagnóstico Ativo" : "Desativado (Padrão ggOS)", diagOn, "Ativo", "Desativado", true, "Seguro"));

            return list;
        }

        private static List<GgosToggleItem> BuildAdvancedToggles()
        {
            List<GgosToggleItem> list = new List<GgosToggleItem>();

            // 1. MPO OFF (OverlayTestMode = 5)
            bool mpoOff = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 0) == 5;
            list.Add(MakeToggle("ggos_mpo_off", "advanced", "GPU", "Desativar MPO (Multi-Plane Overlay = 5)",
                "Impede o compositor DWM de usar overlays MPO, eliminando piscadas, stuttering em Alt+Tab e engasgos em navegadores/jogos.",
                @"HKLM\SOFTWARE\Microsoft\Windows\Dwm -> OverlayTestMode = 5",
                mpoOff ? "MPO Desativado (Padrão v2)" : "MPO Padrão Windows", mpoOff, "Desativado", "Padrão", true, "Seguro"));

            // 2. GPU Preemption OFF (EnablePreemption = 0)
            bool preemptOff = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Scheduler", "EnablePreemption", 1) == 0;
            list.Add(MakeToggle("ggos_gpu_preemption_off", "advanced", "GPU", "Desativar GPU Preemption (Avançado)",
                "Impede o agendador de vídeo de interromper quadros já em renderização (pode reduzir input lag em alguns jogos, ou causar engasgos em outros — teste!).",
                @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Scheduler -> EnablePreemption = 0",
                preemptOff ? "Preemption Desativado" : "Ativado (Padrão ggOS)", preemptOff, "Desativado", "Padrão", true, "Avançado"));

            // 3. LargeSystemCache
            bool lscOn = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "LargeSystemCache", 0) == 1;
            list.Add(MakeToggle("ggos_largesystemcache", "advanced", "Memória", "Ativar LargeSystemCache (Cache de Arquivos na RAM)",
                "Prioriza memória RAM para cache do sistema de arquivos (recomendado manter DESATIVADO em jogos, ativar apenas para servidores/edição pesada).",
                @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management -> LargeSystemCache",
                lscOn ? "Ativado (1)" : "Desativado (0 — Padrão ggOS)", lscOn, "Ativado", "Padrão (0)", true, "Moderado"));

            // 4. Serviço MMCSS
            bool mmcssOn = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MMCSS", "Start", 2) != 4;
            list.Add(MakeToggle("ggos_mmcss_service", "advanced", "Áudio & Kernel", "Serviço MMCSS (Multimedia Class Scheduler)",
                "Controla o serviço de agendamento multimídia usado por jogos e áudio de baixa latência (Padrão ggOS: ATIVADO; desative apenas para testes extremos).",
                @"HKLM\SYSTEM\CurrentControlSet\Services\MMCSS -> Start = 2 (Ativo) / 4 (Desativado)",
                mmcssOn ? "Ativado (Padrão ggOS)" : "Desativado", mmcssOn, "Ativo", "Desativado", true, "Moderado"));

            // 5. Power Throttling OFF (Desktop padrão ggOS)
            bool ptOff = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 0) == 1;
            list.Add(MakeToggle("ggos_powerthrottling_off", "advanced", "Energia", "Desativar Power Throttling (Desktop Padrão ggOS)",
                "Desliga o estrangulamento de energia da CPU em desktops (em notebooks, desligue esta opção para economizar bateria).",
                @"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling -> PowerThrottlingOff = 1",
                ptOff ? "Desativado (Desktop ggOS)" : "Ativo (Notebook)", ptOff, "Desktop OFF", "Notebook ON", true, "Seguro"));

            return list;
        }

        private static List<GgosToggleItem> BuildUiToggles()
        {
            List<GgosToggleItem> list = new List<GgosToggleItem>();

            // 1. Alt+Tab Clássico vs Moderno
            bool classicAltTab = HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "AltTabSettings", 0) == 1;
            list.Add(MakeToggle("ggos_ui_alttab_classic", "ui", "Interface", "Alt+Tab Clássico Instantâneo (Sem Miniaturas Pesadas)",
                "Ativado usa o Alt+Tab clássico ultrarrápido do ggOS (AltTabSettings=1). Desativado restaura o Alt+Tab moderno com pré-visualização.",
                @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer -> AltTabSettings",
                classicAltTab ? "Alt+Tab Clássico (ggOS)" : "Alt+Tab Padrão Windows", classicAltTab, "Clássico", "Moderno", false, "Seguro"));

            // 2. Miniaturas da Barra de Tarefas
            int hoverTime = HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ExtendedUIHoverTime", 0);
            bool thumbsEnabled = hoverTime < 10000;
            list.Add(MakeToggle("ggos_ui_taskbar_thumbs", "ui", "Interface", "Miniaturas ao Passar o Mouse na Barra de Tarefas",
                "Ativado mostra miniaturas instantaneamente (ExtendedUIHoverTime=0). Desativado atrasa/oculta as pré-visualizações (30000 ms).",
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced -> ExtendedUIHoverTime",
                thumbsEnabled ? "Miniaturas Ativas (0 ms)" : "Ocultas (" + hoverTime + " ms)", thumbsEnabled, "Ativas", "Ocultas", false, "Seguro"));

            // 3. Menu de Contexto: Executar com Prioridade
            bool hasPriorityCtx = RegistryKeyExists(Registry.LocalMachine, @"SOFTWARE\Classes\exefile\shell\RunWithPriority") ||
                                  RegistryKeyExists(Registry.LocalMachine, @"SOFTWARE\Classes\exefile\shell\Priority");
            list.Add(MakeToggle("ggos_ui_ctx_priority", "ui", "Menu de Contexto", "Menu de Contexto 'Executar com Prioridade' (.exe)",
                "Permite clicar com o botão direito em qualquer .exe e escolher a prioridade de CPU (ou remover do menu se preferir mais limpo).",
                @"HKLM\SOFTWARE\Classes\exefile\shell\RunWithPriority",
                hasPriorityCtx ? "Presente no Menu" : "Removido", hasPriorityCtx, "Ativo", "Removido", false, "Seguro"));

            // 4. Menu de Contexto: Planos de Energia
            bool hasPowerCtx = RegistryKeyExists(Registry.ClassesRoot, @"DesktopBackground\Shell\Power Plan") ||
                               RegistryKeyExists(Registry.ClassesRoot, @"DesktopBackground\Shell\PowerPlan");
            list.Add(MakeToggle("ggos_ui_ctx_power", "ui", "Menu de Contexto", "Menu de Contexto 'Planos de Energia' (Área de Trabalho)",
                "Exibe ou remove o atalho rápido de troca de Plano de Energia ao clicar com o botão direito na Área de Trabalho.",
                @"HKCR\DesktopBackground\Shell\Power Plan",
                hasPowerCtx ? "Presente no Menu" : "Removido", hasPowerCtx, "Ativo", "Removido", false, "Seguro"));

            return list;
        }

        private static List<GgosToolItem> BuildSetupItems()
        {
            List<GgosToolItem> list = new List<GgosToolItem>();
            string sDir = SetupDir;

            list.Add(MakeTool("setup_brave", "Brave Browser", "1) Navegador", "Instalador leve do Brave (bloqueador nativo de anúncios)",
                Path.Combine(sDir, @"1) Instalar Navegador\BraveSetup.exe"), "https://brave.com/download/", false));
            list.Add(MakeTool("setup_chrome", "Google Chrome", "1) Navegador", "Instalador oficial do Google Chrome",
                Path.Combine(sDir, @"1) Instalar Navegador\ChromeSetup.exe"), "https://www.google.com/chrome/", false));
            list.Add(MakeTool("setup_firefox", "Mozilla Firefox", "1) Navegador", "Instalador oficial do Mozilla Firefox",
                Path.Combine(sDir, @"1) Instalar Navegador\FirefoxSetup.exe"), "https://www.mozilla.org/firefox/", false));

            list.Add(MakeTool("setup_nvcleanstall", "NVCleanstall (Driver NVIDIA Limpo)", "2) GPU & Drivers", "Instala apenas Display Driver + PhysX sem bloat/overlay/telemetria",
                Path.Combine(WinOptDir, @"NVCleanstall\NVCleanstall.exe"), "https://www.techpowerup.com/nvcleanstall/", false));
            list.Add(MakeTool("setup_nv_guide_img", "Print: Configs Recomendadas NVCleanstall", "2) GPU & Drivers", "Abre a imagem de referência com as opções exatas do NVCleanstall",
                Path.Combine(sDir, @"2) Instalar Drivers de GPU\Configuracoes Recomendadas NVCleanstall.png"), "", false));
            list.Add(MakeTool("setup_sdio", "Snappy Driver Installer Origin (SDIO)", "3) Drivers Adicionais", "Detecta e instala drivers de Chipset, Rede, Áudio e USB",
                Path.Combine(WinOptDir, @"Snappy Driver Installer Origin\SDIO_x64.exe"), "https://www.glenn.delahoy.com/snappy-driver-installer-origin/", false));

            list.Add(MakeTool("setup_datetime", "Configurar Data, Hora e Fuso Horário", "4) Sistema", "Abre o painel clássico de data, hora e sincronização",
                "timedate.cpl", "", false, true));
            list.Add(MakeTool("setup_language", "Configurar Idioma / Teclado", "4) Sistema", "Abre Configurações de Idioma e Região do Windows",
                "ms-settings:regionlanguage", "", false, true));
            string dxLocal = Path.Combine(SupportDir, @"Troubleshooting\DirectX Setup.exe");
            if (!File.Exists(dxLocal)) dxLocal = Path.Combine(SupportDir, @"Solucao de Problemas\DirectX Setup.exe");
            list.Add(MakeTool("setup_directx", "Instalar DirectX (Jun 2010)", "4) Sistema", "Runtimes DirectX 9/10/11 legados exigidos por jogos",
                dxLocal, "https://www.microsoft.com/en-us/download/details.aspx?id=35", false));
            list.Add(MakeTool("setup_msstore", "Instalar Microsoft Store / Xbox / GameBar", "4) Sistema", "Abre repositório oficial ggOS para restaurar Store/Xbox se precisar",
                "", "https://github.com/getggos/apps", false));

            return list;
        }

        private static List<GgosToolItem> BuildOptTools()
        {
            List<GgosToolItem> list = new List<GgosToolItem>();

            list.Add(MakeTool("opt_nvcleanstall", "NVCleanstall", "GPU & Drivers", "Instalação limpa Driver-Only NVIDIA sem telemetria", Path.Combine(WinOptDir, @"NVCleanstall\NVCleanstall.exe"), "", false));
            list.Add(MakeTool("opt_nvpi", "NVIDIA Profile Inspector", "GPU & Drivers", "Ajustes ocultos de driver NVIDIA (Frame Limiter, Ultra Low Latency, Resizable BAR)", Path.Combine(WinOptDir, @"Nvidia Profile Inspector\nvidiaProfileInspector.exe"), "", false));
            list.Add(MakeTool("opt_ddu", "Display Driver Uninstaller (DDU)", "GPU & Drivers", "Remove completamente rastros de drivers de vídeo NVIDIA/AMD/Intel", Path.Combine(WinOptDir, @"Display Driver Uninstaller\Display Driver Uninstaller.exe"), "", false));
            string radeonPath = Path.Combine(WinOptDir, @"Radeon Software Slimmer\RadeonSoftwareSlimmer.exe");
            if (!File.Exists(radeonPath)) radeonPath = Path.Combine(WinOptDir, @"RadeonSoftwareSlimmer\RadeonSoftwareSlimmer.exe");
            list.Add(MakeTool("opt_radeon", "Radeon Software Slimmer", "GPU & Drivers", "Instalação enxuta de drivers AMD Radeon sem bloat", radeonPath, "", false));
            list.Add(MakeTool("opt_msi", "MSI Mode Utility v3", "Hardware & Latência", "Habilita interrupções MSI em GPU, Áudio, USB e Placa de Rede", Path.Combine(WinOptDir, @"MSI Mode Utility\MSI_util_v3.exe"), "", false));
            list.Add(MakeTool("opt_sdio", "Snappy Driver Installer Origin", "GPU & Drivers", "Atualizador offline/online de drivers de sistema (Chipset, Rede, Áudio)", Path.Combine(WinOptDir, @"Snappy Driver Installer Origin\SDIO_x64.exe"), "", false));
            list.Add(MakeTool("opt_autoruns", "Sysinternals Autoruns", "Sistema & Processos", "Auditoria completa de tudo que inicia com o Windows", Path.Combine(WinOptDir, @"Autoruns\Autoruns.exe"), "", false));
            list.Add(MakeTool("opt_procexp", "Sysinternals Process Explorer", "Sistema & Processos", "Gerenciador de tarefas avançado (threads, DLLs, handles, prioridade)", Path.Combine(WinOptDir, @"Process Explorer\Process Explorer.exe"), "", false));
            list.Add(MakeTool("opt_serviwin", "ServiWin (Drivers & Serviços)", "Sistema & Processos", "Visualiza e controla drivers do kernel e serviços", Path.Combine(WinOptDir, @"Serviwin\serviwin.exe"), "", false));
            list.Add(MakeTool("opt_tcpview", "Sysinternals TCPView", "Rede", "Monitora conexões TCP/UDP em tempo real por processo", Path.Combine(WinOptDir, @"TCP View\TCPView.exe"), "", false));
            list.Add(MakeTool("opt_netlat", "Network Latency View", "Rede", "Mede latência TCP real de cada servidor conectado", Path.Combine(WinOptDir, @"Network Latency View\NetworkLatencyView.exe"), "", false));
            list.Add(MakeTool("opt_devman", "DevManView", "Hardware & Latência", "Gerenciador de dispositivos avançado com visão de dispositivos fantasmas", Path.Combine(WinOptDir, @"DevManView\DevManView.exe"), "", false));
            list.Add(MakeTool("opt_memclean", "Memory Cleaner", "Memória & Limpeza", "Limpeza manual/automática de Working Set e Standby List", Path.Combine(WinOptDir, @"Memory Cleaner\memorycleaner.exe"), "", false));
            list.Add(MakeTool("opt_cleanmgr", "Cleanmgr+", "Memória & Limpeza", "Limpeza avançada de disco e caches do Windows", Path.Combine(WinOptDir, @"Cleanmgr+\Cleanmgr+.exe"), "", false));
            list.Add(MakeTool("opt_dismpp", "Dism++ x64", "Sistema & Processos", "Manutenção profunda de WinSxS, drivers, recursos e limpeza", Path.Combine(WinOptDir, @"Dism++\Dism++x64.exe"), "", false));

            return list;
        }

        // === ACTIONS: ANTI-CHEAT & UAC ===
        public static ActionResult ApplyAntiCheatAction(string action)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Ajustes de Anti-Cheat / VBS / UAC exigem Modo Administrador.");

            try
            {
                string o;
                switch (action)
                {
                    case "hvci_on":
                        Program.MarkRebootPending("VBS + HVCI");
                        DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", "EnableVirtualizationBasedSecurity");
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 1);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "RequirePlatformSecurityFeatures", 1);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "Locked", 0);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 1);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Locked", 0);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "WasEnabledBy", 2);
                        CommandRunner.RunWithExitCode("sc.exe", "config hvservice start= demand", 4000, out o);
                        CommandRunner.RunWithExitCode("bcdedit.exe", "/set hypervisorlaunchtype auto", 4000, out o);
                        AuditLogger.Log("GGOS_ANTICHEAT", "VBS+HVCI", "Ativados para Riot Vanguard / Anti-Cheats", true);
                        return ActionResult.Ok("VBS + HVCI (Integridade de Memória) ativados para Riot Vanguard / Anti-Cheats! Reinicie o PC.");

                    case "hvci_off":
                        Program.MarkRebootPending("VBS + HVCI OFF");
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0);
                        CommandRunner.RunWithExitCode("bcdedit.exe", "/set hypervisorlaunchtype off", 4000, out o);
                        AuditLogger.Log("GGOS_ANTICHEAT", "VBS+HVCI", "Desativados para Máximo FPS", true);
                        return ActionResult.Ok("VBS + HVCI desativados para Máximo FPS! (Atenção: pode impedir Riot Vanguard se sua conta exigir HVCI). Reinicie o PC.");

                    case "dep_optin":
                        Program.MarkRebootPending("DEP/NX OptIn");
                        CommandRunner.RunWithExitCode("bcdedit.exe", "/set nx OptIn", 4000, out o);
                        AuditLogger.Log("GGOS_ANTICHEAT", "DEP/NX", "OptIn (Anti-Cheat)", true);
                        return ActionResult.Ok("DEP/NX configurado para OptIn (compatível com Valorant, PUBG e FACEIT)! Reinicie o PC.");

                    case "dep_off":
                        Program.MarkRebootPending("DEP/NX AlwaysOff");
                        CommandRunner.RunWithExitCode("bcdedit.exe", "/set nx AlwaysOff", 4000, out o);
                        AuditLogger.Log("GGOS_ANTICHEAT", "DEP/NX", "AlwaysOff (Máx FPS)", true);
                        return ActionResult.Ok("DEP/NX desativado (AlwaysOff). Atenção: pode impedir Valorant/Vanguard de abrir! Reinicie o PC.");

                    case "mit_valorant":
                        Program.MarkRebootPending("Mitigações Valorant/PUBG");
                        SetBinary(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationAuditOptions", MitClassicBytes);
                        SetBinary(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationOptions", MitValorantBytes);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "EnableCfg", 1);
                        CommandRunner.RunWithExitCode("bcdedit.exe", "/set nx OptIn", 4000, out o);
                        AuditLogger.Log("GGOS_ANTICHEAT", "Mitigações", "Perfil Valorant/PUBG/FACEIT (DEP+CFG ON, Spectre OFF)", true);
                        return ActionResult.Ok("Mitigações configuradas para Valorant / PUBG / FACEIT (DEP + CFG ativos, Spectre/Meltdown desligados)! Reinicie o PC.");

                    case "mit_classic":
                        Program.MarkRebootPending("Mitigações ggOS Clássico");
                        SetBinary(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationAuditOptions", MitClassicBytes);
                        SetBinary(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationOptions", MitClassicBytes);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "EnableCfg", 0);
                        AuditLogger.Log("GGOS_ANTICHEAT", "Mitigações", "Perfil ggOS Clássico (Todas OFF)", true);
                        return ActionResult.Ok("Perfil ggOS Clássico aplicado (todas mitigações OFF). Atenção: pode bloquear Vanguard! Reinicie o PC.");

                    case "mit_windows":
                        Program.MarkRebootPending("Mitigações Padrão Windows");
                        DeleteValueSafe(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationAuditOptions");
                        DeleteValueSafe(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationOptions");
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "EnableCfg", 1);
                        CommandRunner.RunWithExitCode("bcdedit.exe", "/deletevalue nx", 4000, out o);
                        AuditLogger.Log("GGOS_ANTICHEAT", "Mitigações", "Padrão Windows restaurado", true);
                        return ActionResult.Ok("Mitigações restauradas ao padrão original do Windows! Reinicie o PC.");

                    case "uac_on":
                        Program.MarkRebootPending("UAC Ativado");
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin", 5);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableInstallerDetection", 1);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 1);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableSecureUIAPaths", 1);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableUIADesktopToggle", 0);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "PromptOnSecureDesktop", 1);
                        AuditLogger.Log("GGOS_UAC", "UAC", "Ativado", true);
                        return ActionResult.Ok("Controle de Conta de Usuário (UAC) ativado! Reinicie o PC.");

                    case "uac_off":
                        Program.MarkRebootPending("UAC Desativado");
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin", 0);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableInstallerDetection", 0);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 0);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableSecureUIAPaths", 0);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableUIADesktopToggle", 1);
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "PromptOnSecureDesktop", 0);
                        AuditLogger.Log("GGOS_UAC", "UAC", "Desativado (Padrão ggOS)", true);
                        return ActionResult.Ok("UAC desativado (Padrão ggOS)! Reinicie o PC.");

                    default:
                        return ActionResult.Fail("Ação Anti-Cheat desconhecida: " + action);
                }
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao aplicar configuração: " + ex.Message);
            }
        }

        // === ACTIONS: FEATURE / ADVANCED / UI TOGGLES ===
        public static ActionResult ApplyToggle(string id, bool enable)
        {
            try
            {
                string o;
                string devcon = FindToolExe("devcon.exe");
                switch (id)
                {
                    case "ggos_bluetooth":
                        RequireAdmin();
                        string[] btDrivers = new string[] { "BthA2dp", "BthEnum", "BthHFEnum", "BthLEEnum", "BthMini", "BthPan", "BTHPORT", "BTHUSB", "HidBth", "Microsoft_Bluetooth_AvrcpTransport", "RFCOMM" };
                        string[] btServices = new string[] { "BluetoothUserService", "BTAGService", "BthAvctpSvc", "bthserv" };
                        if (enable)
                        {
                            if (!string.IsNullOrEmpty(devcon)) CommandRunner.RunWithExitCode(devcon, "enable =Bluetooth", 6000, out o);
                            foreach (string d in btDrivers) CommandRunner.RunWithExitCode("sc.exe", "config " + d + " start= demand", 3000, out o);
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\BluetoothUserService", "Start", 3);
                            foreach (string s in btServices) CommandRunner.RunWithExitCode("sc.exe", "config " + s + " start= demand", 3000, out o);
                            if (!string.IsNullOrEmpty(devcon)) CommandRunner.RunWithExitCode(devcon, "enable BTH*", 6000, out o);
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(devcon)) CommandRunner.RunWithExitCode(devcon, "disable BTH*", 6000, out o);
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\BluetoothUserService", "Start", 4);
                            foreach (string s in btServices) { CommandRunner.RunWithExitCode("sc.exe", "config " + s + " start= disabled", 3000, out o); StopSvcSafe(s); }
                            if (!string.IsNullOrEmpty(devcon)) CommandRunner.RunWithExitCode(devcon, "disable =Bluetooth", 6000, out o);
                        }
                        AuditLogger.Log("GGOS_FEAT", "Bluetooth", enable ? "Ativado" : "Desativado", true);
                        return ActionResult.Ok(enable ? "Bluetooth ativado! Instale o driver se necessário e reinicie o PC." : "Bluetooth desativado (Padrão ggOS)! Reinicie o PC.");

                    case "ggos_wifi":
                        RequireAdmin();
                        if (enable)
                        {
                            CommandRunner.RunWithExitCode("sc.exe", "config vwififlt start= system", 4000, out o);
                            CommandRunner.RunWithExitCode("sc.exe", "start vwififlt", 4000, out o);
                            CommandRunner.RunWithExitCode("sc.exe", "config WlanSvc start= auto", 4000, out o);
                            CommandRunner.RunWithExitCode("sc.exe", "start WlanSvc", 4000, out o);
                        }
                        else
                        {
                            CommandRunner.RunWithExitCode("sc.exe", "config vwififlt start= demand", 4000, out o);
                            CommandRunner.RunWithExitCode("sc.exe", "config WlanSvc start= disabled", 4000, out o);
                            StopSvcSafe("WlanSvc");
                        }
                        AuditLogger.Log("GGOS_FEAT", "Wi-Fi", enable ? "Ativado" : "Desativado", true);
                        return ActionResult.Ok(enable ? "Serviços de Wi-Fi (WlanSvc + vwififlt) ativados!" : "Serviços de Wi-Fi desativados! Reinicie o PC.");

                    case "ggos_printing":
                        RequireAdmin();
                        if (enable)
                        {
                            if (!string.IsNullOrEmpty(devcon))
                            {
                                CommandRunner.RunWithExitCode(devcon, "enable \"=Printer\"", 5000, out o);
                                CommandRunner.RunWithExitCode(devcon, "enable \"=PrintQueue\"", 5000, out o);
                            }
                            CommandRunner.RunWithExitCode("sc.exe", "config Spooler start= auto", 4000, out o);
                            CommandRunner.RunWithExitCode("sc.exe", "config PrintNotify start= demand", 4000, out o);
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\PrintWorkflowUserSvc", "Start", 3);
                            CommandRunner.RunWithExitCode("sc.exe", "start Spooler", 4000, out o);
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(devcon))
                            {
                                CommandRunner.RunWithExitCode(devcon, "disable \"=Printer\"", 5000, out o);
                                CommandRunner.RunWithExitCode(devcon, "disable \"=PrintQueue\"", 5000, out o);
                            }
                            CommandRunner.RunWithExitCode("sc.exe", "config Spooler start= disabled", 4000, out o);
                            StopSvcSafe("Spooler");
                        }
                        AuditLogger.Log("GGOS_FEAT", "Impressão", enable ? "Ativada" : "Desativada", true);
                        return ActionResult.Ok(enable ? "Impressão ativada (Spooler + PrintNotify)!" : "Impressão desativada (Padrão ggOS)!");

                    case "ggos_vpn":
                        RequireAdmin();
                        string[] vpnDrv = new string[] { "PptpMiniport", "RasAgileVpn", "Rasl2tp", "RasSstp", "RasPppoe" };
                        foreach (string d in vpnDrv)
                            CommandRunner.RunWithExitCode("sc.exe", "config " + d + " start= " + (enable ? "demand" : "disabled"), 3000, out o);
                        CommandRunner.RunWithExitCode("sc.exe", "config RasMan start= " + (enable ? "auto" : "disabled"), 4000, out o);
                        if (!enable) StopSvcSafe("RasMan");
                        AuditLogger.Log("GGOS_FEAT", "VPN/PPPoE", enable ? "Ativado" : "Desativado", true);
                        return ActionResult.Ok(enable ? "Suporte a VPN e PPPoE ativado! Reinicie o PC." : "Suporte a VPN e PPPoE desativado (Padrão ggOS)! Reinicie o PC.");

                    case "ggos_smb":
                        RequireAdmin();
                        CommandRunner.RunWithExitCode("sc.exe", "config rdbss start= " + (enable ? "system" : "demand"), 4000, out o);
                        CommandRunner.RunWithExitCode("sc.exe", "config KSecPkg start= " + (enable ? "boot" : "disabled"), 4000, out o);
                        CommandRunner.RunWithExitCode("sc.exe", "config LanmanWorkstation start= " + (enable ? "auto" : "disabled"), 4000, out o);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "AutoShareServer", enable ? 1 : 0);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "AutoShareWks", enable ? 1 : 0);
                        if (!enable) StopSvcSafe("LanmanWorkstation");
                        AuditLogger.Log("GGOS_FEAT", "SMB/Lanman", enable ? "Ativado" : "Desativado", true);
                        return ActionResult.Ok(enable ? "Rede Local / SMB (LanmanWorkstation) ativado! Reinicie o PC." : "Rede Local / SMB desativado (Padrão ggOS)! Reinicie o PC.");

                    case "ggos_notifications":
                        RequireAdmin();
                        // Always keep WpnUserService active (NVIDIA App / WinRT compatibility!) & Security Center muted
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\WpnService", "Start", enable ? 2 : 3);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\WpnUserService", "Start", 2);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\WpnUserService", "UserServiceFlags", 3);
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", enable ? 1 : 0);
                        if (enable)
                        {
                            DeleteValueSafe(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings", "NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND");
                            DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\CurrentVersion\PushNotifications", "NoToastApplicationNotification");
                            DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\CurrentVersion\PushNotifications", "NoCloudApplicationNotification");
                            DeleteValueSafe(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter");
                            DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter");
                        }
                        else
                        {
                            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings", "NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND", 0);
                            SetDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\CurrentVersion\PushNotifications", "NoToastApplicationNotification", 1);
                            SetDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\CurrentVersion\PushNotifications", "NoCloudApplicationNotification", 1);
                            SetDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter", 1);
                            SetDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter", 1);
                        }
                        SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "HideSCAHealth", 1);
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "HideSCAHealth", 1);
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\Windows.SystemToast.SecurityAndMaintenance", "Enabled", 0);
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\Windows.SystemToast.SecurityAndMaintenance", "ShowInActionCenter", 0);
                        AuditLogger.Log("GGOS_FEAT", "Notificações", enable ? "Ativadas (Segurança Silenciada)" : "Silenciadas (Padrão v3)", true);
                        return ActionResult.Ok(enable
                            ? "Notificações gerais ativadas (alertas da Central de Segurança permanecem silenciados e NVIDIA App intacto)! Reinicie o PC."
                            : "Notificações silenciadas no padrão ggOS v3 (NVIDIA App preservado)! Reinicie o PC.");

                    case "ggos_fse_gamebar":
                        RequireAdmin();
                        if (enable)
                        {
                            SetDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 0);
                            SetDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 0);
                            SetDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "GamePanelStartupTipIndex", 3);
                            SetDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "ShowStartupPanel", 0);
                            SetDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0);
                            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_DSEBehavior", 2);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 1);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_EFSEFeatureFlags", 0);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehavior", 2);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 1);
                            SetDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0);
                            SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\PolicyManager\default\ApplicationManagement\AllowGameDVR", "value", 0);
                        }
                        else
                        {
                            DeleteValueSafe(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode");
                            DeleteValueSafe(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
                            DeleteValueSafe(Registry.CurrentUser, @"Software\Microsoft\GameBar", "ShowStartupPanel");
                            DeleteValueSafe(Registry.CurrentUser, @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled");
                            DeleteValueSafe(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
                            DeleteValueSafe(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_DSEBehavior");
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 0);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_EFSEFeatureFlags", 0);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0);
                            DeleteValueSafe(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehavior");
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2);
                            SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 0);
                            DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR");
                            SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\PolicyManager\default\ApplicationManagement\AllowGameDVR", "value", 1);
                        }
                        AuditLogger.Log("GGOS_FEAT", "FSE/GameBar", enable ? "FSE ggOS + GameBar OFF" : "GameBar Permitida", true);
                        return ActionResult.Ok(enable ? "Tela Cheia Exclusiva (FSE) ativada e Xbox GameBar desativada!" : "Xbox GameBar permitida (FSE padrão restaurado)!");

                    case "ggos_storage_ssd":
                        RequireAdmin();
                        string prefPath = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters";
                        if (enable)
                        {
                            SetDword(Registry.LocalMachine, prefPath, "EnableBootTrace", 0);
                            SetDword(Registry.LocalMachine, prefPath, "EnablePrefetcher", 0);
                            SetDword(Registry.LocalMachine, prefPath, "EnableSuperfetch", 0);
                            SetDword(Registry.LocalMachine, prefPath, "SfTracingState", 0);
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "DisableDeleteNotification", 0);
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\FontCache", "Start", 4);
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SysMain", "Start", 4);
                            StopSvcSafe("SysMain");
                        }
                        else
                        {
                            DeleteValueSafe(Registry.LocalMachine, prefPath, "EnableBootTrace");
                            SetDword(Registry.LocalMachine, prefPath, "EnablePrefetcher", 3);
                            SetDword(Registry.LocalMachine, prefPath, "EnableSuperfetch", 3);
                            DeleteValueSafe(Registry.LocalMachine, prefPath, "SfTracingState");
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "DisableDeleteNotification", 1);
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\FontCache", "Start", 2);
                            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SysMain", "Start", 2);
                        }
                        AuditLogger.Log("GGOS_FEAT", "Armazenamento", enable ? "Otimização SSD" : "Otimização HDD", true);
                        return ActionResult.Ok(enable ? "Perfil SSD padrão ggOS aplicado (Prefetch/SysMain/FontCache OFF)! Reinicie o PC." : "Perfil HDD aplicado (Prefetch/SysMain/FontCache ON)! Reinicie o PC.");

                    case "ggos_diagnostics":
                        RequireAdmin();
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Windows", "NoInteractiveServices", enable ? 0 : 1);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\WMI\Autologger\DiagLog", "Start", enable ? 1 : 0);
                        CommandRunner.RunWithExitCode("sc.exe", "config DPS start= " + (enable ? "auto" : "disabled"), 4000, out o);
                        if (!enable) StopSvcSafe("DPS");
                        AuditLogger.Log("GGOS_FEAT", "Diagnóstico", enable ? "Ativado" : "Desativado", true);
                        return ActionResult.Ok(enable ? "Serviços de Diagnóstico e Solução de Problemas ativados! Reinicie o PC." : "Diagnóstico desativado (Padrão ggOS)! Reinicie o PC.");

                    case "ggos_mpo_off":
                        return DisplayEngine.ApplyDisplayTweak("disp_mpo_off", enable);

                    case "ggos_gpu_preemption_off":
                        RequireAdmin();
                        if (enable) SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Scheduler", "EnablePreemption", 0);
                        else DeleteValueSafe(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Scheduler", "EnablePreemption");
                        AuditLogger.Log("GGOS_ADV", "GPU Preemption", enable ? "Desativado (0)" : "Padrão", true);
                        return ActionResult.Ok(enable ? "GPU Preemption desativado (EnablePreemption=0)! Reinicie o PC." : "GPU Preemption restaurado ao padrão! Reinicie o PC.");

                    case "ggos_largesystemcache":
                        RequireAdmin();
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "LargeSystemCache", enable ? 1 : 0);
                        AuditLogger.Log("GGOS_ADV", "LargeSystemCache", enable ? "1" : "0", true);
                        return ActionResult.Ok(enable ? "LargeSystemCache ativado (1)! Reinicie o PC." : "LargeSystemCache desativado (0 — padrão ggOS)! Reinicie o PC.");

                    case "ggos_mmcss_service":
                        RequireAdmin();
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MMCSS", "Start", enable ? 2 : 4);
                        AuditLogger.Log("GGOS_ADV", "MMCSS Service", enable ? "Start=2" : "Start=4", true);
                        return ActionResult.Ok(enable ? "Serviço MMCSS ativado (padrão ggOS)! Reinicie o PC." : "Serviço MMCSS desativado! Reinicie o PC.");

                    case "ggos_powerthrottling_off":
                        RequireAdmin();
                        if (enable) SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1);
                        else DeleteValueSafe(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff");
                        AuditLogger.Log("GGOS_ADV", "PowerThrottlingOff", enable ? "1 (Desktop)" : "Removido (Notebook)", true);
                        return ActionResult.Ok(enable ? "Power Throttling desativado (Desktop padrão ggOS)!" : "Power Throttling reativado (modo Notebook)!");

                    case "ggos_ui_alttab_classic":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "AltTabSettings", enable ? 1 : 0);
                        AuditLogger.Log("GGOS_UI", "AltTabSettings", enable ? "1 (Clássico)" : "0 (Moderno)", true);
                        return ActionResult.Ok(enable ? "Alt+Tab Clássico ativado (reinicie o Explorer para aplicar imediatamente)!" : "Alt+Tab Padrão do Windows restaurado!");

                    case "ggos_ui_taskbar_thumbs":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ExtendedUIHoverTime", enable ? 0 : 30000);
                        AuditLogger.Log("GGOS_UI", "ExtendedUIHoverTime", enable ? "0" : "30000", true);
                        return ActionResult.Ok(enable ? "Miniaturas da barra de tarefas ativadas (reinicie o Explorer para efeito imediato)!" : "Miniaturas da barra de tarefas ocultadas!");

                    case "ggos_ui_ctx_priority":
                        RequireAdmin();
                        if (!enable)
                        {
                            DeleteSubKeyTreeSafe(Registry.LocalMachine, @"SOFTWARE\Classes\exefile\shell\RunWithPriority");
                            DeleteSubKeyTreeSafe(Registry.LocalMachine, @"SOFTWARE\Classes\exefile\shell\Priority");
                            AuditLogger.Log("GGOS_UI", "Menu Prioridade", "Removido", true);
                            return ActionResult.Ok("Opção 'Executar com Prioridade' removida do menu de contexto!");
                        }
                        else
                        {
                            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Classes\exefile\shell\RunWithPriority"))
                            {
                                k.SetValue("MUIVerb", "Executar com prioridade", RegistryValueKind.String);
                                k.SetValue("SubCommands", "", RegistryValueKind.String);
                            }
                            AddPrioritySubItem("01_High", "Alta (High)", "/high");
                            AddPrioritySubItem("02_AboveNormal", "Acima do Normal", "/abovenormal");
                            AddPrioritySubItem("03_Normal", "Normal", "/normal");
                            AddPrioritySubItem("04_BelowNormal", "Abaixo do Normal", "/belownormal");
                            AuditLogger.Log("GGOS_UI", "Menu Prioridade", "Restaurado", true);
                            return ActionResult.Ok("Opção 'Executar com Prioridade' adicionada ao menu de contexto de arquivos .exe!");
                        }

                    case "ggos_ui_ctx_power":
                        RequireAdmin();
                        if (!enable)
                        {
                            DeleteSubKeyTreeSafe(Registry.ClassesRoot, @"DesktopBackground\Shell\Power Plan");
                            DeleteSubKeyTreeSafe(Registry.ClassesRoot, @"DesktopBackground\Shell\PowerPlan");
                            AuditLogger.Log("GGOS_UI", "Menu Planos Energia", "Removido", true);
                            return ActionResult.Ok("Atalho 'Planos de Energia' removido do menu de contexto da Área de Trabalho!");
                        }
                        else
                        {
                            using (RegistryKey k = Registry.ClassesRoot.CreateSubKey(@"DesktopBackground\Shell\Power Plan"))
                            {
                                k.SetValue("MUIVerb", "Plano de Energia", RegistryValueKind.String);
                                k.SetValue("Icon", "powercpl.dll", RegistryValueKind.String);
                                k.SetValue("SubCommands", "", RegistryValueKind.String);
                            }
                            AddPowerPlanSubItem("01_ggOS", "ggOS Desktop Gaming", "33333333-3333-3333-3333-333333333333");
                            AddPowerPlanSubItem("02_High", "Alto Desempenho", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
                            AddPowerPlanSubItem("03_Balanced", "Equilibrado", "381b4222-f694-41f0-9685-ff5bb260df2e");
                            AuditLogger.Log("GGOS_UI", "Menu Planos Energia", "Restaurado", true);
                            return ActionResult.Ok("Atalho 'Plano de Energia' restaurado no menu de contexto da Área de Trabalho!");
                        }

                    default:
                        return ActionResult.Fail("Ajuste ggOS não encontrado: " + id);
                }
            }
            catch (UnauthorizedAccessException)
            {
                return ActionResult.Fail("Este ajuste exige Modo Administrador.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao aplicar ajuste ggOS: " + ex.Message);
            }
        }

        // === ACTIONS: WIN32PRIORITYSEPARATION & BOOT/BCD ===
        public static ActionResult SetWin32PriorityHex(string hexStr)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar Win32PrioritySeparation exige Modo Administrador.");

            if (string.IsNullOrWhiteSpace(hexStr))
                return ActionResult.Fail("Valor hexadecimal inválido.");

            string clean = hexStr.Trim();
            if (clean.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) clean = clean.Substring(2);
            uint parsed;
            if (!uint.TryParse(clean, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                return ActionResult.Fail("Hexadecimal inválido: " + hexStr);

            int oldVal = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 38);
            BackupStore.SaveOriginalIfAbsent(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\PriorityControl\Win32PrioritySeparation", oldVal.ToString());
            SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", unchecked((int)parsed));
            AuditLogger.Log("GGOS_WIN32PS", "Win32PrioritySeparation", "0x" + parsed.ToString("X"), true);
            return ActionResult.Ok("Win32PrioritySeparation definido para 0x" + parsed.ToString("X") + "!");
        }

        public static ActionResult ApplyBootOrNetSetting(string kind, string value)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar configurações de Boot / BCD / Autotuning exige Modo Administrador.");

            string o;
            switch (kind)
            {
                case "tscsync":
                    if (value == "enhanced") CommandRunner.RunWithExitCode("bcdedit.exe", "/set tscsyncpolicy enhanced", 4000, out o);
                    else if (value == "legacy") CommandRunner.RunWithExitCode("bcdedit.exe", "/set tscsyncpolicy legacy", 4000, out o);
                    else CommandRunner.RunWithExitCode("bcdedit.exe", "/deletevalue tscsyncpolicy", 4000, out o);
                    AuditLogger.Log("GGOS_BOOT", "TscSyncPolicy", value, true);
                    return ActionResult.Ok("TscSyncPolicy definida para '" + value + "'! Reinicie o PC.");

                case "bootmenu":
                    string bm = value == "legacy" ? "legacy" : "standard";
                    CommandRunner.RunWithExitCode("bcdedit.exe", "/set bootmenupolicy " + bm, 4000, out o);
                    AuditLogger.Log("GGOS_BOOT", "BootMenuPolicy", bm, true);
                    return ActionResult.Ok("Menu de Boot configurado para " + (bm == "legacy" ? "Legado (Tela Preta)" : "Padrão (Moderno)") + "!");

                case "platformtick":
                    bool enableTick = value == "yes" || value == "true";
                    if (enableTick) CommandRunner.RunWithExitCode("bcdedit.exe", "/set useplatformtick yes", 4000, out o);
                    else CommandRunner.RunWithExitCode("bcdedit.exe", "/deletevalue useplatformtick", 4000, out o);
                    AuditLogger.Log("GGOS_BOOT", "UsePlatformTick", enableTick ? "yes (Timers Sintéticos OFF)" : "default (Timers Sintéticos ON)", true);
                    return ActionResult.Ok(enableTick
                        ? "Timers Sintéticos desativados (UsePlatformTick=Yes — Padrão ggOS)! Reinicie o PC."
                        : "Timers Sintéticos ativados (UsePlatformTick removido — Padrão Windows)! Reinicie o PC.");

                case "autotuning":
                    string lvl = value == "disabled" ? "disabled" : "normal";
                    CommandRunner.RunWithExitCode("netsh", "int tcp set global autotuninglevel=" + lvl, 5000, out o);
                    AuditLogger.Log("GGOS_NET", "TCP Autotuning", lvl, true);
                    return ActionResult.Ok("TCP Autotuning configurado para '" + lvl + "'!");

                default:
                    return ActionResult.Fail("Configuração de boot desconhecida: " + kind);
            }
        }

        // === ACTIONS: TROUBLESHOOTING & REPAIRS ===
        public static ActionResult RunTroubleshootAction(string action)
        {
            try
            {
                string o;
                string devcon = FindToolExe("devcon.exe");
                switch (action)
                {
                    case "high_temps":
                        RequireAdmin();
                        if (!string.IsNullOrEmpty(devcon))
                        {
                            CommandRunner.RunWithExitCode(devcon, "enable \"ACPI\\ACPI000C*\"", 5000, out o);
                            CommandRunner.RunWithExitCode(devcon, "enable \"ACPI\\PNP0C14*\"", 5000, out o);
                        }
                        CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Get-PnpDevice | Where-Object { $_.InstanceId -like 'ACPI\\ACPI000C*' -or $_.InstanceId -like 'ACPI\\PNP0C14*' } | Enable-PnpDevice -Confirm:$false -ErrorAction SilentlyContinue\"", 10000, out o);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\WmiAcpi", "Start", 3);
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\acpipagr", "Start", 3);
                        AuditLogger.Log("GGOS_FIX", "Temperaturas Altas", "Gerenciamento de energia ACPI restaurado (WmiAcpi/acpipagr)", true);
                        return ActionResult.Ok("Gerenciamento de energia ACPI restaurado (reduz temperaturas em idle)! Reinicie o PC.");

                    case "netflix_patch":
                        RequireAdmin();
                        int cur = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\PEAUTH", "Start", 3);
                        int next = cur == 2 ? 3 : 2;
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\PEAUTH", "Start", next);
                        AuditLogger.Log("GGOS_FIX", "Patch Netflix (PEAUTH)", "Start=" + next, true);
                        return ActionResult.Ok(next == 2
                            ? "Patch Netflix/DRM ativado (PEAUTH Start=2)! Reinicie o PC."
                            : "PEAUTH retornado para Manual (Start=3).");

                    case "reset_search":
                        RequireAdmin();
                        DeleteSubKeyTreeSafe(Registry.LocalMachine, @"SOFTWARE\Microsoft\Cortana\Testability");
                        DeleteSubKeyTreeSafe(Registry.LocalMachine, @"SOFTWARE\Microsoft\Search\Testability");
                        foreach (string pn in new string[] { "SearchApp", "SearchUI" })
                        {
                            foreach (Process p in Process.GetProcessesByName(pn))
                            {
                                try { p.Kill(); } catch { }
                                finally { try { p.Dispose(); } catch { } }
                            }
                        }
                        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        string[] pkgs = new string[] {
                            "Microsoft.Windows.Search_cw5n1h2txyewy",
                            "Microsoft.Search_8wekyb3d8bbwe",
                            "Microsoft.Windows.Cortana_cw5n1h2txyewy",
                            "Microsoft.Cortana_8wekyb3d8bbwe"
                        };
                        string[] subDirs = new string[] { @"AC\AppCache", @"AC\INetCache", @"AC\INetCookies", @"AC\INetHistory" };
                        foreach (string pkg in pkgs)
                        {
                            foreach (string sd in subDirs)
                            {
                                string full = Path.Combine(localApp, "Packages", pkg, sd);
                                if (Directory.Exists(full)) { try { Directory.Delete(full, true); } catch { } }
                            }
                        }
                        AuditLogger.Log("GGOS_FIX", "Pesquisa Windows", "Cache do SearchApp/SearchUI redefinido", true);
                        return ActionResult.Ok("Pesquisa do Windows redefinida com sucesso!");

                    case "reregister_vc":
                        RequireAdmin();
                        foreach (string dll in new string[] { "ntdll.dll", "msdxm.ocx", "dxmasf.dll", "wmp.dll", "wmpdxm.dll" })
                            CommandRunner.RunWithExitCode("regsvr32.exe", "/s " + dll, 4000, out o);
                        AuditLogger.Log("GGOS_FIX", "Re-registrar DLLs", "regsvr32 executado em 5 DLLs/OCX", true);
                        return ActionResult.Ok("DLLs de sistema/mídia (DirectShow/WMP) re-registradas!");

                    case "reset_net_settings":
                        RequireAdmin();
                        CommandRunner.RunWithExitCode("netsh", "winsock reset", 6000, out o);
                        CommandRunner.RunWithExitCode("netsh", "int ipv4 reset", 6000, out o);
                        CommandRunner.RunWithExitCode("netsh", "int ipv6 reset", 6000, out o);
                        CommandRunner.RunWithExitCode("ipconfig", "/release", 5000, out o);
                        CommandRunner.RunWithExitCode("ipconfig", "/renew", 8000, out o);
                        CommandRunner.RunWithExitCode("ipconfig", "/flushdns", 4000, out o);
                        AuditLogger.Log("GGOS_FIX", "Reset Rede ggOS", "Winsock + IPv4/IPv6 + IP/DNS resetados", true);
                        return ActionResult.Ok("Configurações de rede (Winsock, IPv4/IPv6, DNS) redefinidas! Recomenda-se reiniciar o PC.");

                    case "reset_net_adapters":
                        RequireAdmin();
                        if (string.IsNullOrEmpty(devcon))
                            return ActionResult.Fail("devcon.exe não encontrado no sistema.");
                        CommandRunner.RunWithExitCode(devcon, "remove =net", 8000, out o);
                        CommandRunner.RunWithExitCode(devcon, "rescan", 10000, out o);
                        AuditLogger.Log("GGOS_FIX", "Adaptadores Rede", "devcon remove =net + rescan", true);
                        return ActionResult.Ok("Adaptadores de rede reinstalados e re-escaneados via devcon!");

                    case "restore_ggos_theme":
                        ApplyGgosDarkTheme();
                        AuditLogger.Log("GGOS_UI", "Tema ggOS", "Tema escuro padrão ggOS restaurado", true);
                        return ActionResult.Ok("Tema escuro padrão ggOS restaurado! Reinicie o Explorer para aplicar todas as cores.");

                    case "cleanup_ghosts":
                        RequireAdmin();
                        string dc = FindToolExe("DeviceCleanup.exe");
                        if (!string.IsNullOrEmpty(dc))
                        {
                            CommandRunner.RunWithExitCode(dc, "-s -n *", 15000, out o);
                            AuditLogger.Log("GGOS_FIX", "Dispositivos Fantasmas", "DeviceCleanup.exe -s -n * executado", true);
                            return ActionResult.Ok("Dispositivos fantasmas/desconectados removidos com sucesso via DeviceCleanup.exe!");
                        }
                        else
                        {
                            string psGhost = "$devs = Get-PnpDevice | Where-Object { $_.Status -eq 'Unknown' }; $cnt = 0; foreach ($d in $devs) { pnputil /remove-device $d.InstanceId | Out-Null; $cnt++ }; Write-Output $cnt";
                            CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + psGhost + "\"", 25000, out o);
                            AuditLogger.Log("GGOS_FIX", "Dispositivos Fantasmas", "Removidos via pnputil: " + o.Trim(), true);
                            return ActionResult.Ok("Limpeza de dispositivos fantasmas concluída (" + o.Trim() + " dispositivos antigos removidos)!");
                        }

                    case "open_directx":
                        string dx = Path.Combine(SupportDir, @"Troubleshooting\DirectX Setup.exe");
                        if (!File.Exists(dx)) dx = Path.Combine(SupportDir, @"Solucao de Problemas\DirectX Setup.exe");
                        if (File.Exists(dx))
                        {
                            Process.Start(new ProcessStartInfo(dx) { UseShellExecute = true });
                            return ActionResult.Ok("Abrindo instalador do DirectX...");
                        }
                        Process.Start(new ProcessStartInfo("https://www.microsoft.com/en-us/download/details.aspx?id=35") { UseShellExecute = true });
                        return ActionResult.Ok("DirectX local não encontrado; abrindo página oficial da Microsoft.");

                    case "open_support_folder":
                        if (Directory.Exists(SupportDir))
                        {
                            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + SupportDir + "\"") { UseShellExecute = true });
                            return ActionResult.Ok("Abrindo pasta Suporte (C:\\Program Files\\GGOS)...");
                        }
                        return ActionResult.Fail("Pasta C:\\Program Files\\GGOS não encontrada.");

                    case "open_setup_folder":
                        if (Directory.Exists(SetupDir))
                        {
                            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + SetupDir + "\"") { UseShellExecute = true });
                            return ActionResult.Ok("Abrindo pasta Setup...");
                        }
                        return ActionResult.Fail("Pasta Setup não encontrada.");

                    default:
                        return ActionResult.Fail("Ação de reparo desconhecida: " + action);
                }
            }
            catch (UnauthorizedAccessException)
            {
                return ActionResult.Fail("Esta ação exige Modo Administrador.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao executar ação: " + ex.Message);
            }
        }

        public static ActionResult LaunchTool(string id, bool asTrustedInstaller)
        {
            List<GgosToolItem> all = new List<GgosToolItem>();
            all.AddRange(BuildSetupItems());
            all.AddRange(BuildOptTools());
            GgosToolItem tool = all.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (tool == null) return ActionResult.Fail("Ferramenta não encontrada: " + id);

            try
            {
                if (!string.IsNullOrEmpty(tool.Path) && (tool.Path == "timedate.cpl" || tool.Path.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)))
                {
                    Process.Start(new ProcessStartInfo(tool.Path) { UseShellExecute = true });
                    AuditLogger.Log("GGOS_TOOL", tool.Name, "Aberto (" + tool.Path + ")", true);
                    return ActionResult.Ok("Abrindo " + tool.Name + "...");
                }

                if (!string.IsNullOrEmpty(tool.Path) && File.Exists(tool.Path))
                {
                    ProcessStartInfo psi = new ProcessStartInfo(tool.Path);
                    psi.UseShellExecute = true;
                    psi.WorkingDirectory = Path.GetDirectoryName(tool.Path);
                    Process.Start(psi);
                    AuditLogger.Log("GGOS_TOOL", tool.Name, "Executado: " + tool.Path, true);
                    return ActionResult.Ok("Abrindo " + tool.Name + "...");
                }

                if (!string.IsNullOrEmpty(tool.Url))
                {
                    Process.Start(new ProcessStartInfo(tool.Url) { UseShellExecute = true });
                    AuditLogger.Log("GGOS_TOOL", tool.Name, "Portal aberto: " + tool.Url, true);
                    return ActionResult.Ok("Abrindo página oficial de " + tool.Name + "...");
                }

                return ActionResult.Fail("Arquivo não encontrado neste PC: " + tool.Path);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao abrir " + tool.Name + ": " + ex.Message);
            }
        }

        private static void ApplyGgosDarkTheme()
        {
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3);
            SetBinary(Registry.CurrentUser, @"Control Panel\Desktop", "UserPreferencesMask", new byte[] { 0x90, 0x12, 0x03, 0x80, 0x10, 0x00, 0x00, 0x00 });
            SetString(Registry.CurrentUser, @"Control Panel\Desktop", "DragFullWindows", "1");
            SetString(Registry.CurrentUser, @"Control Panel\Desktop", "FontSmoothing", "2");
            SetString(Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0");
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "IconsOnly", 0);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect", 0);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow", 0);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\DWM", "AccentColor", unchecked((int)0x004d4d4d));
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\DWM", "AlwaysHibernateThumbnails", 0);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\DWM", "ColorizationAfterglow", unchecked((int)0xc44d4d4d));
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\DWM", "ColorizationColor", unchecked((int)0xc44d4d4d));
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\DWM", "EnableWindowColorization", 1);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0);
            SetString(Registry.CurrentUser, @"Control Panel\Colors", "Background", "25 25 25");
            SetString(Registry.CurrentUser, @"Control Panel\Desktop", "WallPaper", "");
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers", "BackgroundType", 1);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "StartColorMenu", 0x00424242);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentColorMenu", 0x004d4d4d);
            if (HardwareScanner.IsRunningAsAdmin())
            {
                SetString(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "Background", "25 25 25");
                SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Accent", "StartColorMenu", 0x00424242);
                SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentColorMenu", 0x004d4d4d);
            }
        }

        private static readonly string[][] ManagedAutologgers = new string[][]
        {
            new string[] { "AutoLogger-Diagtrack-Listener", "Telemetria DiagTrack (Coleta Microsoft)" },
            new string[] { "CloudExperienceHostOobe", "Telemetria de OOBE / Nuvem" },
            new string[] { "DiagLog", "Diagnóstico de Sistema (DPS)" },
            new string[] { "LwtNetLog", "Log de Rede Leve em Segundo Plano" },
            new string[] { "NtfsLog", "Log de Rastreamento NTFS" },
            new string[] { "RadioMgr", "Gerenciador de Rádio / Modo Avião" },
            new string[] { "ReadyBoot", "Trace de Boot ReadyBoot (desnecessário em SSD)" },
            new string[] { "SpoolerLogger", "Log do Spooler de Impressão" },
            new string[] { "UBPM", "Unified Background Process Manager Trace" },
            new string[] { "WdiContextLog", "Contexto de Diagnóstico WDI" },
            new string[] { "WiFiSession", "Trace de Sessões Wi-Fi" },
            new string[] { "Circular Kernel Context Logger", "Trace Circular do Kernel (ETW)" }
        };

        public static List<WmiAutologgerItem> GetWmiAutologgers()
        {
            List<WmiAutologgerItem> list = new List<WmiAutologgerItem>();
            string basePath = @"SYSTEM\CurrentControlSet\Control\WMI\Autologger";
            foreach (string[] def in ManagedAutologgers)
            {
                string keyPath = basePath + "\\" + def[0];
                if (!RegistryKeyExists(Registry.LocalMachine, keyPath)) continue;
                int start = HardwareScanner.ReadDword(Registry.LocalMachine, keyPath, "Start", 0);
                WmiAutologgerItem it = new WmiAutologgerItem();
                it.Name = def[0];
                it.Description = def[1];
                it.Enabled = start != 0;
                list.Add(it);
            }
            return list;
        }

        public static ActionResult SetWmiAutologger(string name, bool enable)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar WMI Autologgers exige Modo Administrador.");
            bool allowed = ManagedAutologgers.Any(x => x[0].Equals(name, StringComparison.OrdinalIgnoreCase));
            if (!allowed) return ActionResult.Fail("Autologger não gerenciado: " + name);
            string path = @"SYSTEM\CurrentControlSet\Control\WMI\Autologger\" + name;
            SetDword(Registry.LocalMachine, path, "Start", enable ? 1 : 0);
            Program.MarkRebootPending("WMI Autologger (" + name + ")");
            AuditLogger.Log("GGOS_ETW", name, "Start=" + (enable ? "1" : "0"), true);
            return ActionResult.Ok("WMI Autologger '" + name + "' " + (enable ? "ativado" : "desativado") + "! Reinicie o PC.");
        }

        public static ActionResult DisableAllTelemetryAutologgers(bool disableAll)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar WMI Autologgers exige Modo Administrador.");
            int count = 0;
            foreach (WmiAutologgerItem it in GetWmiAutologgers())
            {
                string path = @"SYSTEM\CurrentControlSet\Control\WMI\Autologger\" + it.Name;
                SetDword(Registry.LocalMachine, path, "Start", disableAll ? 0 : 1);
                count++;
            }
            Program.MarkRebootPending("WMI Autologgers (ETW)");
            AuditLogger.Log("GGOS_ETW", disableAll ? "Desativar Todos" : "Restaurar Todos", count + " sessões ETW atualizadas", true);
            return ActionResult.Ok(disableAll
                ? string.Format("{0} sessões WMI Autologger (ETW) desativadas no padrão ggOS! Reinicie o PC.", count)
                : string.Format("{0} sessões WMI Autologger reativadas.", count));
        }

        // === HELPERS ===
        private static void AddPrioritySubItem(string sub, string label, string flag)
        {
            string basePath = @"SOFTWARE\Classes\exefile\shell\RunWithPriority\shell\" + sub;
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(basePath))
                k.SetValue("MUIVerb", label, RegistryValueKind.String);
            using (RegistryKey cmd = Registry.LocalMachine.CreateSubKey(basePath + @"\command"))
                cmd.SetValue("", string.Format("cmd.exe /c start \"\" {0} \"%1\"", flag), RegistryValueKind.String);
        }

        private static void AddPowerPlanSubItem(string sub, string label, string guid)
        {
            string basePath = @"DesktopBackground\Shell\Power Plan\shell\" + sub;
            using (RegistryKey k = Registry.ClassesRoot.CreateSubKey(basePath))
                k.SetValue("MUIVerb", label, RegistryValueKind.String);
            using (RegistryKey cmd = Registry.ClassesRoot.CreateSubKey(basePath + @"\command"))
                cmd.SetValue("", "powercfg.exe /setactive " + guid, RegistryValueKind.String);
        }

        private static string FindToolExe(string fileName)
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string[] cands = new string[] {
                Path.Combine(winDir, fileName),
                Path.Combine(Environment.SystemDirectory, fileName)
            };
            foreach (string c in cands) if (File.Exists(c)) return c;
            return "";
        }

        private static string ExtractBcdValue(string bcdOutput, string key)
        {
            if (string.IsNullOrEmpty(bcdOutput)) return "";
            Match m = Regex.Match(bcdOutput, @"^\s*" + Regex.Escape(key) + @"\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        private static byte[] HexToBytes(string hex)
        {
            byte[] res = new byte[hex.Length / 2];
            for (int i = 0; i < res.Length; i++)
                res[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return res;
        }

        private static bool BytesMatchPrefix(byte[] actual, byte[] expected)
        {
            if (actual == null || actual.Length < 6) return false;
            int len = Math.Min(6, Math.Min(actual.Length, expected.Length));
            for (int i = 0; i < len; i++) if (actual[i] != expected[i]) return false;
            return true;
        }

        private static byte[] ReadBinary(RegistryKey root, string path, string name)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path))
                    return k != null ? k.GetValue(name) as byte[] : null;
            }
            catch { return null; }
        }

        private static bool RegistryKeyExists(RegistryKey root, string path)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path)) return k != null;
            }
            catch { return false; }
        }

        private static void SetDword(RegistryKey root, string path, string name, int val)
        {
            using (RegistryKey k = root.CreateSubKey(path)) k.SetValue(name, val, RegistryValueKind.DWord);
        }

        private static void SetString(RegistryKey root, string path, string name, string val)
        {
            using (RegistryKey k = root.CreateSubKey(path)) k.SetValue(name, val, RegistryValueKind.String);
        }

        private static void SetBinary(RegistryKey root, string path, string name, byte[] val)
        {
            using (RegistryKey k = root.CreateSubKey(path)) k.SetValue(name, val, RegistryValueKind.Binary);
        }

        private static void DeleteValueSafe(RegistryKey root, string path, string name)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path, true))
                    if (k != null && k.GetValue(name) != null) k.DeleteValue(name, false);
            }
            catch { }
        }

        private static void DeleteSubKeyTreeSafe(RegistryKey root, string path)
        {
            try { root.DeleteSubKeyTree(path, false); } catch { }
        }

        private static void StopSvcSafe(string name)
        {
            try
            {
                using (ServiceController sc = new ServiceController(name))
                {
                    if (sc.Status == ServiceControllerStatus.Running && sc.CanStop)
                    {
                        sc.Stop();
                        try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(2)); } catch { }
                    }
                }
            }
            catch { }
        }

        private static void RequireAdmin()
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                throw new UnauthorizedAccessException("Admin required");
        }

        private static GgosToggleItem MakeToggle(string id, string group, string cat, string name, string desc, string tech, string status, bool active, string actLbl, string inactLbl, bool reboot, string safety)
        {
            GgosToggleItem t = new GgosToggleItem();
            t.Id = id; t.Group = group; t.Category = cat; t.Name = name; t.Description = desc;
            t.TechNote = tech; t.StatusText = status; t.IsActive = active;
            t.ActiveLabel = actLbl; t.InactiveLabel = inactLbl; t.RequiresReboot = reboot; t.Safety = safety;
            return t;
        }

        private static GgosToolItem MakeTool(string id, string name, string cat, string desc, string path, string url, bool canTi, bool forceExists = false)
        {
            GgosToolItem item = new GgosToolItem();
            item.Id = id; item.Name = name; item.Category = cat; item.Description = desc;
            item.Path = path; item.Url = url; item.CanRunAsTi = canTi;
            item.Exists = forceExists || (!string.IsNullOrEmpty(path) && File.Exists(path));
            return item;
        }
    }
}

