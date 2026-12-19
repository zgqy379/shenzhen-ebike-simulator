# Windows 端 P5.1 · 音频听感返工（用户反馈「音效太吵」）

> 触发：2026-12-19 用户实听后反馈「这音效也太吵了吧，你再深度研究一下这个音效应该是什么样的或者借鉴一下」。
> 结论一句话：**旧版整体混音实测 −17.7…−17.3 LUFS、峰值 −5.6…−5.0 dBFS，且雷声源文件本身已削波（+1.3/+1.1 dBFS），属于偏响、无总线保护的混音；本轮按真实电助力车声学与 PC 游戏混音基准，把 48 项素材重新母带、电机声第 3 轮重调、补上运行时主总线压缩限幅、收敛雷声，新版稳态骑行 −25.9…−24.9 LUFS / 峰值 −13.6…−11.8 dBFS（整体约降 8 dB），48 项输出 0 削波，`WinAudioProbe` 22/22、门禁 59/59，新包春晴/暴雨双场景 88 s 实跑通过。**
>
> 本机为核显（`AMD Radeon(TM) Graphics`），以下听感/响度均为离线数字实测与包内日志证据；**最终主观听感仍待用户试听签收**（W-AUDIO-01）。

## 1. 问题诊断（改前实测）

| 项 | 改前实测 | 问题 |
| --- | --- | --- |
| 稳态骑行 S1–S5 | −17.7 / −17.6 / −17.5 / −17.3 / −17.5 LUFS；峰值 −5.6 / −5.2 / −5.0 / −5.6 / −5.6 dBFS | 整体偏响（接近移动端/流媒体响度），余量小 |
| 电机声 25 km/h | −17.0 LUFS / 峰值 −3.9 dBFS（旧 `ride_40s.wav` 17–22 s） | 连续声与事件声同级，长时间骑行易疲劳 |
| 雷声源 `thunder_1/2.ogg` | 真峰值 +1.3 / +1.1 dBFS | 源已削波失真，叠加其他层更刺耳 |
| 事件 `ev_r01_drone.ogg` | −16.4 LUFS / 峰值 −1.4 dBFS | 无人机喊话等事件偏突出 |
| 配乐 `music_rhythm_stem.ogg` | 峰值 −1.3 dBFS | 瞬态缺少余量 |
| 暴雨 64.5 s 包内实跑 | 12 次 lightning strike / 3 次 thunder，结算后仍有 strike | 雷暴密度高（W-AUDIO-03） |
| 主总线 | 无压缩器/限幅器（P5 边界已知，仅 Web 有 `DynamicsCompressor`） | 多层叠加无兜底，重叠即削波 |

## 2. 真实基准与游戏混音惯例（调研结论）

