import * as THREE from 'three';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';
import { GTAOPass } from 'three/addons/postprocessing/GTAOPass.js';
import { ShaderPass } from 'three/addons/postprocessing/ShaderPass.js';
import { OutputPass } from 'three/addons/postprocessing/OutputPass.js';
import { buildWorld, STREET } from '../../showcase/src/world.js';
import { GRADE_SHADER } from '../../showcase/src/shaders.js';
import { PRESETS, blendPresets } from '../../showcase/src/presets.js';
import { loadGameConfig, WEATHER_LABELS } from './config.js';
import { createSim, ROUTE, WEATHER_RULES, SHOP_SPOTS, LONG_SHOPS, activeShops, longDistrictAt, formatClock, sectionAt, SECTIONS, LONG_LEGS, LONG_LAPS, LONG_TOTAL_LENGTH, LONG_LEG_LENGTH, LONG_EXT_M, LONG_EXT_Z_END, LONG_START_Z, LONG_END_Z, LONG_ROUTE_SEGMENTS, LONG_DISTRICTS, routeSegmentForLeg, LONG_CLOCK_SCALE, LONG_HOME_DEADLINE, LONG_LEG_BATTERY_BONUS, LONG_LEG_STATUS_BONUS,  BATTERY_SWAP_COST_YUAN } from './sim.js';
import { initVoice, voiceReady, voiceInfo, voiceClips, shopVoice, playDialogue, stopDialogue, setVoiceLang, getVoiceLang, cycleVoiceLang, getVoiceState, getVoiceSettings, setVoiceVolume, setSubtitles } from './voice.js';
import { buildLongWorld } from './long_world.js';
import { createRouteMap } from './route_map.js';
import { createInput } from './input.js';
import { createHud } from './hud.js';
import { createAudio } from './audio.js';
import { createTraffic } from './traffic.js';
import { createPedestrians } from './pedestrians.js';
import { loadRider } from './characters.js';
import { buildSections, loadGLTFModel, SF3D_AVAILABLE } from '../../showcase/src/sections.js';
import { SEASONS, TIMES, CONDITIONS, composeClimate, legacyPreset, legacyMeta, selectionFromLegacy, canonicalClockForLegacy, timeOfDayAt, climateContext } from './climate.js';
import { createClimateFx } from './climate_fx.js';
import { createStreetDressing } from './street_dressing.js';
import { createHeroFx } from './hero_fx.js';
import { createEventStaging } from './event_staging.js';
import { eventMatchesClimate } from './events46.js';

const params = new URLSearchParams(location.search);
const FIXED_DT = 1 / 60;
const STORE_KEY = 'szdq_web_best_v2';
const LEGACY_STORE_KEY = 'szdq_web_best_v1';

const canvas = document.getElementById('scene');
// URL 场景解析：?weather=night-rain/dusk-wet/day-clear/dusk-to-night 走经典兼容；?weather=clear|storm... + &season=&time= 走气候组合；缺省为「夏 · 白天 · 晴」
const weatherParam = params.get('weather');
const legacyParam = weatherParam && WEATHER_RULES[weatherParam] ? weatherParam : null;
const condParam = weatherParam && CONDITIONS[weatherParam] ? weatherParam : (CONDITIONS[params.get('condition')] ? params.get('condition') : null);
let initialSelection = null;
if (!legacyParam) {
  const sp = params.get('season'), tp = params.get('time');
  initialSelection = {
    season: SEASONS[sp] ? sp : 'summer',
    time: TIMES[tp] ? tp : 'day',
    weather: condParam || 'clear'
  };
}
const state = {
  ready: false,
  phase: 'menu', // menu | playing | paused | result
  weather: legacyParam || 'climate',
  legacyKey: legacyParam,
  selection: initialSelection,
  climateMeta: null,
  climateRule: null,
  currentPreset: null,
  transition: { active: false, from: null, to: null, t: 0, dur: 2.2, acc: 0, meta: null },
  lightningPulse: 0,
  lightningHold: 0,
  clockStart: initialSelection ? TIMES[initialSelection.time].clock : null,
  cameraMode: 'chase',
  cineTimer: 0,
  // 触屏/手机默认关 GTAO（GTAO 每帧把全城用 normal/depth 再画一遍，是移动端 draw calls 翻倍主因）；显式 ?ao=1 可强制开启
  features: { ao: !(params.get('touch') === '1' || (typeof navigator !== 'undefined' && navigator.maxTouchPoints > 0 && typeof window.matchMedia === 'function' && window.matchMedia('(pointer: coarse)').matches)) },
  fps: 0,
  paused: false,
  testMode: params.get('test') === '1',
  lite: params.get('lite') === '1', // CI 无 GPU 软件渲染用：跳过逐帧 GL 绘制与后处理，仅按需 renderNow() 出图
  photoMode: false,
  collisions: true,
  photo: { az: 0.72, el: 0.28, dist: 5.2, count: 0, lastDataUrl: null },
  reducedMotion: !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches),
  onboard: null,
  keysTimer: 0,
  legVoiceAt: 0,
  pendingStory: 0,
  monoPlayed: new Set(),
  passerPlayed: new Set()
};

const hud = createHud({ events: {} });
let heroFx = null; // 主角动态细节（雨披/水雾/闪电/刹车灯），main() 里 world 就绪后创建
const audio = createAudio();
const input = createInput({ onAnyGesture: () => { audio.start().catch(() => {}); }, canPhotoTab: () => state.phase === 'playing' && (state.photoMode || !state.paused) });
if (window.matchMedia && (window.matchMedia('(pointer: coarse)').matches || params.get('touch') === '1')) document.body.classList.add('touch');

function fail(msg) {
  console.error('[play]', msg);
  hud.fail(msg);
  window.__play = { ready: false, error: String(msg) };
}

  // 迭代 3（M-R2-03）：经典遮罩与城市对称，隐藏时 inert + aria-hidden，显示时恢复
  try {
    const __ovs = ['start-screen', 'pause-screen', 'result-screen', 'shop-screen'].map(id => document.getElementById(id)).filter(Boolean);
    const syncOverlays = () => { for (const el of __ovs) { const hidden = el.classList.contains('hidden'); el.inert = hidden; el.setAttribute('aria-hidden', hidden ? 'true' : 'false'); if (el.id === 'start-screen' && !hidden && document.activeElement === document.body) setTimeout(() => { try { const b = document.getElementById('btn-start'); if (b && document.activeElement === document.body) b.focus({ preventScroll: true }); } catch (e) {} }, 0); } };
    const mo = new MutationObserver(syncOverlays); __ovs.forEach(el => mo.observe(el, { attributes: true, attributeFilter: ['class'] })); syncOverlays();
  } catch (e) {}

