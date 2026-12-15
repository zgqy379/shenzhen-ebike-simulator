import * as THREE from 'three';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';
import { ShaderPass } from 'three/addons/postprocessing/ShaderPass.js';
import { OutputPass } from 'three/addons/postprocessing/OutputPass.js';

import { FRAMES, ROAD, ROAD_ORDER, MULTIPLIERS, PENDING, T_START, T_END, ANCHORS,
         paramsAtTime } from './states.js';
import { buildSky } from './sky.js';
import { buildStreet } from './street.js';
import { buildRoad } from './road.js';
import { buildWeather } from './weather.js';

const VIEWS = [
  { id: 'street', label: '街道平视', pos: [-1.6, 1.55, 14], look: [0.4, 4.2, -30] },
  { id: 'cross', label: '路口俯瞰', pos: [6.4, 7.6, 3], look: [0, 1.2, -26] },
  { id: 'neon', label: '霓虹仰视', pos: [2.2, 1.35, -4], look: [13.4, 8.6, -14] },
];

/* ================= 渲染器 ================= */
const canvas = document.getElementById('app');
const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: 'high-performance' });
renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 1.75));
renderer.setSize(innerWidth, innerHeight);
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.2;
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.info.autoReset = false;

const scene = new THREE.Scene();
scene.fog = new THREE.FogExp2(0x070b12, 0.024);

const camera = new THREE.PerspectiveCamera(55, innerWidth / innerHeight, 0.1, 400);
camera.position.set(...VIEWS[0].pos);

/* ================= 场景构件 ================= */
const sky = buildSky(scene);
const street = buildStreet(scene, renderer);
const road = buildRoad(scene, renderer);
const weather = buildWeather(scene, renderer);

const sun = new THREE.DirectionalLight(0xfff2d8, 3);
sun.castShadow = true;
sun.shadow.mapSize.set(1024, 1024);
sun.shadow.camera.left = -26; sun.shadow.camera.right = 26;
sun.shadow.camera.top = 26; sun.shadow.camera.bottom = -26;
sun.shadow.camera.near = 1; sun.shadow.camera.far = 140;
sun.shadow.bias = -0.0012;
scene.add(sun);
scene.add(sun.target);

const hemi = new THREE.HemisphereLight(0x35486a, 0x0b1018, 1.4);
scene.add(hemi);
const ambient = new THREE.AmbientLight(0x1b2331, 1.0);
scene.add(ambient);

/* ================= 后处理 ================= */
const composer = new EffectComposer(renderer);
composer.addPass(new RenderPass(scene, camera));

const bloom = new UnrealBloomPass(new THREE.Vector2(innerWidth, innerHeight), 0.8, 0.5, 0.85);
composer.addPass(bloom);

