using System;

namespace HomeIndicatorWinUI
{
    public enum GestureVisual
    {
        Idle,
        Pressed,
        Vertical,
        Horizontal,
        Hover
    }

    public interface IGestureHost
    {
        void SetVisual(GestureVisual visual, double progress);
        void GestureAction(string action, string reason);
        /// <summary>垂直拖动时回调累计位移（DIP，向下为正），用于条 1:1 跟手。</summary>
        void DragFollow(double dyDip);
        /// <summary>松手回调释放速度（DIP/s，向下为正），用于惯性 + 吸附回落。</summary>
        void DragEnd(double velocityDipPerSec);
        /// <summary>第二档触发时的确认反馈（条自身闪一下），不新增窗口。</summary>
        void ConfirmPulse();
        /// <summary>持续型动作开始（按住修饰键）。返回 false 表示未进入，调用方不得回落成一次性动作。</summary>
        bool BeginContinuous(string action, int dir);
        /// <summary>持续型动作走一格：+1 下一个，-1 上一个。</summary>
        void ContinuousStep(int dir);
        /// <summary>持续型动作结束；cancel=true 走取消路径（Esc 再抬键）。</summary>
        void EndContinuous(bool cancel);
    }

    /// <summary>
    /// 与 UI 无关的手势判定。坐标单位是 DIP（WinUI 指针位置本来就是 DIP）。
    /// </summary>
    public class GestureEngine
    {
        private enum Mode { None, Vertical, Horizontal, Triggered }

        private readonly IGestureHost _host;
        private Config _cfg;

        private bool _active;
        private uint _pointerId;
        private string _pointerType = "UNKNOWN";
        private double _downX, _downY;
        private double _lastX, _lastY;
        private long _downTime;
        private long _lastMoveTime;

        private Mode _mode = Mode.None;
        private bool _actionFired;
        private bool _dragging;
        private double _velY;          // DIP/s，向下为正（EMA 平滑，仅用于拖拽/日志）

        private bool _pendingTap;
        private long _pendingTapTime;
        private double _pendingTapX, _pendingTapY;
        private bool _tapThroughRequested;

        // 一次手势（按下→抬起）只允许消费一个动作。
        // _actionFired 一旦置位，后续任何判定都只写 SECOND_ACTION_BLOCKED，不再下发。
        private long _gestureSeq;
        private int _gestureActionCount;
        private long _lastEventMs;     // 最近一次 pointer 事件进入应用的时间（TickCount64 ms）
        private long _rawDownTs, _rawLastTs;  // 指针设备自己的时间戳（µs），只用于两端相减
        private long _crossMs;         // 越过阈值的那一帧
        private long _lastVerboseLogMs; // 逐帧诊断日志节流：拖动中每帧写盘会直接造成顿挫

        // 持续型动作（Alt+Tab 转盘）：触发后手势不结束，横向位移按格换算成 Tab/Shift+Tab。
        private bool _wheel;
        private double _wheelTriggerX;
        private int _wheelSteps;
        private int _wheelDirBase;
        private long _wheelStartMs;

        private const int DoubleTapMs = 360;

        public GestureEngine(IGestureHost host, Config cfg)
        {
            _host = host;
            _cfg = cfg;
        }

        public bool IsActive { get { return _active; } }
        // 本次手势是否已经产出过动作。长按等其它入口也要看这个，避免同一手势二次触发。
        public bool ActionFired { get { return _actionFired; } }
        public double DownX { get { return _downX; } }
        public double DownY { get { return _downY; } }

        public void SetConfig(Config c) { _cfg = c; }

