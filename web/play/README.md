# web/play · Web 端独立成品线（方案 B · 五段章节版）

深圳电鸡模拟器的 Web 成品线：复用 `web/showcase/` 的 Three.js r160 渲染底座，在 **852 m 长街 / 800 m 路线** 上按「下班回家」五段章节推进（S1 写字楼园区出口 → S2 商务区辅道 → S3 主干道三分离 → S4 电子市场步行街 → S5 城中村深巷到家），跑完整的操控、规则、**46 个事件库**、7 个结局、7 家店铺、音频/配乐、HUD、拍照模式、PWA 离线与结算闭环。

## 启动

必须从**仓库根目录**起静态服务器（页面要 fetch `game/Assets/Config/` 与 `音频/`）：

```powershell
node web/checks/static-server.cjs
# 打开 http://127.0.0.1:<port>/web/play/index.html?seed=20261217
# 可选参数：weather=night-rain|dusk-wet|day-clear|dusk-to-night  ao=0  dpr=1  nosw=1  touch=1  lite=1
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
| 四种天气/时段 | 雨夜霓虹（暴雨 ×1.4）、黄昏雨后（×1.2）、晴日街景（×1.0）、**黄昏→入夜**（18:00→19:15 对两套预设颜色/数值深度插值，刹车 1.2→1.4） |
| 模拟 | 60 Hz 确定性：25 km/h 上限、4.5 s 0→20、3.2 m 干地刹车、1.8 m 最小转弯半径、≤18° 倾角、电量 1%/100 m、1 现实秒=1 游戏分钟；**46 个事件**（12 个 M1 配置源 + 34 个 `events46.js` 扩展：20 自动 + 26 选择，按五段事件池调度，段间隔 S1 20–30 s / S2 12–18 / S3 8–12 / S4 12–18 / S5 10–15）；**7 个结局**（今天不宜骑车 / 推车回家 / 罚款单 / 狼狈的一天 / 平凡的一天 / 体面的一天 / **夜宵局**：心态≥60、无罚款、19:30 前到家且见闻含「夜宵局」） |
| 输入/相机 | 键鼠 / 触屏 / 手柄；追尾 / 第一人称（隐藏骑手与风挡，车把 3D 数字仪表）/ 远景；两个电影镜头 `cine-side`、`cine-front`（触发后 3 s 自动回落，T03 迎面事件自动切迎面）；速度 FOV、抖动、Q 回头 |
| 音频 | 电机样本随速度变调循环 + 雨声底噪 + 鸣笛/事件提示/无人机/溅水 + **程序化 Lo-fi 配乐**（76 BPM 四小节和声/低音/琶音，可开关）；AI 骑手在 SF3D `rider_scooter` 可用时替换为 GLB 模型 |
| 街景生命 | 7 辆 AI 电鸡 + 共享几何轻量车流（12 辆，循环再生/避让）+ 14 个 InstancedMesh 行人（双向步行/步态） |
| 店铺互动 | 7 家沿街店铺（糖水铺/柠檬茶/牛肉丸/猪脚饭/肠粉/便利店/烧烤）：减速 ≤8.5 km/h 靠近提示，按 E 消费加心态/耗时，每店一次 |
| 拍照模式 | `Tab` 暂停 + 隐藏 HUD + 取景框；拖动旋转、滚轮缩放、`Enter` 导出 JPEG 下载 |
| 存档 | 跨局 localStorage 见闻录 + 最佳记录；`SZDQ1-…` 校验存档码导出/导入（开始界面可粘贴恢复） |
| PWA/离线 | `manifest.webmanifest` + `icon.svg` + `sw.js`（`precache-manifest.json` **85 项**全量预缓存，含 Draco 解码器、压缩 GLB 与两枚 UI 字体；缓存名 `szdq-web-play-v5`）；当前离线刷新可完整加载 |
| 图生3D | `scooter_sf3d_8k.glb` 已接入 S1/S2/S4 停放车（Draco 压缩 345 KB，`DRACOLoader` 本地解码）；`delivery_box_sf3d_8k.glb` Draco 226 KB；其余 4 件（骑手/摊车/行道树/三轮）受 SF3D 匿名 ZeroGPU 日配额限制，暂用程序化兜底并已在 `SF3D_AVAILABLE` 门控避免 404 |
| 调试 API | `window.__play`：`start/restart/pause/resume/setWeather/setCamera/cinematic/setPhoto/photoOrbit/photoZoom/photoCapture/interact/triggerEvent/choose/teleport/setClock/setSpeed/setCollisions/finish/exportSaveCode/importSaveCode/getState/getEvent/getHud/getCamera/getSections/setSection/stats/audioState/worldInfo/pedestriansInfo/renderNow` 等 |

## 模块

| 文件 | 职责 |
| --- | --- |
| `index.html` | HUD / 开始 / 暂停 / 结算 / 拍照取景框 / 触屏控件 / 存档码导入与样式 |
| `src/main.js` | 渲染管线（RenderPass → GTAO → Bloom → Grade → OutputPass）、固定步长循环、相机（追尾/第一人称/远景/2 电影/拍照轨道）、碰撞、事件/音频/HUD 绑定、3D 仪表、拍照导出、存档码、PWA 注册、`window.__play` |
| `src/sim.js` | 确定性 60 Hz 模拟、天气规则与连续时段曲线、违规检测、五段 `SECTIONS`/推车/收窄、事件调度（合并 46 事件）、7 家店铺、7 结局判定 |
| `src/events46.js` | 34 个扩展事件（T/R/W/P/A/F 各线）、选择结果表、16 个自动事件表、默认稳妥项、五段事件池 |
| `src/config.js` | 读取 `game/Assets/Config/` 18 个配置源 + 需求基准兜底 |
| `src/input.js` | 键盘 / 触屏 / 手柄统一输入抽象与边沿事件（E/C/Tab/Enter/1-3） |
| `src/hud.js` | DOM HUD、事件卡、暂停/结算面板、店铺提示、拍照 UI、配乐/画质按钮 |
| `src/audio.js` | Web Audio：电机样本变速循环、雨声、鸣笛、提示音、程序化配乐调度 |
| `src/traffic.js` | 12 辆共享几何轻量 AI 电鸡（外卖箱、按 800 m 路线循环再生、避让） |
| `src/pedestrians.js` | 14 个行人（InstancedMesh：躯干/头/双腿 + 雨天 12 人撑伞的伞面/伞杆，共 6 个 draw call） |
| `sw.js` / `manifest.webmanifest` / `icon.svg` / `precache-manifest.json` | PWA 离线缓存与安装清单 |

三套天气预设与 `blendPresets()` 在 `web/showcase/src/presets.js`；场景/反射在 `web/showcase/src/world.js`（`street:'s3'` 参数化长街；`viewState.playMode` 时不覆盖主角车轮自转与第一人称隐藏件）。

## 自动回归

```powershell
cd web/checks
node play-smoke.cjs            # 本地 Edge（或 PW_CHANNEL=chromium 供 CI）

