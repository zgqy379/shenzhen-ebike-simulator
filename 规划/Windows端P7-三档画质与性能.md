# Windows 端 P7 · 三档画质与性能

> 路线：`规划/Windows端同步Web端-对齐清单与路线-20261218.md` P7 行（原 W6）。日期：2026-12-19（第 7 轮闭环；证据目录沿用开工命名 `P7-画质与性能-20261218/`）。
> 成果一句话：**新增数据驱动的三档画质（电影/均衡/流畅）与 URP 管线资产，运行时 `GraphicsQualityDirector` 支持 `-quality=` 固定档、3 秒自动基准选档、帧率低于目标 80% 持续 8 秒自动降一档并出 HUD 提示，SSR 仅电影档+独显门控（核显自动关、探针可强制验证）；`WinQualityProbe` 9/9、包内三档 10 min 循环 soak（9/9/8 轮）帧率/内存稳定无泄漏、冷启 5 轮、门禁 54/54；11.6 三档预算逐项对照实测（本机核显指示性）：电影档全段 10min dc 中位 434≤600、tri 1.55M≤2.5M、帧率 59.9fps/内存/点光/后期达标，但 S1 起始密集段 dc 中位 641（>600，+6.8%）/峰值 833 超预算；均衡全段 dc 264≤300 但 tri 1.06M>800k（+32%）且 S1–S3 dc 411–555 超 300；流畅 dc 157>150、tri 434k>300k；电影冷启墙钟 7.069s>5s；均如实记 open（W-PERF-03/04），流畅档偏亮偏平/缺贴花假阴影记 W-ART-11 待用户目检。**
>
> 本轮不伪造达标：本机为核显（`AMD Radeon(TM) Graphics`，共享显存 16 GB），按验收标准 4.1/4.2 本机帧率不能作为最终真机验收证据；以下均为**指示性实测**。

## 1. 规则与配置（唯一来源：需求 11.6 / Web 三档）

| 配置项 | 电影 cinema | 均衡 balanced | 流畅 smooth | 依据 |
| --- | --- | --- | --- | --- |
| 目标帧率 | 60 | 45 | 30 | 需求 11.6 高/中/低 |
| 渲染缩放 | 1.0 | 0.85 | 0.7 | 11.6（1.0–1.5 / 0.8–1.0 / 0.6–0.75） |
| MSAA（URP 资产） | 2x | 1x | 1x | 质量/带宽折中；运行时 `QualitySettings.antiAliasing=0`，以 URP 资产为准 |
| 管线资产 | `Quality/URP_Cinema` | `Quality/URP_Balanced` | `Quality/URP_Smooth` | `Resources/Quality/` |
| 渲染器 | `UniversalRenderer_Cinema`（WinSSAO + WinPlanarReflection） | `UniversalRenderer_Cinema`（同上，SSR 由导演关） | `UniversalRenderer`（无特性） | 探针反射读取 `m_RendererFeatures` |
| 阴影 | 开，2 级联，距离 50，贴图 2048，软阴影 | 开，1 级联，距离 35，贴图 1024，无软阴影 | 关（距离 0，贴图 512，无级联） | 11.6（级联 / 单级 / 关） |
| HDR | 开 | 开 | 开 | 三档统一保持观感稳定（尝试关闭会偏色） |
| 后处理 | 全开（Bloom + 雾 + 调色 + SSAO 等） | Bloom + 雾 + 调色（沿用电影渲染器，SSAO 特性存在） | 雾 + 调色（持久 `M0_QualityPostOverride` 压掉 Bloom/暗角/颗粒/色散/运动模糊/景深） | 11.6（全开 / Bloom+雾+调色 / 雾+调色） |
| SSR（湿路平面反射） | 仅独显开启；核显关 | 关 | 关 | 11.6/9.6；`WetRoadLook` 回退湿路高光 |
| 同屏 Agent 上限（配置） | 250 | 150 | 90 | 11.6；M0 单场景固定 28 个（AI 车 14 + 行人 14）均满足 |
| 自动选档 | 3.0 s 基准：≥60 → 电影；≥45 → 均衡；否则流畅 | — | — | 需求 11.6（自动档 3 秒基准选档） |
| 自动降档 | 帧率持续 < 目标×0.8 达 8.0 s → 降一档；间隔 ≥15.0 s；HUD 提示 8 s | — | — | 需求 11.6（低于目标 20% 自动降档并提示） |

