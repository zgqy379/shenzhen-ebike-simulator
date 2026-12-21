# web/play · Web 端独立成品线（方案 B · 五段章节版）

> **最新口径（2026-12-21 收口）：全程线是一条连续 5.6 km（5622 m）6 街区路线 + 63 段定制多语种口型语音 + 街区生命与环境声。**
> - 路线：D1 车公庙（复用经典街景 S1–S5）→ D2 农林路·晚高峰 → D3 华强北·电子市场 → D4 侨城东大道·涵洞高基 → D5 沙尾路·雷暴夜市 → D6 白石洲·台风深巷，每段 937 m；`src/long_world.js`（D2–D6 独立程序化三维街区/地标 + 每街区 14 行人/4 辆迎面电鸡车流 InstancedMesh + 动态电子屏/爆闪灯/LED/夜市串灯/门口暖灯）与 `src/route_map.js`（右上角全程连续路线地图，`T` / 地图按钮）。跨街区边界原地切天气/叙事，不重置位置与速度、不清已购店铺记录，到 -5580 才结算；旧「6 趟重复主街 + 137 m 延伸段 + 每趟回起点」全部作废。
> - 语音：`assets/voice/` 现有 **63 个 `.ogg`** + `voice_manifest.json`（version 3）+ `lip_sync.json`：14 位说话人（新增主角阿明 `me` 独白、街坊阿姨 `passer` 吆喝），总 478.07 s（mono 32 kHz OGG，约 4.06 MB，loudnorm −18 LUFS + alimiter）；6 段剧情 × 中/粤/英 18 + 7 店 × 三语 21 + 6 段主角独白 × 三语 18 + 2 条街坊吆喝 × 三语 6。三语全覆盖、英文店铺不再回落中文；`src/voice.js` 提供 Canvas 口型立绘、字幕、进度条、中/粤/英切换（`L` 键 / 语种按钮）、暂停面板独立语音音量与对白字幕开关（localStorage `szdq-voice-settings-v1`）；主角独白/街坊吆喝随段自动调度（不抢事件卡/店铺面板/其他对白）。
> - 环境声与动态：`src/audio.js` 为 D2–D6（含 D3a/D3b/D4a/D4b/D5/D6a/D6b 子段）按段切换城市底噪/主干道/夜街/市场/高架/村里环境层，D3b 雨棚下雨声 ×0.62；`world.js` 主角路灯按长局开关以节省经典线开销；长局切入时首帧后才起播第 1 段剧情（避免慢机首帧编译掐断开场），9 s 后分帧预热 D2–D6。
> - 验收（`SZDQ_EVIDENCE_ROOT=验收/M0/第0批收口-20261221`）：`continuous-probe.cjs` **24/24**（5622 m / 1283 s / 6 段 6/6 / 换电 5 次 / 5 次跨界位置与 x 恒 -7.15；三语对白与口型、店铺三语不回落、街区生命 14/4/动态数、D2–D6 环境声映射、0 错误）；`long-voice-review.cjs` **13/13**（story→mono→passer 自动调度、字幕/独立音量持久化、kind 标签、英文无 fallback）；`web-perf-long.cjs` **5/5**；`audio-objective.cjs` **10/10**（82 Ogg + 63 语音）；`play-smoke.cjs` **70/70**、`city-smoke.cjs` **56/56**、`audio-review.cjs` **22/22**、`iteration-review.cjs` **58/58**、`device-matrix-review.cjs` **7/7**、`content-visual-review.cjs` **9/9**、`model-precision-review.cjs` **12/12**；PWA **v16**（core 84 项 6.65 MB / assets 176 项 37.08 MB）。证据在 `验收/M0/第0批收口-20261221/`。下文历史章节中的「6 趟 × 937 m」「8 个 WAV」「32 段 / 12 角色 / sw v14」均已被本节取代。

深圳电鸡模拟器的 Web 成品线：复用 `web/showcase/` 的 Three.js r160 渲染底座，短线在 **852 m 长街 / 800 m 路线** 上按「下班回家」五段章节推进（S1 写字楼园区出口 → S2 商务区辅道 → S3 主干道三分离 → S4 电子市场步行街 → S5 城中村深巷到家），跑完整的操控、规则、**100 个事件库**、**100 条见闻录池**（65 事件见闻 + 35 街坊与长局规则，其中长局专属 10 条）、**四季 × 五时段 × 七种天气气候系统**、7 个结局、7 家店铺、**40 人 10 类行人 / 20 InstancedMesh + 12 辆行为车流**、常驻街景家具 427 件、主角雨披/车轮水雾/车灯/刹车灯/可见分叉闪电、自动降档、五层音频（82 项 Ogg，含 musicLead 动机轨）、HUD、拍照模式、PWA 离线（**v16**，预缓存 84 核心 + 176 素材）与结算闭环。**现行全程线长局（2026-12-21 收口）**是一条连续 5.6 km（5622 m）路线 D1 车公庙→D2 农林路→D3 华强北→D4 侨城东→D5 沙尾→D6 白石洲，6 段各 937 m、各有一种章节天气，跨边界原地切换（不重置位置/速度、不清已购店铺、不跳回起点），约 20–35 分钟，时钟 0.2x，换电 +35%/心态 +4，**归人六愿 6 条各 +3 心态**；D2–D6 由 `src/long_world.js` 生成独立街区/地标与街区生命（每街区 14 行人 + 4 车流 + 动态灯光），`src/route_map.js` 提供全程连续路线地图，`src/voice.js` + **63 段定制多语种角色 OGG（14 说话人 / 478.07 s / 三语全覆盖 / 口型立绘 / 独立语音音量与字幕开关）**取代旧 8 句 SAPI WAV。真实地图模式 `city.html` 同步补齐 **40 人 5 类行人 + 10 辆 2 类车流临停 + 16 打卡 / 8 补给 / 16 路遇 + 跨局城市行记 + 自动降档阶梯**，并接入共享五层音频与「声音/配乐」按钮（详见「2026-12-20 晚：内容深度、角色画面与声音合流」一节）。**2026-12-21 收口**：经典线主角换成 Antony 蒙皮 GLB + 电鸡细化、城市线视觉升级；旧「6 趟 × 937 m / 8 WAV / 32 段 / v13 / v14」细节见文末历史归档，不再作为现行口径。

## 启动

必须从**仓库根目录**起静态服务器（页面要 fetch `game/Assets/Config/` 与 `音频/`）：

