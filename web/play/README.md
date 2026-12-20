# web/play · Web 端独立成品线（方案 B · 五段章节版）

深圳电鸡模拟器的 Web 成品线：复用 `web/showcase/` 的 Three.js r160 渲染底座，在 **852 m 长街 / 800 m 路线** 上按「下班回家」五段章节推进（S1 写字楼园区出口 → S2 商务区辅道 → S3 主干道三分离 → S4 电子市场步行街 → S5 城中村深巷到家），跑完整的操控、规则、**80 个事件库**、**78 条见闻录**（45 事件见闻 + 25 街坊见闻 + 8 全程线专属）、**四季 × 五时段 × 七种天气气候系统**、7 个结局、7 家店铺、**32 人 7 类行人 + 12 辆行为车流**、自动降档、音频/配乐、HUD、拍照模式、PWA 离线与结算闭环。**全程线长局**（6 趟 × 800 m = 4.8 km，约 20–35 分钟，6 章 6 种天气，时钟 0.2x，每趟换电 +35%/心态 +4、店铺重置可复购）与短线 800 m 并存，两档共用同一开始界面。真实地图模式 `city.html` 同步补齐 **40 人 5 类行人 + 10 辆 2 类车流临停 + 16 打卡 / 8 补给 / 16 路遇 + 跨局城市行记 + 自动降档阶梯**。

## 启动

必须从**仓库根目录**起静态服务器（页面要 fetch `game/Assets/Config/` 与 `音频/`）：

```powershell
node web/checks/static-server.cjs
# 打开 http://127.0.0.1:<port>/web/play/index.html?seed=20261217
# 默认场景：夏 · 白天 · 晴（无参数即明亮日景）
# 气候组合参数：season=spring|summer|autumn|winter  time=day|golden|blue|night|late
#              weather=clear|cloudy|light-rain|storm|thunder|typhoon|humid（也可用 &condition=）
# 经典兼容场景：weather=night-rain|dusk-wet|day-clear|dusk-to-night（旧分享链接/回归入口）
# 长局：?mode=long 让「开始骑行」默认进全程线（6 趟 4.8 km）；也可直接点开始界面右侧「全程线 6 趟 · 4.8 km / 20–35 分钟」按钮
# 其他参数：ao=0  dpr=1  nosw=1  touch=1  lite=1  autofps=22  autoqsec=5  autoq=0（关闭自动降档；城市线默认阈值 24 fps / 6 s）
# lite=1：CI 无 GPU 软件渲染用，跳过逐帧 GL 绘制/后处理/反射/阴影，仅按需由 __play.renderNow() 出图；正常游玩不要加
```

## 操作

- 键盘：`W/↑` 油门，`S/↓/空格` 刹车，`A/D` 或 `←/→` 转向，`F` 鸣笛，`E` 店铺互动，`C` 电影镜头，`Q` 回头，`V` 视角（追尾/第一人称/远景），`Tab` 拍照模式（`Enter` 拍摄），`1/2/3` 选择事件选项，`Esc/P` 暂停，`M` 静音
- 触屏：左下虚拟摇杆转向，右下油门 / 刹车 / 鸣笛踏板；店铺提示（`E` 键帽按钮）可直接点
- 手柄：左摇杆转向，RT 油门，LT 刹车，X 鸣笛，Y 视角，A 互动，B 电影镜头

## 界面视觉（收工 · 路牌与仪表）

- 2026-12-17 重设计：暖黑 `#0c0b0a/#15130f` 底 + 纸白 `#f2ece0` + 单一琥珀 `#f6b51d`（危险红 / 绿 / 蓝灰仅作语义色）；去掉深蓝玻璃卡、青紫渐变、胶囊 chip、发光阴影与 26px 大圆角。
- 字体：大标题用 `UI设计/字体/SmileySans-Oblique.ttf`（得意黑），数字/英文小标签用 `UI设计/字体/Barlow-SemiBold.ttf`；两枚字体已加入预缓存，不依赖外网。
- 开始 / 暂停 / 结算为左侧海报/收据式排版，场景只做左深右浅压暗；HUD 去卡片化（渐变暗角 + 左侧琥珀竖线路线条 + 细线电量/心态条 + 大号速度数字）；事件卡为矩形深底 + 左 4px 类别色条 + 数字键帽选项行；触屏摇杆/踏板保留原热区，改用纸白/琥珀/红配色；`body.touch` 下开始界面隐藏键位表并压缩排版，横屏一屏可见主按钮。
- 全部 DOM ID、`body.touch`/`body.photo-mode` 类、`#weather-choice .chip.active` 约定与 `window.__play` API 保持不变。

## 已实现（五段章节版）

