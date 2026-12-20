# 02 · 经典线行人与街景道具模型精度审计（只读）

- 审计对象：Web 经典线/主线 `web/play` 行人 v3 与街景道具层（非城市线）
- 审计日期：2026-12-20
- 审计方式：只读源码 + 验收截图目视，未改任何产品代码、未跑浏览器/测试
- 涉及源码：
  - `web/play/src/pedestrians.js`（40 人 10 类 / 20 个 InstancedMesh）
  - `web/play/src/street_dressing.js`（常驻 427 件家具 + 夜市摊 + 台风备防）
  - `web/play/src/main.js`（`pedestriansInfo` / `streetDressingInfo` / `ecologyInfo`）
  - `web/play/src/characters.js`（`loadPeople` / `createCityPedestrians`，Gobkit CC0 GLB 线索）
  - `web/showcase/src/world.js`（`buildStreetDressing` / `buildLamps`，经典线场景原生道具对照）
  - 断言脚本：`web/checks/ecology-review.cjs`、`content-visual-review.cjs`、`play-smoke.cjs`、`long-run-review.cjs`
- 截图证据：`验收/M0/Web生态与体量-20261220/shots/02-classic-day-walkstreet.png`、`01-classic-rain-umbrellas.png`；`验收/M0/Web内容视觉-20261220/shots/cv-01-行人角色升级-步行街白天.png`、`cv-05-第5趟-夜市摊亮灯.png`、`cv-06-第6趟-台风备防.png`

---

## 0. 断言锁定字段清单（改造前必须先核对）

### 0.1 行人（ecology-review.cjs:86,90,97；content-visual-review.cjs:62；play-smoke.cjs:87）

| 锁定字段 | 断言值 | 来源 |
| --- | --- | --- |
| `count` | `=== 40` | 三处 review/smoke |
| `archetypes` | 10 个键，ecology/smoke 各类 `>=1`，content-visual 各类 `>=3` | ecology-review:86；content-visual:62；play-smoke:87 |
| `drawCalls` | `=== 20`（= `meshes.length`，pedestrians.js:398） | 三处 |
| `parts.hair` | `=== true` | ecology-review:90 |
| `parts.hat` | `>= 12` | 两处 |
| `parts.vest` | `>= 7` | 两处 |
| `parts.scarf` | `>= 4` | 两处 |
| `parts.shoes` | `=== 80`（`count*2`） | 两处 |
| `parts.dogs` | `>= 3` | 两处 |
| `parts.brooms` | `>= 3` | 两处 |
| 雨伞 | 白天 `umbrellaVisible === false`；雨夜 `=== true`；带伞 34/40（`i%7!==0`） | ecology-review:97,117 |

> 口径说明：`info().parts` 由 `items` 过滤器实时统计（pedestrians.js:399），`drawCalls` 直接取 `meshes.length`。**新增一个 InstancedMesh 会同时把 `drawCalls` 顶到 21 并击穿三处断言**；改部件统计口径也会击穿 parts 阈值。

### 0.2 街景道具（content-visual-review.cjs:65,204,223；long-run-review.cjs:272,286）

| 锁定字段 | 断言值 |
| --- | --- |
| `baseProps.bins` | `=== 21` |
| `baseProps.hydrants` | `=== 9` |
| `baseProps.bikes` | `=== 36`（= `bikeFrames.length`，12 簇 × 3 辆） |
| `baseProps.bollards` | `=== 28` |
| `baseProps.planters` | `=== 16` |
| `baseProps.aSigns` | `=== 14` |
| `baseProps.benches` | `=== 9` |
| `baseProps.cones` | `=== 15` |
| `totalInstances` | `=== 427`（hand 公式，street_dressing.js:227） |
| 夜市 `stalls / bulbs / steamPoints` | `6 / 18 / 30`，`lights.every(>0)` |
| 台风 `sandbags / tarps / fallenBikes / barriers` | `34 / 6 / 7 / 8` |
| 互斥 | 夜市可见时台风隐藏，反之亦然 |

