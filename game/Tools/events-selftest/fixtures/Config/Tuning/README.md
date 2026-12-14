# Tuning · M1 数值调参

**性质**：数据底座，只落数据，不含引擎侧接线。核心约定：**需求锚点**与**待引擎实测标定的假设值**
严格分界，假设值一律标 `origin: pending_engine_calibration` 并给出 `pendingMeasurement` 待测项。

## 文件清单

| 文件 | 内容 |
| --- | --- |
| `handfeel.json` | 需求 5.3 的 7 条手感基准 + 2 条派生量 + 3 条假设值 + 验收阈值（验收标准 2.5） |
| `vehicle.json` | 需求 4.3 车辆表（车型速度、功率、续航系数）与 3 条待实测特性 |
| `weather.json` | 天气刹车倍数锚点（晴 1.0 / 小雨 1.2 / 暴雨 1.4）+ 画面参数假设值 |
| `core_values.json` | 需求 4.2 四条核心数值、3.2 主角初始电量、4.1 单局时长、4.4 结局阈值 |
| `event_outcomes.json` | 12 个事件的后果数值（状态 / 钱包 / 时间 / 见闻录）+ 摔车数值假设值 |

## 需求锚点 vs 假设值

- **需求锚点**（`origin: requirement_anchor`）：可直接从 `深圳电鸡模拟器-需求文档.md` 逐字核对，
  每个锚点都带 `docPattern`，校验脚本用正则回读需求文档确认数值一致。
- **派生量**（`origin: derived_from_anchor`）：由锚点按公式算出，不是独立基准。
- **假设值**（`origin: pending_engine_calibration`）：需求文档没有给数值的项，初值取自
  `web/src/params.js` 实验台预设，仅作起点，必须经引擎实测后回写。

已知的假设值清单：`handfeel.json` 的 `turnRadiusGainPerSpeed` / `wheelRadiusM` /
`coastDragDecelMps2`；`vehicle.json` 的 `rainCanopyVisibilityFactor` /
`longRangeEbikeMassFactor`；`weather.json` 的 8 条画面参数；`event_outcomes.json` 的
`crashStatusLoss` / `crashRepairCostYuan`。

## 与 web/src/params.js 的关系

web 侧是手感实验台的单一数据源，命名可参考，**数值以需求文档为准**。实测比对结果：
共有的 9 个锚点（maxSpeed 25 / accelTime 4.5 / brakeDistance 3.2 / minTurnRadius 1.8 /
maxLean 18 / scrapeStun 0.6 / batteryPer100m 1 / 小雨 1.2 / 暴雨 1.4）与需求文档完全一致；
差异只在 web 独有、需求文档未给值的实现参数（`turnRadiusGain` / `wheelRadius` / `drag` /
`rainAmount` / `wetness` / `fogFar` / `lampBoost` / `ambientBoost`），这些在本目录已列为假设值。

## 数据流向

`Tuning/*.json` →（引擎侧）主角手感、天气运行时、数值系统；事件后果数值与 `Rules/penalties.json` 对齐。

## 待定字段

- 全部 `pending_engine_calibration` 项：等 Phase 1 引擎侧实跑（`game/Logs/m1-handfeel.json`）。
- `event_outcomes.json` 中 `null` 值的项：需求原文未给，引擎侧不得自行编造。
