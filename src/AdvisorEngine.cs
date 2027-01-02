using System;
using System.Collections.Generic;
using System.Linq;

namespace VeloxOptimizer
{
    public static class AdvisorEngine
    {
        public static SetupAnalysis Analyze(HardwareProfile hw, List<TweakItem> tweaks)
        {
            SetupAnalysis analysis = new SetupAnalysis();

            // 1. Classify Setup Tier & Persona
            ClassifySetup(hw, analysis);

            // 2. Hardware Strengths & Bottleneck / BIOS Advisor
            EvaluateHardwareInsights(hw, analysis);

            // 3. Build Tailored Recommendations from Tweaks + Hardware-Specific Guides
            foreach (TweakItem t in tweaks)
            {
                if (!t.RecommendedForSetup) continue;
                SetupRecommendation rec = new SetupRecommendation();
                rec.Id = "rec_" + t.Id;
                rec.TweakId = t.Id;
                rec.Title = t.Name;
                rec.Category = t.Category;
                rec.ReasonForSetup = t.SetupNote;
                rec.Impact = t.ImpactTag;
                rec.Safety = t.Safety;
                rec.IsApplied = t.IsApplied;
                rec.Status = t.IsApplied ? "Otimizado" : "Recomendado";
                rec.IsActionable = true;
                rec.ActionType = "tweak";
                analysis.Recommendations.Add(rec);
            }

            // Hardware-specific smart non-registry recommendations (BIOS, Drivers, Cleaner, DNS, Refresh Rate)
            if (hw.Ram.PossiblyMissingXmp)
            {
                SetupRecommendation xmp = new SetupRecommendation();
                xmp.Id = "guide_xmp";
                xmp.Title = "Ativar XMP / DOCP / EXPO na BIOS da Placa-Mãe";
                xmp.Category = "Memória & BIOS";
                xmp.ReasonForSetup = string.Format("Sua RAM {0} está rodando a {1} MHz (velocidade base JEDEC). Ativar XMP/DOCP pode elevar seus FPS mínimos (1% lows) em +10% a +20%!", hw.Ram.Generation, hw.Ram.SpeedMhz);
                xmp.Impact = "+10-20% 1% Lows";
                xmp.Safety = "Dica BIOS";
                xmp.Status = "Atenção";
                xmp.IsActionable = false;
                xmp.ActionType = "guide";
                xmp.ManualGuide = "Reinicie o PC -> pressione DEL/F2 para entrar na BIOS -> procure por XMP (Intel) ou DOCP/EXPO (AMD) -> selecione Profile 1 -> Salve e saia (F10).";
                analysis.Recommendations.Insert(0, xmp);
            }

            if (hw.Cpu.IsRyzen)
            {
                SetupRecommendation ryzen = new SetupRecommendation();
                ryzen.Id = "guide_ryzen_chipset";
                ryzen.Title = "Chipset AMD Ryzen & CPPC Preferred Cores";
                ryzen.Category = "CPU AMD";
                ryzen.ReasonForSetup = string.Format("Detectamos {0}. Drivers oficiais do Chipset AMD + CPPC na BIOS garantem que o Windows use os núcleos mais rápidos (Boost Precision).", hw.Cpu.Name);
                ryzen.Impact = "+Boost CPU";
                ryzen.Safety = "Dica Setup";
                ryzen.Status = "Recomendado";
                ryzen.IsActionable = false;
                ryzen.ActionType = "guide";
                ryzen.ManualGuide = "Mantenha o AMD Chipset Software atualizado pelo site oficial da AMD (amd.com/support) e habilite 'CPPC' e 'CPPC Preferred Cores' na BIOS.";
                analysis.Recommendations.Add(ryzen);
            }

            if (hw.Cpu.IsIntelHybrid && !hw.Os.IsWindows11)
            {
                SetupRecommendation hybrid = new SetupRecommendation();
                hybrid.Id = "guide_intel_hybrid";
                hybrid.Title = "CPU Intel Híbrida (P-Cores + E-Cores) no Windows 10";
                hybrid.Category = "CPU Intel";
                hybrid.ReasonForSetup = "Seu processador Intel híbrido possui o recurso Intel Thread Director, que só é gerenciado nativamente pelo agendador do Windows 11.";
                hybrid.Impact = "+Scheduling";
                hybrid.Safety = "Informativo";
                hybrid.Status = "Atenção";
                hybrid.IsActionable = false;
                hybrid.ActionType = "guide";
                hybrid.ManualGuide = "Considere atualizar para Windows 11 para melhor separação automática entre P-Cores (jogos) e E-Cores (segundo plano).";
                analysis.Recommendations.Insert(0, hybrid);
            }

            if (hw.PrimaryGpu != null && hw.PrimaryGpu.Vendor == "NVIDIA")
            {
                GpuDriverReport drvRep = DriverEngine.InspectGpuDriver(hw);
                SetupRecommendation nv = new SetupRecommendation();
                nv.Id = "guide_nvidia_panel";
                nv.Title = drvRep.IsDriverOnly
                    ? "GPU NVIDIA em Modo Driver-Only Detectado (Compatível com gg)"
                    : "Perfil NVIDIA Control Panel para Baixa Latência";
                nv.Category = "GPU NVIDIA";
                nv.ReasonForSetup = drvRep.IsDriverOnly
                    ? string.Format("Detectamos sua {0} ({1} GB VRAM) rodando em {2} (versão {3}). O gg funciona 100% em Driver-Only: controle PCI MSI Mode na aba 'Mouse & Input Lag', Shader Cache em 'Limpeza & Debloat' e Digital Vibrance NVAPI em 'Monitor & Vídeo'!", hw.PrimaryGpu.Name, hw.PrimaryGpu.VramGb, drvRep.InstallMode, drvRep.FriendlyVersion)
                    : string.Format("Para sua {0} ({1} GB VRAM), ajustar Modo de Gerenciamento de Energia e Modo de Baixa Latência evita quedas de clock e reduz input lag.", hw.PrimaryGpu.Name, hw.PrimaryGpu.VramGb);
                nv.Impact = drvRep.IsDriverOnly ? "Driver-Only OK" : "-Input Lag";
                nv.Safety = "Dica GPU";
                nv.Status = drvRep.IsDriverOnly ? "Otimizado" : "Recomendado";
                nv.IsApplied = drvRep.IsDriverOnly;
                nv.IsActionable = false;
                nv.ActionType = "guide";
                nv.ManualGuide = "Se usar Painel NVIDIA: Gerenciar configurações em 3D -> Energia: 'Preferência por desempenho máximo' | Baixa latência: 'Ultra' (ou Reflex no jogo). Em Driver-Only puro, controle PCI MSI Mode (Input Lag), Shader Cache (Limpeza) e Digital Vibrance (Monitor & Vídeo) direto pelo gg!";
                analysis.Recommendations.Add(nv);
            }
            else if (hw.PrimaryGpu != null && hw.PrimaryGpu.Vendor == "AMD")
            {
                SetupRecommendation amd = new SetupRecommendation();
                amd.Id = "guide_amd_adrenalin";
                amd.Title = "AMD Adrenalin: Smart Access Memory (ReBAR) & Anti-Lag";
                amd.Category = "GPU AMD";
                amd.ReasonForSetup = string.Format("Para sua {0}, ativar Resizable BAR (SAM) na BIOS + Radeon Anti-Lag no Adrenalin pode liberar 5% a 15% de performance gratuita.", hw.PrimaryGpu.Name);
                amd.Impact = "+5-15% FPS";
                amd.Safety = "Dica GPU";
                amd.Status = "Recomendado";
                amd.IsActionable = false;
                amd.ActionType = "guide";
                amd.ManualGuide = "No AMD Software Adrenalin -> Desempenho -> Ajustando -> verifique 'Smart Access Memory'. Em Jogos -> ative 'Radeon Anti-Lag'.";
                analysis.Recommendations.Add(amd);
            }

            if (hw.EstimatedJunkMb > 250)
            {
                SetupRecommendation junk = new SetupRecommendation();
                junk.Id = "action_clean_junk";
                junk.Title = string.Format("Limpar {0} MB de Arquivos Temporários e Cache", hw.EstimatedJunkMb);
                junk.Category = "Limpeza";
                junk.ReasonForSetup = "Acúmulo de temporários e cache de shaders consome espaço valioso do SSD e pode causar engasgos em atualizações.";
                junk.Impact = "+Espaço SSD";
                junk.Safety = "Seguro";
                junk.Status = "Recomendado";
                junk.IsActionable = true;
                junk.ActionType = "navigate_cleaner";
                analysis.Recommendations.Insert(0, junk);
            }

            if (hw.PrimaryRefreshRateHz == 60 && hw.HasDedicatedGpu)
            {
                SetupRecommendation hz = new SetupRecommendation();
                hz.Id = "guide_refresh_rate";
                hz.Title = "Verificar Taxa de Atualização do Monitor (Atual: 60 Hz)";
                hz.Category = "Display";
                hz.ReasonForSetup = "Muitos monitores 144Hz/165Hz/240Hz vêm travados em 60Hz por padrão no Windows. Confira se seu monitor suporta mais Hz na aba Monitor & Vídeo!";
                hz.Impact = "Fluidez Visual";
                hz.Safety = "Verificação";
                hz.Status = "Atenção";
                hz.IsActionable = true;
                hz.ActionType = "navigate_display";
                hz.ManualGuide = "Abra a aba 'Monitor & Vídeo' no Painel gg e clique em 'Aplicar Máx Res/Hz' para desbloquear a frequência máxima do monitor.";
                analysis.Recommendations.Add(hz);
            }

            if (hw.HasDedicatedGpu && hw.PrimaryGpu != null && hw.PrimaryGpu.VramGb >= 6)
            {
                SetupRecommendation rebar = new SetupRecommendation();
                rebar.Id = "guide_rebar";
                rebar.Title = "Ativar Resizable BAR (ReBAR / Above 4G Decoding) na BIOS";
                rebar.Category = "GPU & BIOS";
                rebar.ReasonForSetup = string.Format("Sua {0} ({1:0.#} GB VRAM) permite que a CPU acesse toda a VRAM simultaneamente via Resizable BAR, ganhando até +5% a +12% de FPS em títulos DX12/Vulkan.", hw.PrimaryGpu.Name, hw.PrimaryGpu.VramGb);
                rebar.Impact = "+5-12% FPS";
                rebar.Safety = "Dica BIOS";
                rebar.Status = "Recomendado";
                rebar.IsActionable = false;
                rebar.ActionType = "guide";
                rebar.ManualGuide = "Na BIOS da placa-mãe: 1) Desative CSM (use UEFI puro) -> 2) Ative 'Above 4G Decoding' -> 3) Ative 'Re-Size BAR Support' (Auto/Enabled) -> Salve (F10).";
                analysis.Recommendations.Add(rebar);
            }

            if (hw.Volumes != null)
            {
                VolumeInfo sysVol = hw.Volumes.FirstOrDefault(v => string.Equals(v.Letter, "C:", StringComparison.OrdinalIgnoreCase));
                if (sysVol != null && sysVol.TotalGb > 0 && (sysVol.FreeGb / sysVol.TotalGb) < 0.15)
                {
                    SetupRecommendation lowDisk = new SetupRecommendation();
                    lowDisk.Id = "action_low_ssd_space";
                    lowDisk.Title = string.Format("Disco C: quase cheio ({0:0.0} GB livres — {1:0}% usado)", sysVol.FreeGb, sysVol.UsedPercent);
                    lowDisk.Category = "Armazenamento";
                    lowDisk.ReasonForSetup = "SSDs NVMe/SATA perdem velocidade de escrita e causam engasgos quando ficam com menos de 15% de espaço livre (cache SLC saturado).";
                    lowDisk.Impact = "+Velocidade SSD";
                    lowDisk.Safety = "Atenção";
                    lowDisk.Status = "Atenção";
                    lowDisk.IsActionable = true;
                    lowDisk.ActionType = "navigate_cleaner";
                    analysis.Recommendations.Insert(0, lowDisk);
                }
            }

            if (hw.StartupItemCount > 6)
            {
                SetupRecommendation st = new SetupRecommendation();
                st.Id = "action_startup";
                st.Title = string.Format("Reduzir {0} Programas na Inicialização do Windows", hw.StartupItemCount);
                st.Category = "Inicialização";
                st.ReasonForSetup = "Muitos aplicativos abrindo junto com o Windows aumentam o tempo de boot e consomem RAM/CPU continuamente em segundo plano.";
                st.Impact = "-Boot / -RAM";
                st.Safety = "Seguro";
                st.Status = "Recomendado";
                st.IsActionable = true;
                st.ActionType = "navigate_startup";
                analysis.Recommendations.Insert(0, st);
            }

            // 4. Calculate 5 Pillar Scores + Overall Score
            CalculateScores(hw, tweaks, analysis);

            analysis.AppliedRecommendations = analysis.Recommendations.Count(r => r.IsActionable && r.ActionType == "tweak" && r.IsApplied);
            analysis.PendingRecommendations = analysis.Recommendations.Count(r => r.IsActionable && !r.IsApplied);

            return analysis;
        }

