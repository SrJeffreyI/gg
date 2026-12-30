using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;

namespace VeloxOptimizer
{
    public static class AudioEngine
    {
        private const string EapoDir = @"C:\Program Files\EqualizerAPO";
        private const string EapoConfigDir = @"C:\Program Files\EqualizerAPO\config";
        private const string EapoPresetsDir = @"C:\Program Files\EqualizerAPO\config\presets";
        private const string EapoConfigFile = @"C:\Program Files\EqualizerAPO\config\config.txt";
        private const string EapoVstDir = @"C:\Program Files\EqualizerAPO\VSTPlugins";
        private const string LoudMaxTarget = @"C:\Program Files\EqualizerAPO\VSTPlugins\LoudMax64.dll";
        private const string EapoOfficialUrl = "https://sourceforge.net/projects/equalizerapo/files/latest/download";

        private static readonly string PresetNormal =
            "# Perfil: Normal (Original do Windows, 0 dB)\r\n" +
            "Device: all\r\n" +
            "Preamp: 0 dB\r\n";

        private static readonly string PresetBoost =
            "# Perfil: FPS / PUBG Boost (Recomendado)\r\n" +
            "# Ganho: +8 dB Preamp + ~3.5 dB LoudMax makeup + EQ Passos (+2 a +4 dB em 1-8 kHz)\r\n" +
            "# Protecao: LoudMax64 brickwall limiter travado em -0.5 dB (tiros nao estouram)\r\n" +
            "Device: all\r\n" +
            "Preamp: 8 dB\r\n" +
            "GraphicEQ: 25 -4; 40 -3; 63 -2; 100 -1; 250 -1.5; 400 -1; 1000 2; 2000 3.5; 4000 4; 6300 3; 8000 2; 16000 0\r\n" +
            "VSTPlugin: Library \"C:\\Program Files\\EqualizerAPO\\VSTPlugins\\LoudMax64.dll\" Thresh 0.866667 Output 0.983333 \"Fader Link\" 0 \"ISP Detection\" 1 \"Large GUI\" 0\r\n";

        private static readonly string PresetTurbo =
            "# Perfil: FPS / PUBG Turbo (Muito Alto)\r\n" +
            "# Ganho: +12 dB Preamp + ~5.7 dB LoudMax makeup + EQ Passos\r\n" +
            "# Protecao: LoudMax64 brickwall limiter travado em -0.3 dB\r\n" +
            "Device: all\r\n" +
            "Preamp: 12 dB\r\n" +
            "GraphicEQ: 25 -5; 40 -3.5; 63 -2; 100 -1; 250 -1.5; 400 -1; 1000 2.5; 2000 4; 4000 4.5; 6300 3.5; 8000 2.5; 16000 0\r\n" +
            "VSTPlugin: Library \"C:\\Program Files\\EqualizerAPO\\VSTPlugins\\LoudMax64.dll\" Thresh 0.800000 Output 0.990000 \"Fader Link\" 0 \"ISP Detection\" 1 \"Large GUI\" 0\r\n";

        private static readonly string PresetExtremo =
            "# Perfil: FPS / PUBG Extremo (Volume Maximo)\r\n" +
            "# Ganho: +15 dB Preamp + ~8.8 dB LoudMax makeup + EQ Passos\r\n" +
            "# Protecao: LoudMax64 brickwall limiter travado em -0.2 dB\r\n" +
            "Device: all\r\n" +
            "Preamp: 15 dB\r\n" +
            "GraphicEQ: 25 -6; 40 -4; 63 -2.5; 100 -1; 250 -2; 400 -1; 1000 2.5; 2000 4; 4000 4.5; 6300 3.5; 8000 2.5; 16000 0\r\n" +
            "VSTPlugin: Library \"C:\\Program Files\\EqualizerAPO\\VSTPlugins\\LoudMax64.dll\" Thresh 0.700000 Output 0.993333 \"Fader Link\" 0 \"ISP Detection\" 1 \"Large GUI\" 0\r\n";

