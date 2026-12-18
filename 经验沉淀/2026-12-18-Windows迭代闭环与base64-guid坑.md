# Windows 端迭代闭环与 base64-guid 坑（2026-12-18）

## 问题

1. P1 气候系统 v1 编辑器探针 `win-climate-probe.json` 全绿，但打包后 exe 日志是 `[CinematicLook] applied(... pools=0)`、`[WetRoad] 找不到 SZDQ/WetRoadOverlay shader`：W2 湿路叠加层与 W3 地面光斑在**真包里失效**。
2. 往 `game/ProjectSettings/GraphicsSettings.asset` 的 `m_AlwaysIncludedShaders` 追加两条（照抄 `.meta` 里的 guid）后重打包，仍 `pools=0`，构建产物体积/资源哈希与旧包几乎相同（只差 globalgamemanagers 24 字节）。
3. v1 天气「像晴日加雾」：暴雨/雷暴与晴 meanLum 几乎相同（65.8 vs 67.6），无雨幕、无调色。补做雨幕时又连踩三坑：
   - 发射盒不可见（`shape.scale=(18,0.1,18)` + `shape.rotation=(90,0,0)` → 实际是一张垂直薄幕落在相机 z 平面，boundsSize=(18.03,34.35,0.15)）；
   - 雨条太粗太实（startSize 0.035 / α0.5 像白色木棍）；
   - 切到无雨天气后残雨还要飘 0.9 s（`Stop()` 只是停止发射），把回南天截图拍进 496 个雨滴。

## 原因

1. 两个 shader 只被 `Shader.Find("SZDQ/...")` 动态引用，没有任何资源引用它们；Unity 打包会剔除没被引用的 shader —— 必须列进 Always Included Shaders。
2. **两个 `.meta` 的 guid 是 56 位 base64**（`DXNM5yul…=` 样式，Unity 6 风格），不是 2022.3 的 32 位 hex。Tuanjie 2022.3 读 `GraphicsSettings.asset` 的 `{fileID: 4800000, guid: …}` 时解析不了这种 guid，条目被静默丢弃。工程里这类 base64 meta 共 90 个（Editor/、EbikeDetail/、Resources/Audio、Resources/Fonts 等，hex32 为 460 个），之前 Android 线也踩过同类坑（"`.meta` guid 是 Unity 6 的 56 字符 base64，团结 2022.3 解析不了"）。
3. 天气 v1 只调了主光与雾；环境光、后处理曝光/饱和、雨幕都没接。雨幕坑的原因：粒子 `shape.rotation` 旋转的是"形状本身的朝向 + 发射方向"——`(90,0,0)` 把盒子的局部 Y 映到世界 Z、局部 Z 映到世界 −Y，所以水平薄板的厚度要写在第 3 个分量（局部 Z），而不是 Y；`Stop()` 默认 `StopEmitting` 保留存活粒子；`ColorAdjustments` 的叠加要在天气 Volume 上读时段 Volume 的加权基值再加增量（晴增量全 0）。
4. 探针 checks 缺雨幕/调色的客观断言，"没做也能绿"。

## 做法

1. `LightPool.shader.meta` → `guid: 9c1e5a7b3d2f4c6e8a0b1d3f5e7c9a2b`，`WetRoadOverlay.shader.meta` → `guid: 4f6d8b2a1c3e5f7091b2d4e6f8a0c2e4`（HEX32，全小写）；`GraphicsSettings.asset` 的 `m_AlwaysIncludedShaders` 写对应两条 `{fileID: 4800000, guid: …, type: 3}`，`m_LengthOfAlwaysIncludedShadersInInspector` 6→8。全仓只有 `GraphicsSettings.asset` 引用旧 guid，改完无悬挂引用。
2. `ClimateDirector` v1.1：`EnsureWeatherVolume()`（`M0_ClimateVolume`，priority 22，运行时 `CreateInstance<VolumeProfile>()` + `Add<ColorAdjustments>(true)`，读 `M0_TimeOfDayVol_From/To` 的 weight 加权基值加天气增量）、`RenderSettings.ambientIntensity = base × WeatherAmbientMul[wi]`、`EnsureRain()` 粒子（`M0_ClimateRain`，Stretch 渲染 `lengthScale=24`，`startSize=0.02`，α0.34，`shape.scale=(24,24,0.5)`、`shape.rotation=(90,0,0)`、`shape.position=(0,9,0)`，`Sprites/Default` 材质，`LateUpdate` 跟 `Camera.main`）；`rainEmit = RainRate>=0.1 ? RainRate : 0`（回南天 0.03 不落雨条），无雨且 `isPlaying || particleCount>0` 时 `Stop(true, StopEmittingAndClear)`。
3. 参数标定（按 meanLum 与「别像夜晚」）：`WeatherAmbientMul = {1, 0.93, 0.90, 0.78, 0.77, 0.85, 0.88}`，`WeatherPostExposureDelta = {0, -0.11, -0.15, -0.32, -0.34, -0.22, -0.22}`，对比/饱和/滤镜另表。
4. `WinClimateProbe` 加 `rainParticlesActive`（小雨/暴雨/雷暴/台风前有雨且粒子 >0；晴/阴/回南天无雨且 0 粒）、`weatherGradingActive`（暴雨/阴 pe 低于晴）、诊断日志 `LogRainDiagnostics`。
5. 迭代门禁 `tools/win_iteration_review.py`：4 份探针 pass + 两个 shader guid 在 AlwaysIncludedShaders + 构建 `result=Succeeded` 且 `error CS` 0 行 + 包内日志 `pools>=18`、含 wet 要 `[WetRoad] overlay ready`、含 climate 要 `[Climate] applied(`；输出 `验收/Windows/迭代闭环/review-*.json`、`review-latest.json`、`iterations.jsonl`，失败退出码 1。

## 证据

- 编辑器探针：`验收/Windows/P1-气候系统-20261218/win-climate-probe.json` pass=true（11/11）；meanLum 67.6 / 51.3 / 46.7 / 37.9 / 38.1 / 44.2 / 54.2 / 68.0 / 68.0；rainParticles 0/0/575/1984/2414/1480/0/0/0；九张 PNG 重拍。
- 构建：`.build-logs/win-iter/build.log` `result=Succeeded sizeMB=155.02 time=00:00:21.67`，`error CS` 0 行；`build-attempt1.log`（base64 guid 时）仍 `pools=0` 作反例留档。
- 包内：`.build-logs/win-iter/run-storm-wet.log`、`run-clear-wet.log`：`pools=18`、`[WetRoad] overlay ready; wetness=0.62; layer=6`、`[Climate] applied(...)`；稳态 105.8–111.2 fps / dc 957–993 / tris 2.46–2.50M（带 -wet-road；旧包无 -wet-road 119.8 fps / dc 726–745）。
- 门禁：`验收/Windows/迭代闭环/review-2026-12-18T06-01-44-062Z.json` 13/13；报告 `专家团审查报告-第1轮.md`、`问题清单.csv`。

## 顺带记住的坑

- `-m0-event-autoquit` 在包内 120 s 内不一定退出：跑够稳态 `[M1-PERF]` 样本后手动 `Stop-Process`。
- 用 `Start-Process -WindowStyle Hidden` 起 exe 会 `drawCalls=0 / fps 1000+`（不渲染、Shader.Find 也受影响），取证必须用可见窗口。
- PowerShell 里 `cd` 后 `[IO.File]::ReadAllBytes(相对路径)` 仍按进程原 cwd 解析，一律用绝对路径。
- `.build-logs/` 不入库，证据引用写相对路径。