```powershell
node web/checks/static-server.cjs
# 打开 http://127.0.0.1:<port>/web/play/index.html?seed=20261217
# 默认场景：夏 · 白天 · 晴（无参数即明亮日景）
# 气候组合参数：season=spring|summer|autumn|winter  time=day|golden|blue|night|late
#              weather=clear|cloudy|light-rain|storm|thunder|typhoon|humid（也可用 &condition=）
# 经典兼容场景：weather=night-rain|dusk-wet|day-clear|dusk-to-night（旧分享链接/回归入口）
# 长局：?mode=long 让「开始骑行」默认进全程线（连续 6 街区 5.6 km）；也可直接点开始界面右侧「全程线 6 段 · 5.6 km（连续 6 街区 · 20–35 分钟）」按钮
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
| 气候事件 | 事件库 46 → 58 → 80 → **100 个**（12 个 M1 配置源 + 88 个 `events46.js` 扩展；2026-12-20 晚新增 20 个：T16 校门口让行 / T17 桥下预判 / T18 喊停快递车 / T19 婚车队伍、R12 戴好头盔 / R13 听指挥绕行、W13 帮店主收棚 / W14 绕开反涌 / W15 雨后倒影、P18 借出雨衣 / P19 村口荔枝 / P20 修车摊打气 / P21 帮环卫阿姨照亮 / P22 让小哥先放 / P23 裁缝铺穿针、A11 停车捡手机 / A12 擦干后视镜、F16 灯光长廊 / F17 榕树下的粤剧 / F18 雨后的晚风，每个都带独立事件见闻，事件见闻 45→**65**）；`EVENT_CONTEXT` 按季节/时段/天气约束，`SECTION_EVENT_POOLS` 五段池（100 个 id 全部入池），`eventMatchesClimate()` 可经 `__play.climateEventEligible(id)` 查询 |
| 模拟 | 60 Hz 确定性：25 km/h 上限、4.5 s 0→20、3.2 m 干地刹车、1.8 m 最小转弯半径、≤18° 倾角、电量 1%/100 m；短线时钟 1 现实秒=1 游戏分钟；**100 个事件**（12 个 M1 配置源 + 88 个 `events46.js` 扩展，按五段事件池 + 气候上下文调度，段间隔 S1 20–30 s / S2 12–18 / S3 8–12 / S4 12–18 / S5 10–15；长局间隔 ×1.3 且自动事件优先未见过的事件）；**见闻录池 100 条**（65 条事件见闻 + 35 条规则/街坊见闻 `codex.js`：5 路段 + 7 店味道 + 4 季 + 5 时段 + 4 天气 + **10 条全程线专属 `CODEX_LONG`**：6 趟到站 / 六种天气 / 六趟 5.6 km / 三愿得偿 / 六愿皆成，时令类需连续骑行 20 s 解锁，`sim.js` 每 15 帧/结算/进店/换段/换趟强制判定）；**7 个结局**（今天不宜骑车 / 推车回家 / 罚款单 / 狼狈的一天 / 平凡的一天 / 体面的一天 / **夜宵局**：心态≥60、无罚款、短线 19:30 前（长局 23:00 前）到家且见闻含「夜宵局」，7 个结局各有自动化触发用例） |
| 全程线长局（现行） | **一条连续 5.6 km（5622 m）路线 = D1 车公庙 → D2 农林路 → D3 华强北 → D4 侨城东 → D5 沙尾 → D6 白石洲，每段 937 m，约 20–35 分钟**（真实时间整局自动回归 `virtual-playtest-long.cjs` 取证）；`LONG_LEGS` 6 章天气：晴 → 多云 → 小雨 → 暴雨 → 雷暴 → 台风前；时钟 0.2x，15:30 出发自然走过 ≥3 个时段；跨街区边界**原地切换**（保留 x/z/朝向/速度与 `shopsVisited`，不重置、不拼接回起点），到 z=-5580（`LONG_END_Z`）才结算；每次跨界换电 +35%、心态 +4、清违规/事件冷却、记录 `legSplits`；事件气候突变在长局被屏蔽；长局专属结算「6 / 6 段 / 中途换电 5 次 / 5622 m / 顺路心愿 N/6」与 `longBestTime/longRuns` 独立存档（不污染短线最佳）；`window.__play` 增 `startLong()/getModeInfo()/advanceSim()/getLegLog()/previewLongClimate()/longWorldInfo()/routeMapInfo()/longWarmInfo()/prewarmLongWorld()` 等，`getHud()` 增章节卡与 `chapterWish` 字段 |
| 归人六愿（长局） | 每段一条顺路心愿（`LONG_LEGS[].wish`）：D1 给阿婆捧个场（糖水铺）→ D2 帮小林带杯柠檬茶 → D3 落雨天吃口热的（华强北牛肉丸）→ D4 暴雨里稳稳穿过（本段 0 摔 0 罚）→ D5 入夜去便利店补给 → D6 带着好心情收工（23:00 前到家、心态 ≥80、无罚款）；达成即 `wishesDone` 记录、心态 +3（封顶 100）并写入专属达成文案；`legSplits` 记录每段 `wish/wishDone`；达成 ≥3 / 6 解锁「全程·三愿得偿」「全程·六愿皆成」见闻录；结算页显示「顺路心愿 N / 6」、六愿逐条 ✓/未成清单与按达成数收束的三段剧情副文案 |
| 内容深度（事件与见闻） | 100 事件（12 M1 + 88 扩展）+ 见闻录池 100（65 事件见闻 + 35 规则/街坊/长局规则）；新增 20 事件覆盖 T16–T19 / R12–R13 / W13–W15 / P18–P23 / A11–A12 / F16–F18，全部有 choices/outcomes/auto/default/context/pools 与独立见闻；`content-visual-review` 逐条强制触发 20 个新事件并核对见闻写入 |
| 街景道具与场景变体 | `street_dressing.js`：常驻 427 件街道家具（垃圾桶 21 / 消防栓 9 / 共享单车 36 / 护柱 28 / 花箱 16 / A 字立牌 14 / 长椅 9 / 雪糕筒 15，InstancedMesh 约 22 draw call，避开 7 家店铺门口 ±3.2 m）。夜市摊（长局第 4 趟起且非台风备防；18:00 后 / 第 5 趟起 / 雷暴提前亮灯）：6 摊、18 只暖灯、2 盏 PointLight（常驻 0→22 避免重编译）、30 个蒸汽粒子；台风备防（第 6 趟或 `condition=typhoon`，与夜市摊互斥）：沙袋 34、雨布 6、倒伏共享单车 7、警示围挡 8；第 1–3 趟与短线只有常驻家具 |
| 主角细节 | `hero_fx.js`：雨披（骑行挂 `rider`、步行街推行挂 `walker`，黄色半透明 0.66 + 兜帽 + 反光条，雨量 >0.25 且非第一人称显示）；车轮水雾（柔边圆形水滴贴图 Points 28 颗，湿地/雨天且车速 >1.6 km/h 且非推行）；前照灯锥 5.4 m + 地面光斑（入夜/蓝调/雷暴/台风且非第一人称）；刹车灯光晕 Sprite + 尾灯提亮（松刹恢复并适配 `applyPreset`）；可见分叉闪电（`strikeBolt` 在玩家前方 34–60 m 街道上空走廊 x∈±7.5 m 生成 9 段主干 + 3 分叉，0.44 s 复闪；`lightning(0.3)` 截图不再全屏过曝） |
| 输入/相机 | 键鼠 / 触屏 / 手柄；追尾 / 第一人称（隐藏骑手与风挡，车把 3D 数字仪表）/ 远景；两个电影镜头 `cine-side`、`cine-front`（触发后 3 s 自动回落，T03 迎面事件自动切迎面）；速度 FOV、抖动、Q 回头 |
| 音频（五层总线） | `web/play/audio/` **82 项 Ogg Opus（5.30 MB，清单 `manifest.json` 82 项）**，2026-12-20 晚经声音专家线全部 P5.1 舒适化母带（0 削波、TPK ≤ −1 dBFS、连续骑行 10 个稳态场景 −26~−22 LUFS），新增 `music_lead_stem.ogg` 主旋律动机轨与 33 项缺口/城市音效（事件 100/100 有 cue）：**5 轨 90 BPM 分层配乐**（main/lead/tension/rhythm/release，32 s 同速同调同锚点起播，main/tension 源接缝 0.0）+ **11 路环境层**（城市底噪/远车流/空调外机/主干道/夜街/暴雨/跨线桥/远处工地 + S1 园区/S4 步行街/S5 城中村，`HEAVY_RAIN_WEIGHT=0.65` 舒适化，S1 园区遮挡 ×0.78、S4 骑楼遮挡 ×0.62）+ **连续电机**（电频率 `f_e=5.0841 Hz/(km/h)` 两套 PeriodicWave 交叉 + saw body + 6 阶啸叫带通 + `motor_ride.ogg` 循环样本随速变调 + 胎噪/风噪/链条）+ 载具一次性（油门/刹车/转向/新国标喇叭）+ 事件 cue 映射（100 事件与结果反馈）+ 城市线 `CITY_CUES`（打卡/歇脚/评级短句）；`AudioMasterGuard` 对齐 Windows：阈值 −6 dB / 膝 6 / 2.5:1 / 8 ms / 220 ms / 软限幅端点 0.881；并发上限 ui 2 / sfx 4 / veh 2、同名 300 ms 防重入、uiClick 120 ms 节流、解码 10 s 超时、visibilitychange 挂起恢复；城市线 `city_main.js` 删除自建 AudioContext 与方波喇叭，接入同一 `createAudio()`（day/dusk/night/rain 四套配乐权重 + 顶部「声音」「配乐」按钮） |
| 街景生命 | **40 个行人 / 10 类 / 20 个 InstancedMesh**（`pedestrians.js` v3）：行走 8 类 commuter 4 / phone 4 / courier 4 / student 4 / elder 4 / kid 4（校服+红领巾+小黄帽）/ sanitation 3（环卫橙反光背心+扫帚）/ dogWalker 3（遛狗人+宠物狗 0.82 m 小跑/停步嗅地摇尾），固定 browser 5 / vendor 5；新增部件网格 hair/hat/vest/scarf/shoes(80)/dogBody/dogHead/dogTail/broom，实测帽盔 15 / 背心 7 / 红领巾 4 / 狗 3 / 扫帚 3；状态机 walk↔pause（玩手机驻足抬手亮屏）、browse↔phone 橱窗浏览切换、S4/S5 固定摊主、雨量 >0.3 时 34/40 人撑伞；**12 辆行为车流 / 2 类**（外卖·通勤）：2 辆逆行、外卖车临停、借道超车、减速礼让，另保留 11 m 横向避让；行道树共享 3 个 `MeshStandardMaterial` 按季节染色；`world.js` 店铺名去除真实品牌 |
| 自动降档 | 经典线：运行中帧率持续低于 `autofps`（默认 22 fps）达 `autoqsec`（默认 5 s）→ 自动关闭 GTAO/AO 并 toast「帧率偏低，已自动关闭环境光遮蔽（画质）」，`stats().autoDegraded/autoDegradedAt/autoDegradedFps` 可查；城市线：持续低于 24 fps / 6 s → 电影 → 均衡 → 流畅 逐级下调并提示，`autoQualityInfo()` 可查；`?autoq=0` 关闭，`lite=1` 按设计不启用；用于替代真机摸底的第一道保险 |
| 店铺互动 | 7 家沿街店铺（糖水铺/柠檬茶/牛肉丸/猪脚饭/肠粉/便利店/烧烤）：减速 ≤8.5 km/h 靠近提示，按 E 消费加心态/耗时；短线每店每局一次；**连续长局 7 家店沿 6 个街区分段分布（z=-22 / -1320 / -2420 / -3010 / -3820 / -3990 / -4230），每店全程只消费一次、已购记录跨街区保留** |
| 拍照模式 | `Tab` 暂停 + 隐藏 HUD + 取景框；拖动旋转、滚轮缩放、`Enter` 导出 JPEG 下载 |
| 存档 | 跨局 localStorage 见闻录 + 最佳记录；`SZDQ1-…` 校验存档码导出/导入（开始界面可粘贴恢复） |
| PWA/离线 | `manifest.webmanifest` + `icon.svg` + `sw.js`（缓存名 `szdq-web-play-v16`；两层预缓存：安装时缓存 `precache-manifest.json` 核心壳 **84 项 6.65 MB**（含 `src/long_world.js`、`src/route_map.js`、`src/voice.js`、`voice_manifest.json`、`lip_sync.json`），激活接管后并发 6 后台预热 `precache-manifest-assets.json` 素材 **176 项 37.08 MB**（含 82 项音频 Ogg、63 段定制语音 OGG、Draco 解码器、压缩 GLB、两枚 UI 字体、真实地图模式与主角/行人 GLB 等）；当前离线刷新可完整加载） |
| 图生3D | `scooter_sf3d_8k.glb` 已接入 S1/S2/S4 停放车（Draco 压缩 345 KB，`DRACOLoader` 本地解码）；`delivery_box_sf3d_8k.glb` Draco 226 KB；其余 4 件（骑手/摊车/行道树/三轮）受 SF3D 匿名 ZeroGPU 日配额限制，暂用程序化兜底并已在 `SF3D_AVAILABLE` 门控避免 404 |
| 调试 API | `window.__play`：`start/restart/startLong/setWeather/setClimate/getWeather/getClimate/climateEventEligible/lightning/clearLightning/rainbow/setCamera/cinematic/setPhoto/photoOrbit/photoZoom/photoCapture/interact/triggerEvent/choose/teleport/setClock/setSpeed/setCollisions/finish/exportSaveCode/importSaveCode/getState/getEvent/getHud/getCamera/getSections/setSection/stats/audioState/worldInfo/pedestriansInfo/ecologyInfo/trafficInfo/streetDressingInfo/heroFxInfo/codexInfo/getModeInfo/getChronicle/renderNow` 等；`getWeather()/getClimate()` 返回 `{selection, meta, transition, current:{exposure,sun,hemi,rain,wind,wetness,reflect,env,condition,...}, fx:{petals,leaves,debris,motes,rainbowSec,rainbowVisible}, brakeMul, lightningPulse, foliage}`；`ecologyInfo()` 返回 `{pedestrians:{count,archetypes,states,drawCalls,parts}, traffic:{count,states,kinds,wrongWay,overtakes,pullovers,yields}}`；`pedestriansInfo()` 另返回 `parts`/`items[].dog`；`streetDressingInfo()` 返回 `{baseProps,totalInstances,nightMarket,typhoonPrep,variant}`；`heroFxInfo()` 返回 `{poncho,spray,sprayLevel,brake,lamp,glow,beamVisible,poolVisible,bolt,ponchoMesh,ponchoOpacity}`；`codexInfo()` 返回 `{pool, titles, accum, unlockedCount}`；`getModeInfo()` 返回 `{long,leg,totalLegs,totalDistance,wishes,wishesDone,legWishes}`；`stats()` 含 `autoDegraded/autoDegradedAt/autoDegradedFps` |

## 模块

| 文件 | 职责 |
| --- | --- |
| `index.html` | HUD / 开始 / 暂停 / 结算 / 拍照取景框 / 触屏控件 / 存档码导入与样式 |
| `src/main.js` | 渲染管线（RenderPass → GTAO → Bloom → Grade → OutputPass）、固定步长循环、相机（追尾/第一人称/远景/2 电影/拍照轨道）、碰撞、事件/音频/HUD 绑定、3D 仪表、拍照导出、存档码、PWA 注册、`window.__play` |
| `src/sim.js` | 确定性 60 Hz 模拟、天气规则与连续时段曲线、组合气候规则/上下文与事件上下文过滤、违规检测、五段 `SECTIONS`/推车/收窄、事件调度（合并 100 事件）、7 家店铺、7 结局判定、见闻录接入（`tickCodex` 每 15 帧 / 结算 / 进店 / 换段强制判定，season/time/condition 连续骑行 20 s 累积）、**连续 5.6 km 长局**（`LONG_LEG_LENGTH=937/LONG_TOTAL_LENGTH=5622/LONG_START_Z=42/LONG_END_Z=-5580/LONG_LEGS/LONG_ROUTE_SEGMENTS/LONG_SHOPS/LONG_CLOCK_SCALE/LONG_HOME_DEADLINE`、`reset({long})`、`startNextLeg()` 原地跨界换电/心态/清冷却并保留位置与 `shopsVisited`、`longDistrictAt()/sectionAt()` 街区与子分区（D3b 步行街推行、D4b 涵洞高基、D6b 深巷）、累计里程与 `legSplits`、事件气候突变在长局屏蔽） |
| `src/long_world.js` | 连续长局 D2–D6 五个 937 m 独立程序化三维街区：D2 山姆路口天桥/仓储超市、D3 华强北牌坊/「中国电子第一街」电子屏/雨棚街、D4 侨城东高架/积水涵洞与高基带、D5 沙尾夜市 14 顶大排档棚/灯串、D6 白石洲村口牌坊/大榕树/防台沙袋/「白石洲 7 号·到家了」暖灯；每区独立 CanvasTexture 路面/立面/店招与 `applyPreset` 灯光联动；**每街区 14 行人 + 4 辆迎面电鸡车流（5 个 InstancedMesh，位置/撑伞/车灯逐帧更新）** + D3 电子屏呼吸/雨棚灯带、D4 爆闪灯/LED、D5 夜市灯泡/串灯呼吸、D6 门口暖灯/门灯微呼吸；`setDistrict(d)` 切换可见区，`prewarm(k, renderer, camera, scene)` 按真实灯光数量预编译该区 program 并 `initTexture`，`info()` 返回街区/地标/街区生命/动态元素数与 `warm` 预热记录 |
| `src/route_map.js` | 右上角全程连续路线地图（`#route-map` 640×336 Canvas、`#rm-toggle`、`#btn-map` / `T` 键显隐）：9 点 Catmull-Rom S 形路带按里程参数化，6 街区着色 + 6 节点「起点 车公庙 / 2 农林路 / 3 华强北 / 4 侨城东 / 5 沙尾 / 到家 白石洲」+ 地标文字、7 店方块、玩家指针按 `distance/5622` 连续插值；`info()` 返回显隐/图例/地标 |
| `src/voice.js` | 启动时 `initVoice()` 预加载 `assets/voice/voice_manifest.json` 与 `lip_sync.json`（**63 段 OGG / 14 说话人 / 中·粤·英全部 21+21+21**，总 478.07 s）：`playDialogue(base,{lang,kind,stage})` 播放 `<base>-<lang>`，创建 `#dialogue-layer` Canvas 200×220 口型立绘（14 位角色发型/帽子/围裙/眼镜/瞳色，随 30 fps 口型帧驱动下颌张口/4 种嘴型与眨眼、声波）、字幕、进度条；`#btn-lang` / `L` 键中→粤→英循环并重播活动对白；`kind` 标签区分剧情/主角独白（`阿明 · 第 N 段`）/街坊吆喝/店头招呼；语音独立设置 `szdq-voice-settings-v1`（`volume` 默认 0.88 / `subtitles` 默认开），暂停面板滑块与字幕按钮同步；导出 `initVoice/voiceReady/resolveClip/voiceInfo/voiceClips/getVoiceLang/setVoiceLang/cycleVoiceLang/shopVoice/playVoice/playDialogue/stopDialogue/getVoiceState/getVoiceSettings/setVoiceVolume/setSubtitles` |
| `src/climate.js` | 四季 × 五时段 × 七种天气：`SEASONS/TIMES/CONDITIONS`、`composeClimate({season,time,condition,clockSec})`（扩展 `showcase/presets.js` 的完整预设、颜色混合、条件/季节修饰、湿路反光/刹车/雨量/风/曝光/雾）、`blendPresets` 过渡、`eventMatchesClimate` 上下文约定与 `LEGACY_META/legacyPreset/selectionFromLegacy` |
| `src/climate_fx.js` | `createClimateFx(scene)`：花瓣/落叶/纸屑/浮尘 4 组 InstancedMesh + 程序化 CanvasTexture、随机闪电定时、彩虹弧 ShaderMaterial；`update()` 返回 `{lightning, counts, rainbow, rainbowSec}`，`burst()/setRainbow()/state()` |
| `src/events46.js` | 88 个扩展事件（12 M1 + 88 = 100 事件；T/R/W/P/A/F 六线，含 2026-12-20 晚新增 T16–T19 / R12–R13 / W13–W15 / P18–P23 / A11–A12 / F16–F18 20 条与各自事件见闻）、选择结果表、自动事件表、默认稳妥项、五段事件池、`EVENT_CONTEXT` 气候上下文规则 |
| `src/codex.js` | 35 条街坊/长局见闻录（5 路段 + 7 味道 + 4 季 + 5 时段 + 4 天气 + 10 条全程线专属 `CODEX_LONG`：6 段到站 + 六天气 + 六段 5.6 km + 三愿得偿 + 六愿皆成）与 `evaluateCodex(state,{climate,accum})` 判定；连同 65 条事件见闻构成总池 100 |
| `src/config.js` | 读取 `game/Assets/Config/` 18 个配置源 + 需求基准兜底 |
| `src/input.js` | 键盘 / 触屏 / 手柄统一输入抽象与边沿事件（E/C/Tab/Enter/1-3） |
| `src/hud.js` | DOM HUD、事件卡、暂停/结算面板、店铺提示、拍照 UI、配乐/画质按钮 |
| `src/audio.js` | 五层总线 Web Audio（music/amb/veh/sfx/ui → master → 压缩器 + AudioMasterGuard 软限幅 → 卷积混响）：异步加载 `audio/manifest.json` 82 资产（10 s 超时）、5 轨 90 BPM 分层配乐权重与相位同步（含 musicLead/城市四时段 MOOD_MUSIC）、11 路环境层/雨量/雷声、连续电机合成+样本层/胎噪/风噪/链条、载具一次性音效、100 事件 cue 与结果反馈、CITY_CUES、并发上限/防重入/冷却/可见性挂起；导出 `setSection/setPhase/setPaused/setPhotoMode/setActiveEvent/eventCue/outcome/crash/uiClick/uiConfirm/uiBack/photoShutter/payment/stamp/rest/ratingSting` |
| `audio/` | 82 项 Ogg Opus 资产（5.30 MB）+ `manifest.json`（逐文件响度/真峰值/接缝/码率与 `comfort_master=P5.1` 元数据），由 `tools/audio/build_web_audio.py` + `comfort_master.py` 可复现生成；离线审计 `tools/audio/analyze_web_audio.py`（650 项 0 失败） |
| `src/street_dressing.js` | 常驻街景家具 427 件（垃圾桶/消防栓/共享单车/护柱/花箱/A 字立牌/长椅/雪糕筒，InstancedMesh 约 22 draw call，避让店铺门口）+ 夜市摊变体（6 摊/18 暖灯/2 PointLight/30 蒸汽，长局第 4 趟起且非台风备防，入夜/第 5 趟/雷暴亮灯）+ 台风备防变体（沙袋 34/雨布 6/倒伏单车 7/围挡 8，第 6 趟或 typhoon，与夜市摊互斥）；`info()` 输出 `{baseProps,totalInstances,nightMarket,typhoonPrep,variant}` |
| `src/hero_fx.js` | 主角动态细节：雨披（骑行/推行两版，雨量 >0.25 且非第一人称）、车轮水雾（柔边圆形贴图 Points 28，湿/雨且速度 >1.6、非推行）、前照灯锥 5.4 m + 地面光斑、刹车灯光晕 Sprite + 尾灯提亮、可见分叉闪电（前方 34–60 m 街道上空走廊 x∈±7.5 m，0.44 s 复闪）；`update(dt,time,opts)` / `strikeBolt(playerZ)` / `info()` |
| `src/traffic.js` | 12 辆 2 类（外卖/通勤）AI 电鸡：循环再生、玩家附近 11 m 横向避让、2 辆逆行（x∈[-6.6,-6.1]、沿 +z）、状态机 cruise / overtake（同车道前车慢 0.4–5.5 m 时横移 0.85 m 借道 +12%）/ pullover（外卖车经店门口 50% 概率靠边停 4–7 s）/ yield（玩家正前方 1.2–6 m 时 30% 概率减速跟车），`info()` 输出行为计数与明细 |
| `src/pedestrians.js` | 40 名 10 类行人（commuter 4 / phone 4 / courier 4 / student 4 / elder 4 / kid 4 / sanitation 3 / dogWalker 3 / browser 5 / vendor 5），20 个 InstancedMesh（躯干/头/双腿/双臂/包/手机/头发/帽子/反光背心/红领巾/眼睛/鞋×2/狗身/狗头/狗尾/扫帚/伞面/伞杆，20 draw call）；状态机 walk↔pause、browse↔phone、S4/S5 固定摊主；环卫 pause 时扫地、遛狗人的狗在前方 0.82 m 小跑/停步嗅地摇尾；雨量 >0.3 时 34/40 人撑伞；`info()` 输出 archetypes/states/parts/items/umbrellaVisible |
| `sw.js` / `manifest.webmanifest` / `icon.svg` / `precache-manifest.json` | PWA 离线缓存与安装清单 |

