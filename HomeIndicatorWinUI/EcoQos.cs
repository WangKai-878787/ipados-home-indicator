using System;
using System.Runtime.InteropServices;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// Windows 11 效率模式（EcoQoS）封装。
    ///
    /// 作用范围是刻意收窄的：
    ///  - 进程级 EXECUTION_SPEED 用来给“非关键线程”一个默认的省电调度策略；
    ///  - UI 线程在启动时显式写入线程级“关闭”，所以即便进程级开着，
    ///    渲染 / 手势 / 输入分发所在的那条线程也不会被降频；
    ///  - 交互（按下、拖动、动画）一开始就临时把进程级关掉，静止 1.5 s 后再恢复；
    ///  - 进程级开启期间把进程基优先级降到 Idle —— 任务管理器只认“EcoQoS + 低优先级”
    ///    这个组合，缺一个就不显示绿叶。
    ///
    /// 这样不会出现“整进程一刀切，跟手变顿挫”的结果。
    /// </summary>
    public static class EcoQos
    {
        private const int ProcessPowerThrottling = 4;   // PROCESS_INFORMATION_CLASS.ProcessPowerThrottling
        private const int ThreadPowerThrottling = 3;    // THREAD_INFORMATION_CLASS.ThreadPowerThrottling
        private const uint ExecutionSpeed = 0x1;        // *_POWER_THROTTLING_EXECUTION_SPEED
        private const uint IgnoreTimerResolution = 0x4; // *_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION
        private const uint CurrentVersion = 1;

        // 任务管理器的“效率模式”标记并不是只看 EcoQoS 位：实测（见 REPORT 第三十九节）
        // 只有“执行速度节流 + 进程基优先级降到 Idle”同时成立时，状态列才会显示绿叶。
        // Windows 自己的效率模式（以及 Edge 后台进程）也是这么做的。
        private const uint IdlePriorityClass = 0x00000040;   // IDLE_PRIORITY_CLASS
        private const uint NormalPriorityClass = 0x00000020; // NORMAL_PRIORITY_CLASS
        private const int ThreadPriorityTimeCritical = 15;   // THREAD_PRIORITY_TIME_CRITICAL
        private const int ThreadPriorityNormal = 0;          // THREAD_PRIORITY_NORMAL

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetPriorityClass(IntPtr hProcess, uint priorityClass);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetThreadPriority(IntPtr hThread, int priority);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetPriorityClass(IntPtr hProcess);

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerThrottlingState
        {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessInformation(IntPtr hProcess, int infoClass,
            ref PowerThrottlingState state, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessInformation(IntPtr hProcess, int infoClass,
            ref PowerThrottlingState state, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetThreadInformation(IntPtr hThread, int infoClass,
            ref PowerThrottlingState state, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadInformation(IntPtr hThread, int infoClass,
            ref PowerThrottlingState state, int size);

        // 可独立关闭的三个组成部分（默认值来自实测；见 REPORT 的 A/B 章节）。
        public static bool ApplyIdlePriority = true;
        public static bool ApplyThrottle = true;
        public static bool BoostUiThread = true;

        /// <summary>交互通知：窗口在按下 / 拖动 / 动画开始时调用，用来临时退出效率模式。</summary>
        public static Action Interaction;

        public static void NotifyInteraction()
        {
            Action h = Interaction;
            if (h == null) return;
            try { h(); } catch { }
        }

        public static bool SetProcessThrottle(bool on, out int err)
        {
            // 打开：先把进程基优先级降到 Idle（任务管理器据此认定“效率模式”），
            //       再把“执行速度 + 忽略计时器分辨率”一起写进去；
            // 关闭：先清节流位，再恢复 Normal 优先级。
            // 调用线程（UI 线程）在打开期间提到 TIME_CRITICAL，保证输入/手势不被 Idle 进程拖慢。
            IntPtr proc = GetCurrentProcess();
            IntPtr thread = GetCurrentThread();

            if (on && ApplyIdlePriority) SetPriorityClass(proc, IdlePriorityClass);
            if (on && BoostUiThread) SetThreadPriority(thread, ThreadPriorityTimeCritical);

            var st = new PowerThrottlingState
            {
                Version = CurrentVersion,
                // ControlMask 始终声明这两项，StateMask 才决定是否真的节流：
                // 关闭某一项时写入 0，也能清掉之前留下的位。
                ControlMask = ExecutionSpeed | IgnoreTimerResolution,
                StateMask = (on && ApplyThrottle) ? (ExecutionSpeed | IgnoreTimerResolution) : 0
            };
            bool ok = SetProcessInformation(proc, ProcessPowerThrottling, ref st,
                Marshal.SizeOf(typeof(PowerThrottlingState)));
            err = ok ? 0 : Marshal.GetLastWin32Error();

            if (!on)
            {
                if (ApplyIdlePriority) SetPriorityClass(proc, NormalPriorityClass);
                if (BoostUiThread) SetThreadPriority(thread, ThreadPriorityNormal);
            }
            return ok;
        }

        /// <summary>读回进程基优先级是否已降到 Idle（任务管理器显示绿叶的第二个条件）。</summary>
        public static bool IsProcessPriorityIdle()
        {
            return GetPriorityClass(GetCurrentProcess()) == IdlePriorityClass;
        }

        public static bool GetProcessThrottle(out bool on, out int err)
        {
            var st = new PowerThrottlingState { Version = CurrentVersion };
            bool ok = GetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref st,
                Marshal.SizeOf(typeof(PowerThrottlingState)));
            err = ok ? 0 : Marshal.GetLastWin32Error();
            on = ok && (st.StateMask & ExecutionSpeed) != 0;
            return ok;
        }

        /// <summary>对当前线程显式设置（false = 豁免效率模式）。必须在目标线程上调用。</summary>
        public static bool SetCurrentThreadThrottle(bool on, out int err)
        {
            var st = new PowerThrottlingState
            {
                Version = CurrentVersion,
                ControlMask = ExecutionSpeed,
                StateMask = on ? ExecutionSpeed : 0
            };
            bool ok = SetThreadInformation(GetCurrentThread(), ThreadPowerThrottling, ref st,
                Marshal.SizeOf(typeof(PowerThrottlingState)));
            err = ok ? 0 : Marshal.GetLastWin32Error();
            return ok;
        }

        public static bool GetCurrentThreadThrottle(out bool on, out int err)
        {
            var st = new PowerThrottlingState { Version = CurrentVersion };
            bool ok = GetThreadInformation(GetCurrentThread(), ThreadPowerThrottling, ref st,
                Marshal.SizeOf(typeof(PowerThrottlingState)));
            err = ok ? 0 : Marshal.GetLastWin32Error();
            on = ok && (st.StateMask & ExecutionSpeed) != 0;
            return ok;
        }
    }
}
