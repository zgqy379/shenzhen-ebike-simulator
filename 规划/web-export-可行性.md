# 团结引擎导出 Web 版：可行性实测报告（M1 口径版）

- 日期：2026-12-13 首测；**2026-12-14 按 M1 口径改写**（用户 2026-12-14 拍板：M1 交付物要包含 Web 可跑版本，走引擎 Web 导出路线）
- 执行：本会话 agent（MCode / MiniMax Code）
- 引擎：团结引擎 Tuanjie 2022.3.62t20（团结 1.11.3，Base Unity 2022.3.62f1），编辑器 `D:\tuanjie\2022.3.62t20`
- 工程：`game/`（URP 14.2.0-t1，Linear 色彩空间，六档质量）；本轮在 git worktree `E:\深圳电鸡模拟器\.worktrees\web-export`（分支 `feat/web-export-2026-12`）构建，**主工程未改**
- 范围：只做核实与结论，不实现游戏功能、不扩大工程改动范围
- 关联：`规划/M1-内容型垂直切片-设计方案.md` §7 W2、Phase 0 ⑥、6.1 R16、Phase 3 的 `game/Logs/m1-webgl-feature-matrix.json`

---

## 0. 结论速览（M1 口径）

| 问题 | 结论 |
| --- | --- |
| **M1 时间窗内能不能真出可分享链接的版本？** | **能。** 同一份 `game/` 工程、同一套 C# 逻辑，引擎直接出 WebGL 包；实测：构建 **5 分 40 秒**、产物 **6.70 MB**、首屏 **6.70 MB 全量**（本地首帧 **1.26 s**）、**真实浏览器（ego lite）出帧可操控**、控制台 **0 error** |
| **要付出什么代价？** | **零新增游戏逻辑。** 工程侧只有 4 个前置项（§2），其中 3 个已经写好在分支里，1 个要项目侧拍板。构建链本身在 M1 里是「按需出包」的常规动作 |
| **Web 版在 M1 能做到什么程度？** | **可玩切片 + 基础画面**（夜色路面、主角电鸡、AI 车流、HUD、操控、电机声）；**雨夜反射 / GPU 雨粒子 / SSAO 等后处理按 Web 档降级**（§4 矩阵） |
| **哪些在 Web 上做不到、要写进验收的「未覆盖」？** | ① 移动端浏览器与 **iOS Safari 未实测**（不得用桌面数据代替）② **SSR / GPU 粒子雨 / SSAO / Motion Blur / Screen Space Shadows / Decal / 体积雾（ProbeVolume）** 在 WebGL 不可用 ③ **NavMesh / AI 模块**在 WebGL 平台不存在 ④ 真机级性能、发热、后台运行、崩溃率不适用 ⑤ WebGL 2.0 以下浏览器直接不支持 ⑥ iOS Safari 音频需用户手势、wasm 内存有系统级上限 |
| **与 Android / 鸿蒙是替代还是并行？** | **并行。** WebGL 是同一套逻辑的额外编译目标，替代不了真机性能/后台/崩溃/上架那一整套验收 |

> **一句话：M1 含 Web 可跑版本在技术上成立，成本主要是「渲染特性降级矩阵 + 托管与验收取证」，不是第二套游戏逻辑。**

---

## 1. M1 口径下的能力边界

### 1.1 Web 版在 M1 能做到（已实测或有工程依据）

| 项 | 状态 | 证据 |
| --- | --- | --- |
| 同一份 `game/` 逻辑出 WebGL 包 | ✅ 已实测 | §3 构建日志；`game/Assets/Scripts/Runtime/` 一行未改 |
| 桌面浏览器出帧、HUD 正常 | ✅ 已实测（Chrome + ego lite 两个真实浏览器） | §5.2 截图 |
| 键盘操控（W 加速 / S 刹车 / A D 转向） | ✅ 已实测（速度 0→25 km/h、里程 0→107 m、电量 100→99.5%、电机主频 0→763 Hz） | §5.2 截图 |
| 电机声随速度变化 | ✅ 已实测（HUD 主频 763 Hz，音画同步） | §5.2 截图 |
| 静态托管 + 发链接 | ✅ 可行（普通静态托管即可，见 §6.2 服务端头清单） | §6.2 |
| 烘焙光照 / 反射探针路线 | ✅ 与「实时点光 = 0」纪律天然契合 | §4.3 反射行 |
| 三态时段推进（黄昏→入夜，烘焙插值） | ✅ 可用（纯采样插值，无实时点光） | §4.5 |

