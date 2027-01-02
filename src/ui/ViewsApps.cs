using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace VeloxOptimizer.UI
{
    // =========================================================================
    // LAUNCHERS & APPS OPTIMIZER VIEW (STEAM / DISCORD / EPIC / SPOTIFY / BROWSERS)
    // =========================================================================
    public class AppsOptimizerView : IGGView
    {
        private readonly MainWindow _win;
        private readonly StackPanel _root = new StackPanel();
        private AppsOptimizerStatus _data;
        private TextBlock _summaryTitle;
        private TextBlock _summarySub;
        private StackPanel _globalToggles;
        private StackPanel _appsList;

        public string ViewId { get { return "apps"; } }
        public string Title { get { return "Launchers & Apps Gamers"; } }
        public string Subtitle { get { return "Otimize Steam, Discord, Epic Games, Spotify, Navegadores e Overlays para zero stutter e menos RAM"; } }
        public UIElement RootElement { get { return _root; } }

        public AppsOptimizerView(MainWindow win)
        {
            _win = win;
            BuildUi();
        }

        private void BuildUi()
        {
            // Hero card
            StackPanel hero = new StackPanel();
            _summaryTitle = UiFactory.TitleText("Escaneando Steam, Discord, Epic Games e aplicativos...", 15.5, FontWeights.Bold);
            _summarySub = UiFactory.MutedText("Remove aceleração de GPU em apps de segundo plano, bloqueia auto-start desnecessário e limpa centenas de MB de cache.", 12);
            _summarySub.Margin = new Thickness(0, 4, 0, 12);

            WrapPanel btns = new WrapPanel();
            Button optAll = UiFactory.ActionButton("Otimizar Todos os Apps (1 Clique)", delegate
            {
                _win.RunAction("Otimizando Steam, Discord, Epic, Spotify e Navegadores...", delegate
                {
                    return AppOptimizerEngine.OptimizeAllDetectedApps();
                }, delegate { Load(); });
            }, "primary");
            optAll.Margin = new Thickness(0, 0, 8, 6);

            Button focusBtn = UiFactory.ActionButton("Modo Foco: Fechar Apps em 2º Plano + Limpar RAM", delegate
            {
                _win.RunAction("Encerrando launchers ociosos e liberando RAM...", delegate
                {
                    return AppOptimizerEngine.CloseBackgroundGamerApps();
                }, delegate { Load(); });
            }, "success");
            focusBtn.Margin = new Thickness(0, 0, 8, 6);

            Button refBtn = UiFactory.ActionButton("Reescanear Apps", delegate { Load(); }, "secondary");
            refBtn.Margin = new Thickness(0, 0, 8, 6);

            btns.Children.Add(optAll);
            btns.Children.Add(focusBtn);
            btns.Children.Add(refBtn);

            hero.Children.Add(_summaryTitle);
            hero.Children.Add(_summarySub);
            hero.Children.Add(btns);
            _root.Children.Add(UiFactory.AccentTopCard(hero, "CyanBrush"));

            // Global gamer toggles
            _globalToggles = new StackPanel();
            _root.Children.Add(UiFactory.Card(_globalToggles));

            // Apps cards
            _appsList = new StackPanel();
            _root.Children.Add(_appsList);
        }

        public void OnActivated(bool forceRefresh)
        {
            if (_data == null || forceRefresh) Load();
        }

        private void Load()
        {
            _win.RunBackground("Analisando launchers e caches...", delegate { return AppOptimizerEngine.GetStatus(); }, delegate(AppsOptimizerStatus st)
            {
                _data = st;
                Render();
            });
        }

        private void Render()
        {
            if (_data == null) return;
            _summaryTitle.Text = string.Format("{0} módulos detectados  •  {1} em execução agora  •  {2:0.0} MB de cache limpável",
                _data.InstalledCount, _data.RunningCount, _data.TotalCacheMb);

            _globalToggles.Children.Clear();
            _globalToggles.Children.Add(UiFactory.TitleText("Políticas Globais para Apps & Comunicação", 14.5));

            AddToggleRow(_globalToggles,
                "Bloquear Navegadores em Segundo Plano (Chrome / Brave / Edge)",
                "Define BackgroundModeEnabled=0 e StartupBoost=0 — impede abas ocultas de consumir RAM e GPU após fechar o navegador.",
                _data.BrowserBgPolicyDisabled,
                delegate(bool v)
                {
                    _win.RunAction("Aplicando política de navegadores...", delegate { return AppOptimizerEngine.SetBrowsersBackgroundPolicy(v); }, delegate { Load(); });
                });

            AddToggleRow(_globalToggles,
                "Desativar Redução de 80% do Volume em Chamadas (Audio Ducking OFF)",
                "Impede o Windows de abaixar o som do jogo automaticamente quando você entra em call no Discord, TeamSpeak ou Skype.",
                _data.AudioDuckingDisabled,
                delegate(bool v)
                {
                    _win.RunAction("Configurando Audio Ducking...", delegate { return AppOptimizerEngine.SetAudioDuckingDisabled(v); }, delegate { Load(); });
                });

            _appsList.Children.Clear();
            if (_data.Apps == null) return;

            foreach (AppOptItem a in _data.Apps)
            {
                AppOptItem item = a;
                DockPanel row = new DockPanel();

                StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                if (item.CacheSizeMb > 0)
                {
                    Border cb = UiFactory.Badge(string.Format("Cache: {0:0.0} MB", item.CacheSizeMb), "AmberBrush");
                    cb.Margin = new Thickness(0, 0, 8, 0);
                    right.Children.Add(cb);
                }
                Button optBtn = UiFactory.ActionButton(item.IsInstalled ? "Otimizar Agora" : "Não Instalado", delegate
                {
                    _win.RunAction("Otimizando " + item.AppName + "...", delegate { return AppOptimizerEngine.OptimizeApp(item.Id); }, delegate { Load(); });
                }, item.IsInstalled ? "primary" : "secondary", 12);
                optBtn.IsEnabled = item.IsInstalled;
                right.Children.Add(optBtn);
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);

                StackPanel left = new StackPanel();
                WrapPanel head = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                head.Children.Add(UiFactory.TitleText(item.AppName, 14.2, FontWeights.SemiBold));

                Border catBadge = UiFactory.Badge(item.Category ?? "App", "CyanBrush");
                catBadge.Margin = new Thickness(8, 0, 0, 0);
                head.Children.Add(catBadge);

                Border stBadge = UiFactory.Badge(item.IsInstalled ? (item.IsRunning ? "EM EXECUÇÃO" : "INSTALADO") : "NÃO ENCONTRADO",
                    item.IsInstalled ? (item.IsRunning ? "AmberBrush" : "EmeraldBrush") : "TextDim");
                stBadge.Margin = new Thickness(6, 0, 0, 0);
                head.Children.Add(stBadge);

                left.Children.Add(head);

                TextBlock desc = UiFactory.MutedText(GetAppBenefitText(item.Id), 12);
                desc.Margin = new Thickness(0, 5, 0, 0);
                left.Children.Add(desc);

                TextBlock status = UiFactory.DimText(item.StatusSummary ?? "", 11);
                status.Margin = new Thickness(0, 3, 0, 0);
                left.Children.Add(status);
                row.Children.Add(left);

                _appsList.Children.Add(UiFactory.Card(row, new Thickness(14), new Thickness(0, 0, 10, 0)));
            }
        }

        private void AddToggleRow(StackPanel parent, string title, string desc, bool val, Action<bool> onChanged)
        {
            DockPanel dp = new DockPanel();
            CheckBox cb = UiFactory.ToggleSwitch(val, onChanged);
            DockPanel.SetDock(cb, Dock.Right);
            dp.Children.Add(cb);
            StackPanel l = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            l.Children.Add(UiFactory.TitleText(title, 13));
            l.Children.Add(UiFactory.MutedText(desc, 11.5));
            dp.Children.Add(l);
            parent.Children.Add(UiFactory.SubCard(dp, new Thickness(10), new Thickness(0, 8, 0, 0)));
        }

        private string GetAppBenefitText(string id)
        {
            if (id == "steam") return "Desativa aceleração GPU em WebViews/SmoothScroll, remove inicialização automática e limpa htmlcache/httpcache.";
            if (id == "discord") return "Desativa Aceleração de Hardware (elimina micro-stutter DX12/Vulkan), desativa Audio Ducking 80%, remove auto-start e limpa GPUCache/Code Cache.";
            if (id == "epic") return "Remove inicialização automática da Epic Games e limpa pastas pesadas de WebCache/Logs (alivia EpicWebHelper).";
            if (id == "spotify") return "Desativa Aceleração de Hardware do cliente Spotify, remove auto-start e limpa cache acumulado.";
            if (id == "browsers") return "Aplica políticas oficiais para impedir Chrome, Brave e Edge de manter processos ocultos na RAM após fechar.";
            return "Remove inicialização automática de Overwolf, Riot Client, EA App, Ubisoft e Battle.net e limpa caches residuais.";
        }
    }
}
