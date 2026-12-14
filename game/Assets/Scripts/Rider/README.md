# SZDQ.Rider —— 主角手感模型（需求 5.3）

**职责**：六参数（最高速度、0→20 加速、20 km/h 干地刹车距离、最小转弯半径、车身最大倾角、轻微剐蹭硬直）+ 电量消耗的
纯 C# 模型，以及脚本化手感测量。引擎侧只做输入/位姿映射，不另写物理。

## 数据来源

| 来源 | 用途 |
| --- | --- |
| `Config/Tuning/handfeel.json` 的 `items` | 7 条需求锚点（25 km/h、4.5 s、3.2 m、1.8 m、18°、0.6 s、1%/100 m） |
| 同文件 `derived` | `accelMps2`、`brakeDecelMps2Dry`（由锚点推导，缺失时按同公式补） |
| 同文件 `assumptions` | 转弯半径速度系数、车轮半径、滑行阻力（待引擎实测） |
| 同文件 `acceptanceThresholds` | 验收容差（验收标准 2.5）：加速 ±15%、刹车 ±15%、转弯 ±10%、倾角 ±2°、雨天倍率 ±0.1 |

## 口径

1. **25 km/h 硬上限**：任何输入下不超过（`Step` 内硬截断，测量 120 s 满油门验证峰值）。
2. **雨天刹车**：以「刹车距离倍率」实现，小雨 ×1.2、暴雨 ×1.4（`Tuning` 与需求 4.3 一致），
   等效减速度 = 干地减速度 ÷ 倍率。
3. **转弯半径**：低速（≤5 km/h）取 1.8 m；随速度线性放大（系数 0.45 为待实测假设值）。
4. **倾角**：满舵过弯 `atan(v²/(r·g))`，上限 18°。
5. **剐蹭硬直**：0.6 s 内油门/刹车无效；硬直计时用于验收「轻微剐蹭」。
6. **电量**：按里程线性，20 km/h 下 1%/100 m。

## 验证

```bash
dotnet run --project game/Tools/handfeel-selftest/HandfeelSelfCheck.csproj
```

产物：`game/Logs/m1-handfeel.json`（本地产物，不入库）；断言在 `Assets/Tests/Shared/RiderHandfeelChecks.cs`，
与 EditMode 单测共用。覆盖：加速时间、干地/小雨/暴雨刹车距离与倍率、低速与 20 km/h 转弯半径、
最大倾角、120 s 峰值速度、100 m 电量消耗、剐蹭硬直。

## 边界

- 这是**测量模型**，不是 Unity 控制器：`RiderController`（输入映射、镜头、动画、碰撞）仍属引擎侧。
- 车轮半径、滑行阻力、转弯半径系数是假设值，引擎实测后回写 `Tuning/handfeel.json`。

## 输入帧 → 手感接线（`RiderInputBinding`）

`RiderInputBinding`（纯 C#）把 `SZDQ.Input.Core.InputFrame` 接到本模型，Unity 侧只负责取帧与摆位姿。

- **直通**：`frame.Throttle` / `frame.Brake` / `|frame.Steer|` 进 `RiderDynamics.Step`；转向取绝对值，模型内部只认转向量。
- **过弯自动减速（需求 5.3）**：横向加速度上限 `a = tan(18°) × 9.81 ≈ 3.19 m/s²`；
  过弯速度上限 `v = min(25 km/h, sqrt(a × TurnRadiusAt(speed)))`；超限时补刹车 `(v−limit)/limit × 2`（截 1.0），
  同时油门清零，玩家刹车与自动刹车取大。20 km/h 满舵（半径 3.68 m）上限约 12.3 km/h；低速满舵（1.8 m）约 8.6 km/h，不触发。
- **倾角**：`DisplayLeanDeg = LeanFor(speed) × |steer|`，封顶 18°；半舵不会到满倾角。
- **雨天**：`Clear 1.0 / LightRain 1.2 / HeavyRain 1.4`，取自 `handfeel.json`。
- **剐蹭硬直**：仍由 `RiderDynamics` 内部处理，硬直 0.6 s 内油门/刹车无效。

验证：

```bash
dotnet run --project game/Tools/rider-binding-selftest/RiderBindingSelfCheck.csproj
```

断言在 `Assets/Tests/Shared/RiderBindingChecks.cs`（16 项），证据 `game/Logs/m1-rider-binding.json`（本地）。
**边界**：这是逻辑接线；引擎侧 `RiderController` 尚未改为调用本类，三维/动画/碰撞仍未验证。
