# 2026-12-16 五分钟闭环切片的 Windows 自动跑测与 ScreenCapture 模块坑

## 问题

1. 此前用 PowerShell 脚本抢前台 + 外部截屏验证 Windows 闭环，遇到用户桌面有全屏视频窗口时游戏拿不到前台，`SetForegroundWindow`/`HWND_TOPMOST` 均无效，外部截图只截到别的窗口；手动键鼠冒烟也无法在无人值守时复现。
2. 新增 `M0LoopAutoDriver.cs` 用 `ScreenCapture.CaptureScreenshot` 自动存证，但团结/Tuanjie 批处理构建报 `M0LoopAutoDriver.cs(134,9): error CS0103: The name 'ScreenCapture' does not exist in the current context`；同时 `game/Tools/compile-check.ps1` 却显示 15 个程序集全部通过，形成漏报。

## 原因

- 工程 `game/Packages/manifest.json` 是精简依赖清单，只显式列了 `com.unity.modules.tuanjiegi` 等模块，没有列内置的 `com.unity.modules.screencapture`，所以 Assembly-CSharp 编译时拿不到 `UnityEngine.ScreenCapture`。
- `compile-check.ps1` 的引用程序集直接取自 `game/Library/ScriptAssemblies` 里上次编辑器/构建产出的 DLL，不是按当前 `manifest.json` 重新解析的完整引擎模块集，因此对「缺模块」类错误会漏报；只有真正走一次 Tuanjie 批处理编译才暴露。

## 做法

- 在 `game/Packages/manifest.json` 的 `dependencies` 显式加入 `"com.unity.modules.screencapture": "1.0.0"`（锁文件会自动带入依赖 `com.unity.modules.imageconversion`）。
- 自动跑测驱动不用任何外部键鼠/截屏：`M0LoopAutoDriver` 通过命令行开关启用，`Application.runInBackground = true`，用 `RiderController.SetAutoDrive(true,1,0,0)` 自动给油，用现有 `-m0-event-autochoice` 走与 UI 按钮同一入口选择，用 `M0EventRideBridge.ChoiceActive` / `SummaryVisible` 判断阶段，用 `ScreenCapture.CaptureScreenshot` 自己截图到 `game/Build/Windows/Logs/`，用 `RestartRun()` 触发第 2 轮，`Application.Quit()` 退出。
- 固定启动参数：`ShenzhenEbikeSim.exe -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -m0-event-autodrive -m0-event-autochoice -m0-event-autorestart -m0-event-autoquit`。
- 跑前清空 `game/Build/Windows/Logs/m0-*` 与 `Player.log`，避免读到旧证据；跑完核对 `m0-auto-done.txt`（`runIndex=2`）、`m0-loop-rounds.json` 与 5 张截图真实画面。

## 证据

- 构建：`E:\sz-ebike-build\win-autodrive-20261216.log` → `[BUILD] Windows 结束：result=Succeeded sizeMB=104.57 time=00:00:39.8789269 errors=100 warnings=1063`，无 `error CS`。
- 实跑：约 48 s 自行退出，退出码 0；`[M0Loop] 本轮结算 轮=1 用时=32.2s 里程=198m 最高速=25.0km/h 钱包=-50 状态=0 分支=R01/R01-C1(靠边接受检查) 超时=False`；`[M0LoopAuto] 自动跑测完成，runIndex=2`。
- 归档：`验收/M0/闭环-20261216/`（`闭环验证记录.md`、`win-01-idle.png`…`win-05-round2.png`、`m0-loop-rounds.json`、`m0-auto-done.txt`、`win-player-log-excerpt.txt`）。
- 边界：自动选择只覆盖 R01-C1（靠边）；C2/超时分支、真实鼠标点击与键盘 1/2、R 重开仍靠此前手动冒烟与后续补测；WebGL 端尚未做同样自动化。