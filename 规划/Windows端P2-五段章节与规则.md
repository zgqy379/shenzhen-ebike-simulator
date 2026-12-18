# Windows 端 P2 · 五段章节与规则（2026-12-18）

对齐来源：`规划/Windows端同步Web端-对齐清单与路线-20261218.md` 的 P2 包；数值来源 `web/play/src/sim.js`（`SECTIONS` / `ROUTE`）。
闭环流程：`规划/Windows端迭代闭环.md`；本轮门禁：`验收/Windows/迭代闭环/review-2026-12-18T07-29-34-324Z.json`（18/18）。

## 1. 做了什么

| 层 | 文件 | 内容 |
| --- | --- | --- |
| 数据源 | `game/Assets/Config/Rules/sections.json`（+ `.meta`） | 五段章节表（id/name/startM/endM/limitKmh/push/narrow/hint）、`route`、`pushRule`、`narrowRule`、`worlds.m0demo`；Web 原始 `zNear/zFar/xMinWeb/xMaxWeb` 留档不改语义 |
| 运行时 | `game/Assets/Scripts/Runtime/Rules/SectionDirector.cs`（+ `Rules.meta`） | `[DefaultExecutionOrder(-50)]`，`AfterSceneLoad` 自动挂载（`-sections-off` 关闭）；按世界 z → 路线米判定当前段；切段时向 `RiderController` 注入段规则 |
| 骑手 | `game/Assets/Scripts/Runtime/RiderController.cs` | `SetSectionRule(limit,push,drain)` / `SetLateralClamp(on,minX,maxX,cap)` / `EffectiveMaxSpeedKmh` / `PushMode`；S4 推行分支（电门无效、0.9 m/s² 推到段限速、超限 4.5 m/s² 回落、刹车可停、不耗电）；S5 横向钳制（碰边限速 1.5 m/s）；**里程/耗电改真实位移口径**（见 §4） |
| HUD | `game/Assets/Scripts/Runtime/M0Hud.cs` | 新增「路段 Sx 段名 · 限速/推行」行；速度行显示 `EffectiveMaxSpeedKmh`；面板 250→272 宽、按行高 +20 |
| 自动跑测 | `game/Assets/Scripts/Runtime/EventLoop/M0LoopAutoDriver.cs` | 进入每段补一张带 HUD 的 `m0-auto-sec-<段>.png`（S4 等 1.9 s 落到 6 km/h 再拍）；每秒一行 `[M0LoopAutoDiag]` 遥测（z / x / kmh / odo / sec） |
| 事件闭环 | `game/Assets/Scripts/Runtime/EventLoop/M0EventRideBridge.cs` | 终点阈值 `198 → 194.5 m`（真实里程口径：起点 z=4 → 约 z=198.5；兜底「z≥199.3 且停住」不变） |
| 构建 | `game/Assets/Editor/BuildScript.cs`、`game/Assets/Resources/ConfigBundle.json` | 打包前 `ConfigBundleBuilder.Build()`，`Rules/sections.json` 随 bundle 进包（45 个 JSON，37 个配置文档 / 247 条目 / 0 错误） |
| 探针 | `game/Assets/Editor/WinSectionProbe.cs`（+ `.meta`） | 编辑器 Play 跑测 32 项断言（见 §3） |
| 门禁 | `tools/win_iteration_review.py` | P2 探针入列；包内日志必须 `[Section] loaded(... source=bundle` 且切段序列严格 `S1→S2→S3→S4→S5`（重复/回跳即失败）；metrics 增 `sections` |

## 2. 数据口径