三套天气预设与 `blendPresets()` 在 `web/showcase/src/presets.js`；场景/反射在 `web/showcase/src/world.js`（`street:'s3'` 参数化长街；`viewState.playMode` 时不覆盖主角车轮自转与第一人称隐藏件）。

## 自动回归

```powershell
cd web/checks
node play-smoke.cjs            # 本地 Edge（或 PW_CHANNEL=chromium 供 CI）

# 本地模拟 CI 无 GPU 软件渲染（SZDQ_SMOKE_LITE=1 跳过逐帧 GL/后处理/反射/阴影，截图前 renderNow 直出）
$env:SZDQ_SMOKE_LITE='1'; $env:SZDQ_BROWSER_ARGS='--use-angle=swiftshader,--enable-unsafe-swiftshader'; node play-smoke.cjs
```

当前 **70/70 通过**（GPU 与 lite 通道各 70 项），0 控制台错误 / 0 页面异常 / 0 失败请求 / 0 外部请求；自 2026-12-21 起 `play-smoke.cjs` / `city-smoke.cjs` / 各 `*-review.cjs` 默认写入**当次独立证据目录** `验收/M0/回归-<YYYYMMDD-HHmmss>/<子目录>/`（显式设置 `SZDQ_SMOKE_OUT` / `SZDQ_CITY_OUT` 可覆盖；公共助手 `web/checks/evidence.cjs`），不再改写 `验收/M0/Web成品线-五段章节-20261217/` 等历史证据。CI 工作流 `.github/workflows/web-play.yml` 设 `SZDQ_SMOKE_LITE=1` 与 `SZDQ_EVIDENCE_ROOT=验收/M0/CI-<run_id>`，依次跑 `play-smoke.cjs`、`city-smoke.cjs`、`continuous-probe.cjs` 并上传本次独立目录；`?lite=1` 仅限 CI/软件渲染，正常游玩不要带。