        private static void ClassifySetup(HardwareProfile hw, SetupAnalysis analysis)
        {
            int hwPoints = 0;
            if (hw.Cpu.Cores >= 8) hwPoints += 3;
            else if (hw.Cpu.Cores >= 6) hwPoints += 2;
            else hwPoints += 1;

            if (hw.HasDedicatedGpu)
            {
                if (hw.PrimaryGpu.VramGb >= 10) hwPoints += 4;
                else if (hw.PrimaryGpu.VramGb >= 6) hwPoints += 3;
                else hwPoints += 2;
            }
            else hwPoints += 1;

            if (hw.Ram.TotalGb >= 30) hwPoints += 3;
            else if (hw.Ram.TotalGb >= 15) hwPoints += 2;
            else hwPoints += 1;

            if (hw.HasNvme) hwPoints += 2;
            else if (hw.HasSsd) hwPoints += 1;

            string form = hw.IsLaptop ? "Notebook" : "Desktop";

            if (hwPoints >= 10)
            {
                analysis.ProfileTier = "HIGH-END / COMPETITIVO";
                analysis.ProfileTitle = form + " Performance Avançada";
            }
            else if (hwPoints >= 7)
            {
                analysis.ProfileTier = "MID-HIGH GAMER";
                analysis.ProfileTitle = form + " Gamer & Produtividade";
            }
            else if (hwPoints >= 5)
            {
                analysis.ProfileTier = "INTERMEDIÁRIO";
                analysis.ProfileTitle = form + " Uso Misto & Jogos Leves";
            }
            else
            {
                analysis.ProfileTier = "ENTRADA / LEVE";
                analysis.ProfileTitle = form + " Compacto (Foco em Alívio de Recursos)";
            }

            analysis.ProfileSubtitle = string.Format("{0} ({1}C/{2}T) • {3} ({4} GB) • {5} GB {6}",
                ShortCpuName(hw.Cpu.Name), hw.Cpu.Cores, hw.Cpu.Threads,
                hw.PrimaryGpu != null ? hw.PrimaryGpu.Name : "GPU Integrada",
                hw.PrimaryGpu != null ? hw.PrimaryGpu.VramGb : 0,
                hw.Ram.TotalGb, hw.Ram.Generation);

            if (hw.Ram.TotalGb >= 30 && hw.HasDedicatedGpu && hw.Cpu.Cores >= 8)
            {
                analysis.AiVerdict = "Seu hardware tem excelente folga de CPU, GPU e RAM! O foco ideal aqui não é 'capar' o Windows, e sim eliminar latência (input lag, power throttling, GameDVR, Nagle TCP) e maximizar a estabilidade dos 1% lows.";
            }
            else if (hw.Ram.TotalGb <= 10 || !hw.HasDedicatedGpu)
            {
                analysis.AiVerdict = "Seu setup se beneficia muito de redução de consumo em segundo plano: desativar efeitos visuais, limpar inicialização, remover apps UWP desnecessários e liberar RAM em espera trarão ganho imediato de fluidez.";
            }
            else if (hw.IsLaptop)
            {
                analysis.AiVerdict = "Como detectamos um Notebook, priorizamos otimizações de latência, GPU e telemetria preservando o gerenciamento térmico e a autonomia de bateria (sem desativar hibernação nem remover controladores OEM).";
            }
            else
            {
                analysis.AiVerdict = "Setup equilibrado com ótimo potencial de ganho em responsividade! Aplicar o perfil de Energia, MMCSS, HAGS, limpeza de telemetria e DNS mais rápido deixará o sistema mais leve e consistente em jogos.";
            }
        }

