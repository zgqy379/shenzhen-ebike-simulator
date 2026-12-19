# Windows 端 P8：真实地图开放街区（车公庙 → 白石洲 7.8 km）

- 日期：2026-12-19
- 负责人：本会话 agent
- 范围：`规划/Windows端同步Web端-对齐清单与路线-20261218.md` 第 8 包「真实地图开放街区」：OSM/OSRM 路线数据 → 运行时城市场景 → 可骑通城市模式 → 探针 / 打包实跑 / 门禁
- 结论：**技术功能验收通过（门禁 63/63）；独立设计团队视觉验收不通过（3.9/10），转 P8.1 视觉返工**。不宣称城市街景达到 P7 电影档或写实宣传图水平。

## 1. 数据

- 源文件：`game/Assets/Resources/City/city_route.json`（165,589 B，与 Web 端 `web/play/data/city-route.json` SHA-256 完全相同：`7B2B943F0F1D8CFEE32D3D6AA05EBFEDA8796849C82E716B9BC646E95D06566C`）。
- 来源：© OpenStreetMap contributors（ODbL 1.0）+ OSRM demo server（BSD-2-Clause），生成时间 2026-12-17T17:26:09Z。
- 路线：车公庙地铁站-B口 → 白石洲地铁站-B口，57 个折线点 / 10 段，按折线重算长度 7,773.7 m（与 `route.distance` 一致）。
- 要素：368 栋建筑、547 条道路、76 处绿地、17 处水系、8 个包围盒；原点 lat 22.538311 / lon 113.997323。

## 2. 实现

### 2.1 城市模式（`game/Assets/Scripts/Runtime/City/CityModeDirector.cs`）

- 入口：`-city` 或环境变量 `SZDQ_CITY_PROBE=1`（`RuntimeInitializeOnLoadMethod(AfterSceneLoad)` 自举）；自动巡航 `-cityauto` / `SZDQ_CITY_AUTO=1`；倍速 `-citytest-timescale=N`（上限 16）；截图 `-cityshot-dir=<目录>`；未指定时不影响原有 M0/M1 流程。
- 场景生成：启动时按 `city_route.json` 在运行时合并网格，共 19 个网格、3 个建筑立面网格（塔楼 / 住宅 / 商业），世界统计 368 楼 / 547 路 / 76 绿地 / 17 水系 / 554 树 / 259 路灯 / 17 路牌 / 9 地标 / 7 候车亭 / 1,292 护栏段；旧 M0 世界 32 个根节点隐藏，旧湿路反射关闭，城市模式跳过 `SectionDirector` / `M0EventRideBridge` / `M0Pedestrians`。
- 骑行约束：起点 s=40 m、右侧 2.0 m 非机动车道中心横向 +5.05 m、护栏横向 4.02 m、走廊半宽 8.9 m；城市 HUD 由 `M0Hud` 显示城市进度行与路名/剩余里程行。
- 路线查询连续性：路线在 s≈790 与 s≈1080 的掉头环线自交（两处平面距离仅约 4.6 m），原全局最近段查询会让 `RouteS` 在 800↔1077 间跳变、自动巡航目标反向卡死。`Query(float x, float z, float hintS = -1f)` 增加 `hintS` 连续性代价：`sCand - hintS < -25` 时加 `100 + (-ds-25)*4`，`>140` 时加 `(ds-140)*3`；`Update()` 与探针 `CaptureRideFacts()` 传上一帧 `RouteS` 作为 hint。
- 遥测：`[City] loaded ...`、`[City] world generated ...`、`[City] prog s=... rem=... road=... lat=... speed=... auto=... finished=... off=... fps=... dc=... tri=...`（每 3 s）、`[City] FINISH ...`、`[City] screenshot requested ...`。
- 氛围：`ApplyAtmosphere()` 保持主相机 farClip ≥ 850 m，雾 ExponentialSquared 0.0021。

### 2.2 城市 HUD 与字体

- `M0Hud.cs` 在城市模式追加「城市 … 进度 %」「路名 … 剩余 km」两行，其余沿用 P7 临时 HUD；正式 HUD 留 P9。
- `game/Assets/Resources/Fonts/NotoSansSC-Regular.otf` 子集扩到 1,574 个源码/配置字符（cmap 1,575 字形，356,600 B），覆盖城市模式新文案；见 `Fonts/README.md`。