| 模块 | 内容 |
| --- | --- |
| 场景 | 852 m 长街（122 栋楼 / 281 块店招侧招 / 20 盏路灯 / 行道树 / 停放车 / 线缆 / 远景塔楼），800 m 路线；showcase 默认 228 m 不受影响。**五段专属场景**（`web/showcase/src/sections.js`，按玩家 z 只显示当前段 ±24 m）：S1 科苑科技园区门架/道闸/保安亭/充电桩棚/限速 10 牌/停放 SF3D 电鸡；S2 公交站台/地铁 C 口/咖啡外摆/绿篱/行道树；S3 科苑路蓝色路牌门架/人行天桥/隔离花箱/「非机动车道」牌；S4 华强北电子市场牌楼/一级限行公告牌/灯笼串/肠粉摊车/遮阳棚摊位/8 块霓虹竖招/直播补光灯/花坛；S5 白石洲村牌坊/握手楼夹墙（窗格/空调外机/水渍管线）/晾衣杆/竖招牌/家门口 37 号（门牌/暖灯/盆栽/红塑料凳）/积水洼 |
| 五段规则 | `sim.js` 新增 `SECTIONS` 与 `sectionAt(z)`：S1 限速 10、S2/S3 限速 25、**S4 步行街推车模式**（电门无效、自动约 4.5 km/h、上限 6 km/h、不耗电、HUD「推行中」徽标；超速驶入触发 R04「误入一级限行区」可选掉头/下车推行并解锁见闻「限行区」）、S5 深巷车道收窄到 x∈[-8.05,-5.65] 且限速 10、不显示来车 |
| 气候系统 | **四季**（春/夏/秋/冬：树冠染色 + 春花瓣 72+浮尘 20 / 夏浮尘 32 / 秋落叶 54 / 冬萧瑟）× **五时段**（白天 15:30 / 黄昏 17:20 / 蓝调 18:05 / 入夜 19:30 / 深夜 22:30，太阳光强 9.96→6.57→1.22→0.25→0.21）× **七种天气**（晴/阴/小雨/暴雨/雷暴/台风前/回南天：各自雨量、湿度、风、反光、刹车倍率 1.0–1.4、闪电与碎屑粒子）；开始界面与暂停面板四行 chips 即时切换；骑行中事件驱动气候变化 2.2 s 平滑过渡；`?weather=` 经典四场景（雨夜霓虹/黄昏雨后/晴日街景/黄昏→入夜）保留兼容 |
| 气候特效 | `climate_fx.js`：InstancedMesh 程序化 CanvasTexture 粒子（春花瓣/秋落叶/台风纸屑/夏春浮尘）、雷暴/暴雨随机闪电（瞬时定向补光 85 + 全屏闪蓝白 + 雷声样本 `thunderStrike()` + 反射刷新）、20 s 彩虹弧 ShaderMaterial（事件 F06 触发）；春/秋事件视觉 `petals/leaves` 爆发 6 s |
| 气候事件 | 事件库 46 → 58 → **80 个**（12 个 M1 配置源 + 68 个 `events46.js` 扩展：32 自动 + 36 选择）。2026-12-20 新增 22 个：T11 洒水车 / T12 巷口倒车外卖车 / T13 通勤大巴并线 / T14 短隧道 / T15 前车急刹、R09 越线停车 / R10 夜行开灯 / R11 车把挂物、W10 秋老虎 / W11 穿堂风 / W12 寒潮夜雨、P13 广场舞阿姨 / P14 村口象棋 / P15 便利店小灯牌 / P16 代驾师傅 / P17 收摊肠粉摊、A09 导航卡死 / A10 雨衣卷进后轮、F12 深圳湾晚霞 / F13 霓虹雨夜 / F14 天台灯火 / F15 桥下光柱；`EVENT_CONTEXT` 按季节/时段/天气约束，`SECTION_EVENT_POOLS` 五段池 S1 10 / S2 24 / S3 44 / S4 22 / S5 38（80 个 id 全部入池），`eventMatchesClimate()` 可经 `__play.climateEventEligible(id)` 查询 |
| 模拟 | 60 Hz 确定性：25 km/h 上限、4.5 s 0→20、3.2 m 干地刹车、1.8 m 最小转弯半径、≤18° 倾角、电量 1%/100 m；短线时钟 1 现实秒=1 游戏分钟；**80 个事件**（12 个 M1 配置源 + 68 个 `events46.js` 扩展，按五段事件池 + 气候上下文调度，段间隔 S1 20–30 s / S2 12–18 / S3 8–12 / S4 12–18 / S5 10–15；长局间隔 ×1.3 且自动事件优先未见过的事件）；**78 条见闻录**（45 条事件见闻 + 25 条街坊见闻 `codex.js`：5 路段 + 7 店味道 + 4 季 + 5 时段 + 4 天气 + 8 条全程线专属 `CODEX_LONG`：6 趟到站 / 六种天气 / 六趟 4.8 km，时令类需连续骑行 20 s 解锁，`sim.js` 每 15 帧/结算/进店/换段/换趟强制判定）；**7 个结局**（今天不宜骑车 / 推车回家 / 罚款单 / 狼狈的一天 / 平凡的一天 / 体面的一天 / **夜宵局**：心态≥60、无罚款、短线 19:30 前（长局 23:00 前）到家且见闻含「夜宵局」，7 个结局各有自动化触发用例） |
| 全程线长局 | **6 趟 × 800 m = 4800 m，约 20–35 分钟**（虚拟试玩实测 25.3 分钟）；`LONG_LEGS` 6 章：下班出发(晴) → 云起绕路(多云) → 黄昏落雨(小雨) → 蓝调暴雨(暴雨) → 入夜雷暴(雷暴) → 台风前收工(台风前)，覆盖需求 M3「6 种天气全上」；时钟 0.2x，15:30 出发自然走过白天→黄昏→蓝调→入夜（实测 ≥4 个时段）；每趟到站：换电 +35%、心态 +4、位置/违规/事件/店铺冷却清零（店铺每趟可再消费）、章节卡淡入 + 天气 2.2 s 平滑过渡；事件气候突变在长局被屏蔽以保持章节天气与连续时钟；长局专属结算「全程 6/6 趟 / 中途换电 5 次 / 4800 m」与 `longBestTime/longRuns` 独立存档（不污染短线最佳）；`window.__play` 增 `startLong()/getModeInfo()`，`getHud()` 增章节卡字段 |
| 输入/相机 | 键鼠 / 触屏 / 手柄；追尾 / 第一人称（隐藏骑手与风挡，车把 3D 数字仪表）/ 远景；两个电影镜头 `cine-side`、`cine-front`（触发后 3 s 自动回落，T03 迎面事件自动切迎面）；速度 FOV、抖动、Q 回头 |
| 音频（五层总线） | `web/play/audio/` 48 项 Ogg Opus（4.42 MB，清单 `manifest.json`）：**4 轨 90 BPM 分层配乐**（主线/紧张/拥挤节奏/到家释放，相位对齐同步循环，按 S1–S5/菜单/结算/事件张力/暂停/拍照做权重与 ducking；缺资产时回退 90 BPM 振荡器兜底）+ **11 路环境层**（城市底噪/远车流/空调外机/主干道/夜街/暴雨/跨线桥/远处工地 + S1 园区/S4 步行街/S5 城中村，随路段/天气/雨量加权）+ **连续电机**（电频率 `f_e=5.0841 Hz/(km/h)` 两套 PeriodicWave 交叉 + saw body + 6 阶啸叫带通 + `motor_ride.ogg` 18.0–21.965 s 循环样本随速变调 + 胎噪/风噪/链条随速度）+ 载具一次性（油门/刹车/转向/新国标喇叭）+ 事件 cue 映射（T/R/W/P/A/F 共 46 事件与结果反馈，含碰撞/摔倒/支付）+ UI 点击/确认/返回/快门；合成卷积混响 + 总压缩器；可开关静音；AI 骑手在 SF3D `rider_scooter` 可用时替换为 GLB 模型 |
| 街景生命 | **32 个行人 / 7 类**（通勤 7·手机 4·外卖 4·学生 6·老人 3·橱窗浏览 4·摊主 4；10 个 InstancedMesh：躯干/头/双腿/双臂/包/手机/伞面/伞杆，10 draw call）：状态机 walk↔pause（玩手机驻足抬手亮屏）、browse↔phone 橱窗浏览切换、S4/S5 固定摊主、雨量 >0.3 时 27/32 人撑伞；**12 辆行为车流 / 2 类**（外卖·通勤）：2 辆逆行（x∈[-6.6,-6.1] 沿 +z 迎面）、外卖车经店门口 50% 概率靠边临停 4–7 s、同车道前车慢时借道超车 +12%、玩家在正前方 1.2–6 m 时 30% 概率减速跟车礼让，另保留玩家附近 11 m 横向避让；行道树共享 3 个 `MeshStandardMaterial` 按季节染色（`sections.treeMats` / `leafMat`）；`world.js` 店铺名去除真实品牌（沙县小吃 → 虚构「巷口云吞面」） |
| 自动降档 | 经典线：运行中帧率持续低于 `autofps`（默认 22 fps）达 `autoqsec`（默认 5 s）→ 自动关闭 GTAO/AO 并 toast「帧率偏低，已自动关闭环境光遮蔽（画质）」，`stats().autoDegraded/autoDegradedAt/autoDegradedFps` 可查；城市线：持续低于 24 fps / 6 s → 电影 → 均衡 → 流畅 逐级下调并提示，`autoQualityInfo()` 可查；`?autoq=0` 关闭，`lite=1` 按设计不启用；用于替代真机摸底的第一道保险 |
| 店铺互动 | 7 家沿街店铺（糖水铺/柠檬茶/牛肉丸/猪脚饭/肠粉/便利店/烧烤）：减速 ≤8.5 km/h 靠近提示，按 E 消费加心态/耗时；短线每店每局一次，长局每趟重置后可再买（6 趟最多 6 次/店） |
| 拍照模式 | `Tab` 暂停 + 隐藏 HUD + 取景框；拖动旋转、滚轮缩放、`Enter` 导出 JPEG 下载 |
| 存档 | 跨局 localStorage 见闻录 + 最佳记录；`SZDQ1-…` 校验存档码导出/导入（开始界面可粘贴恢复） |
| PWA/离线 | `manifest.webmanifest` + `icon.svg` + `sw.js`（缓存名 `szdq-web-play-v11`；两层预缓存：安装时缓存 `precache-manifest.json` 核心壳 **77 项 6.25 MB**（含 `src/codex.js`），激活接管后并发 6 后台预热 `precache-manifest-assets.json` 素材 **79 项 32.18 MB**，含 Draco 解码器、压缩 GLB、两枚 UI 字体、48 项音频资产/`audio/manifest.json`、`climate.js`/`climate_fx.js`/`codex.js` 与真实地图模式 `city.html`/`city_main.js`/`city_map.js`/`characters.js`/`city-route.json`/主角与 9 个行人 GLB/4 个 vendor 模块）；当前离线刷新可完整加载 |
| 图生3D | `scooter_sf3d_8k.glb` 已接入 S1/S2/S4 停放车（Draco 压缩 345 KB，`DRACOLoader` 本地解码）；`delivery_box_sf3d_8k.glb` Draco 226 KB；其余 4 件（骑手/摊车/行道树/三轮）受 SF3D 匿名 ZeroGPU 日配额限制，暂用程序化兜底并已在 `SF3D_AVAILABLE` 门控避免 404 |
| 调试 API | `window.__play`：`start/restart/pause/resume/setWeather/setClimate/getWeather/getClimate/climateEventEligible/lightning/clearLightning/rainbow/setCamera/cinematic/setPhoto/photoOrbit/photoZoom/photoCapture/interact/triggerEvent/choose/teleport/setClock/setSpeed/setCollisions/finish/exportSaveCode/importSaveCode/getState/getEvent/getHud/getCamera/getSections/setSection/stats/audioState/worldInfo/pedestriansInfo/ecologyInfo/trafficInfo/codexInfo/getChronicle/renderNow` 等；`getWeather()/getClimate()` 返回 `{selection, meta, transition, current:{exposure,sun,hemi,rain,wind,wetness,reflect,env,condition,...}, fx:{petals,leaves,debris,motes,rainbowSec,rainbowVisible}, brakeMul, lightningPulse, foliage}`；`ecologyInfo()` 返回 `{pedestrians:{count,archetypes,states,drawCalls}, traffic:{count,states,kinds,wrongWay,overtakes,pullovers,yields}}`（行人逐个明细与 `umbrellaVisible` 在 `pedestriansInfo()`，车辆明细在 `trafficInfo()`）；`codexInfo()` 返回 `{pool, titles, accum, unlockedCount}`；`stats()` 含 `autoDegraded/autoDegradedAt/autoDegradedFps` |

