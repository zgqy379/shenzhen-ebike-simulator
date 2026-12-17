# Web 真实地图开放街区与 GTAO/SSR 修复（2026-12-18）

页面 `web/play/city.html`：车公庙 B口 → 白石洲 B口，OSRM 7.8 km + OSM 368 建筑走廊；高模骑手 IK、Gobkit 行人骨骼动画、SSRPass + GTAOPass + Bloom 三档画质。以下每条按「问题 / 原因 / 做法 / 证据」记录。

## 1. 开 GTAO 画面整体压暗约一半

- **问题**：`balanced`/`movie` 档启用 GTAOPass 后，白天场景亮度骤降；关闭 GTAO 即恢复。
- **原因**：`city_map.js` 合并建筑墙面时按 `city-route.json` 多边形顺序三角化，部分墙面的三角形绕序与计算出的外法线相反，GTAO 的 Normal/Depth GBuffer 把墙面判成背光面，AO 项接近 0；材质当时用 `DoubleSide` 掩盖了绕序错误。
- **做法**：按多边形有向面积 `area2` 求符号 `wsign`，外法线 `nx = wsign*ez/el, nz = -wsign*ex/el`，并在三角化时让顶点绕序与外法线一致；材质改回 `FrontSide`。可用 `GTAOPass.OUTPUT.AO`/Normal 导出自检。
- **证据**：修复后 `result.json` 的 30/30 通过、`02-骑行-白天.png` 亮度正常；此前导出 AO/Normal 图定位到整面墙发黑。

## 2. SSR 让集成显卡只有 27 FPS

- **问题**：`movie` 档（SSR + GTAO + Bloom）在 AMD 核显 1440×810 下 27 FPS，关 SSR 即回到 60+。
- **原因**：`SSRPass` 构造时 `MAX_STEP` 取屏幕对角线像素数（~1600 步），每像素全屏步进代价过高；仅设一次还会在 `setSize` 后被重算覆盖。
- **做法**：在 `ssrPass` 构造后、`composer.addPass(ssrPass)` 后、包装 `ssrPass.setSize` 内三处统一写入 `ssrPass.ssrMaterial.defines.MAX_STEP = 128; needsUpdate = true`；可用 `?ssrsteps=` 调整。
- **证据**：`result.json` `perf` = 63.1 FPS / 535 calls / 973,598 tris（1440×810，电影档）。

## 3. Bloom 在 s≈93 出现巨大黑矩形

- **问题**：`movie`/`balanced` 档在特定街谷位置出现纯黑大矩形（Tone 映射后），只开 Bloom 时出现，关 Bloom 即消失。
- **原因**：HDR 半浮点缓冲里个别 NaN/超大高光像素（金属/玻璃材质）经 UnrealBloomPass 的降采样模糊核扩散成整块黑区；`OutputPass` 的 ACES 对 NaN 输出 0。
- **做法**：在 GTAO 之后、Bloom 之前插入 `CleanShader` + `ShaderPass`（`cleanPass`）：非有限值或 `>=1e4` 置 0，其余 clamp 到 `[0,24]`。
- **证据**：加入后 `01`–`06` 六张 GPU 截图无黑块，30/30 通过。

## 4. 起步 6 秒后 lateral 漂到 −37 m

- **问题**：按 `sampleRoute` 返回的切线设定起步朝向，骑行几秒后 `hero.s` 不增反偏、横向偏移暴涨。
- **原因**：路线在拐角处用 lat 偏移落点后，最近点可能跳到下一段，切线方向随之突变；`sampleRoute` 还需要额外返回 `s`（此前返回对象漏了 `s`，导致 `hero.s=NaN`）。
- **做法**：`sampleRoute` 返回对象补 `s`；`placeHeroAt(s, lat)` 内用 `routeQuery(city, px, pz)` 回填 `hero.s/lat/heading`（offRoute 时用路线切线）；全页起始里程统一 `START_S=40`。
- **证据**：回归断言「按 W 前进 14 m 时速度 32.4 km/h、lateral 6.9」通过；修复前 6 s 后 lateral −37。

## 5. 骑手手臂举天

