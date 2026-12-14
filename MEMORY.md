# 长期记忆

只写稳定、跨任务有用的事实。带日期的是核实日期。需求与决策的细节在需求文档和 `决策记录.md`，这里只留索引。

## 项目定位

写实向城市通勤骑行游戏「深圳电鸡模拟器」：主角下班骑电动车从写字楼回城中村，一局 20–35 分钟，6 段路线约 5.6 km（需求文档 6.1）。

## 已确认决策（索引）

详见需求文档 0.3 与第 15 章。

- 主引擎：团结引擎 1.11.3（Unity 中国，2022.3.62t20）
- 零预算：云服务、工具订阅、开发者账号均不支出
- 平台：Android / 鸿蒙 / iOS / Windows / Web；Linux 非必需；优先级 移动端 → PC → Web
- iOS 走云端 CI，不上架；Android 官网直接分发 APK；鸿蒙与 Windows 免费则上架
- 全球发行，路径 D：生成模型用 TRELLIS.2，不用混元生成随游戏分发的资产
- 美术保持写实：CC0 扫描材质 + HDRI + 程序化几何
- 主角深度自定义；规则数据驱动
- UI 风格：手机系统风格；材质为全面玻璃（自适应着色：场景压暗 35%，面板按背后亮度逐处加深；不做实时折射；2026-12-12 用户选定）
- 显示字体：得意黑 Smiley Sans（OFL 1.1，带保留字体名；子集改名 SZDQ Display，许可文本在 `UI设计/字体/`）；2026-12-13 用户确认维持；数字单独用 Barlow SemiBold（OFL 1.1）；繁体版整包换思源黑体 Heavy
- 仓库公开；全程 agent 开发，人工只验收
- 电机声：啸叫主频 = 6 × 电气频率（30.505 Hz × km/h，25 km/h 时 763 Hz）；负载只改响度与音色，不改音高；离线参考合成与验证在 `音频/电机声/`（2026-12-13）

## 账号与环境（2026-12-12 核对）

- 已注册并登录：GitHub、团结引擎（Unity 中国账号）、华为开发者（主账号已认证）、Kaggle、Hugging Face、Cloudflare、Microsoft 合作伙伴中心、混元 3D（创作入口现跳 Miora）
- 代码仓库：https://github.com/zgqy379/shenzhen-ebike-simulator （公开，2026-12-12 建立并推送）
- Colab：用户自行打开过标签页，登录状态未核验
- 本机：无独立显卡、无 macOS、无苹果设备
- 团结引擎：编辑器已装，版本 2022.3.62t20 = 1.11.3（2026-12-12 只读核对，装在 D 盘；用户确认按已装版本改文档）；**Hub 实际未安装**（无 exe、无卸载项，只剩配置目录与日志）；2026-12-13 已装 Android 与鸿蒙构建支持模块（各约 6.8 GB，含 SDK / NDK / OpenJDK 17 / Node 24.14.1 / 鸿蒙 SDK 26.0.0.38），iOS 模块不装；2026-12-13 上午批处理与 GUI 均停在许可检查（退出码 1，`No valid Unity Editor license found` / `No ULF license found`），**同日下午已激活**：Windows 构建日志出现 `Successfully updated license`、`Build succeeded`、`isNoWatermarkBuild=1`、退出码 0；`licenseExpirationTime='1797320348'`（UTC 2026-12-15 07:39:08），为个人版 2 天试用，**到期前必须由人工处理授权**。官方 Hub 1.4.9 安装包已下载到既有下载目录并校验 SHA-256，启动安装被系统取消
- 已安装（2026-12-12 只读核对）：DevEco Studio 26.0.0.851 与 OpenHarmony SDK API 26（26.0.0.105），SDK 路径由环境变量 `DEVECO_SDK_HOME` 指向；Android SDK 与 NDK（build-tools 34 / 36 / 37、platforms android-31 至 36.1、NDK 27 / 28，无 cmdline-tools）；系统 `JAVA_HOME` 是 JDK 25；鸿蒙与 Android 的构建都还没验证过
- 构建以模块自带的工具链为准（2026-12-13 装好）：Android 用模块里的 SDK（platforms 33 / 34 / 35、build-tools 34.0.0、NDK r23b）与 OpenJDK 17.0.17；鸿蒙用模块里的 SDK 26.0.0.38、Node 24.14.1、OpenJDK 17.0.17。系统里的 Android SDK / JDK 25 不参与引擎构建
- 团结引擎鸿蒙的官方要求（2026-12-12 查手册 1.11）：DevEco Studio ≥ 5.1.0 Release、OpenHarmony ≥ 5.0.1（API 13）；鸿蒙构建支持模块自带 OpenHarmony SDK、Node.js 与 OpenJDK；模拟器需 1.7.1 及以上
- 本环境可用：内置 AI 生图、Playwright 自动化测试。2026-12-13 实测当前 PATH 的 Python 没有 Playwright；可用解释器是 DoubaoWork 沙箱运行时 `sandbox_runtime/bases/ca52cca8393ceb2a8741a52854fa7fa0/python/python.exe`（位于本机应用数据目录，不写入交付文档），已装 playwright、pillow、fonttools、brotli，并用 `channel="msedge"` 驱动 Edge。**另可直接用 `~/.workbuddy/binaries/python/versions/3.13.12/python`（已装 pillow 13.0.0）做图片合成**，不依赖上述沙箱解释器
- **内置生图服务凭据已恢复**（2026-12-13 13:20 实测 6 次调用全部成功）。同日上午记录的「三次 `Invalid credential`」是临时故障，结论已过期，不要再据此判断生图不可用。接手时若又遇到失败，先实跑一次再下结论
- 沙箱 Python 没有 numpy（2026-12-13 实测）；脚本尽量只用标准库

