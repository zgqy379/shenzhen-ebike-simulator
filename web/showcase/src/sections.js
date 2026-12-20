// Web 成品线五段场景（S1 写字楼园区出口 / S2 商务区辅道 / S3 主干道三分离 / S4 电子市场步行街 / S5 城中村深巷）
// 只做程序化场景件 + 图生3D（SF3D）GLB 资产摆放；复用 showcase 的 three 与 vendor/jsm。
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { DRACOLoader } from 'three/addons/loaders/DRACOLoader.js';

// Draco 解码器（GLB 已经 gltf-transform draco 压缩，scooter 775KB→345KB，delivery_box 585KB→226KB）
let _draco = null;
export function getDracoLoader() {
  if (_draco) return _draco;
  _draco = new DRACOLoader();
  _draco.setDecoderPath(new URL('../vendor/jsm/libs/draco/', import.meta.url).href);
  return _draco;
}

export const SECTIONS_VISUAL = [
  { id: 'S1', zNear: 46, zFar: -60 },
  { id: 'S2', zNear: -60, zFar: -220 },
  { id: 'S3', zNear: -220, zFar: -520 },
  { id: 'S4', zNear: -520, zFar: -660 },
  { id: 'S5', zNear: -660, zFar: -758 }
];

const MODELS_BASE = new URL('../assets/models/', import.meta.url).href;
// 已成功生成的图生3D 资产（其余受 SF3D 匿名 ZeroGPU 日配额限制，待配额恢复后再补；未列入的用程序化兜底，避免 404）
export const SF3D_AVAILABLE = ['scooter'];

export async function loadGLTFModel(file, { aniso = 4, targetHeight = 1.2 } = {}) {
  const loader = new GLTFLoader();
  loader.setDRACOLoader(getDracoLoader());
  let gltf;
  try { gltf = await loader.loadAsync(MODELS_BASE + file); } catch (e) { return null; }
  const root = gltf.scene || gltf.scenes?.[0];
  if (!root) return null;
  root.updateMatrixWorld(true);
  root.traverse((o) => {
    if (!o.isMesh) return;
    o.castShadow = true; o.receiveShadow = true;
    const mats = Array.isArray(o.material) ? o.material : [o.material];
    for (const m of mats) {
      if (!m) continue;
      m.envMapIntensity = 0.85;
      if (m.map) m.map.anisotropy = aniso;
      if (m.normalMap) m.normalMap.anisotropy = aniso;
      if ('roughness' in m) m.roughness = Math.max(0.35, m.roughness ?? 0.8);
    }
  });
  const bb = new THREE.Box3().setFromObject(root);
  const size = bb.getSize(new THREE.Vector3());
  const h = Math.max(0.001, size.y);
  const s = targetHeight / h;
  root.scale.setScalar(s);
  root.updateMatrixWorld(true);
  const bb2 = new THREE.Box3().setFromObject(root);
  const c = bb2.getCenter(new THREE.Vector3());
  const wrapper = new THREE.Group();
  root.position.x -= c.x; root.position.z -= c.z; root.position.y -= bb2.min.y;
  wrapper.add(root);
  wrapper.userData.normalizedHeight = targetHeight;
  return wrapper;
}

function makeCanvasTex(w, h, draw, aniso = 4, repeat) {
  const cv = document.createElement('canvas');
  cv.width = w; cv.height = h;
  const g = cv.getContext('2d');
  draw(g, w, h);
  const t = new THREE.CanvasTexture(cv);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = aniso;
  if (repeat) { t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(repeat[0], repeat[1]); }
  return t;
}

// 2026-12-19 录屏审查 W-03：旧版握手楼外墙贴图是近黑底（#1b1d22）+ 平涂色块窗（#ffd58a / #0b0e14），夜里整面墙只剩黑墙和一排排彩色矩形。
// 新版：旧马赛克瓷砖外墙（暖灰/米黄/淡青混铺 + 水渍 + 落水管 + 楼层腰线）、铝框窗套与中挺、玻璃反光渐变，
// 亮灯窗用「暖光渐变 + 窗帘/室内剪影」而非平涂色，并返回独立的 emissiveMap 让窗光只落在窗内。
function makeFacadeTex(cols, rows, litRatio, aniso, seed = 1) {
  let s = seed;
  const rnd = () => { s = (s * 16807) % 2147483647; return s / 2147483647; };
  const W = 512, H = 512;
  const cv = document.createElement('canvas'); cv.width = W; cv.height = H;
  const g = cv.getContext('2d');
  const ev = document.createElement('canvas'); ev.width = W; ev.height = H;
  const ge = ev.getContext('2d');
  ge.fillStyle = '#000'; ge.fillRect(0, 0, W, H);
  // 外墙：旧瓷砖小格（暖灰/米黄/淡青灰混铺）
  g.fillStyle = '#8e8578'; g.fillRect(0, 0, W, H);
  for (let y = 0; y < H; y += 8) for (let x = 0; x < W; x += 16) {
    const v = rnd();
    g.fillStyle = v < 0.5 ? `rgba(168,157,140,${0.10 + rnd() * 0.12})` : v < 0.8 ? `rgba(108,101,92,${0.10 + rnd() * 0.12})` : `rgba(128,142,144,${0.08 + rnd() * 0.10})`;
    g.fillRect(x + (Math.fround(y / 8) % 2 ? 0 : 8), y, 16, 7);
  }
  // 雨水污渍（自楼层线向下拖）
  for (let i = 0; i < 30; i++) {
    const x = rnd() * W, y0 = rnd() * H * 0.6, len = 36 + rnd() * 130;
    const gr = g.createLinearGradient(0, y0, 0, y0 + len);
    gr.addColorStop(0, 'rgba(44,38,32,.30)'); gr.addColorStop(1, 'rgba(44,38,32,0)');
    g.fillStyle = gr; g.fillRect(x, y0, 2 + rnd() * 5, len);
  }
  // 落水管
  for (const px of [Math.round(W * 0.065), Math.round(W * 0.56)]) { g.fillStyle = '#686d73'; g.fillRect(px, 0, 5, H); g.fillStyle = 'rgba(26,28,30,.55)'; g.fillRect(px + 4, 0, 1.5, H); }
  const cw = W / cols, ch = H / rows;
  for (let r = 0; r < rows; r++) {
    g.fillStyle = 'rgba(50,44,38,.42)'; g.fillRect(0, r * ch, W, 3); // 楼层腰线
    for (let ci = 0; ci < cols; ci++) {
      const x = ci * cw, y = r * ch;
      const wx = x + cw * 0.2, wy = y + ch * 0.2, ww = cw * 0.6, wh = ch * 0.5;
      const lit = rnd() < litRatio;
      const tone = rnd();
      // 窗套 + 铝框 + 中挺
      g.fillStyle = '#2b2e33'; g.fillRect(wx - 4, wy - 4, ww + 8, wh + 8);
      g.fillStyle = '#b3b7bb'; g.fillRect(wx - 2, wy - 2, ww + 4, 2.2); g.fillRect(wx - 2, wy - 2, 2.2, wh + 4); g.fillRect(wx + ww - 0.2, wy - 2, 2.2, wh + 4); g.fillRect(wx - 2, wy + wh - 0.2, ww + 4, 2.2);
      g.fillStyle = '#8f9499'; g.fillRect(wx + ww * 0.5 - 1, wy, 2, wh);
      if (lit) {
        // 亮灯窗：暖光渐变 + 顶部窗帘 + 室内剪影（灯罩 / 电视 / 人影），不再是一块平涂黄
        const warm = tone < 0.62;
        const c0 = warm ? '#8a5a26' : '#3c5f7c', c1 = warm ? '#ffd28c' : '#bfe2ff';
        const gr = g.createLinearGradient(wx, wy, wx, wy + wh);
        gr.addColorStop(0, c0); gr.addColorStop(0.55, c1); gr.addColorStop(1, warm ? '#d99a4e' : '#8fb6d8');
        g.fillStyle = gr; g.fillRect(wx, wy, ww, wh);
        // 窗帘（左右两片，带褶皱明暗）
        const curtainH = wh * (0.32 + rnd() * 0.34);
        const cc = warm ? '#f4dcb4' : '#d9e6f2';
        for (const side of [0, 1]) {
          const cx0 = side ? wx + ww * 0.56 : wx, cww = ww * 0.44;
          g.fillStyle = cc; g.fillRect(cx0, wy, cww, curtainH);
          g.fillStyle = 'rgba(120,90,50,.22)';
          for (let k = 0; k < 4; k++) g.fillRect(cx0 + cww * (0.12 + k * 0.24), wy, 1.6, curtainH);
        }
        // 室内剪影
        if (tone < 0.3) { g.fillStyle = 'rgba(40,28,18,.72)'; g.beginPath(); g.arc(wx + ww * 0.3, wy + wh * 0.62, ww * 0.1, 0, 7); g.fill(); g.fillRect(wx + ww * 0.28, wy + wh * 0.62, ww * 0.04, wh * 0.3); } // 吊灯
        else if (tone < 0.5) { g.fillStyle = 'rgba(26,22,18,.78)'; g.fillRect(wx + ww * 0.62, wy + wh * 0.5, ww * 0.3, wh * 0.42); g.fillStyle = 'rgba(140,200,230,.5)'; g.fillRect(wx + ww * 0.65, wy + wh * 0.54, ww * 0.24, wh * 0.3); } // 电视
        else if (tone < 0.66) { g.fillStyle = 'rgba(34,26,20,.7)'; g.beginPath(); g.ellipse(wx + ww * 0.7, wy + wh * 0.74, ww * 0.115, wh * 0.25, 0, 0, 7); g.fill(); g.beginPath(); g.arc(wx + ww * 0.7, wy + wh * 0.46, ww * 0.085, 0, 7); g.fill(); } // 人影
        // 玻璃高光斜条
        g.fillStyle = 'rgba(255,255,255,.10)'; g.beginPath(); g.moveTo(wx + ww * 0.1, wy); g.lineTo(wx + ww * 0.32, wy); g.lineTo(wx + ww * 0.08, wy + wh); g.lineTo(wx - 0.0, wy + wh); g.fill();
        // 自发光贴图：同一形状的暖光/冷光
        const geGr = ge.createLinearGradient(wx, wy, wx, wy + wh);
        geGr.addColorStop(0, warm ? '#5a3410' : '#1c3348'); geGr.addColorStop(0.55, warm ? '#ffc070' : '#9ccbf0'); geGr.addColorStop(1, warm ? '#a8641e' : '#4a7aa8');
        ge.fillStyle = geGr; ge.fillRect(wx, wy, ww, wh);
        ge.fillStyle = warm ? 'rgba(20,12,4,.42)' : 'rgba(4,10,18,.42)';
        if (tone < 0.3) { ge.beginPath(); ge.arc(wx + ww * 0.3, wy + wh * 0.62, ww * 0.1, 0, 7); ge.fill(); ge.fillRect(wx + ww * 0.28, wy + wh * 0.62, ww * 0.04, wh * 0.3); }
        else if (tone < 0.5) { ge.fillRect(wx + ww * 0.62, wy + wh * 0.5, ww * 0.3, wh * 0.42); }
        else if (tone < 0.66) { ge.beginPath(); ge.ellipse(wx + ww * 0.7, wy + wh * 0.74, ww * 0.115, wh * 0.25, 0, 0, 7); ge.fill(); ge.beginPath(); ge.arc(wx + ww * 0.7, wy + wh * 0.46, ww * 0.085, 0, 7); ge.fill(); }
      } else {
        // 熄灯窗：冷灰蓝玻璃 + 斜向反光 + 半拉窗帘 / 百叶，远看是有层次的玻璃而不是黑洞
        const gr = g.createLinearGradient(wx, wy, wx + ww, wy + wh);
        const dark = tone < 0.5;
        gr.addColorStop(0, dark ? '#1d2833' : '#27384a'); gr.addColorStop(0.5, dark ? '#35485b' : '#4b657e'); gr.addColorStop(1, dark ? '#1a222c' : '#243240');
        g.fillStyle = gr; g.fillRect(wx, wy, ww, wh);
        g.fillStyle = 'rgba(190,215,235,.12)'; g.beginPath(); g.moveTo(wx + ww * 0.45, wy); g.lineTo(wx + ww * 0.72, wy); g.lineTo(wx + ww * 0.42, wy + wh); g.lineTo(wx + ww * 0.15, wy + wh); g.fill();
        if (tone > 0.55) { g.fillStyle = 'rgba(170,160,140,.42)'; g.fillRect(wx, wy, ww, wh * (0.2 + rnd() * 0.35)); } // 半拉窗帘
        else if (tone > 0.36) { g.strokeStyle = 'rgba(160,170,180,.3)'; g.lineWidth = 1.4; for (let k = 1; k < 6; k++) { g.beginPath(); g.moveTo(wx, wy + wh * k / 6); g.lineTo(wx + ww, wy + wh * k / 6); g.stroke(); } } // 百叶
      }
      // 不锈钢防盗网（部分窗，细竖杆 + 横杆）
      if (rnd() < 0.5) {
        g.strokeStyle = 'rgba(196,204,210,.55)'; g.lineWidth = 1.2;
        for (let k = 1; k < 6; k++) { g.beginPath(); g.moveTo(wx + ww * k / 6, wy); g.lineTo(wx + ww * k / 6, wy + wh); g.stroke(); }
        g.beginPath(); g.moveTo(wx, wy + wh * 0.5); g.lineTo(wx + ww, wy + wh * 0.5); g.stroke();
      }
      // 空调外机（画在窗下墙上，带支架与排水渍）
      if (rnd() < 0.34) {
        const ax = wx + ww * (rnd() < 0.5 ? 0.06 : 0.58), ay = wy + wh + 3, aw = ww * 0.36, ah = Math.max(9, wh * 0.26);
        g.fillStyle = 'rgba(40,36,32,.35)'; g.fillRect(ax + 2, ay + ah, aw - 4, 8);
        g.fillStyle = '#b9bec2'; g.fillRect(ax, ay, aw, ah);
        g.fillStyle = '#8e959b'; g.fillRect(ax + 2, ay + 2, aw * 0.42, ah - 4);
        g.strokeStyle = '#6f767c'; g.lineWidth = 1; g.beginPath(); g.arc(ax + aw * 0.23, ay + ah / 2, Math.min(aw * 0.18, ah * 0.36), 0, 7); g.stroke();
      }
      // 窗台下方滴水的锈渍
      if (rnd() < 0.4) { const gr = g.createLinearGradient(0, wy + wh + 4, 0, wy + wh + 26); gr.addColorStop(0, 'rgba(70,50,30,.35)'); gr.addColorStop(1, 'rgba(70,50,30,0)'); g.fillStyle = gr; g.fillRect(wx + ww * rnd(), wy + wh + 4, 3 + rnd() * 3, 22); }
    }
  }
  const map = new THREE.CanvasTexture(cv); map.colorSpace = THREE.SRGBColorSpace; map.wrapS = map.wrapT = THREE.RepeatWrapping; map.anisotropy = aniso;
  const emissiveMap = new THREE.CanvasTexture(ev); emissiveMap.colorSpace = THREE.SRGBColorSpace; emissiveMap.wrapS = emissiveMap.wrapT = THREE.RepeatWrapping; emissiveMap.anisotropy = aniso;
  return { map, emissiveMap };
}

