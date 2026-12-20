# 01 · 主角电鸡 / 骑手 / 推行步行者 / 外卖箱 / AI 车流 / 远景车 / 来车 · 模型精度审计（经典 Web 线）

- 审计日期：2026-12-20
- 审计范围：Web 经典线 / 主线（`web/play/src/main.js` + `web/showcase/src/world.js`），不含城市线（`web/play/src/city_main.js`、`characters.js` 城市段仅作为已验证的复用模板参照）。
- 审计方式：只读源码与既有验收截图/日志，不改产品代码、不跑浏览器与测试。
- 零预算约束：不引入任何新下载素材；改进只能复用现有 GLB、程序化几何、材质/贴图/光照。
- 坐标系基准：电鸡车头朝 **-Z**；车把 y≈1.07 / z≈-0.41（world.js:1270），踏板 y≈0.375（1249），座垫 y≈0.785 / z≈0.28–0.68（1254–1255）。

## 0. 既有资产与基线事实

| 资产 | 位置 | 体量 | 许可/说明 |
|---|---|---|---|
| Antony LOD Man（蒙皮 GLB） | `web/play/assets/antony-lod-man-character-5d85c1.glb` | 实测 600,704 B ≈ 587 KB；35,114 tris；7 primitives；68 joints（IK 映射 21 根骨）；无自带动画剪辑 | CC BY 4.0（CREDITS.md:3），城市线 `loadRider` 已接入（characters.js:21–165） |
| 电鸡 SF3D GLB | `web/showcase/assets/models/scooter_sf3d_8k.glb` | 实测 345,024 B ≈ 337 KB；13,766 tris；1 primitive；无骑手 | 仅作街景停放家具（sections.js:451/511/513/688/689），**未挂到主角 hero** |
| 外卖箱 SF3D GLB | `web/showcase/assets/models/delivery_box_sf3d_8k.glb` | 实测 226,372 B ≈ 221 KB；Draco 压缩 | hero 挂点复用（world.js:1417–1456） |
| Gobkit CC0 行人 | `web/play/assets/people/*.glb`（9 个） | 2–3k tris / 1 prim / 13 bones，带 Walk/Run/Idle 动画 | 城市线；经典线未用；Q 版大头历史已弃用（characters.js:199 注释） |

SW 离线缓存现状：`antony-…glb` 已在 `precache-manifest-assets.json:23` 后台预热清单；`characters.js` 已在 `sw.js:30` CORE 列表。经典线若复用 `loadRider`，**无需新增 SW 预缓存条目、无需新增 JS 模块**（复用现有 `characters.js` 导出）。

既有自动化断言基线（不得回归）：
- content-visual-review：`heroFx.info()` 中 poncho / spray / lamp / brake / bolt 可见性（baseline-content-visual-review.log:6–9）；
- ecology / play-smoke：车流 `count=12`、`kinds` 2 类、`wrongWay=2`、状态机 `cruise/overtake/pullover/yield`（ecology-review.json:40–53, 110–127）；行人 40 / 10 类 / 20 draw call；自动降档 AO 阶梯（ecology-review.json:132–151）；
- iteration-review：触屏界面，与模型几何无关，不受影响。

## 1. 逐部件对抗式短板清单

可见度分级：5 = 三视角/雨夜白天都醒目；1 = 仅极近景或夜间灯光下可辨。视角缩写：追尾（chase）、第一人称（first）、电影侧拍（cine-side）。

### 1.1 坐姿骑手（hero procedural rider，world.js:1311–1371）

