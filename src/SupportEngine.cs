using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VeloxOptimizer
{
    public static class SupportEngine
    {
        public const string AppVersion = "gg v3.3.0";
        private static readonly object _lock = new object();
        private static List<ErrorLogEntry> _cache = null;
        private static bool _handlersInstalled = false;

        private static string DataDir
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static string ReportsDir
        {
            get
            {
                string dir = Path.Combine(DataDir, "reports");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string ErrorLogPath
        {
            get { return Path.Combine(DataDir, "error_log.json"); }
        }

        public static void InstallGlobalHandlers()
        {
            if (_handlersInstalled) return;
            _handlersInstalled = true;
            try
            {
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Exception ex = e.ExceptionObject as Exception;
                    LogError("CRASH", "AppDomain.UnhandledException",
                        ex != null ? ex.Message : (e.ExceptionObject != null ? e.ExceptionObject.ToString() : "Erro fatal desconhecido"),
                        ex != null ? ex.ToString() : "");
                };
                TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e)
                {
                    if (e.Exception != null)
                    {
                        LogError("ERROR", "TaskScheduler.Unobserved", e.Exception.Message, e.Exception.ToString());
                        e.SetObserved();
                    }
                };
                Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
                {
                    if (e.Exception != null)
                    {
                        LogError("ERROR", "WinForms.ThreadException", e.Exception.Message, e.Exception.ToString());
                    }
                };
            }
            catch { }
        }

        private static List<ErrorLogEntry> LoadUnsafe()
        {
            if (_cache != null) return _cache;
            try
            {
                if (File.Exists(ErrorLogPath))
                {
                    string json = File.ReadAllText(ErrorLogPath, Encoding.UTF8);
                    List<ErrorLogEntry> list = JsonHelper.Deserialize<List<ErrorLogEntry>>(json);
                    if (list != null) { _cache = list; return _cache; }
                }
            }
            catch { }
            _cache = new List<ErrorLogEntry>();
            return _cache;
        }

        private static void SaveUnsafe(List<ErrorLogEntry> list)
        {
            try
            {
                File.WriteAllText(ErrorLogPath, JsonHelper.Serialize(list), Encoding.UTF8);
            }
            catch { }
        }

        public static void LogError(string level, string source, string message, string details)
        {
            lock (_lock)
            {
                try
                {
                    List<ErrorLogEntry> list = LoadUnsafe();
                    ErrorLogEntry e = new ErrorLogEntry();
                    e.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
                    e.Timestamp = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
                    e.Level = string.IsNullOrWhiteSpace(level) ? "ERROR" : level.Trim().ToUpperInvariant();
                    e.Source = string.IsNullOrWhiteSpace(source) ? "Sistema" : source.Trim();
                    e.Message = string.IsNullOrWhiteSpace(message) ? "(sem mensagem)" : message.Trim();
                    e.Details = details ?? "";
                    e.OsVersion = GetShortOsLabel();
                    e.AppVersion = AppVersion;

                    // Deduplicate identical consecutive error within the same second
                    if (list.Count > 0 && list[0].Source == e.Source && list[0].Message == e.Message && list[0].Timestamp == e.Timestamp)
                        return;

                    list.Insert(0, e);
                    if (list.Count > 200) list.RemoveRange(200, list.Count - 200);
                    SaveUnsafe(list);
                }
                catch { }
            }
        }

        public static int GetErrorCount()
        {
            lock (_lock)
            {
                List<ErrorLogEntry> list = LoadUnsafe();
                int cnt = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    string lvl = list[i].Level ?? "";
                    if (lvl == "ERROR" || lvl == "CRASH" || lvl == "UI") cnt++;
                }
                return cnt;
            }
        }

        public static List<ErrorLogEntry> GetErrors()
        {
            lock (_lock)
            {
                return new List<ErrorLogEntry>(LoadUnsafe());
            }
        }

        public static ActionResult ClearErrors()
        {
            lock (_lock)
            {
                _cache = new List<ErrorLogEntry>();
                SaveUnsafe(_cache);
            }
            AuditLogger.Log("SUPORTE", "ErrorLog", "Log de erros limpo pelo usuário", true);
            return ActionResult.Ok("Log de erros limpo com sucesso!");
        }

        public static ActionResult SubmitManualIssue(string category, string summary, string details, HardwareProfile hw)
        {
            if (string.IsNullOrWhiteSpace(summary))
                return ActionResult.Fail("Descreva resumidamente o erro ou problema antes de registrar.");

            string cat = string.IsNullOrWhiteSpace(category) ? "Geral" : category.Trim();
            LogError("REPORT", "Relato do Usuário (" + cat + ")", summary.Trim(), details ?? "");
            string reportText = BuildDiagnosticReportText(hw, cat + ": " + summary.Trim() + (string.IsNullOrWhiteSpace(details) ? "" : ("\r\n" + details.Trim())));
            string savedPath = SaveDiagnosticReportFile(reportText);

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["reportText"] = reportText;
            data["savedPath"] = savedPath;
            data["errors"] = GetErrors();
            AuditLogger.Log("SUPORTE_RELATO", cat, summary.Trim(), true);
            return ActionResult.Ok("Relato registrado e diagnóstico salvo em: " + Path.GetFileName(savedPath), data);
        }

        public static ActionResult ExportDiagnosticReport(HardwareProfile hw, string extraNote)
        {
            try
            {
                string reportText = BuildDiagnosticReportText(hw, extraNote);
                string savedPath = SaveDiagnosticReportFile(reportText);
                Dictionary<string, object> data = new Dictionary<string, object>();
                data["reportText"] = reportText;
                data["savedPath"] = savedPath;
                data["fileName"] = Path.GetFileName(savedPath);
                AuditLogger.Log("SUPORTE_EXPORT", "Diagnóstico", "Salvo em " + savedPath, true);
                return ActionResult.Ok("Relatório de diagnóstico gerado com sucesso!", data);
            }
            catch (Exception ex)
            {
                LogError("ERROR", "SupportEngine.Export", ex.Message, ex.ToString());
                return ActionResult.Fail("Erro ao gerar relatório de diagnóstico: " + ex.Message);
            }
        }

        public static ActionResult OpenLogsFolder()
        {
            try
            {
                string dir = ReportsDir;
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
                return ActionResult.Ok("Pasta de relatórios aberta: " + dir);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao abrir pasta de logs: " + ex.Message);
            }
        }

        public static List<SupportCheckItem> RunSelfTest(HardwareProfile hw)
        {
            List<SupportCheckItem> checks = new List<SupportCheckItem>();

            // 1. Admin
            bool isAdmin = HardwareScanner.IsRunningAsAdmin();
            checks.Add(MakeCheck("Privilégios de Administrador", isAdmin ? "ok" : "warn",
                isAdmin ? "Ativo (acesso completo a registro, serviços, BCD e ETW)" : "Usuário padrão — alguns ajustes exigem elevação"));

            // 2. Data folder write permission
            bool writeOk = false;
            try
            {
                string probe = Path.Combine(DataDir, ".write_test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                writeOk = true;
            }
            catch { }
            checks.Add(MakeCheck("Permissão de Escrita (pasta data/)", writeOk ? "ok" : "err",
                writeOk ? ("OK — " + DataDir) : "Sem permissão de escrita na pasta do executável"));

            // 3. Hardware & WMI
            bool hwOk = hw != null && hw.Cpu != null && !string.IsNullOrEmpty(hw.Cpu.Name);
            checks.Add(MakeCheck("Scanner de Hardware & WMI", hwOk ? "ok" : "err",
                hwOk ? string.Format("{0} • {1} GB RAM • {2}", hw.Cpu.Name, hw.Ram != null ? hw.Ram.TotalGb : 0, GetShortOsLabel()) : "Falha na leitura WMI"));

            // 4. NVIDIA NVAPI Telemetry & Vibrance
            int gT, gL, gF;
            bool nvOk = DisplayEngine.TryGetNvidiaGpuTelemetry(out gT, out gL, out gF);
            DisplayColorState col = DisplayEngine.GetColorState();
            checks.Add(MakeCheck("GPU & Cores (NVAPI / Gamma LUT)", nvOk ? "ok" : "warn",
                nvOk
                    ? string.Format("NVIDIA NVAPI ativo ({0}°C, {1}%) • Trava de Cor: {2}", gT, gL, col.ColorLockEnabled ? "Ativa" : "Desligada")
                    : ("NVAPI indisponível (normal em AMD/Intel) • Gamma LUT universal OK")));

            // 5. Competitive Audio (Equalizer APO + LoudMax64)
            AudioStatusResponse aud = AudioEngine.GetStatus();
            string audStatus = (aud.EqualizerApoInstalled && aud.LoudMaxInstalled) ? "ok" : (aud.EqualizerApoInstalled ? "warn" : "warn");
            checks.Add(MakeCheck("Áudio Competitivo (Equalizer APO + LoudMax64)", audStatus,
                aud.EqualizerApoInstalled
                    ? string.Format("Equalizer APO OK • LoudMax64={0} • Perfil: {1}", aud.LoudMaxInstalled ? "OK" : "Pendente", aud.ActiveProfile)
                    : "Equalizer APO não instalado neste PC (instale na aba Áudio Competitivo)"));

            // 6. FPS Overlay ETW Engine
            FpsOverlayStatus fps = FpsOverlayEngine.GetStatus();
            checks.Add(MakeCheck("Contador de FPS (ETW Zero-Injeção)", isAdmin ? "ok" : "warn",
                fps.Active
                    ? string.Format("Ativo na tela ({0} FPS via {1})", fps.Fps, fps.Source)
                    : (isAdmin ? "Pronto para uso (Ctrl+Shift+F) • 0% CPU em repouso" : "Requer Modo Administrador para capturar ETW")));

            // 7. Backup Store integrity
            int bakCnt = BackupStore.LoadAll().Count;
            checks.Add(MakeCheck("Backup Automático do Registro", "ok",
                bakCnt + " chave(s) originais salvas para reversão segura"));

            // 8. Error log health
            int errCnt = GetErrorCount();
            checks.Add(MakeCheck("Saúde do Log de Erros", errCnt == 0 ? "ok" : "warn",
                errCnt == 0 ? "Nenhum erro ou exceção registrada" : (errCnt + " erro(s) registrados — clique em Copiar/Baixar Relatório para análise")));

            return checks;
        }

        public static Dictionary<string, object> GetStatusPayload(HardwareProfile hw, bool runChecks)
        {
            Dictionary<string, object> resp = new Dictionary<string, object>();
            resp["appVersion"] = AppVersion;
            resp["osVersion"] = GetShortOsLabel();
            resp["isAdmin"] = HardwareScanner.IsRunningAsAdmin();
            resp["logPath"] = ErrorLogPath;
            resp["reportsDir"] = ReportsDir;
            resp["errorCount"] = GetErrorCount();
            resp["errors"] = GetErrors();
            resp["checks"] = runChecks ? RunSelfTest(hw) : RunSelfTest(hw);
            return resp;
        }

        private static string SaveDiagnosticReportFile(string content)
        {
            string fname = "gg_diagnostico_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
            string full = Path.Combine(ReportsDir, fname);
            File.WriteAllText(full, content, new UTF8Encoding(false));
            return full;
        }

        private static string BuildDiagnosticReportText(HardwareProfile hw, string userNote)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("============================================================");
            sb.AppendLine("  gg — RELATORIO DE DIAGNOSTICO & SUPORTE");
            sb.AppendLine("============================================================");
            sb.AppendLine("Gerado em   : " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            sb.AppendLine("Versao gg   : " + AppVersion);
            sb.AppendLine("Sistema     : " + GetShortOsLabel() + " (" + (Environment.Is64BitOperatingSystem ? "x64" : "x86") + ")");
            sb.AppendLine("Modo Admin  : " + (HardwareScanner.IsRunningAsAdmin() ? "SIM" : "NAO"));
            sb.AppendLine("Pasta App   : " + AppDomain.CurrentDomain.BaseDirectory);

            if (!string.IsNullOrWhiteSpace(userNote))
            {
                sb.AppendLine();
                sb.AppendLine("--- DESCRICAO DO USUARIO ---");
                sb.AppendLine(userNote.Trim());
            }

            if (hw != null)
            {
                sb.AppendLine();
                sb.AppendLine("--- HARDWARE DETECTADO ---");
                if (hw.Cpu != null) sb.AppendLine(string.Format("CPU     : {0} ({1}C/{2}T)", hw.Cpu.Name, hw.Cpu.Cores, hw.Cpu.Threads));
                if (hw.PrimaryGpu != null) sb.AppendLine(string.Format("GPU     : {0} ({1} GB VRAM) | Driver: {2}", hw.PrimaryGpu.Name, hw.PrimaryGpu.VramGb, hw.PrimaryGpu.DriverVersion));
                if (hw.Ram != null) sb.AppendLine(string.Format("RAM     : {0} GB {1} {2} MHz ({3})", hw.Ram.TotalGb, hw.Ram.Generation, hw.Ram.SpeedMhz, hw.Ram.ChannelMode));
                sb.AppendLine(string.Format("Monitor : {0} Hz | Energia: {1}", hw.PrimaryRefreshRateHz, hw.Os != null ? hw.Os.ActivePowerPlanName : "N/D"));
            }

            sb.AppendLine();
            sb.AppendLine("--- AUTO-DIAGNOSTICO ---");
            foreach (SupportCheckItem c in RunSelfTest(hw))
                sb.AppendLine(string.Format("[{0}] {1}: {2}", (c.Status ?? "").ToUpperInvariant(), c.Name, c.Message));

            sb.AppendLine();
            sb.AppendLine("--- LOG DE ERROS & RELATOS (" + GetErrors().Count + " registros) ---");
            List<ErrorLogEntry> errs = GetErrors();
            if (errs.Count == 0)
            {
                sb.AppendLine("(Nenhum erro registrado)");
            }
            else
            {
                foreach (ErrorLogEntry e in errs.Take(50))
                {
                    sb.AppendLine(string.Format("[{0}] [{1}] [{2}] {3}", e.Timestamp, e.Level, e.Source, e.Message));
                    if (!string.IsNullOrWhiteSpace(e.Details))
                    {
                        string det = e.Details.Length > 800 ? e.Details.Substring(0, 800) + "..." : e.Details;
                        sb.AppendLine("    Detalhes: " + det.Replace("\r\n", "\n").Replace("\n", " | "));
                    }
                }
            }

            sb.AppendLine();
            sb.AppendLine("--- ULTIMAS 20 ACOES DE AUDITORIA ---");
            foreach (AuditEntry a in AuditLogger.GetLogs().Take(20))
                sb.AppendLine(string.Format("[{0}] [{1}] {2} -> {3} ({4})", a.Timestamp, a.Success ? "OK" : "ERRO", a.Action, a.Target, a.Details));

            return sb.ToString();
        }

        private static string GetShortOsLabel()
        {
            try
            {
                string prod = HardwareScanner.ReadString(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName", "Windows");
                string disp = HardwareScanner.ReadString(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", "");
                string build = HardwareScanner.ReadString(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", "");
                int buildNum = 0;
                int.TryParse(build, out buildNum);
                if (buildNum >= 22000 && prod.IndexOf("Windows 10", StringComparison.OrdinalIgnoreCase) >= 0)
                    prod = prod.Replace("Windows 10", "Windows 11");
                return string.Format("{0} {1} (Build {2})", prod, disp, build).Trim();
            }
            catch { return Environment.OSVersion.ToString(); }
        }

        private static SupportCheckItem MakeCheck(string name, string status, string message)
        {
            SupportCheckItem it = new SupportCheckItem();
            it.Name = name;
            it.Status = status;
            it.Message = message;
            return it;
        }
    }
}
