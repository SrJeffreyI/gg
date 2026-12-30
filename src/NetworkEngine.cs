using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;

namespace VeloxOptimizer
{
    public static class NetworkEngine
    {
        public static List<DnsProviderResult> BenchmarkDns()
        {
            NetworkAdapterInfo activeNet = HardwareScanner.ScanActiveNetwork();
            List<string> currentDns = activeNet != null && activeNet.DnsServers != null ? activeNet.DnsServers : new List<string>();

            List<DnsProviderResult> providers = new List<DnsProviderResult>();
            providers.Add(MakeDns("cloudflare", "Cloudflare DNS", "Foco em velocidade extrema e baixa latência", "1.1.1.1", "1.0.0.1"));
            providers.Add(MakeDns("google", "Google Public DNS", "Alta estabilidade global e compatibilidade", "8.8.8.8", "8.8.4.4"));
            providers.Add(MakeDns("quad9", "Quad9 Secure", "Foco em privacidade e bloqueio de malware", "9.9.9.9", "149.112.112.112"));
            providers.Add(MakeDns("opendns", "Cisco OpenDNS", "Roteamento robusto e estável", "208.67.222.222", "208.67.220.220"));
            providers.Add(MakeDns("adguard", "AdGuard DNS", "Bloqueio nativo de anúncios e rastreadores", "94.140.14.14", "94.140.15.15"));
            providers.Add(MakeDns("cloudflare_sec", "Cloudflare Malware Block", "Velocidade Cloudflare + proteção contra malware", "1.1.1.2", "1.0.0.2"));

            Parallel.ForEach(providers, p =>
            {
                p.IsCurrent = currentDns.Contains(p.Primary);
                int total = 0;
                int ok = 0;
                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        using (Ping ping = new Ping())
                        {
                            PingReply reply = ping.Send(p.Primary, 1200);
                            if (reply != null && reply.Status == IPStatus.Success)
                            {
                                total += (int)reply.RoundtripTime;
                                ok++;
                            }
                        }
                    }
                    catch { }
                }
                if (ok > 0)
                {
                    p.Reachable = true;
                    p.LatencyMs = Math.Max(1, (int)Math.Round((double)total / ok));
                }
                else
                {
                    p.Reachable = false;
                    p.LatencyMs = 999;
                }
            });

            List<DnsProviderResult> ordered = providers.OrderBy(p => p.LatencyMs).ToList();
            if (ordered.Count > 0 && ordered[0].Reachable)
                ordered[0].IsFastest = true;