**口径核查结论**：
- `baseProps` 全部取自源数组 `length`（street_dressing.js:226），`totalInstances` 是手写累加公式（:227）。在**不新增源数组、不改公式**的前提下，给现有 InstancedMesh 换更细几何、加实例内细节，不会改 `baseProps` 与 `totalInstances`。
- 新增 InstancedMesh 本身不被 `baseProps` 计数，但会增加 draw call；`totalInstances` 公式不会自动包含它，427 断言不被击穿，但性能/绘制预算未评估（见 S 类风险标注）。
- 夜市/台风的计数取自 `stallZ.length`、`bulbs.length`、`steamSeeds.length`、`sandbags.length`、`tarps.length`、`fallenF.length`、`bars.length`（:228-229），**这些数组长度不可动**。

---

## 1. 对抗式精度短板清单

### 1.1 行人几何（pedestrians.js）

| ID | 位置 | 现状参数 | 短板 | 可见度评估 |
| --- | --- | --- | --- | --- |
| P1 | `torsoGeo` :14 | `CapsuleGeometry(0.155, 0.42, 3, 8)` 径向 8、帽段 3 | 肩胸侧面 8 棱，近景可见明显切面；胶囊分段偏低 | 近景 3 / 中景 2 / 远景 1 |
| P2 | `headGeo` :15 | `SphereGeometry(0.115, 10, 8)` 经纬 10×8 | 额头/后脑有棱线；球体为标准圆，无下颌、鼻、耳、面中轮廓 | 近景 3 / 远景 1 |
| P3 | `legGeo` :16、`armGeo` :18 | 腿 `Box(0.115,0.48,0.13)`、臂 `Box(0.085,0.44,0.095)`，整块 Box 绕髋/肩旋转 :292-331 | 腿/臂是直棍，无膝、无肘；大腿小腿同宽、上臂前臂同宽；裤腿盒与鞋盒硬接 | 近景 4 / 中景 3 / 远景 2 |
| P4 | 臂盒末端 :18,316-331 | 无手掌/手指几何 | 手臂末端平切，肤色裸臂与衣袖无区分；看手机/扫地姿态缺少手与工具衔接 | 近景 3 |
| P5 | `eyesGeo` :25,264-267 | 单条 `Box(0.086,0.017,0.012)` 深色横板贴在脸前 | 无眼白/瞳孔/双眼区分；无鼻、耳、下颌；表情为零，侧脸只看到一个平板 | 近景 3 |
| P6 | `hairGeo` :21、`hatGeo` :22 | 头发 `Sphere(0.123,8,6,0,2π,0,0.56)` 半壳；帽 `Cylinder(0.132,0.15,0.085,10)` | 头发仅后上半球壳，无鬓角/发型/发尾；帽为直筒圆柱，无帽檐、盔弧面、分瓣结构 | 近景 3 |
| P7 | `shoeGeo` :26 | `Box(0.128,0.075,0.23)` 长方体 | 无鞋头/鞋底/鞋面区分；鞋与裤腿之间无脚踝过渡 | 近景 3 |
| P8 | 狗 :27-29,350-371 | 身 `Capsule(0.075,0.24,3,6)` 旋 X、头 `Sphere(0.075,8,6)`、尾 `Box(0.03,0.03,0.17)` | 无腿、无耳、无吻部/鼻、尾巴直盒；狗身贴地，远看像三块积木 | 近景 3 / 远景 1 |
| P9 | `broomGeo` :30 | `Box(0.032,0.032,1.35)` 单根细杆 | 无刷头/扎束/竹枝结构；环卫身份实际只靠橙背心 + 橙帽辨认 | 近景 2 |
| P10 | 伞 :64-65 | 伞面 `ConeGeometry(0.62,0.24,8,1,true)` 8 边开口锥；伞杆 `Cylinder(0.013,0.013,0.82,4)` 4 边 | 伞面 8 棱无伞骨/伞顶珠/布面褶皱；半透明 `opacity 0.86`；伞杆 4 边；伞面是光锥无弧度分区 | 雨夜近景 3 / 远景 1 |
| P11 | 头身比例 :246-260 | 成人 `height 0.92–1.04`、kid `0.68–0.79`；头球半径 0.115、躯干胶囊半径 0.155 | 头身比偏大（卡通感）；颈段缺失，头直接落在胶囊躯干上；袖/裤/鞋分色只靠 instanceColor | 近景 2 |