| ID | 位置/现状 | 短板 | 可见度 | 三视角 / 天气 |
|---|---|---|---|---|
| H1 | world.js:1314 `capsuleBetween([0,0.9,0.27],[0,1.27,0.1],0.165,…)` | 躯干是一根直筒胶囊：无胸/腰/骨盆分段、无肩宽落差、无腰线；侧面看为“胶囊人” | 4 | 追尾白天明显；侧拍轮廓死板；雨夜逆光成黑筒 |
| H2 | world.js:1337–1340 手臂两段胶囊；1344–1345 腿两段胶囊；1340 手套单胶囊；1346–1347 靴方块 | 四肢无肘/腕/膝/踝塑形；手为闭拢胶囊无手指；鞋为立方体；裤腿与外套同色分段少 | 3 | 追尾中景可见；第一人称只看到手臂/手套；侧拍关节线生硬 |
| H3 | world.js:1351–1352 头盔球 26×18；1357 面罩缩放球；1360 下巴胶囊 | 盔体为整球+贴片：无气流盔型、无盔体接缝/开孔、无镜片包覆；与胶囊躯干拼成“球头”比例 | 4 | 追尾/侧拍白天醒目；雨夜盔面糊成一团亮斑 |
| H4 | world.js:1350 颈圆柱；全盔不露脸 | 面/耳/鼻缺失；颈圆柱与盔下沿之间存在穿帮缝隙；无面部朝向随动 | 2 | 第一人称近距离可见；追尾不易察觉 |
| H5 | 对比城市线 characters.js:124–150 `pose(t, speedNorm, lean, steer)` | 经典线骑手除固定前倾外，无随速度/转向/倾斜的躯干摆动、无头部随动；`syncHero`（main.js:1009–1038）只转整车组，骑手自身无次级姿态 | 3 | 侧拍电影镜头最明显；追尾次之；静止帧不暴露 |

### 1.2 推行步行者（hero walker，world.js:1376–1406）

| ID | 位置/现状 | 短板 | 可见度 | 三视角 / 天气 |
|---|---|---|---|---|
| H6 | world.js:1379 躯干胶囊；1383 头盔球；1388–1389 右臂两段胶囊 | 与坐姿骑手同款胶囊/球盔问题；扶把的手为硬编码两段折线（1388–1389 固定坐标），不是 IK；无手部握把形变 | 4 | 步行街 S4 推行时追尾正对主角；白天截图 02-classic-day-walkstreet 已见“蓝胶囊+球头” |
| H7 | world.js:1393–1396 左臂摆臂组；1398–1405 髋-膝组；1403 靴方块 | 无骨盆转动/重心起伏；腿仅髋膝两段，靴方块；左臂独立摆动而右臂扶把，肩线不对称 | 3 | 侧拍可见；追尾中景尚可 |

### 1.3 电鸡车身（buildScooter，world.js:1203–1415）

| ID | 部件 / 行号 | 现状几何 / 材质参数 | 短板 | 可见度 |
|---|---|---|---|---|
| H8 | 前盾/后壳 1242–1243；`extrudeZY` 102–112（bevel 0.03、curveSegments 4、steps 1） | ZY 折线轮廓挤出，侧面为折线折角 | 无过渡曲面、无筋条/凹槽/型面转折；近看是“纸板壳” | 3 |
| H9 | 车轮 `buildWheel` 1185–1201；轮胎 Torus 14×30（1187）；轮辋圆柱 20 段（1189）；5 根扁条辐条（1195–1199） | 轮胎无胎纹；轮辋无车削断面/内凹；无轮毂电机鼓包；辐条为 0.036×宽扁盒 | 4 | 追尾白天近景、侧拍轮组；雨夜湿地面反光下轮辋发黑 |
| H10 | 后减震 1237 `cylinderBetween` 细圆柱 r0.025 | 无弹簧圈/阻尼筒/防尘套；两根细杆 | 2 | 侧拍后轮上方；中景不明显 |
| H11 | 后视镜 1276–1280：杆 0.012 圆柱、壳 cyl 16 段、镜片 Circle 16 段 | 镜面为平面圆，无弧形玻璃；外壳无包覆造型；镜壳与杆之间空隙 | 3 | 追尾/侧拍；第一人称可见镜片小圆 |
| H12 | 风挡 1288–1289 Plane 4×2 段；材质 1221 烟灰透明 opacity 0.42 | 平板无曲面；仅两侧立管 1290–1292 与上横杆 1292，无胶条压边；边缘单薄 | 3 | 侧拍/第一人称；雨夜风挡反射弱 |
| H13 | 大灯 1294–1297：缩放球 18×12 + Torus 8×20 环 | 缺灯碗/灯壳/透镜分层；球体与前盾之间有缝隙；转向灯为小缩放球 1300，无灯罩灯座 | 3 | 追尾正前、夜间大灯亮时；白天灯壳层次薄 |
| H14 | 仪表 1283–1286：盒 Box + 屏幕 Plane，`mats.screen` 纯色 MeshBasic 0.16/0.75/0.95 | 屏幕为纯色片，无表盘/指针/图标/车速刻度；盒体无仪表罩 | 3 | 第一人称最明显；追尾次之 |
| H15 | 尾灯 1304 Box；牌照 1306–1307 Plane+`makePlateTex`；反光片 1309 | 尾灯无灯腔/灯罩分层；牌照无框/螺栓；后反光片为小盒 | 2 | 追尾夜间；白天弱 |
| H16 | 货架 1257–1264 扁条 Box 拼焊；座垫 1254–1255 两方块 | 货架无捆扎点/边网；座垫无线缝/皮革/海绵压线；前后座垫为两个硬盒 | 3 | 侧拍、追尾中景 |
| H17 | 踏板 1249 Box + 侧板 1250 | 无防滑橡胶脚垫/颗粒纹理；脚踏平面光秃 | 2 | 第一人称脚边；侧拍弱 |
| H18 | 转向灯 1300 小 Sphere 10×8 | 无灯罩、无灯座、无琥珀色灯壳分层 | 2 | 白天弱；夜间点亮后可读 |

