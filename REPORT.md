# Surface(TM) 小白条 交付报告

## 一、结论先行

| 项目 | 状态 | 说明 |
|---|---|---|
| 可运行窗口层（无边框/置顶/不进任务栏/不抢焦点） | **已跑通** | WinUI3 `OverlappedPresenter` + 补 `WS_EX_*` 样式，实测 `exstyle=0x08000188` |
| 条带内接收指针、条带外完全穿透 | **已跑通** | 整窗即 36 dip 窄条；条带内命中本窗口，条带外命中其它窗口且真实点击有效 |
| 逐像素透明（只看到白色短条） | **已跑通** | 自定义 `SystemBackdrop`(alpha=0) + DWM；截图里条带区域能看到下层应用内容 |
| 上滑 → 最小化 | **鼠标已验** | 日志 `swipe_up` + `action=minimize`，目标窗口 `IsIconic=True` |
| 上滑后悬停 300 ms → 任务视图 | **鼠标已验** | 独立复测时前台窗口变为 `XamlExplorerHostIslandWindow`「任务视图」 |
| 左右横滑 → Alt+Tab 上一个/下一个 | **鼠标已验** | 日志 `alt_tab_next` / `alt_tab_prev`，前台窗口随之切换 |
| 触摸（真实手指） | **待真机** | 本机无触摸数字化仪，`InjectTouchInput` 恒返回 87，无法在本环境验证 |
| 多显示器 | **未验** | 本机只有 1 台显示器（单屏 2400×1600），代码按 `DisplayArea` 逐屏创建 |
| 175% 缩放定位 | **已验** | 条带 `rect=0,1453,2400,1517`（2400×64 px，36 dip×1.75） |
| 设置面板（开关/灵敏度/动作映射） | **已跑通** | 托盘单击打开，截图确认控件正常渲染；保存后立即应用 |
| 全屏应用退化 | **部分已验** | 无边框全屏（Edge F11）：检测成功并进入 `dim`，白条仍浮在其上 |

一句话：**三条手势在鼠标模拟下全部真实触发系统动作；触摸只存在于代码路径，必须在 Surface 真机上验证。**

## 二、工程与构建

```
C:\Users\Admin\Desktop\ipados-home-indicator\
├─ HomeIndicatorWinUI\        ← WinUI3 主程序（Windows App SDK，unpackaged，self-contained）
├─ tests\WinUITest\           ← 自测工具（DPI 感知，鼠标/触摸注入、命中、几何、托盘、JSON 报告）
├─ build.ps1                  ← 一键构建（Release + 复制到 dist）
├─ dist\HomeIndicatorWinUI\   ← 最终可运行输出（含自带运行时，整目录复制即可）
├─ dist\WinUITest\            ← 自测工具输出
└─ src\                       ← 旧 Win32 原型（已被本方案取代，仅作对照保留）
```

构建：

```powershell
cd C:\Users\Admin\Desktop\ipados-home-indicator
.\build.ps1
# 或单项目：dotnet build HomeIndicatorWinUI\HomeIndicatorWinUI.csproj -c Release -r win-x64
```

运行：

```powershell
C:\Users\Admin\Desktop\ipados-home-indicator\dist\HomeIndicatorWinUI\HomeIndicatorWinUI.exe
```

- 依赖：仅 NuGet 的 `Microsoft.WindowsAppSDK 1.8.260921001` + `Microsoft.Windows.SDK.BuildTools`，无需 Windows SDK 工作负载，无需管理员权限。
- 输出体积约 138 MB（`WindowsAppSDKSelfContained=true`，自带运行时；若改为框架依赖可降到几 MB，但需目标机安装 Windows App SDK Runtime）。
- 配置与日志：`dist\HomeIndicatorWinUI\config.ini`、`dist\HomeIndicatorWinUI\logs\indicator.log`。

自测：

```powershell
dist\WinUITest\WinUITest.exe "dist\HomeIndicatorWinUI\logs\indicator.log"
# 另支持 diag / hover / touch / clickat x y / rect "标题" 子模式
```

## 三、实现要点（WinUI3 路线的关键取舍）

1. **窗口**：`OverlappedPresenter.Create()` + `SetBorderAndTitleBar(false,false)` + `IsAlwaysOnTop=true`。
   WinUI3 层**不能**直接表达“不激活 / 不进任务栏”，窗口创建后用 `GetWindowLongPtr/SetWindowLongPtr` 补了两位：

   | 位 | 值 | 作用 |
   |---|---|---|
   | `WS_EX_NOACTIVATE` | `0x08000000` | 点击/触摸不抢焦点 |
   | `WS_EX_TOOLWINDOW` | `0x00000080` | 不进任务栏、不出现在 Alt+Tab |
   | `WS_EX_TOPMOST` | `0x00000008` | 置顶（另配合 `SetWindowPos(HWND_TOPMOST)` 落到最上层） |

   实测最终 `exstyle=0x08000188`，且**没有** `WS_EX_TRANSPARENT`（0x20）。
   显示用 `ShowWindow(SW_SHOWNOACTIVATE)`，从创建到显示前台窗口始终是原窗口（日志 `foreground=...Agent`）。

2. **热区限定**：选择「整窗就是窄条」（36 dip ≈ 63 px），没有用 `SetWindowRgn`。
   取舍：整窗窄条更简单、条带外天然零拦截、XAML 渲染与命中区域天然一致；代价是不能在一个大窗口里只留一条热区，也无法做 L 形/多段热区。真要更宽的“隐形热区”，需要在 HWND 上 `SetWindowRgn`，但那会把 XAML 内容裁剪得不完整，本原型不采用。

3. **透明**：自定义 `SystemBackdrop`，在专用 `DispatcherQueueController` 线程上创建 alpha=0 的 `CompositionBrush`，并配合 `DwmExtendFrameIntoClientArea`（MARGINS 全 0）+ `DwmEnableBlurBehindWindow`（空区域）。XAML 里 `<Grid Background="Transparent">`，只有 `Border` 白条可见。

4. **输入**：全部用 WinUI3 指针事件 —— `PointerPressed/Moved/Released`（`PointerDeviceType.Touch` 与 `Mouse` 都走同一套状态机，鼠标是否参与由 `enable_mouse_pointer` 控制）、`PointerEntered/Exited`。
   拖动时白条用 `ScaleTransform` + `Composition` 透明度做缩放/变暗反馈。

5. **动作**：`SendInput`（Win+Tab / Alt+Tab）、`ShowWindow(SW_MINIMIZE)`、`SendInput` 的 Win+D。没有 UI Automation 遍历窗口，没有 DLL 注入，没有键盘钩子，没有写注册表。

6. **全屏策略**：500 ms 轮询前台窗口是否等于某个 `DisplayArea.OuterBounds`，命中则按 `dim/hide/normal` 调整白条透明度。

## 四、逐项自测实际结果（来自 `WinUITest.exe` 与日志）

环境：2400×1600，单显示器，DPI=168（175%），`SM_DIGITIZER=0xC5`（无触摸位）。

| # | 自测项 | 结果 | 实际证据 |
|---|---|---|---|
| 1 | 冷启动常驻 / 不抢焦点 | PASS | 启动日志 `foreground=hwnd=0x50B08 class="Chrome_WidgetWin_1" title="Agent"`；测试时前台仍为 Agent，`前台是否指示条=False` |
| 2 | 窗口样式 | PASS | `exstyle=0x08000188`，NOACTIVATE/TOOLWINDOW/TOPMOST 全 True，`TRANSPARENT=False` |
| 3 | 几何 / 175% 缩放 | PASS | `rect=0,1453,2400,1517 (2400x64 px)`，期望 63 px（36dip×1.75） |
| 4 | 条带内命中 | PASS | 中心 (1200,1505)、边缘 (60,1505)、白条像素 (1200,1502) 均命中 `WinUIDesktopWin32WindowClass "Home Indicator"` |
| 5 | 条带外命中 | PASS | 条带上方 (1200,1441) → Agent 窗口；任务栏 (1200,1557) → `Shell_TrayWnd` |
| 6 | 条带外真实点击 | PASS | 点记事本中心：前台由 Edge 变为 `Notepad "*a - Notepad"`；点任务栏右端：前台变为「通知中心」（说明任务栏照常响应） |
| 7 | 上滑 → 最小化 | PASS（鼠标已验） | `GESTURE fire swipe_up` → `ACTION begin minimize`；目标 `IsIconic=True` |
| 8 | 上滑悬停 → 任务视图 | PASS（鼠标已验） | 日志 `hover_detected=True action=taskview`；独立复测前台变为 `XamlExplorerHostIslandWindow`「任务视图」 |
| 9 | 右滑 → Alt+Tab Next | PASS（鼠标已验） | 日志 `action=alt_tab_next`，前台切换 |
| 10 | 左滑 → Alt+Tab Prev | PASS（鼠标已验） | 日志 `action=alt_tab_prev`，前台切到「跨屏协作」 |
| 11 | 触摸注入上滑 | **BLOCKED** | `InitializeTouchInjection(10,1)` 成功；`InjectTouchInput` 返回 `err=87`（ERROR_INVALID_PARAMETER）。原因：本机无触摸数字化仪硬件，Windows 直接拒绝注入，**非代码错误**，必须真机验证 |
| 12 | 托盘 → 设置窗口 | PASS | 托盘单击打开 `Home Indicator 设置`（900×900），截图确认标题、下拉、两个滑块、轻点/双击开关、鼠标开关均正常 |
| 13 | 全屏退化 | INFO | Edge F11 无边框全屏：日志 `FULLSCREEN foreground fullscreen=True` → `state=dim`，截图显示白条变淡（像素 123 灰）仍浮在全屏页之上；退出全屏后自动恢复 |
| 14 | 多显示器 | 未验 | 本机只有 1 个 `DisplayArea` |

**透明度实测**：运行时截图采样条带区域（非白条处）得到 `38,38,38` / `23,23,23` / `39,62,50` 等**不同值**，并能看到下层应用的图标与文字（如左下角绿意图标、聊天文本）透出；白条中心为 237 灰白。若窗口背景不透明，这些区域会是同一个纯色 —— 因此可确认是逐像素透明而不是整窗黑底。

> 备注：本机是远程会话，截图里那条“白条”始终可见，但**触摸无法通过任何软件方式伪造**（没有触摸数字化仪时 Windows 拒绝 `InjectTouchInput`），所以上面所有手势结果都只是“鼠标模拟”，不等同于触摸结论。

## 五、已知限制（此方案做不到什么）

1. **触摸未验证**：本环境无触摸硬件，`InjectTouchInput` 不可用；触摸手势（尤其 300 ms 悬停、慢速滑动、手掌误触）必须在 Surface 真机上确认。
2. **独占全屏 / 受保护界面盖不住**：topmost 只能压住普通窗口和无边框全屏；独占全屏（部分游戏）、UAC 安全桌面、锁屏、DRM 保护内容仍然在上层。
3. **其他 topmost 窗口会盖住条带**：最典型是鼠标掠过任务栏按钮时弹出的缩略图预览（explorer 的 topmost 无激活小窗），以及触摸键盘弹起时。实测出现过预览窗短暂压住条带中央导致合成点击落空；自测工具用 `SetWindowPos(HWND_TOPMOST)` 把条带重新提上来规避。正式产品需要周期性 topmost 重提或换用 UIAccess（需签名，超出红线）。
4. **没有 `SetWindowRgn` 热区**：无法在“大透明窗口里只留一条热区”，也无法做多段/异形热区；本方案用“整窗窄条”规避。
5. **无边框窗口的隐形缩放边框**：`SetBorderAndTitleBar(false,false)` 后仍保留约 14 px（175% DPI）不可见缩放边框，条带内按下会落到 `HTTOP/HTBOTTOM` 变成拖拽缩放，导致收不到 Pointer 且窗口被改尺寸。已用 `IsResizable/IsMaximizable/IsMinimizable=false` 修复，代价是窗口本身不可缩放/最大化。
6. **条带只有 36 dip 高**：手指命中容错比 iOS 小；且条带在任务栏上缘时，手指容易先碰到任务栏。
7. **启动开销大**：self-contained WinUI3 首次冷启动明显慢于 Win32（需初始化 Windows App SDK/Composition），内存占用也更高（约 138 MB 磁盘、运行时常驻数十 MB）。
8. **无托盘图标持久化**：进程退出/崩溃后托盘图标可能残留，需手动清理（本原型退出走托盘菜单“退出程序”）。

## 六、WinUI3 相比 Win32 被削弱的能力，以及为什么仍然选 WinUI3

被削弱的部分：

- **热区裁剪**：Win32 可以直接 `SetWindowRgn`，WinUI3 没有等价 API，只能“整窗窄条”或对 HWND 手动设 Region（会裁掉 XAML 内容）。
- **窗口样式表达**：`OverlappedPresenter` 只覆盖“无边框/置顶/可缩放”等有限属性，`WS_EX_NOACTIVATE / TOOLWINDOW` 必须事后 `SetWindowLongPtr` 打补丁，属于“WinUI3 管一半、Win32 补另一半”。
- **透明**：WinUI3 没有直接“每像素 alpha”的窗口，需要自定义 `SystemBackdrop` + 专用线程创建 Composition 画刷 + DWM 调用，比 Win32 的 `WS_EX_LAYERED + UpdateLayeredWindow` 复杂且更依赖合成器。
- **无边框副作用**：仍带隐形缩放边框，需额外关闭 resize；Win32 用 `WS_POPUP` 就没有这个问题。
- **启动与体积**：Win32 单 exe 几十 KB；WinUI3 自带运行时约 138 MB，冷启动更慢。
- **触摸精度**：两者都拿 Pointer 消息，但 WinUI3 的事件管线多一层 XAML 命中测试，边缘/微小滑动的手感需要真机调阈值。

为什么仍选 WinUI3：

- 视觉与动效可以直接用 XAML（`Border`+`CornerRadius`+`Storyboard/Composition`），与 iOS 风格的白条、缩放/变暗反馈实现成本低；
- 设置面板是原生 XAML 控件（下拉、滑块、开关），不必手写 GDI 控件布局；
- DPI 感知、多显示器 `DisplayArea`、Composition 动画都是框架自带能力，代码量与可维护性优于 Win32 自绘；
- 用户明确要求 WinUI3 外壳，且本机零安装即可构建（NuGet 自带 BuildTools + Windows App SDK）。

## 七、真机上必须亲手验证的 2–3 件事

1. **真实触摸**：手指按下后日志出现 `POINTER pressed type=TOUCH`；上滑 22 dip 触发、上滑后静止 ≥300 ms 触发任务视图、左右横滑触发 Alt+Tab；同时观察手指边缘误触/手掌误触。
2. **缩放与多屏**：在 175%（当前已验）与 100%/200% 下条带高度与位置；外接第二块屏后两块屏是否都出现条带、各自 DPI 是否正确。
3. **全屏与触摸键盘**：独占全屏游戏是否仍盖住条带（预期盖住）；触摸键盘弹出时条带是否被键盘遮挡（预期被遮挡），以及是否需要自动上移/隐藏。

## 八、窗口范围 = 条范围

### 8.1 数值（本机 2400×1600，DPI 168 = 175%）

| 对象 | left | top | right | bottom | 宽×高(px) | 宽×高(dip) |
|---|---|---|---|---|---|---|
| 外层窗口 `GetWindowRect` | 1074 | 1456 | 1326 | 1476 | 252×20 | 144×11.4 |
| **客户区 `GetClientRect`** | 1077 | 1459 | 1323 | 1473 | **246×14** | **140.6×8.0** |
| 可见条（像素实测） | 1077 | 1459 | 1322 | 1472 | 246×14 | 140.6×8.0 |

- **可见条 == 客户区**，差值 0 px；`PillHost` 已改为 `Stretch` 铺满客户区，不再吃 `Width/Height` 的取整误差。
- 外层窗口比条大 6×6 px，这 6 px **不是**命中区，而是 WinUI/OverlappedPresenter 自带的 3px/边非客户区（`ncrInset=6x6` 实测）。这一圈已用 `SetWindowRgn` 裁剪掉：既不绘制、也不接收点击。
- 因此**没有**“看不见却能点”的区域：命中测试也受该 Region 限制。

### 8.2 删掉的放大命中带

- `Config.HotBandDip`（字段/解析/夹取/save 模板）整体删除，`config.ini` 的 `hot_band_dip` 删除。
- 几何计算里不再有 `bandPx`/`hitInflate`，日志固定打印 `hitExpandPx=0 winEqBar=true`。
- 早期“条带 36 dip 高、白条 8 dip”的做法正是“点在条外也触发”的来源，现已不存在。

### 8.3 四条 2 px 外点击（实测）

窗口 rect `1074,1456,1326,1476`；条 `1077,1459..1472`。

| 点位 | 坐标 | 命中窗口 | 我们的日志 |
|---|---|---|---|
| 条上方 2px | 1200,1454 | `Chrome_WidgetWin_1`「Agent」 | 无 POINTER，无位移 |
| 条下方 2px | 1200,1478 | `Chrome_WidgetWin_1`「Agent」 | 无 POINTER，无位移 |
| 条左侧 2px | 1072,1466 | `Chrome_WidgetWin_1`「Agent」 | 无 POINTER，无位移 |
| 条右侧 2px | 1328,1466 | `Chrome_WidgetWin_1`「Agent」 | 无 POINTER，无位移 |

点击前后窗口 rect 逐值一致：`1074,1456,1326,1476` → `1074,1456,1326,1476`。

### 8.4 缩放数据

本机只有一块 2400×1600@175% 的屏，**125%/150%/200% 无法物理实测**（改缩放会踢掉当前会话）。按同一公式推演（`px = round(dip × dpi/96)`，高度取偶、宽度补齐与屏宽同奇偶，客户区再补 6px）：

