using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VeloxOptimizer
{
    public static class ProfileEngine
    {
        private static object _lock = new object();

        private class ProfileStoreData
        {
            public string ActiveProfileId { get; set; }
            public List<OptimizationProfile> CustomProfiles { get; set; }
            public ProfileStoreData()
            {
                ActiveProfileId = "";
                CustomProfiles = new List<OptimizationProfile>();
            }
        }

        private static string StorePath
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "profiles.json");
            }
        }

        private static List<OptimizationProfile> GetBuiltInProfiles()
        {
            List<OptimizationProfile> list = new List<OptimizationProfile>();

            list.Add(new OptimizationProfile
            {
                Id = "builtin_competitivo",
                Name = "Competitivo FPS",
                Description = "Máximo FPS e menor input lag: Boost do Setup, Mouse/Teclado Zero Lag, Timer 0.5 ms, Serviços Recomendado + svchost agrupado e Apps em 2º plano OFF.",
                Badge = "ZERO INPUT LAG",
                Accent = "cyan",
                IsBuiltIn = true,
                ApplySetupTweaks = true,
                ApplyInputZeroLag = true,
                ServicesTier = "recomendado",
                GroupSvchost = true,
                DisableBgApps = true,
                ColorPreset = "none",
                EnableTimer05ms = true
            });

            list.Add(new OptimizationProfile
            {
                Id = "builtin_gamer",
                Name = "Gamer Equilibrado",
                Description = "Equilíbrio ideal para jogar e usar no dia a dia: otimizações seguras do Setup, Mira Raw/USB sem suspensão e serviços Básicos (mantém 100% dos recursos).",
                Badge = "RECOMENDADO",
                Accent = "emerald",
                IsBuiltIn = true,
                ApplySetupTweaks = true,
                ApplyInputZeroLag = true,
                ServicesTier = "basico",
                GroupSvchost = false,
                DisableBgApps = true,
                ColorPreset = "none",
                EnableTimer05ms = false
            });

            list.Add(new OptimizationProfile
            {
                Id = "builtin_produtividade",
                Name = "Trabalho & Leveza",
                Description = "Sistema ágil, limpo e silencioso: telemetria/anúncios OFF, busca local rápida, menus instantâneos, Edge/Apps em 2º plano OFF e serviços Básicos.",
                Badge = "LEVE & PRIVADO",
                Accent = "violet",
                IsBuiltIn = true,
                ApplySetupTweaks = false,
                ApplyInputZeroLag = false,
                ServicesTier = "basico",
                GroupSvchost = false,
                DisableBgApps = true,
                ColorPreset = "none",
                EnableTimer05ms = false
            });

            return list;
        }

        public static ProfilesResponse GetAll()
        {
            lock (_lock)
            {
                ProfileStoreData store = LoadStore();
                ProfilesResponse resp = new ProfilesResponse();
                resp.ActiveProfileId = store.ActiveProfileId;
                resp.Profiles.AddRange(GetBuiltInProfiles());
                if (store.CustomProfiles != null) resp.Profiles.AddRange(store.CustomProfiles);
                return resp;
            }
        }

        public static ActionResult SaveCustom(OptimizationProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.Name))
                return ActionResult.Fail("Informe um nome para o perfil personalizado.");

            lock (_lock)
            {
                ProfileStoreData store = LoadStore();
                if (store.CustomProfiles == null) store.CustomProfiles = new List<OptimizationProfile>();

                profile.Id = "custom_" + DateTime.Now.Ticks.ToString();
                profile.Name = profile.Name.Trim();
                profile.Description = string.IsNullOrWhiteSpace(profile.Description)
                    ? BuildAutoDescription(profile)
                    : profile.Description.Trim();
                profile.Badge = "PERSONALIZADO";
                profile.Accent = "amber";
                profile.IsBuiltIn = false;

                store.CustomProfiles.Add(profile);
                SaveStore(store);

                AuditLogger.Log("PERFIL_CRIAR", profile.Name, profile.Description, true);
                return ActionResult.Ok("Perfil personalizado '" + profile.Name + "' salvo na Visão Geral!", GetAll());
            }
        }

        public static ActionResult DeleteCustom(string id)
        {
            lock (_lock)
            {
                ProfileStoreData store = LoadStore();
                if (store.CustomProfiles == null) return ActionResult.Fail("Perfil não encontrado.");
                int removed = store.CustomProfiles.RemoveAll(p => p.Id == id);
                if (removed == 0) return ActionResult.Fail("Perfis nativos não podem ser excluídos.");
                if (store.ActiveProfileId == id) store.ActiveProfileId = "";
                SaveStore(store);
                AuditLogger.Log("PERFIL_EXCLUIR", id, "Perfil personalizado removido", true);
                return ActionResult.Ok("Perfil removido com sucesso!", GetAll());
            }
        }

        public static ActionResult Apply(string id, HardwareProfile hw)
        {
            ProfilesResponse all = GetAll();
            OptimizationProfile prof = all.Profiles.FirstOrDefault(p => p.Id == id);
            if (prof == null) return ActionResult.Fail("Perfil não encontrado: " + id);

            List<string> summary = new List<string>();

            if (prof.ApplySetupTweaks)
            {
                TweakEngine.ApplySmartBoost(hw);
                summary.Add("Boost do Setup");
            }
            else if (prof.Id == "builtin_produtividade")
            {
                // Productivity safe privacy & UI snappiness without forcing Ultimate power plan
                string[] prodIds = new string[] { "disable_telemetry", "disable_ads_tips", "disable_bing_search", "snappy_ui", "show_extensions", "ntfs_lastaccess" };
                foreach (string tid in prodIds) TweakEngine.ApplyTweak(tid, true, hw);
                summary.Add("Privacidade & UI Ágil");
            }

            if (prof.ApplyInputZeroLag)
            {
                InputLatencyEngine.ApplyZeroInputLagPack(hw);
                summary.Add("Mouse/Teclado Zero Lag");
            }

            if (!string.IsNullOrEmpty(prof.ServicesTier) && prof.ServicesTier != "none")
            {
                ServicesEngine.ApplyProfile(prof.ServicesTier, hw, prof.GroupSvchost);
                summary.Add("Serviços (" + prof.ServicesTier + ")");
            }
            else if (prof.GroupSvchost)
            {
                ServicesEngine.SetSvchostGrouping(true, hw);
                summary.Add("svchost agrupado");
            }

            if (prof.DisableBgApps)
            {
                ServicesEngine.SetBackgroundAppsDisabled(true);
                ServicesEngine.SetEdgeBackgroundDisabled(true);
                ServicesEngine.SetTelemetryTasksDisabled(true);
                summary.Add("Apps em 2º plano OFF");
            }

            if (!string.IsNullOrEmpty(prof.ColorPreset) && prof.ColorPreset != "none")
            {
                if (prof.ColorPreset == "fps") DisplayEngine.ApplyColorProfile(1.18, 2, 106, 0, 82, "FPS Competitivo", false);
                else if (prof.ColorPreset == "vivid") DisplayEngine.ApplyColorProfile(1.02, 0, 108, 0, 72, "Cores Vivas", false);
                else if (prof.ColorPreset == "night") DisplayEngine.ApplyColorProfile(0.98, -2, 98, 26, 50, "Conforto Noturno", false);
                else if (prof.ColorPreset == "padrao") DisplayEngine.ApplyColorProfile(1.0, 0, 100, 0, 50, "Padrão", true);
                summary.Add("Cor: " + prof.ColorPreset.ToUpperInvariant());
            }

            if (prof.EnableTimer05ms)
            {
                InputLatencyEngine.SetTimerBoost(true);
                summary.Add("Timer 0.5 ms");
            }

            lock (_lock)
            {
                ProfileStoreData store = LoadStore();
                store.ActiveProfileId = prof.Id;
                SaveStore(store);
            }

            AuditLogger.Log("PERFIL_APLICAR", prof.Name, string.Join(" + ", summary.ToArray()), true);
            return ActionResult.Ok(string.Format("Perfil '{0}' aplicado com sucesso! ({1})", prof.Name, string.Join(", ", summary.ToArray())));
        }

        private static string BuildAutoDescription(OptimizationProfile p)
        {
            List<string> parts = new List<string>();
            if (p.ApplySetupTweaks) parts.Add("Boost Setup");
            if (p.ApplyInputZeroLag) parts.Add("Mouse/Teclado Zero Lag");
            if (!string.IsNullOrEmpty(p.ServicesTier) && p.ServicesTier != "none") parts.Add("Serviços " + p.ServicesTier);
            if (p.GroupSvchost) parts.Add("Agrupar svchost");
            if (p.DisableBgApps) parts.Add("Apps 2º plano OFF");
            if (!string.IsNullOrEmpty(p.ColorPreset) && p.ColorPreset != "none") parts.Add("Cor " + p.ColorPreset);
            if (p.EnableTimer05ms) parts.Add("Timer 0.5ms");
            return parts.Count > 0 ? string.Join(" • ", parts.ToArray()) : "Perfil personalizado gg";
        }

        public static Dictionary<string, object> ExportSnapshot()
        {
            Dictionary<string, object> snap = new Dictionary<string, object>();
            snap["format"] = "gg-config-snapshot-v1";
            snap["exportedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            ProfileStoreData store = LoadStore();
            snap["activeProfileId"] = store.ActiveProfileId ?? "";
            snap["customProfiles"] = store.CustomProfiles ?? new List<OptimizationProfile>();
            snap["gameMode"] = GameModeEngine.GetStatus();
            snap["displayColor"] = DisplayEngine.GetColorState();
            snap["audioProfile"] = AudioEngine.ReadActiveProfile();
            snap["appSettings"] = SettingsEngine.GetSettings();
            return snap;
        }

        public static ActionResult ImportSnapshot(Dictionary<string, object> snap)
        {
            if (snap == null) return ActionResult.Fail("Arquivo de configuração inválido.");
            int restoredParts = 0;
            try
            {
                // 1. Custom profiles
                if (snap.ContainsKey("customProfiles") && snap["customProfiles"] != null)
                {
                    string reJson = JsonHelper.Serialize(snap["customProfiles"]);
                    List<OptimizationProfile> list = JsonHelper.Deserialize<List<OptimizationProfile>>(reJson);
                    if (list != null)
                    {
                        lock (_lock)
                        {
                            ProfileStoreData store = LoadStore();
                            store.CustomProfiles = list;
                            if (snap.ContainsKey("activeProfileId") && snap["activeProfileId"] != null)
                                store.ActiveProfileId = snap["activeProfileId"].ToString();
                            SaveStore(store);
                            restoredParts++;
                        }
                    }
                }

                // 2. GameMode / Auto-ISLC / Watched Games / Auto-Audio
                if (snap.ContainsKey("gameMode") && snap["gameMode"] is Dictionary<string, object>)
                {
                    Dictionary<string, object> gm = (Dictionary<string, object>)snap["gameMode"];
                    if (gm.ContainsKey("autoDetect") && gm["autoDetect"] != null)
                        GameModeEngine.SetAutoDetect(Convert.ToBoolean(gm["autoDetect"]));
                    if (gm.ContainsKey("autoIslcEnabled") && gm["autoIslcEnabled"] != null)
                    {
                        int th = gm.ContainsKey("autoIslcThresholdMb") && gm["autoIslcThresholdMb"] != null ? Convert.ToInt32(gm["autoIslcThresholdMb"]) : 2048;
                        GameModeEngine.SetAutoIslc(Convert.ToBoolean(gm["autoIslcEnabled"]), th);
                    }
                    if (gm.ContainsKey("autoAudioProfile") && gm["autoAudioProfile"] != null)
                        GameModeEngine.SetAutoAudioProfile(gm["autoAudioProfile"].ToString());
                    if (gm.ContainsKey("watchedGames") && gm["watchedGames"] is System.Collections.IEnumerable)
                    {
                        foreach (object g in (System.Collections.IEnumerable)gm["watchedGames"])
                            if (g != null && !string.IsNullOrWhiteSpace(g.ToString())) GameModeEngine.AddWatchedGame(g.ToString());
                    }
                    restoredParts++;
                }

                // 3. Display Color Profile
                if (snap.ContainsKey("displayColor") && snap["displayColor"] is Dictionary<string, object>)
                {
                    Dictionary<string, object> c = (Dictionary<string, object>)snap["displayColor"];
                    double gamma = c.ContainsKey("Gamma") && c["Gamma"] != null ? Convert.ToDouble(c["Gamma"], System.Globalization.CultureInfo.InvariantCulture) : 1.0;
                    int bright = c.ContainsKey("Brightness") && c["Brightness"] != null ? Convert.ToInt32(c["Brightness"]) : 0;
                    int cont = c.ContainsKey("Contrast") && c["Contrast"] != null ? Convert.ToInt32(c["Contrast"]) : 100;
                    int warm = c.ContainsKey("Warmth") && c["Warmth"] != null ? Convert.ToInt32(c["Warmth"]) : 0;
                    int vib = c.ContainsKey("VibrancePercent") && c["VibrancePercent"] != null ? Convert.ToInt32(c["VibrancePercent"]) : 50;
                    string preset = c.ContainsKey("ActivePreset") && c["ActivePreset"] != null ? c["ActivePreset"].ToString() : "Importado";
                    DisplayEngine.ApplyColorProfile(gamma, bright, cont, warm, vib, preset, false);
                    restoredParts++;
                }

                // 4. Audio Profile
                if (snap.ContainsKey("audioProfile") && snap["audioProfile"] != null)
                {
                    string ap = snap["audioProfile"].ToString();
                    if (!string.IsNullOrEmpty(ap) && ap != "none")
                    {
                        AudioEngine.SetProfile(ap);
                        restoredParts++;
                    }
                }

                // 5. App Settings (Theme, UI, Startup)
                if (snap.ContainsKey("appSettings") && snap["appSettings"] is Dictionary<string, object>)
                {
                    Dictionary<string, object> raw = (Dictionary<string, object>)snap["appSettings"];
                    Dictionary<string, object> norm = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    if (raw.ContainsKey("Theme")) norm["theme"] = raw["Theme"];
                    if (raw.ContainsKey("EnableAnimations")) norm["enableAnimations"] = raw["EnableAnimations"];
                    if (raw.ContainsKey("CompactMode")) norm["compactMode"] = raw["CompactMode"];
                    if (raw.ContainsKey("AmbientGlow")) norm["ambientGlow"] = raw["AmbientGlow"];
                    if (raw.ContainsKey("ShowToasts")) norm["showToasts"] = raw["ShowToasts"];
                    if (raw.ContainsKey("TelemetryIntervalMs")) norm["telemetryIntervalMs"] = raw["TelemetryIntervalMs"];
                    if (raw.ContainsKey("DefaultStartView")) norm["defaultStartView"] = raw["DefaultStartView"];
                    if (raw.ContainsKey("AutoTimer05Ms")) norm["autoTimer05Ms"] = raw["AutoTimer05Ms"];
                    SettingsEngine.UpdateSettings(norm);
                    restoredParts++;
                }

                AuditLogger.Log("SNAPSHOT_IMPORT", "Backup .gg.json", restoredParts + " módulos restaurados", true);
                return ActionResult.Ok(string.Format("Configurações importadas com sucesso! ({0} módulos restaurados: perfis, Modo Jogo/ISLC, cores e áudio).", restoredParts), GetAll());
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao importar arquivo .gg.json: " + ex.Message);
            }
        }

        private static ProfileStoreData LoadStore()
        {
            try
            {
                if (!File.Exists(StorePath)) return new ProfileStoreData();
                string json = File.ReadAllText(StorePath, Encoding.UTF8);
                ProfileStoreData d = JsonHelper.Deserialize<ProfileStoreData>(json);
                return d != null ? d : new ProfileStoreData();
            }
            catch { return new ProfileStoreData(); }
        }

        private static void SaveStore(ProfileStoreData data)
        {
            try { File.WriteAllText(StorePath, JsonHelper.Serialize(data), Encoding.UTF8); }
            catch { }
        }
    }
}