            return ordered;
        }

        public static ActionResult ApplyDns(string primary, string secondary, bool restoreDhcp)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar o DNS da placa de rede exige Modo Administrador.");

            NetworkAdapterInfo activeNet = HardwareScanner.ScanActiveNetwork();
            if (activeNet == null || string.IsNullOrEmpty(activeNet.Name) || activeNet.Name == "Sem Conexão Ativa")
                return ActionResult.Fail("Nenhuma placa de rede ativa foi detectada.");

            string adapter = activeNet.Name.Replace("\"", "");
            string output;

            if (restoreDhcp)
            {
                int code = CommandRunner.RunWithExitCode("netsh", string.Format("interface ip set dns name=\"{0}\" dhcp", adapter), 8000, out output);
                CommandRunner.Run("ipconfig", "/flushdns", 4000);
                if (code == 0)
                {
                    AuditLogger.Log("DNS", adapter, "Restaurado para DHCP automático", true);
                    return ActionResult.Ok("DNS restaurado para Automático (DHCP) na interface '" + adapter + "'!");
                }
                return ActionResult.Fail("Erro ao restaurar DNS: " + output);
            }

            if (string.IsNullOrWhiteSpace(primary))
                return ActionResult.Fail("Endereço DNS primário inválido.");

            int c1 = CommandRunner.RunWithExitCode("netsh", string.Format("interface ip set dns name=\"{0}\" static {1} primary", adapter, primary.Trim()), 8000, out output);
            if (c1 != 0)
            {
                AuditLogger.Log("DNS", adapter, "Falha ao aplicar " + primary + ": " + output, false);
                return ActionResult.Fail("Falha ao configurar DNS: " + output);
            }

            if (!string.IsNullOrWhiteSpace(secondary))
            {
                string out2;
                CommandRunner.RunWithExitCode("netsh", string.Format("interface ip add dns name=\"{0}\" {1} index=2", adapter, secondary.Trim()), 8000, out out2);
            }

            CommandRunner.Run("ipconfig", "/flushdns", 4000);
            AuditLogger.Log("DNS", adapter, string.Format("DNS alterado para {0} / {1}", primary, secondary), true);
            return ActionResult.Ok(string.Format("DNS {0} aplicado na interface '{1}' e cache DNS limpo!", primary, adapter));
        }

        public static ActionResult FlushNetwork(bool fullWinsockReset)
        {
            string out1;
            CommandRunner.RunWithExitCode("ipconfig", "/flushdns", 5000, out out1);
            if (!fullWinsockReset)
            {
                AuditLogger.Log("REDE", "DNS Cache", "ipconfig /flushdns executado", true);
                return ActionResult.Ok("Cache DNS limpo com sucesso!");
            }

            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Reset completo de Winsock/TCP-IP exige Modo Administrador.");

            string out2, out3;
            CommandRunner.RunWithExitCode("netsh", "winsock reset", 8000, out out2);
            CommandRunner.RunWithExitCode("netsh", "int ip reset", 8000, out out3);
            AuditLogger.Log("REDE", "Winsock/TCP-IP", "Reset de pilha de rede executado", true);
            return ActionResult.Ok("Cache DNS limpo e pilha Winsock/TCP-IP resetada! Recomenda-se reiniciar o PC.");
        }

        public static ActionResult OptimizeNicGaming(bool enable)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Ajustar propriedades avançadas da placa de rede (EEE / Interrupt Moderation) exige Modo Administrador.");

            NetworkAdapterInfo active = HardwareScanner.ScanActiveNetwork();
            if (active == null || string.IsNullOrEmpty(active.Name) || active.Name == "Sem Conexão Ativa")
                return ActionResult.Fail("Nenhuma placa de rede ativa detectada.");

            string safeName = active.Name.Replace("'", "''");
            string val = enable ? "Disabled" : "Enabled";
            string ps = string.Format(
                "$ErrorActionPreference='SilentlyContinue'; $n='{0}'; $cnt=0; " +
                "$props = @('*EEE','*InterruptModeration','GreenEthernet','PowerSavingMode','*FlowControl','UltraLowPowerMode','AdvancedEEE'); " +
                "foreach ($k in $props) {{ " +
                "  $p = Get-NetAdapterAdvancedProperty -Name $n -RegistryKeyword $k; " +
                "  if ($p) {{ Set-NetAdapterAdvancedProperty -Name $n -RegistryKeyword $k -RegistryValue {1}; $cnt++ }} " +
                "}}; Write-Output ('OK|' + $cnt)", safeName, enable ? "0" : "1");

            string output;
            CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\"", 15000, out output);
            int touched = 0;
            if (output.Contains("OK|"))
            {
                string num = output.Substring(output.IndexOf("OK|") + 3).Trim().Split('\n')[0].Trim();
                int.TryParse(num, out touched);
            }
            AuditLogger.Log("REDE_NIC", active.Name, string.Format("EEE/InterruptModeration={0} ({1} propriedades ajustadas)", val, touched), true);
            return ActionResult.Ok(enable
                ? string.Format("Placa de rede '{0}' otimizada para baixa latência ({1} propriedades EEE / Interrupt Moderation / Economia desativadas)!", active.Name, touched)
                : string.Format("Propriedades de economia da placa de rede '{0}' restauradas ({1} itens).", active.Name, touched));
        }

        public static Dictionary<string, object> RunJitterTest()
        {
            List<int> samples = new List<int>();
            int lost = 0;
            string target = "1.1.1.1";
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    using (Ping ping = new Ping())
                    {
                        PingReply r = ping.Send(target, 1200);
                        if (r != null && r.Status == IPStatus.Success) samples.Add((int)r.RoundtripTime);
                        else lost++;
                    }
                }
                catch { lost++; }
                System.Threading.Thread.Sleep(60);
            }

            double avg = samples.Count > 0 ? Math.Round(samples.Average(), 1) : 999;
            int min = samples.Count > 0 ? samples.Min() : 0;
            int max = samples.Count > 0 ? samples.Max() : 0;
            double jitter = 0;
            if (samples.Count >= 2)
            {
                double sumDiff = 0;
                for (int i = 1; i < samples.Count; i++) sumDiff += Math.Abs(samples[i] - samples[i - 1]);
                jitter = Math.Round(sumDiff / (samples.Count - 1), 1);
            }
            int lossPct = (int)Math.Round((lost / 10.0) * 100.0);
            string verdict = (lossPct == 0 && avg <= 25 && jitter <= 3) ? "Competitivo (Excelente)"
                           : (lossPct == 0 && avg <= 55 && jitter <= 8) ? "Bom para Jogos"
                           : "Instável / Alta Latência";

            Dictionary<string, object> d = new Dictionary<string, object>();
            d["target"] = target;
            d["avgMs"] = avg;
            d["minMs"] = min;
            d["maxMs"] = max;
            d["jitterMs"] = jitter;
            d["lossPercent"] = lossPct;
            d["verdict"] = verdict;
            d["samples"] = samples;
            return d;
        }

        private static DnsProviderResult MakeDns(string id, string name, string tag, string p, string s)
        {
            DnsProviderResult d = new DnsProviderResult();
            d.Id = id;
            d.Name = name;
            d.Tagline = tag;
            d.Primary = p;
            d.Secondary = s;
            return d;
        }
    }
}