| 缩放 | DPI | 条 宽×高(px) | 客户区 | 外层窗口 | 差值 |
|---|---|---|---|---|---|
| 125% | 120 | 175×10 | 175×10 | 181×16 | 0 |
| 150% | 144 | 210×12 | 210×12 | 216×18 | 0 |
| **175%（实测）** | 168 | **246×14** | **246×14** | 252×20 | **0** |
| 200% | 192 | 280×16 | 280×16 | 286×22 | 0 |

结论：客户区与条在任何缩放下都同尺寸（0 差值），只剩恒定的 6px 非客户区被 Region 裁掉。

### 8.5 代价

可触摸面缩小为“条高 × 条长”（175% 下 246×14 px）。**没有**用扩大窗口去补偿；如需补偿，按用户要求只能做“按在条上即捕获”的软件容差，本版未启用。

## 九、与任务栏的贴合

### 9.1 修前现状（量化）

| 项 | 修前 | 修后 |
|---|---|---|
| `Shell_TrayWnd` | `0,1474,2400,1600`（2400×126） | 同左 |
| 条窗口 | `0,1400,2400,1464`（2400×64 的整条带窗口） | `1074,1456,1326,1476`（客户区 246×14） |
| 可见条底边 | 1464 附近（条带窗口底边） | **1472** |
| 与任务栏上沿间隙 | 约 **10 px**（= `dock_gap_dip=6` × 1.75 取整） | **1 px** |

修前的空隙来源很明确：`config.ini` 里 `dock_gap_dip=6`，几何里 `gapPx = DipToPx(6)` → 10 px，这是之前“防开始菜单抢手势”留下的空间隔离。

### 9.2 计算方法

```
bottom = taskbar.top                    // 水平任务栏且贴屏幕底
gapPx  = DipToPx(dock_gap_dip)          // 默认 0
gapPx  = max(gapPx, 1)                  // 强制至少 1px，避免压住任务栏上沿描边
barBottom = bottom - gapPx              // = 1474 - 1 = 1473（不含）
barTop    = barBottom - barHeightPx     // 14px → 1459
```

- 只用 1 个物理像素做分隔，不再有 4–8 dip 的空间隔离。
- 冲突改由输入侧处理：起点必须在条命中区内（Region 已限定）、方向锁定 30–50 ms、动作后 500 ms 检查开始菜单并 `Esc` 抑制（日志 `CONFLICT ...`）。

### 9.3 三种场景实测

| 场景 | 任务栏 rect / 高度 | 条底边 | 间隙 | 说明 |
|---|---|---|---|---|
| 标准（本机当前形态） | `0,1474,2400,1600` / 126px = 72 dip | 1472 | **1 px** | 每次 `PollDockAndTablet` 读 rect 重算 |
| 平板优化精简任务栏 | 未能在本机进入该形态 | — | — | 同一公式，仅 `bottom` 变化，因此间隙恒为 1px（逻辑成立，**未实测**） |
| 任务栏不在底部 | 左右/上：走 `nonbottom-taskbar-fallback`，贴工作区底边 | — | 1 px | 不跑出屏幕，但不贴任务栏（如实说明：退化） |
| 任务栏自动隐藏 | `IsWindowVisible=False` → `screen-bottom` | — | 1 px | 条落屏幕底边，任务栏弹出时按 rect 重算让位 |

### 9.4 截图与坐标

- [gap_ruler.png](artifacts/gap_ruler.png)：1 格 = 1 px 的标尺图，红线 = 条最后一行 1472，黄线 = 空隙行 1473，绿线 = 任务栏上沿 1474。
- [final_desktop.png](artifacts/final_desktop.png)：正常视角，条紧贴任务栏。
- 像素坐标：**任务栏 top = 1474，条 bottom = 1472**（含），中间仅 1473 一行空 → 间隙 **1 px（0.57 dip）**。

### 9.5 任务栏点击不被吃

- 条的下边界就是 1472，任务栏从 1474 开始，中间 1473 属于 Region 之外。
- 实测：从任务栏图标区域（1200,1478 / 1513）点击与上滑，命中窗口均为下层（`Chrome_WidgetWin_1` / `Chrome_RenderWidgetHostHWND`），我们**没有**任何 POINTER 日志。
- 上滑手势只在条内起手时触发（`GESTURE fire action=minimize reason=swipe_up`）。

## 十、按下不位移 / 连点不塌缩

### 10.1 按下 rect 对比（左/中/右各一次）

```
PRESS rect_before=1074,1456,1326,1476 pos_before=1074,1456 dpi=168
PRESS rect_after =1074,1456,1326,1476 pos_after =1074,1456 dpi=168 delta=0,0,0,0   (左端)
PRESS ... delta=0,0,0,0                                                            (中段)
PRESS ... delta=0,0,0,0                                                            (右端)
WIN rect_after=1074,1456,1326,1476
```

`PointerPressed` 只做：捕获指针、记起点、记 rect；不改尺寸、不改锚点、不做居中。

### 10.2 连点 50 次

```
WIN before=1074,1456,1326,1476 (252x20) ex=0x08000188
click#10 rect=1074,1456,1326,1476 (252x20)
click#20 rect=1074,1456,1326,1476 (252x20)
click#30 rect=1074,1456,1326,1476 (252x20)
click#40 rect=1074,1456,1326,1476 (252x20)
click#50 rect=1074,1456,1326,1476 (252x20)
WIN after =1074,1456,1326,1476 (252x20)
```

- **本版未复现“宽度塌成小方块”**（50 次连点 width 恒为 252）。
- 复现脚本的中间态 `ex=0x080001A8` 是采样恰好落在穿透窗口内（`WS_EX_TRANSPARENT=0x20` 临时置位），不是残留。
- 穿透是原子的：日志 `TAPTHROUGH begin` × 50 / `TAPTHROUGH restored ... same=True transparent=False` × 50，严格配对，恢复时显式校验矩形逐值相同。
- 历史截图里的“小方块/偏左”实为 **DPI 虚拟化假象或旧实例残留**：PowerShell（DPI-unaware）看到的是 `615,834,756,842`（141×8），换算 1.75 后正是 `1077,1459,1323,1473`（246×14），只有 1 个窗口。真正的原因更可能是**修前那圈 3px 非客户区把条向内压成 8px 高**，看起来像“塌了”。

### 10.3 兜底（本版新增）

- `_tapThroughBusy` 状态下丢弃新点按，不叠加（原子穿透）。
- 恢复时不做 Hide/Show，只清 `WS_EX_TRANSPARENT`，视觉上无位移（像素差见第十一节）。
- **尺寸唯一来源**：只有 `ApplyGeometry` 会写 `MoveAndResize`（DPI + `bar_width_dip/bar_height_dip`）。点击/悬停/穿透路径没有任何 width/height 写入。
- **`WARN_RESIZE_RECOVERED` 兜底**：`ValidateBarFrame()` 在几何应用后与穿透恢复后各校验一次，若宽度 < 4 倍高度则用缓存的上一次正常 rect 立即写回并记录。代码位置：`IndicatorWindow.xaml.cs` 的 `ValidateBarFrame`，调用点在 `SetWindowRgn` 之后与 `TAPTHROUGH restored` 之后。本版 50 次连点（间隔 55 ms）实测 rect 恒为 `1074,1456,1326,1476 (252x20)`，日志无任何 `WARN_RESIZE_RECOVERED`。

## 十一、鼠标悬停无响应

移除的触发点：

1. `PointerEntered`（Mouse）：**整体 early-return**，不打日志、不写状态、不动画。
2. `PointerExited`（Mouse）：同上。
3. `PointerMoved`（Mouse，未按下）：`_engine.IsActive == false` 时立即返回，不记 hover、不刷新计时、不预取。
4. `GestureEngine.OnDown` 里的 `SetVisual(Pressed)`：删除，按下瞬间不再变亮/加粗。

保留的反馈：仅在**进入手势模式之后**（位移超过 `swipe_start_dip` 或横滑阈值）才 `SetVisual(Vertical/Horizontal)`；快速点按走穿透，不产生任何视觉反馈。

像素比对（条区域 246×14 与周边 400×80 两块）：

| 场景 | 条区域差异 | 周边差异 |
|---|---|---|
| 鼠标常速越过第 1 次 | **0** | **0** |
| 越过第 2 次 | **0** | **0** |
| 越过第 3 次 | **0** | **0** |
| 条上停留 5 秒 | **0** | **0** |

鼠标进出**不改变** rect（`1074,1456,1326,1476` 恒定）与 `WS_EX_*`（基线 `0x08000188`）。

## 十二、边缘描边与圆角抑制

| 项 | 做法 | 是否生效 | 证据 |
|---|---|---|---|
| DWM 描边 | `DWMWA_BORDER_COLOR(34) = DWMWA_COLOR_NONE(0xFFFFFFFE)` | 生效，`hr=0` | 日志 `DWMWA border_none hr=0` |
| 圆角 | `DWMWA_WINDOW_CORNER_PREFERENCE(33) = DWMWA_WCP_DONOTROUND(1)` | 生效，`hr=0` | 日志 `corner_noround hr=0` |
| `WS_THICKFRAME` / `WS_CAPTION` | `SetWindowLongPtr` 去掉 + `SWP_FRAMECHANGED` | 已去掉 | `FRAME style 0x04480000 → 0x04080000` |
| DWM 阴影 / 模糊 | 未使用 `CS_DROPSHADOW`；`DwmEnableBlurBehindWindow` 空区域 | 无投影 | 截图中条外直接是下层像素 |
| SystemBackdrop 边缘晕染 | 自定义 alpha=0 backdrop，不用 Mica/Acrylic | 无晕染（但见下） | — |
| 像素对齐 | 物理像素取整（高度取偶、宽度与屏宽同奇偶） | 生效 | 客户区恒等于条 |
| **非客户区 3px 白边** | 修前**未**处理，是真正的“框” | 已修 | 见下 |
| **组合验证** | 白/黑/桌面三背景 | 通过 | [ring_before.png](artifacts/ring_before.png) / [ring_after.png](artifacts/ring_after.png) |

**关键根因（这一轮才查实）**：WinUI3 的 `OverlappedPresenter` 即使去掉 `WS_CAPTION/WS_THICKFRAME`，仍保留 **3px/边的非客户区**（`GetWindowRect - GetClientRect = 6×6`）。这一圈被系统用**不透明白色**绘制，于是：

1. 条四周出现一圈白边（用户看到的“框”）；
2. 条被这圈挤进 240×8 的客户区，看起来“变矮 / 变短 / 像小方块”。

修法（两步，缺一不可）：

- **补偿**：窗口尺寸 = 条尺寸 + `ncrInset`，位置反向偏移 `inset/2`，使**客户区恰好等于条**（`1077,1459,1323,1473`）。
- **裁剪**：`CreateRectRgn(rx,ry, rx+条宽, ry+条高)` + `SetWindowRgn(HWND, rgn, TRUE)`，把这圈非客户区既不画也不命中。`DwmExtendFrameIntoClientArea(-1)` 单独用**无效**（实测白边依旧），必须配合 Region。

修前 / 修后像素（x=1200 列）：

```
修前  1456-1458 = 255,255,255 (白边)   1459-1472 = 条   1473-1475 = 255,216,128 (白边)
修后  1456-1458 = 23 (桌面)            1459-1472 = 条   1473 = 23 (1px 间隙)   1474 = 56 (任务栏边)
```

圆角残影：`DONOTROUND` 生效后条两端是自绘 `CornerRadius = 条高/2` 的弧，没有系统遮罩弧。

## 十三、自适应配色与手感调整

### 13.1 采样方式（实际用了什么）

- **GDI 屏幕采样**：`GetDC(NULL)` + `CreateDIBSection` + `BitBlt(SRCCOPY)`，读**条带正上方等宽 21px 高的一条区域**（在窗口之外，绝不含自身像素，避免正反馈），按 `0.114B + 0.587G + 0.299R` 求平均。
- 不是 Desktop Duplication / `Windows.Graphics.Capture`（代价高、要 GPU 帧），也没有退化成“猜前台主题”。
- **局限（如实写）**：采的是“条正上方”而不是“条正下方”——因为窗口已等于条，下方被自己占住；若条紧贴任务栏，上方像素可能属于任务栏上方的网页/壁纸，**当视频、游戏、半透明浮层从条后面经过时会判错**；半透明窗口区域读到的是合成后的颜色，不是“真实内容色”。

### 13.2 参数与实测

| 参数 | 值 |
|---|---|
| 采样周期 | 250 ms |
| 采样区 | `1074,1435,252,21`（条上方） |
| 滞回阈值 | `lum ≤ 115` → 白条；`lum ≥ 165` → 深条；中间保持 |
| 深色 | `#1C1C1E` |
| 淡变 | 160 ms（`PillLight/PillDark` 双 Border 交叉淡入） |

实测切换（同一次运行内连续两次注入）：

```
ADAPT switch lum=255.0 dark=True  hysteresis=115..165 sample=1074,1435,252,21
ADAPT switch lum=0.0   dark=False hysteresis=115..165 sample=1074,1435,252,21
```

像素证据（3× 放大裁剪）：

- [adapt_white.png](artifacts/adapt_white.png)：上方白色块，条体 **(27,27,29)** 近黑。
- [adapt_black.png](artifacts/adapt_black.png)：上方黑色块，条体 **(237,237,237)** = 白条（`IdleAlpha=235/255` 叠黑底）。

半亮（`lum≈140`）落在 115–165 之间 → 不切换，即滞回生效；这解释了为什么明暗交界处不会闪。

### 13.3 CPU

空闲（采样持续运行、无输入）10 秒累计 **297 ms** ≈ **2.97% 单核** / **0.15%（20 核整机）**。采样开销主要在 250 ms 一次的全屏 BitBlt（每次只拷 252×21）。

### 13.4 手感参数（当前默认）

| 项 | 默认 | 说明 |
|---|---|---|
| 条可见高 / 命中高 | 8 dip / **8 dip（相等）** | 已按用户最高优先级取消放大命中带 |
| 上滑启动位移 | 22 dip | 可调（设置面板滑块） |
| 悬停判定 | 300 ms，容差 ±100 ms | 松手时 idle ≥ 200 ms 即认 |
| 横滑阈值 | 8 dip | 可调 |
| 起手方向锁定 | 40 ms | 方向不明确就不抢 |
| 点按穿透 | 位移 ≤ 7 dip 且时长 < 300 ms | 见第十节 |

**代价（如实写）**：命中面只有条本身，手指略偏就会落空；本版按用户要求未用窗口放大来补偿，也未启用 1px 软件容差。

## 十四、平板模式（按用户的真实定义）

- 设置项实测键：`HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\ExpandableTaskbar`（1=勾选，0=未勾选），由“读值 → 改 → 再读”确认。
- 判定规则：**设置=1 且 任务栏高度呈现精简形态**才进平板模式；设置=1 但任务栏仍是标准形态按桌面模式处理（可能接了键鼠或系统尚未切换）。
- 本机实测：`ExpandableTaskbar=0`，任务栏 `126px = 72 dip` → `mode=desktop`；日志 `TABLET probe ... geometryChanged=True mode=desktop`。
- 之前“触摸是否为主输入 / 是否有键鼠 / 姿态”等猜测信号**已被用户否定**，不再参与判定。
- 进入平板模式时：隐藏托盘图标与设置入口（长按 800 ms 可唤出），只留条；退出自动恢复。**本机未进入该形态**，故该分支仅代码路径存在，未实测。

## 十五、残留窗口清理

### 15.1 枚举（本进程全部 HWND，重启后）

用 `EnumWindows` + `GetWindowThreadProcessId` 过滤本进程（`HomeIndicatorWinUI.exe`，PID 50000）。下表是 **DPI 虚拟化后的坐标**（枚举脚本是 DPI-unaware，1.75× 下为真实值的 0.571 倍）：

| HWND | 可见 | `WS_EX` | rect（虚拟化） | 换算到物理 | 类名 | 标题 | 归属 |
|---|---|---|---|---|---|---|---|
| `0x00B10F10` | **是** | `0x08000188` | `614,832,758,843` (144×11) | `1074,1456,1326,1476` (252×20) | `WinUIDesktopWin32WindowClass` | `Home Indicator` | 小白条本身 |
| `0x020D0BE2` | 否 | `0x00000008` | `0,0,0,0` | — | `IME` | `Default IME` | 系统输入法伴生窗口 |
| `0x031C0BD8` | 否 | `0x00000008` | `0,0,0,0` | — | `MSCTFIME UI` | `MSCTFIME UI` | 系统 TSF 窗口 |

`TOTAL=3 VISIBLE=1`。后两个是系统 IME 窗口（0×0、不可见、无绘制），不是我们的 UI。

### 15.2 截图验证

1. **重启后全屏**：[leftover_after_restart.png](artifacts/leftover_after_restart.png)。桌面除任务栏与小白条外没有任何多余图形——**没有蓝线，也没有灰色方块**。
2. **打开设置面板**：[settings_open_top.png](artifacts/settings_open_top.png)（面板显示正常：上滑动作/自适应反色/自动贴合任务栏/显隐策略）。注：本环境下设置窗口默认会被前台的 Trae 窗口压住，属正常 Z 序，非缺陷；为了取证用 `SetWindowPos(HWND_TOPMOST)` 抬到最前拍了一张。
3. **关闭设置后**：[settings_closed_final2.png](artifacts/settings_closed_final2.png)，面板及其阴影完全消失；枚举中已无 `Home Indicator 设置` 窗口。
4. **跑完自测工具后**：[leftover_after_selftest.png](artifacts/leftover_after_selftest.png)。自测自己启动的记事本在 `Main` 收尾时按 HWND 发 `WM_CLOSE` 并校验，日志 `[INFO] 测试窗口清理 :: 已关闭自测启动的记事本 hwnd=0x10A00D2 仍可见=False`；结束后 `Get-Process notepad` 为空。

