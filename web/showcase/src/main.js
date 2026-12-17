import * as THREE from 'three';
import { EffectComposer } from '../vendor/jsm/postprocessing/EffectComposer.js';
import { RenderPass } from '../vendor/jsm/postprocessing/RenderPass.js';
import { UnrealBloomPass } from '../vendor/jsm/postprocessing/UnrealBloomPass.js';
import { GTAOPass } from '../vendor/jsm/postprocessing/GTAOPass.js';
import { ShaderPass } from '../vendor/jsm/postprocessing/ShaderPass.js';
import { OutputPass } from '../vendor/jsm/postprocessing/OutputPass.js';
import { buildWorld, STREET } from './world.js';
import { GRADE_SHADER } from './shaders.js';

// ---------------------------------------------------------------------------
// 三套天气 / 时段预设
// ---------------------------------------------------------------------------
import { PRESETS } from './presets.js';

const CAMERA_MODES = {
  hero: { label: '街景主视觉', pos: [-0.95, 1.62, 8.9], look: [-2.15, 2.55, -30], fov: 56 },
  low: { label: '贴地积水', pos: [-4.9, 0.36, 2.4], look: [-3.4, 0.9, -30], fov: 58 },
  neon: { label: '霓虹仰视', pos: [-4.2, 1.35, -13.5], look: [-11.4, 6.9, -27], fov: 62 },
  ride: { label: '电鸡道推进', dynamic: true, fov: 62 },
  scooter: { label: '主角近景', pos: [-4.55, 1.18, 0.85], look: [-7.12, 0.82, -5.4], fov: 40 },
  'scooter-front': { label: '主角前侧', pos: [-9.25, 1.16, -8.55], look: [-7.1, 0.96, -5.25], fov: 38 },
  car: { label: '来车近景', pos: [-0.85, 1.3, -17.6], look: [-4.0, 0.6, -25.4], fov: 37 }
};

// ---------------------------------------------------------------------------
// 启动
// ---------------------------------------------------------------------------
const canvas = document.getElementById('scene');
const loaderEl = document.getElementById('loader');
const loaderText = document.getElementById('loader-text');
const statsEl = document.getElementById('stats');
const uiEl = document.getElementById('ui');

const state = {
  preset: 'night-rain',
  camera: 'hero',
  time: 0,
  paused: false,
  ready: false,
  features: { rain: true, bloom: true, grade: true, shadows: true, ao: true },
  fps: 0
};

function fail(msg) {
  console.error('[showcase]', msg);
  if (loaderText) loaderText.textContent = msg;
  if (loaderEl) loaderEl.classList.add('error');
  window.__showcase = { ready: false, error: String(msg) };
}