        private static void EvaluateHardwareInsights(HardwareProfile hw, SetupAnalysis analysis)
        {
            if (hw.Cpu.Cores >= 8) analysis.Strengths.Add(string.Format("CPU potente de {0} núcleos / {1} threads ({2})", hw.Cpu.Cores, hw.Cpu.Threads, ShortCpuName(hw.Cpu.Name)));
            if (hw.HasDedicatedGpu) analysis.Strengths.Add(string.Format("GPU dedicada {0} com {1} GB de VRAM", hw.PrimaryGpu.Name, hw.PrimaryGpu.VramGb));
            if (hw.Ram.TotalGb >= 30) analysis.Strengths.Add(string.Format("{0} GB de RAM ({1}) — folga excelente para multitarefa e jogos pesados", hw.Ram.TotalGb, hw.Ram.ChannelMode));
            else if (hw.Ram.TotalGb >= 15) analysis.Strengths.Add(string.Format("{0} GB de RAM ({1}) — adequado para a maioria dos jogos atuais", hw.Ram.TotalGb, hw.Ram.ChannelMode));
            if (hw.HasNvme) analysis.Strengths.Add("Armazenamento SSD NVMe de alta velocidade detectado");
            else if (hw.HasSsd) analysis.Strengths.Add("Armazenamento SSD detectado (TRIM " + (hw.Os.TrimEnabled ? "ativo" : "inativo") + ")");
            if (hw.Network != null && hw.Network.Type.Contains("Ethernet")) analysis.Strengths.Add(string.Format("Conexão cabeada Ethernet ({0} Mbps) — menor jitter que Wi-Fi", hw.Network.SpeedMbps));

            if (hw.Ram.StickCount == 1) analysis.Bottlenecks.Add("Memória em Single-Channel (1 pente): adicionar um 2º pente idêntico libera Dual-Channel (+15% a +30% de FPS).");
            if (hw.Ram.PossiblyMissingXmp) analysis.Bottlenecks.Add(string.Format("RAM {0} operando a {1} MHz — verifique se XMP/DOCP está ativado na BIOS.", hw.Ram.Generation, hw.Ram.SpeedMhz));
            if (hw.Ram.TotalGb <= 8.5) analysis.Bottlenecks.Add("8 GB de RAM é o limite mínimo atual — evite abas pesadas durante jogos e use a limpeza de RAM do gg.");
            if (hw.HasHdd && !hw.HasSsd) analysis.Bottlenecks.Add("Sistema rodando apenas em HDD mecânico — um SSD é o upgrade com maior impacto de velocidade.");
            if (hw.PrimaryGpu != null && hw.PrimaryGpu.DriverAgeDays > 180) analysis.Bottlenecks.Add(string.Format("Driver de vídeo com {0} dias ({1}) — atualizar pode trazer otimizações para jogos recentes.", hw.PrimaryGpu.DriverAgeDays, hw.PrimaryGpu.DriverDate));
            if (hw.Volumes.Any(v => v.UsedPercent > 88)) analysis.Bottlenecks.Add("Um dos seus discos está com mais de 88% ocupado — SSDs perdem velocidade de escrita quando cheios.");
            if (hw.Network != null && hw.Network.Type == "Wi-Fi") analysis.Bottlenecks.Add("Conexão via Wi-Fi detectada — para jogos competitivos, cabo Ethernet reduz variações de ping (jitter).");
            if (analysis.Bottlenecks.Count == 0) analysis.Bottlenecks.Add("Nenhum gargalo físico crítico detectado! Seu foco principal é sintonia fina de software e latência.");
        }

