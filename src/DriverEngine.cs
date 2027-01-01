using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class DriverEngine
    {
        private static readonly object _dlLock = new object();
        private static DriverDownloadProgress _dlProgress = new DriverDownloadProgress { Stage = "idle", StageLabel = "" };
        private static volatile bool _cancelRequested = false;

        private static readonly object _scanLock = new object();
        private static DriverScanProgress _scanProgress = new DriverScanProgress();

        private static readonly object _nvCacheLock = new object();
        private static List<NvidiaModelEntry> _nvModelsCache = null;
        private static Dictionary<int, string> _nvSeriesCache = null;

        private static GpuDriverReport _lastOnlineGpu = null;
        private static string _selectedGpuPnpId = "";
        private static List<PendingDriverUpdateItem> _lastWuDrivers = new List<PendingDriverUpdateItem>();
        private static List<CatalogDriverItem> _lastCatalogUpdates = new List<CatalogDriverItem>();
        private static string _lastWuStatus = "Clique em 'Buscar Atualizações Online' para identificar sua placa de vídeo, consultar o driver oficial mais recente e varrer o Catálogo Microsoft WHQL.";

        private class NvidiaModelEntry
        {
            public string Name;
            public string NormName;
            public int Pfid;
            public int Psid;
            public string SeriesName;
            public bool IsNotebookSeries;
            public bool IsGeForce;
            public bool IsWorkstation;
            public bool IsDataCenter;
        }

        public static DriversStatusResponse GetStatus(HardwareProfile hw, string preferredGpuPnpId = "")
        {
            if (!string.IsNullOrWhiteSpace(preferredGpuPnpId))
                _selectedGpuPnpId = preferredGpuPnpId.Trim();

            DriversStatusResponse resp = new DriversStatusResponse();
            List<GpuInfo> freshGpus = HardwareScanner.ScanGpusFresh();
            if (freshGpus == null || freshGpus.Count == 0)
            {
                freshGpus = (hw != null && hw.Gpus != null && hw.Gpus.Count > 0)
                    ? hw.Gpus
                    : new List<GpuInfo>();
            }

            GpuInfo chosenGpu = PickGpu(freshGpus, _selectedGpuPnpId, hw);
            resp.Gpu = InspectGpuDriverFromInfo(chosenGpu, hw);
            resp.DetectedGpus = BuildDetectedGpuOptions(freshGpus, chosenGpu);

            if (_lastOnlineGpu != null && _lastOnlineGpu.OnlineChecked &&
                (string.Equals(_lastOnlineGpu.PnpDeviceId, resp.Gpu.PnpDeviceId, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(_lastOnlineGpu.GpuName, resp.Gpu.GpuName, StringComparison.OrdinalIgnoreCase)))
            {
                CopyOnlineGpuFields(_lastOnlineGpu, resp.Gpu);
                // Re-evaluate UpdateAvailable against the freshly scanned installed version!
                ReevaluateGpuUpdateAvailable(resp.Gpu);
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
            resp.ScanProgress = GetScanProgress();
            return resp;
        }

        private static void CopyOnlineGpuFields(GpuDriverReport src, GpuDriverReport dst)
        {
            dst.OnlineChecked = src.OnlineChecked;
            dst.MatchedModelName = src.MatchedModelName;
            dst.LatestVersion = src.LatestVersion;
            dst.LatestDriverName = src.LatestDriverName;
            dst.LatestReleaseDate = src.LatestReleaseDate;
            dst.LatestFileSize = src.LatestFileSize;
            dst.LatestDownloadUrl = src.LatestDownloadUrl;
            dst.LatestCatalogUpdateId = src.LatestCatalogUpdateId;
            dst.LatestSource = src.LatestSource;
            dst.LatestDetailsUrl = src.LatestDetailsUrl;
            dst.LatestReleaseSummary = src.LatestReleaseSummary;
            dst.UpdateAvailable = src.UpdateAvailable;
            dst.OnlineStatusMessage = src.OnlineStatusMessage;
        }

        private static void ReevaluateGpuUpdateAvailable(GpuDriverReport gpu)
        {
            if (gpu == null || !gpu.OnlineChecked || string.IsNullOrWhiteSpace(gpu.LatestVersion)) return;
            if (gpu.IsBasicDriver)
            {
                gpu.UpdateAvailable = true;
                return;
            }
            if (gpu.Vendor == "NVIDIA" && !string.IsNullOrEmpty(gpu.LatestDownloadUrl) &&
                gpu.LatestDownloadUrl.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                gpu.UpdateAvailable = IsNewerVersion(gpu.FriendlyVersion, gpu.LatestVersion);
            }
            else if (!string.IsNullOrEmpty(gpu.LatestCatalogUpdateId))
            {
                gpu.UpdateAvailable = IsCatalogVersionNewer(gpu.LatestVersion, gpu.RawDriverVersion, gpu.LatestReleaseDate, gpu.DriverDate, false);
            }
        }

        private static GpuInfo PickGpu(List<GpuInfo> gpus, string selectedPnpId, HardwareProfile hw)
        {
            if (gpus != null && gpus.Count > 0)
            {
                if (!string.IsNullOrWhiteSpace(selectedPnpId))
                {
                    GpuInfo byId = gpus.FirstOrDefault(g => string.Equals(g.PnpDeviceId, selectedPnpId, StringComparison.OrdinalIgnoreCase));
                    if (byId != null) return byId;
                }
                GpuInfo dedicated = gpus.FirstOrDefault(g => g.IsDedicated);
                return dedicated != null ? dedicated : gpus[0];
            }
            return hw != null && hw.PrimaryGpu != null ? hw.PrimaryGpu : new GpuInfo { Name = "GPU Padrão", Vendor = "Other" };
        }

        private static List<DetectedGpuOption> BuildDetectedGpuOptions(List<GpuInfo> gpus, GpuInfo primary)
        {
            List<DetectedGpuOption> list = new List<DetectedGpuOption>();
            if (gpus == null) return list;
            foreach (GpuInfo g in gpus)
            {
                string shortHw = NormalizeHardwareIdForCatalog(g.PnpDeviceId);
                DetectedGpuOption opt = new DetectedGpuOption();
                opt.Name = g.Name;
                opt.Vendor = g.Vendor;
                opt.ModelFamily = ClassifyGpuFamily(g.Vendor, g.Name, g.IsBasicDriver);
                opt.VramGb = g.VramGb;
                opt.PnpDeviceId = g.PnpDeviceId ?? "";
                opt.ShortHardwareId = shortHw;
                opt.FriendlyVersion = DecodeFriendlyGpuVersion(g.Vendor, g.DriverVersion);
                opt.DriverDate = string.IsNullOrEmpty(g.DriverDate) ? "N/D" : g.DriverDate;
                opt.IsDedicated = g.IsDedicated;
                opt.IsBasicDriver = g.IsBasicDriver;
                opt.IsPrimary = primary != null && (
                    (!string.IsNullOrEmpty(g.PnpDeviceId) && string.Equals(g.PnpDeviceId, primary.PnpDeviceId, StringComparison.OrdinalIgnoreCase)) ||
                    string.Equals(g.Name, primary.Name, StringComparison.OrdinalIgnoreCase));
                list.Add(opt);
            }
            return list;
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
            List<GpuInfo> fresh = HardwareScanner.ScanGpusFresh();
            GpuInfo primary = PickGpu(fresh, _selectedGpuPnpId, hw);
            return InspectGpuDriverFromInfo(primary, hw);
        }

        private static GpuDriverReport InspectGpuDriverFromInfo(GpuInfo primary, HardwareProfile hw)
        {
            GpuDriverReport rep = new GpuDriverReport();
            rep.GpuName = primary != null && !string.IsNullOrWhiteSpace(primary.Name) ? primary.Name : "GPU Padrão";
            rep.Vendor = primary != null && !string.IsNullOrWhiteSpace(primary.Vendor) ? primary.Vendor : "Other";
            rep.RawDriverVersion = primary != null ? (primary.DriverVersion ?? "") : "";
            rep.DriverDate = primary != null && !string.IsNullOrWhiteSpace(primary.DriverDate) ? primary.DriverDate : "N/D";
            rep.DriverAgeDays = primary != null ? primary.DriverAgeDays : 0;
            rep.VramGb = primary != null ? primary.VramGb : 0;
            rep.IsDedicated = primary != null && primary.IsDedicated;
            rep.IsBasicDriver = primary != null && primary.IsBasicDriver;

            string pnp = primary != null && !string.IsNullOrWhiteSpace(primary.PnpDeviceId)
                ? primary.PnpDeviceId
                : FindPrimaryGpuPnpId(rep.GpuName);
            rep.PnpDeviceId = pnp;
            rep.ShortHardwareId = NormalizeHardwareIdForCatalog(pnp);
            rep.FullHardwareId = StripRevOnly(pnp);
            ExtractPciIds(pnp, rep);

            // Re-infer vendor from PCI VEN ID if WMI returned "Other"
            if (rep.Vendor == "Other" && !string.IsNullOrEmpty(rep.VendorId))
            {
                if (rep.VendorId.Equals("VEN_10DE", StringComparison.OrdinalIgnoreCase)) rep.Vendor = "NVIDIA";
                else if (rep.VendorId.Equals("VEN_1002", StringComparison.OrdinalIgnoreCase)) rep.Vendor = "AMD";
                else if (rep.VendorId.Equals("VEN_8086", StringComparison.OrdinalIgnoreCase)) rep.Vendor = "Intel";
            }

            bool isLaptopGpu = (hw != null && hw.IsLaptop) ||
                rep.GpuName.IndexOf("Laptop", StringComparison.OrdinalIgnoreCase) >= 0 ||
                rep.GpuName.IndexOf("Mobile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                rep.GpuName.IndexOf("Max-Q", StringComparison.OrdinalIgnoreCase) >= 0;
            rep.FormFactor = isLaptopGpu ? "Notebook" : "Desktop";
            rep.ModelFamily = ClassifyGpuFamily(rep.Vendor, rep.GpuName, rep.IsBasicDriver);

            if (rep.Vendor == "AMD")
            {
                string amdRel = ReadAmdAdrenalinVersion();
                rep.FriendlyVersion = !string.IsNullOrEmpty(amdRel)
                    ? amdRel
                    : DecodeFriendlyGpuVersion(rep.Vendor, rep.RawDriverVersion);
            }
            else
            {
                rep.FriendlyVersion = DecodeFriendlyGpuVersion(rep.Vendor, rep.RawDriverVersion);
            }

            rep.ShaderCacheMb = MeasureShaderCacheMb();
            rep.NvApiAvailable = File.Exists(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"));

            if (rep.IsBasicDriver)
            {
                rep.InstallMode = "Driver Básico Microsoft (Sem Driver da GPU!)";
                rep.IsDriverOnly = true;
                rep.OfficialPortalUrl = rep.Vendor == "NVIDIA"
                    ? "https://www.nvidia.com/Download/index.aspx?lang=br"
                    : (rep.Vendor == "AMD"
                        ? "https://www.amd.com/pt/support/download/drivers.html"
                        : (rep.Vendor == "Intel"
                            ? "https://www.intel.com.br/content/www/br/pt/download-center/home.html"
                            : "https://www.catalog.update.microsoft.com/"));
            }
            else if (rep.Vendor == "NVIDIA")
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

        private static void ExtractPciIds(string pnpId, GpuDriverReport rep)
        {
            if (string.IsNullOrWhiteSpace(pnpId)) return;
            Match mVen = Regex.Match(pnpId, @"VEN_[0-9A-Fa-f]{4}", RegexOptions.IgnoreCase);
            Match mDev = Regex.Match(pnpId, @"DEV_[0-9A-Fa-f]{4}", RegexOptions.IgnoreCase);
            Match mSub = Regex.Match(pnpId, @"SUBSYS_[0-9A-Fa-f]{8}", RegexOptions.IgnoreCase);
            if (mVen.Success) rep.VendorId = mVen.Value.ToUpperInvariant();
            if (mDev.Success) rep.DeviceId = mDev.Value.ToUpperInvariant();
            if (mSub.Success) rep.SubsysId = mSub.Value.ToUpperInvariant();
        }

        private static string ClassifyGpuFamily(string vendor, string name, bool isBasic)
        {
            if (isBasic)
            {
                if (vendor == "NVIDIA") return "NVIDIA (Sem Driver Instalado)";
                if (vendor == "AMD") return "AMD Radeon (Sem Driver Instalado)";
                if (vendor == "Intel") return "Intel Graphics (Sem Driver Instalado)";
                return "Adaptador Básico Microsoft";
            }
            string u = (name ?? "").ToUpperInvariant();
            if (vendor == "NVIDIA")
            {
                if (Regex.IsMatch(u, @"\b50[56789]0\b") || u.Contains("RTX 50")) return "NVIDIA Blackwell (RTX 50)";
                if (Regex.IsMatch(u, @"\b40[56789]0\b") || u.Contains("RTX 40")) return "NVIDIA Ada Lovelace (RTX 40)";
                if (Regex.IsMatch(u, @"\b30[56789]0\b") || u.Contains("RTX 30")) return "NVIDIA Ampere (RTX 30)";
                if (Regex.IsMatch(u, @"\b20[678]0\b") || u.Contains("RTX 20")) return "NVIDIA Turing (RTX 20)";
                if (Regex.IsMatch(u, @"\b16[356]0\b") || u.Contains("GTX 16")) return "NVIDIA Turing (GTX 16)";
                if (Regex.IsMatch(u, @"\b10[35678]0\b") || u.Contains("GTX 10")) return "NVIDIA Pascal (GTX 10)";
                if (Regex.IsMatch(u, @"\b9[5678]0\b") || u.Contains("MX")) return "NVIDIA Maxwell / MX";
                if (u.Contains("QUADRO") || u.Contains("RTX A") || u.Contains("RTX PRO")) return "NVIDIA Workstation / RTX Pro";
                if (u.Contains("TITAN")) return "NVIDIA TITAN";
                return "NVIDIA GeForce";
            }
            if (vendor == "AMD")
            {
                if (Regex.IsMatch(u, @"RX\s*90\d0")) return "AMD RDNA 4 (RX 9000)";
                if (Regex.IsMatch(u, @"RX\s*7\d00")) return "AMD RDNA 3 (RX 7000)";
                if (Regex.IsMatch(u, @"RX\s*6\d00")) return "AMD RDNA 2 (RX 6000)";
                if (Regex.IsMatch(u, @"RX\s*5\d00")) return "AMD RDNA 1 (RX 5000)";
                if (Regex.IsMatch(u, @"RX\s*[45]\d0")) return "AMD Polaris (RX 400/500)";
                if (u.Contains("VEGA") || u.Contains("VII")) return "AMD Vega";
                if (u.Contains("RADEON(TM) GRAPHICS") || u == "AMD RADEON GRAPHICS") return "AMD Radeon Integrada (APU)";
                return "AMD Radeon";
            }
            if (vendor == "Intel")
            {
                if (Regex.IsMatch(u, @"ARC\s*B\d")) return "Intel Arc Battlemage (B-Series)";
                if (u.Contains("ARC")) return "Intel Arc Alchemist";
                if (u.Contains("IRIS")) return "Intel Iris Xe Graphics";
                if (u.Contains("UHD")) return "Intel UHD Graphics";
                if (u.Contains("HD GRAPHICS")) return "Intel HD Graphics";
                return "Intel Graphics";
            }
            return "Adaptador de Vídeo";
        }

        private static string ReadAmdAdrenalinVersion()
        {
            try
            {
                string cls = FindGpuClassRegPath("AMD");
                if (string.IsNullOrEmpty(cls)) cls = FindGpuClassRegPath("RADEON");
                if (!string.IsNullOrEmpty(cls))
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(cls))
                    {
                        if (k != null)
                        {
                            object v = k.GetValue("RadeonSoftwareVersion");
                            if (v != null && !string.IsNullOrWhiteSpace(v.ToString()))
                                return v.ToString().Trim();
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        public static DriverScanProgress GetScanProgress()
        {
            lock (_scanLock)
            {
                return new DriverScanProgress
                {
                    Active = _scanProgress.Active,
                    Percent = _scanProgress.Percent,
                    StageText = _scanProgress.StageText,
                    CurrentTarget = _scanProgress.CurrentTarget,
                    ScannedCount = _scanProgress.ScannedCount,
                    TotalCount = _scanProgress.TotalCount,
                    FoundCount = _scanProgress.FoundCount
                };
            }
        }

        private static void UpdateScanProgress(bool active, int pct, string stage, string target, int scanned, int total, int found)
        {
            lock (_scanLock)
            {
                _scanProgress.Active = active;
                _scanProgress.Percent = Math.Max(0, Math.Min(100, pct));
                _scanProgress.StageText = stage ?? "";
                _scanProgress.CurrentTarget = target ?? "";
                _scanProgress.ScannedCount = scanned;
                _scanProgress.TotalCount = total;
                _scanProgress.FoundCount = found;
            }
        }

        public static ActionResult CheckOnlineUpdates(HardwareProfile hw, string preferredGpuPnpId = "", bool gpuOnly = false)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            if (!string.IsNullOrWhiteSpace(preferredGpuPnpId))
                _selectedGpuPnpId = preferredGpuPnpId.Trim();

            try
            {
                UpdateScanProgress(true, 5, "Identificando placa de vídeo instalada no PC...", "", 0, 1, 0);

                List<GpuInfo> freshGpus = HardwareScanner.ScanGpusFresh();
                GpuInfo chosenGpu = PickGpu(freshGpus, _selectedGpuPnpId, hw);
                GpuDriverReport gpu = InspectGpuDriverFromInfo(chosenGpu, hw);
                gpu.OnlineChecked = true;

                bool isLaptop = (hw != null && hw.IsLaptop) || string.Equals(gpu.FormFactor, "Notebook", StringComparison.OrdinalIgnoreCase);
                bool isWin11 = hw != null && hw.Os != null && hw.Os.IsWindows11;

                // 1. Official GPU vendor / WHQL online check
                UpdateScanProgress(true, 18, "Consultando driver oficial mais recente para " + gpu.GpuName + "...", gpu.GpuName, 0, 1, 0);

                if (gpu.Vendor == "NVIDIA" && !gpu.IsBasicDriver)
                {
                    bool nvOk = QueryOfficialNvidiaDriver(gpu, isLaptop, isWin11);
                    if (!nvOk && !string.IsNullOrEmpty(gpu.ShortHardwareId))
                    {
                        QueryCatalogForGpuDriver(gpu, hw);
                    }
                }
                else
                {
                    // AMD, Intel, NVIDIA Basic Display Adapter, or Other -> real WHQL lookup via exact PCI VEN/DEV/SUBSYS!
                    QueryCatalogForGpuDriver(gpu, hw);
                }

                _lastOnlineGpu = gpu;
                int gpuFound = gpu.UpdateAvailable ? 1 : 0;

                if (!gpuOnly)
                {
                    // 2. Direct Microsoft Update Catalog WHQL lookup for system devices (works even with WU disabled on ggOS!)
                    UpdateScanProgress(true, 30, "Buscando drivers WHQL para Rede, Áudio, Chipset, NVMe e USB...", "", 0, 1, gpuFound);
                    ScanCatalogUpdatesForSystem(hw, gpuFound);

                    // 3. Official Windows Update COM session (only when not blocked/disabled)
                    if (!IsWindowsUpdateDriverSearchBlocked())
                    {
                        UpdateScanProgress(true, 90, "Verificando fila do Windows Update...", "Windows Update", _lastCatalogUpdates.Count, Math.Max(1, _lastCatalogUpdates.Count), gpuFound + _lastCatalogUpdates.Count);
                        SearchWindowsUpdateDrivers();
                    }
                    else
                    {
                        _lastWuDrivers = new List<PendingDriverUpdateItem>();
                        _lastWuStatus = _lastCatalogUpdates.Count > 0
                            ? string.Format("{0} driver(s) WHQL mais recentes encontrados direto no Catálogo Oficial Microsoft (funciona mesmo sem Windows Update!).", _lastCatalogUpdates.Count)
                            : "Consulta concluída direto no Catálogo Oficial Microsoft (Windows Update desativado/protegido neste PC). Todos os drivers principais estão em dia — ou clique em 'Buscar / Instalar' em qualquer item da tabela.";
                    }
                }

                int totalUpdates = _lastCatalogUpdates.Count + _lastWuDrivers.Count + (gpu.UpdateAvailable ? 1 : 0);
                UpdateScanProgress(false, 100, "Busca concluída!", gpu.GpuName, 1, 1, totalUpdates);

                AuditLogger.Log("DRIVERS_SCAN", gpu.GpuName,
                    string.Format("Model={0} | GPU={1} -> Latest={2} ({3}) | Catalog={4} | WU={5}",
                        gpu.MatchedModelName ?? gpu.GpuName, gpu.FriendlyVersion, gpu.LatestVersion, gpu.LatestSource, _lastCatalogUpdates.Count, _lastWuDrivers.Count), true);

                string msg;
                if (gpuOnly)
                {
                    msg = gpu.UpdateAvailable
                        ? string.Format("Novo driver {0} encontrado para {1}!", gpu.LatestVersion, gpu.GpuName)
                        : string.Format("Verificação da GPU ({0}) concluída: {1}", gpu.GpuName, gpu.OnlineStatusMessage);
                }
                else
                {
                    msg = totalUpdates > 0
                        ? string.Format("Busca concluída! GPU {0} identificada e {1} atualização(ões) oficial(is) encontrada(s).", gpu.GpuName, totalUpdates)
                        : string.Format("Busca concluída! GPU {0} verificada e drivers principais em dia.", gpu.GpuName);
                }

                return ActionResult.Ok(msg, GetStatus(hw, _selectedGpuPnpId));
            }
            catch (Exception ex)
            {
                UpdateScanProgress(false, 0, "Erro na busca: " + ex.Message, "", 0, 0, 0);
                return ActionResult.Fail("Erro ao buscar atualizações online: " + ex.Message, GetStatus(hw, _selectedGpuPnpId));
            }
        }

        private static void EnsureNvidiaModelCatalogLoaded()
        {
            lock (_nvCacheLock)
            {
                if (_nvModelsCache != null && _nvModelsCache.Count > 0) return;
            }

            Dictionary<int, string> seriesMap = new Dictionary<int, string>();
            List<NvidiaModelEntry> models = new List<NvidiaModelEntry>();

            try
            {
                // 1. Load NVIDIA Product Series (TypeID=2) to distinguish Desktop vs Notebooks vs DataCenter
                string xmlSeries = DownloadStringFast("https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=2", 12000);
                if (!string.IsNullOrWhiteSpace(xmlSeries))
                {
                    XmlDocument doc2 = new XmlDocument();
                    doc2.LoadXml(xmlSeries);
                    XmlNodeList nodes2 = doc2.SelectNodes("//LookupValue");
                    if (nodes2 != null)
                    {
                        foreach (XmlNode n in nodes2)
                        {
                            string sName = n["Name"] != null ? n["Name"].InnerText.Trim() : "";
                            string sVal = n["Value"] != null ? n["Value"].InnerText.Trim() : "";
                            int id;
                            if (int.TryParse(sVal, out id) && !string.IsNullOrEmpty(sName))
                                seriesMap[id] = sName;
                        }
                    }
                }

                // 2. Load NVIDIA All GPU Models (TypeID=3) — ~1000 models with exact pfid & psid!
                string xmlModels = DownloadStringFast("https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3", 15000);
                if (!string.IsNullOrWhiteSpace(xmlModels))
                {
                    XmlDocument doc3 = new XmlDocument();
                    doc3.LoadXml(xmlModels);
                    XmlNodeList nodes3 = doc3.SelectNodes("//LookupValue");
                    if (nodes3 != null)
                    {
                        foreach (XmlNode n in nodes3)
                        {
                            string mName = n["Name"] != null ? n["Name"].InnerText.Trim() : "";
                            string mVal = n["Value"] != null ? n["Value"].InnerText.Trim() : "";
                            string mParent = (n.Attributes != null && n.Attributes["ParentID"] != null)
                                ? n.Attributes["ParentID"].Value.Trim()
                                : (n["ParentID"] != null ? n["ParentID"].InnerText.Trim() : "");
                            int pfid, psid;
                            if (!int.TryParse(mVal, out pfid) || !int.TryParse(mParent, out psid) || string.IsNullOrEmpty(mName))
                                continue;

                            string sName = seriesMap.ContainsKey(psid) ? seriesMap[psid] : "";
                            string sUp = sName.ToUpperInvariant();
                            string mUp = mName.ToUpperInvariant();

                            NvidiaModelEntry e = new NvidiaModelEntry();
                            e.Name = mName;
                            e.NormName = NormalizeGpuModelString(mName);
                            e.Pfid = pfid;
                            e.Psid = psid;
                            e.SeriesName = sName;
                            e.IsNotebookSeries = sUp.Contains("NOTEBOOK") || sUp.Contains("LAPTOP") || mUp.Contains("LAPTOP") || mUp.Contains("MOBILE") || mUp.Contains("MAX-Q");
                            e.IsGeForce = sUp.Contains("GEFORCE") || mUp.Contains("GEFORCE") || mUp.Contains("GTX ") || mUp.Contains("RTX ") || mUp.Contains("GT ") || mUp.Contains("MX");
                            e.IsWorkstation = sUp.Contains("QUADRO") || sUp.Contains("RTX PRO") || sUp.Contains("WORKSTATION") || mUp.Contains("QUADRO") || Regex.IsMatch(mUp, @"\bRTX\s*A\d+");
                            e.IsDataCenter = sUp.Contains("DATA CENTER") || sUp.Contains("TESLA") || sUp.Contains("GRID") || sUp.Contains("NVS") || mUp.Contains("TESLA") || mUp.Contains("H100") || mUp.Contains("A100") || mUp.Contains("L40");
                            models.Add(e);
                        }
                    }
                }
            }
            catch { }

            lock (_nvCacheLock)
            {
                if (models.Count > 0)
                {
                    _nvSeriesCache = seriesMap;
                    _nvModelsCache = models;
                }
            }
        }

        private static string NormalizeGpuModelString(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            string u = s.ToUpperInvariant();
            u = u.Replace("NVIDIA", " ");
            u = u.Replace("(TM)", " ").Replace("(R)", " ").Replace("™", " ").Replace("®", " ");
            u = Regex.Replace(u, @"\bWITH\s+MAX-Q\s+DESIGN\b", "MAX-Q");
            u = Regex.Replace(u, @"\b(12GB|16GB|24GB|32GB|8GB|6GB|4GB|3GB|2GB)\b", " ");
            u = Regex.Replace(u, @"[^A-Z0-9\-\s]", " ");
            u = Regex.Replace(u, @"\s+", " ").Trim();
            return u;
        }

        private static NvidiaModelEntry MatchNvidiaModel(string gpuName, bool isLaptop)
        {
            EnsureNvidiaModelCatalogLoaded();
            List<NvidiaModelEntry> list;
            lock (_nvCacheLock) { list = _nvModelsCache; }
            if (list == null || list.Count == 0) return null;

            string normTarget = NormalizeGpuModelString(gpuName);
            string rawUp = (gpuName ?? "").ToUpperInvariant();
            bool targetIsLaptop = isLaptop || rawUp.Contains("LAPTOP") || rawUp.Contains("MOBILE") || rawUp.Contains("MAX-Q");
            bool targetIsWorkstation = rawUp.Contains("QUADRO") || rawUp.Contains("RTX A") || rawUp.Contains("RTX PRO");
            bool targetIsTitan = rawUp.Contains("TITAN");
            bool targetHasTi = Regex.IsMatch(normTarget, @"\bTI\b");
            bool targetHasSuper = Regex.IsMatch(normTarget, @"\bSUPER\b");
            bool targetHasD = Regex.IsMatch(normTarget, @"\bD\b");
            bool targetHasMaxQ = normTarget.Contains("MAX-Q");

            // Extract main numeric model token e.g. "3060", "4070", "5090", "1650", "1080", "750"
            Match numMatch = Regex.Match(normTarget, @"\b(\d{3,4})\b");
            string modelNum = numMatch.Success ? numMatch.Groups[1].Value : "";
            string[] targetTokens = normTarget.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            NvidiaModelEntry best = null;
            int bestScore = int.MinValue;

            foreach (NvidiaModelEntry e in list)
            {
                if (e.IsDataCenter && !rawUp.Contains("TESLA") && !rawUp.Contains("A100") && !rawUp.Contains("H100"))
                    continue;

                int score = 0;

                // Exact normalized string match
                if (e.NormName == normTarget) score += 1200;
                else if (e.NormName == normTarget + " LAPTOP GPU" && targetIsLaptop) score += 1100;
                else if (e.NormName + " LAPTOP GPU" == normTarget) score += 900;

                // Model number check (critical!)
                if (!string.IsNullOrEmpty(modelNum))
                {
                    if (Regex.IsMatch(e.NormName, @"\b" + modelNum + @"\b")) score += 500;
                    else continue; // If GPU has a clear model number like 3060, never match a different number!
                }

                // Suffix parity (Ti, SUPER, D, Max-Q)
                bool candTi = Regex.IsMatch(e.NormName, @"\bTI\b");
                bool candSuper = Regex.IsMatch(e.NormName, @"\bSUPER\b");
                bool candD = Regex.IsMatch(e.NormName, @"\bD\b");
                bool candMaxQ = e.NormName.Contains("MAX-Q");

                if (targetHasTi == candTi) score += 220; else score -= 350;
                if (targetHasSuper == candSuper) score += 220; else score -= 350;
                if (targetHasD == candD) score += 80; else score -= 200;
                if (targetHasMaxQ == candMaxQ) score += 60; else score -= 80;

                // Desktop vs Notebook form factor
                if (targetIsLaptop == e.IsNotebookSeries) score += 260;
                else score -= 260;

                // GeForce vs Workstation vs TITAN parity
                if (targetIsWorkstation)
                {
                    if (e.IsWorkstation) score += 250; else score -= 200;
                }
                else if (targetIsTitan)
                {
                    if (e.NormName.Contains("TITAN")) score += 250; else score -= 200;
                }
                else
                {
                    if (e.IsGeForce && !e.IsWorkstation) score += 250;
                    else if (e.IsWorkstation) score -= 250;
                }

                // Token overlap
                foreach (string tok in targetTokens)
                {
                    if (tok.Length <= 1) continue;
                    if (e.NormName.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) score += 35;
                }

                // Prefer shorter cleaner match on ties (avoid weird OEM/variant suffixes)
                score -= Math.Abs(e.NormName.Length - normTarget.Length);

                if (score > bestScore)
                {
                    bestScore = score;
                    best = e;
                }
            }

            return bestScore >= 400 ? best : null;
        }

        private static bool QueryOfficialNvidiaDriver(GpuDriverReport gpu, bool isLaptop, bool isWin11)
        {
            try
            {
                int osId = isWin11 ? 135 : 57; // 135 = Windows 11, 57 = Windows 10 64-bit
                NvidiaModelEntry matched = MatchNvidiaModel(gpu.GpuName, isLaptop);

                List<string> urls = new List<string>();
                if (matched != null)
                {
                    gpu.MatchedModelName = matched.Name + (!string.IsNullOrEmpty(matched.SeriesName) ? " (" + matched.SeriesName + ")" : "");
                    // 1. Exact matched model, PT-BR, Game Ready WHQL DCH
                    urls.Add(string.Format("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID={2}&languageCode=1046&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1", matched.Psid, matched.Pfid, osId));
                    // 2. Exact matched model, EN-US, Game Ready WHQL DCH
                    urls.Add(string.Format("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID={2}&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1", matched.Psid, matched.Pfid, osId));
                    // 3. Exact matched model, Win10 fallback / non-DCH fallback (for older GTX 700/600/900)
                    urls.Add(string.Format("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID=57&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1", matched.Psid, matched.Pfid));
                    urls.Add(string.Format("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID=57&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=0&upCRD=0&numberOfResults=1", matched.Psid, matched.Pfid));
                }
                else
                {
                    // Fallback to modern unified GeForce Game Ready branch (RTX 3060 Desktop / Laptop)
                    int fbPsid = isLaptop ? 123 : 120;
                    int fbPfid = isLaptop ? 940 : 942;
                    gpu.MatchedModelName = gpu.GpuName + " (Branch GeForce Unificado)";
                    urls.Add(string.Format("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID={2}&languageCode=1046&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1", fbPsid, fbPfid, osId));
                    urls.Add(string.Format("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID=57&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1", fbPsid, fbPfid));
                }

                bool isGeForceGpu = (gpu.GpuName ?? "").IndexOf("Tesla", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    (gpu.GpuName ?? "").IndexOf("Data Center", StringComparison.OrdinalIgnoreCase) < 0;

                foreach (string u in urls)
                {
                    try
                    {
                        string json = DownloadStringFast(u, 12000);
                        if (string.IsNullOrWhiteSpace(json)) continue;

                        Dictionary<string, object> root = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                        if (root == null || !root.ContainsKey("IDS")) continue;
                        System.Collections.ArrayList ids = root["IDS"] as System.Collections.ArrayList;
                        if (ids == null || ids.Count == 0) continue;
                        Dictionary<string, object> first = ids[0] as Dictionary<string, object>;
                        if (first == null || !first.ContainsKey("downloadInfo")) continue;
                        Dictionary<string, object> info = first["downloadInfo"] as Dictionary<string, object>;
                        if (info == null) continue;

                        string ver = GetDictStr(info, "Version");
                        string drvName = UnescapeUrlSafe(GetDictStr(info, "Name"));
                        string dt = UnescapeUrlSafe(GetDictStr(info, "ReleaseDateTime"));
                        string dlUrl = GetDictStr(info, "DownloadURL");
                        string fileSize = GetDictStr(info, "DownloadURLFileSize");
                        string detailsUrl = GetDictStr(info, "DetailsURL");
                        string notesHtml = UnescapeUrlSafe(GetDictStr(info, "ReleaseNotes"));

                        if (string.IsNullOrEmpty(ver) || string.IsNullOrEmpty(dlUrl)) continue;
                        // Safety guard: never offer a Tesla / Data Center driver to a GeForce gaming GPU!
                        if (isGeForceGpu && (drvName.IndexOf("Data Center", StringComparison.OrdinalIgnoreCase) >= 0 || dlUrl.IndexOf("/tesla/", StringComparison.OrdinalIgnoreCase) >= 0))
                            continue;

                        gpu.LatestVersion = ver;
                        gpu.LatestDriverName = !string.IsNullOrEmpty(drvName) ? drvName : "NVIDIA GeForce Game Ready WHQL";
                        gpu.LatestReleaseDate = dt;
                        gpu.LatestFileSize = fileSize;
                        gpu.LatestDownloadUrl = dlUrl;
                        gpu.LatestDetailsUrl = detailsUrl;
                        gpu.LatestSource = "NVIDIA Oficial (WHQL DCH)";
                        gpu.LatestReleaseSummary = ExtractShortNotes(notesHtml);
                        gpu.UpdateAvailable = IsNewerVersion(gpu.FriendlyVersion, ver);

                        gpu.OnlineStatusMessage = gpu.UpdateAvailable
                            ? string.Format("Nova versão oficial {0} ({1}) encontrada para {2}! Lançada em {3}{4}. Sua versão atual é {5}.",
                                ver, gpu.LatestDriverName, gpu.GpuName, dt, string.IsNullOrEmpty(fileSize) ? "" : " • " + fileSize, gpu.FriendlyVersion)
                            : string.Format("Sua {0} já está atualizada na versão oficial NVIDIA WHQL mais recente ({1} — {2})!", gpu.GpuName, ver, dt);
                        return true;
                    }
                    catch { }
                }

                gpu.OnlineStatusMessage = "Não foi possível consultar o servidor oficial NVIDIA no momento (verifique sua conexão).";
                return false;
            }
            catch (Exception ex)
            {
                gpu.OnlineStatusMessage = "Erro ao consultar servidor NVIDIA: " + ex.Message;
                return false;
            }
        }

        private static void QueryCatalogForGpuDriver(GpuDriverReport gpu, HardwareProfile hw)
        {
            try
            {
                if (!string.IsNullOrEmpty(gpu.ShortHardwareId))
                {
                    List<CatalogDriverItem> cands = SearchCatalogForDevice(
                        gpu.ShortHardwareId,
                        gpu.GpuName,
                        gpu.RawDriverVersion,
                        gpu.IsBasicDriver ? "Microsoft" : gpu.Vendor,
                        hw,
                        gpu.FullHardwareId,
                        gpu.DriverDate);

                    // Prefer Display / Graphics packages over auxiliary audio/USB packages
                    CatalogDriverItem best = cands
                        .Where(c => c.Title.IndexOf("Audio", StringComparison.OrdinalIgnoreCase) < 0)
                        .OrderByDescending(c => c.IsNewer)
                        .ThenByDescending(c => ParseDateSafe(c.Date))
                        .FirstOrDefault() ?? cands.FirstOrDefault();

                    if (best != null)
                    {
                        string friendlyLatest = gpu.Vendor == "NVIDIA"
                            ? DecodeFriendlyGpuVersion("NVIDIA", best.Version)
                            : best.Version;

                        gpu.MatchedModelName = best.Title;
                        gpu.LatestVersion = friendlyLatest;
                        gpu.LatestDriverName = best.Title;
                        gpu.LatestReleaseDate = best.Date;
                        gpu.LatestFileSize = best.SizeText;
                        gpu.LatestCatalogUpdateId = best.UpdateId;
                        gpu.LatestDownloadUrl = gpu.OfficialPortalUrl;
                        gpu.LatestSource = "Catálogo Microsoft WHQL (" + gpu.Vendor + ")";
                        gpu.UpdateAvailable = gpu.IsBasicDriver || best.IsNewer;

                        if (gpu.IsBasicDriver)
                        {
                            gpu.OnlineStatusMessage = string.Format(
                                "Placa {0} detectada via PCI ({1}) sem driver oficial! Encontramos o pacote WHQL v{2} ({3} • {4}) pronto para instalar com 1 clique.",
                                gpu.Vendor, gpu.ShortHardwareId, friendlyLatest, best.Date, best.SizeText);
                        }
                        else if (gpu.UpdateAvailable)
                        {
                            gpu.OnlineStatusMessage = string.Format(
                                "Driver WHQL mais recente encontrado para {0}: v{1} ({2} • {3})! Clique em 'Baixar & Instalar WHQL' para instalar direto pelo painel ou abra o portal oficial {4}.",
                                gpu.GpuName, friendlyLatest, best.Date, best.SizeText, gpu.Vendor);
                        }
                        else
                        {
                            gpu.OnlineStatusMessage = string.Format(
                                "Sua {0} está em dia com o Catálogo Microsoft WHQL (último WHQL: v{1} de {2}). Você também pode verificar lançamentos opcionais no portal oficial {3}.",
                                gpu.GpuName, friendlyLatest, best.Date, gpu.Vendor);
                        }
                        return;
                    }
                }

                // Fallback if catalog returned nothing
                gpu.LatestVersion = "Consultar Portal " + gpu.Vendor;
                gpu.LatestDownloadUrl = gpu.OfficialPortalUrl;
                gpu.LatestSource = "Portal Oficial " + gpu.Vendor;
                gpu.UpdateAvailable = gpu.IsBasicDriver || gpu.DriverAgeDays > 90;
                gpu.OnlineStatusMessage = gpu.IsBasicDriver
                    ? string.Format("Driver básico detectado ({0}). Clique em 'Portal Oficial' para baixar o instalador {1}.", gpu.ShortHardwareId, gpu.Vendor)
                    : string.Format("Driver {0} instalado: {1} ({2}, {3} dias). Nenhum pacote mais novo apareceu no Catálogo Microsoft WHQL; confira lançamentos opcionais no portal oficial {0}.",
                        gpu.Vendor, gpu.FriendlyVersion, gpu.DriverDate, gpu.DriverAgeDays);
            }
            catch (Exception ex)
            {
                gpu.LatestVersion = "Erro na consulta";
                gpu.LatestDownloadUrl = gpu.OfficialPortalUrl;
                gpu.OnlineStatusMessage = "Erro ao consultar Catálogo WHQL para a GPU: " + ex.Message;
            }
        }

        private static string GetDictStr(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return "";
            return dict[key].ToString().Trim();
        }

        private static string UnescapeUrlSafe(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Uri.UnescapeDataString(s); }
            catch { return s; }
        }

        private static string ExtractShortNotes(string html)
        {
            if (string.IsNullOrWhiteSpace(html)) return "";
            string clean = CleanHtmlText(html);
            if (clean.Length > 210) clean = clean.Substring(0, 207).TrimEnd() + "...";
            return clean;
        }

        private static string DownloadStringFast(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream st = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
            {
                return sr.ReadToEnd();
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
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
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
                if (found.Count > 0 && _lastCatalogUpdates.Count > 0)
                    _lastWuStatus = string.Format("{0} driver(s) no Catálogo WHQL e {1} no Windows Update prontos para instalar!", _lastCatalogUpdates.Count, found.Count);
                else if (found.Count > 0)
                    _lastWuStatus = string.Format("{0} driver(s) WHQL mais recentes encontrados via Windows Update!", found.Count);
                else if (_lastCatalogUpdates.Count > 0)
                    _lastWuStatus = string.Format("{0} driver(s) WHQL mais recentes encontrados no Catálogo Oficial Microsoft!", _lastCatalogUpdates.Count);
                else
                    _lastWuStatus = "Nenhum driver pendente no Catálogo WHQL nem no Windows Update (Chipset, Rede, Áudio e Sistema em dia).";
            }
            catch
            {
                _lastWuDrivers = new List<PendingDriverUpdateItem>();
                _lastWuStatus = _lastCatalogUpdates.Count > 0
                    ? string.Format("{0} driver(s) WHQL encontrados no Catálogo Oficial Microsoft (Windows Update pausado).", _lastCatalogUpdates.Count)
                    : "Serviço Windows Update indisponível ou pausado nesta máquina.";
            }
        }

        // === LIVE PROGRESS HELPERS ===

        private static void InitProgress(string mode, string itemName, int totalItems, string initialStatus, bool canCancel)
        {
            _cancelRequested = false;
            lock (_dlLock)
            {
                _dlProgress = new DriverDownloadProgress
                {
                    Active = true,
                    Completed = false,
                    Failed = false,
                    Cancelled = false,
                    Mode = mode,
                    Stage = "preparing",
                    StageLabel = "Preparando...",
                    Percent = 1,
                    DownloadPercent = 0,
                    InstallPercent = 0,
                    HasKnownTotalSize = false,
                    DownloadedMb = 0,
                    TotalMb = 0,
                    SpeedMbPerSec = 0,
                    EtaSeconds = 0,
                    CurrentItemName = itemName ?? "Driver",
                    CurrentItemIndex = 1,
                    TotalItems = Math.Max(1, totalItems),
                    FilePath = "",
                    StatusText = initialStatus ?? "Preparando...",
                    CanCancel = canCancel,
                    CanLaunchFile = false,
                    StepLogs = new List<string>()
                };
            }
        }

        private static void AppendStepLog(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (_dlLock)
            {
                if (_dlProgress.StepLogs == null) _dlProgress.StepLogs = new List<string>();
                _dlProgress.StepLogs.Add(DateTime.Now.ToString("HH:mm:ss") + " • " + line.Trim());
                if (_dlProgress.StepLogs.Count > 16)
                    _dlProgress.StepLogs.RemoveAt(0);
            }
        }

        public static ActionResult CancelCurrentDownload()
        {
            lock (_dlLock)
            {
                if (!_dlProgress.Active)
                    return ActionResult.Fail("Nenhum download ativo para cancelar.");
                if (!_dlProgress.CanCancel)
                    return ActionResult.Fail("A instalação já está em execução e não pode ser interrompida com segurança.");
                _cancelRequested = true;
                _dlProgress.StatusText = "Cancelando download...";
                _dlProgress.StageLabel = "Cancelando...";
            }
            return ActionResult.Ok("Cancelamento solicitado.");
        }

        public static ActionResult ClearDownloadProgress()
        {
            lock (_dlLock)
            {
                if (_dlProgress.Active)
                    return ActionResult.Fail("Aguarde a conclusão ou cancele a operação em andamento.");
                _dlProgress = new DriverDownloadProgress { Stage = "idle", StageLabel = "" };
            }
            return ActionResult.Ok("Painel de progresso limpo.");
        }

        public static ActionResult OpenDownloadedFileOrFolder(bool launchFile)
        {
            string path;
            lock (_dlLock) { path = _dlProgress.FilePath; }
            if (string.IsNullOrWhiteSpace(path))
                return ActionResult.Fail("Nenhum arquivo baixado encontrado.");

            try
            {
                if (launchFile && File.Exists(path))
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    return ActionResult.Ok("Instalador iniciado: " + Path.GetFileName(path));
                }
                if (File.Exists(path))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                    return ActionResult.Ok("Pasta do driver aberta no Explorer.");
                }
                if (Directory.Exists(path))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
                    return ActionResult.Ok("Pasta de extração aberta no Explorer.");
                }
                return ActionResult.Fail("Caminho não existe mais: " + path);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao abrir arquivo/pasta: " + ex.Message);
            }
        }

        // High-reliability streaming downloader with real-time %, MB/s, ETA and cancellation
        private static void DownloadFileWithProgress(string url, string targetPath, Action<int, bool, double, double, double, int> onProgress)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            string partPath = targetPath + ".part";
            if (File.Exists(partPath)) { try { File.Delete(partPath); } catch { } }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
            req.AllowAutoRedirect = true;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            {
                long totalBytes = resp.ContentLength;
                bool hasKnownTotal = totalBytes > 0;
                double totalMb = hasKnownTotal ? Math.Round(totalBytes / (1024.0 * 1024.0), 1) : 0;

                using (Stream inStream = resp.GetResponseStream())
                using (FileStream outStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                {
                    byte[] buffer = new byte[65536];
                    long received = 0;
                    Stopwatch sw = Stopwatch.StartNew();
                    long lastEmitMs = -1000;
                    long lastSpeedSampleMs = 0;
                    long lastSpeedSampleBytes = 0;
                    double smoothedSpeed = 0;

                    int read;
                    while ((read = inStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (_cancelRequested)
                        {
                            outStream.Close();
                            try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
                            throw new OperationCanceledException("Download cancelado pelo usuário.");
                        }

                        outStream.Write(buffer, 0, read);
                        received += read;

                        long nowMs = sw.ElapsedMilliseconds;
                        if (nowMs - lastEmitMs >= 150 || (hasKnownTotal && received >= totalBytes))
                        {
                            double dtSec = (nowMs - lastSpeedSampleMs) / 1000.0;
                            if (dtSec >= 0.45)
                            {
                                double instSpeed = ((received - lastSpeedSampleBytes) / (1024.0 * 1024.0)) / dtSec;
                                smoothedSpeed = smoothedSpeed <= 0.01 ? instSpeed : (smoothedSpeed * 0.65 + instSpeed * 0.35);
                                lastSpeedSampleMs = nowMs;
                                lastSpeedSampleBytes = received;
                            }
                            else if (smoothedSpeed <= 0.01 && nowMs > 50)
                            {
                                smoothedSpeed = (received / (1024.0 * 1024.0)) / (nowMs / 1000.0);
                            }

                            double dlMb = Math.Round(received / (1024.0 * 1024.0), 1);
                            int pct = hasKnownTotal
                                ? Math.Min(100, (int)Math.Floor((received * 100.0) / totalBytes))
                                : 0;

                            int etaSec = 0;
                            if (hasKnownTotal && smoothedSpeed > 0.05 && received < totalBytes)
                            {
                                double remMb = (totalBytes - received) / (1024.0 * 1024.0);
                                etaSec = Math.Max(1, (int)Math.Round(remMb / smoothedSpeed));
                            }

                            if (onProgress != null)
                                onProgress(pct, hasKnownTotal, dlMb, totalMb, Math.Round(smoothedSpeed, 1), etaSec);

                            lastEmitMs = nowMs;
                        }
                    }

                    // Final 100% emit
                    double finalMb = Math.Round(received / (1024.0 * 1024.0), 1);
                    if (onProgress != null)
                        onProgress(100, true, finalMb, hasKnownTotal ? totalMb : finalMb, Math.Round(smoothedSpeed, 1), 0);
                }
            }

            if (File.Exists(targetPath)) { try { File.Delete(targetPath); } catch { } }
            File.Move(partPath, targetPath);
        }

        // Async Windows Update driver installer with real-time Download % and Install %
        public static ActionResult InstallWindowsUpdateDrivers()
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                return ActionResult.Fail("Instalar drivers via Windows Update exige Modo Administrador.");

            lock (_dlLock)
            {
                if (_dlProgress.Active)
                    return ActionResult.Fail("Já existe um download/instalação de driver em andamento (" + _dlProgress.Percent + "%).");
            }

            InitProgress("windows_update", "Drivers Windows Update WHQL", Math.Max(1, _lastWuDrivers.Count), "Consultando fila de drivers do Windows Update...", false);
            AppendStepLog("Iniciando atualização WHQL via Windows Update...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string ps = @"
$ErrorActionPreference = 'Stop'
$session = New-Object -ComObject Microsoft.Update.Session
$searcher = $session.CreateUpdateSearcher()
Write-Output 'GG_PROG|PREP|0|0|5|Consultando Windows Update...'
$res = $searcher.Search(""IsInstalled=0 and Type='Driver' and IsHidden=0"")
$tot = $res.Updates.Count
if ($tot -eq 0) { Write-Output 'GG_DONE|NONE|0|false'; exit 0 }
$downloaded = New-Object -ComObject Microsoft.Update.UpdateColl
$i = 0
foreach ($u in $res.Updates) {
  $i++
  $pct = [int][math]::Round(($i * 100.0) / $tot)
  Write-Output (""GG_PROG|DL|"" + $i + ""|"" + $tot + ""|"" + [math]::Max(5, $pct - [int](50/$tot)) + ""|"" + $u.Title)
  $one = New-Object -ComObject Microsoft.Update.UpdateColl
  [void]$one.Add($u)
  $dl = $session.CreateUpdateDownloader()
  $dl.Updates = $one
  [void]$dl.Download()
  if ($u.IsDownloaded) {
    if (-not $u.EulaAccepted) { $u.AcceptEula() }
    [void]$downloaded.Add($u)
  }
  Write-Output (""GG_PROG|DL|"" + $i + ""|"" + $tot + ""|"" + $pct + ""|"" + $u.Title)
}
if ($downloaded.Count -eq 0) { Write-Output 'GG_FAIL|Nenhum pacote baixado pelo Windows Update.'; exit 1 }
$j = 0
$instTot = $downloaded.Count
$anyReboot = $false
$okCnt = 0
foreach ($u in $downloaded) {
  $j++
  $pct = [int][math]::Round(($j * 100.0) / $instTot)
  Write-Output (""GG_PROG|INST|"" + $j + ""|"" + $instTot + ""|"" + [math]::Max(10, $pct - [int](50/$instTot)) + ""|"" + $u.Title)
  $one = New-Object -ComObject Microsoft.Update.UpdateColl
  [void]$one.Add($u)
  $inst = $session.CreateUpdateInstaller()
  $inst.Updates = $one
  $ir = $inst.Install()
  if ($ir.ResultCode -eq 2 -or $ir.ResultCode -eq 3) { $okCnt++ }
  if ($ir.RebootRequired) { $anyReboot = $true }
  Write-Output (""GG_PROG|INST|"" + $j + ""|"" + $instTot + ""|"" + $pct + ""|"" + $u.Title)
}
Write-Output (""GG_DONE|OK|"" + $okCnt + ""|"" + $anyReboot.ToString().ToLower())
";
                    string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
                    ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded);
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;

                    bool doneOk = false;
                    bool noneFound = false;
                    bool rebootReq = false;
                    int okCount = 0;
                    string failReason = "";

                    using (Process p = Process.Start(psi))
                    {
                        p.OutputDataReceived += (s, e) =>
                        {
                            if (string.IsNullOrWhiteSpace(e.Data)) return;
                            string line = e.Data.Trim();
                            if (line.StartsWith("GG_PROG|"))
                            {
                                string[] parts = line.Split('|');
                                if (parts.Length >= 6)
                                {
                                    string phase = parts[1];
                                    int idx = 1, tot = 1, pct = 0;
                                    int.TryParse(parts[2], out idx);
                                    int.TryParse(parts[3], out tot);
                                    int.TryParse(parts[4], out pct);
                                    string title = parts[5];

                                    lock (_dlLock)
                                    {
                                        _dlProgress.CurrentItemIndex = Math.Max(1, idx);
                                        _dlProgress.TotalItems = Math.Max(1, tot);
                                        _dlProgress.CurrentItemName = title;
                                        if (phase == "DL")
                                        {
                                            _dlProgress.Stage = "downloading";
                                            _dlProgress.StageLabel = string.Format("Baixando via Windows Update ({0}/{1})", idx, tot);
                                            _dlProgress.DownloadPercent = pct;
                                            _dlProgress.InstallPercent = 0;
                                            _dlProgress.Percent = Math.Min(50, (int)Math.Round(pct * 0.50));
                                            _dlProgress.StatusText = string.Format("[{0}/{1}] Baixando {2} ({3}%)...", idx, tot, title, pct);
                                        }
                                        else if (phase == "INST")
                                        {
                                            _dlProgress.Stage = "installing";
                                            _dlProgress.StageLabel = string.Format("Instalando via Windows Update ({0}/{1})", idx, tot);
                                            _dlProgress.DownloadPercent = 100;
                                            _dlProgress.InstallPercent = pct;
                                            _dlProgress.Percent = 50 + (int)Math.Round(pct * 0.48);
                                            _dlProgress.StatusText = string.Format("[{0}/{1}] Instalando {2} ({3}%)...", idx, tot, title, pct);
                                        }
                                    }
                                }
                            }
                            else if (line.StartsWith("GG_DONE|"))
                            {
                                string[] parts = line.Split('|');
                                if (parts.Length >= 4)
                                {
                                    if (parts[1] == "NONE") noneFound = true;
                                    else if (parts[1] == "OK")
                                    {
                                        doneOk = true;
                                        int.TryParse(parts[2], out okCount);
                                        rebootReq = parts[3].Equals("true", StringComparison.OrdinalIgnoreCase);
                                    }
                                }
                            }
                            else if (line.StartsWith("GG_FAIL|"))
                            {
                                failReason = line.Substring(8);
                            }
                        };
                        p.BeginOutputReadLine();
                        string errOut = p.StandardError.ReadToEnd();
                        p.WaitForExit(300000);
                        if (!doneOk && !noneFound && string.IsNullOrEmpty(failReason) && !string.IsNullOrWhiteSpace(errOut))
                            failReason = errOut.Trim();
                    }

                    Program.InvalidateHardwareCache();

                    if (noneFound)
                    {
                        _lastWuDrivers = new List<PendingDriverUpdateItem>();
                        _lastWuStatus = "Todos os drivers do Windows Update já estão instalados.";
                        lock (_dlLock)
                        {
                            _dlProgress.Active = false;
                            _dlProgress.Completed = true;
                            _dlProgress.Stage = "completed";
                            _dlProgress.StageLabel = "Concluído";
                            _dlProgress.DownloadPercent = 100;
                            _dlProgress.InstallPercent = 100;
                            _dlProgress.Percent = 100;
                            _dlProgress.StatusText = "Nenhum driver pendente no Windows Update.";
                        }
                    }
                    else if (doneOk)
                    {
                        _lastWuDrivers = new List<PendingDriverUpdateItem>();
                        _lastWuStatus = "Drivers instalados com sucesso via Windows Update!";
                        if (rebootReq) Program.MarkRebootPending("Drivers Windows Update");
                        AuditLogger.Log("DRIVERS_WU", "Windows Update", "Instalados=" + okCount + " Reboot=" + rebootReq, true);
                        string msg = string.Format("{0} driver(s) WHQL baixados e instalados com sucesso via Windows Update!{1}", okCount, rebootReq ? " Reinicie o PC para concluir." : "");
                        AppendStepLog("✓ " + msg);
                        lock (_dlLock)
                        {
                            _dlProgress.Active = false;
                            _dlProgress.Completed = true;
                            _dlProgress.Stage = "completed";
                            _dlProgress.StageLabel = "Instalação Concluída";
                            _dlProgress.DownloadPercent = 100;
                            _dlProgress.InstallPercent = 100;
                            _dlProgress.Percent = 100;
                            _dlProgress.StatusText = msg;
                        }
                    }
                    else
                    {
                        string msg = "Falha ao instalar via Windows Update: " + (string.IsNullOrEmpty(failReason) ? "verifique se o serviço wuauserv está ativo." : failReason);
                        AuditLogger.Log("DRIVERS_WU", "Windows Update", msg, false);
                        AppendStepLog("✗ " + msg);
                        lock (_dlLock)
                        {
                            _dlProgress.Active = false;
                            _dlProgress.Failed = true;
                            _dlProgress.Stage = "failed";
                            _dlProgress.StageLabel = "Erro na Instalação";
                            _dlProgress.StatusText = msg;
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppendStepLog("✗ Erro: " + ex.Message);
                    lock (_dlLock)
                    {
                        _dlProgress.Active = false;
                        _dlProgress.Failed = true;
                        _dlProgress.Stage = "failed";
                        _dlProgress.StageLabel = "Erro";
                        _dlProgress.StatusText = "Erro no Windows Update: " + ex.Message;
                    }
                }
            });

            return ActionResult.Ok("Download e instalação via Windows Update iniciados! Acompanhe o progresso ao vivo.");
        }

        private static string GetDriversDownloadDir()
        {
            string dlDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"Downloads\gg_Drivers");
            if (!Directory.Exists(dlDir))
            {
                Directory.CreateDirectory(dlDir);
            }
            try
            {
                FileAttributes attrs = File.GetAttributes(dlDir);
                if ((attrs & FileAttributes.Hidden) == 0)
                    File.SetAttributes(dlDir, attrs | FileAttributes.Hidden);
            }
            catch { }
            return dlDir;
        }

        public static ActionResult StartGpuDriverDownload(string url, string version, bool autoLaunch)
        {
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return ActionResult.Fail("URL oficial de download inválida.");

            lock (_dlLock)
            {
                if (_dlProgress.Active)
                    return ActionResult.Fail("Já existe um download/instalação de driver em andamento (" + _dlProgress.Percent + "%).");
            }

            string dlDir = GetDriversDownloadDir();
            string fileName = Path.GetFileName(new Uri(url).AbsolutePath);
            if (string.IsNullOrEmpty(fileName) || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                fileName = "gg_GPU_Driver_" + (version ?? "Latest") + ".exe";
            string targetPath = Path.Combine(dlDir, fileName);

            string itemLabel = "Driver Oficial GPU v" + (string.IsNullOrEmpty(version) ? "Mais Recente" : version);
            InitProgress("gpu_exe", itemLabel, 1, "Conectando ao servidor oficial da GPU...", true);
            lock (_dlLock) { _dlProgress.FilePath = targetPath; }
            AppendStepLog("Conectando ao servidor oficial: " + fileName);

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    lock (_dlLock)
                    {
                        _dlProgress.Stage = "downloading";
                        _dlProgress.StageLabel = "Baixando Instalador Oficial da GPU";
                    }

                    DownloadFileWithProgress(url, targetPath, (pct, known, dlMb, totMb, speed, eta) =>
                    {
                        lock (_dlLock)
                        {
                            _dlProgress.DownloadPercent = pct;
                            _dlProgress.InstallPercent = 0;
                            _dlProgress.HasKnownTotalSize = known;
                            _dlProgress.DownloadedMb = dlMb;
                            _dlProgress.TotalMb = totMb;
                            _dlProgress.SpeedMbPerSec = speed;
                            _dlProgress.EtaSeconds = eta;
                            _dlProgress.Percent = autoLaunch ? (int)Math.Round(pct * 0.70) : pct;

                            string etaStr = eta > 0 ? (" • ~" + FormatEta(eta)) : "";
                            string spdStr = speed > 0.05 ? string.Format(" • {0:0.0} MB/s", speed) : "";
                            _dlProgress.StatusText = known
                                ? string.Format("Baixando {0}: {1:0.0} / {2:0.0} MB ({3}%){4}{5}", itemLabel, dlMb, totMb, pct, spdStr, etaStr)
                                : string.Format("Baixando {0}: {1:0.0} MB recebidos{2}...", itemLabel, dlMb, spdStr);
                        }
                    });

                    AppendStepLog("✓ Download 100% concluído: " + fileName);
                    AuditLogger.Log("DRIVER_DOWNLOAD", version ?? fileName, "Baixado em " + targetPath, true);

                    if (autoLaunch && File.Exists(targetPath))
                    {
                        lock (_dlLock)
                        {
                            _dlProgress.CanCancel = false;
                            _dlProgress.CanLaunchFile = true;
                            _dlProgress.Stage = "installing";
                            _dlProgress.StageLabel = "Instalando Driver Oficial da GPU";
                            _dlProgress.DownloadPercent = 100;
                            _dlProgress.InstallPercent = 12;
                            _dlProgress.Percent = 74;
                            _dlProgress.SpeedMbPerSec = 0;
                            _dlProgress.EtaSeconds = 0;
                            _dlProgress.StatusText = "Iniciando instalador oficial da GPU (" + fileName + ") — acompanhe a janela do fabricante...";
                        }
                        AppendStepLog("⟳ Executando instalador oficial da GPU...");

                        Process installerProc = null;
                        try
                        {
                            installerProc = Process.Start(new ProcessStartInfo(targetPath) { UseShellExecute = true });
                        }
                        catch (Exception launchEx)
                        {
                            AppendStepLog("! Não foi possível abrir automaticamente: " + launchEx.Message);
                        }

                        if (installerProc != null)
                        {
                            int instPct = 15;
                            Stopwatch instSw = Stopwatch.StartNew();
                            bool seenNvSetup = false;

                            // Monitor installer process (and NVIDIA extracted setup.exe) up to 15 minutes
                            while (instSw.Elapsed.TotalMinutes < 15)
                            {
                                bool mainRunning = false;
                                try { mainRunning = !installerProc.HasExited; } catch { }

                                bool nvSetupRunning = false;
                                try
                                {
                                    Process[] setups = Process.GetProcessesByName("setup");
                                    foreach (Process sp in setups)
                                    {
                                        try
                                        {
                                            string path = sp.MainModule != null ? sp.MainModule.FileName : "";
                                            if (path.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)
                                                nvSetupRunning = true;
                                        }
                                        catch { }
                                        finally { try { sp.Dispose(); } catch { } }
                                    }
                                }
                                catch { }

                                if (nvSetupRunning) seenNvSetup = true;
                                if (!mainRunning && !nvSetupRunning)
                                {
                                    // Brief grace wait right after SFX closes in case setup.exe is spawning
                                    if (!seenNvSetup && instSw.Elapsed.TotalSeconds < 12)
                                    {
                                        Thread.Sleep(1500);
                                        continue;
                                    }
                                    break;
                                }

                                if (instPct < 90) instPct += (instPct < 55 ? 3 : 1);
                                string phaseMsg = nvSetupRunning
                                    ? string.Format("Instalador NVIDIA em andamento ({0}s) — conclua na janela da NVIDIA...", (int)instSw.Elapsed.TotalSeconds)
                                    : string.Format("Extraindo e executando instalador oficial da GPU ({0}s)...", (int)instSw.Elapsed.TotalSeconds);

                                lock (_dlLock)
                                {
                                    _dlProgress.InstallPercent = instPct;
                                    _dlProgress.Percent = 70 + (int)Math.Round(instPct * 0.28);
                                    _dlProgress.StatusText = phaseMsg;
                                }
                                Thread.Sleep(1200);
                            }

                            try { installerProc.Dispose(); } catch { }
                        }

                        // Verify newly installed GPU driver!
                        lock (_dlLock)
                        {
                            _dlProgress.Stage = "verifying";
                            _dlProgress.StageLabel = "Verificando nova versão instalada...";
                            _dlProgress.InstallPercent = 96;
                            _dlProgress.Percent = 98;
                            _dlProgress.StatusText = "Verificando versão do driver de vídeo instalada no Windows...";
                        }
                        Program.InvalidateHardwareCache();
                        Thread.Sleep(900);
                        GpuDriverReport postGpu = InspectGpuDriver(null);
                        string doneText = string.Format("Concluído! Versão detectada na GPU agora: v{0} ({1}). Arquivo salvo em {2}",
                            postGpu.FriendlyVersion, postGpu.DriverDate, targetPath);
                        AppendStepLog("✓ " + doneText);

                        lock (_dlLock)
                        {
                            _dlProgress.Active = false;
                            _dlProgress.Completed = true;
                            _dlProgress.Stage = "completed";
                            _dlProgress.StageLabel = "Concluído";
                            _dlProgress.DownloadPercent = 100;
                            _dlProgress.InstallPercent = 100;
                            _dlProgress.Percent = 100;
                            _dlProgress.CanLaunchFile = true;
                            _dlProgress.StatusText = doneText;
                        }
                    }
                    else
                    {
                        lock (_dlLock)
                        {
                            _dlProgress.Active = false;
                            _dlProgress.Completed = true;
                            _dlProgress.Stage = "completed";
                            _dlProgress.StageLabel = "Download Concluído";
                            _dlProgress.DownloadPercent = 100;
                            _dlProgress.InstallPercent = 100;
                            _dlProgress.Percent = 100;
                            _dlProgress.CanCancel = false;
                            _dlProgress.CanLaunchFile = true;
                            _dlProgress.StatusText = "Download 100% concluído! Salvo em " + targetPath;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    AppendStepLog("! Download cancelado pelo usuário.");
                    lock (_dlLock)
                    {
                        _dlProgress.Active = false;
                        _dlProgress.Cancelled = true;
                        _dlProgress.CanCancel = false;
                        _dlProgress.Stage = "cancelled";
                        _dlProgress.StageLabel = "Cancelado";
                        _dlProgress.SpeedMbPerSec = 0;
                        _dlProgress.EtaSeconds = 0;
                        _dlProgress.StatusText = "Download cancelado pelo usuário.";
                    }
                }
                catch (Exception ex)
                {
                    AppendStepLog("✗ Erro no download: " + ex.Message);
                    lock (_dlLock)
                    {
                        _dlProgress.Active = false;
                        _dlProgress.Failed = true;
                        _dlProgress.CanCancel = false;
                        _dlProgress.Stage = "failed";
                        _dlProgress.StageLabel = "Erro no Download";
                        _dlProgress.SpeedMbPerSec = 0;
                        _dlProgress.EtaSeconds = 0;
                        _dlProgress.StatusText = "Erro no download oficial: " + ex.Message;
                    }
                    AuditLogger.Log("DRIVER_DOWNLOAD", version ?? "GPU", ex.Message, false);
                }
            });

            return ActionResult.Ok("Download oficial iniciado! Acompanhe a porcentagem de download e instalação em tempo real.");
        }

        private static string FormatEta(int sec)
        {
            if (sec < 60) return sec + "s";
            int m = sec / 60;
            int s = sec % 60;
            return string.Format("{0}m {1:00}s", m, s);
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
                    Cancelled = _dlProgress.Cancelled,
                    Mode = _dlProgress.Mode,
                    Stage = _dlProgress.Stage,
                    StageLabel = _dlProgress.StageLabel,
                    Percent = _dlProgress.Percent,
                    DownloadPercent = _dlProgress.DownloadPercent,
                    InstallPercent = _dlProgress.InstallPercent,
                    HasKnownTotalSize = _dlProgress.HasKnownTotalSize,
                    DownloadedMb = _dlProgress.DownloadedMb,
                    TotalMb = _dlProgress.TotalMb,
                    SpeedMbPerSec = _dlProgress.SpeedMbPerSec,
                    EtaSeconds = _dlProgress.EtaSeconds,
                    CurrentItemName = _dlProgress.CurrentItemName,
                    CurrentItemIndex = _dlProgress.CurrentItemIndex,
                    TotalItems = _dlProgress.TotalItems,
                    FilePath = _dlProgress.FilePath,
                    StatusText = _dlProgress.StatusText,
                    CanCancel = _dlProgress.CanCancel,
                    CanLaunchFile = _dlProgress.CanLaunchFile,
                    StepLogs = _dlProgress.StepLogs != null ? new List<string>(_dlProgress.StepLogs) : new List<string>()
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
                Path.Combine(localApp, @"AMD\VkCache"),
                Path.Combine(localLow, @"Intel\ShaderCache")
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

        private class ScoredCatalogCandidate
        {
            public CatalogDriverItem Item;
            public int OsScore;
            public DateTime ParsedDate;
        }

        public static List<CatalogDriverItem> SearchCatalogForDevice(
            string hardwareId,
            string deviceName,
            string installedVersion,
            string provider,
            HardwareProfile hw,
            string fullHardwareId = "",
            string installedDate = "")
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            List<ScoredCatalogCandidate> rawCandidates = new List<ScoredCatalogCandidate>();
            if (string.IsNullOrWhiteSpace(hardwareId) && string.IsNullOrWhiteSpace(fullHardwareId))
                return new List<CatalogDriverItem>();

            string shortId = NormalizeHardwareIdForCatalog(!string.IsNullOrWhiteSpace(hardwareId) ? hardwareId : fullHardwareId);
            string exactSubsys = StripRevOnly(fullHardwareId);
            if (string.IsNullOrEmpty(shortId)) return new List<CatalogDriverItem>();

            bool isWin11 = hw != null && hw.Os != null && hw.Os.IsWindows11;
            string osToken = isWin11 ? "Windows 11" : "Windows 10";

            // Try exact SUBSYS + OS first (crucial for OEM audio codecs / laptops), then short ID + OS, then short ID
            List<string> queries = new List<string>();
            if (!string.IsNullOrEmpty(exactSubsys) && !exactSubsys.Equals(shortId, StringComparison.OrdinalIgnoreCase))
            {
                queries.Add(exactSubsys + " " + osToken);
                queries.Add(exactSubsys);
            }
            queries.Add(shortId + " " + osToken);
            queries.Add(shortId);

            foreach (string rawQ in queries)
            {
                try
                {
                    string url = "https://www.catalog.update.microsoft.com/Search.aspx?q=" + Uri.EscapeDataString(rawQ);
                    string html = DownloadStringFast(url, 15000);
                    if (string.IsNullOrEmpty(html)) continue;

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

                        Match szM = Regex.Match(sizeRaw, @"\d+(?:[\.,]\d+)?\s*(?:KB|MB|GB)", RegexOptions.IgnoreCase);
                        string sizeText = szM.Success ? szM.Value : sizeRaw;

                        // Filter out incompatible architectures and legacy OSes
                        string combined = (title + " " + products).ToLowerInvariant();
                        if (combined.Contains("arm64") || combined.Contains("x86-based") || combined.Contains("ia64")) continue;
                        bool mentionsWin11 = combined.Contains("windows 11");
                        bool mentionsWin10 = combined.Contains("windows 10");
                        if (!mentionsWin11 && !mentionsWin10)
                        {
                            // Skip strictly Server / Win7 / Win8 packages
                            if (combined.Contains("server") || combined.Contains("windows 7") || combined.Contains("windows 8") || combined.Contains("vista"))
                                continue;
                        }
                        if (!isWin11 && mentionsWin11 && !mentionsWin10) continue;

                        int osScore = 0;
                        if (isWin11 && mentionsWin11) osScore = 3;
                        else if (!isWin11 && mentionsWin10) osScore = 3;
                        else if (isWin11 && mentionsWin10) osScore = 2;
                        else osScore = 1;

                        bool isVendorUpgrade = !string.IsNullOrEmpty(provider) &&
                            provider.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) &&
                            !title.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);

                        bool isNewer = IsCatalogVersionNewer(ver, installedVersion, date, installedDate, isVendorUpgrade);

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

                        rawCandidates.Add(new ScoredCatalogCandidate
                        {
                            Item = item,
                            OsScore = osScore,
                            ParsedDate = ParseDateSafe(date)
                        });
                    }
                    if (rawCandidates.Count > 0) break;
                }
                catch { }
            }

            // Sort by OS match + IsNewer + Date FIRST, then deduplicate by version+title so we keep the best-matching OS package!
            List<CatalogDriverItem> results = new List<CatalogDriverItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (ScoredCatalogCandidate cand in rawCandidates
                .OrderByDescending(x => x.Item.IsNewer)
                .ThenByDescending(x => x.OsScore)
                .ThenByDescending(x => x.ParsedDate))
            {
                string key = cand.Item.Version + "|" + cand.Item.Title;
                if (seen.Contains(key)) continue;
                seen.Add(key);
                results.Add(cand.Item);
                if (results.Count >= 10) break;
            }

            return results;
        }

        private static bool IsCatalogVersionNewer(string catalogVer, string installedVer, string catalogDate, string installedDate, bool isVendorUpgrade)
        {
            DateTime cDt = ParseDateSafe(catalogDate);
            DateTime iDt = ParseDateSafe(installedDate);

            if (isVendorUpgrade)
            {
                // Upgrading from generic Microsoft driver to vendor WHQL driver (as long as not ancient)
                if (cDt != DateTime.MinValue && iDt != DateTime.MinValue && cDt < iDt.AddYears(-3))
                    return false;
                return true;
            }

            int verCmp = CompareDottedVersion(catalogVer, installedVer);
            if (verCmp > 0)
            {
                // Avoid flagging a much older date with higher synthetic version number
                if (cDt != DateTime.MinValue && iDt != DateTime.MinValue && cDt < iDt.AddDays(-60))
                    return false;
                return true;
            }
            if (verCmp < 0) return false;

            // Same dotted version -> check if significantly newer date
            if (cDt != DateTime.MinValue && iDt != DateTime.MinValue && cDt > iDt.AddDays(15))
                return true;

            return false;
        }

        private static void ScanCatalogUpdatesForSystem(HardwareProfile hw, int initialFoundCount)
        {
            List<SystemDriverItem> sysDrivers = ScanKeySystemDrivers();

            // Prioritize: older/Microsoft drivers first, then remaining important devices (up to 18 total!)
            List<SystemDriverItem> candidates = sysDrivers
                .Where(d => !string.IsNullOrEmpty(d.HardwareId) &&
                            d.Category != "Vídeo / GPU" &&
                            (d.Category == "Rede / Wi-Fi" || d.Category == "Áudio" || d.Category == "Chipset & PCI" || d.Category == "Armazenamento" || d.Category == "USB & Bluetooth"))
                .OrderByDescending(d => string.Equals(d.Provider, "Microsoft", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(d => d.AgeDays)
                .Take(18)
                .ToList();

            List<CatalogDriverItem> found = new List<CatalogDriverItem>();
            object fLock = new object();
            int scanned = 0;
            int total = candidates.Count;

            if (total > 0)
            {
                ParallelOptions opts = new ParallelOptions { MaxDegreeOfParallelism = 4 };
                Parallel.ForEach(candidates, opts, d =>
                {
                    try
                    {
                        List<CatalogDriverItem> cands = SearchCatalogForDevice(d.HardwareId, d.DeviceName, d.RawVersion, d.Provider, hw, d.FullHardwareId, d.Date);
                        CatalogDriverItem best = cands.FirstOrDefault(c => c.IsNewer);
                        if (best != null)
                        {
                            lock (fLock) { found.Add(best); }
                        }
                    }
                    catch { }
                    finally
                    {
                        int done = Interlocked.Increment(ref scanned);
                        int curFound;
                        lock (fLock) { curFound = initialFoundCount + found.Count; }
                        int pct = 30 + (int)Math.Round((done * 58.0) / total);
                        UpdateScanProgress(true, pct,
                            string.Format("Buscando drivers WHQL ({0}/{1})...", done, total),
                            d.DeviceName, done, total, curFound);
                    }
                });
            }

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
            }

            InitProgress(
                "whql_cab",
                valid[0]["title"],
                valid.Count,
                valid.Count == 1
                    ? "Preparando pacote WHQL de " + valid[0]["title"] + "..."
                    : string.Format("Iniciando fila WHQL para {0} driver(s)...", valid.Count),
                true);

            ThreadPool.QueueUserWorkItem(delegate
            {
                int total = valid.Count;
                int succeeded = 0;
                int failed = 0;
                bool anyReboot = false;
                bool wasCancelled = false;
                string lastDir = "";
                List<string> errors = new List<string>();

                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

                for (int idx = 0; idx < total; idx++)
                {
                    if (_cancelRequested)
                    {
                        wasCancelled = true;
                        break;
                    }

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
                            _dlProgress.CurrentItemIndex = idx + 1;
                            _dlProgress.TotalItems = total;
                            _dlProgress.CurrentItemName = safeTitle;
                            _dlProgress.Stage = "preparing";
                            _dlProgress.StageLabel = prefix + "Obtendo link oficial Microsoft WHQL";
                            _dlProgress.DownloadPercent = 0;
                            _dlProgress.InstallPercent = 0;
                            _dlProgress.DownloadedMb = 0;
                            _dlProgress.TotalMb = 0;
                            _dlProgress.SpeedMbPerSec = 0;
                            _dlProgress.EtaSeconds = 0;
                            _dlProgress.CanCancel = true;
                            _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * 0.03));
                            _dlProgress.StatusText = prefix + "Consultando link oficial .cab para " + safeTitle + "...";
                        }
                        AppendStepLog(prefix + "Resolvendo link oficial WHQL: " + safeTitle);

                        // 1. Resolve direct .cab download URL from DownloadDialog.aspx
                        string postBody = "updateIDs=" + Uri.EscapeDataString("[{\"size\":0,\"languages\":\"\",\"uidInfo\":\"" + uid + "\",\"updateID\":\"" + uid + "\"}]");
                        string dialogHtml;
                        using (WebClient wc = new WebClient())
                        {
                            wc.Encoding = Encoding.UTF8;
                            wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                            wc.Headers.Add("Content-Type", "application/x-www-form-urlencoded");
                            dialogHtml = wc.UploadString("https://www.catalog.update.microsoft.com/DownloadDialog.aspx", "POST", postBody);
                        }

                        MatchCollection cabMatches = Regex.Matches(dialogHtml, @"https?://[^'""\s<>]+\.cab", RegexOptions.IgnoreCase);
                        string cabUrlHttps = "";
                        string cabUrlRaw = "";
                        foreach (Match m in cabMatches)
                        {
                            string u = m.Value;
                            Uri uriObj;
                            if (Uri.TryCreate(u, UriKind.Absolute, out uriObj))
                            {
                                string host = uriObj.Host.ToLowerInvariant();
                                if (host.EndsWith(".windowsupdate.com") || host.EndsWith(".microsoft.com"))
                                {
                                    cabUrlRaw = u;
                                    cabUrlHttps = u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "https://" + u.Substring(7) : u;
                                    break;
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(cabUrlHttps))
                            throw new Exception("Link oficial .cab não retornado pelo Catálogo Microsoft.");

                        string dlRoot = GetDriversDownloadDir();
                        string workDir = Path.Combine(dlRoot, "WHQL_" + uid.Substring(0, 8));
                        string extractDir = Path.Combine(workDir, "extracted");
                        if (Directory.Exists(workDir)) { try { Directory.Delete(workDir, true); } catch { } }
                        Directory.CreateDirectory(extractDir);
                        string cabPath = Path.Combine(workDir, "driver_whql.cab");
                        lastDir = extractDir;

                        // 2. Download .cab with real-time DownloadPercent (0-100%), MB/s, ETA
                        lock (_dlLock)
                        {
                            _dlProgress.Stage = "downloading";
                            _dlProgress.StageLabel = prefix + "Baixando pacote WHQL";
                        }

                        Action<int, bool, double, double, double, int> onDlProg = (dlPct, known, dlMb, totMb, speed, eta) =>
                        {
                            lock (_dlLock)
                            {
                                _dlProgress.DownloadPercent = dlPct;
                                _dlProgress.InstallPercent = 0;
                                _dlProgress.HasKnownTotalSize = known;
                                _dlProgress.DownloadedMb = dlMb;
                                _dlProgress.TotalMb = totMb;
                                _dlProgress.SpeedMbPerSec = speed;
                                _dlProgress.EtaSeconds = eta;
                                _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * (0.05 + (dlPct / 100.0) * 0.50)));
                                string spdStr = speed > 0.05 ? string.Format(" • {0:0.0} MB/s", speed) : "";
                                string etaStr = eta > 0 ? (" • ~" + FormatEta(eta)) : "";
                                _dlProgress.StatusText = known
                                    ? string.Format("{0}Baixando {1}: {2:0.0} / {3:0.0} MB ({4}%){5}{6}", prefix, safeTitle, dlMb, totMb, dlPct, spdStr, etaStr)
                                    : string.Format("{0}Baixando {1}: {2:0.0} MB{3}...", prefix, safeTitle, dlMb, spdStr);
                            }
                        };

                        try
                        {
                            DownloadFileWithProgress(cabUrlHttps, cabPath, onDlProg);
                        }
                        catch (OperationCanceledException) { throw; }
                        catch
                        {
                            // Fallback to original URL if Microsoft mirror requires plain HTTP
                            if (!string.Equals(cabUrlRaw, cabUrlHttps, StringComparison.OrdinalIgnoreCase))
                                DownloadFileWithProgress(cabUrlRaw, cabPath, onDlProg);
                            else
                                throw;
                        }

                        AppendStepLog(prefix + "✓ Download 100% concluído — extraindo arquivos...");

                        // 3. Extract .cab using native expand.exe with live InstallPercent (5% -> 35%)
                        lock (_dlLock)
                        {
                            _dlProgress.CanCancel = false;
                            _dlProgress.Stage = "extracting";
                            _dlProgress.StageLabel = prefix + "Extraindo arquivos do driver";
                            _dlProgress.DownloadPercent = 100;
                            _dlProgress.InstallPercent = 8;
                            _dlProgress.SpeedMbPerSec = 0;
                            _dlProgress.EtaSeconds = 0;
                            _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * 0.58));
                            _dlProgress.StatusText = prefix + "Extraindo pacote WHQL (" + safeTitle + ")...";
                        }

                        string expOut;
                        int expCode = RunCommandWithProgressHeartbeat(
                            "expand.exe",
                            string.Format("\"{0}\" -F:* \"{1}\"", cabPath, extractDir),
                            60000,
                            (tick) =>
                            {
                                int extractedCount = 0;
                                try { extractedCount = Directory.GetFiles(extractDir, "*", SearchOption.AllDirectories).Length; } catch { }
                                int ip = Math.Min(35, 8 + Math.Max(tick * 3, extractedCount * 2));
                                lock (_dlLock)
                                {
                                    _dlProgress.InstallPercent = ip;
                                    _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * (0.55 + (ip / 100.0) * 0.42)));
                                    _dlProgress.StatusText = string.Format("{0}Extraindo pacote WHQL ({1} arquivos extraídos)...", prefix, extractedCount);
                                }
                            },
                            out expOut);

                        string[] infs = Directory.GetFiles(extractDir, "*.inf", SearchOption.AllDirectories);
                        if (infs.Length == 0)
                            throw new Exception("Nenhum arquivo .inf encontrado no .cab (expand=" + expCode + ").");

                        // 4. Install via native pnputil.exe with live InstallPercent (38% -> 94%)
                        lock (_dlLock)
                        {
                            _dlProgress.Stage = "installing";
                            _dlProgress.StageLabel = prefix + "Instalando driver no Windows (pnputil)";
                            _dlProgress.InstallPercent = 38;
                            _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * 0.72));
                            _dlProgress.StatusText = string.Format("{0}Instalando {1} via pnputil ({2} pacote(s) .inf)...", prefix, safeTitle, infs.Length);
                        }
                        AppendStepLog(string.Format("{0}⟳ Instalando {1} ({2} .inf via pnputil)...", prefix, safeTitle, infs.Length));

                        string pnpOut;
                        int pnpCode = RunCommandWithProgressHeartbeat(
                            "pnputil.exe",
                            string.Format("/add-driver \"{0}\\*.inf\" /subdirs /install", extractDir),
                            120000,
                            (tick) =>
                            {
                                int ip = Math.Min(93, 38 + tick * 4);
                                lock (_dlLock)
                                {
                                    _dlProgress.InstallPercent = ip;
                                    _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * (0.55 + (ip / 100.0) * 0.42)));
                                    _dlProgress.StatusText = string.Format("{0}Instalando {1} no Windows ({2}%)...", prefix, safeTitle, ip);
                                }
                            },
                            out pnpOut);

                        // 5. Verify result
                        lock (_dlLock)
                        {
                            _dlProgress.Stage = "verifying";
                            _dlProgress.StageLabel = prefix + "Verificando instalação";
                            _dlProgress.InstallPercent = 96;
                            _dlProgress.Percent = Math.Min(99, (int)Math.Round(basePct + slice * 0.98));
                        }

                        bool ok = (pnpCode == 0 || pnpCode == 3010 || pnpCode == 259);
                        bool rebootNeeded = (pnpCode == 3010) ||
                            (pnpOut.IndexOf("reboot", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (pnpOut.IndexOf("reinic", StringComparison.OrdinalIgnoreCase) >= 0);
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
                            {
                                _lastCatalogUpdates.RemoveAll(x => string.Equals(x.UpdateId, uid, StringComparison.OrdinalIgnoreCase));
                                AppendStepLog(prefix + "✓ Instalado com sucesso: " + safeTitle + (rebootNeeded ? " (reinício necessário)" : ""));
                            }
                            else
                            {
                                string note = safeTitle + " (adicionado ao DriverStore; se o hardware não aplicou, tente outra versão ou SDIO)";
                                errors.Add(note);
                                AppendStepLog(prefix + "! " + note);
                            }
                        }
                        else
                        {
                            failed++;
                            string errItem = safeTitle + " (pnputil código " + pnpCode + ")";
                            errors.Add(errItem);
                            AppendStepLog(prefix + "✗ Falhou: " + errItem);
                        }
                        AuditLogger.Log("DRIVER_INSTALL", safeTitle, string.Format("v{0} | pnputil code={1} | stagedOnly={2} | {3}", version, pnpCode, stagedOnly, extractDir), ok);
                    }
                    catch (OperationCanceledException)
                    {
                        wasCancelled = true;
                        AppendStepLog(prefix + "! Cancelado pelo usuário.");
                        break;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        errors.Add(safeTitle + ": " + ex.Message);
                        AppendStepLog(prefix + "✗ Erro: " + ex.Message);
                        AuditLogger.Log("DRIVER_INSTALL", safeTitle, ex.Message, false);
                    }
                }

                // Invalidate hardware cache so newly installed GPU / system driver versions appear immediately!
                Program.InvalidateHardwareCache();

                if (wasCancelled)
                {
                    lock (_dlLock)
                    {
                        _dlProgress.Active = false;
                        _dlProgress.Cancelled = true;
                        _dlProgress.CanCancel = false;
                        _dlProgress.Stage = "cancelled";
                        _dlProgress.StageLabel = "Cancelado";
                        _dlProgress.SpeedMbPerSec = 0;
                        _dlProgress.EtaSeconds = 0;
                        _dlProgress.StatusText = succeeded > 0
                            ? string.Format("Fila cancelada ({0} driver(s) já haviam sido instalados).", succeeded)
                            : "Download cancelado pelo usuário.";
                    }
                    return;
                }

                string finalMsg;
                if (total == 1 && succeeded == 1 && errors.Count > 0)
                    finalMsg = errors[0];
                else if (total == 1 && succeeded == 1)
                    finalMsg = string.Format("Driver '{0}' ({1}) baixado e instalado com sucesso via pnputil!{2}", valid[0]["title"], valid[0]["version"], anyReboot ? " Reinicie o PC para concluir." : "");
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
                    _dlProgress.CanCancel = false;
                    _dlProgress.Stage = _dlProgress.Failed ? "failed" : "completed";
                    _dlProgress.StageLabel = _dlProgress.Failed ? "Erro na Instalação" : "Instalação Concluída";
                    _dlProgress.DownloadPercent = _dlProgress.Failed ? _dlProgress.DownloadPercent : 100;
                    _dlProgress.InstallPercent = _dlProgress.Failed ? _dlProgress.InstallPercent : 100;
                    _dlProgress.Percent = _dlProgress.Failed ? _dlProgress.Percent : 100;
                    _dlProgress.SpeedMbPerSec = 0;
                    _dlProgress.EtaSeconds = 0;
                    _dlProgress.FilePath = lastDir;
                    _dlProgress.StatusText = finalMsg;
                }
            });

            return ActionResult.Ok(valid.Count == 1
                ? "Download e instalação WHQL iniciados para '" + valid[0]["title"] + "'!"
                : string.Format("Atualização em lote iniciada para {0} drivers WHQL! Acompanhe download e instalação ao vivo.", valid.Count));
        }

        private static int RunCommandWithProgressHeartbeat(string fileName, string args, int timeoutMs, Action<int> onTick, out string output)
        {
            StringBuilder sb = new StringBuilder();
            object sbLock = new object();
            ProcessStartInfo psi = new ProcessStartInfo(fileName, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            using (Process p = Process.Start(psi))
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sbLock) { sb.AppendLine(e.Data); } };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sbLock) { sb.AppendLine(e.Data); } };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                Stopwatch sw = Stopwatch.StartNew();
                int tick = 0;
                while (!p.WaitForExit(400))
                {
                    tick++;
                    if (onTick != null) { try { onTick(tick); } catch { } }
                    if (sw.ElapsedMilliseconds >= timeoutMs)
                    {
                        try { p.Kill(); } catch { }
                        output = sb.ToString();
                        return -1;
                    }
                }
                p.WaitForExit();
                output = sb.ToString();
                return p.ExitCode;
            }
        }

        public static List<CatalogDriverItem> SearchCatalogBatch(List<Dictionary<string, string>> devices, HardwareProfile hw)
        {
            List<CatalogDriverItem> found = new List<CatalogDriverItem>();
            if (devices == null || devices.Count == 0) return found;
            object fLock = new object();

            ParallelOptions opts = new ParallelOptions { MaxDegreeOfParallelism = 4 };
            Parallel.ForEach(devices.Take(16), opts, d =>
            {
                try
                {
                    string hwid = d.ContainsKey("hardwareId") ? d["hardwareId"] : "";
                    string fullHw = d.ContainsKey("fullHardwareId") ? d["fullHardwareId"] : "";
                    string name = d.ContainsKey("deviceName") ? d["deviceName"] : "Dispositivo";
                    string ver = d.ContainsKey("installedVersion") ? d["installedVersion"] : "";
                    string prov = d.ContainsKey("provider") ? d["provider"] : "";
                    string dt = d.ContainsKey("installedDate") ? d["installedDate"] : "";
                    if (string.IsNullOrWhiteSpace(hwid) && string.IsNullOrWhiteSpace(fullHw)) return;
                    List<CatalogDriverItem> cands = SearchCatalogForDevice(hwid, name, ver, prov, hw, fullHw, dt);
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
            // If full PNPDeviceID has instance suffix (PCI\VEN_10DE&DEV_2504&SUBSYS_263019DA&REV_A1\4&1FC9...), strip instance suffix first
            int secondSlash = s.IndexOf('\\');
            if (secondSlash >= 0)
            {
                int thirdSlash = s.IndexOf('\\', secondSlash + 1);
                if (thirdSlash > 0) s = s.Substring(0, thirdSlash);
            }
            int idxRev = s.IndexOf("&REV_", StringComparison.OrdinalIgnoreCase);
            if (idxRev > 0) s = s.Substring(0, idxRev);
            return s;
        }

        private static string NormalizeHardwareIdForCatalog(string hwid)
        {
            if (string.IsNullOrWhiteSpace(hwid)) return "";
            string s = StripRevOnly(hwid);
            int idxSub = s.IndexOf("&SUBSYS", StringComparison.OrdinalIgnoreCase);
            if (idxSub > 0) s = s.Substring(0, idxSub);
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
            if (string.IsNullOrWhiteSpace(d) || d == "N/D") return DateTime.MinValue;
            DateTime dt;
            // Handle dd/MM/yyyy (pt-BR WMI format) first if day > 12 or matches dd/MM/yyyy
            if (DateTime.TryParseExact(d.Trim(), new string[] { "dd/MM/yyyy", "M/d/yyyy", "MM/dd/yyyy", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt;
            if (DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) return dt;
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
                        else if (cls == "SYSTEM" && (name.ToLowerInvariant().Contains("chipset") || name.ToLowerInvariant().Contains("amd") || name.ToLowerInvariant().Contains("intel") || name.ToLowerInvariant().Contains("pci") || name.ToLowerInvariant().Contains("smbus") || name.ToLowerInvariant().Contains("management engine"))) cat = "Chipset & PCI";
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
                .OrderBy(x => x.Category == "Vídeo / GPU" ? 0 : (x.Category == "Rede / Wi-Fi" ? 1 : (x.Category == "Áudio" ? 2 : (x.Category == "Chipset & PCI" ? 3 : 4))))
                .ThenBy(x => x.DeviceName)
                .Take(60)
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
                if (double.TryParse(currentVer, NumberStyles.Any, CultureInfo.InvariantCulture, out cur) &&
                    double.TryParse(latestVer, NumberStyles.Any, CultureInfo.InvariantCulture, out lat))
                {
                    return lat > cur + 0.001;
                }
            }
            catch { }
            return CompareDottedVersion(latestVer, currentVer) > 0;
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
                Path.Combine(localApp, @"AMD\VkCache"),
                Path.Combine(localLow, @"Intel\ShaderCache")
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
