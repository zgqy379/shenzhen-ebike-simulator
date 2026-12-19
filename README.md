# 深圳电鸡模拟器

写实向城市通勤骑行游戏：主角下班骑电动车从写字楼回城中村。一局 20–35 分钟，六段路线约 5.6 km。

## 当前阶段

截至 2026-12-19（细节以 `任务看板.md` 最后几节为准）：

- **引擎与授权**：`game/` 为团结引擎 1.11.3 的 URP 工程；ULF 个人版是短效滚动授权，需保持 Tuanjie Hub 登录，批处理日志实测有效至 **2026-12-21 13:48**（不要按旧文档的 12-18 判断）。Windows、Android（含 arm64+x86_64 多架构）与 OpenHarmony 安装包均已在本机构建产出，iOS 只出未签名 Xcode 工程；Android 模拟器数据**不作真机性能基线**。
- **真机现状**：已在 **OPPO Pad 3 Pro 高档平板**做 M1 性能与 30 min soak 实测（证据 `验收/M1/真机-OPPO-Pad3Pro-20261215/`）；**仍缺中端 Android 基准机**，鸿蒙正式签名与 iOS 真机未验证；移动端性能硬门槛仍未解除。
- **Windows 线**：迭代闭环已完成 P1–P7 七轮——P1 气候系统 v1.1（四季×五时段×七天气）、P2 五段章节与真实位移里程、P3 事件库 58 条 + 7 结局、P4 气候特效与街景生命、P5 五层音频 + P5.1 听感返工（48 项 Vorbis 资源 + AudioDirector + 分类母带 + AudioMasterGuard 主总线保护，稳态由约 −17.5 降到 −25.9…−24.9 LUFS，待用户试听签收）、P6 角色与动画（Antony 68 关节骑手 IK 三姿态 + 9 行人骨骼撑伞投影 + 车壳曲面）、P7 三档画质与性能（电影/均衡/流畅 URP 管线 + 3 秒自动基准选档/80% 持续 8 秒自动降档 + SSR 独显门控 + 三档 10min 循环 soak/冷启 5 轮；本机核显为指示性实测：三档帧率 59.9/44.9/30.0 fps、内存无泄漏；电影全段 10min dc 中位 434≤600/tri 1,545,706≤2.5M 达标但 S1 起始段 dc 中位 641/峰值 833 超，均衡 tri 1,058,595>800k（dc 264≤300 但 S1–S3 超），流畅 dc 157>150、tri 433,536>300k，电影冷启墙钟 7.069s>5s，如实记 W-PERF-03/04 open；流畅档偏亮偏平且无贴花假阴影记 W-ART-11 待用户目检）；P7.1 设计团队闭门看图 6.6/10 有条件通过后收口（流畅档 ColorAdjustments + 25 目标贴花假阴影、SSR 强度收敛 0.22，探针 8 版 9/9、meanLuma 流畅 0.1668；W-ART-11 部分收口待目检、W-ART-12 已修复、W-ART-13 列 P9）。最新门禁 `tools/win_iteration_review.py` **59/59**、P7 画质探针 **9/9**、P6 角色探针 **15/15**、P5 音频探针 **22/22**（含 P5.1 `masterGuard`）。证据见 `验收/Windows/迭代闭环/` 与 `验收/Windows/P1-气候系统-20261218/` 至 `P7-画质与性能-20261218/`；P5.1 证据在 `音频/M1五层/P5.1听感返工/`。**P5/P5.1 听感签收与 P7 人工目检/签收待用户**。
- **Web 线**：`web/play/` 已迭代 4 轮，含 800 m 经典线与独立真实地图开放街区 `city.html`（车公庙→白石洲 **7.8 km**，OSRM/OSM 走廊，高模 IK 骑手与行人骨骼动画，SSR+GTAO+Bloom 三档画质，PWA v9 两层预缓存）。最终回归：`play-smoke` **69/69**、`city-smoke` **55/55**、`iteration-review` **58/58**，5 位专家迭代 4 复测归档于 `验收/M0/专家团试玩-20261218/`；GitHub Actions `Web Play Smoke` run `50318567234` **success**。本轮 Web 性能自检证据在 `验收/M0/Web自检改进-20261217/`。
- **数据与台账**：M1 数据底座、配置、事件、Agent 与装配接线以纯 C# 程序集落地；2026-12-19 复跑离线门禁全绿：SelfCheck **266/0**、事件 386/0、Agent 82/0；资产台账 `game/Assets/Config/AssetLedger.json` 登记 **310** 项，`tools/verify_asset_ledger.py` **PASS（310 条 SHA-256 全一致）**；`CI/verify_project.py --root .` 为 **OK 28 / WARN 0 / FAIL 0**；`verify_m1_config` / `verify_audio_routing` / `verify_meta_guids` / `verify_no_secrets` 全部通过（`Rules/endings.json`、`Rules/events_library.json` 已补 `id`/`sources`）；`verify_m1_consistency` 保留 19 类已知口径冲突挂账。
- **边界**：不宣称达到 3A / GTA6 级；中端 Android 与移动 GPU 帧率、真机触屏端到端、长时 soak、音频听感签收、CI 真机通道均未验证。需求文档 v0.4、UI 原型、概念图、音频与 CC0 材质资产已产出。

## 平台与引擎

- 平台：Android / 鸿蒙 HarmonyOS / iOS / Windows / Web；平台优先级以需求文档 11.13 为准（Windows → Web → 移动端）；Linux 非必需
- 主引擎：团结引擎（Tuanjie）
- 依赖口径：`game/Packages/manifest.json` 声明 URP `14.0.6`，团结 1.11.3 内置实际解析为 `Library/PackageCache/com.unity.render-pipelines.universal@14.2.0-t1`（builtin 覆盖）；文档与探针以实际 14.2.0-t1 为准。
- 约束：零预算；全球发行；规则数据驱动；主角深度自定义