        private double SwipeThreshold { get { return _cfg.SwipeThresholdDip; } }
        private double HorizontalThreshold { get { return _cfg.HorizontalThresholdDip; } }
        private double StartThreshold { get { return _cfg.SwipeStartDip; } }
        private double HoldThreshold { get { return SwipeThreshold * 1.5; } }
        // 快速上甩：位移门槛沿用 iPadOS 的“一小段”——6dip（= max(6, 启动位移×0.75)），
        // 低于它按点按处理，避免“轻点 = 最小化”。
        // 速度门槛 220dip/s（整段平均速度）。旧值 900dip/s 是按旧的“逐帧 EMA”标定的，
        // 那个 EMA 把合并帧的位移除以 1ms，会瞬间飙到 5000+，所以 900 实际极其容易满足；
        // 换成与采样率无关的平均速度后必须按同一物理量重新标定：
        // 真机注入的 15dip 快甩落在 47–62ms（240–320dip/s），慢拖 10dip/94ms≈106dip/s、
        // 15dip/375ms≈40dip/s。220 在“快甩下限”之下留出抖动余量，又远高于慢拖上限。
        private const double FlickMinVel = 220.0;
        private double FlickMinDip { get { return Math.Max(6.0, StartThreshold * 0.75); } }
        // 悬停松手容差：手指停住后稍微慢一点松手，也按悬停算，而不是退化成普通上滑
        private double HoverMinIdleOnUp { get { return Math.Max(80, _cfg.HoverMs - _cfg.HoverToleranceMs); } }
        private double TapSlop { get { return _cfg.TapSlopDip; } }
        private double DoubleTapSlop { get { return 24; } }

        /// <summary>取出一次“快速点按应穿透”的请求（取出后清除）。</summary>
        public bool TakeTapThroughRequest()
        {
            bool v = _tapThroughRequested;
            _tapThroughRequested = false;
            return v;
        }

        public void OnDown(uint id, string ptype, double x, double y, long now, long evtMs = 0)
        {
            _lastEventMs = now;
            _rawDownTs = evtMs;
            _rawLastTs = evtMs;
            _crossMs = 0;
            if (_active)
            {
                AppLog.Write("POINTER down ignored reason=already_active id=" + id);
                return;
            }
            _gestureSeq++;
            _gestureActionCount = 0;
            _active = true;
            _pointerId = id;
            _pointerType = ptype;
            _downX = x; _downY = y;
            _lastX = x; _lastY = y;
            _downTime = now;
            _lastMoveTime = now;
            _mode = Mode.None;
            _actionFired = false;
            AppLog.Write("POINTER down type=" + ptype + " id=" + id + " dip=" + x.ToString("0.0") + "," + y.ToString("0.0"));
        }