### 1.4 外卖箱（attachDeliveryBox，world.js:1417–1456）

| ID | 位置/现状 | 短板 | 可见度 |
|---|---|---|---|
| H19 | GLB `delivery_box_sf3d_8k.glb`，Draco；scale 0.62、rotY π、Box3 居中（1438–1445）；挂点 anchor 1409–1410 y0.765/z0.7；失败回退黑盒 1452 | 无绑带/反光条/箱盖缝隙/开合棱线程序化补充；箱身与货架之间无固定件；回退盒为纯黑方块无标识 | 3 | 追尾中景；侧拍次之；雨夜箱身偏暗 |

### 1.5 AI 车流（traffic.js:10–113，经典线 12 辆）

| ID | 位置/现状 | 短板 | 可见度 |
|---|---|---|---|
| H20 | 车体 Box 0.36×0.3×1.18（78）；踏板/立柱/挡板 Box（79–81）；轮 Cylinder 10 段（23,86） | 车壳为单盒无曲面；轮无辐条/胎纹；无前叉/后货架/减震可见；整体低模 | 4 | 会车/超车并排时距离 1–3 m，侧拍最明显；追尾中景 |
| H21 | 骑手：躯干胶囊 97、头球 99、帽檐圆柱 100、面罩盒 101、手臂单圆柱 104、大腿/小腿圆柱 106–107、鞋盒 108 | 无手套/头盔包覆/面部；与主角骑手同款精度，但出现频率更高（12 辆） | 3 | 并排侧拍；第一人称错车 |
| H22 | 外卖箱 92–94：盒+盖+反光条 | 无品牌色块/开合缝/箱盖棱线 | 2 | 中景 |
| H23 | 共享几何 18–42；共享/缓存材质 45–55 | 几何全共享以控 draw call；任何升级必须保持“一份几何 + 多色材质”，否则 draw call 随 12 辆膨胀 | —（约束项） |

### 1.6 远景电鸡（buildDistantScooter，world.js:1461–1473）

| ID | 位置/现状 | 短板 | 可见度 |
|---|---|---|---|
| H24 | 车身盒 0.42×0.5×1.25；骑手胶囊 0.16×0.55；球盔；尾箱；尾灯盒 + 光晕 sprite 1466–1471 | 无车轮/车把/风挡/减震；20–40 m 可读为电鸡，近景会车时糊成“盒+胶囊” | 2 | 远景追尾；雨夜仅靠尾灯 sprite 识别 |

### 1.7 来车 / 轿车（buildCar，world.js:1475–1613）

