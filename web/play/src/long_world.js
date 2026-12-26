// 长局 5.6 km 连续世界街区 D2–D6（2026-12-21）
// D1（车公庙）复用 showcase/world.js 的经典 852 m 街景 + 轻量尾段；本模块为 D2–D6 各生成一条独立 937 m 连续街区：
//   D2 农林路·晚高峰：米色住宅楼、仓储超市、山姆路口人行天桥
//   D3 华强北·电子市场：深色密楼、满墙霓虹招牌、华强北牌坊、雨棚街
//   D4 侨城东大道·涵洞高基：蓝灰玻璃塔楼、高架、积水涵洞、抬高的高基带
//   D5 沙尾路·雷暴夜市：低层城中村、沙尾夜市牌坊、沿街大排档与串灯
//   D6 白石洲·台风深巷：握手楼窄巷、村口大榕树、防台沙袋/挡板、白石洲 7 号门口暖灯
// 每街区约 20–30 万三角面 / 15–30 draw call；道路/立面/招牌全部程序化 CanvasTexture，无外部素材。
import * as THREE from 'three';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { LONG_ROUTE_SEGMENTS, LONG_SHOPS } from './sim.js';

const PI = Math.PI;
const ROAD_LEN = 937;
const BACK_OVERLAP = 30; // 往身后多铺 30 m，街区切换时相机后方不露空
const GEO_LEN = ROAD_LEN + BACK_OVERLAP;

function mulberry(seed) {
  let a = seed >>> 0;
  return function () {
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
const clamp01 = (v) => Math.max(0, Math.min(1, v));
const pick = (rnd, arr) => arr[Math.floor(rnd() * arr.length) % arr.length];

function canvas2d(w, h) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  return [c, c.getContext('2d')];
}
function toTex(canvas, aniso, srgb = true) {
  const t = new THREE.CanvasTexture(canvas);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.anisotropy = aniso;
  if (srgb) t.colorSpace = THREE.SRGBColorSpace;
  t.needsUpdate = true;
  return t;
}

// ---------- 纹理 ----------
function makeRoadSet(seed, aniso, opt) {
  const rnd = mulberry(seed);
  const W = 256, H = 512;
  const [c, g] = canvas2d(W, H);
  g.fillStyle = opt.base; g.fillRect(0, 0, W, H);
  // 沥青颗粒与补丁
  for (let i = 0; i < 1400; i++) {
    g.fillStyle = `rgba(${rnd() < 0.5 ? 0 : 255},${rnd() < 0.5 ? 0 : 255},${rnd() < 0.5 ? 0 : 255},${0.02 + rnd() * 0.05})`;
    g.fillRect(rnd() * W, rnd() * H, 1 + rnd() * 3, 1 + rnd() * 5);
  }
  for (let i = 0; i < 7; i++) {
    g.fillStyle = `rgba(0,0,0,${0.08 + rnd() * 0.12})`;
    g.beginPath(); g.ellipse(rnd() * W, rnd() * H, 18 + rnd() * 40, 8 + rnd() * 18, rnd() * PI, 0, PI * 2); g.fill();
  }
  // 非机动车道底色（左 0..21% 宽）
  g.fillStyle = opt.bike; g.fillRect(0, 0, Math.round(W * 0.215), H);
  g.fillStyle = 'rgba(255,255,255,0.66)'; g.fillRect(Math.round(W * 0.215) - 2, 0, 4, H); // 机非隔离实线
  // 车道虚线（u=0.50 / 0.72）
  g.fillStyle = 'rgba(255,255,255,0.72)';
  for (const u of [0.5, 0.72]) {
    for (let y = 0; y < H; y += 72) g.fillRect(Math.round(W * u) - 2, y + 8, 4, 34);
  }
  // 自行车图标（每 4 个 tile 出现一次，用几何圆+线简画）
  g.strokeStyle = 'rgba(255,255,255,0.55)'; g.lineWidth = 2.5;
  const bx = W * 0.105, by = H * 0.35;
  g.beginPath(); g.arc(bx - 6, by + 8, 6, 0, PI * 2); g.arc(bx + 8, by + 8, 6, 0, PI * 2); g.stroke();
  g.beginPath(); g.moveTo(bx - 6, by + 8); g.lineTo(bx + 1, by - 3); g.lineTo(bx + 8, by + 8); g.stroke();
  // 井盖/裂缝
  g.fillStyle = 'rgba(10,10,10,0.35)'; g.beginPath(); g.arc(W * 0.42, H * 0.68, 10, 0, PI * 2); g.fill();
  g.strokeStyle = 'rgba(10,10,10,0.4)'; g.lineWidth = 1.5;
  g.beginPath(); g.moveTo(W * 0.3, 0); g.lineTo(W * 0.34, H * 0.4); g.lineTo(W * 0.31, H); g.stroke();
  const map = toTex(c, aniso);
  map.repeat.set(1, GEO_LEN / 18);
  const [ec, eg] = canvas2d(64, 64); eg.fillStyle = '#000'; eg.fillRect(0, 0, 64, 64);
  // 粗糙度/湿度由材质 roughness 控制，emissiveMap 只给一点点路灯反光感
  return { map };
}

function makeSidewalkTex(seed, aniso, opt) {
  const rnd = mulberry(seed);
  const [c, g] = canvas2d(128, 128);
  g.fillStyle = opt.base; g.fillRect(0, 0, 128, 128);
  g.strokeStyle = opt.line; g.lineWidth = 2;
  for (let x = 0; x <= 128; x += 32) { g.beginPath(); g.moveTo(x, 0); g.lineTo(x, 128); g.stroke(); }
  for (let y = 0; y <= 128; y += 32) { g.beginPath(); g.moveTo(0, y); g.lineTo(128, y); g.stroke(); }
  for (let i = 0; i < 180; i++) {
    g.fillStyle = `rgba(${rnd() < 0.5 ? 0 : 255},${rnd() < 0.5 ? 0 : 255},${rnd() < 0.5 ? 0 : 255},${0.03 + rnd() * 0.05})`;
    g.fillRect(rnd() * 128, rnd() * 128, 2, 2);
  }
  if (opt.tactile) {
    g.fillStyle = '#b59a4b'; g.fillRect(52, 0, 12, 128);
    g.fillStyle = 'rgba(0,0,0,0.18)';
    for (let y = 0; y < 128; y += 16) g.fillRect(52, y, 12, 2);
  }
  const map = toTex(c, aniso);
  map.repeat.set(4, GEO_LEN / 5.2);
  return map;
}

// 立面：256×256 代表 12m×12m（3 开间 × 4 层）
function makeFacadeSet(seed, aniso, opt) {
  const out = [];
  for (let v = 0; v < (opt.variants || 2); v++) {
    const rnd = mulberry(seed + v * 97);
    const [c, g] = canvas2d(256, 256);
    const [ec, eg] = canvas2d(256, 256);
    const wall = opt.walls[v % opt.walls.length];
    g.fillStyle = wall; g.fillRect(0, 0, 256, 256);
    eg.fillStyle = '#000'; eg.fillRect(0, 0, 256, 256);
    // 墙面材质纹理
    if (opt.style === 'tile') {
      g.strokeStyle = 'rgba(0,0,0,0.08)'; g.lineWidth = 1;
      for (let x = 0; x < 256; x += 16) { g.beginPath(); g.moveTo(x, 0); g.lineTo(x, 256); g.stroke(); }
      for (let y = 0; y < 256; y += 12) { g.beginPath(); g.moveTo(0, y); g.lineTo(256, y); g.stroke(); }
    } else if (opt.style === 'glass') {
      for (let x = 0; x < 256; x += 32) {
        g.fillStyle = x % 64 === 0 ? 'rgba(255,255,255,0.045)' : 'rgba(0,0,0,0.06)';
        g.fillRect(x, 0, 30, 256);
      }
    } else if (opt.style === 'brick') {
      g.strokeStyle = 'rgba(0,0,0,0.12)'; g.lineWidth = 1;
      for (let y = 0; y < 256; y += 10) {
        g.beginPath(); g.moveTo(0, y); g.lineTo(256, y); g.stroke();
        for (let x = (y / 10 % 2) * 12; x < 256; x += 24) { g.beginPath(); g.moveTo(x, y); g.lineTo(x, y + 10); g.stroke(); }
      }
    } else if (opt.style === 'slab') {
      for (let y = 0; y < 256; y += 64) { g.fillStyle = 'rgba(0,0,0,0.14)'; g.fillRect(0, y, 256, 5); }
    }
    // 窗格
    const cols = opt.style === 'glass' ? 3 : 3, rows = opt.style === 'glass' ? 4 : 4;
    const cw = 256 / cols, ch = 256 / rows;
    for (let f = 0; f < rows; f++) {
      for (let b = 0; b < cols; b++) {
        const x = b * cw + 12, y = f * ch + 8, w = cw - 24, h = ch - 20;
        const lit = rnd() < (opt.lit ?? 0.42);
        g.fillStyle = opt.frame || '#1d1f24'; g.fillRect(x - 3, y - 3, w + 6, h + 6);
        const gr = g.createLinearGradient(0, y, 0, y + h);
        if (lit) { gr.addColorStop(0, opt.winLit || '#ffe0a3'); gr.addColorStop(1, opt.winLit2 || '#d99a55'); }
        else { gr.addColorStop(0, opt.winDark || '#24303f'); gr.addColorStop(1, opt.winDark2 || '#121820'); }
        g.fillStyle = gr; g.fillRect(x, y, w, h);
        g.strokeStyle = opt.frame || '#1d1f24'; g.lineWidth = 2;
        g.beginPath(); g.moveTo(x + w / 2, y); g.lineTo(x + w / 2, y + h); g.stroke();
        if (opt.style !== 'glass') { g.beginPath(); g.moveTo(x, y + h * 0.45); g.lineTo(x + w, y + h * 0.45); g.stroke(); }
        if (lit) {
          const egr = eg.createLinearGradient(0, y, 0, y + h);
          egr.addColorStop(0, opt.emiLit || '#ffcc80'); egr.addColorStop(1, opt.emiLit2 || '#a8642a');
          eg.fillStyle = egr; eg.fillRect(x, y, w, h);
          eg.fillStyle = 'rgba(0,0,0,0.35)';
          if (rnd() < 0.5) eg.fillRect(x + 2, y + 4, w * 0.35, h - 8);
          if (opt.curtain && rnd() < 0.6) { eg.fillStyle = 'rgba(0,0,0,0.28)'; eg.fillRect(x, y, w, h * 0.3); }
        }
        // 空调外机 / 阳台栏杆
        if (opt.ac && rnd() < 0.65) {
          g.fillStyle = '#c9c6bd'; g.fillRect(x + w - 16, y + h + 2, 17, 10);
          g.fillStyle = 'rgba(0,0,0,0.35)'; g.fillRect(x + w - 13, y + h + 5, 10, 4);
        }
        if (opt.balcony) {
          g.strokeStyle = 'rgba(0,0,0,0.5)'; g.lineWidth = 2;
          g.strokeRect(x - 4, y + h - 2, w + 8, 9);
          for (let k = 0; k <= w; k += 8) { g.beginPath(); g.moveTo(x + k, y + h - 2); g.lineTo(x + k, y + h + 7); g.stroke(); }
        }
        if (opt.bars) {
          g.strokeStyle = 'rgba(15,15,15,0.75)'; g.lineWidth = 1.5;
          for (let k = 6; k < w; k += 9) { g.beginPath(); g.moveTo(x + k, y); g.lineTo(x + k, y + h); g.stroke(); }
        }
      }
    }
    if (opt.pipes) {
      g.fillStyle = 'rgba(40,40,40,0.55)'; g.fillRect(240, 0, 5, 256); g.fillRect(7, 0, 4, 256);
      g.fillStyle = 'rgba(230,230,220,0.5)'; g.fillRect(30, 120, 22, 12);
    }
    if (opt.neonLines) {
      for (let i = 0; i < 4; i++) {
        const x = rnd() * 200 + 10, y = 20 + i * 60;
        const col = pick(rnd, ['#ff4fa3', '#45e6ff', '#ffd166', '#8b7dff']);
        g.fillStyle = col; g.globalAlpha = 0.75; g.fillRect(x, y, 36 + rnd() * 40, 4); g.globalAlpha = 1;
        eg.fillStyle = col; eg.globalAlpha = 0.8; eg.fillRect(x, y, 36 + rnd() * 40, 4); eg.globalAlpha = 1;
      }
    }
    const map = toTex(c, aniso);
    const emissiveMap = toTex(ec, aniso);
    map.repeat.set(1, 1); emissiveMap.repeat.set(1, 1);
    out.push({ map, emissiveMap });
  }
  return out;
}

// 底层店面：512×256 代表 12m×4m（3 个铺面）
function makeGroundSet(seed, aniso, opt) {
  const out = [];
  for (let v = 0; v < 2; v++) {
    const rnd = mulberry(seed + v * 53);
    const [c, g] = canvas2d(512, 256);
    const [ec, eg] = canvas2d(512, 256);
    g.fillStyle = opt.wall || '#2b2824'; g.fillRect(0, 0, 512, 256);
    eg.fillStyle = '#000'; eg.fillRect(0, 0, 512, 256);
    for (let b = 0; b < 3; b++) {
      const x0 = b * 170 + 6, w = 158;
      const closed = rnd() < (opt.closedRate ?? 0.22);
      // 招牌带
      const signBg = pick(rnd, opt.signBgs || ['#b9372f', '#1d4f8a', '#216a4f', '#b06a1c', '#4b2e83']);
      g.fillStyle = signBg; g.fillRect(x0, 8, w, 58);
      g.fillStyle = 'rgba(0,0,0,0.25)'; g.fillRect(x0, 60, w, 6);
      eg.fillStyle = signBg; eg.fillRect(x0, 8, w, 58);
      const label = pick(rnd, opt.signs || ['便利店', '快餐', '五金', '药店', '水果', '理发']);
      g.font = 'bold 34px "Microsoft YaHei","PingFang SC",sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle';
      g.fillStyle = opt.signFg || '#fff3d6'; g.fillText(label, x0 + w / 2, 38);
      eg.font = g.font; eg.textAlign = 'center'; eg.textBaseline = 'middle';
      eg.fillStyle = opt.emiSign || '#ffe3a3'; eg.fillText(label, x0 + w / 2, 38);
      // 雨棚
      const awn = pick(rnd, opt.awnings || ['#8f2f2c', '#1f5d55', '#264e86', '#8a6322']);
      g.fillStyle = awn; g.fillRect(x0 - 3, 68, w + 6, 22);
      g.fillStyle = 'rgba(255,255,255,0.16)'; g.fillRect(x0 - 3, 68, w + 6, 5);
      for (let sx = x0; sx < x0 + w; sx += 24) { g.fillStyle = 'rgba(0,0,0,0.16)'; g.fillRect(sx, 68, 2, 22); }
      // 橱窗 / 卷帘门
      if (closed) {
        g.fillStyle = '#4a4a48'; g.fillRect(x0, 92, w, 156);
        g.strokeStyle = 'rgba(0,0,0,0.35)'; g.lineWidth = 2;
        for (let y = 96; y < 248; y += 9) { g.beginPath(); g.moveTo(x0, y); g.lineTo(x0 + w, y); g.stroke(); }
        g.fillStyle = 'rgba(255,255,255,0.08)'; g.fillRect(x0 + 14, 110, w - 28, 18);
      } else {
        const gl = g.createLinearGradient(0, 92, 0, 248);
        gl.addColorStop(0, opt.interior || '#ffd99a'); gl.addColorStop(1, opt.interior2 || '#8a5a2b');
        g.fillStyle = gl; g.fillRect(x0, 92, w, 156);
        // 货架/人影暗块
        g.fillStyle = 'rgba(40,25,12,0.36)';
        for (let k = 0; k < 4; k++) g.fillRect(x0 + 12 + k * 36, 128 + (k % 2) * 22, 18, 110);
        eg.fillStyle = gl; eg.fillRect(x0, 92, w, 156);
        eg.fillStyle = 'rgba(0,0,0,0.28)';
        for (let k = 0; k < 4; k++) eg.fillRect(x0 + 12 + k * 36, 128 + (k % 2) * 22, 18, 110);
        // 门框
        g.strokeStyle = '#161412'; g.lineWidth = 5; g.strokeRect(x0, 92, w, 156);
        g.beginPath(); g.moveTo(x0 + w * 0.66, 92); g.lineTo(x0 + w * 0.66, 248); g.stroke();
      }
    }
    const map = toTex(c, aniso);
    const emissiveMap = toTex(ec, aniso);
    out.push({ map, emissiveMap });
  }
  return out;
}

function makeDistantTex(seed, aniso, color) {
  const rnd = mulberry(seed);
  const [c, g] = canvas2d(128, 256);
  g.fillStyle = color; g.fillRect(0, 0, 128, 256);
  const [ec, eg] = canvas2d(128, 256);
  eg.fillStyle = '#000'; eg.fillRect(0, 0, 128, 256);
  for (let y = 8; y < 250; y += 14) {
    for (let x = 8; x < 120; x += 12) {
      if (rnd() < 0.36) {
        g.fillStyle = rnd() < 0.5 ? '#ffd89a' : '#bfe4ff'; g.fillRect(x, y, 7, 7);
        eg.fillStyle = rnd() < 0.6 ? '#ffbf73' : '#6fa8d8'; eg.fillRect(x, y, 7, 7);
      } else {
        g.fillStyle = 'rgba(0,0,0,0.2)'; g.fillRect(x, y, 7, 7);
      }
    }
  }
  return { map: toTex(c, aniso), emissiveMap: toTex(ec, aniso) };
}

function makeSignMat(text, opt = {}) {
  const w = opt.w || 512, h = opt.h || 128;
  const [c, g] = canvas2d(w, h);
  g.fillStyle = opt.bg || '#141210'; g.fillRect(0, 0, w, h);
  if (opt.border !== false) {
    g.strokeStyle = opt.border || opt.fg || '#f6b51d'; g.lineWidth = Math.max(4, Math.round(h * 0.06));
    g.strokeRect(g.lineWidth / 2 + 2, g.lineWidth / 2 + 2, w - g.lineWidth - 4, h - g.lineWidth - 4);
  }
  if (opt.glow) { g.shadowColor = opt.glow; g.shadowBlur = h * 0.16; }
  g.font = `bold ${opt.size || Math.round(h * 0.56)}px "Microsoft YaHei","PingFang SC",sans-serif`;
  g.textAlign = 'center'; g.textBaseline = 'middle';
  g.fillStyle = opt.fg || '#ffe2a0';
  g.fillText(text, w / 2, h / 2 + (opt.dy || 0));
  g.shadowBlur = 0;
  if (opt.sub) {
    g.font = `${Math.round(h * 0.19)}px "Microsoft YaHei",sans-serif`;
    g.fillStyle = opt.subColor || 'rgba(255,240,210,0.8)';
    g.fillText(opt.sub, w / 2, h * 0.82);
  }
  const tex = toTex(c, opt.aniso || 8);
  const mat = new THREE.MeshBasicMaterial({ map: tex, transparent: false, side: THREE.DoubleSide, fog: true, toneMapped: false });
  mat.userData.baseColor = 1;
  return mat;
}

// ---------- 几何工具 ----------
function uvBox(geo, w, h, d, meters = 12, metersY = meters) {
  const uv = geo.attributes.uv;
  const scales = [
    [d / meters, h / metersY], [d / meters, h / metersY],
    [w / meters, d / meters], [w / meters, d / meters],
    [w / meters, h / metersY], [w / meters, h / metersY]
  ];
  for (let f = 0; f < 6; f++) {
    for (let i = 0; i < 4; i++) {
      const idx = f * 4 + i;
      if (idx < uv.count) uv.setXY(idx, uv.getX(idx) * scales[f][0], uv.getY(idx) * scales[f][1]);
    }
  }
  uv.needsUpdate = true;
  return geo;
}
function pushBox(arr, w, h, d, x, y, z, uvMeters = 12, uvMetersY = uvMeters) {
  const g = new THREE.BoxGeometry(w, h, d);
  if (uvMeters) uvBox(g, w, h, d, uvMeters, uvMetersY);
  g.translate(x, y, z);
  arr.push(g);
}
function merged(arr, mat, name, opts = {}) {
  if (!arr.length) return null;
  const geo = arr.length === 1 ? arr[0] : mergeGeometries(arr, false);
  const m = new THREE.Mesh(geo, mat);
  m.name = name || '';
  m.castShadow = opts.cast !== false;
  m.receiveShadow = opts.receive !== false;
  if (opts.noCull) m.frustumCulled = false;
  return m;
}
function stdMat(opt) {
  return new THREE.MeshStandardMaterial({
    color: opt.color ?? 0xffffff, roughness: opt.roughness ?? 0.82, metalness: opt.metalness ?? 0.04,
    map: opt.map || null, emissiveMap: opt.emissiveMap || null,
    emissive: new THREE.Color(opt.emissive ?? 0xffffff), emissiveIntensity: opt.emissiveIntensity ?? 0
  });
}

// ---------- 街区通用构件 ----------
function buildBaseStreet(group, cfg, mats, rnd, aniso) {
  // 路面、人行道、路缘、车道标线
  const roadW = 18;
  const roadMap = makeRoadSet(cfg.seed + 11, aniso, cfg.road);
  const roadMat = stdMat({ map: roadMap.map, roughness: cfg.roadRough ?? 0.72, metalness: 0.08, color: 0xffffff });
  roadMat.userData.fogTint = true;
  mats.road.push(roadMat);
  const road = new THREE.Mesh(new THREE.BoxGeometry(roadW, 0.12, GEO_LEN), roadMat);
  road.position.set(0, -0.06, -ROAD_LEN / 2 + BACK_OVERLAP / 2);
  road.receiveShadow = true; road.name = `road-${cfg.leg}`;
  group.add(road);
  // 人行道（两侧各 5 m 宽：x -14..-9 与 9..14）
  const swMap = makeSidewalkTex(cfg.seed + 23, aniso, cfg.sidewalk);
  const swMat = stdMat({ map: swMap, roughness: 0.9, color: 0xffffff });
  mats.walk.push(swMat);
  for (const side of [-1, 1]) {
    const sw = new THREE.Mesh(new THREE.BoxGeometry(5, 0.18, GEO_LEN), swMat);
    sw.position.set(side * 11.5, 0.02, -ROAD_LEN / 2 + BACK_OVERLAP / 2);
    sw.receiveShadow = true; sw.name = `sidewalk-${side}`;
    group.add(sw);
    const curbMat = mats.curbMat;
    const curb = new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.22, GEO_LEN), curbMat);
    curb.position.set(side * 9.0, 0.05, -ROAD_LEN / 2 + BACK_OVERLAP / 2);
    curb.receiveShadow = true; group.add(curb);
  }
  // 路缘另一侧（人行道外沿）挡土墙/排水沟视觉
  return { roadMat, swMat };
}

