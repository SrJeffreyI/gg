using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VeloxOptimizer.UI
{
    // =========================================================================
    // 8. GAME MODE, FPS OVERLAY, GAMES & PROFILES VIEW
    // =========================================================================
    public class GameModeView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private string _subTab = "gamemode";
        private WrapPanel _tabsBar;
        private StackPanel _body;

        public string ViewId { get { return "gamemode"; } }
        public string Title { get { return "Modo Jogo, Contador FPS & Perfis"; } }
        public string Subtitle { get { return "Auto-ISLC Standby List, Overlay FPS ETW Zero-Injeção, Jogos Instalados e Perfis .gg.json"; } }
        public UIElement RootElement { get { return _root; } }

        public GameModeView(MainWindow win)
        {
            _win = win;
            _tabsBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            _body = new StackPanel();
            _root.Children.Add(_tabsBar);
            _root.Children.Add(_body);
        }

        public void OnActivated(bool forceRefresh)
        {
            RenderTabs();
            RenderBody();
        }

        private void RenderTabs()
        {
            _tabsBar.Children.Clear();
            string[,] tabs = new string[,] {
                { "gamemode", "Modo Jogo & Auto-ISLC" },
                { "fps", "Contador de FPS (ETW)" },
                { "games", "Jogos Instalados" },
                { "profiles", "Perfis de Otimização" }
            };
            for (int i = 0; i < tabs.GetLength(0); i++)
            {
                string id = tabs[i, 0];
                string lbl = tabs[i, 1];
                Button b = UiFactory.ActionButton(lbl, delegate { _subTab = id; RenderTabs(); RenderBody(); }, _subTab == id ? "primary" : "secondary", 12);
                b.Margin = new Thickness(0, 0, 8, 6);
                _tabsBar.Children.Add(b);
            }
        }

        private void RenderBody()
        {
            _body.Children.Clear();
            if (_subTab == "gamemode") RenderGameMode();
            else if (_subTab == "fps") RenderFpsOverlay();
            else if (_subTab == "games") RenderGames();
            else RenderProfiles();
        }

        private void RenderGameMode()
        {
            StackPanel card = new StackPanel();
            DockPanel head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            CheckBox gmToggle = UiFactory.ToggleSwitch(GameModeEngine.IsActive, delegate(bool v)
            {
                _win.RunAction(v ? "Ativando Modo Jogo..." : "Desativando Modo Jogo...", delegate
                {
                    return v ? GameModeEngine.Activate("", false) : GameModeEngine.Deactivate();
                }, delegate { RenderBody(); });
            });
            DockPanel.SetDock(gmToggle, Dock.Right);
            head.Children.Add(gmToggle);
            StackPanel hl = new StackPanel();
            hl.Children.Add(UiFactory.TitleText("Modo Jogo Inteligente: " + (GameModeEngine.IsActive ? "ATIVO" : "DESLIGADO"), 15));
            hl.Children.Add(UiFactory.MutedText("Ativa Timer 0.5 ms, limpa Standby RAM, aplica prioridade e troca perfil de áudio automaticamente.", 12));
            head.Children.Add(hl);
            card.Children.Add(head);

            WrapPanel comboBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            Button comboBtn = UiFactory.ActionButton("⚡ Ativar Combo Competitivo (Modo Jogo + FPS + Timer 0.5ms + Auto-ISLC + Modo Foco)", delegate
            {
                _win.RunAction("Ativando Combo Competitivo completo...", delegate
                {
                    GameModeEngine.Activate("Combo Competitivo", false);
                    GameModeEngine.SetAutoIslc(true, 2048);
                    InputLatencyEngine.SetTimerBoost(true);
                    FpsOverlayEngine.SetEnabled(true);
                    return AppOptimizerEngine.CloseBackgroundGamerApps();
                }, delegate { RenderBody(); });
            }, "success");
            comboBar.Children.Add(comboBtn);
            card.Children.Add(comboBar);

            DockPanel adRow = new DockPanel { Margin = new Thickness(0, 6, 0, 8) };
            CheckBox adCb = UiFactory.ToggleSwitch(GameModeEngine.AutoDetectEnabled, delegate(bool v)
            {
                _win.RunAction("Atualizando detecção automática...", delegate { return GameModeEngine.SetAutoDetect(v); }, delegate { RenderBody(); });
            });
            DockPanel.SetDock(adCb, Dock.Right);
            adRow.Children.Add(adCb);
            adRow.Children.Add(UiFactory.TitleText("Detectar jogos automaticamente em segundo plano", 13.5));
            card.Children.Add(UiFactory.SubCard(adRow));

            StackPanel islc = new StackPanel();
            DockPanel islcTop = new DockPanel();
            TextBox thrTb = new TextBox { Text = GameModeEngine.AutoIslcThresholdMb.ToString(), Width = 80, Margin = new Thickness(0, 0, 8, 0) };
            Button saveIslc = UiFactory.ActionButton(GameModeEngine.AutoIslcEnabled ? "Atualizar Limite" : "Ativar Auto-ISLC", delegate
            {
                int mb = 2048;
                int.TryParse(thrTb.Text, out mb);
                _win.RunAction("Salvando Auto-ISLC...", delegate { return GameModeEngine.SetAutoIslc(true, mb); }, delegate { RenderBody(); });
            }, "primary", 11.5);
            Button offIslc = UiFactory.ActionButton("Desativar", delegate
            {
                _win.RunAction("Desativando Auto-ISLC...", delegate { return GameModeEngine.SetAutoIslc(false, GameModeEngine.AutoIslcThresholdMb); }, delegate { RenderBody(); });
            }, "secondary", 11.5);
            offIslc.Margin = new Thickness(6, 0, 0, 0);
            StackPanel islcRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            islcRight.Children.Add(UiFactory.MutedText("RAM livre mínima (MB): ", 12));
            islcRight.Children.Add(thrTb);
            islcRight.Children.Add(saveIslc);
            islcRight.Children.Add(offIslc);
            DockPanel.SetDock(islcRight, Dock.Right);
            islcTop.Children.Add(islcRight);
            StackPanel islcLeft = new StackPanel();
            islcLeft.Children.Add(UiFactory.TitleText("Auto-ISLC (Limpeza Automática de Standby RAM): " + (GameModeEngine.AutoIslcEnabled ? "ATIVO" : "OFF"), 13.5));
            islcLeft.Children.Add(UiFactory.MutedText(string.Format("Limpezas nesta sessão: {0} ({1:0.0} MB liberados)", GameModeEngine.AutoIslcCleanCount, GameModeEngine.AutoIslcTotalFreedMb), 11.5));
            islcTop.Children.Add(islcLeft);
            islc.Children.Add(islcTop);
            card.Children.Add(UiFactory.SubCard(islc));

            DockPanel audRow = new DockPanel();
            ComboBox audCb = new ComboBox { Width = 220 };
            string[] aVals = new string[] { "", "pubg_boost", "pubg_turbo", "pubg_extremo", "passos_pro" };
            string[] aLbls = new string[] { "Não alterar áudio", "FPS Boost (+8 dB)", "FPS Turbo (+12 dB)", "FPS Extremo (+15 dB)", "Passos Pro" };
            int aIdx = 0;
            for (int i = 0; i < aVals.Length; i++)
            {
                audCb.Items.Add(aLbls[i]);
                if (string.Equals(GameModeEngine.AutoAudioProfile, aVals[i], StringComparison.OrdinalIgnoreCase)) aIdx = i;
            }
            audCb.SelectedIndex = aIdx;
            audCb.SelectionChanged += delegate
            {
                if (audCb.SelectedIndex >= 0)
                    _win.RunAction("Salvando perfil de áudio no Modo Jogo...", delegate { return GameModeEngine.SetAutoAudioProfile(aVals[audCb.SelectedIndex]); });
            };
            DockPanel.SetDock(audCb, Dock.Right);
            audRow.Children.Add(audCb);
            audRow.Children.Add(UiFactory.TitleText("Trocar Áudio Competitivo automaticamente ao abrir jogo", 13.5));
            card.Children.Add(UiFactory.SubCard(audRow));

            StackPanel addRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            TextBox gameTb = new TextBox { Width = 240, Margin = new Thickness(0, 0, 8, 0) };
            Button addBtn = UiFactory.ActionButton("Adicionar Processo (.exe)", delegate
            {
                string n = (gameTb.Text ?? "").Trim();
                if (string.IsNullOrEmpty(n)) return;
                _win.RunAction("Adicionando jogo monitorado...", delegate { return GameModeEngine.AddWatchedGame(n); }, delegate { RenderBody(); });
            }, "secondary");
            addRow.Children.Add(gameTb);
            addRow.Children.Add(addBtn);
            card.Children.Add(addRow);
            card.Children.Add(UiFactory.DimText("Jogos monitorados: " + string.Join(", ", GameModeEngine.GetWatchedGames().ToArray()), 11));

            _body.Children.Add(UiFactory.Card(card));
        }

        private void RenderFpsOverlay()
        {
            FpsOverlayStatus st = FpsOverlayEngine.GetStatus();
            FpsOverlayConfig cfg = st.Config ?? new FpsOverlayConfig();

            StackPanel card = new StackPanel();
            DockPanel head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            CheckBox tog = UiFactory.ToggleSwitch(st.Active, delegate(bool v)
            {
                _win.RunAction(v ? "Ativando Contador de FPS ETW..." : "Desativando Contador de FPS...", delegate { return FpsOverlayEngine.SetEnabled(v); }, delegate { RenderBody(); });
            });
            DockPanel.SetDock(tog, Dock.Right);
            head.Children.Add(tog);
            StackPanel hl = new StackPanel();
            hl.Children.Add(UiFactory.TitleText(string.Format("Contador de FPS Nativo (ETW Zero-Injeção) — {0}", st.Active ? (st.Fps + " FPS") : "DESLIGADO"), 15));
            hl.Children.Add(UiFactory.MutedText("Seguro contra Anti-Cheats (Vanguard/FACEIT/BattlEye) — 100% fora do processo do jogo. Atalho: Ctrl+Shift+F.", 12));
            head.Children.Add(hl);
            card.Children.Add(head);

            WrapPanel comboBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            Button comboBtn = UiFactory.ActionButton("⚡ Ativar Combo Competitivo (Modo Jogo + FPS + Timer 0.5ms + Auto-ISLC + Modo Foco)", delegate
            {
                _win.RunAction("Ativando Combo Competitivo completo...", delegate
                {
                    GameModeEngine.Activate("Combo Competitivo", false);
                    GameModeEngine.SetAutoIslc(true, 2048);
                    InputLatencyEngine.SetTimerBoost(true);
                    FpsOverlayEngine.SetEnabled(true);
                    return AppOptimizerEngine.CloseBackgroundGamerApps();
                }, delegate { RenderBody(); });
            }, "success");
            comboBar.Children.Add(comboBtn);
            card.Children.Add(comboBar);

            WrapPanel combos = new WrapPanel { Margin = new Thickness(0, 6, 0, 10) };
            ComboBox posCb = MakeLabeledCombo(combos, "Posição", new string[] { "top-left", "top-right", "bottom-left", "bottom-right" }, cfg.Position);
            ComboBox layCb = MakeLabeledCombo(combos, "Layout", new string[] { "compact", "standard", "detailed" }, cfg.Layout);
            ComboBox sclCb = MakeLabeledCombo(combos, "Escala", new string[] { "small", "medium", "large" }, cfg.Scale);
            card.Children.Add(combos);

            WrapPanel cbs = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
            CheckBox cFt = MakeOptCheck(cbs, "Frame Time (ms)", cfg.ShowFrameTime);
            CheckBox c1p = MakeOptCheck(cbs, "1% Low FPS", cfg.ShowLow1Percent);
            CheckBox cGpu = MakeOptCheck(cbs, "GPU Temp/Uso", cfg.ShowGpu);
            CheckBox cCpu = MakeOptCheck(cbs, "CPU/RAM", cfg.ShowCpuRam);
            CheckBox cProc = MakeOptCheck(cbs, "Nome do Jogo", cfg.ShowProcessName);
            CheckBox cAuto = MakeOptCheck(cbs, "Iniciar automaticamente", cfg.AutoStart);
            CheckBox cHot = MakeOptCheck(cbs, "Atalho Ctrl+Shift+F", cfg.HotkeyEnabled);
            card.Children.Add(cbs);

            card.Children.Add(UiFactory.ActionButton("Salvar Configurações do Overlay FPS", delegate
            {
                Dictionary<string, object> p = new Dictionary<string, object>();
                p["position"] = posCb.SelectedItem != null ? posCb.SelectedItem.ToString() : "top-left";
                p["layout"] = layCb.SelectedItem != null ? layCb.SelectedItem.ToString() : "standard";
                p["scale"] = sclCb.SelectedItem != null ? sclCb.SelectedItem.ToString() : "medium";
                p["showFrameTime"] = cFt.IsChecked == true;
                p["showLow1Percent"] = c1p.IsChecked == true;
                p["showGpu"] = cGpu.IsChecked == true;
                p["showCpuRam"] = cCpu.IsChecked == true;
                p["showProcessName"] = cProc.IsChecked == true;
                p["autoStart"] = cAuto.IsChecked == true;
                p["hotkeyEnabled"] = cHot.IsChecked == true;
                _win.RunAction("Atualizando Overlay FPS...", delegate { return FpsOverlayEngine.UpdateConfig(p); }, delegate { RenderBody(); });
            }, "primary"));

            _body.Children.Add(UiFactory.Card(card));
        }

        private ComboBox MakeLabeledCombo(WrapPanel parent, string label, string[] values, string current)
        {
            StackPanel sp = new StackPanel { Margin = new Thickness(0, 0, 14, 8) };
            sp.Children.Add(UiFactory.DimText(label, 11));
            ComboBox cb = new ComboBox { Width = 140, Margin = new Thickness(0, 4, 0, 0) };
            int idx = 0;
            for (int i = 0; i < values.Length; i++)
            {
                cb.Items.Add(values[i]);
                if (string.Equals(values[i], current, StringComparison.OrdinalIgnoreCase)) idx = i;
            }
            cb.SelectedIndex = idx;
            sp.Children.Add(cb);
            parent.Children.Add(sp);
            return cb;
        }

        private CheckBox MakeOptCheck(WrapPanel parent, string label, bool val)
        {
            CheckBox cb = new CheckBox { Content = label, IsChecked = val, Margin = new Thickness(0, 0, 16, 8) };
            cb.SetResourceReference(CheckBox.ForegroundProperty, "TextMain");
            parent.Children.Add(cb);
            return cb;
        }

        private void RenderGames()
        {
            StackPanel card = new StackPanel();
            card.Children.Add(UiFactory.TitleText("Jogos Detectados no Computador", 15));
            StackPanel list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            list.Children.Add(UiFactory.MutedText("Escaneando bibliotecas Steam / Epic / Riot / Battle.net..."));
            card.Children.Add(list);
            _body.Children.Add(UiFactory.Card(card));

            _win.RunBackground("Escaneando jogos instalados...", delegate { return GameAdvisorEngine.ScanAndBuildProfiles(Program.GetOrScanHardware(false)); }, delegate(List<DetectedGameProfile> games)
            {
                list.Children.Clear();
                if (games == null || games.Count == 0)
                {
                    list.Children.Add(UiFactory.MutedText("Nenhum jogo encontrado."));
                    return;
                }
                foreach (DetectedGameProfile g in games.OrderByDescending(x => x.IsInstalled).ThenBy(x => x.Name))
                {
                    DetectedGameProfile item = g;
                    DockPanel row = new DockPanel();
                    StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    Button tipsBtn = UiFactory.ActionButton("Dicas In-Game", delegate
                    {
                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine("Jogo: " + item.Name + " (" + item.Genre + ")");
                        sb.AppendLine("Meta FPS: " + item.TargetFpsAdvice);
                        sb.AppendLine("Input Lag: " + item.ZeroInputLagSummary);
                        if (!string.IsNullOrEmpty(item.LaunchOptions)) sb.AppendLine("Launch Options: " + item.LaunchOptions);
                        sb.AppendLine();
                        if (item.InGameSettings != null)
                        {
                            foreach (GameSettingTip tip in item.InGameSettings)
                                sb.AppendLine(string.Format("- {0}: {1}  ({2})", tip.Setting, tip.RecommendedValue, tip.Reason));
                        }
                        UiFactory.ShowInfoDialog(_win, "Configurações Recomendadas — " + item.Name, sb.ToString());
                    }, "secondary", 11);
                    tipsBtn.Margin = new Thickness(0, 0, 6, 0);
                    right.Children.Add(tipsBtn);

                    if (item.IsInstalled && !string.IsNullOrEmpty(item.ExePath))
                    {
                        Button optBtn = UiFactory.ActionButton(item.ProfileApplied ? "Reverter Perfil" : "Otimizar GPU + FSO", delegate
                        {
                            _win.RunAction("Aplicando perfil para " + item.Name + "...", delegate
                            {
                                return GameAdvisorEngine.ApplyGameProfile(item.ExePath, item.ExeName, !item.ProfileApplied, false);
                            }, delegate { RenderBody(); });
                        }, item.ProfileApplied ? "danger" : "primary", 11);
                        right.Children.Add(optBtn);
                    }
                    DockPanel.SetDock(right, Dock.Right);
                    row.Children.Add(right);

                    StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                    WrapPanel h = new WrapPanel();
                    h.Children.Add(UiFactory.TitleText(item.Name, 13.5));
                    Border b = UiFactory.Badge(item.IsInstalled ? ("INSTALADO • " + item.Launcher) : "NÃO INSTALADO", item.IsInstalled ? "EmeraldBrush" : "TextDim");
                    b.Margin = new Thickness(8, 0, 0, 0);
                    h.Children.Add(b);
                    l.Children.Add(h);
                    l.Children.Add(UiFactory.MutedText(item.TargetFpsAdvice ?? "", 11.5));
                    row.Children.Add(l);
                    list.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                }
            });
        }

        private void RenderProfiles()
        {
            ProfilesResponse pr = ProfileEngine.GetAll();
            StackPanel card = new StackPanel();
            DockPanel head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            StackPanel ioBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button expBtn = UiFactory.ActionButton("Exportar .gg.json", delegate
            {
                SaveFileDialog sfd = new SaveFileDialog { Filter = "Perfil gg (*.gg.json)|*.gg.json", FileName = "meu_perfil.gg.json" };
                if (sfd.ShowDialog() == true)
                {
                    Dictionary<string, object> snap = ProfileEngine.ExportSnapshot();
                    File.WriteAllText(sfd.FileName, JsonHelper.Serialize(snap), Encoding.UTF8);
                    _win.ShowToast("Configuração exportada com sucesso!", true);
                }
            }, "secondary", 11.5);
            expBtn.Margin = new Thickness(0, 0, 8, 0);
            Button impBtn = UiFactory.ActionButton("Importar .gg.json", delegate
            {
                OpenFileDialog ofd = new OpenFileDialog { Filter = "Perfil gg (*.gg.json;*.json)|*.gg.json;*.json" };
                if (ofd.ShowDialog() == true)
                {
                    string json = File.ReadAllText(ofd.FileName, Encoding.UTF8);
                    Dictionary<string, object> payload = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                    _win.RunAction("Importando configurações...", delegate { return ProfileEngine.ImportSnapshot(payload); }, delegate { RenderBody(); });
                }
            }, "secondary", 11.5);
            ioBtns.Children.Add(expBtn);
            ioBtns.Children.Add(impBtn);
            DockPanel.SetDock(ioBtns, Dock.Right);
            head.Children.Add(ioBtns);
            head.Children.Add(UiFactory.TitleText("Perfis Completos de Otimização", 15));
            card.Children.Add(head);

            if (pr != null && pr.Profiles != null)
            {
                foreach (OptimizationProfile p in pr.Profiles)
                {
                    OptimizationProfile prof = p;
                    DockPanel row = new DockPanel();
                    StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    Button ap = UiFactory.ActionButton(pr.ActiveProfileId == prof.Id ? "Reaplicar" : "Aplicar Perfil", delegate
                    {
                        _win.RunAction("Aplicando perfil " + prof.Name + "...", delegate { return ProfileEngine.Apply(prof.Id, Program.GetOrScanHardware(false)); }, delegate { _win.RefreshOverviewAsync(true); RenderBody(); });
                    }, pr.ActiveProfileId == prof.Id ? "success" : "primary", 11.5);
                    right.Children.Add(ap);
                    if (!prof.IsBuiltIn)
                    {
                        Button del = UiFactory.ActionButton("Excluir", delegate
                        {
                            _win.RunAction("Excluindo perfil...", delegate { return ProfileEngine.DeleteCustom(prof.Id); }, delegate { RenderBody(); });
                        }, "danger", 11.5);
                        del.Margin = new Thickness(6, 0, 0, 0);
                        right.Children.Add(del);
                    }
                    DockPanel.SetDock(right, Dock.Right);
                    row.Children.Add(right);

                    StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                    l.Children.Add(UiFactory.TitleText(prof.Name, 13.5));
                    l.Children.Add(UiFactory.MutedText(prof.Description ?? "", 12));
                    row.Children.Add(l);
                    card.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                }
            }
            _body.Children.Add(UiFactory.Card(card));
        }
    }

    // =========================================================================
    // 9. NETWORK & DNS VIEW
    // =========================================================================
    public class NetworkView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private TextBlock _adapterInfo;
        private WrapPanel _jitterBadges;
        private StackPanel _dnsList;

        public string ViewId { get { return "network"; } }
        public string Title { get { return "Rede, Ping & DNS"; } }
        public string Subtitle { get { return "Benchmark de DNS ao vivo, otimização de placa de rede (NIC) e teste de Jitter"; } }
        public UIElement RootElement { get { return _root; } }

        public NetworkView(MainWindow win)
        {
            _win = win;
            BuildUi();
        }

        private void BuildUi()
        {
            StackPanel top = new StackPanel();
            _adapterInfo = UiFactory.TitleText("Adaptador de Rede Ativo", 14.5);
            top.Children.Add(_adapterInfo);

            WrapPanel btns = new WrapPanel { Margin = new Thickness(0, 12, 0, 8) };
            Button benchBtn = UiFactory.ActionButton("Rodar Benchmark DNS", delegate { RunBenchmark(); }, "primary");
            benchBtn.Margin = new Thickness(0, 0, 8, 6);
            Button jitBtn = UiFactory.ActionButton("Testar Ping & Jitter", delegate { RunJitter(); }, "secondary");
            jitBtn.Margin = new Thickness(0, 0, 8, 6);
            Button brPingBtn = UiFactory.ActionButton("Ping Servidores Jogos BR", delegate { RunGameServerPings(); }, "secondary");
            brPingBtn.Margin = new Thickness(0, 0, 8, 6);
            Button nicOn = UiFactory.ActionButton("Otimizar NIC para Jogos", delegate
            {
                _win.RunAction("Otimizando placa de rede...", delegate { return NetworkEngine.OptimizeNicGaming(true); });
            }, "success");
            nicOn.Margin = new Thickness(0, 0, 8, 6);
            Button flushBtn = UiFactory.ActionButton("Limpar Cache DNS", delegate
            {
                _win.RunAction("Limpando cache DNS...", delegate { return NetworkEngine.FlushNetwork(false); });
            }, "secondary");
            flushBtn.Margin = new Thickness(0, 0, 8, 6);
            Button resetBtn = UiFactory.ActionButton("Reset Completo (Winsock/TCP)", delegate
            {
                _win.RunAction("Resetando pilha de rede...", delegate { return NetworkEngine.FlushNetwork(true); });
            }, "warning");
            resetBtn.Margin = new Thickness(0, 0, 8, 6);
            Button dhcpBtn = UiFactory.ActionButton("Restaurar DNS Automático (DHCP)", delegate
            {
                _win.RunAction("Restaurando DHCP...", delegate { return NetworkEngine.ApplyDns("", "", true); }, delegate { RunBenchmark(); });
            }, "secondary");
            dhcpBtn.Margin = new Thickness(0, 0, 8, 6);

            btns.Children.Add(benchBtn);
            btns.Children.Add(jitBtn);
            btns.Children.Add(brPingBtn);
            btns.Children.Add(nicOn);
            btns.Children.Add(flushBtn);
            btns.Children.Add(resetBtn);
            btns.Children.Add(dhcpBtn);
            top.Children.Add(btns);

            _jitterBadges = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            top.Children.Add(_jitterBadges);
            _root.Children.Add(UiFactory.Card(top));

            StackPanel dnsCard = new StackPanel();
            dnsCard.Children.Add(UiFactory.TitleText("Provedores DNS (Benchmark Real)", 15));
            _dnsList = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            dnsCard.Children.Add(_dnsList);
            _root.Children.Add(UiFactory.Card(dnsCard));
        }

        public void OnActivated(bool forceRefresh)
        {
            if (_dnsList.Children.Count == 0 || forceRefresh) RunBenchmark();
        }

        private void RunBenchmark()
        {
            _win.RunBackground("Medindo latência dos servidores DNS...", delegate
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["adapter"] = HardwareScanner.ScanActiveNetwork();
                d["providers"] = NetworkEngine.BenchmarkDns();
                return d;
            }, delegate(Dictionary<string, object> res)
            {
                NetworkAdapterInfo ad = res["adapter"] as NetworkAdapterInfo;
                if (ad != null)
                    _adapterInfo.Text = string.Format("{0} ({1} Mbps)  •  IP: {2}  •  DNS Atual: {3}", ad.Name ?? ad.Description, ad.SpeedMbps, ad.IpAddress, ad.DnsServers != null && ad.DnsServers.Count > 0 ? string.Join(", ", ad.DnsServers.ToArray()) : "DHCP");

                _dnsList.Children.Clear();
                List<DnsProviderResult> list = res["providers"] as List<DnsProviderResult>;
                if (list == null) return;
                foreach (DnsProviderResult p in list)
                {
                    DnsProviderResult item = p;
                    DockPanel row = new DockPanel();
                    Button apply = UiFactory.ActionButton(item.IsCurrent ? "Em Uso" : "Aplicar DNS", delegate
                    {
                        _win.RunAction("Aplicando DNS " + item.Name + "...", delegate { return NetworkEngine.ApplyDns(item.Primary, item.Secondary, false); }, delegate { RunBenchmark(); });
                    }, item.IsFastest ? "success" : (item.IsCurrent ? "primary" : "secondary"), 11.5);
                    DockPanel.SetDock(apply, Dock.Right);
                    row.Children.Add(apply);

                    TextBlock ms = UiFactory.MonoText(item.Reachable ? (item.LatencyMs + " ms") : "Offline", 13, item.IsFastest ? "EmeraldBrush" : "CyanBrush");
                    ms.VerticalAlignment = VerticalAlignment.Center;
                    ms.Margin = new Thickness(0, 0, 14, 0);
                    DockPanel.SetDock(ms, Dock.Right);
                    row.Children.Add(ms);

                    StackPanel l = new StackPanel();
                    l.Children.Add(UiFactory.TitleText(item.Name + (item.IsFastest ? "  ★ MAIS RÁPIDO" : ""), 13.5));
                    l.Children.Add(UiFactory.MutedText(string.Format("{0} / {1}  •  {2}", item.Primary, item.Secondary, item.Tagline), 11.5));
                    row.Children.Add(l);
                    _dnsList.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                }
            });
        }

        private void RunJitter()
        {
            _win.RunBackground("Executando teste de Ping & Jitter...", delegate { return NetworkEngine.RunJitterTest(); }, delegate(Dictionary<string, object> r)
            {
                _jitterBadges.Children.Clear();
                if (r == null) return;
                foreach (KeyValuePair<string, object> kv in r)
                {
                    if (kv.Value == null) continue;
                    string sVal = kv.Value.ToString();
                    if (sVal.Length > 42) continue;
                    Border b = UiFactory.Badge(string.Format("{0}: {1}", kv.Key, sVal), "CyanBrush");
                    b.Margin = new Thickness(0, 0, 8, 6);
                    _jitterBadges.Children.Add(b);
                }
            });
        }

        private void RunGameServerPings()
        {
            _win.RunBackground("Medindo ping para rotas de jogos (São Paulo / Brasil)...", delegate
            {
                string[,] hosts = new string[,] {
                    { "Cloudflare SP (1.1.1.1)", "1.1.1.1" },
                    { "Google BR (8.8.8.8)", "8.8.8.8" },
                    { "AWS São Paulo (Valorant/PUBG/Fortnite)", "dynamodb.sa-east-1.amazonaws.com" },
                    { "Valve / Steam GRU", "205.185.194.1" }
                };
                List<KeyValuePair<string, long>> res = new List<KeyValuePair<string, long>>();
                using (System.Net.NetworkInformation.Ping p = new System.Net.NetworkInformation.Ping())
                {
                    for (int i = 0; i < hosts.GetLength(0); i++)
                    {
                        long best = -1;
                        for (int t = 0; t < 2; t++)
                        {
                            try
                            {
                                System.Net.NetworkInformation.PingReply rep = p.Send(hosts[i, 1], 1500);
                                if (rep != null && rep.Status == System.Net.NetworkInformation.IPStatus.Success)
                                {
                                    if (best < 0 || rep.RoundtripTime < best) best = rep.RoundtripTime;
                                }
                            }
                            catch { }
                        }
                        res.Add(new KeyValuePair<string, long>(hosts[i, 0], best));
                    }
                }
                return res;
            }, delegate(List<KeyValuePair<string, long>> list)
            {
                _jitterBadges.Children.Clear();
                if (list == null) return;
                foreach (KeyValuePair<string, long> kv in list)
                {
                    string col = kv.Value < 0 ? "RoseBrush" : (kv.Value <= 35 ? "EmeraldBrush" : (kv.Value <= 75 ? "AmberBrush" : "RoseBrush"));
                    Border b = UiFactory.Badge(kv.Value >= 0 ? string.Format("{0}: {1} ms", kv.Key, kv.Value) : (kv.Key + ": Sem resposta"), col);
                    b.Margin = new Thickness(0, 0, 8, 6);
                    _jitterBadges.Children.Add(b);
                }
            });
        }
    }

    // =========================================================================
    // 10. CLEANER, SHADER CACHE, STARTUP & DEBLOAT VIEW
    // =========================================================================
    public class CleanerView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private string _subTab = "junk";
        private WrapPanel _tabs;
        private StackPanel _body;
        private DispatcherTimer _debloatTimer;

        public string ViewId { get { return "cleaner"; } }
        public string Title { get { return "Limpeza, Shader Cache, Startup & Debloater"; } }
        public string Subtitle { get { return "Limpeza de temporários, Shader Cache GPU (NVIDIA/AMD/DX), Standby RAM, TRIM SSD, Startup e Debloat UWP"; } }
        public UIElement RootElement { get { return _root; } }

        public CleanerView(MainWindow win)
        {
            _win = win;
            _tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            _body = new StackPanel();
            _root.Children.Add(_tabs);
            _root.Children.Add(_body);
        }

        public void OnActivated(bool forceRefresh)
        {
            RenderTabs();
            RenderBody();
        }

        private void RenderTabs()
        {
            _tabs.Children.Clear();
            string[,] items = new string[,] { { "junk", "Limpeza & Shader Cache" }, { "startup", "Inicialização (Startup)" }, { "debloat", "Debloater AppX / UWP" } };
            for (int i = 0; i < items.GetLength(0); i++)
            {
                string id = items[i, 0];
                string lbl = items[i, 1];
                Button b = UiFactory.ActionButton(lbl, delegate { _subTab = id; RenderTabs(); RenderBody(); }, _subTab == id ? "primary" : "secondary", 12);
                b.Margin = new Thickness(0, 0, 8, 6);
                _tabs.Children.Add(b);
            }
        }

        private void RenderBody()
        {
            _body.Children.Clear();
            if (_subTab == "junk") RenderJunk();
            else if (_subTab == "startup") RenderStartup();
            else RenderDebloat();
        }

        private void RenderJunk()
        {
            StackPanel card = new StackPanel();
            StackPanel list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            Dictionary<string, CheckBox> checks = new Dictionary<string, CheckBox>();

            WrapPanel top = new WrapPanel();
            Button cleanBtn = UiFactory.ActionButton("Limpar Selecionados", delegate
            {
                List<string> ids = new List<string>();
                foreach (KeyValuePair<string, CheckBox> kv in checks)
                    if (kv.Value.IsChecked == true) ids.Add(kv.Key);
                if (ids.Count == 0) { _win.ShowToast("Selecione ao menos uma categoria.", false); return; }
                _win.RunAction("Limpando arquivos temporários...", delegate { return CleanerEngine.CleanJunk(ids); }, delegate { RenderJunk(); });
            }, "primary");
            cleanBtn.Margin = new Thickness(0, 0, 8, 6);

            Button shaderBtn = UiFactory.ActionButton("Limpar Shader Cache GPU (NVIDIA/AMD/DX)", delegate
            {
                _win.RunAction("Limpando Shader Cache da GPU...", delegate { return DriverEngine.CleanGpuShaderCache(); });
            }, "warning");
            shaderBtn.Margin = new Thickness(0, 0, 8, 6);

            Button ramBtn = UiFactory.ActionButton("Limpar RAM (Standby List)", delegate
            {
                _win.RunAction("Limpando Standby List...", delegate { return CleanerEngine.FlushStandbyMemory(); });
            }, "success");
            ramBtn.Margin = new Thickness(0, 0, 8, 6);

            Button trimBtn = UiFactory.ActionButton("Otimizar SSD (ReTrim C:)", delegate
            {
                _win.RunAction("Executando Optimize-Volume -ReTrim em C:...", delegate
                {
                    string o;
                    int ec = CommandRunner.RunWithExitCode("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Optimize-Volume -DriveLetter C -ReTrim -Verbose\"", 20000, out o);
                    return ec == 0 ? ActionResult.Ok("TRIM executado com sucesso no SSD C:!") : ActionResult.Fail("Não foi possível rodar TRIM em C: (" + ec + ").");
                });
            }, "secondary");
            trimBtn.Margin = new Thickness(0, 0, 8, 6);

            top.Children.Add(cleanBtn);
            top.Children.Add(shaderBtn);
            top.Children.Add(ramBtn);
            top.Children.Add(trimBtn);

            TextBlock totalBadge = UiFactory.MutedText("Escaneando categorias...", 12);
            totalBadge.Margin = new Thickness(0, 6, 0, 0);
            card.Children.Add(top);
            card.Children.Add(totalBadge);
            card.Children.Add(list);
            _body.Children.Clear();
            _body.Children.Add(UiFactory.Card(card));

            _win.RunBackground("Analisando arquivos temporários...", delegate { return CleanerEngine.ScanJunkCategories(); }, delegate(List<JunkCategory> cats)
            {
                list.Children.Clear();
                checks.Clear();
                if (cats == null) return;
                double totalMb = 0;
                foreach (JunkCategory c in cats) totalMb += c.SizeMb;
                totalBadge.Text = string.Format("Total detectado em arquivos temporários e caches: {0:0.0} MB ({1} categorias)", totalMb, cats.Count);
                foreach (JunkCategory c in cats)
                {
                    DockPanel row = new DockPanel();
                    TextBlock sz = UiFactory.MonoText(string.Format("{0:0.0} MB ({1} arq.)", c.SizeMb, c.FileCount), 12, "AmberBrush");
                    sz.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(sz, Dock.Right);
                    row.Children.Add(sz);

                    CheckBox cb = new CheckBox { IsChecked = c.SafeByDefault, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                    checks[c.Id] = cb;
                    DockPanel.SetDock(cb, Dock.Left);
                    row.Children.Add(cb);

                    StackPanel l = new StackPanel();
                    l.Children.Add(UiFactory.TitleText(c.Name, 13.5));
                    l.Children.Add(UiFactory.MutedText(c.Description ?? "", 11.5));
                    row.Children.Add(l);
                    list.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                }
            });
        }

        private void RenderStartup()
        {
            StackPanel card = new StackPanel();
            DockPanel head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            TextBox srch = null;
            List<StartupAppItem> cachedItems = null;
            StackPanel list = new StackPanel();

            Action draw = delegate
            {
                list.Children.Clear();
                if (cachedItems == null || cachedItems.Count == 0) { list.Children.Add(UiFactory.MutedText("Nenhum item de inicialização encontrado.")); return; }
                string q = (srch.Text ?? "").Trim().ToLowerInvariant();
                foreach (StartupAppItem s in cachedItems)
                {
                    if (!string.IsNullOrEmpty(q) && !((s.Name ?? "") + " " + (s.Command ?? "")).ToLowerInvariant().Contains(q)) continue;
                    StartupAppItem item = s;
                    DockPanel row = new DockPanel();
                    CheckBox cb = UiFactory.ToggleSwitch(item.Enabled, delegate(bool v)
                    {
                        _win.RunAction("Atualizando startup...", delegate { return CleanerEngine.ToggleStartupItem(item.Id, v); }, delegate { RenderBody(); });
                    });
                    DockPanel.SetDock(cb, Dock.Right);
                    row.Children.Add(cb);

                    Border imp = UiFactory.Badge("Impacto " + (item.ImpactEstimate ?? "Baixo"), item.ImpactEstimate == "Alto" ? "RoseBrush" : "AmberBrush");
                    imp.Margin = new Thickness(0, 0, 10, 0);
                    DockPanel.SetDock(imp, Dock.Right);
                    row.Children.Add(imp);

                    StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                    l.Children.Add(UiFactory.TitleText(item.Name, 13));
                    l.Children.Add(UiFactory.DimText(item.Command ?? "", 10.5));
                    row.Children.Add(l);
                    list.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                }
            };

            Grid sb = UiFactory.SearchBox("Filtrar programas de inicialização...", out srch, draw);
            sb.Width = 280;
            DockPanel.SetDock(sb, Dock.Right);
            head.Children.Add(sb);
            head.Children.Add(UiFactory.TitleText("Programas na Inicialização do Windows", 15));
            card.Children.Add(head);
            card.Children.Add(list);
            _body.Children.Add(UiFactory.Card(card));

            _win.RunBackground("Lendo itens de inicialização...", delegate { return CleanerEngine.GetStartupItems(); }, delegate(List<StartupAppItem> items)
            {
                cachedItems = items;
                draw();
            });
        }

        private void RenderDebloat()
        {
            StackPanel card = new StackPanel();
            Dictionary<string, CheckBox> pkgChecks = new Dictionary<string, CheckBox>();
            CheckBox rmOneDrive = new CheckBox { Content = "Remover Microsoft OneDrive", Margin = new Thickness(0, 0, 16, 6) };
            rmOneDrive.SetResourceReference(CheckBox.ForegroundProperty, "TextMain");
            CheckBox blkReinst = new CheckBox { Content = "Bloquear reinstalação automática pelo Windows", IsChecked = true, Margin = new Thickness(0, 0, 16, 6) };
            blkReinst.SetResourceReference(CheckBox.ForegroundProperty, "TextMain");

            ProgressBar progBar = UiFactory.StyledProgressBar(0, 100, 8, "AmberBrush");
            progBar.Visibility = Visibility.Collapsed;
            TextBlock progText = UiFactory.MutedText("", 11.5);

            WrapPanel top = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            Button extBtn = UiFactory.ActionButton("Debloat Extremo (Remover Selecionados)", delegate
            {
                List<string> pkgs = new List<string>();
                foreach (KeyValuePair<string, CheckBox> kv in pkgChecks)
                    if (kv.Value.IsChecked == true) pkgs.Add(kv.Key);
                if (pkgs.Count == 0 && rmOneDrive.IsChecked != true) { _win.ShowToast("Selecione ao menos um app UWP.", false); return; }
                progBar.Visibility = Visibility.Visible;
                if (_debloatTimer == null) _debloatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _debloatTimer.Tick += delegate
                {
                    DebloatProgress dp = CleanerEngine.GetExtremeDebloatProgress();
                    if (dp != null)
                    {
                        progBar.Value = dp.Percent;
                        progText.Text = dp.StatusText ?? "";
                        if (!dp.Active) _debloatTimer.Stop();
                    }
                };
                _debloatTimer.Start();
                _win.RunAction("Executando Debloat Extremo...", delegate
                {
                    return CleanerEngine.RunExtremeDebloat(pkgs, rmOneDrive.IsChecked == true, blkReinst.IsChecked == true);
                }, delegate { _debloatTimer.Stop(); RenderBody(); });
            }, "danger");
            extBtn.Margin = new Thickness(0, 0, 12, 6);
            top.Children.Add(extBtn);
            top.Children.Add(rmOneDrive);
            top.Children.Add(blkReinst);
            card.Children.Add(top);
            card.Children.Add(progBar);
            card.Children.Add(progText);

            StackPanel list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            card.Children.Add(list);
            _body.Children.Add(UiFactory.Card(card));

            _win.RunBackground("Listando apps UWP/AppX removíveis...", delegate { return CleanerEngine.GetRemovableUwpApps(); }, delegate(List<UwpAppItem> apps)
            {
                list.Children.Clear();
                pkgChecks.Clear();
                if (apps == null || apps.Count == 0) { list.Children.Add(UiFactory.MutedText("Nenhum bloatware UWP encontrado — sistema super limpo!")); return; }
                foreach (UwpAppItem a in apps)
                {
                    UwpAppItem item = a;
                    DockPanel row = new DockPanel();
                    Button rm = UiFactory.ActionButton("Remover", delegate
                    {
                        _win.RunAction("Removendo " + item.DisplayName + "...", delegate { return CleanerEngine.RemoveUwpApp(item.PackageName); }, delegate { RenderBody(); });
                    }, "danger", 11);
                    DockPanel.SetDock(rm, Dock.Right);
                    row.Children.Add(rm);

                    CheckBox cb = new CheckBox { IsChecked = item.SafeToRemove, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                    pkgChecks[item.PackageName] = cb;
                    DockPanel.SetDock(cb, Dock.Left);
                    row.Children.Add(cb);

                    StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                    l.Children.Add(UiFactory.TitleText(string.Format("{0}  [{1}]", item.DisplayName, item.Category), 13));
                    l.Children.Add(UiFactory.MutedText(item.Description ?? item.PackageName, 11.5));
                    row.Children.Add(l);
                    list.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                }
            });
        }
    }
}