### 1.2 Web 版在 M1 做不到 / 必须降级（须写进验收单为「未覆盖」或「降级执行」）

| 项 | 原因 | 处置 |
| --- | --- | --- |
| **GPU 实例化雨粒子** | WebGL **无 Compute Shader** | 换成顶点动画雨条 / CPU 粒子 / 屏幕空间雨滴贴片；涟漪用滚动法线贴图 |
| **SSR（屏幕空间反射）** | WebGL 代价与精度都不可接受 | 用方案低/中档口径：**烘焙平面反射贴图 + smoothness 贴图**（Web 档直接按低/中档做） |
| **SSAO / Motion Blur / Screen Space Shadows / Decal** | 需要 Compute Shader | Web 档关闭 |
| **ProbeVolume 体积雾** | 保守光栅化不支持（构建日志实证） | 改高度雾（方案已有此条） |
| **软阴影 PCF 精细阴影** | 成本高 | Web 档单阴影贴图 / 硬阴影（工程当前 URP 资产已关软阴影，实际就是硬阴影） |
| **NavMesh / AI 模块相关玩法** | WebGL 平台**不存在** `UnityEngine.AIModule` | 任何依赖寻路的能力在 Web 上必须另写；M1 避用 |
| **移动浏览器 / iOS Safari 表现** | 无真机、无设备 | 验收单显式写「未覆盖」，**不得用桌面数据代替** |
| **真机级性能、发热、后台、崩溃率** | Web 无对应概念 | 不适用，验收单写「Web 不覆盖」 |
| **WebGL 1.0 / 老浏览器** | 不支持 | 最低要求 WebGL 2.0 + WebAssembly |
| **iOS Safari 音频** | 自动播放策略最严 | 电机声需用户先点一下画面；HUD 给提示 |
| **WebGL 平台体积纹理** | 不支持 | 依赖体积纹理的雾/光效要改 |

---

## 2. 进入 M1 前的 4 个前置项（工程侧，已定位到具体改法）

| # | 前置项 | 具体改法 | 状态 |
| --- | --- | --- | --- |
| 1 | **WebGL 构建支持模块** | 本机已就位：`D:\tuanjie\2022.3.62t20\Editor\Data\PlaybackEngines\WebGLSupport`（3.33 GB）。⚠️ **Hub 装的是残件**（缺模板 / 缺 Player 程序集 / 缺 emscripten `node`），必须用官方独立安装包 `TuanjieSetup-WebGL-Support-for-Editor-2022.3.62t20.exe`（MD5 `cbf4957881f1d30f97b706f16e0ee502`）覆盖安装一次 | ✅ 已就绪 |
| 2 | **移除 `com.unity.visualscripting`** | `game/Packages/manifest.json` 删掉该行。WebGL 平台无 `UnityEngine.AIModule`，该包编译失败（`error CS0234`）。工程本来没用它 | ⏳ **待项目侧拍板**（分支已改） |
| 3 | **Player Settings 三项** | `stripEngineCode=false`（开即崩）、WebGL 压缩格式 Brotli、`decompressionFallback=true`。**注意 Player Settings 是持久化的**：光删代码不写这行会沿用旧值 | ⏳ **待写入主工程**（分支已改） |
| 4 | **`BuildWeb` 构建入口** | `game/Assets/Editor/BuildScript.cs` 新增 `BuildWeb()`（只新增方法，未动任何已有构建逻辑） | ⏳ **待合入主工程与 CI**（分支已写好） |

分支现状：`feat/web-export-2026-12`（本地已提交，未推送）。改动清单见 §9.2。

---

## 3. 成本数字（全部实测）

### 3.1 模块

| 项 | 数字 |
| --- | --- |
| 下载体积 | 732,282,016 B（**698.3 MiB**），官方 CDN 直链，**无需登录 / 授权 / 付费** |
| 下载耗时 | 14 s（51.34 MB/s） |
| 校验 | MD5 `cbf4957881f1d30f97b706f16e0ee502`（**与 Hub 清单 `checksum` 一致**）、SHA-256 `3ba280af0760df14e19f52b3481728dec806d8828fea13229a4f65cab5c3c7f4` |
| 安装后体积 | **3.33 GB**（Hub 清单标 2.52 GiB，差值是 `BuildTools/lib/modules/*.a`） |
| 安装耗时 | **3 分 48 秒**（静默 `/S /D=`；装到受保护目录会弹 UAC，需人工点一次） |

### 3.2 构建

