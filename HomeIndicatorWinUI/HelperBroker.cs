using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 提权助手的常驻主体（--elevated-helper-broker），由安装期注册的系统任务以 SYSTEM 拉起。
    ///
    /// 权限模型（为什么普通用户也能用）：
    ///   · 特权来自安装时那一次管理员授权：MSI 的 CA 以 SYSTEM 注册一个主体为 SYSTEM 的任务，
    ///     不是“每个用户各自的 HighestAvailable”——普通用户的 HighestAvailable 只是他自己的
    ///     Medium 令牌，等于没提权；
    ///   · SYSTEM 任务跑在会话 0，碰不到用户会话的窗口，所以它只当 broker：
    ///     发现哪个交互会话里没有助手，就用 SYSTEM 令牌（TokenSessionId 改成该会话）
    ///     在 winsta0\default 上拉起一个会话内助手；
    ///   · 会话内助手用“该会话登录用户的 SID”命名管道，DACL 只给 SYSTEM / Administrators / 这个用户，
    ///     客户端校验 session + SID + 镜像路径 + 文件版本 + op 白名单，一处都不放宽。
    ///
    /// broker 被结束（卸载、任务被停）时，Job 对象随之关闭，所有会话内助手一起退出。
    /// </summary>
    internal static class HelperBroker
    {
        public const string BrokerArgument = "--elevated-helper-broker";
        public const string SessionArgument = "--elevated-helper-session";

        private const int SpawnRetryMs = 15000;

        public static int Run()
        {
            string name = "Global\\SurfaceXiaoBaiTiao.HelperBroker";
            bool created;
            using (var mutex = new Mutex(true, name, out created))
            {
                if (!created)
                {
                    Log("broker already running pid=" + Environment.ProcessId + " => exit");
                    return 0;
                }
                return Loop();
            }
        }

        private static int Loop()
        {
            string exe = Environment.ProcessPath;
            Log("broker start pid=" + Environment.ProcessId +
                " session=" + TokenTools.CurrentSession +
                " is_system=" + TokenTools.IsSystem +
                " user=" + SafeUser() +
                " exe=\"" + (exe ?? "(null)") + "\"" +
                " log=" + LogStore.Root);

            if (!TokenTools.IsSystem)
            {
                // 不是 SYSTEM 就不该走这条路：普通用户即使拿到 High IL，也没有跨会话拉起的权限。
                Log("broker abort reason=not_system elevated=" + TokenTools.IsElevated);
                return 3;
            }
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                Log("broker abort reason=exe_missing path=" + (exe ?? "(null)"));
                return 2;
            }

            IntPtr job = TokenTools.CreateKillOnCloseJob();
            Log("broker job=" + (job == IntPtr.Zero ? "none" : "kill_on_close"));

            var children = new Dictionary<uint, int>();
            var nextTry = new Dictionary<uint, long>();
            var lastSessions = "";

            while (true)
            {
                List<uint> sessions = TokenTools.ActiveSessions();
                string joined = string.Join(",", sessions);
                if (!string.Equals(joined, lastSessions, StringComparison.Ordinal))
                {
                    lastSessions = joined;
                    Log("broker sessions=[" + joined + "]");
                }

                foreach (uint session in sessions)
                {
                    int pid;
                    if (children.TryGetValue(session, out pid))
                    {
                        if (TokenTools.IsAlive(pid)) continue;
                        children.Remove(session);
                        Log("broker child exited session=" + session + " pid=" + pid);
                    }

                    long now = Environment.TickCount64;
                    long due;
                    if (nextTry.TryGetValue(session, out due) && now < due) continue;

                    string userSid = TokenTools.SessionUserSid(session);
                    if (string.IsNullOrEmpty(userSid))
                    {
                        nextTry[session] = now + SpawnRetryMs;
                        Log("broker spawn defer session=" + session + " reason=no_user_sid");
                        continue;
                    }

                    int newPid;
                    string why;
                    if (TokenTools.SpawnInSession(session, exe,
                            SessionArgument + " " + session, job, out newPid, out why))
                    {
                        children[session] = newPid;
                        nextTry.Remove(session);
                        Log("broker spawn ok session=" + session + " user_sid=" + userSid +
                            " pid=" + newPid);
                    }
                    else
                    {
                        nextTry[session] = now + SpawnRetryMs;
                        Log("broker spawn FAIL session=" + session + " user_sid=" + userSid +
                            " why=" + why);
                    }
                }

                Thread.Sleep(3000);
            }
        }

        private static string SafeUser()
        {
            try
            {
                using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
                    return id.Name;
            }
            catch { return "unknown"; }
        }

        internal static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(LogStore.Root);
                File.AppendAllText(LogStore.PathFor("broker"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
