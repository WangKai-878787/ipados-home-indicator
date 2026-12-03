using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 外观/图形环境探测：把“透明或 backdrop 可能失效”“界面卡顿”的每一项都读成实际值。
    /// 供窗口决定透明还是纯色兜底，也供设置页展示判定结果。
    /// 读不到的项明确写“无法读取”，不做推断。
    /// </summary>
    public sealed class AppearanceProbe
    {
        public string TransparencyRaw = "无法读取";
        public bool? TransparencyEnabled;
        public bool HighContrast;
        public bool DwmComposition;
        public int DwmHr;
        public bool RemoteSession;
        public int SessionId = -1;
        public bool DisableHwAccel;
        public string HwAccelRaw = "无法读取";
        public int OsMajor;
        public int OsMinor;
        public int OsBuild;
        public string OsVersion = "无法读取";
        public string DpiAwareness = "无法读取";
        public int Dpi;
        public int MonitorCount;
        public bool OnPrimaryMonitor = true;
        public string GpuName = "";
        public string GpuDriver = "";
        public string D3DHardware = "无法验证";
        public string D3DWarp = "无法验证";
        public string UiEffectsRaw = "无法读取";
        public bool? UiEffectsEnabled;
        public string AdvancedEffectsRaw = "无法读取";
        public bool? AdvancedEffectsEnabled;
        public string AnimationsRaw = "无法读取";
        public bool? AnimationsEnabled;
        public string AppsTheme = "无法读取";
        public string WasdkVersion = "无法读取";
        public string MicaSupported = "无法读取";
        public string AcrylicSupported = "无法读取";
        public int SystemBackdropType = -1;
        public int AcLineStatus = -1;
        public int BatterySaver = -1;
        public int BatteryPercent = -1;
        public bool ForceSolid;
        public string SolidReason = "";

        private const int SPI_GETHIGHCONTRAST = 0x0042;
        private const int SPI_GETUIEFFECTS = 0x103F;
        private const uint HCF_HIGHCONTRASTON = 0x1;
        private const int SM_CMONITORS = 80;
        private const int SM_REMOTESESSION = 0x1000;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        [StructLayout(LayoutKind.Sequential)]
        private struct HIGHCONTRAST
        {
            public uint cbSize;
            public uint dwFlags;
            public IntPtr lpszDefaultScheme;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct OSVERSIONINFOEXW
        {
            public int dwOSVersionInfoSize;
            public int dwMajorVersion;
            public int dwMinorVersion;
            public int dwBuildNumber;
            public int dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szCSDVersion;
            public ushort wServicePackMajor;
            public ushort wServicePackMinor;
            public ushort wSuiteMask;
            public byte wProductType;
            public byte wReserved;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmIsCompositionEnabled(out bool enabled);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint param, ref HIGHCONTRAST hc, uint winIni);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref OSVERSIONINFOEXW info);

        [DllImport("shcore.dll")]
        private static extern int GetProcessDpiAwareness(IntPtr process, out int awareness);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("kernel32.dll")]
        private static extern bool ProcessIdToSessionId(uint pid, out uint sessionId);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        // D3D11：分别尝试硬件设备与 WARP。硬件创建失败是“这台机器没有可用的 GPU 合成”的硬证据。
        [DllImport("d3d11.dll")]
        private static extern int D3D11CreateDevice(
            IntPtr adapter, int driverType, IntPtr software, uint flags,
            IntPtr featureLevels, uint numFeatureLevels, uint sdkVersion,
            out IntPtr device, out int featureLevel, out IntPtr context);

        public static AppearanceProbe Probe(IntPtr hwnd, bool forceSolid)
        {
            var p = new AppearanceProbe { ForceSolid = forceSolid };

            try
            {
                object v = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "EnableTransparency", null);
                if (v == null)
                {
                    p.TransparencyRaw = "键不存在";
                }
                else
                {
                    int n = Convert.ToInt32(v);
                    p.TransparencyRaw = n.ToString();
                    p.TransparencyEnabled = n != 0;
                }
            }
            catch (Exception ex) { p.TransparencyRaw = "读取失败: " + ex.Message; }

            try
            {
                var hc = new HIGHCONTRAST { cbSize = (uint)Marshal.SizeOf(typeof(HIGHCONTRAST)) };
                if (SystemParametersInfo(SPI_GETHIGHCONTRAST, hc.cbSize, ref hc, 0))
                    p.HighContrast = (hc.dwFlags & HCF_HIGHCONTRASTON) != 0;
            }
            catch { }

            try
            {
                bool enabled;
                p.DwmHr = DwmIsCompositionEnabled(out enabled);
                p.DwmComposition = enabled;
            }
            catch { p.DwmHr = -1; }

            try
            {
                int value = 0;
                if (SystemParametersInfo(SPI_GETUIEFFECTS, 0, ref value, 0))
                {
                    p.UiEffectsRaw = value.ToString();
                    p.UiEffectsEnabled = value != 0;
                }
                else
                {
                    p.UiEffectsRaw = "调用失败";
                }
            }
            catch (Exception ex) { p.UiEffectsRaw = "异常: " + ex.Message; }

            try
            {
                var ui = new Windows.UI.ViewManagement.UISettings();
                p.AdvancedEffectsEnabled = ui.AdvancedEffectsEnabled;
                p.AdvancedEffectsRaw = ui.AdvancedEffectsEnabled ? "1" : "0";
                p.AnimationsEnabled = ui.AnimationsEnabled;
                p.AnimationsRaw = ui.AnimationsEnabled ? "1" : "0";
            }
            catch (Exception ex)
            {
                p.AdvancedEffectsRaw = "异常: " + ex.GetType().Name;
                p.AnimationsRaw = "异常: " + ex.GetType().Name;
            }

            try
            {
                object v = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", null);
                if (v == null) p.AppsTheme = "键不存在";
                else p.AppsTheme = Convert.ToInt32(v) != 0 ? "light" : "dark";
            }
            catch (Exception ex) { p.AppsTheme = "读取失败: " + ex.Message; }

            try
            {
                var asm = typeof(Microsoft.UI.Xaml.Window).Assembly;
                var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(asm.Location);
                p.WasdkVersion = (fvi.FileVersion ?? asm.GetName().Version.ToString()) +
                                 " (" + asm.GetName().Version + ")";
            }
            catch (Exception ex) { p.WasdkVersion = "读取失败: " + ex.GetType().Name; }

            try
            {
                p.MicaSupported = Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported() ? "1" : "0";
            }
            catch (Exception ex) { p.MicaSupported = "异常 " + ex.GetType().Name; }

            try
            {
                p.AcrylicSupported = Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported() ? "1" : "0";
            }
            catch (Exception ex) { p.AcrylicSupported = "异常 " + ex.GetType().Name; }

            try
            {
                Native.SYSTEM_POWER_STATUS sps;
                if (Native.GetSystemPowerStatus(out sps))
                {
                    p.AcLineStatus = sps.ACLineStatus;
                    p.BatterySaver = sps.SystemStatusFlag & 1;
                    p.BatteryPercent = sps.BatteryLifePercent;
                }
            }
            catch { }

            p.SystemBackdropType = ReadSystemBackdropType(hwnd);


            try { p.RemoteSession = GetSystemMetrics(SM_REMOTESESSION) != 0; } catch { }
            try
            {
                uint sid;
                if (ProcessIdToSessionId((uint)System.Diagnostics.Process.GetCurrentProcess().Id, out sid))
                    p.SessionId = (int)sid;
            }
            catch { }

            try
            {
                object v = Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
                    "DisableHardwareAcceleration", null);
                if (v == null)
                {
                    p.HwAccelRaw = "键不存在";
                }
                else
                {
                    p.HwAccelRaw = v.ToString();
                    p.DisableHwAccel = Convert.ToInt32(v) != 0;
                }
            }
            catch (Exception ex) { p.HwAccelRaw = "读取失败: " + ex.Message; }

            try
            {
                var vi = new OSVERSIONINFOEXW { dwOSVersionInfoSize = Marshal.SizeOf(typeof(OSVERSIONINFOEXW)) };
                if (RtlGetVersion(ref vi) == 0)
                {
                    p.OsMajor = vi.dwMajorVersion;
                    p.OsMinor = vi.dwMinorVersion;
                    p.OsBuild = vi.dwBuildNumber;
                    p.OsVersion = vi.dwMajorVersion + "." + vi.dwMinorVersion + "." + vi.dwBuildNumber;
                }
            }
            catch { }
            if (p.OsBuild == 0)
            {
                Version v = Environment.OSVersion.Version;
                p.OsMajor = v.Major;
                p.OsMinor = v.Minor;
                p.OsBuild = v.Build;
                p.OsVersion = v.ToString();
            }

            try
            {
                int a;
                if (GetProcessDpiAwareness(IntPtr.Zero, out a) == 0)
                    p.DpiAwareness = a == 0 ? "Unaware" : (a == 1 ? "System" : "PerMonitor");
            }
            catch { }

            try { p.Dpi = (int)GetDpiForWindow(hwnd); } catch { }
            if (p.Dpi <= 0) p.Dpi = 96;

            try { p.MonitorCount = GetSystemMetrics(SM_CMONITORS); } catch { }
            try
            {
                IntPtr mon = MonitorFromWindow(hwnd, 2 /* NEAREST */);
                IntPtr primary = Native.MonitorFromPoint(new Native.POINT(0, 0), 0 /* DEFAULTTOPRIMARY */);
                p.OnPrimaryMonitor = mon == primary;
            }
            catch { }

            p.GpuName = ReadGpuName(out p.GpuDriver);
            p.D3DHardware = ProbeD3D(1);
            p.D3DWarp = ProbeD3D(5);

            p.SolidReason = p.Evaluate();
            return p;
        }

        /// <summary>读 DWMWA_SYSTEMBACKDROP_TYPE；1=NONE，2=Mica，3=Acrylic，4=MicaAlt，0/未知=-1。</summary>
        public static int ReadSystemBackdropType(IntPtr hwnd)
        {
            try
            {
                int value;
                if (DwmGetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, out value, sizeof(int)) == 0)
                    return value;
            }
            catch { }
            return -1;
        }

        /// <summary>读显卡描述与驱动版本；多适配器时用 “ / ” 连接（集显 + 独显）。</summary>
        private static string ReadGpuName(out string driver)
        {
            driver = "";
            var names = new List<string>();
            var drivers = new List<string>();
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (k == null) return "";
                    foreach (string sub in k.GetSubKeyNames())
                    {
                        if (sub.Length != 4) continue;
                        using (RegistryKey d = k.OpenSubKey(sub))
                        {
                            if (d == null) continue;
                            string desc = d.GetValue("DriverDesc") as string;
                            if (string.IsNullOrEmpty(desc)) continue;
                            if (names.Contains(desc)) continue;
                            names.Add(desc);
                            drivers.Add(d.GetValue("DriverVersion") as string ?? "");
                            if (names.Count >= 3) break;
                        }
                    }
                }
            }
            catch { return ""; }
            if (drivers.Count > 1) driver = string.Join(" / ", drivers.ToArray());
            else if (drivers.Count == 1) driver = drivers[0];
            return string.Join(" / ", names.ToArray());
        }

        /// <summary>尝试创建设备：1=HARDWARE，5=WARP。返回 “成功(特征级别 0xB000)” 或 “失败 hr=0x...”。</summary>
        private static string ProbeD3D(int driverType)
        {
            IntPtr device = IntPtr.Zero, context = IntPtr.Zero;
            try
            {
                int fl;
                int hr = D3D11CreateDevice(IntPtr.Zero, driverType, IntPtr.Zero, 0,
                    IntPtr.Zero, 0, 7, out device, out fl, out context);
                if (hr == 0 && device != IntPtr.Zero)
                    return "成功(0x" + fl.ToString("X") + ")";
                return "失败 hr=0x" + hr.ToString("X8");
            }
            catch (Exception ex) { return "异常 " + ex.Message; }
            finally
            {
                if (context != IntPtr.Zero) { try { Marshal.Release(context); } catch { } }
                if (device != IntPtr.Zero) { try { Marshal.Release(device); } catch { } }
            }
        }

        /// <summary>返回非空字符串表示应该使用纯色外观，并说明第一条命中的原因。</summary>
        private string Evaluate()
        {
            if (ForceSolid) return "已手动开启“强制纯色外观”";
            if (!DwmComposition) return "DWM 合成未启用（DwmIsCompositionEnabled=false，hr=" + DwmHr + "）";
            if (RemoteSession) return "当前是远程桌面会话（RDP 下 DWM 不提供透明合成）";
            if (HighContrast) return "系统处于高对比度主题";
            if (OsBuild > 0 && OsBuild < 22000) return "系统版本低于 Windows 11（build " + OsBuild + "）";
            if (TransparencyEnabled == false) return "系统透明效果已关闭（EnableTransparency=0）";
            return "";
        }

        public string OneLine()
        {
            return "transparency=" + TransparencyRaw +
                   " ui_effects=" + UiEffectsRaw +
                   " advanced_effects=" + AdvancedEffectsRaw +
                   " animations=" + AnimationsRaw +
                   " theme=" + AppsTheme +
                   " wasdk=" + WasdkVersion +
                   " mica_supported=" + MicaSupported +
                   " acrylic_supported=" + AcrylicSupported +
                   " dwm_backdrop_type=" + SystemBackdropType +
                   " ac=" + AcLineStatus + " saver=" + BatterySaver + " pct=" + BatteryPercent +
                   " high_contrast=" + (HighContrast ? 1 : 0) +
                   " dwm=" + (DwmComposition ? 1 : 0) + "(hr=" + DwmHr + ")" +
                   " remote=" + (RemoteSession ? 1 : 0) + " session=" + SessionId +
                   " hwaccel_off=" + (DisableHwAccel ? 1 : 0) + "(" + HwAccelRaw + ")" +
                   " os=" + OsVersion +
                   " dpi=" + Dpi + "/" + DpiAwareness +
                   " monitors=" + MonitorCount + (OnPrimaryMonitor ? "(primary)" : "(secondary)") +
                   " gpu=" + (string.IsNullOrEmpty(GpuName) ? "无法读取" : GpuName) +
                   " driver=" + (string.IsNullOrEmpty(GpuDriver) ? "无法读取" : GpuDriver) +
                   " d3d_hw=" + D3DHardware + " d3d_warp=" + D3DWarp +
                   " force_solid=" + (ForceSolid ? 1 : 0) +
                   " reason=" + (string.IsNullOrEmpty(SolidReason) ? "-" : SolidReason);
        }

        /// <summary>设置页展示用：逐项实际值 + 最终判定。</summary>
        public string Report()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("当前外观：" + (string.IsNullOrEmpty(SolidReason) ? "透明（系统 backdrop）" : "纯色（" + SolidReason + "）"));
            sb.AppendLine("系统透明效果 EnableTransparency：" + TransparencyRaw +
                          (TransparencyEnabled.HasValue ? (TransparencyEnabled.Value ? "（开）" : "（关）") : ""));
            sb.AppendLine("高对比度：" + (HighContrast ? "开" : "关"));
            sb.AppendLine("DWM 合成：" + (DwmComposition ? "已启用" : "未启用") + "（hr=" + DwmHr + "）");
            sb.AppendLine("会话：" + (RemoteSession ? "远程桌面（SM_REMOTESESSION=1）" : "本地控制台") +
                          (SessionId >= 0 ? "，session " + SessionId : ""));
            sb.AppendLine("硬件加速禁用策略：" + (DisableHwAccel ? "已禁用" : "未禁用") + "（注册表值 " + HwAccelRaw + "）");
            sb.AppendLine("系统版本：" + OsVersion + (OsBuild >= 22000 ? "（满足 Win11 backdrop 要求）" : "（低于 22000）"));
            sb.AppendLine("DPI：" + Dpi + "（" + DpiAwareness + "）");
            sb.AppendLine("显示器：" + MonitorCount + " 个，" + (OnPrimaryMonitor ? "窗口在主屏" : "窗口在副屏"));
            sb.AppendLine("GPU：" + (string.IsNullOrEmpty(GpuName) ? "无法读取" : GpuName) +
                          (string.IsNullOrEmpty(GpuDriver) ? "" : " / 驱动 " + GpuDriver));
            sb.AppendLine("D3D11 硬件设备：" + D3DHardware);
            sb.AppendLine("D3D11 WARP 设备：" + D3DWarp);
            return sb.ToString().TrimEnd();
        }
    }
}
