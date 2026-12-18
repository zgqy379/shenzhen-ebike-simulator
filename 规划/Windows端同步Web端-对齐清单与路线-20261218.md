# Windows 端同步 Web 端 · 对齐清单与路线

- 日期：2026-12-18
- 负责人：本会话 agent
- 前置：Windows 线 W0–W3 已入库推送（commit `84d2b25`）；Web 成品线 `web/play/` 已推进到五段章节、58 事件、气候系统、五层音频、角色 IK/骨骼、三档画质、真实地图 `city.html`（提交至 `093cd34`）。
- 定位：**Web 成品线是玩法/内容/UI 的领先线，Windows 团结引擎线是画质与引擎能力的领先线。** 同步 = 把 Web 已验证的玩法、内容与验收口径落到 `game/`（团结引擎 1.11.3 / URP 14.2.0-t1），不新建第二条玩法线。

## 1. 对齐清单（Web 能力 × Windows 现状）

| # | 能力 | Web 端（来源） | Windows 端现状 | 同步包 |
| --- | --- | --- | --- | --- |
| 1 | 四季 × 五时段 × 七天气（状态、手感、HUD） | `web/play/src/climate.js` | 无；仅 `TimeOfDayDriver` 五关键帧（16:00–21:00，opt-in） | **P1（本轮完成 v1）** |
| 2 | 五段章节 S1–S5 与分段规则（限速 10/25、S4 推行、S5 收窄） | `sim.js` `SECTIONS` / `sectionAt`、`sections.js` | 无；`M0Demo` 为 200 m 单段，`M1_Segment`/`S3MainRoad` 场景未接规则 | P2 |
| 3 | 58 事件库 + 气候上下文过滤 + 7 结局 | `events46.js`、`sim.js` | 12 个 M1 事件（`Config/Events`）+ `M0EventRideBridge`/`M0EventOverlay` | P3 |
| 4 | 气候特效（雨幕粒子、花瓣落叶、闪电屏闪、彩虹）与街景生命（14 行人/雨天撑伞） | `climate_fx.js`、`pedestrians.js` | 无；AI 车流有（`AICruiser`/`M0TrafficPool`） | P4 |
| 5 | 五层音频 + 48 项 Ogg（4 轨分层配乐 / 11 路环境 / 事件 cue / UI） | `audio.js`、`web/play/audio/` | 三层环境声 + 电机声 + R01 事件音 + 静音（`AmbientSoundscape`/`MotorSound`/`M0Sfx`） | P5 |
| 6 | 高模骑手 IK + 行人骨骼动画 GLB | `characters.js`、`web/play/assets/` | 程序化骑手/车体（`M0ScooterAnimator`） | P6（原 W4） |
| 7 | 三档画质（电影/均衡/流畅）+ SSR/GTAO/Bloom | `city_main.js` | Cinema 管线单档（CSM、SSAO、ACES、HDR）+ 时段驱动；SSR 留独显 | P7（原 W6） |
| 8 | 真实地图开放街区（车公庙→白石洲 7.8 km，OSRM+OSM） | `city.html`、`city_map.js`、`city-route.json` | 无 | P8 |
| 9 | 店铺互动 7 家、拍照模式、见闻录、`SZDQ1` 存档码 | `sim.js` `SHOP_SPOTS`、`main.js` | 无（`WebSaveFileIO` 仅用于 WebGL 存档） | P9 |
| 10 | 界面「收工 · 路牌与仪表」、第一人称 3D 仪表、两个电影镜头 | `index.html`、`hud.js` | `M0Hud` 为 M0 临时 OnGUI 仪表；无第一人称/电影镜头 | P9 |
| 11 | 自动回归（`play-smoke` 67、`city-smoke` 27/30） | `web/checks/`、CI `Web Play Smoke` | `WinTimeOfDayProbe`、`WinWetRoadProbe`、`WinClimateProbe`、自动跑测 + soak（手动批处理） | P10 |

