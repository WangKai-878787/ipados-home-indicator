# 省电 / 效率模式重做设计（v2，待评审）

> 结论先行：不再保留“EcoQoS 一套判据 + 动画降级另一套判据”的双轨实现。
> 重做为 **一个电源状态输入层 → 一个档位决策器 → 一套档位配置（进程 + 视觉）**。
> 默认档位由系统省电模式决定，任务栏形态、窗口焦点、桌面/平板切换都不参与。

---

## 1. 现有实现为什么必须作废

现状是两个互不相干的子系统，各自轮询、各自判据：

| 子系统 | 代码位置 | 判据 | 周期 | 动作 |
|---|---|---|---|---|
| 效率模式 | `AppHost.PollEcoQos` / `EcoQos.cs` | `EcoQosMode`（off / desktop / always）+ 电源状态 | 500 ms | 进程 EcoQoS 位 + 基优先级 |
| 视觉省电 | `AppHost.PollPower` / `IndicatorWindow.SetPowerSaver` | `!交流电 \|\| 系统省电` | 2 s | 动画 30fps、松手直接瞬移 |

具体问题：

1. **两套判据不一致**：视觉层“用电池就降级”，效率模式“电池且系统省电才开”。同一时刻两个结论可以相反。
2. **默认值是 `off`**，而机器上的 `config.ini` 还留着更老的 `mode=desktop`，所以“跟随系统”从未真正成为默认路径。
3. **任务栏形态仍然在触发重算**：`ApplyTabletMode` 末尾调用 `ReevaluateEcoQos()`。旧日志里能看到 `ECO process=on` 与 `process=off reason=scope_off` 相隔约 **200 ms**，就是形态判断把刚开的效率模式又关掉。
4. **没有事件订阅**，全靠 500 ms / 2 s 轮询。
5. **省电档会牺牲手感**：`OnRendering` 的 30fps 限制包住了整个回调，包括拖动跟随的平滑；`SetPowerSaver(true)` 还会把正在回弹的位移直接归零（`_offsetY=0`，松手瞬移）。
6. **状态不可解释**：设置页只有一句“开启/关闭”，不显示“为什么是这个档”。

---

## 2. 目标与非目标

### 目标
- 默认跟随 Windows 省电模式（battery saver），进入省电才启用效率模式。
- 退出省电、或接通交流电，自动回正常调度。
- 至少四档，档位之间有可测量的差别。
- 任何档位下拖动/手势/松手回弹不被节流。
- 设置页一眼看出：当前档位、判定依据、实际读回值。
- 日志可回看“何时、因为什么、从哪档到哪档”。

### 非目标
- 不根据任务栏形态、窗口焦点、是否平板、是否全屏来决定档位。
- 不做注入输入、截屏、模拟点击的自动化验证。
- 不弹 UAC。

---

## 3. 档位定义（四档）

档位是“节流配置”，触发条件由第 4 节决定。T1 是默认自动档。

| 维度 | **T0 正常** | **T1 跟随系统省电** | **T2 强制省电** | **T3 极省** |
|---|---|---|---|---|
| 触发 | 交流电 / 省电关 / 读取失败 | 系统省电=开 且 非交流电 | 用户手动指定 | 用户手动指定；或可选的电量阈值 |
| 进程 EcoQoS 位 | `0x0`（只清我们自己设过的） | `0x1` EXECUTION_SPEED | `0x5` EXECUTION_SPEED + IGNORE_TIMER_RESOLUTION | `0x5` 同上 |
| 进程基优先级 | 启动时快照（通常 Normal `0x20`） | Below Normal `0x4000` | Below Normal `0x4000` | Idle `0x40` |
| UI 线程节流位 | `0`（永久豁免） | `0` | `0` | `0` |
| UI 线程优先级 | Normal | Normal | Normal | Normal |
| 拖动 / 手势 | 不节流 | 不节流 | 不节流 | 不节流 |
| 动画帧率上限 | 不限制 | 60 fps | 30 fps | 15 fps，确认反馈可改为瞬时 |
| 松手吸附 | 完整缓动 | 完整缓动 | 完整缓动 | 完整缓动 |
| 静止渲染 | 已有逻辑：摘掉 `CompositionTarget.Rendering` | 同左 | 同左 | 同左 |
| 自适应取色采样 | 250 ms | 500 ms | 1000 ms | 2000 ms |
| 电源兜底轮询 | 10 s | 5 s | 10 s | 30 s |
| 日志 | 档位切换 + PERF | 档位切换 | 档位切换 + 每分钟摘要 | 只记档位切换，关闭 PERF |
| 交互保护门 | 不需要 | 600 ms | 800 ms | 1200 ms |

