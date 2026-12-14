# Events · M1 事件库（12 个）

**性质**：数据底座，只落数据，不含引擎侧接线。所有字段口径来自 `深圳电鸡模拟器-需求文档.md` 第 7 章与
`规划/M1-内容型垂直切片-设计方案.md` 表 2.2；需求原文不改写。

## 文件清单

| 文件 | 事件 | 类别 | 音频 id | 玩家选择 | 微应对 |
| --- | --- | --- | --- | --- | --- |
| `T01.json` | 外卖骑手从机动车道飞驰而过 | 交通类 | `ev_t01_rider_pass_1p6s` | 无（观察） | 3 条 |
| `T02.json` | 路口电动车大军集团冲锋 | 交通类 | `ev_t02_group_start_2p6s` | 3 | — |
| `T03.json` | 逆行电动车迎面而来 | 交通类 | `ev_t03_headon_1p8s` | 3 | — |
| `T04.json` | 机动车违停占道 | 交通类 | `ev_t04_parked_block_2p4s` | 3 | — |
| `R01.json` | 无人机空中喊话 | 规则类 | `ev_r01_drone_megaphone_2p6s` | 2 | — |
| `R02.json` | 铁骑拦停 | 规则类 | `ev_r02_police_stop_2p6s` | 3 | — |
| `R05.json` | 三分离路段走错道 | 规则类 | `ev_r05_wrong_lane_1s` | 2 | — |
| `R06.json` | 逆行被罚 | 规则类 | `ev_r06_fine_1p5s` | 无 | 2 条 |
| `W01.json` | 突降暴雨 | 天气类 | `ev_w01_rain_surge_4s` | 无 | 3 条 |
| `A05.json` | 被溅水 | 意外类 | `ev_a05_splash_1s` | 2 | — |
| `F01.json` | 晚霞黄金时刻 | 风景类 | `ev_f01_sunset_4s` | 无 | 2 条 |
| `F02.json` | 大厦亮灯 / 灯光秀 | 风景类 | `ev_f02_lights_show_3p2s` | 无 | 2 条 |

事件数恰为 12（需求 13.3 事件行）。

## 每条事件的字段

`id` / `name` / `category` / `segments` / `trigger`（触发方 + 条件 + 密度间隔）/ `involvedObjects` /
`feedback`（字幕、音效、震动、界面提示）/ `audio`（layer、primaryId、ledgerAssetId、durationSeconds、path）/
`visualState`（时段预设、天气预设、光照状态、镜头提示、实时点光恒为 0）/ `durationSeconds` /
`interruptible` / `choices`（需求原文的玩家选择）/ `microResponses`（W4 微应对）/ `consequences` /
`chronicleUnlock` / `acceptance`（验收项编号 + 自动化用例 id + 断言）/ `sources`。

## 微应对口径（W4）

T01 / R06 / W01 / F01 / F02 在需求第 7 章原文里没有玩家选择。M1 按 W4 补轻量微应对，写在
`microResponses` 字段里，**不改需求原文、不另起方案**。硬约束：不产生罚款、不改状态数值、
不解锁额外见闻录、不影响事件触发与结算（见 `Rules/event_spawn_rules.json#ES-005`）。

## 数据流向

`Events/*.json` →（引擎侧，后续一轮）事件框架：触发 → 选择 → 后果 → 见闻录解锁；
音频 id 指向 `音频/M1五层/manifest.json`（事件层）与 `game/Assets/Config/AssetLedger.json`（资产 id `aud_m1_<音频 id>`）；
后果数值指向 `Tuning/event_outcomes.json` 与 `Rules/penalties.json`；呈现规则指向 `UI/event_prompts.json`。

## 待定字段

- `durationSeconds` / `interruptible`：M1 呈现设定（需求未给事件时长），以 HUD 规范 3.6 s / danger 常驻为起点。
- `feedback.haptics` 的震动强度：M1 呈现设定，待引擎实测。
- `R06` / `F02` 的见闻录条目名：内容侧待确认（见闻录正式系统归 M2）。
- `choices` 中 R02「解释」分支的数额：需求原文未给，落在配合分支同一区间下沿，待补口径。