**自动化替代试玩 / 真机实测（2026-12-20 新增，`web/checks/`）**

```powershell
cd web/checks
node ecology-review.cjs          # 20 项：经典 40 人 10 类/20 mesh 与部件/雨伞 34、城市 40 人 5 类/9 draw call/雨伞 34、车流行为、自动降档（GPU，约 4 分钟；SZDQ_SMOKE_LITE=1 跳过自动降档）
node content-review.cjs          # 20 项：见闻录总池 100（65 事件 + 35 规则/长局 10）、100 事件池与逐条触发、5 段+7 店实机解锁、7 个结局逐一触发、归人六愿结构/三愿边界、城市 16 打卡/8 补给/16 路遇全可达 + 跨局行记
node content-visual-review.cjs   # 9 项（GPU，约 2–3 分钟）：100 事件/35 规则池、行人 v3 40 人 10 类 20 mesh 部件、427 件常驻街景、20 新事件逐条弹窗+见闻、雨夜骑行 雨披/水雾/车灯/行人撑伞、刹车灯光晕、可见分叉闪电、连续长局 D5 沙尾雷暴夜市 / D6 白石洲台风街区；6 张 1440×810 截图写入当次独立证据目录
node audio-review.cjs            # 22 项（GPU）：经典 12 + 城市 10 音频运行时断言（82 项解码、5 轨配乐/权重、AudioMasterGuard、电机频率、cue/张力、暂停 duck、城市 mood 四时段、声音/配乐按钮文案与状态）；离线审计 tools/audio/analyze_web_audio.py 650 项 0 失败
node device-matrix-review.cjs    # 7 项：1920×1080 / 1366×768 / 1280×720 / 844×390 触控 / 390×844 竖屏 + 城市 1920×1080·1366×768
node virtual-playtest.cjs        # 5 项：经典短线不传送不跳关，只按虚拟油门从开始骑到结算（约 4 分钟真实时间），验证五段/推行/电量/时钟/见闻录/结局/稳定性
node continuous-probe.cjs        # 24 项：连续 5.6 km 全程线定步进验收（只按油门从起点到 -5580：6 段/5 次跨界/换电 5 次/7 店与心愿/63 段多语种语音口型/三语店铺不回落/街区生命 14 行人+4 车流/动态元素/D2–D6 环境声/路线地图/0 错误）
node long-voice-review.cjs       # 13 项：63 段语音与三语覆盖、暂停面板音量/字幕开关持久化、开场 story-d1→mono-d1 与 D3/D5 独白/街坊吆喝自动调度、kind 标签、英文无 fallback、口型帧驱动
node city-data-contract.cjs      # 18 项：city-route.json 静态数据契约（version/origin/sources/route points+cum+geo/segments/counts/多边形形状），无需浏览器
node virtual-playtest-long.cjs   # 真实时间连续长局整局回归（约 22–26 分钟，只按油门 + 事件作答 + 到店减速购买，不传送/不加速）：20–35 分钟墙钟、6 段章节与天气、5 次跨界位置、7 店与归人六愿、事件逐条作答无罚款、对白/店铺语音、结算与稳定性
node web-perf-long.cjs           # 首帧预算与 D2–D6 预热专项：加载到 ready、菜单首帧耗时/calls/tris、5 街区预热耗时/纹理数、D1 起步 fps、D2–D6 首次切入帧间隔与 fps
node long-run-review.cjs         # 兼容入口：转交 continuous-probe.cjs（旧 6 趟断言已作废）
```