数据源提醒：P1 的降雨/湿滑/制动倍率/季节树冠色抄自 `web/play/src/climate.js`，目前两边各一份；P2 起应把段/事件/气候参数抽成一份公共 JSON（建议 `game/Assets/Config/` 或 `shared/`），由 Web 与 Unity 共同读取，避免两线漂移。

## 2. 同步包与验收门槛

| 包 | 内容 | 关键产物 | 验收门槛 |
| --- | --- | --- | --- |
| **P1 气候骨架（本轮完成 v1）** | `ClimateDirector`：时段→`TimeOfDayDriver` 五关键帧；七天气修正主光强度/色温、雾密度/雾色、闪电；`RiderController.SetWetness(brakeMul)`；`WetRoadLook.SetWetness`；四季 `M0Art_Foliage*` 克隆染色；`-climate=season,time,weather` 启动参数；`M0Hud` 气候行 | `game/Assets/Scripts/Runtime/LookDev/ClimateDirector.cs`、`game/Assets/Editor/WinClimateProbe.cs`、`验收/Windows/P1-气候系统-20261218/` | 探针 9 锚点 `pass=true`：状态与 Web `CONDITIONS` 一致、雾 暴雨/回南天 > 晴 ×2、主光 晴 > 阴/暴雨 ×2、画面亮度 晴 > 阴/暴雨、暴雨/雷暴有闪电气、秋/冬树冠色符合 `applySeason`；既有 `WinTimeOfDayProbe` 不回退 |
| **P2 五段章节与规则** | 800 m 路线（S1 46→-60 限速 10；S2 -60→-220 限速 25；S3 -220→-520 限速 25；S4 -520→-660 推行上限 6 / 电门无效 / 不耗电；S5 -660→-758 收窄限速 10）；公共 JSON 数据源 | `Config/Rules/sections.json`、`SectionDirector.cs`、HUD 段标 | 脚本传送到每段断言当前段 id、限速、S4 推车（电门无效 + 4.5 km/h 自动 + 不耗电）、S5 x 范围钳制；`M0Demo` 或新 800 m 场景的自动跑测 |
| **P3 事件库 58 + 气候上下文 + 结局** | `events46.js` 46 条扩展事件转公共 JSON；事件池按段 × 季节/时段/天气过滤；7 结局 | `Config/Events`、事件调度器 | 事件总数 58、上下文命中/回落规则、结局判定自检；与 Web `play-smoke` 事件断言同口径 |
| **P4 气候特效与街景生命** | 雨幕粒子（实例化）、闪电屏闪/补光、春花瓣/秋落叶/夏浮尘、彩虹；14 行人 + 雨天撑伞 | 粒子/材质资源和 `ClimateFx` 组件 | 五天气逐项截图；消融差异；帧预算内（~600 dc 高档预算） |
| **P5 五层音频** | 复用 `web/play/audio/` 48 项 Ogg；4 轨 90 BPM 分层配乐 + 11 路环境 + 事件 cue + UI 层 | `Resources/Audio` 或 `StreamingAssets`；`AudioDirector` | 资源清单与响度对齐 Web 清单；层切换/ducking 日志断言；由用户试听签收 |
| **P6 角色与动画（原 W4）** | GLB→Unity 资产管线（Mixamo 命名 68 关节）、骑手骑行/推行/步行姿态、行人走路、车壳曲面 | 动画管线、角色 prefab | 动画探针（轮角/倾角/姿态切换）；许可台账 PASS；主角 ≤30k 高档 |
| **P7 三档画质 + SSR/GTAO（原 W6）** | 电影/均衡/流畅三档运行时切换与自动选档；SSR（独显才开）；10 min soak ×3 档；冷启 5 轮 | 档位系统、完整验收包 | 需求 11.6 高档预算逐项实测；soak 无泄漏；用户人工目检 |
| **P8 真实地图街区** | `city-route.json`（7.8 km）→ 场景生成器；OSM 建筑/道路；地铁口/地标 | 城市模式场景 | 路线可骑通；帧预算；`city-smoke` 同口径自动检查 |
| **P9 界面与交互补齐** | 「收工·路牌与仪表」HUD（得意黑 + Barlow 已在 `UI设计/字体/`）、第一人称 3D 仪表、电影镜头、店铺互动、拍照、见闻录/存档码 | 正式 HUD/UI、交互组件 | 界面自检对照 `UI设计/` 规格；截图三档 |
| **P10 回归收口** | Windows 探针与自动跑测纳入固定回归清单（脚本一键复跑）；记录到 `验收/Windows/README` | 回归脚本 | 所有探针 pass；构建 0 CS 错误；soak 通过 |

