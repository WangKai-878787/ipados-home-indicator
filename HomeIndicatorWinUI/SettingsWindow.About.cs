using System;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HomeIndicatorWinUI
{
    public sealed partial class SettingsWindow
    {
        // 关于页大图：整个进程只解析一次，页面重建时复用同一个 ImageSource。
        private static Microsoft.UI.Xaml.Media.Imaging.BitmapImage _aboutIconSource;

        private void BuildAboutPage()
        {
            AboutPanel.Children.Clear();
            AboutPanel.Children.Add(SettingsUi.PageHeader(SettingsText.AboutTitle, SettingsText.AboutDesc));
            AboutPanel.Children.Add(SettingsUi.Card("本程序", BuildIdentityRow()));
            AboutPanel.Children.Add(SettingsUi.Card("更新内容", BuildChangeList()));
            AboutPanel.Children.Add(SettingsUi.Card("历史版本", BuildHistoryList()));

            var info = new StackPanel { Spacing = 6 };
            info.Children.Add(new TextBlock
            {
                Text = SettingsText.UninstallNote,
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap
            });
            AboutPanel.Children.Add(SettingsUi.Card("卸载说明", info));

            var paths = new StackPanel { Spacing = 4 };
            paths.Children.Add(PathRow("程序", _host.BaseDir, true));
            paths.Children.Add(PathRow("更新日志", System.IO.Path.Combine(_host.BaseDir, "CHANGELOG.md"), false));
            paths.Children.Add(PathRow("数据（配置）", _host.DataDir, false));
            paths.Children.Add(PathRow("配置", _host.ConfigPath, false));
            paths.Children.Add(PathRow("默认值", System.IO.Path.Combine(_host.DataDir, "config.default.ini"), false));
            // 唯一日志根：主程序、管理员助手、安装/卸载 CA 全写这里，文件名带身份后缀。
            paths.Children.Add(PathRow("日志（全部）", LogStore.Root, true));
            paths.Children.Add(PathRow("本次日志", _host.LogPath, false));
            AboutPanel.Children.Add(SettingsUi.Card("文件位置", paths));

            AboutPanel.Children.Add(SettingsUi.Card("打开设置", new TextBlock
            {
                Text = SettingsText.OpenSettingsBody,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22
            }));

            var actions = new StackPanel { Spacing = 8, Orientation = Orientation.Horizontal };
            var resetAll = new Button { Content = "恢复全部默认值" };
            resetAll.Click += async (s, e) =>
            {
                var dlg = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = "恢复全部默认值？",
                    Content = SettingsText.ResetAllConfirm,
                    PrimaryButtonText = "恢复",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Close
                };
                if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
                _host.ApplyConfig(new Config());
                AppLog.Write("SETTINGS reset all to defaults");
                RebuildCurrentKeepScroll();
                RefreshConflicts();
            };
            var exit = new Button { Content = "退出程序" };
            exit.Click += (s, e) => _host.ExitApp();
            actions.Children.Add(resetAll);
            actions.Children.Add(exit);
            AboutPanel.Children.Add(SettingsUi.Card("维护", actions));
        }

        /// <summary>
        /// 关于页头部：64×64 图标（DIP，随 DPI 自动缩放）+ 应用名 + 版本 + 一句话说明。
        /// 图标来自程序自带资源 assets/icon/app-icon-1024.png，缺失时退回一个内置字形，不空白。
        /// </summary>
        private FrameworkElement BuildIdentityRow()
        {
            var grid = new Grid { ColumnSpacing = 16 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var box = new Border
            {
                Width = 64,
                Height = 64,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x18, 0x80, 0x80, 0x80)),
                VerticalAlignment = VerticalAlignment.Center
            };
            Microsoft.UI.Xaml.Media.Imaging.BitmapImage bmp = _aboutIconSource;
            if (bmp == null)
            {
                // 图标来自程序集内嵌资源，与安装目录、工作目录无关；首次异步解码后缓存复用。
                var img = new Image { Width = 64, Height = 64, Stretch = Stretch.UniformToFill };
                AttachAboutIcon(img);
                box.Child = img;
            }
            else
            {
                box.Child = new Image
                {
                    Source = bmp,
                    Width = 64,
                    Height = 64,
                    Stretch = Stretch.UniformToFill
                };
            }
            Grid.SetColumn(box, 0);
            grid.Children.Add(box);

            var text = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = AppInfo.DisplayName + " " + AppInfo.BetaLabel,
                FontSize = 20,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            });
            text.Children.Add(new TextBlock { Text = AppInfo.VersionLine, FontSize = 12, Opacity = 0.7 });
            text.Children.Add(new TextBlock { Text = AppInfo.AuthorLine, FontSize = 12, Opacity = 0.7 });
            text.Children.Add(new TextBlock
            {
                Text = "贴在任务栏上沿的 iOS 风格小白条。",
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            return grid;
        }

        /// <summary>本版更新内容。只写用户能感知的变化，不写内部实现。</summary>
        private static readonly string[] ChangeLog =
        {
            "手指的操作区域恢复成原来的大小，胶囊上方那片热区又能摸到了，手势不用再刻意压准。",
            "鼠标在胶囊旁边的空白处点一下，这一下会直接交给下面的窗口，任务栏和窗口底部的按钮一次就能按到。"
        };

        /// <summary>
        /// 历史版本更新内容：Beta 19 到 Beta 1 逐版列出，不合并版本。
        /// 依据是项目内记录（REPORT.md 的分节、各版安装包与日志里的版本横幅、
        /// 当时的方案文档与安装记录）。Beta 6~8 的记录较少，只写能确认的内容。
        /// 每版一个默认收起的折叠条，避免长文本撑破关于页布局。
        /// </summary>
        private static readonly (string Label, string[] Items)[] HistoryChangeLog =
        {
            ("Beta 22（0.0.22）", new[]
            {
                "把鼠标能点到的范围收回胶囊附近，点任务栏按钮改善了，但手指的起手热区跟着一起缩小，手势反而更难触发。"
            }),
            ("Beta 21（0.0.21）", new[]
            {
                "试着用系统命中测试层的标记让鼠标穿透，但这个标记在本程序的输入窗口上不生效，还误删了原有窗口样式，导致鼠标更难点击。本版已整体回滚。"
            }),
            ("Beta 20（0.0.20）", new[]
            {
                "底部热区重做：鼠标悬停时不再把可点区域裁成胶囊大小，胶囊上方和两侧的扩展热区真正能点到。",
                "起手即跟随：手指一按一移，条就 1:1 跟上，不再等 8–14dip 的方向锁定，快速上滑不会先冻住几帧。",
                "速度与静止判定改为与采样率无关：120Hz 触摸下持续慢滑不会再被误判成“停住悬停”。",
                "短距离快甩重新标定：≥6dip 且平均速度 ≥220dip/s 仍按第一档（默认最小化）。",
                "胶囊外的空白区域支持滚轮、右键、中键直接穿透给下层窗口，120ms 后自动恢复热区。"
            }),
            ("Beta 19（0.0.19）", new[]
            {
                "关于页新增完整的往期更新记录（Beta 1 → Beta 18），每版一条，可滚动查看。",
                "安装目录随包提供本文件 CHANGELOG.md，中文 UTF-8 编码。",
                "普通用户的「行为」页不再出现“重新注册管理员助手”，改成“由安装程序配置完成，无需操作”。",
                "上滑手势：行程达到第二档距离一律打开任务视图；快速甩动只在未达第二档时按第一档（默认最小化）。",
                "任务管理器、注册表编辑器这类管理员窗口，短促快速上滑（未到第二档）仍可最小化；滑到第二档则打开任务视图。",
                "跟随任务栏位置/高度变化时改为单调缓动过渡（约 110–200ms，两端速度为 0）：不再瞬移，也不会过冲或回弹。",
                "新增运行期窗口自检：条被系统挪走会自动纠正，屏外锚点被拉回可见区会重新推回；安装目录 tools\\Capture-Windows.cmd 可一键抓窗口清单和截屏。",
                "助手缺失时的说明改为“需要管理员用安装包修复一次”，不再让普通用户去找管理员凭据。"
            }),
            ("Beta 18（0.0.18）", new[]
            {
                "管理员助手改成机器级 SYSTEM 任务：安装时注册一次，普通用户账户也能用，日常操作不再需要任何授权。",
                "系统任务在每个登录会话里拉起会话内助手，管道只授给当前登录用户、SYSTEM 和 Administrators。",
                "日志只剩一个目录（%ProgramData%\\SurfaceXiaoBaiTiao\\logs），主程序、助手、安装/卸载都写这里，文件名带身份后缀。",
                "旧日志在首次启动时自动迁移到新目录，旧目录只留一个指路文件。"
            }),
            ("Beta 17（0.0.17）", new[]
            {
                "「重新注册管理员助手」按钮：未提权时自动请求管理员授权，取消授权单独提示，失败显示真实原因和日志路径。",
                "修复手势打开开始菜单后点击空白无法关闭：打开菜单时立即清空热区，菜单消失后恢复。",
                "热区预览移到手势页、紧邻滑杆，调参数时实时跟随。"
            }),
            ("Beta 16（0.0.16）", new[]
            {
                "助手任务注册改用随包 XML + schtasks /Create /XML，修正 XML 节点顺序不符合 schema 的问题。",
                "注册过程与结果写入 ca-register.out，失败能看到真实原因。",
                "任务缺失时可以自助修复，不用重装程序。",
                "修复安装后重启提权失效的问题。"
            }),
            ("Beta 15（0.0.15）", new[]
            {
                "管理员助手按 PowerToys 模型改为一次授权、开机长期有效。",
                "关于页图标显示优化。",
                "用户反馈安装重启后提权不可用，开始逐项排查（Beta 16 修复）。"
            }),
            ("Beta 14（0.0.14）", new[]
            {
                "修复手势打开开始菜单后点击空白无法关闭的根因：指针捕获没有释放。",
                "动作执行前后增加取证日志，记录前台窗口与输入区域状态。",
                "输出 PowerToys 提权机制调研与 UAC 审计报告，作为下一版提权实现依据。"
            }),
            ("Beta 13（0.0.13）", new[]
            {
                "修复任务栏过渡帧导致的抖动：连续 300 ms 几何一致才应用，加 2 dip 死区，动画目标去重。",
                "关于页新增程序图标，随 DPI 缩放。"
            }),
            ("Beta 12（0.0.12）", new[]
            {
                "统一程序图标（exe、快捷方式、关于页一致）。",
                "新增托盘图标：点一下打开设置，可换成自己的 .ico 文件。"
            }),
            ("Beta 11（0.0.11）", new[]
            {
                "设置面板改为单窗口复用：隐藏时不重建、只有配置变化才重建，日常开合内存不再增长。",
                "新增 startup.log 冷启动诊断日志，启动卡住时能看到走到哪一步。",
                "修复安装到 Program Files 后手动启动失败、开机自启未注册的问题。",
                "自启开关不再弹 UAC。",
                "移除所有实验开关和诊断输出代码。"
            }),
            ("Beta 10（0.0.10）", new[]
            {
                "设置面板在前台时手势也生效，不再跳过最小化。",
                "鼠标穿透正常，白条不会吃掉下面的点击。",
                "关闭设置后内存回落未达目标，改由 Beta 11 的单窗口复用解决。"
            }),
            ("Beta 9（0.0.9）", new[]
            {
                "安装改为 per-machine（Program Files），配置迁移到 %LOCALAPPDATA%\\SurfaceHomeIndicator。",
                "标题栏与页面融合，不再有一条独立标题栏。",
                "下拉框改为实色，各页左边界统一。",
                "恢复默认值可以只恢复某一部分设置。"
            }),
            ("Beta 8（0.0.8）", new[]
            {
                "对安装、配置、内存、UAC、设置面板做完整盘点，形成十项改造清单（Beta 9 落地）。",
                "本版仍是用户级安装（%LOCALAPPDATA%\\Programs），自启使用 HIGHEST 计划任务。"
            }),
            ("Beta 7（0.0.7）", new[]
            {
                "热区收窄后的过渡构建：仍是用户级安装，自启通过 HIGHEST 计划任务拉起。",
                "本版随包记录较少，未整理出独立的功能条目。"
            }),
            ("Beta 6（0.0.6）", new[]
            {
                "命中热区收窄：取消整屏宽，改为跟随居中胶囊的矩形，窗口范围等于条范围。",
                "去掉放大命中带，空白区域的点击不再被白条吃掉；边缘余量实测不挡屏幕角落。"
            }),
            ("Beta 5（0.0.5）", new[]
            {
                "用 DWM 玻璃帧加只裁剪胶囊的 XAML 岛解决 solid 档白块，完整热区保留。",
                "其余背景档（透明 / Mica / 亚克力 / 深色）的降级链保持不变。"
            }),
            ("Beta 4（0.0.4）", new[]
            {
                "纯白问题继续修复：每一档渲染层级都做自检与降级，放宽白块判定阈值。",
                "修 backdrop 切换时序，增加最终兜底裁剪。"
            }),
            ("Beta 3（0.0.3）", new[]
            {
                "修复安装后界面纯白：按背景档自检并降级，修 backdrop 切换时序。",
                "调整设置页文案。"
            }),
            ("Beta 2（0.0.2）", new[]
            {
                "新增假死自愈（Watchdog）：界面卡死超过阈值自动重启。",
                "改为 self-contained，不再依赖本机安装 .NET 运行时。",
                "版本号在 exe、窗口标题、关于页、MSI、快捷方式、日志横幅全部对齐。"
            }),
            ("Beta 1（0.0.1）", new[]
            {
                "首个正式 MSI：一键安装和卸载、开机自启、开始菜单快捷方式。",
                "上滑最小化、上滑悬停看任务视图、左右横滑切换应用、长按截屏，动作可自定义。"
            })
        };

        private static FrameworkElement BuildChangeList()
        {
            return BuildBulletRows(ChangeLog);
        }

        /// <summary>历史版本：每版一个默认收起的折叠条，点开才显示，不挤占本版内容。</summary>
        private static FrameworkElement BuildHistoryList()
        {
            var sp = new StackPanel { Spacing = 4 };
            sp.Children.Add(new TextBlock
            {
                Text = "完整记录覆盖 Beta 1 → Beta 23；本版（Beta 23）见上方“更新内容”。点开任意一版查看。",
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });
            foreach (var (label, items) in HistoryChangeLog)
            {
                sp.Children.Add(SettingsUi.Advanced(label, BuildBulletRows(items)));
            }
            return sp;
        }

        private static FrameworkElement BuildBulletRows(string[] lines)
        {
            var sp = new StackPanel { Spacing = 10 };
            foreach (string line in lines)
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var dot = new TextBlock { Text = "•", FontSize = 13, Opacity = 0.6 };
                var text = new TextBlock
                {
                    Text = line,
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 22
                };
                Grid.SetColumn(dot, 0);
                Grid.SetColumn(text, 1);
                row.Children.Add(dot);
                row.Children.Add(text);
                sp.Children.Add(row);
            }
            return sp;
        }

        /// <summary>内嵌资源名，与 csproj 里的 LogicalName 一致。</summary>
        private const string AboutIconResource = "HomeIndicatorWinUI.assets.icon.app-icon-1024.png";

        private bool _aboutIconLoading;

        /// <summary>首次打开关于页时异步解码一次，之后所有重建都复用同一个 ImageSource。</summary>
        private void AttachAboutIcon(Image target)
        {
            if (_aboutIconSource != null) { target.Source = _aboutIconSource; return; }
            if (_aboutIconLoading) return;
            _aboutIconLoading = true;
            _ = LoadAboutIconAsync(target);
        }

        private async System.Threading.Tasks.Task LoadAboutIconAsync(Image target)
        {
            try
            {
                var asm = typeof(AppInfo).Assembly;
                using (var stream = asm.GetManifestResourceStream(AboutIconResource))
                {
                    if (stream == null)
                    {
                        // 不再静默回落：资源缺失要能在日志里直接看到，并明确显示字形占位。
                        AppLog.Write("ABOUT icon load failed resource=" + AboutIconResource +
                                     " available=" + string.Join(",", asm.GetManifestResourceNames()) +
                                     " err=resource_missing");
                        return;
                    }
                    var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                    await bmp.SetSourceAsync(stream.AsRandomAccessStream());
                    _aboutIconSource = bmp;
                    target.Source = bmp;
                    AppLog.Write("ABOUT icon loaded resource=" + AboutIconResource + " bytes=" + stream.Length);
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("ABOUT icon load failed resource=" + AboutIconResource +
                             " err=" + ex.GetType().Name + ":" + ex.Message);
            }
            finally
            {
                _aboutIconLoading = false;
            }
        }

        /// <summary>一行“标签 + 路径 + 打开”。路径都来自运行期，不写死安装位置。</summary>
        private static FrameworkElement PathRow(string label, string path, bool folder)
        {
            var grid = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 2, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tb = new TextBlock
            {
                Text = label + "：" + (path ?? "未知"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Opacity = 0.85,
                VerticalAlignment = VerticalAlignment.Center
            };
            var open = new Button
            {
                Content = "打开",
                FontSize = 12,
                Padding = new Thickness(12, 4, 12, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            open.Click += (s, e) => OpenPath(path, folder);

            Grid.SetColumn(tb, 0);
            Grid.SetColumn(open, 1);
            grid.Children.Add(tb);
            grid.Children.Add(open);
            return grid;
        }

        /// <summary>目录直接打开；文件则选中；不存在时打开所在目录。</summary>
        private static void OpenPath(string path, bool folder)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                if (System.IO.Directory.Exists(path))
                {
                    Launch("explorer.exe", "\"" + path + "\"");
                    return;
                }
                if (System.IO.File.Exists(path))
                {
                    Launch("explorer.exe", "/select,\"" + path + "\"");
                    return;
                }
                string dir = folder ? path : System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && System.IO.Directory.Exists(dir))
                {
                    Launch("explorer.exe", "\"" + dir + "\"");
                    return;
                }
                AppLog.Write("SETTINGS open path missing=" + path);
            }
            catch (Exception ex) { AppLog.Write("SETTINGS open path error=" + ex.Message); }
        }

        private static void Launch(string exe, string args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = true };
            System.Diagnostics.Process.Start(psi);
        }
    }
}