## 模块

| 文件 | 职责 |
| --- | --- |
| `index.html` | HUD / 开始 / 暂停 / 结算 / 拍照取景框 / 触屏控件 / 存档码导入与样式 |
| `src/main.js` | 渲染管线（RenderPass → GTAO → Bloom → Grade → OutputPass）、固定步长循环、相机（追尾/第一人称/远景/2 电影/拍照轨道）、碰撞、事件/音频/HUD 绑定、3D 仪表、拍照导出、存档码、PWA 注册、`window.__play` |
| `src/sim.js` | 确定性 60 Hz 模拟、天气规则与连续时段曲线、组合气候规则/上下文与事件上下文过滤、违规检测、五段 `SECTIONS`/推车/收窄、事件调度（合并 80 事件）、7 家店铺、7 结局判定、见闻录接入（`tickCodex` 每 15 帧 / 结算 / 进店 / 换段 / 换趟强制判定，season/time/condition 连续骑行 20 s 累积）、**全程线长局**（`LONG_LEGS/LONG_LAPS/LONG_TOTAL_LENGTH/LONG_CLOCK_SCALE/LONG_HOME_DEADLINE`、`reset({long})`、`startNextLeg()` 换电/心态/店铺重置、累计里程与 `legSplits`、事件气候突变在长局屏蔽） |
| `src/climate.js` | 四季 × 五时段 × 七种天气：`SEASONS/TIMES/CONDITIONS`、`composeClimate({season,time,condition,clockSec})`（扩展 `showcase/presets.js` 的完整预设、颜色混合、条件/季节修饰、湿路反光/刹车/雨量/风/曝光/雾）、`blendPresets` 过渡、`eventMatchesClimate` 上下文约定与 `LEGACY_META/legacyPreset/selectionFromLegacy` |
| `src/climate_fx.js` | `createClimateFx(scene)`：花瓣/落叶/纸屑/浮尘 4 组 InstancedMesh + 程序化 CanvasTexture、随机闪电定时、彩虹弧 ShaderMaterial；`update()` 返回 `{lightning, counts, rainbow, rainbowSec}`，`burst()/setRainbow()/state()` |
| `src/events46.js` | 68 个扩展事件（T/R/W/P/A/F 各线：32 自动 + 36 选择，合计 80）、选择结果表、自动事件表、默认稳妥项、五段事件池、`EVENT_CONTEXT` 气候上下文规则 |
| `src/codex.js` | 33 条街坊/长局见闻录（5 路段 + 7 味道 + 4 季 + 5 时段 + 4 天气 + 8 条全程线专属 `CODEX_LONG`）与 `evaluateCodex(state,{climate,accum})` 判定（时令类需满 20 s；已拥有不重复解锁；长局条目仅 `long=true` 达成条件后解锁） |
| `src/config.js` | 读取 `game/Assets/Config/` 18 个配置源 + 需求基准兜底 |
| `src/input.js` | 键盘 / 触屏 / 手柄统一输入抽象与边沿事件（E/C/Tab/Enter/1-3） |
| `src/hud.js` | DOM HUD、事件卡、暂停/结算面板、店铺提示、拍照 UI、配乐/画质按钮 |
| `src/audio.js` | 五层总线 Web Audio（music/amb/veh/sfx/ui → master → 压缩器 → 卷积混响）：异步加载 `audio/manifest.json` 48 资产、90 BPM 分层配乐权重与相位同步、11 路环境层/雨量/雷声、连续电机合成+样本层/胎噪/风噪/链条、载具一次性音效、事件 cue 与结果反馈、UI 音效；导出 `setSection/setPhase/setPaused/setPhotoMode/setActiveEvent/eventCue/outcome/crash/uiClick/uiConfirm/uiBack/photoShutter/payment` |
| `audio/` | 48 项 Ogg Opus 资产（4.42 MB）+ `manifest.json`（逐文件响度/循环接缝/码率元数据），由 `tools/audio/build_web_audio.py` 可复现生成（M1五层/电机声源转码 + Web 分轨/环境/UI 原创合成） |
| `src/traffic.js` | 12 辆 2 类（外卖/通勤）AI 电鸡：循环再生、玩家附近 11 m 横向避让、2 辆逆行（x∈[-6.6,-6.1]、沿 +z）、状态机 cruise / overtake（同车道前车慢 0.4–5.5 m 时横移 0.85 m 借道 +12%）/ pullover（外卖车经店门口 50% 概率靠边停 4–7 s）/ yield（玩家正前方 1.2–6 m 时 30% 概率减速跟车），`info()` 输出行为计数与明细 |
| `src/pedestrians.js` | 32 名 7 类行人（通勤·手机·外卖·学生·老人·橱窗浏览·摊主），10 个 InstancedMesh（躯干/头/双腿/双臂/包/手机/伞面/伞杆，10 draw call）；状态机 walk↔pause、browse↔phone、S4/S5 固定摊主；雨量 >0.3 时 27/32 人撑伞；`info()` 输出 archetypes/states/items/umbrellaVisible |
| `sw.js` / `manifest.webmanifest` / `icon.svg` / `precache-manifest.json` | PWA 离线缓存与安装清单 |

