# M0 性能与稳定性补充报告（417abdc）

- 日期：2026-12-16
- 设备：OPPO Pad 3 Pro（OPD2401），Android 16 / SDK 36，arm64-v8a，横屏 3000×2120，420 dpi
- 包：`com.szdq.shenzhenebike` 0.1.0，**Development 构建**，提交 `417abdc`（IL2CPP，ARM64+x86_64）
- 性质：**高档真机参考数据，不是缺失的中端基准机证据**；Development 包数值不等同 Release。
- 关联：`../触屏骑行-OPPO-Pad3Pro-20261216-9b73688/`（触屏闭环）、`../../M1/真机-OPPO-Pad3Pro-20261215/`（旧包 soak 基线）、`../../M0/M0-验收记录-20261216.md`。

> 本报告只记录实测与可证伪结论。M0 场景为 200 m 直路、AI 10 / 对象池 14，**没有天气系统、多路段与“最重负载”**；因此“最重路段 + 天气 60 s”属 M1 口径，本报告不虚构该负载。

## 1. 结论速览

| 项 | 结果 | 判定口径 |
| --- | --- | --- |
| 触屏骑行闭环（油门/刹车/滑行/里程） | 已真机录屏验证，见 `9b73688` 证据目录 | 通过（高档机，功能闭环） |
| 冷启动·系统 starting window（`am start -W` WaitTime） | 5 次中位 **232 ms** | 仅启动窗口，非引擎可交互 |
| 冷启动·系统 Displayed / Fully drawn | 中位 **220 / 737 ms** | 系统口径 |
| 冷启动·进程→脚本场景就绪（`M1-FPS` 标记） | 5 次中位 **2711 ms**（2699–2760） | 本项目最接近“自举控件就绪”的口径 |
| 60 s 骑行聚合 `PERF60` | avg 53.2 fps、low1 9.8、最大帧 2175 ms | 被启动加载长帧污染，不能当稳态 |
| 启动后稳态 3 s 窗口（22 个） | 平均 **54.7**、最低 **49.7 fps**；后段稳定 50.0 fps/20.0 ms | 高档机 + 系统锁 50 Hz 下的参考 |
| Draw call / 三角形（稳态峰值） | **208 / 37,623** | 远低于高档预算，但场景极简 |
| 高刷 / 刷新率 API | 应用侧请求与模式枚举正常；SurfaceFlinger 实际仍 50 Hz | **未完全适配**，见 §5 |
| 30 min soak（run1，10:21–10:51） | 采样窗口内 PID 4762 不变，0 崩溃 / 0 ANR / 0 低内存查杀；PSS 209→275 MB | 进程稳定性通过；**内存增长趋势待定性**，见 §6 |
| 增强复跑 run2（10:58 起） | 前约 6 min 稳定（引擎窗中位 60 fps、两条 PERF60 56.8/57.0）；11:04–11:10 遭每分钟外部 force-stop 与 adb server 重启，**中断作废**，见 §9 | 未取得第二个 30 min 窗口（设备被其他自动化占用） |
| 中端 Android 基准机 | 无设备 | **未覆盖（硬件阻塞）** |
| 转向多点 / 滑行阻力 / 倾角手感 | 需人工实车主观判定 | **未验证** |
| 天气 / 多路段 / 最重负载、自动降档 | M0 不具备；降档属 M1 质量管理模块 | **未覆盖（范围/阶段阻塞）** |

## 2. 冷启动（5 次，全新进程）

原始数据：`cold-start.csv`、`cold-start-unity.csv`，逐轮日志 `logs/cold-*-logcat.txt`、`logs/cold-*-amstart.txt`。

| 口径（ms） | 1 | 2 | 3 | 4 | 5 | 中位数 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `am start -W` WaitTime | 233 | 232 | 233 | 222 | 215 | **232** |
| `am start -W` TotalTime | 229 | 227 | 230 | 218 | 212 | 227 |
| 系统 Displayed | 220 | 226 | 206 | 216 | 225 | 220 |
| 系统 Fully drawn | 720 | 745 | 754 | 737 | 714 | 737 |
| 进程→`M1-FPS Screen.SetResolution` | 2702 | 2722 | 2760 | 2711 | 2699 | **2711** |

