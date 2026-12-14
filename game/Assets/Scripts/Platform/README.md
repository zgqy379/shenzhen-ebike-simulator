# SZDQ.Platform —— 平台抽象

**职责**：把「跟操作系统/设备有关」的能力抽成接口，换平台只换实现。**不含玩法。**

## 入口类型

| 类型 | 说明 |
| --- | --- |
| `IStorageBackend` / `FileStorageBackend` | 存储：存哪儿（桌面目录 / 手机沙盒 / 云盘）。与 `SZDQ.Save` 的分工：Save 管**格式**（版本、迁移、SHA-256、原子写），这一层管**位置**。 |
| `IVibration` / `UnityVibration` | 震动：短震、长震（Unity 内置只有短震，长震留给手柄插件或平台 SDK）。 |
| `IPlatformInfo` / `UnityPlatformInfo` | 设备型号、平台名、是否移动端、是否编辑器。 |
| `IPerformanceSource` | 性能采样接口（快照：FPS / 帧时 / draw call / 三角形）。 |
| `PerformanceHub` | 性能采样注册表：登记「当前性能数据来源」，上层从这里取。 |

## 依赖

```
SZDQ.Platform → （无）
```

## 性能采样接口的落点

本轮引擎侧已有独立组件 `M1PerfStats`（`Assets/Scripts/Runtime/M1PerfStats.cs`），
用 `ProfilerRecorder` 取 draw call / 三角形，并自行按帧计 FPS，每 3 秒打一条
`[M1-PERF]` 日志（logcat 可抓）。

它现在实现了 `IPerformanceSource` 并注册进 `PerformanceHub`：

```
Platform.PerformanceHub  ←注册— M1PerfStats（Assembly-CSharp 胶水层）
```

**换掉这个组件时**（自研采样 / 厂商 SDK / 真机测试），
只要新实现也满足 `IPerformanceSource` 并注册进 `PerformanceHub`，
上层（HUD、采样脚本）一行都不用改。

## 当前边界

- 没有云存档、没有账号体系接口：等平台矩阵定了再补。
- `FileStorageBackend` 只做本地文件，没做加密与备份策略（备份逻辑在 `SZDQ.Save`）。
