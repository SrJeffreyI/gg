using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class AuditLogger
    {
        private static object _lock = new object();
        private static string LogPath
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "audit_log.json");
            }
        }

        public static void Log(string action, string target, string details, bool success)
        {
            lock (_lock)
            {
                try
                {
                    List<AuditEntry> entries = GetLogs();
                    AuditEntry entry = new AuditEntry();
                    entry.Timestamp = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
                    entry.Action = action;
                    entry.Target = target;
                    entry.Details = details;
                    entry.Success = success;
                    entries.Insert(0, entry);
                    if (entries.Count > 120) entries = entries.Take(120).ToList();
                    File.WriteAllText(LogPath, JsonHelper.Serialize(entries), System.Text.Encoding.UTF8);
                    if (!success && !string.Equals(action, "SUPORTE", StringComparison.OrdinalIgnoreCase))
                    {
                        SupportEngine.LogError("WARN", action + " / " + target, details, "");
                    }
                }
                catch { }
            }
        }

        public static List<AuditEntry> GetLogs()
        {
            lock (_lock)
            {
                try
                {
                    if (!File.Exists(LogPath)) return new List<AuditEntry>();
                    string json = File.ReadAllText(LogPath, System.Text.Encoding.UTF8);
                    List<AuditEntry> list = JsonHelper.Deserialize<List<AuditEntry>>(json);
                    return list != null ? list : new List<AuditEntry>();
                }
                catch { return new List<AuditEntry>(); }
            }
        }
    }

    public static class BackupStore
    {
        private static object _lock = new object();
        private static string BackupPath
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "backup_state.json");
            }
        }

        public static void SaveOriginalIfAbsent(string key, string value)
        {
            lock (_lock)
            {
                Dictionary<string, string> data = LoadAll();
                if (!data.ContainsKey(key))
                {
                    data[key] = value;
                    File.WriteAllText(BackupPath, JsonHelper.Serialize(data), System.Text.Encoding.UTF8);
                }
            }
        }

        public static string GetOriginal(string key, string fallback)
        {
            lock (_lock)
            {
                Dictionary<string, string> data = LoadAll();
                if (data.ContainsKey(key)) return data[key];
                return fallback;
            }
        }

        public static Dictionary<string, string> LoadAll()
        {
            lock (_lock)
            {
                try
                {
                    if (!File.Exists(BackupPath)) return new Dictionary<string, string>();
                    string json = File.ReadAllText(BackupPath, System.Text.Encoding.UTF8);
                    Dictionary<string, string> d = JsonHelper.Deserialize<Dictionary<string, string>>(json);
                    return d != null ? d : new Dictionary<string, string>();
                }
                catch { return new Dictionary<string, string>(); }
            }
        }
    }

    public static class TweakEngine
    {
        private const string UltimateGuid = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        private const string HighPerfGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        private const string BalancedGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";

        public static List<TweakItem> GetAllTweaks(HardwareProfile hw)
        {
            List<TweakItem> list = new List<TweakItem>();

            // === DESEMPENHO & CPU ===
            list.Add(BuildTweak("power_ultimate", "Plano Desempenho Máximo / Alto Desempenho", "Desempenho & CPU",
                "Evita quedas bruscas de clock da CPU durante jogos e cargas intensas, reduzindo micro-engasgos (stuttering).",
                "powercfg /setactive Ultimate/High Performance",
                "+FPS / Estabilidade", "Seguro", true,
                IsHighPerformancePowerPlan(),
                !hw.IsLaptop,
                hw.IsLaptop ? "Em notebooks prefira Equilibrado na bateria; ative apenas na tomada." : "Altamente recomendado para Desktops (" + hw.Cpu.Name + ").",
                hw.Os.ActivePowerPlanName));

            list.Add(BuildTweak("disable_power_throttling", "Desativar Power Throttling do Windows", "Desempenho & CPU",
                "Impede o Windows de reduzir artificialmente a energia de processos e núcleos da CPU sob demanda.",
                @"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling -> PowerThrottlingOff = 1",
                "-Latência", "Seguro", true,
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 0) == 1,
                !hw.IsLaptop,
                hw.IsLaptop ? "Opcional em notebook: aumenta responsividade, mas pode reduzir autonomia na bateria." : "Excelente para CPUs Desktop manterem clocks estáveis.",
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 0) == 1 ? "Desativado (Otimizado)" : "Padrão Windows"));

            list.Add(BuildTweak("mmcss_gaming", "Prioridade Multimídia & Agendamento de Jogos (MMCSS)", "Desempenho & CPU",
                "Configura o agendador do kernel (Multimedia SystemProfile) para priorizar threads de GPU e CPU para jogos ativos.",
                @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games -> GPU Priority=8, Priority=6, Scheduling Category=High",
                "+1% Lows", "Seguro", true,
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", 2) == 6,
                true,
                "Beneficia diretamente frame pacing em jogos competitivos e AAA no seu " + hw.Cpu.Name + ".",
                "Priority=" + HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", 2)));

            list.Add(BuildTweak("win32_priority", "Otimizar Resposta em Primeiro Plano (Win32PrioritySeparation)", "Desempenho & CPU",
                "Ajusta o quantum de CPU (0x26) para favorecer janelas e jogos em primeiro plano com menor latência de entrada.",
                @"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl -> Win32PrioritySeparation = 38 (0x26)",
                "-Input Lag", "Seguro", true,
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 2) == 38,
                true,
                "Reduz latência de resposta do sistema em jogos e apps interativos.",
                "Valor atual: 0x" + HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 2).ToString("X")));

            list.Add(BuildTweak("disable_hibernation", "Desativar Hibernação (Libera GB no SSD)", "Desempenho & CPU",
                "Remove o arquivo hiberfil.sys (que consome vários GB no SSD) e reduz gravações desnecessárias em Desktops.",
                "powercfg /hibernate off",
                "+Espaço SSD", "Seguro", true,
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 1) == 0,
                !hw.IsLaptop,
                hw.IsLaptop ? "Não recomendado em notebooks (usa hibernação para proteção de bateria)." : "No seu Desktop com " + hw.Ram.TotalGb + " GB de RAM, libera ~" + Math.Round(hw.Ram.TotalGb * 0.4, 1) + " GB no SSD.",
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 1) == 0 ? "Desativada" : "Ativada"));

            bool coreUnparked = IsCoreParkingDisabled();
            list.Add(BuildTweak("disable_core_parking", "Desativar Core Parking da CPU (100% Núcleos Acordados)", "Desempenho & CPU",
                "Impede o Windows de estacionar núcleos da CPU em modo ocioso (estilo ParkControl / Process Lasso), eliminando micro-engasgos ao acordar núcleos durante jogos.",
                "powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR CPMINCORES 100",
                "+1% Lows / -Stutter", "Seguro", true,
                coreUnparked,
                !hw.IsLaptop,
                hw.IsLaptop ? "Opcional em notebook: reduz stutters na tomada, pode elevar ligeiramente a temperatura." : "Excelente para CPUs Desktop manterem todos os " + hw.Cpu.Cores + " núcleos prontos instantaneamente.",
                coreUnparked ? "100% Desestacionados" : "Parking Padrão"));

            bool memCompOff = (hw != null && hw.Os != null) ? !hw.Os.MemoryCompressionEnabled : IsMemoryCompressionDisabled();
            list.Add(BuildTweak("disable_mem_compression", "Desativar Compressão de Memória (MMAgent)", "Disco & Memória",
                "Evita que o Windows gaste ciclos de CPU comprimindo páginas de RAM em segundo plano — achata picos de latência DPC em PCs com 16 GB+ de RAM.",
                "PowerShell: Disable-MMAgent -MemoryCompression",
                "-Overhead CPU", "Moderado", true,
                memCompOff,
                hw.Ram.TotalGb >= 15.5,
                hw.Ram.TotalGb >= 15.5 ? "Recomendado com " + hw.Ram.TotalGb + " GB de RAM: menos trabalho de CPU em background." : "Mantenha ATIVADO (não aplique) com menos de 16 GB de RAM.",
                memCompOff ? "Desativada (Menor CPU)" : "Ativada (Padrão)"));

            bool kernelInRam = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "DisablePagingExecutive", 0) == 1;
            list.Add(BuildTweak("disable_paging_exec", "Manter Kernel e Drivers na RAM (DisablePagingExecutive)", "Disco & Memória",
                "Impede que drivers e partes do núcleo do Windows sejam movidos para o arquivo de paginação em disco, reduzindo travadinhas repentinas.",
                @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management -> DisablePagingExecutive = 1",
                "-Hitches", "Seguro", true,
                kernelInRam,
                hw.Ram.TotalGb >= 12,
                hw.Ram.TotalGb >= 12 ? "Ótimo aproveitamento dos seus " + hw.Ram.TotalGb + " GB de RAM (requer reinicialização)." : "Opcional em sistemas com pouca RAM.",
                kernelInRam ? "Kernel na RAM" : "Padrão"));

            bool vbsOff = !hw.Os.VbsEnabled;
            list.Add(BuildTweak("disable_vbs_hvci", "Desativar VBS / Integridade de Memória (HVCI — +5% a 15% FPS)", "Desempenho & CPU",
                "Desliga o isolamento de núcleo baseado em virtualização (HVCI/VBS), que impõe forte penalidade de 5% a 15% nos FPS em jogos competitivos. Reduz camada extra de segurança de kernel.",
                @"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity -> Enabled = 0",
                "+5-15% FPS", "Avançado", true,
                vbsOff,
                false,
                "Avançado/Opcional: um dos maiores ganhos reais de FPS no Windows 10/11 (requer reinicialização). Reversível a qualquer momento.",
                vbsOff ? "Desativado (Máx FPS)" : "Ativo (Segurança Extra)"));

            // === GPU & JOGOS ===
            list.Add(BuildTweak("enable_hags", "Ativar Agendamento de GPU Acelerado por Hardware (HAGS)", "GPU & Jogos",
                "Permite que a própria GPU gerencie sua fila de VRAM, reduzindo latência e liberando carga de CPU (requer reinicialização).",
                @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers -> HwSchMode = 2",
                "+FPS / DLSS3", "Seguro", true,
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1) == 2,
                hw.HasDedicatedGpu && (hw.PrimaryGpu.Vendor == "NVIDIA" || hw.PrimaryGpu.Vendor == "AMD"),
                hw.PrimaryGpu.Vendor == "NVIDIA" ? "Altamente recomendado para sua " + hw.PrimaryGpu.Name + " (melhor frame pacing e suporte a Frame Generation)." : "Recomendado para GPUs dedicadas modernas.",
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1) == 2 ? "Ativado" : "Desativado"));

            list.Add(BuildTweak("enable_game_mode", "Ativar Modo de Jogo Nativo do Windows", "GPU & Jogos",
                "Impede que o Windows Update instale drivers ou reinicie durante jogos e estabiliza a taxa de quadros.",
                @"HKCU\Software\Microsoft\GameBar -> AutoGameModeEnabled = 1",
                "+Estabilidade", "Seguro", false,
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) == 1,
                true,
                "Essencial no Windows 10/11 para evitar processos do sistema interrompendo partidas.",
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) == 1 ? "Ativado" : "Desativado"));

            list.Add(BuildTweak("disable_gamedvr", "Desativar Gravação em Segundo Plano (Xbox GameDVR)", "GPU & Jogos",
                "Desliga o gravador constante em background do Xbox DVR que consome ciclos de GPU/encoder e causa queda de FPS.",
                @"HKCU\System\GameConfigStore -> GameDVR_Enabled = 0 & HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR -> AllowGameDVR = 0",
                "+FPS / -Lag", "Seguro", false,
                HardwareScanner.ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 1) == 0,
                true,
                "Um dos tweaks mais efetivos para eliminar stutters e sobrecarga invisível na GPU.",
                HardwareScanner.ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 1) == 0 ? "Desativado (Otimizado)" : "Ativo"));

            list.Add(BuildTweak("disable_mouse_accel", "Desativar Aceleração de Mouse (Mira Raw 1:1)", "GPU & Jogos",
                "Desliga 'Aprimorar precisão do ponteiro' garantindo resposta linear 1:1 do mouse para jogos FPS e precisão.",
                @"HKCU\Control Panel\Mouse -> MouseSpeed=0, MouseThreshold1=0, MouseThreshold2=0",
                "Precisão 1:1", "Seguro", false,
                HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "1") == "0",
                true,
                "Indispensável para memória muscular consistente em jogos competitivos.",
                HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "1") == "0" ? "Desativada (Raw)" : "Ativada"));

            // === DISCO & MEMÓRIA ===
            list.Add(BuildTweak("ntfs_lastaccess", "Desativar Registro de Último Acesso NTFS", "Disco & Memória",
                "Evita gravações extras no SSD toda vez que um arquivo ou pasta é lido, reduzindo I/O em segundo plano e prolongando a vida do SSD.",
                "fsutil behavior set disablelastaccess 1",
                "-I/O / +Vida SSD", "Seguro", true,
                IsNtfsLastAccessDisabled(),
                hw.HasSsd,
                hw.HasNvme ? "Ideal para preservar e acelerar seu SSD NVMe." : "Reduz escritas desnecessárias no disco do sistema.",
                IsNtfsLastAccessDisabled() ? "Otimizado" : "Padrão"));

            list.Add(BuildTweak("ntfs_8dot3", "Desativar Nomes Curtos Legados 8.3 (NTFS)", "Disco & Memória",
                "Desativa a geração de nomes legados MS-DOS em pastas com milhares de arquivos (como bibliotecas de jogos), acelerando buscas.",
                "fsutil behavior set disable8dot3 1",
                "+Velocidade Disco", "Seguro", true,
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation", 2) == 1,
                hw.HasSsd,
                "Acelera leitura de diretórios grandes de jogos e apps modernos.",
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation", 2) == 1 ? "Desativado (Otimizado)" : "Padrão"));

            list.Add(BuildTweak("disable_sysmain", "Desativar SysMain (SuperFetch) para SSD", "Disco & Memória",
                "Desliga o pré-carregamento agressivo de disco em segundo plano (útil em HDDs antigos, mas desnecessário em SSDs NVMe rápidos).",
                "Service: SysMain -> Disabled",
                "-Uso Disco/CPU", "Moderado", true,
                IsServiceDisabled("SysMain"),
                hw.HasSsd && !hw.HasHdd,
                hw.HasHdd ? "Você possui HDD mecânico no setup — manter SysMain ATIVADO pode ajudar na velocidade do HDD." : "Setup 100% SSD: desativar reduz leituras aleatórias em background.",
                GetServiceStatusText("SysMain")));

            // === REDE & LATÊNCIA ===
            list.Add(BuildTweak("network_throttling", "Remover Limitação de Rede Multimídia (NetworkThrottlingIndex)", "Rede & Latência",
                "Remove o limite de pacotes de rede imposto pelo Windows durante reprodução de áudio/vídeo, melhorando estabilidade de ping.",
                @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile -> NetworkThrottlingIndex = 0xFFFFFFFF",
                "-Ping / Jitter", "Seguro", true,
                unchecked((uint)HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", 10)) == 0xFFFFFFFF,
                true,
                "Evita picos de latência em jogos online enquanto usa Discord ou navegador.",
                unchecked((uint)HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", 10)) == 0xFFFFFFFF ? "Sem Limite (Otimizado)" : "Limitado (Padrão)"));

            list.Add(BuildTweak("tcp_nodelay", "Desativar Algoritmo de Nagle (TcpNoDelay + TcpAckFrequency)", "Rede & Latência",
                "Envia pacotes TCP imediatamente sem aguardar agrupamento, reduzindo latência em jogos online na sua placa de rede ativa.",
                @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\<NIC> -> TcpNoDelay=1, TcpAckFrequency=1",
                "-Ping Online", "Moderado", true,
                IsTcpNoDelayEnabled(hw.Network != null ? hw.Network.InterfaceGuid : ""),
                hw.Network != null && !string.IsNullOrEmpty(hw.Network.InterfaceGuid),
                "Aplica otimização de pacotes diretamente na interface ativa (" + (hw.Network != null ? hw.Network.Name : "Rede") + ").",
                IsTcpNoDelayEnabled(hw.Network != null ? hw.Network.InterfaceGuid : "") ? "Ativado (Baixa Latência)" : "Padrão Windows"));

            bool tcpPro = IsTcpProStackApplied();
            list.Add(BuildTweak("tcp_pro_stack", "Pilha TCP/IP Pro para Jogos (RSS ON, ECN OFF, Timestamps OFF)", "Rede & Latência",
                "Ativa Receive-Side Scaling (distribui pacotes de rede entre todos os núcleos da CPU) e desativa ECN/Timestamps para menor jitter em jogos online.",
                "netsh int tcp set global rss=enabled ecncapability=disabled timestamps=disabled",
                "-Jitter / Pacotes", "Seguro", true,
                tcpPro,
                true,
                "Recomendado para conexões de fibra e jogos competitivos (melhora consistência de ping).",
                tcpPro ? "Otimizado (RSS ON)" : "Padrão Windows"));

            // === PRIVACIDADE & TELEMETRIA ===
            list.Add(BuildTweak("disable_telemetry", "Desativar Telemetria e Coleta de Diagnóstico", "Privacidade & Telemetria",
                "Desliga os serviços DiagTrack e dmwappushservice e define AllowTelemetry=0, reduzindo processos ocultos e envio de dados.",
                @"Services: DiagTrack, dmwappushservice + HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection -> AllowTelemetry = 0",
                "Privacidade / -CPU", "Seguro", true,
                IsServiceDisabled("DiagTrack") && HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1) == 0,
                true,
                "Libera ciclos de CPU/rede e aumenta a privacidade sem afetar Windows Update ou jogos.",
                "DiagTrack: " + GetServiceStatusText("DiagTrack")));

            list.Add(BuildTweak("disable_ads_tips", "Desativar Anúncios, Sugestões e ID de Publicidade", "Privacidade & Telemetria",
                "Remove anúncios no Menu Iniciar, dicas intrusivas, experiências personalizadas e rastreamento de ID de publicidade.",
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo & ContentDeliveryManager",
                "Privacidade", "Seguro", false,
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1) == 0,
                true,
                "Deixa o Windows mais limpo e sem sugestões promocionais em segundo plano.",
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1) == 0 ? "Limpo (Otimizado)" : "Ativo"));

            list.Add(BuildTweak("disable_bing_search", "Desativar Busca Web (Bing) no Menu Iniciar", "Privacidade & Telemetria",
                "Torna a pesquisa do Menu Iniciar instantânea, buscando apenas nos seus arquivos e aplicativos locais sem atraso de internet.",
                @"HKCU\Software\Policies\Microsoft\Windows\Explorer -> DisableSearchBoxSuggestions = 1",
                "+Agilidade UI", "Seguro", false,
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 0) == 1,
                true,
                "Deixa a busca do Windows muito mais rápida e sem resultados web indesejados.",
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 0) == 1 ? "Apenas Local" : "Web + Local"));

            // === VISUAL & INTERFACE ===
            list.Add(BuildTweak("snappy_ui", "Acelerar Menus e Remover Atraso de Inicialização", "Visual & Interface",
                "Define MenuShowDelay=0 e remove o atraso artificial (StartupDelayInMSec) na abertura de apps ao ligar o PC.",
                @"HKCU\Control Panel\Desktop -> MenuShowDelay=0 & Explorer\Serialize -> StartupDelayInMSec=0",
                "+Resposta UI", "Seguro", false,
                HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "400") == "0",
                true,
                "Sensação imediata de sistema mais ágil ao navegar no Windows.",
                "MenuShowDelay: " + HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "400") + "ms"));

            list.Add(BuildTweak("disable_transparency", "Desativar Efeitos de Transparência do Windows", "Visual & Interface",
                "Reduz o custo de composição da GPU (DWM) em barras e janelas — especialmente útil em GPUs integradas ou setups focados em desempenho.",
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize -> EnableTransparency = 0",
                "-Uso GPU/DWM", "Seguro", false,
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) == 0,
                !hw.HasDedicatedGpu || hw.Ram.TotalGb <= 12,
                hw.HasDedicatedGpu ? "Opcional na sua " + hw.PrimaryGpu.Name + " (ganho pequeno, questão de preferência visual)." : "Recomendado para aliviar a GPU integrada.",
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) == 0 ? "Desativada" : "Ativada"));

            list.Add(BuildTweak("show_extensions", "Mostrar Extensões de Arquivos no Explorer", "Visual & Interface",
                "Exibe sempre a extensão real dos arquivos (.exe, .zip, .bat), melhorando produtividade e segurança contra arquivos maliciosos.",
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced -> HideFileExt = 0",
                "Produtividade", "Seguro", false,
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1) == 0,
                true,
                "Recomendado para qualquer usuário avançado ou gamer.",
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1) == 0 ? "Visíveis" : "Ocultas"));

            // === NOVOS AJUSTES DE ALTA PERFORMANCE (v3.6) ===
            bool mpoOff = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 0) == 5;
            list.Add(BuildTweak("disable_mpo", "Desativar MPO (Multi-Plane Overlay / DWM)", "Jogos & GPU",
                "Elimina micro-stuttering, telas piscando em Alt+Tab e travamentos em GPUs NVIDIA/AMD (especialmente DX12, Vulkan e navegadores com aceleração de hardware).",
                @"HKLM\SOFTWARE\Microsoft\Windows\Dwm -> OverlayTestMode = 5",
                "-Stutter / Alt+Tab", "Seguro", true,
                mpoOff,
                hw.HasDedicatedGpu,
                "Altamente recomendado para GPUs dedicadas NVIDIA/AMD (correção oficial documentada para stutter DWM).",
                mpoOff ? "MPO Desativado (Otimizado)" : "Ativo (Padrão)"));

            int aspmVal = HardwareScanner.ReadPowerSettingAcValue("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5");
            bool aspmOff = aspmVal == 0;
            list.Add(BuildTweak("disable_pcie_aspm", "Desativar Economia de Energia PCIe (Link State ASPM OFF)", "Energia & CPU",
                "Mantém a placa de vídeo (GPU) e SSDs NVMe sempre em velocidade PCIe máxima, eliminando latência de wake-up entre quadros.",
                "powercfg /setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ASPM 0",
                "-Latência GPU/NVMe", "Seguro", true,
                aspmOff,
                !hw.IsLaptop && (hw.HasDedicatedGpu || hw.HasNvme),
                hw.IsLaptop ? "Em notebooks pode aumentar levemente o consumo na bateria." : "Recomendado para Desktops com GPU dedicada ou SSD NVMe.",
                aspmOff ? "Desligado (Máx PCIe)" : (aspmVal >= 0 ? "Economia Ativa (" + aspmVal + ")" : "Padrão")));

            int boostMode = HardwareScanner.ReadPowerSettingAcValue("54533251-82be-4824-96c1-47b60b740d00", "be337238-0d82-4146-a960-4f3749d470c7");
            int minProc = HardwareScanner.ReadPowerSettingAcValue("54533251-82be-4824-96c1-47b60b740d00", "893dee8e-2bef-41e0-89c6-b55d0929964c");
            bool boostMax = (boostMode == 2 && minProc >= 99);
            list.Add(BuildTweak("cpu_boost_aggressive", "CPU Turbo Boost Agressivo + Clock Mínimo 100% (AC)", "Energia & CPU",
                "Força o processador a responder instantaneamente em modo Turbo Boost sem quedas de frequência entre frames (estabiliza 1% Lows).",
                "powercfg SUB_PROCESSOR PERFBOOSTMODE=2 & PROCTHROTTLEMIN=100",
                "+1% Lows / Clock", "Moderado", true,
                boostMax,
                !hw.IsLaptop,
                hw.IsLaptop ? "Em notebooks pode elevar temperaturas — use com base refrigerada." : "Ótimo para Desktops competitivos com boa refrigeração.",
                boostMax ? "Turbo Máximo (100%)" : string.Format("Min={0}% / Boost={1}", minProc >= 0 ? minProc : 5, boostMode >= 0 ? boostMode : 2)));

            bool fastStartOff = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 1) == 0;
            list.Add(BuildTweak("disable_fast_startup", "Desativar Inicialização Rápida (Hiberboot OFF)", "Disco & Memória",
                "Garante boot limpo do kernel e drivers toda vez que você desliga o PC, evitando acúmulo de erros de RAM/drivers e quedas de FPS.",
                @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power -> HiberbootEnabled = 0",
                "+Estabilidade / SSD", "Seguro", true,
                fastStartOff,
                hw.HasSsd,
                "Em SSD/NVMe o boot continua em poucos segundos e o Windows inicia 100% limpo.",
                fastStartOff ? "Boot Limpo (Otimizado)" : "Hiberboot Ativo"));

            bool doOff = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 1) == 0;
            list.Add(BuildTweak("disable_delivery_opt", "Desativar Delivery Optimization P2P (Windows Update)", "Rede & Latência",
                "Impede o Windows de usar seu upload, banda e SSD em segundo plano para distribuir atualizações para outros PCs enquanto você joga.",
                @"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization -> DODownloadMode = 0",
                "-Spikes de Ping", "Seguro", true,
                doOff,
                true,
                "Elimina picos inesperados de ping e uso de disco durante partidas online.",
                doOff ? "P2P Desativado" : "P2P Ativo (Padrão)"));

            bool widgetsOff = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 1) == 0 ||
                              HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 1) == 0;
            list.Add(BuildTweak("disable_widgets_news", "Desativar Widgets, Notícias e Interesses da Barra", "Privacidade & Telemetria",
                "Remove o feed de notícias e Widgets da barra de tarefas, impedindo processos WebView2/Widgets ocultos consumindo RAM em segundo plano.",
                @"HKLM\SOFTWARE\Policies\Microsoft\Dsh -> AllowNewsAndInterests = 0 & TaskbarDa = 0",
                "-RAM / -Processos", "Seguro", true,
                widgetsOff,
                true,
                "Economiza 150–350 MB de RAM e remove processos WebView2 ocultos.",
                widgetsOff ? "Desativado (Limpo)" : "Ativo"));

            return list;
        }

        public static ActionResult ApplyTweak(string id, bool enable, HardwareProfile hw)
        {
            try
            {
                switch (id)
                {
                    case "power_ultimate":
                        RequireAdminCheck();
                        if (enable)
                        {
                            string curGuid, curName;
                            HardwareScanner.GetActivePowerPlan(out curGuid, out curName);
                            BackupStore.SaveOriginalIfAbsent("power_plan_guid", string.IsNullOrEmpty(curGuid) ? BalancedGuid : curGuid);
                            string outStr;
                            CommandRunner.RunWithExitCode("powercfg", "/duplicatescheme " + UltimateGuid, 5000, out outStr);
                            string listOut = CommandRunner.Run("powercfg", "/list", 5000);
                            string targetGuid = HighPerfGuid;
                            foreach (string line in listOut.Split('\n'))
                            {
                                string lower = line.ToLowerInvariant();
                                if (lower.Contains("ultimate") || lower.Contains("desempenho máximo") || lower.Contains("desempenho maximo"))
                                {
                                    string extracted = ExtractGuidFromLine(line);
                                    if (!string.IsNullOrEmpty(extracted)) { targetGuid = extracted; break; }
                                }
                            }
                            int code = CommandRunner.RunWithExitCode("powercfg", "/setactive " + targetGuid, 5000, out outStr);
                            if (code != 0) CommandRunner.RunWithExitCode("powercfg", "/setactive " + HighPerfGuid, 5000, out outStr);
                            AuditLogger.Log("APLICAR", id, "Plano de energia alterado para Desempenho Máximo/Alto", true);
                            return ActionResult.Ok("Plano de energia otimizado com sucesso!");
                        }
                        else
                        {
                            string orig = BackupStore.GetOriginal("power_plan_guid", BalancedGuid);
                            string outStr;
                            CommandRunner.RunWithExitCode("powercfg", "/setactive " + orig, 5000, out outStr);
                            AuditLogger.Log("REVERTER", id, "Plano de energia restaurado para " + orig, true);
                            return ActionResult.Ok("Plano de energia restaurado ao padrão original.");
                        }

                    case "disable_power_throttling":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", enable, 1, 0);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "PowerThrottlingOff=" + (enable ? "1" : "0"), true);
                        return ActionResult.Ok(enable ? "Power Throttling desativado!" : "Power Throttling restaurado ao valor original.");

                    case "mmcss_gaming":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", enable, 0, 20);
                        ApplyDwordTweak(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority", enable, 8, 2);
                        ApplyDwordTweak(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", enable, 6, 2);
                        ApplyStringTweak(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Scheduling Category", enable, "High", "Medium");
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "MMCSS Games priority atualizado", true);
                        return ActionResult.Ok(enable ? "Prioridade MMCSS para jogos aplicada!" : "Prioridade MMCSS restaurada ao valor original.");

                    case "win32_priority":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", enable, 38, 2);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "Win32PrioritySeparation=" + (enable ? "0x26" : "restaurado"), true);
                        return ActionResult.Ok(enable ? "Prioridade de primeiro plano (0x26) aplicada!" : "Win32PrioritySeparation restaurado ao valor original.");

                    case "disable_hibernation":
                        RequireAdminCheck();
                        string hibOut;
                        CommandRunner.RunWithExitCode("powercfg", enable ? "/hibernate off" : "/hibernate on", 6000, out hibOut);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "powercfg /hibernate " + (enable ? "off" : "on"), true);
                        return ActionResult.Ok(enable ? "Hibernação desativada e espaço liberado!" : "Hibernação reativada.");

                    case "disable_core_parking":
                        RequireAdminCheck();
                        string cpOut1, cpOut2, cpOut3;
                        int curCp = HardwareScanner.ReadPowerSettingAcValue("54533251-82be-4824-96c1-47b60b740d00", "0cc5b647-c1df-4637-891a-dec35c318583");
                        if (enable && curCp >= 0)
                        {
                            BackupStore.SaveOriginalIfAbsent("core_parking_ac_orig", curCp.ToString());
                        }
                        int cpVal = 100;
                        if (!enable)
                        {
                            string origCp = BackupStore.GetOriginal("core_parking_ac_orig", "5");
                            if (!int.TryParse(origCp, out cpVal) || cpVal < 0 || cpVal > 100) cpVal = 5;
                            if (cpVal >= 100) cpVal = 5;
                        }
                        CommandRunner.RunWithExitCode("powercfg", "/setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 0cc5b647-c1df-4637-891a-dec35c318583 " + cpVal, 5000, out cpOut1);
                        CommandRunner.RunWithExitCode("powercfg", "/setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 0cc5b647-c1df-4637-891a-dec35c318584 " + cpVal, 4000, out cpOut3);
                        CommandRunner.RunWithExitCode("powercfg", "/setactive SCHEME_CURRENT", 5000, out cpOut2);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "Core Parking CPMINCORES=" + cpVal + "%", true);
                        return ActionResult.Ok(enable ? "Core Parking desativado (100% dos núcleos ativos sem atraso)!" : "Core Parking restaurado (" + cpVal + "%).");

                    case "disable_mem_compression":
                        RequireAdminCheck();
                        string mcOut;
                        CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -Command \"" + (enable ? "Disable-MMAgent -MemoryCompression" : "Enable-MMAgent -MemoryCompression") + "\"", 12000, out mcOut);
                        SetDwordWithBackup(Registry.LocalMachine, @"SOFTWARE\VELOX", "MemCompressionOff", enable ? 1 : 0, 0);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "MemoryCompression=" + (enable ? "OFF" : "ON"), true);
                        return ActionResult.Ok(enable ? "Compressão de Memória desativada (menor uso de CPU em segundo plano)!" : "Compressão de Memória reativada.");

                    case "disable_paging_exec":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "DisablePagingExecutive", enable, 1, 0);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "DisablePagingExecutive=" + (enable ? "1" : "restaurado"), true);
                        Program.MarkRebootPending("DisablePagingExecutive");
                        return ActionResult.Ok(enable ? "Kernel e drivers mantidos na RAM (reinicie o PC para aplicar)!" : "DisablePagingExecutive restaurado ao valor original.");

                    case "disable_vbs_hvci":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", enable, 0, 1);
                        ApplyDwordTweak(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", enable, 0, 1);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "VBS/HVCI=" + (enable ? "OFF" : "ON"), true);
                        Program.MarkRebootPending("VBS / HVCI");
                        return ActionResult.Ok(enable ? "VBS / Integridade de Memória desativado (+5% a 15% FPS após reiniciar o PC)!" : "VBS / Integridade de Memória restaurado (reinicie o PC).");

                    case "tcp_pro_stack":
                        RequireAdminCheck();
                        string tOut;
                        string args = enable
                            ? "int tcp set global rss=enabled ecncapability=disabled timestamps=disabled"
                            : "int tcp set global rss=default ecncapability=default timestamps=default";
                        CommandRunner.RunWithExitCode("netsh", args, 6000, out tOut);
                        SetDwordWithBackup(Registry.LocalMachine, @"SOFTWARE\VELOX", "TcpProStack", enable ? 1 : 0, 0);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "netsh " + args, true);
                        return ActionResult.Ok(enable ? "Pilha TCP/IP Pro aplicada (RSS ON, ECN OFF, Timestamps OFF)!" : "Pilha TCP/IP restaurada ao padrão Windows.");

                    case "enable_hags":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", enable, 2, 1);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "HwSchMode=" + (enable ? "2" : "restaurado"), true);
                        Program.MarkRebootPending("HAGS (GPU Scheduling)");
                        return ActionResult.Ok(enable ? "HAGS ativado! Reinicie o PC para surtir efeito completo." : "HAGS restaurado ao valor original (reinicie o PC).");

                    case "enable_game_mode":
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", enable, 1, 0);
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", enable, 1, 0);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "AutoGameModeEnabled=" + (enable ? "1" : "restaurado"), true);
                        return ActionResult.Ok(enable ? "Modo de Jogo do Windows ativado!" : "Modo de Jogo restaurado.");

                    case "disable_gamedvr":
                        ApplyDwordTweak(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", enable, 0, 1);
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", enable, 0, 1);
                        if (HardwareScanner.IsRunningAsAdmin())
                        {
                            ApplyDwordTweak(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", enable, 0, 1);
                        }
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "GameDVR=" + (enable ? "OFF" : "ON"), true);
                        return ActionResult.Ok(enable ? "Gravação em segundo plano (GameDVR) desativada!" : "GameDVR restaurado ao valor original.");

                    case "disable_mouse_accel":
                        ApplyStringTweak(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", enable, "0", "1");
                        ApplyStringTweak(Registry.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", enable, "0", "6");
                        ApplyStringTweak(Registry.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", enable, "0", "10");
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "MouseAcceleration=" + (enable ? "OFF" : "ON"), true);
                        return ActionResult.Ok(enable ? "Aceleração de mouse desativada (Mira Raw 1:1)!" : "Aceleração de mouse restaurada.");

                    case "ntfs_lastaccess":
                        RequireAdminCheck();
                        string laOut;
                        CommandRunner.RunWithExitCode("fsutil", "behavior set disablelastaccess " + (enable ? "1" : "2"), 5000, out laOut);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "disablelastaccess=" + (enable ? "1" : "2"), true);
                        return ActionResult.Ok(enable ? "NTFS LastAccess desativado!" : "NTFS LastAccess restaurado.");

                    case "ntfs_8dot3":
                        RequireAdminCheck();
                        string d8Out;
                        CommandRunner.RunWithExitCode("fsutil", "behavior set disable8dot3 " + (enable ? "1" : "2"), 5000, out d8Out);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "disable8dot3=" + (enable ? "1" : "2"), true);
                        return ActionResult.Ok(enable ? "Nomes curtos 8.3 desativados!" : "Nomes curtos 8.3 restaurados.");

                    case "disable_sysmain":
                        RequireAdminCheck();
                        SetServiceState("SysMain", !enable);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "Service SysMain=" + (enable ? "Disabled" : "Auto"), true);
                        return ActionResult.Ok(enable ? "Serviço SysMain desativado!" : "Serviço SysMain reativado.");

                    case "network_throttling":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", enable, unchecked((int)0xFFFFFFFF), 10);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "NetworkThrottlingIndex=" + (enable ? "0xFFFFFFFF" : "restaurado"), true);
                        return ActionResult.Ok(enable ? "Limitação de rede multimídia removida!" : "NetworkThrottlingIndex restaurado ao valor original.");

                    case "tcp_nodelay":
                        RequireAdminCheck();
                        string guid = hw != null && hw.Network != null ? hw.Network.InterfaceGuid : "";
                        if (string.IsNullOrEmpty(guid)) return ActionResult.Fail("Nenhuma placa de rede ativa detectada.");
                        string nicPath = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + guid;
                        if (enable)
                        {
                            SetDwordWithBackup(Registry.LocalMachine, nicPath, "TcpNoDelay", 1, 0);
                            SetDwordWithBackup(Registry.LocalMachine, nicPath, "TcpAckFrequency", 1, 0);
                        }
                        else
                        {
                            DeleteRegistryValue(Registry.LocalMachine, nicPath, "TcpNoDelay");
                            DeleteRegistryValue(Registry.LocalMachine, nicPath, "TcpAckFrequency");
                        }
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "TcpNoDelay na interface " + guid, true);
                        return ActionResult.Ok(enable ? "Algoritmo de Nagle desativado na placa de rede ativa!" : "Configuração TCP restaurada ao padrão.");

                    case "disable_telemetry":
                        RequireAdminCheck();
                        SetServiceState("DiagTrack", !enable);
                        SetServiceState("dmwappushservice", !enable);
                        ApplyDwordTweak(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", enable, 0, 1);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "Telemetria=" + (enable ? "OFF" : "ON"), true);
                        return ActionResult.Ok(enable ? "Telemetria e diagnóstico em segundo plano desativados!" : "Telemetria restaurada.");

                    case "disable_ads_tips":
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", enable, 0, 1);
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", enable, 0, 1);
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", enable, 0, 1);
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", enable, 0, 1);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "Anúncios e dicas=" + (enable ? "OFF" : "ON"), true);
                        return ActionResult.Ok(enable ? "Anúncios, sugestões e ID de publicidade desativados!" : "Sugestões do Windows restauradas ao valor original.");

                    case "disable_bing_search":
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", enable, 1, 0);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "DisableSearchBoxSuggestions=" + (enable ? "1" : "restaurado"), true);
                        return ActionResult.Ok(enable ? "Busca Web no Menu Iniciar desativada!" : "Busca Web no Menu Iniciar restaurada.");

                    case "snappy_ui":
                        ApplyStringTweak(Registry.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", enable, "0", "400");
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", enable, 0, 10);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "MenuShowDelay=" + (enable ? "0" : "restaurado"), true);
                        return ActionResult.Ok(enable ? "Atraso de menus e inicialização removido!" : "Atraso restaurado ao valor original.");

                    case "disable_transparency":
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", enable, 0, 1);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "EnableTransparency=" + (enable ? "0" : "restaurado"), true);
                        return ActionResult.Ok(enable ? "Efeitos de transparência desativados!" : "Transparência restaurada ao valor original.");

                    case "show_extensions":
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", enable, 0, 1);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "HideFileExt=" + (enable ? "0" : "restaurado"), true);
                        return ActionResult.Ok(enable ? "Extensões de arquivos agora visíveis!" : "Extensões restauradas ao valor original.");

                    case "disable_mpo":
                        RequireAdminCheck();
                        if (enable)
                            SetDwordWithBackup(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5, 0);
                        else
                            DeleteRegistryValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode");
                        Program.MarkRebootPending("MPO (OverlayTestMode)");
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "OverlayTestMode=" + (enable ? "5" : "removido"), true);
                        return ActionResult.Ok(enable ? "MPO (Multi-Plane Overlay) desativado! Reinicie o PC para aplicar." : "MPO restaurado ao padrão do Windows (reinicie o PC).");

                    case "disable_pcie_aspm":
                        RequireAdminCheck();
                        string aspmOut1, aspmOut2;
                        int targetAspm = enable ? 0 : 2;
                        CommandRunner.RunWithExitCode("powercfg", "/setacvalueindex SCHEME_CURRENT 501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5 " + targetAspm, 5000, out aspmOut1);
                        CommandRunner.RunWithExitCode("powercfg", "/setactive SCHEME_CURRENT", 5000, out aspmOut2);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "PCIe ASPM=" + targetAspm, true);
                        return ActionResult.Ok(enable ? "Economia de energia PCIe (ASPM) desativada — GPU e NVMe em velocidade máxima!" : "PCIe ASPM restaurado ao padrão.");

                    case "cpu_boost_aggressive":
                        RequireAdminCheck();
                        string cb1, cb2, cb3;
                        CommandRunner.RunWithExitCode("powercfg", "/setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 be337238-0d82-4146-a960-4f3749d470c7 " + (enable ? "2" : "1"), 5000, out cb1);
                        CommandRunner.RunWithExitCode("powercfg", "/setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 893dee8e-2bef-41e0-89c6-b55d0929964c " + (enable ? "100" : "5"), 5000, out cb2);
                        CommandRunner.RunWithExitCode("powercfg", "/setactive SCHEME_CURRENT", 5000, out cb3);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "CPU Boost=" + (enable ? "Aggressive/100%" : "Padrão"), true);
                        return ActionResult.Ok(enable ? "Turbo Boost Agressivo + Clock mínimo 100% aplicados!" : "Gerenciamento de clock CPU restaurado ao padrão.");

                    case "disable_fast_startup":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", enable, 0, 1);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "HiberbootEnabled=" + (enable ? "0" : "1"), true);
                        return ActionResult.Ok(enable ? "Inicialização Rápida (Hiberboot) desativada — boot sempre 100% limpo!" : "Inicialização Rápida reativada.");

                    case "disable_delivery_opt":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", enable, 0, 1);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "DODownloadMode=" + (enable ? "0" : "1"), true);
                        return ActionResult.Ok(enable ? "Delivery Optimization P2P desativado (zero upload oculto do Windows Update)!" : "Delivery Optimization restaurado.");

                    case "disable_widgets_news":
                        RequireAdminCheck();
                        ApplyDwordTweak(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", enable, 0, 1);
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", enable, 0, 1);
                        ApplyDwordTweak(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode", enable, 2, 0);
                        AuditLogger.Log(enable ? "APLICAR" : "REVERTER", id, "Widgets/News=" + (enable ? "OFF" : "ON"), true);
                        return ActionResult.Ok(enable ? "Widgets e Notícias da barra de tarefas desativados!" : "Widgets e Notícias restaurados.");

                    default:
                        return ActionResult.Fail("Otimização não encontrada: " + id);
                }
            }
            catch (UnauthorizedAccessException)
            {
                AuditLogger.Log("ERRO_ADMIN", id, "Permissão de Administrador necessária", false);
                return ActionResult.Fail("Esta otimização exige Modo Administrador. Clique em 'Elevar para Admin' no topo do painel.");
            }
            catch (Exception ex)
            {
                AuditLogger.Log("ERRO", id, ex.Message, false);
                return ActionResult.Fail("Erro ao aplicar: " + ex.Message);
            }
        }

        public static ActionResult ApplySmartBoost(HardwareProfile hw)
        {
            List<TweakItem> tweaks = GetAllTweaks(hw);
            int applied = 0;
            int skippedAdmin = 0;
            bool isAdmin = HardwareScanner.IsRunningAsAdmin();
            List<string> appliedNames = new List<string>();

            foreach (TweakItem t in tweaks)
            {
                if (!t.RecommendedForSetup || t.IsApplied || t.Safety != "Seguro") continue;
                if (t.RequiresAdmin && !isAdmin)
                {
                    skippedAdmin++;
                    continue;
                }
                ActionResult r = ApplyTweak(t.Id, true, hw);
                if (r.Success)
                {
                    applied++;
                    appliedNames.Add(t.Name);
                }
            }

            if (applied == 0 && skippedAdmin > 0)
            {
                return ActionResult.Fail(string.Format("{0} otimizações recomendadas exigem Modo Administrador. Clique em 'Elevar para Admin' no topo!", skippedAdmin));
            }
            string msg = string.Format("Boost Inteligente concluído! {0} otimizações seguras aplicadas para o seu setup.", applied);
            if (skippedAdmin > 0) msg += string.Format(" ({0} adicionais disponíveis em Modo Admin)", skippedAdmin);
            return ActionResult.Ok(msg, appliedNames);
        }

        public static ActionResult RevertAllTweaks(HardwareProfile hw)
        {
            List<TweakItem> tweaks = GetAllTweaks(hw);
            int reverted = 0;
            bool isAdmin = HardwareScanner.IsRunningAsAdmin();
            foreach (TweakItem t in tweaks)
            {
                if (!t.IsApplied) continue;
                if (t.RequiresAdmin && !isAdmin) continue;
                ActionResult r = ApplyTweak(t.Id, false, hw);
                if (r.Success) reverted++;
            }
            AuditLogger.Log("REVERTER_TUDO", "Sistema", reverted + " ajustes revertidos ao padrão", true);
            return ActionResult.Ok(string.Format("{0} otimizações foram revertidas ao padrão do Windows.", reverted));
        }

        public static ActionResult CreateRestorePoint(string description)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Criar um Ponto de Restauração exige Modo Administrador.");
            string safeDesc = string.IsNullOrWhiteSpace(description) ? "VELOX_Backup_" + DateTime.Now.ToString("yyyyMMdd_HHmm") : description.Replace("'", "");
            string ps = string.Format("Enable-ComputerRestore -Drive 'C:\\' -ErrorAction SilentlyContinue; Checkpoint-Computer -Description '{0}' -RestorePointType 'MODIFY_SETTINGS'", safeDesc);
            string output;
            int code = CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\"", 45000, out output);
            if (code == 0)
            {
                AuditLogger.Log("RESTORE_POINT", safeDesc, "Ponto de restauração criado", true);
                return ActionResult.Ok("Ponto de Restauração '" + safeDesc + "' criado com sucesso!");
            }
            AuditLogger.Log("RESTORE_POINT", safeDesc, output, false);
            return ActionResult.Fail("Não foi possível criar ponto de restauração (o Windows limita 1 ponto a cada 24h ou a Proteção do Sistema pode estar desativada). Detalhe: " + output);
        }

        public static List<RestorePointItem> ListRestorePoints()
        {
            List<RestorePointItem> list = new List<RestorePointItem>();
            if (!HardwareScanner.IsRunningAsAdmin()) return list;
            try
            {
                System.Management.ManagementScope scope = new System.Management.ManagementScope(@"\\.\root\default");
                scope.Connect();
                using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher(scope, new System.Management.ObjectQuery("SELECT SequenceNumber, Description, CreationTime FROM SystemRestore")))
                {
                    foreach (System.Management.ManagementObject obj in s.Get())
                    {
                        RestorePointItem item = new RestorePointItem();
                        item.SequenceNumber = Convert.ToInt32(obj["SequenceNumber"]);
                        item.Description = obj["Description"] != null ? obj["Description"].ToString() : "Ponto de Restauração";
                        string raw = obj["CreationTime"] != null ? obj["CreationTime"].ToString() : "";
                        try
                        {
                            DateTime dt = System.Management.ManagementDateTimeConverter.ToDateTime(raw);
                            item.CreationTime = dt.ToString("dd/MM/yyyy HH:mm");
                        }
                        catch { item.CreationTime = raw; }
                        list.Add(item);
                    }
                }
                list.Reverse();
            }
            catch { }
            return list;
        }

        private static TweakItem BuildTweak(string id, string name, string cat, string desc, string tech, string impact, string safety, bool admin, bool applied, bool rec, string note, string currentVal)
        {
            TweakItem t = new TweakItem();
            t.Id = id;
            t.Name = name;
            t.Category = cat;
            t.Description = desc;
            t.TechnicalDetails = tech;
            t.ImpactTag = impact;
            t.Safety = safety;
            t.RequiresAdmin = admin;
            t.IsApplied = applied;
            t.RecommendedForSetup = rec;
            t.SetupNote = note;
            t.CurrentValueText = currentVal;
            return t;
        }

        private static void RequireAdminCheck()
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                throw new UnauthorizedAccessException("Admin required");
        }

        private static void ApplyDwordTweak(RegistryKey root, string subKey, string name, bool enable, int enabledVal, int fallbackDefault)
        {
            string bKey = root.Name + "\\" + subKey + "\\" + name;
            if (enable)
            {
                SetDwordWithBackup(root, subKey, name, enabledVal, fallbackDefault);
            }
            else
            {
                string origStr = BackupStore.GetOriginal(bKey, fallbackDefault.ToString());
                int restoreVal = fallbackDefault;
                if (!int.TryParse(origStr, out restoreVal) || restoreVal == enabledVal)
                    restoreVal = fallbackDefault;
                using (RegistryKey k = root.CreateSubKey(subKey))
                    k.SetValue(name, restoreVal, RegistryValueKind.DWord);
            }
        }

        private static void ApplyStringTweak(RegistryKey root, string subKey, string name, bool enable, string enabledVal, string fallbackDefault)
        {
            string bKey = root.Name + "\\" + subKey + "\\" + name;
            if (enable)
            {
                SetStringWithBackup(root, subKey, name, enabledVal, fallbackDefault);
            }
            else
            {
                string restoreVal = BackupStore.GetOriginal(bKey, fallbackDefault);
                if (string.IsNullOrEmpty(restoreVal) || restoreVal == enabledVal)
                    restoreVal = fallbackDefault;
                using (RegistryKey k = root.CreateSubKey(subKey))
                    k.SetValue(name, restoreVal, RegistryValueKind.String);
            }
        }

        private static void SetDwordWithBackup(RegistryKey root, string subKey, string name, int value, int defaultVal)
        {
            int oldVal = HardwareScanner.ReadDword(root, subKey, name, defaultVal);
            BackupStore.SaveOriginalIfAbsent(root.Name + "\\" + subKey + "\\" + name, oldVal.ToString());
            using (RegistryKey k = root.CreateSubKey(subKey))
            {
                k.SetValue(name, value, RegistryValueKind.DWord);
            }
        }

        private static void SetStringWithBackup(RegistryKey root, string subKey, string name, string value, string defaultVal)
        {
            string oldVal = HardwareScanner.ReadString(root, subKey, name, defaultVal);
            BackupStore.SaveOriginalIfAbsent(root.Name + "\\" + subKey + "\\" + name, oldVal);
            using (RegistryKey k = root.CreateSubKey(subKey))
            {
                k.SetValue(name, value, RegistryValueKind.String);
            }
        }

        private static void DeleteRegistryValue(RegistryKey root, string subKey, string name)
        {
            using (RegistryKey k = root.OpenSubKey(subKey, true))
            {
                if (k != null && k.GetValue(name) != null) k.DeleteValue(name, false);
            }
        }

        private static bool IsHighPerformancePowerPlan()
        {
            string guid, name;
            HardwareScanner.GetActivePowerPlan(out guid, out name);
            string n = name.ToLowerInvariant();
            string g = guid.ToLowerInvariant();
            return g == HighPerfGuid || g == UltimateGuid ||
                n.Contains("alto desempenho") || n.Contains("high performance") ||
                n.Contains("ultimate") || n.Contains("desempenho máximo") ||
                n.Contains("desempenho maximo") || n.Contains("gaming") ||
                n.Contains("bitsum") || n.Contains("extreme") ||
                n.Contains("ggos") || n.Contains("atlas") || n.Contains("revi");
        }

        private static bool IsNtfsLastAccessDisabled()
        {
            int val = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", 0);
            return (val & 1) == 1 || val == unchecked((int)0x80000001) || val == unchecked((int)0x80000003);
        }

        private static bool IsTcpNoDelayEnabled(string nicGuid)
        {
            if (string.IsNullOrEmpty(nicGuid)) return false;
            string path = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + nicGuid;
            return HardwareScanner.ReadDword(Registry.LocalMachine, path, "TcpNoDelay", 0) == 1 &&
                   HardwareScanner.ReadDword(Registry.LocalMachine, path, "TcpAckFrequency", 0) == 1;
        }

        private static bool IsCoreParkingDisabled()
        {
            int acVal = HardwareScanner.ReadPowerSettingAcValue("54533251-82be-4824-96c1-47b60b740d00", "0cc5b647-c1df-4637-891a-dec35c318583");
            return acVal >= 100;
        }

        private static bool IsMemoryCompressionDisabled()
        {
            return !HardwareScanner.QueryMemoryCompressionEnabled();
        }

        private static bool IsTcpProStackApplied()
        {
            try
            {
                string outStr = CommandRunner.Run("netsh", "int tcp show global", 4000);
                if (!string.IsNullOrWhiteSpace(outStr))
                {
                    bool rssOn = false;
                    bool ecnOff = false;
                    bool tsOff = false;
                    foreach (string rawLine in outStr.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int colon = rawLine.IndexOf(':');
                        if (colon < 0) continue;
                        string key = rawLine.Substring(0, colon).ToLowerInvariant();
                        string val = rawLine.Substring(colon + 1).Trim().ToLowerInvariant();
                        if (key.Contains("receive-side scaling") || key.Contains("dimensionamento no lado de recep"))
                            rssOn = val.Contains("enabled") || val.Contains("habilitado");
                        else if (key.Contains("ecn"))
                            ecnOff = val.Contains("disabled") || val.Contains("desabilitado");
                        else if (key.Contains("rfc 1323") || key.Contains("timestamps"))
                            tsOff = val.Contains("disabled") || val.Contains("desabilitado");
                    }
                    if (rssOn && ecnOff && tsOff) return true;
                    return false;
                }
            }
            catch { }
            return HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\VELOX", "TcpProStack", 0) == 1;
        }

        private static bool IsServiceDisabled(string serviceName)
        {
            int start = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\" + serviceName, "Start", 2);
            return start == 4;
        }

        private static string GetServiceStatusText(string serviceName)
        {
            try
            {
                if (IsServiceDisabled(serviceName)) return "Desativado";
                using (ServiceController sc = new ServiceController(serviceName))
                {
                    return sc.Status == ServiceControllerStatus.Running ? "Em Execução" : "Parado (Manual/Auto)";
                }
            }
            catch { return "Não encontrado"; }
        }

        private static void SetServiceState(string serviceName, bool enable)
        {
            string outStr;
            CommandRunner.RunWithExitCode("sc.exe", string.Format("config {0} start= {1}", serviceName, enable ? "auto" : "disabled"), 5000, out outStr);
            try
            {
                using (ServiceController sc = new ServiceController(serviceName))
                {
                    if (enable && sc.Status != ServiceControllerStatus.Running)
                    {
                        sc.Start();
                    }
                    else if (!enable && sc.Status == ServiceControllerStatus.Running && sc.CanStop)
                    {
                        sc.Stop();
                    }
                }
            }
            catch { }
        }

        private static string ExtractGuidFromLine(string line)
        {
            int idx = line.IndexOf(':');
            if (idx < 0) return "";
            string rest = line.Substring(idx + 1).Trim();
            int sp = rest.IndexOf(' ');
            if (sp > 0) return rest.Substring(0, sp).Trim();
            return rest;
        }
    }
}

