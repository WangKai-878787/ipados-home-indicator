using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 日志。必须异步：拖动手势里每帧都有日志，而旧版是 AutoFlush=true 的同步写盘，
    /// 在 120Hz 渲染下每帧 1~3 次 Flush 会直接把 UI 线程拖出帧尖峰（顿挫来源之一）。
    /// 现在写入只入队，由后台线程批量落盘；调用方永远不会被磁盘 IO 阻塞。
    /// </summary>
    public static class AppLog
    {
        private static StreamWriter writer;
        private static readonly object sync = new object();
        private static readonly BlockingCollection<string> queue = new BlockingCollection<string>(8192);
        private static Thread pump;
        private static string logPath;
        private static int dropped;

        public static string Path { get { return logPath; } }

        public static bool Init(string path)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                logPath = path;
                writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), Encoding.UTF8);
                writer.AutoFlush = false;
                pump = new Thread(Pump) { IsBackground = true, Name = "AppLog" };
                pump.Start();
                Write("===== Surface(TM) 小白条 " + AppInfo.DisplayVersion + " " + AppInfo.BetaLabel + " ===== SESSION START base=" + AppContext.BaseDirectory);
                return true;
            }
            catch
            {
                writer = null;
                return false;
            }
        }

        private static void Pump()
        {
            var sb = new StringBuilder();
            while (!queue.IsCompleted)
            {
                string line;
                try
                {
                    if (!queue.TryTake(out line, 25)) { Flush(); continue; }
                }
                catch (InvalidOperationException) { break; }
                sb.Clear();
                sb.AppendLine(line);
                // 尽量把同一批日志合并成一次写
                while (queue.TryTake(out line)) sb.AppendLine(line);
                lock (sync)
                {
                    if (writer != null)
                    {
                        try { writer.Write(sb.ToString()); } catch { }
                    }
                }
                try { Console.Write(sb.ToString()); } catch { }
                Flush();
            }
            Flush();
        }

        private static void Flush()
        {
            lock (sync)
            {
                if (writer == null) return;
                try { writer.Flush(); } catch { }
            }
        }

        public static void Write(string msg)
        {
            if (writer == null) return;
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg;
            if (!queue.TryAdd(line))
            {
                // 队列满说明 IO 严重落后：丢日志也绝不能让 UI 线程排队
                Interlocked.Increment(ref dropped);
            }
        }

        public static int Dropped { get { return dropped; } }

        public static void Close()
        {
            try { queue.CompleteAdding(); } catch { }
            try { if (pump != null) pump.Join(800); } catch { }
            lock (sync)
            {
                if (writer != null)
                {
                    try
                    {
                        writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " SESSION END dropped=" + dropped);
                        writer.Flush();
                        writer.Dispose();
                    }
                    catch { }
                    writer = null;
                }
            }
        }
    }
}
