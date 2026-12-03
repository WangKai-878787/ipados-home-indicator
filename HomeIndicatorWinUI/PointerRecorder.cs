using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 真实触摸录制 / 回放。
    ///
    /// 为什么要有它：合成指针的采样节奏、坐标抖动、接触时长都跟真手指不同，
    /// 用它调出来的阈值必然偏。这里把真实 WM_POINTER 事件原样落盘（高精度时间戳、
    /// 屏幕像素、指针类型、flags、合并点数、压力/接触面积），回放时只在最外层
    /// 替换输入来源，判定与动画链路完全走正式代码。
    /// </summary>
    public static class PointerRecorder
    {
        private const uint WM_POINTERUPDATE = 0x0245;
        private const uint WM_POINTERDOWN = 0x0246;
        private const uint WM_POINTERUP = 0x0247;

        public static bool Armed { get; private set; }
        public static bool Recording { get; private set; }
        public static string LastFile { get; private set; }

        private static StreamWriter _w;
        private static readonly object Sync = new object();
        private static long _downTick;
        private static long _downUs;
        private static string _recDir;
        private static long _lastWmMs;
        private static string _src = "xaml";

        public static void Configure(string baseDir)
        {
            if (string.IsNullOrEmpty(baseDir)) baseDir = AppPaths.DataDir;
            _recDir = Path.Combine(baseDir, "logs", "rec");
        }

        /// <summary>一键开关：按一次进入“等下一次按下”，正在录则立刻结束。</summary>
        public static void Toggle(IntPtr hwnd)
        {
            lock (Sync)
            {
                if (Recording)
                {
                    Stop("toggled_off");
                    Armed = false;
                    AppLog.Write("REC off");
                    return;
                }
                Armed = !Armed;
                AppLog.Write("REC " + (Armed ? "armed — 下一次触摸按下开始录制；再按一次 Ctrl+Alt+R 取消/结束" : "disarmed"));
            }
        }

        /// <summary>由窗口子类化回调调用；记录后仍把消息交回默认处理，不能吞掉输入。</summary>
        public static void OnMessage(IntPtr hwnd, uint msg, IntPtr wParam)
        {
            if (!Armed && !Recording) return;
            if (msg != WM_POINTERDOWN && msg != WM_POINTERUPDATE && msg != WM_POINTERUP) return;
            uint id = (uint)(wParam.ToInt64() & 0xFFFF);
            try
            {
                POINTER_INFO pi;
                if (!GetPointerInfo(id, out pi)) return;

                bool isDown = msg == WM_POINTERDOWN;
                bool isUp = msg == WM_POINTERUP;

                if (isDown && !Recording)
                {
                    if (!Armed) return;
                    Start(hwnd, pi.pointerType == 2 ? "TOUCH" : "OTHER", QpcToUs(pi.PerformanceCount), "wm");
                }
                if (!Recording) return;
                _lastWmMs = Environment.TickCount64;

                long nowTick = Environment.TickCount64;
                long us = QpcToUs(pi.PerformanceCount);
                double dpi = 96.0;
                try { dpi = GetDpiForWindow(hwnd); } catch { }
                if (dpi <= 0) dpi = 96.0;

                uint hist = pi.historyCount;
                uint pressure = 0, cw = 0, ch = 0;
                POINTER_TOUCH_INFO ti;
                if (pi.pointerType == 2 && GetPointerTouchInfo(id, out ti))
                {
                    pressure = ti.pressure;
                    cw = (uint)Math.Max(0, ti.rcContact.right - ti.rcContact.left);
                    ch = (uint)Math.Max(0, ti.rcContact.bottom - ti.rcContact.top);
                }

                string kind = isDown ? "DOWN" : (isUp ? "UP" : "MOVE");
                string type = pi.pointerType == 2 ? "TOUCH" : (pi.pointerType == 3 ? "PEN" : (pi.pointerType == 1 ? "MOUSE" : "OTHER"));
                double xdip = pi.ptPixelLocation.x * 96.0 / dpi;
                double ydip = pi.ptPixelLocation.y * 96.0 / dpi;
                Write(kind, us, nowTick, pi.pointerId, type, (long)pi.pointerFlags, pi.frameId, hist,
                      pi.ptPixelLocation.x, pi.ptPixelLocation.y, xdip, ydip, dpi, pressure, cw, ch, -1, QpcNowUs(), isUp);
            }
            catch (Exception ex)
            {
                AppLog.Write("REC error " + ex.Message);
                Stop("error");
            }
        }

        /// <summary>
        /// XAML 输入站路径的录制入口。
        /// WinUI 3 的触摸由子窗口（DesktopChildSiteBridge）接收，顶层窗口常常收不到 WM_POINTER，
        /// 所以必须同时从 XAML Pointer 事件录一份，否则录制会一直是空的。
        /// 子窗口子类化成功时（WM 路径已经录到），这里跳过，避免同一次触摸写两份。
        /// XAML 拿不到 pointer flags / 合并点数 / 接触面积，这些字段写 -1，报告里注明。
        /// </summary>
        public static void OnXaml(IntPtr hwnd, string kind, uint pointerId, string type,
                                  double xpx, double ypx, long tUs,
                                  uint pressure, double contactWpx, double contactHpx)
        {
            if (!Armed && !Recording) return;
            long nowTick = Environment.TickCount64;
            if (nowTick - _lastWmMs < 40) return;   // WM 路径已经在录这一次手势

            try
            {
                if (kind == "DOWN" && !Recording)
                {
                    if (!Armed) return;
                    Start(hwnd, type, tUs, "xaml");
                }
                if (!Recording) return;

                double dpi = 96.0;
                try { dpi = GetDpiForWindow(hwnd); } catch { }
                if (dpi <= 0) dpi = 96.0;

                double xdip = xpx * 96.0 / dpi;
                double ydip = ypx * 96.0 / dpi;
                Write(kind, tUs, nowTick, pointerId, type ?? "TOUCH", -1, 0, 0,
                      (int)Math.Round(xpx), (int)Math.Round(ypx), xdip, ydip, dpi,
                      pressure, contactWpx, contactHpx, -1, QpcNowUs(), kind == "UP");
            }
            catch (Exception ex)
            {
                AppLog.Write("REC error " + ex.Message);
                Stop("error");
            }
        }

        private static void Write(string kind, long us, long nowTick, uint id, string type,
                                  long flags, uint frame, uint hist,
                                  int xpx, int ypx, double xdip, double ydip, double dpi,
                                  uint pressure, double cw, double ch, int contacts,
                                  long qpcUs, bool isUp)
        {
            var sb = new StringBuilder(360);
            sb.Append('{');
            sb.Append("\"kind\":\"").Append(kind).Append("\",");
            sb.Append("\"src\":\"").Append(_src).Append("\",");
            sb.Append("\"t_us\":").Append(us).Append(',');
            sb.Append("\"qpc_us\":").Append(qpcUs).Append(',');
            sb.Append("\"tick_ms\":").Append(nowTick).Append(',');
            sb.Append("\"id\":").Append(id).Append(',');
            sb.Append("\"type\":\"").Append(type).Append("\",");
            sb.Append("\"flags\":").Append(flags).Append(',');
            sb.Append("\"frame\":").Append(frame).Append(',');
            sb.Append("\"hist\":").Append(hist).Append(',');
            sb.Append("\"contacts\":").Append(contacts).Append(',');
            sb.Append("\"xpx\":").Append(xpx).Append(',');
            sb.Append("\"ypx\":").Append(ypx).Append(',');
            sb.Append("\"xdip\":").Append(xdip.ToString("0.###", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"ydip\":").Append(ydip.ToString("0.###", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"dpi\":").Append(dpi.ToString("0.#", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"pressure\":").Append(pressure).Append(',');
            sb.Append("\"cw\":").Append(cw.ToString("0.#", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"ch\":").Append(ch.ToString("0.#", CultureInfo.InvariantCulture));
            sb.Append('}');

            lock (Sync)
            {
                if (_w == null) return;
                _w.Write(sb.ToString());
                _w.Write('\n');
                if (isUp) Stop("up");
            }
        }

        private static void Start(IntPtr hwnd, string type, long tUs, string src)
        {
            try
            {
                if (string.IsNullOrEmpty(_recDir)) Configure(null);
                if (!Directory.Exists(_recDir)) Directory.CreateDirectory(_recDir);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                string tag = type == "TOUCH" ? "touch" : "ptr";
                LastFile = Path.Combine(_recDir, "rec_" + stamp + "_" + tag + ".jsonl");
                _w = new StreamWriter(new FileStream(LastFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                _w.AutoFlush = true;
                Recording = true;
                _src = src;
                _downTick = Environment.TickCount64;
                _downUs = tUs;
                AppLog.Write("REC start file=" + LastFile + " dpi=" + GetDpiForWindow(hwnd) + " src=" + src);
            }
            catch (Exception ex)
            {
                AppLog.Write("REC start error " + ex.Message);
                Stop("start_error");
            }
        }

        private static void Stop(string why)
        {
            try
            {
                if (_w != null)
                {
                    _w.Flush();
                    _w.Dispose();
                    _w = null;
                }
                if (Recording)
                {
                    long dur = Environment.TickCount64 - _downTick;
                    AppLog.Write("REC stop why=" + why + " duration_ms=" + dur + " file=" + LastFile);
                }
            }
            catch { }
            Recording = false;
            Armed = false;
        }

        // ---------------- 回放 ----------------

        public sealed class RecEvent
        {
            public string Kind;
            public long TUs;
            public long TickMs;
            public int Xpx, Ypx;
            public string Type;
            public double Dpi = 96.0;
        }

        public static List<RecEvent> Load(string path)
        {
            var list = new List<RecEvent>();
            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;
                    var e = new RecEvent
                    {
                        Kind = r.GetProperty("kind").GetString(),
                        TUs = r.GetProperty("t_us").GetInt64(),
                        TickMs = r.TryGetProperty("tick_ms", out var tm) ? tm.GetInt64() : 0,
                        Xpx = r.GetProperty("xpx").GetInt32(),
                        Ypx = r.GetProperty("ypx").GetInt32(),
                        Type = r.TryGetProperty("type", out var ty) ? ty.GetString() : "TOUCH",
                        Dpi = r.TryGetProperty("dpi", out var dp) ? dp.GetDouble() : 96.0
                    };
                    // XAML 路径的 PointerPoint.Timestamp 偶尔为 0；此时退回本进程 QPC，保证时序仍可用
                    if (e.TUs <= 0 && r.TryGetProperty("qpc_us", out var qu)) e.TUs = qu.GetInt64();
                    list.Add(e);
                }
                catch { }
            }
            return list;
        }

        /// <summary>把一次录制折算成可调参的量：总位移、时长、峰值速度、事件间隔分布。</summary>
        public static string Stats(string path, double thresholdDip)
        {
            var evts = Load(path);
            if (evts.Count < 3) return "stats file=" + Path.GetFileName(path) + " events=" + evts.Count + " (too few)";

            double dpi = evts[0].Dpi > 0 ? evts[0].Dpi : 96.0;
            var xs = new List<double>();
            var ys = new List<double>();
            var dts = new List<double>();
            for (int i = 0; i < evts.Count; i++)
            {
                xs.Add(evts[i].Xpx * 96.0 / dpi);
                ys.Add(evts[i].Ypx * 96.0 / dpi);
                if (i > 0) dts.Add((evts[i].TUs - evts[i - 1].TUs) / 1000.0);
            }
            double totalDx = xs[xs.Count - 1] - xs[0];
            double totalDy = ys[ys.Count - 1] - ys[0];
            double dur = (evts[evts.Count - 1].TUs - evts[0].TUs) / 1000.0;
            double peak = 0;
            double triggerDip = -1; double triggerMs = -1;
            for (int i = 1; i < evts.Count; i++)
            {
                double dt = (evts[i].TUs - evts[i - 1].TUs) / 1000.0;
                if (dt <= 0.1) continue;
                double v = Math.Abs(ys[i] - ys[i - 1]) / dt * 1000.0;
                if (v > peak) peak = v;
                if (triggerDip < 0 && -totalDyAt(ys, 0, i) >= thresholdDip)
                {
                    triggerDip = -totalDyAt(ys, 0, i);
                    triggerMs = (evts[i].TUs - evts[0].TUs) / 1000.0;
                }
            }
            dts.Sort();
            double p50 = dts.Count > 0 ? dts[dts.Count / 2] : 0;
            double p95 = dts.Count > 0 ? dts[Math.Min(dts.Count - 1, (int)(dts.Count * 0.95))] : 0;
            return "stats file=" + Path.GetFileName(path) +
                   " events=" + evts.Count +
                   " dur_ms=" + dur.ToString("0.0") +
                   " dx=" + totalDx.ToString("0.0") + " dy=" + totalDy.ToString("0.0") +
                   " peak_dip_s=" + peak.ToString("0") +
                   " evt_dt_p50_ms=" + p50.ToString("0.0") + " p95_ms=" + p95.ToString("0.0") +
                   " trigger_at_dip=" + (triggerDip < 0 ? "-" : triggerDip.ToString("0.0")) +
                   " trigger_at_ms=" + (triggerMs < 0 ? "-" : triggerMs.ToString("0.0")) +
                   " threshold=" + thresholdDip.ToString("0.0");
        }

        private static double totalDyAt(List<double> ys, int start, int i)
        {
            return ys[i] - ys[start];
        }

        // ---------------- P/Invoke ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINTER_INFO
        {
            public int pointerType;
            public uint pointerId;
            public uint frameId;
            public uint pointerFlags;
            public IntPtr sourceDevice;
            public IntPtr hwndTarget;
            public POINT ptPixelLocation;
            public POINT ptHimetricLocation;
            public POINT ptPixelLocationRaw;
            public POINT ptHimetricLocationRaw;
            public uint dwTime;
            public uint historyCount;
            public int InputState;
            public uint KeyStates;
            public ulong PerformanceCount;
            public int ButtonChangeType;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINTER_TOUCH_INFO
        {
            public POINTER_INFO pointerInfo;
            public uint touchFlags;
            public uint touchMask;
            public RECT rcContact;
            public RECT rcContactRaw;
            public uint orientation;
            public uint pressure;
        }

        [DllImport("user32.dll")] private static extern bool GetPointerInfo(uint pointerId, out POINTER_INFO info);
        [DllImport("user32.dll")] private static extern bool GetPointerTouchInfo(uint pointerId, out POINTER_TOUCH_INFO info);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("kernel32.dll")] private static extern bool QueryPerformanceFrequency(out long freq);

        private static long _qpcFreq;
        private static long QpcToUs(ulong count)
        {
            if (_qpcFreq == 0)
            {
                if (!QueryPerformanceFrequency(out _qpcFreq) || _qpcFreq <= 0) _qpcFreq = 10000000;
            }
            return (long)(count * 1000000UL / (ulong)_qpcFreq);
        }

        [DllImport("kernel32.dll")] private static extern bool QueryPerformanceCounter(out long count);

        private static long QpcNowUs()
        {
            if (_qpcFreq == 0)
            {
                if (!QueryPerformanceFrequency(out _qpcFreq) || _qpcFreq <= 0) _qpcFreq = 10000000;
            }
            if (!QueryPerformanceCounter(out long c)) return 0;
            return (long)((ulong)c * 1000000UL / (ulong)_qpcFreq);
        }
    }
}