像素噪声基线：两次**无操作**连拍（间隔 1 s）差异 `NOISE_DIFF_1s=5739` px（0.15%，来自前台 IDE 的光标/动画）。设置关闭后的区域差异被这个背景变化主导，因此“无残影”的可靠证据是 **窗口枚举为空 + 截图目视无面板**，不是像素差 0。

### 15.3 蓝线与灰方块的归因

- 本次重启后的全屏截图与枚举均**未复现**这两个图形，因此无法直接指认对应 HWND。
- 代码侧已消除可产生它们的路径：`WinUITest` 的 `backdrop`/`patch` 两种模式创建的纯色/标尺窗口都带 `SetTimer`，到点 `DestroyWindow`；本轮自测结束后枚举没有留下任何此类窗口。
- 旧版 `src\`（Win32 原型）没有 exe 产物、也没有 `HomeIndicator` 进程在跑（`Get-Process HomeIndicator` 为空）。
- 若再次出现，排查顺序：`Get-Process HomeIndicator`（旧原型）→ 枚举本进程可见窗口（自检会打 `WARN_EXTRA_WINDOWS`）→ 检查是否有 `WinUITest patch` 遗留的全屏色块。

### 15.4 启动瞬间不再闪“方块”

排查中发现一个真实的瞬时残留：`STEP geometry done rect=… (252x64)`。原因是 WinUI 的 `AppWindow.MoveAndResize` 异步生效，`ShowWindow` 后会先以上一次运行的旧尺寸（252×64）露出约 200 ms，看起来像小灰方块/白框。实测 `SetWindowPos` 返回 `True` 但 `GetWindowRect` 立即读仍是 64——尺寸应用被 WinUI 推迟了。

改法：**先不 Show**，由 `AppHost.StartShowWatch()` 每 100 ms 检查一次，等 `GetWindowRect` 等于目标 `252×20` 再无激活显示；超时 2.5 s 则强制显示并记 `WARN_SHOW_TIMEOUT`。

```
21:39:05.793 GEOM window=1074,1456,1326,1520 (252x64) ... requested=252x20
21:39:05.807 STEP hidden until sized
21:39:05.957 POSYNC ok=True want=1074,1456,252x20 now=1074,1456,1326,1476 (252x20)
21:39:05.962 SHOW sized rect=1074,1456,1326,1476 (252x20) want=252x20
21:39:05.965 SELFCHECK visible=1 extras=0 allowed=1
```

即：**窗口第一次可见时已经是 252×20**，没有 64px 的中间态。最终截图：[final_bar_crop.png](artifacts/final_bar_crop.png)（条紧贴任务栏上缘、无描边）。

### 15.5 设计约束

- 运行态**只允许一个可见窗口**（条本身）。启动自检 `SELFCHECK visible=1 extras=0 allowed=1`；多于 1 个时记 `WARN_EXTRA_WINDOWS` 并自动 `ShowWindow(SW_HIDE)`。
- 设置面板按需创建、关闭即销毁（`Settings = null`），托盘隐藏时靠长按 800 ms 唤出。
- 自测工具只清理**自己启动**的记事本，不动用户其它程序。

## 十六、本轮回归验证（编译恢复 / 单窗口 / 穿透 / 贴高度 / 连点）

本节是上一轮被中断后的**重新核对**，全部为本版 `dist\` 产物的实测数据（16:01 构建，PID 25032）。

### 16.1 编译状态恢复

| 项目 | 结果 |
|---|---|
| `HomeIndicatorWinUI` 全量重建（`--no-incremental`，Release/win-x64） | **0 错误 0 警告**，9.6 s |
| `WinUITest` 重建 | 0 错误 0 警告 |
| 半成品编辑检查 | 未发现：`HotBandDip` 等已删常量无残留引用；`ValidateBarFrame`/`ShowWhenSized`/`ShowWatch` 均已接入调用点；`build.ps1` 产物覆盖 `dist\` 成功 |

### 16.2 桌面只剩条本身

`EnumWindows` 过滤本进程 PID：

| HWND | 可见 | rect（虚拟化） | 换算物理 | 类名 | 说明 |
|---|---|---|---|---|---|
| `0x50862` | **是** | `614,832,758,843` | `1074,1456,1326,1476` (252×20) | `WinUIDesktopWin32WindowClass` | 条本身 |
| `0x703BA` | 否 | `0,0,0,0` | — | `IME` | 系统输入法窗口 |
| （不定） | 否 | `0,0,0,0` | — | `MSCTFIME UI` | 系统 TSF 窗口 |

`TOTAL=3 VISIBLE=1`（连点/点击测试之后复测仍为 1）。全屏截图 [v2_desktop.png](artifacts/v2_desktop.png)：**没有蓝线，没有左下灰色方块**，桌面除任务栏与条外无任何图形。上一轮的启动瞬闪（旧尺寸 252×64）也由 `StartShowWatch` 消除，日志 `SHOW sized … want=252x20`。

### 16.3 条下方可直接点

- 条可见区域 = 客户区 `1077,1459,1323,1473`（246×14），窗口 `1074,1456,1326,1476`（252×20）多出的 3 px/侧是非客户区，已被 `SetWindowRgn` 裁掉，不接收输入。
- 四处 2 px 外点击（`outside2`）：

| 点击点 | 命中窗口 | 是否被条吃掉 |
|---|---|---|
| 上 `1200,1454` | `Chrome_WidgetWin_1 "Agent"` | 否 |
| 下 `1200,1478` | `Chrome_WidgetWin_1 "Agent"` | 否 |
| 左 `1072,1466` | `Chrome_WidgetWin_1 "Agent"` | 否 |
| 右 `1328,1466` | `Chrome_WidgetWin_1 "Agent"` | 否 |

- 真实目标验证：点击条正下方 64 px 的任务栏按钮 `1200,1540`（`WindowFromPoint` → `Shell_TrayWnd`），前台从 `Chrome_WidgetWin_1 "Agent"` 变为 `kMiScreenShareMainWindow "跨屏协作"` → **任务栏确实收到了点击**。
- 点击后 `WIN rect_after=1074,1456,1326,1476` 未变。
- **手势未被穿透逻辑吃掉**：`swipeup` → `GESTURE fire action=minimize reason=swipe_up pointer=MOUSE` → `ACTION minimize … targetMinimized=True` → `CONFLICT none action=minimize elapsed_ms=500`。鼠标压着条拖动仍可触发。
- 顺带取得自适应反色对比证据：白底网页上条为深色 [v2_final_bar.png](artifacts/v2_final_bar.png)，深色壁纸上条为白色 [v2_adaptive_dark_bar.png](artifacts/v2_adaptive_dark_bar.png)，切换日志 `ADAPT switch lum=59.4 dark=False hysteresis=115..165`。

### 16.4 按压不位移（本轮复测）

`press3` 左/中/右三处按下 400 ms：

| 位置 | rect_before | rect_after | delta |
|---|---|---|---|
| 左 `1108,1466` | `1074,1456,1326,1476` | 同左 | `0,0,0,0` |
| 中 `1200,1466` | 同上 | 同上 | `0,0,0,0` |
| 右 `1318,1466` | 同上 | 同上 | `0,0,0,0` |

日志同时记录 `pos_before/pos_after=1074,1456  dpi=168`，DPI 无变化。

### 16.5 贴任务栏高度（不写死）

> **本节结论已被真机推翻，见 18.3。** 这里把 `Shell_TrayWnd` 的 `GetWindowRect().Top=1474` 当成了任务栏可见上沿，实际它含 84 px 透明上边距；用户看到的是悬空约 86 px，不是 1 px。以下保留原文作为错误记录。

`GEOM` 日志（16:01:38）：

```
window=1074,1456,1326,1476 (252x20) dpi=168 dipCfg=140x8 requested=252x20
visibleBarPx=246x14 barRect=1077,1459 gapPx=1 dockBottom=1474 barBottom=1473
source=taskbar-top(tb=0,1474,2400,1600) ncrInset=6x6 rgnHr=1 hitExpandPx=0 winEqBar=true
```

- 任务栏 rect 来自 `FindWindow("Shell_TrayWnd")+GetWindowRect`：`0,1474,2400,1600`（高 126 px = 72 dip），**没有任何写死坐标**。
- 条底 1472，空 1 px（1473），任务栏顶 1474 → **间隙 1 px（0.57 dip）**，落在 0–2 px 目标内。
- 像素扫描（x=1200）：1450–1458 白 255，**1459–1472 条 47,45,45**，1473 白 255，1474 任务栏描边 230，1475+ 任务栏底 246–253。
- 跟随方式：`PollDockAndTablet` 每 **150 ms** 读一次任务栏 rect + 可见性，变化才重算（空闲开销可忽略；CPU 见 13.3）。精简任务栏/平板形态本机不可达，仅代码路径成立（见十七）。

### 16.6 连点 50 次

`clickn 50 55`（间隔 55 ms）：

```
WIN before=1074,1456,1326,1476 (252x20) ex=0x08000188
click#10 rect=1074,1456,1326,1476 (252x20) ex=0x080001A8 vis=True
click#20 rect=1074,1456,1326,1476 (252x20) ex=0x080001A8 vis=True
click#30 rect=1074,1456,1326,1476 (252x20) ex=0x080001A8 vis=True
click#40 rect=1074,1456,1326,1476 (252x20) ex=0x080001A8 vis=True
click#50 rect=1074,1456,1326,1476 (252x20) ex=0x080001A8 vis=True
WIN after =1074,1456,1326,1476 (252x20)
```

- 宽度全程 252，**没有塌成小方块**；连点前后 rect 逐值一致。
- 采样时 `ex=0x080001A8` 只是正好落在穿透的 ~180 ms 透明窗口内，50 次全部 `TAPTHROUGH restored … same=True transparent=False`（本轮 restored 计数 +50）。
- `WARN_RESIZE_RECOVERED` 未出现。
- 兜底：`ValidateBarFrame()` 在几何应用后与穿透恢复后各校验一次，宽度 < 4×高度即用缓存 rect 写回并记 WARN；连点测试未触发。

### 16.7 全局触摸拦截：两条路线的结论

**选路线 B（四边/单条透明覆盖窗，只吃可见条那一条），不选路线 A（`RegisterPointerInputTarget` + `InjectTouchInput`）。**

理由：

1. **权限**：路线 A 的全局能力依赖 `uiAccess=true`，官方安装包默认关闭；自建需代码签名证书并装进 `Program Files`。这是分发级门槛，本项目是绿色解压即用，不成立。
2. **回注风险**：A 抢占后必须逐点回注，回注失败就是“手势全丢”；本机 `InjectTouchInput` 已实测返回 **87**（见十七），A 在目标机上根本跑不起来。
3. **B 的已知代价可规避**：B 要求窗口严格等于可见区域，否则就是“挡住下面”——这正是 8/16.3 已经收紧的部分：窗口 252×20、区域裁剪到 246×14、`hitExpandPx=0`，条外全部穿透。
4. **系统边缘手势**：B 确实拿不到“从任务栏起手”的触摸，但这恰好是期望——从任务栏上滑应交给系统；我们只用“起点在条内 + 30–50 ms 方向锁定”判定归属，不抢系统的。

## 十七、仍未实测 / 已知限制

1. **触摸与笔**：`InitializeTouchInjection` 成功但 `InjectTouchInput` 返回 87（`ERROR_INVALID_PARAMETER`），本机触摸注入不可用 → 所有触摸结论标注“触摸待真机”。
2. **开始菜单冲突**：本环境 Win 键无法唤起开始菜单，`FindStartMenuWindow` 路径存在但从未观测到命中；日志只有 `CONFLICT none action=minimize elapsed_ms=500`。
3. **125%/150%/200%**：仅 175% 可实测，其余为公式推演（见 8.4）。
4. **平板优化精简任务栏**：无法在此机器进入该形态，仅公式推演。
5. **任务栏在左/右/上**：走退化路径（贴工作区底边），未逐位置实测。

## 十八、真机反馈四项修复（2026-11-06 16:20–16:40）

前置声明：用户真机实测四条与上一轮注入结论相反，本轮以真机为准。**注入（鼠标 SendInput）只作参考，不作为"已修复"的依据**；能给的证据是代码级真因 + 窗口/像素量测，真机触摸不可达的项在每小节末尾如实标注。

本轮改动后重新构建（`build.ps1`，0 错误 0 警告），`dist\` 已更新。

### 18.1 变白会变方（圆角消失）

**真机上怎么看出来的**：浅色/白色页面下，条变成方块，四角没有圆角。

**真因**：不是"圆角只对深色生效"，也不是 DWM 圆角被系统覆盖。是窗口裁剪用的是 `CreateRectRgn`（矩形）区域，WinUI 客户区在这个矩形内被整块绘制。白色条 + 白色/浅色背景时，四个角是"窗口的白色"而不是背景色，于是看起来是矩形；深色条时四个角被深色盖住，圆角反而"看起来还在"。上一轮的 `Border.CornerRadius` 只作用在 Border 自身背景上，管不住窗口区域。

**修复**：裁剪区域换成 `CreateRoundRectRgn(ox,oy,ox+cw,oy+ch,d,d)`，`d = 条高`（两端半圆），把圆角做在**窗口区域**这一层。几何变化后重建；40 ms 巡检客户区原点，漂移即重建并记 `REGION drift`。

**怎么确认的**（像素级，可复核）：
- 红色纯色底 + 白条（自适应在暗底出白条），截图 `artifacts\r5_final_red.bmp`：
  - `(1077,1543)=(255,0,0)`、`(1078,1543)=(255,0,0)`、`(1079,1544)=(255,0,0)` → 左上角在窗口外，露出背景红；
  - `(1321,1543)=(255,0,0)`、`(1322,1549)=(255,0,0)` → 右上角同样被裁掉；
  - `(1082,1545)=(255,255,255)`、`(1077,1549)=(255,255,255)` → 圆角内侧与最左中点仍是条本体。
  - 上一轮同一位置的四个角是纯白（矩形），本轮是红色（被裁掉）——这就是"变方"消失的直接证据。
- 4× 最近邻放大图：`artifacts\r5_final_red_zoom.png`、`artifacts\r5_final_plain_zoom.png`，肉眼可见两端是半圆。
- 日志：`REGION where=geometry origin=3,3 client=246x14 d=14 hr=1`（hr=1 表示区域已生效）。

**真机未确认**：手指触摸时圆角边缘的抗锯齿观感；非 175% 缩放下半圆直径。

### 18.2 连续点击仍然偏移

**为什么上一轮"50 次 rect 一致、delta=0"和真机对不上**：我量的是**窗口位移**（`GetWindowRect`），真机看到的是**内容位移**。原 `SetVisual` 在按压/竖直/水平/悬停时把 `PillScale` 设成 `1.10` / `1.10+0.45p` / `1.35×0.90` / **`1.55`**。窗口宽 252，可见条 246，任何 >1 的缩放都会把两端推出窗口裁剪区域，被切成平头，肉眼看就是"条变短/位置偏了"；手抬起又缩回，所以每次点击都"动一下"。注入为什么抓不到：`clickn` 移动到位后直接按下，没有 hover/move 序列，且 60 ms 内截图拍不到动画帧；我只看 rect，压根没量内容。

**修复**：彻底删掉缩放。`SetVisual` 只改透明度（120 ms），`PillScale`/`RenderTransform` 从 XAML 移除，`Animate` 只剩 Opacity。

顺带修掉一个真机上必然更明显的问题：**穿透的点击被自己吃掉**。WinUI3 的实际输入宿主是子窗口 `Microsoft.UI.Content.DesktopChildSiteBridge`，只给顶层窗口加 `WS_EX_TRANSPARENT` 无效 —— 修复前每次 `TAPTHROUGH click sent=True` 之后 1 ms 必出现 `POINTER pressed ignored reason=tap_through_busy`，即点击打回了自己，条下面那一下根本没传下去。现在递归给整棵窗口树加/去样式（实测 4 个窗口）。

**怎么确认的**：
- 30 次连点（间隔 60 ms）：`WIN before/after=1074,1540,1326,1560 (252x20)`，`click#10/#20/#30` 逐值一致；
- 日志：36 次 `PRESS ... origin_after=3,3`（36/36 相同）、`RELEASE ... origin=3,3 delta=0,0,0,0`、35 次 `TAPTHROUGH restored ... same=True cleared=4 origin=3,3`、`REGION drift=0`、`WARN_RESIZE_RECOVERED=0`、`busy=0`；
- 即：窗口位移 = 0，客户区原点漂移 = 0，内容缩放 = 1.00（代码层面已无缩放），穿透的点击不再回到自己。

**真机未确认**：手指按下那 100–200 ms 内的观感。触摸注入在本机 `InjectTouchInput` 返回 87，无法用触摸复现；这一条只能等真机再点一次确认。

### 18.3 离任务栏太高

**核对结果**（本机 2400×1600 @175%）：
- `Shell_TrayWnd` 窗口 rect = `0,1474,2400,1600`（126 px），但 `GetWindowRgn` 区域 box 的 top=84 → **可见上沿 = 1474+84 = 1558**，可见高度 42 px = 24 dip；
- `SPI_GETWORKAREA` = `0,0,2400,1558`，与可见上沿完全一致；
- `ABM_GETSTATE` = `0x0` → **没有自动隐藏**；`ExpandableTaskbar=1` → 平板精简/可展开任务栏，当前处在**收起形态（24 dip）**，不是标准 48 dip；
- 上一轮的错在基准：拿 `GetWindowRect().Top=1474` 当任务栏，把 84 px 透明上边距算成了任务栏。DIP 换算本身没错（168/96=1.75，8 dip→14 px）。