        private static void CalculateScores(HardwareProfile hw, List<TweakItem> tweaks, SetupAnalysis analysis)
        {
            int cpuScore = ScoreCategory(tweaks, "Desempenho & CPU");
            int gpuScore = ScoreCategory(tweaks, "GPU & Jogos");
            int diskScore = ScoreCategory(tweaks, "Disco & Memória");
            int netScore = ScoreCategory(tweaks, "Rede & Latência");
            int privScore = ScoreCategory(tweaks, "Privacidade & Telemetria");

            if (hw.EstimatedJunkMb > 500) diskScore = Math.Max(30, diskScore - 15);
            if (hw.StartupItemCount > 8) cpuScore = Math.Max(30, cpuScore - 10);

            analysis.Pillars.Add(MakePillar("cpu", "CPU & Energia", cpuScore));
            analysis.Pillars.Add(MakePillar("gpu", "GPU & Jogos", gpuScore));
            analysis.Pillars.Add(MakePillar("disk", "Disco & Memória", diskScore));
            analysis.Pillars.Add(MakePillar("net", "Rede & Latência", netScore));
            analysis.Pillars.Add(MakePillar("priv", "Privacidade & UI", privScore));

            analysis.OverallScore = (int)Math.Round((cpuScore + gpuScore + diskScore + netScore + privScore) / 5.0);
            analysis.PotentialScore = Math.Min(100, Math.Max(analysis.OverallScore, 96));
        }

        private static int ScoreCategory(List<TweakItem> tweaks, string category)
        {
            List<TweakItem> rec = tweaks.Where(t => t.Category == category && t.RecommendedForSetup).ToList();
            if (rec.Count == 0) return 90;
            int done = rec.Count(t => t.IsApplied);
            return 35 + (int)Math.Round(((double)done / rec.Count) * 65.0);
        }

        private static PillarScore MakePillar(string key, string label, int score)
        {
            PillarScore p = new PillarScore();
            p.Key = key;
            p.Label = label;
            p.Score = score;
            p.Status = score >= 85 ? "Excelente" : (score >= 60 ? "Bom" : "Pode Melhorar");
            return p;
        }

        private static string ShortCpuName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "CPU";
            return name.Replace("(R)", "").Replace("(TM)", "").Replace("Processor", "").Replace("CPU", "").Trim();
        }
    }
}

