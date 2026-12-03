using System;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 胶囊位置过渡：单调缓动插值（smootherstep），不是弹簧。
    ///
    /// 为什么不用弹簧：
    /// - 临界阻尼弹簧在“目标中途变化”时会把速度一起带过去，位移虽不过冲，但方向和速度会连续变化，
    ///   低帧率下积分误差会累积，视觉上仍然会“追一下、慢一下”。
    /// - 普通弹簧/阻尼弹簧在 ζ&lt;1 时本来就会越过目标再回来，直接违反“绝不回弹”。
    ///
    /// 这里的位置只由时间决定：pos = from + (to - from) * Ease(t)，t = 已用时长 / 规划时长。
    /// Ease 在 [0,1] 上单调、端点精确为 0/1，所以：
    /// - 每一帧都不会越过目标（不会超调，也就不会回弹）；
    /// - 掉帧只是跳过若干采样点，t 仍然单调递增，位置依旧单调；
    /// - 目标中途变化时，from 取“当前实际位置”，重新计时，不会先跳回旧目标。
    /// </summary>
    internal sealed class PillTween
    {
        /// <summary>当前位置（胶囊中心 X / 胶囊底边 Y，物理像素）。</summary>
        public double X { get; private set; }
        public double Y { get; private set; }

        /// <summary>是否仍在过渡中。</summary>
        public bool Active { get; private set; }

        /// <summary>本次规划的总时长（毫秒），便于日志/测试核对。</summary>
        public int DurationMs { get; private set; }

        /// <summary>本次规划已经推进的帧数。</summary>
        public int Frames { get; private set; }

        private double _fromX, _fromY, _toX, _toY;
        private long _startMs;
        private long _lastStepMs;

        public const int MinDurationMs = 110;
        public const int MaxDurationMs = 200;

        /// <summary>smootherstep：6t^5-15t^4+10t^3。单调，且两端一阶/二阶导数为 0（起步和收尾都不生硬）。</summary>
        public static double Ease(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return t * t * t * (t * (t * 6 - 15) + 10);
        }

        /// <summary>按距离规划时长：小位移不拖沓，大位移不突兀。</summary>
        public static int DurationFor(double distance)
        {
            double ms = MinDurationMs + distance * 0.55;
            if (ms < MinDurationMs) ms = MinDurationMs;
            if (ms > MaxDurationMs) ms = MaxDurationMs;
            return (int)Math.Round(ms);
        }

        /// <summary>直接落位（创建/隐藏/尺寸变化/手工重贴）。</summary>
        public void Snap(double x, double y)
        {
            X = x;
            Y = y;
            _fromX = x; _fromY = y;
            _toX = x; _toY = y;
            Active = false;
            Frames = 0;
        }

        /// <summary>
        /// 以“当前实际位置”为起点重新规划到目标。已在动时再次调用即为“中途换目标”，
        /// 不会先跳回旧目标。返回 false 表示目标与当前几乎重合，已直接落位。
        /// </summary>
        public bool Start(double x, double y, long now)
        {
            double dx = x - X;
            double dy = y - Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < 0.6)
            {
                Snap(x, y);
                return false;
            }

            _fromX = X;
            _fromY = Y;
            _toX = x;
            _toY = y;
            _startMs = now;
            _lastStepMs = now;
            DurationMs = DurationFor(dist);
            Active = true;
            Frames = 0;
            return true;
        }

        /// <summary>
        /// 推进一帧。返回 true 表示位置发生了变化（需要重设窗口）。
        /// 停顿超过 250ms（睡眠/断点/线程饿死）时冻结进度，之后从原处继续，不会一帧补掉大段位移。
        /// </summary>
        public bool Step(long now)
        {
            if (!Active) return false;

            long gap = now - _lastStepMs;
            if (gap > 250) _startMs += gap;
            _lastStepMs = now;

            double t = (now - _startMs) / (double)Math.Max(1, DurationMs);
            if (t <= 0) return false;
            if (t >= 1)
            {
                X = _toX;
                Y = _toY;
                Active = false;
                return true;
            }

            double e = Ease(t);
            X = _fromX + (_toX - _fromX) * e;
            Y = _fromY + (_toY - _fromY) * e;
            Frames++;
            return true;
        }
    }
}
