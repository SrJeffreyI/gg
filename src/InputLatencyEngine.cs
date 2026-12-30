using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VeloxOptimizer
{
    public static class InputLatencyEngine
    {
        [DllImport("ntdll.dll", SetLastError = true)]
        private static extern int NtQueryTimerResolution(out uint minimumResolution, out uint maximumResolution, out uint currentResolution);

        [DllImport("ntdll.dll", SetLastError = true)]
        private static extern int NtSetTimerResolution(uint desiredResolution, bool setResolution, out uint currentResolution);

        private static bool _timerBoostActive = false;

        // MarkC 1:1 linear curve bytes (100% DPI linear zero-acceleration)
        private static readonly byte[] LinearMouseXCurve = new byte[] {
            0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
            0xC0,0xCC,0x0C,0x00,0x00,0x00,0x00,0x00,
            0x80,0x99,0x19,0x00,0x00,0x00,0x00,0x00,
            0x40,0x66,0x26,0x00,0x00,0x00,0x00,0x00,
            0x00,0x33,0x33,0x00,0x00,0x00,0x00,0x00
        };

        private static readonly byte[] LinearMouseYCurve = new byte[] {
            0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
            0x00,0x00,0x38,0x00,0x00,0x00,0x00,0x00,
            0x00,0x00,0x70,0x00,0x00,0x00,0x00,0x00,
            0x00,0x00,0xA8,0x00,0x00,0x00,0x00,0x00,
            0x00,0x00,0xE0,0x00,0x00,0x00,0x00,0x00
        };

        public static TimerResolutionInfo GetTimerResolution()
        {
            TimerResolutionInfo info = new TimerResolutionInfo();
            info.BoostActive = _timerBoostActive;
            try
            {
                uint minR, maxR, curR;
                if (NtQueryTimerResolution(out minR, out maxR, out curR) == 0)
                {
                    info.MinMs = Math.Round(minR / 10000.0, 3);
                    info.MaxMs = Math.Round(maxR / 10000.0, 3);
                    info.CurrentMs = Math.Round(curR / 10000.0, 3);
                }
            }
            catch
            {
                info.MinMs = 15.625;
                info.MaxMs = 0.5;
                info.CurrentMs = 15.625;
            }
            return info;
        }

        public static ActionResult SetTimerBoost(bool enable)
        {
            try
            {
                uint curR;
                if (enable)
                {
                    NtSetTimerResolution(5000, true, out curR); // 0.5 ms
                    _timerBoostActive = true;
                    AuditLogger.Log("TIMER_RES", "0.5ms", "Timer Resolution travado em ~" + Math.Round(curR / 10000.0, 2) + " ms", true);
                    return ActionResult.Ok("Timer Resolution otimizado para ~" + Math.Round(curR / 10000.0, 2) + " ms (ativo enquanto o gg estiver aberto)!", GetTimerResolution());
                }
                else
                {
                    NtSetTimerResolution(5000, false, out curR);
                    _timerBoostActive = false;
                    AuditLogger.Log("TIMER_RES", "Padrão", "Timer Resolution restaurado ao gerenciamento dinâmico", true);
                    return ActionResult.Ok("Timer Resolution restaurado ao padrão do Windows.", GetTimerResolution());
                }
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao ajustar Timer Resolution: " + ex.Message);
            }
        }

        public static InputStatusResponse GetInputStatus(HardwareProfile hw)
        {
            InputStatusResponse resp = new InputStatusResponse();
            resp.Timer = GetTimerResolution();
            resp.ActivePowerPlan = hw != null && hw.Os != null ? hw.Os.ActivePowerPlanName : "Padrão";
            resp.Tweaks = GetInputTweaks(hw);
            int applied = 0;
            foreach (TweakItem t in resp.Tweaks) if (t.IsApplied) applied++;
            resp.AppliedCount = applied;
            resp.TotalCount = resp.Tweaks.Count;
            return resp;
        }

        public static List<TweakItem> GetInputTweaks(HardwareProfile hw)
        {
            List<TweakItem> list = new List<TweakItem>();
            bool isLaptop = hw != null && hw.IsLaptop;

            // 1. Raw 1:1 Mouse (No Acceleration)
            bool rawMouse = HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "1") == "0";
            list.Add(MakeTweak("input_mouse_raw", "Mira Raw 1:1 (Sem Aceleração de Mouse)", "Mouse",
                "Desliga 'Aprimorar precisão do ponteiro' e zera os thresholds de aceleração do Windows para resposta 100% linear.",
                @"HKCU\Control Panel\Mouse -> MouseSpeed=0, MouseThreshold1=0, MouseThreshold2=0",
                "Mira 1:1", "Seguro", false, rawMouse, true,
                "Essencial para qualquer jogo FPS/competitivo: elimina aceleração imprevisível do cursor.",
                rawMouse ? "Raw 1:1 Ativo" : "Aceleração Ligada"));

            // 2. Windows Pointer Sensitivity 6/11 (10/20) + MarkC Linear Curve
            string sens = HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSensitivity", "10");
            bool sens1to1 = sens == "10" && IsLinearMouseCurveApplied();
            list.Add(MakeTweak("input_mouse_6_11", "Escala 6/11 (1:1) + Curva Linear MarkC", "Mouse",
                "Define a sensibilidade do Windows em 6/11 (valor 10 — sem pulo de pixels) e aplica curva linear 1:1 (MarkC) para jogos antigos sem Raw Input.",
                @"HKCU\Control Panel\Mouse -> MouseSensitivity=10 + SmoothMouseXCurve/YCurve (1:1)",
                "Zero Pixel Skip", "Seguro", false, sens1to1, true,
                "Evita interpolação de pixels pelo Windows (ajuste sua sensibilidade pelo DPI do mouse e dentro do jogo).",
                "Sensibilidade Windows: " + sens + "/20" + (IsLinearMouseCurveApplied() ? " (MarkC 1:1)" : "")));

            // 3. USB Selective Suspend OFF
            bool usbSuspendedOff = IsUsbSelectiveSuspendDisabled();
            list.Add(MakeTweak("input_usb_suspend", "Desativar Suspensão Seletiva USB (AC/Energia)", "USB & Energia",
                "Impede o Windows de colocar portas USB (mouse, teclado e dongles 2.4GHz) em modo de economia de energia, eliminando travadinhas e atrasos ao acordar.",
                "powercfg /setacvalueindex SCHEME_CURRENT 2a737441... 48e6b7a6... 0",
                "-Stutter USB", "Seguro", true, usbSuspendedOff, true,
                isLaptop ? "Aplicado na tomada (AC) preservando economia quando estiver na bateria." : "Um dos ajustes mais eficazes para periféricos USB 1000Hz–8000Hz em Desktop.",
                usbSuspendedOff ? "Desativada (USB 100% Ativo)" : "Suspensão Ativa"));

            // 4. Keyboard Fast Repeat Delay & Speed
            string kDelay = HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Keyboard", "KeyboardDelay", "1");
            string kSpeed = HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Keyboard", "KeyboardSpeed", "31");
            bool kFast = kDelay == "0" && kSpeed == "31";
            list.Add(MakeTweak("input_kbd_repeat", "Resposta Rápida do Teclado (Delay Mínimo + Taxa Máxima)", "Teclado",
                "Configura o menor atraso de repetição (KeyboardDelay=0) e a taxa máxima de repetição de teclas (KeyboardSpeed=31) no Windows.",
                @"HKCU\Control Panel\Keyboard -> KeyboardDelay=0, KeyboardSpeed=31",
                "+Agilidade Teclas", "Seguro", false, kFast, true,
                "Melhora responsividade em strafe, atalhos rápidos e digitação instantânea.",
                string.Format("Delay={0} | Velocidade={1}/31", kDelay, kSpeed)));

            // 5. Disable Accessibility Keyboard Hooks (Sticky/Filter/Toggle Keys)
            bool accOff = IsAccessibilityKeysDisabled();
            list.Add(MakeTweak("input_acc_keys", "Desativar Teclas de Aderência, Filtro e Alternância", "Teclado",
                "Remove interceptadores de acessibilidade do teclado (Shift 5x, FilterKeys, ToggleKeys) que adicionam verificação extra em pressionamentos e podem minimizar o jogo.",
                @"HKCU\Control Panel\Accessibility\{StickyKeys,Keyboard Response,ToggleKeys} -> Flags=506/122/58",
                "-Hook Teclado", "Seguro", false, accOff, true,
                "Evita popups acidentais no meio de partidas e limpa ganchos de teclado do sistema.",
                accOff ? "Desativadas (Limpo)" : "Padrão Windows"));

            // 6. Fullscreen Exclusive / DWM Latency Bypass (Global FSE)
            bool fseBypass = HardwareScanner.ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 0) == 2 &&
                             HardwareScanner.ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 0) == 1;
            list.Add(MakeTweak("input_fse_bypass", "Priorizar Tela Cheia Exclusiva (Reduz Latência DWM)", "Input Lag Vídeo",
                "Instruí o Windows a respeitar o modo Fullscreen Exclusivo (reduzindo 1 a 2 quadros de atraso do compositor DWM em jogos DirectX 11).",
                @"HKCU\System\GameConfigStore -> GameDVR_FSEBehaviorMode=2, GameDVR_DXGIHonorFSEWindowsCompatible=1",
                "-1 a 2 Frames Lag", "Seguro", false, fseBypass, true,
                "Especialmente eficaz no Windows 10 para reduzir input lag visual de mouse/teclado.",
                fseBypass ? "Tela Cheia Exclusiva Priorizada" : "Padrão DWM"));

            // 7. Disable USB HID Idle Power Management
            bool hidAwake = IsHidPowerSavingDisabled();
            list.Add(MakeTweak("input_hid_power", "Impedir Economia de Energia em Periféricos USB/HID", "USB & Energia",
                "Desativa o estado de suspensão D3 (EnhancedPowerManagementEnabled=0) nos registros de controladores HID (mouse/teclado), mantendo polling rate constante.",
                @"HKLM\SYSTEM\CurrentControlSet\Enum\USB\...\Device Parameters -> EnhancedPowerManagementEnabled=0",
                "Polling Estável", "Moderado", true, hidAwake, !isLaptop,
                "Mantém dongles sem fio e mouses de alta taxa (1000Hz–4000Hz) sem quedas de polling.",
                hidAwake ? "Economia Desativada" : "Padrão Windows"));

            // 8. Mouse & Keyboard Data Queue Size (Advanced, Safe value 32)
            int mQueue = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize", 100);
            int kQueue = HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\kbdclass\Parameters", "KeyboardDataQueueSize", 100);
            bool queueTuned = mQueue > 0 && mQueue <= 36 && kQueue > 0 && kQueue <= 36;
            list.Add(MakeTweak("input_queue_size", "Buffer de Fila Mouse & Teclado (32 Pacotes — Avançado)", "Avançado",
                "Reduz o buffer interno de fila de pacotes HID de 100 para 32 (valor seguro que evita perda de cliques mesmo em 1000Hz–4000Hz). Requer reinicialização.",
                @"HKLM\SYSTEM\CurrentControlSet\Services\{mouclass,kbdclass}\Parameters -> DataQueueSize = 32 (0x20)",
                "Buffer Curto", "Avançado", true, queueTuned, false,
                "Opcional/Avançado: nunca usamos valores perigosos (<16). Se notar cliques perdidos em 8000Hz, basta reverter aqui.",
                string.Format("Mouse={0} | Teclado={1}", mQueue, kQueue)));

            return list;
        }

        public static ActionResult ApplyInputTweak(string id, bool enable)
        {
            try
            {
                switch (id)
                {
                    case "input_mouse_raw":
                        SetRegString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", enable ? "0" : "1", "1");
                        SetRegString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", enable ? "0" : "6", "6");
                        SetRegString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", enable ? "0" : "10", "10");
                        AuditLogger.Log(enable ? "INPUT_ON" : "INPUT_OFF", id, "Mira Raw 1:1 (MouseSpeed=" + (enable ? "0" : "1") + ")", true);
                        return ActionResult.Ok(enable ? "Aceleração de mouse desativada (Mira Raw 1:1)!" : "Aceleração de mouse restaurada.");

                    case "input_mouse_6_11":
                        SetRegString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSensitivity", "10", "10");
                        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Control Panel\Mouse"))
                        {
                            if (enable)
                            {
                                k.SetValue("SmoothMouseXCurve", LinearMouseXCurve, RegistryValueKind.Binary);
                                k.SetValue("SmoothMouseYCurve", LinearMouseYCurve, RegistryValueKind.Binary);
                            }
                            else
                            {
                                byte[] defX = new byte[] { 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00, 0x15,0x6e,0x00,0x00,0x00,0x00,0x00,0x00, 0x00,0x40,0x01,0x00,0x00,0x00,0x00,0x00, 0x29,0xdc,0x03,0x00,0x00,0x00,0x00,0x00, 0x00,0x00,0x28,0x00,0x00,0x00,0x00,0x00 };
                                byte[] defY = new byte[] { 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00, 0xfd,0x11,0x01,0x00,0x00,0x00,0x00,0x00, 0x00,0x24,0x04,0x00,0x00,0x00,0x00,0x00, 0x00,0xfc,0x12,0x00,0x00,0x00,0x00,0x00, 0x00,0xc0,0xbb,0x01,0x00,0x00,0x00,0x00 };
                                k.SetValue("SmoothMouseXCurve", defX, RegistryValueKind.Binary);
                                k.SetValue("SmoothMouseYCurve", defY, RegistryValueKind.Binary);
                            }
                        }
                        AuditLogger.Log(enable ? "INPUT_ON" : "INPUT_OFF", id, "Sensibilidade 6/11 + Curva MarkC 1:1", true);
                        return ActionResult.Ok(enable ? "Sensibilidade 6/11 e Curva Linear MarkC 1:1 aplicadas! (Reinicie a sessão para efeito completo)" : "Curva padrão do Windows restaurada.");

                    case "input_usb_suspend":
                        RequireAdmin();
                        string o1, o2;
                        int val = enable ? 0 : 1;
                        CommandRunner.RunWithExitCode("powercfg", string.Format("/setacvalueindex SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 {0}", val), 5000, out o1);
                        CommandRunner.RunWithExitCode("powercfg", "/setactive SCHEME_CURRENT", 5000, out o2);
                        AuditLogger.Log(enable ? "INPUT_ON" : "INPUT_OFF", id, "USB Selective Suspend AC=" + val, true);
                        return ActionResult.Ok(enable ? "Suspensão Seletiva USB desativada no plano de energia atual!" : "Suspensão Seletiva USB restaurada.");

                    case "input_kbd_repeat":
                        SetRegString(Registry.CurrentUser, @"Control Panel\Keyboard", "KeyboardDelay", enable ? "0" : "1", "1");
                        SetRegString(Registry.CurrentUser, @"Control Panel\Keyboard", "KeyboardSpeed", enable ? "31" : "25", "25");
                        AuditLogger.Log(enable ? "INPUT_ON" : "INPUT_OFF", id, "KeyboardDelay=" + (enable ? "0" : "1") + ", Speed=" + (enable ? "31" : "25"), true);
                        return ActionResult.Ok(enable ? "Resposta rápida do teclado aplicada (Delay 0 / Velocidade 31)!" : "Repetição padrão do teclado restaurada.");

                    case "input_acc_keys":
                        SetRegString(Registry.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", enable ? "506" : "510", "510");
                        SetRegString(Registry.CurrentUser, @"Control Panel\Accessibility\Keyboard Response", "Flags", enable ? "122" : "126", "126");
                        SetRegString(Registry.CurrentUser, @"Control Panel\Accessibility\ToggleKeys", "Flags", enable ? "58" : "62", "62");
                        AuditLogger.Log(enable ? "INPUT_ON" : "INPUT_OFF", id, "Accessibility Keyboard Hooks=" + (enable ? "OFF" : "ON"), true);
                        return ActionResult.Ok(enable ? "Teclas de Aderência, Filtro e Alternância desativadas!" : "Atalhos de acessibilidade restaurados.");

                    case "input_fse_bypass":
                        SetRegDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", enable ? 2 : 0, 0);
                        SetRegDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", enable ? 1 : 0, 0);
                        SetRegDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", enable ? 1 : 0, 0);
                        AuditLogger.Log(enable ? "INPUT_ON" : "INPUT_OFF", id, "FSE DWM Bypass=" + (enable ? "ON" : "OFF"), true);
                        return ActionResult.Ok(enable ? "Modo Tela Cheia Exclusiva priorizado (menor latência DWM)!" : "Comportamento padrão DWM restaurado.");

                    case "input_hid_power":
                        RequireAdmin();
                        int updated = SetUsbHidPowerSaving(!enable);
                        AuditLogger.Log(enable ? "INPUT_ON" : "INPUT_OFF", id, "USB HID EnhancedPowerManagement atualizado em " + updated + " dispositivos", true);
                        return ActionResult.Ok(enable
                            ? string.Format("Economia de energia USB/HID desativada em {0} entradas de dispositivos! (Reinicie para aplicar no driver)", updated)
                            : string.Format("Economia de energia USB/HID restaurada em {0} entradas.", updated));

                    case "input_queue_size":
                        RequireAdmin();
                        if (enable)
                        {
                            SetRegDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize", 32, 100);
                            SetRegDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\kbdclass\Parameters", "KeyboardDataQueueSize", 32, 100);
                        }
                        else
                        {
                            SetRegDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize", 100, 100);
                            SetRegDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\kbdclass\Parameters", "KeyboardDataQueueSize", 100, 100);
                        }
                        AuditLogger.Log(enable ? "INPUT_ON" : "INPUT_OFF", id, "Mouse/Kbd DataQueueSize=" + (enable ? "32" : "100"), true);
                        return ActionResult.Ok(enable ? "Buffer de fila Mouse & Teclado ajustado para 32 pacotes (reinicie o PC para ativar)!" : "Buffer restaurado ao padrão (100).");

                    default:
                        return ActionResult.Fail("Otimização de input não encontrada: " + id);
                }
            }
            catch (UnauthorizedAccessException)
            {
                return ActionResult.Fail("Este ajuste exige Modo Administrador. Clique em 'Elevar para Admin' no topo.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao aplicar ajuste de input: " + ex.Message);
            }
        }

        public static ActionResult ApplyZeroInputLagPack(HardwareProfile hw)
        {
            List<TweakItem> tweaks = GetInputTweaks(hw);
            bool isAdmin = HardwareScanner.IsRunningAsAdmin();
            int applied = 0;
            int skippedAdmin = 0;
            foreach (TweakItem t in tweaks)
            {
                if (t.Safety != "Seguro" || t.IsApplied) continue;
                if (t.RequiresAdmin && !isAdmin) { skippedAdmin++; continue; }
                ActionResult r = ApplyInputTweak(t.Id, true);
                if (r.Success) applied++;
            }
            if (applied == 0 && skippedAdmin > 0)
                return ActionResult.Fail("Ajustes USB exigem Modo Administrador. Clique em 'Elevar para Admin' no topo.");
            return ActionResult.Ok(string.Format("Pacote Zero Input Lag aplicado! {0} otimizações seguras de Mouse, Teclado e USB ativadas.", applied));
        }

        private static bool IsLinearMouseCurveApplied()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse"))
                {
                    if (k == null) return false;
                    byte[] x = k.GetValue("SmoothMouseXCurve") as byte[];
                    if (x == null || x.Length != LinearMouseXCurve.Length) return false;
                    for (int i = 0; i < x.Length; i++) if (x[i] != LinearMouseXCurve[i]) return false;
                    return true;
                }
            }
            catch { return false; }
        }

        private static bool IsUsbSelectiveSuspendDisabled()
        {
            int val = HardwareScanner.ReadPowerSettingAcValue("2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
            return val == 0;
        }

        private static bool IsAccessibilityKeysDisabled()
        {
            string s = HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", "510");
            string f = HardwareScanner.ReadString(Registry.CurrentUser, @"Control Panel\Accessibility\Keyboard Response", "Flags", "126");
            return s == "506" && f == "122";
        }

        private static bool IsHidPowerSavingDisabled()
        {
            return HardwareScanner.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\HidUsb\Parameters", "VeloxHidPowerDisabled", 0) == 1;
        }

        private static int SetUsbHidPowerSaving(bool allowPowerSaving)
        {
            int count = 0;
            int val = allowPowerSaving ? 1 : 0;
            try
            {
                using (RegistryKey usbRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB"))
                {
                    if (usbRoot != null)
                    {
                        foreach (string vidPid in usbRoot.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey devKey = usbRoot.OpenSubKey(vidPid))
                                {
                                    if (devKey == null) continue;
                                    foreach (string inst in devKey.GetSubKeyNames())
                                    {
                                        try
                                        {
                                            using (RegistryKey dp = devKey.OpenSubKey(inst + @"\Device Parameters", true))
                                            {
                                                if (dp == null) continue;
                                                if (dp.GetValue("EnhancedPowerManagementEnabled") != null)
                                                {
                                                    dp.SetValue("EnhancedPowerManagementEnabled", val, RegistryValueKind.DWord);
                                                    count++;
                                                }
                                            }
                                        }
                                        catch { }
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                SetRegDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\HidUsb\Parameters", "VeloxHidPowerDisabled", allowPowerSaving ? 0 : 1, 0);
            }
            catch { }
            return count;
        }

        private static void RequireAdmin()
        {
            if (!HardwareScanner.IsRunningAsAdmin())
                throw new UnauthorizedAccessException("Admin required");
        }

        private static void SetRegDword(RegistryKey root, string path, string name, int value, int def)
        {
            int old = HardwareScanner.ReadDword(root, path, name, def);
            BackupStore.SaveOriginalIfAbsent(root.Name + "\\" + path + "\\" + name, old.ToString());
            using (RegistryKey k = root.CreateSubKey(path)) k.SetValue(name, value, RegistryValueKind.DWord);
        }

        private static void SetRegString(RegistryKey root, string path, string name, string value, string def)
        {
            string old = HardwareScanner.ReadString(root, path, name, def);
            BackupStore.SaveOriginalIfAbsent(root.Name + "\\" + path + "\\" + name, old);
            using (RegistryKey k = root.CreateSubKey(path)) k.SetValue(name, value, RegistryValueKind.String);
        }

        private static TweakItem MakeTweak(string id, string name, string cat, string desc, string tech, string impact, string safety, bool admin, bool applied, bool rec, string note, string cur)
        {
            TweakItem t = new TweakItem();
            t.Id = id; t.Name = name; t.Category = cat; t.Description = desc; t.TechnicalDetails = tech;
            t.ImpactTag = impact; t.Safety = safety; t.RequiresAdmin = admin; t.IsApplied = applied;
            t.RecommendedForSetup = rec; t.SetupNote = note; t.CurrentValueText = cur;
            return t;
        }
    }
}