**SSR 独显门控**：`graphicsMemorySize >= 2048` **且** GPU 名称不含 `uhd/iris/hd graphics/vega/radeon(tm) graphics/radeon graphics/intel/apple/adreno/mali/llvmpipe/swiftshader`。本机 `AMD Radeon(TM) Graphics` 报 16014 MB 共享显存，因型号命中核显判 `capable=false`；只有电影档且 capable（或显式 `-wet-road` 调试开关）才启用 `WetRoadLook` 平面反射。探针用 `SsrCapabilityOverrideForTest=true` 验证电影档真实开启 SSR，不改变硬件门控。

## 2. 代码与资产

| 文件 | 职责 |
| --- | --- |
| `game/Assets/Resources/Quality/quality_tiers.json`（新） | 三档数据表：`defaultTier=auto`、`benchmarkSeconds=3.0`、`autoDowngrade{belowTargetRatio:0.8,sustainSeconds:8.0,minIntervalSeconds:15.0}`、三档完整矩阵（目标帧率/缩放/MSAA/管线/阴影/HDR/后处理/SSR/Agent 上限） |
| `game/Assets/Resources/Quality/URP_{Cinema,Balanced,Smooth}.asset`（新，含 hex `.meta`） | 三份 URP 管线资产；`URP_Cinema` 复制既有 `UniversalRP_Cinema` 并引用 `UniversalRenderer_Cinema`；`URP_Balanced` 同渲染器（MSAA 1 / 0.85 缩放 / 阴影 35 / 1 级联 / 1024 / 无软阴影）；`URP_Smooth` 基础 `UniversalRenderPipeline` 渲染器（无 SSAO/Planar 特性，MSAA 1 / 0.7 / 阴影全关 / 512；HDR 与 ColorGradingMode 均保持 1） |
| `game/Assets/Scripts/Runtime/LookDev/GraphicsQualityDirector.cs`（新） | `RuntimeInitializeOnLoadMethod(AfterSceneLoad)` 自动安装；`-quality=cinema\|balanced\|smooth\|auto`、`-quality-off`、`-qualitytest-fps=N`；无 `-quality` 自动档（3 s 基准 + 自动降档 + HUD `LastNotice`）；显式 `-wet-road` 无 `-quality` 时跳过以保留 W2/P6 旧口径；套用 `QualitySettings.renderPipeline`/`vSyncCount=0`/`Application.targetFrameRate`/阴影距离与贴图分辨率/LOD/各向异性；流畅档持久 `M0_QualityPostOverride` Volume（priority 100）压掉 Bloom/暗角/颗粒/色散/运动模糊/景深；日志 `[Quality] apply tier=… mode=pinned\|auto …`、`[Quality] first-frame realtime=…s tier=…`、`[Quality] auto-downgrade …`；探针测试接口 `SsrCapabilityOverrideForTest`/`BeginAutoBenchmarkForTest`/`BeginAutoModeForTest`/`RestorePinnedAfterTest` |
| `game/Assets/Scripts/Runtime/EventLoop/M0LoopAutoDriver.cs`（改） | 新增 `-m0-event-autorestart-loop`：每次结算后循环再来一次（原 `-m0-event-autorestart` 只重开一次，10 min soak 会 8 min 停在 S5 低负载）；`roundsCompleted` 由证据脚本统计，门禁要求 ≥6 轮持续骑行负载 |
| `game/Assets/Scripts/Runtime/M0Hud.cs`（改） | 画质行 `画质  电影 (固定 · 目标 60 fps)`（含自动/固定与 SSR 标记）；自动降档提示行；面板高度随画质/提示行动态增加 |
| `game/Assets/Editor/WinQualityProbe.cs`（新） | Play 批量探针 `WinQualityProbe.Run`（`[InitializeOnLoad]`+SessionState）：`M0Demo` 进入 Play，1600×900 RT；依次切三档截图并断言管线/缩放/MSAA/阴影级联/贴图分辨率/软阴影/HDR/后处理覆盖/渲染器特性/HUD 行；核显电影档 SSR off；强制独显能力验证 SSR on + `PlanarReflectionFeature.ActiveInstance` + `_SZDQPlanarReflection` 全局贴图 + `04-SSR-强制开启-电影.png`；55 fps cap 3 s 基准自动选均衡；20 fps cap 1.5 s 压测自动降档 电影→均衡→流畅 两级 + 提示；切档 3 轮 GC 后保留内存增量；补 `budgetFacts`（启用点光/灯光总数/AI 车/行人/贴图内存/保留内存/包体）；输出 `验收/Windows/P7-画质与性能-20261218/win-quality-probe.json` |
| `tools/win_p7_evidence.py`（新） | 包内取证脚本：`--coldstart --runs 5`（三档各 5 轮，进程启动→`[Quality] first-frame` 落盘墙钟 + 引擎 realtime，输出 `coldstart.json`）；`--soak-tier/--soak-all --seconds 600`（三档 10 min 暴雨连续运行，20 s 采样 WorkingSet/Private，解析 `[M1-PERF]` 稳态 fps/draw call/三角形，复制 HUD/结算截图，输出 `soak-<tier>.json`） |
| `tools/win_iteration_review.py`（改） | PROBES 增 P7；`check_p7_probe` 4 项（配置+三档实测矩阵、SSR 门控、自动选档/降档/内存、截图+像素差）；`check_p7_evidence` 2 项（冷启证据齐全+预算对照、三档 soak 稳定性/内存/fps/预算记录）；预算偏差作为 metrics 记录并由问题清单跟踪，不篡改阈值 |

