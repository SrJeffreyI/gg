using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace VeloxOptimizer.UI
{
    // =========================================================================
    // 12. CENTRAL GGOS VIEW
    // =========================================================================
    public class GgosView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private GgosStatusResponse _data;
        private string _subTab = "anticheat";
        private WrapPanel _tabs;
        private StackPanel _body;

        public string ViewId { get { return "ggos"; } }
        public string Title { get { return "Central ggOS 22H2 PT-BR"; } }
        public string Subtitle { get { return "Anti-Cheat (Vanguard/PUBG/FACEIT), Recursos ggOS, WMI Autologgers, Boot/BCD, Reparos e Ferramentas"; } }
        public UIElement RootElement { get { return _root; } }

        public GgosView(MainWindow win)
        {
            _win = win;
            _tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            _body = new StackPanel();
            _root.Children.Add(_tabs);
            _root.Children.Add(_body);
        }

        public void OnActivated(bool forceRefresh)
        {
            if (_data == null || forceRefresh) Load();
            else { RenderTabs(); RenderBody(); }
        }

        private void Load()
        {
            _win.RunBackground("Carregando Central ggOS...", delegate { return GgosEngine.GetStatus(); }, delegate(GgosStatusResponse st)
            {
                _data = st;
                RenderTabs();
                RenderBody();
            });
        }

        private void RenderTabs()
        {
            _tabs.Children.Clear();
            string[,] items = new string[,] {
                { "anticheat", "Anti-Cheat & Segurança" },
                { "features", "Recursos & Tweaks" },
                { "boot", "Win32Priority & Boot" },
                { "autologgers", "WMI Autologgers" },
                { "troubleshoot", "Reparos & Problemas" },
                { "tools", "Setup & Ferramentas" }
            };
            for (int i = 0; i < items.GetLength(0); i++)
            {
                string id = items[i, 0];
                string lbl = items[i, 1];
                Button b = UiFactory.ActionButton(lbl, delegate { _subTab = id; RenderTabs(); RenderBody(); }, _subTab == id ? "primary" : "secondary", 11.5);
                b.Margin = new Thickness(0, 0, 8, 6);
                _tabs.Children.Add(b);
            }
        }

        private void RenderBody()
        {
            _body.Children.Clear();
            if (_data == null) return;
            if (_subTab == "anticheat") RenderAntiCheat();
            else if (_subTab == "features") RenderFeatures();
            else if (_subTab == "boot") RenderBoot();
            else if (_subTab == "autologgers") RenderAutologgers();
            else if (_subTab == "troubleshoot") RenderTroubleshoot();
            else RenderTools();
        }

        private void RenderAntiCheat()
        {
            GgosAntiCheatStatus ac = _data.AntiCheat ?? new GgosAntiCheatStatus();
            StackPanel card = new StackPanel();
            card.Children.Add(UiFactory.TitleText("Status de Segurança & Compatibilidade Anti-Cheat", 15));

            WrapPanel badges = new WrapPanel { Margin = new Thickness(0, 10, 0, 14) };
            badges.Children.Add(MakeBadge("ggOS Detectado: " + (ac.IsGgosDetected ? "SIM" : "Windows Padrão"), ac.IsGgosDetected ? "EmeraldBrush" : "CyanBrush"));
            badges.Children.Add(MakeBadge("DEP/NX: " + (ac.DepNxMode ?? "?"), "CyanBrush"));
            badges.Children.Add(MakeBadge("CFG: " + (ac.CfgEnabled ? "ON" : "OFF"), ac.CfgEnabled ? "EmeraldBrush" : "AmberBrush"));
            badges.Children.Add(MakeBadge("VBS: " + (ac.VbsEnabled ? "ON" : "OFF"), ac.VbsEnabled ? "EmeraldBrush" : "AmberBrush"));
            badges.Children.Add(MakeBadge("HVCI: " + (ac.HvciEnabled ? "ON" : "OFF"), ac.HvciEnabled ? "EmeraldBrush" : "AmberBrush"));
            badges.Children.Add(MakeBadge("Secure Boot: " + (ac.SecureBootEnabled ? "ON" : "OFF"), ac.SecureBootEnabled ? "EmeraldBrush" : "RoseBrush"));
            badges.Children.Add(MakeBadge("TPM: " + (ac.TpmServiceReady ? "Pronto" : "OFF"), ac.TpmServiceReady ? "EmeraldBrush" : "AmberBrush"));
            badges.Children.Add(MakeBadge("UAC: " + (ac.UacEnabled ? "ON" : "OFF"), "TextMuted"));
            badges.Children.Add(MakeBadge("Mitigações: " + (ac.MitigationProfile ?? "?"), "VioletBrush"));
            card.Children.Add(badges);

            AddAcGroup(card, "Preset Rápido 1-Clique",
                UiFactory.ActionButton("⚡ Aplicar Compatibilidade Anti-Cheat (Valorant / PUBG / FACEIT)", delegate
                {
                    _win.RunAction("Configurando DEP OptIn + Mitigações Anti-Cheat...", delegate
                    {
                        GgosEngine.ApplyAntiCheatAction("dep_optin");
                        return GgosEngine.ApplyAntiCheatAction("mit_valorant");
                    }, delegate { Load(); });
                }, "success", 12));

            AddAcGroup(card, "VBS + HVCI (Integridade de Memória — Riot Vanguard)",
                MakeAcBtn("Ativar VBS + HVCI (Vanguard)", "hvci_on", "success"),
                MakeAcBtn("Desativar VBS + HVCI (Máx FPS)", "hvci_off", "warning"));

            AddAcGroup(card, "Mitigações de CPU & DEP/NX",
                MakeAcBtn("Perfil Valorant / PUBG / FACEIT", "mit_valorant", "primary"),
                MakeAcBtn("Perfil ggOS Clássico (Máx FPS)", "mit_classic", "warning"),
                MakeAcBtn("Restaurar Padrão Windows", "mit_windows", "secondary"),
                MakeAcBtn("DEP OptIn (Anti-Cheat)", "dep_optin", "secondary"),
                MakeAcBtn("DEP AlwaysOff", "dep_off", "danger"));

            AddAcGroup(card, "Controle de Conta de Usuário (UAC)",
                MakeAcBtn("Ativar UAC", "uac_on", "secondary"),
                MakeAcBtn("Desativar UAC (Padrão ggOS)", "uac_off", "secondary"));

            _body.Children.Add(UiFactory.Card(card));
        }

        private void AddAcGroup(StackPanel parent, string title, params Button[] btns)
        {
            StackPanel sp = new StackPanel();
            sp.Children.Add(UiFactory.TitleText(title, 13));
            WrapPanel wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (Button b in btns) { b.Margin = new Thickness(0, 0, 8, 6); wp.Children.Add(b); }
            sp.Children.Add(wp);
            parent.Children.Add(UiFactory.SubCard(sp));
        }

        private Button MakeAcBtn(string label, string action, string variant)
        {
            return UiFactory.ActionButton(label, delegate
            {
                _win.RunAction("Aplicando configuração Anti-Cheat...", delegate { return GgosEngine.ApplyAntiCheatAction(action); }, delegate { Load(); });
            }, variant, 11.5);
        }

        private void RenderFeatures()
        {
            RenderToggleGroup("Recursos do Sistema (Features)", _data.Features);
            RenderToggleGroup("Ajustes Avançados ggOS", _data.Advanced);
            RenderToggleGroup("Interface & Visual Windows", _data.UiTweaks);
        }

        private void RenderToggleGroup(string title, List<GgosToggleItem> items)
        {
            if (items == null || items.Count == 0) return;
            StackPanel card = new StackPanel();
            card.Children.Add(UiFactory.TitleText(title, 14.5));
            StackPanel list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (GgosToggleItem t in items)
            {
                GgosToggleItem item = t;
                DockPanel row = new DockPanel();
                CheckBox cb = UiFactory.ToggleSwitch(item.IsActive, delegate(bool v)
                {
                    _win.RunAction("Aplicando " + item.Name + "...", delegate { return GgosEngine.ApplyToggle(item.Id, v); }, delegate { Load(); });
                });
                DockPanel.SetDock(cb, Dock.Right);
                row.Children.Add(cb);

                StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                WrapPanel h = new WrapPanel();
                h.Children.Add(UiFactory.TitleText(item.Name, 13));
                if (!string.IsNullOrEmpty(item.StatusText))
                {
                    Border sb = UiFactory.Badge(item.StatusText, item.IsActive ? "EmeraldBrush" : "TextMuted");
                    sb.Margin = new Thickness(8, 0, 0, 0);
                    h.Children.Add(sb);
                }
                l.Children.Add(h);
                l.Children.Add(UiFactory.MutedText(item.Description ?? "", 11.5));
                if (!string.IsNullOrEmpty(item.TechNote))
                    l.Children.Add(UiFactory.DimText(item.TechNote, 10.5));
                row.Children.Add(l);
                list.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
            }
            card.Children.Add(list);
            _body.Children.Add(UiFactory.Card(card));
        }

        private void RenderBoot()
        {
            GgosBootState b = _data.Boot ?? new GgosBootState();
            StackPanel card = new StackPanel();
            card.Children.Add(UiFactory.TitleText("Win32PrioritySeparation (Atual: 0x" + (b.Win32PriorityHex ?? "26") + ")", 15));
            WrapPanel psBtns = new WrapPanel { Margin = new Thickness(0, 8, 0, 10) };
            string[,] presets = new string[,] {
                { "26", "0x26 (Gaming Short/Fixed — ggOS)" },
                { "28", "0x28 (Short/Variable)" },
                { "2A", "0x2A (Short/Fixed 3x)" },
                { "16", "0x16 (Long/Fixed)" },
                { "24", "0x24 (Short/Variable 2x)" },
                { "2", "0x2 (Padrão Windows)" }
            };
            for (int i = 0; i < presets.GetLength(0); i++)
            {
                string hx = presets[i, 0];
                string lbl = presets[i, 1];
                bool cur = string.Equals(b.Win32PriorityHex, hx, StringComparison.OrdinalIgnoreCase);
                Button btn = UiFactory.ActionButton(lbl, delegate
                {
                    _win.RunAction("Aplicando Win32PrioritySeparation 0x" + hx + "...", delegate { return GgosEngine.SetWin32PriorityHex(hx); }, delegate { Load(); });
                }, cur ? "primary" : "secondary", 11.5);
                btn.Margin = new Thickness(0, 0, 8, 6);
                psBtns.Children.Add(btn);
            }
            card.Children.Add(psBtns);

            StackPanel customRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            TextBox hexTb = new TextBox { Width = 90, Text = b.Win32PriorityHex ?? "26", Margin = new Thickness(0, 0, 8, 0) };
            Button hexBtn = UiFactory.ActionButton("Aplicar Hex Custom", delegate
            {
                _win.RunAction("Aplicando Win32PrioritySeparation...", delegate { return GgosEngine.SetWin32PriorityHex(hexTb.Text); }, delegate { Load(); });
            }, "secondary", 11.5);
            customRow.Children.Add(hexTb);
            customRow.Children.Add(hexBtn);
            card.Children.Add(customRow);

            // Boot / BCD / Autotuning
            AddBootGroup(card, "Timers Sintéticos / UsePlatformTick (Atual: " + (b.UsePlatformTick ? "Yes / ggOS" : "Default Windows") + ")",
                MakeBootBtn("UsePlatformTick = Yes (ggOS)", "platformtick", "yes"),
                MakeBootBtn("Padrão Windows", "platformtick", "default"));

            AddBootGroup(card, "TSC Sync Policy (Atual: " + (b.TscSyncPolicy ?? "default") + ")",
                MakeBootBtn("Enhanced", "tscsync", "enhanced"),
                MakeBootBtn("Legacy", "tscsync", "legacy"),
                MakeBootBtn("Padrão", "tscsync", "default"));

            AddBootGroup(card, "Menu de Boot (Atual: " + (b.BootMenuPolicy ?? "standard") + ")",
                MakeBootBtn("Legado (Tela Preta)", "bootmenu", "legacy"),
                MakeBootBtn("Padrão (Moderno)", "bootmenu", "standard"));

            AddBootGroup(card, "TCP Autotuning (Atual: " + (b.TcpAutotuning ?? "normal") + ")",
                MakeBootBtn("Normal (Recomendado)", "autotuning", "normal"),
                MakeBootBtn("Disabled", "autotuning", "disabled"));

            _body.Children.Add(UiFactory.Card(card));
        }

        private void AddBootGroup(StackPanel parent, string title, params Button[] btns)
        {
            StackPanel sp = new StackPanel();
            sp.Children.Add(UiFactory.TitleText(title, 13));
            WrapPanel wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (Button b in btns) { b.Margin = new Thickness(0, 0, 8, 4); wp.Children.Add(b); }
            sp.Children.Add(wp);
            parent.Children.Add(UiFactory.SubCard(sp));
        }

        private Button MakeBootBtn(string label, string kind, string val)
        {
            return UiFactory.ActionButton(label, delegate
            {
                _win.RunAction("Aplicando ajuste de Boot/BCD...", delegate { return GgosEngine.ApplyBootOrNetSetting(kind, val); }, delegate { Load(); });
            }, "secondary", 11.5);
        }

        private void RenderAutologgers()
        {
            StackPanel card = new StackPanel();
            DockPanel head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal };
            Button disAll = UiFactory.ActionButton("Desativar Todos (Telemetria)", delegate
            {
                _win.RunAction("Desativando Autologgers...", delegate { return GgosEngine.DisableAllTelemetryAutologgers(true); }, delegate { RenderBody(); });
            }, "primary", 11.5);
            disAll.Margin = new Thickness(0, 0, 8, 0);
            Button enAll = UiFactory.ActionButton("Reativar Todos", delegate
            {
                _win.RunAction("Reativando Autologgers...", delegate { return GgosEngine.DisableAllTelemetryAutologgers(false); }, delegate { RenderBody(); });
            }, "secondary", 11.5);
            btns.Children.Add(disAll);
            btns.Children.Add(enAll);
            DockPanel.SetDock(btns, Dock.Right);
            head.Children.Add(btns);
            head.Children.Add(UiFactory.TitleText("WMI Autologgers (Sessões ETW de Telemetria)", 15));
            card.Children.Add(head);

            StackPanel list = new StackPanel();
            list.Children.Add(UiFactory.MutedText("Carregando Autologgers..."));
            card.Children.Add(list);
            _body.Children.Add(UiFactory.Card(card));

            _win.RunBackground("Lendo WMI Autologgers...", delegate { return GgosEngine.GetWmiAutologgers(); }, delegate(List<WmiAutologgerItem> items)
            {
                list.Children.Clear();
                if (items == null) return;
                foreach (WmiAutologgerItem a in items)
                {
                    WmiAutologgerItem it = a;
                    DockPanel row = new DockPanel();
                    CheckBox cb = UiFactory.ToggleSwitch(it.Enabled, delegate(bool v)
                    {
                        _win.RunAction("Atualizando Autologger " + it.Name + "...", delegate { return GgosEngine.SetWmiAutologger(it.Name, v); }, delegate { RenderBody(); });
                    });
                    DockPanel.SetDock(cb, Dock.Right);
                    row.Children.Add(cb);
                    StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                    l.Children.Add(UiFactory.TitleText(it.Name, 13));
                    l.Children.Add(UiFactory.MutedText(it.Description ?? "", 11.5));
                    row.Children.Add(l);
                    list.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                }
            });
        }

        private void RenderTroubleshoot()
        {
            StackPanel card = new StackPanel();
            card.Children.Add(UiFactory.TitleText("Solução de Problemas & Reparos Rápidos ggOS", 15));
            WrapPanel wp = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            string[,] acts = new string[,] {
                { "cleanup_ghosts", "Limpar Dispositivos Fantasmas (PnP)", "primary" },
                { "high_temps", "Corrigir Temperaturas Altas em Idle (ACPI)", "secondary" },
                { "netflix_patch", "Alternar Patch Netflix / DRM (PEAUTH: " + (_data.NetflixPatchActive ? "ON" : "OFF") + ")", "secondary" },
                { "reset_search", "Redefinir Pesquisa do Windows", "secondary" },
                { "reregister_vc", "Re-registrar DLLs DirectShow / WMP", "secondary" },
                { "reset_net_settings", "Resetar Configurações de Rede (Winsock/IP)", "warning" },
                { "reset_net_adapters", "Reinstalar Adaptadores de Rede (devcon)", "warning" },
                { "restore_ggos_theme", "Restaurar Tema Escuro ggOS", "secondary" },
                { "open_directx", "Executar Instalador DirectX", "secondary" },
                { "open_support_folder", "Abrir Pasta C:\\Program Files\\GGOS", "secondary" },
                { "open_setup_folder", "Abrir Pasta GGOS\\Setup", "secondary" }
            };
            for (int i = 0; i < acts.GetLength(0); i++)
            {
                string id = acts[i, 0];
                string lbl = acts[i, 1];
                string var = acts[i, 2];
                Button b = UiFactory.ActionButton(lbl, delegate
                {
                    _win.RunAction("Executando " + lbl + "...", delegate { return GgosEngine.RunTroubleshootAction(id); }, delegate { Load(); });
                }, var, 12);
                b.Margin = new Thickness(0, 0, 8, 8);
                wp.Children.Add(b);
            }
            card.Children.Add(wp);
            _body.Children.Add(UiFactory.Card(card));
        }

        private void RenderTools()
        {
            TextBox searchTb = null;
            StackPanel holder = new StackPanel();
            Action redraw = delegate
            {
                holder.Children.Clear();
                string q = (searchTb.Text ?? "").Trim().ToLowerInvariant();
                RenderToolListInto(holder, "Setup & Instaladores (GGOS\\Setup)", _data.SetupItems, q);
                RenderToolListInto(holder, "Ferramentas Portáteis ggOS", _data.OptTools, q);
            };
            Grid sb = UiFactory.SearchBox("Filtrar ferramentas e instaladores ggOS...", out searchTb, redraw);
            sb.Margin = new Thickness(0, 0, 0, 10);
            _body.Children.Add(sb);
            _body.Children.Add(holder);
            redraw();
        }

        private void RenderToolListInto(StackPanel target, string title, List<GgosToolItem> items, string query)
        {
            if (items == null || items.Count == 0) return;
            StackPanel card = new StackPanel();
            card.Children.Add(UiFactory.TitleText(title, 14.5));
            StackPanel list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            int count = 0;
            foreach (GgosToolItem t in items)
            {
                if (!string.IsNullOrEmpty(query) && !((t.Name ?? "") + " " + (t.Description ?? "") + " " + (t.Category ?? "")).ToLowerInvariant().Contains(query)) continue;
                count++;
                GgosToolItem it = t;
                DockPanel row = new DockPanel();
                StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                Button runBtn = UiFactory.ActionButton(it.Exists ? "Abrir" : "Baixar / Portal", delegate
                {
                    _win.RunAction("Abrindo " + it.Name + "...", delegate { return GgosEngine.LaunchTool(it.Id, false); });
                }, it.Exists ? "primary" : "secondary", 11.5);
                right.Children.Add(runBtn);
                if (it.Exists && it.CanRunAsTi)
                {
                    Button tiBtn = UiFactory.ActionButton("TrustedInstaller", delegate
                    {
                        _win.RunAction("Executando como TrustedInstaller...", delegate { return GgosEngine.LaunchTool(it.Id, true); });
                    }, "warning", 11);
                    tiBtn.Margin = new Thickness(6, 0, 0, 0);
                    right.Children.Add(tiBtn);
                }
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);

                StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                WrapPanel h = new WrapPanel();
                h.Children.Add(UiFactory.TitleText(it.Name, 13));
                Border cat = UiFactory.Badge(it.Category ?? "Tool", it.Exists ? "EmeraldBrush" : "TextDim");
                cat.Margin = new Thickness(8, 0, 0, 0);
                h.Children.Add(cat);
                l.Children.Add(h);
                l.Children.Add(UiFactory.MutedText(it.Description ?? "", 11.5));
                row.Children.Add(l);
                list.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
            }
            if (count == 0) return;
            card.Children.Add(list);
            target.Children.Add(UiFactory.Card(card));
        }

        private Border MakeBadge(string text, string colorKey)
        {
            Border b = UiFactory.Badge(text, colorKey);
            b.Margin = new Thickness(0, 0, 8, 6);
            return b;
        }
    }

    // =========================================================================
    // 13. SAFETY & BACKUP VIEW
    // =========================================================================
    public class SafetyView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private StackPanel _content = new StackPanel();

        public string ViewId { get { return "safety"; } }
        public string Title { get { return "Segurança, Backup & Restauração"; } }
        public string Subtitle { get { return "Pontos de restauração do Windows, reparos do sistema e histórico de auditoria"; } }
        public UIElement RootElement { get { return _root; } }

        public SafetyView(MainWindow win)
        {
            _win = win;
            _root.Children.Add(_content);
        }

        public void OnActivated(bool forceRefresh)
        {
            Load();
        }

        private void Load()
        {
            _win.RunBackground("Carregando status de segurança e auditoria...", delegate
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["isAdmin"] = HardwareScanner.IsRunningAsAdmin();
                d["logs"] = AuditLogger.GetLogs();
                d["restorePoints"] = TweakEngine.ListRestorePoints();
                d["backupCount"] = BackupStore.LoadAll().Count;
                return d;
            }, delegate(Dictionary<string, object> st)
            {
                Render(st);
            });
        }

        private void Render(Dictionary<string, object> st)
        {
            _content.Children.Clear();
            bool isAdmin = (bool)st["isAdmin"];
            int bakCnt = (int)st["backupCount"];
            List<RestorePointItem> rps = st["restorePoints"] as List<RestorePointItem>;
            List<AuditEntry> logs = st["logs"] as List<AuditEntry>;

            StackPanel top = new StackPanel();
            top.Children.Add(UiFactory.TitleText(string.Format("Backup Automático: {0} chave(s) protegidas  •  Modo Admin: {1}", bakCnt, isAdmin ? "SIM" : "NÃO"), 15));

            StackPanel rpRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 10) };
            TextBox rpDesc = new TextBox { Width = 280, Text = "Backup Painel gg", Margin = new Thickness(0, 0, 8, 0) };
            Button createRp = UiFactory.ActionButton("Criar Ponto de Restauração", delegate
            {
                _win.RunAction("Criando Ponto de Restauração...", delegate { return TweakEngine.CreateRestorePoint(rpDesc.Text); }, delegate { Load(); });
            }, "primary");
            rpRow.Children.Add(rpDesc);
            rpRow.Children.Add(createRp);
            top.Children.Add(rpRow);

            WrapPanel repBtns = new WrapPanel();
            Button b1 = UiFactory.ActionButton("Reiniciar Windows Explorer", delegate
            {
                _win.RunAction("Reiniciando Explorer...", delegate { return CleanerEngine.RunSystemRepairTool("restart_explorer"); });
            }, "secondary");
            b1.Margin = new Thickness(0, 0, 8, 6);
            Button b2 = UiFactory.ActionButton("Limpar Cache de Miniaturas", delegate
            {
                _win.RunAction("Limpando ThumbCache...", delegate { return CleanerEngine.RunSystemRepairTool("clear_thumb_cache"); });
            }, "secondary");
            b2.Margin = new Thickness(0, 0, 8, 6);
            Button b3 = UiFactory.ActionButton("Verificar Saúde do Windows (DISM)", delegate
            {
                _win.RunAction("Executando DISM CheckHealth...", delegate { return CleanerEngine.RunSystemRepairTool("dism_check"); });
            }, "secondary");
            b3.Margin = new Thickness(0, 0, 8, 6);
            Button bSfc = UiFactory.ActionButton("Reparar Arquivos Windows (SFC /scannow)", delegate
            {
                try { Process.Start(new ProcessStartInfo("cmd.exe", "/k sfc /scannow") { UseShellExecute = true }); } catch { }
            }, "secondary");
            bSfc.Margin = new Thickness(0, 0, 8, 6);
            Button bStore = UiFactory.ActionButton("Resetar Cache Store (wsreset)", delegate
            {
                try { Process.Start(new ProcessStartInfo("wsreset.exe") { UseShellExecute = true }); _win.ShowToast("Executando wsreset.exe...", true); } catch { }
            }, "secondary");
            bStore.Margin = new Thickness(0, 0, 8, 6);
            repBtns.Children.Add(b1);
            repBtns.Children.Add(b2);
            repBtns.Children.Add(b3);
            repBtns.Children.Add(bSfc);
            repBtns.Children.Add(bStore);
            if (!isAdmin)
            {
                Button elBtn = UiFactory.ActionButton("Reiniciar como Administrador", delegate
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName) { UseShellExecute = true, Verb = "runas" });
                        Program.ShutdownApplication();
                    }
                    catch (Exception ex) { _win.ShowToast("Elevação cancelada: " + ex.Message, false); }
                }, "warning");
                elBtn.Margin = new Thickness(0, 0, 8, 6);
                repBtns.Children.Add(elBtn);
            }
            top.Children.Add(repBtns);
            _content.Children.Add(UiFactory.Card(top));

            // Restore points
            StackPanel rpCard = new StackPanel();
            rpCard.Children.Add(UiFactory.TitleText("Pontos de Restauração Existentes (" + (rps != null ? rps.Count : 0) + ")", 14.5));
            if (rps != null && rps.Count > 0)
            {
                foreach (RestorePointItem rp in rps.Take(10))
                    rpCard.Children.Add(UiFactory.SubCard(UiFactory.MutedText(string.Format("#{0} — {1}  ({2})", rp.SequenceNumber, rp.Description, rp.CreationTime), 12), new Thickness(8)));
            }
            else rpCard.Children.Add(UiFactory.DimText("Nenhum ponto de restauração encontrado.", 12));
            _content.Children.Add(UiFactory.Card(rpCard));

            // Audit logs
            StackPanel logCard = new StackPanel();
            logCard.Children.Add(UiFactory.TitleText("Últimas Ações Registradas (Auditoria)", 14.5));
            if (logs != null && logs.Count > 0)
            {
                foreach (AuditEntry a in logs.Take(35))
                {
                    logCard.Children.Add(UiFactory.SubCard(UiFactory.MonoText(
                        string.Format("[{0}] [{1}] {2} -> {3}: {4}", a.Timestamp, a.Success ? "OK" : "ERRO", a.Action, a.Target, a.Details),
                        11.5, a.Success ? "TextMuted" : "RoseBrush"), new Thickness(8)));
                }
            }
            else logCard.Children.Add(UiFactory.DimText("Nenhuma ação registrada ainda.", 12));
            _content.Children.Add(UiFactory.Card(logCard));
        }
    }

    // =========================================================================
    // 14. SETTINGS & UPDATES VIEW
    // =========================================================================
    public class SettingsView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private StackPanel _settingsBody = new StackPanel();
        private StackPanel _updateBody = new StackPanel();

        public string ViewId { get { return "settings"; } }
        public string Title { get { return "Configurações & Atualizações"; } }
        public string Subtitle { get { return "Aparência integrada às Configurações do Windows (Claro/Escuro + Cor de Destaque ao vivo) e Auto-Update"; } }
        public UIElement RootElement { get { return _root; } }

        public SettingsView(MainWindow win)
        {
            _win = win;
            _root.Children.Add(UiFactory.Card(_settingsBody));
            _root.Children.Add(UiFactory.Card(_updateBody));
        }

        public void OnActivated(bool forceRefresh)
        {
            RenderSettings();
            LoadUpdateStatus(forceRefresh);
        }

        private void RenderSettings()
        {
            AppSettings s = SettingsEngine.GetSettings();
            _settingsBody.Children.Clear();

            _settingsBody.Children.Add(UiFactory.TitleText("Personalização & Tema do Windows", 15));
            Color winCol = ThemePalette.CurrentWindowsAccent;
            string winHex = string.Format("#{0:X2}{1:X2}{2:X2}", winCol.R, winCol.G, winCol.B);
            bool winLight = ThemePalette.ReadWindowsUsesLightTheme();

            DockPanel sysSyncBar = new DockPanel();
            Button openWinColors = UiFactory.ActionButton("Abrir Cores do Windows", delegate
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:colors") { UseShellExecute = true }); } catch { }
            }, "secondary", 11.5);
            DockPanel.SetDock(openWinColors, Dock.Right);
            sysSyncBar.Children.Add(openWinColors);

            StackPanel syncInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border winDot = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 0, 10, 0),
                Background = new SolidColorBrush(winCol),
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1)
            };
            syncInfo.Children.Add(winDot);
            StackPanel syncTxt = new StackPanel();
            syncTxt.Children.Add(UiFactory.TitleText(string.Format("Cor de Destaque do Windows: {0}  •  Modo do Windows: {1}", winHex, winLight ? "Claro" : "Escuro"), 12.8));
            syncTxt.Children.Add(UiFactory.DimText("Ao alterar o tema ou a cor em Personalização do Windows, o Painel gg atualiza automaticamente em tempo real.", 11.5));
            syncInfo.Children.Add(syncTxt);
            sysSyncBar.Children.Add(syncInfo);
            _settingsBody.Children.Add(UiFactory.SubCard(sysSyncBar, new Thickness(10), new Thickness(0, 8, 0, 12)));

            WrapPanel themes = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            string[,] tList = new string[,] {
                { "system", "Seguir o Windows (Automático)", winHex },
                { "windows-dark", "Windows Escuro", "#202020" },
                { "windows-light", "Windows Claro", "#F3F3F3" },
                { "ggos-dark", "ggOS Escuro Fosco", "#191919" },
                { "oled-black", "Preto OLED Puro", "#000000" }
            };
            for (int i = 0; i < tList.GetLength(0); i++)
            {
                string id = tList[i, 0];
                string lbl = tList[i, 1];
                string swatchHex = tList[i, 2];
                bool active = string.Equals(s.Theme, id, StringComparison.OrdinalIgnoreCase);
                Button b = UiFactory.ActionButton("", delegate
                {
                    UpdateSetting("theme", id);
                }, active ? "primary" : "secondary", 12);
                StackPanel content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                Border dot = new Border
                {
                    Width = 11,
                    Height = 11,
                    CornerRadius = new CornerRadius(6),
                    Margin = new Thickness(0, 0, 7, 0),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(swatchHex)),
                    BorderBrush = Brushes.Gray,
                    BorderThickness = new Thickness(1)
                };
                content.Children.Add(dot);
                content.Children.Add(new TextBlock { Text = lbl, VerticalAlignment = VerticalAlignment.Center });
                b.Content = content;
                b.Margin = new Thickness(0, 0, 8, 8);
                themes.Children.Add(b);
            }
            _settingsBody.Children.Add(themes);

            AddSettingToggle("Iniciar com o Windows", "Inicia o Painel gg automaticamente ao ligar o PC.", s.StartWithWindows, v => UpdateSetting("startWithWindows", v));
            AddSettingToggle("Iniciar minimizado na Bandeja (--tray)", "Ao iniciar com o Windows, fica discreto na bandeja do relógio.", s.StartMinimizedToTray, v => UpdateSetting("startMinimizedToTray", v));
            AddSettingToggle("Timer 0.5 ms automático ao iniciar", "Ativa NtSetTimerResolution 0.5 ms sempre que o gg abrir.", s.AutoTimer05Ms, v => UpdateSetting("autoTimer05Ms", v));
            AddSettingToggle("Exibir notificações Toast", "Mostra avisos de confirmação no canto inferior direito.", s.ShowToasts, v => UpdateSetting("showToasts", v));
            AddSettingToggle("Modo Compacto", "Reduz margens internas para caber mais informações na tela.", s.CompactMode, v => UpdateSetting("compactMode", v));

            // Telemetry interval & default start view
            StackPanel dropRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 12) };
            dropRow.Children.Add(UiFactory.MutedText("Intervalo Telemetria: ", 12.5));
            ComboBox ivCb = new ComboBox { Width = 110, Margin = new Thickness(6, 0, 18, 0) };
            int[] ivs = new int[] { 1000, 1800, 3000, 5000 };
            int selIv = 1;
            for (int i = 0; i < ivs.Length; i++) { ivCb.Items.Add((ivs[i] / 1000.0).ToString("0.0") + "s"); if (s.TelemetryIntervalMs == ivs[i]) selIv = i; }
            ivCb.SelectedIndex = selIv;
            ivCb.SelectionChanged += delegate { if (ivCb.SelectedIndex >= 0) UpdateSetting("telemetryIntervalMs", ivs[ivCb.SelectedIndex]); };
            dropRow.Children.Add(ivCb);

            dropRow.Children.Add(UiFactory.MutedText("Aba Inicial: ", 12.5));
            ComboBox viewCb = new ComboBox { Width = 185, Margin = new Thickness(6, 0, 0, 0) };
            string[] vIds = new string[] { "dashboard", "advisor", "tweaks", "inputlag", "gamemode", "apps", "ggos", "audio" };
            string[] vLbls = new string[] { "Visão Geral", "Consultor do PC", "Otimizações Windows", "Mouse & Input Lag", "Modo Jogo & FPS", "Launchers & Apps", "Central ggOS", "Áudio Competitivo" };
            int selV = 0;
            for (int i = 0; i < vIds.Length; i++) { viewCb.Items.Add(vLbls[i]); if (s.DefaultStartView == vIds[i]) selV = i; }
            viewCb.SelectedIndex = selV;
            viewCb.SelectionChanged += delegate { if (viewCb.SelectedIndex >= 0) UpdateSetting("defaultStartView", vIds[viewCb.SelectedIndex]); };
            dropRow.Children.Add(viewCb);
            _settingsBody.Children.Add(dropRow);

            WrapPanel utilBtns = new WrapPanel();
            Button f1 = UiFactory.ActionButton("Abrir Pasta do App", delegate { SettingsEngine.OpenFolder("app"); }, "secondary", 11.5);
            f1.Margin = new Thickness(0, 0, 8, 6);
            Button f2 = UiFactory.ActionButton("Abrir Pasta data/", delegate { SettingsEngine.OpenFolder("data"); }, "secondary", 11.5);
            f2.Margin = new Thickness(0, 0, 8, 6);
            Button rst = UiFactory.ActionButton("Restaurar Padrões", delegate
            {
                _win.RunAction("Restaurando configurações...", delegate { return SettingsEngine.ResetDefaults(); }, delegate(ActionResult r)
                {
                    if (r != null && r.Data is AppSettings) _win.ApplyLiveSettings((AppSettings)r.Data);
                    RenderSettings();
                });
            }, "danger", 11.5);
            utilBtns.Children.Add(f1);
            utilBtns.Children.Add(f2);
            utilBtns.Children.Add(rst);
            _settingsBody.Children.Add(utilBtns);
        }

        private void AddSettingToggle(string title, string desc, bool val, Action<bool> onChange)
        {
            DockPanel dp = new DockPanel();
            CheckBox cb = UiFactory.ToggleSwitch(val, onChange);
            DockPanel.SetDock(cb, Dock.Right);
            dp.Children.Add(cb);
            StackPanel l = new StackPanel();
            l.Children.Add(UiFactory.TitleText(title, 13));
            l.Children.Add(UiFactory.MutedText(desc, 11.5));
            dp.Children.Add(l);
            _settingsBody.Children.Add(UiFactory.SubCard(dp, new Thickness(10)));
        }

        private void UpdateSetting(string key, object val)
        {
            Dictionary<string, object> p = new Dictionary<string, object>();
            p[key] = val;
            _win.RunAction("Salvando configuração...", delegate { return SettingsEngine.UpdateSettings(p); }, delegate(ActionResult r)
            {
                if (r != null && r.Data is AppSettings) _win.ApplyLiveSettings((AppSettings)r.Data);
                RenderSettings();
            });
        }

        private void LoadUpdateStatus(bool force)
        {
            _win.RunBackground("Verificando atualizações no GitHub Releases...", delegate { return UpdateEngine.GetStatus(force); }, delegate(UpdateStatusInfo u)
            {
                _updateBody.Children.Clear();
                if (u == null) return;
                _updateBody.Children.Add(UiFactory.TitleText(string.Format("Auto-Update GitHub Releases (Atual: v{0})", u.CurrentVersion), 15));
                _updateBody.Children.Add(UiFactory.MutedText(u.Summary ?? "", 12.5));
                if (!string.IsNullOrEmpty(u.LatestRemoteVersion))
                    _updateBody.Children.Add(UiFactory.DimText("Última release remota: v" + u.LatestRemoteVersion + "  •  Build local: " + u.BuildTimestamp, 11.5));

                WrapPanel btns = new WrapPanel { Margin = new Thickness(0, 12, 0, 10) };
                Button chk = UiFactory.ActionButton("Verificar Agora", delegate { LoadUpdateStatus(true); }, "secondary");
                chk.Margin = new Thickness(0, 0, 8, 6);
                Button app = UiFactory.ActionButton(u.UpdateAvailable ? "Baixar e Aplicar Atualização" : "Reaplicar / Recompilar", delegate
                {
                    _win.RunAction("Aplicando atualização...", delegate { return UpdateEngine.BuildAndApplyUpdate(0, Program.BootId); });
                }, u.UpdateAvailable ? "primary" : "secondary");
                app.Margin = new Thickness(0, 0, 8, 6);
                Button loc = UiFactory.ActionButton("Instalar .exe / .zip Local", delegate
                {
                    OpenFileDialog ofd = new OpenFileDialog { Filter = "Atualização gg (*.exe;*.zip)|*.exe;*.zip" };
                    if (ofd.ShowDialog() == true)
                    {
                        byte[] data = File.ReadAllBytes(ofd.FileName);
                        string name = Path.GetFileName(ofd.FileName);
                        _win.RunAction("Aplicando pacote local...", delegate { return UpdateEngine.StageUploadedBytesAndApply(name, data, 0, Program.BootId); });
                    }
                }, "secondary");
                loc.Margin = new Thickness(0, 0, 8, 6);
                btns.Children.Add(chk);
                btns.Children.Add(app);
                btns.Children.Add(loc);
                _updateBody.Children.Add(btns);

                StackPanel urlRow = new StackPanel { Orientation = Orientation.Horizontal };
                TextBox urlTb = new TextBox { Width = 360, Text = u.UpdateUrl ?? "", Margin = new Thickness(0, 0, 8, 0) };
                Button saveUrl = UiFactory.ActionButton("Salvar URL Custom", delegate
                {
                    _win.RunAction("Salvando URL...", delegate { return UpdateEngine.SaveUpdateUrl(urlTb.Text); }, delegate { LoadUpdateStatus(false); });
                }, "secondary", 11.5);
                urlRow.Children.Add(urlTb);
                urlRow.Children.Add(saveUrl);
                _updateBody.Children.Add(urlRow);
            });
        }
    }

    // =========================================================================
    // 15. SUPPORT & DIAGNOSTICS VIEW
    // =========================================================================
    public class SupportView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private StackPanel _checksPanel = new StackPanel();
        private StackPanel _logsPanel = new StackPanel();

        public string ViewId { get { return "support"; } }
        public string Title { get { return "Suporte, Auto-Diagnóstico & Logs"; } }
        public string Subtitle { get { return "Verificação automática de integridade, exportação de relatório e relatos de erro"; } }
        public UIElement RootElement { get { return _root; } }

        public SupportView(MainWindow win)
        {
            _win = win;
            BuildUi();
        }

        private void BuildUi()
        {
            StackPanel topCard = new StackPanel();
            DockPanel h = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            WrapPanel btns = new WrapPanel();
            Button b1 = UiFactory.ActionButton("Rodar Auto-Diagnóstico", delegate { Load(true); }, "primary", 11.5);
            b1.Margin = new Thickness(0, 0, 8, 4);
            Button b2 = UiFactory.ActionButton("Exportar Relatório Completo", delegate
            {
                _win.RunAction("Gerando relatório de diagnóstico...", delegate { return SupportEngine.ExportDiagnosticReport(Program.GetOrScanHardware(false), ""); }, delegate(ActionResult r)
                {
                    Dictionary<string, object> d = r != null ? r.Data as Dictionary<string, object> : null;
                    if (d != null && d.ContainsKey("reportText"))
                        UiFactory.ShowInfoDialog(_win, "Relatório de Diagnóstico gg", d["reportText"].ToString());
                });
            }, "success", 11.5);
            b2.Margin = new Thickness(0, 0, 8, 4);
            Button b3 = UiFactory.ActionButton("Abrir Pasta Relatórios", delegate { SupportEngine.OpenLogsFolder(); }, "secondary", 11.5);
            b3.Margin = new Thickness(0, 0, 8, 4);
            Button b4 = UiFactory.ActionButton("Limpar Erros", delegate
            {
                _win.RunAction("Limpando log...", delegate { return SupportEngine.ClearErrors(); }, delegate { Load(false); });
            }, "danger", 11.5);
            btns.Children.Add(b1);
            btns.Children.Add(b2);
            btns.Children.Add(b3);
            btns.Children.Add(b4);
            DockPanel.SetDock(btns, Dock.Right);
            h.Children.Add(btns);
            h.Children.Add(UiFactory.TitleText("Auto-Diagnóstico do Painel gg", 15));
            topCard.Children.Add(h);
            topCard.Children.Add(_checksPanel);
            _root.Children.Add(UiFactory.Card(topCard));

            // Manual report
            StackPanel repCard = new StackPanel();
            repCard.Children.Add(UiFactory.TitleText("Registrar Relato de Problema", 14.5));
            TextBlock l1 = UiFactory.DimText("Categoria e resumo curto do problema:", 11.5);
            l1.Margin = new Thickness(0, 8, 0, 4);
            repCard.Children.Add(l1);
            StackPanel row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            ComboBox catCb = new ComboBox { Width = 150, Margin = new Thickness(0, 0, 8, 0) };
            catCb.Items.Add("Geral"); catCb.Items.Add("Input Lag"); catCb.Items.Add("Launchers"); catCb.Items.Add("Áudio"); catCb.Items.Add("FPS Overlay"); catCb.Items.Add("ggOS");
            catCb.SelectedIndex = 0;
            TextBox sumTb = new TextBox { Width = 420 };
            row1.Children.Add(catCb);
            row1.Children.Add(sumTb);
            repCard.Children.Add(row1);
            TextBlock l2 = UiFactory.DimText("Detalhes técnicos ou passos para reproduzir (opcional):", 11.5);
            l2.Margin = new Thickness(0, 0, 0, 4);
            repCard.Children.Add(l2);
            TextBox detTb = new TextBox { Height = 64, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            repCard.Children.Add(detTb);
            repCard.Children.Add(UiFactory.ActionButton("Salvar Relato + Diagnóstico", delegate
            {
                string cat = catCb.SelectedItem != null ? catCb.SelectedItem.ToString() : "Geral";
                _win.RunAction("Registrando relato...", delegate { return SupportEngine.SubmitManualIssue(cat, sumTb.Text, detTb.Text, Program.GetOrScanHardware(false)); }, delegate(ActionResult r)
                {
                    if (r != null && r.Success) { sumTb.Text = ""; detTb.Text = ""; Load(false); }
                });
            }, "primary", 12));
            _root.Children.Add(UiFactory.Card(repCard));

            // Logs
            StackPanel logCard = new StackPanel();
            logCard.Children.Add(UiFactory.TitleText("Log de Erros & Relatos", 14.5));
            _logsPanel.Margin = new Thickness(0, 8, 0, 0);
            logCard.Children.Add(_logsPanel);
            _root.Children.Add(UiFactory.Card(logCard));
        }

        public void OnActivated(bool forceRefresh)
        {
            Load(forceRefresh);
        }

        private void Load(bool rescan)
        {
            _win.RunBackground("Executando auto-diagnóstico...", delegate
            {
                HardwareProfile hw = Program.GetOrScanHardware(rescan);
                return SupportEngine.GetStatusPayload(hw, true);
            }, delegate(Dictionary<string, object> st)
            {
                _checksPanel.Children.Clear();
                List<SupportCheckItem> checks = st["checks"] as List<SupportCheckItem>;
                if (checks != null)
                {
                    foreach (SupportCheckItem c in checks)
                    {
                        DockPanel row = new DockPanel();
                        string ck = c.Status == "ok" ? "EmeraldBrush" : (c.Status == "err" ? "RoseBrush" : "AmberBrush");
                        Border b = UiFactory.Badge((c.Status ?? "ok").ToUpperInvariant(), ck);
                        DockPanel.SetDock(b, Dock.Right);
                        row.Children.Add(b);
                        StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                        l.Children.Add(UiFactory.TitleText(c.Name, 13));
                        l.Children.Add(UiFactory.MutedText(c.Message ?? "", 11.5));
                        row.Children.Add(l);
                        _checksPanel.Children.Add(UiFactory.SubCard(row, new Thickness(10)));
                    }
                }

                _logsPanel.Children.Clear();
                List<ErrorLogEntry> errs = st["errors"] as List<ErrorLogEntry>;
                if (errs == null || errs.Count == 0)
                {
                    _logsPanel.Children.Add(UiFactory.DimText("Nenhum erro registrado até o momento.", 12));
                }
                else
                {
                    foreach (ErrorLogEntry e in errs.Take(40))
                    {
                        _logsPanel.Children.Add(UiFactory.SubCard(UiFactory.MonoText(
                            string.Format("[{0}] [{1}] [{2}] {3}", e.Timestamp, e.Level, e.Source, e.Message),
                            11.5, e.Level == "REPORT" ? "CyanBrush" : "RoseBrush"), new Thickness(8)));
                    }
                }
            });
        }
    }
}
