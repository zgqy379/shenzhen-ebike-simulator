# 03 替代方案 · 资产复用 · 性能预算与许可审计（只读）

- 审计范围：经典线（`web/play/index.html` + `src/main.js`，场景来自 `web/showcase/src/world.js` + `sections.js`）与城市线（`web/play/city.html` + `src/city_main.js` + `src/characters.js`）。
- 约束：零预算、不引入付费或新下载素材；本次只做只读审计与方案设计，不改产品代码、不跑浏览器/测试。
- 证据基准：`验收/M0/Web生态与体量-20261220/ecology-review.json`、`验收/M0/Web成品线-五段章节-20261217/result.json`、`验收/M0/Web长局-20261220/long-run-review.json`、`验收/M0/Web模型精度-20261220/baseline-*.log`。

---

## 1. 资产与许可清点

### 1.1 GLB 归属、随包状态与实测体量

| 资产 | 磁盘实测 | 三角面 / 网格 / 骨骼 / 动画 | 运行时归属 | 预缓存 / 随包 | 许可与署名 |
| --- | --- | --- | --- | --- | --- |
| `web/play/assets/antony-lod-man-character-5d85c1.glb` | 600,704 B（≈587 KB） | 35,114 tris / 7 prim / 68 joints / 0 anim / 15 webp 贴图 | 城市线 `characters.js → loadRider()`；经典线 `main.js` 未 import `characters.js`，运行时不加载 | 已列入 `precache-manifest-assets.json`（antony 条目），随包预缓存；vendor 依赖 GLTFLoader / SkeletonUtils / MeshoptDecoder 均已在 `precache-manifest.json` 与 sw.js CORE 内 | CC BY 4.0（Egunoff，Sketchfab 5d85c115…；上游 paprika3D）。`web/play/assets/CREDITS.md` 与 `game/Assets/Models/Characters/CREDITS.md` 双署名；台账 `characters_manifest.json` `license_status=PASS` |
| `web/play/assets/people/*.glb`（9 个：OfficeLady / ItEngineer / SecurityGuard / DeliveryRider / OfficeWorker / Student / GrandmaShopper / FoodCourier / AirTraveller） | 410,388–802,208 B（401–783 KB 口径） | 各 2.1–4.7k tris / 1 prim / 13 bones / 7–29 clip（含 Walk/Run/Idle） | 城市线 `loadPeople()`；城市线行人可视层仍为程序化 InstancedMesh（R7 备注），GLB 仅参与统计与激活 | 9 个全部列入 `precache-manifest-assets.json`，随包预缓存 | CC0 1.0 Universal，无署名义务；来源 Gobkit Free Character Pack |
| `web/showcase/assets/models/scooter_sf3d_8k.glb` | 345,024 B（≈337 KB） | 13,766 tris / 1 prim / 2 jpeg | 经典线 `sections.js → mScooter`（S1/S2/S4 停放车） | 已列入 `precache-manifest-assets.json`（scooter 条目）；Draco 解码器本地化于 `web/showcase/vendor/jsm/libs/draco` | Stability AI Community License；`THIRD_PARTY_NOTICES.md` 已标注 “Powered by Stability AI” 与协议副本 `LICENSE_stability_community.md` |
| `web/showcase/assets/models/delivery_box_sf3d_8k.glb` | 226,372 B（≈221 KB） | 13,688 tris / 1 prim / 2 jpeg | 经典线 `world.js → attachDeliveryBox()`，挂在 hero 货架锚点 | 已列入 `precache-manifest-assets.json`（delivery_box 条目） | 同上 Stability Community License，署名已满足 |
| 未生成：`rider_scooter_sf3d_8k.glb` / `food_cart_sf3d_8k.glb` / `street_tree_sf3d_8k.glb` / `delivery_trike_sf3d_8k.glb` | 不存在于仓库 | — | 程序化兜底（`sections.js` fallback 树/摊车/三轮；`main.js` 451 行 rider_scooter 分支因 `SF3D_AVAILABLE` 不含该名而不发起加载） | 不在 manifest | 受 SF3D 匿名 ZeroGPU 日配额限制待补（见 `资产/图生3D/README.md`） |

