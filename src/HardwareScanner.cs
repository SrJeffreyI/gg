using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class HardwareScanner
    {
        private static PerformanceCounter _cpuCounter;
        private static object _counterLock = new object();
        private static bool _counterInitialized = false;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
            public MEMORYSTATUSEX()
            {
                this.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [return: MarshalAs(UnmanagedType.Bool)]
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        public static void WarmUpCounters()
        {
            lock (_counterLock)
            {
                if (_counterInitialized) return;
                try
                {
                    _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                    _cpuCounter.NextValue();
                }
                catch { _cpuCounter = null; }
                _counterInitialized = true;
            }
        }

        public static bool IsRunningAsAdmin()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static HardwareProfile ScanSystem()
        {
            HardwareProfile profile = new HardwareProfile();
            profile.ScanTimestamp = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
            profile.Cpu = ScanCpu();
            profile.Gpus = ScanGpus();
            profile.PrimaryGpu = PickPrimaryGpu(profile.Gpus);
            profile.HasDedicatedGpu = profile.Gpus.Any(g => g.IsDedicated);
            profile.Ram = ScanRam();
            profile.Disks = ScanDisks();
            profile.Volumes = ScanVolumes();
            profile.HasNvme = profile.Disks.Any(d => d.BusType == "NVMe");
            profile.HasSsd = profile.Disks.Any(d => d.MediaType == "SSD" || d.BusType == "NVMe");
            profile.HasHdd = profile.Disks.Any(d => d.MediaType == "HDD");
            profile.Network = ScanActiveNetwork();
            profile.Os = ScanOs();
            ScanFormFactorAndBoard(profile);
            ScanDisplays(profile);
            profile.StartupItemCount = CleanerEngine.GetStartupItems().Count(s => s.Enabled);
            profile.EstimatedJunkMb = Math.Round(CleanerEngine.ScanJunkCategories().Sum(j => j.SizeMb), 1);
            return profile;
        }

        private static CpuInfo ScanCpu()
        {
            CpuInfo cpu = new CpuInfo();
            cpu.Name = "Processador Desconhecido";
            cpu.Vendor = "Other";
            cpu.Architecture = Environment.Is64BitOperatingSystem ? "x64" : "x86";
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L3CacheSize FROM Win32_Processor"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        cpu.Name = SafeString(obj["Name"]).Trim();
                        string mfg = SafeString(obj["Manufacturer"]).ToLowerInvariant();
                        string nameLower = cpu.Name.ToLowerInvariant();
                        if (mfg.Contains("amd") || nameLower.Contains("amd") || nameLower.Contains("ryzen"))
                            cpu.Vendor = "AMD";
                        else if (mfg.Contains("intel") || nameLower.Contains("intel"))
                            cpu.Vendor = "Intel";
                        cpu.Cores = SafeInt(obj["NumberOfCores"]);
                        cpu.Threads = SafeInt(obj["NumberOfLogicalProcessors"]);
                        cpu.MaxClockMhz = SafeInt(obj["MaxClockSpeed"]);
                        cpu.L3CacheKb = SafeInt(obj["L3CacheSize"]);
                        cpu.IsRyzen = nameLower.Contains("ryzen");
                        cpu.IsRyzenX3D = nameLower.Contains("x3d");
                        cpu.IsIntelHybrid = cpu.Vendor == "Intel" && (
                            nameLower.Contains("12th") || nameLower.Contains("13th") || nameLower.Contains("14th") ||
                            nameLower.Contains("-12") || nameLower.Contains("-13") || nameLower.Contains("-14") ||
                            nameLower.Contains("core ultra") || nameLower.Contains("ultra "));
                        break;
                    }
                }
            }
            catch { }
            if (cpu.Threads == 0) cpu.Threads = Environment.ProcessorCount;
            if (cpu.Cores == 0) cpu.Cores = Math.Max(1, cpu.Threads / 2);
            return cpu;
        }

        private static Dictionary<string, double> ReadRegistryGpuVram()
        {
            Dictionary<string, double> map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string basePath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using (RegistryKey baseKey = Registry.LocalMachine.OpenSubKey(basePath))
                {
                    if (baseKey == null) return map;
                    foreach (string sub in baseKey.GetSubKeyNames())
                    {
                        if (!sub.StartsWith("0")) continue;
                        try
                        {
                            using (RegistryKey k = baseKey.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                string desc = SafeString(k.GetValue("DriverDesc"));
                                if (string.IsNullOrEmpty(desc)) continue;
                                object qw = k.GetValue("HardwareInformation.qwMemorySize");
                                if (qw != null)
                                {
                                    long bytes = Convert.ToInt64(qw);
                                    if (bytes > 0)
                                    {
                                        map[desc] = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
                                        continue;
                                    }
                                }
                                object mem = k.GetValue("HardwareInformation.MemorySize");
                                if (mem is byte[])
                                {
                                    byte[] arr = (byte[])mem;
                                    if (arr.Length >= 4)
                                    {
                                        uint bytes = BitConverter.ToUInt32(arr, 0);
                                        map[desc] = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
                                    }
                                }
                                else if (mem != null)
                                {
                                    long bytes = Convert.ToInt64(mem);
                                    if (bytes > 0) map[desc] = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return map;
        }

        public static List<GpuInfo> ScanGpusFresh()
        {
            return ScanGpus();
        }

        private static List<GpuInfo> ScanGpus()
        {
            List<GpuInfo> list = new List<GpuInfo>();
            List<GpuInfo> basicFallback = new List<GpuInfo>();
            Dictionary<string, double> regVram = ReadRegistryGpuVram();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility, AdapterRAM, DriverVersion, DriverDate, CurrentRefreshRate, CurrentHorizontalResolution, CurrentVerticalResolution, PNPDeviceID, VideoProcessor FROM Win32_VideoController"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string name = SafeString(obj["Name"]).Trim();
                        if (string.IsNullOrEmpty(name)) continue;
                        string lower = name.ToLowerInvariant();
                        if (lower.Contains("parsec") || lower.Contains("virtual display") || lower.Contains("idd sample") || lower.Contains("spacedesk")) continue;

                        string pnpId = SafeString(obj["PNPDeviceID"]).Trim();
                        string pnpUpper = pnpId.ToUpperInvariant();
                        bool isBasic = lower.Contains("microsoft basic") || lower.Contains("adaptador de vídeo básico") || lower.Contains("adaptador de video basico");

                        GpuInfo gpu = new GpuInfo();
                        gpu.Name = name;
                        gpu.PnpDeviceId = pnpId;
                        gpu.VideoProcessor = SafeString(obj["VideoProcessor"]).Trim();
                        gpu.IsBasicDriver = isBasic;

                        string compat = SafeString(obj["AdapterCompatibility"]).ToLowerInvariant();
                        if (lower.Contains("nvidia") || compat.Contains("nvidia") || pnpUpper.Contains("VEN_10DE")) gpu.Vendor = "NVIDIA";
                        else if (lower.Contains("amd") || lower.Contains("radeon") || compat.Contains("advanced micro devices") || compat.Contains("ati technologies") || pnpUpper.Contains("VEN_1002")) gpu.Vendor = "AMD";
                        else if (lower.Contains("intel") || compat.Contains("intel") || pnpUpper.Contains("VEN_8086")) gpu.Vendor = "Intel";
                        else gpu.Vendor = "Other";

                        double vramGb = 0;
                        if (regVram.ContainsKey(name))
                        {
                            vramGb = regVram[name];
                        }
                        else
                        {
                            foreach (KeyValuePair<string, double> kv in regVram)
                            {
                                if (kv.Key.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    vramGb = kv.Value;
                                    break;
                                }
                            }
                        }
                        if (vramGb <= 0)
                        {
                            ulong ramBytes = SafeULong(obj["AdapterRAM"]);
                            if (ramBytes > 0) vramGb = Math.Round(ramBytes / (1024.0 * 1024.0 * 1024.0), 1);
                        }
                        gpu.VramGb = vramGb;
                        gpu.DriverVersion = SafeString(obj["DriverVersion"]);

                        string rawDate = SafeString(obj["DriverDate"]);
                        if (rawDate.Length >= 8)
                        {
                            try
                            {
                                DateTime dt = ManagementDateTimeConverter.ToDateTime(rawDate);
                                gpu.DriverDate = dt.ToString("dd/MM/yyyy");
                                gpu.DriverAgeDays = Math.Max(0, (int)(DateTime.Now - dt).TotalDays);
                            }
                            catch { gpu.DriverDate = "N/D"; }
                        }

                        gpu.RefreshRateHz = SafeInt(obj["CurrentRefreshRate"]);
                        int w = SafeInt(obj["CurrentHorizontalResolution"]);
                        int h = SafeInt(obj["CurrentVerticalResolution"]);
                        if (w > 0 && h > 0) gpu.Resolution = string.Format("{0}x{1}", w, h);

                        bool isIntegrated = !isBasic && (lower.Contains("uhd") || lower.Contains("iris") || lower.Contains("hd graphics") ||
                            (lower.Contains("vega") && !lower.Contains("56") && !lower.Contains("64")) ||
                            lower.Contains("radeon(tm) graphics") || lower == "amd radeon graphics");
                        gpu.IsDedicated = !isIntegrated && (gpu.Vendor == "NVIDIA" || gpu.Vendor == "AMD" || lower.Contains("arc"));

                        if (isBasic) basicFallback.Add(gpu);
                        else list.Add(gpu);
                    }
                }
            }
            catch { }
            if (list.Count == 0 && basicFallback.Count > 0) return basicFallback;
            return list;
        }

        private static GpuInfo PickPrimaryGpu(List<GpuInfo> gpus)
        {
            if (gpus == null || gpus.Count == 0)
            {
                GpuInfo fallback = new GpuInfo();
                fallback.Name = "GPU Padrão";
                fallback.Vendor = "Other";
                return fallback;
            }
            GpuInfo dedicated = gpus.FirstOrDefault(g => g.IsDedicated);
            return dedicated != null ? dedicated : gpus[0];
        }

        private static RamInfo ScanRam()
        {
            RamInfo ram = new RamInfo();
            ram.Generation = "DDR";
            ram.ChannelMode = "Indeterminado";
            ram.Manufacturer = "N/D";

            MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(mem))
            {
                ram.TotalGb = Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 1);
            }

            try
            {
                int sticks = 0;
                int speed = 0;
                int smbiosType = 0;
                string mfg = "";
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, Manufacturer FROM Win32_PhysicalMemory"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        sticks++;
                        int cfgSpeed = SafeInt(obj["ConfiguredClockSpeed"]);
                        int ratedSpeed = SafeInt(obj["Speed"]);
                        int s = cfgSpeed > 0 ? cfgSpeed : ratedSpeed;
                        if (s > speed) speed = s;
                        int t = SafeInt(obj["SMBIOSMemoryType"]);
                        if (t > 0) smbiosType = t;
                        if (string.IsNullOrEmpty(mfg)) mfg = SafeString(obj["Manufacturer"]).Trim();
                    }
                }
                ram.StickCount = sticks;
                ram.SpeedMhz = speed;
                if (!string.IsNullOrEmpty(mfg)) ram.Manufacturer = mfg;

                if (smbiosType == 34) ram.Generation = "DDR5";
                else if (smbiosType == 26) ram.Generation = "DDR4";
                else if (smbiosType == 24) ram.Generation = "DDR3";
                else if (speed >= 4800) ram.Generation = "DDR5";
                else if (speed >= 2133) ram.Generation = "DDR4";
                else if (speed > 0) ram.Generation = "DDR3";

                if (sticks == 1) ram.ChannelMode = "Single-Channel (1 pente)";
                else if (sticks == 2) ram.ChannelMode = "Dual-Channel (2 pentes)";
                else if (sticks == 4) ram.ChannelMode = "Dual/Quad-Channel (4 pentes)";
                else if (sticks > 0) ram.ChannelMode = string.Format("{0} pentes", sticks);

                if (ram.Generation == "DDR4" && speed > 0 && speed <= 2400) ram.PossiblyMissingXmp = true;
                if (ram.Generation == "DDR5" && speed > 0 && speed <= 4800) ram.PossiblyMissingXmp = true;
            }
            catch { }

            return ram;
        }

        private static List<DiskInfo> ScanDisks()
        {
            List<DiskInfo> disks = new List<DiskInfo>();
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                scope.Connect();
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT FriendlyName, MediaType, BusType, Size, DeviceId FROM MSFT_PhysicalDisk")))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        int media = SafeInt(obj["MediaType"]);
                        int bus = SafeInt(obj["BusType"]);
                        if (bus == 7) continue; // Ignore removable USB drives
                        DiskInfo d = new DiskInfo();
                        d.Model = SafeString(obj["FriendlyName"]).Trim();
                        if (bus == 17)
                        {
                            d.BusType = "NVMe";
                            d.MediaType = "SSD";
                        }
                        else
                        {
                            d.BusType = bus == 11 ? "SATA" : (bus == 7 ? "USB" : "Interno");
                            if (media == 4) d.MediaType = "SSD";
                            else if (media == 3) d.MediaType = "HDD";
                            else d.MediaType = d.Model.ToLowerInvariant().Contains("ssd") || d.Model.ToLowerInvariant().Contains("nvme") ? "SSD" : "Disco";
                        }
                        ulong bytes = SafeULong(obj["Size"]);
                        d.SizeGb = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 0);
                        d.IsSystemDrive = SafeString(obj["DeviceId"]) == "0";
                        disks.Add(d);
                    }
                }
            }
            catch { }
            if (disks.Count == 0)
            {
                try
                {
                    using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Model, InterfaceType, Size, Index, MediaType FROM Win32_DiskDrive"))
                    {
                        foreach (ManagementObject obj in searcher.Get())
                        {
                            string iface = SafeString(obj["InterfaceType"]).Trim();
                            string mediaStr = SafeString(obj["MediaType"]).ToLowerInvariant();
                            if (iface.Equals("USB", StringComparison.OrdinalIgnoreCase) || mediaStr.Contains("removable"))
                                continue;
                            DiskInfo d = new DiskInfo();
                            d.Model = SafeString(obj["Model"]).Trim();
                            string lower = d.Model.ToLowerInvariant();
                            d.BusType = lower.Contains("nvme") ? "NVMe" : (iface == "SCSI" ? "NVMe/SATA" : iface);
                            double sizeGb = Math.Round(SafeULong(obj["Size"]) / (1024.0 * 1024.0 * 1024.0), 0);
                            bool looksSsd = lower.Contains("ssd") || lower.Contains("nvme") || lower.Contains("kingston") || lower.Contains("snv") || lower.Contains("sn5") || lower.Contains("sn7") || lower.Contains("sn8") || lower.Contains("evo") || lower.Contains("crucial") || lower.Contains("xpg") || lower.Contains("m.2") || lower.Contains("lexar") || lower.Contains("adata") || lower.Contains("kingspec") || lower.Contains("netac") || lower.Contains("goldenfir") || lower.Contains("mancer") || lower.Contains("pichau") || lower.Contains("fast") || lower.Contains("gamer") || lower.Contains("walram") || lower.Contains("hikvision") || (sizeGb >= 100 && sizeGb <= 260);
                            d.MediaType = looksSsd ? "SSD" : "HDD";
                            d.SizeGb = sizeGb;
                            d.IsSystemDrive = SafeInt(obj["Index"]) == 0;
                            disks.Add(d);
                        }
                    }
                }
                catch { }
            }
            return disks;
        }

        private static List<VolumeInfo> ScanVolumes()
        {
            List<VolumeInfo> list = new List<VolumeInfo>();
            try
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    VolumeInfo v = new VolumeInfo();
                    v.Letter = drive.Name.TrimEnd('\\');
                    v.Label = string.IsNullOrEmpty(drive.VolumeLabel) ? "Disco Local" : drive.VolumeLabel;
                    v.TotalGb = Math.Round(drive.TotalSize / (1024.0 * 1024.0 * 1024.0), 1);
                    v.FreeGb = Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1);
                    v.UsedPercent = v.TotalGb > 0 ? Math.Round(((v.TotalGb - v.FreeGb) / v.TotalGb) * 100.0, 1) : 0;
                    list.Add(v);
                }
            }
            catch { }
            return list;
        }

        public static NetworkAdapterInfo ScanActiveNetwork()
        {
            NetworkAdapterInfo info = new NetworkAdapterInfo();
            info.Name = "Sem Conexão Ativa";
            info.Type = "Desconhecido";
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                NetworkInterface best = null;
                foreach (NetworkInterface nic in nics)
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string descLower = nic.Description.ToLowerInvariant();
                    if (descLower.Contains("virtual") || descLower.Contains("vmware") || descLower.Contains("vbox") || descLower.Contains("wsl") || descLower.Contains("hyper-v") || descLower.Contains("radmin") || descLower.Contains("hamachi") || descLower.Contains("tap-"))
                        continue;
                    IPInterfaceProperties props = nic.GetIPProperties();
                    if (props.GatewayAddresses.Count == 0) continue;
                    best = nic;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet) break;
                }

                if (best != null)
                {
                    info.Name = best.Name;
                    info.Description = best.Description;
                    info.InterfaceGuid = best.Id;
                    info.Type = best.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet (Cabo)";
                    info.SpeedMbps = best.Speed > 0 ? best.Speed / 1000000 : 0;
                    IPInterfaceProperties props = best.GetIPProperties();
                    foreach (UnicastIPAddressInformation ip in props.UnicastAddresses)
                    {
                        if (ip.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        {
                            info.IpAddress = ip.Address.ToString();
                            break;
                        }
                    }
                    foreach (System.Net.IPAddress dns in props.DnsAddresses)
                    {
                        if (dns.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                            info.DnsServers.Add(dns.ToString());
                    }
                    try
                    {
                        string regPath = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + best.Id;
                        using (RegistryKey k = Registry.LocalMachine.OpenSubKey(regPath))
                        {
                            if (k != null)
                            {
                                string ns = SafeString(k.GetValue("NameServer"));
                                info.IsDhcpDns = string.IsNullOrWhiteSpace(ns);
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return info;
        }

        private static OsInfo ScanOs()
        {
            OsInfo os = new OsInfo();
            os.Architecture = Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit";
            os.IsAdmin = IsRunningAsAdmin();

            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        int build = 0;
                        int.TryParse(SafeString(k.GetValue("CurrentBuildNumber")), out build);
                        os.BuildNumber = build;
                        os.IsWindows11 = build >= 22000;
                        os.DisplayVersion = SafeString(k.GetValue("DisplayVersion"));
                        if (string.IsNullOrEmpty(os.DisplayVersion)) os.DisplayVersion = SafeString(k.GetValue("ReleaseId"));
                        string prod = SafeString(k.GetValue("ProductName"));
                        if (os.IsWindows11 && prod.Contains("Windows 10")) prod = prod.Replace("Windows 10", "Windows 11");
                        os.Name = prod;
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(os.Name)) os.Name = "Microsoft Windows";

            string planGuid, planName;
            GetActivePowerPlan(out planGuid, out planName);
            os.ActivePowerPlanGuid = planGuid;
            os.ActivePowerPlanName = planName;

            os.HagsEnabled = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1) == 2;
            os.GameModeEnabled = ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) == 1;
            os.VbsEnabled = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0) == 1;
            os.TrimEnabled = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "DisableDeleteNotify", 0) == 0;
            os.MemoryCompressionEnabled = QueryMemoryCompressionEnabled();

            return os;
        }

        public static bool QueryMemoryCompressionEnabled()
        {
            try
            {
                string outStr = CommandRunner.Run("powershell.exe", "-NoProfile -Command \"(Get-MMAgent).MemoryCompression\"", 5000).Trim();
                if (outStr.Equals("False", StringComparison.OrdinalIgnoreCase)) return false;
                if (outStr.Equals("True", StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return ReadDword(Registry.LocalMachine, @"SOFTWARE\VELOX", "MemCompressionOff", 0) != 1;
        }

        public static int ReadPowerSettingAcValue(string subgroupGuid, string settingGuid)
        {
            try
            {
                string output = CommandRunner.Run("powercfg", string.Format("/qh SCHEME_CURRENT {0} {1}", subgroupGuid, settingGuid), 4000);
                if (string.IsNullOrEmpty(output)) return -1;
                System.Text.RegularExpressions.MatchCollection matches = System.Text.RegularExpressions.Regex.Matches(output, @"0x([0-9a-fA-F]{8})");
                if (matches.Count >= 2)
                {
                    return Convert.ToInt32(matches[matches.Count - 2].Groups[1].Value, 16);
                }
            }
            catch { }
            return -1;
        }

        private static void ScanFormFactorAndBoard(HardwareProfile profile)
        {
            bool hasBattery = false;
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Battery"))
                {
                    foreach (ManagementObject obj in s.Get()) { hasBattery = true; break; }
                }
            }
            catch { }

            bool laptopChassis = false;
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        ushort[] types = obj["ChassisTypes"] as ushort[];
                        if (types != null)
                        {
                            foreach (ushort t in types)
                            {
                                if (t == 8 || t == 9 || t == 10 || t == 14 || t == 30 || t == 31 || t == 32)
                                    laptopChassis = true;
                            }
                        }
                    }
                }
            }
            catch { }

            profile.IsLaptop = hasBattery || laptopChassis;
            profile.FormFactor = profile.IsLaptop ? "Notebook / Laptop" : "Desktop / Torre";

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        string mfg = SafeString(obj["Manufacturer"]).Trim();
                        string prod = SafeString(obj["Product"]).Trim();
                        string mLower = mfg.ToLowerInvariant();
                        if (mLower == "default string" || mLower.Contains("to be filled") || mLower == "none") mfg = "";
                        profile.Motherboard = (mfg + " " + prod).Trim();
                        if (string.IsNullOrEmpty(profile.Motherboard)) profile.Motherboard = "N/D";
                        break;
                    }
                }
            }
            catch { profile.Motherboard = "N/D"; }

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        profile.BiosVersion = SafeString(obj["SMBIOSBIOSVersion"]).Trim();
                        break;
                    }
                }
            }
            catch { profile.BiosVersion = "N/D"; }
        }

        private static void ScanDisplays(HardwareProfile profile)
        {
            try
            {
                Screen[] screens = Screen.AllScreens;
                profile.MonitorCount = screens.Length;
                if (Screen.PrimaryScreen != null)
                {
                    profile.PrimaryResolution = string.Format("{0}x{1}", Screen.PrimaryScreen.Bounds.Width, Screen.PrimaryScreen.Bounds.Height);
                }
            }
            catch { profile.MonitorCount = 1; }

            if (profile.PrimaryGpu != null)
            {
                if (profile.PrimaryGpu.RefreshRateHz > 0) profile.PrimaryRefreshRateHz = profile.PrimaryGpu.RefreshRateHz;
                if (string.IsNullOrEmpty(profile.PrimaryResolution) && !string.IsNullOrEmpty(profile.PrimaryGpu.Resolution))
                    profile.PrimaryResolution = profile.PrimaryGpu.Resolution;
            }
            if (profile.PrimaryRefreshRateHz <= 0) profile.PrimaryRefreshRateHz = 60;
        }

        public static void GetActivePowerPlan(out string guid, out string name)
        {
            guid = "";
            name = "Equilibrado";
            try
            {
                string output = CommandRunner.Run("powercfg", "/getactivescheme", 4000);
                if (!string.IsNullOrEmpty(output))
                {
                    int idx = output.IndexOf(':');
                    if (idx >= 0)
                    {
                        string rest = output.Substring(idx + 1).Trim();
                        int pOpen = rest.IndexOf('(');
                        int pClose = rest.LastIndexOf(')');
                        if (pOpen > 0) guid = rest.Substring(0, pOpen).Trim();
                        if (pOpen >= 0 && pClose > pOpen) name = rest.Substring(pOpen + 1, pClose - pOpen - 1).Trim();
                    }
                }
            }
            catch { }
        }

        public static LiveTelemetry GetLiveTelemetry()
        {
            WarmUpCounters();
            LiveTelemetry t = new LiveTelemetry();
            try
            {
                if (_cpuCounter != null)
                {
                    t.CpuPercent = Math.Round(Math.Min(100.0, Math.Max(0.0, _cpuCounter.NextValue())), 1);
                }
            }
            catch { t.CpuPercent = 0; }

            MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(mem))
            {
                t.RamTotalGb = Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 1);
                t.RamAvailableGb = Math.Round(mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0), 1);
                t.RamUsedGb = Math.Round(t.RamTotalGb - t.RamAvailableGb, 1);
                t.RamPercent = mem.dwMemoryLoad;
            }

            try { t.ProcessCount = Process.GetProcesses().Length; } catch { }
            t.UptimeHours = Math.Round(TimeSpan.FromMilliseconds((uint)Environment.TickCount).TotalHours, 1);

            string pGuid, pName;
            GetActivePowerPlan(out pGuid, out pName);
            t.ActivePowerPlan = pName;

            t.GameModeActive = GameModeEngine.IsActive;
            t.DetectedGame = GameModeEngine.DetectedGameName;
            t.AutoGameDetect = GameModeEngine.AutoDetectEnabled;
            t.IsAdmin = IsRunningAsAdmin();

            int gTemp, gLoad, gFan;
            if (DisplayEngine.TryGetNvidiaGpuTelemetry(out gTemp, out gLoad, out gFan))
            {
                t.GpuTelemetryAvailable = true;
                t.GpuTempC = gTemp;
                t.GpuLoadPercent = gLoad;
                t.GpuFanRpm = gFan;
            }

            t.PendingRebootReasons = Program.GetPendingRebootReasons();
            t.PendingRebootCount = t.PendingRebootReasons.Count;
            t.StartWithWindowsTray = Program.IsStartWithWindowsTrayEnabled();
            t.FpsOverlayActive = FpsOverlayEngine.IsActive;
            t.LiveFps = FpsOverlayEngine.CurrentFps;
            t.SupportErrorCount = SupportEngine.GetErrorCount();
            bool updAvail;
            string updSum;
            UpdateEngine.QuickCheck(out updAvail, out updSum);
            t.UpdateAvailable = updAvail;
            t.UpdateSummary = updSum;

            try
            {
                DriveInfo sysDrive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                t.SystemDriveTotalGb = Math.Round(sysDrive.TotalSize / (1024.0 * 1024.0 * 1024.0), 1);
                t.SystemDriveFreeGb = Math.Round(sysDrive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1);
            }
            catch { }

            return t;
        }

        private static readonly HashSet<string> ProtectedProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "System", "Registry", "smss", "csrss", "wininit", "services", "lsass",
            "winlogon", "fontdrvhost", "dwm", "svchost", "explorer", "Memory Compression",
            "MsMpEng", "NisSrv", "SecurityHealthService", "audiodg", "spoolsv", "Velox", "gg", "sihost", "ctfmon"
        };

        public static List<ProcessUsageItem> GetTopProcesses()
        {
            Dictionary<int, TimeSpan> startCpu = new Dictionary<int, TimeSpan>();
            Process[] snap1 = Process.GetProcesses();
            DateTime t1 = DateTime.UtcNow;

            foreach (Process p in snap1)
            {
                try
                {
                    if (p.Id <= 4) continue;
                    startCpu[p.Id] = p.TotalProcessorTime;
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            System.Threading.Thread.Sleep(320);

            DateTime t2 = DateTime.UtcNow;
            double elapsedMs = Math.Max(50.0, (t2 - t1).TotalMilliseconds);
            int cores = Math.Max(1, Environment.ProcessorCount);

            List<ProcessUsageItem> items = new List<ProcessUsageItem>();
            Process[] snap2 = Process.GetProcesses();

            foreach (Process p in snap2)
            {
                try
                {
                    if (p.Id <= 4) continue;
                    double ramMb = Math.Round(p.WorkingSet64 / (1024.0 * 1024.0), 1);
                    double cpuPct = 0;
                    if (startCpu.ContainsKey(p.Id))
                    {
                        double cpuDeltaMs = (p.TotalProcessorTime - startCpu[p.Id]).TotalMilliseconds;
                        if (cpuDeltaMs > 0)
                            cpuPct = Math.Round(Math.Min(100.0, (cpuDeltaMs / (elapsedMs * cores)) * 100.0), 1);
                    }

                    ProcessUsageItem item = new ProcessUsageItem();
                    item.Pid = p.Id;
                    item.Name = p.ProcessName;
                    try { item.Title = !string.IsNullOrWhiteSpace(p.MainWindowTitle) ? p.MainWindowTitle.Trim() : ""; }
                    catch { item.Title = ""; }
                    item.CpuPercent = cpuPct;
                    item.RamMb = ramMb;
                    item.IsSystemProtected = ProtectedProcessNames.Contains(p.ProcessName) || p.Id == Process.GetCurrentProcess().Id;
                    items.Add(item);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            List<ProcessUsageItem> topRam = items.OrderByDescending(x => x.RamMb).Take(25).ToList();
            List<ProcessUsageItem> topCpu = items.OrderByDescending(x => x.CpuPercent).Take(20).ToList();
            Dictionary<int, ProcessUsageItem> merged = new Dictionary<int, ProcessUsageItem>();
            foreach (ProcessUsageItem x in topRam) merged[x.Pid] = x;
            foreach (ProcessUsageItem x in topCpu) merged[x.Pid] = x;

            return merged.Values
                .OrderByDescending(x => x.RamMb)
                .ToList();
        }

        public static ActionResult KillProcessSafe(int pid)
        {
            if (pid <= 4 || pid == Process.GetCurrentProcess().Id)
                return ActionResult.Fail("Processo protegido do sistema não pode ser encerrado.");
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (ProtectedProcessNames.Contains(p.ProcessName))
                        return ActionResult.Fail("'" + p.ProcessName + "' é um processo crítico do Windows e está protegido.");
                    string name = p.ProcessName;
                    p.Kill();
                    AuditLogger.Log("PROCESSO", name + " (PID " + pid + ")", "Processo encerrado pelo Monitor gg", true);
                    return ActionResult.Ok("Processo '" + name + "' finalizado com sucesso!");
                }
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Não foi possível finalizar o processo: " + ex.Message);
            }
        }

        public static int ReadDword(RegistryKey root, string subKey, string valueName, int defaultValue)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey))
                {
                    if (k == null) return defaultValue;
                    object val = k.GetValue(valueName);
                    if (val == null) return defaultValue;
                    return Convert.ToInt32(val);
                }
            }
            catch { return defaultValue; }
        }

        public static string ReadString(RegistryKey root, string subKey, string valueName, string defaultValue)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey))
                {
                    if (k == null) return defaultValue;
                    object val = k.GetValue(valueName);
                    return val != null ? val.ToString() : defaultValue;
                }
            }
            catch { return defaultValue; }
        }

        private static string SafeString(object val)
        {
            return val != null ? val.ToString() : "";
        }

        private static int SafeInt(object val)
        {
            if (val == null) return 0;
            try { return Convert.ToInt32(val); } catch { return 0; }
        }

        private static ulong SafeULong(object val)
        {
            if (val == null) return 0;
            try { return Convert.ToUInt64(val); } catch { return 0; }
        }
    }

    public static class CommandRunner
    {
        public static string Run(string fileName, string arguments, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    System.Text.StringBuilder outSb = new System.Text.StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outSb) outSb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                    }
                    else
                    {
                        p.WaitForExit();
                    }
                    return outSb.ToString();
                }
            }
            catch { return ""; }
        }

        public static int RunWithExitCode(string fileName, string arguments, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    System.Text.StringBuilder outSb = new System.Text.StringBuilder();
                    System.Text.StringBuilder errSb = new System.Text.StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outSb) outSb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errSb) errSb.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    bool exited = p.WaitForExit(timeoutMs);
                    if (!exited)
                    {
                        try { p.Kill(); } catch { }
                    }
                    else
                    {
                        p.WaitForExit();
                    }
                    output = (outSb.ToString() + "\n" + errSb.ToString()).Trim();
                    return exited ? p.ExitCode : -1;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }
    }
}