| 项 | 数字 |
| --- | --- |
| 命令 | `Tuanjie.exe -batchmode -nographics -quit -projectPath E:\sz-ebike-web\game -executeMethod BuildScript.BuildWeb -logFile ...\web-build-09.log`（`E:\sz-ebike-web` 是指向工作树的 ASCII junction，工程路径含中文会出问题） |
| Unity 报告构建耗时 | **5 分 40.38 秒**（`time=00:05:40.3798624`） |
| 墙钟（编辑器启动→退出） | 约 **5 分 52 秒** |
| **耗时分解**（`PlayerBuildInfo`） | `ProducePlayerScriptAssemblies` 8.2 s ／ **`Postprocess built player` 330.7 s（97%，= IL2CPP 编译 + wasm 链接 + Brotli 压缩）** ／ 总 339.9 s |
| 错误 / 警告 | **0 / 0** |
| 许可 | `isNoWatermarkBuild=1`，无水印（个人版试用许可当次有效） |

> **排期含义**：一次 Web 构建 ≈ 6 分钟，其中 97% 是一次性的 IL2CPP + wasm 链接。可进 CI 做每日出包；**不适合在迭代里频繁触发**（每触发一次都要重链接 wasm）。

### 3.3 产物与首屏

| 文件 | 字节 |
| --- | --- |
| `Build/WebGL.wasm.unityweb` | 5,628,044 |
| `Build/WebGL.data.unityweb` | 1,177,990 |
| `Build/WebGL.framework.js.unityweb` | 80,477 |
| `Build/WebGL.loader.js` | 114,518 |
| `index.html` | 5,494 |
| `TemplateData/*`（12 个） | 23,289 |
| **合计** | **7,029,812 B = 6.70 MB（17 个文件）** |

- **首屏下载量 = 6.70 MB（必须全量下完才出第一帧）**：Unity WebGL 是单包加载，`.wasm` 与 `.data` 没有流式首屏。
- **首帧时间（本地）**：**1.26 s**（服务端带 `Content-Encoding: br`）／**2.10 s**（不带，Unity 自带解压器兜底）。
- 公网折算：50 Mbps ≈ 1.1 s，10 Mbps ≈ 5.4 s，4G ≈ 7–10 s。**正式美术进场后这个数要重算**（当前 6.7 MB 里几乎只有引擎，M1 的贴图与模型还没进包）。

---

## 4. 渲染特性限制清单（WebGL 可用性矩阵）

> 这一节对应方案 Phase 3 的验收物 `game/Logs/m1-webgl-feature-matrix.json`，可直接照抄成那份 JSON。
> 工程现状取自 `game/Assets/Settings/UniversalRP.asset`、`UniversalRenderer.asset`、`game/Assets/Editor/M0SceneBuilder.cs`（M1 场景生成器同源）。

### 4.1 URP 本身

| 项 | WebGL 上的实际情况 | 判定 |
| --- | --- | --- |
| URP 14.2.0-t1 | 在 WebGL 2.0 上可用，工程已成功出包 | **保留** |
| SRP Batcher | 资产里 `m_UseSRPBatcher: 1`，WebGL 可用 | **保留** |
| MSAA | 资产里 `m_MSAA: 1`（关） | **保留（本来就关）** |
| Render Scale | `m_RenderScale: 1` | 移动端可降到 0.7–0.8 省算力（按档） |
| HDR | `m_SupportsHDR: 1` | **保留**（夜景发光与探针 HDR 需要） |
| `RequireDepthTexture` / `RequireOpaqueTexture` | 资产里都是 **0** | 若上玻璃模糊（URP Renderer Feature 采样 `_CameraOpaqueTexture`）→ **必须为相机勾 Opaque Texture**，Web 上多一遍相机拷贝，移动端建议按档关闭 |

### 4.2 阴影

| 项 | 工程现状 | WebGL 判定 |
| --- | --- | --- |
| 主光阴影 | 2048、`ShadowDistance=50`、**1 级 CSM** | **保留** |
| 软阴影 | 资产 `m_SoftShadowsSupported: 0`；场景里 `LightShadows.Soft` 在 URP 下实际按硬阴影渲染 | **保留（已是无额外开销）**，Web 档无需再降 |
| 补光阴影 | `m_AdditionalLightsShadowsSupported: 0`（关），补光 `LightShadows.None` | **保留** |
| 实时点光 | 需求 9.3/11.6 纪律「实时点光 = 0」，工程主光是方向光 + 烘焙 | **天然契合 Web**（WebGL 无 Compute，点光方案本来就该砍） |
| 体积雾 / ProbeVolume | 构建日志：`Shader Hidden/ProbeVolume/VoxelizeScene is not supported: GPU does not support conservative rasterization` | **必须砍 → 改高度雾** |