// ---------- 本地存档：最佳记录 + 跨局见闻录 + 存档码 ----------
function defaultBest() { return { runs: 0, chronicle: [], bestEnding: null, bestTime: null, bestTimeSec: null, endings: [], longRuns: 0, longBestTime: null, longBestTimeSec: null }; }
function loadBest() {
  try {
    const raw = JSON.parse(localStorage.getItem(STORE_KEY) || 'null');
    if (raw && typeof raw === 'object') return { ...defaultBest(), ...raw, chronicle: Array.isArray(raw.chronicle) ? raw.chronicle : [], endings: Array.isArray(raw.endings) ? raw.endings : [] };
    const legacy = JSON.parse(localStorage.getItem(LEGACY_STORE_KEY) || 'null');
    if (legacy && typeof legacy === 'object') return { ...defaultBest(), ...legacy, chronicle: [] };
  } catch (e) { /* 隐私模式/禁用存储时静默降级 */ }
  return defaultBest();
}
function writeBest(best) {
  try { localStorage.setItem(STORE_KEY, JSON.stringify(best)); return true; } catch (e) { return false; }
}
function saveBest(ending, st) {
  const best = loadBest();
  best.runs = (best.runs || 0) + 1;
  if (ending.id === 'decent' || !best.bestEnding) best.bestEnding = ending.title;
  // 长局时钟口径（15:30 出发、时钟 0.2x）与短线不同，单独记 longBest*，不污染短线最佳时间
  if (st.long) {
    best.longRuns = (best.longRuns || 0) + 1;
    if (!best.longBestTimeSec || st.clockSec < best.longBestTimeSec) { best.longBestTimeSec = st.clockSec; best.longBestTime = formatClock(st.clockSec); }
  } else if (!best.bestTimeSec || st.clockSec < best.bestTimeSec) { best.bestTimeSec = st.clockSec; best.bestTime = formatClock(st.clockSec); }
  for (const c of st.chronicle || []) if (!best.chronicle.includes(c)) best.chronicle.push(c);
  if (!Array.isArray(best.endings)) best.endings = [];
  let lastNewEnding = null;
  if (ending && ending.title && !best.endings.includes(ending.title)) { best.endings.push(ending.title); lastNewEnding = ending.title; }
  best.lastNewEnding = lastNewEnding;
  writeBest(best);
  return best;
}
function b64encode(str) {
  const bytes = new TextEncoder().encode(str);
  let bin = '';
  for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
  return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
function b64decode(code) {
  const s = code.replace(/-/g, '+').replace(/_/g, '/') + '==='.slice((code.length + 3) % 4);
  const bin = atob(s);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  return new TextDecoder().decode(bytes);
}
function checksum(str) { let h = 7; for (let i = 0; i < str.length; i++) h = (h * 31 + str.charCodeAt(i)) >>> 0; return h.toString(36); }
function exportSaveCode() {
  const b = loadBest();
  const payload = { v: 1, c: b.chronicle || [], e: b.bestEnding || '', t: b.bestTime || '', ts: b.bestTimeSec || 0, r: b.runs || 0 };
  const body = b64encode(JSON.stringify(payload));
  return 'SZDQ1-' + body + '.' + checksum(body);
}
function importSaveCode(code) {
  try {
    const raw = String(code || '').trim();
    if (raw.length > 4096) return { ok: false, error: '存档码过长（上限 4096 字符）' };
    const m = /^SZDQ1-([A-Za-z0-9_-]+)\.([0-9a-z]+)$/.exec(raw);
    if (!m) return { ok: false, error: '存档码格式不正确（应以 SZDQ1- 开头）' };
    if (checksum(m[1]) !== m[2]) return { ok: false, error: '存档码校验失败（可能复制不完整）' };
    const p = JSON.parse(b64decode(m[1]));
    if (!p || p.v !== 1 || !Array.isArray(p.c)) return { ok: false, error: '存档码版本不支持' };
    const b = loadBest();
    // 存档码是外部输入：限制条数与单条长度，避免超长码把 localStorage 灌满
    for (const c of p.c.slice(0, 200)) {
      if (typeof c !== 'string') continue;
      const item = c.slice(0, 60);
      if (item && !b.chronicle.includes(item)) b.chronicle.push(item);
    }
    b.runs = Math.max(b.runs || 0, Number(p.r) || 0);
    if (p.e && (!b.bestEnding || p.e === '体面的一天')) b.bestEnding = String(p.e).slice(0, 40);
    if (typeof p.ts === 'number' && p.ts > 0 && (!b.bestTimeSec || p.ts < b.bestTimeSec)) { b.bestTimeSec = p.ts; b.bestTime = String(p.t || formatClock(p.ts)).slice(0, 8); }
    writeBest(b);
    return { ok: true, chronicle: b.chronicle, runs: b.runs };
  } catch (e) { return { ok: false, error: '存档码解析失败' }; }
}

// ---------- 2026-12-20 模型精度：经典线坐姿骑手接入 Antony 蒙皮 GLB（CC BY 4.0，与城市线同源） ----------
// 车把/踏板 IK 目标按 classic 电鸡实测坐标：车把 (±0.30, 1.07, -0.39)、踏板面 y≈0.4075 → 踝目标 y=0.445
const HERO_RIDER_OPTS = {
  holderOffset: { x: 0, y: 0.02, z: 0.07 },
  rootShift: { y: -0.085, z: -0.02 },
  // 通勤下坡前倾更明显，肩部落到车把可达范围内（IK 实测见 heroModelInfo().ikError）
  offsets: { hips: [0.14, 0, 0], spine: [0.18, 0, 0], spine1: [0.20, 0, 0], spine2: [0.12, 0, 0], neck: [-0.16, 0, 0], head: [-0.20, 0, 0] },
  ikTargets: { lArm: [-0.30, 1.07, -0.39], rArm: [0.30, 1.07, -0.39], lUpLeg: [-0.20, 0.445, -0.04], rUpLeg: [0.20, 0.445, -0.04] }
};
async function attachHeroRider(hero) {
  const u = hero.userData || {};
  const riderGroup = u.rider;
  if (!riderGroup) return null;
  let rd;
  try { rd = await loadRider(undefined, HERO_RIDER_OPTS); } catch (e) { console.warn('[hero] GLB rider load failed, keep procedural rider', e); return null; }
  const holder = rd.holder;
  // 2026-12-26 白领设定还原：白衬衫（去 Antony 原格纹贴图、改细棉织纹）+ 深西裤 + 黑鞋，材质逐件克隆不污染 NPC。
  const weaveTex = (() => {
    const c = document.createElement('canvas'); c.width = c.height = 32;
    const g = c.getContext('2d'); g.fillStyle = '#fbfaf6'; g.fillRect(0, 0, 32, 32);
    for (let i = 0; i < 256; i++) { const v = 244 + (i * 7 % 10); g.fillStyle = `rgb(${v},${v},${v - 2})`; g.fillRect(i % 32, (i * 13) % 32, 1, 1); }
    const tx = new THREE.CanvasTexture(c); tx.wrapS = tx.wrapT = THREE.RepeatWrapping; tx.repeat.set(3, 3); tx.colorSpace = THREE.SRGBColorSpace; return tx;
  })();
  holder.traverse(o => {
    if (!o.isMesh || !o.material) return;
    const cloneOne = (m0) => {
      const m = m0.clone();
      const mn = (m.name || '') + ' ' + (o.name || '');
      if (/Topmat|Tops_/i.test(mn)) {
        m.color.setHex(0xf1efe8); m.map = weaveTex; m.roughness = 0.82; m.metalness = 0.0;
        if (m.normalScale) m.normalScale.set(0.22, 0.22);
      } else if (/Bottommat|Bottoms_/i.test(mn)) {
        m.color.setHex(0x262b34); m.map = null; m.roughness = 0.88; m.metalness = 0.0;
      } else if (/Shoesmat|Shoes/i.test(mn)) {
        m.color.setHex(0x202328); m.roughness = 0.72;
      } else if (/Hairmat|Hair/i.test(mn)) {
        m.color.setHex(0x2b2523);
      }
      if (m.map) m.map.anisotropy = 4;
      m.needsUpdate = true;
      return m;
    };
    o.material = Array.isArray(o.material) ? o.material.map(cloneOne) : cloneOne(o.material);
  });
  holder.position.set(rd.holderOffset.x, rd.holderOffset.y, rd.holderOffset.z);
  holder.rotation.order = 'YXZ';
  holder.rotation.y = Math.PI; // 模型面向 +Z，电鸡车头朝 -Z
  // 替换程序化坐姿躯干，保留 helmetRig 与 hero_fx 的雨披挂点（riderGroup 本身保留）
  const helm = u.helmetRig;
  for (let i = riderGroup.children.length - 1; i >= 0; i--) { const ch = riderGroup.children[i]; if (ch !== helm) riderGroup.remove(ch); }
  riderGroup.add(holder);
  // 全盔挂到头骨（mixamorig_Head_0）：一次求头骨局部矩阵，使头盔世界朝向 = 车体朝向
  try {
    if (helm && rd.bones && rd.bones.head) {
      const head = rd.bones.head;
      hero.updateMatrixWorld(true);
      rd.pose(0, 0, 0, 0);
      holder.updateWorldMatrix(true, true);
      const headW = new THREE.Vector3(); head.getWorldPosition(headW);
      const heroQ = new THREE.Quaternion(); hero.getWorldQuaternion(heroQ);
      const hOff = new THREE.Vector3(0, 0.055, 0.0); // 头骨在颅底，盔心略上移
      const want = new THREE.Matrix4().compose(headW.clone().add(hOff), heroQ, new THREE.Vector3(0.94, 0.94, 0.94));
      head.updateWorldMatrix(true, false);
      const inv = new THREE.Matrix4().copy(head.matrixWorld).invert();
      const local = inv.multiply(want);
      head.add(helm);
      local.decompose(helm.position, helm.quaternion, helm.scale);
    }
  } catch (e) { console.warn('[hero] helmet attach failed', e); }
  rd.pose(0, 0, 0, 0);
  u.heroRider = rd;
  return rd;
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
  renderer.shadowMap.enabled = !state.lite;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  renderer.info.autoReset = false;

  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(58, window.innerWidth / window.innerHeight, 0.07, 620);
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
  hud.setConfig(cfg);
  hud.fire('config', cfg);

  const aniso = Math.min(8, renderer.capabilities.getMaxAnisotropy());
  hud.setLoaderText('搭建五段街景（S1 园区 → S5 白石洲深巷）…');
  const world = await buildWorld(scene, renderer, { aniso, street: 's3' });
  // 经典 D1 街景根对象（2026-12-21）：长局进入 D2+ 时隐藏不带灯光的经典街景网格，
  // 避免 D1 尾段（-758..-910）在 17 盏点光下重新编译整批经典材质（首切 D2 约 5 s 尖峰来源）。
  // 保留主角/车（含灯）、天空、雨/涟漪、路灯组（6 盏基础点光）、太阳/半球光、独立点光等。
  const classicRoots = scene.children.slice();
  const classicHideable = classicRoots.filter((root) => {
    if (!root) return false;
    if (root === world.hero || root === world.car) return false;
    if (world.sky && root === world.sky.mesh) return false;
    if (world.rain && root === world.rain.mesh) return false;
    if (world.ripples && root === world.ripples.mesh) return false;
    if (world.lamps && root === world.lamps.group) return false;
    if (world.sun && (root === world.sun || root === world.sun.target)) return false;
    if (world.hemi && root === world.hemi) return false;
    if (root.isLight) return false;
    let hasLight = false;
    root.traverse((o) => { if (o.isLight) hasLight = true; });
    return !hasLight;
  }).map((root) => ({ root, base: root.visible }));
  // 5.6 km 连续长局街区 D2–D6 与全程路线地图（2026-12-21）：D1 复用经典街景，D2–D6 每段独立街区世界，按所在街区切换显示
  let longWorld = null;
  try { longWorld = buildLongWorld(scene, renderer, { aniso }); } catch (e) { console.warn('longWorld failed', e); }
  const routeMap = longWorld ? createRouteMap({ districts: LONG_ROUTE_SEGMENTS, shops: LONG_SHOPS, totalLength: LONG_TOTAL_LENGTH, endZ: LONG_END_Z }) : null;
  // 长局 D2–D6 的大地坪（盖住路段/楼体之间的暗缝）
  { const slab = new THREE.Mesh(new THREE.PlaneGeometry(240, 6100), new THREE.MeshStandardMaterial({ color: 0x0b0b0c, roughness: 0.97 })); slab.rotation.x = -Math.PI / 2; slab.position.set(0, -0.075, -2600); slab.name = 'long-ground-slab'; scene.add(slab); }
  // 店铺门头高亮：短线 7 家 + 长局沿 5.6 km 分布的 7 家（sugar 与短线同位去重）；键为 id@z
  const shopHlMat = new THREE.MeshBasicMaterial({ color: 0xf6b51d, transparent: true, opacity: 0.85, depthWrite: false, toneMapped: false, side: THREE.DoubleSide });
  const shopHighlights = new Map();
  let lastShopAnchor = null;
  for (const sp of [...SHOP_SPOTS, ...LONG_SHOPS]) {
    const key = `${sp.id}@${sp.z}`;
    if (shopHighlights.has(key)) continue;
    const grp = new THREE.Group(); grp.name = 'shop-highlight-' + sp.id + '@' + sp.z;
    const bars = [[5.96, 0.065, 0, 0.52], [5.96, 0.065, 0, -0.52], [0.065, 1.04, -2.98, 0], [0.065, 1.04, 2.98, 0]];
    for (const [bw, bh, bx, by] of bars) {
      const m = new THREE.Mesh(new THREE.PlaneGeometry(bw, bh), shopHlMat);
      m.position.set(bx, by, 0); m.renderOrder = 3; grp.add(m);
    }
    grp.position.set(sp.side === 'L' ? -6.14 : 6.14, 3.62, sp.z);
    grp.rotation.y = Math.PI / 2;
    grp.visible = false; grp.userData.spot = sp.id; grp.userData.z = sp.z; grp.userData.side = sp.side;
    scene.add(grp); shopHighlights.set(key, grp);
  }
  // 段间兜底地面（迭代 2 / P&S-11）：一条连续的暗色地坪盖住 S1–S5 交界与尽头可能的缝隙
  { const slab = new THREE.Mesh(new THREE.PlaneGeometry(140, 1050), new THREE.MeshStandardMaterial({ color: 0x0a0a0b, roughness: 0.96, metalness: 0.0 })); slab.rotation.x = -Math.PI / 2; slab.position.set(0, -0.045, -370); slab.receiveShadow = true; slab.name = 'ground-slab'; scene.add(slab); }
  if (state.lite && world.setReflections) world.setReflections(false);
  // 五段路线场景件（S1 园区 / S2 辅道 / S3 三分离 / S4 步行街 / S5 城中村深巷）+ 图生3D 资产摆放
  let sections = null;
  try { sections = await buildSections(scene, { aniso, street: 's3' }); } catch (e) { console.warn('sections failed', e); }
  world.hero.rotation.order = 'YXZ';
  world.hero.position.set(ROUTE.startX, 0, ROUTE.startZ);

  // ---------- 第一人称 3D 仪表盘（挂在主角车把上，随速度/电量/时钟刷新） ----------
  const dashCanvas = document.createElement('canvas');
  dashCanvas.width = 256; dashCanvas.height = 128;
  const dashCtx = dashCanvas.getContext('2d');
  const dashTex = new THREE.CanvasTexture(dashCanvas);
  dashTex.colorSpace = THREE.SRGBColorSpace;
  dashTex.anisotropy = Math.min(4, aniso);
  const dashMat = new THREE.MeshBasicMaterial({ map: dashTex, toneMapped: false, fog: false });
  const dashPlane = new THREE.Mesh(new THREE.PlaneGeometry(0.17, 0.085), dashMat);
  dashPlane.position.set(0, 1.14, -0.295);
  dashPlane.rotation.x = -0.24;
  const dashHousing = new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.105, 0.035), new THREE.MeshStandardMaterial({ color: 0x0b0d11, roughness: 0.45, metalness: 0.5 }));
  dashHousing.position.set(0, 1.135, -0.32);
  dashHousing.rotation.x = -0.24;
  world.hero.add(dashHousing); world.hero.add(dashPlane);
  let lastDashText = '';
  function drawDash(st, weatherShort) {
    const speed = Math.round(st.speed * 3.6);
    const key = `${speed}|${Math.round(st.battery)}|${formatClock(st.clockSec)}|${weatherShort}`;
    if (key === lastDashText) return;
    lastDashText = key;
    const g = dashCtx;
    g.fillStyle = '#050b12'; g.fillRect(0, 0, 256, 128);
    const grd = g.createLinearGradient(0, 0, 0, 128);
    grd.addColorStop(0, 'rgba(40,190,255,.18)'); grd.addColorStop(1, 'rgba(0,0,0,0)');
    g.fillStyle = grd; g.fillRect(0, 0, 256, 128);
    g.strokeStyle = 'rgba(95,216,255,.75)'; g.lineWidth = 3; g.strokeRect(4, 4, 248, 120);
    g.fillStyle = '#8fe6ff'; g.font = 'bold 78px "Segoe UI", Arial, sans-serif'; g.textAlign = 'right'; g.textBaseline = 'alphabetic';
    g.fillText(String(speed), 168, 88);
    g.font = 'bold 16px "Segoe UI", Arial, sans-serif'; g.textAlign = 'left'; g.fillStyle = '#7fa8c4'; g.fillText('km/h', 176, 86);
    // 电量条
    g.fillStyle = 'rgba(255,255,255,.12)'; g.fillRect(190, 20, 48, 10);
    g.fillStyle = st.eco ? '#ffc266' : '#35d6b8'; g.fillRect(190, 20, 48 * Math.max(0, Math.min(1, st.battery / 100)), 10);
    g.fillStyle = '#9db0c5'; g.font = '13px "Segoe UI", Arial, sans-serif'; g.textAlign = 'left';
    g.fillText(`电量 ${Math.round(st.battery)}%`, 178, 46);
    g.fillText(`${formatClock(st.clockSec)} · ${weatherShort}`, 14, 112);
    // 转向/状态灯
    g.fillStyle = st.speed > 0.2 ? '#5fd8ff' : '#35506a'; g.beginPath(); g.arc(232, 86, 6, 0, Math.PI * 2); g.fill();
    dashTex.needsUpdate = true;
  }
  drawDash({ speed: 0, battery: cfg.batteryStartPercent, clockSec: 18 * 3600, eco: false }, '雨');

  hud.setLoaderText('预计算环境光照（PMREM）…');
  const pmrem = new THREE.PMREMGenerator(renderer);
  pmrem.compileEquirectangularShader();
  const envMaps = {};
  for (const key of Object.keys(world.envTextures)) envMaps[key] = pmrem.fromEquirectangular(world.envTextures[key]).texture;
  // 气候粒子/闪电补光/彩虹（春花、秋叶、浮尘、台风碎屑、雷暴闪白）
  const lightningLight = new THREE.DirectionalLight(0xcfe2ff, 0);
  lightningLight.position.set(28, 62, 16);
  scene.add(lightningLight);
  const climateFx = createClimateFx(scene);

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

  let lastTimeBlend = -1;
  // 季节树冠调色板（共享材质：showcase dressing.leafMat + sections.treeMats/mats.leaf/green）
  const FOLIAGE_PAL = {
    spring: { tree: [0x2e7a3f, 0x3f9752, 0x286a3a], leaf: 0x3f8a4c, green: 0x2f6b3a, dressing: '#e8ffe0' },
    summer: { tree: [0x2f7a45, 0x48a058, 0x245c3a], leaf: 0x3f8a4c, green: 0x2f6b3a, dressing: '#ffffff' },
    autumn: { tree: [0xb0702c, 0xd09036, 0x7a4a22], leaf: 0xb8862f, green: 0x7a6a2a, dressing: '#ffe0a8' },
    winter: { tree: [0x355e52, 0x3f6e5c, 0x2a4a44], leaf: 0x4a6a5c, green: 0x2a4a44, dressing: '#dce8ea' }
  };
  function applyFoliage(seasonKey) {
    const pal = FOLIAGE_PAL[seasonKey] || FOLIAGE_PAL.summer;
    if (world.dressing && world.dressing.leafMat) world.dressing.leafMat.color.set(pal.dressing);
    if (sections) {
      if (sections.treeMats) sections.treeMats.forEach((m, i) => { if (m && m.color) m.color.set(pal.tree[i] ?? pal.tree[0]); });
      if (sections.mats) {
        if (sections.mats.leaf && sections.mats.leaf.color) sections.mats.leaf.color.set(pal.leaf);
        if (sections.mats.green && sections.mats.green.color) sections.mats.green.color.set(pal.green);
      }
    }
    state.foliageSeason = seasonKey;
  }
  function triggerLightning(hold = false) {
    // hold=true 定格峰值（调试/截图）；hold=0~1 数字定格在指定强度比例；false 正常脉冲衰减
    const holdLevel = typeof hold === 'number' ? Math.max(0.05, Math.min(1, hold)) : (hold ? 1 : 0);
    state.lightningPulse = 0.42;
    state.lightningHold = holdLevel;
    lightningLight.intensity = 85 * (holdLevel || 1);
    if (heroFx) heroFx.strikeBolt(sim ? sim.state.z : 0);
    hud.flash('lightning');
    audio.thunderStrike();
    bumpReflection(18);
  }
  function applyPresetObject(p, uiKey, meta, opts = {}) {
    state.presetKey = uiKey;
    if (!opts.transient) state.currentPreset = p;
    world.applyPreset(p);
    if (longWorld) longWorld.applyPreset(p);
    applyFoliage(p.season || (meta && meta.season) || 'summer');
    scene.environment = envMaps[p.env] || envMaps['night-rain'] || null;
    bloomPass.strength = (p.bloom && p.bloom.strength != null ? p.bloom.strength : 0.3) * 0.86;
    bloomPass.radius = p.bloom ? p.bloom.radius : 0.4;
    // 抬高起辉阈值，霓虹店招与橱窗保留字形/室内层次，不被 bloom 推成纯白块
    bloomPass.threshold = Math.max(0.92, p.bloom ? p.bloom.threshold : 0.9);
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
    audio.setRain(p.rain || 0);
    if (!opts.skipHud) {
      if (meta && meta.combo) { state.climateMeta = meta; hud.setClimateUI(meta, null); }
      else if (meta) { state.climateMeta = meta; hud.setWeatherUI(uiKey); }
      else hud.setWeatherUI(uiKey);
    }
  }
  function applyTimeOfDay(force = false) {
    const f = sim.timeNorm();
    if (!force && Math.abs(f - lastTimeBlend) < 0.004) return;
    lastTimeBlend = f;
    const p = blendPresets(PRESETS['dusk-wet'], PRESETS['night-rain'], f);
    applyPresetObject(p, 'dusk-to-night', legacyMeta('dusk-to-night', { clockSec: sim.state.clockSec }));
  }
  function applyPreset(key) {
    if (key === 'climate') return;
    if (key === 'dusk-to-night') { applyTimeOfDay(true); return; }
    const k = WEATHER_RULES[key] ? key : 'night-rain';
    applyPresetObject(legacyPreset(k), k, legacyMeta(k, { clockSec: sim.state.clockSec }));
  }
  function applyLegacyState(key) {
    if (!WEATHER_RULES[key]) return;
    state.weather = key; state.legacyKey = key;
    state.selection = null; state.clockStart = null;
    state.transition.active = false;
    state.climateMeta = legacyMeta(key, { clockSec: sim.state.clockSec });
    if (key === 'dusk-to-night') { lastTimeBlend = -1; applyTimeOfDay(true); }
    else applyPresetObject(legacyPreset(key), key, state.climateMeta);
  }
  // 应用「季节 × 时段 × 天气」组合；immediate=false 时在骑行中用 2.2s 平滑过渡
  function applyClimateSelection(selInput, opts = {}) {
    const sel = {
      season: SEASONS[selInput && selInput.season] ? selInput.season : 'summer',
      time: TIMES[selInput && selInput.time] ? selInput.time : 'day',
      weather: CONDITIONS[selInput && selInput.weather] ? selInput.weather : 'clear'
    };
    const syncClock = opts.syncClock !== undefined ? !!opts.syncClock : (sim.state.phase === 'ready');
    if (syncClock) sim.state.clockSec = TIMES[sel.time].clock;
    const { preset, meta } = composeClimate({ season: sel.season, weather: sel.weather, time: sel.time, clockSec: sim.state.clockSec });
    meta.clockSec = sim.state.clockSec;
    state.selection = sel;
    state.weather = 'climate'; state.legacyKey = null;
    state.clockStart = TIMES[sel.time].clock;
    state.climateMeta = meta;
    state.climateRule = { ...meta, condition: sel.weather, combo: true, rain: meta.rainAmount, wind: meta.wind };
    sim.setClimate(state.climateRule, climateContext(meta));
    const immediate = opts.immediate !== false || !state.currentPreset || !state.currentPreset.combo;
    if (immediate) {
      state.transition.active = false;
      applyPresetObject(preset, 'climate', meta);
    } else {
      state.transition = { active: true, from: state.currentPreset, to: preset, t: 0, dur: opts.dur || 2.2, acc: 1, meta };
      hud.setClimateUI(meta, null);
    }
    return meta;
  }
  function updateClimateTransition(dt) {
    if (!state.transition.active) return;
    const tr = state.transition;
    tr.t = Math.min(1, tr.t + dt / tr.dur);
    tr.acc += dt;
    if (tr.acc >= 0.05 || tr.t >= 1) {
      tr.acc = 0;
      const k = tr.t * tr.t * (3 - 2 * tr.t);
      if (tr.t >= 1) {
        state.transition.active = false;
        applyPresetObject(tr.to, 'climate', tr.meta, { skipHud: true });
      } else {
        applyPresetObject(blendPresets(tr.from, tr.to, k), 'climate', tr.meta, { skipHud: true, transient: true });
      }
    }
  }

  // 模拟 / 车流 / 行人
  const seed = Number(params.get('seed') || 20261217);
  const sim = createSim(cfg, { seed, weather: state.weather });
  // 图生3D 骑手+电鸡模型替换 AI 车流（加载失败自动回退程序化车）
  let riderModel = null;
  if (SF3D_AVAILABLE.includes('rider_scooter')) { try { riderModel = await loadGLTFModel('rider_scooter_sf3d_8k.glb', { aniso, targetHeight: 1.72 }); } catch (e) {} }
  const traffic = createTraffic(scene, { seed: seed ^ 0x9e3779b9, count: 12, model: riderModel });
  const pedestrians = createPedestrians(scene, { seed: seed ^ 0x51ed270b, count: 40 });
  // 街景道具层（常驻街道家具 + 长局夜市摊/台风备防变体）与主角动态细节（雨披/水雾/闪电/刹车灯/车灯）
  const streetDressing = createStreetDressing(scene);
  // 2026-12-20 模型精度：经典线坐姿骑手优先用 Antony 蒙皮 GLB（与城市线同源，CC BY 4.0，已随包预缓存）；
  // 加载失败保留 world.js 程序化骑手兜底。需在 createHeroFx 之前完成（雨披挂到 userData.rider 组）。
  await attachHeroRider(world.hero);
  heroFx = createHeroFx(scene, world.hero);
  const eventStaging = createEventStaging(scene);
  if (params.get('ao') === '0') state.features.ao = false;
  if (params.get('ao') === '1') state.features.ao = true;

  // ---------- 相机 ----------
  const cam = { pos: new THREE.Vector3(-4.6, 1.9, 3.4), look: new THREE.Vector3(-7.1, 1.0, -12), fov: 52, shake: 0 };
  const _v = new THREE.Vector3(), _look = new THREE.Vector3();
  const CAM_LABELS = { chase: '追尾', first: '第一人称', far: '远景追尾', 'cine-side': '电影·侧移', 'cine-front': '电影·迎面' };
  const CINE_MODES = ['cine-side', 'cine-front'];
  let menuT = 0;
  let photoDrag = null;

  function resetCamera() {
    const st = sim.state;
    const h = st.heading;
    cam.pos.set(st.x + Math.sin(h) * 4.4 + Math.cos(h) * 0.55, 2.05, st.z + Math.cos(h) * 4.4 - Math.sin(h) * 0.55);
    cam.look.set(st.x - Math.sin(h) * 6, 1.15, st.z - Math.cos(h) * 6);
    cam.fov = 58; cam.shake = 0;
  }

  function startCinematic(kind) {
    if (state.phase !== 'playing' || state.photoMode) return false;
    const mode = CINE_MODES.includes(kind) ? kind : 'cine-side';
    state.cameraMode = mode;
    state.cineTimer = 3.0;
    hud.setCamUI(CAM_LABELS[mode]);
    bumpReflection(40);
    return true;
  }
  function nextCinematic() {
    if (state.phase !== 'playing' || state.photoMode) return false;
    const idx = CINE_MODES.indexOf(state.cameraMode);
    return startCinematic(CINE_MODES[(idx + 1) % CINE_MODES.length]);
  }

  function updateCamera(dt) {
    const st = sim.state;
    const h = st.heading;
    const fx = -Math.sin(h), fz = -Math.cos(h);
    const rx = Math.cos(h), rz = -Math.sin(h);
    if (state.photoMode && state.phase === 'playing') {
      const ph = state.photo;
      const ce = Math.cos(ph.el), se = Math.sin(ph.el);
      _v.set(st.x + Math.sin(ph.az) * ce * ph.dist, 1.05 + se * ph.dist, st.z + Math.cos(ph.az) * ce * ph.dist);
      cam.pos.lerp(_v, 1 - Math.exp(-dt * 10));
      cam.look.lerp(_look.set(st.x, 1.05, st.z), 1 - Math.exp(-dt * 12));
      camera.position.copy(cam.pos);
      camera.lookAt(cam.look);
      camera.fov = THREE.MathUtils.damp(camera.fov, 48, 5, dt);
      camera.updateProjectionMatrix();
      return;
    }
    if (state.phase === 'menu' || state.phase === 'result') {
      menuT += dt;
      const drift = Math.sin(menuT * 0.14) * 0.45;
      cam.pos.lerp(_v.set(-1.25 + drift, 1.72, STREET.zNear - 33.1), 1 - Math.exp(-dt * 2.5));
      cam.look.lerp(_look.set(-2.35 + drift * 0.5, 2.35, STREET.zNear - 72), 1 - Math.exp(-dt * 2.5));
      camera.position.copy(cam.pos);
      camera.lookAt(cam.look);
      camera.fov = THREE.MathUtils.damp(camera.fov, 54, 3, dt);
      camera.updateProjectionMatrix();
      return;
    }
    if (state.cineTimer > 0) {
      state.cineTimer = Math.max(0, state.cineTimer - dt);
      if (state.cineTimer === 0) {
        state.cameraMode = 'chase';
        hud.setCamUI(CAM_LABELS.chase);
        bumpReflection(30);
      }
    }
    const norm = Math.max(0, Math.min(1, st.speed / (cfg.maxSpeedKmh / 3.6)));
    const mode = state.cameraMode;
    if (mode === 'cine-side') {
      // 电影镜头 1：低机位侧向跟拍（≤3s，自动回追尾）
      _v.set(st.x + rx * 5.4 - fx * 2.4, 0.86 + Math.sin(sim.state.wheelAngle * 0.05) * 0.02, st.z + rz * 5.4 - fz * 2.4);
      cam.pos.lerp(_v, 1 - Math.exp(-dt * 4.6));
      _look.set(st.x + fx * 0.6, 1.02, st.z + fz * 0.6);
      cam.look.lerp(_look, 1 - Math.exp(-dt * 9));
    } else if (mode === 'cine-front') {
      // 电影镜头 2：车头前上方倒拍迎面镜头（≤3s）
      _v.set(st.x + fx * 6.4 + rx * 1.25, 1.32, st.z + fz * 6.4 + rz * 1.25);
      cam.pos.lerp(_v, 1 - Math.exp(-dt * 5.5));
      _look.set(st.x + fx * 0.4, 1.05, st.z + fz * 0.4);
      cam.look.lerp(_look, 1 - Math.exp(-dt * 10));
    } else if (mode === 'first') {
      const bob = Math.sin(sim.state.wheelAngle * 0.09) * 0.008 * norm;
      _v.set(st.x + rx * 0.02, 1.34 + bob, st.z + fz * 0.02 - 0.04);
      cam.pos.lerp(_v, 1 - Math.exp(-dt * 16));
      _look.set(st.x + fx * 12, 0.94 + bob, st.z + fz * 12);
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
      cam.pos.lerp(_v, 1 - Math.exp(-dt * 6.2));
      _look.set(st.x + fx * 6 + rx * 0.15, 1.15 + bob * 0.5, st.z + fz * 6 + rz * 0.15);
      cam.look.lerp(_look, 1 - Math.exp(-dt * 8.5));
    }
    if (cam.shake > 0) {
      cam.shake = Math.max(0, cam.shake - dt * 1.8);
      const a = cam.shake * 0.08;
      cam.pos.x += Math.sin(performance.now() * 0.07) * a;
      cam.pos.y += Math.cos(performance.now() * 0.09) * a;
    }
    camera.position.copy(cam.pos);
    camera.lookAt(cam.look);
    const baseFov = mode === 'first' ? 72 : mode === 'far' ? 56 : mode === 'cine-side' ? 44 : mode === 'cine-front' ? 42 : 58;
    const targetFov = baseFov + norm * (mode === 'first' ? 8 : mode === 'chase' || mode === 'far' ? 9 : 2) - (input.state.brake > 0 ? 1.5 : 0);
    cam.fov = THREE.MathUtils.damp(cam.fov, targetFov, 4, dt);
    camera.fov = cam.fov;
    camera.updateProjectionMatrix();
  }

  // ---------- 拍照模式 ----------
  function setPhotoMode(on) {
    if (state.phase !== 'playing' && on) return false;
    const wasPhoto = state.photoMode;
    state.photoMode = !!on;
    document.body.classList.toggle('photo-mode', state.photoMode);
    hud.setPhotoUI(state.photoMode, state.photo.count);
    if (state.photoMode !== wasPhoto) { audio.setPhotoMode(state.photoMode); audio.uiClick(); }
    if (state.photoMode) {
      // 从当前相机方向初始化轨道角度
      const st = sim.state;
      const dx = cam.pos.x - st.x, dz = cam.pos.z - st.z;
      state.photo.az = Math.atan2(dx, dz);
      state.photo.el = Math.max(0.12, Math.min(1.1, Math.asin(Math.max(-0.9, Math.min(0.9, (cam.pos.y - 1.05) / Math.max(1, Math.hypot(dx, dz, cam.pos.y - 1.05)))))));
      state.photo.dist = Math.max(3.2, Math.min(9, Math.hypot(dx, dz, cam.pos.y - 1.05)));
    }
    return state.photoMode;
  }
  function photoOrbit(dx, dy) {
    state.photo.az -= dx * 0.006;
    state.photo.el = Math.max(0.06, Math.min(1.25, state.photo.el + dy * 0.004));
    return { az: state.photo.az, el: state.photo.el };
  }
  function photoZoom(delta) {
    state.photo.dist = Math.max(2.2, Math.min(11, state.photo.dist + delta));
    return state.photo.dist;
  }
  function photoCapture() {
    if (!state.photoMode && state.phase !== 'playing') return null;
    renderer.render(scene, camera); // 保证缓冲区是当前帧
    let url = '';
    try { url = canvas.toDataURL('image/jpeg', 0.92); } catch (e) { return null; }
    state.photo.lastDataUrl = url;
    state.photo.count++;
    hud.setPhotoUI(state.photoMode, state.photo.count);
    hud.flash('photo');
    audio.photoShutter();
    try {
      const a = document.createElement('a');
      a.href = url; a.download = `szdq-photo-${String(state.photo.count).padStart(2, '0')}.jpg`;
      document.body.appendChild(a); a.click(); a.remove();
    } catch (e) { /* 无下载权限的环境忽略 */ }
    return { count: state.photo.count, length: url.length, prefix: url.slice(0, 23) };
  }
  canvas.addEventListener('pointerdown', (e) => {
    if (!state.photoMode) return;
    photoDrag = { id: e.pointerId, x: e.clientX, y: e.clientY };
    try { canvas.setPointerCapture(e.pointerId); } catch (err) {}
  });
  canvas.addEventListener('pointermove', (e) => {
    if (!state.photoMode || !photoDrag || e.pointerId !== photoDrag.id) return;
    photoOrbit(e.clientX - photoDrag.x, e.clientY - photoDrag.y);
    photoDrag.x = e.clientX; photoDrag.y = e.clientY;
  });
  const endPhotoDrag = () => { photoDrag = null; };
  canvas.addEventListener('pointerup', endPhotoDrag);
  canvas.addEventListener('pointercancel', endPhotoDrag);
  canvas.addEventListener('wheel', (e) => {
    if (!state.photoMode) return;
    e.preventDefault();
    photoZoom(e.deltaY * 0.003);
  }, { passive: false });

  // ---------- 事件与音频反馈 ----------
  function handleResultFeedback(res, eventId) {
    if (!res) return;
    if (res.text) hud.toast(res.text, res.kind || 'info', 3200);
    audio.outcome(res, eventId);
    if (!state.reducedMotion) {
      if (res.visual === 'rain') hud.flash('rain');
      else if (res.visual === 'splash') hud.flash('splash');
      else if (res.visual === 'crash') { hud.flash('crash'); cam.shake = 1.0; }
      else if (res.visual === 'golden') hud.flash('golden');
      else if (res.visual === 'petals') { hud.flash('golden'); climateFx.burst('petals'); }
      else if (res.visual === 'leaves') { hud.flash('golden'); climateFx.burst('leaves'); }
      else if (res.visual === 'lights') hud.flash('golden');
    }
    if (eventId === 'F06') climateFx.setRainbow(20);
    if (!state.reducedMotion && (eventId === 'W06' || (res.climate && res.climate.condition === 'thunder'))) triggerLightning();
  }
  sim.on('event', (ev) => {
    audio.eventCue(ev.id);
    audio.setActiveEvent(ev.id);
    if (ev.kind === 'auto') handleResultFeedback(ev.result, ev.id);
    else if (ev.kind === 'choice' && ev.id === 'T03' && state.phase === 'playing' && !state.photoMode && state.cameraMode === 'chase') {
      // 逆行迎面事件自动切一次电影·迎面镜头（≤3s），增加临场感
      startCinematic('cine-front');
    }
  });
  sim.on('eventResolved', (ev) => {
    audio.setActiveEvent(null);
    handleResultFeedback(ev.result, ev.id);
  });
  // shopOpen 传出的是 { shop, options }，店铺 id 在 choice.shop.id（旧代码读 choice.id 导致真实进店从不触发店铺语音）
  sim.on('shopOpen', (choice) => { audio.uiClick(); hud.showShop(choice, sim.state.battery); const sid = choice && ((choice.shop && choice.shop.id) || choice.id); const base = shopVoice(sid); if (base) playDialogue(base, { kind: 'shop' }); });
  sim.on('shopClose', () => { hud.hideShop(); });
  sim.on('batterySwap', () => { if (sim.shopChoice) hud.showShop(sim.shopChoice, sim.state.battery); });
  sim.on('toast', (t) => {
    hud.toast(t.text, t.kind || 'info', 3000);
    if (t.kind === 'good' && /^在「/.test(t.text || '')) audio.payment();
  });
  sim.on('weather', (w) => {
    if (w === 'climate' || !WEATHER_RULES[w]) return;
    applyLegacyState(w);
  });
  // 事件驱动的气候变化（W06 雷暴 / W07 午后雷阵雨 / W08 台风前 / F01 黄昏 / F02 入夜 / F06 雨停 / W05 放晴 ...）
  sim.on('climate', (partial) => {
    if (state.weather !== 'climate' || !partial) return;
    const base = state.selection || { season: 'summer', time: 'day', weather: 'clear' };
    const next = { ...base };
    if (partial.time && TIMES[partial.time]) next.time = partial.time;
    if (partial.condition && CONDITIONS[partial.condition]) next.weather = partial.condition;
    if (partial.season && SEASONS[partial.season]) next.season = partial.season;
    applyClimateSelection(next, { immediate: state.phase !== 'playing', syncClock: !!partial.time, dur: 2.2 });
    if (partial.condition === 'thunder' || partial.condition === 'typhoon') hud.toast(`天气突变 · ${state.climateMeta.label}`, 'warn', 2600);
    if (state.phase === 'playing' && partial.condition !== 'thunder') hud.flash('golden');
  });
  sim.on('crash', () => { audio.crash(); if (!state.reducedMotion) { cam.shake = 1.1; hud.flash('crash'); } });
  sim.on('section', (sec) => {
    audio.setSection(sec.id || sec.pool);
    if (state.phase !== 'playing') return;
    if (sec.push) hud.toast(`${sec.id} ${sec.name} · 步行街禁行电动车，已自动下车推行`, 'warn', 3400);
    else hud.toast(`${sec.id} ${sec.name} · ${sec.hint}`, 'info', 2600);
  });
  // 连续 5.6 km 路线：骑过 937 m 街区边界 → 原地切下一街区/天气/叙事（不重置 z、不跳回起点），章节卡 + 定制对白（带口型/多语种）
  const legLog = [];
  sim.on('leg', (info) => {
    legLog.push({ leg: info.leg, completed: info.completed, z: +sim.state.z.toFixed(2), x: +sim.state.x.toFixed(2), distance: Math.round(info.distance), shopsVisited: [...(sim.state.shopsVisited || [])], battery: Math.round(info.battery), swaps: info.swaps, status: Math.round(info.status), clockSec: Math.round(info.clockSec) });
    const chapter = info.chapter || LONG_LEGS[info.leg - 1];
    const tk = timeOfDayAt(sim.state.clockSec);
    applyClimateSelection({ season: 'summer', time: tk, weather: chapter.condition }, { immediate: false, syncClock: false, dur: 2.2 });
    const secNow = sectionAt(sim.state.z, true);
    audio.setSection(secNow.id);
    state.legVoiceAt = performance.now();
    if (!state.monoPlayed) state.monoPlayed = new Set();
    if (!state.passerPlayed) state.passerPlayed = new Set();
    if (!sim.activeEvent && !sim.banner) { audio.setActiveEvent(null); hud.hideEvent(); }
    hud.setShopPrompt(null);
    if (hud.showChapter) hud.showChapter(chapter, info.leg, info.total);
    playDialogue('story-d' + info.leg, { stage: info.leg });
    if (hud.toast) {
      const w = info.wish;
      const wTxt = w ? (w.done ? ` · 心愿达成「${w.title}」心态 +${w.reward}` : ` · 心愿未成「${w.title}」`) : '';
      hud.toast(`第 ${info.leg} 段 · ${chapter.tag || chapter.title} · 续航自理（店柜换电 ¥8）${wTxt}`, w && !w.done ? 'warn' : 'good', w ? 4400 : 3600);
    }
    resetCamera();
    bumpReflection(60);
    if (chapter.condition === 'thunder') hud.flash('golden');
  });

  let best = null;
  sim.on('finish', (ending) => {
    state.pendingStory = 0;
    stopDialogue();
    if (routeMap) routeMap.update({ long: false });
    state.phase = 'result';
    if (hud.hideChapter) hud.hideChapter();
    if (state.photoMode) setPhotoMode(false);
    state.cineTimer = 0;
    best = saveBest(ending, sim.state);
    audio.setActiveEvent(null);
    audio.setPhase('result');
    audio.update(0, 0, { phase: 'result', section: audioSectionNow(), activeEventId: null });
    const show = () => {
      if (state.phase === 'result') hud.showResult(ending, sim.state, best, { allChronicle: best.chronicle, saveCode: exportSaveCode(), endings: best.endings || [], newEnding: best.lastNewEnding || null });
    };
    try { show(); } catch (e) { setTimeout(show, 60); }
    setTimeout(show, 420);
    setTimeout(show, 1600);
  });

  // ---------- HUD 事件绑定 ----------
  hud.on('weather', (w) => {
    if (!WEATHER_RULES[w]) return;
    audio.uiClick();
    sim.setWeather(w);
  });
  // 季节 / 时段 / 天气组合 chips（开始界面与暂停界面）
  hud.on('climate', (partial) => {
    audio.uiClick();
    const base = state.selection || selectionFromLegacy(state.legacyKey || state.weather, sim.state.clockSec) || { season: 'summer', time: 'day', weather: 'clear' };
    const next = { ...base };
    if (partial && SEASONS[partial.season]) next.season = partial.season;
    if (partial && TIMES[partial.time]) next.time = partial.time;
    if (partial && CONDITIONS[partial.condition]) next.weather = partial.condition;
    applyClimateSelection(next, { immediate: true, syncClock: !!(partial && partial.time) });
  });
  hud.on('start', () => { audio.uiConfirm(); startRun(); });
  hud.on('startLong', () => { audio.uiConfirm(); startRun(false, 'long'); });
  hud.on('pause', () => togglePause());
  hud.on('resume', () => togglePause(false));
  hud.on('restart', () => { audio.uiConfirm(); startRun(true); });
  hud.on('menu', () => {
    audio.uiBack();
    state.phase = 'menu';
    audio.setPhase('menu');
    audio.setActiveEvent(null);
    setPhotoMode(false);
    audio.update(0, 0, { phase: 'menu', activeEventId: null });
    hud.showStart();
  });
  hud.on('mute', () => { const m = audio.toggleMute(); hud.setMuteUI(m); audio.uiClick(); });
  hud.on('music', () => { const on = audio.toggleMusic(); hud.setMusicUI(on); audio.uiClick(); });
  hud.on('quality', () => {
    state.features.ao = !state.features.ao;
    gtaoPass.enabled = state.features.ao;
    hud.setQualityUI(state.features.ao);
    audio.uiClick();
  });
  hud.on('camera', () => { cycleCamera(); audio.uiClick(); });
  hud.on('choose', (i) => { if (sim.activeEvent) { audio.uiConfirm(); sim.choose(i); } });
  hud.on('micro', (i) => { applyMicroFeedback(sim.offerMicroResponse(Number(i))); });
  hud.on('interact', () => { const r = sim.interact(); if (!r || !r.ok) audio.uiClick(); });
  hud.on('shopChoose', (i) => { const r = sim.chooseShop(Number(i) || 0); audio[r && r.bought ? 'uiConfirm' : 'uiClick'](); });
  hud.on('shopSwap', () => { const r = sim.swapBattery(); if (r && r.ok && sim.shopChoice) hud.showShop(sim.shopChoice, sim.state.battery); audio[r && r.ok ? 'uiConfirm' : 'uiClick'](); });
  hud.on('shopCancel', () => { audio.uiBack(); sim.cancelShop(); });
  hud.on('copyCode', () => {
    audio.uiClick();
    const code = exportSaveCode();
    try {
      if (navigator.clipboard) navigator.clipboard.writeText(code).catch(() => {});
      hud.toast('存档码已复制', 'good', 1800);
    } catch (e) { hud.toast('当前环境无法访问剪贴板，请手动选择复制', 'warn', 2200); }
  });
  hud.on('importCode', (code) => {
    const r = importSaveCode(code);
    if (r.ok) {
      audio.uiConfirm();
      hud.toast(`存档已导入：见闻录 ${r.chronicle.length} 条，共 ${r.runs} 局`, 'good', 2600);
      if (hud.el.saveInput) hud.el.saveInput.value = '';
    } else {
      audio.uiBack();
      hud.toast(r.error || '存档码无效', 'bad', 2600);
    }
  });

  let forceReflFrames = 0;
  function bumpReflection(frames = 50) { forceReflFrames = Math.max(forceReflFrames, frames); }

  function cycleCamera() {
    const order = ['chase', 'first', 'far'];
    if (CINE_MODES.includes(state.cameraMode)) {
      state.cineTimer = 0; state.cameraMode = 'chase';
    } else {
      state.cameraMode = order[(order.indexOf(state.cameraMode) + 1) % order.length];
      state.cineTimer = 0;
    }
    hud.setCamUI(CAM_LABELS[state.cameraMode]);
    bumpReflection(50);
  }

  function togglePause(force) {
    if (state.photoMode) { if (force !== false) setPhotoMode(false); return; }
    if (state.phase !== 'playing' && state.phase !== 'paused') return;
    const wantPause = force === undefined ? state.phase === 'playing' : !!force;
    audio.uiClick();
    if (wantPause) { if (sim.shopChoice) sim.cancelShop(); state.phase = 'paused'; state.paused = true; audio.setPaused(true); hud.showPause(true, sim.state); document.body.classList.remove('keys-faded'); }
    else { state.phase = 'playing'; state.paused = false; audio.setPaused(false); hud.showPause(false); lastT = performance.now(); armKeysFade(); }
  }

  function startRun(restart = false, mode = null) {
    audio.start().catch(() => {});
    audio.setPaused(false);
    audio.setPhotoMode(false);
    audio.setActiveEvent(null);
    audio.setPhase('playing');
    if (state.phase === 'paused') hud.showPause(false);
    if (state.photoMode) setPhotoMode(false);
    state.cineTimer = 0;
    state.cameraMode = 'chase';
    hud.setCamUI(CAM_LABELS.chase);
    // 模式判定：显式 mode 优先；重开沿用当前局模式；否则 URL ?mode=long 可把默认开始按钮切成长局
    const long = mode === 'long' ? true : mode === 'short' ? false : (restart ? !!sim.state.long : params.get('mode') === 'long');
    // 长局让主角补光恒常驻（灯光数恒定，避免晴/雨章切换重编译）；经典线恢复按预设开关以降低着色开销
    if (world && world.heroSpot) world.heroSpot.userData.alwaysVisible = !!long;
    state.monoPlayed = new Set();
    state.passerPlayed = new Set();
    state.legVoiceAt = performance.now();
    if (long) {
      // 全程线：强制夏天/白天/晴、时钟 15:30 起步（6 趟走完自然到入夜；不受开始页上次气候选择影响）
      const selLong = { season: 'summer', time: 'day', weather: 'clear' };
      state.weather = 'climate';
      state.legacyKey = null;
      state.selection = selLong;
      applyClimateSelection(selLong, { immediate: true, syncClock: true });
      sim.reset({
        long: true,
        weather: 'climate',
        climateRule: state.climateRule,
        climateCtx: state.climateMeta ? climateContext(state.climateMeta) : undefined,
        clockSec: TIMES.day.clock
      });
      sim.start();
    } else {
      const isCombo = state.weather === 'climate';
      const selForRun = state.selection || { season: 'summer', time: 'day', weather: 'clear' };
      if (isCombo) state.selection = selForRun;
      sim.reset({
        long: false,
        weather: state.weather,
        climateRule: isCombo ? state.climateRule : undefined,
        climateCtx: isCombo && state.climateMeta ? climateContext(state.climateMeta) : undefined,
        clockSec: isCombo ? TIMES[selForRun.time].clock : (state.clockStart ?? undefined)
      });
      state.weather = sim.state.weather;
      if (state.weather === 'climate') {
        applyClimateSelection(selForRun, { immediate: true, syncClock: true });
      } else {
        if (state.weather === 'dusk-to-night') lastTimeBlend = -1;
        applyPreset(state.weather);
        hud.setWeatherUI(state.weather);
      }
      sim.start();
    }
    audio.setSection(audioSectionNow());
    state.phase = 'playing'; state.paused = false;
    lastTimeBlend = -1;
    hud.hideEvent();
    hud.setShopPrompt(null);
    if (long) {
      if (hud.showChapter) hud.showChapter(LONG_LEGS[0], 1, LONG_LAPS);
      // 第 1 段定制对白（阿婆 · 中/粤/英 + 口型立绘）放到首个长局画面渲染完成后再起播：
      // 切入长局时点亮主角路灯会让材质重新编译，慢机首帧可能阻塞数秒，先播会被直接掐掉
      state.pendingStory = 1;
    } else {
      state.pendingStory = 0;
      stopDialogue();
      if (hud.hideChapter) hud.hideChapter();
    }
    if (longWorld) longWorld.setDistrict(long ? 1 : 0);
    if (routeMap) routeMap.update(sim.state);
    hud.showPlaying();
    if (state.weather !== 'climate') hud.setWeatherUI(state.weather);
    resetCamera();
    bumpReflection(70);
    lastT = performance.now();
    try { if (document.activeElement && document.activeElement.blur) document.activeElement.blur(); } catch (e) {}
    queueOnboarding();
    armKeysFade();
    window.__play && (window.__play.ready = true);
  }

  // ---------- 输入边沿 ----------
  function handleEdges() {
    if (input.consume('photo')) {
      audio.uiClick();
      if (state.photoMode) setPhotoMode(false);
      else if (state.phase === 'playing' && !state.paused) setPhotoMode(true);
    }
    if (state.photoMode) {
      if (input.consume('capture')) photoCapture();
      if (input.consume('pause')) setPhotoMode(false);
      // 拍照时吞掉其余边沿，避免误触发游戏操作
      for (const k of ['camera', 'mute', 'horn', 'interact', 'cinematic', 'batterySwap']) input.consume(k);
      input.consume('choice');
      return;
    }
    if (input.consume('camera')) { cycleCamera(); audio.uiClick(); }
    if (input.consume('cinematic')) { if (nextCinematic()) audio.uiClick(); }
    if (input.consume('pause')) {
      if (state.phase === 'playing' || state.phase === 'paused') togglePause();
    }
    if (input.consume('mute')) { const m = audio.toggleMute(); hud.setMuteUI(m); audio.uiClick(); }
    if (input.consume('horn')) { audio.horn(); cam.shake = Math.min(cam.shake + 0.12, 0.4); }
    if (input.consume('interact')) { if (state.phase === 'playing') { if (sim.shopChoice) { audio.uiConfirm(); sim.chooseShop(0); } else { const r = sim.interact(); if (!r || !r.ok) audio.uiClick(); } } }
    if (input.consume('batterySwap')) { if (state.phase === 'playing') { const r = sim.swapBattery(); if (r && r.ok && sim.shopChoice) hud.showShop(sim.shopChoice, sim.state.battery); audio[r && r.ok ? 'uiConfirm' : 'uiClick'](); } }
    const choice = input.consume('choice');
    if (shopPauseKey()) { /* Esc 关闭店铺面板 */ }
    else if (choice && sim.shopChoice) { audio.uiConfirm(); sim.chooseShop(choice - 1); }
    else if (choice && sim.activeEvent) { audio.uiConfirm(); sim.choose(choice - 1); }
    else if (choice && sim.banner && !sim.shopChoice && state.phase === 'playing' && !state.paused && !state.photoMode) {
      applyMicroFeedback(sim.offerMicroResponse(choice - 1));
    }
  }

  function applyMicroFeedback(r) {
    if (!r) return;
    const isHorn = (r.action && r.action.indexOf('鸣笛') >= 0) || /horn/i.test(r.sfxFeedback || '');
    if (isHorn) audio.horn(); else audio.uiConfirm();
    hud.toast(r.text, 'info', 2400);
  }

  // ---------- 固定步长循环 ----------
  let lastT = performance.now();
  let lastWarnToast = 0, lastWarnKey = '';
  let onboardTimers = [];
  function computeRuleWarn(st, sec, kmh) {
    if (st.wrongWayTime > 0.45) return { key: 'wrongway', text: '逆行 · 请立即掉头', kind: 'bad' };
    if (st.offLaneTime > 0.5) return { key: 'offlane', text: '驶入机动车道 · 靠右回到非机动车道', kind: 'warn' };
    if (kmh > sec.limitKmh + 1.2) return { key: 'speed-' + sec.id, text: `超速 · ${sec.id} 限速 ${sec.limitKmh} km/h（当前 ${Math.round(kmh)}）`, kind: 'warn' };
    return { key: '', text: '', kind: 'warn' };
  }
  // 新手引导（迭代 2 / PS-R-04）：按场景触发（起跑后 / 进入 S2 限速段 / 首次靠近店铺），被事件打断会保留待弹；支持「暂停→新手提示」重看
  function queueOnboarding() {
    let seen = false;
    try { seen = !!localStorage.getItem('szdq_onboard_v2'); } catch (e) { /* 隐私模式：每局提示一次 */ }
    state.onboard = seen ? { done: true, base: true, section: true, shop: true, speed: true } : { done: false, base: false, section: false, shop: false, speed: false };
  }
  function armKeysFade() {
    if (state.keysTimer) clearTimeout(state.keysTimer);
    document.body.classList.remove('keys-faded');
    state.keysTimer = setTimeout(() => { if (state.phase === 'playing' && !state.paused && !state.photoMode) document.body.classList.add('keys-faded'); }, 12000);
  }
  function updateOnboarding() {
    const ob = state.onboard;
    if (!ob || ob.done) return;
    const st = sim.state;
    if (state.phase !== 'playing' || state.paused || state.photoMode) return;
    if (sim.activeEvent || sim.banner) return; // 等事件结束再弹（不丢提示）
    if (sim.shopChoice) return;
    const fire = (key, text) => { ob[key] = true; hud.toast(text, 'info', 3200); };
    if (!ob.base && st.rideSec > 1.5) { fire('base', '靠右走非机动车道 · 别上机动车道、别逆行'); return; }
    if (!ob.section && st.z <= -60) { fire('section', '进入 S2 商务区辅道：限速 25 km/h，注意左侧来车'); return; }
    if (!ob.shop && st.shopPrompt) { fire('shop', '路边店铺：减速到 8 km/h 以下，按 E 打开菜单，可以买也可以只看不买'); return; }
    if (!ob.speed && st.rideSec > 8 && st.speed * 3.6 > 18) { fire('speed', '按左上角限速骑行：S1 / S5 限速 10，S2 / S3 限速 25'); return; }
    if (ob.base && ob.section && ob.shop && ob.speed) { ob.done = true; try { localStorage.setItem('szdq_onboard_v2', '1'); } catch (e) {} }
  }
  function shopPauseKey() {
    // 店铺面板打开时 Esc 先关面板；返回 true 表示已消费
    if (!sim.shopChoice) return false;
    if (input.consume('pause')) { audio.uiBack(); sim.cancelShop(); return true; }
    return false;
  }
  let acc = 0, worldTime = 0, frameNo = 0;
  let fpsAcc = 0, fpsCount = 0, statAcc = 0;
  const frames = { calls: 0, tris: 0, fps: 0 };
  // 自动降档（2026-12-20，替代真机摸底的第一道保险）：运行中帧率持续低于阈值 → 自动关闭最贵的 AO 并提示；
  // 阈值/持续时间可用 URL 参数覆盖（?autofps=40&autoqsec=2，低端设备模拟用），?autoq=0 可关闭
  const AUTO_FPS = Math.max(1, parseFloat(params.get('autofps') || '22') || 22);
  const AUTO_SEC = Math.max(0.5, parseFloat(params.get('autoqsec') || '5') || 5);
  let autoLowT = 0;
  function checkAutoQuality(statDt) {
    if (state.lite || params.get('autoq') === '0') { autoLowT = 0; return; }
    if (state.phase !== 'playing' || state.paused || state.photoMode || !state.features.ao) { autoLowT = 0; return; }
    if (state.fps > 0 && state.fps < AUTO_FPS) {
      autoLowT += statDt;
      if (autoLowT >= AUTO_SEC) {
        state.features.ao = false; gtaoPass.enabled = false; hud.setQualityUI(false);
        state.autoDegraded = true; state.autoDegradedAt = +(worldTime || 0).toFixed(1); state.autoDegradedFps = +state.fps.toFixed(1); autoLowT = 0;
        hud.toast('帧率偏低，已自动关闭环境光遮蔽（画质）', 'warn', 2600);
      }
    } else autoLowT = 0;
  }

  function stepSim(dt) {
    acc += dt;
    let steps = 0;
    while (acc >= FIXED_DT && steps < 6) {
      acc -= FIXED_DT; steps++;
      if (state.phase === 'playing' && !state.photoMode) {
        const inp = input.state;
        sim.step(FIXED_DT, { throttle: inp.throttle, brake: inp.brake, steer: inp.steer });
      }
    }
    if (steps === 6) acc = 0;
  }

  function checkCollisions() {
    if (!state.collisions) return;
    const st = sim.state;
    if (st.phase !== 'riding' || state.photoMode) return;
    for (const a of traffic.items) {
      if (Math.abs(a.x - st.x) < 0.55 && Math.abs(a.z - st.z) < 1.05) {
        if (sim.crash('bike')) return;
      }
    }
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
    // Antony 蒙皮骑手：每帧解析 IK（手→车把、脚→踏板）+ 躯干呼吸/转向微动
    if (world.hero.userData.heroRider) {
      world.hero.userData.heroRider.pose(worldTime, Math.min(1, (st.speed || 0) / 9.2), st.lean || 0, (input.state && input.state.steer) || 0);
    }
    // 第一人称：隐藏烟灰风挡与骑手身体（避免穿模糊镜头），只留车把、手机仪表与前叉；其他视角恢复
    // 2026-12-19 录屏审查 W-05：S4 步行街推行（st.pushing）时坐姿骑手隐藏，改显示站在车左侧扶把的步行者，并按轮角摆动双腿/左臂
    const u = world.hero.userData;
    const firstPerson = state.cameraMode === 'first';
    const pushing = !!st.pushing;
    if (u.shield) u.shield.visible = !firstPerson;
    if (u.rider) u.rider.visible = !firstPerson && !pushing;
    if (u.walker) {
      const showWalk = pushing && !firstPerson;
      u.walker.visible = showWalk;
      if (showWalk && u.walkParts) {
        const ph = (st.wheelAngle || 0) * 1.35;
        const { armL, legL, legR } = u.walkParts;
        legL.hip.rotation.x = Math.sin(ph) * 0.52; legR.hip.rotation.x = -Math.sin(ph) * 0.52;
        legL.knee.rotation.x = -0.85 * Math.max(0, -Math.sin(ph + 0.5)); legR.knee.rotation.x = -0.85 * Math.max(0, Math.sin(ph + 0.5));
        armL.rotation.x = -0.33 * Math.sin(ph);
        u.walker.position.y = 0.022 * Math.abs(Math.cos(ph));
        u.walker.rotation.x = -0.07;
      }
    }
    if (u.mirrors) u.mirrors.forEach(m => { m.visible = !firstPerson; });
    if (u.screen) u.screen.visible = !firstPerson;
    if (typeof dashPlane !== 'undefined') { dashPlane.visible = !firstPerson; dashHousing.visible = !firstPerson; }
  }

  function audioSectionNow() {
    const s = sim.state;
    if (!s.long) return s.section;
    // 长局传街区规则分区 id（D2/D3a/D3b…），供 audio.js 做 D2–D6 专属环境声权重映射
    const z = sectionAt(s.z, true);
    return z.id || z.pool || s.section;
  }

  // 长局自动语音调度（2026-12-21）：每段开场剧情播完后自动接主角独白（mono-d{k}）；
  // 骑到华强北雨棚街 / 沙尾夜市附近各自动播一次街坊吆喝（passer-d3/d5）。遇到事件卡/店铺面板/其他对白时让路，不抢话。
  function maybeDistrictVoices() {
    if (state.pendingStory) return;
    if (state.phase !== 'playing' || state.paused || state.photoMode) return;
    const st = sim.state;
    if (!st || !st.long) return;
    if (st.z <= LONG_END_Z + 15) return;
    const vs = getVoiceState();
    if (vs.speaking) return;
    if (sim.activeEvent || sim.banner || sim.shopChoice) return;
    if (!state.monoPlayed) state.monoPlayed = new Set();
    if (!state.passerPlayed) state.passerPlayed = new Set();
    const now = performance.now();
    const leg = Math.max(1, Math.min(LONG_LAPS, st.leg || 1));
    if (!state.monoPlayed.has(leg) && now - (state.legVoiceAt || 0) >= 2500) {
      if (playDialogue('mono-d' + leg, { kind: 'mono', stage: leg })) { state.monoPlayed.add(leg); return; }
    }
    if (leg === 3 && !state.passerPlayed.has('d3') && st.z <= -2210 && st.z > -2710) {
      if (playDialogue('passer-d3', { kind: 'passer', stage: 3 })) { state.passerPlayed.add('d3'); return; }
    }
    if (leg === 5 && !state.passerPlayed.has('d5') && st.z <= -3980 && st.z > -4560) {
      if (playDialogue('passer-d5', { kind: 'passer', stage: 5 })) { state.passerPlayed.add('d5'); return; }
    }
  }

  // 长局 D2–D6 预热（2026-12-21）：首帧之后分帧编译各街区 program、上传纹理，避免第一次切入街区时掉帧。
  const warmQueue = longWorld ? [2, 3, 4, 5, 6] : [];
  let warmTimer = null;
  // 预热按长局实际可见光源计数（街区 4 点光 + 基础 13 = 17 恒定）
  // 同时预热 sun.castShadow × heroSpot.visible 组合，覆盖晴/阴/雨/雷暴/台风前各章光照 variant；
  // extras 覆盖长局仍可见的共享对象（主角/雨披、车、地坪、街景道具、气候粒子/雨），避免晴天→雨天首次显形重编译
  let classicLayerShown = true;
  function longWarmExtras() {
    const ex = [world.hero, world.car, world.rain && world.rain.mesh, world.ripples && world.ripples.mesh];
    for (const name of ['long-ground-slab', 'ground-slab']) { const o = scene.getObjectByName(name); if (o) ex.push(o); }
    if (streetDressing && streetDressing.root) ex.push(streetDressing.root);
    if (climateFx && climateFx.meshes) for (const m of climateFx.meshes) if (m) ex.push(m);
    return ex.filter(Boolean);
  }
  function longWarmOpts() { return { sun: world.sun || null, heroSpot: world.heroSpot || null, extras: longWarmExtras() }; }
  function prewarmLongStep() {
    warmTimer = null;
    if (!longWorld || !warmQueue.length) return null;
    const k = warmQueue.shift();
    let rec = null;
    try { rec = longWorld.prewarm(k, renderer, camera, scene, longWarmOpts()); } catch (e) { console.warn('longWorld prewarm failed', e); }
    if (rec) console.log(`[warm] D${rec.district} ${rec.ms}ms tex=${rec.textures} prog=${rec.programs}`);
    if (warmQueue.length) warmTimer = setTimeout(prewarmLongStep, 120);
    return rec;
  }
  function scheduleLongWarm() {
    if (!longWorld || warmTimer || !warmQueue.length) return;
    // 2026-12-21：首帧后先让第 1 段剧情语音播完（约 8–10 s）再开始分帧预热，避免慢机/软件渲染编译阻塞把开场对白掐断
    warmTimer = setTimeout(prewarmLongStep, 9000);
  }
  function prewarmLongNow() {
    if (warmTimer) { clearTimeout(warmTimer); warmTimer = null; }
    const out = [];
    while (longWorld && warmQueue.length) {
      const k = warmQueue.shift();
      try { const rec = longWorld.prewarm(k, renderer, camera, scene, longWarmOpts()); if (rec) out.push(rec); } catch (e) { console.warn('longWorld prewarm failed', e); }
    }
    return out;
  }

  function renderFrame(dt, doRender = true) {
    const simRunning = state.phase === 'playing' && !state.paused && !state.photoMode;
    const vdt = state.phase === 'paused' ? 0 : dt;
    worldTime += vdt;
    gtaoPass._renderGBuffer = state.paused || (frameNo++ % 2 === 0);
    syncHero();
    updateCamera(vdt || 0.016);
    if (state.phase === 'playing' || state.phase === 'paused') {
      if (state.transition.active) updateClimateTransition(vdt);
      if (state.weather === 'dusk-to-night' && sim.state.weather === 'dusk-to-night') applyTimeOfDay(false);
    }
    const wxShort = state.climateMeta ? (state.climateMeta.short || '') : (WEATHER_LABELS[sim.state.weather] || '').slice(0, 4);
    drawDash(sim.state, wxShort);
    const forceRefl = forceReflFrames > 0;
    if (forceRefl) forceReflFrames--;
    const viewState = { paused: state.phase === 'paused' || state.photoMode || forceRefl, playMode: true };
    world.update(vdt, worldTime, camera, viewState);
    // 长局模式：切换 5.6 km 连续街区世界、天空/阴影跟随、隐藏经典段车流行人
    const stScene = sim.state;
    const visDistrict = stScene.long ? longDistrictAt(stScene.z).leg : 0;
    const isClassicLayer = visDistrict <= 1;
    if (longWorld) {
      longWorld.setDistrict(visDistrict);
      longWorld.update(vdt, worldTime, camera, stScene);
      if (isClassicLayer !== classicLayerShown) {
        for (const e of classicHideable) e.root.visible = isClassicLayer ? e.base : false;
        classicLayerShown = isClassicLayer;
      }
    }
    if (sections && sections.root) sections.root.visible = isClassicLayer;
    if (sections) sections.update(vdt, worldTime, camera, stScene);
    if (world.sky && world.sky.mesh) world.sky.mesh.position.set(camera.position.x, 0, camera.position.z);
    if (stScene.long && visDistrict > 1 && state.currentPreset && state.currentPreset.sun) {
      const sd = state.currentPreset.sun.dir || [0.4, 0.7, 0.4];
      const sl = Math.hypot(sd[0], sd[1], sd[2]) || 1;
      world.sun.position.set(stScene.x + (sd[0] / sl) * 70, (sd[1] / sl) * 70 + 20, stScene.z + (sd[2] / sl) * 70 - 20);
      world.sun.target.position.set(stScene.x, 0, stScene.z - 10);
      world.sun.target.updateMatrixWorld();
    }
    if (world.car) world.car.visible = stScene.long ? true : (isClassicLayer && stScene.z > -655); // 长局保持车灯 SpotLight 常驻，避免进入 D2 时灯光数量变化触发全场景重编译
    if (traffic.setVisible) traffic.setVisible(isClassicLayer);
    if (pedestrians.setVisible) pedestrians.setVisible(isClassicLayer);
    // 气候粒子（春花瓣/夏浮尘/秋落叶/台风碎屑）+ 随机闪电 + 彩虹
    const metaFx = state.climateMeta || { season: 'summer', time: 'day', weather: 'clear' };
    const fxRes = climateFx.update(vdt, worldTime, camera, {
      season: metaFx.season || 'summer', time: metaFx.time || 'day', condition: metaFx.weather || 'clear',
      wind: (state.currentPreset && state.currentPreset.wind) || metaFx.wind || 0,
      lightning: !!metaFx.lightning, paused: state.phase === 'paused' || state.photoMode, active: state.phase !== 'paused'
    });
    if (fxRes.lightning && !state.reducedMotion) triggerLightning();
    if (state.reducedMotion) lightningLight.intensity = 0;
    else if (state.lightningPulse > 0) {
      if (!state.lightningHold) state.lightningPulse = Math.max(0, state.lightningPulse - vdt);
      lightningLight.intensity = state.lightningHold ? 85 * state.lightningHold : Math.pow(state.lightningPulse / 0.42, 2) * 85;
    } else lightningLight.intensity = 0;
    if (state.phase !== 'paused' && isClassicLayer) traffic.update(vdt, sim.state);
    if (state.phase !== 'paused' && isClassicLayer) pedestrians.update(vdt, sim.state.z, worldTime, sim.currentWeatherRule().rainAmount || 0);
    // 街景道具变体（全程线第 4 趟起夜市摊、第 6 趟台风备防；短线/菜单只有常驻家具）
    streetDressing.update(vdt, worldTime, {
      long: !!sim.state.long, leg: sim.state.leg,
      condition: (state.climateMeta && state.climateMeta.weather) || (state.weather !== 'climate' ? state.weather : 'clear'),
      clockSec: sim.state.clockSec
    });
    // 主角动态细节：雨披 / 车轮水雾 / 刹车灯 / 暗天车灯（可见闪电由 triggerLightning → strikeBolt 驱动）
    {
      const pcur = state.currentPreset || {};
      const condNow = state.climateMeta ? state.climateMeta.weather : (WEATHER_RULES[sim.state.weather] ? sim.state.weather : 'clear');
      const tkNow = state.climateMeta ? state.climateMeta.time : null;
      const darkNow = tkNow === 'night' || tkNow === 'late' || tkNow === 'blue' || state.legacyKey === 'night-rain' || condNow === 'storm' || condNow === 'thunder' || condNow === 'typhoon';
      heroFx.update(vdt, worldTime, {
        rain: sim.currentWeatherRule().rainAmount || pcur.rain || 0, wetness: pcur.wetness || 0, speed: sim.state.speed,
        braking: !!(input.state && input.state.brake > 0.05), pushing: !!sim.state.pushing, firstPerson: state.cameraMode === 'first',
        dark: darkNow, reducedMotion: state.reducedMotion, hold: state.lightningHold
      });
    }
    if (simRunning) checkCollisions();
    eventStaging.update(vdt, {
      activeEventId: sim.activeEvent ? sim.activeEvent.id : null,
      riderZ: sim.state.z, riderX: sim.state.x,
      visible: state.phase === 'playing' || state.phase === 'paused'
    });

    const st = sim.state;
    if (state.phase === 'playing' || state.phase === 'paused') {
      hud.update(st, sim.currentWeatherRule());
      let shopPos = null; lastShopAnchor = null;
      if (st.shopPrompt) {
        try {
          // 气泡锚定到店铺门头上方（而非路中央/车尾），并记录投影原始点供自检
          const sx = st.shopPrompt.side === 'L' ? -6.2 : 6.2;
          _v.set(sx, 3.05, st.shopPrompt.z).project(camera);
          if (_v.z < 1 && isFinite(_v.x) && isFinite(_v.y)) {
            const rawX = (_v.x * 0.5 + 0.5) * window.innerWidth, rawY = (-_v.y * 0.5 + 0.5) * window.innerHeight;
            shopPos = { x: Math.max(160, Math.min(window.innerWidth - 160, rawX)), y: Math.max(76, Math.min(window.innerHeight - 150, rawY)), rawX: Math.round(rawX), rawY: Math.round(rawY), clamped: rawX !== Math.max(160, Math.min(window.innerWidth - 160, rawX)) || rawY !== Math.max(76, Math.min(window.innerHeight - 150, rawY)), spot: st.shopPrompt.id };
            lastShopAnchor = shopPos;
          }
        } catch (e) {}
      }
      hud.setShopPrompt(state.phase === 'playing' && !state.photoMode && !sim.shopChoice ? st.shopPrompt : null, shopPos);
      // 门头高亮：只在当前模式对应店铺集合里显示；当前可进店脉动，已购常亮弱光（长局 7 家沿 5.6 km 分布）
      {
        let any = false;
        for (const grp of shopHighlights.values()) {
          const id = grp.userData.spot, zz = grp.userData.z;
          const inMode = st.long ? LONG_SHOPS.some(s => s.id === id && s.z === zz) : SHOP_SPOTS.some(s => s.id === id && s.z === zz);
          const cur = inMode && !!(st.shopPrompt && st.shopPrompt.id === id);
          const vis = inMode && (st.shopsVisited || []).includes(id);
          grp.visible = !!(cur || vis);
          if (grp.visible) any = true;
        }
        shopHlMat.opacity = state.reducedMotion ? 0.8 : (0.58 + Math.sin(performance.now() / 210) * 0.3);
        shopHlMat.visible = any;
      }
      try {
        const marks = [];
        const activeList = activeShops(st);
        for (const id of (st.shopsVisited || [])) {
          const sp = activeList.find(s => s.id === id); if (!sp) continue;
          _v.set(sp.side === 'L' ? -6.2 : 6.2, 2.3, sp.z).project(camera);
          if (_v.z < 1 && Math.abs(_v.x) < 1.15 && Math.abs(_v.y) < 1.15) marks.push({ id, name: sp.name, x: Math.round((_v.x * 0.5 + 0.5) * window.innerWidth), y: Math.round((-_v.y * 0.5 + 0.5) * window.innerHeight) });
        }
        hud.setShopMarks(marks);
      } catch (e) {}
      if (sim.activeEvent) hud.renderActiveEvent(sim.activeEvent);
      else if (sim.banner) hud.renderBannerEvent(sim.banner);
      else hud.hideEvent();
      // 规则预警（超速 / 逆行 / 驶入机动车道）
      const warn = state.phase === 'playing' && !state.photoMode ? computeRuleWarn(st, sectionAt(st.z, st.long), st.speed * 3.6) : { key: '', text: '', kind: 'warn' };
      if (routeMap) routeMap.update(st);
      hud.setRuleWarn(warn.text, warn.kind);
      if (warn.key && warn.key !== lastWarnKey && performance.now() - lastWarnToast > 5000 && !sim.activeEvent && !sim.banner) {
        lastWarnToast = performance.now(); lastWarnKey = warn.key; hud.toast(warn.text, warn.kind, 2000);
      }
      if (!warn.key) lastWarnKey = '';
      updateOnboarding();
    }
    gradePass.uniforms.uTime.value = worldTime;
    if (!doRender) return;
    renderer.info.reset();
    if (state.lite) renderer.render(scene, camera);
    else composer.render(dt || 0.016);
    frames.calls = renderer.info.render.calls;
    frames.tris = renderer.info.render.triangles;
  }

  function loop(now) {
    const rawDt = Math.min(Math.max((now - lastT) / 1000, 0), 0.1);
    lastT = now;
    const dt = Math.min(rawDt, 0.05);
    handleEdges();
    const inp = input.sample();
    if (state.phase === 'playing' && !state.photoMode) { stepSim(dt); maybeDistrictVoices(); }
    else acc = 0;
    renderFrame(dt, !state.lite);

    // 首帧完成后再起播第 1 段剧情语音，随后 9 s 再分帧预热其余街区
    if (state.pendingStory && state.phase === 'playing' && !state.paused && !state.photoMode) {
      const stg = state.pendingStory;
      state.pendingStory = 0;
      state.legVoiceAt = performance.now();
      playDialogue('story-d' + stg, { stage: stg });
      scheduleLongWarm();
    }

    if (state.phase === 'playing' && !state.photoMode) {
      const load = inp.throttle > 0.05 ? 1 : inp.brake > 0.05 ? 0 : 0.35;
      audio.update(sim.state.speed * 3.6, load, {
        throttle: inp.throttle, brake: inp.brake, steer: inp.steer,
        section: audioSectionNow(), pushing: sim.state.pushing,
        phase: 'playing', paused: false, photo: false,
        activeEventId: sim.activeEvent ? sim.activeEvent.id : (sim.banner ? sim.banner.id : null)
      });
    } else if (state.phase === 'playing' && state.photoMode) {
      audio.update(0, 0, { section: audioSectionNow(), pushing: sim.state.pushing, phase: 'playing', paused: false, photo: true, activeEventId: null });
    } else if (state.phase === 'paused') {
      audio.update(0, 0, { section: audioSectionNow(), pushing: sim.state.pushing, phase: 'playing', paused: true, photo: false, activeEventId: null });
    } else {
      audio.update(0, 0, { section: audioSectionNow(), phase: state.phase, activeEventId: null });
    }
    if (rawDt > 0) { fpsAcc += 1 / Math.max(rawDt, 0.0001); fpsCount++; }
    statAcc += rawDt;
    if (statAcc > 0.5) {
      const statDt = statAcc; statAcc = 0;
      frames.fps = state.fps = fpsCount ? fpsAcc / fpsCount : 0;
      fpsAcc = 0; fpsCount = 0;
      checkAutoQuality(statDt);
    }
    if (window.__play) window.__play._tick = (window.__play._tick || 0) + 1;
    requestAnimationFrame(loop);
  }

  // 初始化
  audio.setPhase('menu');
  if (state.weather === 'climate') {
    if (!state.selection) state.selection = { season: 'summer', time: 'day', weather: 'clear' };
    applyClimateSelection(state.selection, { immediate: true, syncClock: true });
  } else {
    applyLegacyState(state.weather);
    sim.setWeather(state.weather);
  }
  hud.setMuteUI(false);
  hud.setMusicUI(true);
  hud.setQualityUI(state.features.ao);
  hud.setCamUI(CAM_LABELS[state.cameraMode]);
  if (state.testMode) {
    hud.hideLoader();
    hud.showPlaying();
    sim.start();
    audio.setPhase('playing');
    audio.setSection(sim.state.section);
    state.phase = 'playing';
    resetCamera();
  } else {
    // 开局前先加载语音清单/口型包，保证玩家点「开始骑行」后第 1 段剧情立即可播（2026-12-21 修复：此前首播时清单未就绪会漏掉开场对白）
    try { await initVoice(); } catch (e) {}
    renderFrame(0.016);
    hud.hideLoader();
    hud.showStart();
  }
  lastT = performance.now();
  requestAnimationFrame(loop);

  // PWA：离线缓存（?nosw=1 关闭，自动化测试默认关闭以隔离缓存）
  if ('serviceWorker' in navigator && !params.has('nosw') && location.protocol.startsWith('http')) {
    navigator.serviceWorker.register('./sw.js').catch(() => {});
  }

  // ---------- 自动化 / 调试 API ----------
  window.__play = {
    ready: true,
    version: '0.9.0-web-rc1',
    start: (mode = null) => startRun(false, mode === 'long' ? 'long' : mode === 'short' ? 'short' : null),
    startLong: () => startRun(false, 'long'),
    restart: () => startRun(true),
    getModeInfo() {
      const st = sim.state;
      const dNow = st.long ? longDistrictAt(st.z) : { leg: 1 };
      return {
        long: !!st.long, continuous: !!st.long, leg: st.leg, district: st.district || 1, longDistrict: dNow.leg, legs: st.totalLegs || (st.long ? LONG_LAPS : 1), legsCompleted: st.legsCompleted || 0,
        totalDistance: st.totalDistance || ROUTE.length, distance: st.distance, clockScale: st.long ? LONG_CLOCK_SCALE : 1,
        homeDeadlineSec: st.long ? LONG_HOME_DEADLINE : 19.5 * 3600,
        routeStartZ: LONG_START_Z, routeEndZ: LONG_END_Z, districtLengthM: LONG_LEG_LENGTH, legLengthM: LONG_LEG_LENGTH,
        extLengthM: 0, extTotalM: 0, extZEnd: LONG_END_Z, ext: false, extM: 0,
        segment: routeSegmentForLeg(st.leg), segments: LONG_ROUTE_SEGMENTS, districts: LONG_DISTRICTS,
        section: sectionAt(st.z, st.long), sectionId: st.section,
        batterySwaps: st.batterySwaps || 0, legSplits: (st.legSplits || []).slice(), longWeathers: (st.longWeathers || []).slice(), longTimes: (st.longTimes || []).slice(),
        legBatteryBonus: LONG_LEG_BATTERY_BONUS, legStatusBonus: LONG_LEG_STATUS_BONUS,
        wishes: LONG_LEGS.map(l => ({ leg: l.leg, id: l.wish.id, title: l.wish.title, hint: l.wish.hint, kind: l.wish.kind })),
        wishesDone: (st.wishesDone || []).slice(), legWishes: (st.legWishes || []).map(w => ({ ...w })),
        shops: (st.long ? LONG_SHOPS : SHOP_SPOTS).map(s => ({ id: s.id, name: s.name, z: s.z, district: s.district || 1, side: s.side }))
      };
    },
    pause: () => togglePause(true),
    resume: () => togglePause(false),
    setWeather(w) { if (WEATHER_RULES[w]) sim.setWeather(w); },
    getWeather() { return { weather: state.weather, legacyKey: state.legacyKey, selection: state.selection ? { ...state.selection } : null, meta: state.climateMeta ? { ...state.climateMeta } : null }; },
    setClimate(partial = {}, immediate = true) {
      const base = state.selection || selectionFromLegacy(state.legacyKey || state.weather, sim.state.clockSec) || { season: 'summer', time: 'day', weather: 'clear' };
      const next = { ...base };
      if (partial && SEASONS[partial.season]) next.season = partial.season;
      if (partial && TIMES[partial.time]) next.time = partial.time;
      if (partial && CONDITIONS[partial.condition]) next.weather = partial.condition;
      if (partial && CONDITIONS[partial.weather]) next.weather = partial.weather;
      const meta = applyClimateSelection(next, { immediate, syncClock: !!(partial && partial.time) });
      return { selection: { ...state.selection }, meta: { ...meta } };
    },
    getClimate() {
      const p = state.currentPreset;
      return {
        weather: state.weather, legacyKey: state.legacyKey,
        selection: state.selection ? { ...state.selection } : null,
        meta: state.climateMeta ? { ...state.climateMeta } : null,
        transition: state.transition.active,
        current: p ? { exposure: +Number(p.exposure).toFixed(3), sun: +Number(p.sun && p.sun.intensity).toFixed(2), hemi: +Number(p.hemi && p.hemi.intensity).toFixed(2), rain: +Number(p.rain || 0).toFixed(3), wind: +Number(p.wind || 0).toFixed(2), wetness: +Number(p.wetness || 0).toFixed(2), reflect: +Number(p.reflectStrength || 0).toFixed(2), env: p.env, season: p.season || null, timeKey: p.timeKey || null, condition: p.condition || null, combo: !!p.combo } : null,
        fx: climateFx.state(),
        brakeMul: sim.currentWeatherRule().brakeMul,
        lightningPulse: +state.lightningPulse.toFixed(3),
        foliage: state.foliageSeason || null
      };
    },
    lightning(hold = false) { triggerLightning(hold); return true; },
    clearLightning() { state.lightningHold = 0; state.lightningPulse = 0; lightningLight.intensity = 0; return true; },
    rainbow(sec = 18) { climateFx.setRainbow(sec); return true; },
    climateEventEligible(id) { return eventMatchesClimate(id, climateContext(state.climateMeta)); },
    setCamera(mode) { if (CAM_LABELS[mode]) { state.cameraMode = mode; state.cineTimer = CINE_MODES.includes(mode) ? 3.0 : 0; hud.setCamUI(CAM_LABELS[mode]); bumpReflection(30); } },
    cinematic(kind) { return startCinematic(kind); },
    setInput(obj) { input.setVirtual(obj); },
    key(name, on) { input.key(name, on); },
    press(name) { input.press(name); },
    triggerEvent(id) { return sim.triggerEvent(id); },
    offerMicro(i) { return sim.offerMicroResponse(i); },
    setAutoEvents(v) { sim.setAutoEvents(v); },
    choose(i) { return sim.activeEvent ? sim.choose(i) : null; },
    getAppPhase() { return state.phase; },
    setInvuln(sec) { sim.state.invuln = Math.max(0, Number(sec) || 0); },
    teleport(z, x) {
      const st = sim.state;
      st.z = Number(z); if (x !== undefined) st.x = Number(x);
      st.invuln = Math.max(st.invuln, 0.9);
      if (st.long) {
        const d = longDistrictAt(st.z);
        st.district = d.leg; st.leg = d.leg;
        st.distance = Math.max(0, Math.min(LONG_TOTAL_LENGTH, ROUTE.startZ - st.z));
        const sec = sectionAt(st.z, true);
        st.section = sec.id; st.pushing = !!sec.push;
        if (!st.visitedSections.includes(sec.id)) st.visitedSections.push(sec.id);
      } else {
        sim.setSection(sectionAt(st.z, false).id, true);
      }
      st.shopPrompt = sim.findNearbyShop();
      if (longWorld) longWorld.setDistrict(st.long ? st.leg : 0);
      if (routeMap) routeMap.update(st);
      resetCamera(); bumpReflection(40);
    },
    previewLongClimate(d) { const ch = LONG_LEGS[Math.max(1, Math.min(LONG_LAPS, Number(d) || 1)) - 1]; const tk = timeOfDayAt(sim.state.clockSec); applyClimateSelection({ season: 'summer', time: tk, weather: ch.condition }, { immediate: true, syncClock: false }); return ch.condition; },
    getSections() { return { current: sim.state.section, visited: sim.state.visitedSections.slice(), pushing: sim.state.pushing, models: sections ? sections.modelStats : null, visible: sections ? Object.fromEntries(Object.entries(sections.groups).map(([k, g]) => [k, g.visible])) : null, counts: sections ? Object.fromEntries(Object.entries(sections.groups).map(([k, g]) => [k, g.children.length])) : null, rootParent: sections && sections.root.parent ? sections.root.parent.type : null, rootVisible: sections ? sections.root.visible : null }; },
    setSection(id) { sim.setSection(id); },
    setCollisions(v) { state.collisions = !!v; },
    setHeading(h) { sim.state.heading = Number(h); bumpReflection(30); },
    setSpeed(kmh) { sim.state.speed = Math.max(0, Math.min(cfg.maxSpeedKmh, Number(kmh) || 0)) / 3.6; },
    setClock(sec) { sim.state.clockSec = Number(sec) || 18 * 3600; lastTimeBlend = -1; },
    interact() { return sim.interact(); },
    chooseShop(i) { return sim.chooseShop(i); },
    cancelShop() { return sim.cancelShop(); },
    voiceReady: () => voiceReady(),
    voiceInfo() { return voiceInfo(); },
    getVoiceState() { return getVoiceState(); },
    voiceClips() { return voiceClips(); },
    playVoice(n, opts) { return playDialogue(n, opts || {}); },
    playDialogue(base, opts) { return playDialogue(base, opts || {}); },
    stopDialogue() { stopDialogue(); return true; },
    dismissTransient() { sim.clearTransient(); hud.hideEvent(); hud.hideShop(); audio.setActiveEvent(null); return true; },
    setAutoEvents(v) { sim.setAutoEvents(!!v); return !!v; },
    setVoiceLang(lang) { return setVoiceLang(lang); },
    getVoiceLang() { return getVoiceLang(); },
    cycleVoiceLang() { return cycleVoiceLang(); },
    getVoiceSettings() { return getVoiceSettings(); },
    setVoiceVolume(v) { return setVoiceVolume(v); },
    setSubtitles(on) { return setSubtitles(on); },
    longVoiceState() { return { monoPlayed: [...state.monoPlayed], passerPlayed: [...state.passerPlayed], legVoiceAt: state.legVoiceAt, activeBase: getVoiceState().base || null, speaking: !!getVoiceState().speaking }; },
    shopChoice() { return sim.shopChoice; },
    showHints() { try { localStorage.removeItem('szdq_onboard_v2'); } catch (e) {} queueOnboarding(); return true; },
    getFirstPerson() { const u = world.hero.userData; return { cameraMode: state.cameraMode, mirrorsVisible: !!(u.mirrors && u.mirrors.some(m => m.visible)), dashVisible: !!(dashPlane && dashPlane.visible), screenVisible: !!(u.screen && u.screen.visible), shieldVisible: !!(u.shield && u.shield.visible) }; },
    getOnboard() { return state.onboard ? { ...state.onboard } : null; },
    getReducedMotion() { return state.reducedMotion; },
    testFail(msg) { hud.fail(msg); return document.getElementById('loader-retry') ? getComputedStyle(document.getElementById('loader-retry')).display : ''; },
    crash(reason) { return sim.crash(reason); },
    finish() {
      const st = sim.state;
      if (st.long) { st.z = LONG_END_Z - 0.05; st.distance = LONG_TOTAL_LENGTH; st.district = LONG_LAPS; st.leg = LONG_LAPS; }
      else st.z = ROUTE.endZ - 0.05;
      sim.finish();
    },
    setPhoto(on) { return setPhotoMode(on); },
    photoOrbit(dx, dy) { return photoOrbit(dx, dy); },
    photoZoom(d) { return photoZoom(d); },
    photoCapture() { return photoCapture(); },
    renderNow() { renderFrame(0.016, true); return true; },
    // 体验代理专用确定性步进：按固定 1/60 s 推进一步物理（先采样虚拟输入）+ 镜头/出图，供自动化量化手感与镜头指标
    driveFrame() { const inp = input.sample(); sim.step(FIXED_DT, { throttle: inp.throttle, brake: inp.brake, steer: inp.steer }); renderFrame(FIXED_DT, true); return JSON.parse(JSON.stringify(sim.state)); },
    // 无渲染定步进（自动化长距离连续骑行验证）：每步推进固定 1/60 s 物理，可自动清掉弹出事件；结束补一帧渲染
    advanceSim(seconds, opts = {}) {
      const n = Math.max(1, Math.round((Number(seconds) || 1) / FIXED_DT));
      const thr = opts.throttle === undefined ? 1 : Number(opts.throttle);
      const brk = opts.brake === undefined ? 0 : Number(opts.brake);
      const str = opts.steer === undefined ? 0 : Number(opts.steer);
      for (let i = 0; i < n; i++) {
        if (opts.autoDismiss && (sim.activeEvent || sim.banner)) { sim.clearTransient(); hud.hideEvent(); audio.setActiveEvent(null); }
        sim.step(FIXED_DT, { throttle: thr, brake: brk, steer: str });
        if (sim.state.phase !== 'riding') break;
      }
      if (opts.render !== false) renderFrame(FIXED_DT, true);
      return JSON.parse(JSON.stringify(sim.state));
    },
    getLegLog() { return legLog.slice(); },
    photoState() { return { on: state.photoMode, ...state.photo, lastDataUrl: state.photo.lastDataUrl ? state.photo.lastDataUrl.length : 0 }; },
    musicToggle() { const on = audio.toggleMusic(); hud.setMusicUI(on); return on; },
    exportSaveCode: () => exportSaveCode(),
    importSaveCode: (code) => importSaveCode(code),
    getChronicle() { return loadBest().chronicle || []; },
    resetSave() { try { localStorage.removeItem(STORE_KEY); localStorage.removeItem(LEGACY_STORE_KEY); } catch (e) {} return true; },
    getState() { return JSON.parse(JSON.stringify(sim.state)); },
    swapBattery: () => sim.swapBattery(),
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
        weather: document.getElementById('weather-name').textContent,
        routePos: document.getElementById('route-pos').textContent,
        routeDest: document.getElementById('route-dest').textContent,
        routeZone: document.getElementById('route-zone') ? document.getElementById('route-zone').textContent : '',
        routeHint: document.getElementById('route-hint') ? document.getElementById('route-hint').textContent : '',
        pushOn: document.getElementById('push-badge') ? document.getElementById('push-badge').classList.contains('on') : false,
        section: audioSectionNow(), pushing: sim.state.pushing,
        eventVisible: !document.getElementById('event-banner').classList.contains('hidden'),
        eventTitle: document.getElementById('event-title').textContent,
        eventDesc: document.getElementById('event-desc').textContent,
        resultVisible: !document.getElementById('result-screen').classList.contains('hidden'),
        resultEnding: document.getElementById('result-ending').textContent,
        pauseVisible: !document.getElementById('pause-screen').classList.contains('hidden'),
        startVisible: !document.getElementById('start-screen').classList.contains('hidden'),
        photoVisible: !document.getElementById('photo-ui').classList.contains('hidden'),
        shopPromptVisible: !document.getElementById('shop-prompt').classList.contains('hidden'),
        shopPromptText: document.getElementById('shop-prompt').textContent,
        saveCode: document.getElementById('save-code').textContent,
        chronicleAll: document.getElementById('result-chronicle-all').textContent,
        ruleWarn: document.getElementById('rule-warn') ? document.getElementById('rule-warn').textContent : '',
        hudHidden: document.getElementById('hud').classList.contains('hidden'),
        bodyClass: document.body.className,
        chapterVisible: document.getElementById('chapter-card') ? !document.getElementById('chapter-card').classList.contains('hidden') : false,
        chapterTitle: document.getElementById('chapter-title') ? document.getElementById('chapter-title').textContent : '',
        chapterSub: document.getElementById('chapter-sub') ? document.getElementById('chapter-sub').textContent : '',
        chapterMeta: document.getElementById('chapter-meta') ? document.getElementById('chapter-meta').textContent : '',
        chapterWish: document.getElementById('chapter-wish') ? document.getElementById('chapter-wish').textContent : ''
      };
    },
    getCamera() { return { pos: camera.position.toArray(), fov: camera.fov, mode: state.cameraMode, cineTimer: state.cineTimer }; },
    stats() { return { fps: frames.fps, calls: frames.calls, tris: frames.tris, worldTime, renderer: glInfo, weather: state.weather, climate: state.climateMeta ? state.climateMeta.label : null, camera: state.cameraMode, phase: state.phase, ao: state.features.ao, autoDegraded: !!state.autoDegraded, autoDegradedAt: state.autoDegradedAt ?? null, autoDegradedFps: state.autoDegradedFps ?? null, photo: state.photoMode, lite: state.lite }; },
    // 自检用：同一浏览器会话内切换反射 RT 尺寸做 A/B，避免不同会话间的机器负载差异。
    debugReflectionSize(w, h) {
      const rt = world.road.reflector.getRenderTarget();
      rt.setSize(w | 0, h | 0);
      return { width: rt.width, height: rt.height };
    },
    audioState() { return audio.state(); },
    pedestriansInfo() { return pedestrians.info(); },
    streetDressingInfo() { return streetDressing.info(); },
    heroFxInfo() { return heroFx.info(); },
    eventStagingInfo() { return eventStaging.info(); },
    heroModelInfo() {
      const u = world.hero.userData;
      const rd = u.heroRider;
      const out = { glb: !!rd, fallbackProcedural: !rd, tris: 0, skinned: 0, bones: 0, helmetAttached: false, helmetParent: u.helmetRig && u.helmetRig.parent ? (u.helmetRig.parent.name || u.helmetRig.parent.type) : null, ikError: null, joints: null };
      if (rd) {
        out.tris = rd.stats.tris; out.skinned = rd.stats.skinned; out.bones = rd.stats.bones;
        out.joints = rd.debugJoints();
        out.helmetAttached = !!(u.helmetRig && rd.bones && u.helmetRig.parent === rd.bones.head);
        const off = rd.holderOffset;
        // debugJoints 为 holder 局部坐标；换算回车体局部：x = -jx, y = jy + off.y, z = -jz + off.z
        const d = (j, t) => j ? +Math.hypot(-j[0] - t[0], j[1] + off.y - t[1], -j[2] + off.z - t[2]).toFixed(3) : null;
        out.ikError = { lHand: d(out.joints.lHand, [-0.30, 1.07, -0.39]), rHand: d(out.joints.rHand, [0.30, 1.07, -0.39]), lFoot: d(out.joints.lFoot, [-0.20, 0.445, -0.04]), rFoot: d(out.joints.rFoot, [0.20, 0.445, -0.04]) };
        out.holderOffset = { ...off };
      }
      let meshes = 0, tris = 0;
      world.hero.traverse(o => {
        if (!o.isMesh) return; meshes++;
        const idx = o.geometry && o.geometry.index;
        tris += idx ? idx.count / 3 : ((o.geometry && o.geometry.attributes && o.geometry.attributes.position) ? o.geometry.attributes.position.count / 3 : 0);
      });
      out.heroMeshes = meshes; out.heroTrisApprox = Math.round(tris);
      out.wheelMotor = !!(u.wheels && u.wheels[1] && u.wheels[1].children.length > 6);
      out.riderVisible = !!(u.rider && u.rider.visible);
      return out;
    },
    trafficInfo() { return traffic.info(); },
    // 2026-12-20 模型精度验收用：AI 车流实时位置（截图机位取景用，不改既有 traffic.info 结构）
    trafficSpots() { return traffic.items.map(a => ({ x: +a.x.toFixed(2), z: +a.z.toFixed(2), kind: a.kind, state: a.state, dir: a.dir })); },
    ecologyInfo() { const p = pedestrians.info(), t = traffic.info(); return { pedestrians: { count: p.count, archetypes: p.archetypes, states: p.states, drawCalls: p.drawCalls, parts: p.parts }, traffic: { count: t.count, states: t.states, kinds: t.kinds, wrongWay: t.wrongWay, overtakes: t.overtakes, pullovers: t.pullovers, yields: t.yields } }; },
    codexInfo() { return sim.codexInfo(); },
    worldInfo() { return { street: STREET, route: ROUTE, carZ: world.car ? world.car.position.z : null, buildings: world.stats.buildings, signs: world.stats.signs, traffic: traffic.items.length, pedestrians: pedestrians.items.length, shops: SHOP_SPOTS.length, longShops: LONG_SHOPS.length, longWorld: longWorld ? longWorld.info() : null }; },
    longWorldInfo() { return longWorld ? longWorld.info() : null; },
    prewarmLongWorld(k) {
      if (!longWorld) return null;
      if (k !== undefined) {
        const idx = warmQueue.indexOf(Number(k)); if (idx >= 0) warmQueue.splice(idx, 1);
        return longWorld.prewarm(Number(k), renderer, camera, scene, longWarmOpts());
      }
      return prewarmLongNow();
    },
    longWarmInfo() { return longWorld ? longWorld.info().warm : null; },
    lightCounts() {
      const out = {};
      scene.traverseVisible((o) => { if (o.isLight) { const key = `${o.type}|${o.parent && o.parent.name ? o.parent.name : '?'}`; out[key] = (out[key] || 0) + 1; } });
      return out;
    },
    glPrograms() {
      const ps = renderer.info.programs || [];
      const hash = (s) => { let h = 2166136261; for (let i = 0; i < s.length; i++) { h ^= s.charCodeAt(i); h = Math.imul(h, 16777619); } return (h >>> 0).toString(16); };
      return { count: ps.length, keys: ps.map(p => `${hash(String(p.cacheKey || ''))}:${String(p.cacheKey || '').length}`), raw: ps.map(p => String(p.cacheKey || '')) };
    },
    routeMapInfo() { return routeMap ? routeMap.info() : null; },
    routeMapToggle() { return routeMap ? routeMap.toggle() : false; },
    districtNow() { const st = sim.state; return { long: !!st.long, z: +st.z.toFixed(2), district: st.long ? longDistrictAt(st.z).leg : 0, longWorldCurrent: longWorld ? longWorld.current : 0, classicLayer: !st.long || longDistrictAt(st.z).leg <= 1, sectionsRootVisible: !!(sections && sections.root && sections.root.visible), trafficVisible: traffic.items.some(a => a.group && a.group.visible), skyZ: world.sky && world.sky.mesh ? +world.sky.mesh.position.z.toFixed(1) : null, sunTargetZ: world.sun && world.sun.target ? +world.sun.target.position.z.toFixed(1) : null }; },
    shopHighlightInfo() { const visible = []; for (const [key, grp] of shopHighlights) if (grp.visible) visible.push(key); return { visible, target: sim.state.shopPrompt ? sim.state.shopPrompt.id : null, visited: [...(sim.state.shopsVisited || [])], opacity: +shopHlMat.opacity.toFixed(2), visibleMat: shopHlMat.visible, count: shopHighlights.size }; },
    shopAnchorInfo() { const el = document.getElementById('shop-prompt'); return { anchor: lastShopAnchor ? { ...lastShopAnchor } : null, dataset: el ? { rawX: el.dataset.rawX || null, rawY: el.dataset.rawY || null, clamped: el.dataset.clamped || null } : null, rect: el ? (() => { const r = el.getBoundingClientRect(); return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, cx: (r.left + r.right) / 2 }; })() : null }; }
  };
}

main().catch(err => fail(err && err.stack ? err.stack : err));