        public void OnMove(uint id, double x, double y, long now, long evtMs = 0)
        {
            if (!_active || id != _pointerId) return;
            _lastEventMs = now;
            if (evtMs > 0) _rawLastTs = evtMs;
            double totalDx = x - _downX;
            double totalDy = y - _downY;
            // 采样率无关：累计位移到 2dip 才更新一次速度与“最后移动时间”。
            // 旧写法每帧都把 _lastX/_lastY 前移，120Hz 触摸每帧只有 1~2dip，
            // 阈值永远达不到 → 速度恒为 0，_lastMoveTime 也冻结，
            // 连续慢滑 300ms 后会被误判成“停住悬停”。
            double dxs = x - _lastX;
            double dys = y - _lastY;
            if (Math.Abs(dxs) >= 2 || Math.Abs(dys) >= 2)
            {
                double dtSec = Math.Max(1, now - _lastMoveTime) / 1000.0;
                double instVy = dys / dtSec;
                if (instVy < -20000) instVy = -20000;   // 防瞬移/丢帧造成的速度尖峰
                if (instVy > 20000) instVy = 20000;
                _lastMoveTime = now;
                _velY = _velY * 0.55 + instVy * 0.45;   // 释放速度用平滑值，避免最后一帧抖一下就甩飞
                _lastX = x; _lastY = y;
            }

            if (_wheel)
            {
                // 持续型：整段手势都归转盘，不再走一次性判定
                StepWheel(x, now);
                return;
            }

            // 手指一抬就跟随：不等方向锁定、不等速度判定、不等越线。
            // 这是“跟手”的关键——旧版要等 8~14dip 的方向锁定后才第一次 DragFollow，
            // 快速滑动时那几帧条是冻住的，松手后一次性补上，看起来就是顿挫/不跟手。
            // 只跟“主要向上”的位移，横向滑动不牵动条。
            if (totalDy < -1.5 && -totalDy >= Math.Abs(totalDx) * 0.6)
            {
                if (!_dragging)
                {
                    _dragging = true;
                    AppLog.Write("DRAG engaged dy=" + totalDy.ToString("0.0"));
                }
                _host.DragFollow(totalDy);
            }

            if (_mode == Mode.None)
            {
                double adx = Math.Abs(totalDx);
                double ady = Math.Abs(totalDy);
                double mag = Math.Sqrt(totalDx * totalDx + totalDy * totalDy);
                // 方向锁定门槛：累积位移超过 10dip 就把方向钉死，本手势内不再改判。
                // 旧版按“主轴 ≥ 副轴 × 0.8”判，斜一点就摇摆在两者之间；现在用角度 + 长宽比双条件。
                double lockDip = Math.Max(10.0, StartThreshold);
                if (mag < lockDip)
                {
                    if (now - _downTime < _cfg.HandoffLockMs) return;
                    return;
                }

                double angleFromHorizontal = Math.Atan2(ady, adx) * 180.0 / Math.PI;
                // 横滑要同时满足：偏离水平 <= 容差角，且横向位移明显大于纵向。
                // 不满足的一律归纵向——上滑是主用法，模糊地带偏向纵向。
                bool horizontal = angleFromHorizontal <= _cfg.DirectionAngleDeg
                                  && adx >= ady * _cfg.DirectionRatio;
                _mode = horizontal ? Mode.Horizontal : Mode.Vertical;
                AppLog.Write("DIRECTION lock mode=" + _mode +
                             " dx=" + totalDx.ToString("0.0") + " dy=" + totalDy.ToString("0.0") +
                             " angle=" + angleFromHorizontal.ToString("0.0") +
                             " tol=" + _cfg.DirectionAngleDeg + "deg" +
                             " ratio=" + _cfg.DirectionRatio.ToString("0.0") +
                             " adx=" + adx.ToString("0.0") + " ady=" + ady.ToString("0.0") +
                             " lock_dip=" + mag.ToString("0.0"));
            }

            if (_mode == Mode.Vertical)
            {
                // 条已经在上面统一按 1:1 跟过了，这里只做判定与视觉进度
                double up = -totalDy;
                double progress = up <= 0 ? 0 : Math.Min(1.0, up / (HoldThreshold * 2));
                _host.SetVisual(GestureVisual.Vertical, progress);
                if (now - _lastVerboseLogMs >= 50)
                {
                    _lastVerboseLogMs = now;
                    AppLog.Write("GESTURE vertical dy=" + totalDy.ToString("0.0") +
                                 " progress=" + progress.ToString("0.00") +
                                 " vy=" + _velY.ToString("0"));
                }
                TryHover(now);
            }
            else if (_mode == Mode.Horizontal)
            {
                _host.SetVisual(GestureVisual.Horizontal, 0);
                if (now - _lastVerboseLogMs >= 50)
                {
                    _lastVerboseLogMs = now;
                    AppLog.Write("GESTURE horizontal dx=" + totalDx.ToString("0.0") + " vy=" + _velY.ToString("0"));
                }
                // 横滑没有“悬停”语义，越线即触发。
                if (!_actionFired && Math.Abs(totalDx) >= HorizontalThreshold)
                {
                    string binding = totalDx > 0 ? _cfg.SwipeRightBinding : _cfg.SwipeLeftBinding;
                    _crossMs = now;
                    _mode = Mode.Triggered;
                    AppLog.Write("GESTURE horizontal_cross dx=" + totalDx.ToString("0.0") +
                                 " threshold=" + HorizontalThreshold + " binding=" + binding);
                    if (ActionCatalog.IsContinuous(binding))
                    {
                        BeginWheel(binding, totalDx > 0 ? 1 : -1, x, now);
                    }
                    else
                    {
                        Fire(binding, "horizontal_immediate");
                    }
                }
            }
        }