### 4.3 反射（湿地面质感）

| 方案 | WebGL 判定 |
| --- | --- |
| **烘焙平面反射贴图 + smoothness 贴图**（方案低/中档口径） | **可近似首选**：纯贴图，Web 上零额外 pass |
| **反射探针**（M0 工程现状：4 个，`Realtime` + `Box Projection`，128 分辨率，`OnAwake` 刷新一次） | **可用**。实测 WebGL 产物里路面湿反光可见（截图里车灯光斑与路面高光）。代价：每次进场景渲 4×6 个 128² 面（启动期一次性）；要再省可降 resolution 到 64 或改 `Baked` |
| **SSR 简化版**（方案高档口径） | **必须砍**：WebGL 精度差、代价高、还需额外 pass |

> 结论：**M1 的 Web 档 = 反射探针（降分辨率）+ 烘焙平面反射贴图**，与方案的「低/中档」口径一致，**高档 SSR 不进 Web 档**。

### 4.4 后处理（方案 Phase 3 的「Web 档逐项确认后处理清单」）

| 效果 | WebGL 判定 | 依据 |
| --- | --- | --- |
| Bloom | **可用** | URP 14 的 Bloom 不依赖 Compute Shader |
| 色调映射（ACES / AgX） | **可用** | 方案三档共有 |
| 雾（指数雾 / 高度雾） | **可用** | `RenderSettings.fog` 已开，成本极低 |
| 调色 / Color Adjustments / Vignette | **可用** | Volume 组件即可 |
| Depth of Field | 可用（走 Blit 路径，不强制 Compute） | 中低档建议关 |
| **SSAO** | **不可用**（需 Compute Shader） | 必须关 |
| **Motion Blur** | **不可用**（需 Compute Shader） | 必须关 |
| **Screen Space Shadows** | **不可用**（需 Compute Shader） | 必须关 |
| **Decal** | **不可用**（需 Compute Shader） | 必须关 |
| 体积雾（ProbeVolume） | **不可用**（保守光栅化不支持，构建日志实证） | 改高度雾 |

> 工程现状是**零 Renderer Feature**（`m_RendererFeatures: []`）且场景无 Volume 组件 → **M1 当前的 Web 版没有后处理依赖**，上面这张表是给 Phase 3 加后处理时用的。

### 4.5 雨与时段

| 项 | WebGL 判定 |
| --- | --- |
| **GPU 实例化雨粒子**（方案高档/中档口径） | **必须砍**：GPU Particle 依赖 Compute Shader → 改顶点动画雨条 / CPU 粒子；密度按档降级（透明粒子 overdraw 是移动浏览器的主要瓶颈） |
| 地面涟漪 | **可用**：滚动法线贴图即可 |
| 镜头水珠 | **可用**：屏幕贴片 / 后处理（不依赖 Compute 的那部分） |
| 三态时段推进（黄昏→蓝调→夜，烘焙插值） | **可用**：纯采样插值，无实时点光 |
| 雨夜霓虹发光贴片 | **可用**（发光贴片 / 贴花，非 Compute） |

### 4.6 音频与输入

| 项 | WebGL 判定 |
| --- | --- |
| 电机声（离线合成 + AudioSource） | **可用**；⚠️ 浏览器自动播放策略要求用户先交互 → iOS Safari 最严，需 HUD 提示「点击画面启动声音」 |
| 键盘输入（旧 Input Manager） | **可用**（实测 W 生效） |
| 触控 | **必须另做**（Web 上要做触屏映射；`M0Input` 已有新旧 Input System 双路径抽象，可复用） |
| 中文 HUD 字形 | WebGL 默认字体不含中文 → **实测中文标签不显示**（截图里只剩数字）。正式 HUD 用 UGUI + 字体资源（工程已有得意黑子集 `UI设计/字体/SZDQ-Display-subset.woff2`），不要用 OnGUI |

---

## 5. 浏览器实测

### 5.1 方法

- 静态服务器：`.build-logs/serve-webgl.mjs`（自带 `.unityweb` 的 `Content-Encoding: br` 处理），`http://127.0.0.1:8099/`
- 浏览器：**本机真实浏览器 ego lite**（`C:\Program Files\Citro Labs\ego lite\Application\ego.exe`，保留登录态，只导航不填表）；另用桌面 Chrome 复核，并跑一遍 headless + SwiftShader 做对照
- 场景：`Assets/Scenes/M0Demo.unity`（M0 技术 Demo）

