using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 0.0.6 的分层指示条宿主。
    ///
    /// 结构（两个 HWND，职责完全分开）：
    ///   VisualLayered：WS_EX_LAYERED + UpdateLayeredWindow，32bpp premultiplied ARGB。
    ///                  胶囊外每个像素 alpha=0，绝不出现白底；同时带 WS_EX_TRANSPARENT，
    ///                  它只负责“画”，永远不接收输入。
    ///   InputGhost  ：普通 popup + WS_EX_NOREDIRECTIONBITMAP。没有绘制表面，实测整窗
    ///                  逐像素不可见，但参与命中测试。WM_NCHITTEST 在热区内返回 HTCLIENT、
    ///                  热区外返回 HTTRANSPARENT。输入与可见区域从此解耦：
    ///                  胶囊左右的透明 pad 也能收到真实触摸，而不需要把可见内容裁成矩形。
    ///
    /// 输入链路是真实 WM_POINTER，不再有任何 mouse_event / SendInput 鼠标模拟。
    /// </summary>
    public sealed class LayeredIndicatorHost : IGestureHost
    {
        // ---------- Win32 ----------
        private const int WM_DESTROY = 0x0002;
        private const int WM_PAINT = 0x000F;
        private const int WM_ERASEBKGND = 0x0014;
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int WM_CAPTURECHANGED = 0x0215;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_POINTERUPDATE = 0x0245;
        private const int WM_POINTERDOWN = 0x0246;
        private const int WM_POINTERUP = 0x0247;
        private const int WM_POINTERCAPTURECHANGED = 0x024C;
        private const int WM_DPICHANGED = 0x02E0;
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private const int WM_NCDESTROY = 0x0082;

        private const int HTCLIENT = 1;
        private const int HTTRANSPARENT = -1;
        private const int MA_NOACTIVATE = 3;

        private const int PT_TOUCH = 2;
        private const int PT_PEN = 3;
        private const int PT_MOUSE = 4;

        private const uint ULW_ALPHA = 0x00000002;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        private const int SW_HIDE = 0;

        private const string VisualClassName = "SurfaceXiaoBaiTiao.LayeredVisual";
        private const string InputClassName = "SurfaceXiaoBaiTiao.LayeredInput";
        private static readonly string VisualTitle = "Surface(TM) XiaoBaiTiao " + AppInfo.DisplayVersion + " Visual";
        private static readonly string InputTitle = "Surface(TM) XiaoBaiTiao " + AppInfo.DisplayVersion + " Input";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public int cbSize;
            public int style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public int fErase;
            public int rcLeft, rcTop, rcRight, rcBottom;
            public int fRestore;
            public int fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] rgbReserved;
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

        [StructLayout(LayoutKind.Sequential)]
        private struct POINTER_INFO
        {
            public int pointerType;
            public uint pointerId;
            public uint frameId;
            public uint pointerFlags;
            public IntPtr sourceDevice;
            public IntPtr hwndTarget;
            public Native.POINT ptPixelLocation;
            public Native.POINT ptHimetricLocation;
            public Native.POINT ptPixelLocationRaw;
            public Native.POINT ptHimetricLocationRaw;
            public uint dwTime;
            public uint historyCount;
            public int InputState;
            public uint dwKeyStates;
            public ulong PerformanceCount;
            public int ButtonChangeType;
        }

        private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName,
            int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);
        [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dstDc,
            ref Native.POINT dst, ref SIZE size, IntPtr srcDc, ref Native.POINT src,
            int colorKey, ref BLENDFUNCTION blend, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc,
            ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h,
            IntPtr src, int sx, int sy, int rop);
        [DllImport("user32.dll")] private static extern bool GetPointerInfo(uint pointerId, out POINTER_INFO info);
        [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);
        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, out PAINTSTRUCT ps);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern IntPtr GetCursor();
        [DllImport("user32.dll")] private static extern bool SetCursor(IntPtr cursor);

        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
        }

        // ---------- 静态窗口类 ----------
        private static readonly object ClassLock = new object();
        private static bool _classesReady;
        private static WndProcDelegate _wndProcKeepAlive;
        private static readonly Dictionary<IntPtr, LayeredIndicatorHost> Hosts =
            new Dictionary<IntPtr, LayeredIndicatorHost>();

        // ---------- 实例状态 ----------
        private readonly DisplayArea _area;
        private Config _cfg;
        private readonly ActionExecutor _executor;
        private readonly Action _openSettings;
        private readonly DispatcherQueue _queue;
        private readonly GestureEngine _engine;
        private readonly DispatcherTimer _timer;

        private IntPtr _visualHwnd;
        private IntPtr _inputHwnd;
        private bool _shown;
        private bool _isPrimary;
        private long _showNotBeforeMs;

        private int _dpi = 96;
        private int _winX, _winY, _winW, _winH;
        private int _pillX, _pillY, _pillW, _pillH;
        private int _screenPillX, _screenPillY;
        private Native.RECT _hotScreen;

        // 几何过渡：以“胶囊中心 X / 胶囊底边 Y”（屏幕像素）为动画量，窗口原点由它反推。
        // 过渡是时间参数化的单调缓动（PillTween），不是弹簧：不过冲、不回弹、掉帧也单调。
        private readonly PillTween _tween = new PillTween();
        private long _animStartMs;
        private long _animLastLogMs;
        private long _lastTickMs;

        private IntPtr _screenDc = IntPtr.Zero;
        private IntPtr _memDc = IntPtr.Zero;
        private IntPtr _dib = IntPtr.Zero;
        private IntPtr _oldBitmap = IntPtr.Zero;
        private IntPtr _bits = IntPtr.Zero;
        private byte[] _pixels;
        private byte[] _mask;
        private byte[] _lumBuf;

        private double _alphaCurrent;
        private double _alphaTarget;
        private double _alphaFrom;
        private long _alphaStartMs;
        private int _alphaFadeMs;
        private double _darkMix;
        private double _darkFrom;
        private double _darkTarget;
        private long _darkStartMs;
        private int _darkFadeMs;
        private bool _pillDark;

        private long _lastAdaptiveMs;
        private bool _adaptiveLoggedOnce;
        private bool _idleFaded;
        private long _lastInteractionMs;
        private bool _powerSaver;
        private string _fullscreenMode = "hide";
        private bool _fullscreenHidden;

        private bool _pointerActive;
        private bool _pointerIsMouse;
        private uint _activePointerId;
        private string _activePointerType = "UNKNOWN";
        private long _pointerDownMs;
        private bool _longPressFired;
        private int _pressMaxMovePx;
        private bool _ignoreCaptureLost;
        private long _rapidTapLastMs;
        private int _rapidTapCount;
        private double _pressScreenX, _pressScreenY;
        private double _lowestFromBottomPx = 100000;
        private int _lastHitZone = int.MinValue;
        private string _lastHitDevice = "";
        private long _lastHitLogMs;
        private bool _splitActive;
        private long _tapThroughBusyUntilMs;

        // 开始菜单点击探针：手势打开开始菜单后，记录“下一次点击落在谁身上”。
        // 只靠 capture/fg 是证明不了点击没被吃掉的，必须看 WindowFromPoint 的真实归属。
        private static long _smProbeUntilMs;

        // 开始菜单打开期间必须“整块让路”：输入窗是 TOPMOST，热区矩形（白条 + 上下左右扩展）
        // 会盖在开始菜单/桌面上，点击落在我们窗口就再也到不了开始菜单，菜单自然关不掉。
        // 固定时长的让路挡不住慢速点击，而且只管鼠标；这里改为盯住开始菜单窗口是否还可见，
        // 可见期间输入区域强制为空（触摸/鼠标都穿透），菜单消失后再恢复。
        private bool _smYieldActive;
        private long _smLastSeenMs;
        private long _smDetectUntilMs;
        private long _smPollMs;
        private bool _smLoggedSeen;

        // 输入层窗口区域：0=完整热区，1=仅胶囊，2=空区域（点按穿透期间）
        private int _inputRegionMode;
        private bool _regionSyncedOnce;
        private bool _llInHot;
        private bool _llBtnDown;
        private bool _llStartOnPill;
        // 一次“要整个穿透”的鼠标点击正在进行：按下落在热区空白处（非胶囊）。
        // 区域要从按下一直空到抬起派发完，不能只在按住时让路，否则抬起会被条抢回去。
        private bool _llPassThroughClick;
        private long _lastRealMouseMs;
        private long _lastTouchMs;
        // 滚轮/右键等“不属于手势”的鼠标事件临时让路后，到点把区域恢复成完整热区
        private long _regionRestoreAtMs;

        private static IntPtr _mouseHook;
        private static Native.LowLevelMouseProc _mouseHookProc;
        private static readonly List<LayeredIndicatorHost> Instances = new List<LayeredIndicatorHost>();

        private bool _dragActive;
        private double _dockBaseY;
        private double _offsetY;
        private double _offsetV;
        private long _lastDragMs;
        private long _lastClampLogMs;

        // 当前显示器的上下边界（物理像素），用于每帧边界钳制，保证窗口不会跑到屏幕外。
        private int _areaTop;
        private int _areaBottom = int.MaxValue;

        // 位置序列取样：用于日志里直接看出“同一方向连续累积”的漂移。
        private bool _hasLastTarget;
        private int _lastTargetY;
        private int _lastDeltaY;
        private int _sameDirDeltas;
        private long _noopCount;
        private long _lastNoopLogMs;

        // 几何稳定判定：任务栏展开/收起是一段 150~300ms 的过渡动画，过渡帧的 rect 不能直接跟。
        // 新几何必须先连续稳定 GeoStableMs 才应用，中间帧直接丢弃；首帧/显式动作（create/show/配置/重定位）不等待。
        private const int GeoStableMs = 300;
        private const int GeoDeadzoneDip = 2;
        private string _geoSig = "";
        private bool _hasAppliedGeo;
        private string _pendingGeoSig = "";
        private long _pendingGeoMs;
        private long _lastGeoSigLogMs;
        private long _lastDeadzoneLogMs;

        private int _lastAppliedX = int.MinValue;
        private int _lastAppliedY = int.MinValue;
        private int _lastAppliedW;
        private int _lastAppliedH;
        private long _lastTopmostMs;

        private AppearanceProbe _appearance;

        private const int HotkeyId = 0xB001;
        private const int RecHotkeyId = 0xB002;
        private const int RedockHotkeyId = 0xB003;
        private const int SRCCOPY = 0x00CC0020;

        public LayeredIndicatorHost(DisplayArea area, Config cfg, ActionExecutor executor, Action openSettings)
        {
            _area = area;
            _cfg = cfg;
            _executor = executor;
            _openSettings = openSettings;
            _queue = DispatcherQueue.GetForCurrentThread();
            _engine = new GestureEngine(this, cfg);
            _isPrimary = IsPrimaryArea(area.OuterBounds);
            _fullscreenMode = "normal";
            _lastInteractionMs = Environment.TickCount64;

            EnsureClasses();
            CreateWindows();
            Instances.Add(this);
            EnsureMouseHook();
            _appearance = AppearanceProbe.Probe(_inputHwnd, cfg.ForceSolid);

            _alphaTarget = AlphaForVisual(GestureVisual.Idle);
            _alphaCurrent = _alphaTarget;
            RecomputeGeometry("create");
            RegisterEntryPoints();

            _showNotBeforeMs = Environment.TickCount64 + 120;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _timer.Tick += (s, e) => Tick();
            _timer.Start();

            AppLog.Write("LAYER create visual=0x" + _visualHwnd.ToInt64().ToString("X") +
                         " input=0x" + _inputHwnd.ToInt64().ToString("X") +
                         " primary=" + _isPrimary +
                         " exVisual=0x" + ((long)Native.GetWindowLongPtr(_visualHwnd, Native.GWL_EXSTYLE)).ToString("X") +
                         " exInput=0x" + ((long)Native.GetWindowLongPtr(_inputHwnd, Native.GWL_EXSTYLE)).ToString("X") +
                         " dpi=" + _dpi + " rect=" + RectText());
        }

        public IntPtr Hwnd { get { return _inputHwnd; } }
        public IntPtr VisualHwnd { get { return _visualHwnd; } }
        public int Dpi { get { return _dpi; } }
        public DisplayArea Area { get { return _area; } }
        public AppearanceProbe Appearance { get { return _appearance; } }
        public string BackdropStatusText { get { return "layered(per-pixel alpha)"; } }

        /// <summary>最近一次真实几何计算的结果（窗口/胶囊/扩边，单位均为物理像素）。</summary>
        public GeometrySnapshot Geometry { get; private set; }

        /// <summary>几何变化时触发，供设置页画热区预览；在 UI 线程上调用。</summary>
        public event Action<GeometrySnapshot> GeometryChanged;

        public string DockSnapshot()
        {
            return "rect=" + RectText() + " pill=" + _pillX + "," + _pillY + "," + _pillW + "," + _pillH +
                   " dpi=" + _dpi + " source=" + (_dpi > 96 ? "dpi" : "physical");
        }

        /// <summary>
        /// 长时间运行自检：核对视觉层/输入层的真实窗口矩形是否还停在该在的位置。
        /// 显示拓扑变化、DWM 重排或别的程序误操作都可能把它挪走；发现异常时记日志并重新落位。
        /// 只读查询，不改其他进程。
        /// </summary>
        public bool AuditSelf(out string detail)
        {
            Native.RECT v = default(Native.RECT);
            Native.RECT i = default(Native.RECT);
            bool vok = _visualHwnd != IntPtr.Zero;
            if (vok) vok = Native.GetWindowRect(_visualHwnd, out v);
            bool iok = _inputHwnd != IntPtr.Zero;
            if (iok) iok = Native.GetWindowRect(_inputHwnd, out i);
            bool vvis = _visualHwnd != IntPtr.Zero && Native.IsWindowVisible(_visualHwnd);
            long ex = (long)Native.GetWindowLongPtr(_visualHwnd, Native.GWL_EXSTYLE);
            bool layered = (ex & Native.WS_EX_LAYERED) != 0;

            detail = "expect=" + _lastAppliedX + "," + _lastAppliedY + "," + _lastAppliedW + "," + _lastAppliedH +
                     " visual=" + (vok ? (v.Left + "," + v.Top + "," + v.Right + "," + v.Bottom) : "none") +
                     " visual_vis=" + vvis + " layered=" + layered +
                     " input=" + (iok ? (i.Left + "," + i.Top + "," + i.Right + "," + i.Bottom) : "none") +
                     " shown=" + _shown;

            if (!vok || !iok) return false;
            if (_lastAppliedX == int.MinValue || _winW <= 0 || _winH <= 0) return true; // 还没落过位，无从核对
            bool posOk = Math.Abs(v.Left - _lastAppliedX) <= 2 && Math.Abs(v.Top - _lastAppliedY) <= 2;
            bool sizeOk = Math.Abs((v.Right - v.Left) - _lastAppliedW) <= 2 && Math.Abs((v.Bottom - v.Top) - _lastAppliedH) <= 2;
            // 未显示时窗口本来就不可见；全屏隐藏期间也不该被自检拉回来
            bool visOk = !_shown || _fullscreenHidden || vvis;
            return posOk && sizeOk && visOk && layered;
        }

        /// <summary>自检发现异常后重新落位（不改动画目标，只把真实窗口推回当前帧该在的位置）。</summary>
        public void RealignFrame()
        {
            if (_visualHwnd == IntPtr.Zero) return;
            int x = ViewX;
            int y = ClampFrameY(ViewY + (int)Math.Round(_offsetY));
            Native.SetWindowPos(_visualHwnd, IntPtr.Zero, x, y, _winW, _winH,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            Native.SetWindowPos(_inputHwnd, IntPtr.Zero, x, y, _winW, _winH,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            _lastAppliedX = x; _lastAppliedY = y; _lastAppliedW = _winW; _lastAppliedH = _winH;
            SyncHotRectToView(x, y);
            if (_shown && !_fullscreenHidden) Native.ShowWindow(_visualHwnd, Native.SW_SHOWNOACTIVATE);
        }

        // ------------------------------------------------------------------
        // 窗口创建
        // ------------------------------------------------------------------
        private static void EnsureClasses()
        {
            lock (ClassLock)
            {
                if (_classesReady) return;
                _wndProcKeepAlive = StaticWndProc;
                IntPtr inst = GetModuleHandle(null);
                IntPtr cursor = LoadArrow();
                RegisterOne(VisualClassName, inst, cursor);
                RegisterOne(InputClassName, inst, cursor);
                _classesReady = true;
            }
        }

        private static void RegisterOne(string name, IntPtr inst, IntPtr cursor)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcKeepAlive),
                hInstance = inst,
                hCursor = cursor,
                hbrBackground = IntPtr.Zero,
                lpszClassName = name
            };
            ushort atom = RegisterClassEx(ref wc);
            AppLog.Write("LAYER class register name=" + name + " atom=" + atom +
                         " err=" + Marshal.GetLastWin32Error());
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadCursor(IntPtr inst, IntPtr name);
        private static IntPtr LoadArrow()
        {
            // IDC_ARROW = 32512
            return LoadCursor(IntPtr.Zero, (IntPtr)32512);
        }

        private void CreateWindows()
        {
            int exVisual = Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW |
                           Native.WS_EX_TOPMOST | Native.WS_EX_TRANSPARENT;
            int exInput = Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW |
                          Native.WS_EX_TOPMOST | Native.WS_EX_NOREDIRECTIONBITMAP;
            int style = unchecked((int)0x80000000u); // WS_POPUP

            // 先建视觉层，再建输入层：输入层压在最上面（它没有任何像素，实测不可见）。
            _visualHwnd = CreateWindowEx(exVisual, VisualClassName, VisualTitle, style,
                0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            _inputHwnd = CreateWindowEx(exInput, InputClassName, InputTitle, style,
                0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);

            if (_visualHwnd != IntPtr.Zero) Hosts[_visualHwnd] = this;
            if (_inputHwnd != IntPtr.Zero) Hosts[_inputHwnd] = this;

            AppLog.Write("LAYER hwnd visual=0x" + _visualHwnd.ToInt64().ToString("X") +
                         " input=0x" + _inputHwnd.ToInt64().ToString("X") +
                         " err=" + Marshal.GetLastWin32Error());
        }

        private static IntPtr StaticWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                LayeredIndicatorHost host;
                if (Hosts.TryGetValue(hwnd, out host))
                    return host.WndProc(hwnd, msg, wParam, lParam);
            }
            catch (Exception ex)
            {
                AppLog.Write("LAYER wndproc_exception msg=0x" + msg.ToString("X") + " " + ex);
            }
            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            switch (msg)
            {
                case WM_NCHITTEST:
                    return OnNcHitTest(hwnd, lParam);
                case Native.WM_DEVICE_PROBE:
                    if (hwnd == _inputHwnd) return OnDeviceProbe(wParam, lParam);
                    break;
                case WM_MOUSEACTIVATE:
                    return (IntPtr)MA_NOACTIVATE;
                case WM_ERASEBKGND:
                    return (IntPtr)1;
                case WM_PAINT:
                    {
                        PAINTSTRUCT ps;
                        BeginPaint(hwnd, out ps);
                        EndPaint(hwnd, ref ps);
                        return IntPtr.Zero;
                    }
                case WM_POINTERDOWN:
                    return OnPointerDown(hwnd, wParam, lParam);
                case WM_POINTERUPDATE:
                    return OnPointerMove(hwnd, wParam, lParam);
                case WM_POINTERUP:
                    return OnPointerUp(hwnd, wParam, lParam);
                case WM_POINTERCAPTURECHANGED:
                    return OnPointerCaptureChanged(hwnd, wParam);
                case WM_LBUTTONDOWN:
                    return OnMouseDown(hwnd, lParam);
                case WM_MOUSEMOVE:
                    return OnMouseMove(hwnd, lParam);
                case WM_LBUTTONUP:
                    return OnMouseUp(hwnd, lParam);
                case WM_RBUTTONDOWN:
                    AppLog.Write("POINTER rightclick_ignored src=layered");
                    return IntPtr.Zero;
                case WM_CAPTURECHANGED:
                    return OnPointerCaptureChanged(hwnd, IntPtr.Zero);
                case (uint)Native.WM_HOTKEY:
                    if (wParam.ToInt32() == HotkeyId) { OpenSettings("hotkey"); return IntPtr.Zero; }
                    if (wParam.ToInt32() == RecHotkeyId) { PointerRecorder.Toggle(_inputHwnd); return IntPtr.Zero; }
                    if (wParam.ToInt32() == RedockHotkeyId) { RedockNow("hotkey"); return IntPtr.Zero; }
                    break;
                case WM_DPICHANGED:
                case WM_SETTINGCHANGE:
                case WM_DISPLAYCHANGE:
                    // 同一个宿主有 visual/input 两个顶层窗口，系统会把消息分别投递两次。
                    // 只在 input 窗口处理，避免同一次事件被算两遍。
                    if (hwnd == _inputHwnd) RecomputeGeometry("wm_" + ((uint)msg).ToString("X4"));
                    break;
                case WM_NCDESTROY:
                    Hosts.Remove(hwnd);
                    Instances.Remove(this);
                    break;
            }
            if (msg == Native.WM_SHOW_SETTINGS_REQUEST)
            {
                AppLog.Write("INSTANCE forward received => open settings (existing pid=" + Environment.ProcessId + ")");
                _queue.TryEnqueue(() => OpenSettings("instance_forward"));
                return IntPtr.Zero;
            }
            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        // ------------------------------------------------------------------
        // 命中测试：热区客户端，热区外透明
        // ------------------------------------------------------------------
        private IntPtr OnNcHitTest(IntPtr hwnd, IntPtr lParam)
        {
            // 视觉层不参与输入
            if (hwnd == _visualHwnd) return (IntPtr)HTTRANSPARENT;

            int x = (short)(lParam.ToInt64() & 0xFFFF);
            int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            bool inHot = x >= _hotScreen.Left && x < _hotScreen.Right &&
                         y >= _hotScreen.Top && y < _hotScreen.Bottom;
            int zone = inHot ? 1 : 0;
            // 阶段 1：设备分流。auto 时先看到一次可识别的 TOUCH/PEN 才启用，
            // 避免触摸识别失败时把手势一起弄丢；false 保持旧行为。
            Native.DeviceProbe dev = Native.DetectInputDevice();
            if (_cfg.DeviceSplit == "auto" && !_splitActive &&
                (dev.Name == "TOUCH" || dev.Name == "PEN"))
            {
                _splitActive = true;
                AppLog.Write("DEVSPLIT auto enabled by dev=" + dev.Name);
            }
            bool split = _cfg.DeviceSplit == "true" ||
                         (_cfg.DeviceSplit == "auto" && _splitActive);
            bool hit;
            if (!split) hit = inHot;
            else if (dev.Name == "PEN") hit = _cfg.PenHit == "hotspot" && inHot;
            else if (dev.Name == "MOUSE" || dev.Name == "TOUCHPAD")
            {
                if (_cfg.MouseHit == "none") hit = false;
                else if (_cfg.MouseHit == "hotspot") hit = inHot;
                else
                {
                    int pad = Math.Max(0, Native.DipToPx(_cfg.MousePillPadDip, (uint)_dpi));
                    hit = x >= _screenPillX - pad && x < _screenPillX + _pillW + pad &&
                          y >= _screenPillY - pad && y < _screenPillY + _pillH + pad;
                }
            }
            else hit = inHot; // TOUCH 及其他：按热区命中
            long now = Environment.TickCount64;
            if (zone != _lastHitZone || dev.Name != _lastHitDevice || now - _lastHitLogMs > 500)
            {
                _lastHitZone = zone;
                _lastHitDevice = dev.Name;
                _lastHitLogMs = now;
                AppLog.Write("HITTEST point=" + x + "," + y + " zone=" + (inHot ? "hot" : "outside") +
                             " result=" + (hit ? "HTCLIENT" : "HTTRANSPARENT") +
                             " split=" + (split ? 1 : 0) + " mode=" + _cfg.DeviceSplit +
                             " dev=" + dev.Name + " touchLike=" + (dev.TouchLike ? 1 : 0) +
                             " injected=" + (dev.Injected ? 1 : 0) + " extra=0x" + dev.ExtraInfo.ToString("X") +
                             " srcOk=" + (dev.SourceOk ? 1 : 0) + " srcDev=" + dev.SourceType +
                             " srcOrigin=" + dev.SourceOrigin +
                             " hot=" + _hotScreen.Left + "," + _hotScreen.Top + "," +
                             _hotScreen.Right + "," + _hotScreen.Bottom);
            }
            // 注意：HTTRANSPARENT 只在本进程内级联，跨进程窗口收不到点击。
            // 真正的鼠标穿透由低级鼠标钩子提前收缩窗口区域完成（见 OnLowLevelMouse）。
            return (IntPtr)(hit ? HTCLIENT : HTTRANSPARENT);
        }

        /// <summary>
        /// 阶段 0 的模拟探测：按 v2 方案的计划矩阵算出“如果已经分流”会返回什么。
        /// 只用于 --hittest 的验证输出，不影响真实命中行为。
        /// </summary>
        private IntPtr OnDeviceProbe(IntPtr wParam, IntPtr lParam)
        {
            int dev = wParam.ToInt32();
            int px = (short)(lParam.ToInt64() & 0xFFFF);
            int py = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            bool inHot = px >= _hotScreen.Left && px < _hotScreen.Right &&
                         py >= _hotScreen.Top && py < _hotScreen.Bottom;
            int pad = Math.Max(1, Native.DipToPx(4, (uint)_dpi));
            bool inPillPad =
                px >= _screenPillX - pad && px < _screenPillX + _pillW + pad &&
                py >= _screenPillY - pad && py < _screenPillY + _pillH + pad;
            bool hit;
            if (dev == Native.IMDT_MOUSE) hit = inPillPad;      // 计划：mouse_hit=pill
            else if (dev == Native.IMDT_PEN) hit = false;        // 计划：pen_hit=none
            else hit = inHot;                                    // 计划：触摸按热区
            string name = dev == Native.IMDT_MOUSE ? "MOUSE" :
                          dev == Native.IMDT_TOUCH ? "TOUCH" :
                          dev == Native.IMDT_PEN ? "PEN" : ("DEV_" + dev);
            AppLog.Write("DEVPROBE dev=" + name + " point=" + px + "," + py +
                         " inHot=" + (inHot ? 1 : 0) + " inPillPad=" + (inPillPad ? 1 : 0) +
                         " sim=" + (hit ? "HTCLIENT" : "HTTRANSPARENT"));
            return (IntPtr)(hit ? HTCLIENT : HTTRANSPARENT);
        }

        private bool InsidePillScreen(int sx, int sy)
        {
            return sx >= _screenPillX && sx < _screenPillX + _pillW &&
                   sy >= _screenPillY && sy < _screenPillY + _pillH;
        }

        // ------------------------------------------------------------------
        // 指针 / 鼠标
        // ------------------------------------------------------------------
        private IntPtr OnPointerDown(IntPtr hwnd, IntPtr wParam, IntPtr lParam)
        {
            if (hwnd != _inputHwnd) return IntPtr.Zero;
            uint id = PointerId(wParam);
            PointerRecorder.OnMessage(hwnd, WM_POINTERDOWN, wParam);
            int sx = (short)(lParam.ToInt64() & 0xFFFF);
            int sy = (short)((lParam.ToInt64() >> 16) & 0xFFFF);

            POINTER_INFO info;
            bool got = GetPointerInfo(id, out info);
            if (got && info.pointerType == PT_MOUSE)
            {
                // 鼠标走 WM_LBUTTONDOWN，避免同一按下算两次
                return DefWindowProc(hwnd, WM_POINTERDOWN, wParam, lParam);
            }
            string type = got ? PointerTypeName(info.pointerType) : "TOUCH";
            // 手指按下说明现在轮到触摸：把区域恢复成完整热区，
            // 否则鼠标刚停留在热区里留下的“仅胶囊”区域会让后续手指摸不到空白带。
            if (type == "TOUCH")
            {
                _lastTouchMs = Environment.TickCount64;
                if (_inputRegionMode != 0) ApplyInputRegion(0, "touch");
            }
            BeginPointer(id, type, sx, sy, false);
            return IntPtr.Zero;
        }

        private IntPtr OnPointerMove(IntPtr hwnd, IntPtr wParam, IntPtr lParam)
        {
            if (hwnd != _inputHwnd) return IntPtr.Zero;
            uint id = PointerId(wParam);
            PointerRecorder.OnMessage(hwnd, WM_POINTERUPDATE, wParam);
            if (!_pointerActive || id != _activePointerId) return IntPtr.Zero;
            if (_activePointerType == "TOUCH") _lastTouchMs = Environment.TickCount64;
            int sx = (short)(lParam.ToInt64() & 0xFFFF);
            int sy = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            MovePointer(sx, sy);
            return IntPtr.Zero;
        }

        private IntPtr OnPointerUp(IntPtr hwnd, IntPtr wParam, IntPtr lParam)
        {
            if (hwnd != _inputHwnd) return IntPtr.Zero;
            uint id = PointerId(wParam);
            PointerRecorder.OnMessage(hwnd, WM_POINTERUP, wParam);
            int sx = (short)(lParam.ToInt64() & 0xFFFF);
            int sy = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            if (id != _activePointerId) return IntPtr.Zero;
            EndPointer(sx, sy, "up");
            return IntPtr.Zero;
        }

        private IntPtr OnPointerCaptureChanged(IntPtr hwnd, IntPtr wParam)
        {
            if (!_pointerActive) return IntPtr.Zero;
            if (_ignoreCaptureLost) { _ignoreCaptureLost = false; return IntPtr.Zero; }
            AppLog.Write("POINTER capture_lost type=" + _activePointerType +
                         " id=" + _activePointerId +
                         " held_ms=" + (Environment.TickCount64 - _pointerDownMs) +
                         " fired=" + _longPressFired);
            CancelPointer("capture_lost");
            return IntPtr.Zero;
        }

        private IntPtr OnMouseDown(IntPtr hwnd, IntPtr lParam)
        {
            if (hwnd != _inputHwnd) return IntPtr.Zero;
            if (Environment.TickCount64 < _tapThroughBusyUntilMs)
            {
                AppLog.Write("POINTER mouse ignored reason=tap_through_busy");
                return IntPtr.Zero;
            }
            int lx = (short)(lParam.ToInt64() & 0xFFFF);
            int ly = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            int sx = ViewX + lx, sy = ViewY + ly;
            if (!_cfg.EnableMousePointer)
            {
                AppLog.Write("POINTER mouse ignored reason=enable_mouse_pointer=false pad=" + (!InsidePillScreen(sx, sy)));
                return IntPtr.Zero;
            }
            // 鼠标点在胶囊外的空白处：不启动手势，直接把这一下转投给下层窗口，
            // 这样单击一次就生效，同时触摸的扩展热区仍可保持原大小。
            if (_cfg.MouseHit != "hotspot")
            {
                int pad = Math.Max(0, Native.DipToPx(_cfg.MousePillPadDip, (uint)_dpi));
                bool onPill = sx >= _screenPillX - pad && sx < _screenPillX + _pillW + pad &&
                              sy >= _screenPillY - pad && sy < _screenPillY + _pillH + pad;
                if (_cfg.MouseHit == "none" || !onPill)
                {
                    AppLog.Write("MOUSE passthrough at=" + sx + "," + sy);
                    InjectTapThrough(sx, sy, true);
                    return IntPtr.Zero;
                }
            }
            BeginPointer(1, "MOUSE", sx, sy, true);
            return IntPtr.Zero;
        }

        private IntPtr OnMouseMove(IntPtr hwnd, IntPtr lParam)
        {
            if (!_pointerActive || !_pointerIsMouse) return IntPtr.Zero;
            int lx = (short)(lParam.ToInt64() & 0xFFFF);
            int ly = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            MovePointer(ViewX + lx, ViewY + ly);
            return IntPtr.Zero;
        }

        private IntPtr OnMouseUp(IntPtr hwnd, IntPtr lParam)
        {
            if (!_pointerActive || !_pointerIsMouse) return IntPtr.Zero;
            int lx = (short)(lParam.ToInt64() & 0xFFFF);
            int ly = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            EndPointer(ViewX + lx, ViewY + ly, "up");
            return IntPtr.Zero;
        }

        private void BeginPointer(uint id, string type, int sx, int sy, bool isMouse)
        {
            // 已有一根手指/鼠标在进行手势时，忽略第二根手指的按下。
            // 否则 _activePointerId 会被第二指覆盖，第一指的 WM_POINTERUP 因
            // id 不匹配被丢弃，第二指抬起又进不了引擎（引擎只认第一指 id），
            // 手势引擎 _active 永久卡住，之后所有触摸全部失灵。
            if (_pointerActive)
            {
                AppLog.Write("POINTER down ignored reason=pointer_busy active_id=" + _activePointerId +
                             " new_id=" + id + " new_type=" + type);
                return;
            }
            EcoQos.NotifyInteraction();
            SurfaceXiaoBaiTiao.Watchdog.SetActivity("手势进行中");
            NoteActivity();
            _pointerIsMouse = isMouse;
            _activePointerId = id;
            _activePointerType = type;
            _pressScreenX = sx;
            _pressScreenY = sy;

            if (_cfg.EdgeGuardDip > 0 && _barAtScreenBottom)
            {
                double guard = Native.DipToPx(_cfg.EdgeGuardDip, (uint)_dpi);
                RectInt32 outer = _area.OuterBounds;
                if (sy >= outer.Y + outer.Height - guard)
                {
                    AppLog.Write("POINTER pressed ignored reason=edge_guard screenY=" + sy);
                    return;
                }
            }

            double fromBottomPx = (_area.OuterBounds.Y + _area.OuterBounds.Height) - sy;
            if (fromBottomPx < _lowestFromBottomPx)
            {
                _lowestFromBottomPx = fromBottomPx;
                AppLog.Write("TOUCH new_low fromBottomPx=" + fromBottomPx.ToString("0.0") +
                             " screenY=" + sy + " winBottom=" + (ViewY + _winH));
            }

            // 快速 5 连点兜底入口（不参与手势绑定）
            long nowTicks = Environment.TickCount64;
            if (nowTicks - _rapidTapLastMs <= 420) _rapidTapCount++;
            else _rapidTapCount = 1;
            _rapidTapLastMs = nowTicks;
            if (_rapidTapCount >= 5)
            {
                _rapidTapCount = 0;
                AppLog.Write("SETTINGS open via=emergency_5tap type=" + type);
                OpenSettings("emergency_5tap");
                return;
            }

            bool onPill = InsidePillScreen(sx, sy);
            AppLog.Write("POINTER down type=" + type + " id=" + id +
                         " screen=" + sx + "," + sy +
                         " win=" + ViewX + "," + ViewY + "," + _winW + "," + _winH +
                         " pill=" + (onPill ? "hit" : "pad") +
                         " fromBottomPx=" + fromBottomPx.ToString("0.0") +
                         " barDip=" + _cfg.BarHeightDip + "x" + _cfg.BarWidthDip +
                         " dpi=" + _dpi);

            _pointerDownMs = nowTicks;
            _pointerActive = true;
            _longPressFired = false;
            _pressMaxMovePx = 0;
            _ignoreCaptureLost = false;
            SetCapture(_inputHwnd);

            _engine.OnDown(id, type, sx * 96.0 / _dpi, sy * 96.0 / _dpi, nowTicks, (long)(nowTicks * 1000));
            SetVisual(GestureVisual.Pressed, 0);
            SurfaceXiaoBaiTiao.Watchdog.SetActivity("手势进行中");
        }

        private void MovePointer(int sx, int sy)
        {
            if (!_pointerActive) return;
            NoteActivity();
            double dx = sx - _pressScreenX;
            double dy = sy - _pressScreenY;
            int moved = (int)Math.Sqrt(dx * dx + dy * dy);
            if (moved > _pressMaxMovePx) _pressMaxMovePx = moved;
            if (_pressMaxMovePx > LongPressMoveTolerancePx)
            {
                // 一旦拖拽超过容差，本次按下不再是“长按”，也不再计入 5 连点兜底
                _rapidTapCount = 0;
            }
            _engine.OnMove(_activePointerId, sx * 96.0 / _dpi, sy * 96.0 / _dpi,
                Environment.TickCount64, (long)(Environment.TickCount64 * 1000));
        }

        private int LongPressMoveTolerancePx
        {
            get { return Math.Max(6, Native.DipToPx(10, (uint)_dpi)); }
        }

        private void EndPointer(int sx, int sy, string reason)
        {
            SurfaceXiaoBaiTiao.Watchdog.SetActivity("空闲");
            NoteActivity();
            if (_longPressFired)
            {
                // 长按已经触发过动作，但这次按下仍然占着鼠标捕获；不释放会让
                // 之后落在空白处的点击继续送回本窗口，表现就是“点了没反应”。
                _pointerActive = false;
                _longPressFired = false;
                _ignoreCaptureLost = true;
                ReleaseCapture();
                _ignoreCaptureLost = false;
                AppLog.Write("POINTER end reason=long_press capture_released=True");
                return;
            }
            if (!_engine.IsActive)
            {
                // 判定引擎已经结束（长按/取消等路径）但捕获可能还挂在本窗口上。
                // 只要退出时仍持有捕获，之后落在别处的点击会继续送回我们这里，
                // 表现就是“开始菜单开着，点空白关不掉”。所以无条件释放一次。
                _pointerActive = false;
                _ignoreCaptureLost = true;
                ReleaseCapture();
                _ignoreCaptureLost = false;
                AppLog.Write("POINTER end reason=" + reason + " engine_inactive capture_released=True" +
                             " capture=0x" + Native.GetCapture().ToInt64().ToString("X"));
                return;
            }

            _pointerActive = false;
            _ignoreCaptureLost = true;
            ReleaseCapture();
            _ignoreCaptureLost = false;

            _engine.OnUp(_activePointerId, sx * 96.0 / _dpi, sy * 96.0 / _dpi,
                Environment.TickCount64, (long)(Environment.TickCount64 * 1000));
            AppLog.Write("POINTER up type=" + _activePointerType + " id=" + _activePointerId +
                         " screen=" + sx + "," + sy + " reason=" + reason +
                         " actionFired=" + _engine.ActionFired + " held_ms=" + (Environment.TickCount64 - _pointerDownMs) +
                         " capture=0x" + Native.GetCapture().ToInt64().ToString("X") +
                         " capture_self=" + (Native.GetCapture() == _inputHwnd) +
                         " fg=" + Native.DescribeWindow(Native.GetForegroundWindow()) +
                         " region=" + _inputRegionMode);
            ApplyDeferredDock();
            if (_engine.TakeTapThroughRequest())
            {
                // 分层窗口没有 WinUI 子窗口树：临时把输入层设为鼠标穿透，
                // 再把这次点按作为一次真实点击投给下层窗口，下层因此被激活并收到点击。
                InjectTapThrough(sx, sy);
            }
            _pointerActive = false;
        }

        /// <summary>
        /// 点按穿透：输入层临时加 WS_EX_TRANSPARENT，向该点投递一次真实左键点击，
        /// 让下层窗口原生命中并激活；随后在后台恢复样式（不能阻塞 UI 线程）。
        /// 视觉层创建时就带 WS_EX_TRANSPARENT，无需处理。
        /// </summary>
        private void InjectTapThrough(int sx, int sy, bool fromMouse = false)
        {
            IntPtr hwnd = _inputHwnd;
            if (hwnd == IntPtr.Zero) return;
            // 触摸路径要防“注入的点击晚到又打回自己”，所以压一小段时间；
            // 鼠标转发不需要，压长了会把双击的第二下吞掉。
            if (!fromMouse) _tapThroughBusyUntilMs = Environment.TickCount64 + 260;
            bool sent = false;
            try
            {
                Native.SetHitTestDisabled(hwnd, true);
                Native.POINT hitPt = new Native.POINT(sx, sy);
                IntPtr under = Native.WindowFromPoint(hitPt);
                var sb = new StringBuilder(128);
                Native.GetClassName(under, sb, sb.Capacity);
                AppLog.Write("TAPTHROUGH under=0x" + under.ToString("X") + " class=" + sb);
                sent = Native.SendMouseClick(sx, sy);
            }
            catch (Exception ex)
            {
                AppLog.Write("TAPTHROUGH exception " + ex.Message);
            }
            AppLog.Write("TAPTHROUGH click sent=" + sent + " at=" + sx + "," + sy +
                         " type=" + _activePointerType + " transparent=1");
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // 等系统把注入的点击派发完，再恢复命中，避免点击打回自己。
                    System.Threading.Thread.Sleep(120);
                    if (!Native.IsWindow(hwnd)) return;
                    Native.SetHitTestDisabled(hwnd, false);
                    // SetHitTestDisabled(false) 已把区域清成全窗口，这里强制重算回“胶囊+容错”
                    _inputRegionMode = -1;
                    SyncRegionToCursor("tap_restore");
                    IntPtr fg = Native.GetForegroundWindow();
                    var fb = new StringBuilder(128);
                    Native.GetClassName(fg, fb, fb.Capacity);
                    AppLog.Write("TAPTHROUGH restored hwnd=0x" + hwnd.ToString("X") +
                                 " fg=0x" + fg.ToString("X") + " class=" + fb);
                }
                catch { }
            });
        }

        // ------------------------------------------------------------------
        // 鼠标穿透：低级鼠标钩子抢在系统命中测试之前收缩输入窗口区域
        //
        // 为什么不在 WM_NCHITTEST 里返回 HTTRANSPARENT：实测该返回值只在本进程内级联，
        // 鼠标点击落到别的进程窗口时会被系统直接吞掉（Chrome/记事本都不会被激活）。
        // 唯一可靠的做法是让输入窗口的“区域”不包含该点，系统才会把输入原生命中下层窗口。
        // 钩子在每个真实鼠标事件派发前运行，因此缩小区域总是赶在点击到达之前。
        // ------------------------------------------------------------------
        private static void EnsureMouseHook()
        {
            if (_mouseHook != IntPtr.Zero) return;
            _mouseHookProc = LowLevelMouse;
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseHookProc, GetModuleHandle(null), 0);
            AppLog.Write("MOUSEHOOK install hook=0x" + _mouseHook.ToInt64().ToString("X") +
                         " err=" + Marshal.GetLastWin32Error());
        }

        private static IntPtr LowLevelMouse(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    Native.MSLLHOOKSTRUCT info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                    int msg = wParam.ToInt32();
                    for (int i = 0; i < Instances.Count; i++)
                    {
                        Instances[i].OnLowLevelMouse(msg, info.pt.X, info.pt.Y, info.flags,
                            info.dwExtraInfo.ToInt64());
                    }
                }
                catch { }
            }
            return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        private void OnLowLevelMouse(int msg, int x, int y, uint flags, long extra)
        {
            // 注入事件也要处理：远程桌面/自动化/点按穿透都会注入鼠标。
            // 自己点按穿透期间注入的点击由 _tapThroughBusyUntilMs 挡住区域变更。
            long sig = extra & 0xFFFFFF00L;
            bool touchLike = sig == 0xFF515700L;
            bool pen = touchLike && (extra & 0x80L) != 0;
            // 触摸走 WM_POINTER，不收缩区域，否则手势区会被自己关掉
            if (touchLike && !pen) return;
            // 触摸在系统里可能再被“提升”成鼠标消息，签名不一定还在；刚有触摸时一律不收缩
            if (!pen && Environment.TickCount64 - _lastTouchMs < 250) return;
            // 笔按 pen_hit 决定：hotspot 表示笔也用手势，不能穿透
            if (pen && _cfg.PenHit != "none") return;

            _lastRealMouseMs = Environment.TickCount64;
            _llInHot = x >= _hotScreen.Left && x < _hotScreen.Right &&
                       y >= _hotScreen.Top && y < _hotScreen.Bottom;
            bool onPill = x >= _screenPillX && x < _screenPillX + _pillW &&
                          y >= _screenPillY && y < _screenPillY + _pillH;
            // 滚轮/右键/中键/侧键落在扩展热区：只让这一次事件穿透，120ms 后恢复完整热区。
            // 这样既保留“热区空白处不挡下层滚动/右键”，又不会像旧逻辑那样把区域长期裁成胶囊、
            // 连触摸也一起挡掉。
            bool nonGesture = msg == Native.WM_MOUSEWHEEL || msg == Native.WM_RBUTTONDOWN ||
                              msg == Native.WM_MBUTTONDOWN || msg == Native.WM_XBUTTONDOWN;
            if (nonGesture && _llInHot && !onPill)
            {
                ApplyInputRegion(2, "mouse_passthrough");
                _regionRestoreAtMs = Environment.TickCount64 + 120;
                return;
            }
            if (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_RBUTTONDOWN ||
                msg == Native.WM_MBUTTONDOWN || msg == Native.WM_XBUTTONDOWN)
            {
                _llBtnDown = true;
                _llStartOnPill = onPill;
                // 鼠标在热区空白处按下：这次点击要整个穿透（按下+抬起都落到下层窗口），
                // 记一笔，区域从现在一直空到抬起派发完，别依赖下层窗口的隐式鼠标捕获。
                if (!pen && !onPill && _llInHot && MousePassThroughActive)
                    _llPassThroughClick = true;
                // 开始菜单打开后的第一次点击：立刻记录落点，一条日志就能定论。
                if (Environment.TickCount64 < _smProbeUntilMs)
                {
                    _smProbeUntilMs = 0;
                    DumpStartMenuProbe("click", x, y);
                }
            }
            else if (msg == Native.WM_LBUTTONUP || msg == Native.WM_RBUTTONUP ||
                     msg == Native.WM_MBUTTONUP || msg == Native.WM_XBUTTONUP)
            {
                _llBtnDown = false;
                // 抬起也要在空区域下派发完才恢复，否则 WM_*BUTTONUP 会先被条抢回去。
                if (_llPassThroughClick) _regionRestoreAtMs = Environment.TickCount64 + 150;
            }
            RecomputeInputRegion(pen ? "pen" : "mouse", pen);
        }

        // 按当前光标位置同步区域：鼠标模式下热区保持完整，只有“按下/滚轮”这类事件在钩子里临时让路。
        // 之前这里在悬停时把区域裁成“仅胶囊”，会让触摸（尤其被系统提升成鼠标的触摸）摸不到扩展热区。
        private void SyncRegionToCursor(string why)
        {
            // 开始菜单可见期间一律空区域，别让按光标重算把热区又撑回来。
            if (_smYieldActive) { ApplyInputRegion(2, why + "/startmenu_yield"); return; }
            Native.POINT cp;
            if (!Native.GetCursorPos(out cp)) return;
            bool inHot = cp.X >= _hotScreen.Left && cp.X < _hotScreen.Right &&
                         cp.Y >= _hotScreen.Top && cp.Y < _hotScreen.Bottom;
            // 关闭“允许鼠标操作”时，热区对鼠标整体让路：点下去落到下层窗口，而不是被小白条吃掉。
            if (!_cfg.EnableMousePointer)
            {
                ApplyInputRegion(inHot ? 2 : 0, why + "/mouse_disabled");
                return;
            }
            // 鼠标模式不再按“光标在不在热区”裁剪区域：热区对触摸始终完整可命中。
            ApplyInputRegion(0, why);
        }

        /// <summary>
        /// 开始菜单点击探针。phase=arm 记录“打开后此刻”的窗口状态；phase=click 记录“下一次点击”落点。
        /// 这两行是判断“点击被我们吃掉”还是“开始菜单没拿到前台”的唯一直接证据。
        /// </summary>
        private void DumpStartMenuProbe(string phase, int cx = int.MinValue, int cy = int.MinValue)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("SM PROBE phase=").Append(phase);
            if (cx != int.MinValue)
            {
                var pt = new Native.POINT(cx, cy);
                IntPtr hit = Native.WindowFromPoint(pt);
                IntPtr child = IntPtr.Zero;
                if (hit != IntPtr.Zero)
                {
                    var cpt = pt;
                    Native.ScreenToClient(hit, ref cpt);
                    child = Native.ChildWindowFromPointEx(hit, cpt, 1 /* CWP_SKIPINVISIBLE */);
                }
                sb.Append(" pt=").Append(cx).Append(",").Append(cy)
                  .Append(" wfp=").Append(Native.DescribeWindow(hit))
                  .Append(" wfp_ours=").Append(hit == _visualHwnd || hit == _inputHwnd)
                  .Append(" child=").Append(child != IntPtr.Zero && child != hit
                        ? Native.DescribeWindow(child) : "same");
            }
            sb.Append(" fg=").Append(Native.DescribeWindowP(Native.GetForegroundWindow()));
            sb.Append(" visual=").Append(DescribeOwnWindow(_visualHwnd, cx, cy));
            sb.Append(" input=").Append(DescribeOwnWindow(_inputHwnd, cx, cy));
            sb.Append(" region=").Append(_inputRegionMode)
              .Append(" llInHot=").Append(_llInHot)
              .Append(" btnDown=").Append(_llBtnDown)
              .Append(" startOnPill=").Append(_llStartOnPill)
              .Append(" lwin=0x").Append(((ushort)Native.GetAsyncKeyState(0x5B)).ToString("X4"))
              .Append(" rwin=0x").Append(((ushort)Native.GetAsyncKeyState(0x5C)).ToString("X4"));
            AppLog.Write(sb.ToString());
        }

        /// <summary>
        /// 手势打开了开始菜单：把输入窗整块让路，并持续盯住开始菜单是否还可见。
        /// 不用固定时长——固定时长挡不住“过几秒再点空白”，而且只管鼠标、不管触摸；
        /// 只要菜单还在，热区矩形可命中就会把点击吃掉。
        /// </summary>
        private void BeginStartMenuYield(string action)
        {
            _smYieldActive = true;
            _smLastSeenMs = 0;
            _smPollMs = 0;
            _smLoggedSeen = false;
            _smDetectUntilMs = Environment.TickCount64 + 4000; // 给菜单 4 秒出现
            _smProbeUntilMs = Environment.TickCount64 + 10000;
            // 动作已经执行完，手势该收尾了：不能一边让路一边还攥着鼠标/触摸捕获，
            // 否则菜单拿不到输入，点击也回不到桌面。
            if (_pointerActive) CancelPointer("startmenu_open");
            ApplyInputRegion(2, "startmenu_open");
            AppLog.Write("SM PROBE phase=arm action=" + action +
                " fg=" + Native.DescribeWindowP(Native.GetForegroundWindow()) +
                " region=" + _inputRegionMode);
            DumpStartMenuProbe("arm");
        }

        /// <summary>每帧调用（内部限流 120ms）：菜单可见则维持空区域，不可见则恢复。</summary>
        private void PollStartMenu(long now)
        {
            if (!_smYieldActive) return;
            if (now - _smPollMs < 120) return;
            _smPollMs = now;

            IntPtr sm = FindStartMenuWindow();
            if (sm != IntPtr.Zero)
            {
                _smLastSeenMs = now;
                if (!_smLoggedSeen)
                {
                    _smLoggedSeen = true;
                    AppLog.Write("SM PROBE phase=visible sm=" + Native.DescribeWindowP(sm) +
                        " fg=" + Native.DescribeWindowP(Native.GetForegroundWindow()) +
                        " region=" + _inputRegionMode);
                }
                if (_inputRegionMode != 2) ApplyInputRegion(2, "startmenu_visible");
                return;
            }

            if (_smLastSeenMs > 0)
            {
                if (now - _smLastSeenMs > 600) EndStartMenuYield("closed");
            }
            else if (now > _smDetectUntilMs)
            {
                // 4 秒都没见到菜单窗口（动作不是真开菜单/系统太慢）：放弃让路，恢复热区。
                EndStartMenuYield("not_found");
            }
        }

        private void EndStartMenuYield(string why)
        {
            _smYieldActive = false;
            _inputRegionMode = -1; // 强制按当前光标重算一次
            AppLog.Write("SM PROBE phase=closed why=" + why +
                " fg=" + Native.DescribeWindowP(Native.GetForegroundWindow()) +
                " region=" + _inputRegionMode);
            DumpStartMenuProbe("closed/" + why);
            SyncRegionToCursor("startmenu_" + why);
        }

        private string DescribeOwnWindow(IntPtr h, int cx, int cy)
        {
            if (h == IntPtr.Zero) return "none";
            Native.RECT r;
            Native.GetWindowRect(h, out r);
            long ex = (long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
            var flags = new System.Text.StringBuilder();
            if ((ex & Native.WS_EX_LAYERED) != 0) flags.Append('L');
            if ((ex & Native.WS_EX_NOACTIVATE) != 0) flags.Append('N');
            if ((ex & Native.WS_EX_TOPMOST) != 0) flags.Append('M');
            if ((ex & Native.WS_EX_TRANSPARENT) != 0) flags.Append('X');
            if ((ex & Native.WS_EX_TOOLWINDOW) != 0) flags.Append('T');

            int hx = cx != int.MinValue ? cx : (r.Left + r.Right) / 2;
            int hy = cy != int.MinValue ? cy : (r.Top + r.Bottom) / 2;
            long lp = ((long)(hy & 0xFFFF) << 16) | (uint)(hx & 0xFFFF);
            long ht = Native.SendMessageW(h, Native.WM_NCHITTEST, IntPtr.Zero, (IntPtr)lp).ToInt64();

            return "{hwnd=0x" + h.ToInt64().ToString("X") +
                   " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom +
                   " ex=" + (flags.Length == 0 ? "-" : flags.ToString()) +
                   " nchittest=" + ht + "}";
        }

        // 鼠标“点热区空白处应当穿透给下层”的配置条件：设备分流开启、鼠标只认胶囊、鼠标功能没整体关。
        private bool MousePassThroughActive =>
            _cfg.EnableMousePointer && _cfg.DeviceSplit != "false" && _cfg.MouseHit != "hotspot";

        private void RecomputeInputRegion(string why, bool penEvent = false)
        {
            if (_inputHwnd == IntPtr.Zero) return;
            // 点按穿透期间必须保持空区域，等注入点击派发完再恢复
            if (Environment.TickCount64 < _tapThroughBusyUntilMs) return;
            // 开始菜单可见期间整块让路（触摸/鼠标都穿透），由 PollStartMenu 负责恢复。
            if (_smYieldActive) { ApplyInputRegion(2, why + "/startmenu_yield"); return; }

            int want = 0; // 完整热区
            if (penEvent)
            {
                // pen_hit=none：笔在热区里整个让给下层（含胶囊），否则笔会被 HTTRANSPARENT 吞掉
                if (_llInHot) want = 2;
            }
            else if (!_cfg.EnableMousePointer)
            {
                // 鼠标关闭：热区内完全穿透，点击/悬停都交给下层窗口
                if (_llInHot) want = 2;
            }
            else if (MousePassThroughActive && _llInHot)
            {
                // 只有鼠标“真的要操作热区空白处”时才让路（LL 钩子在系统命中测试之前改区域）。
                // 悬停本身不再把窗口裁成胶囊：WM_POINTER 的触点同样受窗口区域约束，
                // 一旦裁掉，手指落到胶囊上方的扩展热区时会被系统直接判给任务栏/下层窗口，
                // 表现为“热区明明有 22dip，实际只有 6dip 胶囊能摸到”。
                // _llPassThroughClick：空白处那一次点击从按下到抬起都要穿透，抬起不能被条抢回去。
                want = (_llBtnDown || _llPassThroughClick) && !_llStartOnPill ? 2 : 0;
            }
            ApplyInputRegion(want, why);
        }

        private void ApplyInputRegion(int mode, string why)
        {
            // 开始菜单打开期间任何“撑回热区”的请求都压成空区域：输入窗是 TOPMOST，
            // 只要热区矩形可命中，空白处的点击就会被它吃掉，开始菜单永远收不起来。
            if (_smYieldActive && mode != 2)
            {
                AppLog.Write("INPUTREGION override requested=" + mode + " forced=2 why=" + why);
                mode = 2;
            }
            if (mode == _inputRegionMode) return;
            IntPtr hwnd = _inputHwnd;
            if (hwnd == IntPtr.Zero) return;
            bool ok;
            if (mode == 0)
            {
                // 整窗可命中：胶囊上方的扩展热区必须留着，否则手指起手摸不到、手势变难触发。
                // 鼠标点在空白处不再靠裁区域解决，而是在 OnMouseDown 里把这一下转投给下层窗口。
                ok = Native.SetWindowRgn(hwnd, IntPtr.Zero, false) != 0;
            }
            else
            {
                int l = 0, t = 0, r = 0, b = 0;
                if (mode == 1)
                {
                    l = _pillX; t = _pillY;
                    r = _pillX + _pillW; b = _pillY + _pillH;
                }
                IntPtr rgn = Native.CreateRectRgn(l, t, r, b);
                if (rgn == IntPtr.Zero) return;
                ok = Native.SetWindowRgn(hwnd, rgn, false) != 0;
                if (!ok) Native.DeleteObject(rgn); // 成功后区域归系统所有，不能再删
            }
            if (!ok) return;
            _inputRegionMode = mode;
            AppLog.Write("INPUTREGION mode=" + (mode == 0 ? "full" : mode == 1 ? "pill" : "empty") +
                         " why=" + why);
        }

        private void CancelPointer(string reason)
        {
            if (!_pointerActive) return;
            AppLog.Write("POINTER canceled reason=" + reason + " type=" + _activePointerType +
                         " id=" + _activePointerId);
            _pointerActive = false;
            _ignoreCaptureLost = true;
            ReleaseCapture();
            _ignoreCaptureLost = false;
            _engine.Cancel();
            ApplyDeferredDock();
        }

        private void CheckLongPress(long now)
        {
            if (!_pointerActive || _longPressFired) return;
            if (now - _pointerDownMs < _cfg.SettingsLongPressMs) return;
            if (_engine.ActionFired) return;
            // 位移一旦超出容差就是拖拽/滑动，不再判长按（避免拖拽途中弹设置或截屏）。
            if (_pressMaxMovePx > LongPressMoveTolerancePx) return;
            _longPressFired = true;
            string action = _cfg.GetBinding("long_press");
            AppLog.Write("POINTER long_press fired held_ms=" + (now - _pointerDownMs) +
                         " type=" + _activePointerType + " id=" + _activePointerId +
                         " movedPx=" + _pressMaxMovePx + " tolPx=" + LongPressMoveTolerancePx +
                         " action=" + action);
            _pointerActive = false;
            _ignoreCaptureLost = true;
            ReleaseCapture();
            _ignoreCaptureLost = false;
            _engine.Cancel();
            SetVisual(GestureVisual.Idle, 0);
            GestureAction(action, "long_press");
        }

        private static uint PointerId(IntPtr wParam)
        {
            return (uint)(wParam.ToInt64() & 0xFFFF);
        }

        private static string PointerTypeName(int type)
        {
            if (type == PT_TOUCH) return "TOUCH";
            if (type == PT_PEN) return "PEN";
            if (type == PT_MOUSE) return "MOUSE";
            return "PT_" + type;
        }

        // ------------------------------------------------------------------
        // 托盘/热键/单实例入口
        // ------------------------------------------------------------------
        private void RegisterEntryPoints()
        {
            if (!_isPrimary) return;
            bool ok = Native.RegisterHotKey(_inputHwnd, HotkeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, Native.VK_H);
            AppLog.Write("HOTKEY register id=" + HotkeyId + " ctrl+alt+H ok=" + ok +
                         " err=" + Marshal.GetLastWin32Error());
            bool okRec = Native.RegisterHotKey(_inputHwnd, RecHotkeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x52 /* R */);
            AppLog.Write("HOTKEY register id=" + RecHotkeyId + " ctrl+alt+R (record) ok=" + okRec +
                         " err=" + Marshal.GetLastWin32Error());
            // 应急入口：万一位置算歪了（跑出屏幕/停在半空），按一下立刻按任务栏几何重新贴合。
            bool okRedock = Native.RegisterHotKey(_inputHwnd, RedockHotkeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x44 /* D */);
            AppLog.Write("HOTKEY register id=" + RedockHotkeyId + " ctrl+alt+D (redock) ok=" + okRedock +
                         " err=" + Marshal.GetLastWin32Error());
        }

        private void OpenSettings(string via)
        {
            AppLog.Write("SETTINGS open via=" + via);
            try { _openSettings?.Invoke(); }
            catch (Exception ex) { AppLog.Write("SETTINGS open failed " + ex); }
        }

        // ------------------------------------------------------------------
        // 几何
        // ------------------------------------------------------------------
        private bool _barAtScreenBottom;

        public void ApplyConfig(Config cfg)
        {
            _cfg = cfg;
            _engine.SetConfig(cfg);
            _alphaTarget = AlphaForVisual(GestureVisual.Idle);
            RecomputeGeometry("config");
            RecomputeAlphaTarget();
            // “允许鼠标操作”可能在这次配置里被打开/关闭：立即按当前光标位置重算输入区域，
            // 否则要等下一次鼠标移动才会生效（关闭时要让用户马上能点穿过去）。
            SyncRegionToCursor("config");
            AppLog.Write("CONFIG apply bar=" + cfg.BarWidthDip + "x" + cfg.BarHeightDip +
                         " idle_alpha=" + cfg.IdleAlpha + " active_alpha=" + cfg.ActiveAlpha +
                         " pad=" + cfg.HitPadXDip + "/" + cfg.HitPadTopDip +
                         " policy=" + cfg.VisibilityPolicy + " fullscreen=" + cfg.FullscreenMode +
                         " adaptive=" + cfg.Adaptive + " solid_ignored=" + cfg.ForceSolid);
        }

        public bool UpdateGeometry() { return RecomputeGeometry("poll"); }

        /// <summary>按当前任务栏几何做一次绝对定位。目标与上次一致时视为已完成，不再重设窗口。</summary>
        private bool RecomputeGeometry(string why = "other")
        {
            RectInt32 outer = _area.OuterBounds;
            if (outer.Width <= 0 || outer.Height <= 0) return false;

            int cx = outer.X + outer.Width / 2;
            int cy = outer.Y + outer.Height / 2;
            uint dpi = Native.DpiForRect(cx, cy);
            if (dpi == 0) dpi = (uint)Math.Max(96, _dpi);
            _dpi = (int)dpi;
            Native.RECT work;
            bool workLive = Native.TryGetWorkArea(cx, cy, out work);
            if (!workLive) { work.Left = outer.X; work.Top = outer.Y; work.Right = outer.X + outer.Width; work.Bottom = outer.Y + outer.Height; }

            Native.RECT tb;
            int visibleTop;
            bool tbVisible;
            bool tbRgn;
            bool tbKnown = Native.TryGetTaskbarRect(out tb, out visibleTop, out tbVisible, out tbRgn);
            bool tbUsable = tbKnown && tbVisible && Native.TaskbarRectVisibleOn(tb, new Native.RECT
            {
                Left = outer.X,
                Top = outer.Y,
                Right = outer.X + outer.Width,
                Bottom = outer.Y + outer.Height
            });
            string edge = tbUsable ? Native.TaskbarEdge(tb, new Native.RECT
            {
                Left = outer.X,
                Top = outer.Y,
                Right = outer.X + outer.Width,
                Bottom = outer.Y + outer.Height
            }) : "none";

            bool autoHide = Native.TaskbarAutoHide();
            int screenBottom = outer.Y + outer.Height;
            _areaTop = outer.Y;
            _areaBottom = screenBottom;

            // 传感器卫生检查：自动隐藏/浮层动画期间，任务栏窗口会被挪到屏幕外、或只露出 1~4px，
            // 这时读到的“可见上沿”不是可用的贴合基准。整条丢弃，别让它把条带到屏幕外。
            bool visTopSane = tbUsable && visibleTop >= outer.Y && visibleTop <= screenBottom - 8;

            int bottom;
            string bottomSource;
            if (autoHide && edge == "bottom")
            {
                // 自动隐藏：永远贴屏幕底，不跟任务栏那条露出来的边。
                // 以前这里分“露边/收回”两套基准，任务栏一进一出就换一次基准，位置就来回跳。
                bottom = screenBottom;
                bottomSource = "autohide_bottom";
            }
            else if (edge == "bottom" && visTopSane)
            {
                bottom = visibleTop;
                bottomSource = "taskbar";
            }
            else if (edge == "bottom")
            {
                bottom = workLive ? work.Bottom : screenBottom;
                bottomSource = workLive ? "workarea_reject" : "outer_reject";
                AppLog.Write("GEO sensor_reject visTop=" + visibleTop +
                             " tb=" + tb.Left + "," + tb.Top + "," + tb.Right + "," + tb.Bottom +
                             " screen=" + outer.Y + ".." + screenBottom +
                             " fallback=" + bottom + " (" + bottomSource + ")");
            }
            else
            {
                bottom = workLive ? work.Bottom : screenBottom;
                bottomSource = workLive ? "workarea" : "outer";
            }

            // 绝对定位的最后一道闸：基准本身越界就退回屏幕底，绝不让后续计算继承一个坏值。
            if (bottom < outer.Y + 8 || bottom > screenBottom + 2)
            {
                AppLog.Write("GEO bottom_clamp raw=" + bottom + " screen=" + outer.Y + ".." + screenBottom +
                             " src=" + bottomSource + " tbVisTop=" + visibleTop + " autoHide=" + autoHide);
                bottom = screenBottom;
                bottomSource += "_clamped";
            }

            // ---- 稳定判定：过渡帧丢弃 ----
            // 任务栏展开/收起、自动隐藏进出场本身是一段动画，150ms 轮询会连续读到几个中间值；
            // 每个中间值都去 SetWindowPos + 重设弹簧目标，视觉上就是“跟着任务栏一帧一帧抖”。
            // 同一份几何必须连续稳定 GeoStableMs 才应用，中间帧直接丢弃。
            // 首帧和显式动作（创建/显示/改配置/重定位/全屏恢复）不等待，避免启动或操作变慢。
            string sig = screenBottom + ":" + bottom + ":" + bottomSource +
                         ":edge=" + edge + ":autohide=" + autoHide + ":dpi=" + dpi;
            bool mustApplyNow = !_hasAppliedGeo || _dragActive ||
                                why == "create" || why == "show" || why == "config" ||
                                why == "fullscreen_restore" || why == "deferred_dock" ||
                                why.StartsWith("redock:");
            long sigNow = Environment.TickCount64;
            if (!mustApplyNow && sig != _geoSig)
            {
                if (sig != _pendingGeoSig)
                {
                    _pendingGeoSig = sig;
                    _pendingGeoMs = sigNow;
                    if (sigNow - _lastGeoSigLogMs >= 1000)
                    {
                        _lastGeoSigLogMs = sigNow;
                        AppLog.Write("GEO pending sig=" + sig + " why=" + why +
                                     " (过渡帧，等 " + GeoStableMs + "ms 稳定)");
                    }
                    return false;
                }
                if (sigNow - _pendingGeoMs < GeoStableMs)
                {
                    return false;
                }
                AppLog.Write("GEO accept stable_ms=" + (sigNow - _pendingGeoMs) +
                             " sig=" + sig + " why=" + why);
            }
            _geoSig = sig;
            _pendingGeoSig = "";
            _hasAppliedGeo = true;

            int gapPx = Math.Max(1, Native.DipToPx(_cfg.DockGapDip, dpi));
            bottom -= gapPx;

            int barPx = Math.Max(2, Native.DipToPx(_cfg.BarHeightDip, dpi));
            int barWidthPx = Math.Max(24, Native.DipToPx(_cfg.BarWidthDip, dpi));
            if ((barWidthPx & 1) != 0) barWidthPx++;
            if ((barPx & 1) != 0) barPx++;

            int barX = outer.X + (outer.Width - barWidthPx) / 2;
            int barY = bottom - barPx;
            _barAtScreenBottom = (barY + barPx >= outer.Y + outer.Height - 2);

            int padX = Math.Max(0, Native.DipToPx(_cfg.HitPadXDip, dpi));
            // 触控带高度必须尊重配置：以前这里写死 60dip，配置里的 hit_pad_top_dip 完全不生效，
            // 结果小白条上方一大片透明区域也会吃掉点击，下层窗口点不活。
            int padTop = Math.Max(0, Native.DipToPx(_cfg.HitPadTopDip, dpi));

            int wantW = barWidthPx + padX * 2;
            int wantH = barPx + padTop;
            int winX = barX - padX;
            int winY = barY - padTop;

            if (winX < outer.X) winX = outer.X;
            if (winX + wantW > outer.X + outer.Width) winX = outer.X + outer.Width - wantW;
            if (winY < outer.Y) winY = outer.Y;

            // 垂直方向的边界钳制：窗口底边不许越过屏幕底，顶边不许越过屏幕顶。
            // 正常路径下 winY 恒等于 barY-padTop，这一步不会生效；只有传感器/上游算错时才会命中，
            // 命中即记一条带原始值的 warning——这是“条跑出屏幕”不可能发生的硬保证。
            int rawWinY = winY;
            int maxWinY = screenBottom - wantH;
            if (maxWinY < outer.Y) maxWinY = outer.Y;
            if (winY > maxWinY) winY = maxWinY;
            if (winY != rawWinY)
                AppLog.Write("GEO clamp rawY=" + rawWinY + " clampedY=" + winY +
                             " screen=" + outer.Y + ".." + screenBottom +
                             " winH=" + wantH + " barY=" + barY + " src=" + bottomSource);

            // 自激检查：窗口底边离屏幕底还有多少 px、与任务栏窗口矩形有没有重叠。
            // 自动隐藏的触发带就在屏幕最底 1~2px 里，窗口一旦压进去，它自己就能把任务栏勾出来，
            // 任务栏一动几何基准又变，于是来回振荡。这里只取证，不改几何（正常 gap=2dip 时不会命中）。
            int edgeGapPx = screenBottom - (winY + wantH);
            // 只跟“实际可见的任务栏”比：任务栏窗口本身比可见条更高，上半截是透明的，
            // 拿 tb.Top 比会把正常的贴合误报成重叠。
            int tbVisTopPx = tbUsable ? Math.Max(tb.Top, Math.Min(visibleTop, tb.Bottom)) : 0;
            int tbOverlapPx = tbUsable
                ? Math.Max(0, Math.Min(winY + wantH, tb.Bottom) - Math.Max(winY, tbVisTopPx))
                : 0;

            // ---- 死区：小于阈值不动 ----
            // 绝对定位下目标偶尔会有 1px 级的差异（任务栏 rect 取整、不同来源的 visibleTop）。
            // 这种亚像素级差异不值得再来一次 SetWindowPos + 重绘，直接当作“已在位”。
            int dzPx = Math.Max(1, Native.DipToPx(GeoDeadzoneDip, dpi));
            if (_hasAppliedGeo && _visualHwnd != IntPtr.Zero &&
                wantW == _winW && wantH == _winH && barWidthPx == _pillW && barPx == _pillH &&
                Math.Abs(winX - _winX) <= dzPx && Math.Abs(winY - _winY) <= dzPx &&
                (winX != _winX || winY != _winY))
            {
                long dzNow = Environment.TickCount64;
                if (dzNow - _lastDeadzoneLogMs >= 5000)
                {
                    _lastDeadzoneLogMs = dzNow;
                    AppLog.Write("GEO deadzone dx=" + (winX - _winX) + " dy=" + (winY - _winY) +
                                 " dz=" + dzPx + " why=" + why + " (小于阈值，不动)");
                }
                return false;
            }

            if (winX == _winX && winY == _winY && wantW == _winW && wantH == _winH &&
                barWidthPx == _pillW && barPx == _pillH && _visualHwnd != IntPtr.Zero)
            {
                // 目标 rect 和上次完全一致：绝对定位下这就是“已经在正确位置”，
                // 不再重设窗口、不再重渲染。以前 force 会绕过这一步，于是每次
                // WM_SETTINGCHANGE / 每次手势结束都白做一遍 SetWindowPos + 全量重绘。
                _noopCount++;
                long nnow = Environment.TickCount64;
                if (nnow - _lastNoopLogMs >= 5000)
                {
                    _lastNoopLogMs = nnow;
                    AppLog.Write("GEO noop count=" + _noopCount + " since_last_log=5s last_why=" + why +
                                 " win=" + _winX + "," + _winY + "," + _winW + "," + _winH);
                }
                return false;
            }

            // 位置序列：目标 rect + 任务栏 rect + 与上次的差值。
            // 连续同向累积时额外打一条 DRIFT，让日志一屏就能看出是不是在单调漂移。
            int dY = _hasLastTarget ? winY - _lastTargetY : 0;
            _sameDirDeltas = (dY != 0 && dY == _lastDeltaY) ? _sameDirDeltas + 1 : (dY != 0 ? 1 : 0);
            _lastDeltaY = dY;
            _lastTargetY = winY;
            _hasLastTarget = true;
            AppLog.Write("POS win=" + winX + "," + winY + "," + wantW + "," + wantH +
                         " pill=" + (barX) + "," + (barY) + "," + barWidthPx + "," + barPx +
                         " tb=" + tb.Left + "," + tb.Top + "," + tb.Right + "," + tb.Bottom +
                         " visTop=" + visibleTop + " tbOk=" + tbUsable +
                         " edge=" + edge + " autohide=" + autoHide +
                         " bottom=" + bottomSource + " gap=" + gapPx + " dpi=" + dpi +
                         " edge_gap=" + edgeGapPx + " tb_overlap=" + tbOverlapPx +
                         " dY=" + dY + " same_dir=" + _sameDirDeltas + " why=" + why);
            if (autoHide && edge == "bottom" && edgeGapPx <= 1)
            {
                AppLog.Write("GEO trigger_band autohide edge_gap=" + edgeGapPx +
                             " tb_overlap=" + tbOverlapPx + " src=" + bottomSource +
                             " => 窗口压进了自动隐藏触发带，可能自激勾出任务栏");
            }
            if (_sameDirDeltas >= 6)
            {
                AppLog.Write("GEO DRIFT suspicion consecutive=" + _sameDirDeltas +
                             " dY=" + dY + " winY=" + winY + " barY=" + barY +
                             " bottom=" + bottomSource + " visTop=" + visibleTop +
                             " tb=" + tb.Top + ".." + tb.Bottom + " autohide=" + autoHide);
                _sameDirDeltas = 0;
            }

            bool sizeChanged = wantW != _winW || wantH != _winH || _visualHwnd == IntPtr.Zero;
            // 只有“画布形状完全不变、只是位置变了”才做过渡。
            // 尺寸/DPI/内边距一变，窗口原点与胶囊的换算关系也跟着变，逐帧插值会把窗口插到错误口径上；
            // 这类系统级变化直接落位（任务栏自己的过渡动画会掩盖这一帧）。
            bool shapeSame = !sizeChanged && _visualHwnd != IntPtr.Zero &&
                             barWidthPx == _pillW && barPx == _pillH &&
                             padX == _pillX && padTop == _pillY;
            bool animate = shapeSame && _shown && !_fullscreenHidden && !_dragActive;

            _winX = winX; _winY = winY; _winW = wantW; _winH = wantH;
            _pillX = barX - winX; _pillY = barY - winY; _pillW = barWidthPx; _pillH = barPx;
            _dockBaseY = winY;

            if (sizeChanged) ResizeSurface();

            // 位置过渡：单调缓动，不设弹簧目标，不会“追击→过冲→再追击”。
            double targetCX = barX + barWidthPx / 2.0;
            double targetCY = barY + barPx;
            double moveDist = Math.Sqrt(
                (targetCX - _tween.X) * (targetCX - _tween.X) +
                (targetCY - _tween.Y) * (targetCY - _tween.Y));
            // 任务栏换边这种整屏级位移（>320px）不做 200ms 拖影，直接落位。
            bool moving = animate && moveDist <= 320 && StartPillAnim(targetCX, targetCY, Environment.TickCount64);
            AppLog.Write((moving ? "GEO tween" : "GEO snap") + " why=" + why +
                         " from=" + _tween.X.ToString("0.0") + "," + _tween.Y.ToString("0.0") +
                         " to=" + targetCX.ToString("0.0") + "," + targetCY.ToString("0.0") +
                         " dur=" + (moving ? _tween.DurationMs : 0) + "ms shape_same=" + shapeSame);
            if (!moving) SnapPillAnim(targetCX, targetCY);

            ApplyWindowFrame(true);
            if (!_regionSyncedOnce)
            {
                // 启动时光标可能已经停在热区里，先按位置同步一次。
                // 新窗口默认没有区域（=整个矩形都吃鼠标），这里强制算一次收缩区域。
                _regionSyncedOnce = true;
                _inputRegionMode = -1;
                SyncRegionToCursor("startup");
            }
            else
            {
                // 窗口尺寸/胶囊位置变了，区域必须按新坐标重算（mode=0 也是具体区域，不能跳过）
                _inputRegionMode = -1;
                RecomputeInputRegion("geometry");
            }
            AppLog.Write("REGION layered win=" + _winX + "," + _winY + "," + _winW + "," + _winH +
                         " pill=" + _pillX + "," + _pillY + "," + _pillW + "," + _pillH +
                         " padX=" + padX + " padTop=" + padTop +
                         " dpi=" + dpi + " bottom=" + bottomSource +
                         " gap=" + gapPx + " taskbar=" + (tbUsable ? "yes" : "no") +
                         " autohide=" + autoHide + " edge=" + edge);

            Geometry = new GeometrySnapshot
            {
                Dpi = (int)dpi,
                WindowWidth = _winW,
                WindowHeight = _winH,
                PillOffsetX = _pillX,
                PillOffsetY = _pillY,
                PillWidth = _pillW,
                PillHeight = _pillH,
                PadX = padX,
                PadTop = padTop,
                Gap = gapPx,
                TaskbarUsable = tbUsable,
                BottomSource = bottomSource,
                Edge = edge
            };
            var geoHandler = GeometryChanged;
            if (geoHandler != null) geoHandler(Geometry);

            Render();
            return true;
        }

        /// <summary>当前实际显示的窗口左上角（动画进行中是中间位置，静止时等于目标）。</summary>
        private int ViewX { get { return (int)Math.Round(_tween.X - (_pillX + _pillW / 2.0)); } }
        private int ViewY { get { return (int)Math.Round(_tween.Y - (_pillY + _pillH)); } }

        private void ApplyWindowFrame(bool move)
        {
            if (_visualHwnd == IntPtr.Zero) return;
            int x = ViewX;
            // 每帧钳制：动画中途、拖动回弹、传感器偶发越界都不会把窗口送出屏幕。
            int y = ClampFrameY(ViewY + (int)Math.Round(_offsetY));
            uint flags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE;
            if (!move) flags |= Native.SWP_NOMOVE;
            _lastAppliedX = x; _lastAppliedY = y;
            _lastAppliedW = _winW; _lastAppliedH = _winH;
            Native.SetWindowPos(_visualHwnd, IntPtr.Zero, x, y, _winW, _winH, flags);
            Native.SetWindowPos(_inputHwnd, IntPtr.Zero, x, y, _winW, _winH, flags);
            // 热区/取色/指针换算都以“看得见的位置”为准，动画每一帧都要跟上，
            // 否则会出现条已经移过去、点击还落在旧位置的“看得见却点不到”。
            SyncHotRectToView(x, y);
        }

        /// <summary>把 y 钳在当前显示器范围内。越界时记一次日志（限流），便于事后定位是谁算错的。</summary>
        private int ClampFrameY(int y)
        {
            int maxY = _areaBottom - _winH;
            if (maxY < _areaTop) maxY = _areaTop;
            int clamped = y < _areaTop ? _areaTop : (y > maxY ? maxY : y);
            if (clamped != y)
            {
                long now = Environment.TickCount64;
                if (now - _lastClampLogMs > 2000)
                {
                    _lastClampLogMs = now;
                    AppLog.Write("GEO frame_clamp rawY=" + y + " clampedY=" + clamped +
                                 " area=" + _areaTop + ".." + _areaBottom +
                                 " winH=" + _winH + " offsetY=" + (int)Math.Round(_offsetY) +
                                 " animCY=" + (int)Math.Round(_tween.Y));
                }
            }
            return clamped;
        }

        private void SyncHotRectToView(int x, int y)
        {
            _hotScreen = new Native.RECT { Left = x, Top = y, Right = x + _winW, Bottom = y + _winH };
            _screenPillX = x + _pillX;
            _screenPillY = y + _pillY;
        }

        // ------------------------------------------------------------------
        // 几何过渡：时间参数化的单调缓动（见 PillTween），不是弹簧
        // ------------------------------------------------------------------
        private void SnapPillAnim(double cx, double cy)
        {
            bool was = _tween.Active;
            _tween.Snap(cx, cy);
            if (was) LogAnimEnd("snap");
        }

        /// <summary>
        /// 以当前实际位置为起点规划一次过渡。已在过渡中再次调用即“中途换目标”，
        /// 从当前位置重新规划，不会先跳回旧目标。返回 false 表示已直接落位。
        /// </summary>
        private bool StartPillAnim(double cx, double cy, long now)
        {
            bool was = _tween.Active;
            double fromX = _tween.X, fromY = _tween.Y;
            double dist = Math.Sqrt((cx - fromX) * (cx - fromX) + (cy - fromY) * (cy - fromY));
            if (!_tween.Start(cx, cy, now)) return false;

            if (!was)
            {
                _animStartMs = now;
                _animLastLogMs = 0;
                AppLog.Write("GEOANIM begin from=" + fromX.ToString("0.0") + "," + fromY.ToString("0.0") +
                             " to=" + cx.ToString("0.0") + "," + cy.ToString("0.0") +
                             " dist=" + dist.ToString("0.0") + " dur=" + _tween.DurationMs + "ms ease=smootherstep");
                // 动画本身是交互反馈，不允许被省电节流降帧
                EcoQos.NotifyInteraction();
            }
            else
            {
                AppLog.Write("GEOANIM retarget from=" + fromX.ToString("0.0") + "," + fromY.ToString("0.0") +
                             " to=" + cx.ToString("0.0") + "," + cy.ToString("0.0") +
                             " dist=" + dist.ToString("0.0") + " dur=" + _tween.DurationMs + "ms");
            }
            ArmAnimTimer();
            return true;
        }

        private void ArmAnimTimer()
        {
            if (_timer.Interval.TotalMilliseconds > 16)
                _timer.Interval = TimeSpan.FromMilliseconds(16);
        }

        private void StepPillAnim(double dt, long now)
        {
            if (!_tween.Active) return;
            _tween.Step(now);

            if (now - _animLastLogMs >= 40)
            {
                _animLastLogMs = now;
                AppLog.Write("GEOANIM t=" + (now - _animStartMs) + "ms x=" + _tween.X.ToString("0.0") +
                             " y=" + _tween.Y.ToString("0.0") + " dur=" + _tween.DurationMs);
            }

            if (!_tween.Active) LogAnimEnd("done");
        }

        private void LogAnimEnd(string why)
        {
            AppLog.Write("GEOANIM end why=" + why +
                         " x=" + _tween.X.ToString("0.0") + " y=" + _tween.Y.ToString("0.0") +
                         " frames=" + _tween.Frames +
                         " dur=" + (Environment.TickCount64 - _animStartMs) + "ms");
        }

        private static bool IsPrimaryArea(RectInt32 outer)
        {
            try
            {
                RectInt32 p = DisplayArea.Primary.OuterBounds;
                return outer.X == p.X && outer.Y == p.Y &&
                       outer.Width == p.Width && outer.Height == p.Height;
            }
            catch
            {
                return true;
            }
        }

        // ------------------------------------------------------------------
        // 显示
        // ------------------------------------------------------------------
        public bool ShowWhenSized()
        {
            if (_shown) return true;
            if (Environment.TickCount64 < _showNotBeforeMs) return false;
            RecomputeGeometry("show");
            if (_winW <= 0 || _winH <= 0 || _visualHwnd == IntPtr.Zero) return false;

            if (_fullscreenHidden)
            {
                _shown = true;
                AppLog.Write("APPEARANCE layered show skipped reason=fullscreen_hide rect=" + RectText());
                return true;
            }

            Render();
            Native.ShowWindow(_visualHwnd, Native.SW_SHOWNOACTIVATE);
            Native.ShowWindow(_inputHwnd, Native.SW_SHOWNOACTIVATE);
            int showX = ViewX;
            int showY = ClampFrameY(ViewY + (int)Math.Round(_offsetY));
            Native.SetWindowPos(_visualHwnd, Native.HWND_TOPMOST, showX, showY, _winW, _winH,
                Native.SWP_NOACTIVATE);
            Native.SetWindowPos(_inputHwnd, Native.HWND_TOPMOST, showX, showY, _winW, _winH,
                Native.SWP_NOACTIVATE);
            SyncHotRectToView(showX, showY);
            _shown = true;
            _lastTopmostMs = Environment.TickCount64;
            AppLog.Write("APPEARANCE layered show visual=0x" + _visualHwnd.ToInt64().ToString("X") +
                         " input=0x" + _inputHwnd.ToInt64().ToString("X") +
                         " rect=" + RectText() + " alpha=" + (int)Math.Round(_alphaCurrent * 255) +
                         " darkMix=" + _darkMix.ToString("0.00") +
                         " outside_alpha=0");
            AppLog.Write("MILESTONE layered_visible version=" + AppInfo.DisplayVersion + " outside_alpha=0 rect=" + RectText() +
                         " pill=" + _pillX + "," + _pillY + "," + _pillW + "," + _pillH +
                         " alpha=" + (int)Math.Round(_alphaCurrent * 255));
            return true;
        }

        public void ForceShow()
        {
            _showNotBeforeMs = 0;
            ShowWhenSized();
        }

        public void SetFullscreen(bool active)
        {
            SetFullscreen(active ? _cfg.FullscreenMode : "normal");
        }

        public void SetFullscreen(string mode)
        {
            if (string.IsNullOrEmpty(mode)) mode = "normal";
            _fullscreenMode = mode;
            if (mode == "hide")
            {
                _fullscreenHidden = true;
                Native.ShowWindow(_visualHwnd, SW_HIDE);
                Native.ShowWindow(_inputHwnd, SW_HIDE);
                AppLog.Write("FULLSCREEN mode=hide windows_hidden=1");
            }
            else
            {
                if (_fullscreenHidden)
                {
                    _fullscreenHidden = false;
                    if (_shown)
                    {
                        // 隐藏期间分辨率/DPI 可能已经被全屏程序改过，恢复显示前必须按当前几何重算一次，
                        // 否则会先用旧 rect 显形，等下一个 150ms 轮询再跳过去——看起来就是一次跳动。
                        RecomputeGeometry("fullscreen_restore");
                        Native.ShowWindow(_visualHwnd, Native.SW_SHOWNOACTIVATE);
                        Native.ShowWindow(_inputHwnd, Native.SW_SHOWNOACTIVATE);
                    }
                    AppLog.Write("FULLSCREEN mode=" + mode + " windows_hidden=0 rect=" + RectText());
                }
                RecomputeAlphaTarget();
            }
        }

        public void SetPowerSaver(bool on)
        {
            if (_powerSaver == on) return;
            _powerSaver = on;
            _timer.Interval = TimeSpan.FromMilliseconds(on ? 100 : 40);
            AppLog.Write("POWER saver=" + on + " tick_ms=" + (on ? 100 : 40));
        }

        // ------------------------------------------------------------------
        // 视觉
        // ------------------------------------------------------------------
        public void SetVisual(GestureVisual visual, double progress)
        {
            if (_fullscreenHidden) return;
            double target = AlphaForVisual(visual);
            if (visual == GestureVisual.Pressed)
            {
                AnimateAlpha(target, 40);
            }
            else
            {
                AnimateAlpha(target, 160);
            }
            if (visual != GestureVisual.Idle) NoteActivity();
            _renderDirty = true;
        }

        private double AlphaForVisual(GestureVisual visual)
        {
            switch (visual)
            {
                case GestureVisual.Pressed: return 1.0;
                case GestureVisual.Vertical:
                case GestureVisual.Horizontal:
                case GestureVisual.Hover: return Clamp01(_cfg.ActiveAlpha / 255.0);
                default: return Clamp01(_cfg.IdleAlpha / 255.0);
            }
        }

        private void RecomputeAlphaTarget()
        {
            if (_fullscreenHidden) return;
            if (_fullscreenMode == "hide") return;
            if (_fullscreenMode == "dim")
            {
                AnimateAlpha(Clamp01(_cfg.DimAlpha / 255.0), 160);
                return;
            }
            if (_idleFaded) { AnimateAlpha(0, 160); return; }
            AnimateAlpha(AlphaForVisual(GestureVisual.Idle), 160);
        }

        private void AnimateAlpha(double target, int ms)
        {
            target = Clamp01(target);
            if (Math.Abs(target - _alphaTarget) < 0.0005 && _alphaFadeMs == ms) return;
            _alphaFrom = _alphaCurrent;
            _alphaTarget = target;
            _alphaStartMs = Environment.TickCount64;
            _alphaFadeMs = ms;
            EnsureFastTick();
            _renderDirty = true;
        }

        private void AnimateColor(double target, int ms)
        {
            target = Clamp01(target);
            if (Math.Abs(target - _darkTarget) < 0.0005) return;
            _darkFrom = _darkMix;
            _darkTarget = target;
            _darkStartMs = Environment.TickCount64;
            _darkFadeMs = Math.Max(0, ms);
            EnsureFastTick();
            _renderDirty = true;
        }

        private bool _renderDirty = true;

        private void EnsureFastTick()
        {
            int want = _powerSaver ? 66 : 16;
            if (_timer.Interval.TotalMilliseconds > want)
                _timer.Interval = TimeSpan.FromMilliseconds(want);
        }

        private void Tick()
        {
            try { TickCore(); }
            catch (Exception ex) { AppLog.Write("LAYER tick_exception " + ex); }
        }

        private void TickCore()
        {
            long now = Environment.TickCount64;
            double dt = _lastTickMs == 0
                ? 1.0 / 60.0
                : Math.Clamp((now - _lastTickMs) / 1000.0, 0.004, 0.033);
            _lastTickMs = now;

            // 稳定判定的收尾：几何只在任务栏 key 变化时重算，如果最后一次重算停在过渡帧上，
            // 后面没有新事件就永远不会再检查。这里在 tick 里补一次，等满 300ms 再确认同一份几何。
            if (_pendingGeoSig.Length > 0 && now - _pendingGeoMs >= GeoStableMs)
            {
                RecomputeGeometry("recheck");
            }

            // 滚轮/右键临时让路的恢复：到点按当前状态恢复完整热区
            if (_regionRestoreAtMs != 0 && now >= _regionRestoreAtMs)
            {
                _regionRestoreAtMs = 0;
                // 还按着键时别清穿透标记，否则抬起会漏掉这次穿透；
                // 抬起路径会重新排一次到点恢复，届时再清。
                if (!_llBtnDown) _llPassThroughClick = false;
                RecomputeInputRegion("restore");
            }

            // 兜底：长时间没有真实鼠标事件时按光标位置同步一次区域（现在会恢复成完整热区）。
            if (_inputRegionMode > 0 && !_llBtnDown && now - _lastRealMouseMs > 1200)
            {
                SyncRegionToCursor("idle");
            }

            if (!_fullscreenHidden && _shown)
            {
                // 拖动兜底：指针捕获丢失时 DragEnd 不会来，偏移量会一直挂着，
                // 表现就是“条停在半空/屏幕外不动”。1.5 秒没新拖动事件就按松开处理。
                if (_dragActive && now - _lastDragMs > 1500)
                {
                    _dragActive = false;
                    AppLog.Write("DRAG auto_release offset=" + _offsetY.ToString("0.0") +
                                 " rect=" + RectText() + " reason=no_pointer_events");
                }

                // 动画插值
                if (_alphaFadeMs > 0 && Math.Abs(_alphaCurrent - _alphaTarget) > 0.0005)
                {
                    double t = Math.Min(1.0, (now - _alphaStartMs) / (double)_alphaFadeMs);
                    _alphaCurrent = _alphaFrom + (_alphaTarget - _alphaFrom) * EaseOut(t);
                    _renderDirty = true;
                    if (t >= 1.0) { _alphaCurrent = _alphaTarget; _alphaFadeMs = 0; }
                }
                else if (_alphaFadeMs == 0)
                {
                    _alphaCurrent = _alphaTarget;
                }

                if (_darkFadeMs > 0 && Math.Abs(_darkMix - _darkTarget) > 0.0005)
                {
                    double t = Math.Min(1.0, (now - _darkStartMs) / (double)Math.Max(1, _darkFadeMs));
                    _darkMix = _darkFrom + (_darkTarget - _darkFrom) * EaseOut(t);
                    _renderDirty = true;
                    if (t >= 1.0) { _darkMix = _darkTarget; _darkFadeMs = 0; }
                }
                else if (_darkFadeMs == 0)
                {
                    _darkMix = _darkTarget;
                }

                if (_dragActive)
                {
                    ApplyWindowFrame(true);
                }
                else
                {
                    bool moved = false;
                    if (_tween.Active)
                    {
                        // 时间参数化的单调缓动：掉帧只跳过采样点，不会过冲、不会回弹
                        StepPillAnim(dt, now);
                        moved = true;
                    }
                    if (Math.Abs(_offsetY) > 0.1 || Math.Abs(_offsetV) > 1)
                    {
                        SpringOffset(dt);
                        moved = true;
                    }
                    if (moved) ApplyWindowFrame(true);
                }

                if (_renderDirty)
                {
                    _renderDirty = false;
                    Render();
                }

                // 视觉层偶尔会被别的 topmost 窗口压下去，低频重申
                if (now - _lastTopmostMs > 1000)
                {
                    _lastTopmostMs = now;
                    Native.SetWindowPos(_visualHwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                    Native.SetWindowPos(_inputHwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                }
            }

            // 全屏隐藏/未显示时不做几何过渡，直接落位，免得隐藏期间还在 60fps 空转
            if (_tween.Active && (_fullscreenHidden || !_shown))
                SnapPillAnim(_winX + _pillX + _pillW / 2.0, _winY + _pillY + _pillH);

            if (_pointerActive) CheckLongPress(now);
            _engine.Tick(now);
            PollStartMenu(now);
            CheckIdleFade(now);
            SampleAdaptive(now);

            bool animating = Math.Abs(_alphaCurrent - _alphaTarget) > 0.0005 ||
                             Math.Abs(_darkMix - _darkTarget) > 0.0005;
            if (!animating && !_tween.Active && !_dragActive && Math.Abs(_offsetY) < 0.1 && Math.Abs(_offsetV) < 1)
            {
                int idleInterval = _powerSaver ? 100 : 40;
                if (_timer.Interval.TotalMilliseconds < idleInterval)
                    _timer.Interval = TimeSpan.FromMilliseconds(idleInterval);
            }
        }

        private static double EaseOut(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return 1 - Math.Pow(1 - t, 3);
        }

        private void NoteActivity()
        {
            _lastInteractionMs = Environment.TickCount64;
            if (_idleFaded)
            {
                _idleFaded = false;
                RecomputeAlphaTarget();
            }
        }

        private void CheckIdleFade(long now)
        {
            if (_cfg.VisibilityPolicy != "idle_fade") return;
            if (_pointerActive || _idleFaded) return;
            long idleMs = Math.Max(1000, _cfg.IdleFadeSeconds * 1000);
            if (now - _lastInteractionMs < idleMs) return;
            _idleFaded = true;
            AppLog.Write("APPEARANCE idle_fade after_ms=" + idleMs);
            AnimateAlpha(0, 160);
        }

        public void ConfirmPulse()
        {
            if (_fullscreenHidden) return;
            AnimateAlpha(1.0, 60);
            _queue.TryEnqueue(async () =>
            {
                await Task.Delay(180);
                AnimateAlpha(AlphaForVisual(GestureVisual.Idle), 160);
            });
        }

        // ------------------------------------------------------------------
        // 自适应取色
        // ------------------------------------------------------------------
        private void SampleAdaptive(long now)
        {
            if (!_cfg.Adaptive) return;
            if (_fullscreenMode == "hide" || _fullscreenHidden) return;
            if (_idleFaded || _pointerActive) return;
            if (now - _lastAdaptiveMs < Math.Max(100, _cfg.AdaptiveIntervalMs)) return;
            _lastAdaptiveMs = now;

            if (_pillW <= 0 || _pillH <= 0) return;
            int stripPx = Math.Max(_pillH, Native.DipToPx(12, (uint)_dpi));
            int sy = _screenPillY - stripPx;
            RectInt32 outer = _area.OuterBounds;
            if (sy < outer.Y) { stripPx -= outer.Y - sy; sy = outer.Y; }
            if (stripPx <= 0) return;

            double lum = CaptureLuminance(_screenPillX, sy, _pillW, stripPx);
            if (lum < 0) return;

            bool wantDark = _pillDark;
            if (lum >= _cfg.AdaptiveDarkLum) wantDark = true;
            else if (lum <= _cfg.AdaptiveLightLum) wantDark = false;

            if (!_adaptiveLoggedOnce)
            {
                _adaptiveLoggedOnce = true;
                AppLog.Write("ADAPT first lum=" + lum.ToString("0.0") + " dark=" + wantDark +
                             " hysteresis=" + _cfg.AdaptiveLightLum + ".." + _cfg.AdaptiveDarkLum +
                             " sample=" + _screenPillX + "," + sy + "," + _pillW + "," + stripPx);
            }
            if (wantDark != _pillDark)
            {
                _pillDark = wantDark;
                AppLog.Write("ADAPT switch lum=" + lum.ToString("0.0") + " dark=" + wantDark +
                             " hysteresis=" + _cfg.AdaptiveLightLum + ".." + _cfg.AdaptiveDarkLum +
                             " sample=" + _screenPillX + "," + sy + "," + _pillW + "," + stripPx);
                AnimateColor(wantDark ? 1 : 0, _cfg.AdaptiveFadeMs);
            }
            else if (Math.Abs(_darkTarget - (wantDark ? 1 : 0)) > 0.001)
            {
                AnimateColor(wantDark ? 1 : 0, _cfg.AdaptiveFadeMs);
            }
        }

        private double CaptureLuminance(int x, int y, int w, int h)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return -1;
            IntPtr memDc = CreateCompatibleDC(screenDc);
            var bmi = new BITMAPINFOHEADER
            {
                biSize = 40,
                biWidth = w,
                biHeight = -h,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };
            IntPtr bits = IntPtr.Zero;
            IntPtr dib = CreateDIBSection(screenDc, ref bmi, 0, out bits, IntPtr.Zero, 0);
            double result = -1;
            if (dib != IntPtr.Zero && bits != IntPtr.Zero)
            {
                IntPtr old = SelectObject(memDc, dib);
                if (BitBlt(memDc, 0, 0, w, h, screenDc, x, y, SRCCOPY))
                {
                    int bytes = w * h * 4;
                    if (_lumBuf == null || _lumBuf.Length != bytes) _lumBuf = new byte[bytes];
                    Marshal.Copy(bits, _lumBuf, 0, bytes);
                    double sum = 0;
                    int n = 0;
                    for (int py = 0; py < h; py += 2)
                    {
                        for (int px = 0; px < w; px += 4)
                        {
                            int i = (py * w + px) * 4;
                            double b = _lumBuf[i], g = _lumBuf[i + 1], rr = _lumBuf[i + 2];
                            sum += 0.114 * b + 0.587 * g + 0.299 * rr;
                            n++;
                        }
                    }
                    if (n > 0) result = sum / n;
                }
                SelectObject(memDc, old);
                DeleteObject(dib);
            }
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
            return result;
        }

        // ------------------------------------------------------------------
        // 渲染
        // ------------------------------------------------------------------
        private void ResizeSurface()
        {
            ReleaseSurface();
            _screenDc = GetDC(IntPtr.Zero);
            _memDc = CreateCompatibleDC(_screenDc);
            var bmi = new BITMAPINFOHEADER
            {
                biSize = 40,
                biWidth = _winW,
                biHeight = -_winH,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };
            _dib = CreateDIBSection(_screenDc, ref bmi, 0, out _bits, IntPtr.Zero, 0);
            if (_dib != IntPtr.Zero)
                _oldBitmap = SelectObject(_memDc, _dib);
            _pixels = new byte[Math.Max(4, _winW * _winH * 4)];
            _mask = new byte[Math.Max(1, _winW * _winH)];
            BuildMask();
            AppLog.Write("RENDER surface w=" + _winW + " h=" + _winH +
                         " dib=0x" + _dib.ToInt64().ToString("X") + " err=" + Marshal.GetLastWin32Error());
        }

        private void ReleaseSurface()
        {
            if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
                SelectObject(_memDc, _oldBitmap);
            if (_dib != IntPtr.Zero) DeleteObject(_dib);
            if (_memDc != IntPtr.Zero) DeleteDC(_memDc);
            if (_screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, _screenDc);
            _oldBitmap = IntPtr.Zero; _dib = IntPtr.Zero; _memDc = IntPtr.Zero; _screenDc = IntPtr.Zero;
            _bits = IntPtr.Zero;
        }

        /// <summary>
        /// 8x8 超采样生成胶囊覆盖度。胶囊 = 两端半圆的圆角矩形，半径 = 高度/2。
        /// 边缘像素得到 0..255 的中间覆盖度，上屏后就是真正的抗锯齿过渡，而不是硬台阶。
        /// </summary>
        private void BuildMask()
        {
            Array.Clear(_mask, 0, _mask.Length);
            double r = _pillH / 2.0;
            if (r <= 0) return;
            double cx0 = _pillX + r;
            double cx1 = _pillX + _pillW - r;
            double cy = _pillY + r;
            const int SS = 8;
            for (int y = _pillY; y < _pillY + _pillH; y++)
            {
                if (y < 0 || y >= _winH) continue;
                for (int x = _pillX; x < _pillX + _pillW; x++)
                {
                    if (x < 0 || x >= _winW) continue;
                    int inside = 0;
                    for (int sy = 0; sy < SS; sy++)
                    {
                        double py = y + (sy + 0.5) / SS;
                        double dy = py - cy;
                        for (int sx = 0; sx < SS; sx++)
                        {
                            double px = x + (sx + 0.5) / SS;
                            double dx = 0;
                            if (px < cx0) dx = cx0 - px;
                            else if (px > cx1) dx = px - cx1;
                            if (dx * dx + dy * dy <= r * r) inside++;
                        }
                    }
                    _mask[y * _winW + x] = (byte)(inside * 255 / (SS * SS));
                }
            }
        }

        private void Render()
        {
            if (_dib == IntPtr.Zero || _bits == IntPtr.Zero || _pixels == null || _mask == null) return;
            if (_winW <= 0 || _winH <= 0) return;

            int a255 = (int)Math.Round(Clamp01(_alphaCurrent) * 255);
            if (a255 < 0) a255 = 0; if (a255 > 255) a255 = 255;
            int cr = (int)Math.Round(255 + (28 - 255) * _darkMix);
            int cg = (int)Math.Round(255 + (28 - 255) * _darkMix);
            int cb = (int)Math.Round(255 + (30 - 255) * _darkMix);

            // 胶囊外的 alpha 必须严格为 0：这里只写 mask>0 的像素，其余字节保持 0。
            int total = _winW * _winH;
            for (int i = 0; i < total; i++)
            {
                byte m = _mask[i];
                int o = i * 4;
                if (m == 0)
                {
                    _pixels[o] = 0; _pixels[o + 1] = 0; _pixels[o + 2] = 0; _pixels[o + 3] = 0;
                    continue;
                }
                int a = (m * a255 + 127) / 255;
                _pixels[o] = (byte)((cb * a + 127) / 255);
                _pixels[o + 1] = (byte)((cg * a + 127) / 255);
                _pixels[o + 2] = (byte)((cr * a + 127) / 255);
                _pixels[o + 3] = (byte)a;
            }

            Marshal.Copy(_pixels, 0, _bits, _pixels.Length);
            var dst = new Native.POINT { X = ViewX, Y = ClampFrameY(ViewY + (int)Math.Round(_offsetY)) };
            var size = new SIZE { cx = _winW, cy = _winH };
            var src = new Native.POINT { X = 0, Y = 0 };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AC_SRC_ALPHA
            };
            bool ok = UpdateLayeredWindow(_visualHwnd, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, ULW_ALPHA);
            if (!ok)
                AppLog.Write("RENDER UpdateLayeredWindow failed err=" + Marshal.GetLastWin32Error());
        }

        // ------------------------------------------------------------------
        // 拖动
        // ------------------------------------------------------------------
        public void DragFollow(double dyDip)
        {
            if (_fullscreenMode == "hide" || _fullscreenHidden) return;
            EcoQos.NotifyInteraction();
            if (!_dragActive)
            {
                _dragActive = true;
                _offsetY = 0;
                _offsetV = 0;
                AppLog.Write("DRAG begin base=" + _dockBaseY + " rect=" + RectText());
            }
            _lastDragMs = Environment.TickCount64;
            _offsetY = RubberOffset(dyDip * _dpi / 96.0);
            _offsetV = 0;
            ApplyWindowFrame(true);
        }

        public void DragEnd(double velocityDipPerSec)
        {
            if (!_dragActive) return;
            _dragActive = false;
            double vPx = velocityDipPerSec * _dpi / 96.0;
            if (vPx > 4000) vPx = 4000;
            if (vPx < -4000) vPx = -4000;
            _offsetV = vPx;
            AppLog.Write("DRAG release offset=" + _offsetY.ToString("0.0") +
                         " v=" + vPx.ToString("0") + "px/s rect=" + RectText());
        }

        private double RubberOffset(double dyPx)
        {
            if (dyPx <= 0)
            {
                double limit = 60;
                double t = -dyPx / limit;
                return -limit * (1 - 1 / (1 + t));
            }
            return Math.Min(90.0, dyPx * 0.35);
        }

        private void SpringOffset(double dt)
        {
            if (dt <= 0) return;
            double omega = 18.0;
            double a = -omega * omega * _offsetY - 2.0 * 0.85 * omega * _offsetV;
            _offsetV += a * dt;
            _offsetY += _offsetV * dt;
            if (Math.Abs(_offsetY) < 0.1 && Math.Abs(_offsetV) < 1)
            {
                _offsetY = 0;
                _offsetV = 0;
            }
        }

        private void ApplyDeferredDock()
        {
            RecomputeGeometry("deferred_dock");
            ApplyWindowFrame(true);
        }

        /// <summary>
        /// 应急/自愈：清掉所有相对偏移，按当前任务栏几何绝对定位一次并直接落位（不走弹簧）。
        /// Ctrl+Alt+D 触发；坐标口径不对时这是一键止血。
        /// </summary>
        public void RedockNow(string via)
        {
            _offsetY = 0;
            _offsetV = 0;
            _dragActive = false;
            bool changed = RecomputeGeometry("redock:" + via);
            SnapPillAnim(_winX + _pillX + _pillW / 2.0, _winY + _pillY + _pillH);
            ApplyWindowFrame(true);
            AppLog.Write("REDOCK via=" + via + " changed=" + changed + " rect=" + RectText() +
                         " area=" + _areaTop + ".." + _areaBottom + " dpi=" + _dpi);
        }

        // ------------------------------------------------------------------
        // 动作
        // ------------------------------------------------------------------
        public bool BeginContinuous(string action, int dir)
        {
            bool ok = _executor.WheelBegin(dir);
            AppLog.Write("HOST continuous_begin action=" + action + " dir=" + dir + " ok=" + ok);
            if (ok) SetVisual(GestureVisual.Horizontal, 1);
            return ok;
        }

        public void ContinuousStep(int dir)
        {
            _executor.WheelStep(dir);
        }

        public void EndContinuous(bool cancel)
        {
            AppLog.Write("HOST continuous_end cancel=" + cancel);
            _executor.WheelEnd(cancel);
        }

        public void GestureAction(string action, string reason)
        {
            AppLog.Write("HOST action=" + action + " reason=" + reason);
            if (action == ActionCatalog.Settings)
            {
                OpenSettings("gesture_" + reason);
                return;
            }
            _executor.Execute(action);

            // 注入按键后立刻看 Win 键是否残留“逻辑按下”状态：
            // 若 lwin 高位还是 1，说明按下的键没抬起来，后续点击会被当成 Win+Click。
            if (action != null && action.StartsWith(ActionCatalog.KeysPrefix, StringComparison.Ordinal))
            {
                AppLog.Write("ACTION keystate " + action +
                             " lwin=0x" + ((ushort)Native.GetAsyncKeyState(0x5B)).ToString("X4") +
                             " rwin=0x" + ((ushort)Native.GetAsyncKeyState(0x5C)).ToString("X4"));
            }

            // 动作后立刻取证：谁在前台、捕获是否已经释放、输入区域是什么。
            // 打开开始菜单后点空白不能关闭这类问题，全看这三项。
            AppLog.Write("ACTION after name=" + action +
                         " fg=" + Native.DescribeWindowP(Native.GetForegroundWindow()) +
                         " pointer_active=" + _pointerActive +
                         " capture=0x" + Native.GetCapture().ToInt64().ToString("X") +
                         " capture_self=" + (Native.GetCapture() == _inputHwnd) +
                         " region=" + _inputRegionMode);

            // 动作本身就是“打开开始菜单”时，不能再 500ms 后按 ESC 去关它，
            // 否则会把用户刚打开的开始菜单自己关掉。同时整块让路，直到菜单真的消失。
            if (OpensStartMenu(action)) BeginStartMenuYield(action);
            if (_cfg.StartMenuGuard && !OpensStartMenu(action)) ScheduleStartMenuCheck(action);
        }

        /// <summary>keys:win / keys:lwin / keys:rwin 这种只发一个 Win 键的动作会打开开始菜单。</summary>
        private static bool OpensStartMenu(string action)
        {
            if (action == null || !action.StartsWith(ActionCatalog.KeysPrefix, StringComparison.Ordinal))
                return false;
            ushort[] vk = ActionCatalog.ParseCombo(action.Substring(ActionCatalog.KeysPrefix.Length));
            return vk != null && vk.Length == 1 && (vk[0] == 0x5B || vk[0] == 0x5C);
        }

        private void ScheduleStartMenuCheck(string action)
        {
            Task.Run(async () =>
            {
                await Task.Delay(500);
                _queue.TryEnqueue(() =>
                {
                    IntPtr sm = FindStartMenuWindow();
                    if (sm != IntPtr.Zero)
                    {
                        AppLog.Write("CONFLICT start_menu_suppressed action=" + action + " " + Native.DescribeWindow(sm));
                        bool ok = Native.SendKeys(new ushort[] { 0x1B });
                        AppLog.Write("CONFLICT esc_sent=" + ok + " action=" + action);
                    }
                    else
                    {
                        AppLog.Write("CONFLICT none action=" + action + " elapsed_ms=500");
                    }
                });
            });
        }

        private static IntPtr FindStartMenuWindow()
        {
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h)) return true;
                uint pid = 0;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == 0) return true;
                try
                {
                    string name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
                    if (string.Equals(name, "StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase))
                    {
                        found = h;
                        return false;
                    }
                }
                catch { }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public void ReplayEvent(PointerRecorder.RecEvent e)
        {
            if (e == null) return;
            switch (e.Kind)
            {
                case "DOWN":
                    BeginPointer(0xFE, "REPLAY", (int)Math.Round(e.Xpx * _dpi / 96.0), (int)Math.Round(e.Ypx * _dpi / 96.0), false);
                    break;
                case "MOVE":
                    MovePointer((int)Math.Round(e.Xpx * _dpi / 96.0), (int)Math.Round(e.Ypx * _dpi / 96.0));
                    break;
                case "UP":
                    EndPointer((int)Math.Round(e.Xpx * _dpi / 96.0), (int)Math.Round(e.Ypx * _dpi / 96.0), "replay");
                    break;
                case "CANCEL":
                    CancelPointer("replay");
                    break;
            }
        }

        private string RectText()
        {
            Native.RECT r;
            Native.GetWindowRect(_visualHwnd, out r);
            return r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom;
        }

        private static double Clamp01(double v)
        {
            if (v < 0) return 0;
            if (v > 1) return 1;
            return v;
        }
    }

    /// <summary>
    /// 小白条的一次真实几何快照（物理像素）。设置页用它按真实比例画热区预览，
    /// 而不是按配置值反推——配置值只是输入，最终尺寸还取决于 DPI、任务栏和工作区。
    /// </summary>
    public sealed class GeometrySnapshot
    {
        public int Dpi = 96;
        public int WindowWidth;
        public int WindowHeight;
        public int PillOffsetX;
        public int PillOffsetY;
        public int PillWidth;
        public int PillHeight;
        public int PadX;
        public int PadTop;
        public int Gap;
        public bool TaskbarUsable;
        public string BottomSource = "outer";
        public string Edge = "none";
    }
}
