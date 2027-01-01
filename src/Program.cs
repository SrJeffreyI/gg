using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public class Program
    {
        private static HttpListener _listener;
        private static HardwareProfile _cachedHardware;
        private static object _scanLock = new object();
        private static int _port = 48720;
        private static volatile bool _running = true;
        private static string _uiDir;
        private static readonly string _sessionToken = Guid.NewGuid().ToString("N");
        private static readonly string _bootId = Guid.NewGuid().ToString("N");
        private static object _rebootLock = new object();
        private static HashSet<string> _pendingRebootReasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static string _baseUrl = "";
        private static NotifyIcon _trayIcon = null;
        private static Mutex _instanceMutex = null;
        private static EventWaitHandle _activateEvent = null;
        private const string SingleInstanceMutexName = @"Local\ggControlPanel_SingleInstance_v1";
        private const string SingleInstanceEventName = @"Local\ggControlPanel_ActivateEvent_v1";

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        public static void MarkRebootPending(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return;
            lock (_rebootLock) { _pendingRebootReasons.Add(reason.Trim()); }
        }

        public static List<string> GetPendingRebootReasons()
        {
            lock (_rebootLock) { return new List<string>(_pendingRebootReasons); }
        }

        public static bool IsStartWithWindowsTrayEnabled()
        {
            string val = HardwareScanner.ReadString(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "ggControlPanel", "");
            return !string.IsNullOrWhiteSpace(val);
        }

        public static ActionResult SetStartWithWindowsTray(bool enable)
        {
            return SettingsEngine.SetWindowsAutostart(enable, true);
        }

        public static void RequestGracefulShutdownForRestart()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(350);
                _running = false;
                try { FpsOverlayEngine.Shutdown(); } catch { }
                try { DisplayEngine.Shutdown(); } catch { }
                try { if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); } } catch { }
                try { if (_listener != null) _listener.Stop(); } catch { }
                ReleaseSingleInstanceHandles();
                Environment.Exit(0);
            });
        }

        private static void ReleaseSingleInstanceHandles()
        {
            try { if (_activateEvent != null) { _activateEvent.Close(); _activateEvent = null; } } catch { }
            try { if (_instanceMutex != null) { _instanceMutex.ReleaseMutex(); _instanceMutex.Dispose(); _instanceMutex = null; } } catch { }
        }

        private static bool AcquireSingleInstanceOrActivateExisting(bool restarting, bool skipSingleInstance)
        {
            if (skipSingleInstance) return true;
            try
            {
                bool createdNew;
                _instanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew);

                if (!createdNew && restarting)
                {
                    // Auto-update restart: wait briefly for the previous gg.exe to release the mutex
                    try
                    {
                        createdNew = _instanceMutex.WaitOne(6000, false);
                    }
                    catch (AbandonedMutexException)
                    {
                        createdNew = true;
                    }
                }

                if (!createdNew)
                {
                    // Already running! Allow existing process to take foreground and wake it up to focus/open the panel
                    try { AllowSetForegroundWindow(-1); } catch { }
                    try
                    {
                        using (EventWaitHandle ev = EventWaitHandle.OpenExisting(SingleInstanceEventName))
                        {
                            ev.Set();
                        }
                    }
                    catch { }
                    try { _instanceMutex.Dispose(); _instanceMutex = null; } catch { }
                    return false;
                }

                _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstanceEventName);
                Thread watcher = new Thread(delegate()
                {
                    while (_running && _activateEvent != null)
                    {
                        try
                        {
                            if (_activateEvent.WaitOne(1000))
                            {
                                if (!_running) break;
                                FocusOrLaunchAppWindow(_baseUrl);
                            }
                        }
                        catch
                        {
                            if (!_running) break;
                            Thread.Sleep(500);
                        }
                    }
                });
                watcher.IsBackground = true;
                watcher.Start();
                return true;
            }
            catch
            {
                return true;
            }
        }

        private static IntPtr FindExistingPanelWindow()
        {
            IntPtr found = IntPtr.Zero;
            try
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    StringBuilder sb = new StringBuilder(256);
                    int len = GetWindowText(hWnd, sb, sb.Capacity);
                    if (len <= 0) return true;
                    string title = sb.ToString();
                    if (title.StartsWith("gg — Painel", StringComparison.OrdinalIgnoreCase) ||
                        title.StartsWith("gg - Painel", StringComparison.OrdinalIgnoreCase))
                    {
                        found = hWnd;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        private static void FocusOrLaunchAppWindow(string url)
        {
            try
            {
                IntPtr existing = FindExistingPanelWindow();
                if (existing != IntPtr.Zero)
                {
                    const int SW_SHOW = 5;
                    const int SW_RESTORE = 9;
                    IntPtr fg = GetForegroundWindow();
                    uint dummy;
                    uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out dummy) : 0;
                    uint curThread = GetCurrentThreadId();
                    bool attached = false;
                    if (fgThread != 0 && fgThread != curThread)
                    {
                        attached = AttachThreadInput(curThread, fgThread, true);
                    }
                    try
                    {
                        ShowWindow(existing, IsIconic(existing) ? SW_RESTORE : SW_SHOW);
                        BringWindowToTop(existing);
                        SetForegroundWindow(existing);
                    }
                    finally
                    {
                        if (attached) AttachThreadInput(curThread, fgThread, false);
                    }
                    return;
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(url))
                LaunchAppWindow(url);
        }

        [STAThread]
        public static void Main(string[] args)
        {
            SupportEngine.InstallGlobalHandlers();
            bool noBrowser = false;
            bool startTrayOnly = false;
            bool restarting = false;
            int customPort = 0;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--no-browser" || a == "--headless") noBrowser = true;
                else if (a == "--tray" || a == "--minimized") startTrayOnly = true;
                else if (a == "--restarting") restarting = true;
                else if (a.StartsWith("--port=")) int.TryParse(a.Substring(7), out customPort);
            }

            // Enforce single instance (clicking desktop shortcut while minimized/in tray focuses or opens existing instance!)
            bool skipSingleInstance = noBrowser && customPort > 0;
            if (!AcquireSingleInstanceOrActivateExisting(restarting, skipSingleInstance))
            {
                return;
            }

            _uiDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui");
            _port = customPort > 0 ? customPort : FindAvailablePort(48720);

            GameModeEngine.Initialize();
            DisplayEngine.Initialize();
            SettingsEngine.Initialize();
            FpsOverlayEngine.Initialize(noBrowser);

            // Start HTTP listener immediately (with brief retry if restarting on the exact same port)
            _listener = new HttpListener();
            string prefix = string.Format("http://127.0.0.1:{0}/", _port);
            _baseUrl = prefix;
            _listener.Prefixes.Add(prefix);

            bool started = false;
            for (int attempt = 0; attempt < (restarting ? 12 : 1); attempt++)
            {
                try
                {
                    _listener.Start();
                    started = true;
                    break;
                }
                catch (Exception ex)
                {
                    if (attempt == (restarting ? 11 : 0))
                    {
                        Console.Error.WriteLine("Erro ao iniciar servidor local gg: " + ex.Message);
                        return;
                    }
                    Thread.Sleep(250);
                }
            }
            if (!started) return;

            Console.WriteLine("gg Engine ativo em " + prefix);

            // Warm up perf counters and kick off initial hardware scan in background
            ThreadPool.QueueUserWorkItem(delegate { HardwareScanner.WarmUpCounters(); GetOrScanHardware(true); });

            // Start System Tray icon when not headless
            if (!noBrowser)
            {
                StartTrayIconThread();
                if (!startTrayOnly && !restarting)
                {
                    LaunchAppWindow(prefix);
                }
            }

            // Main accept loop
            while (_running && _listener.IsListening)
            {
                try
                {
                    HttpListenerContext ctx = _listener.GetContext();
                    ThreadPool.QueueUserWorkItem(delegate { HandleRequest(ctx); });
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        public static void InvalidateHardwareCache()
        {
            lock (_scanLock)
            {
                _cachedHardware = null;
            }
        }

        private static HardwareProfile GetOrScanHardware(bool force)
        {
            lock (_scanLock)
            {
                if (_cachedHardware == null || force)
                {
                    _cachedHardware = HardwareScanner.ScanSystem();
                }
                return _cachedHardware;
            }
        }

        private static bool IsAllowedLocalRequest(HttpListenerRequest req, bool requireToken)
        {
            string host = (req.UserHostName ?? "").ToLowerInvariant();
            string expected1 = "127.0.0.1:" + _port;
            string expected2 = "localhost:" + _port;
            if (host != expected1 && host != expected2) return false;

            string origin = req.Headers["Origin"];
            if (!string.IsNullOrEmpty(origin))
            {
                string o = origin.TrimEnd('/').ToLowerInvariant();
                if (o != "http://" + expected1 && o != "http://" + expected2) return false;
            }

            if (requireToken)
            {
                string token = req.Headers["X-Velox-Token"];
                if (!string.Equals(token, _sessionToken, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static void HandleRequest(HttpListenerContext ctx)
        {
            HttpListenerRequest req = ctx.Request;
            HttpListenerResponse res = ctx.Response;
            res.Headers.Add("Cache-Control", "no-store, no-cache, must-revalidate");
            res.Headers.Add("X-Content-Type-Options", "nosniff");

            try
            {
                string path = req.Url.AbsolutePath;
                if (path.StartsWith("/api/"))
                {
                    bool isMutation = !string.Equals(req.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase);
                    if (!IsAllowedLocalRequest(req, isMutation))
                    {
                        WriteJson(res, 403, ActionResult.Fail("Acesso negado: origem ou token de sessão inválido."));
                        return;
                    }
                    HandleApi(path, req, res);
                }
                else
                {
                    if (!IsAllowedLocalRequest(req, false))
                    {
                        res.StatusCode = 403;
                        return;
                    }
                    ServeStaticFile(path, res);
                }
            }
            catch (Exception ex)
            {
                SupportEngine.LogError("ERROR", "HTTP " + (req != null && req.Url != null ? req.Url.AbsolutePath : "request"), ex.Message, ex.ToString());
                WriteJson(res, 500, ActionResult.Fail("Erro interno: " + ex.Message));
            }
            finally
            {
                try { res.OutputStream.Close(); } catch { }
            }
        }

        private static void HandleApi(string path, HttpListenerRequest req, HttpListenerResponse res)
        {
            // Raw binary upload route for .exe / .zip in-place updates
            if (path == "/api/update/upload" && req.HttpMethod == "POST")
            {
                string fname = req.QueryString["name"] ?? "gg.exe";
                using (MemoryStream ms = new MemoryStream())
                {
                    req.InputStream.CopyTo(ms);
                    ActionResult ur = UpdateEngine.StageUploadedBytesAndApply(fname, ms.ToArray(), _port, _bootId);
                    WriteJson(res, 200, ur);
                }
                return;
            }

            string body = "";
            if (req.HttpMethod == "POST")
            {
                using (StreamReader sr = new StreamReader(req.InputStream, Encoding.UTF8))
                {
                    body = sr.ReadToEnd();
                }
            }

            Dictionary<string, object> payload = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try { payload = JsonHelper.Deserialize<Dictionary<string, object>>(body); } catch { }
            }
            if (payload == null) payload = new Dictionary<string, object>();

            if (path == "/api/overview")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                List<TweakItem> tweaks = TweakEngine.GetAllTweaks(hw);
                SetupAnalysis analysis = AdvisorEngine.Analyze(hw, tweaks);
                LiveTelemetry tel = HardwareScanner.GetLiveTelemetry();

                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["hardware"] = hw;
                resp["analysis"] = analysis;
                resp["tweaks"] = tweaks;
                resp["telemetry"] = tel;
                resp["gameMode"] = GameModeEngine.GetStatus();
                resp["profiles"] = ProfileEngine.GetAll();
                resp["settings"] = SettingsEngine.GetSettings();
                resp["port"] = _port;
                resp["isAdmin"] = HardwareScanner.IsRunningAsAdmin();
                WriteJson(res, 200, resp);
                return;
            }

            if (path == "/api/rescan")
            {
                HardwareProfile hw = GetOrScanHardware(true);
                List<TweakItem> tweaks = TweakEngine.GetAllTweaks(hw);
                SetupAnalysis analysis = AdvisorEngine.Analyze(hw, tweaks);
                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["hardware"] = hw;
                resp["analysis"] = analysis;
                resp["tweaks"] = tweaks;
                resp["isAdmin"] = HardwareScanner.IsRunningAsAdmin();
                WriteJson(res, 200, resp);
                return;
            }

            if (path == "/api/telemetry")
            {
                WriteJson(res, 200, HardwareScanner.GetLiveTelemetry());
                return;
            }

            if (path == "/api/processes/top")
            {
                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["telemetry"] = HardwareScanner.GetLiveTelemetry();
                resp["processes"] = HardwareScanner.GetTopProcesses();
                WriteJson(res, 200, resp);
                return;
            }

            if (path == "/api/processes/kill")
            {
                int pid = 0;
                if (payload.ContainsKey("pid") && payload["pid"] != null) int.TryParse(payload["pid"].ToString(), out pid);
                WriteJson(res, 200, HardwareScanner.KillProcessSafe(pid));
                return;
            }

            if (path == "/api/tweak")
            {
                string id = GetStr(payload, "id");
                bool enable = GetBool(payload, "enable", true);
                HardwareProfile hw = GetOrScanHardware(false);
                ActionResult r = TweakEngine.ApplyTweak(id, enable, hw);
                // Refresh OS power/registry snapshot
                hw = GetOrScanHardware(true);
                List<TweakItem> tweaks = TweakEngine.GetAllTweaks(hw);
                SetupAnalysis analysis = AdvisorEngine.Analyze(hw, tweaks);
                Dictionary<string, object> extra = new Dictionary<string, object>();
                extra["tweaks"] = tweaks;
                extra["analysis"] = analysis;
                extra["hardware"] = hw;
                r.Data = extra;
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/boost/smart")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                ActionResult r = TweakEngine.ApplySmartBoost(hw);
                hw = GetOrScanHardware(true);
                List<TweakItem> tweaks = TweakEngine.GetAllTweaks(hw);
                SetupAnalysis analysis = AdvisorEngine.Analyze(hw, tweaks);
                Dictionary<string, object> extra = new Dictionary<string, object>();
                extra["tweaks"] = tweaks;
                extra["analysis"] = analysis;
                extra["hardware"] = hw;
                r.Data = extra;
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/boost/revert-all")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                ActionResult r = TweakEngine.RevertAllTweaks(hw);
                hw = GetOrScanHardware(true);
                List<TweakItem> tweaks = TweakEngine.GetAllTweaks(hw);
                SetupAnalysis analysis = AdvisorEngine.Analyze(hw, tweaks);
                Dictionary<string, object> extra = new Dictionary<string, object>();
                extra["tweaks"] = tweaks;
                extra["analysis"] = analysis;
                extra["hardware"] = hw;
                r.Data = extra;
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/cleaner/scan")
            {
                WriteJson(res, 200, CleanerEngine.ScanJunkCategories());
                return;
            }

            if (path == "/api/cleaner/run")
            {
                List<string> ids = new List<string>();
                if (payload.ContainsKey("ids") && payload["ids"] is System.Collections.ArrayList)
                {
                    foreach (object o in (System.Collections.ArrayList)payload["ids"])
                        if (o != null) ids.Add(o.ToString());
                }
                else if (payload.ContainsKey("ids") && payload["ids"] is object[])
                {
                    foreach (object o in (object[])payload["ids"])
                        if (o != null) ids.Add(o.ToString());
                }
                ActionResult r = CleanerEngine.CleanJunk(ids);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/memory/flush")
            {
                WriteJson(res, 200, CleanerEngine.FlushStandbyMemory());
                return;
            }

            if (path == "/api/startup")
            {
                WriteJson(res, 200, CleanerEngine.GetStartupItems());
                return;
            }

            if (path == "/api/startup/toggle")
            {
                string id = GetStr(payload, "id");
                bool enable = GetBool(payload, "enable", false);
                WriteJson(res, 200, CleanerEngine.ToggleStartupItem(id, enable));
                return;
            }

            if (path == "/api/debloat")
            {
                WriteJson(res, 200, CleanerEngine.GetRemovableUwpApps());
                return;
            }

            if (path == "/api/debloat/remove")
            {
                string pkg = GetStr(payload, "packageName");
                WriteJson(res, 200, CleanerEngine.RemoveUwpApp(pkg));
                return;
            }

            if (path == "/api/debloat/extreme")
            {
                List<string> pkgs = new List<string>();
                if (payload.ContainsKey("packages") && payload["packages"] is System.Collections.ArrayList)
                {
                    foreach (object o in (System.Collections.ArrayList)payload["packages"])
                        if (o != null) pkgs.Add(o.ToString());
                }
                else if (payload.ContainsKey("packages") && payload["packages"] is object[])
                {
                    foreach (object o in (object[])payload["packages"])
                        if (o != null) pkgs.Add(o.ToString());
                }
                bool removeOneDrive = GetBool(payload, "removeOneDrive", false);
                bool blockReinstall = GetBool(payload, "blockReinstall", true);
                ActionResult r = CleanerEngine.RunExtremeDebloat(pkgs, removeOneDrive, blockReinstall);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/debloat/progress")
            {
                WriteJson(res, 200, CleanerEngine.GetExtremeDebloatProgress());
                return;
            }

            if (path == "/api/network/dns-benchmark")
            {
                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["adapter"] = HardwareScanner.ScanActiveNetwork();
                resp["providers"] = NetworkEngine.BenchmarkDns();
                WriteJson(res, 200, resp);
                return;
            }

            if (path == "/api/network/set-dns")
            {
                string p = GetStr(payload, "primary");
                string s = GetStr(payload, "secondary");
                bool dhcp = GetBool(payload, "dhcp", false);
                WriteJson(res, 200, NetworkEngine.ApplyDns(p, s, dhcp));
                return;
            }

            if (path == "/api/network/flush")
            {
                bool full = GetBool(payload, "fullReset", false);
                WriteJson(res, 200, NetworkEngine.FlushNetwork(full));
                return;
            }

            if (path == "/api/network/nic-optimize")
            {
                bool enable = GetBool(payload, "enable", true);
                WriteJson(res, 200, NetworkEngine.OptimizeNicGaming(enable));
                return;
            }

            if (path == "/api/network/jitter-test")
            {
                WriteJson(res, 200, NetworkEngine.RunJitterTest());
                return;
            }

            if (path == "/api/gamemode/status")
            {
                WriteJson(res, 200, GameModeEngine.GetStatus());
                return;
            }

            if (path == "/api/gamemode/toggle")
            {
                bool active = GetBool(payload, "active", true);
                ActionResult r = active ? GameModeEngine.Activate("", false) : GameModeEngine.Deactivate();
                r.Data = GameModeEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/gamemode/autodetect")
            {
                bool enabled = GetBool(payload, "enabled", false);
                ActionResult r = GameModeEngine.SetAutoDetect(enabled);
                r.Data = GameModeEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/gamemode/add-game")
            {
                string name = GetStr(payload, "processName");
                ActionResult r = GameModeEngine.AddWatchedGame(name);
                r.Data = GameModeEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/gamemode/islc")
            {
                bool enable = GetBool(payload, "enabled", false);
                int threshold = GetInt(payload, "thresholdMb", 2048);
                ActionResult r = GameModeEngine.SetAutoIslc(enable, threshold);
                r.Data = GameModeEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/gamemode/audio")
            {
                string prof = GetStr(payload, "profile");
                ActionResult r = GameModeEngine.SetAutoAudioProfile(prof);
                r.Data = GameModeEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/input/status")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                WriteJson(res, 200, InputLatencyEngine.GetInputStatus(hw));
                return;
            }

            if (path == "/api/input/tweak")
            {
                string id = GetStr(payload, "id");
                bool enable = GetBool(payload, "enable", true);
                ActionResult r = InputLatencyEngine.ApplyInputTweak(id, enable);
                HardwareProfile hw = GetOrScanHardware(false);
                r.Data = InputLatencyEngine.GetInputStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/input/timer")
            {
                bool enable = GetBool(payload, "enable", true);
                ActionResult r = InputLatencyEngine.SetTimerBoost(enable);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/input/apply-pack")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                ActionResult r = InputLatencyEngine.ApplyZeroInputLagPack(hw);
                r.Data = InputLatencyEngine.GetInputStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/games/scan")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                List<DetectedGameProfile> games = GameAdvisorEngine.ScanAndBuildProfiles(hw);
                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["games"] = games;
                resp["installedCount"] = games.FindAll(g => g.IsInstalled).Count;
                resp["runningCount"] = games.FindAll(g => g.IsRunning).Count;
                resp["monitorHz"] = hw.PrimaryRefreshRateHz;
                resp["gpuName"] = hw.PrimaryGpu != null ? hw.PrimaryGpu.Name : "GPU";
                WriteJson(res, 200, resp);
                return;
            }

            if (path == "/api/games/apply-profile")
            {
                string exePath = GetStr(payload, "exePath");
                string exeName = GetStr(payload, "exeName");
                bool enable = GetBool(payload, "enable", true);
                bool includeIfeo = GetBool(payload, "includeIfeo", false);
                ActionResult r = GameAdvisorEngine.ApplyGameProfile(exePath, exeName, enable, includeIfeo);
                HardwareProfile hw = GetOrScanHardware(false);
                r.Data = GameAdvisorEngine.ScanAndBuildProfiles(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/display/status")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                WriteJson(res, 200, DisplayEngine.GetStatus(hw));
                return;
            }

            if (path == "/api/display/apply-max")
            {
                string dev = GetStr(payload, "deviceName");
                ActionResult r = DisplayEngine.ApplyMaxResolutionAndHz(dev);
                HardwareProfile hw = GetOrScanHardware(true);
                r.Data = DisplayEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/display/set-mode")
            {
                string dev = GetStr(payload, "deviceName");
                int w = GetInt(payload, "width", 1920);
                int h = GetInt(payload, "height", 1080);
                int hz = GetInt(payload, "hz", 60);
                ActionResult r = DisplayEngine.SetDisplayMode(dev, w, h, hz);
                HardwareProfile hw = GetOrScanHardware(true);
                r.Data = DisplayEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/display/color")
            {
                double gamma = GetDouble(payload, "gamma", 1.0);
                int brightness = GetInt(payload, "brightness", 0);
                int contrast = GetInt(payload, "contrast", 100);
                int warmth = GetInt(payload, "warmth", 0);
                int vibrance = GetInt(payload, "vibrance", -1);
                string preset = GetStr(payload, "preset");
                bool reset = GetBool(payload, "reset", false);
                ActionResult r = DisplayEngine.ApplyColorProfile(gamma, brightness, contrast, warmth, vibrance, preset, reset);
                r.Data = DisplayEngine.GetColorState();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/display/vibrance")
            {
                int percent = GetInt(payload, "percent", 50);
                ActionResult r = DisplayEngine.SetNvidiaVibrance(percent);
                r.Data = DisplayEngine.GetColorState();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/display/color-lock")
            {
                bool enable = GetBool(payload, "enable", true);
                ActionResult r = DisplayEngine.SetColorLock(enable);
                r.Data = DisplayEngine.GetColorState();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/display/tweak")
            {
                string id = GetStr(payload, "id");
                bool enable = GetBool(payload, "enable", true);
                ActionResult r = DisplayEngine.ApplyDisplayTweak(id, enable);
                HardwareProfile hw = GetOrScanHardware(false);
                r.Data = DisplayEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/services/status")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                WriteJson(res, 200, ServicesEngine.GetStatus(hw));
                return;
            }

            if (path == "/api/services/set")
            {
                string name = GetStr(payload, "name");
                string mode = GetStr(payload, "mode");
                ActionResult r = ServicesEngine.SetServiceMode(name, mode);
                HardwareProfile hw = GetOrScanHardware(false);
                r.Data = ServicesEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/services/profile")
            {
                string profile = GetStr(payload, "profile");
                bool groupSvchost = GetBool(payload, "groupSvchost", false);
                ActionResult r = ServicesEngine.ApplyProfile(profile, GetOrScanHardware(false), groupSvchost);
                HardwareProfile hw = GetOrScanHardware(false);
                r.Data = ServicesEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/services/svchost")
            {
                bool enable = GetBool(payload, "enable", true);
                HardwareProfile hw = GetOrScanHardware(false);
                ActionResult r = ServicesEngine.SetSvchostGrouping(enable, hw);
                r.Data = ServicesEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/services/trim-now")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                ActionResult r = ServicesEngine.TrimProcessesNow(hw);
                r.Data = ServicesEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/services/extra")
            {
                string kind = GetStr(payload, "kind");
                bool enable = GetBool(payload, "enable", true);
                ActionResult r;
                if (kind == "bg_apps") r = ServicesEngine.SetBackgroundAppsDisabled(enable);
                else if (kind == "edge_bg") r = ServicesEngine.SetEdgeBackgroundDisabled(enable);
                else if (kind == "telemetry_tasks") r = ServicesEngine.SetTelemetryTasksDisabled(enable);
                else r = ActionResult.Fail("Opção desconhecida: " + kind);
                HardwareProfile hw = GetOrScanHardware(false);
                r.Data = ServicesEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/profiles")
            {
                WriteJson(res, 200, ProfileEngine.GetAll());
                return;
            }

            if (path == "/api/profiles/save")
            {
                OptimizationProfile prof = new OptimizationProfile();
                prof.Name = GetStr(payload, "name");
                prof.Description = GetStr(payload, "description");
                prof.ApplySetupTweaks = GetBool(payload, "applySetupTweaks", true);
                prof.ApplyInputZeroLag = GetBool(payload, "applyInputZeroLag", true);
                prof.ServicesTier = GetStr(payload, "servicesTier");
                prof.GroupSvchost = GetBool(payload, "groupSvchost", false);
                prof.DisableBgApps = GetBool(payload, "disableBgApps", true);
                prof.ColorPreset = GetStr(payload, "colorPreset");
                prof.EnableTimer05ms = GetBool(payload, "enableTimer05ms", false);
                WriteJson(res, 200, ProfileEngine.SaveCustom(prof));
                return;
            }

            if (path == "/api/profiles/delete")
            {
                string id = GetStr(payload, "id");
                WriteJson(res, 200, ProfileEngine.DeleteCustom(id));
                return;
            }

            if (path == "/api/profiles/apply")
            {
                string id = GetStr(payload, "id");
                HardwareProfile hw = GetOrScanHardware(false);
                ActionResult r = ProfileEngine.Apply(id, hw);
                hw = GetOrScanHardware(true);
                List<TweakItem> tweaks = TweakEngine.GetAllTweaks(hw);
                SetupAnalysis analysis = AdvisorEngine.Analyze(hw, tweaks);
                Dictionary<string, object> extra = new Dictionary<string, object>();
                extra["tweaks"] = tweaks;
                extra["analysis"] = analysis;
                extra["hardware"] = hw;
                extra["profiles"] = ProfileEngine.GetAll();
                r.Data = extra;
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/profiles/export")
            {
                WriteJson(res, 200, ProfileEngine.ExportSnapshot());
                return;
            }

            if (path == "/api/profiles/import")
            {
                WriteJson(res, 200, ProfileEngine.ImportSnapshot(payload));
                return;
            }

            if (path == "/api/drivers/status")
            {
                bool forceRefresh = string.Equals(req.QueryString["refresh"], "1", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(req.QueryString["refresh"], "true", StringComparison.OrdinalIgnoreCase);
                string gpuPnpId = req.QueryString["gpuPnpId"] ?? "";
                HardwareProfile hw = GetOrScanHardware(forceRefresh);
                WriteJson(res, 200, DriverEngine.GetStatus(hw, gpuPnpId));
                return;
            }

            if (path == "/api/drivers/check-online")
            {
                string gpuPnpId = GetStr(payload, "gpuPnpId");
                bool gpuOnly = GetBool(payload, "gpuOnly", false);
                HardwareProfile hw = GetOrScanHardware(false);
                WriteJson(res, 200, DriverEngine.CheckOnlineUpdates(hw, gpuPnpId, gpuOnly));
                return;
            }

            if (path == "/api/drivers/scan-progress")
            {
                WriteJson(res, 200, DriverEngine.GetScanProgress());
                return;
            }

            if (path == "/api/drivers/download-gpu")
            {
                string url = GetStr(payload, "url");
                string ver = GetStr(payload, "version");
                bool autoLaunch = GetBool(payload, "autoLaunch", true);
                WriteJson(res, 200, DriverEngine.StartGpuDriverDownload(url, ver, autoLaunch));
                return;
            }

            if (path == "/api/drivers/download-progress")
            {
                WriteJson(res, 200, DriverEngine.GetDownloadProgress());
                return;
            }

            if (path == "/api/drivers/cancel-download")
            {
                WriteJson(res, 200, DriverEngine.CancelCurrentDownload());
                return;
            }

            if (path == "/api/drivers/clear-progress")
            {
                WriteJson(res, 200, DriverEngine.ClearDownloadProgress());
                return;
            }

            if (path == "/api/drivers/open-file")
            {
                bool launch = GetBool(payload, "launch", false);
                WriteJson(res, 200, DriverEngine.OpenDownloadedFileOrFolder(launch));
                return;
            }

            if (path == "/api/drivers/install-wu")
            {
                ActionResult r = DriverEngine.InstallWindowsUpdateDrivers();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/drivers/catalog-search")
            {
                string hwid = GetStr(payload, "hardwareId");
                string fullHw = GetStr(payload, "fullHardwareId");
                string devName = GetStr(payload, "deviceName");
                string instVer = GetStr(payload, "installedVersion");
                string instDate = GetStr(payload, "installedDate");
                string prov = GetStr(payload, "provider");
                HardwareProfile hw = GetOrScanHardware(false);
                List<CatalogDriverItem> cands = DriverEngine.SearchCatalogForDevice(hwid, devName, instVer, prov, hw, fullHw, instDate);
                WriteJson(res, 200, ActionResult.Ok(cands.Count + " pacote(s) WHQL encontrados", cands));
                return;
            }

            if (path == "/api/drivers/msi-devices")
            {
                WriteJson(res, 200, DriverEngine.ScanPciMsiDevices());
                return;
            }

            if (path == "/api/drivers/msi-set")
            {
                string pnp = GetStr(payload, "pnpDeviceId");
                bool msi = GetBool(payload, "enableMsi", true);
                int prio = GetInt(payload, "priority", 0);
                ActionResult r = DriverEngine.SetPciMsiDevice(pnp, msi, prio);
                r.Data = DriverEngine.ScanPciMsiDevices();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/drivers/catalog-install")
            {
                string uid = GetStr(payload, "updateId");
                string title = GetStr(payload, "title");
                string ver = GetStr(payload, "version");
                WriteJson(res, 200, DriverEngine.StartCatalogDriverInstall(uid, title, ver));
                return;
            }

            if (path == "/api/drivers/catalog-install-batch")
            {
                List<Dictionary<string, string>> items = ExtractDictList(payload, "items");
                WriteJson(res, 200, DriverEngine.StartBatchCatalogDriverInstall(items));
                return;
            }

            if (path == "/api/drivers/catalog-search-batch")
            {
                List<Dictionary<string, string>> devs = ExtractDictList(payload, "devices");
                HardwareProfile hw = GetOrScanHardware(false);
                List<CatalogDriverItem> cands = DriverEngine.SearchCatalogBatch(devs, hw);
                WriteJson(res, 200, ActionResult.Ok(cands.Count + " pacote(s) WHQL encontrados", cands));
                return;
            }

            if (path == "/api/drivers/tweak")
            {
                string id = GetStr(payload, "id");
                bool enable = GetBool(payload, "enable", true);
                HardwareProfile hw = GetOrScanHardware(false);
                ActionResult r = DriverEngine.ApplyDriverOnlyTweak(id, enable, hw);
                r.Data = DriverEngine.GetStatus(hw);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/drivers/clean-shaders")
            {
                ActionResult r = DriverEngine.CleanGpuShaderCache();
                r.Data = DriverEngine.GetStatus(GetOrScanHardware(false));
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/drivers/open-url")
            {
                string url = GetStr(payload, "url");
                if (!string.IsNullOrWhiteSpace(url) && (url.StartsWith("https://") || url.StartsWith("http://")))
                {
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                    WriteJson(res, 200, ActionResult.Ok("Abrindo portal oficial no navegador..."));
                }
                else WriteJson(res, 200, ActionResult.Fail("URL inválida."));
                return;
            }

            if (path == "/api/ggos/status")
            {
                WriteJson(res, 200, GgosEngine.GetStatus());
                return;
            }

            if (path == "/api/ggos/anticheat")
            {
                string action = GetStr(payload, "action");
                ActionResult r = GgosEngine.ApplyAntiCheatAction(action);
                r.Data = GgosEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/ggos/toggle")
            {
                string id = GetStr(payload, "id");
                bool enable = GetBool(payload, "enable", true);
                ActionResult r = GgosEngine.ApplyToggle(id, enable);
                r.Data = GgosEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/ggos/win32ps")
            {
                string hex = GetStr(payload, "hex");
                ActionResult r = GgosEngine.SetWin32PriorityHex(hex);
                r.Data = GgosEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/ggos/boot")
            {
                string kind = GetStr(payload, "kind");
                string val = GetStr(payload, "value");
                ActionResult r = GgosEngine.ApplyBootOrNetSetting(kind, val);
                r.Data = GgosEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/ggos/troubleshoot")
            {
                string action = GetStr(payload, "action");
                ActionResult r = GgosEngine.RunTroubleshootAction(action);
                r.Data = GgosEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/ggos/launch-tool")
            {
                string id = GetStr(payload, "id");
                bool asTi = GetBool(payload, "asTrustedInstaller", false);
                WriteJson(res, 200, GgosEngine.LaunchTool(id, asTi));
                return;
            }

            if (path == "/api/ggos/autologgers")
            {
                WriteJson(res, 200, GgosEngine.GetWmiAutologgers());
                return;
            }

            if (path == "/api/ggos/autologgers/set")
            {
                string name = GetStr(payload, "name");
                bool enable = GetBool(payload, "enable", false);
                ActionResult r = GgosEngine.SetWmiAutologger(name, enable);
                r.Data = GgosEngine.GetWmiAutologgers();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/ggos/autologgers/all")
            {
                bool disableAll = GetBool(payload, "disableAll", true);
                ActionResult r = GgosEngine.DisableAllTelemetryAutologgers(disableAll);
                r.Data = GgosEngine.GetWmiAutologgers();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/audio/status")
            {
                WriteJson(res, 200, AudioEngine.GetStatus());
                return;
            }

            if (path == "/api/audio/install-eapo")
            {
                ActionResult r = AudioEngine.InstallEqualizerApo();
                r.Data = AudioEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/audio/deploy")
            {
                bool openSel = GetBool(payload, "openSelector", true);
                ActionResult r = AudioEngine.DeployPack(openSel);
                r.Data = AudioEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/audio/profile")
            {
                string prof = GetStr(payload, "profile");
                ActionResult r = AudioEngine.SetProfile(prof);
                r.Data = AudioEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/audio/custom")
            {
                double preamp = GetDouble(payload, "preampDb", 8.0);
                bool eq = GetBool(payload, "footstepsEq", true);
                bool lim = GetBool(payload, "useLimiter", true);
                double thr = GetDouble(payload, "limiterThresh", 0.866667);
                ActionResult r = AudioEngine.ApplyCustomAudio(preamp, eq, lim, thr);
                r.Data = AudioEngine.GetStatus();
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/audio/open-tool")
            {
                string which = GetStr(payload, "tool");
                WriteJson(res, 200, AudioEngine.OpenEapoTool(which));
                return;
            }

            if (path == "/api/fps/status")
            {
                WriteJson(res, 200, FpsOverlayEngine.GetStatus());
                return;
            }

            if (path == "/api/fps/toggle")
            {
                bool enable = GetBool(payload, "enabled", !FpsOverlayEngine.IsActive);
                WriteJson(res, 200, FpsOverlayEngine.SetEnabled(enable));
                return;
            }

            if (path == "/api/fps/config")
            {
                WriteJson(res, 200, FpsOverlayEngine.UpdateConfig(payload));
                return;
            }

            if (path == "/api/update/ping")
            {
                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["ok"] = true;
                resp["version"] = SupportEngine.AppVersion;
                resp["bootId"] = _bootId;
                resp["port"] = _port;
                WriteJson(res, 200, resp);
                return;
            }

            if (path == "/api/update/status")
            {
                bool force = string.Equals(req.QueryString["force"], "1", StringComparison.OrdinalIgnoreCase);
                WriteJson(res, 200, UpdateEngine.GetStatus(force));
                return;
            }

            if (path == "/api/update/apply")
            {
                WriteJson(res, 200, UpdateEngine.BuildAndApplyUpdate(_port, _bootId));
                return;
            }

            if (path == "/api/update/set-url")
            {
                string url = GetStr(payload, "url");
                ActionResult r = UpdateEngine.SaveUpdateUrl(url);
                r.Data = UpdateEngine.GetStatus(false);
                WriteJson(res, 200, r);
                return;
            }

            if (path == "/api/update/apply-url")
            {
                string url = GetStr(payload, "url");
                WriteJson(res, 200, UpdateEngine.DownloadFromUrlAndApply(url, _port, _bootId));
                return;
            }

            if (path == "/api/support/status")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                WriteJson(res, 200, SupportEngine.GetStatusPayload(hw, true));
                return;
            }

            if (path == "/api/support/selftest")
            {
                HardwareProfile hw = GetOrScanHardware(true);
                WriteJson(res, 200, SupportEngine.GetStatusPayload(hw, true));
                return;
            }

            if (path == "/api/support/report-client")
            {
                string level = GetStr(payload, "level");
                string source = GetStr(payload, "source");
                string msg = GetStr(payload, "message");
                string details = GetStr(payload, "details");
                SupportEngine.LogError(string.IsNullOrEmpty(level) ? "UI" : level, string.IsNullOrEmpty(source) ? "Frontend JS" : source, msg, details);
                WriteJson(res, 200, ActionResult.Ok("Erro registrado no log de suporte."));
                return;
            }

            if (path == "/api/support/submit-issue")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                string category = GetStr(payload, "category");
                string summary = GetStr(payload, "summary");
                string details = GetStr(payload, "details");
                WriteJson(res, 200, SupportEngine.SubmitManualIssue(category, summary, details, hw));
                return;
            }

            if (path == "/api/support/export-report")
            {
                HardwareProfile hw = GetOrScanHardware(false);
                string note = GetStr(payload, "note");
                WriteJson(res, 200, SupportEngine.ExportDiagnosticReport(hw, note));
                return;
            }

            if (path == "/api/support/clear")
            {
                WriteJson(res, 200, SupportEngine.ClearErrors());
                return;
            }

            if (path == "/api/support/open-logs")
            {
                WriteJson(res, 200, SupportEngine.OpenLogsFolder());
                return;
            }

            if (path == "/api/settings")
            {
                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["settings"] = SettingsEngine.GetSettings();
                resp["port"] = _port;
                resp["isAdmin"] = HardwareScanner.IsRunningAsAdmin();
                resp["appDir"] = AppDomain.CurrentDomain.BaseDirectory;
                resp["version"] = SupportEngine.AppVersion;
                WriteJson(res, 200, resp);
                return;
            }

            if (path == "/api/settings/update")
            {
                WriteJson(res, 200, SettingsEngine.UpdateSettings(payload));
                return;
            }

            if (path == "/api/settings/reset")
            {
                WriteJson(res, 200, SettingsEngine.ResetDefaults());
                return;
            }

            if (path == "/api/settings/open-folder")
            {
                string target = GetStr(payload, "target");
                WriteJson(res, 200, SettingsEngine.OpenFolder(target));
                return;
            }

            if (path == "/api/system/tray-autostart")
            {
                bool enable = GetBool(payload, "enable", true);
                WriteJson(res, 200, SetStartWithWindowsTray(enable));
                return;
            }

            if (path == "/api/system/reboot")
            {
                AuditLogger.Log("REBOOT", "Sistema", "Reinicialização solicitada pelo painel gg", true);
                WriteJson(res, 200, ActionResult.Ok("Reiniciando o computador em 3 segundos..."));
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(400); CommandRunner.Run("shutdown.exe", "/r /t 3", 3000); });
                return;
            }

            if (path == "/api/safety/status")
            {
                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["isAdmin"] = HardwareScanner.IsRunningAsAdmin();
                resp["logs"] = AuditLogger.GetLogs();
                resp["restorePoints"] = TweakEngine.ListRestorePoints();
                resp["backupCount"] = BackupStore.LoadAll().Count;
                WriteJson(res, 200, resp);
                return;
            }

            if (path == "/api/safety/restore-point")
            {
                string desc = GetStr(payload, "description");
                WriteJson(res, 200, TweakEngine.CreateRestorePoint(desc));
                return;
            }

            if (path == "/api/safety/repair")
            {
                string toolId = GetStr(payload, "tool");
                WriteJson(res, 200, CleanerEngine.RunSystemRepairTool(toolId));
                return;
            }

            if (path == "/api/system/elevate")
            {
                if (HardwareScanner.IsRunningAsAdmin())
                {
                    WriteJson(res, 200, ActionResult.Ok("O gg já está rodando como Administrador."));
                    return;
                }
                try
                {
                    string exe = Process.GetCurrentProcess().MainModule.FileName;
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = exe;
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                    psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
                    Process.Start(psi);
                    WriteJson(res, 200, ActionResult.Ok("Reiniciando gg como Administrador..."));
                    ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(700); _running = false; try { _listener.Stop(); } catch { } Environment.Exit(0); });
                }
                catch (Exception ex)
                {
                    WriteJson(res, 200, ActionResult.Fail("Elevação cancelada pelo usuário ou falhou: " + ex.Message));
                }
                return;
            }

            if (path == "/api/system/shutdown")
            {
                WriteJson(res, 200, ActionResult.Ok("Encerrando gg..."));
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(300);
                    _running = false;
                    try { FpsOverlayEngine.Shutdown(); } catch { }
                    try { DisplayEngine.Shutdown(); } catch { }
                    try { if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); } } catch { }
                    try { _listener.Stop(); } catch { }
                    Environment.Exit(0);
                });
                return;
            }

            WriteJson(res, 404, ActionResult.Fail("Endpoint não encontrado: " + path));
        }

        private static void ServeStaticFile(string urlPath, HttpListenerResponse res)
        {
            string rel = urlPath == "/" ? "index.html" : urlPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            if (rel.Contains("..")) { res.StatusCode = 403; return; }

            string ext = Path.GetExtension(rel).ToLowerInvariant();
            if (ext == ".html") res.ContentType = "text/html; charset=utf-8";
            else if (ext == ".css") res.ContentType = "text/css; charset=utf-8";
            else if (ext == ".js") res.ContentType = "application/javascript; charset=utf-8";
            else if (ext == ".svg") res.ContentType = "image/svg+xml";
            else if (ext == ".png") res.ContentType = "image/png";
            else res.ContentType = "application/octet-stream";

            byte[] bytes = null;
            string fullPath = Path.Combine(_uiDir, rel);
            if (File.Exists(fullPath))
            {
                bytes = File.ReadAllBytes(fullPath);
            }
            else
            {
                string resName = "velox." + rel.Replace('\\', '.').Replace('/', '.');
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName))
                {
                    if (s != null)
                    {
                        using (MemoryStream ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            bytes = ms.ToArray();
                        }
                    }
                }
            }

            if (bytes == null)
            {
                res.StatusCode = 404;
                byte[] notFound = Encoding.UTF8.GetBytes("Arquivo não encontrado.");
                res.OutputStream.Write(notFound, 0, notFound.Length);
                return;
            }

            if (rel.Equals("index.html", StringComparison.OrdinalIgnoreCase))
            {
                string html = Encoding.UTF8.GetString(bytes);
                string metaTag = string.Format("<meta name=\"velox-token\" content=\"{0}\" />", _sessionToken);
                int headIdx = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                if (headIdx >= 0)
                {
                    html = html.Insert(headIdx, "  " + metaTag + "\n");
                    bytes = Encoding.UTF8.GetBytes(html);
                }
            }

            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
        }

        private static void WriteJson(HttpListenerResponse res, int statusCode, object obj)
        {
            string json = JsonHelper.Serialize(obj);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            res.StatusCode = statusCode;
            res.ContentType = "application/json; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
        }

        private static void StartTrayIconThread()
        {
            Thread t = new Thread(delegate()
            {
                try
                {
                    Application.EnableVisualStyles();
                    _trayIcon = new NotifyIcon();
                    try { _trayIcon.Icon = Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName); }
                    catch { _trayIcon.Icon = SystemIcons.Application; }
                    _trayIcon.Text = "gg — Painel de Otimização ggOS";

                    ContextMenuStrip menu = new ContextMenuStrip();
                    menu.Items.Add("Abrir Painel gg", null, (s, e) => FocusOrLaunchAppWindow(_baseUrl));
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Limpar RAM (Standby List)", null, (s, e) => ThreadPool.QueueUserWorkItem(delegate { CleanerEngine.FlushStandbyMemory(); }));
                    menu.Items.Add("Mostrar / Ocultar Contador de FPS (Ctrl+Shift+F)", null, (s, e) => ThreadPool.QueueUserWorkItem(delegate { FpsOverlayEngine.SetEnabled(!FpsOverlayEngine.IsActive); }));
                    menu.Items.Add("Reaplicar Cores do Monitor", null, (s, e) => ThreadPool.QueueUserWorkItem(delegate { DisplayEngine.ReapplySavedColorSilent(false); }));
                    menu.Items.Add("Ativar Timer 0.5 ms", null, (s, e) => InputLatencyEngine.SetTimerBoost(true));
                    menu.Items.Add("Restaurar Timer Padrão", null, (s, e) => InputLatencyEngine.SetTimerBoost(false));
                    menu.Items.Add(new ToolStripSeparator());
                    ToolStripMenuItem audioMenu = new ToolStripMenuItem("Áudio Competitivo (PUBG / FPS)");
                    audioMenu.DropDownItems.Add("Normal (0 dB — Música/Vídeos)", null, (s, e) => AudioEngine.SetProfile("normal"));
                    audioMenu.DropDownItems.Add("FPS / PUBG Boost (+8 dB + Limiter)", null, (s, e) => AudioEngine.SetProfile("pubg_boost"));
                    audioMenu.DropDownItems.Add("FPS / PUBG Turbo (+12 dB + Limiter)", null, (s, e) => AudioEngine.SetProfile("pubg_turbo"));
                    audioMenu.DropDownItems.Add("FPS / PUBG Extremo (+15 dB + Limiter)", null, (s, e) => AudioEngine.SetProfile("pubg_extremo"));
                    audioMenu.DropDownItems.Add("Passos Pro (Valorant / PUBG — Passos Máx)", null, (s, e) => AudioEngine.SetProfile("passos_pro"));
                    menu.Items.Add(audioMenu);
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Encerrar gg", null, (s, e) =>
                    {
                        _running = false;
                        try { FpsOverlayEngine.Shutdown(); } catch { }
                        try { DisplayEngine.Shutdown(); } catch { }
                        try { _trayIcon.Visible = false; _trayIcon.Dispose(); } catch { }
                        try { _listener.Stop(); } catch { }
                        ReleaseSingleInstanceHandles();
                        Environment.Exit(0);
                    });

                    _trayIcon.ContextMenuStrip = menu;
                    _trayIcon.DoubleClick += (s, e) => FocusOrLaunchAppWindow(_baseUrl);
                    _trayIcon.Visible = true;
                    Application.Run();
                }
                catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        private static void LaunchAppWindow(string url)
        {
            string[] candidates = new string[]
            {
                Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\BraveSoftware\Brave-Browser\Application\brave.exe"),
                Environment.ExpandEnvironmentVariables(@"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe"),
                Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe"),
                Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\Google\Chrome\Application\chrome.exe"),
                Environment.ExpandEnvironmentVariables(@"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe"),
                Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe")
            };

            foreach (string browser in candidates)
            {
                if (File.Exists(browser))
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = browser;
                        psi.Arguments = string.Format("--app={0} --window-size=1380,860", url);
                        psi.UseShellExecute = false;
                        Process.Start(psi);
                        return;
                    }
                    catch { }
                }
            }

            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        private static int FindAvailablePort(int startPort)
        {
            for (int p = startPort; p < startPort + 40; p++)
            {
                TcpListener l = null;
                try
                {
                    l = new TcpListener(IPAddress.Loopback, p);
                    l.Start();
                    l.Stop();
                    return p;
                }
                catch
                {
                    try { if (l != null) l.Stop(); } catch { }
                }
            }
            return startPort;
        }

        private static List<Dictionary<string, string>> ExtractDictList(Dictionary<string, object> payload, string key)
        {
            List<Dictionary<string, string>> result = new List<Dictionary<string, string>>();
            if (payload == null || !payload.ContainsKey(key) || payload[key] == null) return result;
            System.Collections.IEnumerable seq = payload[key] as System.Collections.IEnumerable;
            if (seq == null || payload[key] is string) return result;
            foreach (object o in seq)
            {
                Dictionary<string, object> raw = o as Dictionary<string, object>;
                if (raw == null) continue;
                Dictionary<string, string> row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, object> kv in raw)
                    row[kv.Key] = kv.Value != null ? kv.Value.ToString() : "";
                result.Add(row);
            }
            return result;
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null) return d[key].ToString();
            return "";
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                try { return Convert.ToBoolean(d[key]); } catch { }
            }
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                try { return Convert.ToInt32(d[key], System.Globalization.CultureInfo.InvariantCulture); } catch { }
            }
            return fallback;
        }

        private static double GetDouble(Dictionary<string, object> d, string key, double fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                try { return Convert.ToDouble(d[key], System.Globalization.CultureInfo.InvariantCulture); } catch { }
            }
            return fallback;
        }
    }
}

