using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class DriverEngine
    {
        private static object _dlLock = new object();
        private static DriverDownloadProgress _dlProgress = new DriverDownloadProgress();
        private static GpuDriverReport _lastOnlineGpu = null;
        private static List<PendingDriverUpdateItem> _lastWuDrivers = new List<PendingDriverUpdateItem>();
        private static List<CatalogDriverItem> _lastCatalogUpdates = new List<CatalogDriverItem>();
        private static string _lastWuStatus = "Clique em 'Buscar Atualizações Online' para consultar o Catálogo Oficial Microsoft WHQL (funciona mesmo sem Windows Update!) e o servidor da GPU.";

        public static DriversStatusResponse GetStatus(HardwareProfile hw)
        {
            DriversStatusResponse resp = new DriversStatusResponse();
            resp.Gpu = InspectGpuDriver(hw);

            if (_lastOnlineGpu != null && _lastOnlineGpu.OnlineChecked &&
                string.Equals(_lastOnlineGpu.GpuName, resp.Gpu.GpuName, StringComparison.OrdinalIgnoreCase))
            {
                resp.Gpu.OnlineChecked = true;
                resp.Gpu.LatestVersion = _lastOnlineGpu.LatestVersion;
                resp.Gpu.LatestReleaseDate = _lastOnlineGpu.LatestReleaseDate;
                resp.Gpu.LatestDownloadUrl = _lastOnlineGpu.LatestDownloadUrl;
                resp.Gpu.UpdateAvailable = _lastOnlineGpu.UpdateAvailable;
                resp.Gpu.OnlineStatusMessage = _lastOnlineGpu.OnlineStatusMessage;
            }

            resp.DriverOnlyTweaks = GetDriverOnlyTweaks(resp.Gpu, hw);
            resp.SystemDrivers = ScanKeySystemDrivers();
            resp.PendingWindowsUpdates = new List<PendingDriverUpdateItem>(_lastWuDrivers);
            resp.CatalogUpdates = new List<CatalogDriverItem>(_lastCatalogUpdates);
            resp.WindowsUpdateStatus = _lastWuStatus;
            resp.WindowsUpdateBlocked = IsWindowsUpdateDriverSearchBlocked();
            resp.HasSdio = File.Exists(@"C:\Program Files\Windows Optimization\Snappy Driver Installer Origin\SDIO_x64.exe");
            resp.HasNvCleanstall = File.Exists(@"C:\Program Files\Windows Optimization\NVCleanstall\NVCleanstall.exe");
            resp.Download = GetDownloadProgress();
            return resp;
        }

        private static bool IsWindowsUpdateDriverSearchBlocked()
        {
            int excl = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 0);
            int usoStart = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\UsoSvc", "Start", 3);
            int wuStart = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\wuauserv", "Start", 3);
            return excl == 1 || usoStart == 4 || wuStart == 4;
        }

        public static GpuDriverReport InspectGpuDriver(HardwareProfile hw)
        {
            GpuDriverReport rep = new GpuDriverReport();
            GpuInfo primary = hw != null ? hw.PrimaryGpu : null;
            rep.GpuName = primary != null ? primary.Name : "GPU Padrão";
            rep.Vendor = primary != null ? primary.Vendor : "Other";
            rep.RawDriverVersion = primary != null ? primary.DriverVersion : "";
            rep.DriverDate = primary != null ? primary.DriverDate : "N/D";
            rep.DriverAgeDays = primary != null ? primary.DriverAgeDays : 0;
            rep.PnpDeviceId = FindPrimaryGpuPnpId(rep.GpuName);
            rep.FriendlyVersion = DecodeFriendlyGpuVersion(rep.Vendor, rep.RawDriverVersion);
            rep.ShaderCacheMb = MeasureShaderCacheMb();
            rep.NvApiAvailable = File.Exists(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"));

            if (rep.Vendor == "NVIDIA")
            {
                rep.OfficialPortalUrl = "https://www.nvidia.com/Download/index.aspx?lang=br";
                bool hasNvApp = Directory.Exists(@"C:\Program Files\NVIDIA Corporation\NVIDIA app") ||
                                Directory.Exists(@"C:\Program Files\NVIDIA Corporation\NVIDIA App");
                bool hasGfe = Directory.Exists(@"C:\Program Files\NVIDIA Corporation\NVIDIA GeForce Experience");
                bool hasNvcp = File.Exists(@"C:\Program Files\NVIDIA Corporation\Control Panel Client\nvcplui.exe") ||
                               HasUwpPackage("NVIDIAControlPanel");

                rep.HasBloatSuite = hasNvApp || hasGfe;
                rep.HasControlPanel = hasNvcp;
                rep.IsDriverOnly = !rep.HasBloatSuite;

                if (!rep.HasBloatSuite && !hasNvcp) rep.InstallMode = "Driver-Only Puro (Sem Painel/Suite)";
                else if (!rep.HasBloatSuite) rep.InstallMode = "Driver-Only Limpo (Sem GeForce Exp / NV App)";
                else rep.InstallMode = "Suite Completa (" + (hasNvApp ? "NVIDIA App" : "GeForce Experience") + ")";
            }
            else if (rep.Vendor == "AMD")
            {
                rep.OfficialPortalUrl = "https://www.amd.com/pt/support/download/drivers.html";
                bool hasAdrenalin = File.Exists(@"C:\Program Files\AMD\CNext\CNext\RadeonSoftware.exe");
                rep.HasBloatSuite = hasAdrenalin;
                rep.HasControlPanel = hasAdrenalin;
                rep.IsDriverOnly = !hasAdrenalin;
                rep.InstallMode = hasAdrenalin ? "AMD Adrenalin (Suite Completa)" : "AMD Driver-Only (Sem Adrenalin)";
            }
            else if (rep.Vendor == "Intel")
            {
                rep.OfficialPortalUrl = "https://www.intel.com.br/content/www/br/pt/download-center/home.html";
                bool hasArc = Directory.Exists(@"C:\Program Files\Intel\Intel Arc Control") ||
                              Directory.Exists(@"C:\Program Files\Intel\Intel Graphics Software");
                rep.HasBloatSuite = hasArc;
                rep.HasControlPanel = hasArc;
                rep.IsDriverOnly = !hasArc;
                rep.InstallMode = hasArc ? "Intel Graphics Suite" : "Intel Driver-Only";
            }
            else
            {
                rep.OfficialPortalUrl = "https://www.catalog.update.microsoft.com/";
                rep.IsDriverOnly = true;
                rep.InstallMode = "Driver Padrão Windows";
            }

            return rep;
        }

        public static ActionResult CheckOnlineUpdates(HardwareProfile hw)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

            GpuDriverReport gpu = InspectGpuDriver(hw);
            gpu.OnlineChecked = true;

            // 1. Official GPU vendor online check
            if (gpu.Vendor == "NVIDIA")
            {
                QueryOfficialNvidiaDriver(gpu, hw != null && hw.IsLaptop);
            }
            else if (gpu.Vendor == "AMD")
            {
                gpu.LatestVersion = "Verificar via Portal AMD / Windows Update";
                gpu.LatestDownloadUrl = gpu.OfficialPortalUrl;
                gpu.UpdateAvailable = gpu.DriverAgeDays > 90;
                gpu.OnlineStatusMessage = gpu.DriverAgeDays > 90
                    ? string.Format("Seu driver AMD tem {0} dias ({1}). Recomendamos verificar a versão mais recente (WHQL / Driver-Only) no portal oficial AMD ou via Windows Update abaixo.", gpu.DriverAgeDays, gpu.DriverDate)
                    : string.Format("Seu driver AMD ({0}) é recente ({1} dias). Você também pode conferir pacotes WHQL no Windows Update abaixo.", gpu.DriverDate, gpu.DriverAgeDays);
            }
            else
            {
                gpu.LatestVersion = "Via Windows Update / Portal Oficial";
                gpu.LatestDownloadUrl = gpu.OfficialPortalUrl;
                gpu.UpdateAvailable = gpu.DriverAgeDays > 120;
                gpu.OnlineStatusMessage = "Verificação concluída via Windows Update Catalog abaixo.";
            }

            _lastOnlineGpu = gpu;

            // 2. Direct Microsoft Update Catalog WHQL lookup (works even when Windows Update / UsoSvc is disabled on ggOS!)
            ScanCatalogUpdatesForSystem(hw);

            // 3. Official Windows Update COM session (only when not blocked/disabled)
            if (!IsWindowsUpdateDriverSearchBlocked())
            {
                SearchWindowsUpdateDrivers();
            }
            else
            {
                _lastWuDrivers = new List<PendingDriverUpdateItem>();
                _lastWuStatus = _lastCatalogUpdates.Count > 0
                    ? string.Format("{0} driver(s) WHQL mais recentes encontrados direto no Catálogo Oficial Microsoft (funciona mesmo sem Windows Update!).", _lastCatalogUpdates.Count)
                    : "Consulta feita direto no Catálogo Oficial Microsoft (Windows Update desativado/protegido neste PC). Clique em 'Buscar / Instalar' em qualquer driver da tabela abaixo para ver versões disponíveis.";
            }

            AuditLogger.Log("DRIVERS_SCAN", gpu.GpuName, string.Format("GPU={0} (Latest={1}) | Catalog={2} | WU={3}", gpu.FriendlyVersion, gpu.LatestVersion, _lastCatalogUpdates.Count, _lastWuDrivers.Count), true);

            int totalUpdates = _lastCatalogUpdates.Count + _lastWuDrivers.Count + (gpu.UpdateAvailable ? 1 : 0);
            string msg = totalUpdates > 0
                ? string.Format("Busca online concluída! Encontramos {0} atualização(ões) oficial(is) WHQL pronta(s) para baixar e instalar.", totalUpdates)
                : "Busca online concluída! GPU verificada — você também pode clicar em 'Buscar / Instalar' em qualquer driver da tabela abaixo.";

            return ActionResult.Ok(msg, GetStatus(hw));
        }

        private static void QueryOfficialNvidiaDriver(GpuDriverReport gpu, bool isLaptop)
        {
            try
            {
                int psid = 120; // RTX 30 series default
                int pfid = 942; // RTX 3060 default
                string n = (gpu.GpuName ?? "").ToUpperInvariant();

                if (n.Contains("5090") || n.Contains("5080") || n.Contains("5070") || n.Contains("5060"))
                {
                    psid = isLaptop ? 132 : 131; pfid = 1050;
                }
                else if (n.Contains("4090") || n.Contains("4080") || n.Contains("4070") || n.Contains("4060") || n.Contains("4050"))
                {
                    psid = isLaptop ? 129 : 127; pfid = 995;
                }
                else if (n.Contains("3090") || n.Contains("3080") || n.Contains("3070") || n.Contains("3060") || n.Contains("3050"))
                {
                    psid = isLaptop ? 121 : 120; pfid = 942;
                }
                else if (n.Contains("2080") || n.Contains("2070") || n.Contains("2060"))
                {
                    psid = isLaptop ? 111 : 107; pfid = 890;
                }
                else if (n.Contains("1660") || n.Contains("1650") || n.Contains("1630"))
                {
                    psid = isLaptop ? 113 : 112; pfid = 896;
                }
                else if (n.Contains("1080") || n.Contains("1070") || n.Contains("1060") || n.Contains("1050"))
                {
                    psid = isLaptop ? 102 : 101; pfid = 817;
                }

                // Try matched series first, then universal RTX 30/40 unified desktop/notebook DCH fallback
                string[] urls = new string[]
                {
                    string.Format("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID=57&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1", psid, pfid),
                    "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid=120&pfid=942&osID=57&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1"
                };

                foreach (string u in urls)
                {
                    try
                    {
                        using (WebClient wc = new WebClient())
                        {
                            wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                            string json = wc.DownloadString(u);
                            Dictionary<string, object> root = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                            if (root == null || !root.ContainsKey("IDS")) continue;
                            System.Collections.ArrayList ids = root["IDS"] as System.Collections.ArrayList;
                            if (ids == null || ids.Count == 0) continue;
                            Dictionary<string, object> first = ids[0] as Dictionary<string, object>;
                            if (first == null || !first.ContainsKey("downloadInfo")) continue;
                            Dictionary<string, object> info = first["downloadInfo"] as Dictionary<string, object>;
                            if (info == null) continue;

                            string ver = info.ContainsKey("Version") && info["Version"] != null ? info["Version"].ToString().Trim() : "";
                            string dt = info.ContainsKey("ReleaseDateTime") && info["ReleaseDateTime"] != null ? info["ReleaseDateTime"].ToString().Trim() : "";
                            string dlUrl = info.ContainsKey("DownloadURL") && info["DownloadURL"] != null ? info["DownloadURL"].ToString().Trim() : "";

                            if (!string.IsNullOrEmpty(ver))
                            {
                                gpu.LatestVersion = ver;
                                gpu.LatestReleaseDate = dt;
                                gpu.LatestDownloadUrl = dlUrl;
                                gpu.UpdateAvailable = IsNewerVersion(gpu.FriendlyVersion, ver);
                                gpu.OnlineStatusMessage = gpu.UpdateAvailable
                                    ? string.Format("Nova versão oficial WHQL {0} disponível (lançada em {1})! Sua versão atual é {2}.", ver, dt, gpu.FriendlyVersion)
                                    : string.Format("Sua GPU já está na versão oficial NVIDIA WHQL mais recente ({0})!", ver);
                                return;
                            }
                        }
                    }
                    catch { }
                }

                gpu.OnlineStatusMessage = "Não foi possível consultar o servidor oficial NVIDIA no momento (verifique sua internet).";
            }
            catch (Exception ex)
            {
                gpu.OnlineStatusMessage = "Erro ao consultar servidor NVIDIA: " + ex.Message;
            }
        }

        private static void SearchWindowsUpdateDrivers()
        {
            List<PendingDriverUpdateItem> found = new List<PendingDriverUpdateItem>();
            try
            {
                string ps = @"
$ErrorActionPreference = 'SilentlyContinue'
$session = New-Object -ComObject Microsoft.Update.Session
$searcher = $session.CreateUpdateSearcher()
$res = $searcher.Search(""IsInstalled=0 and Type='Driver' and IsHidden=0"")
$out = @()
foreach ($u in $res.Updates) {
  $out += [PSCustomObject]@{
    Id = $u.Identity.UpdateID
    Title = $u.Title
    Manufacturer = $u.DriverManufacturer
    DriverClass = $u.DriverClass
    VersionDate = if ($u.DriverVerDate) { $u.DriverVerDate.ToString('dd/MM/yyyy') } else { 'N/D' }
  }
}
$out | ConvertTo-Json -Compress
";
                string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ps));
                string output;
                int code = CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded, 35000, out output);
                if (code == 0 && !string.IsNullOrWhiteSpace(output))
                {
                    string trimmed = output.Trim();
                    if (trimmed.StartsWith("["))
                    {
                        List<PendingDriverUpdateItem> list = JsonHelper.Deserialize<List<PendingDriverUpdateItem>>(trimmed);
                        if (list != null) found = list;
                    }
                    else if (trimmed.StartsWith("{"))
                    {
                        PendingDriverUpdateItem single = JsonHelper.Deserialize<PendingDriverUpdateItem>(trimmed);
                        if (single != null) found.Add(single);
                    }
                }
                _lastWuDrivers = found;
                _lastWuStatus = found.Count > 0
                    ? string.Format("{0} driver(s) WHQL mais recentes encontrados via Windows Update!", found.Count)
                    : "Nenhum driver pendente no Windows Update (Chipset, Rede, Áudio e Sistema em dia).";
            }
            catch
            {
                _lastWuDrivers = new List<PendingDriverUpdateItem>();
                _lastWuStatus = "Serviço Windows Update indisponível ou pausado nesta máquina.";
            }
        }

        public static ActionResult InstallWindowsUpdateDrivers()
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Instalar drivers via Windows Update exige Modo Administrador.");

            string ps = @"
