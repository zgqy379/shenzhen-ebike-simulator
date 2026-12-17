import * as THREE from 'three';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';
import { GTAOPass } from 'three/addons/postprocessing/GTAOPass.js';
import { ShaderPass } from 'three/addons/postprocessing/ShaderPass.js';
import { OutputPass } from 'three/addons/postprocessing/OutputPass.js';
import { buildWorld, STREET } from '../../showcase/src/world.js';
import { GRADE_SHADER } from '../../showcase/src/shaders.js';
import { PRESETS } from '../../showcase/src/presets.js';
import { loadGameConfig } from './config.js';
import { createSim, ROUTE, WEATHER_RULES, formatClock } from './sim.js';
import { createInput } from './input.js';
import { createHud } from './hud.js';
import { createAudio } from './audio.js';
import { createTraffic } from './traffic.js';

const params = new URLSearchParams(location.search);
const FIXED_DT = 1 / 60;
const STORE_KEY = 'szdq_web_best_v1';

const canvas = document.getElementById('scene');
const state = {
  ready: false,
  phase: 'menu', // menu | playing | paused | result
  weather: params.get('weather') || 'night-rain',
  presetKey: params.get('weather') || 'night-rain',
  cameraMode: 'chase',
  features: { ao: true },
  fps: 0,
  paused: false,
  testMode: params.get('test') === '1'
};
if (!PRESETS[state.weather]) state.weather = 'night-rain';
if (!WEATHER_RULES[state.weather]) state.weather = 'night-rain';

const hud = createHud({ events: {} });
const audio = createAudio();
const input = createInput({ onAnyGesture: () => { audio.start().catch(() => {}); } });
if (window.matchMedia && (window.matchMedia('(pointer: coarse)').matches || params.get('touch') === '1')) document.body.classList.add('touch');

function fail(msg) {
  console.error('[play]', msg);
  hud.fail(msg);
  window.__play = { ready: false, error: String(msg) };
}

function loadBest() {
  try { return JSON.parse(localStorage.getItem(STORE_KEY) || 'null') || { runs: 0 }; } catch (e) { return { runs: 0 }; }
}
function saveBest(ending, st) {
  try {
    const best = loadBest();
    best.runs = (best.runs || 0) + 1;
    if (ending.id === 'decent' || !best.bestEnding) best.bestEnding = ending.title;
    if (!best.bestTime || st.clockSec < best.bestTimeSec) { best.bestTimeSec = st.clockSec; best.bestTime = formatClock(st.clockSec); }
    localStorage.setItem(STORE_KEY, JSON.stringify(best));
    return best;
  } catch (e) { return null; }
}