### 1.2 复用 Antony 到经典线的改动面

- **GLB 本体**：无需新增文件。模型已在包内、已预缓存、署名与台账齐全；经典线复用不产生新的素材下载与许可义务。
- **代码（最小路径）**：`main.js` 增加 `import { loadRider } from './characters.js'`；`characters.js` 本身已在 sw.js CORE 与 `precache-manifest.json`（core 条目 `src/characters.js`），无需登记新模块；在 `world.js` hero 就位后调用 `loadRider()` 挂到 hero 挂载点，复用城市线既有的 `rider.pose(t, speed, lean, steer)` 姿态框架与 `riderFallback` 胶囊兜底模式。
- **若新增独立 JS 模块文件**（例如 `hero-rider.js`）：必须同步 sw.js CORE 清单与 `precache-manifest.json` 对应 core 条目，并运行 `node web/checks/build-precache.cjs` 重新生成 manifest；缓存版本 sw.js `v12` → `v13`。即使只改既有 `main.js`，建议同样 bump 缓存版本以让客户端拿到新 JS。
- **署名义务**：CC BY 4.0 要求保留作者、来源链接、许可链接与修改说明。Web 版 Antony 未做 simplify/weld（仅 meshopt 解码运行），与城市线同源；复用后不得删除 `web/play/assets/CREDITS.md` 中的 Antony 条目。
- **挂载点风险**：经典线现有程序化 rider（`world.js` 1312 行 `rider` Group，头盔球 + 胶囊四肢）与雨披 / 反光条 / 后视镜锚点绑定在程序化骨架上；换 Antony 后需重挂头盔、雨披、车灯与接触阴影锚点，否则雨披/头盔会脱锚。

### 1.3 可复用的离线脚本与本地工具链

| 脚本 / 工具 | 位置 | 用途与要点 | 对模型精度升级的可复用度 |
| --- | --- | --- | --- |
| `web/tools/fetch-city-route.py` | `web/tools/` | OSRM 路线拉取（城市线路网） | 与模型精度无关 |
| `generate_ebike_detail_v2.py` | `game/Tools/Ebike/` | 程序化生成电鸡 OBJ + 贴图；`--no-textures` 跳过贴图；`manifest_hero_v2.json` 为台账 | 可作为程序化几何/贴图参数参考；产出面向 Unity OBJ，非 Web GLB |
| `generate_art_assets.py` | `game/Tools/Art/` | PIL/numpy 程序化美术资产生成 | 可复用 Canvas/位图纹理思路 |
| `generate_city_hd_textures.py` / `generate_city_shopfronts.py` | `game/Tools/City/` | 立面/招牌 1024 贴图程序化生成 | 同上，贴图层参考 |
| `convert_sf3d_to_unity.py` | `资产/图生3D/` | GLB 缩放 / 居中 / 对齐转换到 Unity（0.53 缩放、底 y、反光条朝向） | 离线坐标对齐参考；无 Web GLB 写出 |
| `export_win_characters.py` | `tools/` | Antony/people GLB → Windows FBX/prefab；`--check` 校验许可字段、GLB 结构、交错 byteStride | 可复用其许可/结构校验思路做 Web 侧断言 |
| `build-precache.cjs` | `web/checks/` | 离线扫描 `precache-manifest-assets.json` 生成 `precache-manifest.json`，补 `src/` 依赖与 vendor 解码库 | 新增模块/素材后必须跑它 |
| gltf-transform / Draco | 历史记录见 `资产/图生3D/README.md` 第 17 行：`@gltf-transform/cli@4.5.1` `gltf-transform draco`（电鸡 774,916→345,024 B，−55.5%；外卖箱 585,440→226,372 B，−61.3%） | 当前环境**未全局安装** gltf-transform / draco；本地 `web/checks` 依赖仅 `playwright-core ^1.55.0` | 离线减面/压缩需 `npx @gltf-transform/cli` 临时拉取；无现成 LOD/批处理脚本 |

