using Microsoft.UI.Xaml.Controls;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 设置面板的内容页：一个可滚动容器，页面切换由 Frame 负责过渡动画。
    /// 必须是带 XAML 的编译期页面——纯代码定义的 Page 在未注册进 XamlTypeInfo 时，
    /// Frame.Navigate 会在原生层直接访问违例（实测 coreclr c0000005），而不是抛托管异常。
    /// </summary>
    public sealed partial class SettingsPage : Page
    {
        public StackPanel Body
        {
            get { return BodyRoot; }
        }

        public SettingsPage()
        {
            InitializeComponent();
        }
    }
}
