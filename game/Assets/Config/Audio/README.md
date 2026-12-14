# Config/Audio — M1 五层音频总线路由表

本目录是「音频资产」与「引擎」之间那一层的接线契约：把 `音频/M1五层/manifest.json` 里已核对通过的 36 条素材，按需求 10.1 的五层结构分到 AudioMixer 的 5 条分组，给出导入设置、循环设置、空间化与衰减参数，并落到 `game/Assets/Config/Events/` 的 12 个 M1 事件上。

**本目录只落数据，不含引擎侧接线**：音频还没导入工程，AudioMixer 资产还没建，AudioDirector 还没写。文字版规范见 `经验沉淀/2026-12-14-M1音频引擎接入规范.md`。

## 文件

| 文件 | 内容 |
| --- | --- |
| `audio_bus_routing.json` | 总线路由表（唯一数据源，机器可读） |
| `audio_bus_routing.json.meta` | Unity 导入用 meta（guid 32 位小写十六进制，全仓唯一） |

## 顶层结构

顶层字段与既有 Config 目录（`Events` / `Rules` / `Tuning` / `AI` / `UI`）保持同一套风格：`schemaVersion`、`generatedBy`、`sources` 三个必备字段，外加：

| 字段 | 内容 |
| --- | --- |
| `mixer` | 总线拓扑：`master`（主总线 + 限幅器）、`groups`（Bed / Ambience / Vehicle / SFX / Music / Voice / Reserve 七条分组）、`ducking`（事件音起播时对配乐与环境的压低） |
| `layers` | 五层各自的层目标响度、判定口径、混音策略、默认空间化方式、素材条数 |
| `voiceLayer` | 语音层预留位（需求 10.1 / 10.5：单独通道、可调音量、可关闭；M1 暂无语音素材） |
| `volumeParams` | 引擎侧要暴露的音量参数（主总线、分组、单条 trim），每条带 `origin` 与出处 |
| `routes` | 36 条素材的路由记录：层、目标总线、空间化、循环、导入设置、音量参数、事件挂载、manifest 实测值 |
| `events` | 12 个 M1 事件的挂载关系：主音（`primaryClipId`）＋ 跨层伴随音（`companionRoutes`） |
| `assumptions` | 必须实测后才能定的 15 项（压缩器参数、ducking 深度、衰减距离、压缩格式等） |
| `discrepancies` | 与既有文档口径不一致的 4 处，记在这里待后续统一 |
| `stats` | 统计数字，供文档与校验脚本交叉核对 |

## origin 标记：哪些是已定口径，哪些是建议值

每条数值都带 `origin`，取值含义见 `conventions.originLegend`：

| origin | 含义 |
| --- | --- |
| `requirement_anchor` | 需求文档原话直接规定（层结构、语音独立通道等） |
| `measured` / `measured_unity` | 来自 `音频/M1五层/manifest.json` 的实测值与混音参考的总线关系 |
| `manifest_measured_target` | manifest 的分层目标响度 |
| `suggested` | **本表给的建议值，引擎侧尚未实测标定**，可按实测直接改 |
| `pending_engine_calibration` | 必须实测后才能定的项，登记在 `assumptions`，带待测动作 |

已定口径与待实测的分界：**层划分、层目标响度、整体 −16 LUFS、采样率 44.1 kHz / 16 bit、通道分档 8/16/32、主总线配平 −0.9 dB、每条素材的实测响度与峰值**是已定口径；**压缩器与限幅器的阈值 / 比率 / 时间常数、ducking 深度、3D 声源的 min/max distance、压缩格式与质量、单条 trim** 都是待实测的建议值。

## 校验

```powershell
python tools/verify_audio_routing.py
```

校验内容：路由表覆盖 manifest 全部 36 条且无悬空、层别与 manifest 一致、响度引用与 manifest 一致、事件 id 在 `Events/` 存在、`.meta` guid 全仓唯一。退出码 0 = 全部通过。

改动本表后请重跑该脚本；它不读自己的统计字段做判断，`stats` 只用于交叉核对。
