# AI · 四类 Agent 行为树与调度

**性质**：数据底座，只落数据，不含引擎侧接线。行为树沿 `规划/M1-内容型垂直切片-设计方案.md` §3.4
的自研 JSON 驱动方案（节点集：Sequence / Selector / Parallel / Inverter / Repeat / Cooldown /
Condition / Action / Wait）。

## 文件清单

| 文件 | 内容 |
| --- | --- |
| `courier.bt.json` | 外卖骑手：四参数（派单倒计时 / 餐箱 / 路线偏好 / 车型）驱动，抢跑、抢道、歇脚换电 |
| `ebike.bt.json` | 普通电动车：守规矩为主，成群等红灯，超车横向偏移 |
| `car.bt.json` | 机动车：跟车、变道、违停、开门、公交进站 |
| `pedestrian.bt.json` | 行人：人行道行走、路口等灯、偶尔横穿、雨天撑伞、鬼探头预兆 |
| `agent_params.json` | 四类 Agent 的巡航速度区间、跟车距离、变道意愿、路口行为、事件响应 + 共性行为 |
| `scheduler.json` | 密度曲线（路段 / 时段 / 天气）、样条生成回收、对象池、AI 更新频率与预算 |

## 结构约定

- 骑手四参数落在 `blackboard`，不落在行为树结构里（方案 §3.4）。
- 每棵树的 `parameters` 里，需求给了数值的标 `requirement_anchor`，需求没给的标
  `pending_engine_calibration` 并附 `pendingMeasurement`。
- `root` 是节点树；`nodeTypes` 列出运行时需支持的节点类型，供后续引擎侧 BT 运行时对照。

## 数据流向

`AI/*.bt.json` →（引擎侧）BT 运行时编译为不可变节点；`agent_params.json` → Agent 控制器初始化；
`scheduler.json` → 调度器与对象池；行为序列统计 → `game/Logs/m1-behavior-stats.json`
（验收标准 2.4 生态动态）。

## 待定字段

- `scheduler.json#updateFrequencyHz`：按需求 8.5 的 60 / 15 / 5 Hz 写入，但与
  `技术架构设计.md` 6.3 的 20 / 10 / 5 Hz 不一致，**属 W8 待人工拍板**，拍板后只改本文件。
- `agent_params.json` 的同屏上限（40 / 80 / 60 / 120 等）取自方案 §2.3，与需求 8.1 的路段密度口径
  的关系属 **W5 待拍板**。
- 跟车距离、变道意愿、逆行概率等均为待实测假设值。
