// 电机声：浏览器原生 Web Audio 播放项目已有的离线合成样本（只读，不改 音频/电机声/ 下的文件）。
//
// 映射（依据 音频/电机声/analysis.json 的实测拟合）：
//   样本 ride_40s.wav 的 18–22 s 是恒定 25 km/h、恒定负载 0.5 的片段，
//   该段啸叫主频 = 30.5047 × 25 ≈ 762.6 Hz。AudioBufferSourceNode.playbackRate = v(km/h) / 25
//   即可让主频随速度连续变化（25 km/h → rate 1.0 → 762.6 Hz）。
//   负载只改响度与音色（GainNode 增益 + 低通截止频率），不改音高。
//
// 循环点相位连续性：合成器把电气相位按 2π×36 取模（motor_synth.py PHASE_WRAP），
// 恒速段的波形周期 = 36 / (K_ELEC × v) 秒；取整数个周期做循环，接缝不会有相位跳变（爆音）。
//
// 响度口径与合成器对齐（motor_synth.py render()）：
//   速度门 g = smooth01(v / 1 km/h)     → 1 km/h 以下电机淡出
//   负载幅值 = g × (0.12 + 0.88 × load) → 油门 1.0 / 滑行 0.35 / 刹车 0
//   另外叠一条随速度上翘的音量曲线（原型手感用；合成器里对应的是随速度增长的胎噪）。

import { K_WHINE_HZ_PER_KMH, K_ELEC_HZ_PER_KMH } from './params.js';

const SAMPLE_URL = '../音频/电机声/ride_40s.wav';
const REF_KMH = 25;                                   // 样本片段的参考速度
const LOOP_START = 18.0;                              // ride_40s.wav 内恒速段的起点（秒）
const LOOP_PERIODS = 14;                              // 循环覆盖的波形周期数（整数倍 → 相位连续）
const LOOP_PERIOD = 36 / (K_ELEC_HZ_PER_KMH * REF_KMH);
const LOOP_END = LOOP_START + LOOP_PERIODS * LOOP_PERIOD;
const MIN_RATE = 0.02;                                // 速率下限：1 km/h 以下本就无声，只防 0 速率
const GATE_KMH = 1;                                   // 速度门：与合成器 smooth01(v / 1) 同口径

export function createMotorAudio() {
  let ctx = null;
  let source = null;
  let gainNode = null;
  let tone = null;      // 低通：负载 → 音色亮度
  let buffer = null;
  let ready = false;
  let muted = false;
  let error = null;
  let loading = null;   // 载入样本的 Promise：并发调用共用，避免重复 fetch
  const s = { speedKmh: 0, load: 0, rate: 0, gain: 0 };

  function ensureContext() {
    if (ctx) return ctx;
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) { error = '浏览器不支持 Web Audio'; return null; }
    ctx = new AC();
    gainNode = ctx.createGain();
    gainNode.gain.value = 0;
    tone = ctx.createBiquadFilter();
    tone.type = 'lowpass';
    tone.frequency.value = 1200;
    tone.Q.value = 0.7;
    tone.connect(gainNode).connect(ctx.destination);
    return ctx;
  }

  // 载入样本并起播。失败时 loading 置空，允许下一次用户输入重试（不锁死）。
  async function loadAndPlay() {
    try {
      if (!buffer) {
        const res = await fetch(SAMPLE_URL);
        if (!res.ok) throw new Error('HTTP ' + res.status);
        const raw = await res.arrayBuffer();
        buffer = await ctx.decodeAudioData(raw);
      }
      if (!source) {
        source = ctx.createBufferSource();
        source.buffer = buffer;
        source.loop = true;
        source.loopStart = LOOP_START;
        source.loopEnd = LOOP_END;
        source.connect(tone);
        source.start(0, LOOP_START);
      }
      ready = true;
      error = null;
    } catch (e) {
      error = '样本加载失败：' + e.message;
      loading = null;
      return;
    }
    await resume();
    applyGain(0);
  }

  // 首次用户输入后调用：创建 AudioContext、载入样本、起播。
  function start() {
    if (!ensureContext()) return Promise.resolve();
    if (!loading) loading = loadAndPlay();
    return loading;
  }

  // 每次用户手势都试一次恢复：自动播放策略下 resume 可能因手势过期被拒，
  // 只在首次手势尝试一次的话，之后会永远停在 suspended。
  function resume() {
    if (!ctx || ctx.state === 'running') return Promise.resolve();
    return ctx.resume().catch(() => { /* 用户手势之外会被拒绝，下次输入再试 */ });
  }

  function applyGain(ramp) {
    if (!gainNode || !ctx) return;
    const x = Math.min(1, Math.max(0, s.speedKmh / GATE_KMH));
    const gate = x * x * (3 - 2 * x);                                   // smooth01：与合成器速度门同口径
    const load = 0.12 + 0.88 * s.load;                                  // 与合成器 amp = g × (0.12 + 0.88 × load) 一致
    const speedVol = 0.3 + 0.7 * Math.min(1, s.speedKmh / REF_KMH);    // 随速度的音量曲线
    const target = muted ? 0 : 0.5 * gate * load * speedVol;
    s.gain = target;
    if (ramp > 0) gainNode.gain.setTargetAtTime(target, ctx.currentTime, ramp);
    else gainNode.gain.value = target;
  }

  // 每帧调用：速度 → 音高（playbackRate），负载 → 响度与音色。
  function update(speedKmh, load) {
    s.speedKmh = speedKmh;
    s.load = load;
    if (!ready || !source) return;
    const rate = Math.max(MIN_RATE, speedKmh / REF_KMH);
    s.rate = rate;
    const now = ctx.currentTime;
    source.playbackRate.setTargetAtTime(rate, now, 0.05);
    tone.frequency.setTargetAtTime(600 + 4200 * load, now, 0.1);
    applyGain(0.05);
  }

  function toggleMute() {
    muted = !muted;
    applyGain(0.02);
    return muted;
  }

  function state() {
    const running = !!ctx && ctx.state === 'running';
    return {
      // 运行时算，不用 start() 时的快照：上下文被系统挂起后 playing 会立刻变假
      playing: running && ready && !muted,
      ready,
      muted,
      contextState: ctx ? ctx.state : 'none',
      playbackRate: s.rate,
      gain: s.gain,
      // 模型主频：30.5047 Hz 每 km/h（25 km/h → 762.6 Hz）
      freqHz: K_WHINE_HZ_PER_KMH * s.speedKmh,
      speedKmh: s.speedKmh,
      load: s.load,
      sample: `音频/电机声/ride_40s.wav @${LOOP_START.toFixed(1)}–${LOOP_END.toFixed(2)}s`,
      error
    };
  }

  return { start, resume, update, toggleMute, state, isMuted: () => muted };
}