三套天气预设与 `blendPresets()` 在 `web/showcase/src/presets.js`；场景/反射在 `web/showcase/src/world.js`（`street:'s3'` 参数化长街；`viewState.playMode` 时不覆盖主角车轮自转与第一人称隐藏件）。

## 自动回归

```powershell
cd web/checks
node play-smoke.cjs            # 本地 Edge（或 PW_CHANNEL=chromium 供 CI）

# 本地模拟 CI 无 GPU 软件渲染（SZDQ_SMOKE_LITE=1 跳过逐帧 GL/后处理/反射/阴影，截图前 renderNow 直出）
$env:SZDQ_SMOKE_LITE='1'; $env:SZDQ_BROWSER_ARGS='--use-angle=swiftshader,--enable-unsafe-swiftshader'; node play-smoke.cjs
```

当前 **70/70 通过**（GPU 与 lite 通道各 70 项，2026-12-20 生态补强后新增「经典生态 v2」1 项；性能与场景数字见 `验收/M0/迭代闭环/评审报告-迭代4.md` 与 `result.json`），0 控制台错误 / 0 页面异常 / 0 失败请求 / 0 外部请求；截图 + `result.json` 输出到 `验收/M0/Web成品线-五段章节-20261217/`（可用 `SZDQ_SMOKE_OUT` 指定 `验收/M0/` 下子目录；气候证据见 `验收/M0/Web气候季节-20261218/`；2026-12-20 生态/联网/自动降档证据见 `验收/M0/Web生态与体量-20261220/`）。CI 工作流 `.github/workflows/web-play.yml` 设 `SZDQ_SMOKE_LITE: '1'` 走软件渲染通道，已在 GitHub Actions 实跑通过（历史 run `50109547322`，`979b5a0`，**67/67**，0 错误；2026-12-20 本轮推送后应以最新 run 为准）；`?lite=1` 仅限 CI/软件渲染，正常游玩不要带。

**自动化替代试玩 / 真机实测（2026-12-20 新增，`web/checks/`）**

