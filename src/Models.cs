using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace VeloxOptimizer
{
    public static class JsonHelper
    {
        public static string Serialize(object obj)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            return serializer.Serialize(obj);
        }

        public static T Deserialize<T>(string json)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            return serializer.Deserialize<T>(json);
        }
    }

    public class CpuInfo
    {
        public string Name { get; set; }
        public string Vendor { get; set; }
        public int Cores { get; set; }
        public int Threads { get; set; }
        public int MaxClockMhz { get; set; }
        public int L3CacheKb { get; set; }
        public bool IsRyzen { get; set; }
        public bool IsRyzenX3D { get; set; }
        public bool IsIntelHybrid { get; set; }
        public string Architecture { get; set; }
    }

    public class GpuInfo
    {
        public string Name { get; set; }
        public string Vendor { get; set; }
        public double VramGb { get; set; }
        public string DriverVersion { get; set; }
        public string DriverDate { get; set; }
        public int DriverAgeDays { get; set; }
        public bool IsDedicated { get; set; }
        public int RefreshRateHz { get; set; }
        public string Resolution { get; set; }
        public string PnpDeviceId { get; set; }
        public string VideoProcessor { get; set; }
        public bool IsBasicDriver { get; set; }
    }

    public class RamInfo
    {
        public double TotalGb { get; set; }
        public int StickCount { get; set; }
        public int SpeedMhz { get; set; }
        public string Generation { get; set; }
        public string ChannelMode { get; set; }
        public string Manufacturer { get; set; }
        public bool PossiblyMissingXmp { get; set; }
    }

    public class DiskInfo
    {
        public string Model { get; set; }
        public string MediaType { get; set; }
        public string BusType { get; set; }
        public double SizeGb { get; set; }
        public bool IsSystemDrive { get; set; }
    }

    public class VolumeInfo
    {
        public string Letter { get; set; }
        public string Label { get; set; }
        public double TotalGb { get; set; }
        public double FreeGb { get; set; }
        public double UsedPercent { get; set; }
    }

    public class NetworkAdapterInfo
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string InterfaceGuid { get; set; }
        public string Type { get; set; }
        public long SpeedMbps { get; set; }
        public string IpAddress { get; set; }
        public List<string> DnsServers { get; set; }
        public bool IsDhcpDns { get; set; }

        public NetworkAdapterInfo()
        {
            DnsServers = new List<string>();
        }
    }

    public class OsInfo
    {
        public string Name { get; set; }
        public string DisplayVersion { get; set; }
        public int BuildNumber { get; set; }
        public bool IsWindows11 { get; set; }
        public string Architecture { get; set; }
        public bool IsAdmin { get; set; }
        public string ActivePowerPlanName { get; set; }
        public string ActivePowerPlanGuid { get; set; }
        public bool HagsEnabled { get; set; }
        public bool GameModeEnabled { get; set; }
        public bool VbsEnabled { get; set; }
        public bool TrimEnabled { get; set; }
        public bool MemoryCompressionEnabled { get; set; }
    }

    public class HardwareProfile
    {
        public CpuInfo Cpu { get; set; }
        public List<GpuInfo> Gpus { get; set; }
        public GpuInfo PrimaryGpu { get; set; }
        public RamInfo Ram { get; set; }
        public List<DiskInfo> Disks { get; set; }
        public List<VolumeInfo> Volumes { get; set; }
        public NetworkAdapterInfo Network { get; set; }
        public OsInfo Os { get; set; }
        public bool IsLaptop { get; set; }
        public string FormFactor { get; set; }
        public string Motherboard { get; set; }
        public string BiosVersion { get; set; }
        public int MonitorCount { get; set; }
        public int PrimaryRefreshRateHz { get; set; }
        public string PrimaryResolution { get; set; }
        public bool HasNvme { get; set; }
        public bool HasSsd { get; set; }
        public bool HasHdd { get; set; }
        public bool HasDedicatedGpu { get; set; }
        public int StartupItemCount { get; set; }
        public double EstimatedJunkMb { get; set; }
        public string ScanTimestamp { get; set; }

        public HardwareProfile()
        {
            Gpus = new List<GpuInfo>();
            Disks = new List<DiskInfo>();
            Volumes = new List<VolumeInfo>();
        }
    }

    public class PillarScore
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public int Score { get; set; }
        public string Status { get; set; }
    }

    public class SetupRecommendation
    {
        public string Id { get; set; }
        public string TweakId { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string ReasonForSetup { get; set; }
        public string Impact { get; set; }
        public string Safety { get; set; }
        public string Status { get; set; }
        public bool IsActionable { get; set; }
        public bool IsApplied { get; set; }
        public string ActionType { get; set; }
        public string ManualGuide { get; set; }
    }

    public class SetupAnalysis
    {
        public string ProfileTitle { get; set; }
        public string ProfileTier { get; set; }
        public string ProfileSubtitle { get; set; }
        public string AiVerdict { get; set; }
        public int OverallScore { get; set; }
        public int PotentialScore { get; set; }
        public int AppliedRecommendations { get; set; }
        public int PendingRecommendations { get; set; }
        public List<PillarScore> Pillars { get; set; }
        public List<string> Strengths { get; set; }
        public List<string> Bottlenecks { get; set; }
        public List<SetupRecommendation> Recommendations { get; set; }

        public SetupAnalysis()
        {
            Pillars = new List<PillarScore>();
            Strengths = new List<string>();
            Bottlenecks = new List<string>();
            Recommendations = new List<SetupRecommendation>();
        }
    }

    public class TweakItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public string TechnicalDetails { get; set; }
        public string ImpactTag { get; set; }
        public string Safety { get; set; }
        public bool RequiresAdmin { get; set; }
        public bool IsApplied { get; set; }
        public bool RecommendedForSetup { get; set; }
        public string SetupNote { get; set; }
        public string CurrentValueText { get; set; }
    }

    public class LiveTelemetry
    {
        public double CpuPercent { get; set; }
        public double RamPercent { get; set; }
        public double RamUsedGb { get; set; }
        public double RamTotalGb { get; set; }
        public double RamAvailableGb { get; set; }
        public int ProcessCount { get; set; }
        public double UptimeHours { get; set; }
        public string ActivePowerPlan { get; set; }
        public bool GameModeActive { get; set; }
        public string DetectedGame { get; set; }
        public bool AutoGameDetect { get; set; }
        public double SystemDriveFreeGb { get; set; }
        public double SystemDriveTotalGb { get; set; }
        public bool IsAdmin { get; set; }
        public bool GpuTelemetryAvailable { get; set; }
        public int GpuTempC { get; set; }
        public int GpuLoadPercent { get; set; }
        public int GpuFanRpm { get; set; }
        public int PendingRebootCount { get; set; }
        public List<string> PendingRebootReasons { get; set; }
        public bool StartWithWindowsTray { get; set; }
        public bool FpsOverlayActive { get; set; }
        public int LiveFps { get; set; }
        public int SupportErrorCount { get; set; }
        public bool UpdateAvailable { get; set; }
        public string UpdateSummary { get; set; }
    }

    public class JunkCategory
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string PathDisplay { get; set; }
        public double SizeMb { get; set; }
        public int FileCount { get; set; }
        public bool SafeByDefault { get; set; }
    }

    public class StartupAppItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Command { get; set; }
        public string Location { get; set; }
        public bool Enabled { get; set; }
        public string ImpactEstimate { get; set; }
    }

    public class UwpAppItem
    {
        public string PackageName { get; set; }
        public string DisplayName { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public bool SafeToRemove { get; set; }
        public bool IsProvisioned { get; set; }
        public double ResidualMb { get; set; }
    }

    public class DebloatProgress
    {
        public bool Active { get; set; }
        public bool Completed { get; set; }
        public int Percent { get; set; }
        public int RemovedCount { get; set; }
        public int TotalCount { get; set; }
        public int TracesDeleted { get; set; }
        public double FreedMb { get; set; }
        public string StatusText { get; set; }
    }

    public class DnsProviderResult
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Tagline { get; set; }
        public string Primary { get; set; }
        public string Secondary { get; set; }
        public int LatencyMs { get; set; }
        public bool Reachable { get; set; }
        public bool IsCurrent { get; set; }
        public bool IsFastest { get; set; }
    }

    public class AuditEntry
    {
        public string Timestamp { get; set; }
        public string Action { get; set; }
        public string Target { get; set; }
        public string Details { get; set; }
        public bool Success { get; set; }
    }

    public class RestorePointItem
    {
        public int SequenceNumber { get; set; }
        public string Description { get; set; }
        public string CreationTime { get; set; }
    }

    public class TimerResolutionInfo
    {
        public double MinMs { get; set; }
        public double MaxMs { get; set; }
        public double CurrentMs { get; set; }
        public bool BoostActive { get; set; }
    }

    public class InputStatusResponse
    {
        public TimerResolutionInfo Timer { get; set; }
        public List<TweakItem> Tweaks { get; set; }
        public string ActivePowerPlan { get; set; }
        public int AppliedCount { get; set; }
        public int TotalCount { get; set; }

        public InputStatusResponse()
        {
            Tweaks = new List<TweakItem>();
        }
    }

    public class GameSettingTip
    {
        public string Setting { get; set; }
        public string RecommendedValue { get; set; }
        public string Reason { get; set; }
    }

    public class DetectedGameProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Genre { get; set; }
        public string Launcher { get; set; }
        public bool IsInstalled { get; set; }
        public bool IsRunning { get; set; }
        public string InstallDir { get; set; }
        public string ExePath { get; set; }
        public string ExeName { get; set; }
        public string TargetFpsAdvice { get; set; }
        public string ZeroInputLagSummary { get; set; }
        public string LaunchOptions { get; set; }
        public List<GameSettingTip> InGameSettings { get; set; }
        public bool GpuPrefApplied { get; set; }
        public bool FsoDisabled { get; set; }
        public bool IfeoHighPriority { get; set; }
        public bool ProfileApplied { get; set; }

        public DetectedGameProfile()
        {
            InGameSettings = new List<GameSettingTip>();
        }
    }

    public class ProcessUsageItem
    {
        public int Pid { get; set; }
        public string Name { get; set; }
        public string Title { get; set; }
        public double CpuPercent { get; set; }
        public double RamMb { get; set; }
        public bool IsSystemProtected { get; set; }
    }

    public class DisplayModeOption
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public string Label { get; set; }
        public List<int> RefreshRates { get; set; }

        public DisplayModeOption()
        {
            RefreshRates = new List<int>();
        }
    }

    public class MonitorInfo
    {
        public string DeviceName { get; set; }
        public string FriendlyName { get; set; }
        public string AdapterName { get; set; }
        public bool IsPrimary { get; set; }
        public int CurrentWidth { get; set; }
        public int CurrentHeight { get; set; }
        public int CurrentHz { get; set; }
        public int MaxWidth { get; set; }
        public int MaxHeight { get; set; }
        public int MaxHz { get; set; }
        public bool IsAtMaxResolution { get; set; }
        public bool IsAtMaxHz { get; set; }
        public List<DisplayModeOption> Modes { get; set; }

        public MonitorInfo()
        {
            Modes = new List<DisplayModeOption>();
        }
    }

    public class DisplayColorState
    {
        public bool VibranceSupported { get; set; }
        public int VibrancePercent { get; set; }
        public double Gamma { get; set; }
        public int Brightness { get; set; }
        public int Contrast { get; set; }
        public int Warmth { get; set; }
        public string ActivePreset { get; set; }
        public bool ColorLockEnabled { get; set; }
        public bool CalibrationLoaderDisabled { get; set; }
        public bool GdiGammaRangeUnlocked { get; set; }
        public bool HardwareLutMatched { get; set; }
        public int ReapplyCount { get; set; }
    }

    public class DisplayStatusResponse
    {
        public List<MonitorInfo> Monitors { get; set; }
        public DisplayColorState Color { get; set; }
        public List<TweakItem> Tweaks { get; set; }

        public DisplayStatusResponse()
        {
            Monitors = new List<MonitorInfo>();
            Tweaks = new List<TweakItem>();
        }
    }

    public class ManagedServiceItem
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Category { get; set; }
        public string Tier { get; set; }
        public string Description { get; set; }
        public string WarningNote { get; set; }
        public string CurrentStatus { get; set; }
        public string StartMode { get; set; }
        public string RecommendedMode { get; set; }
        public bool IsOptimized { get; set; }
        public bool SafeForThisSetup { get; set; }
    }

    public class ServicesStatusResponse
    {
        public int TotalProcesses { get; set; }
        public int SvchostProcesses { get; set; }
        public string ProcessHealthLabel { get; set; }
        public string ProcessHealthAdvice { get; set; }
        public bool SvchostGrouped { get; set; }
        public bool SvchostNeedsReboot { get; set; }
        public int SvchostThresholdKb { get; set; }
        public bool BackgroundAppsDisabled { get; set; }
        public bool EdgeBackgroundDisabled { get; set; }
        public bool TelemetryTasksDisabled { get; set; }
        public int OptimizedServicesCount { get; set; }
        public int TotalManagedServices { get; set; }
        public int RunningManagedServices { get; set; }
        public List<ManagedServiceItem> Services { get; set; }

        public ServicesStatusResponse()
        {
            Services = new List<ManagedServiceItem>();
        }
    }

    public class OptimizationProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Badge { get; set; }
        public string Accent { get; set; }
        public bool IsBuiltIn { get; set; }
        public bool ApplySetupTweaks { get; set; }
        public bool ApplyInputZeroLag { get; set; }
        public string ServicesTier { get; set; } // "none", "basico", "recomendado", "competitivo"
        public bool GroupSvchost { get; set; }
        public bool DisableBgApps { get; set; }
        public string ColorPreset { get; set; } // "none", "padrao", "fps", "vivid", "night"
        public bool EnableTimer05ms { get; set; }
    }

    public class ProfilesResponse
    {
        public string ActiveProfileId { get; set; }
        public List<OptimizationProfile> Profiles { get; set; }

        public ProfilesResponse()
        {
            Profiles = new List<OptimizationProfile>();
        }
    }

    public class GpuDriverReport
    {
        public string GpuName { get; set; }
        public string Vendor { get; set; }
        public string ModelFamily { get; set; }
        public string MatchedModelName { get; set; }
        public string PnpDeviceId { get; set; }
        public string ShortHardwareId { get; set; }
        public string FullHardwareId { get; set; }
        public string VendorId { get; set; }
        public string DeviceId { get; set; }
        public string SubsysId { get; set; }
        public double VramGb { get; set; }
        public string FormFactor { get; set; }
        public bool IsDedicated { get; set; }
        public bool IsBasicDriver { get; set; }
        public string RawDriverVersion { get; set; }
        public string FriendlyVersion { get; set; }
        public string DriverDate { get; set; }
        public int DriverAgeDays { get; set; }
        public string InstallMode { get; set; } // "Driver-Only (Limpo)", "Driver-Only + Painel", "Suite Completa"
        public bool IsDriverOnly { get; set; }
        public bool HasControlPanel { get; set; }
        public bool HasBloatSuite { get; set; }
        public bool NvApiAvailable { get; set; }
        public double ShaderCacheMb { get; set; }
        public string OfficialPortalUrl { get; set; }
        // Online check fields
        public bool OnlineChecked { get; set; }
        public string LatestVersion { get; set; }
        public string LatestDriverName { get; set; }
        public string LatestReleaseDate { get; set; }
        public string LatestFileSize { get; set; }
        public string LatestDownloadUrl { get; set; }
        public string LatestCatalogUpdateId { get; set; }
        public string LatestSource { get; set; }
        public string LatestDetailsUrl { get; set; }
        public string LatestReleaseSummary { get; set; }
        public bool UpdateAvailable { get; set; }
        public string OnlineStatusMessage { get; set; }
    }

    public class DetectedGpuOption
    {
        public string Name { get; set; }
        public string Vendor { get; set; }
        public string ModelFamily { get; set; }
        public double VramGb { get; set; }
        public string PnpDeviceId { get; set; }
        public string ShortHardwareId { get; set; }
        public string FriendlyVersion { get; set; }
        public string DriverDate { get; set; }
        public bool IsDedicated { get; set; }
        public bool IsPrimary { get; set; }
        public bool IsBasicDriver { get; set; }
    }

    public class SystemDriverItem
    {
        public string DeviceName { get; set; }
        public string Category { get; set; }
        public string Provider { get; set; }
        public string Version { get; set; }
        public string RawVersion { get; set; }
        public string HardwareId { get; set; }
        public string FullHardwareId { get; set; }
        public string InfName { get; set; }
        public string Date { get; set; }
        public int AgeDays { get; set; }
        public string Status { get; set; }
    }

    public class PciMsiDeviceItem
    {
        public string DeviceName { get; set; }
        public string Category { get; set; }
        public string PnpDeviceId { get; set; }
        public bool MsiSupported { get; set; }
        public int Priority { get; set; } // 0=Undefined, 1=Low, 2=Normal, 3=High
        public string PriorityLabel { get; set; }
    }

    public class WmiAutologgerItem
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public bool Enabled { get; set; }
    }

    public class AudioStatusResponse
    {
        public bool EqualizerApoInstalled { get; set; }
        public bool LoudMaxInstalled { get; set; }
        public bool PresetsInstalled { get; set; }
        public bool LocalInstallerAvailable { get; set; }
        public string ActiveProfile { get; set; }
        public bool AudioIsolated { get; set; }
        public bool AudioServiceRunning { get; set; }
        public string GameModeAudioProfile { get; set; }
        public double CustomPreampDb { get; set; }
    }

    public class CatalogDriverItem
    {
        public string UpdateId { get; set; }
        public string Title { get; set; }
        public string Version { get; set; }
        public string Date { get; set; }
        public string TargetOs { get; set; }
        public string SizeText { get; set; }
        public string DeviceName { get; set; }
        public string HardwareId { get; set; }
        public string InstalledVersion { get; set; }
        public bool IsNewer { get; set; }
    }

    public class PendingDriverUpdateItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Manufacturer { get; set; }
        public string DriverClass { get; set; }
        public string VersionDate { get; set; }
    }

    public class DriverDownloadProgress
    {
        public bool Active { get; set; }
        public bool Completed { get; set; }
        public bool Failed { get; set; }
        public bool Cancelled { get; set; }
        public string Mode { get; set; } // "gpu_exe", "whql_cab", "windows_update"
        public string Stage { get; set; } // "idle", "preparing", "downloading", "extracting", "installing", "verifying", "completed", "failed", "cancelled"
        public string StageLabel { get; set; }
        public int Percent { get; set; }
        public int DownloadPercent { get; set; }
        public int InstallPercent { get; set; }
        public bool HasKnownTotalSize { get; set; }
        public double DownloadedMb { get; set; }
        public double TotalMb { get; set; }
        public double SpeedMbPerSec { get; set; }
        public int EtaSeconds { get; set; }
        public string CurrentItemName { get; set; }
        public int CurrentItemIndex { get; set; }
        public int TotalItems { get; set; }
        public string FilePath { get; set; }
        public string StatusText { get; set; }
        public bool CanCancel { get; set; }
        public bool CanLaunchFile { get; set; }
        public List<string> StepLogs { get; set; }

        public DriverDownloadProgress()
        {
            StepLogs = new List<string>();
        }
    }

    public class DriverScanProgress
    {
        public bool Active { get; set; }
        public int Percent { get; set; }
        public string StageText { get; set; }
        public string CurrentTarget { get; set; }
        public int ScannedCount { get; set; }
        public int TotalCount { get; set; }
        public int FoundCount { get; set; }
    }

    public class DriversStatusResponse
    {
        public GpuDriverReport Gpu { get; set; }
        public List<DetectedGpuOption> DetectedGpus { get; set; }
        public List<TweakItem> DriverOnlyTweaks { get; set; }
        public List<SystemDriverItem> SystemDrivers { get; set; }
        public List<PendingDriverUpdateItem> PendingWindowsUpdates { get; set; }
        public List<CatalogDriverItem> CatalogUpdates { get; set; }
        public string WindowsUpdateStatus { get; set; }
        public bool WindowsUpdateBlocked { get; set; }
        public bool HasSdio { get; set; }
        public bool HasNvCleanstall { get; set; }
        public DriverDownloadProgress Download { get; set; }
        public DriverScanProgress ScanProgress { get; set; }

        public DriversStatusResponse()
        {
            DetectedGpus = new List<DetectedGpuOption>();
            DriverOnlyTweaks = new List<TweakItem>();
            SystemDrivers = new List<SystemDriverItem>();
            PendingWindowsUpdates = new List<PendingDriverUpdateItem>();
            CatalogUpdates = new List<CatalogDriverItem>();
        }
    }

    public class GgosAntiCheatStatus
    {
        public string DepNxMode { get; set; }
        public bool CfgEnabled { get; set; }
        public string MitigationProfile { get; set; }
        public bool VbsEnabled { get; set; }
        public bool HvciEnabled { get; set; }
        public bool HypervisorAuto { get; set; }
        public bool VbsRunning { get; set; }
        public bool TpmServiceReady { get; set; }
        public bool SecureBootEnabled { get; set; }
        public bool UacEnabled { get; set; }
        public bool IsGgosDetected { get; set; }
        public string OemModel { get; set; }
        public bool SupportDirExists { get; set; }
        public bool SetupDirExists { get; set; }
        public bool DevconAvailable { get; set; }
    }

    public class GgosBootState
    {
        public string Win32PriorityHex { get; set; }
        public bool UsePlatformTick { get; set; }
        public string TscSyncPolicy { get; set; }
        public string BootMenuPolicy { get; set; }
        public string TcpAutotuning { get; set; }
    }

    public class GgosToggleItem
    {
        public string Id { get; set; }
        public string Group { get; set; }
        public string Category { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string TechNote { get; set; }
        public string StatusText { get; set; }
        public bool IsActive { get; set; }
        public string ActiveLabel { get; set; }
        public string InactiveLabel { get; set; }
        public bool RequiresReboot { get; set; }
        public string Safety { get; set; }
    }

    public class GgosToolItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public string Path { get; set; }
        public string Url { get; set; }
        public bool Exists { get; set; }
        public bool CanRunAsTi { get; set; }
    }

    public class GgosStatusResponse
    {
        public GgosAntiCheatStatus AntiCheat { get; set; }
        public GgosBootState Boot { get; set; }
        public List<GgosToggleItem> Features { get; set; }
        public List<GgosToggleItem> Advanced { get; set; }
        public List<GgosToggleItem> UiTweaks { get; set; }
        public bool NetflixPatchActive { get; set; }
        public List<GgosToolItem> SetupItems { get; set; }
        public List<GgosToolItem> OptTools { get; set; }

        public GgosStatusResponse()
        {
            Features = new List<GgosToggleItem>();
            Advanced = new List<GgosToggleItem>();
            UiTweaks = new List<GgosToggleItem>();
            SetupItems = new List<GgosToolItem>();
            OptTools = new List<GgosToolItem>();
        }
    }

    public class ActionResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public object Data { get; set; }

        public static ActionResult Ok(string message, object data = null)
        {
            ActionResult r = new ActionResult();
            r.Success = true;
            r.Message = message;
            r.Data = data;
            return r;
        }

        public static ActionResult Fail(string message, object data = null)
        {
            ActionResult r = new ActionResult();
            r.Success = false;
            r.Message = message;
            r.Data = data;
            return r;
        }
    }

    public class AppSettings
    {
        public string Theme { get; set; }
        public bool StartWithWindows { get; set; }
        public bool StartMinimizedToTray { get; set; }
        public bool AutoTimer05Ms { get; set; }
        public bool EnableAnimations { get; set; }
        public bool CompactMode { get; set; }
        public bool AmbientGlow { get; set; }
        public bool ShowToasts { get; set; }
        public int TelemetryIntervalMs { get; set; }
        public string DefaultStartView { get; set; }
    }

    public class FpsOverlayConfig
    {
        public bool AutoStart { get; set; }
        public string Position { get; set; }
        public string Layout { get; set; }
        public string Scale { get; set; }
        public string AccentColor { get; set; }
        public int OpacityPercent { get; set; }
        public bool ShowFrameTime { get; set; }
        public bool ShowLow1Percent { get; set; }
        public bool ShowGpu { get; set; }
        public bool ShowCpuRam { get; set; }
        public bool ShowProcessName { get; set; }
        public bool HotkeyEnabled { get; set; }
    }

    public class FpsOverlayStatus
    {
        public bool Active { get; set; }
        public bool EtwRunning { get; set; }
        public bool IsAdmin { get; set; }
        public int Fps { get; set; }
        public double FrameTimeMs { get; set; }
        public int Low1PercentFps { get; set; }
        public string ActiveProcess { get; set; }
        public string Source { get; set; }
        public bool FseBypassBlockingOverlay { get; set; }
        public FpsOverlayConfig Config { get; set; }
    }

    public class ErrorLogEntry
    {
        public string Id { get; set; }
        public string Timestamp { get; set; }
        public string Level { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public string Details { get; set; }
        public string OsVersion { get; set; }
        public string AppVersion { get; set; }
    }

    public class SupportCheckItem
    {
        public string Name { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
    }

    public class UpdateStatusInfo
    {
        public string CurrentVersion { get; set; }
        public string BuildTimestamp { get; set; }
        public bool UpdateAvailable { get; set; }
        public string UpdateMode { get; set; }
        public string Summary { get; set; }
        public bool HasLocalSource { get; set; }
        public string UpdateUrl { get; set; }
        public string LatestRemoteVersion { get; set; }
        public string ReleaseUrl { get; set; }
        public string ReleaseNotes { get; set; }
        public string SiteUrl { get; set; }
        public string RepoUrl { get; set; }
    }
}

