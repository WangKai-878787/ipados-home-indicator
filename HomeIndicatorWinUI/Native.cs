using System;
using System.Runtime.InteropServices;
using System.Text;

namespace HomeIndicatorWinUI
{
    public static class Native
    {
        public const int GWL_EXSTYLE = -20;
        public const int GWL_STYLE = -16;

        public const int WS_CAPTION = 0x00C00000;
        public const int WS_THICKFRAME = 0x00040000;
        public const int WS_BORDER = 0x00800000;

        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WS_EX_LAYERED = 0x00080000;
        // 没有重定向表面：窗口自身不画任何像素，DWM 只合成子窗口（XAML 岛）。
        // 纯色档用它把“窗口背景”这层白底去掉，热区因此真正透出桌面。
        public const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;

        public const int SW_HIDE = 0;
        public const int SW_SHOWNOACTIVATE = 4;
        public const int SW_MINIMIZE = 6;

        public const int SWP_NOSIZE = 0x0001;
        public const int SWP_NOMOVE = 0x0002;
        public const int SWP_NOACTIVATE = 0x0010;
        public const int SWP_FRAMECHANGED = 0x0020;
        public const int SWP_NOZORDER = 0x0004;
        public const int SWP_SHOWWINDOW = 0x0040;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        public const int DWMWA_BORDER_COLOR = 34;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

        public const ushort VK_SHIFT = 0x10;
        public const ushort VK_MENU = 0x12;
        public const ushort VK_TAB = 0x09;
        public const ushort VK_LWIN = 0x5B;
        public const ushort VK_D = 0x44;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint INPUT_KEYBOARD = 1;
        public const uint INPUT_MOUSE = 0;
        public const uint MOUSEEVENTF_MOVE = 0x0001;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
        public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;

        public const int WM_APP = 0x8000;
        public const int WM_TRAYICON = WM_APP + 100;
        public const int NIN_SELECT = 0x0400;
        public const int NIN_KEYSELECT = 0x0401;
        public const int WM_LBUTTONUP = 0x0202;
        public const int WM_RBUTTONUP = 0x0205;

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_NOREPEAT = 0x4000;
        public const uint VK_H = 0x48;

        public const int ABM_GETSTATE = 0x00000004;
        public const int ABS_AUTOHIDE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS { public int Left, Right, Top, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct DWM_BLURBEHIND
        {
            public int dwFlags;
            public int fEnable;
            public IntPtr hRgnBlur;
            public int fTransitionOnMaximized;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct NOTIFYICONDATAW
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public int uFlags;
            public int uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState;
            public int dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public int uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public int dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        public const int NIF_MESSAGE = 0x00000001;
        public const int NIF_ICON = 0x00000002;
        public const int NIF_TIP = 0x00000004;
        public const int NIF_INFO = 0x00000010;
        public const int NIIF_WARNING = 0x00000002;

        public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        public delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr refData);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc proc, IntPtr lParam);

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetCapture();
        [DllImport("user32.dll")] public static extern IntPtr GetMessageExtraInfo();

        // ---- 输入设备识别（阶段 0：只观测，不改变命中行为）----
        public const int IMDT_UNAVAILABLE = 0;
        public const int IMDT_KEYBOARD = 1;
        public const int IMDT_MOUSE = 2;
        public const int IMDT_TOUCH = 3;
        public const int IMDT_PEN = 4;
        public const int IMDT_TOUCHPAD = 5;
        public const int IMO_HARDWARE = 1;
        public const int IMO_INJECTED = 2;
        public const int IMO_SYSTEM = 3;
        /// <summary>调试探测：wParam=设备类型，lParam=打包屏幕坐标，返回模拟的 NCHITTEST 结果。</summary>
        public const uint WM_DEVICE_PROBE = 0x8000 + 0x51;

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT_MESSAGE_SOURCE { public int deviceType; public int originId; }

        [DllImport("user32.dll")] public static extern bool GetCurrentInputMessageSource(out INPUT_MESSAGE_SOURCE source);

