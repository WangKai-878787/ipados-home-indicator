using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 身份 / 会话工具。回答三个问题：
    ///   1) 当前进程是谁（SYSTEM / 提权管理员 / 普通用户）；
    ///   2) 某个交互会话里登录的是哪个用户（用令牌算 SID，不猜环境变量）；
    ///   3) 怎样把一个进程放进指定会话（SYSTEM broker → 用户会话里的助手）。
    ///
    /// 关键事实：计划任务以 SYSTEM 运行时落在会话 0，看不到也操作不了用户会话的窗口；
    /// 所以 SYSTEM 只能当 broker，真正的助手必须被放进交互会话里，并且仍用 SYSTEM 令牌
    /// （修改 TokenSessionId），否则普通用户自己的 HighestAvailable 只是他自己的 Medium 令牌。
    /// </summary>
    internal static class TokenTools
    {
        // ---- token / privilege ----
        private const uint TOKEN_QUERY = 0x0008;
        private const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
        private const uint TOKEN_DUPLICATE = 0x0002;
        private const uint TOKEN_ADJUST_DEFAULT = 0x0080;
        private const uint TOKEN_ADJUST_SESSIONID = 0x0100;
        private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;

        private const int TokenSessionId = 12;
        private const int TokenPrimary = 1;
        private const int SecurityImpersonation = 2;

        private const uint CREATE_NO_WINDOW = 0x08000000;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr sa,
            int impersonationLevel, int tokenType, out IntPtr newToken);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SetTokenInformation(IntPtr token, int infoClass,
            ref uint info, int infoLength);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass,
            IntPtr info, int infoLength, out int returnLength);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool LookupPrivilegeValueW(string system, string name, out long luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll,
            ref TOKEN_PRIVILEGES newState, int bufferLength, IntPtr previous, IntPtr returnLength);

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID_AND_ATTRIBUTES
        {
            public long Luid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_PRIVILEGES
        {
            public uint PrivilegeCount;
            public LUID_AND_ATTRIBUTES Privilege;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessAsUserW(IntPtr token, string applicationName,
            StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
            bool inheritHandles, uint creationFlags, IntPtr environment,
            string currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInfo);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize;
            public int dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public uint dwProcessId;
            public uint dwThreadId;
        }

        // ---- job object ----
        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr sa, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass,
            IntPtr info, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        // ---- WTS ----
        [StructLayout(LayoutKind.Sequential)]
        private struct WTS_SESSION_INFO
        {
            public int SessionId;
            public IntPtr pWinStationName;
            public int State;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WTS_PROCESS_INFO
        {
            public int SessionId;
            public int ProcessId;
            public IntPtr pProcessName;
            public IntPtr pUserSid;
        }

        private const int WTSActive = 0;

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version,
            out IntPtr sessions, out int count);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSEnumerateProcessesW(IntPtr server, int reserved, int version,
            out IntPtr processes, out int count);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr memory);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);

        [DllImport("kernel32.dll")]
        private static extern uint WTSGetActiveConsoleSessionId();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll")]
        private static extern bool ProcessIdToSessionId(uint pid, out uint session);

        public static bool IsSystem
        {
            get
            {
                try { using (var id = WindowsIdentity.GetCurrent()) return id.IsSystem; }
                catch { return false; }
            }
        }

        public static bool IsElevated
        {
            get
            {
                try
                {
                    using (var id = WindowsIdentity.GetCurrent())
                        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch { return false; }
            }
        }

        /// <summary>
        /// 账户本身是不是管理员组的成员。UAC 过滤后的令牌里该组仍然存在（deny-only），
        /// 所以这能区分“管理员但没提权”和“真正的普通用户账户”——后者 runas 只会要求
        /// 另一个管理员账户的凭据，普通用户手上没有，必然取消。
        /// </summary>
        public static bool InAdminGroup
        {
            get
            {
                try
                {
                    using (var id = WindowsIdentity.GetCurrent())
                    {
                        foreach (IdentityReference g in id.Groups)
                        {
                            if (string.Equals(g.Value, "S-1-5-32-544", StringComparison.OrdinalIgnoreCase))
                                return true;
                        }
                    }
                }
                catch { }
                return false;
            }
        }

        public static string CurrentSid
        {
            get
            {
                try
                {
                    using (var id = WindowsIdentity.GetCurrent())
                        return id.User == null ? null : id.User.Value;
                }
                catch { return null; }
            }
        }

        public static int CurrentSession
        {
            get
            {
                try { return Process.GetCurrentProcess().SessionId; }
                catch { return -1; }
            }
        }

        /// <summary>当前处于 Active 状态的交互会话（不含会话 0）。</summary>
        public static List<uint> ActiveSessions()
        {
            var list = new List<uint>();
            IntPtr buffer = IntPtr.Zero;
            try
            {
                int count;
                if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out buffer, out count)) return list;
                int size = Marshal.SizeOf(typeof(WTS_SESSION_INFO));
                for (int i = 0; i < count; i++)
                {
                    var info = (WTS_SESSION_INFO)Marshal.PtrToStructure(
                        new IntPtr(buffer.ToInt64() + i * size), typeof(WTS_SESSION_INFO));
                    if (info.SessionId <= 0) continue;
                    if (info.State != WTSActive) continue;
                    if (!list.Contains((uint)info.SessionId)) list.Add((uint)info.SessionId);
                }
            }
            catch { }
            finally { if (buffer != IntPtr.Zero) WTSFreeMemory(buffer); }
            return list;
        }

        /// <summary>
        /// 某个会话里登录用户的 SID。SYSTEM 走 WTSQueryUserToken；
        /// 提权管理员走“该会话里 explorer.exe 的令牌”，不用环境变量猜。
        /// </summary>
        public static string SessionUserSid(uint session)
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (WTSQueryUserToken(session, out token) && token != IntPtr.Zero)
                {
                    using (var id = new WindowsIdentity(token))
                    {
                        token = IntPtr.Zero;
                        return id.User == null ? null : id.User.Value;
                    }
                }
            }
            catch { }

            IntPtr procs = IntPtr.Zero;
            try
            {
                int count;
                if (!WTSEnumerateProcessesW(IntPtr.Zero, 0, 1, out procs, out count)) return null;
                int size = Marshal.SizeOf(typeof(WTS_PROCESS_INFO));
                for (int i = 0; i < count; i++)
                {
                    var info = (WTS_PROCESS_INFO)Marshal.PtrToStructure(
                        new IntPtr(procs.ToInt64() + i * size), typeof(WTS_PROCESS_INFO));
                    if (info.SessionId != (int)session) continue;
                    string name = info.pProcessName == IntPtr.Zero
                        ? "" : Marshal.PtrToStringUni(info.pProcessName);
                    if (!string.Equals(name, "explorer.exe", StringComparison.OrdinalIgnoreCase)) continue;

                    if (info.pUserSid != IntPtr.Zero)
                    {
                        try { return new SecurityIdentifier(info.pUserSid).Value; }
                        catch { }
                    }
                    return SidOfProcess(info.ProcessId);
                }
            }
            catch { }
            finally { if (procs != IntPtr.Zero) WTSFreeMemory(procs); }
            return null;
        }

        /// <summary>控制台会话的登录用户 SID（从 SYSTEM 或管理员进程都可用）。</summary>
        public static string InteractiveUserSid()
        {
            try
            {
                uint session = WTSGetActiveConsoleSessionId();
                if (session == 0xFFFFFFFF) return null;
                return SessionUserSid(session);
            }
            catch { return null; }
        }

        public static string SidOfProcess(int pid)
        {
            IntPtr proc = IntPtr.Zero;
            IntPtr token = IntPtr.Zero;
            try
            {
                proc = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
                if (proc == IntPtr.Zero) return null;
                if (!OpenProcessToken(proc, TOKEN_QUERY, out token)) return null;

                int len;
                GetTokenInformation(token, 1 /* TokenUser */, IntPtr.Zero, 0, out len);
                if (len <= 0) return null;
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (!GetTokenInformation(token, 1, buf, len, out len)) return null;
                    IntPtr sid = Marshal.ReadIntPtr(buf);
                    return new SecurityIdentifier(sid).Value;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { return null; }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
                if (proc != IntPtr.Zero) CloseHandle(proc);
            }
        }

        /// <summary>目标进程是否还在运行。</summary>
        public static bool IsAlive(int pid)
        {
            if (pid <= 0) return false;
            try
            {
                using (var p = Process.GetProcessById(pid))
                    return !p.HasExited;
            }
            catch { return false; }
        }

        /// <summary>创建“broker 退出即杀掉所有子助手”的 Job 对象。</summary>
        public static IntPtr CreateKillOnCloseJob()
        {
            IntPtr job = IntPtr.Zero;
            try
            {
                job = CreateJobObjectW(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return IntPtr.Zero;
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                int size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr mem = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, mem, false);
                    if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, mem, size))
                    {
                        CloseHandle(job);
                        return IntPtr.Zero;
                    }
                }
                finally { Marshal.FreeHGlobal(mem); }
                return job;
            }
            catch
            {
                if (job != IntPtr.Zero) CloseHandle(job);
                return IntPtr.Zero;
            }
        }

        /// <summary>
        /// 在指定会话里以当前（SYSTEM）身份启动一个进程：复制自身主令牌、把 TokenSessionId
        /// 改成目标会话、桌面固定为 winsta0\default。这样进程在用户桌面上、和用户窗口同会话，
        /// 同时保留 SYSTEM 的权限——普通用户不需要任何凭据，也不需要管理员在当场。
        /// </summary>
        public static bool SpawnInSession(uint session, string exe, string args, IntPtr job,
            out int pid, out string why)
        {
            pid = 0;
            why = null;
            IntPtr token = IntPtr.Zero;
            IntPtr primary = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(Process.GetCurrentProcess().Handle,
                        TOKEN_QUERY | TOKEN_DUPLICATE | TOKEN_ASSIGN_PRIMARY |
                        TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID | TOKEN_ADJUST_PRIVILEGES,
                        out token))
                {
                    why = "open_token err=" + Marshal.GetLastWin32Error();
                    return false;
                }
                if (!DuplicateTokenEx(token, 0x02000000 /* MAXIMUM_ALLOWED */, IntPtr.Zero,
                        SecurityImpersonation, TokenPrimary, out primary))
                {
                    why = "duplicate_token err=" + Marshal.GetLastWin32Error();
                    return false;
                }

                uint target = session;
                if (!SetTokenInformation(primary, TokenSessionId, ref target, sizeof(uint)))
                {
                    uint current;
                    ProcessIdToSessionId((uint)Environment.ProcessId, out current);
                    if (session != current)
                    {
                        why = "set_session err=" + Marshal.GetLastWin32Error() + " tcb=0";
                        Log("spawn set_session failed session=" + session + " err=" + Marshal.GetLastWin32Error());
                        return false;
                    }
                }

                EnablePrivilege("SeAssignPrimaryTokenPrivilege");
                EnablePrivilege("SeIncreaseQuotaPrivilege");
                EnablePrivilege("SeTcbPrivilege");

                var si = new STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
                si.lpDesktop = "winsta0\\default";
                si.dwFlags = 0x00000001;      // STARTF_USESHOWWINDOW
                si.wShowWindow = 0;           // SW_HIDE

                var cmd = new StringBuilder("\"" + exe + "\" " + (args ?? ""));
                PROCESS_INFORMATION pi;
                bool ok = CreateProcessAsUserW(primary, exe, cmd, IntPtr.Zero, IntPtr.Zero,
                    false, CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT, IntPtr.Zero,
                    System.IO.Path.GetDirectoryName(exe), ref si, out pi);
                if (!ok)
                {
                    why = "create_process err=" + Marshal.GetLastWin32Error();
                    return false;
                }

                try
                {
                    if (job != IntPtr.Zero) AssignProcessToJobObject(job, pi.hProcess);
                }
                catch { }

                pid = (int)pi.dwProcessId;
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                return true;
            }
            catch (Exception ex)
            {
                why = ex.GetType().Name + ":" + ex.Message;
                return false;
            }
            finally
            {
                if (primary != IntPtr.Zero) CloseHandle(primary);
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }

        private static void EnablePrivilege(string name)
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(Process.GetCurrentProcess().Handle,
                        TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token)) return;
                long luid;
                if (!LookupPrivilegeValueW(null, name, out luid)) return;
                var tp = new TOKEN_PRIVILEGES
                {
                    PrivilegeCount = 1,
                    Privilege = new LUID_AND_ATTRIBUTES { Luid = luid, Attributes = 0x00000002 }
                };
                AdjustTokenPrivileges(token, false, ref tp,
                    Marshal.SizeOf(typeof(TOKEN_PRIVILEGES)), IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
            finally { if (token != IntPtr.Zero) CloseHandle(token); }
        }

        private static void Log(string msg)
        {
            try
            {
                System.IO.Directory.CreateDirectory(LogStore.Root);
                System.IO.File.AppendAllText(LogStore.PathFor("broker"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }
}
