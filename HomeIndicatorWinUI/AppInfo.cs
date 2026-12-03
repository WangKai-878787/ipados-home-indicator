namespace HomeIndicatorWinUI
{
    /// <summary>版本与显示名的唯一来源：窗口标题、关于页、安装包命名都读这里。</summary>
    internal static class AppInfo
    {
        public const string DisplayName = "Surface(TM) 小白条";
        public const string DisplayVersion = "0.0.23";
        public const string BetaLabel = "Beta 23";
        public const string Author = "Banqiao Holdings";

        public static string FullName { get { return DisplayName + " " + BetaLabel; } }
        public static string SettingsTitle { get { return FullName + " 设置"; } }
        public static string VersionLine { get { return "版本 " + DisplayVersion + " " + BetaLabel; } }
        public static string AuthorLine { get { return "作者 " + Author; } }
    }
}