        /// <summary>
        /// 判断当前正在处理的消息来自哪种设备。
        /// 优先官方 GetCurrentInputMessageSource；拿不到时退回 GetMessageExtraInfo 的触摸签名
        /// （0xFF515700，低字节 0x80 位表示笔）。两者都无信息时按鼠标处理。
        /// </summary>
        public static DeviceProbe DetectInputDevice()
        {
            var p = new DeviceProbe();
            p.Name = "MOUSE";

            INPUT_MESSAGE_SOURCE src;
            p.SourceOk = GetCurrentInputMessageSource(out src) && src.deviceType != IMDT_UNAVAILABLE;
            if (p.SourceOk)
            {
                p.SourceType = src.deviceType;
                p.SourceOrigin = src.originId;
                p.Injected = src.originId == IMO_INJECTED;
                switch (src.deviceType)
                {
                    case IMDT_MOUSE: p.Name = "MOUSE"; return p;
                    case IMDT_TOUCH: p.TouchLike = true; p.Name = "TOUCH"; return p;
                    case IMDT_PEN: p.TouchLike = true; p.Name = "PEN"; return p;
                    case IMDT_TOUCHPAD: p.Name = "TOUCHPAD"; return p;
                    case IMDT_KEYBOARD: p.Name = "KEYBOARD"; return p;
                    default: p.Name = "DEV_" + src.deviceType; return p;
                }
            }

            p.ExtraInfo = GetMessageExtraInfo().ToInt64();
            if ((p.ExtraInfo & 0xFFFFFF00L) == 0xFF515700L)
            {
                p.TouchLike = true;
                p.Name = (p.ExtraInfo & 0x80) != 0 ? "PEN" : "TOUCH";
            }
            return p;
        }

        public struct DeviceProbe
        {
            public string Name;
            public bool TouchLike;
            public bool Injected;
            public long ExtraInfo;
            public bool SourceOk;
            public int SourceType;
            public int SourceOrigin;
        }