### 1.2 行人材质与光影

| ID | 位置 | 现状 | 短板 | 可见度 |
| --- | --- | --- | --- | --- |
| P12 | 材质 :31-44 | `bodyMat/armMat roughness 0.86`、`headMat 0.75`、`legMat 0.86`；全部 `MeshStandardMaterial`，无 map / normalMap / roughnessMap / AO map；instanceColor 只改固有色 | 布料无褶皱/织物质感，皮肤平涂，鞋/裤/上衣同粗糙度；无贴图细节；近景材质“塑料平涂”感 | 近景 3 / 中景 2 |
| P13 | 投影 :71 | 仅 `torso.castShadow = head.castShadow = true`，腿/臂/鞋/包/帽/背心等其余部件 `castShadow` 保持默认 false | 躯干/头之外不投影；脚底没有接触软影（GTAO 只给环境遮蔽，不给贴地投影）；对照城市线 R8 专用 contact-shadow InstancedMesh（characters.js:274-284），经典线行人近景有“悬空纸片”感 | 近景 4 |
| P14 | 接地影核查 | 地面板 `receiveShadow=true`（main.js:220）；主平行光 2048 阴影罩 ±32m（world.js:1729-1734） | 行人没有椭圆接触影；道具层同样无接触影；雨夜/暗底行人“贴不住地面” | 近景 3 |

### 1.3 行人动画僵硬

| ID | 位置 | 现状 | 短板 | 可见度 |
| --- | --- | --- | --- | --- |
| P15 | 腿部 :292-301 | 整条腿绕髋 `legSwing = sin(sw)*0.13`，大腿小腿一体 | 无膝屈、无脚跟着地/脚尖蹬地；迈步时腿像木板前后摆 | 近景 4 |
| P16 | 手臂 :312-331 | 整条臂绕肩反相摆动；看手机右臂抬到胸前、扫地双臂前伸 | 无肘弯；上臂前臂一体；摆臂只绕肩一个轴 | 近景 3 |
| P17 | 躯干/重心 :234-248 | `bob = |cos(stepPhase)|*0.03` 整体上下浮；停步/张望只转躯干与头 | 无骨盆侧倾、无重心转移、无落脚承重起伏；步态偏“滑行” | 中景 3 |
| P18 | 2D 扁平感 | 背面：头发半壳、后脑空；手臂/腿背面无结构；无面部细节（P5） | 远景行人只剩色块+轮廓；近景盒臂盒腿；背面与侧面信息缺失 | 近景 3 / 远景 2 |

### 1.4 街景家具（street_dressing.js）