顺序依赖：P1 → P2 → P3 串行（气候→段→事件上下文）；P4/P5/P6 可并行；P7/P10 收口。

## 3. P1 本轮已做与 v1 边界（如实）

已做：
- `ClimateDirector`（`-climate=season,time,weather`，大小写不敏感）与 `ClimateCatalog`（四季/五时段/七天气，数值来源 `web/play/src/climate.js`）。
- 时段映射（Web 时钟 → Windows 五关键帧）：白天 15:30→16:00、黄昏 17:20→17:30、蓝调 18:05→18:30、入夜 19:30→19:30、深夜 22:30→21:00（Profile 上限）。
- 天气 → 主光强度倍数/色温、雾密度倍数/雾色、闪电（雷暴/暴雨：首闪 0.12 s，后续 4–9 s 随机，主光短促提亮 + 压冷白）；`RiderController.SetWetness(brakeMul)`（1.0/1.05/1.2/1.4/1.4/1.25/1.15）；`WetRoadLook.SetWetness`（0.03/0.2/0.74/1.0/1.0/0.6/0.9）。
- 季节：克隆场景中的 `M0Art_Foliage` / `M0Art_FoliageLight` 材质并按 Web `foliageTint` 乘色（春 `#e6ffd9`、夏 `#d9ffe0`、秋 `#ffe2a6`、冬 `#cfdce0`）。
- `M0Hud` 增加气候行（如「夏 · 白天 · 暴雨」）。
- 探针 `WinClimateProbe`：9 锚点（夏×白天×七天气 + 秋/冬×白天×晴），`验收/Windows/P1-气候系统-20261218/`。

v1 未做（不得宣称完成）：
- 雨幕/雨条粒子、水面涟漪、镜头水珠、闪电全屏闪蓝白与雷声（P4）。
- 天空盒、云层、环境光、曝光/饱和/对比度/Bloom 随天气缩放（Web 的 `applyCondition` 还改了这些；Windows 端目前主光与雾只占画面亮度一小部分，**暴雨/雷暴/台风前与晴的画面差异主要是雾更深、主光更暗，观感仍偏「晴日加雾」**）。
- 窗灯/店招/路缘反光随天气改写（CinematicLook 静态层）。
- 时段时钟推进（`-timeofday-play`）与气候叠加仍为固定时段。
- 公开参数 `-climate` 在打包后的 exe 实测（见下「验证」一节）。

## 4. 复跑方式

- 气候探针：
  `Tuanjie.exe -batchmode -projectPath game -executeMethod WinClimateProbe.Run -logFile .build-logs/p1-climate-probe-b.log`（不要加 `-quit`；`SZDQ_CLIMATE_PROBE_DIR` 可覆盖输出目录）
- 构建（独立目录，避免覆盖既有包）：
  `SZDQ_WIN_BUILD_DIR=<输出目录> Tuanjie.exe -batchmode -nographics -projectPath game -buildTarget StandaloneWindows64 -executeMethod BuildScript.BuildWindowsW3 -logFile <日志>`
- 包内 CLI：`ShenzhenEbikeSim.exe -climate=summer,day,storm -logFile <日志>`（日志中应出现 `[Climate] applied(...)`）
- 回归：`WinTimeOfDayProbe.Run`、`WinWetRoadProbe.Run` 应仍 `pass=true`（P1 为 opt-in，不带 `-climate` 时行为不变）
- 待办：`tools/win_graphics_audit.py` 目前未校 P1 项（是否纳入 W 编号审计由 P10 决定）