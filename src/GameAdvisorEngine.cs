using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class GameAdvisorEngine
    {
        private class GameBlueprint
        {
            public string Id;
            public string Name;
            public string[] Aliases;
            public string Genre;
            public string DefaultExe;
            public string LaunchOptions;
            public bool SupportsReflex;
            public bool SupportsDlss;
            public bool IsCompetitive;
            public string BaseSummary;
            public List<GameSettingTip> BaseTips;
        }

        private static readonly HashSet<string> IgnoredSteamAppIds = new HashSet<string>
        {
            "228980", "1070560", "1391110", "1493710", "1628350", "1826330", "431960", "250820"
        };

        public static List<DetectedGameProfile> ScanAndBuildProfiles(HardwareProfile hw)
        {
            List<GameBlueprint> blueprints = GetCatalogBlueprints();
            Dictionary<string, DetectedGameProfile> results = new Dictionary<string, DetectedGameProfile>(StringComparer.OrdinalIgnoreCase);

            // Track currently running process names
            HashSet<string> runningProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                try { runningProcs.Add(p.ProcessName); }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            // 1. Scan Steam installed games
            ScanSteamGames(blueprints, results, runningProcs, hw);

            // 2. Scan Epic Games manifests
            ScanEpicGames(blueprints, results, runningProcs, hw);

            // 3. Scan Riot Games (Valorant / LoL)
            ScanRiotGames(blueprints, results, runningProcs, hw);

            // 4. Scan FiveM / Minecraft
            ScanOtherGames(blueprints, results, runningProcs, hw);

            // 5. Add remaining popular catalog games (marked IsInstalled = false so user can still consult Zero Input Lag presets!)
            foreach (GameBlueprint bp in blueprints)
            {
                if (results.ContainsKey(bp.Id)) continue;
                bool isRun = IsBlueprintRunning(bp, runningProcs);
                DetectedGameProfile prof = BuildProfileFromBlueprint(bp, hw, isRun, isRun, isRun ? "Em Execução" : "Catálogo gg", "", "");
                results[bp.Id] = prof;
            }

            return results.Values
                .OrderByDescending(g => g.IsRunning)
                .ThenByDescending(g => g.IsInstalled)
                .ThenBy(g => g.Name)
                .ToList();
        }

        public static ActionResult ApplyGameProfile(string exePath, string exeName, bool enable, bool includeIfeo)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(exeName) && !string.IsNullOrWhiteSpace(exePath))
                    exeName = Path.GetFileName(exePath);

                if (string.IsNullOrWhiteSpace(exeName))
                    return ActionResult.Fail("Executável do jogo não informado.");

                if (!exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    exeName = exeName + ".exe";

                List<string> appliedSteps = new List<string>();

                // 1. Windows High Performance GPU Preference (UserGpuPreferences) — requires full exePath
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    string gpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(gpuKey))
                    {
                        if (enable)
                        {
                            k.SetValue(exePath, "GpuPreference=2;", RegistryValueKind.String);
                            appliedSteps.Add("GPU Alto Desempenho");
                        }
                        else
                        {
                            if (k.GetValue(exePath) != null) k.DeleteValue(exePath, false);
                        }
                    }

                    // 2. Disable Fullscreen Optimizations (AppCompatFlags\Layers)
                    string fsoKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(fsoKey))
                    {
                        if (enable)
                        {
                            k.SetValue(exePath, "~ DISABLEDXMAXIMIZEDWINDOWEDMODE", RegistryValueKind.String);
                            appliedSteps.Add("Tela Cheia Exclusiva (FSO OFF)");
                        }
                        else
                        {
                            if (k.GetValue(exePath) != null) k.DeleteValue(exePath, false);
                        }
                    }
                }

                // 3. Optional IFEO High CPU Priority (requires Admin)
                if (includeIfeo && HardwareScanner.IsRunningAsAdmin())
                {
                    string ifeoPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + exeName + @"\PerfOptions";
                    if (enable)
                    {
                        using (RegistryKey k = Registry.LocalMachine.CreateSubKey(ifeoPath))
                        {
                            k.SetValue("CpuPriorityClass", 3, RegistryValueKind.DWord);
                            appliedSteps.Add("Prioridade CPU Alta (IFEO)");
                        }
                    }
                    else
                    {
                        try
                        {
                            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + exeName, false);
                        }
                        catch { }
                    }
                }

                // 4. Register in Auto-Detector
                if (enable)
                {
                    GameModeEngine.AddWatchedGame(exeName);
                    appliedSteps.Add("Auto-Detector gg");
                }

                AuditLogger.Log(enable ? "GAME_PROFILE_ON" : "GAME_PROFILE_OFF", exeName,
                    enable ? string.Join(" + ", appliedSteps.ToArray()) : "Perfil Zero Input Lag revertido", true);

                if (enable)
                    return ActionResult.Ok(string.Format("Perfil Zero Input Lag aplicado para {0}: {1}!", exeName, string.Join(", ", appliedSteps.ToArray())));
                else
                    return ActionResult.Ok(string.Format("Perfil Zero Input Lag de {0} revertido ao padrão do Windows.", exeName));
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao aplicar perfil do jogo: " + ex.Message);
            }
        }

        private static void ScanSteamGames(List<GameBlueprint> blueprints, Dictionary<string, DetectedGameProfile> results, HashSet<string> running, HardwareProfile hw)
        {
            try
            {
                string steamPath = HardwareScanner.ReadString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath", "");
                if (string.IsNullOrEmpty(steamPath))
                    steamPath = HardwareScanner.ReadString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", "");
                if (string.IsNullOrEmpty(steamPath) || !Directory.Exists(steamPath)) return;

                steamPath = steamPath.Replace('/', '\\');
                List<string> libraries = new List<string>();
                libraries.Add(steamPath);

                string vdfPath = Path.Combine(steamPath, @"steamapps\libraryfolders.vdf");
                if (File.Exists(vdfPath))
                {
                    string vdf = File.ReadAllText(vdfPath);
                    foreach (Match m in Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string p = m.Groups[1].Value.Replace("\\\\", "\\");
                        if (Directory.Exists(p) && !libraries.Any(l => l.Equals(p, StringComparison.OrdinalIgnoreCase)))
                            libraries.Add(p);
                    }
                }

                foreach (string lib in libraries)
                {
                    string appsDir = Path.Combine(lib, "steamapps");
                    if (!Directory.Exists(appsDir)) continue;

                    foreach (string acf in Directory.GetFiles(appsDir, "appmanifest_*.acf"))
                    {
                        try
                        {
                            string txt = File.ReadAllText(acf);
                            string appId = ExtractAcfField(txt, "appid");
                            string name = ExtractAcfField(txt, "name");
                            string installDirName = ExtractAcfField(txt, "installdir");

                            if (string.IsNullOrEmpty(name) || IgnoredSteamAppIds.Contains(appId)) continue;
                            string nLower = name.ToLowerInvariant();
                            if (nLower.Contains("redistributable") || nLower.Contains("proton") || nLower.Contains("steam linux runtime") || nLower.Contains("soundtrack") || nLower.Contains("dedicated server"))
                                continue;

                            string fullDir = Path.Combine(appsDir, "common", installDirName);
                            GameBlueprint bp = MatchBlueprint(blueprints, name);
                            string exePath = FindBestGameExe(fullDir, bp != null ? bp.DefaultExe : "");

                            string key = bp != null ? bp.Id : "steam_" + appId;
                            bool isRun = IsGameRunning(bp, exePath, running);

                            if (bp != null)
                            {
                                results[key] = BuildProfileFromBlueprint(bp, hw, true, isRun, "Steam", fullDir, exePath);
                            }
                            else
                            {
                                results[key] = BuildGenericInstalledProfile(key, name, "Steam", fullDir, exePath, isRun, hw);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static void ScanEpicGames(List<GameBlueprint> blueprints, Dictionary<string, DetectedGameProfile> results, HashSet<string> running, HardwareProfile hw)
        {
            try
            {
                string manDir = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
                if (!Directory.Exists(manDir)) return;
                foreach (string f in Directory.GetFiles(manDir, "*.item"))
                {
                    try
                    {
                        string json = File.ReadAllText(f);
                        Dictionary<string, object> d = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                        if (d == null || !d.ContainsKey("DisplayName")) continue;
                        string name = d["DisplayName"].ToString();
                        string loc = d.ContainsKey("InstallLocation") ? d["InstallLocation"].ToString() : "";
                        string launchExe = d.ContainsKey("LaunchExecutable") ? d["LaunchExecutable"].ToString() : "";
                        string exePath = (!string.IsNullOrEmpty(loc) && !string.IsNullOrEmpty(launchExe)) ? Path.Combine(loc, launchExe) : FindBestGameExe(loc, "");
                        if (!File.Exists(exePath)) exePath = FindBestGameExe(loc, "");

                        GameBlueprint bp = MatchBlueprint(blueprints, name);
                        string key = bp != null ? bp.Id : "epic_" + Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]", "");
                        bool isRun = IsGameRunning(bp, exePath, running);
                        results[key] = bp != null
                            ? BuildProfileFromBlueprint(bp, hw, true, isRun, "Epic Games", loc, exePath)
                            : BuildGenericInstalledProfile(key, name, "Epic Games", loc, exePath, isRun, hw);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void ScanRiotGames(List<GameBlueprint> blueprints, Dictionary<string, DetectedGameProfile> results, HashSet<string> running, HardwareProfile hw)
        {
            try
            {
                string[] roots = new string[] { @"C:\Riot Games", @"D:\Riot Games", @"E:\Riot Games" };
                foreach (string root in roots)
                {
                    if (!Directory.Exists(root)) continue;
                    string valDir = Path.Combine(root, @"VALORANT\live");
                    if (Directory.Exists(valDir))
                    {
                        string exe = Path.Combine(valDir, @"ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe");
                        GameBlueprint bp = blueprints.First(b => b.Id == "valorant");
                        results[bp.Id] = BuildProfileFromBlueprint(bp, hw, true, IsGameRunning(bp, exe, running), "Riot Client", valDir, File.Exists(exe) ? exe : "");
                    }
                    string lolDir = Path.Combine(root, "League of Legends");
                    if (Directory.Exists(lolDir))
                    {
                        string exe = Path.Combine(lolDir, @"Game\League of Legends.exe");
                        GameBlueprint bp = blueprints.First(b => b.Id == "lol");
                        results[bp.Id] = BuildProfileFromBlueprint(bp, hw, true, IsGameRunning(bp, exe, running), "Riot Client", lolDir, File.Exists(exe) ? exe : "");
                    }
                }
            }
            catch { }
        }

        private static void ScanOtherGames(List<GameBlueprint> blueprints, Dictionary<string, DetectedGameProfile> results, HashSet<string> running, HardwareProfile hw)
        {
            try
            {
                string fivem = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"FiveM\FiveM.exe");
                if (File.Exists(fivem))
                {
                    GameBlueprint bp = blueprints.First(b => b.Id == "gtav");
                    if (!results.ContainsKey(bp.Id))
                        results[bp.Id] = BuildProfileFromBlueprint(bp, hw, true, IsGameRunning(bp, fivem, running), "FiveM", Path.GetDirectoryName(fivem), fivem);
                }
                string mc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
                if (Directory.Exists(mc))
                {
                    GameBlueprint bp = blueprints.First(b => b.Id == "minecraft");
                    if (!results.ContainsKey(bp.Id))
                        results[bp.Id] = BuildProfileFromBlueprint(bp, hw, true, IsGameRunning(bp, "", running), "Minecraft Launcher", mc, "");
                }
            }
            catch { }
        }

        private static DetectedGameProfile BuildProfileFromBlueprint(GameBlueprint bp, HardwareProfile hw, bool installed, bool running, string launcher, string installDir, string exePath)
        {
            DetectedGameProfile p = new DetectedGameProfile();
            p.Id = bp.Id;
            p.Name = bp.Name;
            p.Genre = bp.Genre;
            p.Launcher = launcher;
            p.IsInstalled = installed;
            p.IsRunning = running;
            p.InstallDir = installDir;
            p.ExePath = exePath;
            p.ExeName = !string.IsNullOrEmpty(exePath) ? Path.GetFileName(exePath) : bp.DefaultExe;
            p.LaunchOptions = bp.LaunchOptions;
            p.TargetFpsAdvice = BuildHardwareFpsAdvice(hw, bp.IsCompetitive, bp.SupportsReflex);
            p.ZeroInputLagSummary = bp.BaseSummary + BuildGpuVendorNote(hw, bp.SupportsReflex, bp.SupportsDlss);

            // Clone base tips + inject hardware-personalized tips
            foreach (GameSettingTip tip in bp.BaseTips) p.InGameSettings.Add(tip);
            InjectHardwareSpecificGameTips(p.InGameSettings, hw, bp.SupportsReflex, bp.SupportsDlss, bp.IsCompetitive);

            PopulateAppliedFlags(p);
            return p;
        }

        private static DetectedGameProfile BuildGenericInstalledProfile(string id, string name, string launcher, string installDir, string exePath, bool running, HardwareProfile hw)
        {
            DetectedGameProfile p = new DetectedGameProfile();
            p.Id = id;
            p.Name = name;
            p.Genre = "Jogo Detectado";
            p.Launcher = launcher;
            p.IsInstalled = true;
            p.IsRunning = running;
            p.InstallDir = installDir;
            p.ExePath = exePath;
            p.ExeName = !string.IsNullOrEmpty(exePath) ? Path.GetFileName(exePath) : "";
            p.LaunchOptions = "";
            p.TargetFpsAdvice = BuildHardwareFpsAdvice(hw, true, true);
            p.ZeroInputLagSummary = "Jogo detectado automaticamente na sua biblioteca! Aplique o Perfil Zero Input Lag abaixo para forçar GPU de Alto Desempenho, Tela Cheia Exclusiva (FSO OFF) e prioridade otimizada." + BuildGpuVendorNote(hw, true, true);

            p.InGameSettings.Add(Tip("Modo de Exibição", "Tela Cheia Exclusiva (Fullscreen)", "Evita o buffer do compositor DWM do Windows, cortando 1–2 quadros de input lag."));
            p.InGameSettings.Add(Tip("V-Sync", "Desativado (OFF)", "V-Sync tradicional adiciona 20–50 ms de atraso no mouse."));
            p.InGameSettings.Add(Tip("Sombras, Nevoeiro e Pós-Processamento", "Baixo / Muito Baixo", "Reduz carga de GPU para manter o uso abaixo de 95% (evitando fila de renderização)."));
            InjectHardwareSpecificGameTips(p.InGameSettings, hw, true, true, true);

            PopulateAppliedFlags(p);
            return p;
        }

        private static void PopulateAppliedFlags(DetectedGameProfile p)
        {
            if (!string.IsNullOrEmpty(p.ExePath))
            {
                string gpuVal = HardwareScanner.ReadString(Registry.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", p.ExePath, "");
                p.GpuPrefApplied = gpuVal.Contains("GpuPreference=2");

                string fsoVal = HardwareScanner.ReadString(Registry.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", p.ExePath, "");
                p.FsoDisabled = fsoVal.IndexOf("DISABLEDXMAXIMIZEDWINDOWEDMODE", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            if (!string.IsNullOrEmpty(p.ExeName))
            {
                string ifeoPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + p.ExeName + @"\PerfOptions";
                p.IfeoHighPriority = HardwareScanner.ReadDword(Registry.LocalMachine, ifeoPath, "CpuPriorityClass", 0) == 3;
            }
            p.ProfileApplied = p.GpuPrefApplied || p.FsoDisabled || p.IfeoHighPriority;
        }

        private static string BuildHardwareFpsAdvice(HardwareProfile hw, bool competitive, bool supportsReflex)
        {
            int hz = hw != null && hw.PrimaryRefreshRateHz > 0 ? hw.PrimaryRefreshRateHz : 60;
            string gpu = hw != null && hw.PrimaryGpu != null ? hw.PrimaryGpu.Name : "sua GPU";
            if (hz >= 120)
            {
                if (competitive)
                    return string.Format("Monitor {0} Hz + {1}: mantenha FPS estável acima de {0} (ou limite em {2} FPS com G-Sync/FreeSync + {3}) para manter a GPU abaixo de 95% e zerar a fila de input lag.",
                        hz, gpu, hz - 3, supportsReflex ? "NVIDIA Reflex" : "Anti-Lag");
                return string.Format("Monitor {0} Hz + {1}: limite de {2} FPS com VRR/G-Sync garante frame time liso sem tearing e baixíssima latência.", hz, gpu, hz - 3);
            }
            return string.Format("Monitor {0} Hz + {1}: em jogos competitivos, limite em 120–144 FPS (múltiplo do monitor) com V-Sync OFF para reduzir atraso do mouse.", hz, gpu);
        }

        private static string BuildGpuVendorNote(HardwareProfile hw, bool reflex, bool dlss)
        {
            if (hw == null || hw.PrimaryGpu == null) return "";
            if (hw.PrimaryGpu.Vendor == "NVIDIA")
            {
                string extra = reflex ? " Ative NVIDIA Reflex em 'Ligado + Boost'." : " Use Modo de Baixa Latência: Ultra no Painel NVIDIA.";
                if (dlss) extra += " Use DLSS Qualidade se precisar de mais margem de FPS.";
                return extra;
            }
            if (hw.PrimaryGpu.Vendor == "AMD")
                return " Ative Radeon Anti-Lag no Adrenalin e desative Radeon Chill durante partidas competitivas.";
            return "";
        }

        private static void InjectHardwareSpecificGameTips(List<GameSettingTip> tips, HardwareProfile hw, bool reflex, bool dlss, bool comp)
        {
            if (hw == null || hw.PrimaryGpu == null) return;
            if (hw.PrimaryGpu.Vendor == "NVIDIA")
            {
                if (reflex) tips.Insert(0, Tip("NVIDIA Reflex Low Latency", "Ligado + Boost", "Sincroniza CPU/GPU em tempo real no seu " + hw.PrimaryGpu.Name + ", eliminando fila de renderização (-30% a -50% de latência)."));
                if (dlss && hw.PrimaryGpu.Name.ToUpperInvariant().Contains("RTX"))
                    tips.Add(Tip("Upscaling NVIDIA DLSS", comp ? "Desempenho / Qualidade" : "Qualidade", "Sua " + hw.PrimaryGpu.Name + " possui Tensor Cores dedicados — DLSS dá +25% a +40% de FPS com perda visual mínima."));
            }
            else if (hw.PrimaryGpu.Vendor == "AMD")
            {
                tips.Insert(0, Tip("AMD Radeon Anti-Lag", "Ativado (Adrenalin)", "Reduz latência entre clique do mouse e quadro renderizado na sua " + hw.PrimaryGpu.Name + "."));
            }

            if (hw.PrimaryGpu.VramGb >= 10)
            {
                tips.Add(Tip("Texturas (Sua VRAM: " + hw.PrimaryGpu.VramGb + " GB)", "Médio ou Alto", "Com " + hw.PrimaryGpu.VramGb + " GB de VRAM, texturas no Médio/Alto praticamente não custam FPS nem aumentam input lag."));
            }
            else if (hw.PrimaryGpu.VramGb > 0 && hw.PrimaryGpu.VramGb <= 4)
            {
                tips.Add(Tip("Texturas (Sua VRAM: " + hw.PrimaryGpu.VramGb + " GB)", "Baixo", "Evita estouro de VRAM e travamentos pesados (stuttering) durante trocas de tiro."));
            }
        }

        private static List<GameBlueprint> GetCatalogBlueprints()
        {
            List<GameBlueprint> list = new List<GameBlueprint>();

            list.Add(new GameBlueprint
            {
                Id = "pubg",
                Name = "PUBG: BATTLEGROUNDS",
                Aliases = new string[] { "pubg", "battlegrounds", "tslgame" },
                Genre = "Battle Royale / Competitivo",
                DefaultExe = "TslGame.exe",
                LaunchOptions = "-USEALLAVAILABLECORES -malloc=system",
                SupportsReflex = true,
                SupportsDlss = false,
                IsCompetitive = true,
                BaseSummary = "PUBG é sensível à latência de CPU/RAM e DirectX. Usar DirectX 11 Enhanced + Sombras/Folhagem Muito Baixo maximiza visibilidade de inimigos e reduz input lag em combates.",
                BaseTips = new List<GameSettingTip> {
                    Tip("Versão DirectX", "DirectX 11 Enhanced", "Melhor estabilidade de 1% lows e menor latência que DX12 na maioria das GPUs no PUBG."),
                    Tip("Modo de Tela", "Tela Cheia (Fullscreen)", "Elimina atraso do compositor do Windows."),
                    Tip("Pós-Processamento, Sombras, Efeitos e Folhagem", "Muito Baixo", "Aumenta FPS em +35% e melhora nitidez de inimigos em áreas abertas."),
                    Tip("Anti-Aliasing & Distância de Visão", "Médio ou Baixo", "Mantém boa visibilidade à longa distância sem pesar na GPU."),
                    Tip("Motion Blur & V-Sync", "Desativados", "Remove borramento e atraso de quadro.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "cs2",
                Name = "Counter-Strike 2",
                Aliases = new string[] { "counter-strike 2", "cs2", "counter-strike" },
                Genre = "FPS Tático Competitivo",
                DefaultExe = "cs2.exe",
                LaunchOptions = "-high -novid +fps_max 0",
                SupportsReflex = true,
                SupportsDlss = false,
                IsCompetitive = true,
                BaseSummary = "No CS2, input lag baixo depende de manter a GPU abaixo de 95% de uso, Reflex ativo e Boost Player Contrast ligado.",
                BaseTips = new List<GameSettingTip> {
                    Tip("Boost Player Contrast", "Ativado", "Melhora visibilidade sem impacto relevante de latência."),
                    Tip("Anti-Aliasing (MSAA)", "2x ou 4x CMAA2", "Evite 8x MSAA para não saturar a GPU e gerar input lag."),
                    Tip("Qualidade Global de Sombras", "Médio ou Alto (Dinâmicas: Tudo)", "Permite ver sombras de inimigos atrás de paredes."),
                    Tip("Detalhes de Shader / Partículas / Oclusão", "Baixo / Desativado", "Maximiza 1% lows durante smokes e molotovs."),
                    Tip("FidelityFX Super Resolution", "Desativado (Nativo)", "Mantém imagem limpa sem borramento em pixels distantes.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "valorant",
                Name = "VALORANT",
                Aliases = new string[] { "valorant" },
                Genre = "FPS Tático Competitivo",
                DefaultExe = "VALORANT-Win64-Shipping.exe",
                LaunchOptions = "",
                SupportsReflex = true,
                SupportsDlss = false,
                IsCompetitive = true,
                BaseSummary = "VALORANT é fortemente limitado pela CPU. Ative Raw Input Buffer (essencial para mouses 1000Hz–8000Hz) e Renderização Multithreaded.",
                BaseTips = new List<GameSettingTip> {
                    Tip("Buffer de Entrada Bruta (Raw Input Buffer)", "LIGADO", "Reduz drasticamente a latência do mouse e evita engasgos com mouses de alto polling rate."),
                    Tip("Renderização Multithreaded", "LIGADO", "Usa todos os núcleos da sua CPU para multiplicar os FPS."),
                    Tip("Qualidade de Material, Detalhe e UI", "Baixo", "Menor poluição visual e frame time consistente."),
                    Tip("Vinheta, VSync, Bloom e Distorção", "Desativados", "Zero pós-processamento para menor tempo de quadro.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "fortnite",
                Name = "Fortnite",
                Aliases = new string[] { "fortnite" },
                Genre = "Battle Royale / Competitivo",
                DefaultExe = "FortniteClient-Win64-Shipping.exe",
                LaunchOptions = "-USEALLAVAILABLECORES -nosplash",
                SupportsReflex = true,
                SupportsDlss = true,
                IsCompetitive = true,
                BaseSummary = "Para o menor input lag absoluto em Fortnite, use Modo Desempenho (Performance Mode) ou DirectX 12 com Nanite/Lumen desligados.",
                BaseTips = new List<GameSettingTip> {
                    Tip("Modo de Renderização", "Desempenho (Menor Latência) ou DirectX 12", "Modo Desempenho entrega o menor input lag em construções e end-game."),
                    Tip("Nanite, Lumen e Sombras", "Desativados", "Essenciais desligados para não derrubar os FPS pela metade."),
                    Tip("Malhas (Meshes)", "Baixo ou Alto (Competitivo)", "Malhas no Baixo reduzem uso de CPU/GPU em lutas intensas."),
                    Tip("Replays (Gravar Replays)", "Desativados", "Reduz gravação constante em disco e melhora 1% lows.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "warzone",
                Name = "Call of Duty / Warzone",
                Aliases = new string[] { "call of duty", "warzone", "modern warfare", "black ops" },
                Genre = "FPS / Battle Royale",
                DefaultExe = "cod.exe",
                LaunchOptions = "",
                SupportsReflex = true,
                SupportsDlss = true,
                IsCompetitive = true,
                BaseSummary = "Warzone exige ajuste fino de VRAM Scale Target (75%–80%) e Desligamento de Streaming de Texturas sob Demanda para eliminar packet burst e input lag.",
                BaseTips = new List<GameSettingTip> {
                    Tip("On-Demand Texture Streaming", "Mínimo / Desativado", "Evita picos de ping e engasgos por download de texturas durante a partida."),
                    Tip("VRAM Scale Target", "75% a 80%", "Previne travamentos por alocação excessiva de memória de vídeo."),
                    Tip("Upscaling / Nitidez", "FidelityFX CAS (70%) ou DLSS", "FidelityFX CAS entrega imagem cristalina com latência mínima."),
                    Tip("Sombras, Reflexos, Clima e Profundidade de Campo", "Baixo / Desativado", "Ganha +40% de FPS e facilita enxergar inimigos em cantos escuros.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "gtav",
                Name = "GTA V / FiveM",
                Aliases = new string[] { "grand theft auto v", "gta v", "gta5", "fivem" },
                Genre = "Mundo Aberto / RP",
                DefaultExe = "GTA5.exe",
                LaunchOptions = "",
                SupportsReflex = false,
                SupportsDlss = false,
                IsCompetitive = false,
                BaseSummary = "A engine RAGE do GTA V/FiveM sofre stutters acima de ~165 FPS! Travar FPS pouco abaixo do teto e reduzir Grama (Grass Quality) elimina engasgos.",
                BaseTips = new List<GameSettingTip> {
                    Tip("Qualidade da Grama (Grass Quality)", "Normal", "Configuração que mais derruba FPS no GTA V/FiveM — deixar em Normal dá ganho massivo."),
                    Tip("MSAA & Reflexo MSAA", "Desativado", "Extremamente pesado na engine RAGE; prefira FXAA ou resolução nativa."),
                    Tip("Extended Distance Scaling (Avançado)", "0% (Desativado)", "Evita gargalo de CPU em servidores FiveM cheios."),
                    Tip("Mouse Input Method", "Raw Input", "Garante resposta direta do mouse sem suavização da engine.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "apex",
                Name = "Apex Legends",
                Aliases = new string[] { "apex legends", "r5apex" },
                Genre = "Battle Royale / FPS",
                DefaultExe = "r5apex.exe",
                LaunchOptions = "+fps_max 190 -novid -high",
                SupportsReflex = true,
                SupportsDlss = false,
                IsCompetitive = true,
                BaseSummary = "Apex Legends roda na engine Source modificada e se beneficia muito de Reflex Enabled+Boost, Spot Shadow Detail OFF e FPS estável abaixo de 190.",
                BaseTips = new List<GameSettingTip> {
                    Tip("Anti-Aliasing (TSAA)", "Desativado (ou TSAA se preferir nitidez)", "Desativar reduz leve atraso de pós-processamento."),
                    Tip("Volumetric Lighting & Dynamic Spot Shadows", "Desativados", "Remove quedas bruscas de FPS em combates abertos."),
                    Tip("Texture Streaming Budget", "4–6 GB (ou 8 GB com 12GB VRAM)", "Mantém texturas nítidas sem engasgos de streaming.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "lol",
                Name = "League of Legends",
                Aliases = new string[] { "league of legends" },
                Genre = "MOBA Competitivo",
                DefaultExe = "League of Legends.exe",
                LaunchOptions = "",
                SupportsReflex = false,
                SupportsDlss = false,
                IsCompetitive = true,
                BaseSummary = "No LoL, feche o Cliente durante o jogo (configuração nativa) e desative Previsão de Movimento para resposta instantânea de cliques.",
                BaseTips = new List<GameSettingTip> {
                    Tip("Fechar cliente durante o jogo", "Sempre (Modo Baixo Desempenho)", "Libera 500MB+ de RAM e evita travadinhas causadas pelo navegador do cliente."),
                    Tip("Usar Previsão de Movimento", "Desativado", "Evita teleporte visual do campeão e atraso percebido em kiting."),
                    Tip("Aguardar Sincronização Vertical (V-Sync)", "Desativado", "Menor atraso entre clique direito e ação.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "r6",
                Name = "Rainbow Six Siege",
                Aliases = new string[] { "rainbow six", "siege" },
                Genre = "FPS Tático Competitivo",
                DefaultExe = "RainbowSix.exe",
                LaunchOptions = "",
                SupportsReflex = true,
                SupportsDlss = true,
                IsCompetitive = true,
                BaseSummary = "Use DX11/Vulkan conforme estabilidade, Raw Input ligado e Sombras no Médio (para ver sombras dinâmicas de operadores).",
                BaseTips = new List<GameSettingTip> {
                    Tip("Entrada Bruta (Raw Input Mouse/Teclado)", "LIGADO", "Resposta 1:1 direta sem filtro do Windows."),
                    Tip("Sombras", "Médio", "Permite ver sombras de inimigos com custo mínimo de FPS."),
                    Tip("LOD Quality", "Ultra ou Alto", "Mantém modelos de operadores nítidos à distância."),
                    Tip("Oclusão de Ambiente & Efeitos de Lente", "Desativados", "Aumenta visibilidade e reduz tempo de renderização.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "rocketleague",
                Name = "Rocket League",
                Aliases = new string[] { "rocket league" },
                Genre = "Esporte Competitivo",
                DefaultExe = "RocketLeague.exe",
                LaunchOptions = "",
                SupportsReflex = false,
                SupportsDlss = false,
                IsCompetitive = true,
                BaseSummary = "Rocket League exige frame time perfeitamente constante (240 ou 360 FPS) e V-Sync OFF para precisão mecânica no controle ou teclado.",
                BaseTips = new List<GameSettingTip> {
                    Tip("Quadros por Segundo (FPS)", "240 FPS ou 360 FPS (Múltiplo de 120Hz)", "Reduz latência de leitura do controle/teclado na física de 120Hz do jogo."),
                    Tip("V-Sync, Weather Effects, Lens Flares, Bloom", "Desativados", "Zero atraso extra e campo visual totalmente limpo.")
                }
            });

            list.Add(new GameBlueprint
            {
                Id = "minecraft",
                Name = "Minecraft",
                Aliases = new string[] { "minecraft" },
                Genre = "Sandbox / PvP",
                DefaultExe = "javaw.exe",
                LaunchOptions = "",
                SupportsReflex = false,
                SupportsDlss = false,
                IsCompetitive = false,
                BaseSummary = "Para Minecraft Java com máximo FPS e zero travamentos, use Sodium + Lithium (Fabric) e aloque 4–6 GB de RAM (não aloque 16GB+, pois piora pausas do Garbage Collector!).",
                BaseTips = new List<GameSettingTip> {
                    Tip("Mod de Renderização", "Sodium + Lithium + FerriteCore", "Multiplica os FPS em 3x a 5x comparado ao Vanilla/OptiFine."),
                    Tip("Alocação de RAM (JVM)", "4 GB a 6 GB (-Xmx4G)", "Alocar RAM demais causa pausas de Garbage Collection (stutters)."),
                    Tip("V-Sync & Entity Shadows", "Desativados", "Reduz latência em PvP e aumenta FPS em farms.")
                }
            });

            return list;
        }

        private static GameBlueprint MatchBlueprint(List<GameBlueprint> list, string name)
        {
            string lower = name.ToLowerInvariant();
            foreach (GameBlueprint bp in list)
            {
                if (lower.Contains(bp.Name.ToLowerInvariant())) return bp;
                foreach (string alias in bp.Aliases)
                {
                    if (lower.Contains(alias)) return bp;
                }
            }
            return null;
        }

        private static bool IsBlueprintRunning(GameBlueprint bp, HashSet<string> running)
        {
            if (bp == null || string.IsNullOrEmpty(bp.DefaultExe)) return false;
            string pName = Path.GetFileNameWithoutExtension(bp.DefaultExe);
            return running.Contains(pName);
        }

        private static bool IsGameRunning(GameBlueprint bp, string exePath, HashSet<string> running)
        {
            if (!string.IsNullOrEmpty(exePath))
            {
                string p = Path.GetFileNameWithoutExtension(exePath);
                if (running.Contains(p)) return true;
            }
            return IsBlueprintRunning(bp, running);
        }

        private static string FindBestGameExe(string dir, string preferredExe)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "";
            try
            {
                if (!string.IsNullOrEmpty(preferredExe))
                {
                    string[] exact = Directory.GetFiles(dir, preferredExe, SearchOption.AllDirectories);
                    if (exact.Length > 0) return exact[0];
                }
                string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
                string best = "";
                long bestSize = 0;
                foreach (string f in exes)
                {
                    string n = Path.GetFileName(f).ToLowerInvariant();
                    if (n.Contains("unins") || n.Contains("crash") || n.Contains("setup") || n.Contains("redist") || n.Contains("dxsetup") || n.Contains("vc_redist") || n.Contains("battleye") || n.Contains("easyanticheat"))
                        continue;
                    long sz = new FileInfo(f).Length;
                    if (sz > bestSize) { bestSize = sz; best = f; }
                }
                return best;
            }
            catch { return ""; }
        }

        private static string ExtractAcfField(string content, string field)
        {
            Match m = Regex.Match(content, "\"" + field + "\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        private static GameSettingTip Tip(string setting, string val, string reason)
        {
            GameSettingTip t = new GameSettingTip();
            t.Setting = setting;
            t.RecommendedValue = val;
            t.Reason = reason;
            return t;
        }
    }
}