        // 上滑两档不再在滑动过程中各自触发：统一在 OnUp 里按最终距离裁决，
        // 保证一次手势只会产出一个动作（越过长程阈值时短程动作直接作废）。

        /// <summary>
        /// 进入持续型动作。注意：这里不能回落到 Fire()，否则“一滑就触发、后续格子全丢”。
        /// host 拒绝（例如物理 Alt 正按着）时整段手势就此作废，日志留证。
        /// </summary>
        private void BeginWheel(string action, int dir, double x, long now)
        {
            if (!_host.BeginContinuous(action, dir))
            {
                AppLog.Write("WHEEL skipped binding=" + action + " dir=" + dir +
                             " reason=host_refused t_ms=" + now);
                return;
            }
            _wheel = true;
            _actionFired = true;              // 持续型动作同样消费掉本次手势
            _gestureActionCount++;
            _wheelTriggerX = x;
            _wheelDirBase = dir;
            _wheelSteps = dir;
            _wheelStartMs = now;
            AppLog.Write("WHEEL armed binding=" + action + " base=" + dir +
                         " step_dip=" + _cfg.AltTabStepDip + " t_ms=" + now +
                         " gesture=" + _gestureSeq + " action_seq=" + _gestureActionCount +
                         " cross_to_arm_ms=" + (now - _crossMs));
        }

        /// <summary>
        /// 位移换算成格数：每格 AltTabStepDip，四舍五入到最近的格。
        /// 每次跨过格边界就立刻发一个 Tab/Shift+Tab，反向移动同样实时回退。
        /// </summary>
        private void StepWheel(double x, long now)
        {
            double dx = x - _wheelTriggerX;
            int stepDip = Math.Max(24, _cfg.AltTabStepDip);
            int want = _wheelDirBase + (int)Math.Round(dx / stepDip, MidpointRounding.AwayFromZero);
            if (want == _wheelSteps) return;

            while (_wheelSteps < want)
            {
                _wheelSteps++;
                _host.ContinuousStep(1);
                LogWheelStep(now, dx, 1);
            }
            while (_wheelSteps > want)
            {
                _wheelSteps--;
                _host.ContinuousStep(-1);
                LogWheelStep(now, dx, -1);
            }
        }

        private void LogWheelStep(long now, double dx, int dir)
        {
            AppLog.Write("WHEEL move dx=" + dx.ToString("0.0") + " n=" + _wheelSteps +
                         " key=" + (dir > 0 ? "TAB" : "SHIFT+TAB") +
                         " t_evt_ms=" + _lastEventMs + " t_act_ms=" + now +
                         " event_to_action_ms=" + (now - _lastEventMs) +
                         " since_begin_ms=" + (now - _wheelStartMs));
        }

