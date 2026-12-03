using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;

namespace HomeIndicatorWinUI
{
    /// <summary>左侧导航的页面标识，避免在各处散落字符串。</summary>
    internal static class SettingsTag
    {
        public const string Gesture = "gesture";
        public const string Bindings = "bindings";
        public const string Look = "look";
        public const string Behavior = "behavior";
        public const string About = "about";
    }

    /// <summary>
    /// 设置面板：左侧分类 + 右侧内容，形态对齐 Windows 11 设置。
    /// 控件值统一从 _host.Cfg 读回，改动写回 Cfg 后经 AppHost.ApplyConfig 落盘并即时生效。
    /// 各页面的构建代码见 SettingsWindow.*.cs。
    /// </summary>
    public sealed partial class SettingsWindow : Window
    {
        /// <summary>本次“打开设置”请求的时间，用来测从请求到窗口可见的耗时。</summary>
        public static long OpenRequestTicks;

        private readonly AppHost _host;
        private readonly DispatcherTimer _applyTimer;
        private bool _loading;
        private bool _autoStartBusy;
        private bool? _autoStartPending;
        private readonly Dictionary<string, ComboBox> _bindingCombos = new Dictionary<string, ComboBox>();
        private readonly Dictionary<string, TextBox> _customBoxes = new Dictionary<string, TextBox>();
        private readonly Dictionary<string, TextBlock> _bindingErrors = new Dictionary<string, TextBlock>();
        private InfoBar _conflictBar;
        private TextBlock _prtScnText;
        private string _currentTag = SettingsTag.Gesture;
        private Frame ContentFrame;

        private StackPanel GesturePanel, BindingPanel, LookPanel, BehaviorPanel, AboutPanel;

        // “当前状态”文本块：改开关时只刷新这几行，不再整页重建，避免滚动位置回到顶部。
        private TextBlock _powerStatus, _ecoStatus, _watchdogStatus, _autoStartStatus;

        // 需要整页重建时，记录重建前的滚动位置，布局完成后恢复。
        private double _pendingScrollOffset = -1;

        // “手势”页的热区预览：画布 + 文字说明，几何变化时只重画这两块。
        private Microsoft.UI.Xaml.Controls.Canvas _geometryCanvas;
        private TextBlock _geometryInfo;

        // 保存委托实例，关闭时才能精确解绑（匿名 lambda 不留引用就无法 -=）。
        private EventHandler<object> _applyTickHandler;
        private RoutedEventHandler _contentLoadedHandler;