| ID | 位置 | 现状参数 | 短板 | 可见度 |
| --- | --- | --- | --- | --- |
| S1 | 垃圾桶 :57-59 | 身 `Cylinder(0.23,0.19,0.72,10)` + 盖 `Cylinder(0.255,0.245,0.075,10)`；instanceColor 绿/蓝；`roughness 0.62` | 无投口/提手/滚轮/分类标识；桶身光面无褶皱；塑料/金属质感不分 | 近景 2 |
| S2 | 消防栓 :61-63 | 主柱 `Cylinder(0.1,0.125,0.54,8)` + 盖帽 `Cylinder(0.13,0.1,0.09,8)`；红 instanceColor | 无侧出口/顶弧盖/底部法兰；8 棱圆柱，近景粗笨；无螺栓/接口细节 | 近景 2 |
| S3 | 共享单车 :80-85 | 轮 `TorusGeometry(0.27,0.035,5,12)`（管 5、环 12）；车架 `Box(0.05,0.1,1.02)` 薄盒；座垫/车把/篮均盒 :83-85 | 无三角车架/前叉/辐条/脚踏；车架是一根竖薄片；轮圈 5 管 12 环，远看实心圈；36 辆重复同一低模 | 中近景 3 |
| S4 | 护柱 :87-91 | 柱 `Cylinder(0.065,0.075,0.72,8)` + 警示环 `Cylinder(0.07,0.07,0.07,8)` | 无柱头/底座/反光套纹理；8 棱；警示环是纯色筒无条纹 | 近景 1 |
| S5 | 花箱 :93-96 | 箱 `Box(0.52,0.56,1.5)`；灌木 `Sphere(0.24,7,5)` | 箱体无木纹/接缝/排水；灌木球 7×5 段，无枝叶层次，土面裸露 | 中景 2 |
| S6 | A 字立牌 :98-102 | 双薄板 `Box(0.5,0.8,0.035)` 斜角 + 贴纸 `Box(0.38,0.16,0.012)` | 无撑腿/边框/铰链；板面纯色无图文内容 | 近景 2 |
| S7 | 长椅 :104-108 | 座 `Box(0.46,0.07,1.5)`、背 `Box(0.07,0.42,1.5)`、双腿盒 :108 | 无板条缝隙/扶手/铸铁腿纹样；木条与铁脚不分材质 | 中景 2 |
| S8 | 雪糕筒 :110-115 | 锥 `Cone(0.17,0.5,8)` + 底 `Box(0.36,0.04,0.36)`；`emissiveIntensity 0.12` | 无反光条纹环/筒身收口；8 棱；夜间自发光偏弱 | 近景 1 |
| S9 | 道具夜间/雨天表现 :36,41-55 | 全部 `castShadow=false`；材质 `roughness 0.55–0.95`，无湿滑法线/反射；仅灯泡/警示环/锥面少量自发光 | 雨夜道具贴地无投影、无湿面反光；暗场景里家具轮廓融入背景（cv-05/cv-06 可见度低） | 夜景 3 |
| S10 | 整体分段 | 圆柱 8–10 段、球 7×5、环 5×12 | 近景低模感明显；与 showcase 原生道具（world.js 垃圾桶/消防栓已用 12 段圆柱 + 半球帽 + 侧接口，:1085-1099）相比精度落后一档 | 近景 2 |

### 1.5 夜市摊与台风备防（street_dressing.js）

| ID | 位置 | 现状 | 短板 | 可见度 |
| --- | --- | --- | --- | --- |
| M1 | 夜市棚布 :131 | `Box(1.55,0.07,2.35)` 平板盒，6 摊同模 | 无斜棚/檐口/波纹/雨棚支架；桌布 `Box(0.75,0.86,1.8)` :134、货品 `Box(0.32,0.13,0.3)` :136 均为盒体；灯球 `Sphere(0.075,8,6)` :137 | 夜朝中景 2 |
| M2 | 蒸汽 :144-147 | 30 个 `PointsMaterial` 圆点，`size 0.26`、`opacity 0.3`、`depthWrite false` | 无体积/升腾扭曲/浓淡变化；雨夜强光/雨幕中几乎不可见（cv-05 截图里蒸汽读不出来） | 夜景 3 |
| M3 | 沙袋 :157 | `Box(0.52,0.17,0.34)` 硬盒 | 无鼓胀/圆角/堆叠缝隙；雨布 `Box(1.15,0.55,1.95)` :160 平板；倒伏单车沿用 S3 低模 :170-172；围挡 `Box` + 条纹盒 + 腿 :176-178 | 台风中景 2 |
| M4 | 夜市照明 :139-142 | 仅 2 盏 `PointLight(0xffb060, 22, 16, 1.8)`；摊面货品无补光 | 雨夜摊位整体昏暗，货品/棚布细节被压黑（cv-05）；灯泡自发光 2.4 但无面光 | 夜景 3 |

### 1.6 GLB 复用可行性（characters.js 实测）

实测 `web/play/assets/people/` 9 个 Gobkit CC0 GLB（node 解析 glTF JSON）：

