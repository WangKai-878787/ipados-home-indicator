using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace HomeIndicatorWinUI
{
    public class Config
    {
        // ---- 手势 → 动作绑定（动作目录见 ActionCatalog）----
        // 手势与动作彻底解耦：任何手势都能绑任意动作或自定义快捷键。
        public string SwipeUpBinding = ActionCatalog.Minimize;
        public string HoverBinding = ActionCatalog.TaskView;
        public string SwipeLeftBinding = ActionCatalog.AltTabPrev;
        public string SwipeRightBinding = ActionCatalog.AltTabNext;
        public string LongPressBinding = ActionCatalog.ShotWinShiftS;
        public string TapBinding = ActionCatalog.Off;
        public string DoubleTapBinding = ActionCatalog.Off;

        public int HoverMs = 300;
        public int HoverToleranceMs = 100;            // 松手容差：缓一点松手仍算悬停
        public int SwipeStartDip = 8;                 // 判定“开始滑动”的启动位移（= 用户当前设置）
        public int SwipeThresholdDip = 18;            // 第一档：短上滑触发原来的上滑动作（= 用户当前设置）
        public int TaskViewThresholdDip = 150;        // 第二档：上推达到这么远触发 Win+Tab；速度再快也按第二档，未达到时才适用“快速甩动=第一档”
        public int HorizontalThresholdDip = 16;       // 横滑提交阈值（= 用户当前设置）
        // 方向判定：位移向量与水平线的夹角 <= DirectionAngleDeg 且 adx >= ady*DirectionRatio 才算横滑，
        // 其余一律归纵向（上滑是主用法，模糊地带偏向纵向）。
        public int DirectionAngleDeg = 20;
        public double DirectionRatio = 1.6;
        public int FastTriggerVel = 120;              // 速度触发阈值（dip/s）：超过就“越线即触发”，不等松手
        public int AltTabStepDip = 56;                // 持续型 Alt+Tab 每格所需手指位移
        public int AltTabMaxHoldMs = 8000;            // 按住 Alt 的最长时间，超时强制抬起（防卡键）
        // 触摸热区（视觉不变，只放大可命中范围）。真手指很难压进 8dip 高的可见条，
        // iPadOS 的条也是细的、但热区大一圈，这里补上。
        public int HitPadTopDip = 60;
        public int HitPadXDip = 60;
        public int EdgeGuardDip = 0;                  // 屏幕底边保护带；条已与任务栏留缝，默认不再设死区
        public int HandoffLockMs = 40;                // 起手后方向锁定窗口：只挡抖动，不挡快速滑动（= 用户当前设置）
        public bool StartMenuGuard = true;            // 动作后检测并关闭被同时唤起的开始菜单
        public bool TapThrough = true;                // 快速点按不在条带内消费，转发给下层
        public int TapMaxMs = 300;                    // 点按最长时长
        public int TapSlopDip = 7;                    // 点按最大位移
        public int SettingsLongPressMs = 500;         // 长按判定时长（动作由 long_press 绑定决定）（= 用户当前设置）
        public bool EnableMousePointer = true;

        // 设备分流（阶段 1）：auto 时先观察到一次可识别的 TOUCH/PEN 才启用，
        // 避免触摸识别失败时把手势一起弄丢；true 强制启用；false 关闭（旧行为）。
        // 启用后鼠标在透明 pad 上原生穿透，滚轮/右键/拖拽都能落到下层软件；
        // 触摸仍按热区拦截，热区内的快速点按继续由点按穿透转发。
        public string DeviceSplit = "auto";
        public string MouseHit = "pill";              // pill | none | hotspot
        public int MousePillPadDip = 4;               // MouseHit=pill 时白条本体的容差
        public string PenHit = "none";                // none | hotspot
        public string DeviceFallback = "mouse";       // mouse | touch：识别不出设备时按哪种处理

        public string DockMode = "above_taskbar";     // above_taskbar | overlay_taskbar
        public bool AutoDock = true;                  // 实时读取 Shell_TrayWnd 矩形贴合
        public int DockGapDip = 0;                    // 条与任务栏上缘的间隙；0 时仍强制保 1px 防描边压线
        public int BarWidthDip = 120;
        public int BarHeightDip = 6;                  // 可见白条高度（细条）；窗口高度与之相等
        public int BottomMarginDip = 0;               // 条下边缘 = 窗口下边缘

        public int IdleAlpha = 110;
        public int ActiveAlpha = 255;

        // 省电：读 GetSystemPowerStatus。auto=true 时，
        // 只有“电池供电 且 Windows 节电模式已开启”才降档；接电源或电池但节电关闭都保持满帧。
        // 降档只压非交互动画，拖动/跟随期间满帧。
        public bool PowerSaverAuto = true;

        public bool Adaptive = true;                  // 自适应反色
        public int AdaptiveIntervalMs = 250;          // 采样间隔
        public int AdaptiveDarkLum = 165;             // 亮度 >= 该值 → 深色条
        public int AdaptiveLightLum = 115;            // 亮度 <= 该值 → 白色条（中间为滞回区）
        public int AdaptiveFadeMs = 160;              // 配色淡变时长

        // 外观兜底：true 时完全不使用系统 backdrop，直接画圆角纯色条。
        // 用于透明合成不可用，或想让多台设备外观一致的情况。
        public bool ForceSolid = false;
        // 背景渲染模式：auto = 纯色圆角（WinUI3 顶层窗口拿不到逐像素透明）；
        // 也可强制 transparent / mica / acrylic / dark / solid，用于在故障机上逐档定位。
        public string BackdropMode = "auto";
        // 每秒一次的性能日志（帧耗时/掉帧/延迟）。排查卡顿时打开，平时可以关。
        public bool PerfLog = true;
        // 托盘图标：空 = 用程序自带的 exe 图标；否则为 .ico 文件路径。
        // 只支持 ico（LoadImage + LR_LOADFROMFILE 不支持 png），建议用带 16~256 多尺寸的 ico。
        public string TrayIcon = "";

        // 管理员助手：仅当操作被 UIPI 拒绝（目标窗口提权运行）时，才按需拉起一个提权助手进程。
        // 默认关闭——是否允许弹 UAC 由用户决定。一次会话内复用同一个助手。
        public bool AllowElevation = false;

        // 效率模式的四个可独立验证的组成部分（A/B 排查用；默认值在实测后决定）。
        //  - idle_priority：开启时把进程基优先级降到 Idle（任务管理器显示绿叶的必要条件，但最容易被系统挂起）
        //  - throttle：写 EXECUTION_SPEED + IGNORE_TIMER_RESOLUTION（0x5）节流位
        //  - ui_time_critical：开启时把 UI 线程提到 TIME_CRITICAL
        //  - hold_ms：交互结束后多久恢复（0 = 立即恢复，关闭“翻转窗口”）
        public bool EcoApplyIdlePriority = false;
        public bool EcoApplyThrottle = true;
        public bool EcoUiTimeCritical = false;
        public int EcoHoldMs = 0;

        // 平板模式：Windows 11 的“优化任务栏以进行触控交互”设置 + 任务栏几何二次确认
        public bool TabletRegistry = true;            // 读 HKCU\...\Explorer\Advanced\ExpandableTaskbar
        public int TabletCompactMaxDip = 44;          // 任务栏高度小于此值 → 精简形态
        public int TabletExpandedMinDip = 56;         // 任务栏高度大于此值 → 触控放大形态
        public int StandardTaskbarDip = 48;           // 标准任务栏参考高度
        public string VisibilityPolicy = "always";    // always | touch | idle_fade
        public int IdleFadeSeconds = 5;               // idle_fade 空闲淡出秒数

        public string FullscreenMode = "hide";        // normal | dim | hide
        public int DimAlpha = 40;

        // 效率模式（EcoQoS）：follow | off | always
        // follow = 跟随系统电源状态（交流电关闭；电池供电且系统“节能模式”开启时才开启）
        // 默认 off：受影响设备上曾出现卡顿，在本机无法复现，先按“可用性优先”关闭；
        // 用户可在设置里切到“跟随系统”并在 [eco] 里逐项开关定位。
        public string EcoQosMode = "off";

        // 假死自愈：UI 线程每 2 秒打心跳，独立线程超过 timeout_ms 没看到心跳就判定假死，
        // 记录日志后结束进程并用 --restart-after 重新拉起自己。
        public bool WatchdogEnabled = true;
        public int WatchdogTimeoutMs = 12000;         // 10–15 秒之间取值

        // 首次运行标记：由 AppHost 在设置面板真正打开后写回 false。
        public bool FirstRun = false;

        public static Config Load(string path)
        {
            Config c = new Config();
            if (!File.Exists(path)) return c;
            string section = "";
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("#") || line.StartsWith(";")) continue;
                int sc = line.IndexOf(';');
                if (sc >= 0) line = line.Substring(0, sc).Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();
                if (val.Length == 0) continue;

                if (section == "gesture")
                {
                    // 旧键（swipe_up_action / tap_action / double_tap_action）继续可读，
                    // 但会被后面的 [bindings] 段覆盖——保证老配置文件不失效。
                    if (key == "swipe_up_action") c.SwipeUpBinding = val.ToLowerInvariant();
                    else if (key == "hover_ms") c.HoverMs = ParseInt(val, c.HoverMs);
                    else if (key == "hover_tolerance_ms") c.HoverToleranceMs = ParseInt(val, c.HoverToleranceMs);
                    else if (key == "swipe_start_dip") c.SwipeStartDip = ParseInt(val, c.SwipeStartDip);
                    else if (key == "swipe_threshold_dip") c.SwipeThresholdDip = ParseInt(val, c.SwipeThresholdDip);
                    else if (key == "horizontal_threshold_dip") c.HorizontalThresholdDip = ParseInt(val, c.HorizontalThresholdDip);
                    else if (key == "direction_angle_deg") c.DirectionAngleDeg = ParseInt(val, c.DirectionAngleDeg);
                    else if (key == "direction_ratio") c.DirectionRatio = ParseDouble(val, c.DirectionRatio);
                    else if (key == "fast_trigger_vel") c.FastTriggerVel = ParseInt(val, c.FastTriggerVel);
                    else if (key == "taskview_threshold_dip") c.TaskViewThresholdDip = ParseInt(val, c.TaskViewThresholdDip);
                    else if (key == "alt_tab_step_dip") c.AltTabStepDip = ParseInt(val, c.AltTabStepDip);
                    else if (key == "alt_tab_max_hold_ms") c.AltTabMaxHoldMs = ParseInt(val, c.AltTabMaxHoldMs);
                    else if (key == "hit_pad_top_dip") c.HitPadTopDip = ParseInt(val, c.HitPadTopDip);
                    else if (key == "hit_pad_x_dip") c.HitPadXDip = ParseInt(val, c.HitPadXDip);
                    else if (key == "edge_guard_dip") c.EdgeGuardDip = ParseInt(val, c.EdgeGuardDip);
                    else if (key == "handoff_lock_ms") c.HandoffLockMs = ParseInt(val, c.HandoffLockMs);
                    else if (key == "start_menu_guard") c.StartMenuGuard = ParseBool(val, c.StartMenuGuard);
                    else if (key == "tap_through") c.TapThrough = ParseBool(val, c.TapThrough);
                    else if (key == "device_split") c.DeviceSplit = val;
                    else if (key == "mouse_hit") c.MouseHit = val;
                    else if (key == "mouse_pill_pad_dip") c.MousePillPadDip = ParseInt(val, c.MousePillPadDip);
                    else if (key == "pen_hit") c.PenHit = val;
                    else if (key == "device_fallback") c.DeviceFallback = val;
                    else if (key == "tap_max_ms") c.TapMaxMs = ParseInt(val, c.TapMaxMs);
                    else if (key == "tap_slop_dip") c.TapSlopDip = ParseInt(val, c.TapSlopDip);
                    else if (key == "settings_long_press_ms") c.SettingsLongPressMs = ParseInt(val, c.SettingsLongPressMs);
                    else if (key == "tap_action") c.TapBinding = val.ToLowerInvariant();
                    else if (key == "double_tap_action") c.DoubleTapBinding = val.ToLowerInvariant();
                    else if (key == "enable_mouse_pointer") c.EnableMousePointer = ParseBool(val, c.EnableMousePointer);
                    else if (key == "power_saver_auto") c.PowerSaverAuto = ParseBool(val, c.PowerSaverAuto);
                }
                else if (section == "bindings")
                {
                    // 手势 → 动作。值里的冒号（screenshot: / keys:）原样保留，只小写 builtin 部分由 Normalize 处理。
                    if (key == "swipe_up") c.SwipeUpBinding = val;
                    else if (key == "swipe_up_hover") c.HoverBinding = val;
                    else if (key == "swipe_left") c.SwipeLeftBinding = val;
                    else if (key == "swipe_right") c.SwipeRightBinding = val;
                    else if (key == "long_press") c.LongPressBinding = val;
                    else if (key == "tap") c.TapBinding = val;
                    else if (key == "double_tap") c.DoubleTapBinding = val;
                }
                else if (section == "dock")
                {
                    if (key == "mode") c.DockMode = val.ToLowerInvariant();
                    else if (key == "auto_dock") c.AutoDock = ParseBool(val, c.AutoDock);
                    else if (key == "dock_gap_dip") c.DockGapDip = ParseInt(val, c.DockGapDip);
                    else if (key == "bar_width_dip") c.BarWidthDip = ParseInt(val, c.BarWidthDip);
                    else if (key == "bar_height_dip") c.BarHeightDip = ParseInt(val, c.BarHeightDip);
                    else if (key == "bottom_margin_dip") c.BottomMarginDip = ParseInt(val, c.BottomMarginDip);
                }
                else if (section == "visual")
                {
                    if (key == "idle_alpha") c.IdleAlpha = ParseInt(val, c.IdleAlpha);
                    else if (key == "active_alpha") c.ActiveAlpha = ParseInt(val, c.ActiveAlpha);
                    else if (key == "adaptive") c.Adaptive = ParseBool(val, c.Adaptive);
                    else if (key == "adaptive_interval_ms") c.AdaptiveIntervalMs = ParseInt(val, c.AdaptiveIntervalMs);
                    else if (key == "adaptive_dark_lum") c.AdaptiveDarkLum = ParseInt(val, c.AdaptiveDarkLum);
                    else if (key == "adaptive_light_lum") c.AdaptiveLightLum = ParseInt(val, c.AdaptiveLightLum);
                    else if (key == "adaptive_fade_ms") c.AdaptiveFadeMs = ParseInt(val, c.AdaptiveFadeMs);
                    else if (key == "visibility_policy") c.VisibilityPolicy = val.ToLowerInvariant();
                    else if (key == "idle_fade_seconds") c.IdleFadeSeconds = ParseInt(val, c.IdleFadeSeconds);
                    else if (key == "force_solid") c.ForceSolid = ParseBool(val, c.ForceSolid);
                    else if (key == "backdrop") c.BackdropMode = BackdropManager.Normalize(val);
                    else if (key == "perf_log") c.PerfLog = ParseBool(val, c.PerfLog);
                    else if (key == "tray_icon") c.TrayIcon = val;
                }
                else if (section == "fullscreen")
                {
                    if (key == "mode") c.FullscreenMode = val.ToLowerInvariant();
                    else if (key == "dim_alpha") c.DimAlpha = ParseInt(val, c.DimAlpha);
                }
                else if (section == "eco")
                {
                    if (key == "mode") c.EcoQosMode = val.ToLowerInvariant();
                    else if (key == "idle_priority") c.EcoApplyIdlePriority = ParseBool(val, c.EcoApplyIdlePriority);
                    else if (key == "throttle") c.EcoApplyThrottle = ParseBool(val, c.EcoApplyThrottle);
                    else if (key == "ui_time_critical") c.EcoUiTimeCritical = ParseBool(val, c.EcoUiTimeCritical);
                    else if (key == "hold_ms") { int v; if (int.TryParse(val, out v)) c.EcoHoldMs = Math.Max(0, Math.Min(10000, v)); }
                }
                else if (section == "watchdog")
                {
                    if (key == "enabled") c.WatchdogEnabled = ParseBool(val, c.WatchdogEnabled);
                    else if (key == "timeout_ms") { int v; if (int.TryParse(val, out v)) c.WatchdogTimeoutMs = v; }
                }
                else if (section == "behavior")
                {
                    if (key == "allow_elevation") c.AllowElevation = ParseBool(val, c.AllowElevation);
                }
                else if (section == "startup")
                {
                    if (key == "first_run") c.FirstRun = ParseBool(val, c.FirstRun);
                }
            }
            c.Normalize();
            return c;
        }

        public void Normalize()
        {
            SwipeUpBinding = ActionCatalog.Normalize(SwipeUpBinding);
            HoverBinding = ActionCatalog.Normalize(HoverBinding);
            SwipeLeftBinding = ActionCatalog.Normalize(SwipeLeftBinding);
            SwipeRightBinding = ActionCatalog.Normalize(SwipeRightBinding);
            LongPressBinding = ActionCatalog.Normalize(LongPressBinding);
            TapBinding = ActionCatalog.Normalize(TapBinding);
            DoubleTapBinding = ActionCatalog.Normalize(DoubleTapBinding);
            // 托盘图标路径：允许 %USERPROFILE% 这类环境变量；空 = 用 exe 自带图标。
            TrayIcon = (TrayIcon ?? "").Trim();
            if (TrayIcon.Length > 0)
            {
                try { TrayIcon = Environment.ExpandEnvironmentVariables(TrayIcon); }
                catch { }
            }
            if (DockMode != "overlay_taskbar") DockMode = "above_taskbar";
            if (FullscreenMode != "normal" && FullscreenMode != "dim" && FullscreenMode != "hide") FullscreenMode = "dim";
            if (EcoQosMode == "desktop") EcoQosMode = "follow";   // 旧配置迁移
            if (EcoQosMode != "follow" && EcoQosMode != "off" && EcoQosMode != "always") EcoQosMode = "follow";
            if (WatchdogTimeoutMs < 5000) WatchdogTimeoutMs = 5000;
            if (WatchdogTimeoutMs > 60000) WatchdogTimeoutMs = 60000;
            if (HoverMs < 100) HoverMs = 100;
            if (HoverMs > 2000) HoverMs = 2000;
            if (SwipeThresholdDip < 8) SwipeThresholdDip = 8;
            if (SwipeThresholdDip > 80) SwipeThresholdDip = 80;
            if (TaskViewThresholdDip < 16) TaskViewThresholdDip = 16;
            if (TaskViewThresholdDip > 200) TaskViewThresholdDip = 200;
            // 两档必须有明确分界，且留出滞回空间
            if (TaskViewThresholdDip < SwipeThresholdDip + 16) TaskViewThresholdDip = SwipeThresholdDip + 16;
            if (SwipeStartDip < 4) SwipeStartDip = 4;
            if (SwipeStartDip > SwipeThresholdDip) SwipeStartDip = SwipeThresholdDip;
            if (HorizontalThresholdDip < 8) HorizontalThresholdDip = 8;
            if (HorizontalThresholdDip > 100) HorizontalThresholdDip = 100;
            if (DirectionAngleDeg < 5) DirectionAngleDeg = 5;
            if (DirectionAngleDeg > 60) DirectionAngleDeg = 60;
            if (DirectionRatio < 1.0) DirectionRatio = 1.0;
            if (DirectionRatio > 4.0) DirectionRatio = 4.0;
            if (FastTriggerVel < 40) FastTriggerVel = 40;
            if (FastTriggerVel > 2000) FastTriggerVel = 2000;
            if (AltTabStepDip < 24) AltTabStepDip = 24;
            if (AltTabStepDip > 200) AltTabStepDip = 200;
            if (AltTabMaxHoldMs < 1500) AltTabMaxHoldMs = 1500;
            if (AltTabMaxHoldMs > 20000) AltTabMaxHoldMs = 20000;
            if (HitPadTopDip < 0) HitPadTopDip = 0;
            if (HitPadTopDip > 60) HitPadTopDip = 60;
            if (HitPadXDip < 0) HitPadXDip = 0;
            if (HitPadXDip > 80) HitPadXDip = 80;
            if (MousePillPadDip < 0) MousePillPadDip = 0;
            if (MousePillPadDip > 24) MousePillPadDip = 24;
            DeviceSplit = NormalizeChoice(DeviceSplit, "auto", "auto", "true", "false");
            MouseHit = NormalizeChoice(MouseHit, "pill", "pill", "none", "hotspot");
            PenHit = NormalizeChoice(PenHit, "none", "none", "hotspot");
            DeviceFallback = NormalizeChoice(DeviceFallback, "mouse", "mouse", "touch");
            if (HoverToleranceMs < 0) HoverToleranceMs = 0;
            if (HoverToleranceMs > 300) HoverToleranceMs = 300;
            if (EdgeGuardDip < 0) EdgeGuardDip = 0;
            if (EdgeGuardDip > 30) EdgeGuardDip = 30;
            if (HandoffLockMs < 8) HandoffLockMs = 8;
            if (HandoffLockMs > 100) HandoffLockMs = 100;
            if (TapMaxMs < 100) TapMaxMs = 100;
            if (TapMaxMs > 500) TapMaxMs = 500;
            if (TapSlopDip < 4) TapSlopDip = 4;
            if (TapSlopDip > 20) TapSlopDip = 20;
            if (SettingsLongPressMs < 200) SettingsLongPressMs = 200;
            if (SettingsLongPressMs > 2000) SettingsLongPressMs = 2000;
            if (DockGapDip < 0) DockGapDip = 0;
            if (DockGapDip > 20) DockGapDip = 20;
            if (TabletCompactMaxDip < 24) TabletCompactMaxDip = 24;
            if (TabletExpandedMinDip > 100) TabletExpandedMinDip = 100;
            if (TabletExpandedMinDip < TabletCompactMaxDip) TabletExpandedMinDip = TabletCompactMaxDip;
            if (StandardTaskbarDip < 30) StandardTaskbarDip = 30;
            if (StandardTaskbarDip > 80) StandardTaskbarDip = 80;
            if (VisibilityPolicy != "touch" && VisibilityPolicy != "idle_fade") VisibilityPolicy = "always";
            if (IdleFadeSeconds < 1) IdleFadeSeconds = 1;
            if (IdleFadeSeconds > 60) IdleFadeSeconds = 60;
            if (AdaptiveIntervalMs < 100) AdaptiveIntervalMs = 100;
            if (AdaptiveIntervalMs > 1000) AdaptiveIntervalMs = 1000;
            if (AdaptiveLightLum < 0) AdaptiveLightLum = 0;
            if (AdaptiveDarkLum > 255) AdaptiveDarkLum = 255;
            if (AdaptiveDarkLum < AdaptiveLightLum + 20) AdaptiveDarkLum = AdaptiveLightLum + 20;
            if (AdaptiveDarkLum > 255) AdaptiveDarkLum = 255;
            if (AdaptiveFadeMs < 60) AdaptiveFadeMs = 60;
            if (AdaptiveFadeMs > 400) AdaptiveFadeMs = 400;
            if (BarWidthDip < 40) BarWidthDip = 40;
            if (BarWidthDip > 600) BarWidthDip = 600;
            if (BarHeightDip < 2) BarHeightDip = 2;
            if (BarHeightDip > 30) BarHeightDip = 30;
            if (BottomMarginDip < 0) BottomMarginDip = 0;
            if (IdleAlpha < 20) IdleAlpha = 20;
            if (IdleAlpha > 255) IdleAlpha = 255;
            if (ActiveAlpha < 20) ActiveAlpha = 20;
            if (ActiveAlpha > 255) ActiveAlpha = 255;
            if (DimAlpha < 10) DimAlpha = 10;
            if (DimAlpha > 255) DimAlpha = 255;
        }

        public string GetBinding(string gesture)
        {
            switch (gesture)
            {
                case "swipe_up": return SwipeUpBinding;
                case "swipe_up_hover": return HoverBinding;
                case "swipe_left": return SwipeLeftBinding;
                case "swipe_right": return SwipeRightBinding;
                case "long_press": return LongPressBinding;
                case "tap": return TapBinding;
                case "double_tap": return DoubleTapBinding;
                default: return ActionCatalog.Off;
            }
        }

        public void SetBinding(string gesture, string action)
        {
            action = ActionCatalog.Normalize(action);
            switch (gesture)
            {
                case "swipe_up": SwipeUpBinding = action; break;
                case "swipe_up_hover": HoverBinding = action; break;
                case "swipe_left": SwipeLeftBinding = action; break;
                case "swipe_right": SwipeRightBinding = action; break;
                case "long_press": LongPressBinding = action; break;
                case "tap": TapBinding = action; break;
                case "double_tap": DoubleTapBinding = action; break;
            }
        }

        public static string DefaultBinding(string gesture)
        {
            switch (gesture)
            {
                case "swipe_up": return ActionCatalog.Minimize;
                case "swipe_up_hover": return ActionCatalog.TaskView;
                case "swipe_left": return ActionCatalog.AltTabPrev;
                case "swipe_right": return ActionCatalog.AltTabNext;
                case "long_press": return ActionCatalog.ShotWinShiftS;
                default: return ActionCatalog.Off;
            }
        }

        public void Save(string path)
        {
            string content =
@"# Surface(TM) 小白条 - 配置（可在设置面板修改）
[gesture]
# 手势→动作绑定见文件末尾 [bindings]；这里只放判定参数
# 上滑后原地悬停多久触发悬停动作(毫秒)
hover_ms=" + HoverMs + @"
# 悬停松手容差(毫秒)：手指停住后松手略慢也按悬停算，避免变成普通上滑
hover_tolerance_ms=" + HoverToleranceMs + @"
# 启动位移(dip)：位移超过它才判定为“开始滑动”
swipe_start_dip=" + SwipeStartDip + @"
# 上滑提交阈值(dip)
swipe_threshold_dip=" + SwipeThresholdDip + @"
# 横滑提交阈值(dip)，与上滑分开可调
horizontal_threshold_dip=" + HorizontalThresholdDip + @"
# 方向判定：偏离水平线多少度以内算横滑；超出归纵向。长宽比是第二重条件
direction_angle_deg=" + DirectionAngleDeg + @"
direction_ratio=" + DirectionRatio.ToString("0.0", CultureInfo.InvariantCulture) + @"
# 速度触发阈值(dip/s)：超过就立刻执行，不等松手
fast_trigger_vel=" + FastTriggerVel + @"
# 第二档：继续上滑到这么远触发 Win+Tab 任务视图（dip）
taskview_threshold_dip=" + TaskViewThresholdDip + @"
# Alt+Tab 转盘：手指每滑这么远换一个窗口（dip）；按住 Alt 的最长时间（防卡键）
alt_tab_step_dip=" + AltTabStepDip + @"
alt_tab_max_hold_ms=" + AltTabMaxHoldMs + @"
# 触摸热区扩展(dip)：视觉不变，只放大可命中范围
hit_pad_top_dip=" + HitPadTopDip + @"
hit_pad_x_dip=" + HitPadXDip + @"
# 屏幕底边保护带(dip)：仅在自动隐藏任务栏贴屏幕底边时生效
edge_guard_dip=" + EdgeGuardDip + @"
# 起手方向锁定(ms)：窗口内不判方向，避免轻微抖动被当成上滑
handoff_lock_ms=" + HandoffLockMs + @"
# 动作后检测并关闭被同时唤起的开始菜单
start_menu_guard=" + (StartMenuGuard ? "true" : "false") + @"
# 快速点按穿透到下层：分层窗口下通过临时清空命中区域 + 投递一次真实点击实现
tap_through=" + (TapThrough ? "true" : "false") + @"

# 设备分流（阶段 1）：auto=先确认触摸能被识别成 TOUCH 再启用；true=强制启用；false=关闭。
# 启用后鼠标在透明 pad 上原生穿透（滚轮/右键/拖拽可用），触摸仍按热区拦截。
device_split=" + DeviceSplit + @"
mouse_hit=" + MouseHit + @"
mouse_pill_pad_dip=" + MousePillPadDip + @"
pen_hit=" + PenHit + @"
device_fallback=" + DeviceFallback + @"
tap_max_ms=" + TapMaxMs + @"
tap_slop_dip=" + TapSlopDip + @"
# 长按判定时长(ms)，动作由 [bindings] 的 long_press 决定
settings_long_press_ms=" + SettingsLongPressMs + @"
enable_mouse_pointer=" + (EnableMousePointer ? "true" : "false") + @"
# 省电：仅“电池供电 + Windows 节能模式已开启”时降档（约 15fps、静止不渲染），其余时间满帧
power_saver_auto=" + (PowerSaverAuto ? "true" : "false") + @"

[dock]
# above_taskbar = 贴在任务栏上缘 | overlay_taskbar = 覆盖在任务栏之上
mode=" + DockMode + @"
# 实时读取 Shell_TrayWnd 矩形（小任务栏/自动隐藏/DPI 变化都能跟随）
auto_dock=" + (AutoDock ? "true" : "false") + @"
# 条与任务栏上缘的间隙(dip)；0 = 物理贴住，仍强制保留 1px 防止压住任务栏上沿描边
dock_gap_dip=" + DockGapDip + @"
bar_width_dip=" + BarWidthDip + @"
# 可见条高度 = 窗口高度（无任何放大命中带）
bar_height_dip=" + BarHeightDip + @"
bottom_margin_dip=" + BottomMarginDip + @"

[tablet]
# 读 HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\ExpandableTaskbar
tablet_registry=" + (TabletRegistry ? "true" : "false") + @"
# 任务栏高度（dip）判据：< compact 为精简；> expanded 为触控放大；否则按标准
standard_taskbar_dip=" + StandardTaskbarDip + @"
tablet_compact_max_dip=" + TabletCompactMaxDip + @"
tablet_expanded_min_dip=" + TabletExpandedMinDip + @"

[visual]
idle_alpha=" + IdleAlpha + @"
active_alpha=" + ActiveAlpha + @"
# 显隐策略: always = 常显 | touch = 触摸时显示 | idle_fade = 空闲后淡出
visibility_policy=" + VisibilityPolicy + @"
idle_fade_seconds=" + IdleFadeSeconds + @"
# 自适应反色：采样条带下方像素亮度，白底变深色条、深底保持白色
adaptive=" + (Adaptive ? "true" : "false") + @"
adaptive_interval_ms=" + AdaptiveIntervalMs + @"
# 滞回：亮度 >= dark_lum 切深色；<= light_lum 切白色；中间保持当前状态
adaptive_dark_lum=" + AdaptiveDarkLum + @"
adaptive_light_lum=" + AdaptiveLightLum + @"
adaptive_fade_ms=" + AdaptiveFadeMs + @"
# 强制纯色外观：true = 不使用系统 backdrop，直接画圆角纯色条
force_solid=" + (ForceSolid ? "true" : "false") + @"
# 背景模式: auto = 纯色圆角；也可填 transparent / dark / solid（玻璃材质已移除）
backdrop=" + BackdropMode + @"
# 性能日志：每秒输出一次帧耗时/掉帧/指针延迟统计
perf_log=" + (PerfLog ? "true" : "false") + @"
# 托盘图标：留空 = 用程序自带的图标；也可填一个 .ico 文件的完整路径。
# 必须是用多尺寸（16/20/24/32/48/256 等）打包的 ico；不支持 png，找不到或格式不对会静默回落到自带图标。
tray_icon=" + TrayIcon + @"

[fullscreen]
# 全屏应用时: normal = 不变 | dim = 变淡 | hide = 隐藏
mode=" + FullscreenMode + @"
dim_alpha=" + DimAlpha + @"

[eco]
# 效率模式（EcoQoS）：off = 始终关闭（默认）| follow = 跟随系统电源状态 | always = 始终开启
# 只作用于本进程的非关键线程；UI/渲染/手势线程始终显式豁免。
mode=" + EcoQosMode + @"
# 以下四项可单独关闭，用于定位卡顿来源（A/B 实测）
idle_priority=" + (EcoApplyIdlePriority ? "true" : "false") + @"
throttle=" + (EcoApplyThrottle ? "true" : "false") + @"
ui_time_critical=" + (EcoUiTimeCritical ? "true" : "false") + @"
hold_ms=" + EcoHoldMs + @"

[watchdog]
# 假死自愈：UI 线程每 2 秒写一次心跳；独立线程超过 timeout_ms 没看到心跳，
# 就写日志并结束进程后自动重启。5 分钟内重启超过 3 次会停手，避免无限循环。
enabled=" + (WatchdogEnabled ? "true" : "false") + @"
timeout_ms=" + WatchdogTimeoutMs + @"

[behavior]
# 管理员助手：目标窗口以管理员身份运行时（UIPI 拒绝普通进程操作），
# 是否允许按需拉起一个提权助手来处理最小化/还原/移动。开启后首次需要时会弹一次 UAC。
allow_elevation=" + (AllowElevation ? "true" : "false") + @"

[startup]
# 首次运行标记：启动时读到 true 会自动打开设置面板，面板真正打开后写回 false
first_run=" + (FirstRun ? "true" : "false") + @"

[bindings]
# 手势 = 动作。动作目录：
#   off | minimize | taskview | desktop | alt_tab_next | alt_tab_prev | settings
#   screenshot:prtscn | screenshot:alt_prtscn | screenshot:win_prtscn | screenshot:win_shift_s
#   keys:CTRL+ALT+T   （任意组合键，键名见设置面板说明）
long_press=" + LongPressBinding + @"
swipe_up=" + SwipeUpBinding + @"
swipe_up_hover=" + HoverBinding + @"
swipe_left=" + SwipeLeftBinding + @"
swipe_right=" + SwipeRightBinding + @"
tap=" + TapBinding + @"
double_tap=" + DoubleTapBinding + @"
";
            File.WriteAllText(path, content, Encoding.UTF8);
        }

        /// <summary>
        /// 把出厂默认值落一份，供“恢复默认”和用户对照。
        /// 每次都重写：这份文件是参考值，不是用户数据；只写不覆盖会导致它永远停在旧默认。
        /// </summary>
        public static void WriteDefaultsIfMissing(string path)
        {
            try { new Config().Save(path); } catch { }
        }

        private static int ParseInt(string s, int def)
        {
            int v;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        private static double ParseDouble(string s, double def)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        private static bool ParseBool(string s, bool def)
        {
            string v = s.ToLowerInvariant();
            if (v == "true" || v == "1" || v == "yes" || v == "on") return true;
            if (v == "false" || v == "0" || v == "no" || v == "off") return false;
            return def;
        }

        private static string NormalizeChoice(string value, string fallback, params string[] allowed)
        {
            if (!string.IsNullOrEmpty(value))
            {
                string v = value.Trim().ToLowerInvariant();
                foreach (string a in allowed)
                    if (v == a) return v;
            }
            return fallback;
        }

        public static void WriteDefaultIfMissing(string path)
        {
            if (File.Exists(path)) return;
            // 新建配置就是首次运行：把标记写进文件，等设置面板真正打开后由 AppHost 清掉。
            Config c = new Config();
            c.FirstRun = true;
            c.Save(path);
        }
    }
}