# 本地模拟 CI 无 GPU 软件渲染（SZDQ_SMOKE_LITE=1 跳过逐帧 GL/后处理/反射/阴影，截图前 renderNow 直出）
$env:SZDQ_SMOKE_LITE='1'; $env:SZDQ_BROWSER_ARGS='--use-angle=swiftshader,--enable-unsafe-swiftshader'; node play-smoke.cjs
```

当前 **48/48 通过**（普通 GPU 完整管线 66.0 FPS 雨夜 / 2092 calls / 1.65M tris；强制 SwiftShader `lite=1` 通道同样 48/48、模拟循环约 30 FPS），0 控制台错误 / 0 页面异常 / 0 失败请求 / 0 外部请求；截图 + `result.json` 输出到 `验收/M0/Web成品线-五段章节-20261217/`（可用 `SZDQ_SMOKE_OUT` 指定 `验收/M0/` 下子目录；本轮证据见 `验收/M0/Web视觉精修-20261217/`、`验收/M0/CI软件渲染-20261217/`）。CI 工作流 `.github/workflows/web-play.yml` 设 `SZDQ_SMOKE_LITE: '1'` 走软件渲染通道，已在 GitHub Actions 实跑通过（run `50087258477`，`64d1f29`，48/48，整个 job 3 分 31 秒含 Playwright 安装）；`?lite=1` 仅限 CI/软件渲染，正常游玩不要带。

## 状态与边界

- 画面/内容在本轮补齐五段场景、46 事件库、推车限行、扩展结局与 Draco 压缩，并完成界面重设计（收工·路牌与仪表）、雨天行人撑伞与行道树兜底升级；仍**不宣称达到 GTA6/3A 级**。
- 未做/未验证：KTX2（无 `toktx` 转码工具，仅落地 Draco）、真实移动 GPU 帧率（仅 844×390 视口模拟）、4 件 SF3D 资产（匿名 ZeroGPU 配额限制，程序化兜底）、高模角色/骨骼动画/GI/SSR/开放世界街区、录制编曲配乐。
- 许可：Three.js r160（MIT）、Poly Haven 贴图（CC0）、SF3D 电鸡/外卖箱（Stability AI Community License，**Powered by Stability AI**）、Google Draco 解码器（Apache 2.0），见 `THIRD_PARTY_NOTICES.md` 与 `web/showcase/CREDITS.md`；配乐与音效为程序化/项目内样本。