**环境实测（只读查询）**：node `v22.23.2`，npx `10.9.8`，Python `3.13.16`；全局 npm 仅 `corepack@0.34.6` + `npm@10.9.8`，无全局 gltf-transform、draco、meshopt 工具；Python 侧未见 glTF 写入/减面库证据。

---

## 2. 性能预算基线（静态推导 + 现有证据，未自跑浏览器）

### 2.1 已记录基线（AMD Radeon(TM) Graphics D3D11，ANGLE）

| 场景 | 视口 | fps | calls | tris | 来源 |
| --- | --- | --- | --- | --- | --- |
| 经典线骑行（runStats） | 1440×810 桌面 | 41.4 | 934 | 614,979 | `Web成品线-五段章节-20261217/result.json` 1857–1860 |
| 经典线骑行（live 复测） | 1440×810 桌面 | 46.2 | 951 | 1,083,385 | 同上 1888–1890 |
| 经典线模拟移动视口 | 844×390 dpr2 | 21.3 | 2,624 | 1,910,565 | 同上 1904–1908 |
| 经典线全量生态 + 自动降级快照 | 1440×810 | 22.25 | 2,654 | 2,326,981 | `Web生态与体量-20261220/ecology-review.json` 483–485（`autoDegraded=true`，`autoDegradedAt=1.4s`） |
| 城市线电影档（断言线） | 桌面 | 阈值 ≥24 | 仅 lite 档断言 calls ≥50 | 阈值 ≥500k | `web/checks/city-smoke.cjs` 216/221 |

**硬阈值（`play-smoke.cjs`）**：`MIN_FPS_DESKTOP = 20`（LITE 跑 8），`MIN_FPS_MOBILE = 12`（LITE 跑 8）。calls / tris 仅写入 `rec.metrics.runStats` 记录，**没有硬上限断言**；但 fps 跌破阈值会判失败。

**渲染链代价**：经典线 GTAO + SSR 反射 + Bloom + 阴影贴图；draw call 与阴影绘制对模型增量敏感，蒙皮骨骼每帧参与 CPU/GPU 骨骼变换。桌面基线 41 fps 距 20 阈值余量约 21 fps；移动基线 21.3 fps 距 12 阈值余量约 9.3 fps，是更紧的约束。

### 2.2 候选方案增量静态估算

> 增量口径：相对经典线桌面骑行基线（calls ≈ 934–951，tris ≈ 0.61M–1.08M）；kb 指包体（GLB 已在包内，包体增量为 0，运行时内存另计）。

| 方案 | 三角面增量 | draw call 增量 | 蒙皮骨骼 | 包体 kb | 预算判断 |
| --- | --- | --- | --- | --- | --- |
| O1 主角骑手换 Antony（hero 单例） | +35,114 | +7（7 prim） | 68（0 内置 clip，姿态程序化驱动） | +0 | 桌面：tris +3–6%、calls 个位数增量，余量内；移动：68 骨骼蒙皮 + 阴影为风险点，需实测 |
| O2a 40 名行人全换 Gobkit GLB | +84k–188k（均值 ≈+120k） | +40（每人 1 prim，非实例化） | 520（40×13），40 个 AnimationMixer | +0 | 桌面 calls 可承受；移动 Mixer 每帧更新 + 骨骼变换开销高，**风险 high**；且与 20 calls / parts 断言直接冲突 |
| O2b 周界 LOD（近景 8–12 GLB，远景程序化实例） | +17k–56k（≈+30k） | +8–12 | 104–156 | +0 | 桌面余量内；移动需对远景暂停 Mixer；风险 med |
| O2c 仅近景 4–6 人 GLB | +8k–28k（≈+15k） | +4–6 | 52–78 | +0 | 桌面/移动均偏保守；风险 low–med |
| O3a 12 辆车流全换 scooter GLB | +165,432（12×13,766） | +12 | 0（静态网格，无骨骼/无轮转动画） | +0 | 桌面 tris +15% 上下；移动叠加 O1/O2 后偏紧；SF3D 单闭合网格不能拆轮（README 已知边界） |
| O3b 近景 4–6 辆 scooter GLB | +55k–83k（≈+69k） | +4–6 | 0 | +0 | 桌面可承受；停放车比例 1.08 与行驶电鸡姿态需调 |
| O4 纯几何分段 / 程序化贴图细化 | 小幅（几何细分，可控） | ≈0（复用现有 InstancedMesh） | 0 | +0 | 两档均在预算内；不解决「胶囊人」造型问题 |
| O5 材质 / 贴图 / 光照补强（CanvasTexture 法线/粗糙度/缝线/反光条/水渍；clearcoat；envMapIntensity；轮廓光/接触阴影） | 0 | 0 | 0 | +0 | 两档均在预算内；现有头盔材质已参照 `clearcoat 0.9 / envMapIntensity 1.8` 做法 |

