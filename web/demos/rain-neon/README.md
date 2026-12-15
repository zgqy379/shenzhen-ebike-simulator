# 雨夜霓虹路口 · 美术验证演示

一段 30 秒循环的 Three.js 样片：程序化几何 + 程序化贴图 + 自定义 shader，做出雨夜城市路口的夜骑质感。

**这份演示不是产品的一部分。** 它的真正用途是给团结引擎 URP 侧的美术定调——夜骑、雨、湿地反射、霓虹辉光该做到什么程度——所以每项视觉效果下面都写了在 URP 下的对应实现，方便引擎侧直接复用，而不是只在浏览器里好看。

- 没有玩法：不含规则、事件、骑手生态、骑乘物理、AI 车流、碰撞系统、资产管线。
- 没有改动：`web/src/`、`web/index.html`、`game/`、需求文档、`验收标准.md`、`规划/` 下的文档、M1 范围，一律没碰。
- 零外部美术资产：没有下载任何模型、贴图、HDR 环境图、字体文件。几何、贴图、招牌中文（系统字体 `fillText`）、雨、反射全部在运行时生成。

## 本地运行

在**仓库根目录**起静态服务器（不要用 `file://`，ES module 与 import map 都会被拦）：

```
python -m http.server 8765 --bind 127.0.0.1
```

然后打开：

```
http://127.0.0.1:8765/web/demos/rain-neon/index.html
```

操作：`空格` 暂停/继续，`1 / 2 / 3` 直接跳到三个镜头，`R` 重播；URL 加 `?t=12` 可以直接跳到第 12 秒（截图取证用）。

### 依赖与取舍：为什么走本地 vendor

Three.js **不走 CDN**，全部本地化：

- `three` → `../../vendor/three.module.js`（仓库里 `web/` 已有的 r160 固定副本，离线可跑）；
- addons → 本目录 `vendor/jsm/`（r160 的 `EffectComposer` / `RenderPass` / `ShaderPass` / `UnrealBloomPass` / `OutputPass` / `Reflector` 及依赖的 shader）。

取舍理由：仓库既有纪律就是「Three.js r160 本地固定、离线可跑」，为同一版本再引 CDN 会带来两个风险——版本漂移（本仓库 r160 与 CDN 上的 r1xx 行为不一致）和断网打不开（无头验收与离线评审都会失败）。代价是本目录多了 11 个小文件（约 37 KB），换来「任何机器上双击静态服务器就能跑」。`index.html` 本身仍是单文件：所有 CSS 与 JS 内联，只有 Three.js 库文件是外部依赖。

## 画面里有什么

湿沥青地面（镜面 + 哑光斑驳）、斑马线与车道线、路口护栏、44 根反光隔离柱、沿街霓虹招牌（中文）、路灯（灯头自发光 + 灯光锥 + 地面光斑）、沿街楼体窗光、一台静止的车（车灯光锥）、雨幕、低空雾团、空气雾。

## 各项效果：实现手法 ↔ 团结引擎 URP 对应方案

> URP 侧以仓库当前基线为准：团结引擎 1.11.3（Unity 2022.3 口径），URP 14.0.6，管线资产在 `game/Assets/Settings/`，色彩空间 Linear。引擎侧的具体组件名以实际打开的编辑器为准，下面写的是 URP 14 的对应能力。

### 1. 程序化雨

- **本演示做法**：`InstancedBufferGeometry` + 14000 个雨条实例，逐实例属性为随机偏移 / 下落速度 / 长度宽度；在 vertex shader 里按时间取模下落（`mod(aOffset.y + uTime * aSpeed, height)`），并用「世界竖轴在视图空间的方向」做面向相机的圆柱广告牌；additive 混合、关闭深度写入，片元按 uv 做头亮尾淡，远处与过近处各有一段淡入淡出。整块雨幕跟随相机水平移动。
- **URP 对应**：
  - 方案 A（推荐）：GPU Particle System——`ParticleSystemRenderer` 开 GPU 模拟 + 拉伸 Billboard（Stretch Billboard），配合 Unlit/Additive 材质，靠 GPU 模拟完成下落与循环。
  - 方案 B：Shader Graph 自定义粒子材质，`Time` 节点驱动位置取模，用 Billboard 节点朝向相机。
  - 方案 C（移动端更省）：VFX Graph 做雨滴/溅射。
