// 标杆街段 · 世界搭建（198m 城中村街道：建筑 / 底商 / 霓虹 / 路灯 / 主角电鸡 / 车流 / 雨）
// 约定：右侧为 +X，街道向 -Z 延伸；left facade x=-13.0，right facade x=+12.6；路面 x∈[-8.6, 8.1]
import * as THREE from 'three';
import { Reflector } from '../vendor/jsm/objects/Reflector.js';
import { GLTFLoader } from '../vendor/jsm/loaders/GLTFLoader.js';
import { DRACOLoader } from '../vendor/jsm/loaders/DRACOLoader.js';
let _dracoLoader = null;
function getShowcaseDraco() {
  if (_dracoLoader) return _dracoLoader;
  _dracoLoader = new DRACOLoader();
  _dracoLoader.setDecoderPath(new URL('../vendor/jsm/libs/draco/', import.meta.url).href);
  return _dracoLoader;
}
import { RoundedBoxGeometry } from '../vendor/jsm/geometries/RoundedBoxGeometry.js';
import * as BufferGeometryUtils from '../vendor/jsm/utils/BufferGeometryUtils.js';
import {
  loadPBR, cloneRepeat, makeRng, canvas2d, canvasTex, makeWindowAtlas, makeShopTexture,
  makeSignTexture, makeSignAtlas, makeRoadLineTex, makeCrosswalkTex, makeTactileTex, makeBikeIconTex,
  makeManholeTex, makeGlowTex, makeStreakTex, makeSpillTex, makeAwningTex, makeRoadSignTex,
  makePlateTex, makeEnvTexture, makeTowerTex, SHOP_KINDS
} from './textures.js';
import {
  ROAD_SHADER, SKY_VERT, SKY_FRAG, RAIN_VERT, RAIN_FRAG, RIPPLE_VERT, RIPPLE_FRAG,
  CONE_VERT, CONE_FRAG, SIGN_VERT, SIGN_FRAG
} from './shaders.js';

export const STREET = {
  faceL: -13.0, faceR: 12.6, roadL: -8.6, roadR: 8.1,
  zNear: 42, zFar: -186, length: 228, centerZ: -72
};

const PI = Math.PI;

// ---------------------------------------------------------------------------
// 几何变换与合并工具
// ---------------------------------------------------------------------------
function xf(geo, x = 0, y = 0, z = 0, rx = 0, ry = 0, rz = 0) {
  const m = new THREE.Matrix4();
  m.compose(new THREE.Vector3(x, y, z), new THREE.Quaternion().setFromEuler(new THREE.Euler(rx, ry, rz)), new THREE.Vector3(1, 1, 1));
  geo.applyMatrix4(m);
  return geo;
}
const boxG = (w, h, d, x, y, z, rx = 0, ry = 0, rz = 0) => xf(new THREE.BoxGeometry(w, h, d), x, y, z, rx, ry, rz);
const planeG = (w, h, x, y, z, rx = 0, ry = 0, rz = 0) => xf(new THREE.PlaneGeometry(w, h), x, y, z, rx, ry, rz);
const cylG = (rt, rb, h, seg, x, y, z, rx = 0, ry = 0, rz = 0) => xf(new THREE.CylinderGeometry(rt, rb, h, seg), x, y, z, rx, ry, rz);

function cylBetweenG(a, b, r, seg = 8) {
  const va = new THREE.Vector3(...a), vb = new THREE.Vector3(...b);
  const len = va.distanceTo(vb);
  const g = new THREE.CylinderGeometry(r, r, len, seg);
  const q = new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 1, 0), vb.clone().sub(va).normalize());
  g.applyQuaternion(q);
  g.translate((va.x + vb.x) / 2, (va.y + vb.y) / 2, (va.z + vb.z) / 2);
  return g;
}

function mergeAll(geos, mat, { cast = false, receive = false, name = '' } = {}) {
  if (!geos.length) return null;
  // 混用索引几何（Box/Cylinder）与非索引几何（RoundedBox/Polyhedron）时统一转非索引
  let list = geos;
  if (geos.some(g => !g.index) && geos.some(g => g.index)) {
    list = geos.map(g => g.index ? g.toNonIndexed() : g);
    geos.forEach(g => { if (g.index) g.dispose(); });
  }
  const merged = BufferGeometryUtils.mergeGeometries(list, false);
  list.forEach(g => g.dispose());
  if (!merged) { console.warn('[showcase] merge failed:', name); return null; }
  merged.computeBoundingSphere();
  const mesh = new THREE.Mesh(merged, mat);
  mesh.castShadow = cast; mesh.receiveShadow = receive;
  mesh.name = name;
  return mesh;
}

function atlasPlaneG(w, h, idx, x, y, z, ry) {
  const g = new THREE.PlaneGeometry(w, h);
  const col = idx % 4, row = Math.floor(idx / 4);
  const uv = g.attributes.uv;
  for (let i = 0; i < uv.count; i++) {
    const u = uv.getX(i), v = uv.getY(i);
    uv.setXY(i, (col + u) / 4, (3 - row + v) / 4);
  }
  uv.needsUpdate = true;
  return xf(g, x, y, z, 0, ry, 0);
}

// 任意网格图集里取一格（col,row；rows 总行数；cellW/cellH 单元格像素；pad 内缩像素）
function atlasRectG(w, h, col, row, cols, rows, cellW, cellH, pad, x, y, z, ry) {
  const g = new THREE.PlaneGeometry(w, h);
  const W = cols * cellW, H = rows * cellH;
  const u0 = (col * cellW + pad) / W, u1 = ((col + 1) * cellW - pad) / W;
  const v0 = ((rows - 1 - row) * cellH + pad) / H, v1 = ((rows - row) * cellH - pad) / H;
  const uv = g.attributes.uv;
  for (let i = 0; i < uv.count; i++) {
    const u = uv.getX(i), v = uv.getY(i);
    uv.setXY(i, u0 + u * (u1 - u0), v0 + v * (v1 - v0));
  }
  uv.needsUpdate = true;
  return xf(g, x, y, z, 0, ry, 0);
}

function extrudeZY(pts, width, mat, bevel = 0.025) {
  const s = new THREE.Shape();
  pts.forEach(([z, y], i) => { if (i === 0) s.moveTo(-z, y); else s.lineTo(-z, y); });
  s.closePath();
  const geo = new THREE.ExtrudeGeometry(s, { depth: width, bevelEnabled: bevel > 0, bevelThickness: bevel, bevelSize: bevel, bevelSegments: 2, curveSegments: 4, steps: 1 });
  geo.translate(0, 0, -width / 2);
  geo.rotateY(PI / 2);
  const m = new THREE.Mesh(geo, mat);
  m.castShadow = true; m.receiveShadow = true;
  return m;
}

function extrudeShapeZY(shape, width, mat, bevel = 0.03, curveSegments = 8) {
  const geo = new THREE.ExtrudeGeometry(shape, { depth: width, bevelEnabled: bevel > 0, bevelThickness: bevel, bevelSize: bevel, bevelSegments: 3, curveSegments, steps: 1 });
  geo.translate(0, 0, -width / 2);
  geo.rotateY(PI / 2);
  const m = new THREE.Mesh(geo, mat);
  m.castShadow = true; m.receiveShadow = true;
  return m;
}

// ---------------------------------------------------------------------------
// 招牌 / 灯箱 / 光晕材质
// ---------------------------------------------------------------------------
function makeSignMaterial(tex, intensity, seed, flicker = 0.14, tint = 0xffffff) {
  const m = new THREE.ShaderMaterial({
    uniforms: {
      map: { value: tex },
      uTint: { value: new THREE.Color(tint) },
      uIntensity: { value: intensity },
      uFlicker: { value: flicker },
      uSeed: { value: seed },
      uTime: { value: 0 },
      uFogColor: { value: new THREE.Color(0x000000) },
      uFogDensity: { value: 0.01 }
    },
    vertexShader: SIGN_VERT,
    fragmentShader: SIGN_FRAG,
    side: THREE.DoubleSide,
    depthWrite: true,
    transparent: false,
    toneMapped: false
  });
  m.userData.baseIntensity = intensity;
  m.userData.kind = 'sign';
  return m;
}

// ---------------------------------------------------------------------------
// 沿街店名池（虚构，不影射真实品牌）
// ---------------------------------------------------------------------------
const SHOPS = [
  { kind: 'noodle', name: '深巷小食', sub: '肠粉 · 煲仔饭 · 24H', color: '#ff6b5e', accent: '#ffd7a1' },
  { kind: 'noodle', name: '潮汕牛肉粿条', sub: '现切鲜牛肉', color: '#ffb347', accent: '#ffe6b0' },
  { kind: 'tea', name: '手打柠檬茶', sub: '鲜果 · 第二杯半价', color: '#f7e34a', accent: '#8effc1' },
  { kind: 'dessert', name: '老街糖水铺', sub: '绿豆沙 · 双皮奶 · 芝麻糊', color: '#ffc06b', accent: '#ffe6b8' },
  { kind: 'convenience', name: '24H 便利店', sub: '全天营业 · 关东煮', color: '#54e8ff', accent: '#e8fbff' },
  { kind: 'noodle', name: '隆江猪脚饭', sub: '猪脚饭 · 烧鸭饭', color: '#ff7a45', accent: '#ffd6b0' },
  { kind: 'bbq', name: '炭烤夜宵', sub: '烧烤 · 生蚝 · 啤酒', color: '#ff5b38', accent: '#ffc46b' },
  { kind: 'repair', name: '电动车维修', sub: '补胎 · 换电 · 修刹', color: '#5cf2d0', accent: '#c9fff0' },
  { kind: 'tea', name: '阿婆糖水柠檬茶', sub: '手打鲜果', color: '#ffe066', accent: '#ffb3c7' },
  { kind: 'noodle', name: '巷口云吞面', sub: '云吞 · 拌面 · 蒸饺', color: '#ffca55', accent: '#ffe9b8' },
  { kind: 'convenience', name: '便利超市', sub: '日杂 · 饮料 · 零食', color: '#8ad7ff', accent: '#ffd36b' },
  { kind: 'dessert', name: '双皮奶甜品店', sub: '现炖 · 鲜奶', color: '#ffd39b', accent: '#fff0d0' },
  { kind: 'noodle', name: '猪杂汤粉', sub: '深夜营业', color: '#ff8e6b', accent: '#ffe0c8' },
  { kind: 'bbq', name: '大排档', sub: '炒粉 · 炒螺 · 冰啤', color: '#ff6f61', accent: '#ffd08a' },
  { kind: 'tea', name: '鲜榨果汁', sub: '现榨 · 不加糖', color: '#9cff6b', accent: '#fff3a8' },
  { kind: 'repair', name: '手机维修', sub: '换屏 · 换电池 · 贴膜', color: '#67b8ff', accent: '#d6edff' }
];

const BLADE_SIGNS = [
  { side: 'L', z: -7.5, y: 6.2, text: '夜市', color: '#ffb347', accent: '#ffe066', h: 2.8 },
  { side: 'L', z: -21, y: 7.4, text: '电鸡维修', color: '#5cf2d0', accent: '#ffe066', h: 3.4 },
  { side: 'L', z: -34, y: 6.0, text: '凉茶', color: '#ffb347', accent: '#fff0c2', h: 2.6 },
  { side: 'L', z: -49, y: 8.2, text: '烧烤', color: '#ff4d4d', accent: '#ffd166', h: 2.8 },
  { side: 'L', z: -64, y: 6.6, text: '裁缝', color: '#9be7ff', accent: '#e8f8ff', h: 2.6 },
  { side: 'L', z: -82, y: 7.8, text: '糖水', color: '#ffbe5c', accent: '#fff0c2', h: 2.6 },
  { side: 'L', z: -101, y: 6.4, text: '文具', color: '#4dd2ff', accent: '#d0f4ff', h: 2.6 },
  { side: 'L', z: -124, y: 8.0, text: '茶室', color: '#8be8c8', accent: '#eafff6', h: 2.6 },
  { side: 'R', z: -12.5, y: 6.8, text: '深巷小食', color: '#ffcc55', accent: '#ff7a45', h: 3.6 },
  { side: 'R', z: -26, y: 5.9, text: '24H', color: '#4de8ff', accent: '#e8fbff', h: 2.4 },
  { side: 'R', z: -40, y: 7.6, text: '修鞋', color: '#ffb347', accent: '#ffe8c2', h: 2.6 },
  { side: 'R', z: -55, y: 6.3, text: '便利店', color: '#5fe8ff', accent: '#ffe066', h: 3.2 },
  { side: 'R', z: -70, y: 7.9, text: '手机维修', color: '#67b8ff', accent: '#d6edff', h: 3.4 },
  { side: 'R', z: -88, y: 6.2, text: '电动车', color: '#6fffd6', accent: '#fff0a8', h: 3.2 },
  { side: 'R', z: -108, y: 7.4, text: '旅馆', color: '#ff8a5c', accent: '#ffe0b8', h: 2.8 },
  { side: 'R', z: -130, y: 6.6, text: '牛杂', color: '#ffb347', accent: '#fff0c0', h: 2.6 }
];

// ---------------------------------------------------------------------------
// 天空 / 天际线
// ---------------------------------------------------------------------------
function buildSky(scene) {
  const uniforms = {
    uTop: { value: new THREE.Color('#07101f') },
    uHorizon: { value: new THREE.Color('#14284a') },
    uGround: { value: new THREE.Color('#05070b') },
    uCloudColor: { value: new THREE.Color('#1c2a40') },
    uSunDir: { value: new THREE.Vector3(0, 1, 0) },
    uSunColor: { value: new THREE.Color('#000000') },
    uCityColor: { value: new THREE.Color('#ff7b46') },
    uCloud: { value: 0.75 },
    uCityGlow: { value: 0.45 },
    uTime: { value: 0 }
  };
  const mat = new THREE.ShaderMaterial({ uniforms, vertexShader: SKY_VERT, fragmentShader: SKY_FRAG, side: THREE.BackSide, depthWrite: false, fog: false });
  const mesh = new THREE.Mesh(new THREE.SphereGeometry(360, 32, 16), mat);
  mesh.frustumCulled = false;
  mesh.renderOrder = -10;
  scene.add(mesh);
  return { mesh, uniforms };
}

function makeSkylineTex() {
  const [c, g] = canvas2d(512, 1024);
  g.fillStyle = '#05070c'; g.fillRect(0, 0, 512, 1024);
  const rnd = makeRng(404);
  const cols = ['#ffd9a0', '#ffe9c2', '#bfe3ff', '#ffb86b', '#d6f0ff'];
  // 细密窗点（每栋楼只占整张图的一小块 uv，所以点要更小）
  for (let y = 6; y < 1018; y += 9) {
    for (let x = 5; x < 507; x += 7) {
      if (rnd() < 0.34) {
        g.globalAlpha = 0.28 + rnd() * 0.55;
        g.fillStyle = cols[(rnd() * cols.length) | 0];
        g.fillRect(x, y, 2 + (rnd() * 2 | 0), 3);
      }
    }
  }
  g.globalAlpha = 1;
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  return t;
}

function buildSkyline(scene) {
  const grp = new THREE.Group();
  const tex = makeSkylineTex();
  const mat = new THREE.MeshBasicMaterial({ map: tex, color: 0x8c98ab, fog: true });
  // +Z 端点：远处塔楼从端头横楼后方探出（-Z 端改用 buildFarTowers 近景 3D 塔楼）
  const spots = [
    [-16, 88, 40, 20, 16], [6, 96, 58, 22, 18], [30, 86, 36, 18, 14],
    [-46, 96, 44, 20, 16], [54, 100, 46, 18, 16]
  ];
  for (const [x, z, h, w, d] of spots) {
    const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), mat);
    m.position.set(x, h / 2, z);
    grp.add(m);
    if (h > 50) {
      const sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: makeGlowTex('rgba(255,80,60,1)', 'rgba(255,60,40,.4)'), color: 0xff3020, transparent: true, opacity: 0.85, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
      sp.position.set(x, h + 1.2, z); sp.scale.set(4, 4, 1); grp.add(sp);
    }
  }
  scene.add(grp);
  return { grp, mat };
}

// -Z 端 3D 远景塔楼：带规则窗格与楼层横带的受光材质，雾中比剪影贴片更有层次
function buildFarTowers(scene) {
  const tex = makeTowerTex();
  const mat = new THREE.MeshStandardMaterial({ map: tex, roughness: 0.88, metalness: 0.03, color: 0x8c949e });
  const grp = new THREE.Group();
  const dz = (STREET.length > 300 ? -910 : STREET.zFar) + 186; // showcase 默认 0；S3 长街放到轻量尾段（-910）之后
  const defs = [
    // 街道尽头横向楼排（封住灭点）
    [-25, -198, 22, 26, 10], [0, -202, 26, 32, 12], [25, -198, 22, 22, 10],
    // 更远的高塔
    [-38, -232, 18, 54, 16], [-16, -238, 18, 72, 16], [4, -246, 22, 92, 18], [26, -236, 18, 62, 16], [48, -240, 20, 56, 16],
    [-64, -244, 18, 48, 16], [68, -246, 20, 52, 16], [-8, -268, 26, 104, 22], [40, -270, 24, 84, 20]
  ].map(([x, z, w, h, d]) => [x, z + dz, w, h, d]);
  for (const [x, z, w, h, d] of defs) {
    const geo = new THREE.BoxGeometry(w, h, d);
    const uv = geo.attributes.uv;
    const ru = Math.max(1, Math.round(w / 9)), rv = Math.max(1, Math.round(h / 17));
    for (let i = 0; i < uv.count; i++) uv.setXY(i, uv.getX(i) * ru, uv.getY(i) * rv);
    const m = new THREE.Mesh(geo, mat);
    m.position.set(x, h / 2, z);
    grp.add(m);
    // 楼顶航空障碍灯
    if (h >= 70) {
      const sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: makeGlowTex('rgba(255,70,50,1)', 'rgba(255,50,30,.3)'), color: 0xff3a22, transparent: true, opacity: 0.7, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
      sp.position.set(x, h + 1.5, z); sp.scale.set(5, 5, 1); grp.add(sp);
    }
  }
  scene.add(grp);
  return { grp, mat };
}

