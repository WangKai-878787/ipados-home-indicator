using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace SurfaceXiaoBaiTiao
{
    /// <summary>
    /// UI 假死判活。心跳只由 UI 线程写；判断和重启由独立线程做。
    /// 纯逻辑与时钟分离，可用 --watchdog-selftest 在不起窗口、不注入输入的情况下验证。
    /// </summary>
    public sealed class WatchdogCore
    {
        private long _lastBeat;
        private readonly long _timeoutMs;

        public WatchdogCore(long nowMs, long timeoutMs)
        {
            _lastBeat = nowMs;
            _timeoutMs = timeoutMs;
        }

        public void Beat(long nowMs) { _lastBeat = nowMs; }
        public bool IsHung(long nowMs) { return nowMs - _lastBeat > _timeoutMs; }
        public long StuckMs(long nowMs) { return Math.Max(0, nowMs - _lastBeat); }
    }

    public static class Watchdog
    {
        public static bool Enabled { get; private set; }
        public static int TimeoutMs = 12000;
        public static volatile string Activity = "startup";

        private static WatchdogCore _core;
        private static Thread _thread;
        private static string _logPath;
        private static string _restartLogPath;
        private static int _stopped;

        public static void SetActivity(string what)
        {
            if (!string.IsNullOrEmpty(what)) Activity = what;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool QueryUnbiasedInterruptTime(out long unbiasedTime);

        /// <summary>
        /// 不含睡眠时长的单调时钟（毫秒）。Environment.TickCount64 会把睡眠时间算进去，
        /// 睡眠唤醒瞬间 UI 线程还没来得及心跳就先被判 HANG 误杀重启；
        /// 用 QueryUnbiasedInterruptTime 后睡眠期间时钟不走，唤醒不会凭空超时。
        /// </summary>
        public static long NowMs()
        {
            long t;
            if (QueryUnbiasedInterruptTime(out t)) return t / 10000;
            return Environment.TickCount64;
        }

        public static void Start(string logPath, string restartLogPath, int timeoutMs)
        {
            Interlocked.Exchange(ref _stopped, 0);
            _logPath = logPath;
            _restartLogPath = restartLogPath;
            TimeoutMs = Math.Max(3000, timeoutMs);
            _core = new WatchdogCore(NowMs(), TimeoutMs);
            Enabled = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "watchdog" };
            _thread.Start();
            Log("watchdog start timeout_ms=" + TimeoutMs + " pid=" + Environment.ProcessId);
        }

        public static void Beat()
        {
            if (_core != null) _core.Beat(NowMs());
        }

        public static void Stop()
        {
            Interlocked.Exchange(ref _stopped, 1);
            Enabled = false;
        }

        /// <summary>最近 windowMs 内已经重启过几次（跨进程，读日志）。</summary>
        public static int RecentRestarts(long nowMs, long windowMs)
        {
            return RecentRestarts(_restartLogPath, nowMs, windowMs);
        }

        /// <summary>同上，但显式给日志路径：用于启动时在 Start 之前判断是否已进入重启循环。</summary>
        public static int RecentRestarts(string restartLogPath, long nowMs, long windowMs)
        {
            try
            {
                if (string.IsNullOrEmpty(restartLogPath) || !File.Exists(restartLogPath)) return 0;
                int count = 0;
                foreach (string line in File.ReadAllLines(restartLogPath))
                {
                    long ts;
                    if (long.TryParse(line.Trim(), out ts) && nowMs - ts >= 0 && nowMs - ts <= windowMs)
                        count++;
                }
                return count;
            }
            catch { return 0; }
        }

        private static void Loop()
        {
            while (Volatile.Read(ref _stopped) == 0)
            {
                Thread.Sleep(2000);
                if (Volatile.Read(ref _stopped) != 0) break;
                long now = NowMs();
                if (_core == null || !_core.IsHung(now)) continue;

                long stuck = _core.StuckMs(now);
                string activity = Activity;
                Log("HANG detected stuck_ms=" + stuck + " activity=" + activity +
                    " timeout_ms=" + TimeoutMs + " pid=" + Environment.ProcessId);

                // 卸载正在进行：不再重启，直接退出，避免和 MSI 的删除步骤抢文件。
                if (HomeIndicatorWinUI.UninstallGuard.IsUninstalling())
                {
                    Log("HANG abort: uninstall in progress, no restart");
                    Stop();
                    Environment.Exit(0);
                    return;
                }

                const long windowMs = 5 * 60 * 1000;
                int recent = RecentRestarts(now, windowMs);
                Log("HANG recent_restarts_5min=" + recent);

                if (recent >= 3)
                {
                    Log("HANG give_up: 5 分钟内已重启 " + recent + " 次，停止重试并退出，避免无限重启。");
                    Stop();
                    Environment.Exit(1);
                    return;
                }

                try
                {
                    AppendRestartMark(now);
                    var psi = new ProcessStartInfo
                    {
                        FileName = Environment.ProcessPath,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    psi.ArgumentList.Add("--restart-after");
                    psi.ArgumentList.Add(Environment.ProcessId.ToString());
                    Process.Start(psi);
                    Log("HANG restart scheduled via --restart-after " + Environment.ProcessId);
                }
                catch (Exception ex)
                {
                    Log("HANG restart failed: " + ex.Message);
                }

                // 直接结束自己：UI 线程已经卡死，正常关闭流程走不通。
                Environment.Exit(1);
                return;
            }
        }

        private static void AppendRestartMark(long nowMs)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_restartLogPath));
                File.AppendAllText(_restartLogPath, nowMs.ToString() + Environment.NewLine);
            }
            catch { }
        }

        private static void Log(string line)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath));
                string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + line + Environment.NewLine;
                lock (typeof(Watchdog)) File.AppendAllText(_logPath, text, Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>纯逻辑自测：不创建窗口、不注入输入、不占用前台。</summary>
        public static void SelfTest(string outPath)
        {
            var sb = new StringBuilder();
            bool ok = true;
            Action<string, bool> check = (name, pass) =>
            {
                if (!pass) ok = false;
                sb.AppendLine((pass ? "PASS " : "FAIL ") + name);
            };

            var c = new WatchdogCore(1000, 12000);
            check("fresh_not_hung@5000", !c.IsHung(5000));
            check("beat_keeps_alive", !c.IsHung(12500));
            c.Beat(12500);
            check("after_beat_not_hung", !c.IsHung(24000));
            check("hung_after_timeout", c.IsHung(25001));
            check("stuck_ms", c.StuckMs(25001) == 12501);
            var c2 = new WatchdogCore(0, 3000);
            check("min_timeout_guard", c2.IsHung(3001));

            sb.AppendLine(ok ? "SELFTEST RESULT: PASS" : "SELFTEST RESULT: FAIL");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
            Environment.Exit(ok ? 0 : 1);
        }
    }
}