### 5.2 结果（ego lite 真实浏览器，截图为桌面取证）

| 检查项 | 结果 |
| --- | --- |
| 页面标题 | `Tuanjie WebGL Player \| 深圳电鸡模拟器` |
| WebGL 上下文 | `WebGL 2.0 (OpenGL ES 3.0 Chromium)`；日志 `CreateRealGfxDevice: 11` / `Creating WebGL 2.0 context.` |
| 出帧 | ✅ 夜景路面、主角电鸡、AI 车流、路灯、护栏、路面湿反光 |
| HUD | ✅ 速度 / 倾角 / 电量 / 里程 / 电机主频 / AI 计数 / 操作提示 |
| **可操控** | ✅ 按住 W：速度 **0 → 25.0 km/h**、里程 **0 → 54 m**、电量 **100% → 99.7%**、电机主频 **0 → 763 Hz**、倾角 **18°**（撞到 18° 上限） |
| 控制台 | **0 error**；3 warning：2 条浏览器 `WebGL: INVALID_ENUM`（引擎探测 GPU 能力）+ 1 条 Unity `Manual synchronization of Unity Application.persistentDataPath … is deprecated` |
| 资源缓存 | `[TuanjieCache] '…/WebGL.data.unityweb' successfully downloaded and stored in the indexedDB cache`（IndexedDB 缓存生效） |
| 引擎日志 | `Loading player data from data.tj3d`（团结自有数据容器）、`[PhysX] Initialized SinglethreadedTaskDispatcher`、`Input System module state changed to: Initialized.` |

### 5.3 首屏加载（本地实测）

| 服务端配置 | 首帧（加载条到 100%） |
| --- | --- |
| 不带 `Content-Encoding: br` | **2,099 ms** |
| 带 `Content-Encoding: br` | **1,261 ms**（快约 40%） |

Unity 自己的提示：*"You can reduce startup time if you configure your web server to add `Content-Encoding: br` response header when serving `Build/WebGL.*.unityweb`"*。

### 5.4 帧率（⚠️ 不可作为性能证据）

| 环境 | 观测 |
| --- | --- |
| 真实 Chrome / ego lite（本机，集成显卡） | ~15 fps（1440×900 画布） |
| headless Chrome + SwiftShader 软渲染 | 3.4 fps |

> **本机无独立显卡**（AMD Ryzen 7 7735U 集显），headless 走纯软件光栅化。**这两个数字只说明「能出帧、能交互」，不能作为 Web 端性能证据，也不能与 Android 真机对比。** 真机级性能证据仍缺（与方案 6.1 R3 同一条风险）。

---

## 6. 跨源隔离与浏览器兼容

### 6.1 COOP / COEP 与多线程

- 工程 `webGLThreadsSupport = 0`；产物 `WebGL.loader.js` 里 `SharedArrayBuffer` **只出现在能力探测字符串**中，没有 pthread 代码。
- **结论：不需要 `Cross-Origin-Opener-Policy: same-origin` / `Cross-Origin-Embedder-Policy: require-corp`，不需要 SharedArrayBuffer，普通静态托管即可。**
- 只有将来升级到支持 WebAssembly 线程的引擎版本时，才必须加 COOP/COEP 并全站 HTTPS。

### 6.2 静态托管需要的服务端头（实测）

| 资源 | 必须 / 建议的头 | 理由 |
| --- | --- | --- |
| `Build/*.unityweb` | **`Content-Encoding: br`**（强制） | 团结的 `.unityweb` 本身就是 Brotli 容器；带这个头由浏览器原生解压，首帧 **2.10 s → 1.26 s**（实测）。不带时 Unity 自带解压器兜底，能跑但慢 |
| `Build/*.unityweb` | `Content-Type: application/octet-stream` | loader 用 XHR 读 arraybuffer |
| `Build/WebGL.loader.js` / `index.html` | `Content-Type: text/javascript` / `text/html; charset=utf-8` | 常规 |
| `*.unityweb` / `*.js` | `Cache-Control` **不能给长缓存**（除非开 hash） | ⚠️ 工程 `webGLNameFilesAsHashes: 0` → **文件名不带内容哈希**，给长缓存会导致更新后用户拿到旧包。两个解法：①把 `webGLNameFilesAsHashes` 开成 1 ②`index.html` 设 `no-cache`、其余短缓存（如 `max-age=600`） |
| 全部 | **HTTPS** | iOS Safari 对 WebGL/Service Worker/IndexedDB 的要求；PWA 模板必须 https |
| 跨源部署（包与页面不同域） | `Access-Control-Allow-Origin` | 同源托管不需要；分域 CDN 必须加 |
| — | **不需要** COOP / COEP / CORP | 见 §6.1 |