- 路线 800 m：S1 0–102 限 10 · S2 102–262 限 25 · S3 262–562 限 25 · S4 562–702 限 6 且 push · S5 702–800 限 10 且 narrow。全部抄自 `web/play/src/sim.js`（`SECTIONS`，注释行 420–471）。
- 路线米换算：Web 起点 `startZ=42`，故 `startM = 42 − zNear`（S1 0、S2 102、S3 262、S4 562、S5 702）。
- S4 口径更正：路线文档里的「4.5」是**超速回落减速度 4.5 m/s²**，不是 4.5 km/h 限速；现行 `sim.js` 是「0.9 m/s² 自动推行到段限速 6 km/h，超过 6 时 4.5 m/s² 回落」。Windows 按代码实现。
- 世界绑定 `worlds.m0demo`：M0Demo 200 m 路段等比映射 800 m 路线：`routeStartZ=0.4, routeEndZ=199.6, routeScale=800/199.2≈4.016`，`bikeLaneCenterX=4.4, bikeLaneWidthM=1.8`。世界 z 边界：S1→S2 25.80、S2→S3 65.64、S3→S4 140.34、S4→S5 175.20。
- S5 横向钳制：`4.4 ± (1.8/2 − 0.10)` = `[3.6, 5.2]`，碰边立刻把车速压到 1.5 m/s（5.4 km/h）。
- 段边界滞回 `SwitchHysteresisM = 1.0`（路线米，M0Demo 约 0.25 m 世界 z）：往前多骑 1 m 才切段，往回多退 1 m 才切回（§4 的问题 2）。`FindSection` 纯函数仍与 Web `sectionAt` 一致。

## 3. 取证

### 3.1 探针（编辑器 Play，`WinSectionProbe.Run`）

命令（批处理，不加 `-quit`，约 2.5–3 分钟）：

```
Tuanjie.exe -batchmode -projectPath <repo>\game -executeMethod WinSectionProbe.Run -logFile <log>
```

结果：`验收/Windows/P2-五段章节与规则-20261218/win-section-probe.json`，**pass=true，32/32**（`.build-logs/p2-section-probe-g.log` 终版；b–f 为迭代反例）。关键读数：

| 检查组 | 读数 |
| --- | --- |
| 数据源 | `loadStatus=source=bundle,sections=5`；五段表 `S1:0-102@10｜S2:102-262@25｜S3:262-562@25｜S4:562-702@6,push｜S5:702-800@10,narrow`；world=m0demo，routeScale=4.016，pushAccel=0.90，pushDecel=4.50 |
| 限速实测 | S1 3 s → 10.0；S2 6 s → 25.0；S3 1.5 s → 6.58（25 上限内）；S5 3 s → 10.0 且 x≈4.4 |
| S4 推行 | 先刹停到 0；全油门 0.5/1.0/1.5 s = 1.62/3.24/4.86 km/h（0.9 m/s²，非油门 1.23）；2.6 s → 6.0；电量 Δ=0；油门输入 1 / 驱动负载 0；满刹 0.8 s 停住；松刹不给油 1.1 s → 3.499 km/h |
| S5 收窄 | 朝右全油门 2.2 s x=5.215、朝左 x=3.575（采样含插值 ±3 cm，钳位 5.2/3.6 生效）；碰边车速 ≈5.3–5.4 km/h；S5 内传 x=7.0 → 0.25 s 后 5.2；S3 内 x=7.0 保持 7.0（对照） |
| 自动跑测 | 56.1 s 从 z=4 到 z=199.03；序列 S1>S2>S3>S4>S5；切段 z=26.05 / 65.91 / 140.68 / 175.46（=边界+≈0.25 m 滞回）；进 S4 25.0 → 1.8 s 后 6.0；各段最高 S1=10 S2=25 S3=25 S4=25(进段瞬态) S5=10；S4 电量不变、S2/S3 有耗电 |
| 里程口径 | `DistanceMeters=194.997 m` vs 起点→终点位移 195.026 m（差 3 cm）；`routeOdometerRealDisplacement=true` |

### 3.2 打包内实跑（`ShenzhenEbikeSim.exe`，新包 `build.log result=Succeeded sizeMB=155.03`，`error CS` 0 行）