| 来源 | 结论 | 对本项目的含义 |
| --- | --- | --- |
| Trek 电助力车声学测试（https://www.trekbikes.com/ca/en_CA/electric-bike-motor-noise/） | 真实电助力车声音可接近普通自行车；**音调性（Tonality HMS，高频纯音）比响度更易令人烦躁**；TQ HPR50 比主流 e-MTB 安静约 1.5–1.8 倍、更悦耳 | 电机声重点削高频谐波与宽带噪声，而不是只降总音量 |
| Upway TQ HPR60 实测（https://upway.de/blogs/kaufberatung/tq-hpr60-light-assist-motor-test） | 正常骑行电机声几乎被风噪/胎噪盖住，仅重载有轻微「surring」 | 电机声应退居环境之下，负载变化保留可听差异即可 |
| Bosch Performance Line CX 手册（https://www.manualslib.com/manual/3557177/Bosch-Performance-Line-Cx.html?page=8） | 标准工况 <70 dB(A) | 作为户外真实声压参考，不直接映射游戏音量 |
| Audiokinetic Wwise 混音系列（https://www.audiokinetic.com/fr/blog/mastering-a-game-with-wwise-part1/） | 连续引擎声长期低于事件/音乐；限幅器只做偶发峰值保护；主机/PC 综合响度常见 −24 LUFS ±2 | 连续声让位，事件短促突出；主总线加安全兜底 |
| Unity 支持文档（https://support.unity.com/hc/en-us/articles/206115836-Why-do-my-audio-clips-sound-distorted-in-Unity） | 多路声音叠加超过满刻度即削波，应先降源电平再加主总线压缩/限幅 | 母带逐项降电平 + `AudioMasterGuard` |
| Audio Scene 游戏混音余量（https://www.audioscene.org/article/the-role-of-headroom-in-sound-design-for-film-and-video-games/） | PC 游戏真峰值通常留 −3…−1 dBFS，综合响度 −23…−18 LUFS（动态大者更低） | 48 项峰值上限按类分档，最高 ≤ −1.5 dBFS |
| game-dev audio-design 清单（http://raw.githubusercontent.com/gamedev-skills/awesome-gamedev-agent-skills/main/skills/disciplines/audio-design/SKILL.md） | 真峰值 ≤ −1 dBTP；PC/TV 约 −24 LUFS（±2），移动端约 −18 LUFS | 本轮按 PC 基准 −24 LUFS 目标；原需求 10.5「−16 LUFS」同步修订 |
| FMOD 论坛防削波（https://qa.fmod.com/t/mastering-audio-within-fmod-how-to-prevent-clipping/20359）、Audio Gang 循环与音量（https://www.audiogang.org/game-audio-basics-looping-and-volume/） | 循环素材电平应保守，靠混音总线与限幅保余量 | 环境/底噪/配乐分层压低，勿把循环素材打满 |

## 3. 返工方案与实现

### 3.1 电机声第 3 轮重调（更柔、更接近真实电鸡）

- 同步修改三处并保持完全一致：`音频/电机声/motor_params.json`、`game/Assets/Scripts/Runtime/MotorSound.cs`、`音频/电机声/motor_synth.py`（`tools/audio/verify_motor_parity.py` 58/58 PASS）。
- 关键参数变化：`MasterGain` 0.52 → 0.32；谐波幅值 1:0.03/0.02、2:0.12/0.08、4:0.04/0.04、6:0.30/0.03、12:0.015/0.012、18:0.004/0.004（压低高频纯音，直对 Tonality 问题）；胎噪权重 1.2、低通 0.06（高通 0.004、速度指数 1.3 不变）；风噪 0.35、低通 0.16、高通 0.02（速度指数 2.0）；电机底噪 0.22、低通 0.10、高通 0.02；随机种子 20261213 不变。
- 重生成 `音频/电机声/{sweep_0_25_30s.wav,ride_40s.wav,load_compare_12s.wav,*.csv,*_spectrogram.png,analysis.json,parity_result.json}`；`analyze_motor.py` 无 Pillow，频谱 PNG 由 ffmpeg `showspectrumpic` 重生成。
- 结果：sweep `r=0.999994`、斜率 30.520 Hz/(km/h)、峰值 −15.0 dBFS、RMS −25.2 dBFS；ride `r=0.999993`、斜率 30.512 Hz/(km/h)、峰值 −12.8 dBFS、RMS −25.5 dBFS；load_compare 负载 0.2 RMS −31.83 dBFS / 0.9 RMS −21.79 dBFS，主频 457.6 Hz；6 次啸叫仍是最强谱峰（保留电机辨识度）；25 km/h 稳态 I=−25.7 LUFS / 峰值 −13.0 dBFS（旧 −17.0 / −3.9，约降 8.7 dB）。

### 3.2 48 项 Windows 素材母带（`tools/audio/master_win_audio.py`）

