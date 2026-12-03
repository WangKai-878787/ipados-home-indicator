using System;
using System.IO;
using System.Text;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 冷启动诊断。必须能脱离 AppHost / AppLog 单独工作：
    /// Main 的第一行就写，记录每一步走到哪里；崩溃时另落一份带堆栈的文件。
    /// 路径由 LogStore 决定（唯一日志根 %ProgramData%\SurfaceXiaoBaiTiao\logs，
    /// 文件名带身份后缀 startupp-<身份>.log）；连共享目录都写不进去时由 LogStore 退回本用户目录。
    /// 所有写入都吞异常：诊断本身不能成为起不来的原因。
    /// </summary>
    public static class StartupTrace
    {
        private static readonly object sync = new object();

        public static string LogPath
        {
            get
            {
                try { return LogStore.PathFor("startup"); }
                catch { return "(unavailable)"; }
            }
        }

        /// <summary>记一步。step 用短标签，例如 main-enter / mutex / host-start。</summary>
        public static void Mark(string step)
        {
            try
            {
                string path = LogPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")
                              + " [" + step + "]"
                              + " pid=" + Environment.ProcessId
                              + " role=" + LogStore.Role
                              + " ver=" + AppInfo.VersionLine
                              + " exe=" + (Environment.ProcessPath ?? "(null)")
                              + " cwd=" + SafeCwd()
                              + " args=[" + string.Join(" ", Environment.GetCommandLineArgs()) + "]"
                              + Environment.NewLine;
                lock (sync) File.AppendAllText(path, line, new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>未捕获异常：写 startup-*.log 一行摘要，再单独落一份带完整堆栈的 crash-*.log。</summary>
        public static void Crash(string source, Exception ex, bool terminating)
        {
            try
            {
                Mark("CRASH " + source + " terminating=" + terminating + " type=" +
                     (ex == null ? "(null)" : ex.GetType().FullName) + " msg=" +
                     (ex == null ? "" : OneLine(ex.Message)));

                string dir = Path.GetDirectoryName(LogPath);
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir,
                    "crash-" + LogStore.Role + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".log");
                var sb = new StringBuilder();
                sb.AppendLine("time    : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                sb.AppendLine("source  : " + source);
                sb.AppendLine("term    : " + terminating);
                sb.AppendLine("version : " + AppInfo.VersionLine);
                sb.AppendLine("exe     : " + (Environment.ProcessPath ?? "(null)"));
                sb.AppendLine("base    : " + AppContext.BaseDirectory);
                sb.AppendLine("cwd     : " + SafeCwd());
                sb.AppendLine("args    : " + string.Join(" ", Environment.GetCommandLineArgs()));
                sb.AppendLine("os      : " + Environment.OSVersion);
                sb.AppendLine("clr     : " + Environment.Version);
                sb.AppendLine("elevated: " + SafeElevated());
                sb.AppendLine();
                Exception e = ex;
                int depth = 0;
                while (e != null)
                {
                    sb.AppendLine("---- exception[" + depth + "] " + e.GetType().FullName + " ----");
                    sb.AppendLine(e.Message);
                    sb.AppendLine(e.StackTrace ?? "(no stack)");
                    if (e.InnerException != null) sb.AppendLine("inner: " + e.InnerException.GetType().FullName);
                    sb.AppendLine();
                    e = e.InnerException;
                    depth++;
                }
                lock (sync) File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>在主线程最前面调用一次，兜住托管/任务/后台线程的未捕获异常。</summary>
        public static void InstallGlobalHandlers()
        {
            try
            {
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                    Crash("AppDomain.UnhandledException", e.ExceptionObject as Exception, e.IsTerminating);
            }
            catch { }
            try
            {
                System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) =>
                {
                    Crash("TaskScheduler.UnobservedTaskException", e.Exception, false);
                    try { e.SetObserved(); } catch { }
                };
            }
            catch { }
        }

        private static string SafeCwd()
        {
            try { return Environment.CurrentDirectory; } catch { return "(unavailable)"; }
        }

        private static string SafeElevated()
        {
            try
            {
                using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
                    return new System.Security.Principal.WindowsPrincipal(id)
                        .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator).ToString();
            }
            catch { return "unknown"; }
        }

        private static string OneLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= 300 ? s : s.Substring(0, 300);
        }
    }
}