        private static readonly string PresetPassosPro =
            "# Perfil: Passos Pro (Valorant / PUBG / FPS - Passos Maximos)\r\n" +
            "# Corta graves/explosoes antes do limiter (25-160 Hz), realca passos (1.6-5 kHz, pico +6.5 dB em 3.2 kHz)\r\n" +
            "# Amacia agudos estridentes (8-12.5 kHz) e usa LoudMax64 Thresh 0.70 (-9 dB) / Output -0.9 dB\r\n" +
            "Device: all\r\n" +
            "Preamp: 10 dB\r\n" +
            "GraphicEQ: 25 -10; 40 -9; 63 -7.5; 100 -5.5; 160 -3; 250 0.5; 350 1.5; 500 -1; 800 0; 1200 2.5; 1600 4; 2400 5.5; 3200 6.5; 4000 5.5; 5000 4; 6300 2; 8000 -1.5; 10000 -2.5; 12500 -2; 16000 -1\r\n" +
            "VSTPlugin: Library \"C:\\Program Files\\EqualizerAPO\\VSTPlugins\\LoudMax64.dll\" Thresh 0.700000 Output 0.970000 \"Fader Link\" 0 \"ISP Detection\" 1 \"Large GUI\" 0\r\n";

        public static AudioStatusResponse GetStatus()
        {
            AudioStatusResponse resp = new AudioStatusResponse();
            resp.EqualizerApoInstalled = Directory.Exists(EapoDir) && (File.Exists(Path.Combine(EapoDir, "DeviceSelector.exe")) || File.Exists(Path.Combine(EapoDir, "Configurator.exe")));
            resp.LoudMaxInstalled = File.Exists(LoudMaxTarget);
            resp.PresetsInstalled = File.Exists(Path.Combine(EapoPresetsDir, "pubg_boost.txt")) &&
                                    File.Exists(Path.Combine(EapoPresetsDir, "pubg_turbo.txt")) &&
                                    File.Exists(Path.Combine(EapoPresetsDir, "pubg_extremo.txt")) &&
                                    File.Exists(Path.Combine(EapoPresetsDir, "normal.txt"));
            resp.LocalInstallerAvailable = !string.IsNullOrEmpty(FindLocalEapoInstaller());
            resp.ActiveProfile = ReadActiveProfile();
            resp.AudioIsolated = IsAudioSvchostRunning();
            resp.AudioServiceRunning = IsServiceRunning("Audiosrv");
            resp.GameModeAudioProfile = GameModeEngine.AutoAudioProfile;
            resp.CustomPreampDb = ReadCustomPreampDb();
            return resp;
        }

        public static string ReadActiveProfile()
        {
            try
            {
                if (!File.Exists(EapoConfigFile)) return "none";
                string txt = File.ReadAllText(EapoConfigFile, Encoding.UTF8);
                if (txt.IndexOf("passos_pro.txt", StringComparison.OrdinalIgnoreCase) >= 0) return "passos_pro";
                if (txt.IndexOf("pubg_extremo.txt", StringComparison.OrdinalIgnoreCase) >= 0) return "pubg_extremo";
                if (txt.IndexOf("pubg_turbo.txt", StringComparison.OrdinalIgnoreCase) >= 0) return "pubg_turbo";
                if (txt.IndexOf("pubg_boost.txt", StringComparison.OrdinalIgnoreCase) >= 0) return "pubg_boost";
                if (txt.IndexOf("custom_gg.txt", StringComparison.OrdinalIgnoreCase) >= 0) return "custom";
                if (txt.IndexOf("normal.txt", StringComparison.OrdinalIgnoreCase) >= 0) return "normal";
            }
            catch { }
            return "none";
        }