说明：

1. `am start -W` 的 215–233 ms 与系统 Displayed 只代表 ColorOS starting window / 首帧窗口，**远早于 Unity 场景与自举控件就绪**，不能作为游戏可交互冷启时间。
2. `Start proc` 到 `[M1-FPS]`（AfterSceneLoad、场景与代码自举控件已创建的代理标记）约 **2.7 s**，是当前最保守的“进程→脚本场景就绪”参考。
3. 每个首轮性能窗口仍含约 **2167–2175 ms 的启动加载长帧**，因此“场景脚本就绪”与“渲染/资源完全平滑”之间仍有数秒加载抖动，需在 Release 包与资源异步化后复测。
4. 5 次 PID 均为全新进程，crash buffer 无 FATAL / signal。Development 包 + IL2CPP 首次加载，**不能直接等同 Release 冷启**。

## 3. 60 s 骑行帧分布

原始日志：`logs/ride60-logcat.txt`；解析序列：`ride60-perf.csv`（23 个 3 s 窗口）；末段截图 `05-骑行末段.png`。

一次完整 60 s 聚合：

```
[M1-PERF60] seconds=60.2 frames=3200 avgFps=53.2 p99Ms=20.00
            low1Fps=9.8 maxMs=2175.2 minFpsFromMaxFrame=0.5
            dcMax=208 triMax=37623
```

- `low1Fps=9.8` 与 `maxMs=2175.2` 由启动加载巨帧贡献，**不代表骑行稳态**。
- 剔除含 >100 ms 长帧的启动窗口后，22 个稳态窗口：平均 **54.7 fps**、最低 **49.7 fps**、窗口 p99 帧时最大 40 ms（启动后第二、三窗仍有 33–43 ms 残余抖动），随后稳定在 **50.0 fps / 20.00 ms / p99 20 / low1 50 / max 20**。
- draw call 约 105–208、三角形约 17,569–37,623（车辆到道路尽头、AI 位置变化后负载回落）。
- 采样方式：启动 9 s 后注入 4 次 7 s 油门 swipe；受 200 m 直路限制，后段为边界顶住 + 场景渲染 + AI 运行负载，**不是 60 s 持续真实骑行**。
- 设备系统显示模式被 ROM 固定在 50 Hz（见 §5），因此稳态上限即 50 fps；该数据不能证明 60/120/144 Hz 下的表现。

## 4. 30 分钟稳定性（run1）

采样器：`tools/m1-verify/perf_sampler.py`；自动报告 `soak30/m1-perf-report.md`、数据 `soak30/m1-perf-data.json`、原始 `soak30/raw/`。

- 采样器记录窗口 1800 s，应用 PID 4762 在采样周期内不变；crash buffer、events buffer、`dumpsys activity exit-info` 均**无崩溃 / ANR / 低内存查杀**。
- `exit-info` 显示 PID 4762 死于 **10:51:51 的外部 `FORCE_STOP`（USER REQUESTED, subreason=21）**，发生在采样器 10:51:49 写出报告之后；随后的 13525→13805 同样是外部 force-stop/重启。**这些不是 soak 窗口内崩溃**，但来源不是采样器（脚本仅在开局 force-stop 一次），疑似设备上的其他 adb/人工操作；长测期间应避免并行操作同一设备。
- 内存（采样器实际记录到 1521.7 s，约 25.4 min；因 6 s 巡航 swipe 阻塞拉长间隔，且结束末点缺失，增强版已修复并复跑）：

| t(s) | PSS MB | Native MB | Graphics MB | Java MB |
| ---: | ---: | ---: | ---: | ---: |
| 0 | 209.4 | 21.4 | 12.0 | 13.1 |
| 300.3 | 237.3 | 33.2 | 14.2 | 23.9 |
| 608.7 | 238.8 | 45.5 | 14.2 | 13.1 |
| 917.0 | 251.4 | 57.7 | 14.4 | 13.1 |
| 1217.0 | 273.4 | 69.1 | 14.4 | 23.8 |
| 1521.7 | 274.6 | 80.7 | 14.7 | 13.1 |

