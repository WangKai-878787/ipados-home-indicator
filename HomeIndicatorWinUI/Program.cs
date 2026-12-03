using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 自定义入口：同一个自包含 exe 既能启动 WinUI 主程序，也能以管理员身份充当提权助手。
    /// 这样做的好处是助手不需要单独打包一份 .NET 运行时。
    /// </summary>
    public static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // 安装期取证：MSI 的 CA 用 SYSTEM 拉起本 exe 时，先无条件写一行到
            // %ProgramData%\SurfaceXiaoBaiTiao\logs\ca-boot.log，回答“进程到底有没有起来”。
            // 放在墓碑检查之前，保证被墓碑挡下也能看到“确实启动过”。
            ElevationHelperTask.WriteBootTrace(args);

            // 冷启动诊断必须最先就位：墓碑、单实例、WinUI 引导、依赖加载任何一步失败，
            // 都要在 %LOCALAPPDATA% 留下痕迹，不能再出现“双击没反应、日志里也没有记录”。
            StartupTrace.Mark("main enter");
            StartupTrace.InstallGlobalHandlers();
            try
            {
                RunCore(args);
            }
            catch (Exception ex)
            {
                StartupTrace.Crash("Program.Main", ex, true);
                Environment.ExitCode = 1;
            }
        }

        private static void RunCore(string[] args)
        {
            StartupTrace.Mark("main core");
            // 卸载墓碑：卸载流程里被自启项、重启代理或误点快捷方式拉起的实例，
            // 一律直接退出。这条检查必须在任何窗口/日志/注册表写入之前。
            // 注意：命中时也要留一行日志，否则“卸载残留下双击没反应”永远查不到。
            if (UninstallGuard.IsUninstalling())
            {
                StartupTrace.Mark("exit uninstall_tombstone");
                return;
            }

            // 自启开关：安装时写入的 HKLM\Run 一直存在，登录时是否真的拉起由开关文件决定。
            // 关掉时静默退出——不建窗口、不动注册表、不留多余日志。
            if (Array.IndexOf(args, "--autostart") >= 0 && AutoStart.IsSuppressed())
            {
                StartupTrace.Mark("exit autostart_disabled");
                return;
            }

            // SYSTEM 常驻 broker：系统任务（主体 SYSTEM，Boot/Logon 触发）拉起它；
            // 它自己不碰窗口，只负责在每个交互会话里拉起会话内助手。
            if (Array.IndexOf(args, HelperBroker.BrokerArgument) >= 0)
            {
                Environment.ExitCode = HelperBroker.Run();
                return;
            }

            // 会话内助手：由 broker 用 SYSTEM 令牌（TokenSessionId 已改成目标会话）拉起。
            int hs = IndexOf(args, HelperBroker.SessionArgument);
            if (hs >= 0 && hs + 1 < args.Length)
            {
                int session;
                if (int.TryParse(args[hs + 1], out session))
                {
                    Environment.ExitCode = ElevatedHelper.RunSessionServer(session);
                    return;
                }
            }

            // 提权助手服务端：由安装期注册的登录任务以 Highest 拉起并常驻，只开命名管道，不初始化 WinUI。
            // 必须在任何 WinUI/窗口初始化之前处理。
            if (ElevatedHelper.IsServerInvocation(args))
            {
                Environment.ExitCode = ElevatedHelper.RunServer();
                return;
            }

            // 计划任务注册/清理：安装期 MSI 的 CA 调用（安装期已提权、卸载期亦然）。
            if (Array.IndexOf(args, "--register-helper-task") >= 0)
            {
                string resultFile = ArgValue(args, "--result-file");
                if (string.IsNullOrEmpty(resultFile))
                {
                    // 安装期 CA 路径：结果追加到 ca-register.out，安装日志里必须能查到成败和原因。
                    Environment.ExitCode = ElevationHelperTask.Register();
                    ElevationHelperTask.AppendCaOut(Environment.ExitCode);
                }
                else
                {
                    Environment.ExitCode = ElevationHelperTask.RegisterForUi(resultFile);
                }
                return;
            }
            if (Array.IndexOf(args, "--unregister-helper-task") >= 0)
            {
                Environment.ExitCode = ElevationHelperTask.Unregister();
                return;
            }

            // 提权链路自测：--elevate-selftest <hwnd>（十进制或 0x 十六进制）。
            // 只做一次“连助手 → 执行白名单 op → 打日志”，不建窗口，用于验证管道 ACL / 客户端校验是否打通。
            int es = IndexOf(args, "--elevate-selftest");
            if (es >= 0 && es + 1 < args.Length)
            {
                long raw = 0;
                string s = args[es + 1];
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    long.TryParse(s.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out raw);
                else
                    long.TryParse(s, out raw);
                ElevationBroker.Allowed = true;
                string selftestErr;
                bool selftestOk = ElevationBroker.TryRun("selftest", ElevatedHelper.OpMinimize,
                    new IntPtr(raw), 0, 0, out selftestErr);
                StartupTrace.Mark("elevate_selftest ok=" + selftestOk + " hwnd=0x" + raw.ToString("X") +
                                  " err=" + (selftestErr ?? ""));
                Environment.ExitCode = selftestOk ? 0 : 1;
                return;
            }

            // 假死自愈的纯逻辑自测：不创建窗口、不注入输入，写完结果文件即退出。
            int st = IndexOf(args, "--watchdog-selftest");
            if (st >= 0 && st + 1 < args.Length)
            {
                SurfaceXiaoBaiTiao.Watchdog.SelfTest(args[st + 1]);
                return;
            }

            // 假死进程拉起的重启代理：等旧进程真正退出后再启动自己。
            // 直接重启会被单实例互斥挡回去，所以必须等旧进程释放互斥体。
            int ra = IndexOf(args, "--restart-after");
            if (ra >= 0 && ra + 1 < args.Length)
            {
                int pid;
                if (int.TryParse(args[ra + 1], out pid)) WaitAndRestart(pid);
                return;
            }

            // 命中测试验证入口：--hittest x y（屏幕像素坐标）。
            // 不创建窗口、不注入输入，只问一次 Win32：这个点落到哪个窗口、WM_NCHITTEST 返回什么。
            int ht = IndexOf(args, "--hittest");
            if (ht >= 0 && ht + 2 < args.Length)
            {
                int hx, hy;
                if (int.TryParse(args[ht + 1], out hx) && int.TryParse(args[ht + 2], out hy))
                {
                    int dev = 0;
                    if (ht + 3 < args.Length)
                    {
                        string d = args[ht + 3];
                        if (string.Equals(d, "mouse", StringComparison.OrdinalIgnoreCase)) dev = Native.IMDT_MOUSE;
                        else if (string.Equals(d, "touch", StringComparison.OrdinalIgnoreCase)) dev = Native.IMDT_TOUCH;
                        else if (string.Equals(d, "pen", StringComparison.OrdinalIgnoreCase)) dev = Native.IMDT_PEN;
                    }
                    HitTest(hx, hy, dev);
                    return;
                }
            }

            // 阶段 0：实时打印小白条日志里的 HITTEST 行，用来确认触摸/鼠标/笔识别是否正确。
            int hp = IndexOf(args, "--hitprobe");
            if (hp >= 0)
            {
                int secs = 20;
                if (hp + 1 < args.Length) int.TryParse(args[hp + 1], out secs);
                HitProbe(Math.Max(5, Math.Min(180, secs)));
                return;
            }

            StartupTrace.Mark("winui start");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(p =>
            {
                StartupTrace.Mark("winui callback");
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                System.Threading.SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
            StartupTrace.Mark("winui returned");
        }

        private static int IndexOf(string[] args, string name)
        {
            if (args == null) return -1;
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static string ArgValue(string[] args, string name)
        {
            int i = IndexOf(args, name);
            if (i < 0 || i + 1 >= args.Length) return null;
            return args[i + 1];
        }

        /// <summary>
        /// --hittest x y [mouse|touch|pen]：打印屏幕点命中的窗口、类名、PID、扩展样式，以及 WM_NCHITTEST 的返回值。
        /// 带设备参数时，额外向运行中的输入窗口发探测消息，打印“如果已分流”会得到的结果（不改真实行为）。
        /// </summary>
        private static void HitTest(int x, int y, int device)
        {
            var pt = new Native.POINT(x, y);
            IntPtr hit = Native.WindowFromPoint(pt);
            var sb = new System.Text.StringBuilder(256);
            var sbRoot = new System.Text.StringBuilder(256);
            string head = "HITTEST at=" + x + "," + y;
            if (hit == IntPtr.Zero)
            {
                Console.WriteLine(head + " hwnd=<none> nchittest=0(HTNOWHERE)");
                return;
            }
            Native.GetClassName(hit, sb, sb.Capacity);
            uint pid;
            Native.GetWindowThreadProcessId(hit, out pid);
            long ex = (long)Native.GetWindowLongPtr(hit, -20);
            IntPtr root = Native.GetAncestor(hit, Native.GA_ROOT);
            if (root == IntPtr.Zero) root = hit;
            Native.GetClassName(root, sbRoot, sbRoot.Capacity);
            long exRoot = (long)Native.GetWindowLongPtr(root, -20);
            IntPtr lp = (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
            long hitR = (long)Native.SendMessageW(hit, Native.WM_NCHITTEST, IntPtr.Zero, lp);
            long rootR = hit == root ? hitR : (long)Native.SendMessageW(root, Native.WM_NCHITTEST, IntPtr.Zero, lp);
            Console.WriteLine(head +
                " hwnd=0x" + hit.ToString("X") +
                " class=" + sb +
                " pid=" + pid +
                " ex=0x" + ex.ToString("X") +
                " transparent=" + (((ex & Native.WS_EX_TRANSPARENT) != 0) ? 1 : 0) +
                " nchittest=" + hitR + "(" + HtName(hitR) + ")" +
                " root=0x" + root.ToString("X") +
                " rootClass=" + sbRoot +
                " rootEx=0x" + exRoot.ToString("X") +
                " rootTransparent=" + (((exRoot & Native.WS_EX_TRANSPARENT) != 0) ? 1 : 0) +
                " rootNchittest=" + rootR + "(" + HtName(rootR) + ")");
            if (device != 0)
            {
                string dn = device == Native.IMDT_MOUSE ? "MOUSE" :
                            device == Native.IMDT_TOUCH ? "TOUCH" :
                            device == Native.IMDT_PEN ? "PEN" : ("DEV_" + device);
                IntPtr input = Native.FindWindowW("SurfaceXiaoBaiTiao.LayeredInput", null);
                if (input == IntPtr.Zero)
                {
                    Console.WriteLine(head + " simDevice=" + dn + " sim=<输入窗口未运行>");
                }
                else
                {
                    long sim = (long)Native.SendMessageW(input, Native.WM_DEVICE_PROBE, (IntPtr)device, lp);
                    Console.WriteLine(head + " simDevice=" + dn + " sim=" + sim + "(" + HtName(sim) +
                                      ") input=0x" + input.ToString("X"));
                }
            }
            try
            {
                string path = LogStore.PathFor("hittest");
                System.IO.File.AppendAllText(path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + head +
                    " hwnd=0x" + hit.ToString("X") + " class=" + sb + " pid=" + pid +
                    " ex=0x" + ex.ToString("X") +
                    " transparent=" + (((ex & Native.WS_EX_TRANSPARENT) != 0) ? 1 : 0) +
                    " nchittest=" + hitR + "(" + HtName(hitR) + ")" +
                    " root=0x" + root.ToString("X") + " rootClass=" + sbRoot +
                    " rootNchittest=" + rootR + "(" + HtName(rootR) + ")" + Environment.NewLine);
            }
            catch { }
        }

        private static string HtName(long r)
        {
            if (r == 1) return "HTCLIENT";
            if (r == 0) return "HTNOWHERE";
            if (r == -1) return "HTTRANSPARENT";
            return r.ToString();
        }

        /// <summary>
        /// --hitprobe 秒数：实时打印小白条运行日志里的 HITTEST/DEVPROBE 行。
        /// 用于阶段 0 确认触摸、鼠标、笔分别被识别成什么设备。
        /// </summary>
        private static void HitProbe(int seconds)
        {
            string path = LogStore.PathFor("indicator");
            Console.WriteLine("HITPROBE 请在 " + seconds + " 秒内用鼠标 / 手指 / 笔分别划过小白条，观察下面输出的 dev=");
            Console.WriteLine("HITPROBE log=" + path);
            if (!System.IO.File.Exists(path))
            {
                Console.WriteLine("HITPROBE 日志不存在，先启动小白条再试");
                return;
            }
            long pos = new System.IO.FileInfo(path).Length;
            long end = Environment.TickCount64 + seconds * 1000L;
            while (Environment.TickCount64 < end)
            {
                System.Threading.Thread.Sleep(150);
                try
                {
                    using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Open,
                        System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                    {
                        if (fs.Length < pos) pos = 0; // 日志被截断或轮转
                        if (fs.Length == pos) continue;
                        fs.Seek(pos, System.IO.SeekOrigin.Begin);
                        var buf = new byte[fs.Length - pos];
                        int n = fs.Read(buf, 0, buf.Length);
                        pos += n;
                        string text = System.Text.Encoding.UTF8.GetString(buf, 0, n);
                        foreach (string raw in text.Split('\n'))
                        {
                            string line = raw.TrimEnd('\r');
                            if (line.Contains("HITTEST") || line.Contains("DEVPROBE"))
                                Console.WriteLine(line);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("HITPROBE error " + ex.Message);
                    break;
                }
            }
            Console.WriteLine("HITPROBE done");
        }

        /// <summary>等旧进程退出（最多 15 秒），再以 --restarted 启动自己一次。</summary>
        private static void WaitAndRestart(int pid)
        {
            try
            {
                using (var old = System.Diagnostics.Process.GetProcessById(pid))
                    old.WaitForExit(15000);
            }
            catch { }

            try
            {
                // 等待期间可能已经开始卸载：这时绝不能再拉起自己。
                if (UninstallGuard.IsUninstalling()) return;
                string exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return;
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = AppContext.BaseDirectory
                };
                psi.ArgumentList.Add("--restarted");
                System.Diagnostics.Process.Start(psi);
            }
            catch { }
        }
    }
}
