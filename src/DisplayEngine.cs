using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class DisplayEngine
    {
        // === WIN32 DISPLAY MODE P/INVOKE ===
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int CDS_UPDATEREGISTRY = 0x01;
        private const int CDS_TEST = 0x02;
        private const int DISP_CHANGE_SUCCESSFUL = 0;
        private const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1;
        private const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;
        private const int DM_BITSPERPEL = 0x40000;
        private const int DM_PELSWIDTH = 0x80000;
        private const int DM_PELSHEIGHT = 0x100000;
        private const int DM_DISPLAYFREQUENCY = 0x400000;
        private const int DISP_CHANGE_RESTART = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAMP
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Red;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Green;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Blue;
        }

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplaySettingsEx(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

        [DllImport("gdi32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr CreateDC(string lpszDriver, string lpszDevice, string lpszOutput, IntPtr lpInitData);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool SetDeviceGammaRamp(IntPtr hDC, ref RAMP lpRamp);

        [DllImport("gdi32.dll")]
        private static extern bool GetDeviceGammaRamp(IntPtr hDC, ref RAMP lpRamp);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LoadLibrary(string dllToLoad);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procedureName);

        // === NVAPI DYNAMIC BINDING (DIGITAL VIBRANCE FOR NVIDIA) ===
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr NvQueryInterfaceDelegate(uint id);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NvInitializeDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NvEnumDisplayHandleDelegate(uint thisEnum, out IntPtr pNvDispHandle);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NvGetDvcInfoDelegate(IntPtr hNvDisplay, uint outputId, ref NV_DISPLAY_DVC_INFO pDVCInfo);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NvSetDvcLevelDelegate(IntPtr hNvDisplay, uint outputId, int level);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NvEnumPhysicalGpusDelegate([Out] IntPtr[] gpuHandles, out uint gpuCount);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NvGetThermalSettingsDelegate(IntPtr hPhysicalGpu, uint sensorIndex, ref NV_GPU_THERMAL_SETTINGS pThermalSettings);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NvGetDynamicPstatesDelegate(IntPtr hPhysicalGpu, ref NV_GPU_DYNAMIC_PSTATES_INFO_EX pDynamicPstatesInfoEx);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NvGetTachReadingDelegate(IntPtr hPhysicalGpu, out uint pValue);

        [StructLayout(LayoutKind.Sequential)]
        private struct NV_DISPLAY_DVC_INFO
        {
            public uint version;
            public int currentLevel;
            public int minLevel;
            public int maxLevel;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NV_THERMAL_SENSOR
        {
            public int controller;
            public int defaultMinTemp;
            public int defaultMaxTemp;
            public int currentTemp;
            public int target;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NV_GPU_THERMAL_SETTINGS
        {
            public uint version;
            public uint count;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
            public NV_THERMAL_SENSOR[] sensor;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NV_PSTATE_UTIL
        {
            public uint bIsPresent;
            public uint percentage;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NV_GPU_DYNAMIC_PSTATES_INFO_EX
        {
            public uint version;
            public uint flags;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
            public NV_PSTATE_UTIL[] utilization;
        }

        private static bool _nvTried = false;
        private static bool _nvReady = false;
        private static NvEnumDisplayHandleDelegate _nvEnumDisplay;
        private static NvGetDvcInfoDelegate _nvGetDvc;
        private static NvSetDvcLevelDelegate _nvSetDvc;
        private static NvEnumPhysicalGpusDelegate _nvEnumGpus;
        private static NvGetThermalSettingsDelegate _nvGetThermal;
        private static NvGetDynamicPstatesDelegate _nvGetPstates;
        private static NvGetTachReadingDelegate _nvGetTach;
        private static IntPtr _nvPrimaryGpu = IntPtr.Zero;

        // Track current LUT color state in memory (persisted to data/display_color.json)
        private static readonly object _colorLockObj = new object();
        private static bool _colorLoaded = false;
        private static double _curGamma = 1.0;
        private static int _curBrightness = 0;
        private static int _curContrast = 100;
        private static int _curWarmth = 0;
        private static int _curVibrance = 50;
        private static string _activePreset = "Padrão";
        private static bool _colorLockEnabled = false;
        private static bool _hasTargetRamp = false;
        private static RAMP _targetRamp;
        private static int _reapplyCount = 0;
        private static bool _calibChecked = false;
        private static bool _calibDisabledCache = false;
        private static System.Threading.Timer _colorWatchdog = null;
        private static bool _eventsHooked = false;

        private static string ColorConfigPath
        {
            get
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                return System.IO.Path.Combine(dir, "display_color.json");
            }
        }

        private static bool IsNonDefaultColor()
        {
            return Math.Abs(_curGamma - 1.0) > 0.005 || _curBrightness != 0 || _curContrast != 100 || _curWarmth != 0 || _curVibrance != 50;
        }

        private static bool IsNonDefaultLut()
        {
            return Math.Abs(_curGamma - 1.0) > 0.005 || _curBrightness != 0 || _curContrast != 100 || _curWarmth != 0;
        }

        private static void EnsureColorStateLoaded()
        {
            lock (_colorLockObj)
            {
                if (_colorLoaded) return;
                _colorLoaded = true;
                try
                {
                    if (!System.IO.File.Exists(ColorConfigPath)) return;
                    string json = System.IO.File.ReadAllText(ColorConfigPath, Encoding.UTF8);
                    Dictionary<string, object> d = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                    if (d == null) return;
                    if (d.ContainsKey("gamma") && d["gamma"] != null) _curGamma = Convert.ToDouble(d["gamma"], System.Globalization.CultureInfo.InvariantCulture);
                    if (d.ContainsKey("brightness") && d["brightness"] != null) _curBrightness = Convert.ToInt32(d["brightness"]);
                    if (d.ContainsKey("contrast") && d["contrast"] != null) _curContrast = Convert.ToInt32(d["contrast"]);
                    if (d.ContainsKey("warmth") && d["warmth"] != null) _curWarmth = Convert.ToInt32(d["warmth"]);
                    if (d.ContainsKey("vibrance") && d["vibrance"] != null) _curVibrance = Convert.ToInt32(d["vibrance"]);
                    if (d.ContainsKey("preset") && d["preset"] != null) _activePreset = d["preset"].ToString();
                    if (d.ContainsKey("colorLock") && d["colorLock"] != null) _colorLockEnabled = Convert.ToBoolean(d["colorLock"]);
                    else _colorLockEnabled = IsNonDefaultColor();

                    _targetRamp = BuildGammaRamp(_curGamma, _curBrightness, _curContrast, _curWarmth);
                    _hasTargetRamp = true;
                }
                catch { }
            }
        }

        private static void SaveColorState()
        {
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["gamma"] = _curGamma;
                d["brightness"] = _curBrightness;
                d["contrast"] = _curContrast;
                d["warmth"] = _curWarmth;
                d["vibrance"] = _curVibrance;
                d["preset"] = _activePreset;
                d["colorLock"] = _colorLockEnabled;
                System.IO.File.WriteAllText(ColorConfigPath, JsonHelper.Serialize(d), Encoding.UTF8);
            }
            catch { }
        }

        public static void Initialize()
        {
            EnsureColorStateLoaded();
            HookDisplayEvents();
            StartColorWatchdog();

            // Reapply saved color profile automatically on startup / Windows boot
            if (_colorLockEnabled && IsNonDefaultColor())
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        EnsureWindowsColorPersistence(true);
                        ReapplySavedColorSilent(false);
                    }
                    catch { }
                });
            }
        }

        public static void Shutdown()
        {
            try
            {
                if (_colorWatchdog != null)
                {
                    _colorWatchdog.Dispose();
                    _colorWatchdog = null;
                }
                if (_eventsHooked)
                {
                    SystemEvents.DisplaySettingsChanged -= OnSystemDisplayEvent;
                    SystemEvents.SessionSwitch -= OnSessionSwitchEvent;
                    SystemEvents.PowerModeChanged -= OnPowerModeEvent;
                    _eventsHooked = false;
                }
            }
            catch { }
        }

        private static void HookDisplayEvents()
        {
            if (_eventsHooked) return;
            try
            {
                SystemEvents.DisplaySettingsChanged += OnSystemDisplayEvent;
                SystemEvents.SessionSwitch += OnSessionSwitchEvent;
                SystemEvents.PowerModeChanged += OnPowerModeEvent;
                _eventsHooked = true;
            }
            catch { }
        }

        private static void OnSystemDisplayEvent(object sender, EventArgs e)
        {
            ScheduleReapplyBurst();
        }

        private static void OnSessionSwitchEvent(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.SessionLogon || e.Reason == SessionSwitchReason.ConsoleConnect)
                ScheduleReapplyBurst();
        }

        private static void OnPowerModeEvent(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) ScheduleReapplyBurst();
        }

        private static void ScheduleReapplyBurst()
        {
            if (!_colorLockEnabled || !IsNonDefaultColor()) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Thread.Sleep(500);
                    if (_colorLockEnabled && IsNonDefaultColor()) ReapplySavedColorSilent(true);
                    Thread.Sleep(1400);
                    if (_colorLockEnabled && IsNonDefaultColor() && !DoesHardwareLutMatchTarget()) ReapplySavedColorSilent(true);
                }
                catch { }
            });
        }

        private static void StartColorWatchdog()
        {
            if (_colorWatchdog != null) return;
            _colorWatchdog = new System.Threading.Timer(delegate
            {
                try
                {
                    if (!_colorLockEnabled || !IsNonDefaultColor()) return;
                    bool needLut = IsNonDefaultLut() && !DoesHardwareLutMatchTarget();
                    bool needVib = false;
                    if (_curVibrance > 50)
                    {
                        int liveVib = ReadLiveNvidiaVibrance();
                        if (liveVib >= 50 && Math.Abs(liveVib - _curVibrance) >= 3) needVib = true;
                    }
                    if (needLut || needVib)
                    {
                        ReapplySavedColorSilent(true);
                    }
                }
                catch { }
            }, null, 3000, 3000);
        }

        public static void ReapplySavedColorSilent(bool countAsRecovery)
        {
            lock (_colorLockObj)
            {
                EnsureColorStateLoaded();
                if (!_hasTargetRamp)
                {
                    _targetRamp = BuildGammaRamp(_curGamma, _curBrightness, _curContrast, _curWarmth);
                    _hasTargetRamp = true;
                }
                RAMP rampCopy = _targetRamp;
                int applied = ApplyRampToMonitors(ref rampCopy);
                if (_curVibrance >= 50)
                {
                    EnsureNvApi();
                    if (_nvReady) SetNvidiaVibranceInternal(_curVibrance);
                }
                if (countAsRecovery && applied > 0) _reapplyCount++;
            }
        }

        private static RAMP BuildGammaRamp(double gamma, int brightness, int contrast, int warmth)
        {
            RAMP ramp = new RAMP();
            ramp.Red = new ushort[256];
            ramp.Green = new ushort[256];
            ramp.Blue = new ushort[256];

            double rMul = warmth > 0 ? 1.0 : Math.Max(0.75, 1.0 + warmth * 0.005);
            double gMul = warmth > 0 ? Math.Max(0.82, 1.0 - warmth * 0.003) : 1.0;
            double bMul = warmth > 0 ? Math.Max(0.55, 1.0 - warmth * 0.011) : 1.0;

            double cFactor = contrast / 100.0;
            double bOffset = brightness / 100.0;

            for (int i = 0; i < 256; i++)
            {
                double norm = i / 255.0;
                double v = Math.Pow(norm, 1.0 / gamma);
                v = (v - 0.5) * cFactor + 0.5 + bOffset;

                double rv = Math.Max(0.0, Math.Min(1.0, v * rMul));
                double gv = Math.Max(0.0, Math.Min(1.0, v * gMul));
                double bv = Math.Max(0.0, Math.Min(1.0, v * bMul));

                ramp.Red[i] = (ushort)Math.Round(rv * 65535.0);
                ramp.Green[i] = (ushort)Math.Round(gv * 65535.0);
                ramp.Blue[i] = (ushort)Math.Round(bv * 65535.0);
            }
            return ramp;
        }

        private static int ApplyRampToMonitors(ref RAMP ramp)
        {
            List<MonitorInfo> mons = EnumerateMonitors();
            int applied = 0;
            foreach (MonitorInfo m in mons)
            {
                IntPtr hdc = CreateDC(m.DeviceName, m.DeviceName, null, IntPtr.Zero);
                if (hdc == IntPtr.Zero) hdc = CreateDC("DISPLAY", m.DeviceName, null, IntPtr.Zero);
                if (hdc != IntPtr.Zero)
                {
                    try
                    {
                        if (SetDeviceGammaRamp(hdc, ref ramp)) applied++;
                    }
                    finally { DeleteDC(hdc); }
                }
            }
            if (applied == 0)
            {
                IntPtr desktopDc = GetDC(IntPtr.Zero);
                if (desktopDc != IntPtr.Zero)
                {
                    try
                    {
                        if (SetDeviceGammaRamp(desktopDc, ref ramp)) applied++;
                    }
                    finally { ReleaseDC(IntPtr.Zero, desktopDc); }
                }
            }
            return applied;
        }

        private static bool ReadPrimaryGammaRamp(out RAMP ramp)
        {
            ramp = new RAMP();
            ramp.Red = new ushort[256];
            ramp.Green = new ushort[256];
            ramp.Blue = new ushort[256];

            List<MonitorInfo> mons = EnumerateMonitors();
            MonitorInfo primary = mons.FirstOrDefault(x => x.IsPrimary) ?? mons.FirstOrDefault();
            if (primary != null)
            {
                IntPtr hdc = CreateDC(primary.DeviceName, primary.DeviceName, null, IntPtr.Zero);
                if (hdc == IntPtr.Zero) hdc = CreateDC("DISPLAY", primary.DeviceName, null, IntPtr.Zero);
                if (hdc != IntPtr.Zero)
                {
                    try
                    {
                        if (GetDeviceGammaRamp(hdc, ref ramp)) return true;
                    }
                    finally { DeleteDC(hdc); }
                }
            }
            IntPtr desktopDc = GetDC(IntPtr.Zero);
            if (desktopDc != IntPtr.Zero)
            {
                try
                {
                    return GetDeviceGammaRamp(desktopDc, ref ramp);
                }
                finally { ReleaseDC(IntPtr.Zero, desktopDc); }
            }
            return false;
        }

        private static bool DoesHardwareLutMatchTarget()
        {
            if (!_hasTargetRamp)
            {
                _targetRamp = BuildGammaRamp(_curGamma, _curBrightness, _curContrast, _curWarmth);
                _hasTargetRamp = true;
            }
            RAMP live;
            if (!ReadPrimaryGammaRamp(out live)) return true;
            int[] idx = new int[] { 32, 64, 128, 192, 240 };
            for (int k = 0; k < idx.Length; k++)
            {
                int i = idx[k];
                if (Math.Abs((int)live.Red[i] - (int)_targetRamp.Red[i]) > 350) return false;
                if (Math.Abs((int)live.Green[i] - (int)_targetRamp.Green[i]) > 350) return false;
                if (Math.Abs((int)live.Blue[i] - (int)_targetRamp.Blue[i]) > 350) return false;
            }
            return true;
        }

        private static bool IsGdiGammaRangeUnlocked()
        {
            return HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM", "GdiIcmGammaRange", 0) == 256;
        }

        private static bool IsCalibrationLoaderDisabled()
        {
            if (_calibChecked) return _calibDisabledCache;
            _calibChecked = true;
            try
            {
                string outTxt;
                CommandRunner.RunWithExitCode("schtasks.exe", "/Query /TN \"\\Microsoft\\Windows\\WindowsColorSystem\\Calibration Loader\" /FO LIST", 3000, out outTxt);
                _calibDisabledCache = outTxt.IndexOf("Disabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      outTxt.IndexOf("Desabilitado", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      outTxt.IndexOf("Desativado", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { _calibDisabledCache = false; }
            return _calibDisabledCache;
        }

        private static void EnsureWindowsColorPersistence(bool protect)
        {
            if (!HardwareScanner.IsRunningAsAdmin()) return;
            try
            {
                // 1. Unlock full Windows GDI gamma range (256) so Conforto Noturno / custom curves never get rejected
                if (protect && !IsGdiGammaRangeUnlocked())
                {
                    int orig = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM", "GdiIcmGammaRange", -1);
                    BackupStore.SaveOriginalIfAbsent(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM\GdiIcmGammaRange", orig == -1 ? "__ABSENT__" : orig.ToString());
                    using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM"))
                        k.SetValue("GdiIcmGammaRange", 256, RegistryValueKind.DWord);
                }

                // 2. Disable Windows Calibration Loader task that wipes GDI Gamma LUT on logon/unlock/session switch
                string o;
                if (protect)
                {
                    int ec = CommandRunner.RunWithExitCode("schtasks.exe", "/Change /TN \"\\Microsoft\\Windows\\WindowsColorSystem\\Calibration Loader\" /Disable", 3500, out o);
                    if (ec == 0) { _calibChecked = true; _calibDisabledCache = true; }
                }
                else
                {
                    int ec = CommandRunner.RunWithExitCode("schtasks.exe", "/Change /TN \"\\Microsoft\\Windows\\WindowsColorSystem\\Calibration Loader\" /Enable", 3500, out o);
                    if (ec == 0) { _calibChecked = true; _calibDisabledCache = false; }
                }
            }
            catch { }
        }

        public static ActionResult SetColorLock(bool enable)
        {
            EnsureColorStateLoaded();
            _colorLockEnabled = enable;
            SaveColorState();
            EnsureWindowsColorPersistence(enable);
            if (enable && IsNonDefaultColor())
            {
                ReapplySavedColorSilent(false);
            }
            AuditLogger.Log("MONITOR_COR", "ColorLock", enable ? "Trava Anti-Reset ativada (GdiIcmGammaRange=256 + Calibration Loader OFF)" : "Trava Anti-Reset desativada", true);
            return ActionResult.Ok(enable
                ? "Trava Anti-Reset ativada! O gg agora impede o Windows (Calibration Loader) e jogos/Alt+Tab de resetarem suas cores."
                : "Trava Anti-Reset desativada e Calibration Loader restaurado.");
        }

        private static void EnsureNvApi()
        {
            if (_nvTried) return;
            _nvTried = true;
            try
            {
                IntPtr lib = LoadLibrary("nvapi64.dll");
                if (lib == IntPtr.Zero) return;
                IntPtr qiPtr = GetProcAddress(lib, "nvapi_QueryInterface");
                if (qiPtr == IntPtr.Zero) return;

                NvQueryInterfaceDelegate qi = (NvQueryInterfaceDelegate)Marshal.GetDelegateForFunctionPointer(qiPtr, typeof(NvQueryInterfaceDelegate));
                IntPtr initPtr = qi(0x0150E828);
                IntPtr enumPtr = qi(0x9ABDD40D);
                IntPtr getPtr = qi(0x4085DE45);
                IntPtr setPtr = qi(0x172409B4);
                if (initPtr == IntPtr.Zero || enumPtr == IntPtr.Zero || getPtr == IntPtr.Zero || setPtr == IntPtr.Zero) return;

                NvInitializeDelegate nvInit = (NvInitializeDelegate)Marshal.GetDelegateForFunctionPointer(initPtr, typeof(NvInitializeDelegate));
                if (nvInit() != 0) return;

                _nvEnumDisplay = (NvEnumDisplayHandleDelegate)Marshal.GetDelegateForFunctionPointer(enumPtr, typeof(NvEnumDisplayHandleDelegate));
                _nvGetDvc = (NvGetDvcInfoDelegate)Marshal.GetDelegateForFunctionPointer(getPtr, typeof(NvGetDvcInfoDelegate));
                _nvSetDvc = (NvSetDvcLevelDelegate)Marshal.GetDelegateForFunctionPointer(setPtr, typeof(NvSetDvcLevelDelegate));

                IntPtr enumGpuPtr = qi(0xE5AC921F);
                IntPtr thermPtr = qi(0xE3640A56);
                IntPtr pstatePtr = qi(0x60DED2ED);
                IntPtr tachPtr = qi(0x5F608315);
                if (enumGpuPtr != IntPtr.Zero)
                {
                    _nvEnumGpus = (NvEnumPhysicalGpusDelegate)Marshal.GetDelegateForFunctionPointer(enumGpuPtr, typeof(NvEnumPhysicalGpusDelegate));
                    IntPtr[] handles = new IntPtr[64];
                    uint cnt = 0;
                    if (_nvEnumGpus(handles, out cnt) == 0 && cnt > 0) _nvPrimaryGpu = handles[0];
                }
                if (thermPtr != IntPtr.Zero) _nvGetThermal = (NvGetThermalSettingsDelegate)Marshal.GetDelegateForFunctionPointer(thermPtr, typeof(NvGetThermalSettingsDelegate));
                if (pstatePtr != IntPtr.Zero) _nvGetPstates = (NvGetDynamicPstatesDelegate)Marshal.GetDelegateForFunctionPointer(pstatePtr, typeof(NvGetDynamicPstatesDelegate));
                if (tachPtr != IntPtr.Zero) _nvGetTach = (NvGetTachReadingDelegate)Marshal.GetDelegateForFunctionPointer(tachPtr, typeof(NvGetTachReadingDelegate));

                _nvReady = true;
            }
            catch { _nvReady = false; }
        }

        public static bool TryGetNvidiaGpuTelemetry(out int tempC, out int loadPercent, out int fanRpm)
        {
            tempC = 0;
            loadPercent = 0;
            fanRpm = 0;
            EnsureNvApi();
            if (!_nvReady || _nvPrimaryGpu == IntPtr.Zero) return false;

            bool gotAny = false;
            try
            {
                if (_nvGetThermal != null)
                {
                    NV_GPU_THERMAL_SETTINGS ts = new NV_GPU_THERMAL_SETTINGS();
                    ts.sensor = new NV_THERMAL_SENSOR[3];
                    ts.version = (uint)(Marshal.SizeOf(typeof(NV_GPU_THERMAL_SETTINGS)) | (2 << 16));
                    if (_nvGetThermal(_nvPrimaryGpu, 15, ref ts) == 0 && ts.count > 0)
                    {
                        tempC = ts.sensor[0].currentTemp;
                        gotAny = true;
                    }
                }
            }
            catch { }

            try
            {
                if (_nvGetPstates != null)
                {
                    NV_GPU_DYNAMIC_PSTATES_INFO_EX ps = new NV_GPU_DYNAMIC_PSTATES_INFO_EX();
                    ps.utilization = new NV_PSTATE_UTIL[8];
                    ps.version = (uint)(Marshal.SizeOf(typeof(NV_GPU_DYNAMIC_PSTATES_INFO_EX)) | (1 << 16));
                    if (_nvGetPstates(_nvPrimaryGpu, ref ps) == 0 && ps.utilization[0].bIsPresent != 0)
                    {
                        loadPercent = (int)Math.Min(100, ps.utilization[0].percentage);
                        gotAny = true;
                    }
                }
            }
            catch { }

            try
            {
                if (_nvGetTach != null)
                {
                    uint rpm = 0;
                    if (_nvGetTach(_nvPrimaryGpu, out rpm) == 0) fanRpm = (int)rpm;
                }
            }
            catch { }

            return gotAny;
        }

        public static DisplayStatusResponse GetStatus(HardwareProfile hw)
        {
            DisplayStatusResponse resp = new DisplayStatusResponse();
            resp.Monitors = EnumerateMonitors();
            resp.Color = GetColorState();
            resp.Tweaks = GetDisplayTweaks(hw);
            return resp;
        }

        public static List<MonitorInfo> EnumerateMonitors()
        {
            List<MonitorInfo> monitors = new List<MonitorInfo>();
            List<string> edidNames = ReadEdidMonitorNames();

            int edidIdx = 0;
            for (uint devNum = 0; devNum < 16; devNum++)
            {
                DISPLAY_DEVICE dd = new DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(dd);
                if (!EnumDisplayDevices(null, devNum, ref dd, 0)) break;
                if ((dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

                MonitorInfo m = new MonitorInfo();
                m.DeviceName = dd.DeviceName;
                m.AdapterName = dd.DeviceString;
                m.IsPrimary = (dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;

                // Try child monitor device friendly name
                DISPLAY_DEVICE monDev = new DISPLAY_DEVICE();
                monDev.cb = Marshal.SizeOf(monDev);
                string childName = "";
                if (EnumDisplayDevices(dd.DeviceName, 0, ref monDev, 0))
                    childName = monDev.DeviceString;

                if (edidIdx < edidNames.Count && !string.IsNullOrWhiteSpace(edidNames[edidIdx]))
                    m.FriendlyName = edidNames[edidIdx];
                else if (!string.IsNullOrWhiteSpace(childName) && !childName.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase))
                    m.FriendlyName = childName;
                else
                    m.FriendlyName = "Monitor " + (monitors.Count + 1) + (m.IsPrimary ? " (Principal)" : "");
                edidIdx++;

                // Current mode
                DEVMODE cur = new DEVMODE();
                cur.dmSize = (short)Marshal.SizeOf(cur);
                if (EnumDisplaySettingsEx(dd.DeviceName, ENUM_CURRENT_SETTINGS, ref cur, 0))
                {
                    m.CurrentWidth = cur.dmPelsWidth;
                    m.CurrentHeight = cur.dmPelsHeight;
                    m.CurrentHz = cur.dmDisplayFrequency;
                }

                // Enumerate all supported modes
                Dictionary<string, HashSet<int>> modeMap = new Dictionary<string, HashSet<int>>();
                Dictionary<string, int[]> dimsMap = new Dictionary<string, int[]>();
                DEVMODE dm = new DEVMODE();
                dm.dmSize = (short)Marshal.SizeOf(dm);
                for (int modeIdx = 0; EnumDisplaySettingsEx(dd.DeviceName, modeIdx, ref dm, 0); modeIdx++)
                {
                    if (dm.dmBitsPerPel < 32) continue;
                    if (dm.dmPelsWidth < 800 || dm.dmPelsHeight < 600) continue;
                    if (dm.dmDisplayFrequency < 30) continue;

                    string key = dm.dmPelsWidth + "x" + dm.dmPelsHeight;
                    if (!modeMap.ContainsKey(key))
                    {
                        modeMap[key] = new HashSet<int>();
                        dimsMap[key] = new int[] { dm.dmPelsWidth, dm.dmPelsHeight };
                    }
                    modeMap[key].Add(dm.dmDisplayFrequency);
                }

                List<DisplayModeOption> opts = new List<DisplayModeOption>();
                foreach (KeyValuePair<string, HashSet<int>> kv in modeMap)
                {
                    DisplayModeOption opt = new DisplayModeOption();
                    opt.Width = dimsMap[kv.Key][0];
                    opt.Height = dimsMap[kv.Key][1];
                    opt.Label = kv.Key;
                    opt.RefreshRates = kv.Value.OrderByDescending(h => h).ToList();
                    opts.Add(opt);
                }

                opts = opts.OrderByDescending(o => (long)o.Width * o.Height).ThenByDescending(o => o.RefreshRates.FirstOrDefault()).ToList();
                m.Modes = opts.Take(16).ToList();

                if (opts.Count > 0)
                {
                    // Native max resolution = highest pixel count that has high refresh rate
                    DisplayModeOption maxOpt = opts[0];
                    m.MaxWidth = maxOpt.Width;
                    m.MaxHeight = maxOpt.Height;
                    m.MaxHz = maxOpt.RefreshRates.Count > 0 ? maxOpt.RefreshRates[0] : m.CurrentHz;
                }
                else
                {
                    m.MaxWidth = m.CurrentWidth;
                    m.MaxHeight = m.CurrentHeight;
                    m.MaxHz = m.CurrentHz;
                }

                m.IsAtMaxResolution = (m.CurrentWidth >= m.MaxWidth && m.CurrentHeight >= m.MaxHeight);
                // Allow 1Hz tolerance (e.g. 143Hz vs 144Hz, 59Hz vs 60Hz)
                m.IsAtMaxHz = (m.MaxHz - m.CurrentHz) <= 1;

                monitors.Add(m);
            }

            return monitors;
        }

        private static string ResolveMonitorDeviceName(string requested)
        {
            List<MonitorInfo> mons = EnumerateMonitors();
            if (mons.Count == 0) return "";
            MonitorInfo primary = mons.FirstOrDefault(x => x.IsPrimary) ?? mons[0];
            if (string.IsNullOrWhiteSpace(requested)) return primary.DeviceName;

            MonitorInfo exact = mons.FirstOrDefault(x => x.DeviceName.Equals(requested, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact.DeviceName;

            // Fallback: normalize stripped backslashes (e.g. ".DISPLAY3" -> "\\.\DISPLAY3")
            string tail = Regex.Match(requested, @"DISPLAY\d+", RegexOptions.IgnoreCase).Value;
            if (!string.IsNullOrEmpty(tail))
            {
                MonitorInfo byTail = mons.FirstOrDefault(x => x.DeviceName.EndsWith(tail, StringComparison.OrdinalIgnoreCase));
                if (byTail != null) return byTail.DeviceName;
            }
            return primary.DeviceName;
        }

        public static ActionResult SetDisplayMode(string deviceName, int width, int height, int hz)
        {
            try
            {
                deviceName = ResolveMonitorDeviceName(deviceName);
                if (string.IsNullOrWhiteSpace(deviceName))
                    return ActionResult.Fail("Nenhum monitor detectado.");

                DEVMODE cur = new DEVMODE();
                cur.dmSize = (short)Marshal.SizeOf(cur);
                if (!EnumDisplaySettingsEx(deviceName, ENUM_CURRENT_SETTINGS, ref cur, 0))
                    return ActionResult.Fail("Não foi possível ler o modo atual do monitor (" + deviceName + ").");

                // Prefer the exact driver-enumerated DEVMODE matching width x height @ hz @ 32bpp
                DEVMODE dm = cur;
                bool matchedExact = false;
                DEVMODE cand = new DEVMODE();
                cand.dmSize = (short)Marshal.SizeOf(cand);
                for (int modeIdx = 0; EnumDisplaySettingsEx(deviceName, modeIdx, ref cand, 0); modeIdx++)
                {
                    if (cand.dmPelsWidth == width && cand.dmPelsHeight == height &&
                        cand.dmDisplayFrequency == hz && cand.dmBitsPerPel >= 32)
                    {
                        dm = cand;
                        dm.dmPositionX = cur.dmPositionX;
                        dm.dmPositionY = cur.dmPositionY;
                        dm.dmFields = DM_BITSPERPEL | DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
                        matchedExact = true;
                        if (cand.dmDisplayFixedOutput == 0) break; // prefer native/default scaling
                    }
                }

                if (!matchedExact)
                {
                    dm.dmPelsWidth = width;
                    dm.dmPelsHeight = height;
                    dm.dmDisplayFrequency = hz;
                    dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
                }

                // Validate safely first with CDS_TEST
                int test = ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
                if (test != DISP_CHANGE_SUCCESSFUL)
                    return ActionResult.Fail(string.Format("O monitor não aceitou o modo {0}x{1} @ {2} Hz (código {3}). Nenhuma alteração foi feita.", width, height, hz, test));

                int res = ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
                if (res == DISP_CHANGE_SUCCESSFUL || res == DISP_CHANGE_RESTART)
                {
                    AuditLogger.Log("MONITOR_MODO", deviceName, string.Format("{0}x{1} @ {2} Hz aplicado", width, height, hz), true);
                    // Changing display mode resets GDI Gamma LUT — immediately re-apply active color profile!
                    ScheduleReapplyBurst();
                    return ActionResult.Ok(string.Format("Monitor atualizado para {0}x{1} @ {2} Hz com sucesso!", width, height, hz));
                }
                return ActionResult.Fail("Falha ao aplicar resolução/Hz (código " + res + ").");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao alterar modo do monitor: " + ex.Message);
            }
        }

        public static ActionResult ApplyMaxResolutionAndHz(string deviceName)
        {
            List<MonitorInfo> mons = EnumerateMonitors();
            if (mons.Count == 0) return ActionResult.Fail("Nenhum monitor detectado.");

            string resolved = ResolveMonitorDeviceName(deviceName);
            MonitorInfo target = mons.FirstOrDefault(x => x.DeviceName.Equals(resolved, StringComparison.OrdinalIgnoreCase)) ?? mons[0];

            if (target.IsAtMaxResolution && target.IsAtMaxHz)
                return ActionResult.Ok(string.Format("{0} já está no máximo nativo ({1}x{2} @ {3} Hz)!", target.FriendlyName, target.CurrentWidth, target.CurrentHeight, target.CurrentHz));

            return SetDisplayMode(target.DeviceName, target.MaxWidth, target.MaxHeight, target.MaxHz);
        }

        private static int ReadLiveNvidiaVibrance()
        {
            EnsureNvApi();
            if (!_nvReady) return -1;
            try
            {
                IntPtr hDisp;
                if (_nvEnumDisplay(0, out hDisp) == 0 && hDisp != IntPtr.Zero)
                {
                    NV_DISPLAY_DVC_INFO info = new NV_DISPLAY_DVC_INFO();
                    info.version = (uint)(Marshal.SizeOf(typeof(NV_DISPLAY_DVC_INFO)) | (1 << 16));
                    if (_nvGetDvc(hDisp, 0, ref info) == 0 && info.maxLevel > 0)
                    {
                        double ratio = (double)Math.Max(0, info.currentLevel) / info.maxLevel;
                        return (int)Math.Round(50.0 + ratio * 50.0);
                    }
                }
            }
            catch { }
            return -1;
        }

        private static int SetNvidiaVibranceInternal(int percent)
        {
            EnsureNvApi();
            if (!_nvReady) return 0;
            int clamped = Math.Max(50, Math.Min(100, percent));
            int updated = 0;
            try
            {
                for (uint i = 0; i < 4; i++)
                {
                    IntPtr hDisp;
                    if (_nvEnumDisplay(i, out hDisp) != 0 || hDisp == IntPtr.Zero) break;
                    NV_DISPLAY_DVC_INFO info = new NV_DISPLAY_DVC_INFO();
                    info.version = (uint)(Marshal.SizeOf(typeof(NV_DISPLAY_DVC_INFO)) | (1 << 16));
                    if (_nvGetDvc(hDisp, 0, ref info) == 0 && info.maxLevel > 0)
                    {
                        int rawLevel = (int)Math.Round(((clamped - 50.0) / 50.0) * info.maxLevel);
                        rawLevel = Math.Max(0, Math.Min(info.maxLevel, rawLevel));
                        if (_nvSetDvc(hDisp, 0, rawLevel) == 0) updated++;
                    }
                }
            }
            catch { }
            return updated;
        }

        public static DisplayColorState GetColorState()
        {
            EnsureColorStateLoaded();
            EnsureNvApi();
            DisplayColorState st = new DisplayColorState();
            st.Gamma = _curGamma;
            st.Brightness = _curBrightness;
            st.Contrast = _curContrast;
            st.Warmth = _curWarmth;
            st.ActivePreset = _activePreset;
            st.ColorLockEnabled = _colorLockEnabled;
            st.GdiGammaRangeUnlocked = IsGdiGammaRangeUnlocked();
            st.CalibrationLoaderDisabled = IsCalibrationLoaderDisabled();
            st.HardwareLutMatched = DoesHardwareLutMatchTarget();
            st.ReapplyCount = _reapplyCount;
            st.VibranceSupported = false;
            st.VibrancePercent = _curVibrance;

            int liveVib = ReadLiveNvidiaVibrance();
            if (liveVib >= 50)
            {
                st.VibranceSupported = true;
                st.VibrancePercent = liveVib;
            }
            return st;
        }

        public static ActionResult SetNvidiaVibrance(int percent)
        {
            EnsureColorStateLoaded();
            EnsureNvApi();
            if (!_nvReady)
                return ActionResult.Fail("Controle de Digital Vibrance nativo requer GPU NVIDIA (NVAPI). Use Gamma/Contraste abaixo para qualquer GPU!");

            int clamped = Math.Max(50, Math.Min(100, percent));
            int updated = SetNvidiaVibranceInternal(clamped);

            if (updated > 0)
            {
                _curVibrance = clamped;
                if (clamped > 50) _colorLockEnabled = true;
                SaveColorState();
                AuditLogger.Log("MONITOR_COR", "Digital Vibrance", clamped + "% aplicado via NVAPI (" + updated + " tela)", true);
                return ActionResult.Ok("Digital Vibrance NVIDIA ajustado para " + clamped + "%!");
            }
            return ActionResult.Fail("Nenhuma tela NVIDIA respondeu ao ajuste de Digital Vibrance.");
        }

        public static ActionResult ApplyColorProfile(double gamma, int brightness, int contrast, int warmth, int vibrancePercent, string presetName, bool reset)
        {
            try
            {
                EnsureColorStateLoaded();
                if (reset)
                {
                    gamma = 1.0;
                    brightness = 0;
                    contrast = 100;
                    warmth = 0;
                    vibrancePercent = 50;
                    presetName = "Padrão";
                }

                gamma = Math.Max(0.70, Math.Min(1.60, gamma));
                brightness = Math.Max(-25, Math.Min(25, brightness));
                contrast = Math.Max(75, Math.Min(130, contrast));
                warmth = Math.Max(-30, Math.Min(35, warmth));

                // Ensure Windows GDI accepts full Gamma/Warmth range & Calibration Loader won't wipe it
                if (!reset) EnsureWindowsColorPersistence(true);
                else EnsureWindowsColorPersistence(false);

                RAMP ramp = BuildGammaRamp(gamma, brightness, contrast, warmth);
                int applied;
                lock (_colorLockObj)
                {
                    applied = ApplyRampToMonitors(ref ramp);
                    _curGamma = Math.Round(gamma, 2);
                    _curBrightness = brightness;
                    _curContrast = contrast;
                    _curWarmth = warmth;
                    if (vibrancePercent >= 50) _curVibrance = Math.Max(50, Math.Min(100, vibrancePercent));
                    _activePreset = string.IsNullOrWhiteSpace(presetName) ? "Personalizado" : presetName;
                    _colorLockEnabled = !reset;
                    _targetRamp = ramp;
                    _hasTargetRamp = true;
                    if (reset) _reapplyCount = 0;
                    SaveColorState();
                }

                if (vibrancePercent >= 50)
                {
                    EnsureNvApi();
                    if (_nvReady) SetNvidiaVibranceInternal(vibrancePercent);
                }

                if (applied == 0)
                {
                    AuditLogger.Log("MONITOR_COR", _activePreset, "SetDeviceGammaRamp rejeitado pelo driver/Windows (GdiIcmGammaRange=256 gravado)", false);
                    return ActionResult.Fail("O Windows rejeitou a curva Gamma neste momento (faixa ICM desbloqueada — reinicie o PC se for a primeira vez ou tente valores menos extremos).");
                }

                AuditLogger.Log("MONITOR_COR", _activePreset, string.Format("Gamma={0} Brilho={1} Contraste={2}% Temp={3} Vibrance={4}% Lock={5}", _curGamma, brightness, contrast, warmth, _curVibrance, _colorLockEnabled), true);
                return ActionResult.Ok(reset
                    ? "Cores, Gamma e Digital Vibrance restaurados ao padrão original!"
                    : string.Format("Perfil '{0}' aplicado em {1} monitor(es) com Trava Anti-Reset ativa!", _activePreset, applied));
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao aplicar perfil de cor: " + ex.Message);
            }
        }

        public static List<TweakItem> GetDisplayTweaks(HardwareProfile hw)
        {
            List<TweakItem> list = new List<TweakItem>();
            string dxGlobal = HardwareScanner.ReadString(Registry.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "");

            bool flipModel = dxGlobal.IndexOf("SwapEffectUpgradeEnable=1", StringComparison.OrdinalIgnoreCase) >= 0;
            list.Add(MakeTweak("disp_windowed_opt", "Otimizações para Jogos em Janela (DXGI Flip Model)", "Latência Tela",
                "Força o modelo moderno Flip-Model em jogos DirectX 10/11 em janela/sem bordas, reduzindo drasticamente o input lag e melhorando VRR.",
                @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences -> DirectXUserGlobalSettings: SwapEffectUpgradeEnable=1",
                "-Input Lag Janela", "Seguro", false, flipModel, true,
                "Faz jogos em Tela Cheia sem Bordas terem latência quase idêntica à Tela Cheia Exclusiva.",
                flipModel ? "Ativado (Flip Model)" : "Padrão"));

            bool vrrOpt = dxGlobal.IndexOf("VRROptimizeEnable=1", StringComparison.OrdinalIgnoreCase) >= 0;
            list.Add(MakeTweak("disp_vrr", "Taxa de Atualização Variável (VRR / G-Sync / FreeSync)", "Sincronização",
                "Ativa otimização de VRR do Windows para monitores G-Sync/FreeSync, eliminando cortes na imagem (tearing) sem o atraso pesado do V-Sync.",
                @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences -> DirectXUserGlobalSettings: VRROptimizeEnable=1",
                "Sem Tearing / -Lag", "Seguro", false, vrrOpt, true,
                "Ideal combinar com G-Sync/FreeSync ativo no monitor + limite de FPS 3 quadros abaixo do Hz máximo.",
                vrrOpt ? "Ativado" : "Desativado"));

            bool fseBypass = HardwareScanner.ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 0) == 2 &&
                             HardwareScanner.ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 0) == 1;
            list.Add(MakeTweak("disp_fse_bypass", "Priorizar Tela Cheia Exclusiva (DWM Bypass)", "Latência Tela",
                "Reduz a interferência do compositor DWM do Windows em jogos em tela cheia, cortando 1 a 2 quadros de latência visual.",
                @"HKCU\System\GameConfigStore -> GameDVR_FSEBehaviorMode=2 & DXGIHonorFSEWindowsCompatible=1",
                "-1 a 2 Frames Lag", "Seguro", false, fseBypass, true,
                "Essencial para jogos competitivos DX11 rodarem com latência mínima de exibição.",
                fseBypass ? "Ativado" : "Padrão DWM"));

            bool hags = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1) == 2;
            list.Add(MakeTweak("disp_hags", "Agendamento de GPU Acelerado por Hardware (HAGS)", "GPU & Tela",
                "Deixa a própria placa de vídeo gerenciar sua fila de quadros e VRAM, melhorando o frame pacing e liberando NVIDIA Frame Generation.",
                @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers -> HwSchMode = 2",
                "+Frame Pacing", "Seguro", true, hags, true,
                "Recomendado para GPUs dedicadas modernas (NVIDIA RTX / AMD RX). Requer reinicialização.",
                hags ? "Ativado" : "Desativado"));

            bool mpoDisabled = HardwareScanner.ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 0) == 5;
            list.Add(MakeTweak("disp_mpo_off", "Desativar MPO (Multi-Plane Overlay — Correção de Stutter)", "Estabilidade",
                "Desativa camadas MPO no DWM, corrigindo piscadas (flickering), travamentos em Alt+Tab e engasgos em vídeos/jogos relatados em alguns drivers NVIDIA/AMD.",
                @"HKLM\SOFTWARE\Microsoft\Windows\Dwm -> OverlayTestMode = 5",
                "-Flicker / Stutter", "Moderado", true, mpoDisabled, false,
                "Opcional/Moderado: ative se notar piscadas no navegador, engasgos em segundo monitor ou lentidão no Alt+Tab. Requer reinicialização.",
                mpoDisabled ? "MPO Desativado" : "Padrão Windows"));

            bool noMonitorSleep = IsMonitorTimeoutDisabled();
            list.Add(MakeTweak("disp_no_sleep", "Evitar Desligamento Automático da Tela (Tomada/AC)", "Conforto",
                "Define o tempo para desligar o monitor na tomada como 'Nunca' (0 min), evitando cortes de sinal durante downloads, vídeos ou partidas.",
                "powercfg /change monitor-timeout-ac 0",
                "Tela Sempre Pronta", "Seguro", false, noMonitorSleep, hw != null && !hw.IsLaptop,
                hw != null && hw.IsLaptop ? "Opcional em notebooks (poupe tela/bateria se preferir)." : "Prático para Desktops — nunca apaga a tela inesperadamente.",
                noMonitorSleep ? "Nunca Desligar (AC)" : "Temporizador Ativo"));

            return list;
        }

        public static ActionResult ApplyDisplayTweak(string id, bool enable)
        {
            try
            {
                switch (id)
                {
                    case "disp_windowed_opt":
                        UpdateDirectXGlobalFlag("SwapEffectUpgradeEnable", enable ? "1" : "0");
                        AuditLogger.Log(enable ? "MONITOR_ON" : "MONITOR_OFF", id, "SwapEffectUpgradeEnable=" + (enable ? "1" : "0"), true);
                        return ActionResult.Ok(enable ? "Otimizações DXGI Flip-Model ativadas!" : "SwapEffectUpgradeEnable restaurado.");

                    case "disp_vrr":
                        UpdateDirectXGlobalFlag("VRROptimizeEnable", enable ? "1" : "0");
                        AuditLogger.Log(enable ? "MONITOR_ON" : "MONITOR_OFF", id, "VRROptimizeEnable=" + (enable ? "1" : "0"), true);
                        return ActionResult.Ok(enable ? "Otimização VRR (G-Sync / FreeSync) ativada!" : "VRR desativado no perfil DirectX.");

                    case "disp_fse_bypass":
                        return InputLatencyEngine.ApplyInputTweak("input_fse_bypass", enable);

                    case "disp_hags":
                        if (!HardwareScanner.IsRunningAsAdmin())
                            return ActionResult.Fail("Alterar HAGS exige Modo Administrador.");
                        using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
                            k.SetValue("HwSchMode", enable ? 2 : 1, RegistryValueKind.DWord);
                        AuditLogger.Log(enable ? "MONITOR_ON" : "MONITOR_OFF", id, "HwSchMode=" + (enable ? "2" : "1"), true);
                        return ActionResult.Ok(enable ? "HAGS ativado! Reinicie o PC para surtir efeito." : "HAGS desativado (reinicie o PC).");

                    case "disp_mpo_off":
                        if (!HardwareScanner.IsRunningAsAdmin())
                            return ActionResult.Fail("Desativar MPO (OverlayTestMode) exige Modo Administrador.");
                        using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\Dwm"))
                        {
                            if (enable) k.SetValue("OverlayTestMode", 5, RegistryValueKind.DWord);
                            else if (k.GetValue("OverlayTestMode") != null) k.DeleteValue("OverlayTestMode", false);
                        }
                        AuditLogger.Log(enable ? "MONITOR_ON" : "MONITOR_OFF", id, "MPO OverlayTestMode=" + (enable ? "5" : "removido"), true);
                        return ActionResult.Ok(enable ? "MPO desativado! Reinicie o PC para aplicar no DWM." : "MPO restaurado ao padrão do Windows.");

                    case "disp_no_sleep":
                        string o;
                        CommandRunner.RunWithExitCode("powercfg", "/change monitor-timeout-ac " + (enable ? "0" : "15"), 4000, out o);
                        AuditLogger.Log(enable ? "MONITOR_ON" : "MONITOR_OFF", id, "monitor-timeout-ac=" + (enable ? "0" : "15"), true);
                        return ActionResult.Ok(enable ? "Desligamento automático do monitor (AC) desativado!" : "Desligamento automático restaurado para 15 min.");

                    default:
                        return ActionResult.Fail("Ajuste de monitor não encontrado: " + id);
                }
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao aplicar ajuste de monitor: " + ex.Message);
            }
        }

        private static void UpdateDirectXGlobalFlag(string keyName, string value)
        {
            string regPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
            string cur = HardwareScanner.ReadString(Registry.CurrentUser, regPath, "DirectXUserGlobalSettings", "");
            BackupStore.SaveOriginalIfAbsent("HKCU\\" + regPath + "\\DirectXUserGlobalSettings", cur);

            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in cur.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) map[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim();
            }
            map[keyName] = value;

            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in map)
                sb.Append(kv.Key).Append("=").Append(kv.Value).Append(";");

            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(regPath))
                k.SetValue("DirectXUserGlobalSettings", sb.ToString(), RegistryValueKind.String);
        }

        private static bool IsMonitorTimeoutDisabled()
        {
            int val = HardwareScanner.ReadPowerSettingAcValue("7516b95f-f776-4464-8c53-06167f40cc99", "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");
            return val == 0;
        }

        private static List<string> ReadEdidMonitorNames()
        {
            List<string> names = new List<string>();
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\wmi");
                scope.Connect();
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT UserFriendlyName, ManufacturerName FROM WmiMonitorID")))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        string friendly = DecodeUshortChars(obj["UserFriendlyName"] as ushort[]);
                        string mfg = DecodeUshortChars(obj["ManufacturerName"] as ushort[]);
                        string full = (!string.IsNullOrEmpty(mfg) && !friendly.StartsWith(mfg, StringComparison.OrdinalIgnoreCase))
                            ? (mfg + " " + friendly).Trim()
                            : friendly;
                        if (!string.IsNullOrWhiteSpace(full)) names.Add(full);
                    }
                }
            }
            catch { }
            return names;
        }

        private static string DecodeUshortChars(ushort[] arr)
        {
            if (arr == null) return "";
            StringBuilder sb = new StringBuilder();
            foreach (ushort c in arr)
            {
                if (c == 0) break;
                if (c >= 32 && c < 127) sb.Append((char)c);
            }
            return sb.ToString().Trim();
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