- 输入 `web/play/audio/*.ogg`（Opus 源），输出 `game/Assets/Resources/Audio/Play/*.ogg`（Ogg Vorbis q4 / 48 kHz），严格保留声道数（29 单声道 + 19 立体声）、时长容差 0.08 s。
- `tools/export_win_audio.py` 转码后自动调用母带；`--check` 不重写。母带对每项最多 4 次闭环渲染，**峰值上限恒优先于 LUFS**（Vorbis 编码会让短瞬态峰值回弹约 0.7 dB），`appliedGainDb` 记录最后一次实际渲染增益。
- 分类目标（LUFS / 峰值上限 dBFS）：bed −35/−16；amb −27.5/−9；music −21.5/−6；event −18.5/−3.5；thunder −13/−1.5；vehicle −21.5/−5；horn −21.5/−10；ui_short（`ui_click`/`ui_back`）仅峰值 −10；ui（`ui_confirm`）−20.5/−7；photo 仅峰值 −8；motor −25.5/−10。
- 高频收敛（highshelf）：`amb_heavy_rain` 4500 Hz −4.0 + 6500 Hz −2.0；`amb_market_street` −3.0；`amb_main_road`/`amb_distant_construction` −2.5；其余 amb −1.5；`music_rhythm_stem` 5000 Hz −3.0、`music_main_loop` −2.0、`music_tension_loop` −3.5、`music_release_stem` −1.5；thunder_1/2 3000 Hz −2.0；`ev_r01_drone` 4000 Hz −2.5、`ev_megaphone_announce`/`ev_t02_group_start`/`ev_f02_lights_show`/`ev_w01_rain_surge` −2.0；`veh_brake`/`veh_horn` 3500 Hz −2.0、`veh_accel` −1.5。
- 终版报告 `音频/M1五层/P5.1听感返工/master_report.json`（48 项）：源削波仅 `thunder_1.ogg`/`thunder_2.ogg`（历史问题），**输出削波 0**，全 48 项峰值达标，最大输出峰值 −2.10 dBFS（`thunder_2`，旧 +1.1）；`thunder_1` −2.9 dBFS / −13.3 LUFS，`thunder_2` −2.1 dBFS / −13.3 LUFS；`ev_r01_drone` −18.6 LUFS / 峰值 −3.4 dBFS（旧 −1.4）；`ev_fall` 峰值 −3.8；`ev_collision` −21.9 / −5.3；`music_rhythm_stem` −25.2 / −6.4；`motor_ride` −25.6 / −10.7（旧 −18.0 / −3.3）；`ui_click` 峰值 −10.2。输出目录总大小 6.56 MB。
- 校验：`python tools/audio/master_win_audio.py --verify` → 48 files, no clipping, max peak −2.10 dBFS；`python tools/export_win_audio.py --check` → entries=48, layers 4/11/23/4/6, missing=0, bad_dur=0, manifest_equal=True。

### 3.3 运行时主总线保护（`AudioMasterGuard.cs`，新）

- `[DefaultExecutionOrder(-46)]`，每次 `AudioDirector.Initialize()` 调用 `AudioMasterGuard.EnsureAttached()`，挂到带 `AudioListener` 的 `ChaseCamera`；`OnAudioFilterRead` 对最终立体声混音做前馈压缩：Threshold −6 dBFS、Ratio 2.5:1、Attack 8 ms、Release 220 ms、Ceiling −1.0 dBFS（立体声联动）。
- 数学自检：`ComputeReductionDb(0.25/1.0/10.0)=0.000/3.600/21.000`；诊断属性 `Instance/CurrentReductionDb/PeakReductionDb/ProcessedFrames/IsProcessing/GuardEnabled`。
- `AudioDirector` 新增/调整：`ThunderTickGain=0.42f`（旧 0.5）、`ThunderStrikeGain=0.45f`（旧 0.6）、`ThunderStrikeMinInterval=2.5f`（`ThunderStrike()` 最小间隔节流，被节流不消耗 RNG；`PrimeThunderCooldown` 重置节流时间）；日志 `[Audio] masterGuard(attached=…, listener=…, thresholdDb=…, ratio=…, ceilingDb=…)`、`[Audio] masterGuardProcessing(frames=…, sampleRate=…, peakReductionDb=…)`、`[Audio] masterGuardActive(frames=…, …)`（首次峰值削减 >0.05 dB 时打）；原有五总线权重公式、MasterLevel 0.85、MUS 0.82、AMB 0.90、VEH 0.92、SFX 0.95、LAY 0.92 全部未改，Web 口径与 P5 探针权重继续成立。

