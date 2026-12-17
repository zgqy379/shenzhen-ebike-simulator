// 音频层：五层总线 + 自适应分层配乐 + 路段环境层 + 连续电机合成 + 事件音效库。
//
// 设计依据：PRD 10.1–10.5（连续音高 + 负载合成、五层总线、雨夜/路段环境、事件与结局反馈）。
// 资产：web/play/audio/*.ogg（tools/audio/build_web_audio.py 生成，全部自制/原创程序化合成）。
// 浏览器自动播放策略：首次点击「开始骑行」等用户手势后 start() 才创建/恢复 AudioContext。
// 容错：音频资产异步加载、失败不阻塞开始；关键音效（UI/喇叭/事件/配乐）保留程序化合成兜底。
//
// 电机声连续合成沿用 音频/电机声/analysis.json 的实测拟合：
//   电气基频 f_e = 5.0841 Hz/(km/h)，6 阶啸叫 6·f_e（25 km/h → 762.6 Hz）；
//   谐波阶次与权重来自 game/Assets/Config/Tuning/motor_params.json（base/load 两套谱）。
//   连续振荡器之外叠加 ride_40s.wav 18–21.965s 恒速段循环作为质感层（rate = kmh/25）。
const REF_KMH = 25;
const LOOP_START = 18.0;
const K_ELEC_HZ_PER_KMH = 30.5047 / 6;
const LOOP_PERIODS = 14;
const LOOP_PERIOD = 36 / (K_ELEC_HZ_PER_KMH * REF_KMH);
const LOOP_END = LOOP_START + LOOP_PERIODS * LOOP_PERIOD;

const MUSIC_BPM = 90;
const MUSIC_BEAT = 60 / MUSIC_BPM;
const MUSIC_BAR = MUSIC_BEAT * 4;
const MUSIC_LOOP_SEC = 32.0;
const MASTER_LEVEL = 0.85;
const MUSIC_BUS_LEVEL = 0.82;
const AMB_BUS_LEVEL = 0.9;

const LAYER_KEYS = ['musicMain', 'musicTension', 'musicRhythm', 'musicRelease'];
const LAYER_NAMES = { musicMain: 'main', musicTension: 'tension', musicRhythm: 'rhythm', musicRelease: 'release' };
const AMB_KEYS = ['bedCity', 'bedTraffic', 'bedAc', 'ambMainRoad', 'ambNightStreet', 'ambHeavyRain', 'ambBridge', 'ambConstruction', 'ambOffice', 'ambMarket', 'ambVillage'];
const BUS_KEYS = ['music', 'ui', 'veh', 'sfx', 'amb'];

const HARMONICS = [
  [1, 0.03, 0.03],
  [2, 0.10, 0.12],
  [4, 0.03, 0.06],
  [6, 0.36, 0.06],
  [12, 0.03, 0.05],
  [18, 0.01, 0.02]
];

const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const lerp = (a, b, t) => a + (b - a) * t;
const r2 = (v) => Math.round(v * 100) / 100;