补充说明：

- **T1 不用 Idle 优先级**。Idle 进程最容易被调度器饿死，是之前“卡顿”报告的最大嫌疑。T1/T2 用 Below Normal；只有用户显式选 T3 才降到 Idle。
- **T1 只写 EXECUTION_SPEED，不写 IGNORE_TIMER_RESOLUTION**。后者会影响计时器精度，对 120Hz 的位移平滑不友好。
- **T3 的 15fps 只作用于淡入淡出、确认脉冲这类装饰动画**；拖动跟随和松手缓动走独立路径，不经过帧率限制器。
- 档位切换只改变“上限”，不会强制把当前动画瞬间结束。

---

## 4. 触发与优先级表

所有输入先合成一个 `PowerSnapshot`：`SaverOn`、`OnAc`、`BatteryPercent`、`Readable`、`Source`（notify / poll / startup / manual）。

### 4.1 决策优先级（从上到下，先命中先返回）

| 顺序 | 条件 | 结果档位 | reason 代码 |
|---|---|---|---|
| 1 | 用户手动 = 极省 | T3 | `manual_extreme` |
| 2 | 用户手动 = 强制省电 | T2 | `manual_forced` |
| 3 | 用户手动 = 正常（关闭省电） | T0 | `manual_off` |
| 4 | 自动 + 电源状态不可读（`ACLineStatus=255` 或 API 失败） | T0 | `power_unreadable` |
| 5 | 自动 + 交流电（`ACLineStatus=1`） | T0 | `ac_connected` |
| 6 | 自动 + 系统省电开（`SystemStatusFlag & 1`） | T1 | `saver_on` |
| 7 | 自动 + 系统省电关 | T0 | `saver_off` |
| 8 | 自动 + 电量 ≤ 阈值且用户启用了“低电进极省”（默认关闭） | T3 | `battery_threshold` |

**交流电优先于省电标志**：满足你要求的“接通电源即恢复普通调度”。即使某些机器在插电时仍保留 `SystemStatusFlag=1`，也回 T0。

### 4.2 不参与决策的输入

- 任务栏形态（桌面 / 平板 / 精简 / 触控放大）
- 窗口是否失焦、是否全屏、是否置顶
- 设置面板是否打开
- 前台应用是谁

`ApplyTabletMode` 里的 `ReevaluateEcoQos()` 删除。

### 4.3 叠加层：交互保护门

档位不变，但在保护门内临时撤销进程级节流：

| 事件 | 动作 |
|---|---|
| `PointerPressed` | 立即 `SetProcessInformation(false)`，基优先级恢复到启动快照 |
| `DragFollow` / 动画开始 | 同上，并把保护门截止时间推到 `now + hold_ms` |
| 保护门到期 | 用一次性定时器恢复当前档位，不依赖轮询 Tick |
| 设置窗口打开 | **不触发**保护门（UI 线程本来就豁免，见第 6 节） |

---

## 5. 事件流与状态机

```
启动
 ├─ 抓取基线优先级（GetPriorityClass）
 ├─ 读一次 GetSystemPowerStatus
 ├─ 创建隐藏顶层窗口 PowerWatcher
 ├─ RegisterPowerSettingNotification(GUID_POWER_SAVING_STATUS)
 ├─ RegisterPowerSettingNotification(GUID_ACDC_POWER_SOURCE)
 └─ ResolveTier() → ApplyProfile()

事件
 ├─ WM_POWERBROADCAST / PBT_POWERSETTINGCHANGE
 │    └─ 只用来“叫醒”，不信任 payload；重新 GetSystemPowerStatus
 ├─ 兜底轮询 Tick（按档位 5–30 s）
 │    └─ 快照无变化则什么都不做
 ├─ 手动改档
 │    └─ 立即 ResolveTier()
 └─ 交互开始 / 保护门到期
      └─ Suspend / Resume，不改变档位

退出
 ├─ UnregisterPowerSettingNotification ×2
 ├─ 销毁隐藏窗口
 ├─ 清除我们设置过的 EcoQoS 位
 └─ 恢复基线优先级
```