        public SettingsWindow(AppHost host)
        {
            AppLog.Write("SETTINGS ctor begin");
            InitializeComponent();
            AppLog.Write("SETTINGS ctor xaml ok");
            _host = host;
            Title = AppInfo.SettingsTitle;
            SettingsUi.ApplyBackdrop(this, RootGrid);
            SetupTitleBar();

            // 方案 A：窗口只建一次，用户点关闭时拦截掉真正的销毁，改成隐藏复用。
            // 退出程序时用 CloseForExit() 放行，保证进程结束时窗口正常销毁。
            try { AppWindow.Closing += OnAppWindowClosing; } catch { }

            // 热区预览订阅真实几何：窗口位置/DPI/任务栏变化时自动重画。
            try
            {
                if (host.Windows.Count > 0)
                    host.Windows[0].GeometryChanged += OnIndicatorGeometryChanged;
            }
            catch { }

            // AppWindow.Resize 用的是物理像素：175% 缩放下直接写 1000x740 会变成 571x423 DIP，
            // NavigationView 会挤成紧凑模式、右侧内容被裁掉。这里按实际 DPI 换算并居中。
            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            uint dpi = Native.GetDpiForWindow(hwnd);
            if (dpi < 96) dpi = 96;
            int w = (int)(1000 * dpi / 96.0);
            int h = (int)(740 * dpi / 96.0);
            AppWindow.Resize(new SizeInt32(w, h));
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(this.AppWindow.Id,
                Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            if (area != null)
            {
                int x = area.WorkArea.X + (area.WorkArea.Width - w) / 2;
                int y = area.WorkArea.Y + Math.Max(0, (area.WorkArea.Height - h) / 2);
                AppWindow.Move(new PointInt32(x, y));
            }
            AppLog.Write("SETTINGS ctor resized dpi=" + dpi + " px=" + w + "x" + h);

            _applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            _applyTickHandler = (s, e) =>
            {
                _applyTimer.Stop();
                _host.ApplyConfig(_host.Cfg);
                // 页面控件已经反映这次改动，记下落盘后的签名，下次显示不需要为它重建。
                _builtConfigSig = ConfigSignature();
            };
            _applyTimer.Tick += _applyTickHandler;

            // Frame 必须在窗口内容真正 Loaded 之后再建/再 Navigate。
            // 实测在 ctor 里 new Frame + Navigate 会在导航时把进程拖死（无异常、日志停在 ctor resized）。
            _contentLoadedHandler = (s, e) =>
            {
                if (ContentFrame != null) return;
                ContentFrame = new Frame();
                ContentHost.Children.Add(ContentFrame);
                ContentFrame.Navigated += OnFrameNavigated;
                NavigateTo(_currentTag, false);
                AppLog.Write("SETTINGS frame ready tag=" + _currentTag);
                FireReady();
            };
            ContentHost.Loaded += _contentLoadedHandler;
            AppLog.Write("SETTINGS ctor built");
        }

        public event Action Ready;
        public bool IsReady { get; private set; }

        /// <summary>窗口当前是否处于“已隐藏、等待复用”的状态。</summary>
        public bool IsHidden { get; private set; }

        // 页面树构建时 config.ini 的 mtime+大小。再次显示时若不一致，说明隐藏期间被外部改过，
        // 才重建一次页面树；一致就直接复用，避免每轮开合都新建控件（实测每次重建永久多占约 2MB）。
        private string _builtConfigSig;

        private bool _closingForExit;

        private void OnAppWindowClosing(Microsoft.UI.Windowing.AppWindow sender,
                                        Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
        {
            if (_closingForExit) return;   // 退出程序时放行，真正销毁
            args.Cancel = true;            // 用户关闭 = 隐藏，不销毁窗口
            HideSettings();
        }

        /// <summary>
        /// 关闭设置 = 隐藏：停掉定时器、解绑几何订阅，页面树保留下来供下次复用。
        /// 隐藏期间没有任何定时器、订阅或动画在跑，只留这棵静态控件树占内存。
        /// </summary>
        public void HideSettings()
        {
            if (IsHidden || _closingForExit) return;
            IsHidden = true;
            try
            {
                // 160ms 防抖窗口里还有没应用的改动：先补跑一次 ApplyConfig 再停表，
                // 否则“改完立刻关窗”改动既不生效也不落盘。
                if (_applyTimer.IsEnabled)
                {
                    _applyTimer.Stop();
                    _host.ApplyConfig(_host.Cfg);
                    _builtConfigSig = ConfigSignature();
                }
            }
            catch { }
            try
            {
                if (_host.Windows.Count > 0)
                    _host.Windows[0].GeometryChanged -= OnIndicatorGeometryChanged;
            }
            catch { }
            try { AppWindow.Hide(); } catch { }
            AppLog.Write("SETTINGS hidden reused=1");
        }

        /// <summary>
        /// 复用显示：重新订阅几何，刷新实时状态文字；只有 config.ini 在隐藏期间被外部改过
        /// （mtime/大小变了）才重建一次页面树。
        /// </summary>
        public void ShowAgain()
        {
            if (!IsHidden) return;
            IsHidden = false;
            try
            {
                if (_host.Windows.Count > 0)
                    _host.Windows[0].GeometryChanged += OnIndicatorGeometryChanged;
            }
            catch { }
            // 先按最新状态准备好内容，再显示，避免窗口闪一下旧页面。
            bool changed = !string.IsNullOrEmpty(_builtConfigSig) && ConfigSignature() != _builtConfigSig;
            if (changed)
            {
                AppLog.Write("SETTINGS config changed, rebuild tree sig=" + _builtConfigSig + "->" + ConfigSignature());
                // 先把隐藏期间的外部改动读进内存，再按新配置重建页面树。
                _host.ReloadConfigFromDisk();
                NavigateTo(_currentTag, false);
            }
            try { AppWindow.Show(); } catch { }
            RefreshLiveState();
            AppLog.Write("SETTINGS show reused=1 tag=" + _currentTag + " rebuild=" + (changed ? 1 : 0));
        }

        /// <summary>config.ini 的 mtime + 大小，用来判断隐藏期间是否被外部改过。</summary>
        private string ConfigSignature()
        {
            try
            {
                var fi = new System.IO.FileInfo(_host.ConfigPath);
                if (!fi.Exists) return "";
                return fi.LastWriteTimeUtc.Ticks + ":" + fi.Length;
            }
            catch { return ""; }
        }

        /// <summary>
        /// 每次显示都刷新的实时状态：电源/省电/看门狗/开机自启文字，以及热区几何数值。
        /// 这些跟配置无关，不能只在配置变动时才更新。
        /// </summary>
        private void RefreshLiveState()
        {
            try { _host.RefreshAutoStartStatus(); } catch { }
            RefreshStatusTexts();
            try
            {
                if (_geometryCanvas != null && _host.Windows.Count > 0)
                {
                    GeometrySnapshot g = _host.Windows[0].Geometry;
                    if (g != null) DrawGeometryPreview(g);
                }
            }
            catch { }
        }

        /// <summary>退出程序时真正关闭窗口（绕过“关闭=隐藏”的拦截）。</summary>
        public void CloseForExit()
        {
            _closingForExit = true;
            try { if (ContentFrame != null) ContentFrame.Navigated -= OnFrameNavigated; } catch { }
            try { Close(); } catch { }
        }

        /// <summary>
        /// 关闭后主动拆掉 XAML 树：设置面板是常驻进程里最大的临时分配（实测打开时多占约 52MB），
        /// 仅把窗口关掉并不会让这些页面和控件被回收。这里断开引用、清空面板，
        /// 再由 AppHost 做一次 GC + EmptyWorkingSet，把内存还给系统。
        /// 必须在 Closed 之后调用；之后这个实例不再可用。
        /// </summary>
        public void ReleaseForClose()
        {
            try
            {
                if (_host != null && _host.Windows.Count > 0)
                    _host.Windows[0].GeometryChanged -= OnIndicatorGeometryChanged;
            }
            catch { }
            try
            {
                if (_applyTimer != null && _applyTickHandler != null)
                {
                    // 同 HideSettings：退出前把防抖窗口里没落盘的改动补跑掉。
                    if (_applyTimer.IsEnabled)
                    {
                        _applyTimer.Stop();
                        _host.ApplyConfig(_host.Cfg);
                    }
                    _applyTimer.Tick -= _applyTickHandler;
                }
                _applyTickHandler = null;
            }
            catch { }
            try
            {
                if (_contentLoadedHandler != null) ContentHost.Loaded -= _contentLoadedHandler;
                _contentLoadedHandler = null;
            }
            catch { }
            try
            {
                if (ContentFrame != null)
                {
                    ContentFrame.Navigated -= OnFrameNavigated;
                    // 导航栈会独立持有每个访问过的 SettingsPage，必须清空，
                    // 否则只把 Content 置空，旧页面仍然活着。
                    ContentFrame.BackStack.Clear();
                    ContentFrame.ForwardStack.Clear();
                    ContentFrame.Content = null;
                    ContentFrame = null;
                }
            }
            catch { }
            try { ContentHost.Children.Clear(); } catch { }
            try { RootGrid.Children.Clear(); } catch { }
            try { Content = null; } catch { }

            GesturePanel = BindingPanel = LookPanel = BehaviorPanel = AboutPanel = null;
            _powerStatus = _ecoStatus = _watchdogStatus = _autoStartStatus = null;
            _conflictBar = null;
            _prtScnText = null;
            _geometryCanvas = null;
            _geometryInfo = null;
            _bindingCombos.Clear();
            _customBoxes.Clear();
            _bindingErrors.Clear();
            AppLog.Write("SETTINGS release refs");
        }

        /// <summary>
        /// 标题栏融合（方案 A+C）：
        /// A —— ExtendsContentIntoTitleBar + SetTitleBar，让内容背景铺到窗口顶边，结构上没有独立标题栏；
        /// C —— 用与内容完全相同的实色画标题栏，靠色值消接缝（本机没有可用材质，不能依赖 Mica）。
        /// 系统按钮（最小化/最大化/关闭）、双击最大化、系统菜单仍由系统提供。
        /// </summary>
        private void SetupTitleBar()
        {
            try
            {
                TitleBarText.Text = AppInfo.FullName;
                ExtendsContentIntoTitleBar = true;
                SetTitleBar(TitleBarDragArea);
                // 标题区高度跟随系统（32 DIP @100%，高 DPI 下 DWM 会按比例缩放）。
                TitleBarRow.Height = new GridLength(32);

                var bg = SettingsUi.Res("SolidBackgroundFillColorBaseBrush") as Microsoft.UI.Xaml.Media.SolidColorBrush;
                var fg = SettingsUi.Res("TextFillColorPrimaryBrush") as Microsoft.UI.Xaml.Media.SolidColorBrush;
                var hover = SettingsUi.Res("SubtleFillColorSecondaryBrush") as Microsoft.UI.Xaml.Media.SolidColorBrush;
                var pressed = SettingsUi.Res("SubtleFillColorTertiaryBrush") as Microsoft.UI.Xaml.Media.SolidColorBrush;

                var tb = AppWindow.TitleBar;
                if (tb != null)
                {
                    if (bg != null)
                    {
                        tb.BackgroundColor = bg.Color;
                        tb.InactiveBackgroundColor = bg.Color;
                        tb.ButtonBackgroundColor = bg.Color;
                        tb.ButtonInactiveBackgroundColor = bg.Color;
                    }
                    if (fg != null)
                    {
                        tb.ForegroundColor = fg.Color;
                        tb.ButtonForegroundColor = fg.Color;
                        tb.ButtonInactiveForegroundColor = fg.Color;
                    }
                    if (hover != null) tb.ButtonHoverBackgroundColor = hover.Color;
                    if (pressed != null) tb.ButtonPressedBackgroundColor = pressed.Color;
                }
                AppLog.Write("SETTINGS titlebar extended=true dragArea=TitleBarDragArea");
            }
            catch (Exception ex)
            {
                AppLog.Write("SETTINGS titlebar failed " + ex.GetType().Name + " " + ex.Message);
            }
        }

        private void FireReady()
        {
            if (IsReady) return;
            IsReady = true;
            AppLog.Write("SETTINGS ready");
            Action h = Ready;
            if (h == null) return;
            try { h(); }
            catch (Exception ex) { AppLog.Write("SETTINGS ready handler error=" + ex.Message); }
        }

        // ---------------- 导航与重建 ----------------

        // SettingsPage 必须是 public 顶层类型：Frame 通过反射激活页面，
        // 私有嵌套类会让 Navigate 抛异常（实测直接终止进程，并在桌面留下半成品窗口）。

        private void NavigateTo(string tag, bool animate = true)
        {
            if (string.IsNullOrEmpty(tag)) return;
            _currentTag = tag;
            if (ContentFrame == null) return;   // 等 Loaded 里再补第一次导航
            bool animationsOn = true;
            try { animationsOn = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled; } catch { }
            NavigationTransitionInfo transition =
                (!animate || !animationsOn)
                    ? new SuppressNavigationTransitionInfo()
                    : new EntranceNavigationTransitionInfo();
            try
            {
                ContentFrame.Navigate(typeof(SettingsPage), tag, transition);
            }
            catch (Exception ex)
            {
                // 导航失败不能拖垮整个进程（失败会终止 app 并留下桌面残窗），退化为静态内容
                AppLog.Write("SETTINGS navigate error tag=" + tag + " error=" + ex);
            }
        }

        private void OnFrameNavigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            string tag = e.Parameter as string ?? SettingsTag.Gesture;
            var body = (e.Content as SettingsPage)?.Body;
            if (body == null) return;
            BuildBody(body, tag);

            // 不让第一个滑杆抢焦点：它一拿到焦点就会弹出数值提示、画出粗焦点框，看着像故障。
            // 焦点落在左侧当前分类上，和系统设置的行为一致。
            DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    var item = Nav.SelectedItem as NavigationViewItem;
                    if (item != null) item.Focus(FocusState.Pointer);
                }
                catch { }
            });
        }

        /// <summary>在当前页的 Body 里重建控件树（导航和复用显示共用）。</summary>
        private void BuildBody(StackPanel body, string tag)
        {
            body.Children.Clear();
            _loading = true;
            try
            {
                switch (tag)
                {
                    case SettingsTag.Gesture: GesturePanel = body; BuildGesturePage(); break;
                    case SettingsTag.Bindings: BindingPanel = body; BuildBindingPage(); break;
                    case SettingsTag.Look: LookPanel = body; BuildLookPage(); break;
                    case SettingsTag.Behavior: BehaviorPanel = body; BuildBehaviorPage(); break;
                    case SettingsTag.About: AboutPanel = body; BuildAboutPage(); break;
                }
            }
            catch (Exception ex)
            {
                // 页面构建异常不能拖死进程：记日志并在页面上留一行提示。
                AppLog.Write("SETTINGS build error tag=" + tag + " error=" + ex);
                body.Children.Add(new TextBlock
                {
                    Text = "这一页没能加载出来，原因已写入日志。",
                    Opacity = 0.8,
                    Margin = new Thickness(0, 12, 0, 0)
                });
            }
            finally { _loading = false; }
            _builtConfigSig = ConfigSignature();
            RestoreScrollOnLayout(body);

            // 不让第一个滑杆抢焦点：它一拿到焦点就会弹出数值提示、画出粗焦点框，看着像故障。
            // 焦点落在左侧当前分类上，和系统设置的行为一致。
            DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    var item = Nav.SelectedItem as NavigationViewItem;
                    if (item != null) item.Focus(FocusState.Pointer);
                }
                catch { }
            });
        }

        /// <summary>
        /// 整页重建仅用于确实需要换掉控件的场景。重建前后保留滚动位置，
        /// 避免用户在页面底部操作时被弹回顶部。
        /// </summary>
        private void RebuildCurrentKeepScroll()
        {
            var sv = SettingsUi.FindScrollViewer(Nav);
            if (sv != null) _pendingScrollOffset = sv.VerticalOffset;
            NavigateTo(_currentTag, false);
        }

        private void RestoreScrollOnLayout(FrameworkElement body)
        {
            double off = _pendingScrollOffset;
            _pendingScrollOffset = -1;
            if (off <= 0 || body == null) return;
            int tries = 0;
            EventHandler<object> handler = null;
            handler = (s, e) =>
            {
                tries++;
                var sv = SettingsUi.FindScrollViewer(Nav);
                if (sv != null && sv.ScrollableHeight >= off - 1)
                {
                    body.LayoutUpdated -= handler;
                    sv.ChangeView(null, off, null, true);
                }
                else if (tries > 30)
                {
                    body.LayoutUpdated -= handler;
                }
            };
            body.LayoutUpdated += handler;
        }

        // ---------------- 状态刷新 ----------------

        /// <summary>只刷新状态文字，不重建页面。</summary>
        private void RefreshStatusTexts()
        {
            if (_powerStatus != null) _powerStatus.Text = _host.PowerStatusText;
            if (_ecoStatus != null) _ecoStatus.Text = _host.EcoQosStatusText;
            if (_watchdogStatus != null) _watchdogStatus.Text = _host.WatchdogStatusText;
            if (_autoStartStatus != null) _autoStartStatus.Text = _host.AutoStartStatusText;
        }

        private void ApplySoon()
        {
            if (_loading) return;
            _applyTimer.Stop();
            _applyTimer.Start();
        }

        /// <summary>
        /// 分组/页面级“恢复默认”：一次确认后改回默认值，重建本页并落盘。
        /// 单项恢复不需要确认（在 Bindings 页已有），这里只处理影响面较大的整组。
        /// </summary>
        private async void ResetWithConfirm(string title, string body, Action apply)
        {
            try
            {
                var dlg = new ContentDialog
                {
                    Title = title,
                    Content = body,
                    PrimaryButtonText = "恢复",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = Content != null ? Content.XamlRoot : null
                };
                ContentDialogResult r = await dlg.ShowAsync();
                if (r != ContentDialogResult.Primary) return;
            }
            catch (Exception ex)
            {
                AppLog.Write("SETTINGS reset dialog failed " + ex.Message);
                return;
            }

            _loading = true;
            try { apply(); }
            catch (Exception ex) { AppLog.Write("SETTINGS reset failed " + ex.Message); }
            finally { _loading = false; }

            AppLog.Write("SETTINGS reset " + title);
            RebuildCurrentKeepScroll();
            ApplySoon();
        }

        // 构建页面时控件会触发一次 ValueChanged/Toggled，用 _loading 挡掉，避免把默认值写回配置。
        private Action<double> SliderSetter(Action<double> set)
        {
            return v => { if (_loading) return; set(v); ApplySoon(); };
        }

        private Action<bool> ToggleSetter(Action<bool> set)
        {
            return v => { if (_loading) return; set(v); ApplySoon(); };
        }

        private Action<int> ComboSetter(Action<int> set)
        {
            return i => { if (_loading) return; set(i); ApplySoon(); };
        }

        private void OnNavSelection(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (ContentFrame == null) return;
            string tag = SettingsTag.Gesture;
            var item = args.SelectedItemContainer as NavigationViewItem;
            if (item != null && item.Tag is string) tag = (string)item.Tag;
            if (tag == _currentTag && ContentFrame.Content != null) return;

            NavigateTo(tag);

            if (tag == SettingsTag.Bindings)
            {
                RefreshPrtScnText();
                RefreshConflicts();
            }
            AppLog.Write("SETTINGS nav=" + tag);
        }
    }
}
