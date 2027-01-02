using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VeloxOptimizer.UI
{
    // =========================================================================
    // 4. SERVICES VIEW (SERVIÇOS & MEMÓRIA)
    // =========================================================================
    public class ServicesView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private ServicesStatusResponse _data;
        private TextBlock _summaryText;
        private StackPanel _extrasPanel;
        private TextBox _searchBox;
        private StackPanel _svcFilterBar;
        private StackPanel _listPanel;
        private CheckBox _groupSvchostCb;
        private string _svcFilter = "all";

        public string ViewId { get { return "services"; } }
        public string Title { get { return "Serviços & Memória"; } }
        public string Subtitle { get { return "Perfis de serviços Windows, agrupamento Svchost e redução de processos em segundo plano"; } }
        public UIElement RootElement { get { return _root; } }

        public ServicesView(MainWindow win)
        {
            _win = win;
            BuildUi();
        }

        private void BuildUi()
        {
            StackPanel top = new StackPanel();
            _summaryText = UiFactory.TitleText("Carregando serviços do Windows...", 14, FontWeights.SemiBold);
            top.Children.Add(_summaryText);

            WrapPanel profRow = new WrapPanel { Margin = new Thickness(0, 12, 0, 10) };
            profRow.Children.Add(MakeProfileBtn("Perfil Básico (Seguro)", "basico", "secondary"));
            profRow.Children.Add(MakeProfileBtn("Perfil Recomendado (Gaming)", "recomendado", "primary"));
            profRow.Children.Add(MakeProfileBtn("Perfil Competitivo (Máximo)", "competitivo", "warning"));
            profRow.Children.Add(MakeProfileBtn("Restaurar Padrão", "restaurar", "danger"));
            Button trimBtn = UiFactory.ActionButton("Limpar Working Set (RAM)", delegate
            {
                _win.RunAction("Liberando memória de processos...", delegate { return ServicesEngine.TrimProcessesNow(Program.GetOrScanHardware(false)); }, delegate { Load(); });
            }, "secondary");
            trimBtn.Margin = new Thickness(0, 0, 8, 6);
            profRow.Children.Add(trimBtn);
            top.Children.Add(profRow);

            _extrasPanel = new StackPanel();
            top.Children.Add(_extrasPanel);
            _root.Children.Add(UiFactory.Card(top));

            StackPanel listWrap = new StackPanel();
            DockPanel bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            _svcFilterBar = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(_svcFilterBar, Dock.Right);
            bar.Children.Add(_svcFilterBar);
            bar.Children.Add(UiFactory.SearchBox("Filtrar serviços (ex: DiagTrack, Spooler, SysMain)...", out _searchBox, delegate { RenderServices(); }));
            listWrap.Children.Add(bar);

            _listPanel = new StackPanel();
            listWrap.Children.Add(_listPanel);
            _root.Children.Add(UiFactory.Card(listWrap));
        }

        private void RebuildSvcFilterBar()
        {
            if (_svcFilterBar == null) return;
            _svcFilterBar.Children.Clear();
            _svcFilterBar.Children.Add(MakeSvcFilterBtn("Todos", "all"));
            _svcFilterBar.Children.Add(MakeSvcFilterBtn("Rodando", "running"));
            _svcFilterBar.Children.Add(MakeSvcFilterBtn("Pendentes", "pending"));
            Button refBtn = UiFactory.ActionButton("Atualizar", delegate { Load(); }, "secondary", 11.5);
            refBtn.Margin = new Thickness(6, 0, 0, 0);
            _svcFilterBar.Children.Add(refBtn);
        }

        private Button MakeSvcFilterBtn(string label, string key)
        {
            Button b = UiFactory.ActionButton(label, delegate { _svcFilter = key; RenderServices(); }, _svcFilter == key ? "primary" : "secondary", 11);
            b.Padding = new Thickness(9, 5, 9, 5);
            b.Margin = new Thickness(5, 0, 0, 0);
            return b;
        }

        private Button MakeProfileBtn(string label, string profileId, string variant)
        {
            Button b = UiFactory.ActionButton(label, delegate
            {
                bool grp = _groupSvchostCb != null && _groupSvchostCb.IsChecked == true;
                _win.RunAction("Aplicando perfil de serviços...", delegate
                {
                    return ServicesEngine.ApplyProfile(profileId, Program.GetOrScanHardware(false), grp);
                }, delegate { Load(); });
            }, variant);
            b.Margin = new Thickness(0, 0, 8, 6);
            return b;
        }

        public void OnActivated(bool forceRefresh)
        {
            if (_data == null || forceRefresh) Load();
        }

        private void Load()
        {
            _win.RunBackground("Lendo serviços do Windows...", delegate { return ServicesEngine.GetStatus(Program.GetOrScanHardware(false)); }, delegate(ServicesStatusResponse st)
            {
                _data = st;
                RenderAll();
            });
        }

        private void RenderAll()
        {
            if (_data == null) return;
            _summaryText.Text = string.Format("Processos: {0} ({1} svchost)  •  Serviços Otimizados: {2}/{3}  •  {4}",
                _data.TotalProcesses, _data.SvchostProcesses, _data.OptimizedServicesCount, _data.TotalManagedServices, _data.ProcessHealthLabel ?? "");

            _extrasPanel.Children.Clear();
            AddExtraRow("Agrupar Svchost (SvcHostSplitThresholdInKB)", "Reduz a quantidade de processos svchost.exe separados (requer reinício).", _data.SvchostGrouped, out _groupSvchostCb, delegate(bool v)
            {
                _win.RunAction("Configurando Svchost...", delegate { return ServicesEngine.SetSvchostGrouping(v, Program.GetOrScanHardware(false)); }, delegate { Load(); });
            });
            CheckBox dummy;
            AddExtraRow("Desativar Apps em Segundo Plano", "Impede aplicativos UWP de rodar escondidos consumindo CPU/RAM.", _data.BackgroundAppsDisabled, out dummy, delegate(bool v)
            {
                _win.RunAction("Aplicando...", delegate { return ServicesEngine.SetBackgroundAppsDisabled(v); }, delegate { Load(); });
            });
            AddExtraRow("Desativar Pré-carregamento do Edge/WebView2", "Impede o Microsoft Edge de abrir processos ocultos no boot.", _data.EdgeBackgroundDisabled, out dummy, delegate(bool v)
            {
                _win.RunAction("Aplicando...", delegate { return ServicesEngine.SetEdgeBackgroundDisabled(v); }, delegate { Load(); });
            });
            AddExtraRow("Desativar Tarefas Agendadas de Telemetria", "Desabilita tarefas do Agendador de Telemetria/CEIP do Windows.", _data.TelemetryTasksDisabled, out dummy, delegate(bool v)
            {
                _win.RunAction("Aplicando...", delegate { return ServicesEngine.SetTelemetryTasksDisabled(v); }, delegate { Load(); });
            });

            RenderServices();
        }

        private void AddExtraRow(string title, string desc, bool val, out CheckBox cbRef, Action<bool> onToggle)
        {
            DockPanel dp = new DockPanel();
            cbRef = UiFactory.ToggleSwitch(val, onToggle);
            DockPanel.SetDock(cbRef, Dock.Right);
            dp.Children.Add(cbRef);
            StackPanel left = new StackPanel();
            left.Children.Add(UiFactory.TitleText(title, 13));
            left.Children.Add(UiFactory.MutedText(desc, 11.5));
            dp.Children.Add(left);
            _extrasPanel.Children.Add(UiFactory.SubCard(dp, new Thickness(10)));
        }

        private void RenderServices()
        {
            RebuildSvcFilterBar();
            _listPanel.Children.Clear();
            if (_data == null || _data.Services == null) return;
            string q = (_searchBox.Text ?? "").Trim().ToLowerInvariant();

            foreach (ManagedServiceItem svc in _data.Services)
            {
                if (_svcFilter == "running" && !string.Equals(svc.CurrentStatus, "Running", StringComparison.OrdinalIgnoreCase)) continue;
                if (_svcFilter == "pending" && svc.IsOptimized) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    string hay = ((svc.Name ?? "") + " " + (svc.DisplayName ?? "") + " " + (svc.Description ?? "") + " " + (svc.Category ?? "")).ToLowerInvariant();
                    if (!hay.Contains(q)) continue;
                }

                ManagedServiceItem item = svc;
                DockPanel row = new DockPanel();
                StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

                Border stBadge = UiFactory.Badge(string.Format("{0} ({1})", item.StartMode ?? "?", item.CurrentStatus ?? "?"), item.IsOptimized ? "EmeraldBrush" : "AmberBrush");
                stBadge.Margin = new Thickness(0, 0, 8, 0);
                right.Children.Add(stBadge);

                right.Children.Add(MakeModeBtn("Desativar", item.Name, "disabled", item.StartMode));
                right.Children.Add(MakeModeBtn("Manual", item.Name, "manual", item.StartMode));
                right.Children.Add(MakeModeBtn("Auto", item.Name, "automatic", item.StartMode));
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);

                StackPanel left = new StackPanel();
                WrapPanel head = new WrapPanel();
                head.Children.Add(UiFactory.TitleText(string.Format("{0}  ({1})", item.DisplayName, item.Name), 13));
                if (!string.IsNullOrEmpty(item.Tier))
                {
                    Border tb = UiFactory.Badge(item.Tier, "CyanBrush");
                    tb.Margin = new Thickness(8, 0, 0, 0);
                    head.Children.Add(tb);
                }
                left.Children.Add(head);
                left.Children.Add(UiFactory.MutedText(item.Description ?? "", 11.5));
                if (!string.IsNullOrEmpty(item.WarningNote))
                    left.Children.Add(UiFactory.DimText("Aviso: " + item.WarningNote, 11));
                row.Children.Add(left);

                _listPanel.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
            }
        }

        private Button MakeModeBtn(string label, string svcName, string mode, string currentMode)
        {
            bool isCur = string.Equals(currentMode, mode, StringComparison.OrdinalIgnoreCase);
            Button b = UiFactory.ActionButton(label, delegate
            {
                _win.RunAction("Alterando serviço " + svcName + "...", delegate { return ServicesEngine.SetServiceMode(svcName, mode); }, delegate { Load(); });
            }, isCur ? "primary" : "secondary", 11);
            b.Padding = new Thickness(8, 4, 8, 4);
            b.Margin = new Thickness(4, 0, 0, 0);
            return b;
        }
    }

    // =========================================================================
    // 5. INPUT LAG VIEW (MOUSE, TECLADO & LATÊNCIA)
    // =========================================================================
    public class InputLagView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private InputStatusResponse _data;
        private TextBlock _timerInfo;
        private Button _timerBtn;
        private Button _packBtn;
        private StackPanel _tweaksPanel;
        private StackPanel _msiPanel;
        private TextBlock _jitterInfo;

        // Polling rate tester state (rolling 300ms window prevents false multi-kHz spikes)
        private readonly Stopwatch _pollWatch = Stopwatch.StartNew();
        private readonly Queue<double> _pollTimestampsMs = new Queue<double>();
        private int _peakHz = 0;
        private TextBlock _pollLiveText;
        private TextBlock _pollPeakText;

        public string ViewId { get { return "inputlag"; } }
        public string Title { get { return "Mouse, Teclado & Input Lag"; } }
        public string Subtitle { get { return "Timer Resolution 0.5 ms, Raw Input 1:1, USB Suspend OFF e Medidor Nativo de Polling Rate"; } }
        public UIElement RootElement { get { return _root; } }

        public InputLagView(MainWindow win)
        {
            _win = win;
            BuildUi();
        }

        private void BuildUi()
        {
            // Timer Resolution + 1-click pack
            DockPanel top = new DockPanel();
            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _timerBtn = UiFactory.ActionButton("Ativar Timer 0.5 ms", delegate
            {
                bool target = !(_data != null && _data.Timer != null && _data.Timer.BoostActive);
                _win.RunAction("Configurando Timer Resolution...", delegate { return InputLatencyEngine.SetTimerBoost(target); }, delegate { Load(); });
            }, "primary");
            _timerBtn.Margin = new Thickness(0, 0, 8, 0);
            _packBtn = UiFactory.ActionButton("Aplicar Pack Zero Input Lag", delegate
            {
                _win.RunAction("Aplicando Pack Zero Input Lag...", delegate { return InputLatencyEngine.ApplyZeroInputLagPack(Program.GetOrScanHardware(false)); }, delegate { Load(); });
            }, "secondary");
            _packBtn.Margin = new Thickness(0, 0, 8, 0);
            Button jitterBtn = UiFactory.ActionButton("Testar Jitter Timer", delegate { RunTimerJitterTest(); }, "secondary");
            jitterBtn.Margin = new Thickness(0, 0, 8, 0);
            Button reflexBtn = UiFactory.ActionButton("Teste de Reflexo (ms)", delegate { OpenReactionTimeTest(); }, "secondary");
            btns.Children.Add(_timerBtn);
            btns.Children.Add(_packBtn);
            btns.Children.Add(jitterBtn);
            btns.Children.Add(reflexBtn);
            DockPanel.SetDock(btns, Dock.Right);
            top.Children.Add(btns);

            StackPanel left = new StackPanel();
            left.Children.Add(UiFactory.TitleText("Windows Timer Resolution (NtSetTimerResolution)", 15, FontWeights.SemiBold));
            _timerInfo = UiFactory.MutedText("Carregando status do timer...", 12.5);
            _timerInfo.Margin = new Thickness(0, 4, 0, 0);
            _jitterInfo = UiFactory.MonoText("", 11.5, "CyanBrush");
            _jitterInfo.Margin = new Thickness(0, 4, 0, 0);
            left.Children.Add(_timerInfo);
            left.Children.Add(_jitterInfo);
            top.Children.Add(left);
            _root.Children.Add(UiFactory.Card(top));

            // Native Polling Rate Tester
            StackPanel pollCard = new StackPanel();
            DockPanel pollHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            Button resetPeak = UiFactory.ActionButton("Zerar Pico", delegate { _peakHz = 0; _pollTimestampsMs.Clear(); _pollLiveText.Text = "0 Hz"; _pollPeakText.Text = "Pico: 0 Hz"; }, "secondary", 11.5);
            DockPanel.SetDock(resetPeak, Dock.Right);
            pollHead.Children.Add(resetPeak);
            pollHead.Children.Add(UiFactory.TitleText("Medidor Nativo de Polling Rate do Mouse (Hz)", 14.5, FontWeights.SemiBold));
            pollCard.Children.Add(pollHead);

            Border pad = new Border
            {
                Height = 110,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Cross
            };
            pad.SetResourceReference(Border.BackgroundProperty, "BgInput");
            pad.SetResourceReference(Border.BorderBrushProperty, "BorderAccent");

            StackPanel padInner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _pollLiveText = new TextBlock { Text = "Mova o mouse em círculos aqui", FontSize = 22, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
            _pollLiveText.SetResourceReference(TextBlock.ForegroundProperty, "CyanBrush");
            _pollPeakText = UiFactory.MutedText("Pico: 0 Hz  •  Testa taxa real de atualização do mouse (125 / 500 / 1000 / 4000 / 8000 Hz)", 11.5);
            _pollPeakText.HorizontalAlignment = HorizontalAlignment.Center;
            padInner.Children.Add(_pollLiveText);
            padInner.Children.Add(_pollPeakText);
            pad.Child = padInner;

            pad.MouseMove += delegate
            {
                double nowMs = _pollWatch.Elapsed.TotalMilliseconds;
                _pollTimestampsMs.Enqueue(nowMs);
                while (_pollTimestampsMs.Count > 0 && (nowMs - _pollTimestampsMs.Peek()) > 350.0)
                    _pollTimestampsMs.Dequeue();

                if (_pollTimestampsMs.Count >= 12)
                {
                    double spanMs = nowMs - _pollTimestampsMs.Peek();
                    if (spanMs >= 120.0)
                    {
                        int hz = (int)Math.Round((_pollTimestampsMs.Count - 1) * 1000.0 / spanMs);
                        if (hz > _peakHz && hz <= 8200) _peakHz = hz;
                        double avgMs = 1000.0 / Math.Max(1, hz);
                        _pollLiveText.Text = string.Format("{0} Hz  ({1:0.00} ms)", hz, avgMs);
                        _pollPeakText.Text = string.Format("Pico estável registrado: {0} Hz", _peakHz);
                    }
                }
            };
            pollCard.Children.Add(pad);
            _root.Children.Add(UiFactory.Card(pollCard));

            // Tweaks list
            _tweaksPanel = new StackPanel();
            _root.Children.Add(_tweaksPanel);

            // PCI MSI Mode Manager (moved here for ultra-low DPC / GPU / USB / NIC latency!)
            StackPanel msiCard = new StackPanel();
            DockPanel msiHead = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            StackPanel msiBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button allMsiBtn = UiFactory.ActionButton("Ativar MSI em Todos (1-Clique)", delegate
            {
                _win.RunAction("Ativando MSI Mode em GPU, USB e Rede...", delegate
                {
                    List<PciMsiDeviceItem> devs = DriverEngine.ScanPciMsiDevices();
                    int cnt = 0;
                    if (devs != null)
                    {
                        foreach (PciMsiDeviceItem d in devs)
                        {
                            if (!d.MsiSupported)
                            {
                                ActionResult r = DriverEngine.SetPciMsiDevice(d.PnpDeviceId, true, d.Priority);
                                if (r.Success) cnt++;
                            }
                        }
                    }
                    return ActionResult.Ok(cnt > 0 ? (cnt + " dispositivo(s) PCI atualizados para MSI Mode (reinicie o PC)!") : "Todos os dispositivos compatíveis já estão em MSI Mode!");
                }, delegate { LoadMsiDevices(); });
            }, "success", 11.5);
            allMsiBtn.Margin = new Thickness(0, 0, 8, 0);
            Button loadMsiBtn = UiFactory.ActionButton("Escanear Dispositivos", delegate { LoadMsiDevices(); }, "primary", 11.5);
            msiBtns.Children.Add(allMsiBtn);
            msiBtns.Children.Add(loadMsiBtn);
            DockPanel.SetDock(msiBtns, Dock.Right);
            msiHead.Children.Add(msiBtns);
            StackPanel msiTitle = new StackPanel();
            msiTitle.Children.Add(UiFactory.TitleText("PCI MSI Mode Manager (Interrupções GPU / USB / Rede)", 14.5, FontWeights.SemiBold));
            msiTitle.Children.Add(UiFactory.MutedText("Ativar MSI Mode em GPU, controladores USB e placa de rede reduz latência DPC e micro-stuttering (requer reinício).", 11.5));
            msiHead.Children.Add(msiTitle);
            msiCard.Children.Add(msiHead);
            _msiPanel = new StackPanel();
            _msiPanel.Children.Add(UiFactory.DimText("Clique em 'Escanear Dispositivos' para visualizar e ajustar GPU, USB e placa de rede.", 11.5));
            msiCard.Children.Add(_msiPanel);
            _root.Children.Add(UiFactory.Card(msiCard));
        }

        private void OpenReactionTimeTest()
        {
            Window w = new Window
            {
                Title = "Teste de Tempo de Reação / Reflexo FPS (Nativo WPF)",
                Width = 560,
                Height = 360,
                Owner = _win,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };
            w.Resources.MergedDictionaries.Add(ThemePalette.Resources);
            w.Loaded += delegate { ThemePalette.ApplyWindowDarkTitleBar(w); };

            Border area = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1B2838")), Cursor = Cursors.Hand };
            StackPanel sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
            TextBlock mainTxt = new TextBlock { Text = "Clique para começar", FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
            TextBlock subTxt = new TextBlock { Text = "Quando a tela ficar VERDE, clique o mais rápido possível!", FontSize = 13, Foreground = Brushes.LightGray, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
            sp.Children.Add(mainTxt);
            sp.Children.Add(subTxt);
            area.Child = sp;

            int state = 0; // 0=idle, 1=waiting, 2=go
            Stopwatch sw = new Stopwatch();
            Random rng = new Random();
            List<int> history = new List<int>();
            System.Windows.Threading.DispatcherTimer waitTimer = new System.Windows.Threading.DispatcherTimer();
            waitTimer.Tick += delegate
            {
                waitTimer.Stop();
                state = 2;
                area.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#16A34A"));
                mainTxt.Text = "CLIQUE AGORA!";
                subTxt.Text = "";
                sw.Restart();
            };

            area.MouseLeftButtonDown += delegate
            {
                if (state == 0)
                {
                    state = 1;
                    area.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B91C1C"));
                    mainTxt.Text = "Aguarde ficar VERDE...";
                    subTxt.Text = "Não clique antes da hora!";
                    waitTimer.Interval = TimeSpan.FromMilliseconds(rng.Next(1400, 3800));
                    waitTimer.Start();
                }
                else if (state == 1)
                {
                    waitTimer.Stop();
                    state = 0;
                    area.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D97706"));
                    mainTxt.Text = "Muito cedo!";
                    subTxt.Text = "Clique para tentar novamente.";
                }
                else if (state == 2)
                {
                    sw.Stop();
                    int ms = (int)Math.Round(sw.Elapsed.TotalMilliseconds);
                    history.Add(ms);
                    double avg = 0; foreach (int v in history) avg += v; avg /= history.Count;
                    state = 0;
                    area.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1B2838"));
                    mainTxt.Text = ms + " ms";
                    subTxt.Text = string.Format("Média ({0} tentativas): {1:0} ms  •  Clique para testar novamente", history.Count, avg);
                }
            };

            w.Closed += delegate { waitTimer.Stop(); };
            w.Content = area;
            w.ShowDialog();
        }

        private void RunTimerJitterTest()
        {
            _win.RunBackground("Medindo precisão real do Timer Windows (120 amostras)...", delegate
            {
                double sum = 0, min = 999, max = 0;
                Stopwatch sw = new Stopwatch();
                for (int i = 0; i < 120; i++)
                {
                    sw.Restart();
                    Thread.Sleep(1);
                    sw.Stop();
                    double ms = sw.Elapsed.TotalMilliseconds;
                    sum += ms;
                    if (ms < min) min = ms;
                    if (ms > max) max = ms;
                }
                return string.Format("Resultado Sleep(1): Médio = {0:0.00} ms  |  Mín = {1:0.00} ms  |  Pico = {2:0.00} ms  |  Status: {3}",
                    sum / 120.0, min, max, (sum / 120.0) <= 2.2 ? "EXCELENTE (Baixa Latência)" : "PADRÃO (Ative 0.5 ms para melhorar)");
            }, delegate(string res)
            {
                _jitterInfo.Text = res;
                _win.ShowToast("Teste de precisão do Timer concluído!", true);
            });
        }

        private void LoadMsiDevices()
        {
            _win.RunBackground("Escaneando dispositivos PCI MSI...", delegate { return DriverEngine.ScanPciMsiDevices(); }, delegate(List<PciMsiDeviceItem> devs)
            {
                _msiPanel.Children.Clear();
                if (devs == null || devs.Count == 0)
                {
                    _msiPanel.Children.Add(UiFactory.MutedText("Nenhum dispositivo PCI compatível encontrado."));
                    return;
                }
                foreach (PciMsiDeviceItem d in devs)
                {
                    PciMsiDeviceItem item = d;
                    DockPanel row = new DockPanel();
                    StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    ComboBox prioCb = new ComboBox { Width = 115, Margin = new Thickness(0, 0, 10, 0) };
                    prioCb.Items.Add("Indefinida");
                    prioCb.Items.Add("Baixa");
                    prioCb.Items.Add("Normal");
                    prioCb.Items.Add("Alta");
                    prioCb.SelectedIndex = Math.Max(0, Math.Min(3, item.Priority));
                    bool initDone = false;
                    prioCb.SelectionChanged += delegate
                    {
                        if (!initDone) return;
                        int p = prioCb.SelectedIndex;
                        _win.RunAction("Atualizando prioridade MSI...", delegate { return DriverEngine.SetPciMsiDevice(item.PnpDeviceId, item.MsiSupported, p); });
                    };
                    initDone = true;

                    CheckBox cb = UiFactory.ToggleSwitch(item.MsiSupported, delegate(bool v)
                    {
                        item.MsiSupported = v;
                        _win.RunAction("Alterando MSI Mode...", delegate { return DriverEngine.SetPciMsiDevice(item.PnpDeviceId, v, prioCb.SelectedIndex); });
                    });
                    right.Children.Add(prioCb);
                    right.Children.Add(cb);
                    DockPanel.SetDock(right, Dock.Right);
                    row.Children.Add(right);

                    StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                    l.Children.Add(UiFactory.TitleText(string.Format("{0}  [{1}]", item.DeviceName, item.Category), 13));
                    l.Children.Add(UiFactory.DimText(item.PnpDeviceId ?? "", 10.5));
                    row.Children.Add(l);
                    _msiPanel.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                }
            });
        }

        public void OnActivated(bool forceRefresh)
        {
            if (_data == null || forceRefresh) Load();
        }

        private void Load()
        {
            _win.RunBackground("Verificando ajustes de Input Lag...", delegate { return InputLatencyEngine.GetInputStatus(Program.GetOrScanHardware(false)); }, delegate(InputStatusResponse st)
            {
                _data = st;
                Render();
            });
        }

        private void Render()
        {
            if (_data == null) return;
            if (_data.Timer != null)
            {
                _timerInfo.Text = string.Format("Atual: {0:0.00} ms  •  Mínimo suportado: {1:0.00} ms  •  Boost 0.5 ms: {2}  •  Aplicados: {3}/{4}",
                    _data.Timer.CurrentMs, _data.Timer.MinMs, _data.Timer.BoostActive ? "ATIVO" : "DESLIGADO", _data.AppliedCount, _data.TotalCount);
                _timerBtn.Content = _data.Timer.BoostActive ? "Restaurar Timer Padrão" : "Ativar Timer 0.5 ms";
                UiFactory.SetButtonVariant(_timerBtn, _data.Timer.BoostActive ? "secondary" : "primary");
            }
            if (_packBtn != null)
            {
                bool allApplied = _data.TotalCount > 0 && _data.AppliedCount >= _data.TotalCount;
                _packBtn.Content = allApplied ? string.Format("Pack Zero Lag ({0}/{1} OK)", _data.AppliedCount, _data.TotalCount) : "Aplicar Pack Zero Input Lag";
                UiFactory.SetButtonVariant(_packBtn, allApplied ? "secondary" : "primary");
            }

            _tweaksPanel.Children.Clear();
            if (_data.Tweaks == null) return;
            foreach (TweakItem t in _data.Tweaks)
            {
                TweakItem item = t;
                DockPanel row = new DockPanel();
                CheckBox cb = UiFactory.ToggleSwitch(item.IsApplied, delegate(bool v)
                {
                    _win.RunAction((v ? "Aplicando " : "Revertendo ") + item.Name + "...", delegate { return InputLatencyEngine.ApplyInputTweak(item.Id, v); }, delegate { Load(); });
                });
                DockPanel.SetDock(cb, Dock.Right);
                row.Children.Add(cb);

                StackPanel left = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                left.Children.Add(UiFactory.TitleText(item.Name, 13.5));
                left.Children.Add(UiFactory.MutedText(item.Description ?? "", 12));
                if (!string.IsNullOrEmpty(item.TechnicalDetails))
                    left.Children.Add(UiFactory.DimText(item.TechnicalDetails, 11));
                row.Children.Add(left);
                _tweaksPanel.Children.Add(UiFactory.Card(row, new Thickness(14), new Thickness(0, 0, 8, 0)));
            }
        }
    }

    // =========================================================================
    // 6. DISPLAY VIEW (MONITOR & VÍDEO)
    // =========================================================================
    public class DisplayView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private DisplayStatusResponse _data;
        private StackPanel _monitorsPanel;
        private StackPanel _colorPanel;
        private StackPanel _tweaksPanel;

        public string ViewId { get { return "display"; } }
        public string Title { get { return "Monitor & Vídeo"; } }
        public string Subtitle { get { return "Resolução/Hz máximo, NVIDIA Digital Vibrance, Gamma LUT, Trava de Cor e Testes Visuais Nativos"; } }
        public UIElement RootElement { get { return _root; } }

        public DisplayView(MainWindow win)
        {
            _win = win;
            BuildUi();
        }

        private void BuildUi()
        {
            // Quick native visual tests bar
            DockPanel testBar = new DockPanel();
            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal };
            Button ufoBtn = UiFactory.ActionButton("Teste Fluidez / Hz (Tipo TestUFO)", delegate { OpenSmoothMotionTest(); }, "primary");
            ufoBtn.Margin = new Thickness(0, 0, 8, 0);
            Button pxBtn = UiFactory.ActionButton("Teste Dead Pixel (Tela Cheia)", delegate { OpenDeadPixelTest(); }, "secondary");
            pxBtn.Margin = new Thickness(0, 0, 8, 0);
            Button gfxBtn = UiFactory.ActionButton("Config Gráficos Win", delegate { try { Process.Start(new ProcessStartInfo("ms-settings:display-advancedgraphics") { UseShellExecute = true }); } catch { } }, "secondary");
            gfxBtn.Margin = new Thickness(0, 0, 8, 0);
            Button refBtn = UiFactory.ActionButton("Atualizar", delegate { Load(); }, "secondary");
            btns.Children.Add(ufoBtn);
            btns.Children.Add(pxBtn);
            btns.Children.Add(gfxBtn);
            btns.Children.Add(refBtn);
            DockPanel.SetDock(btns, Dock.Right);
            testBar.Children.Add(btns);
            testBar.Children.Add(UiFactory.TitleText("Monitores Conectados & Testes Nativos", 15, FontWeights.SemiBold));
            _root.Children.Add(UiFactory.Card(testBar));

            _monitorsPanel = new StackPanel();
            _root.Children.Add(_monitorsPanel);

            _colorPanel = new StackPanel();
            _root.Children.Add(UiFactory.Card(_colorPanel));

            _tweaksPanel = new StackPanel();
            _root.Children.Add(_tweaksPanel);
        }

        public void OnActivated(bool forceRefresh)
        {
            if (_data == null || forceRefresh) Load();
        }

        private void Load()
        {
            _win.RunBackground("Lendo monitores e cores...", delegate { return DisplayEngine.GetStatus(Program.GetOrScanHardware(false)); }, delegate(DisplayStatusResponse st)
            {
                _data = st;
                Render();
            });
        }

        private void Render()
        {
            if (_data == null) return;

            // Monitors
            _monitorsPanel.Children.Clear();
            if (_data.Monitors != null)
            {
                foreach (MonitorInfo m in _data.Monitors)
                {
                    MonitorInfo mon = m;
                    StackPanel card = new StackPanel();
                    DockPanel top = new DockPanel();
                    Button maxBtn = UiFactory.ActionButton(string.Format("Aplicar Máx ({0}x{1} @ {2} Hz)", mon.MaxWidth, mon.MaxHeight, mon.MaxHz), delegate
                    {
                        _win.RunAction("Aplicando modo máximo...", delegate { return DisplayEngine.ApplyMaxResolutionAndHz(mon.DeviceName); }, delegate { Load(); });
                    }, (mon.IsAtMaxResolution && mon.IsAtMaxHz) ? "secondary" : "success", 12);
                    DockPanel.SetDock(maxBtn, Dock.Right);
                    top.Children.Add(maxBtn);

                    StackPanel info = new StackPanel();
                    info.Children.Add(UiFactory.TitleText(string.Format("{0} {1}", mon.FriendlyName ?? mon.DeviceName, mon.IsPrimary ? "(Principal)" : ""), 14.5));
                    info.Children.Add(UiFactory.MutedText(string.Format("Atual: {0}x{1} @ {2} Hz  •  Máximo: {3}x{4} @ {5} Hz  •  {6}",
                        mon.CurrentWidth, mon.CurrentHeight, mon.CurrentHz, mon.MaxWidth, mon.MaxHeight, mon.MaxHz, mon.AdapterName), 12));
                    top.Children.Add(info);
                    card.Children.Add(top);

                    if (mon.Modes != null && mon.Modes.Count > 0)
                    {
                        StackPanel pickRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                        ComboBox resCb = new ComboBox { Width = 175, Margin = new Thickness(0, 0, 8, 0) };
                        ComboBox hzCb = new ComboBox { Width = 100, Margin = new Thickness(0, 0, 8, 0) };

                        int selResIdx = 0;
                        for (int i = 0; i < mon.Modes.Count; i++)
                        {
                            resCb.Items.Add(mon.Modes[i].Label);
                            if (mon.Modes[i].Width == mon.CurrentWidth && mon.Modes[i].Height == mon.CurrentHeight) selResIdx = i;
                        }
                        Action fillHz = delegate
                        {
                            hzCb.Items.Clear();
                            int idx = resCb.SelectedIndex;
                            if (idx < 0 || idx >= mon.Modes.Count) return;
                            int selHz = 0;
                            List<int> rates = mon.Modes[idx].RefreshRates;
                            for (int j = 0; j < rates.Count; j++)
                            {
                                hzCb.Items.Add(rates[j] + " Hz");
                                if (rates[j] == mon.CurrentHz) selHz = j;
                            }
                            if (hzCb.Items.Count > 0) hzCb.SelectedIndex = selHz;
                        };
                        resCb.SelectionChanged += delegate { fillHz(); };
                        resCb.SelectedIndex = selResIdx;
                        fillHz();

                        Button applyMode = UiFactory.ActionButton("Aplicar Modo", delegate
                        {
                            int rIdx = resCb.SelectedIndex;
                            int hIdx = hzCb.SelectedIndex;
                            if (rIdx < 0 || hIdx < 0) return;
                            DisplayModeOption opt = mon.Modes[rIdx];
                            int hz = opt.RefreshRates[hIdx];
                            _win.RunAction("Alterando resolução...", delegate { return DisplayEngine.SetDisplayMode(mon.DeviceName, opt.Width, opt.Height, hz); }, delegate { Load(); });
                        }, "primary", 11.5);

                        pickRow.Children.Add(resCb);
                        pickRow.Children.Add(hzCb);
                        pickRow.Children.Add(applyMode);
                        card.Children.Add(pickRow);
                    }
                    _monitorsPanel.Children.Add(UiFactory.Card(card));
                }
            }

            // Color & Vibrance
            _colorPanel.Children.Clear();
            DisplayColorState c = _data.Color ?? new DisplayColorState { Gamma = 1.0, Contrast = 100, VibrancePercent = 50 };
            DockPanel colHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            StackPanel lockWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock lockLbl = UiFactory.MutedText("Trava de Cor Persistente  ", 12);
            lockLbl.VerticalAlignment = VerticalAlignment.Center;
            lockWrap.Children.Add(lockLbl);
            lockWrap.Children.Add(UiFactory.ToggleSwitch(c.ColorLockEnabled, delegate(bool v)
            {
                _win.RunAction("Atualizando trava de cor...", delegate { return DisplayEngine.SetColorLock(v); }, delegate { Load(); });
            }));
            DockPanel.SetDock(lockWrap, Dock.Right);
            colHead.Children.Add(lockWrap);
            colHead.Children.Add(UiFactory.TitleText("Cores, Gamma LUT & NVIDIA Digital Vibrance", 15, FontWeights.SemiBold));
            _colorPanel.Children.Add(colHead);

            WrapPanel presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            presets.Children.Add(MakeColorPresetBtn("Padrão (Reset)", 1.0, 0, 100, 0, 50, "padrao", true));
            presets.Children.Add(MakeColorPresetBtn("FPS Competitivo (Visibilidade)", 1.18, 6, 108, 0, 75, "fps", false));
            presets.Children.Add(MakeColorPresetBtn("Vivid / Cores Vivas", 1.08, 4, 112, 0, 85, "vivid", false));
            presets.Children.Add(MakeColorPresetBtn("Conforto Noturno", 0.95, -5, 96, 28, 48, "night", false));
            _colorPanel.Children.Add(presets);

            Slider slGamma = AddSliderRow(_colorPanel, "Gamma", 0.60, 1.80, c.Gamma <= 0 ? 1.0 : c.Gamma, "0.00");
            Slider slBright = AddSliderRow(_colorPanel, "Brilho", -40, 40, c.Brightness, "0");
            Slider slContrast = AddSliderRow(_colorPanel, "Contraste", 60, 140, c.Contrast <= 0 ? 100 : c.Contrast, "0");
            Slider slWarmth = AddSliderRow(_colorPanel, "Temperatura (Quente)", -30, 50, c.Warmth, "0");
            Slider slVib = null;
            if (c.VibranceSupported)
                slVib = AddSliderRow(_colorPanel, "NVIDIA Digital Vibrance (%)", 0, 100, c.VibrancePercent, "0");
            else
                _colorPanel.Children.Add(UiFactory.DimText("NVIDIA Digital Vibrance: disponível automaticamente em GPUs NVIDIA (NVAPI).", 11.5));

            StackPanel applyRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            Button applyCol = UiFactory.ActionButton("Aplicar Calibração", delegate
            {
                double g = Math.Round(slGamma.Value, 2);
                int br = (int)Math.Round(slBright.Value);
                int ct = (int)Math.Round(slContrast.Value);
                int wm = (int)Math.Round(slWarmth.Value);
                int vb = slVib != null ? (int)Math.Round(slVib.Value) : -1;
                _win.RunAction("Aplicando perfil de cor...", delegate { return DisplayEngine.ApplyColorProfile(g, br, ct, wm, vb, "custom", false); }, delegate { Load(); });
            }, "primary");
            applyCol.Margin = new Thickness(0, 0, 8, 0);
            Button resetCol = UiFactory.ActionButton("Resetar Cores", delegate
            {
                _win.RunAction("Restaurando cores...", delegate { return DisplayEngine.ApplyColorProfile(1.0, 0, 100, 0, 50, "padrao", true); }, delegate { Load(); });
            }, "secondary");
            applyRow.Children.Add(applyCol);
            applyRow.Children.Add(resetCol);
            _colorPanel.Children.Add(applyRow);

            // Display Tweaks
            _tweaksPanel.Children.Clear();
            if (_data.Tweaks != null)
            {
                foreach (TweakItem t in _data.Tweaks)
                {
                    TweakItem item = t;
                    DockPanel row = new DockPanel();
                    CheckBox cb = UiFactory.ToggleSwitch(item.IsApplied, delegate(bool v)
                    {
                        _win.RunAction("Aplicando ajuste de vídeo...", delegate { return DisplayEngine.ApplyDisplayTweak(item.Id, v); }, delegate { Load(); });
                    });
                    DockPanel.SetDock(cb, Dock.Right);
                    row.Children.Add(cb);
                    StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                    l.Children.Add(UiFactory.TitleText(item.Name, 13.5));
                    l.Children.Add(UiFactory.MutedText(item.Description ?? "", 12));
                    row.Children.Add(l);
                    _tweaksPanel.Children.Add(UiFactory.Card(row, new Thickness(14), new Thickness(0, 0, 8, 0)));
                }
            }
        }

        private Button MakeColorPresetBtn(string label, double g, int b, int c, int w, int v, string preset, bool reset)
        {
            Button btn = UiFactory.ActionButton(label, delegate
            {
                _win.RunAction("Aplicando preset " + label + "...", delegate { return DisplayEngine.ApplyColorProfile(g, b, c, w, v, preset, reset); }, delegate { Load(); });
            }, "secondary", 11.5);
            btn.Margin = new Thickness(0, 0, 8, 6);
            return btn;
        }

        private Slider AddSliderRow(StackPanel parent, string label, double min, double max, double val, string fmt)
        {
            Grid g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });

            TextBlock l = UiFactory.MutedText(label, 12.5);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l, 0);

            Slider sl = new Slider { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, val)), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(sl, 1);

            TextBlock v = UiFactory.MonoText(sl.Value.ToString(fmt), 12.5, "CyanBrush");
            v.HorizontalAlignment = HorizontalAlignment.Right;
            v.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(v, 2);

            sl.ValueChanged += delegate { v.Text = sl.Value.ToString(fmt); };
            g.Children.Add(l);
            g.Children.Add(sl);
            g.Children.Add(v);
            parent.Children.Add(g);
            return sl;
        }

        private void OpenDeadPixelTest()
        {
            Color[] colors = new Color[] { Colors.Black, Colors.White, Colors.Red, Colors.Lime, Colors.Blue, Colors.Cyan, Colors.Magenta, Colors.Yellow };
            int idx = 0;
            Window w = new Window
            {
                WindowStyle = WindowStyle.None,
                WindowState = WindowState.Maximized,
                Topmost = true,
                Background = new SolidColorBrush(colors[0]),
                Cursor = Cursors.Hand
            };
            TextBlock hint = new TextBlock
            {
                Text = "Clique ou pressione ESPAÇO para trocar a cor  •  ESC para sair",
                Foreground = Brushes.Gray,
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 24, 0, 0)
            };
            w.Content = hint;
            Action next = delegate
            {
                idx = (idx + 1) % colors.Length;
                w.Background = new SolidColorBrush(colors[idx]);
                hint.Visibility = Visibility.Collapsed;
            };
            w.MouseLeftButtonDown += delegate { next(); };
            w.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) w.Close();
                else if (e.Key == Key.Space || e.Key == Key.Right) next();
            };
            w.ShowDialog();
        }

        private void OpenSmoothMotionTest()
        {
            Window w = new Window
            {
                Title = "Teste de Fluidez / Refresh Rate (Nativo DirectX WPF)",
                Width = 980,
                Height = 460,
                Owner = _win,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0E1117"))
            };
            w.Loaded += delegate { ThemePalette.ApplyWindowDarkTitleBar(w); };

            Canvas cv = new Canvas { ClipToBounds = true };
            TextBlock fpsLbl = new TextBlock { Foreground = Brushes.LimeGreen, FontFamily = UiFactory.MonoFont, FontSize = 16, FontWeight = FontWeights.Bold };
            Canvas.SetLeft(fpsLbl, 16);
            Canvas.SetTop(fpsLbl, 14);
            cv.Children.Add(fpsLbl);

            Rectangle b1 = new Rectangle { Width = 68, Height = 36, RadiusX = 8, RadiusY = 8, Fill = Brushes.DeepSkyBlue };
            Rectangle b2 = new Rectangle { Width = 68, Height = 36, RadiusX = 8, RadiusY = 8, Fill = Brushes.MediumSeaGreen };
            Rectangle b3 = new Rectangle { Width = 68, Height = 36, RadiusX = 8, RadiusY = 8, Fill = Brushes.Orange };
            Canvas.SetTop(b1, 80);
            Canvas.SetTop(b2, 180);
            Canvas.SetTop(b3, 280);
            cv.Children.Add(b1);
            cv.Children.Add(b2);
            cv.Children.Add(b3);

            Stopwatch sw = Stopwatch.StartNew();
            int frames = 0;
            double lastFpsSec = 0;
            double x1 = 0, x2 = 0, x3 = 0;
            double lastT = 0;
            int tick = 0;

            EventHandler renderHandler = delegate
            {
                double now = sw.Elapsed.TotalSeconds;
                double dt = now - lastT;
                lastT = now;
                frames++;
                tick++;
                if (now - lastFpsSec >= 0.5)
                {
                    double fps = frames / (now - lastFpsSec);
                    fpsLbl.Text = string.Format("Renderização Nativa WPF DirectX: {0:0.0} FPS  (Linha 1: Full Hz | Linha 2: 1/2 Hz | Linha 3: 1/4 Hz)", fps);
                    frames = 0;
                    lastFpsSec = now;
                }
                double maxW = Math.Max(400, cv.ActualWidth);
                x1 = (x1 + dt * 520) % maxW;
                Canvas.SetLeft(b1, x1);
                if (tick % 2 == 0) { x2 = (x2 + dt * 1040) % maxW; Canvas.SetLeft(b2, x2); }
                if (tick % 4 == 0) { x3 = (x3 + dt * 2080) % maxW; Canvas.SetLeft(b3, x3); }
            };

            CompositionTarget.Rendering += renderHandler;
            w.Closed += delegate { CompositionTarget.Rendering -= renderHandler; };
            w.Content = cv;
            w.ShowDialog();
        }
    }

    // =========================================================================
    // 7. AUDIO VIEW (ÁUDIO COMPETITIVO)
    // =========================================================================
    public class AudioView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private AudioStatusResponse _data;
        private StackPanel _statusPanel;
        private WrapPanel _profilesPanel;
        private Slider _preampSlider;
        private Slider _threshSlider;
        private CheckBox _eqCb;
        private CheckBox _limCb;

        public string ViewId { get { return "audio"; } }
        public string Title { get { return "Áudio Competitivo (PUBG / FPS)"; } }
        public string Subtitle { get { return "Equalizer APO + LoudMax64, perfis Passos Pro e testador estéreo nativo 2–4 kHz"; } }
        public UIElement RootElement { get { return _root; } }

        public AudioView(MainWindow win)
        {
            _win = win;
            BuildUi();
        }

        private void BuildUi()
        {
            _statusPanel = new StackPanel();
            _root.Children.Add(UiFactory.Card(_statusPanel));

            StackPanel profWrap = new StackPanel();
            profWrap.Children.Add(UiFactory.TitleText("Perfis Instantâneos de Áudio", 15, FontWeights.SemiBold));
            profWrap.Children.Add(UiFactory.MutedText("Troca instantânea em tempo real (sem reiniciar o jogo).", 12));
            _profilesPanel = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            profWrap.Children.Add(_profilesPanel);
            _root.Children.Add(UiFactory.Card(profWrap));

            // Stereo Footsteps Native Tester
            StackPanel testWrap = new StackPanel();
            testWrap.Children.Add(UiFactory.TitleText("Testador Estéreo de Passos (2–4 kHz Nativo)", 14.5, FontWeights.SemiBold));
            testWrap.Children.Add(UiFactory.MutedText("Sintetiza passos reais em PCM estéreo para conferir direcionalidade Esquerda / Centro / Direita.", 12));
            StackPanel tBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            Button lBtn = UiFactory.ActionButton("Passos Esquerda (L)", delegate { PlayFootstepAsync("left"); }, "secondary");
            lBtn.Margin = new Thickness(0, 0, 8, 0);
            Button cBtn = UiFactory.ActionButton("Passos Centro (L+R)", delegate { PlayFootstepAsync("center"); }, "primary");
            cBtn.Margin = new Thickness(0, 0, 8, 0);
            Button rBtn = UiFactory.ActionButton("Passos Direita (R)", delegate { PlayFootstepAsync("right"); }, "secondary");
            tBtns.Children.Add(lBtn);
            tBtns.Children.Add(cBtn);
            tBtns.Children.Add(rBtn);
            testWrap.Children.Add(tBtns);
            _root.Children.Add(UiFactory.Card(testWrap));

            // Custom EQ / Limiter
            StackPanel customWrap = new StackPanel();
            customWrap.Children.Add(UiFactory.TitleText("Ajuste Personalizado (Preamp + EQ Passos + LoudMax64)", 14.5, FontWeights.SemiBold));

            StackPanel pRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 6) };
            TextBlock pLbl = UiFactory.MutedText("Pré-amplificação (dB): ", 12.5);
            pLbl.Width = 170;
            _preampSlider = new Slider { Minimum = 0, Maximum = 18, Value = 8, Width = 260, VerticalAlignment = VerticalAlignment.Center };
            TextBlock pVal = UiFactory.MonoText("+8.0 dB", 12.5, "CyanBrush");
            pVal.Margin = new Thickness(10, 0, 0, 0);
            _preampSlider.ValueChanged += delegate { pVal.Text = string.Format("+{0:0.0} dB", _preampSlider.Value); };
            pRow.Children.Add(pLbl);
            pRow.Children.Add(_preampSlider);
            pRow.Children.Add(pVal);
            customWrap.Children.Add(pRow);

            StackPanel tRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
            TextBlock tLbl = UiFactory.MutedText("Limiter Threshold: ", 12.5);
            tLbl.Width = 170;
            _threshSlider = new Slider { Minimum = 0.50, Maximum = 0.98, Value = 0.87, Width = 260, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tVal = UiFactory.MonoText("0.87", 12.5, "AmberBrush");
            tVal.Margin = new Thickness(10, 0, 0, 0);
            _threshSlider.ValueChanged += delegate { tVal.Text = _threshSlider.Value.ToString("0.00"); };
            tRow.Children.Add(tLbl);
            tRow.Children.Add(_threshSlider);
            tRow.Children.Add(tVal);
            customWrap.Children.Add(tRow);

            StackPanel checks = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 10) };
            _eqCb = new CheckBox { Content = "Ativar EQ de Passos (2–4 kHz)", IsChecked = true, Margin = new Thickness(0, 0, 18, 0) };
            _eqCb.SetResourceReference(CheckBox.ForegroundProperty, "TextMain");
            _limCb = new CheckBox { Content = "Usar LoudMax64 Limiter (protege ouvidos)", IsChecked = true };
            _limCb.SetResourceReference(CheckBox.ForegroundProperty, "TextMain");
            checks.Children.Add(_eqCb);
            checks.Children.Add(_limCb);
            customWrap.Children.Add(checks);

            customWrap.Children.Add(UiFactory.ActionButton("Aplicar Áudio Personalizado", delegate
            {
                double pre = Math.Round(_preampSlider.Value, 1);
                double thr = Math.Round(_threshSlider.Value, 4);
                bool eq = _eqCb.IsChecked == true;
                bool lim = _limCb.IsChecked == true;
                _win.RunAction("Aplicando perfil customizado...", delegate { return AudioEngine.ApplyCustomAudio(pre, eq, lim, thr); }, delegate { Load(); });
            }, "primary"));

            _root.Children.Add(UiFactory.Card(customWrap));
        }

        private void PlayFootstepAsync(string side)
        {
            ThreadPool.QueueUserWorkItem(delegate { UiFactory.PlayStereoFootstepTest(side); });
        }

        public void OnActivated(bool forceRefresh)
        {
            if (_data == null || forceRefresh) Load();
        }

        private void Load()
        {
            _win.RunBackground("Verificando sistema de áudio...", delegate { return AudioEngine.GetStatus(); }, delegate(AudioStatusResponse st)
            {
                _data = st;
                Render();
            });
        }

        private void Render()
        {
            if (_data == null) return;
            _statusPanel.Children.Clear();
            WrapPanel badges = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            badges.Children.Add(MakeStatusBadge("Equalizer APO", _data.EqualizerApoInstalled));
            badges.Children.Add(MakeStatusBadge("LoudMax64 VST", _data.LoudMaxInstalled));
            badges.Children.Add(MakeStatusBadge("Presets gg", _data.PresetsInstalled));
            badges.Children.Add(MakeStatusBadge("Serviço Áudio", _data.AudioServiceRunning));
            Border curB = UiFactory.Badge("Perfil Ativo: " + (_data.ActiveProfile ?? "normal"), "CyanBrush");
            curB.Margin = new Thickness(0, 0, 8, 6);
            badges.Children.Add(curB);
            _statusPanel.Children.Add(badges);

            WrapPanel actions = new WrapPanel();
            Button b1 = UiFactory.ActionButton("1. Instalar Equalizer APO", delegate
            {
                _win.RunAction("Instalando Equalizer APO...", delegate { return AudioEngine.InstallEqualizerApo(); }, delegate { Load(); });
            }, _data.EqualizerApoInstalled ? "secondary" : "primary");
            b1.Margin = new Thickness(0, 0, 8, 6);
            Button b2 = UiFactory.ActionButton("2. Implantar Pack + Selecionar Fone", delegate
            {
                _win.RunAction("Implantando LoudMax64 e presets...", delegate { return AudioEngine.DeployPack(true); }, delegate { Load(); });
            }, "success");
            b2.Margin = new Thickness(0, 0, 8, 6);
            Button b3 = UiFactory.ActionButton("Abrir Configurator", delegate
            {
                _win.RunAction("Abrindo Configurator...", delegate { return AudioEngine.OpenEapoTool("configurator"); });
            }, "secondary");
            b3.Margin = new Thickness(0, 0, 8, 6);
            Button b4 = UiFactory.ActionButton("Abrir Peace/Editor", delegate
            {
                _win.RunAction("Abrindo Editor...", delegate { return AudioEngine.OpenEapoTool("editor"); });
            }, "secondary");
            b4.Margin = new Thickness(0, 0, 8, 6);
            actions.Children.Add(b1);
            actions.Children.Add(b2);
            actions.Children.Add(b3);
            actions.Children.Add(b4);
            _statusPanel.Children.Add(actions);

            bool duckOff = HardwareScanner.ReadDword(Microsoft.Win32.Registry.CurrentUser, @"Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 0) == 3;
            DockPanel duckRow = new DockPanel();
            CheckBox duckCb = UiFactory.ToggleSwitch(duckOff, delegate(bool v)
            {
                _win.RunAction("Configurando Audio Ducking...", delegate { return AppOptimizerEngine.SetAudioDuckingDisabled(v); }, delegate { Load(); });
            });
            DockPanel.SetDock(duckCb, Dock.Right);
            duckRow.Children.Add(duckCb);
            StackPanel dl = new StackPanel();
            dl.Children.Add(UiFactory.TitleText("Impedir Windows de abaixar o som do jogo em 80% durante calls (Discord / TS)", 13));
            dl.Children.Add(UiFactory.MutedText("Define Comunicações -> 'Não fazer nada' (UserDuckingPreference = 3).", 11.5));
            duckRow.Children.Add(dl);
            _statusPanel.Children.Add(UiFactory.SubCard(duckRow, new Thickness(10), new Thickness(0, 10, 0, 0)));

            _profilesPanel.Children.Clear();
            string[,] profs = new string[,] {
                { "normal", "Normal (0 dB — Música/Vídeos)" },
                { "pubg_boost", "FPS / PUBG Boost (+8 dB)" },
                { "pubg_turbo", "FPS / PUBG Turbo (+12 dB)" },
                { "pubg_extremo", "FPS / PUBG Extremo (+15 dB)" },
                { "passos_pro", "Passos Pro (Valorant / PUBG)" }
            };
            for (int i = 0; i < profs.GetLength(0); i++)
            {
                string id = profs[i, 0];
                string lbl = profs[i, 1];
                bool active = string.Equals(_data.ActiveProfile, id, StringComparison.OrdinalIgnoreCase);
                Button b = UiFactory.ActionButton(lbl, delegate
                {
                    _win.RunAction("Ativando perfil " + lbl + "...", delegate { return AudioEngine.SetProfile(id); }, delegate { Load(); });
                }, active ? "primary" : "secondary");
                b.Margin = new Thickness(0, 0, 8, 8);
                _profilesPanel.Children.Add(b);
            }
        }

        private Border MakeStatusBadge(string name, bool ok)
        {
            Border b = UiFactory.Badge(name + ": " + (ok ? "OK" : "Pendente"), ok ? "EmeraldBrush" : "AmberBrush");
            b.Margin = new Thickness(0, 0, 8, 6);
            return b;
        }
    }
}