**与 Web/需求的差异边界（如实）**：

- **均衡档 SSAO**：`URP_Balanced` 复用 `UniversalRenderer_Cinema`，WinSSAO 特性仍在且未关闭；11.6 中档「后期 Bloom+雾+调色」未列 SSAO/GTAO。实测均衡全段 dc 中位 264≤300，但 S1–S3 中位 411–555、峰值 705 仍超 300，且 tri 1.06M>800k；后续应拆 `UniversalRenderer_Balanced` 关闭 SSAO/Planar（可同时降 dc），已记 W-PERF-04。
- **流畅档假阴影**：11.6 低档阴影口径为「关（贴花假阴影）」，本轮只关闭实时阴影，**未实现贴花假阴影**；流畅档角色脚下无投影、画面偏亮偏平，记 W-ART-11 待美术/用户目检。
- **预算偏差（如实）**：电影全段 10min dc 中位 434≤600、tri 1.55M≤2.5M 达标，但 S1 起始密集段 dc 中位 641（>600，+6.8%）、峰值 833 超预算；均衡全段 dc 264≤300，但 tri 1.06M（>800k，+32%）且 S1–S3 dc 411–555 超 300；流畅 dc 157（>150，+4.7%）、tri 434k（>300k，+45%）；需 P8 合批/静态分块/LOD/减材质/拆均衡渲染器关 SSAO，W-PERF-04。
- **冷启**：墙钟中位数电影 7.069 s（>5 s）、均衡 6.797 s（≤8 s）、流畅 6.702 s（≤12 s）；引擎内 realtime 为 5.12–5.84 / 5.11–6.24 / 4.91–6.47 s，差值约 1.7–2.1 s 为进程启动/Tuanjie splash（`m_ShowUnitySplashScreen: 1`）；W-PERF-03。
- **同屏 Agent 上限**：只在配置表中声明（250/150/90），本轮未做按档动态调整人口（M0 固定 28 个远低于三档上限）。
- **场景分段加载**：M0 为单场景，无 11.6「每段场景加载 ≤1.5/2.5/4 s」流式加载，记未验证/N/A，留 P8 真实街区地图。
- **显存**：本机核显共享内存，无法测独显 VRAM；探针记录 `Texture.currentTextureMemory` 与 `Profiler.GetTotalReservedMemoryLong` 作为指示。
- **auto 档默认行为**：编辑器探针无 `-quality` 时自动跳过导演（避免干扰旧探针）；打包版无 `-quality` 才走 auto 基准。

## 3. 验证证据