**叠加判断**：桌面基线余量足以容纳 O1 + O2c + O3b 的组合；移动基线余量紧，O1 蒙皮骨骼与 O2a 的 40 Mixer 不建议同时上。60 fps 桌面目标（非硬阈值）当前基线 41–46 fps 本身未达 60，模型增量只会进一步拉低，不应以「60 fps」作为本轮落地前提。

---

## 3. 自动化断言敏感点：不可破坏项与允许增量

### 3.1 不可破坏项清单（逐条核对源码）

**`web/checks/play-smoke.cjs`**
- 帧率：桌面 `MIN_FPS_DESKTOP=20`、移动 `MIN_FPS_MOBILE=12`；calls/tris 仅记录不设硬上限。
- 错误口径：`consoleErrors` / `pageErrors` / `failedResponses` 必须为 0；GLB 404 或加载失败会记入 `failedResponses`（≥400 响应），退出码非 0。
- 车流：`count===12`；`delivery≥4`、`commuter≥3` 且合计 12；`wrongWay===2`；states 合计 12，枚举 `{cruise, overtake, yield, pullover}`，`cruise≥6`。
- sections：`models.scooter===true`；`rootVisible`；`rootParent==='Scene'`；`counts` 键 5；`visible` 含布尔值。
- **未断言** hero 结构、GLB 加载数量、蒙皮骨骼数。

**`web/checks/ecology-review.cjs`**
- 经典行人：`count===40`；`archetypes` 10 键各 ≥1；`drawCalls===20`；`parts`：`hair===true`、`hat≥12`、`vest≥7`、`scarf≥4`、`shoes===80`、`dogs≥3`、`brooms≥3`。
- 经典车流：`count===12`；`delivery≥4`/`commuter≥3`/和 12；`wrongWay===2`；states 和 12；`cruise≥6`；states 枚举同上。
- 雨伞：`owners===34`，白天不可见。
- 城市线：`people.total===40`；kinds 5 类各 ≥1；`drawCalls===9`；`traffic.count===10`；`delivery===4`/`commuter===6`；`cruise===10`。
- 退出码：`failed===0 && consoleErrors===0 && pageErrors===0 && failedResponses===0`。

**`web/checks/content-visual-review.cjs`**
- 行人：40 / 10 类（每类 ≥3）/ `drawCalls===20` / parts 同上（帽 15、背心 7、红领巾 4、鞋 80、狗 3、扫帚 3）。
- 街景道具 `streetDressing`：`baseProps` bins 21 / hydrants 9 / bikes 36 / bollards 28 / planters 16 / aSigns 14 / benches 9 / cones 15；`totalInstances===427`；`nightMarket.visible===false`；`typhoonPrep.visible===false`。
- 第 5 趟（入夜雷暴）：`leg===5`；夜市 `visible/lit===true`、`stalls===6`、`bulbs===18`、`lights` 全 >0、`steamPoints===30`；台风备防隐藏；HUD `第 5/6 趟`。
- 第 6 趟（台风前）：`leg===6`；`sandbags===34`、`tarps===6`、`fallenBikes===7`、`barriers===8`；夜市隐藏；HUD `第 6/6 趟`。

**`web/checks/city-smoke.cjs`**
- 骑手：`rider.loaded===true`、`tris≥30000`、`skinned≥1`、`bones≥18`。
- 行人：`models.length===9`、`active≥8`、`clips` 含 `walk`/`idle`；每个模型 tris 1500–6000。
- 车流：`traffic.count===10`。
- 性能：电影档 `fps≥24` 且 `tris≥500000`；lite 档 `calls≥50` 且 `tris≥100000`。
- 0 控制台错误 / 0 失败请求。