- 总 PSS 275 MB、结束 RSS 约 413 MB，**绝对水位远低于高档预算**；Graphics 与 Java Heap 平稳。
- **Native Heap 列近似线性增长（约 21→81 MB，每 5 min +11~12 MB）**。仅凭 dumpsys 不能判定是真实泄漏还是 Unity/分配器保留高水位：需要更密采样、更长时长与 Unity Memory Profiler / native 分配回溯。该项**不能记为“内存无持续增长通过”**，列为 M1 前的观察项（见 §7）。
- 温度未采到：ColorOS 16 的 `thermalservice`/`battery` 字段与脚本正则不匹配（增强版已保存原始输出待离线解析）；电量恒定 95%，测试期间设备由 USB 供电。
- 自动报告中的“卡死 1：整个窗口 0 帧”是**工具误报**：SurfaceFlinger 图层为 `SurfaceView[...] (BLAST)`，`--latency`/gfxinfo framestats 未解析出帧；同期 PID/RSS 正常，结束前日志仍有 `60.0 fps / 16.67 ms / dc 208`。增强版改为持续落盘 logcat 并直接解析 `M1-PERF/PERF60`。

## 5. 高刷 / 帧率策略现状

- `M1FrameRatePolicy` 在 Development/显式参数下设置 `vSyncCount=0`、`targetFrameRate=60`，并通过 `Screen.SetResolution(w,h,fullscreen,preferredRefreshRate)` 请求显示模式、枚举 `Screen.resolutions` 打印支持列表（提交 `f6a2a15`、`417abdc`）。
- 真机日志：`Screen.SetResolution 3000x2120 preferredRefresh=60Hz; current=3000x2120@60Hz`，并枚举到 30/48/50/60/90/120/144 模式；应用侧 API 调用与返回正常。
- 但 `dumpsys display` 的 SurfaceFlinger 活动模式在测试期间仍为 **50 Hz**（`mActiveModeId=4` / peakRefreshRate=50）；临时 `settings put system min_refresh_rate 60` 并重启应用仍未拉出 50 Hz，**对照后已恢复原值 `0.0`**。
- 结论边界：
  - 不能宣称“144 Hz/高刷已适配”或“SF 已切到 60”；`Screen.currentResolution@60` 只是请求/枚举口径，不是合成器实际模式。
  - 精确 `WindowManager.LayoutParams.preferredDisplayModeId` JNI 路径（首版因 `UnityEngine.AndroidJNIModule` 玩家程序集引用失败而改为 Screen API）、ColorOS 应用刷新率白名单/游戏空间策略、正式分档与温度自动降档，均留待 M1 质量管理模块或人工在系统设置中确认。

## 6. 测试负载性质（避免误读 30 min）

受限于 200 m 直路与无循环路网，巡航输入是每 7 s 注入一次 6 s 油门 swipe；车辆到尽头后表现为边界顶住 + 持续场景渲染 + AI/对象池运行 + 周期触摸输入。它能验证**进程存活、基础渲染与内存随运行时长的趋势**，但不等同 30 min 连续真实骑行，也覆盖不到路口、转向、刹车、车流交互与天气负载。

## 7. 后续必办（按优先级）