- **可对齐的参数**：下落速度 9–21 m/s、条长 0.5–1.4 m、宽约 0.02 m、additive、不写深度、雨量随画质档位缩放（本演示是固定 14000 条）。

### 2. 湿地面反射

- **本演示做法**：`Reflector`（three 的 planar reflection）作为最底层，负责把场景按镜面方式再渲染一遍到 1024² RT；其上叠一层半透明的 `MeshStandardMaterial` 沥青层，用三张程序化贴图控制颜色 / 粗糙度 / 透明度，并程序化生成积水斑块（低粗糙度 + 低不透明度 → 镜面区；高粗糙度 → 哑光区），于是地面呈「湿区镜面、干区哑光」的斑驳感。
- **URP 对应**：
  - **Planar Reflection 组件**（URP 14 自带）：直接挂在地面上，用 Rendering Layer 过滤反射源（排除雨、UI、主角特效），反射强度与平滑度由材质 smoothness 驱动。适合「一块主要湿地面」这种本例场景。
  - **Screen Space Reflections Renderer Feature**（URP 14 里属实验特性）：屏幕空间反射，地面只需要 smoothness 贴图控制湿区；成本随屏幕分辨率线性上涨，移动端要慎用。
  - **Reflection Probe**：只适合远景静态物，不要拿它做近景湿地面。
- **注意**：URP 的 Planar Reflection **没有粗糙度模糊**，湿沥青「糊」的观感需要用 smoothness 贴图 + 低分辨率 + 粗糙法线近似；本演示的倒影同样是锐利的（见「已知限制」）。

### 3. 霓虹

- **本演示做法**：招牌贴图是运行时用 Canvas 画的（系统字体 `fillText` + `shadowBlur` 光晕），贴在自发光 `ShaderMaterial` 上，颜色写成 **HDR 向量（峰值 > 1）**，所以能被 bloom 阈值以上抓到；招牌材质接了雾（`fog: true` + fog chunk），远处会随雾衰减。
- **URP 对应**：材质 Emission 颜色 + **强度 > 1**（普通贴图亮度 ≤ 1 是不会发光的），Bloom 用 Volume 的 Bloom；文字可以用 TextMeshPro 或带 alpha 的贴图。**这是最容易被漏掉的一条**：引擎侧如果招牌只是普通贴图，没有 HDR 强度，辉光不会出现。

### 4. Bloom

- **本演示做法**：`UnrealBloomPass`，strength 0.65 / radius 0.45 / threshold 0.95；渲染缓冲是 half-float HDR，bloom 在 ACES 之前作用于 HDR 值；只有霓虹与灯头这类 >1 的像素会进 bloom。
- **URP 对应**：Volume 里的 **Bloom**（Intensity / Threshold / Scatter / Tint）。前提：管线资产开 **HDR**，相机勾选 **Post Processing**。
- **NaN 自检**：bloom 在缺少有效纹理或参数极端时容易出 NaN → 整屏变黑。本演示内置两道防线：①参数区间检查（strength ∈ [0,2]、radius ∈ [0,1]、threshold ∈ (0,1]）；②**首帧渲染后跑一次**（只做一次）：从 composer 的半精度缓冲读回 32×32 像素，逐个做半精度解码，检查有没有 NaN/Inf，结果打在控制台 `[rain-neon] self-check` 并暴露在 `window.__demo.check`。
  **为什么不是每帧**：读回是同步的 GPU→CPU 操作（浏览器会报 `GPU stall due to ReadPixels`），每帧执行会实打实掉帧；这个检查的价值是"启动后立刻发现参数坏了导致黑屏"，不是持续监控。需要持续监控时可在引擎侧用引擎自己的断言机制做。
  **为什么挂在首帧而不是「时间轴走到 0.6 s」**：读回必须已有渲染内容，而挂在时间轴上会让 `?t=0` + 立即暂停的用法永远等不到 `__demo.ready`（截图取证流程会卡住）。2026-12-14 审查已改为首帧即触发。

