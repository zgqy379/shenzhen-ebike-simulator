# Windows 端 P3 · 事件库 58 + 气候上下文 + 7 结局

> 路线：`规划/Windows端同步Web端-对齐清单与路线-20261218.md` 的 P3 行。日期：2026-12-18（第 3 轮闭环）。
> 成果一句话：**46 条扩展事件 + 12 条 M1 事件 = 58 条进公共 JSON 与 ConfigBundle；事件池按「段 × 季节/时段/天气」过滤并带回落；7 条结局规则可判定；探针 25/25、门禁 32/32、包内两档气候实跑取证。**

## 1. 数据源（唯一来源：Web 成品线）

| 文件 | 来源 | 内容 |
| --- | --- | --- |
| `game/Assets/Config/Rules/events_library.json` | `tools/export_win_event_library.mjs` 从 `web/play/src/events46.js` 导出（`EXTRA_EVENTS / EXTRA_OUTCOMES / EXTRA_AUTO / EXTRA_DEFAULT_CHOICE / EVENT_CONTEXT / SECTION_EVENT_POOLS`）+ `sim.js` 的 `DEFAULT_CHOICE / EVENT_CYCLE / scheduleNext` 间隔 | 46 条扩展事件（22 选择 / 24 自动，72 行后果）、27 条上下文规则、5 段事件池（S1 7 / S2 17 / S3 33 / S4 16 / S5 26）、30 条默认选择、12 条轮换表、各段间隔（S1 10–15 / S2 8–12 / S3 6–9 / S4 8–12 / S5 8–12 秒）；`m1Events` 只记 12 个 id，定义由 `Config/Events/*.json` 合并 |
| `game/Assets/Config/Rules/endings.json` | 手抄自 `web/play/src/sim.js computeEnding`（需求 4.4 失败与结局优先级） | 7 条结局按 `order` 升序：no-ride 今天不宜骑车 / push-home 推车回家 / fines 罚款单 / rough 狼狈的一天 / midnight-snack 夜宵局 / decent 体面的一天 / ordinary 平凡的一天；`{clock}`、`{fines}` 占位符 |

键名沿用 Web 的短名（`status/wallet/time/kind/visual/chronicle/battery/batterySet/spend/climate`），不增删字段、不改数值。重新导出：`node tools/export_win_event_library.mjs`。

## 2. 代码

| 文件 | 职责 |
| --- | --- |
| `game/Assets/Scripts/Runtime/Rules/EventLibrary.cs` | `EventLibrary.TryLoadDocument`（先 `Resources/ConfigBundle`，编辑器下 bundle 未含新键时回退磁盘 `Config/`，并把 `Events/*.json` 12 条 M1 合并进来 → 58）；`TryParse`；`MatchesClimate`；`RideEventScheduler.PickNext` 逐行对应 Web `pickAutoEvent`：①上下文命中（`context`）②放宽只去重（`relaxed`，无上下文时记 `plain`）③兜底轮换表（`cycle`）；`RollIntervalSeconds`（xorshift32 确定性）；`EndingRuleSet.TryLoadDocument/TryParse`、`EndingEvaluator.Evaluate/FormatClock` |
| `game/Assets/Scripts/Runtime/EventLoop/RideEventRotation.cs` | opt-in（`-p3-event-rotation`；首抽延迟 `-p3-event-first-delay 1.5` 秒可调）：骑行中按 `SectionDirector.CurrentId` × `ClimateDirector`（Season/TimeSlot/Weather → `ClimateCatalog` ids）定时取下一个事件，打日志 `[EventLib] loaded(...)` / `[EventLib] pick #n id=… name=… section=… pool=… path=… ctx=season=…,time=…,condition=… ctxSource=runtime scanned=… t=…s next=…s` |
| `game/Assets/Editor/WinEventProbe.cs` | 纯 EditMode 探针 `WinEventProbe.Run`，25 项，结果 `验收/Windows/P3-事件库与结局-20261218/win-event-probe.json`（`checks` 为 键→布尔 映射，门禁同口径） |
| `tools/win_iteration_review.py` | 门禁 18 → 32 项：加入 P3 探针；对含 `[EventLib]` 的运行日志用源 JSON `events_library.json` 独立复核 picks（id 在该段池 / 在 58 条库内 / `path=context` 必满足上下文三维约束 / 无相邻重复 / picks≥4 且覆盖≥3 段），并要求至少一份带 `-p3-event-rotation` 证据的日志 |

**边界（如实）**：本轮 `RideEventRotation` 只做「事件池调度 + 日志取证」，**非 R01 事件的 HUD 横幅/选项/后果落地没有做**；M0 闭环的 R01 定点事件、结算卡不变（M0EventRideBridge 仍独占 EventDirector）。7 结局判定器已可用并有 18 例探针用例，但**结算卡还没接 EndingEvaluator**（M0 闭环没有摔车/罚款/心态/到家时刻状态模型，接真实结算留 P4/P9）。