1. **内存趋势定性**：用增强采样器（`--mem-interval 120`、持续 logcat、exit-info）复跑 30 min；若 Native 仍近似线性增长，接 Unity Memory Profiler 对比快照（重点：音频/电机声、AI 状态、轨迹/粒子、日志字符串、纹理上传）。
2. **持续帧分布**：从持续 `logcat-stream` 解析全程 `M1-PERF/PERF60`，区分启动长帧与稳态，输出 30 min 帧率/长帧时间线。
3. **中端基准机**：当前所有帧率/冷启/内存均为高档 OPPO；验收标准要求的中端 Android 60 s ≥30 fps 仍需对应硬件。
4. **手感与多点**：左半屏摇杆 + 油门多点、松油门滑行阻力、转向半径/压弯倾角需人工实车判定；UI 改版后需重新标定触控坐标。
5. **M1 口径项**：天气三态、多路段/最重负载、自动降档与帧率分档、危险事件超时语义（见 `规划/M0-五分钟可玩闭环方案-骑行事件结算.md` §5）。
6. **Release 复测**：Development 包冷启与包体（66 MB）不代表 Release；出 Release/IL2CPP 裁剪包后重测冷启与内存。

## 8. 本目录数据索引

- `ShenzhenEbikeSim-m1perf-417abdc.apk`：测试包归档（**不入库 Git**，66 MB）。
- `cold-start.csv` / `cold-start-unity.csv`：冷启动五轮双口径。
- `ride60-perf.csv`：60 s 采样解析出的 23 个性能窗口。
- `logs/`：冷启动与 60 s 原始 logcat、am start 输出、soak 启动日志。
- `soak30/`：首轮 30 min 采样器报告、JSON、gfxinfo 与末段 logcat。
- `soak30-run2/`：增强采样器复跑产物（**中途被外部 force-stop 循环打断，未跑满**，见 §9）；其中 `engine-perf-lines.txt` 为稳定期引擎帧行，`raw/exit-info.txt` 为系统退出记录，`raw/logcat-stream-1.txt` 为约 18 MB 全量日志（不入库）。

## 9. run2 增强复跑中断记录（设备争用，非应用崩溃）

为补齐 run1 的内存末点、持续帧日志与退出原因，用增强版 `perf_sampler.py`（`--mem-interval 120`、持续 `logcat`、PID/exit-info 留痕）于 10:58:43 启动 run2（采样器 PID 143892，应用初始 PID 17594）。

- 10:58–11:04 约 6 min 稳定：解析出 111 个 `M1-PERF` 窗口，fps 中位 **60.0**、帧时中位 16.67 ms；两条完整 `PERF60`：`avgFps=56.8 / 57.0`，`dcMax=208`、`triMax=37617`；`low1≈9.9` 与 `maxMs≈2140–2156` 仍全部来自启动加载长帧，稳态无新增 >100 ms 长帧（10 条长帧集中在启动阶段）。
- 11:04:35 起，系统 `exit-info` 连续记录外部停止：PID 23512（11:04:35）、23839（11:05:35）、24408（11:06:34）、24952（11:07:36）、25607（11:09:50）、26508（11:10:20）等，**全部为 `reason=10 USER_REQUESTED / subreason=21 FORCE_STOP`，crash buffer 为空**；期间 adb server 进程也被重启，导致持续 logcat 连接在 11:04:52 后断流。
- 该节奏与采样器无关（脚本仅在开局 force-stop 一次，单局 1800 s 未到点），判断为**另一 adb 自动化会话/定时任务或人工在同一设备上反复启动-停止应用**。为避免互相注入输入与反复重启，已主动停止本会话的 run2 采样器（11:13 左右），未再争抢设备。
- 影响：run2 **不能作为 30 min 稳定性或内存趋势的第二样本**；“Native Heap 是否持续线性增长”“30 min 持续帧分布”仍需在**无其他会话/定时任务占用该设备**时，用已修复的采样器独占复跑（命令见下）。run1 的 30 min 窗口结论（PID 稳定、0 崩溃/ANR、PSS 水位安全）不受影响，但内存增长定性仍未闭环。

复跑命令（独占设备、关闭其他自动化后执行）：

```powershell
python tools/m1-verify/perf_sampler.py --serial ababef75 --tier high `
  --duration 1800 --mem-interval 120 `
  --adb D:\Androidsdk\platform-tools\adb.exe `
  --cruise-command "input swipe 2818 1930 2828 1930 6000" --cruise-interval 7 `
  --outdir "验收/M0/性能稳定性-OPPO-Pad3Pro-20261216-417abdc/soak30-run3"
```
