using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 提权助手服务端（--elevated-helper-server）。
    ///
    /// 由安装期注册的登录计划任务以 Highest 拉起，登录后常驻，只开一条命名管道等主程序调用。
    /// 主程序（Medium IL）因此可以操作 High IL 的高权限窗口，而**不再每次弹 UAC**。
    ///
    /// 安全边界（不能变成“谁都能命令的提权代理”）：
    ///  · 管道 DACL 只允许 SYSTEM / Administrators / 当前用户，完整性标签设为 Medium 让同用户主程序可写；
    ///    管道名由 SID + session 派生，跨用户、跨会话都连不上。
    ///  · 每条连接校验客户端：session、SID、**可执行文件路径必须是本程序自身**、文件版本必须一致。
    ///  · 只接受白名单 op：1=最小化 2=还原 3=关闭 4=切到前台；参数只有 HWND，不解析字符串命令。
    ///  · 不加载 DLL、不写文件、不做任意命令执行。
    /// </summary>
    public static class ElevatedHelper
    {
        public const int OpMinimize = 1;
        public const int OpRestore = 2;
        public const int OpClose = 3;
        public const int OpActivate = 4;

        private const uint PIPE_ACCESS_DUPLEX = 0x00000003;
        private const uint PIPE_TYPE_BYTE = 0x00000000;
        private const uint PIPE_READMODE_BYTE = 0x00000000;
        private const uint PIPE_WAIT = 0x00000000;
        private const int ErrorPipeConnected = 535;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags,
            StringBuilder exeName, ref uint size);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ShowWindow(IntPtr hwnd, int cmd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetForegroundWindow(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern bool ProcessIdToSessionId(uint pid, out uint session);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string sddl, uint revision, out IntPtr sd, IntPtr size);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr p);

        [StructLayout(LayoutKind.Sequential)]
        private struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            public bool bInheritHandle;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateNamedPipeW(string name, uint openMode, uint pipeMode,
            uint maxInstances, uint outSize, uint inSize, uint timeout, ref SECURITY_ATTRIBUTES sa);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ConnectNamedPipe(IntPtr handle, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DisconnectNamedPipe(IntPtr handle);

        /// <summary>
        /// 固定管道名：同一用户的主程序与助手必须算出同一个名字。
        /// Beta 16 起不再拼 SessionId —— 控制台与 RDP 同时在线时，按会话命名会让客户端永远
        /// 连不到“另一个会话里”的助手。会话只作为连接后的校验条件（不一致记 reason=session）。
        /// </summary>
        public static string BuildPipeName()
        {
            return "SurfaceXiaoBaiTiao.ElevatedHelper." + SafeSid();
        }

        public static bool IsServerInvocation(string[] args)
        {
            return args != null && Array.IndexOf(args, ElevationHelperTask.ServerArgument) >= 0;
        }

        /// <summary>指定 SID 的管道名。客户端用“自己的 SID”，会话内助手用“该会话登录用户的 SID”。</summary>
        public static string BuildPipeNameFor(string sid)
        {
            return "SurfaceXiaoBaiTiao.ElevatedHelper." + (string.IsNullOrEmpty(sid) ? "unknown" : sid);
        }

        /// <summary>兼容旧入口：以当前身份常驻，管道名用当前 SID（管理员账户自己的 Highest 场景）。</summary>
        public static int RunServer()
        {
            return RunServerCore(BuildPipeName(), SafeSid(), null);
        }

        /// <summary>
        /// 会话内助手（--elevated-helper-session N）：由 SYSTEM broker 放进第 N 个交互会话，
        /// 身份仍是 SYSTEM（令牌的 TokenSessionId 已改成 N），所以能操作该会话里 High IL 的窗口。
        /// 管道按“该会话登录用户”命名并授给他——客户端是那个用户的 Medium 进程。
        /// </summary>
        public static int RunSessionServer(int session)
        {
            uint sid = (uint)session;
            string userSid = TokenTools.SessionUserSid(sid);
            int mySession = TokenTools.CurrentSession;
            Log("session helper start pid=" + Environment.ProcessId +
                " session=" + mySession + " target_session=" + session +
                " user_sid=" + (userSid ?? "(null)") +
                " is_system=" + TokenTools.IsSystem + " elevated=" + IsElevated());

            if (string.IsNullOrEmpty(userSid))
            {
                Log("session helper abort reason=no_user_sid session=" + session);
                return 9;
            }
            if (mySession != session)
            {
                // 说明 broker 的 TokenSessionId 没生效：这种进程在错误会话里，什么窗口都碰不到。
                Log("session helper abort reason=session_mismatch self=" + mySession + " target=" + session);
                return 9;
            }
            return RunServerCore(BuildPipeNameFor(userSid), userSid, sid);
        }

        private static int RunServerCore(string pipeName, string expectedSid, uint? expectedSession)
        {
            Log("server start pid=" + Environment.ProcessId + " pipe=" + pipeName +
                " session=" + TokenTools.CurrentSession +
                " expected_sid=" + (expectedSid ?? "(null)") +
                " user=" + SafeUser() + " is_system=" + TokenTools.IsSystem +
                " elevated=" + IsElevated());

            IntPtr sd = BuildPipeSecurityDescriptor(expectedSid);
            IntPtr handle = INVALID_HANDLE_VALUE;
            try
            {
                var sa = new SECURITY_ATTRIBUTES
                {
                    nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES)),
                    lpSecurityDescriptor = sd,
                    bInheritHandle = false
                };
                handle = CreateNamedPipeW(@"\\.\pipe\" + pipeName, PIPE_ACCESS_DUPLEX,
                    PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT,
                    1, 4096, 4096, 0, ref sa);
                if (handle == INVALID_HANDLE_VALUE)
                {
                    Log("server CreateNamedPipe failed err=" + Marshal.GetLastWin32Error());
                    return 7;
                }
                if (sd != IntPtr.Zero) { LocalFree(sd); sd = IntPtr.Zero; }
                Log("server pipe ready security=user+SYSTEM label=Medium name=" + pipeName);

                while (true)
                {
                    if (!ConnectNamedPipe(handle, IntPtr.Zero))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != ErrorPipeConnected && err != 0)
                        {
                            Log("server connect failed err=" + err + " => retry");
                            Thread.Sleep(500);
                            continue;
                        }
                    }

                    uint clientPid;
                    if (!GetNamedPipeClientProcessId(handle, out clientPid))
                    {
                        Log("server reject reason=no_client_pid err=" + Marshal.GetLastWin32Error());
                        DisconnectNamedPipe(handle);
                        continue;
                    }

                    string why = ValidateClient(clientPid, expectedSid, expectedSession);
                    if (why != null)
                    {
                        Log("server reject client_pid=" + clientPid + " reason=" + why);
                        DisconnectNamedPipe(handle);
                        continue;
                    }

                    Log("server accepted client_pid=" + clientPid);
                    Serve(handle, clientPid);
                    DisconnectNamedPipe(handle);
                }
            }
            catch (Exception ex)
            {
                Log("server error " + ex);
                return 6;
            }
            finally
            {
                if (sd != IntPtr.Zero) LocalFree(sd);
                if (handle != INVALID_HANDLE_VALUE) CloseHandle(handle);
            }
        }

        private static void Serve(IntPtr handle, uint clientPid)
        {
            using (var pipe = new FileStream(new SafeFileHandle(handle, false), FileAccess.ReadWrite))
            {
                var header = new byte[24];
                var reply = new byte[4];
                while (true)
                {
                    int read = ReadExact(pipe, header);
                    if (read <= 0) { Log("server client disconnected pid=" + clientPid); return; }
                    if (read != header.Length) { Log("server bad frame len=" + read); return; }

                    int op = BitConverter.ToInt32(header, 0);
                    long hwndRaw = BitConverter.ToInt64(header, 4);
                    int x = BitConverter.ToInt32(header, 12);
                    int y = BitConverter.ToInt32(header, 16);
                    int result = Execute(op, new IntPtr(hwndRaw), x, y);
                    Buffer.BlockCopy(BitConverter.GetBytes(result), 0, reply, 0, 4);
                    pipe.Write(reply, 0, 4);
                    pipe.Flush();
                }
            }
        }

        private static int ReadExact(Stream s, byte[] buf)
        {
            try
            {
                int total = 0;
                while (total < buf.Length)
                {
                    int n = s.Read(buf, total, buf.Length - total);
                    if (n <= 0) return total;
                    total += n;
                }
                return total;
            }
            catch (Exception ex)
            {
                Log("server read error=" + ex.Message);
                return 0;
            }
        }

        private static int Execute(int op, IntPtr hwnd, int x, int y)
        {
            if (op < OpMinimize || op > OpActivate) { Log("exec reject op=" + op); return -1; }
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            {
                Log("exec reject invalid hwnd=0x" + hwnd.ToInt64().ToString("X"));
                return -2;
            }

            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || pid == Environment.ProcessId) { Log("exec reject pid=" + pid); return -3; }

            bool ok;
            switch (op)
            {
                case OpMinimize: ok = ShowWindow(hwnd, 6 /* SW_MINIMIZE */); break;
                case OpRestore: ok = ShowWindow(hwnd, 9 /* SW_RESTORE */); break;
                case OpClose: ok = PostMessageW(hwnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero); break;
                default:
                    ShowWindow(hwnd, 9 /* SW_RESTORE */);
                    ok = SetForegroundWindow(hwnd);
                    break;
            }
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            Log("exec op=" + op + " hwnd=0x" + hwnd.ToInt64().ToString("X") +
                " pid=" + pid + " ok=" + ok + " err=" + err + " x=" + x + " y=" + y);
            return ok ? 0 : -100 - err;
        }

        /// <summary>
        /// 客户端校验：session + SID + 可执行文件必须是本程序自身 + 文件版本一致。
        /// 只校验 SID 是不够的——同用户的任何进程（脚本、恶意程序）都能冒充客户端。
        ///
        /// 注意：会话内助手的进程身份是 SYSTEM，所以“期望 SID”不能取自己的令牌，
        /// 必须是该会话登录用户的 SID（由 broker 传进来、再对客户端逐个比对）。
        /// </summary>
        private static string ValidateClient(uint clientPid, string expectedSid, uint? expectedSession)
        {
            try
            {
                uint session;
                if (!ProcessIdToSessionId(clientPid, out session)) return "session_query_failed";
                uint mySession;
                ProcessIdToSessionId((uint)Environment.ProcessId, out mySession);
                if (session != mySession) return "session client=" + session + " self=" + mySession;
                if (expectedSession.HasValue && session != expectedSession.Value)
                    return "session client=" + session + " expected=" + expectedSession.Value;

                string clientSid = TryGetProcessSid(clientPid);
                string mySid = string.IsNullOrEmpty(expectedSid)
                    ? WindowsIdentity.GetCurrent().User.Value
                    : expectedSid;
                if (clientSid == null) return "sid_query_failed";
                if (!string.Equals(clientSid, mySid, StringComparison.OrdinalIgnoreCase))
                    return "sid_mismatch client=" + clientSid + " expected=" + mySid;

                string image = TryGetImagePath(clientPid);
                if (image == null) return "image_query_failed";
                string self = Environment.ProcessPath;
                if (string.IsNullOrEmpty(self)) return "self_path_missing";
                if (!string.Equals(Path.GetFullPath(image), Path.GetFullPath(self), StringComparison.OrdinalIgnoreCase))
                    return "image_mismatch client=\"" + image + "\"";

                string cv = SafeFileVersion(image);
                string sv = SafeFileVersion(self);
                if (!string.Equals(cv, sv, StringComparison.OrdinalIgnoreCase))
                    return "version_mismatch client=" + cv + " self=" + sv;
                return null;
            }
            catch (Exception ex) { return "validate_error:" + ex.Message; }
        }

        private static string SafeFileVersion(string path)
        {
            try { return FileVersionInfo.GetVersionInfo(path).FileVersion; }
            catch { return "unknown"; }
        }

        private static string TryGetImagePath(uint pid)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
                if (h == IntPtr.Zero) return null;
                var sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                if (!QueryFullProcessImageNameW(h, 0, sb, ref size)) return null;
                return sb.ToString(0, (int)size);
            }
            finally
            {
                if (h != IntPtr.Zero) CloseHandle(h);
            }
        }

        private static string TryGetProcessSid(uint pid)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                h = OpenProcess(0x1000, false, pid);
                if (h == IntPtr.Zero) return null;
                return ProcessSidOf(h);
            }
            finally
            {
                if (h != IntPtr.Zero) CloseHandle(h);
            }
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr info, int len, out int retLen);

        private static string ProcessSidOf(IntPtr process)
        {
            IntPtr token = IntPtr.Zero;
            IntPtr buf = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out token)) return null;
                int len;
                GetTokenInformation(token, 1 /* TokenUser */, IntPtr.Zero, 0, out len);
                if (len <= 0) return null;
                buf = Marshal.AllocHGlobal(len);
                if (!GetTokenInformation(token, 1, buf, len, out len)) return null;
                IntPtr sid = Marshal.ReadIntPtr(buf);
                return new SecurityIdentifier(sid).Value;
            }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }

        /// <summary>
        /// 管道安全描述符：DACL 只给 SYSTEM / Administrators / 当前用户；
        /// 完整性标签强制为 Medium，否则 High IL 的助手创建的管道会挡住 Medium IL 主程序写入。
        /// </summary>
        private static IntPtr BuildPipeSecurityDescriptor(string sid)
        {
            string sddl = "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;" + sid + ")S:(ML;;NW;;;ME)";
            IntPtr sd;
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out sd, IntPtr.Zero))
            {
                Log("server sddl failed err=" + Marshal.GetLastWin32Error() + " sddl=" + sddl);
                return IntPtr.Zero;
            }
            Log("server sddl=" + sddl);
            return sd;
        }

        private static string SafeSid()
        {
            try { return WindowsIdentity.GetCurrent().User.Value; }
            catch { return "unknown"; }
        }

        private static bool IsElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private static string SafeUser()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return id.Name;
            }
            catch { return "unknown"; }
        }

        private static void Log(string line)
        {
            try
            {
                Directory.CreateDirectory(LogStore.Root);
                File.AppendAllText(LogStore.PathFor("helper"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