```powershell
cd web/checks
node ecology-review.cjs          # 19 项：行人状态机/雨伞/车流逆行·临停·超车·礼让/经典与城市自动降档（GPU，约 4 分钟；SZDQ_SMOKE_LITE=1 跳过自动降档）
node content-review.cjs          # 19 项：见闻录 78 条池与 33 条逐条可达（含 8 条长局专属）、5 段+7 店实机解锁、7 个结局逐一触发、城市 16 打卡/8 补给/16 路遇全可达 + 跨局行记
node device-matrix-review.cjs    # 7 项：1920×1080 / 1366×768 / 1280×720 / 844×390 触控 / 390×844 竖屏 + 城市 1920×1080·1366×768
node virtual-playtest.cjs        # 5 项：短线不传送不跳关，只按油门从起点骑到结算（约 4 分钟真实时间），验证五段/推行/电量/时钟/见闻录/结局/稳定性
node long-run-review.cjs         # 17 项：全程线快速逻辑验收（GPU，约 1 分钟）——6 趟逐趟过界、换电/心态/天气/章节卡/店铺重置复购/长局 8 条见闻录/结算 4800 m 6/6 趟 换电 5 次/时钟 0.2x 实测/结束口径/?mode=long
node virtual-playtest-long.cjs   # 6 项：全程线真实时间整局虚拟试玩（约 25 分钟，只按油门不传送），验证 20–35 分钟墙钟、6 章 6 天气、时段推进、8 条长局见闻录、结算与稳定性
```

## 状态与边界

- 画面/内容在本轮补齐**四季 × 五时段 × 七种天气气候系统**（默认夏·白天·晴）、季节粒子/闪电/彩虹、气候事件与 58 事件库，并完成界面重设计（收工·路牌与仪表）、雨天行人撑伞与行道树兜底升级；仍**不宣称达到 GTA6/3A 级**。
- 气候系统验收为「自动断言 + 1440×810 截图目检」：五段气候截图（默认夏白天晴、春、秋、冬蓝调小雨、夏白天雷暴闪电、春回南天、秋夜台风前、雨后彩虹）已归档；未做 HDR/实体手机屏拍照校色、未验证长时间自动轮换下所有 58×气候组合（当前为确定性组合抽样 + 事件上下文单测覆盖）。事件库自动轮换在气候上下文无匹配时放宽去重，不会断档。
- 音频本轮升级为五层总线（48 项 Ogg Opus / 4.42 MB；分层配乐、环境层、连续电机、事件库、UI 音效），自动回归 55/55；**听感与配乐审美仍待用户试听验收**——无声卡无头环境只验证了资产解码、总线状态、权重调度、电机频率/增益数值与触发记录，未验证真实扬声器听感；真实移动 GPU/手机扬声器未测。离线试听样带 `验收/M0/Web音频升级-20261217/audio-demo-preview.mp3`（60 s，−16.0 LUFS / peak −1.6 dBFS）是脚本用同批资产混音的结构参考，不是浏览器实时录音。
- 音频源在 `音频/M1五层/` 与 `音频/电机声/`；`tools/audio/build_web_audio.py` 负责转码/原创合成并重写 `web/play/audio/`、`manifest.json` 与试听样带；改源后重跑脚本并跑一遍 `play-smoke.cjs`。
- 未做/未验证：KTX2（无 `toktx` 转码工具，仅落地 Draco）、真实移动 GPU 帧率（仅 844×390 视口模拟）、4 件 SF3D 资产（匿名 ZeroGPU 配额限制，程序化兜底）、录制编曲配乐（当前为程序化合成/分轨）。真实地图模式（下节）已落地高模骑手 + 骨骼 IK、9 个行人骨骼动画、GTAO + SSR + Bloom 后处理链与开放街区，但仍不宣称 GTA6/3A 级。

## 全程线 · 20–35 分钟长局（2026-12-20）

- **入口**：开始界面「开始骑行」右侧新增「全程线 6 趟 · 4.8 km 20–35 分钟」按钮（触屏与桌面同高，844×390 触屏四行气候 chips + 两个开始按钮 + 城市入口仍同屏无内部滚动）；URL `?mode=long` 时点「开始骑行」也进长局；结算页「再骑一次」与暂停页「重新开始」沿用当前模式。
- **玩法**：6 趟 × 800 m 压缩街区（`LONG_LEGS`），每趟一个叙事章节 + 一种天气：下班出发(晴) → 云起绕路(多云) → 黄昏落雨(小雨) → 蓝调暴雨(暴雨) → 入夜雷暴(雷暴) → 台风前收工(台风前)；时钟 0.2x（1 现实秒 = 0.2 游戏分钟），15:30 出发 6 趟自然走过白天→黄昏→蓝调→入夜；每趟到站换电 +35%、心态 +4（上限 100）、位置回 S1 起点、违规/事件/店铺冷却清零（每趟可重新进店消费一次）、章节卡淡入 6.2 s + 天气 2.2 s 平滑过渡；每趟到站解锁一条「全程·」见闻录，另设「六种天气走一遭」「六趟 4.8 km 骑完」2 条，共 8 条长局专属见闻录。长局事件间隔放宽 1.3 倍并优先排未见过的事件（提高 80 事件的长线覆盖率）；事件自带的「天气突变/入夜」在长局不生效，保持章节天气与连续时钟。长局到家截止放宽至 23:00（短线保持 19:30），20:00 到家且无罚款、心态 ≥70 仍可「体面的一天」。
- **结算与存档**：结果页 kicker 标「全程线 6 / 6 趟」，统计追加「全程趟数 6 / 6 趟」「中途换电 5 次」，本地最佳显示「长局最快到家 + 全程 N 局」；`localStorage szdq_web_best_v2` 新增 `longRuns/longBestTime/longBestTimeSec`，不改写短线 `bestTime*`。
- **验收**：`long-run-review.cjs` **17/17**（快速逻辑：6 趟逐趟过界、换电/心态/天气/章节卡/店铺重置复购/8 条长局见闻录/结算 4800 m·6 趟·换电 5 次/时钟 0.2x 实测/?mode=long/20:00 长短线结局口径差异）；`virtual-playtest-long.cjs` **6/6**（真实时间只按虚拟油门不传送跑完 6 趟，约 25.3 分钟，验证墙钟 20–35 分钟、6 章 6 天气、时段推进、8 条见闻录、体面的一天、0 错误、不降档）。证据 `验收/M0/Web长局-20261220/`（两份 JSON、验收报告、6 张章节卡截图 + 暴雨步行街推行 + 结算截图）。
- **边界**：长局是「6 趟 × 800 m 压缩街区」拼接，不是需求 5.6 km 连续新路线；6 趟共用同一街景，靠天气/时段/章节叙事/店铺重置/事件顺序制造差异；音频听感、镜头手感仍未改动。

## 真实地图模式（`city.html`，2026-12-18）

