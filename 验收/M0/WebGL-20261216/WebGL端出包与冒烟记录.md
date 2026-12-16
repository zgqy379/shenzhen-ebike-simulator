# WebGL 端出包与浏览器冒烟记录（2026-12-16）

> 验证对象：团结引擎 WebGL 导出（需求 11.8 方案 A）｜证据目录：`验收/M0/WebGL-20261216/`
> 基线：本地 `main` `5a15298`（含 `b128951` 全部代码；需求文档 v0.6 将平台优先级正式改为 Windows → Web → 移动端）
> 所有路径为仓库相对路径；完整构建日志在本地工作区 `E:\sz-ebike-build`，未入库；本文件与摘录为 LF。

## 1. 结论

- **首次打通团结 WebGL 出包**：`BuildScript.BuildWebGL` 构建成功，`result=Succeeded`，整包 6.90 MB，0 错误 24 警告，耗时 9 分 42 秒。
- **浏览器实测可运行**：本地 `http://127.0.0.1:8766/index.html` 打开后进入 M0Demo（夜景道路、主角电鸡、AI 车流、HUD 正常显示），稳定后 `[M1-PERF] fps=119.8 frameMs=8.35 drawCalls=161 triangles=28549`，控制台 0 error。
- **键盘输入有效**：模拟按住 `W` 约 4.5 秒，HUD 车速从 0 到约 15 km/h、里程 16 m，骑手沿路前进。
- **未验证 / 未做**：WebGL 的配置同步 IO 与存档适配（当前 M0Demo 跳过六模块装配，暂未暴露）；触屏 WebGL、音频手势后起播、Safari/Firefox、M1 场景负载、静态托管上线。不把它们算作已完成。

## 2. 前置：WebGL Build Support 安装