        // ---- 低级鼠标钩子：在真实鼠标落到热区之前收缩输入窗口区域 ----
        // WM_NCHITTEST 返回 HTTRANSPARENT/HTNOWHERE 都只在同进程级联，跨进程点击会被吞掉；
        // 只有“窗口区域不含该点”才能让点击原生落到下层窗口，所以用钩子抢先改区域。
        public const int WH_MOUSE_LL = 14;
        public const uint LLMHF_INJECTED = 0x00000001;
        public const int WM_MOUSEMOVE = 0x0200;
        public const int WM_LBUTTONDOWN = 0x0201;
        public const int WM_RBUTTONDOWN = 0x0204;
        public const int WM_MBUTTONDOWN = 0x0207;
        public const int WM_MBUTTONUP = 0x0208;
        public const int WM_MOUSEWHEEL = 0x020A;
        public const int WM_XBUTTONDOWN = 0x020B;
        public const int WM_XBUTTONUP = 0x020C;
        public const int WM_MOUSEHWHEEL = 0x020E;

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc proc, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string title);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("gdi32.dll")] public static extern int CombineRgn(IntPtr dst, IntPtr src1, IntPtr src2, int mode);
        public const int RGN_OR = 2;
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern int GetRgnBox(IntPtr hRgn, out RECT box);
        [DllImport("user32.dll")] public static extern int GetWindowRgn(IntPtr hWnd, IntPtr hRgn);
        [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT pt);
        [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();

        // 顶层窗口在“岛被裁掉”的区域收到的输入（岛只画胶囊，剩下由这里接管）
        [StructLayout(LayoutKind.Sequential)]
        public struct POINTER_INFO
        {
            public uint pointerType;
            public uint pointerId;
            public uint frameId;
            public uint pointerFlags;
            public IntPtr sourceDevice;
            public IntPtr hwndTarget;
            public POINT ptPixelLocation;
            public POINT ptHimetricLocation;
            public POINT ptPixelLocationRaw;
            public POINT ptHimetricLocationRaw;
            public uint dwTime;
            public uint historyCount;
            public int InputState;
            public uint dwKeyStates;
            public ulong PerformanceCount;
            public int ButtonChangeType;
        }
        public const uint PT_TOUCH = 2;
        public const uint PT_PEN = 3;
        public const uint PT_MOUSE = 4;
        [DllImport("user32.dll")] public static extern bool GetPointerInfo(uint pointerId, out POINTER_INFO info);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool DestroyWindow(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;        // 0=电池 1=交流 255=未知
            public byte BatteryFlag;         // bit3=充电中 bit7=无电池
            public byte BatteryLifePercent;  // 0..100，255=未知
            public byte SystemStatusFlag;    // 1=系统省电模式开启
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
        /// <summary>把进程工作集里可换出的页还给系统；关闭设置面板后用它把 50MB 级的页面归还。</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool K32EmptyWorkingSet(IntPtr hProcess);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] public static extern int GetWindowLongW(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT pt);
        [DllImport("user32.dll")] public static extern IntPtr ChildWindowFromPointEx(IntPtr parent, POINT pt, uint flags);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hWnd, ref POINT pt);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        public const uint GA_ROOT = 2;
        public const uint WM_NCHITTEST = 0x0084;

        /// <summary>
        /// 临时让窗口完全退出命中测试：把窗口区域设成空。
        /// WS_EX_TRANSPARENT 在 UpdateLayeredWindow 的窗口上运行期写入实测不生效
        /// （设置后 WindowFromPoint 仍命中自己），空区域是确定性的做法。
        /// </summary>
        public static bool SetHitTestDisabled(IntPtr hWnd, bool disabled)
        {
            if (disabled)
            {
                IntPtr rgn = CreateRectRgn(0, 0, 0, 0);
                if (rgn == IntPtr.Zero) return false;
                // 成功后区域归系统所有，不能再 DeleteObject。
                if (SetWindowRgn(hWnd, rgn, true) == 0) { DeleteObject(rgn); return false; }
                return true;
            }
            return SetWindowRgn(hWnd, IntPtr.Zero, true) != 0;
        }

        public static int SetTransparentDeep(IntPtr hwnd, bool on)
        {
            int changed = 0;
            long ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            long want = on ? (ex | WS_EX_TRANSPARENT) : (ex & ~(long)WS_EX_TRANSPARENT);
            if (want != ex)
            {
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(want));
                changed++;
            }
            IntPtr child = IntPtr.Zero;
            while ((child = FindWindowEx(hwnd, child, null, null)) != IntPtr.Zero)
                changed += SetTransparentDeep(child, on);
            return changed;
        }

        /// <summary>
        /// 纯色档的透明底座：把 DWM 玻璃帧扩到整个客户区，顶层窗口自己不画像素，
        /// 没被 XAML 岛盖住的地方就直接透出桌面。
        /// 注：WS_EX_NOREDIRECTIONBITMAP 只能在窗口创建时指定，运行期 SetWindowLongPtr
        /// 写进去不生效（本机实测 after 与 before 相同），所以不再尝试。
        /// 只影响窗口自己的表面，不影响子窗口（XAML 岛）的绘制与命中测试。
        /// </summary>
        public static int SetGlassSurface(IntPtr hwnd, bool on)
        {
            MARGINS m = new MARGINS();
            if (on) { m.Left = m.Right = m.Top = m.Bottom = -1; }
            int hr = DwmExtendFrameIntoClientArea(hwnd, ref m);
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            return hr;
        }

        [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS margins);
        [DllImport("dwmapi.dll")] public static extern int DwmEnableBlurBehindWindow(IntPtr hWnd, ref DWM_BLURBEHIND blur);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmFlush();

        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, int flags);
        public const int MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO mi);

        /// <summary>
        /// 实时读取显示器工作区（物理像素）。关键：不能用 DisplayArea.WorkArea —— 它是窗口创建
        /// 时的快照，平板 24dip 切到桌面 48dip 后仍返回旧工作区底边（实测恒 1558），
        /// 导致贴合基准不更新、条停在旧位置被变高的任务栏压住。GetMonitorInfo 每次都是实时值。
        /// </summary>
        public static bool TryGetWorkArea(int x, int y, out RECT work)
        {
            work = default(RECT);
            try
            {
                IntPtr mon = MonitorFromPoint(new POINT(x, y), MONITOR_DEFAULTTONEAREST);
                if (mon == IntPtr.Zero) return false;
                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (!GetMonitorInfoW(mon, ref mi)) return false;
                work = mi.rcWork;
                return work.Right > work.Left && work.Bottom > work.Top;
            }
            catch { return false; }
        }

        /// <summary>
        /// 任务栏所在屏幕边。用于日志与“左右/上边任务栏”的居中处理，
        /// 判定允许 ±4px 取整误差。
        /// </summary>
        public static string TaskbarEdge(RECT tb, RECT screen)
        {
            int w = tb.Right - tb.Left, h = tb.Bottom - tb.Top;
            bool atBottom = Math.Abs(tb.Bottom - screen.Bottom) <= 4;
            bool atTop = Math.Abs(tb.Top - screen.Top) <= 4;
            bool atLeft = Math.Abs(tb.Left - screen.Left) <= 4;
            bool atRight = Math.Abs(tb.Right - screen.Right) <= 4;
            if (atBottom && w >= h) return "bottom";
            if (atTop && w >= h) return "top";
            if (atLeft && h >= w) return "left";
            if (atRight && h >= w) return "right";
            return "unknown";
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint count, INPUT[] inputs, int size);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATAW data);

        [StructLayout(LayoutKind.Sequential)]
        public struct NOTIFYICONIDENTIFIER
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public Guid guidItem;
        }

        // 返回 S_OK 时 rc 就是图标在屏幕上的位置；0x80070490 = 托盘里找不到这个图标。
        [DllImport("shell32.dll")]
        public static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out RECT rect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern uint RegisterWindowMessage(string name);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        /// <summary>跨进程请求已有实例打开设置面板的窗口消息。</summary>
        public static readonly uint WM_SHOW_SETTINGS_REQUEST = RegisterWindowMessage("SurfaceXiaoBaiTiao.OpenSettings");

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")] public static extern IntPtr LoadIcon(IntPtr instance, int iconId);

        // ---- 图标（托盘图标可配置 / 窗口图标）----
        public const uint IMAGE_ICON = 1;
        public const uint LR_LOADFROMFILE = 0x00000010;
        public const uint LR_DEFAULTSIZE = 0x00000040;
        public const int SM_CXICON = 11;
        public const int SM_CYICON = 12;
        public const int SM_CXSMICON = 49;
        public const int SM_CYSMICON = 50;
        public const int WM_SETICON = 0x0080;
        public const int ICON_SMALL = 0;
        public const int ICON_BIG = 1;

        // 只对 ico 有效（png 读不出来）；返回的句柄归调用方，必须 DestroyIcon。
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadImage(IntPtr hinst, string name, uint type, int cx, int cy, uint fuLoad);

        /// <summary>
        /// 只销毁“自己创建的”图标句柄（LoadImage / ExtractIconEx 得到的）。
        /// LoadIcon(module, ...) 或系统共享图标句柄绝不能销毁，否则同进程其它使用者会拿到野句柄。
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string moduleName);

        // 从 exe 里按序号取图标的回退路径；取出的句柄同样归调用方，需要 DestroyIcon。
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint count);

        [DllImport("comctl32.dll")]
        public static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc proc, IntPtr id, IntPtr refData);
        [DllImport("comctl32.dll")]
        public static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        public const int NIM_ADD = 0;
        public const int NIM_MODIFY = 1;
        public const int NIM_DELETE = 2;
        public const int NIM_SETVERSION = 4;
        public const int IDI_APPLICATION = 32512;

        // ---- 进程完整性级别（UIPI 排查用）----
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const uint TOKEN_QUERY = 0x0008;
        private const int TokenIntegrityLevel = 25;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr info, int len, out int retLen);

        // 注意：GetSidSubAuthorityCount 返回的是 PUCHAR（指向计数字节的指针），不是计数本身。
        [DllImport("advapi32.dll")]
        public static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

        [DllImport("advapi32.dll")]
        public static extern IntPtr GetSidSubAuthority(IntPtr sid, int index);

        /// <summary>
        /// 读取目标进程的完整性级别（High/Medium/Low/System）。
        /// 不靠猜：读不到时把 err 一并返回，日志里能看出是权限问题还是进程已退出。
        /// </summary>
        public static string IntegrityLevelName(uint pid)
        {
            IntPtr h = IntPtr.Zero, token = IntPtr.Zero, buf = IntPtr.Zero;
            try
            {
                h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (h == IntPtr.Zero) return "读不到(err=" + Marshal.GetLastWin32Error() + ")";
                if (!OpenProcessToken(h, TOKEN_QUERY, out token))
                    return "读不到token(err=" + Marshal.GetLastWin32Error() + ")";
                int len;
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out len);
                if (len <= 0) return "读不到len(err=" + Marshal.GetLastWin32Error() + ")";
                buf = Marshal.AllocHGlobal(len);
                if (!GetTokenInformation(token, TokenIntegrityLevel, buf, len, out len))
                    return "读不到(err=" + Marshal.GetLastWin32Error() + ")";
                IntPtr sid = Marshal.ReadIntPtr(buf); // TOKEN_MANDATORY_LABEL.Label.Sid
                IntPtr countPtr = GetSidSubAuthorityCount(sid);
                if (countPtr == IntPtr.Zero) return "读不到sid";
                int count = Marshal.ReadByte(countPtr);
                if (count <= 0) return "读不到sid";
                uint rid = (uint)Marshal.ReadInt32(GetSidSubAuthority(sid, count - 1));
                string name = rid >= 0x4000 ? "System" : rid >= 0x3000 ? "High"
                            : rid >= 0x2000 ? "Medium" : rid >= 0x1000 ? "Low" : "Untrusted";
                return name + "(0x" + rid.ToString("X") + ")";
            }
            catch (Exception ex)
            {
                return "读不到(" + ex.Message + ")";
            }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                if (token != IntPtr.Zero) CloseHandle(token);
                if (h != IntPtr.Zero) CloseHandle(h);
            }
        }

        public static int DipToPx(int dip, uint dpi)
        {
            return (int)Math.Round(dip * dpi / 96.0);
        }

        public static uint DpiForRect(int left, int top)
        {
            try
            {
                IntPtr mon = MonitorFromPoint(new POINT(left, top), MONITOR_DEFAULTTONEAREST);
                uint dx = 96, dy = 96;
                if (GetDpiForMonitor(mon, 0, out dx, out dy) != 0) return 96;
                if (dx == 0) return 96;
                return dx;
            }
            catch
            {
                return 96;
            }
        }

        public static bool SendKeys(ushort[] keys)
        {
            int n = keys.Length;
            INPUT[] inputs = new INPUT[n * 2];
            for (int i = 0; i < n; i++)
            {
                inputs[i] = KeyInput(keys[i], false);
                inputs[2 * n - 1 - i] = KeyInput(keys[i], true);
            }
            uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            return sent == (uint)inputs.Length;
        }

        /// <summary>单独按下某个键（不抬起）。持续型 Alt+Tab 要用它把 Alt 保持住。</summary>
        public static bool KeyDown(ushort vk)
        {
            INPUT[] inputs = { KeyInput(vk, false) };
            return SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT))) == 1;
        }

        /// <summary>单独抬起某个键。收尾必须调用，避免留下卡住的修饰键。</summary>
        public static bool KeyUp(ushort vk)
        {
            INPUT[] inputs = { KeyInput(vk, true) };
            return SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT))) == 1;
        }

        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);

        /// <summary>物理键盘上的该键当前是否真的按着（区别于我们用 SendInput 注入的状态）。</summary>
        public static bool IsKeyPhysicallyDown(ushort vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        private static INPUT KeyInput(ushort vk, bool up)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.u.ki.wVk = vk;
            input.u.ki.wScan = 0;
            input.u.ki.dwFlags = up ? KEYEVENTF_KEYUP : 0;
            input.u.ki.time = 0;
            input.u.ki.dwExtraInfo = IntPtr.Zero;
            return input;
        }

        /// <summary>在屏幕物理坐标 (x,y) 投递一次鼠标左键按下+抬起（虚拟桌面绝对坐标）。</summary>
        public static bool SendMouseClick(int x, int y)
        {
            int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77);   // SM_XVIRTUALSCREEN / Y
            int vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);   // SM_CXVIRTUALSCREEN / Y
            if (vw <= 0) vw = GetSystemMetrics(0);
            if (vh <= 0) vh = GetSystemMetrics(1);
            double nx = vw > 1 ? (x - vx) * 65535.0 / (vw - 1) : 0;
            double ny = vh > 1 ? (y - vy) * 65535.0 / (vh - 1) : 0;

            INPUT[] inputs = new INPUT[3];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].u.mi.dx = (int)Math.Round(nx);
            inputs[0].u.mi.dy = (int)Math.Round(ny);
            inputs[0].u.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
            inputs[1].type = INPUT_MOUSE;
            inputs[1].u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
            inputs[2].type = INPUT_MOUSE;
            inputs[2].u.mi.dwFlags = MOUSEEVENTF_LEFTUP;
            uint sent = SendInput(3, inputs, Marshal.SizeOf(typeof(INPUT)));
            return sent == 3;
        }

        /// <summary>
        /// 读任务栏的真实可见上沿。
        /// 关键：Shell_TrayWnd 的窗口 rect 可能包含一大段**透明上边距**（本机实测 126px 的窗口里
        /// 只有底部 42px 是可见任务栏，上方 84px 是窗口区域外的空白）。此时若按 rect.Top 贴条，
        /// 条会浮在任务栏上方一大截。窗口区域（GetWindowRgn）才是真正可绘制/可命中的部分，
        /// 所以用区域的 box 换算可见上沿；没有区域时退回 rect.Top。
        /// </summary>
        public static bool TryGetTaskbarRect(out RECT rect, out int visibleTop, out bool visible, out bool rgnOk)
        {
            rect = default(RECT);
            visibleTop = 0;
            visible = false;
            rgnOk = false;
            IntPtr h = FindWindowW("Shell_TrayWnd", null);
            if (h == IntPtr.Zero) return false;
            if (!GetWindowRect(h, out rect)) return false;
            visible = IsWindowVisible(h);
            visibleTop = rect.Top;

            IntPtr rgn = CreateRectRgn(0, 0, 0, 0);
            int type = GetWindowRgn(h, rgn);   // 0=无区域 1=NULLREGION 2+=复杂区域
            if (type > 1)
            {
                RECT box;
                if (GetRgnBox(rgn, out box) > 0)
                {
                    int cand = rect.Top + box.Top;
                    // 注意：浮层完全展开时区域上沿就是窗口上沿（box.Top=0），此时 cand == rect.Top，
                    // 必须算有效；只有落在窗口外的值才丢弃。
                    if (cand >= rect.Top && cand < rect.Bottom)
                    {
                        visibleTop = cand;
                        rgnOk = true;   // 区域可用：visibleTop 是真实可见上沿（浮层展开时会跟着变）
                    }
                }
            }
            DeleteObject(rgn);
            return true;
        }

        public static bool TaskbarRectVisibleOn(RECT r, RECT screen)
        {
            if (r.Right <= screen.Left || r.Left >= screen.Right) return false;
            if (r.Bottom <= screen.Top || r.Top >= screen.Bottom) return false;
            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uCallbackMessage;
            public int uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(int message, ref APPBARDATA data);

        /// <summary>任务栏是否为“自动隐藏”。自动隐藏时可见面只有贴着屏幕底边的一条，
        /// 不能拿它当贴合基准（否则条会跟着那一条上下跑）。</summary>
        public static bool TaskbarAutoHide()
        {
            try
            {
                APPBARDATA d = new APPBARDATA();
                d.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
                IntPtr s = SHAppBarMessage(ABM_GETSTATE, ref d);
                return ((long)s & ABS_AUTOHIDE) != 0;
            }
            catch { return false; }
        }

        public static string DescribeWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return "hwnd=0(class=<none>)";
            StringBuilder sb = new StringBuilder(256);
            GetClassName(hWnd, sb, sb.Capacity);
            string cls = sb.ToString();
            int len = GetWindowTextLength(hWnd);
            StringBuilder tb = new StringBuilder(Math.Max(1, Math.Min(len + 1, 160)));
            if (len > 0) GetWindowText(hWnd, tb, tb.Capacity);
            string title = tb.ToString().Replace("\r", " ").Replace("\n", " ");
            if (title.Length > 80) title = title.Substring(0, 80) + "...";
            return "hwnd=0x" + hWnd.ToInt64().ToString("X") + " class=\"" + cls + "\" title=\"" + title + "\"";
        }

        /// <summary>
        /// 同 DescribeWindow，但补上进程名。判断“前台是不是 ShellExperienceHost /
        /// StartMenuExperienceHost”时只看 hwnd/class 是认不出来的。
        /// </summary>
        public static string DescribeWindowP(IntPtr hWnd)
        {
            string text = DescribeWindow(hWnd);
            if (hWnd == IntPtr.Zero) return text;
            uint pid = 0;
            GetWindowThreadProcessId(hWnd, out pid);
            if (pid == 0) return text;
            try
            {
                string name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
                return text + " proc=" + name;
            }
            catch { return text + " proc=?"; }
        }

        // ---- 设置面板的 ico 文件选择器 ----
        // 用 Win32 通用对话框而不是 WinRT FileOpenPicker：不依赖 WinAppSDK 投影初始化，
        // 也不会在“提权助手”或非打包形态下抛 InvalidCastException。
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OPENFILENAME
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public string lpstrFilter;
            public string lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public StringBuilder lpstrFile;
            public int nMaxFile;
            public string lpstrFileTitle;
            public int nMaxFileTitle;
            public string lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public string lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

        /// <summary>只收 .ico 的文件选择器；取消/异常返回 null。</summary>
        public static string PickIconFile(IntPtr owner, string initialDir)
        {
            try
            {
                const int OFN_HIDEREADONLY = 0x00000004;
                const int OFN_NOCHANGEDIR = 0x00000008;
                const int OFN_PATHMUSTEXIST = 0x00000800;
                const int OFN_FILEMUSTEXIST = 0x00001000;
                const int OFN_EXPLORER = 0x00080000;

                OPENFILENAME ofn = new OPENFILENAME();
                StringBuilder buf = new StringBuilder(1024);
                ofn.lStructSize = Marshal.SizeOf(typeof(OPENFILENAME));
                ofn.hwndOwner = owner;
                ofn.lpstrFilter = "图标文件 (*.ico)\0*.ico\0所有文件 (*.*)\0*.*\0\0";
                ofn.nFilterIndex = 1;
                ofn.lpstrFile = buf;
                ofn.nMaxFile = buf.Capacity;
                ofn.lpstrTitle = "选择托盘图标";
                ofn.lpstrInitialDir = string.IsNullOrEmpty(initialDir) ? null : initialDir;
                ofn.lpstrDefExt = "ico";
                ofn.Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR |
                            OFN_HIDEREADONLY | OFN_EXPLORER;
                if (!GetOpenFileNameW(ref ofn)) return null;
                string picked = buf.ToString();
                return string.IsNullOrEmpty(picked) ? null : picked;
            }
            catch (Exception ex)
            {
                AppLog.Write("PICKER error=" + ex.Message);
                return null;
            }
        }
    }
}