function buildBuildings(group, cfg, mats, rnd, aniso) {
  const facMaps = makeFacadeSet(cfg.seed + 101, aniso, cfg.facade);
  const grdMaps = makeGroundSet(cfg.seed + 131, aniso, cfg.ground);
  const facMats = facMaps.map((m, i) => {
    const mat = stdMat({ map: m.map, emissiveMap: m.emissiveMap, roughness: cfg.facade.rough ?? 0.82, metalness: cfg.facade.metalness ?? 0.05, color: 0xffffff });
    mat.userData.emissiveBase = cfg.facade.emissiveBase ?? 1.15;
    mat.userData.kind = 'facade';
    mats.facade.push(mat);
    return mat;
  });
  const grdMats = grdMaps.map((m, i) => {
    const mat = stdMat({ map: m.map, emissiveMap: m.emissiveMap, roughness: 0.68, metalness: 0.02, color: 0xffffff });
    mat.userData.emissiveBase = cfg.ground.emissiveBase ?? 1.25;
    mat.userData.kind = 'ground';
    mats.ground.push(mat);
    return mat;
  });
  const face = cfg.face ?? 14;
  const geos = [[[], []], [[], []]]; // [sideIndex][variant]
  const groundGeos = [[[], []], [[], []]];
  const awningGeos = [[], [], [], []];
  const roofGeos = [];
  const signAnchors = [];
  let count = 0;
  for (let s = 0; s < 2; s++) {
    const side = s === 0 ? -1 : 1;
    let z = cfg.zStartLocal ?? 4;
    let guard = 0;
    while (z > -(ROAD_LEN - 6) && guard++ < 80) {
      const w = cfg.width[0] + rnd() * (cfg.width[1] - cfg.width[0]);
      const depth = cfg.depth[0] + rnd() * (cfg.depth[1] - cfg.depth[0]);
      let h = cfg.height[0] + rnd() * (cfg.height[1] - cfg.height[0]);
      // 个别塔楼/握手楼加高变化
      if (rnd() < (cfg.tallChance ?? 0.14)) h += (cfg.tallExtra ?? 10);
      if (cfg.specialFace) h = cfg.specialFace(rnd, z, side, h);
      const gap = cfg.gap ?? 0.7;
      const bw = w - gap;
      const zc = z - w / 2;
      const v = Math.floor(rnd() * 2);
      const fz = face + (cfg.jitter ?? 0);
      // 上层建筑体：沿 X 为进深 depth，沿 Z 为临街面宽 bw（街面朝 ±X）
      pushBox(geos[s][v], depth, h - 4, bw, side * (fz + depth / 2), 4 + (h - 4) / 2, zc, 12);
      // 屋顶女儿墙 / 天台水箱
      pushBox(roofGeos, depth + 0.2, 0.5, bw + 0.2, side * (fz + depth / 2), h + 0.25, zc, 12);
      if (rnd() < 0.5) pushBox(roofGeos, 2.0, 1.6, 2.0, side * (fz + depth * 0.55), h + 1.3, zc + (rnd() - 0.5) * 4, 0.1);
      if (cfg.roofTank && rnd() < 0.55) {
        const tg = new THREE.CylinderGeometry(1.1, 1.1, 2.2, 8);
        tg.translate(side * (fz + depth * 0.35), h + 1.8, zc + 2);
        roofGeos.push(tg);
      }
      // 底层店面体（贴街面，厚 0.5 m、面宽 bw 沿 Z）
      pushBox(groundGeos[s][v], 0.5, 4, bw, side * (fz - 0.25), 2.0, zc, 12, 4); // 店面高 4m 正好铺满 1 张 12m×4m 贴图
      // 遮阳雨棚（多数街区）
      if (cfg.awnings && rnd() < (cfg.awnings.chance ?? 0.72)) {
        const ai = Math.floor(rnd() * 4);
        const aw = bw - 0.3;
        const g = new THREE.BoxGeometry(1.35, 0.08, aw);
        g.rotateZ(side * 0.24);
        g.translate(side * (fz - 0.9), 3.05, zc);
        awningGeos[ai].push(g);
      }
      // 霓虹/竖向招牌锚点（D3/D5 用）
      if (cfg.verticalSigns && rnd() < (cfg.verticalSigns.chance ?? 0.5)) {
        signAnchors.push({ side, x: side * (fz - 0.85), y: 5 + rnd() * Math.min(12, Math.max(2, h - 8)), z: zc + (rnd() - 0.5) * bw * 0.5 });
      }
      count++;
      z -= w + (cfg.gap ?? 0);
    }
  }
  for (let s = 0; s < 2; s++) for (let v = 0; v < 2; v++) {
    const m = merged(geos[s][v], facMats[v], `facade-${cfg.leg}-${s}-${v}`, { cast: true, receive: true });
    if (m) group.add(m);
    const gm = merged(groundGeos[s][v], grdMats[v], `ground-${cfg.leg}-${s}-${v}`, { cast: false, receive: true });
    if (gm) group.add(gm);
  }
  const roofMat = mats.roofMat;
  const rm = merged(roofGeos, roofMat, `roof-${cfg.leg}`, { cast: false, receive: true });
  if (rm) group.add(rm);
  // 雨棚：4 色合并
  const awnCols = cfg.awnings ? cfg.awnings.colors : null;
  if (awnCols) {
    for (let i = 0; i < 4; i++) {
      const mat = mats.awning[i];
      const m = merged(awningGeos[i], mat, `awning-${cfg.leg}-${i}`, { cast: false, receive: true });
      if (m) group.add(m);
    }
  }
  return { facMats, grdMats, signAnchors, count };
}