| ID | 位置/现状 | 短板 | 可见度 |
|---|---|---|---|
| H25 | 挤出三厢轮廓 1498–1524（带轮拱切口）；座舱玻璃 1527；车顶 1528；A/B/C 柱 1530–1532；腰线镀铬 1533；门缝/把手 1536–1539；后视镜 1543–1544；鲨鱼鳍 1547；四轮 buildWheel 1551；格栅/镀铬条/蓝牌 1555–1561；双投影透镜 1573–1577；尾灯长条盒 1584；后杠/后牌 1591–1593；头灯锥 ShaderMaterial + SpotLight 1596–1610 | 轿车本体是当前精度最高部件；残余短板：车轮仍是低分段 buildWheel；车门窗为整面玻璃盒无窗框细分；透镜球体偏小；尾灯为长条盒无灯腔 | 2–3 | 迎面电影镜头；追尾跟车；雨夜灯组可读 |
| H26 | 远景电鸡仅 1 辆（1769）、来车轿车仅 1 辆（1773），固定在 z≈-42/-44 | 车流纵深只有 2 个静态远景个体；经典线 12 辆二轮之外无四轮车队 | 2 | 远景 |

### 1.8 跨部件：材质与光照

| ID | 位置/现状 | 短板 | 可见度 |
|---|---|---|---|
| H27 | `plastic` 0x0d0f12（1208）、`rubber` 0x08090a（1210）、`seat` 0x111214（1209）、`pants` 0x1a1e25（1216） | 深色件去死黑不足；雨夜/逆光下骑手裤腿、轮胎、座垫易糊成剪影。城市线已有同款提亮（city_main.js:1189–1197，color lerp 0.14），经典线未移植 | 3 | 雨夜追尾/侧拍；白天弱 |
| H28 | heroRim 1762 / heroFill 1765，初始 intensity 0，由 preset 驱动（1869–1870） | 轮廓光/前侧补光在雨夜强度依赖 preset；主角肩线、盔沿、箱边缺乏稳定冷轮廓；heroSpot 1753 为主光 | 3 | 雨夜侧拍/电影镜头 |

## 2. 重点方案评估：Antony 蒙皮 GLB + IK 替换经典线坐姿骑手

### 2.1 已验证的复用模板（城市线）

`characters.js:21–165 loadRider` 已在城市线跑通：GLB → Box3 归一化到 1.78 m（27–31）→ 提取 21 根命名骨（44–58）→ 双骨解析 IK 解肩/肘、髋/膝（99–123）→ `pose(t, speedNorm, lean, steer)` 驱动躯干前倾/呼吸 bob/头随动（124–150）。挂载方式见 `city_main.js:1187–1203`：`heroRoot.add(rider.holder)`，holder 位置取 `holderOffset`，`rotation.y = π`（模型面向 +Z，车头朝 -Z），`rotation.order = 'YXZ'`；失败回退胶囊 `riderFallback`（1185–1186, 1203）。

### 2.2 坐标系 / 身高 / IK 目标匹配

- 模型坐标系：身高 1.78 m、脚底 y=0、面向 +Z；classic 电鸡车头 -Z，因此 holder 必须 `rotation.y = π`（同城市线 1200）。
- 身高缩放：城市线归一化 1.78 m；classic 座垫 y0.785（1254），骑手髋部应坐于座垫上方 ≈0.80–0.85，头顶约 1.55–1.60。现有 procedural 骑手头盔顶 y≈1.662（1355）。建议 Antony holder 整体缩放 0.92–0.97 后对位，使髋部落座垫、头不超高风挡顶（风挡顶 y≈1.415，1292）。
- 手 → 车把：城市线 IK 目标 `(±0.30, 1.07, -0.39)`（characters.js:71–72）；classic 车把 y≈1.07 / z≈-0.41（world.js:1270）。横向 ±0.30 对车把 ±0.31（1270），高度一致，z 差 0.02 m，**基本匹配，可保留**。
- 脚 → 踏板：城市线脚目标 `(±0.21, 0.47, 0.0)`（73–74）；classic 踏板 y≈0.375（1249）。**脚目标偏高 0.095 m，会出现脚悬在踏板上方的穿帮**，必须把脚 IK 目标 y 改到 ≈0.375、z 对齐踏板前缘；小腿倾角相应重算。
- 髋/座垫：Antony 髋骨落地 0.07 偏移（characters.js:82 `rootShift.y=-0.07`）需按 classic 座垫高度复核。