独立于五段章节的真实地理走廊：高德/OSRM 路线 **车公庙地铁站 B口 → 白石洲地铁站 B口（7.8 km，7773.7 m）**，叠加 OpenStreetMap 走廊 368 栋建筑、547 条道路、76 块绿地、17 处水系，程序化补齐 544 棵树、259 盏路灯、17 块路牌、**10 辆 2 类车流（外卖 4 / 通勤 6）与 40 名 5 类行人（通勤 24 / 橱窗浏览 5 / 看手机 5 / 慢跑 3 / 老人 3）**，另有 **16 打卡 / 8 补给 / 16 路遇** 内容池与跨局城市行记。入口：`index.html` 开始界面按钮下方「真实地图模式 · 车公庙 → 白石洲 · 7.8 km」，或直接打开 `web/play/city.html`。

- **操作**：`W/↑` 油门（解限 33 km/h，约 3 s 到 20+ km/h）、`S/↓/空格` 刹车、`A/D` 转向、`R` 回到最近路线、`Esc/P` 暂停、`H` 隐藏界面；触屏左下 ◀▶、右下 刹/油。走廊 ±168 m 限位，建筑碰撞可滑动/回退减速。
- **四时段**：白天 15:30 / 黄昏 17:40 / 入夜 20:00 / 雨夜 21:10——程序化天空球（梯度 + 太阳 + fbm 云）、2048 阴影跟随主角、半球光 + 暖/冷近身反弹光 + 车头聚光、雨夜 650 条雨丝与湿路 SSR 增强；开始界面与 HUD 同步时段。
- **渲染链**：`RenderPass → SSRPass（MAX_STEP 128）→ GTAOPass（半分辨率 + 面剔除修复）→ CleanPass（HDR 清洗防 Bloom 黑块）→ UnrealBloomPass → OutputPass`；三档画质：电影（SSR + GTAO + Bloom，默认）/ 均衡（GTAO + Bloom）/ 流畅（直出）；`?lite=1` 强制流畅直出供 CI 软件渲染。
- **角色**：主角 `assets/antony-lod-man-character-5d85c1.glb`（35,114 三角面，68 关节 Mixamo 骨架，CC BY 4.0）；`characters.js` 解析式双骨 IK 让双手握把、双脚踩踏板，躯干前倾 + 头部随转向；9 个 Gobkit CC0 行人 GLB（2.1k–4.8k 三角面）为外观来源，运行时 40 名 5 类行人（通勤/橱窗浏览/看手机/慢跑/老人）走程序化成人比例 InstancedMesh（9 draw call，含手机与雨夜雨伞实例）：橱窗浏览者在 browse↔phone 间 2.6–5.6 s 切换、慢跑大步幅前倾、老人慢走微驼、看手机低头举机；`time=rain` 雨夜 34/40 人撑伞，切回白天收伞；车流 10 辆 2 类（外卖 4 / 通勤 6），外卖骑手每 30–95 s 在玩家附近靠边临停 4–7 s（`states.pullover` / `pullovers` 计数），巡行带轻微蛇形；修复起点附近车辆 `s` 被夹在 1 m 处来回 ±300 卡死的循环窗 bug。主角与素材许可见 `web/play/assets/CREDITS.md`。
- **小地图与结算**：右上 220×220 实时小地图（走廊底图 + 琥珀路线 + 主角/终点标记）、左上路线卡（当前路名/下一段/剩余里程/进度条）、右下速度簇；到终点显示 7.8 km 里程、用时、均速，可「再骑一次」或「换个时段」；**城市内容池**：16 个打卡点（st1 620 车公庙天桥 … st16 7660 楼下肠粉店）、8 个路边补给点（cp1 1450 便利店 … cp8 7480 白石洲炒粉档，按 E 对话选补给）、16 个路遇事件（修车阿伯/外卖小哥/保安/学生/吉他手/广场舞/遛狗/积水/无人机/气球/糖水车/橘猫等）；结算追加「沿途打卡 X/16 · 路边补给 X/8 · 路遇 N 次」与「行记累计：打卡 a/16 · 补给 b/8 · 路遇 c/16 · 已骑 r 趟」，`localStorage szdq_city_codex_v1` 跨局去重合并；**自动降档**：持续低于 24 fps / 6 s → 电影 → 均衡 → 流畅 逐级下调并 toast 提示（`?autofps=&autoqsec=&autoq=0` 可调/关）；`window.__city` 提供 teleport/setTime/setQuality/finish/stats/cityInfo/riderInfo/peopleInfo/trafficInfo/codexInfo/contentInfo/autoQualityInfo 等调试 API。
- **数据与工具**：`data/city-route.json`（166 KB，由 `web/tools/fetch-city-route.py` 生成，OSRM + Overpass，署名 OpenStreetMap contributors ODbL）；`src/city_map.js`（路线采样/最近点查询/建筑与路网网格合并/路灯行道树路牌/碰撞/小地图底图/SSR 选择集）、`src/characters.js`（骑手 IK/行人/车流）、`src/city_main.js`（主循环/物理/渲染/HUD/调试 API）。
- **回归**：`node web/checks/city-smoke.cjs`（GPU 默认 Edge；`SZDQ_SMOKE_LITE=1` + `SZDQ_BROWSER_ARGS=--use-angle=swiftshader,--enable-unsafe-swiftshader` 为 CI 软件渲染通道，输出 `result-lite.json` 与 `-lite` 截图）。GPU **56/56**：60.8 FPS（AMD 核显 1440×810，658 calls、1,577,356 tris，电影画质 SSR+GTAO+Bloom；40 行人 5 类 9 draw call、10 车 2 类）；lite **53/53**；0 控制台错误/0 失败请求（2026-12-20 生态补强后重跑）。证据 `验收/M0/Web真实地图-角色GI-20261218/`（GPU + lite 截图 + `result.json`/`result-lite.json`/`验收报告.md`），生态/内容/设备矩阵/虚拟试玩证据另见 `验收/M0/Web生态与体量-20261220/`。CI 已加入 city 步骤并实跑通过：run `50121730176`（`4a546db`，job 4 分 13 秒，city 步骤 16 s success）；本轮推送后以最新 run 为准。
- **边界**：行人 5 类状态与程序化步态已补齐，但仍是实例化分段体（非逐人骨骼蒙皮）；建筑贴路路段可能折返；车流骑手是实例化剪影；起终点门架公示牌偏大；真实手机触屏实拍与低端真机帧率未测（以 390×844 / 844×390 视口模拟 + 自动降档兜底替代），长时间自动骑行未做 30 分钟满时长浸泡（`virtual-playtest.cjs` 完成约 4 分钟整局 + 自动通关）。调研与选型依据见 `调研/Web开放世界-真实地图-角色与GI方案-20261218.md`。
- 许可：Three.js r160（MIT）、Poly Haven 贴图（CC0）、SF3D 电鸡/外卖箱（Stability AI Community License，**Powered by Stability AI**）、Google Draco 解码器（Apache 2.0），见 `THIRD_PARTY_NOTICES.md` 与 `web/showcase/CREDITS.md`；配乐与音效为程序化/项目内样本。

