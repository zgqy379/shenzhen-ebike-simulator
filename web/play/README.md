# web/play · Web 端独立成品线（方案 B）

深圳电鸡模拟器的 Web 成品线垂直切片：复用 `web/showcase/` 的 Three.js r160 渲染底座，在其上跑完整的操控、规则、事件、音频、HUD 与结算闭环。

## 启动

必须从**仓库根目录**起静态服务器（页面要 fetch `game/Assets/Config/` 与 `音频/`），例如：

```powershell
node web/checks/static-server.cjs            # 或任何以仓库根为根目录的静态服务器
# 打开 http://127.0.0.1:<port>/web/play/index.html?seed=20261217
```

旧 `web/` 需要单独起 `web/` 为根；`web/play/` 与 `web/showcase/` 都要求仓库根。

## 操作

- 键盘：`W/↑` 油门，`S/↓/空格` 刹车，`A/D` 或 `←/→` 转向，`F` 鸣笛，`Q` 回头，`V` 切换视角，`1/2/3` 选择事件选项，`Esc/P` 暂停，`M` 静音
- 触屏：左下虚拟摇杆转向，右下油门 / 刹车 / 鸣笛踏板
- 手柄：左摇杆转向，RT 油门，LT 刹车

## 模块

| 文件 | 职责 |
| --- | --- |
| `index.html` | HUD / 开始 / 暂停 / 结算 / 触屏控件与样式；importmap 指 `../vendor` 与 `../showcase/vendor/jsm/` |
| `src/config.js` | 读取 `game/Assets/Config/` 18 个配置源（handfeel、core_values、event_outcomes、penalties、event_spawn_rules、12 个 Events），带需求基准兜底 |
| `src/sim.js` | 确定性 60 Hz 模拟：骑行手感、电量/时钟、违规检测、S3 事件调度、选择后果、到家结局判定 |
| `src/input.js` | 键盘 / 触屏 / 手柄统一输入抽象，含测试用虚拟输入接口 |
| `src/hud.js` | DOM HUD、事件横幅、暂停/结算面板、toast |
| `src/audio.js` | Web Audio：电机样本变速循环、雨声、鸣笛、事件提示音 |
| `src/traffic.js` | 7 辆轻量 AI 电鸡（共享几何、外卖箱、循环再生、避让） |
| `src/main.js` | 渲染管线（RenderPass → GTAO → Bloom → Grade → OutputPass）、固定步长循环、相机、碰撞、事件/音频/HUD 绑定、`window.__play` 调试 API |

三套天气预设来自 `web/showcase/src/presets.js`；场景与反射逻辑在 `web/showcase/src/world.js`（`viewState.playMode` 时不覆盖主角车轮自转）。

## 自动回归

```powershell
cd web/checks
node play-smoke.cjs
```

Edge headless：桌面 1440×810 全流程（加载、配置、开始、加速、最高速、刹车、转向/倾角、视角、音频、T03/W01/R01 事件、暂停、性能、结算、重开、三天气截图）+ 移动 844×390 横屏触屏检查；输出 9 张截图与 `result.json` 到 `验收/M0/Web成品线-20261217/`。当前 25/25 通过。

## 状态与边界

- 技术上可玩闭环已通过；画面/规模仍不宣称达到 GTA6 或 3A 级。
- 未做：800 m S3 路线、黄昏→入夜连续时段、第一人称仪表盘、电影镜头、配乐、行人/店铺交互、拍照模式、PWA/离线、KTX2/Draco、CI、真机移动 GPU 帧率。
- 许可：Three.js r160（MIT）、Poly Haven 贴图（CC0）、SF3D 外卖箱（Stability AI Community License，见仓库根 `THIRD_PARTY_NOTICES.md` 与 `web/showcase/CREDITS.md`）。