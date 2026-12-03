using System;
using System.IO;
using Microsoft.Win32;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 开机自启。通道和开关分离：
    ///
    ///   通道 = HKLM\Software\Microsoft\Windows\CurrentVersion\Run 里的 SurfaceXiaoBaiTiao，
    ///          由安装包在提权事务里写入一次，之后一直存在（任务管理器里显示“已启用”）。
    ///   开关 = %LOCALAPPDATA%\SurfaceHomeIndicator\autostart.state 文件里的 on/off，
    ///          只有本程序读它。切换开关不写注册表、不申请提权。
    ///
    /// 进程以 --autostart 启动时先读开关：off 就立刻静默退出，不建窗口。
    /// 这样“装了就一直能自启”和“随时开合不弹 UAC”两个目标不冲突。
    /// </summary>
    public static class AutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string ValueName = "SurfaceXiaoBaiTiao";
        private const string FlagFileName = "autostart.state";

        public sealed class State
        {
            public bool MachinePresent;     // HKLM\Run 有我们的值（安装时写入，当前唯一正式通道）
            public bool UserPresent;        // HKCU\Run 有旧版留下的值
            public bool PathMatches;        // 值指向当前 exe
            public bool DisabledBySystem;   // 任务管理器里被禁用
            public bool FlagOff;            // 开关文件为 off（本程序自己跳过）
            public bool FlagKnown;          // 开关文件存在且能读
            public string Command = "";

            public bool Present { get { return MachinePresent || UserPresent; } }
            public bool LegacyUser { get { return !MachinePresent && UserPresent; } }

            /// <summary>真正会在登录时拉起：入口在、指向当前 exe、没被系统禁用、开关没关。</summary>
            public bool Effective { get { return Present && PathMatches && !DisabledBySystem && !FlagOff; } }
        }

        public static string FlagPath { get { return Path.Combine(AppPaths.DataDir, FlagFileName); } }

        public static string CommandForCurrentExe()
        {
            string exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
                exe = Path.Combine(AppContext.BaseDirectory, "HomeIndicatorWinUI.exe");
            return "\"" + exe + "\" --autostart";
        }

        public static State Query()
        {
            var st = new State();
            try
            {
                object v = ReadValue(Registry.LocalMachine, RunKey, ValueName);
                if (v is string && ((string)v).Length > 0)
                {
                    st.MachinePresent = true;
                    st.Command = (string)v;
                }
                object u = ReadValue(Registry.CurrentUser, RunKey, ValueName);
                if (u is string && ((string)u).Length > 0)
                {
                    st.UserPresent = true;
                    if (!st.MachinePresent) st.Command = (string)u;
                }

                if (st.Present)
                {
                    string exe = Environment.ProcessPath ?? "";
                    st.PathMatches = exe.Length > 0 &&
                                     st.Command.IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0;
                    st.DisabledBySystem = IsDisabled(st.MachinePresent ? Registry.LocalMachine : Registry.CurrentUser);
                }

                ReadFlag(st);
            }
            catch (Exception ex)
            {
                AppLog.Write("AUTOSTART query error=" + ex.Message);
            }
            return st;
        }

        /// <summary>
        /// 切换开关。只动 %LOCALAPPDATA% 里的标志文件，不碰注册表、不申请提权、即时生效。
        /// 入口本身不存在（被清理工具或用户手动删了 Run 值）时无法在这里恢复，如实报错。
        /// </summary>
        public static bool SetEnabled(bool on, out string error)
        {
            error = null;
            try
            {
                State st = Query();
                if (on && !st.Present)
                {
                    error = "启动项不见了，重装程序可恢复";
                    AppLog.Write("AUTOSTART set on=true ok=false reason=entry_missing");
                    return false;
                }

                Directory.CreateDirectory(AppPaths.DataDir);
                WriteAllTextAtomic(FlagPath, on ? "on" : "off");

                if (on && st.DisabledBySystem)
                {
                    error = "启动项被任务管理器禁用了，先在“启动应用”里打开它";
                    AppLog.Write("AUTOSTART set on=true ok=flag_written error=disabled_by_system");
                    return false;
                }

                // 机器级接管后顺手清掉旧版 HKCU\Run，避免登录时拉两份抢单实例。
                if (st.MachinePresent) RemoveUserRunEntry();

                AppLog.Write("AUTOSTART set on=" + on + " via=flag ok=true file=" + FlagPath);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                AppLog.Write("AUTOSTART set error on=" + on + " error=" + ex.Message);
                return false;
            }
        }

        /// <summary>--autostart 启动时用：开关文件明确为 off 才跳过启动。文件不存在按开启处理。</summary>
        public static bool IsSuppressed()
        {
            try
            {
                if (!File.Exists(FlagPath)) return false;
                string t = File.ReadAllText(FlagPath).Trim();
                return string.Equals(t, "off", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                AppLog.Write("AUTOSTART flag_read error=" + ex.Message);
                return false;   // 读不出来就照常启动，别把用户挡在门外
            }
        }

        /// <summary>删除 HKCU\Run 里的旧值（含 StartupApproved 记录）。机器级接管后调用。</summary>
        public static void RemoveUserRunEntry()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k != null && k.GetValue(ValueName) != null) k.DeleteValue(ValueName, false);
                }
                using (RegistryKey a = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
                {
                    if (a != null && a.GetValue(ValueName) != null) a.DeleteValue(ValueName, false);
                }
            }
            catch (Exception ex) { AppLog.Write("AUTOSTART run_remove error=" + ex.Message); }
        }

        /// <summary>
        /// 启动时只读检查：值还在但指向旧 exe 时记一条日志。
        /// 运行期不弹 UAC、不偷偷改 HKLM——被任务管理器禁用的条目也不能复活。
        /// </summary>
        public static void RepairIfStale(bool launchedByAutostart)
        {
            // 自启拉起的那一路绝不回写：否则卸载后残留的实例会把入口重新造回来。
            if (launchedByAutostart) return;
            State st = Query();
            if (!st.Present) return;

            if (st.MachinePresent && st.UserPresent && st.PathMatches && !st.DisabledBySystem)
            {
                RemoveUserRunEntry();
                AppLog.Write("AUTOSTART legacy_user_removed");
                return;
            }

            if (st.PathMatches || st.DisabledBySystem) return;
            AppLog.Write("AUTOSTART stale_path old=" + st.Command +
                         " current=" + (Environment.ProcessPath ?? "") +
                         " note=需在设置里切换一次开关重写");
        }

        /// <summary>设置面板显示的文字。要能区分“入口不存在”和“入口在但被开关关掉”。</summary>
        public static string Describe(State st)
        {
            if (!st.Present) return "启动项不见了，重装程序可恢复";
            if (st.DisabledBySystem) return "被系统禁用了，去任务管理器的“启动应用”里打开";
            if (!st.PathMatches) return "启动项指向旧位置，重装程序可修复";
            if (st.FlagOff) return "已关闭，登录时不会自动启动";
            if (st.LegacyUser) return "已开启，用的是旧版启动方式，重装程序可换成现在的";
            return "已开启，登录后自动运行";
        }

        /// <summary>固定说明，和开关状态无关，用来解释“任务管理器里为什么一直显示已启用”。</summary>
        public static string Explain()
        {
            return "任务管理器“启动应用”里这一项会一直显示“已启用”，不用管它——" +
                   "它只代表小白条有开机启动的资格，登录后要不要真的启动由这个开关决定。";
        }

        private static void ReadFlag(State st)
        {
            try
            {
                if (!File.Exists(FlagPath)) return;
                string t = File.ReadAllText(FlagPath).Trim();
                st.FlagKnown = true;
                st.FlagOff = string.Equals(t, "off", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) { AppLog.Write("AUTOSTART flag_read error=" + ex.Message); }
        }

        private static void WriteAllTextAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text + Environment.NewLine);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static object ReadValue(RegistryKey root, string key, string name)
        {
            using (RegistryKey k = root.OpenSubKey(key))
                return k == null ? null : k.GetValue(name);
        }

        private static bool IsDisabled(RegistryKey root)
        {
            using (RegistryKey k = root.OpenSubKey(ApprovedKey))
            {
                byte[] b = k == null ? null : k.GetValue(ValueName) as byte[];
                // StartupApproved 首字节奇数 = 被用户/系统禁用（0x03），偶数 = 启用（0x02/0x06）。
                return b != null && b.Length > 0 && (b[0] & 1) == 1;
            }
        }
    }
}