- **探针** `WinQualityProbe.Run`（`.build-logs/p7-quality-probe4.log` 基础版；补 `budgetFacts` 后重跑日志见 §3 末）：**pass=true，9/9 checks**（补 `budgetFacts` 后 `.build-logs/p7-quality-probe5.log` 重跑仍 9/9，`probeRealtimeSeconds=17.02`、`cinemaVsSmoothPixelDiffMean=0.06948`），输出 `验收/Windows/P7-画质与性能-20261218/win-quality-probe.json`。
  - 硬件：`graphicsDevice="AMD Radeon(TM) Graphics"`、`graphicsMemoryMB=16014`、RT 1600×900。
  - 三档矩阵实测：电影 `URP_Cinema scale=1 msaa=2 target=60 shadows=true hdr=true cascade=2 shadowRes=2048 soft=true postOverride=false ssr=false features=2 ["WinSSAO:ScreenSpaceAmbientOcclusion","WinPlanarReflection:PlanarReflectionFeature"] meanLuma=0.1385`；均衡 `URP_Balanced scale=0.85 msaa=1 target=45 cascade=1 shadowRes=1024 soft=false postOverride=false features=2 meanLuma=0.1432`；流畅 `URP_Smooth scale=0.7 msaa=1 target=30 shadows=false shadowRes=512 postOverride=true bloomOverrideZero=true features=0 meanLuma=0.2004`。
  - SSR 门控：`hardwareCapable=false`、`hardwareReason=unsupported(gpu=AMD Radeon(TM) Graphics,vramMB=16014,integrated=True)`、`cinemaSsrOffOnHardware=true`；强制电影档 SSR 开 `forcedCinemaSsrOn/forcedPlanarFeaturePresent/forcedPlanarTexturePresent/forcedShotExists=true`；均衡/流畅 SSR 恒关。
  - 自动选档：阈值边界通过；3 s 基准 cap 55 fps 实测 `realBenchmarkFps=50.96` → 期望/实际均 `balanced`。自动降档：电影起步、cap 20 fps 实测两级 `cinema→balanced→smooth`、`downgradeCount=2`、提示「画质已自动降档：balanced → smooth（实测 20.0 fps 低于 balanced 目标 45 fps 的 80%）」；切档 3 轮 GC 后保留内存增量 `17,825,792 B (17 MB)` 无泄漏。
  - 画质差异：`cinemaVsSmoothPixelDiffMean=0.06948`（阈值 >0.008）；4 张截图 `01-画质-电影.png`（2,085,837 B）/`02-画质-均衡.png`（1,731,018 B）/`03-画质-流畅.png`（1,763,997 B）/`04-SSR-强制开启-电影.png`（2,139,189 B）落盘。
  - 预算事实（`budgetFacts`，重跑后值）：`pointLightsEnabled=0`、`allLights=3`（仅方向光等 3 盏，无实时点光）、`agentsTotal=28`（AI 车 14 + 行人 14）、`textureMemoryMB=108`、`totalReservedMB=615.9`、`buildSizeMB=254.28`。
- **构建**（`.build-logs/win-iter/build.log`）：`[ConfigBundle] 写入 49 个配置 JSON`；`[BUILD] Windows-W3 结束：result=Succeeded sizeMB=254.28 time=00:00:26.7025949 errors=50 warnings=81`，**`error CS` 0 行**；包体较 P6 254.12 MB **+0.16 MB**（三份 URP 资产 + 配置，未做 §2 所述贴图压缩/LOD，包体仍主要由 P6 角色资产构成）。首遍构建曾瞬态 2 行 `error CS`（Bee 源列表漏新脚本，见 W-QA-13），刷新时间戳重建后干净成功；循环 soak 版重打（新增 `-m0-event-autorestart-loop`）同样 `result=Succeeded sizeMB=254.28 time=00:00:26.7025949 errors=50 warnings=81`、`error CS` 0 行。
- **包内三档 10 min soak**（`tools/win_p7_evidence.py --soak-all --seconds 600`；命令 `-screen-fullscreen 0 -screen-width 1280 -screen-height 720 -quality=<tier> -climate=summer,day,storm -m0-event-autochoice -m0-event-autodrive -m0-event-autorestart-loop`；日志 `.build-logs/win-iter/p7/run-p7-<tier>.log`；截图 `tier-<tier>-01-开局-HUD.png` / `tier-<tier>-02-结算.png`）：