## 渠道约定

- 需要登录态、Cookie 或人工登录的真实站点操作，用本机 ego(lite) 真实浏览器；不用无头浏览器或临时 profile 替代
- 浏览器里只导航和点入口，不填表、不提交；需要人操作时把控制权交还用户
- 生图用内置生图服务，不切换到其它生图服务

## 美术硬约束

- 写实、电影感、青橙调色、深圳湿热气候；提示词见 `美术方向/美术方向基准.md`
- 非机动车道按真实宽度画：约 1.5–2 m
- 概念图不带 HUD；HUD 单独设计后叠加
- 远景不出现形似真实地标的高楼；不出现可读品牌名、真实商标、警用标识

## 字体许可（2026-12-12 核实）

- 随游戏分发显示字体，只用能改名、能子集化的 OFL 字体：得意黑、抖音美好体、站酷系列、思源 / Noto、Barlow、Oswald、Bebas Neue
- 手机厂商字体（HarmonyOS Sans、MiSans、OPPO Sans）条款结构相同：允许嵌入或捆绑**未修改**副本、须显著署名、**禁止修改（不能子集化）**、**许可可撤销**；整包 10–20 MB 级
- 优设标题黑、庞门正道标题体禁止嵌入式用途；阿里巴巴普惠体禁止修改与再分发字体文件；方正免费字体的免费范围不含游戏嵌入
- 得意黑 8335 汉字、抖音美好体 6763 简体汉字，两者都不含繁体；繁体需要回退字体（详见 `UI设计/08-字体选型对比.md`）

## 文档维护

- 需求文档是唯一需求来源
- 需求文档第 15 章是产品决策记录
- 验收标准在根目录 `验收标准.md`，是 agent 交付与人工验收的依据
- 所有文本文件用 LF 换行

## 已知坑（详见 `经验沉淀/`）