// 调色 + 暗角 + 颗粒 + 镜头水珠（自写 shader）
const GradeShader = {
  uniforms: {
    tDiffuse: { value: null },
    uTime: { value: 0 },
    uShadowTint: { value: new THREE.Color(0x0d2233) },
    uHighlightTint: { value: new THREE.Color(0x8ef0ff) },
    uSaturation: { value: 1.2 },
    uContrast: { value: 1.14 },
    uVignette: { value: 0.85 },
    uGrain: { value: 0.016 },
    uDroplet: { value: 0 },
  },
  vertexShader: `varying vec2 vUv; void main(){ vUv = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position,1.0); }`,
  fragmentShader: `
    uniform sampler2D tDiffuse; uniform float uTime;
    uniform vec3 uShadowTint, uHighlightTint;
    uniform float uSaturation, uContrast, uVignette, uGrain, uDroplet;
    varying vec2 vUv;
    float hash21(vec2 p){ return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
    void main(){
      vec2 uv = vUv;
      // 镜头水珠：只在暴雨态启用，做局部 UV 折射
      if (uDroplet > 0.001){
        vec2 cell = floor(uv * vec2(5.0, 3.0));
        vec2 f = fract(uv * vec2(5.0, 3.0)) - 0.5;
        float h = hash21(cell);
        vec2 c = (vec2(hash21(cell + 1.7), hash21(cell + 4.3)) - 0.5) * 0.55;
        float d = length(f - c);
        float rad = 0.10 + 0.14 * hash21(cell + 8.1);
        float inside = smoothstep(rad, rad * 0.45, d) * step(0.62, h);
        uv += normalize(f - c + 1e-5) * inside * 0.035 * uDroplet;
      }
      vec4 c = texture2D(tDiffuse, uv);
      // 分离色调：暗部偏冷、亮部偏暖（需求 9.1 青橙调色）
      float l = dot(c.rgb, vec3(0.2126, 0.7152, 0.0722));
      vec3 tint = mix(uShadowTint, uHighlightTint, smoothstep(0.06, 0.55, l));
      c.rgb = mix(c.rgb, c.rgb * tint * 2.0, 0.35);
      // 饱和度 + 对比度
      l = dot(c.rgb, vec3(0.2126, 0.7152, 0.0722));
      c.rgb = mix(vec3(l), c.rgb, uSaturation);
      c.rgb = (c.rgb - 0.5) * uContrast + 0.5;
      // 暗角
      vec2 d = (vUv - 0.5) * vec2(1.0, 0.92);
      float v = smoothstep(0.92, 0.26, length(d) * 1.35);
      c.rgb *= mix(1.0, v, uVignette);
      // 颗粒
      float n = fract(sin(dot(vUv * vec2(1234.5, 5678.9), vec2(12.9898, 78.233)) + uTime) * 43758.5453);
      c.rgb += (n - 0.5) * uGrain;
      gl_FragColor = vec4(max(c.rgb, 0.0), 1.0);
    }`,
};
const grade = new ShaderPass(GradeShader);
composer.addPass(grade);
composer.addPass(new OutputPass());

/* ================= 状态机（时间轴 × 路面态） ================= */
const ui = {
  hour: 17.5,            // 当前游戏时间（小时，浮点，16–21）
  road: 'dry',
  view: 'street',
  mult: { rain: 1, neon: 1, fog: 1, exposure: 1 },
  playing: false,
  speed: 1 / 60,         // 游戏小时 / 真实秒：1x = 1 游戏分钟/真实秒（5 小时 = 5 分钟真实）
};

let cur = paramsAtTime(ui.hour, ui.road);      // 当前生效参数（扁平表）
let time = 0;

const cTmp = new THREE.Color();