$ErrorActionPreference = 'Stop'
$session = New-Object -ComObject Microsoft.Update.Session
$searcher = $session.CreateUpdateSearcher()
$res = $searcher.Search(""IsInstalled=0 and Type='Driver' and IsHidden=0"")
if ($res.Updates.Count -eq 0) { Write-Output 'NONE'; exit 0 }
$toDl = New-Object -ComObject Microsoft.Update.UpdateColl
foreach ($u in $res.Updates) { [void]$toDl.Add($u) }
$dl = $session.CreateUpdateDownloader()
$dl.Updates = $toDl
[void]$dl.Download()
$toInst = New-Object -ComObject Microsoft.Update.UpdateColl
foreach ($u in $res.Updates) {
  if ($u.IsDownloaded) {
    if (-not $u.EulaAccepted) { $u.AcceptEula() }
    [void]$toInst.Add($u)
  }
}
if ($toInst.Count -eq 0) { Write-Output 'DL_FAIL'; exit 1 }
$inst = $session.CreateUpdateInstaller()
$inst.Updates = $toInst
$ir = $inst.Install()
Write-Output (""OK|"" + $toInst.Count + ""|"" + $ir.ResultCode + ""|"" + $ir.RebootRequired)
";
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ps));
            string output;
            int code = CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded, 180000, out output);

            if (output.Contains("NONE"))
            {
                _lastWuDrivers = new List<PendingDriverUpdateItem>();
                _lastWuStatus = "Todos os drivers do Windows Update já estão instalados.";
                return ActionResult.Ok("Nenhum driver pendente para instalar.");
            }
            if (code == 0 && output.Contains("OK|"))
            {
                _lastWuDrivers = new List<PendingDriverUpdateItem>();
                _lastWuStatus = "Drivers instalados com sucesso via Windows Update!";
                AuditLogger.Log("DRIVERS_WU", "Windows Update", output, true);
                bool reboot = output.ToLowerInvariant().Contains("true");
                return ActionResult.Ok("Drivers WHQL baixados e instalados com sucesso!" + (reboot ? " Reinicie o PC para concluir." : ""));
            }

            AuditLogger.Log("DRIVERS_WU", "Windows Update", output, false);
            return ActionResult.Fail("Não foi possível instalar via Windows Update (verifique se o serviço wuauserv está ativo): " + output);
        }

        public static ActionResult StartGpuDriverDownload(string url, string version, bool autoLaunch)
        {
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return ActionResult.Fail("URL oficial de download inválida.");

            lock (_dlLock)
            {
                if (_dlProgress.Active)
                    return ActionResult.Fail("Já existe um download de driver em andamento (" + _dlProgress.Percent + "%).");

                string dlDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"Downloads\VELOX_Drivers");
                if (!Directory.Exists(dlDir)) Directory.CreateDirectory(dlDir);
                string fileName = Path.GetFileName(new Uri(url).AbsolutePath);
                if (string.IsNullOrEmpty(fileName) || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    fileName = "VELOX_GPU_Driver_" + (version ?? "Latest") + ".exe";
                string targetPath = Path.Combine(dlDir, fileName);

                _dlProgress = new DriverDownloadProgress
                {
                    Active = true,
                    Completed = false,
                    Failed = false,
                    Percent = 0,
                    DownloadedMb = 0,
                    TotalMb = 0,
                    FilePath = targetPath,
                    StatusText = "Conectando ao servidor oficial..."
                };

                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                        using (WebClient wc = new WebClient())
                        {
                            wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                            wc.DownloadProgressChanged += (s, e) =>
                            {
                                lock (_dlLock)
                                {
                                    _dlProgress.Percent = e.ProgressPercentage;
                                    _dlProgress.DownloadedMb = Math.Round(e.BytesReceived / (1024.0 * 1024.0), 1);
                                    _dlProgress.TotalMb = Math.Round(e.TotalBytesToReceive / (1024.0 * 1024.0), 1);
                                    _dlProgress.StatusText = string.Format("Baixando driver oficial {0}: {1} / {2} MB ({3}%)",
                                        version, _dlProgress.DownloadedMb, _dlProgress.TotalMb, e.ProgressPercentage);
                                }
                            };
                            wc.DownloadFileTaskAsync(new Uri(url), targetPath).Wait();
                        }

                        lock (_dlLock)
                        {
                            _dlProgress.Active = false;
                            _dlProgress.Completed = true;
                            _dlProgress.Percent = 100;
                            _dlProgress.StatusText = "Download concluído! Salvo em " + targetPath;
                        }
                        AuditLogger.Log("DRIVER_DOWNLOAD", version ?? fileName, "Baixado em " + targetPath, true);

                        if (autoLaunch && File.Exists(targetPath))
                        {
                            try
                            {
                                Process.Start(new ProcessStartInfo(targetPath) { UseShellExecute = true });
                            }
                            catch { }
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (_dlLock)
                        {
                            _dlProgress.Active = false;
                            _dlProgress.Failed = true;
                            _dlProgress.StatusText = "Erro no download: " + ex.Message;
                        }
                        AuditLogger.Log("DRIVER_DOWNLOAD", version ?? "GPU", ex.Message, false);
                    }
                });

                return ActionResult.Ok("Download oficial iniciado! Acompanhe o progresso na barra abaixo.");
            }
        }

        public static DriverDownloadProgress GetDownloadProgress()
        {
            lock (_dlLock)
            {
                return new DriverDownloadProgress
                {
                    Active = _dlProgress.Active,
                    Completed = _dlProgress.Completed,
                    Failed = _dlProgress.Failed,
                    Percent = _dlProgress.Percent,
                    DownloadedMb = _dlProgress.DownloadedMb,
                    TotalMb = _dlProgress.TotalMb,
                    FilePath = _dlProgress.FilePath,
                    StatusText = _dlProgress.StatusText
                };
            }
        }

        public static List<TweakItem> GetDriverOnlyTweaks(GpuDriverReport gpu, HardwareProfile hw)
        {
            List<TweakItem> list = new List<TweakItem>();

            // 1. GPU MSI Mode (Message Signaled Interrupts) — works 100% in Driver-Only!
            bool msiOn = IsGpuMsiEnabled(gpu.PnpDeviceId);
            list.Add(MakeTweak("drv_gpu_msi", "Ativar MSI Mode na Placa de Vídeo (Interrupções Diretas)", "Driver-Only GPU",
                "Força a GPU a usar Message Signaled Interrupts (MSI) em vez de IRQ legado, reduzindo latência DPC e micro-stutters — 100% compatível com Driver-Only.",
                @"HKLM\SYSTEM\CurrentControlSet\Enum\" + (string.IsNullOrEmpty(gpu.PnpDeviceId) ? "<GPU_PCI>" : gpu.PnpDeviceId) + @"\...\MSISupported = 1",
                "-DPC Latency", "Seguro", true, msiOn, true,
                "Funciona sem Painel NVIDIA ou AMD Adrenalin. Requer reinicialização para entrar em vigor.",
                msiOn ? "MSI Mode Ativo" : "Modo Legado / Padrão"));

            // 2. PCIe Link State Power Management OFF
            bool pcieOff = IsPcieLspmDisabled();
            list.Add(MakeTweak("drv_pcie_lspm", "Desativar Economia de Energia PCIe (Link State Power Management)", "Driver-Only GPU",
                "Impede o slot PCIe x16 da placa de vídeo de entrar em estados de economia de energia entre cargas, eliminando travadinhas em jogos.",
                "powercfg /setacvalueindex SCHEME_CURRENT 501a4d13... ee12f906... 0",
                "Clock PCIe Estável", "Seguro", true, pcieOff, hw == null || !hw.IsLaptop,
                "Mantém largura de banda máxima entre CPU e " + gpu.GpuName + ".",
                pcieOff ? "Desativada (Desempenho Máximo)" : "Economia Ativa"));

            // 3. NVIDIA Driver-Only Telemetry & HDCP Optimization (if NVIDIA)
            if (gpu.Vendor == "NVIDIA")
            {
                bool nvClean = IsNvidiaTelemetryDisabled();
                list.Add(MakeTweak("drv_nv_clean", "Bloquear Telemetria Residual NVIDIA (Modo Driver-Only)", "NVIDIA Driver-Only",
                    "Desativa serviços e tarefas residuais de telemetria NVIDIA (NvTelemetryContainer) mantendo Digital Vibrance (NVAPI), Reflex e DLSS 100% funcionais.",
                    @"Service NvTelemetryContainer=Disabled + HKLM\SOFTWARE\NVIDIA Corporation\NvControlPanel2\Client -> OptInOrOutPreference=0",
                    "Driver Limpo", "Seguro", true, nvClean, true,
                    "Ideal para quem usa NVCleanstall / Driver-Only ou quer remover coleta da NVIDIA.",
                    nvClean ? "Telemetria Bloqueada" : "Padrão"));

                bool nvPowerMax = IsNvidiaPowerMizerMax();
                list.Add(MakeTweak("drv_nv_hdcp", "Reduzir Overhead HDCP na GPU NVIDIA (Driver-Only)", "NVIDIA Driver-Only",
                    "Aplica RMHdcpKeyglobZero=1 no registro do driver de vídeo para reduzir verificações desnecessárias de HDCP em jogos (não recomendado se assiste Netflix 4K no navegador).",
                    @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968...}\0000 -> RMHdcpKeyglobZero = 1",
                    "-Overhead GPU", "Moderado", true, nvPowerMax, false,
                    "Opcional/Competitivo: 100% reversível se usar streaming DRM 4K (Netflix/Prime).",
                    nvPowerMax ? "HDCP Reduzido" : "Padrão"));
            }

            // 4. AMD ULPS OFF (if AMD)
            if (gpu.Vendor == "AMD")
            {
                bool ulpsOff = IsAmdUlpsDisabled();
                list.Add(MakeTweak("drv_amd_ulps", "Desativar AMD ULPS (Ultra Low Power State)", "AMD Driver-Only",
                    "Desliga o estado de sono profundo ULPS da placa AMD, eliminando telas pretas, quedas de clock e stutters em instalações Driver-Only.",
                    @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968...}\000*\EnableUlps = 0",
                    "-Stutter AMD", "Seguro", true, ulpsOff, true,
                    "Altamente recomendado para GPUs AMD Radeon em modo Driver-Only.",
                    ulpsOff ? "ULPS Desativado" : "Padrão AMD"));
            }

            // 5. Disable Windows Update Automatic Driver Overwrite (prevents Windows Update replacing your clean Driver-Only!)
            bool blockWuOverwrite = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 0) == 1;
            list.Add(MakeTweak("drv_block_wu_overwrite", "Impedir Windows Update de Sobrescrever Driver-Only", "Proteção Driver-Only",
                "Evita que o Windows Update substitua automaticamente seu driver limpo (Driver-Only / NVCleanstall) por versões antigas ou com bloatware sem sua permissão.",
                @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate -> ExcludeWUDriversInQualityUpdate = 1",
                "Protege Driver-Only", "Seguro", true, blockWuOverwrite, gpu.IsDriverOnly,
                "Essencial para quem usa Driver-Only: você mantém o controle total e atualiza quando quiser por esta aba!",
                blockWuOverwrite ? "Driver Protegido" : "Windows pode sobrescrever"));

            return list;
        }

        public static ActionResult ApplyDriverOnlyTweak(string id, bool enable, HardwareProfile hw)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Este ajuste de driver exige Modo Administrador.");

            try
            {
                GpuDriverReport gpu = InspectGpuDriver(hw);
                switch (id)
                {
                    case "drv_gpu_msi":
                        if (string.IsNullOrEmpty(gpu.PnpDeviceId))
                            return ActionResult.Fail("Não foi possível localizar o caminho PCI da GPU no Registro.");
                        string msiPath = @"SYSTEM\CurrentControlSet\Enum\" + gpu.PnpDeviceId + @"\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
                        using (RegistryKey k = Registry.LocalMachine.CreateSubKey(msiPath))
                            k.SetValue("MSISupported", enable ? 1 : 0, RegistryValueKind.DWord);
                        AuditLogger.Log("DRIVER_TWEAK", "GPU MSI Mode", "MSISupported=" + (enable ? "1" : "0"), true);
                        return ActionResult.Ok(enable ? "MSI Mode ativado na GPU! Reinicie o PC para aplicar." : "MSI Mode revertido (reinicie o PC).");

                    case "drv_pcie_lspm":
                        string o1, o2;
                        CommandRunner.RunWithExitCode("powercfg", "/setacvalueindex SCHEME_CURRENT 501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5 " + (enable ? "0" : "1"), 5000, out o1);
                        CommandRunner.RunWithExitCode("powercfg", "/setactive SCHEME_CURRENT", 5000, out o2);
                        AuditLogger.Log("DRIVER_TWEAK", "PCIe LSPM", enable ? "OFF" : "ON", true);
                        return ActionResult.Ok(enable ? "Economia de energia PCIe (LSPM) desativada!" : "Economia de energia PCIe restaurada.");

                    case "drv_nv_clean":
                        using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\NVIDIA Corporation\NvControlPanel2\Client"))
                            k.SetValue("OptInOrOutPreference", enable ? 0 : 1, RegistryValueKind.DWord);
                        string scOut;
                        CommandRunner.RunWithExitCode("sc.exe", "config NvTelemetryContainer start= " + (enable ? "disabled" : "auto"), 4000, out scOut);
                        try
                        {
                            using (ServiceController sc = new ServiceController("NvTelemetryContainer"))
                            {
                                if (enable && sc.Status == ServiceControllerStatus.Running && sc.CanStop) sc.Stop();
                            }
                        }
                        catch { }
                        AuditLogger.Log("DRIVER_TWEAK", "NVIDIA Telemetry", enable ? "Bloqueada" : "Padrão", true);
                        return ActionResult.Ok(enable ? "Telemetria NVIDIA bloqueada!" : "Telemetria NVIDIA restaurada.");

                    case "drv_nv_hdcp":
                        string clsPath = FindGpuClassRegPath("NVIDIA");
                        if (string.IsNullOrEmpty(clsPath)) return ActionResult.Fail("Chave de classe da GPU NVIDIA não encontrada.");
                        using (RegistryKey k = Registry.LocalMachine.OpenSubKey(clsPath, true))
                        {
                            if (k == null) return ActionResult.Fail("Sem acesso à chave do driver de vídeo.");
                            if (enable) k.SetValue("RMHdcpKeyglobZero", 1, RegistryValueKind.DWord);
                            else if (k.GetValue("RMHdcpKeyglobZero") != null) k.DeleteValue("RMHdcpKeyglobZero", false);
                        }
                        AuditLogger.Log("DRIVER_TWEAK", "RMHdcpKeyglobZero", enable ? "1" : "Removido", true);
                        return ActionResult.Ok(enable ? "Overhead HDCP reduzido no driver NVIDIA (reinicie o PC)." : "HDCP restaurado ao padrão.");

                    case "drv_amd_ulps":
                        int cnt = SetAmdUlps(!enable);
                        AuditLogger.Log("DRIVER_TWEAK", "AMD ULPS", (enable ? "OFF" : "ON") + " (" + cnt + " chaves)", true);
                        return ActionResult.Ok(enable ? "AMD ULPS desativado (reinicie o PC)!" : "AMD ULPS restaurado.");

                    case "drv_block_wu_overwrite":
                        using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate"))
                            k.SetValue("ExcludeWUDriversInQualityUpdate", enable ? 1 : 0, RegistryValueKind.DWord);
                        AuditLogger.Log("DRIVER_TWEAK", "Proteção Driver-Only", "ExcludeWUDriversInQualityUpdate=" + (enable ? "1" : "0"), true);
                        return ActionResult.Ok(enable ? "Proteção ativa! O Windows Update não vai mais sobrescrever seu Driver-Only." : "Atualizações automáticas de drivers via Windows Update reativadas.");

                    default:
                        return ActionResult.Fail("Ajuste de driver não encontrado: " + id);
                }
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao aplicar ajuste de driver: " + ex.Message);
            }
        }

        public static ActionResult CleanGpuShaderCache()
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow");
            string[] dirs = new string[]
            {
                Path.Combine(localApp, "D3DSCache"),
                Path.Combine(localApp, @"NVIDIA\DXCache"),
                Path.Combine(localApp, @"NVIDIA\GLCache"),
                Path.Combine(localLow, @"NVIDIA\PerDriverVersion\DXCache"),
                Path.Combine(localApp, @"AMD\DxCache"),
                Path.Combine(localApp, @"AMD\DxcCache"),
                Path.Combine(localApp, @"AMD\GLCache"),
                Path.Combine(localApp, @"AMD\VkCache")
            };

            long freed = 0;
            int files = 0;
            foreach (string d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                DeleteFilesRecursive(d, ref freed, ref files);
            }

            double mb = Math.Round(freed / (1024.0 * 1024.0), 1);
            AuditLogger.Log("SHADER_CACHE", "GPU Shader Cache", string.Format("{0} MB limpos ({1} arquivos)", mb, files), true);
            return ActionResult.Ok(string.Format("Cache de Shaders limpo! {0} MB liberados ({1} arquivos). Jogos recriarão shaders limpos na próxima abertura.", mb, files));
        }

        public static List<CatalogDriverItem> SearchCatalogForDevice(string hardwareId, string deviceName, string installedVersion, string provider, HardwareProfile hw, string fullHardwareId = "")
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            List<CatalogDriverItem> results = new List<CatalogDriverItem>();
            if (string.IsNullOrWhiteSpace(hardwareId) && string.IsNullOrWhiteSpace(fullHardwareId)) return results;

            string shortId = NormalizeHardwareIdForCatalog(!string.IsNullOrWhiteSpace(hardwareId) ? hardwareId : fullHardwareId);
            string exactSubsys = StripRevOnly(fullHardwareId);
            if (string.IsNullOrEmpty(shortId)) return results;

            bool isWin11 = hw != null && hw.Os != null && hw.Os.IsWindows11;
            string osToken = isWin11 ? "Windows 11" : "Windows 10";

            // Try exact SUBSYS + OS first (crucial for OEM-specific audio codecs like Realtek UAD!), then short ID + OS, then short ID
            List<string> queries = new List<string>();
            if (!string.IsNullOrEmpty(exactSubsys) && !exactSubsys.Equals(shortId, StringComparison.OrdinalIgnoreCase))
            {
                queries.Add(exactSubsys + " " + osToken);
                queries.Add(exactSubsys);
            }
            queries.Add(shortId + " " + osToken);
            queries.Add(shortId);
            HashSet<string> seenVers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string rawQ in queries)
            {
                try
                {
                    string url = "https://www.catalog.update.microsoft.com/Search.aspx?q=" + Uri.EscapeDataString(rawQ);
                    string html;
                    using (WebClient wc = new WebClient())
                    {
                        wc.Encoding = System.Text.Encoding.UTF8;
                        wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                        html = wc.DownloadString(url);
                    }

                    MatchCollection rows = Regex.Matches(html, @"<tr[^>]*id=""([0-9a-fA-F\-]{36})_R\d+""[^>]*>([\s\S]*?)</tr>");
                    foreach (Match row in rows)
                    {
                        string uid = row.Groups[1].Value;
                        MatchCollection tds = Regex.Matches(row.Groups[2].Value, @"<td[^>]*>([\s\S]*?)</td>");
                        if (tds.Count < 7) continue;

                        string title = CleanHtmlText(tds[1].Groups[1].Value);
                        string products = CleanHtmlText(tds[2].Groups[1].Value);
                        string date = CleanHtmlText(tds[4].Groups[1].Value);
                        string ver = CleanHtmlText(tds[5].Groups[1].Value);
                        string sizeRaw = CleanHtmlText(tds[6].Groups[1].Value);

                        // Extract readable size (e.g. "12.6 MB" or "584 KB")
                        Match szM = Regex.Match(sizeRaw, @"\d+(?:[\.,]\d+)?\s*(?:KB|MB|GB)", RegexOptions.IgnoreCase);
                        string sizeText = szM.Success ? szM.Value : sizeRaw;

                        // Filter out incompatible architectures
                        string combined = (title + " " + products).ToLowerInvariant();
                        if (combined.Contains("arm64") || combined.Contains("x86-based")) continue;
                        if (isWin11 && !combined.Contains("windows 11") && !combined.Contains("windows 10")) continue;
                        if (!isWin11 && combined.Contains("windows 11") && !combined.Contains("windows 10")) continue;

                        string dedupeKey = ver + "|" + title;
                        if (seenVers.Contains(dedupeKey)) continue;
                        seenVers.Add(dedupeKey);

                        bool isVendorUpgrade = !string.IsNullOrEmpty(provider) &&
                            provider.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) &&
                            !title.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);

                        bool isNewer = isVendorUpgrade || CompareDottedVersion(ver, installedVersion) > 0;

                        CatalogDriverItem item = new CatalogDriverItem();
                        item.UpdateId = uid;
                        item.Title = title;
                        item.Version = ver;
                        item.Date = date;
                        item.TargetOs = products.Length > 85 ? products.Substring(0, 82) + "..." : products;
                        item.SizeText = sizeText;
                        item.DeviceName = deviceName;
                        item.HardwareId = shortId;
                        item.InstalledVersion = installedVersion;
                        item.IsNewer = isNewer;
                        results.Add(item);

                        if (results.Count >= 10) break;
                    }
                    if (results.Count > 0) break;
                }
                catch { }
            }

            return results
                .OrderByDescending(x => x.IsNewer)
                .ThenByDescending(x => ParseDateSafe(x.Date))
                .Take(8)
                .ToList();
        }

        private static void ScanCatalogUpdatesForSystem(HardwareProfile hw)
        {
            List<SystemDriverItem> sysDrivers = ScanKeySystemDrivers();
            List<SystemDriverItem> targets = sysDrivers
                .Where(d => !string.IsNullOrEmpty(d.HardwareId) &&
                            d.Category != "Vídeo / GPU" &&
                            (d.Category == "Rede / Wi-Fi" || d.Category == "Áudio" || d.Category == "Chipset & PCI" || d.Category == "Armazenamento" || d.Category == "USB & Bluetooth") &&
                            (d.AgeDays > 180 || string.Equals(d.Provider, "Microsoft", StringComparison.OrdinalIgnoreCase)))
                .Take(8)
                .ToList();

            List<CatalogDriverItem> found = new List<CatalogDriverItem>();
            object fLock = new object();

            System.Threading.Tasks.Parallel.ForEach(targets, d =>
            {
                try
                {
                    List<CatalogDriverItem> cands = SearchCatalogForDevice(d.HardwareId, d.DeviceName, d.RawVersion, d.Provider, hw, d.FullHardwareId);
                    CatalogDriverItem best = cands.FirstOrDefault(c => c.IsNewer);
                    if (best != null)
                    {
                        lock (fLock) { found.Add(best); }
                    }
                }
                catch { }
            });

            _lastCatalogUpdates = found.OrderBy(x => x.DeviceName).ToList();
            if (_lastCatalogUpdates.Count > 0)
            {
                _lastWuStatus = string.Format("{0} driver(s) WHQL mais recentes encontrados no Catálogo Oficial Microsoft!", _lastCatalogUpdates.Count);
            }
        }

        public static ActionResult StartCatalogDriverInstall(string updateId, string title, string version)
        {
            List<Dictionary<string, string>> single = new List<Dictionary<string, string>>();
            Dictionary<string, string> item = new Dictionary<string, string>();
            item["updateId"] = updateId ?? "";
            item["title"] = title ?? "Driver WHQL";
            item["version"] = version ?? "";
            single.Add(item);
            return StartBatchCatalogDriverInstall(single);
        }

        public static ActionResult StartBatchCatalogDriverInstall(List<Dictionary<string, string>> items)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Instalar drivers exige Modo Administrador.");

            if (items == null || items.Count == 0)
                return ActionResult.Fail("Selecione ao menos um driver para baixar e instalar.");

            List<Dictionary<string, string>> valid = new List<Dictionary<string, string>>();
            foreach (Dictionary<string, string> it in items)
            {
                string uid = it.ContainsKey("updateId") && it["updateId"] != null ? it["updateId"].Trim() : "";
                if (!Regex.IsMatch(uid, @"^[0-9a-fA-F\-]{36}$")) continue;
                Dictionary<string, string> clean = new Dictionary<string, string>();
                clean["updateId"] = uid;
                clean["title"] = it.ContainsKey("title") && !string.IsNullOrWhiteSpace(it["title"]) ? it["title"].Trim() : "Driver WHQL";
                clean["version"] = it.ContainsKey("version") && it["version"] != null ? it["version"].Trim() : "";
                valid.Add(clean);
            }

            if (valid.Count == 0)
                return ActionResult.Fail("Nenhum pacote WHQL válido selecionado.");

            lock (_dlLock)
            {
                if (_dlProgress.Active)
                    return ActionResult.Fail("Já existe um download/instalação de driver em andamento (" + _dlProgress.Percent + "%).");

                _dlProgress = new DriverDownloadProgress
                {
                    Active = true,
                    Completed = false,
                    Failed = false,
                    Percent = 2,
                    DownloadedMb = 0,
                    TotalMb = 0,
                    FilePath = "",
                    StatusText = valid.Count == 1
                        ? "Iniciando instalação WHQL de " + valid[0]["title"] + "..."
                        : string.Format("Iniciando fila de atualização para {0} driver(s) WHQL...", valid.Count)
                };
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                int total = valid.Count;
                int succeeded = 0;
                int failed = 0;
                bool anyReboot = false;
                string lastDir = "";
                List<string> errors = new List<string>();

                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

                for (int idx = 0; idx < total; idx++)
                {
                    string uid = valid[idx]["updateId"];
                    string safeTitle = valid[idx]["title"];
                    string version = valid[idx]["version"];
                    string prefix = total > 1 ? string.Format("[{0}/{1}] ", idx + 1, total) : "";
                    double basePct = (idx * 100.0) / total;
                    double slice = 100.0 / total;

                    try
                    {
                        lock (_dlLock)
                        {
                            _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * 0.05));
                            _dlProgress.StatusText = prefix + "Obtendo link oficial .cab para " + safeTitle + "...";
                        }

                        // 1. Resolve direct .cab download URL from DownloadDialog.aspx
                        string postBody = "updateIDs=" + Uri.EscapeDataString("[{\"size\":0,\"languages\":\"\",\"uidInfo\":\"" + uid + "\",\"updateID\":\"" + uid + "\"}]");
                        string dialogHtml;
                        using (WebClient wc = new WebClient())
                        {
                            wc.Encoding = System.Text.Encoding.UTF8;
                            wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                            wc.Headers.Add("Content-Type", "application/x-www-form-urlencoded");
                            dialogHtml = wc.UploadString("https://www.catalog.update.microsoft.com/DownloadDialog.aspx", "POST", postBody);
                        }

                        MatchCollection cabMatches = Regex.Matches(dialogHtml, @"https?://[^'""\s<>]+\.cab", RegexOptions.IgnoreCase);
                        string cabUrl = "";
                        foreach (Match m in cabMatches)
                        {
                            string u = m.Value;
                            Uri uriObj;
                            if (Uri.TryCreate(u, UriKind.Absolute, out uriObj))
                            {
                                string host = uriObj.Host.ToLowerInvariant();
                                if (host.EndsWith(".windowsupdate.com") || host.EndsWith(".microsoft.com"))
                                {
                                    cabUrl = u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "https://" + u.Substring(7) : u;
                                    break;
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(cabUrl))
                            throw new Exception("Link oficial .cab não retornado pelo Catálogo Microsoft.");

                        string dlRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"Downloads\VELOX_Drivers");
                        string workDir = Path.Combine(dlRoot, "WHQL_" + uid.Substring(0, 8));
                        string extractDir = Path.Combine(workDir, "extracted");
                        if (Directory.Exists(workDir)) { try { Directory.Delete(workDir, true); } catch { } }
                        Directory.CreateDirectory(extractDir);
                        string cabPath = Path.Combine(workDir, "driver_whql.cab");
                        lastDir = extractDir;

                        // 2. Download .cab with live progress
                        using (WebClient wc = new WebClient())
                        {
                            wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                            wc.DownloadProgressChanged += (s, e) =>
                            {
                                lock (_dlLock)
                                {
                                    int pct = Math.Min(99, (int)Math.Round(basePct + slice * (0.10 + (e.ProgressPercentage / 100.0) * 0.60)));
                                    _dlProgress.Percent = pct;
                                    _dlProgress.DownloadedMb = Math.Round(e.BytesReceived / (1024.0 * 1024.0), 1);
                                    _dlProgress.TotalMb = Math.Round(e.TotalBytesToReceive / (1024.0 * 1024.0), 1);
                                    _dlProgress.StatusText = string.Format("{0}Baixando {1} ({2} / {3} MB)...", prefix, safeTitle, _dlProgress.DownloadedMb, _dlProgress.TotalMb);
                                }
                            };
                            wc.DownloadFileTaskAsync(new Uri(cabUrl), cabPath).Wait();
                        }

                        // 3. Extract .cab using native expand.exe
                        lock (_dlLock)
                        {
                            _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * 0.78));
                            _dlProgress.StatusText = prefix + "Extraindo pacote WHQL (" + safeTitle + ")...";
                        }
                        string expOut;
                        int expCode = CommandRunner.RunWithExitCode("expand.exe", string.Format("\"{0}\" -F:* \"{1}\"", cabPath, extractDir), 45000, out expOut);
                        string[] infs = Directory.GetFiles(extractDir, "*.inf", SearchOption.AllDirectories);
                        if (infs.Length == 0)
                            throw new Exception("Nenhum arquivo .inf encontrado no .cab (expand=" + expCode + ").");

                        // 4. Install via native pnputil.exe
                        lock (_dlLock)
                        {
                            _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * 0.90));
                            _dlProgress.StatusText = string.Format("{0}Instalando {1} via pnputil ({2} .inf)...", prefix, safeTitle, infs.Length);
                        }
                        string pnpOut;
                        int pnpCode = CommandRunner.RunWithExitCode("pnputil.exe", string.Format("/add-driver \"{0}\\*.inf\" /subdirs /install", extractDir), 90000, out pnpOut);

                        bool ok = (pnpCode == 0 || pnpCode == 3010 || pnpCode == 259);
                        bool rebootNeeded = (pnpCode == 3010) || (pnpOut.IndexOf("reboot", StringComparison.OrdinalIgnoreCase) >= 0) || (pnpOut.IndexOf("reinic", StringComparison.OrdinalIgnoreCase) >= 0);
                        bool stagedOnly = (pnpCode == 0) &&
                            (pnpOut.IndexOf("Updated", StringComparison.OrdinalIgnoreCase) < 0 &&
                             pnpOut.IndexOf("atualizado", StringComparison.OrdinalIgnoreCase) < 0 &&
                             pnpOut.IndexOf("Installed", StringComparison.OrdinalIgnoreCase) < 0 &&
                             pnpOut.IndexOf("instalado", StringComparison.OrdinalIgnoreCase) < 0);
                        if (rebootNeeded) anyReboot = true;

                        if (ok)
                        {
                            succeeded++;
                            if (rebootNeeded) Program.MarkRebootPending("Driver " + safeTitle);
                            if (!stagedOnly)
                                _lastCatalogUpdates.RemoveAll(x => string.Equals(x.UpdateId, uid, StringComparison.OrdinalIgnoreCase));
                            else
                                errors.Add(safeTitle + " (adicionado ao DriverStore, mas SUBSYS OEM não casou — tente outra versão ou SDIO)");
                        }
                        else
                        {
                            failed++;
                            errors.Add(safeTitle + " (pnputil " + pnpCode + ")");
                        }
                        AuditLogger.Log("DRIVER_INSTALL", safeTitle, string.Format("v{0} | pnputil code={1} | stagedOnly={2} | {3}", version, pnpCode, stagedOnly, extractDir), ok);
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        errors.Add(safeTitle + ": " + ex.Message);
                        AuditLogger.Log("DRIVER_INSTALL", safeTitle, ex.Message, false);
                    }
                }

                string finalMsg;
                if (total == 1 && succeeded == 1 && errors.Count > 0)
                    finalMsg = errors[0];
                else if (total == 1 && succeeded == 1)
                    finalMsg = string.Format("Driver '{0}' ({1}) instalado e aplicado com sucesso via pnputil!{2}", valid[0]["title"], valid[0]["version"], anyReboot ? " Reinicie o PC para concluir." : "");
                else if (failed == 0 && errors.Count == 0)
                    finalMsg = string.Format("Todos os {0} drivers WHQL foram baixados e instalados com sucesso!{1}", succeeded, anyReboot ? " Reinicie o PC para concluir." : "");
                else if (succeeded > 0)
                    finalMsg = string.Format("{0} de {1} drivers processados ({2}).{3}", succeeded, total, string.Join("; ", errors.ToArray()), anyReboot ? " Reinicie o PC." : "");
                else
                    finalMsg = "Falha ao instalar driver(s): " + string.Join("; ", errors.ToArray());

                lock (_dlLock)
                {
                    _dlProgress.Active = false;
                    _dlProgress.Completed = succeeded > 0;
                    _dlProgress.Failed = failed > 0 && succeeded == 0;
                    _dlProgress.Percent = 100;
                    _dlProgress.FilePath = lastDir;
                    _dlProgress.StatusText = finalMsg;
                }
            });

            return ActionResult.Ok(valid.Count == 1
                ? "Download e instalação WHQL iniciados para '" + valid[0]["title"] + "'!"
                : string.Format("Atualização em lote iniciada para {0} drivers WHQL! Acompanhe o progresso ao vivo.", valid.Count));
        }

        public static List<CatalogDriverItem> SearchCatalogBatch(List<Dictionary<string, string>> devices, HardwareProfile hw)
        {
            List<CatalogDriverItem> found = new List<CatalogDriverItem>();
            if (devices == null || devices.Count == 0) return found;
            object fLock = new object();

            System.Threading.Tasks.Parallel.ForEach(devices.Take(12), d =>
            {
                try
                {
                    string hwid = d.ContainsKey("hardwareId") ? d["hardwareId"] : "";
                    string fullHw = d.ContainsKey("fullHardwareId") ? d["fullHardwareId"] : "";
                    string name = d.ContainsKey("deviceName") ? d["deviceName"] : "Dispositivo";
                    string ver = d.ContainsKey("installedVersion") ? d["installedVersion"] : "";
                    string prov = d.ContainsKey("provider") ? d["provider"] : "";
                    if (string.IsNullOrWhiteSpace(hwid) && string.IsNullOrWhiteSpace(fullHw)) return;
                    List<CatalogDriverItem> cands = SearchCatalogForDevice(hwid, name, ver, prov, hw, fullHw);
                    CatalogDriverItem best = cands.FirstOrDefault(c => c.IsNewer) ?? cands.FirstOrDefault();
                    if (best != null)
                    {
                        lock (fLock) { found.Add(best); }
                    }
                }
                catch { }
            });

            return found.OrderByDescending(x => x.IsNewer).ThenBy(x => x.DeviceName).ToList();
        }

        private static string StripRevOnly(string hwid)
        {
            if (string.IsNullOrWhiteSpace(hwid)) return "";
            string s = hwid.Trim();
            int idxRev = s.IndexOf("&REV_", StringComparison.OrdinalIgnoreCase);
            if (idxRev > 0) s = s.Substring(0, idxRev);
            return s;
        }

        private static string NormalizeHardwareIdForCatalog(string hwid)
        {
            if (string.IsNullOrWhiteSpace(hwid)) return "";
            string s = hwid.Trim();
            int idxSub = s.IndexOf("&SUBSYS", StringComparison.OrdinalIgnoreCase);
            if (idxSub > 0) s = s.Substring(0, idxSub);
            int idxRev = s.IndexOf("&REV_", StringComparison.OrdinalIgnoreCase);
            if (idxRev > 0) s = s.Substring(0, idxRev);
            return s;
        }

        private static string CleanHtmlText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = Regex.Replace(raw, @"<[^>]+>", " ");
            s = s.Replace("&amp;", "&").Replace("&nbsp;", " ").Replace("&quot;", "\"").Replace("&#39;", "'").Replace("&lt;", "<").Replace("&gt;", ">");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        private static int CompareDottedVersion(string vA, string vB)
        {
            if (string.IsNullOrWhiteSpace(vA) || string.IsNullOrWhiteSpace(vB)) return 0;
            string[] a = Regex.Replace(vA, @"[^0-9\.]", "").Split(new char[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            string[] b = Regex.Replace(vB, @"[^0-9\.]", "").Split(new char[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            int len = Math.Max(a.Length, b.Length);
            for (int i = 0; i < len; i++)
            {
                long nA = 0, nB = 0;
                if (i < a.Length) long.TryParse(a[i], out nA);
                if (i < b.Length) long.TryParse(b[i], out nB);
                if (nA != nB) return nA > nB ? 1 : -1;
            }
            return 0;
        }

        private static DateTime ParseDateSafe(string d)
        {
            DateTime dt;
            if (DateTime.TryParse(d, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out dt)) return dt;
            if (DateTime.TryParse(d, out dt)) return dt;
            return DateTime.MinValue;
        }

        private static List<SystemDriverItem> ScanKeySystemDrivers()
        {
            List<SystemDriverItem> list = new List<SystemDriverItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate, HardWareID, InfName FROM Win32_PnPSignedDriver WHERE DeviceName IS NOT NULL AND DriverVersion IS NOT NULL"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        string cls = obj["DeviceClass"] != null ? obj["DeviceClass"].ToString().ToUpperInvariant() : "";
                        string name = obj["DeviceName"] != null ? obj["DeviceName"].ToString().Trim() : "";
                        string prov = obj["DriverProviderName"] != null ? obj["DriverProviderName"].ToString().Trim() : "";
                        string ver = obj["DriverVersion"] != null ? obj["DriverVersion"].ToString().Trim() : "";
                        string hwid = obj["HardWareID"] != null ? obj["HardWareID"].ToString().Trim() : "";
                        string inf = obj["InfName"] != null ? obj["InfName"].ToString().Trim() : "";

                        if (string.IsNullOrEmpty(name)) continue;

                        string cat = "";
                        if (cls == "DISPLAY") cat = "Vídeo / GPU";
                        else if (cls == "NET") cat = "Rede / Wi-Fi";
                        else if (cls == "MEDIA" || cls == "AUDIOENDPOINT") cat = "Áudio";
                        else if (cls == "SCSIADAPTER" || cls == "HDC" || cls == "DISKDRIVE") cat = "Armazenamento";
                        else if (cls == "BLUETOOTH" || cls == "USB") cat = "USB & Bluetooth";
                        else if (cls == "SYSTEM" && (name.ToLowerInvariant().Contains("chipset") || name.ToLowerInvariant().Contains("amd") || name.ToLowerInvariant().Contains("intel") || name.ToLowerInvariant().Contains("pci"))) cat = "Chipset & PCI";
                        else continue;

                        string nLow = name.ToLowerInvariant();
                        if (nLow.Contains("wan miniport") || nLow.Contains("kernel debug") || nLow.Contains("root hub") || nLow.Contains("composite device") || nLow.Contains("generic") || nLow.Contains("virtual"))
                            continue;

                        // Distinguish generic audio devices by hardware vendor ID
                        string displayName = name;
                        if (nLow == "high definition audio device" || nLow == "dispositivo de high definition audio")
                        {
                            string hUp = hwid.ToUpperInvariant();
                            if (hUp.Contains("VEN_10EC")) displayName = name + " (Realtek)";
                            else if (hUp.Contains("VEN_10DE")) displayName = name + " (NVIDIA HDMI)";
                            else if (hUp.Contains("VEN_1002")) displayName = name + " (AMD HDMI)";
                            else if (hUp.Contains("VEN_8086")) displayName = name + " (Intel)";
                        }

                        string shortHw = NormalizeHardwareIdForCatalog(hwid);
                        string key = cat + "|" + displayName + "|" + shortHw;
                        if (seen.Contains(key)) continue;
                        seen.Add(key);

                        string dateStr = "N/D";
                        int ageDays = 0;
                        string rawDt = obj["DriverDate"] != null ? obj["DriverDate"].ToString() : "";
                        if (rawDt.Length >= 8)
                        {
                            try
                            {
                                DateTime dt = ManagementDateTimeConverter.ToDateTime(rawDt);
                                dateStr = dt.ToString("dd/MM/yyyy");
                                ageDays = Math.Max(0, (int)(DateTime.Now - dt).TotalDays);
                            }
                            catch { }
                        }

                        SystemDriverItem item = new SystemDriverItem();
                        item.DeviceName = displayName;
                        item.Category = cat;
                        item.Provider = prov;
                        item.Version = cat == "Vídeo / GPU" ? DecodeFriendlyGpuVersion(prov.ToUpperInvariant().Contains("NVIDIA") ? "NVIDIA" : "", ver) + " (" + ver + ")" : ver;
                        item.RawVersion = ver;
                        item.HardwareId = shortHw;
                        item.FullHardwareId = StripRevOnly(hwid);
                        item.InfName = inf;
                        item.Date = dateStr;
                        item.AgeDays = ageDays;
                        item.Status = ageDays > 540 ? "Antigo" : (ageDays > 180 ? "Verificar" : "Recente");
                        list.Add(item);
                    }
                }
            }
            catch { }

            return list
                .OrderBy(x => x.Category == "Vídeo / GPU" ? 0 : (x.Category == "Rede / Wi-Fi" ? 1 : (x.Category == "Áudio" ? 2 : 3)))
                .ThenBy(x => x.DeviceName)
                .Take(45)
                .ToList();
        }

        public static List<PciMsiDeviceItem> ScanPciMsiDevices()
        {
            List<PciMsiDeviceItem> list = new List<PciMsiDeviceItem>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, PNPClass, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'PCI\\\\VEN_%'"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        string name = obj["Name"] != null ? obj["Name"].ToString().Trim() : "";
                        string cls = obj["PNPClass"] != null ? obj["PNPClass"].ToString().ToUpperInvariant() : "";
                        string pnpId = obj["PNPDeviceID"] != null ? obj["PNPDeviceID"].ToString().Trim() : "";
                        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(pnpId)) continue;

                        string cat = "";
                        if (cls == "DISPLAY") cat = "GPU / Vídeo";
                        else if (cls == "NET") cat = "Rede / Ethernet";
                        else if (cls == "MEDIA" || name.IndexOf("High Definition Audio", StringComparison.OrdinalIgnoreCase) >= 0) cat = "Áudio HD";
                        else if (cls == "USB") cat = "USB (xHCI)";
                        else if (cls == "SCSIADAPTER" || cls == "HDC") cat = "NVMe / Armazenamento";
                        else continue;

                        string intBase = @"SYSTEM\CurrentControlSet\Enum\" + pnpId + @"\Device Parameters\Interrupt Management";
                        string msiKey = intBase + @"\MessageSignaledInterruptProperties";
                        string affKey = intBase + @"\Affinity Policy";
                        bool msiOn = HardwareScanner.ReadDword(Registry.LocalMachine, msiKey, "MSISupported", 0) == 1;
                        int prio = HardwareScanner.ReadDword(Registry.LocalMachine, affKey, "DevicePriority", 0);

                        PciMsiDeviceItem it = new PciMsiDeviceItem();
                        it.DeviceName = name;
                        it.Category = cat;
                        it.PnpDeviceId = pnpId;
                        it.MsiSupported = msiOn;
                        it.Priority = prio;
                        it.PriorityLabel = prio == 3 ? "Alta" : (prio == 2 ? "Normal" : (prio == 1 ? "Baixa" : "Padrão"));
                        list.Add(it);
                    }
                }
            }
            catch { }
            return list
                .OrderBy(x => x.Category == "GPU / Vídeo" ? 0 : (x.Category == "Rede / Ethernet" ? 1 : (x.Category == "Áudio HD" ? 2 : (x.Category == "USB (xHCI)" ? 3 : 4))))
                .ThenBy(x => x.DeviceName)
                .ToList();
        }

        public static ActionResult SetPciMsiDevice(string pnpDeviceId, bool enableMsi, int priority)
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Alterar MSI Mode / Prioridade IRQ exige Modo Administrador.");
            if (string.IsNullOrWhiteSpace(pnpDeviceId) || !pnpDeviceId.StartsWith(@"PCI\VEN_", StringComparison.OrdinalIgnoreCase))
                return ActionResult.Fail("Dispositivo PCI inválido.");

            try
            {
                string intBase = @"SYSTEM\CurrentControlSet\Enum\" + pnpDeviceId + @"\Device Parameters\Interrupt Management";
                using (RegistryKey k = Registry.LocalMachine.CreateSubKey(intBase + @"\MessageSignaledInterruptProperties"))
                    k.SetValue("MSISupported", enableMsi ? 1 : 0, RegistryValueKind.DWord);

                using (RegistryKey ak = Registry.LocalMachine.CreateSubKey(intBase + @"\Affinity Policy"))
                {
                    if (priority >= 1 && priority <= 3) ak.SetValue("DevicePriority", priority, RegistryValueKind.DWord);
                    else if (ak.GetValue("DevicePriority") != null) ak.DeleteValue("DevicePriority", false);
                }

                Program.MarkRebootPending("MSI Mode PCI");
                string pLbl = priority == 3 ? "Alta" : (priority == 2 ? "Normal" : (priority == 1 ? "Baixa" : "Padrão"));
                AuditLogger.Log("PCI_MSI", pnpDeviceId, string.Format("MSISupported={0}, Priority={1}", enableMsi ? 1 : 0, pLbl), true);
                return ActionResult.Ok(string.Format("MSI Mode {0} (Prioridade: {1}) aplicado! Reinicie o PC para entrar em vigor.", enableMsi ? "ATIVADO" : "DESATIVADO", pLbl));
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao configurar MSI Mode: " + ex.Message);
            }
        }

        public static string DecodeFriendlyGpuVersion(string vendor, string rawVersion)
        {
            if (string.IsNullOrEmpty(rawVersion)) return "N/D";
            if (vendor == "NVIDIA")
            {
                // WMI format e.g. 32.0.16.2147 -> last 5 digits = 621.47; 32.0.15.6636 -> 566.36
                string digits = Regex.Replace(rawVersion, @"[^0-9]", "");
                if (digits.Length >= 5)
                {
                    string last5 = digits.Substring(digits.Length - 5);
                    return last5.Substring(0, 3) + "." + last5.Substring(3, 2);
                }
            }
            return rawVersion;
        }

        private static bool IsNewerVersion(string currentVer, string latestVer)
        {
            try
            {
                double cur, lat;
                if (double.TryParse(currentVer, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out cur) &&
                    double.TryParse(latestVer, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out lat))
                {
                    return lat > cur + 0.001;
                }
            }
            catch { }
            return !string.Equals(currentVer, latestVer, StringComparison.OrdinalIgnoreCase);
        }

        private static string FindPrimaryGpuPnpId(string gpuName)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        string n = obj["Name"] != null ? obj["Name"].ToString().Trim() : "";
                        string pnp = obj["PNPDeviceID"] != null ? obj["PNPDeviceID"].ToString().Trim() : "";
                        if (!string.IsNullOrEmpty(pnp) && (string.IsNullOrEmpty(gpuName) || n.Equals(gpuName, StringComparison.OrdinalIgnoreCase)))
                            return pnp;
                    }
                }
            }
            catch { }
            return "";
        }

        private static string FindGpuClassRegPath(string vendorHint)
        {
            try
            {
                string basePath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using (RegistryKey bk = Registry.LocalMachine.OpenSubKey(basePath))
                {
                    if (bk == null) return "";
                    foreach (string sub in bk.GetSubKeyNames())
                    {
                        if (!sub.StartsWith("0")) continue;
                        using (RegistryKey k = bk.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string desc = k.GetValue("DriverDesc") != null ? k.GetValue("DriverDesc").ToString().ToUpperInvariant() : "";
                            if (desc.Contains(vendorHint.ToUpperInvariant()))
                                return basePath + "\\" + sub;
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static bool IsGpuMsiEnabled(string pnpId)
        {
            if (string.IsNullOrEmpty(pnpId)) return false;
            string p = @"SYSTEM\CurrentControlSet\Enum\" + pnpId + @"\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
            return HardwareScanner.ReadDword(Registry.LocalMachine, p, "MSISupported", 0) == 1;
        }

        private static bool IsPcieLspmDisabled()
        {
            int val = HardwareScanner.ReadPowerSettingAcValue("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5");
            return val == 0;
        }

        private static bool IsNvidiaTelemetryDisabled()
        {
            int opt = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\NVIDIA Corporation\NvControlPanel2\Client", "OptInOrOutPreference", 1);
            int svc = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\NvTelemetryContainer", "Start", 4);
            return opt == 0 && svc == 4;
        }

        private static bool IsNvidiaPowerMizerMax()
        {
            string p = FindGpuClassRegPath("NVIDIA");
            if (string.IsNullOrEmpty(p)) return false;
            return HardwareScanner.ReadDword(Registry.LocalMachine, p, "RMHdcpKeyglobZero", 0) == 1;
        }

        private static bool IsAmdUlpsDisabled()
        {
            string p = FindGpuClassRegPath("AMD");
            if (string.IsNullOrEmpty(p)) p = FindGpuClassRegPath("RADEON");
            if (string.IsNullOrEmpty(p)) return false;
            return HardwareScanner.ReadDword(Registry.LocalMachine, p, "EnableUlps", 1) == 0;
        }

        private static int SetAmdUlps(bool enable)
        {
            int count = 0;
            try
            {
                string basePath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using (RegistryKey bk = Registry.LocalMachine.OpenSubKey(basePath))
                {
                    if (bk == null) return 0;
                    foreach (string sub in bk.GetSubKeyNames())
                    {
                        if (!sub.StartsWith("0")) continue;
                        try
                        {
                            using (RegistryKey k = bk.OpenSubKey(sub, true))
                            {
                                if (k != null && k.GetValue("EnableUlps") != null)
                                {
                                    k.SetValue("EnableUlps", enable ? 1 : 0, RegistryValueKind.DWord);
                                    if (k.GetValue("EnableUlps_NA") != null)
                                        k.SetValue("EnableUlps_NA", enable ? 1 : 0, RegistryValueKind.DWord);
                                    count++;
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return count;
        }

        private static bool HasUwpPackage(string partialName)
        {
            try
            {
                string outStr = CommandRunner.Run("powershell.exe", "-NoProfile -Command \"(Get-AppxPackage '*" + partialName + "*' -ErrorAction SilentlyContinue) -ne $null\"", 5000);
                return outStr.Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static double MeasureShaderCacheMb()
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow");
            string[] dirs = new string[]
            {
                Path.Combine(localApp, "D3DSCache"),
                Path.Combine(localApp, @"NVIDIA\DXCache"),
                Path.Combine(localApp, @"NVIDIA\GLCache"),
                Path.Combine(localLow, @"NVIDIA\PerDriverVersion\DXCache"),
                Path.Combine(localApp, @"AMD\DxCache"),
                Path.Combine(localApp, @"AMD\DxcCache"),
                Path.Combine(localApp, @"AMD\GLCache"),
                Path.Combine(localApp, @"AMD\VkCache")
            };
            long total = 0;
            foreach (string d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                SumDirBytes(d, ref total, 0);
            }
            return Math.Round(total / (1024.0 * 1024.0), 1);
        }

        private static void SumDirBytes(string dir, ref long total, int depth)
        {
            if (depth > 3) return;
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
                foreach (string sd in Directory.GetDirectories(dir)) SumDirBytes(sd, ref total, depth + 1);
            }
            catch { }
        }

        private static void DeleteFilesRecursive(string dir, ref long freed, ref int count)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        long len = fi.Length;
                        fi.Delete();
                        freed += len;
                        count++;
                    }
                    catch { }
                }
                foreach (string sd in Directory.GetDirectories(dir))
                    DeleteFilesRecursive(sd, ref freed, ref count);
            }
            catch { }
        }

        private static TweakItem MakeTweak(string id, string name, string cat, string desc, string tech, string impact, string safety, bool admin, bool applied, bool rec, string note, string cur)
        {
            TweakItem t = new TweakItem();
            t.Id = id; t.Name = name; t.Category = cat; t.Description = desc; t.TechnicalDetails = tech;
            t.ImpactTag = impact; t.Safety = safety; t.RequiresAdmin = admin; t.IsApplied = applied;
            t.RecommendedForSetup = rec; t.SetupNote = note; t.CurrentValueText = cur;
            return t;
        }
    }
}