- **问题**：通过猜的手调 Euler 旋转手臂骨骼，结果手臂向上或扭曲。
- **原因**：Mixamo 命名骨骼的局部轴与绑定姿态各异，手调不可迁移；模型与手持 holder 的局部坐标变换没对齐。
- **做法**：`characters.js` 改为解析式双骨 IK：目标点转模型局部坐标（`toModel`），握把 `(±0.30,1.07,-0.39)`、脚踏 `(±0.21,0.47,0.0)`，pole 向量外扩；每次 aim 后 `root.updateMatrixWorld(true)`；躯干只留小角度前倾 offsets；用 `rider.holderOffset` 与 `holder.rotation.y=PI` 摆正整车。
- **证据**：`.box-agent-scratch/city-probe/` 侧视截图确认坐姿自然；`riderInfo()` = tris 35114 / skinned 7 / bones 20。

## 6. 行人穿墙/卡住

- **问题**：按固定车道放人，OSM 建筑贴到人行道时会站在建筑里。
- **原因**：OSM 建筑轮廓直接压占人行道，真实人行道宽度不恒定。
- **做法**：`createCityPedestrians` 接 `collides(x,z)` 回调，落点按车道候选 `9.3/9.9/10.5/11.2/8.86` × 两侧尝试，`update` 每步检测碰撞则反向。仍可能在人行道被完全堵死的路段折返（视觉可接受）。
- **证据**：`peopleInfo()` active=10/total=10、9 个模型全部加载；四时段截图行人在位。

## 7. 控制台 404

- **问题**：`city.html` 加载后控制台报 1 条 `Failed to load resource: 404`。
- **原因**：`city.html` 没有 `<link rel="icon">`，浏览器自动请求 `/favicon.ico`。
- **做法**：在 `<head>` 加 `<link rel="icon" href="./icon.svg" type="image/svg+xml">`（与 `index.html` 一致）。
- **证据**：`result.json` / `result-lite.json` summary 均为 `consoleErrors: 0, failedResponses: 0, pageErrors: 0, externalRequests: 0`。

## 8. lite 回归在软件渲染下假失败

- **问题**：`SZDQ_SMOKE_LITE=1` + SwiftShader 下，按墙钟 sleep 3 s 读 `s-40=10.4 < 12` 导致「W 加速」断言失败（GPU 通道为 14.1）。
- **原因**：软件渲染 rAF 掉帧，主循环 `dt` 封顶 0.05 s，模拟时间比墙钟慢，固定墙钟等待不够。
- **做法**：改为 `page.waitForFunction` 按模拟量等待：`s - 40 >= 14`、`|heading - h0| >= 0.12`（超时 lite 90 s/30 s、GPU 12 s/6 s），与帧率无关。
- **证据**：lite 通道 27/27、GPU 30/30，0 错误。

## 9. 其它小坑

- `city_map.js` 的 `addPolyGeometry` 曾把颜色参数 `b` 与顶点循环变量同名，且对常量赋值；已重命名并修复。
- `index.html` 加真实地图入口后经典 `play-smoke.cjs` 仍 67/67（只增 `<a id="btn-city">`，不动任何既有 DOM ID / `window.__play`）。
- PWA：新页面/模块/GLB 必须同步写入 `precache-manifest.json` 并把 `sw.js` 缓存名 `v7→v8`，否则老用户离线拿不到 city 资源。
- CI：`web-play.yml` 的 city 步骤使用 `SZDQ_BROWSER_ARGS=--use-angle=swiftshader,--enable-unsafe-swiftshader` 确保无 GPU runner 有 WebGL 上下文；证据上传路径改为两个目录。

## 证据汇总

- `验收/M0/Web真实地图-角色GI-20261218/`：`result.json`（GPU 30/30，63.1 FPS）、`result-lite.json`（lite 27/27，97 calls/169,768 tris）、`验收报告.md`、12 张截图。
- 调研选型：`调研/Web开放世界-真实地图-角色与GI方案-20261218.md`。
- 回归命令：`node web/checks/city-smoke.cjs`；lite：`$env:SZDQ_SMOKE_LITE='1'; $env:SZDQ_BROWSER_ARGS='--use-angle=swiftshader,--enable-unsafe-swiftshader'; node web/checks/city-smoke.cjs`。