### 5. ACES 色调映射 + sRGB 输出

- **本演示做法**：`renderer.toneMapping = ACESFilmicToneMapping`，由 `OutputPass` 统一做 ACES + sRGB 转换（曝光 1.25）；渲染到 RT 时 three 不施加色调映射，所以 composer 缓冲里保留 HDR，bloom 拿得到 >1 的值。
- **URP 对应**：Volume 的 **Tonemapping = ACES** + 管线资产 HDR + 色彩空间 Linear（`game/` 已是此基线）。
- **顺序差异（重要）**：URP 的固定顺序是 Bloom（HDR）→ Tonemapping → Vignette / Color Adjustments / Film Grain（LDR）；本演示把暗角与颗粒放在 HDR 里、ACES 之前。两端同一组参数出来的画面会略有差异，引擎侧以 URP 的顺序为准。

### 6. 雾与暗角

- **本演示做法**：`FogExp2`（颜色 `0x070b12`，密度 0.024）做空气雾；5 片 additive 的低空雾片缓慢漂移做体积感；后处理里一个自定义 `ShaderPass` 做暗角 + 颗粒。
- **URP 对应**：Render Settings 的 **Exponential Squared Fog**；暗角用 Volume 的 **Vignette**，颗粒用 **Film Grain**；低空雾片用半透明粒子面片。
- **注意**：`FogExp2` 只作用在支持雾的标准材质上，本演示的霓虹/雨是自定义 shader（霓虹手动接了雾，雨是近景不需要）。URP 侧自定义 shader 同样要手动接 `ComputeFogFactor`，否则会「穿雾」。

### 7. 场景件（全部程序化）

- 湿沥青、斑马线、车道线、中心双黄线：Box + Canvas 贴图。
- 路口护栏：立柱 + 横杆组合（金属材质，反射路面暖光）。
- 隔离柱：`InstancedMesh` 圆柱 + 自发光反光环（44 根，实例化 = 1 次 draw call）。
- 路灯：灯头自发光 + 半透明灯光锥（自定义 shader，越往下越淡）+ 地面光斑贴图；只有离镜头近的 4 盏用真实点光源，其余靠自发光与光斑。
- 楼体：Box + 程序化立面贴图（窗格 + 随机亮窗 + 顶部霓虹带），亮窗作为 emissive。
- 静止车辆：车身 / 座舱 / 车轮 / 大灯 / 尾灯 / 车灯光锥。

## 运镜（30 秒，代码控制，自动循环）

| 时间 | 镜头 | 内容 |
| --- | --- | --- |
| 0–10 s | 起步推进 | 低机位沿街道推进，逼近路口，招牌与地面倒影逐步入画 |
| 10–20 s | 路口横切 | 侧向横移穿过路口，斑马线、护栏、隔离柱与车灯锥依次划过 |
| 20–30 s | 抬头看霓虹 | 机位抬高并上仰，看「深巷小食 / 按摩 / 深城夜宵」一列霓虹 |

时间轴在 `index.html` 顶部的 `SHOTS` 数组里（起点、终点、看向点、起止时间），每段用 smootherstep 缓动、段间硬切，30 秒回到起点循环。改数组即可改镜头，不需要改其它代码。

**URP 对应**：Timeline + Cinemachine（三条轨道硬切），或自写 director 脚本。**引擎侧正式玩法里的相机应由骑手状态驱动**，这段样片的运镜只作美术参考。

## 自检与调试接口

页面暴露 `window.__demo`：

