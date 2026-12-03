using System;
using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 自启入口的只读自检 + 提权事件日志。
    ///
    /// 0.0.11 起开机自启不再用“首次运行弹一次 UAC 注册计划任务”的做法：
    /// 那条路一旦用户取消（或被旧版写成 prompted_before）就永久降级，正是
    /// “开关是开的、任务管理器里却没有条目、重启也不起来”的根因。
    ///
    /// 现在自启通道是安装事务里写入的机器级 HKLM\...\Run（一次安装授权，长期有效），
    /// 运行期的开合只改 %LOCALAPPDATA% 里的开关文件，不经过提权。
    /// 旧的 --elevation-task / --register-elevation-task 分支已删除（没有调用方）。
    /// </summary>
    public static class ElevationTask
    {
        private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        public const string RunValueName = "SurfaceXiaoBaiTiao";

        public static bool IsElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        /// <summary>机器级自启值（HKLM\Run）；不存在返回空串。只读，不需要管理员。</summary>
        public static string MachineRunCommand()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(RunKey))
                {
                    object v = k == null ? null : k.GetValue(RunValueName);
                    return v as string ?? "";
                }
            }
            catch { return ""; }
        }

        /// <summary>
        /// 启动时只记录实际状态，不弹 UAC、不写注册表。
        /// 这条日志专门用于判断“开关是开的、实际却没生效”。
        /// </summary>
        public static void EnsureAtStartup(bool isAutostart, bool noElevate)
        {
            if (noElevate)
            {
                Log("check skipped reason=--no-elevate elevated=" + IsElevated());
                return;
            }
            string cmd = MachineRunCommand();
            Log("check elevated=" + IsElevated() +
                " machine_run=" + (cmd.Length > 0 ? "present" : "absent") +
                " cmd=" + cmd +
                " autostart=" + isAutostart);
        }

        // ---------------- 日志 ----------------
        // 这个类可能在 AppLog.Init 之前运行（启动早期、提权尝试），因此写独立的
        // elevation-<身份>.log；路径由 LogStore 统一决定，不再落到 %LOCALAPPDATA%。
        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(LogStore.Root);
                string path = LogStore.PathFor("elevation");
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg + Environment.NewLine;
                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                        using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                            sw.Write(line);
                        return;
                    }
                    catch (IOException) { System.Threading.Thread.Sleep(20); }
                }
            }
            catch { }
        }
    }
}
