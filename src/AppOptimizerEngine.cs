using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public class AppOptItem
    {
        public string Id { get; set; }
        public string AppName { get; set; }
        public string Category { get; set; }
        public bool IsInstalled { get; set; }
        public bool IsRunning { get; set; }
        public string InstallPath { get; set; }
        public double CacheSizeMb { get; set; }
        public bool AutoStartDisabled { get; set; }
        public bool HardwareAccelDisabled { get; set; }
        public bool BackgroundDisabled { get; set; }
        public string StatusSummary { get; set; }
        public List<string> ProcessNames { get; set; }

        public AppOptItem()
        {
            ProcessNames = new List<string>();
        }
    }

    public class AppsOptimizerStatus
    {
        public List<AppOptItem> Apps { get; set; }
        public bool AudioDuckingDisabled { get; set; }
        public bool BrowserBgPolicyDisabled { get; set; }
        public double TotalCacheMb { get; set; }
        public int InstalledCount { get; set; }
        public int RunningCount { get; set; }

        public AppsOptimizerStatus()
        {
            Apps = new List<AppOptItem>();
        }
    }

    public static class AppOptimizerEngine
    {
        private static string LocalAppData { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        private static string RoamingAppData { get { return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } }

        public static AppsOptimizerStatus GetStatus()
        {
            AppsOptimizerStatus st = new AppsOptimizerStatus();
            st.AudioDuckingDisabled = HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 0) == 3;
            st.BrowserBgPolicyDisabled = IsBrowserBgPolicyApplied();

            st.Apps.Add(InspectSteam());
            st.Apps.Add(InspectDiscord());
            st.Apps.Add(InspectEpicGames());
            st.Apps.Add(InspectSpotify());
            st.Apps.Add(InspectBrowsers());
            st.Apps.Add(InspectOtherLaunchers());

            foreach (AppOptItem a in st.Apps)
            {
                if (a.IsInstalled) st.InstalledCount++;
                if (a.IsRunning) st.RunningCount++;
                st.TotalCacheMb += a.CacheSizeMb;
            }
            st.TotalCacheMb = Math.Round(st.TotalCacheMb, 1);
            return st;
        }

        private static bool IsAnyProcessRunning(params string[] names)
        {
            foreach (string n in names)
            {
                try
                {
                    Process[] ps = Process.GetProcessesByName(n);
                    bool any = ps.Length > 0;
                    foreach (Process p in ps) try { p.Dispose(); } catch { }
                    if (any) return true;
                }
                catch { }
            }
            return false;
        }

        private static double MeasureDirsMb(params string[] dirs)
        {
            long bytes = 0;
            foreach (string dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                MeasureDirRec(dir, ref bytes, 0);
            }
            return Math.Round(bytes / (1024.0 * 1024.0), 1);
        }

        private static void MeasureDirRec(string path, ref long bytes, int depth)
        {
            if (depth > 4) return;
            try
            {
                foreach (string f in Directory.GetFiles(path))
                {
                    try { bytes += new FileInfo(f).Length; } catch { }
                }
                foreach (string d in Directory.GetDirectories(path))
                {
                    MeasureDirRec(d, ref bytes, depth + 1);
                }
            }
            catch { }
        }

        private static long CleanDirs(params string[] dirs)
        {
            long freed = 0;
            foreach (string dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                CleanDirRec(dir, ref freed, 0);
            }
            return freed;
        }

        private static void CleanDirRec(string path, ref long freed, int depth)
        {
            if (depth > 4) return;
            try
            {
                foreach (string f in Directory.GetFiles(path))
                {
                    try
                    {
                        long len = new FileInfo(f).Length;
                        File.Delete(f);
                        freed += len;
                    }
                    catch { }
                }
                foreach (string d in Directory.GetDirectories(path))
                {
                    CleanDirRec(d, ref freed, depth + 1);
                    try { if (Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d); } catch { }
                }
            }
            catch { }
        }

        private static bool IsRunKeyAbsent(string valueName)
        {
            string v = HardwareScanner.ReadString(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", valueName, "");
            return string.IsNullOrWhiteSpace(v);
        }

        private static void RemoveRunKeyMatching(params string[] needles)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k == null) return;
                    foreach (string name in k.GetValueNames())
                    {
                        string val = (k.GetValue(name) ?? "").ToString();
                        string comb = (name + " " + val).ToLowerInvariant();
                        foreach (string needle in needles)
                        {
                            if (comb.Contains(needle.ToLowerInvariant()))
                            {
                                BackupStore.SaveOriginalIfAbsent("run_hkcu_" + name, val);
                                k.DeleteValue(name, false);
                                break;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // --- 1. STEAM ---
        private static string FindSteamPath()
        {
            string p = HardwareScanner.ReadString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath", "");
            if (!string.IsNullOrWhiteSpace(p)) p = p.Replace('/', '\\');
            if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return p;
            string p2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            if (Directory.Exists(p2)) return p2;
            string p3 = @"C:\Steam";
            if (Directory.Exists(p3)) return p3;
            return "";
        }

        private static AppOptItem InspectSteam()
        {
            string dir = FindSteamPath();
            AppOptItem it = new AppOptItem();
            it.Id = "steam";
            it.AppName = "Steam";
            it.Category = "Launcher";
            it.InstallPath = dir;
            it.IsInstalled = !string.IsNullOrEmpty(dir);
            it.ProcessNames = new List<string> { "steam", "steamwebhelper" };
            it.IsRunning = IsAnyProcessRunning("steam", "steamwebhelper");
            it.AutoStartDisabled = IsRunKeyAbsent("Steam");

            if (it.IsInstalled)
            {
                it.CacheSizeMb = MeasureDirsMb(
                    Path.Combine(LocalAppData, @"Steam\htmlcache"),
                    Path.Combine(dir, @"appcache\httpcache"),
                    Path.Combine(dir, @"depotcache"),
                    Path.Combine(dir, @"logs"));
                int gpuOff = HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Valve\Steam", "GPUAccelWebViewsV3", 1);
                it.HardwareAccelDisabled = (gpuOff == 0);
                it.StatusSummary = string.Format("Auto-Start: {0}  •  GPU WebViews: {1}  •  Cache: {2:0.0} MB",
                    it.AutoStartDisabled ? "OFF" : "ON", it.HardwareAccelDisabled ? "OFF (Leve)" : "ON", it.CacheSizeMb);
            }
            else it.StatusSummary = "Steam não detectada neste PC.";
            return it;
        }

        // --- 2. DISCORD ---
        private static string FindDiscordSettingsDir()
        {
            foreach (string name in new string[] { "discord", "discordptb", "discordcanary" })
            {
                string d = Path.Combine(RoamingAppData, name);
                if (Directory.Exists(d)) return d;
            }
            return "";
        }

        private static AppOptItem InspectDiscord()
        {
            string dir = FindDiscordSettingsDir();
            AppOptItem it = new AppOptItem();
            it.Id = "discord";
            it.AppName = "Discord";
            it.Category = "Comunicação";
            it.InstallPath = dir;
            it.IsInstalled = !string.IsNullOrEmpty(dir);
            it.ProcessNames = new List<string> { "Discord", "DiscordPTB", "DiscordCanary" };
            it.IsRunning = IsAnyProcessRunning("Discord", "DiscordPTB", "DiscordCanary");
            it.AutoStartDisabled = IsRunKeyAbsent("Discord") && IsRunKeyAbsent("com.squirrel.Discord.Discord");

            if (it.IsInstalled)
            {
                it.CacheSizeMb = MeasureDirsMb(
                    Path.Combine(dir, "Cache"),
                    Path.Combine(dir, "Code Cache"),
                    Path.Combine(dir, "GPUCache"),
                    Path.Combine(dir, "Crashpad"));

                string setFile = Path.Combine(dir, "settings.json");
                bool hwOff = false;
                if (File.Exists(setFile))
                {
                    try
                    {
                        string txt = File.ReadAllText(setFile, Encoding.UTF8);
                        hwOff = txt.IndexOf("\"enableHardwareAcceleration\": false", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                txt.IndexOf("\"enableHardwareAcceleration\":false", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                    catch { }
                }
                it.HardwareAccelDisabled = hwOff;
                it.StatusSummary = string.Format("Aceleração GPU: {0}  •  Auto-Start: {1}  •  Cache: {2:0.0} MB",
                    hwOff ? "OFF (Zero Stutter)" : "ON", it.AutoStartDisabled ? "OFF" : "ON", it.CacheSizeMb);
            }
            else it.StatusSummary = "Discord não detectado neste PC.";
            return it;
        }

        // --- 3. EPIC GAMES ---
        private static string FindEpicPath()
        {
            string d1 = Path.Combine(LocalAppData, "EpicGamesLauncher");
            if (Directory.Exists(d1)) return d1;
            string d2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Epic Games");
            if (Directory.Exists(d2)) return d2;
            return "";
        }

        private static AppOptItem InspectEpicGames()
        {
            string dir = FindEpicPath();
            AppOptItem it = new AppOptItem();
            it.Id = "epic";
            it.AppName = "Epic Games Launcher";
            it.Category = "Launcher";
            it.InstallPath = dir;
            it.IsInstalled = !string.IsNullOrEmpty(dir);
            it.ProcessNames = new List<string> { "EpicGamesLauncher", "EpicWebHelper" };
            it.IsRunning = IsAnyProcessRunning("EpicGamesLauncher", "EpicWebHelper");
            it.AutoStartDisabled = IsRunKeyAbsent("EpicGamesLauncher");

            if (it.IsInstalled)
            {
                List<string> cacheDirs = new List<string>();
                string saved = Path.Combine(LocalAppData, @"EpicGamesLauncher\Saved");
                if (Directory.Exists(saved))
                {
                    cacheDirs.Add(Path.Combine(saved, "Logs"));
                    cacheDirs.Add(Path.Combine(saved, "webcache"));
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(saved, "webcache*"))
                            cacheDirs.Add(sub);
                    }
                    catch { }
                }
                it.CacheSizeMb = MeasureDirsMb(cacheDirs.ToArray());
                it.StatusSummary = string.Format("Auto-Start: {0}  •  WebCache: {1:0.0} MB  •  EpicWebHelper: {2}",
                    it.AutoStartDisabled ? "OFF" : "ON", it.CacheSizeMb, it.IsRunning ? "Ativo na RAM" : "Fechado");
            }
            else it.StatusSummary = "Epic Games Launcher não detectado neste PC.";
            return it;
        }

        // --- 4. SPOTIFY ---
        private static AppOptItem InspectSpotify()
        {
            string dir = Path.Combine(RoamingAppData, "Spotify");
            string localDir = Path.Combine(LocalAppData, "Spotify");
            AppOptItem it = new AppOptItem();
            it.Id = "spotify";
            it.AppName = "Spotify";
            it.Category = "Mídia";
            it.InstallPath = Directory.Exists(dir) ? dir : (Directory.Exists(localDir) ? localDir : "");
            it.IsInstalled = !string.IsNullOrEmpty(it.InstallPath);
            it.ProcessNames = new List<string> { "Spotify" };
            it.IsRunning = IsAnyProcessRunning("Spotify");
            it.AutoStartDisabled = IsRunKeyAbsent("Spotify");

            if (it.IsInstalled)
            {
                it.CacheSizeMb = MeasureDirsMb(Path.Combine(localDir, "Storage"), Path.Combine(localDir, "Data"), Path.Combine(localDir, "Browser"));
                string prefs = Path.Combine(dir, "prefs");
                bool hwOff = false;
                if (File.Exists(prefs))
                {
                    try { hwOff = File.ReadAllText(prefs, Encoding.UTF8).IndexOf("ui.hardware_acceleration=false", StringComparison.OrdinalIgnoreCase) >= 0; } catch { }
                }
                it.HardwareAccelDisabled = hwOff;
                it.StatusSummary = string.Format("Aceleração GPU: {0}  •  Auto-Start: {1}  •  Cache: {2:0.0} MB",
                    hwOff ? "OFF (Leve)" : "ON", it.AutoStartDisabled ? "OFF" : "ON", it.CacheSizeMb);
            }
            else it.StatusSummary = "Spotify não detectado neste PC.";
            return it;
        }

        // --- 5. BROWSERS (CHROME / BRAVE / EDGE / OPERA GX) ---
        private static bool IsBrowserBgPolicyApplied()
        {
            int c = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Google\Chrome", "BackgroundModeEnabled", 1);
            int b = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\BraveSoftware\Brave", "BackgroundModeEnabled", 1);
            int e = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 1);
            return c == 0 && b == 0 && e == 0;
        }

        private static AppOptItem InspectBrowsers()
        {
            AppOptItem it = new AppOptItem();
            it.Id = "browsers";
            it.AppName = "Navegadores (Chrome / Brave / Edge / Opera)";
            it.Category = "Navegadores";
            it.IsInstalled = true;
            it.ProcessNames = new List<string> { "chrome", "brave", "msedge", "opera" };
            it.IsRunning = IsAnyProcessRunning("chrome", "brave", "msedge", "opera");
            it.BackgroundDisabled = IsBrowserBgPolicyApplied();
            it.CacheSizeMb = MeasureDirsMb(
                Path.Combine(LocalAppData, @"Google\Chrome\User Data\Default\Cache"),
                Path.Combine(LocalAppData, @"Google\Chrome\User Data\Default\Code Cache"),
                Path.Combine(LocalAppData, @"BraveSoftware\Brave-Browser\User Data\Default\Cache"),
                Path.Combine(LocalAppData, @"Microsoft\Edge\User Data\Default\Cache"));
            it.StatusSummary = string.Format("Política Segundo Plano: {0}  •  Cache Web: {1:0.0} MB",
                it.BackgroundDisabled ? "BLOQUEADO (Zero RAM oculta)" : "Permitido (Padrão)", it.CacheSizeMb);
            return it;
        }

        // --- 6. OTHER LAUNCHERS (RIOT / BATTLE.NET / EA / UBISOFT / OVERWOLF) ---
        private static AppOptItem InspectOtherLaunchers()
        {
            AppOptItem it = new AppOptItem();
            it.Id = "other_launchers";
            it.AppName = "Outros Launchers (Riot, Battle.net, EA, Ubisoft, Overwolf)";
            it.Category = "Launchers";
            it.ProcessNames = new List<string> { "RiotClientServices", "RiotClientUx", "Battle.net", "EADesktop", "EABackgroundService", "upc", "Overwolf", "OverwolfBrowser" };
            it.IsRunning = IsAnyProcessRunning(it.ProcessNames.ToArray());
            it.IsInstalled = true;
            it.AutoStartDisabled = IsRunKeyAbsent("Overwolf") && IsRunKeyAbsent("RiotClient") && IsRunKeyAbsent("EADesktop");
            it.CacheSizeMb = MeasureDirsMb(
                Path.Combine(LocalAppData, @"Riot Games\Riot Client\Data"),
                Path.Combine(LocalAppData, @"Battle.net\BrowserCache"),
                Path.Combine(LocalAppData, @"Overwolf\Log"));
            it.StatusSummary = string.Format("Em execução agora: {0}  •  Auto-Start: {1}",
                it.IsRunning ? "SIM (consumindo RAM)" : "Fechados", it.AutoStartDisabled ? "Limpo" : "Ativo");
            return it;
        }

        // =========================================================================
        // ACTIONS
        // =========================================================================
        public static ActionResult OptimizeApp(string appId)
        {
            try
            {
                if (appId == "steam") return OptimizeSteam();
                if (appId == "discord") return OptimizeDiscord();
                if (appId == "epic") return OptimizeEpic();
                if (appId == "spotify") return OptimizeSpotify();
                if (appId == "browsers") return SetBrowsersBackgroundPolicy(true);
                if (appId == "other_launchers") return OptimizeOtherLaunchers();
                return ActionResult.Fail("App desconhecido: " + appId);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao otimizar " + appId + ": " + ex.Message);
            }
        }

        private static ActionResult OptimizeSteam()
        {
            string dir = FindSteamPath();
            if (string.IsNullOrEmpty(dir)) return ActionResult.Fail("Steam não encontrada neste PC.");

            RemoveRunKeyMatching("steam");
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Valve\Steam"))
                {
                    if (k != null)
                    {
                        k.SetValue("GPUAccelWebViewsV3", 0, RegistryValueKind.DWord);
                        k.SetValue("SmoothScrollWebViews", 0, RegistryValueKind.DWord);
                        k.SetValue("H264HWAccel", 0, RegistryValueKind.DWord);
                    }
                }
            }
            catch { }

            long freed = CleanDirs(
                Path.Combine(LocalAppData, @"Steam\htmlcache"),
                Path.Combine(dir, @"appcache\httpcache"),
                Path.Combine(dir, @"logs"));

            AuditLogger.Log("APP_OPT", "Steam", "GPU WebViews OFF, Auto-Start OFF, Cache limpo", true);
            return ActionResult.Ok(string.Format("Steam otimizada! GPU WebViews/SmoothScroll OFF, Auto-Start removido e {0:0.0} MB de cache limpos.", freed / (1024.0 * 1024.0)));
        }

        private static ActionResult OptimizeDiscord()
        {
            string dir = FindDiscordSettingsDir();
            if (string.IsNullOrEmpty(dir)) return ActionResult.Fail("Discord não encontrado neste PC.");

            RemoveRunKeyMatching("discord");

            // Patch settings.json -> enableHardwareAcceleration: false & MINIMIZE_TO_TRAY: false
            string setFile = Path.Combine(dir, "settings.json");
            try
            {
                Dictionary<string, object> cfg = new Dictionary<string, object>();
                if (File.Exists(setFile))
                {
                    string raw = File.ReadAllText(setFile, Encoding.UTF8);
                    Dictionary<string, object> parsed = JsonHelper.Deserialize<Dictionary<string, object>>(raw);
                    if (parsed != null) cfg = parsed;
                }
                cfg["enableHardwareAcceleration"] = false;
                cfg["OPEN_ON_STARTUP"] = false;
                cfg["DANGEROUS_ENABLE_DEVTOOLS_ONLY_ENABLE_IF_YOU_KNOW_WHAT_YOURE_DOING"] = false;
                File.WriteAllText(setFile, JsonHelper.Serialize(cfg), new UTF8Encoding(false));
            }
            catch { }

            long freed = CleanDirs(
                Path.Combine(dir, "Cache"),
                Path.Combine(dir, "Code Cache"),
                Path.Combine(dir, "GPUCache"),
                Path.Combine(dir, "Crashpad"));

            SetAudioDuckingDisabled(true);

            AuditLogger.Log("APP_OPT", "Discord", "HardwareAccel OFF, Auto-Start OFF, Audio Ducking OFF, Cache limpo", true);
            return ActionResult.Ok(string.Format("Discord otimizado! Aceleração de Hardware OFF, Audio Ducking 80% OFF, Auto-Start OFF e {0:0.0} MB limpos (reinicie o Discord se estiver aberto).", freed / (1024.0 * 1024.0)));
        }

        private static ActionResult OptimizeEpic()
        {
            string dir = FindEpicPath();
            if (string.IsNullOrEmpty(dir)) return ActionResult.Fail("Epic Games Launcher não encontrado.");

            RemoveRunKeyMatching("epicgames");
            List<string> dirs = new List<string>();
            string saved = Path.Combine(LocalAppData, @"EpicGamesLauncher\Saved");
            if (Directory.Exists(saved))
            {
                dirs.Add(Path.Combine(saved, "Logs"));
                dirs.Add(Path.Combine(saved, "webcache"));
                try { dirs.AddRange(Directory.GetDirectories(saved, "webcache*")); } catch { }
            }
            long freed = CleanDirs(dirs.ToArray());

            AuditLogger.Log("APP_OPT", "Epic Games", "Auto-Start OFF e WebCache limpo", true);
            return ActionResult.Ok(string.Format("Epic Games otimizado! Auto-Start removido e {0:0.0} MB de WebCache limpos.", freed / (1024.0 * 1024.0)));
        }

        private static ActionResult OptimizeSpotify()
        {
            string dir = Path.Combine(RoamingAppData, "Spotify");
            string localDir = Path.Combine(LocalAppData, "Spotify");
            if (!Directory.Exists(dir) && !Directory.Exists(localDir)) return ActionResult.Fail("Spotify não encontrado.");

            RemoveRunKeyMatching("spotify");
            try
            {
                if (Directory.Exists(dir))
                {
                    string prefs = Path.Combine(dir, "prefs");
                    string txt = File.Exists(prefs) ? File.ReadAllText(prefs, Encoding.UTF8) : "";
                    if (Regex.IsMatch(txt, @"ui\.hardware_acceleration\s*="))
                        txt = Regex.Replace(txt, @"ui\.hardware_acceleration\s*=\s*\w+", "ui.hardware_acceleration=false");
                    else
                        txt = txt.TrimEnd() + "\r\nui.hardware_acceleration=false\r\n";
                    File.WriteAllText(prefs, txt, new UTF8Encoding(false));
                }
            }
            catch { }

            long freed = CleanDirs(Path.Combine(localDir, "Browser"), Path.Combine(localDir, "Storage"));
            AuditLogger.Log("APP_OPT", "Spotify", "HardwareAccel OFF, Auto-Start OFF, Cache limpo", true);
            return ActionResult.Ok(string.Format("Spotify otimizado! Aceleração GPU OFF, Auto-Start OFF e {0:0.0} MB de cache limpos.", freed / (1024.0 * 1024.0)));
        }

        public static ActionResult SetBrowsersBackgroundPolicy(bool disableBg)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar políticas de navegadores exige Modo Administrador.");

            try
            {
                int val = disableBg ? 0 : 1;
                string[] keys = new string[] {
                    @"SOFTWARE\Policies\Google\Chrome",
                    @"SOFTWARE\Policies\BraveSoftware\Brave",
                    @"SOFTWARE\Policies\Microsoft\Edge"
                };
                foreach (string kPath in keys)
                {
                    using (RegistryKey k = Registry.LocalMachine.CreateSubKey(kPath))
                    {
                        if (k != null)
                        {
                            k.SetValue("BackgroundModeEnabled", val, RegistryValueKind.DWord);
                            if (kPath.EndsWith("Edge"))
                            {
                                k.SetValue("StartupBoostEnabled", val, RegistryValueKind.DWord);
                                k.SetValue("HardwareAccelerationModeEnabled", 1, RegistryValueKind.DWord);
                            }
                        }
                    }
                }
                AuditLogger.Log("APP_OPT", "Navegadores", "BackgroundModeEnabled=" + val, true);
                return ActionResult.Ok(disableBg
                    ? "Navegadores (Chrome, Brave e Edge) bloqueados de rodar em segundo plano após fechar!"
                    : "Política de segundo plano dos navegadores restaurada ao padrão.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao configurar navegadores: " + ex.Message);
            }
        }

        private static ActionResult OptimizeOtherLaunchers()
        {
            RemoveRunKeyMatching("overwolf", "riot", "eadesktop", "ubisoft", "battlenet", "battle.net");
            long freed = CleanDirs(
                Path.Combine(LocalAppData, @"Battle.net\BrowserCache"),
                Path.Combine(LocalAppData, @"Overwolf\Log"));
            AuditLogger.Log("APP_OPT", "Outros Launchers", "Auto-Start limpo e caches removidos", true);
            return ActionResult.Ok(string.Format("Launchers secundários otimizados! Auto-Start limpo e {0:0.0} MB removidos.", freed / (1024.0 * 1024.0)));
        }

        public static ActionResult SetAudioDuckingDisabled(bool disable)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Multimedia\Audio"))
                {
                    if (k != null) k.SetValue("UserDuckingPreference", disable ? 3 : 0, RegistryValueKind.DWord);
                }
                AuditLogger.Log("AUDIO_DUCK", "Windows Audio", disable ? "Desativado (Não reduzir volume em chamadas)" : "Padrão Windows", true);
                return ActionResult.Ok(disable
                    ? "Redução automática de 80% do volume em chamadas (Discord/TS) DESATIVADA!"
                    : "Comportamento padrão de redução de volume em chamadas restaurado.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao configurar Audio Ducking: " + ex.Message);
            }
        }

        public static ActionResult CloseBackgroundGamerApps()
        {
            string[] targets = new string[] {
                "EpicWebHelper", "EpicGamesLauncher", "Spotify", "Overwolf", "OverwolfBrowser",
                "EADesktop", "EABackgroundService", "upc", "Battle.net", "RiotClientUx", "OneDrive", "Teams", "ms-teams"
            };
            int killed = 0;
            foreach (string name in targets)
            {
                try
                {
                    foreach (Process p in Process.GetProcessesByName(name))
                    {
                        try { p.Kill(); killed++; } catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
                catch { }
            }
            CleanerEngine.FlushStandbyMemory();
            AuditLogger.Log("FOCUS_KILL", "Apps Segundo Plano", killed + " processos encerrados + RAM limpa", true);
            return ActionResult.Ok(killed > 0
                ? string.Format("Modo Foco aplicado! {0} processo(s) em segundo plano encerrados e Standby RAM liberada!", killed)
                : "Nenhum launcher/app pesado rodando em segundo plano. Standby RAM liberada!");
        }

        public static ActionResult OptimizeAllDetectedApps()
        {
            List<string> done = new List<string>();
            AppsOptimizerStatus st = GetStatus();
            foreach (AppOptItem a in st.Apps)
            {
                if (!a.IsInstalled) continue;
                ActionResult r = OptimizeApp(a.Id);
                if (r.Success) done.Add(a.AppName);
            }
            SetAudioDuckingDisabled(true);
            return ActionResult.Ok(string.Format("Otimização completa de apps concluída ({0} módulo(s): {1})!", done.Count, string.Join(", ", done.ToArray())));
        }
    }
}
