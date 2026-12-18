# Windows 端迭代闭环（取证 → 独立专家审查 → 改进包 → 复测 → 记账）

建立日期：2026-12-18　维护：本会话 agent　对应 Web 线：`web/checks/iteration-review.cjs` + `验收/M0/迭代闭环/`

## 为什么要有它

Windows 线第一版 P1 交付时，编辑器探针 `win-climate-probe.json` 全绿，但打包后的 exe 日志是 `[CinematicLook] applied(... pools=0)`：
两个只靠 `Shader.Find` 引用的 shader（`SZDQ/LightPool`、`SZDQ/WetRoadOverlay`）没有进包，W2 湿路叠加层与 W3 地面光斑在**真包里完全失效**，只在编辑器里生效。
"探针绿"不等于"包是对的"。所以 Windows 线需要和 Web 线一样的固定循环：**每轮都用同一套门禁与独立角色重新取证，不许口头说好。**

## 五个环节

| 环节 | 做什么 | 谁做 | 产物 |
| --- | --- | --- | --- |
| 1 取证 | 跑探针（编辑器）→ 打包 → 包内实机跑并留日志；每张图 / 每个 JSON 都进 `验收/Windows/` | 主 agent | 探针 JSON、截图、`.build-logs/win-iter/build.log`、`.build-logs/win-iter/run-*.log` |
| 2 独立专家审查 | 5 个角色**只看证据**（探针 JSON、截图、包内日志、源码）独立出问题清单，标 P0/P1/P2、给证据行号/路径；主 agent 不去解释 | 专家团（5 角色，见下） | `验收/Windows/迭代闭环/问题清单.csv`、`专家团审查报告-第N轮.md` |
| 3 改进包 | 主 agent 按 P0 → P1 → P2 排序做改动，每项写清"改了什么/为什么/如何验证" | 主 agent | 代码 / 配置 / 探针改动 + `经验沉淀/2026-12-18-Windows*.md`（如有踩坑） |
| 4 复测 | 重跑探针 + 重打包 + 包内重跑；跑 `tools/win_iteration_review.py` 门禁 | 主 agent | `review-<ts>.json`、`review-latest.json`、新截图/日志 |
| 5 记账 | 把评审行写进 `iterations.jsonl`、问题清单逐条回填 status、看板 / MEMORY / 决策记录更新、提交推送 | 主 agent | 看板一行、MEMORY 一节、迭代记录 |

## 独立专家团（Windows 线 5 角色）

| # | 角色 | 盯什么 | 必查证据 |
| --- | --- | --- | --- |
| 01 | 画质与光照 / 天气观感 | 昼夜与天气是否"一眼可辨"：晴 / 阴 / 小雨 / 暴雨 / 雷暴 / 台风前 / 回南天；是否像白天 / 黄昏 / 夜；雾、湿路、雨幕、闪电、阴影 | P1 九张 PNG、`win-climate-probe.json` 的 meanLum / saturation / postExposure / rainParticles、W3 时段图 |
| 02 | 技术与 QA / 构建发布 | 探针测的是不是玩家真拿到的东西；包内是否与编辑器一致；日志断言（pools、WetRoad、Climate）；编译错误；许可到期 | `.build-logs/win-iter/build.log`、`run-*.log`、`GraphicsSettings.asset`、`tools/win_iteration_review.py` 输出 |
| 03 | 性能 | draw call / 三角形 / 帧率 / 稳态是否退化；新加 Volume、粒子系统的开销 | `M1-PERF` 行、帧率样本 |
| 04 | 深圳文化与叙事合规 | 招牌、文案、街景是否符合需求红线（真实品牌清零、S4 步行街只能推车、虚构店名） | 截图目检 + 需求 3.4 / 美术约束 |
| 05 | 玩法与手感 / 可访问性 | 天气是否影响玩法（湿滑制动倍率、能见度）、HUD 气候行可读性、参数是否可由玩家或调试触及 | `RiderController.wetnessFactor`、`M0Hud`、`-climate=` 参数 |

角色的独立性要求：只引用证据路径与数字，不引用主 agent 的解释；每条问题必须带「证据」列（文件 + 字段/行号/数值）。