async function main() {
  const params = new URLSearchParams(location.search);
  const dpr = Math.min(params.get('dpr') ? parseFloat(params.get('dpr')) : Math.min(window.devicePixelRatio || 1, 1.25), 2);
  if (!canvas) throw new Error('canvas #scene missing');

  let renderer;
  try {
    renderer = new THREE.WebGLRenderer({ canvas, antialias: false, powerPreference: 'high-performance', stencil: false, alpha: false, preserveDrawingBuffer: true });
  } catch (e) {
    fail('WebGL2 初始化失败：' + e.message);
    return;
  }
  renderer.setPixelRatio(dpr);
  renderer.setSize(window.innerWidth, window.innerHeight, false);
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.0;
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  renderer.info.autoReset = false;

  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(56, window.innerWidth / window.innerHeight, 0.07, 520);
  camera.position.set(...CAMERA_MODES.hero.pos);
  camera.lookAt(...CAMERA_MODES.hero.look);
  let glInfo = 'unknown';
  try {
    const gl = renderer.getContext();
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    glInfo = ext ? gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
  } catch (e) { glInfo = 'unavailable'; }

  const aniso = Math.min(8, renderer.capabilities.getMaxAnisotropy());
  if (loaderText) loaderText.textContent = '加载 CC0 PBR 贴图 / 搭建 228m 街道…';
  const world = await buildWorld(scene, renderer, { aniso });

  if (loaderText) loaderText.textContent = '预计算环境光照（PMREM）…';
  const pmrem = new THREE.PMREMGenerator(renderer);
  pmrem.compileEquirectangularShader();
  const envMaps = {};
  for (const key of Object.keys(world.envTextures)) {
    const rt = pmrem.fromEquirectangular(world.envTextures[key]);
    envMaps[key] = rt.texture;
  }

  // 后处理链（默认 HalfFloat 渲染目标 + MSAA 由材质/分辨率控制）
  const composer = new EffectComposer(renderer);
  composer.setPixelRatio(dpr);
  composer.setSize(window.innerWidth, window.innerHeight);
  const renderPass = new RenderPass(scene, camera);
  const gtaoPass = new GTAOPass(scene, camera, window.innerWidth, window.innerHeight);
  gtaoPass.output = GTAOPass.OUTPUT.Default;
  gtaoPass.blendIntensity = 0.85;
  gtaoPass.updateGtaoMaterial({ radius: 1.15, distanceExponent: 1.35, thickness: 1.2, scale: 1.05, samples: 12, distanceFallOff: 1.0 });
  gtaoPass.updatePdMaterial({ lumaPhi: 8, depthPhi: 2, normalPhi: 3, radius: 6, radiusExponent: 1.7, rings: 2, samples: 8 });
  // AO 缓冲按半分辨率渲染（法线/深度/AO/去噪全部减半，像素开销约 1/4，边缘仍由合成阶段全分辨率返回）
  const origGtaoSetSize = gtaoPass.setSize.bind(gtaoPass);
  gtaoPass.setSize = (w, h) => origGtaoSetSize(Math.max(1, Math.round(w * 0.5)), Math.max(1, Math.round(h * 0.5)));
  // AO 法线/深度预渲染：隐藏天空、雨丝、光晕、光束与线缆，且不重跑阴影贴图
  const baseRenderOverride = gtaoPass.renderOverride.bind(gtaoPass);
  gtaoPass.renderOverride = (renderer, overrideMaterial, renderTarget, clearColor, clearAlpha) => {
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
    const prevAuto = renderer.shadowMap.autoUpdate;
    renderer.shadowMap.autoUpdate = false;
    baseRenderOverride(renderer, overrideMaterial, renderTarget, clearColor, clearAlpha);
    renderer.shadowMap.autoUpdate = prevAuto;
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

  // 预设应用
  function applyPreset(key, skipRender = false) {
    if (!PRESETS[key]) key = 'night-rain';
    const p = PRESETS[key];
    state.preset = key;
    world.applyPreset(p);
    scene.environment = envMaps[p.env] || null;
    // 后处理参数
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
    // 特性开关同步
    if (!state.features.rain) {
      world.rain.mesh.visible = false; world.ripples.mesh.visible = false;
      world.road.U.uRain.value = 0;
    }
    if (!state.features.shadows) world.sun.castShadow = false;
    bloomPass.enabled = state.features.bloom;
    gradePass.enabled = state.features.grade;
    gtaoPass.enabled = state.features.ao;
    gtaoPass.blendIntensity = p.ao ?? 0.85;
    document.querySelectorAll('[data-preset]').forEach(b => b.classList.toggle('active', b.dataset.preset === key));
    if (!skipRender) renderFrame(0);
  }

  function updateCamera(mode, t) {
    if (!CAMERA_MODES[mode]) mode = 'hero';
    state.camera = mode;
    const c = CAMERA_MODES[mode];
    if (c.dynamic) {
      const span = 172;
      const zc = 8.5 - ((t * 5.2) % span);
      const bob = Math.sin(t * 5.2 * 1.6) * 0.022;
      camera.fov = c.fov;
      camera.position.set(-6.05 + Math.sin(t * 0.7) * 0.05, 1.58 + bob, zc);
      camera.lookAt(-6.45, 1.28 + bob * 0.4, zc - 22);
    } else {
      camera.fov = c.fov;
      camera.position.set(...c.pos);
      camera.lookAt(...c.look);
    }
    camera.updateProjectionMatrix();
    document.querySelectorAll('[data-camera]').forEach(b => b.classList.toggle('active', b.dataset.camera === mode));
  }

  let lastT = performance.now();
  let fpsAcc = 0, fpsCount = 0, statAcc = 0;
  const frames = { calls: 0, tris: 0 };

  let frameNo = 0;
  function renderFrame(dt) {
    if (!state.paused) {
      state.time += dt;
    }
    // 运行态法线/深度缓冲隔帧重渲染（30Hz AO 法线），暂停/截图时每帧全量
    gtaoPass._renderGBuffer = state.paused || (frameNo++ % 2 === 0);
    const t = state.time;
    updateCamera(state.camera, t);
    world.update(dt, t, camera, state);
    gradePass.uniforms.uTime.value = t;
    renderer.info.reset();
    composer.render(dt);
    frames.calls = renderer.info.render.calls;
    frames.tris = renderer.info.render.triangles;
  }

  function loop(now) {
    const rawDt = (now - lastT) / 1000;
    lastT = now;
    const dt = Math.min(Math.max(rawDt, 0), 0.05);
    renderFrame(dt);
    if (rawDt > 0) { fpsAcc += 1 / rawDt; fpsCount++; }
    statAcc += rawDt;
    if (statAcc > 0.4) {
      statAcc = 0;
      state.fps = fpsCount ? fpsAcc / fpsCount : 0;
      fpsAcc = 0; fpsCount = 0;
      if (statsEl) {
        const p = PRESETS[state.preset];
        statsEl.innerHTML = `${p.label} · ${state.camera} · ${state.time.toFixed(1)}s<br><span>${state.fps.toFixed(0)} fps · ${frames.calls} draws · ${(frames.tris / 1000).toFixed(0)}k tris</span>`;
      }
    }
    requestAnimationFrame(loop);
  }

  // 初始化场景
  const initPreset = params.get('preset') || 'night-rain';
  const initCam = params.get('cam') || 'hero';
  state.paused = params.get('paused') === '1';
  if (params.get('t')) state.time = parseFloat(params.get('t')) || 0;
  applyPreset(initPreset, true);
  updateCamera(initCam, state.time);
  renderFrame(0);
  lastT = performance.now();
  requestAnimationFrame(loop);

  if (loaderEl) {
    loaderEl.classList.add('hidden');
    setTimeout(() => { loaderEl.style.display = 'none'; }, 900);
  }
  state.ready = true;

  // 交互
  document.querySelectorAll('[data-preset]').forEach(b => b.addEventListener('click', () => { applyPreset(b.dataset.preset); }));
  document.querySelectorAll('[data-camera]').forEach(b => b.addEventListener('click', () => {
    updateCamera(b.dataset.camera, state.time);
    renderFrame(0);
  }));
  const pauseBtn = document.getElementById('btn-pause');
  if (pauseBtn) pauseBtn.addEventListener('click', () => { state.paused = !state.paused; pauseBtn.textContent = state.paused ? '继续' : '暂停'; });
  window.addEventListener('keydown', (e) => {
    if (e.target && /input|textarea/i.test(e.target.tagName)) return;
    const k = e.key.toLowerCase();
    const pk = { '1': 'night-rain', '2': 'dusk-wet', '3': 'day-clear' }[k];
    if (pk) applyPreset(pk);
    const ck = { q: 'hero', w: 'low', e: 'neon', r: 'ride' }[k];
    if (ck) { updateCamera(ck, state.time); renderFrame(0); }
    if (k === ' ') { e.preventDefault(); state.paused = !state.paused; if (pauseBtn) pauseBtn.textContent = state.paused ? '继续' : '暂停'; }
    if (k === 'h') uiEl && uiEl.classList.toggle('hidden');
  });
  window.addEventListener('resize', () => {
    const w = window.innerWidth, h = window.innerHeight;
    camera.aspect = w / h; camera.updateProjectionMatrix();
    renderer.setSize(w, h, false);
    composer.setSize(w, h);
    bloomPass.resolution.set(w, h);
    renderFrame(0);
  });

  // 自动化取证 API
  let featureApi = {};
  for (const key of Object.keys(state.features)) {
    featureApi[key] = (on) => {
      state.features[key] = !!on;
      if (key === 'rain') {
        world.rain.mesh.visible = !!on; world.ripples.mesh.visible = !!on;
        world.road.U.uRain.value = on ? PRESETS[state.preset].rain : 0;
      } else if (key === 'bloom') bloomPass.enabled = !!on;
      else if (key === 'grade') gradePass.enabled = !!on;
      else if (key === 'ao') gtaoPass.enabled = !!on;
      else if (key === 'shadows') world.sun.castShadow = !!on && PRESETS[state.preset].sun.shadow;
      renderFrame(0);
      return state.features[key];
    };
  }
  window.__showcase = {
    ready: false,
    setPreset(key) { applyPreset(key); return state.preset; },
    setCamera(mode) { updateCamera(mode, state.time); renderFrame(0); return state.camera; },
    seek(sec) { state.time = Math.max(0, Number(sec) || 0); state.paused = true; renderFrame(0); return state.time; },
    setPaused(b) { state.paused = !!b; return state.paused; },
    setTime(t) { state.time = Number(t) || 0; renderFrame(0); return state.time; },
    setFeature(name, on) { return featureApi[name] ? featureApi[name](on) : undefined; },
    state() {
      return {
        ready: state.ready, preset: state.preset, camera: state.camera, time: state.time, paused: state.paused,
        fps: state.fps, calls: frames.calls, tris: frames.tris, features: { ...state.features },
        drawSize: renderer.getDrawingBufferSize(new THREE.Vector2()).toArray(),
        worldStats: world.stats, street: STREET, gpu: glInfo
      };
    },
    presets: Object.keys(PRESETS),
    cameras: Object.keys(CAMERA_MODES)
  };
  window.__showcase.ready = true;
  // 再渲染一帧确保首帧已上屏
  renderFrame(0);
}

main().catch(err => fail(err && err.stack ? err.stack : err));