关键实现点：

- **通知只作为触发器**。收到任一 GUID 的变化通知都重新读 `GetSystemPowerStatus()`，避免不同 Windows 版本对 `POWERBROADCAST_SETTING.Data` 解释不一致。
- **隐藏窗口代替消息专用窗口**。计划创建 0 尺寸、`WS_POPUP`、`WS_EX_TOOLWINDOW` 的不可见顶层窗口，用它接收 `WM_POWERBROADCAST`。⚠️ 推断：`HWND_MESSAGE` 消息专用窗口不保证收到电源广播，因此不走那条路。
- **一次性恢复定时器**处理保护门到期，不再靠 500 ms 轮询碰运气。
- **通知订阅失败**时降级为纯轮询，日志记一次 `PWR notify=unavailable`。

### 兜底轮询的答案

- 间隔：**T1 为 5 s**（T0 10 s、T2 10 s、T3 30 s）。
- 最坏跟上时间：**5 s**（T1 自动档）。通知正常时通常 < 1 s。
- 轮询只调用 `GetSystemPowerStatus()`，无注册表、无 WMI。

---

## 6. 手感保障机制（硬约束）

不是“通常不会卡”，而是三层硬保证：

1. **线程级永久豁免**
   启动时在 UI 线程写 `SetThreadInformation(ThreadPowerThrottling, EXECUTION_SPEED=0)`。
   这条线程承载指针事件、手势判定、Visual 动画、`SetWindowPos`。
   即使进程级 EcoQoS 开着，线程级 `0` 优先。
   每次切换档位后重新读回 `GetThreadInformation`，确认仍为 `throttled=False`。

2. **交互保护门**
   按下、拖动、动画开始立即退出进程级节流，并把基优先级恢复到启动快照。
   恢复由一次性定时器完成，T1/T2/T3 分别 600/800/1200 ms。
   保护门期间档位标签显示“T2 · 交互暂停”，不伪装成 T0。

3. **视觉层与手势层分离**
   帧率限制只作用于“装饰动画”路径；`drag || followRunning || offsetAnimating || 保护门内` 一律不限制。
   删除 `SetPowerSaver(true)` 里把 `_offsetY=0` 直接落地的逻辑，松手吸附在任何档位都完整缓动。
   手势判定不加防抖定时器，保持现有同步处理。

4. **优先级策略**
   T1/T2 不降到 Idle。只有 T3 才 Idle，且 UI 线程保持 Normal，调度器会优先于 Idle 线程。
   不使用 `TIME_CRITICAL` 作为常规手段（会抢占合成线程），仅保留为排障开关。

5. **日志不阻塞**
   沿用现有 `AppLog` 异步队列；队列满丢日志，绝不阻塞 UI 线程。

---

## 7. 可观测性

### 7.1 设置页

“省电与效率模式”卡片显示实时数据（设置窗口打开时 1 s 刷新一次，只更新文本，不重建页面）：

```
当前档位：T1 跟随系统省电
判定依据：系统省电=开 ｜ 电源=电池 65% ｜ 来源=事件通知
实际状态：EcoQoS=开启(0x1) ｜ 进程优先级=Below Normal ｜ UI 线程节流=关闭
动画上限：60 fps（拖动/回弹不受限）
最近切换：10:42:13 T0 → T1（saver_on）
```

手动覆盖放在次要位置，默认“跟随系统（推荐）”；可选“强制省电 / 极省 / 关闭省电”。用户不设置也能正常工作。

### 7.2 日志

每次档位变化一行，包含前后档、原因、输入快照、来源、读回：

```
PWR tier=T0->T1 reason=saver_on ac=0 saver=1 pct=65 source=notify eco=0x1 prio=below_normal ui_thread=0
PWR tier=T1->T0 reason=ac_connected ac=1 saver=0 pct=66 source=notify eco=0x0 prio=normal ui_thread=0
PWR hold=on reason=pointer_down tier=T1
PWR hold=off tier=T1 eco=0x1
PWR notify=unavailable fallback_poll_ms=5000
```

