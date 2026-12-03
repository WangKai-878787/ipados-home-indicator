using System;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HomeIndicatorWinUI
{
    public sealed partial class SettingsWindow
    {
        private void BuildLookPage()
        {
            Config c = _host.Cfg;
            LookPanel.Children.Clear();
            LookPanel.Children.Add(SettingsUi.PageHeader(SettingsText.LookTitle, SettingsText.LookDesc));

            LookPanel.Children.Add(SettingsUi.GroupHeader("尺寸", null, () =>
                ResetWithConfirm("恢复“尺寸”默认值", "只恢复白条长度和粗细。", () =>
                {
                    Config d = new Config();
                    c.BarWidthDip = d.BarWidthDip;
                    c.BarHeightDip = d.BarHeightDip;
                })));
            LookPanel.Children.Add(SettingsUi.SliderCard("白条长度", "白条有多长。",
                80, 260, 4, c.BarWidthDip, SliderSetter(v => c.BarWidthDip = (int)v), " dip"));
            LookPanel.Children.Add(SettingsUi.SliderCard("白条粗细", "白条有多粗。",
                4, 16, 1, c.BarHeightDip, SliderSetter(v => c.BarHeightDip = (int)v), " dip"));

            LookPanel.Children.Add(SettingsUi.GroupHeader("颜色", null, () =>
                ResetWithConfirm("恢复“颜色”默认值", "只恢复透明度与自动反色参数。", () =>
                {
                    Config d = new Config();
                    c.IdleAlpha = d.IdleAlpha;
                    c.ActiveAlpha = d.ActiveAlpha;
                    c.DimAlpha = d.DimAlpha;
                    c.Adaptive = d.Adaptive;
                    c.AdaptiveIntervalMs = d.AdaptiveIntervalMs;
                    c.AdaptiveFadeMs = d.AdaptiveFadeMs;
                })));
            LookPanel.Children.Add(SettingsUi.SliderCard("静止时", "没有操作时的不透明程度。",
                60, 255, 5, c.IdleAlpha, SliderSetter(v => c.IdleAlpha = (int)v), ""));
            LookPanel.Children.Add(SettingsUi.SliderCard("按住时", "按住或滑动时的不透明程度。",
                60, 255, 5, c.ActiveAlpha, SliderSetter(v => c.ActiveAlpha = (int)v), ""));
            LookPanel.Children.Add(SettingsUi.SliderCard("全屏时", "全屏应用里白条的透明程度。",
                20, 220, 5, c.DimAlpha, SliderSetter(v => c.DimAlpha = (int)v), ""));
            LookPanel.Children.Add(SettingsUi.ToggleCard("自动反色", "按白条下方的颜色自动变白或变深。",
                c.Adaptive, ToggleSetter(v => c.Adaptive = v)));
            LookPanel.Children.Add(SettingsUi.SliderCard("检查间隔", "多久看一次下方颜色。",
                100, 1000, 50, c.AdaptiveIntervalMs, SliderSetter(v => c.AdaptiveIntervalMs = (int)v), " ms"));
            LookPanel.Children.Add(SettingsUi.SliderCard("变色时间", "变白或变深的过渡时间。",
                0, 500, 20, c.AdaptiveFadeMs, SliderSetter(v => c.AdaptiveFadeMs = (int)v), " ms"));

            LookPanel.Children.Add(SettingsUi.GroupHeader("位置", null, () =>
                ResetWithConfirm("恢复“位置”默认值", "只恢复离任务栏的距离与全屏策略。", () =>
                {
                    Config d = new Config();
                    c.DockGapDip = d.DockGapDip;
                    c.FullscreenMode = d.FullscreenMode;
                })));
            LookPanel.Children.Add(SettingsUi.SliderCard("离任务栏的距离", "白条和任务栏之间的缝隙。",
                0, 20, 1, c.DockGapDip, SliderSetter(v => c.DockGapDip = (int)v), " dip"));
            LookPanel.Children.Add(SettingsUi.ComboCard("全屏应用时", "全屏应用里白条怎么处理。",
                new[] { "不变", "变淡", "隐藏" }, FullscreenIndex(c.FullscreenMode),
                ComboSetter(i => c.FullscreenMode = i == 0 ? "normal" : (i == 2 ? "hide" : "dim"))));

            LookPanel.Children.Add(SettingsUi.GroupHeader("托盘图标", null, () =>
                ResetWithConfirm("恢复“托盘图标”默认值", "托盘图标会回到程序自带的图标。", () =>
                {
                    c.TrayIcon = "";
                })));
            LookPanel.Children.Add(BuildTrayIconCard(c));

            AppearanceProbe probe = _host.Windows.Count > 0 ? _host.Windows[0].Appearance : null;
            var diagText = new TextBlock
            {
                Text = probe != null ? probe.Report() : "暂时读不到",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                FontFamily = new FontFamily("Consolas"),
                Opacity = 0.85
            };
            var copyBtn = new Button { Content = "复制诊断信息", Margin = new Thickness(0, 8, 0, 0) };
            copyBtn.Click += (s, e) =>
            {
                try
                {
                    var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    dp.SetText(probe != null ? probe.Report() + "\n\n" + probe.OneLine() : "暂时读不到");
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                    copyBtn.Content = "已复制";
                }
                catch (Exception ex) { copyBtn.Content = "复制失败：" + ex.Message; }
            };
            var diagStack = new StackPanel { Spacing = 8 };
            diagStack.Children.Add(copyBtn);
            diagStack.Children.Add(diagText);
            LookPanel.Children.Add(SettingsUi.Advanced("当前检测结果", diagStack));

            LookPanel.Children.Add(SettingsUi.PageReset("恢复本页默认值", () =>
                ResetWithConfirm("恢复“外观”页默认值", "本页尺寸、颜色、位置参数都会回到默认值。", () =>
                {
                    Config d = new Config();
                    c.BarWidthDip = d.BarWidthDip;
                    c.BarHeightDip = d.BarHeightDip;
                    c.IdleAlpha = d.IdleAlpha;
                    c.ActiveAlpha = d.ActiveAlpha;
                    c.DimAlpha = d.DimAlpha;
                    c.Adaptive = d.Adaptive;
                    c.AdaptiveIntervalMs = d.AdaptiveIntervalMs;
                    c.AdaptiveFadeMs = d.AdaptiveFadeMs;
                    c.DockGapDip = d.DockGapDip;
                    c.FullscreenMode = d.FullscreenMode;
                    c.TrayIcon = d.TrayIcon;
                })));
        }

        /// <summary>
        /// 托盘图标选择卡片：只收 .ico（LoadImage + LR_LOADFROMFILE 不支持 png）。
        /// 选完立即写配置并热切换；文件缺失/格式不对由 TrayIcon 静默回落，这里只在扩展名不对时给一行行内提示。
        /// </summary>
        private FrameworkElement BuildTrayIconCard(Config c)
        {
            var sp = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Left };

            var status = new TextBlock
            {
                Text = string.IsNullOrEmpty(c.TrayIcon) ? "当前：程序自带图标" : "当前：" + c.TrayIcon,
                FontSize = 12,
                Opacity = 0.8,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = SettingsUi.ControlColumn
            };

            var pick = new Button { Content = "选择图标…" };
            var reset = new Button { Content = "恢复默认", IsEnabled = !string.IsNullOrEmpty(c.TrayIcon) };
            pick.Click += (s, e) =>
            {
                string dir = null;
                try { if (!string.IsNullOrEmpty(c.TrayIcon)) dir = Path.GetDirectoryName(c.TrayIcon); } catch { }
                string file = Native.PickIconFile(WinRT.Interop.WindowNative.GetWindowHandle(this), dir);
                if (string.IsNullOrEmpty(file))
                {
                    AppLog.Write("SETTINGS tray icon pick canceled");
                    return;
                }
                string ext = "";
                try { ext = Path.GetExtension(file); } catch { }
                if (!string.Equals(ext, ".ico", StringComparison.OrdinalIgnoreCase))
                {
                    // 不弹窗：只在卡片里说明，当前图标保持不变。
                    status.Text = "只支持 .ico 文件，不能用 png。当前图标没有改变。";
                    AppLog.Write("SETTINGS tray icon rejected file=\"" + file + "\" ext=" + ext);
                    return;
                }
                c.TrayIcon = file;
                AppLog.Write("SETTINGS tray icon pick file=\"" + file + "\"");
                RebuildCurrentKeepScroll();
                ApplySoon();
            };
            reset.Click += (s, e) => ResetWithConfirm("恢复“托盘图标”默认值", "托盘图标会回到程序自带的图标。", () =>
            {
                c.TrayIcon = "";
            });

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(pick);
            row.Children.Add(reset);
            sp.Children.Add(status);
            sp.Children.Add(row);

            var hint = new TextBlock
            {
                Text = "必须用多尺寸 .ico（内含 16/20/24/32/48/256 等尺寸）；只支持 ico，不支持 png。" +
                       "找不到文件或格式不对会自动回落到程序自带图标，不会弹窗。",
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = SettingsUi.ControlColumn
            };
            sp.Children.Add(hint);
            return SettingsUi.Card("自定义图标", sp);
        }

        private static int FullscreenIndex(string mode)
        {
            return mode == "hide" ? 2 : (mode == "dim" ? 1 : 0);
        }
    }
}
