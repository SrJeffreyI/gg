using System;
using System.Collections.Generic;
using System.Text;

namespace VeloxOptimizer
{
    public class OneClickReport
    {
        public string ModeName { get; set; }
        public int ScoreBefore { get; set; }
        public int ScoreAfter { get; set; }
        public int StepsSucceeded { get; set; }
        public int StepsTotal { get; set; }
        public List<string> StepSummaries { get; set; }

        public OneClickReport()
        {
            StepSummaries = new List<string>();
        }
    }

    public static class OneClickOptimizerEngine
    {
        public static OneClickReport RunOneClickOptimization(string mode, Action<int, string> onProgress)
        {
            bool extreme = string.Equals(mode, "extreme", StringComparison.OrdinalIgnoreCase);
            OneClickReport rep = new OneClickReport();
            rep.ModeName = extreme ? "Modo Competitivo Extremo (Máximo FPS)" : "Otimização Total 1-Clique (Seguro & Recomendado)";

            HardwareProfile hw = Program.GetOrScanHardware(false);
            List<TweakItem> beforeTweaks = TweakEngine.GetAllTweaks(hw);
            rep.ScoreBefore = AdvisorEngine.Analyze(hw, beforeTweaks).OverallScore;

            List<KeyValuePair<string, Func<ActionResult>>> steps = new List<KeyValuePair<string, Func<ActionResult>>>();

            // 1. Smart Boost Windows Tweaks
            steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                "Otimizações Windows (Energia, MPO, PCIe ASPM, MMCSS, Nagle, GameDVR, Widgets)",
                delegate { return TweakEngine.ApplySmartBoost(hw); }));

            // 2. Input Lag Zero Pack + Timer 0.5ms
            steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                "Pack Zero Input Lag (Raw 1:1, USB Suspend OFF, Teclado Rápido)",
                delegate { return InputLatencyEngine.ApplyZeroInputLagPack(hw); }));

            steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                "Windows Timer Resolution 0.5 ms",
                delegate { return InputLatencyEngine.SetTimerBoost(true); }));

            // 3. Services + Background Apps + Telemetry Tasks
            steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                extreme ? "Serviços Windows (Perfil Competitivo + Svchost)" : "Serviços Windows (Perfil Recomendado)",
                delegate { return ServicesEngine.ApplyProfile(extreme ? "competitivo" : "recomendado", hw, extreme); }));

            steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                "Desativar Apps em Segundo Plano, Edge Background e Tarefas Telemetria",
                delegate
                {
                    ServicesEngine.SetBackgroundAppsDisabled(true);
                    ServicesEngine.SetEdgeBackgroundDisabled(true);
                    ServicesEngine.SetTelemetryTasksDisabled(true);
                    return ActionResult.Ok("Apps em segundo plano, Edge Background e tarefas de telemetria desativados.");
                }));

            // 4. Network NIC Gaming + DNS Flush
            steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                "Otimizar Placa de Rede (NIC Gaming) e Limpar Cache DNS",
                delegate
                {
                    ActionResult r1 = NetworkEngine.OptimizeNicGaming(true);
                    NetworkEngine.FlushNetwork(false);
                    return r1;
                }));

            // 5. Launchers & Apps (Steam, Discord, Epic, Spotify, Browsers, Audio Ducking)
            steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                "Otimizar Launchers & Apps (Steam, Discord, Epic, Navegadores, Audio Ducking)",
                delegate { return AppOptimizerEngine.OptimizeAllDetectedApps(); }));

            // 6. Junk Safe Clean + Standby RAM Flush
            steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                "Limpar Temporários Seguros e Liberar Memória Standby RAM",
                delegate
                {
                    List<JunkCategory> cats = CleanerEngine.ScanJunkCategories();
                    List<string> safeIds = new List<string>();
                    if (cats != null)
                    {
                        foreach (JunkCategory c in cats)
                            if (c.SafeByDefault) safeIds.Add(c.Id);
                    }
                    if (safeIds.Count > 0) CleanerEngine.CleanJunk(safeIds);
                    return CleanerEngine.FlushStandbyMemory();
                }));

            // 7. Extra Extreme steps
            if (extreme)
            {
                steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                    "Desativar WMI Autologgers de Telemetria (ETW)",
                    delegate { return GgosEngine.DisableAllTelemetryAutologgers(true); }));

                steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                    "Ativar PCI MSI Mode em GPUs, USB e Rede",
                    delegate
                    {
                        List<PciMsiDeviceItem> devs = DriverEngine.ScanPciMsiDevices();
                        int changed = 0;
                        if (devs != null)
                        {
                            foreach (PciMsiDeviceItem d in devs)
                            {
                                if (!d.MsiSupported)
                                {
                                    ActionResult r = DriverEngine.SetPciMsiDevice(d.PnpDeviceId, true, d.Priority);
                                    if (r.Success) changed++;
                                }
                            }
                        }
                        return ActionResult.Ok(changed > 0 ? (changed + " dispositivo(s) PCI atualizados para MSI Mode!") : "Todos os dispositivos PCI compatíveis já estão em MSI Mode.");
                    }));

                steps.Add(new KeyValuePair<string, Func<ActionResult>>(
                    "Limpar Shader Cache da GPU (NVIDIA / AMD / DirectX)",
                    delegate { return DriverEngine.CleanGpuShaderCache(); }));
            }

            rep.StepsTotal = steps.Count;
            for (int i = 0; i < steps.Count; i++)
            {
                string stepName = steps[i].Key;
                int pct = (int)Math.Round(((i + 0.2) / steps.Count) * 100.0);
                if (onProgress != null) onProgress(pct, string.Format("({0}/{1}) {2}...", i + 1, steps.Count, stepName));

                try
                {
                    ActionResult r = steps[i].Value();
                    if (r != null && r.Success)
                    {
                        rep.StepsSucceeded++;
                        rep.StepSummaries.Add("[OK] " + stepName + " -> " + r.Message);
                    }
                    else
                    {
                        rep.StepSummaries.Add("[AVISO] " + stepName + " -> " + (r != null ? r.Message : "Ignorado"));
                    }
                }
                catch (Exception ex)
                {
                    rep.StepSummaries.Add("[ERRO] " + stepName + " -> " + ex.Message);
                }
            }

            if (onProgress != null) onProgress(98, "Recalculando pontuação final do PC...");
            HardwareProfile hwAfter = Program.GetOrScanHardware(true);
            List<TweakItem> afterTweaks = TweakEngine.GetAllTweaks(hwAfter);
            rep.ScoreAfter = AdvisorEngine.Analyze(hwAfter, afterTweaks).OverallScore;

            AuditLogger.Log("ONE_CLICK_OPT", rep.ModeName, string.Format("{0}/{1} etapas OK | Score {2} -> {3}", rep.StepsSucceeded, rep.StepsTotal, rep.ScoreBefore, rep.ScoreAfter), true);
            if (onProgress != null) onProgress(100, "Otimização 1-Clique concluída!");
            return rep;
        }
    }
}
