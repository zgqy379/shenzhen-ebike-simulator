import * as THREE from 'three';
import { SHOP_SPOTS, mulberry32 } from './sim.js';

// 街景道具层（2026-12-20 内容深度补强 · 体量与重复度 / 角色与画面细节）
// 800 m 经典街区原来只有建筑+树+店铺，两侧人行道偏空。本模块用 InstancedMesh 常驻三类东西：
//  1) 常驻街道家具（base）：垃圾桶、消防栓、共享单车群、护柱、花箱、A 字立牌、公交长椅、雪糕筒
//  2) 长局夜市摊（nightMarket）：只在全程线第 4 趟起出现（17:45 起摆摊 → 入夜亮灯 → 雷暴/台风收棚），
//     带暖灯、蒸汽粒子、摊桌货品；对应「第 5 趟 入夜雷暴」章节文案「村口烧烤摊支起雨棚」
//  3) 台风备防（typhoonPrep）：只在全程线第 6 趟「台风前收工」出现——店门口沙袋、收起的棚布、倒伏的共享单车、警示围挡
// 全部不参与碰撞（氛围层），不投影以省性能；update() 根据长局进度/天气/时钟切换变体。
export function createStreetDressing(scene) {
  const rnd = mulberry32(0x5eed5120);
  const y0 = 0.142;
  const root = new THREE.Group(); root.name = 'street-dressing'; scene.add(root);
  const makeGroup = (name) => { const g = new THREE.Group(); g.name = name; root.add(g); return g; };
  const gBase = makeGroup('dressing-base');
  const gMarket = makeGroup('dressing-night-market');
  const gTyphoon = makeGroup('dressing-typhoon-prep');
  const col = new THREE.Color();
  const d = new THREE.Object3D();
  const nearShop = (z, pad = 3.2) => SHOP_SPOTS.some(s => Math.abs(s.z - z) < pad);
  const avoidShop = (z) => { let zz = z; for (let k = 0; k < 4 && nearShop(zz); k++) zz += 6; return zz; };

  function inst(group, geo, mat, list, { colors = null, cast = false, name = '' } = {}) {
    const m = new THREE.InstancedMesh(geo, mat, list.length);
    for (let i = 0; i < list.length; i++) {
      const t = list[i];
      d.position.set(t.x, t.y, t.z);
      d.rotation.set(t.rx || 0, t.ry || 0, t.rz || 0);
      d.scale.set(t.sx ?? 1, t.sy ?? 1, t.sz ?? 1);
      d.updateMatrix();
      m.setMatrixAt(i, d.matrix);
      if (colors) { col.setHex(Array.isArray(colors) ? colors[i % colors.length] : colors); m.setColorAt(i, col); }
    }
    if (colors && m.instanceColor) m.instanceColor.needsUpdate = true;
    m.frustumCulled = false; m.castShadow = cast; m.receiveShadow = false;
    if (name) m.name = name;
    group.add(m);
    return m;
  }
  const std = (color, o = {}) => new THREE.MeshStandardMaterial({ color, roughness: 0.78, metalness: 0.05, ...o });
  const whiteStd = (o = {}) => new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.72, metalness: 0.04, ...o });

  // ---------------- 1) 常驻街道家具 ----------------
  const mats = {
    binMat: whiteStd({ roughness: 0.62 }), metal: std(0x3a3f47, { roughness: 0.45, metalness: 0.55 }),
    hydrant: whiteStd({ roughness: 0.55, metalness: 0.15 }), bikeFrame: whiteStd({ roughness: 0.55, metalness: 0.2 }),
    tire: std(0x16181c, { roughness: 0.9 }), bollard: std(0x2b3038, { roughness: 0.5, metalness: 0.35 }),
    planter: std(0x6c6a64, { roughness: 0.9 }), bush: whiteStd({ roughness: 0.88 }), wood: whiteStd({ roughness: 0.82 }),
    board: whiteStd({ roughness: 0.7 }), cone: std(0xf05a1c, { roughness: 0.6, emissive: 0xff4a10, emissiveIntensity: 0.12 }),
    sand: std(0xc8b48a, { roughness: 0.95 }), tarp: whiteStd({ roughness: 0.7, side: THREE.DoubleSide }),
    stallPole: std(0x8a8f96, { roughness: 0.45, metalness: 0.5 }), goods: whiteStd({ roughness: 0.7 }),
    bulb: new THREE.MeshStandardMaterial({ color: 0xfff0cc, emissive: 0xffb45a, emissiveIntensity: 2.4, roughness: 0.4 }),
    barrier: whiteStd({ roughness: 0.6 }), warn: std(0xf2c21a, { roughness: 0.6, emissive: 0xf2a81a, emissiveIntensity: 0.2 })
  };
  // 垃圾桶（每 ~36 m 一个，绿/蓝可回收交替）
  const bins = []; for (let k = 0; k < 21; k++) { const side = k % 2 ? 1 : -1; const z = avoidShop(30 - k * 37 + (rnd() - 0.5) * 9); bins.push({ x: side * (10.42 + rnd() * 0.12), y: y0 + 0.36, z, ry: rnd() * 6 }); }
  inst(gBase, new THREE.CylinderGeometry(0.23, 0.19, 0.72, 10), mats.binMat, bins, { colors: [0x2e7d4f, 0x2a5d8f, 0x2e7d4f, 0x3a6b55], name: 'trash-bins' });
  inst(gBase, new THREE.CylinderGeometry(0.255, 0.245, 0.075, 10), mats.metal, bins.map(b => ({ ...b, y: b.y + 0.39 })), { name: 'trash-bin-lids' });
  // 消防栓（红）
  const hyd = []; for (let k = 0; k < 9; k++) { const side = k % 2 ? -1 : 1; hyd.push({ x: side * (10.3 + rnd() * 0.08), y: y0 + 0.27, z: avoidShop(18 - k * 88 + rnd() * 14), ry: rnd() * 3 }); }
  inst(gBase, new THREE.CylinderGeometry(0.1, 0.125, 0.54, 8), mats.hydrant, hyd, { colors: 0xb42a22, name: 'hydrants' });
  inst(gBase, new THREE.CylinderGeometry(0.13, 0.1, 0.09, 8), mats.hydrant, hyd.map(h => ({ ...h, y: h.y + 0.3 })), { colors: 0xb42a22, name: 'hydrant-caps' });
  // 共享单车群（12 处 × 3 辆，黄/蓝/青三色）
  const bikeWheels = [], bikeFrames = [], bikeSeats = [], bikeBaskets = [], bikeColors = [0xe8b81c, 0x2f6fd0, 0x25a6a0, 0xe8b81c, 0x2f6fd0];
  for (let c = 0; c < 12; c++) {
    const side = c % 2 ? 1 : -1; const cz = avoidShop(12 - c * 66 + (rnd() - 0.5) * 12); const cx = side * (10.62 + rnd() * 0.18);
    const ry = (side > 0 ? 0 : Math.PI) + (rnd() - 0.5) * 0.14;
    for (let b = 0; b < 3; b++) {
      const bx = cx + (rnd() - 0.5) * 0.12, bz = cz + (b - 1) * 0.58, tilt = (rnd() - 0.5) * 0.12;
      const cIdx = (c * 3 + b) % bikeColors.length;
      bikeWheels.push({ x: bx, y: y0 + 0.3, z: bz - 0.46, ry, rz: tilt });
      bikeWheels.push({ x: bx, y: y0 + 0.3, z: bz + 0.46, ry, rz: tilt });
      bikeFrames.push({ x: bx, y: y0 + 0.6, z: bz, ry, rz: tilt });
      bikeSeats.push({ x: bx + Math.sin(ry) * -0.2, y: y0 + 0.95, z: bz + Math.cos(ry) * -0.2, ry, rz: tilt });
      bikeBaskets.push({ x: bx + Math.sin(ry) * 0.42, y: y0 + 0.82, z: bz + Math.cos(ry) * 0.42, ry, rz: tilt });
      bikeFrames.colorIdx = cIdx;
    }
  }
  // 2026-12-20 模型精度（审计 S3）：共享单车轮胎 5,12 → 8,20 分段（圆轮廓），实例数/计数口径不变
  const bikeWheelGeo = new THREE.TorusGeometry(0.27, 0.035, 8, 20); bikeWheelGeo.rotateY(Math.PI / 2);
  inst(gBase, bikeWheelGeo, mats.tire, bikeWheels, { name: 'bike-wheels' });
  inst(gBase, new THREE.BoxGeometry(0.05, 0.1, 1.02), mats.bikeFrame, bikeFrames, { colors: bikeColors, name: 'bike-frames' });
  inst(gBase, new THREE.BoxGeometry(0.16, 0.045, 0.38), mats.tire, bikeFrames.map(f => ({ ...f, y: f.y + 0.35, x: f.x + Math.sin(f.ry) * -0.2, z: f.z + Math.cos(f.ry) * -0.2 })), { name: 'bike-saddles' });
  inst(gBase, new THREE.BoxGeometry(0.34, 0.03, 0.035), mats.metal, bikeFrames.map(f => ({ ...f, y: f.y + 0.34, x: f.x + Math.sin(f.ry) * 0.44, z: f.z + Math.cos(f.ry) * 0.44 })), { name: 'bike-handlebars' });
  inst(gBase, new THREE.BoxGeometry(0.28, 0.2, 0.24), mats.bikeFrame, bikeBaskets, { colors: [0x23272e, 0x1d2228], name: 'bike-baskets' });
  // 护柱（步行街两端 + 人行道缘）
  const bols = [];
  for (let k = 0; k < 8; k++) { bols.push({ x: -8.35 + k * 2.38, y: y0 + 0.36, z: -521.5 }); bols.push({ x: -8.35 + k * 2.38, y: y0 + 0.36, z: -659.5 }); }
  for (let k = 0; k < 12; k++) { const side = k % 2 ? 1 : -1; bols.push({ x: side * 10.15, y: y0 + 0.36, z: avoidShop(0 - k * 62 + 20) }); }
  inst(gBase, new THREE.CylinderGeometry(0.065, 0.075, 0.72, 8), mats.bollard, bols, { name: 'bollards' });
  inst(gBase, new THREE.CylinderGeometry(0.07, 0.07, 0.07, 8), mats.warn, bols.map(b => ({ ...b, y: b.y + 0.22 })), { name: 'bollard-bands' });
  // 花箱（长条 + 灌木球）
  const planters = [];
  for (let k = 0; k < 16; k++) { const side = k % 2 ? -1 : 1; const z = avoidShop(28 - k * 49 + (rnd() - 0.5) * 8); planters.push({ x: side * (10.78 + rnd() * 0.12), y: y0 + 0.28, z, ry: (rnd() - 0.5) * 0.14, sx: 1, sy: 1, sz: 1 + rnd() * 0.5 }); }
  inst(gBase, new THREE.BoxGeometry(0.52, 0.56, 1.5), mats.planter, planters, { name: 'planters' });
  inst(gBase, new THREE.SphereGeometry(0.24, 7, 5), mats.bush, planters.map(p => ({ x: p.x, y: y0 + 0.66, z: p.z - 0.35, ry: p.ry, sy: 0.72, sx: 1.15 })).concat(planters.map(p => ({ x: p.x, y: y0 + 0.64, z: p.z + 0.38, ry: p.ry, sy: 0.64, sx: 1.0 }))), { colors: [0x244f2c, 0x2c5a34, 0x1f4828, 0x355e30], name: 'planter-bushes' });
  // A 字立牌（店门口）
  const boards = [];
  for (let k = 0; k < 14; k++) { const side = k % 2 ? -1 : 1; const z = avoidShop(8 - k * 56 + rnd() * 12); const x = side * (10.92 + rnd() * 0.12); boards.push({ x, y: y0 + 0.42, z, ry: (side > 0 ? 0.5 : -0.5) + (rnd() - 0.5) * 0.5 }); }
  inst(gBase, new THREE.BoxGeometry(0.5, 0.8, 0.035), mats.board, boards.map(b => ({ ...b, rx: 0.2 })), { colors: [0x1f2a36, 0x6a2f2a, 0xd6a41e, 0x24423c, 0x2a2d33], name: 'a-signs' });
  inst(gBase, new THREE.BoxGeometry(0.5, 0.8, 0.035), mats.board, boards.map(b => ({ ...b, y: b.y - 0.03, z: b.z - 0.24, rx: -0.2 })), { colors: [0x1f2a36, 0x6a2f2a, 0xd6a41e, 0x24423c, 0x2a2d33], name: 'a-signs-back' });
  inst(gBase, new THREE.BoxGeometry(0.38, 0.16, 0.012), mats.warn, boards.map(b => ({ ...b, z: b.z + 0.09, y: b.y + 0.12, rx: 0.2 })), { name: 'a-sign-stickers' });
  // 长椅（公交站/店门口，木条座 + 铸铁脚）
  const benches = [];
  for (let k = 0; k < 9; k++) { const side = k % 2 ? 1 : -1; benches.push({ x: side * (11.18 + (k % 3) * 0.06), y: y0 + 0.44, z: avoidShop(12 - k * 84 + rnd() * 20), ry: side > 0 ? Math.PI / 2 : -Math.PI / 2 }); }
  inst(gBase, new THREE.BoxGeometry(0.46, 0.07, 1.5), mats.wood, benches, { colors: [0x8a633c, 0x7a5734, 0x94703f], name: 'benches' });
  inst(gBase, new THREE.BoxGeometry(0.07, 0.42, 1.5), mats.wood, benches.map(b => ({ ...b, y: b.y + 0.36, x: b.x + (Math.cos(b.ry) * 0.22), z: b.z - Math.sin(b.ry) * 0.22, rx: -0.12 })), { colors: [0x8a633c, 0x7a5734, 0x94703f], name: 'bench-backs' });
  inst(gBase, new THREE.BoxGeometry(0.4, 0.42, 0.08), mats.bollard, benches.flatMap(b => [0.62, -0.62].map(o => ({ x: b.x, y: y0 + 0.21, z: b.z + o, ry: b.ry }))), { name: 'bench-legs' });
  // 雪糕筒（S3 路口导流 + S4 步行街入口）
  const cones = [];
  for (let k = 0; k < 6; k++) cones.push({ x: 6.9 - k * 0.12, y: y0 + 0.26, z: -214 - k * 1.5 + (rnd() - 0.5) * 0.3 });
  for (let k = 0; k < 5; k++) cones.push({ x: (k % 2 ? 1 : -1) * (8.05 + (k % 3) * 0.35), y: y0 + 0.26, z: -516 - (k % 2) * 1.1 });
  for (let k = 0; k < 4; k++) cones.push({ x: -7.9 + k * 0.55, y: y0 + 0.26, z: -662 + (rnd() - 0.5) * 0.4 });
  inst(gBase, new THREE.ConeGeometry(0.17, 0.5, 8), mats.cone, cones, { name: 'traffic-cones' });
  inst(gBase, new THREE.BoxGeometry(0.36, 0.04, 0.36), mats.cone, cones.map(c => ({ ...c, y: y0 + 0.02 })), { name: 'cone-bases' });

  // ---------------- 2) 长局夜市摊（第 4 趟起出现；入夜亮灯） ----------------
  const stallZ = [-536, -562, -588, -616, -684, -714];
  const canopies = [], poles = [], tables = [], goods = [], bulbs = [], steamSeeds = [];
  const canopyCols = [0xc2482a, 0x256a8a, 0xd6a41e, 0x3a7a5a, 0xb03a3a, 0x4a5a9a];
  stallZ.forEach((z, idx) => {
    const side = idx % 2 ? 1 : -1; const x = side * 11.08;
    const ry = side > 0 ? -Math.PI / 2 : Math.PI / 2;
    canopies.push({ x, y: y0 + 2.22, z, ry, rx: 0.06, sx: 1.0, sz: 1.7 });
    for (const ox of [-0.95, 0.95]) for (const oz of [-0.58, 0.58]) poles.push({ x: x + ox, y: y0 + 1.1, z: z + oz });
    tables.push({ x, y: y0 + 0.72, z, ry });
    for (let g = 0; g < 4; g++) goods.push({ x: x + (g - 1.5) * 0.4 + (rnd() - 0.5) * 0.08, y: y0 + 1.09, z: z + (rnd() - 0.5) * 0.32, ry: rnd() * 3, sx: 1, sy: 1, sz: 1 });
    for (let b = 0; b < 3; b++) bulbs.push({ x, y: y0 + 1.96, z: z + (b - 1) * 0.6 });
    for (let s = 0; s < 5; s++) steamSeeds.push({ x: x - side * 0.25 + (rnd() - 0.5) * 0.4, y: y0 + 1.0, z: z + (rnd() - 0.5) * 0.9, phase: rnd() * 6, speed: 0.35 + rnd() * 0.3 });
  });
  inst(gMarket, new THREE.BoxGeometry(1.55, 0.07, 2.35), mats.tarp, canopies, { colors: canopyCols, name: 'stall-canopies' });
  inst(gMarket, new THREE.CylinderGeometry(0.028, 0.028, 2.2, 6), mats.stallPole, poles, { name: 'stall-poles' });
  inst(gMarket, new THREE.BoxGeometry(0.95, 0.08, 1.9), mats.wood, tables.map(t => ({ ...t, y: t.y + 0.25 })), { colors: [0x7a5a36, 0x6a4a2c], name: 'stall-tables' });
  inst(gMarket, new THREE.BoxGeometry(0.75, 0.86, 1.8), mats.tarp, tables.map(t => ({ ...t, y: y0 + 0.48 })), { colors: [0x33414e, 0x4a3a34], name: 'stall-table-drapes' });
  const goodsGeo = new THREE.BoxGeometry(0.32, 0.13, 0.3);
  inst(gMarket, goodsGeo, mats.goods, goods, { colors: [0xd6a41e, 0xc2502a, 0xe8d8a8, 0x3f7a52, 0xb03a3a, 0xe0e0d0], name: 'stall-goods' });
  inst(gMarket, new THREE.SphereGeometry(0.075, 8, 6), mats.bulb, bulbs, { name: 'stall-bulbs' });
  // 两个暖色点光（常驻场景、隐藏时强度为 0，避免运行时增减光源触发着色器重编译）
  const marketLights = [-574, -700].map(z => {
    const l = new THREE.PointLight(0xffb060, 0, 16, 1.8);
    l.position.set(0, y0 + 2.3, z); l.visible = true; root.add(l); return l;
  });
  // 蒸汽粒子（夜市摊热锅上升的白色水汽）
  const steamPos = new Float32Array(steamSeeds.length * 3);
  const steamGeo = new THREE.BufferGeometry(); steamGeo.setAttribute('position', new THREE.BufferAttribute(steamPos, 3));
  const steamMat = new THREE.PointsMaterial({ color: 0xfff2dd, size: 0.26, transparent: true, opacity: 0.3, depthWrite: false, sizeAttenuation: true });
  const steam = new THREE.Points(steamGeo, steamMat); steam.frustumCulled = false; steam.name = 'stall-steam'; gMarket.add(steam);
  gMarket.visible = false;

  // ---------------- 3) 台风备防（第 6 趟「台风前收工」） ----------------
  const sandbags = [];
  for (let k = 0; k < 7; k++) {
    const sp = SHOP_SPOTS[k];
    for (let s = 0; s < 4; s++) sandbags.push({ x: sp.side === 'L' ? -11.42 + (s % 2) * 0.22 : 11.42 - (s % 2) * 0.22, y: y0 + 0.1 + Math.floor(s / 2) * 0.19, z: sp.z - 2.1 - (s % 2) * 0.12 + Math.floor(s / 2) * 0.42, ry: (rnd() - 0.5) * 0.4, sx: 1, sy: 1, sz: 1.05 });
  }
  for (let k = 0; k < 6; k++) { const side = k % 2 ? 1 : -1; sandbags.push({ x: side * 10.35, y: y0 + 0.1, z: -530 - k * 42, ry: rnd() * 3 }); }
  inst(gTyphoon, new THREE.BoxGeometry(0.52, 0.17, 0.34), mats.sand, sandbags, { name: 'sandbags' });
  // 收起的棚布 / 压着沙袋的雨布（盖在夜市摊位置）
  const tarps = stallZ.map((z, idx) => ({ x: (idx % 2 ? 1 : -1) * 11.05, y: y0 + 0.36, z, ry: (idx % 2 ? 1 : -1) * 0.12, sx: 0.95, sy: 0.5, sz: 1.75 }));
  inst(gTyphoon, new THREE.BoxGeometry(1.15, 0.55, 1.95), mats.tarp, tarps, { colors: [0x2f4a6a, 0x4a4436, 0x384f66, 0x5a4632, 0x2f4a6a, 0x4a4436], name: 'stall-tarps' });
  // 倒伏的共享单车（被台风吹倒在人行道上）
  const fallenW = [], fallenF = [], fallenB = [];
  for (let k = 0; k < 7; k++) {
    const side = k % 2 ? 1 : -1; const z = avoidShop(-32 - k * 96 + rnd() * 14); const x = side * (10.9 + rnd() * 0.18); const ry = rnd() * 6.28;
    const fx = x, fy = y0 + 0.14, fz = z;
    fallenF.push({ x: fx, y: fy + 0.09, z: fz, ry, rz: Math.PI / 2 * 0.92 });
    for (const o of [-0.46, 0.46]) fallenW.push({ x: fx + Math.sin(ry) * o, y: fy + 0.1, z: fz + Math.cos(ry) * o, ry, rx: Math.PI / 2 * 0.9 });
    fallenB.push({ x: fx + Math.sin(ry) * 0.42, y: fy + 0.3, z: fz + Math.cos(ry) * 0.42, ry, rx: 1.0 });
  }
  inst(gTyphoon, bikeWheelGeo, mats.tire, fallenW, { name: 'fallen-bike-wheels' });
  inst(gTyphoon, new THREE.BoxGeometry(0.05, 0.1, 1.02), mats.bikeFrame, fallenF, { colors: bikeColors, name: 'fallen-bike-frames' });
  inst(gTyphoon, new THREE.BoxGeometry(0.28, 0.2, 0.24), mats.bikeFrame, fallenB, { colors: [0x23272e], name: 'fallen-bike-baskets' });
  // 警示围挡（红白/黄黑条，摆在低洼路口与步行街入口）
  const bars = [];
  for (let k = 0; k < 8; k++) { const z = [-30, -128, -244, -358, -474, -522, -598, -662][k]; const side = k % 2 ? 1 : -1; bars.push({ x: side * 10.4, y: y0 + 0.52, z, ry: 0.12 * (k % 2 ? 1 : -1) }); }
  inst(gTyphoon, new THREE.BoxGeometry(0.95, 0.2, 0.05), mats.barrier, bars.map(b => ({ ...b, y: b.y + 0.26 })), { colors: [0xf2c21a, 0xe6e2d8, 0xf2c21a], name: 'flood-barriers' });
  inst(gTyphoon, new THREE.BoxGeometry(1.0, 0.12, 0.05), mats.warn, bars.map(b => ({ ...b, y: b.y - 0.02 })), { colors: [0xc2382a, 0x2a2d33, 0xc2382a], name: 'flood-barrier-stripes' });
  inst(gTyphoon, new THREE.BoxGeometry(0.07, 0.86, 0.07), mats.stallPole, bars.flatMap(b => [-0.4, 0.4].map(o => ({ x: b.x + o, y: y0 + 0.43, z: b.z }))), { name: 'flood-barrier-legs' });
  gTyphoon.visible = false;

  const S = { long: false, leg: 1, condition: 'clear', clockSec: 15.5 * 3600, nightMarket: false, marketLit: false, typhoonPrep: false };
  function applyVariant(ctx) {
    const long = !!ctx.long;
    const leg = ctx.leg || 1;
    const cond = ctx.condition || 'clear';
    const clock = ctx.clockSec ?? 15.5 * 3600;
    const typhoonPrep = long && (leg >= 6 || cond === 'typhoon');
    const nightMarket = long && leg >= 4 && !typhoonPrep; // 第 4 趟暴雨摆摊（棚布挡雨）→ 第 5 趟雷暴夜市亮灯 → 第 6 趟台风收棚
    const marketLit = nightMarket && (clock >= 18.0 * 3600 || leg >= 5 || cond === 'thunder');
    S.long = long; S.leg = leg; S.condition = cond; S.clockSec = clock;
    S.nightMarket = nightMarket; S.marketLit = marketLit; S.typhoonPrep = typhoonPrep;
    gMarket.visible = nightMarket;
    gTyphoon.visible = typhoonPrep;
    // 台风备防时摊位换成雨布堆，不再重复出现棚架
    if (typhoonPrep) { /* gMarket 已隐藏 */ }
    mats.bulb.emissiveIntensity = marketLit ? 2.4 : 0.15;
    for (const l of marketLights) l.intensity = marketLit ? 22 : 0;
    steamMat.opacity = marketLit ? 0.3 : 0.0;
  }

  function update(dt, time, ctx = {}) {
    const prevKey = `${S.long}|${S.leg}|${S.condition}|${S.nightMarket}|${S.marketLit}|${S.typhoonPrep}`;
    const nextCtx = { long: ctx.long ?? S.long, leg: ctx.leg ?? S.leg, condition: ctx.condition ?? S.condition, clockSec: ctx.clockSec ?? S.clockSec };
    const nextTyphoon = !!nextCtx.long && (nextCtx.leg >= 6 || nextCtx.condition === 'typhoon');
    const nextMarket = !!nextCtx.long && nextCtx.leg >= 4 && !nextTyphoon;
    const nextLit = nextMarket && (nextCtx.clockSec >= 18.0 * 3600 || nextCtx.leg >= 5 || nextCtx.condition === 'thunder');
    const nextKey = `${nextCtx.long}|${nextCtx.leg}|${nextCtx.condition}|${nextMarket}|${nextLit}|${nextTyphoon}`;
    if (nextKey !== prevKey) applyVariant(nextCtx);
    // 夜市亮灯时：暖灯轻微呼吸闪烁 + 蒸汽上升循环
    if (S.nightMarket && S.marketLit) {
      mats.bulb.emissiveIntensity = 2.35 + 0.22 * Math.sin(time * 3.1) + 0.1 * Math.sin(time * 7.7);
      for (let i = 0; i < steamSeeds.length; i++) {
        const s = steamSeeds[i];
        const tt = ((time * s.speed + s.phase) % 2.2) / 2.2;
        steamPos[i * 3] = s.x + Math.sin(time * 1.3 + s.phase) * 0.08;
        steamPos[i * 3 + 1] = s.y + tt * 1.0;
        steamPos[i * 3 + 2] = s.z + Math.cos(time * 1.1 + s.phase) * 0.05;
      }
      steamGeo.attributes.position.needsUpdate = true;
    }
  }

  function info() {
    return {
      name: 'street-dressing',
      baseProps: { bins: bins.length, hydrants: hyd.length, bikes: bikeFrames.length, bollards: bols.length, planters: planters.length, aSigns: boards.length, benches: benches.length, cones: cones.length },
      totalInstances: bins.length * 2 + hyd.length * 2 + bikeWheels.length + bikeFrames.length * 2 + bikeBaskets.length + bols.length * 2 + planters.length * 2 + boards.length * 3 + benches.length * 3 + cones.length * 2,
      nightMarket: { visible: gMarket.visible, lit: S.marketLit, stalls: stallZ.length, bulbs: bulbs.length, steamPoints: steamSeeds.length, lights: marketLights.map(l => +l.intensity.toFixed(1)) },
      typhoonPrep: { visible: gTyphoon.visible, sandbags: sandbags.length, tarps: tarps.length, fallenBikes: fallenF.length, barriers: bars.length },
      variant: { long: S.long, leg: S.leg, condition: S.condition, clockSec: S.clockSec }
    };
  }
  return { root, groups: { gBase, gMarket, gTyphoon }, update, info, state: S };
}