        private static double ReadCustomPreampDb()
        {
            try
            {
                string p = Path.Combine(EapoPresetsDir, "custom_gg.txt");
                if (!File.Exists(p)) return 8.0;
                string txt = File.ReadAllText(p, Encoding.UTF8);
                Match m = Regex.Match(txt, @"Preamp:\s*([\-0-9\.]+)\s*dB", RegexOptions.IgnoreCase);
                double val;
                if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val))
                    return val;
            }
            catch { }
            return 8.0;
        }

        public static ActionResult DeployPack(bool openDeviceSelector)
        {
            if (!Directory.Exists(EapoDir))
            {
                return ActionResult.Fail("Equalizer APO ainda não está instalado. Clique em 'Instalar Equalizer APO' primeiro!");
            }

            try
            {
                if (!Directory.Exists(EapoVstDir)) Directory.CreateDirectory(EapoVstDir);
                if (!Directory.Exists(EapoPresetsDir)) Directory.CreateDirectory(EapoPresetsDir);

                // Copy external LoudMax64.dll from assets\LoudMax64.dll (never embedded in .exe to avoid AV false positives)
                bool copiedDll = File.Exists(LoudMaxTarget);
                string[] dllCands = new string[]
                {
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"assets\LoudMax64.dll"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LoudMax64.dll")
                };
                foreach (string cand in dllCands)
                {
                    if (File.Exists(cand))
                    {
                        File.Copy(cand, LoudMaxTarget, true);
                        copiedDll = true;
                        break;
                    }
                }

                File.WriteAllText(Path.Combine(EapoPresetsDir, "normal.txt"), PresetNormal, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(EapoPresetsDir, "pubg_boost.txt"), PresetBoost, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(EapoPresetsDir, "pubg_turbo.txt"), PresetTurbo, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(EapoPresetsDir, "pubg_extremo.txt"), PresetExtremo, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(EapoPresetsDir, "passos_pro.txt"), PresetPassosPro, new UTF8Encoding(false));

                if (!File.Exists(EapoConfigFile) || ReadActiveProfile() == "none")
                {
                    File.WriteAllText(EapoConfigFile, "# Perfil ativo\r\nInclude: presets\\pubg_boost.txt\r\n", new UTF8Encoding(false));
                }

                if (openDeviceSelector)
                {
                    OpenEapoTool("selector");
                }

                AuditLogger.Log("AUDIO_DEPLOY", "LoudMax64 + Presets", "LoudMax64=" + copiedDll + " + 4 perfis instalados", true);
                return ActionResult.Ok("Pacote Áudio Competitivo (LoudMax64.dll + 4 perfis PUBG/FPS) instalado com sucesso!" +
                    (openDeviceSelector ? " No Device Selector, marque APENAS seu headset em 'Playback devices', feche e reinicie o PC." : ""));
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao implantar LoudMax64/presets: " + ex.Message);
            }
        }

        public static ActionResult InstallEqualizerApo()
        {
            string installer = FindLocalEapoInstaller();
            if (!string.IsNullOrEmpty(installer))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true });
                    AuditLogger.Log("AUDIO_INSTALL", "Equalizer APO 1.4.2", "Instalador local iniciado: " + installer, true);
                    return ActionResult.Ok("Instalador do Equalizer APO 1.4.2 aberto! Conclua a instalação e depois clique em 'Aplicar LoudMax64 + Presets'.");
                }
                catch (Exception ex)
                {
                    return ActionResult.Fail("Erro ao abrir instalador: " + ex.Message);
                }
            }
            try
            {
                Process.Start(new ProcessStartInfo(EapoOfficialUrl) { UseShellExecute = true });
                return ActionResult.Ok("Instalador local não encontrado nesta pasta; abrindo download oficial do Equalizer APO no navegador.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao abrir página do Equalizer APO: " + ex.Message);
            }
        }

        public static ActionResult SetProfile(string profileId)
        {
            if (!Directory.Exists(EapoDir))
                return ActionResult.Fail("Instale o Equalizer APO primeiro para ativar os perfis de áudio em tempo real.");

            // Auto-deploy LoudMax64 + presets if missing
            if (!File.Exists(LoudMaxTarget) || !File.Exists(Path.Combine(EapoPresetsDir, "pubg_boost.txt")))
            {
                DeployPack(false);
            }

            string targetFile;
            string label;
            switch ((profileId ?? "").ToLowerInvariant())
            {
                case "normal":
                    targetFile = @"presets\normal.txt";
                    label = "Normal (0 dB — Música / Vídeos)";
                    break;
                case "pubg_boost":
                    targetFile = @"presets\pubg_boost.txt";
                    label = "FPS / PUBG Boost (+8 dB + EQ Passos + Limiter -0.5 dB)";
                    break;
                case "pubg_turbo":
                    targetFile = @"presets\pubg_turbo.txt";
                    label = "FPS / PUBG Turbo (+12 dB + EQ Passos + Limiter -0.3 dB)";
                    break;
                case "pubg_extremo":
                    targetFile = @"presets\pubg_extremo.txt";
                    label = "FPS / PUBG Extremo (+15 dB + EQ Passos + Limiter -0.2 dB)";
                    break;
                case "passos_pro":
                    if (!File.Exists(Path.Combine(EapoPresetsDir, "passos_pro.txt")))
                        File.WriteAllText(Path.Combine(EapoPresetsDir, "passos_pro.txt"), PresetPassosPro, new UTF8Encoding(false));
                    targetFile = @"presets\passos_pro.txt";
                    label = "Passos Pro (Valorant / PUBG — Passos Máximos + Anti-Estridência)";
                    break;
                case "custom":
                    targetFile = @"presets\custom_gg.txt";
                    label = "Personalizado (gg)";
                    break;
                default:
                    return ActionResult.Fail("Perfil de áudio desconhecido: " + profileId);
            }

            try
            {
                if (!Directory.Exists(EapoConfigDir)) Directory.CreateDirectory(EapoConfigDir);
                File.WriteAllText(EapoConfigFile, "# Perfil ativo\r\nInclude: " + targetFile + "\r\n", new UTF8Encoding(false));
                AuditLogger.Log("AUDIO_PERFIL", profileId, label + " aplicado em tempo real", true);
                return ActionResult.Ok("Perfil de áudio '" + label + "' ativado NA HORA (sem fechar o jogo)!");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao trocar perfil de áudio: " + ex.Message);
            }
        }

        public static ActionResult ApplyCustomAudio(double preampDb, bool footstepsEq, bool useLimiter, double limiterThresh)
        {
            if (!Directory.Exists(EapoDir))
                return ActionResult.Fail("Instale o Equalizer APO primeiro.");

            if (!File.Exists(LoudMaxTarget)) DeployPack(false);

            preampDb = Math.Max(-6.0, Math.Min(18.0, preampDb));
            limiterThresh = Math.Max(0.65, Math.Min(0.95, limiterThresh));

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Perfil: Personalizado gg (Tempo Real)");
            sb.AppendLine("Device: all");
            sb.AppendLine("Preamp: " + preampDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " dB");
            if (footstepsEq)
                sb.AppendLine("GraphicEQ: 25 -4.5; 40 -3.5; 63 -2; 100 -1; 250 -1.5; 400 -1; 1000 2.5; 2000 4; 4000 4.5; 6300 3.5; 8000 2.5; 16000 0");
            if (useLimiter && File.Exists(LoudMaxTarget))
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "VSTPlugin: Library \"C:\\Program Files\\EqualizerAPO\\VSTPlugins\\LoudMax64.dll\" Thresh {0:0.000000} Output 0.985000 \"Fader Link\" 0 \"ISP Detection\" 1 \"Large GUI\" 0",
                    limiterThresh));

            try
            {
                if (!Directory.Exists(EapoPresetsDir)) Directory.CreateDirectory(EapoPresetsDir);
                File.WriteAllText(Path.Combine(EapoPresetsDir, "custom_gg.txt"), sb.ToString(), new UTF8Encoding(false));
                return SetProfile("custom");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao salvar perfil personalizado: " + ex.Message);
            }
        }

        public static ActionResult OpenEapoTool(string which)
        {
            try
            {
                if (which == "selector")
                {
                    string p1 = Path.Combine(EapoDir, "DeviceSelector.exe");
                    string p2 = Path.Combine(EapoDir, "Configurator.exe");
                    string target = File.Exists(p1) ? p1 : (File.Exists(p2) ? p2 : "");
                    if (string.IsNullOrEmpty(target)) return ActionResult.Fail("DeviceSelector.exe não encontrado (instale o Equalizer APO primeiro).");
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    return ActionResult.Ok("Abrindo Device Selector do Equalizer APO...");
                }
                if (which == "editor")
                {
                    string ed = Path.Combine(EapoDir, "Editor.exe");
                    if (!File.Exists(ed)) return ActionResult.Fail("Editor.exe do Equalizer APO não encontrado.");
                    Process.Start(new ProcessStartInfo(ed) { UseShellExecute = true });
                    return ActionResult.Ok("Abrindo Editor Gráfico do Equalizer APO...");
                }
                if (which == "mmsys")
                {
                    Process.Start(new ProcessStartInfo("mmsys.cpl") { UseShellExecute = true });
                    return ActionResult.Ok("Abrindo painel clássico de Som do Windows (mmsys.cpl)...");
                }
                return ActionResult.Fail("Ferramenta de áudio desconhecida: " + which);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao abrir ferramenta de áudio: " + ex.Message);
            }
        }

        private static string FindLocalEapoInstaller()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] cands = new string[]
            {
                Path.Combine(baseDir, @"assets\audio_pack\EqualizerAPO-x64-1.4.2.exe"),
                Path.Combine(baseDir, "EqualizerAPO-x64-1.4.2.exe")
            };
            foreach (string c in cands) if (File.Exists(c)) return c;
            return "";
        }

        private static bool IsAudioSvchostRunning()
        {
            try { return Process.GetProcessesByName("audiosvchost").Length > 0; }
            catch { return false; }
        }

        private static bool IsServiceRunning(string name)
        {
            try
            {
                using (ServiceController sc = new ServiceController(name))
                    return sc.Status == ServiceControllerStatus.Running;
            }
            catch { return false; }
        }
    }
}