// ---------------------------------------------------------------------------
// 路面：反射 + 标线 + 人行道
// ---------------------------------------------------------------------------
function buildRoad(scene, pbr) {
  const roadW = STREET.roadR - STREET.roadL; // 16.7
  const K = STREET.length / 228;             // showcase 1；S3 长街按长度放大贴图重复
  const EXT = STREET.length > 300;
  const roadGeo = new THREE.PlaneGeometry(roadW, STREET.length);
  const reflector = new Reflector(roadGeo, {
    clipBias: 0.003,
    // S3 长街湿路反射 RT 由 2048x1024 降到 1024x512（只影响 EXT，showcase 默认 228m 不变）。
    // 该 RT 在 ROAD shader 里被法线/涟漪扭曲采样，原始像素的锐度贡献有限；1/3 帧刷新下
    // 4x MSAA + 2M 像素是核显上的主要带宽开销，降采样后反射略软但观感基本不变。
    textureWidth: 1024,
    textureHeight: 512,
    color: 0xffffff,
    multisample: 4,
    shader: ROAD_SHADER
  });
  reflector.rotation.x = -PI / 2;
  reflector.position.set((STREET.roadL + STREET.roadR) / 2, 0.0, STREET.centerZ);
  reflector.renderOrder = 1;
  scene.add(reflector);
  const U = reflector.material.uniforms;
  U.tAsphalt.value = cloneRepeat(pbr.asphalt.map, 3.4, 40 * K);
  U.tNormal.value = cloneRepeat(pbr.asphalt.normal, 3.4, 40 * K);
  U.tRough.value = cloneRepeat(pbr.asphalt.rough, 3.4, 40 * K);
  U.tAO.value = cloneRepeat(pbr.asphalt.ao, 3.4, 40 * K);
  U.uFogColor = { value: new THREE.Vector3(0, 0, 0) };
  U.uAmbient = { value: new THREE.Vector3(0, 0, 0) };
  U.uAsphaltTint = { value: new THREE.Vector3(0.5, 0.5, 0.5) };
  U.uSunDir = { value: new THREE.Vector3(0, 1, 0) };
  U.uSunColor = { value: new THREE.Vector3(0, 0, 0) };
  U.uSunShadow = { value: new THREE.Vector4(0, 1, 0, 0) };
  U.uLampPos = { value: Array.from({ length: 8 }, () => new THREE.Vector3()) };
  U.uLampColor = { value: Array.from({ length: 8 }, () => new THREE.Vector3()) };

  // 标线共享材质
  const lineBase = { transparent: true, alphaTest: 0.06, roughness: 0.72, metalness: 0.0, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2, envMapIntensity: 0.32 };
  const solidTex = makeRoadLineTex('solid');
  const dashTex = makeRoadLineTex('dash');
  const dashMat = new THREE.MeshStandardMaterial({ ...lineBase, map: dashTex, color: 0xa9a99e });
  const solidWhiteMat = new THREE.MeshStandardMaterial({ ...lineBase, map: solidTex, color: 0xa3a398 });
  const dualYellowMat = new THREE.MeshStandardMaterial({ ...lineBase, map: solidTex, color: 0xc2921c });
  const crossMat = new THREE.MeshStandardMaterial({ ...lineBase, map: makeCrosswalkTex(), color: 0xadab9f });
  const iconMat = new THREE.MeshStandardMaterial({ ...lineBase, map: makeBikeIconTex(), color: 0xa4a69b });

  const markGroup = new THREE.Group();
  const addMark = (geo, mat, y = 0.018) => {
    geo.rotateX(-PI / 2);
    const m = new THREE.Mesh(geo, mat);
    m.position.y = y; m.renderOrder = 2;
    markGroup.add(m);
    return m;
  };
  // 中心双黄线
  for (const x of [-0.46, -0.16]) {
    const g = new THREE.PlaneGeometry(0.12, STREET.length + 2);
    const t = cloneRepeat(solidTex, 1, 44 * K);
    const m = addMark(g, dualYellowMat.clone(), 0.019);
    m.material.map = t; m.position.x = x; m.position.z = STREET.centerZ;
  }
  // 车道虚线
  for (const x of [-2.5, 4.6]) {
    const g = new THREE.PlaneGeometry(0.14, STREET.length + 2);
    const m = addMark(g, dashMat.clone(), 0.019);
    m.material.map = cloneRepeat(dashTex, 1, 33 * K); m.position.x = x; m.position.z = STREET.centerZ;
  }
  // 电鸡道边界线 / 右侧边线
  for (const [x, w] of [[-5.92, 0.12], [7.98, 0.1]]) {
    const g = new THREE.PlaneGeometry(w, STREET.length + 2);
    const m = addMark(g, solidWhiteMat.clone(), 0.019);
    m.material.map = cloneRepeat(solidTex, 1, 40 * K); m.position.x = x; m.position.z = STREET.centerZ;
  }
  // 电鸡道图标
  const iconZs = [];
  for (let z = -16; z > STREET.zFar + 6; z -= 30) iconZs.push(z);
  for (const z of iconZs) {
    const g = new THREE.PlaneGeometry(1.05, 2.2);
    const m = addMark(g, iconMat, 0.021);
    m.position.x = -7.28; m.position.z = z;
  }
  // 斑马线 + 停止线（远端）
  {
    const crossZ = EXT ? STREET.zFar + 18 : -168;
    const g = new THREE.PlaneGeometry(16.1, 3.7);
    const m = addMark(g, crossMat, 0.022);
    m.position.x = -0.25; m.position.z = crossZ;
    const sl = addMark(new THREE.PlaneGeometry(7.0, 0.34), solidWhiteMat, 0.022);
    sl.position.x = -2.4; sl.position.z = crossZ + 2.4; sl.rotation.z = 0; sl.material = solidWhiteMat.clone(); sl.material.map = cloneRepeat(solidTex, 1, 1);
  }
  // 井盖
  const manMat = new THREE.MeshStandardMaterial({ map: makeManholeTex(), roughness: 0.52, metalness: 0.55, color: 0xbfc4c8 });
  const manholeDefs = EXT
    ? Array.from({ length: Math.ceil(STREET.length / 48) }, (_, i) => [((i * 3) % 5 - 2) * 1.9, STREET.zNear - 34 - i * 48])
    : [[-4.0, -22], [3.2, -51], [-1.5, -95], [5.1, -128], [-4.9, -82]];
  for (const [x, z] of manholeDefs) {
    const g = new THREE.CircleGeometry(0.42, 24); g.rotateX(-PI / 2);
    const m = new THREE.Mesh(g, manMat); m.position.set(x, 0.021, z); m.renderOrder = 2; markGroup.add(m);
  }
  // 长局延伸段标线（-794..-910 轻量尾段，保持 5.6 km 路线不骑出街景）
  const TAIL_Z0 = STREET.zFar + 0.2, TAIL_Z1 = -910;
  const TAIL_LEN = TAIL_Z0 - TAIL_Z1, TAIL_ZC = (TAIL_Z0 + TAIL_Z1) / 2;
  if (EXT) {
    const kT = TAIL_LEN / STREET.length;
    for (const x of [-0.46, -0.16]) {
      const m = addMark(new THREE.PlaneGeometry(0.12, TAIL_LEN + 1), dualYellowMat, 0.019);
      m.material = dualYellowMat.clone(); m.material.map = cloneRepeat(solidTex, 1, 44 * K * kT); m.position.x = x; m.position.z = TAIL_ZC;
    }
    for (const x of [-2.5, 4.6]) {
      const m = addMark(new THREE.PlaneGeometry(0.14, TAIL_LEN + 1), dashMat, 0.019);
      m.material = dashMat.clone(); m.material.map = cloneRepeat(dashTex, 1, 33 * K * kT); m.position.x = x; m.position.z = TAIL_ZC;
    }
    for (const [x, w] of [[-5.92, 0.12], [7.98, 0.1]]) {
      const m = addMark(new THREE.PlaneGeometry(w, TAIL_LEN + 1), solidWhiteMat, 0.019);
      m.material = solidWhiteMat.clone(); m.material.map = cloneRepeat(solidTex, 1, 40 * K * kT); m.position.x = x; m.position.z = TAIL_ZC;
    }
    for (let z = STREET.zFar - 44; z > TAIL_Z1 + 6; z -= 30) {
      const m = addMark(new THREE.PlaneGeometry(1.05, 2.2), iconMat, 0.021);
      m.position.x = -7.28; m.position.z = z;
    }
  }
  scene.add(markGroup);

  // 人行道
  const swMatL = new THREE.MeshStandardMaterial({ map: cloneRepeat(pbr.tiles.map, 4.2, 202 * K), normalMap: cloneRepeat(pbr.tiles.normal, 4.2, 202 * K), roughnessMap: cloneRepeat(pbr.tiles.rough, 4.2, 202 * K), roughness: 0.9, metalness: 0.0, color: 0x9b9890, envMapIntensity: 0.6 });
  const swMatR = swMatL.clone();
  swMatR.map = cloneRepeat(pbr.tiles.map, 4.4, 202 * K);
  swMatR.normalMap = cloneRepeat(pbr.tiles.normal, 4.4, 202 * K);
  swMatR.roughnessMap = cloneRepeat(pbr.tiles.rough, 4.4, 202 * K);
  swMatR.color = new THREE.Color(0x8f8c84);
  for (const [x0, x1, mat] of [[STREET.faceL, STREET.roadL, swMatL], [STREET.roadR, STREET.faceR, swMatR]]) {
    const w = x1 - x0;
    const g = new THREE.PlaneGeometry(w, STREET.length); g.rotateX(-PI / 2);
    const m = new THREE.Mesh(g, mat);
    m.position.set((x0 + x1) / 2, 0.142, STREET.centerZ); m.receiveShadow = true;
    scene.add(m);
  }
  // 路缘石 + 人行道侧壁
  const curbMat = new THREE.MeshStandardMaterial({ map: cloneRepeat(pbr.concrete.map, 1, 30 * K), normalMap: cloneRepeat(pbr.concrete.normal, 1, 30 * K), roughness: 0.78, metalness: 0.0, color: 0x8c8a84 });
  const curbGeos = [];
  for (const [x, w] of [[STREET.roadL - 0.02, 0.18], [STREET.roadR + 0.02, 0.18]]) {
    curbGeos.push(boxG(w, 0.18, STREET.length, x, 0.09, STREET.centerZ));
  }
  const curbs = mergeAll(curbGeos, curbMat, { receive: true, cast: true, name: 'curbs' });
  scene.add(curbs);
  // 轻量尾段路面/人行道/路缘（只覆盖 z -794..-910，1 条车道 + 2 条人行道）
  if (EXT) {
    const kT = TAIL_LEN / STREET.length;
    const roadTailMat = new THREE.MeshStandardMaterial({
      map: cloneRepeat(pbr.asphalt.map, 3.4, 40 * K * kT),
      normalMap: cloneRepeat(pbr.asphalt.normal, 3.4, 40 * K * kT),
      roughnessMap: cloneRepeat(pbr.asphalt.rough, 3.4, 40 * K * kT),
      color: 0x8a8a86, roughness: 0.72, metalness: 0.02, envMapIntensity: 0.5
    });
    const rg = new THREE.PlaneGeometry(roadW, TAIL_LEN + 0.6); rg.rotateX(-PI / 2);
    const rm = new THREE.Mesh(rg, roadTailMat); rm.position.set((STREET.roadL + STREET.roadR) / 2, 0.004, TAIL_ZC - 0.2); rm.receiveShadow = true; scene.add(rm);
    for (const [x0, x1, baseMat] of [[STREET.faceL, STREET.roadL, swMatL], [STREET.roadR, STREET.faceR, swMatR]]) {
      const mat = baseMat.clone();
      const rx = x1 - x0 > 20 ? 4.4 : 4.2;
      mat.map = cloneRepeat(pbr.tiles.map, rx, 202 * K * kT);
      mat.normalMap = cloneRepeat(pbr.tiles.normal, rx, 202 * K * kT);
      mat.roughnessMap = cloneRepeat(pbr.tiles.rough, rx, 202 * K * kT);
      const g = new THREE.PlaneGeometry(x1 - x0, TAIL_LEN + 0.4); g.rotateX(-PI / 2);
      const m = new THREE.Mesh(g, mat); m.position.set((x0 + x1) / 2, 0.142, TAIL_ZC); m.receiveShadow = true; scene.add(m);
    }
    const curbTail = mergeAll([
      boxG(0.18, 0.18, TAIL_LEN + 0.4, STREET.roadL - 0.02, 0.09, TAIL_ZC),
      boxG(0.18, 0.18, TAIL_LEN + 0.4, STREET.roadR + 0.02, 0.09, TAIL_ZC)
    ], curbMat, { receive: true, cast: true, name: 'curbsTail' });
    scene.add(curbTail);
  }
  // 盲道
  const tactileTex = makeTactileTex();
  tactileTex.repeat.set(1, 370 * K); tactileTex.needsUpdate = true;
  const tacMat = new THREE.MeshStandardMaterial({ map: tactileTex, roughness: 0.65, metalness: 0.0, color: 0xc9a23a });
  for (const x of [-11.2, 10.9]) {
    const g = new THREE.PlaneGeometry(0.38, STREET.length - 6); g.rotateX(-PI / 2);
    const m = new THREE.Mesh(g, tacMat); m.position.set(x, 0.152, STREET.centerZ); m.receiveShadow = true; scene.add(m);
  }
  // 排水格栅
  const grateMat = new THREE.MeshStandardMaterial({ map: cloneRepeat(pbr.metal.map, 1, 1), color: 0x2b2f33, roughness: 0.55, metalness: 0.8 });
  // 排水格栅（合并为 1 个 mesh，长街省下 40+ draw call）
  {
    const grates = [];
    for (let z = EXT ? STREET.zNear - 32 : -18; z > STREET.zFar + 4; z -= 34) {
      if (!EXT && z < -160) break;
      for (const x of [-8.15, 7.65]) {
        const g = new THREE.PlaneGeometry(0.42, 0.78); g.rotateX(-PI / 2); g.translate(x, 0.023, z);
        grates.push(g);
      }
    }
    const gm = mergeAll(grates, grateMat, { receiveShadow: true, name: 'grates' });
    if (gm) scene.add(gm);
  }
  // 路牌（左侧人行道）
  const signG = new THREE.Group();
  const poleMat = new THREE.MeshStandardMaterial({ color: 0x6a7078, roughness: 0.45, metalness: 0.85 });
  const pole = new THREE.Mesh(new THREE.CylinderGeometry(0.055, 0.07, 3.6, 10), poleMat);
  pole.position.set(-9.35, 1.8, -3.5); pole.castShadow = true; signG.add(pole);
  const rsMat = new THREE.MeshStandardMaterial({ map: makeRoadSignTex(), roughness: 0.5, metalness: 0.2, emissive: 0x0a1a2c, emissiveIntensity: 0.4, side: THREE.DoubleSide });
  const rs = new THREE.Mesh(new THREE.PlaneGeometry(1.9, 0.95), rsMat);
  rs.position.set(-9.35, 3.15, -3.45); rs.castShadow = true; signG.add(rs);
  scene.add(signG);

  return { reflector, U, markGroup };
}