        public void OnUp(uint id, double x, double y, long now, long evtMs = 0)
        {
            if (!_active || id != _pointerId) return;
            _lastEventMs = now;
            if (evtMs > 0) _rawLastTs = evtMs;
            double totalDx = x - _downX;
            double totalDy = y - _downY;
            long duration = now - _downTime;

            AppLog.Write("POINTER up type=" + _pointerType + " id=" + id + " dx=" + totalDx.ToString("0.0") +
                         " dy=" + totalDy.ToString("0.0") + " duration_ms=" + duration +
                         " mode=" + _mode + " fired=" + _actionFired);

            if (_wheel)
            {
                // 松手即确认：抬 Alt，系统把当前选框切过去。
                _wheel = false;
                AppLog.Write("WHEEL confirm_by_release steps=" + _wheelSteps +
                             " dx=" + totalDx.ToString("0.0") +
                             " duration_ms=" + duration + " t_act_ms=" + now);
                _host.EndContinuous(false);
                if (_dragging)
                {
                    _dragging = false;
                    _host.DragEnd(0);
                }
                Reset();
                return;
            }

            string verdict = "none";
            double up = -totalDy;
            // 采样稀疏（一帧都没采到）时方向锁可能来不及建立：只要最终位移明显向上，
            // 并且已经达到第一档距离或构成快速上甩，就按上滑裁决，不再要求 _mode==Vertical。
            double upSpeed = duration > 0 ? up / duration * 1000.0 : 0;
            // 甩动速度用“整段平均速度”，不用单帧峰值：触摸/鼠标都可能把多帧位移合并成
            // 一个大 delta + 极小 dt，峰值会瞬间飙到几千，导致慢滑被误判成快甩。
            // 平均速度与采样率无关，60/120Hz 结果一致。
            bool upDominant = totalDy < 0 && up >= Math.Abs(totalDx) * 0.6;
            double flickMinDip = FlickMinDip;
            bool directUp = upDominant && (up >= SwipeThreshold || (up >= flickMinDip && upSpeed >= FlickMinVel));
            if (_mode == Mode.Triggered || _actionFired)
            {
                verdict = "already_consumed";
                AppLog.Write("GESTURE result=already_fired action_count=" + _gestureActionCount);
            }
            else if (_mode == Mode.Vertical || (_mode == Mode.None && directUp))
            {
                // 落点优先于速度：先看总行程，再看速度捷径。
                // - 行程 >= 第二档阈值：一律任务视图，不管甩得多快、松手前有没有停住；
                // - 行程 < 第二档阈值：够第一档距离或构成快速甩动 → 第一档动作（默认最小化）；
                // - 两个分支互斥，一次手势只提交一个动作。
                bool flick = IsUpFlick(up, upSpeed);
                bool stage2 = up >= _cfg.TaskViewThresholdDip;
                string how = _mode == Mode.None ? " unlocked" : "";
                if (stage2)
                {
                    verdict = "taskview";
                    AppLog.Write("GESTURE stage2_commit up=" + up.ToString("0.0") +
                                 " threshold=" + _cfg.TaskViewThresholdDip +
                                 " vy=" + upSpeed.ToString("0") + " flick=" + flick +
                                 " mode=" + _mode + how +
                                 " action=" + ActionCatalog.TaskView);
                    _host.ConfirmPulse();
                    Fire(ActionCatalog.TaskView, "taskview_release");
                }
                else if (up >= SwipeThreshold || flick)
                {
                    verdict = flick ? "swipe_up_flick" : "swipe_up";
                    AppLog.Write("GESTURE vertical_commit up=" + up.ToString("0.0") +
                                 " threshold=" + SwipeThreshold + " vy=" + upSpeed.ToString("0") +
                                 " flick=" + flick + " mode=" + _mode + how +
                                 " binding=" + _cfg.SwipeUpBinding +
                                 " stage2=False");
                    Fire(_cfg.SwipeUpBinding, verdict);
                }
                else if (up >= HoldThreshold && now - _lastMoveTime >= HoverMinIdleOnUp)
                {
                    // 松手时的悬停容差：已经停住但还没到 HoverMs 就松手，也算悬停
                    verdict = "hover";
                    AppLog.Write("GESTURE hover_detected reason=release_tolerance up=" + up.ToString("0.0") +
                                 " idle_ms=" + (now - _lastMoveTime) + " binding=" + _cfg.HoverBinding);
                    _host.SetVisual(GestureVisual.Hover, 1);
                    Fire(_cfg.HoverBinding, "hover_release");
                }
            }
            else if (_mode == Mode.Horizontal && Math.Abs(totalDx) >= HorizontalThreshold)
            {
                string binding = totalDx > 0 ? _cfg.SwipeRightBinding : _cfg.SwipeLeftBinding;
                verdict = "horizontal";
                AppLog.Write("GESTURE horizontal_commit dx=" + totalDx.ToString("0.0") + " binding=" + binding);
                Fire(binding, "horizontal_swipe");
            }
            else if (_mode == Mode.None)
            {
                double dist = Math.Sqrt(totalDx * totalDx + totalDy * totalDy);
                // 固定入口（不参与自定义）：向下短促滑 → 打开设置。
                // 选它是因为上与左右都被手势占满，向下短滑不与截屏同源，误触代价只是弹面板。
                if (totalDy >= 24 && duration <= 500 && Math.Abs(totalDx) <= 16)
                {
                    verdict = "fixed_swipe_down";
                    AppLog.Write("GESTURE fixed_swipe_down dy=" + totalDy.ToString("0.0") +
                                 " duration=" + duration + " action=settings");
                    Fire("settings", "fixed_swipe_down");
                }
                else if (duration <= _cfg.TapMaxMs && dist <= TapSlop)
                {
                    if (_cfg.TapThrough && _cfg.TapBinding == "off" && _cfg.DoubleTapBinding == "off")
                    {
                        _tapThroughRequested = true;
                        AppLog.Write("GESTURE result=tap_through duration=" + duration + " dist=" + dist.ToString("0.0"));
                    }
                    else
                    {
                        HandleTap(x, y, now);
                    }
                }
                else if (duration > _cfg.TapMaxMs)
                {
                    // 方向始终不明确：不做任何动作，避免与系统底部手势抢
                    AppLog.Write("GESTURE result=ambiguous_handoff duration=" + duration + " dist=" + dist.ToString("0.0"));
                }
            }
            else
            {
                AppLog.Write("GESTURE result=below_threshold");
            }

            AppLog.Write("GESTURE adjudicate gesture=" + _gestureSeq +
                         " mode=" + _mode +
                         " up=" + (-totalDy).ToString("0.0") +
                         " down=" + totalDy.ToString("0.0") +
                         " dx=" + totalDx.ToString("0.0") +
                         " duration_ms=" + duration +
                         " verdict=" + verdict +
                         " actions=" + _gestureActionCount +
                         " second_trigger=" + (_gestureActionCount > 1 ? "YES" : "no"));

            if (_dragging)
            {
                _dragging = false;
                AppLog.Write("DRAG release vel=" + _velY.ToString("0") + "dip/s");
                _host.DragEnd(_velY);
            }

            Reset();
        }

