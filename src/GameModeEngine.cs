using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace VeloxOptimizer
{
    public static class GameModeEngine
    {
        private static object _lock = new object();
        private static System.Threading.Timer _monitorTimer;
        private static string _previousPowerPlanGuid = "";
        private static bool _activatedByAutoDetect = false;

        public static bool IsActive { get; private set; }
        public static bool AutoDetectEnabled { get; private set; }
        public static string DetectedGameName { get; private set; }
        public static string ActivatedAt { get; private set; }
        public static bool AutoIslcEnabled { get; private set; }
        public static int AutoIslcThresholdMb { get; private set; }
        public static int AutoIslcCleanCount { get; private set; }
        public static double AutoIslcTotalFreedMb { get; private set; }
        public static string AutoAudioProfile { get; private set; }
        private static string _previousAudioProfile = "";
        private static DateTime _lastIslcRun = DateTime.MinValue;

        private static List<string> _watchedGames = new List<string>
        {
            "VALORANT-Win64-Shipping", "cs2", "csgo", "FortniteClient-Win64-Shipping",
            "League of Legends", "GTA5", "FiveM_GTAProcess", "r5apex", "cod", "Overwatch",
            "TslGame", "dota2", "RocketLeague", "RainbowSix", "eldenring", "Cyberpunk2077",
            "EscapeFromTarkov", "javaw", "Minecraft.Windows", "FC24", "FC25", "bf2042",
            "BaldursGate3", "bg3", "Helldivers2", "Marvel-Win64-Shipping", "Deadlock"
        };

        private static string GamesFilePath
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "watched_games.json");
            }
        }

        private static string ConfigFilePath
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "gamemode_config.json");
            }
        }

        public static void Initialize()
        {
            LoadWatchedGames();
            AutoDetectEnabled = false;
            AutoIslcEnabled = false;
            AutoIslcThresholdMb = 2048;
            AutoAudioProfile = "none";
            LoadConfig();
            DetectedGameName = "";
            _monitorTimer = new System.Threading.Timer(MonitorCallback, null, 4000, 4000);
        }

        public static ActionResult SetAutoIslc(bool enabled, int thresholdMb)
        {
            AutoIslcEnabled = enabled;
            if (thresholdMb >= 512 && thresholdMb <= 16384) AutoIslcThresholdMb = thresholdMb;
            SaveConfig();
            AuditLogger.Log("AUTO_ISLC", enabled ? "Ativado" : "Desativado", "Limite RAM livre: " + AutoIslcThresholdMb + " MB", true);
            return ActionResult.Ok(enabled
                ? string.Format("Auto-Limpeza de RAM (Estilo ISLC) ativada! Limpará automaticamente sempre que a RAM livre cair abaixo de {0} MB.", AutoIslcThresholdMb)
                : "Auto-Limpeza de RAM (ISLC) pausada.");
        }

        public static List<string> GetWatchedGames()
        {
            lock (_lock)
            {
                return new List<string>(_watchedGames);
            }
        }

        public static ActionResult AddWatchedGame(string procName)
        {
            if (string.IsNullOrWhiteSpace(procName))
                return ActionResult.Fail("Informe o nome do executável do jogo (ex: cs2 ou valorant).");

            string clean = procName.Trim();
            if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                clean = clean.Substring(0, clean.Length - 4);

            lock (_lock)
            {
                if (!_watchedGames.Any(g => g.Equals(clean, StringComparison.OrdinalIgnoreCase)))
                {
                    _watchedGames.Insert(0, clean);
                    SaveWatchedGames();
                }
            }
            AuditLogger.Log("GAME_MODE", clean, "Jogo adicionado à lista de detecção automática", true);
            return ActionResult.Ok("'" + clean + "' adicionado ao Auto-Detector de Jogos!");
        }

        public static ActionResult SetAutoAudioProfile(string profileId)
        {
            string p = (profileId ?? "none").Trim().ToLowerInvariant();
            if (p != "none" && p != "pubg_boost" && p != "pubg_turbo" && p != "pubg_extremo" && p != "custom")
                p = "none";
            AutoAudioProfile = p;
            SaveConfig();
            AuditLogger.Log("GAME_AUDIO", p, "Perfil de áudio automático no Modo Jogo atualizado", true);
            return ActionResult.Ok(p == "none"
                ? "Troca automática de áudio no Modo Jogo desativada."
                : "Modo Jogo ativará automaticamente o perfil de áudio '" + p + "' e voltará para Normal ao sair!");
        }

        public static ActionResult SetAutoDetect(bool enabled)
        {
            AutoDetectEnabled = enabled;
            SaveConfig();
            AuditLogger.Log("GAME_MODE", "AutoDetect", enabled ? "Ativado" : "Desativado", true);
            return ActionResult.Ok(enabled ? "Auto-Detector de Jogos ativado! O gg otimizará automaticamente quando você abrir um jogo." : "Auto-Detector de Jogos pausado.");
        }

        public static ActionResult Activate(string gameLabel, bool autoTriggered)
        {
            lock (_lock)
            {
                if (IsActive) return ActionResult.Ok("Modo Jogo gg já está ativo.");

                string guid, name;
                HardwareScanner.GetActivePowerPlan(out guid, out name);
                _previousPowerPlanGuid = guid;

                // Switch to High Performance if admin
                if (HardwareScanner.IsRunningAsAdmin())
                {
                    string outStr;
                    CommandRunner.RunWithExitCode("powercfg", "/setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", 4000, out outStr);
                }

                // Flush DNS & Standby RAM + Engage 0.5ms Timer Resolution
                CommandRunner.Run("ipconfig", "/flushdns", 3000);
                CleanerEngine.FlushStandbyMemory();
                InputLatencyEngine.SetTimerBoost(true);

                // Auto-switch Equalizer APO audio profile if configured
                if (!string.IsNullOrEmpty(AutoAudioProfile) && AutoAudioProfile != "none")
                {
                    _previousAudioProfile = AudioEngine.ReadActiveProfile();
                    AudioEngine.SetProfile(AutoAudioProfile);
                }

                // Boost detected game process priority if found
                if (!string.IsNullOrEmpty(gameLabel))
                {
                    try
                    {
                        Process[] procs = Process.GetProcessesByName(gameLabel);
                        foreach (Process p in procs)
                        {
                            try { p.PriorityClass = ProcessPriorityClass.High; } catch { }
                            finally { p.Dispose(); }
                        }
                    }
                    catch { }
                }

                IsActive = true;
                _activatedByAutoDetect = autoTriggered;
                DetectedGameName = string.IsNullOrEmpty(gameLabel) ? "Sessão Manual" : gameLabel;
                ActivatedAt = DateTime.Now.ToString("HH:mm:ss");

                AuditLogger.Log("MODO_JOGO_ON", DetectedGameName, "RAM otimizada, DNS limpo e energia focada em performance", true);
                return ActionResult.Ok("Modo Jogo gg ativado! Memória liberada, DNS limpo e prioridade focada em jogos.");
            }
        }

        public static ActionResult Deactivate()
        {
            lock (_lock)
            {
                if (!IsActive) return ActionResult.Ok("Modo Jogo já está desativado.");

                if (HardwareScanner.IsRunningAsAdmin() && !string.IsNullOrEmpty(_previousPowerPlanGuid))
                {
                    string outStr;
                    CommandRunner.RunWithExitCode("powercfg", "/setactive " + _previousPowerPlanGuid, 4000, out outStr);
                }

                IsActive = false;
                _activatedByAutoDetect = false;
                DetectedGameName = "";
                ActivatedAt = "";
                InputLatencyEngine.SetTimerBoost(false);
                if (!string.IsNullOrEmpty(AutoAudioProfile) && AutoAudioProfile != "none")
                {
                    string restoreTo = (!string.IsNullOrEmpty(_previousAudioProfile) && _previousAudioProfile != "none") ? _previousAudioProfile : "normal";
                    AudioEngine.SetProfile(restoreTo);
                    _previousAudioProfile = "";
                }

                AuditLogger.Log("MODO_JOGO_OFF", "Sistema", "Condições normais de energia restauradas", true);
                return ActionResult.Ok("Modo Jogo encerrado! Sistema restaurado às configurações anteriores.");
            }
        }

        public static Dictionary<string, object> GetStatus()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["active"] = IsActive;
            d["autoDetect"] = AutoDetectEnabled;
            d["detectedGame"] = DetectedGameName;
            d["activatedAt"] = ActivatedAt;
            d["watchedGames"] = GetWatchedGames();
            d["autoIslcEnabled"] = AutoIslcEnabled;
            d["autoIslcThresholdMb"] = AutoIslcThresholdMb;
            d["autoIslcCleanCount"] = AutoIslcCleanCount;
            d["autoIslcTotalFreedMb"] = Math.Round(AutoIslcTotalFreedMb, 0);
            d["autoAudioProfile"] = AutoAudioProfile ?? "none";
            return d;
        }

        private static void MonitorCallback(object state)
        {
            try
            {
                if (AutoIslcEnabled && (DateTime.Now - _lastIslcRun).TotalSeconds >= 15)
                {
                    LiveTelemetry tel = HardwareScanner.GetLiveTelemetry();
                    double availMb = tel.RamAvailableGb * 1024.0;
                    if (availMb > 0 && availMb < AutoIslcThresholdMb)
                    {
                        _lastIslcRun = DateTime.Now;
                        ActionResult r = CleanerEngine.FlushStandbyMemory();
                        AutoIslcCleanCount++;
                        Dictionary<string, object> data = r.Data as Dictionary<string, object>;
                        if (data != null && data.ContainsKey("freedMb"))
                        {
                            try { AutoIslcTotalFreedMb += Convert.ToDouble(data["freedMb"]); } catch { }
                        }
                    }
                }
            }
            catch { }

            if (!AutoDetectEnabled) return;
            try
            {
                string runningGame = FindRunningWatchedGame();
                if (!string.IsNullOrEmpty(runningGame) && !IsActive)
                {
                    Activate(runningGame, true);
                }
                else if (string.IsNullOrEmpty(runningGame) && IsActive && _activatedByAutoDetect)
                {
                    Deactivate();
                }
            }
            catch { }
        }

        private static string FindRunningWatchedGame()
        {
            List<string> watchList = GetWatchedGames();
            HashSet<string> running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                try { running.Add(p.ProcessName); }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            foreach (string g in watchList)
            {
                if (running.Contains(g)) return g;
            }
            return "";
        }

        private static void LoadWatchedGames()
        {
            try
            {
                if (!File.Exists(GamesFilePath)) return;
                string json = File.ReadAllText(GamesFilePath, System.Text.Encoding.UTF8);
                List<string> loaded = JsonHelper.Deserialize<List<string>>(json);
                if (loaded != null && loaded.Count > 0) _watchedGames = loaded;
            }
            catch { }
        }

        private static void SaveWatchedGames()
        {
            try
            {
                File.WriteAllText(GamesFilePath, JsonHelper.Serialize(_watchedGames), System.Text.Encoding.UTF8);
            }
            catch { }
        }

        private static void LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigFilePath)) return;
                string json = File.ReadAllText(ConfigFilePath, System.Text.Encoding.UTF8);
                Dictionary<string, object> d = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                if (d == null) return;
                if (d.ContainsKey("autoDetect") && d["autoDetect"] != null) AutoDetectEnabled = Convert.ToBoolean(d["autoDetect"]);
                if (d.ContainsKey("autoIslcEnabled") && d["autoIslcEnabled"] != null) AutoIslcEnabled = Convert.ToBoolean(d["autoIslcEnabled"]);
                if (d.ContainsKey("autoIslcThresholdMb") && d["autoIslcThresholdMb"] != null)
                {
                    int th = Convert.ToInt32(d["autoIslcThresholdMb"]);
                    if (th >= 512 && th <= 16384) AutoIslcThresholdMb = th;
                }
                if (d.ContainsKey("autoAudioProfile") && d["autoAudioProfile"] != null)
                    AutoAudioProfile = d["autoAudioProfile"].ToString();
            }
            catch { }
        }

        private static void SaveConfig()
        {
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["autoDetect"] = AutoDetectEnabled;
                d["autoIslcEnabled"] = AutoIslcEnabled;
                d["autoIslcThresholdMb"] = AutoIslcThresholdMb;
                d["autoAudioProfile"] = AutoAudioProfile ?? "none";
                File.WriteAllText(ConfigFilePath, JsonHelper.Serialize(d), System.Text.Encoding.UTF8);
            }
            catch { }
        }
    }
}

