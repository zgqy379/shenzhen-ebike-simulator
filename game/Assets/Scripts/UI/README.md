# SZDQ.UI —— HUD 与界面

**职责**：界面**数据层**——HUD 要显示什么、从哪来、怎么裁剪。**本轮不接管 M0 的绘制。**

## 入口类型

| 类型 | 说明 |
| --- | --- |
| `HudSnapshot` | 数据快照：速度 / 限速 / 倾角 / 电量 / 里程 / AI 计数 / FPS。纯数据，可直接进单测。 |
| `IHudSnapshotSource` | 数据源接口：谁能产出一份快照。 |
| `HudSnapshotEvent` | 快照事件（struct）：订阅者可以是 HUD 呈现器、自动化测试或遥测。 |
| `IHudPresenter` | 呈现接口：把快照变成屏幕上的东西。 |
| `HudOptions` | 显示项开关：**由 UI 配置的 `elements[]` 推导**（`GaugeSpeed` → 速度、`BatteryArc` → 电量），没有 UI 配置时默认全开。 |
| `HudPresenterRouter` | 呈现路由：按 `HudOptions`（显示项开关）裁剪快照后分发；`Filter` 是静态方法，可单测。 |

## 依赖

```
SZDQ.UI → SZDQ.Config   （HudOptions 从 UI 类别的 elements[] 推导）
```

## 为什么 asmdef 里没有 M0Hud

`SZDQ.UI` 是 asmdef 程序集，**不能引用预定义程序集**（Assembly-CSharp），
而 `M0Hud` / `RiderController` / `M0TrafficPool` 都在 Assembly-CSharp。
所以做法是「**接口在 UI 程序集，实现在胶水层**」：

```
game/Assets/Scripts/Runtime/M0HudSnapshotSource.cs   ← 实现 IHudSnapshotSource（Assembly-CSharp）
```

## 当前边界

- **不改 `M0Hud`**（另一条分支正在改它）：它自己用 OnGUI 画 HUD，
  新写一个叠加层会与它重复显示同一批数字。
  本轮只把同样的数据整理成快照，供将来的 HUD 框架、自动化测试或遥测使用。
- `IHudPresenter` **没有默认实现**：呈现方式等 UI 框架定稿后再做。
- 显示项开关**不是另造的字段**，而是读 UI 类别里 `elements[]` 的元素 id
  （真实 schema 见 主目录 `game/Assets/Config/UI/hud.ride.json`）：
  `GaugeSpeed` → `ShowSpeed`、`BatteryArc` → `ShowBattery`；
  `TimeChip` / `EventBanner` / `Minimap` 等还没有对应快照字段，本轮不接。
  裁剪逻辑在 `HudPresenterRouter.Filter`。

## HudSpec（2026-12-14 追加）

- `HudSpec`：读 `UI/hud.ride.json` 做结构校验（元素/锚点/档位/来源）、断点区间校验、跨文件一致性
  （EventBanner 同屏数/时长/danger 常驻/色条 与 `event_prompts`；Toast 2.8/4.0 与 `subtitles`）。
- **需求优先**：`VisibleFor("small")` 只返回 `GaugeSpeed` / `BatteryArc` / `TimeChip`；
  配置多出的元素进 `Conflicts`（只记录不静默删）。中屏含小地图与事件提示；大屏完整。
- 已知冲突：小屏 tier 配了 7 个元素（与需求 5.6 不一致）；`bottom-center` 与 `top-right` 多元素无叠放顺序；
  `PhotoEntry` 属 W7 待拍板（`Pending`）。
- 验证：`dotnet run --project game/Tools/ui-selftest/UiSelfCheck.csproj`，产物 `game/Logs/m1-ui-checks.json`。