**`web/checks/long-run-review.cjs`**
- 长局口径：6/6 趟、4800 m、换电 5 次、六愿/见闻录 100 池、存档 bestTimeSec 不改写。
- 场景变体：常驻家具 427（末趟口径 ≥200）；夜市 6 摊 / 18 灯 / 30 蒸汽；台风沙袋 ≥30 / 雨布 6 / 倒伏 7 / 围挡 8；夜市与台风备防不重叠。
- 0 错误 / 0 失败请求。

**`web/checks/iteration-review.cjs`**
- 全部为 UI / 焦点 / 触控热区 / 暂停 / 结算 / 偏航导航断言；无模型计数锁。
- 通用错误口径仍需保持 0。

**`web/checks/audio-review.cjs`**
- 82 项 Ogg Opus 解码失败 0；五层音源锚点/权重/duck 口径；无模型锁；0 failed。

### 3.2 允许的增量字段

- `window.__play.stats()` 现有返回 `fps/calls/tris/renderer/weather/climate/camera/phase/ao/autoDegraded/...`，可**追加**字段（如 `modelInfo`、`bones`、`riderLoaded`），不得改写既有键口径。
- 可新增 `__play.modelInfo()` 暴露 rider / people / traffic 的 `loaded/tris/skinned/bones/models/clips` 统计（参照城市线 `__city.riderInfo()` / `peopleInfo()` 既有模式）。
- **不得改动** `pedestrians.info()` / `traffic.info()` / `streetDressing.info()` 的既有键名与数值口径；若方案 O2a 全换 GLB 导致 `drawCalls===20` 与 parts 部件消失，必须同步评审并修改对应断言口径（本轮不做代码改动，仅标记风险）。

---

## 4. 横向方案评估（不限于换 GLB）

| # | 方案 | 收益（1–5） | 风险 | 工作量 | 证据 / 边界 |
| --- | --- | --- | --- | --- | --- |
| R1 | 复用现有 GLB：Antony 主角单例（O1） | 5 | med：68 骨骼蒙皮开销、头盔/雨披锚点重挂、移动档实测 | M | GLB 已在包内/已预缓存/已署名；城市线 `loadRider` + `pose` + 胶囊兜底可直接参照；Antony 0 内置动画，骑行姿态需程序化驱动 |
| R2 | 复用现有 GLB：行人近景混装 + LOD（O2b/O2c） | 4 | med：Mixer 生命周期、远景暂停动画、部件实例层保留 | M | 9 个 CC0 已预缓存；必须保留程序化实例层承担鞋 80 / 狗 3 / 扫帚 3 / 雨伞与 20 calls 断言；全换 O2a 与断言直接冲突，不建议 |
| R3 | 复用现有 GLB：车流局部 scooter（O3b） | 3 | med：静态车无轮转动画、停放车比例与行驶姿态需调 | M | scooter GLB 1 prim / 13.8k tris；README 已知 SF3D 单闭合网格不能拆轮、绑骨；优先级最低 |
| R4 | 离线程序化细化脚本（Node/Python 生成更精细 GLB 或 JSON 几何参数） | 2 | med–high：环境无 gltf-transform 全局安装、Python 侧无 glTF 写入库证据；成本 M–L | L | 零预算下无新素材渠道；本轮不值得。可作为后续 LOD 减面工具预留，先用 `npx @gltf-transform/cli` 临时拉取 |
| R5 | 材质 / 贴图替代（CanvasTexture 法线/粗糙度/缝线/反光条/水渍；clearcoat；envMapIntensity） | 3 | low：不增 draw call、不碰断言 | S–M | `world.js` 头盔材质已用 `clearcoat 0.9 / clearcoatRoughness 0.14 / envMapIntensity 1.8` 范式；雨夜水渍/反光条可挂现有材质 |
| R6 | 光照 / 相机替代（追尾补光、轮廓光、接触阴影） | 2 | low：仅补光，不解决几何造型 | S | `world.js` 已有 `heroSpot` 聚光 + `heroRim` 轮廓点光 + `heroShadow` 接触阴影；可再压剪影发黑程度，胶囊人造型不变 |
| R7 | 实例化 / 合批技巧 | 2 | low：边界明确 | S–M | 现有行人/道具已是 InstancedMesh；蒙皮 GLB 角色无法实例化（骨骼/逐体动画不同），只有同几何同材质的静态部件可合批；InstancedMesh 加细节不增 call 的边界 = 共享几何 + 共享材质 |