**两个数**：
- 用户眼里看到的高度差（旧构建）：条可见底 ≈1472，任务栏可见上沿 1558 → **约 86 px**；
- 我上一轮算出的：**1 px**；
- 差的 **85 px** = 84 px 透明上边距 + 1 px 像素取整。

**修复**：贴合基准改为**工作区底边**（Windows 自己扣掉透明边距后的可见上沿），并把任务栏 rect / 区域可见上沿 / autohide 全部写进日志便于核对。另外 `DockMode=overlay_taskbar` 现在真正生效（贴屏幕底边），此前是死配置；想完全贴底而不是"贴在任务栏上沿"，在设置面板"贴合方式"里切换即可。

**怎么确认的**：
- `GEOM ... gapPx=1 dockBottom=1558 barBottom=1557 source=workarea-bottom(workBottom=1558 tbVisibleTop=1558 tbRectTop=1474 visibleH=42 autohide=False)`；
- 像素列 x=1200：`1550–1555` 条（45,45,47），`1556–1557` 页面（245），**`1558` 起任务栏**（58,65,95）；
  → 条的实际绘制底行是 1555，肉眼间隙 **2 px（约 1.1 dip）**；比算出的 1 px 多 1 px，是 WinUI 在 175% 下的内容像素取整，不影响"贴着任务栏"的观感。
- 放大图 `artifacts\r5_final_plain_zoom.png`：上方是条，紧下方是任务栏，任务栏里还有系统自己的小白条（平板形态自带），二者现在是上下紧邻、不再隔一大截。

**真机未确认**：任务栏展开形态下的表现（展开是系统浮层，工作区底边不变，条不会跟着跳，这是有意的；但没在真机上验证展开/收起过程）。

### 18.4 设置面板没了

**真机上怎么看出来的**：上一轮把所有窗口改成默认隐藏后，托盘图标在平板模式下又被 `ApplyTabletMode` 移除（日志 `TRAY removed` + `TABLET enter ... tray=hidden`），桌面上没有任何入口。

**修复**（3 条固定入口，都写日志）：
1. **右键条**：`PointerPressed` 里判 `IsRightButtonPressed` → `OpenSettings("rightclick")`；
2. **Ctrl+Alt+H**：`RegisterHotKey(Hwnd, 0xB001, MOD_CONTROL|MOD_ALT|MOD_NOREPEAT, VK_H)` + 子类处理 `WM_HOTKEY` → `OpenSettings("hotkey")`（只在主屏那个窗口注册，日志 `HOTKEY register ... ok=True`）；
3. 托盘图标保留（桌面模式下仍可用）。
另外修了"面板打开了但在浏览器后面"：`Window.Activate()` 不拥有前台权限时只会让窗口在 Chrome 后面闪一下（Z 序实测仍在浏览器之后），改为 topmost 脉冲 + `SetForegroundWindow`。

**怎么确认的**：
- `SETTINGS open via=rightclick` → `SETTINGS opened`；
- 热键走真实 `SendInput` Ctrl+Alt+H（不是伪造 `WM_HOTKEY`）：测试工具打印 `fg=0x200A20 class="WinUIDesktopWin32WindowClass" title="Home Indicator 设置"`，日志 `SETTINGS front fg=... "Home Indicator 设置"`；
- 枚举本进程窗口：打开面板时 `TOTAL=4 VISIBLE=2`（条 + 设置面板），关闭后 `VISIBLE=1`（另两个不可见的是 0×0 的 MSCTFIME/IME）——"桌面只能有 1 个主窗口"的约束仍成立。

**真机未确认**：手指长按条是否会和右键入口重复触发（两者都调同一个 `OpenSettings`，理论上只会打开一次，但没有触摸环境下实测）。

### 18.5 本轮遗留 / 需要真机再看的

1. 触摸（手指/笔）全程不可用（`InjectTouchInput` err 87），18.1/18.2/18.4 的真机观感仍需用户复测。
2. 条的实际绘制高度比配置少 1 px（14 px 配置、13 px 落色），肉眼间隙因此是 2 px 而不是 1 px；未在非 175% 缩放下核对。
3. 平板任务栏的**展开**形态没有实测；当前策略是贴工作区底边，不追浮层。

## 十九、真机反馈：桌面模式下条不上移（2026-11-06 16:47–16:50）

### 19.1 真机上怎么看出来的

用户在真机上切到桌面模式（任务栏 24 dip → 48 dip 变高）后，条停在平板形态的位置不动，被变高的任务栏**整条压住**（据 16:40 的截图：条 1540–1560 完全落在任务栏 1516–1600 里）。

### 19.2 根因（两处叠加，缺一都不会表现为"不动"）

上一轮日志（16:40:37.806）已经把真因暴露出来：

```
DOCK taskbar rect=0,1516,2400,1600,visTop=1516,vis=True autohide=False
GEOM ... dockBottom=1558 barBottom=1557 source=workarea-bottom(workBottom=1558 tbVisibleTop=1516 ...)
```

1. **重算确实被触发了**（visTop 从 1558 变成 1516），但位置算的是 `DisplayArea.WorkArea`。
   这个值是窗口创建时的**快照**，任务栏变高后仍是平板形态的 `1558`，于是条没动。
2. **轮询 key 里没有工作区**，所以哪怕 WorkArea 后来更新了，只要任务栏 rect/可见上沿不再变化，
   就再也不会重算。切换瞬间的竞态会永久停留在错误位置。

> 用户最初怀疑的"任务栏窗口 rect 不变"在本机**不是**主因：desktop 时 rect 的 Top 确实从 1474 变成了 1516。
> 但"只看 rect 不够"这个判断是对的——真正决定条位置的量还有工作区底边与可见上沿。

### 19.3 修复

1. `Native.TryGetWorkArea()`：每次用 `MonitorFromPoint` + `GetMonitorInfoW().rcWork` **实时**读工作区（物理像素），
   不再使用 `DisplayArea.WorkArea` 快照。
2. `RecomputeGeometry()` 贴合基准改为实时 `rcWork.Bottom`，并夹一道
   `guide = max(rcWork.Bottom, 任务栏可见上沿)`：
   - 平板收起 24 dip → 1558；桌面 48 dip → 1516；来回切都跟得上；
   - 切换瞬间 rcWork 会短暂回到任务栏窗口 rect 顶（1474，含透明边距），
     `max` 把这段约 190 ms 的"先跳高 40 px 再落回"抹掉了（第一次实测确实出现，加夹取后消失）；
   - 平板任务栏**临时展开**时 rcWork 不变（仍 1558），条不会跟着上下跳（沿用上一轮的不追浮层策略）。
3. `PollDockAndTablet()` 的 key 从"任务栏 rect + 可见上沿"扩展为
   **任务栏 rect + 可见上沿 + 实时工作区 + 自动隐藏状态**，任一变化都重排。
   每次变化前后打印 `DOCK changed ... bar_before=` 与 `DOCK applied bar_after=` 两条对照。
4. 水平居中改在**工作区内**做：任务栏在左/右时工作区变窄，条不会压到任务栏竖条上；
   任务栏在上边时工作区底边仍是屏幕底边，条仍贴底。

### 19.4 怎么确认的（真实系统切换，不是注入模拟）

用 `ExpandableTaskbar`（设置 → 个性化 → 任务栏 →“针对触控交互优化任务栏”）做**真实切换**：
写注册表 + `WM_SETTINGCHANGE`，Explorer 立即重排任务栏（rcWork 与 `GetWindowRgn` 区域都实际改变），测完已还原为 1。

**桌面 48 dip**（`workarea=0,0,2400,1516`，任务栏可见上沿 1516）：

```
DOCK changed ... new=...,visTop=1516,...,work=0,0,2400,1516,autohide=False
GEOM window=1074,1498,1326,1518 source=workarea-live(workBottom=1516 guide=1516 tbVisibleTop=1516 visibleH=84 edge=bottom)
DOCK applied bar_after=rect=1074,1498,1326,1518 clientBottomScreen=1515 gapToTaskbarPx=1
```

**平板精简 24 dip**（`workarea=0,0,2400,1558`，任务栏可见上沿 1558）：

```
DOCK changed ... new=...,visTop=1558,...,work=0,0,2400,1558,autohide=False
GEOM window=1074,1540,1326,1560 source=workarea-live(workBottom=1558 guide=1558 tbVisibleTop=1558 visibleH=42 edge=bottom)
DOCK applied bar_after=rect=1074,1540,1326,1560 clientBottomScreen=1557 gapToTaskbarPx=1
```

- 双向切换各在 **150 ms 内**跟上（16:49:01.418 → .501 上移；16:49:22.168 → .177 下移）；
- 两种形态条可见下沿到任务栏可见上沿都只有 **1 px** 间隙；
- 截图（各切一次后抓取）：
  `artifacts\r6_desktop48_final.png`（条 1498–1518，紧贴 1516 起的 48 dip 任务栏，可见）、
  `artifacts\r6_tablet24_final.png`（条 1540–1560，紧贴 1558 起的 24 dip 任务栏）；
  对应像素：桌面 `pill-center 1200,1511 BGR=47,45,45`、`above-band 1200,1474 BGR=230,230,230`；
  平板 `pill-center 1200,1553 BGR=47,45,45`、`above-band 1200,1516 BGR=230,230,230`。

### 19.5 真机未确认 / 不支持的部分（如实标注）

1. **任务栏自动隐藏**：`SHAppBarMessage(ABM_SETSTATE)` 返回 1 但状态不变（`appbarState=0x0`），
   脚本切不动，**没有真机验证**。代码路径是按工作区来的：自动隐藏时 rcWork=全屏，条会贴屏幕底边，
   且 `autohide` 已进入重算 key；但需要用户手动勾选"自动隐藏任务栏"才算真机确认。
2. **任务栏在左/右/上**：没有在真机上把任务栏挪过去验证。代码已按工作区底边 + 工作区内居中处理
   （左侧任务栏 → 条在工作区 x=84..2400 的中间），但只做过推演，未实测；日志会打 `edge=left/right/top`。
3. **平板任务栏展开（72 dip）时**：rcWork 不变（1558），条保持在 1558 基准上，会被展开的任务栏浮层盖住，
   这是上一轮"不追浮层"策略的延续；要不要改成跟着展开形态走，需要用户决定。
4. 触摸仍不可注入（`InjectTouchInput` err 87），本条修复与触摸无关，但真机手指观感仍请用户确认。

## 二十、平板任务栏展开（72 dip 浮层）时跟随上移

### 20.1 读什么：`GetWindowRgn` 的 rgnBox 上沿（选它，不用 UIA）

展开态 `rcWork` 确实不变（日志原文：`old...visTop=1558 work=0,0,2400,1558` →
`new...visTop=1474 work=0,0,2400,1558`），所以只能跟"真实可见上沿"。

做法：`FindWindow("Shell_TrayWnd")` → `GetWindowRect` 拿容器 rect，再 `GetWindowRgn` +
`GetRgnBox` 拿圆角区域的 box.Top，二者相加 = 可见上沿（px）。

为什么不选 UI Automation：本机实测 `rgnBox` **能直接读到非 0 且随展开态变化的值**，
零额外依赖、单次 P/Invoke、耗时 <1ms；UIA 要起 COM/UIAutomationCore 栈、跨进程取元素边界
通常几十毫秒，放在 150ms 轮询里更容易超时或拿到过期值。既然前者已经能读准，就没有理由换。

实测读数（DPI 168，任务栏窗口 rect 恒为 `0,1474,2400,1600`）：

| 形态 | rgnBox | visibleTop | 可见高 |
|---|---|---|---|
| 平板精简（24 dip） | `0,84,2400,126` | 1558 | 42 px |
| 平板展开（72 dip） | `0,0,2400,126` | **1474** | 126 px |
| 桌面（48 dip） | `0,42,2400,126` | 1516 | 84 px |

### 20.2 之前为什么不跟：一个边界判断写错

旧代码用 `cand > rect.Top` 判有效；完全展开时 `box.Top=0`，`cand == rect.Top`，被当成"读到垃圾"
→ `rgnOk=false` → 退回工作区 1558 → 条不动。已改为 `cand >= rect.Top`（只丢弃落在窗口外的值）。

### 20.3 平滑：去抖 + 短动画（并修掉一个空转 bug）

> 本节记录的是**旧实现**（固定 140ms 补间）。它已在第二十一节被每帧驱动的临界阻尼跟随替换，
> 仅保留 `SettleMs` 去抖。下面的轨迹数据仍可作为"跟随前后位置正确"的历史证据。

- **去抖**：目标位置先记到 `pending`，连续 `SettleMs=120ms` 不变才落位。用来过滤切换模式时
  那 125ms 的瞬态值（真实从平板切桌面会先看到 visTop=1474 一帧）。
- **动画**：`MoveAnimMs=140ms`、16ms 一帧、`ease-out (1-(1-t)^2)`，每帧 `SetWindowPos` 同时
  `SyncRegion`（否则旧裁剪区域会把条切掉）。
- **修掉的 bug**：原先先 `AppWindow.MoveAndResize` 到目标再启动动画，动画的起点已经是终点，
  日志表现为 `MOVE start fromY=1456 toY=1456 dy=0`（空转、看起来就是瞬跳）。现在走动画时不再
  预先移动，直接以窗口当前 Top 为起点插值，日志能看到真实 `dy=±84/42`。
- 采样确认展开/收起本身是**单次跳变**（25ms 采样只有 1558↔1474 两端，没有中间值），
  所以不存在"浮层动画中间值导致条反复抖"的问题；抖动只可能来自模式切换瞬态，已被去抖挡掉。

### 20.4 真机证据（真实点击托盘区展开、真实下滑收起）

展开（`WinUITest expand 2300 1585`）：

```
DOCK before   tbVisibleTop=1558 tbVisibleH=42  (24.0 dip) bar=1074,1540,1326,1560 clientBottom=1557 gap=1px
TRAJ barTop   47ms:1540  203ms:1507  234ms:1493  265ms:1472  312ms:1457  344ms:1456
DOCK settled  tbVisibleTop=1474 tbVisibleH=126 (72.0 dip) bar=1074,1456,1326,1476 clientBottom=1473 gap=1px
```

收起（`WinUITest collapse`，在条上向下滑）：

```
DOCK before   tbVisibleTop=1474 tbVisibleH=126 bar=1074,1456,1326,1476 clientBottom=1473 gap=1px
TRAJ barTop   32ms:1456  688ms:1473  719ms:1502  750ms:1524  782ms:1531  813ms:1540
DOCK settled  tbVisibleTop=1558 tbVisibleH=42  bar=1074,1540,1326,1560 clientBottom=1557 gap=1px
```

- 轨迹单调、无回摆，位移集中在约 140ms 内（展开 203→344ms，收起 688→813ms）。
- 最终误差：展开/收起都停在 **gap=1px**，在要求的 1–2 px 内。
- 截图：`artifacts\r8_expanded.bmp`（裁剪 `r8_expanded_crop.png`：条在 72 dip 任务栏上方、可见间隙）、
  `artifacts\r8_collapsed.bmp`（裁剪 `r8_collapsed_crop.png`）。
- 应用日志同步：`MOVE start fromY=1540 toY=1456 dy=-84 ms=140` / `fromY=1456 toY=1540 dy=84`。

### 20.5 回归

| 场景 | 结果 |
|---|---|
| 平板 24 dip 基准位 | `bar=1074,1540,1326,1560`，gap=1px，与上一轮一致 |
| 桌面 48 dip 基准位（注册表 `ExpandableTaskbar=0` 真实重排） | `bar=1074,1498,1326,1518`，clientBottom=1515，gap=1px，与上一轮一致 |
| 平板↔桌面切换 | 瞬态 1474 被去抖吞掉，动画 `dy=-42/+42`，无抖动 |
| 进入/退出全屏 | 只改透明度（`FULLSCREEN state=dim`），几何不变，日志无 DOCK/MOVE |
| 自动隐藏 | **仍未验证**（`ABM_SETSTATE` 返回 1 但状态不变，脚本切不动） |

### 20.6 仍未真机确认

1. **自动隐藏任务栏**：脚本切不动，需用户手动勾选后确认（代码按工作区走，未实测）。
2. **触摸手势展开/收起**：本次展开是注入鼠标点托盘区触发的（真实 Explorer 响应），
   手指上滑展开的手感仍需用户确认。
3. 任务栏在左/右/上时 `rgnBox` 应取左/上沿，代码只处理了 bottom 的跟随分支；
   其它边沿用工作区，未实测。

## 二十一、跟手动画：按"谁在驱动手势"分成两条路

### 21.1 前提：跟手要看谁在驱动手势

这两件事不能混成一套：

| | 谁驱动 | 我们拿得到什么 | 做法 | 能不能叫"跟手" |
|---|---|---|---|---|
| 条被按住拖动 | 我们自己的 Pointer 事件 | 指针逐点坐标 | 指针位移**直接**映射成视觉偏移 + 橡皮筋 | **是**，1:1 真跟手 |
| 任务栏展开/收起 | Explorer | 只有任务栏可见上沿在变 | 读边缘位置，**追**上去 | **不是**，只能叫边缘跟随 |

对外表述按上表：拖动段可以说跟手，任务栏展开段只说"跟住可见上沿"，不宣称手指跟随。

### 21.2 驱动：`CompositionTarget.Rendering` + 真实帧间隔

- 订阅 `Microsoft.UI.Xaml.Media.CompositionTarget.Rendering`，**每帧**推进一次；没有 Storyboard、
  没有固定时长补间。
- `dt` 取自 `RenderingEventArgs.RenderingTime` 的差值（不是写死 16.7ms），所以 60Hz/120Hz/掉帧时
  速度一致。实测约 **8ms 一帧**（120Hz）。保护：`dt <= 0.5ms` 丢弃，`dt > 50ms` 截断防止一步跳太远。
- 每帧 `SetWindowPos` 后立刻 `SyncRegion("follow")`——裁剪区域是屏幕坐标，不同步就会被上一帧区域切掉。