| 接口 | 用途 |
| --- | --- |
| `__demo.seek(t)` | 跳到第 t 秒并立刻渲染一帧（截图取证用，时间轴完全由代码控制，结果确定） |
| `__demo.pause(true/false)` | 冻结/恢复时间轴。截图取证时先冻结，画面完全确定可复现 |
| `__demo.set('rain'\|'reflect'\|'bloom', false)` | 单独关掉某个效果，做 A/B 对照，证明该效果确实在画面里起作用 |
| `__demo.state()` | 当前时间、镜头号、draw call、NaN 采样数、运行错误 |
| `__demo.check` | 自检结果：参数是否合法、采样点数、非有限值数量 |

## 已知限制

- **渲染环境是硬件加速**：实测 WebGL renderer 为 `ANGLE (AMD, AMD Radeon(TM) Graphics (0x00001681) Direct3D11 vs_5_0 ps_5_0, D3D11)`（本机 AMD 集显走 D3D11，不是软件渲染）。但**帧率波动很大**（同一页连续取样 6 次得到 43 / 27 / 45 / 42 / 30 / 38 fps，另一轮 46 / 56 / 59 / 63 / 60 / 82 fps），受其它负载与页面状态影响明显，因此**帧率只作参考、不作性能基线**；真机与移动端浏览器仍未验证。
- 平面反射是**锐利**的，没有湿沥青那种随粗糙度糊开的模糊；URP 侧要用 smoothness + SSR/低分辨率近似。
- bloom 阈值 0.95 意味着只有 HDR 招牌与灯头会发光，普通路面不会；引擎侧招牌不给 HDR 强度就看不到辉光。
- `FogExp2` 对自定义 shader 不生效（霓虹手动接了雾，雨在近景不需要）；URP 侧自定义 shader 同样要手动接雾。
- 雨是 GPU 实例化的「条」，不是真实雨滴/溅射粒子；引擎侧移动端建议 GPU Particle + 拉伸 billboard，数量按档位缩放。
- 楼体、招牌、车辆都是程序化占位体，**不代表最终美术风格**；可参考的只有「效果强度、后处理顺序、参数区间」。
- **draw call 随镜头变化**（视锥剔除的结果），实测：起步推进 533 / 路口横切 296 / 抬头看霓虹 203（1280×720，关掉反射层后同一镜头会降到约 152）。引擎侧应把雨与地面反射列为可降级项（低画质档关反射或降分辨率、雨量减半）。
- 浏览器端与团结引擎 URP 不是同一套渲染管线（色彩空间、Tone mapping 时机、雾的实现、bloom 形状都不同），**不能把这里的截图当成引擎最终效果**。

## 目录

| 路径 | 内容 |
| --- | --- |
| `index.html` | 单文件演示：内联 CSS 与 JS，import map 引入 three 与 addons |
| `vendor/jsm/` | 本地化的 three r160 addons（postprocessing / shaders / Reflector） |
| `screenshots/` | 3 张关键帧（起步推进 / 路口横切 / 抬头看霓虹）+ 3 张 A/B 对照图（关雨 / 关反射 / 关 bloom），1280×720；另有 `analysis.json`（像素指标）与 `result.json`（原始运行记录） |

## 复现证据

本机用本地静态服务器 + 无头 Edge（Playwright，`channel="msedge"`）打开页面，实测：

- HTTP 200；控制台 **0 error / 0 warning**、0 pageerror、0 失败请求、**0 外部请求**（除本机静态服务器外没有任何网络访问，外部美术资产为零的运行时证据）。
- WebGL renderer：`ANGLE (AMD, AMD Radeon(TM) Graphics (0x00001681) Direct3D11 vs_5_0 ps_5_0, D3D11)`（硬件加速）。
- 页面内自检：`problems: []`、`nonFiniteSamples: 0`（半精度缓冲读回 4096 个样本，无 NaN/Inf）。
- draw call（逐镜头实测）：起步推进 533 / 路口横切 296 / 抬头看霓虹 203。
- 帧率：同一页连续取样 6 次为 43 / 27 / 45 / 42 / 30 / 38 fps，另一轮为 46 / 56 / 59 / 63 / 60 / 82 fps——**波动很大，只作参考，不作性能基线**。