- 编辑器原缺 WebGL 模块（`PlaybackEngines` 下只有 AndroidPlayer / OpenHarmonyPlayer / windowsstandalonesupport）。
- 从团结 Hub 的 `releases.json` 定位到与当前编辑器精确匹配的官方签名模块安装包 `TuanjieSetup-WebGL-Support-for-Editor-2022.3.62t20.exe`（698.4 MB，签名者：优三缔科技（上海）有限公司），下载到 `E:\sz-ebike-build\`。
- 因编辑器在 `D:\Program Files` 下、当前会话为中完整性（写 `PlaybackEngines` 被拒），通过一次性 UAC 提权 NSIS 静默安装（`/S /D=D:\Program Files\Tuanjie 2022.3.62t20`）安装成功（退出码 0）：`Editor\Data\PlaybackEngines\WebGLSupport` 约 3.4 GB（含 Bee / BuildTools / Variations）。**构建本身仍以普通权限运行，不用管理员跑 Unity。**

## 3. 构建结果

| 项 | 值 |
| --- | --- |
| 入口 | `game/Assets/Editor/BuildScript.cs` `BuildWebGL()`（菜单 Build/WebGL） |
| 命令 | `Tuanjie.exe -batchmode -quit -projectPath E:\sz-ebike-build\game -executeMethod BuildScript.BuildWebGL -logFile <log>`（`E:\sz-ebike-build\game` 为指向 `E:\深圳电鸡模拟器\game` 的 ASCII junction） |
| 场景 | `Assets/Scenes/M0Demo.unity`、`Assets/Scenes/M1_Segment.unity` |
| 设置 | `stripEngineCode=false compression=Brotli decompressionFallback=true linker=Wasm`（来自构建日志） |
| 结果 | `[BUILD] WebGL 结束：result=Succeeded sizeMB=6.90 time=00:09:42.6261764 errors=0 warnings=24` |
| 构建日志 | 本地 `E:\sz-ebike-build\webgl-b128951-20261216-165423.log`（约 324 KB）；关键行摘录见 `webgl-build-log-excerpt.log` |
| 输出目录 | `game/Build/WebGL/`（已被 `game/.gitignore` 的 `/[Bb]uild/` 忽略，不入库） |

### 3.1 产物清单

| 文件 | 大小 |
| --- | --- |
| `index.html` | 5,494 B |
| `Build/WebGL.loader.js` | 114,518 B |
| `Build/WebGL.framework.js.unityweb` | 约 79 KB |
| `Build/WebGL.data.unityweb` | 约 1.2 MB |
| `Build/WebGL.wasm.unityweb` | 约 5.6 MB |
| `TemplateData/*` | 默认模板图标 / 样式 / 进度条（10 个） |

### 3.2 两次构建经过（含一次误导性报错）

1. **第一次（15:39:30 启动）**：启动脚本阶段出现 7 条 `error CS0103: The name 'M0TouchState' does not exist in the current context`。查证为 Bee 的脚本清单缓存过期——日志里打印的 `Assembly-CSharp.rsp` 源文件列表只有 12 个 Runtime 脚本、缺 `M0TouchControls/HoldButton/State/SteerPad.cs`；随后 Tundra 判定清单需重建（`2000b0aE.dag`，15:48）重新编译成功（`Assembly-CSharp.dll` 15:48:34），构建继续推进到写 `WebGL.data.unityweb` 时因本机休眠/离线中断（15:53:50，data 文件 0 字节）。**不是代码编译错误。**
2. **第二次（16:54:29 启动，缓存已热）**：17:08:26 正常结束，`result=Succeeded errors=0`。

## 4. 浏览器实测

| 项 | 值 |
| --- | --- |
| 本地服务 | `python -m http.server 8766 --bind 127.0.0.1 --directory game/Build/WebGL`（后台 PID 198788） |
| 入口 | `http://127.0.0.1:8766/index.html` |
| 浏览器 | 内置 Chromium（bib），页面标题 `Tuanjie WebGL Player | 深圳电鸡模拟器` |
| 证据 | `01-初始加载-M0Demo.png`、`02-按住W4.5s-15kmh-16m.png` |

**控制台**：0 error；warning 为 `WebGL: INVALID_ENUM getInternalformatParameter/getParameter`（图形能力探测）、`AudioContext was not allowed to start`（浏览器自动播放策略，需用户手势后才起播）、`persistentDataPath` JS 同步 API 弃用提示。

**运行时性能日志（页面 console 中的 `[M1-PERF]`，本机核显 + 浏览器，非目标真机性能证据）**：

```
[M1-PERF] fps=1.6 frameMs=620.60 drawCalls=197 triangles=35829 p99Ms=1001.00 low1Fps=1.0 maxMs=1001.0
[M1-PERF] fps=1.3 frameMs=751.25 drawCalls=197 triangles=35829 p99Ms=1002.00 low1Fps=1.0 maxMs=1002.0
[M1-PERF] fps=44.6 frameMs=22.42 drawCalls=179 triangles=32189 p99Ms=793.00 low1Fps=1.1 maxMs=1001.0
[M1-PERF] fps=119.8 frameMs=8.35 drawCalls=161 triangles=28549 p99Ms=9.00 low1Fps=100.0 maxMs=11.0
```

前两窗为 WebGL 启动/着色器预热的慢帧；稳定后与 Windows 包同为约 120 fps。

**输入冒烟**：聚焦 canvas 后向 `document` 派发 `keydown KeyW`，等待 4.5 秒截图 → HUD 显示约 15 km/h、里程 16 m，再派发 `keyup KeyW`。证明 WebGL 端旧 Input Manager 键鼠路径可用。

## 5. 已知限制与后续

1. **配置与存档 IO 尚未做 WebGL 适配（真实缺口）**：`GameBootstrap`／`ConfigCatalog` 走 `Path.Combine(Application.dataPath, ...)` + `File.ReadAllText`／`Directory.GetFiles` 同步读盘，WebGL 无本地文件系统；当前 M0Demo 属遗留演示场景，`GameBootstrapAutoWire` 直接跳过装配（日志 `[WIR] 场景 M0Demo 属遗留演示场景…跳过装配`），所以尚未暴露。做事件/结算闭环（任务 #5、M1）前必须改为 StreamingAssets/UnityWebRequest 异步或 Resources 内嵌；Windows 包 `*_Data` 也没有 `Config/StreamingAssets`，是同一个缺口。
2. **模板外观**：默认团结 WebGL 模板带底栏 logo 与“深圳电鸡模拟器”文字，小窗口下 canvas 有横向滚动条；后续可换自定义模板（全屏自适应、去掉底栏）。
3. **音频**：`AudioContext` 警告为浏览器自动播放策略；首次点击页面后才会响，需在后续冒烟里确认电机声实际起播。
4. **未覆盖**：触屏 Web 浏览器、Safari/Firefox、M1 场景负载、压缩/加载时间、Cloudflare Pages 上线及单文件 25 MiB 限制（当前 6.9 MB 总量未触碰）。

## 6. 复现步骤

```powershell
# 构建（约 10 分钟，首次更久）
& "D:\Program Files\Tuanjie 2022.3.62t20\Editor\Tuanjie.exe" -batchmode -quit `
  -projectPath "E:\sz-ebike-build\game" -executeMethod BuildScript.BuildWebGL -logFile "E:\sz-ebike-build\webgl.log"
# 本地预览（从产物目录起静态服务）
python -m http.server 8766 --bind 127.0.0.1 --directory "E:\深圳电鸡模拟器\game\Build\WebGL"
# 浏览器打开 http://127.0.0.1:8766/index.html ，W/S/A/D 或方向键骑行
```