**2026-12-21 新增检查（`web/checks/`）**

```powershell
node model-precision-review.cjs  # 12 项：主角蒙皮 GLB/IK/头盔挂骨、电鸡细化、行人 v3.1、车流、427 家具、雨夜；24 采样性能预算；10 张截图（写入当次独立证据目录）
node experience-review.cjs       # 8 项：确定性加速/刹车/转向、追尾镜头抖动、首帧响应、lite 节流、六街区路线区分、稳定性
node audio-objective.cjs         # 10 项：82 Ogg 解码/削波/响度/循环/峰值 + 63 段定制多语种语音 OGG 形态与三语数量（读 voice_manifest.json）
node web-perf-long.cjs           # 预热/首帧/D2–D6 首次切入性能测量
```

## 状态与边界

- 画面/内容在本轮补齐**四季 × 五时段 × 七种天气气候系统**（默认夏·白天·晴）、季节粒子/闪电/彩虹、气候事件与 58 事件库，并完成界面重设计（收工·路牌与仪表）、雨天行人撑伞与行道树兜底升级；仍**不宣称达到 GTA6/3A 级**。
- 气候系统验收为「自动断言 + 1440×810 截图目检」：五段气候截图（默认夏白天晴、春、秋、冬蓝调小雨、夏白天雷暴闪电、春回南天、秋夜台风前、雨后彩虹）已归档；未做 HDR/实体手机屏拍照校色、未验证长时间自动轮换下所有 58×气候组合（当前为确定性组合抽样 + 事件上下文单测覆盖）。事件库自动轮换在气候上下文无匹配时放宽去重，不会断档。
- 音频已升级为五层总线并在 2026-12-20 晚对齐 Windows P5.1 舒适化母带（82 项 Ogg Opus / 5.30 MB；5 轨配乐含新增 musicLead、11 路环境层、连续电机、100 事件 cue、城市线共享引擎与四时段配乐权重；离线审计 650 项 0 失败、运行时 audio-review 22/22）；**听感与配乐审美仍待用户试听验收**——无声卡无头环境只验证了资产解码、总线状态、权重调度、电机频率/增益数值、母带 LUFS/TPK 客观指标与触发记录，未验证真实扬声器听感；真实移动 GPU/手机扬声器未测。离线试听样带 `验收/M0/Web声音补强-20261220/audio-demo-preview.mp3`（经典线）与 `city-demo-preview.mp3`（城市线四时段）是脚本用同批资产混音的参考，不是浏览器实时录音；语音层现有 63 段定制多语种角色 OGG（14 说话人 / 中粤英全覆盖，见上），未做人耳试听与母语审校。
- 音频源在 `音频/M1五层/` 与 `音频/电机声/`；`tools/audio/build_web_audio.py` 负责转码/原创合成并重写 `web/play/audio/`、`manifest.json` 与试听样带；改源后重跑脚本并跑一遍 `play-smoke.cjs`。
- 未做/未验证：KTX2（无 `toktx` 转码工具，仅落地 Draco）、真实移动 GPU 帧率（仅 844×390 视口模拟）、4 件 SF3D 资产（匿名 ZeroGPU 配额限制，程序化兜底）、录制编曲配乐（当前为程序化合成/分轨）。真实地图模式（下节）已落地高模骑手 + 骨骼 IK、9 个行人骨骼动画、GTAO + SSR + Bloom 后处理链与开放街区，但仍不宣称 GTA6/3A 级。

