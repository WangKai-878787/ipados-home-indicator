using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 设置页的控件工厂与主题处理。样式只在这里定义一次，各页面不再自己拼卡片。
    /// 观感对齐 Windows 11 设置：卡片底、1px 描边、4 圆角、16/12 内边距。
    /// </summary>
    internal static class SettingsUi
    {
        // 统一版式栅格：五页共用，不要在页面里另写数字。
        public const double MarginX = 36;        // 页面左右安全边距
        public const double CardPadding = 16;    // 卡片内边距
        public const double LabelColumn = 200;   // 卡片左列（标签）固定宽
        public const double ControlColumn = 384; // 控件列宽（1000 DIP 窗口下的可用值）
        public const double ContentMaxWidth = 1000;

        /// <summary>
        /// 窗口背景：始终实色。
        /// 本机实测 SystemBackdrop 赋值后 DWMWA_SYSTEMBACKDROP_TYPE 仍为 0、没有任何材质，
        /// 半透明刷会被合成器画成不透明白，所以这里不再依赖 Mica，统一用实色底。
        /// </summary>
        public static void ApplyBackdrop(Window window, Panel root)
        {
            bool mica = false;
            try { mica = Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported(); }
            catch { }
            bool transparency = true;
            try { transparency = new Windows.UI.ViewManagement.UISettings().AdvancedEffectsEnabled; }
            catch { }

            Brush b = Res("SolidBackgroundFillColorBaseBrush");
            if (b == null) b = Res("LayerFillColorDefaultBrush");
            if (b != null && root != null) root.Background = b;
            AppLog.Write("SETTINGS backdrop solid mica_api=" + mica + " transparency=" + transparency);
        }

        /// <summary>页面标题：28 号 SemiBold + 一行说明。</summary>
        public static FrameworkElement PageHeader(string title, string desc)
        {
            var sp = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 8) };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 28, FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrEmpty(desc))
                sp.Children.Add(new TextBlock { Text = desc, FontSize = 13, Opacity = 0.75, TextWrapping = TextWrapping.Wrap });
            return sp;
        }

        /// <summary>分组标题：14 号 SemiBold，和卡片拉开距离。onReset 非空时右侧出现“恢复本组”。</summary>
        public static FrameworkElement GroupHeader(string title, string desc = null, Action onReset = null)
        {
            var sp = new StackPanel { Spacing = 2, Margin = new Thickness(0, 20, 0, 6) };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrEmpty(desc))
                sp.Children.Add(new TextBlock { Text = desc, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap });

            if (onReset == null) return sp;

            var row = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 20, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Margin = new Thickness(0);
            Grid.SetColumn(sp, 0);
            var link = new HyperlinkButton { Content = "恢复本组", Padding = new Thickness(8, 2, 8, 2), FontSize = 12 };
            link.Click += (s, e) => { if (onReset != null) onReset(); };
            Grid.SetColumn(link, 1);
            row.Children.Add(sp);
            row.Children.Add(link);
            return row;
        }

        /// <summary>页面底部的“恢复本页默认值”。</summary>
        public static FrameworkElement PageReset(string text, Action onClick)
        {
            var link = new HyperlinkButton { Content = text, Margin = new Thickness(0, 24, 0, 8), FontSize = 13 };
            link.Click += (s, e) => { if (onClick != null) onClick(); };
            return link;
        }

        public static Border Card(string title, string desc, FrameworkElement control)
        {
            var grid = new Grid { ColumnSpacing = 16 };
            // 左列固定 200：所有卡片的控件都从同一条竖线开始（Beta 8 之前是 Star，随内容浮动）。
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelColumn) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock { Text = title, FontSize = 14 });
            if (!string.IsNullOrEmpty(desc))
                left.Children.Add(new TextBlock { Text = desc, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(left, 0);
            control.VerticalAlignment = VerticalAlignment.Center;
            // 默认右对齐（开关/按钮）；ComboBox 与滑块网格由调用方改成 Stretch/Left，
            // 让它们的起始位置统一落在“标签列 200 + 间距 16”这条竖线上。
            control.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(control, 1);
            grid.Children.Add(left);
            grid.Children.Add(control);
            return Shell(grid);
        }

        /// <summary>标题在上、内容在下的卡片，用于状态行和说明块。</summary>
        public static Border Card(string title, FrameworkElement content)
        {
            var sp = new StackPanel { Spacing = 8 };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(content);
            return Shell(sp);
        }

        public static Border SliderCard(string title, string desc, double min, double max, double step,
                                        double value, Action<double> setter, string suffix)
        {
            // 固定 300 的轨道 + 固定 64 的数值：起点恒定在控件列的左边缘，不再随卡片宽度漂移。
            var grid = new Grid { ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Left };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                StepFrequency = step,
                Value = value,
                MinWidth = 240,
                MaxWidth = 300,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var val = new TextBlock
            {
                Text = value.ToString("0") + suffix,
                MinWidth = 64,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13,
                Opacity = 0.8
            };
            slider.ValueChanged += (s, e) =>
            {
                val.Text = e.NewValue.ToString("0") + suffix;
                if (setter != null) setter(e.NewValue);
            };
            Grid.SetColumn(slider, 0);
            Grid.SetColumn(val, 1);
            grid.Children.Add(slider);
            grid.Children.Add(val);
            return Card(title, desc, grid);
        }

        public static Border ToggleCard(string title, string desc, bool value, Action<bool> setter)
        {
            ToggleSwitch ignored;
            return ToggleCard(title, desc, value, setter, out ignored);
        }

        /// <summary>带出开关本身，便于在设置失败时把界面状态拨回真实值。</summary>
        public static Border ToggleCard(string title, string desc, bool value, Action<bool> setter, out ToggleSwitch created)
        {
            var toggle = new ToggleSwitch { IsOn = value, VerticalAlignment = VerticalAlignment.Center };
            created = toggle;
            toggle.Toggled += (s, e) =>
            {
                if (setter != null) setter(toggle.IsOn);
            };
            return Card(title, desc, toggle);
        }

        public static Border ComboCard(string title, string desc, string[] items, int selected, Action<int> setter)
        {
            var combo = Dropdown(items, selected);
            combo.SelectionChanged += (s, e) =>
            {
                if (setter != null) setter(combo.SelectedIndex);
            };
            Border card = Card(title, desc, combo);
            combo.HorizontalAlignment = HorizontalAlignment.Stretch;
            return card;
        }

        /// <summary>
        /// 统一的下拉：始终实色。
        /// WinUI 3 的 ComboBox 下拉是独立 HWND（Microsoft.UI.Content.PopupWindowSiteBridge），
        /// 根窗口的 SystemBackdrop 不会继承过去；半透明画刷落到这个 HWND 上会发灰、发透。
        /// 实色画笔统一在 App.xaml 的 ThemeDictionaries 里覆盖，这里不再塞局部半透明资源，
        /// 否则会盖掉应用级的不透明设置。
        /// </summary>
        public static ComboBox Dropdown(string[] items, int selected, double minWidth = 220)
        {
            var combo = new ComboBox { MinWidth = minWidth };
            if (items != null)
                foreach (string it in items) combo.Items.Add(it);
            combo.SelectedIndex = selected < 0 ? 0 : selected;

            // 资源覆盖万一被模板吃掉，展开时再做一次兜底：直接把 Popup 内部 Border 的
            // Background 换成不透明 SolidColorBrush，并写日志给出实际 ARGB。
            combo.DropDownOpened += (s, e) => EnforceOpaqueDropDown(combo);
            return combo;
        }

        private static void EnforceOpaqueDropDown(ComboBox combo)
        {
            try
            {
                if (combo.XamlRoot == null) return;
                foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(combo.XamlRoot))
                {
                    Border border = popup.Child as Border ?? FindPopupBorder(popup.Child);
                    if (border == null) continue;

                    bool dark = combo.ActualTheme == ElementTheme.Dark;
                    string before = DescribeBrush(border.Background);
                    border.Background = new SolidColorBrush(dark
                        ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20)
                        : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3));
                    border.BorderBrush = new SolidColorBrush(dark
                        ? Windows.UI.Color.FromArgb(36, 255, 255, 255)
                        : Windows.UI.Color.FromArgb(34, 0, 0, 0));
                    if (border.BorderThickness.Left == 0)
                        border.BorderThickness = new Thickness(1);
                    AppLog.Write("SETTINGS combo popup bg_before=" + before +
                                 " bg_after=" + DescribeBrush(border.Background) +
                                 " theme=" + combo.ActualTheme);
                    return;
                }
                AppLog.Write("SETTINGS combo popup enforce skipped reason=no_popup_border");
            }
            catch (Exception ex)
            {
                AppLog.Write("SETTINGS combo popup enforce error=" + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static Border FindPopupBorder(DependencyObject node)
        {
            if (node == null) return null;
            if (node is Border b) return b;
            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++)
            {
                Border r = FindPopupBorder(VisualTreeHelper.GetChild(node, i));
                if (r != null) return r;
            }
            return null;
        }

        private static string DescribeBrush(Brush b)
        {
            if (b is SolidColorBrush s) return s.Color.ToString();
            return b == null ? "null" : b.GetType().Name;
        }

        /// <summary>高级设置折叠块：标题 + 内容，样式与卡片一致。</summary>
        public static Expander Advanced(string title, UIElement content)
        {
            return new Expander
            {
                Header = title,
                Content = content,
                IsExpanded = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(16, 8, 16, 12),
                Background = Res("CardBackgroundFillColorDefaultBrush"),
                BorderBrush = Res("CardStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4)
            };
        }

        public static Expander Advanced(string title, StackPanel content)
        {
            content.Spacing = 4;
            return Advanced(title, (UIElement)content);
        }

        /// <summary>自定义布局的行也用同一套卡片外观。</summary>
        public static Border Container(FrameworkElement child)
        {
            return Shell(child);
        }

        private static Border Shell(FrameworkElement child)
        {
            return new Border
            {
                Background = Res("CardBackgroundFillColorDefaultBrush"),
                BorderBrush = Res("CardStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 0, 0, 4),
                Child = child
            };
        }

        public static Brush Res(string key)
        {
            object v;
            if (Application.Current != null && Application.Current.Resources.TryGetValue(key, out v))
                return v as Brush;
            return null;
        }

        public static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            if (root is ScrollViewer sv) return sv;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }
    }
}