function buildVerticalSigns(group, cfg, mats, rnd, signAnchors, aniso) {
  // 把随机招牌按 4 套纹理合并成 4 个 mesh（每街区），控制 draw call
  const defs = cfg.verticalSigns.defs;
  const buckets = defs.map(() => []);
  const matList = defs.map(d => {
    const mat = makeSignMat(d.text, { w: 128, h: 384, bg: d.bg, fg: d.fg, size: d.size || 60, border: d.border || d.fg, glow: d.glow, aniso });
    mat.userData.baseColor = 1;
    mat.userData.kind = 'sign';
    mats.signs.push(mat);
    return mat;
  });
  for (const a of signAnchors) {
    const i = Math.floor(rnd() * defs.length);
    const d = defs[i];
    const w = d.w || 1.5, h = d.h || 4.4;
    // 竖向招牌做成挑出墙面的刀旗（面朝来车 +Z），骑行时正对可读
    const g = new THREE.PlaneGeometry(w, h);
    g.translate(a.x, a.y, a.z);
    buckets[i].push(g);
  }
  for (let i = 0; i < buckets.length; i++) {
    const m = merged(buckets[i], matList[i], `vsign-${cfg.leg}-${i}`, { cast: false, receive: false });
    if (m) group.add(m);
  }
}

function buildDistantTowers(group, cfg, mats, rnd, aniso) {
  const tex = makeDistantTex(cfg.seed + 211, aniso, cfg.distantColor || '#1b2029');
  const mat = stdMat({ map: tex.map, emissiveMap: tex.emissiveMap, roughness: 0.9, metalness: 0.1, color: 0xffffff });
  mat.userData.emissiveBase = 1.0; mat.userData.kind = 'facade';
  mats.facade.push(mat);
  const geos = [];
  const count = cfg.distantCount ?? 16;
  for (let i = 0; i < count; i++) {
    const side = i % 2 === 0 ? -1 : 1;
    const x = side * (38 + rnd() * 52);
    const w = 12 + rnd() * 12, d = 12 + rnd() * 14;
    const h = (cfg.distantH ? cfg.distantH[0] + rnd() * (cfg.distantH[1] - cfg.distantH[0]) : 45 + rnd() * 65);
    const z = -20 - rnd() * 900;
    pushBox(geos, w, h, d, x, h / 2, z, 24);
  }
  // 街区尽头远景横楼，挡住路尽头
  pushBox(geos, 120, 34, 14, 0, 17, -ROAD_LEN - 18, 24);
  const m = merged(geos, mat, `distant-${cfg.leg}`, { cast: false, receive: false });
  if (m) group.add(m);
}

function buildStreetLamps(group, cfg, mats, rnd) {
  // 两侧路灯：灯杆合并 + 灯头发光合并 + 光晕（Sprite 少量）
  const poles = [], heads = [], cones = [];
  const step = cfg.lampStep ?? 36;
  let idx = 0;
  for (let z = -18; z > -ROAD_LEN + 8; z -= step) {
    const side = idx % 2 === 0 ? -1 : 1;
    const baseX = side * 9.4, topX = side * 7.8;
    // 灯杆（用 box 简化，避免圆柱面数）
    pushBox(poles, 0.16, 6.2, 0.16, baseX, 3.1, z, 0.1);
    const arm = new THREE.BoxGeometry(Math.abs(topX - baseX) + 0.4, 0.12, 0.12);
    arm.translate((baseX + topX) / 2, 6.15, z);
    poles.push(arm);
    const hg = new THREE.BoxGeometry(0.7, 0.14, 0.28); hg.translate(topX, 6.0, z); heads.push(hg);
    idx++;
  }
  const poleMat = mats.poleMat;
  group.add(merged(poles, poleMat, `lamp-poles-${cfg.leg}`, { cast: true, receive: true }));
  const headMat = new THREE.MeshBasicMaterial({ color: 0xfff0c8, fog: true, toneMapped: false });
  headMat.userData.kind = 'lampHead';
  mats.lampHeads.push(headMat);
  const hm = merged(heads, headMat, `lamp-heads-${cfg.leg}`, { cast: false, receive: false });
  if (hm) group.add(hm);
  // 几个真实点光源（夜晚照明，控制数量）；D6 把第 4 盏让位给「白石洲 7 号」门口暖灯，保证每个街区都是 4 盏点光
  // （所有街区总点光恒为 17：基础 13 + 街区 4，D6 少 1 盏路灯不改变光源总数，避免跨界 17→18 触发全场景重编译）
  const lights = [];
  const lampZs = cfg.leg === 6 ? [-80, -350, -640] : [-80, -300, -520, -740];
  for (let i = 0; i < lampZs.length; i++) {
    const l = new THREE.PointLight(0xffd9a0, 0, 34, 1.8);
    l.position.set(i % 2 === 0 ? -6.5 : 6.5, 5.6, lampZs[i]);
    group.add(l); lights.push(l);
  }
  return lights;
}

function buildTrees(group, cfg, mats, rnd) {
  const trunks = [], leaves = [];
  const step = cfg.treeStep ?? 34;
  for (let z = -20; z > -ROAD_LEN + 10; z -= step) {
    for (const side of [-1, 1]) {
      if (rnd() < 0.22) continue;
      const x = side * 10.6, zz = z - rnd() * 8;
      // D4 涵洞与高基带段（local -440..-670）不种行道树，避免穿进涵洞/平台
      if (cfg.leg === 4 && zz < -440 && zz > -670) continue;
      const th = 2.2 + rnd() * 1.2;
      const tg = new THREE.CylinderGeometry(0.14, 0.22, th, 6);
      tg.translate(x, th / 2 + 0.1, zz); trunks.push(tg);
      const r = 1.25 + rnd() * 0.65;
      const lg = new THREE.IcosahedronGeometry(r, 1);
      lg.scale(1, 0.82, 1); lg.translate(x, th + r * 0.62, zz); leaves.push(lg);
      if (rnd() < 0.5) {
        const l2 = new THREE.IcosahedronGeometry(r * 0.68, 1);
        l2.translate(x + (rnd() - 0.5) * 1.5, th + r * 0.95, zz + (rnd() - 0.5) * 1.5); leaves.push(l2);
      }
    }
  }
  if (trunks.length) group.add(merged(trunks, mats.trunkMat, `trunks-${cfg.leg}`, { cast: true, receive: true }));
  if (leaves.length) group.add(merged(leaves, mats.leafMat, `leaves-${cfg.leg}`, { cast: true, receive: true }));
}

function addSignPlane(group, text, opt, x, y, z, w, h, mats) {
  const mat = makeSignMat(text, opt);
  mat.userData.baseColor = 1; mat.userData.kind = 'sign';
  if (mats) mats.signs.push(mat);
  const m = new THREE.Mesh(new THREE.PlaneGeometry(w, h), mat);
  m.position.set(x, y, z);
  if (opt.rotY) m.rotation.y = opt.rotY;
  if (opt.rotZ) m.rotation.z = opt.rotZ;
  m.name = `sign-${text.slice(0, 6)}`;
  group.add(m);
  return m;
}

// ---------- 地标 ----------
function landmarkD2(group, cfg, mats, rnd) {
  // 山姆路口人行天桥（local z=-430）与仓储超市大立面
  const z0 = -430;
  const conc = mats.concreteMat;
  const geos = [];
  pushBox(geos, 30, 0.42, 3.2, 0, 5.55, z0, 0.5);
  pushBox(geos, 30, 0.16, 0.16, 0, 6.85, z0 + 1.55, 0.5);
  pushBox(geos, 30, 0.16, 0.16, 0, 6.85, z0 - 1.55, 0.5);
  for (const x of [-11.5, -3.8, 3.8, 11.5]) pushBox(geos, 0.55, 5.4, 0.8, x, 2.7, z0, 0.5);
  // 楼梯（两侧）、扶手
  for (const side of [-1, 1]) {
    for (let k = 0; k < 9; k++) {
      pushBox(geos, 1.8, 0.22, 0.62, side * 13.2, 0.42 + k * 0.56, z0 + 2.0 + k * 0.55, 0.5);
      pushBox(geos, 1.8, 0.22, 0.62, side * 13.2, 0.42 + k * 0.56, z0 - 2.0 - k * 0.55, 0.5);
    }
    pushBox(geos, 0.08, 0.9, 7.2, side * 12.4, 4.3, z0, 0.5);
  }
  // 竖向栏杆柱
  for (let x = -14.5; x <= 14.5; x += 1.45) {
    pushBox(geos, 0.07, 1.15, 0.07, x, 6.3, z0 + 1.55, 0.5);
    pushBox(geos, 0.07, 1.15, 0.07, x, 6.3, z0 - 1.55, 0.5);
  }
  group.add(merged(geos, conc, 'd2-footbridge', { cast: true, receive: true }));
  // 桥名牌（面向来车 +Z）
  const signMat = makeSignMat('山姆路口人行天桥', { w: 1024, h: 144, bg: '#11324b', fg: '#fff3d6', border: '#f6b51d', size: 78, sub: 'SHANMULUKOU FOOTBRIDGE', subColor: 'rgba(255,240,200,.75)', aniso: 8 });
  signMat.userData.baseColor = 1; signMat.userData.kind = 'sign'; mats.signs.push(signMat);
  const sign = new THREE.Mesh(new THREE.PlaneGeometry(13.5, 1.7), signMat);
  sign.position.set(0, 6.25, z0 + 1.64); group.add(sign);
  // 交叉口斑马线
  const zebra = [];
  for (let x = -8.5; x <= 8.5; x += 1.5) pushBox(zebra, 0.75, 0.02, 4.2, x, 0.015, z0 + 22, 0.1);
  const zebraMat = new THREE.MeshBasicMaterial({ color: 0xe8e4d8, transparent: true, opacity: 0.8, fog: true });
  mats.basic.push(zebraMat);
  group.add(merged(zebra, zebraMat, 'd2-zebra', { cast: false, receive: false }));
  // 仓储超市大盒子（右侧 local -300..-390，比普通楼更靠路）
  const boxGeos = [];
  pushBox(boxGeos, 14, 13, 86, 21.5, 6.5, -345, 12);
  group.add(merged(boxGeos, mats.storeMat, 'd2-hyper', { cast: true, receive: true }));
  addSignPlane(group, '山姆路口 · 仓储超市', { w: 1024, h: 128, bg: '#b42318', fg: '#fff6dc', border: '#ffd166', size: 76, aniso: 8 }, 20.5, 10.2, -350, 22, 2.7, mats);
  // 入口雨棚
  const can = [];
  pushBox(can, 3.2, 0.5, 34, 12.4, 4.6, -345, 0.5);
  group.add(merged(can, mats.metalMat, 'd2-canopy', { cast: true, receive: true }));
  // 超市前广场地砖
  const plaza = new THREE.Mesh(new THREE.BoxGeometry(4.6, 0.22, 76), mats.plazaMat);
  plaza.position.set(11.3, 0.05, -345); group.add(plaza);
}

