# Web 五层音频系统与无头 AudioContext 时钟（2026-12-17）

## 背景

用户要求「音乐音效的质量和细节需要提高」。`web/play/` 旧音频只有电机样本变调 + 雨声 + 方波鸣笛 + 76 BPM 程序化 Lo-fi。本轮升级为五层总线音频系统：分层配乐（4 轨 90 BPM 同步循环）、11 路环境层、连续电机合成+样本、载具一次性音效、46 事件 cue 与 UI 音效，全部资产落盘为 48 项 Ogg Opus（4.42 MB）。

## 做法

### 1. 资产：来源分两类，可复现

- **转码复用**：`音频/M1五层/` 的 35 个 wav 与 `音频/电机声/ride_40s.wav`，按层选码率（音乐 96k 立体声 / 环境 64k / 事件 48–64k / UI 48–64k / 电机 64k 单声道），用 ffmpeg `libopus` VBR 输出。
- **原创程序化合成**：`music_rhythm_stem.ogg`（32.0 s，90 BPM，12 小节 Am–F–C–G 节奏层，−20.0 LUFS，seam 0.08）、`music_release_stem.ogg`（32.0 s 无鼓暖 pad+五声铃音，−21.0 LUFS，seam 0.15）、`amb_office_park / amb_market_street / amb_village_alley`（S1/S4/S5 环境）、`thunder_1/2`、`ui_click / ui_confirm / ui_back / photo_shutter`。
- `tools/audio/build_web_audio.py` 复用 `tools/audio/synth_m1_audio.py` 的 `write_wav / read_wav / normalize_to_lufs / measure_loudness / convolve_reverb` 等函数；FFT 向量化带通/高通；循环素材做交叉淡化并计算 `loop_seam_ratio`；`manifest.json` 逐项记录响度/峰值/接缝/码率。
- 同时生成 60 s 离线混音试听样带 `audio-demo-preview.mp3` 与 `preview.json`（实测 −16.0 LUFS / 峰值 −1.6 dBFS）。

### 2. 运行时：五层总线 + 墙钟调度

- 总线：`music/amb/veh/sfx/ui → master → DynamicsCompressor → destination`；合成卷积混响 IR 2.1 s，分类发送。
- 所有状态变化通过 `setSection/setPhase/setPaused/setPhotoMode/setActiveEvent` 写状态并 `refreshDerived()` 即时刷新；`musicWeights(st)` 按路段/界面/事件张力给出 4 轨权重，`mixDirty` 标志在每 0.2 s 的 `applyMixer` 里平滑 0.35 s。
- 4 轨配乐用同一个 `musicAnchor` 对齐相位，`loopEnd=32.0`，90 BPM（beat 0.6667 s、bar 2.6667 s）；事件 cue 由 `EVENT_CUES` 表映射，`outcome(res,eventId)` 对 3.5 s 内同事件的 visual 音效去重；`recordSfx` 维护 `lastSfx/lastCueId/lastOutcome/recentSfx(24)`。
- 连续电机：`f_e = kmh × 5.0841 Hz`；两套 `PeriodicWave`（base 谱含 2/4/6/12/18 阶、load 谱不同权重，`disableNormalization:true`）交叉 + saw body（lowpass 220）+ 6·f_e 带通白噪 + `motor_ride.ogg` 循环样本（18.0–21.965 s，14 个整周期，`playbackRate=kmh/25`）；胎噪/风噪/链条随速度；`state().motor` 暴露全部增益与频率。

### 3. 无头浏览器 AudioContext 时钟慢于实时

