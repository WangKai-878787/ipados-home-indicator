using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HomeIndicatorWinUI
{
    public sealed partial class SettingsWindow
    {
        private void BuildBindingPage()
        {
            BindingPanel.Children.Clear();
            _bindingCombos.Clear();
            _customBoxes.Clear();
            _bindingErrors.Clear();

            BindingPanel.Children.Add(SettingsUi.PageHeader(SettingsText.BindingTitle, SettingsText.BindingDesc));

            _conflictBar = new InfoBar
            {
                Severity = InfoBarSeverity.Warning,
                IsOpen = false,
                IsClosable = false,
                Title = "有重复绑定"
            };
            BindingPanel.Children.Add(_conflictBar);

            foreach (string gesture in ActionCatalog.Gestures)
                BindingPanel.Children.Add(BuildBindingRow(gesture));

            _prtScnText = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.7
            };
            var prtScnStack = new StackPanel { Spacing = 6 };
            prtScnStack.Children.Add(new TextBlock
            {
                Text = "系统可能把 PrintScreen 键设成打开截图工具。小白条按系统当前设置执行。",
                FontSize = 12,
                Opacity = 0.75,
                TextWrapping = TextWrapping.Wrap
            });
            prtScnStack.Children.Add(_prtScnText);
            BindingPanel.Children.Add(SettingsUi.Card("PrintScreen 键", prtScnStack));

            BindingPanel.Children.Add(SettingsUi.PageReset("恢复全部绑定", () =>
                ResetWithConfirm("恢复全部手势绑定", "七个手势都会回到各自默认动作。", () =>
                {
                    foreach (string gesture in ActionCatalog.Gestures)
                        _host.Cfg.SetBinding(gesture, Config.DefaultBinding(gesture));
                    AppLog.Write("SETTINGS bind reset all");
                })));

            RefreshPrtScnText();
            // 整页重建后也要重算一次冲突提示（分组/页面恢复默认会走到这里）。
            RefreshConflicts();
        }

        private Border BuildBindingRow(string gesture)
        {
            Config c = _host.Cfg;
            string current = c.GetBinding(gesture);
            bool isCustom = current.StartsWith(ActionCatalog.KeysPrefix, StringComparison.Ordinal);

            var grid = new Grid { ColumnSpacing = 12, RowSpacing = 6 };
            // 与其它页同一套栅格：标签列 200，控件从同一条竖线开始。
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SettingsUi.LabelColumn) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var title = new TextBlock
            {
                Text = ActionCatalog.GestureDisplay[gesture],
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 0); Grid.SetRow(title, 0);
            grid.Children.Add(title);

            string[] items = new string[ActionCatalog.Builtins.Length + 1];
            for (int i = 0; i < ActionCatalog.Builtins.Length; i++)
                items[i] = ActionCatalog.Display(ActionCatalog.Builtins[i]);
            items[items.Length - 1] = "自定义快捷键…";

            int index = 0;
            if (isCustom) index = ActionCatalog.Builtins.Length;
            else
            {
                int i = Array.IndexOf(ActionCatalog.Builtins, current);
                if (i >= 0) index = i;
            }
            var combo = SettingsUi.Dropdown(items, index, 320);
            combo.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(combo, 1); Grid.SetRow(combo, 0);
            grid.Children.Add(combo);
            _bindingCombos[gesture] = combo;

            var reset = new Button { Content = "恢复默认", VerticalAlignment = VerticalAlignment.Center };
            reset.Click += (s, e) =>
            {
                c.SetBinding(gesture, Config.DefaultBinding(gesture));
                RebuildBindingPageKeepScroll();
            };
            Grid.SetColumn(reset, 2); Grid.SetRow(reset, 0);
            grid.Children.Add(reset);

            var custom = new TextBox
            {
                PlaceholderText = "例如 CTRL+ALT+T / WIN+SHIFT+S",
                Text = isCustom ? current.Substring(ActionCatalog.KeysPrefix.Length) : "",
                Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed,
                FontFamily = new FontFamily("Consolas")
            };
            Grid.SetColumn(custom, 1); Grid.SetRow(custom, 1);
            grid.Children.Add(custom);
            _customBoxes[gesture] = custom;

            var error = new TextBlock
            {
                Text = "这个组合键看不懂，先没有应用。",
                FontSize = 12,
                Foreground = SettingsUi.Res("SystemFillColorCriticalBrush"),
                Visibility = Visibility.Collapsed
            };
            Grid.SetColumn(error, 1); Grid.SetRow(error, 2);
            grid.Children.Add(error);
            _bindingErrors[gesture] = error;

            combo.SelectionChanged += (s, e) =>
            {
                if (_loading) return;
                int sel = combo.SelectedIndex;
                if (sel < 0) return;
                if (sel < ActionCatalog.Builtins.Length)
                {
                    string action = ActionCatalog.Builtins[sel];
                    c.SetBinding(gesture, action);
                    custom.Visibility = Visibility.Collapsed;
                    error.Visibility = Visibility.Collapsed;
                    AppLog.Write("SETTINGS bind gesture=" + gesture + " action=" + action);
                    ApplySoon();
                }
                else
                {
                    custom.Visibility = Visibility.Visible;
                    custom.Focus(FocusState.Programmatic);
                }
                RefreshConflicts();
            };

            Action commitCustom = () =>
            {
                string text = (custom.Text ?? "").Trim();
                if (text.Length == 0) { error.Visibility = Visibility.Collapsed; return; }
                ushort[] vks = ActionCatalog.ParseCombo(text);
                if (vks == null)
                {
                    error.Visibility = Visibility.Visible;
                    AppLog.Write("SETTINGS bind invalid gesture=" + gesture + " text=" + text);
                    return;
                }
                error.Visibility = Visibility.Collapsed;
                c.SetBinding(gesture, ActionCatalog.KeysPrefix + text.ToUpperInvariant());
                AppLog.Write("SETTINGS bind gesture=" + gesture +
                             " action=" + c.GetBinding(gesture) +
                             " vk=" + string.Join("+", vks.Select(v => "0x" + v.ToString("X2"))));
                if (!_loading) ApplySoon();
                if (!_loading) RefreshConflicts();
            };
            custom.LostFocus += (s, e) => commitCustom();
            custom.KeyDown += (s, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) commitCustom();
            };

            return SettingsUi.Container(grid);
        }

        private void RebuildBindingPageKeepScroll()
        {
            RebuildCurrentKeepScroll();
            RefreshConflicts();
            ApplySoon();
        }

        private void RefreshPrtScnText()
        {
            if (_prtScnText == null) return;
            _prtScnText.Text = "当前系统行为：" + ActionCatalog.PrtScnBehaviorText() + "。";
        }

        private void RefreshConflicts()
        {
            if (_conflictBar == null) return;
            var seen = new Dictionary<string, List<string>>();
            foreach (string g in ActionCatalog.Gestures)
            {
                string a = _host.Cfg.GetBinding(g);
                if (a == ActionCatalog.Off) continue;
                if (!seen.ContainsKey(a)) seen[a] = new List<string>();
                seen[a].Add(ActionCatalog.GestureDisplay[g]);
            }
            var dups = seen.Where(kv => kv.Value.Count > 1).ToList();
            if (dups.Count == 0)
            {
                _conflictBar.IsOpen = false;
                return;
            }
            _conflictBar.Message = string.Join("；", dups.Select(kv =>
                string.Join(" / ", kv.Value) + " 都用了「" + ActionCatalog.Display(kv.Key) + "」"));
            _conflictBar.IsOpen = true;
            AppLog.Write("SETTINGS conflict " + _conflictBar.Message);
        }
    }
}
