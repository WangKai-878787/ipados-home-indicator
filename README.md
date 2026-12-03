<img src="assets/icon/app-icon-1024.png" width="96" align="right" alt="Surface 小白条图标">

# Surface(TM) 小白条

给 Windows 10 / 11 加一条 iPadOS 风格的底部小白条：贴着任务栏上缘常驻，用手指上滑最小化、上滑悬停看任务视图、左右横滑切换窗口、长按截屏。外观、手势阈值和动作绑定都可以在设置面板里改。

当前版本：**0.0.23 Beta 23**（x64）

> 这是面向 Surface 等触屏设备的手势增强工具，与 Microsoft、Apple 均无关联。

## 功能

| 能力 | 说明 |
|---|---|
| 常驻白条 | 无边框、置顶、不进任务栏、不抢焦点，贴合任务栏上缘 |
| 手势操作 | 上滑、上滑悬停、左右横滑、长按、轻点、双击，全部可绑定动作 |
| 动作目录 | 最小化、任务视图（Win+Tab）、回到桌面（Win+D）、Alt+Tab 前后切换、打开设置、四种截屏、任意自定义组合键 |
| 自动反色 | 采样条带下方像素亮度，浅色背景自动变深、深色背景保持白色 |
| 任务栏跟随 | 实时读取任务栏矩形，任务栏高度、自动隐藏、DPI 变化都能跟随 |
| 平板/桌面 | 可读取系统平板模式，按对应任务栏高度定位 |
| 全屏应用 | 可选不变、变淡或隐藏，退出全屏自动恢复 |
| 多显示器 | 按 `DisplayArea` 为每块屏幕创建条带，各自使用对应 DPI |
| 假死自愈 | UI 线程心跳超时后由独立线程重启进程，5 分钟内最多重启 3 次 |
| 省电策略 | 可选跟随系统省电模式，只降档非交互动画，拖动与手势始终满帧 |
| 托盘与设置 | 托盘单击打开设置；支持自定义托盘图标 |
| 管理员窗口 | 可选启用提权助手，对以管理员身份运行的前台窗口执行最小化等动作 |
| 安装部署 | 提供 per-machine MSI：Program Files 安装、开机自启、开始菜单快捷方式、可卸载 |

## 默认手势

| 手势 | 默认动作 |
|---|---|
| 上滑 | 最小化当前窗口 |
| 上滑后原地悬停 300 ms | 任务视图（Win+Tab） |
| 左滑 / 右滑 | 上一个 / 下一个窗口（Alt+Shift+Tab / Alt+Tab） |
| 长按 | 截屏（Win+Shift+S） |
| 轻点 / 双击 | 无动作（可自行绑定） |

打开设置面板有三种方式：

- 按 `Ctrl+Alt+H`
- 在白条上向下快速滑一下
- 2.4 秒内连点白条 5 次

## 系统要求

- Windows 10 1809（build 17763）及以上，或 Windows 11，x64
- 触屏设备体验最佳；鼠标也可以操作（可在设置里关闭）
- 安装包已自带 .NET 与 Windows App SDK 运行时，目标机器无需预装

## 构建

需要 .NET 9 SDK。Windows App SDK 与 BuildTools 通过 NuGet 还原，不需要安装 Windows SDK 工作负载。

```powershell
git clone https://github.com/WangKai-878787/ipados-home-indicator.git
cd ipados-home-indicator
.\build.ps1
```

产物：

- `dist\HomeIndicatorWinUI\`：可直接运行的 self-contained 目录
- `dist\WinUITest\`：自测工具

只构建主程序：

```powershell
dotnet build HomeIndicatorWinUI\HomeIndicatorWinUI.csproj -c Release -r win-x64
```

### 生成 MSI

```powershell
dotnet tool install wix --version 5.0.2 --tool-path installer\tools
powershell -ExecutionPolicy Bypass -File installer\build-msi.ps1
```

> MSI 安装到 `Program Files` 并注册开机自启，安装与卸载需要管理员权限。

## 运行与安装

免安装运行：

```powershell
.\dist\HomeIndicatorWinUI\HomeIndicatorWinUI.exe
```

或直接安装 Release 中提供的 MSI。安装后程序随登录自启，托盘图标单击打开设置；退出程序在托盘菜单里。

## 配置与日志

- 配置文件：`%LOCALAPPDATA%\SurfaceHomeIndicator\config.ini`（免安装运行时为程序目录下的 `config.ini`）
- 出厂默认：`HomeIndicatorWinUI\config.default.ini`
- 日志目录：`%ProgramData%\SurfaceXiaoBaiTiao\logs`
- 诊断工具：安装目录 `tools\Capture-Windows.cmd`，可抓取窗口清单与截屏

常用配置项：

```ini
[bindings]
long_press=screenshot:win_shift_s
swipe_up=minimize
swipe_up_hover=taskview
swipe_left=alt_tab_prev
swipe_right=alt_tab_next

[visual]
visibility_policy=always   ; always | touch | idle_fade
adaptive=true

[fullscreen]
mode=hide                  ; normal | dim | hide
```

完整参数与说明见 [config.default.ini](HomeIndicatorWinUI/config.default.ini)。

## 项目结构

```
ipados-home-indicator/
├─ HomeIndicatorWinUI/      WinUI 3 主程序
├─ tests/WinUITest/         自测工具（几何、命中、注入、JSON 报告）
├─ installer/               MSI 构建脚本与提权任务模板
├─ tools/                   窗口抓取诊断脚本
├─ assets/icon/             程序图标
├─ build.ps1                一键构建
├─ CHANGELOG.md             版本记录
├─ POWER_DESIGN.md          省电 / 效率模式设计
└─ REPORT.md                交付与验证报告
```

## 已知限制

- **真实触摸尚未在真机上验证**：开发机没有触摸数字化仪，Windows 会拒绝 `InjectTouchInput`，仓库中的手势结果均来自鼠标模拟。上滑悬停、慢速滑动、手掌误触需要在 Surface 等触屏设备上确认。
- 独占全屏、UAC 安全桌面、锁屏和 DRM 保护内容会盖住白条。
- 其他置顶窗口（如任务栏悬停缩略图）可能短暂压住条带。
- 触摸键盘弹起时可能遮挡条带，暂未做自动上移。
- 自带运行时导致磁盘占用与冷启动开销高于原生 Win32 程序。
- 安装包未做代码签名，首次运行可能出现 SmartScreen 提示。

## 更新日志

见 [CHANGELOG.md](CHANGELOG.md)。

## 许可

本项目暂未附带开源许可证，默认保留所有权利。如需在其它项目中使用，请先联系仓库作者。