## 2026-12-18 专家团迭代 1：快修 A / 补齐 B / 打磨 C

- **城市玩法定位**：开始界面「玩法」两档 `#cli-mode` —— 自由兜风（不限时、可离路线、到白石洲 B口完成）/ 路线挑战 · 计时（按有效用时评 S ≤16:00、A ≤20:00、B ≤26:00、C；localStorage `szdq_city_best_v1` 记最佳与完成次数，结算显示 PB）。HUD 路线牌 kicker / 「目标」、速度簇「用时 mm:ss + 目标」、结算第四格评级与最佳行都随玩法变化。
- **城市暂停与退出**：`Esc / P / #btn-pause` → `#pause-screen`（暂停时切时段 / 继续骑行 / 重新开始 / 结束并退出），暂停期间物理、车流、行人、雨线、计时全部冻结（`worldFrozen()`）；`#btn-exit` 与「结束并退出」→ `#confirm-screen` 二次确认；隐藏界面后右上 `#btn-restore-hud`（H）可恢复；`backToStart` 重置 elapsed。
- **城市结算均速口径**：实际里程 ÷ 有效骑行时长（不含暂停），物理上限 33.1 km/h；有效时长 < 30 s 显示「—」且不计评级。例：20:00 → 23.3 km/h；18:20 挑战 → 25.4 km/h、评级 A。
- **经典无障碍与触控**：Tab 在菜单走原生焦点（`hud.showStart()` 聚焦 `#btn-start`，按钮上 Space/Enter 原生激活），游玩中 Tab 仍进拍照；coarse 热区：主控 ≥56 px（摇杆/踏板/鸣笛）、行内文字 chips 与菜单按钮 ≥44×44（`.chip` min-width/min-height 44 + inline-flex 居中，`.btn-primary` ≥48）；`:focus-visible`、`prefers-reduced-motion`、aria/role/aria-live、允许缩放；`--faint` 提到 .62（对比度 6.72）；844×390 经典结算压缩到一屏；触屏事件卡居中不再压摇杆/踏板（`left:50%; width:min(432px,51vw)`）。
- **规则预警与新手引导**：`#rule-warn` 实时提示「超速 · Sx 限速 N（当前 M）/ 逆行 · 请立即掉头 / 驶入机动车道 · 靠右回到非机动车道」（toast 同 key 5s 冷却）；首次游玩 3 条轻量提示；开始界面 `.rules-tip` 规则摘要。
- **自检 / 复玩入口**：`node web/checks/iteration-review.cjs`（58 项，写 `验收/M0/迭代闭环/review-latest.json` + `iterations.jsonl` + `shots/`）；`node web/checks/expert-playtest-capture.cjs` 重采 32 张；`node web/checks/build-precache.cjs` 重分割预缓存；回归 `play-smoke.cjs`（GPU/lite 各 70）、`city-smoke.cjs`（GPU 56 / lite 53）；2026-12-20 新增 `ecology-review.cjs`（19）、`content-review.cjs`（19）、`device-matrix-review.cjs`（7）、`virtual-playtest.cjs`（5）。

## 迭代 2（2026-12-18）

- 经典：店铺选择层（E → 来一份/只是看看，确认后扣款）、事件分段密度与结算「事件进度 X/58 · 结局解锁 Y/7」、第一人称隐藏后视镜/风挡/仪表、暂停行程 rideSec、错误重试按钮 44px、竖屏提示、chips aria-pressed、canvas tabindex、reduced-motion JS 门控、键位条 12s 淡出。
- 城市：无名支路前后路名兜底、转向提示、触屏「回路线」、遮罩 inert/aria-hidden、toast 移出 HUD、自由兜风隐藏走表、结算副文去数字重复。
- 音频/PWA：evR02Stop（ev_r02_stop.ogg）、build-precache 自动裁剪缺失项、manifest 名「深圳电鸡模拟器 · 下班回家」。
- 回归：play-smoke GPU 68/68、lite 68/68；city-smoke GPU 45/45、lite 42/42；iteration-review 43/43；综合报告 `验收/M0/迭代闭环/评审报告-迭代2.md`。

## 视觉迭代 R1–R7：对齐 GTA6 参考截图（2026-12-18）

- **目标与边界**：以 4 张 GTA6 截图为构图/光影/色彩/氛围参考，对 `city.html` 做 7 轮迭代（结构→光影→材质→细节→动效→细节收尾→结构与氛围补口）；GTA6 仅作风格目标，**不宣称达到 GTA6/3A 级**。
- **检查点**：`5d9c5db`(R1) → `90d866f`(R2) → `84420dc`(R3) → `0fcdfc2`(R4) → `654e5be`(R5) → `2472275`(R6) → `fa14603`(R7)。
- **R5–R7 改动**：雨线/斜雨幕/涟漪、streakTex 纯像素 alpha 重写、底商明暗相间、leaf 自发光、车流头盔/双臂/头灯、路灯光晕压暗；行人高度、倒影去涂抹、主角补光去饱和、底商字体混用、白天曝光；R7 行人改程序化成人比例 InstancedMesh（约 1.68 m、头身比约 1:7、5 实例网格约 6 draw calls，保留原 GLB 统计与 `holder` 接口；draw calls 约 726→658、tris 1.785M→1.56M），倒影沿行车方向拖尾并按 03/05/07 真实店招补竖向倒影，周期倒影只贴右侧路缘。
- **最终评审**：独立评审无 P0/P1，余 5 条 P2（倒影条纹/亮核、行人站位偏僵缺接地影、边缘切字、06 塔顶黄块/05 海报彩格/云吞面重复、04 右树偏黑/青竖招字糊/06 白天略平）记 M1，可收尾。
- **验证**：`visual-loop-capture` 7/7、errors=0、交互回归全 true、baselineDusk 23.7 fps、heap 50–61 MB 无持续增长；`city-smoke` GPU 54/55（仅 perf 电影画质 20.2<24 既有 flake）；`iteration-review` 57/58（仅 classic T-01 旧项）；`play-smoke` GPU 68/69（同 classic 旧项）；LF `CRLF files: none`。
- **证据与经验**：`验收/M0/迭代闭环/视觉迭代-20261218/视觉迭代报告-R1-R7.md`（`shots/` 7 张、`refs/` 4 张、`reviews/` R2–R7）；`经验沉淀/2026-12-18-视觉迭代R1-R7.md`；固定机位脚本 `web/checks/visual-loop-capture.cjs`。
- **未验证**：真实手机 GPU 帧率/发热、多指触控、读屏；本机 FPS 漂移大，只作同机前后对照。