/* 把扁平参数应用到场景 */
function applyParams(p) {
  // 天空
  sky.uniforms.uTop.value.set(p.skyTop);
  sky.uniforms.uHorizon.value.set(p.skyHorizon);
  sky.uniforms.uGlow.value.set(p.skyGlow);
  sky.uniforms.uSunColor.value.set(p.skySunColor);
  sky.uniforms.uSunSize.value = p.skySunSize;
  sky.uniforms.uStars.value = p.skyStars;
  sky.uniforms.uCityGlow.value = p.cityGlow;
  sky.uniforms.uSunDir.value.set(p.sunDir[0], p.sunDir[1], p.sunDir[2]).normalize();

  // 太阳 / 月亮
  sun.color.set(p.sunColor);
  sun.intensity = p.sunIntensity;
  sun.position.set(p.sunDir[0] * 60, p.sunDir[1] * 60, p.sunDir[2] * 60);
  sun.castShadow = p.sunShadow > 0.5;
  sun.target.position.set(0, 0, -22);
  sun.target.updateMatrixWorld();

  hemi.color.set(p.hemiSky);
  hemi.groundColor.set(p.hemiGround);
  hemi.intensity = p.hemiIntensity;
  ambient.color.set(p.ambientColor);
  ambient.intensity = p.ambientIntensity;

  scene.fog.color.set(p.fogColor);
  scene.fog.density = p.fogDensity * p.fogBoost * ui.mult.fog;

  renderer.toneMappingExposure = p.exposure * ui.mult.exposure;

  bloom.strength = p.bloomStrength;
  bloom.radius = p.bloomRadius;
  bloom.threshold = p.bloomThreshold;

  grade.uniforms.uShadowTint.value.set(p.gradeShadow);
  grade.uniforms.uHighlightTint.value.set(p.gradeHighlight);
  grade.uniforms.uSaturation.value = p.gradeSat;
  grade.uniforms.uContrast.value = p.gradeContrast;
  grade.uniforms.uVignette.value = p.vignette;
  grade.uniforms.uGrain.value = p.grain;
  grade.uniforms.uDroplet.value = p.dropletAmount;

  // 路灯：夜里点亮，黄昏半亮，傍晚前关闭
  street.lampHeadMat.emissiveIntensity = p.lampEmissive * p.lampIntensity;
  street.coneMat.uniforms.uStrength.value = 0.075 * p.coneStrength;
  street.lampPoolMat.opacity = 0.26 * p.coneStrength;
  street.bandMat.emissiveIntensity = 2.4 * p.lampIntensity;
  street.ebikeLampMat.emissiveIntensity = 3.0 * p.lampIntensity;

  // 窗户自发光
  for (const m of street.facadeMaterials) m.emissiveIntensity = p.windowLit;

  // 霓虹
  const neonI = p.neonIntensity * ui.mult.neon;
  for (const m of street.neonMaterials) m.uniforms.uIntensity.value = neonI;

  // 路面
  road.uniforms.uWetness.value = p.wetness;
  road.uniforms.uPuddleA.value = Math.min(1, p.wetness * 1.6);
  road.uniforms.uPuddleB.value = Math.max(0, (p.wetness - 0.45) * 1.9);
  road.reflector.visible = p.wetness > 0.015;
  road.rippleUniforms.uStrength.value = p.rippleAmount * (0.35 + p.wetness * 0.65);

  // 雨
  const rainAmt = p.rainAmount * ui.mult.rain;
  weather.rainUniforms.uOpacity.value = 0.42 + rainAmt * 0.28;
  weather.rainGeo.instanceCount = Math.floor(rainAmt * 9000);
  weather.splashUniforms.uAmount.value = p.splashAmount * Math.min(1.4, rainAmt);
  weather.splashGeo.instanceCount = Math.floor(p.splashAmount * Math.min(1.4, rainAmt) * 700);
  for (const m of weather.mists) {
    m.material.opacity = 0.05 + p.fogDensity * 3.0 + p.rippleAmount * 0.02;
    m.material.color.set(p.fogColor).lerp(cTmp.set(0xffffff), 0.35);
  }
}

/* ================= 状态切换 ================= */
function clampHour(t) { return Math.max(T_START, Math.min(T_END, t)); }

function setTime(t) {
  ui.hour = clampHour(t);
  cur = paramsAtTime(ui.hour, ui.road);
  applyParams(cur);
  syncUI();
  return ui.hour;
}
function setRoad(id) {
  if (!ROAD[id]) return false;
  ui.road = id;
  cur = paramsAtTime(ui.hour, ui.road);
  applyParams(cur);
  syncUI();
  return true;
}

/* 摄像机视角切换 */
let camFrom = { pos: camera.position.clone(), look: new THREE.Vector3(...VIEWS[0].look) };
let camTo = { pos: camFrom.pos.clone(), look: camFrom.look.clone() };
let camT = 1;
const camLook = new THREE.Vector3(...VIEWS[0].look);
function setView(id) {
  const v = VIEWS.find(x => x.id === id);
  if (!v) return false;
  ui.view = id;
  camFrom = { pos: camera.position.clone(), look: camLook.clone() };
  camTo = { pos: new THREE.Vector3(...v.pos), look: new THREE.Vector3(...v.look) };
  camT = 0;
  syncUI();
  return true;
}

/* ================= 面板 ================= */
const el = (id) => document.getElementById(id);

// 路面态分段
const segRoad = el('seg-road');
segRoad.innerHTML = '';
for (const id of ROAD_ORDER) {
  const b = document.createElement('button');
  b.type = 'button';
  b.textContent = ROAD[id].label;
  b.dataset.id = id;
  b.addEventListener('click', () => setRoad(id));
  segRoad.appendChild(b);
}

