# Windows / Unity 线阻塞盘点（第 3 批 · 2026-12-21 收口）

> **2026-12-21 晚间更新（P7.2 收口，下文原表保留为当日白天盘点快照）**
>
> 当日 19:30–21:15 用团结 2022.3.62t20 实改 `game/` 并批处理重建（build6），包内探针/冷启/三档 10min soak 重新取证，证据目录 `验收/Windows/P7.2-性能预算收口-20261221/`、报告 `验收报告.md`。
>
> | 编号 | 更新后状态 | 依据 |
> | --- | --- | --- |
> | `W-PERF-03` | **已闭环（核显指示）** | 去 splash；冷启 5 轮墙钟中位 电影 2.701 s（原 7.069）/均衡 2.674/流畅 2.679，`coldstart.json` |
> | `W-PERF-04` | **已闭环（核显指示）** | 均衡拆 `UniversalRenderer_Balanced`（0 特性）；新增 `NpcVisualLod`（电影档 32 m 距离 LOD、均衡/流畅全代理，共享低模 ~300 tri/车）；流畅隐藏 4 组装饰；假阴影合批 1 DC；三档 soak 稳态中位 dc/tri 见 `soak-*.json` 与报告 §3.2 |
> | `W-PLAY-06` | **已闭环（P10 落地，本轮复核）** | `win-p10-probe.json` settings：`面板 画质 自动/…` pinnedBalancedOk/pinnedCinemaOk/qualityPrefOk=true；P7.2 探针 HUD 三档画质行与自动选档/降档链通过 |
> | `W-PLAY-07` | **已关闭（P10/P11 落地，本轮复核）** | `win-p10-probe.json` mainMenu/startCityReload/pauseFreezeAndResume/returnMenuAndRestart；P11 报告 52/52；城市车流为纯视觉氛围车（无碰撞/变道）仍记在问题清单 |
> | `W-ART-11` | 自动化过，**待人工目检** | 新流畅/均衡图 `02/03-画质-*.png`：假阴影合批后仍可见（targets=25, 1 DC）；AI 近中景改低模代理的观感需人工复评 |
> | `W-ART-10` / `W-ART-18` | 仍待人工/美术 | 本轮未改行人/城市资产 |
> | `W-AUDIO-01` 听感、Android release 签名、OpenHarmony、iOS、CI | 不变（待人工/账号） | 同下表 |
>
> 另：soak 暴露并修复 `AICruiser` 永久停死 bug（Follow→Avoid 状态在前车离开探测圈后不会回 Cruise，车流连锁 0 km/h 把主角卡死）。修复前 cinema/均衡/流畅 soak 循环 600 s 只跑 3/4/4 轮，修复后 见 `soak-*.json` `roundsCompleted`。

**结论（白天盘点时点）：未清零，诚实挂账。** 本轮聚焦 Web 发布候选与发行准备，未修改 `game/` 代码、未重跑团结构建/Windows 探针；以下阻塞项沿用最近证据（`验收/Windows/迭代闭环/`、`验收/M0/多端构建与发布-20261220/`）。

## 授权与环境

- 本机 `C:/ProgramData/Tuanjie/Tuanjie_lic.ulf` 实际 StopDate **2026-12-23 16:34:47**（2026-12-21 03:20 自动刷新，剩余 53.2h）；计划任务 `SZDQ-TuanjieLicenseRefresh` 每天 03:20 检查，日志 `.temp/tuanjie-license-refresh.log`。当前授权不阻塞本地构建。
- 本机为核显/无头批处理环境，P7 性能数据是**指示性**，不能替代目标独显/低端真机验收。

## 阻塞项清单