// ---------------------------------------------------------------------------
// 建筑 / 店面 / 招牌 / 空调 / 阳台
// ---------------------------------------------------------------------------
function buildBuildings(scene, pbr, aniso) {
  const rnd = makeRng(20261217);
  const windowAtlas = makeWindowAtlas(aniso);
  const windowMat = new THREE.MeshStandardMaterial({
    map: windowAtlas, emissiveMap: windowAtlas, emissive: 0xffffff, emissiveIntensity: 1.0, roughness: 0.6, metalness: 0.05, color: 0x3a3f47, envMapIntensity: 0.5
  });
  const trimMat = new THREE.MeshStandardMaterial({ map: cloneRepeat(pbr.concrete.map, 2, 2), normalMap: cloneRepeat(pbr.concrete.normal, 2, 2), roughness: 0.82, color: 0x686761 });
  const darkMetalMat = new THREE.MeshStandardMaterial({ color: 0x181b1f, roughness: 0.36, metalness: 0.86, envMapIntensity: 1.3 });
  const acMat = new THREE.MeshStandardMaterial({ color: 0xa9aba5, roughness: 0.55, metalness: 0.55, envMapIntensity: 1.1 });
  const acDarkMat = new THREE.MeshStandardMaterial({ color: 0x30353a, roughness: 0.6, metalness: 0.4 });
  const glassMat = new THREE.MeshPhysicalMaterial({ color: 0x10202c, roughness: 0.05, metalness: 0.2, transparent: true, opacity: 0.14, envMapIntensity: 2.0, depthWrite: false });

  // 墙面材质按建筑尺寸克隆 repeat（共享 source，不重复占显存）
  const wallBase = {
    concreteLight: { pbr: pbr.concrete, color: 0xdedad2, nScale: 0.34, s: 3.2, t: 2.8 },
    concreteWarm: { pbr: pbr.concrete, color: 0xe4d2bc, nScale: 0.34, s: 3.0, t: 2.6 },
    concreteDark: { pbr: pbr.concrete, color: 0x9ea2aa, nScale: 0.36, s: 3.4, t: 3.0 },
    brick: { pbr: pbr.brick, color: 0xe2c6ae, nScale: 0.42, s: 2.6, t: 2.4 }
  };
  function makeWallMat(key, len, h) {
    const b = wallBase[key];
    const rx = Math.max(1, len / b.s), ry = Math.max(1, h / b.t);
    const map = cloneRepeat(b.pbr.map, rx, ry);
    const normalMap = cloneRepeat(b.pbr.normal, rx, ry);
    const roughnessMap = cloneRepeat(b.pbr.rough, rx, ry);
    const m = new THREE.MeshStandardMaterial({
      map, normalMap, normalScale: new THREE.Vector2(b.nScale, b.nScale), roughnessMap,
      roughness: 0.86, metalness: 0.0, color: new THREE.Color(b.color), envMapIntensity: 0.85
    });
    return m;
  }

  const groups = {
    wall: new THREE.Group(), window: [], trim: [], dark: [], ac: [], acDark: [], rail: [], glass: []
  };
  const shopGeos = {}; SHOP_KINDS.forEach(k => shopGeos[k] = []);
  const shopMats = {};
  for (const k of SHOP_KINDS) {
    const tex = makeShopTexture(k, aniso);
    const m = new THREE.MeshBasicMaterial({ map: tex, color: 0xffffff, toneMapped: false, fog: true });
    m.userData.kind = 'shop';
    shopMats[k] = m;
  }
  const spillMats = [
    new THREE.MeshBasicMaterial({ map: makeSpillTex(), color: 0xffffff, transparent: true, opacity: 0.16, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false, fog: false }),
  ];
  const spillGeos = [];
  const spillMatsByColor = new Map();

  const awningTexs = [
    makeAwningTex('#b73737', '#eadcc4'),
    makeAwningTex('#1f6f5c', '#e6e0cb'),
    makeAwningTex('#2b4f86', '#e4e1d4'),
    makeAwningTex('#8b5a2b', '#efe0bd')
  ];
  const awningMats = awningTexs.map(t => new THREE.MeshStandardMaterial({ map: t, roughness: 0.85, metalness: 0.0, color: 0xcfcbc4, side: THREE.DoubleSide }));
  const awningGeos = awningMats.map(() => []);

  const signMats = [];
  const shopSignReqs = [];
  const buildings = [];
  let shopSeq = 0;
  let signSeq = 0;

  const createShop = (side, faceX, dir, zc, bw, idx) => {
    const def = SHOPS[shopSeq % SHOPS.length]; shopSeq++;
    const closed = rnd() < 0.12;
    const kind = closed ? 'shutter' : def.kind;
    const h = 2.72, yc = 1.58;
    shopGeos[kind].push(planeG(bw - 0.42, h, faceX + dir * 0.02, yc, zc, 0, dir * PI / 2, 0));
    groups.glass.push(planeG(bw - 0.42, h, faceX + dir * 0.068, yc, zc, 0, dir * PI / 2, 0));
    // 竖框
    const n = bw > 6.4 ? 3 : 2;
    for (let i = 1; i <= n; i++) {
      const z = zc - bw / 2 + (bw * i) / (n + 1);
      groups.dark.push(boxG(0.1, 2.76, 0.055, faceX + dir * 0.085, yc, z));
    }
    // 店铺两侧柱与门头梁
    for (const s of [-1, 1]) {
      groups.dark.push(boxG(0.22, 3.16, 0.3, faceX + dir * 0.1, 1.62, zc + s * (bw / 2 - 0.13)));
    }
    groups.dark.push(boxG(0.2, 0.18, bw - 0.2, faceX + dir * 0.1, 0.235, zc));
    groups.dark.push(boxG(0.18, 0.5, bw - 0.08, faceX + dir * 0.06, 3.15, zc));
    groups.dark.push(boxG(0.16, 0.9, bw - 0.04, faceX + dir * 0.02, 3.62, zc));
    // 门把手（不锈钢）
    if (!closed && kind !== 'shutter') {
      groups.trim.push(boxG(0.05, 0.62, 0.055, faceX + dir * 0.13, 1.38, zc + 0.18));
      groups.trim.push(boxG(0.05, 0.62, 0.055, faceX + dir * 0.13, 1.38, zc - 0.18));
    }
    // 门头招牌（先登记，稍后统一打进图集合并成 1~2 个 mesh，降低 draw call）
    const signW = Math.min(bw - 0.52, 5.8);
    const signH = signW / 6.4;
    shopSignReqs.push({ def, closed, w: signW, h: signH, x: faceX + dir * 0.115, y: 3.62, z: zc, ry: dir * PI / 2 });
    // 台阶
    groups.trim.push(boxG(0.42, 0.1, bw - 0.2, faceX + dir * 0.2, 0.19, zc));
    // 灯光溢出地面
    const c = new THREE.Color(def.color).lerp(new THREE.Color(0xffffff), 0.35);
    const key = c.getHexString();
    if (!spillMatsByColor.has(key)) {
      spillMatsByColor.set(key, new THREE.MeshBasicMaterial({ map: spillMats[0].map, color: c, transparent: true, opacity: 0.22, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false, fog: false }));
    }
    spillGeos.push({ mat: spillMatsByColor.get(key), geo: planeG(3.0, bw * 0.85, faceX + dir * 1.45, 0.158, zc, -PI / 2, 0, 0) });
    // 雨棚
    if (!closed && (kind === 'noodle' || kind === 'tea' || kind === 'dessert' || kind === 'convenience') && rnd() < 0.8) {
      const ai = (idx + (side === 'L' ? 0 : 2)) % awningMats.length;
      const aw = bw - 0.36;
      const g = new THREE.BoxGeometry(1.05, 0.055, aw);
      xf(g, faceX + dir * 0.5, 2.84, zc, 0, 0, -dir * 0.27);
      awningGeos[ai].push(g);
      // 支撑杆
      groups.dark.push(cylBetweenG([faceX + dir * 0.05, 2.55, zc - aw / 2 + 0.15], [faceX + dir * 0.93, 2.73, zc - aw / 2 + 0.15], 0.022, 6));
      groups.dark.push(cylBetweenG([faceX + dir * 0.05, 2.55, zc + aw / 2 - 0.15], [faceX + dir * 0.93, 2.73, zc + aw / 2 - 0.15], 0.022, 6));
    }
  };

  const makeSide = (side, startZ = 11.8, endZ = -187.2, idxStart = 0) => {
    const faceX = side === 'L' ? STREET.faceL : STREET.faceR;
    const dir = side === 'L' ? 1 : -1;
    let z = startZ; let idx = idxStart;
    while (z > endZ + 4.5) {
      let len = 10.2 + rnd() * 6.8;
      if (z - len < endZ) len = z - endZ;
      const zc = z - len / 2;
      const r = rnd();
      const wallKey = r < 0.42 ? 'concreteLight' : r < 0.7 ? 'concreteWarm' : r < 0.87 ? 'brick' : 'concreteDark';
      const height = idx % 4 === 2 ? 29 + rnd() * 5 : (idx % 3 === 1 ? 15 + rnd() * 4 : 19 + rnd() * 5);
      const depth = 8.6;
      const wallMesh = new THREE.Mesh(new THREE.BoxGeometry(depth, height, len - 0.14), makeWallMat(wallKey, len, height));
      wallMesh.position.set(faceX - dir * depth / 2, height / 2, zc);
      wallMesh.castShadow = true; wallMesh.receiveShadow = true;
      groups.wall.add(wallMesh);
      buildings.push({ side, faceX, dir, z, zEnd: z - len, zc, len, height, wallKey });
      // 踢脚 / 檐口 / 女儿墙
      groups.trim.push(boxG(0.24, 0.52, len - 0.14, faceX + dir * 0.08, 0.26, zc));
      groups.trim.push(boxG(0.32, 0.16, len - 0.06, faceX + dir * 0.07, 3.98, zc));
      groups.trim.push(boxG(0.28, 0.72, len - 0.06, faceX + dir * 0.06, height + 0.32, zc));
      // 楼层腰线 + 两端壁柱（打破平板墙面的单调，并给楼体轮廓加层次）
      for (let f = 0; f <= 10; f++) {
        const ly = 4.2 + f * 3.0;
        if (ly > height - 0.9) break;
        groups.trim.push(boxG(0.16, 0.1, len - 0.3, faceX + dir * 0.06, ly, zc));
      }
      for (const zz of [z - 0.4, z - len + 0.4]) {
        groups.trim.push(boxG(0.2, height - 0.4, 0.32, faceX + dir * 0.05, height / 2 + 0.05, zz));
      }
      // 局部楼层独立挑檐（每栋随机位置 1 处，丰富立面阴影）
      if (idx % 2 === 0) {
        const cy = 4.2 + 3.0 * (1 + Math.floor(libRand(idx + 3) * Math.max(1, Math.floor((height - 7) / 3.0)) - 1e-6));
        if (cy < height - 1.5) groups.trim.push(boxG(0.42, 0.14, len - 0.4, faceX + dir * 0.19, cy + 0.5, zc));
      }
      // 落水管
      groups.dark.push(cylG(0.055, 0.055, height - 0.6, 8, faceX + dir * 0.14, height / 2, z + 0.25));
      if (idx % 2 === 0) groups.dark.push(cylG(0.045, 0.045, height - 0.6, 8, faceX + dir * 0.14, height / 2, z - len + 0.25));
      // 屋顶水箱 / 天线
      if (idx % 3 === 0) {
        groups.ac.push(cylG(1.05, 1.05, 2.1, 14, faceX - dir * 3.4, height + 1.15, zc + (rnd() - 0.5) * len * 0.4));
        groups.dark.push(boxG(0.08, 1.1, 0.08, faceX - dir * 2.6, height + 0.55, zc));
        groups.dark.push(boxG(0.08, 1.1, 0.08, faceX - dir * 4.2, height + 0.55, zc));
      }
      if (idx % 2 === 1) {
        groups.dark.push(cylG(0.025, 0.035, 4.2, 6, faceX - dir * 1.6, height + 2.1, z - libRand(idx) * len * 0.5));
      }

      // 上部窗格
      const floors = Math.floor((height - 4.4) / 3.0);
      const cols = Math.max(2, Math.floor(len / 2.6));
      const bayW = len / cols;
      const hasBalcony = wallKey === 'concreteWarm';
      for (let f = 0; f < floors; f++) {
        const wy = 5.2 + f * 3.0;
        if (wy + 0.9 > height - 0.8) break;
        for (let c = 0; c < cols; c++) {
          const wz = z - bayW * (c + 0.5);
          const wi = Math.floor(rnd() * 16);
          groups.window.push(atlasPlaneG(1.34, 1.62, wi, faceX + dir * 0.035, wy, wz, dir * PI / 2));
          // 窗框
          groups.dark.push(boxG(0.1, 0.075, 1.48, faceX + dir * 0.055, wy + 0.86, wz));
          groups.dark.push(boxG(0.1, 0.075, 1.48, faceX + dir * 0.055, wy - 0.86, wz));
          groups.dark.push(boxG(0.1, 1.76, 0.075, faceX + dir * 0.055, wy, wz - 0.7));
          groups.dark.push(boxG(0.1, 1.76, 0.075, faceX + dir * 0.055, wy, wz + 0.7));
          groups.trim.push(boxG(0.24, 0.075, 1.56, faceX + dir * 0.1, wy - 0.9, wz));
          // 空调外机
          if (rnd() < 0.34 && f > 0) {
            const ax = faceX + dir * 0.22;
            const ay = wy - 1.02;
            const az = wz + (rnd() < 0.5 ? -0.86 : 0.86);
            if (Math.abs(az - wz) > 0.3) {
              groups.ac.push(boxG(0.34, 0.5, 0.72, ax, ay, az));
              groups.acDark.push(boxG(0.02, 0.38, 0.5, ax + dir * 0.175, ay, az));
              groups.dark.push(boxG(0.36, 0.04, 0.08, ax, ay - 0.27, az - 0.24));
              groups.dark.push(boxG(0.36, 0.04, 0.08, ax, ay - 0.27, az + 0.24));
            }
          }
        }
        // 阳台（部分暖色住宅楼）
        if (hasBalcony && f % 2 === 1 && f < floors - 1) {
          const bz = z - bayW * (Math.floor(cols / 2) + 0.5);
          groups.trim.push(boxG(0.86, 0.12, bayW * 0.86, faceX + dir * 0.42, wy - 1.12, bz));
          const railX = faceX + dir * 0.81;
          groups.rail.push(boxG(0.045, 0.045, bayW * 0.86, railX, wy - 0.2, bz));
          groups.rail.push(boxG(0.045, 0.045, bayW * 0.86, railX, wy - 0.72, bz));
          for (let k = 0; k <= 8; k++) {
            const bzz = bz - bayW * 0.43 + (bayW * 0.86 * k) / 8;
            groups.rail.push(boxG(0.032, 0.92, 0.032, railX, wy - 0.66, bzz));
          }
          groups.rail.push(boxG(0.045, 0.92, 0.045, faceX + dir * 0.4, wy - 0.66, bz - bayW * 0.43));
          groups.rail.push(boxG(0.045, 0.92, 0.045, faceX + dir * 0.4, wy - 0.66, bz + bayW * 0.43));
        }
      }

      // 底层店铺
      let zHigh = z - 0.2; let remaining = len - 0.4;
      while (remaining > 2.6) {
        let bw = 4.8 + rnd() * 2.3;
        if (remaining - bw < 4.0) bw = remaining;
        const zLow = zHigh - bw;
        createShop(side, faceX, dir, (zHigh + zLow) / 2, Math.max(bw, 0.1), idx);
        zHigh = zLow; remaining -= bw;
      }
      z -= len + 0.06;
      idx++;
    }
  };
  function libRand(n) { return ((Math.sin(n * 12.9898) * 43758.5453) % 1 + 1) % 1; }

  const EXT = STREET.length > 300;
  if (EXT) {
    // S3 长街（820m+）：主立面直接铺满整条街，不再需要 +Z 端延伸段与端头横楼
    makeSide('L', STREET.zNear - 2, STREET.zFar - 1.2);
    makeSide('R', STREET.zNear - 2, STREET.zFar - 1.2);
    // 长局延伸段轻量立面（z -794.5..-910）：墙盒 + 并入现有合并组的窗/线脚/空调/店头，8 栋/侧，避免整段详细建模撑爆性能预算
    const makeTailSide = (side) => {
      const faceX = side === 'L' ? STREET.faceL : STREET.faceR;
      const dir = side === 'L' ? 1 : -1;
      let z = STREET.zFar - 0.5; let idx = side === 'L' ? 200 : 220;
      const endZ = -910;
      while (z > endZ + 3) {
        let len = 12.2 + libRand(idx * 3.1) * 3.4;
        if (z - len < endZ) len = z - endZ;
        const zc = z - len / 2;
        const r = libRand(idx * 1.7 + 3);
        const wallKey = r < 0.45 ? 'concreteLight' : r < 0.75 ? 'concreteWarm' : r < 0.9 ? 'brick' : 'concreteDark';
        const height = idx % 4 === 2 ? 26 + libRand(idx + 9) * 4 : (idx % 3 === 1 ? 16 + libRand(idx + 5) * 4 : 20 + libRand(idx + 7) * 4);
        const depth = 8.6;
        const wallMesh = new THREE.Mesh(new THREE.BoxGeometry(depth, height, len - 0.14), makeWallMat(wallKey, len, height));
        wallMesh.position.set(faceX - dir * depth / 2, height / 2, zc);
        wallMesh.castShadow = true; wallMesh.receiveShadow = true;
        groups.wall.add(wallMesh);
        buildings.push({ side, faceX, dir, z, zEnd: z - len, zc, len, height, wallKey });
        groups.trim.push(boxG(0.24, 0.52, len - 0.14, faceX + dir * 0.08, 0.26, zc));
        groups.trim.push(boxG(0.32, 0.16, len - 0.06, faceX + dir * 0.07, 3.98, zc));
        groups.trim.push(boxG(0.28, 0.72, len - 0.06, faceX + dir * 0.06, height + 0.32, zc));
        for (let f = 0; f <= 8; f++) { const ly = 4.2 + f * 3.0; if (ly > height - 0.9) break; groups.trim.push(boxG(0.16, 0.1, len - 0.3, faceX + dir * 0.06, ly, zc)); }
        const floors = Math.floor((height - 4.4) / 3.0);
        const cols = Math.max(3, Math.floor(len / 2.8));
        const bayW = len / cols;
        for (let f = 0; f < floors; f++) {
          const wy = 5.2 + f * 3.0; if (wy + 0.9 > height - 0.8) break;
          for (let c = 0; c < cols; c++) {
            const wz = z - bayW * (c + 0.5);
            const wi = Math.floor(libRand(idx * 31 + f * 7 + c) * 16);
            groups.window.push(atlasPlaneG(1.34, 1.62, wi, faceX + dir * 0.035, wy, wz, dir * PI / 2));
            groups.trim.push(boxG(0.24, 0.075, 1.56, faceX + dir * 0.1, wy - 0.9, wz));
            if (libRand(idx * 13 + f * 5 + c) < 0.26 && f > 0) {
              const az = wz + (c % 2 ? 0.86 : -0.86);
              groups.ac.push(boxG(0.34, 0.5, 0.72, faceX + dir * 0.22, wy - 1.02, az));
              groups.acDark.push(boxG(0.02, 0.38, 0.5, faceX + dir * 0.395, wy - 1.02, az));
            }
          }
        }
        if (idx % 3 === 0) groups.ac.push(cylG(1.05, 1.05, 2.1, 12, faceX - dir * 3.4, height + 1.15, zc));
        if (len >= 14) {
          createShop(side, faceX, dir, zc + len * 0.23, len * 0.44, idx);
          createShop(side, faceX, dir, zc - len * 0.23, len * 0.44, idx + 1);
        } else {
          createShop(side, faceX, dir, zc, len * 0.86, idx);
        }
        z -= len; idx++;
      }
    };
    makeTailSide('L');
    makeTailSide('R');
  } else {
    makeSide('L');
    makeSide('R');
    // 起点身后（+Z 方向）的延伸段：避免主角前侧机位回望时露出街道断头
    makeSide('L', 33.8, 11.74, 40);
    makeSide('R', 33.8, 11.74, 41);
  }
  let signCount = 0;

  // +Z 端头横楼（T 字路口对面）：给主角前侧机位一个完整街景背景，挡住街道尽头（仅 showcase 短街）
  if (!EXT) {
    const ez = 42.0, ew = 56, eh = 22;
    const wall = new THREE.Mesh(new THREE.BoxGeometry(ew, eh, 8), makeWallMat('concreteWarm', ew, eh));
    wall.position.set(0, eh / 2, ez + 4);
    wall.castShadow = true; wall.receiveShadow = true;
    groups.wall.add(wall);
    groups.trim.push(boxG(ew - 1, 0.72, 0.3, 0, eh + 0.3, ez - 0.05));
    groups.trim.push(boxG(ew - 0.4, 0.16, 0.32, 0, 3.98, ez - 0.05));
    groups.dark.push(boxG(ew, 0.5, 0.24, 0, 0.25, ez - 0.08));
    for (let f = 0; f <= 6; f++) {
      const ly = 4.2 + f * 3.0; if (ly > eh - 0.9) break;
      groups.trim.push(boxG(ew - 0.6, 0.1, 0.16, 0, ly, ez - 0.06));
    }
    // 上部窗格
    const cols = 15, rows = 5;
    for (let r = 0; r < rows; r++) {
      const wy = 5.2 + r * 3.0; if (wy + 0.9 > eh - 0.8) break;
      for (let c = 0; c < cols; c++) {
        const wx = -ew / 2 + 2.4 + c * ((ew - 4.8) / (cols - 1));
        const wi = Math.floor(rnd() * 16);
        groups.window.push(atlasPlaneG(1.34, 1.62, wi, wx, wy, ez - 0.035, PI));
        groups.dark.push(boxG(1.48, 0.075, 0.1, wx, wy + 0.86, ez - 0.055));
        groups.dark.push(boxG(1.48, 0.075, 0.1, wx, wy - 0.86, ez - 0.055));
        groups.dark.push(boxG(0.075, 1.76, 0.1, wx - 0.7, wy, ez - 0.055));
        groups.dark.push(boxG(0.075, 1.76, 0.1, wx + 0.7, wy, ez - 0.055));
        groups.trim.push(boxG(1.56, 0.075, 0.24, wx, wy - 0.9, ez - 0.1));
        if (rnd() < 0.22 && r > 0) {
          groups.ac.push(boxG(0.72, 0.5, 0.34, wx + 0.86, wy - 1.02, ez - 0.2));
          groups.acDark.push(boxG(0.5, 0.38, 0.02, wx + 0.86, wy - 1.02, ez - 0.385));
        }
      }
    }
    // 底层商铺 9 间
    const bays = 9, bw = (ew - 2.4) / bays;
    for (let i = 0; i < bays; i++) {
      const bx = -ew / 2 + 1.2 + bw * (i + 0.5);
      const def = SHOPS[(i * 3 + 2) % SHOPS.length];
      const closed = i === 4;
      const kind = closed ? 'shutter' : def.kind;
      shopGeos[kind].push(planeG(bw - 0.5, 2.72, bx, 1.58, ez - 0.02, 0, PI, 0));
      groups.glass.push(planeG(bw - 0.5, 2.72, bx, 1.58, ez - 0.065, 0, PI, 0));
      for (const s of [-1, 1]) groups.dark.push(boxG(0.26, 3.16, 0.22, bx + s * (bw / 2 - 0.14), 1.62, ez - 0.09));
      groups.dark.push(boxG(bw - 0.2, 0.18, 0.2, bx, 0.235, ez - 0.09));
      groups.dark.push(boxG(bw - 0.06, 0.5, 0.18, bx, 3.15, ez - 0.06));
      groups.dark.push(boxG(bw - 0.04, 0.9, 0.16, bx, 3.62, ez - 0.02));
      groups.trim.push(boxG(bw - 0.2, 0.1, 0.42, bx, 0.19, ez - 0.18));
      const signW = Math.min(bw - 0.52, 5.4), signH = signW / 6.4;
      shopSignReqs.push({ def, closed, w: signW, h: signH, x: bx, y: 3.62, z: ez - 0.115, ry: PI });
    }
    // 楼顶大字霓虹 + 支架
    const tex = makeSignTexture('科技园 · 不夜城', { width: 1024, height: 200, color: '#ff5aa8', accent: '#58e8ff', sub: '烧烤 · 糖水 · 深夜大排档', dark: '#05070b', aniso });
    const mat = makeSignMaterial(tex, 3.0, 17.3, 0.08);
    signMats.push(mat); signCount++;
    const bb = new THREE.Mesh(new THREE.PlaneGeometry(15.5, 3.0), mat);
    bb.position.set(0, eh + 2.7, ez + 0.5); bb.rotation.y = PI; scene.add(bb);
    groups.dark.push(boxG(16, 0.12, 0.14, 0, eh + 1.15, ez + 0.35));
    groups.dark.push(boxG(16, 0.12, 0.14, 0, eh + 4.25, ez + 0.35));
    for (let k = -3; k <= 3; k++) groups.dark.push(boxG(0.1, 3.3, 0.1, k * 2.4, eh + 2.7, ez + 0.28));
    groups.ac.push(cylG(1.2, 1.2, 2.2, 14, -19, eh + 1.2, ez + 3.2));
    groups.dark.push(cylG(0.025, 0.035, 4.4, 6, 18, eh + 2.2, ez + 2.5));
  }

  // 门头招牌图集：每张图集 4×8=32 格（640×100 像素/格），合并成 1~2 个 mesh
  const SHOP_COLS = 4, SHOP_CELL_W = 640, SHOP_CELL_H = 100, SHOP_PAD = 4;
  for (let a = 0; a * 32 < shopSignReqs.length; a++) {
    const chunk = shopSignReqs.slice(a * 32, a * 32 + 32);
    const rows = Math.ceil(chunk.length / SHOP_COLS);
    const atlas = makeSignAtlas(chunk.map(q => ({
      text: q.def.name, sub: q.def.sub, color: q.def.color, accent: q.def.accent, dark: '#0b0d11', dim: q.closed ? 0.5 : 0
    })), { width: SHOP_CELL_W, height: SHOP_CELL_H, cols: SHOP_COLS, aniso, pad: SHOP_PAD });
    const mat = makeSignMaterial(atlas, 2.05, 0.5 + a * 2.3, 0.12);
    signMats.push(mat);
    const geos = chunk.map((q, i) => atlasRectG(q.w, q.h, i % SHOP_COLS, Math.floor(i / SHOP_COLS), SHOP_COLS, rows, SHOP_CELL_W, SHOP_CELL_H, SHOP_PAD, q.x, q.y, q.z, q.ry));
    const mesh = mergeAll(geos, mat, { name: 'shopSigns' + a });
    if (mesh) scene.add(mesh);
    signCount += chunk.length;
  }

  // 合并静态几何
  scene.add(groups.wall);
  scene.add(mergeAll(groups.window, windowMat, { receive: false, name: 'windows' }));
  scene.add(mergeAll(groups.trim, trimMat, { cast: true, receive: true, name: 'trim' }));
  scene.add(mergeAll(groups.dark, darkMetalMat, { cast: true, receive: true, name: 'darkTrim' }));
  groups.dark.length = 0; // 后续侧招支架单独合并
  scene.add(mergeAll(groups.ac, acMat, { cast: true, receive: true, name: 'ac' }));
  scene.add(mergeAll(groups.acDark, acDarkMat, { name: 'acDark' }));
  scene.add(mergeAll(groups.rail, darkMetalMat, { cast: true, name: 'rails' }));
  const glassMesh = mergeAll(groups.glass, glassMat, { name: 'shopGlass' });
  if (glassMesh) glassMesh.renderOrder = 5;
  scene.add(glassMesh);
  for (const k of SHOP_KINDS) {
    const m = mergeAll(shopGeos[k], shopMats[k], { name: 'shop_' + k });
    if (m) { m.castShadow = false; scene.add(m); }
  }
  awningMats.forEach((mat, i) => {
    const m = mergeAll(awningGeos[i], mat, { cast: true, receive: true, name: 'awning' + i });
    if (m) scene.add(m);
  });
  // 地面灯光溢出：按材质合并（同材质合并后像素不变，长街可省几十次 draw call）
  {
    const byMat = new Map();
    for (const { mat, geo } of spillGeos) {
      if (!byMat.has(mat)) byMat.set(mat, []);
      byMat.get(mat).push(geo);
    }
    for (const [mat, geos] of byMat) {
      const m = mergeAll(geos, mat, { name: 'shopSpill' });
      if (m) { m.renderOrder = 3; scene.add(m); }
    }
  }

  // 竖向侧招（双面，图集合并成 1 个 mesh；每格 256×768 保持 1:3 比例）
  {
    const BLADE_COLS = 4, BLADE_W = 256, BLADE_H = 768, BLADE_PAD = 5;
    const bladeRows = Math.ceil(BLADE_SIGNS.length / BLADE_COLS);
    const atlas = makeSignAtlas(BLADE_SIGNS.map(s => ({ text: s.text, color: s.color, accent: s.accent })), { width: BLADE_W, height: BLADE_H, cols: BLADE_COLS, aniso, pad: BLADE_PAD, vertical: true });
    const mat = makeSignMaterial(atlas, 2.9, 2.1, 0.14);
    signMats.push(mat);
    const geos = [];
    BLADE_SIGNS.forEach((s, i) => {
      const faceX = s.side === 'L' ? STREET.faceL : STREET.faceR;
      const dir = s.side === 'L' ? 1 : -1;
      const w = s.h * 0.33;
      const cx = faceX + dir * (0.52 + w / 2);
      const col = i % BLADE_COLS, row = Math.floor(i / BLADE_COLS);
      geos.push(atlasRectG(w, s.h, col, row, BLADE_COLS, bladeRows, BLADE_W, BLADE_H, BLADE_PAD, cx, s.y, s.z + 0.032, 0));
      geos.push(atlasRectG(w, s.h, col, row, BLADE_COLS, bladeRows, BLADE_W, BLADE_H, BLADE_PAD, cx, s.y, s.z - 0.032, PI));
      // 支架与灯箱背板（背板做薄，避免遮住两面灯箱片）
      groups.dark.push(boxG(0.52, 0.06, 0.06, faceX + dir * 0.27, s.y + s.h * 0.36, s.z));
      groups.dark.push(boxG(0.52, 0.06, 0.06, faceX + dir * 0.27, s.y - s.h * 0.36, s.z));
      groups.dark.push(boxG(w + 0.06, s.h + 0.06, 0.03, cx, s.y, s.z));
    });
    const mesh = mergeAll(geos, mat, { name: 'bladeSigns' });
    if (mesh) scene.add(mesh);
    signCount += BLADE_SIGNS.length;
  }
  // 店招背板 / 侧招支架（合并一次）
  scene.add(mergeAll(groups.dark.splice(0), darkMetalMat, { cast: true, name: 'signBrackets' }));

  // 屋顶大型霓虹字（用实际楼顶高度）
  const bbCandidates = [];
  for (const b of buildings) {
    if (b.side === 'L' && b.zEnd < -88 && b.z > -118) bbCandidates.push(b);
    if (b.side === 'R' && b.zEnd < -44 && b.z > -78) bbCandidates.push(b);
  }
  const billboards = [];
  bbCandidates.slice(0, 2).forEach((b, i) => {
    const text = i === 0 ? '城中村夜市' : '不夜城大排档';
    const sub = i === 0 ? '烧烤 · 糖水 · 24H' : '电鸡维修 · 深夜营业';
    const color = i === 0 ? '#ffb347' : '#54e8ff';
    const accent = i === 0 ? '#54e8ff' : '#ffd166';
    const bw = 8.6, bh = 2.15;
    const tex = makeSignTexture(text, { width: 1024, height: 240, color, accent, sub, dark: '#05070b', aniso });
    const mat = makeSignMaterial(tex, 3.2, 9.1 + i * 3.3, 0.08);
    signMats.push(mat);
    signCount++;
    const x = b.faceX - b.dir * 2.2;
    const y = b.height + 2.5;
    const z = b.zc + 0.1;
    const m = new THREE.Mesh(new THREE.PlaneGeometry(bw, bh), mat);
    m.position.set(x, y, z); scene.add(m); billboards.push(m);
    const frame = new THREE.Group();
    const fm = darkMetalMat;
    const mk = (w, h, d, px, py, pz) => { const mesh = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), fm); mesh.position.set(px, py, pz); mesh.castShadow = true; frame.add(mesh); };
    mk(bw + 0.35, 0.12, 0.14, x, y + bh / 2 + 0.08, z - 0.02);
    mk(bw + 0.35, 0.12, 0.14, x, y - bh / 2 - 0.08, z - 0.02);
    for (let k = -2; k <= 2; k++) mk(0.1, bh + 0.2, 0.1, x + k * (bw / 5), y, z - 0.08);
    for (const s of [-1, 1]) {
      mk(0.09, 2.2, 0.09, x + s * bw * 0.34, y - bh / 2 - 1.25, z - 0.1);
      mk(0.07, 0.07, 0.9, x + s * bw * 0.34, y - bh / 2 - 0.3, z - 0.45);
    }
    // 红色航空障碍灯
    const sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: makeGlowTex('rgba(255,90,60,1)', 'rgba(255,60,30,.4)'), color: 0xff3322, transparent: true, opacity: 0.75, blending: THREE.AdditiveBlending, depthWrite: false }));
    sp.position.set(x, y + bh / 2 + 0.55, z); sp.scale.set(1.6, 1.6, 1); frame.add(sp);
    scene.add(frame);
  });

  return { windowMat, shopMats, signMats, signCount, buildings, billboards, windowAtlas };
}

