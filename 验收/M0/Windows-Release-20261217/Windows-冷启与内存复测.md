# Windows 最终包冷启与运行内存复测（2026-12-17）

- 被测包：`game/Build/Windows/ShenzhenEbikeSim.exe`（2026-12-16 23:30 后最终构建，104.85 MB，含第 2 轮电机声、自动跑测驱动、随包 Noto Sans SC 字体、结算卡高度修正；构建日志 `E:\sz-ebike-build\win-font-summary-20261216.log` → `[BUILD] Windows 结束：result=Succeeded sizeMB=104.85 time=00:00:41.7018164 errors=100 warnings=1063`）
- 环境：本机 Windows，AMD Radeon(TM) Graphics 核显，1280×720 窗口非全屏
- 方法：连续 5 轮冷启动（每轮先删 `Player.log`，无残留进程）；启动参数 `-m0-event-autodrive -m0-event-autochoice -m0-event-autorestart`（后台自动骑行、自动选 C1、自动进第 2 轮，不抢焦点保持循环运行）；`Stopwatch` 从 `Start-Process` 到 `Player.log` 出现 `[M0Loop] 事件闭环切片就绪` 记为「就绪耗时」；持续运行 35 s 后读取进程 WorkingSet / PrivateMemorySize / PeakWorkingSet 与 `Player.log` 最后一条 `[M1-PERF]`，随后强制结束进程。
- 原始数据：`win-coldstart-5runs.json`

| 轮次 | 就绪耗时 (s) | 35s 存活 | WorkingSet (MB) | Private (MB) | Peak WS (MB) | 稳态 M1-PERF |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 4.16 | 是 | 326.5 | 441.9 | 326.5 | fps 119.8 / frameMs 8.35 / dc 169 / tri 28,530 |
| 2 | 3.98 | 是 | 333.2 | 443.4 | 333.2 | fps 119.8 / frameMs 8.35 / dc 161 / tri 26,722 |
| 3 | 3.95 | 是 | 326.7 | 441.4 | 326.7 | fps 119.8 / frameMs 8.35 / dc 167 / tri 27,682 |
| 4 | 4.03 | 是 | 325.7 | 444.0 | 325.7 | fps 119.8 / frameMs 8.35 / dc 167 / tri 27,682 |
| 5 | 3.93 | 是 | 322.9 | 440.7 | 322.9 | fps 119.8 / frameMs 8.35 / dc 167 / tri 27,682 |

- 汇总：就绪耗时中位数 **4.03 s**（范围 3.93–4.16 s）；35 s 时 WorkingSet 中位数 **326.5 MB**（322.9–333.2），Private 中位数 **441.9 MB**（440.7–444.0）；5/5 轮存活、`[M1-PERF]` 稳态均 119.8 fps（显示目标 120 Hz 档口径）、drawCalls 161–169、三角形 26,722–28,530；无崩溃/未响应。
- 结论：Windows 最终包冷启稳定在约 4 s 级、短时运行内存波动 <10 MB、稳态帧率稳定达到 119.8 fps；相比此前 25 s 冒烟（稳态 119.8 fps / dc 144–207 / tri 24,911–37,651）多了一组可复现冷启/内存基线。
- 边界：本轮每轮仅运行 35 s 主动游戏后强制结束，**不能替代 30 min soak 或内存泄漏定性**；`PeakWorkingSet64` 与 35 s 时 WorkingSet 相同是因为只在该时刻 `Refresh()` 读取后立即结束，未持续采样；Windows 下 119.8 fps 为 1280×720 性能档口径，不代表 4K/高画质或低端 GPU。

## 附：10 分钟连续运行 soak（同日，同包）

- 原始数据：`win-soak-10min.json`。同一最终包以 `-m0-event-autodrive -m0-event-autochoice -m0-event-autorestart`（不自动退出）连续运行 600.4 s，每 30 s 采样一次 WorkingSet / Private / 线程数 / 句柄数。
- 结果：全过程存活、`Player.log` 中 `Exception` 0 行；自动驱动完成 2 轮闭环（`completedRounds=2`，`-m0-event-autorestart` 只自动重开一次，第 2 轮结算后停在结算卡，未继续循环是自动驱动脚本边界，不是崩溃）。
- 内存趋势：30 s 时 WorkingSet 328.6 MB / Private 438.3 MB；60 s 335.5 / 443.9 MB（启动与首轮加载余量）；**90 s 起趋于平稳：WorkingSet 332.0–332.4 MB、Private 440.3–440.4 MB，到 600 s 仍为 332.4 / 440.4 MB，无持续增长**；线程数 96–98，句柄数 2506–2513，稳定无泄漏迹象。
- 边界：仅 10 分钟 Windows 桌面短时 soak，不能替代 Android 30 min soak / Native Heap 定性；停在第 2 轮结算卡后的 8 分钟是静态界面待机，不等价于持续骑行负载。