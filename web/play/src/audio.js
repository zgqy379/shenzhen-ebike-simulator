// 音频层：Web Audio 实时合成 + 既有离线电机样本。
// 浏览器自动播放策略：首次点击「开始骑行」后 start() 才创建/恢复 AudioContext。
//
// 电机声映射沿用 音频/电机声/analysis.json 的实测拟合：
//   样本 ride_40s.wav 的 18–22s 恒速段（25 km/h，主频 762.6 Hz），playbackRate = kmh / 25。
//   负载改变响度与低通截止频率，不改音高。
const REF_KMH = 25;
const LOOP_START = 18.0;
const K_ELEC_HZ_PER_KMH = 30.5047 / 6;
const LOOP_PERIODS = 14;
const LOOP_PERIOD = 36 / (K_ELEC_HZ_PER_KMH * REF_KMH);
const LOOP_END = LOOP_START + LOOP_PERIODS * LOOP_PERIOD;

export function createAudio() {
  let ctx = null, master = null;
  let motorSrc = null, motorGain = null, motorTone = null, motorBuffer = null;
  let rainSrc = null, rainGain = null;
  let muted = false, ready = false, error = null;
  let unlocking = null;
  // 基础配乐：程序化 Lo-fi / 城市夜行 synth pad + bass + 拨片琶音（零外部素材，避免版权问题）
  let musicGain = null, musicOn = true, musicTimer = null, musicStep = 0, nextMusicTime = 0;
  const MUSIC_BEAT = 60 / 76;
  const MUSIC_CHORDS = [
    [220.00, 261.63, 329.63, 392.00], // Am7
    [174.61, 220.00, 261.63, 349.23], // Fmaj7
    [130.81, 196.00, 261.63, 329.63], // Cmaj7
    [196.00, 246.94, 293.66, 392.00]  // G
  ];
  const st = { speedKmh: 0, load: 0, playing: false, muted: false, ready: false, error: null, musicOn: true, musicStep: 0 };

  function ensure() {
    if (ctx) return ctx;
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) { error = '浏览器不支持 Web Audio'; st.error = error; return null; }
    ctx = new AC();
    master = ctx.createGain();
    master.gain.value = muted ? 0 : 0.75;
    master.connect(ctx.destination);
    // 电机链：source -> lowpass -> gain -> master
    motorTone = ctx.createBiquadFilter();
    motorTone.type = 'lowpass'; motorTone.frequency.value = 1400; motorTone.Q.value = 0.7;
    motorGain = ctx.createGain(); motorGain.gain.value = 0;
    motorTone.connect(motorGain).connect(master);
    // 雨声底噪：带通白噪（按天气调增益）
    const len = ctx.sampleRate * 2;
    const buf = ctx.createBuffer(1, len, ctx.sampleRate);
    const d = buf.getChannelData(0);
    let seed = 1234567;
    for (let i = 0; i < len; i++) { seed = (seed * 1664525 + 1013904223) >>> 0; d[i] = (seed / 4294967296) * 2 - 1; }
    rainSrc = ctx.createBufferSource(); rainSrc.buffer = buf; rainSrc.loop = true;
    const rf = ctx.createBiquadFilter(); rf.type = 'bandpass'; rf.frequency.value = 2400; rf.Q.value = 0.5;
    rainGain = ctx.createGain(); rainGain.gain.value = 0;
    rainSrc.connect(rf).connect(rainGain).connect(master);
    rainSrc.start();
    musicGain = ctx.createGain();
    musicGain.gain.value = musicOn ? 0.9 : 0;
    musicGain.connect(master);
    nextMusicTime = ctx.currentTime + 0.25;
    return ctx;
  }

  function scheduleMusic() {
    if (!ctx || !musicGain || !musicOn) return;
    try {
      const now = ctx.currentTime;
      if (nextMusicTime < now - 1) nextMusicTime = now + 0.05;
      while (nextMusicTime < now + 0.7) {
        const step = musicStep;
        const beatInBar = step % 4;
        const barIdx = Math.floor(step / 4) % MUSIC_CHORDS.length;
        const chord = MUSIC_CHORDS[barIdx];
        const t = nextMusicTime;
        // 和声铺底：每小节起始一次，4 拍长音
        if (beatInBar === 0) {
          for (let i = 0; i < chord.length; i++) {
            const o = ctx.createOscillator(), g = ctx.createGain();
            o.type = i === 0 ? 'triangle' : 'sine';
            o.frequency.value = chord[i] * (1 + (i - 1.5) * 0.0016);
            const peak = (i === 0 ? 0.11 : 0.06);
            g.gain.setValueAtTime(0, t);
            g.gain.linearRampToValueAtTime(peak, t + 0.5);
            g.gain.setValueAtTime(peak, t + MUSIC_BEAT * 3.1);
            g.gain.linearRampToValueAtTime(0, t + MUSIC_BEAT * 4.1);
            o.connect(g).connect(musicGain);
            o.start(t); o.stop(t + MUSIC_BEAT * 4.2);
          }
        }
        // 低音：每拍根音
        {
          const o = ctx.createOscillator(), g = ctx.createGain();
          o.type = 'sine'; o.frequency.value = chord[0] * (barIdx % 2 === 0 ? 0.5 : 0.5);
          g.gain.setValueAtTime(0, t);
          g.gain.linearRampToValueAtTime(0.16, t + 0.03);
          g.gain.exponentialRampToValueAtTime(0.0008, t + MUSIC_BEAT * 0.92);
          o.connect(g).connect(musicGain); o.start(t); o.stop(t + MUSIC_BEAT);
        }
        // 八分音符拨片琶音（轻）
        for (let h = 0; h < 2; h++) {
          const note = chord[(step * 2 + h + barIdx) % chord.length] * 2;
          const o = ctx.createOscillator(), g = ctx.createGain();
          o.type = 'triangle'; o.frequency.value = note;
          const tt = t + h * MUSIC_BEAT * 0.5;
          g.gain.setValueAtTime(0, tt);
          g.gain.linearRampToValueAtTime(0.035, tt + 0.015);
          g.gain.exponentialRampToValueAtTime(0.0005, tt + 0.3);
          o.connect(g).connect(musicGain); o.start(tt); o.stop(tt + 0.32);
        }
        musicStep++; st.musicStep = musicStep;
        nextMusicTime += MUSIC_BEAT;
      }
    } catch (e) { /* 配乐失败不影响主流程 */ }
  }
  function startMusicEngine() {
    if (musicTimer || !ctx) return;
    musicTimer = setInterval(scheduleMusic, 240);
    scheduleMusic();
  }
  function setMusic(on) {
    musicOn = !!on; st.musicOn = musicOn;
    if (ctx && musicGain) musicGain.gain.setTargetAtTime(musicOn ? 0.9 : 0, ctx.currentTime, 0.15);
    if (musicOn) { nextMusicTime = ctx ? ctx.currentTime + 0.1 : 0; scheduleMusic(); }
    return musicOn;
  }
  function toggleMusic() { return setMusic(!musicOn); }

  async function loadBuffer() {
    if (motorBuffer) return motorBuffer;
    const url = new URL('../../音频/电机声/ride_40s.wav', location.href).href;
    const res = await fetch(url);
    if (!res.ok) throw new Error('电机样本 HTTP ' + res.status);
    const arr = await res.arrayBuffer();
    motorBuffer = await ctx.decodeAudioData(arr);
    return motorBuffer;
  }

  async function start() {
    if (unlocking) return unlocking;
    unlocking = (async () => {
      try {
        const c = ensure();
        if (!c) return;
        if (c.state === 'suspended') await c.resume();
        const buf = await loadBuffer();
        if (!motorSrc) {
          motorSrc = c.createBufferSource();
          motorSrc.buffer = buf; motorSrc.loop = true;
          motorSrc.connect(motorTone);
          const period = LOOP_END - LOOP_START;
          const wrap = (t) => LOOP_START + ((t - LOOP_START) % period + period) % period;
          motorSrc.start(c.currentTime, wrap(LOOP_START + 0.5));
          motorSrc.onended = () => {
            try { const t = c.currentTime; motorSrc.start(t, wrap(t - c.currentTime + LOOP_START + 0.5)); } catch (e) {}
          };
        }
        st.ready = ready = true; st.error = null; error = null;
        startMusicEngine();
      } catch (e) {
        error = String(e && e.message ? e.message : e); st.error = error;
        throw e;
      }
    })();
    try { await unlocking; } finally { unlocking = null; }
  }

  async function resume() {
    if (!ctx) return start();
    try { if (ctx.state === 'suspended') await ctx.resume(); } catch (e) {}
  }

  function setMuted(m) {
    muted = !!m; st.muted = muted;
    if (master && ctx) master.gain.setTargetAtTime(muted ? 0 : 0.75, ctx.currentTime, 0.03);
    return muted;
  }
  function toggleMute() { return setMuted(!muted); }

  function update(speedKmh, load) {
    st.speedKmh = speedKmh; st.load = load;
    if (!ctx || !motorSrc || !motorGain) return;
    const now = ctx.currentTime;
    const rate = Math.max(0.02, speedKmh / REF_KMH);
    motorSrc.playbackRate.setTargetAtTime(rate, now, 0.05);
    const gate = Math.min(1, Math.max(0, speedKmh / 1));
    const g = gate * (0.12 + 0.88 * Math.max(0, Math.min(1, load)));
    const vol = (speedKmh < 0.2 ? 0 : 0.2 * g * (0.55 + 0.45 * Math.min(1, speedKmh / 25)));
    motorGain.gain.setTargetAtTime(vol, now, 0.08);
    motorTone.frequency.setTargetAtTime(700 + 1500 * Math.min(1, speedKmh / 25) + 500 * load, now, 0.1);
    st.playing = speedKmh > 0.2;
  }

  function setRain(amount) {
    if (!ctx || !rainGain) return;
    rainGain.gain.setTargetAtTime(Math.max(0, Math.min(1, amount)) * 0.12, ctx.currentTime, 0.4);
  }

  function blip(freq = 620, dur = 0.09, type = 'sine', vol = 0.12) {
    if (!ctx || muted) return;
    try {
      const o = ctx.createOscillator(), g = ctx.createGain();
      o.type = type; o.frequency.value = freq;
      g.gain.setValueAtTime(0, ctx.currentTime);
      g.gain.linearRampToValueAtTime(vol, ctx.currentTime + 0.008);
      g.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + dur);
      o.connect(g).connect(master); o.start(); o.stop(ctx.currentTime + dur + 0.02);
    } catch (e) {}
  }
  function horn() {
    if (!ctx || muted) return;
    try {
      const now = ctx.currentTime;
      for (const f of [392, 494]) {
        const o = ctx.createOscillator(), g = ctx.createGain();
        o.type = 'square'; o.frequency.value = f;
        g.gain.setValueAtTime(0, now); g.gain.linearRampToValueAtTime(0.055, now + 0.01);
        g.gain.setValueAtTime(0.055, now + 0.26); g.gain.exponentialRampToValueAtTime(0.0001, now + 0.34);
        o.connect(g).connect(master); o.start(now); o.stop(now + 0.36);
      }
    } catch (e) {}
  }
  function sting(kind = 'info') {
    if (kind === 'bad') { blip(220, 0.18, 'sawtooth', 0.1); setTimeout(() => blip(165, 0.22, 'sawtooth', 0.09), 120); }
    else if (kind === 'good') { blip(660, 0.1, 'sine', 0.09); setTimeout(() => blip(880, 0.14, 'sine', 0.08), 90); }
    else if (kind === 'warn') { blip(440, 0.12, 'triangle', 0.09); }
    else blip(520, 0.08, 'sine', 0.07);
  }
  function drone() {
    if (!ctx || muted) return;
    try {
      const now = ctx.currentTime;
      const o = ctx.createOscillator(), g = ctx.createGain();
      o.type = 'sawtooth'; o.frequency.setValueAtTime(180, now); o.frequency.linearRampToValueAtTime(260, now + 0.5); o.frequency.linearRampToValueAtTime(190, now + 1.2);
      g.gain.setValueAtTime(0, now); g.gain.linearRampToValueAtTime(0.06, now + 0.08); g.gain.exponentialRampToValueAtTime(0.0001, now + 1.3);
      o.connect(g).connect(master); o.start(now); o.stop(now + 1.35);
    } catch (e) {}
  }
  function splash() {
    if (!ctx || muted) return;
    try {
      const now = ctx.currentTime;
      const len = ctx.sampleRate * 0.45;
      const b = ctx.createBuffer(1, len, ctx.sampleRate);
      const d = b.getChannelData(0);
      for (let i = 0; i < len; i++) d[i] = (Math.random() * 2 - 1) * Math.pow(1 - i / len, 2);
      const s = ctx.createBufferSource(); s.buffer = b;
      const f = ctx.createBiquadFilter(); f.type = 'highpass'; f.frequency.value = 1200;
      const g = ctx.createGain(); g.gain.value = 0.14;
      s.connect(f).connect(g).connect(master); s.start(now);
    } catch (e) {}
  }

  return {
    start, resume, update, setRain, setMuted, toggleMute, horn, sting, drone, splash, setMusic, toggleMusic,
    state: () => ({ ...st, contextState: ctx ? ctx.state : 'none' })
  };
}