using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 提权助手的“一次授权、长期有效”注册（PowerToys 模型）。
    ///
    /// 任务 XML 不当文件随 MSI 安装（旧方案的 XML 组件没被 Feature 收录，装完文件不存在，
    /// schtasks /Create /XML 必败，用户看到的就是“登录任务缺失，需要重装”）：
    ///   · XML 作为内嵌资源编进 exe，注册时取真实 exe 路径生成，重装到别的目录也不会指向旧路径；
    ///   · 安装期 CA 直接调 exe --register-helper-task（WinUI 初始化前早退，SYSTEM 会话 0 能跑），
    ///     结果由 AppendCaOut 追加到 %ProgramData%\SurfaceXiaoBaiTiao\logs\ca-register.out；
    ///   · 注册后立刻 /Query /XML 回读，解析 RunLevel / LogonType / UserId(GroupId) / Command，
    ///     不一致就记 ELEV task verify MISMATCH；
    ///   · 设置页的“重新注册管理员助手”走同一条注册路径（runas 提权后调同一个入口）。
    ///
    /// 任务名放在根目录（\SurfaceXiaoBaiTiao-ElevatedHelper）：schtasks /Create 不会自动建子文件夹，
    /// 放在子目录里会因“路径不存在”直接失败。
    /// </summary>
    internal static class ElevationHelperTask
    {
        public const string TaskName = "SurfaceXiaoBaiTiao-ElevatedHelper";
        public const string TaskPath = @"\" + TaskName;
        /// <summary>旧版入口（以助手自身身份常驻），保留用于管理员账户的 HighestAvailable 场景。</summary>
        public const string ServerArgument = "--elevated-helper-server";
        public const string BrokerArgument = HelperBroker.BrokerArgument;

        private const string XmlResource = "HomeIndicatorWinUI.ElevatedHelperTask.xml";
        private const string XmlFileName = "ElevatedHelperTask.xml";
        private const string LegacyTaskPath = @"\SurfaceXiaoBaiTiao\ElevatedHelper";

        private static string _lastError;
        private static string _lastOutput;
        private static bool? _exists;
        private static long _existsAt;

        /// <summary>最近一次注册失败的原因（设置页直接显示）。</summary>
        public static string LastError { get { return _lastError; } }

        /// <summary>设置页按钮点一次的结果：提权子进程的退出码、输出与安装期 CA 输出。</summary>
        public sealed class RegisterAttempt
        {
            public int ExitCode;
            public bool Elevated;
            public bool UserCanceled;
            /// <summary>当前账户根本不是管理员：runas 只会要求别人（管理员）的凭据，普通用户手上没有。</summary>
            public bool StandardUser;
            public string Reason;
            public string Detail;
            public string CaOut;
            public string LogPath;
            public bool Ok { get { return ExitCode == 0 && !UserCanceled; } }
        }

        public static string LogDir { get { return LogStore.Root; } }

        public static string LogPath { get { return LogStore.PathFor("install"); } }
        public static string CaOutPath { get { return LogStore.CaOutPath; } }
        public static string RegisteredXmlPath { get { return LogStore.RegisteredXmlPath; } }

        public static int Register()
        {
            _lastError = null;
            Log("ELEV task register start task=" + TaskPath +
                " exe=\"" + (Environment.ProcessPath ?? "(null)") + "\"" +
                " session=" + SafeSession() + " is_system=" + SafeIsSystem() +
                " user=" + SafeUser() + " elevated=" + SafeElevated() +
                " interactive_user_sid=" + (TokenTools.InteractiveUserSid() ?? "(null)"));

            // 共享日志目录由这里（安装期 SYSTEM / 提权管理员）建好并收紧 ACL，
            // 之后普通用户的主程序才能往里写。
            try { Directory.CreateDirectory(LogDir); LogStore.EnsureAcl(LogDir); } catch { }

            string exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return Fail("exe_missing path=" + (exe ?? "(null)"), 2);

            string xml;
            try { xml = BuildXml(exe); }
            catch (Exception ex) { return Fail("xml_build err=" + ex.GetType().Name + ":" + ex.Message, 6); }

            // XML 绝不能落在普通用户可写的目录里再交给提权上下文的 schtasks：
            // %ProgramData% 下自建的目录属于“创建者可写”，普通用户可以偷换 <Command>，
            // 提权注册就会变成任意命令以管理员权限注册（本地提权）。
            // 这里写进随机命名的私有临时目录（ACL 只留 SYSTEM / Administrators / 当前身份），
            // 写完哈希回读比对一致后才交给 schtasks，用完即删。
            string workDir = Path.Combine(Path.GetTempPath(),
                "SurfaceXiaoBaiTiao-task-" + Guid.NewGuid().ToString("N"));
            string usedXml = Path.Combine(workDir, XmlFileName);
            try
            {
                Directory.CreateDirectory(workDir);
                LockdownDir(workDir);
                // schtasks 只认 UTF-16 带 BOM 的 XML：GetBytes 不含 BOM，
                // 必须手动拼 preamble，否则报“任务 XML 格式错误 (1,2) 一个根元素”。
                var enc = new UnicodeEncoding(false, true);
                byte[] body = enc.GetBytes(xml);
                byte[] preamble = enc.GetPreamble();
                byte[] bytes = new byte[preamble.Length + body.Length];
                Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
                Buffer.BlockCopy(body, 0, bytes, preamble.Length, body.Length);
                File.WriteAllBytes(usedXml, bytes);
                if (!BytesEqual(bytes, File.ReadAllBytes(usedXml)))
                    return Fail("xml_verify_mismatch path=" + usedXml, 6);
            }
            catch (Exception ex) { return Fail("xml_write err=" + ex.Message, 6); }
            Log("ELEV task xml path=" + usedXml + " bytes=" + new FileInfo(usedXml).Length + " private=1");

            int exit;
            string output;
            string err = RunCaptured("schtasks.exe",
                "/Create /TN \"" + TaskPath + "\" /XML \"" + usedXml + "\" /F", 30000, out exit, out output);
            _lastOutput = output;
            Log("ELEV task create exit=" + exit + " out=" + OneLine(output));
            // XML 已被 schtasks 消费，私有目录用完即删（失败无所谓，目录是随机私有的）。
            try { File.Delete(usedXml); Directory.Delete(workDir); } catch { }
            if (err != null) return Fail("schtasks_create " + err, 5);

            GrantTaskRead();
            int verify = Verify(exe);
            _exists = null;
            if (verify != 0) return verify;

            // 安装发生在“登录之后”，LogonTrigger 不会再触发：这里主动启动一次 broker。
            int rexit;
            string rout;
            RunCaptured("schtasks.exe", "/Run /TN \"" + TaskPath + "\"", 15000, out rexit, out rout);
            Log("ELEV task run-on-demand exit=" + rexit + " out=" + OneLine(rout));

            Log("ELEV task register ok method=xml task=" + TaskPath +
                " principal=SYSTEM runlevel=HighestAvailable arg=" + BrokerArgument +
                " xml=" + usedXml);
            return 0;
        }

        /// <summary>
        /// 任务主体固定为 SYSTEM，注册时必须用 TASK_LOGON_SERVICE_ACCOUNT（5）。
        ///
        /// 为什么不再是“注册者本人 / Administrators 组”：对普通用户来说，
        /// HighestAvailable 拿到的只是他自己的 Medium 令牌，等于没有提权；
        /// 越肩提权时“当前用户”又变成了被输入凭据的那个管理员，任务反而注册到别人名下、
        /// 只在那个管理员登录时才跑。唯一对普通用户成立的特权来源，是安装时那一次管理员授权
        /// （MSI 的 CA 以 SYSTEM 注册的系统任务）。
        ///
        /// ACL：SYSTEM / Administrators 完全控制；当前交互用户只读（能查询状态，不能改定义、不能运行）。
        /// 不授 AU / Everyone，避免任意账户改任务定义或手动运行。
        /// </summary>
        private static void GrantTaskRead()
        {
            try
            {
                object service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                dynamic svc = service;
                svc.Connect(Type.Missing, Type.Missing, Type.Missing, Type.Missing);
                dynamic root = svc.GetFolder(@"\");
                dynamic def = root.GetTask(TaskPath).Definition;

                // 读权限只授给“当前交互用户”，不授 AU / Everyone：
                // 注册发生在安装期 SYSTEM 或管理员越肩提权时，这两种身份都不能用环境变量代表真正的
                // 桌面用户，必须从会话里取（WTSQueryUserToken / explorer.exe 的令牌）。
                string userSid = TokenTools.InteractiveUserSid();
                string sddl = "D:P(A;;GA;;;SY)(A;;GA;;;BA)" +
                    (string.IsNullOrEmpty(userSid) ? "" : "(A;;GR;;;" + userSid + ")");
                // 6 = 创建或更新；5 = TASK_LOGON_SERVICE_ACCOUNT；password 必须 null（VT_NULL）。
                root.RegisterTaskDefinition(TaskName, def, 6, "SYSTEM", null, 5, sddl);
                Log("ELEV task sd grant principal=SYSTEM logon=ServiceAccount acl=SY+BA+" +
                    (string.IsNullOrEmpty(userSid) ? "none" : userSid + "(read)"));
            }
            catch (Exception ex) { Log("ELEV task sd grant failed hr=" + ex.HResult.ToString("X8")); }
        }

        public static int Unregister()
        {
            _lastError = null;
            Log("ELEV task unregister start task=" + TaskPath);

            // 先 /End：broker 与它用 Job 拉起的会话内助手会一起退出，避免卸载后残留 SYSTEM 进程。
            int eexit;
            string eout;
            RunCaptured("schtasks.exe", "/End /TN \"" + TaskPath + "\"", 15000, out eexit, out eout);
            Log("ELEV task end exit=" + eexit + " out=" + OneLine(eout));

            int exit;
            string output;
            string err = RunCaptured("schtasks.exe",
                "/Delete /TN \"" + TaskPath + "\" /F", 20000, out exit, out output);
            Log("ELEV task delete exit=" + exit + " out=" + OneLine(output));

            // 早期 Beta 15 的目录式任务（如果曾被手工创建过）一并清掉，失败不影响卸载。
            int lexit;
            string lout;
            RunCaptured("schtasks.exe",
                "/Delete /TN \"" + LegacyTaskPath + "\" /F", 10000, out lexit, out lout);

            _exists = null;
            if (err != null && exit != 0 && !LooksLikeMissing(output))
                return Fail("schtasks_delete " + err, 1);

            Log("ELEV task unregister ok task=" + TaskPath);
            return 0;
        }

        /// <summary>
        /// 交互式注册：只有“当前账户本身是管理员”这一条路能走。
        /// 普通用户即使在 UAC 里输了管理员凭据，提权后跑的是那个管理员账户（越肩提权），
        /// 不是发起请求的普通用户——所以不可能通过“点一下授权”把助手装到普通用户名下。
        /// </summary>
        public static RegisterAttempt RegisterInteractive()
        {
            var a = new RegisterAttempt { LogPath = LogPath };
            _lastError = null;
            _lastOutput = null;
            a.CaOut = ReadCaOut();
            a.Elevated = SafeElevated();

            if (a.Elevated)
            {
                a.ExitCode = Register();
                a.Reason = _lastError;
                a.Detail = _lastOutput;
                a.CaOut = ReadCaOut();
                return a;
            }

            // 关键分流：不是管理员组成员 → 不要弹 UAC（弹出的框只会要求“管理员账户”的凭据）。
            if (!TokenTools.InAdminGroup)
            {
                a.StandardUser = true;
                a.ExitCode = 1;
                a.Reason = "当前是普通用户账户：管理员助手由安装程序以系统任务注册，所有账户共用，日常不需要任何操作；" +
                    "如果它缺失，请让管理员用安装包“修复”一次。";
                Log("ELEV ui relaunch skipped reason=standard_user in_admin_group=false");
                return a;
            }

            string exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                a.ExitCode = 2;
                a.Reason = "找不到当前 exe，无法以管理员身份重新启动";
                Log("ELEV ui relaunch exe_missing path=" + (exe ?? "(null)"));
                return a;
            }

            // 提权子进程无法重定向 stdout，所以把结果写进父进程指定的临时文件再回读。
            string resultFile = Path.Combine(Path.GetTempPath(),
                "SurfaceXiaoBaiTiao-register-" + Guid.NewGuid().ToString("N") + ".txt");
            Log("ELEV ui relaunch verb=runas exe=\"" + exe + "\" result=" + resultFile);
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "--register-helper-task --result-file \"" + resultFile + "\"",
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = AppContext.BaseDirectory,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        a.ExitCode = 2;
                        a.Reason = "提权进程启动失败（Process.Start 返回 null）";
                        return a;
                    }
                    if (!p.WaitForExit(180000))
                    {
                        try { p.Kill(); } catch { }
                        a.ExitCode = -2;
                        a.Reason = "提权注册进程 180 秒未结束，已终止";
                        return a;
                    }
                    a.ExitCode = p.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                // 1223 = ERROR_CANCELLED：用户在 UAC 里点了“否”，不是注册失败。
                int err = ex.NativeErrorCode;
                if (err == 1223)
                {
                    a.UserCanceled = true;
                    a.ExitCode = 0;
                    a.Reason = "你取消了管理员授权（Windows 返回 1223），登录任务没有改动。";
                    Log("ELEV ui relaunch canceled err=1223");
                }
                else
                {
                    a.ExitCode = err;
                    a.Reason = "无法以管理员身份启动（错误 " + err + "）：" + ex.Message;
                    Log("ELEV ui relaunch failed err=" + err + " msg=" + ex.Message);
                }
                return a;
            }
            catch (Exception ex)
            {
                a.ExitCode = 1;
                a.Reason = "提权重启异常：" + ex.GetType().Name + " " + ex.Message;
                Log("ELEV ui relaunch exception " + ex);
                return a;
            }

            ReadResultFile(resultFile, a);
            try { File.Delete(resultFile); } catch { }
            a.CaOut = ReadCaOut();
            if (a.ExitCode != 0 && string.IsNullOrEmpty(a.Reason))
                a.Reason = "提权子进程退出码 " + a.ExitCode;
            Log("ELEV ui relaunch done exit=" + a.ExitCode +
                " canceled=" + a.UserCanceled + " reason=" + OneLine(a.Reason ?? ""));
            return a;
        }

        /// <summary>提权子进程入口：注册并把 exit / 错误 / 完整输出写回父进程。</summary>
        public static int RegisterForUi(string resultFile)
        {
            int code = Register();
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("exit=" + code);
                sb.AppendLine("error=" + Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(_lastError ?? "")));
                sb.AppendLine("detail=" + Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(_lastOutput ?? "")));
                File.WriteAllText(resultFile, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log("ELEV ui result_write failed err=" + ex.Message);
            }
            return code;
        }

        /// <summary>
        /// 安装期 CA 的注册结果：往 ca-register.out 追加一行“REGISTER OK / FAIL + 原因”，
        /// 回答“安装时到底注册上没有”——失败必须有痕迹，而且和成功写在同一个文件里。
        /// </summary>
        public static void AppendCaOut(int exitCode)
        {
            try
            {
                Directory.CreateDirectory(LogDir);
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " +
                    (exitCode == 0
                        ? "REGISTER OK task=" + TaskPath
                        : "REGISTER FAIL exit=" + exitCode + " reason=" + (_lastError ?? "(none)")) +
                    Environment.NewLine;
                File.AppendAllText(CaOutPath, line, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void ReadResultFile(string path, RegisterAttempt a)
        {
            try
            {
                if (!File.Exists(path)) return;
                foreach (string raw in File.ReadAllLines(path))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq);
                    string v = raw.Substring(eq + 1);
                    if (k == "error")
                        a.Reason = Encoding.UTF8.GetString(Convert.FromBase64String(v));
                    else if (k == "detail")
                        a.Detail = Encoding.UTF8.GetString(Convert.FromBase64String(v));
                }
            }
            catch (Exception ex) { Log("ELEV ui result_read failed err=" + ex.Message); }
        }

        /// <summary>
        /// 读安装期 CA 的原始输出：null=文件不存在（CA 没执行），""=文件是空的（CA 没写入）。
        /// 有内容时只取末尾几行，避免把整段日志塞进设置页。
        /// </summary>
        public static string ReadCaOut()
        {
            try
            {
                if (!File.Exists(CaOutPath)) return null;
                string text = File.ReadAllText(CaOutPath).Replace("\r", "").TrimEnd('\n');
                if (text.Trim().Length == 0) return "";
                string[] lines = text.Split('\n');
                int start = Math.Max(0, lines.Length - 8);
                var sb = new StringBuilder();
                for (int i = start; i < lines.Length; i++)
                {
                    if (lines[i].Trim().Length == 0) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(lines[i].Trim());
                }
                return sb.ToString();
            }
            catch (Exception ex) { return "读取 ca-register.out 失败：" + ex.Message; }
        }

        public static bool IsElevated() { return SafeElevated(); }

        /// <summary>注册后回读一次任务定义，逐项比对；不一致必须留 MISMATCH。</summary>
        private static int Verify(string exe)
        {
            string temp = Path.Combine(LogDir, "task-registered.tmp");
            int exit;
            string output;
            string err = RunCaptured("cmd.exe",
                "/C schtasks.exe /Query /TN \"" + TaskPath + "\" /XML > \"" + temp + "\" 2>&1", 15000, out exit, out output);
            if (err != null)
                return Fail("verify_query " + err, 7);

            string xml = ReadXmlText(temp);
            try { File.WriteAllText(RegisteredXmlPath, xml, new UTF8Encoding(false)); } catch { }
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }

            string runLevel = Tag(xml, "RunLevel");
            string logon = Tag(xml, "LogonType");
            string user = Tag(xml, "UserId");
            string group = Tag(xml, "GroupId");
            string command = Tag(xml, "Command");
            string arguments = Tag(xml, "Arguments");

            Log("ELEV task verify runlevel=" + (runLevel ?? "(null)") +
                " logontype=" + (logon ?? "(null)") +
                " user=" + (user ?? "-") + " group=" + (group ?? "-") +
                " command=\"" + (command ?? "(null)") + "\"" +
                " args=\"" + (arguments ?? "(null)") + "\"");

            if (string.IsNullOrEmpty(runLevel) && string.IsNullOrEmpty(group) && string.IsNullOrEmpty(command))
                return Fail("verify_query_unreadable exit=" + exit + " out=" + OneLine(output), 7);

            string mismatch = null;
            if (!Eq(runLevel, "HighestAvailable")) mismatch = "runlevel=" + runLevel;
            else if (!Eq(command, exe)) mismatch = "command=" + command;
            else if (!string.IsNullOrEmpty(group)) mismatch = "group=" + group + " (expect SYSTEM)";
            else if (string.IsNullOrEmpty(user)) mismatch = "principal=empty";
            else if (!Eq(user, "S-1-5-18") && !Eq(user, "SYSTEM"))
                mismatch = "user=" + user + " (expect SYSTEM)";
            else if (arguments == null || arguments.IndexOf(BrokerArgument, StringComparison.OrdinalIgnoreCase) < 0)
                mismatch = "args=" + (arguments ?? "(null)");

            if (mismatch != null)
            {
                Log("ELEV task verify MISMATCH " + mismatch + " expect_runlevel=HighestAvailable expect_command=\"" +
                    exe + "\" xml=" + RegisteredXmlPath);
                _lastError = "任务已创建但参数不一致（" + mismatch + "）";
                return 8;
            }

            Log("ELEV task verify ok task=" + TaskPath + " file=" + RegisteredXmlPath);
            return 0;
        }

        private static string BuildXml(string exe)
        {
            string raw = null;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(XmlResource))
                {
                    if (s != null)
                    {
                        using (var r = new StreamReader(s, Encoding.UTF8, true))
                            raw = r.ReadToEnd();
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(raw))
            {
                Log("ELEV task xml resource_missing name=" + XmlResource + " => builtin");
                raw = BuiltinXml();
            }

            // 任务里的可执行文件必须是“这次运行的程序”，否则重装到别的目录后任务指向旧路径。
            string replaced = Regex.Replace(raw, "<Command>.*?</Command>",
                "<Command>" + Escape(exe) + "</Command>", RegexOptions.Singleline);

            // 主体固定 SYSTEM：不依赖“谁点的按钮”，也不依赖谁登录。
            // （越肩提权时当前身份会变成被输入凭据的管理员，按身份注册必然注册错人。）
            // 注意：任务 XML 的 LogonType 枚举里没有 ServiceAccount，SYSTEM 主体必须省略它，
            // 否则 schtasks 会报“LogonType 超出范围的值”。
            string principals = "<Principals><Principal id=\"Author\">" +
                "<UserId>S-1-5-18</UserId>" +
                "<RunLevel>HighestAvailable</RunLevel></Principal></Principals>";
            replaced = Regex.Replace(replaced, "<Principals>.*?</Principals>",
                principals, RegexOptions.Singleline);

            // 动作固定指向 broker；真正的会话内助手由 broker 按会话拉起。
            replaced = Regex.Replace(replaced, "<Arguments>.*?</Arguments>",
                "<Arguments>" + BrokerArgument + "</Arguments>", RegexOptions.Singleline);

            return replaced;
        }

        private static string BuiltinXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>" +
                "<Task version=\"1.4\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<RegistrationInfo><Author>Surface XiaoBaiTiao</Author></RegistrationInfo>" +
                "<Triggers><BootTrigger><Enabled>true</Enabled><Delay>PT20S</Delay></BootTrigger>" +
                "<LogonTrigger><Enabled>true</Enabled><Delay>PT10S</Delay></LogonTrigger></Triggers>" +
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>" +
                "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
                "<AllowHardTerminate>true</AllowHardTerminate>" +
                "<StartWhenAvailable>false</StartWhenAvailable>" +
                "<RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>" +
                "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled>" +
                "<RunOnlyIfIdle>false</RunOnlyIfIdle><ExecutionTimeLimit>PT0S</ExecutionTimeLimit>" +
                "<RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure>" +
                "</Settings>" +
                "<Principals><Principal id=\"Author\"><UserId>S-1-5-18</UserId>" +
                "<RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                "<Actions Context=\"Author\"><Exec><Command>__EXE__</Command>" +
                "<Arguments>" + BrokerArgument + "</Arguments></Exec></Actions></Task>";
        }

        private static string ReadXmlText(string path)
        {
            try
            {
                byte[] b = File.ReadAllBytes(path);
                if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
                if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
                if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
                string utf8 = Encoding.UTF8.GetString(b);
                if (utf8.IndexOf('\0') >= 0) return Encoding.Unicode.GetString(b);
                return utf8;
            }
            catch (Exception ex) { return "read_failed:" + ex.Message; }
        }

        private static string Tag(string xml, string name)
        {
            if (string.IsNullOrEmpty(xml)) return null;
            Match m = Regex.Match(xml, "<" + name + ">(.*?)</" + name + ">", RegexOptions.Singleline);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        private static bool Eq(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static string Escape(string s)
        {
            return (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>
        /// 把目录 ACL 收紧到 SYSTEM / Administrators / 当前身份并关掉继承，
        /// 保证“写入方与 schtasks 读取方之间”的 XML 不可被普通用户偷换。
        /// </summary>
        private static void LockdownDir(string dir)
        {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            acl.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            SecurityIdentifier me = WindowsIdentity.GetCurrent().User;
            if (me != null)
                acl.AddAccessRule(new FileSystemAccessRule(
                    me, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(dir).SetAccessControl(acl);
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>注册/卸载后让 <see cref="Exists"/> 的缓存立刻失效。</summary>
        public static void Invalidate()
        {
            _exists = null;
        }

        /// <summary>任务是否已注册（设置页状态用；结果缓存 3 秒，避免频繁 COM 调用）。</summary>
        public static bool Exists()
        {
            long now = Environment.TickCount64;
            if (_exists.HasValue && now - _existsAt < 3000) return _exists.Value;
            bool ok = false;
            try
            {
                object service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                dynamic svc = service;
                svc.Connect(Type.Missing, Type.Missing, Type.Missing, Type.Missing);
                dynamic root = svc.GetFolder(@"\");
                dynamic task = root.GetTask(TaskName);
                ok = task != null;
            }
            catch (Exception ex)
            {
                // 只有“确定不存在”才算缺失。SYSTEM 注册的任务默认不给普通用户读，
                // 查询会以“拒绝访问 (0x80070005)”失败——那说明任务在，只是读不了，按存在算；
                // 不这样区分，设置页会永远谎报“登录任务缺失”。
                int hr = ex.HResult;
                ok = hr != unchecked((int)0x80070002) && hr != unchecked((int)0x8004130F);
            }
            _exists = ok;
            _existsAt = now;
            return ok;
        }

        /// <summary>
        /// 每次启动第一行就写：用来回答“MSI 的 CA 到底有没有把 exe 拉起来”。
        /// 写 ProgramData（SYSTEM 与普通用户都可建目录），失败静默。
        /// </summary>
        public static void WriteBootTrace(string[] args)
        {
            try
            {
                Directory.CreateDirectory(LogDir);
                string path = LogStore.PathFor("ca-boot");
                try
                {
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                }
                catch { }

                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                    " boot args=[" + string.Join(" ", args ?? Array.Empty<string>()) + "]" +
                    " exe=" + (Environment.ProcessPath ?? "(null)") +
                    " pid=" + Environment.ProcessId +
                    " session=" + SafeSession() +
                    " is_system=" + SafeIsSystem() +
                    " user=" + SafeUser() +
                    " elevated=" + SafeElevated() +
                    " identity=" + LogStore.Role +
                    Environment.NewLine;
                File.AppendAllText(path, line, new UTF8Encoding(false));
            }
            catch { }
        }

        private static int Fail(string reason, int code)
        {
            _lastError = reason;
            Log("ELEV task register failed code=" + code + " reason=" + reason);
            return code;
        }

        private static bool LooksLikeMissing(string output)
        {
            if (string.IsNullOrEmpty(output)) return false;
            return output.IndexOf("cannot find", StringComparison.OrdinalIgnoreCase) >= 0
                || output.IndexOf("找不到", StringComparison.Ordinal) >= 0
                || output.IndexOf("does not exist", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>跑一个工具并完整捕获 stdout+stderr；err 为 null 表示退出码 0。</summary>
        private static string RunCaptured(string file, string args, int timeoutMs, out int exit, out string output)
        {
            exit = -1;
            output = "";
            try
            {
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return "Process.Start_returned_null";
                    output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        exit = -2;
                        return "timeout_ms=" + timeoutMs;
                    }
                    exit = p.ExitCode;
                    if (exit != 0) return "exit=" + exit + " out=" + OneLine(output);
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
            return s.Length > 600 ? s.Substring(0, 600) : s;
        }

        private static string SafeUser()
        {
            try { return WindowsIdentity.GetCurrent().Name; } catch { return "unknown"; }
        }

        private static bool SafeIsSystem()
        {
            try { return WindowsIdentity.GetCurrent().IsSystem; } catch { return false; }
        }

        private static int SafeSession()
        {
            try { return Process.GetCurrentProcess().SessionId; } catch { return -1; }
        }

        private static bool SafeElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private static void Log(string msg)
        {
            // 唯一日志根（ProgramData）：安装期 SYSTEM、提权管理员、普通用户都写同一处，
            // 文件名后缀区分身份，不再出现“AppData 一份、ProgramData 一份”。
            try
            {
                Directory.CreateDirectory(LogDir);
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