## 连续 5.6 km 长局（2026-12-21 现行）

- **路线**：一条连续 5622 m 路线，6 个 937 m 街区：D1 车公庙·深南辅道（复用经典 S1–S5 街景，含 S4 步行街推行）→ D2 农林路·晚高峰 → D3 华强北·电子市场（D3b 步行街推行）→ D4 侨城东大道·涵洞高基 → D5 沙尾路·雷暴夜市 → D6 白石洲·台风深巷。跨界只切天气/章节/场景，位置与速度连续；`distance = clamp(42 - z, 0, 5622)`，到 z=-5580 结算。
- **世界与地图**：D2–D6 由 `src/long_world.js` 独立建模（每区独立路面/立面/店招 CanvasTexture 与地标，并含 14 行人 + 4 辆迎面电鸡车流与街区动态灯光），D2+ 自动隐藏经典 `sections.root` 并停掉经典车流/行人；天空球与太阳阴影跟随玩家 z；`src/route_map.js` 路线地图按里程驱动指针与 6 节点/7 店/地标。长局开启主角路灯 `alwaysVisible`，经典线按预设开关以省着色开销。
- **店铺与心愿**：7 家店沿 5.6 km 分布（sugar -22 / tea -1320 / ball -2420 / rice -3010 / noodle -3820 / conv -3990 / bbq -4230），每家全程只消费一次，已购记录跨街区保留；归人六愿绑定 6 段并在跨界/到家时结算，+3 心态。
- **语音**：`assets/voice/` 为 **63 个 `.ogg`** + `voice_manifest.json`（version 3）+ `lip_sync.json`：14 位说话人（新增主角阿明 `me` 独白、街坊阿姨 `passer` 吆喝），总 478.07 s（mono 32 kHz；loudnorm −18 LUFS + alimiter 限幅，约 4.06 MB）；6 段剧情 × 中/粤/英 18 + 7 店 × 三语 21 + 6 段主角独白 × 三语 18 + 2 条街坊吆喝 × 三语 6；三语全覆盖、英文店铺不再回落中文。`src/voice.js` 负责播放、字幕、口型立绘、语种切换与独立语音音量/字幕开关；`main.js` 的 `maybeDistrictVoices` 在每段开场 ≥2.5 s 且无事件卡/店铺/其他对白时自动播出 `mono-dN`，D3 雨棚街 / D5 沙尾夜市附近自动播 `passer-d3/d5`。第 1 段剧情延后到长局首个画面渲染完成后起播（防慢机首帧编译掐断）。**未做人耳试听与母语审校**（粤语/英文仅自动化播报与字幕验收）。
- **性能预热**：长局首帧渲染完成并起播第 1 段剧情后 9 s，分帧 `prewarm(k)` D2–D6（按各自点光源数量 compile + `initTexture`），避免首次切入街区时重编译/上传纹理掉帧，也避免首帧编译阻塞掐掉开场语音；`web/checks/web-perf-long.cjs` 量测首帧预算、预热耗时与 D2–D6 首次切入帧间隔（最新 5/5：ready 13.96 s、菜单 26 ms、预热 221.1 ms/100 纹理、D1 35.1 fps、D2–D6 p95 ≤25.1 ms、0 错误）。
- **验收脚本**：`continuous-probe.cjs`（无渲染定步进连续骑完 5622 m，**24/24**）；`long-voice-review.cjs`（**13/13**，语音自动调度/设置/多语种）；`virtual-playtest-long.cjs`（真实时间只按油门 + 事件作答 + 到店减速购买，整局取证）；`web-perf-long.cjs`（预热/首次切入性能，**5/5**）；`audio-objective.cjs`（82 Ogg + 63 语音客观检验，**10/10**）；`long-run-review.cjs` 为转交 `continuous-probe.cjs` 的兼容入口。所有检查默认落盘到独立目录（`SZDQ_EVIDENCE_ROOT` 可统一指定），不再覆盖历史验收目录。
- **现行证据**：`验收/M0/第0批收口-20261221/`（`连续长局探针/`、`Web长局街区生命与语音/`、`Web长局实时回归/`、`Web性能预热/` 等）与 `任务看板.md` 2026-12-21 收口节；历史证据 `验收/M0/Web连续长局-20261221/` 保留作上一版 32 段语音对照。