- **问题**：本地无头 msedge（无声卡）里，点击开始后真实等待 1.3 s，`ctx.currentTime` 只推进 ~0.19 s。原先按 `ctx.currentTime` 推算 `musicStep/musicBar` 与节流计时，导致自动回归「配乐在推进」断言 1 s 内 `musicStep` 不增加而假失败；张力衰减、雷声随机计时同理。
- **原因**：无头/无声卡环境的音频设备时钟与墙钟解耦，`AudioContext` 以设备 callback 推进（或测试环境被节流），不能用 `currentTime` 当作秒表；**但音频节点调度仍必须用 `ctx.currentTime`**。
- **做法**：`musicStep/musicBar` 改由 `performance.now()` 与 `musicStartPerf` 推算；`applyMixer` / `applyMotor` 的节流、`tension` 衰减、`tickThunder` 随机间隔全部用 `performance.now()`；节点起播/淡入淡出仍用 `ctx.currentTime`。`state()` 同时返回 `contextTime` 与 `musicAnchor` 便于排查。真实浏览器中 `currentTime` 正常，两种环境都稳。

### 4. 测试不要污染后续截图

- 最初在音频新检查里 `triggerEvent('T01')` 验证 cue，结果 T01 横幅寿命 3.6 s，紧接着的「13-店铺互动」截图会带着事件横幅，影响验收截图。
- 改为：音频段只按 `f` 验证喇叭采样；事件 cue 检查挪到原有 T03 测试之后，读取 `lastCueId` / `recentSfx`，不再额外触发事件。

### 5. 构建脚本自身修掉的两个 bug

- 试听样带混音里 `load_mono_or_stereo` 单声道分支索引写错，改为直接返回 `x`。
- `manifest` 峰值字段为空：`measure_loudness` 返回键是 `peak_dbfs_ebur128` 而不是 `peak_dbfs`；改正后重跑，48 项全部有峰值。

### 6. PWA 预缓存

- `precache-manifest.json` 从 85 项更新为 133 项：移除已不再直接引用的 `../../音频/电机声/ride_40s.wav`，同位置插入 `./audio/manifest.json` + 48 个 `./audio/*.ogg`；`sw.js` 缓存名升 `szdq-web-play-v6`，CORE 增 `./audio/manifest.json`；`static-server.cjs` 补 `.ogg` / `.mp3` MIME。
- 逐项核对 133 项磁盘存在 0 缺失；PWA 回归显示 `cache entries 133`、离线 reload 18 源通过。

## 证据

- 普通 GPU：`cd web/checks; $env:SZDQ_SMOKE_OUT='Web音频升级-20261217'; node play-smoke.cjs` → **55/55**，0 控制台错误 / 0 页面异常 / 0 失败请求 / 0 外部请求；桌面 81.2 FPS / 1476 calls / 1.13M tris；结果 `验收/M0/Web音频升级-20261217/result.json`，23 张截图。
- lite 通道：`SZDQ_SMOKE_LITE=1` 同一脚本 → **55/55**、0 错误、PWA 133 项/v6；`验收/M0/Web音频升级-20261217/result-lite.json`。
- 资产：`验收/M0/Web音频升级-20261217/audio-manifest.json`（48 项、4.42 MB、15 个循环接缝比最大 0.36）、`preview.json`（−16.0 LUFS / −1.6 dBFS）、`audio-demo-preview.mp3`。
- 验收报告：`验收/M0/Web音频升级-20261217/验收报告.md`。
- 行尾检查：`check_lf.py` CRLF 文件 0。
- GitHub Actions `Web Play Smoke` run `50095506670`（head `4930823`）**success**：日志确认 55/55、0 错误，48 项资产全解码、分层/环境/电机/喇叭/cue/支付与 PWA 133 项 v6 通过，job 3 分 03 秒（旧基线 `50087258477` 48/48）。

## 边界

- 自动断言只覆盖「可解码、总线/权重/频率/增益/触发记录」；**听感（音色、混音平衡、旋律是否好听）未经人耳验收，也未在手机扬声器/真实移动 GPU 上验证**。
- 资产是项目内自制合成/转码，不是商业录音；不宣称达到 GTA6/3A 级。
- GitHub Actions 跑的是 lite 软件渲染通道，其截图不作为画质/真实帧率证据。