3 张关键帧在时间轴 **冻结** 的状态下截取（t = 4 / 15 / 24 秒），因此画面完全确定、可复现。像素指标（`screenshots/analysis.json`，口径同文件 `metric_definitions`；`colored_pixels` 为通道极差 `max(R,G,B) − min(R,G,B) > 50`）：

| 关键帧 | 平均亮度 | >40 亮度像素占比 | 霓虹色像素 | 下半屏平均亮度 | 下半屏 >120 占比 |
| --- | --- | --- | --- | --- | --- |
| 起步推进 | 14.54 | 8.27% | 48007 | 13.53 | 1.579% |
| 路口横切 | 14.97 | 8.73% | 57743 | 10.20 | 1.697% |
| 抬头看霓虹 | 19.36 | 11.18% | 67890 | 21.11 | 3.170% |

亮度口径：`0.2126R + 0.7152G + 0.0722B`（0–255，sRGB 近似）；「下半屏」= 像素行 `[h/2, h)`（`h = 720`，即行 360–719）。夜景本身暗，判定口径是「非黑屏（画面有结构与层次）+ 霓虹色像素成规模 + 下半屏存在高亮倒影」，而不是整体亮度。

A/B 对照（同一冻结时刻 t = 15 s，基线 `shot2-crossing.png`；口径：**单像素三通道绝对差之和 > 2** 记为「变化像素」）：

| 关掉的效果 | 变化像素占比 | 平均每通道绝对差 | 结论 |
| --- | --- | --- | --- |
| 地面反射（`ab-reflect-off.png`） | 41.22% | 3.715 | 湿地倒影确实在画面里（关掉后下半屏招牌倒影消失） |
| Bloom（`ab-bloom-off.png`） | 38.55% | 2.490 | 辉光确实在画面里 |
| 雨（`ab-rain-off.png`） | 14.94% | 2.285 | 雨幕确实在画面里（雨是半透明叠加，占比天然低于不透明区域） |

复跑时这三个数字会有约 1–3 个百分点的浮动（反射层每帧重渲染，采样帧不同），排序稳定（反射 > Bloom > 雨）。

**2026-12-14 复核重截**：招牌文字从真实品牌名改为虚构店名（「深巷小食」等）后的重新取证，脚本入库为 `web/checks/capture-rain-neon.cjs`（关键帧 3 + A/B 3，浏览器内解码 PNG 算指标，零新依赖）。复核结果：HTTP 200、0 pageerror、0 失败请求、0 外部请求、NaN 采样 0、draw call 533 / 296 / 203 与上轮一致；视觉复核确认招牌为「深巷小食 / 按摩 / 五金电器 / 深城夜宵」等虚构店名，无真实品牌名。

复现步骤：`cd web/checks && node capture-rain-neon.cjs`（自带静态服务器，仓库根挂载）；或按 README「本地运行」起服务器后手动操作。原始运行记录在 `screenshots/result.json`。

## 2026-12-14 代码审查修复

1. **雾片逐帧累加漂移**：低空雾片原来每帧 `x += sin(...) * 0.004`，位置只增不减，几分钟后雾片会慢慢漂出场景。改法：记基准位置，漂移按 `baseX + sin(相位) × 1.2` 现算，不再累加。
2. **自检挂在时间轴上**：`?t=0` 再暂停时 `__demo.ready` 永远不来，截图流程会卡住。改法：首帧渲染后就触发自检并置 `ready`。
3. **每帧写 DOM**：`applyShot` 每帧改 4 处文本与样式。改法：缓存节点与上一次的值，只在变化时写。
4. **离开页面不释放 GPU 资源**：平面反射每帧占一张 1024² RT。改法：`pagehide` 时释放 `Reflector` / `EffectComposer` / `WebGLRenderer`。
5. `__demo.state()` 里的 `errors` 改为返回副本，外部改不动页面内部数组。