## 历史归档：全程线 · 20–35 分钟长局（2026-12-20，已被上面的连续路线取代）

> 以下章节记录旧「6 趟 × 937 m 重复主街、每趟跳回起点、8 句 SAPI WAV、sw v13」的实现与当时验收，仅作历史追溯；其中所有「趟/每趟回起点/店铺重置/wav」描述均已作废。

- **入口（历史）**开始界面「开始骑行」右侧新增「全程线 6 趟 · 5.6 km 20–35 分钟」按钮（触屏与桌面同高，844×390 触屏四行气候 chips + 两个开始按钮 + 城市入口仍同屏无内部滚动）；URL `?mode=long` 时点「开始骑行」也进长局；结算页「再骑一次」与暂停页「重新开始」沿用当前模式。
- **玩法**：6 趟 × 937 m（800 m 主线 + 137 m 延伸段） 压缩街区（`LONG_LEGS`），每趟一个叙事章节 + 一种天气：下班出发(晴) → 云起绕路(多云) → 黄昏落雨(小雨) → 蓝调暴雨(暴雨) → 入夜雷暴(雷暴) → 台风前收工(台风前)；时钟 0.2x（1 现实秒 = 0.2 游戏分钟），15:30 出发 6 趟自然走过白天→黄昏→蓝调→入夜；每趟到站换电 +35%、心态 +4（上限 100）、位置回 S1 起点、违规/事件/店铺冷却清零（每趟可重新进店消费一次）、章节卡淡入 6.2 s + 天气 2.2 s 平滑过渡；每趟到站解锁一条「全程·」见闻录，另设「六种天气走一遭」「六趟 5.6 km 骑完」2 条，共 8 条长局专属见闻录。长局事件间隔放宽 1.3 倍并优先排未见过的事件（提高 80 事件的长线覆盖率）；事件自带的「天气突变/入夜」在长局不生效，保持章节天气与连续时钟。长局到家截止放宽至 23:00（短线保持 19:30），20:00 到家且无罚款、心态 ≥70 仍可「体面的一天」。
- **结算与存档**：结果页 kicker 标「全程线 6 / 6 趟」，统计追加「全程趟数 6 / 6 趟」「中途换电 5 次」，本地最佳显示「长局最快到家 + 全程 N 局」；`localStorage szdq_web_best_v2` 新增 `longRuns/longBestTime/longBestTimeSec`，不改写短线 `bestTime*`。
- **验收**：`long-run-review.cjs` **17/17**（快速逻辑：6 趟逐趟过界、换电/心态/天气/章节卡/店铺重置复购/8 条长局见闻录/结算 5622 m·6 趟·换电 5 次/时钟 0.2x 实测/?mode=long/20:00 长短线结局口径差异）；`virtual-playtest-long.cjs` **6/6**（真实时间只按虚拟油门不传送跑完 6 趟，约 25.3 分钟，验证墙钟 20–35 分钟、6 章 6 天气、时段推进、8 条见闻录、体面的一天、0 错误、不降档）。证据 `验收/M0/Web长局-20261220/`（两份 JSON、验收报告、6 张章节卡截图 + 暴雨步行街推行 + 结算截图）。
- **边界**：长局是「6 趟 × 937 m（800 m 主线 + 137 m 延伸段） 压缩街区」拼接，不是需求 5.6 km 连续新路线；6 趟共用同一街景，靠天气/时段/章节叙事/店铺重置/事件顺序制造差异；音频听感、镜头手感仍未改动。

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

## 2026-12-20 晚：内容深度、角色画面与声音合流

本轮回应「体量与重复度和角色与画面细节以及内容深度这几项要做好」，在经典线（主线）补三块，并与同期声音专家线合流（城市线只做不回退验证 + 接入共享音频引擎）。证据目录 `验收/M0/Web内容视觉-20261220/` 与 `验收/M0/Web声音补强-20261220/`。

