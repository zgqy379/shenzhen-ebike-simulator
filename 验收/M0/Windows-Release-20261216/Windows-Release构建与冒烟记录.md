# Windows Release 构建与启动冒烟记录（2026-12-16 晚）

- 日期：2026-12-16 20:50–20:54（北京时间）
- 引擎：团结 2022.3.62t20（Tuanjie 1.11.3）
- 基线：`main` `562d7aa` + 本工作区未提交的 `BuildScript` 包名修复、`Packages/manifest.json` 的 `com.unity.modules.tuanjiegi` 直接依赖、`GraphicsSettings.m_EnableTuanjieGI=1`
- 构建入口：`BuildScript.BuildWindows`（`BuildOptions.None`，非 Development）
- 命令：`Tuanjie.exe -batchmode -quit -buildTarget StandaloneWindows64 -projectPath E:\sz-ebike-build\game -executeMethod BuildScript.BuildWindows -logFile E:\sz-ebike-build\win-m0loop-target-2050.log`

## 1. 构建结果

| 项 | 值 |
| --- | --- |
| 结果 | `result=Succeeded` |
| 报告体积 | **104.56 MB** |
| 耗时 | **1 分 13.78 秒** |
| 报告 errors / warnings | **errors=100 / warnings=1063** |
| C# 编译错误 | **0**（日志无 `error CS`） |
| 产物 | `game/Build/Windows/ShenzhenEbikeSim.exe`（464,384 B，mtime 20:53） |

**关于 errors=100**：全部来自 TuanjieGI 内置 compute shader 找不到 HDRP include（`Packages/com.unity.render-pipelines.high-definition/...`），日志中 50 条 `Shader error in '..._kernel.compute'`，每条计 2 个 error；不是项目 C# 或 URP 资源编译错误，构建仍成功且玩家可运行。**未清零，Release 前应确认是否需要处理/抑制。** warnings=1063 主要是 `M1FrameRatePolicy` 的 `Resolution.refreshRate` / `Screen.SetResolution` 过时 API（CS0618）与测试工具 DLL 的字段解析告警。

## 2. 启动冒烟（新包）

用 `timeout 25s ./ShenzhenEbikeSim.exe` 启动，退出码 124（超时主动结束，非崩溃），`Player.log` 关键行：

```
[WIR] 场景 M0Demo 属遗留演示场景，保留 M0 老逻辑，跳过装配
[M0Loop] 骑行场景检测到 RiderController，已挂载事件闭环切片（PR-1~PR-3）
[Events] 事件系统就绪：1 个事件，配置错误 0 条
[M0Loop] GameBootstrap 状态 Running，配置文档 36 / 条目 241 / 错误 0，事件目录 1 个（过滤器 R01）
[M0Loop] 事件闭环切片就绪：第 1 轮开始，骑手 PlayerDianji，定点触发区间 80–120 m，终点 198 m
[M1-PERF] fps=1.4 frameMs=732.24 drawCalls=207 triangles=37651 ...（启动窗）
[M1-PERF] fps=119.8 frameMs=8.35 drawCalls=198 triangles=35831 ...
```

- 进入 M0Demo，事件闭环切片已挂载，`GameBootstrap` 配置 36 文档 / 241 条目 / 0 错误；日志无 Crash/Exception。
- 稳态约 119.8 fps、帧时 8.35 ms；drawCalls 144–207、三角形 24,911–37,651（25 秒短跑，非正式性能口径）。
- 本次只做启动与日志冒烟，**没有重新做键鼠交互/截图**；交互冒烟见 `验收/M0/Windows-20261216/`。

## 3. 同时修复的工程设置

- `BuildScript.ConfigurePlayer()` 之前只给 Android/Standalone/OpenHarmony 设包名；WebGL/iOS 构建后 `ProjectSettings.expectedBundleIdentifier` 被写成模板占位符 `com.SZDQ-Studio.---------------------`。已补 `ResolveGroup("WebGL")`、`ResolveGroup("iOS")`，本次构建后 `applicationIdentifier` 新增 `WebGL` / `iPhone` 两项，`expectedBundleIdentifier` 恢复 `com.szdq.shenzhenebike`。
- Windows 构建一度因 `UNITY_TUANJIEGI` 已定义但 `UnityEngine.TuanjieGIModule` 未被 URP 编译引用而报 126 条 CS1069；在 `Packages/manifest.json` 显式加入 `com.unity.modules.tuanjiegi: 1.0.0`、`GraphicsSettings.m_EnableTuanjieGI: 1` 并清掉 `Library/Bee` 与 `Library/ScriptAssemblies` 后恢复。

## 4. 证据

- `build-log-excerpt.log`：脱敏后的构建关键行（含 4 条 Shader error 样本、errors/warnings 统计）
- `player-log-excerpt.log`：新包启动 `Player.log`（已脱敏，LF）
- 完整构建日志本地：`E:/sz-ebike-build/win-m0loop-target-2050.log`（不入库，含本机路径）
