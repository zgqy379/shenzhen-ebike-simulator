# Rules · M1 玩法规则集

**性质**：数据底座，只落数据，不含引擎侧接线。每条规则都带 `source` 字段，可追溯到需求文档条款。

## 文件清单

| 文件 | 条目数 | 内容 |
| --- | --- | --- |
| `traffic_rules.json` | 8 | 分道方向、一级限行区、借道违规、最高速度硬上限、车型合规、步行街禁行（后两条为 M2） |
| `speed_limits.json` | 6 | 各段限速、电量省电限速、Agent 速度区间上限 |
| `intersection_priority.json` | 6 | 红灯排队、绿灯依次起步、抢跑偏移 0.3–0.8 s、鬼探头预兆 0.4–0.8 s |
| `parking_and_occupation.json` | 5 | 违停占道、临停开门与横向距离、公交站禁停、划线停车 |
| `weather_rule_effects.json` | 7 | 六种天气对规则的影响（刹车倍数、行人撑伞占道、暴雨聚集地铁口） |
| `event_spawn_rules.json` | 8 | 事件间隔、节奏、每事件 ≥2 应对、≥1 自动化用例、微应对不入后果分支 |
| `penalties.json` | 11 | 罚款与状态 / 钱包后果（带 `policyVersion`，政策变化改数据不改代码） |

## 字段约定

- `scope`：`M1` / `M2` / `M0`，标出条目属于哪一段路线或哪个里程碑。
- `source`：需求文档条目号，或方案文档章节。
- `origin`：`requirement_anchor`（需求锚点）/ `pending_engine_calibration`（待实测）/ `m1_derived`（方案派生）。
- `linkedEvents` / `linkedRule` / `linkedTuning`：跨文件引用，校验脚本检查无悬空。
- `penaltyRef`：罚款数额指向 `penalties.json` 的条目 id。

## 数据流向

`Rules/*.json` →（引擎侧）规则判定层；罚款数额 → `Tuning/event_outcomes.json`；
事件触发计数 → `Events/*.json` 的 `trigger` 字段；天气影响 → `Tuning/weather.json`。

## 待定字段

- `penalties.json` 的 `P-R03`（闯红灯 300 元）原文注明「参考深圳经济特区条例，待核」，核实前不得当定稿用。
- `P-R01-E` / `P-R02-E` / `P-R02-F` 的状态与罚款细则：需求只给方向，数值待补口径或实测。
- `parking_and_occupation.json#PK-002` 开门概率函数：`T06` 不在 M1 事件名单内，函数需留口。
- `event_spawn_rules.json#ES-002` 密度曲线的具体节点：等 Phase 2 的 S3 段描述 JSON。