- 生图服务会拒绝把儿童置于危险中的画面
- 生图并发 8 张时偶发服务端断连，原样重试即可
- `edit_file` 会把 Markdown 全文改成 CRLF
- 本机 Git 只支持 schannel，但全局配置写了 `http.sslBackend=openssl`，HTTPS 操作会报「Unsupported SSL backend」；用 `git -c http.sslBackend=schannel` 临时覆盖，不改全局配置
- Trae 会话的 shell 里设了 `GH_TOKEN`（`ghu_` 开头的 App 用户令牌）：`git push` 会拿到 `x-access-token` 并返回 403 `Permission … denied`。单次推送可临时取消该变量并改用 `gh auth git-credential`（钥匙串里的 OAuth 令牌有 `repo` 权限），不改配置（2026-12-13 实测）
- github.com 有时解析到连不上的 IP（api.github.com 正常）：用 `git -c http.curloptResolve=github.com:443:<可达 IP>` 临时指定，证书仍按 github.com 校验
- **检查换行符不要用 `grep -c $'\r'`**：Git Bash 下 `$'\r'` 被当成空模式，会匹配每一行，数字等于文件总行数，看起来像全文 CRLF。改用 Python 读字节 `raw.count(b'\r')` 判断（2026-12-13 实测）
- **社区性能数字不可引用**：搜索到的 Unity 移动端耗时数据多数来自疑似批量生成的内容站（tsight.io、mhpn.cn、xmohe.com、blog.gitcode.com 等），互相矛盾且含「可维护性提升 60%」这类无法测量的编造指标。技术依据只认 Unity 官方文档

## M1 事件框架（2026-12-14）

- 12 事件框架在 `game/Assets/Scripts/Events/`（纯 C# 核心）+ `game/Assets/Scripts/Events/Unity/EventDirectorModule.cs`（IGameModule）；数据仍以 `Config/Events` 为唯一来源，罚款取 `Rules/penalties.json`，后果取 `Tuning/event_outcomes.json`
- 事件 JSON 目前**没有机器可读的 `trigger.rule`**，用 `M1TriggerTable` 内置映射兜底；数据侧补 `trigger.rule` 后配置优先（结构见 `game/Assets/Scripts/Events/README.md`）
- 离线自检：`dotnet run --project game/Tools/events-selftest/EventsSelfCheck.csproj`（261 项，无编辑器、无许可）；证据 `game/Logs/m1-events.json`（本地不入库）；配置快照在 `game/Tools/events-selftest/fixtures/`
- 口径：微应对不改结果（affectsOutcome 必须 false）；罚款区间取金额绝对值最小一端；danger 超时按未发生后果；见闻录只解锁一次；事件间隔取 densityIntervalSeconds（S3 8–12 s）
- ConfigLoader 对现有配置报 54 条诊断（Events origin 散文、event_outcomes/UI 缺 id、weather 引用悬空），属数据侧待收敛，不影响框架直接读原始 JSON

## M1 Agent 框架（2026-12-14）

- 四类 Agent + 数据驱动行为树在 `game/Assets/Scripts/Agents/`：黑board、10 类节点（Sequence/Selector/Parallel/Inverter/Repeat/Cooldown/Condition/Action/Wait）、`BehaviorTreeLoader`、`DrivenAgent`、`AgentScheduler`、`BehaviorStats`
- 行为树与参数全部来自 `Config/AI/*.bt.json`、`agent_params.json`、`scheduler.json`；速度锚点：骑手 25–45 / 电动车 15–25 / 机动车 30–60 km/h、行人 1.2–1.5 m/s
- 信号出口 `AgentSignalKind`（RiderPass/HeadOn/ParkedBlock），不依赖 `SZDQ.Events`，由上层映射；离线已验证 → T01 / T03 / T04
- 调度口径：S3 峰值系数 1.0（19:00 0.6 / 21:00 0.4 / 23:00 0.15）；同屏预算 250（高档）、骑手上限 40；分频 60/15/5 Hz（W8 未拍板）；±100/300 m 视野外回收
- 自检：`dotnet run --project game/Tools/agents-selftest/AgentsSelfCheck.csproj`（82 项），证据 `game/Logs/m1-agents.json`（本地）

## M1 手感模型（2026-12-14）