function makeGate(group, mats, opt) {
  // 中式牌坊/跨街牌楼（D3 华强北、D5 沙尾夜市）：双柱+两重檐+大匾
  const z0 = opt.z;
  const span = opt.span ?? 13;
  const pillar = [], roof = [];
  for (const side of [-1, 1]) {
    pushBox(pillar, 1.15, opt.height ?? 8.2, 1.15, side * span, (opt.height ?? 8.2) / 2, z0, 0.5);
    pushBox(pillar, 1.8, 0.65, 1.8, side * span, 0.32, z0, 0.5);
    pushBox(pillar, 0.5, 2.8, 0.5, side * (span - 2.5), 1.4, z0, 0.5);
  }
  // 主梁/副梁
  pushBox(pillar, span * 2 + 2.6, 0.7, 0.9, 0, opt.height ? opt.height - 0.4 : 7.8, z0, 0.5);
  pushBox(pillar, span * 2 + 1.2, 0.45, 0.7, 0, (opt.height ?? 8.2) + 0.7, z0, 0.5);
  // 屋顶：两重檐（box 叠层）
  const yTop = (opt.height ?? 8.2) + 0.6;
  pushBox(roof, span * 2 + 5.0, 0.32, 3.0, 0, yTop + 0.55, z0, 0.5);
  pushBox(roof, span * 2 + 3.2, 0.36, 2.2, 0, yTop + 1.15, z0, 0.5);
  pushBox(roof, span * 2 + 1.0, 0.4, 1.4, 0, yTop + 1.75, z0, 0.5);
  // 翘角
  for (const sx of [-1, 1]) {
    pushBox(roof, 1.5, 0.28, 2.4, sx * (span + 3.0), yTop + 0.8, z0, 0.5);
  }
  group.add(merged(pillar, opt.pillarMat || mats.gatePillarMat, `gate-pillar-${opt.name}`, { cast: true, receive: true }));
  group.add(merged(roof, opt.roofMat || mats.gateRoofMat, `gate-roof-${opt.name}`, { cast: true, receive: true }));
  // 牌匾
  const mat = makeSignMat(opt.text, { w: 1024, h: 176, bg: opt.bg || '#7a1612', fg: opt.fg || '#ffe6a8', border: opt.border || '#f6b51d', size: 92, sub: opt.sub, aniso: 8 });
  mat.userData.baseColor = 1; mat.userData.kind = 'sign'; mats.signs.push(mat);
  const badge = new THREE.Mesh(new THREE.PlaneGeometry(opt.badgeW || 15, opt.badgeH || 2.4), mat);
  badge.position.set(0, (opt.height ?? 8.2) - 1.0, z0 + 0.52);
  group.add(badge);
  // 灯笼
  const lanterns = [];
  for (let i = -2; i <= 2; i++) {
    if (i === 0) continue;
    const g = new THREE.SphereGeometry(0.38, 10, 8);
    g.scale(1, 1.25, 1); g.translate(i * (span / 2.6), (opt.height ?? 8.2) - 3.2, z0 + 0.62); lanterns.push(g); // 挂在牌匾底边(5.8m)下方，绝不遮字
  }
  const lmat = new THREE.MeshBasicMaterial({ color: opt.lantern || 0xff5a3c, fog: true, toneMapped: false });
  lmat.userData.baseColor = 1; lmat.userData.kind = 'neon'; mats.basic.push(lmat);
  group.add(merged(lanterns, lmat, `gate-lanterns-${opt.name}`, { cast: false, receive: false }));
}

function landmarkD3(group, cfg, mats, rnd) {
  makeGate(group, mats, { name: 'hqb', z: -470, text: '华强北电子市场', sub: 'HUAQIANGBEI ELECTRONICS MARKET', height: 8.6, span: 13.2, bg: '#7c1613', fg: '#ffe2a0', border: '#ffc857' });
  // 牌坊后电子市场大楼外立面大屏
  const screenMat = makeSignMat('中国电子第一街', { w: 1024, h: 256, bg: '#0a1730', fg: '#5fe6ff', border: '#ff4fa3', size: 104, sub: '配件 · 芯片 · 通讯 · 维修', subColor: '#ffd166', glow: '#5fe6ff', aniso: 8 });
  screenMat.userData.baseColor = 1; screenMat.userData.kind = 'sign'; mats.signs.push(screenMat);
  const scr = new THREE.Mesh(new THREE.PlaneGeometry(16, 4.5), screenMat);
  // 挂到右侧电子市场大楼外立面（朝街面 -X），不在路中央悬空
  scr.position.set(13.55, 15.5, -500); scr.rotation.y = -Math.PI / 2; group.add(scr);
  // 电子市场端头大楼（路尽头两侧高楼）
  const endGeos = [];
  for (const side of [-1, 1]) {
    pushBox(endGeos, 16, 28, 22, side * 18, 14, -520, 12);
    pushBox(endGeos, 11, 36, 18, side * 12, 18, -800, 12);
  }
  group.add(merged(endGeos, mats.endTowerMat, 'd3-endtowers', { cast: true, receive: true }));
  // 雨棚街：在 D3b 步行街段（local -348..-528）两侧加密雨棚灯带
  const strips = [];
  for (const side of [-1, 1]) {
    for (let z = -350; z > -528; z -= 14) {
      const g = new THREE.BoxGeometry(0.12, 0.09, 9);
      g.translate(side * 12.35, 3.55, z); strips.push(g);
    }
  }
  const stripMat = new THREE.MeshBasicMaterial({ color: 0xffd28a, fog: true, toneMapped: false }); // 暖黄灯带
  stripMat.userData.baseColor = 1; stripMat.userData.kind = 'neon'; mats.basic.push(stripMat);
  group.add(merged(strips, stripMat, 'd3-strips', { cast: false, receive: false }));
  // 电子市场导视牌
  addSignPlane(group, '赛格电子市场 → 2F 配件 / 3F 通讯', { w: 1024, h: 140, bg: '#0e3b5c', fg: '#e8f7ff', border: '#45e6ff', size: 56, aniso: 8 }, -11.8, 5.2, -300, 9, 1.25, mats);
  addSignPlane(group, '华强北步行街 · 请下车推行', { w: 1024, h: 140, bg: '#1b1b1f', fg: '#ffd166', border: '#ffd166', size: 62, aniso: 8 }, 0, 7.0, -365, 12, 1.5, mats);
  group.userData.dyn = { screenMat, stripMat };
}

function landmarkD4(group, cfg, mats, rnd) {
  const conc = mats.concreteMat;
  // 高架桥：跨街桥面（local -560）+ 两侧墩柱
  const via = [];
  pushBox(via, 46, 1.15, 8.5, 0, 8.6, -555, 0.5);
  pushBox(via, 46, 0.35, 0.3, 0, 9.5, -551, 0.5);
  for (const x of [-13, -4.5, 4.5, 13]) pushBox(via, 1.9, 8.4, 2.0, x, 4.2, -555, 0.5);
  // 高架连续桥体沿右侧向远处（D4c）
  pushBox(via, 7.5, 0.95, 280, 18.5, 8.9, -700, 0.5);
  for (let z = -580; z > -830; z -= 42) pushBox(via, 1.5, 8.5, 1.6, 18.5, 4.25, z, 0.5);
  group.add(merged(via, conc, 'd4-viaduct', { cast: true, receive: true }));
  addSignPlane(group, '侨城东高架 · 滨河大道', { w: 1024, h: 140, bg: '#1c3f57', fg: '#e6f4ff', border: '#8ecae6', size: 64, aniso: 8 }, 0, 9.75, -550.6, 16, 1.7, mats);
  // 积水涵洞：local -470..-640（对应全局 -3239..-3409，落在 D4b -3220..-3460 内）
  // 涵洞净空加高到 7.1m，避免追尾镜头（约 4.5m 高）贴着顶板被遮满画面上半
  const zIn = -470, zOut = -640, zc = (zIn + zOut) / 2, len = zIn - zOut;
  const portal = [];
  for (const z of [zIn, zOut]) {
    for (const x of [-9.7, 9.7]) pushBox(portal, 1.4, 7.1, 1.6, x, 3.55, z, 0.5);
    pushBox(portal, 20.8, 1.1, 1.6, 0, 7.1, z, 0.5);
    pushBox(portal, 21.4, 0.45, 2.1, 0, 7.9, z, 0.5);
  }
  // 涵洞顶板
  pushBox(portal, 20.8, 0.55, len, 0, 6.95, zc, 0.5);
  group.add(merged(portal, conc, 'd4-underpass', { cast: true, receive: true }));
  // 顶板下的 LED 灯带（发光条，照亮/提示涵洞通道）
  const ledMat = new THREE.MeshBasicMaterial({ color: 0xdff3ff, fog: true, toneMapped: false });
  ledMat.userData.baseColor = 1; ledMat.userData.kind = 'neon'; mats.basic.push(ledMat);
  const leds = [];
  for (let z = zIn - 10; z > zOut + 10; z -= 16) {
    pushBox(leds, 0.9, 0.1, 4.2, -1.2, 6.62, z, 0.5);
    pushBox(leds, 0.9, 0.1, 4.2, 4.6, 6.62, z, 0.5);
  }
  group.add(merged(leds, ledMat, 'd4-leds', { cast: false, receive: false }));
  // 高基带：左侧（x -9.5..-4.7）抬高平台，从 -455 到 -655，配合模拟 xMin/xMax 收窄
  const plat = [];
  pushBox(plat, 4.9, 0.24, 200, -7.1, 0.02, zc, 0.5);
  pushBox(plat, 0.22, 0.5, 200, -4.62, 0.15, zc, 0.5);
  // 栏杆（高基带左侧）
  for (let z = -458; z > -652; z -= 6.5) pushBox(plat, 0.1, 1.05, 0.1, -9.45, 0.62, z, 0.5);
  pushBox(plat, 0.08, 0.1, 198, -9.45, 1.12, zc, 0.5);
  pushBox(plat, 0.06, 0.07, 198, -9.45, 0.68, zc, 0.5);
  group.add(merged(plat, mats.platformMat, 'd4-gaoji', { cast: true, receive: true }));
  // 积水水面（右侧机动车道 + 涵洞下）
  const waterMat = new THREE.MeshStandardMaterial({ color: 0x1f4a63, roughness: 0.08, metalness: 0.55, transparent: true, opacity: 0.82, emissive: 0x0d2433, emissiveIntensity: 0.35 });
  waterMat.userData.kind = 'water';
  mats.water.push(waterMat);
  const water = new THREE.Mesh(new THREE.BoxGeometry(13.4, 0.04, len + 36), waterMat);
  water.position.set(1.9, 0.05, zc); water.name = 'd4-flood-water'; group.add(water);
  // 涵洞警示牌 + 爆闪灯
  addSignPlane(group, '积水涵洞 · 请走高基带', { w: 1024, h: 160, bg: '#b42318', fg: '#fff7dc', border: '#ffd166', size: 72, aniso: 8 }, 0, 8.55, zIn + 0.95, 13.5, 2.0, mats);
  addSignPlane(group, '高基带 GAOJI PATH', { w: 512, h: 140, bg: '#0f3d2e', fg: '#b9f6d0', border: '#34d399', size: 52, aniso: 8 }, -7.1, 3.0, zIn + 0.85, 4.4, 1.15, mats);
  const warnMat = new THREE.MeshBasicMaterial({ color: 0xffb020, fog: true, toneMapped: false });
  warnMat.userData.baseColor = 1; warnMat.userData.kind = 'neon'; mats.basic.push(warnMat);
  const warnGeos = [];
  for (const x of [-8.9, 8.9]) for (const z of [zIn + 0.9, zOut + 0.9]) {
    const g = new THREE.SphereGeometry(0.24, 8, 6); g.translate(x, 8.0, z); warnGeos.push(g);
  }
  group.add(merged(warnGeos, warnMat, 'd4-warn-lights', { cast: false, receive: false }));
  // 高架下绿化带与远处玻璃塔楼已由通用建筑生成
  group.userData.dyn = { warnMat, ledMat };
}