### 2.3 探针（`game/Assets/Editor/WinCityProbe.cs`）

- 输出 `验收/Windows/P8-真实地图街区-20261219/win-city-probe.json` 与 4 张 1600×900 截图，12 个子项：路线数据完整性、城市场景生成、建筑合并网格、地标与路牌、旧世界隔离、起点在非机动车道、HUD 路名与剩余里程、全程可骑通、自动骑行不出走廊、车道保持率、帧预算、截图存在。
- 本轮修正三处探针/运行时问题：
  1. 起点朝向检查未包 `Mathf.DeltaAngle`：`eulerAngles.y≈281.8°` 与 `headingDeg≈−78.2°` 差 360 导致 `startPoseInBikeLane=false`；改为 `Mathf.Abs(Mathf.DeltaAngle(...)) < 3`。
  2. 帧预算统计误把 `EditorApplication.update` 的调用次数当帧数（旧 JSON `samples=242438`），且编辑器批处理下 `ProfilerRecorder` 的 Render 计数为 0；改为按 `Time.frameCount` 去重 + 3 s 墙钟窗口统计 FPS（63 个样本），编辑器下只做活动几何代理检查（77 个 renderer / 149,780 三角形），真实 dc/tri 由包内 `[M1-PERF]` 日志复核。
  3. 自动巡航卡点根因修复见 2.1；探针查询同步带 `RouteS` hint。

## 3. 验证证据

### 3.1 离线编译

`pwsh -NoProfile -File game\Tools\compile-check.ps1` → 15 个程序集全通过（Runtime 46 源文件 / Editor 41 源文件）。

### 3.2 编辑器探针

- 日志 `.build-logs/win-city-probe3.log`，耗时 195 s，`pass=true`，12/12 子项通过。
- 路线数据：`routeDistance=7773.7`、`points=57`、`buildings=368`、`roads=547`、`greens=76`、`waters=17`。
- 世界：`meshes=19`、`buildingMeshes=3`、`worldTriangles=107462`、`landmarkStartToRouteM=11.38`、`landmarkEndToRouteM=11.59`；旧世界隔离全 true。
- 起点：`s=40`、`lateral=5.05`、`lateralInBikeLane=true`；HUD 行 `城市 车公庙 → 白石洲 · 7.8 km · 进度 0%` / `路名 泰然三路 → 泰然五路 支路口 · 剩余 7.7 km`。
- 自动骑行：`finished=true`、`finalS=7771.27`、`wallSeconds=189.9`、`gameSeconds=1139.4`、`maxAbsLateral=5.6`、`meanAbsLateral=4.97`、`offRouteSamples=0 / routeSamples=11377`、`bikeLaneRatio=11074/11377=0.973`。
- 探针帧预算：`samples=63`、`medianFps=60`、`geometryRenderers=77`、`geometryTriangles=149780`，`withinBudget=true`（`medianDrawCalls/medianTriangles=-1` 表示编辑器 ProfilerRecorder 无计数，非失败）。
- 截图：`01-开局-车公庙.png`、`02-沿途-深南大道.png`、`03-终点-白石洲.png`、`04-到达-白石洲.png`（luma 0.0599 / 0.1755 / 0.2367 / 0.2069）。**注意：探针 02/03 存在相机未就位问题（W-QA-15），设计评审以包内实跑四图为主证据。**

### 3.3 打包与包内实跑

