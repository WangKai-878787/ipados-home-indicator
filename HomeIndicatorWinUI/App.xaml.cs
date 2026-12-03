using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace HomeIndicatorWinUI
{
    public partial class App : Application
    {
        private static Mutex _mutex;
        private Window _keepAlive;
        public static IntPtr KeepAliveHwnd = IntPtr.Zero;
        public static AppHost Host;

        public App()
        {
            StartupTrace.Mark("app ctor");
            InitializeComponent();
            UnhandledException += (s, e) =>
            {
                StartupTrace.Crash("Application.UnhandledException", e.Exception, false);
                AppLog.Write("UNHANDLED xaml " + e.Exception);
                // 兜底：UI 线程异常不再直接终止进程。进程一死，WinUI 已经创建的顶层窗口
                // 会以“半成品”形态留在桌面上（蓝底/白底空窗），这正是之前桌面堆窗口的来源之一。
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                StartupTrace.Crash("AppDomain.UnhandledException", e.ExceptionObject as Exception, e.IsTerminating);
                AppLog.Write("UNHANDLED domain " + e.ExceptionObject);
            };
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                StartupTrace.Crash("TaskScheduler.UnobservedTaskException", e.Exception, false);
                AppLog.Write("UNHANDLED task " + e.Exception);
            };
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            bool created = false;
            // Local\ = 当前登录会话内唯一，不按路径/安装位置区分：
            // MSI 安装目录、dist、bin\Release 三份 exe 也只能有一个实例。
            // 名字里带当前用户 SID：不同用户的实例互不干扰，也避开旧版不带 SID 的命名对象。
            string instanceName = @"Local\SurfaceXiaoBaiTiao.SingleInstance." + CurrentUserSid();
            _mutex = new Mutex(true, instanceName, out created);
            AppLog.Write("INSTANCE check created=" + created +
                         " mutex=" + instanceName +
                         " pid=" + Environment.ProcessId +
                         " exe=" + Environment.ProcessPath);
            StartupTrace.Mark("instance created=" + created);
            if (!created)
            {
                // 后来者不建窗口：把“打开设置面板”的请求广播给已有实例，然后自己退出。
                AppLog.Write("INSTANCE secondary => forward ShowSettings and exit pid=" + Environment.ProcessId);
                for (int i = 0; i < 3; i++)
                {
                    Native.PostMessage(Native.HWND_BROADCAST, Native.WM_SHOW_SETTINGS_REQUEST,
                                       IntPtr.Zero, IntPtr.Zero);
                    Thread.Sleep(120);
                }
                // 静默退出会让人以为“双击没反应”。手动启动时给一句可读提示；
                // 自启和重启代理是后台拉起，不打扰用户。
                if (!LaunchedByAutostart())
                    MessageBoxW(IntPtr.Zero,
                        "小白条已经在运行。已把“打开设置面板”的请求转给现有实例。",
                        AppInfo.FullName, 0x40);
                StartupTrace.Mark("exit secondary_instance");
                Environment.Exit(0);
                return;
            }
            GC.KeepAlive(_mutex);

            // 指示条完全由自建分层窗口承载，没有用户可见的 WinUI 顶层窗口。
            // WinUI 在没有存活的 Window 时会结束进程，因此保留一个 1x1、屏幕外、不进
            // Alt+Tab 的生命周期锚点：它不参与桌面绘制，也不接收任何输入。
            StartupTrace.Mark("keepalive create");
            _keepAlive = new Window { Title = "SurfaceXiaoBaiTiao.KeepAlive" };
            try { _keepAlive.AppWindow.IsShownInSwitchers = false; } catch { }
            try
            {
                _keepAlive.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-32000, -32000, 1, 1));
                _keepAlive.Activate();
            }
            catch (Exception ex) { AppLog.Write("KEEPALIVE activate failed " + ex.Message); }
            KeepAliveHwnd = WinRT.Interop.WindowNative.GetWindowHandle(_keepAlive);
            if (KeepAliveHwnd != IntPtr.Zero)
            {
                long ex = (long)Native.GetWindowLongPtr(KeepAliveHwnd, Native.GWL_EXSTYLE);
                Native.SetWindowLongPtr(KeepAliveHwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_TOOLWINDOW));
                Native.SetWindowPos(KeepAliveHwnd, IntPtr.Zero, -32000, -32000, 1, 1,
                    Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                Native.ShowWindow(KeepAliveHwnd, Native.SW_SHOWNOACTIVATE);
            }
            AppLog.Write("KEEPALIVE anchor hwnd=0x" + KeepAliveHwnd.ToInt64().ToString("X") +
                         " offscreen=1x1 visible=1 toolwindow=1");

            StartupTrace.Mark("host create");
            Host = new AppHost(DispatcherQueue.GetForCurrentThread());
            Host.Start();
        }

        /// <summary>当前用户 SID；取不到就退回固定串，不让单实例名解析影响启动。</summary>
        private static string CurrentUserSid()
        {
            try
            {
                using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
                    return id.User == null ? "unknown" : id.User.Value;
            }
            catch { return "unknown"; }
        }

        private static bool LaunchedByAutostart()
        {
            try { return Array.IndexOf(Environment.GetCommandLineArgs(), "--autostart") >= 0; }
            catch { return false; }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
    }
}