function landmarkD5(group, cfg, mats, rnd) {
  makeGate(group, mats, { name: 'shawei', z: -470, text: '沙尾夜市', sub: 'SHAWEI NIGHT MARKET', height: 8.0, span: 12.6, bg: '#241a12', fg: '#ffd166', border: '#ff7b3a', lantern: 0xff7043, pillarMat: mats.gateWoodMat, roofMat: mats.gateRoofDarkMat });
  // 夜市大排档：沿右侧人行道（local -60..-820）摆 14 顶彩色棚
  const canopyBuckets = [[], [], []];
  const counters = [], bulbs = [], tables = [];
  const canopyCols = [0xc73b32, 0xd99a2b, 0x2f7a6b];
  for (let i = 0; i < 14; i++) {
    const z = -72 - i * 54 - rnd() * 12;
    const side = i % 3 === 0 ? -1 : 1;
    const x = side * 10.9;
    const cw = 4.4, cd = 5.2;
    // 棚顶（微倾斜）
    const cg = new THREE.BoxGeometry(4.9, 0.1, cd);
    cg.rotateZ(-side * 0.12); cg.translate(x, 2.85, z);
    canopyBuckets[i % 3].push(cg);
    // 棚柱
    for (const sx of [-1, 1]) for (const sz of [-1, 1]) pushBox(counters, 0.08, 2.75, 0.08, x + sx * cw * 0.45, 1.4, z + sz * cd * 0.45, 0.5);
    // 灶台/柜台
    pushBox(counters, 2.8, 0.95, 1.1, x + (rnd() - 0.5) * 0.8, 0.5, z - 0.8, 0.5);
    pushBox(counters, 3.4, 0.08, 1.5, x, 1.0, z - 0.8, 0.5);
    // 折叠桌 + 红塑料凳
    for (let t = 0; t < 2; t++) {
      const tz = z + 1.1 + t * 1.5;
      const tg = new THREE.CylinderGeometry(0.55, 0.55, 0.05, 10); tg.translate(x + (rnd() - 0.5) * 2, 0.75, tz); tables.push(tg);
      const leg = new THREE.CylinderGeometry(0.06, 0.06, 0.72, 6); leg.translate(x + (rnd() - 0.5) * 2, 0.38, tz); tables.push(leg);
      for (let k = 0; k < 3; k++) {
        const sg = new THREE.CylinderGeometry(0.2, 0.24, 0.42, 8);
        sg.translate(x + (rnd() - 0.5) * 3.2, 0.32, tz + (rnd() - 0.5) * 1.4); tables.push(sg);
      }
    }
    // 灯泡串
    for (let b = 0; b < 5; b++) {
      const bg = new THREE.SphereGeometry(0.09, 6, 5);
      bg.translate(x + (b - 2) * 0.85, 2.55 - Math.abs(b - 2) * 0.12, z + cd * 0.48); bulbs.push(bg);
    }
  }
  const cMats = canopyCols.map(c => { const m = stdMat({ color: c, roughness: 0.7, emissive: c, emissiveIntensity: 0.16 }); m.userData.kind = 'awning'; mats.stallMats.push({ mat: m, base: 0.16 }); return m; });
  canopyBuckets.forEach((arr, i) => { const m = merged(arr, cMats[i], `d5-canopy-${i}`, { cast: true, receive: true }); if (m) group.add(m); });
  group.add(merged(counters, mats.woodMat, 'd5-stalls', { cast: true, receive: true }));
  group.add(merged(tables, mats.stoolMat, 'd5-tables', { cast: true, receive: true }));
  const bulbMat = new THREE.MeshBasicMaterial({ color: 0xffd27a, fog: true, toneMapped: false });
  bulbMat.userData.baseColor = 1; bulbMat.userData.kind = 'neon'; mats.basic.push(bulbMat);
  group.add(merged(bulbs, bulbMat, 'd5-bulbs', { cast: false, receive: false }));
  // 跨街串灯 3 条
  const strings = [];
  for (let s = 0; s < 3; s++) {
    const z = -180 - s * 170;
    for (let k = 0; k <= 14; k++) {
      const t = k / 14;
      const x = -12.8 + t * 25.6;
      const y = 6.7 - Math.sin(t * PI) * 1.1;
      const g = new THREE.SphereGeometry(0.11, 6, 5); g.translate(x, y, z); strings.push(g);
    }
  }
  const strMat = new THREE.MeshBasicMaterial({ color: 0xffc46b, fog: true, toneMapped: false });
  strMat.userData.baseColor = 1; strMat.userData.kind = 'neon'; mats.basic.push(strMat);
  group.add(merged(strings, strMat, 'd5-string-lights', { cast: false, receive: false }));
  // 夜市招牌
  addSignPlane(group, '砂锅粥 · 烤生蚝 · 炒牛河 · 糖水', { w: 1024, h: 150, bg: '#3b1d0f', fg: '#ffe1a0', border: '#ff8c42', size: 66, aniso: 8 }, 0, 7.4, -466, 16, 2.1, mats);
  addSignPlane(group, '沙尾路夜市 · 慢行 15', { w: 1024, h: 140, bg: '#1a1512', fg: '#ffd166', border: '#ffd166', size: 60, aniso: 8 }, 0, 5.2, -288, 11, 1.4, mats);
  group.userData.features = { marketStalls: 14, stallBulbs: bulbs.length, stringLights: strings.length, canopyColors: canopyCols.length, marketGate: 1 };
  group.userData.dyn = { bulbMat, strMat, cMats };
}

function landmarkD6(group, cfg, mats, rnd) {
  // 村口大榕树（local -150，右侧村口）
  const tz = -150, tx = 11.2;
  const trunkGeos = [], leafGeos = [];
  const trunk = new THREE.CylinderGeometry(0.95, 1.35, 5.6, 10); trunk.translate(tx, 2.8, tz); trunkGeos.push(trunk);
  for (let i = 0; i < 5; i++) {
    const br = new THREE.CylinderGeometry(0.24, 0.5, 4.2, 7);
    br.rotateZ(-0.55 - i * 0.12); br.rotateY(i * 1.25);
    br.translate(tx - 1.4 - i * 0.25, 5.2 + i * 0.35, tz + Math.sin(i * 1.7) * 1.6); trunkGeos.push(br);
  }
  for (let i = 0; i < 12; i++) {
    const r = 2.2 + rnd() * 1.7;
    const lg = new THREE.IcosahedronGeometry(r, 1);
    lg.scale(1.15, 0.72, 1.1);
    const ang = (i / 12) * PI * 2;
    const rad = 2.6 + rnd() * 4.2;
    lg.translate(tx - 2.8 + Math.cos(ang) * rad, 7.2 + rnd() * 2.4, tz + Math.sin(ang) * rad); leafGeos.push(lg);
  }
  // 垂气根
  for (let i = 0; i < 9; i++) {
    const h = 1.8 + rnd() * 1.8;
    const rg = new THREE.CylinderGeometry(0.05, 0.07, h, 5);
    const ang = rnd() * PI * 2, rad = 2.4 + rnd() * 3.4;
    rg.translate(tx - 2.4 + Math.cos(ang) * rad, 5.8 - h / 2, tz + Math.sin(ang) * rad); trunkGeos.push(rg);
  }
  group.add(merged(trunkGeos, mats.trunkMat, 'd6-banyan-trunk', { cast: true, receive: true }));
  group.add(merged(leafGeos, mats.banyanMat, 'd6-banyan-leaves', { cast: true, receive: true }));
  // 树干红丝带/小神龛
  const ribbonMat = new THREE.MeshBasicMaterial({ color: 0xd9352b, fog: true });
  mats.basic.push(ribbonMat);
  const rib = [];
  for (let i = 0; i < 6; i++) { const g = new THREE.BoxGeometry(1.1, 0.1, 0.08); g.translate(tx + (rnd() - 0.5) * 0.8, 1.8 + rnd() * 2.2, tz + 0.95); rib.push(g); }
  group.add(merged(rib, ribbonMat, 'd6-ribbons', { cast: false, receive: false }));
  addSignPlane(group, '白石洲村口', { w: 768, h: 160, bg: '#123a2a', fg: '#ffe8b0', border: '#f6b51d', size: 86, sub: 'BAISHIZHOU VILLAGE', aniso: 8 }, 0, 6.4, -136, 9.5, 2.0, mats);
  // 村口牌楼（轻量）
  makeGate(group, mats, { name: 'bsz', z: -132, text: '白石洲', sub: 'BAISHIZHOU · 欢迎返屋企', height: 6.4, span: 11.8, bg: '#1f3b2c', fg: '#ffe8b0', border: '#d9b36c', lantern: 0xffc857, pillarMat: mats.gatePillarMat, roofMat: mats.gateRoofMat });
  // 防台：沙袋、挡板、围挡
  const sand = [], boards = [];
  for (let i = 0; i < 26; i++) {
    const z = -240 - rnd() * 660;
    const side = rnd() < 0.5 ? -1 : 1;
    pushBox(sand, 0.9, 0.28, 0.5, side * (10.1 + rnd() * 1.0), 0.24 + (i % 3) * 0.02, z, 0.5);
    if (i % 3 === 0) pushBox(sand, 0.85, 0.26, 0.48, side * (10.2 + rnd() * 1.0), 0.52, z + 0.1, 0.5);
  }
  // 封店挡板（右侧 5 处）
  for (let k = 0; k < 6; k++) {
    const z = -270 - k * 105;
    pushBox(boards, 0.12, 2.7, 7.2, 13.5, 2.4, z, 0.5);
    pushBox(boards, 0.12, 0.25, 7.4, 13.42, 2.2, z, 0.5);
  }
  group.add(merged(sand, mats.sandMat, 'd6-sandbags', { cast: true, receive: true }));
  group.add(merged(boards, mats.boardMat, 'd6-boards', { cast: true, receive: true }));
  // 防台广播牌 / 暴雨预警牌
  addSignPlane(group, '台风预警 · 请勿逗留 · 早点返屋企', { w: 1024, h: 150, bg: '#7a1f1a', fg: '#fff1c9', border: '#ffd166', size: 62, aniso: 8 }, 0, 5.4, -384, 11.5, 1.5, mats);
  // 白石洲 7 号：家门口暖灯 + 门牌（local -930）
  const hz = -929;
  const doorMat = new THREE.MeshBasicMaterial({ color: 0xffc56e, fog: true, toneMapped: false });
  mats.signs.push(doorMat);
  const door = new THREE.Mesh(new THREE.PlaneGeometry(2.4, 3.0), doorMat);
  door.position.set(13.35, 1.65, hz); door.rotation.y = -PI / 2; group.add(door);
  addSignPlane(group, '白石洲 7 号 · 到家了', { w: 768, h: 150, bg: '#2b1b0e', fg: '#ffd88a', border: '#ffb44a', size: 68, aniso: 8 }, 13.25, 3.7, hz, 6.4, 1.3, mats);
  // 门口暖光
  const pl = new THREE.PointLight(0xffbe6e, 0, 22, 1.8); pl.position.set(11.2, 2.6, hz + 2); group.add(pl); mats.endLights.push(pl);
  // 尽头横向围楼，避免看到世界外
  pushBox(trunkGeos, 40, 24, 10, 0, 12, -970, 12);
  group.add(merged([new THREE.BoxGeometry(40, 24, 10).translate(0, 12, -970)], mats.endTowerMat, 'd6-endcap', { cast: false, receive: true }));
  group.userData.features = { sandbagStacks: 26, shutterBoards: 6, banyanTrees: 1, villageGate: 1, homeDoorLight: 1, typhoonSigns: 2 };
  group.userData.dyn = { doorMat, ribbonMat };
}

