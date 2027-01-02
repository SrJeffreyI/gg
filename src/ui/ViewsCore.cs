using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VeloxOptimizer.UI
{
    // =========================================================================
    // 1. DASHBOARD VIEW (VISÃO GERAL)
    // =========================================================================
    public class DashboardView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();

        private Path _scoreArc;
        private TextBlock _scoreVal;
        private TextBlock _scoreSub;
        private TextBlock _profileTitle;
        private TextBlock _verdictText;
        private Border _tierBadge;

        private TextBlock _cpuVal, _cpuSub;
        private TextBlock _ramVal, _ramSub;
        private TextBlock _gpuVal, _gpuSub;
        private TextBlock _sysVal, _sysSub;
        private Canvas _cpuSpark;
        private Canvas _ramSpark;
        private StackPanel _hwGridPanel;

        public string ViewId { get { return "dashboard"; } }
        public string Title { get { return "Visão Geral"; } }
        public string Subtitle { get { return "Telemetria ao vivo, pontuação do PC, mini benchmark e resumo completo do hardware"; } }
        public UIElement RootElement { get { return _root; } }

        public DashboardView(MainWindow win)
        {
            _win = win;
            BuildUi();
            _win.TelemetryUpdated += OnTelemetry;
            _win.DataRefreshed += RefreshFromWindow;
        }

        private void BuildUi()
        {
            // Hero score gauge + quick actions card
            Grid heroGrid = new Grid();
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(158) });
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border scoreBox = UiFactory.SubCard(UiFactory.ScoreGauge(out _scoreArc, out _scoreVal, out _scoreSub), new Thickness(8), new Thickness(0, 0, 18, 0));
            scoreBox.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(scoreBox, 0);
            heroGrid.Children.Add(scoreBox);

            StackPanel mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            StackPanel titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _profileTitle = UiFactory.TitleText("Analisando perfil do computador...", 17, FontWeights.Bold);
            _tierBadge = UiFactory.Badge("SCAN", "CyanBrush");
            _tierBadge.Margin = new Thickness(10, 0, 0, 0);
            titleRow.Children.Add(_profileTitle);
            titleRow.Children.Add(_tierBadge);
            _verdictText = UiFactory.MutedText("Aguarde alguns segundos enquanto o scanner lê CPU, GPU, RAM, armazenamento e registro.", 12.5);
            _verdictText.Margin = new Thickness(0, 8, 0, 0);
            mid.Children.Add(titleRow);
            mid.Children.Add(_verdictText);
            Grid.SetColumn(mid, 1);
            heroGrid.Children.Add(mid);

            StackPanel actions = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 228 };
            Button bOneClick = UiFactory.ActionButton("Otimizar Tudo em 1 Clique", delegate
            {
                _win.RunOneClickOptimizationDialog("safe");
            }, "primary");
            bOneClick.Margin = new Thickness(0, 0, 0, 6);
            Button bExtreme = UiFactory.ActionButton("Modo Competitivo Extremo", delegate
            {
                if (MessageBox.Show("O Modo Competitivo Extremo aplica otimizações avançadas (Serviços Competitivo, Svchost, WMI Autologgers OFF, MSI Mode PCI e Shader Cache).\n\nDeseja iniciar agora?", "Modo Competitivo Extremo", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    _win.RunOneClickOptimizationDialog("extreme");
                }
            }, "secondary");
            bExtreme.Margin = new Thickness(0, 0, 0, 6);
            Button b2 = UiFactory.ActionButton("Limpar RAM (Standby)", delegate
            {
                _win.RunAction("Limpando Standby List...", delegate { return CleanerEngine.FlushStandbyMemory(); });
            }, "secondary");
            b2.Margin = new Thickness(0, 0, 0, 6);
            Button bBench = UiFactory.ActionButton("Mini Benchmark CPU + Timer", delegate { RunQuickBenchmark(); }, "secondary");
            bBench.Margin = new Thickness(0, 0, 0, 6);
            Grid bottomRow = new Grid();
            bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Button b3 = UiFactory.ActionButton("Processos", delegate { ShowTopProcessesDialog(); }, "secondary", 11.5);
            b3.Padding = new Thickness(6, 6, 6, 6);
            Grid.SetColumn(b3, 0);
            Button b4 = UiFactory.ActionButton("Reverter", delegate
            {
                if (MessageBox.Show("Deseja reverter todas as otimizações salvas no backup para os valores originais?", "Reverter Tudo", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                {
                    _win.RunAction("Revertendo otimizações...", delegate { return TweakEngine.RevertAllTweaks(Program.GetOrScanHardware(false)); }, delegate { _win.RefreshOverviewAsync(true); });
                }
            }, "danger", 11.5);
            b4.Padding = new Thickness(6, 6, 6, 6);
            Grid.SetColumn(b4, 2);
            bottomRow.Children.Add(b3);
            bottomRow.Children.Add(b4);

            actions.Children.Add(bOneClick);
            actions.Children.Add(bExtreme);
            actions.Children.Add(b2);
            actions.Children.Add(bBench);
            actions.Children.Add(bottomRow);
            Grid.SetColumn(actions, 2);
            heroGrid.Children.Add(actions);

            _root.Children.Add(UiFactory.Card(heroGrid));

            // 4 live KPI cards with top color accent strips
            Grid mGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            for (int i = 0; i < 4; i++)
                mGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel cpuTile = new StackPanel();
            cpuTile.Children.Add(UiFactory.MetricTile("USO DE CPU", out _cpuVal, out _cpuSub, "CyanBrush"));
            _cpuSpark = UiFactory.SparklineCanvas(_win.CpuHistory, "CyanBrush", 210, 44);
            _cpuSpark.Margin = new Thickness(0, 8, 0, 0);
            cpuTile.Children.Add(_cpuSpark);
            Border cCpu = UiFactory.AccentTopCard(cpuTile, "CyanBrush", new Thickness(14), new Thickness(0, 0, 10, 0));
            Grid.SetColumn(cCpu, 0);
            mGrid.Children.Add(cCpu);

            StackPanel ramTile = new StackPanel();
            ramTile.Children.Add(UiFactory.MetricTile("MEMÓRIA RAM", out _ramVal, out _ramSub, "EmeraldBrush"));
            _ramSpark = UiFactory.SparklineCanvas(_win.RamHistory, "EmeraldBrush", 210, 44);
            _ramSpark.Margin = new Thickness(0, 8, 0, 0);
            ramTile.Children.Add(_ramSpark);
            Border cRam = UiFactory.AccentTopCard(ramTile, "EmeraldBrush", new Thickness(14), new Thickness(0, 0, 10, 0));
            Grid.SetColumn(cRam, 1);
            mGrid.Children.Add(cRam);

            Border cGpu = UiFactory.AccentTopCard(UiFactory.MetricTile("GPU / TEMPERATURA", out _gpuVal, out _gpuSub, "AmberBrush"), "AmberBrush", new Thickness(14), new Thickness(0, 0, 10, 0));
            Grid.SetColumn(cGpu, 2);
            mGrid.Children.Add(cGpu);

            Border cSys = UiFactory.AccentTopCard(UiFactory.MetricTile("SISTEMA & ENERGIA", out _sysVal, out _sysSub, "VioletBrush"), "VioletBrush", new Thickness(14), new Thickness(0));
            Grid.SetColumn(cSys, 3);
            mGrid.Children.Add(cSys);

            _root.Children.Add(mGrid);

            // Hardware summary card
            StackPanel hwWrap = new StackPanel();
            hwWrap.Children.Add(UiFactory.TitleText("Especificações do Hardware Detectado", 15, FontWeights.SemiBold));
            _hwGridPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            hwWrap.Children.Add(_hwGridPanel);
            _root.Children.Add(UiFactory.Card(hwWrap));
        }

        public void OnActivated(bool forceRefresh)
        {
            if (forceRefresh) _win.RefreshOverviewAsync(true);
            else RefreshFromWindow();
        }

        private void RefreshFromWindow()
        {
            if (_win.CurrentAnalysis != null)
            {
                SetupAnalysis a = _win.CurrentAnalysis;
                UiFactory.UpdateScoreGauge(_scoreArc, _scoreVal, a.OverallScore);
                _scoreSub.Text = string.Format("Potencial: {0}", a.PotentialScore);
                _profileTitle.Text = a.ProfileTitle ?? "Perfil PC";
                TextBlock badgeTxt = _tierBadge.Child as TextBlock;
                if (badgeTxt != null) badgeTxt.Text = string.IsNullOrEmpty(a.ProfileTier) ? "PC" : a.ProfileTier;
                _verdictText.Text = a.AiVerdict ?? a.ProfileSubtitle ?? "";
            }
            if (_win.LastTelemetry != null) OnTelemetry(_win.LastTelemetry);
            RenderHardwareDetails(_win.CurrentHardware);
        }

        private void OnTelemetry(LiveTelemetry t)
        {
            if (t == null) return;
            _cpuVal.Text = string.Format("{0:0}%", t.CpuPercent);
            _cpuSub.Text = string.Format("{0} processos ativos", t.ProcessCount);
            UiFactory.UpdateSparkline(_cpuSpark, _win.CpuHistory, "CyanBrush");

            _ramVal.Text = string.Format("{0:0}%", t.RamPercent);
            _ramSub.Text = string.Format("{0:0.0} / {1:0.0} GB ({2:0.0} GB livre)", t.RamUsedGb, t.RamTotalGb, t.RamAvailableGb);
            UiFactory.UpdateSparkline(_ramSpark, _win.RamHistory, "EmeraldBrush");

            if (t.GpuTelemetryAvailable)
            {
                _gpuVal.Text = string.Format("{0}°C  •  {1}%", t.GpuTempC, t.GpuLoadPercent);
                _gpuSub.Text = t.GpuFanRpm > 0 ? string.Format("Ventoinha: {0} RPM (NVAPI)", t.GpuFanRpm) : "Telemetria NVIDIA NVAPI ativa";
            }
            else
            {
                _gpuVal.Text = _win.CurrentHardware != null && _win.CurrentHardware.PrimaryGpu != null ? (_win.CurrentHardware.PrimaryGpu.VramGb.ToString("0.#") + " GB") : "OK";
                _gpuSub.Text = _win.CurrentHardware != null && _win.CurrentHardware.PrimaryGpu != null ? _win.CurrentHardware.PrimaryGpu.Name : "GPU detectada";
            }

            _sysVal.Text = t.GameModeActive ? "MODO JOGO" : string.Format("{0:0.0}h", t.UptimeHours);
            _sysSub.Text = string.Format("{0} • Disco C: {1:0} GB livre", t.ActivePowerPlan ?? "Energia", t.SystemDriveFreeGb);
        }

        private void RunQuickBenchmark()
        {
            _win.RunBackground("Executando Mini Benchmark CPU (1T/MT) + Timer Jitter...", delegate
            {
                // 1. Single-thread math burst (~350ms)
                Stopwatch sw1 = Stopwatch.StartNew();
                long ops1 = 0;
                double acc = 1.0001;
                while (sw1.ElapsedMilliseconds < 350)
                {
                    for (int i = 0; i < 10000; i++) acc = Math.Sqrt(acc * 1.000013 + 3.14159);
                    ops1++;
                }
                int singleScore = (int)Math.Round(ops1 * 1000.0 / Math.Max(1, sw1.ElapsedMilliseconds));

                // 2. Multi-thread burst (~450ms)
                int threads = Math.Max(1, Environment.ProcessorCount);
                long multiOps = 0;
                Stopwatch swM = Stopwatch.StartNew();
                Parallel.For(0, threads, delegate(int idx)
                {
                    long local = 0;
                    double a = 1.0001 + idx;
                    while (swM.ElapsedMilliseconds < 450)
                    {
                        for (int i = 0; i < 10000; i++) a = Math.Sqrt(a * 1.000013 + 3.14159);
                        local++;
                    }
                    Interlocked.Add(ref multiOps, local);
                });
                int multiScore = (int)Math.Round(multiOps * 1000.0 / Math.Max(1, swM.ElapsedMilliseconds));

                // 3. Windows Timer Resolution & Jitter sample (80 samples of Sleep(1))
                double sumMs = 0, maxMs = 0, minMs = 999;
                Stopwatch swT = new Stopwatch();
                for (int i = 0; i < 80; i++)
                {
                    swT.Restart();
                    Thread.Sleep(1);
                    swT.Stop();
                    double ms = swT.Elapsed.TotalMilliseconds;
                    sumMs += ms;
                    if (ms > maxMs) maxMs = ms;
                    if (ms < minMs) minMs = ms;
                }
                double avgTimer = sumMs / 80.0;

                return string.Format(
                    "======================================================\r\n" +
                    "  MINI BENCHMARK NATIVO — PAINEL GG (v3.6.0)\r\n" +
                    "======================================================\r\n\r\n" +
                    "CPU Single-Thread  : {0} pts\r\n" +
                    "CPU Multi-Thread   : {1} pts  ({2} threads)\r\n" +
                    "Escalabilidade MT  : {3:0.0}x\r\n\r\n" +
                    "--- LATÊNCIA DO AGENDADOR / TIMER WINDOWS ---\r\n" +
                    "Sleep(1) Médio     : {4:0.00} ms  (ideal em jogos: <= 1.50 ms)\r\n" +
                    "Sleep(1) Mínimo    : {5:0.00} ms\r\n" +
                    "Sleep(1) Pico Máx  : {6:0.00} ms  (jitter)\r\n\r\n" +
                    "DICA: Se o Sleep(1) médio estiver acima de 2.0 ms (~15.6 ms),\r\n" +
                    "ative o 'Timer 0.5 ms' na aba Mouse & Input Lag e rode este teste\r\n" +
                    "novamente para ver a queda imediata na latência do agendador!",
                    singleScore, multiScore, threads, (double)multiScore / Math.Max(1, singleScore), avgTimer, minMs, maxMs);
            }, delegate(string report)
            {
                UiFactory.ShowInfoDialog(_win, "Resultado — Mini Benchmark CPU & Timer", report);
            });
        }

        private void RenderHardwareDetails(HardwareProfile hw)
        {
            _hwGridPanel.Children.Clear();
            if (hw == null)
            {
                _hwGridPanel.Children.Add(UiFactory.MutedText("Carregando hardware..."));
                return;
            }

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel left = new StackPanel();
            StackPanel right = new StackPanel();
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 2);

            if (hw.Cpu != null)
                AddHwRow(left, "Processador (CPU)", hw.Cpu.Name, string.Format("{0} Núcleos / {1} Threads • {2} MHz • L3: {3} KB", hw.Cpu.Cores, hw.Cpu.Threads, hw.Cpu.MaxClockMhz, hw.Cpu.L3CacheKb));
            if (hw.PrimaryGpu != null)
                AddHwRow(left, "Placa de Vídeo (GPU)", hw.PrimaryGpu.Name, string.Format("{0:0.#} GB VRAM • Driver {1} ({2}) • {3} @ {4} Hz", hw.PrimaryGpu.VramGb, hw.PrimaryGpu.DriverVersion, hw.PrimaryGpu.DriverDate, hw.PrimaryResolution, hw.PrimaryRefreshRateHz));
            if (hw.Ram != null)
                AddHwRow(left, "Memória RAM", string.Format("{0:0.#} GB {1} @ {2} MHz", hw.Ram.TotalGb, hw.Ram.Generation, hw.Ram.SpeedMhz), string.Format("{0} módulo(s) • {1} • {2}", hw.Ram.StickCount, hw.Ram.ChannelMode, hw.Ram.Manufacturer));

            AddHwRow(right, "Placa-Mãe & BIOS", hw.Motherboard ?? "N/D", string.Format("BIOS: {0} • Formato: {1} • {2} monitor(es)", hw.BiosVersion ?? "N/D", hw.FormFactor ?? "Desktop", hw.MonitorCount));
            if (hw.Os != null)
                AddHwRow(right, "Sistema Operacional", string.Format("{0} {1} (Build {2})", hw.Os.Name, hw.Os.DisplayVersion, hw.Os.BuildNumber), string.Format("Plano: {0} • HAGS: {1} • VBS: {2}", hw.Os.ActivePowerPlanName, hw.Os.HagsEnabled ? "ON" : "OFF", hw.Os.VbsEnabled ? "ON" : "OFF"));
            if (hw.Network != null)
                AddHwRow(right, "Rede Ativa", hw.Network.Name ?? hw.Network.Description, string.Format("{0} • {1} Mbps • IP: {2} • DNS: {3}", hw.Network.Type, hw.Network.SpeedMbps, hw.Network.IpAddress, hw.Network.DnsServers != null ? string.Join(", ", hw.Network.DnsServers.ToArray()) : "DHCP"));

            if (hw.Disks != null && hw.Disks.Count > 0)
            {
                string disksStr = string.Join("  |  ", hw.Disks.Select(d => string.Format("{0} ({1}, {2:0} GB)", d.Model, d.MediaType, d.SizeGb)).ToArray());
                AddHwRow(left, "Armazenamento", disksStr, hw.HasNvme ? "NVMe detectado — ótimo tempo de carregamento" : (hw.HasSsd ? "SSD detectado" : "HDD detectado"));
            }

            g.Children.Add(left);
            g.Children.Add(right);
            _hwGridPanel.Children.Add(g);
        }

        private void AddHwRow(StackPanel parent, string label, string main, string sub)
        {
            StackPanel sp = new StackPanel();
            sp.Children.Add(UiFactory.DimText(label.ToUpperInvariant(), 10));
            TextBlock m = UiFactory.TitleText(main ?? "N/D", 13.5, FontWeights.SemiBold);
            m.Margin = new Thickness(0, 2, 0, 2);
            sp.Children.Add(m);
            sp.Children.Add(UiFactory.MutedText(sub ?? "", 11.5));
            parent.Children.Add(UiFactory.SubCard(sp));
        }

        private void ShowTopProcessesDialog()
        {
            Window dlg = new Window
            {
                Title = "Top Processos — CPU & Memória RAM",
                Width = 760,
                Height = 560,
                Owner = _win,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            dlg.Resources.MergedDictionaries.Add(ThemePalette.Resources);
            dlg.SetResourceReference(Window.BackgroundProperty, "BgDeep");
            dlg.Loaded += delegate { ThemePalette.ApplyWindowDarkTitleBar(dlg); };

            DockPanel dp = new DockPanel { Margin = new Thickness(16) };
            StackPanel listPanel = new StackPanel();

            Action loadProcs = delegate
            {
                _win.RunBackground("Lendo processos ativos...", delegate { return HardwareScanner.GetTopProcesses(); }, delegate(List<ProcessUsageItem> procs)
                {
                    listPanel.Children.Clear();
                    if (procs == null || procs.Count == 0)
                    {
                        listPanel.Children.Add(UiFactory.MutedText("Nenhum processo encontrado."));
                        return;
                    }
                    foreach (ProcessUsageItem p in procs)
                    {
                        ProcessUsageItem item = p;
                        Grid row = new Grid();
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                        StackPanel info = new StackPanel();
                        info.Children.Add(UiFactory.TitleText(string.Format("{0}  (PID {1})", item.Name, item.Pid), 13));
                        if (!string.IsNullOrWhiteSpace(item.Title))
                            info.Children.Add(UiFactory.DimText(item.Title, 11));
                        Grid.SetColumn(info, 0);

                        TextBlock ram = UiFactory.MonoText(string.Format("{0:0.0} MB", item.RamMb), 12, "EmeraldBrush");
                        ram.VerticalAlignment = VerticalAlignment.Center;
                        Grid.SetColumn(ram, 1);

                        TextBlock cpu = UiFactory.MonoText(string.Format("{0:0.0}% CPU", item.CpuPercent), 12, "CyanBrush");
                        cpu.VerticalAlignment = VerticalAlignment.Center;
                        Grid.SetColumn(cpu, 2);

                        Button killBtn = UiFactory.ActionButton(item.IsSystemProtected ? "Protegido" : "Encerrar", delegate
                        {
                            _win.RunAction("Encerrando processo " + item.Name + "...", delegate { return HardwareScanner.KillProcessSafe(item.Pid); });
                            dlg.Close();
                        }, item.IsSystemProtected ? "secondary" : "danger", 11.5);
                        killBtn.IsEnabled = !item.IsSystemProtected;
                        killBtn.Padding = new Thickness(10, 4, 10, 4);
                        Grid.SetColumn(killBtn, 3);

                        row.Children.Add(info);
                        row.Children.Add(ram);
                        row.Children.Add(cpu);
                        row.Children.Add(killBtn);
                        listPanel.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                    }
                });
            };

            DockPanel topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            Button refBtn = UiFactory.ActionButton("Atualizar Lista", delegate { loadProcs(); }, "primary", 12);
            DockPanel.SetDock(refBtn, Dock.Right);
            topBar.Children.Add(refBtn);
            topBar.Children.Add(UiFactory.TitleText("Processos que mais consomem recursos", 15, FontWeights.Bold));
            DockPanel.SetDock(topBar, Dock.Top);
            dp.Children.Add(topBar);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel };
            dp.Children.Add(sv);
            dlg.Content = dp;
            loadProcs();
            dlg.ShowDialog();
        }
    }

    // =========================================================================
    // 2. ADVISOR VIEW (CONSULTOR DO PC)
    // =========================================================================
    public class AdvisorView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private string _filter = "all";

        private TextBlock _verdictHead;
        private TextBlock _verdictBody;
        private StackPanel _pillarsPanel;
        private StackPanel _strengthsPanel;
        private StackPanel _bottlenecksPanel;
        private StackPanel _recsPanel;
        private StackPanel _filterBar;

        public string ViewId { get { return "advisor"; } }
        public string Title { get { return "Consultor Inteligente do PC"; } }
        public string Subtitle { get { return "Diagnóstico personalizado de gargalos, pilares de desempenho e recomendações 1-clique"; } }
        public UIElement RootElement { get { return _root; } }

        public AdvisorView(MainWindow win)
        {
            _win = win;
            BuildUi();
            _win.DataRefreshed += Render;
        }

        private void BuildUi()
        {
            StackPanel head = new StackPanel();
            _verdictHead = UiFactory.TitleText("Diagnóstico do Setup", 16, FontWeights.Bold);
            _verdictBody = UiFactory.MutedText("Carregando análise...", 12.5);
            _verdictBody.Margin = new Thickness(0, 6, 0, 12);
            _pillarsPanel = new StackPanel();
            head.Children.Add(_verdictHead);
            head.Children.Add(_verdictBody);
            head.Children.Add(_pillarsPanel);
            _root.Children.Add(UiFactory.Card(head));

            Grid sbGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            sbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            sbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _strengthsPanel = new StackPanel();
            _bottlenecksPanel = new StackPanel();
            Border cStr = UiFactory.AccentTopCard(_strengthsPanel, "EmeraldBrush", new Thickness(14), new Thickness(0));
            Border cBot = UiFactory.AccentTopCard(_bottlenecksPanel, "AmberBrush", new Thickness(14), new Thickness(0));
            Grid.SetColumn(cStr, 0);
            Grid.SetColumn(cBot, 2);
            sbGrid.Children.Add(cStr);
            sbGrid.Children.Add(cBot);
            _root.Children.Add(sbGrid);

            StackPanel recWrap = new StackPanel();
            DockPanel recHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            _filterBar = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(_filterBar, Dock.Right);
            recHead.Children.Add(_filterBar);
            recHead.Children.Add(UiFactory.TitleText("Recomendações Personalizadas para o seu Hardware", 15, FontWeights.SemiBold));
            recWrap.Children.Add(recHead);

            _recsPanel = new StackPanel();
            recWrap.Children.Add(_recsPanel);
            _root.Children.Add(UiFactory.Card(recWrap));
        }

        private void RebuildAdvisorFilters()
        {
            _filterBar.Children.Clear();
            Button applyAll = UiFactory.ActionButton("Aplicar Pendentes", delegate
            {
                _win.RunAction("Aplicando todas as recomendações pendentes...", delegate { return TweakEngine.ApplySmartBoost(Program.GetOrScanHardware(false)); }, delegate { _win.RefreshOverviewAsync(true); });
            }, "success", 11.5);
            applyAll.Padding = new Thickness(10, 5, 10, 5);
            applyAll.Margin = new Thickness(0, 0, 8, 0);
            _filterBar.Children.Add(applyAll);
            _filterBar.Children.Add(MakeFilterBtn("Todas", "all"));
            _filterBar.Children.Add(MakeFilterBtn("Pendentes", "pending"));
            _filterBar.Children.Add(MakeFilterBtn("Aplicadas", "applied"));
        }

        private Button MakeFilterBtn(string label, string key)
        {
            Button b = UiFactory.ActionButton(label, delegate { _filter = key; Render(); }, _filter == key ? "primary" : "secondary", 11.5);
            b.Padding = new Thickness(10, 5, 10, 5);
            b.Margin = new Thickness(6, 0, 0, 0);
            return b;
        }

        public void OnActivated(bool forceRefresh)
        {
            if (forceRefresh) _win.RefreshOverviewAsync(true);
            else Render();
        }

        private void Render()
        {
            SetupAnalysis a = _win.CurrentAnalysis;
            if (a == null) return;

            _verdictHead.Text = string.Format("{0} — Score {1}/100 (Potencial {2}/100)", a.ProfileTitle, a.OverallScore, a.PotentialScore);
            _verdictBody.Text = a.AiVerdict ?? a.ProfileSubtitle ?? "";

            _pillarsPanel.Children.Clear();
            if (a.Pillars != null)
            {
                Grid pg = new Grid();
                for (int i = 0; i < a.Pillars.Count; i++)
                    pg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                for (int i = 0; i < a.Pillars.Count; i++)
                {
                    PillarScore p = a.Pillars[i];
                    string colKey = p.Score >= 80 ? "EmeraldBrush" : (p.Score >= 55 ? "AmberBrush" : "RoseBrush");
                    StackPanel ps = new StackPanel();
                    DockPanel d = new DockPanel();
                    TextBlock sc = UiFactory.MonoText(p.Score + "%", 12, colKey);
                    DockPanel.SetDock(sc, Dock.Right);
                    d.Children.Add(sc);
                    d.Children.Add(UiFactory.TitleText(p.Label, 12));
                    ps.Children.Add(d);
                    ProgressBar pb = UiFactory.StyledProgressBar(p.Score, 100, 6, colKey);
                    pb.Margin = new Thickness(0, 6, 0, 4);
                    ps.Children.Add(pb);
                    ps.Children.Add(UiFactory.DimText(p.Status ?? "", 10.5));
                    Border bc = UiFactory.SubCard(ps, new Thickness(10), new Thickness(0, 0, i < a.Pillars.Count - 1 ? 8 : 0, 0));
                    Grid.SetColumn(bc, i);
                    pg.Children.Add(bc);
                }
                _pillarsPanel.Children.Add(pg);
            }

            _strengthsPanel.Children.Clear();
            _strengthsPanel.Children.Add(UiFactory.TitleText("Pontos Fortes", 14, FontWeights.SemiBold));
            if (a.Strengths != null && a.Strengths.Count > 0)
            {
                foreach (string s in a.Strengths)
                {
                    TextBlock tb = UiFactory.MutedText("+  " + s, 12);
                    tb.Margin = new Thickness(0, 6, 0, 0);
                    _strengthsPanel.Children.Add(tb);
                }
            }
            else _strengthsPanel.Children.Add(UiFactory.DimText("Nenhum ponto forte listado.", 12));

            _bottlenecksPanel.Children.Clear();
            _bottlenecksPanel.Children.Add(UiFactory.TitleText("Gargalos & Atenção", 14, FontWeights.SemiBold));
            if (a.Bottlenecks != null && a.Bottlenecks.Count > 0)
            {
                foreach (string b in a.Bottlenecks)
                {
                    TextBlock tb = UiFactory.MutedText("!  " + b, 12);
                    tb.Margin = new Thickness(0, 6, 0, 0);
                    _bottlenecksPanel.Children.Add(tb);
                }
            }
            else _bottlenecksPanel.Children.Add(UiFactory.DimText("Nenhum gargalo crítico detectado!", 12));

            _recsPanel.Children.Clear();
            RebuildAdvisorFilters();
            if (a.Recommendations == null) return;
            foreach (SetupRecommendation r in a.Recommendations)
            {
                if (_filter == "pending" && r.IsApplied) continue;
                if (_filter == "applied" && !r.IsApplied) continue;

                SetupRecommendation rec = r;
                DockPanel row = new DockPanel();
                StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                if (rec.IsApplied)
                {
                    right.Children.Add(UiFactory.Badge("APLICADO", "EmeraldBrush"));
                }
                else if (rec.IsActionable && !string.IsNullOrEmpty(rec.TweakId))
                {
                    right.Children.Add(UiFactory.ActionButton("Aplicar Agora", delegate
                    {
                        _win.RunAction("Aplicando " + rec.Title + "...", delegate
                        {
                            return TweakEngine.ApplyTweak(rec.TweakId, true, Program.GetOrScanHardware(false));
                        }, delegate { _win.RefreshOverviewAsync(true); });
                    }, "primary", 11.5));
                }
                else if (rec.ActionType == "navigate_cleaner" || rec.ActionType == "navigate_startup")
                {
                    right.Children.Add(UiFactory.ActionButton("Abrir Limpeza", delegate { _win.NavigateTo("cleaner", false); }, "primary", 11.5));
                }
                else if (rec.ActionType == "navigate_display")
                {
                    right.Children.Add(UiFactory.ActionButton("Abrir Monitor", delegate { _win.NavigateTo("display", false); }, "primary", 11.5));
                }
                else if (!string.IsNullOrWhiteSpace(rec.ManualGuide))
                {
                    right.Children.Add(UiFactory.ActionButton("Ver Guia", delegate
                    {
                        UiFactory.ShowInfoDialog(_win, rec.Title, rec.ManualGuide);
                    }, "secondary", 11.5));
                }
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);

                StackPanel left = new StackPanel();
                WrapPanel topLine = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                topLine.Children.Add(UiFactory.TitleText(rec.Title, 13.5, FontWeights.SemiBold));
                if (!string.IsNullOrEmpty(rec.Category))
                {
                    Border cb = UiFactory.Badge(rec.Category, "CyanBrush");
                    cb.Margin = new Thickness(8, 0, 0, 0);
                    topLine.Children.Add(cb);
                }
                if (!string.IsNullOrEmpty(rec.Impact))
                {
                    Border ib = UiFactory.Badge(rec.Impact, "AmberBrush");
                    ib.Margin = new Thickness(6, 0, 0, 0);
                    topLine.Children.Add(ib);
                }
                left.Children.Add(topLine);
                TextBlock reason = UiFactory.MutedText(rec.ReasonForSetup ?? "", 12);
                reason.Margin = new Thickness(0, 4, 0, 0);
                left.Children.Add(reason);
                row.Children.Add(left);

                _recsPanel.Children.Add(UiFactory.SubCard(row));
            }
        }
    }

    // =========================================================================
    // 3. TWEAKS VIEW (OTIMIZAÇÕES WINDOWS)
    // =========================================================================
    public class TweaksView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private TextBox _searchBox;
        private WrapPanel _catPanel;
        private StackPanel _statusFiltersBar;
        private StackPanel _listPanel;
        private TextBlock _counterText;
        private string _selectedCategory = "Recomendadas";
        private string _statusFilter = "all";

        public string ViewId { get { return "tweaks"; } }
        public string Title { get { return "Otimizações do Windows"; } }
        public string Subtitle { get { return "Ajustes seguros de alta performance (MPO, PCIe ASPM, Turbo Boost, MMCSS, Nagle) com backup automático"; } }
        public UIElement RootElement { get { return _root; } }

        public TweaksView(MainWindow win)
        {
            _win = win;
            BuildUi();
            _win.DataRefreshed += Render;
        }

        private void BuildUi()
        {
            StackPanel top = new StackPanel();
            DockPanel bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            StackPanel rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button smartBtn = UiFactory.ActionButton("Aplicar Smart Boost", delegate
            {
                _win.RunAction("Aplicando Smart Boost...", delegate { return TweakEngine.ApplySmartBoost(Program.GetOrScanHardware(false)); }, delegate { _win.RefreshOverviewAsync(true); });
            }, "primary");
            smartBtn.Margin = new Thickness(8, 0, 0, 0);
            Button revBtn = UiFactory.ActionButton("Reverter Tudo", delegate
            {
                if (MessageBox.Show("Reverter todas as otimizações aplicadas?", "Confirmar", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    _win.RunAction("Revertendo...", delegate { return TweakEngine.RevertAllTweaks(Program.GetOrScanHardware(false)); }, delegate { _win.RefreshOverviewAsync(true); });
                }
            }, "danger");
            revBtn.Margin = new Thickness(8, 0, 0, 0);
            rightBtns.Children.Add(smartBtn);
            rightBtns.Children.Add(revBtn);
            DockPanel.SetDock(rightBtns, Dock.Right);
            bar.Children.Add(rightBtns);

            bar.Children.Add(UiFactory.SearchBox("Buscar otimização (ex: MPO, PCIe, Nagle, CPU, Widgets)...", out _searchBox, delegate { RenderList(); }));
            top.Children.Add(bar);

            _catPanel = new WrapPanel();
            top.Children.Add(_catPanel);
            DockPanel subBar = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            _statusFiltersBar = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(_statusFiltersBar, Dock.Right);
            subBar.Children.Add(_statusFiltersBar);
            _counterText = UiFactory.MutedText("", 12);
            _counterText.VerticalAlignment = VerticalAlignment.Center;
            subBar.Children.Add(_counterText);
            top.Children.Add(subBar);
            _root.Children.Add(UiFactory.Card(top));

            _listPanel = new StackPanel();
            _root.Children.Add(_listPanel);
        }

        private void RebuildStatusFilters()
        {
            if (_statusFiltersBar == null) return;
            _statusFiltersBar.Children.Clear();
            _statusFiltersBar.Children.Add(MakeStatusBtn("Todos", "all"));
            _statusFiltersBar.Children.Add(MakeStatusBtn("Pendentes", "pending"));
            _statusFiltersBar.Children.Add(MakeStatusBtn("Aplicados", "applied"));
        }

        private Button MakeStatusBtn(string label, string key)
        {
            Button b = UiFactory.ActionButton(label, delegate { _statusFilter = key; RenderList(); }, _statusFilter == key ? "primary" : "secondary", 11);
            b.Padding = new Thickness(9, 4, 9, 4);
            b.Margin = new Thickness(5, 0, 0, 0);
            return b;
        }

        public void OnActivated(bool forceRefresh)
        {
            if (forceRefresh) _win.RefreshOverviewAsync(true);
            else Render();
        }

        private void Render()
        {
            List<TweakItem> tweaks = _win.CurrentTweaks;
            if (tweaks == null) return;

            _catPanel.Children.Clear();
            List<string> cats = new List<string> { "Recomendadas", "Todas" };
            foreach (TweakItem t in tweaks)
            {
                if (!string.IsNullOrEmpty(t.Category) && !cats.Contains(t.Category)) cats.Add(t.Category);
            }
            foreach (string c in cats)
            {
                string cat = c;
                bool active = string.Equals(cat, _selectedCategory, StringComparison.OrdinalIgnoreCase);
                Button b = UiFactory.ActionButton(cat, delegate { _selectedCategory = cat; Render(); }, active ? "primary" : "secondary", 11.5);
                b.Padding = new Thickness(10, 5, 10, 5);
                b.Margin = new Thickness(0, 0, 6, 6);
                _catPanel.Children.Add(b);
            }
            RenderList();
        }

        private void RenderList()
        {
            RebuildStatusFilters();
            _listPanel.Children.Clear();
            List<TweakItem> tweaks = _win.CurrentTweaks;
            if (tweaks == null) return;
            string q = (_searchBox.Text ?? "").Trim().ToLowerInvariant();

            int totalApplied = tweaks.Count(x => x.IsApplied);
            if (_counterText != null)
                _counterText.Text = string.Format("Progresso: {0} de {1} otimizações aplicadas  •  Filtro status: {2}", totalApplied, tweaks.Count, _statusFilter == "pending" ? "Pendentes" : (_statusFilter == "applied" ? "Aplicados" : "Todos"));

            int shown = 0;
            foreach (TweakItem t in tweaks)
            {
                if (_statusFilter == "pending" && t.IsApplied) continue;
                if (_statusFilter == "applied" && !t.IsApplied) continue;
                if (_selectedCategory == "Recomendadas" && !t.RecommendedForSetup) continue;
                else if (_selectedCategory != "Todas" && _selectedCategory != "Recomendadas" && !string.Equals(t.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase)) continue;

                if (!string.IsNullOrEmpty(q))
                {
                    string hay = ((t.Name ?? "") + " " + (t.Description ?? "") + " " + (t.Category ?? "") + " " + (t.TechnicalDetails ?? "")).ToLowerInvariant();
                    if (!hay.Contains(q)) continue;
                }

                shown++;
                TweakItem item = t;
                DockPanel row = new DockPanel();

                StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
                if (!string.IsNullOrEmpty(item.CurrentValueText))
                {
                    Border cv = UiFactory.Badge(item.CurrentValueText, item.IsApplied ? "EmeraldBrush" : "TextMuted");
                    cv.Margin = new Thickness(0, 0, 10, 0);
                    right.Children.Add(cv);
                }
                CheckBox toggle = UiFactory.ToggleSwitch(item.IsApplied, delegate(bool newVal)
                {
                    _win.RunAction((newVal ? "Aplicando " : "Revertendo ") + item.Name + "...", delegate
                    {
                        return TweakEngine.ApplyTweak(item.Id, newVal, Program.GetOrScanHardware(false));
                    }, delegate { _win.RefreshOverviewAsync(true); });
                });
                right.Children.Add(toggle);
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);

                StackPanel left = new StackPanel();
                WrapPanel titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(UiFactory.TitleText(item.Name, 13.8, FontWeights.SemiBold));
                if (!string.IsNullOrEmpty(item.Category))
                {
                    Border b = UiFactory.Badge(item.Category, "CyanBrush");
                    b.Margin = new Thickness(8, 0, 0, 0);
                    titleRow.Children.Add(b);
                }
                if (!string.IsNullOrEmpty(item.ImpactTag))
                {
                    Border b = UiFactory.Badge(item.ImpactTag, "AmberBrush");
                    b.Margin = new Thickness(6, 0, 0, 0);
                    titleRow.Children.Add(b);
                }
                if (item.RecommendedForSetup)
                {
                    Border b = UiFactory.Badge("RECOMENDADO", "EmeraldBrush");
                    b.Margin = new Thickness(6, 0, 0, 0);
                    titleRow.Children.Add(b);
                }
                left.Children.Add(titleRow);

                TextBlock desc = UiFactory.MutedText(item.Description ?? "", 12);
                desc.Margin = new Thickness(0, 4, 0, 0);
                left.Children.Add(desc);

                if (!string.IsNullOrEmpty(item.TechnicalDetails))
                {
                    TextBlock tech = UiFactory.DimText("Detalhe técnico: " + item.TechnicalDetails, 11);
                    tech.Margin = new Thickness(0, 3, 0, 0);
                    left.Children.Add(tech);
                }
                row.Children.Add(left);

                _listPanel.Children.Add(UiFactory.Card(row, new Thickness(14), new Thickness(0, 0, 8, 0)));
            }

            if (shown == 0)
            {
                _listPanel.Children.Add(UiFactory.Card(UiFactory.MutedText("Nenhuma otimização encontrada para este filtro.")));
            }
        }
    }
}