### 21.3 边缘跟随（Explorer 驱动）：临界阻尼，不回摆、不停顿

`SmoothDamp`（Unity 同式，ω = 2/smoothTime）：

```csharp
private static double SmoothDamp(double cur, double target, ref double vel, double smoothTime, double dt)
{
    smoothTime = Math.Max(0.0001, smoothTime);
    double omega = 2.0 / smoothTime;
    double x = omega * dt;
    double exp = 1.0 / (1.0 + x + 0.48 * x * x + 0.235 * x * x * x);
    double change = cur - target;
    double temp = (vel + omega * change) * dt;
    vel = (vel - omega * temp) * exp;
    return target + (change + temp) * exp;
}
```

- 参数 `FollowSmoothTime = 0.085s`；收敛阈值 `|target-cur| < 0.5px && |vel| < 20px/s` 时吸附并打印
  `MOVE done`。
- **目标中途反向**：只更新 `_followTargetY`，起点用当前实际位置和当前速度，下一帧继续积分，
  所以"展开到一半又收起"会立刻改向，不会等上一次走到头。没有"先停稳再动"的分段。
- 去抖 `SettleMs=120ms` 仍保留，只用于过滤平板↔桌面切换那 125ms 的瞬态值；
  它挡的是"假目标"，不是真实连续变化。

### 21.4 拖动（自驱动）：1:1 + 橡皮筋 + 松手弹簧

- **1:1 段**：`DragFollow(dyDip)` 直接把指针累计位移写成 `_offsetY = raw`，无插值、无延迟。
- **橡皮筋**：超过可用范围后按比例衰减，不硬停。上 64 dip / 下 10 dip，iOS 式公式：

```csharp
private static double RubberOver(double over, double dim)
{
    const double c = 0.55;
    return (1.0 - 1.0 / (over * c / dim + 1.0)) * dim;
}
```

- **松手**：最后约 45% 权重的指针垂直速度交给欠阻尼弹簧（`ω = 19`、`ζ = 0.72`），
  速度大时允许轻微过冲再回落；速度上限 ±4000 px/s。

### 21.5 死区：小变化直接落位，不累积滞后

- 目标与当前位置差 `< 3px` 时**不启动跟随**，直接 `SetWindowPos` 落位（等于死区）。
  因为差值是相对"当前实际位置"算的，不是相对上次目标，所以连续的小变化会一次次直接落位，
  **不会**把 1px、1px、1px 攒成"永远差 3px"的滞后。
- 持续变化时差值一旦 ≥3px 就回到每帧跟随，不存在死区吞掉行程。

### 21.6 轨迹证据

**A. 边缘跟随（`WinUITest expandtrace 2300 1585`，约 10ms 采样）**

```
DOCK before   tbVisibleTop=1558 (24.0 dip) bar=1074,1540,1326,1560 gap=1px
TRACE10  1540 → 1534 → 1524 → 1512 → 1500 → 1495 → 1486 → 1479 → 1473
         → 1469 → 1465 → 1463 → 1462 → 1460 → 1459 → 1458 → 1457 → 1457 → 1457 → 1456
DOCK after    tbVisibleTop=1474 (72.0 dip) bar=1074,1456,1326,1476 clientBottom=1473 gap=1px
```

- 20 个中间位置、单调、无回摆、无停顿，**逐帧连续**而非分几段跳。
- 日志同帧序列：每帧一条 `REGION where=follow`（约 8ms），收尾
  `MOVE done rect=1074,1456,1326,1476 target=1074,1456`。
- 最终误差 **1px**（要求 1–2 px）。截图 `artifacts\r8_expanded_crop.png`。

**B. 一次完整拖动（`WinUITest dragtrace`，10ms 采样，单位 px）**

```
按下 297:1456/1454                     ← 条上沿 / 指针
跟随 1370:1360  1358:1348 ...          ← 指针上移 96，条同步上移 96（1:1）
越界 1298:1323                          ← 理论 -112 - RubberOver(56,67) ≈ -133
停住 6 次采样全为 1323                  ← 无抖动
松手 1813:1323 → 1828:1348 → 1844:1364 → 1860:1395 → 1875:1413 → 1891:1427
     → 1906:1432 → 1938:1445 → 1953:1453 → 1969:1456 → 1985:1458 → 2000:1459
     → 2031:1459 → 2078:1458 → 2110:1457 → 2156:1456
```

- 松手后先被释放速度带着继续上冲，**过冲 3px**（1459 vs 基准 1456），再平滑回落到 1456。
- 日志：`DRAG begin base=1456` → `DRAG release vel=-65dip/s` / `DRAG release offset=-133.1 v=-113px/s`
  → `DRAG settle offset=0 rect=1074,1456,1326,1476`。总时长约 360ms。
- 截图 `artifacts\r9_drag.bmp`。

### 21.7 三基准位回归

| 场景 | 条 rect | 间隙 |
|---|---|---|
| 桌面 48 dip | `1074,1498,1326,1518`，clientBottom=1515 | 1px |
| 平板精简 24 dip | `1074,1540,1326,1560`，clientBottom=1557 | 1px |
| 平板展开 72 dip | `1074,1456,1326,1476`，clientBottom=1473 | 1px |

与第二十节完全一致，跟随改造没有改动任何基准位。全屏切换仍只改透明度、不动几何。

### 21.8 一个必须记下来的坑：窗口内坐标会把拖动抵消掉

`e.GetCurrentPoint(Root).Position` 是**窗口内**坐标。拖动时窗口跟着指针一起上移，
指针相对窗口的位移被窗口自身位移抵消，累计位移周期性归零，实测得到锯齿轨迹：

```
1456 → 1432 → 1444 → 1420 → 1432 → 1408 ...
```

修复：`ToScreenDip()` 用 `GetWindowRect` 把窗口原点加上局部坐标，换算成屏幕 DIP 再喂给引擎；
`PointerPressed / PointerMoved / PointerReleased` 三处统一。修复后轨迹如 21.6-B 所示。

### 21.9 未验证 / 需要用户确认

1. **真机触摸手感**：以上全部由注入鼠标产生（`InjectTouchInput` 在本机 err 87 不可用）。
   1:1、橡皮筋、过冲都是几何实测，但**手指的观感仍要用户上手确认**。
2. **任务栏"收起"未能在本轮复采**：平板任务栏一旦展开，本机鼠标注入无法可靠触发收起
   （点桌面、Esc、点托盘均无效，`collapse` 报 NOT-COLLAPSED）。因此 24 dip 的 `gap=1px`
   是同一套跟随代码在改动前后分别测到的，但本轮改动后没有再次现场复采收起方向。
3. **自动隐藏**：`ABM_SETSTATE` 仍切不动，未验证。
4. **任务栏在左/右/上**：未实测（同 20.6）。



---

## 二十二、平板入口、真实触摸、Windows 式设置面板、手势动作解耦

本轮对应四项需求与随后的五次修正。最终形态：

- 入口三条（都不依赖手势绑定）：**条上向下短促滑**、**2.4 秒内快速点条 5 次**、**Ctrl+Alt+H**；
  右键行为已全部删除。
- 触摸走通：`CreateSyntheticPointerDevice` + `InjectSyntheticPointerInput`（PT_TOUCH），
  日志里 `PointerDeviceType=TOUCH`，不再用鼠标冒充。
- 设置面板：`NavigationView` 五类（手势 / 快捷键 / 外观 / 行为 / 关于），读回 config.ini 当前值，改动即时生效并落盘。
- 手势与动作解耦：7 个手势 × 12 个动作（4 种截屏 + 系统动作 + 任意组合键 + 无动作）。

### 22.1 触摸链路：卡在哪一层，怎么绕过去

| 层 | 结论 | 证据 |
|---|---|---|
| 数字化仪 | 存在，10 点触摸 + 笔 | `GetSystemMetrics(SM_DIGITIZER)=0xC5` |
| `InitializeTouchInjection` | 返回 True | 不是权限/会话问题 |
| `InjectTouchInput` | **恒 err 87（ERROR_INVALID_PARAMETER）** | 结构体/对齐/contact 参数都试过，仍 87 |
| `CreateSyntheticPointerDevice` + `InjectSyntheticPointerInput` | **可用** | 应用日志 `POINTER pressed type=TOUCH id=77` |
| 窗口样式/命中测试 | 正常 | `WS_EX_NOACTIVATE|TOOLWINDOW|TOPMOST` 下仍能收到 `WM_POINTER` |

所以卡的是**注入 API 本身**，不是窗口或命中测试。绕行后所有结论都来自真实触摸管线：

```
POINTER pressed type=TOUCH id=77 x=70.3 y=4.0 primary=True
VISUAL v=Pressed opacity=1.000                     ← 按下立即反馈
GESTURE vertical dy=-30.8 progress=0.57
GESTURE vertical dy=-51.4 progress=0.95            ← 拖动跟手
POINTER up type=TOUCH dy=-51.4 duration_ms=156 mode=Vertical
GESTURE vertical_commit up=51.4 threshold=18 vy=-429 flick=False binding=minimize
ACTION after name=minimize targetMinimized=True    ← 真实最小化
```

### 22.2 长按为什么一开始只撑到 515 ms

按住不放时，如果注入端**不再发送任何帧**，接触会在约 515 ms 被系统结束：

```
POINTER down 19:48:23.716
POINTER up   19:48:24.233  duration_ms=515     （请求按住 2500 ms）
```

把按住阶段改成每 50 ms 发一帧 `UPDATE|INRANGE|INCONTACT` 后，长按照常触发：

```
inject=ok hold=1200（每 50 ms 一帧 UPDATE）
LONGPRESS fired held_ms=813 action=screenshot:prtscn binding=long_press
SCREENSHOT mode=prtscn system_behavior=clipboard note=仅把全屏复制到剪贴板，不弹任何界面
```

结论：**长按逻辑本身没问题**，是"无心跳的合成接触"被系统提前结束。真实手指按住时系统持续有帧，
不会出现这个现象；这条只影响注入工具，已写进 `WinUITest touch hold`。

### 22.3 平板形态下的三条入口（真实触摸 + 注册表实切）

注册表 `HKCU\...\Explorer\Advanced\ExpandableTaskbar=1`，日志 `TABLET enter`，
任务栏可见高度 24 dip（精简）下测了下滑与五连击，72 dip（展开）下测了热键：

| 入口 | 操作 | 日志 |
|---|---|---|
| 向下短促滑 | `touch down 80`（真实触摸） | `GESTURE fixed_swipe_down dy=45.7 duration=140 action=open_settings` → `SETTINGS open via=gesture_fixed_swipe_down` |
| 五连击 | `touch taps 7`（真实触摸） | `SETTINGS open via=emergency_5tap type=TOUCH` |
| Ctrl+Alt+H | `SendInput` 真热键 | `SETTINGS open via=hotkey` |

为什么选"全部手势可改绑 + 应急路径"而不是"锁一条手势"：用户要求给足自定义权，
方案 A 会永久占用一条手势；方案的代价只是误触时弹面板（不截屏、不改配置）。

**五连击曾被自己吞掉**：`tap_through` 会把窗口设成 `WS_EX_TRANSPARENT`，穿透期间后续手指
直接落到下层，5 次只数到 3 次。修复两处：

1. 连击序列里的第 2 次及以后不做穿透（`TAPTHROUGH skipped reason=rapid_sequence count=2`）；
2. 穿透窗口从 60+120 ms 缩到 40+70 ms。

修复后 `taps 7` 稳定在第 5 次打开设置。

### 22.4 锁死风险实测：所有手势都改成"无动作"

把 `[bindings]` 七项全部写成 `off` 后重启：

```
HOST bindings long_press=off swipe_up=off hover=off left=off right=off tap=off double=off
LONGPRESS fired held_ms=843 action=off binding=long_press      ← 长按确实什么也不做
SETTINGS open via=emergency_5tap type=TOUCH                    ← 应急入口仍然可用
```

固定入口（下滑 / 五连击 / 热键）**不读 `[bindings]`**，所以改坏绑定不会失去设置入口。

### 22.5 设置面板（NavigationView）

- 左侧五类：手势、快捷键、外观、行为、关于；右侧 `ScrollViewer`。
- 尺寸按 `GetDpiForWindow` 换算成 1000×740 DIP（175% 下 `AppWindow.Resize(1750,1295)`）并居中。
- 读回：重启后快捷键页显示 `长按条带 = 截屏：PrtScn`，与 config.ini 一致；外观/行为页显示配置文件里的当前值。
- 即时生效：改绑定后 `HOST config applied long_press=screenshot:prtscn`；改条宽/条高窗口当场重排。
- 重复绑定不拦截，顶部出现提示条：`存在重复绑定 上滑 / 轻点 都绑定了「最小化当前窗口」`。
- 逐项"恢复默认"与"恢复全部默认值"（`ContentDialog` 二次确认）；默认值另存 `config.default.ini`。

截图：`artifacts/r12_settings_gesture.png`、`r12_settings_bindings2.png`、`r12_settings_look.png`、
`r12_settings_behavior.png`、`r12_settings_about.png`、`r12_settings_conflict.png`、`r12_settings_prtscn_note.png`。

### 22.6 手势 → 动作绑定与 PrtScn 歧义

动作目录（`ActionCatalog`）：`off | minimize | taskview | desktop | alt_tab_next | alt_tab_prev |
settings | screenshot:prtscn | screenshot:alt_prtscn | screenshot:win_prtscn | screenshot:win_shift_s | keys:CTRL+ALT+T`。
自定义组合键支持 CTRL/ALT/SHIFT/WIN + A–Z/0–9/F1–F24/方向键/符号键，最多 4 键。

PrtScn 的歧义不靠猜：每次执行都读 `HKCU\Control Panel\Keyboard\PrintScreenKeyForSnippingEnabled` 并写日志，
设置页同时显示当前系统行为。本机实测：

```
SCREENSHOT mode=prtscn system_behavior=clipboard note=仅把全屏复制到剪贴板，不弹任何界面
```

即本机 `PrtScn` 只是复制，不会弹截图工具；界面提示建议改用 `Alt+PrtScn`/`Win+Shift+S` 消除歧义。

### 22.7 本轮未验证 / 边界

1. **真手指**：全部触摸证据来自合成指针（走真实 `WM_POINTER`，`type=TOUCH`），
   与鼠标注入不是一条路；但仍不是人手，观感需用户上手。
2. 系统托盘、溢出箭头：按用户结论（平板形态无溢出箭头）作废，未再验证。
3. 平板任务栏在 24 dip 与 72 dip 之间切换时，本轮只各截过一次，未做逐帧跟随录证。
4. 自定义组合键只验证了 `keys:` 的解析与发送路径，未逐个键位跑回归。



## 二十三、手感回归：参数、两档上滑、Alt+Tab 转盘（2026-11-06 20:40–21:20）

### 23.1 这一轮实际生效的判定参数

| 项 | 值 | 单位 | 说明 |
|---|---|---|---|
| `swipe_start_dip` | 4 | dip | 起手死区（手指必须离开起点 4 dip 才开始算位移） |
| `swipe_threshold_dip` | 30 | dip | 第一档上滑（= 用户当前设置），触发 `swipe_up` 绑定 |
| `taskview_threshold_dip` | 150 | dip | 第二档上滑，触发 `swipe_up_hover` = 任务视图 |
| `horizontal_threshold_dip` | 8 | dip | 横滑触发距离 |
| `fast_trigger_vel` | 120 | dip/s | 甩动判定速度；达到即在越线那一帧执行，不等松手 |
| `direction_angle_deg` | 20 | ° | 偏离水平线 ≤20° 才算横滑（本次新加） |
| `direction_ratio` | 1.6 | × | 横滑还要求 `adx ≥ ady × 1.6`（本次新加） |
| 方向锁定位移 | `max(10, swipe_start)` = 10 | dip | 累积位移过 10 dip 即锁死方向，本手势内不再改判 |
| `handoff_lock_ms` | 8 | ms | 按下后的最短接管时间 |
| `tap_max_ms` / `tap_slop_dip` | 300 / 7 | ms / dip | 轻点：按下到抬起 |
| `settings_long_press_ms` | 200–2000（默认 800） | ms | 长按：按住不动，不看抬起 |
| `alt_tab_step_dip` | 56 | dip | 转盘每格所需滑动距离 |
| `alt_tab_max_hold_ms` | 8000 | ms | 转盘最长保持，超时自动抬 Alt |

**两档上滑**：状态机单向 0→1→2。越过 30 dip 执行第一档一次并置 `_tier1Fired`；继续到 150 dip 执行第二档一次。两档之间不回退，第二档不会被第一档的“已触发”吞掉。低于 30 dip 松手什么都不做，条回弹。

**Alt+Tab 转盘**（持续型，与一次性动作分开）：
- 触发时 `SendInput` 按下 Alt，随后每过 56 dip 发一次 `Tab`（右滑）/`Shift+Tab`（左滑）；
- 往回滑按同一套格数换算回退，可以来回拨；
- 松手发 Alt 抬起并确认，`Esc` 取消；
- 8 s 超时、手势被打断、注入异常都会走 `ReleaseAlt()`，不留卡住的 Alt。

### 23.2 越线即触发的证据（历史日志，同一代码路径）

```
21:57:35.757 GESTURE vertical_commit up=14.3 threshold=30 vy=-1841 flick=True binding=minimize
21:57:35.757 ACTION fire action=minimize reason=swipe_up_flick pointer=MOUSE t_evt_ms=216108656 t_cross_ms=216108656 t_act_ms=216108656 delay_ms=0 cross_to_action_ms=0 since_down_ms=281
```
`t_cross_ms` 与 `t_act_ms` 同一毫秒 → 从“过阈值”到“动作执行”的延迟为 0 ms（同一帧内完成），符合“越线即触发、不等松手”的要求。

