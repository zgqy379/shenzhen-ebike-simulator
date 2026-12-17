# Web 高保真标杆街段（Three.js r160）

用户把 Web 端（Three.js）与 Windows 端（团结引擎）的画面目标定在「向 GTA6 级细节/光影/材质靠拢」后，本目录是 Web 端的**独立画面标杆页**：不改旧 `web/` 手感实验台，从零搭一段 228 m 全天候街道，用来验证 Three.js 在真实浏览器里能到的画面上限，并把可复用的资产与光照标准迁移到 Windows 端。

> **边界**：本项目标是「当前 Web 端最高画质标杆」，不是「已达到 GTA6」。建筑立面/底商/招牌/天空/主角/来车仍以程序化几何 + Canvas 贴图 + CC0 PBR 贴图为主，只有外卖箱是图生 3D GLB。真实的 GTA6 级画面需要引擎级管线（Nanite/Lumen 级 GI、高模资产库、动作捕捉与大量手工美术），当前是零预算条件下把 Three.js 推到接近上限的阶段性成果。

## 怎么跑

仓库根目录起静态服务器（不要用 `file://`，ES module + 贴图需要 HTTP）：

```
python -m http.server 8765 --bind 127.0.0.1
```

打开 `http://127.0.0.1:8765/web/showcase/index.html`。

- `1 / 2 / 3`：切换天气/时段预设（雨夜霓虹 / 黄昏雨后 / 晴日街景）。
- `Q / W / E / R`：切换机位（街景主视觉 / 贴地积水 / 霓虹仰视 / 电鸡道推进）。
- `Space`：暂停/继续时间与动画（暂停时反射全量刷新，方便取景）。
- `H`：隐藏/显示 HUD。
- 底部按钮：天气、机位、暂停。
- URL 参数：`?preset=night-rain|dusk-wet|day-clear&cam=hero|low|neon|ride|scooter|scooter-front|car&paused=1&t=2&dpr=1.5`。
- 调试 API：`window.__showcase`（`ready / setPreset / setCamera / seek / setTime / setPaused / setFeature / state / presets / cameras`），供自动化截图脚本使用。

## 场景内容

- **街道**：`z ∈ [-186, +42]`，总长 228 m，路宽 x∈[-8.6, 8.1]；两侧 7–9 层住宅楼立面（混凝土/暖色/深灰/砖四套 PBR 贴图 + 法线/粗糙/AO），楼层腰线、壁柱、局部挑檐、空调外机、防盗网、阳台。
- **底商与招牌**：底层 60+ 间店铺（餐饮/奶茶/便利店/修车/药店/卷闸等 Canvas 内景），横招按 32 格图集合批为 1–3 个 mesh；16 块竖招合并为 1 张 1024×3072 图集；屋顶霓虹大字「科技园 · 不夜城」；+Z 端头横楼 9 间商铺补全回望背景。
- **路面**：平面 `Reflector` + 自定义湿沥青 shader（PBR 粗糙度扰动、水洼、车辙、雨滴涟漪环、标线/盲道/井盖贴图），反射隔帧刷新（暂停/截图时全量刷新）。
- **天气与天空**：Canvas 程序化 equirect 天空 → PMREM 环境光照；三套预设（雨夜/黄昏雨后/晴日）逐项控制天空、雾、日光、半球光、路灯、店招亮度、霓虹、雨量、积水、Bloom 与电影调色。
- **雨**：10000 条细长雨丝（近远渐隐）+ 路面涟漪环 + 湿雾，可消融开关。
- **光束与辉光**：路灯/车灯体积光锥、灯头光晕、Bloom、ACES + sRGB OutputPass、自定义调色（饱和/对比/暗角/颗粒/色散/分离色调）。
- **主角电鸡**：程序化车体 + 全盔骑手 + 外卖箱（Stability AI SF3D 图生 3D GLB）+ 车灯/尾灯光晕 + 跟机补光。
- **来车**：程序化轿车（车身/座舱/轮毂/格栅/蓝牌「粤B·D6688」/大灯 DRL/尾灯/光锥/SpotLight），沿街循环行驶。
- **天际线**：远处塔楼剪影（多块高低错落 + 窗点贴图）+ 夜景雾。

## 技术栈与文件