## 开发方式

全程由 AI agent 开发与设计，人工只做验收。每一步改动都要有可执行的验证证据，没有证据的「完成」不算完成（需求文档 12.10）。

## 目录

| 路径 | 内容 |
| --- | --- |
| `深圳电鸡模拟器-需求文档.md` | 需求文档，唯一需求来源 |
| `AGENTS.md` | agent 协作入口：必读顺序、目录约定、协作规则 |
| `MEMORY.md` | 长期记忆：稳定约定、账号与环境事实、已知坑 |
| `决策记录.md` | 决策日志 |
| `任务看板.md` | 任务、负责人、状态、验收标准 |
| `验收标准.md` | 八个维度、硬门槛与质感项、里程碑验收单 |
| `技术架构设计.md` | 模块、目录、数据驱动、agent 工作流（草案） |
| `M0-启动清单.md` | 首次构建与技术 Demo 的前置、步骤、证据与回写位置 |
| `web/` | Web 轻量原型（Three.js）：可骑行场景与玻璃 HUD，评审用，不是产品线 |
| `web/play/` | Web 成品线（Three.js r160）：五段章节 58 事件 + 四季×五时段×七天气 + 五层音频 + PWA 离线，以及独立「真实地图开放街区」`city.html`（车公庙→白石洲 7.8 km · 自由兜风 / 路线挑战两档、暂停面板与退出确认、高模骑手 IK、行人骨骼动画、SSR+GTAO+Bloom 三档画质、PWA 首包 6.01 MB 两层预缓存）；2026-12-18 完成专家团试玩三包修复与迭代闭环（自检 `web/checks/iteration-review.cjs`、记录 `验收/M0/迭代闭环/`）；见 `web/play/README.md` |
| `web/showcase/` | Web 高保真标杆街段（Three.js r160）：228 m 全天候街道、湿路平面反射、图集招牌、三套预设，画面标杆与 Windows 端迁移参照；见 `web/showcase/README.md` |
| `经验沉淀/` | 踩坑与经验 |
| `美术方向/` | 概念图、美术方向基准、HUD 示意与 HUD 设计 |
| `UI设计/` | 界面清单、线框规格、UI 参数、原型、字体 |
| `音频/` | 电机声的参考合成、样例与频谱验证 |
| `交接提示词.md` | 上一轮 agent 的交接说明 |

## 阅读顺序

1. `AGENTS.md`
2. `深圳电鸡模拟器-需求文档.md`（第 0、11、12、13 章优先）
3. `MEMORY.md`
4. `决策记录.md`
5. `任务看板.md`
6. `验收标准.md`
7. 与自己任务相关的专题文档

## 许可

本仓库的许可尚未选择。第三方字体与素材的许可文本随文件附带，例如 `UI设计/字体/SZDQ-Display-OFL.txt`（得意黑 Smiley Sans，OFL 1.1）。

**Powered by Stability AI** — M0 外卖保温箱使用 Stable Fast 3D 图生 3D 生成，遵循 Stability AI Community License；完整第三方声明与协议副本见 `THIRD_PARTY_NOTICES.md`、`资产/图生3D/LICENSE_stability_community.md` 与构建内 `StreamingAssets/THIRD_PARTY_NOTICES.txt`。

## 图片说明

`美术方向/` 的概念图与 `UI设计/` 原型里的图片均由 AI 生成，不是实拍，也不代表最终游戏画面。

- Web 迭代 2（2026-12-18）：在迭代 1 基础上收口经典店铺选择层/事件密度/结局进度/第一人称/暂停行程/错误重试/无障碍、城市转向提示/无名支路兜底/触屏回路线/遮罩 inert、合规招牌与音频预缓存清理；专家团 5 角色复测已归档，报告见 `验收/M0/迭代闭环/评审报告-迭代2.md`。

- Web 迭代 3（2026-12-18）：城市 7 打卡 + 3 补给内容层、偏航渐进骑回、经典店铺分层商品 + 已购门头标记、触屏/竖屏事件卡避让、S5 深巷布纹衣物与巷尾封缝、两模式结算统一、城市竖屏提示、经典遮罩 inert 对称与摇杆 slider 语义、toast 移出 HUD；新增低端 GPU 近似探测（桌面核显 46.4fps / SwiftShader 4.8fps）；全量回归 play 69/city 45·42/review 49 全绿，专家团 5 角色迭代 3 复测归档，报告见 `验收/M0/迭代闭环/评审报告-迭代3.md`。

- Web 迭代 4（2026-12-18）：城市补齐基础交互——F/触屏喇叭（合成双振荡器音）、V 三视角（追尾/第一人称/远景）、T 拍照模式（冻结/环绕/双指缩放/PNG 下载）、E 路边店对话分支（补给/问路/先走）、4 类路遇事件（冻结二选一并重排）；车道虚线转弯口跳过切角 + 长直路 25 里程牌/9 候车亭；经典 7 店门头琥珀高亮（目标脉动/已购常亮）+ 气泡锚定门头与下箭头；S5 深巷墙面贴图平铺修长条白带、AC/塑料筐压暗贴墙、管线入墙、巷尾暗墙封缝；新增真机入口与 10 分钟自测清单 `验收/M0/真机自测-迭代4.md`；全量回归 play GPU/lite 69、city GPU 55 / lite 52、iteration-review 58 全绿，专家团 5 角色迭代 4 复测归档，报告见 `验收/M0/迭代闭环/评审报告-迭代4.md`。