// ---------------------------------------------------------------------------
// 路灯
// ---------------------------------------------------------------------------
function buildLamps(scene, glowTex) {
  const group = new THREE.Group();
  const poleMat = new THREE.MeshStandardMaterial({ color: 0x1c2025, roughness: 0.42, metalness: 0.85, envMapIntensity: 1.3 });
  const panelMat = new THREE.MeshBasicMaterial({ color: 0xffffff, toneMapped: false, fog: true });
  const coneMats = [];
  const lampMats = [];
  const lk = STREET.length / 228;
  const lampStep = lk > 1.2 ? 42 : 30;
  const lampPositions = [];
  for (let i = 0; ; i++) {
    const z = (lk > 1.2 ? STREET.zNear - 70 : -12) - i * lampStep;
    if (lk <= 1.2 && i >= 6) break;
    if (z < STREET.zFar + 6) break;
    lampPositions.push({ x: i % 2 === 0 ? 8.35 : -8.85, z, side: i % 2 === 0 ? 'R' : 'L' });
  }
  const EXT = lk > 1.2;
  const MAX_REAL_LIGHTS = 6;
  const cones = [];
  const lights = [];
  const halos = [];
  const streakTex = makeStreakTex();
  const poleGeos = [];
  const headGeos = [];
  const panelGeos = [];
  for (const lp of lampPositions) {
    const inward = lp.side === 'R' ? -1 : 1;
    const baseX = lp.x, baseZ = lp.z;
    const topX = baseX + inward * 2.15;
    poleGeos.push(cylBetweenG([baseX, 0.14, baseZ], [baseX, 6.55, baseZ], 0.075, 10));
    poleGeos.push(cylBetweenG([baseX, 6.55, baseZ], [topX, 6.78, baseZ], 0.048, 8));
    poleGeos.push(cylBetweenG([baseX, 5.7, baseZ], [baseX + inward * 1.25, 6.68, baseZ], 0.03, 6));
    poleGeos.push(cylG(0.14, 0.18, 0.5, 10, baseX, 0.39, baseZ));
    headGeos.push(boxG(0.72, 0.13, 0.3, topX, 6.72, baseZ));
    const pg = new THREE.PlaneGeometry(0.56, 0.22); pg.rotateX(PI / 2); pg.translate(topX, 6.645, baseZ);
    panelGeos.push(pg);
    // 灯头光晕
    const halo = new THREE.Sprite(new THREE.SpriteMaterial({ map: glowTex, color: 0xffd9a0, transparent: true, opacity: 0.65, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
    halo.position.set(topX, 6.62, baseZ); halo.scale.set(2.8, 2.8, 1); group.add(halo);
    halos.push({ sprite: halo, base: 0.65 });
    if (!EXT) {
    const streak = new THREE.Sprite(new THREE.SpriteMaterial({ map: streakTex, color: 0xffd2a0, transparent: true, opacity: 0.5, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
    streak.position.set(topX, 6.62, baseZ); streak.scale.set(2.6, 0.28, 1); group.add(streak);
    halos.push({ sprite: streak, base: 0.5 });
  }
    // 点光源：showcase 每灯一盏；长街只保留 6 盏，world.update 里动态跟随相机最近 6 盏
    if (!EXT || lights.length < MAX_REAL_LIGHTS) {
      const pl = new THREE.PointLight(0xffc687, 30, 34, 1.55);
      pl.position.set(topX, 6.15, baseZ); group.add(pl); lights.push(pl);
    }
    // 体积光锥
    const cg = new THREE.CylinderGeometry(0.26, 2.75, 5.7, 26, 1, true);
    // CylinderGeometry 的 uv.y：顶部（灯头）在 v=1，底部 v=0
    const cm = new THREE.ShaderMaterial({
      uniforms: { uColor: { value: new THREE.Color(0xffc687) }, uStrength: { value: 0.12 }, uTime: { value: 0 }, uSeed: { value: lp.z * 0.13 } },
      vertexShader: CONE_VERT, fragmentShader: CONE_FRAG,
      transparent: true, depthWrite: false, side: THREE.DoubleSide, blending: THREE.AdditiveBlending, toneMapped: false, fog: false
    });
    cm.userData.baseStrength = 0.12;
    const cone = new THREE.Mesh(cg, cm);
    cone.position.set(topX, 6.55 - 2.85, baseZ);
    cone.renderOrder = 12;
    group.add(cone); cones.push(cone); coneMats.push(cm);
    lampMats.push({ baseX, topX, z: baseZ, lampPos: new THREE.Vector3(topX, 6.0, baseZ) });
  }
  group.add(mergeAll(poleGeos, poleMat, { cast: true, name: 'lampPoles' }));
  group.add(mergeAll(headGeos, poleMat, { cast: true, name: 'lampHeads' }));
  group.add(mergeAll(panelGeos, panelMat, { name: 'lampPanels' }));
  scene.add(group);
  return { group, panelMat, coneMats, cones, lampMats, lights, halos };
}

// ---------------------------------------------------------------------------
// 街道软装：行道树 / 停放电动车 / 垃圾桶 / 消防栓 / 树池
// ---------------------------------------------------------------------------
function buildStreetDressing(scene) {
  const grp = new THREE.Group();
  const rnd = makeRng(5150);
  // 2026-12-19 录屏审查 W-08：树皮原为 0x1d1610（近乎纯黑），在阴影/夜景立面衬托下完全看不见，只剩树冠像一团绿色悬在半空。
  // 改为可辨认的暖棕树皮 + 加粗树干/分枝，树冠中心与主干顶端拉近，任何光线下都能读出「树干—分枝—树冠」的连接。
  const barkMat = new THREE.MeshStandardMaterial({ color: 0x5e4835, roughness: 0.92, envMapIntensity: 0.15 });
  const leafMat = new THREE.MeshStandardMaterial({ vertexColors: true, roughness: 0.95, metalness: 0.0, envMapIntensity: 0.25 });

  const EXT = STREET.length > 300;
  // 行道树：避开路灯（z = -12/-54/-96... 交替侧）和路牌（z=-3.5）
  const treePos = EXT ? Array.from({ length: Math.ceil(STREET.length / 46) }, (_, i) => {
    const z = STREET.zNear - 44 - i * 46;
    return [i % 2 === 0 ? -10.15 : 10.25, Math.max(STREET.zFar + 14, z)];
  }).filter(([, z]) => z > STREET.zFar + 10) : [
    [-10.15, -21], [10.25, -33], [-10.15, -57], [10.25, -67], [-10.2, -89], [10.25, -97],
    [-10.15, -121], [10.25, -127], [-10.15, -149], [10.25, -153]
  ];
  const trunkGeos = [], leafGeos = [];
  const hash3 = (x, y, z) => { const s = Math.sin(x * 12.9898 + y * 78.233 + z * 37.719) * 43758.5453; return s - Math.floor(s); };
  for (const [tx, tz] of treePos) {
    const h = 3.75 + rnd() * 0.65;
    const lean = (rnd() - 0.5) * 0.2;
    // 树干：底径 0.24 / 顶径 0.12（旧 0.185/0.085 在 30 m 外不足 2 px，读不出树干）
    trunkGeos.push(xf(new THREE.CylinderGeometry(0.12, 0.24, h, 10), tx, 0.142 + h / 2, tz, 0, 0, lean));
    for (let b = 0; b < 4; b++) {
      const ang = rnd() * PI * 2;
      const bx = tx + Math.cos(ang) * 0.85, bz = tz + Math.sin(ang) * 0.85;
      trunkGeos.push(cylBetweenG([tx + lean * 0.5, 0.142 + h * 0.78, tz], [bx, 0.142 + h + 1.2, bz], 0.075, 6));
    }
    const cy = 0.142 + h + 1.12; // 树冠中心下移 0.13 m，让主冠底缘包住主干顶端
    const blobs = 15;
    for (let i = 0; i < blobs; i++) {
      // 中心大团 + 周围卫星团，形成连贯不规则树冠
      const core = i === 0;
      const a = rnd() * PI * 2, rr = core ? 0 : 0.45 + rnd() * 0.95;
      const bx = tx + Math.cos(a) * rr, bz = tz + Math.sin(a) * rr * 0.9;
      const by = cy + (core ? 0.35 : (rnd() - 0.45) * 1.25);
      const r = core ? 1.35 + rnd() * 0.3 : 0.62 + rnd() * 0.48;
      const g = new THREE.SphereGeometry(r, 10, 7);
      const pos = g.attributes.position;
      for (let v = 0; v < pos.count; v++) {
        const ox = pos.getX(v), oy = pos.getY(v), oz = pos.getZ(v);
        const j = 0.84 + 0.32 * hash3(ox * 1.7 + bx, oy * 1.9 + by, oz * 1.6 + bz);
        pos.setXYZ(v, ox * j, oy * (0.76 + 0.26 * hash3(oy * 1.3, oz, ox)) * 0.9, oz * j);
      }
      g.computeVertexNormals();
      // 深绿（线性色值偏低，避免被强日光/路灯打成荧光绿）；逐顶点明暗变化模拟叶团体积
      const c1 = new THREE.Color().setHSL(0.29 + rnd() * 0.06, 0.36 + rnd() * 0.16, 0.012 + rnd() * 0.014);
      const col = new Float32Array(pos.count * 3);
      for (let v = 0; v < pos.count; v++) {
        const k = 0.68 + 0.64 * hash3(pos.getX(v) * 2.3 + bx, pos.getY(v) * 2.1, pos.getZ(v) * 2.7 + bz);
        col[v * 3] = c1.r * k; col[v * 3 + 1] = c1.g * k; col[v * 3 + 2] = c1.b * k;
      }
      g.setAttribute('color', new THREE.BufferAttribute(col, 3));
      xf(g, bx, by, bz, rnd() * 0.4, rnd() * PI, rnd() * 0.4);
      leafGeos.push(g);
    }
  }
  const trunks = mergeAll(trunkGeos, barkMat, { cast: true, receive: true, name: 'treeTrunks' });
  if (trunks) grp.add(trunks);
  const leaves = mergeAll(leafGeos, leafMat, { cast: true, receive: true, name: 'treeLeaves' });
  if (leaves) grp.add(leaves);

  // 街道小件：按材质分桶合并
  const bucket = {};
  const B = (k) => (bucket[k] || (bucket[k] = []));
  const propMats = {
    paintW: new THREE.MeshPhysicalMaterial({ color: 0xb6bdc1, metalness: 0.3, roughness: 0.32, clearcoat: 0.8, clearcoatRoughness: 0.2, envMapIntensity: 1.2 }),
    paintT: new THREE.MeshPhysicalMaterial({ color: 0x2e8f86, metalness: 0.35, roughness: 0.3, clearcoat: 0.8, clearcoatRoughness: 0.2, envMapIntensity: 1.2 }),
    paintG: new THREE.MeshPhysicalMaterial({ color: 0x3a434d, metalness: 0.45, roughness: 0.32, clearcoat: 0.7, clearcoatRoughness: 0.22, envMapIntensity: 1.2 }),
    dark: new THREE.MeshStandardMaterial({ color: 0x111316, roughness: 0.72, metalness: 0.1 }),
    seat: new THREE.MeshStandardMaterial({ color: 0x151517, roughness: 0.6, metalness: 0.02 }),
    rubber: new THREE.MeshStandardMaterial({ color: 0x08090a, roughness: 0.9, metalness: 0.0 }),
    metal: new THREE.MeshStandardMaterial({ color: 0x8e97a2, roughness: 0.3, metalness: 0.9, envMapIntensity: 1.3 }),
    darkMetal: new THREE.MeshStandardMaterial({ color: 0x1c2025, roughness: 0.46, metalness: 0.82, envMapIntensity: 1.2 }),
    lamp: new THREE.MeshStandardMaterial({ color: 0xe9e3ca, roughness: 0.18, metalness: 0.1, emissive: 0x3b3322, emissiveIntensity: 0.5 }),
    tail: new THREE.MeshStandardMaterial({ color: 0x8f1d16, roughness: 0.3, metalness: 0.2, emissive: 0x2a0503, emissiveIntensity: 0.4 }),
    bin: new THREE.MeshStandardMaterial({ color: 0x27352d, roughness: 0.68, metalness: 0.12 }),
    binLid: new THREE.MeshStandardMaterial({ color: 0x1a231e, roughness: 0.6, metalness: 0.15 }),
    hydrant: new THREE.MeshStandardMaterial({ color: 0xb43a2a, roughness: 0.44, metalness: 0.25, envMapIntensity: 1.1 })
  };

  // 停放电动车（简化轮廓 + 圆角车身，车头朝 -Z）
  function parkedScooter(px, pz, ryS, paintKey, withBox) {
    const M = new THREE.Matrix4().compose(new THREE.Vector3(px, 0.142, pz), new THREE.Quaternion().setFromEuler(new THREE.Euler(0, ryS, 0)), new THREE.Vector3(1, 1, 1));
    const put = (k, geo, lx, ly, lz, rx = 0, ry = 0, rz = 0) => {
      const g = xf(geo, lx, ly, lz, rx, ry, rz);
      g.applyMatrix4(M);
      B(k).push(g);
    };
    for (const wz of [-0.54, 0.52]) {
      const tire = new THREE.TorusGeometry(0.215, 0.058, 8, 18); tire.rotateY(PI / 2);
      put('rubber', tire, 0, 0.215, wz);
      const rim = new THREE.CylinderGeometry(0.095, 0.095, 0.065, 14); rim.rotateZ(PI / 2);
      put('metal', rim, 0, 0.215, wz);
    }
    put(paintKey, new RoundedBoxGeometry(0.36, 0.64, 0.13, 2, 0.04), 0, 0.62, -0.43, -0.16);
    put(paintKey, new RoundedBoxGeometry(0.37, 0.31, 0.58, 2, 0.055), 0, 0.49, 0.33);
    put(paintKey, new RoundedBoxGeometry(0.16, 0.06, 0.36, 2, 0.02), 0, 0.46, -0.54, 0.12);
    put('dark', new THREE.BoxGeometry(0.31, 0.06, 0.6), 0, 0.3, -0.06);
    put('seat', new RoundedBoxGeometry(0.3, 0.08, 0.46, 2, 0.03), 0, 0.69, 0.28);
    put('darkMetal', cylBetweenG([-0.27, 0.97, -0.42], [0.27, 0.97, -0.42], 0.019, 8), 0, 0, 0);
    put('darkMetal', cylBetweenG([0, 0.6, -0.46], [0, 0.98, -0.42], 0.032, 8), 0, 0, 0);
    for (const s of [-1, 1]) {
      put('rubber', cylBetweenG([s * 0.23, 0.97, -0.42], [s * 0.31, 0.97, -0.42], 0.03, 8), 0, 0, 0);
      put('darkMetal', cylBetweenG([s * 0.24, 0.98, -0.43], [s * 0.31, 1.12, -0.4], 0.011, 6), 0, 0, 0);
      const mir = new THREE.CylinderGeometry(0.06, 0.06, 0.02, 12); mir.rotateX(PI / 2);
      put('dark', mir, s * 0.31, 1.13, -0.4);
    }
    const hl = new THREE.SphereGeometry(0.062, 10, 8); hl.scale(1.25, 0.85, 0.5);
    put('lamp', hl, 0, 0.78, -0.5);
    put('tail', new THREE.BoxGeometry(0.17, 0.05, 0.03), 0, 0.58, 0.62);
    if (withBox) put('dark', new RoundedBoxGeometry(0.42, 0.4, 0.42, 2, 0.05), 0, 0.95, 0.52);
  }
  const rightRow = [[9.42, -9.4, 0.1, 'paintW', false], [9.45, -10.55, 0.16, 'paintT', false], [9.42, -11.7, 0.09, 'paintG', true], [9.46, -12.85, 0.14, 'paintW', false]];
  if (EXT) {
    const rows = ['paintW', 'paintT', 'paintG', 'paintT'];
    for (let z = -137.4; z > STREET.zFar + 40; z -= 128) {
      for (let k = 0; k < 4; k++) {
        rightRow.push([9.42 + (k % 2) * 0.04, z - k * 1.15, 0.09 + (k * 0.03), rows[(k + Math.abs(Math.round(z))) % 4], k === 2]);
      }
    }
  }
  for (const [x, z, ry, mat, box] of rightRow) parkedScooter(x, z, ry, mat, box);
  const leftRow = [[-9.66, -32.2, PI + 0.1, 'paintT', false], [-9.68, -33.35, PI + 0.06, 'paintW', false], [-9.66, -34.5, PI + 0.12, 'paintG', false]];
  if (EXT) {
    for (let z = -150; z > STREET.zFar + 40; z -= 170) {
      leftRow.push([-9.66, z, PI + 0.1, 'paintT', false], [-9.68, z - 1.15, PI + 0.06, 'paintW', false], [-9.66, z - 2.3, PI + 0.12, 'paintG', true]);
    }
  }
  for (const [x, z, ry, mat, box] of leftRow) parkedScooter(x, z, ry, mat, box);

  // 垃圾桶（左/右人行道）
  const binDefs = [[9.18, -22.5], [-9.48, -49], [9.18, -66], [-9.48, -113]];
  if (EXT) for (let z = -22.5; z > STREET.zFar + 30; z -= 96) binDefs.push([9.18, z], [-9.48, z - 31]);
  for (const [bx, bz] of binDefs) {
    B('bin').push(boxG(0.52, 0.84, 0.5, bx, 0.142 + 0.42, bz));
    B('binLid').push(boxG(0.57, 0.065, 0.55, bx, 0.142 + 0.87, bz));
    B('dark').push(boxG(0.44, 0.1, 0.03, bx, 0.142 + 0.68, bz + 0.26));
  }
  // 消防栓
  const hydrantDefs = [[8.92, -17.4], [-9.38, -62]];
  if (EXT) for (let z = -17.4; z > STREET.zFar + 30; z -= 150) hydrantDefs.push([8.92, z], [-9.38, z - 66]);
  for (const [hx, hz] of hydrantDefs) {
    B('hydrant').push(cylG(0.105, 0.125, 0.5, 12, hx, 0.142 + 0.25, hz));
    const dome = new THREE.SphereGeometry(0.108, 12, 8); dome.scale(1, 0.7, 1);
    B('hydrant').push(xf(dome, hx, 0.142 + 0.52, hz));
    const cap = new THREE.CylinderGeometry(0.065, 0.065, 0.1, 10); cap.rotateZ(PI / 2);
    B('hydrant').push(xf(cap, hx, 0.142 + 0.38, hz));
    B('metal').push(cylG(0.13, 0.14, 0.03, 12, hx, 0.142 + 0.015, hz));
  }
  // 树池边框
  for (const [tx, tz] of treePos) {
    for (const [ox, oz, w, d] of [[0, -0.52, 1.06, 0.06], [0, 0.52, 1.06, 0.06], [-0.52, 0, 0.06, 1.06], [0.52, 0, 0.06, 1.06]]) {
      B('darkMetal').push(boxG(w, 0.035, d, tx + ox, 0.162, tz + oz));
    }
  }

  const propMeshes = [];
  for (const k of Object.keys(bucket)) {
    const mesh = mergeAll(bucket[k], propMats[k], { cast: true, receive: true, name: 'props_' + k });
    if (mesh) { grp.add(mesh); propMeshes.push(mesh); }
  }
  scene.add(grp);
  return { grp, propMeshes, leafMat, barkMat };
}

// 架空线缆（跨街悬链线 + 沿街纵向线）
function buildCables(scene) {
  const geos = [];
  const rnd = makeRng(9091);
  const spanZ = [];
  if (STREET.length > 300) {
    for (let z = STREET.zNear - 18; z > STREET.zFar + 8; z -= 24) spanZ.push(z);
  } else {
    spanZ.push(-8, -24, -40, -58, -76, -94, -112, -130, -148, -166, -180);
  }
  const x0 = STREET.faceL + 0.06, x1 = STREET.faceR - 0.05;
  for (const z of spanZ) {
    const n = 2 + (rnd() * 2 | 0);
    for (let i = 0; i < n; i++) {
      const zz = z + (rnd() - 0.5) * 1.4;
      const yL = 7.1 + rnd() * 3.0, yR = 6.8 + rnd() * 3.2;
      const sag = 0.35 + rnd() * 0.7;
      const pts = [];
      for (let s = 0; s <= 8; s++) {
        const u = s / 8;
        pts.push(new THREE.Vector3(x0 + (x1 - x0) * u, yL * (1 - u) + yR * u - Math.sin(u * PI) * sag, zz + (rnd() - 0.5) * 0.1));
      }
      geos.push(new THREE.TubeGeometry(new THREE.CatmullRomCurve3(pts), 16, 0.016, 4, false));
    }
  }
  const zTop = STREET.zNear - 2, zBot = STREET.zFar + 2, zLen = zTop - zBot;
  const segs = Math.max(15, Math.round(zLen / 15));
  for (let k = 0; k < 3; k++) {
    const pts = [];
    const y0 = 6.4 + k * 0.55, xl = STREET.faceL + 0.14 + k * 0.06;
    for (let s = 0; s <= segs; s++) {
      const z = zTop - s * (zLen / segs);
      pts.push(new THREE.Vector3(xl, y0 + Math.sin(s * 1.3 + k) * 0.1 - Math.sin((s / segs) * PI) * 0.45, z));
    }
    geos.push(new THREE.TubeGeometry(new THREE.CatmullRomCurve3(pts), Math.min(360, segs * 4), 0.015, 4, false));
  }
  const merged = BufferGeometryUtils.mergeGeometries(geos, false);
  geos.forEach(g => g.dispose());
  if (!merged) return null;
  const mesh = new THREE.Mesh(merged, new THREE.MeshBasicMaterial({ color: 0x07090d, fog: true }));
  mesh.name = 'cables';
  scene.add(mesh);
  return mesh;
}

// ---------------------------------------------------------------------------
// 主角电鸡 + 骑手 + 外卖箱（GLB）
// ---------------------------------------------------------------------------
function capsuleBetween(a, b, r, mat, radial = 10) {
  const va = new THREE.Vector3(...a), vb = new THREE.Vector3(...b);
  const dir = vb.clone().sub(va); const len = dir.length();
  const g = new THREE.CapsuleGeometry(r, Math.max(len - r * 1.2, 0.02), 5, radial);
  const m = new THREE.Mesh(g, mat);
  m.position.copy(va).add(vb).multiplyScalar(0.5);
  m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), dir.normalize());
  m.castShadow = true; m.receiveShadow = false;
  return m;
}
function cylinderBetween(a, b, r, mat, seg = 10) {
  const va = new THREE.Vector3(...a), vb = new THREE.Vector3(...b);
  const dir = vb.clone().sub(va); const len = dir.length();
  const m = new THREE.Mesh(new THREE.CylinderGeometry(r, r, len, seg), mat);
  m.position.copy(va).add(vb).multiplyScalar(0.5);
  m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), dir.normalize());
  m.castShadow = true;
  return m;
}

function buildWheel(R = 0.29, tube = 0.075, rimR = 0.135, mats, opts = {}) {
  // 2026-12-20 模型精度：轮胎提分段 + 胎纹凹凸贴图（rubber.bumpMap）、轮辋改车削断面（LatheGeometry）、
  // 圆角辐条、轮毂电机鼓包（后轮）——全部挂在既有车轮组内，不新增 draw call 之外的结构。
  const g = new THREE.Group();
  const tire = new THREE.Mesh(new THREE.TorusGeometry(R - tube, tube, 18, 44), mats.rubber);
  tire.rotation.y = PI / 2; tire.castShadow = true; g.add(tire);
  const rimPts = [
    new THREE.Vector2(rimR * 0.38, -0.036), new THREE.Vector2(rimR * 0.9, -0.043), new THREE.Vector2(rimR * 1.0, -0.03),
    new THREE.Vector2(rimR * 1.0, 0.03), new THREE.Vector2(rimR * 0.9, 0.043), new THREE.Vector2(rimR * 0.38, 0.036)
  ];
  const rim = new THREE.Mesh(new THREE.LatheGeometry(rimPts, 28), mats.metal);
  rim.rotation.z = PI / 2; rim.castShadow = true; g.add(rim);
  const ring = new THREE.Mesh(new THREE.TorusGeometry(rimR * 1.02, 0.014, 10, 32), mats.darkMetal);
  ring.rotation.y = PI / 2; g.add(ring);
  const hub = new THREE.Mesh(new THREE.CylinderGeometry(0.052, 0.052, 0.115, 16), mats.darkMetal);
  hub.rotation.z = PI / 2; g.add(hub);
  for (let i = 0; i < 5; i++) {
    const sp = new THREE.Mesh(new THREE.CapsuleGeometry(0.017, rimR * 1.2, 4, 8), mats.metal);
    sp.rotation.x = (i / 5) * PI * 2; g.add(sp);
  }
  if (opts.motor) {
    // 后轮毂电机鼓包：轮毂加粗 + 金属端盖
    const motor = new THREE.Mesh(new THREE.CylinderGeometry(0.094, 0.094, 0.122, 22), mats.darkMetal);
    motor.rotation.z = PI / 2; motor.castShadow = true; g.add(motor);
    const cap = new THREE.Mesh(new THREE.CylinderGeometry(0.054, 0.054, 0.132, 18), mats.metal);
    cap.rotation.z = PI / 2; g.add(cap);
  }
  return g;
}

function buildScooter(aniso) {
  const group = new THREE.Group();
  // 胎纹凹凸贴图（运行时 Canvas，64×16 人字纹）：贴在橡胶材质上，随 Torus UV 环绕 44 次
  const treadTex = (() => {
    try {
      const c = document.createElement('canvas'); c.width = 64; c.height = 16; const g = c.getContext('2d');
      g.fillStyle = '#808080'; g.fillRect(0, 0, 64, 16);
      g.strokeStyle = '#1c1c1c'; g.lineWidth = 3;
      for (let i = -2; i < 6; i++) { g.beginPath(); g.moveTo(i * 16, 0); g.lineTo(i * 16 + 12, 16); g.stroke(); g.beginPath(); g.moveTo(i * 16 + 16, 0); g.lineTo(i * 16 + 4, 16); g.stroke(); }
      const t = new THREE.CanvasTexture(c); t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(1, 44); t.anisotropy = Math.min(8, aniso || 4); return t;
    } catch (e) { return null; }
  })();
  const mats = {
    paint: new THREE.MeshPhysicalMaterial({ color: 0x2e3d4b, metalness: 0.62, roughness: 0.26, clearcoat: 0.95, clearcoatRoughness: 0.12, envMapIntensity: 2.0 }),
    paintAccent: new THREE.MeshPhysicalMaterial({ color: 0x1e968b, metalness: 0.45, roughness: 0.3, clearcoat: 0.7, clearcoatRoughness: 0.2, envMapIntensity: 1.5 }),
    plastic: new THREE.MeshStandardMaterial({ color: 0x121418, roughness: 0.72, metalness: 0.05 }),
    seat: new THREE.MeshStandardMaterial({ color: 0x17191c, roughness: 0.58, metalness: 0.02 }),
    rubber: new THREE.MeshStandardMaterial({ color: 0x101214, roughness: 0.86, metalness: 0.0, bumpMap: treadTex || null, bumpScale: treadTex ? 0.9 : 1 }),
    metal: new THREE.MeshStandardMaterial({ color: 0x7f8893, roughness: 0.3, metalness: 0.9, envMapIntensity: 1.4 }),
    darkMetal: new THREE.MeshStandardMaterial({ color: 0x20242a, roughness: 0.36, metalness: 0.88, envMapIntensity: 1.3 }),
    skin: new THREE.MeshStandardMaterial({ color: 0xc58f6c, roughness: 0.68 }),
    jacket: new THREE.MeshStandardMaterial({ color: 0xebe8df, roughness: 0.80 }), // 兜底骑手也统一白衬衫
    jacketDark: new THREE.MeshStandardMaterial({ color: 0x1c2a38, roughness: 0.78 }),
    pants: new THREE.MeshStandardMaterial({ color: 0x222730, roughness: 0.82 }),
    helmet: new THREE.MeshPhysicalMaterial({ color: 0xd3d6d8, roughness: 0.48, metalness: 0.08, clearcoat: 0.22, clearcoatRoughness: 0.30, envMapIntensity: 1.0 }), // 主角设定浅灰头盔
    visor: new THREE.MeshPhysicalMaterial({ color: 0x05080c, roughness: 0.05, metalness: 0.75, clearcoat: 1.0, clearcoatRoughness: 0.04, envMapIntensity: 2.4 }),
    reflect: new THREE.MeshStandardMaterial({ color: 0xd7ef45, roughness: 0.44, metalness: 0.05, emissive: 0x2f3a08, emissiveIntensity: 0.7 }),
    mirror: new THREE.MeshStandardMaterial({ color: 0x8b98a6, roughness: 0.08, metalness: 1.0, envMapIntensity: 1.8 }),
    windshield: new THREE.MeshPhysicalMaterial({ color: 0x16252f, roughness: 0.04, metalness: 0.0, transparent: true, opacity: 0.42, clearcoat: 1.0, clearcoatRoughness: 0.03, envMapIntensity: 1.15, side: THREE.DoubleSide, depthWrite: false }),
    amber: new THREE.MeshStandardMaterial({ color: 0xff9a2a, roughness: 0.3, metalness: 0.1, emissive: 0x6b3200, emissiveIntensity: 0.9 }),
    tail: new THREE.MeshBasicMaterial({ color: new THREE.Color(2.4, 0.12, 0.06), toneMapped: false }),
    head: new THREE.MeshBasicMaterial({ color: new THREE.Color(2.45, 2.2, 1.85), toneMapped: false }),
    screen: new THREE.MeshBasicMaterial({ color: new THREE.Color(0.16, 0.75, 0.95), toneMapped: false })
  };
  const add = (m) => { m.castShadow = true; m.receiveShadow = true; group.add(m); return m; };

  // 车轮
  const wf = buildWheel(0.29, 0.08, 0.12, mats); wf.position.set(0, 0.29, -0.64); wf.castShadow = true; group.add(wf);
  const wr = buildWheel(0.29, 0.085, 0.12, mats, { motor: true }); wr.position.set(0, 0.29, 0.66); wr.castShadow = true; group.add(wr);
  // 前挡泥板 / 刹车盘 / 卡钳
  const fender = add(new THREE.Mesh(new RoundedBoxGeometry(0.15, 0.055, 0.4, 2, 0.025), mats.paint)); fender.position.set(0, 0.485, -0.64); fender.rotation.x = 0.22;
  const disc = add(new THREE.Mesh(new THREE.CylinderGeometry(0.115, 0.115, 0.014, 20), mats.metal)); disc.rotation.z = PI / 2; disc.position.set(0.085, 0.29, -0.64);
  const caliper = add(new THREE.Mesh(new THREE.BoxGeometry(0.045, 0.085, 0.11), mats.paintAccent)); caliper.position.set(0.085, 0.32, -0.52);
  // 后减震
  for (const s of [-1, 1]) add(cylinderBetween([s * 0.16, 0.31, 0.66], [s * 0.16, 0.5, 0.5], 0.025, mats.darkMetal));
  // 侧撑
  add(cylinderBetween([-0.19, 0.3, 0.2], [-0.27, 0.05, 0.28], 0.014, mats.darkMetal));

  // 前盾 / 后车身
  add(extrudeZY([[-0.35, 0.72], [-0.43, 0.98], [-0.35, 1.06], [-0.26, 1.01], [-0.27, 0.74], [-0.31, 0.52], [-0.39, 0.43], [-0.31, 0.36], [-0.17, 0.46], [-0.21, 0.72]], 0.43, mats.paint, 0.03));
  add(extrudeZY([[0.02, 0.43], [0.12, 0.62], [0.34, 0.70], [0.62, 0.68], [0.80, 0.61], [0.85, 0.53], [0.68, 0.48], [0.40, 0.50], [0.20, 0.40]], 0.37, mats.paint, 0.03));
  // 侧饰条（青绿色）
  for (const s of [-1, 1]) {
    add(new THREE.Mesh(new THREE.BoxGeometry(0.025, 0.085, 0.42), mats.paintAccent)).position.set(s * 0.195, 0.6, 0.43);
  }
  // 踏板
  add(new THREE.Mesh(new THREE.BoxGeometry(0.38, 0.065, 0.74), mats.plastic)).position.set(0, 0.375, -0.12);
  for (const s of [-1, 1]) add(new THREE.Mesh(new THREE.BoxGeometry(0.045, 0.12, 0.62), mats.plastic)).position.set(s * 0.195, 0.35, -0.1);
  // 后挡泥板
  add(new THREE.Mesh(new THREE.BoxGeometry(0.27, 0.04, 0.5), mats.plastic)).position.set(0, 0.635, 0.67);
  // 座垫
  add(new THREE.Mesh(new THREE.BoxGeometry(0.30, 0.085, 0.48), mats.seat)).position.set(0, 0.785, 0.28);
  add(new THREE.Mesh(new THREE.BoxGeometry(0.29, 0.07, 0.32), mats.seat)).position.set(0, 0.815, 0.68);
  // 后货架
  const rackA = [];
  for (const s of [-1, 1]) {
    rackA.push(new THREE.Mesh(new THREE.BoxGeometry(0.035, 0.035, 0.6), mats.darkMetal)); rackA[rackA.length - 1].position.set(s * 0.15, 0.735, 0.72);
    rackA.push(new THREE.Mesh(new THREE.BoxGeometry(0.035, 0.19, 0.035), mats.darkMetal)); rackA[rackA.length - 1].position.set(s * 0.15, 0.645, 0.98);
  }
  add(new THREE.Mesh(new THREE.BoxGeometry(0.34, 0.03, 0.03), mats.darkMetal)).position.set(0, 0.735, 0.42);
  add(new THREE.Mesh(new THREE.BoxGeometry(0.34, 0.03, 0.03), mats.darkMetal)).position.set(0, 0.735, 1.0);
  rackA.forEach(add);
  // 前叉 / 车把 / 立管
  for (const s of [-1, 1]) {
    add(cylinderBetween([s * 0.075, 0.29, -0.64], [s * 0.065, 0.95, -0.49], 0.027, mats.metal));
  }
  add(cylinderBetween([0, 0.5, -0.62], [0, 1.06, -0.43], 0.036, mats.darkMetal));
  add(cylinderBetween([-0.31, 1.07, -0.41], [0.31, 1.07, -0.41], 0.022, mats.darkMetal));
  const mirrors = [];
  for (const s of [-1, 1]) {
    add(cylinderBetween([s * 0.25, 1.07, -0.41], [s * 0.33, 1.07, -0.41], 0.032, mats.rubber));
    add(new THREE.Mesh(new THREE.BoxGeometry(0.16, 0.018, 0.028), mats.darkMetal)).position.set(s * 0.27, 1.04, -0.37);
    // 后视镜
    add(cylinderBetween([s * 0.27, 1.07, -0.42], [s * 0.35, 1.235, -0.4], 0.012, mats.darkMetal));
    const mirHousing = new THREE.Mesh(new THREE.CylinderGeometry(0.078, 0.078, 0.028, 16), mats.plastic);
    mirHousing.rotation.x = PI / 2; mirHousing.position.set(s * 0.35, 1.26, -0.4); add(mirHousing);
    const mirGlass = new THREE.Mesh(new THREE.CircleGeometry(0.065, 16), mats.mirror);
    mirGlass.position.set(s * 0.35, 1.26, -0.382); add(mirGlass); mirrors.push(mirHousing, mirGlass);
  }
  // 仪表
  const dash = add(new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.09, 0.06), mats.plastic));
  dash.position.set(0, 1.015, -0.36);
  const screen = new THREE.Mesh(new THREE.PlaneGeometry(0.15, 0.055), mats.screen);
  screen.position.set(0, 1.02, -0.328); group.add(screen);
  // 风挡（半透明烟灰玻璃 + 黑色边框）
  const shield = new THREE.Mesh(new THREE.PlaneGeometry(0.44, 0.44, 4, 2), mats.windshield);
  shield.position.set(0, 1.2, -0.515); shield.rotation.x = -0.3; shield.renderOrder = 4; group.add(shield);
  add(cylinderBetween([-0.22, 1.02, -0.47], [-0.2, 1.4, -0.56], 0.012, mats.darkMetal));
  add(cylinderBetween([0.22, 1.02, -0.47], [0.2, 1.4, -0.56], 0.012, mats.darkMetal));
  add(cylinderBetween([-0.2, 1.415, -0.565], [0.2, 1.415, -0.565], 0.012, mats.darkMetal));
  // 大灯
  const headLens = add(new THREE.Mesh(new THREE.SphereGeometry(0.08, 18, 12), mats.head));
  headLens.scale.set(1.18, 0.86, 0.4); headLens.position.set(0, 0.82, -0.57);
  const headRing = add(new THREE.Mesh(new THREE.TorusGeometry(0.086, 0.015, 8, 20), mats.darkMetal));
  headRing.position.set(0, 0.82, -0.56);
  // 转向灯 + 车标
  for (const s of [-1, 1]) {
    const ts = add(new THREE.Mesh(new THREE.SphereGeometry(0.026, 10, 8), mats.amber)); ts.position.set(s * 0.165, 0.87, -0.52);
    add(new THREE.Mesh(new THREE.BoxGeometry(0.09, 0.02, 0.02), mats.darkMetal)).position.set(s * 0.11, 0.93, -0.525);
  }
  // 尾灯 + 牌照
  const tail = new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.06, 0.035), mats.tail);
  tail.position.set(0, 0.6, 0.862); group.add(tail);
  const plate = new THREE.Mesh(new THREE.PlaneGeometry(0.26, 0.1), new THREE.MeshStandardMaterial({ map: makePlateTex(), roughness: 0.5, metalness: 0.2, emissive: 0x111111, emissiveIntensity: 0.5 }));
  plate.position.set(0, 0.47, 0.885); plate.rotation.x = -0.08; group.add(plate);
  // 反光片
  add(new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.03, 0.02), mats.reflect)).position.set(0, 0.7, 0.86);

  // 骑手
  const rider = new THREE.Group();
  const radd = (m) => { m.castShadow = true; rider.add(m); return m; };
  radd(capsuleBetween([0, 0.9, 0.27], [0, 1.27, 0.1], 0.165, mats.jacket, 12));
  // 领口 + 前胸拉链 + 胸前反光条
  const collar = new THREE.Mesh(new THREE.CylinderGeometry(0.085, 0.1, 0.09, 12), mats.jacketDark);
  collar.position.set(0, 1.35, 0.02); radd(collar);
  const zip = new THREE.Mesh(new THREE.BoxGeometry(0.014, 0.3, 0.012), mats.metal);
  zip.position.set(0, 1.09, 0.015); zip.rotation.x = 0.3; radd(zip);
  for (const s of [-1, 1]) {
    const chest = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.03, 0.014), mats.reflect);
    chest.position.set(s * 0.105, 1.2, 0.03); chest.rotation.x = 0.3; radd(chest);
    const shoulder = new THREE.Mesh(new THREE.BoxGeometry(0.06, 0.03, 0.12), mats.reflect);
    shoulder.position.set(s * 0.2, 1.33, 0.05); shoulder.rotation.z = s * 0.35; radd(shoulder);
  }
  // 背部反光条
  for (const yy of [1.04, 1.15]) {
    const strip = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.052, 0.022), mats.reflect);
    strip.position.set(0, yy, 0.365); strip.rotation.x = -0.26; radd(strip);
  }
  for (const s of [-1, 1]) {
    const vs = new THREE.Mesh(new THREE.BoxGeometry(0.045, 0.2, 0.02), mats.reflect);
    vs.position.set(s * 0.115, 1.12, 0.335); vs.rotation.x = -0.26; radd(vs);
  }
  // 手臂
  for (const s of [-1, 1]) {
    radd(capsuleBetween([s * 0.19, 1.26, 0.08], [s * 0.28, 1.1, -0.1], 0.062, mats.jacket));
    radd(capsuleBetween([s * 0.28, 1.1, -0.1], [s * 0.28, 1.055, -0.37], 0.056, mats.jacket));
    radd(capsuleBetween([s * 0.275, 1.1, -0.1], [s * 0.28, 1.08, -0.22], 0.063, mats.jacketDark));
    const glove = new THREE.Mesh(new THREE.CapsuleGeometry(0.048, 0.05, 4, 10), mats.jacketDark); glove.rotation.z = PI / 2; glove.position.set(s * 0.28, 1.06, -0.385); radd(glove);
  }
  // 腿
  for (const s of [-1, 1]) {
    radd(capsuleBetween([s * 0.12, 0.86, 0.25], [s * 0.2, 0.64, -0.02], 0.088, mats.pants));
    radd(capsuleBetween([s * 0.2, 0.64, -0.02], [s * 0.19, 0.39, -0.04], 0.078, mats.pants));
    const boot = new THREE.Mesh(new THREE.BoxGeometry(0.115, 0.105, 0.27), mats.plastic);
    boot.position.set(s * 0.19, 0.33, -0.09); radd(boot);
  }
  // 颈部 + 全盔（不露皮肤，避免人偶感）
  // 2026-12-20 模型精度：头盔件收进独立 helmetRig（原位 0,1.5,0 为盔心），程序化兜底骑手直接挂在 rider 下；
  // 接入 Antony 蒙皮骑手时由 main.js 把 helmetRig 重新挂到 mixamorig_Head_0 头骨上（见 attachHeroRider）。
  radd(new THREE.Mesh(new THREE.CylinderGeometry(0.058, 0.07, 0.1, 10), mats.plastic)).position.set(0, 1.37, 0.01);
  const helmetRig = new THREE.Group(); helmetRig.name = 'hero-helmet-rig';
  helmetRig.position.set(0, 1.5, 0); rider.add(helmetRig);
  const hadd = (m) => { m.castShadow = true; helmetRig.add(m); return m; };
  const helmet = new THREE.Mesh(new THREE.SphereGeometry(0.168, 30, 22), mats.helmet);
  helmet.scale.set(1.0, 1.0, 1.07); hadd(helmet);
  // 盔顶青绿色饰条
  const hStripe = new THREE.Mesh(new THREE.BoxGeometry(0.034, 0.022, 0.27), mats.paintAccent);
  hStripe.position.set(0, 0.162, 0.0); hadd(hStripe);
  // 前风挡面罩（局部 -Z 为车头方向）
  const visor = new THREE.Mesh(new THREE.SphereGeometry(1, 22, 14), mats.visor);
  visor.scale.set(0.128, 0.062, 0.08); visor.position.set(0, 0.01, -0.125); hadd(visor);
  // 全盔下巴护弓
  const chin = new THREE.Mesh(new THREE.CapsuleGeometry(0.045, 0.135, 4, 10), mats.helmet);
  chin.rotation.z = PI / 2; chin.position.set(0, -0.098, -0.088); hadd(chin);
  // 盔顶通风口 + 面罩上沿胶条 + 下巴进气口
  for (const zz of [-0.05, 0.02, 0.09]) {
    const vent = new THREE.Mesh(new THREE.BoxGeometry(0.052, 0.014, 0.035), mats.plastic);
    vent.position.set(0, 0.164, zz); hadd(vent);
  }
  const visorTrim = new THREE.Mesh(new THREE.BoxGeometry(0.24, 0.018, 0.02), mats.plastic);
  visorTrim.position.set(0, 0.056, -0.122); hadd(visorTrim);
  const chinVent = new THREE.Mesh(new THREE.BoxGeometry(0.075, 0.022, 0.02), mats.plastic);
  chinVent.position.set(0, -0.09, -0.172); hadd(chinVent);
  group.add(rider);

  // —— 推车步行者（2026-12-19 录屏审查 W-05）——
  // S4 电子市场步行街「禁行电动车，只能推车」时旧版仍显示坐姿骑手，规则与画面矛盾。
  // 新增站在车左侧扶把推行的步行者（同款外套/反光条/全盔；髋-膝两段关节 + 摆臂，随轮角摆动），推行时与坐姿骑手互斥显示。
  const walker = new THREE.Group();
  walker.position.set(-0.46, 0, 0.02); walker.visible = false; group.add(walker);
  const wadd = (m, parent = walker) => { m.castShadow = true; parent.add(m); return m; };
  wadd(capsuleBetween([0, 0.94, 0.02], [0, 1.34, -0.04], 0.16, mats.jacket, 12));
  const wCollar = new THREE.Mesh(new THREE.CylinderGeometry(0.085, 0.1, 0.09, 12), mats.jacketDark); wCollar.position.set(0, 1.42, -0.04); wadd(wCollar);
  for (const yy of [1.02, 1.14]) { const strip = new THREE.Mesh(new THREE.BoxGeometry(0.28, 0.05, 0.022), mats.reflect); strip.position.set(0, yy, 0.185); strip.rotation.x = 0.1; wadd(strip); }
  wadd(new THREE.Mesh(new THREE.CylinderGeometry(0.058, 0.07, 0.1, 10), mats.plastic)).position.set(0, 1.44, -0.04);
  const wHelmet = new THREE.Mesh(new THREE.SphereGeometry(0.168, 26, 18), mats.helmet); wHelmet.scale.set(1.0, 1.0, 1.07); wHelmet.position.set(0, 1.57, -0.05); wadd(wHelmet);
  const wHStripe = new THREE.Mesh(new THREE.BoxGeometry(0.034, 0.022, 0.27), mats.paintAccent); wHStripe.position.set(0, 1.732, -0.05); wadd(wHStripe);
  const wVisor = new THREE.Mesh(new THREE.SphereGeometry(1, 22, 14), mats.visor); wVisor.scale.set(0.128, 0.062, 0.08); wVisor.position.set(0, 1.58, -0.175); wadd(wVisor);
  const wChin = new THREE.Mesh(new THREE.CapsuleGeometry(0.045, 0.135, 4, 10), mats.helmet); wChin.rotation.z = PI / 2; wChin.position.set(0, 1.472, -0.138); wadd(wChin);
  // 右手扶住左车把（车把在 group 坐标 (-0.28, 1.055, -0.37) → walker 局部 (+0.18, 1.055, -0.39)）
  wadd(capsuleBetween([0.17, 1.32, -0.02], [0.25, 1.14, -0.13], 0.06, mats.jacket));
  wadd(capsuleBetween([0.25, 1.14, -0.13], [0.18, 1.06, -0.37], 0.054, mats.jacket));
  wadd(capsuleBetween([0.235, 1.15, -0.12], [0.25, 1.1, -0.2], 0.062, mats.jacketDark));
  const wGloveR = new THREE.Mesh(new THREE.CapsuleGeometry(0.048, 0.05, 4, 10), mats.jacketDark); wGloveR.rotation.z = PI / 2; wGloveR.position.set(0.18, 1.06, -0.385); wadd(wGloveR);
  // 左臂：以肩为轴自然摆动
  const armL = new THREE.Group(); armL.position.set(-0.18, 1.32, -0.02); walker.add(armL);
  wadd(capsuleBetween([0, 0, 0], [-0.06, -0.2, -0.05], 0.06, mats.jacket), armL);
  wadd(capsuleBetween([-0.06, -0.2, -0.05], [-0.05, -0.36, -0.18], 0.054, mats.jacket), armL);
  const wGloveL = new THREE.Mesh(new THREE.CapsuleGeometry(0.05, 0.055, 4, 10), mats.jacketDark); wGloveL.rotation.x = 0.9; wGloveL.position.set(-0.05, -0.39, -0.21); wadd(wGloveL, armL);
  // 双腿：髋-膝两段关节
  function wLeg(sx) {
    const hip = new THREE.Group(); hip.position.set(sx * 0.095, 0.92, 0.0); walker.add(hip);
    wadd(capsuleBetween([0, 0, 0], [0, -0.42, 0], 0.085, mats.pants), hip);
    const knee = new THREE.Group(); knee.position.set(0, -0.42, 0); hip.add(knee);
    wadd(capsuleBetween([0, 0, 0], [0, -0.4, 0], 0.072, mats.pants), knee);
    const boot = new THREE.Mesh(new THREE.BoxGeometry(0.115, 0.105, 0.27), mats.plastic); boot.position.set(0, -0.44, -0.05); wadd(boot, knee);
    return { hip, knee };
  }
  const legL = wLeg(-1), legR = wLeg(1);

  // 外卖箱挂点
  const boxAnchor = new THREE.Group();
  boxAnchor.position.set(0, 0.765, 0.7);
  group.add(boxAnchor);

  group.userData = { wheels: [wf, wr], boxAnchor, mats, shield, screen, rider, walker, walkParts: { armL, legL, legR }, mirrors, helmetRig };
  return group;
}