        public void Tick(long now)
        {
            if (!_active) return;

            if (_wheel)
            {
                // 超时保护：真手指长时间不动也绝不把 Alt 留在按下状态
                if (now - _wheelStartMs > _cfg.AltTabMaxHoldMs)
                {
                    AppLog.Write("WHEEL timeout held_ms=" + (now - _wheelStartMs) +
                                 " max_ms=" + _cfg.AltTabMaxHoldMs + " steps=" + _wheelSteps);
                    _wheel = false;
                    _host.EndContinuous(false);
                }
                return;
            }

            if (_mode == Mode.Vertical)
            {
                // 滑动过程中只判悬停；上滑两档全部留到 OnUp 统一裁决，
                // 否则沿用旧的“越线即触发”会让一次手势先最小化、再开任务视图。
                TryHover(now);
            }

            if (_pendingTap && now - _pendingTapTime > DoubleTapMs)
            {
                _pendingTap = false;
                if (_cfg.TapBinding != "off") Fire(_cfg.TapBinding, "tap");
                // 双击窗口结束后仍只算一次轻点：穿透要补发，否则条会“吃掉”这次点击。
                else if (_cfg.TapThrough)
                {
                    _tapThroughRequested = true;
                    AppLog.Write("GESTURE tap_through_deferred after_ms=" + (now - _pendingTapTime));
                }
            }
        }

        /// <summary>快速上甩：速度够大且已有可辨识位移，就按上滑提交（iPadOS 的“甩一下就走”）。
        /// 速度取“峰值瞬时速度 / EMA / 全程平均”三者最大值，采样稀疏（60Hz、甚至一帧都没有）时也能判。</summary>
        private bool IsUpFlick(double up, double upSpeed)
        {
            return upSpeed >= FlickMinVel && up >= FlickMinDip;
        }

