using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HomeIndicatorWinUI
{
    public static class TrayIcon
    {
        private static Native.SubclassProc _proc;
        private static Action _onClick;
        private static IntPtr _hwnd;
        private static bool _installed;
        private static bool _subclassed;
        private static uint _taskbarCreatedMsg;
        private static long _lastClickMs;

        // 当前正在使用的图标句柄，以及它是不是“我们自己创建的”。
        // 只有 _ownIcon = true 的句柄才允许 DestroyIcon：
        //   - LoadImage(LR_LOADFROMFILE) / ExtractIconEx 的句柄归调用方，必须销毁；
        //   - LoadIcon(module, ...) 和系统共享图标由系统持有，销毁后 shell 或别的使用者会拿到野句柄。
        private static IntPtr _hIcon = IntPtr.Zero;
        private static bool _ownIcon;
        // 配置里的图标路径。TaskbarCreated（explorer 重启）重新注册时沿用它，
        // 否则托盘会悄悄退回默认图标。
        private static string _iconPath = "";
        private static string _iconSource = "none";

        public static bool IsInstalled { get { return _installed; } }
        public static IntPtr Hwnd { get { return _hwnd; } }
        public static string CurrentIconPath { get { return _iconPath; } }
        public static string CurrentIconSource { get { return _iconSource; } }

        /// <summary>托盘气泡提示：用于“这个窗口需要管理员权限”这类不能静默的反馈。</summary>
        public static void ShowBalloon(string title, string text)
        {
            if (!_installed || _hwnd == IntPtr.Zero) return;
            try
            {
                Native.NOTIFYICONDATAW data = new Native.NOTIFYICONDATAW();
                data.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATAW));
                data.hWnd = _hwnd;
                data.uID = 1;
                data.uFlags = Native.NIF_INFO;
                data.dwInfoFlags = Native.NIIF_WARNING;
                data.szInfoTitle = title ?? "";
                data.szInfo = text ?? "";
                bool ok = Native.Shell_NotifyIcon(Native.NIM_MODIFY, ref data);
                AppLog.Write("TRAY balloon ok=" + ok + " title=" + title + " text=" + text);
            }
            catch (Exception ex) { AppLog.Write("TRAY balloon error=" + ex.Message); }
        }

        private static uint TaskbarCreatedMsg
        {
            get
            {
                if (_taskbarCreatedMsg == 0)
                    _taskbarCreatedMsg = Native.RegisterWindowMessage("TaskbarCreated");
                return _taskbarCreatedMsg;
            }
        }

        /// <summary>
        /// 注册托盘图标。iconPath 为配置里的 [visual] tray_icon：
        /// null = 沿用上次的路径（TaskbarCreated / 平板模式重注册）；"" = 用 exe 自带图标。
        /// </summary>
        public static bool Install(IntPtr hwnd, Action onClick, string iconPath = null)
        {
            _hwnd = hwnd;
            _onClick = onClick;
            if (iconPath != null) _iconPath = iconPath;

            bool windowValid = hwnd != IntPtr.Zero && Native.IsWindow(hwnd);
            AppLog.Write("TRAY install begin hwnd=0x" + hwnd.ToInt64().ToString("X") +
                         " valid=" + windowValid +
                         " class=" + (windowValid ? "ok" : "INVALID") +
                         " click=" + (onClick != null) +
                         " icon_path=\"" + _iconPath + "\"");

            if (!windowValid)
            {
                AppLog.Write("TRAY install abort: hWnd 无效（窗口还没创建或已被销毁）");
                return false;
            }

            if (!_subclassed)
            {
                _proc = WndProc;
                bool sub = Native.SetWindowSubclass(hwnd, _proc, new IntPtr(1), IntPtr.Zero);
                _subclassed = true;
                AppLog.Write("TRAY subclass result=" + sub);
            }

            bool own;
            string source;
            IntPtr hIcon = ResolveIcon(_iconPath, out own, out source);
            if (hIcon == IntPtr.Zero)
                AppLog.Write("TRAY icon resolve FAILED path=\"" + _iconPath + "\" => 无图标句柄，托盘仍注册（仅无图标）");

            Native.NOTIFYICONDATAW data = new Native.NOTIFYICONDATAW();
            data.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATAW));
            data.hWnd = hwnd;
            data.uID = 1;
            data.uFlags = Native.NIF_MESSAGE | Native.NIF_TIP | (hIcon != IntPtr.Zero ? Native.NIF_ICON : 0);
            data.uCallbackMessage = Native.WM_TRAYICON;
            data.hIcon = hIcon;
            data.szTip = "Surface(TM) 小白条";
            data.szInfo = "";
            data.szInfoTitle = "";

            AppLog.Write("TRAY add cbSize=" + data.cbSize + " hwnd=0x" + hwnd.ToInt64().ToString("X") +
                         " uid=1 flags=0x" + data.uFlags.ToString("X") +
                         " callback=0x" + data.uCallbackMessage.ToString("X") +
                         " hIcon=0x" + hIcon.ToInt64().ToString("X") +
                         " icon_source=" + source + " own=" + own);

            bool ok = Native.Shell_NotifyIcon(Native.NIM_ADD, ref data);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            _installed = ok;
            AppLog.Write("TRAY add result=" + ok + " err=" + err);

            if (ok)
            {
                // 注册成功后才有必要接管句柄；失败时自己创建的那份要立刻销毁，避免泄漏。
                ReleaseIcon();
                _hIcon = hIcon;
                _ownIcon = own;
                _iconSource = source;

                // 声明使用 v4 回调协议（否则 shell 按 legacy v0 处理，Windows 11 上可能不刷新图标）。
                data.uVersion = 4;
                bool ver = Native.Shell_NotifyIcon(Native.NIM_SETVERSION, ref data);
                AppLog.Write("TRAY setversion=4 result=" + ver + " err=" + (ver ? 0 : Marshal.GetLastWin32Error()));

                // 只有 GetRect 能证明图标真的出现在通知区域，而不是“NIM_ADD 返回 True”。
                ProbeAsync(1200);
            }
            else if (own && hIcon != IntPtr.Zero)
            {
                Native.DestroyIcon(hIcon);
            }
            return ok;
        }

        /// <summary>
        /// 热切换托盘图标（NIM_MODIFY + NIF_ICON）。path = 配置里的 tray_icon，"" = 回默认 exe 图标。
        /// 先换成功、再销毁旧的自有句柄：反过来的话 NIM_MODIFY 失败会留下一个已经没主人的图标。
        /// </summary>
        public static bool ApplyIcon(string path)
        {
            string want = path ?? "";
            bool same = string.Equals(want, _iconPath, StringComparison.OrdinalIgnoreCase);
            _iconPath = want;

            if (!_installed || _hwnd == IntPtr.Zero)
            {
                AppLog.Write("TRAY icon staged path=\"" + want + "\" installed=false（下次注册生效）");
                return false;
            }
            if (same && _hIcon != IntPtr.Zero)
            {
                AppLog.Write("TRAY icon unchanged path=\"" + want + "\" source=" + _iconSource);
                return true;
            }

            bool own;
            string source;
            IntPtr hIcon = ResolveIcon(want, out own, out source);
            if (hIcon == IntPtr.Zero)
            {
                AppLog.Write("TRAY icon apply aborted path=\"" + want + "\" => 保留当前图标");
                return false;
            }

            Native.NOTIFYICONDATAW data = new Native.NOTIFYICONDATAW();
            data.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATAW));
            data.hWnd = _hwnd;
            data.uID = 1;
            data.uFlags = Native.NIF_ICON;
            data.hIcon = hIcon;
            bool ok = Native.Shell_NotifyIcon(Native.NIM_MODIFY, ref data);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            AppLog.Write("TRAY icon apply ok=" + ok + " err=" + err +
                         " path=\"" + want + "\" source=" + source + " own=" + own +
                         " hIcon=0x" + hIcon.ToInt64().ToString("X"));

            if (ok)
            {
                ReleaseIcon();
                _hIcon = hIcon;
                _ownIcon = own;
                _iconSource = source;
                ProbeAsync(600);
            }
            else if (own)
            {
                Native.DestroyIcon(hIcon);
            }
            return ok;
        }

        /// <summary>
        /// 按优先级取图标：配置里的 ico（LoadImage + LR_LOADFROMFILE，按 SM_CXSMICON 取尺寸）
        /// → exe 自带图标（LoadIcon / ExtractIconEx）。
        /// 找不到文件或不是合法 ico 时只写一条日志，静默回落到 exe 图标，绝不弹窗、也不阻断托盘注册。
        /// </summary>
        private static IntPtr ResolveIcon(string path, out bool own, out string source)
        {
            own = false;
            source = "none";

            int cx = Native.GetSystemMetrics(Native.SM_CXSMICON);
            int cy = Native.GetSystemMetrics(Native.SM_CYSMICON);
            if (cx <= 0) cx = 16;
            if (cy <= 0) cy = 16;

            if (!string.IsNullOrEmpty(path))
            {
                if (!File.Exists(path))
                {
                    AppLog.Write("TRAY icon missing path=\"" + path + "\" => fallback exe");
                }
                else
                {
                    IntPtr h = Native.LoadImage(IntPtr.Zero, path, Native.IMAGE_ICON, cx, cy, Native.LR_LOADFROMFILE);
                    if (h != IntPtr.Zero)
                    {
                        own = true;
                        source = "file";
                        return h;
                    }
                    AppLog.Write("TRAY icon invalid path=\"" + path + "\" size=" + cx + "x" + cy +
                                 " err=" + Marshal.GetLastWin32Error() + " => fallback exe");
                }
            }

            // exe 自身图标。LoadIcon 返回的是共享句柄（own=false，绝不能 DestroyIcon）。
            IntPtr module = Native.GetModuleHandle(null);
            IntPtr shared = Native.LoadIcon(module, Native.IDI_APPLICATION);
            if (shared != IntPtr.Zero)
            {
                own = false;
                source = "exe:LoadIcon";
                return shared;
            }

            // 再退一层：按序号从 exe 里取第一个图标组（句柄归调用方，需要销毁）。
            try
            {
                string exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                {
                    IntPtr[] large = new IntPtr[1];
                    IntPtr[] small = new IntPtr[1];
                    uint n = Native.ExtractIconEx(exe, 0, large, small, 1);
                    if (small[0] != IntPtr.Zero)
                    {
                        if (large[0] != IntPtr.Zero) Native.DestroyIcon(large[0]);
                        own = true;
                        source = "exe:ExtractIconEx";
                        return small[0];
                    }
                    if (large[0] != IntPtr.Zero)
                    {
                        own = true;
                        source = "exe:ExtractIconEx:large";
                        return large[0];
                    }
                    AppLog.Write("TRAY icon extract none exe=\"" + exe + "\" count=" + n +
                                 " err=" + Marshal.GetLastWin32Error());
                }
            }
            catch (Exception ex) { AppLog.Write("TRAY icon extract error=" + ex.Message); }
            return IntPtr.Zero;
        }

        /// <summary>销毁当前图标句柄——只有自己创建的才销毁；共享句柄只断开引用。</summary>
        private static void ReleaseIcon()
        {
            if (_hIcon == IntPtr.Zero) return;
            if (_ownIcon)
            {
                bool ok = Native.DestroyIcon(_hIcon);
                AppLog.Write("TRAY icon destroy hIcon=0x" + _hIcon.ToInt64().ToString("X") + " ok=" + ok);
            }
            _hIcon = IntPtr.Zero;
            _ownIcon = false;
        }

        /// <summary>报告图标当前在屏幕上的位置；找不到时打出 HRESULT，便于区分“没加上”和“被折叠”。</summary>
        public static void Probe(string phase)
        {
            Native.NOTIFYICONIDENTIFIER id = new Native.NOTIFYICONIDENTIFIER();
            id.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONIDENTIFIER));
            id.hWnd = _hwnd;
            id.uID = 1;
            Native.RECT rc;
            int hr = Native.Shell_NotifyIconGetRect(ref id, out rc);
            if (hr == 0)
            {
                AppLog.Write("TRAY probe phase=" + phase + " hr=0 rect=" +
                             rc.Left + "," + rc.Top + "," + rc.Right + "," + rc.Bottom +
                             " size=" + (rc.Right - rc.Left) + "x" + (rc.Bottom - rc.Top) +
                             " => 图标已在托盘上");
            }
            else
            {
                AppLog.Write("TRAY probe phase=" + phase + " hr=0x" + hr.ToString("X8") + " => 托盘里找不到该图标");
            }
        }

        private static void ProbeAsync(int delayMs)
        {
            Task.Run(async () =>
            {
                await Task.Delay(delayMs);
                try { Probe("after_add"); } catch (Exception ex) { AppLog.Write("TRAY probe error=" + ex.Message); }
            });
        }

        public static void Remove()
        {
            if (!_installed || _hwnd == IntPtr.Zero)
            {
                ReleaseIcon();
                return;
            }
            Native.NOTIFYICONDATAW data = new Native.NOTIFYICONDATAW();
            data.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATAW));
            data.hWnd = _hwnd;
            data.uID = 1;
            Native.Shell_NotifyIcon(Native.NIM_DELETE, ref data);
            _installed = false;
            // 图标已经从托盘消失，自己创建的那份句柄由我们负责释放。
            ReleaseIcon();
            AppLog.Write("TRAY removed");
        }

        private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr refData)
        {
            // explorer 重启后通知区域会被清空，必须收到 TaskbarCreated 后重新注册，否则图标永久消失。
            if (msg == TaskbarCreatedMsg)
            {
                AppLog.Write("TRAY taskbar_created => re-add path=\"" + _iconPath + "\"");
                _installed = false;
                _subclassed = true;   // 子类化还在，不要重复挂
                Install(hWnd, _onClick, _iconPath);
                return IntPtr.Zero;
            }

            if (msg == (uint)Native.WM_TRAYICON)
            {
                int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
                AppLog.Write("TRAY callback mouseMsg=0x" + mouseMsg.ToString("X"));
                if (mouseMsg == Native.NIN_SELECT || mouseMsg == Native.NIN_KEYSELECT ||
                    mouseMsg == Native.WM_LBUTTONUP || mouseMsg == Native.WM_RBUTTONUP)
                {
                    // 一次点击 shell 会先后发多条消息（NIN_SELECT + WM_LBUTTONUP），
                    // 300ms 内只处理第一条，避免“点一下弹两次”。
                    long now = Environment.TickCount64;
                    if (now - _lastClickMs < 300)
                    {
                        AppLog.Write("TRAY click suppressed dt_ms=" + (now - _lastClickMs) + " mouseMsg=0x" + mouseMsg.ToString("X"));
                        return IntPtr.Zero;
                    }
                    _lastClickMs = now;
                    try { if (_onClick != null) _onClick(); }
                    catch (Exception ex) { AppLog.Write("TRAY onClick error=" + ex.Message); }
                }
            }
            return Native.DefSubclassProc(hWnd, msg, wParam, lParam);
        }
    }
}
