# SZDQ.Events · 事件系统（M1 Phase 6）

## 职责

把 `game/Assets/Config/Events/*.json` 的 12 个事件接成可运行的状态机：
触发判定 → 呈现 → 玩家选择 / 微应对 → 后果 → 冷却 → 证据日志。

数据来源（一律只读，不在代码里复制数值）：

| 来源 | 用途 |
| --- | --- |
| `Config/Events/<ID>.json` | 事件字段：触发散文、涉及对象、反馈、音频 id、时长、可否打断、choices、microResponses、consequences、见闻录、自动化用例 |
| `Config/Rules/penalties.json` | 罚款 / 状态后果（按事件 + 选择标签） |
| `Config/Tuning/event_outcomes.json` | 事件后果基准值（状态 / 钱包 / 时间 / 见闻录） |
| `Config/Rules/event_spawn_rules.json` | 密度与「同时只处理一个事件」等口径（人读；间隔数值取事件的 densityIntervalSeconds） |

## 结构

| 文件 | 作用 |
| --- | --- |
| `EventTypes.cs` | `RideState` 快照、`EventSignal`、选择/微应对/后果模型、日志记录 |
| `EventTriggerRule.cs` | 触发规则（signal / timeWindow / violation / random）与 **M1 内置触发适配表** |
| `EventDefinition.cs` | 单个事件定义解析与校验（应对数 ≥2、微应对 affectsOutcome 必须 false） |
| `EventCatalog.cs` | 目录装配：12 个事件 + 罚款 + 后果数值；对接口径 |
| `EventDirectorCore.cs` | 纯 C# 调度核心：单事件、冷却、密度、微应对不改走向、见闻录去重、日志 |
| `Unity/EventDirectorModule.cs` | `IGameModule` 适配：接收快照与信号，结算写 `game/Logs/m1-events.json` |
| `EventPresentation.cs` | 呈现解析：事件 → HUD 横幅级别/字幕/音效/触感/应对；三档 HUD 与同屏队列（danger 优先） |

核心不引用 UnityEngine，可离线跑；Unity 适配层只在 `Unity/` 子目录。

## 已知缺口（须数据侧补，不在本模块改 JSON）

`Events/*.json` 的 `trigger.conditions` 是散文，**没有机器可读的 `trigger.rule`**。
本模块先读可选的 `trigger.rule`，缺失时回落到 `M1TriggerTable`（逐条对照散文映射，
距离窗口取自 trigger.by 里写明的子段）。数据侧补 `trigger.rule` 后自动优先使用配置，本表只兜底。

`trigger.rule` 结构建议：

```json
"trigger": {
  "rule": {
    "kind": "signal",              // signal / timeWindow / violation / random
    "signals": ["riderPass"],      // signal 必填
    "segments": ["S3"],
    "distanceM": [620, 800],       // 可选
    "timeWindow": { "fromMinutes": 1050, "toMinutes": 1110 },  // timeWindow 必填，分钟制
    "weather": "clear",            // 可选：clear / light_rain / heavy_rain
    "minViolationSeconds": 2.0,    // violation
    "requireAnyViolation": true,
    "requireStoppedAtLine": true,
    "minQueueAhead": 6,
    "forbidDangerActive": true,
    "randomChancePerSecond": 0.1
  }
}
```

## 口径

1. 同一时刻只处理一个事件；danger 级事件处理完之前不触发新事件（ES-006）。
2. 每个事件应对数 = `choices` + `microResponses` ≥ 2（13.3 / ES-003）。
3. 微应对不进入后果分支，不产生罚款、不改状态数值、不解锁额外见闻录（W4 / ES-005）；
   配置里 `affectsOutcome: true` 会被目录层拒绝。
4. 密度：结算后下个事件间隔取该事件的 `densityIntervalSeconds`（S3 为 8–12 s）；
   同一事件冷却 = `densityMaxSeconds`。
5. 选择超时（danger 事件未处理）：M1 口径按「未发生后果」结算，只记 `timed_out`，
   不罚款、不扣状态；这是呈现层决定，待引擎实测与需求复核（见经验沉淀）。
6. 罚款区间（如 `-50..-300`）取**金额绝对值最小的一端**（-50）；`×2` 以同事件基准分支为基数。

## 验证

```bash
dotnet run --project game/Tools/events-selftest/EventsSelfCheck.csproj
```

产物：控制台摘要 + `game/Logs/m1-events.json`（本地产物，不入库）。
事件自检覆盖：12 事件逐个负向/正向触发、应对数 ≥2、分支后果数值、微应对不改结果、
见闻录去重、冷却与密度 8–12 s。