function mulberry32(seed) {
  let a = seed >>> 0;
  return function () {
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// ---------- 事件 → 音效清单 ----------
const c = (name, gain = 0.7, delay = 0, pan = 0, bus = 'sfx') => ({ name, gain, delay, pan, bus });
const EVENT_CUES = {
  T01: [c('evT01RiderPass', 0.72, 0, 0.25)],
  T02: [c('evT02GroupStart', 0.70)],
  T03: [c('evT03Headon', 0.78, 0, 0.1)],
  T04: [c('evT04ParkedBlock', 0.66)],
  T05: [c('evT01RiderPass', 0.50)],
  T06: [c('evT04ParkedBlock', 0.52)],
  T07: [c('evT04ParkedBlock', 0.52)],
  T08: [c('evT04ParkedBlock', 0.55)],
  T09: [c('evT01RiderPass', 0.46, 0, -0.25)],
  T10: [c('evT01RiderPass', 0.60, 0, 0.22)],
  R01: [c('evR01Drone', 0.68), c('evMegaphone', 0.50, 0.55, -0.1)],
  R02: [c('evR02Police', 0.72)],
  R03: [c('evR06Fine', 0.58)],
  R04: [c('evR05WrongLane', 0.68)],
  R05: [c('evR05WrongLane', 0.68)],
  R06: [c('evR05WrongLane', 0.60)],
  R07: [c('evR02Police', 0.50)],
  R08: [c('uiConfirm', 0.55, 0, 0, 'ui')],
  W01: [c('evW01RainSurge', 0.76)],
  W02: [c('evA05Splash', 0.65)],
  W03: [c('evW01RainSurge', 0.50)],
  W06: [c('thunder1', 0.62)],
  P01: [c('uiClick', 0.48, 0, 0, 'ui')],
  P02: [c('uiConfirm', 0.52, 0, 0, 'ui')],
  P03: [c('uiClick', 0.45, 0, 0, 'ui')],
  P04: [c('uiConfirm', 0.52, 0, 0, 'ui')],
  P05: [c('evBatterySwap', 0.62)],
  P06: [c('uiClick', 0.48, 0, 0, 'ui')],
  P07: [c('uiClick', 0.52, 0, 0, 'ui')],
  P08: [c('uiClick', 0.45, 0, 0, 'ui')],
  P09: [c('uiBack', 0.52, 0, 0, 'ui')],
  P10: [c('uiClick', 0.45, 0, 0, 'ui')],
  A01: [c('evGuardrail', 0.62)],
  A02: [c('evLostNavigation', 0.60)],
  A03: [c('uiBack', 0.52, 0, 0, 'ui')],
  A04: [c('evCollision', 0.65)],
  A06: [c('evGuardrail', 0.50)],
  F01: [c('evF01Sunset', 0.72)],
  F02: [c('evF02LightsShow', 0.72)],
  F03: [c('evF01Sunset', 0.60)],
  F04: [c('uiClick', 0.48, 0, 0, 'ui')],
  F05: [c('uiConfirm', 0.52, 0, 0, 'ui')],
  F06: [c('evF01Sunset', 0.65)]
};
const VISUAL_SFX = {
  rain: 'evW01RainSurge', splash: 'evA05Splash', golden: 'evF01Sunset', lights: 'evF02LightsShow',
  police: 'evR02Police', drone: 'evR01Drone'
};

function releaseMoodOf(o) {
  if (o.phase === 'result') return 1;
  if (o.phase === 'menu') return 0;
  if (o.section === 'S5') return 0.7;
  if (o.section === 'S4') return 0.15;
  return 0;
}

function musicWeights(o) {
  const duck = o.paused ? 0.28 : (o.photo ? 0.5 : 1);
  let main = 0.68, tension = 0.05, rhythm = 0.16, release = 0.04;
  if (o.phase === 'menu') {
    main = 0.56; tension = 0; rhythm = 0; release = 0.12;
  } else if (o.phase === 'result') {
    main = 0.22; tension = 0; rhythm = 0; release = 0.85;
  } else {
    switch (o.section) {
      case 'S1': main = 0.72; tension = 0.03; rhythm = 0.10; release = 0.04; break;
      case 'S2': main = 0.72; tension = 0.06; rhythm = 0.22; release = 0.02; break;
      case 'S3': main = 0.68; tension = 0.10; rhythm = 0.34; release = 0.02; break;
      case 'S4': main = 0.58; tension = 0.04; rhythm = 0.55; release = 0.08; break;
      case 'S5': main = 0.50; tension = 0.03; rhythm = 0.09; release = 0.58; break;
      default: break;
    }
  }
  const ev = o.activeEventId ? 1 : 0;
  const tensionBoost = Math.max(o.tension || 0, ev ? 0.58 : 0);
  if (tensionBoost > 0.06 && o.phase === 'playing') {
    tension = Math.max(tension, tensionBoost);
    main *= 0.86;
    rhythm *= 0.85;
  }
  const rm = releaseMoodOf(o);
  if (rm > 0) release = Math.max(release, rm * 0.78);
  if (o.section === 'S5' && o.phase === 'playing') {
    main = 0.50; rhythm = 0.09; tension = 0.03; release = Math.max(release, 0.60);
  }
  if (o.phase === 'result') { main = 0.22; rhythm = 0; tension = 0; release = 0.85; }
  return {
    main: +clamp(main * duck, 0, 1.2).toFixed(3),
    tension: +clamp(tension * duck, 0, 1.2).toFixed(3),
    rhythm: +clamp(rhythm * duck, 0, 1.2).toFixed(3),
    release: +clamp(release * duck, 0, 1.2).toFixed(3)
  };
}

function ambienceWeights(o) {
  const w = {};
  for (const k of AMB_KEYS) w[k] = 0;
  const rain = clamp(o.rainAmount, 0, 1);
  if (o.phase === 'menu' || o.phase === 'result') {
    w.bedCity = 0.48; w.bedTraffic = 0.20; w.bedAc = 0.10;
    w.ambNightStreet = 0.55; w.ambMainRoad = 0.25; w.ambOffice = 0.10;
  } else {
    switch (o.section) {
      case 'S1':
        w.bedCity = 0.46; w.bedTraffic = 0.20; w.bedAc = 0.42;
        w.ambOffice = 0.72; w.ambNightStreet = 0.22; w.ambMainRoad = 0.16;
        break;
      case 'S2':
        w.bedCity = 0.46; w.bedTraffic = 0.34; w.bedAc = 0.10;
        w.ambMainRoad = 0.70; w.ambNightStreet = 0.36; w.ambConstruction = 0.20; w.ambOffice = 0.12;
        break;
      case 'S3':
        w.bedCity = 0.48; w.bedTraffic = 0.36; w.bedAc = 0.05;
        w.ambMainRoad = 0.62; w.ambBridge = 0.50; w.ambConstruction = 0.32; w.ambNightStreet = 0.34;
        break;
      case 'S4':
        w.bedCity = 0.44; w.bedTraffic = 0.18; w.bedAc = 0.12;
        w.ambMarket = 1.0; w.ambNightStreet = 0.30; w.ambConstruction = 0.10;
        break;
      case 'S5':
        w.bedCity = 0.44; w.bedTraffic = 0.16; w.bedAc = 0.52;
        w.ambVillage = 0.95; w.ambNightStreet = 0.22; w.ambConstruction = 0.08;
        break;
      default:
        w.bedCity = 0.44; w.ambNightStreet = 0.35;
    }
  }
  if (rain > 0.02) {
    let rainW = 0.95 * Math.pow(rain, 1.1);
    if (o.section === 'S4' && o.phase === 'playing') rainW *= 0.62; // 步行街有骑楼遮挡
    if (o.section === 'S1' && o.phase === 'playing') rainW *= 0.78; // 园区楼宇遮挡
    w.ambHeavyRain = rainW;
    w.ambNightStreet = Math.max(w.ambNightStreet, 0.16 * rain);
    w.bedTraffic *= (1 - 0.35 * rain);
    w.ambMainRoad *= (1 - 0.22 * rain);
  }
  const duck = o.paused ? 0.30 : (o.photo ? 0.55 : 1);
  for (const k of AMB_KEYS) w[k] = +(w[k] * duck).toFixed(3);
  return w;
}

export function createAudio() {
  let ctx = null, master = null, comp = null, convolver = null;
  const buses = {};
  let ready = false, error = null, muted = false, musicOn = true;
  let unlocking = null;
  let buffers = {};
  let assetsStarted = false, assetsFinished = false;

  // 音乐
  let musicEngineStarted = false, musicAnchor = 0, musicStartPerf = 0;
  const layerGains = {};
  const musicSources = {};
  let fallbackMusicTimer = null;

  // 环境
  const ambNodes = {};
  let rainNoiseSrc = null, rainNoiseGain = null;
  let thunderCooldown = 12;
  let lastThunderTick = 0;
  let lastThunder = null;

  // 电机 / 载具
  let motor = {};
  let lastMotorAt = 0, lastAmbAt = 0, lastMixAt = 0;
  let ambDirty = true, mixDirty = true;
  let accelCooldown = 0, brakeCooldown = 0, turnCooldown = 0, hornCooldown = 0;
  const prevInput = { throttle: 0, brake: 0, steer: 0 };
  const rnd = mulberry32(0x51ee7c0d);
  let lastCue = null;

  const st = {
    speedKmh: 0, load: 0, playing: false, muted: false, ready: false, error: null,
    musicOn: true, musicStep: 0, musicBar: 0,
    section: 'S1', phase: 'menu', paused: false, photo: false, pushing: false,
    rainAmount: 0, assetsTotal: 0, assetsLoaded: 0, assetsFailed: 0, assetsReady: false,
    layers: { main: 0, tension: 0, rhythm: 0, release: 0 },
    motor: { hz: 0, whineHz: 0, f_e: 0, gain: 0, sampleGain: 0, tireGain: 0, windGain: 0, chainGain: 0, load: 0, active: false, mode: 'idle' },
    amb: { rainAmount: 0, weights: {} },
    tension: 0, releaseMood: 0, activeEventId: null,
    lastSfx: null, lastSfxAt: 0, sfxCount: 0, lastCueId: null, lastOutcome: null, lastThunder: null,
    recentSfx: []
  };

  function refreshDerived() {
    st.releaseMood = releaseMoodOf(st);
    st.amb = { rainAmount: st.rainAmount, weights: ambienceWeights(st) };
    st.layers = musicWeights(st);
    st.playing = st.phase === 'playing' && !st.paused && !st.photo && st.speedKmh > 0.2;
  }

  function recordSfx(name) {
    const t = ctx ? r2(ctx.currentTime) : 0;
    st.lastSfx = name;
    st.lastSfxAt = t;
    st.sfxCount++;
    st.recentSfx.push({ name, t });
    if (st.recentSfx.length > 24) st.recentSfx.shift();
  }

  function busNode(name) {
    return buses[name] || buses.sfx || master;
  }

  // ---------- 合成噪声 / 混响 IR ----------
  function makeNoiseBuffer(seconds, channels = 1, seed = 12345) {
    const len = Math.max(1, Math.round(ctx.sampleRate * seconds));
    const buf = ctx.createBuffer(channels, len, ctx.sampleRate);
    for (let ch = 0; ch < channels; ch++) {
      const d = buf.getChannelData(ch);
      let s = (seed + ch * 7919) >>> 0;
      for (let i = 0; i < len; i++) {
        s = (s * 1664525 + 1013904223) >>> 0;
        d[i] = (s / 4294967296) * 2 - 1;
      }
    }
    return buf;
  }

  function makeReverbIR(seconds = 2.1, decay = 3.2) {
    const sr = ctx.sampleRate;
    const len = Math.round(sr * seconds);
    const buf = ctx.createBuffer(2, len, sr);
    for (let ch = 0; ch < 2; ch++) {
      const d = buf.getChannelData(ch);
      let s = (0x9e3779b9 + ch * 104729) >>> 0;
      let lp = 0;
      for (let i = 0; i < len; i++) {
        s = (s * 1664525 + 1013904223) >>> 0;
        const n = (s / 4294967296) * 2 - 1;
        lp = lp * 0.62 + n * 0.38; // 稍暗的尾音，避免高频金属感
        const t = i / len;
        const env = Math.pow(1 - t, decay) * Math.exp(-t * 2.1);
        d[i] = lp * env * (i < 400 ? i / 400 : 1);
      }
    }
    return buf;
  }

  // ---------- 图构建 ----------
  function buildGraph(c) {
    master = c.createGain();
    master.gain.value = muted ? 0 : MASTER_LEVEL;
    comp = c.createDynamicsCompressor();
    comp.threshold.value = -16; comp.knee.value = 20; comp.ratio.value = 3;
    comp.attack.value = 0.005; comp.release.value = 0.24;
    master.connect(comp); comp.connect(c.destination);

    const busLevel = { music: musicOn ? MUSIC_BUS_LEVEL : 0, amb: AMB_BUS_LEVEL, veh: 0.92, sfx: 0.95, ui: 0.90 };
    for (const k of BUS_KEYS) {
      const g = c.createGain(); g.gain.value = busLevel[k];
      g.connect(master); buses[k] = g;
    }

    // 合成混响（湿声发送）
    convolver = c.createConvolver();
    convolver.buffer = makeReverbIR(2.1, 3.0);
    const wetReturn = c.createGain(); wetReturn.gain.value = 0.82;
    convolver.connect(wetReturn); wetReturn.connect(master);
    const send = (busName, amt) => { const g = c.createGain(); g.gain.value = amt; buses[busName].connect(g); g.connect(convolver); };
    send('music', 0.15); send('sfx', 0.11); send('ui', 0.14); send('veh', 0.04);

    // 配乐分轨增益
    for (const key of LAYER_KEYS) {
      const g = c.createGain(); g.gain.value = 0;
      g.connect(buses.music); layerGains[key] = g;
    }
    // 环境层增益
    for (const key of AMB_KEYS) {
      const g = c.createGain(); g.gain.value = 0;
      g.connect(buses.amb); ambNodes[key] = { gain: g, src: null };
    }
    buildMotorGraph(c);
    buildRainNoise(c);
  }

  function buildMotorGraph(c) {
    const real = new Float32Array(19);
    const imagBase = new Float32Array(19);
    const imagLoad = new Float32Array(19);
    for (const [order, b, l] of HARMONICS) { imagBase[order] = b; imagLoad[order] = l; }
    const baseWave = c.createPeriodicWave(real, imagBase, { disableNormalization: true });
    const loadWave = c.createPeriodicWave(real, imagLoad, { disableNormalization: true });

    const baseOsc = c.createOscillator(); baseOsc.setPeriodicWave(baseWave); baseOsc.frequency.value = 1;
    const loadOsc = c.createOscillator(); loadOsc.setPeriodicWave(loadWave); loadOsc.frequency.value = 1;
    const bodyOsc = c.createOscillator(); bodyOsc.type = 'sawtooth'; bodyOsc.frequency.value = 1;
    const baseGain = c.createGain(); baseGain.gain.value = 0.72;
    const loadGain = c.createGain(); loadGain.gain.value = 0;
    const bodyFilter = c.createBiquadFilter(); bodyFilter.type = 'lowpass'; bodyFilter.frequency.value = 220; bodyFilter.Q.value = 0.7;
    const bodyGain = c.createGain(); bodyGain.gain.value = 0.055;
    const synthSum = c.createGain(); synthSum.gain.value = 0.9;
    baseOsc.connect(baseGain); baseGain.connect(synthSum);
    loadOsc.connect(loadGain); loadGain.connect(synthSum);
    bodyOsc.connect(bodyFilter); bodyFilter.connect(bodyGain); bodyGain.connect(synthSum);

    const motorTone = c.createBiquadFilter(); motorTone.type = 'lowpass'; motorTone.frequency.value = 1400; motorTone.Q.value = 0.7;
    const motorGain = c.createGain(); motorGain.gain.value = 0;
    synthSum.connect(motorTone); motorTone.connect(motorGain); motorGain.connect(buses.veh);

    const noiseBuf = makeNoiseBuffer(2.0, 1, 0x4d07);
    const whineSrc = c.createBufferSource(); whineSrc.buffer = noiseBuf; whineSrc.loop = true;
    const whineFilter = c.createBiquadFilter(); whineFilter.type = 'bandpass'; whineFilter.frequency.value = 762; whineFilter.Q.value = 5.0;
    const whineGain = c.createGain(); whineGain.gain.value = 0;
    whineSrc.connect(whineFilter); whineFilter.connect(whineGain); whineGain.connect(motorTone);

    const sampleGain = c.createGain(); sampleGain.gain.value = 0;
    sampleGain.connect(motorTone);

    // 胎噪 / 风噪
    const tireSrc = c.createBufferSource(); tireSrc.buffer = noiseBuf; tireSrc.loop = true;
    const tireFilter = c.createBiquadFilter(); tireFilter.type = 'bandpass'; tireFilter.frequency.value = 520; tireFilter.Q.value = 0.6;
    const tireGain = c.createGain(); tireGain.gain.value = 0;
    tireSrc.connect(tireFilter); tireFilter.connect(tireGain); tireGain.connect(buses.veh);
    const windSrc = c.createBufferSource(); windSrc.buffer = noiseBuf; windSrc.loop = true;
    const windFilter = c.createBiquadFilter(); windFilter.type = 'highpass'; windFilter.frequency.value = 900; windFilter.Q.value = 0.5;
    const windGain = c.createGain(); windGain.gain.value = 0;
    windSrc.connect(windFilter); windFilter.connect(windGain); windGain.connect(buses.veh);

    // 链条层
    const chainGain = c.createGain(); chainGain.gain.value = 0; chainGain.connect(buses.veh);

    baseOsc.start(); loadOsc.start(); bodyOsc.start(); whineSrc.start(); tireSrc.start(); windSrc.start();
    motor = {
      baseOsc, loadOsc, bodyOsc, baseGain, loadGain, bodyFilter, bodyGain, synthSum, motorTone, motorGain,
      whineFilter, whineGain, sampleGain, sampleSrc: null, chainGain, chainSrc: null,
      tireFilter, tireGain, windFilter, windGain
    };
  }

  function buildRainNoise(c) {
    const buf = makeNoiseBuffer(2.0, 2, 0x7a1f);
    rainNoiseSrc = c.createBufferSource(); rainNoiseSrc.buffer = buf; rainNoiseSrc.loop = true;
    const hp = c.createBiquadFilter(); hp.type = 'highpass'; hp.frequency.value = 650; hp.Q.value = 0.5;
    const bp = c.createBiquadFilter(); bp.type = 'bandpass'; bp.frequency.value = 2400; bp.Q.value = 0.42;
    rainNoiseGain = c.createGain(); rainNoiseGain.gain.value = 0;
    rainNoiseSrc.connect(hp); hp.connect(bp); bp.connect(rainNoiseGain); rainNoiseGain.connect(buses.amb);
    rainNoiseSrc.start();
  }

  function ensure() {
    if (ctx) return ctx;
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) { error = '浏览器不支持 Web Audio'; st.error = error; return null; }
    try {
      ctx = new AC();
      buildGraph(ctx);
      refreshDerived();
      applyMixer(ctx.currentTime, true);
    } catch (e) {
      error = String(e && e.message ? e.message : e); st.error = error; ctx = null;
      return null;
    }
    return ctx;
  }

  // ---------- 音乐分轨 ----------
  function updateMusicStep() {
    if (!ctx || !musicAnchor) return;
    // 测试/状态用节拍计数按墙钟推进（无声卡的无头环境里 AudioContext 时钟会明显慢于实时）
    const el = musicStartPerf ? (performance.now() - musicStartPerf) / 1000 : (ctx.currentTime - musicAnchor);
    if (el > 0) {
      st.musicStep = Math.floor(el / MUSIC_BEAT);
      st.musicBar = Math.floor(el / MUSIC_BAR) % 12;
    }
  }

  function attachMusicSource(key, buf) {
    if (!ctx || musicSources[key] || !buf) return;
    if (!musicAnchor) musicAnchor = ctx.currentTime + 0.12;
    const now = ctx.currentTime;
    const loopDur = Math.min(MUSIC_LOOP_SEC, Math.max(0.5, buf.duration || MUSIC_LOOP_SEC));
    const src = ctx.createBufferSource();
    src.buffer = buf; src.loop = true;
    src.loopStart = 0; src.loopEnd = loopDur;
    let t0 = now + 0.03, offset = 0;
    if (musicAnchor > now) { t0 = musicAnchor; offset = 0; }
    else if (now > musicAnchor) { offset = (now - musicAnchor) % loopDur; }
    src.connect(layerGains[key]);
    src.start(t0, Math.max(0, Math.min(offset, loopDur - 0.05)));
    musicSources[key] = src;
  }

  function startMusicEngine() {
    if (!ctx || musicEngineStarted) return;
    musicEngineStarted = true;
    musicAnchor = ctx.currentTime + 0.12;
    musicStartPerf = performance.now();
    for (const key of LAYER_KEYS) if (buffers[key]) attachMusicSource(key, buffers[key]);
  }

  const FALLBACK_CHORDS = [
    [220.00, 261.63, 329.63, 392.00],
    [174.61, 220.00, 261.63, 349.23],
    [130.81, 196.00, 246.94, 329.63],
    [196.00, 246.94, 293.66, 392.00]
  ];
  function startFallbackMusic() {
    if (!ctx || fallbackMusicTimer || !musicOn) return;
    let next = ctx.currentTime + 0.12;
    let step = 0;
    const fg = ctx.createGain(); fg.gain.value = 0.5; fg.connect(buses.music);
    fallbackMusicTimer = setInterval(() => {
      if (!ctx || !musicOn) return;
      try {
        const now = ctx.currentTime;
        if (next < now - 1) next = now + 0.05;
        while (next < now + 0.6) {
          const bar = Math.floor(step / 4) % 4;
          const chord = FALLBACK_CHORDS[bar];
          const beatInBar = step % 4;
          const t = next;
          if (beatInBar === 0) {
            for (let i = 0; i < chord.length; i++) {
              const o = ctx.createOscillator(), g = ctx.createGain();
              o.type = i === 0 ? 'triangle' : 'sine';
              o.frequency.value = chord[i] * (1 + (i - 1.5) * 0.0012);
              const peak = i === 0 ? 0.055 : 0.032;
              g.gain.setValueAtTime(0, t);
              g.gain.linearRampToValueAtTime(peak, t + 0.5);
              g.gain.setValueAtTime(peak, t + MUSIC_BEAT * 3.1);
              g.gain.linearRampToValueAtTime(0, t + MUSIC_BEAT * 4.1);
              o.connect(g); g.connect(fg); o.start(t); o.stop(t + MUSIC_BEAT * 4.2);
            }
          }
          const baseOsc = ctx.createOscillator(), bg = ctx.createGain();
          baseOsc.type = 'sine'; baseOsc.frequency.value = chord[0] * 0.5;
          bg.gain.setValueAtTime(0, t);
          bg.gain.linearRampToValueAtTime(0.09, t + 0.03);
          bg.gain.exponentialRampToValueAtTime(0.0006, t + MUSIC_BEAT * 0.92);
          baseOsc.connect(bg); bg.connect(fg); baseOsc.start(t); baseOsc.stop(t + MUSIC_BEAT);
          step++; next += MUSIC_BEAT;
        }
      } catch (e) { /* 兜底配乐不阻塞主流程 */ }
    }, 240);
  }
  function stopFallbackMusic() {
    if (fallbackMusicTimer) { clearInterval(fallbackMusicTimer); fallbackMusicTimer = null; }
  }

  // ---------- 资产加载 ----------
  function loadAssets() {
    if (assetsStarted || !ctx) return;
    assetsStarted = true;
    (async () => {
      try {
        const manifestUrl = new URL('../audio/manifest.json', import.meta.url).href;
        const res = await fetch(manifestUrl);
        if (!res.ok) throw new Error('manifest HTTP ' + res.status);
        const manifest = await res.json();
        const files = (manifest && manifest.files) || {};
        const keys = Object.keys(files);
        st.assetsTotal = keys.length;
        if (!keys.length) throw new Error('empty audio manifest');
        updateMusicStep();
        const queue = keys.slice();
        const worker = async () => {
          while (queue.length) {
            const key = queue.shift();
            const file = files[key] && files[key].file;
            try {
              const url = new URL('../audio/' + file, import.meta.url).href;
              const r = await fetch(url);
              if (!r.ok) throw new Error('HTTP ' + r.status);
              const ab = await r.arrayBuffer();
              const buf = await ctx.decodeAudioData(ab);
              onBuffer(key, buf);
            } catch (e) {
              st.assetsFailed++;
            }
            st.assetsLoaded++;
          }
        };
        const workers = [];
        const nW = Math.min(6, queue.length);
        for (let i = 0; i < nW; i++) workers.push(worker());
        await Promise.all(workers);
        assetsFinished = true;
        st.assetsReady = st.assetsTotal > 0 && st.assetsLoaded >= st.assetsTotal;
        if (!buffers.musicMain) startFallbackMusic();
      } catch (e) {
        assetsFinished = true;
        st.assetsReady = st.assetsTotal > 0 && st.assetsLoaded >= st.assetsTotal;
        startFallbackMusic();
      }
    })();
  }

  function onBuffer(key, buf) {
    buffers[key] = buf;
    if (!ctx) return;
    if (LAYER_KEYS.includes(key)) {
      if (musicEngineStarted) attachMusicSource(key, buf);
      if (key === 'musicMain') stopFallbackMusic();
    } else if (AMB_KEYS.includes(key)) {
      attachAmbSource(key, buf);
    } else if (key === 'motor') {
      attachMotorSample(buf);
    } else if (key === 'vehChain') {
      attachChainSource(buf);
    }
  }

  function attachAmbSource(key, buf) {
    const node = ambNodes[key];
    if (!node || node.src) return;
    const src = ctx.createBufferSource();
    src.buffer = buf; src.loop = true;
    src.connect(node.gain);
    const maxOff = Math.max(0.01, (buf.duration || 30) - 0.1);
    src.start(ctx.currentTime + 0.02, rnd() * maxOff);
    node.src = src;
  }

  function attachMotorSample(buf) {
    if (!ctx || !motor.motorTone || motor.sampleSrc) return;
    const src = ctx.createBufferSource();
    src.buffer = buf; src.loop = true;
    src.loopStart = LOOP_START; src.loopEnd = LOOP_END;
    src.playbackRate.value = 1;
    src.connect(motor.sampleGain);
    const wrap = (t) => LOOP_START + ((t - LOOP_START) % (LOOP_END - LOOP_START) + (LOOP_END - LOOP_START)) % (LOOP_END - LOOP_START);
    src.start(ctx.currentTime + 0.01, wrap(LOOP_START + 0.5));
    motor.sampleSrc = src;
  }

  function attachChainSource(buf) {
    if (!ctx || !motor.chainGain || motor.chainSrc) return;
    const src = ctx.createBufferSource();
    src.buffer = buf; src.loop = true;
    src.connect(motor.chainGain);
    src.start(ctx.currentTime + 0.02);
    motor.chainSrc = src;
  }

  // ---------- 混音应用 ----------
  function applyMixer(now, force) {
    if (!ctx) return;
    applyMusicMix(now, force);
    applyAmbienceState(now, force);
    applyMotorState(now, force);
    tickThunder(now);
  }

  function applyMusicMix(now, force) {
    if (!ctx) return;
    const wnow = performance.now() / 1000;
    if (!force && !mixDirty && wnow - lastMixAt < 0.2) return;
    const dt = lastMixAt ? Math.min(0.5, Math.max(0, wnow - lastMixAt)) : 0;
    lastMixAt = wnow; mixDirty = false;
    if (st.activeEventId) st.tension = Math.max(st.tension, 0.55);
    else st.tension = Math.max(0, st.tension - dt * 0.22);
    refreshDerived();
    const w = st.layers;
    for (const key of LAYER_KEYS) {
      const node = layerGains[key];
      if (node) node.gain.setTargetAtTime(w[LAYER_NAMES[key]] * 0.92, now, 0.35);
    }
    if (buses.music) buses.music.gain.setTargetAtTime(musicOn ? MUSIC_BUS_LEVEL : 0, now, 0.08);
  }

  function applyAmbienceState(now, force) {
    if (!ctx) return;
    const wnow = performance.now() / 1000;
    if (!force && !ambDirty && wnow - lastAmbAt < 0.2) return;
    lastAmbAt = wnow; ambDirty = false;
    refreshDerived();
    const w = st.amb.weights;
    for (const key of AMB_KEYS) {
      const node = ambNodes[key];
      if (node) node.gain.gain.setTargetAtTime(w[key] || 0, now, 0.45);
    }
    const rain = clamp(st.rainAmount, 0, 1);
    const duck = st.paused ? 0.30 : (st.photo ? 0.55 : 1);
    if (rainNoiseGain) rainNoiseGain.gain.setTargetAtTime(0.14 * Math.pow(rain, 1.25) * duck, now, 0.35);
  }

  function applyMotorState(now, force) {
    if (!ctx || !motor.motorGain) return;
    const wnow = performance.now() / 1000;
    if (!force && wnow - lastMotorAt < 0.04) return;
    lastMotorAt = wnow;
    const kmh = Math.max(0, st.speedKmh);
    const load = clamp(st.load, 0, 1);
    const moving = kmh > 0.2;
    const active = moving && st.phase === 'playing' && !st.paused && !st.photo && !st.pushing;
    const pushMove = moving && st.pushing && st.phase === 'playing' && !st.paused && !st.photo;
    const gate = active ? clamp((kmh - 0.2) / 2.5, 0, 1) : 0;
    const sp = clamp(kmh / REF_KMH, 0, 1.4);
    const sp1 = Math.min(1, sp);
    const f_e = kmh * K_ELEC_HZ_PER_KMH;
    const toneFreq = Math.max(1, f_e);
    const whineHz = Math.max(40, f_e * 6);

    if (motor.baseOsc) motor.baseOsc.frequency.setTargetAtTime(toneFreq, now, 0.045);
    if (motor.loadOsc) motor.loadOsc.frequency.setTargetAtTime(toneFreq, now, 0.045);
    if (motor.bodyOsc) motor.bodyOsc.frequency.setTargetAtTime(toneFreq, now, 0.05);
    if (motor.whineFilter) motor.whineFilter.frequency.setTargetAtTime(whineHz, now, 0.06);
    if (motor.sampleSrc) motor.sampleSrc.playbackRate.setTargetAtTime(clamp(kmh / REF_KMH, 0.02, 1.45), now, 0.06);

    const vol = active ? 0.30 * gate * (0.55 + 0.45 * sp1) * (0.62 + 0.42 * load) : 0;
    const baseT = active ? (0.78 - 0.26 * load) : 0;
    const loadT = active ? (0.14 + 0.78 * load) : 0;
    const bodyT = active ? (0.045 + 0.03 * load) : 0;
    const whineT = active ? 0.075 * gate * (0.35 + 0.65 * sp1) * (0.5 + 0.5 * load) : 0;
    const sampleT = active ? 0.30 * gate * (0.55 + 0.45 * sp1) * (0.7 + 0.3 * load) : 0;
    const tireT = active ? 0.095 * Math.pow(sp, 1.3) * (0.8 + 0.35 * st.rainAmount) : (pushMove ? 0.035 * clamp(kmh / 6, 0, 1) : 0);
    const windT = active ? 0.045 * Math.pow(sp, 2.0) : 0;
    const chainT = pushMove ? 0.11 * clamp(kmh / 6, 0, 1) : (active ? 0.028 * sp1 : 0);
    const toneCut = 900 + 1300 * sp1 + 600 * load;

    motor.motorGain.gain.setTargetAtTime(vol, now, 0.07);
    motor.baseGain.gain.setTargetAtTime(baseT, now, 0.08);
    motor.loadGain.gain.setTargetAtTime(loadT, now, 0.08);
    motor.bodyGain.gain.setTargetAtTime(bodyT, now, 0.09);
    motor.whineGain.gain.setTargetAtTime(whineT, now, 0.09);
    motor.sampleGain.gain.setTargetAtTime(sampleT, now, 0.09);
    motor.tireGain.gain.setTargetAtTime(tireT, now, 0.12);
    motor.windGain.gain.setTargetAtTime(windT, now, 0.12);
    motor.chainGain.gain.setTargetAtTime(chainT, now, 0.12);
    motor.motorTone.frequency.setTargetAtTime(toneCut, now, 0.1);
    motor.tireFilter.frequency.setTargetAtTime(420 + 26 * kmh, now, 0.12);

    st.motor = {
      hz: +f_e.toFixed(3), whineHz: +(f_e * 6).toFixed(2), f_e: +f_e.toFixed(3),
      gain: +vol.toFixed(4), sampleGain: +sampleT.toFixed(4), tireGain: +tireT.toFixed(4),
      windGain: +windT.toFixed(4), chainGain: +chainT.toFixed(4), load: +load.toFixed(2),
      active: !!active, mode: active ? (buffers.motor ? 'synth+sample' : 'synth') : (pushMove ? 'push' : 'idle')
    };
  }

  function tickThunder(now) {
    if (!ctx) return;
    const wnow = performance.now() / 1000;
    if (!lastThunderTick) lastThunderTick = wnow;
    const dt = Math.min(1.0, Math.max(0, wnow - lastThunderTick));
    lastThunderTick = wnow;
    if (st.rainAmount > 0.55 && st.phase !== 'paused' && st.phase !== 'result') {
      thunderCooldown -= dt;
      if (thunderCooldown <= 0) {
        thunderCooldown = 16 + rnd() * 22;
        const name = rnd() < 0.5 ? 'thunder1' : 'thunder2';
        if (buffers[name]) {
          const pan = (rnd() * 2 - 1) * 0.6;
          const ok = playSfx(name, { gain: 0.5, pan, record: false });
          if (ok) { lastThunder = { name, t: r2(now) }; st.lastThunder = lastThunder; }
        }
      }
    }
  }

  // ---------- 一次性音效 ----------
  function playSfx(name, opts = {}) {
    if (!ctx) return false;
    const buf = buffers[name];
    if (!buf) return false;
    const gain = opts.gain === undefined ? 1 : opts.gain;
    const rate = clamp(opts.rate === undefined ? 1 : opts.rate, 0.25, 4);
    const pan = opts.pan || 0;
    const delay = opts.delay || 0;
    const t = ctx.currentTime + 0.004 + delay;
    try {
      const src = ctx.createBufferSource();
      src.buffer = buf; src.playbackRate.value = rate;
      const g = ctx.createGain(); g.gain.value = gain;
      src.connect(g);
      let tail = g;
      if (pan && ctx.createStereoPanner) {
        const p = ctx.createStereoPanner(); p.pan.value = clamp(pan, -1, 1);
        g.connect(p); tail = p;
      }
      tail.connect(busNode(opts.bus || 'sfx'));
      src.start(t);
    } catch (e) { return false; }
    if (opts.record !== false) recordSfx(opts.logName || name);
    return true;
  }

  function synthBlip(freq, dur, type = 'sine', vol = 0.1, delay = 0, bus = 'ui', freqEnd = null) {
    if (!ctx) return;
    try {
      const t = ctx.currentTime + delay;
      const o = ctx.createOscillator(), g = ctx.createGain();
      o.type = type; o.frequency.setValueAtTime(freq, t);
      if (freqEnd) o.frequency.exponentialRampToValueAtTime(Math.max(20, freqEnd), t + dur);
      g.gain.setValueAtTime(0, t);
      g.gain.linearRampToValueAtTime(vol, t + 0.008);
      g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
      o.connect(g); g.connect(busNode(bus));
      o.start(t); o.stop(t + dur + 0.03);
    } catch (e) {}
  }

  function uiClick() {
    if (!ctx) return;
    if (playSfx('uiClick', { gain: 0.65, bus: 'ui' })) return;
    synthBlip(640, 0.06, 'sine', 0.07, 0, 'ui');
    recordSfx('uiClick');
  }
  function uiConfirm() {
    if (!ctx) return;
    if (playSfx('uiConfirm', { gain: 0.85, bus: 'ui' })) return;
    synthBlip(660, 0.1, 'sine', 0.08, 0, 'ui');
    synthBlip(880, 0.14, 'sine', 0.07, 0.09, 'ui');
    recordSfx('uiConfirm');
  }
  function uiBack() {
    if (!ctx) return;
    if (playSfx('uiBack', { gain: 0.8, bus: 'ui' })) return;
    synthBlip(440, 0.1, 'triangle', 0.07, 0, 'ui');
    synthBlip(330, 0.13, 'triangle', 0.06, 0.08, 'ui');
    recordSfx('uiBack');
  }
  function photoShutter() {
    if (!ctx) return;
    if (playSfx('photoShutter', { gain: 0.9, bus: 'ui' })) return;
    synthBlip(1200, 0.05, 'square', 0.06, 0, 'ui');
    recordSfx('photoShutter');
  }
  function payment() {
    if (!ctx) return;
    if (playSfx('evPayment', { gain: 0.8, bus: 'sfx' })) return;
    uiConfirm();
  }

  function horn() {
    if (!ctx) return;
    const now = ctx.currentTime;
    if (now < hornCooldown) return;
    hornCooldown = now + 0.22;
    if (playSfx('vehHorn', { gain: 0.85, bus: 'sfx', pan: 0.05 })) return;
    // 新国标电鸡喇叭：高频双音，短促穿透
    synthBlip(1240, 0.28, 'square', 0.05, 0, 'sfx');
    synthBlip(1860, 0.28, 'square', 0.032, 0, 'sfx');
    recordSfx('vehHorn');
  }

  function playCrashSfx(gain = 0.85) {
    if (!ctx) return;
    st.tension = Math.max(st.tension, 0.8); mixDirty = true;
    if (!playSfx('evCollision', { gain, bus: 'sfx' })) {
      synthBlip(95, 0.26, 'square', 0.14, 0, 'sfx', 55);
      recordSfx('evCollision');
    }
    if (!playSfx('evFall', { gain: gain * 0.72, bus: 'sfx', delay: 0.14 })) {
      synthBlip(140, 0.2, 'triangle', 0.07, 0.14, 'sfx');
      recordSfx('evFall');
    }
  }

  function drone() {
    if (!ctx) return;
    if (playSfx('evR01Drone', { gain: 0.65, bus: 'sfx' })) return;
    try {
      const now = ctx.currentTime;
      const o = ctx.createOscillator(), g = ctx.createGain();
      o.type = 'sawtooth';
      o.frequency.setValueAtTime(180, now); o.frequency.linearRampToValueAtTime(260, now + 0.5); o.frequency.linearRampToValueAtTime(190, now + 1.2);
      g.gain.setValueAtTime(0, now); g.gain.linearRampToValueAtTime(0.055, now + 0.08); g.gain.exponentialRampToValueAtTime(0.0001, now + 1.3);
      o.connect(g); g.connect(busNode('sfx')); o.start(now); o.stop(now + 1.35);
    } catch (e) {}
    recordSfx('evR01Drone');
  }

  function splash() {
    if (!ctx) return;
    if (playSfx('evA05Splash', { gain: 0.68, bus: 'sfx' })) return;
    try {
      const now = ctx.currentTime;
      const len = Math.floor(ctx.sampleRate * 0.45);
      const b = ctx.createBuffer(1, len, ctx.sampleRate);
      const d = b.getChannelData(0);
      for (let i = 0; i < len; i++) d[i] = (Math.random() * 2 - 1) * Math.pow(1 - i / len, 2);
      const s = ctx.createBufferSource(); s.buffer = b;
      const f = ctx.createBiquadFilter(); f.type = 'highpass'; f.frequency.value = 1200;
      const g = ctx.createGain(); g.gain.value = 0.14;
      s.connect(f); f.connect(g); g.connect(busNode('sfx')); s.start(now);
    } catch (e) {}
    recordSfx('evA05Splash');
  }

  function playVisualSfx(visual, gain) {
    if (visual === 'crash') { playCrashSfx(gain); return 'evCollision'; }
    const name = VISUAL_SFX[visual];
    if (!name) return null;
    if (playSfx(name, { gain, bus: 'sfx' })) return name;
    return null;
  }

  function eventCue(eventId) {
    if (!ctx || !eventId) return null;
    const list = EVENT_CUES[eventId];
    if (!list || !list.length) return null;
    const now = ctx.currentTime;
    if (lastCue && lastCue.id === eventId && now - lastCue.t < 0.5) return lastCue;
    const names = [];
    for (const item of list) {
      const ok = playSfx(item.name, { gain: item.gain, delay: item.delay, pan: item.pan, bus: item.bus });
      if (ok) names.push(item.name);
    }
    lastCue = { id: eventId, t: now, sfx: names };
    st.lastCueId = eventId;
    if (names.length) { mixDirty = true; }
    return lastCue;
  }

  function outcome(res, eventId) {
    if (!ctx || !res) return null;
    const now = ctx.currentTime;
    const cueRecent = !!(eventId && lastCue && lastCue.id === eventId && now - lastCue.t < 3.5);
    const kind = res.kind || 'info';
    let sfx = null;
    let skipped = false;
    if (res.visual) {
      const target = res.visual === 'crash' ? 'evCollision' : VISUAL_SFX[res.visual];
      if (target && cueRecent && lastCue.sfx.includes(target)) {
        skipped = true; sfx = 'cue-duplicate';
      } else {
        const g = res.visual === 'crash' ? 0.85 : (cueRecent ? 0.55 : 0.78);
        const played = playVisualSfx(res.visual, g);
        sfx = played || 'fallback-ui';
        if (!played) {
          if (kind === 'good') uiConfirm(); else if (kind === 'bad') uiBack(); else uiClick();
        }
      }
    } else {
      if (kind === 'good') { uiConfirm(); sfx = 'uiConfirm'; }
      else if (kind === 'bad') { uiBack(); sfx = 'uiBack'; }
      else if (kind === 'warn') {
        if (playSfx('uiBack', { gain: 0.55, bus: 'ui' })) sfx = 'uiBack';
        else { synthBlip(392, 0.12, 'triangle', 0.06, 0, 'ui'); recordSfx('uiBack'); sfx = 'uiBack'; }
      } else { uiClick(); sfx = 'uiClick'; }
    }
    st.lastOutcome = { eventId: eventId || null, kind, visual: res.visual || null, sfx, skipped };
    return st.lastOutcome;
  }

  function sting(kind = 'info') {
    if (kind === 'good') uiConfirm();
    else if (kind === 'bad') uiBack();
    else if (kind === 'warn') {
      if (!playSfx('uiBack', { gain: 0.55, bus: 'ui' })) {
        if (ctx) { synthBlip(392, 0.12, 'triangle', 0.06, 0, 'ui'); recordSfx('uiBack'); }
      }
    } else uiClick();
  }

  // ---------- 状态切换 ----------
  function setSection(id) {
    if (!id) return;
    if (st.section === id) return;
    st.section = id; mixDirty = true; ambDirty = true; refreshDerived();
  }
  function setPhase(p) {
    if (!p || st.phase === p) return;
    st.phase = p; mixDirty = true; ambDirty = true; refreshDerived();
  }
  function setPaused(b) {
    b = !!b;
    if (st.paused === b) return;
    st.paused = b; mixDirty = true; ambDirty = true; refreshDerived();
  }
  function setPhotoMode(b) {
    b = !!b;
    if (st.photo === b) return;
    st.photo = b; mixDirty = true; ambDirty = true; refreshDerived();
  }
  function setActiveEvent(id) {
    id = id || null;
    if (st.activeEventId === id) return;
    st.activeEventId = id;
    if (id) st.tension = Math.max(st.tension, 0.55);
    mixDirty = true; refreshDerived();
  }
  function setRain(amount) {
    st.rainAmount = clamp(Number(amount) || 0, 0, 1);
    ambDirty = true; mixDirty = true; refreshDerived();
  }

  function setMuted(m) {
    muted = !!m; st.muted = muted;
    if (master && ctx) master.gain.setTargetAtTime(muted ? 0 : MASTER_LEVEL, ctx.currentTime, 0.03);
    return muted;
  }
  function toggleMute() { return setMuted(!muted); }

  function setMusic(on) {
    musicOn = !!on; st.musicOn = musicOn;
    if (ctx && buses.music) buses.music.gain.setTargetAtTime(musicOn ? MUSIC_BUS_LEVEL : 0, ctx.currentTime, 0.08);
    if (!musicOn) stopFallbackMusic();
    else if (assetsFinished && !buffers.musicMain) startFallbackMusic();
    return musicOn;
  }
  function toggleMusic() { return setMusic(!musicOn); }

  // ---------- 生命周期 ----------
  async function start() {
    if (unlocking) return unlocking;
    unlocking = (async () => {
      try {
        const c = ensure();
        if (!c) return;
        if (c.state === 'suspended') { try { await c.resume(); } catch (e) {} }
        ready = true; st.ready = true; st.error = null; error = null;
        startMusicEngine();
        loadAssets();
        applyMixer(ctx.currentTime, true);
        updateMusicStep();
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

  // ---------- 每帧更新 ----------
  function update(speedKmh, load, opts = {}) {
    const sp = Number(speedKmh);
    st.speedKmh = Number.isFinite(sp) ? Math.max(0, sp) : 0;
    st.load = clamp(Number(load) || 0, 0, 1);
    if (opts.section) st.section = opts.section;
    if (opts.pushing !== undefined) st.pushing = !!opts.pushing;
    if (opts.phase) st.phase = opts.phase;
    if (opts.paused !== undefined) st.paused = !!opts.paused;
    if (opts.photo !== undefined) st.photo = !!opts.photo;
    if ('activeEventId' in opts) st.activeEventId = opts.activeEventId || null;
    if (opts.rainAmount !== undefined) st.rainAmount = clamp(Number(opts.rainAmount) || 0, 0, 1);
    refreshDerived();
    if (!ctx) return;
    const now = ctx.currentTime;
    const kmh = st.speedKmh;
    const active = st.phase === 'playing' && !st.paused && !st.photo;
    const thr = clamp(Number(opts.throttle) || 0, 0, 1);
    const brk = clamp(Number(opts.brake) || 0, 0, 1);
    const str = clamp(Number(opts.steer) || 0, -1, 1);
    if (active && thr > 0.5 && prevInput.throttle <= 0.5 && kmh < 7 && now >= accelCooldown) {
      accelCooldown = now + 2.0;
      playSfx('vehAccel', { gain: 0.62, bus: 'veh', rate: 0.95, record: false });
    }
    if (active && brk > 0.4 && prevInput.brake <= 0.2 && kmh > 3 && now >= brakeCooldown) {
      brakeCooldown = now + 1.2;
      playSfx('vehBrake', { gain: 0.66, bus: 'veh', rate: clamp(1.15 - kmh / 60, 0.85, 1.15), record: false });
    }
    if (active && Math.abs(str) > 0.6 && Math.abs(prevInput.steer) <= 0.35 && kmh > 4 && now >= turnCooldown) {
      turnCooldown = now + 2.4;
      playSfx('vehTurn', { gain: 0.4, bus: 'veh', pan: str > 0 ? -0.35 : 0.35, record: false });
    }
    prevInput.throttle = thr; prevInput.brake = brk; prevInput.steer = str;
    applyMixer(now, false);
    updateMusicStep();
  }

  function state() {
    refreshDerived();
    updateMusicStep();
    return {
      ...st,
      layers: { ...st.layers },
      motor: { ...st.motor },
      amb: { rainAmount: st.amb.rainAmount, weights: { ...st.amb.weights } },
      recentSfx: st.recentSfx.slice(-12),
      lastOutcome: st.lastOutcome ? { ...st.lastOutcome } : null,
      contextState: ctx ? ctx.state : 'none',
      contextTime: ctx ? r2(ctx.currentTime) : 0,
      musicAnchor: r2(musicAnchor),
      sampleRate: ctx ? ctx.sampleRate : 0,
      layerSources: Object.keys(musicSources),
      ambSources: AMB_KEYS.filter(k => ambNodes[k] && ambNodes[k].src),
      bufferCount: Object.keys(buffers).length,
      fallbackMusic: !!fallbackMusicTimer
    };
  }

  // 气候特效闪电专用：立即播一声雷（不写入 recentSfx，避免影响音频测试计数）
  function thunderStrike() {
    if (!ctx) return false;
    const name = rnd() < 0.5 ? 'thunder1' : 'thunder2';
    if (!buffers[name]) return false;
    return playSfx(name, { gain: 0.6, pan: (rnd() * 2 - 1) * 0.55, bus: 'amb', record: false });
  }

  return {
    start, resume, update, setRain, setMuted, toggleMute, horn, sting, drone, splash, setMusic, toggleMusic,
    setSection, setPhase, setPaused, setPhotoMode, setActiveEvent, eventCue, outcome, crash: playCrashSfx,
    uiClick, uiConfirm, uiBack, photoShutter, payment, state, thunderStrike
  };
}