- 六参数手感模型在 `game/Assets/Scripts/Rider/`（`HandfeelProfile` / `RiderDynamics` / `HandfeelMeasure`），纯 C#、固定 1/120 s 步长，数据只读 `Tuning/handfeel.json`
- 实测（离线）：0→20 km/h 4.508 s；20 km/h 干地刹车 3.177 m；小雨/暴雨 ×1.202/×1.403；低速转弯半径 1.80 m（20 km/h 3.68 m）；倾角 18.0°；120 s 峰值 25.00 km/h（硬上限）；电量 1.000%/100 m；剐蹭硬直 0.6 s
- 口径：需求锚点为真——`derived.brakeDecelMps2Dry=2.425` 与 3.2 m 不自洽（应为 4.82），加载时按锚点反推并记上游诊断；电量测量须固定 20 km/h 跑满 100 m，滑行测会得 0.51%
- 自检：`dotnet run --project game/Tools/handfeel-selftest/HandfeelSelfCheck.csproj`（21 项），证据 `game/Logs/m1-handfeel.json`（本地）
- trigger.rule 补丁：`game/Tools/trigger-rule-patch/` 生成 12/12 配置可解析的 `trigger.rule`（`out/Events/*.json`，未采用）；数据会话评审后复制回 `Config/Events`，`trigger_source` 应全变配置自带

## M1 界面检查与三档 HUD（2026-12-14）

- `game/Assets/Scripts/UI/HudSpec.cs`：读 `UI/hud.ride.json`，断点 0–479/480–720/721+、字号 14/16/18、触控 ≥48；`VisibleFor(tier)` 按需求 5.6 过滤（小屏只 GaugeSpeed/BatteryArc/TimeChip）
- 跨文件一致：横幅同屏 2/3.6 s/danger 常驻/色条 4 px 与 event_prompts 一致；Toast 2.8/4.0 与 subtitles 一致
- **已知冲突（未改数据）**：hud.ride 的 small tier 多出 EventBanner/Toast/ContextKey/CinematicBadge/PhonePauseKey（需求只留速度/电量/时间）；bottom-center 与 top-right 多元素无叠放顺序；PhotoEntry 属 W7
- 自检：`dotnet run --project game/Tools/ui-selftest/UiSelfCheck.csproj`（65 项，conflicts 8 / pending 1），证据 `game/Logs/m1-ui-checks.json`（本地）

## M1 输入抽象（2026-12-14）

- `game/Assets/Scripts/Input/Core/`：`InputPipeline`（多设备→最近活动→死区/灵敏度/回正/巡航）+ `InputSpec`（读 `UI/input_hints.json`：9 动作、200 ms、48/56 dp、5 辅助、手柄 3 类）
- `HasActivity` 必须是「本帧新输入事件」：按住不放不产生事件，否则触屏每帧抢设备、键鼠切不过来
- 辅助口径（假设值待实测）：灵敏度 0.7/1.0/1.3；自动回正 2.5/s；自动巡航油门 `(目标−当前)/4`；刹车优先、手动油门不被覆盖；重力感应默认关、死区 0.1
- 自检：`dotnet run --project game/Tools/input-selftest/InputSelfCheck.csproj`（42 项），证据 `game/Logs/m1-input.json`（本地）
- 输入帧→手感接线 `game/Assets/Scripts/Rider/RiderInputBinding.cs`：油门/刹车/|转向| 进 `RiderDynamics`，倾角按 |转向| 缩放（满舵 18°）；过弯自动减速用 `a=tan18°·g≈3.19`、`v=min(25,√(a·r))`，超限按 `(v−limit)/limit×2` 补刹并清油门、玩家刹车优先；20 km/h 满舵上限约 12.3 km/h、5 km/h 满舵 8.6 km/h 不触发
- 接线自检：`dotnet run --project game/Tools/rider-binding-selftest/RiderBindingSelfCheck.csproj`（16 项），证据 `game/Logs/m1-rider-binding.json`（本地）。**踩坑**：倾角断言必须 20 km/h 单帧取样，跑几秒后已被自动减速到约 14 km/h，倾角只有 14.19°
