using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class SettingsEngine
    {
        private static readonly object _lock = new object();
        private static AppSettings _cached = null;

        private static readonly HashSet<string> ValidThemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "system", "windows-dark", "windows-light", "ggos-dark", "oled-black", "clean-light", "cyber-cyan", "crimson-fps", "emerald-matrix"
        };

        private static readonly HashSet<string> ValidViews = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "dashboard", "advisor", "tweaks", "services", "inputlag", "display", "audio", "gamemode", "apps", "network", "cleaner", "ggos", "safety", "settings", "support"
        };

        private static string SettingsPath
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "app_settings.json");
            }
        }

        private static AppSettings CreateDefaults()
        {
            AppSettings s = new AppSettings();
            s.Theme = "system";
            s.StartWithWindows = false;
            s.StartMinimizedToTray = true;
            s.AutoTimer05Ms = false;
            s.EnableAnimations = true;
            s.CompactMode = false;
            s.AmbientGlow = true;
            s.ShowToasts = true;
            s.TelemetryIntervalMs = 1800;
            s.DefaultStartView = "dashboard";
            return s;
        }

        public static void Initialize()
        {
            AppSettings s = GetSettings();
            if (s.AutoTimer05Ms)
            {
                try { InputLatencyEngine.SetTimerBoost(true); } catch { }
            }
        }

        public static AppSettings GetSettings()
        {
            lock (_lock)
            {
                if (_cached == null)
                {
                    _cached = LoadFromDisk();
                }
                // Always reflect live Windows Registry Run state
                string runVal = HardwareScanner.ReadString(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "ggControlPanel", "");
                _cached.StartWithWindows = !string.IsNullOrWhiteSpace(runVal);
                if (_cached.StartWithWindows)
                {
                    _cached.StartMinimizedToTray = runVal.IndexOf("--tray", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                   runVal.IndexOf("--minimized", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                return Clone(_cached);
            }
        }

        private static AppSettings LoadFromDisk()
        {
            AppSettings s = CreateDefaults();
            try
            {
                if (!File.Exists(SettingsPath)) return s;
                string json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                Dictionary<string, object> d = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                if (d == null) return s;

                if (d.ContainsKey("Theme") && d["Theme"] != null)
                {
                    string th = d["Theme"].ToString();
                    if (ValidThemes.Contains(th)) s.Theme = th.ToLowerInvariant();
                }
                if (d.ContainsKey("StartMinimizedToTray") && d["StartMinimizedToTray"] != null)
                    s.StartMinimizedToTray = Convert.ToBoolean(d["StartMinimizedToTray"]);
                if (d.ContainsKey("AutoTimer05Ms") && d["AutoTimer05Ms"] != null)
                    s.AutoTimer05Ms = Convert.ToBoolean(d["AutoTimer05Ms"]);
                if (d.ContainsKey("EnableAnimations") && d["EnableAnimations"] != null)
                    s.EnableAnimations = Convert.ToBoolean(d["EnableAnimations"]);
                if (d.ContainsKey("CompactMode") && d["CompactMode"] != null)
                    s.CompactMode = Convert.ToBoolean(d["CompactMode"]);
                if (d.ContainsKey("AmbientGlow") && d["AmbientGlow"] != null)
                    s.AmbientGlow = Convert.ToBoolean(d["AmbientGlow"]);
                if (d.ContainsKey("ShowToasts") && d["ShowToasts"] != null)
                    s.ShowToasts = Convert.ToBoolean(d["ShowToasts"]);
                if (d.ContainsKey("TelemetryIntervalMs") && d["TelemetryIntervalMs"] != null)
                {
                    int iv = Convert.ToInt32(d["TelemetryIntervalMs"]);
                    s.TelemetryIntervalMs = Math.Max(1000, Math.Min(5000, iv));
                }
                if (d.ContainsKey("DefaultStartView") && d["DefaultStartView"] != null)
                {
                    string v = d["DefaultStartView"].ToString();
                    if (ValidViews.Contains(v)) s.DefaultStartView = v.ToLowerInvariant();
                }
            }
            catch { }
            return s;
        }

        private static void SaveToDisk(AppSettings s)
        {
            try
            {
                File.WriteAllText(SettingsPath, JsonHelper.Serialize(s), Encoding.UTF8);
            }
            catch { }
        }

        private static AppSettings Clone(AppSettings src)
        {
            AppSettings c = new AppSettings();
            c.Theme = src.Theme;
            c.StartWithWindows = src.StartWithWindows;
            c.StartMinimizedToTray = src.StartMinimizedToTray;
            c.AutoTimer05Ms = src.AutoTimer05Ms;
            c.EnableAnimations = src.EnableAnimations;
            c.CompactMode = src.CompactMode;
            c.AmbientGlow = src.AmbientGlow;
            c.ShowToasts = src.ShowToasts;
            c.TelemetryIntervalMs = src.TelemetryIntervalMs;
            c.DefaultStartView = src.DefaultStartView;
            return c;
        }

        public static ActionResult SetWindowsAutostart(bool enable, bool startMinimized)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (enable)
                    {
                        string exe = Process.GetCurrentProcess().MainModule.FileName;
                        string cmd = startMinimized
                            ? string.Format("\"{0}\" --tray", exe)
                            : string.Format("\"{0}\"", exe);
                        k.SetValue("ggControlPanel", cmd, RegistryValueKind.String);
                    }
                    else
                    {
                        if (k.GetValue("ggControlPanel") != null) k.DeleteValue("ggControlPanel", false);
                    }
                }
                lock (_lock)
                {
                    if (_cached == null) _cached = LoadFromDisk();
                    _cached.StartWithWindows = enable;
                    _cached.StartMinimizedToTray = startMinimized;
                    SaveToDisk(_cached);
                }
                AuditLogger.Log("CONFIG_BOOT", "ggControlPanel", enable
                    ? ("Iniciar com Windows ATIVADO (" + (startMinimized ? "Bandeja --tray" : "Janela aberta") + ")")
                    : "Iniciar com Windows DESATIVADO", true);

                return ActionResult.Ok(enable
                    ? (startMinimized
                        ? "gg configurado para iniciar minimizado na bandeja junto com o Windows!"
                        : "gg configurado para abrir automaticamente junto com o Windows!")
                    : "Inicialização automática junto com o Windows desativada.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao configurar inicialização com o Windows: " + ex.Message);
            }
        }

        public static ActionResult UpdateSettings(Dictionary<string, object> payload)
        {
            if (payload == null) return ActionResult.Fail("Parâmetros de configuração inválidos.");
            try
            {
                bool autostartTouched = false;
                bool autoTimerChanged = false;
                bool newAutoTimer = false;
                string summary = "Configurações salvas com sucesso!";

                lock (_lock)
                {
                    if (_cached == null) _cached = LoadFromDisk();

                    if (payload.ContainsKey("theme") && payload["theme"] != null)
                    {
                        string th = payload["theme"].ToString().Trim().ToLowerInvariant();
                        if (ValidThemes.Contains(th))
                        {
                            _cached.Theme = th;
                            summary = "Tema alterado para '" + GetThemeDisplayName(th) + "'!";
                        }
                    }

                    if (payload.ContainsKey("startMinimizedToTray") && payload["startMinimizedToTray"] != null)
                    {
                        _cached.StartMinimizedToTray = Convert.ToBoolean(payload["startMinimizedToTray"]);
                        if (_cached.StartWithWindows) autostartTouched = true;
                        summary = _cached.StartMinimizedToTray
                            ? "Modo de início definido para Minimizado na Bandeja."
                            : "Modo de início definido para Abrir Janela do Painel.";
                    }

                    if (payload.ContainsKey("startWithWindows") && payload["startWithWindows"] != null)
                    {
                        _cached.StartWithWindows = Convert.ToBoolean(payload["startWithWindows"]);
                        autostartTouched = true;
                    }

                    if (payload.ContainsKey("autoTimer05Ms") && payload["autoTimer05Ms"] != null)
                    {
                        newAutoTimer = Convert.ToBoolean(payload["autoTimer05Ms"]);
                        _cached.AutoTimer05Ms = newAutoTimer;
                        autoTimerChanged = true;
                        summary = newAutoTimer
                            ? "Timer 0.5 ms automático ativado (aplicado agora e sempre que o gg iniciar)!"
                            : "Timer 0.5 ms automático ao iniciar desativado.";
                    }

                    if (payload.ContainsKey("enableAnimations") && payload["enableAnimations"] != null)
                    {
                        _cached.EnableAnimations = Convert.ToBoolean(payload["enableAnimations"]);
                        summary = _cached.EnableAnimations ? "Animações das abas e cards ativadas." : "Animações desativadas (modo instantâneo).";
                    }

                    if (payload.ContainsKey("compactMode") && payload["compactMode"] != null)
                    {
                        _cached.CompactMode = Convert.ToBoolean(payload["compactMode"]);
                        summary = _cached.CompactMode ? "Modo Compacto ativado." : "Espaçamento padrão restaurado.";
                    }

                    if (payload.ContainsKey("ambientGlow") && payload["ambientGlow"] != null)
                    {
                        _cached.AmbientGlow = Convert.ToBoolean(payload["ambientGlow"]);
                        summary = _cached.AmbientGlow ? "Brilho ambiente ativado." : "Brilho ambiente desativado (fundo sólido).";
                    }

                    if (payload.ContainsKey("showToasts") && payload["showToasts"] != null)
                    {
                        _cached.ShowToasts = Convert.ToBoolean(payload["showToasts"]);
                        summary = _cached.ShowToasts ? "Notificações Toast ativadas." : "Notificações informativas silenciadas (erros continuam visíveis).";
                    }

                    if (payload.ContainsKey("telemetryIntervalMs") && payload["telemetryIntervalMs"] != null)
                    {
                        int iv = Convert.ToInt32(payload["telemetryIntervalMs"]);
                        _cached.TelemetryIntervalMs = Math.Max(1000, Math.Min(5000, iv));
                        summary = "Intervalo de telemetria atualizado para " + (_cached.TelemetryIntervalMs / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s.";
                    }

                    if (payload.ContainsKey("defaultStartView") && payload["defaultStartView"] != null)
                    {
                        string v = payload["defaultStartView"].ToString().Trim().ToLowerInvariant();
                        if (ValidViews.Contains(v))
                        {
                            _cached.DefaultStartView = v;
                            summary = "Aba inicial ao abrir o gg atualizada!";
                        }
                    }

                    SaveToDisk(_cached);
                }

                if (autostartTouched)
                {
                    ActionResult ar = SetWindowsAutostart(_cached.StartWithWindows, _cached.StartMinimizedToTray);
                    if (!ar.Success) return ar;
                    summary = ar.Message;
                }

                if (autoTimerChanged)
                {
                    InputLatencyEngine.SetTimerBoost(newAutoTimer);
                }

                AuditLogger.Log("CONFIG_APP", "Settings", summary, true);
                ActionResult ok = ActionResult.Ok(summary);
                ok.Data = GetSettings();
                return ok;
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao salvar configurações: " + ex.Message);
            }
        }

        public static ActionResult ResetDefaults()
        {
            lock (_lock)
            {
                _cached = CreateDefaults();
                SaveToDisk(_cached);
            }
            SetWindowsAutostart(false, true);
            AuditLogger.Log("CONFIG_APP", "Reset", "Configurações do painel restauradas ao padrão ggOS", true);
            ActionResult r = ActionResult.Ok("Configurações do painel restauradas para o padrão ggOS Escuro!");
            r.Data = GetSettings();
            return r;
        }

        public static ActionResult OpenFolder(string target)
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                if (string.Equals(target, "data", StringComparison.OrdinalIgnoreCase))
                {
                    dir = Path.Combine(dir, "data");
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
                return ActionResult.Ok("Pasta aberta no Explorer: " + dir);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao abrir pasta: " + ex.Message);
            }
        }

        private static string GetThemeDisplayName(string id)
        {
            switch (id)
            {
                case "system": return "Seguir o Windows (Automático)";
                case "windows-dark": return "Windows Escuro";
                case "windows-light": return "Windows Claro";
                case "ggos-dark": return "ggOS Escuro Fosco";
                case "oled-black": return "Preto OLED Puro";
                case "clean-light": return "Claro Minimalista";
                default: return id;
            }
        }
    }
}