// 街区生命（2026-12-21）：每街区 14 个行人 + 4 辆迎面电鸡车流（InstancedMesh 逐帧更新，各 2–3 draw call）
function buildStreetLife(group, cfg, mats, rnd) {
  const N = 14, NV = 4;
  const bodyGeos = [];
  pushBox(bodyGeos, 0.42, 0.56, 0.26, 0, 1.05, 0, 0);
  pushBox(bodyGeos, 0.15, 0.72, 0.18, -0.11, 0.36, 0, 0);
  pushBox(bodyGeos, 0.15, 0.72, 0.18, 0.11, 0.36, 0, 0);
  pushBox(bodyGeos, 0.11, 0.5, 0.14, -0.28, 1.02, 0, 0);
  pushBox(bodyGeos, 0.11, 0.5, 0.14, 0.28, 1.02, 0, 0);
  const bodyGeo = mergeGeometries(bodyGeos, false);
  const headGeo = new THREE.SphereGeometry(0.16, 8, 6); headGeo.translate(0, 1.49, 0);
  const umbGeo = new THREE.ConeGeometry(0.62, 0.22, 8, 1, true); umbGeo.translate(0, 2.02, 0);
  const vehGeos = [];
  pushBox(vehGeos, 0.58, 0.42, 1.45, 0, 0.72, 0, 0);
  pushBox(vehGeos, 0.5, 0.62, 0.16, 0, 1.03, 0.72, 0);
  pushBox(vehGeos, 0.52, 0.42, 0.42, 0, 0.86, -0.5, 0);
  for (const wz of [-0.62, 0.62]) { const w = new THREE.CylinderGeometry(0.26, 0.26, 0.12, 10); w.rotateZ(PI / 2); w.translate(0, 0.3, wz); vehGeos.push(w); }
  pushBox(vehGeos, 0.42, 0.56, 0.3, 0, 1.27, -0.12, 0);
  const riderHead = new THREE.SphereGeometry(0.17, 8, 6); riderHead.translate(0, 1.71, -0.08); vehGeos.push(riderHead);
  const vehGeo = mergeGeometries(vehGeos, false);
  const lampGeo = new THREE.SphereGeometry(0.1, 6, 5);
  const bodyMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.86 });
  const headMat = new THREE.MeshStandardMaterial({ color: 0xd9a679, roughness: 0.82 });
  const umbMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.7, side: THREE.DoubleSide });
  const vehMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.55, metalness: 0.18 });
  const lampMat = new THREE.MeshBasicMaterial({ color: 0xfff1c2, fog: true, toneMapped: false });
  const body = new THREE.InstancedMesh(bodyGeo, bodyMat, N); body.name = `life-peds-${cfg.leg}`;
  const head = new THREE.InstancedMesh(headGeo, headMat, N); head.name = `life-heads-${cfg.leg}`;
  const umb = new THREE.InstancedMesh(umbGeo, umbMat, N); umb.name = `life-umbrellas-${cfg.leg}`;
  const veh = new THREE.InstancedMesh(vehGeo, vehMat, NV); veh.name = `life-vehicles-${cfg.leg}`;
  const lamp = new THREE.InstancedMesh(lampGeo, lampMat, NV); lamp.name = `life-headlights-${cfg.leg}`;
  for (const m of [body, head, umb, veh, lamp]) {
    m.frustumCulled = false; m.castShadow = false; m.receiveShadow = false;
    if (m.instanceMatrix && m.instanceMatrix.setUsage) m.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    group.add(m);
  }
  const bodyCols = [0x3b5998, 0x8a3b3b, 0x4a5a3a, 0x555555, 0xb08a5a, 0x2c6a6a, 0x6b4a6f, 0xcfd4da, 0x384f70, 0x7a5c3c];
  const umbCols = [0x2b3038, 0x7c2020, 0x204a6b, 0x9b7a20, 0x2f5a42, 0x5a3b63];
  const vehCols = [0xd8d8d4, 0x8a1f1a, 0x1f3d6b, 0x2b2d31];
  const umbrellaRate = { 2: 0.12, 3: 0.72, 4: 0.86, 5: 0.5, 6: 0.42 }[cfg.leg] ?? 0.5;
  const peds = [], vehicles = [];
  const c = new THREE.Color();
  for (let i = 0; i < N; i++) {
    const side = i % 2 ? 1 : -1;
    const x = side * (10.1 + rnd() * 2.4);
    const z = -18 - rnd() * 890;
    const v = (rnd() < 0.5 ? 1 : -1) * (0.55 + rnd() * 0.55);
    peds.push({ x, z, v, phase: rnd() * PI * 2, umb: i < Math.round(N * umbrellaRate), lean: (rnd() - 0.5) * 0.07 });
    body.setColorAt(i, c.setHex(bodyCols[Math.floor(rnd() * bodyCols.length) % bodyCols.length]));
    umb.setColorAt(i, c.setHex(umbCols[Math.floor(rnd() * umbCols.length) % umbCols.length]));
  }
  for (let i = 0; i < NV; i++) {
    vehicles.push({ x: 5.15 + (i % 2 ? 0.62 : -0.2), z: -50 - i * 228 - rnd() * 42, v: 4.6 + rnd() * 2.4, phase: rnd() * PI * 2 });
    veh.setColorAt(i, c.setHex(vehCols[i % vehCols.length]));
  }
  for (const m of [body, umb, veh]) { if (m.instanceColor) m.instanceColor.needsUpdate = true; }
  group.userData.life = {
    peds, vehicles, meshes: { body, head, umb, veh, lamp },
    counts: { pedestrians: peds.length, vehicles: vehicles.length, umbrellas: peds.filter(p => p.umb).length }
  };
}

// 每街区店铺专用招牌/灯箱（沿全局坐标挂到对应街区）
function addShopSigns(group, cfg, mats, aniso) {
  const shops = LONG_SHOPS.filter(s => s.district === cfg.leg);
  const beacons = [];
  for (const s of shops) {
    const localZ = s.z - cfg.zStart; // cfg.zStart 为全局 zStart（负数）
    const side = s.side === 'L' ? -1 : 1;
    const x = side * 12.9;
    const bg = { sugar: '#7c2d12', tea: '#a16207', ball: '#7f1d1d', rice: '#78350f', noodle: '#b45309', conv: '#0c4a6e', bbq: '#991b1b' }[s.id] || '#3f2a14';
    const signMat = makeSignMat(`${s.name} · ${s.item}`, { w: 1024, h: 140, bg, fg: '#fff1c9', border: '#ffd166', size: 66, glow: '#ffd166', aniso });
    signMat.userData.baseColor = 1; signMat.userData.kind = 'sign'; mats.signs.push(signMat);
    const m = new THREE.Mesh(new THREE.PlaneGeometry(8.2, 1.15), signMat);
    m.position.set(side * 13.1, 3.72, localZ + 0.3); group.add(m);
    // 门口暖光灯箱 + 竖向招牌（面向来车）
    const bladeMat = makeSignMat(s.item, { w: 128, h: 384, bg: '#1b140d', fg: '#ffd166', border: '#ffd166', size: 52, glow: '#ffb74a', aniso });
    bladeMat.userData.baseColor = 1; bladeMat.userData.kind = 'sign'; mats.signs.push(bladeMat);
    const blade = new THREE.Mesh(new THREE.PlaneGeometry(1.15, 3.4), bladeMat);
    blade.position.set(side * 12.4, 5.6, localZ + 0.8); group.add(blade);
    // 门口地面光斑（暖色半透明）
    const glowMat = new THREE.MeshBasicMaterial({ map: makeGlowTex(), color: 0xffc46b, transparent: true, opacity: 0.5, depthWrite: false, blending: THREE.AdditiveBlending, toneMapped: false, fog: false });
    mats.glows.push(glowMat);
    const glow = new THREE.Mesh(new THREE.PlaneGeometry(6.5, 6.5), glowMat);
    glow.rotation.x = -PI / 2; glow.position.set(side * 11.2, 0.14, localZ); group.add(glow);
    beacons.push({ id: s.id, z: localZ, side });
  }
  return beacons;
}
let _glowCanvas = null;
function makeGlowTex() {
  if (_glowCanvas) return _glowCanvas;
  const [c, g] = canvas2d(128, 128);
  const rg = g.createRadialGradient(64, 64, 4, 64, 64, 62);
  rg.addColorStop(0, 'rgba(255,255,255,1)'); rg.addColorStop(0.35, 'rgba(255,255,255,0.55)'); rg.addColorStop(1, 'rgba(255,255,255,0)');
  g.fillStyle = rg; g.fillRect(0, 0, 128, 128);
  _glowCanvas = new THREE.CanvasTexture(c);
  return _glowCanvas;
}