> M1 若要做到「发链接即玩」：一个静态目录 + 上面几条头即可，不需要服务器逻辑。

### 6.3 浏览器兼容矩阵

| 平台 | WebGL 2.0 | 线程 | 备注 | 本轮状态 |
| --- | --- | --- | --- | --- |
| 桌面 Chrome / Edge | ✅ | 无 | 实测出帧可操控 | ✅ **实测** |
| 桌面 Firefox | ✅ | 无 | 构建里有 `lib_webgpu.js` 的 Firefox WebGPU 版本警告，但本作未用 WebGPU | 未实测 |
| 桌面 Safari | ✅ | 无 | | 未实测 |
| Android Chrome 等移动浏览器 | ✅（需较新版本） | 无 | 内存上限受浏览器与机型限制 | ❌ **未实测** |
| **iOS Safari** | ✅（iOS 15+ Safari 支持 WebGL 2.0） | 无 | ⚠️ **单标签 wasm 内存有系统级硬上限，远低于工程设的 2048 MB**；**音频必须用户手势后才出声**；无 SharedArrayBuffer | ❌ **未实测（无设备）** |

> **移动端与 iOS 的限制是依据 Unity 2022.3 / 浏览器已知限制的推演，不是实测。** M1 验收单必须把它们显式写成「未覆盖」，**不得用桌面数据代替**。

---

## 7. 团结引擎 1.11.3 自身的 Web 相关问题（已定位）