| 编号 | 状态 | 现象与数字 | 根因/建议下一步 | 归属与能否本机闭环 |
| --- | --- | --- | --- | --- |
| `W-PERF-03` | open | 电影档冷启墙钟中位 7.069 s > 5 s（引擎 realtime 5.12–5.84 s，差约 2 s 为进程启动/splash） | 去 splash 或首屏异步预载/缩短启动 UI；需重跑冷启 5 轮复测 | 可改代码，但需重建 + 冷启探针；本轮未动 |
| `W-PERF-04` | open | 电影 S1 起始段 dc 中位 641 / 峰值 833 > 600；均衡 tri 1,058,595 > 800k（S1–S3 dc 411–555 > 300）；流畅 dc 157 > 150、tri 433,536 > 300k | ① 拆 `UniversalRenderer_Balanced`，关 WinSSAO/PlanarFeature；② 流畅档材质/网格静态分块 + GPU Instancing/合批降 dc/tri；③ 角色/建筑 LOD、贴图分级；需重建复测 | 需要 Unity 工程改动与多轮构建/探针；本轮未动 |
| `W-ART-11` | open（部分收口） | 流畅档偏亮偏平、缺贴花假阴影；P7.1 已加 ColorAdjustments + 25 目标贴花假阴影（meanLuma 0.1668），仍需用户目检 | 人工目检/签收；如需再调再改 URP 资产 | 待人工 |
| `W-ART-10` | open（P2） | Gobkit 3 头身 Q 版行人与写实 Antony 骑手/街景同框风格割裂 | 零预算下统一比例/色板/材质，或设置项「简化行人」，或替换写实低模；需重导 manifest/CREDITS | 美术/资产决策，本轮未动 |
| `W-ART-18` | 已修复·待复评 | 低模/像素质感：P8.1b 店招橱窗图集、P8.1c 高模增强（树冠/远景/终点广场）已处理四残项，独立复评未做 | 安排独立设计复审，不以原型截图作写实宣传 | 待人工复审 |
| `W-PLAY-07` | 部分关闭·P8.1d | 城市线仍仅 `-city` 入口、无主菜单/暂停；P8.1d 补 10 辆纯视觉程序化车流（无碰撞/变道/红绿灯/跟车/玩法判定） | P9/P11 入口与主菜单背景、街道生命；或明确城市线定位为独立开放街区模式 | 需产品决策 + Unity 改动，本轮未动 |
| `W-PLAY-06` | open（P2） | 无游戏内画质设置 UI，仅启动参数 `-quality=`/自动档；玩家看不到当前档位与 SSR 状态 | 在暂停/设置面板加三档切换与当前档/SSR 状态展示 | 可落地但需 Unity UI + 构建验证；本轮未动 |
| `W-AUDIO-01`（P5/P5.1 听感） | 待用户 | 48 项 Vorbis + AudioDirector 母带稳态 −25.9…−24.9 LUFS，自动探针 22/22；真耳听感未签收 | 用户试听签收，或再次盲听比较 | 待人工 |
| Android release 签名 | 阻塞 | 仅 debug APK（101.8 MB，arm64-v8a+x86_64，0.1.0/code 1）；release keystore 无 | 人工提供 keystore/密码并签名验证 | 待人工 |
| OpenHarmony | 阻塞 | `.app` 出包但 HAP 验签失败（无签名块），真机未装 | 人工提供正式签名材料并复验 | 待人工 |
| iOS | 未开工 | 仅未签名 Xcode 工程，无构建/签名/真机 | 负责人拍板是否纳入发行计划，准备 Xcode 环境 | 待人工拍板 |
| CI Android/WebGL | queued | GitHub 托管 runner 不满足团结云私有 runner（`windows-server-2022-tuanjie-1.11.3-mobile-8c-16g`）与内部 `actions/tj-*` | 迁公开 runner、改自托管或改本地取证发布 | 待人工/账号决策 |

## 本轮未改 Unity 的原因

1. 上述可改项（冷启、均衡/流畅渲染拆档、画质设置 UI）都需 Unity 编辑器批处理构建 + 包内探针/多轮冷启回归，当前 Web 收口占用同一台机器且无独立真机/独显验证；
2. `W-ART-10/11/18` 与听感属于美术/人工签收，无法用无头自动化替代；
3. 本轮已把 Windows 残余与人工事项完整写入 `发行准备/发布前人工事项清单.md`，避免被误当成已清零。

## 下一步建议（接手顺序）

1. 先确认 Web 是否正式主线；若是，Windows 线只做发布前最小阻塞（release 签名/崩溃与冷启）；
2. 若继续 Windows P9/P11：先做 `W-PERF-03` 冷启与 `W-PERF-04` 均衡拆档（收益最大、可探针量化），再做 `W-PLAY-06` 画质设置 UI；
3. `W-ART-10` 需定角色风格方向；`W-ART-18/W-PLAY-07` 走独立复审与产品取舍。