### 2.3 头盔去留与挂接

Antony 为裸头（头发/头骨），不含头盔。两条路：
1. **保留现有 procedural 头盔**（world.js:1351–1370 盔体/面罩/下巴/通风口/胶条）作为独立子组，挂到 `mixamorig_Head_0` 骨（characters.js:46 已映射 `head`），随头骨转动；按 Antony 头型重新缩放/下移（现有头盔是按胶囊人头径 0.168 做的）。优点：保留全盔合规形象与反光饰条；风险：盔骨随动接缝需微调。
2. 不戴盔：放弃合规头盔形象，不可取（R12 戴好头盔事件、画面一致性都依赖头盔）。

### 2.4 第一人称 / 推行切换 / 倾斜

- **第一人称**：沿用 `syncHero`（main.js:1021）`u.rider.visible = !firstPerson && !pushing`；Antony holder 整组随 `u.rider` 隐藏，不需要逐骨剔除。注意城市线 `riderFallback` 只在加载失败时显示，第一人称下同样隐藏。
- **推行（walker）**：Antony 现有 `pose` 只支持骑行坐姿；推行步行者**仍保留 procedural walker**（H6/H7 另案细化），不要在本轮把 Antony 压成站姿。若后续要 Antony 走姿，需另建站立/迈步姿态与扶把 IK，属独立 M/L 项。
- **倾斜 lean**：城市线 `rider.holder.rotation.z = -hero.lean * 0.42`（city_main.js:914）；classic `syncHero` 只转整车组（main.js:1012）。移植时对 holder 加同款 lean 副转角（0.35–0.45 系数），躯干/头骨再由 `pose(lean, steer)` 叠加，避免骑手与车身相对侧滑。
- **随动**：把城市线 `pose(t, speedNorm, lean, steer)` 接入 classic 主循环；bob/头随动/脊柱侧弯随速度与转向更新。

### 2.5 加载失败回退 / 依赖 / SW

- 回退：保留现有 procedural 骑手组作为 `riderFallback`（与 city_main.js:1185–1186 同构），`loadRider` reject 时显示；hero_fx 雨披挂点仍挂在 fallback/rider 组上。
- JS 模块：`loadRider` 从 `characters.js` 导出，classic `main.js` 增加一行 import 即可；**不新增模块**。
- SW：Antony GLB 已在预热清单（precache-manifest-assets.json:23），`characters.js` 已在 CORE（sw.js:30）；**无需改 sw.js**。
- 性能：仅主角 1 个蒙皮实例 +7 primitives draw call；35,114 tris；不克隆给车流。
- hero_fx 兼容：雨披 `ponchoRider` 仍 `rider.add(...)`（hero_fx.js:42–43），兜帽位置 y1.56（27）按新头位复核；水雾/刹车/车灯/闪电与骑手几何无关，断言不受影响。

### 2.6 风险点

- 头/盔穿帮：Antony 颈长与盔下沿缝隙需首轮截图复核；
- 脚/踏板悬浮：IK 目标未对齐前禁止合入；
- 姿态僵硬：`pose` 未接入时躯干不随动，观感与现状差异不大；
- 离线：GLB 已预热，但首次安装未预热完成时走 fallback 路径。

## 3. 备选方案与收益/成本评估

评分：收益 1–5（5 最高），可见度 1–5（5 三视角常显），工作量 S/M/L，风险 low/med/high。

