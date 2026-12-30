using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace VeloxOptimizer
{
    public static class FpsOverlayEngine
    {
        // === ETW CONSTANTS & P/INVOKE (100% READ-ONLY, ZERO INJECTION, ANTI-CHEAT SAFE) ===
        private const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
        private const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
        private const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;
        private const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
        private const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
        private const uint EVENT_TRACE_CONTROL_STOP = 1;
        private const string ETW_SESSION_NAME = "ggFpsHudSession";

        private static readonly Guid GUID_DXGI = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
        private static readonly Guid GUID_D3D9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");
        private static readonly Guid GUID_DWM  = new Guid("9E9BBA3C-2E38-40CB-99F4-9E8281425164");

        [StructLayout(LayoutKind.Sequential)]
        private struct WNODE_HEADER
        {
            public uint BufferSize;
            public uint ProviderId;
            public ulong HistoricalContext;
            public long TimeStamp;
            public Guid Guid;
            public uint ClientContext;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct EVENT_TRACE_PROPERTIES
        {
            public WNODE_HEADER Wnode;
            public uint BufferSize;
            public uint MinimumBuffers;
            public uint MaximumBuffers;
            public uint MaximumFileSize;
            public uint LogFileMode;
            public uint FlushTimer;
            public uint EnableFlags;
            public int AgeLimit;
            public uint NumberOfBuffers;
            public uint FreeBuffers;
            public uint EventsLost;
            public uint BuffersWritten;
            public uint LogBuffersLost;
            public uint RealTimeBuffersLost;
            public IntPtr LoggerThreadId;
            public uint LogFileNameOffset;
            public uint LoggerNameOffset;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_DESCRIPTOR
        {
            public ushort Id;
            public byte Version;
            public byte Channel;
            public byte Level;
            public byte Opcode;
            public ushort Task;
            public ulong Keyword;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_HEADER
        {
            public ushort Size;
            public ushort HeaderType;
            public ushort Flags;
            public ushort EventProperty;
            public uint ThreadId;
            public uint ProcessId;
            public long TimeStamp;
            public Guid ProviderId;
            public EVENT_DESCRIPTOR EventDescriptor;
            public ulong KernelTimeAndUserTime;
            public Guid ActivityId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_RECORD
        {
            public EVENT_HEADER EventHeader;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void EventRecordCallback(IntPtr eventRecord);

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEMTIME
        {
            public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct TIME_ZONE_INFORMATION
        {
            public int Bias;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string StandardName;
            public SYSTEMTIME StandardDate;
            public int StandardBias;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DaylightName;
            public SYSTEMTIME DaylightDate;
            public int DaylightBias;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TRACE_LOGFILE_HEADER
        {
            public uint BufferSize;
            public uint Version;
            public uint ProviderVersion;
            public uint NumberOfProcessors;
            public long EndTime;
            public uint TimerResolution;
            public uint MaximumFileSize;
            public uint LogFileMode;
            public uint BuffersWritten;
            public Guid LogInstanceGuid;
            public IntPtr LoggerName;
            public IntPtr LogFileName;
            public TIME_ZONE_INFORMATION TimeZone;
            public long BootTime;
            public long PerfFreq;
            public long StartTime;
            public uint ReservedFlags;
            public uint BuffersLost;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE_HEADER
        {
            public ushort Size;
            public ushort FieldTypeFlags;
            public uint Version;
            public uint ThreadId;
            public uint ProcessId;
            public long TimeStamp;
            public Guid Guid;
            public ulong KernelUserTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE
        {
            public EVENT_TRACE_HEADER Header;
            public uint InstanceId;
            public uint ParentInstanceId;
            public Guid ParentGuid;
            public IntPtr MofData;
            public uint MofLength;
            public uint ClientContext;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct EVENT_TRACE_LOGFILE
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string LogFileName;
            [MarshalAs(UnmanagedType.LPWStr)] public string LoggerName;
            public long CurrentTime;
            public uint BuffersRead;
            public uint ProcessTraceMode;
            public EVENT_TRACE CurrentEvent;
            public TRACE_LOGFILE_HEADER LogfileHeader;
            public IntPtr BufferCallback;
            public uint BufferSize;
            public uint Filled;
            public uint EventsLost;
            public EventRecordCallback EventRecordCallback;
            public uint IsKernelTrace;
            public IntPtr Context;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint StartTrace(out ulong sessionHandle, string sessionName, IntPtr properties);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ControlTrace(ulong sessionHandle, string sessionName, IntPtr properties, uint controlCode);

        [DllImport("advapi32.dll")]
        private static extern uint EnableTraceEx2(ulong traceHandle, ref Guid providerId, uint controlCode, byte level, ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, IntPtr enableParameters);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern ulong OpenTrace(ref EVENT_TRACE_LOGFILE logfile);

        [DllImport("advapi32.dll")]
        private static extern uint ProcessTrace(ulong[] handleArray, uint handleCount, IntPtr startTime, IntPtr endTime);

        [DllImport("advapi32.dll")]
        private static extern uint CloseTrace(ulong traceHandle);

        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceFrequency(out long lpFrequency);

        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceCounter(out long lpPerformanceCount);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const int HOTKEY_TOGGLE_ID = 0x4746; // 'GF'

        // === ENGINE STATE ===
        private static readonly object _stateLock = new object();
        private static readonly object _frameLock = new object();
        private static FpsOverlayConfig _config = null;
        private static volatile bool _isActive = false;
        private static volatile bool _etwRunning = false;
        private static bool _headlessMode = false;
        private static bool _initialized = false;

        private static ulong _etwSessionHandle = 0;
        private static ulong _etwTraceHandle = 0;
        private static Thread _etwThread = null;
        private static EventRecordCallback _etwCallbackRef = null;
        private static long _qpcFreq = 10000000L;

        // Per-PID frame QPC timestamps (last ~2.5s)
        private static Dictionary<uint, List<long>> _dxgiFrames = new Dictionary<uint, List<long>>();
        private static List<long> _dwmFrames = new List<long>();
        private static Dictionary<uint, string> _pidNameCache = new Dictionary<uint, string>();

        // Computed live metrics
        private static int _liveFps = 0;
        private static double _liveFrameTimeMs = 0.0;
        private static int _liveLow1Fps = 0;
        private static string _liveProcess = "Desktop";
        private static string _liveSource = "Inativo";
        private static double _liveCpu = 0;
        private static int _liveGpuLoad = 0;
        private static int _liveGpuTemp = 0;
        private static bool _liveGpuAvail = false;
        private static double _liveRamGb = 0;
        private static List<double> _sparklineMs = new List<double>();
        private static DateTime _lastTelemetryRead = DateTime.MinValue;

        private static Thread _hudThread = null;
        private static FpsHudForm _hudForm = null;
        private static ManualResetEvent _hudReady = new ManualResetEvent(false);

        private static string ConfigPath
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "fps_overlay.json");
            }
        }

        private static FpsOverlayConfig CreateDefaults()
        {
            FpsOverlayConfig c = new FpsOverlayConfig();
            c.AutoStart = false;
            c.Position = "top-left";
            c.Layout = "compact";
            c.Scale = "medium";
            c.AccentColor = "auto";
            c.OpacityPercent = 85;
            c.ShowFrameTime = true;
            c.ShowLow1Percent = true;
            c.ShowGpu = true;
            c.ShowCpuRam = true;
            c.ShowProcessName = false;
            c.HotkeyEnabled = true;
            return c;
        }

        private static FpsOverlayConfig EnsureConfigLoaded()
        {
            lock (_stateLock)
            {
                if (_config != null) return _config;
                FpsOverlayConfig c = CreateDefaults();
                try
                {
                    if (File.Exists(ConfigPath))
                    {
                        string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                        Dictionary<string, object> d = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                        if (d != null)
                        {
                            if (d.ContainsKey("AutoStart") && d["AutoStart"] != null) c.AutoStart = Convert.ToBoolean(d["AutoStart"]);
                            if (d.ContainsKey("Position") && d["Position"] != null) c.Position = NormalizePos(d["Position"].ToString());
                            if (d.ContainsKey("Layout") && d["Layout"] != null) c.Layout = NormalizeLayout(d["Layout"].ToString());
                            if (d.ContainsKey("Scale") && d["Scale"] != null) c.Scale = NormalizeScale(d["Scale"].ToString());
                            if (d.ContainsKey("AccentColor") && d["AccentColor"] != null) c.AccentColor = NormalizeColor(d["AccentColor"].ToString());
                            if (d.ContainsKey("OpacityPercent") && d["OpacityPercent"] != null) c.OpacityPercent = Math.Max(40, Math.Min(100, Convert.ToInt32(d["OpacityPercent"])));
                            if (d.ContainsKey("ShowFrameTime") && d["ShowFrameTime"] != null) c.ShowFrameTime = Convert.ToBoolean(d["ShowFrameTime"]);
                            if (d.ContainsKey("ShowLow1Percent") && d["ShowLow1Percent"] != null) c.ShowLow1Percent = Convert.ToBoolean(d["ShowLow1Percent"]);
                            if (d.ContainsKey("ShowGpu") && d["ShowGpu"] != null) c.ShowGpu = Convert.ToBoolean(d["ShowGpu"]);
                            if (d.ContainsKey("ShowCpuRam") && d["ShowCpuRam"] != null) c.ShowCpuRam = Convert.ToBoolean(d["ShowCpuRam"]);
                            if (d.ContainsKey("ShowProcessName") && d["ShowProcessName"] != null) c.ShowProcessName = Convert.ToBoolean(d["ShowProcessName"]);
                            if (d.ContainsKey("HotkeyEnabled") && d["HotkeyEnabled"] != null) c.HotkeyEnabled = Convert.ToBoolean(d["HotkeyEnabled"]);
                        }
                    }
                }
                catch { }
                _config = c;
                return _config;
            }
        }

        private static void SaveConfig()
        {
            try
            {
                FpsOverlayConfig c = EnsureConfigLoaded();
                File.WriteAllText(ConfigPath, JsonHelper.Serialize(c), Encoding.UTF8);
            }
            catch { }
        }

        private static FpsOverlayConfig CloneConfig(FpsOverlayConfig c)
        {
            FpsOverlayConfig n = new FpsOverlayConfig();
            n.AutoStart = c.AutoStart;
            n.Position = c.Position;
            n.Layout = c.Layout;
            n.Scale = c.Scale;
            n.AccentColor = c.AccentColor;
            n.OpacityPercent = c.OpacityPercent;
            n.ShowFrameTime = c.ShowFrameTime;
            n.ShowLow1Percent = c.ShowLow1Percent;
            n.ShowGpu = c.ShowGpu;
            n.ShowCpuRam = c.ShowCpuRam;
            n.ShowProcessName = c.ShowProcessName;
            n.HotkeyEnabled = c.HotkeyEnabled;
            return n;
        }

        private static string NormalizePos(string v)
        {
            string s = (v ?? "").Trim().ToLowerInvariant();
            if (s == "top-left" || s == "top-right" || s == "bottom-left" || s == "bottom-right") return s;
            return "top-left";
        }

        private static string NormalizeLayout(string v)
        {
            string s = (v ?? "").Trim().ToLowerInvariant();
            if (s == "compact" || s == "minimal" || s == "detailed") return s;
            return "compact";
        }

        private static string NormalizeScale(string v)
        {
            string s = (v ?? "").Trim().ToLowerInvariant();
            if (s == "small" || s == "medium" || s == "large") return s;
            return "medium";
        }

        private static string NormalizeColor(string v)
        {
            string s = (v ?? "").Trim().ToLowerInvariant();
            if (s == "auto" || s == "emerald" || s == "white" || s == "cyan" || s == "amber" || s == "rose") return s;
            return "auto";
        }

        public static bool IsActive { get { return _isActive; } }
        public static int CurrentFps { get { return _isActive ? _liveFps : 0; } }

        public static void Initialize(bool headless)
        {
            if (_initialized) return;
            _initialized = true;
            _headlessMode = headless;
            long freq;
            if (QueryPerformanceFrequency(out freq) && freq > 0) _qpcFreq = freq;

            FpsOverlayConfig cfg = EnsureConfigLoaded();

            if (!headless)
            {
                StartHudThread();
                if (cfg.AutoStart)
                {
                    SetEnabled(true);
                }
            }
        }

        public static void Shutdown()
        {
            try { SetEnabled(false); } catch { }
            try
            {
                if (_hudForm != null && !_hudForm.IsDisposed && _hudForm.IsHandleCreated)
                {
                    _hudForm.BeginInvoke(new Action(delegate { try { _hudForm.Close(); Application.ExitThread(); } catch { } }));
                }
            }
            catch { }
        }

        public static FpsOverlayStatus GetStatus()
        {
            FpsOverlayConfig c = CloneConfig(EnsureConfigLoaded());
            if (_isActive) ComputeMetricsSnapshot();
            FpsOverlayStatus st = new FpsOverlayStatus();
            st.Active = _isActive;
            st.EtwRunning = _etwRunning;
            st.IsAdmin = HardwareScanner.IsRunningAsAdmin();
            st.Fps = _isActive ? _liveFps : 0;
            st.FrameTimeMs = _isActive ? Math.Round(_liveFrameTimeMs, 1) : 0;
            st.Low1PercentFps = _isActive ? _liveLow1Fps : 0;
            st.ActiveProcess = _isActive ? _liveProcess : "";
            st.Source = _isActive ? _liveSource : "Desativado";
            st.FseBypassBlockingOverlay = HardwareScanner.ReadDword(Microsoft.Win32.Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 0) == 2;
            st.Config = c;
            return st;
        }

        public static ActionResult SetEnabled(bool enable)
        {
            EnsureConfigLoaded();
            if (enable)
            {
                if (!HardwareScanner.IsRunningAsAdmin())
                    return ActionResult.Fail("O contador de FPS via ETW (zero injeção / anti-cheat seguro) requer Modo Administrador.");

                if (!_isActive)
                {
                    _isActive = true;
                    _liveFps = 0;
                    _liveFrameTimeMs = 0;
                    _liveLow1Fps = 0;
                    _liveProcess = "Aguardando...";
                    _liveSource = "ETW DXGI/DWM";
                    lock (_frameLock)
                    {
                        _dxgiFrames.Clear();
                        _dwmFrames.Clear();
                        _sparklineMs.Clear();
                    }
                    bool etwOk = StartEtwSession();
                    if (!_headlessMode)
                    {
                        StartHudThread();
                        InvokeHud(delegate { if (_hudForm != null) _hudForm.SetHudVisible(true); });
                    }
                    AuditLogger.Log("FPS_HUD", "Overlay", etwOk ? "Contador de FPS ativado (ETW DXGI/D3D9/DWM)" : "Contador de FPS ativado (modo fallback)", true);
                }
                ActionResult ok = ActionResult.Ok("Contador de FPS ativado! Use Ctrl+Shift+F a qualquer momento para mostrar ou ocultar.");
                ok.Data = GetStatus();
                return ok;
            }
            else
            {
                _isActive = false;
                StopEtwSession();
                if (!_headlessMode)
                {
                    InvokeHud(delegate { if (_hudForm != null) _hudForm.SetHudVisible(false); });
                }
                AuditLogger.Log("FPS_HUD", "Overlay", "Contador de FPS ocultado", true);
                ActionResult ok = ActionResult.Ok("Contador de FPS desativado.");
                ok.Data = GetStatus();
                return ok;
            }
        }

        public static ActionResult UpdateConfig(Dictionary<string, object> payload)
        {
            if (payload == null) return ActionResult.Fail("Configuração inválida.");
            bool hotkeyChanged = false;
            lock (_stateLock)
            {
                FpsOverlayConfig c = EnsureConfigLoaded();
                if (payload.ContainsKey("autoStart") && payload["autoStart"] != null) c.AutoStart = Convert.ToBoolean(payload["autoStart"]);
                if (payload.ContainsKey("position") && payload["position"] != null) c.Position = NormalizePos(payload["position"].ToString());
                if (payload.ContainsKey("layout") && payload["layout"] != null) c.Layout = NormalizeLayout(payload["layout"].ToString());
                if (payload.ContainsKey("scale") && payload["scale"] != null) c.Scale = NormalizeScale(payload["scale"].ToString());
                if (payload.ContainsKey("accentColor") && payload["accentColor"] != null) c.AccentColor = NormalizeColor(payload["accentColor"].ToString());
                if (payload.ContainsKey("opacityPercent") && payload["opacityPercent"] != null) c.OpacityPercent = Math.Max(40, Math.Min(100, Convert.ToInt32(payload["opacityPercent"])));
                if (payload.ContainsKey("showFrameTime") && payload["showFrameTime"] != null) c.ShowFrameTime = Convert.ToBoolean(payload["showFrameTime"]);
                if (payload.ContainsKey("showLow1Percent") && payload["showLow1Percent"] != null) c.ShowLow1Percent = Convert.ToBoolean(payload["showLow1Percent"]);
                if (payload.ContainsKey("showGpu") && payload["showGpu"] != null) c.ShowGpu = Convert.ToBoolean(payload["showGpu"]);
                if (payload.ContainsKey("showCpuRam") && payload["showCpuRam"] != null) c.ShowCpuRam = Convert.ToBoolean(payload["showCpuRam"]);
                if (payload.ContainsKey("showProcessName") && payload["showProcessName"] != null) c.ShowProcessName = Convert.ToBoolean(payload["showProcessName"]);
                if (payload.ContainsKey("hotkeyEnabled") && payload["hotkeyEnabled"] != null)
                {
                    bool nh = Convert.ToBoolean(payload["hotkeyEnabled"]);
                    if (nh != c.HotkeyEnabled) hotkeyChanged = true;
                    c.HotkeyEnabled = nh;
                }
                SaveConfig();
            }

            if (!_headlessMode)
            {
                InvokeHud(delegate
                {
                    if (_hudForm != null)
                    {
                        if (hotkeyChanged) _hudForm.RefreshHotkey();
                        _hudForm.ApplyLayoutAndPosition();
                        _hudForm.Invalidate();
                    }
                });
            }

            ActionResult r = ActionResult.Ok("Aparência do Contador de FPS atualizada!");
            r.Data = GetStatus();
            return r;
        }

        // === ETW REAL-TIME SESSION ===
        private static bool StartEtwSession()
        {
            StopEtwSession();
            try
            {
                int propsSize = Marshal.SizeOf(typeof(EVENT_TRACE_PROPERTIES));
                int bufSize = propsSize + 1024;
                IntPtr buf = Marshal.AllocHGlobal(bufSize);
                try
                {
                    ZeroMem(buf, bufSize);
                    EVENT_TRACE_PROPERTIES p = BuildEtwProps(propsSize, bufSize);
                    Marshal.StructureToPtr(p, buf, false);
                    ControlTrace(0, ETW_SESSION_NAME, buf, EVENT_TRACE_CONTROL_STOP);

                    ZeroMem(buf, bufSize);
                    Marshal.StructureToPtr(p, buf, false);
                    ulong hSession = 0;
                    uint st = StartTrace(out hSession, ETW_SESSION_NAME, buf);
                    if (st != 0) return false;

                    _etwSessionHandle = hSession;
                    Guid dxgi = GUID_DXGI;
                    Guid d3d9 = GUID_D3D9;
                    Guid dwm = GUID_DWM;
                    EnableTraceEx2(hSession, ref dxgi, EVENT_CONTROL_CODE_ENABLE_PROVIDER, 4, 0xFFFFFFFFFFFFFFFF, 0, 0, IntPtr.Zero);
                    EnableTraceEx2(hSession, ref d3d9, EVENT_CONTROL_CODE_ENABLE_PROVIDER, 4, 0xFFFFFFFFFFFFFFFF, 0, 0, IntPtr.Zero);
                    EnableTraceEx2(hSession, ref dwm,  EVENT_CONTROL_CODE_ENABLE_PROVIDER, 4, 0xFFFFFFFFFFFFFFFF, 0, 0, IntPtr.Zero);
                }
                finally { Marshal.FreeHGlobal(buf); }

                _etwCallbackRef = new EventRecordCallback(OnEtwEventRecord);
                EVENT_TRACE_LOGFILE lf = new EVENT_TRACE_LOGFILE();
                lf.LoggerName = ETW_SESSION_NAME;
                lf.ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD;
                lf.EventRecordCallback = _etwCallbackRef;

                ulong hTrace = OpenTrace(ref lf);
                if (hTrace == ulong.MaxValue)
                {
                    StopEtwSession();
                    return false;
                }

                _etwTraceHandle = hTrace;
                _etwRunning = true;
                _etwThread = new Thread(delegate()
                {
                    try
                    {
                        ProcessTrace(new ulong[] { hTrace }, 1, IntPtr.Zero, IntPtr.Zero);
                    }
                    catch { }
                    finally { _etwRunning = false; }
                });
                _etwThread.IsBackground = true;
                _etwThread.Priority = ThreadPriority.BelowNormal;
                _etwThread.Start();
                return true;
            }
            catch
            {
                _etwRunning = false;
                return false;
            }
        }

        private static void StopEtwSession()
        {
            _etwRunning = false;
            try
            {
                if (_etwTraceHandle != 0 && _etwTraceHandle != ulong.MaxValue)
                {
                    CloseTrace(_etwTraceHandle);
                    _etwTraceHandle = 0;
                }
            }
            catch { }

            try
            {
                int propsSize = Marshal.SizeOf(typeof(EVENT_TRACE_PROPERTIES));
                int bufSize = propsSize + 1024;
                IntPtr buf = Marshal.AllocHGlobal(bufSize);
                try
                {
                    ZeroMem(buf, bufSize);
                    EVENT_TRACE_PROPERTIES p = BuildEtwProps(propsSize, bufSize);
                    Marshal.StructureToPtr(p, buf, false);
                    ControlTrace(_etwSessionHandle, ETW_SESSION_NAME, buf, EVENT_TRACE_CONTROL_STOP);
                }
                finally { Marshal.FreeHGlobal(buf); }
                _etwSessionHandle = 0;
            }
            catch { }
        }

        private static EVENT_TRACE_PROPERTIES BuildEtwProps(int propsSize, int bufSize)
        {
            EVENT_TRACE_PROPERTIES p = new EVENT_TRACE_PROPERTIES();
            p.Wnode.BufferSize = (uint)bufSize;
            p.Wnode.Flags = WNODE_FLAG_TRACED_GUID;
            p.Wnode.ClientContext = 1; // QPC
            p.LogFileMode = EVENT_TRACE_REAL_TIME_MODE;
            p.BufferSize = 16;
            p.MinimumBuffers = 2;
            p.MaximumBuffers = 16;
            p.FlushTimer = 1;
            p.LoggerNameOffset = (uint)propsSize;
            return p;
        }

        private static void ZeroMem(IntPtr ptr, int len)
        {
            for (int i = 0; i < len; i++) Marshal.WriteByte(ptr, i, 0);
        }

        private static void OnEtwEventRecord(IntPtr recPtr)
        {
            if (!_isActive) return;
            try
            {
                EVENT_RECORD rec = (EVENT_RECORD)Marshal.PtrToStructure(recPtr, typeof(EVENT_RECORD));
                Guid prov = rec.EventHeader.ProviderId;
                ushort evId = rec.EventHeader.EventDescriptor.Id;
                long ts = rec.EventHeader.TimeStamp;
                uint pid = rec.EventHeader.ProcessId;

                bool isDxgi = (prov == GUID_DXGI && evId == 42) || (prov == GUID_D3D9 && evId == 1);
                bool isDwm = (prov == GUID_DWM && evId == 15);
                if (!isDxgi && !isDwm) return;

                lock (_frameLock)
                {
                    if (isDxgi)
                    {
                        List<long> list;
                        if (!_dxgiFrames.TryGetValue(pid, out list))
                        {
                            list = new List<long>(1024);
                            _dxgiFrames[pid] = list;
                        }
                        list.Add(ts);
                        // Support up to 1500+ FPS over a 2-second rolling window without truncating
                        if (list.Count > 3600) list.RemoveRange(0, list.Count - 2800);
                    }
                    else
                    {
                        _dwmFrames.Add(ts);
                        if (_dwmFrames.Count > 1200) _dwmFrames.RemoveRange(0, _dwmFrames.Count - 800);
                    }
                }
            }
            catch { }
        }

        private static void ComputeMetricsSnapshot()
        {
            // ProcessTrace (without PROCESS_TRACE_MODE_RAW_TIMESTAMP) always delivers EventHeader.TimeStamp
            // in Windows FILETIME format (100-ns ticks since 1601-01-01 UTC = DateTime.UtcNow.ToFileTimeUtc()).
            const long TicksPerSecond = 10000000L;
            long nowFt = DateTime.UtcNow.ToFileTimeUtc();
            long cutoffKeep = nowFt - (TicksPerSecond * 3); // Keep 3s to absorb ETW 1s FlushTimer cleanly
            long staleThreshold = (TicksPerSecond * 25) / 10; // 2.5s idle timeout

            uint fgPid = 0;
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgPid);
            }
            catch { }

            List<long> chosen = null;
            uint chosenPid = 0;
            string source = "DWM";

            lock (_frameLock)
            {
                // Prune stale DXGI processes (> 3s old)
                List<uint> deadPids = new List<uint>();
                foreach (KeyValuePair<uint, List<long>> kv in _dxgiFrames)
                {
                    List<long> lst = kv.Value;
                    int drop = 0;
                    while (drop < lst.Count && lst[drop] < cutoffKeep) drop++;
                    if (drop > 0) lst.RemoveRange(0, drop);
                    if (lst.Count == 0) deadPids.Add(kv.Key);
                }
                for (int i = 0; i < deadPids.Count; i++) _dxgiFrames.Remove(deadPids[i]);

                int dwmDrop = 0;
                while (dwmDrop < _dwmFrames.Count && _dwmFrames[dwmDrop] < cutoffKeep) dwmDrop++;
                if (dwmDrop > 0) _dwmFrames.RemoveRange(0, dwmDrop);

                // Priority 1: Foreground window's DXGI/D3D9 frames
                List<long> fgList;
                if (fgPid != 0 && _dxgiFrames.TryGetValue(fgPid, out fgList) && fgList.Count >= 2 && (nowFt - fgList[fgList.Count - 1]) < staleThreshold)
                {
                    chosen = new List<long>(fgList);
                    chosenPid = fgPid;
                    source = "DXGI (Jogo/App)";
                }
                else
                {
                    // Priority 2: Most active DXGI/D3D9 process in the last 2.5s
                    uint bestPid = 0;
                    int bestCount = 0;
                    foreach (KeyValuePair<uint, List<long>> kv in _dxgiFrames)
                    {
                        List<long> lst = kv.Value;
                        if (lst.Count >= 2 && (nowFt - lst[lst.Count - 1]) < staleThreshold)
                        {
                            if (lst.Count > bestCount)
                            {
                                bestCount = lst.Count;
                                bestPid = kv.Key;
                            }
                        }
                    }
                    if (bestPid != 0)
                    {
                        chosen = new List<long>(_dxgiFrames[bestPid]);
                        chosenPid = bestPid;
                        source = "DXGI";
                    }
                    else if (_dwmFrames.Count >= 2 && (nowFt - _dwmFrames[_dwmFrames.Count - 1]) < staleThreshold)
                    {
                        chosen = new List<long>(_dwmFrames);
                        chosenPid = 0;
                        source = "Desktop (DWM)";
                    }
                }
            }

            if (chosen != null && chosen.Count >= 2)
            {
                // Anchor exact 1.000s window to the newest captured frame timestamp (immune to ETW flush latency!)
                long latestTs = chosen[chosen.Count - 1];
                long win1sStart = latestTs - TicksPerSecond;

                int count1s = 0;
                List<double> deltas = new List<double>(chosen.Count);
                List<double> recentDeltas = new List<double>(128);
                for (int i = 1; i < chosen.Count; i++)
                {
                    double ms = (chosen[i] - chosen[i - 1]) / 10000.0;
                    if (ms > 0.1 && ms < 500.0)
                    {
                        deltas.Add(ms);
                        if (chosen[i] >= win1sStart) recentDeltas.Add(ms);
                    }
                    if (chosen[i] >= win1sStart) count1s++;
                }

                List<double> avgSource = recentDeltas.Count >= 3 ? recentDeltas : deltas;
                double avgMs = 0;
                if (avgSource.Count > 0)
                {
                    double sum = 0;
                    for (int i = 0; i < avgSource.Count; i++) sum += avgSource[i];
                    avgMs = sum / avgSource.Count;
                }

                int fpsFromMs = avgMs > 0.1 ? (int)Math.Round(1000.0 / avgMs) : 0;
                int fps = fpsFromMs > 0 ? fpsFromMs : count1s;
                if (count1s >= 5 && fpsFromMs > 0 && Math.Abs(count1s - fpsFromMs) <= Math.Max(12, fpsFromMs / 3))
                {
                    fps = (int)Math.Round((count1s * 0.55) + (fpsFromMs * 0.45));
                }

                int low1 = fps;
                if (deltas.Count >= 10)
                {
                    List<double> sorted = new List<double>(deltas);
                    sorted.Sort();
                    int idx99 = Math.Min(sorted.Count - 1, (int)Math.Floor(sorted.Count * 0.99));
                    double p99Ms = sorted[idx99];
                    if (p99Ms > 0.1) low1 = Math.Min(fps, Math.Max(1, (int)Math.Round(1000.0 / p99Ms)));
                }

                _liveFps = Math.Max(0, Math.Min(9999, fps));
                _liveFrameTimeMs = avgMs > 0 ? avgMs : (_liveFps > 0 ? 1000.0 / _liveFps : 0);
                _liveLow1Fps = Math.Max(0, low1);
                _liveSource = source;
                _liveProcess = chosenPid != 0 ? GetProcessNameCached(chosenPid) : "Desktop";

                lock (_frameLock)
                {
                    int take = Math.Min(42, deltas.Count);
                    _sparklineMs.Clear();
                    for (int i = deltas.Count - take; i < deltas.Count; i++) _sparklineMs.Add(deltas[i]);
                }
            }
            else
            {
                _liveFps = 0;
                _liveFrameTimeMs = 0;
                _liveLow1Fps = 0;
                _liveProcess = "Idle / Desktop";
                _liveSource = "Aguardando quadros";
            }

            // Refresh GPU/CPU/RAM telemetry every ~1s
            if ((DateTime.UtcNow - _lastTelemetryRead).TotalMilliseconds >= 950)
            {
                _lastTelemetryRead = DateTime.UtcNow;
                try
                {
                    int t, l, f;
                    _liveGpuAvail = DisplayEngine.TryGetNvidiaGpuTelemetry(out t, out l, out f);
                    if (_liveGpuAvail) { _liveGpuTemp = t; _liveGpuLoad = l; }
                    LiveTelemetry tel = HardwareScanner.GetLiveTelemetry();
                    _liveCpu = tel.CpuPercent;
                    _liveRamGb = tel.RamUsedGb;
                }
                catch { }
            }
        }

        private static string GetProcessNameCached(uint pid)
        {
            string name;
            if (_pidNameCache.TryGetValue(pid, out name)) return name;
            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    name = p.ProcessName;
                    if (_pidNameCache.Count > 120) _pidNameCache.Clear();
                    _pidNameCache[pid] = name;
                    return name;
                }
            }
            catch { return "PID " + pid; }
        }

        // === ALWAYS-ON-TOP CLICK-THROUGH WINFORMS HUD THREAD ===
        private static void StartHudThread()
        {
            if (_hudThread != null && _hudThread.IsAlive) return;
            _hudReady.Reset();
            _hudThread = new Thread(delegate()
            {
                try
                {
                    _hudForm = new FpsHudForm();
                    IntPtr ensureHandle = _hudForm.Handle;
                    _hudForm.RefreshHotkey();
                    _hudReady.Set();
                    Application.Run();
                }
                catch
                {
                    _hudReady.Set();
                }
            });
            _hudThread.SetApartmentState(ApartmentState.STA);
            _hudThread.IsBackground = true;
            _hudThread.Start();
            _hudReady.WaitOne(2000);
        }

        private static void InvokeHud(Action act)
        {
            try
            {
                if (_hudForm != null && !_hudForm.IsDisposed && _hudForm.IsHandleCreated)
                    _hudForm.BeginInvoke(act);
            }
            catch { }
        }

        private class FpsHudForm : Form
        {
            private System.Windows.Forms.Timer _refreshTimer;
            private int _topmostTick = 0;
            private bool _hotkeyRegistered = false;

            public FpsHudForm()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                BackColor = Color.FromArgb(20, 20, 22);
                DoubleBuffered = true;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                Size = new Size(280, 34);
                Location = new Point(14, 14);

                _refreshTimer = new System.Windows.Forms.Timer();
                _refreshTimer.Interval = 350;
                _refreshTimer.Tick += OnTick;
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x00080000; // WS_EX_LAYERED
                    cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT (click-through)
                    cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST
                    cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                    cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                    return cp;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0084) // WM_NCHITTEST
                {
                    m.Result = new IntPtr(-1); // HTTRANSPARENT
                    return;
                }
                if (m.Msg == 0x0312 && m.WParam.ToInt32() == HOTKEY_TOGGLE_ID) // WM_HOTKEY
                {
                    ThreadPool.QueueUserWorkItem(delegate { FpsOverlayEngine.SetEnabled(!FpsOverlayEngine.IsActive); });
                    return;
                }
                base.WndProc(ref m);
            }

            public void RefreshHotkey()
            {
                try
                {
                    if (_hotkeyRegistered)
                    {
                        UnregisterHotKey(Handle, HOTKEY_TOGGLE_ID);
                        _hotkeyRegistered = false;
                    }
                    FpsOverlayConfig cfg = EnsureConfigLoaded();
                    if (cfg.HotkeyEnabled)
                    {
                        _hotkeyRegistered = RegisterHotKey(Handle, HOTKEY_TOGGLE_ID, MOD_CONTROL | MOD_SHIFT, (uint)Keys.F);
                    }
                }
                catch { }
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                try
                {
                    if (_refreshTimer != null) _refreshTimer.Stop();
                    if (_hotkeyRegistered) UnregisterHotKey(Handle, HOTKEY_TOGGLE_ID);
                }
                catch { }
                base.OnFormClosing(e);
            }

            public void SetHudVisible(bool show)
            {
                if (show)
                {
                    ApplyLayoutAndPosition();
                    if (!Visible) Show();
                    SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                    _refreshTimer.Start();
                    Invalidate();
                }
                else
                {
                    _refreshTimer.Stop();
                    if (Visible) Hide();
                }
            }

            private float GetScaleMultiplier(string scale)
            {
                if (scale == "small") return 0.85f;
                if (scale == "large") return 1.22f;
                return 1.0f;
            }

            public void ApplyLayoutAndPosition()
            {
                FpsOverlayConfig cfg = EnsureConfigLoaded();
                float s = GetScaleMultiplier(cfg.Scale);
                Opacity = Math.Max(0.4, Math.Min(1.0, cfg.OpacityPercent / 100.0));

                int w, h;
                if (cfg.Layout == "minimal")
                {
                    w = (int)Math.Round(96 * s);
                    h = (int)Math.Round(32 * s);
                }
                else if (cfg.Layout == "detailed")
                {
                    int rows = 1;
                    if (cfg.ShowFrameTime || cfg.ShowLow1Percent) rows++;
                    if (cfg.ShowGpu) rows++;
                    if (cfg.ShowCpuRam) rows++;
                    w = (int)Math.Round(210 * s);
                    h = (int)Math.Round((66 + rows * 20) * s);
                }
                else
                {
                    // Measure exact compact horizontal bar width so there is zero empty space on the right
                    h = (int)Math.Round(34 * s);
                    float measured = 12 * s;
                    using (Graphics g = CreateGraphics())
                    using (Font fBig = new Font("Consolas", 13.5f * s, FontStyle.Bold))
                    using (Font fMed = new Font("Consolas", 9.8f * s, FontStyle.Bold))
                    using (Font fLbl = new Font("Segoe UI", 8.2f * s, FontStyle.Bold))
                    using (Font fSmall = new Font("Consolas", 8.5f * s, FontStyle.Regular))
                    {
                        float sepW = g.MeasureString("│", fSmall).Width;
                        string fpsSample = _liveFps >= 1000 ? "9999" : "999";
                        measured += g.MeasureString(fpsSample, fBig).Width - 2 * s;
                        measured += g.MeasureString("FPS", fLbl).Width + 5 * s;

                        if (cfg.ShowFrameTime)
                        {
                            measured += sepW + g.MeasureString("16.6ms", fMed).Width + 4 * s;
                        }
                        if (cfg.ShowLow1Percent)
                        {
                            measured += sepW + g.MeasureString("1%", fLbl).Width + g.MeasureString("999", fMed).Width + 4 * s;
                        }
                        if (cfg.ShowGpu)
                        {
                            measured += sepW + g.MeasureString("GPU 99% 80°C", fMed).Width + 4 * s;
                        }
                        if (cfg.ShowCpuRam)
                        {
                            measured += sepW + g.MeasureString("CPU 99%", fMed).Width + 4 * s;
                        }
                        if (cfg.ShowProcessName)
                        {
                            measured += sepW + g.MeasureString("VALORANT-Win", fSmall).Width + 4 * s;
                        }
                        measured += 10 * s;
                    }
                    w = Math.Max((int)Math.Round(100 * s), (int)Math.Ceiling(measured));
                }

                Rectangle scr = Screen.PrimaryScreen.Bounds;
                try
                {
                    IntPtr fg = GetForegroundWindow();
                    if (fg != IntPtr.Zero) scr = Screen.FromHandle(fg).Bounds;
                }
                catch { }
                int margin = 14;
                int x = margin;
                int y = margin;
                if (cfg.Position == "top-right") { x = scr.Right - w - margin; y = scr.Top + margin; }
                else if (cfg.Position == "bottom-left") { x = scr.Left + margin; y = scr.Bottom - h - margin - 42; }
                else if (cfg.Position == "bottom-right") { x = scr.Right - w - margin; y = scr.Bottom - h - margin - 42; }
                else { x = scr.Left + margin; y = scr.Top + margin; }

                bool sizeChanged = (Size.Width != w || Size.Height != h);
                Size = new Size(w, h);
                Location = new Point(x, y);

                if (sizeChanged || Region == null)
                {
                    int rad = (int)Math.Round(9 * s);
                    using (GraphicsPath rp = RoundedRect(new Rectangle(0, 0, w, h), rad))
                    {
                        Region old = Region;
                        Region = new Region(rp);
                        if (old != null) old.Dispose();
                    }
                }
            }

            private void OnTick(object sender, EventArgs e)
            {
                if (!_isActive) { SetHudVisible(false); return; }
                ComputeMetricsSnapshot();
                _topmostTick++;
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                if (_topmostTick % 8 == 0) ApplyLayoutAndPosition();
                Invalidate();
            }

            private Color ResolveFpsColor(FpsOverlayConfig cfg, int fps)
            {
                if (cfg.AccentColor == "emerald") return Color.FromArgb(52, 211, 153);
                if (cfg.AccentColor == "white") return Color.FromArgb(244, 244, 245);
                if (cfg.AccentColor == "cyan") return Color.FromArgb(56, 189, 248);
                if (cfg.AccentColor == "amber") return Color.FromArgb(251, 191, 36);
                if (cfg.AccentColor == "rose") return Color.FromArgb(251, 113, 133);
                // Auto semantic FPS coloring
                if (fps <= 0) return Color.FromArgb(161, 161, 170);
                if (fps >= 90) return Color.FromArgb(52, 211, 153);
                if (fps >= 45) return Color.FromArgb(251, 191, 36);
                return Color.FromArgb(251, 113, 133);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Color.FromArgb(20, 20, 22));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                FpsOverlayConfig cfg = EnsureConfigLoaded();
                float s = GetScaleMultiplier(cfg.Scale);

                Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
                int r = (int)Math.Round(9 * s);
                using (GraphicsPath path = RoundedRect(rect, r))
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 20, 20, 22)))
                using (Pen border = new Pen(Color.FromArgb(255, 68, 68, 76), 1.4f))
                {
                    g.FillPath(bg, path);
                    g.DrawPath(border, path);
                }

                Color fpsCol = ResolveFpsColor(cfg, _liveFps);
                string fpsTxt = _liveFps > 0 ? _liveFps.ToString() : "--";

                using (Font fBig = new Font("Consolas", 13.5f * s, FontStyle.Bold))
                using (Font fMed = new Font("Consolas", 9.8f * s, FontStyle.Bold))
                using (Font fLbl = new Font("Segoe UI", 8.2f * s, FontStyle.Bold))
                using (Font fSmall = new Font("Consolas", 8.5f * s, FontStyle.Regular))
                using (SolidBrush bFps = new SolidBrush(fpsCol))
                using (SolidBrush bMain = new SolidBrush(Color.FromArgb(244, 244, 245)))
                using (SolidBrush bDim = new SolidBrush(Color.FromArgb(156, 163, 175)))
                using (SolidBrush bSep = new SolidBrush(Color.FromArgb(82, 82, 91)))
                {
                    if (cfg.Layout == "minimal")
                    {
                        float x = 11 * s;
                        float y = 6 * s;
                        g.DrawString(fpsTxt, fBig, bFps, x, y);
                        SizeF sz = g.MeasureString(fpsTxt, fBig);
                        g.DrawString("FPS", fLbl, bDim, x + sz.Width - 2 * s, y + 5 * s);
                    }
                    else if (cfg.Layout == "compact")
                    {
                        float x = 11 * s;
                        float cy = (Height - 20 * s) / 2f;
                        g.DrawString(fpsTxt, fBig, bFps, x, cy - 2 * s);
                        x += g.MeasureString(fpsTxt, fBig).Width - 2 * s;
                        g.DrawString("FPS", fLbl, bDim, x, cy + 3 * s);
                        x += g.MeasureString("FPS", fLbl).Width + 6 * s;

                        if (cfg.ShowFrameTime)
                        {
                            x = DrawSep(g, fSmall, bSep, x, cy + 2 * s);
                            string ft = (_liveFrameTimeMs > 0 ? _liveFrameTimeMs.ToString("0.0") : "--") + "ms";
                            g.DrawString(ft, fMed, bMain, x, cy + 1.5f * s);
                            x += g.MeasureString(ft, fMed).Width + 4 * s;
                        }
                        if (cfg.ShowLow1Percent)
                        {
                            x = DrawSep(g, fSmall, bSep, x, cy + 2 * s);
                            g.DrawString("1%", fLbl, bDim, x, cy + 3 * s);
                            x += g.MeasureString("1%", fLbl).Width;
                            string l1 = _liveLow1Fps > 0 ? _liveLow1Fps.ToString() : "--";
                            g.DrawString(l1, fMed, bMain, x, cy + 1.5f * s);
                            x += g.MeasureString(l1, fMed).Width + 4 * s;
                        }
                        if (cfg.ShowGpu && _liveGpuAvail)
                        {
                            x = DrawSep(g, fSmall, bSep, x, cy + 2 * s);
                            string gpuStr = string.Format("GPU {0}% {1}°C", _liveGpuLoad, _liveGpuTemp);
                            g.DrawString(gpuStr, fMed, bMain, x, cy + 1.5f * s);
                            x += g.MeasureString(gpuStr, fMed).Width + 4 * s;
                        }
                        if (cfg.ShowCpuRam)
                        {
                            x = DrawSep(g, fSmall, bSep, x, cy + 2 * s);
                            string cpuStr = string.Format("CPU {0:0}%", _liveCpu);
                            g.DrawString(cpuStr, fMed, bMain, x, cy + 1.5f * s);
                            x += g.MeasureString(cpuStr, fMed).Width + 4 * s;
                        }
                        if (cfg.ShowProcessName && !string.IsNullOrEmpty(_liveProcess))
                        {
                            x = DrawSep(g, fSmall, bSep, x, cy + 2 * s);
                            string pn = _liveProcess.Length > 12 ? _liveProcess.Substring(0, 12) : _liveProcess;
                            g.DrawString(pn, fSmall, bDim, x, cy + 2.5f * s);
                        }
                    }
                    else
                    {
                        // Detailed vertical card with live frametime sparkline
                        float pad = 12 * s;
                        float y = 9 * s;
                        g.DrawString(fpsTxt, fBig, bFps, pad, y);
                        SizeF sz = g.MeasureString(fpsTxt, fBig);
                        g.DrawString("FPS", fLbl, bDim, pad + sz.Width - 2 * s, y + 5 * s);
                        string tag = string.IsNullOrEmpty(_liveProcess) ? "gg HUD" : (_liveProcess.Length > 14 ? _liveProcess.Substring(0, 14) : _liveProcess);
                        SizeF tagSz = g.MeasureString(tag, fSmall);
                        g.DrawString(tag, fSmall, bDim, Width - pad - tagSz.Width, y + 4 * s);
                        y += 26 * s;

                        // Mini frametime sparkline
                        Rectangle graphRect = new Rectangle((int)pad, (int)y, Width - (int)(pad * 2), (int)(22 * s));
                        using (SolidBrush gb = new SolidBrush(Color.FromArgb(255, 13, 13, 15)))
                            g.FillRectangle(gb, graphRect);
                        DrawSparkline(g, graphRect, fpsCol);
                        y += 28 * s;

                        if (cfg.ShowFrameTime || cfg.ShowLow1Percent)
                        {
                            string line = string.Format("FT {0}ms   1% Low {1}",
                                _liveFrameTimeMs > 0 ? _liveFrameTimeMs.ToString("0.0") : "--",
                                _liveLow1Fps > 0 ? _liveLow1Fps.ToString() : "--");
                            g.DrawString(line, fSmall, bMain, pad, y);
                            y += 18 * s;
                        }
                        if (cfg.ShowGpu)
                        {
                            string line = _liveGpuAvail
                                ? string.Format("GPU  {0}%   {1}°C", _liveGpuLoad, _liveGpuTemp)
                                : "GPU  NVAPI N/D";
                            g.DrawString(line, fSmall, bMain, pad, y);
                            y += 18 * s;
                        }
                        if (cfg.ShowCpuRam)
                        {
                            string line = string.Format("CPU  {0:0}%   RAM {1:0.0} GB", _liveCpu, _liveRamGb);
                            g.DrawString(line, fSmall, bMain, pad, y);
                        }
                    }
                }
            }

            private float DrawSep(Graphics g, Font f, Brush b, float x, float y)
            {
                g.DrawString("│", f, b, x, y);
                return x + g.MeasureString("│", f).Width;
            }

            private void DrawSparkline(Graphics g, Rectangle area, Color col)
            {
                List<double> pts;
                lock (_frameLock) { pts = new List<double>(_sparklineMs); }
                if (pts.Count < 2) return;
                double maxMs = 33.3;
                for (int i = 0; i < pts.Count; i++) if (pts[i] > maxMs) maxMs = Math.Min(80.0, pts[i]);

                PointF[] poly = new PointF[pts.Count];
                for (int i = 0; i < pts.Count; i++)
                {
                    float px = area.Left + (float)i / (pts.Count - 1) * area.Width;
                    float norm = (float)Math.Min(1.0, pts[i] / maxMs);
                    float py = area.Bottom - 2 - norm * (area.Height - 4);
                    poly[i] = new PointF(px, py);
                }
                using (Pen p = new Pen(col, 1.5f)) g.DrawLines(p, poly);
            }

            private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
            {
                int d = radius * 2;
                GraphicsPath p = new GraphicsPath();
                p.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
                p.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
                p.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
                p.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                return p;
            }
        }
    }
}