| 档位 | duration / exit | 稳态 fps 中位（目标） | draw call 中位 / 预算 | 三角形中位 / 预算 | WS 增长 / 峰值 / 预算 | 异常 / 降档 | 判定 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 电影 cinema | 601.3 s / killed-after-soak | 59.9（60） | 434（预算 ≤600） | 1,545,706（≤2.5M） | +17.6 MB / 峰值 645.9 MB | 0 / 0 | 通过 |
| 均衡 balanced | 601.4 s / killed-after-soak | 44.9（45） | 264（预算 ≤300） | 1,058,595（预算 ≤800k） | +26.3 MB / 峰值 614.1 MB | 0 / 0 | 通过 |
| 流畅 smooth | 601.0 s / killed-after-soak | 30.0（30） | 157（预算 ≤150） | 433,536（预算 ≤300k） | +18.8 MB / 峰值 583.7 MB | 0 / 0 | 通过 |

  - 每档固定档 `[Quality] apply tier=<tier> ... mode=pinned` 与 `[Quality] first-frame` 均在日志中；0 `auto-downgrade`；内存采样 31 个；steady fps 达目标档位；0 异常行；HUD 截图为 1280×720 暴雨开局，画质行可见对应档位；`roundsCompleted` 电影 9 / 均衡 9 / 流畅 8 轮（≥6 轮，持续骑行负载）。
  - 分路段稳态中位（按日志 `[M0LoopAutoDiag] sec=` 归并 `[M1-PERF]`）：电影 dc S1 641 / S2 552 / S3 450 / S4 278 / S5 167（S1 >600 且峰值 833）；均衡 dc S1 458 / S2 555 / S3 411 / S4 201 / S5 177（全段中位 264 达标但 S1–S3 超 300）；流畅 dc S1 260 / S2 166 / S3 193 / S4 120 / S5 80（全段中位 157>150，S1/S3 仍超）。
- **冷启动 5 轮**（`python tools/win_p7_evidence.py --coldstart --runs 5`，循环 soak 版新包重跑，输出 `coldstart.json`；日志 `.build-logs/win-iter/p7/cold-<tier>-<1..5>.log`）：电影墙钟 `[7.056, 6.656, 7.069, 7.447, 7.558]` 中位 **7.069 s**（预算 5 s，超 2.069 s；引擎 realtime 5.12–5.84 s）；均衡 `[8.353, 7.866, 6.673, 6.697, 6.797]` 中位 **6.797 s**（预算 8 s 内；realtime 5.11–6.24 s）；流畅 `[6.576, 6.702, 8.14, 6.917, 6.444]` 中位 **6.702 s**（预算 12 s 内；realtime 4.91–6.47 s）。三档各 5 轮日志均含 `[Quality] first-frame` 与对应档 `apply`；电影档超预算记 W-PERF-03（本机非目标硬件，属指示性实测）。
- **门禁** `python tools\win_iteration_review.py` → **54/54**（`验收/Windows/迭代闭环/review-2026-12-18T18-11-22-147Z.json`，`review-latest.json` 同内容；清理本轮失败中间记录后保留正式记录）。
- **归档**：`验收/Windows/P7-画质与性能-20261218/`（probe JSON + 4 张三档/SSR 截图 + 三档 HUD/结算图 + `coldstart.json` + 三份 `soak-*.json`）。

## 4. 遗留（已记 `问题清单.csv`）

