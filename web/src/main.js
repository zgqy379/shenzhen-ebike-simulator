import * as THREE from 'three';
import { createWorld, ROAD } from './world.js';
import { createPlayer, createTraffic } from './vehicles.js';
import { createHud } from './hud.js';
import { loadParams, WEATHER_PRESETS } from './params.js';
import { createMotorAudio } from './audio.js';
import { createPanel } from './panel.js';

// 手感与场景参数：单一数据源在 src/params.js，默认值 = 需求 5.3 / 4.3 基准值，
// 可用 URL 查询串覆盖（?maxSpeed=30&weather=storm）。
const params = loadParams();

// 参考系契约：1 单位 = 1 米，前进方向 = -Z，地面 y = 0。
const app = document.getElementById('app');
const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
renderer.setSize(innerWidth, innerHeight);
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.05;
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
app.appendChild(renderer.domElement);

const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(60, innerWidth / innerHeight, 0.1, 420);

const world = createWorld(scene, renderer, params);
const player = createPlayer(scene, params);
const traffic = createTraffic(scene, params, 10);
const hud = createHud(params.values.batteryStart);
const audio = createMotorAudio();
const panel = createPanel(params, audio);

// ---------- 输入 ----------
const input = { throttle: false, brake: false, left: false, right: false };
const keyMap = {
  KeyW: 'throttle', ArrowUp: 'throttle',
  KeyS: 'brake', ArrowDown: 'brake',
  KeyA: 'left', ArrowLeft: 'left',
  KeyD: 'right', ArrowRight: 'right'
};
let audioStarted = false;
// 浏览器自动播放限制：首次用户输入后才创建 / 恢复 AudioContext。
// 之后每次输入都再试一次恢复：首次手势可能因样本加载耗时而过期，
// 只试一次的话 AudioContext 会永远停在 suspended（无声）。
function unlockAudio() {
  if (!audioStarted) {
    audioStarted = true;
    audio.start().then(updateAudioChip);
  } else {
    audio.resume().then(updateAudioChip);
  }
}
addEventListener('keydown', e => {
  unlockAudio();
  if (e.code === 'KeyM') { audio.toggleMute(); updateAudioChip(); return; }
  if (e.code === 'KeyP') { panel.toggle(); return; }
  const k = keyMap[e.code];
  if (k) { input[k] = true; e.preventDefault(); }
});
addEventListener('keyup', e => {
  const k = keyMap[e.code];
  if (k) { input[k] = false; e.preventDefault(); }
});
addEventListener('blur', () => { for (const k in input) input[k] = false; });
addEventListener('pointerdown', unlockAudio);

// ---------- 相机 ----------
const camPos = new THREE.Vector3(0, 2.1, 5.2);
const camLook = new THREE.Vector3(0, 1.1, -5);
const tmp = new THREE.Vector3();
function updateCamera(dt) {
  const s = player.state;
  const backX = Math.sin(s.heading), backZ = Math.cos(s.heading);
  tmp.set(s.x + backX * 4.8, 2.05, s.z + backZ * 4.8);
  camPos.lerp(tmp, 1 - Math.exp(-dt * 5));
  tmp.set(s.x - Math.sin(s.heading) * 6, 1.15, s.z - Math.cos(s.heading) * 6);
  camLook.lerp(tmp, 1 - Math.exp(-dt * 7));
  camera.position.copy(camPos);
  camera.lookAt(camLook);
  const norm = s.speed / params.derived.maxSpeedMs;
  camera.fov = THREE.MathUtils.damp(camera.fov, 60 + norm * 9, 4, dt);
  camera.updateProjectionMatrix();
  if (norm > 0.4) camera.position.y += Math.sin(performance.now() * 0.045) * 0.005 * norm;
}

