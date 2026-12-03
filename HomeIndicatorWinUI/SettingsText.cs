namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 跨页复用的文案。只放两个以上页面会用到的句子，单页内的一次性说明留在各自页面里。
    /// 口径：一句话只说一件事，不解释实现，不用括号补条件。
    /// </summary>
    internal static class SettingsText
    {
        public const string GestureTitle = "手势";
        public const string GestureDesc = "手感不对时再调。";

        public const string BindingTitle = "快捷键";
        public const string BindingDesc = "给每个手势选一个动作，选完立即生效。";

        public const string LookTitle = "外观";
        public const string LookDesc = "白条的大小、颜色和位置。";

        public const string BehaviorTitle = "行为";
        public const string BehaviorDesc = "白条什么时候出现，怎么贴合任务栏。";

        public const string AboutTitle = "关于";
        public const string AboutDesc = "文件位置、打开设置的方法和卸载说明。";

        /// <summary>「怎么打开设置」只在关于页出现一次。</summary>
        public const string OpenSettingsBody =
            "• 按 Ctrl+Alt+H\n" +
            "• 在白条上向下快速滑一下\n" +
            "• 2.4 秒内连点白条 5 次\n\n" +
            "长按白条默认是截屏，可以在快捷键页换成别的动作。";

        public const string UninstallNote =
            "卸载会删除程序文件、开始菜单快捷方式、开机自启项和 config.ini。";

        public const string ResetAllConfirm =
            "所有手势绑定和外观、行为参数都会回到默认值，并立即写入 config.ini。";
    }
}
