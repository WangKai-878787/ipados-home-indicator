using System;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 0.0.6 起指示条不再使用 WinUI 顶层窗口 / SystemBackdrop。
    /// 旧配置里的 transparent / mica / acrylic 等材质值只做兼容读入，统一落到 auto，
    /// 实际渲染由 LayeredIndicatorHost 的逐像素 alpha 分层窗口完成。
    /// 这里保留 Normalize 是为了不让旧 config.ini 报错，也不让设置面板崩溃。
    /// </summary>
    public static class BackdropManager
    {
        public const string Auto = "auto";

        public static string Normalize(string raw)
        {
            return Auto;
        }
    }
}