// ---------- HUD 上下文（速度上限、天气、声音状态） ----------
const capLimitEl = document.getElementById('cap-limit');
const stageEl = document.getElementById('stage-text');
const audioChipEl = document.getElementById('audio-state');
if (capLimitEl) capLimitEl.textContent = String(params.values.maxSpeed);
if (stageEl) stageEl.textContent = WEATHER_PRESETS[params.weather].stage;
function updateAudioChip() {
  if (!audioChipEl) return;
  const a = audio.state();
  const txt = a.error ? `电机声：异常（${a.error}）`
    : !a.ready ? '电机声：未启动（按任意键启动）'
      : a.muted ? '电机声：静音（M 开启声音）'
        : a.playing ? `电机声：播放中（${a.freqHz.toFixed(0)} Hz · M 静音）`
          : `电机声：待启动（AudioContext ${a.contextState}）`;
  if (audioChipEl.textContent !== txt) audioChipEl.textContent = txt;
}

// ---------- 循环 ----------
const clock = new THREE.Clock();
let frames = 0, wrapCount = 0, panelTick = 0, fadeTimer = 0;
function tick() {
  const dt = Math.min(clock.getDelta(), 0.05);
  player.update(dt, input);
  const s = player.state;
  // 480 m 路段循环。场景两端之外没有继续生成景物，接缝不是逐像素无缝的，
  // 因此跨越时用一次很短的淡入淡出遮住跳变（不假装无缝）。
  if (s.z < -440 || s.z > 40) {
    s.z += s.z < -440 ? ROAD.length : -ROAD.length;
    wrapCount++;
    hud.setFade(true);
    // 必须清掉上一次的定时器：否则第二次跨越会被上一轮的定时器提前关掉遮罩
    clearTimeout(fadeTimer);
    fadeTimer = setTimeout(() => hud.setFade(false), 350);
  }
  traffic.update(dt, s);
  world.update(dt, s);
  updateCamera(dt);
  hud.update(s);
  // 电机声：速度 → 音高，负载（油门/滑行/刹车）→ 响度与音色
  const load = input.throttle ? 1 : input.brake ? 0 : 0.35;
  audio.update(s.speed * 3.6, load);
  renderer.render(scene, camera);
  frames++;
  // 首帧真的画出来之后才算就绪（自动检查等的是这个信号）
  if (window.__proto && !window.__proto.ready) window.__proto.ready = true;
  panelTick += dt;
  if (panelTick > 0.2) { panelTick = 0; updateAudioChip(); if (panel.visible()) panel.update(); }
}

renderer.setAnimationLoop(tick);

addEventListener('resize', () => {
  camera.aspect = innerWidth / innerHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(innerWidth, innerHeight);
});

// ---------- 自动检查用的只读接口 ----------
window.__proto = {
  ready: false,
  revision: THREE.REVISION,
  getState: () => ({ ...player.state }),
  setInput: (k, v) => { if (k in input) input[k] = !!v; },
  teleport: (z) => { player.state.z = z; player.state.speed = 0; player.state.heading = 0; },
  setTrafficVisible: (v) => { traffic.items.forEach(a => { a.group.visible = !!v; }); },
  aiInfo: () => traffic.items.map(a => ({ x: a.x, z: a.z, speed: a.speed })),
  wrapCount: () => wrapCount,
  fadeOn: () => document.getElementById('fade').classList.contains('on'),
  getHud: () => ({
    speed: document.getElementById('speed').textContent,
    distance: document.getElementById('distance').textContent,
    battery: document.getElementById('battery').textContent
  }),
  stats: () => ({ calls: renderer.info.render.calls, triangles: renderer.info.render.triangles, frames }),
  // 新增（不改动上面任何既有接口）
  getParams: () => ({
    values: { ...params.values },
    base: { ...params.base },
    explicit: { ...params.explicit },
    invalid: params.invalid.map(i => ({ ...i })),
    unknown: [...params.unknown],
    weather: params.weather,
    derived: { ...params.derived },
    url: location.search
  }),
  audioState: () => audio.state(),
  // 场景布局（建筑）：用于验证 480 m 循环的内容连续性
  buildingLayout: () => world.buildings()
};
// 就绪信号由主循环在首帧渲染后置位（见 tick）