// ---------- 街区参数 ----------
const DISTRICT_CFG = {
  2: {
    leg: 2, seed: 20261222, zStart: -895,
    road: { base: '#24262a', bike: '#2b3a34' }, roadRough: 0.78,
    sidewalk: { base: '#8a857b', line: 'rgba(30,28,25,0.25)', tactile: true },
    facade: { style: 'slab', walls: ['#c9b79f', '#b7987c', '#d2c2ab'], winLit: '#ffe2ab', winLit2: '#d19a5e', winDark: '#263240', winDark2: '#121821', ac: true, balcony: true, curtain: true, lit: 0.42, emuls: 1.1 },
    ground: { wall: '#2c2722', signs: ['茶餐厅', '便利店', '药房', '水果', '鲜肉', '快递'], signBgs: ['#b9372f', '#1d4f8a', '#216a4f', '#b06a1c'], awnings: ['#8f2f2c', '#1f5d55', '#264e86', '#8a6322'], interior: '#ffe0a6', interior2: '#8f5a28' },
    awnings: { colors: ['#8f2f2c', '#1f5d55', '#264e86', '#8a6322'], chance: 0.8 },
    width: [15, 23], depth: [8, 12], height: [20, 36], gap: 0.8, tallChance: 0.1, tallExtra: 6,
    face: 14, treeStep: 38, lampStep: 36,
    distantColor: '#202631', distantH: [38, 88], distantCount: 14,
    landmark: landmarkD2, towers: true
  },
  3: {
    leg: 3, seed: 20261223, zStart: -1832,
    road: { base: '#202226', bike: '#26322f' }, roadRough: 0.42,
    sidewalk: { base: '#77746e', line: 'rgba(20,20,20,0.3)', tactile: false },
    facade: { style: 'brick', walls: ['#39424f', '#44394d', '#2f3945', '#4a3b3a'], winLit: '#ffdd9a', winLit2: '#d3904f', winDark: '#1e2a3a', winDark2: '#0e141d', frame: '#15171c', neonLines: true, bars: true, ac: true, lit: 0.5, emissiveBase: 1.2 },
    ground: { wall: '#211e1c', signs: ['电子城', '数据线', '手机配件', '芯片', '维修', 'LED'], signBgs: ['#123b5c', '#7c1d4f', '#1c4f3a', '#5a2d82'], awnings: ['#1e4f66', '#7a2e3a', '#2d4a7a', '#4f5e2c'], interior: '#d6f1ff', interior2: '#5a7a95', closedRate: 0.1 },
    awnings: { colors: ['#1e4f66', '#7a2e3a', '#2d4a7a', '#4f5e2c'], chance: 0.85 },
    width: [12, 18], depth: [7, 10], height: [16, 26], gap: 0.5, tallChance: 0.16, tallExtra: 9,
    face: 14, lampStep: 40, treeStep: 0,
    verticalSigns: { chance: 0.9, defs: [
      { text: '电子城', bg: '#0e2f4f', fg: '#5fe6ff', border: '#5fe6ff', glow: '#5fe6ff', w: 1.45, h: 4.6 },
      { text: '手机配件', bg: '#4a0f2e', fg: '#ff7ac0', border: '#ff4fa3', glow: '#ff4fa3', w: 1.4, h: 5.0 },
      { text: '芯片维修', bg: '#2b1650', fg: '#d6b8ff', border: '#9a7bff', glow: '#9a7bff', w: 1.4, h: 5.0 },
      { text: '华强北', bg: '#3a1208', fg: '#ffd166', border: '#ffb03b', glow: '#ffb03b', w: 1.5, h: 5.4 }
    ] },
    distantColor: '#1a2230', distantH: [45, 95], distantCount: 16,
    landmark: landmarkD3, towers: true
  },
  4: {
    leg: 4, seed: 20261224, zStart: -2769,
    road: { base: '#1d2229', bike: '#253430' }, roadRough: 0.22,
    sidewalk: { base: '#747a7c', line: 'rgba(20,24,26,0.25)', tactile: true },
    facade: { style: 'glass', walls: ['#2b465e', '#3a556b', '#253a4e'], winLit: '#e8f5ff', winLit2: '#9fc6e8', winDark: '#18304a', winDark2: '#0b1624', frame: '#8ca0ae', lit: 0.36, emissiveBase: 0.9, rough: 0.38, metalness: 0.35 },
    ground: { wall: '#20262c', signs: ['咖啡', '轻食', '银行', '便利店', '停车', '洗车'], signBgs: ['#1f3f5c', '#2e4a3a', '#463b2c', '#333f55'], awnings: ['#1c3d55', '#2d4d43', '#3b4550', '#4a3c2b'], interior: '#e4f3ff', interior2: '#6f8ea4', closedRate: 0.3 },
    awnings: { colors: ['#1c3d55', '#2d4d43', '#3b4550', '#4a3c2b'], chance: 0.55 },
    width: [18, 27], depth: [12, 16], height: [30, 56], gap: 1.4, tallChance: 0.25, tallExtra: 16,
    face: 14, treeStep: 30, lampStep: 40,
    distantColor: '#1c2837', distantH: [55, 120], distantCount: 18,
    landmark: landmarkD4, towers: true
  },
  5: {
    leg: 5, seed: 20261225, zStart: -3706,
    road: { base: '#211f1d', bike: '#2b312c' }, roadRough: 0.36,
    sidewalk: { base: '#6e6860', line: 'rgba(25,20,16,0.32)', tactile: false },
    facade: { style: 'brick', walls: ['#5b4636', '#4a4038', '#62493f', '#50413a'], winLit: '#ffca82', winLit2: '#c97b3c', winDark: '#1d2027', winDark2: '#0e1014', bars: true, ac: true, pipes: true, lit: 0.62, emissiveBase: 1.3 },
    ground: { wall: '#2a1f17', signs: ['砂锅粥', '烤生蚝', '肠粉', '烧烤', '糖水', '便利店'], signBgs: ['#991b1b', '#b45309', '#a16207', '#7c2d12', '#0c4a6e'], awnings: ['#a33a2b', '#c78a2b', '#2b6f5e', '#8a3f2a'], interior: '#ffd08a', interior2: '#9a5522', closedRate: 0.08 },
    awnings: { colors: ['#a33a2b', '#c78a2b', '#2b6f5e', '#8a3f2a'], chance: 0.88 },
    width: [12, 18], depth: [7, 9], height: [10, 17], gap: 0.6, tallChance: 0.18, tallExtra: 8,
    face: 14, lampStep: 34, treeStep: 0, roofTank: true,
    verticalSigns: { chance: 0.7, defs: [
      { text: '砂锅粥', bg: '#5c1a12', fg: '#ffd166', border: '#ff8c42', glow: '#ff8c42', w: 1.3, h: 3.8 },
      { text: '烧烤', bg: '#3d0f0f', fg: '#ffcf7a', border: '#ff6b3d', glow: '#ff6b3d', w: 1.2, h: 3.4 },
      { text: '肠粉', bg: '#4a2b0c', fg: '#fff0c2', border: '#ffb84a', glow: '#ffb84a', w: 1.2, h: 3.4 },
      { text: '糖水', bg: '#123a35', fg: '#c8ffe8', border: '#45e6b0', glow: '#45e6b0', w: 1.2, h: 3.4 }
    ] },
    distantColor: '#1a1b22', distantH: [35, 65], distantCount: 12,
    landmark: landmarkD5, towers: true
  },
  6: {
    leg: 6, seed: 20261226, zStart: -4643,
    road: { base: '#1d1d20', bike: '#28302c' }, roadRough: 0.34,
    sidewalk: { base: '#69655f', line: 'rgba(18,16,14,0.34)', tactile: false },
    facade: { style: 'tile', walls: ['#6b5d52', '#59606a', '#75645a', '#4f5654'], winLit: '#ffd08a', winLit2: '#c78245', winDark: '#1c232b', winDark2: '#0d1116', bars: true, pipes: true, ac: true, balcony: true, lit: 0.55, emissiveBase: 1.25 },
    ground: { wall: '#231d18', signs: ['小卖部', '修车', '理发', '出租', '快餐', '糖水'], signBgs: ['#7c2d12', '#1f4f5c', '#5f3a1a', '#394a2c'], awnings: ['#7a3328', '#2b5f55', '#454c66', '#7a5a2a'], interior: '#ffd799', interior2: '#8c5a2c', closedRate: 0.3 },
    awnings: { colors: ['#7a3328', '#2b5f55', '#454c66', '#7a5a2a'], chance: 0.62 },
    width: [10, 15], depth: [8, 10], height: [16, 28], gap: 0.35, tallChance: 0.22, tallExtra: 10,
    face: 12.0, lampStep: 32, treeStep: 0,
    distantColor: '#181c25', distantH: [40, 85], distantCount: 14,
    landmark: landmarkD6, towers: true
  }
};

