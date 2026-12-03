using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace HomeIndicatorWinUI
{
    public sealed partial class SettingsWindow
    {
        private void BuildGesturePage()
        {
            Config c = _host.Cfg;
            GesturePanel.Children.Clear();
            GesturePanel.Children.Add(SettingsUi.PageHeader(SettingsText.GestureTitle, SettingsText.GestureDesc));

            // 热区预览必须和调整它的滑杆放在一起：把滑杆和预览放进同一组，
            // 拖动滑杆时预览就地跟着变，不用再把视线移到页面另一头。
            GesturePanel.Children.Add(SettingsUi.GroupHeader("热区", "热区比看得见的白条大一圈；下面的预览会随滑杆实时变化。", () =>
                ResetWithConfirm("恢复“热区”默认值", "只恢复热区上方与左右的扩展。", () =>
                {
                    Config d = new Config();
                    c.HitPadTopDip = d.HitPadTopDip;
                    c.HitPadXDip = d.HitPadXDip;
                })));
            GesturePanel.Children.Add(SettingsUi.SliderCard("热区上方扩展", "白条上方多接住一段距离。",
                0, 60, 2, c.HitPadTopDip,
                SliderSetter(v => { c.HitPadTopDip = (int)v; DrawGeometryPreviewLive(); }), " dip"));
            GesturePanel.Children.Add(SettingsUi.SliderCard("热区左右扩展", "白条两端各多接住一段距离。",
                0, 80, 2, c.HitPadXDip,
                SliderSetter(v => { c.HitPadXDip = (int)v; DrawGeometryPreviewLive(); }), " dip"));
            GesturePanel.Children.Add(SettingsUi.Card("热区预览（实时）", BuildGeometryPreview()));

            GesturePanel.Children.Add(SettingsUi.GroupHeader("滑动", null, () =>
                ResetWithConfirm("恢复“滑动”默认值", "只恢复本组的滑动判定参数。", () =>
                {
                    Config d = new Config();
                    c.SwipeStartDip = d.SwipeStartDip;
                    c.SwipeThresholdDip = d.SwipeThresholdDip;
                    c.TaskViewThresholdDip = d.TaskViewThresholdDip;
                    c.HorizontalThresholdDip = d.HorizontalThresholdDip;
                    c.DirectionAngleDeg = d.DirectionAngleDeg;
                })));
            GesturePanel.Children.Add(SettingsUi.SliderCard("启动距离", "手指移动多远才开始算滑动。",
                4, 40, 1, c.SwipeStartDip, SliderSetter(v => c.SwipeStartDip = (int)v), " dip"));
            GesturePanel.Children.Add(SettingsUi.SliderCard("第一档距离", "上滑多远松手算第一档。",
                8, 60, 2, c.SwipeThresholdDip, SliderSetter(v => c.SwipeThresholdDip = (int)v), " dip"));
            GesturePanel.Children.Add(SettingsUi.SliderCard("第二档距离", "上推达到这么远就打开任务视图，甩得再快也算第二档；没达到时才按第一档或快速甩动处理。",
                16, 200, 2, c.TaskViewThresholdDip, SliderSetter(v => c.TaskViewThresholdDip = (int)v), " dip"));
            GesturePanel.Children.Add(SettingsUi.SliderCard("横滑距离", "左右滑多远才切换窗口。",
                8, 60, 2, c.HorizontalThresholdDip, SliderSetter(v => c.HorizontalThresholdDip = (int)v), " dip"));
            GesturePanel.Children.Add(SettingsUi.SliderCard("横滑角度", "偏离水平线多少度以内算横滑。",
                10, 45, 1, c.DirectionAngleDeg, SliderSetter(v => c.DirectionAngleDeg = (int)v), " °"));

            GesturePanel.Children.Add(SettingsUi.GroupHeader("点击与长按", null, () =>
                ResetWithConfirm("恢复“点击与长按”默认值", "只恢复本组的时间参数。", () =>
                {
                    Config d = new Config();
                    c.HoverMs = d.HoverMs;
                    c.SettingsLongPressMs = d.SettingsLongPressMs;
                    c.TapMaxMs = d.TapMaxMs;
                })));
            GesturePanel.Children.Add(SettingsUi.SliderCard("悬停触发时间", "上滑停住多久触发悬停动作。",
                100, 1000, 50, c.HoverMs, SliderSetter(v => c.HoverMs = (int)v), " ms"));
            GesturePanel.Children.Add(SettingsUi.SliderCard("长按判定时间", "按住多久算长按。",
                200, 2000, 50, c.SettingsLongPressMs, SliderSetter(v => c.SettingsLongPressMs = (int)v), " ms"));
            GesturePanel.Children.Add(SettingsUi.SliderCard("轻点最长时间", "按住超过这个时间就不算轻点。",
                100, 500, 20, c.TapMaxMs, SliderSetter(v => c.TapMaxMs = (int)v), " ms"));

            var adv = new StackPanel();
            adv.Children.Add(SettingsUi.SliderCard("横滑长宽比", "横滑时横向位移要比纵向大多少倍。",
                1.0, 3.0, 0.1, c.DirectionRatio, SliderSetter(v => c.DirectionRatio = v), " ×"));
            adv.Children.Add(SettingsUi.SliderCard("悬停松手容差", "差一点没到时间就松手，仍算悬停。",
                0, 300, 10, c.HoverToleranceMs, SliderSetter(v => c.HoverToleranceMs = (int)v), " ms"));
            adv.Children.Add(SettingsUi.SliderCard("轻点抖动范围", "轻点时手指能移动的范围。",
                4, 20, 1, c.TapSlopDip, SliderSetter(v => c.TapSlopDip = (int)v), " dip"));
            adv.Children.Add(SettingsUi.SliderCard("方向锁定时间", "按下后先不判定方向的一小段时间。",
                0, 120, 5, c.HandoffLockMs, SliderSetter(v => c.HandoffLockMs = (int)v), " ms"));
            adv.Children.Add(SettingsUi.SliderCard("Alt+Tab 步进", "转盘里滑多远换一个窗口。",
                24, 160, 4, c.AltTabStepDip, SliderSetter(v => c.AltTabStepDip = (int)v), " dip"));
            adv.Children.Add(SettingsUi.ToggleCard("鼠标穿透",
                "鼠标落在空白处时直接操作下方窗口，白条本身照常可用。",
                c.DeviceSplit != "false", ToggleSetter(v => c.DeviceSplit = v ? "true" : "false")));
            var advReset = SettingsUi.PageReset("恢复“高级”默认值", () =>
                ResetWithConfirm("恢复“高级”默认值", "只恢复本组的高级参数。", () =>
                {
                    Config d = new Config();
                    c.DirectionRatio = d.DirectionRatio;
                    c.HoverToleranceMs = d.HoverToleranceMs;
                    c.TapSlopDip = d.TapSlopDip;
                    c.HandoffLockMs = d.HandoffLockMs;
                    c.AltTabStepDip = d.AltTabStepDip;
                    c.DeviceSplit = d.DeviceSplit;
                }));
            advReset.Margin = new Thickness(0, 8, 0, 0);
            adv.Children.Add(advReset);
            GesturePanel.Children.Add(SettingsUi.Advanced("高级", adv));

            GesturePanel.Children.Add(SettingsUi.PageReset("恢复本页默认值", () =>
                ResetWithConfirm("恢复“手势”页默认值", "本页所有滑动、点击与长按、高级参数都会回到默认值。", () =>
                {
                    Config d = new Config();
                    c.SwipeStartDip = d.SwipeStartDip;
                    c.SwipeThresholdDip = d.SwipeThresholdDip;
                    c.TaskViewThresholdDip = d.TaskViewThresholdDip;
                    c.HorizontalThresholdDip = d.HorizontalThresholdDip;
                    c.DirectionAngleDeg = d.DirectionAngleDeg;
                    c.DirectionRatio = d.DirectionRatio;
                    c.HoverMs = d.HoverMs;
                    c.HoverToleranceMs = d.HoverToleranceMs;
                    c.SettingsLongPressMs = d.SettingsLongPressMs;
                    c.TapMaxMs = d.TapMaxMs;
                    c.TapSlopDip = d.TapSlopDip;
                    c.HandoffLockMs = d.HandoffLockMs;
                    c.AltTabStepDip = d.AltTabStepDip;
                    c.HitPadTopDip = d.HitPadTopDip;
                    c.HitPadXDip = d.HitPadXDip;
                    c.DeviceSplit = d.DeviceSplit;
                })));
        }

        // ---------------- 热区几何预览 ----------------

        // 最近一次真实几何快照。滑杆拖动时先用它画，扩展值直接读当前配置，做到“边拖边看”。
        private GeometrySnapshot _geoSnapshot;

        private FrameworkElement BuildGeometryPreview()
        {
            _geometryCanvas = new Canvas
            {
                Width = 640,
                Height = 120,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _geometryInfo = new TextBlock
            {
                FontSize = 12,
                Opacity = 0.75,
                TextWrapping = TextWrapping.Wrap
            };
            var sp = new StackPanel { Spacing = 6 };
            sp.Children.Add(_geometryCanvas);
            sp.Children.Add(_geometryInfo);

            GeometrySnapshot g = _host.Windows.Count > 0 ? _host.Windows[0].Geometry : null;
            if (g != null) _geoSnapshot = g;
            DrawGeometryPreview(_geoSnapshot);
            return sp;
        }

        private void OnIndicatorGeometryChanged(GeometrySnapshot g)
        {
            if (_geometryCanvas == null) return;
            _geoSnapshot = g;
            DrawGeometryPreview(g);
        }

        /// <summary>滑杆拖动中立刻重画：直接用当前配置的扩展值，不等 ApplyConfig 的防抖。</summary>
        private void DrawGeometryPreviewLive()
        {
            if (_geometryCanvas == null) return;
            DrawGeometryPreview(_geoSnapshot);
        }

        /// <summary>
        /// 外框=热区（白条 + 上方/左右扩展），里面=白条本身。
        /// 扩展值取自当前配置，所以拖动滑杆时预览当场变化；白条与 DPI 取自真实窗口快照。
        /// </summary>
        private void DrawGeometryPreview(GeometrySnapshot g)
        {
            var canvas = _geometryCanvas;
            if (canvas == null) return;
            canvas.Children.Clear();

            double dpi = (g != null && g.Dpi > 0) ? g.Dpi : 96.0;
            double dip = 96.0 / dpi;
            double pillWdip = g != null ? Math.Max(1, g.PillWidth * dip) : Math.Max(1, _host.Cfg.BarWidthDip);
            double pillHdip = g != null ? Math.Max(1, g.PillHeight * dip) : Math.Max(1, _host.Cfg.BarHeightDip);
            double padX = Math.Max(0, _host.Cfg.HitPadXDip);
            double padTop = Math.Max(0, _host.Cfg.HitPadTopDip);
            double wDip = pillWdip + padX * 2;
            double hDip = pillHdip + padTop;

            double k = Math.Min(1.0, Math.Min(600.0 / wDip, 92.0 / hDip));
            double w = Math.Max(2, wDip * k);
            double h = Math.Max(2, hDip * k);
            double x = (640 - w) / 2;
            double y = 12;

            Brush outline = SettingsUi.Res("ControlStrokeColorDefaultBrush")
                            ?? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 128, 128, 128));
            Brush accent = SettingsUi.Res("AccentFillColorDefaultBrush")
                           ?? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 120, 212));
            var accentColor = (accent as SolidColorBrush)?.Color
                              ?? Windows.UI.Color.FromArgb(255, 0, 120, 212);

            // 扩展区淡色填充：一眼能看出“热区比白条大出来的那一圈”。
            var padFill = new Rectangle
            {
                Width = w,
                Height = h,
                Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(34, accentColor.R, accentColor.G, accentColor.B)),
                RadiusX = 4,
                RadiusY = 4
            };
            Canvas.SetLeft(padFill, x);
            Canvas.SetTop(padFill, y);
            canvas.Children.Add(padFill);

            var win = new Rectangle
            {
                Width = w,
                Height = h,
                Stroke = outline,
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                RadiusX = 4,
                RadiusY = 4
            };
            Canvas.SetLeft(win, x);
            Canvas.SetTop(win, y);
            canvas.Children.Add(win);

            double pw = Math.Max(2, pillWdip * k);
            double ph = Math.Max(2, pillHdip * k);
            var pill = new Rectangle
            {
                Width = pw,
                Height = ph,
                Fill = accent,
                RadiusX = ph / 2,
                RadiusY = ph / 2
            };
            // 白条在热区里水平居中、贴底，和真实布局一致。
            Canvas.SetLeft(pill, x + (w - pw) / 2);
            Canvas.SetTop(pill, y + h - ph);
            canvas.Children.Add(pill);

            if (_geometryInfo != null)
            {
                string text = "热区 " + wDip.ToString("0.0") + " × " + hDip.ToString("0.0") + " DIP" +
                              "（白条 " + pillWdip.ToString("0.0") + " × " + pillHdip.ToString("0.0") +
                              "，上方 +" + padTop.ToString("0") +
                              "，左右各 +" + padX.ToString("0") + "）" +
                              " · DPI " + dpi.ToString("0");
                if (g != null)
                {
                    text += " · 实际窗口 " + g.WindowWidth + " × " + g.WindowHeight + " px" +
                            " · 边 " + g.Edge +
                            " · 底边 " + g.BottomSource;
                }
                else
                {
                    text += " · 还没读到实际窗口，当前是按配置推算";
                }
                _geometryInfo.Text = text;
            }
        }
    }
}
