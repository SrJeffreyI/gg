using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.ServiceProcess;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class ServicesEngine
    {
        private class ServiceDef
        {
            public string Name;
            public string DisplayName;
            public string Category;
            public string Tier; // "Basico", "Recomendado", "Competitivo"
            public string RecommendedMode; // "disabled" or "manual"
            public string Description;
            public string WarningNote;
        }

        private static List<ServiceDef> GetCatalog()
        {
            List<ServiceDef> list = new List<ServiceDef>();

            // === TIER 1: BÁSICO SEGURO (Telemetria, diagnóstico e lixo oculto que roda no Windows padrão) ===
            list.Add(Def("DiagTrack", "Experiências e Telemetria do Usuário", "Telemetria", "Basico", "disabled",
                "Coleta e envia dados de uso, diagnósticos e telemetria para a Microsoft em segundo plano.",
                "100% seguro desativar: não afeta jogos, Windows Update nem apps."));
            list.Add(Def("dmwappushservice", "Roteamento WAP Push (Telemetria)", "Telemetria", "Basico", "disabled",
                "Serviço auxiliar de envio de mensagens push e coleta de dados de telemetria.",
                "100% seguro desativar em qualquer PC."));
            list.Add(Def("DPS", "Serviço de Política de Diagnóstico", "Telemetria", "Basico", "disabled",
                "Fica rodando em segundo plano gravando eventos de solução automática de problemas.",
                "Seguro desativar — libera 1–3 processos svchost no Windows padrão."));
            list.Add(Def("WdiServiceHost", "Host de Serviço de Diagnóstico", "Telemetria", "Basico", "disabled",
                "Host auxiliar usado pelo DPS para diagnósticos automáticos em background.",
                "Seguro desativar junto com o DPS."));
            list.Add(Def("WdiSystemHost", "Host de Sistema de Diagnóstico", "Telemetria", "Basico", "disabled",
                "Executa verificações periódicas de diagnóstico do sistema em segundo plano.",
                "Seguro desativar junto com o DPS."));
            list.Add(Def("WerSvc", "Relatório de Erros do Windows (WER)", "Telemetria", "Basico", "disabled",
                "Gera e envia relatórios de travamentos de aplicativos para a Microsoft.",
                "Seguro desativar: evita gravação de dumps grandes ao fechar jogos."));
            list.Add(Def("MapsBroker", "Gerenciador de Mapas Offline", "Segundo Plano", "Basico", "disabled",
                "Verifica e baixa atualizações automáticas de mapas offline em segundo plano.",
                "Seguro desativar."));
            list.Add(Def("RetailDemo", "Serviço de Demonstração de Loja", "Segundo Plano", "Basico", "disabled",
                "Usado apenas em PCs de vitrine em lojas de varejo.",
                "100% seguro desativar."));
            list.Add(Def("Fax", "Serviço de Fax do Windows", "Hardware Opcional", "Basico", "disabled",
                "Permite enviar e receber faxes antigos via modem telefônico.",
                "100% seguro desativar."));
            list.Add(Def("NvTelemetryContainer", "NVIDIA Telemetry Container", "Telemetria", "Basico", "disabled",
                "Serviço de telemetria da placa de vídeo NVIDIA que roda em segundo plano.",
                "100% seguro desativar — não afeta drivers, DLSS nem Painel NVIDIA."));

            // === TIER 2: RECOMENDADO DESEMPENHO (Serviços reais que rodam no Windows 10/11 padrão!) ===
            list.Add(Def("SysMain", "SysMain (SuperFetch / Pré-carregamento)", "Disco & Busca", "Recomendado", "disabled",
                "Pré-carrega arquivos na RAM constantemente em segundo plano (gera I/O extra em SSDs).",
                "Recomendado desativar em setups 100% SSD/NVMe. Mantenha ativo se usar HDD mecânico."));
            list.Add(Def("PcaSvc", "Assistente de Compatibilidade de Programas", "Segundo Plano", "Recomendado", "disabled",
                "Monitora todo executável aberto para checar problemas de compatibilidade antigos.",
                "Desativar reduz overhead ao abrir jogos e elimina 1 processo ativo."));
            list.Add(Def("DusmSvc", "Uso de Dados (Data Usage)", "Rede & Remoto", "Recomendado", "disabled",
                "Contabiliza tráfego de internet por aplicativo em segundo plano constantemente.",
                "Seguro desativar em PCs sem franquia limitada de dados móveis."));
            list.Add(Def("CDPSvc", "Plataforma de Dispositivos Conectados", "Segundo Plano", "Recomendado", "disabled",
                "Sincroniza atividades entre dispositivos Microsoft/celular em segundo plano.",
                "Seguro desativar se não usa 'Continuar no PC' / Vincular ao Celular."));
            list.Add(Def("DoSvc", "Otimização de Entrega (P2P Updates)", "Rede & Remoto", "Recomendado", "disabled",
                "Usa sua banda de internet em segundo plano para enviar atualizações a outros PCs (P2P).",
                "Seguro desativar — reduz picos de ping durante jogos."));
            list.Add(Def("TrkWks", "Cliente de Rastreamento de Link Distribuído", "Disco & Busca", "Recomendado", "disabled",
                "Rastreia atalhos NTFS movidos entre PCs em redes corporativas.",
                "Seguro desativar em PCs pessoais/gamers."));
            list.Add(Def("TabletInputService", "Teclado Virtual e Painel de Manuscrito", "Hardware Opcional", "Recomendado", "disabled",
                "Serviço para telas sensíveis ao toque e canetas stylus (roda mesmo em Desktops).",
                "Seguro desativar em Desktops sem tela touch."));
            list.Add(Def("edgeupdate", "Microsoft Edge Update Service", "Segundo Plano", "Recomendado", "disabled",
                "Verifica atualizações do Microsoft Edge em segundo plano constantemente.",
                "Seguro desativar (especialmente se você usa Brave/Chrome ou atualiza manualmente)."));
            list.Add(Def("edgeupdatem", "Microsoft Edge Update Manual", "Segundo Plano", "Recomendado", "disabled",
                "Auxiliar de atualização em segundo plano do Microsoft Edge.",
                "Seguro desativar."));
            list.Add(Def("RemoteRegistry", "Registro Remoto", "Rede & Remoto", "Recomendado", "disabled",
                "Permite que usuários remotos na rede modifiquem o Registro deste PC.",
                "Seguro desativar — também aumenta a segurança."));
            list.Add(Def("WMPNetworkSvc", "Compartilhamento Windows Media Player", "Rede & Remoto", "Recomendado", "disabled",
                "Compartilha bibliotecas antigas do Windows Media Player via UPnP.",
                "Seguro desativar."));
            list.Add(Def("WalletService", "Serviço de Carteira (Wallet)", "Segundo Plano", "Recomendado", "disabled",
                "Serviço legado do antigo app Carteira da Microsoft.",
                "Seguro desativar."));
            list.Add(Def("wisvc", "Serviço Windows Insider", "Segundo Plano", "Recomendado", "disabled",
                "Verifica builds beta do programa Windows Insider.",
                "Seguro desativar."));
            list.Add(Def("lfsvc", "Serviço de Geolocalização", "Telemetria", "Recomendado", "disabled",
                "Monitora a localização geográfica do PC para apps e anúncios.",
                "Seguro desativar em Desktops."));
            list.Add(Def("WpcMonSvc", "Controle dos Pais (Proteção Infantil)", "Segundo Plano", "Recomendado", "disabled",
                "Monitora limites de tempo e restrições de contas infantis Microsoft.",
                "Seguro desativar se não usa Controle dos Pais."));
            list.Add(Def("SCardSvr", "Cartão Inteligente (Smart Card)", "Hardware Opcional", "Recomendado", "disabled",
                "Gerencia leitores físicos de cartões inteligentes/certificado A3.",
                "Desative apenas se NÃO usa leitor de cartão físico/token A3."));

            // === TIER 3: COMPETITIVO EXTREMO (Mínimo absoluto de processos — recursos opcionais) ===
            list.Add(Def("WSearch", "Windows Search (Indexação de Disco)", "Disco & Busca", "Competitivo", "disabled",
                "Indexa arquivos constantemente (gera SearchIndexer.exe + processos filhos e uso de disco).",
                "ATENÇÃO: reduz muito uso de disco/processos, mas busca de arquivos em pastas fica mais lenta."));
            list.Add(Def("Spooler", "Spooler de Impressão (Impressoras)", "Hardware Opcional", "Competitivo", "disabled",
                "Gerencia fila de documentos enviados para impressoras físicas ou PDF.",
                "ATENÇÃO: desative APENAS se NÃO usa impressora neste PC."));
            list.Add(Def("SSDPSRV", "Descoberta SSDP (Dispositivos UPnP)", "Rede & Remoto", "Competitivo", "disabled",
                "Fica escaneando a rede local atrás de TVs, roteadores e dispositivos UPnP.",
                "ATENÇÃO: desative se não transmite tela/mídia via DLNA na rede local."));
            list.Add(Def("FDResPub", "Publicação de Recursos de Descoberta", "Rede & Remoto", "Competitivo", "disabled",
                "Anuncia este PC na rede local para compartilhamento de pastas/impressoras.",
                "ATENÇÃO: desative se não compartilha pastas/impressoras em rede local."));
            list.Add(Def("TermService", "Serviços de Área de Trabalho Remota (RDP)", "Rede & Remoto", "Competitivo", "disabled",
                "Permite conexões de Área de Trabalho Remota (RDP) entrando neste PC.",
                "ATENÇÃO: desative apenas se não acessa este PC via Remote Desktop."));
            list.Add(Def("XblAuthManager", "Gerenciador de Autenticação Xbox Live", "Xbox & Jogos", "Competitivo", "disabled",
                "Autenticação em segundo plano da conta Xbox Live.",
                "ATENÇÃO: NÃO desative se joga Xbox Game Pass, Forza ou Minecraft Bedrock."));
            list.Add(Def("XblGameSave", "Jogos Salvos na Nuvem Xbox Live", "Xbox & Jogos", "Competitivo", "disabled",
                "Sincroniza saves na nuvem de jogos da Microsoft Store / Game Pass.",
                "ATENÇÃO: mantenha ativo se usa Xbox Game Pass."));
            list.Add(Def("XboxNetApiSvc", "Serviço de Rede Xbox Live", "Xbox & Jogos", "Competitivo", "disabled",
                "Rede/Teredo para multiplayer de jogos da loja Xbox.",
                "ATENÇÃO: mantenha ativo se usa chat de grupo Xbox ou jogos Game Pass."));
            list.Add(Def("XboxGipSvc", "Gerenciamento de Acessórios Xbox", "Xbox & Jogos", "Competitivo", "disabled",
                "Gerencia controles Xbox conectados via adaptador sem fio proprietário.",
                "ATENÇÃO: mantenha ativo se usa controle Xbox."));
            list.Add(Def("bthserv", "Serviço de Suporte a Bluetooth", "Hardware Opcional", "Competitivo", "manual",
                "Gerencia fones, mouses e controles conectados via Bluetooth.",
                "ATENÇÃO: NÃO desative se usa fone, mouse ou controle Bluetooth!"));
            list.Add(Def("WbioSrvc", "Serviço de Biometria do Windows", "Hardware Opcional", "Competitivo", "disabled",
                "Gerencia leitor de impressão digital e reconhecimento facial Windows Hello.",
                "ATENÇÃO: desative apenas se NÃO usa digital/reconhecimento facial."));

            return list;
        }

        private static readonly string[] SafeTrimProcessNames = new string[]
        {
            "CompatTelRunner", "GameBarPresenceWriter", "YourPhone", "PhoneExperienceHost",
            "Widgets", "WidgetService", "Cortana", "SearchIndexer", "SearchProtocolHost",
            "SearchFilterHost", "MicrosoftEdgeUpdate", "GoogleUpdate", "GoogleCrashHandler",
            "GoogleCrashHandler64", "DeviceCensus", "DiagTrack", "wermgr", "WerFault"
        };

        public static ServicesStatusResponse GetStatus(HardwareProfile hw)
        {
            ServicesStatusResponse resp = new ServicesStatusResponse();

            int totalProcs = 0;
            int svchosts = 0;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    totalProcs++;
                    if (p.ProcessName.Equals("svchost", StringComparison.OrdinalIgnoreCase)) svchosts++;
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            resp.TotalProcesses = totalProcs;
            resp.SvchostProcesses = svchosts;

            // Svchost grouping state
            int splitKb = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", 3670016);
            resp.SvchostThresholdKb = splitKb;
            long ramKb = hw != null && hw.Ram != null && hw.Ram.TotalGb > 0 ? (long)(hw.Ram.TotalGb * 1024 * 1024) : 16777216;
            resp.SvchostGrouped = splitKb >= ramKb || splitKb >= 33554432;
            resp.SvchostNeedsReboot = resp.SvchostGrouped && svchosts >= 35;

            // Extra process-reduction tweaks
            resp.BackgroundAppsDisabled =
                HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 0) == 1 ||
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 0) == 2;

            resp.EdgeBackgroundDisabled =
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 1) == 0 &&
                HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 1) == 0;

            resp.TelemetryTasksDisabled = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\VELOX", "TelemetryTasksDisabled", 0) == 1;

            if (resp.SvchostNeedsReboot)
            {
                resp.ProcessHealthLabel = "REINÍCIO PENDENTE";
                resp.ProcessHealthAdvice = string.Format("O agrupamento de svchost.exe já está gravado, mas você ainda tem {0} svchost ativos ({1} processos). Reinicie o PC para ver os processos caírem drasticamente!", svchosts, totalProcs);
            }
            else if (totalProcs <= 95)
            {
                resp.ProcessHealthLabel = "ULTRA ENXUTO";
                resp.ProcessHealthAdvice = string.Format("Excelente! Seu Windows está com apenas {0} processos ativos ({1} svchost) — nível de sistema já altamente otimizado.", totalProcs, svchosts);
            }
            else if (totalProcs <= 140)
            {
                resp.ProcessHealthLabel = "SAUDÁVEL";
                resp.ProcessHealthAdvice = string.Format("Você tem {0} processos ativos ({1} svchost). Desativar Apps em Segundo Plano, Edge Background e aplicar o perfil Recomendado reduz ainda mais.", totalProcs, svchosts);
            }
            else if (totalProcs <= 185)
            {
                resp.ProcessHealthLabel = "CARREGADO";
                resp.ProcessHealthAdvice = string.Format("Seu Windows está com {0} processos ativos ({1} svchost). Aplique o perfil Recomendado + Agrupar svchost + Apps em Segundo Plano OFF e reinicie para cair abaixo de ~100!", totalProcs, svchosts);
            }
            else
            {
                resp.ProcessHealthLabel = "ALTO BLOAT (200+ PADRÃO)";
                resp.ProcessHealthAdvice = string.Format("Detectamos {0} processos ativos ({1} svchost) — típico do Windows padrão! Use Recomendado ou Competitivo + Agrupar svchost + Enxugar Processos Agora.", totalProcs, svchosts);
            }

            Dictionary<string, ServiceController> scMap = new Dictionary<string, ServiceController>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (ServiceController sc in ServiceController.GetServices())
                {
                    if (!scMap.ContainsKey(sc.ServiceName)) scMap[sc.ServiceName] = sc;
                }
            }
            catch { }

            int optCount = 0;
            int runCount = 0;

            foreach (ServiceDef def in GetCatalog())
            {
                if (!scMap.ContainsKey(def.Name)) continue;
                ServiceController sc = scMap[def.Name];

                int startVal = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\" + def.Name, "Start", 3);
                string startMode = startVal == 4 ? "Desativado" : (startVal == 3 ? "Manual" : "Automático");
                string curStatus = "Parado";
                bool running = false;
                try
                {
                    if (sc.Status == ServiceControllerStatus.Running) { curStatus = "Em Execução"; running = true; runCount++; }
                    else if (sc.Status == ServiceControllerStatus.Paused) curStatus = "Pausado";
                }
                catch { }

                // Strict optimization check: must NOT be running AND must match target start mode
                bool isOpt = !running && (
                    (def.RecommendedMode == "disabled" && startVal == 4) ||
                    (def.RecommendedMode == "manual" && (startVal == 3 || startVal == 4))
                );
                if (isOpt) optCount++;

                bool safeForSetup = true;
                if (def.Name == "SysMain" && hw != null && hw.HasHdd) safeForSetup = false;
                if (def.Name == "bthserv" && hw != null && hw.IsLaptop) safeForSetup = false;
                if (def.Name == "WbioSrvc" && hw != null && hw.IsLaptop) safeForSetup = false;
                if (def.Name == "TabletInputService" && hw != null && hw.IsLaptop) safeForSetup = false;

                ManagedServiceItem item = new ManagedServiceItem();
                item.Name = def.Name;
                item.DisplayName = def.DisplayName;
                item.Category = def.Category;
                item.Tier = def.Tier;
                item.Description = def.Description;
                item.WarningNote = def.WarningNote;
                item.CurrentStatus = curStatus;
                item.StartMode = startMode;
                item.RecommendedMode = def.RecommendedMode;
                item.IsOptimized = isOpt;
                item.SafeForThisSetup = safeForSetup;
                resp.Services.Add(item);
            }

            foreach (ServiceController sc in scMap.Values) { try { sc.Dispose(); } catch { } }

            resp.TotalManagedServices = resp.Services.Count;
            resp.OptimizedServicesCount = optCount;
            resp.RunningManagedServices = runCount;
            return resp;
        }

        public static ActionResult SetServiceMode(string serviceName, string mode)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar serviços do Windows exige Modo Administrador. Clique em 'Elevar para Admin' no topo.");

            ServiceDef def = GetCatalog().FirstOrDefault(s => s.Name.Equals(serviceName, StringComparison.OrdinalIgnoreCase));
            if (def == null)
                return ActionResult.Fail("Serviço não gerenciado ou protegido pelo gg: " + serviceName);

            try
            {
                string regPath = @"SYSTEM\CurrentControlSet\Services\" + def.Name;
                int curStart = HardwareScanner.ReadDword(Registry.LocalMachine, regPath, "Start", 3);
                BackupStore.SaveOriginalIfAbsent("svc_orig_" + def.Name, curStart.ToString());

                int targetStartVal = 3;
                string targetScMode = "demand";
                bool shouldStop = false;
                bool shouldStart = false;

                if (mode == "disabled")
                {
                    targetStartVal = 4;
                    targetScMode = "disabled";
                    shouldStop = true;
                }
                else if (mode == "manual")
                {
                    targetStartVal = 3;
                    targetScMode = "demand";
                    shouldStop = true;
                }
                else if (mode == "auto")
                {
                    targetStartVal = 2;
                    targetScMode = "auto";
                    shouldStart = true;
                }
                else if (mode == "restore")
                {
                    string origStr = BackupStore.GetOriginal("svc_orig_" + def.Name, "3");
                    int orig = 3;
                    int.TryParse(origStr, out orig);
                    targetStartVal = orig;
                    targetScMode = orig == 4 ? "disabled" : (orig == 2 ? "auto" : "demand");
                    shouldStart = orig == 2;
                }

                string outStr;
                int code = CommandRunner.RunWithExitCode("sc.exe", string.Format("config \"{0}\" start= {1}", def.Name, targetScMode), 5000, out outStr);
                if (code != 0)
                {
                    // Fallback direct registry write for protected/trigger services like DoSvc/CDPSvc
                    try
                    {
                        using (RegistryKey k = Registry.LocalMachine.OpenSubKey(regPath, true))
                        {
                            if (k != null) k.SetValue("Start", targetStartVal, RegistryValueKind.DWord);
                        }
                    }
                    catch { }
                }

                if (shouldStop)
                {
                    StopServiceCleanly(def.Name);
                }
                else if (shouldStart)
                {
                    try
                    {
                        using (ServiceController sc = new ServiceController(def.Name))
                        {
                            if (sc.Status == ServiceControllerStatus.Stopped) sc.Start();
                        }
                    }
                    catch { }
                }

                string label = targetStartVal == 4 ? "Desativado" : (targetStartVal == 2 ? "Automático" : "Manual");
                AuditLogger.Log("SERVICO", def.Name, "Alterado para " + label, true);
                return ActionResult.Ok(string.Format("Serviço '{0}' ({1}) definido como {2}!", def.DisplayName, def.Name, label));
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao alterar serviço '" + def.Name + "': " + ex.Message);
            }
        }

        public static ActionResult ApplyProfile(string profileId, HardwareProfile hw, bool groupSvchost)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Aplicar perfis de serviços exige Modo Administrador.");

            ServicesStatusResponse before = GetStatus(hw);
            int procsBefore = before.TotalProcesses;
            int changed = 0;
            int alreadyOptimal = 0;

            if (profileId == "padrao")
            {
                foreach (ManagedServiceItem item in before.Services)
                {
                    ActionResult r = SetServiceMode(item.Name, "restore");
                    if (r.Success) changed++;
                }
                SetSvchostGrouping(false, hw);
                SetBackgroundAppsDisabled(false);
                SetEdgeBackgroundDisabled(false);
                AuditLogger.Log("PERFIL_SERVICOS", "Padrão Windows", changed + " serviços restaurados ao backup original", true);
                return ActionResult.Ok(string.Format("Padrão restaurado! {0} serviços e apps em segundo plano voltaram ao original.", changed));
            }

            foreach (ManagedServiceItem item in before.Services)
            {
                bool shouldApply = false;
                if (profileId == "basico")
                    shouldApply = (item.Tier == "Basico");
                else if (profileId == "recomendado")
                    shouldApply = (item.Tier == "Basico" || (item.Tier == "Recomendado" && item.SafeForThisSetup));
                else if (profileId == "competitivo")
                    shouldApply = true;

                if (!shouldApply) continue;

                string target = (profileId == "competitivo" && item.Tier == "Competitivo" && item.Name != "bthserv")
                    ? "disabled"
                    : item.RecommendedMode;

                bool alreadyAtTarget = item.CurrentStatus != "Em Execução" &&
                    ((target == "disabled" && item.StartMode == "Desativado") ||
                     (target == "manual" && (item.StartMode == "Manual" || item.StartMode == "Desativado")));

                if (alreadyAtTarget)
                {
                    alreadyOptimal++;
                    continue;
                }

                ActionResult r = SetServiceMode(item.Name, target);
                if (r.Success) changed++;
            }

            // Also apply background app & Edge background & telemetry task optimizations on Recomendado / Competitivo
            if (profileId == "recomendado" || profileId == "competitivo")
            {
                if (!before.BackgroundAppsDisabled) SetBackgroundAppsDisabled(true);
                if (!before.EdgeBackgroundDisabled) SetEdgeBackgroundDisabled(true);
                if (!before.TelemetryTasksDisabled) SetTelemetryTasksDisabled(true);
            }

            bool svchostChanged = false;
            if ((profileId == "recomendado" || profileId == "competitivo") && groupSvchost && !before.SvchostGrouped)
            {
                SetSvchostGrouping(true, hw);
                svchostChanged = true;
            }

            // Immediately trim safe idle bloat processes
            int trimmedProcs = TrimBloatProcessesInternal();
            System.Threading.Thread.Sleep(350);

            int procsAfter = Process.GetProcesses().Length;
            int delta = Math.Max(0, procsBefore - procsAfter);

            string pName = profileId == "basico" ? "Básico Seguro" : (profileId == "recomendado" ? "Desempenho Equilibrado" : "Competitivo Extremo");
            AuditLogger.Log("PERFIL_SERVICOS", pName, string.Format("{0} serviços alterados, {1} processos encerrados ({2} -> {3})", changed, trimmedProcs, procsBefore, procsAfter), true);

            if (changed == 0 && trimmedProcs == 0 && !svchostChanged)
            {
                string extra = before.SvchostNeedsReboot ? " Reinicie o PC para finalizar o agrupamento dos svchost.exe!" : "";
                return ActionResult.Ok(string.Format("Todos os {0} serviços do perfil '{1}' já estavam otimizados neste PC!{2}", alreadyOptimal, pName, extra));
            }

            string msg = string.Format("Perfil '{0}' aplicado! {1} serviços otimizados", pName, changed);
            if (delta > 0) msg += string.Format(" • Processos agora: {0} → {1} (-{2})", procsBefore, procsAfter, delta);
            if (svchostChanged || before.SvchostNeedsReboot)
                msg += " • Reinicie o PC para agrupar os svchost.exe e baixar ainda mais os processos!";
            return ActionResult.Ok(msg);
        }

        public static ActionResult TrimProcessesNow(HardwareProfile hw)
        {
            int before = Process.GetProcesses().Length;
            int stoppedServices = 0;

            if (HardwareScanner.IsRunningAsAdmin())
            {
                ServicesStatusResponse st = GetStatus(hw);
                foreach (ManagedServiceItem s in st.Services)
                {
                    if (s.CurrentStatus == "Em Execução" && (s.StartMode == "Desativado" || s.Tier == "Basico"))
                    {
                        if (StopServiceCleanly(s.Name)) stoppedServices++;
                    }
                }
            }

            int killedProcs = TrimBloatProcessesInternal();
            CleanerEngine.FlushStandbyMemory();
            System.Threading.Thread.Sleep(350);
            int after = Process.GetProcesses().Length;
            int diff = Math.Max(0, before - after);

            AuditLogger.Log("ENXUGAR_PROCS", "Ao Vivo", string.Format("{0} -> {1} processos ({2} serviços + {3} bloat)", before, after, stoppedServices, killedProcs), true);

            if (diff == 0 && stoppedServices == 0 && killedProcs == 0)
                return ActionResult.Ok(string.Format("Nenhum processo de bloat em segundo plano encontrado agora ({0} processos ativos). Para reduzir os svchost.exe, ative o agrupamento e reinicie o PC!", after));

            return ActionResult.Ok(string.Format("Limpeza concluída! Processos: {0} → {1} (-{2} encerrados + RAM liberada).", before, after, diff));
        }

        public static ActionResult SetBackgroundAppsDisabled(bool disable)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications"))
                    k.SetValue("GlobalUserDisabled", disable ? 1 : 0, RegistryValueKind.DWord);
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Search"))
                    k.SetValue("BackgroundAppGlobalToggle", disable ? 0 : 1, RegistryValueKind.DWord);
                if (HardwareScanner.IsRunningAsAdmin())
                {
                    using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy"))
                        k.SetValue("LetAppsRunInBackground", disable ? 2 : 0, RegistryValueKind.DWord);
                }
                AuditLogger.Log("BACKGROUND_APPS", disable ? "Desativados" : "Padrão", "Apps UWP em segundo plano=" + (disable ? "OFF" : "ON"), true);
                return ActionResult.Ok(disable ? "Apps em segundo plano do Windows desativados! (Reduz processos UWP/RuntimeBroker após reiniciar)" : "Apps em segundo plano restaurados.");
            }
            catch (Exception ex) { return ActionResult.Fail("Erro: " + ex.Message); }
        }

        public static ActionResult SetEdgeBackgroundDisabled(bool disable)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Desativar Edge em segundo plano exige Modo Administrador.");
            try
            {
                using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Edge"))
                {
                    k.SetValue("BackgroundModeEnabled", disable ? 0 : 1, RegistryValueKind.DWord);
                    k.SetValue("StartupBoostEnabled", disable ? 0 : 1, RegistryValueKind.DWord);
                }
                AuditLogger.Log("EDGE_BG", disable ? "Desativado" : "Padrão", "Edge StartupBoost & BackgroundMode=" + (disable ? "OFF" : "ON"), true);
                return ActionResult.Ok(disable ? "Microsoft Edge Startup Boost e execução em segundo plano desativados!" : "Configuração padrão do Edge restaurada.");
            }
            catch (Exception ex) { return ActionResult.Fail("Erro: " + ex.Message); }
        }

        public static ActionResult SetTelemetryTasksDisabled(bool disable)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar Tarefas Agendadas exige Modo Administrador.");
            string[] tasks = new string[]
            {
                @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
                @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
                @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
                @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
                @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
                @"\Microsoft\Windows\Feedback\Siuf\DmClient"
            };
            string flag = disable ? "/DISABLE" : "/ENABLE";
            int ok = 0;
            foreach (string tn in tasks)
            {
                string o;
                if (CommandRunner.RunWithExitCode("schtasks.exe", string.Format("/Change /TN \"{0}\" {1}", tn, flag), 4000, out o) == 0)
                    ok++;
            }
            try
            {
                using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\VELOX"))
                    k.SetValue("TelemetryTasksDisabled", disable ? 1 : 0, RegistryValueKind.DWord);
            }
            catch { }
            AuditLogger.Log("TAREFAS_TELEMETRIA", disable ? "Desativadas" : "Reativadas", ok + " tarefas agendadas atualizadas", true);
            return ActionResult.Ok(disable
                ? string.Format("{0} tarefas agendadas de telemetria desativadas (sem picos de CompatTelRunner)!", ok)
                : string.Format("{0} tarefas agendadas reativadas.", ok));
        }

        public static ActionResult SetSvchostGrouping(bool enable, HardwareProfile hw)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar SvcHostSplitThresholdInKB exige Modo Administrador.");

            try
            {
                string path = @"SYSTEM\CurrentControlSet\Control";
                int curVal = HardwareScanner.ReadDword(Registry.LocalMachine, path, "SvcHostSplitThresholdInKB", 3670016);
                BackupStore.SaveOriginalIfAbsent("svchost_split_orig", curVal.ToString());

                int newVal;
                if (enable)
                {
                    long ramKb = hw != null && hw.Ram != null && hw.Ram.TotalGb > 0 ? (long)((hw.Ram.TotalGb + 8.0) * 1024 * 1024) : 67108864;
                    newVal = (int)Math.Min(int.MaxValue - 1024, Math.Max(67108864L, ramKb));
                }
                else
                {
                    string origStr = BackupStore.GetOriginal("svchost_split_orig", "3670016");
                    if (!int.TryParse(origStr, out newVal) || newVal <= 0) newVal = 3670016;
                }

                using (RegistryKey k = Registry.LocalMachine.CreateSubKey(path))
                    k.SetValue("SvcHostSplitThresholdInKB", newVal, RegistryValueKind.DWord);

                AuditLogger.Log("SVCHOST", enable ? "Agrupado" : "Padrão", "SvcHostSplitThresholdInKB=" + newVal, true);
                Program.MarkRebootPending("Agrupamento svchost.exe");
                return ActionResult.Ok(enable
                    ? "Agrupamento de processos svchost.exe ativado! Reinicie o PC para a contagem de processos cair (~40–70 svchost a menos)."
                    : "SvcHostSplitThresholdInKB restaurado ao padrão original (reinicie o PC).");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao ajustar agrupamento svchost: " + ex.Message);
            }
        }

        private static bool StopServiceCleanly(string name)
        {
            try
            {
                using (ServiceController sc = new ServiceController(name))
                {
                    if (sc.Status == ServiceControllerStatus.Running && sc.CanStop)
                    {
                        sc.Stop();
                        try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(2.5)); } catch { }
                        return true;
                    }
                }
            }
            catch
            {
                string o;
                CommandRunner.RunWithExitCode("net.exe", string.Format("stop \"{0}\" /y", name), 3000, out o);
            }
            return false;
        }

        private static int TrimBloatProcessesInternal()
        {
            int killed = 0;
            HashSet<string> targets = new HashSet<string>(SafeTrimProcessNames, StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (targets.Contains(p.ProcessName))
                    {
                        p.Kill();
                        killed++;
                    }
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            return killed;
        }

        private static ServiceDef Def(string name, string display, string cat, string tier, string recMode, string desc, string warn)
        {
            ServiceDef d = new ServiceDef();
            d.Name = name; d.DisplayName = display; d.Category = cat; d.Tier = tier;
            d.RecommendedMode = recMode; d.Description = desc; d.WarningNote = warn;
            return d;
        }
    }
}