// 机位分段
const segView = el('seg-view');
segView.innerHTML = '';
for (const v of VIEWS) {
  const b = document.createElement('button');
  b.type = 'button';
  b.textContent = v.label;
  b.dataset.id = v.id;
  b.addEventListener('click', () => setView(v.id));
  segView.appendChild(b);
}

// 时间滑块
const timeInput = el('in-time');
timeInput.min = T_START; timeInput.max = T_END; timeInput.step = 0.05; timeInput.value = ui.hour;
timeInput.addEventListener('input', () => setTime(parseFloat(timeInput.value)));

// 播放 / 暂停 / 速度
el('btn-play').addEventListener('click', () => { ui.playing = true; syncUI(); });
el('btn-pause').addEventListener('click', () => { ui.playing = false; syncUI(); });
const speedInput = el('in-speed');
speedInput.min = 0.25; speedInput.max = 8; speedInput.step = 0.25; speedInput.value = 1;
speedInput.addEventListener('input', () => {
  ui.speed = (parseFloat(speedInput.value) / 60);
  syncUI();
});

// 锚点快捷跳转
const anchorsBox = el('anchors');
anchorsBox.innerHTML = '';
for (const a of ANCHORS) {
  const b = document.createElement('button');
  b.type = 'button';
  b.className = 'anchor';
  b.textContent = a.toFixed(1).replace('.', ':');
  b.addEventListener('click', () => setTime(a));
  anchorsBox.appendChild(b);
}

// 倍率滑块
for (const [key, def] of Object.entries(MULTIPLIERS)) {
  const wrap = el('slider-' + key);
  wrap.innerHTML = `
    <span class="lab"><span>${def.label}</span><span class="val" id="val-${key}"></span></span>
    <input type="range" id="in-${key}" min="${def.min}" max="${def.max}" step="${def.step}" value="${def.def}">
    <span class="src" id="src-${key}"></span>`;
  el('in-' + key).addEventListener('input', () => {
    ui.mult[key] = parseFloat(el('in-' + key).value);
    syncUI();
    applyParams(cur);
  });
}

const todoList = el('todo-list');
todoList.innerHTML = PENDING.map(t => `<li>${t}</li>`).join('');