function attachCommuterBag(anchor) {
  if (!anchor) return null;
  const g = new THREE.Group(); g.name = 'commuter-office-tailbag';
  const fabric = new THREE.MeshStandardMaterial({ color: 0x2b313a, roughness: 0.88, metalness: 0.02 });
  const trim = new THREE.MeshStandardMaterial({ color: 0x171a1f, roughness: 0.65, metalness: 0.05 });
  const refl = new THREE.MeshStandardMaterial({ color: 0xc9d1d6, roughness: 0.35, metalness: 0.25 });
  // 小号商务通勤尾包（约 30×22×22 cm，比外卖方箱小一圈，柔和倒角观感用分层盒实现）
  const body = new THREE.Mesh(new THREE.BoxGeometry(0.30, 0.21, 0.23), fabric); body.position.set(0, 0.115, 0); body.castShadow = true; body.receiveShadow = true; g.add(body);
  const top = new THREE.Mesh(new THREE.BoxGeometry(0.27, 0.035, 0.20), fabric); top.position.set(0, 0.232, -0.005); g.add(top);
  const bottom = new THREE.Mesh(new THREE.BoxGeometry(0.29, 0.018, 0.22), trim); bottom.position.set(0, 0.012, 0); g.add(bottom);
  // 手提带 + 两侧织带 + 反光细条
  const handle = new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.016, 0.024), trim); handle.position.set(0, 0.262, 0); g.add(handle);
  for (const s of [-1, 1]) {
    const post = new THREE.Mesh(new THREE.BoxGeometry(0.018, 0.028, 0.022), trim); post.position.set(s * 0.055, 0.25, 0); g.add(post);
    const strap = new THREE.Mesh(new THREE.BoxGeometry(0.022, 0.20, 0.006), trim); strap.position.set(s * 0.095, 0.115, 0.117); g.add(strap);
  }
  const stripe = new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.016, 0.006), refl); stripe.position.set(0, 0.15, 0.118); g.add(stripe);
  anchor.add(g);
  anchor.userData.loaded = true;
  anchor.userData.kind = 'commuter-top-bag';
  anchor.userData.size = new THREE.Vector3(0.30, 0.26, 0.23);
  return g;
}