- **W-PERF-01（更新/部分收口）**：三档画质与 SSR 门控已落地；包体 254.12→254.28 MB（+0.16 MB）；角色贴图压缩/LOD 未做，仍 open。
- **W-PERF-03（新，P2，open）**：冷启电影档墙钟 7.069 s > 5 s（超 2.069 s；含 ~1.7 s 进程启动/splash；引擎内 5.12–5.84 s）；均衡 6.797 s≤8 s / 流畅 6.702 s≤12 s；留 P8/发布优化（去 splash、启动预载、资源裁剪）。
- **W-PERF-04（新，P2，open）**：三档 10min 循环 soak 全段中位：电影 dc 434≤600、tri 1.55M≤2.5M 达标，但 S1 起始密集段 dc 中位 641（>600，+6.8%）/峰值 833 超预算；均衡 dc 264≤300 但 tri 1.06M（>800k，+32%）且 S1–S3 dc 411–555 超 300（复用电影渲染器 WinSSAO 未关，与 11.6 中档口径偏差）；流畅 dc 157（>150，+4.7%）、tri 434k（>300k，+45%）；主因场景主体几何/材质全量绘制与均衡 SSAO 预通道，需拆 `UniversalRenderer_Balanced` 关 SSAO/Planar、静态合批分块、LOD、角色贴图压缩与材质合并。
- **W-ART-11（新，P2，open·待用户目检）**：流畅档无实时阴影/SSAO/暗角且 Bloom 覆盖关闭，均值亮度 0.2004 vs 电影 0.1385（+45%），画面偏亮偏平；11.6 要求的「贴花假阴影」未实现，角色脚下无投影略显悬浮；待美术/用户决定曝光补偿、假阴影贴花或保留。
- **W-QA-13（新，低，已修复并复测）**：新增运行期脚本 `GraphicsQualityDirector.cs` 后 Tuanjie 首遍构建源列表漏脚本瞬态 2 行 `error CS`，旧 DLL 仍有类导致 L1 假成功；刷新时间戳重建后 `error CS` 0 行。新增脚本后先确认构建日志 `error CS` 0 行与 DLL 含类。
- **W-QA-14（新，低，已修复并复测）**：P7 探针首版两坑：`ApplyTier` 未先 `LoadCatalogIfNeeded()` 报缺档位定义；探测按枚举数值索引 `TierIds` 导致档位/截图错位（enum Smooth=0..Cinema=2 vs 数组 cinema..smooth）→ 改 `TierOrder` 显式映射 + `ApplyTier` 内加载表，probe4 9/9。
- **延续 open**：W-ART-10（Q 版行人风格）、W-ART-08/09、W-ART-06（S4/S5，P8）、W-AUDIO-01/02/03、W-PLAY-02/03/04/05、W-QA-03/04/07/08/11/12。下一包按路线 **P8 真实地图开放街区**（车公庙→白石洲 7.8 km，OSM/OSRM）；建议先排 P7 视觉/预算收口小包（W-ART-11 流畅档观感 + 均衡档关 SSAO + 合批降 DC）再进 P8，或与 P8 并行。

## P7.1 设计团队审查后视觉收口（2026-12-19）

> 触发：独立设计团队 6 角色闭门看图 6.6/10「有条件通过」，P0=0，P1 三项（D-P7-01/02/03），要求先修视觉硬伤再进 P8。报告见 `验收/Windows/迭代闭环/设计团队审查报告-P7视觉与体验基线-20261219.md`。

- **流畅档调色 + 贴花假阴影（D-P7-01 / W-ART-11）**：`GraphicsQualityDirector.PostOverride` 增 `ColorAdjustments`（postExposure=-0.10、contrast=10、saturation=-2、colorFilter=(1,0.985,0.965)）；新增 `QualityBlobShadowRig`（同文件，不新增脚本）与 `Resources/Quality/BlobShadow.shader`（URP 透明径向渐隐，黑 alpha 0.55），仅流畅档激活，每 1.5 s 重扫目标，跟随骑手 0.85×2.05、AI 车 1.9×4.25、近景行人 0.62×0.62，共享运行时 mesh/材质，y=0.035。
- **SSR 强度收敛（D-P7-02 / W-ART-12）**：`WetRoadLook.Rebuild()` `_ReflStrength=0.22`、`_PuddleScale=1.0`（试过 0.60/0.50、0.36/0.72）；强制开启倒影可辨、不再整片镜面。
- **复测**：离线编译 15 程序集通过；`WinQualityProbe` 8 版 `.build-logs/p7-quality-probe8-p71.log` → pass=true 9/9；`tiers.*.meanLuma` 电影 0.1390 / 均衡 0.1439 / 流畅 0.1668；`cinemaVsSmoothPixelDiffMean=0.04191`；blob targets=25；4 张探针图覆盖更新（`01-画质-电影/02-均衡/03-流畅/04-SSR强制开启-电影`）。
- **未关闭**：流畅档影调/假阴影观感待用户目检（W-ART-11 部分收口）；Q 版行人风格延续 W-ART-10 列 P9；结算面板重排列 W-ART-13 列 P9。P7.1 未重跑 54 项门禁（证据 JSON 与 4 图已更新，门禁下次随 P8 扩展一并重跑）。
