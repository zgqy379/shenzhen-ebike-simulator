# Windows 端 P8.1 城市视觉返工

- 日期：2026-12-19
- 负责人：本会话 agent
- 触发：独立设计团队对 P8 闭门看图 **3.9/10 不通过**，四项 P1（D-P8-01 街道断面黑块 / D-P8-02 空盒建筑无店招 / D-P8-03 欧式天空盒+纯青色地铁口+缺地标 / D-P8-04 光影片质掉档）以及 W-QA-15、W-PERF-05、W-PLAY-07。本包目标：P1 清零，设计复审 ≥6.0 才放行 P9。

## 1. 改动

### 1.1 街道断面与沿街底商（D-P8-01 / D-P8-02）
- 人行道 / 建筑前场铺装由 12.9 m 加宽到 **16.5 m**（`-16.5..-5.02`、`6.07..16.5`），直接接住底商墙面，杜绝路侧黑条；新增 0.24 m 路缘石（`curb`）抬高 0.020 m。
- 沿路线两侧自建连续街墙：**1,271 块 / 3,286 个底商开间**（P8 时为 0）。每块 4 面立面 + 屋顶 + 女儿墙压边；底层每 4.3 m 一开间橱窗/店招图集 quad（`City_Shopfront` BaseMap+Emission），雨棚 + 檐口线脚，约 62% 块带竖向霓虹牌（暖/青/红自发光 2.2/1.75/2.1）。末 950 m 为白石洲城中村变体（窄 7–10.2 m、高 11–21.5 m、贴着 13.05–13.95 m 建）。
- 原 8 选 1 的空隙改为 1 层小商铺（4.35 m 高），不再露出黑色地面；弯道冲突检测保留（`Query` 距离 < innerLat−2.2 或 <8.4 m 跳过整块）。
- 跳过 **8 栋**边距 <16.5 m、会贴到走廊/压在底商上的 OSM 建筑（`[City] skipped intrusive OSM buildings near corridor: 8`），OSM 建筑统计仍按数据 368 计。
- 树冠由双锥菱形改为两团 8 段×4 环低模叶球（更亮绿 0.16/0.31/0.13），消除「黑色菱形路牌」观感；地表/路面/非机动车道/屋顶/金属等 sRGB 色值整体提亮（Road 0.25/0.265/0.30、Bike 0.34/0.225/0.175、Walk 纹理接缝对比 −30→−18、橱窗噪声衰减减半、招牌拟字 4 种笔画模板、人行道/地面 256×256 砖石纹理）。
- 终点：路线末端加 **25 m×30 m 铺装广场** 盖住 OSM 草地块，并在广场后方加 4 块横向村口收口街墙（13.5–19 m 高、橱窗全亮），避免到达镜头出现空地/断头路。

### 1.2 地标与天空（D-P8-03）
- 天空盒：不再用含欧式穹顶轮廓的 `WinSky_Dusk`（`sunset_jhbcentral_1k.hdr`），改加载纯天空 `WinSky_Day`（`kloofendal_48d_partly_cloudy_puresky_1k.hdr`）并运行时复制为 `CitySky_GoldenDusk`（`_Tint` 0.94/0.72/0.60、`_Exposure` 0.82、`_Rotation` 200），无任何建筑/穹顶剪影。
- 地铁口：钢架主体 + 屋面钢梁 + 顶上玻璃雨棚（移除近景像大平板的侧面整块玻璃）；修复站名文字叠影，单面朝向进站方向；起点新增 `MetroEntrance_NearStart`（s=74，`车公庙地铁站·B口`）。
- 新增车公庙人行天桥（s=620）、白石洲村口牌坊（s=Total−430，红柱双层横梁+金色匾额+两面「白石洲村口」）；终点地铁口外移 13.6 m 侧向 / 8 m 前向，`Landmark_Metro_End` 标签「白石洲地铁站-B口」实拍可读；世界地标 **12** 个（P8 为 9）。
- 字体子集复核：`NotoSansSC-Regular.otf` 1,575 cmap 含「·」等全部新增字符，无缺失。

### 1.3 光影与框架（D-P8-04 / W-PERF-05 / W-QA-15）
- `ApplyAtmosphere`：保留 skybox 环境光（不再把 ambient 设成纯 Flat），fog exp2 0.00145、fogColor 0.56/0.47/0.47；新增暖色补光 Directional（1.0/0.82/0.68，强度 0.55，无阴影）；`City_FillLight` 随城市模式生成。
- `GraphicsQualityDirector`：自动基准期间若 `unscaledDeltaTime > 0.5 s` 视为首帧加载卡顿，重置 3 s 采样窗口并记录 `[Quality] auto-benchmark hitch frameMs=... skipped`，不再把启动卡顿计成 0.2 fps 误选流畅档。
- `ChaseCamera.SnapToTarget()` + `WinCityProbe`：shot_start/shot_mid/shot_end 传送后立即 Snap 并等 8/28 帧且墙钟 ≥0.35/0.45 s 再截图，02/03 不再被建筑挡住；shot_end 机位改到 Total−475 m 正对白石洲村口牌坊；新增 `SZDQ_CITY_QUICK_SHOTS=1` 快速预览（4 图，约 50–120 s，不覆盖正式证据）。
- 探针默认输出目录改 `验收/Windows/P8.1-城市视觉返工-20261219/`。