        private void TryHover(long now)
        {
            if (!_active || _mode != Mode.Vertical || _actionFired) return;
            double up = _downY - _lastY;
            if (up < HoldThreshold) return;
            if (now - _lastMoveTime < _cfg.HoverMs) return;

            // 置位交给 Fire() 统一做，避免这里先置位后被消费 guard 拦掉。
            _mode = Mode.Triggered;
            AppLog.Write("GESTURE hover_detected up=" + up.ToString("0.0") +
                         " idle_ms=" + (now - _lastMoveTime) + " binding=" + _cfg.HoverBinding);
            _host.SetVisual(GestureVisual.Hover, 1);
            Fire(_cfg.HoverBinding, "hover");
        }

        private void HandleTap(double x, double y, long now)
        {
            if (_cfg.TapBinding == "off" && _cfg.DoubleTapBinding == "off")
            {
                AppLog.Write("GESTURE result=tap_ignored reason=disabled");
                return;
            }

            if (_cfg.DoubleTapBinding != "off")
            {
                if (_pendingTap)
                {
                    double ddx = x - _pendingTapX;
                    double ddy = y - _pendingTapY;
                    double d = Math.Sqrt(ddx * ddx + ddy * ddy);
                    if (now - _pendingTapTime <= DoubleTapMs && d <= DoubleTapSlop)
                    {
                        _pendingTap = false;
                        AppLog.Write("GESTURE double_tap binding=" + _cfg.DoubleTapBinding);
                        Fire(_cfg.DoubleTapBinding, "double_tap");
                        return;
                    }
                }
                _pendingTap = true;
                _pendingTapTime = now;
                _pendingTapX = x; _pendingTapY = y;
                AppLog.Write("GESTURE tap_pending binding=" + _cfg.TapBinding);
                return;
            }

            AppLog.Write("GESTURE tap binding=" + _cfg.TapBinding);
            Fire(_cfg.TapBinding, "tap");
        }

        public void Cancel()
        {
            if (!_active) return;
            AppLog.Write("POINTER cancel type=" + _pointerType + " id=" + _pointerId);
            if (_wheel)
            {
                // 取消路径：Esc 退回原窗口，再抬 Alt
                _wheel = false;
                _host.EndContinuous(true);
            }
            if (_dragging)
            {
                _dragging = false;
                _host.DragEnd(0);
            }
            Reset();
        }
        private void Fire(string action, string reason)
        {
            if (string.IsNullOrEmpty(action) || action == "off") return;
            // 一次手势一个动作：动作一旦确定，本手势后续所有判定只留证、不下发。
            if (_actionFired)
            {
                AppLog.Write("SECOND_ACTION_BLOCKED gesture=" + _gestureSeq +
                             " action=" + action + " reason=" + reason +
                             " mode=" + _mode + " action_count=" + _gestureActionCount);
                return;
            }
            _actionFired = true;
            _gestureActionCount++;
            long now = Environment.TickCount64;
            long cross = _crossMs > 0 ? _crossMs : now;
            // 硬指标三条：
            //  os_evt_span_us —— 从按下事件到这次移动事件，指针设备自己的时间轴（排除应用侧开销）
            //  cross_to_action_ms —— 越过阈值那一帧 → 动作下发（应用侧判定延迟）
            //  since_down_ms —— 按下 → 动作下发（用户体感的总延迟）
            AppLog.Write("ACTION fire action=" + action + " reason=" + reason +
                         " pointer=" + _pointerType +
                         " gesture=" + _gestureSeq + " action_seq=" + _gestureActionCount +
                         " t_evt_ms=" + _lastEventMs + " t_cross_ms=" + cross + " t_act_ms=" + now +
                         " delay_ms=" + (now - _lastEventMs) +
                         " cross_to_action_ms=" + (now - cross) +
                         " since_down_ms=" + (now - _downTime) +
                         " os_evt_span_us=" + (_rawLastTs - _rawDownTs));
            _host.GestureAction(action, reason);
        }

        private void Reset()
        {
            _active = false;
            _mode = Mode.None;
            _actionFired = false;
            _dragging = false;
            _velY = 0;
            _crossMs = 0;
            _wheel = false;
            _wheelSteps = 0;
            _host.SetVisual(GestureVisual.Idle, 0);
        }
    }
}