### 3.4 混音审计（`tools/audio/audit_comfort_mix.py`）

- 按 S1–S5 与 AudioDirector 相同权重（S4 release 0.08 取大后 0.117、S5 release 0.58→0.60）用 ffmpeg `amix normalize=0` + `ebur128` 离线叠加测量，结果见下表。

## 4. 改前 / 改后实测对比

| 指标 | 改前 | 改后（P5.1） | 变化 |
| --- | --- | --- | --- |
| S1 稳态 | −17.7 LUFS / 峰值 −5.6 dBFS | −25.9 LUFS / 峰值 −13.6 dBFS | −8.2 dB |
| S2 稳态 | −17.6 / −5.2 | −25.8 / −13.4 | −8.2 dB |
| S3 稳态 | −17.5 / −5.0 | −25.7 / −13.5 | −8.2 dB |
| S4 稳态 | −17.3 / −5.6 | −25.4 / −11.8 | −8.1 dB |
| S5 稳态 | −17.5 / −5.6 | −24.9 / −12.7 | −7.4 dB |
| 电机 25 km/h | −17.0 LUFS / 峰值 −3.9 dBFS | −25.7 LUFS / 峰值 −13.0 dBFS | −8.7 dB |
| 极端叠加（S3 + R01 无人机 0.68 + 喊话 0.50 + thunder_1 0.45 + 碰撞 0.85） | 无保护、峰值接近满刻度 | −24.0 LUFS / 峰值 −5.6 dBFS | 余量 >5 dB |
| 雷声源峰值 | +1.3 / +1.1 dBFS（削波） | −2.9 / −2.1 dBFS | 不再削波 |
| 暴雨 64–88 s strike | 12 次 / 64.5 s（0.186 次/秒） | 14 次 / 88 s（0.159 次/秒） | 密度约 −15%，单次峰值显著降低 |

`音频/M1五层/P5.1听感返工/mix_report.json`：`pass=true`，checks 全 True（`sectionsComfort`/`motorWithinTarget`/`thunderPeakSafe`/`extremeStackHeadroom`）。

## 5. 探针、门禁与包内实跑

- **WinAudioProbe**（`.build-logs/win-audio-probe-p51b.log`，命令 `Tuanjie.exe -batchmode -projectPath E:\深圳电鸡模拟器\game -executeMethod WinAudioProbe.Run -logFile … -m1-fps-off`）：`pass=true`，22/22 子项全过（原 21 + 新增 `masterGuard`）；`masterGuardAttached=True`、`masterGuardProcessing=True`、`processedFrames=1233920`、`peakReductionDb=0.462`、`thunderGains=0.420/0.450`、`minInterval=2.500`；`clipFormat fmtBad=0 maxDurDiff=0.007`；JSON 已写回 `验收/Windows/P5-五层音频-20261218/win-audio-probe.json`。
- **新包构建**：`BuildScript.BuildWindowsW3`，输出 `.build-logs/win-p51/build/`，`.build-logs/win-p51/build3.log` → `result=Succeeded sizeMB=254.32 time=00:00:15.68 errors=50 warnings=82`，`error CS` 0 行；`Assembly-CSharp.dll` 含 `CityModeDirector` 与 `AudioMasterGuard`。首遍构建（`build.log`）因新增运行期脚本出现瞬态 `error CS`（W-QA-13 已知现象），第二遍 `build2.log` 已清零。
- **包内实跑**（同一新包，1280×720 窗口，`-m0-event-autochoice -m0-event-autodrive -m0-event-autoquit`，日志 `.build-logs/win-p51/`）：
  - 春晴 74 s（`run-p51-spring.log`）：`[Audio] masterGuard(attached=True, listener=ChaseCamera, thresholdDb=-6.0, ratio=2.5, ceilingDb=-1.0)`、`[Audio] installed(clips=48, missing=0, … source=bundle)`、`[Audio] masterGuardProcessing(frames=38912, sampleRate=48000, peakReductionDb=0.00)`、`本轮结算 轮=1 用时=60.5s 里程=195m`；`thunder=0`、`strike=0`；无 `Exception`。
  - 暴雨 88 s（`run-p51-storm.log`）：同上 `masterGuard`/`installed(clips=48)`/`masterGuardProcessing(frames=40960, peakReductionDb=0.00)`、五段 `[Audio] section` 齐全、`本轮结算 轮=1 用时=60.9s`；`thunder=3`、`strike=14`；无 `Exception`。
  - 基线下 `peakReductionDb=0.00` 说明新混音在正常包内峰值低于 −6 dBFS 压缩阈值，保护器只作兜底；探针中的 0.462 dB 验证了它确实会动作。
