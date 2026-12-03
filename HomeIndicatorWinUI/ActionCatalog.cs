using System;
using System.Collections.Generic;
using System.Globalization;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 手势与动作解耦后的唯一动作目录：设置面板、手势引擎、执行器都从这里取名字与解析，
    /// 避免三处各写一套字符串导致“界面能选、运行时 unknown”。
    /// </summary>
    public static class ActionCatalog
    {
        public const string Off = "off";
        public const string Minimize = "minimize";
        public const string TaskView = "taskview";
        public const string Desktop = "desktop";
        public const string AltTabNext = "alt_tab_next";
        public const string AltTabPrev = "alt_tab_prev";
        public const string Settings = "settings";
        public const string ShotPrtScn = "screenshot:prtscn";
        public const string ShotAltPrtScn = "screenshot:alt_prtscn";
        public const string ShotWinPrtScn = "screenshot:win_prtscn";
        public const string ShotWinShiftS = "screenshot:win_shift_s";
        public const string KeysPrefix = "keys:";

        /// <summary>可绑定的手势（顺序即设置面板里的显示顺序）。</summary>
        public static readonly string[] Gestures =
        {
            "long_press", "swipe_up", "swipe_up_hover", "swipe_left", "swipe_right", "tap", "double_tap"
        };

        public static readonly Dictionary<string, string> GestureDisplay =
            new Dictionary<string, string>
            {
                { "long_press", "长按条带" },
                { "swipe_up", "上滑" },
                { "swipe_up_hover", "上滑后悬停" },
                { "swipe_left", "左滑" },
                { "swipe_right", "右滑" },
                { "tap", "轻点" },
                { "double_tap", "双击" }
            };

        /// <summary>内置动作（不含自定义快捷键，后者用 keys: 前缀）。</summary>
        public static readonly string[] Builtins =
        {
            Off, Minimize, TaskView, Desktop, AltTabNext, AltTabPrev, Settings,
            ShotPrtScn, ShotAltPrtScn, ShotWinPrtScn, ShotWinShiftS
        };

        public static string Display(string action)
        {
            switch (action)
            {
                case Off: return "无动作";
                case Minimize: return "最小化当前窗口";
                case TaskView: return "任务视图 · Win+Tab";
                case Desktop: return "回到桌面 · Win+D";
                case AltTabNext: return "最近用过的窗口 · Alt+Tab";
                case AltTabPrev: return "反向切换窗口 · Alt+Shift+Tab";
                case Settings: return "打开设置面板";
                case ShotPrtScn: return "截屏 · PrtScn";
                case ShotAltPrtScn: return "截屏 · Alt+PrtScn 当前窗口";
                case ShotWinPrtScn: return "截屏 · Win+PrtScn 自动存文件";
                case ShotWinShiftS: return "截屏 · Win+Shift+S 截图面板";
            }
            if (action != null && action.StartsWith(KeysPrefix, StringComparison.Ordinal))
                return "自定义 · " + action.Substring(KeysPrefix.Length);
            return "未知动作：" + action;
        }

        public static bool IsScreenshot(string action)
        {
            return action != null && action.StartsWith("screenshot:", StringComparison.Ordinal);
        }

        /// <summary>
        /// 持续型动作：触发后不立即结束，而是按住修饰键（Alt）在整段手势里逐格发键，
        /// 松手才确认。与“越线即触发”的一次性动作走两条不同的判定路径。
        /// </summary>
        public static bool IsContinuous(string action)
        {
            return action == AltTabNext || action == AltTabPrev;
        }

        /// <summary>该持续型动作的默认步进方向：+1 = 下一个窗口（Tab），-1 = 上一个（Shift+Tab）。</summary>
        public static int ContinuousDirection(string action)
        {
            return action == AltTabPrev ? -1 : 1;
        }

        public static bool IsValid(string action)
        {
            if (string.IsNullOrEmpty(action)) return false;
            action = action.Trim();
            switch (action)
            {
                case Off:
                case Minimize:
                case TaskView:
                case Desktop:
                case AltTabNext:
                case AltTabPrev:
                case Settings:
                case ShotPrtScn:
                case ShotAltPrtScn:
                case ShotWinPrtScn:
                case ShotWinShiftS:
                    return true;
            }
            if (action.StartsWith(KeysPrefix, StringComparison.Ordinal))
                return ParseCombo(action.Substring(KeysPrefix.Length)) != null;
            return false;
        }

        /// <summary>空/非法值回落到 off，避免坏配置让手势彻底失效。</summary>
        public static string Normalize(string action)
        {
            if (string.IsNullOrEmpty(action)) return Off;
            action = action.Trim();
            return IsValid(action) ? action : Off;
        }

        /// <summary>
        /// 解析 "CTRL+ALT+T" 这类组合键为 VK 序列（按下顺序，抬起由 SendKeys 反序）。
        /// 返回 null 表示无法识别，调用方要当作“自定义快捷键无效”而不是静默发空键。
        /// </summary>
        public static ushort[] ParseCombo(string combo)
        {
            if (string.IsNullOrWhiteSpace(combo)) return null;
            string[] parts = combo.Trim().ToUpperInvariant().Split('+');
            List<ushort> vks = new List<ushort>();
            foreach (string raw in parts)
            {
                string p = raw.Trim();
                if (p.Length == 0) return null;
                ushort vk;
                if (!TryKey(p, out vk)) return null;
                if (!vks.Contains(vk)) vks.Add(vk);
            }
            if (vks.Count == 0 || vks.Count > 4) return null;
            return vks.ToArray();
        }

        private static bool TryKey(string p, out ushort vk)
        {
            vk = 0;
            switch (p)
            {
                case "CTRL": case "CONTROL": vk = 0x11; return true;
                case "ALT": vk = 0x12; return true;
                case "SHIFT": vk = 0x10; return true;
                case "WIN": case "WINDOWS": case "META": vk = 0x5B; return true;
                case "ESC": case "ESCAPE": vk = 0x1B; return true;
                case "TAB": vk = 0x09; return true;
                case "ENTER": case "RETURN": vk = 0x0D; return true;
                case "SPACE": vk = 0x20; return true;
                case "BACKSPACE": case "BACK": vk = 0x08; return true;
                case "DELETE": case "DEL": vk = 0x2E; return true;
                case "INSERT": case "INS": vk = 0x2D; return true;
                case "HOME": vk = 0x24; return true;
                case "END": vk = 0x23; return true;
                case "PGUP": case "PAGEUP": vk = 0x21; return true;
                case "PGDN": case "PAGEDOWN": vk = 0x22; return true;
                case "LEFT": vk = 0x25; return true;
                case "UP": vk = 0x26; return true;
                case "RIGHT": vk = 0x27; return true;
                case "DOWN": vk = 0x28; return true;
                case "PRINT": case "PRTSCN": case "PRINTSCREEN": case "SNAPSHOT": vk = 0x2C; return true;
                case "VOLUMEUP": case "VOLUP": vk = 0xAF; return true;
                case "VOLUMEDOWN": case "VOLDOWN": vk = 0xAE; return true;
                case "VOLUMEMUTE": case "MUTE": vk = 0xAD; return true;
                case "MEDIAPLAY": vk = 0xB3; return true;
                case "MEDIANEXT": vk = 0xB0; return true;
                case "MEDIAPREV": vk = 0xB1; return true;
            }
            if (p.Length == 1)
            {
                char ch = p[0];
                if (ch >= 'A' && ch <= 'Z') { vk = ch; return true; }
                if (ch >= '0' && ch <= '9') { vk = ch; return true; }
                switch (ch)
                {
                    case '-': vk = 0xBD; return true;
                    case '=': vk = 0xBB; return true;
                    case ',': vk = 0xBC; return true;
                    case '.': vk = 0xBE; return true;
                    case '/': vk = 0xBF; return true;
                    case ';': vk = 0xBA; return true;
                    case '`': vk = 0xC0; return true;
                    case '[': vk = 0xDB; return true;
                    case ']': vk = 0xDD; return true;
                    case '\\': vk = 0xDC; return true;
                }
            }
            if (p.StartsWith("F", StringComparison.Ordinal) && p.Length <= 3)
            {
                int n;
                if (int.TryParse(p.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) &&
                    n >= 1 && n <= 24)
                {
                    vk = (ushort)(0x6F + n);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Windows 11“使用 PrtScn 键打开截图工具”开关。
        /// 为 1 时按 PrtScn 会拉起截图面板；为 0（或缺失）时只把全屏复制到剪贴板。
        /// 这直接决定默认 PrtScn 截屏动作看起来“有没有反应”，所以要在设置里显式标出来。
        /// </summary>
        public static string PrtScnBehavior()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard"))
                {
                    object v = key == null ? null : key.GetValue("PrintScreenKeyForSnippingEnabled");
                    if (v is int) return (int)v == 0 ? "clipboard" : "snipping";
                    if (v is long) return (long)v == 0 ? "clipboard" : "snipping";
                    if (v is string) return (string)v == "0" ? "clipboard" : "snipping";
                }
            }
            catch { }
            return "unknown";
        }

        public static string PrtScnBehaviorText()
        {
            switch (PrtScnBehavior())
            {
                case "snipping": return "打开截图工具（截图面板）";
                case "clipboard": return "仅把全屏复制到剪贴板，不弹任何界面";
                default: return "读不到该设置（按系统默认处理）";
            }
        }
    }
}