| 问题 | 严重度 | 现象 | 处理 |
| --- | --- | --- | --- |
| **Hub 装的 WebGL 模块是残件** | 高 | 缺 `BuildTools/WebGLTemplates`（→ `Invalid WebGL template path`）、缺 `Managed\` / `Variations\`（→ `Failed to resolve assembly: 'UnityEngine.SharedInternalsModule'`）、缺 `BuildTools/Emscripten/node`（→ `emcc: error … [WinError 2]`） | 用官方独立安装包覆盖安装；`node` 与模板从同一安装里的 `WeixinMiniGameSupport`（emscripten 同为 3.1.39-git）拷贝补齐 |
| **`stripEngineCode = true` 直接崩** | 高 | 产物能加载到团结 WebGL 加载页，但主线程抛 `RuntimeError: null function`，画面永远停在加载页 | `PlayerSettings.stripEngineCode = false`（**Player Settings 持久化，必须显式写**）。关掉后 wasm 4.11 MB → 5.63 MB |
| **`com.unity.visualscripting` 编不过** | 高 | `error CS0234: The type or namespace name 'AI' does not exist in the namespace 'UnityEngine'` | 从 `manifest.json` 移除（工程未使用） |
| 批处理改脚本后第一次启动只编译不执行 `-executeMethod` | 中 | 日志 `Requested script compilation because: Assetdatabase observed changes in script compilation related files` 后直接 `Exiting batchmode successfully` | 改完 `Assets/Editor/*.cs` 需**再跑一次**才会真正构建（CI 里要么跑两遍，要么先跑一次纯编译） |
| 1.11.3 Release Note 无 WebGL 条目 | 信息 | `https://unity.cn/editor1-11-3/release-note` 全文没有 Web / WebGL 相关修复或已知问题 | 本轮遇到的问题**都不在官方记录里**，只能靠实测 |
| 附带发现 | 好消息 | 同一编辑器已装 `WeixinMiniGameSupport`（微信小游戏支持） | **Unity → WebGL → 微信小游戏** 链路是通的，小游戏渠道可复用这套构建 |

### 7.1 构建链上踩到的 5 个坑（按发生顺序）

1. `com.unity.visualscripting` 编不过（`CS0234`）
2. 模板缺失（`Invalid WebGL template path`）
3. 模块残件缺 Player 程序集（`Failed to resolve assembly: 'UnityEngine.SharedInternalsModule'` → 一串 `.o failed with output: The system cannot find the path specified`）
4. `stripEngineCode` 导致启动 `RuntimeError: null function`
5. emscripten `node` 缺失（`emcc: error … [WinError 2]`）

---

## 8. 排期与并发注意（与其它 agent / 其它端构建协同）

| 事项 | 结论 | 证据 |
| --- | --- | --- |
| **Web 构建会不会改工程的 active build target** | **不会。** 日志全程是 `Refreshing native plugins compatible for **Editor**`，没有 `Switching active build target`；Web 玩家脚本是在构建阶段按 WebGL 目标单独编译的（`Recompiling scripts for player build`） | `.build-logs/web-build-09.log` 第 183/1380/1421/1984 行 |
| **能不能和 Android 构建共用同一工程目录** | **不能同时开**（编辑器独占 → `Multiple Tuanjie instances cannot open the same project`）；但**不需要为 Web 单独维护一份工程**，切目标不触发全量重导入 | 同上；本轮实测：Android 构建 21:58–22:07 在跑时我等它结束才开始，Hub 重装编辑器 21:55–22:13 也错峰了 |
| **junction 与编辑器同开** | 别在长构建期间同时用 junction 打开同一工程（经验沉淀 R14：会刷爆目录监视器） | 方案 6.1 R14 |
| 本轮怎么做的 | 在 git worktree `E:\深圳电鸡模拟器\.worktrees\web-export` + ASCII junction `E:\sz-ebike-web` 里构建，**主工程全程没被打开** | §9.2 |

---

## 9. 可直接引用到 M1 方案的结论文字

> 以下三段可原样粘进 `规划/M1-内容型垂直切片-设计方案.md` 的 §7 W2 / Phase 0 ⑥ / 6.1 R16。

**（a）可行性结论**

> 团结引擎 WebGL 导出在 M1 时间窗内**可行且成本可控**：同一份 `game/` 工程、同一套 C# 逻辑直接出 WebGL 包，**不需要写第二套游戏逻辑**。实测（2026-12-13/14）：模块下载 698.3 MiB（官方 CDN 直链，无需登录/授权，MD5 与 Hub 清单一致）、安装后 3.33 GB、安装 3 分 48 秒；一次 Web 构建 **5 分 40 秒**（0 错误 0 警告，其中 97% 是 IL2CPP + wasm 链接 + Brotli）；产物 **6.70 MB**，首屏需全量下载 6.70 MB，本地首帧 **1.26 s**（服务端配 `Content-Encoding: br`）／2.10 s（不配）；**本机真实浏览器（ego lite）实测出帧、可操控**（按住 W：速度 0→25 km/h、里程 0→54 m、电量 100→99.7%、电机主频 0→763 Hz），控制台 **0 error**。证据：`规划/web-export-可行性.md` §3、§5；日志 `.build-logs/web-build-09.log`；截图 `.build-logs/ego-webgl-driving.png`、`.build-logs/webgl-driving.png`。

**（b）Web 档渲染边界（对应 Phase 3 的 `game/Logs/m1-webgl-feature-matrix.json`）**

> WebGL 只支持 **WebGL 2.0**、**无 Compute Shader**、**单线程**。据此 Web 档定为：**保留** URP 14 / SRP Batcher / HDR / 主光硬阴影（2048、距离 50、1 级 CSM）/ Bloom / ACES 调色 / 雾 / 高度雾 / 反射探针（可降分辨率）/ 烘焙平面反射贴图 + smoothness 贴图 / 三态时段插值 / 烘焙光照与发光贴片；**必须砍** GPU 实例化雨粒子（改顶点动画雨条或 CPU 粒子）、SSR、SSAO、Motion Blur、Screen Space Shadows、Decal、ProbeVolume 体积雾（改高度雾）、软阴影 PCF 精细档；**可近似**：雨用屏幕贴片 + 滚动法线涟漪、镜头水珠用贴片、玻璃模糊按档关闭（需为相机勾 Opaque Texture，资产当前为 0）。逐项依据见 `规划/web-export-可行性.md` §4。

**（c）必须写进验收单的「未覆盖」**

> Web 版**显式不覆盖**：① 移动端浏览器与 **iOS Safari**（无设备实测，**不得用桌面数据代替**）；② 依赖 Compute Shader 的效果（SSAO / 动效 / 屏幕空间阴影 / Decal）与 ProbeVolume 体积雾；③ NavMesh / AI 模块相关能力（WebGL 平台无 `UnityEngine.AIModule`）；④ 真机级性能、发热、后台运行、崩溃率等移动端指标；⑤ WebGL 1.0 与老浏览器；⑥ iOS Safari 的音频手势解锁与 wasm 内存系统级上限；⑦ Web 端纹理压缩走引擎默认格式，正式美术进场后首屏体积需重算。

---

## 附录 A：章节对照（v1 → v2，2026-12-14 口径改写后编号变了）

M1 方案（`规划/M1-内容型垂直切片-设计方案.md`）里对本报告的引用按 v1 编号写的，换算如下：

| v1 章节 | v2 对应 |
| --- | --- |
| §1 模块（状态/获取/安装） | §3.1 成本数字 · §7 团结自身问题（模块残件） |
| §2.1 `BuildWeb` 代码 | §2 前置项 #4 · 附录 B |
| §2.2–2.3 构建命令与产物 | §3.2 构建 · §3.3 产物与首屏 |
| §2.5 五个坑 | §7.1 五个坑 |
| §3 浏览器实测 | §5 浏览器实测 |
| §4.1–4.2 限制清单 | §4 渲染特性矩阵 · §6 跨源隔离与兼容 |
| §4.4 团结 1.11.3 自身问题 | §7 团结引擎 1.11.3 自身的 Web 相关问题 |
| §5 结论与建议 | §0 结论速览 · §1 能力边界 · §9 可直接引用的结论文字 |
| 附录 B 改动清单 | 附录 B（未变） |

## 附录 B：证据清单
| 证据 | 路径 |
| --- | --- |
| **本报告（主仓库副本）** | `规划/web-export-可行性.md` |
| 本报告（分支版） | `.worktrees/web-export/规划/web-export-可行性.md`（分支 `feat/web-export-2026-12`，commit `32bbf8a` + 本次改写） |
| 成功的 Web 构建日志（0 错误，含耗时分解） | `.build-logs/web-build-09.log` |
| 失败构建日志（模板 / Player 程序集 / `stripEngineCode` / emsdk node） | `.build-logs/web-build-03.log` ~ `web-build-08.log` |
| **真实浏览器（ego lite）取证截图** | `.build-logs/ego-webgl-idle.png`、`ego-webgl-driving.png`、`ego-webgl-after.png` |
| Chrome 实测截图 | `.build-logs/webgl-driving.png`、`webgl-after.png` |
| 静态服务器 / 浏览器探针 / 截图脚本（临时） | `.build-logs/serve-webgl.mjs`、`webgl-probe2.mjs`、`shot-ego.ps1` |
| 构建产物 | `.worktrees/web-export/game/Build/WebGL/`（6.70 MB，17 个文件） |
| 官方模块安装包与校验 | `D:\TuanjieSetup\TuanjieSetup-WebGL-Support-for-Editor-2022.3.62t20.exe`（MD5 `cbf4957881f1d30f97b706f16e0ee502`） |
| 模块清单来源 | `%APPDATA%\TuanjieHub\releases.json` → `official[2022.3.62t20].modules[id=webgl]` |
| 渲染现状（只读核实） | `game/Assets/Settings/UniversalRP.asset`、`UniversalRenderer.asset`、`game/Assets/Editor/M0SceneBuilder.cs`（反射探针 / 阴影 / 材质） |

## 附录 C：代码改动清单（分支 `feat/web-export-2026-12`，主工程未改）

```
game/Assets/Editor/BuildScript.cs          | 13 +++++++++++++  （新增 BuildWeb 方法，已有构建方法一行未动）
game/Packages/manifest.json                |  1 -            （移除 com.unity.visualscripting）
game/Packages/packages-lock.json           | 12 +------      （UPM 自动同步）
game/ProjectSettings/ProjectSettings.asset |  8 ++++----     （stripEngineCode 1→0、WebGL 压缩格式→Brotli、decompressionFallback 0→1）
```

工作树：`E:\深圳电鸡模拟器\.worktrees\web-export`，分支 `feat/web-export-2026-12`（本地已提交，**未推送**）。
构建用 ASCII junction `E:\sz-ebike-web` 指向该工作树。

## 附录 D：本轮未做 / 未验证（须在 M1 验收单写为未覆盖）

- 未在**移动浏览器、iOS Safari** 上实测（无设备、无 AVD 模拟浏览器）
- 未做真机性能对比（本机无独显；15 fps / 3.4 fps 均不可作为性能证据）
- 未做公网部署（未上传 CDN、未用真实服务器验证 `Content-Encoding: br` 与缓存策略）
- 未把改动合进主工程分支（工作树分支未提交推送、未做 PR）
- 未实现任何 Web 专属适配（触控层、HUD 字体与中文字形、Web 专用质量档、加载页）
- 未产出 `game/Logs/m1-webgl-feature-matrix.json`（§4 矩阵是它的内容来源，属 Phase 3 产物）
- HUD 中文标签在 Web 上不显示（Unity 默认字体无中文字形），属 UI 层问题，不影响「能不能玩」的结论