- `index.html`：HUD、底部按钮、importmap（`three` → `vendor/three.module.js`）。
- `src/main.js`：渲染器、EffectComposer（RenderPass → UnrealBloomPass → GRADE ShaderPass → OutputPass）、PRESETS、CAMERA_MODES、`window.__showcase`。
- `src/world.js`：世界搭建（建筑/底商/招牌/路面/路灯/雨/涟漪/主角/来车/天际线/相机填充光/端头补光）、applyPreset、update。
- `src/shaders.js`：SKY / ROAD / RAIN / RIPPLE / SIGN / CONE / GRADE 等 GLSL。
- `src/textures.js`：Canvas 程序化贴图（窗格图集、底商内景、中文招牌、标线、盲道、井盖、路牌、环境 equirect、招牌图集）。
- `assets/tex/`：18 张 Poly Haven CC0 PBR 贴图（asphalt_02 / concrete_tiles_02 / brushed_concrete / brick_wall_006 / metal_plate），许可见 `CREDITS.md`。
- `assets/models/delivery_box_sf3d_8k.glb`：外卖保温箱，源自 `资产/图生3D/raw/delivery_box_sf3d_8k.glb`（Draco 压缩 585→226 KB），许可见 `CREDITS.md`。
- `assets/models/scooter_sf3d_8k.glb`：电鸡，源自 `资产/图生3D/raw/scooter_sf3d_8k.glb`（Draco 压缩 775→345 KB），由 `src/sections.js` 使用；同时 `vendor/jsm/libs/draco/` + `loaders/DRACOLoader.js` 为本地解码器（Apache 2.0）。
- `vendor/`：Three.js r160 及所需 `jsm` 模块（本地化，无 CDN / 无外部请求）。
- `../checks/capture-showcase.cjs`：Playwright（Edge headless，1440×810）自动截图 14 张 + 运行态 2 张 + `result.json`。

## 自动化取证

```
cd web/checks
node capture-showcase.cjs
```

输出到 `验收/M0/Web标杆街段-20261217/`：14 张截图（三套预设 × 多机位 + 三张消融：关雨幕/关辉光/关调色）、2 张运行态截图（雨夜/晴日）、`result.json`（加载耗时、FPS、drawCalls、三角面、控制台错误/警告/页面异常/外部请求/失败请求）。

最近一次（2026-12-17 第 2 轮精修，1440×810，Edge headless，AMD Radeon 核显 ANGLE D3D11）：

- 加载 7633 ms；控制台错误 0 / 页面异常 0 / 警告 0 / 外部请求 0 / 失败请求 0。
- 运行态 FPS：夜雨 72.7 / 黄昏 67.7 / 晴日 71.6。
- 静态机位 drawCalls 1542–1799（含 GTAO 法线预渲染 pass，累计口径），三角面 562k–896k。

第 2 轮新增：GTAO 半分辨率环境光遮蔽（法线隔帧，`state.features.ao` 可关）、10 棵平滑叶团行道树/7 辆停放电鸡/垃圾桶/消防栓/线缆软装、远景 3D 塔楼群、圆角三厢来车（轮拱/五辐轮/双投影大灯/蓝牌）、主角风挡/挡泥板/刹车盘/反光条/头盔通风口与 `heroRim`/`heroFill` 补光、晴日路面 `uSunShadow` 假楼影。

## 性能要点

- 招牌全部打进图集合并成少量 mesh（横招 1–3 个 + 竖招 1 个），drawCalls 从约 900–1000 降到 260–850。
- 路面平面反射默认隔帧刷新（`world._pausedRefl` 暂停时全量刷新），FPS 约翻倍。
- GTAO 缓冲半分辨率且法线预渲染隔帧刷新（暂停/截图全量），预渲染隐藏天空/雨/涟漪/线缆/Sprite/透明无深度网格；加入后 FPS 由 87–106 降到 68–73。
- 实时阴影只挂主日光（`shadow` 仅黄昏/晴日开），路灯只用 PointLight 不带阴影。
- 贴图与模型全部本地文件，vendor 本地化，离线可跑。

## 已知差距（诚实记录）

- 不是 GTA6 级：建筑几何仍以盒体 + 贴图为主，缺少高模资产、全局光照、屏幕空间反射/环境遮蔽（SSAO）、体积雾、角色骨骼动画与面部表情。
- 日间画面仍偏干净低多边形（行道树为程序化团簇、来车偏硬朗棱角），远处高塔为盒体 + 窗格贴图；夜景部分白色底商招牌仍偏亮。
- 没有交互骑行/碰撞/规则逻辑，仅作画面标杆；产品线仍走团结引擎（`game/`），Web 实验台见 `web/README.md`。