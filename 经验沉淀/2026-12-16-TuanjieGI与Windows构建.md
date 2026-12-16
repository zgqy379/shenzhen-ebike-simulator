# 2026-12-16 TuanjieGI 模块缺失与 Windows 构建恢复

## 问题

Windows 构建（`BuildScript.BuildWindows`）在清过 `Library/Bee` / `Library/ScriptAssemblies` 后失败：URP 包内 `TuanjieGI.cs` / `DebugDisplaySettingsTuanjieGI.cs` 报 126 条 `CS1069`，提示 `UnityEngine.TuanjieGI.Manager` 被转发到 `UnityEngine.TuanjieGIModule`，但该程序集未引用。

## 根因线索

- 编译响应文件 `Unity.RenderPipelines.Universal.Runtime.rsp` 里有 `-define:UNITY_TUANJIEGI`，但没有任何 `UnityEngine.*Module.dll` 中的 `TuanjieGIModule`；旧的成功构建日志里该 DLL 只出现在 `Assembly-CSharp` 的 ILPP 引用里，URP 当时用的是旧的预编译产物。
- `Packages/packages-lock.json` 已有 `com.unity.modules.tuanjiegi@1.0.0`（URP 依赖，depth 1），`Library/PackageCache` 也有包，但 `GraphicsSettings.m_EnableTuanjieGI` 为 0、manifest 未直接声明。
- 只改 `GraphicsSettings` 为 1 仍失败；只把模块写进 manifest 仍失败；两者同时满足 + 清缓存后成功。

## 修复

1. `game/Packages/manifest.json` 显式加 `"com.unity.modules.tuanjiegi": "1.0.0"`（`packages-lock.json` 同步更新为 depth 0）。
2. `game/ProjectSettings/GraphicsSettings.asset` 的 `m_EnableTuanjieGI: 1`。
3. 清 `Library/Bee` 与 `Library/ScriptAssemblies` 后重跑 `BuildScript.BuildWindows`。
4. 同时修 `BuildScript.ConfigurePlayer()` 包名分组：补 `WebGL` 与 `iOS`，避免构建后 `ProjectSettings.expectedBundleIdentifier` 变成模板占位符 `com.SZDQ-Studio.---------------------`。修复后构建自动写入 `applicationIdentifier.WebGL` / `iPhone`，`expectedBundleIdentifier` 保持 `com.szdq.shenzhenebike`。

## 验证

- 构建：`result=Succeeded`、104.56 MB、1m13.78s、`error CS` 0 条；日志 `E:/sz-ebike-build/win-m0loop-target-2050.log`。
- 报告 `errors=100 / warnings=1063`：100 个 error 全部是 TuanjieGI 内置 compute shader 找不到 `Packages/com.unity.render-pipelines.high-definition/...` include（50 条 `Shader error` ×2），不是项目 C# 错误；warnings 多为 `M1FrameRatePolicy` 过时 API（CS0618）与测试工具 DLL 告警。**未清零**。
- 新包启动 25s 冒烟：`Player.log` 显示 M0Demo、事件闭环切片挂载、`GameBootstrap Running`、配置 36/241/0、稳态 119.8 fps / drawCalls 144–207 / triangles 24,911–37,651；无 Crash/Exception。退出码 124 为 `timeout` 主动结束。
- 证据：`验收/M0/Windows-Release-20261216/`；`WebIOChecks` 新增两条门禁（BuildScript 必须含 WebGL/iOS 分组、ProjectSettings 不得含占位包名）。

## 边界

- 100 条 HDRP include Shader error 仍待确认：是 TuanjieGI 内置资源与 URP 项目不匹配的噪声，还是会影响某条 GI 路径；Release 前应清理或显式抑制。
- 本次未重新做键鼠交互与截图（交互冒烟见 `验收/M0/Windows-20261216/`）；未做 Release 内存/冷启复测。
- 另一个并行会话的 `m0-loop` 工作树也复用了同一份工程设置/缓存修复；后续合并时注意 `manifest.json`/`packages-lock.json`/`GraphicsSettings.asset` 不要被回退。

## 2026-12-17 补记（归因校正）

清缓存后再次遇到同类 `CS1069`。复核日志发现 12-16 那次成功命中了 Bee 旧缓存（`[CacheHit ...]`），真正可复现的稳定条件是 **批处理命令显式带 `-buildTarget`**（Windows 用 `StandaloneWindows64`，WebGL 用 `WebGL`）；详见 `经验沉淀/2026-12-17-高细节美术升级与批处理构建目标.md`。