- 构建：`.build-logs/win-p8/build.log` → `result=Succeeded sizeMB=254.32 time=00:00:21.4578160 errors=50 warnings=82`、`error CS` 0 行；产物 `.build-logs/win-p8/build/ShenzhenEbikeSim.exe`。
- 命令：`ShenzhenEbikeSim.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -city -cityauto -citytest-timescale=6 -cityshot-dir=验收/Windows/P8-真实地图街区-20261219/包内实跑 -logFile .build-logs/win-p8/run-city.log`（到达 FINISH 后手动结束进程，城市模式不自动退出）。
- `[City] world generated: meshes=19 buildingMeshes=3 buildings=368 roads=547 greens=76 waters=17 trees=554 lamps=259 signs=17 landmarks=9 guardrailSegments=1292 hiddenLegacyRoots=32 auto=True timescale=6`。
- `[City] FINISH s=7771.3 wallSeconds=189.4 gameSeconds=1135.6 maxAbsLat=5.65 meanAbsLat=4.97 off=0/5679 bikeLane=5539/5679`（车道保持 97.5%）。
- 包内帧预算（`[City] world generated` 之后的 66 个有效 `[M1-PERF]` 样本）：中位 fps 30.0（最低 25.4）、dc 中位 57 / 范围 49–72、三角形中位 151,132 / 范围 136,508–151,372，全部低于 11.6 电影档 600 dc / 2.5M 三角形预算。本机为 AMD Radeon(TM) Graphics 核显，数据为指示性实测。
- 自动选档：本包因首帧 4.33 s 启动卡顿被自动基准计入（`[Quality] auto-benchmark fps=0.2 seconds=4.02 frames=1 picked=smooth`），城市模式实际落在流畅档（`display=流畅 target=30`）；首帧延迟基准问题记 W-PERF-05。
- 包内截图：`验收/Windows/P8-真实地图街区-20261219/包内实跑/city-01-开局-车公庙.png`（498,624 B）、`city-02-沿途-深南大道.png`（432,770 B）、`city-03-沿途-白石洲方向.png`（461,983 B）、`city-04-到达-白石洲.png`（358,064 B）；日志无 Exception / NullReference。

### 3.4 门禁

- `tools/win_iteration_review.py` 新增：PROBES 增 P8 探针；`check_p8_evidence` 增 3 项（源数据重算+探针独立复核、P8 新包构建+包内实跑、包内真实 `[M1-PERF]` 帧预算）。
- 正式运行：**63/63**（P8 前 59 项 + P8 探针 1 项 + P8 独立复核 3 项），记录写入 `验收/Windows/迭代闭环/review-latest.json` 与 `iterations.jsonl`。

## 4. 评审结论与边界

- 独立设计团队审查（`验收/Windows/迭代闭环/设计团队审查报告-P8真实地图街区-20261219.md`）：加权 **3.9/10 不通过**；4 项 P1（街道断面大面积黑色空洞、建筑均为重复窗格方盒无连续店招/灯箱、城市身份与地标失真含欧式天空盒/纯青色地铁口、光影与 P7 电影基线割裂）+ 4 项 P2（探针 02/03 相机未就位、无行人车流空街、临时 HUD 与 CLI 入口、首帧基准误降流畅档）。
- 技术 QA 审查：`验收/Windows/迭代闭环/专家团审查报告-第8轮.md`；问题清单新增 W-ART-14..17、W-QA-15..17、W-PERF-05、W-PLAY-07，更新 W-QA-08（城市路线数据已与 Web 哈希一致，sections/events 跨线仍待收敛）。
- 边界（不宣称）：本次仅交付可骑通、数据一致、帧预算内的**城市模式骨架**；街景美术不达标；城市模式没有行人/AI 车流/店铺互动/拍照/存档，入口仅命令行，HUD 为临时等宽面板（P9 范围）。下一包 **P8.1 视觉返工** 按设计团队 P1 逐项整改后复拍，再进入 P9。

## 5. 本轮改动文件

- 运行时：`game/Assets/Scripts/Runtime/City/CityModeDirector.cs`(+meta)、`game/Assets/Scripts/Runtime/City.meta`、`game/Assets/Resources/City/city_route.json`(+meta)、`game/Assets/Resources/City.meta`、`game/Assets/Scripts/Runtime/M0Hud.cs`、`M0Pedestrians.cs`、`Rules/SectionDirector.cs`、`EventLoop/M0EventRideBridge.cs`、`game/Assets/Resources/Fonts/NotoSansSC-Regular.otf`、`Fonts/README.md`。
- 编辑器/工具：`game/Assets/Editor/WinCityProbe.cs`(+meta)、`tools/win_iteration_review.py`。
- 证据：`验收/Windows/P8-真实地图街区-20261219/**`、`验收/Windows/迭代闭环/{review-*.json,review-latest.json,iterations.jsonl,问题清单.csv,设计团队审查报告-P8真实地图街区-20261219.md,专家团审查报告-第8轮.md}`。
- 文档：本文件、`经验沉淀/2026-12-19-P8真实地图街区.md`、`任务看板.md`、`MEMORY.md`、`决策记录.md`、`README.md`。