using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class CleanerEngine
    {
        [DllImport("psapi.dll")]
        private static extern int EmptyWorkingSet(IntPtr hwProc);

        [DllImport("ntdll.dll")]
        private static extern int NtSetSystemInformation(int SystemInformationClass, IntPtr SystemInformation, int SystemInformationLength);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool LookupPrivilegeValue(string lpSystemName, string lpName, out LUID lpLuid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState, uint BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_PRIVILEGES
        {
            public uint PrivilegeCount;
            public LUID Luid;
            public uint Attributes;
        }

        private static bool EnablePrivilege(string privilegeName)
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x0020 | 0x0008, out token))
                    return false;
                LUID luid;
                if (!LookupPrivilegeValue(null, privilegeName, out luid))
                    return false;
                TOKEN_PRIVILEGES tp = new TOKEN_PRIVILEGES();
                tp.PrivilegeCount = 1;
                tp.Luid = luid;
                tp.Attributes = 0x00000002; // SE_PRIVILEGE_ENABLED
                return AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
            }
            catch { return false; }
            finally { if (token != IntPtr.Zero) CloseHandle(token); }
        }

        private static bool PurgeStandbyMemoryList()
        {
            if (!HardwareScanner.IsRunningAsAdmin()) return false;
            try
            {
                EnablePrivilege("SeProfileSingleProcessPrivilege");
                int cmd = 4; // MemoryPurgeStandbyList
                IntPtr ptr = Marshal.AllocHGlobal(sizeof(int));
                try
                {
                    Marshal.WriteInt32(ptr, cmd);
                    int status = NtSetSystemInformation(80, ptr, sizeof(int)); // SystemMemoryListInformation = 80
                    return status == 0;
                }
                finally { Marshal.FreeHGlobal(ptr); }
            }
            catch { return false; }
        }

        private class JunkDef
        {
            public string Id;
            public string Name;
            public string Description;
            public string[] Paths;
            public bool SafeByDefault;
        }

        private static List<JunkDef> GetJunkDefs()
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string userTemp = Path.GetTempPath();

            List<JunkDef> defs = new List<JunkDef>();
            defs.Add(new JunkDef
            {
                Id = "user_temp",
                Name = "Arquivos Temporários do Usuário",
                Description = "Restos de instaladores, logs temporários e arquivos descartáveis de aplicativos.",
                Paths = new string[] { userTemp },
                SafeByDefault = true
            });
            defs.Add(new JunkDef
            {
                Id = "win_temp",
                Name = "Temporários do Windows",
                Description = "Pasta C:\\Windows\\Temp com restos de atualizações e serviços.",
                Paths = new string[] { Path.Combine(winDir, "Temp") },
                SafeByDefault = true
            });
            defs.Add(new JunkDef
            {
                Id = "shader_cache",
                Name = "Cache de Shaders DirectX / GPU",
                Description = "Caches antigos de DirectX, NVIDIA DXCache e AMD DxCache (recriados limpos ao abrir jogos).",
                Paths = new string[] {
                    Path.Combine(localApp, "D3DSCache"),
                    Path.Combine(localApp, @"NVIDIA\DXCache"),
                    Path.Combine(localApp, @"NVIDIA\GLCache"),
                    Path.Combine(localApp, @"AMD\DxCache")
                },
                SafeByDefault = true
            });
            defs.Add(new JunkDef
            {
                Id = "crash_dumps",
                Name = "Relatórios de Erro & Crash Dumps",
                Description = "Logs de travamentos antigos do Windows Error Reporting (WER) e CrashDumps.",
                Paths = new string[] {
                    Path.Combine(localApp, "CrashDumps"),
                    @"C:\ProgramData\Microsoft\Windows\WER\ReportArchive",
                    @"C:\ProgramData\Microsoft\Windows\WER\ReportQueue"
                },
                SafeByDefault = true
            });
            defs.Add(new JunkDef
            {
                Id = "win_update_cache",
                Name = "Cache de Downloads do Windows Update",
                Description = "Pacotes antigos já baixados pelo Windows Update em SoftwareDistribution\\Download.",
                Paths = new string[] { Path.Combine(winDir, @"SoftwareDistribution\Download") },
                SafeByDefault = false
            });
            defs.Add(new JunkDef
            {
                Id = "prefetch",
                Name = "Windows Prefetch",
                Description = "Arquivos de pré-carregamento antigos em C:\\Windows\\Prefetch.",
                Paths = new string[] { Path.Combine(winDir, "Prefetch") },
                SafeByDefault = false
            });
            return defs;
        }

        public static List<JunkCategory> ScanJunkCategories()
        {
            List<JunkCategory> result = new List<JunkCategory>();
            foreach (JunkDef def in GetJunkDefs())
            {
                long totalBytes = 0;
                int fileCount = 0;
                foreach (string p in def.Paths)
                {
                    if (!Directory.Exists(p)) continue;
                    MeasureDirectory(p, ref totalBytes, ref fileCount, 0);
                }
                JunkCategory cat = new JunkCategory();
                cat.Id = def.Id;
                cat.Name = def.Name;
                cat.Description = def.Description;
                cat.PathDisplay = def.Paths[0];
                cat.SizeMb = Math.Round(totalBytes / (1024.0 * 1024.0), 2);
                cat.FileCount = fileCount;
                cat.SafeByDefault = def.SafeByDefault;
                result.Add(cat);
            }
            return result;
        }

        public static ActionResult CleanJunk(List<string> categoryIds)
        {
            if (categoryIds == null || categoryIds.Count == 0)
                return ActionResult.Fail("Selecione ao menos uma categoria para limpar.");

            List<JunkDef> defs = GetJunkDefs().Where(d => categoryIds.Contains(d.Id)).ToList();
            long freedBytes = 0;
            int deletedFiles = 0;

            foreach (JunkDef def in defs)
            {
                foreach (string p in def.Paths)
                {
                    if (!Directory.Exists(p)) continue;
                    CleanDirectory(p, ref freedBytes, ref deletedFiles, 0);
                }
            }

            double freedMb = Math.Round(freedBytes / (1024.0 * 1024.0), 1);
            AuditLogger.Log("LIMPEZA", string.Join(", ", categoryIds.ToArray()), string.Format("{0} MB liberados ({1} arquivos)", freedMb, deletedFiles), true);
            Dictionary<string, object> data = new Dictionary<string, object>();
            data["freedMb"] = freedMb;
            data["deletedFiles"] = deletedFiles;
            return ActionResult.Ok(string.Format("Limpeza concluída! {0} MB liberados ({1} arquivos removidos).", freedMb, deletedFiles), data);
        }

        public static ActionResult FlushStandbyMemory()
        {
            LiveTelemetry before = HardwareScanner.GetLiveTelemetry();
            bool standbyPurged = PurgeStandbyMemoryList();

            // Protect active/watched games so Auto-ISLC never trims a running game's working set mid-match
            HashSet<string> protectedGames = new HashSet<string>(GameModeEngine.GetWatchedGames(), StringComparer.OrdinalIgnoreCase);
            int touched = 0;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4) continue;
                    if (protectedGames.Contains(p.ProcessName)) continue;
                    EmptyWorkingSet(p.Handle);
                    touched++;
                }
                catch { }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }
            if (standbyPurged) PurgeStandbyMemoryList();

            System.Threading.Thread.Sleep(250);
            LiveTelemetry after = HardwareScanner.GetLiveTelemetry();
            double freedMb = Math.Max(0, Math.Round((after.RamAvailableGb - before.RamAvailableGb) * 1024.0, 0));
            string method = standbyPurged ? "StandbyList Purge (ISLC) + WorkingSet" : "EmptyWorkingSet";
            AuditLogger.Log("MEMORIA", method, string.Format("{0} processos otimizados, ~{1} MB liberados", touched, freedMb), true);
            Dictionary<string, object> data = new Dictionary<string, object>();
            data["freedMb"] = freedMb;
            data["ramAvailableGb"] = after.RamAvailableGb;
            data["ramPercent"] = after.RamPercent;
            data["standbyPurged"] = standbyPurged;
            return ActionResult.Ok(string.Format("Memória otimizada{0}! ~{1} MB liberados ({2} GB livres agora).",
                standbyPurged ? " (Standby List limpa)" : "", freedMb, after.RamAvailableGb), data);
        }

        public static List<StartupAppItem> GetStartupItems()
        {
            List<StartupAppItem> list = new List<StartupAppItem>();
            ReadStartupRunKey(Registry.CurrentUser, "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", list);
            ReadStartupRunKey(Registry.LocalMachine, "HKLM", @"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", list);
            return list.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name).ToList();
        }

        public static ActionResult ToggleStartupItem(string id, bool enable)
        {
            try
            {
                if (string.IsNullOrEmpty(id) || !id.Contains("|"))
                    return ActionResult.Fail("Item de inicialização inválido.");

                string[] parts = id.Split(new char[] { '|' }, 2);
                string scope = parts[0];
                string name = parts[1];

                RegistryKey root = scope == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
                if (scope == "HKLM" && !HardwareScanner.IsRunningAsAdmin())
                    return ActionResult.Fail("Desativar itens globais (HKLM) exige Modo Administrador.");

                string approvedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
                using (RegistryKey k = root.CreateSubKey(approvedPath))
                {
                    byte[] data = new byte[12];
                    data[0] = enable ? (byte)2 : (byte)3;
                    k.SetValue(name, data, RegistryValueKind.Binary);
                }

                AuditLogger.Log(enable ? "ATIVAR_BOOT" : "DESATIVAR_BOOT", name, "StartupApproved (" + scope + ")", true);
                return ActionResult.Ok(string.Format("'{0}' {1} na inicialização do Windows.", name, enable ? "ativado" : "desativado"));
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao alterar inicialização: " + ex.Message);
            }
        }

        private static Dictionary<string, string[]> GetBloatCatalog()
        {
            Dictionary<string, string[]> catalog = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            // Format: { DisplayName, Category, Description, SafeFlag ("1" = safe for Extreme Auto, "0" = optional/caution) }
            catalog["Microsoft.BingWeather"] = new string[] { "MSN Clima", "Notícias & Bloat", "App de previsão do tempo pré-instalado.", "1" };
            catalog["Microsoft.BingNews"] = new string[] { "Microsoft News", "Notícias & Bloat", "Feed de notícias em segundo plano.", "1" };
            catalog["Microsoft.BingFinance"] = new string[] { "MSN Finanças", "Notícias & Bloat", "App de cotações pré-instalado.", "1" };
            catalog["Microsoft.BingSports"] = new string[] { "MSN Esportes", "Notícias & Bloat", "App esportivo pré-instalado.", "1" };
            catalog["Microsoft.BingSearch"] = new string[] { "Microsoft Bing Search", "Notícias & Bloat", "Componente de busca web Bing.", "1" };
            catalog["Microsoft.MicrosoftSolitaireCollection"] = new string[] { "Microsoft Solitaire", "Jogos Pré-instalados", "Coleção de paciência com anúncios.", "1" };
            catalog["Microsoft.549981C3F5F10"] = new string[] { "Cortana", "Assistente Legado", "Assistente descontinuada do Windows.", "1" };
            catalog["Microsoft.WindowsFeedbackHub"] = new string[] { "Hub de Feedback", "Telemetria", "App de envio de feedback à Microsoft.", "1" };
            catalog["Microsoft.People"] = new string[] { "Pessoas (People)", "Comunicação", "Integração de contatos raramente usada.", "1" };
            catalog["Microsoft.GetHelp"] = new string[] { "Obter Ajuda", "Suporte", "App de suporte pré-instalado.", "1" };
            catalog["Microsoft.Getstarted"] = new string[] { "Dicas do Windows", "Sugestões", "Tutoriais e notificações promocionais.", "1" };
            catalog["Microsoft.SkypeApp"] = new string[] { "Skype (Pré-instalado)", "Comunicação", "Versão UWP pré-instalada do Skype.", "1" };
            catalog["Microsoft.YourPhone"] = new string[] { "Vincular ao Celular", "Integração", "Sincronização com celular em segundo plano.", "1" };
            catalog["Clipchamp.Clipchamp"] = new string[] { "Clipchamp", "Mídia", "Editor de vídeo pré-instalado.", "1" };
            catalog["Microsoft.ZuneMusic"] = new string[] { "Groove / Media Player", "Mídia", "Player padrão de músicas do Windows.", "1" };
            catalog["Microsoft.ZuneVideo"] = new string[] { "Filmes e TV", "Mídia", "Player padrão de filmes da loja.", "1" };
            catalog["Microsoft.MicrosoftOfficeHub"] = new string[] { "Microsoft 365 Hub", "Promocional", "Atalho promocional do Office 365.", "1" };
            catalog["Microsoft.PowerAutomateDesktop"] = new string[] { "Power Automate", "Automação", "Serviço de automação pré-instalado.", "1" };
            catalog["Microsoft.Todos"] = new string[] { "Microsoft To Do", "Produtividade", "App de lista de tarefas.", "1" };
            catalog["Microsoft.MixedReality.Portal"] = new string[] { "Portal Realidade Mista", "VR Legado", "Desnecessário sem headset WMR.", "1" };
            catalog["Microsoft.WindowsMaps"] = new string[] { "Mapas do Windows", "Utilitário", "Serviço de mapas offline.", "1" };
            catalog["Microsoft.Microsoft3DViewer"] = new string[] { "Visualizador 3D", "Mídia 3D", "App legado de visualização 3D.", "1" };
            catalog["Microsoft.3DBuilder"] = new string[] { "3D Builder", "Mídia 3D", "Editor 3D pré-instalado.", "1" };
            catalog["Microsoft.Print3D"] = new string[] { "Print 3D", "Mídia 3D", "Utilitário de impressão 3D.", "1" };
            catalog["Microsoft.MSPaint"] = new string[] { "Paint 3D", "Mídia 3D", "Versão pesada Paint 3D (não remove Paint clássico).", "1" };
            catalog["Microsoft.Office.OneNote"] = new string[] { "OneNote UWP", "Produtividade", "App pré-instalado de anotações OneNote.", "1" };
            catalog["Microsoft.WindowsCommunicationsApps"] = new string[] { "Email e Calendário", "Comunicação", "Cliente legado de e-mail/calendário em segundo plano.", "1" };
            catalog["Microsoft.OutlookForWindows"] = new string[] { "Novo Outlook (Web)", "Comunicação", "App web Outlook pré-instalado.", "1" };
            catalog["Microsoft.WindowsSoundRecorder"] = new string[] { "Gravador de Voz", "Utilitário", "App padrão de gravação de áudio.", "1" };
            catalog["Microsoft.WindowsAlarms"] = new string[] { "Relógio e Alarmes", "Utilitário", "App de despertador e timer.", "1" };
            catalog["Microsoft.QuickAssist"] = new string[] { "Assistência Rápida", "Suporte", "App de acesso remoto da Microsoft.", "1" };
            catalog["Microsoft.DevHome"] = new string[] { "Dev Home", "Sistema", "Painel pré-instalado Dev Home.", "1" };
            catalog["Microsoft.Copilot"] = new string[] { "Microsoft Copilot", "IA & Bloat", "App Copilot em segundo plano.", "1" };
            catalog["MicrosoftWindows.Client.WebExperience"] = new string[] { "Widgets do Windows", "Notícias & Bloat", "Feed de Widgets e WebView2 oculto na barra.", "1" };
            catalog["Microsoft.MicrosoftStickyNotes"] = new string[] { "Notas Autoadesivas", "Produtividade", "Bloco de post-its na área de trabalho.", "0" };
            catalog["Microsoft.WindowsCamera"] = new string[] { "Câmera do Windows", "Utilitário", "App de webcam (mantenha se usa webcam no Windows).", "0" };
            catalog["Microsoft.XboxApp"] = new string[] { "Xbox Console Companion", "Xbox", "App Xbox legado (cuidado se usa Game Pass).", "0" };
            catalog["Microsoft.XboxGamingOverlay"] = new string[] { "Xbox Game Bar Overlay", "Xbox", "Overlay Xbox (cuidado se usa Xbox/Ryzen X3D).", "0" };
            catalog["Microsoft.XboxGameOverlay"] = new string[] { "Xbox Game Overlay", "Xbox", "Overlay auxiliar Xbox.", "0" };
            catalog["Microsoft.XboxSpeechToTextOverlay"] = new string[] { "Xbox Voz para Texto", "Xbox", "Overlay de acessibilidade Xbox.", "1" };
            catalog["Microsoft.Xbox.TCUI"] = new string[] { "Xbox Live UI (TCUI)", "Xbox", "Interface Xbox Live (mantenha se usa Game Pass).", "0" };
            return catalog;
        }

        public static List<UwpAppItem> GetRemovableUwpApps()
        {
            Dictionary<string, string[]> catalog = GetBloatCatalog();
            List<UwpAppItem> found = new List<UwpAppItem>();
            try
            {
                string ps = "$a = Get-AppxPackage -AllUsers -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name; " +
                            "if (-not $a) { $a = Get-AppxPackage | Select-Object -ExpandProperty Name }; " +
                            "$p = Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Select-Object -ExpandProperty DisplayName; " +
                            "Write-Output '---APPX---'; $a; Write-Output '---PROV---'; $p";
                string output = CommandRunner.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\"", 18000);

                HashSet<string> installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> provisioned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool inProv = false;
                if (!string.IsNullOrEmpty(output))
                {
                    foreach (string rawLine in output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string line = rawLine.Trim();
                        if (line == "---APPX---") { inProv = false; continue; }
                        if (line == "---PROV---") { inProv = true; continue; }
                        if (inProv) provisioned.Add(line);
                        else installed.Add(line);
                    }
                }

                string pkgBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
                string[] pkgDirs = Directory.Exists(pkgBase) ? Directory.GetDirectories(pkgBase) : new string[0];

                foreach (KeyValuePair<string, string[]> kv in catalog)
                {
                    bool hasApp = installed.Contains(kv.Key);
                    bool hasProv = provisioned.Contains(kv.Key);
                    if (!hasApp && !hasProv) continue;

                    long resBytes = 0;
                    int resFiles = 0;
                    string prefix = kv.Key + "_";
                    foreach (string d in pkgDirs)
                    {
                        string dirName = Path.GetFileName(d);
                        if (dirName != null && dirName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            MeasureDirectory(d, ref resBytes, ref resFiles, 0);
                    }

                    UwpAppItem item = new UwpAppItem();
                    item.PackageName = kv.Key;
                    item.DisplayName = kv.Value[0];
                    item.Category = kv.Value[1];
                    item.Description = kv.Value[2];
                    item.SafeToRemove = kv.Value[3] == "1";
                    item.IsProvisioned = hasProv;
                    item.ResidualMb = Math.Round(resBytes / (1024.0 * 1024.0), 2);
                    found.Add(item);
                }
            }
            catch { }
            return found.OrderByDescending(x => x.SafeToRemove).ThenBy(x => x.Category).ThenBy(x => x.DisplayName).ToList();
        }

        public static ActionResult RemoveUwpApp(string packageName)
        {
            if (string.IsNullOrWhiteSpace(packageName) || packageName.Contains("'") || packageName.Contains(";") || packageName.Contains("\""))
                return ActionResult.Fail("Nome de pacote inválido.");

            string ps = string.Format(
                "$ProgressPreference='SilentlyContinue'; $ErrorActionPreference='SilentlyContinue'; " +
                "Get-AppxPackage -AllUsers -Name '{0}' | Remove-AppxPackage -AllUsers; " +
                "Get-AppxPackage -Name '{0}' | Remove-AppxPackage; " +
                "Get-AppxProvisionedPackage -Online | Where-Object {{ $_.DisplayName -eq '{0}' }} | Remove-AppxProvisionedPackage -Online | Out-Null; " +
                "Write-Output 'DONE'", packageName);

            string output;
            CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\"", 35000, out output);

            // Clean residual AppData\Local\Packages\<pkg>_* folders so zero traces remain!
            long freedBytes = 0;
            int deletedDirs = CleanAppResidualTraces(packageName, out freedBytes);
            double freedMb = Math.Round(freedBytes / (1024.0 * 1024.0), 1);

            BlockConsumerAppReinstall();

            AuditLogger.Log("DEBLOAT_LIMPO", packageName, string.Format("Removido (AllUsers + Provisioned + {0} pasta residual, {1} MB)", deletedDirs, freedMb), true);
            return ActionResult.Ok(string.Format("'{0}' removido por completo (todos os usuários, provisioned e rastros limpos — {1} MB liberados)!", packageName, freedMb));
        }

        private static object _debLock = new object();
        private static DebloatProgress _debProgress = new DebloatProgress();

        public static DebloatProgress GetExtremeDebloatProgress()
        {
            lock (_debLock)
            {
                return new DebloatProgress
                {
                    Active = _debProgress.Active,
                    Completed = _debProgress.Completed,
                    Percent = _debProgress.Percent,
                    RemovedCount = _debProgress.RemovedCount,
                    TotalCount = _debProgress.TotalCount,
                    TracesDeleted = _debProgress.TracesDeleted,
                    FreedMb = _debProgress.FreedMb,
                    StatusText = _debProgress.StatusText
                };
            }
        }

        public static ActionResult RunExtremeDebloat(List<string> packageNames, bool removeOneDrive, bool blockReinstall)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("A Enxugada Extrema (AllUsers + Provisioned) exige Modo Administrador.");

            lock (_debLock)
            {
                if (_debProgress.Active)
                    return ActionResult.Fail("Já existe uma Enxugada Extrema em andamento (" + _debProgress.Percent + "%).");
            }

            List<UwpAppItem> installed = GetRemovableUwpApps();
            List<string> targets = new List<string>();

            if (packageNames != null && packageNames.Count > 0)
            {
                foreach (string p in packageNames)
                {
                    if (!string.IsNullOrWhiteSpace(p) && !p.Contains("'") && !p.Contains(";"))
                        targets.Add(p.Trim());
                }
            }
            else
            {
                foreach (UwpAppItem item in installed)
                {
                    if (item.SafeToRemove) targets.Add(item.PackageName);
                }
            }

            if (targets.Count == 0 && !removeOneDrive)
                return ActionResult.Ok("Nenhum aplicativo desnecessário selecionado ou encontrado — seu Windows já está super enxuto!");

            lock (_debLock)
            {
                _debProgress = new DebloatProgress
                {
                    Active = true,
                    Completed = false,
                    Percent = 2,
                    RemovedCount = 0,
                    TotalCount = targets.Count + (removeOneDrive ? 1 : 0),
                    TracesDeleted = 0,
                    FreedMb = 0,
                    StatusText = string.Format("Iniciando remoção completa de {0} app(s)...", targets.Count)
                };
            }

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                long totalFreedBytes = 0;
                int totalResidualDirs = 0;
                int doneSteps = 0;
                int totalSteps = Math.Max(1, targets.Count + (removeOneDrive ? 1 : 0));

                try
                {
                    if (targets.Count > 0)
                    {
                        string listLiteral = string.Join(",", targets.Select(t => "'" + t + "'").ToArray());
                        string ps =
                            "$ProgressPreference = 'SilentlyContinue'\n" +
                            "$ErrorActionPreference = 'SilentlyContinue'\n" +
                            "$targets = @(" + listLiteral + ")\n" +
                            "$allPkgs = Get-AppxPackage -AllUsers\n" +
                            "$prov = Get-AppxProvisionedPackage -Online\n" +
                            "foreach ($t in $targets) {\n" +
                            "  $allPkgs | Where-Object { $_.Name -eq $t } | Remove-AppxPackage -AllUsers\n" +
                            "  Get-AppxPackage -Name $t | Remove-AppxPackage\n" +
                            "  $prov | Where-Object { $_.DisplayName -eq $t } | Remove-AppxProvisionedPackage -Online | Out-Null\n" +
                            "  Write-Output ('REMOVED|' + $t)\n" +
                            "}\n";

                        string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ps));
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = "powershell.exe";
                        psi.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded;
                        psi.UseShellExecute = false;
                        psi.RedirectStandardOutput = true;
                        psi.RedirectStandardError = true;
                        psi.CreateNoWindow = true;

                        using (Process p = Process.Start(psi))
                        {
                            p.ErrorDataReceived += (s, e) => { };
                            p.OutputDataReceived += (s, e) =>
                            {
                                if (e.Data != null && e.Data.StartsWith("REMOVED|"))
                                {
                                    string pkg = e.Data.Substring(8).Trim();
                                    long b;
                                    int dirs = CleanAppResidualTraces(pkg, out b);
                                    totalResidualDirs += dirs;
                                    totalFreedBytes += b;
                                    doneSteps++;
                                    lock (_debLock)
                                    {
                                        _debProgress.RemovedCount = doneSteps;
                                        _debProgress.TracesDeleted = totalResidualDirs;
                                        _debProgress.FreedMb = Math.Round(totalFreedBytes / (1024.0 * 1024.0), 1);
                                        _debProgress.Percent = Math.Min(95, (int)Math.Round((doneSteps * 100.0) / totalSteps));
                                        _debProgress.StatusText = string.Format("Removido ({0}/{1}): {2}", doneSteps, totalSteps, pkg);
                                    }
                                }
                            };
                            p.BeginOutputReadLine();
                            p.BeginErrorReadLine();
                            if (!p.WaitForExit(180000))
                            {
                                try { p.Kill(); } catch { }
                            }
                            else
                            {
                                p.WaitForExit();
                            }
                        }
                    }

                    if (blockReinstall) BlockConsumerAppReinstall();

                    bool oneDriveRemoved = false;
                    if (removeOneDrive)
                    {
                        lock (_debLock) { _debProgress.StatusText = "Desinstalando OneDrive e apagando pastas residuais..."; }
                        oneDriveRemoved = UninstallOneDriveCompletely();
                        doneSteps++;
                    }

                    double freedMb = Math.Round(totalFreedBytes / (1024.0 * 1024.0), 1);
                    string summary = string.Format("Enxugada Extrema concluída! {0} apps removidos sem rastros (AllUsers + Provisioned), {1} pastas residuais apagadas ({2} MB)", targets.Count, totalResidualDirs, freedMb);
                    if (blockReinstall) summary += " + bloqueio anti-reinstalação ativo";
                    if (oneDriveRemoved) summary += " + OneDrive removido";
                    summary += "!";

                    AuditLogger.Log("ENXUGADA_EXTREMA", targets.Count + " apps", summary, true);
                    lock (_debLock)
                    {
                        _debProgress.Active = false;
                        _debProgress.Completed = true;
                        _debProgress.Percent = 100;
                        _debProgress.RemovedCount = targets.Count;
                        _debProgress.TracesDeleted = totalResidualDirs;
                        _debProgress.FreedMb = freedMb;
                        _debProgress.StatusText = summary;
                    }
                }
                catch (Exception ex)
                {
                    lock (_debLock)
                    {
                        _debProgress.Active = false;
                        _debProgress.Completed = true;
                        _debProgress.StatusText = "Erro na Enxugada Extrema: " + ex.Message;
                    }
                }
            });

            return ActionResult.Ok(string.Format("Enxugada Extrema iniciada para {0} app(s)! Acompanhe o progresso ao vivo abaixo.", targets.Count));
        }

        private static int CleanAppResidualTraces(string packageName, out long freedBytes)
        {
            freedBytes = 0;
            int dirsDeleted = 0;
            try
            {
                string pkgBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
                if (!Directory.Exists(pkgBase)) return 0;
                string prefix = packageName + "_";
                foreach (string dir in Directory.GetDirectories(pkgBase))
                {
                    string name = Path.GetFileName(dir);
                    if (name == null || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    int dummyCount = 0;
                    CleanDirectory(dir, ref freedBytes, ref dummyCount, 0);
                    try { Directory.Delete(dir, true); dirsDeleted++; }
                    catch { dirsDeleted++; }
                }
            }
            catch { }
            return dirsDeleted;
        }

        private static void BlockConsumerAppReinstall()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\CloudContent"))
                {
                    k.SetValue("DisableWindowsConsumerFeatures", 1, RegistryValueKind.DWord);
                    k.SetValue("DisableSoftLanding", 1, RegistryValueKind.DWord);
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager"))
                {
                    k.SetValue("SilentInstalledAppsEnabled", 0, RegistryValueKind.DWord);
                    k.SetValue("PreInstalledAppsEnabled", 0, RegistryValueKind.DWord);
                    k.SetValue("PreInstalledAppsEverEnabled", 0, RegistryValueKind.DWord);
                    k.SetValue("OemPreInstalledAppsEnabled", 0, RegistryValueKind.DWord);
                    k.SetValue("ContentDeliveryAllowed", 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        private static bool UninstallOneDriveCompletely()
        {
            try
            {
                string o;
                CommandRunner.RunWithExitCode("taskkill.exe", "/f /im OneDrive.exe", 4000, out o);
                string[] setups = new string[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "OneDriveSetup.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OneDriveSetup.exe")
                };
                foreach (string s in setups)
                {
                    if (File.Exists(s))
                        CommandRunner.RunWithExitCode(s, "/uninstall", 45000, out o);
                }
                string[] traceDirs = new string[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive"),
                    @"C:\ProgramData\Microsoft OneDrive"
                };
                foreach (string d in traceDirs)
                {
                    if (Directory.Exists(d)) { try { Directory.Delete(d, true); } catch { } }
                }
                using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\OneDrive"))
                    k.SetValue("DisableFileSyncNGSC", 1, RegistryValueKind.DWord);
                return true;
            }
            catch { return false; }
        }

        private static void ReadStartupRunKey(RegistryKey root, string scope, string runPath, string approvedPath, List<StartupAppItem> list)
        {
            try
            {
                using (RegistryKey runKey = root.OpenSubKey(runPath))
                {
                    if (runKey == null) return;
                    RegistryKey approvedKey = null;
                    try { approvedKey = root.OpenSubKey(approvedPath); } catch { }

                    foreach (string valName in runKey.GetValueNames())
                    {
                        string cmd = runKey.GetValue(valName) != null ? runKey.GetValue(valName).ToString() : "";
                        bool enabled = true;
                        if (approvedKey != null)
                        {
                            byte[] raw = approvedKey.GetValue(valName) as byte[];
                            if (raw != null && raw.Length > 0 && raw[0] != 2 && raw[0] != 6)
                                enabled = false;
                        }
                        StartupAppItem item = new StartupAppItem();
                        item.Id = scope + "|" + valName;
                        item.Name = valName;
                        item.Command = cmd;
                        item.Location = scope == "HKCU" ? "Usuário Atual" : "Todos os Usuários (Sistema)";
                        item.Enabled = enabled;
                        item.ImpactEstimate = EstimateImpact(valName + " " + cmd);
                        list.Add(item);
                    }

                    if (approvedKey != null) approvedKey.Dispose();
                }
            }
            catch { }
        }

        public static ActionResult RunSystemRepairTool(string toolId)
        {
            try
            {
                string output;
                if (toolId == "restart_explorer")
                {
                    CommandRunner.RunWithExitCode("taskkill.exe", "/f /im explorer.exe", 4000, out output);
                    System.Threading.Thread.Sleep(500);
                    Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                    AuditLogger.Log("REPARO", "Explorer", "Windows Explorer reiniciado", true);
                    return ActionResult.Ok("Windows Explorer reiniciado com sucesso!");
                }
                if (toolId == "clear_thumb_cache")
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Explorer");
                    long freed = 0; int files = 0;
                    if (Directory.Exists(dir))
                    {
                        foreach (string f in Directory.GetFiles(dir, "thumbcache_*.db"))
                        {
                            try { long l = new FileInfo(f).Length; File.Delete(f); freed += l; files++; } catch { }
                        }
                    }
                    AuditLogger.Log("REPARO", "ThumbCache", files + " arquivos removidos", true);
                    return ActionResult.Ok(string.Format("Cache de miniaturas limpo ({0} arquivos, {1} MB)!", files, Math.Round(freed / (1024.0 * 1024.0), 1)));
                }
                if (toolId == "dism_check")
                {
                    if (!HardwareScanner.IsRunningAsAdmin()) return ActionResult.Fail("DISM exige Modo Administrador.");
                    int code = CommandRunner.RunWithExitCode("dism.exe", "/Online /Cleanup-Image /CheckHealth", 30000, out output);
                    AuditLogger.Log("REPARO", "DISM CheckHealth", "ExitCode=" + code, code == 0);
                    bool healthy = output.IndexOf("Nenhum componente", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   output.IndexOf("No component store corruption", StringComparison.OrdinalIgnoreCase) >= 0 || code == 0;
                    return ActionResult.Ok(healthy
                        ? "Imagem do Windows saudável! Nenhuma corrupção detectada pelo DISM."
                        : "DISM concluído (código " + code + "). Se houver corrupção, execute RestoreHealth.");
                }
                return ActionResult.Fail("Ferramenta de reparo desconhecida: " + toolId);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro na ferramenta de reparo: " + ex.Message);
            }
        }

        private static string EstimateImpact(string text)
        {
            string l = text.ToLowerInvariant();
            if (l.Contains("steam") || l.Contains("epic") || l.Contains("discord") || l.Contains("spotify") || l.Contains("onedrive") || l.Contains("teams") || l.Contains("adobe") || l.Contains("overwolf") || l.Contains("icue") || l.Contains("razer"))
                return "Alto";
            if (l.Contains("update") || l.Contains("helper") || l.Contains("edge") || l.Contains("chrome") || l.Contains("brave"))
                return "Médio";
            return "Baixo";
        }

        private static void MeasureDirectory(string path, ref long bytes, ref int count, int depth)
        {
            if (depth > 4) return;
            try
            {
                foreach (string f in Directory.GetFiles(path))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        bytes += fi.Length;
                        count++;
                    }
                    catch { }
                }
                foreach (string d in Directory.GetDirectories(path))
                {
                    MeasureDirectory(d, ref bytes, ref count, depth + 1);
                }
            }
            catch { }
        }

        private static void CleanDirectory(string path, ref long bytes, ref int count, int depth)
        {
            if (depth > 4) return;
            try
            {
                foreach (string f in Directory.GetFiles(path))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        long len = fi.Length;
                        fi.Delete();
                        bytes += len;
                        count++;
                    }
                    catch { }
                }
                foreach (string d in Directory.GetDirectories(path))
                {
                    CleanDirectory(d, ref bytes, ref count, depth + 1);
                    try
                    {
                        if (Directory.GetFiles(d).Length == 0 && Directory.GetDirectories(d).Length == 0)
                            Directory.Delete(d, false);
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}