function fmtHour(t) {
  const h = Math.floor(t), m = Math.round((t - h) * 60);
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`;
}

function nearestAnchorKey(t) {
  let best = ANCHORS[0], bd = Infinity;
  for (const a of ANCHORS) { const d = Math.abs(a - t); if (d < bd) { bd = d; best = a; } }
  return best.toFixed(1);
}

function syncUI() {
  for (const b of segRoad.children) b.setAttribute('aria-pressed', String(b.dataset.id === ui.road));
  for (const b of segView.children) b.setAttribute('aria-pressed', String(b.dataset.id === ui.view));
  el('road-note').textContent = ROAD[ui.road].desc;
  el('frame-note').textContent = FRAMES[nearestAnchorKey(ui.hour)].desc;

  if (Math.abs(parseFloat(timeInput.value) - ui.hour) > 1e-9) timeInput.value = String(ui.hour);
  el('time-now').textContent = fmtHour(ui.hour);
  el('time-track').textContent = `${fmtHour(T_START)} — ${fmtHour(T_END)}`;
  el('btn-play').setAttribute('aria-pressed', String(ui.playing));
  el('btn-pause').setAttribute('aria-pressed', String(!ui.playing));
  el('val-speed').textContent = `${(ui.speed * 60).toFixed(2)}x`;
  if (Math.abs(parseFloat(speedInput.value) - ui.speed * 60) > 1e-9) speedInput.value = String(ui.speed * 60);

  for (const [key, def] of Object.entries(MULTIPLIERS)) {
    const input = el('in-' + key);
    if (Math.abs(parseFloat(input.value) - ui.mult[key]) > 1e-9) input.value = String(ui.mult[key]);
    el('val-' + key).textContent = `${ui.mult[key].toFixed(2)} ${def.unit}`;
  }
}

/* ================= HUD ================= */
let fpsAcc = 0, fpsCount = 0, lastDrawCalls = 0, lastTris = 0, lastFps = 0;
function updateHud(dt) {
  fpsAcc += dt; fpsCount++;
  if (fpsAcc >= 0.5) {
    lastFps = Math.round(fpsCount / fpsAcc);
    el('fps').textContent = `${lastFps} fps`;
    el('dc').textContent = `${lastDrawCalls}`;
    el('tri').textContent = `${(lastTris / 1000).toFixed(0)}k`;
    el('state').textContent = `${fmtHour(ui.hour)} · ${ROAD[ui.road].label} · ${VIEWS.find(v => v.id === ui.view).label}${ui.playing ? ' · 推进中' : ''}`;
    fpsAcc = 0; fpsCount = 0;
  }
}

/* ================= 自检：帧缓冲非有限值 ================= */
function halfToFloat(h) {
  const s = (h & 0x8000) >> 15, e = (h & 0x7C00) >> 10, f = h & 0x03FF;
  if (e === 0) return (s ? -1 : 1) * Math.pow(2, -14) * (f / 1024);
  if (e === 31) return f ? NaN : (s ? -Infinity : Infinity);
  return (s ? -1 : 1) * Math.pow(2, e - 15) * (1 + f / 1024);
}
let nonFiniteSamples = 0;
function selfCheck() {
  const problems = [];
  const bp = { strength: bloom.strength, radius: bloom.radius, threshold: bloom.threshold };
  if (!Number.isFinite(bp.strength) || bp.strength < 0 || bp.strength > 3) problems.push('bloom.strength 越界');
  if (!Number.isFinite(bp.radius) || bp.radius < 0 || bp.radius > 1) problems.push('bloom.radius 越界');
  if (!Number.isFinite(bp.threshold) || bp.threshold <= 0 || bp.threshold > 1) problems.push('bloom.threshold 越界');
  if (!Number.isFinite(renderer.toneMappingExposure) || renderer.toneMappingExposure <= 0) problems.push('toneMappingExposure 非法');
  const cp = camera.position;
  if (![cp.x, cp.y, cp.z].every(Number.isFinite)) problems.push('相机位置出现 NaN/Inf');
  for (const key of Object.keys(cur)) {
    const v = cur[key];
    if (typeof v === 'number' && !Number.isFinite(v)) problems.push(`参数 ${key} 非有限值`);
    if (Array.isArray(v) && !v.every(Number.isFinite)) problems.push(`参数 ${key} 分量非有限值`);
  }
  let sampled = 0;
  try {
    const buf = new Uint16Array(32 * 32 * 4);
    renderer.readRenderTargetPixels(composer.renderTarget1, 0, 0, 32, 32, buf);
    for (let i = 0; i < buf.length; i++) {
      const v = halfToFloat(buf[i]);
      sampled++;
      if (!Number.isFinite(v)) nonFiniteSamples++;
    }
  } catch (e) {
    problems.push('帧缓冲读回不可用：' + e.message);
  }
  api.check = { problems, bloom: bp, sampled, nonFiniteSamples, ok: problems.length === 0 && nonFiniteSamples === 0 };
  console.info('[time-advance] self-check', api.check);
  return api.check;
}

/* ================= 主循环 ================= */
let last = performance.now();
let checked = false;
function renderFrame(dt) {
  // 时间推进（游戏小时 = 真实秒 × speed）
  if (ui.playing) {
    ui.hour = clampHour(ui.hour + dt * ui.speed);
    cur = paramsAtTime(ui.hour, ui.road);
    applyParams(cur);
    syncUI();
  }
  // 摄像机过渡
  if (camT < 1) {
    camT = Math.min(1, camT + dt / 0.8);
    const u = camT * camT * (3 - 2 * camT);
    camera.position.lerpVectors(camFrom.pos, camTo.pos, u);
    camLook.lerpVectors(camFrom.look, camTo.look, u);
    camera.lookAt(camLook);
  }

  weather.rainUniforms.uTime.value = time;
  weather.rain.position.set(camera.position.x, 0, camera.position.z);
  weather.splashUniforms.uTime.value = time;
  weather.splash.position.set(camera.position.x, 0, camera.position.z);
  road.rippleUniforms.uTime.value = time;
  grade.uniforms.uTime.value = time;
  for (const m of weather.mists) {
    m.position.x = m.userData.baseX + Math.sin(time * 0.12 + m.userData.phase) * 1.2;
    m.lookAt(camera.position.x, m.position.y, camera.position.z);
  }

  renderer.info.reset();
  composer.render();
  lastDrawCalls = renderer.info.render.calls;
  lastTris = renderer.info.render.triangles;
}

function loop(now) {
  requestAnimationFrame(loop);
  const dt = Math.min(0.05, (now - last) / 1000);
  last = now;
  time += dt;
  renderFrame(dt);
  updateHud(dt);
  if (!checked) { checked = true; selfCheck(); api.ready = true; }
}
requestAnimationFrame(loop);

/* ================= 对外 API（无头检查用） ================= */
function effectiveValue(key) {
  switch (key) {
    case 'rain': return (cur.rainAmount * ui.mult.rain).toFixed(2);
    case 'neon': return (cur.neonIntensity * ui.mult.neon).toFixed(2);
    case 'fog': return (cur.fogDensity * cur.fogBoost * ui.mult.fog).toFixed(4);
    case 'exposure': return (cur.exposure * ui.mult.exposure).toFixed(2);
    default: return '—';
  }
}

const api = {
  ready: false,
  check: null,
  errors: [],
  setTime: (t) => setTime(t),
  setRoad: (id) => setRoad(id),
  setView: (id) => setView(id),
  play: () => { ui.playing = true; syncUI(); },
  pause: () => { ui.playing = false; syncUI(); },
  setSpeed: (mult) => { ui.speed = mult / 60; syncUI(); },
  setParam: (k, v) => { ui.mult[k] = v; syncUI(); applyParams(cur); return effectiveValue(k); },
  effective: (k) => effectiveValue(k),
  rendererState: () => ({
    exposure: renderer.toneMappingExposure,
    bloomStrength: bloom.strength,
    bloomThreshold: bloom.threshold,
    fogDensity: scene.fog.density,
    wetness: road.uniforms.uWetness.value,
    rainInstances: weather.rainGeo.instanceCount,
  }),
  hour: () => ui.hour,
  playing: () => ui.playing,
  state: () => ({
    hour: ui.hour, road: ui.road, view: ui.view,
    playing: ui.playing, speedMult: ui.speed * 60,
    mult: { ...ui.mult },
    params: { ...cur },
    fps: lastFps,
    drawCalls: lastDrawCalls, triangles: lastTris,
    nonFiniteSamples,
  }),
};
window.__lab = api;

window.addEventListener('error', e => { api.errors.push(String(e.message)); });
window.addEventListener('unhandledrejection', e => { api.errors.push(String(e.reason)); });
window.addEventListener('resize', () => {
  camera.aspect = innerWidth / innerHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(innerWidth, innerHeight);
  composer.setSize(innerWidth, innerHeight);
  bloom.setSize(innerWidth, innerHeight);
});
window.addEventListener('pagehide', () => {
  try { road.reflector.dispose?.(); composer.dispose?.(); renderer.dispose(); } catch (e) { /* 忽略释放期异常 */ }
});

/* 初始状态 */
camera.lookAt(camLook);
applyParams(cur);
syncUI();

/* 键盘快捷键 */
addEventListener('keydown', e => {
  const k = e.code;
  if (k === 'Space') { ui.playing = !ui.playing; syncUI(); e.preventDefault(); }
  else if (k === 'ArrowLeft') setTime(ui.hour - 0.25);
  else if (k === 'ArrowRight') setTime(ui.hour + 0.25);
  else if (k === 'KeyQ') setRoad('dry');
  else if (k === 'KeyW') setRoad('wet');
  else if (k === 'KeyE') setRoad('storm');
});