## 2. 验证证据

| 项 | 结果 |
| --- | --- |
| 编译 `game/Tools/compile-check.ps1` | 15 程序集全通过 |
| 正式探针 `.build-logs/p81-probe-final.log` | `pass=true` **12/12**；274 s；世界 `meshes=25 buildingMeshes=3 buildings=368 roads=547 greens=76 waters=17 trees=554 lamps=259 signs=17 landmarks=12 guardrailSegments=1292`；几何代理 88 renderer / 267,892 tris；自动骑行 `finished=true finalS=7770.9 wall=192.2s game=1140.0s maxAbsLat=5.54 meanAbsLat=4.97 off=0/11355 bikeLane=97.2%`；fps 中位 60；4 张 1600×900 图 luma 0.2324/0.2156/0.2358/0.2319 |
| 构建 `.build-logs/win-p81/build.log` | `result=Succeeded sizeMB=254.62 time=00:00:39.42`，`error CS` 0 |
| 包内实跑 `.build-logs/win-p81/run-city2.log` | `[Quality] auto-benchmark hitch frameMs=4124 skipped` → `benchmark fps=59.2 frames=178 picked=balanced` → `apply tier=balanced target=45`；`FINISH s=7771.4 wall=189.5s game=1135.7 maxAbsLat=5.64 off=0/8555 bikeLane=8342/8555 (97.5%)`，0 Exception；4 张 1280×720 包内图 |
| 包内帧预算 | `[City] world generated` 后 65 有效 `[M1-PERF]`：fps 中位 45（min 43.8）、dc 中位 131（125–172）、tri 中位 766,443（764,523–1,013,839），均在 600/2.5M 内（核显指示性） |
| 门禁 `tools/win_iteration_review.py` | **67/67**（P8.1 探针 1 + 独立复核 3），记录 `review-2026-12-19T05-53-53-280Z.json` / `review-latest.json` |
| 设计团队复审 | **6.1/10 有条件通过**，P1 清零、P2×4（W-ART-18 纹理/拟字低模感、W-PLAY-07 空街/临时 HUD、终点广场偏空）；见 `设计团队审查报告-P8.1城市视觉返工-20261219.md` |

## 3. 证据路径

- 探针：`验收/Windows/P8.1-城市视觉返工-20261219/{win-city-probe.json,01-开局-车公庙.png,02-沿途-深南大道.png,03-终点-白石洲.png,04-到达-白石洲.png}`
- 包内：`验收/Windows/P8.1-城市视觉返工-20261219/包内实跑/city-01..04*.png`
- 日志：`.build-logs/win-p81/{build.log,run-city2.log}`、`.build-logs/p81-probe-final.log`

## 4. 残留问题（如实）

- 橱窗图集像素块/重复拟字店招、树冠低模、远景 OSM 楼被雾染成橙色剪影、终点广场仍偏空，归 **W-ART-18（P2）**，P9 美术/交互一起收。
- 城市模式 7.8 km 仍无行人/电动车/汽车生命，HUD 仍是 M0 临时面板、入口仅 CLI，归 **W-PLAY-07（P2，转 P9 正式 HUD/菜单与街景生命）**。
- 包内自动档因核显基准落均衡档（fps 中位 45）而非电影档；本机核显仅作指示性实测。
- 探针编辑器 batchmode 下 `ProfilerRecorder` dc/tri 仍为 0（`medianDrawCalls=-1`），真实预算以包内 `[M1-PERF]` 为准。
- P5.1 音频听感、P7/P8.1 人工目检仍待用户签收。

## 5. 本轮改动文件

`game/Assets/Scripts/Runtime/City/CityModeDirector.cs`、`game/Assets/Scripts/Runtime/ChaseCamera.cs`、`game/Assets/Scripts/Runtime/LookDev/GraphicsQualityDirector.cs`、`game/Assets/Editor/WinCityProbe.cs`、`tools/win_iteration_review.py`、`验收/Windows/P8.1-城市视觉返工-20261219/**`、`验收/Windows/迭代闭环/{review-2026-12-19T05-53-53-280Z.json,review-latest.json,iterations.jsonl,问题清单.csv,设计团队审查报告-P8.1城市视觉返工-20261219.md,专家团审查报告-第9轮.md}`、`规划/Windows端P8.1-城市视觉返工.md`、`经验沉淀/2026-12-19-P8.1城市视觉返工.md`、`任务看板.md`、`MEMORY.md`、`决策记录.md`、`README.md`。