## 视觉迭代 R8：清 R7 评审 P2（2026-12-19）

- **检查点**：`ddb06f3`（本地 main，未 push）。报告 `验收/M0/迭代闭环/视觉迭代-20261218/视觉迭代报告-R8清P2.md`，终版截图 `shots-r8/` 7 张 + `06-tower-crop.png`，评审 `reviews/review-r8.md`，经验 `经验沉淀/2026-12-19-视觉迭代R8清P2.md`。
- **改动**：底商 8→16 开间（`GROUND_BAYS=16`，4096×256）并改整圈连续 UV，消除 01/03 切字与 05「糖水铺吞面」转角叠字；sign/win 材质加 `polygonOffset` 并后移背板，修报刊亭点阵花屏；`streakTex` 改 5 条窄亮核 + 34 条细断纹，按实测招牌重排 03/05/07 特征倒影；行人 4.5m 避让、4 名橱窗浏览者、步频步幅相位差 + `ped-contact-shadows` 接地影；竖招字号加大统一亮白芯，blade y 4.85（05 顶部徽章完整）；**修 `addBox` 内层 `quad` 形参 `b` 遮蔽外层蓝色通道导致屋顶颜色属性 NaN、机房/天线被画成亮黄的 bug**（06 塔顶黄块真因），天空太阳光斑方位偏转 26°；树冠自发光随路灯提亮；白天主光压低到 `[74,31,-40]`。
- **验证**：独立评审无 P0/P1、可正式收尾，余 4 条可选 P2（05/07 倒影条带偏直、02 远处接地影淡、05 右缘「手机维修」被屏幕裁切、行人摆幅略小）；`visual-loop-capture r8d` 7/7、errors=0、交互全 true、baselineDusk 54.0 fps；`city-smoke` GPU 55/55（证据 `验收/M0/迭代闭环/visual-r8-smoke/`）；`iteration-review` 57/58（仅 classic T-01 旧项）；`play-smoke` GPU 68/69（同 classic 旧项）；LF `CRLF files: none`。

## 视觉迭代 R9：收 R8 可选 P2（2026-12-19）

- **检查点**：`7fa3005`（本地 main 未 push）。报告 `验收/M0/迭代闭环/视觉迭代-20261218/视觉迭代报告-R9收可选P2.md`，截图 `shots-r9/`，评审 `reviews/review-r9.md`，经验 `经验沉淀/2026-12-19-视觉迭代R9收可选P2.md`。
- **改动**：`city_map.js` `hEnv` 加宽 + 中轴亮核二次衰减，`addStreak` 增加 `tilt` 分叉，03/05/07 特征倒影加宽到 2.05–2.35 且长度/横向落点错开；底商池第 5 位改 2 字「贴膜」并在开间内左移，05 右缘两字完整；普通店名左移 7px、blade y 4.65，05 竖招四字与 24H 徽章完整。`characters.js` 接地影放大加深（.88×.56、opacity .8），`legAmp .42–.58`、`armAmp .30–.45`、bob .03。
- **验证**：独立评审 `review-r9.md` **无 P0/P1、可正式收尾**；4 条可选 P2 均改善，06 塔顶黄块确认消除；余 P2 可忽略（05 绿条略长、02/04 暗底影极淡、05 竖招外框贴边不切字、远景人物略僵）。`visual-loop-capture r9e` 7/7、errors=0、交互全 true、baselineDusk 54.2 fps；`city-smoke` GPU 55/55（证据 `验收/M0/迭代闭环/visual-r9-smoke/`）；`iteration-review` 57/58（仅 classic T-01 旧项）；`play-smoke` GPU 68/69（同 classic 旧项）；LF `CRLF files: none`。

## 视觉迭代 R10：最终打磨收尾并冻结基线（2026-12-19）

- **检查点**：`b6b2018`（本地 main 未 push）。报告 `验收/M0/迭代闭环/视觉迭代-20261218/视觉迭代报告-R10打磨收尾.md`，截图 `shots-r10/`，评审 `reviews/review-r10.md`，经验 `经验沉淀/2026-12-19-视觉迭代R10打磨收尾.md`。
- **改动**：柠檬茶倒影 `len 8.4→6.4 / w 1.95 / lat 7.2 / mul .60`，05 绿条缩短不再横贯半幅；blade y `4.65→4.42`，05 竖招外框四边完整离开画缘；行人接地影渐变 .94 / opacity .95 / 尺寸 1.04×0.66；步行者躯干随步相前倾 0.065、扭转 0.07*sw、侧倾 0.045*sw、头部反向稳头 -0.035。
- **验证**：独立评审 `review-r10.md` **P0/P1 均无，上轮 4 条 P2 均改善到位，确认无新问题；最终判断「通过，迭代闭环」，建议冻结当前版本作为本轮基线**；余 P2 可不改（02/04 接地影仍偏淡、05 绿倒影饱和度略高、06 白天仍偏阴天平光）。`visual-loop-capture r10a` 7/7、errors=0、交互全 true、baselineDusk 55.8 fps；`city-smoke` GPU 55/55（证据 `验收/M0/迭代闭环/visual-r10-smoke/`）；`iteration-review` 57/58（仅 classic T-01 旧项）；`play-smoke` GPU 68/69（同 classic 旧项）；LF `CRLF files: none`。