## 3. 验证证据

- 探针 `WinEventProbe.Run`（`.build-logs/p3-event-probe-d.log`，最终版 source=bundle）：**pass=true，25/25**。
  - 库结构：`total=58 extension=46 m1=12 choice=22 auto=24 outcomeRows=72 pools=5 context=27 defaults=30 eventCycle=12`；`R01=无人机空中喊话`。
  - 上下文抽样：5 段 × 8 组气候 × 12 连抽 = 480 次，**480 次全部 path=context、0 次违反上下文、0 相邻重复、202 次因上下文被过滤跳过**。
  - 语义断言：`W05`（夏·白天·晴）夏出现 / 冬不出现；`P11`（雨天卖伞·S4 池）暴雨出现 / 晴不出现；`W09` 冬出现 / 夏不出现；`F09` 秋出现 / 春不出现；S2 夏·白天·暴雨首抽 `T05`（context，scanned=1）。
  - 回落：迷你库两事件均不满足上下文 → `relaxed`（scanned=3）；池仅剩 lastEventId → `cycle` 取轮换表第 0 条。
  - 7 结局：9 例命中 + 9 例优先级/边界全过（`crashes=3 > push-home > fines > rough > midnight-snack > decent > ordinary`；19:30 边界 1170 命中 / 1171 落回；`{clock}`→`19:30`、`{fines}`→`被罚了 3 次`）。
- 构建（`.build-logs/win-iter/build.log`）：`[ConfigBundle] 写入 47 个配置 JSON`、`[BUILD] Windows-W3 结束：result=Succeeded sizeMB=155.10 time=00:00:26.5 errors=100 warnings=1066`，`error CS` 0 行。
- 包内实跑（`-wet-road -m0-event-autochoice -m0-event-autodrive -m0-event-autoquit -p3-event-rotation`）：
  - 暴雨（`.build-logs/win-iter/run-p3-storm.log`）：`[EventLib] loaded(source=bundle,events=58,extension=46,m1=12,choice=29,auto=29,outcomeRows=72,pools=5,context=27)`（choice=29 为库内按「有选项」统计，含 12 条 M1 中的 7 条选择事件）；7 次 pick 覆盖 S1→S5：
    `P02(S1,context) → T05(S2) → R01(S3) → T03(S3) → R04(S4) → T10(S4) → T08(S5)`，全部 `path=context ctxSource=runtime`；
    同轮 `[M0Loop] 本轮结算 轮=1 用时=62.4s 里程=195m 最高速=25.0km/h 钱包=-50 状态=0 分支=R01/R01-C1(靠边接受检查)`（R01 闭环不受影响）。
  - 晴（`.build-logs/win-iter/run-p3-clear.log`）：同上 7 次 pick，`ctx=…condition=clear`，结算 `用时=62.4s 里程=195m 钱包=-50`。
- 门禁 `python tools/win_iteration_review.py` → **32/32 通过**（`review-2026-12-18T07-49-26-664Z.json`）。
  - 反例：不给 P3 日志 → 「至少一份带 -p3-event-rotation 证据」FAIL（19/20）；把 `P02(S1)` 篡改成 `W05(S1)` → 「池/上下文/去重独立复核」FAIL（25/26）。
- 截图归档：`验收/Windows/P3-事件库与结局-20261218/01-夏晴-P3轮换运行-开局HUD.png`、`02-夏晴-P3轮换运行-S3主干道.png`。

## 4. 遗留（已记 `问题清单.csv`）

- **W-PLAY-03（open·P4/P9）**：非 R01 事件只在日志层被调度，未进 HUD 横幅/选项/后果；`RideEventRotation` 目前不改变玩法状态。
- **W-PLAY-04（open·P4 或长局）**：63 s 自动局只抽 7 次且始终落在这段池前部的无约束事件上，暴雨/晴两档 picks 序列相同；上下文差异只在探针 480 次抽样与更长局才显现（Web 端同理，池顺序决定）。
- **W-PLAY-05（open·P4/P9）**：7 结局判定器未接真实结算（缺摔车/罚款/心态/到家时刻状态模型），结算卡仍只有数据行。
- **W-QA-08（延续）**：Web `sim.js` 仍用自带 SECTIONS / events46.js 常量；Windows 侧现有 `sections.json` / `events_library.json` / `endings.json` 三份规范 JSON，双端收敛留 P8。
- 延续 open：W-PLAY-02（AI 车流物理阻挡）、W-ART-06（S4/S5 街景视觉）、W-QA-03（`EB_电鸡精细.prefab` 16 个悬空 guid）、W-PERF-01。