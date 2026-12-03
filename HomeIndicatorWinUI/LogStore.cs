using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 唯一日志根目录：%ProgramData%\SurfaceXiaoBaiTiao\logs。
    ///
    /// 为什么选它：这台机器上写日志的有四类身份——普通用户的主程序（Medium）、
    /// 提权后的管理员助手（High）、安装期 CA / SYSTEM 会话 0 的 broker、以及卸载 CA。
    /// %LOCALAPPDATA% 会随身份展开成不同人的配置文件目录（管理员越肩提权时甚至是另一个账户的），
    /// 同一个事件会被写进两三个地方；%ProgramData% 是机器级、不漫游，所有身份都指向同一个绝对路径。
    ///
    /// ACL：SYSTEM / Administrators 完全控制；BUILTIN\Users 只给“新建、追加、读取、改属性”，
    /// 不给删除、改权限、改所有者。这样普通用户能写自己的日志、能读诊断，但不能删别人的痕迹。
    /// 目录不存在时由第一个写日志的进程创建并立刻收紧 ACL。
    ///
    /// 文件名统一带进程身份后缀：-system / -admin / -user，避免同名文件互相覆盖。
    /// </summary>
    internal static class LogStore
    {
        private const string ProductFolder = "SurfaceXiaoBaiTiao";

        private static readonly object _sync = new object();
        private static bool _init;
        private static string _root;
        private static string _role;
        private static bool _shared;

        /// <summary>日志根目录（绝对路径）。初始化失败时退回 %LOCALAPPDATA%\SurfaceHomeIndicator\logs。</summary>
        public static string Root { get { EnsureInit(); return _root; } }

        /// <summary>当前进程身份：system / admin / user。</summary>
        public static string Role { get { EnsureInit(); return _role; } }

        /// <summary>是否真的落在 ProgramData 共享目录（false = 退回本用户目录，只能在日志里看出来）。</summary>
        public static bool IsShared { get { EnsureInit(); return _shared; } }

        /// <summary>旧版本使用的本用户日志目录，仅用于一次性迁移。</summary>
        public static string LegacyDir { get { return Path.Combine(AppPaths.DataDir, "logs"); } }

        /// <summary>带身份后缀的日志文件；同名不同身份的进程不会互相踩。</summary>
        public static string PathFor(string name)
        {
            return Path.Combine(Root, name + "-" + Role + ".log");
        }

        /// <summary>安装期/卸载期固定名字（MSI 的 cmd 重定向直接引用这个绝对路径）。</summary>
        public static string CaOutPath { get { return Path.Combine(Root, "ca-register.out"); } }
        public static string RegisteredXmlPath { get { return Path.Combine(Root, "task-registered.xml"); } }

        private static void EnsureInit()
        {
            if (_init) return;
            lock (_sync)
            {
                if (_init) return;
                try { Resolve(); }
                catch
                {
                    // 极端情况下连目录都建不出来：仍返回一个可拼接的路径，写入方自己吞异常。
                    _root = LegacyDir;
                    _role = "unknown";
                    _shared = false;
                }
                _init = true;
            }
        }

        private static void Resolve()
        {
            _role = DetectRole();

            string common;
            try
            {
                common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            }
            catch { common = null; }

            string candidate = string.IsNullOrEmpty(common)
                ? null
                : Path.Combine(common, ProductFolder, "logs");

            if (candidate != null && TryUse(candidate))
            {
                _root = candidate;
                _shared = true;
                EnsureAcl(candidate);
                return;
            }

            string fallback = LegacyDir;
            try
            {
                Directory.CreateDirectory(fallback);
                _root = fallback;
            }
            catch
            {
                _root = Path.Combine(Path.GetTempPath(), "SurfaceHomeIndicator", "logs");
            }
            _shared = false;
        }

        /// <summary>建目录 + 写一个探针文件，确认当前身份真的能写。</summary>
        private static bool TryUse(string dir)
        {
            bool ok = false;
            string probe = null;
            try
            {
                Directory.CreateDirectory(dir);
                // 固定文件名：普通用户没有删除权限，按 PID 命名会越积越多。
                probe = Path.Combine(dir, ".write-probe");
                using (new FileStream(probe, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite))
                {
                }
                ok = true;
            }
            catch { ok = false; }

            // 清理探针只是顺手：删不掉也算写成功（SYSTEM/管理员下次会清掉）。
            if (probe != null)
            {
                try { File.Delete(probe); } catch { }
            }
            return ok;
        }

        /// <summary>
        /// 收紧共享日志目录的 ACL。谁先创建目录谁就是 owner，所以普通用户也能设；
        /// 重复调用是幂等的（每次重建一份显式 DACL，不叠加）。
        /// </summary>
        public static void EnsureAcl(string dir = null)
        {
            dir = dir ?? Root;
            try
            {
                var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                var acl = new DirectorySecurity();
                acl.SetAccessRuleProtection(true, false);
                acl.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                acl.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                // 普通用户：能新建、能追加、能读、能改属性；不能删除、不能改 ACL、不能改所有者。
                // 必须包含 WriteAttributes / WriteExtendedAttributes：.NET 的 FileAccess.Write
                // 请求的是 FILE_GENERIC_WRITE，少了这两个会整条写日志 access denied。
                FileSystemRights userRights =
                    FileSystemRights.CreateFiles | FileSystemRights.WriteData |
                    FileSystemRights.AppendData | FileSystemRights.ReadData |
                    FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes |
                    FileSystemRights.ReadAttributes | FileSystemRights.ReadExtendedAttributes |
                    FileSystemRights.ReadPermissions | FileSystemRights.Synchronize;
                acl.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    userRights, inherit, PropagationFlags.None, AccessControlType.Allow));
                acl.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                    userRights, inherit, PropagationFlags.None, AccessControlType.Allow));

                new DirectoryInfo(dir).SetAccessControl(acl);
            }
            catch { }

            // 目录 ACL 只对之后新建的文件生效；把已有的文件补一遍同样的用户权限。
            try
            {
                FileSystemRights fileRights =
                    FileSystemRights.WriteData | FileSystemRights.AppendData |
                    FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes |
                    FileSystemRights.ReadData | FileSystemRights.ReadAttributes |
                    FileSystemRights.ReadExtendedAttributes | FileSystemRights.ReadPermissions |
                    FileSystemRights.Synchronize;
                var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
                foreach (string path in Directory.GetFiles(dir))
                {
                    try
                    {
                        var fi = new FileInfo(path);
                        var acl = fi.GetAccessControl();
                        acl.AddAccessRule(new FileSystemAccessRule(
                            users, fileRights, AccessControlType.Allow));
                        fi.SetAccessControl(acl);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static string DetectRole()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    if (id.IsSystem) return "system";
                    if (new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator)) return "admin";
                }
            }
            catch { }
            return "user";
        }

        /// <summary>
        /// 一次性迁移旧的本用户日志：复制到共享目录并加 -legacy 后缀，校验大小后删原件，
        /// 最后只在旧目录留下一个 MOVED-TO.txt 指路——不让两处继续并存。
        /// </summary>
        public static int MigrateLegacy()
        {
            if (!IsShared) return 0;
            string oldDir = LegacyDir;
            try
            {
                if (!Directory.Exists(oldDir)) return 0;
                if (string.Equals(Path.GetFullPath(oldDir).TrimEnd('\\'),
                                  Path.GetFullPath(Root).TrimEnd('\\'),
                                  StringComparison.OrdinalIgnoreCase)) return 0;
            }
            catch { return 0; }

            int moved = 0;
            try
            {
                foreach (string src in Directory.GetFiles(oldDir, "*.log"))
                {
                    string dest = Path.Combine(Root,
                        Path.GetFileNameWithoutExtension(src) + "-legacy.log");
                    try
                    {
                        if (!File.Exists(dest) ||
                            new FileInfo(dest).Length < new FileInfo(src).Length)
                        {
                            File.Copy(src, dest, true);
                        }
                        if (new FileInfo(dest).Length >= new FileInfo(src).Length)
                        {
                            File.Delete(src);
                            moved++;
                        }
                    }
                    catch { }
                }
            }
            catch { }

            try
            {
                File.WriteAllText(Path.Combine(oldDir, "MOVED-TO.txt"),
                    "日志已统一迁移到：" + Root + Environment.NewLine +
                    "此目录只剩这个说明文件；旧文件改名为 *-legacy.log 保存在新目录。" + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }

            return moved;
        }

        /// <summary>设置页/日志里的一行说明。</summary>
        public static string Describe()
        {
            return Root + "（身份=" + Role + (IsShared ? "，共享" : "，回退到本用户目录") + "）";
        }
    }
}