状态卡频繁刷新不写日志，只有变化才写。

---

## 8. 失败与降级

| 失败 | 行为 | 取舍 |
|---|---|---|
| `GetSystemPowerStatus` 失败 / `ACLineStatus=255` | 按 T0 运行，状态显示“电源不可读，按正常档” | 宁可少省电，不能卡 |
| 电源通知注册失败 | 纯轮询，T1 5 s，日志记一次 | 最坏 5 s 跟上 |
| 收到通知但读状态失败 | 保持当前档，不抖回 T0；下一次轮询纠正 | 避免瞬间抖动 |
| `SetProcessInformation` 失败 | 进程层标记不可用；视觉档照常生效 | 至少保留动画降级 |
| `SetPriorityClass` 失败 | 保留 EcoQoS 位，日志记录优先级未变 | 不阻断 |
| 通知一直不来（部分机型） | 5 s 轮询兜底 | 最坏 5 s |
| 手动档位与系统冲突 | 手动优先（见优先级表） | 用户显式选择可覆盖 |

原则：**读不到 → 正常档；手动 → 优先；视觉降级 → 永不作用于手势。**

---

## 9. 与 Windows 自身电源策略的关系

- **只叠加、不清除**。T0 只清“我们自己设过”的位（用 `_weSetThrottle` 标记），不尝试撤销 Windows 自己施加的限制。
- **恢复基线而不是硬写 Normal**。启动时保存 `GetPriorityClass()`，退出/回 T0 时恢复该值，避免覆盖系统或启动器给的优先级。
- **T1 不与系统抢调度**。系统省电已经会限制后台工作，T1 只加 EcoQoS `0x1` + Below Normal，不再叠 Idle。
- **T3 才 Idle**。这是用户显式选择，不是默认跟随。
- **任务管理器绿叶**：只有“EcoQoS + Idle”同时成立才显示。按本设计，只有 T3 可能显示绿叶，T1/T2 不保证。⚠️ 推断：这是为了手感做的取舍；以设置页读回和日志为准，不把任务管理器外观作为验收标准。
- **系统已限制时再叠一层**：EcoQoS 位是幂等的，不会重复计费；真正叠加的是动画帧率和取色频率，这部分是应用自己的开销，可控。

---

## 10. 配置与迁移

新配置段：

```ini
[power]
# auto = 跟随系统（默认）| normal | saver | extreme
tier=auto
# 交互结束后多久恢复当前档位
interaction_hold_ms=800
# 通知不可用时的兜底轮询间隔
poll_ms=5000
# 各档装饰动画帧率上限
fps_saver=60
fps_forced=30
fps_extreme=15
# >0 时，电量低于该值自动进极省；0 = 关闭
extreme_battery_pct=0
```

迁移规则：

- 旧 `[eco] mode=off|desktop|always` 一律视为历史遗留，**不再作为判据**；加载时记一行 `PWR migrate legacy_eco_mode=... -> tier=auto`。
- 旧的 `[gesture] power_saver_auto`、`[eco]` 分项排障键保留读取一个版本，但不再影响档位；设置页不再暴露“仅在桌面模式/始终开启”这种范围选择。
- 保存配置时写新的 `[power]` 段，并删除旧 `[eco] mode`。

---

## 11. 本机实测（当前，未改代码）

用 `GetSystemPowerStatus()` 直接读，未做任何注入/模拟：

```
ok=True ACLineStatus=1 BatteryFlag=0 BatteryLifePercent=65
SystemStatusFlag=0 BatteryLifeTime=-1 BatteryFullLifeTime=-1
```

| 字段 | 实际值 | 含义 |
|---|---|---|
| `ACLineStatus` | `1` | 交流电 |
| `SystemStatusFlag` | `0` | 系统省电模式关闭 |
| `BatteryLifePercent` | `65` | 65% |
| `BatteryFlag` | `0` | 未充电 / 非低电 |

其他事实：

