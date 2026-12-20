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
- 电机声实现收敛（2026-12-14）：参数单一事实源 `音频/电机声/motor_params.json`，权威核心 `motor_synth.py::synthesize()`（纯标准库），`tools/audio/synth_m1_audio.py` 薄封装复用，`MotorSound.cs` 为受控副本；一致性由 `tools/audio/verify_motor_parity.py` 机器校验（30 项）。此前 synth_m1_audio 的 motor_sound() 是近似重写（速度门线性裁剪、无微抖、齿轮与胎噪口径不同），已废弃。
- M1 分支接线（2026-12-14）：main 已并入 data-foundation（Core/Config/Save/Game/Agents/World/Input/UI/Platform 九模块＋asmdef＋Tests）与 events-framework（BT 运行时＋四类 Agent＋事件框架 386 项）；改动前需知：feature/* 分支可能已有同类成果，先查 `.dumate/task-*.md` 与各 worktree，避免重写。
- M1 五层音频资产：全部程序化自研（自制、可商用免署名、无第三方录音），脚本 `tools/audio/synth_m1_audio.py`（numpy 合成 + ffmpeg ebur128 实测），产物 `音频/M1五层/`（底噪 3 / 环境 5 / 载具 5 / 事件 20 / 配乐 2，共 35 个 44.1 kHz 16-bit WAV）；响度口径＝分层目标 底噪 −33 / 环境 −26 / 载具 −20 / 事件 −16 / 配乐 −21 LUFS，混音总线实测 −16.0 LUFS（2026-12-14，含第二轮补缺口：护栏碰撞、远处工地、空调外机群、喊话器独立素材）
- 响度测量口径（2026-12-14 定）：持续/循环类用 LUFS-I，短瞬时事件用 LUFS-M max（瞬时值）；本机 ffmpeg 9.0.2 的 ebur128 不打 framelog，瞬时值要用 `ffprobe -f lavfi amovie=...,ebur128=metadata=1` 读 `lavfi.r128.M`，且 lavfi 解析不了 Windows 绝对路径（盘符冒号会被截断），必须用相对仓库根目录的路径 ＋ `cwd`

## 账号与环境（2026-12-12 核对）

- 已注册并登录：GitHub、团结引擎（Unity 中国账号）、华为开发者（主账号已认证）、Kaggle、Hugging Face、Cloudflare、Microsoft 合作伙伴中心、混元 3D（创作入口现跳 Miora）
- 代码仓库：https://github.com/zgqy379/shenzhen-ebike-simulator （公开，2026-12-12 建立并推送）
- Colab：用户自行打开过标签页，登录状态未核验
- 本机：无独立显卡、无 macOS、无苹果设备
- 团结引擎：编辑器已装，版本 2022.3.62t20 = 1.11.3（2026-12-12 只读核对，装在 D 盘；用户确认按已装版本改文档）；2026-12-12 核对时 Hub 未安装（只剩配置目录与日志）；**2026-12-13 下午 Hub 已安装并运行**，许可也已激活，见下文；2026-12-13 已装 Android 与鸿蒙构建支持模块（各约 6.8 GB，含 SDK / NDK / OpenJDK 17 / Node 24.14.1 / 鸿蒙 SDK 26.0.0.38），iOS 模块不装；2026-12-13 上午批处理与 GUI 均停在许可检查（退出码 1，`No valid Unity Editor license found` / `No ULF license found`），**同日下午已激活**：Windows 构建日志出现 `Successfully updated license`、`Build succeeded`、`isNoWatermarkBuild=1`、退出码 0；（2026-12-15 18:20 实测：`C:/ProgramData/Tuanjie/Tuanjie_lic.ulf` 已于 12-15 17:38 刷新，`StartDate 2026-12-13`、`UpdateDate 2026-12-16 09:38 UTC`、`StopDate 2026-12-18 10:38 UTC`＝北京 12-18 18:38，`AlwaysOnline=true`；权益 `UnityPersonal` 与项目白名单 `com.szdq.shenzhenebike`、`深圳电鸡模拟器` 的 ValidTo 均为 9999-12-31。此前记的 `licenseExpirationTime='1797320348'`（北京 12-16 22:44）已过时）。官方 Hub 1.4.9 安装包已下载到既有下载目录并校验 SHA-256，启动安装被系统取消；**2026-12-14 产品发行认证已提交并通过**（标识符 `com.szdq.shenzhenebike`，Unity ID 页面显示「是否通过：是」）。**个人版是短效滚动授权（2026-12-15 核实）**：官方社群口径为「个人许可证需每 3 天至少登录一次 Tuanjie Hub 保持激活，超过 3 天未登录需重新获取」；免费可反复续（Hub → 许可证 → 添加 → 个人版 → 同意），权益长期、滚动的只是激活态，不必买 Pro。续期约定见「渠道约定」
- 引擎工程（2026-12-13）：`game/` 用编辑器自带 3D 模板创建；URP 已挂载（manifest 写 14.0.6，实际解析为团结定制版 14.2.0-t1），GraphicsSettings 与六档质量均引用 `Assets/Settings/UniversalRP.asset`；`BuildTarget.OpenHarmony` = 48；URP 基线 Windows 构建成功（约 98 MB）。Android 构建要求工程路径为 ASCII，而仓库路径含中文，需用 ASCII 盘符别名（subst）或 CI 构建；模板自带的 collab-proxy 1.13.5 与编辑器不兼容，已从 manifest 移除
- 已安装（2026-12-12 只读核对）：DevEco Studio 26.0.0.851 与 OpenHarmony SDK API 26（26.0.0.105），SDK 路径由环境变量 `DEVECO_SDK_HOME` 指向；Android SDK 与 NDK（build-tools 34 / 36 / 37、platforms android-31 至 36.1、NDK 27 / 28，无 cmdline-tools）；系统 `JAVA_HOME` 是 JDK 25；鸿蒙与 Android 的构建结果分别以 `M0-启动清单.md` 第 10 节和 `任务看板.md` 为准，本行只记录 SDK 安装事实
- 构建以模块自带的工具链为准（2026-12-13 装好）：Android 用模块里的 SDK（platforms 33 / 34 / 35、build-tools 34.0.0、NDK r23b）与 OpenJDK 17.0.17；鸿蒙用模块里的 SDK 26.0.0.38、Node 24.14.1、OpenJDK 17.0.17。系统里的 Android SDK / JDK 25 不参与引擎构建
- **JVM 不走 Windows 系统代理**（2026-12-13 22:00 实测）：本机系统代理是 Clash Verge `127.0.0.1:7890`（`ProxyEnable=1`），.NET 直连 `dl.google.com` 正常，但编辑器自带 OpenJDK 17 默认不走 WinINET 代理，直连会卡在 socket read 且无超时。症状是批处理停在 `DisplayProgressbar: Detecting Android SDK` 十分钟无进展（`sdkmanager --list` 卡死，jstack 见 `DownloadCache.openUrl` → `SocketInputStream.read`）。做法：构建前设 `JAVA_TOOL_OPTIONS="-Dhttps.proxyHost=127.0.0.1 -Dhttps.proxyPort=7890 -Dhttp.proxyHost=127.0.0.1 -Dhttp.proxyPort=7890"`，并在 `~/.gradle/gradle.properties` 写同样的 `systemProp.*`。这两处在工程之外，换机器或换代理端口要重设，CI 不要照抄
- **Android APK 已产出**（2026-12-13 22:07）：`game/Build/Android/ShenzhenEbikeSim.apk`，26,968,024 字节（25.72 MB），包名 `com.szdq.shenzhenebike`，Unity debug keystore 签名，只含 `armeabi-v7a`；工程路径走 junction `E:\sz-ebike-build\game`（ASCII），Gradle 工程因此落在全 ASCII 路径。完整过程见 `经验沉淀/2026-12-13-Android构建.md`
- 团结引擎鸿蒙的官方要求（2026-12-12 查手册 1.11）：DevEco Studio ≥ 5.1.0 Release、OpenHarmony ≥ 5.0.1（API 13）；鸿蒙构建支持模块自带 OpenHarmony SDK、Node.js 与 OpenJDK；模拟器需 1.7.1 及以上
- **鸿蒙命令行出包已跑通**（2026-12-14，三次增量构建 83–86 秒、0 错误）：工程必须放在**物理 ASCII 目录**，junction / subst 会被 Hvigor 解析回中文真实路径；SDK 采用 `<OH_SDK_ROOT>/26.0.0/{ets,js,native,toolchains,previewer}`，Unity 设置指向 `26.0.0`，`local.properties` 的 `sdk.dir` 才是 `<OH_SDK_ROOT>`；缺 `previewer` 会触发联网下载与许可错误，已用 DevEco 同 API 26 组件补上。构建脚本优先读 `SZDQ_OH_SDK_ROOT`，否则复用编辑器已保存的有效目录。**最终 `.app` 内 HAP 验签失败（无签名块），真机安装/运行未验证**；详见 `经验沉淀/2026-12-13-引擎工程与构建.md` 与 `验收/M0/OpenHarmony-20261214/`
- 本环境可用：内置 AI 生图、Playwright 自动化测试。2026-12-13 实测当前 PATH 的 Python 没有 Playwright；可用解释器是本机沙箱运行时里已装依赖的 `python.exe`（具体绝对路径只留在临时 QA 脚本，不写入公开文档），已装 playwright、pillow、fonttools、brotli，并用 `channel="msedge"` 驱动 Edge。**另可直接用 `~/.workbuddy/binaries/python/versions/3.13.12/python`（已装 pillow 13.0.0）做图片合成**，不依赖上述沙箱解释器
- **内置生图服务凭据已恢复**（2026-12-13 13:20 实测 6 次调用全部成功）。同日上午记录的「三次 `Invalid credential`」是临时故障，结论已过期，不要再据此判断生图不可用。接手时若又遇到失败，先实跑一次再下结论
- 沙箱 Python 没有 numpy（2026-12-13 实测）；脚本尽量只用标准库

## 渠道约定

- 需要登录态、Cookie 或人工登录的真实站点操作，用本机 ego(lite) 真实浏览器；不用无头浏览器或临时 profile 替代
- 浏览器里只导航和点入口，不填表、不提交；需要人操作时把控制权交还用户
- 生图用内置生图服务，不切换到其它生图服务
- 团结引擎个人版许可每 3 天至少登录一次 Tuanjie Hub 保持激活（2026-12-15 核实；超过 3 天需在 Hub 重新获取，免费）。约定：人工每 2–3 天打开一次 Hub 刷新；agent 在引擎任务前读 `C:/ProgramData/Tuanjie/Tuanjie_lic.ulf` 的 `StopDate` / `UpdateDate`，临近到期提醒人工；出包前确认许可有效，避免在过期窗口构建带回 trial 水印；不要多设备频繁切换登录。**2026-12-19 已落地静默续期**：`tools/tuanjie-license-refresh.ps1`（剩余 <48h 才以 `-WindowStyle Hidden` 启动 Hub，轮询 ULF mtime/StopDate 前进后关闭当次进程；日志 `.temp/tuanjie-license-refresh.log`；退出码 0=已刷新/无需处理、3=未到阈值跳过、1=失败）+ Windows 计划任务 `SZDQ-TuanjieLicenseRefresh`（每日 03:20，pwsh `-WindowStyle Hidden`）。实测（2026-12-19）隐藏启动全程无可见窗口、ULF StopDate 前进约 4 分钟，人工不再需要定期手动开 Hub。注意：`Tuanjie.Licensing.Client.exe --update-ulf` 需 accessToken/账号密码、`--syncEntitlements` 报缺 `licensingServiceBaseUrl`，两条命令行路径均不可用

## 美术硬约束

- 写实、电影感、青橙调色、深圳湿热气候；提示词见 `美术方向/美术方向基准.md`
- 非机动车道按真实宽度画：约 1.5–2 m
- 概念图不带 HUD；HUD 单独设计后叠加
- 远景不出现形似真实地标的高楼；不出现可读品牌名、真实商标、警用标识
- UI/HUD 图标一律单色线性 SVG（viewBox 0 0 24 24、描边 1.8、圆角端点、`currentColor`），禁用 emoji；事件级别用左侧 4px 色条表达（2026-12-13）
- 浅色玻璃边缘定稿：描边 `rgba(15,23,32,.16)` ＋ 顶部内高光 ＋ 投影；深色对应 `rgba(255,255,255,.14)` ＋ 内高光 ＋ `0 4px 14px rgba(0,0,0,.35)`（`UI设计/09` §3.2）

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
- ego-browser（新版 0.6.4）的 `task.page(label)` 只引用已存在的 Page，需先 `await task.newPage()`；旧脚本里的 `task.page('p1')` 是沿用了残留页面。脚本用文件方式（write 工具写盘）可安全含中文路径，命令行 `-e` 里只放编码后的 `file:///` URL（2026-12-13 实测）

## 3D 资产链（2026-12-14 实测，Phase 0 ① / R1）

- **本机跑不了 TRELLIS.2**：显卡是 AMD 核显 512 MB，无 CUDA、无独显（需求 11.14）。云端免费 GPU 只能靠 Kaggle；用户 Kaggle 账号已注册，但**本机 kaggle MCP 凭据未配置**（kaggle_auth_status → configured: false），要跑 TRELLIS.2 得由人工提供 token，agent 不碰
- **CC0 库里没有踏板式电动车**：Quaternius / 100 Avatars / Kenney 有车但没有电鸡；Quaternius 现行许可是「可商用免署名但禁止再分发资产包」（旧页面仍写 CC0），引用时要按实际条款记，别一律写 CC0
- **已走通的路**：自制程序化几何 → OBJ → 团结引擎 ModelImporter → 材质 → 刚体 rig → 场景 → 渲染截图，零预算零账号。生成器 game/Tools/Ebike/generate_ebike.py，引擎管线 game/Assets/Editor/EbikeAssetPipeline.cs，证据见 经验沉淀/2026-12-14-3D资产链与主角电鸡.md
- **编辑器批处理三个坑**（2026-12-14 实测）：① -logFile 的目录不能以点开头（.build-logs/ 会被拒），日志要写到 %TEMP% 再拷回；② 同一台机上同时有多个编辑器实例时，Unity 项目锁按**工程真实路径**算，用 worktree / 工程副本即可并行；③ 别人未提交的 .cs 若编码损坏（非 UTF-8），会让**整个工程编译失败**、连带阻塞你的批处理——遇到这种就切到自己的 worktree 跑，不要改别人的文件

## Android 模拟器验证（2026-12-14 实测）

- **团结 2022.3 不认 Unity 6 的 `.meta` guid**：仓库里 51 个 `.meta` 的 guid 是 56 字符 base64，在团结 2022.3 里全部解析失败，连锁出「脚本丢失 / `[URP] No URP Asset collected` / 3D 黑屏」三种症状。修法是重写为 32 位小写 hex 并同步改引用点，**改完必须清空该 worktree 的 `game/Library`**，否则 AssetDatabase 缓存旧映射，场景会写出 `m_Script: {fileID: N}` 本地引用 → 运行时 `level0 is corrupted!` SIGTRAP。场景重建与打包必须同一进程（`-executeMethod BuildScript.BuildAndroidWithScene`）。详见 `经验沉淀/2026-12-14-模拟器验证.md`
- **模拟器出包必须 IL2CPP + arm64-v8a + x86_64**：API 37 的 x86_64 模拟器 `abilist32` 为空，armeabi-v7a 包报 `INSTALL_FAILED_NO_MATCHING_ABIS`；x86_64 又不允许 Mono 后端。本机 AVD `sz_ebike_api37`（`C:\Users\dqy\.android\avd\`，手写 config.ini）能跑通
- **Unity 的帧率在模拟器上要从引擎侧取**：`dumpsys gfxinfo` 与 `dumpsys SurfaceFlinger --latency` 都拿不到 Unity 帧统计（Unity 用自己的 SurfaceView 直出），只能引擎内实测后打 logcat
- **M0 既有缺陷（2026-12-15 更新）**：`M0TrafficPool._all` 不序列化 → 运行时池恒空、HUD 显 `AI 0 / 池 0` —— **已修**（`Awake` 从场景重建登记表，编辑器 Play 实测 `Capacity 14 / Active 10`、HUD `AI  10 / 池 14`）；`AICruiser` 初始摆放的 AI 站着不动 —— **已修**（`Awake` 用 `cruiseSpeedKmh` 初始化巡航速度，实测 10/10 前进）；路面 200 m 外是虚空 —— **已修**（2026-12-15 晚：`M0SceneBuilder.BuildRoadBounds` 尽头/两侧围挡 + `RiderController.clampToBounds` + AI 回收点 z=198；Play 实测 fwdZ=199.60 / backZ=0.40 / sideX=8.00）。证据见 `经验沉淀/2026-12-15-M0场景引用修复与交通池修复.md`（Play 核验入口 `M0PlayVerify.Run`）
- **场景里出现 `m_Script: {fileID: N}` 本地引用 = 运行时丢脚本**（2026-12-15 实测）：`game/Library` 的 AssetDatabase 缓存脏时，`AddComponent` 保存会写出本地 fileID 而不是 guid 引用（RiderController 中招，主角不可控）。修法：删 `Library` 的 `SourceAssetDB` / `ScriptAssemblies` / `ScriptMapper` / `ShaderCache*` / `ArtifactDB` / `Bee`（`PackageCache` 可留）后重跑 `M0SceneBuilder.BuildFromBatch`；生成器已加 `VerifySceneScriptRefs` 自检（本地引用 → 报错退出码 1）
- **团结 `AssetDatabase.CreateAsset` 写出的 `.asset.meta` guid 是 44 字符 Base64**（2026-12-15 实测）：与场景引用的 32 位 hex（`AssetDatabase.AssetPathToGUID`）不一致，重启编辑器后断链；`M0SceneBuilder.FixMetaGuid` 在创建资产后把 meta 的 guid 行改写为 hex 并 `ImportAsset`（重建后 243 个 meta 全 hex32、场景 0 missing）
- **`RiderController.Teleport` 要同时设 `_rb.position/_rb.rotation`**：只改 `transform` 会被物理步拉回原位（非 kinematic 刚体）
- **M0 写实度三张对比图已出**（2026-12-16，`验收/M0/写实度-20261215/`，`M0RealismProbe.Run`，Play 渲染到 1600×900 RT）：A 仅程序化（avgLum 23.0）/ B +CC0 扫描材质（42.4）/ C +HDRI（49.6），`pass=true`；CC0 5 组贴图与 1 张 HDRI 已导入 `game/Assets/Textures/CC0`、材质 `game/Assets/Materials/CC0`。目检：扫描材质+HDRI 明显优于纯色，但建筑纯体块/红砖配色/雾色不匹配，质感项待人工判定。**新导入资产（Refresh/ CreateAsset）的 meta guid 同样是 44 字符 Base64** → 用 `M0RealismProbe.FixMetaGuids` 改写为 hex（改完别 ImportAsset），全库 279 meta 全 hex32
- **批处理 Play 渲染到 RT 的坑**（2026-12-16）：不要加 `-nographics`；退出 Play 前恢复 `cam.targetTexture=null` 并释放 RT；`stopping-play` 判断放在 `if (!Application.isPlaying) return;` 之前；刚进 Play 偶尔读到纯黑 RT，等几帧重试
- **玻璃背景模糊首轮实测（2026-12-16，编辑器 Play）**：URP Renderer Feature + `Blitter.BlitCameraTexture` + `Hidden/GlassBlur`（`Blit.hlsl`）**可行**，每帧执行 30/30；RT 1/2→800×450、1/4→400×225、1/8→200×112；CPU 提交 0.016–0.020 ms/帧；drawCalls 关 189→开 202（ds4/ds2 +13、ds8 +4）；首轮批处理锁 60 fps 导致帧时间对照无效，**解限帧复测**（`GlassPerfProbeUnlocked.RunUnlocked`，targetFrameRate=-1，2560×1440 RT，40 对交替）得编辑器 D3D11/AMD 核显 on-off 差 +0.321 ms、t=3.43，判有效；仍不是真机 GPU 耗时。入口 `GlassPerfProbe.Run`（临时挂 `GlassBlurFeature` 到 `UniversalRenderer.asset`，测完移除并还原 asset）；坑：批处理无 GameView 时 Game 相机不渲染（要给相机挂 RT）、`EditorApplication.update` 频率 ≠ 渲染帧（按 `Time.frameCount` 采样）。证据 `验收/M0/玻璃实测-20261216/glass-perf-probe.json`、`glass-perf-unlocked.json`
- **`IPointerCancelHandler` 不是 Unity EventSystems 接口**（2026-12-16 实测）：另一会话触屏脚本因此编译失败阻塞工程；Unity 只有 `IPointerUpHandler`/`IPointerExitHandler`/`ICancelHandler`（后者签名 `OnCancel(BaseEventData)`）。已删接口声明与 `OnPointerCancel` 方法；另新建文件夹/脚本的 meta guid 又是 Base64（`Shaders.meta` + 4 个 `M0Touch*.cs.meta`）已改写 hex，全库 287 meta hex32
- **真机冒烟（99936cb 包，2026-12-16 00:09）通过**：覆盖安装崩溃消除、HUD `AI 10 / 池 14`、AI 车流在动、45 条 `[M1-PERF]` 样本均 49.0 fps（50Hz 模式下）、drawCalls 156–207、triangles 27,880–37,651；证据 `验收/M0/真机冒烟-OPPO-Pad3Pro-20261216-m0fix99936cb/`。未覆盖：触屏骑行、正式性能口径、高刷、中端机
- **HEAD 的 `M0Demo.unity` 是断链的**（2026-12-15 实测）：33 个 guid 引用全找不到对应 meta；工作区重生成的场景（引用当前资产）才是对的，别用 `git checkout HEAD --` 回退场景；`game/Assets/Meshes/M0/*.asset.meta` 曾被写成 44 字符 Base64 guid，已恢复 32 位 hex（全库 240 个 meta 均 hex32）
- **团结批处理编译被代理变量大小写冲突打崩**（2026-12-15 实测）：环境同时有 `HTTP_PROXY` 与 `http_proxy` 时 Bee 报 `Item has already been added. Key: 'HTTP_PROXY'`，表现为 `Scripts have compiler errors` 但日志无 `error CS`；跑 `Tuanjie.exe` 前 `unset http_proxy https_proxy`
- **M0 高细节美术升级与批处理构建目标**（2026-12-17）：批处理构建必须显式带 `-buildTarget`（Windows=`StandaloneWindows64`，WebGL=`WebGL`），否则清缓存重编 URP 时会因缺 `UnityEngine.TuanjieGIModule.dll` 引用报 98 条 `CS1069`；往 `Assets/Plugins` 拷该 DLL 或改 PackageCache 都会失败/被还原。世界/电鸡/骑手/动画探针 `M0ArtProbe` pass=true（14/14 checks，316 renderers / 381,784 tris，20 件电鸡 13,848 tris）；Windows 138.58 MB 实跑 119.8 fps / dc 381–402 / tri ~57 万，WebGL 19.98 MB 构建成功（浏览器端未重跑）；证据 `验收/M0/美术升级-20261217/`、经验 `经验沉淀/2026-12-17-高细节美术升级与批处理构建目标.md`
- **M0 深度优化与实跑测试闭环**（2026-12-17）：路口停止线/车道缺口改以 `IntersectionZ=100` 为中心（`M0SceneBuilder` + `RoutePlan.cs` + `DataFoundationChecks.cs`，`M1_Segment/S3MainRoad` 已重建）；`AICruiser` 单车道不借道超主角，`playerFollowGapM=6.0` 比例减速跟在追尾相机（后移 4.55 m）之后，车道中心边界 [3.86,4.94]（非机动车道）/±1.6 m（机动车道），另保留 0.86 m 并排分离与 2.4 m 相机隐藏兜底；`M0RoadPolish` 运行时压 `CC0_Asphalt` 光滑度 0.84/法线 0.36/金属度 0.04 消湿路面星点；路口转角楼补山墙立面；`M0ScooterAnimator` 稳定相位 + `M0ArtProbe.headYawPeakDeg` 峰值判定。探针 pass 14/14（325 renderers/609,612 tris）；Windows 147.26 MB 冷启中位 3.62 s、WS 392–403 MB、119.8 fps、220s soak 完成 2 轮闭环（32.35/31.31 s、R01-C1、钱包 -50）0 异常；WebGL 20.70 MB、浏览器空转 70 s 无 AI 入镜；证据 `验收/M0/深度优化-20261217/验收报告.md`、经验 `经验沉淀/2026-12-17-M0深度优化与实跑测试闭环.md`。**LookDev 画质层已并入主线提交**（`CinematicLook`/`Resources/LookDev`/`M0LookDev*`/CC0 材质/WebGL 设置），否则 HEAD 的 `M0ArtProbe` 引用 `CinematicLook` 无法编译。**分段场景生成器 CLI 必须给参数加引号**：PowerShell 里不加引号的 `-segment=Config/Route/m0_equivalent.segment.json` 会被截断成 `m0_equivalent` 找不到文件；用 `'-segment=...'` 引号包裹。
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

## Web 时段连续推进实验台（2026-12-14）
- `web/experiments/time-advance/`：16:00→21:00 五关键帧线性插值（18:30 蓝调独立锚点），路面三态正交；17:30/19:30 数值与 light-road-matrix 的 dusk/night 一致，两台可互对照；1x = 1 游戏分钟/真实秒
- 检查 `node web/checks/time-advance-checks.cjs`（18 项）；取证 `node web/checks/capture-time-advance.cjs`（6 张 + 天空带像素分析，结果在 screenshots/result.json 的 skyTransition）
- **视觉模型的主观观感判断要用参数/像素证据核对**：18:00 中间态被判「像蓝调终态」，但曝光 1.16 恰为中点、天空带亮度 19.0 远高于蓝调终态 7.8；成因是天顶色先转冷、暖色余韵在地平线窄带，属线性插值观感特性，列待标定不改代码
- 抄写 shader 易丢括号（hash21 少一个 `)` 导致编译失败 + 满屏 useProgram warning）：用 Compare-Object diff 原版可快速定位

## 图生 3D 资产管线（2026-12-17）
- 首件落地：外卖骑手后座保温箱 `Delivery_Box_SF3D.obj`（7,568 顶点 / 13,690 三角面）由 Stability AI 官方 HF Space `stabilityai/stable-fast-3d` 生成；源文件与转换脚本在 `资产/图生3D/`，说明见 `资产/图生3D/README.md`。TRELLIS.2 官方 Space 匿名 ZeroGPU 配额耗尽，需 HF token 才能再试。
- 输入图 `input/delivery_box_raw.png`（1536² RGBA 透明底）→ SF3D 参数 Foreground Ratio 0.85 / Remeshing Triangle / Target Vertex Count 8000 / Texture Size 1024 → `raw/delivery_box_sf3d_8k.glb`；20k 版 `delivery_box_sf3d.glb` 仅留档。alpha 输入时 SF3D 跳过 rembg（避免非商用 RMBG-2.0）。
- 许可：Stability AI Community License（年收入 <$1M 免费商用）；必须保留 `THIRD_PARTY_NOTICES.md` / `game/Assets/StreamingAssets/THIRD_PARTY_NOTICES.txt` 的 Notice + 协议副本，产品文档标注 "Powered by Stability AI"（README 已加）；台账 `AssetLedger.json` 310 条，SF3D 衍生条目 attributionRequired=true；`verify_asset_ledger.py` SCOPE 已含 `game/Assets/Textures/EbikeDetail/*.png`。
- 引擎要点：`EbikeDetailPipeline.cs` 的 `EBDetail_DeliveryBox.mat` 用 `_BaseColor=(0.62,0.62,0.63)`、`_Smoothness=0.22`、`_BumpScale=0.8`；旧程序化 `Delivery_Box.obj` 保留未启用；unity meta 新导入为 Base64 guid 时须回写成材质/prefab 已用的 32 位 hex，且不要再 ImportAsset。
- 批处理坑：`M0ArtProbe.Run` 不要加 `-quit`（会直接退出无产物）；`EbikeDetailPipeline.Build` / `ConfigBundleBuilder.Build` / `BuildScript.BuildWindows/BuildWebGL` 用 `Start-Process -PassThru` 等进程退出，且调用前清空 proxy 环境变量。

## Web 端高保真标杆街段（2026-12-17）
- `web/showcase/` 是独立 Three.js r160 画面标杆页（228 m 街道、雨夜霓虹/黄昏雨后/晴日街景三预设、7 机位、本地 vendor + 18 张 Poly Haven CC0 PBR 贴图 + SF3D 外卖箱 GLB），不改旧 `web/` 手感实验台；运行需在仓库根目录起静态服务器打开 `/web/showcase/index.html`。取证：`cd web/checks && node capture-showcase.cjs`（Edge headless 1440×810，输出 14 张截图 + 2 张运行态 + `result.json` 到 `验收/M0/Web标杆街段-20261217/`）。
- Three.js r160 关键坑：① 渲染到 RT 时着色器不应用 toneMapping，由 `OutputPass` 统一 ACES+sRGB；② `Vector3.set('#hex')` 会写入 NaN 并经 Bloom 扩散成全屏黑屏，颜色必须经 `THREE.Color` 转线性再写 vec；③ 自定义 Reflector shader 必须含 `tDiffuse/color/textureMatrix` 三个 uniform 键；④ HalfFloat RT `readRenderTargetPixels` 需 `Uint16Array`；⑤ `web/showcase/vendor/jsm/shaders/LuminosityHighPassShader.js` 含外链注释，Read 可能被安全拦截，不要 Read。
- 性能做法：横/竖招牌打进 Canvas 图集合批为少量 mesh（drawCalls 900–1000 → 262–848）；路面平面反射隔帧刷新（暂停/截图时全量刷新），FPS 约翻倍；当前 AMD 核显 Edge headless 运行态 87–106 FPS。当前画面不宣称 GTA6/3A 级（程序化盒体+贴图，缺高模/GI/SSAO/SSR/骨骼动画）；下一步迁移到 Windows 端 URP 复验。
- 第 2 轮精修（2026-12-17）：vendor `GTAOPass/GTAOShader/PoissonDenoiseShader/SimplexNoise/RoundedBoxGeometry`（Three.js r160 MIT）；AO 缓冲半分辨率 `setSize` 减半、`renderOverride` 里隐藏 `world.aoHidden`（天空/雨/涟漪/线缆）+ 所有 Sprite + `transparent && !depthWrite` 网格并临时关 `shadowMap.autoUpdate`，法线预渲染隔帧（暂停/截图全量），`state.features.ao` 可关；FPS 72.7/67.7/71.6。`mergeAll` 遇 indexed 与 non-indexed 几何混用必须把 indexed 转 `toNonIndexed()` 再合并。行道树要平滑法线须用索引 `SphereGeometry` 抖动（`IcosahedronGeometry` 是非索引，`computeVertexNormals` 只得平直面法线，看着像卡通块）；叶团色 `setHSL` 用线性空间，l 需 0.012–0.026 才不被 8.6 强度日光打亮。ROAD shader `uSunShadow{edge,soft,strength,on}` 做晴日右侧楼群软阴影。证据 `验收/M0/Web标杆街段-20261217/验收报告.md` 第 2 轮。
- **GTAOPass 覆盖渲染会污染 Reflector 反射 RT（2026-12-17 踩坑）**：`GTAOPass.renderOverride` 设 `scene.overrideMaterial = normalMaterial` 再渲染场景，会再次触发 `Reflector.onBeforeRender` 把法线色写进反射 RT；反射隔帧刷新时下一帧路面采样到法线色 → 整条路面青紫粉「彩虹水渍」。修复：包装器里 `if (scene.overrideMaterial) return;` 跳过刷新。任何会自行 `renderer.render` 的 Mesh `onBeforeRender` 都要防这个。
- Web 成品线垂直切片在 `web/play/`（入口 `web/play/index.html`，须在仓库根起静态服务器，便于 fetch `game/Assets/Config` 与 `音频/`）；自动回归 `cd web/checks && node play-smoke.cjs`（25 项 + 9 张截图 + `result.json` 输出到 `验收/M0/Web成品线-20261217/`）。模块：`config.js`（读取 18 个配置源 + 兜底）、`sim.js`（60 Hz 确定性模拟/事件调度/结算）、`input.js`（键鼠/触屏/手柄）、`hud.js`、`audio.js`、`traffic.js`、`main.js`（渲染管线+相机+`window.__play` 调试 API，测试靠它驱动）；三套天气预设已抽到 `web/showcase/src/presets.js`。`world.update` 在 `viewState.playMode` 下不覆盖主角车轮自转。事件描述优先取 `feedback.subtitle`；`hud.cfgRef` 等冗余待清，800 m S3、行人、拍照模式、配乐、PWA 未做。

## Windows 端 W1（2026-12-17 实测）
- 编辑器实际路径 `D:\Program Files\Tuanjie 2022.3.62t20\Editor\Tuanjie.exe`（`D:\tuanjie\2022.3.62t20` 是空目录）；许可 ULF 实测到期约 12-21，以批处理日志为准不凭 README
- 批处理构建完成后编辑器进程可能滞留：核对 `[BUILD] Windows 结束 result=Succeeded` + exe mtime 后清理自有进程；自动跑测复现基线分支需带 `-m0-event-autochoice`
- 团结 URP 14.2.0-t1 的 ScreenSpaceAmbientOcclusion 是 internal：反射创建；设置字段无 m_ 前缀（m_Settings.Downsample/Intensity/Radius/Source）
- Cinema 管线只接 QualitySettings 档 5（Standalone 默认）；CSM 2 级+阴影 50m+SSAO Depth 源是预算实测结论（4 级 tris 超 2.5M；dc 峰值 750 是加载期反射探针重建瞬态，稳态 287–391）
- 看板编号撞号处理：历史行不改，Windows 线自 #18 接续（#17 被并行 Web 线占用）
- **Web 成品线 S3 完整版（2026-12-17 晚）**：`web/play` 现为 852 m 长街（`STREET` 在 `buildWorld({street:'s3'})` 开头被改写为 `zNear=58,zFar=-794,length=852,centerZ=-368`；showcase 仍 228 m）；800 m 路线 startZ=42→endZ=-758；122 栋楼 / 281 招牌 / 12 AI 车 / 14 行人 / 7 店铺。新增：第 4 时段 `dusk-to-night`（`presets.js` `blendPresets`，时钟 18:00→19:15 插值，刹车 1.2→1.4）、第一人称 3D 仪表（`hero.userData.{shield,screen,rider}` 在 first 视角隐藏风挡+骑手；相机 y=1.34/FOV72）、`C` 电影镜头 `cine-side`/`cine-front`（3 s 自动回追尾，T03 自动切迎面）、程序化 Lo-fi 配乐（`audio.js`，76 BPM 四小节，`musicOn/musicStep`）、`pedestrians.js`（14 人 InstancedMesh 4 draw call）、`SHOP_SPOTS` 7 店按 E 互动、`Tab` 拍照模式（`setPhotoMode/photoOrbit/photoZoom/photoCapture`，导出 JPEG）、跨局见闻录 `szdq_web_best_v2` + `SZDQ1-…` 存档码（`exportSaveCode/importSaveCode`）、PWA（`manifest.webmanifest`/`icon.svg`/`sw.js`/`precache-manifest.json` 76 项，`?nosw=1` 关闭）、CI `.github/workflows/web-play.yml`（未实跑）。
- **Web play 测试与性能坑**：`play-smoke.cjs` 40 项、输出目录 `验收/M0/Web成品线-S3-20261217/`；先 `setAutoEvents(false); setCollisions(false)` 防车流碰撞干扰事件断言；`getChronicle()` 读 localStorage（结算才写），局内见闻读 `getState().chronicle`；事件暂停冻结基线要在 Esc 后等 200 ms 再取；`teleport` 会给 0.9 s `invuln`，测 `crash` 前等 1 s。性能上：排水格栅合并、`shopSpill` 按材质合并、长街反射每 3 帧、真实路灯点光只留 6 盏动态对准最近路灯（`uLampPos` 只有 6 灯位+主角/车 2 位），桌面 AMD 核显 55.4 FPS。首访页面不受 SW 控制，离线必须预缓存全量资源（precache-manifest）。
- Web 成品线未做/未验证：KTX2/Draco（缺转码工具与 WASM）、真机移动 GPU 帧率、GitHub Actions 实跑、高模角色/骨骼动画/GI/SSR/开放世界街区、录制编曲配乐。

## Windows 端 W2（2026-12-17 深夜实测）
- 平面反射不可嵌套 `RenderSingleCamera`（共享 renderer renderBlocks 被破坏→全黑+索引越界）；改手动 `context.Cull`+`DrawRenderers`+`DrawSkybox`+斜近裁剪防自反馈
- 平面叠加 quad 不显示先查**背面剔除**（Euler(-90) 正面朝下）→shader `Cull Off`；预乘 alpha 配 `Blend One OneMinusSrcAlpha`（SrcAlpha 会二次乘 a）
- 夜天空盒勿用真实地标 HDRI（shanghai_bund 含可识别地标违红线 3.4 且绿霓虹穿帮）→程序化夜空；探针加 greenRatio<0.4% 防回归
- TuanjieGI 100 条 Shader error=其 compute kernel include HDRP 头（工程无 HDRP）；`m_EnableTuanjieGI` 开关对照仍 100→模块自带无害噪声；URP-only 实时 GI 不可用，走烘焙/探针
- **dc 超标开放**：CinematicLook 开启 +350 dc（稳态中位 ~714 超 600）；realtimeReflectionProbes=0 对照未降→非探针每帧重渲；根因留 W3（疑运行时材质克隆破坏 SRP Batcher）
- 看板编号撞号 recurring：Windows 线 W0=#17/W1=#18/W2=#19，并行 Web 线重用同号，历史行不改只追加
- **引擎环境声层（2026-12-17）**：三层常驻环境声在 `Resources/Audio/Ambient`（`bed_city_low_30s` −33 LUFS / `amb_main_road_day_30s` −26 / `music_main_loop_32s` −21，文件已归一，音量 1.0 即对齐路由表），`AmbientSoundscape` 运行时自动安装（DontDestroyOnLoad，同 dspTime 起播 + 2 s 淡入），开关 `-m0-ambient-off` / `-m0-ambient-nomusic`，M 键静音走 `AudioListener.volume`；探针 `M0AmbientProbe.Run` 16 项（含 `AudioListener.GetOutputData` 输出电平：正常 RMS −22.2 dBFS / 峰值 −10.0 dBFS，静音 −120 dBFS；批处理 Play 下 `sampleRate=48000`，`AudioSource.time` 可推进），构建内看 `Player.log` 的 `[M0Ambient] started/fade complete`；新导入 WAV 的 `.meta` 仍会被团结写成 Base64 guid（`M0AmbientSetup` 里 Refresh 后用 AssetDatabase hex 回写）；批处理构建必须带 `-buildTarget StandaloneWindows64`（活动目标留在 WebGL 时会定义 `UNITY_TUANJIEGI` 但不引用 `UnityEngine.TuanjieGIModule.dll` → URP 126 条 CS1069）；并行会话未完成脚本的编译错误会卡住整个编辑器程序集（本轮为 `M1HandfeelProbe.cs` 补了一行 `using UnityEditor.SceneManagement;`）
## Web 成品线五段章节与 Draco（2026-12-17 晚）

- 入口 `web/play/index.html`；自动回归 `cd web/checks && node play-smoke.cjs` → 48/48，输出 `验收/M0/Web成品线-五段章节-20261217/`。
- 五段：S1 写字楼园区出口（限速 10）/ S2 商务区辅道（25）/ S3 主干道（25）/ S4 电子市场步行街（推车 ≤6 km/h、不耗电、超速触发 R04）/ S5 城中村深巷（车道 x∈[-8.05,-5.65]、限速 10）；场景件在 `web/showcase/src/sections.js`，按 z 只显示当前段 ±24 m。
- 事件库 46（`web/play/src/events46.js` 34 扩展 + `game/Assets/Config` 12 M1；自动 20 / 选择 26），按五段事件池调度；结局 7 个，新增「夜宵局」（心态≥60、无罚款、19:30 前、见闻含「夜宵局」）。
- 图生3D：已生成 `delivery_box`、`scooter`（`资产/图生3D/raw/*_sf3d_8k.glb`）；Web 端 GLB 经 `gltf-transform draco` 压缩并由本地 `DRACOLoader` 解码（解码器 `web/showcase/vendor/jsm/libs/draco/`，Apache 2.0；须保留 “Powered by Stability AI”）。`rider_scooter / food_cart / street_tree / delivery_trike` 待 SF3D 匿名 ZeroGPU 日配额恢复（约 2026-12-18 晚）后补，当前程序化兜底且 `SF3D_AVAILABLE` 门控避免 404。
- PWA 缓存 `szdq-web-play-v5`，`precache-manifest.json` 85 项（含 UI 字体）；CI `web-play.yml` 只本地校验 YAML，未在 GitHub Actions 实跑；`adb` 不在 PATH，真机未验证；KTX2 未做（无 `toktx`）。
- 共享机器性能读数受外部 node/msedge 进程（CPU 66–95%）影响，夜雨采样 22–36 FPS 波动，不能当稳定基线。

## Web 界面重设计（2026-12-17 晚）

- 用户反馈「游戏 UI AI 味太重」→ `web/play/` 全部界面改为「收工 · 路牌与仪表」纪实通勤风：暖黑 `#0c0b0a/#15130f` + 纸白 `#f2ece0` + 单一琥珀 `#f6b51d`，去掉玻璃卡/青紫渐变/胶囊 chip/发光/大圆角。
- 字体：`index.html` 用 `@font-face` 引 `../../UI设计/字体/SmileySans-Oblique.ttf`（标题）与 `Barlow-SemiBold.ttf`（数字），两枚字体已进 `precache-manifest.json`（85 项）并升 SW 到 `szdq-web-play-v5`。
- 结构：`index.html` 重写 CSS/DOM（保留全部 ID 与 `.chip.active` 约定）；`hud.js` 事件选项 `kbd + ev-body`、店铺提示 `E` 键帽、拍照计数「拍照模式 · N 张」、静音按钮「静音/声音」。
- 布局坑：`body:has(#pause-screen:not(.hidden)) #hud` 隐藏 HUD，避免暂停/结算时顶部按钮透出；`body.touch` 隐藏键位表与存档码导入行并压缩标题/导语/间距，844×390 开始界面才能一屏放下琥珀主按钮；`?test=1` 会直接进骑行模式，截开始界面不要带该参数。
- 证据：`验收/M0/Web界面重设计-20261217/`（23 张截图 + `result.json` + `验收报告.md`），回归 48/48，0 错误/0 外部请求；桌面 78.2 FPS，移动 94.1 FPS；PWA 缓存 85 项离线 reload 通过。

## Web CI 软件渲染适配与街头细节（2026-12-17 深夜）

- **GitHub Actions 无 GPU 导致 Web Play Smoke 超时**：runner 用 SwiftShader 软件光栅，完整管线（GTAO/Bloom/反射/阴影）下每帧数秒，点击/油门/事件弹窗 30 s/8 s 默认超时。解决办法 `?lite=1` 仅限 CI：关闭阴影、`world.setReflections(false)`、主循环仍跑模拟/HUD/交通/行人但跳过逐帧 GL 与 composer，`__play.renderNow()` 按需 `renderer.render` 直出；`play-smoke.cjs` 的 `SZDQ_SMOKE_LITE=1` 负责视口 960×540/844×390、超时放宽 120 s/60 s、截图前 `renderNow()`、`result.json` 标 `lite`、帧率断言改测主循环；`SZDQ_BROWSER_ARGS`（逗号分隔）用于本地模拟软件渲染（`--use-angle=swiftshader,--enable-unsafe-swiftshader`）。正常玩家 URL 不带 `lite=1`。
- 本地强制 SwiftShader lite 全量 **48/48**，0 错误，加载 11.2 s，模拟循环约 30 FPS；GitHub Actions run `50087258477`（head `64d1f29`）**success**，48/48，0 错误，整个 job 3 分 31 秒（含 Playwright 安装）。CI lite 截图不经后处理，不能当画质/真实帧率证据。`?lite=1` 下 `shot()` 必须先 `renderNow()`，否则画布是旧帧/黑帧。
- 暂停冻结断言曾因慢 tick 假阴性（`beforePause == pausedA == pausedB` 但 `ev2.timer < ev1.timer` 不成立），已改为 `ev2.timer <= ev1.timer + 0.001`，冻结本身仍由 `ev2a == ev2` 与恢复递减断言把关。
- **雨天行人撑伞**：`web/play/src/pedestrians.js` 2 个 InstancedMesh（8 边开口锥形伞面 7 色 + 伞杆），`update(dt, playerZ, time, rain = 0)` 在 `rain > 0.3` 显示，14 人中 12 人撑伞（`i % 7 !== 0`）；`info()` 返回 `{ umbrellaVisible, items }`，`window.__play.pedestriansInfo()` 暴露给调试/目检（`teleport(z, x)` 参数顺序是 z 在前）。共 6 个 draw call（原 4 个 + 伞面/伞杆）。
- **行道树**：`sections.js` 的 `placeTree` 自递归 bug 已修为 `placeModel(g, mTree, x, 0, z, ry, scale)`（`street_tree` 未接入前不触发）；`fallbackTree` 现为树干 + 2 分枝 + 7 团错落叶簇 + 三档绿 + 低强度 emissive。
- 证据：`验收/M0/Web视觉精修-20261217/`（普通 GPU，雨夜 66.0 FPS / 2092 calls / 1.65M tris，黄昏 67.7 FPS，移动 72.3 FPS）、`验收/M0/CI软件渲染-20261217/`（SwiftShader，`lite=true`，23 图 + result.json + 验收报告）；经验 `经验沉淀/2026-12-17-Web-CI软件渲染适配与雨伞行道树精修.md`。

## Web 五层音频系统（2026-12-17 深夜）

- `web/play/audio/` **48 项 Ogg Opus（4.42 MB）+ `manifest.json`**（逐文件 layer/loop/source/duration/bytes/bitrate/lufs_i/lufs_m_max/peak_dbfs/loop_seam_ratio）；由 `tools/audio/build_web_audio.py` 生成（复用 `tools/audio/synth_m1_audio.py` 函数；ffmpeg `libopus` VBR：音乐 96k 立体声 / 环境 64k / 事件 48–64k / UI 48–64k / 电机 64k 单声道）。分发：music 4 / ambience 11 / event 23 / ui 4 / vehicle 6。15 个循环资产接缝比最大 0.36（<3）。
- 原创程序化 Web 专属：`musicRhythm`（32.0 s 90 BPM 12 小节 Am–F–C–G 节奏层，−20.0 LUFS，seam 0.08）、`musicRelease`（32.0 s 无鼓暖 pad+五声铃音，−21.0，seam 0.15）、`ambOffice/ambMarket/ambVillage`、`thunder1/2`、`uiClick/uiConfirm/uiBack/photoShutter`；其余为 `音频/M1五层/` 与 `音频/电机声/ride_40s.wav` 转码。试听样带 `验收/M0/Web音频升级-20261217/audio-demo-preview.mp3`（60 s，−16.0 LUFS，峰值 −1.6 dBFS；`preview.json`），非实时录音。
- `web/play/src/audio.js`：五层总线 → master → DynamicsCompressor(−16/20/3/0.005/0.24) → destination；合成卷积混响 IR 2.1 s（send：music .15/sfx .11/ui .14/veh .04，wet .82）。`fetch('../audio/manifest.json')` 6 并发解码；缺 `musicMain` 回退 90 BPM 振荡器。`musicWeights(st)`：S1 .72/.03/.10/.04、S2 .72/.06/.22/.02、S3 .68/.10/.34/.02、S4 .58/.04/.55/.08、S5 .50/.03/.09/.60、menu .56/…/release .12、result main .22/release .85；事件张力提升并把 main×.86/rhythm×.85，0.2 s 衰减 0.22/s；暂停×.28、拍照×.5。`EVENT_CUES` 覆盖 46 事件；`VISUAL_SFX` rain/splash/golden/lights/police/drone；`outcome(res,eventId)` 3.5 s 同事件 visual 去重；`recordSfx` 维护 `lastSfx/lastCueId/lastOutcome/recentSfx(24)`。
- 连续电机：`f_e = kmh × 5.0841 Hz`（25→127.1 Hz，6 阶 762.6 Hz）；两套 PeriodicWave（base 权重 [1,.03,2,.10,4,.03,6,.36,12,.03,18,.01]，load [.03,.12,.06,.06,.05,.02]，disableNormalization）+ saw body lowpass 220 + 6·f_e 带通白噪 + `motor_ride.ogg` 18.0–21.965 s 循环样本（14 整周期，`playbackRate=kmh/25`，增益约 .30×gate）；主增益 `.30·gate·(.55+.45·sp)·(.62+.42·load)`；胎噪 `.095·sp^1.3·(.8+.35·rain)`、风噪 `.045·sp^2.0`、链条层按速度；推行/暂停/拍照关闭电机（推行保留链条）；`state().motor` 输出 `{hz,whineHz,f_e,gain,sampleGain,tireGain,windGain,chainGain,load,active,mode}`。
- 无头 msedge 无声卡时 AudioContext `currentTime` 约 0.15–0.25× 实时（1.3 s 墙钟仅 ~0.19 s）：`musicStep/musicBar`、`applyMixer`/`applyMotor` 节流、tension 衰减、`tickThunder` 全改用 `performance.now()` 墙钟；节点调度仍用 `ctx.currentTime`。`state()` 额外返回 `contextTime/musicAnchor/assetsTotal/assetsLoaded/assetsFailed/bufferCount/layerSources/ambSources/fallbackMusic` 等。
- `main.js` 接线：`setSection/setPhase/setPaused/setPhotoMode/setActiveEvent`、`eventCue`、`outcome`、`crash`、UI 音（点击/确认/返回）、`photoShutter`、`payment`（toast 文本 `/^在「/` 的 good 时）；保留旧 `audioState()` 字段。
- PWA：`precache-manifest.json` **133 项**（移除 `../../音频/电机声/ride_40s.wav`，加 `./audio/manifest.json` + 48 ogg；逐项检查 0 缺失）；`sw.js` 缓存名 `szdq-web-play-v6`，CORE 含 `./audio/manifest.json`；`static-server.cjs` 增 `.ogg`/`.mp3` MIME。
- 回归：`play-smoke.cjs` **55 项**（新增 48 资产全解码、分层配乐随路段、五段环境层+暴雨、电机频率线性、新国标喇叭、T03 cue、支付音效）；普通 GPU 55/55、0 错误、81.2 FPS / 1476 calls / 1.13M tris；本地 lite 55/55；PWA cache 133 项离线 18 源通过。证据 `验收/M0/Web音频升级-20261217/`（`result.json`、`result-lite.json`、`audio-manifest.json`、`preview.json`、`audio-demo-preview.mp3`、23 截图、`验收报告.md`）；经验 `经验沉淀/2026-12-17-Web五层音频系统与无头AudioContext时钟.md`。
- 听感/配乐审美/真机扬声器与移动自动播放策略**未验证**，最终以用户试听为准；GitHub Actions `Web Play Smoke` run `50095506670`（head `4930823`）success：55/55、0 错误，job 3 分 03 秒（旧基线 `50087258477` 48/48）。

## Web 气候系统：四季 × 五时段 × 七种天气（2026-12-18）

- `web/play/src/climate.js`：`SEASONS` spring/summer/autumn/winter；`TIMES` day 15:30 / golden 17:20 / blue 18:05 / night 19:30 / late 22:30；`CONDITIONS` clear/cloudy/light-rain/storm/thunder/typhoon/humid；`composeClimate({season,time,condition,clockSec})` 显式传 `time` 时以所选时段为准（避免游戏时钟 1 现实秒=1 游戏分钟导致 1 分钟后白天自动跳黄昏）。太阳光强单调：9.96→6.57→1.22→0.25→0.21；白天雷暴曝光 1.254 / 太阳 3.39 / hemi 2.7；刹车倍率 晴 1.0 / 阴 1.05 / 小雨 1.2 / 暴雨·雷暴 1.4 / 台风前 1.25 / 回南天 1.15。`legacyPreset/LEGACY_META/selectionFromLegacy` 让旧 `?weather=night-rain|dusk-wet|day-clear|dusk-to-night` 完全兼容（legacy 下 `sim.state.weather` 仍为旧 key，`sim.on('climate')` 不切天气）。
- `web/play/src/climate_fx.js`：程序化 CanvasTexture + 4 组 InstancedMesh（花瓣 88 / 落叶 64 / 纸屑 52 / 浮尘 40 上限），相机周围 28×9×26 盒取模循环；计数规则：春晴白天 petals 72 + motes 20、夏晴白天 motes 32、秋晴白天 leaves 54、冬无叶；暴雨 debris 18、台风 debris 46；闪电冷却 雷暴 4.5–10 s / 暴雨 7.5–13 s；彩虹弧 20 s（F06 触发后 `fx.rainbowVisible=true`）。
- 事件：`events46.js` 58 事件（12 M1 + 46 扩展 = 29 自动 + 29 选择）；`EVENT_CONTEXT` 24 条规则 + `eventMatchesClimate(id, ctx)`；`sim.pickAutoEvent` 有 ctx 时先过滤，无匹配放宽去重兜底。W07→thunder、W08→typhoon、W03→typhoon、W04→humid、W05→晴、W06→thunder、W09→cloudy、F01→golden、F02→night、F06→clear+彩虹、F07/F08→花瓣爆发；F07 春·白天·晴花瓣爆发 56 片 6 s。
- 闪电：正常 `triggerLightning(false)` 脉冲 0.42 s 平方衰减、定向光峰值 85、HUD `flash('lightning')`、`audio.thunderStrike()`（随机 thunder1/2，bus amb，不进 recentSfx）、`bumpReflection(18)`。`__play.lightning(hold)` 支持 `true` 或 0.05–1 数字定格强度比例，截图用 `lightning(0.45)` 等待 950 ms 让 HUD 闪屏淡出；`clearLightning()` 清零。
- 界面：开始/暂停各四行 chips（季节/时段/天气/经典）。常驻桌面 1440×810 一屏；844×390 触屏横屏需 `@media (max-height:560px)` 下 `body.touch #start-screen` 紧凑规则（隐导语/英文副标、h1 27px、chips padding 4px 8px/字号 11.5、按钮 7px/17px），否则四行 chips 会把开始按钮挤出首屏（实测 scrollH 450 > clientH 362；修后 262=262、startBottom 328 ≤ 390）。测试断言已覆盖。
- 测试坑：`window.__play.setClimate()` 是同步改状态，`climate_fx.state()` 与 HUD 时钟只在 `renderFrame` 更新；在 `page.evaluate` 同步循环里连续切四季/七天气/五时段后立刻取样会拿到上一帧（粒子全 0、时钟停在旧值）。做法：每次 `setClimate(...)` 后调用 `p.renderNow()` 再 `getClimate()/getHud()`；在开始界面（phase ready）HUD 时钟不刷新，菜单选择应断言 `getState().clockSec` 与 `#start-kicker` 文案。W07/F06 完成对象别漏 `trans: c.transition`（否则 JSON 丢字段导致假失败）。
- 验收：`验收/M0/Web气候季节-20261218/`（`result.json` GPU 67/67、`result-lite.json` SwiftShader 67/67、`验收报告.md`、33 张自动截图 + `31-移动端开始界面-默认夏白天晴-844x390.png`）。GPU：74.6 FPS / 1448 calls / 1.13M tris / 移动 94.7 FPS / 加载 7.99 s；lite：33.3 FPS / 加载 9.84 s / renderer SwiftShader；PWA 缓存 135 项 `szdq-web-play-v7`、离线 18 源、precache 缺失 0、CRLF 0。GitHub Actions `Web Play Smoke` run `50109547322`（head `979b5a0`）success：67/67、0 错误，job 4 分 02 秒。
- 视觉调整记录：白天雷暴首版像深夜→调亮到 exposure 1.254 / sun 3.39 / hemi 2.7 / 油路面环境 `#93a3b4` scale 1.0 / 橱窗 .18 / 路灯 panel .22 light 14；台风前夜间暗→`exposure *= 1.04`（暗时段）、`roadAmbient` 混 `#8fa4bc`、scale 保持 1.0、`camFill >= 4.6`。默认开始界面 overlay 从 .96/.92 深压改为 `.96→.92(34%)→.74(46%)→.2(58%)→0(70%)` 才透出日景。
- 仍不做/未验证：不宣称 GTA6/3A；未做 10–30 分钟自动骑行的事件频次统计；F06 彩虹仅白天验证；真机移动 GPU/校色未测；#19 KTX2 与 #21 SF3D 配额遗留不变。

## Web 真实地图开放街区（2026-12-18）

- 页面 `web/play/city.html` + `src/city_main.js`（主循环/物理/渲染/HUD/`window.__city` API）+ `src/city_map.js`（OSRM/OSM 数据建模、路线采样 `sampleRoute`/最近点 `routeQuery`/`roadNameAt`/碰撞 `collides`/`applyLook`/`miniMap`/`ssrSelects`/`info`）+ `src/characters.js`（骑手 IK `loadRider`、`loadPeople`、`createCityPedestrians`、`createCityTraffic`）。数据 `data/city-route.json`（166 KB，OSRM 7773.7 m / 57 点，建筑 368 / 道路 547 / 绿地 76 / 水系 17），由 `web/tools/fetch-city-route.py` 生成；程序化 544 树、259 路灯、17 门架路牌；建筑合并 3 个 mesh；起点门架 s=34「车公庙 B口」、终点门架 s=total-42「白石洲 B口」；骑行起点 `START_S=40`、默认横向 `lat=6.9`、走廊限位 ±168 m、限速 9.2 m/s（33 km/h）。
- 角色素材：`assets/antony-lod-man-character-5d85c1.glb`（CC BY 4.0 Egunoff/paprika3D，35,114 tris，68 关节 Mixamo 命名，meshopt，加载后 `skinned=7, bones=20`）+ `assets/people/*.glb` 9 个 Gobkit CC0（2.1k–4.8k tris，含 walk/idle）；`vendor/jsm/libs/meshopt_decoder.module.js`、`utils/SkeletonUtils.js`、`postprocessing/SSRPass.js`、`shaders/SSRShader.js` 从 three.js r160 补齐。许可见 `web/play/assets/CREDITS.md`。
- 骑手姿态：`characters.js` 解析式双骨 IK（模型→holder 局部坐标，握把 `toModel(±0.30,1.07,-0.39)`、脚踏 `toModel(±0.21,0.47,0.0)`，pole 外扩；躯干 offsets 仅 hips/spine/spine1/spine2/neck/head 约 0.1 前倾；`rootShift={y:-0.07,z:-0.10}`、`holderOffset={x:0,y:0.03,z:0.17}`）；`holder.rotation.y=PI`、`holder.position` 取 `rider.holderOffset`。调手臂不要再用猜的 Euler 偏移。
- 渲染：`RenderPass → SSRPass → GTAOPass → CleanPass → UnrealBloomPass → OutputPass`；movie 默认（`renderPass.enabled=false`，SSR+GTAO+Bloom），balanced（GTAO+Bloom），fast 直出；`?lite=1` 强制 fast 且主循环不逐帧渲染（`renderNow()` 可直出）；`ssrPass.ssrMaterial.defines.MAX_STEP=128` 必须在构造后、addPass 后与 `ssrPass.setSize` 里都设（`?ssrsteps=` 可调）；GTAO 用半分辨率 `setSize` 包装 + `renderOverride` 隐藏天空/雨线/精灵/透明无深度写入面片；`CleanShader` 钳制 NaN/负值/>1e4/>24，夹在 GTAO 与 Bloom 之间防黑块。
- GTAO 压暗根因：`city_map.js` 建筑多边形墙面的三角形绕序与外法线不一致 → GBuffer 法线错。按有向面积 `area2` 定 `wsign`，外法线 `nx=wsign*ez/el, nz=-wsign*ex/el`，三角形绕序与之对齐，材质 `FrontSide`。改建筑几何后先查绕序/法线再看 AO。
- 起步朝向/里程：`placeHeroAt(s,lat)` 用 `routeQuery(city,px,pz)` 回填 `s/lat/heading`（不要用 `sampleRoute` 切线；拐角 lat 偏移会让最近点跳段导致 s 倒走）；`offRoute = |lat|>17`，R 键 `resetToRoute()` 钳制到 |lat|≤7.4。
- 行人：`createCityPedestrians(scene, city, models, {count:10, seed:20261218, collides})`，落点尝试 5 车道（9.3/9.9/10.5/11.2/8.86）× 两侧，每步碰撞反向；只播 walk，无 Idle 权重混合。车流 `createCityTraffic(scene, city, {count:10, seed:7})`。
- `window.__city`：ready/version/start/restart/backToStart/setTime/getTime/setQuality/getQuality/teleport(s,lat)/setInput/key/setCollisions/pause/resume/finish/renderNow/renderFrame/stats/getState/cityInfo/peopleInfo/riderInfo/trafficInfo/riderBones/setRiderOffset/setRiderPose/setRiderYaw/setRiderPos/heroFocus/hud/getHud/debugPose/setDebugCam/_passes/_objs；`teleport` 参数 `(s, lat=6.9)`。LOOKS 四时段 day/dusk/night/rain，ride-mode 文案如「☀ 晴」。
- 回归：`web/checks/city-smoke.cjs`（GPU 默认 30 项；`SZDQ_SMOKE_LITE=1` 时 27 项、`&lite=1&dpr=0.75`、960×540、截图加 `-lite`、结果 `result-lite.json`）。软件渲染下 rAF 慢，测试等待前进/转向必须用 `waitForFunction` 按模拟量（s−40≥14、|Δheading|≥0.12），不要按墙钟 sleep。证据 `验收/M0/Web真实地图-角色GI-20261218/`：GPU 30/30（3.54 s 加载、63.1 FPS / 535 calls / 973,598 tris）、lite 27/27（1.85 s、97 calls / 169,768 tris）、6+6 截图、result.json/result-lite.json/验收报告.md；经典 play-smoke 仍 67/67。CI `.github/workflows/web-play.yml` 已加 city 步骤（`SZDQ_BROWSER_ARGS=--use-angle=swiftshader,--enable-unsafe-swiftshader`）并同时上传两个证据目录；GitHub Actions `Web Play Smoke` run `50121730176`（head `4a546db`）success：job 4 分 13 秒，play 步骤 170 s、city 步骤 16 s、上传成功；`CI Verify` run `50121730210` success。PWA 154 项、SW `szdq-web-play-v8`；`city.html` 必须有 favicon 链接否则控制台报 404。
- 未验证/已知限制：触屏 UI 未实拍；低端/独显 GPU 未测；行人仅 walk 且建筑贴路段折返；车流骑手为剪影；起终点门架牌偏大；不宣称 GTA6/3A。调研文档 `调研/Web开放世界-真实地图-角色与GI方案-20261218.md`。

## 专家团试玩三包修复与自我迭代闭环（2026-12-18 迭代 1）

- **三包口径（用户拍板）**：① 经典五段与真实地图可保留深圳真实地名（科苑路/白石洲/华强北/深南大道/车公庙），真实品牌/行政区/警用机关/真实人物/具体商业楼宇名仍禁用（需求 3.1 / 14.2 已改）；② 触控热区：主控 ≥56 px（56 dp），行内文字 chips 与次要菜单按钮 ≥44×44 CSS px（WCAG 2.5.5 AAA / HIG 44pt），844×390 不降级，文字 chip 用 min-width/min-height 44 + inline-flex 居中（需求 5.6 红线已改）；③ 城市模式 =「自由兜风 / 路线挑战」：自由兜风不限时可离路线；挑战按有效用时评 S≤16:00 / A≤20:00 / B≤26:00 / C，localStorage `szdq_city_best_v1` 存最佳；`?mode=challenge` 直达。
- **城市 `city_main.js` v0.2.0 关键机制**：`worldFrozen() = paused || confirmOpen || phase!=='playing'` 统一冻结（peds 直接跳过 update、traffic 与雨线不更新、`elapsed` 只在 `updatePhysics` 里累加）；`togglePause(force)` 真面板 `#pause-screen`，`askExit()/closeConfirm()` 退出二次确认（`confirmFromPaused` 记住来源）；`finishRide()` 先判 `state.phase !== 'playing'` 直接返回（避免重复写入最佳）；均速 = km ÷ (elapsed/3600)，上限 `MAX_KMH=33.1`，`MIN_AVG_SEC=30` 以下显示「—」且不计评级；`setMode()` 同步开始按钮/说明/路线牌 kicker/HUD 目标/结算文案；`backToStart()` 重置 elapsed、speed、overlay、hideHud；`toggleHud()` 隐藏后 `#btn-restore-hud` 浮钮常驻（`body.hide-hud` 控制显示）；`fail()` 写 `#error-msg` 并绑定 `#btn-retry` 重载。
- **城市 `__city` 调试 API 新增**：`setMode/getMode/setElapsed/getResult/getBest/resetBest/askExit/closeConfirm/togglePause/freezeSample`；`pause()/resume()` 现在走真实暂停面板；`getHud()` 增 `kicker/timer/rating/avg/dist/rtime/best/mode/modeDesc/startBtn/modeChip/pauseVisible/confirmVisible/hudHidden/restoreVisible`（`hudHidden` 含 overlay 可见性判断）。
- **经典 `input.js` Tab 修复（EXP-03）**：keydown 里先看 `e.target.closest('button,a,[role="button"]')`，焦点在控件上时 `Space/Enter/Tab` 直接 return 交还原生（否则 Tab 全被 `preventDefault` 成拍照，键盘无法走焦点）；非控件时才走 `edges.photo = canPhotoTab()`；`canPhotoTab = state.phase==='playing' && (photoMode || !paused)`；keyup 同理跳过控件上的 Space/Enter。`hud.showStart()` 延迟 60ms 聚焦 `#btn-start`，`startRun()` 里 `activeElement.blur()`。
- **经典新 UI 钩子**：`#rule-warn`（hud.js `setRuleWarn(text, kind)`，kind `bad` 红 / `warn` 琥珀）；`main.js` `computeRuleWarn(st, sec, kmh)`：逆行 >0.45s → 占机动车道 >0.5s → 超速 > 限速+1.2；同一 key 5s 冷却才 toast，事件/横幅激活时不 toast；`queueOnboarding()` 首次（`szdq_onboard_v1`）1.5s / 7.6s / 14.2s 三条提示，仅 playing 且无事件时弹；`__play.getHud()` 增 `ruleWarn / hudHidden / bodyClass`。
- **首包瘦身（EXP-17）**：`sw.js` v9 —— install 只缓存 `precache-manifest.json`（core 75 项：html/js/json/ttf/wasm 6.01 MB）+ 自身清单；`activate` 里 `clients.claim()` 后 `await warmAssets()` 读 `precache-manifest-assets.json`（jpg/glb/ogg 79 项 32.18 MB）并发 6 后台 `cache.put`，并写 `./__assets_warm__` 标记；fetch 仍缓存优先 ignoreSearch（`?lite=1` 命中缓存）、导航离线回退 index.html。`web/checks/build-precache.cjs` 幂等重分割。注意：assets 清单必须随 core 一起被安装缓存（CORE 与 install 里都 concat 了它），否则离线判空。
- **回归与自检**：`play-smoke.cjs` GPU 67/67、lite 67/67；`city-smoke.cjs` 增到 GPU 45 项 / lite 42 项（新增：HUD 隐藏恢复浮钮、暂停面板+冻结采样、退出确认取消/确认、均速「—」/23.3/33.1 钳制、路线挑战 A/S 评级与最佳 PB、自由兜风 HUD 定位、时段纯文字无 emoji、开始界面两档玩法与无开发期标注）；`iteration-review.cjs` 25 项（经典桌面/触屏、城市桌面/触屏 + 对比度）全过，0 控制台/网络错误。CI 仍跑 GPU+lite 四路。
- **踩坑**：① 经典 `sim.finish()` → `hud.showResult` 是 `setTimeout(show, 420/1600)`，viewport resize 后 GPU 主线程忙，自动测试固定 sleep 1200ms 可能还拿不到结果 → 必须 `waitForFunction(#result-screen:not(.hidden))`；② 触屏 `.chip` 只设 min-height 44 时单字 chip 宽仅 20px，必须同时 `min-width:44px`（否则 WCAG 44×44 不过）；③ 触屏 `#event-layer` 居中偏移 42% 会压到左下摇杆，改 `left:50%; width:min(432px,51vw)` 才落进摇杆与踏板之间的空档；④ 城市 `@media (max-height:560px)` 把 `.result-actions .btn-primary` 压到 40px 会低于 44 热区，已改 44；⑤ 城市暂停时行人 `peds.update(dt,...,true)` 仍会微移 0.01，冻结要直接跳过 update；⑥ `hudHidden` 不能只看 `#hud.hidden`，还要看是否有 overlay 可见（`:has(...)` 不改变 class）。
- **证据位置**：自检与前后对照 `验收/M0/迭代闭环/`（review-latest.json、iterations.jsonl、shots/ 10 张、评审报告.md）；全量重采 `验收/M0/专家团试玩-20261218/采集/`（32 张）；专家复测 `验收/M0/专家团试玩-20261218/专家/{01-玩法与手感,02-UIUX视觉,03-深圳文化与叙事,04-移动端无障碍性能,05-技术QA}/复测报告-迭代1.md + 复测结论.json`；经验沉淀 `经验沉淀/2026-12-18-专家团试玩三包修复与迭代闭环.md`。
- **迭代 1 复测结果（2026-12-18）**：5 位专家并行复测齐；首轮 46 条 = 已修复 29 / 部分修复 11 / 未修复 5 / 按拍板保留 1（EXP-24 CUL-03/17）；**P0 4/4 清零**；P1 24 条（含 1 待拍板）= 修复 15 / 部分 7 / 未修 1（EXP-22 无名支路）/ 拍板保留 1；P2 18 = 修复 10 / 部分 4 / 未修 4；复测新发现 23 条（P1×1 M-15/M-R-01 暂停溢出、P2×15、P3×7），复测后顺手修 9 条（暂停面板 844×390 改 panel h332/vh390 两键 44px 经专家 4 同款探针复验；确认框「继续骑行」；骑手格「写实骑手模型」；<title> 去「Web 成品线」；P07 听了一首歌；兜风结算副文去「深南大道」；触屏开始 .start-meta 加一行规则要点；触屏按钮去「H」键名；<30s 自由兜风不计 freeRuns）；vR02Police 内部音频 id 留给合规命名收尾。汇总报告 验收/M0/迭代闭环/评审报告.md；回归：play-smoke GPU/lite 67/67、city-smoke GPU 45/45 lite 42/42、iteration-review 25/25、capture 32 张 0 错；已提交推送 `13b76f3`（前 `84d2b25`），GitHub Actions `web-play.yml` run `50227073730` success（CI lite 通道：经典 67/67、城市 42/42，0 错误）。

## Windows 端 P1 气候系统（2026-12-18 实测）
- `ClimateDirector`（`game/Assets/Scripts/Runtime/LookDev/ClimateDirector.cs`）opt-in：`-climate=season,time,weather`（如 `summer,day,storm`）；时段映射到 TimeOfDayDriver 五关键帧（15:30→16:00、17:20→17:30、18:05→18:30、19:30→19:30、22:30→21:00）；天气改主光强度/色温、雾密度/雾色、闪电（首闪 0.12 s，后 4–9 s 随机）+ `RiderController.SetWetness(brakeMul)` + `WetRoadLook.SetWetness`；季节克隆 `M0Art_Foliage*` 材质乘 Web `foliageTint`
- 探针 `WinClimateProbe.Run`（不带 `-quit`，`SZDQ_CLIMATE_PROBE_DIR` 可覆盖输出）→ `验收/Windows/P1-气候系统-20261218/`（9 图 + `win-climate-probe.json`，pass=true）
- 坑：`ClimateTime` 枚举名与 `UnityEngine.Time` 冲突，类内属性名 `Time` 也会遮蔽 `Time.deltaTime` —— 改名 `ClimateTimeSlot` / `TimeSlot`
- **口径更正（2026-12-18 迭代闭环第 1 轮）**：W3 auto 探针 14 个 dc 样本中位 589（尾部 737–774），「稳态 dc 727–745 超 600 预算」是尾部读数；带 `-wet-road` 的新包稳态 105.8–111.2 fps / dc 957–993 / tris 2.46–2.50M，旧包无湿路 119.8 fps / dc 726–745 → 湿路叠加层 +230 dc / −10 fps，记 P7
- **Weather v1.1（2026-12-18）**：`ClimateDirector` 加 `M0_ClimateVolume`（priority 22，运行时 `VolumeProfile` + `ColorAdjustments`，读 `M0_TimeOfDayVol_From/To` 权重加权基值 + 天气增量：`WeatherAmbientMul {1,0.93,0.90,0.78,0.77,0.85,0.88}`、`WeatherPostExposureDelta {0,-0.11,-0.15,-0.32,-0.34,-0.22,-0.22}`）、`RenderSettings.ambientIntensity = base×mul`、`M0_ClimateRain` 粒子（Stretch，`shape.scale=(24,24,0.5)` + `shape.rotation=(90,0,0)` 才是水平薄板、`startSize 0.02`、α0.34、`lengthScale 24`、`Sprites/Default`、`LateUpdate` 跟相机；雨量 <0.1 不发射，无雨 `Stop(true, StopEmittingAndClear)`）；探针 11/11（meanLum 晴 67.6 / 阴 51.3 / 小雨 46.7 / 暴雨 37.9 / 雷暴 38.1 / 台风前 44.2 / 回南天 54.2）
- **Windows 迭代闭环（2026-12-18）**：门禁 `python tools/win_iteration_review.py`（6 类检查，读 4 份探针 + `GraphicsSettings.asset` + `.build-logs/win-iter/build*.log` + `run*.log`；产物 `验收/Windows/迭代闭环/review-*.json`、`review-latest.json`、`iterations.jsonl`；失败退出码 1）；5 角色报告 `专家团审查报告-第1轮.md`、`问题清单.csv`；闭环文档 `规划/Windows端迭代闭环.md`；经验 `经验沉淀/2026-12-18-Windows迭代闭环与base64-guid坑.md`
- **坑：base64 guid 在 Tuanjie 2022.3 的 YAML 引用里解析不了**——只靠 `Shader.Find` 引用的 shader 必须列进 `GraphicsSettings.asset` 的 `m_AlwaysIncludedShaders`（`{fileID: 4800000, guid: <hex32>, type: 3}`，`m_LengthOfAlwaysIncludedShadersInInspector` 同步计数），且 `.meta` guid 必须是 32 位 hex（工程仍有 90 个 56 位 base64 `.meta`：Editor/EbikeDetail/Audio/Fonts 等，待审计 W-QA-03）；包内验法是日志 `pools=18`（`pools=0` 即没进包）+ `[WetRoad] overlay ready`
- 同步路线 `规划/Windows端同步Web端-对齐清单与路线-20261218.md`（P1–P10）；Windows W0–W3 入库 `84d2b25`
- 包内实跑取证：必须可见窗口（`Start-Process -WindowStyle Hidden` 会 `drawCalls=0`、fps 1000+ 无渲染）；`-m0-event-autoquit` 120 s 内不一定退出，跑够 `[M1-PERF]` 样本后手动 `Stop-Process`

## 2026-12-18 Web 迭代 2 收口（稳定事实）

- Web 迭代闭环自检 `web/checks/iteration-review.cjs` 43 项，必须保持全绿；`play-smoke` 68 项、`city-smoke` GPU 45/45 & lite 42/42。Playwright 用 `channel:'msedge'` headless。
- 经典结算结果由 `finish` 事件同步 `show()` 一次 + 420ms/1600ms 重复；不要只依赖 setTimeout，窄视口/后台页面下定时器首帧可能不触发。`iteration-review` 的结算等待用 100ms 轮询而非 rAF `waitForFunction`。
- 店铺选择层打开时应暂停事件计时（`tickEvent` 遇 `shopChoice` 直接 return），关闭后给 `eventTimer`/`activeEvent.timer` 2.5s/3s 宽限，避免对话中被事件扣心态；测试里用 `__play.setInvuln(8)` 隔离车流碰撞。
- 预缓存清单拆分后 `build-precache.cjs` 只做拆分不再发现新文件；已加缺失项自动裁剪。改名音频时记得同步 `audio/manifest.json`、`audio.js`、`precache-manifest*.json`（本轮改 `evR02Stop` / `ev_r02_stop.ogg`）。
- 暂停面板行程统一用 `st.rideSec`（不是 `clockSec`，后者会到 940:21 量级）；城市回路线后要即时刷新 turn 提示。
- 低端探测口径：本机无真机 GPU，SwiftShader/CPU 4x 节流在无头下均会挂起，未产出 `low-gpu-probe.json`，不要伪造低端帧率结论。
- 评审报告迭代 2：`验收/M0/迭代闭环/评审报告-迭代2.md`；专家复测目录 `验收/M0/专家团试玩-20261218/专家/*/复测报告-迭代2.md` 与 `复测结论-迭代2.json`。

## Windows 端 P2 五段章节与真实里程（2026-12-18 实测）

- 路线 800 m，路线米 ≈ 世界 z × 4.016（m0demo：`routeStartZ=0.4, routeEndZ=199.6, routeScale≈4.016, bikeLaneCenterX=4.4, bikeLaneWidthM=1.8`）；世界 z 段边界 S1→S2 25.80 / S2→S3 65.64 / S3→S4 140.34 / S4→S5 175.20。`sections.json`（`Assets/Config/Rules/sections.json`，guid `11fc564d09f24fbd81f6cc39ca58a367`）打包进 ConfigBundle，运行时由 `SectionDirector` 读，`worlds` 目前只有 `m0demo` 绑定（其它场景 `no-world-binding` 不启用）。
- 段规则：S1 限 10 / S2、S3 限 25 / S4 推行 ≤6（0.9 m/s² 自动推行到 6 km/h，超限按 4.5 m/s² 回落，电机停响）/ S5 限 10 且横向钳位 [3.6, 5.2]、碰边 1.5 m/s。切段滞回 `SwitchHysteresisM=1.0` 路线米；日志 `[Section] loaded(... hysteresisRouteM=1.0); source=bundle,sections=5`、`[Section] enter Sx worldZ=... routeM=... entrySpeedKmh=...`。
- 真实里程：`RiderController.DistanceMeters` 与耗电按固定步刚体真实水平位移（`_lastFixedPos`/`movedM`，`Teleport`/`ResetTrip` 同步基准点）；被顶住/到墙后不增长。`M0EventRideBridge.FinishDistanceM=194.5f`（路线 195.6 m；兜底 `FinishPositionZ=199.3 && SpeedKmh<0.5`）。包内走完约 63 s、结算里程 195 m。
- AI 车流物理阻挡：非机动车道 AI 两列（x 3.95 / 4.85，BoxCollider 0.72×1.40×1.90，12–22 km/h，临停 1.5–3 s）会顶慢/顶停玩家（实测 t≈20 s 把玩家从 x 4.40 碰偏到 4.71）；记 W-PLAY-02 待玩法评审。
- 探针/门禁：`WinSectionProbe.Run` 32 项（`routeOdometerRealDisplacement` 要求 `|DistanceMeters − (endZ−4)| ≤ 3.0`）；`tools/win_iteration_review.py` 18 项，要求每份 run 日志含 `[Section] loaded(` 且 `source=bundle`、`[Section] enter S1–S5` 全覆盖且序列严格 S1→S2→S3→S4→S5。
- 打包/取证坑：新增脚本后首次打包可能瞬态 `error CS`（Bee 增量重试），重打即可，以 `build.log` 无 `error CS` 且 `result=Succeeded` 为准；`M0LoopAutoDriver` 每秒打 `[M0LoopAutoDiag] t= z= x= kmh= odo= sec=` 可核里程与段；包内截图会覆盖 `build\Logs\`，要存档须先 copy 再跑下一档；构建日志被进程锁时用共享读。
- 已知遗留（open）：W-PLAY-02 AI 物理阻挡、W-ART-06 S4/S5 无对应街景与收窄视觉（仍 M0Demo 写字楼商街）、W-QA-03 悬空 guid（`EB_电鸡精细.prefab` 30 个 hex guid 仅 14 匹配）、W-QA-08 Web `sim.js` 仍自带 SECTIONS 常量未读 `sections.json`。

## Windows 端 P3 事件库 58 与 7 结局（2026-12-18 实测）

- 数据：`game/Assets/Config/Rules/events_library.json`（guid `d1f4c8b2e6a34d7f9c5b0e8a3d6f2714`，`node tools/export_win_event_library.mjs` 从 `web/play/src/events46.js` 导出）+ `Config/Rules/endings.json`（guid `e6a0d4c8b2f74e1a8d3c5b9f0e7a3625`）；打包进 `ConfigBundle` 共 47 JSON。58 = 46 扩展（22 选择/24 自动、72 行后果）+ 12 M1（`Events/*.json` 合并，`m1Events` 记 id：T01–T04、R01/R02/R05/R06、W01、A05、F01、F02）。
- 池与上下文：S1 7 / S2 17 / S3 33 / S4 16 / S5 26；上下文规则 27 条（键 seasons/times/conditions，空数组=不约束）；默认选择 30 条；轮换表 12 条 `eventCycle`；间隔 S1 10–15、S2 8–12、S3 6–9、S4 8–12、S5 8–12 秒。P11 只在 S4/S2/S5 池（不在 S3）。
- 调度 `RideEventScheduler.PickNext(section, season, time, condition)`：① `context`（不与 lastEventId 重复 + 在库 + 满足上下文）② `relaxed`（有上下文但无命中时只去重；无上下文传 null 记 `plain`）③ `cycle`（`EventCycle[cursor % len]`，与 Web 同语义）；cursor 按 `poolKey` 各自维护、`(idx+1)%pool.Length`。`RollIntervalSeconds` xorshift32 确定性（默认种子 20261218）。
- 7 结局（`EndingEvaluator.Evaluate`，按 order 首条命中）：`no-ride`(crashes≥3) > `push-home`(battery≤0 或 wallet<0) > `fines`(fines≥2) > `rough`(status<30) > `midnight-snack`(status≥60 且 fines=0 且 clock≤1170 分=19:30 且有夜宵局) > `decent`(status≥70 且 fines=0 且 clock≤1170) > `ordinary` 兜底；`{clock}`→HH:MM、`{fines}`→次数；`FormatClock(1440)="00:00"`。
- 包内 opt-in：`-p3-event-rotation`（`-p3-event-first-delay 1.5` 默认 1.5 s）；日志 `[EventLib] loaded(source=bundle,events=58,extension=46,m1=12,choice=29,auto=29,outcomeRows=72,pools=5,context=27)` 与 `[EventLib] pick #n id=… name=… section=… pool=… path=context ctx=season=…,time=…,condition=… ctxSource=runtime scanned=… t=…s next=…s`；`ctxSource=runtime` 来自 ClimateDirector.Applied。63 s 局抽 7 次：`P02,T05,R01,T03,R04,T10,T08`（暴雨/晴一样，因池前部无约束事件，W-PLAY-04）；R01 闭环结算不变（62.4 s/195 m/-50）。
- 探针 `WinEventProbe.Run`：纯 EditMode 不用 Play，约 40 s；输出 `验收/Windows/P3-事件库与结局-20261218/win-event-probe.json`，**`checks` 必须是键→布尔对象**（门禁 `check_probes` 按 `.items()` 遍历），详情在 `checkDetails[]`。25 项含 480 抽样、W05/P11/W09/F09 语义、relaxed/cycle 迷你库、18 例结局。
- 门禁 `tools/win_iteration_review.py` 现 32 项：+P3 探针；对含 `[EventLib]` 的日志用 `EVENT_LIB_PATH` 源 JSON 独立复核 picks（id 在段池/在 58 条/`path=context` 满足三维约束/相邻不重复/≥4 次且 ≥3 段）；+「至少一份 `-p3-event-rotation` 日志」；旧 P2 日志（无 `[EventLib]`）不触发 P3 单日志项。反例自测：缺 P3 日志 19/20 FAIL，篡改 1 条 pick 25/26 FAIL。
- 新 .meta guid：`EventLibrary.cs` `a3c7e1f4b2d94e6fa1c8d5b7e2f04913`（Runtime/Rules/）、`RideEventRotation.cs` `b8d2f6a1c4e74b3d9f0a2c5e7d1b8346`（Runtime/EventLoop/）、`WinEventProbe.cs` `c5e9a3b7d1f24c8ea6b0d3f7c2e4195a`（Editor/）。
- 读配置坑：`EventLibrary.TryLoadDocument` 在编辑器下若 ConfigBundle 未含 `events_library.json` 会回退磁盘（否则改完 JSON 必须先打包才生效）；打包后 `source=bundle`。
- 遗留 open：W-PLAY-03 非 R01 事件无 HUD 横幅/选项/后果、W-PLAY-04 短局两气候同序列、W-PLAY-05 7 结局未接结算、W-QA-08 Web 仍自带常量、W-PLAY-02、W-ART-06、W-QA-03、W-PERF-01。

## Windows 端 P4 气候特效与街景生命（2026-12-18 实测）

- `ClimateFxDirector`（`game/Assets/Scripts/Runtime/LookDev/ClimateFxDirector.cs`，`[DefaultExecutionOrder(215)]`，guid `e7b1c3d5f2a6489b8c0d1e2f3a4b5c60`）：4 套 ParticleSystem（petals 88 / leaves 64 / debris 52 / motes 40）按 Web `climate_fx.js` 同序（mulberry32(20261218)，每实例先取色 1 次再 wx,wy,wz,vx,vy,vz,phase,spin,size,sway 10 次），LateUpdate 手动积分 + 相机中心 28×8.94×26 盒取模循环（x±14、y 0.06..9、z cam.z−20..+6）；程序化 64×64 贴图 + `Sprites/Default`；0.8→2.2 m 贴脸渐隐（Windows 侧观感修正）；彩虹 56 段 × 径向 7 圈顶点色网格，位置 (cam.x, 0, cam.z+105)（Unity 朝 +z，Web 朝 −z 用 −105），`_Color/_RendererColor` 必设 white，湿天气转 clear/cloudy 自动 `SetRainbow(18)`；CLI `-climate-rainbow=<sec>` / `-climate-fx-off`；日志 `[ClimateFx] fx(season=…, time=…, weather=…, wind=…, petals=…, leaves=…, debris=…, motes=…, visible=…)`。数量表：春 clear 72/cloudy 58/light-rain 24/humid 20；秋 clear·cloudy 54/light-rain 22/湿 10/其它 6；碎屑 typhoon 46/storm 18；浮尘 夏(day·golden × clear·cloudy)32、春(day·golden × clear)20。
- `M0Pedestrians`（`game/Assets/Scripts/Runtime/M0Pedestrians.cs`，`[DefaultExecutionOrder(160)]`，`[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]`，guid `f4a2d6b8c0e143579a7b8d0e2f4c6a81`）：14 行人（左右人行道各 7，x −7.4..−6.0 / 6.0..7.5，mulberry32(7788)），每人 4 渲染器（胶囊躯干/球头/单块腿/程序化合并伞网格：8 边锥 r0.62 h0.24 + 6 边杆），`BodyParts=56`、`SharedMaterials=17`（躯干 8 色×0.8 + 头 + 腿 + 伞 7 色）；`umbrella = i%7!=0` → 12 人带伞；`showUmb = rain>0.3`（storm .88/thunder .82/typhoon .38 显示；light-rain .28 不显示）；绕玩家 ±55/62/96 m 循环夹 [6,194]；不参与碰撞；全部 `shadowCastingMode=Off`、材质 `enableInstancing=true` 且 `renderQueue=2990`（避开 WinSSAO DepthNormals 预通道对不透明队列二次绘制，`ZWrite On`，雨幕 q3000 之后画）；日志 `[Pedestrians] peds(count=14, umbrellaCarriers=12, parts=56, sharedMaterials=17, …)`。
- `ClimateDirector` 闪电补光：`FlashBoost/FlashFillIntensity/FlashBoostPeak/FlashFillPeak` + `M0_FlashFill` 无阴影方向光（色 0.84,0.90,1.0，Euler(52,−28,0)）；`flashEnv=clamp01(_flashLeft/0.10)` → `postExposure = pe + flashEnv×1.3`（`EffectivePostExposure` 只记基值 pe，保 P1 断言）、`_flashFill.intensity=2.4×flashEnv`；`Apply` 末尾调 `ClimateFxDirector.Ensure().Apply(...)`。
- 探针 `WinClimateFxProbe.Run`（纯 Play 多阶段，guid `9c3e5a7b1d4f4e628a0c2d4e6f8b1a35`，~160 s）：固定机位 (4.4,2.4,8) rot(6,0,0) fov62 1600×900，9 锚点 + 消融（10/11 春晴特效开/关、12/13 暴雨行人开/关）+ 自动彩虹 + 特写 14/15 + 7 段 dc（`Time.timeScale=0`，`ProfilerRecorder(Render,"Draw Calls Count")`），输出 `验收/Windows/P4-气候特效与街景生命-20261218/`（22 图 + `win-climate-fx-probe.json`，18 项 checks；env `SZDQ_CLIMATEFX_PROBE_DIR` 可覆盖）。终版 j：`springFxOnOffDiff 0.451 / umbrellaOnOffDiff 3.54 / autoRainbowSec 17.96 / lightning lum 38.54→103.6 boostPeak 0.926 fillPeak 2.22 / dc 565→567→598→600（FX +2、行人 +33、总 35）/ box checked 92 violations 0 / peds movedDelta 0.373`。
- 门禁 `tools/win_iteration_review.py` 现 **52 项**：+P4 探针（及 3 项独立复核：内置 Web 规则表 `FX_WIND/FX_RAIN/FX_WET/expected_fx()` 复核 9 锚点；闪电>0.75 且补光>1.8、彩虹仅黄昏锚点且 autoRainbowSec∈[10,25]；行人 14/56/17/12 + 粒子盒 0 越界 + dc 增量 0–45）；对含 `[ClimateFx]` 的包内日志 2 项（计数/风速/visible + 与 `[Climate] applied` 交叉核对；`[Pedestrians]` 14/12/56/17）+ 汇总 1 项；旧 P2/P3 日志不触发。反例：缺 P4 探针 48/49、探针 debris 46→40 51/52、日志 debris 18→30 & parts 56→40 21/23、删 `[ClimateFx]` 行 21/22。
- 包内实跑：`run-p4-storm.log`（`[ClimateFx] debris=18 wind=0.24 visible=True`、`[Pedestrians] 14/12/56/17`，结算 60.1 s/195 m/−50）、`run-p4-spring.log`（`petals=72 motes=20 wind=0.08`，结算 60.4 s/195 m/−50）；P1 回归 `WinClimateProbe` 11/11（9 图 + json 已重拍为含行人/季节粒子版）。截图 16–22 在 P4 目录。
- 坑：新增 `.cs` 后首遍构建/探针可能瞬态 `error CS0246/CS0103` + Tundra「requires additional run」同进程自动恢复，重打第二遍即 0 行（留档 `build-attempt1-transient-cs0246.log`）；`Sprites/Default` 顶点色网格 `_Color/_RendererColor` 须 white 且顶点色每圈都要有 alpha；WinSSAO 开时透明队列 2990 可让行人只画一遍；探针状态机进度计数只能自增一处；dc 采样前 `Time.timeScale=0` 冻结 AI；闪电首帧峰值 = 1−dt/0.10（60–120 fps → 0.83–0.93），阈值设 0.75；新 P4 探针输出目录固定默认，`WinClimateProbe` 重跑会覆盖 P1 证据文件。
- 遗留 open：W-ART-07 行人占位造型/无投影（P6）、W-ART-08 碎屑偏大（低）、W-ART-09 闪电帧亮度 +169% 待观感确认（建议加减弱闪光/关特效 UI 开关）、W-QA-10 探针自身坑（已修复）；W-PLAY-02/03/04/05、W-ART-06、W-QA-03/04/07/08、W-PERF-01 延续。

## 2026-12-18 Web 迭代 3 收口（稳定事实）

- 迭代 3 全量回归基线：`play-smoke` GPU 69/69、lite 69/69；`city-smoke` GPU 45/45、lite 42/42；`iteration-review` 49/49；`expert-playtest-capture` 33 张 0 错；预缓存核心 75 项 6.05 MB + 素材 79 项 32.18 MB。新增检查：C-08 分层/C-10b 已购/C-15b inert/T-04b 摇杆 slider/T-05 油门角区/D-15 骑回过程/D-19 打卡/D-20 补给/D-21 结算统一/D-18 竖屏提示。
- 低端探测脚本 `web/checks/low-gpu-probe-iter3.cjs`（硬超时 55s）已产出 `验收/M0/迭代闭环/low-gpu-probe.json`：桌面 AMD Radeon D3D11 46.4fps/p95 25.2ms；SwiftShader+4×CPU 4.8fps/p95 216.7ms。仅作近似，真机低端帧率未验证。
- 经典店铺：`SHOP_GOODS` 2–3 个分层商品（小吃/饮料/主食）+「看看」；无 `#btn-shop-cancel`；`#shop-marks` fixed z22 投影 `.shop-mark`「已购 · 店名」，sugar 选项索引 0 芝麻糊/1 杨枝甘露/2 看看。测试引用同步。
- 城市内容层：`CITY_STAMPS` 7 个自动打卡（st6 已改「华侨城路口」）、`CITY_STOPS` 3 个补给（近点按 E/触屏 `#btn-interact`，仅近点且 touch 显示，内联 44px）；`__city.collectibles()` 可测；兜风目标显示「打卡 x/7」；结算 `#result-extra`。
- 城市偏航：`resetToRoute` 置 `state.returning` 1.4–2.6s 缓动骑回，文案「↩ 正在骑回主路 · 约 N.N 秒」；时长按真实目标点距离 dist/10。`offRouteForTest(800,40)` 的投影距离与几何 40m 不同，测试注意。
- 经典遮罩 inert：`main.js` `fail()` 之后的顶层 MutationObserver 同步四层 `inert/aria-hidden`；`syncOverlays` 在开始层显示且焦点落 body 时回焦 `#btn-start`。`#toast` 已移出 `#hud`（fixed z26），修复 QA-R2-02。
- 竖屏触屏：经典 `#event-layer` 在 portrait media 内上移 top 112px 避让摇杆/踏板；城市新增 `#rotate-hint` 和 .96 遮罩；两模式结算均左对齐收据式（客户端 600px）。
- 测试坑：重场景下 Playwright `waitForFunction` 会假超时（页面已满足条件），统一用 Node 侧 evaluate+sleep 轮询；capture 复核 33 张 0 错。draw 里非触屏不要直接 inline display 显示 `.touch-only` 按钮。
- 专家迭代 3 结论：专家 2/3/4 通过（2、4 开放项 0，3 仅 1 P3 备查）；专家 5 pass-with-observations（QA-R2-02 已补修待复核）；专家 1 通过但 P1=2（城市动态事件/店铺分支、路口导线/提前变道）留 M1，P2/P3 为观察项。报告 `验收/M0/迭代闭环/评审报告-迭代3.md`。

## Windows 端 P5 五层音频（2026-12-18 实测）

- 清单与素材：`web/play/audio/manifest.json` 48 项（music 4 / ambience 11 / event 23 / ui 4 / vehicle 6；原 Ogg Opus 4.42 MB；license「全部自制/原创程序化合成，可商用，无第三方」）；`tools/export_win_audio.py` 用 `ffmpeg -c:a libvorbis -q:a 4 -ar 48000 -ac <manifest channels> -map_metadata -1` 转码 48 项到 `game/Assets/Resources/Audio/Play/<同文件名>.ogg`（6.61 MB），原清单逐字节复制到 `game/Assets/Config/Audio/play_audio_manifest.json` 进 ConfigBundle（key `Audio/play_audio_manifest.json`）；`--check` 只校验；Unity 自动生成 48 个 `.ogg.meta` 与 `Play.meta`（随目录入库）。
- `AudioPlayManifest`（guid `21149e9f068a42029f7711501e032dfd`）：读 bundle→磁盘回退，条目字段 key/file/layer/loop/duration_s/note/lufs_i/peak_dbfs/channels/sample_rate；`Source=bundle`。
- `AudioDirector`（`game/Assets/Scripts/Runtime/Audio/AudioDirector.cs`，guid `447d0d1f3eac4d7d9cb186553408258c`，`[DefaultExecutionOrder(-44)]`）：`OptOutFlag=-p5-audio-off`、`ProbeFlag=-p5-audio`；常量 master .85 / music .82 / amb .90 / veh .92 / sfx .95 / ui .90 / LayerGainScale .92 / τ music .35、amb .45、chain .12 / EventHoldSeconds 5 / ThunderInitialCooldown 12 / RainThunderThreshold .55 / RngSeed 0x51ee7c0d / SfxPoolSize 16。
- 配乐权重（Web 同源，3 位小数）：S1 `.72/.03/.10/.04`、S2 `.72/.06/.22/.02`、S3 `.68/.10/.34/.02`、S4 `.58/.04/.55/.117`（releaseMood S4 .15×.78=.117）、S5 `.50/.03/.09/.58`→playing 强制 release≥.60；menu `.56/0/0/.12`；result `.22/0/0/.85`；事件 tension≥.55 时 `tension=max(…,.58); main×.86; rhythm×.85`（R01 → `.585/.580/.289/.020`）；暂停 duck .28、拍照 .5；clamp 1.2。环境 11 路顺序 `bedCity,bedTraffic,bedAc,ambMainRoad,ambNightStreet,ambHeavyRain,ambBridge,ambConstruction,ambOffice,ambMarket,ambVillage`；雨 `rainW=.95·rain^1.1`（S1×.78 / S4×.62 遮挡），`ambNightStreet≥.16·rain`，`bedTraffic×1−.35r`，`ambMainRoad×1−.22r`；暂停 .30、拍照 .55；S1 环境 `[.46,.20,.42,.16,.22,0,0,0,.72,0,0]`，S3 rain .9 → `ambHeavyRain .846, bedTraffic .247, ambMainRoad .497, ambNightStreet .34`，S4 rain .9 `ambHeavyRain .525, bedTraffic .123`。
- 雷/闪电：`tickThunder` 雨>0.55 且 phase 非 paused/result，启动冷却 12 s，触发后 `16+rnd×22` s，name=rnd<.5?thunder1:thunder2，pan=(rnd×2−1)×.6，gain .5 走 sfx；`ThunderStrike` 共享 RNG，name 同上，pan=(rnd×2−1)×.55，gain .6 走 amb；`Mulberry32(0x51ee7c0d)`：安装时先为 11 路环境各抽 1 次起始偏移（共 11 抽），后续雷/闪电共享。实测探针 `thunder1 pan −0.567 / strike pan −0.421`；暴雨包 3 thunder（rain=.88, next 18.6/24.4/21.1 s, pan .08/.56/.35）+ 12 strike；春晴 0/0。
- 事件/UI/载具：`EventCues` 43 条（R01=`evR01Drone .68` + `evMegaphone .50 delay .55 pan −.1`）+ `VisualCues` 6 条；`PlayEventCue` 0.5 s 同 id 去重并置 activeEvent 5 s；`Outcome` 3.5 s 同 visual 去重返回 `cue-duplicate`，fresh rain→`evW01RainSurge`，good/bad/info→`uiConfirm/uiBack/uiClick`；UI click .65/confirm .85/back .80/shutter .90；payment `evPayment .8`；splash `evA05Splash .68`；drone `evR01Drone .65`；horn `vehHorn .85 pan .05` 冷却 .22 s；crash=`evCollision .85`+`evFall .72 delay .14` 且 tension≥.8；sting；load/push `vehChain` 连续源；载具边沿 accel/brake/turn 冷却 2.0/1.2/2.4 s。
- 日志格式：`[Audio] installed(clips=48, missing=0, music=4, ambience=11, event=23, ui=4, vehicle=6, source=bundle, master=0.85, phase=playing, section=S1)`；`[Audio] section(id=S1, phase=playing, event=-, tension=0.000, music=[main=0.720,tension=0.030,rhythm=0.100,release=0.040], ambSum=2.18, duck=1.00)`；`[Audio] duck(reason=…, paused=…, photo=…, music=[…], ambSum=…)`；`[Audio] cue(id=R01, items=2, names=evR01Drone+evMegaphone, sfxCount=2)`；`[Audio] thunder(name=…, pan=…, rain=…, next=…s, count=…)`；`[Audio] strike(name=…, pan=…, strikeCount=…)`；`[Audio] phase(...)`；`[Audio] takeover ambient (old AmbientSoundscape suppressed)`。打包版默认安装（`-p5-audio-off` 关闭、回退旧 AmbientSoundscape）；编辑器仅 `-p5-audio` 或探针 `Ensure()` 安装；`AmbientSoundscape.Bootstrap` 在打包版 P5 生效时直接 return（包内无 `[M0Ambient]`）。
- 集成：`M0Sfx.PlayEvent` 若 `AudioDirector.Instance != null` 转发 `PlayEventCue`；`M0Input.HornPressed`（H 键）；`M0Hud` 底栏提示加 `H 喇叭`；`AudioDirector` 每帧从 SectionDirector 同步 section、M0EventRideBridge RunFinished/SummaryVisible→phase result、ClimateDirector 天气雨量→`ClimateCatalog.WeatherRain`（storm .88 / clear 0 等）与 `Flashes` 变化→`ThunderStrike()`。
- 探针 `WinAudioProbe.Run`（guid `f638fbe2ac624e2daebdcb6d34e849e4`，env `SZDQ_P5_OUT`，输出 `验收/Windows/P5-五层音频-20261218/win-audio-probe.json`，`checks` 21 键、`cases` 12 条含 expectedMusic/targetMusic/measuredMusic/expectedAmb/targetAmb/measuredAmb/targetOk/measuredOk/ok）：d 版 70.3 s pass=true 21/21；`loopTimes musicSpread=0.000 ambSpread=29.202 musicPlaying=4 ambPlaying=11 pool=16`；`clipFormat fmtBad=0 maxDurDiff=0.007`；`duckLogs` 4 条（paused/photo 进出）；`sfxCount=18`、`sectionLogCount=12`。首次探针含 48 ogg 首次导入 214.8 s。
- 门禁 `tools/win_iteration_review.py` 现 **80 项**：+P5 PROBES（1）、`check_p5_probe` 3（清单/素材与 Web 清单逐项相等+48 文件 vorbis 头；12 态按内置 Python `audio_music_weights/audio_ambience_weights` 独立复核期望/目标/实测三层；子项摘要：cue 43、雷/strike、duck 4、musicSpread<.15、ambSpread≥3）、每份含 `[Audio] installed(` 日志 4 项（installed+takeover；五段 section 权重独立复核 event/tension/duck=1；cue 名在清单内；雷/闪电门控对照 `[Climate] applied` 天气/lightning）、汇总 1 项证据链；+15 由新日志触发旧检查。反例 A–G 全拦；正式 80/80 `review-2026-12-18T13-47-45-400Z.json`。
- 构建：终版 `.build-logs/win-iter/build.log`：`[ConfigBundle] 48 个配置 JSON`、`result=Succeeded sizeMB=174.84 time=00:00:26.72 errors=50 warnings=81`、`error CS` 0 行；包体较 P4 +19.72 MB（Vorbis 6.61 MB + Unity 音频打包膨胀）。包内实跑：`run-p5-storm.log`（installed、takeover、S1–S5、R01 cue、thunder×3、strike×12、无 M0Ambient、结算 64.5 s/195 m/−50 R01-C1）、`run-p5-spring.log`（installed、S1–S5、R01 cue、0 thunder/strike、无 M0Ambient、结算 64.0 s/195 m/−50）。
- 边界/遗留：混响发送与 DynamicsCompressor 未复刻；雨噪合成层由 ambHeavyRain 承担；motor_ride.ogg 随包但未混音（MotorSound 合成）；event 活跃 5 s 持有窗口；无五总线音量 UI（仅 M 全局静音）、无暂停/拍照 UI；result 阶段仍随闪电播 strike；探针不断听感，**听感签收待用户**（W-AUDIO-01/02/03、W-QA-11）。
- 坑：Web Ogg Opus 必须转 Vorbis（门禁查文件头）；旧 AmbientSoundscape 不能只 Destroy，要在其 Bootstrap 打包版让位；`toFixed(3)` 链式权重不可手抄（S4 release 0.117、S5 release≥.60），门禁独立 Python 复算；section 日志须带 event/tension/duck；反例自测勿改正式探针 JSON（只能改副本，B 步覆写后重跑探针恢复）；后台构建轮询前先删旧 `build.log`，否则匹配旧 `result=Succeeded` 提前误杀；`Start-Process -Wait` 前台会被 300 s 工具上限打断；Tuanjie 构建完成后进程不自动退出。

## 2026-12-18 Web 迭代 4 收口（稳定事实）

- 迭代 4 最终回归：`play-smoke` GPU 69/69（perf 27.0 fps）、lite 69/69；`city-smoke` GPU 55/55（51.1 fps / 596 calls / 1,133,488 tris）、lite 52/52；`iteration-review` GPU/lite 均 58/58（新增 D-27b 歇脚钮热区、D-24/D-28 焦点断言）；`expert-playtest-capture --only=classic` 20 张 + UI、`--only=city` 13 张 + UI，errors=0；`build-precache` core 75 项 6.08 MB + assets 79 项 32.18 MB（SW v9 两层）。注意 `play-smoke.cjs` lite 与 GPU 都写 `result.json`，最终顺序先 lite 后 GPU；`iteration-review.cjs` lite 覆盖 `review-latest.json`，同样 GPU 最后跑。
- 城市交互（`city_main.js` + `city.html`，`__city` version 0.3.0）：F/触屏 `#btn-horn` 鸣笛（WebAudio 392/494 Hz square 0.24s、0.16s 节流、计数）；V/`#btn-view` 三视角 chase→first（`heroRoot.visible=false`、fov62）→far（fov55）；T/`#btn-photo` 拍照模式（`body.photo-mode` 隐藏 HUD、`#photo-ui`、冻结物理/用时、`photoOrbit/photoZoom/photoCapture`、PNG dataURL GPU≈2.1MB、单指/双指/滚轮、进入聚焦 `#btn-photo-shot`、退出回焦 `#btn-photo`）；E/`#btn-interact` 开 `#city-dialogue`（1 补给/2 问路/3 先走了）；4 类路遇 `ENCOUNTERS`（repair/courier/rain/tea，每类 2 选项+reply）首触 26s、之后 32+rand×20s，弹出冻结物理/用时、选择后重排，`closeModalStates()` 保留统计、`resetInteraction()` 重置；`setElapsed()` 把 `encounterNext` 推后 ≥sec+30；路遇只在 `!returning` 触发；模态期间隐藏 `#city-prompt/#btn-interact`；弹窗 `role=dialog aria-modal aria-labelledby`，初始隐藏态 `inert=true`。
- 触屏三键 `#touch-actions`：844×390 横屏 56/86/56×44、y248–292；390×844 竖屏 56/67/56×44、y702–746；对比度 16.72；与 pads/top-actions/mini/route/speed-cluster 0 重叠；`#btn-interact` 近店可见 ≥44、离店隐藏（D-27b）。
- 城市场景（`city_map.js`）：`buildDashes` SUB=6 中心差分切线，`skipCorners` 中点 ±7m 航向差 >0.34rad 跳过；`cityInfo().lane = { dashes: 3352, turnDashesSkipped: 104, subdiv: 6 }`；`rhythm={markers:25, shelters:9}`、`rhythmProps:34`（每 270m 交替侧里程牌「路名 / 距起点 x.x km」，每 760m 候车亭：柱/顶棚 `0x2a3038`/半透明背板 `0x6f7f8f` opacity .24/木凳）；招牌池改 鹏城通讯 / 街坊药房 / 巷口早餐；cp1 reply 改「跟着路边那条虚线路标走」。
- 经典店铺（`main.js`/`hud.js`/`index.html`）：`shopHighlights` 7 组琥珀薄框（目标脉动 0.58+sin(now/210)*0.3、已购常亮 0.8，reducedMotion 0.8）；锚点 `(±6.2,3.05,z)`，clamp `x[160,W-160]/y[76,H-150]`，气泡 `translate(-50%,-100% - 12px)` + 下箭头；`__play.shopHighlightInfo()/shopAnchorInfo()`；实测锚点 x=792/y=171、气泡 top=121.64/cx=791.98。经典第一人称 A08 黑色围框确认为原有车把/前挡框架（有意保留）。
- S5（`sections.js`）：`facL/facR` 贴图 `RepeatWrapping + repeat(6,1)` 修 Box UV 把 6 列窗拉满 92m 的长条亮白带，`emissiveIntensity .55/.5`；AC `0x757872` 厚 0.14（左 x=-10.10/右 -3.82，托架+格栅）；管线 -10.12/-3.72 入墙；塑料筐 `0x4f524f`；巷尾暗墙 7.4×12.6×0.6 at (-6.95,6.0,-759.3)。
- 专家迭代 4：1 玩法通过 84/100（P2 N-01 拍照无相册/2.1MB、N-02 路遇 4 条池 → M1；N-03 问路后出口保留；N-04 鸣笛无振动/引擎音 M1）；2 UI/UX 通过（ACT-01 歇脚钮→D-27b 已修；ACT-02 经典围框保留；ACT-03 城市右侧白板青顶=新增候车亭已压暗；ACT-04 A11 旧 toast=采集传送残影）；3 文化有条件通过（P1 中国移动已改；P2 准连锁/里程口径已改；华强北/燕南路与门头同名记 M1）；4 移动通过（A4-01 拍照焦点/A4-02 初始 inert/A4-03 文档补全均修）；5 QA pass-with-observations（QA-R2-02 复核已修；`web/play/README.md` precache 口径已改 v9 两层）。报告 `验收/M0/迭代闭环/评审报告-迭代4.md`；经验 `经验沉淀/2026-12-18-迭代4全量收口.md`；真机清单 `验收/M0/真机自测-迭代4.md`。
- 提交与 CI：`5eb820c` 已推 main，`Web Play Smoke` run `50318567234` success（https://github.com/zgqy379/shenzhen-ebike-simulator/actions/runs/50318567234，head 5eb820c）；推送需经本机代理 `-c http.proxy=http://127.0.0.1:7890`（直连 GitHub 443 超时）。
- 坑：`play-smoke` GPU 在并行负载/重场景下出现过 13.1fps + calls 1820 + 摔车用例失败，单跑恢复 69/69；拍照退出 HUD opacity 过渡需等待 ≥700ms 再断言；`expert-playtest-capture` 的 S5 视觉必须用真实 GPU 抓图（lite 不更新 sections）；A11 旧 toast 是采集快速传送残影。

## Windows 端 P6 角色与动画（2026-12-18 实测）

- 资产管线：`tools/export_win_characters.py` 从 Web 成品线导出 10 角色（Antony 写实骑手 + 9 Gobkit 行人）到 `game/Assets/Models/Characters/`，meshopt 解压、simplify 0.80（35,114→29,722 tris）、WebP→PNG、去 `EXT_texture_webp`；**重建 bufferView 必须保留原字段（尤其 `byteStride=24` 交错顶点）**，`--check` 已加「同 primitive 多属性共享 bufferView 必须有 byteStride」校验；输出 `game/Assets/Config/Characters/characters_manifest.json`（`license_status=PASS`；Antony CC BY 4.0 / 作者 Egunoff / 来源 sketchfab 5d85c11507974daea2b9410c58ee23aa / 上游 paprika3D / `attribution_required=true`；9 行人 Gobkit CC0）；署名 `game/Assets/Models/Characters/CREDITS.md`。`CharacterPipeline.BuildInternal` 生成 `Resources/Characters/CharactersLibrary.asset` 与 `game/Logs/character-pipeline.json`（`riderHeight=183.455`、`bones=13`、ok=true；C# 写裸布尔用 ToString().ToLowerInvariant）。`CharacterLook.cs` 转 URP/Lit 共享材质（队列 2990、instancing、SMR Bone4/updateWhenOffscreen、行人身体投影 On / 伞 Off）。
- 骑手 `RiderRig.cs`：20 个 Mixamo 映射键，68 关节（`riderMixamoNodes=67`）；三姿态 Ride/Push/Walk 两骨 IK + 躯干/头目标；holder 局部偏移 Ride `(0,0.03-rb.y,-0.17-rb.z)`、Push `(-0.24,-0.94,0.23)`（`cx=-pushHolderLocalPos.x`）、Walk `(-0.62,-0.94,0.03)`；手目标 Ride `(±side*0.29, 1.05+bob*.3, 0.55+sway)`、Push `(cx ± side*0.24, 1.045, 0.37)`；脚目标 Ride `(±side*0.21,0.44,0.17)`、Push/Walk y=0.14；公开 `SetPoseOverride/ClearPoseOverride/pushMode/LeanAngleDeg/ResetToBasePose`；探针实测 Ride 手误差 0.0264/0.0126、Push 0/0.054、脚误差全 0（Push 右手余量 0.006，改比例需重测）；`RiderRig` 需 `using SZDQ.Config` 的探针记得引用。玩家车身倾角按 Web 规则=0（仅 AI 车压弯），骑手转向 rect 侧倾约 15.5°。
- 车壳：玩家电鸡用 `game/Assets/Models/EbikeDetail/EB_电鸡精细.prefab`，其 `EB_Body` 曲壳网格导入后 994 顶点/1,428 tris/spanZ=1.459 m/normals 完整；探针 `scooterShellOk` 断言 ≥500 verts、≥700 tris、≥1.2 m、法线数=顶点数。
- 行人 `M0Pedestrians.cs`：14 行人（9 模型轮换 OfficeLady/ItEngineer/SecurityGuard/DeliveryRider/OfficeWorker/Student/GrandmaShopper/FoodCourier/AirTraveller，Legacy Walk 1.033 s），结构 **14 SMR 身体 + 14 伞 = 28 部件、16 共享材质**（9 角色+7 伞色 `#1c2f45 #202226 #d6a41e #7f93a4 #7a2f2b #2c4d46 #4d3a68`），12 带伞（`i%7!=0`），暴雨 `rain>0.3` 撑伞；伞网格 21 v/102 idx、双面、材质队列 2000、`_Cull=0`，位置 `YBase+1.78*height+bob-0.10`（`p.umb` 挂 `_root` 不挂 holder，身体 mask 关闭不连带隐藏）；`ApplyPartMask`: 1/2/4 身体、8 伞、15 全开；身体 14 SMR shadowCastingMode=On。日志 `[Pedestrians] peds(count=14, umbrellaCarriers=12, parts=28, sharedMaterials=16, skeletal=14, walkAnims=14, shader=Universal Render Pipeline/Lit, sidewalkX=[-7.4,-6.0]&[6.0,7.5])`。
- 探针 `WinCharacterProbe.Run`（`TimeoutSeconds=600`，输出 `验收/Windows/P6-角色与动画-20261218/`）：**状态机必须用真实时间 `Time.time - _stageStart` 等待**（ride/push/walk 0.55 s、drive 2.2 s、ped_walk 0.9 s、ped_rain 1.3 s，后段每帧 `AimPedestrian(true,8)`），不能用 `EditorApplication.update` tick 数当渲染帧（batchmode 同一渲染帧可多次 update，`SaveShot` 读旧 RT）；15 checks：`shotsExist/assetsAndLedger/riderWithin30kAnd68Joints/riderRigBound/riderPoseSwitchRidePushWalk/riderRideIkError/riderPushIkError/riderWalkFootIk/scooterWheelSteerLeanTelemetry/pedestriansSkeletalWalk/pedestriansLookAndBudget/pedestriansNineModels/umbrellaRuleStorm/scooterShellCurved/pedestriansCastShadows`；实测 `wheelDeltaDeg≈573`、`steer≈7.87`、`riderLean=15.5`、`walkTimeDelta=1.099`、`walkBoneDeltaM=0.8744`、`umbrellaShownCount=12`、`shadowCastersEnabled=14`。P4 回归 `WinClimateFxProbe.Run` 18/18（`.build-logs/p6-p4-probe1.log`，行人数 14/28/16/12，`umbrellaOnOffDiff=2.787`，draw call off513/fx515/all536→增量 23）。
- 构建/门禁：终版 `build.log` `result=Succeeded sizeMB=254.12 time=00:02:07.12 errors=100 warnings=1068`，`error CS` 0 行（新增 CharactersLibrary 后首遍曾瞬态 CS0234，Bee 同进程追加编译恢复）；包体较 P5 +79.28 MB；门禁 `tools/win_iteration_review.py` 现 47/47（当前 2 份 P6 日志；`PED_PARTS=28/PED_MATERIALS=16/FX_DC_DELTA_MAX=70`；`PEDS_RE` 含 skeletal/walkAnims；`check_p6_probe` 3 项；正式记录 `review-2026-12-18T16-28-13-367Z.json`）。旧 P3–P5 包内日志已移到 `.build-logs/win-iter/archive-pre-p6/`，问题清单路径同步；门禁只检当前包日志。
- 边界/遗留：Gobkit 行人 Q 版 3 头身与写实骑手/街景风格割裂（W-ART-10，P2，open）；Push 右手 IK 余量小（0.054 vs 0.06）；探针/包内日志证明规则与数值，最终成品观感需用户看；P5 听感签收仍待用户（W-AUDIO-01）；团结许可 2026-12-21 前不催续期。下一包 P7 三档画质/包体瘦身。
- 坑：详见 `经验沉淀/2026-12-18-P6角色与动画.md`（byteStride 丢失致蒙皮爆炸、update tick 读旧 RT、伞挂 holder 连带隐藏、JSON 裸布尔 True、Tuanjie 重复启动慢导致内部超时、失败中间 review 记录要清理）。

## 2026-12-18 Web 城市模式视觉迭代 R1–R7（实测）

- 目标与流程：以 4 张 GTA6 截图为参考迭代 `web/play/city.html`；固定 7 机位脚本 `node web/checks/visual-loop-capture.cjs <tag>`（输出 `.box-agent-scratch/visual-loop/shots-<tag>/`，7 图 + `result.json`，记录每机位 fps/calls/tris/heap、baselineDusk 与交互回归）；独立评审子 Agent `o_000bXQK9jXT` 只看截图+参考图（绝对路径），评审原文读其 `system/trajectory.jsonl` 末条 assistant；归档 `验收/M0/迭代闭环/视觉迭代-20261218/`（`视觉迭代报告-R1-R7.md`、`shots/` R7 7 图、`refs/` 4 图、`reviews/` R2–R7）。
- 提交：R1 `5d9c5db`（结构）→ R2 `90d866f`（光影）→ R3 `84420dc`（材质）→ R4 `0fcdfc2`（细节）→ R5 `654e5be`（动效/雨夜）→ R6 `2472275`（细节收尾）→ R7 `fa14603`（行人与倒影）；均在本地 main，未 push。
- R7 关键代码：`characters.js` `createCityPedestrians` 保留原 9 GLB 加载 + `info()` 统计 + `holder`（pedsX/暂停冻结接口），视觉改 5 个 InstancedMesh（torso/head/hair/legs/arms，约 6 draw calls），成人比例约 1.68m、头身比约 1:7、摆臂摆腿 + bob；`city_map.js` `buildStreaking` 的 `addStreak(s0,side,latAbs,len,w,color,mul,gray)` 沿切线 `yaw=atan2(p.tx,p.tz)`，亮端 +s、中心前移；重点街段 03 s313 琥珀/302 紫/291 青、05·07 s655 琥珀/645 青/636 绿（lat 5.2，宽≥3.2，mul .74）；signSpots lat 5.8 mul .66；周期底商只 +side lat 6.4 mul .46。
- 关键性能：R7 draw calls 约 658→550–696（R6 约 726），tris 1.785M→约 1.56M，baselineDusk 23.7 fps（本机 AMD 核显漂移大 12–39 fps，只作同机前后对照）。
- R7 评审：无 P0/P1，仅 5 条 P2（倒影条纹/亮核、行人站位偏僵缺接地影、01/03/05 边缘切字、06 塔顶黄块与 05 海报彩格/云吞面同屏重复、04 右树偏黑/青竖招字糊/06 白天略平）→ 记 M1，可收尾。
- R7 回归：capture 7/7 errors=0 交互全 true；`city-smoke` GPU 54/55（唯一失败 `perf: 电影画质 fps 20.2≥24`，R5 同款既有 flake，证据 `验收/M0/迭代闭环/visual-r7-smoke/`）；`iteration-review` 57/58（唯一失败 T-01 经典开始面板 403>374 旧项，0 控制台/网络错）；`play-smoke` GPU 68/69（classic 同款旧项，0 控制台错）；LF `CRLF files: none`。这 3 个失败均与 R7 两个改动文件无关，未隐藏、未改无关文件。
- 坑：Gobkit 行人本身就是 Q 版，缩 GLB 无效；倒影画布 `destination-in/out` 会废 alpha，须纯像素算 alpha；路灯 `glowMesh` 259 个地面光晕会成底部巨型琥珀块；倒影必须沿切线且处于镜头可见侧；`city-smoke`/`iteration-review`/`play-smoke` 共同写结果 JSON，按 GPU 最后跑覆盖 lite。

## 2026-12-19 Web 城市模式视觉迭代 R8（清 R7 评审 P2，实测）

- 提交：`ddb06f3`（代码 + `验收/M0/迭代闭环/视觉迭代-20261218/{视觉迭代报告-R8清P2.md,shots-r8/*,reviews/review-r8.md}` + `visual-r8-smoke/`，本地 main 未 push；前序 R7 `fa14603`）。
- R8 关键代码：`city_map.js` `GROUND_BAYS=16`、底商画布 4096×256、字号 `min(24, floor((bw-44)/len))`；底商 U 改整圈连续 `su=wsign>0?-1:1`、`gu0=groundOff+su*perim/(G.bay*16)`、`gu1=groundOff+su*(perim+el)/(G.bay*16)`；sign/win 材质 `polygonOffset:true,factor:-2,units:-2`，灯箱背板 0.17、橱窗 0.09；blade y=4.85；`streakTex` 5 条窄亮核 + 34 条细断纹，特征倒影 03 s303.5/s308/s312.5、05/07 s648.3/s652.5/s658；`addBox` 内层 `quad(p0,p1,p2,p3,...)` 修复颜色 NaN；树冠 emissive 随 lamp 联动。`characters.js` 行人 4.5m 最小间距避让、4 名 `browse` 浏览者、`rate 3.7–4.65/legAmp .34–.48/armAmp .23–.35/yawJit ±.05`、`ped-contact-shadows` InstancedMesh（canvas 64 径向渐变、opacity .55、y=Y+0.012、depthWrite false）。`city_main.js` `LOOKS.day` sunPos `[74,31,-40]`、sunI 5.65、hemiI .60、exposure 1.02、bounceCool 1.45、fogDensity .00070；sky sunDir 绕 Y 偏转 0.45 rad。
- **关键坑（重要）**：`addBox` 内层 `quad` 形参 `b` 遮蔽外层蓝色通道 `b`，`col.push(r,g,b)` 把顶点数组写进 Float32 颜色属性 → `roofs` 3480 个 NaN，屋顶机房/天线被 GPU 渲染成亮黄（06 塔顶黄块真因）。用 `page.evaluate` 逐网格隐藏 + Raycaster + 颜色属性扫描定位；不要凭画面猜 z-fighting/太阳。`makeBladeTex` 05 竖招切顶靠 y 5.4→4.85 解决；05 报刊亭点阵花屏靠 `polygonOffset` + 拉开背板解决。
- R8 评审：`review-r8.md` 无 P0/P1、可正式收尾，余可选 P2（05/07 倒影条偏直、02 远处接地影淡、05 右缘手机维修被屏幕裁切、行人摆幅略小）；评审称 06 黄斑仍在为旧图/误读，像素复核上半幅高饱和黄像素 = 0。
- R8 回归：`visual-loop-capture r8d` 7/7、errors=0、交互全 true、baselineDusk 54.0 fps（51.1–61.3）、calls 553–699、tris ≈1.56M、heap 46–69 MB；`city-smoke` GPU **55/55**（perf 通过）；`iteration-review` 57/58（仅 classic T-01 403>374 旧项）；`play-smoke` GPU 68/69（同 classic 旧项）；LF `CRLF files: none`。测试覆盖的旧证据已 `git checkout --` 还原。本机 capture 并行任务下曾漂到 29.7 fps，未用作归档。
- 经验：`经验沉淀/2026-12-19-视觉迭代R8清P2.md`。

## 2026-12-19 Web 城市模式视觉迭代 R9（收 R8 可选 P2，实测）

- 提交：`7fa3005`（代码 + `验收/M0/迭代闭环/视觉迭代-20261218/{视觉迭代报告-R9收可选P2.md,shots-r9/*,reviews/review-r9.md}` + `visual-r9-smoke/`，本地 main 未 push；前序 R8 `ddb06f3`）。
- R9 关键代码：`city_map.js` `hEnv` .10–.90，alpha `0.46*(0.86+0.14*sin)*(0.72+0.32*exp(-((u-.5)/.11)^2))`；`addStreak(...,gray,tilt)` 第 9 参 tilt；特征倒影宽 2.05–2.35、长 8.4–12.0、lat 5.5/6.1/6.3/7.0/7.45、mul .66–.90、tilt ±.045–.06；`signSpots` w 2.1；底商池第 5 位 `手机维修`→`贴膜`（2 字 24px，中心 `bw/2-17`，普通店名 `bw/2-5`）；blade y 4.65。`characters.js` 接地影渐变 .88/.58、opacity .8、尺寸 .88×.56；legAmp .42–.58、armAmp .30–.45、bob .03、wx .07。
- R9 评审：`review-r9.md` 无 P0/P1、可正式收尾；4 条可选 P2 均改善，06 塔顶黄块确认消除；余 P2 可忽略（05 绿条略长、02/04 暗底影极淡、05 竖招外框贴边不切字、远景人物略僵）。
- R9 回归：`visual-loop-capture r9e` 7/7、errors=0、交互全 true、baselineDusk 54.2 fps（51.6–60.9）、calls 553–699、tris ≈1.56M、heap 36–64 MB；`city-smoke` GPU 55/55；`iteration-review` 57/58（仅 classic T-01 403>374 旧项）；`play-smoke` GPU 68/69（同 classic 旧项）；LF `CRLF files: none`。测试覆盖旧证据已还原。
- 教训：05 是拍照环绕旋转中帧，相机方位角随抓拍时刻变；贴画缘的部件必须留 ≥0.3m 余量。05 右缘开间中心已近屏幕右边，居中文字屏宽 >46px 即切，2 字店名必须 24px + 开间内左移。
- 经验：`经验沉淀/2026-12-19-视觉迭代R9收可选P2.md`。

## 2026-12-19 Web 城市模式视觉迭代 R10（最终打磨收尾，冻结基线）

- 提交：`b6b2018`（代码 + `视觉迭代报告-R10打磨收尾.md` + `shots-r10/*` + `reviews/review-r10.md` + `visual-r10-smoke/`，本地 main 未 push；前序 R9 `7fa3005`）。
- R10 改动：`city_map.js` 柠檬茶倒影 `len 8.4→6.4 / w 1.95 / lat 7.2 / mul .60`，blade y `4.65→4.42`；`characters.js` 接地影渐变中心 .94、opacity .95、尺寸 1.04×0.66；步行者躯干 Euler（YXZ）前倾 0.065、扭转 `0.07*sw`、侧倾 `0.045*sw`，头部反向 `-0.035` 稳头。
- R10 评审：`review-r10.md` **P0/P1 均无，上轮 4 条 P2 均改善到位，确认无新问题；最终判断「通过，迭代闭环」，建议冻结当前版本作为本轮基线**；余 P2 可不改：02/04 接地影仍偏淡、05 绿倒影饱和度略高、06 白天仍偏阴天平光。
- R10 回归：`visual-loop-capture r10a` 7/7、errors=0、交互全 true、baselineDusk 55.8 fps（48.3–64.6）、calls 553–699、tris ≈1.56M、heap 40–63 MB；`city-smoke` GPU 55/55；`iteration-review` 57/58（仅 classic T-01 旧项）；`play-smoke` GPU 68/69（同 classic 旧项）；LF `CRLF files: none`。旧证据已还原。
- 状态：R1–R10 视觉迭代闭环，当前版本冻结为基线；后续若再改视觉需新开轮次并重截 7 机位对照。经验：`经验沉淀/2026-12-19-视觉迭代R10打磨收尾.md`。

## Windows 端 P7 三档画质与性能（2026-12-19 实测）

- 配置/资产：`game/Assets/Resources/Quality/quality_tiers.json`（三档：cinema/balanced/smooth；defaultTier=auto；benchmarkSeconds=3.0；autoDowngrade belowTargetRatio=.8/sustainSeconds=8/minIntervalSeconds=15；电影 60/1.0/2x/2 级联 2048 软/50m/全后期；均衡 45/0.85/1x/1 级联 1024 无软/35m；流畅 30/0.7/1x/阴影关/512/HDR true/后处理覆盖）；三份 URP 资产 `URP_Cinema`（复制 UniversalRP_Cinema 引用 UniversalRenderer_Cinema + WinSSAO/WinPlanarReflection）、`URP_Balanced`（同 Cinema 渲染器，MSAA1/0.85/35/1 级联/1024/无软）、`URP_Smooth`（基础 UniversalRenderPipeline 渲染器无特性、阴影关、shadowDistance 0、HDR=true/ColorGradingMode=1），均带 32 位 hex meta。`URP_Balanced` 目前仍带 WinSSAO/WinPlanarReflection 特性（均衡档 SSAO 未关，与 11.6 中档口径偏差，见 W-PERF-04）。
- `GraphicsQualityDirector.cs`：`RuntimeInitializeOnLoadMethod(AfterSceneLoad)` 自动安装；`-quality=cinema|balanced|smooth|auto`、`-quality-off`、`-qualitytest-fps=N`；无 `-quality` 编辑器探针自动跳过；无 `-quality` 且显式 `-wet-road` 跳过保留 W2/P6 旧口径；自动档 3s 基准选档（≥60 cinema/≥45 balanced/else smooth）；低于目标 80% 持续 8s 自动降一档 + HUD `LastNotice` 8s 提示，间隔 15s；套用 `QualitySettings.renderPipeline`、vSyncCount=0、targetFrameRate、shadowDistance、阴影/级联/贴图分辨率、lodBias、anisotropicFiltering、antiAliasing=0；流畅档持久 Volume `M0_QualityPostOverride`（priority 100）压 Bloom intensity=0/threshold=1、Vignette=0、FilmGrain=0、ChromaticAberration=0、MotionBlur=0、DoF Off；SSR 门控 `graphicsMemorySize>=2048 && GPU 名不含 uhd/iris/hd graphics/vega/radeon(tm) graphics/radeon graphics/intel/apple/adreno/mali/llvmpipe/swiftshader`；本机 `AMD Radeon(TM) Graphics` vram 16014MB 命中 integrated → capable=false，电影档 SSR off；测试接口 `SsrCapabilityOverrideForTest/BeginAutoBenchmarkForTest/BeginAutoModeForTest/RestorePinnedAfterTest`。日志 `[Quality] apply tier=… mode=…`、`[Quality] first-frame realtime=…s tier=…`、`[Quality] auto-downgrade …`。`M0Hud.cs` 画质行 `画质  电影 (固定 · 目标 60 fps)` + 降档提示行。
- 探针 `WinQualityProbe.Run`（输出 `验收/Windows/P7-画质与性能-20261218/win-quality-probe.json`，最新 `.build-logs/p7-quality-probe5.log`）：**pass=true 9/9**；三档实测 pipeline/scale/msaa/target/cascade/shadowRes/soft/hdr/postOverride/featureCount 全对齐（电影/均衡 2 特性含 WinSSAO+WinPlanarReflection，流畅 0 特性）；`meanLuma` 电影 0.1385/均衡 0.1432/流畅 0.2004；`cinemaVsSmoothPixelDiffMean=0.06948`；SSR 强制开图 `04-SSR-强制开启-电影.png`；自动基准 cap55 实测 50.96fps→balanced；自动降档 20fps 两级 cinema→balanced→smooth、`downgradeCount=2`；切档内存 +17MB 无泄漏；`budgetFacts` pointLightsEnabled=0/allLights=3/agentsTotal=28(AI 14+行人 14)/textureMemoryMB=108/totalReservedMB=615.9/buildSizeMB=254.28；RT 1600x900。
- 包内取证脚本 `tools/win_p7_evidence.py`：`--coldstart --runs 5` 输出 `coldstart.json`（三档各 5 轮墙钟中位 电影 7.069s>5s、均衡 6.797s≤8s、流畅 6.702s≤12s；引擎 realtime 约 4.9–6.5s，差 ~1.7–2.1s 为进程启动/splash；`ok` 为证据齐全、预算放 `withinLimit`）；`--soak-all --seconds 600` 用 `-m0-event-autorestart-loop`（`M0LoopAutoDriver` 新增循环重开参数；原 `-m0-event-autorestart` 只重开一次，会 8min 停在 S5 低负载）；三档 10min 循环 soak 结果（`soak-*.json`，roundsCompleted 电影 9/均衡 9/流畅 8）：稳态 fps 59.9/44.9/30.0；dc 中位 434/264/157（预算 600/300/150）；tri 中位 1,545,706/1,058,595/433,536（预算 2.5M/800k/300k）；WS 增长 +17.6/+26.3/+18.8 MB、峰值 645.9/614.1/583.7 MB；0 异常/0 降档/0 崩溃；HUD 截图 `tier-<tier>-01-开局-HUD.png` + `tier-<tier>-02-结算.png`。**注意：soak 日志 `[M1-PERF]` 每 3s 一条；本机核显数据为指示性，不作 11.6 真机验收。**
- 构建/门禁：终版 `.build-logs/win-iter/build.log` `result=Succeeded sizeMB=254.28 time=00:00:26.7025949 errors=50 warnings=81`、`error CS` 0 行；门禁 `tools/win_iteration_review.py` 现 **54 项**（P7 PROBES 1 + `check_p7_probe` 4 + `check_p7_evidence` 2；正式 `review-2026-12-18T18-11-22-147Z.json`、`review-latest.json`/`iterations.jsonl` 同步）。P7 预算偏差只记录 metrics（`withinBudget/withinLimit`）且记 open，不篡改阈值。问题清单 32→38：W-PERF-01 更新，新增 W-PERF-03/04、W-ART-11、W-QA-13/14、W-PLAY-06。
- 坑与边界：新增运行期脚本后 Tuanjie 首遍构建可能漏脚本出瞬态 `error CS`（旧 DLL 仍有类致假成功）→ 重打并 grep error CS 0 行；`ApplyTier` 必须先 `LoadCatalogIfNeeded`；探针档位顺序用显式 `TierOrder={Cinema,Balanced,Smooth}`/`TierId` 字符串，勿按枚举数值索引数组；核显 16GB 是共享显存，SSR 门控必须看型号；流畅档关阴影/SSAO/暗角后自然偏亮偏平且无贴花假阴影（W-ART-11 待用户目检）；均衡档 SSAO 未关（W-PERF-04）；无游戏内画质设置 UI（W-PLAY-06）；`-m0-event-autorestart` 只两轮，10min soak 必须 `-m0-event-autorestart-loop` 并校验 roundsCompleted≥6；改包后冷启/soak 必须重跑。团结许可 2026-12-21 前不催（静默续期任务）。

## Windows 端 P7.1 设计收口（2026-12-19 实测）

- **设计团队审查**：6 角色闭门看图（只看落盘图与美术基准）P7 加权 6.6/10 有条件通过，P0=0，P1 三项：D-P7-01 流畅档过曝发灰且缺贴花假阴影、D-P7-02 SSR 强制开呈镜面、D-P7-03 Q 版行人与写实街景撕裂；P2 四项：结算面板层级/暴雨雨丝/HUD 等宽小字/流畅档湿光。报告 `验收/Windows/迭代闭环/设计团队审查报告-P7视觉与体验基线-20261219.md`。结论：先落 P7.1 再进 P8；P8 城市首屏需窄非机动车道 1.5–2m+矮护栏+连续店招、7.8km 路线节奏地标（2 地铁口/天桥/水系/城中村口）、不得大面空盒建筑填充、HUD 显示路名/剩余里程。
- **P7.1 实现**：`GraphicsQualityDirector.cs` PostOverride 的 VolumeProfile 运行时增 `ColorAdjustments`（postExposure=-0.10、contrast=10、saturation=-2、colorFilter=(1,0.985,0.965)）；同文件新增 `QualityBlobShadowRig`（只流畅档可见，1.5s 重扫目标，RiderController 0.85×2.05 / AICruiser 1.9×4.25 / M0_Pedestrians_Root 下 Ped_* 0.62×0.62，y=0.035，共享运行时 mesh+材质，日志 `[Quality] M0_QualityBlobShadows active targets=25`）；`Resources/Quality/BlobShadow.shader`（`SZDQ/BlobShadow`，URP 透明 Blend SrcAlpha OneMinusSrcAlpha、Cull Off、径向渐隐，renderQueue 3040）。`WetRoadLook.cs` `_ReflStrength=0.22`、`_PuddleScale=1.0`。
- **复测证据**：离线编译 `compile-check.ps1` 15 程序集（Runtime 44 / Editor 40 源文件）；`WinQualityProbe.Run` → `.build-logs/p7-quality-probe8-p71.log`，覆写 `验收/Windows/P7-画质与性能-20261218/win-quality-probe.json` + 4 张探针图：pass=true 9/9，meanLuma 电影 0.1390/均衡 0.1439/流畅 0.1668，`cinemaVsSmoothPixelDiffMean=0.04191`。首版曝光 -0.42/对比 16 使流畅档过暗（0.130），回调 -0.10/10 后落入目标带。
- **问题清单**：38→40 行；W-ART-11 更新为「部分收口·待用户目检」；新增 W-ART-12（SSR 强度，已修复并复测）、W-ART-13（结算面板，open·P9）；W-ART-10 延列 P9 前置决策（P8 城市模式不生成 Q 版行人）。P7.1 未重跑 54 项门禁，将与 P8 门禁扩展一并重跑。坑：流畅档调色别用大负曝光；假阴影 Rig 要 LateUpdate 跟随动态目标并缓存 target 列表，避免每帧 GetComponent。

## Windows 端 P5.1 音频听感返工（2026-12-19 实测）

- **触发与结论**：用户反馈「音效太吵」→ 调研真实电助力车声学/PC 游戏混音基准后返工。旧版 S1–S5 −17.7…−17.3 LUFS / 峰值 −5.6…−5.0 dBFS、电机 25 km/h −17.0/−3.9、thunder_1/2 源削波 +1.3/+1.1 dBFS；新版 S1–S5 −25.9…−24.9 LUFS / 峰值 −13.6…−11.8（约降 8 dB），电机 −25.7/−13.0，48 项输出 0 削波、max peak −2.10 dBFS，极端叠加 −24.0/−5.6；需求 10.5 口径由 −16 改 −24 LUFS ±2（PC 基准）。
- **脚本/命令**：`tools/audio/master_win_audio.py`（源 `web/play/audio/*.ogg` → `game/Assets/Resources/Audio/Play/*.ogg`，按 bed/amb/music/event/thunder/vehicle/horn/ui/photo/motor 分类，闭环渲染且**峰值上限优先于 LUFS**；`--verify` 复核 48 项）；`tools/export_win_audio.py` 转码后自动母带；`tools/audio/audit_comfort_mix.py`（S1–S5/电机/极端叠加 ffmpeg ebur128 审计）。
- **运行时**：`AudioMasterGuard.cs`（`[DefaultExecutionOrder(-46)]`，`EnsureAttached()` 挂 `FindObjectOfType<AudioListener>()` 即 ChaseCamera；`OnAudioFilterRead` 立体声联动前馈压缩 Threshold −6 dBFS/Ratio 2.5/Attack 8 ms/Release 220 ms/Ceiling −1 dBFS）；`AudioDirector` 雷声 `ThunderTickGain=0.42`、`ThunderStrikeGain=0.45`、`ThunderStrikeMinInterval=2.5f`，原五总线权重/MasterLevel 0.85 未改；日志 `[Audio] masterGuard(...)`、`masterGuardProcessing(frames=..., peakReductionDb=...)`、首次削减 >0.05 dB 打 `masterGuardActive(...)`。
- **电机声**：第 3 轮重调 `音频/电机声/motor_params.json` + `MotorSound.cs` + `motor_synth.py`（MasterGain 0.52→0.32，压 6/12/18 次高频谐波，胎噪/风噪/底噪低通，种子 20261213 不变）；`verify_motor_parity.py` 58/58；sweep r=0.999994 / ride r=0.999993、ride peak −12.8 / RMS −25.5 dBFS；频谱 PNG 用 ffmpeg `showspectrumpic` 重生成（`analyze_motor.py` 无 Pillow，`analysis.json.spectrogram_png=null` 属正常）。
- **证据**：`音频/M1五层/P5.1听感返工/{master_report.json,master_report.csv,mix_report.json}`；`验收/Windows/P5-五层音频-20261218/win-audio-probe.json`（pass=true 22/22，新增 `masterGuard`，frames=1233920、peakReductionDb=0.462、thunderGains=0.42/0.45、minInterval=2.5）；新包 `.build-logs/win-p51/build/`（`build3.log` result=Succeeded sizeMB=254.32 error CS 0）；包内 `.build-logs/win-p51/run-p51-{spring,storm}.log`（春晴 74 s 0 雷 0 strike、暴雨 88 s thunder=3/strike=14、均 masterGuard attached+processing、48 项安装、五段、正常结算）；门禁 `tools/win_iteration_review.py` **59/59**（新增 P5.1 包内实跑项）。**正常包内 masterGuard peakReductionDb=0.00 说明基线余量充足，保护器未主动压缩；探针 0.462 证明其会动作。**
- **坑/边界**：①Vorbis 编码会让瞬态峰值回弹约 0.7 dB，母带必须闭环重测且峰值优先；②`ui_click`/`ui_back`/`photo_shutter` 是短音，不能按 LUFS 设目标；③新脚本首遍构建可能瞬态 `error CS`（W-QA-13），必须重建并 grep 0 行；④`-m0-event-autoquit` 结算后不会自动退出，包内取证手动定时 kill（春晴 74 s/暴雨 88 s）；⑤Web 端 `web/play/audio` 是并行脏文件，未同步母带/保护，记 W-AUDIO-04；⑥主观听感待用户签收（W-AUDIO-01），W-AUDIO-03 仍待确认是否拉长雷击间隔/result 静音。

## Windows 端 P8 真实地图街区（2026-12-19 实测）

- **数据**：`game/Assets/Resources/City/city_route.json` 与 `web/play/data/city-route.json` SHA-256 完全相同（`7B2B943F…566C`，165,589 B）；车公庙地铁站-B口 → 白石洲地铁站-B口，`route.points` 是扁平数组 114 个数 = 57 点 / 10 段，折线重算 7,773.7 m；368 建筑/547 道路/76 绿地/17 水系/8 boxes；来源 OSM ODbL 1.0 + OSRM demo BSD-2；生成时间 2026-12-17T17:26:09Z。
- **城市模式常量/接口**（`Runtime/City/CityModeDirector.cs`）：`-city`/`SZDQ_CITY_PROBE=1` 自举；`-cityauto`/`SZDQ_CITY_AUTO=1`；`-citytest-timescale=N`（0.1–16）；`-cityshot-dir=<dir>`/`SZDQ_CITY_SHOTS`；`StartS=40`、`BikeLaneCenterLateral=5.05`、`BikeLaneWidthMeters=2.0`、`CorridorHalfWidthMeters=8.9`、`GuardrailLateral=4.02`。运行时生成 19 个合并网格（3 建筑立面网格；368 楼/547 路/76 绿/17 水系/554 树/259 灯/17 牌/9 地标/7 候车亭/1,292 护栏段），隐藏 32 个旧 M0 根节点，跳过 SectionDirector/EventBridge/Pedestrians，关旧 WetRoad；`ApplyAtmosphere` farClip≥850、fog exp2 0.0021；不自动退出。日志 `[City] loaded/world generated/prog/FINISH/screenshot requested`；`prog` 每 3 s 含 `dc=... tri=...`（读 M1PerfStats.Latest）。
- **路线自交坑**：路线在 s≈790 与 s≈1080 掉头环线两段平面仅 4.6 m，`CityRouteData.Query(x,z)` 无 hint 时全局最近段会在 800↔1077 跳导致自动巡航卡死；`Query(x,z,hintS=-1)` 加连续性代价（ds<-25 加 100+(-ds-25)*4；ds>140 加 (ds-140)*3），`Update()` 与 `WinCityProbe.CaptureRideFacts()` 传上一帧 `RouteS`。包内/探针均 0 出界骑通 7.77 km（非机动车道保持 97.3%/97.5%）。
- **探针坑**：`EditorApplication.update` 每帧调用多次，不能按调用次数计帧（旧 `samples=242438`）；改 `Time.frameCount` 去重 + `Time.realtimeSinceStartup` 3 s 墙钟窗口；编辑器 batchmode 下 `M1PerfStats.Latest` 的 dc/tri=0，探针只验几何代理（`MeshFilter`+`SkinnedMeshRenderer` 活动对象，77 renderer/149,780 tris），真实 dc/tri 用包内 `[M1-PERF]` 复核。朝向比较用 `Mathf.DeltaAngle` 防 360° 回绕。探针 02/03 传送后只等 30 次 update，追尾相机未就位（W-QA-15，P8.1 修）。
- **构建/实跑**：`Tuanjie.exe -batchmode -projectPath E:\深圳电鸡模拟器\game -executeMethod BuildScript.BuildWindowsW3 -logFile ...`（`SZDQ_WIN_BUILD_DIR` 指输出，构建完编辑器不退出，看日志 `[BUILD] Windows-W3 结束：result=Succeeded` 后 kill）；`.build-logs/win-p8/build.log` 254.32 MB / 21.46 s / error CS 0；包内 `ShenzhenEbikeSim.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -city -cityauto -citytest-timescale=6 -cityshot-dir=<绝对目录> -logFile ...` 约 190 s 到 FINISH，检测日志后等 3–4 s 再 kill（截图需落盘）。世界生成后 66 有效 `[M1-PERF]`：fps 中位 30.0（min 25.4）、dc 中位 57（49–72）、tri 中位 151,132（136,508–151,372）；本机 AMD Radeon(TM) Graphics 核显。
- **门禁**：`tools/win_iteration_review.py` 63/63（PROBES 增 P8；`check_p8_evidence` 独立重算路线+源数据/探针、P8 构建+包内实跑、包内真实 `[M1-PERF]` 预算）；记录 `review-2026-12-19T04-49-13-550Z.json`、`review-latest.json`、`iterations.jsonl`。
- **设计评审**：独立设计团队 3.9/10 **不通过**（P1：街道黑块 W-ART-14、空盒无店招 W-ART-15、欧式天空盒+纯青色地铁口+缺地标 W-ART-16、城市光影掉档 W-ART-17；P2：探针 02/03 相机 W-QA-15、空街/临时 HUD+CLI W-PLAY-07、首帧基准误选流畅 W-PERF-05）。技术功能通过、视觉不通过；下一包 P8.1 视觉返工，包内四图在 `验收/Windows/P8-真实地图街区-20261219/包内实跑/`。不得拿当前城市截图作写实宣传。字体 README 已更新 1,575 cmap 字形 / 356,600 B。

## Windows 端 P8.1 城市视觉返工（2026-12-19 实测）

- **成果**：P8 设计 3.9/10 四项 P1 清零 → 复审 **6.1/10 有条件通过**。`CityModeDirector.cs`：人行道 16.5 m 接架底商 + `curb` + 空隙 1 层小商铺（`lowKiosk`）；沿街 **1,271 段街墙 / 3,286 底商开间**（`AddStreetBlock` 橱窗图集+雨棚+檐口+霓虹竖牌+女儿墙，末 950 m 白石洲城中村变体）；8 选 1 空隙与 6% 随机空隙改低层小商铺；跳过 8 栋边距<16.5 m 的侵入 OSM 楼（日志 `skipped intrusive OSM buildings near corridor: 8`，统计仍 368）；树冠 `AddFoliageBlob` 两团 8 段×4 环叶球；终点 25×30 m 铺装广场+4 块横向村口收口街墙；地标 12（+起点地铁口 s=74 / 车公庙天桥 s=620 / 白石洲村口牌坊 s=Total−430）；世界 25 mesh/3 建筑网格。
- **视觉关键坑**：①线性空间 `Color(0.115,0.12,0.13)` 渲成纯黑路面，全线色板提到 0.25–0.55 才像沥青/红棕车道；②`WinSky_Dusk.mat` 用的是 `sunset_jhbcentral_1k.hdr`（带欧式穹顶），城市模式改运行时复制 `WinSky_Day`（kloofendal puresky 纯天空）为 `CitySky_GoldenDusk`（Tint 0.94/0.72/0.60，Exposure 0.82，Rotation 200）；③城市模式不再把 ambient 设成 Flat，保留 skybox 环境光 + 暖补光 0.55；④`TextMesh` 字体材质无深度遮挡，正反两面文字会叠影，地铁口只保留朝向来车方向单面 `Text`（local z=−3.94 不旋转），去掉 TextBack 与两侧大块玻璃。
- **探针**：`ChaseCamera.SnapToTarget()` + `WinCityProbe` 传送即 Snap（wait 8/28 帧+墙钟 0.35/0.45 s）；shot_end=Total−475 m 正对牌坊；quick 模式 `SZDQ_CITY_QUICK_SHOTS=1` 走 `shot_finish_preview` 拍 04 再退出；默认输出目录 `验收/Windows/P8.1-城市视觉返工-20261219`。正式探针 274 s、pass=true 12/12、finalS=7770.9 wall=192.2s off=0/11355 bikeLane=97.2%、4 图 luma 0.2324/0.2156/0.2358/0.2319。
- **构建/包内**：`.build-logs/win-p81/build.log` Succeeded 254.62 MB / 39.42 s / error CS 0；`run-city2.log` 203 s：`hitch frameMs=4124 skipped` → `benchmark fps=59.2 frames=178 picked=balanced` → `apply balanced target45`；FINISH s=7771.4 wall=189.5s off=0/8555 bikeLane=97.5%；65 有效 `[M1-PERF]` fps 中位 45（min 43.8）/dc 中位 131（125–172）/tri 中位 766,443（764,523–1,013,839）。`-cityshot-dir=` **必须等号形式**，拆成两个命令行参数不会请求截图且无报错。
- **门禁/文档**：`tools/win_iteration_review.py` 67/67（P8.1 PROBES 1 + `check_p81_evidence` 3），记录 `review-2026-12-19T05-53-53-280Z.json`；设计复审报告 `设计团队审查报告-P8.1城市视觉返工-20261219.md`、专家团第 9 轮、规划 `Windows端P8.1-城市视觉返工.md`、经验 `2026-12-19-P8.1城市视觉返工.md`；问题清单 52 行（W-ART-14..17/W-QA-15/W-PERF-05 已修复并复测，W-ART-18 新 P2，W-PLAY-07 转 P9）。
- **未决**：W-ART-18（橱窗像素/拟字/树冠低模/远景橙色剪影/04 广场空）P2、W-PLAY-07（无街景生命/临时 HUD/仅 CLI）P2 转 P9；P5.1 听感、P7/P8.1 人工目检待用户；Web 端 W-AUDIO-04 未同步。

## Windows 端 P8.1b 城市店招与橱窗图集（2026-12-19 实测）

- **成果**：W-ART-18 第一刀——新增 `game/Tools/City/generate_city_shopfronts.py` 与 `game/Assets/Scripts/Runtime/City/CityShopfrontEnhancer.cs`；`Resources/City/city_shopfronts_16.png` 4096×512（16 列 × 256×512，得意黑 OFL），16 个与 Web 基线一致的店名（糖水铺/牛肉丸/猪脚饭/便利店/贴膜/电鸡快修/快递驿站/石磨肠粉/柠檬茶/云吞面/烧烤档/鲜果捞/剪艺理发/街坊药房/巷口早餐/阿嬷奶茶）各配副标 + 三窗格橱窗（吊灯/菜单牌/蒸笼汤锅/货架商品/海报墙/工作台/营业中牌）。运行时把 `City_Mesh_shopfront` 的 3,286 个旧 4 列 UV 重映射到新 16 列并克隆 `City_Shopfront_16` 材质（`_BaseMap`/`_EmissionMap`/`_EmissionColor=(0.72,0.64,0.50)`/`_Smoothness=0.36`），`BayOrder` 打散开间。
- **镜像坑**：`City_Mesh_shopfront` 两侧街墙四边面绕序相反，同图集一侧会反字。本项目 `cross(up, normal)` 指向屏幕左：原样映射（run1）左正右反；`Dot(tangent,cross)<0` 翻转（run2）把左翻反右仍反；改 `>0`（run3）两侧全部正读。日志 `[CitySigns] ... quads=3286 mirrored=1602 bays=16 atlas=4096x512`（计数随场景随机 1602–1684，含少数非底商四边形）。判别符号必须包内截图对照。
- **验证**：`compile-check` 15 程序集过；`.build-logs/win-r11/build3.log` Succeeded 274.08 MB / 59.68 s / error CS 0，图集导入 8.0 MB（2.9%）；包内 1600×900 均衡档 0 Exception，图 `验收/Windows/P8.1b-城市店招与橱窗图集-20261219/包内实跑/`（01 luma 0.4621、02 luma 0.4509）；对照图在 `对照/`。Tuanjie 首启重导他线模型约 230 s，超时勿杀，重启后 59 s 完成；成功日志后进程仍驻留需 kill。
- **未决/弱项**：~~仅重拍 01/02，03/04 未复验~~ → **已补**（同一 `win-r11/build3` 完整路线 125 s，四机位归档 `包内实跑/03-沿途-白石洲方向.png`、`04-到达-白石洲.png`）；树冠低模球、立面 256px 贴图、铺装已由 P8.1c 城市高模增强接手；远景 OSM 橙色剪影、04 广场空、W-PLAY-07 街景生命仍留 P9；仍是程序化原型观感，不对标 GTA6、不作写实宣传素材。

## Windows 端 P8.1c 城市高模增强（2026-12-19 实测）

- **成果**：独立运行时模块 `game/Assets/Scripts/Runtime/City/CityHighDetailEnhancer.cs` + 离线生成器 `game/Tools/City/generate_city_hd_textures.py`（不改 `CityModeDirector.cs`、不碰并行电鸡/P9 文件），`-city` 模式自动启用、资源缺失安静退化。10 张 HD 贴图（4.65 MB）放 `game/Assets/Resources/City/`：3 类立面 1024² albedo+emission（8×6 窗格 12m 模块）、人行道 512×1024 石砖、地面 512²、叶片 128² RGBA（4 色带 + alpha 叶形）、树皮 128×256。运行时替换立面/人行道/地面材质 `textures=5`，基色改白、emission 颜色按类型设。
- **高模树**：隐藏原 `City_Mesh_foliage`/`City_Mesh_trunk`（不删除），按 Director 原算法重建 `City_HD_Trunks` + `City_HD_Foliage`：`trees=554`、每棵 5 环 8 边树干 + 5 主枝 + 4 次枝 + 232 片叶（5 团 88/38/38/34/34）；`leaves=128528`、`tris=403312`（叶 257,056 / 树皮 146,256）；叶片材质 URP Lit `_ALPHATEST_ON` + `_Cutoff=0.45` + `_Cull=0`；叶片 PNG 必须是 RGBA（`save_png` 支持 4 通道），RGB 轮廓外保持满色防 mip 黑边。
- **立面浮雕**：复刻街墙块表（`wallSeed=20261219`、village/specialGap/lowKiosk/bendClash + 4 块终点收口；`blocks=1037`），相机 92m 内流式生成 `City_HD_FacadeRelief_{Trim,Frame,AC}` 三张合并网格（底层立柱/腰线/塔楼竖翅、窗台/窗套/竖梃/阳台、空调外机），相机移动 >3m 且间隔 0.2s 重建；实跑每帧 0–49 栋、浮雕 0–83k tri。材质源：trim 克隆 `City_Mesh_curb`、frame/metal、AC 克隆 curb。
- **验证**：`compile-check` 15/15；`.build-logs/win-p81c/build.log` Succeeded 288.94 MB / 11.98 s，`error CS` 0、Exception 0；包内 1600×900 均衡档 `-city -cityauto -citytest-timescale=10` 125 s 落 4 图，`[CityHD] ... textures=5 trees=554 ... blocks=1037`、`[CitySigns] mirrored=1602` 正常；`[City] prog` 40 采样 fps 均值 40.6（max 44.7），tri 均值 187.8 万 / 峰 217.5 万（R11 基线 ~766k/45fps，同档同机核显；电影档/低端机未测）。归档 `验收/Windows/P8.1c-城市高模增强-20261219/`（4 图 + 4 局部 + 3 前后对比 + run.log + JSON）。
- **坑**：①Python 2D mask 乘 `[...,None]` 会广播成 (1024,1024,1024,3) OOM，先 2D 再升维；②C# `Update()` 成功时需同步 `_done=true`，否则永不调 `UpdateRelief(false)`；③立面窗格坐标从 fL 起算要 `-hw`，塔楼竖翅同理；④并行会话频繁占 Tuanjie 锁，`another Tuanjie instance` 是对方在构建，等其 `[BUILD] ... 结束` 再抢；勿杀正在跑的进程；⑤`_AlphaClip`/`_ALPHATEST_ON`/`RenderType=TransparentCutout`/queue 2450 缺一 alpha 裁切不生效。
- **诚实边界**：程序化原型升级，树叶仍几何卡片 + alpha，远景仍贴图平面；04 广场仍空、远景橙色剪影/行人造型/光照 GI 未动；不宣称对标 GTA6。
- **R12 收尾（2026-12-19 夜）**：`BuildTrees` 改按 s 每 120m 分块（65 块，命名 `City_HD_Trunks_000…` / `City_HD_Foliage_000…`）+ 广场 6 棵高模树：`trees=554 plazaTrees=6 chunks=65 leaves=129920 tris=407680`；`BuildPlazaDressing` 补 17 件软装（3 花池+绿篱/2 长椅/2 垃圾桶/8 矮桩/2 广场灯，网格 `City_HD_Plaza*`，克隆原场景材质），避开地铁口 +R 10.6..16.6 / t 4..12 与收口街墙 t=17.5。
- **R12 验证**：隔离 worktree 构建 `.build-logs/win-p81c2i` Succeeded 279.75 MB / `error CS` 0；包内完整路线 113.5 s 4 图 0 Exception，valid 44 采样 fps 均值 42.08（max 45）vs 前 42.63 持平，tri 均值 834,774 vs 1,974,475（−57.7%）、峰 1,039,545 vs 2,175,089（−52.2%）、dc 502；balanced/cinema/smooth 八机位巡览各 8 图 0 错；证据 `验收/Windows/P8.1c-城市高模增强-20261219/收尾-分块与广场/`；W-ART-18 改「已修复·待复评」。并行文档有未提交改动时：用 `git show HEAD:<file>` 生成干净副本加自己的 hunk，再临时 `GIT_INDEX_FILE` + `hash-object`/`update-index` 提交，别把并行段带进来。

## 主角电鸡模型（2026-12-19，hero-v3-20261219）

- 生成器 `game/Tools/Ebike/generate_ebike_detail_v2.py` 已升级 V3：`_super_xy`/`loft_z_super`/`loft_y_super` 超椭圆放样（power 3.8–5.0）做真实新国标方正板件；盾形前围、横向圆角矩形嵌入式大灯、方形座桶大侧板、扁踏板 + 防滑筋、黑色电池仓立板、黑色大包覆后挡泥、横向圆角矩形红色尾灯；14 部件 14,868 顶点 / 19,306 三角面。
- 装配链：`EbikeDetailPipeline.Build` → `EbikeHeroProbe.Run`；实际 prefab 19 renderers / 41,784 三角面 / 12 材质；实拍 8 图 + `ebike-hero-probe.json` 在 `验收/M0/电鸡模型精度升级-20261219/`。
- 尾灯 pipeline 自发光已校色为 `(0.86,0.018,0.012)×1.35`（URP ACES 下旧值偏橙）；探针版本标签 `hero-v3-20261219`。
- 台账已同步 34 条（14 OBJ / prefab / 12 EBDetail 材质 / 5 M0Art 漆面 / 7 张 Hero 贴图），`verify_asset_ledger.py` 本任务 0 错；剩 3 条 `aud_motor_*` 哈希不符是并行音频会话的改动，别替它们改。
- 教训：椭圆/椭球做电鸡必卡通；真实新国标是「板件 + 圆角」；大灯嵌进前围而不是挂头罩；后挡泥用黑色大弧壳；并行会话下跑 Tuanjie 一定查进程、用 `Start-Process -Wait`、并核对日志是否 `another Tuanjie instance` 或 `error CS`。

## Windows 端 P9 界面与交互补齐（2026-12-19 实测）

- **字体/资源**：`game/Assets/Resources/Fonts/SmileySans-Oblique.ttf`（2,629,764 B）用于中文/标题（简体可单独用），`Barlow-SemiBold.ttf`（108,348 B）用于数字/英文；两份 OFL 文本 + README；`RuntimeFont.Get()` NotoSansSC 兜底，`GetDisplay()/GetDigits()` 供 CityHud。繁体版口径：整包换思源黑体 Heavy（未做）。
- **HUD 布局（1080p 基准 s=Clamp(Min(w/1280,h/720),0.72,1.85)）**：`RouteRect(18s,18s,348s,104s)`、`ClockRect(w/2-132s,18s,264s,38s)`、`ChipsRect(w-18s-430s,18s,430s,42s)`（四 chips 宽 92/92/100/128+gap6：钱包/心态/店铺/镜头）、`ClusterRect(18s,h-18s-156s,336s,156s)`、`KeysRect(w-18s-266s,h-18s-76s,266s,76s)`、`CalloutRect(w/2-175s,h-242s,350s,42s)`。玻璃透明度：路线卡 0.98（防透出 3D 站牌），其余 `GlassFill` 0.92，时钟与 chips 0.86；长路名用 `FitText(style,text,maxWidth)`（`CalcSize` 实测逐字裁剪+…）；`剩余` 在 `xMax-134s`，里程 right 对齐矩形 `xMax-96s,78s`。
- **3D 仪表**：`CityDashboard` 256×128 点阵，挂 rider 根（第一人称只隐 `visualRoot`，仪表保留）；plane `(0,1.255,0.60)`、housing `(0,1.247,0.626)`、stem `(0,1.12,0.635)`；第一人称视口投影 `x=0.5 y=0.182 z=0.463`；`DrawGlyph` 行翻转 `rows[len-1-ry]` 使字正立。设计审查记 W-UI-01（外挂平板造型 P2）。
- **交互/店铺**：`CityInteractionDirector` 7 店 16 商品（同 Web 价/心态/耗时/左右侧 `LLRLLRL`）、7 摊位；`SZDQ1-<base64url(JSON)>.<checksum>`（`h=7; h=(h*31+codePoint)>>>0; base36`）；chronicle 合并去重/≤60/≤200、runs 取大、最佳用时取小；收工时 `RideComplete` 抑制 Toast，chip 用「店铺 1/7」，结算摘要「见闻」= chronicle 总数。巡览节点：第 4 图 `Shops[0].S-15f`，第 8 图 `Total-4f`。
- **探针/构建/巡览**：`WinP9Probe.Run` pass=true 10/10（exit=0，默认输出 `验收/Windows/P9-界面与交互补齐-20261219/`，7 张 RT 图）；构建 `sizeMB=288.94 time=00:00:15.97 error CS 0`；包内巡览 `SZDQ_CITY_P9_TOUR=1` + `ShenzhenEbikeSim.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -city "-cityshot-dir=<绝对目录>" -logFile <log>` → 8 张（453–1,185 KB），1024×700 复跑 8/8；日志归档 `win-p9-tour.log`/`win-p9-build.log`。
- **门禁/文档**：`tools/win_iteration_review.py` 70/70（P9 PROBES + `check_p9_evidence` 2 项），记录 `review-2026-12-19T13-11-06-165Z.json`；设计复审 6.7/10 通过（P0=0 P1=0），专家团第 10 轮技术通过；问题清单 55 行（W-UI-01..03、W-QA-18 新 P2；W-PLAY-07/W-ART-18 部分关闭·P10）。
- **未决/坑**：①拍照快门 PNG 在编辑器 batchmode 不落盘（`fileExistsInEditor=false`），包内巡览未按快门 → W-QA-18 待 P10 包内触发 Enter 校验文件头；②P9 证据包构建时工作区含并行会话未提交的 `CityShopfrontEnhancer.cs`/店招图集（截图店招更清晰），不计入 P9 提交，P9 不依赖；③城市仍仅 `-city` 入口、无主菜单/暂停、车流 0（W-PLAY-07 残余）；④树冠/远景剪影/04 广场空（W-ART-18 残余）；⑤P5.1 听感、P7/P8.1/P9 人工目检仍待用户。


## 载具车库：10 款可选载具（2026-12-19）

- 唯一配置 `game/Assets/Resources/Vehicles/vehicle_catalog.json`（10 款，合规 ≤25 km/h）；代码 `game/Assets/Scripts/Runtime/Vehicles/{VehicleCatalog,VehicleAppearance,VehicleGarage,VehicleGarageEvidence}.cs`。
- 交互：正常启动自动弹车库（约 0.45 s），之后 G 开关；1–0/方向键/鼠标选，Enter 确认，Esc 取消；选择存 `PlayerPrefs["sv_vehicle_id_v1"]`；自动化命令行（`-m0-`/`-city`/`-p9`/`-probe`/`-garage-evidence` 等）不自动弹；`-garage-off` 整体关。
- 10 款差异 = V3 主车身 + MPB 漆色 + 运行时几何配件套件（前篮/电池侧包/餐箱/手机架/雨棚/补丁胶带/折叠锁扣/重载护栏/越野辅灯护杠）+ RiderController 参数（极速/加速/制动/转弯/倾角/wetness/耗电/车重）；`Delivery_Box` 复用 prefab 子节点；无新增 OBJ/贴图/材质。
- 取证：`验收/M0/载具选择-10款-20261219/` 13 图 + `garage-evidence.json` pass=true/10 项 applyChecks 全 ok；构建 `.build-logs/win-garage/build3.log`（Succeeded, error CS 0）；日志 `evidence-player3.log`。
- 坑：车库全部用 `RuntimeFont.GetDisplay()`（Noto 子集缺「墨珍巧碧琥珀锈练荷钢苔」）；RT 1200×660 匹配面板；Destroy 前先改名旧配件根；打包 exe 必须设 WorkingDirectory；ScreenCapture 落盘要等帧+最终检查加 0.7 s；并行 Tuanjie 抢锁要轮询不杀。

## Windows 端 P10 全界面入口补齐（2026-12-19 实测）

- **新文件（未并入 P9 提交，P10 自有）**：`game/Assets/Scripts/Runtime/Menu/{GameMenuController.cs,RiderLoadout.cs,MenuSaveStore.cs}`（+meta，目录 `Menu.meta`）；`game/Assets/Editor/WinP10Probe.cs`（+meta）。
- **启动口径**：普通双击（无自动化参数）→ 主菜单；`-menu` 或 `SZDQ_MENU_PROBE=1`/`SZDQ_MENU_TOUR=1` 强制主菜单；`-city`/`SZDQ_CITY_PROBE`/`SZDQ_CITY_P9_TOUR` 直达城市；batchmode 默认不挂主菜单（除强制 probe）；`-garage-off` 不算自动化参数。`GameMenuController` 为 `DontDestroyOnLoad` 单例 + `sceneLoaded` 状态机；`CityModeDirector.LaunchOverride` 0/1/-1 跨重载保留（探针结束要归零）。
- **界面结构**：主菜单 5 项「开始骑行 | 角色与载具 | 见闻录与存档码 | 设置 | 退出游戏」；暂停 5 项「继续骑行 | 角色与载具 | 设置 | 重新开始本程 | 返回主菜单」；设置三段（画质 自动/流畅/均衡/电影、声音、显示）；角色与载具 4 套装扮 + 5 款车漆（白衬衫/浅蓝/炭灰/暖橙；石墨灰/珍珠白/碧波蓝/暖阳黄/暗夜黑），PlayerPrefs `szdq_menu_outfit_v1/paint_v1`；手机三 Tab `PhoneTabCount=3`（0 导航 / 1 消息 / 2 见闻·存档）。偏好 key：`szdq_menu_quality_v1`（0 自动/1 流畅/2 均衡/3 电影）、`szdq_menu_muted_v1`、`szdq_menu_fullscreen_v1`。
- **探针/构建/巡览**：`WinP10Probe.Run` 需加 `-garage-off`，默认输出 `验收/Windows/P10-全界面入口补齐-20261219/win-p10-probe.json`（可用 `SZDQ_P10_PROBE_DIR` 覆盖）；本次 pass=true 8/8（exit=0），测试前用 `SessionState` 备份存档与偏好并在结束还原。构建 `sizeMB=289.04 time=00:00:17.16 error CS 0`。包内巡览 `SZDQ_MENU_TOUR=1` + `ShenzhenEbikeSim.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -garage-off "-cityshot-dir=<绝对目录>" -logFile <log>` → 主菜单 4 图 → `city layer reloaded` → 城市 6 图，`TOUR FINISH shots=10`；1024×700 复跑 10/10；输出 `p10-01-主菜单.png` … `p10-10-手机-见闻存档.png`。
- **门禁/文档**：`tools/win_iteration_review.py` **73/73**（P10 PROBES + `check_p10_evidence` 3 项），记录 `review-2026-12-19T14-24-12-216Z.json`；设计复审 6.8/10 通过（P0=0 P1=0），专家团第 11 轮技术通过；`规划/Windows端P10-全界面入口补齐.md`、`经验沉淀/2026-12-19-P10全界面入口补齐.md`。
- **坑（重要）**：①`RuntimeInitializeOnLoadMethod` 不随 `LoadScene` 重跑，跨场景逻辑挂 `sceneLoaded`；②`sceneLoaded` 回调里现挂的 `RiderLoadoutView` 可能错过 `Start` 协程 → `Update` 按 key 幂等补 `ApplyNow`；③编辑器 batchmode `Screen.fullScreen` setter 不改变实际值 → 维护 `FullscreenDesired` 意图值；④探针静态路径/备份在停 Play 后域重载会清零 → 存 `SessionState`、路径现取 `MenuSaveStore.SavePath`；⑤菜单层 execution order 190 晚于交互层，Esc 关店铺/手机同帧会误开暂停 → `_wasModalLastFrame` 吞同帧 Esc；⑥并行 `VehicleGarage` 自动弹窗会污染 P10 取证 → `-garage-off` 且主菜单反射禁用已存在车库。
- **未决/边界**：W-UI-04（角色面板居中遮挡骑手，已改文案缓解）、W-UI-05（主菜单背景 M0Demo 街景含 Q 版行人/车库棚）、W-UI-06（1024 暂停编号贴边/设置页留白）open·P11；W-PLAY-07 部分关闭·P11（车流 0 仍在）；W-UI-01/02/03、W-QA-18、W-ART-18 延续；全屏真实效果、鼠标真实点击、与并行 `VehicleGarage` 联合行为未验；P10 证据包构建时工作区含并行未提交的 V3 电鸡/载具车库/R12 高模/店招增强，P10 不依赖它们。

## 录屏视觉审查修复（2026-12-19 夜 – 12-20 凌晨）

- 审查报告 `验收/M0/录屏视觉审查-20261219/录屏视觉审查报告.md`（16 条）；修复验证 `同目录/修复验证报告.md`；精选证据 `after/final/`。确认 14 条中 13 条改码复验、W-13 误报、R-01..R-03 未处理。
- Web 验证脚本：`scripts/capture-fix-shots.cjs --tag=<t> [--only=city|classic]`（固定机位前后对照，天气键是 `light-rain`）、`scripts/verify-hud.cjs`（HUD 欠费/对比度断言）。
- Windows 最终包 `.build-logs/win-fix-x13/build/ShenzhenEbikeSim.exe`；`-mute` 静音、`-cityshot-dir=<dir>` 额外抓 s=192/206/212/218/452/466/474/482/492 诊断帧（ScreenCapture 不受遮挡）；10× 全程 `FINISH s=7771.7 wall=132.0s maxAbsLat=6.16 meanAbsLat=5.00 off=0/5784 bikeLane=5676/5784`，`route trees=546 skippedAtCorner=75 skippedInSideRoad=25`。
- X-02 要点：`EnsureLanePath` 沿中心线逐段偏移 + 折点 5.05 m 圆弧（约 0.8 m 一点）；`_laneIdx` 最近点 + 弧长前视 `look=clamp(3.2+0.5v,3.8,7.0)`；曲率弯速 `vC=sqrt(1.5/κ)`、`vAllowed=min sqrt(vC²+2*0.8*d)`；y 层序 road 0.02 / bike 0.05 / 标线 0.052–0.054 / OSM foot 0.008；护栏折点 ±8.5 m 留口；高模树避让转角 9 m（`CityHighDetailEnhancer.BuildTrees`）。
- 坑（重要）：`record-win.ps1` 会**置顶并出声**，用户明确反感 → 自动验证一律 `Start-Process` 直起 + `-mute`，要看画面用 `-cityshot-dir=` 后台抓帧；`-GameArgs` 必须单个字符串；人行道 ribbon 的圆弧扇在内侧转角与直带重叠属几何必然，只能用高度层序压住；诊断着色要改在 `CityHighDetailEnhancer.UpgradePavement`（它会把 `_BaseColor` 重置为白）。
- 未完成/边界：R-01..R-03；Windows 1× 最终录屏待用户方便时用 x13 包补录（现有 `after/final/win-cityauto-修复后-95s-v1(路口灰砖未修).mp4` 为 x9 包，过弯正常仅灰砖瑕疵）；Web 全程录屏未重录；X-03 行人 chibi 模型未替换；Tuanjie/单实例：上一个进程未完全退出时立刻重起会不写日志，需先 `Stop-Process` + 等 2 s。
## 补验 R-01..R-03（2026-12-20 凌晨）

- R-01 修法：`sim.js` `violationSeen:{R01,R06}` 每局各一次；验证 `验收/M0/录屏视觉审查-20261219/scripts/verify-violation-once.cjs --tag=r01`（无头 + `--mute-audio`，约 90 s）。
- R-02 验证：`Start-Process .build-logs/win-fix-x15/build/ShenzhenEbikeSim.exe -ArgumentList '-popupwindow -screen-width 1280 -screen-height 720 -mute -m0-event-autodrive -m0-event-autorestart -m0-event-autoquit -logFile "<log>"'`，约 75 s 自动退出 exit 0，截图在 `<build>\Logs\m0-auto-*.png`（01-idle / sec-S1..S5 / 02-event / 03-consequence / 04-summary / 05-round2）。
- Tuanjie 批次构建必须用 `Start-Process -PassThru; $p.WaitForExit()` 同步等待（`&` 直接起会被工具调用结束连带终止，域重载处断掉不出包）；x14/x15 构建均成功。
- M0Pedestrians 新站位：右 朝 +z [6.9,7.3]、朝 -z [7.45,7.85]；左镜像；骑手 9 m 内同侧净空 <3.0 m 外移（±8.0 上限）。
- 其他 agent 进程（`.box-agent-scratch\build_p81d\...\ShenzhenEbikeSim.exe`）别误杀。


## P11 载具统一入口 + P2 收口（2026-12-20 凌晨）

- 入口：`GameMenuController` 的「角色与载具」= 4 装扮 + 10 载具卡 + 内嵌 1200×660 3D 预览（`VehicleGarage.PreviewTexture`，`SetInlinePreviewActive(true)`）；点击卡调用 `garage.ApplySelection(i,true,false)`；恢复默认调用 `ResetLoadoutAndVehicle()`（装扮 0 + 载具 standard）。
- 互斥：`SyncGarageUi()` 按 `mainOpen || pauseOpen || panel!=None` 调 `SetUiLocked`；菜单中车库不自动弹、不响应 G、不画 OnGUI；城市无菜单时按 G 仍开全屏车库；`HideGarage` 关预览相机。
- 车漆单一来源：`RiderLoadoutView` 只改 Topmat/Bottommat（不再克隆 EBDetail_Body）；车辆漆色/配件/参数由 `VehicleAppearance` MPB 管。`VehicleGarage.EnsureRider` 发现新骑手→`_pendingReapply`→`ReapplyIfNeeded` 用 `_appliedIndex`/存档重套（跨场景重载）。
- P11 证据：`MenuP11Evidence.cs` 仅 `-p11-evidence=<dir>`；必须走命令行参数（`SZDQ_*` 环境变量会触发 `AnySzdqProbeEnv` 拒绝挂菜单；前缀不能匹配 `-p9`/`-probe` 等）；备份还原 PlayerPrefs + `best_p9.json`。运行：`Start-Process exe -WorkingDirectory <pkg> -ArgumentList '-screen-width 1280 -screen-height 720 -screen-fullscreen 0 -p11-evidence="<ev>" -logFile "<log>"'`。
- 结果：`验收/Windows/P11-载具统一入口-20261220/1280x720|1024x700` 各 52/52、13 图；`.build-logs/win-p11/build4.log` Succeeded；garage 回归 `验收/M0/载具选择-10款-20261220-回归` 10/10；门禁 73/73。快门落盘（证据 JSON 实测 1280×720 654,726 B / 1024×700 512,558 B；旧记 638087 B 有误）。主菜单主视觉为代码绘制（无新资源/不动 AssetLedger）。
- 边界：`WinP10Probe` 5 车漆旧断言已被取代，未重跑；最终 1× 视频未重录。

## 城市车流 P8.1d（2026-12-20）

- **模块**：`game/Assets/Scripts/Runtime/City/CityTrafficEnhancer.cs`（+meta，未并入其它提交），自身 `[RuntimeInitializeOnLoadMethod]` 自动挂载；不改 `CityModeDirector`。`-traffic-off` / `SZDQ_TRAFFIC_OFF=1` 关闭。
- **车道/车种**：同向 lat 3.0（轿车/厢货/轿车 8.9 m/s）、1.0（出租/轿车 7.6）；对向 lat -1.3（轿车×3 8.6）、-3.65（公交/轿车 7.8）；每车 4 子网格，10 车 40 DC、`meshTris=1306`、`sceneTris=3202`，日志 `[CityTraffic] 城市车流已启用：cars=10 lanes=4 meshTris=1306 sceneTris=3202 speedKmh=32-27`。
- **实测**：正式包 `.build-logs/win-p81d/build/ShenzhenEbikeSim.exe`（构建 `build3.log` Succeeded 279.82MB / 83.3s / error CS 0 / errors=100 未逐条归因）。巡览 `SZDQ_CITY_P9_TOUR=1` 1280×720 8 图 + `[CityP9] TOUR FINISH shots=8`；balanced 1600×900 全路线 `FINISH s=7772.1 wall=114.5s game=1138.7 maxAbsLat=5.53 meanAbsLat=4.97 off=0/4756 bikeLane=4632/4756`。37 条有效采样 fps 41.48 / tri 均值 869,227 / 峰 1,055,837 / DC 均值 576.3 / 峰 734；对照 R12 42.08 / 834,774 / 1,039,545 / 502（fps 持平，DC +40 来自车流）。
- **证据/文档**：`验收/Windows/P8.1d-城市车流-20261220/{报告.md,win-city-traffic.json,实跑/,巡览/,局部/}`；`经验沉淀/2026-12-20-城市车流P8.1d.md`；W-PLAY-07 改「部分关闭·P8.1d」。
- **坑**：`Loft` 需 `xOff` 才不丢 `AddBox.center.x`；补丁 DLL 注入旧包不会注册 `RuntimeInitializeOnLoadMethod`；并行构建被终止后清 `Library/Bee,Artifacts,BuildPlayerData,PlayerDataCache,Temp` 再重建；统计有效样本排除 `dc=0` 且 `finished` 是字符串 `"False"`。
- **边界**：纯视觉氛围车，无碰撞/变道/红绿灯/跟车与玩法判定；程序化简化车型；仅 balanced 与 P9 巡览复测；不宣称对标 GTA6。

## 2026-12-20 对抗式审查问题修复与仓库收口（实测）

- **仓库**：`git reset` 撤销了暂存区对 P8.1d 的 21 个暂存删除与 4 份文档回退；`main` 上 P9–P11/V3/Vehicles/证据/文档一次性提交并推送；`.gitignore` 忽略 `验收/M0/录屏视觉审查-20261219/**/*.mp4|*.webm|frames/`（约 3 GB 本地留档，其余入库；未跟踪文件入库 644 个约 322 MB）。
- **GUID**：`MetaGuidHealer.Run` 2026-12-20 复跑：701 meta、修复 32（含已入库的 WinP9Probe/WinP10Probe meta）、skipped 0；`verify_meta_guids.py` PASS（非 hex32 0、悬空 0，豁免 37）。修复值与材质/预制体的 hex 引用一致（HeroPaint_Normal → 51637579829c9e94…、EB_Plate.obj → 7cc9a726feadf9f4…）；根因是团结对新导入资源偶发写 Base64 guid，导入后须复查，跑完不要 `ImportAsset`。
- **台账**：`AssetLedger.json` 319 条；只改 3 条 `aud_motor_*` sha256 + `updated=2026-12-20`，`verify_asset_ledger.py` PASS。`tools/build_asset_ledger.py` 全量重建会回退 V3/载具 42 条元数据（builder 未同步），暂勿直接重建。
- **Web**：`web/play/index.html` `@media(max-height:560px)` 把 `#btn-credits` 压成 18px 小字链后 844×390 触屏开始面板 scrollH=clientH=366；2026-12-20 复跑 iteration-review 58/58、play-smoke 69/69、city-smoke 55/55。
- **授权**：`C:\ProgramData\Tuanjie\Tuanjie_lic.ulf` StopDate=2026-12-22T18:42:42，UpdateDate=2026-12-20T17:42:42（12-20 01:42 刷新）；12-20 13:48 批处理实测可用。
- **P11**：采用 main 工作区「载具统一入口」线；`feat/p11-polish` 分支留档不合并。快门实测 1280×720 654,726 B、1024×700 512,558 B（旧记 638,087 B 有误）。
- **干净导入**：2026-12-20 在 `.box-agent-scratch/clean-import-test/game`（Assets+Packages+ProjectSettings 副本，无 Library）跑团结批处理：37 个包解析 97.9 s、`error CS` 0、`[MetaHeal] scanned=701; fixed=0; allHexAfterFix=True; danglingRefs=45 (19)`；副本 `verify_meta_guids.py --root` PASS。修完 guid 后清 Library 重新导入不断链、不再写 Base64。
- **CI**：main@`ed05c2b` 推送后 `CI Verify (static)` run 50590921262 **success**、`Web Play Smoke` run 50590921238 **success**（play-smoke + city-smoke 步骤均 success）；Android/WebGL Build 仍 queued。直连 github.com 被重置，推送需走本机代理 `127.0.0.1:7890`（`git -c http.proxy=... push`）。

## Web 生态与体量补强（2026-12-20，实测）

- **内容**：事件 58→**80**（68 扩展 = 32 自动 + 36 选择，池 S1 10/S2 24/S3 44/S4 22/S5 38）；见闻录 23→**70**（事件见闻运行时 45 + `codex.js` 街坊见闻 25：路段 5/店铺 7/四季 4/五时段 5/天气 4，20 s 累积 `evaluateCodex`）；城市 16 打卡 / 8 补给 / 16 路遇 + 跨局行记 `localStorage szdq_city_codex_v1`，`window.__city.contentInfo()` 只读清单。
- **生态**：经典线 32 行人 7 类（commuter 7/phone 4/courier 4/student 6/elder 3/browser 4/vendor 4，10 InstancedMesh，状态机 walk/pause/browse/phone/vendor，雨量>0.3 撑伞 27）+ 12 车 2 类（delivery 9/commuter 3，2 辆逆行，cruise/overtake/pullover/yield）；城市线 40 行人 5 类（walker 24/browser 5/phone 5/jog 3/elder 3，9 draw call，雨夜撑伞 34/40）+ 10 车 2 类（外卖 4/通勤 6，pullover 临停 + 蛇形）。
- **自动降档**：经典 `autofps=22/autoqsec=5` 持续低帧率→关 AO + toast；城市 `24 fps/6 s` 电影→均衡→流畅逐级 + toast；`autoq=0` 关闭，lite 跳过。
- **修掉的真实 Bug**：①「罚款单」结局不可达（两次罚款 100 > 起始 50 + 全部收入 40 = 90，钱包必负；`computeEnding` 把 `fines>=2` 提到 `battery<=0||wallet<0` 前，push-home 区分罚款欠费/纯消费）；②城市车流 wrap 在玩家起点 s=40 被夹在 s=1 卡死 → `lo=max(2,heroS-150); hi=min(total-2,heroS+150)`；③打卡 st2 从 1040 移到 1250（避开 D-15 `resetToRoute` 停在 1043.5）；城市 hero 起始 s=40 不是 0。
- **验证（2026-12-20 修复后全部重跑）**：`play-smoke` GPU/lite 各 **70/70**；`city-smoke` GPU **56/56**（60.8 fps、658 calls、1,577,356 tris）、lite **53/53**；`iteration-review` lite **58/58**；新增 `ecology-review` **19/19**、`content-review` **19/19**（7 结局逐一可达）、`device-matrix-review` **7/7**（5 视口+城市 2 视口）、`virtual-playtest` **5/5**（不传送只拧油门 251.1 s 跑完 800 m，S1→S2→S3→S4→S5，S4 推行，电量 40→33.4%，时钟 15:30→19:15，见闻录 9 条，结局「体面的一天」，均 52.6 fps，0 错误）。证据 `验收/M0/Web生态与体量-20261220/`（含 `验收报告.md`、`shots/`）。`web/play/sw.js` v10 + `precache-manifest.json` core 77 项 6.23 MB。
- **评分口径（自评，保守）**：生态 65→89、内容 72→88、稳定 88→91；综合 80→**86（区间 84–88）**，未到 90——声音 72 与镜头/手感 80 未动且需真人听/试；设备矩阵是视口+触控模拟不是真机；M3 的 20–35 分钟单局、三语、30 分钟长跑未做。
- **提交与 CI**：`234e6c6` 推送 `main`；GitHub Actions `Web Play Smoke` run `50604016210` **success**（play-smoke + city-smoke 步骤均 success）；`CI Verify (static)` 本轮未触发（上轮 `ed05c2b` run 50590921262 success）。

## Web 全程线长局（2026-12-20 晚，实测）

- **玩法**：经典线新增默认关闭、可选开启的「全程线 · 六趟」：6 趟 × 800 m 压缩街区 = **4800 m**，6 章 6 天气（下班出发·晴 → 云起绕路·多云 → 黄昏落雨·小雨 → 蓝调暴雨·暴雨 → 入夜雷暴·雷暴 → 台风前收工·台风前）；`LONG_CLOCK_SCALE=0.2`（1 现实秒 = 0.2 游戏分钟），15:30 起步，`LONG_HOME_DEADLINE=23:00`（短线仍 19:30）；每趟到站 `startNextLeg()`：换电 +35%（封顶 100）、心态 +4（封顶 100）、回 S1 起点 z=42/x=-7.15、清违规/冷却/事件/`shopsVisited`（每趟可复购）、`legSplits` 记录；末趟结算兜底 `legsCompleted=6/distance=4800`；长局内屏蔽事件气候突变（`!st.long` 才 emit climate），换趟 2.2 s 平滑过渡；`pickAutoEvent` 长局优先未见过事件、间隔 ×1.3。入口 `#btn-start-long`「全程线 6 趟 · 4.8 km / 20–35 分钟」+ `?mode=long`（点短线按钮也进长局）；restart/再骑一次沿用长局。
- **内容/存档**：`CODEX_LONG` 8 条（6 趟到站 + 六种天气走一遭 + 六趟 4.8 km 骑完），见闻录池 70→**78**、`CODEX_ENTRIES` 25→**33**；长局最佳独立存 `longRuns/longBestTime/longBestTimeSec`，不改写短线 `bestTime/bestTimeSec`；结算页「全程线 6 / 6 趟」「全程趟数 6 / 6 趟」「中途换电 5 次」「长局最快到家 · 全程 N 局」；`getModeInfo()/startLong()/start(mode)` API，`getHud()` 增 `chapterVisible/chapterTitle/chapterSub/chapterMeta`；`sw.js` **v11**、precache core 77 项 6.25 MB / assets 79 项 32.18 MB。
- **快速逻辑验收**：`long-run-review.cjs` **17/17**（0 错误）——两按钮同高 46；时钟实测 12.05 游戏秒/现实秒；battery 40→74.9→100 封顶、swaps 0→5（末趟不换电）；status 70→(买糖水 +6)76→80→86→90→94→98→100；六天气齐全、每趟章节卡可见；位置回 S1 z=42、distance=800×N、`shopsVisited=[]`；糖水铺第 1/2 趟各买一次（purchased 1→2）；8 条长局见闻录本局与跨局齐；结算「体面的一天」4800 m / 6/6 趟 / 换电 5 次；best `{longRuns:1,longBestTime:"15:37",bestTime:null,bestTimeSec:null}`；20:00 时长局「体面的一天」vs 短线「平凡的一天」；restart 保持长局；`?mode=long` 生效。
- **整局虚拟试玩**：`virtual-playtest-long.cjs` **6/6**（0 错误，1440×810 GPU，681 次采样）——点长局按钮后只设 `throttle=1, steer=0`（`setAutoEvents(false)/setCollisions(false)/setInvuln`，无传送无跳关），真实墙钟 **1416.9 s = 23.62 分钟**；6 趟开场 0 / 244.0 / 475.4 / 712.0 / 958.8 / 1187.9 s；`longWeathers` 六种依次切换、6 张章节卡全可见；时钟 15:30:10→20:01:07（270.9 游戏分钟，每现实秒 0.1912 游戏分钟，偏差 −4.4%），`longTimes=["day","golden","blue","night"]`；本局见闻 22 条含 8 条长局专属（跨局同 8 条）；结算电量 93.4%、心态 100、换电 5 次、无罚款、0 碰撞、结局「体面的一天」、`longBestTime="20:01"`、结算「长局最快到家 20:01 · 全程 1 局」；fps min 33 / avg 65.1、`autoDegraded=false`；截图 `vpl-01..06`、`vpl-s4-第4趟-暴雨步行街推行.png`、`vpl-08-长局结算.png`。
- **回归（全部重跑）**：`play-smoke` GPU 70/70、lite 70/70；`iteration-review` lite 58/58（面板 362=362）；`content-review` 19/19（78 条池 / 33 条 / 长局 8 条可达）；`city-smoke` GPU 56/56、lite 53/53；`ecology-review` 19/19；`device-matrix-review` 7/7；`virtual-playtest`（短线）**5/5**（242.8 s、体面的一天、63.9 fps、0 错误）——首跑 4/5 因 2 s 轮询抓不到同帧多条的 `见闻录 +` toast（20 s 时夏/白天/晴三条同帧解锁且被路段提示覆盖 `#toast`），已把脚本改为在 `#toast` 上拦截每次 `textContent` 赋值逐条记录（捕获 8 条：5 路段 + 3 时令），只改测试脚本未改产品代码。
- **证据**：`验收/M0/Web长局-20261220/`（`验收报告.md`、`long-run-review.json`、`virtual-playtest-long.json`、`shots/lr-01…07`、`shots/vpl-*.png`）。
- **自评（保守）**：单局 20–35 分钟从缺口变实测达标，综合 86→**88（区间 86–90）**；仍未到 90：长局是同一 800 m 街区 6 趟拼接而非 5.6 km 连续新路线、整局 autopilot 关了自动事件/碰撞并给无敌（墙钟是纯骑行下界）、声音 72/镜头手感 80 需真人听/试、设备矩阵是视口+触控模拟不是实体机。
- **提交与 CI**：`4d08ad7` 推送 `main`；GitHub Actions `Web Play Smoke` run `50614641823` **success**（play-smoke + city-smoke 步骤均 success）；Android/WebGL Build 仍 queued。