## 门禁（`tools/win_iteration_review.py`）

一条命令把分散证据汇成一张门禁单，有失败项退出码 1：

```
python tools/win_iteration_review.py
# 可显式指定：--build-log PATH --run-log PATH（可多次） --log-dir DIR --out-dir DIR
```

| # | 检查 | 口径 |
| --- | --- | --- |
| 1 | 4 份探针 JSON：W1 时段光照 / W2 湿路反射 / W3 城区亮度与日景 / P1 气候系统 | `pass=true` 且 `checks` 里没有 `false` 子项 |
| 2 | `SZDQ/LightPool`、`SZDQ/WetRoadOverlay` 两个 shader | 对应 `.shader.meta` 的 guid 必须出现在 `game/ProjectSettings/GraphicsSettings.asset` 的 `m_AlwaysIncludedShaders` |
| 3 | 构建 | `.build-logs/win-iter/build*.log` 最新一份：`result=Succeeded`，且 `error CS` 行数 0 |
| 4 | 包内运行：`CinematicLook` | 每条 `run*.log` 的 `[CinematicLook] applied(... pools=N)` 里 N ≥ 18（N=0 即 shader 没进包，P0 回归点） |
| 5 | 包内运行：湿路 | 文件名含 `wet` 的日志必须出现 `[WetRoad] overlay ready` |
| 6 | 包内运行：气候 | 文件名含 `climate/storm/rain/thunder/typhoon/humid/clear/cloudy` 的日志必须出现 `[Climate] applied(` |

产物（`验收/Windows/迭代闭环/`）：`review-<UTC 时间戳>.json`、`review-latest.json`、`iterations.jsonl`（每轮追加一行 ranAt/total/passed/failed/failedChecks）。

## 每轮 SOP

1. 读取 `任务看板.md` 顶部与上一轮 `review-latest.json`、`问题清单.csv`；确认许可（`Tuanjie_lic.ulf` 的 StopDate）。
2. 改代码 → 探针复跑（约 65–120 s；`Tuanjie.exe -batchmode -projectPath game -executeMethod WinClimateProbe.Run -logFile ...`，不加 `-quit`）→ 自己先看图（`Read` 九张 PNG）。
3. 打包（约 50–90 s）：`SZDQ_WIN_BUILD_DIR=.build-logs/win-iter/build` + `-nographics -buildTarget StandaloneWindows64 -executeMethod BuildScript.BuildWindowsW3`；日志出现 `[BUILD] Windows-W3 结束` 后清理滞留的 `Tuanjie*` 进程。
4. 包内实跑：`build/ShenzhenEbikeSim.exe -wet-road -climate=summer,day,storm -m0-event-autochoice -m0-event-autodrive -m0-event-autoquit -logFile .build-logs/win-iter/run-storm-wet.log`（120 s 不退出就手动结束进程）。
5. `python tools/win_iteration_review.py`（必须 0 失败）。
6. 专家团（5 角色）按上表重新看证据 → 更新 `问题清单.csv`（status：open / fixed / verified / partial / won't-fix）与 `专家团审查报告-第N轮.md`。
7. 记账：`任务看板.md` 顶部一行；`MEMORY.md` / `决策记录.md`（如有新事实/决策）；`经验沉淀/2026-12-18-Windows*.md`（如有踩坑）；提交推送。

## 当前状态（2026-12-18 第 1 轮）

- 门禁脚本：`tools/win_iteration_review.py`（已建，6 类检查）。
- 第 1 轮专家团问题：见 `验收/Windows/迭代闭环/问题清单.csv`；报告 `专家团审查报告-第1轮.md`。
- 第 1 轮改进包已做：①两个自定义 shader 列入 Always Included Shaders（根治 `pools=0`）；②P1 天气观感 v1.1：天气后处理 Volume（ColorAdjustments：曝光/对比/饱和/色滤镜）+ 环境光倍数 + 雨幕粒子（小雨/暴雨/雷暴/台风前发射，无雨即清残留）+ 闪电；③探针加 2 项客观断言（`rainParticlesActive`、`weatherGradingActive`）。