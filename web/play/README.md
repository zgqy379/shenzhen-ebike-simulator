# web/play · Web 端独立成品线（方案 B · S3 完整版）

深圳电鸡模拟器的 Web 成品线：复用 `web/showcase/` 的 Three.js r160 渲染底座，在 **852 m S3 长街 / 800 m 路线** 上跑完整的操控、规则、事件、音频/配乐、HUD、店铺互动、拍照模式、PWA 离线与结算闭环。

## 启动

必须从**仓库根目录**起静态服务器（页面要 fetch `game/Assets/Config/` 与 `音频/`）：

```powershell
node web/checks/static-server.cjs
# 打开 http://127.0.0.1:<port>/web/play/index.html?seed=20261217
# 可选参数：weather=night-rain|dusk-wet|day-clear|dusk-to-night  ao=0  dpr=1  nosw=1  touch=1
```

## 操作

- 键盘：`W/↑` 油门，`S/↓/空格` 刹车，`A/D` 或 `←/→` 转向，`F` 鸣笛，`E` 店铺互动，`C` 电影镜头，`Q` 回头，`V` 视角（追尾/第一人称/远景），`Tab` 拍照模式（`Enter` 拍摄），`1/2/3` 选择事件选项，`Esc/P` 暂停，`M` 静音
- 触屏：左下虚拟摇杆转向，右下油门 / 刹车 / 鸣笛踏板；店铺提示胶囊可直接点
- 手柄：左摇杆转向，RT 油门，LT 刹车，X 鸣笛，Y 视角，A 互动，B 电影镜头

## 已实现（S3 完整版）

| 模块 | 内容 |
| --- | --- |
| 场景 | 852 m 长街（122 栋楼 / 281 块店招侧招 / 20 盏路灯 / 行道树 / 停放车 / 线缆 / 远景塔楼），800 m 路线；showcase 默认 228 m 不受影响 |
| 四种天气/时段 | 雨夜霓虹（暴雨 ×1.4）、黄昏雨后（×1.2）、晴日街景（×1.0）、**黄昏→入夜**（18:00→19:15 对两套预设颜色/数值深度插值，刹车 1.2→1.4） |
| 模拟 | 60 Hz 确定性：25 km/h 上限、4.5 s 0→20、3.2 m 干地刹车、1.8 m 最小转弯半径、≤18° 倾角、电量 1%/100 m、1 现实秒=1 游戏分钟；12 个 M1 事件轮转（8–12 s 间隔、慢动作 + 6 s 倒计时、默认稳妥项）；6 种到家结局 |
| 输入/相机 | 键鼠 / 触屏 / 手柄；追尾 / 第一人称（隐藏骑手与风挡，车把 3D 数字仪表）/ 远景；两个电影镜头 `cine-side`、`cine-front`（触发后 3 s 自动回落，T03 迎面事件自动切迎面）；速度 FOV、抖动、Q 回头 |
| 音频 | 电机样本随速度变调循环 + 雨声底噪 + 鸣笛/事件提示/无人机/溅水 + **程序化 Lo-fi 配乐**（76 BPM 四小节和声/低音/琶音，可开关） |
| 街景生命 | 7 辆 AI 电鸡 + 共享几何轻量车流（12 辆，循环再生/避让）+ 14 个 InstancedMesh 行人（双向步行/步态） |
| 店铺互动 | 7 家沿街店铺（糖水铺/柠檬茶/牛肉丸/猪脚饭/肠粉/便利店/烧烤）：减速 ≤8.5 km/h 靠近提示，按 E 消费加心态/耗时，每店一次 |
| 拍照模式 | `Tab` 暂停 + 隐藏 HUD + 取景框；拖动旋转、滚轮缩放、`Enter` 导出 JPEG 下载 |
| 存档 | 跨局 localStorage 见闻录 + 最佳记录；`SZDQ1-…` 校验存档码导出/导入（开始界面可粘贴恢复） |
| PWA/离线 | `manifest.webmanifest` + `icon.svg` + `sw.js`（`precache-manifest.json` 76 项全量预缓存 + 运行时缓存）；当前离线刷新可完整加载 |
| 调试 API | `window.__play`：`start/restart/pause/resume/setWeather/setCamera/cinematic/setPhoto/photoOrbit/photoZoom/photoCapture/interact/triggerEvent/choose/teleport/setClock/setSpeed/setCollisions/finish/exportSaveCode/importSaveCode/getState/getEvent/getHud/getCamera/stats/audioState/worldInfo` 等 |

## 模块

| 文件 | 职责 |
| --- | --- |
| `index.html` | HUD / 开始 / 暂停 / 结算 / 拍照取景框 / 触屏控件 / 存档码导入与样式 |
| `src/main.js` | 渲染管线（RenderPass → GTAO → Bloom → Grade → OutputPass）、固定步长循环、相机（追尾/第一人称/远景/2 电影/拍照轨道）、碰撞、事件/音频/HUD 绑定、3D 仪表、拍照导出、存档码、PWA 注册、`window.__play` |
| `src/sim.js` | 确定性 60 Hz 模拟、天气规则与连续时段曲线、违规检测、S3 事件调度、7 家店铺、结局判定 |
| `src/config.js` | 读取 `game/Assets/Config/` 18 个配置源 + 需求基准兜底 |
| `src/input.js` | 键盘 / 触屏 / 手柄统一输入抽象与边沿事件（E/C/Tab/Enter/1-3） |
| `src/hud.js` | DOM HUD、事件卡、暂停/结算面板、店铺提示、拍照 UI、配乐/画质按钮 |
| `src/audio.js` | Web Audio：电机样本变速循环、雨声、鸣笛、提示音、程序化配乐调度 |
| `src/traffic.js` | 12 辆共享几何轻量 AI 电鸡（外卖箱、按 800 m 路线循环再生、避让） |
| `src/pedestrians.js` | 14 个 InstancedMesh 行人（4 个 draw call） |
| `sw.js` / `manifest.webmanifest` / `icon.svg` / `precache-manifest.json` | PWA 离线缓存与安装清单 |

三套天气预设与 `blendPresets()` 在 `web/showcase/src/presets.js`；场景/反射在 `web/showcase/src/world.js`（`street:'s3'` 参数化长街；`viewState.playMode` 时不覆盖主角车轮自转与第一人称隐藏件）。

## 自动回归

```powershell
cd web/checks
node play-smoke.cjs            # 本地 Edge（或 PW_CHANNEL=chromium 供 CI）
```

当前 **40/40 通过**，0 控制台错误 / 0 页面异常 / 0 失败请求 / 0 外部请求；16 张截图 + `result.json` 输出到 `验收/M0/Web成品线-S3-20261217/`。CI 工作流见 `.github/workflows/web-play.yml`（未在 GitHub Actions 实跑）。

## 状态与边界

- 画面/内容在本轮补齐 M1 范围与成品工程化缺口，仍**不宣称达到 GTA6/3A 级**。
- 未做/未验证：KTX2/Draco 压缩（缺转码工具/二进制）、真实移动 GPU 帧率（仅 844×390 视口模拟）、GitHub Actions 实跑、高模角色/骨骼动画/GI/SSR/开放世界街区、录制编曲配乐。
- 许可：Three.js r160（MIT）、Poly Haven 贴图（CC0）、SF3D 外卖箱（Stability AI Community License，见 `THIRD_PARTY_NOTICES.md` 与 `web/showcase/CREDITS.md`）；配乐与音效为程序化/项目内样本。