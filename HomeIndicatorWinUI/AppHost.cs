using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SurfaceXiaoBaiTiao;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace HomeIndicatorWinUI
{
    public sealed class AppHost
    {
        private readonly DispatcherQueue _queue;
        private DispatcherTimer _fsTimer;
        private DispatcherTimer _dockTimer;
        private DispatcherTimer _powerTimer;
        private bool _powerSaver;
        public bool PowerSaverActive { get { return _powerSaver; } }
        public string PowerStatusText = "电源状态未读取";
        private bool _lastFullscreen;
        private string _lastDockKey = "";
        private string _lastTabletSig = "";
        private bool _tabletMode;
        private long _lastTabletCheck;
        // 运行期窗口自检：每 30 秒核对一次自己的窗口有没有被系统挪走/多出残影。
        private long _lastAuditMs = Environment.TickCount64;
        private long _lastAuditLogMs;

        // 效率模式（EcoQoS）
        private DispatcherTimer _ecoTimer;
        private bool _ecoSupported = true;
        private bool _ecoReady;
        private bool _ecoProcessOn;
        private long _ecoResumeAt;
        public string EcoQosStatusText = "效率模式：未初始化";

        // 首次运行 / 开机自启
        private bool _firstRun;
        private bool _autostartLaunch;
        private bool _markFirstRunOnReady;
        private bool _firstRunMarked;
        public string AutoStartStatusText = "";

        // 假死自愈
        private DispatcherTimer _watchdogHeartbeat;
        public string WatchdogStatusText = "";

        public Config Cfg;
        public ActionExecutor Executor = new ActionExecutor();
        public List<LayeredIndicatorHost> Windows = new List<LayeredIndicatorHost>();
        public SettingsWindow Settings;

        public string BaseDir = AppContext.BaseDirectory;
        /// <summary>用户数据目录：%LOCALAPPDATA%\SurfaceHomeIndicator。安装目录（Program Files）只读，不能往那里写配置和日志。</summary>
        public string DataDir;
        public string ConfigPath;
        public string LogPath;

        public AppHost(DispatcherQueue queue)
        {
            _queue = queue;
        }

        public void Start()
        {
            DataDir = AppPaths.DataDir;
            string dataError = null;
            StartupTrace.Mark("host start dataDir=" + DataDir);
            try { Directory.CreateDirectory(DataDir); }
            catch (Exception ex)
            {
                // 不再退回安装目录：per-machine 后在 Program Files，普通用户写不了，
                // 只会把“日志写失败”放大成“冷启动直接起不来”。
                dataError = ex.Message;
            }
            ConfigPath = Path.Combine(DataDir, "config.ini");
            // 日志统一到 %ProgramData%\SurfaceXiaoBaiTiao\logs（唯一的日志根），
            // config.ini 仍留在本用户数据目录——那是配置，不是日志。
            LogPath = LogStore.PathFor("indicator");
            AppLog.Init(LogPath);
            int migrated = LogStore.MigrateLegacy();
            if (migrated > 0)
                AppLog.Write("LOGS migrated_legacy=" + migrated + " to=" + LogStore.Root);
            if (dataError != null)
            {
                AppLog.Write("APPDATA unwritable dataDir=" + DataDir + " error=" + dataError);
                StartupTrace.Mark("host dataDir unwritable error=" + dataError);
            }

            // 旧版本把 config.ini 放在安装目录；升级到 per-machine / 数据目录后先搬过来。
            MigrateLegacyConfig();

            // 先判断“配置是否存在”，再补文件：新建的配置会被写成 first_run=true。
            bool configExisted = File.Exists(ConfigPath);
            Config.WriteDefaultIfMissing(ConfigPath);
            Config.WriteDefaultsIfMissing(Path.Combine(DataDir, "config.default.ini"));
            Cfg = Config.Load(ConfigPath);
            _firstRun = !configExisted || Cfg.FirstRun;
            ElevationBroker.Allowed = Cfg.AllowElevation;
            AppLog.Write("HOST elevation allow=" + Cfg.AllowElevation);

            string[] args = Environment.GetCommandLineArgs();
            _autostartLaunch = Array.IndexOf(args, "--autostart") >= 0;
            // --backdrop=<auto|transparent|mica|acrylic|dark|solid> 覆盖 config.ini 的 [visual] backdrop
            string backdropArg = ArgValue(args, "--backdrop");
            if (!string.IsNullOrEmpty(backdropArg))
            {
                Cfg.BackdropMode = BackdropManager.Normalize(backdropArg);
                AppLog.Write("HOST backdrop override=" + backdropArg + " normalized=" + Cfg.BackdropMode);
            }
            AppLog.Write("HOST backdrop config=" + Cfg.BackdropMode + " force_solid=" + Cfg.ForceSolid);
            // --restarted 是假死自愈拉起的那一次：不是首次运行，不弹设置面板。
            // 若 first_run 标记还悬着，这里直接落地，避免重启循环里每次都弹窗。
            if (Array.IndexOf(args, "--restarted") >= 0)
            {
                _firstRun = false;
                if (Cfg.FirstRun) MarkFirstRunDone("restarted");
            }
            AppLog.Write("HOST startup first_run=" + _firstRun + " autostart=" + _autostartLaunch +
                         " config_existed=" + configExisted);

            // 启动时只做只读自检：记录 HKLM 自启项是否存在、本进程是否已提权。
            // 这里不申请提权、不建计划任务、不写 HKLM。
            ElevationTask.EnsureAtStartup(_autostartLaunch, Array.IndexOf(args, "--no-elevate") >= 0);
            AppLog.Write("HOST start config=" + ConfigPath +
                         " hover_ms=" + Cfg.HoverMs + " threshold=" + Cfg.SwipeThresholdDip +
                         " dock=" + Cfg.DockMode + " gapDip=" + Cfg.DockGapDip +
                         " fullscreen=" + Cfg.FullscreenMode);
            AppLog.Write("HOST bindings long_press=" + Cfg.LongPressBinding +
                         " swipe_up=" + Cfg.SwipeUpBinding + " hover=" + Cfg.HoverBinding +
                         " left=" + Cfg.SwipeLeftBinding + " right=" + Cfg.SwipeRightBinding +
                         " tap=" + Cfg.TapBinding + " double=" + Cfg.DoubleTapBinding +
                         " prtscn_system=" + ActionCatalog.PrtScnBehavior());
            AppLog.Write("HOST foreground at startup=" + Native.DescribeWindow(Native.GetForegroundWindow()));

            StartupTrace.Mark("host BuildWindows");
            BuildWindows();
            StartupTrace.Mark("host windows=" + Windows.Count);
            if (Windows.Count > 0)
            {
                TrayIcon.Install(Windows[0].Hwnd, OpenSettings, Cfg.TrayIcon);
            }
            StartFullscreenWatch();
            StartDockWatch();
            StartPowerWatch();
            StartShowWatch();   // 尺寸就绪后再显示，避免启动瞬间以旧尺寸闪一下
            InitEcoQos();
            StartWatchdog();
            AutoStart.RepairIfStale(_autostartLaunch);
            RefreshAutoStartStatus();
            StartupTrace.Mark("host ready");

            // --settings 是既有入口；--autostart 只用于开机静默启动，不弹任何窗口。
            if (Array.IndexOf(args, "--settings") >= 0) OpenSettings();

            if (_firstRun && !_autostartLaunch) StartFirstRunSettings();

            PointerRecorder.Configure(DataDir);
            HandleReplayArgs();
        }

        /// <summary>
        /// 把旧版本放在安装目录的 config.ini 复制到数据目录（只在新位置还没有配置时做一次）。
        /// 覆盖两种来源：同目录升级（旧 per-user 安装目录 = BaseDir），
        /// 以及 per-user → per-machine 升级后残留的 %LOCALAPPDATA%\Programs\SurfaceHomeIndicator。
        /// 旧日志不搬（体积不可控），新日志从数据目录开始记。
        /// </summary>
        private void MigrateLegacyConfig()
        {
            try
            {
                if (File.Exists(ConfigPath)) return;

                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string[] legacyDirs =
                {
                    BaseDir,
                    string.IsNullOrEmpty(local) ? null : Path.Combine(local, "Programs", "SurfaceHomeIndicator")
                };

                foreach (string dir in legacyDirs)
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    string oldCfg = Path.GetFullPath(Path.Combine(dir, "config.ini"));
                    string newCfg = Path.GetFullPath(ConfigPath);
                    if (string.Equals(oldCfg, newCfg, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!File.Exists(oldCfg)) continue;

                    File.Copy(oldCfg, newCfg, false);
                    AppLog.Write("CONFIG migrated from=" + oldCfg + " to=" + newCfg);

                    string oldDef = Path.Combine(dir, "config.default.ini");
                    string newDef = Path.Combine(DataDir, "config.default.ini");
                    if (File.Exists(oldDef) && !File.Exists(newDef))
                        File.Copy(oldDef, newDef, false);
                    return;
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("CONFIG migrate failed error=" + ex.Message);
            }
        }

        // ---------------- 首次运行 ----------------

        /// <summary>
        /// 首次运行：等条带落位后自动打开设置面板。
        /// 标记只在 SettingsWindow.Ready（窗口 + XAML + Frame 导航全部成功）之后写回，
        /// 因此打开失败或进程中途崩溃时，下次启动仍会再试。
        /// </summary>
        private void StartFirstRunSettings()
        {
            AppLog.Write("FIRST_RUN auto open settings scheduled");
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                _markFirstRunOnReady = true;
                if (Settings != null) { MarkFirstRunDone("already_open"); return; }
                OpenSettings();
            };
            t.Start();
        }

        private void MarkFirstRunDone(string how)
        {
            if (_firstRunMarked) return;
            _firstRunMarked = true;
            _markFirstRunOnReady = false;
            try
            {
                Cfg.FirstRun = false;
                Cfg.Save(ConfigPath);
                AppLog.Write("FIRST_RUN marked done how=" + how + " config=" + ConfigPath);
            }
            catch (Exception ex)
            {
                AppLog.Write("FIRST_RUN mark failed error=" + ex.Message);
            }
        }

        // ---------------- 假死自愈 ----------------

        /// <summary>
        /// UI 线程每 2 秒写一次心跳；判断由 Watchdog 的独立线程做。
        /// 心跳只在 UI 线程写，所以“心跳停了”就等于“UI 线程卡住了”。
        /// </summary>
        private void StartWatchdog()
        {
            if (!Cfg.WatchdogEnabled)
            {
                WatchdogStatusText = "卡住自动重启已关闭";
                AppLog.Write("WATCHDOG disabled by config");
                return;
            }

            string wlog = LogStore.PathFor("watchdog");
            string rlog = LogStore.PathFor("watchdog-restarts");
            // 用 Watchdog.NowMs（不含睡眠时长）与重启标记同源，睡眠后不会把旧标记误判成“未来时间”。
            int recent = Watchdog.RecentRestarts(rlog, Watchdog.NowMs(), 5 * 60 * 1000);
            if (recent >= 3)
            {
                // 已经在重启循环里：本次启动不再开启判活，避免“重启→再卡→再重启”无限循环。
                WatchdogStatusText = "5 分钟内已重启 " + recent + " 次，本次先不重启";
                AppLog.Write("WATCHDOG give_up at startup recent_restarts=" + recent);
                return;
            }

            Watchdog.Start(wlog, rlog, Cfg.WatchdogTimeoutMs);
            _watchdogHeartbeat = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
            _watchdogHeartbeat.Tick += (s, e) => Watchdog.Beat();
            _watchdogHeartbeat.Start();
            Watchdog.Beat();
            WatchdogStatusText = "卡住 " + (Cfg.WatchdogTimeoutMs / 1000) + " 秒后自动重启";
            AppLog.Write("WATCHDOG enabled timeout_ms=" + Cfg.WatchdogTimeoutMs +
                         " recent_restarts=" + recent + " log=" + wlog);
        }

        // ---------------- 效率模式（EcoQoS） ----------------

        private void InitEcoQos()
        {
            // 四个组成部分独立开关，供 A/B 实测定位；默认值写在 Config。
            EcoQos.ApplyIdlePriority = Cfg.EcoApplyIdlePriority;
            EcoQos.ApplyThrottle = Cfg.EcoApplyThrottle;
            EcoQos.BoostUiThread = Cfg.EcoUiTimeCritical;
            AppLog.Write("ECO components idle_priority=" + Cfg.EcoApplyIdlePriority +
                         " throttle=" + Cfg.EcoApplyThrottle +
                         " ui_time_critical=" + Cfg.EcoUiTimeCritical +
                         " hold_ms=" + Cfg.EcoHoldMs);

            // UI 线程显式写入“关闭效率模式”。这条线程同时承载指针输入处理、手势判定、
            // Visual 动画和 SetWindowPos，是唯一不能被降频的线程。
            int err;
            bool threadOk = EcoQos.SetCurrentThreadThrottle(false, out err);
            bool threadThrottled;
            int threadReadErr;
            bool threadRead = EcoQos.GetCurrentThreadThrottle(out threadThrottled, out threadReadErr);
            AppLog.Write("ECO ui_thread_exempt=" + threadOk + " err=" + err +
                         " readback=" + threadRead + " throttled=" + threadThrottled +
                         " read_err=" + threadReadErr);

            bool readOk = EcoQos.GetProcessThrottle(out bool on, out int readErr);
            AppLog.Write("ECO probe readable=" + readOk + " on=" + on + " err=" + readErr +
                         " thread_exempt=" + threadOk);
            if (!readOk && !threadOk)
            {
                _ecoSupported = false;
                EcoQosStatusText = "这台电脑的系统版本不支持，已跳过";
                AppLog.Write("ECO unsupported: SetProcessInformation/SetThreadInformation 均失败");
                return;
            }

            EcoQos.Interaction = OnEcoInteraction;
            _ecoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _ecoTimer.Tick += (s, e) => PollEcoQos();
            _ecoTimer.Start();
            _ecoReady = true;   // 线程豁免已写入，之后才允许打开进程级效率模式
            PollEcoQos();
        }

        private void OnEcoInteraction()
        {
            // 交互开始：立刻退出效率模式；hold_ms 控制恢复延迟（0 = 立即恢复，用于验证翻转窗口）。
            _ecoResumeAt = Environment.TickCount64 + Math.Max(0, Cfg.EcoHoldMs);
            if (_ecoProcessOn) ApplyEcoProcess(false, "interaction");
        }

        public void ReevaluateEcoQos() { PollEcoQos(); }

        private string _ecoPowerSig = "";

        private void PollEcoQos()
        {
            if (Cfg == null || !_ecoReady) return;
            if (!_ecoSupported)
            {
                EcoQosStatusText = "这台电脑的系统版本不支持，已跳过";
                return;
            }

            // 判据是系统电源状态，不是“桌面/平板形态”：
            //  - 交流电：不开；
            //  - 电池：只在系统“节能模式/节电模式”实际启用时跟随（SystemStatusFlag）。
            // 电量阈值由系统策略决定，这里不自己定 20% 之类的阈值。
            bool read = false, ac = false, known = false, saver = false;
            int pct = -1;
            try
            {
                Native.SYSTEM_POWER_STATUS st;
                read = Native.GetSystemPowerStatus(out st);
                if (read)
                {
                    ac = st.ACLineStatus == 1;
                    known = st.ACLineStatus != 255;
                    saver = st.SystemStatusFlag == 1;
                    pct = st.BatteryLifePercent <= 100 ? st.BatteryLifePercent : -1;
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("ECO power read error=" + ex.Message);
            }

            bool desired;
            string why;
            if (Cfg.EcoQosMode == "always") { desired = true; why = "用户选择始终开启"; }
            else if (Cfg.EcoQosMode == "off") { desired = false; why = "用户选择始终关闭"; }
            else if (!read) { desired = false; why = "电源状态读取失败"; }
            else if (known && ac) { desired = false; why = "已接通电源"; }
            else if (!known) { desired = false; why = "电源状态未知"; }
            else if (saver) { desired = true; why = "电池供电，系统节电模式已启用"; }
            else { desired = false; why = "电池供电，系统节电模式未启用"; }

            string sig = "mode=" + Cfg.EcoQosMode + " ac=" + (read ? (known ? (ac ? "1" : "0") : "unknown") : "unreadable") +
                         " saver=" + (read ? (saver ? "1" : "0") : "?") + " desired=" + desired + " why=" + why;
            if (sig != _ecoPowerSig)
            {
                _ecoPowerSig = sig;
                AppLog.Write("ECO power " + sig + " battery=" + pct);
            }

            // 交互期间临时退出：按下/拖动/动画开始都会把 _ecoResumeAt 推到 1.5 秒后。
            bool hold = Cfg.EcoHoldMs > 0 && Environment.TickCount64 < _ecoResumeAt;
            bool want = desired && !hold;
            if (want != _ecoProcessOn)
                ApplyEcoProcess(want, hold ? "interaction" : (desired ? "policy_on" : "policy_off"));

            string text;
            if (!desired)
            {
                text = "关闭（" + why + "）";
            }
            else if (hold)
            {
                text = "开启中（" + why + "）；交互临时退出，静止 1.5 秒后恢复";
            }
            else
            {
                bool on;
                int err;
                bool ok = EcoQos.GetProcessThrottle(out on, out err);
                if (!ok) text = "读不到当前状态，错误码 " + err;
                else if (on && EcoQos.IsProcessPriorityIdle())
                    text = "正在省电，界面操作不受影响";
                else if (on) text = "正在省电，任务管理器里可能看不到绿叶";
                else text = "准备进入省电";
            }
            if (text != EcoQosStatusText)
            {
                EcoQosStatusText = text;
                AppLog.Write("ECO status " + text);
            }
        }

        private void ApplyEcoProcess(bool on, string reason)
        {
            int err;
            bool ok = EcoQos.SetProcessThrottle(on, out err);
            if (!ok)
            {
                _ecoSupported = false;
                _ecoProcessOn = false;
                EcoQosStatusText = "省电没生效，错误码 " + err;
                AppLog.Write("ECO set process=" + on + " failed err=" + err + " reason=" + reason);
                return;
            }
            _ecoProcessOn = on;
            AppLog.Write("ECO process=" + (on ? "on" : "off") + " reason=" + reason +
                         " priority=" + (EcoQos.IsProcessPriorityIdle() ? "idle" : "normal") +
                         " ui_thread_exempt=true");
        }

        private void UpdateEcoStatusText()
        {
            bool on;
            int err;
            bool ok = EcoQos.GetProcessThrottle(out on, out err);
            string text;
            if (!ok) text = "读不到当前状态，错误码 " + err;
            else if (on && EcoQos.IsProcessPriorityIdle())
                text = "正在省电，界面操作不受影响";
            else if (on) text = "正在省电，任务管理器里可能看不到绿叶";
            else text = "暂停省电，停止操作后自动恢复";
            if (text == EcoQosStatusText) return;
            EcoQosStatusText = text;
            AppLog.Write("ECO status " + text);
        }

        // ---------------- 开机自启 ----------------

        public bool AutoStartEnabled { get { return AutoStart.Query().Effective; } }

        public void RefreshAutoStartStatus()
        {
            AutoStart.State st = AutoStart.Query();
            AutoStartStatusText = AutoStart.Describe(st);
            if (st.Present) AutoStartStatusText += " ｜ 指向当前程序：" + (st.PathMatches ? "是" : "否");
            AppLog.Write("AUTOSTART state present=" + st.Present +
                         " machine=" + st.MachinePresent +
                         " user_legacy=" + st.UserPresent +
                         " match=" + st.PathMatches +
                         " disabled_by_system=" + st.DisabledBySystem +
                         " flag_off=" + st.FlagOff +
                         " effective=" + st.Effective +
                         " cmd=" + st.Command);
        }

        /// <summary>
        /// 回放/统计参数：
        ///   --stats &lt;file&gt;            只解析录制文件，打印位移/时长/峰值速度/采样间隔后退出
        ///   --replay &lt;file&gt; [--locked] [--exit]
        /// locked = 每个事件固定 16ms 推进（看动画逻辑）；不加则按录制时间戳推进（看时序）
        /// </summary>
        private void HandleReplayArgs()
        {
            string[] args = Environment.GetCommandLineArgs();
            int si = Array.IndexOf(args, "--stats");
            if (si >= 0 && si + 1 < args.Length)
            {
                AppLog.Write(PointerRecorder.Stats(args[si + 1], Cfg.SwipeThresholdDip));
                if (Array.IndexOf(args, "--exit") >= 0)
                    _queue.TryEnqueue(() => Microsoft.UI.Xaml.Application.Current.Exit());
                return;
            }
            int ri = Array.IndexOf(args, "--replay");
            if (ri < 0 || ri + 1 >= args.Length) return;
            string file = args[ri + 1];
            bool locked = Array.IndexOf(args, "--locked") >= 0;
            bool exit = Array.IndexOf(args, "--exit") >= 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            timer.Tick += async (s, e) =>
            {
                timer.Stop();
                await RunReplayAsync(file, locked);
                if (exit) _queue.TryEnqueue(() => Microsoft.UI.Xaml.Application.Current.Exit());
            };
            timer.Start();
        }

        private async System.Threading.Tasks.Task RunReplayAsync(string file, bool locked)
        {
            if (Windows.Count == 0) { AppLog.Write("REPLAY no_windows"); return; }
            List<PointerRecorder.RecEvent> evts;
            try { evts = PointerRecorder.Load(file); }
            catch (Exception ex) { AppLog.Write("REPLAY load_error " + ex.Message); return; }
            if (evts.Count < 3) { AppLog.Write("REPLAY too_few events=" + evts.Count); return; }

            AppLog.Write("REPLAY begin file=" + System.IO.Path.GetFileName(file) +
                         " events=" + evts.Count + " mode=" + (locked ? "locked16ms" : "realtime") +
                         " dpi=" + Windows[0].Dpi + " threshold=" + Cfg.SwipeThresholdDip);
            var w = Windows[0];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long t0 = evts[0].TUs;
            for (int i = 0; i < evts.Count; i++)
            {
                long targetMs = locked ? i * 16 : (evts[i].TUs - t0) / 1000;
                long wait = targetMs - sw.ElapsedMilliseconds;
                if (wait > 0) await System.Threading.Tasks.Task.Delay((int)Math.Min(wait, 100));
                AppLog.Write("REPLAY evt i=" + i + " kind=" + evts[i].Kind +
                             " at_ms=" + sw.ElapsedMilliseconds + " t_us=" + evts[i].TUs);
                w.ReplayEvent(evts[i]);
            }
            AppLog.Write("REPLAY done events=" + evts.Count + " elapsed_ms=" + sw.ElapsedMilliseconds);
        }

        private DispatcherTimer _showTimer;
        private int _showTicks;

        /// <summary>
        /// WinUI 的 AppWindow 尺寸异步生效；等 rect 与目标一致后再 ShowWindow。
        /// 期间窗口不可见（而不是先亮一个 252×64 的方块）。超时兜底强制显示并记 WARN。
        /// </summary>
        private void StartShowWatch()
        {
            _showTimer = new DispatcherTimer();
            _showTimer.Interval = TimeSpan.FromMilliseconds(100);
            _showTimer.Tick += (s, e) =>
            {
                _showTicks++;
                bool all = true;
                foreach (var w in Windows) if (!w.ShowWhenSized()) all = false;
                if (all || _showTicks >= 25)
                {
                    _showTimer.Stop();
                    if (!all)
                    {
                        AppLog.Write("WARN_SHOW_TIMEOUT ticks=" + _showTicks);
                        foreach (var w in Windows) w.ForceShow();
                    }
                    SelfCheckWindows();
                }
            };
            _showTimer.Start();
        }

        private static string ArgValue(string[] args, string name)
        {
            string prefix = name + "=";
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return a.Substring(prefix.Length);
                if (a.Equals(name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    return args[i + 1];
            }
            return null;
        }

        /// <summary>
        /// 窗口自检：本进程只允许条本身一个可见窗口。启动时与运行期每 30 秒各跑一次，
        /// 发现多余可见窗口（调试层/残留窗口）就记下完整坐标并隐藏，
        /// 同时核对条自己的窗口是否被系统挪走、KeepAlive 锚点是否被拉回可见区。
        /// 只读查询 + 纠正自己的窗口，不碰其他进程。
        /// </summary>
        private void SelfCheckWindows(bool startup = true)
        {
            ReanchorKeepAlive();

            var allowed = new List<IntPtr>();
            foreach (var w in Windows) { allowed.Add(w.Hwnd); allowed.Add(w.VisualHwnd); }
            if (App.KeepAliveHwnd != IntPtr.Zero) allowed.Add(App.KeepAliveHwnd);
            // 设置窗口必须放行：--settings 打开的面板和自检几乎同时出现，
            // 不在白名单里会被当成“多余窗口”SW_HIDE 掉（日志 WARN_EXTRA_WINDOWS）。
            if (Settings != null)
            {
                IntPtr settingsHwnd = WinRT.Interop.WindowNative.GetWindowHandle(Settings);
                if (settingsHwnd != IntPtr.Zero) allowed.Add(settingsHwnd);
            }

            // 条自己的窗口体检：动画/DPI 变化后应停在 _lastApplied 位置，不该出现在别处。
            bool anomaly = false;
            foreach (var w in Windows)
            {
                string detail;
                if (!w.AuditSelf(out detail))
                {
                    anomaly = true;
                    AppLog.Write("WINDOW_AUDIT anomaly " + detail);
                    w.RealignFrame();
                }
            }

            var extras = new List<IntPtr>();
            int visible = 0;
            uint self = (uint)Environment.ProcessId;
            Native.EnumWindows((h, l) =>
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == self && Native.IsWindowVisible(h))
                {
                    visible++;
                    if (!allowed.Contains(h)) extras.Add(h);
                }
                return true;
            }, IntPtr.Zero);

            foreach (var h in extras)
            {
                AppLog.Write("WARN_EXTRA_WINDOWS hwnd=0x" + ((long)h).ToString("X") + " " + Native.DescribeWindow(h));
                Native.ShowWindow(h, Native.SW_HIDE);
            }
            if (startup || anomaly || extras.Count > 0 || Environment.TickCount64 - _lastAuditLogMs >= 600000)
            {
                _lastAuditLogMs = Environment.TickCount64;
                AppLog.Write("SELFCHECK visible=" + visible + " extras=" + extras.Count +
                             " allowed=" + allowed.Count + " anomaly=" + anomaly);
            }
            if (startup && Windows.Count > 0)
                AppLog.Write("MILESTONE " + AppInfo.DisplayVersion + " startup_ready windows=" + Windows.Count +
                             " visible=" + visible + " extras=" + extras.Count +
                             " layered=1 delegate=WM_POINTER no_mouse_injection=1" +
                             " bar=" + Windows[0].DockSnapshot());
        }

        /// <summary>
        /// 把 KeepAlive 锚点（1x1、屏外）重新推回 -32000,-32000。
        /// 显示器拓扑/DPI 变化后，系统可能把它拉回可见区并补一个最小尺寸，
        /// 那就成了桌面上的一块空白小窗；这里发现即记录并纠正。
        /// </summary>
        private static void ReanchorKeepAlive()
        {
            IntPtr h = App.KeepAliveHwnd;
            if (h == IntPtr.Zero) return;
            Native.RECT r;
            if (!Native.GetWindowRect(h, out r)) return;

            long ex = (long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
            if ((ex & Native.WS_EX_TOOLWINDOW) == 0)
            {
                AppLog.Write("KEEPALIVE fix_exstyle ex=0x" + ex.ToString("X") + " (WS_EX_TOOLWINDOW missing)");
                Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW));
            }
            if (r.Left != -32000 || r.Top != -32000 || r.Right != -31999 || r.Bottom != -31998)
            {
                AppLog.Write("KEEPALIVE reanchor from=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom +
                             " size=" + (r.Right - r.Left) + "x" + (r.Bottom - r.Top));
                Native.SetWindowPos(h, IntPtr.Zero, -32000, -32000, 1, 1,
                    Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            }
        }

        private void BuildWindows()
        {
            // 注意：不能对 DisplayArea.FindAll() 返回的 IReadOnlyList<DisplayArea> 使用 foreach
            // （C#/WinRT 在该类型上枚举会抛 InvalidCastException），改用索引访问。
            var areas = DisplayArea.FindAll();
            int count = 0;
            try { count = areas.Count; }
            catch (Exception ex) { AppLog.Write("WINDOW FindAll count failed error=" + ex.Message); }
            for (int i = 0; i < count; i++)
            {
                DisplayArea area = null;
                try { area = areas[i]; }
                catch (Exception ex) { AppLog.Write("WINDOW area index " + i + " failed error=" + ex.Message); }
                if (area == null) continue;
                try
                {
                    Windows.Add(new LayeredIndicatorHost(area, Cfg, Executor, OpenSettings));
                }
                catch (Exception ex)
                {
                    AppLog.Write("WINDOW create failed area=" + area.OuterBounds.X + "," + area.OuterBounds.Y +
                                 " error=" + ex);
                }
            }
            if (Windows.Count == 0)
            {
                AppLog.Write("WINDOW create fallback primary");
                Windows.Add(new LayeredIndicatorHost(DisplayArea.Primary, Cfg, Executor, OpenSettings));
            }
        }

        private void StartFullscreenWatch()
        {
            _fsTimer = new DispatcherTimer();
            _fsTimer.Interval = TimeSpan.FromMilliseconds(500);
            _fsTimer.Tick += (s, e) => CheckFullscreen();
            _fsTimer.Start();
        }

        private void CheckFullscreen()
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                bool fs = false;
                if (fg != IntPtr.Zero)
                {
                    uint pid = 0;
                    Native.GetWindowThreadProcessId(fg, out pid);
                    if (pid != (uint)Environment.ProcessId)
                    {
                        string cls = ClassOf(fg);
                        if (cls != "Progman" && cls != "WorkerW" && cls != "Shell_TrayWnd" &&
                            cls != "Shell_SecondaryTrayWnd" && cls != "XamlExplorerHostIslandWindow")
                        {
                            Native.RECT r;
                            if (Native.GetWindowRect(fg, out r))
                            {
                                int cx = r.Left + (r.Right - r.Left) / 2;
                                int cy = r.Top + (r.Bottom - r.Top) / 2;
                                DisplayArea area = DisplayArea.GetFromPoint(new PointInt32(cx, cy), DisplayAreaFallback.Nearest);
                                RectInt32 o = area.OuterBounds;
                                fs = Math.Abs(r.Left - o.X) <= 2 && Math.Abs(r.Top - o.Y) <= 2 &&
                                     Math.Abs((r.Right - r.Left) - o.Width) <= 2 &&
                                     Math.Abs((r.Bottom - r.Top) - o.Height) <= 2;
                            }
                        }
                    }
                }
                if (fs != _lastFullscreen)
                {
                    _lastFullscreen = fs;
                    AppLog.Write("FULLSCREEN foreground fullscreen=" + fs);
                    foreach (LayeredIndicatorHost w in Windows) w.SetFullscreen(fs);
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("FULLSCREEN check error=" + ex.Message);
            }
        }

        private static string ClassOf(IntPtr hWnd)
        {
            StringBuilder sb = new StringBuilder(256);
            Native.GetClassName(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        /// <summary>
        /// 省电接入：每 2s 读一次 GetSystemPowerStatus。
        /// 只有“电池供电 + Windows 节电模式开启”才降档；接电源或电池但节电关闭都不降档。
        /// 降档只作用于非交互动画，拖动/跟随期间一律满帧。
        /// </summary>
        private void StartPowerWatch()
        {
            _powerTimer = new DispatcherTimer();
            _powerTimer.Interval = TimeSpan.FromMilliseconds(2000);
            _powerTimer.Tick += (s, e) => PollPower();
            _powerTimer.Start();
            PollPower();
        }

        public void ReevaluatePower() { PollPower(); }

        private void PollPower()
        {
            try
            {
                Native.SYSTEM_POWER_STATUS st;
                if (!Native.GetSystemPowerStatus(out st))
                {
                    PowerStatusText = "电源状态不可读";
                    return;
                }
                bool ac = st.ACLineStatus == 1;
                bool known = st.ACLineStatus != 255;
                bool sysSaver = st.SystemStatusFlag == 1;
                int pct = st.BatteryLifePercent <= 100 ? (int)st.BatteryLifePercent : -1;
                // 只有“电池供电 且 Windows 节电模式已开启”才降档。
                // 接电源、或电池但系统节电关闭，都保持满帧。
                bool want = Cfg.PowerSaverAuto && known && !ac && sysSaver;

                string text = (ac ? "外接电源" : (known ? "电池供电" : "电源未知")) +
                              (pct >= 0 ? " " + pct + "%" : "") +
                              "，系统节能" + (sysSaver ? "已开启" : "未开启") +
                              "，" + (!Cfg.PowerSaverAuto ? "自动省电已关"
                                  : (want ? "正在省电" : "保持满帧"));
                if (text != PowerStatusText)
                {
                    PowerStatusText = text;
                    AppLog.Write("POWER status ac=" + ac + " battery=" + pct +
                                 " system_saver=" + sysSaver + " auto=" + Cfg.PowerSaverAuto +
                                 " degrade=" + want + " text=" + text);
                }

                if (want != _powerSaver)
                {
                    _powerSaver = want;
                    foreach (LayeredIndicatorHost w in Windows) w.SetPowerSaver(want);
                    string why = want ? "battery+system_saver"
                        : (!Cfg.PowerSaverAuto ? "auto_off"
                        : (ac ? "ac"
                        : (known && !sysSaver ? "battery_no_saver" : "unknown")));
                    AppLog.Write("POWER mode=" + (want ? "saver" : "normal") +
                                 " reason=" + why +
                                 " ac=" + ac + " system_saver=" + sysSaver +
                                 " auto=" + Cfg.PowerSaverAuto);
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("POWER poll error=" + ex.Message);
            }
        }

        private void StartDockWatch()
        {
            // 150ms 轮询任务栏矩形：小任务栏/自动隐藏/插拔显示器/DPI 变化都能跟随。
            // 只在矩形变化时才重排窗口，正常时每 tick 仅一次 FindWindow+GetWindowRect。
            _dockTimer = new DispatcherTimer();
            _dockTimer.Interval = TimeSpan.FromMilliseconds(150);
            _dockTimer.Tick += (s, e) => PollDockAndTablet();
            _dockTimer.Start();
        }

        private void PollDockAndTablet()
        {
            try
            {
                Native.RECT tb;
                bool visible;
                int visTop;
                bool tbRgnOk;
                bool ok = Native.TryGetTaskbarRect(out tb, out visTop, out visible, out tbRgnOk);

                // 真正决定条位置的是三个量：任务栏窗口 rect、可见上沿、显示器工作区底边。
                // 平板 24dip 切桌面 48dip 时 Shell_TrayWnd 的窗口 rect 可能完全不变（多出的部分
                // 被透明边距吸收），变的只有可见上沿与工作区；只看 rect 会漏掉重排，
                // 条就停在旧位置被变高的任务栏压住。三者与自动隐藏状态任一变化都要重排。
                Native.RECT work;
                bool workOk = Native.TryGetWorkArea(0, 0, out work);
                bool autoHide = Native.TaskbarAutoHide();
                string rectKey = ok
                    ? tb.Left + "," + tb.Top + "," + tb.Right + "," + tb.Bottom +
                      ",visTop=" + visTop + ",vis=" + visible
                    : "none";
                string workKey = workOk
                    ? work.Left + "," + work.Top + "," + work.Right + "," + work.Bottom
                    : "none";
                string key = rectKey + ",work=" + workKey + ",autohide=" + autoHide;
                if (key != _lastDockKey)
                {
                    string old = _lastDockKey.Length == 0 ? "<init>" : _lastDockKey;
                    _lastDockKey = key;
                    string edge = "none";
                    if (ok)
                    {
                        RectInt32 o = DisplayArea.Primary.OuterBounds;
                        Native.RECT s;
                        s.Left = o.X; s.Top = o.Y; s.Right = o.X + o.Width; s.Bottom = o.Y + o.Height;
                        edge = Native.TaskbarEdge(tb, s);
                    }
                    string before = Windows.Count > 0 ? Windows[0].DockSnapshot() : "none";
                    AppLog.Write("DOCK changed edge=" + edge + " old=" + old + " new=" + key +
                                 " bar_before=" + before);
                }

                // 每轮都让窗口自己判断是否需要落位：可见上沿在浮层展开/收起时变化，
                // 而窗口内部还要走去抖 + 短动画，必须持续调用才能完成“稳定后落位”。
                bool moved = false;
                foreach (LayeredIndicatorHost w in Windows) moved |= w.UpdateGeometry();
                if (moved)
                {
                    AppLog.Write("DOCK applied bar_after=" +
                                 (Windows.Count > 0 ? Windows[0].DockSnapshot() : "none") +
                                 " workBottom=" + (workOk ? work.Bottom : -1) +
                                 " tbRect=" + (ok ? tb.Top + ".." + tb.Bottom : "none") +
                                 " visTop=" + visTop + " autohide=" + autoHide +
                                 " rgnOk=" + tbRgnOk);
                }

                long now = Environment.TickCount64;
                if (now - _lastTabletCheck >= 500)
                {
                    _lastTabletCheck = now;
                    CheckTabletMode(tb, visTop, ok, visible);
                }
                if (now - _lastAuditMs >= 30000)
                {
                    _lastAuditMs = now;
                    SelfCheckWindows(false);
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("DOCK poll error=" + ex.Message);
            }
        }

        private void CheckTabletMode(Native.RECT tb, int visTop, bool taskbarOk, bool visible)
        {
            int expandable = ReadExpandableTaskbar();
            double heightDip = 0;
            double visibleDip = 0;
            if (taskbarOk)
            {
                int px = tb.Bottom - tb.Top;
                int vpx = Math.Max(0, tb.Bottom - visTop);
                uint dpi = Native.DpiForRect(tb.Left + 10, tb.Top + 10);
                heightDip = px * 96.0 / Math.Max(1, (int)dpi);
                visibleDip = vpx * 96.0 / Math.Max(1, (int)dpi);
            }

            // 判据：设置项 ExpandableTaskbar=1 且任务栏几何确实偏离标准高度。
            // 高度用**可见面**（区域高），不能用窗口 rect 高：平板精简任务栏的窗口
            // 含一段透明上边距（本机窗口 126px，可见只有 42px），用 rect 会误判成“放大形态”。
            bool geometryChanged = taskbarOk &&
                (visibleDip < Cfg.TabletCompactMaxDip || visibleDip > Cfg.TabletExpandedMinDip);
            bool on = Cfg.TabletRegistry && expandable == 1 && geometryChanged;
            string sig = expandable + "|" + heightDip.ToString("0.0") + "|" + visibleDip.ToString("0.0") +
                         "|" + geometryChanged + "|" + on;
            if (sig != _lastTabletSig)
            {
                _lastTabletSig = sig;
                AppLog.Write("TABLET probe ExpandableTaskbar=" + (expandable < 0 ? "unavailable" : expandable.ToString()) +
                             " taskbarHeightDip=" + heightDip.ToString("0.0") +
                             " visibleHeightDip=" + visibleDip.ToString("0.0") +
                             " standardDip=" + Cfg.StandardTaskbarDip +
                             " compactMax=" + Cfg.TabletCompactMaxDip +
                             " expandedMin=" + Cfg.TabletExpandedMinDip +
                             " visible=" + visible +
                             " geometryChanged=" + geometryChanged +
                             " mode=" + (on ? "tablet" : "desktop"));
            }
            if (on != _tabletMode) ApplyTabletMode(on, visibleDip);
        }

        private static int ReadExpandableTaskbar()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
                {
                    object v = key == null ? null : key.GetValue("ExpandableTaskbar");
                    if (v is int) return (int)v;
                    if (v is long) return (int)(long)v;
                }
            }
            catch { }
            return -1;
        }

        private void ApplyTabletMode(bool on, double heightDip)
        {
            _tabletMode = on;
            if (on)
            {
                if (Settings != null)
                {
                    // 不要在这里直接置 null：Closed 回调要靠它拿到窗口实例做释放。
                    try { Settings.Close(); }
                    catch (Exception ex)
                    {
                        AppLog.Write("TABLET close settings error=" + ex.Message);
                        Settings = null;
                    }
                }
                // 不再在平板形态下摘掉托盘图标：日志已证明 NIM_ADD 成功，是被这句 Remove 删掉的。
                // 保留注册，让它在通知区域常驻；如果系统确实不画平板任务栏的通知区，保留也无副作用。
                TrayIcon.Probe("tablet_enter");
                AppLog.Write("TABLET enter visibleHeightDip=" + heightDip.ToString("0.0") +
                             " tray=kept settings=hidden" +
                             " entry=long_press(gesture)|ctrl+alt+H|emergency_5tap|fixed_swipe_down" +
                             " long_press_action=" + Cfg.LongPressBinding);
            }
            else
            {
                if (Windows.Count > 0 && !TrayIcon.IsInstalled)
                    TrayIcon.Install(Windows[0].Hwnd, OpenSettings, Cfg.TrayIcon);
                AppLog.Write("TABLET exit heightDip=" + heightDip.ToString("0.0") + " tray=restored");
            }
            ReevaluateEcoQos();
        }

        public bool IsTabletMode { get { return _tabletMode; } }

        // 托盘点击 + 广播消息可能会在同一个 UI 帧里连续到达多次。
        // 这个标志保证构窗过程不可重入：任何一次重入都直接复用已有窗口，不再新建。
        private bool _openingSettings;

        public void OpenSettings()
        {
            if (_openingSettings)
            {
                AppLog.Write("SETTINGS open skipped reason=reentrant");
                return;
            }
            _openingSettings = true;
            try { OpenSettingsCore(); }
            finally { _openingSettings = false; }
        }

        private void OpenSettingsCore()
        {
            Watchdog.SetActivity("设置面板");
            SettingsWindow.OpenRequestTicks = Environment.TickCount64;
            bool reused = Settings != null;
            if (Settings == null)
            {
                // 构造 SettingsWindow 时 WinUI 已经先创建了顶层 HWND；若随后 InitializeComponent
                // 抛异常（早期就是 XAML 解析失败），这个半成品窗口会留在桌面上，且 Settings 仍为 null，
                // 于是每按一次热键就多一个——这就是桌面上“几个蓝色窗口”的来源。
                // 这里先记下已有窗口，失败后把新冒出来的可见窗口隐藏掉，绝不让它留在桌面。
                var before = SnapshotVisibleWindows();
                try
                {
                    Settings = new SettingsWindow(this);
                }
                catch (Exception ex)
                {
                    Settings = null;
                    AppLog.Write("SETTINGS open failed error=" + ex);
                    HideNewVisibleWindows(before, "settings_ctor_failed");
                    return;
                }
                Settings.Closed += (s, e) =>
                {
                    SettingsWindow w = Settings;
                    Settings = null;
                    AppLog.Write("SETTINGS closed");
                    // 只有退出程序时才会走到这里（用户关闭已被拦截为隐藏）。
                    _queue.TryEnqueue(() =>
                    {
                        try { if (w != null) w.ReleaseForClose(); }
                        catch (Exception ex) { AppLog.Write("SETTINGS release failed error=" + ex.Message); }
                    });
                };
            }
            else if (Settings.IsHidden)
            {
                // 方案 A：复用同一个窗口。隐藏期间 config.ini 被外部改过才重建页面树，
                // 否则直接显示已有页面，实时状态文字每次都会刷新。
                Settings.ShowAgain();
            }
            if (_markFirstRunOnReady && !_firstRunMarked)
            {
                if (Settings.IsReady) MarkFirstRunDone("already_ready");
                else Settings.Ready += () => MarkFirstRunDone("ready");
            }
            Settings.Activate();
            // Window.Activate 在没有前台权限时只会让窗口在 Chrome 后面闪一下（实测 Z 序仍在浏览器之后）。
            // topmost 脉冲把它提到所有窗口之上，再退回普通层，避免长期置顶挡住别的应用。
            IntPtr h = WinRT.Interop.WindowNative.GetWindowHandle(Settings);
            Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
            Native.SetWindowPos(h, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE);
            Native.SetForegroundWindow(h);
            AppLog.Write("SETTINGS front fg=" + Native.DescribeWindow(Native.GetForegroundWindow()) +
                         " open_ms=" + (Environment.TickCount64 - SettingsWindow.OpenRequestTicks) +
                         " reused=" + (reused ? 1 : 0));
        }

        /// <summary>本进程当前所有可见顶层窗口。</summary>
        private List<IntPtr> SnapshotVisibleWindows()
        {
            var list = new List<IntPtr>();
            uint self = (uint)Environment.ProcessId;
            Native.EnumWindows((h, l) =>
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == self && Native.IsWindowVisible(h)) list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        /// <summary>隐藏本轮新出现、且不属于条本身/设置面板的可见窗口，并写日志留证。</summary>
        private void HideNewVisibleWindows(List<IntPtr> before, string reason)
        {
            var allowed = new List<IntPtr>(before);
            foreach (var w in Windows) { allowed.Add(w.Hwnd); allowed.Add(w.VisualHwnd); }
            if (App.KeepAliveHwnd != IntPtr.Zero) allowed.Add(App.KeepAliveHwnd);
            if (Settings != null) allowed.Add(WinRT.Interop.WindowNative.GetWindowHandle(Settings));

            int hidden = 0;
            foreach (IntPtr h in SnapshotVisibleWindows())
            {
                if (allowed.Contains(h)) continue;
                AppLog.Write("WINDOW hidden reason=" + reason + " hwnd=0x" + ((long)h).ToString("X") +
                             " " + Native.DescribeWindow(h));
                Native.ShowWindow(h, Native.SW_HIDE);
                hidden++;
            }
            if (hidden > 0) AppLog.Write("WINDOW hidden_count=" + hidden + " reason=" + reason);
        }


        public void ApplyConfig(Config cfg)
        {
            cfg.Normalize();
            Cfg = cfg;
            Cfg.Save(ConfigPath);
            ApplyConfigCore(cfg);
        }

        /// <summary>
        /// 设置面板隐藏期间 config.ini 被外部改过：把磁盘上的新配置读回来并立刻生效，
        /// 不写回文件（外部改动本身就是最新状态）。
        /// </summary>
        public void ReloadConfigFromDisk()
        {
            try
            {
                Config fresh = Config.Load(ConfigPath);
                fresh.Normalize();
                Cfg = fresh;
                ApplyConfigCore(fresh);
                AppLog.Write("HOST config reloaded from disk");
            }
            catch (Exception ex)
            {
                AppLog.Write("HOST config reload failed error=" + ex.Message);
            }
        }

        private void ApplyConfigCore(Config cfg)
        {
            ElevationBroker.Allowed = cfg.AllowElevation;
            // 效率模式的分项开关是静态配置，改动后要立刻按新组合重新应用一次。
            EcoQos.ApplyIdlePriority = cfg.EcoApplyIdlePriority;
            EcoQos.ApplyThrottle = cfg.EcoApplyThrottle;
            EcoQos.BoostUiThread = cfg.EcoUiTimeCritical;
            if (_ecoProcessOn && _ecoReady)
                ApplyEcoProcess(true, "reconfig");
            if (cfg.WatchdogEnabled && !Watchdog.Enabled) StartWatchdog();
            else if (!cfg.WatchdogEnabled && Watchdog.Enabled)
            {
                Watchdog.Stop();
                WatchdogStatusText = "卡住自动重启已关闭";
                AppLog.Write("WATCHDOG disabled by reconfig");
            }
            foreach (LayeredIndicatorHost w in Windows) w.ApplyConfig(cfg);
            // 托盘图标支持热切换：配置一改立刻 NIM_MODIFY，不用重启。
            // 路径为空或文件不存在时 TrayIcon 内部静默回落到 exe 图标并写日志，不会让托盘注册失败。
            TrayIcon.ApplyIcon(cfg.TrayIcon);
            ReevaluateEcoQos();
            AppLog.Write("HOST config applied eco=" + cfg.EcoQosMode +
                         " long_press=" + cfg.LongPressBinding +
                         " swipe_up=" + cfg.SwipeUpBinding + " hover=" + cfg.HoverBinding +
                         " left=" + cfg.SwipeLeftBinding + " right=" + cfg.SwipeRightBinding +
                         " tap=" + cfg.TapBinding + " double=" + cfg.DoubleTapBinding +
                         " hover_ms=" + cfg.HoverMs + " threshold=" + cfg.SwipeThresholdDip +
                         " dock=" + cfg.DockMode + " gapDip=" + cfg.DockGapDip +
                         " fullscreen=" + cfg.FullscreenMode + " mouse=" + cfg.EnableMousePointer +
                         " allow_elevation=" + cfg.AllowElevation +
                         " tray_icon=\"" + cfg.TrayIcon + "\"");
        }

        public void ExitApp()
        {
            Watchdog.SetActivity("退出");
            Watchdog.Stop();
            ElevationBroker.Shutdown();
            TrayIcon.Remove();
            int ecoErr;
            EcoQos.SetProcessThrottle(false, out ecoErr);
            AppLog.Write("HOST exit");
            AppLog.Close();
            Environment.Exit(0);
        }
    }

    /// <summary>
    /// 用户数据目录。安装目录（per-machine 后在 Program Files）对普通用户只读，
    /// 所以配置、日志、录制文件一律落在 %LOCALAPPDATA%\SurfaceHomeIndicator。
    /// </summary>
    internal static class AppPaths
    {
        public const string FolderName = "SurfaceHomeIndicator";

        public static string DataDir
        {
            get
            {
                try
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (!string.IsNullOrEmpty(local)) return Path.Combine(local, FolderName);
                }
                catch { }
                // 兜底也绝不落安装目录：per-machine 后是 Program Files，普通用户只读。
                try { return Path.Combine(Path.GetTempPath(), FolderName); }
                catch { return FolderName; }
            }
        }
    }
}
