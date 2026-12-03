using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HomeIndicatorWinUI
{
    public sealed partial class SettingsWindow
    {
        private void BuildBehaviorPage()
        {
            Config c = _host.Cfg;
            BehaviorPanel.Children.Clear();
            BehaviorPanel.Children.Add(SettingsUi.PageHeader(SettingsText.BehaviorTitle, SettingsText.BehaviorDesc));

            // ---- 显示 ----
            BehaviorPanel.Children.Add(SettingsUi.GroupHeader("显示", null, () =>
                ResetWithConfirm("恢复“显示”默认值", "只恢复自动隐藏的时机与空闲秒数。", () =>
                {
                    Config d = new Config();
                    c.VisibilityPolicy = d.VisibilityPolicy;
                    c.IdleFadeSeconds = d.IdleFadeSeconds;
                })));
            BehaviorPanel.Children.Add(SettingsUi.ComboCard("自动隐藏", "白条什么时候自动藏起来。",
                new[] { "始终显示", "触摸屏设备 3 秒后淡出", "空闲若干秒后淡出" },
                c.VisibilityPolicy == "touch" ? 1 : (c.VisibilityPolicy == "idle_fade" ? 2 : 0),
                ComboSetter(i => c.VisibilityPolicy = i == 1 ? "touch" : (i == 2 ? "idle_fade" : "always"))));
            BehaviorPanel.Children.Add(SettingsUi.SliderCard("空闲秒数", "选空闲淡出时，多少秒后隐藏。",
                1, 30, 1, c.IdleFadeSeconds, SliderSetter(v => c.IdleFadeSeconds = (int)v), " s"));

            // ---- 贴合 ----
            BehaviorPanel.Children.Add(SettingsUi.GroupHeader("贴合", null, () =>
                ResetWithConfirm("恢复“贴合”默认值", "只恢复白条与任务栏的贴合方式。", () =>
                {
                    Config d = new Config();
                    c.DockMode = d.DockMode;
                    c.AutoDock = d.AutoDock;
                    c.TabletRegistry = d.TabletRegistry;
                })));
            BehaviorPanel.Children.Add(SettingsUi.ComboCard("位置", "白条浮在任务栏上方，还是叠在任务栏里。",
                new[] { "任务栏上方", "叠在任务栏内" }, c.DockMode == "overlay_taskbar" ? 1 : 0,
                ComboSetter(i => c.DockMode = i == 1 ? "overlay_taskbar" : "above_taskbar")));
            BehaviorPanel.Children.Add(SettingsUi.ToggleCard("跟随任务栏", "任务栏高度变化时自动调整位置。",
                c.AutoDock, ToggleSetter(v => c.AutoDock = v)));
            BehaviorPanel.Children.Add(SettingsUi.ToggleCard("读取平板模式", "按当前是平板还是桌面，取对应的任务栏高度。",
                c.TabletRegistry, ToggleSetter(v => c.TabletRegistry = v)));

            // ---- 兼容性 ----
            BehaviorPanel.Children.Add(SettingsUi.GroupHeader("兼容性", null, () =>
                ResetWithConfirm("恢复“兼容性”默认值", "只恢复开始菜单保护、鼠标与管理员助手。", () =>
                {
                    Config d = new Config();
                    c.StartMenuGuard = d.StartMenuGuard;
                    c.EnableMousePointer = d.EnableMousePointer;
                    c.AllowElevation = d.AllowElevation;
                })));
            BehaviorPanel.Children.Add(SettingsUi.ToggleCard("关掉误开的开始菜单", "按 Win 键动作后，顺手把开始菜单收起来。",
                c.StartMenuGuard, ToggleSetter(v => c.StartMenuGuard = v)));
            BehaviorPanel.Children.Add(SettingsUi.ToggleCard("允许鼠标操作", "关闭后鼠标点不了白条，触摸不受影响。",
                c.EnableMousePointer, ToggleSetter(v => c.EnableMousePointer = v)));
            BehaviorPanel.Children.Add(SettingsUi.ToggleCard("管理员助手",
                "有些程序以管理员身份运行，小白条默认动不了。开启后就能最小化、还原、关闭这类窗口，"
                + "不会每次操作都弹出授权。",
                c.AllowElevation, ToggleSetter(v => c.AllowElevation = v)));
            var helperStatus = new TextBlock
            {
                Text = "助手状态：" + ElevationBroker.StatusText,
                FontSize = 12,
                Opacity = 0.6,
                TextWrapping = TextWrapping.Wrap
            };
            BehaviorPanel.Children.Add(helperStatus);

            // 普通用户不出现“注册/修复”入口：安装时 SYSTEM 任务已经注册好，这里没有任何需要他做的事。
            // 只有管理员（或已提权）才显示修复按钮，避免普通用户看到像失败的文案或点了没反应。
            bool canRegister = ElevationHelperTask.IsElevated() || TokenTools.InAdminGroup;
            if (canRegister)
            {
                // 任务缺失时用户不能只看到“提权没反应”：给出明确结论 + 一键重新注册 + 日志路径。
                var repairButton = new Button { Content = "重新注册管理员助手" };
                var repairInfo = new TextBlock
                {
                    FontSize = 12,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 0)
                };
                repairButton.Click += async (s, e) =>
                {
                    repairButton.IsEnabled = false;
                    bool elevated = ElevationHelperTask.IsElevated();
                    repairInfo.Text = elevated
                        ? "正在注册管理员助手…"
                        : "正在请求管理员权限…\nWindows 会弹出一次“用户账户控制”，点“是”才会完成注册；点“否”不会改动任何东西。\n" +
                          "注册的是机器级的 SYSTEM 任务（不是当前账户的任务），注册成功后所有账户都能用。";

                    ElevationHelperTask.RegisterAttempt r = null;
                    try { r = await System.Threading.Tasks.Task.Run(() => ElevationHelperTask.RegisterInteractive()); }
                    catch (Exception ex) { repairInfo.Text = "注册异常：" + ex.Message; }

                    ElevationBroker.RefreshStatus();
                    helperStatus.Text = "助手状态：" + ElevationBroker.StatusText;

                    if (r != null)
                    {
                        if (r.UserCanceled)
                        {
                            repairInfo.Text = "你取消了管理员授权，管理员助手没有改动。\n" + (r.Reason ?? "");
                        }
                        else if (r.StandardUser)
                        {
                            repairInfo.Text = r.Reason;
                        }
                        else if (r.Ok)
                        {
                            repairInfo.Text = "已重新注册机器级 SYSTEM 助手任务，所有账户都可使用。\n日志：" + r.LogPath;
                        }
                        else
                        {
                            var sb = new System.Text.StringBuilder();
                            sb.Append("注册失败：").Append(r.Reason ?? ("exit=" + r.ExitCode));
                            if (!string.IsNullOrEmpty(r.Detail))
                                sb.Append("\n提权子进程输出：").Append(r.Detail.Trim());
                            sb.Append("\n安装期 CA 输出：").Append(DescribeCaOut(r.CaOut));
                            sb.Append("\n日志：").Append(r.LogPath);
                            repairInfo.Text = sb.ToString();
                        }
                    }
                    repairButton.IsEnabled = true;
                };
                BehaviorPanel.Children.Add(SettingsUi.Card("助手修复",
                    "管理员助手由一个 SYSTEM 系统任务常驻，并在每个登录会话里拉起会话内助手。"
                    + "它被系统或安全软件删掉时，在这里点一下就能重新注册（需要管理员账户，只弹这一次授权）。",
                    new StackPanel { Children = { repairButton, repairInfo } }));
            }
            else
            {
                var note = new TextBlock
                {
                    Text = "由安装程序配置完成，无需操作。",
                    FontSize = 12,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 0)
                };
                BehaviorPanel.Children.Add(SettingsUi.Card("助手配置",
                    "管理员助手是机器级的 SYSTEM 任务，安装时已经注册好，所有账户共用；"
                    + "日常操作不会弹授权，这里没有需要做的事。",
                    note));
            }

            // ---- 性能 ----
            BehaviorPanel.Children.Add(SettingsUi.GroupHeader("性能与省电", null, () =>
                ResetWithConfirm("恢复“性能与省电”默认值", "只恢复自动省电与效率模式。", () =>
                {
                    Config d = new Config();
                    c.PowerSaverAuto = d.PowerSaverAuto;
                    c.EcoQosMode = d.EcoQosMode;
                    c.EcoApplyIdlePriority = d.EcoApplyIdlePriority;
                    c.EcoApplyThrottle = d.EcoApplyThrottle;
                    c.EcoUiTimeCritical = d.EcoUiTimeCritical;
                    c.EcoHoldMs = d.EcoHoldMs;
                })));
            BehaviorPanel.Children.Add(SettingsUi.ToggleCard("自动省电",
                "电池供电且系统开着节能模式时，降低动画帧率。",
                c.PowerSaverAuto, ToggleSetter(v =>
                {
                    c.PowerSaverAuto = v;
                    _host.ReevaluatePower();
                    if (_powerStatus != null) _powerStatus.Text = _host.PowerStatusText;
                })));
            _powerStatus = StatusText(_host.PowerStatusText);
            BehaviorPanel.Children.Add(SettingsUi.Card("当前是否省电", _powerStatus));

            var eco = new StackPanel();
            var ecoCombo = SettingsUi.Dropdown(new[] { "跟随 Windows 节能模式", "始终关闭", "始终开启" },
                c.EcoQosMode == "always" ? 2 : (c.EcoQosMode == "off" ? 1 : 0));
            ecoCombo.HorizontalAlignment = HorizontalAlignment.Right;
            ecoCombo.SelectionChanged += (s, e) =>
            {
                if (_loading) return;
                c.EcoQosMode = ecoCombo.SelectedIndex == 2 ? "always"
                             : (ecoCombo.SelectedIndex == 1 ? "off" : "follow");
                ApplySoon();
                _host.ReevaluateEcoQos();
                if (_ecoStatus != null) _ecoStatus.Text = _host.EcoQosStatusText;
            };
            eco.Children.Add(SettingsUi.Card("模式", "默认跟随系统，不改系统的电量策略。", ecoCombo));
            eco.Children.Add(SettingsUi.ToggleCard("优先让出 CPU", "把整个进程的优先级降到最低。",
                c.EcoApplyIdlePriority, ToggleSetter(v => c.EcoApplyIdlePriority = v)));
            eco.Children.Add(SettingsUi.ToggleCard("限制后台线程", "降低非关键线程的调度频率。",
                c.EcoApplyThrottle, ToggleSetter(v => c.EcoApplyThrottle = v)));
            eco.Children.Add(SettingsUi.ToggleCard("界面线程优先", "把界面线程提到最高优先级。",
                c.EcoUiTimeCritical, ToggleSetter(v => c.EcoUiTimeCritical = v)));
            eco.Children.Add(SettingsUi.ComboCard("结束后恢复", "操作停止多久后重新进入省电。",
                new[] { "立即", "500 ms", "1500 ms" },
                c.EcoHoldMs >= 1500 ? 2 : (c.EcoHoldMs >= 500 ? 1 : 0),
                ComboSetter(i => c.EcoHoldMs = i == 2 ? 1500 : (i == 1 ? 500 : 0))));
            _ecoStatus = StatusText(_host.EcoQosStatusText);
            eco.Children.Add(SettingsUi.Card("当前状态", _ecoStatus));
            BehaviorPanel.Children.Add(SettingsUi.Advanced("效率模式", eco));

            // ---- 稳定 ----
            BehaviorPanel.Children.Add(SettingsUi.GroupHeader("稳定", null, () =>
                ResetWithConfirm("恢复“稳定”默认值", "只恢复卡住重启与判定时间。", () =>
                {
                    Config d = new Config();
                    c.WatchdogEnabled = d.WatchdogEnabled;
                    c.WatchdogTimeoutMs = d.WatchdogTimeoutMs;
                })));
            BehaviorPanel.Children.Add(SettingsUi.ToggleCard("卡住后自动重启", "界面卡住超过设定时间就重启自己。",
                c.WatchdogEnabled, v =>
                {
                    if (_loading) return;
                    c.WatchdogEnabled = v;
                    ApplySoon();
                    var tb = _watchdogStatus;
                    DispatcherQueue.TryEnqueue(async () =>
                    {
                        await System.Threading.Tasks.Task.Delay(400);
                        if (tb != null) tb.Text = _host.WatchdogStatusText;
                    });
                }));
            _watchdogStatus = StatusText(_host.WatchdogStatusText);
            BehaviorPanel.Children.Add(SettingsUi.Card("当前状态", _watchdogStatus));

            var stable = new StackPanel();
            stable.Children.Add(SettingsUi.ComboCard("判定时间", "多久没响应算卡住。",
                new[] { "10 秒", "12 秒", "15 秒" },
                c.WatchdogTimeoutMs <= 10000 ? 0 : (c.WatchdogTimeoutMs >= 15000 ? 2 : 1),
                ComboSetter(i => c.WatchdogTimeoutMs = i == 0 ? 10000 : (i == 2 ? 15000 : 12000))));
            BehaviorPanel.Children.Add(SettingsUi.Advanced("重启判定", stable));

            // ---- 开机 ----
            BehaviorPanel.Children.Add(SettingsUi.GroupHeader("开机"));
            bool autoOn = _autoStartPending ?? _host.AutoStartEnabled;
            ToggleSwitch autoToggle = null;
            BehaviorPanel.Children.Add(SettingsUi.ToggleCard("开机自动启动",
                "登录后自动在后台运行小白条，不弹窗、不抢焦点。关闭后下次登录不再自动启动，切换不需要管理员权限。"
                + AutoStart.Explain(),
                autoOn, v =>
                {
                    if (_loading || _autoStartBusy) return;
                    _autoStartBusy = true;
                    _autoStartPending = v;
                    string err;
                    bool ok = AutoStart.SetEnabled(v, out err);
                    _autoStartBusy = false;
                    _autoStartPending = null;
                    _host.RefreshAutoStartStatus();
                    AppLog.Write("SETTINGS autostart on=" + v + " ok=" + ok + " error=" + (err ?? "none"));
                    if (!string.IsNullOrEmpty(err))
                        _host.AutoStartStatusText += " ｜ " + err;
                    if (_autoStartStatus != null) _autoStartStatus.Text = _host.AutoStartStatusText;
                    // 切换没成功时把开关拨回真实状态，别让界面撒谎。
                    if (!ok && autoToggle != null)
                    {
                        _autoStartBusy = true;
                        autoToggle.IsOn = _host.AutoStartEnabled;
                        _autoStartBusy = false;
                    }
                }, out autoToggle));
            _autoStartStatus = StatusText(_host.AutoStartStatusText);
            BehaviorPanel.Children.Add(SettingsUi.Card("当前状态", _autoStartStatus));

            // “开机”组不参与恢复：它对应的是系统里的自启项，不属于本页可回退的参数。
            BehaviorPanel.Children.Add(SettingsUi.PageReset("恢复本页默认值", () =>
                ResetWithConfirm("恢复“行为”页默认值", "本页显示、贴合、兼容性、性能与稳定参数都会回到默认值；开机自启保持不变。", () =>
                {
                    Config d = new Config();
                    c.VisibilityPolicy = d.VisibilityPolicy;
                    c.IdleFadeSeconds = d.IdleFadeSeconds;
                    c.DockMode = d.DockMode;
                    c.AutoDock = d.AutoDock;
                    c.TabletRegistry = d.TabletRegistry;
                    c.StartMenuGuard = d.StartMenuGuard;
                    c.EnableMousePointer = d.EnableMousePointer;
                    c.AllowElevation = d.AllowElevation;
                    c.PowerSaverAuto = d.PowerSaverAuto;
                    c.EcoQosMode = d.EcoQosMode;
                    c.EcoApplyIdlePriority = d.EcoApplyIdlePriority;
                    c.EcoApplyThrottle = d.EcoApplyThrottle;
                    c.EcoUiTimeCritical = d.EcoUiTimeCritical;
                    c.EcoHoldMs = d.EcoHoldMs;
                    c.WatchdogEnabled = d.WatchdogEnabled;
                    c.WatchdogTimeoutMs = d.WatchdogTimeoutMs;
                })));
        }

        private static TextBlock StatusText(string text)
        {
            return new TextBlock
            {
                Text = text ?? "",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.85
            };
        }

        /// <summary>安装期 CA 输出的用户可读摘要：不存在/为空都直接说明，避免只显示“注册失败”。</summary>
        private static string DescribeCaOut(string ca)
        {
            if (ca == null) return "没有 ca-register.out（安装期 CA 没有执行）";
            if (ca.Length == 0) return "ca-register.out 是空的（安装期 CA 没有写入任何内容）";
            return "\n" + ca;
        }
    }
}