- **门禁**：`tools/win_iteration_review.py` 新增「P5.1 包内实跑」检查（读上述两份日志，校验 masterGuard attached+processing、48 项安装、五段、春晴 0 雷 0 strike、暴雨雷声/闪电门控且 strike ≤16/88s、正常结算）；`python tools/win_iteration_review.py --no-write` → **59/59 通过**。

## 6. 需求口径调整与边界

- **需求 10.5 响度口径**：由「整体 −16 LUFS」改为「连续骑行整体 −24 LUFS ±2（PC/电视基准；事件峰值 ≤ −1 dBFS；2026-12-19 听感返工下调）」。理由：Web/移动端的 −16 LUFS 在 PC 长时间佩戴耳机/桌面音箱场景偏响；调研基准（Audiokinetic、Audio Scene、game-dev 清单）PC 目标为 −24±2 LUFS，新混音实测 −25.9…−24.9 落在该区间。决策已记 `决策记录.md`。
- **未改 Web 侧**：Web 的 `audio.js` / 源素材仍为旧电平与 DynamicsCompressor 口径（并行会话脏文件，本轮只读参考未改）；Windows 与 Web 的听感差异要在 Web 线后续同步时一起对齐，记入问题清单。
- **雷声密度**：`ThunderStrikeMinInterval=2.5 s` 只挡住短于 2.5 s 的连击，原 4–9 s 间隔基本未触发节流；暴雨 88 s 14 次 strike 仍偏密（虽然单次已大幅降峰/降增益），是否把间隔提到 6–8 s 或 `result` 阶段静音，需用户试听后决定（W-AUDIO-03 保持 open）。
- **主观听感**：尚未由用户试听签收（W-AUDIO-01）；若仍嫌吵/嫌小，可调 `tools/audio/master_win_audio.py` 的 `TARGETS`、`AudioDirector` 总线增益/雷声增益、`AudioMasterGuard.ThresholdDb` 后重跑母带+审计+探针+构建。

## 7. 本轮改动文件

- 新增：`tools/audio/master_win_audio.py`、`tools/audio/audit_comfort_mix.py`、`audio` 证据 `音频/M1五层/P5.1听感返工/{master_report.json,master_report.csv,mix_report.json}`、`game/Assets/Scripts/Runtime/Audio/AudioMasterGuard.cs`(+meta)、`规划/Windows端P5.1-音频听感返工.md`（本文件）、`经验沉淀/2026-12-19-P5.1音频听感返工.md`。
- 修改：`tools/export_win_audio.py`（转码后自动母带）、`game/Assets/Scripts/Runtime/Audio/AudioDirector.cs`（雷声收敛 + MasterGuard 挂载/诊断/日志）、`game/Assets/Scripts/Runtime/MotorSound.cs`、`音频/电机声/motor_params.json`、`音频/电机声/motor_synth.py` 随参数联动（`motor_params.json` 改、脚本读参数未改）及产物、`game/Assets/Resources/Audio/Play/*.ogg`（48 项）、`game/Assets/Editor/WinAudioProbe.cs`、`tools/win_iteration_review.py`、`验收/Windows/P5-五层音频-20261218/win-audio-probe.json`、`深圳电鸡模拟器-需求文档.md` 10.5、`决策记录.md`、`任务看板.md`、`MEMORY.md`、`问题清单.csv`、`README.md`。