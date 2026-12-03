using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace HomeIndicatorWinUI
{
    public class ActionExecutor
    {
        private readonly uint _ownPid;

        // ---- 持续型 Alt+Tab（转盘）----
        // Alt 由我们按下并一直保持，Tab/Shift+Tab 每格发一次；松手抬 Alt 才算确认。
        // 这条路径和一次性 Execute() 完全分开，避免“越线即触发”把手势后半段吞掉。
        private bool _wheelActive;
        private long _wheelStartMs;
        private int _wheelSteps;
        private static bool _altHeldByUs;

        public bool WheelActive { get { return _wheelActive; } }

        static ActionExecutor()
        {
            // 最后一道兜底：进程异常退出时不能把 Alt 留在按下状态，否则全系统键盘输入异常。
            AppDomain.CurrentDomain.ProcessExit += delegate
            {
                if (!_altHeldByUs) return;
                try { Native.KeyUp(Native.VK_MENU); } catch { }
                _altHeldByUs = false;
            };
        }

        public ActionExecutor()
        {
            _ownPid = (uint)Environment.ProcessId;
        }

        public void Execute(string action)
        {
            IntPtr fg = Native.GetForegroundWindow();
            AppLog.Write("ACTION begin name=" + action + " fg=" + Native.DescribeWindow(fg));

            if (action != null && action.StartsWith("screenshot:", StringComparison.Ordinal))
            {
                ExecuteScreenshot(action);
                LogAfter(action, fg);
                return;
            }
            if (action != null && action.StartsWith(ActionCatalog.KeysPrefix, StringComparison.Ordinal))
            {
                ushort[] vks = ActionCatalog.ParseCombo(action.Substring(ActionCatalog.KeysPrefix.Length));
                if (vks == null)
                    AppLog.Write("ACTION keys invalid=" + action);
                else
                    AppLog.Write("ACTION send custom " + action + " vk=" + JoinVk(vks) +
                                 " result=" + Native.SendKeys(vks));
                LogAfter(action, fg);
                return;
            }

            switch (action)
            {
                case "desktop":
                    AppLog.Write("ACTION send win+d result=" + Native.SendKeys(new ushort[] { Native.VK_LWIN, Native.VK_D }));
                    break;
                case "taskview":
                    AppLog.Write("ACTION send win+tab result=" + Native.SendKeys(new ushort[] { Native.VK_LWIN, Native.VK_TAB }));
                    break;
                case "alt_tab_next":
                    AppLog.Write("ACTION send alt+tab result=" + Native.SendKeys(new ushort[] { Native.VK_MENU, Native.VK_TAB }));
                    break;
                case "alt_tab_prev":
                    AppLog.Write("ACTION send alt+shift+tab result=" + Native.SendKeys(new ushort[] { Native.VK_MENU, Native.VK_SHIFT, Native.VK_TAB }));
                    break;
                case "minimize":
                    if (fg == IntPtr.Zero)
                    {
                        AppLog.Write("ACTION minimize skipped reason=no_foreground");
                        break;
                    }
                    uint pid = 0;
                    Native.GetWindowThreadProcessId(fg, out pid);
                    string cls = GetClass(fg);
                    if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" ||
                        cls == "Shell_SecondaryTrayWnd" || cls == "XamlExplorerHostIslandWindow")
                    {
                        AppLog.Write("ACTION minimize skipped reason=shell_window class=" + cls);
                        break;
                    }
                    // ShowWindow 不保证设置 LastError，先清零再读，才能区分“被 UIPI 拒绝(5)”和“其他原因”。
                    Marshal.SetLastPInvokeError(0);
                    bool ok = Native.ShowWindow(fg, Native.SW_MINIMIZE);
                    int err = ok ? 0 : Marshal.GetLastWin32Error();
                    bool minimized = Native.IsIconic(fg);
                    string ownIl = Native.IntegrityLevelName(_ownPid);
                    string targetIl = Native.IntegrityLevelName(pid);
                    AppLog.Write("ACTION minimize ShowWindow result=" + ok + " err=" + err +
                                 " target_minimized=" + minimized +
                                 " own_il=" + ownIl + " target_il=" + targetIl +
                                 " target=" + Native.DescribeWindow(fg));

                    if (!ok || !minimized)
                    {
                        // UIPI：低完整性进程不能操作高完整性窗口。系统热键（Win+Tab/Win+D）不受这个限制，
                        // 但“最小化某个具体窗口”只能直接操作窗口，所以需要用户明确授权后走提权助手。
                        bool denied = err == 5 || targetIl.StartsWith("High") || targetIl.StartsWith("System");
                        AppLog.Write("ACTION minimize blocked_by_uipi=" + denied +
                                     " allow_elevation=" + ElevationBroker.Allowed);

                        if (denied && ElevationBroker.Allowed)
                        {
                            // 提权最长要等 UAC 十几秒。这里必须离开 UI 线程（WndProc），
                            // 否则白条、托盘、设置窗口会一起僵住，表现就是“点了没反应”。
                            IntPtr target = fg;
                            string targetDesc = Native.DescribeWindow(fg);
                            AppLog.Write("ELEVATE trigger reason=minimize target=" + targetDesc +
                                         " own_il=" + ownIl + " target_il=" + targetIl + " err=" + err);
                            System.Threading.Tasks.Task.Run(() =>
                            {
                                string elevErr;
                                bool elevatedOk = ElevationBroker.TryRun("minimize",
                                    ElevatedHelper.OpMinimize, target, 0, 0, out elevErr);
                                AppLog.Write("ACTION minimize via elevated helper ok=" + elevatedOk +
                                             " target_minimized=" + Native.IsIconic(target) +
                                             " target=" + targetDesc);
                                if (!elevatedOk) NotifyDenied("操作未生效：" + elevErr);
                            });
                        }
                        else if (denied)
                        {
                            AppLog.Write("ACTION minimize notify_user reason=uipi_and_elevation_off" +
                                         " allow_elevation=0 own_il=" + ownIl + " target_il=" + targetIl);
                            NotifyDenied("它可能以管理员身份运行，普通权限无法操作。可在设置 → 行为中开启“管理员助手”（首次使用会弹一次 UAC）。");
                        }
                    }
                    break;
                default:
                    AppLog.Write("ACTION unknown=" + action);
                    break;
            }

            LogAfter(action, fg);
        }

        /// <summary>
        /// 四种截屏实现都走真实按键，不自己抓屏：这样和用户直接按键的系统行为一致。
        /// PrtScn 的含义受 Windows“使用 PrtScn 键打开截图工具”开关影响，这里把探测结果写进日志，
        /// 避免事后看到“按了没反应”却不知道是设置问题还是实现问题。
        /// </summary>
        private void ExecuteScreenshot(string action)
        {
            switch (action)
            {
                case ActionCatalog.ShotPrtScn:
                    AppLog.Write("SCREENSHOT mode=prtscn system_behavior=" + ActionCatalog.PrtScnBehavior() +
                                 " note=" + ActionCatalog.PrtScnBehaviorText());
                    AppLog.Write("ACTION send prtscn result=" + Native.SendKeys(new ushort[] { 0x2C }));
                    break;
                case ActionCatalog.ShotAltPrtScn:
                    AppLog.Write("SCREENSHOT mode=alt_prtscn target=foreground");
                    AppLog.Write("ACTION send alt+prtscn result=" +
                                 Native.SendKeys(new ushort[] { Native.VK_MENU, 0x2C }));
                    break;
                case ActionCatalog.ShotWinPrtScn:
                    AppLog.Write("SCREENSHOT mode=win_prtscn saved_to=Pictures\\Screenshots");
                    AppLog.Write("ACTION send win+prtscn result=" +
                                 Native.SendKeys(new ushort[] { Native.VK_LWIN, 0x2C }));
                    break;
                case ActionCatalog.ShotWinShiftS:
                    AppLog.Write("SCREENSHOT mode=win_shift_s panel=snip_overlay");
                    AppLog.Write("ACTION send win+shift+s result=" +
                                 Native.SendKeys(new ushort[] { Native.VK_LWIN, Native.VK_SHIFT, 0x53 }));
                    break;
                default:
                    AppLog.Write("SCREENSHOT unknown=" + action);
                    break;
            }
        }

        /// <summary>
        /// 进入持续型 Alt+Tab：按下 Alt（保持），立即发第一格 Tab/Shift+Tab。
        /// 返回 false 表示没有进入（物理 Alt 已按下 / SendInput 失败），调用方不得再走一次性路径。
        /// </summary>
        public bool WheelBegin(int dir)
        {
            if (_wheelActive) return true;
            if (Native.IsKeyPhysicallyDown(Native.VK_MENU))
            {
                // 物理 Alt 已按住：此时再注入 Alt 的按下/抬起会破坏用户自己的键盘状态。
                // 直接放弃这次转盘，不改动任何按键，日志留证。
                AppLog.Write("WHEEL skip reason=physical_alt_down dir=" + dir);
                return false;
            }
            if (!Native.KeyDown(Native.VK_MENU))
            {
                AppLog.Write("WHEEL skip reason=alt_down_failed err=" + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                return false;
            }
            _altHeldByUs = true;
            _wheelActive = true;
            _wheelStartMs = Environment.TickCount64;
            _wheelSteps = 0;
            AppLog.Write("WHEEL begin dir=" + dir + " t_ms=" + _wheelStartMs + " alt=down");
            bool ok = WheelStep(dir);
            if (!ok)
            {
                // 第一格就失败：立刻把 Alt 抬起来，不留卡键
                WheelEnd(true);
                AppLog.Write("WHEEL aborted reason=first_step_failed");
                return false;
            }
            return true;
        }

        /// <summary>走一格：+1 = Tab（下一个），-1 = Shift+Tab（上一个）。每次调用实时发送。</summary>
        public bool WheelStep(int dir)
        {
            if (!_wheelActive) return false;
            long t0 = Environment.TickCount64;
            bool ok = dir >= 0
                ? Native.SendKeys(new ushort[] { Native.VK_TAB })
                : Native.SendKeys(new ushort[] { Native.VK_SHIFT, Native.VK_TAB });
            _wheelSteps += dir >= 0 ? 1 : -1;
            long t1 = Environment.TickCount64;
            AppLog.Write("WHEEL step n=" + _wheelSteps + " key=" + (dir >= 0 ? "TAB" : "SHIFT+TAB") +
                         " sent=" + ok + " t_ms=" + t1 + " dt_from_begin_ms=" + (t1 - _wheelStartMs) +
                         " send_ms=" + (t1 - t0));
            return ok;
        }

        /// <summary>
        /// 结束持续型 Alt+Tab。cancel=true 先发 Esc 退回原窗口，再抬 Alt；
        /// 否则直接抬 Alt（系统把当前选框作为确认）。
        /// </summary>
        public void WheelEnd(bool cancel)
        {
            if (!_wheelActive)
            {
                // 即使状态位已经丢了，只要 Alt 仍是我们按下的也必须抬起来
                if (_altHeldByUs)
                {
                    Native.KeyUp(Native.VK_MENU);
                    _altHeldByUs = false;
                    AppLog.Write("WHEEL end_recovery alt=up");
                }
                return;
            }
            long t0 = Environment.TickCount64;
            if (cancel)
            {
                AppLog.Write("WHEEL cancel send=ESC result=" + Native.SendKeys(new ushort[] { 0x1B }));
            }
            bool up = Native.KeyUp(Native.VK_MENU);
            _altHeldByUs = false;
            _wheelActive = false;
            long t1 = Environment.TickCount64;
            AppLog.Write("WHEEL end mode=" + (cancel ? "cancel" : "confirm") + " steps=" + _wheelSteps +
                         " alt_up=" + up + " t_ms=" + t1 + " duration_ms=" + (t1 - _wheelStartMs) +
                         " end_ms=" + (t1 - t0));
            _wheelSteps = 0;
        }

        /// <summary>未经手势收尾的强制释放（窗口关闭、应用退出、指针丢失）。</summary>
        public void WheelEmergencyRelease(string why)
        {
            if (!_wheelActive && !_altHeldByUs) return;
            AppLog.Write("WHEEL emergency_release reason=" + why);
            WheelEnd(true);
        }

        private static long _lastNotifyMs;

        /// <summary>UIPI 拒绝时给用户明确反馈；3 秒内只提示一次，避免连续手势刷屏。</summary>
        private static void NotifyDenied(string detail)
        {
            long now = Environment.TickCount64;
            if (now - _lastNotifyMs < 3000) return;
            _lastNotifyMs = now;
            AppLog.Write("ACTION notify_denied " + detail);
            TrayIcon.ShowBalloon("这个窗口需要管理员权限", detail);
        }

        private void LogAfter(string action, IntPtr fg)
        {
            IntPtr after = Native.GetForegroundWindow();
            AppLog.Write("ACTION after name=" + action + " fg=" + Native.DescribeWindow(after) +
                         " targetMinimized=" + (fg != IntPtr.Zero && Native.IsIconic(fg)));

            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(400);
                IntPtr later = Native.GetForegroundWindow();
                AppLog.Write("ACTION settle name=" + action + " fg=" + Native.DescribeWindow(later) +
                             " targetMinimized=" + (fg != IntPtr.Zero && Native.IsIconic(fg)));
            });
        }

        private static string JoinVk(ushort[] vks)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < vks.Length; i++)
            {
                if (i > 0) sb.Append('+');
                sb.Append("0x").Append(vks[i].ToString("X2"));
            }
            return sb.ToString();
        }

        private static string GetClass(IntPtr hWnd)
        {
            StringBuilder sb = new StringBuilder(256);
            Native.GetClassName(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }
    }
}