| 资产 | tris | 骨骼 | 网格 prim | 动画剪辑 |
| --- | --- | --- | --- | --- |
| OfficeWorker | 2176 | 13 | 1 | Idle/Walk/Run + Attack/Death/Hit/Special |
| OfficeLady | 2372 | 13 | 1 | Idle/Walk/Run + Attack/Death/Hit/Special |
| ItEngineer | 2858 | 13 | 1 | 含 Talk/Think/Sit/Point 等 28 段 |
| SecurityGuard | 2820 | 13 | 1 | 含 Salute/Patrol/Radio 等 29 段 |
| DeliveryRider | 2918 | 13 | 1 | Idle/Walk/Run + 战斗段 |
| FoodCourier | 2886 | 13 | 1 | 同上 |
| GrandmaShopper | 2984 | 13 | 1 | Idle/Walk/Run + 战斗段 |
| Student | 2116 | 13 | 1 | Idle/Walk/Run + 战斗段 |
| AirTraveller | 4752 | 13 | 1 | Idle/Walk/Run + 战斗段 |
| 合计 | 约 25.9k tris / 9 文件 / 4.8 MB（4926 KB） | 13 | 1 | Walk/Run/Idle 全员齐备 |

**G1 身份匹配缺口**：9 个名字对应 OfficeLady/ItEngineer/SecurityGuard/DeliveryRider/OfficeWorker/Student/GrandmaShopper/FoodCourier/AirTraveller；经典线 10 类里 **kid、sanitation、dogWalker 无对应模型**；browser/vendor 勉强可由 FoodCourier/OfficeWorker 顶替。
**G2 动作匹配缺口**：GLB 剪辑只有通用 Walk/Run/Idle（外加战斗/社交段），没有扫地挥帚、牵狗小跑、举手机低头、停步看店等专属姿态；雨伞是独立实例化光锥，手不握杆。
**G3 风格风险**：城市线 R7 注释已明确弃用这批 Q 版大头娃娃（characters.js:199「避免 Q 版大头娃娃割裂街景」）；经典线当前是低模写实体，混入大头娃娃风格割裂更明显。
**G4 成本实测估算**：40 人全量替换 → draw call 20 → 40（每人 1 SkinnedMesh）；40 个 `AnimationMixer` 每帧跑 13 骨骼 CPU 蒙皮更新；tris +约 116k（40 × 平均 2.9k）；资产 4.8MB 已在 `web/play/assets/people/`，无需拷贝目录，但全量加载会把 9 个 GLB 全部拉进内存。

---

## 2. 不改 drawCalls=20 / parts 口径 / 427 计数的低风险高收益提升

### 2.1 可直接做（断言零风险，不新增 mesh）

1. **四肢几何升级（P3/P15/P16）**：腿/臂 Box 换成 `CapsuleGeometry`（大腿+小腿两段可在同一 InstancedMesh 内用更细的分段胶囊近似），几何替换不改 mesh 数量；姿态解算里补膝角/肘角（膝屈 = 迈步反相分量，肘屈 = 摆臂分量）。**drawCalls +0、parts 不动、427 不动**。
2. **头/躯干分段提升（P1/P2）**：胶囊 3,8 → 5,12；球体 10,8 → 14,10；在现有球体几何上做顶点形变（收下颌、加耳凸），不新增 mesh。**drawCalls +0**。
3. **头脸小补全（P5/P6/P7）**：耳/下颌并入现有头球几何；鞋盒拆成鞋头+鞋底+鞋面仍可复用现有 `shoes` InstancedMesh（几何合并）；头发壳加鬓角。**不新增 mesh、不改 parts**。
4. **材质微表面（P12）**：运行时 `CanvasTexture` 生成粗糙度/法线微噪（城市线接地影同款 canvas 方案，characters.js:275-280），按材质桶套用；instanceColor 把上衣/裤/鞋分色（现有腿/臂/鞋已分色，可再补袖/裤区分）。**包体 KB +0**（贴图运行时生成）。
5. **道具几何换细（S3/S5/S8）**：轮圈 Torus 5,12 → 8,18；灌木球 7,5 → 10,7；锥/柱分段上调；全部在现有 InstancedMesh 内换几何，**baseProps/totalInstances 不变**。
6. **夜间可见度（S9/M2/M4）**：抬高蒸汽 opacity 与粒子尺寸层次；夜市补 1–2 盏低强度点光（不新增实列断言字段）；道具材质加轻微 wetness 反射参数；**不新增投影 mesh**。

