using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VeloxOptimizer.UI
{
    public class MainWindow : Window
    {
        private readonly Dictionary<string, IGGView> _views = new Dictionary<string, IGGView>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _navButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Border> _navIndicators = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> _navIcons = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private string _activeViewId = "dashboard";

        private TextBlock _headerTitle;
        private TextBlock _headerSubtitle;
        private Border _hwPillBorder;
        private TextBlock _hwPillText;
        private Border _rebootBanner;
        private TextBlock _rebootBannerText;
        private Button _fpsQuickBtn;
        private Button _busyIndicator;
        private ContentControl _contentHost;
        private ScrollViewer _mainScroller;
        private StackPanel _toastPanel;
        private TextBlock _navSupportBadge;
        private Border _navUpdateDot;
        private Button _maxRestoreBtn;
        private Border _outerFrame;
        private HwndSource _hwndSource;
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;

        private DispatcherTimer _telemetryTimer;
        private volatile bool _telemetryBusy = false;
        private bool _allowRealClose = false;

        public HardwareProfile CurrentHardware { get; private set; }
        public List<TweakItem> CurrentTweaks { get; private set; }
        public SetupAnalysis CurrentAnalysis { get; private set; }
        public AppSettings CurrentSettings { get; private set; }
        public LiveTelemetry LastTelemetry { get; private set; }
        public readonly List<double> CpuHistory = new List<double>();
        public readonly List<double> RamHistory = new List<double>();

        public event Action<LiveTelemetry> TelemetryUpdated;
        public event Action DataRefreshed;

        public MainWindow()
        {
            for (int i = 0; i < 30; i++) { CpuHistory.Add(0); RamHistory.Add(0); }

            CurrentSettings = SettingsEngine.GetSettings();
            ThemePalette.ApplyTheme(CurrentSettings.Theme);
            this.Resources.MergedDictionaries.Add(ThemePalette.Resources);

            this.Title = "gg — Painel de Otimização ggOS (Nativo WPF)";
            this.Width = 1360;
            this.Height = 860;
            this.MinWidth = 1040;
            this.MinHeight = 680;
            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            this.FontFamily = UiFactory.MainFont;
            this.WindowStyle = WindowStyle.None;
            this.ResizeMode = ResizeMode.CanResize;
            this.SetResourceReference(Window.BackgroundProperty, "BgDeep");
            this.SetResourceReference(Window.ForegroundProperty, "TextMain");

            // Sleek borderless WindowChrome (no white Win10 caption bar, native snap/resize/drag!)
            WindowChrome chrome = new WindowChrome
            {
                CaptionHeight = 38,
                ResizeBorderThickness = new Thickness(6),
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(this, chrome);

            try
            {
                System.Drawing.Icon ico = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
                if (ico != null)
                {
                    this.Icon = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                }
            }
            catch { }

            this.Loaded += OnWindowLoaded;
            this.Closing += OnWindowClosing;
            this.Closed += OnWindowClosed;
            this.StateChanged += OnWindowStateChanged;
            this.SizeChanged += OnWindowSizeChanged;

            BuildLayout();
            RegisterViews();
            string startView = string.IsNullOrEmpty(CurrentSettings.DefaultStartView) ? "dashboard" : CurrentSettings.DefaultStartView;
            if (!_views.ContainsKey(startView)) startView = "dashboard";
            NavigateTo(startView, false);
        }

        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            if (_outerFrame != null)
            {
                _outerFrame.Padding = (this.WindowState == WindowState.Maximized) ? new Thickness(7) : new Thickness(0);
            }
            if (_maxRestoreBtn != null)
            {
                _maxRestoreBtn.Content = (this.WindowState == WindowState.Maximized) ? "\uE923" : "\uE922";
            }
        }

        private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_hwPillBorder != null)
            {
                _hwPillBorder.Visibility = this.ActualWidth < 1140 ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        public void AllowExitAndClose()
        {
            _allowRealClose = true;
            try { if (_telemetryTimer != null) _telemetryTimer.Stop(); } catch { }
            try { this.Close(); } catch { }
        }

        public void BringToFront()
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                try
                {
                    if (!this.IsVisible) this.Show();
                    if (this.WindowState == WindowState.Minimized) this.WindowState = WindowState.Normal;
                    this.Activate();
                    this.Topmost = true;
                    this.Topmost = false;
                    this.Focus();
                }
                catch { }
            }));
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowRealClose && Program.HasTrayIcon)
            {
                e.Cancel = true;
                this.Hide();
            }
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            ThemePalette.ApplyWindowDarkTitleBar(this);
            AttachWindowsThemeListeners();
            RefreshOverviewAsync(false);
            StartTelemetryTimer();
        }

        private void OnWindowClosed(object sender, EventArgs e)
        {
            try { SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged; } catch { }
            try { if (_hwndSource != null) _hwndSource.RemoveHook(WndProcHook); } catch { }
        }

        private void AttachWindowsThemeListeners()
        {
            try
            {
                SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    _hwndSource = HwndSource.FromHwnd(hwnd);
                    if (_hwndSource != null) _hwndSource.AddHook(WndProcHook);
                }
            }
            catch { }
        }

        private void OnSystemUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color)
            {
                RefreshLiveWindowsTheme();
            }
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DWMCOLORIZATIONCOLORCHANGED || msg == WM_SETTINGCHANGE)
            {
                RefreshLiveWindowsTheme();
            }
            return IntPtr.Zero;
        }

        private void RefreshLiveWindowsTheme()
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                try
                {
                    ThemePalette.RefreshSystemThemeIfFollowing();
                    ThemePalette.ApplyWindowDarkTitleBar(this);
                    UpdateNavStyles();
                    UpdateFpsBadge();
                    if (_activeViewId == "settings" && _views.ContainsKey("settings"))
                        _views["settings"].OnActivated(false);
                }
                catch { }
            }));
        }

        public void ApplyLiveSettings(AppSettings s)
        {
            if (s == null) return;
            CurrentSettings = s;
            ThemePalette.ApplyTheme(s.Theme);
            ThemePalette.ApplyWindowDarkTitleBar(this);
            UpdateNavStyles();
            if (_mainScroller != null)
            {
                _mainScroller.Padding = s.CompactMode ? new Thickness(14, 12, 14, 16) : new Thickness(22, 18, 22, 24);
            }
            if (_telemetryTimer != null)
            {
                _telemetryTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1000, Math.Min(5000, s.TelemetryIntervalMs)));
            }
        }

        private Button MakeCaptionButton(string glyph, bool isClose, RoutedEventHandler onClick)
        {
            Button btn = new Button();
            btn.Content = glyph;
            btn.FontFamily = UiFactory.IconFont;
            btn.FontSize = 10;
            btn.Width = 44;
            btn.Height = 38;
            btn.BorderThickness = new Thickness(0);
            btn.Background = Brushes.Transparent;
            btn.SetResourceReference(Button.ForegroundProperty, "TextMuted");
            btn.Cursor = Cursors.Hand;
            WindowChrome.SetIsHitTestVisibleInChrome(btn, true);

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            if (isClose)
            {
                hov.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("RoseBrush"), "bd"));
                hov.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            }
            else
            {
                hov.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgElevated"), "bd"));
                hov.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextMain")));
            }
            tpl.Triggers.Add(hov);
            btn.Template = tpl;
            btn.Click += onClick;
            return btn;
        }

        private void BuildLayout()
        {
            _outerFrame = new Border { BorderThickness = new Thickness(1) };
            _outerFrame.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            _outerFrame.SetResourceReference(Border.BackgroundProperty, "BgDeep");

            Grid windowGrid = new Grid();
            windowGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) }); // Custom Titlebar
            windowGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body

            // === CUSTOM INTEGRATED WINDOWS SETTINGS TITLE BAR ===
            Border titleBar = new Border { BorderThickness = new Thickness(0) };
            titleBar.SetResourceReference(Border.BackgroundProperty, "BgTitlebar");
            DockPanel tbDock = new DockPanel();

            StackPanel winBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button minBtn = MakeCaptionButton("\uE921", false, delegate { this.WindowState = WindowState.Minimized; });
            _maxRestoreBtn = MakeCaptionButton("\uE922", false, delegate
            {
                this.WindowState = (this.WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
            });
            Button closeBtn = MakeCaptionButton("\uE8BB", true, delegate { this.Close(); });
            winBtns.Children.Add(minBtn);
            winBtns.Children.Add(_maxRestoreBtn);
            winBtns.Children.Add(closeBtn);
            DockPanel.SetDock(winBtns, Dock.Right);
            tbDock.Children.Add(winBtns);

            StackPanel tbLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            UIElement logoElement = BuildTitlebarLogo();
            tbLeft.Children.Add(logoElement);
            TextBlock tbTitle = UiFactory.TitleText("Painel gg", 12, FontWeights.Normal);
            tbTitle.VerticalAlignment = VerticalAlignment.Center;
            tbLeft.Children.Add(tbTitle);
            TextBlock verDim = UiFactory.DimText("  " + SupportEngine.AppVersion, 11);
            verDim.VerticalAlignment = VerticalAlignment.Center;
            tbLeft.Children.Add(verDim);

            tbDock.Children.Add(tbLeft);
            titleBar.Child = tbDock;
            Grid.SetRow(titleBar, 0);
            windowGrid.Children.Add(titleBar);

            // === BODY (Seamless Windows Settings SplitView) ===
            Grid root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(root, 1);

            // === LEFT SIDEBAR (Seamless with window background like Windows 11 Settings) ===
            Border sidebar = new Border();
            sidebar.BorderThickness = new Thickness(0);
            sidebar.SetResourceReference(Border.BackgroundProperty, "BgSidebar");
            Grid.SetColumn(sidebar, 0);

            DockPanel sideDock = new DockPanel();

            // Footer
            Border sideFooter = new Border { Padding = new Thickness(12, 10, 12, 12), BorderThickness = new Thickness(0, 1, 0, 0) };
            sideFooter.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            StackPanel footerStack = new StackPanel();
            bool isAdmin = HardwareScanner.IsRunningAsAdmin();
            Border adminPill = UiFactory.Badge(isAdmin ? "MODO ADMINISTRADOR" : "USUÁRIO PADRÃO", isAdmin ? "AccentBrush" : "TextMuted");
            adminPill.HorizontalAlignment = HorizontalAlignment.Stretch;
            adminPill.Margin = new Thickness(0, 0, 0, 8);
            footerStack.Children.Add(adminPill);

            Grid footerBtns = new Grid();
            footerBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            footerBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Button rescanBtn = UiFactory.ActionButton("Reescanear", delegate { RefreshOverviewAsync(true); }, "secondary", 11.5);
            rescanBtn.Padding = new Thickness(8, 6, 8, 6);
            Grid.SetColumn(rescanBtn, 0);
            Button exitBtn = UiFactory.ActionButton("Encerrar", delegate { Program.ShutdownApplication(); }, "danger", 11.5);
            exitBtn.Padding = new Thickness(8, 6, 8, 6);
            Grid.SetColumn(exitBtn, 2);
            footerBtns.Children.Add(rescanBtn);
            footerBtns.Children.Add(exitBtn);
            footerStack.Children.Add(footerBtns);
            sideFooter.Child = footerStack;
            DockPanel.SetDock(sideFooter, Dock.Bottom);
            sideDock.Children.Add(sideFooter);

            // Nav list (14 views — Drivers tab cleanly removed per user request)
            ScrollViewer navScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8, 10, 8, 8) };
            StackPanel navStack = new StackPanel();

            AddNavGroup(navStack, "PRINCIPAL");
            AddNavItem(navStack, "dashboard", "Visão Geral", "\uE80F");
            AddNavItem(navStack, "advisor", "Consultor do PC", "\uE9D9");
            AddNavItem(navStack, "tweaks", "Otimizações Windows", "\uE90F");
            AddNavItem(navStack, "services", "Serviços & Memória", "\uE950");

            AddNavGroup(navStack, "DESEMPENHO & JOGOS");
            AddNavItem(navStack, "inputlag", "Mouse & Input Lag", "\uE962");
            AddNavItem(navStack, "display", "Monitor & Vídeo", "\uE7F4");
            AddNavItem(navStack, "audio", "Áudio Competitivo", "\uE767");
            AddNavItem(navStack, "gamemode", "Modo Jogo & FPS", "\uE7FC");
            AddNavItem(navStack, "apps", "Launchers & Apps", "\uE74C");

            AddNavGroup(navStack, "SISTEMA & GGOS");
            AddNavItem(navStack, "network", "Rede & DNS", "\uE839");
            AddNavItem(navStack, "cleaner", "Limpeza & Debloat", "\uE74D");
            AddNavItem(navStack, "ggos", "Central ggOS", "\uE770");

            AddNavGroup(navStack, "UTILITÁRIOS");
            AddNavItem(navStack, "safety", "Segurança & Backup", "\uE83D");
            AddNavItem(navStack, "settings", "Config & Updates", "\uE713", true, false);
            AddNavItem(navStack, "support", "Suporte & Logs", "\uE897", false, true);

            navScroll.Content = navStack;
            sideDock.Children.Add(navScroll);
            sidebar.Child = sideDock;
            root.Children.Add(sidebar);

            // === MAIN AREA ===
            Grid mainArea = new Grid();
            mainArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            mainArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            mainArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(mainArea, 1);

            // Header bar (Clean Windows Settings page header)
            Border headerBar = new Border { Padding = new Thickness(24, 14, 24, 12), BorderThickness = new Thickness(0) };
            headerBar.SetResourceReference(Border.BackgroundProperty, "BgDeep");
            Grid headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _headerTitle = UiFactory.TitleText("Visão Geral", 22, FontWeights.SemiBold);
            _headerSubtitle = UiFactory.MutedText("Carregando diagnóstico do sistema...", 12.5);
            _headerSubtitle.Margin = new Thickness(0, 2, 0, 0);
            titleStack.Children.Add(_headerTitle);
            titleStack.Children.Add(_headerSubtitle);
            Grid.SetColumn(titleStack, 0);

            StackPanel headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _busyIndicator = UiFactory.ActionButton("Processando...", null, "secondary", 11.5);
            _busyIndicator.Padding = new Thickness(10, 5, 10, 5);
            _busyIndicator.Margin = new Thickness(0, 0, 8, 0);
            _busyIndicator.IsEnabled = false;
            _busyIndicator.Visibility = Visibility.Collapsed;
            headerRight.Children.Add(_busyIndicator);

            _hwPillBorder = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 8, 0), BorderThickness = new Thickness(1) };
            _hwPillBorder.SetResourceReference(Border.BackgroundProperty, "BgCard");
            _hwPillBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            _hwPillText = UiFactory.MutedText("Escaneando hardware...", 11.5);
            _hwPillBorder.Child = _hwPillText;
            headerRight.Children.Add(_hwPillBorder);

            _fpsQuickBtn = UiFactory.ActionButton("FPS: OFF", delegate
            {
                RunAction("Alternando contador de FPS...", delegate { return FpsOverlayEngine.SetEnabled(!FpsOverlayEngine.IsActive); }, delegate { UpdateFpsBadge(); });
            }, "secondary", 11.5);
            _fpsQuickBtn.Padding = new Thickness(10, 6, 10, 6);
            _fpsQuickBtn.Margin = new Thickness(0, 0, 8, 0);
            headerRight.Children.Add(_fpsQuickBtn);

            Button boostQuick = UiFactory.ActionButton("Otimizar 1-Clique", delegate
            {
                RunOneClickOptimizationDialog("safe");
            }, "primary", 11.5);
            boostQuick.Padding = new Thickness(14, 6, 14, 6);
            headerRight.Children.Add(boostQuick);

            Grid.SetColumn(headerRight, 1);
            headerGrid.Children.Add(titleStack);
            headerGrid.Children.Add(headerRight);
            headerBar.Child = headerGrid;
            Grid.SetRow(headerBar, 0);
            mainArea.Children.Add(headerBar);

            // Pending reboot banner (Windows InfoBar style)
            _rebootBanner = new Border { Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(24, 0, 24, 8), CornerRadius = new CornerRadius(6), Visibility = Visibility.Collapsed, BorderThickness = new Thickness(1) };
            _rebootBanner.SetResourceReference(Border.BackgroundProperty, "BgCard");
            _rebootBanner.SetResourceReference(Border.BorderBrushProperty, "BorderAccent");
            DockPanel rbDock = new DockPanel();
            Button rbBtn = UiFactory.ActionButton("Reiniciar Agora", delegate
            {
                if (MessageBox.Show("Deseja reiniciar o computador em 3 segundos para aplicar os ajustes pendentes?", "Reiniciar PC", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    AuditLogger.Log("REBOOT", "Sistema", "Reinicialização solicitada pelo painel gg", true);
                    CommandRunner.Run("shutdown.exe", "/r /t 3", 3000);
                }
            }, "primary", 11.5);
            rbBtn.Padding = new Thickness(12, 5, 12, 5);
            DockPanel.SetDock(rbBtn, Dock.Right);
            rbDock.Children.Add(rbBtn);
            _rebootBannerText = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            _rebootBannerText.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            rbDock.Children.Add(_rebootBannerText);
            _rebootBanner.Child = rbDock;
            Grid.SetRow(_rebootBanner, 1);
            mainArea.Children.Add(_rebootBanner);

            // Content host + floating toasts overlay
            Grid contentOverlay = new Grid();
            _mainScroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = (CurrentSettings != null && CurrentSettings.CompactMode) ? new Thickness(14, 12, 14, 16) : new Thickness(22, 18, 22, 24)
            };
            _contentHost = new ContentControl();
            _mainScroller.Content = _contentHost;
            contentOverlay.Children.Add(_mainScroller);

            _toastPanel = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 18, 18),
                MaxWidth = 420
            };
            contentOverlay.Children.Add(_toastPanel);

            Grid.SetRow(contentOverlay, 2);
            mainArea.Children.Add(contentOverlay);

            root.Children.Add(mainArea);
            windowGrid.Children.Add(root);
            _outerFrame.Child = windowGrid;
            this.Content = _outerFrame;
        }

        private UIElement BuildTitlebarLogo()
        {
            try
            {
                using (System.IO.Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("velox.gg_logo.png"))
                {
                    if (s != null)
                    {
                        BitmapImage bi = new BitmapImage();
                        bi.BeginInit();
                        bi.StreamSource = s;
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.EndInit();
                        bi.Freeze();

                        Border wrap = new Border
                        {
                            Width = 22,
                            Height = 22,
                            CornerRadius = new CornerRadius(4),
                            ClipToBounds = true,
                            Margin = new Thickness(0, 0, 8, 0),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        System.Windows.Controls.Image img = new System.Windows.Controls.Image
                        {
                            Source = bi,
                            Stretch = Stretch.UniformToFill
                        };
                        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                        wrap.Child = img;
                        return wrap;
                    }
                }
            }
            catch { }

            Border fallback = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 8, 0), Background = Brushes.Black };
            TextBlock t = new TextBlock { Text = "g", Foreground = Brushes.White, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            fallback.Child = t;
            return fallback;
        }

        private void AddNavGroup(StackPanel parent, string label)
        {
            TextBlock g = UiFactory.DimText(label, 9.8);
            g.FontWeight = FontWeights.Bold;
            g.Margin = new Thickness(12, 10, 10, 4);
            parent.Children.Add(g);
        }

        private void AddNavItem(StackPanel parent, string viewId, string label, string iconGlyph, bool hasUpdateDot = false, bool hasErrorBadge = false)
        {
            Button btn = new Button();
            btn.Tag = viewId;
            btn.Cursor = Cursors.Hand;
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Padding = new Thickness(8, 8, 10, 8);
            btn.Margin = new Thickness(0, 1, 0, 1);
            btn.BorderThickness = new Thickness(0);

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.92));
            tpl.Triggers.Add(hover);
            btn.Template = tpl;

            DockPanel dp = new DockPanel();

            Border indicator = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Hidden };
            indicator.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            DockPanel.SetDock(indicator, Dock.Left);
            dp.Children.Add(indicator);
            _navIndicators[viewId] = indicator;

            TextBlock icon = UiFactory.Glyph(iconGlyph, 13.5, "TextDim");
            icon.Width = 20;
            icon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            dp.Children.Add(icon);
            _navIcons[viewId] = icon;

            if (hasUpdateDot)
            {
                _navUpdateDot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
                _navUpdateDot.SetResourceReference(Border.BackgroundProperty, "EmeraldBrush");
                DockPanel.SetDock(_navUpdateDot, Dock.Right);
                dp.Children.Add(_navUpdateDot);
            }
            if (hasErrorBadge)
            {
                _navSupportBadge = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Bold, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
                _navSupportBadge.SetResourceReference(TextBlock.ForegroundProperty, "RoseBrush");
                DockPanel.SetDock(_navSupportBadge, Dock.Right);
                dp.Children.Add(_navSupportBadge);
            }

            TextBlock tb = new TextBlock { Text = label, FontSize = 12.8, VerticalAlignment = VerticalAlignment.Center };
            dp.Children.Add(tb);
            btn.Content = dp;

            btn.Click += delegate { NavigateTo(viewId, false); };
            _navButtons[viewId] = btn;
            parent.Children.Add(btn);
        }

        private void UpdateNavStyles()
        {
            foreach (KeyValuePair<string, Button> kv in _navButtons)
            {
                bool active = string.Equals(kv.Key, _activeViewId, StringComparison.OrdinalIgnoreCase);
                if (active)
                {
                    kv.Value.SetResourceReference(Button.BackgroundProperty, "AccentSoftBrush");
                    kv.Value.SetResourceReference(Button.ForegroundProperty, "AccentBrush");
                    kv.Value.FontWeight = FontWeights.SemiBold;
                    if (_navIndicators.ContainsKey(kv.Key)) _navIndicators[kv.Key].Visibility = Visibility.Visible;
                    if (_navIcons.ContainsKey(kv.Key)) _navIcons[kv.Key].SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                }
                else
                {
                    kv.Value.Background = Brushes.Transparent;
                    kv.Value.SetResourceReference(Button.ForegroundProperty, "TextMain");
                    kv.Value.FontWeight = FontWeights.Normal;
                    if (_navIndicators.ContainsKey(kv.Key)) _navIndicators[kv.Key].Visibility = Visibility.Hidden;
                    if (_navIcons.ContainsKey(kv.Key)) _navIcons[kv.Key].SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
                }
            }
        }

        private void RegisterViews()
        {
            Register(new DashboardView(this));
            Register(new AdvisorView(this));
            Register(new TweaksView(this));
            Register(new ServicesView(this));
            Register(new InputLagView(this));
            Register(new DisplayView(this));
            Register(new AudioView(this));
            Register(new GameModeView(this));
            Register(new AppsOptimizerView(this));
            Register(new NetworkView(this));
            Register(new CleanerView(this));
            Register(new GgosView(this));
            Register(new SafetyView(this));
            Register(new SettingsView(this));
            Register(new SupportView(this));
        }

        private void Register(IGGView view)
        {
            _views[view.ViewId] = view;
        }

        public void NavigateTo(string viewId, bool forceRefresh)
        {
            if (!_views.ContainsKey(viewId)) viewId = "dashboard";
            _activeViewId = viewId;
            IGGView view = _views[viewId];
            _headerTitle.Text = view.Title;
            _headerSubtitle.Text = view.Subtitle;
            _contentHost.Content = view.RootElement;
            _mainScroller.ScrollToTop();
            UpdateNavStyles();
            view.OnActivated(forceRefresh);
        }

        public void RefreshOverviewAsync(bool forceHardwareScan)
        {
            SetBusy(true, forceHardwareScan ? "Reescaneando hardware..." : "Carregando diagnóstico...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    HardwareProfile hw = Program.GetOrScanHardware(forceHardwareScan);
                    List<TweakItem> tweaks = TweakEngine.GetAllTweaks(hw);
                    SetupAnalysis analysis = AdvisorEngine.Analyze(hw, tweaks);
                    LiveTelemetry tel = HardwareScanner.GetLiveTelemetry();
                    AppSettings settings = SettingsEngine.GetSettings();

                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        CurrentHardware = hw;
                        CurrentTweaks = tweaks;
                        CurrentAnalysis = analysis;
                        CurrentSettings = settings;
                        LastTelemetry = tel;
                        UpdateHeaderHardwarePill();
                        UpdatePendingRebootBanner();
                        UpdateFpsBadge();
                        SetBusy(false, null);
                        if (DataRefreshed != null) DataRefreshed();
                        if (_views.ContainsKey(_activeViewId))
                            _views[_activeViewId].OnActivated(false);
                    }));
                }
                catch (Exception ex)
                {
                    SupportEngine.LogError("ERROR", "MainWindow.RefreshOverview", ex.Message, ex.ToString());
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        SetBusy(false, null);
                        ShowToast("Erro ao escanear sistema: " + ex.Message, false);
                    }));
                }
            });
        }

        private void UpdateHeaderHardwarePill()
        {
            if (CurrentHardware == null) return;
            string cpu = CurrentHardware.Cpu != null ? CurrentHardware.Cpu.Name : "CPU";
            if (cpu.Length > 28) cpu = cpu.Substring(0, 28).Trim() + "...";
            string gpu = CurrentHardware.PrimaryGpu != null ? CurrentHardware.PrimaryGpu.Name : "GPU";
            if (gpu.Length > 24) gpu = gpu.Substring(0, 24).Trim() + "...";
            _hwPillText.Text = string.Format("{0}  |  {1}  |  {2} Hz", cpu, gpu, CurrentHardware.PrimaryRefreshRateHz);
        }

        public void UpdatePendingRebootBanner()
        {
            List<string> reasons = Program.GetPendingRebootReasons();
            if (reasons.Count > 0)
            {
                _rebootBannerText.Text = "Reinicio pendente (" + reasons.Count + "): " + string.Join(", ", reasons.ToArray());
                _rebootBanner.Visibility = Visibility.Visible;
            }
            else
            {
                _rebootBanner.Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateFpsBadge()
        {
            if (FpsOverlayEngine.IsActive)
            {
                _fpsQuickBtn.Content = FpsOverlayEngine.CurrentFps > 0 ? ("FPS: " + FpsOverlayEngine.CurrentFps) : "FPS: ON";
                _fpsQuickBtn.SetResourceReference(Button.BackgroundProperty, "AccentBrush");
                _fpsQuickBtn.SetResourceReference(Button.ForegroundProperty, "AccentTextBrush");
            }
            else
            {
                _fpsQuickBtn.Content = "FPS: OFF";
                _fpsQuickBtn.SetResourceReference(Button.BackgroundProperty, "BgCard");
                _fpsQuickBtn.SetResourceReference(Button.ForegroundProperty, "TextMain");
            }
        }

        private void StartTelemetryTimer()
        {
            int iv = CurrentSettings != null ? Math.Max(1000, Math.Min(5000, CurrentSettings.TelemetryIntervalMs)) : 1800;
            _telemetryTimer = new DispatcherTimer();
            _telemetryTimer.Interval = TimeSpan.FromMilliseconds(iv);
            _telemetryTimer.Tick += delegate
            {
                if (!this.IsVisible || _telemetryBusy) return;
                _telemetryBusy = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        LiveTelemetry tel = HardwareScanner.GetLiveTelemetry();
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            LastTelemetry = tel;
                            CpuHistory.Add(tel.CpuPercent);
                            if (CpuHistory.Count > 30) CpuHistory.RemoveAt(0);
                            RamHistory.Add(tel.RamPercent);
                            if (RamHistory.Count > 30) RamHistory.RemoveAt(0);

                            UpdateFpsBadge();
                            UpdatePendingRebootBanner();

                            if (_navSupportBadge != null)
                            {
                                _navSupportBadge.Text = tel.SupportErrorCount > 0 ? tel.SupportErrorCount.ToString() : "";
                                _navSupportBadge.Visibility = tel.SupportErrorCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                            }
                            if (_navUpdateDot != null)
                            {
                                _navUpdateDot.Visibility = tel.UpdateAvailable ? Visibility.Visible : Visibility.Collapsed;
                            }

                            if (TelemetryUpdated != null) TelemetryUpdated(tel);
                            _telemetryBusy = false;
                        }));
                    }
                    catch
                    {
                        _telemetryBusy = false;
                    }
                });
            };
            _telemetryTimer.Start();
        }

        public void SetBusy(bool busy, string label)
        {
            if (busy)
            {
                _busyIndicator.Content = string.IsNullOrEmpty(label) ? "Processando..." : label;
                _busyIndicator.Visibility = Visibility.Visible;
            }
            else
            {
                _busyIndicator.Visibility = Visibility.Collapsed;
            }
        }

        public void RunAction(string busyMessage, Func<ActionResult> work, Action<ActionResult> onDone = null)
        {
            SetBusy(true, busyMessage);
            ThreadPool.QueueUserWorkItem(delegate
            {
                ActionResult res = null;
                try { res = work(); }
                catch (Exception ex)
                {
                    SupportEngine.LogError("ERROR", "UI.RunAction", ex.Message, ex.ToString());
                    res = ActionResult.Fail("Erro: " + ex.Message);
                }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetBusy(false, null);
                    UpdatePendingRebootBanner();
                    if (res != null && !string.IsNullOrWhiteSpace(res.Message))
                    {
                        ShowToast(res.Message, res.Success);
                    }
                    if (onDone != null) onDone(res);
                }));
            });
        }

        public void RunBackground<T>(string busyMessage, Func<T> work, Action<T> onDone)
        {
            if (!string.IsNullOrEmpty(busyMessage)) SetBusy(true, busyMessage);
            ThreadPool.QueueUserWorkItem(delegate
            {
                T result = default(T);
                Exception err = null;
                try { result = work(); }
                catch (Exception ex)
                {
                    err = ex;
                    SupportEngine.LogError("ERROR", "UI.RunBackground", ex.Message, ex.ToString());
                }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (!string.IsNullOrEmpty(busyMessage)) SetBusy(false, null);
                    if (err != null) ShowToast("Erro: " + err.Message, false);
                    else if (onDone != null) onDone(result);
                }));
            });
        }

        public void ShowToast(string message, bool isSuccess)
        {
            if (isSuccess && CurrentSettings != null && !CurrentSettings.ShowToasts) return;

            Border toast = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 6, 0, 0),
                BorderThickness = new Thickness(1)
            };
            toast.SetResourceReference(Border.BackgroundProperty, "BgCard");
            toast.SetResourceReference(Border.BorderBrushProperty, isSuccess ? "AccentBrush" : "RoseBrush");

            DockPanel dp = new DockPanel();
            Border bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 10, 0) };
            bar.SetResourceReference(Border.BackgroundProperty, isSuccess ? "AccentBrush" : "RoseBrush");
            DockPanel.SetDock(bar, Dock.Left);
            dp.Children.Add(bar);

            TextBlock tb = new TextBlock { Text = message ?? "", FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            dp.Children.Add(tb);

            toast.Child = dp;
            toast.MouseLeftButtonUp += delegate { _toastPanel.Children.Remove(toast); };
            _toastPanel.Children.Add(toast);
            while (_toastPanel.Children.Count > 4) _toastPanel.Children.RemoveAt(0);

            DispatcherTimer hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(isSuccess ? 4.2 : 6.5) };
            hideTimer.Tick += delegate
            {
                hideTimer.Stop();
                _toastPanel.Children.Remove(toast);
            };
            hideTimer.Start();
        }

        public void RunOneClickOptimizationDialog(string mode)
        {
            bool extreme = string.Equals(mode, "extreme", StringComparison.OrdinalIgnoreCase);
            Window dlg = new Window
            {
                Title = extreme ? "Otimização 1-Clique — Modo Competitivo Extremo" : "Otimização Total 1-Clique (Desempenho Máximo Seguro)",
                Width = 660,
                Height = 470,
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };
            dlg.Resources.MergedDictionaries.Add(ThemePalette.Resources);
            dlg.SetResourceReference(Window.BackgroundProperty, "BgDeep");
            dlg.Loaded += delegate { ThemePalette.ApplyWindowDarkTitleBar(dlg); };

            DockPanel dp = new DockPanel { Margin = new Thickness(18) };

            StackPanel top = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            TextBlock headTxt = UiFactory.TitleText(extreme ? "Aplicando Modo Competitivo Extremo..." : "Aplicando Otimização Total em 1 Clique...", 16, FontWeights.Bold);
            TextBlock stepTxt = UiFactory.MutedText("Preparando módulos de otimização (Windows, Input Lag, Serviços, Rede, Launchers e RAM)...", 12.5);
            stepTxt.Margin = new Thickness(0, 4, 0, 10);
            ProgressBar pb = UiFactory.StyledProgressBar(5, 100, 10, extreme ? "AmberBrush" : "EmeraldBrush");
            top.Children.Add(headTxt);
            top.Children.Add(stepTxt);
            top.Children.Add(pb);
            DockPanel.SetDock(top, Dock.Top);
            dp.Children.Add(top);

            StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            Button closeBtn = UiFactory.ActionButton("Concluir", delegate { dlg.Close(); }, "primary");
            closeBtn.IsEnabled = false;
            footer.Children.Add(closeBtn);
            DockPanel.SetDock(footer, Dock.Bottom);
            dp.Children.Add(footer);

            TextBox logBox = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = UiFactory.MonoFont,
                FontSize = 11.8,
                Text = "Iniciando sequência de otimização automática...\r\n"
            };
            dp.Children.Add(logBox);
            dlg.Content = dp;

            ThreadPool.QueueUserWorkItem(delegate
            {
                OneClickReport rep = OneClickOptimizerEngine.RunOneClickOptimization(mode, delegate(int pct, string msg)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        pb.Value = pct;
                        stepTxt.Text = msg;
                        logBox.AppendText("> " + msg + "\r\n");
                        logBox.ScrollToEnd();
                    }));
                });

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    pb.Value = 100;
                    headTxt.Text = string.Format("Concluído! Score do PC: {0} -> {1}/100", rep.ScoreBefore, rep.ScoreAfter);
                    stepTxt.Text = string.Format("{0} de {1} etapas aplicadas com sucesso. Todos os valores originais estão salvos no backup!", rep.StepsSucceeded, rep.StepsTotal);
                    logBox.AppendText("\r\n=== RESUMO FINAL ===\r\n");
                    foreach (string s in rep.StepSummaries) logBox.AppendText(s + "\r\n");
                    logBox.ScrollToEnd();
                    closeBtn.IsEnabled = true;
                    RefreshOverviewAsync(true);
                    UpdatePendingRebootBanner();
                    ShowToast(string.Format("Otimização 1-Clique concluída! Score: {0} -> {1}/100", rep.ScoreBefore, rep.ScoreAfter), true);
                }));
            });

            dlg.ShowDialog();
        }
    }
}