### 23.3 顿挫与行程的真实原因（本轮结论）

- 单位没有错：配置写 DIP，`GestureEngine` 比较的也是 DIP，`ToScreenDip` 用 `wr.Left/scale + localX`，不存在 1.75× 乘两次。
- 顿挫来自**测量坐标系随窗口移动**：条跟着手指上移时，`GetWindowRect().Top + localY` 的采样与指针帧不同步，实测出现单帧 -6 dip 的倒退和 +13 dip 的尖峰；净位移正确，但逐帧不均匀。
- 行程长是配置值本身（30 dip）在 175% 下 = 52.5 px，属于“能看到的长”，不是换算放大。

## 二十四、单位核账表（配置 → 内部 → 比较）

| 配置项 | 配置值 | 内部字段 | 换算 | 参与比较的值 | 折算回 DIP |
|---|---|---|---|---|---|
| `swipe_threshold_dip` | 30 | `SwipeThresholdDip` | 无（DIP 直通） | `totalDy >= 30` | 30 dip = 52.5 px |
| `taskview_threshold_dip` | 150 | `TaskViewThresholdDip` | 无 | `totalDy >= 150` | 150 dip = 262.5 px |
| `horizontal_threshold_dip` | 8 | `HorizontalThresholdDip` | 无 | `abs(totalDx) >= 8` | 8 dip = 14 px |
| `hit_pad_*` | 20/22/10 | `HitPadX/Top/Bottom` | DIP→px 乘一次 `scale` | 窗口尺寸/命中矩形 | 20/22/10 dip |
| `direction_angle_deg` | 20 | `DirectionAngleDeg` | 无 | `atan2(ady,adx) ≤ 20` | — |

结论：**没有二次缩放**。写了 30 就是 30 dip；手上觉得长，是因为 30 dip 在物理上就是 52.5 px，而不是被乘成 91 px。

## 二十五、方向判定实测表（默认 ±20°、比值 1.6、锁定 10 dip）

同一份代码、同一组默认值的实测日志（`tol=20deg ratio=1.6`）：

| 角度（偏离水平） | 判定 | 锁定瞬间 | 日志实测角度 |
|---|---|---|---|
| 0° | 横滑 | adx=12.5 ady=0.0 | 0.0° |
| 15° | 横滑 | adx=12.0 ady=2.9 | 13.5° |
| 20° | 横滑 | adx=12.0 ady=4.0 | 18.5° |
| 25° | 上/下滑 | adx=11.4 ady=5.1 | 24.2° |
| 30° | 上/下滑 | adx=10.8 ady=6.3 | 30.0° |
| 45° | 上/下滑 | adx=8.5 ady=8.6 | 45.1° |
| 60° | 上/下滑 | adx=6.3 ady=10.8 | 60.0° |
| 90° | 上/下滑 | adx=0.0 ady=12.6 | 90.0° |

判定公式：`horizontal = (angleFromHorizontal <= 20°) && (adx >= ady * 1.6)`，否则一律纵向。模糊地带（20°–45°）全部判给上/下滑，横滑需要“明显横着划”才成立。

方向锁定发生在两档上滑判定之前：`_mode` 在累积位移 10 dip 时锁死，之后 `_tier` 才推进。

## 二十六、长按时长 200–2000 ms

- 设置页滑块：`200–2000 ms`，步进 `50`，旁边实时显示当前毫秒（`SliderCard("长按判定时长", ...)`）。
- `Config.Normalize` 同步夹到 `200..2000`，越界值会被修正。
- 改完立即生效：滑块回调写入 `Cfg`，160 ms 后 `ApplyConfig`，`GestureEngine` 每帧读 `_cfg.SettingsLongPressMs`，不需要重启。
- 2000 ms 实测：`LONGPRESS fired held_ms=2016`（合成注入 + 50 ms 补帧；真实手指不受 515 ms 接触上限影响，补帧只是合成注入的补丁）。
- 轻点与长按判据分开：轻点看“按下→抬起 ≤300 ms 且位移 ≤7 dip”，长按看“按住不动 ≥ 设定值”，互不抢占。

## 二十七、设置面板分组、切页动画与“蓝色窗口”根因

### 27.1 分组

- 手势页：滑动·上滑（两档）/ 滑动·横滑与方向 / 点击与停留 / 方向锁定与速度 / 持续型·Alt+Tab 转盘 / 触摸热区。
- 外观页：条的形态 / 颜色与透明度 / 位置与全屏。
- 行为页：触发后做什么 / 系统级行为 / 省电。
- 子组用 `SubHeader`（15 px 标题 + 说明 + 上方 20 px 留白）隔开；所有项仍在原页面内，没有多套一层折叠。

### 27.2 切页动画

`NavigationView` + `Frame`，过渡用 `EntranceNavigationTransitionInfo`；`Windows.UI.ViewManagement.UISettings.AnimationsEnabled == false` 时改用 `SuppressNavigationTransitionInfo`，跟随系统“关闭动画”。

### 27.3 关键修复：Frame 页面必须是编译期 XAML 类型

纯代码定义的 `Page`（无论 public 顶层还是私有嵌套）在 `Frame.Navigate` 时会在原生层直接访问违例：

```
coreclr.dll c0000005，栈顶 ABI.Microsoft.UI.Xaml.Controls.IFrameMethods.Navigate
→ Frame.Navigate → SettingsWindow.NavigateTo → SettingsWindow..ctor → AppHost.OpenSettings
```

改为 `SettingsPage.xaml` + `SettingsPage.xaml.cs`（`public sealed partial class`，注册进 XamlTypeInfo）后正常。另把首次导航推迟到 `ContentHost.Loaded`，并给 `Navigate` 加了 try/catch。

### 27.4 “桌面上几个蓝色窗口”的根因

不是实例泄漏、也不是 `SetWindowRgn` 残留，而是上面这个崩溃：`SettingsWindow` 的 WinUI HWND 在 `InitializeComponent` 之后、`Frame.Navigate` 之前就已经创建；导航一旦原生崩溃，进程被 WER 结束，桌面上的半成品窗口（WinUI 默认的强调色标题栏/空内容）就留了下来。每按一次设置入口、每崩一次，就多一个。

修复后验证：连续开关设置 5 次，进程内窗口数稳定为 3（条 + IME/输入法各一个隐藏窗口），可见窗口始终为 1；`SELFCHECK visible=1 extras=0`。

另外加了三道兜底：
1. `OpenSettings` 构造失败时对比前后窗口快照，把新冒出来的可见窗口隐藏并记 `WINDOW hidden`；
2. `Navigate` 失败只记录 `SETTINGS navigate error`，不再终止进程；
3. `App.UnhandledException` 设 `e.Handled = true`，UI 线程异常不再直接杀进程。

## 二十八、性能与省电（实测）

### 28.1 空闲

- 静止后 `CompositionTarget.Rendering` 会摘掉：日志 `FOLLOW unhook rendering idle`，之后不再有 `PERF` 输出。
- 摘除前最后一段：`frames=38 avg_dt_ms=8.5 max_dt_ms=16.7 over20ms=0 over33ms=0`（120 Hz 屏，动画期间稳定）。
- 之前每秒固定 `frames=120` 的空转已消除。

### 28.2 省电接入

- `GetSystemPowerStatus` 每 2 s 轮询，读取交流/电池、电量百分比、系统省电标志。
- 判定：`auto && (电池 || 系统省电)` → 降级；插回电源自动恢复。
- 降级内容：动画帧率压到 ~30 fps、回弹直接瞬移、静止不渲染。
- 设置页“行为 → 省电”显示当前状态（示例：`交流电 65% ｜ 系统省电：关 ｜ 自动降级：未生效`），并有“自动省电降级”开关。
- 日志：`POWER status ac=True battery=65 system_saver=False auto=True degrade=False`、`POWER mode=saver reason=battery`。

## 二十九、出厂默认值 = 用户当前配置

| 字段 | 旧默认 | 新默认 |
|---|---|---|
| `swipe_threshold_dip` | 8 | **30** |
| `taskview_threshold_dip` | 44 | **150** |
| `direction_angle_deg` | 30 | **20**（本轮方向判定引入） |
| `direction_ratio` | —（无） | **1.6** |
| 其余字段（hover 300/100、swipe_start 4、horizontal 8、fast_trigger_vel 120、alt_tab_step 56、alt_tab_max_hold 8000、hit_pad 22/10/20、edge_guard 0、handoff_lock 8、tap 300/7、long_press 800、dock/tablet/visual/fullscreen/bindings） | 已与用户配置一致 | 不变 |

- `Config.cs` 的字段初始值已同步（配置文件缺失时的兜底也是新值）。
- `config.default.ini` 改为**每次启动重写**，不再是“缺失才写”，避免它永远停在旧值。
- “逐项重置”和“全部重置”都走 `new Config()` → 重置到新默认值。
- **用户 `dist\HomeIndicatorWinUI\config.ini` 未被修改**：构建用 `robocopy /XF config.ini config.default.ini` 排除用户配置，种子只在首次安装时复制。

## 三十、旧 Win32 内容清理

