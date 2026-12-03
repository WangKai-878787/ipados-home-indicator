using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 主程序侧的提权助手客户端（PowerToys 模型：一次授权、长期有效）。
    ///
    /// 运行期**不再使用 runas**，因此不会每次弹 UAC：
    ///   1) 直接连安装期注册的登录任务所启动的常驻助手（固定管道名）；
    ///   2) 连不上就 schtasks /Run 拉起该任务（自己的任务、Highest，普通用户可启动，不弹 UAC）；
    ///   3) 还是失败就记 ELEV unavailable，并把状态显示在设置页，指引点“重新注册管理员助手”修复
    ///      （注册是自动的，不需要重装程序）。
    ///
    /// 日志约定（排查“点了没反应”就看这几行）：
    ///   ELEVATE attempt reason=xxx          —— 发起了一次跨 IL 操作
    ///   ELEVATE connect/task_run ...        —— 连接或按需拉起任务的结果
    ///   ELEVATE FAIL reason=xxx stage=...   —— 哪一步失败、错误码是多少
    ///   ELEVATE ok reason=xxx               —— 助手执行成功
    ///   ELEV unavailable reason=xxx         —— 助手不可用（任务缺失/被策略禁用）
    /// </summary>
    public static class ElevationBroker
    {
        private static readonly object _lock = new object();
        private static NamedPipeClientStream _pipe;

        /// <summary>用户是否在设置里允许管理员助手。</summary>
        public static bool Allowed;

        /// <summary>最近一次“助手不可用”的原因；设置页直接显示这个值。</summary>
        public static string LastUnavailableReason { get; private set; }

        public static bool IsRunning
        {
            get { lock (_lock) return _pipe != null && _pipe.IsConnected; }
        }

        /// <summary>设置页用的一行状态。</summary>
        public static string StatusText
        {
            get
            {
                // 最先判断任务是否存在：任务缺失时用户看到的必须是“要修”，而不是含糊的“没反应”。
                if (!ElevationHelperTask.Exists())
                {
                    if (!TokenTools.IsElevated && !TokenTools.InAdminGroup)
                        return "助手未就绪：系统任务缺失，需要管理员用安装包“修复”一次；日常安装完成后不会出现这句。";
                    return "助手不可用：系统任务缺失。点下面的“重新注册管理员助手”即可（会弹一次管理员授权）。";
                }
                if (!Allowed) return "未开启（不会对管理员窗口生效）";
                if (IsRunning) return "已连接（常驻助手在运行）";
                if (!string.IsNullOrEmpty(LastUnavailableReason))
                    return "不可用：" + LastUnavailableReason;
                return "待连接（首次对管理员窗口操作时自动连接）";
            }
        }

        /// <summary>注册/修复之后让设置页立刻反映最新状态。</summary>
        public static void RefreshStatus()
        {
            LastUnavailableReason = null;
            ElevationHelperTask.Invalidate();
        }

        /// <summary>
        /// 执行白名单操作：1=最小化 2=还原 3=关闭 4=切到前台。
        /// reason 只用于日志，回答“到底是哪个动作触发的”。
        /// </summary>
        public static bool TryRun(string reason, int op, IntPtr hwnd, int x, int y, out string error)
        {
            error = null;
            if (!Allowed)
            {
                error = "未开启管理员助手";
                Log("ELEVATE FAIL reason=" + reason + " stage=gated err=not_allowed allow=0");
                return false;
            }

            Log("ELEVATE attempt reason=" + reason + " op=" + op +
                " target=0x" + hwnd.ToInt64().ToString("X") +
                " self_elevated=" + ElevationTask.IsElevated() +
                " helper_running=" + IsRunning);

            lock (_lock)
            {
                if (!EnsureConnected(reason, out error)) return false;
                try
                {
                    var buf = new byte[24];
                    Buffer.BlockCopy(BitConverter.GetBytes(op), 0, buf, 0, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(hwnd.ToInt64()), 0, buf, 4, 8);
                    Buffer.BlockCopy(BitConverter.GetBytes(x), 0, buf, 12, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(y), 0, buf, 16, 4);
                    _pipe.Write(buf, 0, buf.Length);
                    _pipe.Flush();

                    var reply = new byte[4];
                    int total = 0;
                    while (total < 4)
                    {
                        int n = _pipe.Read(reply, total, 4 - total);
                        if (n <= 0) throw new IOException("管道已关闭");
                        total += n;
                    }
                    int result = BitConverter.ToInt32(reply, 0);
                    if (result == 0)
                    {
                        LastUnavailableReason = null;
                        Log("ELEVATE ok reason=" + reason + " op=" + op +
                            " target=0x" + hwnd.ToInt64().ToString("X"));
                        return true;
                    }
                    error = "管理员助手执行失败 code=" + result;
                    Log("ELEVATE FAIL reason=" + reason + " stage=helper_exec op=" + op +
                        " target=0x" + hwnd.ToInt64().ToString("X") + " code=" + result);
                    return false;
                }
                catch (Exception ex)
                {
                    error = "管理员助手通信失败：" + ex.Message;
                    Log("ELEVATE FAIL reason=" + reason + " stage=pipe err=" +
                        ex.GetType().Name + " hr=0x" + ex.HResult.ToString("X8") + " msg=" + ex.Message);
                    CloseLocked();
                    return false;
                }
            }
        }

        private static bool EnsureConnected(string reason, out string error)
        {
            error = null;
            if (_pipe != null && _pipe.IsConnected) return true;
            CloseLocked();

            string pipeName = ElevatedHelper.BuildPipeName();

            // 管道按“当前登录用户的 SID”命名：提权助手（SYSTEM 会话内）也用同一个 SID 建管道，
            // 所以越肩提权后“助手跑在管理员账户下”的那种错配在这里就能一眼看出来。
            Log("ELEVATE pipe name=" + pipeName +
                " self_sid=" + (TokenTools.CurrentSid ?? "(null)") +
                " session=" + TokenTools.CurrentSession +
                " in_admin_group=" + TokenTools.InAdminGroup +
                " self_elevated=" + ElevationTask.IsElevated());

            // 1) 助手通常已经在运行（登录任务拉起过），直接连。
            if (TryConnect(pipeName, 600, reason, "existing"))
            {
                LastUnavailableReason = null;
                return true;
            }

            // 2) 没在运行：尝试按需启动任务。
            //    任务主体是 SYSTEM，普通用户的令牌只有“读”权限，/Run 会被拒绝——这不该算致命错误，
            //    因为正常情况下 Boot/Logon 触发已经把它拉起来了；拒绝时给出“让管理员修复”的指引。
            string taskErr = StartTask(reason);
            if (taskErr != null)
            {
                LastUnavailableReason = (TokenTools.InAdminGroup || TokenTools.IsElevated)
                    ? "提权助手任务未运行（" + taskErr + "），点“重新注册管理员助手”修复"
                    : "提权助手未运行（" + taskErr + "），请让管理员用安装包“修复”";
                error = LastUnavailableReason;
                Log("ELEV unavailable reason=" + reason + " stage=task_run task=" +
                    ElevationHelperTask.TaskPath + " err=" + taskErr +
                    " in_admin_group=" + TokenTools.InAdminGroup);
                return false;
            }

            // 3) 任务已启动，等助手把管道建起来。
            for (int i = 0; i < 40; i++)
            {
                if (TryConnect(pipeName, 200, reason, "after_task"))
                {
                    LastUnavailableReason = null;
                    return true;
                }
                Thread.Sleep(150);
            }

            LastUnavailableReason = "提权助手未在 6 秒内就绪，请重新安装以恢复管理员能力";
            error = LastUnavailableReason;
            Log("ELEV unavailable reason=" + reason + " stage=connect err=timeout wait_ms=6000" +
                " task=" + ElevationHelperTask.TaskPath);
            return false;
        }

        private static bool TryConnect(string pipeName, int timeoutMs, string reason, string stage)
        {
            try
            {
                var p = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                p.Connect(timeoutMs);
                _pipe = p;
                Log("ELEVATE connected reason=" + reason + " stage=" + stage +
                    " pipe=" + pipeName + " wait_ms=" + timeoutMs);
                return true;
            }
            catch (TimeoutException) { return false; }
            catch (IOException ex)
            {
                Log("ELEVATE connect io reason=" + reason + " stage=" + stage +
                    " hr=0x" + ex.HResult.ToString("X8") + " msg=" + ex.Message);
                return false;
            }
            catch (Exception ex)
            {
                Log("ELEVATE connect error reason=" + reason + " stage=" + stage +
                    " err=" + ex.GetType().Name + " hr=0x" + ex.HResult.ToString("X8") +
                    " msg=" + ex.Message);
                return false;
            }
        }

        /// <summary>schtasks /Run：任务属于当前用户且 Highest，普通权限即可启动，不弹 UAC。</summary>
        private static string StartTask(string reason)
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe",
                    "/Run /TN \"" + ElevationHelperTask.TaskPath + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return "Process.Start_returned_null";
                    string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(8000))
                    {
                        try { p.Kill(); } catch { }
                        return "timeout_ms=8000";
                    }
                    Log("ELEVATE task_run reason=" + reason + " task=" + ElevationHelperTask.TaskPath +
                        " exit=" + p.ExitCode + " out=" + OneLine(output));
                    if (p.ExitCode != 0) return "schtasks_exit=" + p.ExitCode;
                    return null;
                }
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + " msg=" + ex.Message;
            }
        }

        private static string OneLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 200 ? s.Substring(0, 200) : s;
        }

        /// <summary>提权相关事件同时落到 indicator.log 和 logs\elevation.log。</summary>
        private static void Log(string msg)
        {
            AppLog.Write(msg);
            ElevationTask.Log(msg);
        }

        public static void Shutdown()
        {
            if (!Monitor.TryEnter(_lock, 200)) return;
            try { CloseLocked(); }
            finally { Monitor.Exit(_lock); }
        }

        private static void CloseLocked()
        {
            try { if (_pipe != null) _pipe.Dispose(); } catch { }
            _pipe = null;
        }
    }
}
