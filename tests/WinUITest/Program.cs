using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

// WinUI3 Surface(TM) 小白条 自测工具（无 WinUI 依赖，PerMonitorV2 DPI 感知）
// 用法: WinUITest.exe [logPath]
// 输出: 控制台 + report.json（同时打印结论）
internal static class Program
{
    // ---------- 结果收集 ----------
    private static readonly List<Result> Results = new List<Result>();
    private static string _logPath;
    private static long _logPos;

    private sealed class Result
    {
        public string name { get; set; }
        public string status { get; set; } // PASS / FAIL / INFO / BLOCKED
        public string detail { get; set; }
    }

    private static void Add(string name, string status, string detail)
    {
        Results.Add(new Result { name = name, status = status, detail = detail });
        Console.WriteLine("[" + status + "] " + name + " :: " + detail);
    }

    // ---------- Win32 ----------
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_TOPMOST = 0x8;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int SW_RESTORE = 9, SW_MINIMIZE = 6, SW_SHOW = 5;
    private const int WM_CLOSE = 0x0010;
    private const int WM_TRAYICON = 0x8000 + 100;
    private const int NIN_SELECT = 0x0400;
    private const int SM_CXSCREEN = 0, SM_CYSCREEN = 1, SM_CMONITORS = 80;
    private const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
    [StructLayout(LayoutKind.Explicit)] private struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public HARDWAREINPUT hi; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public INPUTUNION u; }

    // 触摸注入结构
    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_INFO
    {
        public int pointerType;
        public uint pointerId;
        public uint frameId;
        public uint pointerFlags;
        public IntPtr sourceDeviceHandle;
        public IntPtr sourceDeviceId;
        public POINT ptPixelLocation;
        public POINT ptHimetricLocation;
        public POINT ptPixelLocationRaw;
        public POINT ptHimetricLocationRaw;
        public uint dwTime;
        public uint historyCount;
        public int InputData;
        public uint dwKeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_TOUCH_INFO
    {
        public POINTER_INFO pointerInfo;
        public int touchFlags;
        public int touchMask;
        public RECT rcContact;
        public RECT rcContactRaw;
        public uint orientation;
        public uint pressure;
    }

    // ---- backdrop / screenshot 辅助结构 ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSW
    {
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    private delegate IntPtr WndProcDelegate(IntPtr h, uint msg, IntPtr w, IntPtr l);
    private static WndProcDelegate _wndProc;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr RegisterClassW(ref WNDCLASSW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string title, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern uint SetTimer(IntPtr h, uint id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    private const int SRCCOPY = 0x00CC0020;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowW(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const uint SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtrW(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, int flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, int flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr mon, int type, out uint dx, out uint dy);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool InitializeTouchInjection(uint maxCount, int mode);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool InjectTouchInput(uint count, POINTER_TOUCH_INFO[] contacts);

    // 合成指针设备：走的是系统真实触摸管线（WM_POINTER / PT_TOUCH），
    // 和鼠标 SendInput 不同，PointerDeviceType 会是 Touch。本机 InjectTouchInput 返回 87，
    // 这条路径可用，所以触摸验证用它而不是继续用鼠标冒充。
    [StructLayout(LayoutKind.Explicit)]
    private struct POINTER_TYPE_INFO
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(8)] public POINTER_TOUCH_INFO touchInfo;
    }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr CreateSyntheticPointerDevice(int type, uint maxCount, int mode);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool InjectSyntheticPointerInput(IntPtr device, POINTER_TYPE_INFO[] infos, uint count);
    [DllImport("user32.dll")] private static extern void DestroySyntheticPointerDevice(IntPtr device);
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr h, IntPtr rgn);
    [DllImport("gdi32.dll")] private static extern int GetRgnBox(IntPtr rgn, out RECT box);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [StructLayout(LayoutKind.Sequential)] private struct APPBARDATA
    { public int cbSize; public IntPtr hWnd; public int uCallbackMessage; public int uEdge; public int l, t, r, b; public IntPtr lParam; }
    [DllImport("shell32.dll")] private static extern IntPtr SHAppBarMessage(int m, ref APPBARDATA d);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(int action, int param, ref RECT r, int winIni);
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO
    { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr h, ref MONITORINFO mi);

    private static string ClassOf(IntPtr h)
    {
        if (h == IntPtr.Zero) return "<null>";
        var sb = new StringBuilder(256); GetClassNameW(h, sb, sb.Capacity); return sb.ToString();
    }
    private static string TitleOf(IntPtr h)
    {
        if (h == IntPtr.Zero) return "<null>";
        var sb = new StringBuilder(512); GetWindowTextW(h, sb, sb.Capacity); return sb.ToString();
    }
    private static string Desc(IntPtr h)
    {
        return "0x" + h.ToInt64().ToString("X") + " class=\"" + ClassOf(h) + "\" title=\"" + TitleOf(h) + "\"";
    }

    private static string RectTextOf(IntPtr h)
    {
        RECT r; GetWindowRect(h, out r);
        return r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + " (" + (r.Right - r.Left) + "x" + (r.Bottom - r.Top) + ")";
    }

    private static string LogTailSinceMark()
    {
        if (_logPath == null || !File.Exists(_logPath)) return "";
        try
        {
            using (var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (_logPos > fs.Length) _logPos = 0;
                fs.Position = _logPos;
                byte[] buf = new byte[fs.Length - _logPos];
                int read = fs.Read(buf, 0, buf.Length);
                _logPos = fs.Position;
                return Encoding.UTF8.GetString(buf, 0, read);
            }
        }
        catch { return ""; }
    }

    // ---------- 鼠标/触摸注入 ----------
    private static void MoveTo(int x, int y)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN), vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (vw <= 1) vw = GetSystemMetrics(SM_CXSCREEN);
        if (vh <= 1) vh = GetSystemMetrics(SM_CYSCREEN);
        int nx = (int)((long)(x - vx) * 65535 / (vw - 1));
        int ny = (int)((long)(y - vy) * 65535 / (vh - 1));
        SendMouse(0x8000 | 0x4000 | 0x0001, nx, ny, 0); // ABSOLUTE|VIRTUALDESK|MOVE
    }

    private static bool SendMouse(uint flags, int nx, int ny, uint data)
    {
        INPUT inp = new INPUT();
        inp.type = 0;
        inp.u.mi.dx = nx; inp.u.mi.dy = ny; inp.u.mi.mouseData = data;
        inp.u.mi.dwFlags = flags; inp.u.mi.time = 0; inp.u.mi.dwExtraInfo = IntPtr.Zero;
        return SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(INPUT))) == 1;
    }

    private static void MouseDown() { SendMouse(0x0002, 0, 0, 0); }
    private static void MouseUp() { SendMouse(0x0004, 0, 0, 0); }

    // 绝对移动后校验光标已到位（系统繁忙时 SetCursorPos/绝对移动会滞后，导致按下点偏移）
    private static void MoveToExact(int x, int y)
    {
        for (int i = 0; i < 6; i++)
        {
            MoveTo(x, y);
            System.Threading.Thread.Sleep(70);
            POINT cp; GetCursorPos(out cp);
            if (Math.Abs(cp.X - x) <= 2 && Math.Abs(cp.Y - y) <= 2) return;
        }
    }

    private static void Swipe(int x1, int y1, int x2, int y2, int steps, int stepDelayMs, int holdMs)
    {
        IntPtr ind = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
        if (ind != IntPtr.Zero) RaiseIndicator(ind);
        MoveToExact(x1, y1); System.Threading.Thread.Sleep(150);
        // 关键：进入热区后先做一个 2px 的微移动，让 WinUI 指针进入 hover 状态，否则合成的按下可能不被识别
        MoveToExact(x1, y1 - 2); System.Threading.Thread.Sleep(150);
        MouseDown(); System.Threading.Thread.Sleep(40);
        for (int i = 1; i <= steps; i++)
        {
            int x = x1 + (x2 - x1) * i / steps;
            int y = y1 + (y2 - y1) * i / steps;
            MoveTo(x, y);
            System.Threading.Thread.Sleep(stepDelayMs);
        }
        if (holdMs > 0) System.Threading.Thread.Sleep(holdMs);
        MouseUp();
    }

    private static void Click(int x, int y)
    {
        MoveToExact(x, y); System.Threading.Thread.Sleep(150);
        MoveToExact(x, y - 2); System.Threading.Thread.Sleep(150);
        MouseDown(); System.Threading.Thread.Sleep(60); MouseUp();
    }

    private static bool SendKey(ushort vk)
    {
        INPUT d = new INPUT(); d.type = 1; d.u.ki.wVk = vk;
        INPUT u = new INPUT(); u.type = 1; u.u.ki.wVk = vk; u.u.ki.dwFlags = 2;
        return SendInput(2, new[] { d, u }, Marshal.SizeOf(typeof(INPUT))) == 2;
    }

    private static string InjectTouchSwipe(int x1, int y1, int x2, int y2, int steps, int holdMs, int taps = 1, int stepMs = 15)
    {
        IntPtr dev = CreateSyntheticPointerDevice(2 /* PT_TOUCH */, 10, 1 /* DEFAULT */);
        if (dev == IntPtr.Zero)
            return "CreateSyntheticPointerDevice failed err=" + Marshal.GetLastWin32Error();
        try
        {
            for (int tap = 0; tap < taps; tap++)
            {
                POINTER_TOUCH_INFO info = new POINTER_TOUCH_INFO();
                info.pointerInfo.pointerType = 2; // PT_TOUCH
                info.pointerInfo.pointerId = 0;
                info.pointerInfo.frameId = 0;
                info.pointerInfo.pointerFlags = 0x10000 | 0x2 | 0x4; // DOWN|INRANGE|INCONTACT
                info.touchFlags = 0;
                info.touchMask = 0x1 | 0x2 | 0x4; // contactarea|orientation|pressure
                info.orientation = 90; info.pressure = 32000;
                SetContact(ref info, x1, y1);
                POINTER_TYPE_INFO p = new POINTER_TYPE_INFO();
                p.type = 2;
                p.touchInfo = info;
                if (!InjectSyntheticPointerInput(dev, new[] { p }, 1))
                    return "down failed err=" + Marshal.GetLastWin32Error();

                for (int i = 1; i <= steps; i++)
                {
                    int x = x1 + (x2 - x1) * i / Math.Max(1, steps);
                    int y = y1 + (y2 - y1) * i / Math.Max(1, steps);
                    info.pointerInfo.pointerFlags = 0x20000 | 0x2 | 0x4; // UPDATE|INRANGE|INCONTACT
                    info.pointerInfo.frameId++;
                    SetContact(ref info, x, y);
                    p.touchInfo = info;
                    if (!InjectSyntheticPointerInput(dev, new[] { p }, 1))
                        return "move " + i + " failed err=" + Marshal.GetLastWin32Error();
                    System.Threading.Thread.Sleep(stepMs);
                }
                if (holdMs > 0) System.Threading.Thread.Sleep(holdMs);
                info.pointerInfo.pointerFlags = 0x40000; // UP
                info.pointerInfo.frameId++;
                SetContact(ref info, x2, y2);
                p.touchInfo = info;
                if (!InjectSyntheticPointerInput(dev, new[] { p }, 1))
                    return "up failed err=" + Marshal.GetLastWin32Error();
                if (taps > 1) System.Threading.Thread.Sleep(120);
            }
            return "ok taps=" + taps;
        }
        finally
        {
            DestroySyntheticPointerDevice(dev);
        }
    }

    // 长按专用：按住期间每 50ms 发一帧 UPDATE，模拟真实手指持续接触。
    // 之前用“按下后干等”的方式，接触在 ~515ms 就被系统结束（疑似 press-and-hold 右键转换），
    // 无法判断是长按逻辑坏还是注入没有心跳，所以单独做这条路径。
    private static string InjectTouchHold(int x, int y, int holdMs)
    {
        IntPtr dev = CreateSyntheticPointerDevice(2 /* PT_TOUCH */, 10, 1 /* DEFAULT */);
        if (dev == IntPtr.Zero)
            return "CreateSyntheticPointerDevice failed err=" + Marshal.GetLastWin32Error();
        try
        {
            POINTER_TOUCH_INFO info = new POINTER_TOUCH_INFO();
            info.pointerInfo.pointerType = 2;
            info.pointerInfo.pointerId = 0;
            info.pointerInfo.pointerFlags = 0x10000 | 0x2 | 0x4; // DOWN|INRANGE|INCONTACT
            info.touchMask = 0x1 | 0x2 | 0x4;
            info.orientation = 90; info.pressure = 32000;
            SetContact(ref info, x, y);
            POINTER_TYPE_INFO p = new POINTER_TYPE_INFO();
            p.type = 2;
            p.touchInfo = info;
            if (!InjectSyntheticPointerInput(dev, new[] { p }, 1))
                return "down failed err=" + Marshal.GetLastWin32Error();

            int frames = 0, elapsed = 0;
            while (elapsed < holdMs)
            {
                System.Threading.Thread.Sleep(50);
                elapsed += 50;
                info.pointerInfo.pointerFlags = 0x20000 | 0x2 | 0x4; // UPDATE|INRANGE|INCONTACT
                info.pointerInfo.frameId++;
                SetContact(ref info, x, y);
                p.touchInfo = info;
                if (!InjectSyntheticPointerInput(dev, new[] { p }, 1))
                    return "update@ " + elapsed + "ms failed err=" + Marshal.GetLastWin32Error();
                frames++;
            }

            info.pointerInfo.pointerFlags = 0x40000; // UP
            info.pointerInfo.frameId++;
            SetContact(ref info, x, y);
            p.touchInfo = info;
            if (!InjectSyntheticPointerInput(dev, new[] { p }, 1))
                return "up failed err=" + Marshal.GetLastWin32Error();
            return "ok hold=" + holdMs + " frames=" + frames;
        }
        finally
        {
            DestroySyntheticPointerDevice(dev);
        }
    }

    private static void SetContact(ref POINTER_TOUCH_INFO info, int x, int y)
    {
        int r = 8;
        info.rcContact.Left = x - r; info.rcContact.Top = y - r;
        info.rcContact.Right = x + r; info.rcContact.Bottom = y + r;
        info.rcContactRaw.Left = x - r; info.rcContactRaw.Top = y - r;
        info.rcContactRaw.Right = x + r; info.rcContactRaw.Bottom = y + r;
        info.pointerInfo.ptPixelLocation.X = x; info.pointerInfo.ptPixelLocation.Y = y;
        info.pointerInfo.ptPixelLocationRaw.X = x; info.pointerInfo.ptPixelLocationRaw.Y = y;
    }

    private static IntPtr WindowAt(int x, int y)
    {
        POINT p = new POINT { X = x, Y = y };
        return WindowFromPoint(p);
    }

    // 顶层窗口（WinUI 的内容桥可能是 GA_ROOT 自成一体的子窗口，再用 owner 归一）
    private static IntPtr RootAt(int x, int y)
    {
        IntPtr h = WindowAt(x, y);
        if (h == IntPtr.Zero) return h;
        IntPtr root = GetAncestor(h, 2 /*GA_ROOT*/);
        if (ClassOf(root) != "WinUIDesktopWin32WindowClass")
        {
            IntPtr owner = GetAncestor(h, 3 /*GA_ROOTOWNER*/);
            if (owner != IntPtr.Zero) root = owner;
        }
        return root;
    }

    private static IntPtr FindWindowByClass(string cls)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            if (ClassOf(h) == cls && IsWindowVisible(h)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static IntPtr FindWindowByTitle(string title)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            if (TitleOf(h) == title) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static IntPtr FindNotepad()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            string cls = ClassOf(h);
            string title = TitleOf(h);
            if (IsWindowVisible(h) && (cls == "Notepad" || title.Contains("记事本") || title.Contains("Notepad")))
            { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static IntPtr _notepadHwnd;   // 只清理自测自己拉起的记事本

    private static IntPtr EnsureNotepad()
    {
        IntPtr note = FindNotepad();
        if (note != IntPtr.Zero) return note;
        try
        {
            System.Diagnostics.Process.Start("notepad.exe");
            for (int i = 0; i < 25; i++)
            {
                System.Threading.Thread.Sleep(200);
                note = FindNotepad();
                if (note != IntPtr.Zero)
                {
                    _notepadHwnd = note;   // Win11 记事本是打包应用，按 HWND 关窗才可靠
                    return note;
                }
            }
        }
        catch { }
        return note;
    }

    private static bool LogContains(string text)
    {
        return LogTailText != null && LogTailText.Contains(text);
    }
    private static string LogTailText = "";

    private static string ReadAllLog()
    {
        if (_logPath == null || !File.Exists(_logPath)) return "";
        using (var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            byte[] buf = new byte[fs.Length];
            int n = fs.Read(buf, 0, buf.Length);
            return Encoding.UTF8.GetString(buf, 0, n);
        }
    }

    /// <summary>
    /// 铺一张纯色全屏背景窗口，用于验证自适应反色。窗口不激活、不进 Alt+Tab，
    /// 只参与普通 Z 序（指示条是 topmost，始终在它上面）。
    /// </summary>
    private static void RunBackdrop(string hex, int seconds)
    {
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        RunRectWindow(hex, seconds, 0, 0, sw, sh, false);
    }

    private static void RunRectWindow(string hex, int seconds, int px, int py, int pw, int ph, bool topmost)
    {
        uint color = ParseColorRef(hex);
        _wndProc = (h, msg, w, l) =>
        {
            if (msg == 0x0113 /*WM_TIMER*/ || msg == 0x0002 /*WM_DESTROY*/)
            {
                PostQuitMessage(0);
                return IntPtr.Zero;
            }
            return DefWindowProcW(h, msg, w, l);
        };
        IntPtr brush = CreateSolidBrush(color);
        WNDCLASSW wc = new WNDCLASSW();
        wc.style = 0;
        wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc);
        wc.hbrBackground = brush;
        wc.lpszClassName = "HomeIndicatorBackdrop";
        RegisterClassW(ref wc);
        uint ex = 0x08000000 /*WS_EX_NOACTIVATE*/;
        if (topmost) ex |= 0x00000008 /*WS_EX_TOPMOST*/;
        IntPtr hw = CreateWindowExW(ex, "HomeIndicatorBackdrop", "Backdrop",
            0x80000000 /*WS_POPUP*/ | 0x10000000 /*WS_VISIBLE*/, px, py, pw, ph,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        ShowWindow(hw, SW_SHOW);
        SetTimer(hw, 1, (uint)Math.Max(1, seconds) * 1000u, IntPtr.Zero);
        Console.WriteLine("BACKDROP hwnd=" + Desc(hw) + " rect=" + RectTextOf(hw) + " color=#" + hex +
                          " seconds=" + seconds + " topmost=" + topmost + " foreground=" + Desc(GetForegroundWindow()));
        while (GetMessageW(out MSG m, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref m);
            DispatchMessageW(ref m);
        }
        DestroyWindow(hw);
        Console.WriteLine("BACKDROP closed");
    }

    private static uint ParseColorRef(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 3)
            hex = new string(new[] { hex[0], hex[0], hex[1], hex[1], hex[2], hex[2] });
        int r = Convert.ToInt32(hex.Substring(0, 2), 16);
        int g = Convert.ToInt32(hex.Substring(2, 2), 16);
        int b = Convert.ToInt32(hex.Substring(4, 2), 16);
        return (uint)((b << 16) | (g << 8) | r); // COLORREF = 0x00BBGGRR
    }

    private static void Shot(string path)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN), vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (vw <= 1) { vx = 0; vy = 0; vw = GetSystemMetrics(SM_CXSCREEN); vh = GetSystemMetrics(SM_CYSCREEN); }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        BITMAPINFOHEADER bmi = new BITMAPINFOHEADER();
        bmi.biSize = 40;
        bmi.biWidth = vw;
        bmi.biHeight = vh;          // 正数 = 自下而上（BMP 原生顺序）
        bmi.biPlanes = 1;
        bmi.biBitCount = 32;
        bmi.biCompression = 0;

        IntPtr bits = IntPtr.Zero;
        IntPtr dib = CreateDIBSection(screenDc, ref bmi, 0, out bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero || bits == IntPtr.Zero)
        {
            Console.WriteLine("SHOT failed: CreateDIBSection error=" + Marshal.GetLastWin32Error());
            DeleteDC(memDc); ReleaseDC(IntPtr.Zero, screenDc);
            return;
        }
        IntPtr old = SelectObject(memDc, dib);
        bool ok = BitBlt(memDc, 0, 0, vw, vh, screenDc, vx, vy, SRCCOPY);

        if (ok)
        {
            int bytes = vw * vh * 4;
            byte[] buf = new byte[bytes];
            Marshal.Copy(bits, buf, 0, bytes);

            using (var bw = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read)))
            {
                bw.Write((ushort)0x4D42);
                bw.Write(14 + 40 + bytes);
                bw.Write((ushort)0);
                bw.Write((ushort)0);
                bw.Write(14 + 40);
                bw.Write(40);
                bw.Write(vw);
                bw.Write(vh);
                bw.Write((short)1);
                bw.Write((short)32);
                bw.Write(0);
                bw.Write(bytes);
                bw.Write(2835);
                bw.Write(2835);
                bw.Write(0);
                bw.Write(0);
                bw.Write(buf);
            }
            Console.WriteLine("SHOT saved=" + path + " size=" + vw + "x" + vh + " origin=" + vx + "," + vy);

            // 采样：白条中心 / 条带内非白条处 / 条带上方，用于判定自适应配色是否生效
            IntPtr ind = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            if (ind != IntPtr.Zero)
            {
                RECT r; GetWindowRect(ind, out r);
                uint dpiX = 96;
                GetDpiForMonitor(MonitorFromPoint(new POINT { X = (r.Left + r.Right) / 2, Y = r.Top }, 2), 0, out dpiX, out _);
                int px = (r.Left + r.Right) / 2;
                int pillY = r.Bottom - (int)Math.Round(4 * dpiX / 96.0);   // 条下边缘=窗口下边缘，条高 8dip
                int bandX = r.Left + (r.Right - r.Left) / 5;
                SamplePixels(buf, vw, vh, vx, vy, px, pillY, bandX, r.Top + (r.Bottom - r.Top) / 3, px, r.Top - 24);
                PrintPixel("screen-center", buf, vw, vh, vx, vy, vx + vw / 2, vy + vh / 3);
            }
        }
        else
        {
            Console.WriteLine("SHOT failed: BitBlt error=" + Marshal.GetLastWin32Error());
        }

        SelectObject(memDc, old);
        DeleteObject(dib);
        DeleteDC(memDc);
        ReleaseDC(IntPtr.Zero, screenDc);
    }

    private static void SamplePixels(byte[] buf, int vw, int vh, int vx, int vy,
        int px1, int py1, int px2, int py2, int px3, int py3)
    {
        PrintPixel("pill-center", buf, vw, vh, vx, vy, px1, py1);
        PrintPixel("band-inside", buf, vw, vh, vx, vy, px2, py2);
        PrintPixel("above-band", buf, vw, vh, vx, vy, px3, py3);
    }

    private static void PrintPixel(string tag, byte[] buf, int vw, int vh, int vx, int vy, int x, int y)
    {
        int ix = x - vx, iy = y - vy;
        if (ix < 0 || iy < 0 || ix >= vw || iy >= vh) { Console.WriteLine("PIXEL " + tag + " out-of-range " + x + "," + y); return; }
        // DIB 自下而上：文件/缓冲区第 0 行对应屏幕最底部
        int row = vh - 1 - iy;
        int i = (row * vw + ix) * 4;
        Console.WriteLine("PIXEL " + tag + " at=" + x + "," + y + " BGR=" + buf[i] + "," + buf[i + 1] + "," + buf[i + 2]);
    }

    private static void DumpTaskbar()
    {
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        uint dpi = 96;
        GetDpiForMonitor(MonitorFromPoint(new POINT { X = sw / 2, Y = sh / 2 }, 2), 0, out dpi, out _);
        Console.WriteLine("screen=" + sw + "x" + sh + " dpi=" + dpi + " (" + (dpi * 100 / 96) + "%)");

        RECT wa = new RECT();
        SystemParametersInfo(0x0030 /* SPI_GETWORKAREA */, 0, ref wa, 0);
        Console.WriteLine("workarea=" + wa.Left + "," + wa.Top + "," + wa.Right + "," + wa.Bottom);

        IntPtr mon = MonitorFromPoint(new POINT { X = sw / 2, Y = sh / 2 }, 2);
        var mi = new MONITORINFO(); mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
        if (GetMonitorInfoW(mon, ref mi))
            Console.WriteLine("monitor rcMonitor=" + mi.rcMonitor.Left + "," + mi.rcMonitor.Top + "," + mi.rcMonitor.Right + "," + mi.rcMonitor.Bottom +
                              " rcWork=" + mi.rcWork.Left + "," + mi.rcWork.Top + "," + mi.rcWork.Right + "," + mi.rcWork.Bottom);

        var abd = new APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
        long state = (long)SHAppBarMessage(4 /* ABM_GETSTATE */, ref abd);
        Console.WriteLine("appbarState=0x" + state.ToString("X") + " autohide=" + ((state & 1) != 0));

        var pos = new APPBARDATA(); pos.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
        long posOk = (long)SHAppBarMessage(5 /* ABM_GETTASKBARPOS */, ref pos);
        Console.WriteLine("appbarPos ok=" + posOk + " edge=" + pos.uEdge +
                          " rect=" + pos.l + "," + pos.t + "," + pos.r + "," + pos.b);

        foreach (string cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            IntPtr h = FindWindowW(cls, null);
            if (h == IntPtr.Zero) { Console.WriteLine(cls + " <none>"); continue; }
            RECT r; GetWindowRect(h, out r);
            RECT cr; GetClientRect(h, out cr);
            string rgn = "";
            IntPtr hr = CreateRectRgn(0, 0, 0, 0);
            int type = GetWindowRgn(h, hr);
            RECT box;
            if (type > 1 && GetRgnBox(hr, out box) > 0)
            {
                int visTop = r.Top + box.Top;
                rgn = " rgnType=" + type + " rgnBox=" + box.Left + "," + box.Top + "," + box.Right + "," + box.Bottom +
                      " visibleTop=" + visTop + " visibleHpx=" + (r.Bottom - visTop) +
                      " visibleHdip=" + ((r.Bottom - visTop) * 96.0 / dpi).ToString("0.0");
            }
            else rgn = " rgnType=" + type + " <no region>";
            Console.WriteLine(cls + " hwnd=0x" + h.ToInt64().ToString("X") + " rect=" +
                              r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom +
                              " (" + (r.Right - r.Left) + "x" + (r.Bottom - r.Top) + ")" +
                              " client=" + cr.Right + "x" + cr.Bottom +
                              " visible=" + IsWindowVisible(h) +
                              " heightDip=" + ((r.Bottom - r.Top) * 96.0 / dpi).ToString("0.0") + rgn);
        }
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
            {
                Console.WriteLine("ExpandableTaskbar=" + (k == null ? "?" : k.GetValue("ExpandableTaskbar")?.ToString() ?? "<null>"));
            }
        }
        catch (Exception ex) { Console.WriteLine("registry read error=" + ex.Message); }

        IntPtr ind = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
        if (ind != IntPtr.Zero)
        {
            RECT r; GetWindowRect(ind, out r);
            RECT cr; GetClientRect(ind, out cr);
            POINT p = new POINT { X = 0, Y = 0 };
            ClientToScreen(ind, ref p);
            Console.WriteLine("indicator rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom +
                              " (" + (r.Right - r.Left) + "x" + (r.Bottom - r.Top) + ")" +
                              " client=" + cr.Right + "x" + cr.Bottom +
                              " clientOrigin=" + (p.X - r.Left) + "," + (p.Y - r.Top) +
                              " heightDip=" + ((r.Bottom - r.Top) * 96.0 / dpi).ToString("0.0"));
            IntPtr hr2 = CreateRectRgn(0, 0, 0, 0);
            int type2 = GetWindowRgn(ind, hr2);
            RECT b2;
            if (type2 > 1 && GetRgnBox(hr2, out b2) > 0)
                Console.WriteLine("indicator rgnType=" + type2 + " rgnBox=" + b2.Left + "," + b2.Top + "," + b2.Right + "," + b2.Bottom +
                                  " clientBottomScreen=" + (cr.Bottom + (p.Y - r.Top) + r.Top));
        }
    }

    /// <summary>读取「任务栏可见上沿 / 条 rect / 条客户区底边」。</summary>
    private static bool GetDock(out int visTop, out RECT bar, out int clientBottom)
    {
        visTop = 0; bar = new RECT(); clientBottom = 0;
        IntPtr tb = FindWindowW("Shell_TrayWnd", null);
        IntPtr ind = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
        if (tb == IntPtr.Zero || ind == IntPtr.Zero) return false;
        RECT tr; GetWindowRect(tb, out tr);
        visTop = tr.Top;
        IntPtr hr = CreateRectRgn(0, 0, 0, 0);
        int type = GetWindowRgn(tb, hr);
        RECT box = new RECT();
        if (type > 1 && GetRgnBox(hr, out box) > 0) visTop = tr.Top + box.Top;

        GetWindowRect(ind, out bar);
        RECT cr; GetClientRect(ind, out cr);
        POINT p = new POINT { X = 0, Y = 0 };
        ClientToScreen(ind, ref p);
        clientBottom = p.Y + cr.Bottom;
        return true;
    }

    /// <summary>打印「任务栏可见上沿 / 条 rect / 间隙」三个数，返回 true 表示任务栏处于展开态（可见高 > 100px）。</summary>
    private static bool ProbeDock(string tag)
    {
        int visTop, clientBottom; RECT ir;
        if (!GetDock(out visTop, out ir, out clientBottom))
        {
            Console.WriteLine("DOCK " + tag + " missing");
            return false;
        }
        IntPtr tb = FindWindowW("Shell_TrayWnd", null);
        RECT tr; GetWindowRect(tb, out tr);
        int gap = visTop - clientBottom;
        int visibleH = tr.Bottom - visTop;
        Console.WriteLine("DOCK " + tag + " tbVisibleTop=" + visTop + " tbVisibleH=" + visibleH +
                          " tbVisibleDip=" + (visibleH * 96.0 / 168).ToString("0.0") +
                          " bar=" + ir.Left + "," + ir.Top + "," + ir.Right + "," + ir.Bottom +
                          " (" + (ir.Right - ir.Left) + "x" + (ir.Bottom - ir.Top) + ")" +
                          " clientBottom=" + clientBottom + " gap=" + gap + "px");
        return visibleH > 100;
    }

    /// <summary>点击指定屏幕坐标让任务栏浮层展开，按 25ms 采样条的上沿轨迹，落位稳定后截图。</summary>
    private static void RunExpand(int x, int y, string shotPath)
    {
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        IntPtr fg0 = GetForegroundWindow();
        RECT fr; GetWindowRect(fg0, out fr);
        if (fr.Left <= 2 && fr.Top <= 2 && (fr.Right - fr.Left) >= sw - 4 && (fr.Bottom - fr.Top) >= sh - 4)
        {
            // 前台是无边框全屏（会盖住任务栏），先按 Esc 退出，否则点击落到视频而不是任务栏
            Console.WriteLine("== foreground fullscreen, send ESC. fg=" + Desc(fg0));
            SendKey(0x1B);
            System.Threading.Thread.Sleep(900);
            GetWindowRect(fg0, out fr);
            Console.WriteLine("== after ESC fg rect=" + fr.Left + "," + fr.Top + "," + fr.Right + "," + fr.Bottom);
        }
        Console.WriteLine("== expand click " + x + "," + y + " under=" + Desc(WindowAt(x, y)));
        ProbeDock("before");
        Click(x, y);
        var traj = new System.Text.StringBuilder();
        long t0 = Environment.TickCount64;
        int prev = int.MinValue, last = int.MinValue, stable = 0;
        bool got = false;
        for (int i = 0; i < 60; i++)
        {
            System.Threading.Thread.Sleep(25);
            int visTop, clientBottom; RECT bar;
            if (!GetDock(out visTop, out bar, out clientBottom)) break;
            if (bar.Top != prev) { traj.Append((Environment.TickCount64 - t0) + "ms:" + bar.Top + " "); prev = bar.Top; }
            if (visTop < 1500) got = true;
            if (got)
            {
                // 只有「条底边正好贴着任务栏可见上沿（间隙 0~2px）」且连续 4 次不变，才算落位完成，
                // 否则会在去抖等待/动画起跳前就误判为稳定并提前截图。
                bool docked = Math.Abs(clientBottom - (visTop - 1)) <= 2;
                if (docked && bar.Top == last) stable++; else stable = 0;
                last = bar.Top;
                if (stable >= 4) break;
            }
        }
        Console.WriteLine("TRAJ barTop " + traj.ToString().TrimEnd());
        ProbeDock("settled");
        if (got) Shot(shotPath);
        Console.WriteLine("fg before=" + Desc(fg0));
        Console.WriteLine("fg after =" + Desc(GetForegroundWindow()));
        Console.WriteLine("== expand result=" + (got ? "EXPANDED" : "NOT-EXPANDED"));
    }

    /// <summary>点击任务栏以外的位置使其收起，按 25ms 采样条的上沿轨迹，落位稳定后截图。</summary>
    private static void RunCollapse(string shotPath, int x, int y)
    {
        int visTop0, cb0; RECT bar0;
        if (!GetDock(out visTop0, out bar0, out cb0)) { Console.WriteLine("== collapse: no dock"); return; }
        if (x <= 0) x = (bar0.Left + bar0.Right) / 2;
        if (y <= 0) y = bar0.Top - 2;
        Console.WriteLine("== collapse swipe " + x + "," + y + "->" + (y + 130) + " under=" + Desc(WindowAt(x, y + 20)));
        ProbeDock("before");
        Swipe(x, y, x, y + 130, 8, 12, 0);
        var traj = new System.Text.StringBuilder();
        long t0 = Environment.TickCount64;
        int prev = int.MinValue, last = int.MinValue, stable = 0;
        bool got = false;
        for (int i = 0; i < 60; i++)
        {
            System.Threading.Thread.Sleep(25);
            int visTop, clientBottom; RECT bar;
            if (!GetDock(out visTop, out bar, out clientBottom)) break;
            if (bar.Top != prev) { traj.Append((Environment.TickCount64 - t0) + "ms:" + bar.Top + " "); prev = bar.Top; }
            if (visTop > 1500) got = true;
            if (got)
            {
                bool docked = Math.Abs(clientBottom - (visTop - 1)) <= 2;
                if (docked && bar.Top == last) stable++; else stable = 0;
                last = bar.Top;
                if (stable >= 4) break;
            }
        }
        Console.WriteLine("TRAJ barTop " + traj.ToString().TrimEnd());
        ProbeDock("settled");
        Shot(shotPath);
        Console.WriteLine("== collapse result=" + (got ? "COLLAPSED" : "NOT-COLLAPSED"));
    }

    /// <summary>触发任务栏展开，按 ~10ms 采样条的上沿，用来证明是逐帧连续逼近而不是分段跳。</summary>
    private static void RunExpandTrace(int x, int y)
    {
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        IntPtr fg = GetForegroundWindow();
        RECT fr; GetWindowRect(fg, out fr);
        if (fr.Left <= 2 && fr.Top <= 2 && (fr.Right - fr.Left) >= sw - 4 && (fr.Bottom - fr.Top) >= sh - 4)
        {
            SendKey(0x1B);
            System.Threading.Thread.Sleep(900);
        }
        ProbeDock("before");
        Click(x, y);
        long t0 = Environment.TickCount64;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 90; i++)
        {
            System.Threading.Thread.Sleep(6);
            int vt, cb; RECT b;
            if (!GetDock(out vt, out b, out cb)) continue;
            sb.Append(Environment.TickCount64 - t0).Append(':').Append(b.Top).Append(' ');
        }
        ProbeDock("after");
        Console.WriteLine("TRACE10 " + sb.ToString().TrimEnd());
    }

    /// <summary>完整拖动手势：按下 → 逐段上移 → 停住 → 松手回弹，全程采样条的上沿。</summary>
    private static void RunDragTrace(string shotPath)
    {
        int visTop, cb; RECT bar;
        if (!GetDock(out visTop, out bar, out cb)) { Console.WriteLine("DRAGTRACE no bar"); return; }
        int cx = (bar.Left + bar.Right) / 2;
        int y0 = (bar.Top + bar.Bottom) / 2;
        Console.WriteLine("== drag start at " + cx + "," + y0 + " baselineTop=" + bar.Top + " visTop=" + visTop);
        ProbeDock("before");

        var sb = new System.Text.StringBuilder();
        long t0 = Environment.TickCount64;
        MoveToExact(cx, y0);
        System.Threading.Thread.Sleep(80);
        MouseDown();
        System.Threading.Thread.Sleep(30);

        int py = y0;
        for (int i = 0; i < 14; i++)
        {
            py -= 12;
            MoveToExact(cx, py);
            System.Threading.Thread.Sleep(20);
            int vt, c2; RECT b2;
            if (GetDock(out vt, out b2, out c2))
                sb.Append(Environment.TickCount64 - t0).Append(':').Append(b2.Top).Append('/').Append(py).Append(' ');
        }
        for (int i = 0; i < 6; i++)
        {
            System.Threading.Thread.Sleep(24);
            int vt, c3; RECT b3;
            if (GetDock(out vt, out b3, out c3))
                sb.Append(Environment.TickCount64 - t0).Append(':').Append(b3.Top).Append("/hold ");
        }
        MouseUp();
        long releaseAt = Environment.TickCount64 - t0;
        for (int i = 0; i < 50; i++)
        {
            System.Threading.Thread.Sleep(10);
            int vt, c4; RECT b4;
            if (GetDock(out vt, out b4, out c4))
                sb.Append(Environment.TickCount64 - t0).Append(':').Append(b4.Top).Append(' ');
        }
        Console.WriteLine("DRAGTRACE releaseAt=" + releaseAt + "ms");
        Console.WriteLine("DRAGTRACE " + sb.ToString().TrimEnd());
        ProbeDock("after");
        Shot(shotPath);
    }

    /// <summary>
    /// 高频采样 Shell_TrayWnd 的真实可见上沿（GetWindowRgn 的 box 上沿）。
    /// 目的：确认平板任务栏浮层展开/收起动画途中，区域是否逐步变化、还是只在起止两端跳变。
    /// </summary>
    private static void SampleTaskbar(int ms)
    {
        IntPtr tb = FindWindowW("Shell_TrayWnd", null);
        if (tb == IntPtr.Zero) { Console.WriteLine("sample: Shell_TrayWnd <none>"); return; }
        Console.WriteLine("sample start tb=0x" + tb.ToString("X") + " dur=" + ms);
        long end = Environment.TickCount64 + ms;
        long t0 = Environment.TickCount64;
        int lastTop = int.MinValue, lastWork = int.MinValue;
        while (Environment.TickCount64 < end)
        {
            RECT r; GetWindowRect(tb, out r);
            IntPtr hr = CreateRectRgn(0, 0, 0, 0);
            int type = GetWindowRgn(tb, hr);
            RECT box = new RECT();
            if (type > 1) GetRgnBox(hr, out box);
            DeleteObject(hr);
            int visTop = (type > 1) ? r.Top + box.Top : r.Top;
            var mi2 = new MONITORINFO(); mi2.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            int workBottom = -1;
            if (GetMonitorInfoW(MonitorFromPoint(new POINT { X = 1200, Y = 800 }, 2), ref mi2))
                workBottom = mi2.rcWork.Bottom;
            if (visTop != lastTop || workBottom != lastWork)
            {
                lastTop = visTop; lastWork = workBottom;
                Console.WriteLine((Environment.TickCount64 - t0) + "ms visTop=" + visTop +
                                  " visibleH=" + (r.Bottom - visTop) +
                                  " workBottom=" + workBottom +
                                  " rgnType=" + type + " rectTop=" + r.Top);
            }
            System.Threading.Thread.Sleep(25);
        }
        Console.WriteLine("sample end");
    }

    private static void Diag()
    {
        IntPtr ind = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
        RECT r; GetWindowRect(ind, out r);
        int cx = (r.Left + r.Right) / 2, y = r.Bottom - 12;
        Console.WriteLine("ind=" + Desc(ind) + " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom);
        LogTailSinceMark();
        MoveTo(cx, y);
        System.Threading.Thread.Sleep(300);
        POINT cp; GetCursorPos(out cp);
        IntPtr hr = RootAt(cp.X, cp.Y);
        Console.WriteLine("cursor=" + cp.X + "," + cp.Y + " rootUnder=" + Desc(hr) + " isIndicator=" + (hr == ind));
        MouseDown();
        System.Threading.Thread.Sleep(300);
        Console.WriteLine("--- log after down ---\n" + LogTailSinceMark());
        MouseUp();
        System.Threading.Thread.Sleep(400);
        Console.WriteLine("--- log after up ---\n" + LogTailSinceMark());
    }

    private static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        _logPath = args.Length > 0 ? args[0] : DefaultLogPath();
        Console.WriteLine("WinUITest log=" + _logPath);
        _logPos = new FileInfo(_logPath).Exists ? new FileInfo(_logPath).Length : 0;

        if (args.Length > 1 && args[1] == "backdrop")
        {
            RunBackdrop(args.Length > 2 ? args[2] : "FFFFFF", args.Length > 3 ? int.Parse(args[3]) : 8);
            return;
        }
        if (args.Length > 1 && args[1] == "patch")
        {
            // patch <hex> <x> <y> <w> <h> <seconds>
            RunRectWindow(args[2], int.Parse(args[7]), int.Parse(args[3]), int.Parse(args[4]),
                          int.Parse(args[5]), int.Parse(args[6]), true);
            return;
        }
        if (args.Length > 1 && args[1] == "shot")
        {
            Shot(args.Length > 2 ? args[2] : Path.Combine(AppContext.BaseDirectory, "shot.bmp"));
            return;
        }
        if (args.Length > 1 && args[1] == "move")
        {
            SetCursorPos(int.Parse(args[2]), int.Parse(args[3]));
            Console.WriteLine("MOVE to " + args[2] + "," + args[3]);
            return;
        }
        if (args.Length > 1 && args[1] == "taskbar")
        {
            DumpTaskbar();
            return;
        }
        if (args.Length > 1 && args[1] == "sample")
        {
            // sample <ms>：高频采样任务栏可见上沿，用于观察浮层展开/收起动画中途的真实值
            SampleTaskbar(args.Length > 2 ? int.Parse(args[2]) : 6000);
            return;
        }
        if (args.Length > 1 && args[1] == "setstate")
        {
            // setstate <0|1>：切换任务栏自动隐藏（ABM_SETSTATE），用于验证贴合是否跟随工作区变化。
            int want = args.Length > 2 ? int.Parse(args[2]) : 0;
            var d = new APPBARDATA(); d.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
            d.lParam = (IntPtr)(want != 0 ? 1 : 0);
            long setRes = (long)SHAppBarMessage(10 /* ABM_SETSTATE */, ref d);
            Console.WriteLine("SETSTATE autohide=" + (want != 0) + " result=" + setRes);
            return;
        }
        if (args.Length > 1 && args[1] == "diag") { Diag(); return; }
        if (args.Length > 3 && args[1] == "expand")
        {
            RunExpand(int.Parse(args[2]), int.Parse(args[3]),
                args.Length > 4 ? args[4] : Path.Combine(AppContext.BaseDirectory, "expand.bmp"));
            return;
        }
        if (args.Length > 1 && args[1] == "expandtrace")
        {
            RunExpandTrace(int.Parse(args[2]), int.Parse(args[3]));
            return;
        }
        if (args.Length > 1 && args[1] == "dragtrace")
        {
            RunDragTrace(args.Length > 2 ? args[2] : Path.Combine(AppContext.BaseDirectory, "drag.bmp"));
            return;
        }
        if (args.Length > 1 && args[1] == "collapse")
        {
            RunCollapse(args.Length > 2 ? args[2] : Path.Combine(AppContext.BaseDirectory, "collapse.bmp"),
                args.Length > 3 ? int.Parse(args[3]) : 0,
                args.Length > 4 ? int.Parse(args[4]) : 0);
            return;
        }
        if (args.Length > 3 && args[1] == "clickat")
        {
            int x = int.Parse(args[2]), y = int.Parse(args[3]);
            IntPtr fg0 = GetForegroundWindow();
            POINT cp; MoveTo(x, y); System.Threading.Thread.Sleep(200); GetCursorPos(out cp);
            Console.WriteLine("cursor=" + cp.X + "," + cp.Y + " under=" + Desc(RootAt(cp.X, cp.Y)));
            Click(x, y); System.Threading.Thread.Sleep(800);
            Console.WriteLine("fg before=" + Desc(fg0));
            Console.WriteLine("fg after =" + Desc(GetForegroundWindow()));
            return;
        }
        if (args.Length > 1 && args[1] == "rect")
        {
            IntPtr w = FindWindowByTitle(args.Length > 2 ? args[2] : "Surface(TM) 小白条 Beta 5 设置");
            RECT rr; GetWindowRect(w, out rr);
            Console.WriteLine(Desc(w) + " rect=" + rr.Left + "," + rr.Top + "," + rr.Right + "," + rr.Bottom);
            return;
        }
        if (args.Length > 1 && args[1] == "activate")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int fx = (rr.Left + rr.Right) / 2, fy = rr.Bottom - 12;
            LogTailSinceMark();
            bool ok = SetForegroundWindow(w);
            System.Threading.Thread.Sleep(300);
            Console.WriteLine("SetForegroundWindow=" + ok + " fg=" + Desc(GetForegroundWindow()));
            Click(fx, fy);
            System.Threading.Thread.Sleep(500);
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            return;
        }
        if (args.Length > 1 && args[1] == "click2")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int fx = (rr.Left + rr.Right) / 2, fy = rr.Bottom - 12;
            LogTailSinceMark();
            MoveTo(fx, fy); System.Threading.Thread.Sleep(250);
            MoveTo(fx, fy - 2); System.Threading.Thread.Sleep(250);
            MouseDown(); System.Threading.Thread.Sleep(400);
            MoveTo(fx + 2, fy - 2); System.Threading.Thread.Sleep(150);
            MouseUp(); System.Threading.Thread.Sleep(500);
            MouseDown(); System.Threading.Thread.Sleep(200); MouseUp();
            System.Threading.Thread.Sleep(600);
            Console.WriteLine("fg=" + Desc(GetForegroundWindow()));
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            return;
        }
        if (args.Length > 1 && args[1] == "noactoff")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int fx = (rr.Left + rr.Right) / 2, fy = rr.Bottom - 12;
            long ex0 = (long)GetWindowLongPtrW(w, GWL_EXSTYLE);
            LogTailSinceMark();
            SetWindowLongPtrW(w, GWL_EXSTYLE, (IntPtr)(ex0 & ~WS_EX_NOACTIVATE));
            System.Threading.Thread.Sleep(200);
            Console.WriteLine("ex before=0x" + ex0.ToString("X8") + " after=0x" + ((long)GetWindowLongPtrW(w, GWL_EXSTYLE)).ToString("X8"));
            Click(fx, fy);
            System.Threading.Thread.Sleep(600);
            Console.WriteLine("fg=" + Desc(GetForegroundWindow()));
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            SetWindowLongPtrW(w, GWL_EXSTYLE, (IntPtr)ex0);
            Console.WriteLine("ex restored=0x" + ((long)GetWindowLongPtrW(w, GWL_EXSTYLE)).ToString("X8"));
            return;
        }
        if (args.Length > 1 && args[1] == "touch")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int fx = (rr.Left + rr.Right) / 2, fy = (rr.Top + rr.Bottom) / 2;
            string sub = args.Length > 2 ? args[2] : "swipe";
            LogTailSinceMark();
            Console.WriteLine("WIN before=" + RectTextOf(w) + " touch_at=" + fx + "," + fy);
            string res;
            if (sub == "long" || sub == "hold")
            {
                int ms = args.Length > 3 ? int.Parse(args[3]) : 900;
                res = InjectTouchHold(fx, fy, ms);
            }
            else if (sub == "taps")
            {
                int n = args.Length > 3 ? int.Parse(args[3]) : 5;
                res = InjectTouchSwipe(fx, fy, fx, fy, 0, 40, n);
            }
            else if (sub == "drag")
            {
                int dy = args.Length > 3 ? int.Parse(args[3]) : 80;
                int steps = args.Length > 4 ? int.Parse(args[4]) : 16;
                int stepMs = args.Length > 5 ? int.Parse(args[5]) : 15;
                res = InjectTouchSwipe(fx, fy, fx, fy - dy, steps, 0, 1, stepMs);
            }
            else if (sub == "hdrag")
            {
                int dx = args.Length > 3 ? int.Parse(args[3]) : 200;
                int steps = args.Length > 4 ? int.Parse(args[4]) : 20;
                int stepMs = args.Length > 5 ? int.Parse(args[5]) : 15;
                res = InjectTouchSwipe(fx, fy, fx + dx, fy, steps, 0, 1, stepMs);
            }
            else if (sub == "diag")
            {
                // 斜向划动：用于验证“方向判定角度”。dx 向右为正，dy 向上为正。
                int dx = args.Length > 3 ? int.Parse(args[3]) : 60;
                int dy = args.Length > 4 ? int.Parse(args[4]) : 60;
                int steps = args.Length > 5 ? int.Parse(args[5]) : 16;
                int stepMs = args.Length > 6 ? int.Parse(args[6]) : 15;
                res = InjectTouchSwipe(fx, fy, fx + dx, fy - dy, steps, 0, 1, stepMs);
            }
            else if (sub == "down")
            {
                int dy = args.Length > 3 ? int.Parse(args[3]) : 40;
                res = InjectTouchSwipe(fx, fy, fx, fy + dy, 8, 0);
            }
            else
            {
                int dy = args.Length > 3 ? int.Parse(args[3]) : 90;
                res = InjectTouchSwipe(fx, fy, fx, fy - dy, 10, 0);
            }
            System.Threading.Thread.Sleep(700);
            Console.WriteLine("inject=" + res);
            Console.WriteLine("WIN after=" + RectTextOf(w));
            Console.WriteLine("fg=" + Desc(GetForegroundWindow()));
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            return;
        }

        if (args.Length > 1 && args[1] == "clickn")
        {
            int n = int.Parse(args[2]);
            int iv = args.Length > 3 ? int.Parse(args[3]) : 70;
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int x = (rr.Left + rr.Right) / 2, y = (rr.Top + rr.Bottom) / 2;
            Console.WriteLine("WIN before=" + RectTextOf(w) + " at=" + x + "," + y +
                              " ex=0x" + ((long)GetWindowLongPtrW(w, GWL_EXSTYLE)).ToString("X8"));
            for (int i = 1; i <= n; i++)
            {
                MoveToExact(x, y); System.Threading.Thread.Sleep(iv);
                MoveToExact(x, y - 2); System.Threading.Thread.Sleep(iv);
                MouseDown(); System.Threading.Thread.Sleep(iv); MouseUp();
                System.Threading.Thread.Sleep(iv);
                if (i % 10 == 0 || i == n)
                    Console.WriteLine("click#" + i + " rect=" + RectTextOf(w) + " ex=0x" +
                        ((long)GetWindowLongPtrW(w, GWL_EXSTYLE)).ToString("X8") +
                        " vis=" + IsWindowVisible(w));
            }
            Console.WriteLine("WIN after=" + RectTextOf(w));
            return;
        }
        if (args.Length > 1 && args[1] == "rclick")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int x = (rr.Left + rr.Right) / 2, y = (rr.Top + rr.Bottom) / 2;
            LogTailSinceMark();
            MoveToExact(x, y); System.Threading.Thread.Sleep(200);
            MoveToExact(x, y - 2); System.Threading.Thread.Sleep(200);
            SendMouse(0x0008, 0, 0, 0);   // RIGHTDOWN
            System.Threading.Thread.Sleep(80);
            SendMouse(0x0010, 0, 0, 0);   // RIGHTUP
            System.Threading.Thread.Sleep(900);
            Console.WriteLine("fg=" + Desc(GetForegroundWindow()));
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            return;
        }
        if (args.Length > 1 && args[1] == "hotkey")
        {
            LogTailSinceMark();
            // 真实全局热键路径：Ctrl+Alt+H（不是伪造 WM_HOTKEY）
            INPUT k1 = new INPUT(); k1.type = 1; k1.u.ki.wVk = 0x11;              // CTRL down
            INPUT k2 = new INPUT(); k2.type = 1; k2.u.ki.wVk = 0x12;              // ALT down
            INPUT k3 = new INPUT(); k3.type = 1; k3.u.ki.wVk = 0x48;              // H down
            INPUT k4 = new INPUT(); k4.type = 1; k4.u.ki.wVk = 0x48; k4.u.ki.dwFlags = 2;
            INPUT k5 = new INPUT(); k5.type = 1; k5.u.ki.wVk = 0x12; k5.u.ki.dwFlags = 2;
            INPUT k6 = new INPUT(); k6.type = 1; k6.u.ki.wVk = 0x11; k6.u.ki.dwFlags = 2;
            uint sent = SendInput(6, new[] { k1, k2, k3, k4, k5, k6 }, Marshal.SizeOf(typeof(INPUT)));
            Console.WriteLine("SendInput ctrl+alt+H sent=" + sent + " err=" + Marshal.GetLastWin32Error());
            System.Threading.Thread.Sleep(1000);
            Console.WriteLine("fg=" + Desc(GetForegroundWindow()));
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            return;
        }
        if (args.Length > 1 && args[1] == "swipeup")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int x = (rr.Left + rr.Right) / 2;
            LogTailSinceMark();
            Swipe(x, rr.Bottom - 4, x, rr.Top - 110, 10, 12, 0);
            System.Threading.Thread.Sleep(900);
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            Console.WriteLine("foreground=" + Desc(GetForegroundWindow()));
            return;
        }
        if (args.Length > 1 && args[1] == "swipedown")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int x = (rr.Left + rr.Right) / 2;
            LogTailSinceMark();
            // 从条上边缘上方 2px 起手，向下滑
            Swipe(x, rr.Top - 2, x, rr.Bottom + 60, 8, 12, 0);
            System.Threading.Thread.Sleep(900);
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            return;
        }
        if (args.Length > 1 && args[1] == "press3")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int cy = rr.Top + (rr.Bottom - rr.Top) / 2;
            int[] xs = { rr.Left + 8, (rr.Left + rr.Right) / 2, rr.Right - 8 };
            string[] names = { "left", "middle", "right" };
            Console.WriteLine("WIN rect=" + RectTextOf(w));
            LogTailSinceMark();
            for (int i = 0; i < 3; i++)
            {
                Console.WriteLine("== press " + names[i] + " at " + xs[i] + "," + cy);
                MoveToExact(xs[i], cy); System.Threading.Thread.Sleep(150);
                MoveToExact(xs[i], cy - 1); System.Threading.Thread.Sleep(150);
                MouseDown(); System.Threading.Thread.Sleep(400); MouseUp();
                System.Threading.Thread.Sleep(700);
                Console.WriteLine(LogTailSinceMark());
            }
            Console.WriteLine("WIN rect_after=" + RectTextOf(w));
            return;
        }
        if (args.Length > 1 && args[1] == "outside2")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int mx = (rr.Left + rr.Right) / 2, my = (rr.Top + rr.Bottom) / 2;
            POINT[] pts = new POINT[4];
            pts[0].X = mx; pts[0].Y = rr.Top - 2;
            pts[1].X = mx; pts[1].Y = rr.Bottom + 2;
            pts[2].X = rr.Left - 2; pts[2].Y = my;
            pts[3].X = rr.Right + 2; pts[3].Y = my;
            string[] names = { "above2", "below2", "left2", "right2" };
            Console.WriteLine("WIN rect=" + RectTextOf(w));
            LogTailSinceMark();
            for (int i = 0; i < 4; i++)
            {
                MoveToExact(pts[i].X, pts[i].Y); System.Threading.Thread.Sleep(150);
                POINT cp; GetCursorPos(out cp);
                string under = Desc(RootAt(cp.X, cp.Y));
                MouseDown(); System.Threading.Thread.Sleep(60); MouseUp();
                System.Threading.Thread.Sleep(400);
                Console.WriteLine(names[i] + " at " + pts[i].X + "," + pts[i].Y + " under=" + under);
            }
            System.Threading.Thread.Sleep(600);
            Console.WriteLine("--- log ---\n" + LogTailSinceMark());
            Console.WriteLine("WIN rect_after=" + RectTextOf(w));
            return;
        }
        if (args.Length > 1 && args[1] == "hover")
        {
            IntPtr w = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
            RECT rr; GetWindowRect(w, out rr);
            int hvx = (rr.Left + rr.Right) / 2;
            IntPtr hvTarget = FindNotepad();
            if (hvTarget == IntPtr.Zero) hvTarget = GetForegroundWindow();
            EnsureForeground(hvTarget);
            LogTailSinceMark();
            // 上滑并原地悬停 420ms（超过 hover_ms=300）
            Swipe(hvx, rr.Bottom - 12, hvx, rr.Top - 110, 10, 12, 420);
            System.Threading.Thread.Sleep(900);
            Console.WriteLine("--- log ---\n" + Tail(LogTailSinceMark()));
            Console.WriteLine("--- 前台窗口 ---\n" + Desc(GetForegroundWindow()));
            Console.WriteLine("--- 可见顶层窗口 ---");
            EnumWindows((h, l) =>
            {
                if (IsWindowVisible(h) && TitleOf(h).Length > 0)
                    Console.WriteLine("  " + Desc(h) + " rect=" + RectTextOf(h));
                return true;
            }, IntPtr.Zero);
            if (FindWindowByClass("XamlExplorerHostIslandWindow") != IntPtr.Zero)
                Console.WriteLine("TASKVIEW window present = True");
            SendKey(0x1B);
            return;
        }

        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        int monitors = GetSystemMetrics(SM_CMONITORS);
        int digitizer = GetSystemMetrics(94); // SM_DIGITIZER
        uint dpiX = 96; GetDpiForMonitor(MonitorFromPoint(new POINT { X = sw / 2, Y = sh / 2 }, 2), 0, out dpiX, out _);
        Add("环境", "INFO", "屏幕=" + sw + "x" + sh + " 显示器数=" + monitors + " DPI=" + dpiX +
                          " (" + (dpiX * 100 / 96) + "%) 触摸数字化仪位=0x" + digitizer.ToString("X2") +
                          (digitizer == 0 ? "（本机无触摸硬件：触摸注入不可用，需真机）" : ""));

        // 1) 窗口存在 / 样式 / 几何
        IntPtr ind = FindWindowW("WinUIDesktopWin32WindowClass", "Surface(TM) 小白条 Beta 5");
        if (ind == IntPtr.Zero) ind = FindWindowByTitle("Surface(TM) 小白条 Beta 5");
        if (ind == IntPtr.Zero)
        {
            Add("窗口存在", "FAIL", "未找到 title=\"Surface(TM) 小白条 Beta 5\" class=WinUIDesktopWin32WindowClass 的窗口");
            WriteReport();
            return;
        }
        Add("窗口存在", "PASS", Desc(ind));

        long ex = (long)GetWindowLongPtrW(ind, GWL_EXSTYLE);
        bool bNoAct = (ex & WS_EX_NOACTIVATE) != 0;
        bool bTool = (ex & WS_EX_TOOLWINDOW) != 0;
        bool bTop = (ex & WS_EX_TOPMOST) != 0;
        bool bTrans = (ex & WS_EX_TRANSPARENT) != 0;
        Add("扩展样式", (bNoAct && bTool && bTop ? "PASS" : "FAIL"),
            "exstyle=0x" + ex.ToString("X8") + " NOACTIVATE=" + bNoAct + " TOOLWINDOW=" + bTool +
            " TOPMOST=" + bTop + " TRANSPARENT(整窗穿透，应为 False)=" + bTrans);
        Add("窗口可见", IsWindowVisible(ind) ? "PASS" : "FAIL", "visible=" + IsWindowVisible(ind));

        RECT r; GetWindowRect(ind, out r);
        int bandW = r.Right - r.Left, bandH = r.Bottom - r.Top;
        // 当前设计：客户区 == 可见条（窗口多出的是 WinUI 非客户区，被 SetWindowRgn 裁掉）
        RECT cr; GetClientRect(ind, out cr);
        int clientW = cr.Right - cr.Left, clientH = cr.Bottom - cr.Top;
        int bwDip = int.Parse(ConfigValue("bar_width_dip") == "?" ? "140" : ConfigValue("bar_width_dip"));
        int bhDip = int.Parse(ConfigValue("bar_height_dip") == "?" ? "8" : ConfigValue("bar_height_dip"));
        int expectW = (int)Math.Round(bwDip * dpiX / 96.0);
        int expectH = (int)Math.Round(bhDip * dpiX / 96.0);
        Add("几何(客户区=条)", Math.Abs(clientW - expectW) <= 1 && Math.Abs(clientH - expectH) <= 1 ? "PASS" : "FAIL",
            "window=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + " (" + bandW + "x" + bandH + " px)" +
            " client=" + clientW + "x" + clientH + " px 期望=" + expectW + "x" + expectH +
            "px (" + bwDip + "x" + bhDip + "dip×" + dpiX + "/96)");

        // 2) 不抢焦点：日志里的启动前后 + 当前前台
        string all = ReadAllLog();
        string startupFg = "";
        foreach (string line in all.Split('\n'))
            if (line.Contains("HOST foreground at startup")) startupFg = line.Trim();
        IntPtr fg = GetForegroundWindow();
        Add("不抢焦点", fg != ind ? "PASS" : "FAIL",
            "启动时前台: " + (startupFg.Length > 0 ? startupFg : "<日志缺失>") + " | 当前前台=" + Desc(fg) +
            " | 前台是否指示条=" + (fg == ind));

        // 清掉可能是上次残留的任务视图浮层
        if (FindWindowByClass("XamlExplorerHostIslandWindow") != IntPtr.Zero)
        {
            SendKey(0x1B);
            System.Threading.Thread.Sleep(600);
        }

        // 3) 命中测试（条带内/外）
        RaiseIndicator(ind);
        int cx = (r.Left + r.Right) / 2;
        int yInBand = r.Bottom - 12;                 // 条带内
        int yAbove = r.Top - 12;                     // 条带正上方
        int yTaskbar = r.Bottom + 40;                // 任务栏区域
        int yPill = r.Bottom - (int)(9 * dpiX / 96.0); // 视觉白条处

        IntPtr h1 = RootAt(cx, yInBand);
        IntPtr h2 = RootAt(r.Left + 60, yInBand);
        IntPtr h3 = RootAt(cx, yAbove);
        IntPtr h4 = RootAt(cx, yTaskbar);
        IntPtr h5 = RootAt(cx, yPill);
        Add("命中:条带中心", h1 == ind ? "PASS" : "FAIL", "(" + cx + "," + yInBand + ") → " + Desc(h1));
        Add("命中:条带内远离白条", h2 == ind ? "PASS" : "FAIL", "(" + (r.Left + 60) + "," + yInBand + ") → " + Desc(h2));
        Add("命中:白条像素处", h5 == ind ? "PASS" : "FAIL", "(" + cx + "," + yPill + ") → " + Desc(h5));
        Add("命中:条带外(上方)", h3 != ind ? "PASS" : "FAIL", "(" + cx + "," + yAbove + ") → " + Desc(h3));
        Add("命中:任务栏区域", h4 != ind ? "PASS" : "FAIL", "(" + cx + "," + yTaskbar + ") → " + Desc(h4));

        // 4) 条带外真实点击：先让一个普通窗口（记事本）位于前台，点击它条带以外的区域，
        //    再用键盘输入验证它确实接收到了点击（标题出现 *）。任务栏在无边框全屏游戏下被盖住，故用记事本证明穿透。
        IntPtr note = EnsureNotepad();
        IntPtr beforeClickFg = GetForegroundWindow();
        if (note != IntPtr.Zero)
        {
            EnsureForeground(note);
            RECT nr; GetWindowRect(note, out nr);
            Click((nr.Left + nr.Right) / 2, (nr.Top + nr.Bottom) / 2);
            System.Threading.Thread.Sleep(300);
            SendKey(0x41); // 'A'
            System.Threading.Thread.Sleep(400);
            Add("条带外真实点击(记事本)", GetForegroundWindow() == note ? "PASS" : "FAIL",
                "点击前前台=" + Desc(beforeClickFg) + " 点击后=" + Desc(GetForegroundWindow()) +
                " 记事本标题=" + TitleOf(note));
        }
        else
        {
            Add("条带外真实点击(记事本)", "BLOCKED", "未找到记事本窗口，跳过真实点击；命中测试已证明条带外不拦截");
        }

        // 4b) 任务栏区域的实际点击（仅在任务栏可见时才有意义）
        IntPtr tb = WindowAt(cx, yTaskbar);
        Click(r.Right - 40, yTaskbar);
        System.Threading.Thread.Sleep(600);
        Add("任务栏区域点击", "INFO", "任务栏处窗口=" + Desc(tb) + " 点击后前台=" + Desc(GetForegroundWindow()));
        SendKey(0x1B);
        System.Threading.Thread.Sleep(1000);

        // 5) 鼠标手势（模拟输入）
        IntPtr target = EnsureNotepad();
        if (target == IntPtr.Zero) target = FindWindowW("UnityWndClass", null); // 包含最小化窗口
        if (target == IntPtr.Zero)
        {
            IntPtr f = GetForegroundWindow();
            if (f != ind) target = f;
        }
        Add("手势目标窗口", "INFO", target != IntPtr.Zero ? Desc(target) : "未找到可用目标窗口");

        string swipeAction = ConfigValue("swipe_up_action");
        Add("配置", "INFO", "swipe_up_action=" + swipeAction + " hover_ms=" + ConfigValue("hover_ms") +
                            " threshold=" + ConfigValue("swipe_threshold_dip") + " dock_mode=" + ConfigValue("dock", "mode") +
                            " fullscreen_mode=" + ConfigValue("fullscreen", "mode"));

        // 5a) 上滑 → 最小化/回桌面
        EnsureForeground(target);
        LogTailSinceMark();
        Swipe(cx, yInBand, cx, r.Top - 90, 10, 12, 0);
        System.Threading.Thread.Sleep(900);
        string t1 = LogTailSinceMark();
        bool firedSwipe = t1.Contains("reason=swipe_up") && (t1.Contains("ACTION begin name=minimize") || t1.Contains("ACTION begin name=desktop"));
        Add("上滑手势(鼠标模拟)", firedSwipe ? "PASS" : "FAIL",
            firedSwipe ? "日志命中 swipe_up + 动作执行；目标 IsIconic=" + IsIconic(target) : "未命中，日志片段:\n" + Tail(t1));

        // 5b) 上滑悬停 300ms → 任务视图
        EnsureForeground(target);
        LogTailSinceMark();
        Swipe(cx, yInBand, cx, r.Top - 110, 10, 12, 420);
        System.Threading.Thread.Sleep(800);
        string t2 = LogTailSinceMark();
        bool hover = t2.Contains("hover_detected") && t2.Contains("action=taskview");
        IntPtr tv = FindWindowByClass("XamlExplorerHostIslandWindow");
        Add("上滑悬停→任务视图(鼠标模拟)", hover ? "PASS" : "FAIL",
            "hover_detected=" + t2.Contains("hover_detected") + " action=taskview=" + t2.Contains("action=taskview") +
            " 任务视图窗口=" + Desc(tv));
        SendKey(0x1B); System.Threading.Thread.Sleep(500);

        // 5c) 横向右滑 → Alt+Tab 下一个
        EnsureForeground(target);
        LogTailSinceMark();
        Swipe(cx - 70, yInBand, cx + 70, yInBand, 10, 12, 0);
        System.Threading.Thread.Sleep(700);
        string t3 = LogTailSinceMark();
        bool hRight = t3.Contains("reason=horizontal_swipe") && t3.Contains("action=alt_tab_next");
        Add("横向右滑→Alt+Tab Next(鼠标模拟)", hRight ? "PASS" : "FAIL",
            "action=alt_tab_next=" + t3.Contains("action=alt_tab_next") + " 当前前台=" + Desc(GetForegroundWindow()));

        // 5d) 横向左滑 → Alt+Tab 上一个
        EnsureForeground(target);
        LogTailSinceMark();
        Swipe(cx + 70, yInBand, cx - 70, yInBand, 10, 12, 0);
        System.Threading.Thread.Sleep(700);
        string t4 = LogTailSinceMark();
        bool hLeft = t4.Contains("reason=horizontal_swipe") && t4.Contains("action=alt_tab_prev");
        Add("横向左滑→Alt+Tab Prev(鼠标模拟)", hLeft ? "PASS" : "FAIL",
            "action=alt_tab_prev=" + t4.Contains("action=alt_tab_prev") + " 当前前台=" + Desc(GetForegroundWindow()));

        // 6) 触摸注入（远程会话可能失败 → 待真机）
        EnsureForeground(target);
        LogTailSinceMark();
        string touch = InjectTouchSwipe(cx, yInBand, cx, r.Top - 90, 10, 0);
        System.Threading.Thread.Sleep(900);
        string t5 = LogTailSinceMark();
        bool touchSeen = t5.Contains("type=TOUCH");
        if (touch.StartsWith("ok") && touchSeen)
            Add("触摸注入上滑", "PASS", "InjectTouchInput 成功，日志出现 type=TOUCH 且触发动作: " +
                                        (t5.Contains("reason=swipe_up") ? "是" : "否"));
        else
            Add("触摸注入上滑", "BLOCKED", "注入结果=" + touch + " 日志出现 TOUCH=" + touchSeen +
                                             "（此环境无法验证触摸，需 Surface 真机）");

        // 7) 托盘 → 设置窗口
        LogTailSinceMark();
        PostMessageW(ind, (uint)WM_TRAYICON, IntPtr.Zero, (IntPtr)NIN_SELECT);
        System.Threading.Thread.Sleep(1200);
        IntPtr settings = FindWindowByTitle("Surface(TM) 小白条 Beta 5 设置");
        Add("托盘→设置窗口", settings != IntPtr.Zero ? "PASS" : "FAIL",
            settings != IntPtr.Zero ? Desc(settings) : "未找到设置窗口；日志=" + Tail(LogTailSinceMark()));
        if (settings != IntPtr.Zero) PostMessageW(settings, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

        // 8) 全屏退化行为
        IntPtr gameWin = FindWindowW("UnityWndClass", null);
        if (gameWin == IntPtr.Zero) gameWin = target;
        bool gameFullscreen = false;
        if (gameWin != IntPtr.Zero)
        {
            RECT gr; GetWindowRect(gameWin, out gr);
            gameFullscreen = gr.Left <= 2 && gr.Top <= 2 && (gr.Right - gr.Left) >= sw - 4 && (gr.Bottom - gr.Top) >= sh - 4;
        }
        Add("全屏应用", "INFO", Desc(gameWin) + " 铺满全屏=" + gameFullscreen +
                               (gameFullscreen ? "（无边框全屏；顶置窗口实测可覆盖，独占全屏不可覆盖）" : "") +
                               " 日志=" + (ReadAllLog().Contains("FULLSCREEN state=dim") ? "已进入 dim 模式" : "未见 dim"));

        // 收尾：自测自己拉起的记事本必须在结束前销毁，避免在用户桌面留下测试窗口
        if (_notepadHwnd != IntPtr.Zero)
        {
            try
            {
                PostMessageW(_notepadHwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                System.Threading.Thread.Sleep(1200);
                if (IsWindowVisible(_notepadHwnd) || FindWindowByClass("Notepad") == _notepadHwnd)
                {
                    uint npPid = 0; GetWindowThreadProcessId(_notepadHwnd, out npPid);
                    if (npPid != 0) System.Diagnostics.Process.GetProcessById((int)npPid).Kill();
                    System.Threading.Thread.Sleep(600);
                }
                Add("测试窗口清理", "INFO", "已关闭自测启动的记事本 hwnd=0x" +
                    _notepadHwnd.ToInt64().ToString("X") + " 仍可见=" + IsWindowVisible(_notepadHwnd));
            }
            catch (Exception kex) { Add("测试窗口清理", "INFO", "记事本已退出或无法关闭: " + kex.Message); }
            _notepadHwnd = IntPtr.Zero;
        }
        EnsureForeground(target);
        WriteReport();
    }

    private static string Tail(string s)
    {
        if (string.IsNullOrEmpty(s)) return "<空>";
        string[] lines = s.Trim().Split('\n');
        int start = Math.Max(0, lines.Length - 6);
        return string.Join("\n", lines, start, lines.Length - start);
    }

    // 把指示条重新提到 topmost 组最上层：环境里偶尔会出现 explorer 的 topmost 缩略图预览窗
    // （鼠标掠过任务栏按钮时弹出，会盖在条带中间，导致合成按下落到预览窗而不是指示条）
    private static void RaiseIndicator(IntPtr ind)
    {
        SetWindowPos(ind, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        System.Threading.Thread.Sleep(150);
    }

    private static void EnsureForeground(IntPtr target)
    {
        if (target == IntPtr.Zero) return;
        if (IsIconic(target)) ShowWindow(target, SW_RESTORE);
        ShowWindow(target, SW_SHOW);
        // 目标窗口可能被本 IDE 等其它窗口压住，先提到 Z 序最上层，否则合成点击会落到遮挡窗口
        SetWindowPos(target, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        SendKey(0x12); // 先发一次 ALT 按下/抬起，解除前台锁，否则 SetForegroundWindow 会被系统拒绝
        SetForegroundWindow(target);
        System.Threading.Thread.Sleep(300);
        for (int i = 0; i < 2 && GetForegroundWindow() != target; i++)
        {
            // 点击窗口中心取得前台（顶置条带不影响该点）
            RECT r; GetWindowRect(target, out r);
            Click((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            System.Threading.Thread.Sleep(300);
        }
    }

    private static string ConfigValue(string key)
    {
        return ConfigValue(null, key);
    }

    private static string ConfigValue(string section, string key)
    {
        string cfg = null;
        try
        {
            if (_logPath != null)
            {
                string appDir = Path.GetDirectoryName(Path.GetDirectoryName(_logPath)); // logs 的上级
                cfg = Path.Combine(appDir, "config.ini");
                if (!File.Exists(cfg)) cfg = null;
            }
        }
        catch { }
        if (cfg == null) return "?";
        string cur = "";
        foreach (string line in File.ReadAllLines(cfg))
        {
            string l = line.Trim();
            if (l.StartsWith("[") && l.EndsWith("]")) { cur = l.Substring(1, l.Length - 2).Trim(); continue; }
            if (l.StartsWith("#") || !l.Contains("=")) continue;
            int i = l.IndexOf('=');
            string k = l.Substring(0, i).Trim();
            if (section != null && cur != section) continue;
            if (k == key) return l.Substring(i + 1).Trim();
        }
        return "?";
    }

    private static string DefaultLogPath()
    {
        try
        {
            string dir = Directory.GetParent(Directory.GetParent(Directory.GetParent(AppContext.BaseDirectory.TrimEnd('\\')).FullName).FullName).FullName;
            return Path.Combine(dir, "bin", "Debug", "net9.0-windows10.0.19041.0", "win-x64", "logs", "indicator.log");
        }
        catch { return null; }
    }

    private static void WriteReport()
    {
        string outPath = Path.Combine(AppContext.BaseDirectory, "report.json");
        var opts = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        File.WriteAllText(outPath, JsonSerializer.Serialize(Results, opts));
        Console.WriteLine("\n报告: " + outPath);
    }
}