- `HomeIndicatorWinUI` 当前**没有在运行**，所以没有进程 EcoQoS 的实时读回。
- 本机 `config.ini` 仍是 `[eco] mode=desktop`（旧范围判据）。
- 旧日志中有 `ECO process=on` → `process=off reason=scope_off` 相隔 200 ms 的记录，可直接证明“任务栏形态”判据在捣乱。

### 改完后的读回预期（验收时逐行填实测）

| 场景 | 系统省电 | 电源 | 期望档 | EcoQoS 读回 | 优先级读回 | UI 线程节流读回 |
|---|---|---|---|---|---|---|
| 插电、省电关 | 0 | 交流 | T0 | `0x0` | `Normal` | `False` |
| 电池、省电开 | 1 | 电池 | T1 | `0x1` | `Below Normal` | `False` |
| 手动强制 | – | – | T2 | `0x5` | `Below Normal` | `False` |
| 手动极省 | – | – | T3 | `0x5` | `Idle` | `False` |
| 上述任一档拖动中 | – | – | 不变 | `0x0`（临时） | 基线 | `False` |

---

## 12. 用户手动验证清单（需要你做的部分）

1. 启动新版本，打开设置 → 行为 → 省电与效率模式。
2. 确认显示：`T0 正常 / 系统省电=关 / 电源=交流电 / 来源=启动或轮询`。
3. **拔掉电源**（本机 65%，不会自动进省电）。
4. 打开 Windows「设置 → 系统 → 电源和电池 → 节能模式（省电模式）→ 立即开启」。
5. 5 秒内设置页应变为 `T1 跟随系统省电`，日志出现 `PWR tier=T0->T1 reason=saver_on`。
6. **插回电源**，5 秒内应回 `T0`，日志出现 `reason=ac_connected`。
7. 在 T1 下拖动条带、上滑、横滑、松手，确认跟手和回弹没有变粗；对比日志里的 `ptr_to_frame_avg_ms`。
8. 手动切 T2、T3 各重复一次拖动；T3 只允许装饰动画变慢，拖动和回弹不应变慢。
9. 若日志显示 `source=poll` 而不是 `notify`，说明本机不发通知，兜底仍应在 5 秒内跟上。

---

## 13. 推断与待测项（明确标注）

- ⚠️ **推断**：任务栏形态与省电无关，删除后不会影响平板下的贴合与手势。
- ⚠️ **推断**：`GUID_POWER_SAVING_STATUS` 在部分 OEM 机器上不广播，因此保留 5 s 轮询。
- ⚠️ **推断**：WinUI 合成线程会受进程级 EcoQoS 影响，但 UI 线程豁免 + 交互保护门足以覆盖拖动路径；需实测 `ptr_to_frame_*`。
- ⚠️ **推断**：Below Normal + EcoQoS 不会让任务管理器显示绿叶；只有 T3 的 Idle 组合会。
- ⚠️ **推断**：Windows 11 在插电时可能禁止手动开启省电模式，验证时需要拔电。
- ⚠️ **待测**：`IGNORE_TIMER_RESOLUTION` 对 120Hz 平滑的实际影响，T2 实测后再决定是否保留。
- ⚠️ **待测**：T3 的 15fps 是否影响“确认脉冲”的可读性。

---

## 14. 实施步骤（批准后执行）

1. 新增电源输入层：读取 `SYSTEM_POWER_STATUS`、隐藏窗口、订阅两个 GUID、兜底轮询。
2. 新增档位解析器：第 4 节优先级表 → `Tier + reason`。
3. 重写 `AppHost` 的 Eco/视觉两条轮询为单一 `PowerController`；删除 `EcoQosMode`、`ApplyTabletMode` 里的重算调用。
4. 扩展 `EcoQos.cs`：基线优先级快照、按档位写不同位组合、交互暂停/恢复、读回。
5. 改造 `IndicatorWindow`：按档位设置视觉上限；帧率限制绕开拖动/回弹；删除松手瞬移。
6. 改造设置页：去掉范围下拉，显示档位、判定依据、实际读回、最近切换；手动覆盖放次要位置。
7. 配置迁移与日志格式统一。
8. 构建，按第 11/12 节做读回和手动验证，把实测值补进本文件。

---

*本文件只是设计说明，尚未修改任何代码。*