async function attachDeliveryBox(anchor, aniso) {
  try {
    const loader = new GLTFLoader();
    loader.setDRACOLoader(getShowcaseDraco());
    const url = new URL('../assets/models/delivery_box_sf3d_8k.glb', import.meta.url).href;
    const gltf = await loader.loadAsync(url);
    const obj = gltf.scene;
    obj.traverse(o => {
      if (o.isMesh) {
        o.castShadow = true; o.receiveShadow = true;
        if (o.material) {
          const mats = Array.isArray(o.material) ? o.material : [o.material];
          mats.forEach(m => {
            m.envMapIntensity = 1.15;
            if (m.map) m.map.anisotropy = aniso;
            if (m.normalMap) { m.normalMap.anisotropy = aniso; m.normalScale = new THREE.Vector2(1.1, 1.1); }
            if ('roughness' in m) m.roughness = Math.min(0.85, Math.max(0.35, m.roughness ?? 0.7));
          });
        }
      }
    });
    obj.scale.setScalar(0.62);
    obj.rotation.y = PI;
    obj.updateMatrixWorld(true);
    const bb = new THREE.Box3().setFromObject(obj);
    const c = bb.getCenter(new THREE.Vector3());
    obj.position.x -= c.x;
    obj.position.z -= c.z;
    obj.position.y -= bb.min.y;
    anchor.add(obj);
    anchor.userData.loaded = true;
    anchor.userData.size = bb.getSize(new THREE.Vector3());
    return obj;
  } catch (err) {
    console.warn('[showcase] delivery box GLB failed, fallback box', err);
    const fb = new THREE.Mesh(new THREE.BoxGeometry(0.44, 0.46, 0.44), new THREE.MeshStandardMaterial({ color: 0x16181b, roughness: 0.7 }));
    fb.position.y = 0.23; fb.castShadow = true; anchor.add(fb);
    return fb;
  }
}