function makeTileTex(aniso) {
  return makeCanvasTex(512, 512, (g, w, h) => {
    g.fillStyle = '#3a3d42'; g.fillRect(0, 0, w, h);
    const n = 8, tw = w / n, th = h / n;
    for (let r = 0; r < n; r++) for (let c = 0; c < n; c++) {
      const shade = 58 + ((r * 7 + c * 13) % 17);
      g.fillStyle = `rgb(${shade + 6},${shade + 4},${shade})`;
      if ((r + c) % 2 === 0) g.fillStyle = `rgb(${shade + 18},${shade + 14},${shade + 8})`;
      g.fillRect(c * tw + 1, r * th + 1, tw - 2, th - 2);
    }
    g.strokeStyle = 'rgba(20,20,22,.7)'; g.lineWidth = 2;
    for (let i = 0; i <= n; i++) { g.beginPath(); g.moveTo(i * tw, 0); g.lineTo(i * tw, h); g.stroke(); g.beginPath(); g.moveTo(0, i * th); g.lineTo(w, i * th); g.stroke(); }
  }, aniso, [6, 46]);
}

export async function buildSections(scene, { aniso = 4, street = null } = {}) {
  const root = new THREE.Group();
  root.name = 'sections';
  scene.add(root);
  const groups = {};
  for (const s of SECTIONS_VISUAL) {
    const g = new THREE.Group();
    g.name = `section-${s.id}`;
    g.userData.zNear = s.zNear; g.userData.zFar = s.zFar;
    root.add(g); groups[s.id] = g;
  }
  const mats = {
    concrete: new THREE.MeshStandardMaterial({ color: 0x7d8288, roughness: 0.92 }),
    concreteDark: new THREE.MeshStandardMaterial({ color: 0x40454b, roughness: 0.9 }),
    steel: new THREE.MeshStandardMaterial({ color: 0x8c96a0, roughness: 0.45, metalness: 0.75 }),
    steelDark: new THREE.MeshStandardMaterial({ color: 0x262c33, roughness: 0.5, metalness: 0.7 }),
    white: new THREE.MeshStandardMaterial({ color: 0xdfe4e8, roughness: 0.8 }),
    red: new THREE.MeshStandardMaterial({ color: 0xb3242a, roughness: 0.65 }),
    gold: new THREE.MeshStandardMaterial({ color: 0xd8a34a, roughness: 0.4, metalness: 0.6 }),
    wood: new THREE.MeshStandardMaterial({ color: 0x8a5a34, roughness: 0.85 }),
    bamboo: new THREE.MeshStandardMaterial({ color: 0xb79a5e, roughness: 0.8 }),
    green: new THREE.MeshStandardMaterial({ color: 0x2f6b3a, roughness: 0.9 }),
    leaf: new THREE.MeshStandardMaterial({ color: 0x3f8a4c, roughness: 0.85 }),
    glass: new THREE.MeshStandardMaterial({ color: 0x9fc7dd, roughness: 0.12, metalness: 0.25, transparent: true, opacity: 0.42 }),
    warm: new THREE.MeshBasicMaterial({ color: 0xffd08a, toneMapped: false }),
    cyan: new THREE.MeshBasicMaterial({ color: 0x72e6ff, toneMapped: false }),
    pink: new THREE.MeshBasicMaterial({ color: 0xff5fb2, toneMapped: false }),
    lantern: new THREE.MeshStandardMaterial({ color: 0xd92b22, emissive: 0xff5a2a, emissiveIntensity: 1.15, roughness: 0.6 }),
    lampGlow: new THREE.MeshBasicMaterial({ color: 0xffe2b0, toneMapped: false }),
    wet: new THREE.MeshStandardMaterial({ color: 0x0b131c, roughness: 0.07, metalness: 0.55, transparent: true, opacity: 0.72 })
  };
  // 行道树树冠共享材质（所有 fallback 树共用，季节染色只改这一组；避免每棵树各建 3 个材质）
  const treeMats = [
    new THREE.MeshStandardMaterial({ color: 0x2f6b42, roughness: 0.9, emissive: 0x0b2412, emissiveIntensity: 0.5 }),
    new THREE.MeshStandardMaterial({ color: 0x3f8750, roughness: 0.88, emissive: 0x0e2c17, emissiveIntensity: 0.5 }),
    new THREE.MeshStandardMaterial({ color: 0x24563a, roughness: 0.92, emissive: 0x081d0f, emissiveIntensity: 0.45 })
  ];
  const flicker = [];
  const lanternGroups = [];
  const pulses = [];

  function box(g, w, h, d, m, x, y, z, ry = 0) {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), m);
    mesh.position.set(x, y, z); mesh.rotation.y = ry; mesh.castShadow = true; mesh.receiveShadow = true; g.add(mesh); return mesh;
  }
  function cyl(g, rt, rb, h, m, x, y, z, seg = 10) {
    const mesh = new THREE.Mesh(new THREE.CylinderGeometry(rt, rb, h, seg), m);
    mesh.position.set(x, y, z); mesh.castShadow = true; mesh.receiveShadow = true; g.add(mesh); return mesh;
  }
  function sphere(g, r, m, x, y, z, seg = 10) {
    const mesh = new THREE.Mesh(new THREE.SphereGeometry(r, seg, seg), m);
    mesh.position.set(x, y, z); g.add(mesh); return mesh;
  }
  function signPlane(g, w, h, tex, x, y, z, ry = 0, glow = true) {
    const m = new THREE.MeshBasicMaterial({ map: tex, toneMapped: !glow, transparent: !!tex.userData?.transparent, side: THREE.DoubleSide });
    if (glow) { m.color = new THREE.Color(1.25, 1.25, 1.25); }
    const mesh = new THREE.Mesh(new THREE.PlaneGeometry(w, h), m);
    mesh.position.set(x, y, z); mesh.rotation.y = ry; g.add(mesh); return mesh;
  }
  function textTex(w, h, bg, lines, aniso) {
    return makeCanvasTex(w, h, (g) => {
      g.fillStyle = bg; g.fillRect(0, 0, w, h);
      for (const ln of lines) {
        g.fillStyle = ln.color; g.font = `${ln.weight || 800} ${ln.size}px "PingFang SC","Microsoft YaHei",sans-serif`;
        g.textAlign = 'center'; g.textBaseline = 'middle';
        const y = ln.y * h;
        if (ln.stroke) { g.strokeStyle = ln.stroke; g.lineWidth = 4; g.strokeText(ln.text, w * 0.5, y); }
        g.fillText(ln.text, w * 0.5, y);
      }
    }, aniso);
  }

  // 载入图生3D 资产（失败则跳过，不阻塞场景）
  const [mScooter, mRider, mCart, mTree, mTrike] = await Promise.all([
    loadGLTFModel('scooter_sf3d_8k.glb', { aniso, targetHeight: 1.08 }),
    SF3D_AVAILABLE.includes('rider_scooter') ? loadGLTFModel('rider_scooter_sf3d_8k.glb', { aniso, targetHeight: 1.72 }) : null,
    SF3D_AVAILABLE.includes('food_cart') ? loadGLTFModel('food_cart_sf3d_8k.glb', { aniso, targetHeight: 1.38 }) : null,
    SF3D_AVAILABLE.includes('street_tree') ? loadGLTFModel('street_tree_sf3d_8k.glb', { aniso, targetHeight: 4.6 }) : null,
    SF3D_AVAILABLE.includes('delivery_trike') ? loadGLTFModel('delivery_trike_sf3d_8k.glb', { aniso, targetHeight: 1.55 }) : null
  ]);
  const modelStats = { scooter: !!mScooter, rider_scooter: !!mRider, food_cart: !!mCart, street_tree: !!mTree, delivery_trike: !!mTrike };
  function placeModel(g, model, x, y, z, ry = 0, scale = 1) {
    if (!model) return null;
    const c = model.clone(true);
    c.position.set(x, y, z); c.rotation.y = ry; c.scale.setScalar(scale);
    g.add(c); return c;
  }
  // SF3D 匿名 ZeroGPU 配额耗尽时（rider_scooter / food_cart / street_tree / delivery_trike 未生成）的程序化兜底，
  // 保证场景完整；配额恢复后重新生成 GLB 即可自动替换为图生3D 资产。
  function fallbackTree(g, x, z, ry, scale) {
    const t = new THREE.Group(); t.position.set(x, 0, z); t.rotation.y = ry; t.scale.setScalar(scale); g.add(t);
    // 树干 + 两根分枝，避免「棒棒糖」剪影
    cyl(t, 0.14, 0.24, 2.5, mats.wood, 0, 1.25, 0, 8);
    const br1 = cyl(t, 0.055, 0.085, 1.35, mats.wood, -0.34, 2.82, 0.1, 6); br1.rotation.z = 0.62;
    const br2 = cyl(t, 0.05, 0.08, 1.2, mats.wood, 0.32, 2.95, -0.12, 6); br2.rotation.z = -0.55; br2.rotation.x = 0.25;
    // 树冠：多团错落叶簇 + 轻微自发光，阴雨黄昏也能读出层次而不是一团黑
    const fol = treeMats[0], fol2 = treeMats[1], fol3 = treeMats[2];
    t.userData.tree = true;
    sphere(t, 1.5, fol, 0, 3.55, 0, 12).scale.set(1.18, 0.82, 1.12);
    sphere(t, 1.05, fol2, 0.95, 4.15, 0.38, 10).scale.set(1.05, 0.85, 1.0);
    sphere(t, 1.0, fol, -0.98, 4.0, -0.32, 10).scale.set(1.0, 0.88, 1.05);
    sphere(t, 0.92, fol2, 0.15, 4.72, 0.62, 10).scale.set(1.1, 0.8, 1.0);
    sphere(t, 0.86, fol3, -0.28, 4.58, -0.72, 10).scale.set(1.05, 0.82, 1.05);
    sphere(t, 0.78, fol2, 0.58, 3.38, -0.62, 10);
    sphere(t, 0.72, fol3, -0.62, 3.28, 0.58, 10);
    box(t, 1.25, 0.24, 1.25, mats.concreteDark, 0, 0.12, 0);
    return t;
  }
  function placeTree(g, x, z, ry, scale) {
    if (mTree) return placeModel(g, mTree, x, 0, z, ry, scale);
    return fallbackTree(g, x, z, ry, scale);
  }
  function placeCart(g, x, z, ry, scale = 1) {
    if (mCart) return placeModel(g, mCart, x, 0, z, ry, scale);
    const c = new THREE.Group(); c.position.set(x, 0, z); c.rotation.y = ry; c.scale.setScalar(scale); g.add(c);
    const steel = mats.steel, wood = mats.wood;
    box(c, 0.9, 0.85, 1.9, steel, 0, 0.85, 0);
    box(c, 0.95, 0.08, 1.95, mats.steelDark, 0, 1.31, 0);
    box(c, 0.72, 0.55, 0.42, new THREE.MeshStandardMaterial({ color: 0xc8a25a, roughness: 0.8 }), 0, 1.62, -0.55);
    box(c, 0.72, 0.55, 0.42, new THREE.MeshStandardMaterial({ color: 0xb08c48, roughness: 0.8 }), 0, 1.62, 0.05);
    cyl(c, 0.03, 0.03, 2.0, mats.steel, 0, 2.3, 0, 6);
    const umb = new THREE.Mesh(new THREE.ConeGeometry(1.25, 0.42, 12, 1, true), new THREE.MeshStandardMaterial({ color: 0xd9c9a8, roughness: 0.85, side: THREE.DoubleSide }));
    umb.position.set(0, 3.25, 0); c.add(umb);
    sphere(c, 0.1, mats.lampGlow, 0.05, 2.1, -0.35, 8);
    sphere(c, 0.1, mats.lampGlow, 0.05, 2.1, 0.45, 8);
    for (const wz of [-0.65, 0.65]) { const wh = cyl(c, 0.3, 0.3, 0.08, mats.steelDark, -0.5, 0.3, wz, 12); wh.rotation.z = Math.PI / 2; }
    const ct = textTex(256, 128, '#7a1f1c', [{ text: '广式肠粉', color: '#ffe2a8', size: 54, y: 0.52 }], aniso);
    signPlane(c, 0.85, 0.42, ct, 0, 1.08, -0.96);
    return c;
  }
  function placeTrike(g, x, z, ry) {
    if (mTrike) return placeModel(g, mTrike, x, 0, z, ry, 1.0);
    const t = new THREE.Group(); t.position.set(x, 0, z); t.rotation.y = ry; g.add(t);
    const blue = new THREE.MeshStandardMaterial({ color: 0x25557a, roughness: 0.6, metalness: 0.25 });
    box(t, 1.05, 0.75, 1.2, blue, 0, 0.85, -0.35);
    box(t, 0.85, 0.6, 0.55, mats.white, 0, 0.9, 0.75);
    box(t, 0.9, 0.5, 0.4, mats.wood, 0, 1.35, -0.45);
    for (const fx of [-0.42, 0.42]) { const w = cyl(t, 0.26, 0.26, 0.08, mats.steelDark, fx, 0.26, -0.6, 10); w.rotation.z = Math.PI / 2; }
    const fw = cyl(t, 0.24, 0.24, 0.08, mats.steelDark, 0, 0.24, 0.85, 10); fw.rotation.z = Math.PI / 2;
    return t;
  }

  const soilMat = new THREE.MeshStandardMaterial({ color: 0x2b2219, roughness: 0.96 });
  // 2026-12-19 录屏审查 W-10：花箱/隔离带绿篱从「灰底座 + 一块纯色绿盒子」改为 深色土面 + 3–4 团错落灌木球 + 零星花点。
  // 灌木沿用 treeMats 三档共享材质（不再新建材质），球体 8×6 段控制 draw call。
  function planter(g, w, h, d, x, z, { flowers = true, seed = 1 } = {}) {
    let s = ((Math.abs(seed) * 9301 + 49297) % 233280) || 7; const rnd = () => { s = (s * 9301 + 49297) % 233280; return s / 233280; };
    box(g, w, h, d, mats.concreteDark, x, h / 2, z);
    box(g, w * 0.9, 0.05, d * 0.94, soilMat, x, h + 0.02, z);
    const n = d >= 2.6 ? 4 : 3;
    for (let i = 0; i < n; i++) {
      const t = i / (n - 1) - 0.5;
      const r = Math.min(w, d * 0.5) * (0.5 + rnd() * 0.16);
      const b = sphere(g, r, treeMats[(i + Math.abs(seed)) % 3], x + (rnd() - 0.5) * w * 0.22, h + r * 0.55 + 0.02, z + t * (d - r * 1.7), 8);
      b.scale.set(1.05, 0.72 + rnd() * 0.2, 1.15);
      b.userData.tree = true;
    }
    if (flowers) for (let i = 0; i < 2; i++) {
      const fm = i ? mats.warm : mats.pink;
      sphere(g, 0.055 + rnd() * 0.02, fm, x + (rnd() - 0.5) * w * 0.55, h + 0.08 + rnd() * 0.06, z + (rnd() - 0.5) * (d - 0.6), 6);
    }
  }

  // ============================== S1 写字楼园区出口（46..-60） ==============================
  {
    const g = groups.S1;
    // 园区大门门架（z=30）
    box(g, 0.9, 6.4, 0.9, mats.concreteDark, -13.0, 3.2, 30);
    box(g, 0.9, 6.4, 0.9, mats.concreteDark, 10.2, 3.2, 30);
    box(g, 24.1, 0.75, 1.1, mats.steelDark, -1.4, 6.35, 30);
    const gateSign = textTex(1024, 192, '#0d1a2b', [
      { text: '科苑科技园', color: '#8fe6ff', size: 104, y: 0.44 },
      { text: 'KEYUAN TECH PARK', color: '#c9d8e8', size: 34, y: 0.83, weight: 600 }
    ], aniso);
    signPlane(g, 7.2, 1.35, gateSign, -1.4, 5.45, 30.58);
    // 道闸（z=33，抬杆）
    cyl(g, 0.16, 0.18, 1.15, mats.steel, -8.75, 0.58, 33, 8);
    box(g, 0.42, 0.5, 0.34, mats.steelDark, -8.75, 1.22, 33);
    const arm = new THREE.Group(); arm.position.set(-8.75, 1.25, 33); arm.rotation.z = 1.08; g.add(arm);
    for (let i = 0; i < 6; i++) {
      const seg = new THREE.Mesh(new THREE.BoxGeometry(0.55, 0.11, 0.09), i % 2 ? mats.white : mats.red);
      seg.position.x = 0.3 + i * 0.55; arm.add(seg);
    }
    // 保安亭（x=-11.4, z=31）——2026-12-19 录屏审查 W-02：旧版是整块纯白 Box + 正/侧面两块大面积自发光暖黄 Basic 板，白天读成「发光白方块」。
    // 改为：深色基座 + 蓝色腰线 + 米白墙板 + 铝合金框玻璃窗（窗内暖光压低）+ 门 + 「保安岗」灯牌 + 空调外机，正面朝 +Z（来车方向）。
    const booth = new THREE.Group(); booth.position.set(-11.4, 0, 31); g.add(booth);
    const boothWall = new THREE.MeshStandardMaterial({ color: 0xb9c2c9, roughness: 0.84 });
    const boothBlue = new THREE.MeshStandardMaterial({ color: 0x2c4d6e, roughness: 0.72 });
    // 2026-12-19 W-02 二轮：玻璃自发光太强把深色玻璃冲成了平涂米色，像木板窗 → 降低自发光、加深玻璃色、提高金属度做成带反光的窗
    const boothGlass = new THREE.MeshStandardMaterial({ color: 0x3a607c, roughness: 0.1, metalness: 0.7, emissive: 0x2a1c0c, emissiveIntensity: 0.22 });
    const boothDoor = new THREE.MeshStandardMaterial({ color: 0x56626e, roughness: 0.55, metalness: 0.35 });
    box(booth, 2.3, 0.5, 2.3, mats.concreteDark, 0, 0.25, 0);
    box(booth, 2.26, 0.4, 2.26, boothBlue, 0, 0.7, 0);
    box(booth, 2.24, 1.52, 2.24, boothWall, 0, 1.66, 0);
    box(booth, 2.62, 0.16, 2.62, mats.steelDark, 0, 2.52, 0);
    box(booth, 2.38, 0.08, 2.38, boothBlue, 0, 2.63, 0);
    // 正面（+Z）：推拉窗（窗框 + 玻璃 + 窗台灯带）、门、门牌
    box(booth, 1.52, 1.0, 0.05, mats.steelDark, -0.14, 1.72, 1.13);
    box(booth, 1.4, 0.88, 0.05, boothGlass, -0.14, 1.72, 1.155);
    box(booth, 0.05, 0.88, 0.02, mats.steelDark, -0.14, 1.72, 1.185);
    box(booth, 1.2, 0.045, 0.05, mats.lampGlow, -0.14, 2.27, 1.16);
    box(booth, 0.74, 1.56, 0.06, boothDoor, 0.74, 1.24, 1.14);
    box(booth, 0.3, 0.38, 0.05, boothGlass, 0.74, 1.7, 1.175);
    box(booth, 0.05, 0.12, 0.08, mats.steel, 0.48, 1.22, 1.19);
    const boothSign = textTex(512, 160, '#10263c', [{ text: '保安岗', color: '#bdefff', size: 92, y: 0.52 }], aniso);
    signPlane(booth, 1.05, 0.33, boothSign, 0, 2.4, 1.335);
    // 侧面（+X 朝道路）：窄窗 + 空调外机
    box(booth, 0.05, 0.98, 1.36, mats.steelDark, 1.13, 1.72, -0.05);
    box(booth, 0.05, 0.86, 1.24, boothGlass, 1.155, 1.72, -0.05);
    box(booth, 0.24, 0.42, 0.56, mats.white, 1.28, 0.9, -0.55);
    box(booth, 0.02, 0.3, 0.4, mats.steelDark, 1.405, 0.9, -0.55);
    sphere(g, 0.07, new THREE.MeshBasicMaterial({ color: 0xff4a3a, toneMapped: false }), -11.4, 2.74, 31);
    // 充电桩棚（左侧，z -2..-22）——W-02：桩体原为纯白长方体，改为灰色机身 + 深色底座/顶盖 + 正面屏幕 + 侧面枪座与线缆
    box(g, 3.0, 0.14, 20, mats.steelDark, -11.6, 2.65, -12);
    for (let i = 0; i < 6; i++) box(g, 0.12, 2.6, 0.12, mats.steel, -10.3, 1.3, 22 - i * 4), box(g, 0.12, 2.6, 0.12, mats.steel, -12.9, 1.3, 22 - i * 4);
    const pileBody = new THREE.MeshStandardMaterial({ color: 0x9aa5ad, roughness: 0.62, metalness: 0.2 });
    const pileScreen = new THREE.MeshStandardMaterial({ color: 0x0d1822, roughness: 0.25, metalness: 0.2, emissive: 0x2a6a8f, emissiveIntensity: 0.55 });
    for (let i = 0; i < 5; i++) {
      const cz = 17 - i * 6.5;
      box(g, 0.52, 0.1, 0.62, mats.concreteDark, -10.45, 0.05, cz);
      box(g, 0.32, 1.28, 0.44, pileBody, -10.45, 0.74, cz);
      box(g, 0.36, 0.1, 0.48, mats.steelDark, -10.45, 1.43, cz);
      box(g, 0.03, 0.34, 0.26, pileScreen, -10.275, 1.12, cz);
      box(g, 0.04, 0.045, 0.26, mats.cyan, -10.27, 0.86, cz);
      box(g, 0.06, 0.26, 0.12, mats.steelDark, -10.27, 0.62, cz + 0.27);
      const cable = new THREE.Mesh(new THREE.TorusGeometry(0.13, 0.022, 6, 12, Math.PI), mats.steelDark);
      cable.position.set(-10.24, 0.66, cz + 0.27); cable.rotation.y = Math.PI / 2; cable.rotation.z = Math.PI; g.add(cable);
    }
    // 园区导视牌（x=-9.25, z=16）
    const guideTex = textTex(384, 512, '#0f2238', [
      { text: '园区导视', color: '#8fe6ff', size: 44, y: 0.14 },
      { text: '出口 EXIT →', color: '#ffffff', size: 46, y: 0.34 },
      { text: '科苑路 Keyuan Rd', color: '#d5e2ef', size: 32, y: 0.52 },
      { text: '非机动车道', color: '#ffd390', size: 40, y: 0.72 },
      { text: '限速 10 km/h', color: '#ff8f7a', size: 38, y: 0.88 }
    ], aniso);
    cyl(g, 0.045, 0.045, 2.4, mats.steel, -9.1, 1.2, 16, 6);
    signPlane(g, 1.25, 1.7, guideTex, -9.1, 1.75, 16.05);
    // 限速圆牌（x=-8.95, z=20）
    const spdTex = makeCanvasTex(256, 256, (c) => {
      c.fillStyle = '#f4f5f6'; c.beginPath(); c.arc(128, 128, 124, 0, 7); c.fill();
      c.strokeStyle = '#d92b2b'; c.lineWidth = 26; c.beginPath(); c.arc(128, 128, 104, 0, 7); c.stroke();
      c.fillStyle = '#101216'; c.font = '800 118px sans-serif'; c.textAlign = 'center'; c.textBaseline = 'middle'; c.fillText('10', 128, 134);
    }, aniso);
    cyl(g, 0.04, 0.04, 2.9, mats.steel, -8.95, 1.45, 20, 6);
    signPlane(g, 0.72, 0.72, spdTex, -8.95, 2.72, 20.05);
    // 写字楼入口雨棚（左侧，z -36）
    box(g, 3.4, 0.16, 8, mats.steelDark, -12.4, 3.5, -38);
    box(g, 0.25, 3.5, 0.25, mats.steel, -10.9, 1.75, -34.2);
    box(g, 0.25, 3.5, 0.25, mats.steel, -10.9, 1.75, -41.8);
    const lobbyTex = textTex(512, 256, 'rgba(8,14,24,0.9)', [
      { text: 'A 座', color: '#9fe8ff', size: 110, y: 0.42 },
      { text: '写字楼大堂 · 24H', color: '#cfdcec', size: 30, y: 0.8 }
    ], aniso);
    signPlane(g, 2.6, 1.3, lobbyTex, -10.72, 2.2, -38, Math.PI / 2);
    // 花箱（右侧，z=8 与 -52）
    for (const z of [8, -52]) planter(g, 0.9, 0.55, 2.4, -9.05, z, { seed: z });
    // 停放的电鸡（图生3D scooter）
    for (let i = 0; i < 3; i++) placeModel(g, mScooter, -9.55, 0, 12 - i * 1.35, Math.PI / 2 + 0.08 * i);
    // 园区路灯（暖光柱灯）
    for (const z of [24, -10, -46]) {
      cyl(g, 0.07, 0.09, 3.2, mats.steelDark, -9.2, 1.6, z, 8);
      sphere(g, 0.2, mats.lampGlow, -9.2, 3.25, z, 8);
    }
  }

  // ============================== S2 商务区辅道（-60..-220） ==============================
  {
    const g = groups.S2;
    // 公交站台（右侧 x=9.0, z=-108）
    const bz = -108;
    box(g, 0.12, 2.7, 6.4, mats.steelDark, 8.95, 1.35, bz);
    box(g, 1.9, 0.14, 6.8, mats.steelDark, 8.1, 2.75, bz);
    box(g, 0.1, 2.3, 0.1, mats.steel, 7.45, 1.15, bz - 3.1);
    box(g, 0.1, 2.3, 0.1, mats.steel, 7.45, 1.15, bz + 3.1);
    box(g, 0.5, 0.42, 2.6, mats.steelDark, 7.95, 0.48, bz);
    box(g, 0.5, 0.06, 2.6, mats.wood, 7.95, 0.72, bz);
    const adTex = textTex(512, 640, '#08111e', [
      { text: '深圳', color: '#ffd08a', size: 120, y: 0.28 },
      { text: '晚安', color: '#8fe6ff', size: 120, y: 0.52 },
      { text: 'GOOD NIGHT · SHENZHEN', color: '#93a7bd', size: 28, y: 0.8, weight: 500 }
    ], aniso);
    signPlane(g, 1.25, 1.75, adTex, 8.88, 1.62, bz + 2.1, -Math.PI / 2);
    const busTex = textTex(512, 220, '#0c4f9c', [
      { text: '科苑路北', color: '#ffffff', size: 88, y: 0.42 },
      { text: 'KEYUAN RD N. · 公交站', color: '#d9e9ff', size: 30, y: 0.8, weight: 500 }
    ], aniso);
    cyl(g, 0.05, 0.05, 3.1, mats.steel, 7.75, 1.55, bz - 4.2, 6);
    signPlane(g, 1.35, 0.6, busTex, 7.75, 2.85, bz - 4.2);
    // 地铁口（右侧 x=9.9, z=-152）
    const mz = -152;
    box(g, 0.4, 3.0, 0.4, mats.concreteDark, -8.7, 1.5, mz - 2.2);
    box(g, 0.4, 3.0, 0.4, mats.concreteDark, -8.7, 1.5, mz + 2.2);
    box(g, 0.32, 0.36, 4.8, mats.concreteDark, -8.7, 2.95, mz);
    box(g, 1.5, 0.06, 3.8, mats.steelDark, -9.5, 0.05, mz);
    box(g, 1.4, 2.2, 0.08, new THREE.MeshBasicMaterial({ color: 0x1d2b36, toneMapped: false }), -9.5, 1.15, mz + 2.05);
    const mtrTex = textTex(512, 256, '#0a7a4a', [
      { text: '地铁 2 号线', color: '#ffffff', size: 64, y: 0.34 },
      { text: '科苑站 C 口', color: '#fff3b0', size: 82, y: 0.7 }
    ], aniso);
    signPlane(g, 2.0, 0.88, mtrTex, -8.5, 3.35, mz + 2.4);
    // 咖啡外摆（左侧 x=-10.6, z=-184）：遮阳伞 + 桌椅 + 灯串
    for (let k = 0; k < 3; k++) {
      const cx = -10.6, cz = -178 - k * 3.6;
      cyl(g, 0.045, 0.045, 2.45, mats.steel, cx, 1.22, cz, 6);
      const umb = new THREE.Mesh(new THREE.ConeGeometry(1.45, 0.5, 12, 1, true), new THREE.MeshStandardMaterial({ color: k % 2 ? 0xe8d6b8 : 0x2e6b5e, roughness: 0.8, side: THREE.DoubleSide }));
      umb.position.set(cx, 2.55, cz); umb.castShadow = true; g.add(umb);
      cyl(g, 0.42, 0.42, 0.06, mats.wood, cx, 0.74, cz, 14);
      cyl(g, 0.05, 0.2, 0.72, mats.steelDark, cx, 0.36, cz, 8);
      for (let c = 0; c < 3; c++) {
        const a = c * 2.1 + k;
        box(g, 0.42, 0.06, 0.42, mats.wood, cx + Math.cos(a) * 0.85, 0.45, cz + Math.sin(a) * 0.85, -a);
        box(g, 0.42, 0.44, 0.05, mats.wood, cx + Math.cos(a) * 0.85, 0.68, cz + Math.sin(a) * 0.85 + 0.2, -a);
      }
    }
    for (let i = 0; i < 14; i++) sphere(g, 0.05, mats.warm, -9.6 + Math.sin(i * 1.1) * 0.35, 2.9 - Math.abs(Math.sin(i * 0.9)) * 0.25, -172 - i * 1.0, 6);
    // 共享单车/电鸡停放点（左侧 x=-9.5, z=-64..-76 与 -136）
    for (let i = 0; i < 4; i++) {
      placeModel(g, mScooter, -9.55, 0, -64 - i * 1.25, Math.PI / 2 + (i % 2 ? 0.12 : -0.06), 0.95);
    }
    for (let i = 0; i < 3; i++) placeModel(g, mScooter, -9.55, 0, -136 - i * 1.25, Math.PI / 2, 0.92);
    // 绿化带花箱（x=-5.35 隔离带与右侧）
    for (let z = -72; z > -216; z -= 12) planter(g, 0.72, 0.5, 3.0, -5.32, z, { seed: z });
    // 商务楼落客雨棚（右侧 x=10.5, z=-90）
    box(g, 3.2, 0.14, 10, mats.steelDark, 10.9, 3.8, -92);
    for (let k = 0; k < 4; k++) box(g, 0.12, 3.8, 0.12, mats.steel, 9.45, 1.9, -87.5 - k * 3);
    // 图生3D 行道树（左侧）
    placeTree(g, -9.8, 0, -84, 0, 0.92);
    placeTree(g, -9.8, 0, -128, 1.2, 0.95);
    placeTree(g, -9.8, 0, -164, 2.4, 0.9);
    placeTree(g, 9.9, 0, -196, 0.7, 0.9);
    // 公交站暖灯
    sphere(g, 0.12, mats.lampGlow, 8.2, 2.65, bz - 2.4, 8);
    sphere(g, 0.12, mats.lampGlow, 8.2, 2.65, bz + 2.4, 8);
  }

  // ============================== S3 主干道三分离（-220..-520） ==============================
  {
    const g = groups.S3;
    // 蓝色路牌门架（z=-282）
    box(g, 0.34, 6.6, 0.34, mats.steel, -12.4, 3.3, -282);
    box(g, 0.34, 6.6, 0.34, mats.steel, 11.0, 3.3, -282);
    box(g, 23.8, 0.28, 0.28, mats.steel, -0.7, 6.5, -282);
    box(g, 0.24, 0.24, 0.24, mats.steel, -6.6, 6.2, -282);
    box(g, 0.24, 0.24, 0.24, mats.steel, 5.2, 6.2, -282);
    const roadTex = textTex(1024, 320, '#0a57a8', [
      { text: '科苑路  Keyuan Rd  ↑', color: '#ffffff', size: 78, y: 0.3 },
      { text: '深南大道  Shennan Blvd  →', color: '#e6f0ff', size: 60, y: 0.58 },
      { text: '白石洲  Baishizhou', color: '#ffe08a', size: 52, y: 0.84 }
    ], aniso);
    const roadSign = new THREE.Mesh(new THREE.PlaneGeometry(7.6, 2.35), new THREE.MeshStandardMaterial({ map: roadTex, roughness: 0.55, metalness: 0.1, emissive: 0x113355, emissiveIntensity: 0.25, side: THREE.DoubleSide }));
    roadSign.position.set(-0.7, 5.05, -281.7); g.add(roadSign);
    box(g, 7.8, 0.08, 0.12, mats.steel, -0.7, 6.2, -281.8);
    // 人行天桥（z=-332）
    const bridge = new THREE.Group(); bridge.position.z = -332; g.add(bridge);
    box(bridge, 30, 0.55, 3.2, mats.concreteDark, -1, 5.4, 0);
    box(bridge, 30, 0.08, 0.12, mats.cyan, -1, 5.1, 1.52);
    box(bridge, 30, 0.08, 0.12, mats.cyan, -1, 5.1, -1.52);
    for (const zz of [-1.5, 1.5]) {
      box(bridge, 30, 0.07, 0.07, mats.steel, -1, 6.75, zz);
      box(bridge, 30, 0.07, 0.07, mats.steel, -1, 6.15, zz);
      for (let x = -16; x <= 14; x += 2) box(bridge, 0.06, 1.0, 0.06, mats.steel, x, 6.25, zz);
    }
    box(bridge, 0.8, 5.1, 0.8, mats.concrete, -10.6, 2.55, 0);
    box(bridge, 0.8, 5.1, 0.8, mats.concrete, 8.8, 2.55, 0);
    // 两侧楼梯（沿 z 方向下降）
    for (const side of [-1, 1]) {
      const sx = side < 0 ? -14.6 : 12.6;
      for (let i = 0; i < 11; i++) box(bridge, 2.0, 0.16, 0.9, mats.concrete, sx, 4.95 - i * 0.45, 2.4 + i * 0.8);
      box(bridge, 0.06, 0.9, 9.2, mats.steel, sx - 0.95, 4.2, 6.6).rotation.x = -0.5;
      box(bridge, 0.06, 0.9, 9.2, mats.steel, sx + 0.95, 4.2, 6.6).rotation.x = -0.5;
    }
    const brTex = textTex(512, 128, '#123a6b', [{ text: '科苑路人行天桥', color: '#eaf4ff', size: 64, y: 0.52 }], aniso);
    signPlane(g, 3.6, 0.9, brTex, -1, 4.6, -330.2);
    // 隔离花箱护栏（x=-5.5，从 -360 到 -500 每 7 m）
    for (let z = -360; z >= -500; z -= 7) planter(g, 0.6, 0.46, 2.3, -5.42, z, { seed: z });
    // 图生3D 行道树（左右两侧）
    for (let i = 0; i < 5; i++) placeTree(g, -9.9, 0, -248 - i * 56, i * 1.3, 0.95 + (i % 2) * 0.08);
    for (let i = 0; i < 4; i++) placeTree(g, 9.8, 0, -270 - i * 62, 0.6 + i * 0.9, 0.9 + (i % 2) * 0.1);
    // 慢行系统蓝色指示牌（左侧 x=-9.2, z=-400）
    const bikeTex = textTex(384, 256, '#0b3d78', [
      { text: '非机动车道', color: '#ffffff', size: 62, y: 0.38 },
      { text: 'BIKE LANE · 三分离', color: '#b9dcff', size: 30, y: 0.74, weight: 500 }
    ], aniso);
    cyl(g, 0.045, 0.045, 2.8, mats.steel, -9.1, 1.4, -400, 6);
    signPlane(g, 1.25, 0.84, bikeTex, -9.1, 2.55, -400.04);
    // 天桥下暖灯
    sphere(g, 0.16, mats.lampGlow, -10.6, 4.9, -332, 8);
    sphere(g, 0.16, mats.lampGlow, 8.8, 4.9, -332, 8);
  }

  // ============================== S4 电子市场步行街（-520..-660） ==============================
  {
    const g = groups.S4;
    // 地砖铺装（整段）
    const tileTex = makeTileTex(aniso);
    const pave = new THREE.Mesh(new THREE.PlaneGeometry(16, 140), new THREE.MeshStandardMaterial({ map: tileTex, color: 0xa9a9a9, roughness: 0.74, metalness: 0.04, envMapIntensity: 0.32 }));
    pave.rotation.x = -Math.PI / 2; pave.position.set(-0.6, 0.014, -590); pave.receiveShadow = true; g.add(pave);
    // 步行街牌楼（z=-522）——2026-12-19 录屏审查 W-09：旧立柱在 x=-9.8，紧贴非机动车道（-8.15..-5.75）与推行线，镜头经过时占去画面左侧约 1/4；
    // 现把两柱外移到两侧建筑立面（x=-10.45 / 9.45）之间，跨径 19.9 m，净宽覆盖人行道+车道，推行不再贴柱擦边。
    for (const px of [-10.45, 9.45]) {
      box(g, 0.95, 5.9, 0.95, mats.red, px, 2.95, -522);
      box(g, 1.25, 0.5, 1.25, mats.gold, px, 0.25, -522);
      box(g, 1.1, 0.35, 1.1, mats.gold, px, 5.55, -522);
    }
    box(g, 20.9, 0.9, 1.1, mats.red, -0.5, 5.95, -522);
    box(g, 21.7, 0.28, 1.7, mats.steelDark, -0.5, 6.55, -522);
    box(g, 22.3, 0.16, 2.0, mats.gold, -0.5, 6.75, -522);
    const archTex = textTex(1024, 160, '#1c1118', [
      { text: '华强北电子市场步行街', color: '#ff8fd0', size: 96, y: 0.52 }
    ], aniso);
    const archSign = signPlane(g, 12.5, 1.05, archTex, -0.5, 5.92, -521.42);
    flicker.push({ mesh: archSign, base: 1.25, amp: 0.12, speed: 2.1, phase: 0.4 });
    // 限行公告牌（进入前，z=-514，右侧 x=8.6）
    const banTex = makeCanvasTex(512, 340, (c, w, h) => {
      c.fillStyle = '#8f1519'; c.fillRect(0, 0, w, h);
      c.strokeStyle = '#ffe15a'; c.lineWidth = 12; c.strokeRect(10, 10, w - 20, h - 20);
      c.fillStyle = '#fff6d8'; c.textAlign = 'center'; c.textBaseline = 'middle';
      c.font = '800 64px "PingFang SC","Microsoft YaHei",sans-serif'; c.fillText('一级限行区', w / 2, 82);
      c.fillStyle = '#ffe15a'; c.font = '800 46px "PingFang SC","Microsoft YaHei",sans-serif'; c.fillText('电动自行车全天禁行', w / 2, 168);
      c.fillStyle = '#ffffff'; c.font = '700 38px "PingFang SC","Microsoft YaHei",sans-serif'; c.fillText('请下车推行 · 违者罚款', w / 2, 254);
      c.fillStyle = '#ffd0a0'; c.font = '600 24px sans-serif'; c.fillText('NO RIDING · WALK YOUR E-BIKE', w / 2, 306);
    }, aniso);
    cyl(g, 0.05, 0.05, 2.6, mats.steel, 8.6, 1.3, -514, 6);
    cyl(g, 0.05, 0.05, 2.6, mats.steel, 10.2, 1.3, -514, 6);
    const ban = new THREE.Mesh(new THREE.PlaneGeometry(2.2, 1.46), new THREE.MeshStandardMaterial({ map: banTex, roughness: 0.55, emissive: 0x552211, emissiveIntensity: 0.35, side: THREE.DoubleSide }));
    ban.position.set(9.4, 2.15, -514); g.add(ban);
    // 拱形灯笼串（5 道）
    const lanternGeo = new THREE.SphereGeometry(0.16, 10, 10);
    const bulbGeo = new THREE.SphereGeometry(0.045, 6, 6);
    for (let s = 0; s < 5; s++) {
      const z = -540 - s * 24;
      const lg = new THREE.Group(); lg.position.set(0, 0, z); g.add(lg);
      for (let i = 0; i <= 18; i++) {
        const t = i / 18, x = -9.0 + t * 16.8, y = 5.3 - Math.sin(t * Math.PI) * 1.15;
        const bulb = new THREE.Mesh(bulbGeo, i % 3 === 0 ? mats.lantern : mats.warm); bulb.position.set(x, y, 0); lg.add(bulb);
        if (i % 3 === 0 && i > 0 && i < 18) {
          const ln = new THREE.Mesh(lanternGeo, mats.lantern); ln.position.set(x, y - 0.3, 0); ln.scale.set(1, 1.2, 1); lg.add(ln);
          const cap = new THREE.Mesh(new THREE.CylinderGeometry(0.06, 0.06, 0.05, 6), mats.gold); cap.position.set(x, y - 0.1, 0); lg.add(cap);
        }
      }
      lanternGroups.push(lg);
    }
    // 肠粉摊车（图生3D food_cart，左侧 x=-9.3, z=-574）
    placeCart(g, -9.3, -574, Math.PI / 2, 1.0);
    // 摊位遮阳棚（z=-592 右侧 x=8.9，z=-552 左侧 x=-9.5）
    const stripeTex = makeCanvasTex(256, 64, (c, w, h) => { for (let i = 0; i < 8; i++) { c.fillStyle = i % 2 ? '#f2f0e6' : '#c8322e'; c.fillRect(i * 32, 0, 32, h); } }, aniso, [2, 1]);
    const stripeMat = new THREE.MeshStandardMaterial({ map: stripeTex, roughness: 0.8, side: THREE.DoubleSide });
    for (const [sx, sz, len] of [[8.9, -592, 4.2], [-9.6, -552, 3.8]]) {
      box(g, 2.8, 0.08, len, stripeMat, sx, 2.45, sz);
      box(g, 0.06, 2.45, 0.06, mats.steel, sx - 1.3, 1.22, sz - len / 2 + 0.1);
      box(g, 0.06, 2.45, 0.06, mats.steel, sx - 1.3, 1.22, sz + len / 2 - 0.1);
      box(g, 0.06, 2.45, 0.06, mats.steel, sx + 1.3, 1.22, sz - len / 2 + 0.1);
      box(g, 0.2, 0.9, len * 0.75, mats.steelDark, sx + 0.9, 0.45, sz);
      sphere(g, 0.09, mats.lampGlow, sx, 2.28, sz - len * 0.25, 8);
      sphere(g, 0.09, mats.lampGlow, sx, 2.28, sz + len * 0.25, 8);
    }
    // 霓虹竖招牌（左右两侧，双面发光）
    const nsigns = [
      ['电子城', 0xff7ad1, -9.3, -538], ['手机维修', 0x6fe8ff, 8.1, -548], ['配件批发', 0xffd24a, -9.3, -566],
      ['潮汕砂锅粥', 0xffa24a, 8.1, -580], ['奶茶', 0x9dff8a, -9.3, -606], ['贴膜', 0x7fb8ff, 8.1, -618],
      ['二手电脑', 0xff8f6a, -9.3, -632], ['烧烤', 0xff6b6b, 8.1, -644]
    ];
    for (const [text, color, x, z] of nsigns) {
      const hex = '#' + color.toString(16).padStart(6, '0');
      const tx = makeCanvasTex(128, 512, (c, w, h) => {
        c.fillStyle = '#0c0c12'; c.fillRect(0, 0, w, h);
        c.strokeStyle = hex; c.lineWidth = 6; c.strokeRect(6, 6, w - 12, h - 12);
        c.fillStyle = hex; c.textAlign = 'center'; c.textBaseline = 'middle';
        c.font = '800 66px "PingFang SC","Microsoft YaHei",sans-serif';
        const chars = [...text];
        const step = (h - 60) / chars.length;
        chars.forEach((ch, i) => c.fillText(ch, w / 2, 30 + step * (i + 0.5)));
      }, aniso);
      const m = signPlane(g, 0.72, 2.8, tx, x, 3.4, z, x < 0 ? Math.PI / 2 : -Math.PI / 2).material;
      m.side = THREE.DoubleSide;
      flicker.push({ mesh: null, mat: m, base: 1.25, amp: 0.1, speed: 1.7 + (z % 3) * 0.2, phase: z * 0.7 });
    }
    // 直播补光灯（左侧 x=-9.6, z=-626）
    const live = new THREE.Group(); live.position.set(-9.6, 0, -626); g.add(live);
    for (let i = 0; i < 3; i++) {
      const leg = new THREE.Mesh(new THREE.CylinderGeometry(0.025, 0.025, 1.5, 6), mats.steelDark);
      leg.position.set(Math.cos(i * 2.094) * 0.32, 0.65, Math.sin(i * 2.094) * 0.32); leg.rotation.z = Math.cos(i * 2.094) * 0.35; leg.rotation.x = -Math.sin(i * 2.094) * 0.35; live.add(leg);
    }
    cyl(live, 0.035, 0.035, 2.0, mats.steelDark, 0, 1.0, 0, 6);
    const ringMat = new THREE.MeshBasicMaterial({ color: 0xffe9f4, toneMapped: false, side: THREE.DoubleSide });
    const ring = new THREE.Mesh(new THREE.RingGeometry(0.26, 0.36, 28), ringMat); ring.position.set(0, 2.05, 0); ring.rotation.y = Math.PI / 2; live.add(ring);
    pulses.push({ mesh: ring, baseScale: 1, amp: 0.06, speed: 3 });
    const liveTex = textTex(256, 96, '#ff2d7a', [{ text: '直播中 LIVE', color: '#ffffff', size: 40, y: 0.52 }], aniso);
    signPlane(g, 0.9, 0.34, liveTex, 0, 2.55, 0.04, Math.PI / 2);
    // 花坛/垃圾桶（两侧）
    for (const z of [-534, -598, -650]) planter(g, 1.5, 0.5, 1.5, -9.5, z, { seed: z });
    box(g, 0.55, 0.9, 0.55, mats.steelDark, 7.9, 0.45, -558);
    box(g, 0.55, 0.9, 0.55, mats.steelDark, -8.9, 0.45, -614);
    // 停放的电鸡（推到路边）
    placeModel(g, mScooter, -9.4, 0, -560, Math.PI / 2);
    placeModel(g, mScooter, 8.4, 0, -604, -Math.PI / 2, 0.98);
    // 街心 SF3D 行道树
    placeTree(g, -9.9, 0, -586, 0.9, 0.86);
    placeTree(g, 9.2, 0, -634, 2.1, 0.86);
  }

  // ============================== S5 城中村深巷（-660..-758） ==============================
  {
    const g = groups.S5;
    // 村口牌坊（z=-663）
    for (const px of [-9.85, -4.35]) {
      box(g, 0.7, 4.8, 0.7, mats.concrete, px, 2.4, -663);
      box(g, 0.9, 0.35, 0.9, mats.concreteDark, px, 0.18, -663);
    }
    box(g, 6.4, 0.7, 0.85, mats.concreteDark, -7.1, 4.85, -663);
    box(g, 6.9, 0.16, 1.2, mats.red, -7.1, 5.3, -663);
    const villTex = textTex(768, 160, '#1a1512', [
      { text: '白石洲村', color: '#ffd68a', size: 104, y: 0.52 }
    ], aniso);
    signPlane(g, 5.4, 0.95, villTex, -7.1, 4.85, -662.54);
    const villTex2 = textTex(768, 96, '#1a1512', [{ text: 'BAISHIZHOU VILLAGE', color: '#c9b28a', size: 42, y: 0.54, weight: 600 }], aniso);
    signPlane(g, 4.4, 0.42, villTex2, -7.1, 4.1, -662.6);
    // 握手楼夹墙（左墙内侧 x=-10.15，右墙内侧 x=-3.75，z -668..-758）——W-03：新贴图带独立 emissiveMap，墙面本色提亮，只有亮灯窗发光
    const facLTex = makeFacadeTex(6, 9, 0.42, aniso, 11);
    const facRTex = makeFacadeTex(6, 9, 0.36, aniso, 29);
    const facL = new THREE.MeshStandardMaterial({ map: facLTex.map, emissiveMap: facLTex.emissiveMap, emissive: 0xffffff, emissiveIntensity: 0.95, roughness: 0.9, color: 0xece6dc });
    const facR = new THREE.MeshStandardMaterial({ map: facRTex.map, emissiveMap: facRTex.emissiveMap, emissive: 0xffffff, emissiveIntensity: 0.9, roughness: 0.9, color: 0xe2e6ea });
    // 迭代 4 / P&S-11：Box 默认整面拉伸一张贴图，92m 长墙会把窗格拉成长条亮白带；沿巷向平铺 6 次恢复成正常窗格尺寸
    for (const m of [facL, facR]) {
      for (const t of [m.map, m.emissiveMap]) { t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(6, 1); t.needsUpdate = true; }
      m.emissive = new THREE.Color(1, 1, 1); m.emissiveIntensity = 0.9;
    }
    const wallL = new THREE.Mesh(new THREE.BoxGeometry(6, 11.4, 92), facL);
    wallL.position.set(-13.15, 5.5, -713); wallL.castShadow = true; wallL.receiveShadow = true; g.add(wallL);
    const wallR = new THREE.Mesh(new THREE.BoxGeometry(6, 12.4, 92), facR);
    wallR.position.set(-0.75, 6.0, -713); wallR.castShadow = true; wallR.receiveShadow = true; g.add(wallR);
    // 屋顶/檐口
    box(g, 6.4, 0.25, 93, mats.concreteDark, -13.15, 11.05, -713);
    box(g, 6.4, 0.25, 93, mats.concreteDark, -0.75, 12.05, -713);
    // 墙面竖向水渍/管线（迭代 4：嵌入墙面，避免留缝看起来漂浮）
    for (let i = 0; i < 8; i++) {
      cyl(g, 0.045, 0.045, 10.5, mats.steelDark, -10.12, 5.25, -672 - i * 11.5, 6);
      cyl(g, 0.035, 0.035, 11.5, mats.steelDark, -3.72, 5.75, -676 - i * 11.5, 6);
    }
    // 空调外机（迭代 4 / P&S-11：贴墙薄机 + 深灰降反光 + 托架/格栅，消除夜间/白天墙面零星亮白块）
    const acMat = new THREE.MeshStandardMaterial({ color: 0x757872, roughness: 0.94, metalness: 0.02 });
    const acGrilleMat = new THREE.MeshStandardMaterial({ color: 0x393c3f, roughness: 0.78, metalness: 0.15 });
    for (let i = 0; i < 9; i++) {
      const acl = [-10.10, 3.2 + (i % 3) * 1.6, -676 - i * 9.5];
      const acr = [-3.82, 3.6 + ((i + 1) % 3) * 1.6, -680 - i * 9.2];
      for (const [ax, ay, az, dir] of [[acl[0], acl[1], acl[2], 1], [acr[0], acr[1], acr[2], -1]]) {
        box(g, 0.14, 0.5, 0.72, acMat, ax, ay, az);
        box(g, 0.06, 0.04, 0.76, mats.steelDark, ax + dir * 0.02, ay - 0.285, az);
        box(g, 0.015, 0.28, 0.4, acGrilleMat, ax + dir * 0.077, ay, az);
      }
    }
    // 晾衣杆（跨巷，竹竿 + 带布纹的衣物；迭代 3 / P&S-11：衣物顶部紧贴竹竿并加布纹，去掉像悬浮色块的厚盒子）
    const clothHex = ['#d9d4c8', '#8fa8c8', '#cf8f98', '#d9bd7a', '#66788e', '#b86450'];
    const clothMats = clothHex.map((hex, i) => {
      const tex = makeCanvasTex(64, 64, (c, w, h) => {
        c.fillStyle = hex; c.fillRect(0, 0, w, h);
        c.strokeStyle = 'rgba(20,18,16,.28)'; c.lineWidth = 3;
        for (let y = 8; y < h; y += 16) { c.beginPath(); c.moveTo(0, y); c.lineTo(w, y); c.stroke(); }
        c.strokeStyle = 'rgba(255,255,255,.18)'; c.lineWidth = 1; for (let x = 10; x < w; x += 18) { c.beginPath(); c.moveTo(x, 0); c.lineTo(x, h); c.stroke(); }
      }, aniso);
      return new THREE.MeshStandardMaterial({ map: tex, roughness: 0.94, side: THREE.DoubleSide });
    });
    for (let i = 0; i < 6; i++) {
      const z = -678 - i * 13.5; const ry = 4.1 + (i % 2) * 0.45;
      const rod = cyl(g, 0.035, 0.035, 6.5, mats.bamboo, -7.0, ry, z, 6); rod.rotation.z = Math.PI / 2;
      for (let k = 0; k < 3; k++) {
        const cx = -9.2 + k * 1.7 + (i % 3) * 0.15; const ch = 0.52 + (k % 2) * 0.16;
        const cl = new THREE.Mesh(new THREE.PlaneGeometry(0.46, ch), clothMats[(i + k) % clothMats.length]);
        cl.position.set(cx, ry - ch / 2 - 0.015, z + 0.035); cl.castShadow = false; cl.receiveShadow = true; g.add(cl);
        const pin = box(g, 0.05, 0.06, 0.05, mats.bamboo, cx - 0.14, ry - 0.035, z + 0.035); pin.castShadow = false;
        const pin2 = box(g, 0.05, 0.06, 0.05, mats.bamboo, cx + 0.14, ry - 0.035, z + 0.035); pin2.castShadow = false;
      }
    }
    // 巷尾端头楼 + 37 号家门口（W-06）——旧版是一块 0x40454b 纯色「巷尾暗墙」只用来挡天空缝隙，
// 骑到 796–800 m 时正对一整面深蓝空白墙，既看不到家门口也没有「到家」的收束。
    // 现改为朝 +Z 的整面握手楼端头立面（带独立 emissiveMap）：一层正中 37 号铁门 + 春联/横批/福字/门牌/信箱电表箱 + 亮灯小窗，
    // 楼上三层亮灯窗格，配 3D 雨棚、门灯（点光源）、台阶、地垫与盆栽。
    const endDraw = (c, W, H, em) => {
      const X = (m) => (m + 3.3) / 6.6 * W, Y = (m) => (1 - m / 11.6) * H;
      c.textAlign = 'center'; c.textBaseline = 'middle';
      let s = 9127; const rnd = () => { s = (s * 16807) % 2147483647; return s / 2147483647; };
      if (!em) {
        c.fillStyle = '#847b6f'; c.fillRect(0, 0, W, H);
        for (let y = 0; y < H; y += 8) for (let x = 0; x < W; x += 16) { const v = rnd(); c.fillStyle = v < 0.5 ? `rgba(166,156,140,${0.08 + rnd() * 0.12})` : `rgba(100,94,86,${0.08 + rnd() * 0.12})`; c.fillRect(x + (Math.fround(y / 8) % 2 ? 0 : 8), y, 16, 7); }
        for (const h of [3.35, 6.2, 9.0]) { c.fillStyle = 'rgba(46,40,34,.5)'; c.fillRect(0, Y(h), W, 6); }
        for (let i = 0; i < 28; i++) { const x = rnd() * W, y0 = rnd() * H * 0.5, len = 40 + rnd() * 130; const gr = c.createLinearGradient(0, y0, 0, y0 + len); gr.addColorStop(0, 'rgba(40,34,28,.3)'); gr.addColorStop(1, 'rgba(40,34,28,0)'); c.fillStyle = gr; c.fillRect(x, y0, 2 + rnd() * 5, len); }
        // 横穿墙面的电线
        c.strokeStyle = 'rgba(16,16,18,.78)'; c.lineWidth = 3;
        for (const [y0, sag] of [[10.8, 0.55], [10.3, 0.4], [7.7, 0.32]]) { c.beginPath(); c.moveTo(0, Y(y0)); c.quadraticCurveTo(W * 0.5, Y(y0 - sag), W, Y(y0 + 0.08)); c.stroke(); }
        // 落水管
        for (const xm of [-2.98, 2.6]) { c.fillStyle = '#5f646a'; c.fillRect(X(xm), 0, 10, H); c.fillStyle = 'rgba(24,26,28,.6)'; c.fillRect(X(xm) + 8, 0, 3, H); }
      }
      // —— 楼上三层窗格 ——
      const bands = [[3.75, 2.2], [6.55, 2.2], [9.3, 2.05]];
      let k = 0;
      for (const [b0, bh] of bands) for (const cx of [-2.45, -0.85, 0.85, 2.45]) {
        k++;
        const wx = X(cx - 0.5), wy = Y(b0 + 1.35), ww = 1.0 / 6.6 * W, wh = Math.min(1.35, bh - 0.4) / 11.6 * H;
        const lit = [1, 0, 0, 1, 1, 0, 1, 0, 0, 1, 0, 1][k - 1] === 1, warm = k % 3 !== 0;
        if (!em) {
          c.fillStyle = '#b0b4b8'; c.fillRect(wx - 3, wy - 3, ww + 6, wh + 6); c.fillStyle = '#2b2e33'; c.fillRect(wx, wy, ww, wh);
          c.fillRect(wx + ww / 2 - 1.4, wy, 2.8, wh); c.fillStyle = '#26292e'; c.fillRect(wx - 3, wy - 3, ww + 6, 2.4);
        }
        if (lit) {
          const c0 = warm ? '#8a5a26' : '#2f5576', c1 = warm ? '#ffd48e' : '#bfe2ff';
          const gr = (em ? c : c).createLinearGradient(wx, wy, wx, wy + wh);
          gr.addColorStop(0, c0); gr.addColorStop(0.55, c1); gr.addColorStop(1, warm ? '#d99a4e' : '#8fb6d8');
          c.fillStyle = gr; c.fillRect(wx, wy, ww, wh);
          // 窗帘 + 剪影
          c.fillStyle = warm ? (em ? 'rgba(20,12,4,.35)' : 'rgba(244,220,180,.9)') : (em ? 'rgba(4,10,18,.35)' : 'rgba(217,230,242,.85)');
          c.fillRect(wx, wy, ww * 0.42, wh * (k % 2 ? 0.42 : 0.3)); c.fillRect(wx + ww * 0.6, wy, ww * 0.4, wh * (k % 3 ? 0.36 : 0.5));
          c.fillStyle = em ? 'rgba(8,5,2,.5)' : 'rgba(36,26,18,.75)';
          if (k % 4 === 1) { c.beginPath(); c.arc(wx + ww * 0.44, wy + wh * 0.58, ww * 0.11, 0, 7); c.fill(); c.fillRect(wx + ww * 0.42, wy + wh * 0.58, ww * 0.045, wh * 0.3); }
          else if (k % 4 === 3) { c.fillRect(wx + ww * 0.62, wy + wh * 0.52, ww * 0.26, wh * 0.36); }
          c.fillStyle = em ? 'rgba(0,0,0,0.25)' : 'rgba(255,255,255,.1)'; c.beginPath(); c.moveTo(wx + ww * 0.1, wy); c.lineTo(wx + ww * 0.3, wy); c.lineTo(wx + ww * 0.06, wy + wh); c.lineTo(wx, wy + wh); c.fill();
        } else if (!em) {
          const gr = c.createLinearGradient(wx, wy, wx + ww, wy + wh); gr.addColorStop(0, '#1f2c38'); gr.addColorStop(0.5, '#3f5568'); gr.addColorStop(1, '#1c2630');
          c.fillStyle = gr; c.fillRect(wx, wy, ww, wh);
          c.fillStyle = 'rgba(176,178,170,.4)'; c.fillRect(wx, wy, ww, wh * (k % 2 ? 0.25 : 0.4));
          c.fillStyle = 'rgba(190,214,232,.12)'; c.beginPath(); c.moveTo(wx + ww * 0.45, wy); c.lineTo(wx + ww * 0.7, wy); c.lineTo(wx + ww * 0.4, wy + wh); c.lineTo(wx + ww * 0.15, wy + wh); c.fill();
        }
        if (!em) { // 防盗网
          c.strokeStyle = 'rgba(200,208,214,.5)'; c.lineWidth = 1.4;
          for (let q = 1; q < 7; q++) { c.beginPath(); c.moveTo(wx + ww * q / 7, wy); c.lineTo(wx + ww * q / 7, wy + wh); c.stroke(); }
          c.beginPath(); c.moveTo(wx, wy + wh / 2); c.lineTo(wx + ww, wy + wh / 2); c.stroke();
          if (k % 5 === 2) { c.fillStyle = '#b6bbbe'; c.fillRect(wx + ww * 0.58, wy + wh + 4, ww * 0.36, wh * 0.24); c.fillStyle = '#868d92'; c.fillRect(wx + ww * 0.6, wy + wh + 7, ww * 0.15, wh * 0.17); }
        }
      }
      // —— 一层：左侧亮灯小窗（带窗帘/防盗网）——
      if (!em) {
        c.fillStyle = '#b0b4b8'; c.fillRect(X(-2.92), Y(2.38), 1.08 / 6.6 * W, 1.22 / 11.6 * H); c.fillStyle = '#26292e'; c.fillRect(X(-2.86), Y(2.32), 0.96 / 6.6 * W, 1.1 / 11.6 * H);
      }
      { const wx = X(-2.84), wy = Y(2.30), ww = 0.92 / 6.6 * W, wh = 1.06 / 11.6 * H;
        const gr = c.createLinearGradient(wx, wy, wx, wy + wh); gr.addColorStop(0, em ? '#5a3410' : '#7a5a30'); gr.addColorStop(0.5, em ? '#e0a055' : '#f2c684'); gr.addColorStop(1, em ? '#7a4a1a' : '#c08a4a');
        c.fillStyle = gr; c.fillRect(wx, wy, ww, wh);
        c.fillStyle = em ? 'rgba(16,10,4,.4)' : 'rgba(240,224,192,.82)'; c.fillRect(wx, wy, ww * 0.34, wh * 0.7); c.fillRect(wx + ww * 0.64, wy, ww * 0.36, wh * 0.62);
        c.fillStyle = em ? 'rgba(10,6,2,.45)' : 'rgba(50,36,22,.7)'; c.fillRect(wx + ww * 0.42, wy + wh * 0.5, ww * 0.18, wh * 0.42); c.beginPath(); c.arc(wx + ww * 0.51, wy + wh * 0.34, ww * 0.08, 0, 7); c.fill();
        if (!em) { c.strokeStyle = 'rgba(205,212,216,.6)'; c.lineWidth = 1.6; for (let q = 1; q < 6; q++) { c.beginPath(); c.moveTo(wx + ww * q / 6, wy); c.lineTo(wx + ww * q / 6, wy + wh); c.stroke(); } c.beginPath(); c.moveTo(wx, wy + wh * 0.5); c.lineTo(wx + ww, wy + wh * 0.5); c.stroke(); }
      }
      // —— 一层左侧：电表箱 / 信报箱 ——
      if (!em) {
        for (let q = 0; q < 2; q++) for (let p = 0; p < 3; p++) { c.fillStyle = q ? '#7d858c' : '#8e969d'; c.fillRect(X(-1.55) + q * 0.34, 0, 10, 0); }
        c.fillStyle = '#7b838a'; c.fillRect(X(-1.95), Y(2.1), 0.78 / 6.6 * W, 0.62 / 11.6 * H);
        for (let q = 0; q < 3; q++) for (let p = 0; p < 2; p++) { c.fillStyle = '#9aa2a8'; c.fillRect(X(-1.92 + q * 0.25), Y(2.06 - p * 0.27), 0.21 / 6.6 * W, 0.23 / 11.6 * H); c.fillStyle = '#3a3f44'; c.fillRect(X(-1.85 + q * 0.25), Y(1.99 - p * 0.27), 0.07 / 6.6 * W, 3); }
        // 2026-12-19 W-06 二轮：字体 0.06H 时「220V」宽约 1 m，超出 0.68 m 箱体并压到左侧春联上 → 缩到 0.03H 并把颜色从荧光绿改为灯泡/显示窗的暗青灰
        c.fillStyle = '#232a2f'; c.fillRect(X(-1.9), Y(1.44), 0.68 / 6.6 * W, 0.3 / 11.6 * H); c.fillStyle = 'rgba(0,0,0,.5)'; c.fillRect(X(-1.87), Y(1.42), 0.62 / 6.6 * W, 0.26 / 11.6 * H); c.fillStyle = '#9fd8bd'; c.font = `700 ${Math.round(0.03 * H)}px monospace`; c.fillText('220V', X(-1.56), Y(1.585));
      }
      // —— 一层正中：37 号铁门（门框、门扇、门缝、把手、福字）+ 春联/横批 + 门牌 + 门灯 ——
      if (!em) {
        // 门套
        c.fillStyle = '#3a3632'; c.fillRect(X(-0.98), Y(2.5), 1.96 / 6.6 * W, 2.5 / 11.6 * H);
        // 门扇（深红棕铁门 + 两扇 + 压花）
        const dgr = c.createLinearGradient(X(-0.82), 0, X(0.82), 0); dgr.addColorStop(0, '#6a2a22'); dgr.addColorStop(0.5, '#7d3328'); dgr.addColorStop(1, '#5a241e');
        c.fillStyle = dgr; c.fillRect(X(-0.82), Y(2.36), 1.64 / 6.6 * W, 2.36 / 11.6 * H);
        c.strokeStyle = 'rgba(28,12,10,.8)'; c.lineWidth = 4; c.beginPath(); c.moveTo(X(0), Y(2.36)); c.lineTo(X(0), Y(0)); c.stroke();
        c.strokeStyle = 'rgba(30,30,30,.65)'; c.lineWidth = 3;
        for (const px0 of [-0.72, 0.08]) for (const [py0, py1] of [[0.85, 2.22]]) { c.strokeRect(X(px0), Y(py1), 0.64 / 6.6 * W, (py1 - py0) / 11.6 * H); }
        c.strokeRect(X(-0.72), Y(0.74), 0.64 / 6.6 * W, 0.66 / 11.6 * H); c.strokeRect(X(0.08), Y(0.74), 0.64 / 6.6 * W, 0.66 / 11.6 * H);
        // 把手
        c.fillStyle = '#c9a44a'; c.fillRect(X(0.1), Y(1.2), 0.07 / 6.6 * W, 0.04 / 11.6 * H); c.beginPath(); c.arc(X(0.135), Y(1.18), 0.035 / 6.6 * W, 0, 7); c.fill();
        // 门槛 + 台阶阴影
        c.fillStyle = '#4a4642'; c.fillRect(X(-0.98), Y(0.16), 1.96 / 6.6 * W, 0.16 / 11.6 * H);
        // 春联（左右）与横批
        c.fillStyle = '#c2271c'; c.fillRect(X(-1.34), Y(2.2), 0.3 / 6.6 * W, 1.86 / 11.6 * H); c.fillRect(X(1.04), Y(2.2), 0.3 / 6.6 * W, 1.86 / 11.6 * H);
        c.fillRect(X(-1.05), Y(2.72), 2.1 / 6.6 * W, 0.3 / 11.6 * H);
        c.fillStyle = '#ffd873'; c.font = `800 ${Math.round(0.23 / 11.6 * H)}px "KaiTi","STKaiti","PingFang SC","Microsoft YaHei",serif`;
        ['出', '入', '平', '安'].forEach((ch, i) => c.fillText(ch, X(-1.19), Y(2.04 - i * 0.42)));
        ['一', '路', '顺', '风'].forEach((ch, i) => c.fillText(ch, X(1.19), Y(2.04 - i * 0.42)));
        c.font = `800 ${Math.round(0.2 / 11.6 * H)}px "KaiTi","STKaiti","PingFang SC","Microsoft YaHei",serif`;
        [...'五福临门'].forEach((ch, i) => c.fillText(ch, X(-0.62 + i * 0.41), Y(2.87)));
        // 福字（菱形）
        c.save(); c.translate(X(0), Y(1.66)); c.rotate(Math.PI / 4);
        const fs = 0.36 / 6.6 * W; c.fillStyle = '#d42a1c'; c.fillRect(-fs / 2, -fs / 2, fs, fs);
        c.strokeStyle = '#ffd873'; c.lineWidth = 3; c.strokeRect(-fs / 2 + 4, -fs / 2 + 4, fs - 8, fs - 8);
        c.rotate(-Math.PI / 4); c.fillStyle = '#ffd873'; c.font = `800 ${Math.round(fs * 0.66)}px "KaiTi","STKaiti","PingFang SC","Microsoft YaHei",serif`; c.fillText('福', 0, 2);
        c.restore();
        // 门牌：蓝底白字「37 号」
        c.fillStyle = '#164a9a'; c.fillRect(X(1.44), Y(2.48), 0.62 / 6.6 * W, 0.26 / 11.6 * H);
        c.strokeStyle = '#dbe8ff'; c.lineWidth = 3; c.strokeRect(X(1.44) + 2, Y(2.48) + 2, 0.62 / 6.6 * W - 4, 0.26 / 11.6 * H - 4);
        c.fillStyle = '#ffffff'; c.font = `800 ${Math.round(0.17 / 11.6 * H)}px "PingFang SC","Microsoft YaHei",sans-serif`; c.fillText('37 号', X(1.75), Y(2.355));
        // 门旁：换鞋凳/鞋架（右侧墙根）
        c.fillStyle = '#6f4a2c'; c.fillRect(X(1.48), Y(0.52), 1.15 / 6.6 * W, 0.07 / 11.6 * H); c.fillRect(X(1.52), Y(0.1), 0.06 / 6.6 * W, 0.42 / 11.6 * H); c.fillRect(X(2.5), Y(0.1), 0.06 / 6.6 * W, 0.42 / 11.6 * H);
        for (let q = 0; q < 3; q++) { c.fillStyle = ['#d9d2c2', '#3d4a5a', '#b04a3a'][q]; c.fillRect(X(1.62 + q * 0.32), Y(0.52), 0.22 / 6.6 * W, 0.09 / 11.6 * H); }
      }
      // 门灯 + 其暖光晕（两侧贴图都画：贴图里是灯体与晕，emissive 里只有亮部）
      { const lx = X(0), ly = Y(2.62);
        const ggr = c.createRadialGradient(lx, ly, 2, lx, ly, 0.95 / 6.6 * W);
        ggr.addColorStop(0, em ? 'rgba(255,214,150,.95)' : 'rgba(255,226,170,.8)'); ggr.addColorStop(0.25, em ? 'rgba(255,180,100,.45)' : 'rgba(255,200,130,.32)'); ggr.addColorStop(1, 'rgba(255,180,100,0)');
        c.fillStyle = ggr; c.fillRect(lx - 1.0 / 6.6 * W, ly - 1.0 / 6.6 * W, 2.0 / 6.6 * W, 2.0 / 6.6 * W);
        if (!em) { c.fillStyle = '#3a3a3a'; c.fillRect(lx - 0.1 / 6.6 * W, ly - 0.02 / 11.6 * H, 0.2 / 6.6 * W, 0.05 / 11.6 * H); c.fillStyle = '#fff3d6'; c.beginPath(); c.ellipse(lx, ly + 0.04 / 11.6 * H, 0.085 / 6.6 * W, 0.06 / 6.6 * W, 0, 0, 7); c.fill(); }
        else { c.fillStyle = '#fff0cf'; c.beginPath(); c.ellipse(lx, ly + 0.04 / 11.6 * H, 0.085 / 6.6 * W, 0.06 / 6.6 * W, 0, 0, 7); c.fill(); }
      }
    };
    const endMap = makeCanvasTex(1024, 1024, (c, W, H) => endDraw(c, W, H, false), aniso);
    const endEm = makeCanvasTex(1024, 1024, (c, W, H) => { c.fillStyle = '#000'; c.fillRect(0, 0, W, H); endDraw(c, W, H, true); }, aniso);
    const endMat = new THREE.MeshStandardMaterial({ map: endMap, emissiveMap: endEm, emissive: 0xffffff, emissiveIntensity: 0.86, roughness: 0.86 });
    const endWall = new THREE.Mesh(new THREE.PlaneGeometry(6.6, 11.6), endMat);
    endWall.position.set(-6.95, 5.8, -759.0); g.add(endWall);
    // 端头楼封顶与两侧收口（挡住楼后的天空/星幕）
    box(g, 7.4, 13.2, 2.4, mats.concreteDark, -6.95, 6.6, -760.3);
    // 3D 雨棚 + 支架 + 雨棚灯
    box(g, 2.3, 0.07, 0.72, mats.steelDark, -6.95, 2.72, -758.62);
    box(g, 0.05, 0.05, 0.72, mats.steel, -8.05, 2.66, -758.62); box(g, 0.05, 0.05, 0.72, mats.steel, -5.85, 2.66, -758.62);
    sphere(g, 0.085, mats.lampGlow, -6.95, 2.62, -758.45, 10);
    // 台阶 + 地垫 + 两侧盆栽
    box(g, 2.0, 0.15, 0.56, mats.concrete, -6.95, 0.075, -758.72);
    box(g, 0.95, 0.028, 0.5, new THREE.MeshStandardMaterial({ color: 0x7a2f2a, roughness: 0.95 }), -6.95, 0.165, -758.28);
    for (const px of [-8.35, -5.55]) {
      cyl(g, 0.24, 0.17, 0.4, new THREE.MeshStandardMaterial({ color: 0xa5583c, roughness: 0.85 }), px, 0.2, -758.45, 10);
      sphere(g, 0.32, mats.leaf, px, 0.68, -758.45, 8).scale.set(1, 1.15, 1);
      sphere(g, 0.22, treeMats[1], px + 0.12, 0.94, -758.4, 8);
    }
    for (const lx of [-8.6, -5.3]) sphere(g, 0.14, mats.lantern, lx, 3.05, -758.5, 10);
    // 2026-12-19 W-06 二轮：点光 30 把门口照成橙色过曝、横批「五福临门」被冲白 → 收到 15，保留暖但不糊
    const homeLight = new THREE.PointLight(0xffb066, 15, 11, 2); homeLight.position.set(-6.95, 2.45, -757.2); g.add(homeLight);
    // 巷内竖招牌（小）
    const hnsigns = [['旅馆', 0xffcf6a, -10.0, -690, 1], ['肠粉', 0xff8a7a, -10.0, -720, 1], ['士多', 0x8fe6ff, -3.95, -706, -1], ['理发', 0xff9ed8, -3.95, -736, -1]];
    for (const [text, color, x, z, side] of hnsigns) {
      const hex = '#' + color.toString(16).padStart(6, '0');
      const tx = makeCanvasTex(128, 384, (c, w, h) => {
        c.fillStyle = '#0d0d10'; c.fillRect(0, 0, w, h);
        c.strokeStyle = hex; c.lineWidth = 6; c.strokeRect(5, 5, w - 10, h - 10);
        c.fillStyle = hex; c.textAlign = 'center'; c.textBaseline = 'middle'; c.font = '800 82px "PingFang SC","Microsoft YaHei",sans-serif';
        [...text].forEach((ch, i) => c.fillText(ch, w / 2, 80 + i * 105));
      }, aniso);
      const mesh = signPlane(g, 0.62, 1.9, tx, x + side * 0.06, 2.8, z, Math.PI / 2);
      mesh.material.side = THREE.DoubleSide;
    }
    // 巷口快递三轮（图生3D delivery_trike，右侧路肩 x=-4.55, z=-672）
    placeTrike(g, -4.55, -672, Math.PI / 2 + 0.1);
    // 深夜肠粉摊车（图生3D food_cart，左侧 x=-9.15, z=-716，暖灯）
    placeCart(g, -9.15, -716, Math.PI / 2, 0.95);
    sphere(g, 0.12, mats.lampGlow, -8.75, 1.65, -715.2, 8);
    sphere(g, 0.1, mats.lampGlow, -8.75, 1.65, -716.8, 8);
    // 巷尾 37 号家门口统一放到端头立面（见上方 W-06），左侧墙面 z=-750 原门洞改为邻居家的小窗 + 鞋架，避免同一条巷出现两扇「37 号」门
    box(g, 0.12, 0.9, 1.1, mats.steelDark, -10.12, 1.75, -750);
    box(g, 0.08, 0.78, 0.98, new THREE.MeshStandardMaterial({ color: 0x4a5d6c, roughness: 0.2, metalness: 0.3, emissive: 0xffc67a, emissiveIntensity: 0.55 }), -10.06, 1.75, -750);
    for (let k = 0; k < 5; k++) box(g, 0.03, 0.78, 0.03, mats.steelDark, -10.0, 1.75, -750.42 + k * 0.21);
    // 墙根塑料凳
    for (const z of [-742, -745.2]) {
      cyl(g, 0.18, 0.18, 0.04, new THREE.MeshStandardMaterial({ color: 0xc93a3a, roughness: 0.7 }), -9.1, 0.42, z, 10);
      for (let k = 0; k < 3; k++) cyl(g, 0.02, 0.02, 0.42, mats.steelDark, -9.1 + Math.cos(k * 2.09) * 0.13, 0.21, z + Math.sin(k * 2.09) * 0.13, 5);
    }
    // 墙根杂物（纸箱/塑料筐；迭代 4：压暗塑料筐，避免在墙根像发光白块）
    const crateMat = new THREE.MeshStandardMaterial({ color: 0x4f524f, roughness: 0.94 });
    for (let i = 0; i < 5; i++) box(g, 0.55, 0.45 + (i % 2) * 0.2, 0.65, i % 2 ? mats.wood : crateMat, -9.75, 0.28, -686 - i * 11.8);
    // 积水洼（3 处，低粗糙度反光）
    for (const [px, pz, r] of [[-7.2, -700, 1.4], [-6.6, -730, 1.7], [-7.4, -748, 1.1]]) {
      const pd = new THREE.Mesh(new THREE.CircleGeometry(r, 20), mats.wet);
      pd.rotation.x = -Math.PI / 2; pd.position.set(px, 0.016, pz); g.add(pd);
    }
    // 巷口暖灯 + 点光源
    const gateLight = new THREE.PointLight(0xffa860, 18, 14, 2);
    // W-03：旧版整条深巷只有 2 盏点光，中段 35 m 一段全黑；加密为巷口—中段—巷尾 5 盏暖光 + 端头门灯，配合提亮后的瓷砖立面
    for (const [lx, ly, lz, li] of [[-7.3, 3.5, -678, 22], [-7.4, 3.2, -690, 20], [-6.8, 3.3, -703, 20], [-6.6, 3.0, -722, 24], [-6.9, 3.4, -740, 24]]) { const pl = new THREE.PointLight(0xffb070, li, 19, 2); pl.position.set(lx, ly, lz); g.add(pl); }
    gateLight.position.set(-7.1, 4.4, -664); g.add(gateLight);
    for (const z of [-690, -712, -734]) { sphere(g, 0.1, mats.lampGlow, -9.9, 4.5, z, 8); sphere(g, 0.09, mats.lampGlow, -4.0, 4.4, z - 11, 8); }
  }

  // ============================== 每帧更新：按玩家位置裁剪可见段、灯笼摇摆、霓虹闪烁 ==============================
  let activeSection = null;
  function update(vdt, time, camera, st) {
    if (st) {
      const z = st.z;
      for (const s of SECTIONS_VISUAL) {
        const g = groups[s.id];
        const vis = z <= s.zNear + 24 && z >= s.zFar - 24;
        if (g.visible !== vis) g.visible = vis;
      }
      const cur = SECTIONS_VISUAL.find(s => z > s.zFar && z <= s.zNear);
      if (cur && cur.id !== activeSection) activeSection = cur.id;
    }
    for (let i = 0; i < lanternGroups.length; i++) {
      const lg = lanternGroups[i];
      if (lg.parent && lg.parent.visible) lg.rotation.z = Math.sin(time * 0.8 + i * 1.3) * 0.018;
    }
    for (const f of flicker) {
      const k = 1 + Math.sin(time * f.speed * 3.1 + f.phase) * 0.5 * f.amp + Math.sin(time * 17.3 + f.phase * 2.3) * f.amp * 0.25;
      if (f.mat) f.mat.color.setScalar(f.base * k);
      else if (f.mesh) f.mesh.material.color.setScalar(f.base * k);
    }
    for (const p of pulses) {
      const s = p.baseScale + Math.sin(time * p.speed) * p.amp;
      p.mesh.scale.setScalar(s);
    }
  }

  return {
    root, groups, update, mats, treeMats,
    get activeSection() { return activeSection; },
    modelStats,
    modelSources: [
      'scooter_sf3d_8k.glb', 'rider_scooter_sf3d_8k.glb', 'food_cart_sf3d_8k.glb', 'street_tree_sf3d_8k.glb', 'delivery_trike_sf3d_8k.glb'
    ]
  };
}