export function buildLongWorld(scene, renderer, { aniso = 8 } = {}) {
  const groups = {};
  const mats = {
    road: [], walk: [], facade: [], ground: [], signs: [], basic: [], lampHeads: [], water: [], glows: [], endLights: [], stallMats: [],
    curbMat: new THREE.MeshStandardMaterial({ color: 0x8b8880, roughness: 0.9 }),
    roofMat: new THREE.MeshStandardMaterial({ color: 0x4a4c50, roughness: 0.92 }),
    concreteMat: new THREE.MeshStandardMaterial({ color: 0x8d9194, roughness: 0.9, metalness: 0.02 }),
    metalMat: new THREE.MeshStandardMaterial({ color: 0x59636b, roughness: 0.45, metalness: 0.55 }),
    plazaMat: new THREE.MeshStandardMaterial({ color: 0x8a8175, roughness: 0.88 }),
    platformMat: new THREE.MeshStandardMaterial({ color: 0x9a9d9c, roughness: 0.85 }),
    storeMat: new THREE.MeshStandardMaterial({ color: 0x7b6a56, roughness: 0.86 }),
    endTowerMat: new THREE.MeshStandardMaterial({ color: 0x2d3540, roughness: 0.82 }),
    gatePillarMat: new THREE.MeshStandardMaterial({ color: 0x8c1f1a, roughness: 0.72 }),
    gateRoofMat: new THREE.MeshStandardMaterial({ color: 0x2b2520, roughness: 0.7, metalness: 0.15 }),
    gateWoodMat: new THREE.MeshStandardMaterial({ color: 0x4a2c18, roughness: 0.82 }),
    gateRoofDarkMat: new THREE.MeshStandardMaterial({ color: 0x2c241d, roughness: 0.75 }),
    poleMat: new THREE.MeshStandardMaterial({ color: 0x3c4146, roughness: 0.55, metalness: 0.45 }),
    trunkMat: new THREE.MeshStandardMaterial({ color: 0x4f3b2a, roughness: 0.95 }),
    leafMat: new THREE.MeshStandardMaterial({ color: 0x2b5a35, roughness: 0.9 }),
    banyanMat: new THREE.MeshStandardMaterial({ color: 0x1f4a2c, roughness: 0.92 }),
    woodMat: new THREE.MeshStandardMaterial({ color: 0x6e4a2a, roughness: 0.86 }),
    stoolMat: new THREE.MeshStandardMaterial({ color: 0xa83a2a, roughness: 0.72 }),
    sandMat: new THREE.MeshStandardMaterial({ color: 0xb5a07c, roughness: 0.95 }),
    boardMat: new THREE.MeshStandardMaterial({ color: 0x7d6a52, roughness: 0.9 }),
    awning: [0x8f2f2c, 0x1f5d55, 0x264e86, 0x8a6322].map(c => new THREE.MeshStandardMaterial({ color: c, roughness: 0.8 }))
  };
  mats.leafMat.side = THREE.DoubleSide;
  const skylineMat = new THREE.MeshStandardMaterial({ color: 0x252a33, roughness: 0.9 });
  const districtInfo = [];
  for (let k = 2; k <= 6; k++) {
    const cfg = DISTRICT_CFG[k];
    const rnd = mulberry(cfg.seed);
    const group = new THREE.Group();
    group.name = `long-district-${k}`;
    group.position.set(0, 0, cfg.zStart);
    group.visible = false;
    // 每个街区独立的通用材质集合（共享少量，但雨棚/招牌色独立）
    const localMats = { ...mats, awning: mats.awning };
    buildBaseStreet(group, cfg, localMats, rnd, aniso);
    const b = buildBuildings(group, cfg, localMats, rnd, aniso);
    if (cfg.verticalSigns) buildVerticalSigns(group, cfg, localMats, rnd, b.signAnchors, aniso);
    buildDistantTowers(group, cfg, localMats, rnd, aniso);
    const lights = buildStreetLamps(group, cfg, localMats, rnd);
    if (cfg.treeStep) buildTrees(group, cfg, localMats, rnd);
    const beacons = addShopSigns(group, cfg, localMats, aniso);
    cfg.landmark(group, cfg, localMats, rnd);
    buildStreetLife(group, cfg, localMats, rnd);
    scene.add(group);
    groups[k] = { group, lights, beacons, cfg, stats: { buildings: b.count, signs: b.signAnchors.length + beacons.length } };
    districtInfo.push({ leg: k, name: LONG_ROUTE_SEGMENTS[k - 1].segName, landmark: LONG_ROUTE_SEGMENTS[k - 1].landmark, zStart: cfg.zStart, buildings: b.count, beacons: beacons.length });
  }
  let current = 0;
  const tmp = new THREE.Vector3();
  const lifeDummy = new THREE.Object3D();
  const lifeLamp = new THREE.Vector3();
  const warm = { done: [], ms: 0, textures: 0 };
  // 预热单个街区（2026-12-21）：临时只显示该街区，用真实场景灯光编译它的着色器变体并上传纹理，
  // 完成后恢复可见性。D2–D5 运行时是 4 盏点光源、D6 多一盏门灯，逐个预热可精确匹配各自灯光数量的 program。
  // 传入 opts.sun / opts.hide 后同时预热「有日光阴影 / 无日光阴影」两套变体（D2 多云起无阴影），并临时隐藏
  // 经典街 sections.root / world.car，使参与编译的可见光源数量与 D2–D6 运行时完全一致——否则首次切入仍会重编译。
  function prewarm(k, renderer, camera, scene, opts = {}) {
    const g = groups[k];
    if (!g || !renderer || !scene) return null;
    const prevCurrent = current;
    const prev = {};
    for (const key of Object.keys(groups)) { prev[key] = groups[key].group.visible; groups[key].group.visible = Number(key) === Number(k); }
    const hideList = (opts.hide || []).filter(o => o && typeof o === 'object');
    const prevHide = hideList.map(o => o.visible);
    hideList.forEach(o => { o.visible = false; });
    // 预热时全部按运行时点亮状态计入，避免少算点光导致重编译
    const lightList = [];
    g.group.traverse((o) => { if (o.isLight) lightList.push([o, o.visible]); });
    lightList.forEach(([o]) => { o.visible = true; });
    const sun = opts.sun || null;
    const heroSpot = opts.heroSpot || null;
    const prevSunCast = sun ? sun.castShadow : null;
    const prevSpotVis = heroSpot ? heroSpot.visible : null;
    // 光照组合决定 program 变体：sun.castShadow × heroSpot.visible（D1 晴/白天与 D2–D6 各章天气不同）
    // 长局 heroSpot 设为 alwaysVisible 后恒为 true，不再编译隐藏变体
    const keepSpot = !!(heroSpot && heroSpot.userData && heroSpot.userData.alwaysVisible);
    const combos = [];
    if (sun && heroSpot) {
      for (const sc of [!!prevSunCast, !prevSunCast]) for (const sv of (keepSpot ? [true] : [!!prevSpotVis, !prevSpotVis])) combos.push([sc, sv]);
    } else if (sun) {
      combos.push([!!prevSunCast], [!prevSunCast]);
    } else {
      combos.push([]);
    }
    const t0 = performance.now();
    let texCount = 0;
    let programs = 0;
    // three r160 的 renderer.compile(scene, camera, targetScene) 会把 targetScene 和 scene 两处灯光都计入；
    // 直接把真实场景当 targetScene 会让本街区 4/5 盏点光重复计一遍（17 变成 21），编译出的 program 运行时命中不了。
    // 这里用一个只含「基础场景灯光」的轻量 targetScene，g.group 自身遍历时再补上本街区灯，数量与运行时一致。
    const base = { point: 0, spot: 0, dir: 0, hemi: 0, amb: 0 };
    (function walk(o) {
      if (o === g.group || !o.visible) return;
      if (o.isPointLight) base.point++;
      else if (o.isSpotLight) base.spot++;
      else if (o.isDirectionalLight) base.dir++;
      else if (o.isHemisphereLight) base.hemi++;
      else if (o.isAmbientLight) base.amb++;
      for (const c of o.children) walk(c);
    })(scene);
    const ws = new THREE.Scene();
    // scene 级渲染状态决定 envMap / fog / 色调映射等 program 参数，必须与真实场景对齐，否则预热编译出的是另一套变体
    ws.environment = scene.environment;
    ws.environmentIntensity = scene.environmentIntensity;
    ws.environmentRotation = scene.environmentRotation;
    ws.background = scene.background;
    ws.backgroundBlurriness = scene.backgroundBlurriness;
    ws.backgroundIntensity = scene.backgroundIntensity;
    ws.backgroundRotation = scene.backgroundRotation;
    ws.fog = scene.fog;
    const dirDummies = [];
    for (let i = 0; i < base.dir; i++) { const l = new THREE.DirectionalLight(0xffffff, 1); l.castShadow = false; ws.add(l); dirDummies.push(l); }
    for (let i = 0; i < base.point; i++) ws.add(new THREE.PointLight(0xffffff, 1));
    const spotDummies = [];
    for (let i = 0; i < base.spot; i++) { const l = new THREE.SpotLight(0xffffff, 1); ws.add(l); spotDummies.push(l); }
    for (let i = 0; i < base.hemi; i++) ws.add(new THREE.HemisphereLight(0xffffff, 0x333333, 1));
    for (let i = 0; i < base.amb; i++) ws.add(new THREE.AmbientLight(0xffffff, 1));
    const prevRT = renderer.getRenderTarget();
    const warmRT = new THREE.WebGLRenderTarget(4, 4);
    renderer.setRenderTarget(warmRT);
    const extras = (opts.extras || []).filter(o => o && typeof o.traverse === 'function');
    const compileRoot = extras.length ? {
      traverse(cb) { g.group.traverse(cb); for (const o of extras) o.traverse(cb); },
      traverseVisible(cb) { g.group.traverseVisible(cb); }
    } : g.group;
    try {
      for (const combo of combos) {
        if (sun) sun.castShadow = combo[0];
        if (heroSpot) heroSpot.visible = combo[1];
        if (dirDummies.length) dirDummies[0].castShadow = combo[0];
        if (spotDummies.length && combo.length > 1) spotDummies[spotDummies.length - 1].visible = combo[1];
        renderer.compile(compileRoot, camera, ws);
        programs++;
      }
      const seen = new Set();
      g.group.traverse((o) => {
        const mat = o.material;
        if (!mat) return;
        const list = Array.isArray(mat) ? mat : [mat];
        for (const m of list) {
          for (const key in m) {
            const v = m[key];
            if (v && v.isTexture && !seen.has(v)) { seen.add(v); try { renderer.initTexture(v); texCount++; } catch (e) {} }
          }
        }
      });
    } finally {
      renderer.setRenderTarget(prevRT);
      warmRT.dispose();
      if (sun) sun.castShadow = prevSunCast;
      if (heroSpot) heroSpot.visible = prevSpotVis;
      for (const [o, v] of lightList) o.visible = v;
      for (let i = 0; i < hideList.length; i++) hideList[i].visible = prevHide[i];
      for (const key of Object.keys(groups)) groups[key].group.visible = prev[key];
      current = prevCurrent;
    }
    const ms = +(performance.now() - t0).toFixed(1);
    const rec = { district: Number(k), ms, textures: texCount, programs };
    if (!warm.done.some(x => x.district === Number(k))) warm.done.push(rec);
    warm.ms = +(warm.ms + ms).toFixed(1);
    warm.textures += texCount;
    return rec;
  }
  function setDistrict(d) {
    const dd = Number(d) || 0;
    if (dd === current) return;
    current = dd;
    for (const k of Object.keys(groups)) {
      const on = Number(k) === dd;
      groups[k].group.visible = on;
    }
  }
  function applyPreset(preset) {
    if (!preset) return;
    const wGlow = clamp01((preset.windowGlow ?? 1) / 1.2) * 3.0;
    const sGlow = clamp01((preset.shopGlow ?? 1) / 1.2) * 3.0;
    const neon = clamp01(preset.neon ?? 1);
    for (const m of mats.facade) m.emissiveIntensity = (m.userData.emissiveBase ?? 1) * Math.max(0.06, wGlow);
    for (const m of mats.ground) m.emissiveIntensity = (m.userData.emissiveBase ?? 1) * Math.max(0.08, sGlow);
    for (const m of mats.signs) m.color.setScalar(0.62 + neon * 0.55);
    for (const m of mats.basic) m.color.setScalar ? null : null;
    for (const m of mats.lampHeads) m.color.setScalar(0.55 + (preset.lamp?.panel ?? 1) * 1.2);
    for (const m of mats.glows) m.opacity = clamp01(0.2 + (preset.shopGlow ?? 1) * 0.35);
    const plLight = preset.lamp?.light ?? 18;
    for (const k of Object.keys(groups)) {
      for (const l of groups[k].lights) l.intensity = Math.max(0, plLight * 0.7);
      for (const l of mats.endLights) { l.intensity = Math.max(0, (preset.lamp?.light ?? 18) * 0.9); l.userData.baseInt = l.intensity; }
    }
    // 雨天路面更湿更亮：roughness 随天气降低（D3–D6 的湿路反光）
    const wet = clamp01(preset.rain ?? preset.wetness ?? 0);
    for (const m of mats.road) m.roughness = Math.max(0.16, (m.userData.dryRough ?? 0.72) - wet * 0.42);
    for (const m of mats.water) m.emissiveIntensity = 0.25 + neon * 0.3;
  }
  // 记录初始干路粗糙度
  for (const m of mats.road) m.userData.dryRough = m.roughness;
  function update(vdt, time, camera, state) {
    const g = current && groups[current];
    if (!g) return;
    // 招牌/灯带轻微呼吸 & 水面闪动
    const pulse = 0.85 + Math.sin(time * 2.1) * 0.1;
    for (const m of mats.glows) m.opacity = Math.min(0.85, (m.userData.baseOpacity ?? 0.5) * pulse);
    for (const m of mats.water) m.emissiveIntensity = 0.3 + Math.sin(time * 1.7) * 0.08;
    for (const l of mats.endLights) {
      l.visible = current === 6;
      if (current === 6) l.intensity = Math.max(0, (l.userData.baseInt ?? l.intensity) * (0.9 + 0.1 * Math.sin(time * 2.1)));
    }
    // 每街区动态元素：D3 电子屏呼吸/雨棚灯带、D4 涵洞爆闪/LED、D5 夜市灯泡/串灯、D6 门口暖灯闪烁
    const dyn = g.group.userData.dyn || {};
    if (current === 3 && dyn.screenMat) {
      const k = 0.84 + 0.12 * Math.sin(time * 2.6) + 0.04 * Math.sin(time * 7.3);
      dyn.screenMat.color.setRGB(k * 0.92, k, Math.min(1.12, k * 1.1));
      if (dyn.stripMat) dyn.stripMat.color.setScalar(0.78 + 0.16 * Math.sin(time * 3.4 + 1.1));
    } else if (current === 4 && dyn.warnMat) {
      const blink = Math.sin(time * 11) > 0.1 ? 1 : 0.26;
      dyn.warnMat.color.setRGB(blink, 0.69 * blink, 0.125 * blink);
      if (dyn.ledMat) dyn.ledMat.color.setScalar(0.88 + 0.08 * Math.sin(time * 4.2));
    } else if (current === 5 && dyn.bulbMat) {
      dyn.bulbMat.color.setRGB(1, 0.77 + 0.13 * Math.sin(time * 2.7), 0.38 + 0.1 * Math.sin(time * 5.1 + 0.7));
      if (dyn.strMat) dyn.strMat.color.setRGB(1, 0.69 + 0.13 * Math.sin(time * 2.1 + 1.3), 0.3);
    } else if (current === 6 && dyn.doorMat) {
      const k = 0.8 + 0.18 * Math.sin(time * 1.9) + (Math.sin(time * 13) > 0.93 ? 0.12 : 0);
      dyn.doorMat.color.setRGB(k, k * 0.78, k * 0.42);
    }
    // 街区生命：行人沿两侧人行道往返、部分撑伞；4 辆迎面电鸡车流带车灯
    const life = g.group.userData.life;
    if (life && life.meshes) {
      const dt = Math.max(0, Math.min(0.1, vdt || 0));
      const { body, head, umb, veh, lamp } = life.meshes;
      for (let i = 0; i < life.peds.length; i++) {
        const p = life.peds[i];
        p.z += p.v * dt;
        if (p.z > -8) p.z = -930; else if (p.z < -930) p.z = -8;
        const bob = Math.abs(Math.sin(time * (4.6 + Math.abs(p.v) * 2.4) + p.phase)) * 0.04;
        lifeDummy.position.set(p.x, bob, p.z);
        lifeDummy.rotation.set(0, p.v > 0 ? 0 : PI, p.lean);
        lifeDummy.scale.set(1, 1, 1);
        lifeDummy.updateMatrix();
        body.setMatrixAt(i, lifeDummy.matrix);
        head.setMatrixAt(i, lifeDummy.matrix);
        if (p.umb) {
          umb.setMatrixAt(i, lifeDummy.matrix);
        } else {
          lifeDummy.position.set(p.x, -10, p.z - 500);
          lifeDummy.rotation.set(0, 0, 0);
          lifeDummy.scale.set(0.001, 0.001, 0.001);
          lifeDummy.updateMatrix();
          umb.setMatrixAt(i, lifeDummy.matrix);
        }
      }
      body.instanceMatrix.needsUpdate = true; head.instanceMatrix.needsUpdate = true; umb.instanceMatrix.needsUpdate = true;
      for (let i = 0; i < life.vehicles.length; i++) {
        const v = life.vehicles[i];
        v.z += v.v * dt;
        if (v.z > -4) v.z = -930;
        lifeDummy.position.set(v.x, 0, v.z);
        lifeDummy.rotation.set(0, Math.sin(time * 1.7 + v.phase) * 0.03, 0);
        lifeDummy.scale.set(1, 1, 1);
        lifeDummy.updateMatrix();
        veh.setMatrixAt(i, lifeDummy.matrix);
        lifeLamp.set(0, 0.98, 0.8).applyQuaternion(lifeDummy.quaternion).add(lifeDummy.position);
        lifeDummy.position.copy(lifeLamp);
        lifeDummy.rotation.set(0, 0, 0);
        lifeDummy.updateMatrix();
        lamp.setMatrixAt(i, lifeDummy.matrix);
      }
      veh.instanceMatrix.needsUpdate = true; lamp.instanceMatrix.needsUpdate = true;
    }
  }
  function info() {
    const visible = current ? [current] : [];
    const curG = current && groups[current] ? groups[current].group : null;
    const life = curG && curG.userData.life ? curG.userData.life : null;
    const dyn = curG && curG.userData.dyn ? curG.userData.dyn : null;
    return {
      districts: districtInfo.slice(), current, visible, groups: Object.keys(groups).map(Number),
      beacons: Object.values(groups).flatMap(g => g.beacons.map(b => ({ ...b, leg: g.cfg.leg }))),
      totalBuildings: districtInfo.reduce((a, b) => a + b.buildings, 0),
      features: curG ? (curG.userData.features || {}) : {},
      life: current && life ? { district: current, pedestrians: life.peds.length, vehicles: life.vehicles.length, umbrellas: life.counts.umbrellas, dynamicElements: dyn ? Object.keys(dyn).length : 0 } : null,
      warm: { done: warm.done.slice(), ms: warm.ms, textures: warm.textures }
    };
  }
  function districtAt(z) {
    if (z > -895) return 1;
    for (let k = 2; k <= 6; k++) if (z <= DISTRICT_CFG[k].zStart && z > DISTRICT_CFG[k].zStart - ROAD_LEN) return k;
    return 6;
  }
  return { groups, setDistrict, applyPreset, update, info, districtAt, prewarm, get current() { return current; } };
}