参数：`-wet-road -climate=summer,day,{storm|clear} -m0-event-autochoice -m0-event-autodrive -m0-event-autoquit -logFile <log>`，轮询至结算卡出现后收尾。

| 日志 | 结果 |
| --- | --- |
| `.build-logs/win-iter/run-storm-wet.log` | `[Section] loaded(... hysteresisRouteM=1.0); source=bundle,sections=5`；S1 z=4.00 → S2 z=26.05 (10.0) → S3 z=65.91 (25.0) → S4 z=140.62 (25.0) → S5 z=175.45 (6.0)；序列严格单调、无回跳；R01 呈现→自动选 R01-C1→结算；`本轮结算 轮=1 用时=63.4s 里程=195m 最高速=25.0km/h`；稳态 `[M1-PERF] fps=119.8`（S2/S3 dc 798–1012，S4 493–704，S5 186–250，越近尽头视野越窄） |
| `.build-logs/win-iter/run-clear-wet.log` | 同上序列；切段 z=26.07 / 65.92 / 140.59 / 175.46；`用时=63.4s 里程=195m`；`[Climate] applied(... clear ...)`、`[WetRoad] overlay ready; wetness=0.62; layer=6` |

遥测 `[M0LoopAutoDiag]` 佐证里程口径：全程 `odo ≈ z−4`（终点 z=199.60 时 odo=198.8，比直线位移多 3.2 m 来自被 AI 车碰偏后的横向走位）；到墙顶住后 29 s 里 `odo` 保持 198.8 不再增长（旧口径在这种状态下会每秒 +1.67 m 空转虚增）。

### 3.3 截图取证（`验收/Windows/P2-五段章节与规则-20261218/`）

- 夏·晴（run-clear）：`01-夏晴-开局-S1-HUD.png`（气候行 + 路段 S1 行）、`02`–`05`（S2/S3/S4/S5 段标与限速）、`06-夏晴-R01事件呈现.png`、`07-夏晴-结算卡.png`。
- 夏·白天·暴雨（run-storm）：`08`–`10`（S1/S2/S3）、`11-暴雨-R01后果横幅.png`、`12-暴雨-S4步行街推行.png`（HUD「路段 S4 电子市场步行街 · 推行 ≤6」「速度 6.0/6 km/h」、「电机 未响」、「AI 10/池 14」）、`13-暴雨-S5城中村深巷.png`（「路段 S5 城中村深巷 · 限速 10」）、`14-暴雨-结算卡.png`（用时 63.6 s / 里程 195 m）。
- 轮次证据：`m0-loop-rounds-夏晴.json`、`m0-loop-rounds-暴雨.json`。

### 3.4 门禁

`python tools/win_iteration_review.py` → **18/18 通过**，写入 `验收/Windows/迭代闭环/review-2026-12-18T07-29-34-324Z.json` / `review-latest.json` / `iterations.jsonl`。其中 P2 相关 7 项：P2 探针 32 子项、两份包内日志各 3 项（pools≥18、湿路、气候、五段 loaded+enter、切段序列严格单调）。

## 4. 迭代中抓到并修掉的问题

