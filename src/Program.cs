using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using Microsoft.Win32;
using VeloxOptimizer.UI;

namespace VeloxOptimizer
{
    public class Program
    {
        private static HardwareProfile _cachedHardware;
        private static readonly object _scanLock = new object();
        private static volatile bool _running = true;
        private static readonly string _bootId = Guid.NewGuid().ToString("N");
        private static readonly object _rebootLock = new object();
        private static readonly HashSet<string> _pendingRebootReasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static NotifyIcon _trayIcon = null;
        private static Mutex _instanceMutex = null;
        private static EventWaitHandle _activateEvent = null;
        private static MainWindow _mainWindow = null;
        private static System.Windows.Application _wpfApp = null;

        private const string SingleInstanceMutexName = @"Local\ggControlPanel_SingleInstance_v1";
        private const string SingleInstanceEventName = @"Local\ggControlPanel_ActivateEvent_v1";

        public static string BootId { get { return _bootId; } }
        public static bool HasTrayIcon { get { return _trayIcon != null; } }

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

        public static void InvalidateHardwareCache()
        {
            lock (_scanLock) { _cachedHardware = null; }
        }

        public static HardwareProfile GetOrScanHardware(bool force)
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

        public static void RequestGracefulShutdownForRestart()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(350);
                ShutdownApplication();
            });
        }

        public static void ShutdownApplication()
        {
            _running = false;
            try { FpsOverlayEngine.Shutdown(); } catch { }
            try { DisplayEngine.Shutdown(); } catch { }
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
            }
            catch { }
            try
            {
                if (_mainWindow != null && _wpfApp != null)
                {
                    _wpfApp.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { _mainWindow.AllowExitAndClose(); } catch { }
                        try { _wpfApp.Shutdown(); } catch { }
                    }));
                }
            }
            catch { }
            ReleaseSingleInstanceHandles();
            Environment.Exit(0);
        }

        private static void ReleaseSingleInstanceHandles()
        {
            try { if (_activateEvent != null) { _activateEvent.Close(); _activateEvent = null; } } catch { }
            try { if (_instanceMutex != null) { _instanceMutex.ReleaseMutex(); _instanceMutex.Dispose(); _instanceMutex = null; } } catch { }
        }

        private static bool AcquireSingleInstanceOrActivateExisting(bool restarting)
        {
            try
            {
                bool createdNew;
                _instanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew);

                if (!createdNew && restarting)
                {
                    try { createdNew = _instanceMutex.WaitOne(6000, false); }
                    catch (AbandonedMutexException) { createdNew = true; }
                }

                if (!createdNew)
                {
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
                                ShowOrFocusMainWindow();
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

        public static void ShowOrFocusMainWindow()
        {
            if (_wpfApp == null) return;
            _wpfApp.Dispatcher.BeginInvoke(new Action(delegate
            {
                try
                {
                    if (_mainWindow == null)
                    {
                        _mainWindow = new MainWindow();
                        _wpfApp.MainWindow = _mainWindow;
                    }
                    _mainWindow.BringToFront();
                }
                catch (Exception ex)
                {
                    SupportEngine.LogError("ERROR", "Program.ShowOrFocusMainWindow", ex.Message, ex.ToString());
                }
            }));
        }

        [STAThread]
        public static void Main(string[] args)
        {
            SupportEngine.InstallGlobalHandlers();
            bool startTrayOnly = false;
            bool restarting = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = (args[i] ?? "").ToLowerInvariant();
                if (a == "--tray" || a == "--minimized") startTrayOnly = true;
                else if (a == "--restarting") restarting = true;
            }

            if (!AcquireSingleInstanceOrActivateExisting(restarting))
            {
                return;
            }

            GameModeEngine.Initialize();
            DisplayEngine.Initialize();
            SettingsEngine.Initialize();
            FpsOverlayEngine.Initialize(false);

            // Warm up perf counters and hardware scan in background
            ThreadPool.QueueUserWorkItem(delegate { HardwareScanner.WarmUpCounters(); GetOrScanHardware(true); });

            // Start System Tray icon
            StartTrayIconThread();

            // Launch 100% Native WPF Application (Zero WebView2, Zero Browser, Zero Local HTTP Port)
            _wpfApp = new System.Windows.Application();
            _wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _wpfApp.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                if (e.Exception != null)
                {
                    SupportEngine.LogError("CRASH", "WPF.DispatcherUnhandledException", e.Exception.Message, e.Exception.ToString());
                    e.Handled = true;
                }
            };

            _mainWindow = new MainWindow();
            _wpfApp.MainWindow = _mainWindow;

            if (!startTrayOnly)
            {
                _mainWindow.Show();
            }

            _wpfApp.Run();
        }

        private static void StartTrayIconThread()
        {
            Thread t = new Thread(delegate()
            {
                try
                {
                    System.Windows.Forms.Application.EnableVisualStyles();
                    _trayIcon = new NotifyIcon();
                    try { _trayIcon.Icon = Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName); }
                    catch { _trayIcon.Icon = SystemIcons.Application; }
                    _trayIcon.Text = "gg — Painel de Otimização ggOS (Nativo)";

                    ContextMenuStrip menu = new ContextMenuStrip();
                    menu.Items.Add("Abrir Painel gg", null, delegate { ShowOrFocusMainWindow(); });
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Limpar RAM (Standby List)", null, delegate { ThreadPool.QueueUserWorkItem(delegate { CleanerEngine.FlushStandbyMemory(); }); });
                    menu.Items.Add("Mostrar / Ocultar Contador de FPS (Ctrl+Shift+F)", null, delegate { ThreadPool.QueueUserWorkItem(delegate { FpsOverlayEngine.SetEnabled(!FpsOverlayEngine.IsActive); }); });
                    menu.Items.Add("Reaplicar Cores do Monitor", null, delegate { ThreadPool.QueueUserWorkItem(delegate { DisplayEngine.ReapplySavedColorSilent(false); }); });
                    menu.Items.Add("Ativar Timer 0.5 ms", null, delegate { InputLatencyEngine.SetTimerBoost(true); });
                    menu.Items.Add("Restaurar Timer Padrão", null, delegate { InputLatencyEngine.SetTimerBoost(false); });
                    menu.Items.Add(new ToolStripSeparator());
                    ToolStripMenuItem audioMenu = new ToolStripMenuItem("Áudio Competitivo (PUBG / FPS)");
                    audioMenu.DropDownItems.Add("Normal (0 dB — Música/Vídeos)", null, delegate { AudioEngine.SetProfile("normal"); });
                    audioMenu.DropDownItems.Add("FPS / PUBG Boost (+8 dB + Limiter)", null, delegate { AudioEngine.SetProfile("pubg_boost"); });
                    audioMenu.DropDownItems.Add("FPS / PUBG Turbo (+12 dB + Limiter)", null, delegate { AudioEngine.SetProfile("pubg_turbo"); });
                    audioMenu.DropDownItems.Add("FPS / PUBG Extremo (+15 dB + Limiter)", null, delegate { AudioEngine.SetProfile("pubg_extremo"); });
                    audioMenu.DropDownItems.Add("Passos Pro (Valorant / PUBG — Passos Máx)", null, delegate { AudioEngine.SetProfile("passos_pro"); });
                    menu.Items.Add(audioMenu);
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Encerrar gg", null, delegate { ShutdownApplication(); });

                    _trayIcon.ContextMenuStrip = menu;
                    _trayIcon.DoubleClick += delegate { ShowOrFocusMainWindow(); };
                    _trayIcon.Visible = true;
                    System.Windows.Forms.Application.Run();
                }
                catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }
    }
}