async function main() {
  const dprParam = params.get('dpr');
  const dpr = Math.min(dprParam ? parseFloat(dprParam) : Math.min(window.devicePixelRatio || 1, 1.25), 2);

  let renderer;
  try {
    renderer = new THREE.WebGLRenderer({ canvas, antialias: false, powerPreference: 'high-performance', stencil: false, alpha: false, preserveDrawingBuffer: true });
  } catch (e) { fail('WebGL2 初始化失败：' + e.message); return; }
  renderer.setPixelRatio(dpr);
  renderer.setSize(window.innerWidth, window.innerHeight, false);
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.0;
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  renderer.info.autoReset = false;

  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(58, window.innerWidth / window.innerHeight, 0.07, 520);
  camera.position.set(-0.95, 1.62, 8.9);
  camera.lookAt(-2.15, 2.55, -30);

  let glInfo = 'unknown';
  try {
    const gl = renderer.getContext();
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    glInfo = ext ? gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
  } catch (e) { glInfo = 'unavailable'; }

  hud.setLoaderText('读取游戏配置（与团结引擎共用 JSON）…');
  const cfg = await loadGameConfig();
  hud.fire('config', cfg);
  if (cfg.events && Object.keys(cfg.events).length) {
    // hud 持有 cfg 引用用于事件名称映射
    try { hud.cfgRef = cfg; } catch (e) {}
  }

  const aniso = Math.min(8, renderer.capabilities.getMaxAnisotropy());
  hud.setLoaderText('加载 CC0 PBR 贴图 / 搭建 228m 街道…');
  const world = await buildWorld(scene, renderer, { aniso });
  world.hero.rotation.order = 'YXZ';
  world.hero.position.set(ROUTE.startX, 0, ROUTE.startZ);

  hud.setLoaderText('预计算环境光照（PMREM）…');
  const pmrem = new THREE.PMREMGenerator(renderer);
  pmrem.compileEquirectangularShader();
  const envMaps = {};
  for (const key of Object.keys(world.envTextures)) envMaps[key] = pmrem.fromEquirectangular(world.envTextures[key]).texture;

  // 后处理链：RenderPass → GTAO（半分辨率 + 隔帧法线）→ Bloom → Grade → OutputPass
  const composer = new EffectComposer(renderer);
  composer.setPixelRatio(dpr);
  composer.setSize(window.innerWidth, window.innerHeight);
  const renderPass = new RenderPass(scene, camera);
  const gtaoPass = new GTAOPass(scene, camera, window.innerWidth, window.innerHeight);
  gtaoPass.output = GTAOPass.OUTPUT.Default;
  gtaoPass.blendIntensity = 0.85;
  gtaoPass.updateGtaoMaterial({ radius: 1.15, distanceExponent: 1.35, thickness: 1.2, scale: 1.05, samples: 12, distanceFallOff: 1.0 });
  gtaoPass.updatePdMaterial({ lumaPhi: 8, depthPhi: 2, normalPhi: 3, radius: 6, radiusExponent: 1.7, rings: 2, samples: 8 });
  const origGtaoSetSize = gtaoPass.setSize.bind(gtaoPass);
  gtaoPass.setSize = (w, h) => origGtaoSetSize(Math.max(1, Math.round(w * 0.5)), Math.max(1, Math.round(h * 0.5)));
  const baseRenderOverride = gtaoPass.renderOverride.bind(gtaoPass);
  gtaoPass.renderOverride = (r, overrideMaterial, renderTarget, clearColor, clearAlpha) => {
    const hidden = [];
    const hide = (o) => { if (o && o.visible) { o.visible = false; hidden.push(o); } };
    world.aoHidden.forEach(hide);
    scene.traverse(o => {
      if (!o.visible) return;
      if (o.isSprite) hide(o);
      else if (o.isMesh && o.material) {
        const ms = Array.isArray(o.material) ? o.material : [o.material];
        if (ms.some(m => m.transparent && !m.depthWrite)) hide(o);
      }
    });
    const prevAuto = r.shadowMap.autoUpdate;
    r.shadowMap.autoUpdate = false;
    baseRenderOverride(r, overrideMaterial, renderTarget, clearColor, clearAlpha);
    r.shadowMap.autoUpdate = prevAuto;
    hidden.forEach(o => { o.visible = true; });
  };
  const bloomPass = new UnrealBloomPass(new THREE.Vector2(window.innerWidth, window.innerHeight), 0.68, 0.62, 0.8);
  const gradePass = new ShaderPass(GRADE_SHADER);
  const outputPass = new OutputPass();
  composer.addPass(renderPass);
  composer.addPass(gtaoPass);
  composer.addPass(bloomPass);
  composer.addPass(gradePass);
  composer.addPass(outputPass);

  function applyPreset(key) {
    if (!PRESETS[key]) key = 'night-rain';
    const p = PRESETS[key];
    state.presetKey = key;
    world.applyPreset(p);
    scene.environment = envMaps[p.env] || null;
    bloomPass.strength = p.bloom.strength;
    bloomPass.radius = p.bloom.radius;
    bloomPass.threshold = p.bloom.threshold;
    const gu = gradePass.uniforms;
    if (!gu.uShadowTint.value) gu.uShadowTint.value = new THREE.Color();
    if (!gu.uHighlightTint.value) gu.uHighlightTint.value = new THREE.Color();
    gu.uSaturation.value = p.grade.saturation;
    gu.uContrast.value = p.grade.contrast;
    gu.uVignette.value = p.grade.vignette;
    gu.uGrain.value = p.grade.grain;
    gu.uChroma.value = p.grade.chroma;
    gu.uShadowTint.value.set(p.grade.shadowTint);
    gu.uHighlightTint.value.set(p.grade.highlightTint);
    gtaoPass.enabled = state.features.ao;
    gtaoPass.blendIntensity = p.ao ?? 0.85;
    audio.setRain(p.rain);
    hud.setWeatherUI(key === state.weather ? state.weather : key);
  }

  // 模拟与车流
  const seed = Number(params.get('seed') || 20261217);
  const sim = createSim(cfg, { seed, weather: state.weather });
  const traffic = createTraffic(scene, { seed: seed ^ 0x9e3779b9, count: 7 });

  // 自适应画质：默认开 GTAO；低端可通过 ?ao=0 或暂停菜单关闭
  if (params.get('ao') === '0') state.features.ao = false;

  // ---------- 相机 ----------
  const cam = { pos: new THREE.Vector3(-4.6, 1.9, 3.4), look: new THREE.Vector3(-7.1, 1.0, -12), fov: 52, shake: 0 };
  const _v = new THREE.Vector3(), _look = new THREE.Vector3();
  const CAM_LABELS = { chase: '追尾', first: '第一人称', far: '远景追尾' };
  let menuT = 0;

  function resetCamera() {
    const st = sim.state;
    const h = st.heading;
    cam.pos.set(st.x + Math.sin(h) * 4.4 + Math.cos(h) * 0.55, 2.05, st.z + Math.cos(h) * 4.4 - Math.sin(h) * 0.55);
    cam.look.set(st.x - Math.sin(h) * 6, 1.15, st.z - Math.cos(h) * 6);
    cam.fov = 58; cam.shake = 0;
  }

  function updateCamera(dt) {
    const st = sim.state;
    const h = st.heading;
    const fx = -Math.sin(h), fz = -Math.cos(h);
    const rx = Math.cos(h), rz = -Math.sin(h);
    if (state.phase === 'menu' || state.phase === 'result') {
      menuT += dt;
      const drift = Math.sin(menuT * 0.14) * 0.45;
      cam.pos.lerp(_v.set(-1.25 + drift, 1.72, 8.9), 1 - Math.exp(-dt * 2.5));
      cam.look.lerp(_look.set(-2.35 + drift * 0.5, 2.35, -30), 1 - Math.exp(-dt * 2.5));
      camera.position.copy(cam.pos);
      camera.lookAt(cam.look);
      camera.fov = THREE.MathUtils.damp(camera.fov, 54, 3, dt);
      camera.updateProjectionMatrix();
      return;
    }
    const norm = Math.max(0, Math.min(1, st.speed / (cfg.maxSpeedKmh / 3.6)));
    const mode = state.cameraMode;
    if (mode === 'first') {
      const bob = Math.sin(sim.state.wheelAngle * 0.09) * 0.008 * norm;
      _v.set(st.x + fx * 0.08 + rx * 0.02, 1.36 + bob, st.z + fz * 0.08 + rz * 0.02);
      cam.pos.lerp(_v, 1 - Math.exp(-dt * 16));
      _look.set(st.x + fx * 12, 1.22 + bob, st.z + fz * 12);
      cam.look.lerp(_look, 1 - Math.exp(-dt * 12));
    } else if (input.state.lookBack) {
      _v.set(st.x + fx * 4.5 + rx * 0.4, 1.95, st.z + fz * 4.5 + rz * 0.4);
      cam.pos.lerp(_v, 1 - Math.exp(-dt * 5));
      _look.set(st.x - fx * 4 + rx * 0.2, 1.1, st.z - fz * 4 + rz * 0.2);
      cam.look.lerp(_look, 1 - Math.exp(-dt * 6));
    } else {
      const dist = mode === 'far' ? 6.1 : 4.4;
      const height = mode === 'far' ? 2.75 : 2.05;
      const side = mode === 'far' ? 0.3 : 0.55;
      const bob = Math.sin(sim.state.wheelAngle * 0.07) * 0.012 * norm;
      _v.set(st.x - fx * dist + rx * side, height + bob, st.z - fz * dist + rz * side);
      cam.pos.lerp(_v, 1 - Math.exp(-dt * 5.2));
      _look.set(st.x + fx * 6 + rx * 0.15, 1.15 + bob * 0.5, st.z + fz * 6 + rz * 0.15);
      cam.look.lerp(_look, 1 - Math.exp(-dt * 7));
    }
    if (cam.shake > 0) {
      cam.shake = Math.max(0, cam.shake - dt * 1.8);
      const a = cam.shake * 0.08;
      cam.pos.x += Math.sin(performance.now() * 0.07) * a;
      cam.pos.y += Math.cos(performance.now() * 0.09) * a;
    }
    camera.position.copy(cam.pos);
    camera.lookAt(cam.look);
    const baseFov = mode === 'first' ? 66 : mode === 'far' ? 56 : 58;
    const targetFov = baseFov + norm * (mode === 'first' ? 8 : 9) - (input.state.brake > 0 ? 1.5 : 0);
    cam.fov = THREE.MathUtils.damp(cam.fov, targetFov, 4, dt);
    camera.fov = cam.fov;
    camera.updateProjectionMatrix();
  }

  // ---------- 事件与音频反馈 ----------
  let toastCooldown = 0;
  function handleResultFeedback(res, eventId) {
    if (!res) return;
    if (res.text) hud.toast(res.text, res.kind || 'info', 3200);
    audio.sting(res.kind || 'info');
    if (res.visual === 'rain') hud.flash('rain');
    else if (res.visual === 'splash') { hud.flash('splash'); audio.splash(); }
    else if (res.visual === 'crash') { hud.flash('crash'); cam.shake = 1.0; }
    else if (res.visual === 'golden') hud.flash('golden');
    else if (res.visual === 'drone' || res.visual === 'police') audio.drone();
  }

  sim.on('event', (ev) => {
    if (ev.kind === 'auto') {
      handleResultFeedback(ev.result, ev.id);
    }
  });
  sim.on('eventResolved', (ev) => {
    handleResultFeedback(ev.result, ev.id);
  });
  sim.on('toast', (t) => hud.toast(t.text, t.kind || 'info', 3000));
  sim.on('weather', (w) => {
    state.weather = w;
    applyPreset(w);
    hud.setWeatherUI(w);
  });
  sim.on('crash', () => { audio.sting('bad'); cam.shake = 1.1; hud.flash('crash'); });

  let best = null;
  sim.on('finish', (ending) => {
    state.phase = 'result';
    best = saveBest(ending, sim.state);
    audio.update(0, 0);
    setTimeout(() => {
      if (state.phase === 'result') hud.showResult(ending, sim.state, best);
    }, 420);
    setTimeout(() => { if (state.phase === 'result') hud.showResult(ending, sim.state, best); }, 1600);
  });

  // ---------- HUD 事件绑定 ----------
  hud.on('weather', (w) => { if (WEATHER_RULES[w]) { state.weather = w; applyPreset(w); sim.setWeather(w); } });
  hud.on('start', () => startRun());
  hud.on('pause', () => togglePause());
  hud.on('resume', () => togglePause(false));
  hud.on('restart', () => startRun(true));
  hud.on('menu', () => { state.phase = 'menu'; hud.showStart(); });
  hud.on('mute', () => { const m = audio.toggleMute(); hud.setMuteUI(m); });
  hud.on('quality', () => {
    state.features.ao = !state.features.ao;
    gtaoPass.enabled = state.features.ao;
    hud.setQualityUI(state.features.ao);
  });
  hud.on('camera', () => cycleCamera());
  hud.on('choose', (i) => {
    if (sim.activeEvent) sim.choose(i);
  });

  let forceReflFrames = 0;
  function bumpReflection(frames = 50) { forceReflFrames = Math.max(forceReflFrames, frames); }

  function cycleCamera() {
    const order = ['chase', 'first', 'far'];
    state.cameraMode = order[(order.indexOf(state.cameraMode) + 1) % order.length];
    hud.setCamUI(CAM_LABELS[state.cameraMode]);
    bumpReflection(50);
  }

  function togglePause(force) {
    if (state.phase !== 'playing' && state.phase !== 'paused') return;
    const wantPause = force === undefined ? state.phase === 'playing' : !!force;
    if (wantPause) { state.phase = 'paused'; state.paused = true; hud.showPause(true); }
    else { state.phase = 'playing'; state.paused = false; hud.showPause(false); lastT = performance.now(); }
  }

  function startRun(restart = false) {
    audio.start().catch(() => {});
    if (state.phase === 'paused') hud.showPause(false);
    sim.reset({ weather: state.weather });
    applyPreset(state.weather);
    sim.start();
    state.phase = 'playing'; state.paused = false;
    hud.hideEvent();
    hud.showPlaying();
    hud.setWeatherUI(state.weather);
    resetCamera();
    bumpReflection(70);
    lastT = performance.now();
    window.__play && (window.__play.ready = true);
  }

  // ---------- 输入边沿 ----------
  function handleEdges() {
    if (input.consume('camera')) cycleCamera();
    if (input.consume('pause')) {
      if (state.phase === 'playing' || state.phase === 'paused') togglePause();
    }
    if (input.consume('mute')) { const m = audio.toggleMute(); hud.setMuteUI(m); }
    if (input.consume('horn')) { audio.horn(); cam.shake = Math.min(cam.shake + 0.12, 0.4); }
    if (input.consume('photo')) document.body.classList.toggle('touch');
    const choice = input.consume('choice');
    if (choice && sim.activeEvent) sim.choose(choice - 1);
  }

  // ---------- 固定步长循环 ----------
  let lastT = performance.now();
  let acc = 0, worldTime = 0, frameNo = 0;
  let fpsAcc = 0, fpsCount = 0, statAcc = 0;
  const frames = { calls: 0, tris: 0, fps: 0 };

  function stepSim(dt) {
    acc += dt;
    let steps = 0;
    while (acc >= FIXED_DT && steps < 6) {
      acc -= FIXED_DT; steps++;
      if (state.phase === 'playing') {
        const inp = input.state;
        sim.step(FIXED_DT, { throttle: inp.throttle, brake: inp.brake, steer: inp.steer });
      }
    }
    if (steps === 6) acc = 0;
  }

  function checkCollisions() {
    const st = sim.state;
    if (st.phase !== 'riding') return;
    // 轻碰 AI 电动车
    for (const a of traffic.items) {
      if (Math.abs(a.x - st.x) < 0.55 && Math.abs(a.z - st.z) < 1.05) {
        if (sim.crash('bike')) return;
      }
    }
    // 来车（world.car 在 world.update 中更新位置）
    if (world.car && Math.abs(world.car.position.x - st.x) < 1.05 && Math.abs(world.car.position.z - st.z) < 2.3) {
      sim.crash('car');
    }
  }

  function syncHero() {
    const st = sim.state;
    world.hero.position.set(st.x, 0, st.z);
    world.hero.rotation.set(0, st.heading, st.lean);
    world.hero.userData.wheels[0].rotation.x = st.wheelAngle;
    world.hero.userData.wheels[1].rotation.x = st.wheelAngle;
  }

  function renderFrame(dt) {
    // 菜单/结算时场景时间继续缓慢流动（雨、霓虹、车流），但不推进游戏状态
    const simRunning = state.phase === 'playing' && !state.paused;
    const vdt = state.phase === 'paused' ? 0 : dt;
    worldTime += vdt;
    gtaoPass._renderGBuffer = state.paused || (frameNo++ % 2 === 0);
    syncHero();
    updateCamera(vdt || 0.016);
    const forceRefl = forceReflFrames > 0;
    if (forceRefl) forceReflFrames--;
    const viewState = { paused: state.phase === 'paused' || forceRefl, playMode: true };
    world.update(vdt, worldTime, camera, viewState);
    if (state.phase !== 'paused') traffic.update(vdt, sim.state);
    if (simRunning) checkCollisions();

    // HUD / 事件显示
    const st = sim.state;
    if (state.phase === 'playing' || state.phase === 'paused') {
      hud.update(st, sim.currentWeatherRule());
      if (sim.activeEvent) {
        hud.renderActiveEvent(sim.activeEvent);
      } else if (sim.banner) {
        hud.renderBannerEvent(sim.banner);
      } else {
        hud.hideEvent();
      }
    }
    gradePass.uniforms.uTime.value = worldTime;
    renderer.info.reset();
    composer.render(dt || 0.016);
    frames.calls = renderer.info.render.calls;
    frames.tris = renderer.info.render.triangles;
  }

  function loop(now) {
    const rawDt = Math.min(Math.max((now - lastT) / 1000, 0), 0.1);
    lastT = now;
    const dt = Math.min(rawDt, 0.05);
    handleEdges();
    const inp = input.sample();
    if (state.phase === 'playing') stepSim(dt);
    else acc = 0;
    renderFrame(now === undefined ? dt : dt);

    // 音频更新（播放中才随速度变化）
    if (state.phase === 'playing') {
      const load = inp.throttle > 0.05 ? 1 : inp.brake > 0.05 ? 0 : 0.35;
      audio.update(sim.state.speed * 3.6, load);
    }
    if (rawDt > 0) { fpsAcc += 1 / Math.max(rawDt, 0.0001); fpsCount++; }
    statAcc += rawDt;
    if (statAcc > 0.5) {
      statAcc = 0;
      frames.fps = state.fps = fpsCount ? fpsAcc / fpsCount : 0;
      fpsAcc = 0; fpsCount = 0;
    }
    window.__play && window.__play.ready && (window.__play._tick = (window.__play._tick || 0) + 1);
    requestAnimationFrame(loop);
  }

  // 初始化
  applyPreset(state.weather);
  sim.setWeather(state.weather);
  hud.setWeatherUI(state.weather);
  hud.setMuteUI(false);
  hud.setQualityUI(state.features.ao);
  hud.setCamUI(CAM_LABELS[state.cameraMode]);
  if (state.testMode) {
    // 自动化测试：跳过开始界面，直接可操作（仍可调用 API）
    hud.hideLoader();
    hud.showPlaying();
    sim.start();
    state.phase = 'playing';
    resetCamera();
  } else {
    renderFrame(0.016);
    hud.hideLoader();
    hud.showStart();
  }
  lastT = performance.now();
  requestAnimationFrame(loop);

  // ---------- 自动化 / 调试 API ----------
  window.__play = {
    ready: true,
    version: '0.1.0',
    start: () => startRun(),
    restart: () => startRun(true),
    pause: () => togglePause(true),
    resume: () => togglePause(false),
    setWeather(w) { if (WEATHER_RULES[w]) { state.weather = w; applyPreset(w); sim.setWeather(w); } },
    setCamera(mode) { if (CAM_LABELS[mode]) { state.cameraMode = mode; hud.setCamUI(CAM_LABELS[mode]); } },
    setInput(obj) { input.setVirtual(obj); },
    key(name, on) { input.key(name, on); },
    triggerEvent(id) { return sim.triggerEvent(id); },
    setAutoEvents(v) { sim.setAutoEvents(v); },
    choose(i) { return sim.activeEvent ? sim.choose(i) : null; },
    teleport(z, x) { sim.state.z = Number(z); if (x !== undefined) sim.state.x = Number(x); bumpReflection(40); },
    setHeading(h) { sim.state.heading = Number(h); bumpReflection(30); },
    crash(reason) { return sim.crash(reason); },
    finish() { sim.state.z = ROUTE.endZ - 0.05; sim.finish(); },
    getState() { return JSON.parse(JSON.stringify(sim.state)); },
    getEvent() {
      if (sim.activeEvent) return { kind: 'choice', id: sim.activeEvent.id, timer: sim.activeEvent.timer, choices: sim.activeEvent.choices.map(c => ({ id: c.id, label: c.label, consequence: c.consequence })) };
      if (sim.banner) return { kind: 'auto', id: sim.banner.id, title: sim.banner.title, timer: sim.banner.timer };
      return null;
    },
    getConfig() { return { values: { maxSpeedKmh: cfg.maxSpeedKmh, accelTime0to20s: cfg.accelTime0to20s, brakeDistance20DryM: cfg.brakeDistance20DryM, minTurnRadiusM: cfg.minTurnRadiusM, maxLeanDeg: cfg.maxLeanDeg, batteryStartPercent: cfg.batteryStartPercent, clockStart: cfg.clockStart }, sources: cfg.diag.sources, errors: cfg.diag.errors, events: Object.keys(cfg.events), outcomes: cfg.eventOutcomes }; },
    getHud() {
      return {
        speed: document.getElementById('speed').textContent,
        battery: document.getElementById('battery-val').textContent,
        status: document.getElementById('status-val').textContent,
        wallet: document.getElementById('wallet').textContent,
        clock: document.getElementById('clock').textContent,
        routePos: document.getElementById('route-pos').textContent,
        eventVisible: !document.getElementById('event-banner').classList.contains('hidden'),
        eventTitle: document.getElementById('event-title').textContent,
        resultVisible: !document.getElementById('result-screen').classList.contains('hidden'),
        resultEnding: document.getElementById('result-ending').textContent,
        pauseVisible: !document.getElementById('pause-screen').classList.contains('hidden'),
        startVisible: !document.getElementById('start-screen').classList.contains('hidden')
      };
    },
    stats() { return { fps: frames.fps, calls: frames.calls, tris: frames.tris, worldTime, renderer: glInfo, weather: state.weather, camera: state.cameraMode, phase: state.phase, ao: state.features.ao }; },
    audioState() { return audio.state(); },
    worldInfo() { return { street: STREET, route: ROUTE, carZ: world.car ? world.car.position.z : null, traffic: traffic.items.map(a => ({ x: a.x, z: a.z })) }; }
  };
}

main().catch(err => fail(err && err.stack ? err.stack : err));