| 方案 | 收益 | 可见度 | 工作量 | 风险 | tris / draw call / KB 增量 | 断言风险 |
|---|---|---|---|---|---|---|
| A. Antony 骑手 GLB 替换（§2） | 5 | 5 | M | med | +35,114 tris；+7 dc；+0 KB（已随包） | 低：`u.rider`/`u.walker` 语义保留；heroFx.info 接口不变；车流 12/2/2 不受影响 |
| B. 离线程序化细化：高分段 Torus/Cylinder、LatheGeometry 轮辋、TubeGeometry 减震弹簧/线束、CanvasTexture 缝线/胎纹/脚垫 | 3 | 3 | M | low | +3k–6k tris；+0–3 dc；+0 KB | 低：纯几何/材质；不碰状态机与计数 |
| C. 材质/PBR 补强：clearcoat 复核、粗糙度/金属度过渡、深色件去死黑、座垫/胎面 Canvas 纹理、轮廓光/前侧补光稳定化 | 4 | 4 | S | low | 0 tris；0 dc；0 KB | 低：不改网格；heroFx 灯光断言不受影响 |
| D. AI 车流复用精致化：共享高分段轮辋 + 前叉 + 货架 + 手套/头盔片（保持一份几何多色材质） | 3 | 3 | S | low | 共享几何 +~1.5k tris；dc 0（不随辆数增）；+0 KB | 低-中：必须保持 `trafficInfo().count=12 / kinds=2 / wrongWay=2 / states` 不变；几何引用共享断言 |
| E. 车流复用 scooter_sf3d GLB（13.7k tris 静态电鸡） | 2 | 3 | M | med | 13.7k tris×12 实例化；dc 随 primitive 增；+0 KB | 中：GLB 朝向/归一化未知，穿帮风险；车流状态机不变但网格挂接需调试 |
| F. 每辆车流克隆 Antony 骑手 | 2 | 3 | M | high | 35k×12≈420k tris；12 套蒙皮；dc 翻倍 | 高：帧率/内存；ecology 自动降档基线（tris≈2.33M）易被突破 |
| G. 远景电鸡/来车换 GLB | 1 | 2 | S | low | 视 GLB 而定 | 低：距离远，收益低 |
| H. 接入 people/*.glb 做经典线推行者 | 2 | 3 | M | med | 2–3k tris/人 + Mixer 开销 | 中：Q 版大头历史已弃用；动画 mixer 额外接入 |

## 4. 推荐排序（先高收益低风险）

1. **C 材质/光照/死黑提亮**（S / low）：先把深色件明度、clearcoat、轮廓光补起来，风险最低、对雨夜观感提升直接。
2. **A Antony 骑手 GLB 替换**（M / med）：主角精度最大缺口，复用城市线已验证链路；必须先对齐脚-踏板 IK 与盔-头骨挂接，保留 fallback。
3. **B 程序化车身细化**（M / low）：轮辋车削、减震弹簧、线束、灯碗、踏板皮革；在 A 之后做，避免与骑手返工耦合。
4. **D AI 车流共享几何升级**（S / low）：轮辋/前叉/货架/手套头盔，保持共享几何；不碰行为状态机。
5. **H24/H19 远景电鸡与外卖箱边角补充**（S / low）：远景加车轮/车把剪影；外卖箱加绑带/反光片；低优先。

### 4.1 各推荐项验收断言建议

> 断言走 `window.__play` 既有接口（main.js:1275–1365 暴露）；不足处可在 `__play` 增加只读查询，如 `riderInfo()` / `heroMeshStats()`。

**C 材质光照**
- `__play.heroFxInfo()` 回归：poncho / spray / lamp / brake / bolt 字段与基线一致；
- 遍历 `world.hero` 材质：`plastic/rubber/seat/pants` 明度下限（如明度 ≥0.06），不得纯黑；
- 雨夜 preset 下 `hero.userData` 关联的 rim/fill 光 intensity >0；截图 chase 雨夜肩线/盔沿有冷轮廓；
- 机位：1440×810，追尾白天（day-clear，车速 10–15 km/h）+ 追尾雨夜（night-rain）。

**A Antony 骑手**
- 新增 `__play.riderInfo()`：`{ loaded, holderName, tris, bones, primitives, helmetAttached, poseReady }`；`loaded===true`、`tris>30000`、`bones>=20`；
- 第一人称：`getFirstPerson()` 中 rider 相关隐藏；`u.rider.visible===false`；
- 推行：`teleport` 到 S4（z≈-580），`state.pushing=true`，断言 `u.walker.visible===true && u.rider.visible===false`；
- IK 关节贴合：`rider.debugJoints()`（characters.js:156–163）手关节距车把 (±0.31, 1.07, -0.41) 误差 ≤0.06 m；脚关节距踏板 (±0.19, 0.375) 误差 ≤0.06 m；
- 回退：模拟 GLB 加载 reject（断网/占位失败），`riderFallback.visible===true`，场景不报错、无 console error；
- 机位：1440×810，追尾白天、追尾雨夜、cine-side 侧拍、first 第一人称各一张；近景头盔/手把/脚把各一张。

**B 车身细化**
- 遍历 hero 子网格统计 tris 与分段；轮辋存在 Lathe/Torus 高分段（径向 ≥24）；减震含弹簧圈几何；
- 无新增未共享材质导致 dc 异常增长（hero dc 增量 ≤3）；
- 机位：1440×810，前轮/大灯/仪表近景（photo zoom），侧拍整车。

**D 车流升级**
- `__play.trafficInfo()`：`count===12`、`kinds` 含 delivery/commuter、`wrongWay===2`、`states` 含 cruise/overtake/pullover/yield；
- 抽查车流网格：轮/车体几何为同一 `geometry` 引用（共享），颜色走材质缓存；
- 机位：1440×810，cine-side 会车并排、追尾跟车。

**H19/H24 补充**
- 外卖箱子级含绑带/反光片 mesh；远景电鸡含两轮几何剪影；
- 机位：追尾中景 + 远景追尾。

### 4.2 1440×810 截图机位建议

| 镜头 | 相机 | 内容 | 天气/速度 |
|---|---|---|---|
| chase-白天 | 追尾，后 ≈3.4 m、高 ≈1.9 m，look 车把/胸 | 骑手姿态、车壳、外卖箱 | day-clear，10–15 km/h |
| chase-雨夜 | 同上 | 雨披、水雾、车灯、尾灯、轮廓 | night-rain，12–16 km/h |
| first | cameraMode=first | 车把、仪表、风挡、手臂；骑手/风挡/镜隐藏 | night-rain 或 day-clear |
| cine-side | 电影侧移，横向 ≈3.5 m、等高，侧轮廓 | 整车型面、轮组、骑手侧面 | day-clear |
| push | S4 步行街，`pushing=true` | 推行步行者姿态、扶把手 | 白天；可选雨夜雨披 |
| detail | photo zoom 近景 | 前轮/轮辋减震、大灯灯碗、仪表、座垫缝线 | 白天棚拍式视角 |

## 5. 被否决的想法

- **每辆 AI 车流克隆 Antony（F）**：35k tris×12 ≈ 420k tris + 12 套蒙皮，帧率/内存风险高，ecology 自动降档基线（tris≈2.33M，ecology-review.json:485）易被突破；车型骑手精度差距可由 D 方案共享几何覆盖。
- **scooter_sf3d GLB 整体替换主角车身（E）**：该 GLB 无骑手、朝向/归一化未知，挂接穿帮风险 med-high；主角车壳已有程序化基础，收益有限；适合做街景停放家具（现状）。
- **people/*.glb 接入经典线推行者（H）**：Q 版大头历史已弃用（characters.js:199）；带 Mixer 动画接入成本，与经典线程序化姿态体系不统一。
- **新增下载素材**：零预算、许可与来源不可控，不纳入。
- **远景/来车换 GLB（G）**：距离远、辨识度依赖灯光剪影，投入产出比低。

## 6. 附：关键行号索引

- 主角车/骑手/步行者/外卖箱：`web/showcase/src/world.js:1185–1415, 1417–1456`
- 远景电鸡：`world.js:1461–1473`；来车轿车：`world.js:1475–1613`
- hero 装配/同步/隐藏：`web/play/src/main.js:225–242, 450–456, 1009–1038, 1287`
- 主角动态特效（雨披/水雾/刹车/车灯/闪电）：`web/play/src/hero_fx.js:9–216`
- AI 车流：`web/play/src/traffic.js:10–113, 163–264`
- Antony 加载/IK/姿态：`web/play/src/characters.js:21–165`；城市线挂载：`web/play/src/city_main.js:1187–1203, 912–914`
- SF3D 加载与可用性开关：`web/showcase/src/sections.js:26–61, 266–273`
- 离线缓存：`web/play/sw.js:6–32`；`web/play/precache-manifest-assets.json:2–3, 23`
- 署名：`web/play/assets/CREDITS.md:3–4`
