using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace VeloxOptimizer.UI
{
    public interface IGGView
    {
        string ViewId { get; }
        string Title { get; }
        string Subtitle { get; }
        UIElement RootElement { get; }
        void OnActivated(bool forceRefresh);
    }

    public static class ThemePalette
    {
        public static readonly ResourceDictionary Resources = new ResourceDictionary();
        public static string CurrentThemeId = "system";
        public static bool IsLightTheme = false;
        public static Color CurrentWindowsAccent = Color.FromRgb(0, 120, 212);

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        static ThemePalette()
        {
            ApplyTheme("system");
            BuildControlStyles();
        }

        public static bool ReadWindowsUsesLightTheme()
        {
            try
            {
                int val = HardwareScanner.ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0);
                return val == 1;
            }
            catch { return false; }
        }

        public static Color ReadWindowsAccentColor()
        {
            try
            {
                // HKCU\Software\Microsoft\Windows\DWM\AccentColor is stored in ABGR format (0xAABBGGRR)
                object raw = null;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM", false))
                {
                    if (k != null) raw = k.GetValue("AccentColor");
                }
                if (raw == null)
                {
                    using (RegistryKey k2 = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", false))
                    {
                        if (k2 != null) raw = k2.GetValue("AccentColorMenu");
                    }
                }
                if (raw != null)
                {
                    uint abgr = unchecked((uint)Convert.ToInt32(raw));
                    byte r = (byte)(abgr & 0xFF);
                    byte g = (byte)((abgr >> 8) & 0xFF);
                    byte b = (byte)((abgr >> 16) & 0xFF);
                    if (r + g + b > 10) return Color.FromRgb(r, g, b);
                }

                using (RegistryKey k3 = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM", false))
                {
                    if (k3 != null)
                    {
                        object cRaw = k3.GetValue("ColorizationColor");
                        if (cRaw != null)
                        {
                            uint argb = unchecked((uint)Convert.ToInt32(cRaw));
                            byte r = (byte)((argb >> 16) & 0xFF);
                            byte g = (byte)((argb >> 8) & 0xFF);
                            byte b = (byte)(argb & 0xFF);
                            if (r + g + b > 10) return Color.FromRgb(r, g, b);
                        }
                    }
                }
            }
            catch { }
            return Color.FromRgb(0, 120, 212);
        }

        private static Color KeepExactWindowsAccent(Color c, bool isLight)
        {
            // Keep the EXACT Windows accent color (never wash out red #E81123 into pink!).
            // Only rescue extreme near-black colors in dark mode or near-white in light mode.
            int maxCh = Math.Max(c.R, Math.Max(c.G, c.B));
            int minCh = Math.Min(c.R, Math.Min(c.G, c.B));
            if (!isLight && maxCh < 52)
            {
                return Color.FromRgb((byte)Math.Min(255, c.R + 40), (byte)Math.Min(255, c.G + 40), (byte)Math.Min(255, c.B + 40));
            }
            if (isLight && minCh > 215)
            {
                return Color.FromRgb((byte)(c.R * 0.7), (byte)(c.G * 0.7), (byte)(c.B * 0.7));
            }
            return c;
        }

        private static Color BestContrastText(Color bg)
        {
            // Standard W3C luminance check: pure Windows colors like #E81123, #0078D4, #4D4D4D always get crisp WHITE text
            double lum = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
            return lum > 0.65 ? Color.FromRgb(16, 16, 16) : Colors.White;
        }

        public static void ApplyWindowDarkTitleBar(Window w)
        {
            if (w == null) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                int useDark = IsLightTheme ? 0 : 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
            }
            catch { }
        }

        private static Color C(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private static SolidColorBrush B(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static SolidColorBrush B(string hex)
        {
            return B(C(hex));
        }

        private static SolidColorBrush AlphaBrush(Color c, byte alpha)
        {
            return B(Color.FromArgb(alpha, c.R, c.G, c.B));
        }

        public static void RefreshSystemThemeIfFollowing()
        {
            if (string.Equals(CurrentThemeId, "system", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(CurrentThemeId, "windows-dark", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(CurrentThemeId, "windows-light", StringComparison.OrdinalIgnoreCase))
            {
                ApplyTheme(CurrentThemeId);
            }
        }

        public static void ApplyTheme(string themeId)
        {
            string id = string.IsNullOrWhiteSpace(themeId) ? "system" : themeId.Trim().ToLowerInvariant();
            CurrentThemeId = id;

            Color winAccentRaw = ReadWindowsAccentColor();
            CurrentWindowsAccent = winAccentRaw;

            bool useLight = false;
            bool followWindowsAccent = true;

            if (id == "system")
            {
                useLight = ReadWindowsUsesLightTheme();
                followWindowsAccent = true;
            }
            else if (id == "windows-light" || id == "clean-light")
            {
                useLight = true;
                followWindowsAccent = true;
            }
            else if (id == "windows-dark" || id == "ggos-dark" || id == "oled-black")
            {
                useLight = false;
                followWindowsAccent = true;
            }
            else
            {
                useLight = false;
                followWindowsAccent = false;
            }

            IsLightTheme = useLight;

            // Exact Windows 10/11 Settings surfaces
            Color bgDeep, bgSidebar, bgTitlebar, bgCard, bgCardHover, bgElevated, bgButtonHover, bgInput, border, borderAccent, textMain, textMuted, textDim;

            if (useLight)
            {
                // Exact Windows Settings Light (#F2F2F2 sidebar, #FFFFFF content)
                bgDeep = C("#FFFFFF");
                bgSidebar = C("#F2F2F2");
                bgTitlebar = C("#F2F2F2");
                bgCard = C("#F7F7F7");
                bgCardHover = C("#EEEEEE");
                bgElevated = C("#EBEBEB");
                bgButtonHover = C("#DCDCDC");
                bgInput = C("#FFFFFF");
                border = C("#E0E0E0");
                borderAccent = C("#B8B8B8");
                textMain = C("#000000");
                textMuted = C("#555555");
                textDim = C("#767676");
            }
            else if (id == "ggos-dark")
            {
                // ggOS Matte Dark (#191919)
                bgDeep = C("#191919");
                bgSidebar = C("#141414");
                bgTitlebar = C("#141414");
                bgCard = C("#222222");
                bgCardHover = C("#2B2B2B");
                bgElevated = C("#2A2A2A");
                bgButtonHover = C("#363636");
                bgInput = C("#161616");
                border = C("#323232");
                borderAccent = C("#4C4C4C");
                textMain = C("#F4F4F4");
                textMuted = C("#A8A8A8");
                textDim = C("#7C7C7C");
            }
            else if (id == "oled-black")
            {
                bgDeep = C("#000000");
                bgSidebar = C("#080808");
                bgTitlebar = C("#000000");
                bgCard = C("#0E0E0E");
                bgCardHover = C("#181818");
                bgElevated = C("#161616");
                bgButtonHover = C("#242424");
                bgInput = C("#080808");
                border = C("#222222");
                borderAccent = C("#3D3D3D");
                textMain = C("#FFFFFF");
                textMuted = C("#A6A6A6");
                textDim = C("#787878");
            }
            else
            {
                // Exact Windows 10 Dark Settings match (left sidebar #1F1F1F, right canvas #000000, cards #141414, controls #2B2B2B)
                bgDeep = C("#000000");
                bgSidebar = C("#1F1F1F");
                bgTitlebar = C("#1F1F1F");
                bgCard = C("#141414");
                bgCardHover = C("#1E1E1E");
                bgElevated = C("#242424");
                bgButtonHover = C("#343434");
                bgInput = C("#101010");
                border = C("#2C2C2C");
                borderAccent = C("#4A4A4A");
                textMain = C("#FFFFFF");
                textMuted = C("#B8B8B8");
                textDim = C("#8A8A8A");
            }

            Color accentBase = followWindowsAccent ? winAccentRaw : C("#0078D4");
            if (id == "cyber-cyan") accentBase = C("#0099BC");
            else if (id == "crimson-fps") accentBase = C("#E81123");
            else if (id == "emerald-matrix") accentBase = C("#107C10");

            Color accent = KeepExactWindowsAccent(accentBase, useLight);
            Color accentText = BestContrastText(accent);
            Color accentSoft = useLight ? C("#E5E5E5") : C("#2D2D2D");

            Color statusOk = useLight ? C("#107C10") : C("#57B957");
            Color statusWarn = useLight ? C("#9D5D00") : C("#E6B800");
            Color statusErr = useLight ? C("#C42B1C") : C("#E84A5F");

            Resources["BgDeep"] = B(bgDeep);
            Resources["BgSidebar"] = B(bgSidebar);
            Resources["BgTitlebar"] = B(bgTitlebar);
            Resources["BgCard"] = B(bgCard);
            Resources["BgCardHover"] = B(bgCardHover);
            Resources["BgElevated"] = B(bgElevated);
            Resources["BgButtonHover"] = B(bgButtonHover);
            Resources["BgInput"] = B(bgInput);
            Resources["BorderBrush"] = B(border);
            Resources["BorderAccent"] = B(borderAccent);
            Resources["TextMain"] = B(textMain);
            Resources["TextMuted"] = B(textMuted);
            Resources["TextDim"] = B(textDim);

            Resources["AccentBrush"] = B(accent);
            Resources["AccentTextBrush"] = B(accentText);
            Resources["AccentSoftBrush"] = B(accentSoft);

            // Unified Windows palette: primary accents always match exact Windows Accent Color!
            Resources["CyanBrush"] = B(accent);
            Resources["VioletBrush"] = B(accent);
            Resources["EmeraldBrush"] = B(statusOk);
            Resources["AmberBrush"] = B(statusWarn);
            Resources["RoseBrush"] = B(statusErr);

            Color pillBg = useLight ? C("#EAEAEA") : C("#222222");
            Color pillEdge = useLight ? C("#D6D6D6") : C("#343434");
            Resources["AccentTint"] = AlphaBrush(accent, useLight ? (byte)24 : (byte)36);
            Resources["AccentEdge"] = AlphaBrush(accent, useLight ? (byte)80 : (byte)110);
            Resources["CyanTint"] = AlphaBrush(accent, useLight ? (byte)24 : (byte)36);
            Resources["CyanEdge"] = AlphaBrush(accent, useLight ? (byte)80 : (byte)110);
            Resources["EmeraldTint"] = AlphaBrush(statusOk, useLight ? (byte)20 : (byte)28);
            Resources["EmeraldEdge"] = AlphaBrush(statusOk, useLight ? (byte)60 : (byte)75);
            Resources["AmberTint"] = AlphaBrush(statusWarn, useLight ? (byte)20 : (byte)24);
            Resources["AmberEdge"] = AlphaBrush(statusWarn, useLight ? (byte)55 : (byte)65);
            Resources["RoseTint"] = AlphaBrush(statusErr, useLight ? (byte)20 : (byte)28);
            Resources["RoseEdge"] = AlphaBrush(statusErr, useLight ? (byte)65 : (byte)85);
            Resources["VioletTint"] = B(pillBg);
            Resources["VioletEdge"] = B(pillEdge);
            Resources["NeutralTint"] = B(pillBg);
            Resources["NeutralEdge"] = B(pillEdge);

            if (Application.Current != null && Application.Current.MainWindow != null)
            {
                ApplyWindowDarkTitleBar(Application.Current.MainWindow);
            }
        }

        private static void BuildControlStyles()
        {
            try
            {
                string sbXaml =
                    "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>" +
                    "  <Setter Property='Width' Value='8'/>" +
                    "  <Setter Property='MinWidth' Value='8'/>" +
                    "  <Setter Property='Background' Value='Transparent'/>" +
                    "  <Setter Property='Template'>" +
                    "    <Setter.Value>" +
                    "      <ControlTemplate TargetType='ScrollBar'>" +
                    "        <Grid Background='Transparent'>" +
                    "          <Track Name='PART_Track' IsDirectionReversed='True'>" +
                    "            <Track.Thumb>" +
                    "              <Thumb>" +
                    "                <Thumb.Template>" +
                    "                  <ControlTemplate TargetType='Thumb'>" +
                    "                    <Border CornerRadius='4' Margin='2' Background='{DynamicResource BorderAccent}' Opacity='0.6'/>" +
                    "                  </ControlTemplate>" +
                    "                </Thumb.Template>" +
                    "              </Thumb>" +
                    "            </Track.Thumb>" +
                    "          </Track>" +
                    "        </Grid>" +
                    "      </ControlTemplate>" +
                    "    </Setter.Value>" +
                    "  </Setter>" +
                    "</Style>";
                Resources[typeof(ScrollBar)] = (Style)System.Windows.Markup.XamlReader.Parse(sbXaml);
            }
            catch { }

            Style tbStyle = new Style(typeof(TextBox));
            tbStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("BgInput")));
            tbStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextMain")));
            tbStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("BorderAccent")));
            tbStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            tbStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            tbStyle.Setters.Add(new Setter(TextBoxBase.CaretBrushProperty, new DynamicResourceExtension("TextMain")));
            tbStyle.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            Resources[typeof(TextBox)] = tbStyle;

            Style cbItemStyle = new Style(typeof(ComboBoxItem));
            cbItemStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("BgCard")));
            cbItemStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextMain")));
            cbItemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            Trigger hlTrig = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
            hlTrig.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("AccentSoftBrush")));
            cbItemStyle.Triggers.Add(hlTrig);
            Resources[typeof(ComboBoxItem)] = cbItemStyle;

            try
            {
                string cbXaml =
                    "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ComboBox'>" +
                    "  <Setter Property='Foreground' Value='{DynamicResource TextMain}'/>" +
                    "  <Setter Property='Background' Value='{DynamicResource BgInput}'/>" +
                    "  <Setter Property='BorderBrush' Value='{DynamicResource BorderAccent}'/>" +
                    "  <Setter Property='FontSize' Value='12.5'/>" +
                    "  <Setter Property='Template'>" +
                    "    <Setter.Value>" +
                    "      <ControlTemplate TargetType='ComboBox'>" +
                    "        <Grid>" +
                    "          <ToggleButton Name='ToggleButton' Focusable='False' ClickMode='Press' IsChecked='{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>" +
                    "            <ToggleButton.Template>" +
                    "              <ControlTemplate TargetType='ToggleButton'>" +
                    "                <Border CornerRadius='4' Background='{DynamicResource BgInput}' BorderBrush='{DynamicResource BorderAccent}' BorderThickness='1'>" +
                    "                  <Grid>" +
                    "                    <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='24'/></Grid.ColumnDefinitions>" +
                    "                    <Path Grid.Column='1' HorizontalAlignment='Center' VerticalAlignment='Center' Data='M 0 0 L 4 4 L 8 0 Z' Fill='{DynamicResource TextMuted}'/>" +
                    "                  </Grid>" +
                    "                </Border>" +
                    "              </ControlTemplate>" +
                    "            </ToggleButton.Template>" +
                    "          </ToggleButton>" +
                    "          <ContentPresenter Name='ContentSite' IsHitTestVisible='False' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' Margin='10,6,26,6' VerticalAlignment='Center' HorizontalAlignment='Left'/>" +
                    "          <Popup Name='Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>" +
                    "            <Border MinWidth='{TemplateBinding ActualWidth}' MaxHeight='280' CornerRadius='4' Background='{DynamicResource BgCard}' BorderBrush='{DynamicResource BorderAccent}' BorderThickness='1' Margin='0,2,0,0'>" +
                    "              <ScrollViewer SnapsToDevicePixels='True'><StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>" +
                    "            </Border>" +
                    "          </Popup>" +
                    "        </Grid>" +
                    "      </ControlTemplate>" +
                    "    </Setter.Value>" +
                    "  </Setter>" +
                    "</Style>";
                Resources[typeof(ComboBox)] = (Style)System.Windows.Markup.XamlReader.Parse(cbXaml);
            }
            catch { }
        }
    }

    public static class UiFactory
    {
        public static FontFamily MainFont = new FontFamily("Segoe UI, Arial");
        public static FontFamily MonoFont = new FontFamily("Cascadia Code, Consolas, Courier New");
        public static FontFamily IconFont = new FontFamily("Segoe MDL2 Assets");

        public static TextBlock Glyph(string unicode, double size = 14, string colorKey = "TextMuted")
        {
            TextBlock tb = new TextBlock();
            tb.Text = unicode;
            tb.FontFamily = IconFont;
            tb.FontSize = size;
            tb.VerticalAlignment = VerticalAlignment.Center;
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
            return tb;
        }

        public static Border Card(UIElement child = null, Thickness? padding = null, Thickness? margin = null)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(4);
            b.BorderThickness = new Thickness(1);
            b.Padding = padding ?? new Thickness(16);
            b.Margin = margin ?? new Thickness(0, 0, 0, 10);
            b.SetResourceReference(Border.BackgroundProperty, "BgCard");
            b.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            if (child != null) b.Child = child;
            return b;
        }

        public static Border AccentTopCard(UIElement child, string accentBrushKey, Thickness? padding = null, Thickness? margin = null)
        {
            return Card(child, padding ?? new Thickness(14), margin ?? new Thickness(0, 0, 0, 10));
        }

        public static Border SubCard(UIElement child = null, Thickness? padding = null, Thickness? margin = null)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(4);
            b.BorderThickness = new Thickness(1);
            b.Padding = padding ?? new Thickness(12);
            b.Margin = margin ?? new Thickness(0, 0, 0, 6);
            b.SetResourceReference(Border.BackgroundProperty, "BgElevated");
            b.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            if (child != null) b.Child = child;
            return b;
        }

        public static Grid SearchBox(string placeholder, out TextBox textBox, Action onChanged)
        {
            Grid g = new Grid { MinWidth = 220 };
            TextBox tb = new TextBox { Padding = new Thickness(32, 6, 10, 6) };
            textBox = tb;

            TextBlock icon = Glyph("\uE721", 13, "TextDim");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new Thickness(10, 0, 0, 0);
            icon.IsHitTestVisible = false;

            TextBlock ph = DimText(placeholder, 12.5);
            ph.VerticalAlignment = VerticalAlignment.Center;
            ph.Margin = new Thickness(33, 0, 0, 0);
            ph.IsHitTestVisible = false;

            tb.TextChanged += delegate
            {
                ph.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
                if (onChanged != null) onChanged();
            };

            g.Children.Add(tb);
            g.Children.Add(icon);
            g.Children.Add(ph);
            return g;
        }

        public static TextBlock TitleText(string text, double size = 15, FontWeight? weight = null)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text ?? "";
            tb.FontSize = size;
            tb.FontWeight = weight ?? FontWeights.SemiBold;
            tb.TextWrapping = TextWrapping.Wrap;
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            return tb;
        }

        public static TextBlock MutedText(string text, double size = 12.5)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text ?? "";
            tb.FontSize = size;
            tb.TextWrapping = TextWrapping.Wrap;
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            return tb;
        }

        public static TextBlock DimText(string text, double size = 11.5)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text ?? "";
            tb.FontSize = size;
            tb.TextWrapping = TextWrapping.Wrap;
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
            return tb;
        }

        public static TextBlock MonoText(string text, double size = 12, string colorKey = "TextMain")
        {
            TextBlock tb = new TextBlock();
            tb.Text = text ?? "";
            tb.FontSize = size;
            tb.FontFamily = MonoFont;
            tb.TextWrapping = TextWrapping.Wrap;
            tb.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
            return tb;
        }

        public static Border Badge(string text, string fgResourceKey = "TextMuted", string bgHex = null)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(3);
            b.Padding = new Thickness(8, 3, 8, 3);
            b.BorderThickness = new Thickness(1);
            b.VerticalAlignment = VerticalAlignment.Center;

            string textBrush = "TextMuted";
            if (!string.IsNullOrEmpty(bgHex))
            {
                SolidColorBrush br = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex));
                br.Freeze();
                b.Background = br;
                b.BorderBrush = Brushes.Transparent;
                textBrush = fgResourceKey;
            }
            else if (fgResourceKey == "AccentBrush" || fgResourceKey == "CyanBrush")
            {
                b.SetResourceReference(Border.BackgroundProperty, "AccentTint");
                b.SetResourceReference(Border.BorderBrushProperty, "AccentEdge");
                textBrush = "AccentBrush";
            }
            else if (fgResourceKey == "RoseBrush")
            {
                b.SetResourceReference(Border.BackgroundProperty, "RoseTint");
                b.SetResourceReference(Border.BorderBrushProperty, "RoseEdge");
                textBrush = "RoseBrush";
            }
            else
            {
                b.SetResourceReference(Border.BackgroundProperty, "NeutralTint");
                b.SetResourceReference(Border.BorderBrushProperty, "NeutralEdge");
                textBrush = "TextMuted";
            }

            TextBlock tb = new TextBlock();
            tb.Text = text ?? "";
            tb.FontSize = 11;
            tb.FontWeight = FontWeights.Medium;
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.SetResourceReference(TextBlock.ForegroundProperty, textBrush);
            b.Child = tb;
            return b;
        }

        public static void SetButtonVariant(Button btn, string variant)
        {
            if (btn == null) return;
            if (variant == "primary" || variant == "success")
            {
                btn.SetResourceReference(Button.BackgroundProperty, "AccentBrush");
                btn.SetResourceReference(Button.ForegroundProperty, "AccentTextBrush");
                btn.SetResourceReference(Button.BorderBrushProperty, "AccentBrush");
                btn.FontWeight = FontWeights.SemiBold;
            }
            else if (variant == "danger")
            {
                btn.SetResourceReference(Button.BackgroundProperty, "BgElevated");
                btn.SetResourceReference(Button.ForegroundProperty, "TextMain");
                btn.SetResourceReference(Button.BorderBrushProperty, "BorderAccent");
                btn.FontWeight = FontWeights.Normal;
            }
            else
            {
                btn.SetResourceReference(Button.BackgroundProperty, "BgElevated");
                btn.SetResourceReference(Button.ForegroundProperty, "TextMain");
                btn.SetResourceReference(Button.BorderBrushProperty, "BorderBrush");
                btn.FontWeight = FontWeights.Normal;
            }
        }

        public static Button ActionButton(string label, RoutedEventHandler onClick, string variant = "secondary", double fontSize = 12.5)
        {
            Button btn = new Button();
            btn.Content = label;
            btn.FontSize = fontSize;
            btn.Cursor = Cursors.Hand;
            btn.Padding = new Thickness(14, 7, 14, 7);
            btn.BorderThickness = new Thickness(1);
            btn.VerticalAlignment = VerticalAlignment.Center;

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("BorderAccent"), "bd"));
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.90));
            tpl.Triggers.Add(hover);

            Trigger pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.76));
            tpl.Triggers.Add(pressed);

            Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            tpl.Triggers.Add(disabled);

            btn.Template = tpl;
            SetButtonVariant(btn, variant);

            if (onClick != null) btn.Click += onClick;
            return btn;
        }

        // Exact Windows 10/11 ToggleSwitch (44x20 pill, fills with exact Windows Accent Color when ON)
        public static CheckBox ToggleSwitch(bool isChecked, Action<bool> onChanged)
        {
            CheckBox cb = new CheckBox();
            cb.IsChecked = isChecked;
            cb.Cursor = Cursors.Hand;
            cb.VerticalAlignment = VerticalAlignment.Center;

            ControlTemplate tpl = new ControlTemplate(typeof(CheckBox));
            FrameworkElementFactory track = new FrameworkElementFactory(typeof(Border));
            track.Name = "track";
            track.SetValue(FrameworkElement.WidthProperty, 42.0);
            track.SetValue(FrameworkElement.HeightProperty, 20.0);
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            track.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
            track.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            track.SetResourceReference(Border.BorderBrushProperty, "TextMuted");

            FrameworkElementFactory knob = new FrameworkElementFactory(typeof(Border));
            knob.Name = "knob";
            knob.SetValue(FrameworkElement.WidthProperty, 11.0);
            knob.SetValue(FrameworkElement.HeightProperty, 11.0);
            knob.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            knob.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            knob.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));
            knob.SetResourceReference(Border.BackgroundProperty, "TextMain");

            track.AppendChild(knob);
            tpl.VisualTree = track;

            Trigger checkedTrig = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBrush"), "track"));
            checkedTrig.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "track"));
            checkedTrig.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "knob"));
            checkedTrig.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 3, 0), "knob"));
            checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentTextBrush"), "knob"));
            tpl.Triggers.Add(checkedTrig);

            Trigger disTrig = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disTrig.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            tpl.Triggers.Add(disTrig);

            cb.Template = tpl;

            if (onChanged != null)
            {
                cb.Click += delegate { onChanged(cb.IsChecked == true); };
            }
            return cb;
        }

        public static ProgressBar StyledProgressBar(double value = 0, double max = 100, double height = 5, string fillResourceKey = "AccentBrush")
        {
            ProgressBar pb = new ProgressBar();
            pb.Minimum = 0;
            pb.Maximum = max;
            pb.Value = Math.Max(0, Math.Min(max, value));
            pb.Height = height;
            pb.BorderThickness = new Thickness(0);
            pb.SetResourceReference(ProgressBar.BackgroundProperty, "BorderBrush");
            pb.SetResourceReference(ProgressBar.ForegroundProperty, "AccentBrush");
            return pb;
        }

        public static Grid ScoreGauge(out System.Windows.Shapes.Path arcPath, out TextBlock scoreNum, out TextBlock potText)
        {
            Grid g = new Grid { Width = 124, Height = 124 };

            Ellipse bgTrack = new Ellipse { Width = 112, Height = 112, StrokeThickness = 7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            bgTrack.SetResourceReference(Shape.StrokeProperty, "BorderBrush");
            g.Children.Add(bgTrack);

            arcPath = new System.Windows.Shapes.Path { StrokeThickness = 7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            arcPath.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            g.Children.Add(arcPath);

            StackPanel center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextBlock topLbl = DimText("SCORE", 9.5);
            topLbl.FontWeight = FontWeights.SemiBold;
            topLbl.HorizontalAlignment = HorizontalAlignment.Center;
            scoreNum = new TextBlock { Text = "--", FontSize = 32, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -2, 0, -2) };
            scoreNum.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            potText = DimText("de 100", 10.5);
            potText.HorizontalAlignment = HorizontalAlignment.Center;

            center.Children.Add(topLbl);
            center.Children.Add(scoreNum);
            center.Children.Add(potText);
            g.Children.Add(center);
            return g;
        }

        public static void UpdateScoreGauge(System.Windows.Shapes.Path arcPath, TextBlock scoreNum, int score)
        {
            int clamped = Math.Max(0, Math.Min(100, score));
            arcPath.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            scoreNum.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            scoreNum.Text = clamped.ToString();

            double cx = 62, cy = 62, r = 52.5;
            double angle = (clamped / 100.0) * 359.5;
            if (angle < 1) { arcPath.Data = null; return; }
            double startRad = -Math.PI / 2.0;
            double endRad = startRad + angle * Math.PI / 180.0;
            Point startPt = new Point(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
            Point endPt = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));

            PathFigure fig = new PathFigure { StartPoint = startPt, IsClosed = false };
            fig.Segments.Add(new ArcSegment(endPt, new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true));
            PathGeometry geo = new PathGeometry();
            geo.Figures.Add(fig);
            arcPath.Data = geo;
        }

        public static Grid MetricTile(string label, out TextBlock valueBlock, out TextBlock subBlock, string accentKey = "TextMain")
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock lbl = MutedText(label, 12);
            lbl.FontWeight = FontWeights.Normal;
            Grid.SetRow(lbl, 0);

            valueBlock = new TextBlock();
            valueBlock.Text = "—";
            valueBlock.FontSize = 24;
            valueBlock.FontWeight = FontWeights.SemiBold;
            valueBlock.Margin = new Thickness(0, 4, 0, 2);
            valueBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            Grid.SetRow(valueBlock, 1);

            subBlock = DimText("", 11.5);
            Grid.SetRow(subBlock, 2);

            g.Children.Add(lbl);
            g.Children.Add(valueBlock);
            g.Children.Add(subBlock);
            return g;
        }

        public static Canvas SparklineCanvas(List<double> history, string strokeKey, double width, double height)
        {
            Canvas cv = new Canvas();
            cv.Width = width;
            cv.Height = height;
            cv.ClipToBounds = true;
            UpdateSparkline(cv, history, "AccentBrush");
            return cv;
        }

        public static void UpdateSparkline(Canvas cv, List<double> history, string strokeKey)
        {
            cv.Children.Clear();
            double w = cv.ActualWidth > 10 ? cv.ActualWidth : (double.IsNaN(cv.Width) ? 240 : cv.Width);
            double h = cv.ActualHeight > 10 ? cv.ActualHeight : (double.IsNaN(cv.Height) ? 44 : cv.Height);
            if (history == null || history.Count < 2) return;

            Line mid = new Line { X1 = 0, X2 = w, Y1 = h * 0.5, Y2 = h * 0.5, StrokeThickness = 1, Opacity = 0.22, StrokeDashArray = new DoubleCollection(new double[] { 3, 3 }) };
            mid.SetResourceReference(Shape.StrokeProperty, "BorderAccent");
            cv.Children.Add(mid);

            Polyline line = new Polyline();
            line.StrokeThickness = 2;
            line.StrokeLineJoin = PenLineJoin.Round;
            line.SetResourceReference(Shape.StrokeProperty, "AccentBrush");

            Polygon fill = new Polygon();
            fill.Opacity = 0.16;
            fill.SetResourceReference(Shape.FillProperty, "AccentBrush");

            PointCollection pts = new PointCollection();
            PointCollection fillPts = new PointCollection();
            fillPts.Add(new Point(0, h));

            double step = w / Math.Max(1, history.Count - 1);
            for (int i = 0; i < history.Count; i++)
            {
                double val = Math.Max(0, Math.Min(100, history[i]));
                double x = i * step;
                double y = h - (val / 100.0) * (h - 6) - 3;
                pts.Add(new Point(x, y));
                fillPts.Add(new Point(x, y));
            }
            fillPts.Add(new Point(w, h));
            line.Points = pts;
            fill.Points = fillPts;

            cv.Children.Add(fill);
            cv.Children.Add(line);
        }

        public static void ShowInfoDialog(Window owner, string title, string contentText)
        {
            Window dlg = new Window();
            dlg.Title = title;
            dlg.Width = 640;
            dlg.Height = 460;
            dlg.WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            if (owner != null) dlg.Owner = owner;
            dlg.Resources.MergedDictionaries.Add(ThemePalette.Resources);
            dlg.SetResourceReference(Window.BackgroundProperty, "BgDeep");
            dlg.Loaded += delegate { ThemePalette.ApplyWindowDarkTitleBar(dlg); };

            DockPanel dp = new DockPanel { Margin = new Thickness(16) };

            StackPanel bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            Button copyBtn = ActionButton("Copiar Texto", delegate { try { Clipboard.SetText(contentText ?? ""); } catch { } }, "secondary");
            copyBtn.Margin = new Thickness(0, 0, 8, 0);
            Button closeBtn = ActionButton("Fechar", delegate { dlg.Close(); }, "primary");
            bottom.Children.Add(copyBtn);
            bottom.Children.Add(closeBtn);
            DockPanel.SetDock(bottom, Dock.Bottom);
            dp.Children.Add(bottom);

            TextBox tb = new TextBox();
            tb.Text = contentText ?? "";
            tb.IsReadOnly = true;
            tb.AcceptsReturn = true;
            tb.TextWrapping = TextWrapping.Wrap;
            tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            tb.FontFamily = MonoFont;
            tb.FontSize = 12;
            dp.Children.Add(tb);

            dlg.Content = dp;
            dlg.ShowDialog();
        }

        public static void PlayStereoFootstepTest(string side)
        {
            try
            {
                int sampleRate = 44100;
                double totalSec = 0.85;
                int totalSamples = (int)(sampleRate * totalSec);
                short[] pcm = new short[totalSamples * 2];
                Random rng = new Random(1337);

                double gainL = (side == "left") ? 1.0 : (side == "right" ? 0.12 : 0.85);
                double gainR = (side == "right") ? 1.0 : (side == "left" ? 0.12 : 0.85);

                double[] stepStarts = new double[] { 0.05, 0.42 };
                for (int s = 0; s < stepStarts.Length; s++)
                {
                    int startIdx = (int)(stepStarts[s] * sampleRate);
                    int durSamples = (int)(0.16 * sampleRate);
                    for (int i = 0; i < durSamples && (startIdx + i) < totalSamples; i++)
                    {
                        double t = i / (double)sampleRate;
                        double env = Math.Exp(-t * 32.0) * (1.0 - Math.Exp(-t * 450.0));
                        double thump = Math.Sin(2.0 * Math.PI * 135.0 * t) * Math.Exp(-t * 45.0) * 0.45;
                        double presence = (Math.Sin(2.0 * Math.PI * 2450.0 * t) * 0.35 + Math.Sin(2.0 * Math.PI * 3650.0 * t) * 0.25);
                        double grit = (rng.NextDouble() * 2.0 - 1.0) * 0.35;
                        double sig = (thump + presence + grit) * env * 0.72;

                        int idx = (startIdx + i) * 2;
                        double l = pcm[idx] / 32767.0 + sig * gainL;
                        double r = pcm[idx + 1] / 32767.0 + sig * gainR;
                        pcm[idx] = (short)(Math.Max(-1.0, Math.Min(1.0, l)) * 32767);
                        pcm[idx + 1] = (short)(Math.Max(-1.0, Math.Min(1.0, r)) * 32767);
                    }
                }

                using (MemoryStream ms = new MemoryStream())
                using (BinaryWriter bw = new BinaryWriter(ms))
                {
                    int dataBytes = pcm.Length * 2;
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + dataBytes);
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                    bw.Write(16);
                    bw.Write((short)1);
                    bw.Write((short)2);
                    bw.Write(sampleRate);
                    bw.Write(sampleRate * 4);
                    bw.Write((short)4);
                    bw.Write((short)16);
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                    bw.Write(dataBytes);
                    for (int i = 0; i < pcm.Length; i++) bw.Write(pcm[i]);
                    bw.Flush();
                    ms.Position = 0;
                    using (SoundPlayer sp = new SoundPlayer(ms))
                    {
                        sp.PlaySync();
                    }
                }
            }
            catch { }
        }
    }
}