- **内容深度**：事件 80→**100**（12 M1 + 88 扩展；新增 20 个 T16–T19 / R12–R13 / W13–W15 / P18–P23 / A11–A12 / F16–F18，各带独立事件见闻，事件见闻 65 条）；见闻录池 78→**100**（65 事件 + 35 规则/街坊/长局）；`CODEX_LONG` 8→**10**（新增「全程·三愿得偿」「全程·六愿皆成」）。长局每趟加一条「**归人六愿**」顺路心愿（糖水铺/柠檬茶/牛肉丸/暴雨平安/便利店补给/好心情到家），达成 +3 心态（封顶 100）并写独立达成文案；章节卡、暂停面板、结算页（「顺路心愿 N / 6」+ 六愿逐条 ✓/未成 + 按达成数收束的三段剧情副文案）全链路可见；`long-run-review` 覆盖三愿脚本路线（3/6）与六愿皆成路线（6/6）。
- **体量与重复度**：新增 `street_dressing.js`——常驻街景家具 **427 件**（垃圾桶 21 / 消防栓 9 / 共享单车 36 / 护柱 28 / 花箱 16 / A 字立牌 14 / 长椅 9 / 雪糕筒 15，约 22 draw call，避让店铺门口）；长局第 4 趟起出现**夜市摊**（6 摊 / 18 只暖灯 / 2 盏 PointLight / 30 个蒸汽粒子，入夜或第 5 趟或雷暴亮灯），第 6 趟或台风天气切**台风备防**（沙袋 34 / 雨布 6 / 倒伏共享单车 7 / 警示围挡 8），两种变体互斥；第 1–3 趟与短线只有常驻家具，长局每趟街景不再完全相同。
- **角色与画面**：`pedestrians.js` 重写为 v3——经典线 **40 人 10 类 / 20 个 InstancedMesh**（新增校服红领巾小黄帽 kid、环卫橙反光背心+扫帚 sanitation、遛狗人+宠物狗 dogWalker；新增部件 hair/hat/vest/scarf/shoes×2/dogBody/dogHead/dogTail/broom，实测帽盔 15 / 背心 7 / 红领巾 4 / 鞋 80 / 狗 3 / 扫帚 3；雨伞 34/40；环卫驻足时扫地、狗在前方 0.82 m 小跑/停步嗅地摇尾）。新增 `hero_fx.js`——雨披（骑行/推行两套）、车轮水雾（柔边圆形水滴贴图，替代方块点）、前照灯锥 + 地面光斑、刹车灯光晕 Sprite + 尾灯提亮、**可见分叉闪电**（玩家前方 34–60 m 街道上空走廊 x∈±7.5 m，9 段主干 + 3 分叉，0.44 s 复闪；`lightning(0.3)` 既能看到闪电又不再全屏过曝）。
- **声音专家线（合流）**：82 项 Ogg 全部重母带（5.30 MB、0 削波、TPK ≤ −1 dBFS、10 个连续骑行稳态场景 −26~−22 LUFS）；新增 `music_lead_stem.ogg` 主旋律动机轨（32 s / 90 BPM / A 小调）+ 33 项缺口/城市音效（事件 cue 100/100）；`AudioMasterGuard` 对齐 P5.1（−6 dB / 2.5:1 / 8 ms / 220 ms / 端点 0.881）；经典与城市线共用 `createAudio()` 五层音频，城市线补齐 day/dusk/night/rain 四套配乐权重、打卡/歇脚/评级短句与顶部「声音」「配乐」按钮，删除自建 AudioContext 与方波喇叭。详见 `验收/M0/Web声音补强-20261220/验收报告.md`。
- **合流修复**：`city.html` 新增两枚声音按钮后，844×390 触屏 `#top-actions` 因 `left:50%` 收缩把暂停/退出压到 42px → 改为 `width:max-content` 居中并 `flex-shrink:0`，58/58 自检通过；`sw.js` 升至 **v12** 并在 `CORE` 与 `precache-manifest.json` 补入 `street_dressing.js`/`hero_fx.js`（core 80 项 6.40 MB / assets 121 项 34.53 MB，82 个 ogg 全覆盖），修复离线刷新；`play-smoke.cjs` 同步 100 事件/40 行人 v3 断言，并把 S1 暴雨环境层权重阈值由 >0.5 放宽到 >0.35（`HEAVY_RAIN_WEIGHT` 0.95→0.65 且 S1 遮挡 ×0.78，实测 0.44）；`iteration-review.cjs` 事件进度断言改 X/100。
- **本轮自动化验证（GPU 1440×810，除注明外 0 错误）**：`content-review` **20/20**（lite=false）、`content-visual-review` **9/9**（6 张截图目检）、`long-run-review` **21/21**、`ecology-review` **20/20**、`play-smoke` **70/70**、`city-smoke` **56/56**、`iteration-review` **58/58**、`device-matrix-review` **7/7**、`audio-review` **22/22**（离线审计 650 项 0 失败）、`virtual-playtest` **5/5**、`virtual-playtest-long` 见 `验收/M0/Web长局-20261220/virtual-playtest-long.json`。
- **边界**：行人仍为实例化分段体而非骨骼蒙皮；夜市摊/台风备防为程序化几何+CanvasTexture；长局场景变体是静态切换（第 1–3 趟常驻家具 / 第 4–5 趟夜市摊 / 第 6 趟台风备防），不是逐帧动态演进；闪电是程序化分叉几何不是贴图特效；城市线本轮未升级角色/街景道具（只共享音频引擎并回归无回退）；没有人工试听、真人试玩与真机实测，声音「好听/有记忆点」仍待用户试听签收。

## 2026-12-21 专家团补短板收口

- **模型精度**：经典线主角换 Antony 蒙皮 GLB（35,114 tris / 7 蒙皮 prim / 映射 20 骨；IK 双手 ≤1.8 cm、双脚 0；头盔挂 `mixamorig_Head_06`），电鸡重写轮辋/轮毂电机/胎纹 bump/刹车盘/后视镜/风挡等（heroTris≈69,356 / heroMeshes 124）；`pedestrians.js` v3.1 胶囊四肢（仍 40 人 10 类 / 20 InstancedMesh）；`traffic.js` 12 辆 2 类胶囊/轮辋并用 `mergeGeometries` 合并静态网格（车轮保留滚动）。城市线 `city_main.js` `buildScooter` 整体重做（圆角车身/轮辋/胎纹/灯组/尾箱），`characters.js` 城市行人 v2.1 胶囊化（仍 9 InstancedMesh）、城市车流圆角车身 + 浅色轮辋（13 draw calls，仍 10 辆 2 类）。`model-precision-review` **12/12**（24 采样均值 fps 50.96 / calls 1804 / tris 2,217,401 / autoDegraded false；高态 2.94M tris / 2649 calls）；10 张截图 `验收/M0/Web模型精度-20261220/shots/`。诚实边界：经典线 AI 车流骑手/推车者、城市线 AI 车流骑手仍非蒙皮；两线行人无骨骼蒙皮/无曲面贴图；城市线电鸡无胎纹 bump。
- **长局路线**：`LONG_EXT_M=137`、`LONG_EXT_Z_END=-895`、`LONG_LEG_LENGTH=937`、`LONG_TOTAL_LENGTH=5622`；每趟骑到 S5 后进 137 m 延伸段；6 趟各有独立 `LONG_ROUTE_SEGMENTS`（深南辅道·车公庙段 / 农林路·晚高峰回路 / 华强北街·黄昏落雨 / 侨城东大道·蓝调暴雨 / 沙尾路·入夜雷暴夜市 / 白石洲深巷·台风前；地标/店铺/事件焦点池不重复）。`world.js` 补轻量尾段：详细街区仍到 z=-794，`-794..-910` 加简化立面 8 栋/侧 + 路面/人行道/路缘/标线（并入现有合并组，只多约 5.7 万 tris / 60 calls 高态），远景塔楼挪到 -910 后；`screenshots/exp-04-第1趟延伸段.png`、`exp-05-延伸段后段.png` 已目检。`long-run-review` 21/21、`virtual-playtest` 5/5（5622 m 六趟结算「体面的一天」、status 72、fpsAvg 55.3、见闻解锁 9）。边界：延伸段几何 6 趟相同，仍是同一主街 6 趟，不是全新地图；夜晚延伸段无路灯/行道树。
- **手感/镜头/语音**：`main.js` 抽 `driveFrame` 确定性步进，追尾相机阻尼位置 7→8.5 / 横向 5.2→6.2；`experience-review` 8/8（5.617 s 到 25 km/h / 321.65 m、满刹 1.417 s / 4.94 m、转向峰值 1.202 / 0.966 rad/s、镜头抖动均值 0.009 m、posAccel RMS 0.0016 m、lite 均值 116.1 fps、autoDegraded false）。`voice.js` + `assets/voice/*.wav` 8 条（leg1..6 + call-sugar/call-tea，16-bit/22.05 kHz，Windows SAPI Huihui 离线合成；`assets/CREDITS.md`），`audio-objective` 9/9。边界：桌面 TTS 自然度有限，无口型/多语种；3 个配乐 stem 首尾电平差 3–8.5 dB 待耳验；没有真人试玩/试听。
- **PWA**：`sw.js` **v13**，`precache-manifest.json` core 80 项 6.40 MB / assets 121 项 34.53 MB（含 `voice.js` 与 8 个 WAV）；`build-precache.cjs` 复核；`play-smoke` 70/70 复验离线刷新。
- **多端构建**：见 `验收/M0/多端构建与发布-20261220/验收报告.md`——Windows/WebGL/Android（debug 签名）本机构建成功，OpenHarmony/iOS 未构建，CI `android.yml`/`webgl.yml` 仍 queued（团结云私有 runner/内部 action），发布人工项与边界在报告里。
- **证据**：`验收/M0/Web模型精度-20261220/`、`验收/M0/长局路线与体验-20261220/`、`验收/M0/多端构建与发布-20261220/`（均含验收报告）。