1. **里程空转虚增（RiderController）**：首轮打包实跑里，骑手在 S3 追上非机动车道的 AI 车流被顶慢后，`DistanceMeters += _speedMs * dt` 仍按内部车速 25 km/h 累计 → 结算在 z≈140.34 就提前触发（`里程=198m`），HUD 后续甚至涨到 240 m 而车原地不动。修复：按刚体上一物理步的真实位移累计里程与耗电（`Teleport` / `ResetTrip` 同步基准点），终点阈值改 194.5 m；探针加 `routeOdometerRealDisplacement`。
2. **S3↔S4 边界抖动（SectionDirector）**：同一轮，车被顶在 z≈140.34 边界来回 ±2 cm，纯边界判定每帧切段：24 s 内 16 次 S3↔S4 回跳，规则在 25 km/h 与 6 km/h 推行间反复注入，HUD / 日志 / 分段截图狂抖。修复：切段加 1.0 路线米滞回；门禁加「切段序列严格 S1→S5」断言。
3. **S4 推行传送后会自己溜走（探针用例）**：S4 段只要没刹停，0.9 m/s² 自动推行会把车带走 → 测试前先满刹钉零再计时；同时确认「不给油也自动走」是推行规则本身。
4. **切段顺序坑（探针）**：`SectionDirector` 原执行顺序 +320 导致从 S5 传送回 S3 时 `RiderController.Update` 先用旧 S5 横向钳制把 x=7 拉回 5.2 → 改 `[DefaultExecutionOrder(-50)]`。
5. **瞬态编译错误**：新增脚本后首次打包曾出现 `M0Hud.cs(141,39): error CS0246 SectionDirector could not be found`，Bee 增量 3 s 重试后成功；重打后新包 `build.log` 无 `error CS` 行（原件 `.build-logs/win-iter/build-attempt1-transient-cs0246.log`）。
6. **AI 车流物理阻挡（未修，记录）**：非机动车道 AI（3.95 / 4.85 两列，BoxCollider 0.72×1.9，12–22 km/h，临停 1.5–3 s，跟随/防重叠）与玩家同车道有实体碰撞；玩家 25 km/h 会追尾顶住减速、AI 临停会把 1.8 m 车道堵死。本轮只把「被顶住」对里程/切段的副作用修掉；是否让 AI 让行/改为可绕行留玩法评审（问题清单 W-PLAY-02）。
7. **美术缺口（记录）**：S4 步行街 / S5 城中村深巷目前只有规则与 HUD 段标，场景仍是 M0Demo 同一段商街（S4 截图背景仍是 24h 便利店 / 肠粉店），S5「收窄」只有横向钳制没有路面变窄的视觉；`worlds` 绑定也只有 `m0demo`（M1_Segment 等场景不启用章节）。留 P4/P8。

## 5. 给下一包（P3）留的接口

- `SectionDirector.Instance`：`CurrentId / CurrentIndex / LimitKmh / EffectiveLimitKmh / Pushing / Narrowed / RouteDistanceM / VisitedSections / SectionChanged(prev,next,entrySpeedKmh)`；`SectionCatalog.TryLoadDocument` 可读 `sections.json` 的 `items[].hint` 等字段。
- `M0EventRideBridge` 的 `RideState.Segment = "S3"` 硬编码可换成 `SectionDirector.Instance.CurrentId`；R04「进 S4 超速」可用 `SectionChanged` 的 `entrySpeedKmh` 判定（例：进 S4 时 25.0 km/h）。
- 事件库 58 条、气候上下文、7 结局见路线文档 P3；每包按闭环：探针 → 打包 → 包内实跑 → `win_iteration_review.py` → 专家团复核 → 记账 → 提交推送。

## 6. 复现命令

```
# 探针（约 2.5–3 分钟，退出码 0/1）
Tuanjie.exe -batchmode -projectPath game -executeMethod WinSectionProbe.Run -logFile .build-logs\p2-section-probe.log

# 打包（先清 HTTP_PROXY/HTTPS_PROXY；结果看 [BUILD] Windows-W3 结束：result=Succeeded）
$env:SZDQ_WIN_BUILD_DIR = "<repo>\.build-logs\win-iter\build"
Tuanjie.exe -batchmode -nographics -projectPath game -buildTarget StandaloneWindows64 -executeMethod BuildScript.BuildWindowsW3 -logFile .build-logs\win-iter\build.log

# 包内实跑（轮询至「本轮结算」出现即可收尾）
build\ShenzhenEbikeSim.exe -wet-road -climate=summer,day,storm -m0-event-autochoice -m0-event-autodrive -m0-event-autoquit -logFile .build-logs\win-iter\run-storm-wet.log

# 门禁
python tools/win_iteration_review.py
```