---

## 5. 建议落地清单与验收方案

### 5.1 本轮建议落地（按收益/风险排序，≤4 项）

1. **R5+R6 材质贴图与光照补强（先行，低风险打底）**：经典线 hero / 车流 / 近景行人补 CanvasTexture 法线/缝线/反光条/水渍，调高 clearcoat 与 envMapIntensity，补轮廓光与接触阴影。零新 GLB、零断言风险、工作量 S。
2. **R1 Antony 主角单例复用（经典线 hero 位）**：复用城市线 `loadRider` 与姿态框架，保留程序化 rider 作加载兜底；重挂头盔/雨披/反光条/阴影锚点。GLB 与署名均已就位；桌面预算内，移动档以新检查实测。
3. **R2 近景行人混装 4–6 人 + LOD（保守档）**：仅近景用 Gobkit GLB，远景与部件/雨伞/遮罩维持现有 InstancedMesh；不同步修改 20 calls / parts 断言口径。
4. **R3 车流局部 scooter（可选，本轮可缓）**：仅近景 4–6 辆，接受无轮转动画；比例与姿态调通后再扩。

### 5.2 新增检查 `web/checks/model-precision-review.cjs` 建议断言

- **机位与采集**：1440×810 追尾机位截图；读 `window.__play.stats()`（fps/calls/tris/renderer/autoDegraded）与新增 `__play.modelInfo()`。
- **加载正确性**：0 console error / 0 pageError / 0 failed response；启用的 GLB `loaded===true`，无 404；蒙皮网格就位（`skinned≥1`、`bones` 与资产台账一致）。
- **挂载点**：头盔 / 雨披 / 接触阴影 / 货架锚点存在且跟随 hero（参照城市线 `riderBones()` / `debugPose()` 探针模式）。
- **性能预算**：桌面 fps ≥20（与 play-smoke 同阈值，另记 ≥24 观察线）；calls 相对基线增量 ≤15%，tris 增量 ≤30%；移动视口 fps ≥12；触发自动降级须记录 `autoDegraded` 时间点。
- **回归不破坏**：行人 40/10 类/20 calls/parts、车流 12/2 类/2 逆行、道具 427 件等既有口径在新检查中做只读快照（不复算断言，避免双份口径漂移）。
- **截图**：落盘到 `验收/M0/Web模型精度-20261220/shots/`，命名 `mp-01-hero-rider.png` / `mp-02-near-pedestrians.png` 等。

### 5.3 回归命令顺序与预计耗时（Windows / 本地 Playwright）

1. `node web/checks/build-precache.cjs`（离线重生成 manifest，<5 s；仅当新增模块/素材后需要）
2. `node web/checks/play-smoke.cjs`（经典线冒烟 + 帧率阈值，≈1–2 min）
3. `node web/checks/ecology-review.cjs`（生态计数/状态机，≈3–4 min）
4. `node web/checks/content-visual-review.cjs`（427 道具 + 夜市/台风变体 + 截图，≈5–6 min）
5. `node web/checks/city-smoke.cjs`（城市线骑手/行人/车流/画质档，≈4–5 min）
6. `node web/checks/model-precision-review.cjs`（新增模型精度检查，≈1–2 min）
7. `node web/checks/long-run-review.cjs`（长局 6 趟口径，≈10–15 min）
8. `node web/checks/audio-review.cjs`（音频 82 项解码，≈3–4 min）

> 说明：以上耗时为静态估算，未在本次审计中执行；GPU 实测由主控独占环境完成，本审计不跑浏览器。