### 2.2 需要同步断言（中风险，必须保持原检查条数不变）

1. **行人接地影（P13/P14）**：复刻城市线 R8 方案，新增 1 个 contact-shadow InstancedMesh（椭圆软影 CanvasTexture，40 实例，平面 2  tris/人）。
   - 影响：`meshes.length` 20 → 21，`drawCalls` 断言 20 → 21（三处脚本同步）；parts 统计口径不变。
   - 风险：**med**；必须同步 ecology-review:86、content-visual:62、play-smoke:87 三处 `drawCalls` 期望值，检查条数不增。
   - 成本：tris +约 80、drawCalls +1、kb +0。
2. **道具接触影/细节 mesh**：若给垃圾桶/单车/长椅加独立细节 InstancedMesh，`baseProps` 不被击穿但 draw call 上升；427 公式不含新 mesh。**断言不锁但绘制预算未评估，风险 med**，建议先在性能探针（play-perf-probe）里核对 tris/calls。

### 2.3 不建议在 M0 阶段做

- 整套手绘 PBR 法线/粗糙度贴图（工作量 L，收益滞后）；
- 道具拆成高模 GLB 替换（资产版权/包体/加载链路新风险）；
- 为 40 人做骨骼蒙皮重定向（见第 3 节结论）。

---

## 3. Gobkit GLB 行人复用结论

**明确推荐：不推荐全量替换 40 名经典线行人；也不建议在 M0 把 GLB 引入经典线。**

理由：
1. **成本击穿性能预算**：draw call 20→40、40 个 mixer 每帧骨骼 CPU、tris +约 116k；经典线当前 40 人整体 tris 估算仅约 24–26k（不含雨具），替换后行人曲面量翻近 5 倍。
2. **风格冲突**：Q 版大头已被城市线 R7 否掉一次；经典线低模写实场景里更突兀。
3. **身份/动作覆盖不全**：缺 kid/sanitation/dogWalker；无扫地/牵狗/看手机姿态；雨伞与手部不衔接。
4. **断言改造面大**：`drawCalls===20`、parts 阈值、40 人队列全部要同步；状态机（walk/pause/browse/phone/vendor）与 GLB 剪辑需要一层映射适配。

**唯一可考虑的边角用法（仍需评估）**：若后续要做 2–3 个近景主角级行人（如店门口驻足者），可单独加载 1–2 个尺寸修正后的 GLB 点缀，其余 37–38 人仍走实例化盒子；即便如此也要先同步 `drawCalls` 断言、验证 mixer 帧开销，并接受 Q 版与低模混排的风格折中。当前阶段建议**搁置**。

---

## 4. 街景道具改造空间核查

### 4.1 不改实例计数的前提下能做什么

- **几何细分**：现有 InstancedMesh 内换更细几何（轮圈/柱/球/锥），`baseProps` 与 `totalInstances` 公式不动，427 保持。
- **材质/轮廓**：材质桶内补粗糙度/金属度/法线微噪；instanceColor 加层次；凳/桶/牌的边框与主体可在同 mesh 几何内合并。
- **夜间发光**：灯泡/警示环/锥面自发光强度可上调；摊位补光不影响 `lights` 数组长度（断言只校验 `every(>0)`）。
- **夜市/台风细化**：沙袋圆角鼓胀、雨布褶皱、倒伏单车车架细节，都在现有 InstancedMesh 几何内完成；蒸汽粒子数 30 不可加（断言锁 `steamPoints===30`），只能调材质/尺寸/运动曲线。

### 4.2 被锁死、不能动的

- 8 类家具源数组长度（21/9/36/28/16/14/9/15）与 `totalInstances===427` 公式；
- 夜市 6 摊 / 18 灯 / 30 蒸汽；台风 34 袋 / 6 布 / 7 车 / 8 围挡；
- 夜市与台风互斥可见性。