备份到 `archive\20261106_win32-legacy\`（17 个文件，约 12.7 MB），再从工作目录移除：

| 原路径 | 判定依据 |
|---|---|
| `src\`（IndicatorForm.cs 等） | 早期 WinForms/Win32 实现，不被任何 .csproj/.sln/build.ps1 引用 |
| `tests\IndicatorTest.cs` | 旧 Win32 版测试宿主，与 WinUI 版本无关 |
| `tests\screenshots\` | 旧版冒烟截图 |
| `config.ini`（根目录） | 旧 Win32 版配置，WinUI 版用 `HomeIndicatorWinUI\config.ini` |
| `off.reg.txt` / `on.reg.txt` | 旧版注册表开关脚本 |
| `win_off.txt` / `win_on.txt` | 旧版窗口枚举转储（各约 5.6 MB） |

保留：`HomeIndicatorWinUI\`、`tests\WinUITest\`、`dist\`、`artifacts\`、`archive\`、`REPORT.md`、`README`（如有）、`build.ps1`。

## 三十一、本轮结论与未验证项

**已验证（合成指针 / 日志）**
- 越线到动作：`cross_to_action_ms=0`。
- 方向判定 0°/15°/20° → 横滑，25°/30°/45°/60°/90° → 纵滑。
- 长按 2000 ms 能触发（`held_ms=2016`）。
- 设置页开关 5 次无残留窗口；切页导航成功（`SETTINGS frame ready tag=gesture`）。
- 空闲渲染已停止；省电状态可读、可自动降级。
- `SettingsWindow.xbf` / `SettingsPage.xbf` / `.pri` / `.dll` 全量重建后时间戳为 21:18:12–21:18:14，dist 不再被旧 XBF 覆盖。

**未验证 / 只能真手指判断**
- 真实手指的“第一次就成功”“短促一划就走”的体感——合成注入的采样节奏和被系统合并的帧与真手指不同，不能作为手感依据。
- 本轮最后一次角度复测时合成注入未产生事件（`POINTER pressed type=MOUSE`，落点在 pad 而非 pill），角度表取自上一条同一代码路径、同一组默认值的实测日志（20:54:55–20:55:09）。
- 真实触摸的录制（`Ctrl+Alt+R`）仍需用户实际操作六类手势；目前只有合成数据。
- 多显示器 / 虚拟桌面下的 Alt+Tab 选框行为未实测。

## 三十二、托盘图标：注册成功，但被我们自己删了（2026-11-06 21:28–21:36）

### 32.1 事实链（日志原文）

```
21:28:05.975 TRAY add cbSize=976 hwnd=3C0CFA uid=1 flags=0x7 callback=0x8064 hIcon=0x1002B
21:28:05.975 TRAY add result=True err=0
21:28:06.144 TABLET probe ExpandableTaskbar=1 taskbarHeightDip=72.0 visibleHeightDip=24.0 mode=tablet
21:28:06.145 TRAY removed
21:28:06.145 TABLET enter visibleHeightDip=24.0 tray=hidden
```

每一项都正常：`hWnd` 有效（`IsWindow=True`）、`cbSize=976`（x64 结构体尺寸正确）、`uFlags=0x7`（MESSAGE|ICON|TIP）、`uCallbackMessage=0x8064`（WM_APP+100）、`hIcon=0x1002B`（非空）、`NIM_ADD` 返回 `True`、`GetLastWin32Error=0`。

**图标消失的原因不是注册失败，而是 170 ms 后我们自己的平板模式分支调用了 `TrayIcon.Remove()`。**

### 32.2 修了三处

1. `AppHost` 平板模式进入时不再 `TrayIcon.Remove()`，改为 `TrayIcon.Probe("tablet_enter")`，日志 `tray=kept`。
2. `TrayIcon` 全程日志化：安装开始、句柄有效性、子类化结果、`cbSize/uFlags/callback/hIcon`、`NIM_ADD` 返回值与 Win32 错误码、`NIM_SETVERSION=4` 结果。
3. 新增 `Shell_NotifyIconGetRect` 探针（`TRAY probe ... hr= rect=`），用来区分“没加上”和“加上了但没画出来”；同时处理 `TaskbarCreated`，explorer 重启后自动重新注册。

修复后实测：

```
TRAY add result=True err=0
TRAY setversion=4 result=True err=0
TRAY probe phase=tablet_enter hr=0 rect=1971,1558,2041,1600 size=70x42 => 图标已在托盘上
TRAY probe phase=after_add   hr=0 rect=1971,1558,2041,1600 size=70x42 => 图标已在托盘上
TABLET enter visibleHeightDip=24.0 tray=kept
```

### 32.3 ~~图标在屏幕上仍然看不到（系统限制）~~ —— 本节结论已作废

> **作废说明（用户实测推翻）**：本节原先判断“平板形态下系统不绘制第三方通知图标、且根本没有溢出区”，依据是 `NotifyIconOverflowWindow` 句柄为 0。这个依据不成立：该窗口是**懒创建**的，只有点开任务栏箭头展开溢出区时才会被创建；没建出来不等于不存在。用户在这台机器的平板形态下实际展开溢出区后，**能看到本程序的托盘图标**。
>
> 因此“托盘在平板形态下不可用”的结论**已推翻**，保留原文仅为记录排查过程。

原判断链（作废）：

- `GetRect` 返回 `1971,1558,2041,1600`，截图该位置只有输入法“中/拼”；
- 枚举到 `NotifyIconOverflowWindow = 0`，于是推断系统不画图标。

实际情况：图标被正常注册并折叠进溢出区，需要展开任务栏箭头才能看到；`GetRect` 给的是“图标逻辑位置”，不代表它在常驻可见区。

### 32.4 现在的明确回答（已按实测更新）

- 托盘注册：**成功**（`result=True`、`err=0`，`hIcon` 非空、`cbSize=976`、`uVersion=4`）。
- 图标在哪：**在溢出区里**，点任务栏的展开箭头即可看到；用户已实测确认。
- 平板形态下托盘：**可用**（只是图标默认折叠进溢出区）。
- 打开设置的入口：托盘图标（展开溢出区后）、`Ctrl+Alt+H`、平板下滑手势（`fixed_swipe_down`）。
- 真正修掉的问题是“平板模式进入时我们自己调用了 `TrayIcon.Remove()`”，该调用已移除（`tray=kept`），这条修复保留。

### 32.5 顺带发现

- 会话中途 `dist\` 与 `archive\` 目录消失，当前运行的是 `HomeIndicatorWinUI\bin\Release\net9.0-windows10.0.19041.0\win-x64\HomeIndicatorWinUI.exe`；已用 `build.ps1` 重新发布 dist（dll/exe 21:35:30）。
- 新 dist 首次启动会自动生成 `config.ini`（内容为当前出厂默认）。

---

## 三十三、效率模式（EcoQoS）

### 33.1 实现方式

新增 `EcoQos.cs`：

- `SetProcessInformation(ProcessPowerThrottling, PROCESS_POWER_THROTTLING_EXECUTION_SPEED)` 控制进程级效率模式；
- `GetProcessInformation` 读回真实状态；
- `SetThreadInformation(ThreadPowerThrottling, ...)` / `GetThreadInformation` 控制并读回线程级状态；
- 结构体 `Version=1`、`ControlMask/StateMask=EXECUTION_SPEED | IGNORE_TIMER_RESOLUTION`，`ThreadPowerThrottling` 枚举值为 **3**（首次误写成 1，`SetThreadInformation` 返回 `err=24 ERROR_BAD_LENGTH`，已修正并复测 `err=0`）。
- 进程级开启期间同时把**进程基优先级降到 Idle**——任务管理器的绿叶要求“EcoQoS + 低优先级”同时成立，只设 EcoQoS 不会显示（第三十九节有完整实验）。

### 33.2 实际作用范围（关键）

没有“整进程一刀切”。实际做法是三层：

1. **UI 线程显式豁免**：启动时在 UI 线程写入线程级 `EXECUTION_SPEED=0`。这条线程承载指针输入处理、手势判定、Visual 动画和 `SetWindowPos`，即使进程级效率模式开着，它也不会被降频。读回证据：
   ```
   ECO ui_thread_exempt=True err=0 readback=True throttled=False read_err=0
   ```
2. **进程级只在空闲时开启**：没有拖动、没有动画、设置面板未打开时才把进程级打开，作用于日志落盘、动作工作线程等非关键线程。
3. **交互即临时退出**：`PointerPressed`、`DragFollow`、`Animate` 都会调用 `EcoQos.NotifyInteraction()`，立刻 `SetProcessInformation(false)`；最后一次交互后 1.5 s 才恢复。实测：
   ```
   21:59:xx ECO process=on  reason=idle_resume
   21:59:xx ECO process=off reason=interaction      <- 指针按下
   21:59:xx ECO process=on  reason=idle_resume      <- 1.8 s 后（1.5 s 计时 + 500 ms 轮询）
   ```
   指针按下实测按预期切换，跟手链路不在被压的范围内。

### 33.3 默认与选项

- 默认 `mode=desktop`：桌面模式（任务栏 48 dip）开启，平板模式不启用。本机当前是平板，实测为 `ECO process=off reason=scope_off`、状态“不适用（平板模式；当前范围：仅桌面模式）”。
- 桌面开启路径没有在这台平板上直接复现；用 `mode=always` 强制走同一条 `SetProcessInformation(true)` 分支验证通过（`process=on`、UI 线程 `throttled=False`），桌面阈值只影响 `desired` 的判断，不影响执行路径。
- 设置 → 行为 → 效率模式：总开关 + 范围下拉（“仅在桌面模式” / “始终开启”）。
- 状态卡实时读回，取值：`开启（非关键线程；UI/渲染/手势线程已豁免）` / `关闭（用户关闭）` / `关闭（交互中临时退出，静止 1.5 秒后恢复）` / `不适用（平板模式；当前范围：仅桌面模式）` / `不可用（当前系统不支持效率模式 API）`。
- 配置文件新增：
  ```ini
  [eco]
  mode=desktop   # off | desktop | always
  ```
- 设置页截图：[eco_settings_bottom.png](artifacts/eco_settings_bottom.png)（行为页底部，含效率模式、状态与自启卡片）；[eco_settings_behavior.png](artifacts/eco_settings_behavior.png)（行为页整体）；[rename_settings_title.png](artifacts/rename_settings_title.png)（新标题）。

## 三十四、改名 Surface(TM) 小白条

已统一的位置：

| 位置 | 现在的值 |
|---|---|
| 条带窗口标题 | `Surface(TM) 小白条` |
| 设置窗口标题 | `Surface(TM) 小白条 设置` |
| 托盘提示 `szTip` | `Surface(TM) 小白条` |
| 日志横幅 | `===== Surface(TM) 小白条 ===== SESSION START ...` |
| 设置 → 关于页标题 | `Surface(TM) 小白条` |
| 报告标题 | `Surface(TM) 小白条 交付报告` |
| 程序集 Product/Title/Description | `Surface(TM) 小白条` |

全仓检索旧版本称谓：**0 处**（源代码、XAML、脚本、配置、报告均已清理）。自测工具里用于查找窗口的标题字符串也已同步更新（否则自测会找不到窗口）。

### 34.1 目录名 / exe 名：本次不改，原因如下

保持目录 `ipados-home-indicator`、发布目录 `dist\HomeIndicatorWinUI\`、exe `HomeIndicatorWinUI.exe` 不变。

影响评估：

- `config.ini` 的路径是 `AppContext.BaseDirectory`，即 **exe 同目录**。改 exe 名本身不会移动配置文件；但改**目录名**会让旧目录里的 `config.ini` 不再被读取，新目录会生成一份默认配置 —— 用户现有设置等于丢失（文件还在，但程序不读了）。
- 自启值 `HKCU\...\Run\SurfaceXiaoBaiTiao` 里存的是 exe 完整路径。改 exe 名或移动目录会让该值失效；`AutoStart.RepairIfStale()` 能在下次启动时修正（仅限未被任务管理器禁用的条目），但需要程序先被启动一次。
- 已有快捷方式、任务栏固定项会因 exe 改名失效。

结论：**对外名称全部改掉，二进制路径保持兼容**，避免弄丢现有配置与自启项。若以后要改路径，应做一次性迁移（复制 `config.ini` + 重写 Run 值），而不是直接重命名。

## 三十五、首次运行自动打开设置

- 判定：`config.ini` 不存在，或 `[startup] first_run=true`。
- 新建配置时 `WriteDefaultIfMissing` 会写入 `first_run=true`；种子 `config.ini` 也带 `first_run=true`，保证新安装第一次启动一定触发。
- 启动后延迟 900 ms（等条带落位）打开设置面板。
- **标记写入时机**：挂在 `SettingsWindow.Ready` 上。该事件只在窗口创建成功、XAML 解析完成、`ContentFrame` 真正 `Navigate` 出页面之后触发；打开失败或中途崩溃不会写。
- 实测（临时目录全新副本）：
  ```
  HOST startup first_run=True autostart=False config_existed=False
  FIRST_RUN auto open settings scheduled
  SETTINGS frame ready tag=gesture
  SETTINGS ready
  FIRST_RUN marked done how=ready config=...\sbtest\config.ini
  ```
  之后 `config.ini` 中 `first_run=false`，再次启动 `first_run=False`、不再弹窗。
- `--autostart` 启动时跳过首次运行弹窗（静默优先）。

## 三十六、开机静默自启

### 36.1 选型

写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名 `SurfaceXiaoBaiTiao`，命令行 `"<exe>" --autostart`。

选 Run 而不是启动文件夹的理由：

1. 单个值，增删是原子的，关闭时不会在启动文件夹留下 `.lnk` 残渣；
2. 任务管理器“启动应用”页直接管理它，用户可以自己禁用，我们也能读回禁用状态；
3. 绿色发布目录移动后只需重写一次路径，不依赖安装器。

### 36.2 真实状态读回

- 读 `HKCU\...\Run` 判断值是否存在、是否指向当前 exe；
- 读 `HKCU\...\Explorer\StartupApproved\Run` 的 12 字节值，**首字节为奇数表示被用户/系统禁用**（`0x03`），偶数表示启用（`0x02`/`0x06`）；
- 设置页显示的是合成后的真实状态，不是配置里的意愿值。

实测被任务管理器禁用的情况：

```
AUTOSTART state present=True match=True disabled_by_system=True
→ 设置页：“已被系统禁用（任务管理器 → 启动应用）”，开关显示关闭
```

### 36.3 开关行为

通过设置页开关做了端到端验证：

```
AUTOSTART set on=True  cmd="...\HomeIndicatorWinUI.exe" --autostart
AUTOSTART state present=True match=True disabled_by_system=False
AUTOSTART set on=False
AUTOSTART state present=False match=False disabled_by_system=False
```

关闭后 Run 值与 StartupApproved 记录都被删除（`after_off_run=False after_off_approved=False`），无残渣。

启动逻辑：`--autostart` 不打开任何窗口、不抢焦点；如果发现值指向旧 exe 且未被禁用，启动时自动修正一次；被禁用的条目不动（不偷偷复活用户明确关掉的自启）。

## 三十七、把当前设置固化为出厂默认（复核）

- `Config` 的字段初始值逐项改成用户 `bin\Release\...\config.ini` 的当前值：`SwipeStartDip=8`、`SwipeThresholdDip=18`、`HorizontalThresholdDip=16`、`HandoffLockMs=40`、`SettingsLongPressMs=500`、`BarWidthDip=120`、`BarHeightDip=6`、`IdleAlpha=110`、`ActiveAlpha=255`、`FullscreenMode=hide`、`DimAlpha=40`（其余项本来一致）。
- 生成并落盘 `HomeIndicatorWinUI\config.default.ini`；`build.ps1` 每次构建都会把它复制到 `dist\HomeIndicatorWinUI\config.default.ini`（用户 `config.ini` 仍然绝不覆盖）。
- 程序启动仍会调用 `WriteDefaultsIfMissing` 按 `new Config()` 刷新 `config.default.ini`，二者一致。
- 核对结果：用户实配 51 个键 vs 新默认 53 个键（多出 `[eco] mode` 与 `[startup] first_run`），**逐键对比差异 0 处**。
- “逐项重置”：绑定的 `DefaultBinding()` 仍指向 `minimize / taskview / win_shift_s / alt_tab_prev / alt_tab_next`，与用户当前绑定一致。
- “全部重置”：`new Config()` 即新出厂默认；重置后 `EcoQosMode` 回到 `desktop`，与本次要求一致。
- 用户当前 `config.ini` **未改动**（只读比对，没有写回）。

## 三十八、底线复核

- 没有新增托盘之外的入口：`--settings` 是既有入口，`--autostart` 只用于静默启动、不打开窗口。
- 托盘代码保持原样：平板模式不再 `Remove()`，进入平板时 `tray=kept`，图标在溢出区可见（见 32.3/32.4 的更正）。

## 三十九、任务管理器里看不到效率模式：真实原因与修复（2026-11-06 22:10–22:30）

用户反馈“没看到在任务管理器里实现了效率模式”。这一轮**以任务管理器实际显示为准**，再用 `GetProcessInformation(ProcessPowerThrottling)` 从外部进程读回对照，最后定位到两个独立原因。

### 39.1 读回与显示对照（同一时刻）

外部探针（`OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` + `GetProcessInformation`，读的是目标进程，不是自报）：

```
pid=22404 name=HomeIndicatorWinUI
probe: ok version=1 controlMask=0x1 stateMask=0x1 executionSpeed=True err=0
任务管理器：状态列空白，没有叶子
```

也就是说：**读回是 1，任务管理器却不显示**——两者看的不是同一个判据。

### 39.2 排除掉的可能

| 猜测 | 实测 | 结论 |
|---|---|---|
| 状态列被隐藏 | 本机状态列默认就在（Edge、WebView2 行有绿叶） | 不是列的问题 |
| 进程有可见窗口被系统忽略 | `ShowWindow(SW_HIDE)` 隐藏全部窗口后等 3 s，仍无叶子 | 不是前台/可见窗口 |
| 需要同时设 `IGNORE_TIMER_RESOLUTION` | `ControlMask=StateMask=0x3`、`0x5` 分别试过，均无叶子 | 只加这个位不够 |
| 线程级豁免把进程显示压掉 | UI 线程 `throttled=False`，但其它线程继承进程级；且整进程状态读回始终是 1 | 不是线程豁免 |
| 提权/完整性级别差异 | 应用与任务管理器同为用户态；任务管理器为 High IL 也能读中等 IL 进程 | 不是权限 |
| 交互导致频繁翻转 | 进程静止 20 分钟无交互，读回一直是 1；翻转只发生在指针按下/拖动/动画 | 不是“正好看到关的时刻” |

### 39.3 真正的判据：EcoQoS **加上** 进程基优先级 Idle

对照数据：本机显示绿叶的 Edge/WebView2 后台进程，都是 `controlMask=stateMask=0x5` **且** `PriorityClass=Idle`（基优先级 4）。我们的进程是 `0x5` + `Normal`（8）。

于是做了正向/反向两组对照：

| 目标进程状态 | 任务管理器状态列 |
|---|---|
| `0x5` + `Normal` | 空白 |
| `0x5` + `Idle` | **“效率模式” + 绿色双叶**（[eco_taskmgr_restore2.png](artifacts/eco_taskmgr_restore2.png)） |
| 再改回 `0x5` + `Normal` | 叶子立即消失（[eco_taskmgr_normal_again.png](artifacts/eco_taskmgr_normal_again.png)） |

这与 Microsoft 对“任务管理器效率模式”的描述一致：它**降低目标进程基优先级并设置 EcoQoS**，两个动作是一组。任务管理器的绿叶只认这组完整状态。

另外，在应用侧还发现一个更前置的原因：本机 `TABLET probe ... mode=tablet`，而默认配置是 `[eco] mode=desktop`，所以**默认根本没有启用**（`ECO process=off reason=scope_off`）。用户在平板形态下用默认范围，任务管理器当然什么都看不到。

### 39.4 修复

`EcoQos.SetProcessThrottle(on)` 改为成组操作：

```csharp
if (on) {
    SetPriorityClass(proc, IDLE_PRIORITY_CLASS);          // 任务管理器判据之一
    SetThreadPriority(GetCurrentThread(), TIME_CRITICAL); // 调用线程=UI 线程，避免 Idle 拖慢输入
}
// ControlMask = StateMask = EXECUTION_SPEED | IGNORE_TIMER_RESOLUTION (0x5)
if (!on) {
    SetPriorityClass(proc, NORMAL_PRIORITY_CLASS);
    SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_NORMAL);
}
```

- 关闭（交互开始）时同时恢复 Normal 优先级，所以拖动/动画期间不会以 Idle 调度。
- 状态卡改成读回两个条件：`EcoQos.IsProcessPriorityIdle()` + `ExecutionSpeed` 位。
- 新增日志字段：`ECO process=on reason=idle_resume priority=idle ui_thread_exempt=true`。

实测（临时副本，`mode=always`）：

```
ECO process=on reason=idle_resume priority=idle ui_thread_exempt=true
ECO status 开启（EcoQoS=1，进程优先级=低；UI/手势线程已豁免）
```

任务管理器实拍：[eco_taskmgr_fixed.png](artifacts/eco_taskmgr_fixed.png) —— `Surface(TM) 小白条` 行“状态”列显示 **效率模式 + 绿色双叶**。

### 39.5 用户怎么自己确认

1. 任务管理器 → 进程 → 确认“状态”列可见（被关掉的话：右键表头 → 选择列 → 勾选“状态”；不是可选的“效率模式”列）。
2. 找到 `Surface(TM) 小白条`。静止 1～2 秒后状态列应为 **“效率模式” + 绿叶**。
3. 若显示“不适用（平板模式；当前范围：仅桌面模式）”：设置 → 行为 → 效率模式 → 范围改 **“始终开启”**（平板形态下默认范围是“仅桌面模式”，本来就不启用）。
4. 点一下条带再回来看：按下/拖动后 1.5 s 内叶子会消失（交互临时退出），之后自动恢复——这是设计行为，不是故障。

### 39.6 代价与边界

- 进程基优先级 Idle 只作用于空闲期；UI 线程同时提到 `TIME_CRITICAL`，指针、手势、动画的处理线程不会被 Idle 拖住；一旦有交互立刻整体恢复正常优先级。
- `IGNORE_TIMER_RESOLUTION` 只影响该进程自己的计时器分辨率请求，对本应用无副作用。
- 任务管理器的显示随当前状态实时变化：交互中看不到叶子属正常现象；静止时稳定可见。
- 未验证：不同 Windows 11 版本（22H2/23H2/24H2）对“EcoQoS + Idle”判据的实现是否完全一致；本次结论基于本机实测。

## 四十、MSI 打包（0.0.1 Beta 1，2026-11-06）

### 40.1 版本口径

| 位置 | 值 |
| --- | --- |
| MSI `ProductVersion` | `0.0.1`（Windows Installer 只接受三段数字） |
| MSI `ProductName` / ARP 显示名 | `Surface(TM) 小白条 Beta 1` |
| 程序集版本 | `0.0.1.0` |
| 文件版本 | `0.0.1.0` |
| 信息版本 / 关于页 / 日志横幅 | `0.0.1 Beta 1` |
| 展示名 | `Surface(TM) 小白条 Beta 1` |

这样不会出现“安装包装 0.0.1、关于页写别的”的错位：exe 的 FileVersion 为 `0.0.1.0`，ProductVersion 为 `0.0.1 Beta 1`，与 MSI 的 `0.0.1` 同源。

### 40.2 构建方式与可重复性

- 工具：WiX **5.0.2**，随仓库放在 `installer/tools/wix.exe`（`dotnet tool install wix --version 5.0.2 --tool-path installer/tools`）。
  - 未用全局 WiX 7：v7 构建前强制接受 OSMF EULA（`error WIX7015`），不适合做无人值守/可重复构建。
- 脚本：`installer/build-msi.ps1`（UTF-8 BOM；PowerShell 5.1）。
- 重复构建一致性：
  - `UpgradeCode` 固定 `{B5C1B9E2-7B8F-4D3E-9C1A-2F4A6E8D0C31}`；
  - `ProductCode` 由 `版本号` 哈希生成，同一版本重复构建不变；
  - 每个文件/目录的 Component GUID / Id 由相对路径哈希生成；
  - 文件清单排除 `config.ini` 与 `logs\`，其余整份 self-contained 发布目录（327 个文件、89 个目录，约 137.8 MB）打进 CAB。
- 产物：`dist\SurfaceXiaoBaiTiao-0.0.1-beta1-x64.msi`（约 42.99 MB）。

### 40.3 安装范围与目录

- `ALLUSERS=2` + `MSIINSTALLPERUSER=1`，`Scope=perUser`：当前用户安装，不写 Program Files，不弹 UAC。
  - 实测从 **Medium 完整性**（`Mandatory Label\Medium`，Administrators deny-only）的普通会话执行 `msiexec /i ... /qn`，退出码 0，未提权。
- 安装目录：`%LOCALAPPDATA%\Programs\SurfaceHomeIndicator`。
- 开始菜单：`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Surface(TM) 小白条\Surface(TM) 小白条 Beta 1.lnk`。
- **不做桌面快捷方式**（实测桌面无同名 .lnk）。

### 40.4 ARP 显示内容

`DisplayName = Surface(TM) 小白条 Beta 1`，`DisplayVersion = 0.0.1`，`Publisher = Surface XiaoBaiTiao`，`Comments`：

```
Surface(TM) 小白条 Beta 1 0.0.1 · 构建 2026-11-06 · 当前用户安装 · 卸载保留 config.ini · 安装会关闭旧实例并把自启改指新位置
```

说明：本机用 `/qn` 或 `/qb` 安装时，Windows Installer 把整个执行序列放在服务端（SYSTEM）跑，ARP 条目落在 `HKLM\...\Uninstall\{ProductCode}`；但产品注册在 `HKLM\...\Installer\UserData\S-1-5-21-...-1001\Products\...`（当前用户 SID），卸载在普通权限下即可完成，属于当前用户安装。

### 40.5 Beta 1 标记出现的位置

1. MSI SummaryInformation 标题/描述；
2. MSI `ProductName`；
3. ARP `DisplayName`；
4. ARP `Comments`（含构建日期）；
5. 开始菜单快捷方式名称与描述；
6. exe 文件属性：`ProductName` / `FileDescription` = `Surface(TM) 小白条 Beta 1`，`ProductVersion` = `0.0.1 Beta 1`；
7. 小白条窗口标题：`Surface(TM) 小白条 Beta 1`；
8. 设置窗口标题：`Surface(TM) 小白条 Beta 1 设置`；
9. 关于页标题与版本行：`Surface(TM) 小白条 Beta 1` / `版本 0.0.1 Beta 1 · WinUI 3`；
10. 日志首行：`===== Surface(TM) 小白条 0.0.1 Beta 1 ===== SESSION START ...`。

### 40.6 旧实例 / 旧目录共存处理

- 安装开始时（`InstallValidate` 之前）执行 `taskkill /IM HomeIndicatorWinUI.exe /F`，结束手动放的旧 exe，避免文件被占用或两份同时抢热键。
- 安装前用 `RegistrySearch` 探测 `HKCU\...\Run\SurfaceXiaoBaiTiao`；若存在，安装后用 `reg add` 把值改指 `"<安装目录>\HomeIndicatorWinUI.exe" --autostart`，保留用户的“开/关”选择，避免重启后旧目录的 exe 抢先启动。
- 应用本身已有单实例互斥量（`Local\IpadosHomeIndicatorWinUI`），第二个实例静默退出，不会抢热键。
- 提示方式：ARP `Comments` 明示“安装会关闭旧实例并把自启改指新位置”；`/qn` 静默安装不弹模态框（Windows Installer 限制），交互安装同样以 ARP 说明为准。

### 40.7 卸载行为（实测）

验证步骤：预置 `HKCU\Run` 与 `StartupApproved` 值 + 运行中的应用 + 用户 `config.ini`，执行 `msiexec /x {1CC35FDB-C13C-08BD-96F1-498ACBB10939} /qn`：

- 运行中的实例被结束；
- 程序文件全部删除（327 个文件）；
- 开始菜单目录与快捷方式删除；
- `HKCU\...\Run\SurfaceXiaoBaiTiao` 删除；
- `HKCU\...\StartupApproved\Run\SurfaceXiaoBaiTiao` 删除；
- ARP 条目删除；
- **`config.ini` 保留**（安装目录里只剩它和 `logs\`）；
- 卸载提示：关于页已写入“卸载会删除程序文件与快捷方式，但保留 config.ini（你的设置）”，ARP `Comments` 同样注明。

### 40.8 验证记录

```
msiexec /i SurfaceXiaoBaiTiao-0.0.1-beta1-x64.msi /qn   -> ExitCode 0（Medium IL，无 UAC）
安装目录文件数 327，config.default.ini 存在
FileVersion 0.0.1.0 / ProductVersion 0.0.1 Beta 1
ARP: Surface(TM) 小白条 Beta 1 | 0.0.1 | Comments 含 Beta 1 + 构建 2026-11-06
开始菜单快捷方式存在；桌面快捷方式不存在
运行安装后的 exe：窗口标题 = Surface(TM) 小白条 Beta 1
日志首行 = ===== Surface(TM) 小白条 0.0.1 Beta 1 =====
旧实例（dist 目录）安装时被 taskkill；Run 值被改指 LOCALAPPDATA 新路径
msiexec /x ... /qn -> ExitCode 0，文件/快捷方式/Run/StartupApproved/ARP 全部清除，config.ini 保留
```

测试后已删除本机测试安装目录（含测试生成的 `config.ini` 与日志）；项目自用的 `bin\Release` 实例已重新启动。注意：Beta 1 的 per-machine ARP 注册仍有残留（不是本轮产生），清理步骤见 §41.6 第 0 条。

---

## 四十一、0.0.2 Beta 2：假死自愈与重新打包（2026-11-06 夜）

> §40 的 Beta 1 记录保留为历史。本节所有结论都以本轮重新构建的产物为准。

### 41.1 版本号同步

| 位置 | 值 |
| --- | --- |
| csproj `Version` | `0.0.2` |
| `AssemblyVersion` / `FileVersion` | `0.0.2.0` |
| `InformationalVersion` | `0.0.2 Beta 2` |
| exe 的 `ProductName` / `FileDescription` | `Surface(TM) 小白条 Beta 2` |
| 小白条窗口标题 | `Surface(TM) 小白条 Beta 2` |
| 设置窗口标题 | `Surface(TM) 小白条 Beta 2 设置` |
| 关于页标题 / 版本行 | `Surface(TM) 小白条 Beta 2` / `版本 0.0.2 Beta 2 · WinUI 3` |
| 日志首行 | `===== Surface(TM) 小白条 0.0.2 Beta 2 ===== SESSION START ...` |
| MSI `ProductName` | `Surface(TM) 小白条 Beta 2` |
| MSI `ProductVersion` | `0.0.2` |
| MSI `SummaryInformation/Description` | `Surface(TM) 小白条 Beta 2 0.0.2 (build 2026-11-06)` |
| ARP `Comments` | `Surface(TM) 小白条 Beta 2 0.0.2 · 构建 2026-11-06 · ...` |
| 开始菜单快捷方式显示名 | `Surface(TM) 小白条 Beta 2` |
| 测试工具里按标题找窗口的字符串 | 同步为 `Beta 2` |

实测 exe 文件属性（`dist\HomeIndicatorWinUI\HomeIndicatorWinUI.exe`）：

```
FileVersion     : 0.0.2.0
ProductVersion  : 0.0.2 Beta 2
ProductName     : Surface(TM) 小白条 Beta 2
FileDescription : Surface(TM) 小白条 Beta 2
```

### 41.2 假死自愈（Watchdog）

设计：

- **心跳**：UI 线程上的 `DispatcherTimer` 每 2000 ms 调一次 `Watchdog.Beat()`。心跳只由 UI 线程写，因此“心跳停了”等价于“UI 线程卡住了”。
- **判活**：独立后台线程每 2000 ms 读一次心跳；超过 `timeout_ms`（默认 12000，配置范围 5000–60000）没更新即判定假死。
- **留证**：判定时写 `logs\watchdog.log`，包含 `stuck_ms`（卡了多久）、`activity`（卡住时在做什么：`startup` / `手势进行中` / `设置面板` / `空闲` / `退出`）、`timeout_ms`、`pid`。
- **重启防抖**：每次重启前把 `Environment.TickCount64` 写进 `logs\watchdog-restarts.log`；5 分钟窗口内已有 ≥3 次则**不再重启**，写 `HANG give_up` 后退出（退出码 1）；启动时也会先检查该文件，已进入循环则本次直接不开启判活。
- **重启方式**：不使用会弹窗/抢焦点的 ShellExecute，而是用自身路径起一个“重启代理” `--restart-after <pid>`，代理最多等旧进程 15 秒退出（释放单实例互斥体），再以 `--restarted` 启动真正的应用。
- **`--restarted`**：不弹首次运行设置面板；若 `first_run` 标记还悬着，直接落地，避免重启循环里反复弹窗。配置从 `config.ini` 重新加载，重启后设置不变。
- **关闭方式**：设置 → 行为 → “长时间无响应时自动重启”开关；阈值可选 10/12/15 秒；`[watchdog] enabled / timeout_ms` 也会持久化。`ExitApp` 会先 `Watchdog.Stop()`，避免正常退出被误判。

配置文件新增：

```ini
[watchdog]
enabled=true
timeout_ms=12000
```

纯逻辑自测（不建窗口、不注入输入、不抢焦点）：

```
PASS fresh_not_hung@5000
PASS beat_keeps_alive
PASS after_beat_not_hung
PASS hung_after_timeout
PASS stuck_ms
PASS min_timeout_guard
SELFTEST RESULT: PASS
```

命令：`HomeIndicatorWinUI.exe --watchdog-selftest <输出文件>`。

**未做**：真实“卡死 UI 线程 → 被判活 → 自动重启”的端到端验证。按今晚的约束，不做任何注入输入/挂起线程/抢前台的操作，这一项列入 41.6 的“待用户在场”清单。

### 41.3 包内是 self-contained，不是框架依赖

0.0.1 Beta 1 是 framework-dependent（没有 `coreclr.dll`/`hostfxr.dll`，`runtimeconfig.json` 里是 `framework`）。0.0.2 Beta 2 已改为 self-contained，证据来自 MSI 的 `File` 表（直接查询 MSI 数据库，不是看源码目录）：

| File 表条目 | 大小 / 版本 |
| --- | --- |
| `coreclr.dll` | 4,797,264 B，文件版本 `9.0.2126.50404` |
| `hostfxr.dll` | 374,096 B，文件版本 `9.0.2126.50404` |
| `System.Private.CoreLib.dll`（短名+长名形式） | 在包内 |
| `HomeIndicatorWinUI.runtimeconfig.json`（短名+长名形式） | 在包内 |
| `Microsoft.Windows.SDK.NET.dll`（短名+长名形式） | 在包内 |
| `Microsoft.WindowsAppRuntime.Bootstrap.dll` 等 | 在包内（Windows App SDK 也是 self-contained） |

打包进 MSI 的 `runtimeconfig.json` 内容：

```json
"runtimeOptions": {
  "tfm": "net9.0",
  "includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "9.0.21" } ]
}
```

`includedFrameworks` 表示运行时随包携带；缺 .NET 的机器不会再“起不来”。

体积构成：

- MSI：`dist\SurfaceXiaoBaiTiao-0.0.2-beta2-x64.msi`，71,974,795 B（≈68.64 MiB），构建于 2026-11-07 00:59:39
- 发布目录里的 `HomeIndicatorWinUI.exe` / `.dll` 构建于 2026-11-07 00:58:08
- 解包后：511 个文件 / 89 个目录 / 212.2 MB
- 大头仍是 `Microsoft.Windows.SDK.NET.dll`、`onnxruntime.dll`、`DirectML.dll` 与 .NET 运行时本身；这是 WinUI 3 + Windows App SDK self-contained 的固定成本。

> 说明：曾尝试用 `msiexec /a` 做管理安装解包来逐文件复核，返回 1603 且进程无响应，已终止；该操作不会写注册表/快捷方式，也不构成安装。最终改用 MSI `File` 表取证。

### 41.4 升级路径（0.0.1 Beta 1 → 0.0.2 Beta 2）静态校验

直接查询两个 MSI 的数据库：

| 项 | 0.0.1 Beta 1 | 0.0.2 Beta 2 |
| --- | --- | --- |
| `UpgradeCode` | `{B5C1B9E2-7B8F-4D3E-9C1A-2F4A6E8D0C31}` | 同左 |
| `ProductCode` | `{1CC35FDB-C13C-08BD-96F1-498ACBB10939}` | `{FFBFA73F-B261-2E70-2B11-C631782ACCA2}` |
| `ProductVersion` | `0.0.1` | `0.0.2` |

`Upgrade` 表（WiX `MajorUpgrade` 生成）：

```
{B5C1B9E2-...} | VersionMin=""     | VersionMax="0.0.2" | Attributes=1 | WIX_UPGRADE_DETECTED
{B5C1B9E2-...} | VersionMin="0.0.2"| VersionMax=""      | Attributes=2 | WIX_DOWNGRADE_DETECTED
```

即：同 UpgradeCode、不同 ProductCode、新版本覆盖旧版本范围 → 安装 0.0.2 时旧 0.0.1 被移除，ARP 里只保留一条。

其它静态事实：

- **config.ini 不进 MSI**：`build-msi.ps1` 在收集文件时排除了 `config.ini` 和 `logs\`。因此升级/卸载都不会删用户配置，首次运行由程序自己生成。
- **升级前结束旧实例**：`CA_KillOldInstance`（`taskkill /IM HomeIndicatorWinUI.exe /F`）排在 `InstallValidate` 之前（序号 1399）。
- **自启项改指新路径**：`CA_RepointRunKey` 在 `InstallFiles` 之后执行，条件 `LEGACY_RUN_COMMAND`（安装前用 RegistrySearch 探测到旧 `HKCU\...\Run\SurfaceXiaoBaiTiao` 才执行），把值改为 `"<新安装目录>\HomeIndicatorWinUI.exe" --autostart`，保留用户原来的开/关选择。
- **卸载清理**：`CA_RemoveRunKey` / `CA_RemoveStartupApproved` 在 `RemoveFiles` 之后执行，条件 `REMOVE~="ALL"`。

**升级是否自动启动**：本轮改为**会**自动启动。`CA_LaunchApp` 在 `InstallFinalize` 之后（序号 6601），条件 `NOT Installed`，`Execute="immediate"`、`Return="asyncNoWait"`：

- 首次安装：`Installed=false` → 拉起；
- 从 0.0.1 升级：新 ProductCode 尚未安装，`Installed=false` → 拉起（旧实例已在 1399 被结束，不会出现两份）；
- 维护/修复、卸载：`Installed=true` → 不拉起。

理由：升级流程本来就会杀掉旧实例，如果装完不恢复，用户会看到小白条“消失”，误以为升级失败；而 `InstallFinalize` 之后所有文件（含 self-contained 运行时）都已落盘，此时拉起不会与 `RemoveExistingProducts` 抢文件。安装是 per-user（`ALLUSERS=2` + `MSIINSTALLPERUSER=1`），拉起的是当前用户、Medium 完整性级别，不需要 UAC。

### 41.5 本轮改动清单

- 新增 `Watchdog.cs`：`WatchdogCore`（可注入时钟的纯逻辑）+ `Watchdog`（心跳、判活线程、重启、防抖、自测）。
- `Program.cs`：`--watchdog-selftest`、`--restart-after`、`--restarted` 三个入口，均在 `Application.Start` 之前处理，不创建窗口。
- `AppHost.cs`：接入心跳定时器与判活；`--restarted` 抑制首次运行面板；启动/重配时处理启用状态；`ExitApp` 停止判活；关键路径写入 `Activity`。
- `Config.cs`：新增 `[watchdog] enabled / timeout_ms`，默认 12000，范围夹紧到 5000–60000。
- `config.default.ini`：补上 `[watchdog]`、`[behavior] allow_elevation`，并把 `[eco]` 更新为当前的四开关 + `mode=off`。
- `SettingsWindow`：新增“假死自愈”分组（开关、阈值、当前状态），About/标题同步 Beta 2。
- `IndicatorWindow`：指针按下/抬起/捕获丢失时更新 `Activity`，标题同步 Beta 2。
- 版本号：csproj、标题、关于页、日志横幅、MSI 参数、快捷方式、测试工具标题全部改为 `0.0.2 / Beta 2`。
- 构建：`build.ps1` 0 警告 0 错误；发布目录 511 文件 / 212.2 MB；MSI 重建成功。

### 41.6 待用户在场时执行（今晚明确未做）

以下项目都需要真实安装、真实输入或真实提权，按约束今晚一项都没有执行：

0. **先清理残留的 0.0.1（重要）**：本机 `HKLM\...\Uninstall` 下存在 `Surface(TM) 小白条 Beta 1 / 0.0.1`，`ProductState=5`（确实注册为已安装，缓存包 `C:\WINDOWS\Installer\d575d46.msi`），但 `InstallLocation` 为空。这是本轮之前（早期测试）留下的 per-machine 安装，不是今晚产生的。因为它是 per-machine，而 0.0.2 是 per-user（`ALLUSERS=2` + `MSIINSTALLPERUSER=1`），`FindRelatedProducts` 在 per-user 上下文里很可能发现不了它，直接装 0.0.2 会留下两条 ARP 记录。明早先用管理员权限执行 `msiexec /x {1CC35FDB-C13C-08BD-96F1-498ACBB10939}` 清掉它，再做升级验证。

1. **安装 0.0.2（干净机/干净用户）**：`msiexec /i ... /qn` → 退出码 0、安装目录、开始菜单快捷方式、ARP 一条、无 UAC、安装完自动启动、日志首行为 `0.0.2 Beta 2`。
2. **覆盖升级 0.0.1 → 0.0.2**：先安装 0.0.1（旧 exe 写 `HKCU\Run` + `config.ini`），再安装 0.0.2；核对 ARP 只剩一条、`config.ini` 内容未丢、Run 值指向新目录、旧进程被结束、安装结束后新实例已启动。
3. **卸载**：确认程序文件、开始菜单快捷方式、`HKCU\...\Run`、`StartupApproved`、ARP 全部清除，`config.ini` 与 `logs\` 保留。
4. **托盘连点 10 次**：窗口数保持 1；再从另一个路径启动第二个 exe，确认它把设置请求转交给已有实例后退出。
5. **真实手势**：上滑到顶只产生一个动作；短滑、长按、横滑都不出现二次动作；看 `GESTURE adjudicate` / `SECOND_ACTION_BLOCKED` 日志。
6. **UAC 提权助手**：对管理员身份运行的任务管理器执行最小化，确认弹一次 UAC、成功最小化、日志含 `ELEVATE` 与 `via elevated helper`；取消 UAC 时有明确提示。
7. **假死自愈端到端**：在用户在场、允许手动操作的前提下，用调试器/工具挂起 UI 线程 12 秒以上，确认写出 `HANG detected stuck_ms≈... activity=...`、进程被结束、`--restart-after` 拉起新实例、不弹首次运行面板；再验证 5 分钟内 3 次后停手。
8. **那台 Surface Pro 11（Intel / 25H2）**：读取外观诊断（透明效果、DWM、backdrop 回读、DPI、显卡），确认是否仍不透明/卡顿；若远程无法读取，报告里继续保持“无法验证”，不预设原因。
9. **降级外观确认**：按用户要求不再新增截图；用设置页“外观诊断”的文本结果与日志复核圆角纯色降级是否生效。

### 41.7 今晚未触碰的系统动作

- 未执行任何 MSI 安装/卸载/修复；
- 未弹 UAC、未启动提权助手；
- 未注入指针/键盘、未模拟点击、未抢前台、未移动窗口、未截屏；
- 只做了：代码修改、`dotnet build`、发布文件复制、MSI 构建、MSI 数据库只读查询、`--watchdog-selftest`（纯逻辑，不建窗口）。