// ---------------------------------------------------------------------------
// 远景电鸡 + 来车
// ---------------------------------------------------------------------------
function buildDistantScooter(glowTex) {
  const g = new THREE.Group();
  const bodyMat = new THREE.MeshStandardMaterial({ color: 0x20262d, roughness: 0.4, metalness: 0.5 });
  const dark = new THREE.MeshStandardMaterial({ color: 0x0c0e11, roughness: 0.8 });
  const body = new THREE.Mesh(new THREE.BoxGeometry(0.42, 0.5, 1.25), bodyMat); body.position.set(0, 0.62, 0); g.add(body);
  const rider = new THREE.Mesh(new THREE.CapsuleGeometry(0.16, 0.55, 4, 8), dark); rider.position.set(0, 1.22, 0.08); rider.rotation.x = 0.22; g.add(rider);
  const helmet = new THREE.Mesh(new THREE.SphereGeometry(0.15, 12, 10), new THREE.MeshStandardMaterial({ color: 0x9aa0a8, roughness: 0.35, metalness: 0.2 })); helmet.position.set(0, 1.58, 0.02); g.add(helmet);
  const box = new THREE.Mesh(new THREE.BoxGeometry(0.44, 0.44, 0.42), new THREE.MeshStandardMaterial({ color: 0x15171a, roughness: 0.7 })); box.position.set(0, 1.02, 0.58); g.add(box);
  const tail = new THREE.Mesh(new THREE.BoxGeometry(0.16, 0.05, 0.03), new THREE.MeshBasicMaterial({ color: new THREE.Color(3.2, 0.15, 0.08), toneMapped: false })); tail.position.set(0, 0.68, 0.64); g.add(tail);
  const glow = new THREE.Sprite(new THREE.SpriteMaterial({ map: glowTex, color: 0xff3020, transparent: true, opacity: 0.75, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
  glow.position.set(0, 0.68, 0.68); glow.scale.set(0.85, 0.85, 1); g.add(glow);
  return g;
}

function buildCar(aniso, glowTex) {
  const car = new THREE.Group();
  const paint = new THREE.MeshPhysicalMaterial({ color: 0x2c3a4a, metalness: 0.72, roughness: 0.24, clearcoat: 1.0, clearcoatRoughness: 0.06, envMapIntensity: 2.3 });
  const glass = new THREE.MeshPhysicalMaterial({ color: 0x070d14, metalness: 0.9, roughness: 0.05, clearcoat: 1.0, clearcoatRoughness: 0.03, envMapIntensity: 2.5 });
  const trim = new THREE.MeshStandardMaterial({ color: 0x0a0c0f, roughness: 0.55, metalness: 0.38 });
  const chrome = new THREE.MeshStandardMaterial({ color: 0xc2cad3, roughness: 0.14, metalness: 1.0, envMapIntensity: 2.0 });
  const rimMat = new THREE.MeshStandardMaterial({ color: 0x9aa3ad, roughness: 0.28, metalness: 0.92, envMapIntensity: 1.6 });
  const mats = { rubber: new THREE.MeshStandardMaterial({ color: 0x070809, roughness: 0.88 }), metal: rimMat, darkMetal: trim };
  const add = (m) => { m.castShadow = true; m.receiveShadow = true; car.add(m); return m; };
  const addMesh = (geo, mat, x, y, z, rx = 0, ry = 0, rz = 0) => {
    const m = new THREE.Mesh(geo, mat); m.position.set(x, y, z); m.rotation.set(rx, ry, rz); m.castShadow = true; m.receiveShadow = true; car.add(m); return m;
  };
  const beam = (a, b, w, d, mat) => {
    const va = new THREE.Vector3(...a), vb = new THREE.Vector3(...b);
    const dir = vb.clone().sub(va); const len = dir.length();
    const m = new THREE.Mesh(new THREE.BoxGeometry(w, d, len), mat);
    m.position.copy(va).add(vb).multiplyScalar(0.5);
    m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), dir.normalize());
    m.castShadow = true; car.add(m); return m;
  };
  const P = (z, y) => [-z, y];

  // 车身侧轮廓（带前后轮拱切口，圆润轿车三厢比例）
  const bs = new THREE.Shape();
  bs.moveTo(...P(2.16, 0.30));
  bs.lineTo(...P(2.21, 0.50));
  bs.lineTo(...P(2.17, 0.68));
  bs.lineTo(...P(2.06, 0.79));
  bs.lineTo(...P(1.52, 0.855));
  bs.lineTo(...P(0.96, 0.895));
  bs.lineTo(...P(-0.92, 0.905));
  bs.lineTo(...P(-1.76, 0.87));
  bs.lineTo(...P(-2.10, 0.81));
  bs.lineTo(...P(-2.19, 0.68));
  bs.lineTo(...P(-2.19, 0.48));
  bs.lineTo(...P(-2.10, 0.30));
  bs.lineTo(...P(-2.02, 0.27));
  bs.lineTo(...P(-1.80, 0.27));
  bs.lineTo(...P(-1.80, 0.34));
  bs.absarc(1.38, 0.34, 0.42, 0, PI, false); // 后轮拱（u=1.80 → 0.96）
  bs.lineTo(...P(-0.96, 0.34));
  bs.lineTo(...P(-0.96, 0.27));
  bs.lineTo(...P(0.96, 0.27));
  bs.lineTo(...P(0.96, 0.34));
  bs.absarc(-1.38, 0.34, 0.42, 0, PI, false); // 前轮拱（u=-0.96 → -1.80）
  bs.lineTo(...P(1.80, 0.34));
  bs.lineTo(...P(1.80, 0.27));
  bs.lineTo(...P(2.02, 0.27));
  bs.closePath();
  car.add(extrudeShapeZY(bs, 1.56, paint, 0.045, 10));

  // 座舱玻璃 + 车顶 + A/B/C 柱 + 腰线镀铬
  car.add(extrudeZY([[0.97, 0.885], [0.37, 1.355], [-0.80, 1.375], [-1.40, 0.885]], 1.34, glass, 0.035));
  addMesh(new RoundedBoxGeometry(1.27, 0.065, 1.13, 3, 0.035), paint, 0, 1.402, -0.21);
  for (const sx of [-1, 1]) {
    beam([sx * 0.705, 0.905, 0.90], [sx * 0.675, 1.345, 0.38], 0.05, 0.075, paint); // A 柱
    beam([sx * 0.705, 0.905, -1.34], [sx * 0.675, 1.352, -0.82], 0.06, 0.09, paint); // C 柱
    addMesh(new THREE.BoxGeometry(0.055, 0.48, 0.075), paint, sx * 0.705, 1.14, -0.22); // B 柱
    addMesh(new THREE.BoxGeometry(0.022, 0.028, 2.26), chrome, sx * 0.722, 0.905, -0.2); // 腰线镀铬
    addMesh(new THREE.BoxGeometry(0.048, 0.075, 1.05), trim, sx * 0.72, 0.90, -0.22); // 窗下黑饰条
    // 车门缝 + 门把手
    addMesh(new THREE.BoxGeometry(0.012, 0.46, 0.016), trim, sx * 0.836, 0.63, 0.28);
    addMesh(new THREE.BoxGeometry(0.012, 0.46, 0.016), trim, sx * 0.836, 0.63, -0.82);
    addMesh(new THREE.BoxGeometry(0.022, 0.032, 0.15), chrome, sx * 0.84, 0.84, 0.08);
    addMesh(new THREE.BoxGeometry(0.022, 0.032, 0.15), chrome, sx * 0.84, 0.84, -0.9);
    // 侧裙
    addMesh(new THREE.BoxGeometry(0.045, 0.085, 2.32), trim, sx * 0.825, 0.295, 0);
    // 后视镜
    addMesh(new RoundedBoxGeometry(0.17, 0.085, 0.11, 2, 0.028), paint, sx * 0.89, 0.985, 0.62);
    addMesh(new THREE.BoxGeometry(0.09, 0.032, 0.04), trim, sx * 0.80, 0.965, 0.66);
  }
  // 车顶鲨鱼鳍天线
  addMesh(new THREE.BoxGeometry(0.028, 0.065, 0.16), paint, 0, 1.465, -0.86);

  // 车轮（外凸于车身、带五辐轮毂）
  for (const sx of [-1, 1]) for (const sz of [-1, 1]) {
    const w = buildWheel(0.34, 0.10, 0.21, mats); w.position.set(sx * 0.82, 0.34, sz * 1.38); w.castShadow = true; car.add(w);
  }

  // 前脸：格栅 / 镀铬条 / 下进气 / 蓝牌
  addMesh(new RoundedBoxGeometry(0.58, 0.15, 0.06, 2, 0.025), trim, 0, 0.62, 2.185);
  for (const yy of [0.585, 0.62, 0.655]) addMesh(new THREE.BoxGeometry(0.52, 0.014, 0.022), chrome, 0, yy, 2.218);
  addMesh(new THREE.BoxGeometry(0.085, 0.048, 0.02), chrome, 0, 0.62, 2.226);
  addMesh(new RoundedBoxGeometry(1.16, 0.13, 0.06, 2, 0.03), trim, 0, 0.375, 2.155);
  addMesh(new THREE.BoxGeometry(1.2, 0.02, 0.035), chrome, 0, 0.445, 2.168);
  const plateMat = new THREE.MeshStandardMaterial({ map: makePlateTex('SZ·D6688', true), roughness: 0.55, metalness: 0.15 });
  addMesh(new THREE.PlaneGeometry(0.44, 0.14), plateMat, 0, 0.515, 2.232);

  const headMat = new THREE.MeshBasicMaterial({ color: new THREE.Color(3.4, 3.0, 2.3), toneMapped: false });
  const drlMat = new THREE.MeshBasicMaterial({ color: new THREE.Color(1.2, 1.35, 1.55), toneMapped: false });
  const tailMat = new THREE.MeshBasicMaterial({ color: new THREE.Color(2.6, 0.1, 0.05), toneMapped: false });
  const headMats = [];
  const headSprites = [];
  const tailSprites = [];
  for (const sx of [-1, 1]) {
    // 大灯总成：熏黑灯壳 + 双投影 + 透镜 + 日行灯带
    addMesh(new RoundedBoxGeometry(0.44, 0.17, 0.1, 2, 0.04), trim, sx * 0.545, 0.72, 2.10);
    addMesh(new RoundedBoxGeometry(0.32, 0.075, 0.035, 2, 0.018), headMat, sx * 0.545, 0.73, 2.163);
    for (const px of [-0.085, 0.085]) {
      const proj = new THREE.SphereGeometry(0.048, 12, 8); proj.scale(1, 0.85, 0.5);
      addMesh(proj, headMat, sx * 0.545 + px, 0.735, 2.18);
      addMesh(new THREE.TorusGeometry(0.05, 0.01, 6, 14), chrome, sx * 0.545 + px, 0.735, 2.185);
    }
    addMesh(new THREE.BoxGeometry(0.34, 0.02, 0.03), drlMat, sx * 0.545, 0.668, 2.172);
    const sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: glowTex, color: 0xfff0d2, transparent: true, opacity: 0.55, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
    sp.position.set(sx * 0.545, 0.73, 2.22); sp.scale.set(0.8, 0.8, 1); car.add(sp);
    headMats.push({ mat: headMat, base: 1.0, sprite: sp });
    headSprites.push(sp);
    // 尾灯总成
    addMesh(new THREE.BoxGeometry(0.46, 0.085, 0.05), tailMat, sx * 0.56, 0.79, -2.185);
    addMesh(new THREE.BoxGeometry(0.14, 0.028, 0.03), chrome, sx * 0.78, 0.79, -2.19);
    const tsp = new THREE.Sprite(new THREE.SpriteMaterial({ map: glowTex, color: 0xff2a18, transparent: true, opacity: 0.5, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
    tsp.position.set(sx * 0.56, 0.79, -2.24); tsp.scale.set(0.7, 0.7, 1); car.add(tsp);
    tailSprites.push(tsp);
  }
  // 车尾镀铬条 / 后保险杠 / 后牌照
  addMesh(new THREE.BoxGeometry(0.86, 0.02, 0.03), chrome, 0, 0.855, -2.19);
  addMesh(new RoundedBoxGeometry(1.18, 0.12, 0.06, 2, 0.03), trim, 0, 0.37, -2.155);
  addMesh(new THREE.PlaneGeometry(0.44, 0.14), plateMat, 0, 0.57, -2.212, 0, PI, 0);

  // 车头灯锥
  const cg = new THREE.CylinderGeometry(0.16, 1.75, 10, 24, 1, true);
  const cm = new THREE.ShaderMaterial({
    uniforms: { uColor: { value: new THREE.Color(0xfff0d2) }, uStrength: { value: 0.04 }, uTime: { value: 0 }, uSeed: { value: 42.0 } },
    vertexShader: CONE_VERT, fragmentShader: CONE_FRAG,
    transparent: true, depthWrite: false, side: THREE.DoubleSide, blending: THREE.AdditiveBlending, toneMapped: false, fog: false
  });
  const cone = new THREE.Mesh(cg, cm);
  cone.rotation.x = -PI / 2; // +Y（细口）→ -Z，粗口朝向 +Z 前方
  cone.position.set(0, 0.68, 2.2 + 5.0);
  cone.renderOrder = 11;
  car.add(cone);
  const spot = new THREE.SpotLight(0xfff0d8, 120, 32, 0.4, 0.6, 1.6);
  spot.position.set(0, 0.72, 2.25);
  const tgt = new THREE.Object3D(); tgt.position.set(0, 0.2, 16); car.add(tgt); spot.target = tgt;
  car.add(spot);
  car.userData = { coneMat: cm, spot, headMat, tailMat, headMats, headSprites, tailSprites };
  return car;
}

// ---------------------------------------------------------------------------
// 雨 / 涟漪 / 雾气
// ---------------------------------------------------------------------------
function buildRain(scene) {
  const N = 10000;
  const base = new THREE.PlaneGeometry(1, 1);
  const g = new THREE.InstancedBufferGeometry();
  g.index = base.index;
  g.setAttribute('position', base.attributes.position);
  g.setAttribute('uv', base.attributes.uv);
  const rnd = makeRng(5150);
  const off = new Float32Array(N * 3), spd = new Float32Array(N), size = new Float32Array(N * 2);
  for (let i = 0; i < N; i++) {
    off[i * 3] = (rnd() - 0.5) * 34;
    off[i * 3 + 1] = rnd() * 26;
    off[i * 3 + 2] = (rnd() - 0.5) * 46;
    spd[i] = 16 + rnd() * 12;
    size[i * 2] = 0.008 + rnd() * 0.009; // 雨丝更细（0.8–1.7cm）
    size[i * 2 + 1] = 0.16 + rnd() * 0.20; // 长度收到 16–36cm，去掉超光速白棍感（实例数与 draw call 不变）
  }
  g.setAttribute('aOffset', new THREE.InstancedBufferAttribute(off, 3));
  g.setAttribute('aSpeed', new THREE.InstancedBufferAttribute(spd, 1));
  g.setAttribute('aSize', new THREE.InstancedBufferAttribute(size, 2));
  g.instanceCount = N;
  const mat = new THREE.ShaderMaterial({
    uniforms: { uTime: { value: 0 }, uHeight: { value: 26 }, uWind: { value: 0.11 }, uColor: { value: new THREE.Color(0x8fa4bc) }, uOpacity: { value: 0.5 } },
    vertexShader: RAIN_VERT, fragmentShader: RAIN_FRAG, transparent: true, depthWrite: false,
    blending: THREE.AdditiveBlending, side: THREE.DoubleSide, toneMapped: false, fog: false
  });
  const mesh = new THREE.Mesh(g, mat);
  mesh.frustumCulled = false; mesh.renderOrder = 30;
  scene.add(mesh);
  return { mesh, mat };
}

function buildRipples(scene) {
  const N = 1000;
  const base = new THREE.PlaneGeometry(1, 1); base.rotateX(-PI / 2);
  const g = new THREE.InstancedBufferGeometry();
  g.index = base.index;
  g.setAttribute('position', base.attributes.position);
  g.setAttribute('uv', base.attributes.uv);
  const rnd = makeRng(8181);
  const off = new Float32Array(N * 3), ph = new Float32Array(N), sc = new Float32Array(N);
  for (let i = 0; i < N; i++) {
    off[i * 3] = STREET.roadL + 0.15 + rnd() * (STREET.roadR - STREET.roadL - 0.3);
    off[i * 3 + 1] = 0.035;
    off[i * 3 + 2] = STREET.zFar + 2 + rnd() * (STREET.length - 4);
    ph[i] = rnd(); sc[i] = 0.4 + rnd() * 0.8;
  }
  g.setAttribute('aOffset', new THREE.InstancedBufferAttribute(off, 3));
  g.setAttribute('aPhase', new THREE.InstancedBufferAttribute(ph, 1));
  g.setAttribute('aScale', new THREE.InstancedBufferAttribute(sc, 1));
  g.instanceCount = N;
  const mat = new THREE.ShaderMaterial({
    uniforms: { uTime: { value: 0 }, uCamPos: { value: new THREE.Vector3() }, uColor: { value: new THREE.Color(0xd7e4ff) }, uOpacity: { value: 0.5 } },
    vertexShader: RIPPLE_VERT, fragmentShader: RIPPLE_FRAG, transparent: true, depthWrite: false,
    blending: THREE.AdditiveBlending, toneMapped: false, fog: false
  });
  const mesh = new THREE.Mesh(g, mat);
  mesh.frustumCulled = false; mesh.renderOrder = 4;
  scene.add(mesh);
  return { mesh, mat };
}

function buildMist(scene, glowTex) {
  const sprites = [];
  const defs = STREET.length > 300
    ? Array.from({ length: Math.ceil(STREET.length / 120) }, (_, i) => [0, 2.4 + (i % 3) * 0.3, STREET.zNear - 40 - i * 120, 32, 7.5, 0.045])
    : [[0, 2.4, -32, 30, 7, 0.055], [0, 2.8, -70, 34, 8, 0.05], [0, 2.4, -112, 30, 7, 0.045], [0, 3.0, -148, 32, 8, 0.04]];
  for (const [x, y, z, sx, sy, op] of defs) {
    const sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: glowTex, color: 0x9ab0cf, transparent: true, opacity: op, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
    sp.position.set(x, y, z); sp.scale.set(sx, sy, 1);
    sp.userData.baseOpacity = op;
    scene.add(sp); sprites.push(sp);
  }
  return sprites;
}

// ---------------------------------------------------------------------------
// 主构建入口
// ---------------------------------------------------------------------------
export async function buildWorld(scene, renderer, { aniso = 4, street = 'showcase' } = {}) {
  if (street === 's3') {
    // S3 长街：约 852 m 详细街道（路线 800 m + 两端余量）；showcase 默认保持 228 m 不变
    // 长局 5.6 km 每趟 937 m，S5 后 137 m 延伸段（-758..-895）由 buildRoad/buildBuildings 里的轻量尾段补到 -910，
    // 不整体拉长详细街区（整段拉长会多出约 1.2M 三角面 / 1000 draw call，性能预算超限）
    Object.assign(STREET, { zNear: 58, zFar: -794, length: 852, centerZ: -368 });
  }
  const pbr = await loadPBR(renderer);
  const glowTex = makeGlowTex();
  const streakTex = makeStreakTex();

  const sky = buildSky(scene);
  const skyline = buildSkyline(scene);
  const farTowers = buildFarTowers(scene);
  const road = buildRoad(scene, pbr);
  const buildings = buildBuildings(scene, pbr, aniso);
  const lamps = buildLamps(scene, glowTex);
  const dressing = buildStreetDressing(scene);
  const cables = buildCables(scene);
  // 端头横楼与 +Z 延伸段的暖色洗墙灯（随路灯预设一起开关）
  const endLights = [];
  const endWashZ = STREET.length > 300 ? STREET.zFar + 8 : 36.5;
  for (const x of [-12.5, 12.5]) {
    const pl = new THREE.PointLight(0xffc687, 24, 46, 1.55);
    pl.position.set(x, 8.8, endWashZ);
    scene.add(pl); endLights.push(pl);
  }
  const rain = buildRain(scene);
  const ripples = buildRipples(scene);
  const mists = buildMist(scene, glowTex);

  // 主灯光
  const hemi = new THREE.HemisphereLight(0x8fa6c8, 0x1a1d22, 0.4);
  scene.add(hemi);
  const sun = new THREE.DirectionalLight(0xffffff, 0.1);
  sun.castShadow = true;
  sun.shadow.mapSize.set(2048, 2048);
  sun.shadow.camera.near = 2; sun.shadow.camera.far = 140;
  sun.shadow.camera.left = -32; sun.shadow.camera.right = 32; sun.shadow.camera.top = 36; sun.shadow.camera.bottom = -30;
  sun.shadow.bias = -0.0006; sun.shadow.normalBias = 0.03;
  const sunTarget = new THREE.Object3D(); sunTarget.position.set(0, 0, -34); scene.add(sunTarget);
  sun.target = sunTarget;
  scene.add(sun);
  scene.fog = new THREE.FogExp2(0x0b1420, 0.008);

  // 主角电鸡
  const hero = buildScooter(aniso);
  hero.position.set(-7.15, 0.0, -5.2);
  hero.rotation.y = 0.025;
  scene.add(hero);
  attachCommuterBag(hero.userData.boxAnchor); // 主角是下班白领：车尾挂小巧深色通勤包，不背外卖方餐箱（SF3D 外卖箱仍保留给停放外卖车/外卖员）

  // 大灯光晕
  const headHalo = new THREE.Sprite(new THREE.SpriteMaterial({ map: glowTex, color: 0xffe4b8, transparent: true, opacity: 0.55, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
  headHalo.position.set(0, 0.82, -0.64); headHalo.scale.set(0.5, 0.5, 1); hero.add(headHalo);
  const tailHalo = new THREE.Sprite(new THREE.SpriteMaterial({ map: glowTex, color: 0xff2a18, transparent: true, opacity: 0.55, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }));
  tailHalo.position.set(0, 0.6, 0.9); tailHalo.scale.set(0.55, 0.55, 1); hero.add(tailHalo);

  const heroSpot = new THREE.SpotLight(0xfff0d6, 120, 26, 0.44, 0.6, 1.6);
  heroSpot.position.set(0, 0.84, -0.62);
  const heroTarget = new THREE.Object3D(); heroTarget.position.set(0, 0.18, -8); hero.add(heroTarget); heroSpot.target = heroTarget;
  hero.add(heroSpot);

  // 轻量跟机补光：仅近景有效（距离 9m），让主角与近处立面在夜里不至于糊成剪影
  const camFill = new THREE.PointLight(0xa9c2f0, 2.0, 9, 2.0);
  scene.add(camFill);
  // 主角轮廓光：从后上方打亮头盔/肩线/外卖箱边缘
  const heroRim = new THREE.PointLight(0xbcd6ff, 0, 4.6, 2.0);
  heroRim.position.set(0.38, 1.88, 1.05); hero.add(heroRim);
  // 主角前侧补光：贴近车头左前上方，专门打亮骑手胸前/头盔面罩
  const heroFill = new THREE.PointLight(0xd6e4ff, 0, 3.6, 2.0);
  heroFill.position.set(-0.62, 1.92, -0.92); hero.add(heroFill);

  // 远景电鸡
  const distant = buildDistantScooter(glowTex);
  distant.position.set(-7.2, 0.0, -44); scene.add(distant);

  // 来车
  const car = buildCar(aniso, glowTex);
  car.position.set(-4.05, 0.0, -42);
  scene.add(car);

  // 环境贴图原图（由 main PMREM）
  const envTextures = {
    'night-rain': makeEnvTexture('night-rain'),
    'dusk-wet': makeEnvTexture('dusk-wet'),
    'day-clear': makeEnvTexture('day-clear')
  };

  const world = {
    pbr, sky, skyline, farTowers, road, buildings, lamps, dressing, cables, rain, ripples, mists, hemi, sun, hero, heroSpot, car, distant, envTextures,
    glowTextures: { glowTex, streakTex },
    aoHidden: [sky.mesh, rain.mesh, ripples.mesh, cables].filter(Boolean),
    currentPreset: null,
    time: 0,
    stats: {
      buildings: buildings.buildings.length,
      signs: buildings.signCount
    }
  };

  // 收集所有自发光灯箱 / 光晕材质，供预设切换
  world.glowSprites = [];
  lamps.halos.forEach(h => world.glowSprites.push({ mat: h.sprite.material, sprite: h.sprite, base: h.base, kind: 'lamp' }));
  world.glowSprites.push({ mat: headHalo.material, sprite: headHalo, base: 0.45, kind: 'hero' });
  world.glowSprites.push({ mat: tailHalo.material, sprite: tailHalo, base: 0.45, kind: 'tail' });

  // 静态位置写进路面灯光 uniform（showcase 6 盏灯直接按序写入；长街由 world.update 每帧取最近 6 盏）
  if (lamps.lampMats.length <= 6) lamps.lampMats.forEach((l, i) => road.U.uLampPos.value[i].copy(l.lampPos));

  // 平面反射降频：非暂停态隔帧刷新（截图/暂停态始终全量刷新，保证取证画面为当前帧）
  // 注意：GTAOPass 的 G-buffer 覆盖渲染会设置 scene.overrideMaterial，此时绝不能刷新反射，
  // 否则反射 RT 会被法线颜色（彩虹色）覆盖，路面下一帧采样到它就会出现大面积彩色水渍。
  let reflTick = 0;
  let reflEnabled = true;
  world.setReflections = (on) => { reflEnabled = !!on; };
  const origReflOBR = road.reflector.onBeforeRender;
  road.reflector.onBeforeRender = function (r, s, c) {
    if (!reflEnabled || s.overrideMaterial) return;
    if (world._pausedRefl || (reflTick++ % (STREET.length > 300 ? 3 : 2)) === 0) origReflOBR.call(this, r, s, c);
  };

  world.applyPreset = (preset) => {
    world.currentPreset = preset;
    // 基础
    const fogC = new THREE.Color(preset.fog.color);
    scene.fog.color.copy(fogC); scene.fog.density = preset.fog.density;
    renderer.toneMappingExposure = preset.exposure;
    // 天空
    const su = sky.uniforms;
    su.uTop.value.set(preset.sky.top); su.uHorizon.value.set(preset.sky.horizon); su.uGround.value.set(preset.sky.ground);
    su.uCloudColor.value.set(preset.sky.cloudColor); su.uCloud.value = preset.sky.cloud;
    su.uCityColor.value.set(preset.sky.cityColor); su.uCityGlow.value = preset.sky.cityGlow;
    const sd = new THREE.Vector3(...preset.sun.dir).normalize();
    su.uSunDir.value.copy(sd); su.uSunColor.value.set(preset.sky.sunColor);
    // 太阳 / 月亮 / 阴影
    sun.color.set(preset.sun.color); sun.intensity = preset.sun.intensity;
    sun.position.copy(sd).multiplyScalar(70).add(new THREE.Vector3(0, 0, -20));
    sun.castShadow = !!preset.sun.shadow;
    hemi.color.set(preset.hemi.sky); hemi.groundColor.set(preset.hemi.ground); hemi.intensity = preset.hemi.intensity;
    skyline.mat.color.setScalar(preset.skylineTint);
    // 窗 / 店内 / 招牌
    buildings.windowMat.emissiveIntensity = preset.windowGlow * 0.44; // 抑制窗户整格过曝成纯白灯箱，保留室内层次
    buildings.windowMat.color.setScalar(preset.windowBase);
    for (const k of SHOP_KINDS) {
      const m = buildings.shopMats[k];
      const s = preset.shopGlow * (k === 'shutter' ? 0.24 : 1.0) * 0.76;
      m.color.setScalar(s);
    }
    for (const m of buildings.signMats) {
      m.uniforms.uIntensity.value = m.userData.baseIntensity * preset.neon * 0.78; // 收住霓虹字笔画，不再被 bloom 糊成白条
      m.uniforms.uFogColor.value.set(preset.fog.color);
      m.uniforms.uFogDensity.value = preset.fog.density;
    }
    // 路灯
    const lampCol = new THREE.Color(preset.lamp.color);
    lamps.panelMat.color.copy(lampCol).multiplyScalar(preset.lamp.panel * 5.0);
    lamps.lights.forEach(pl => { pl.color.copy(lampCol); pl.intensity = preset.lamp.light; });
    endLights.forEach(pl => { pl.color.copy(lampCol); pl.intensity = preset.lamp.light * 0.45; });
    lamps.coneMats.forEach(cm => { cm.uniforms.uColor.value.copy(lampCol); cm.uniforms.uStrength.value = cm.userData.baseStrength * preset.lamp.cone; });
    // 光晕
    for (const gs of world.glowSprites) {
      const k = gs.kind === 'lamp' ? preset.lamp.glow : gs.kind === 'hero' ? preset.hero.glow : preset.tailGlow;
      gs.mat.opacity = gs.base * k;
      gs.sprite.visible = k > 0.01;
    }
    // 主角 / 车灯
    heroSpot.intensity = preset.hero.spot;
    heroSpot.color.set(preset.hero.color);
    // 2026-12-21：默认按预设开关（经典线白天隐藏以省一盏聚光的着色开销）；长局由 main.js 设 alwaysVisible=true，
    // 让晴/雨章切换时 NUM_SPOT_LIGHTS 恒定，避免全场景着色器重编译（首切街区卡顿）。
    heroSpot.visible = !!heroSpot.userData.alwaysVisible || preset.hero.spot > 0.1;
    hero.userData.mats.head.color.setRGB(preset.hero.lampR, preset.hero.lampG, preset.hero.lampB);
    hero.userData.mats.tail.color.setRGB(3.2 * preset.tailGlow, 0.16 * preset.tailGlow, 0.08 * preset.tailGlow);
    if (preset.camFill) { camFill.intensity = preset.camFill.intensity; camFill.color.set(preset.camFill.color || '#a9c2f0'); camFill.distance = preset.camFill.distance || 9; }
    else camFill.intensity = 0;
    heroRim.intensity = preset.heroRim || 0;
    heroFill.intensity = preset.heroFill || 0;
    car.userData.spot.intensity = preset.car.spot;
    car.userData.coneMat.uniforms.uColor.value.set(preset.car.color);
    car.userData.coneMat.uniforms.uStrength.value = 0.04 * preset.car.cone;
    car.userData.headMat.color.setRGB(preset.car.lampR, preset.car.lampG, preset.car.lampB);
    car.userData.headSprites.forEach(sp => { sp.material.opacity = 0.55 * preset.car.glow; sp.visible = preset.car.glow > 0.01; });
    car.userData.tailSprites.forEach(sp => { sp.material.opacity = 0.5 * preset.tailGlow; sp.visible = preset.tailGlow > 0.01; });
    // 主角大灯材质亮度
    hero.userData.mats.head.color.setRGB(preset.hero.lampR, preset.hero.lampG, preset.hero.lampB);
    // 雨 / 雾 / 水面
    rain.mat.uniforms.uOpacity.value = preset.rain * 0.25; // 收敛雨丝亮度，不靠加色高光抢视线
    rain.mesh.visible = preset.rain > 0.01;
    rain.mat.uniforms.uWind.value = preset.wind ?? 0.11;
    ripples.mat.uniforms.uOpacity.value = preset.rain * 0.34;
    ripples.mesh.visible = preset.rain > 0.01;
    mists.forEach(sp => { sp.material.opacity = sp.userData.baseOpacity * preset.mist; sp.visible = preset.mist > 0.01; });
    // 路面（Vector3 uniform 不能直接 .set(hex)，必须经 Color 转线性）
    const U = road.U;
    const _tc = new THREE.Color();
    const setV3 = (v, hex, mult = 1) => { _tc.set(hex); v.set(_tc.r * mult, _tc.g * mult, _tc.b * mult); };
    U.uWetness.value = preset.wetness; U.uRain.value = preset.rain; U.uReflectStrength.value = preset.reflectStrength;
    setV3(U.uFogColor.value, preset.fog.color); U.uFogDensity.value = preset.fog.density;
    setV3(U.uAmbient.value, preset.roadAmbient.color, preset.roadAmbient.scale);
    setV3(U.uAsphaltTint.value, preset.asphaltTint);
    U.uSunDir.value.copy(sd); setV3(U.uSunColor.value, preset.sun.roadColor, preset.sun.road);
    if (preset.sunShadow) U.uSunShadow.value.set(preset.sunShadow.edge, preset.sunShadow.soft, preset.sunShadow.strength, 1);
    else U.uSunShadow.value.set(0, 1, 0, 0);
    for (let i = 0; i < 6; i++) setV3(U.uLampColor.value[i], preset.lamp.color, preset.lamp.road);
    setV3(U.uLampColor.value[6], preset.hero.spotColor, preset.hero.road);
    setV3(U.uLampColor.value[7], preset.car.spotColor, preset.car.road);
    world.tailGlow = preset.tailGlow;
  };

  world.update = (dt, time, camera, viewState) => {
    world.time = time;
    world._pausedRefl = !viewState || !!viewState.paused;
    camFill.position.set(camera.position.x + 0.25, camera.position.y + 0.55, camera.position.z);
    sky.mesh.position.set(camera.position.x, 0, camera.position.z);
    sky.uniforms.uTime.value = time;
    road.U.uTime.value = time;
    rain.mat.uniforms.uTime.value = time;
    rain.mesh.position.set(camera.position.x, 0, camera.position.z);
    ripples.mat.uniforms.uTime.value = time;
    ripples.mat.uniforms.uCamPos.value.copy(camera.position);
    for (const m of buildings.signMats) {
      if (m.userData.kind !== 'sign') continue;
      m.uniforms.uTime.value = time;
    }
    lamps.coneMats.forEach(cm => { cm.uniforms.uTime.value = time; });
    // 车轮慢转 + 车身微振（演示用；playMode 由游戏逻辑自己控制车轮与车身）
    if (!viewState || !viewState.playMode) {
      const spin = time * 1.6;
      hero.userData.wheels[0].rotation.x = spin;
      hero.userData.wheels[1].rotation.x = spin;
    }
    // 来车循环：showcase 固定 206 m 循环；长街跟随相机所在位置前方循环
    let zc;
    if (STREET.length > 300) {
      const span = 170, speed = 8.2;
      zc = camera.position.z + 55 - (((time * speed) % span + span) % span);
    } else {
      const range = 206, speed = 8.2, start = -42, base = -175;
      zc = base + (((start - base) + time * speed) % range + range) % range;
    }
    car.position.set(-4.05, 0, zc);
    car.rotation.x = 0.004 * Math.sin(time * 7.0);
    // 更新路面灯光 uniform 的世界位置（车灯 / 主角灯 / 长街最近 6 盏路灯）
    const U = road.U;
    if (lamps.lampMats.length > 6) {
      const near = lamps.lampMats.map(l => l).sort((a, b) => Math.abs(a.z - camera.position.z) - Math.abs(b.z - camera.position.z));
      for (let i = 0; i < 6; i++) U.uLampPos.value[i].copy(near[i].lampPos);
      for (let i = 0; i < lamps.lights.length; i++) {
        const l = near[i % near.length];
        lamps.lights[i].position.set(l.topX, 6.15, l.z);
      }
    }
    hero.updateMatrixWorld(true);
    const p6 = U.uLampPos.value[6];
    p6.set(0, 0.84, -0.62); hero.localToWorld(p6);
    U.uLampPos.value[7].set(-4.05, 0.76, zc + 2.6);
    // 雾团轻微漂移并面向相机
    mists.forEach((sp, i) => {
      sp.position.x = Math.sin(time * 0.07 + i * 1.7) * 2.2;
      sp.material.rotation = 0;
    });
    car.userData.coneMat.uniforms.uTime.value = time;
    // 来车经过时主角车灯位置更新在 localToWorld 后需要更新矩阵；已由场景 updateMatrixWorld 处理
  };

  return world;
}