### 4.3 值得细化的优先级

夜市摊 > 台风备防 > 常驻家具：夜市是第 5 趟章节截图主体，当前雨夜偏暗、蒸汽不可读；台风沙袋/雨布/倒伏车是第 6 趟截图主体，硬盒感最强；常驻家具在 800m 骑行中以中远景为主，几何细分收益靠后。

---

## 5. 推荐改法 Top 5

| 排名 | ID | 改法 | 收益 | 可见度 | 工作量 | 风险 | tris 增量 | drawCalls | kb 增量 | 断言风险 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | P3+P15+P16 | 四肢 Box → 胶囊四肢（同 InstancedMesh 换几何），补膝/肘角驱动 | 4 | 4 | M | low | +约 7.6k | +0 | +0 | 无 |
| 2 | P13+P14 | 新增 1 个行人接地影 InstancedMesh（城市线同款椭圆软影） | 4 | 4 | S | med | +约 80 | +1 | +0 | **需同步三处 drawCalls 20→21** |
| 3 | P1+P2 | 头/躯干分段提升 + 头脸轮廓形变（耳/下颌并入现有几何） | 3 | 3 | M | low | +约 12k | +0 | +0 | 无 |
| 4 | P12 | 运行时 CanvasTexture 微表面（粗糙度/法线噪）+ 衣/裤/鞋分色细化 | 3 | 3 | S | low | +0 | +0 | +0 | 无 |
| 5 | S3 | 共享单车轮圈/车架/座把细节升级（同 InstancedMesh 换几何，轮圈分段 5,12→8,18） | 3 | 3 | M | low | +约 12k | +0 | +0 | 无（计数不变） |

备选：P10 伞面（8 边 → 12 边、加伞骨/顶珠）、M2 蒸汽层次与 M4 夜市补光、S1/S2 桶/栓细节。

### 5.1 验收断言建议（保持原检查条数不变）

- 同步类：若落地接地影，三处 `drawCalls` 期望值 20→21，其余 parts/计数断言原样保留。
- 新增可选探针（不计入现有 20/9/70 断言）：行人 tris 上限、道具 tris 上限、接触影 mesh 存在性、夜市蒸汽 opacity 下限。
- 回归口径：改造后重跑 ecology-review（20 项）、content-visual-review（9 项）、play-smoke（70 项）、long-run-review，确认计数与互斥语义不变。

### 5.2 1440×810 截图机位建议（沿用现有脚本流程）

| 用途 | 机位/操作 | 验证点 |
| --- | --- | --- |
| 行人近景（白天） | 沿用 cv-01 流程：拍照模式，`teleport(-566,-6.9)`，左人行道挑 dogWalker/sanitation/kid，相机 2.4–3.2m 回看，el 0.05 | 四肢胶囊/膝肘、鞋分件、头脸轮廓、接地影 |
| 行人中景（白天） | `teleport(-566,-7.15)` 步行街平视，1440×810 | 队列头身比、道具密度、家具轮廓 |
| 雨夜伞 | `teleport(-470,-7.15)`，`night-rain` | 伞面/伞杆、雨天接地影、行人队列 |
| 夜市摊 | 第 5 趟，`teleport(-581,-6.9)`，机位右偏 1–2m 正对摊位 | 暖灯/蒸汽/棚布/货品照明 |
| 台风备防 | 第 6 趟，`teleport(-132,-7.15)` | 沙袋/雨布/倒伏车/围挡 |
| 对照 | 白天同机位各拍一组，便于改造前后对比 | — |

---

## 附：被否决的思路

- **40 人全量换 Gobkit GLB**：draw call/mixer/曲面量成本与 Q 版风格双风险，身份动作覆盖不全（见第 3 节）。
- **给每件道具新增独立细节 InstancedMesh**：不被 427 断言锁但 draw call 线性增长，性能预算未评估，M0 阶段不做。
- **手绘整套 PBR 贴图**：工作量 L，M0 收益低，延后。
- **引入外部写实 GLB 资产包替换行人/道具**：版权、包体、加载链路新风险，不在本次范围。
