// 高模骑手 + 骨骼动画行人与 AI 车流
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { MeshoptDecoder } from 'three/addons/libs/meshopt_decoder.module.js';
import * as SkeletonUtils from 'three/addons/utils/SkeletonUtils.js';
import { sampleRoute } from './city_map.js';
import { RoundedBoxGeometry } from '../../showcase/vendor/jsm/geometries/RoundedBoxGeometry.js';

export const RIDER_URL = './assets/antony-lod-man-character-5d85c1.glb';
export const PEOPLE = [
  'OfficeLady', 'ItEngineer', 'SecurityGuard', 'DeliveryRider', 'OfficeWorker',
  'Student', 'GrandmaShopper', 'FoodCourier', 'AirTraveller'
];

function findBone(root, key) {
  let found = null;
  root.traverse(o => { if (!found && o.isBone && o.name.includes(key)) found = o; });
  return found;
}

/** 加载写实高模骑手（Antony, CC BY 4.0, meshopt GLB），返回带骨骼姿态函数的对象
 *  opts（2026-12-20 模型精度）：经典线复用时的姿态参数覆盖，城市线不传 = 原默认值不变
 *   - holderOffset {x,y,z}：骑手容器在车体局部坐标的偏移
 *   - rootShift {y,z}：根骨相对容器偏移（坐垫高低的贴合）
 *   - height：归一化身高（默认 1.78）
 *   - ikTargets：{ lArm:[x,y,z], rArm, lUpLeg, rUpLeg } 车体局部坐标（车把/踏板位置）
 *   - offsets：躯干前倾角覆盖
 */
export async function loadRider(url = RIDER_URL, opts = {}) {
  const loader = new GLTFLoader().setMeshoptDecoder(MeshoptDecoder);
  const gltf = await loader.loadAsync(url);
  const root = gltf.scene;
  root.updateMatrixWorld(true);
  const box = new THREE.Box3().setFromObject(root);
  const height = Math.max(0.1, box.max.y - box.min.y);
  const scale = (opts.height || 1.78) / height;
  const holder = new THREE.Group(); holder.name = 'rider-antony';
  root.scale.setScalar(scale);
  root.position.set(-(box.min.x + box.max.x) * 0.5 * scale, -box.min.y * scale, -(box.min.z + box.max.z) * 0.5 * scale);
  holder.add(root);
  let tri = 0, skinned = 0;
  root.traverse(o => {
    if (o.isMesh) {
      o.castShadow = true; o.receiveShadow = true;
      o.frustumCulled = false;
      if (o.material && o.material.map) o.material.map.anisotropy = 4;
      if (o.isSkinnedMesh) skinned++;
      const idx = o.geometry && o.geometry.index;
      tri += idx ? idx.count / 3 : (o.geometry?.attributes?.position?.count || 0) / 3;
    }
  });
  const keys = {
    hips: 'mixamorig_Hips', spine: 'mixamorig_Spine_0', spine1: 'mixamorig_Spine1', spine2: 'mixamorig_Spine2',
    neck: 'mixamorig_Neck', head: 'mixamorig_Head_0',
    lShoulder: 'mixamorig_LeftShoulder', lArm: 'mixamorig_LeftArm', lForeArm: 'mixamorig_LeftForeArm', lHand: 'mixamorig_LeftHand',
    rShoulder: 'mixamorig_RightShoulder', rArm: 'mixamorig_RightArm', rForeArm: 'mixamorig_RightForeArm', rHand: 'mixamorig_RightHand',
    lUpLeg: 'mixamorig_LeftUpLeg', lLeg: 'mixamorig_LeftLeg', lFoot: 'mixamorig_LeftFoot',
    rUpLeg: 'mixamorig_RightUpLeg', rLeg: 'mixamorig_RightLeg', rFoot: 'mixamorig_RightFoot'
  };
  const bones = {};
  const base = {};
  for (const [k, key] of Object.entries(keys)) {
    const b = findBone(root, key);
    bones[k] = b;
    if (b) base[k] = b.quaternion.clone();
  }
  const _q = new THREE.Quaternion(), _e = new THREE.Euler();
  function addRot(k, x, y, z) {
    const b = bones[k]; if (!b) return;
    _e.set(x, y, z, 'XYZ');
    _q.setFromEuler(_e);
    b.quaternion.copy(base[k]).multiply(_q);
  }
  // 坐骑姿态：骨骼用解析式双骨 IK 指向车把与脚踏（模型坐标系：身高 1.78m，面向 +Z，脚底 y=0）
  // holder 偏移见 HOLDER_OFFSET：模型坐标 = (-holder.x, holder.y - oy, -holder.z + oz)
  const holderOffset = { x: 0, y: 0.03, z: 0.17, ...(opts.holderOffset || {}) };
  const toModel = (x, y, z) => new THREE.Vector3(-x, y - holderOffset.y, -z + holderOffset.z);
  const ikT = opts.ikTargets || {};
  const ikTarget = (key, dx, dy, dz) => { const p = ikT[key] || [dx, dy, dz]; return toModel(p[0], p[1], p[2]); };
  const IK = {
    lArm: { upper: 'lArm', lower: 'lForeArm', end: 'lHand', target: ikTarget('lArm', -0.30, 1.07, -0.39), pole: [0.9, -0.5, -0.55] },
    rArm: { upper: 'rArm', lower: 'rForeArm', end: 'rHand', target: ikTarget('rArm', 0.30, 1.07, -0.39), pole: [-0.9, -0.5, -0.55] },
    lUpLeg: { upper: 'lUpLeg', lower: 'lLeg', end: 'lFoot', target: ikTarget('lUpLeg', -0.21, 0.47, 0.0), pole: [0.55, 0.3, 1.0] },
    rUpLeg: { upper: 'rUpLeg', lower: 'rLeg', end: 'rFoot', target: ikTarget('rUpLeg', 0.21, 0.47, 0.0), pole: [-0.55, 0.3, 1.0] }
  };
  // 躯干微调（x 正为前倾）
  const offsets = {
    hips: [0.10, 0, 0], spine: [0.10, 0, 0], spine1: [0.10, 0, 0], spine2: [0.08, 0, 0], neck: [-0.10, 0, 0], head: [-0.12, 0, 0],
    lShoulder: [0, 0, 0], rShoulder: [0, 0, 0], ...(opts.offsets || {})
  };
  const rootBasePos = root.position.clone();
  const rootShift = { y: -0.07, z: -0.10, ...(opts.rootShift || {}) };
  const order = Object.keys(offsets);
  const _p = new THREE.Vector3(), _c = new THREE.Vector3(), _s = new THREE.Vector3(), _ed = new THREE.Vector3(), _ee = new THREE.Vector3(), _perp = new THREE.Vector3();
  const _q1 = new THREE.Quaternion(), _q2 = new THREE.Quaternion(), _q3 = new THREE.Quaternion(), _q4 = new THREE.Quaternion();
  const modelPos = (bone) => { bone.getWorldPosition(_p); return holder.worldToLocal(_p.clone()); };
  const _tgt = new THREE.Vector3();
  const modelQuat = (bone) => { holder.getWorldQuaternion(_q1); bone.getWorldQuaternion(_q2); return _q1.invert().multiply(_q2).clone(); };
  function aimBone(bone, childBone, target, rootInvQ) {
    const S = modelPos(bone), C = modelPos(childBone);
    const d = C.sub(S).normalize(), D = target.clone().sub(S).normalize();
    if (d.lengthSq() < 1e-6 || D.lengthSq() < 1e-6) return;
    const rot = new THREE.Quaternion().setFromUnitVectors(d, D);
    const wq = modelQuat(bone);
    const pq = modelQuat(bone.parent);
    bone.quaternion.copy(pq.invert().multiply(rot.multiply(wq)));
    root.updateMatrixWorld(true);
  }
  function solveIK(chain, override) {
    const upper = bones[chain.upper], lower = bones[chain.lower], end = bones[chain.end];
    if (!upper || !lower || !end) return;
    root.updateMatrixWorld(true);
    const S = modelPos(upper), E0 = modelPos(lower), W0 = modelPos(end);
    const L1 = S.distanceTo(E0), L2 = E0.distanceTo(W0);
    const T = override || chain.target;
    const dir = T.clone().sub(S); let d = dir.length();
    const dMax = L1 + L2 - 0.004, dMin = Math.abs(L1 - L2) + 0.004;
    d = Math.max(dMin, Math.min(dMax, d)); dir.normalize();
    const a = (L1 * L1 - L2 * L2 + d * d) / (2 * d);
    const h = Math.sqrt(Math.max(0, L1 * L1 - a * a));
    _perp.set(chain.pole[0], chain.pole[1], chain.pole[2]);
    _perp.addScaledVector(dir, -_perp.dot(dir));
    if (_perp.lengthSq() < 1e-6) _perp.set(0, -1, 0).addScaledVector(dir, dir.y);
    _perp.normalize();
    const E = S.clone().addScaledVector(dir, a).addScaledVector(_perp, h);
    aimBone(upper, lower, E);
    root.updateMatrixWorld(true);
    const Enow = modelPos(lower);
    const Tt = S.clone().addScaledVector(dir, d);
    aimBone(lower, end, Tt);
    root.updateMatrixWorld(true);
    void Enow;
  }
  function pose(t = 0, speedNorm = 0, lean = 0, steer = 0) {
    const bob = Math.sin(t * 5.2) * 0.012 + Math.sin(t * 9.1) * 0.006 * speedNorm;
    root.position.set(rootBasePos.x, rootBasePos.y + rootShift.y + bob * 0.5, rootBasePos.z + rootShift.z);
    for (const k of order) {
      const o = offsets[k];
      let x = o[0], y = o[1], z = o[2];
      if (k === 'spine1') { x += bob * 0.6; z += steer * 0.16; }
      if (k === 'head') { y += Math.sin(t * 0.7) * 0.13 + steer * 0.32; x += Math.sin(t * 1.1) * 0.03; }
      if (k === 'spine2') { z -= lean * 0.2; y += steer * 0.1; }
      if (k === 'hips') { y += steer * 0.05; }
      addRot(k, x, y, z);
    }
    // 手臂 / 腿：IK 前先回到基准四元数
    for (const k of ['lArm', 'lForeArm', 'lHand', 'rArm', 'rForeArm', 'rHand', 'lUpLeg', 'lLeg', 'lFoot', 'rUpLeg', 'rLeg', 'rFoot']) {
      if (bones[k]) bones[k].quaternion.copy(base[k]);
    }
    holder.updateWorldMatrix(true, true);
    // 车把随转向轻微摆动
    const sway = steer * 0.05;
    for (const key of ['lUpLeg', 'rUpLeg']) solveIK(IK[key]);
    for (const key of ['lArm', 'rArm']) { const ch = IK[key]; _tgt.set(ch.target.x, ch.target.y, ch.target.z + sway); solveIK(ch, _tgt); }
    // 头看向弯道
    if (bones.head) {
      // 保持躯干链更新后的最终世界矩阵
      root.updateMatrixWorld(true);
    }
  }
  pose(0, 0, 0, 0);
  return {
    holder, root, bones, pose, offsets, holderOffset,
    stats: { tris: Math.round(tri), skinned, bones: Object.values(bones).filter(Boolean).length, clips: gltf.animations.length },
    setScale(s) { holder.scale.setScalar(s); },
    debugJoints() {
      root.updateMatrixWorld(true);
      const out = {};
      for (const k of ['hips', 'spine2', 'head', 'lArm', 'lForeArm', 'lHand', 'rArm', 'rForeArm', 'rHand', 'lUpLeg', 'lLeg', 'lFoot', 'rUpLeg', 'rLeg', 'rFoot']) {
        if (bones[k]) { const p = modelPos(bones[k]); out[k] = [+p.x.toFixed(3), +p.y.toFixed(3), +p.z.toFixed(3)]; }
      }
      return out;
    }
  };
}

/** 加载 Gobkit CC0 行人 GLB 集合（每个角色 7–12 个命名片段），失败时跳过 */
export async function loadPeople(urls = PEOPLE, { onProgress } = {}) {
  const loader = new GLTFLoader();
  const out = [];
  const base = './assets/people/';
  const results = await Promise.allSettled(urls.map(async (name) => {
    const gltf = await loader.loadAsync(base + name + '.glb');
    gltf.scene.updateMatrixWorld(true);
    const box = new THREE.Box3().setFromObject(gltf.scene);
    const h = Math.max(0.5, box.max.y - box.min.y);
    const scale = 1.68 / h;
    const clips = {};
    for (const c of gltf.animations) clips[c.name.toLowerCase()] = c;
    let tri = 0, skinned = 0;
    gltf.scene.traverse(o => {
      if (o.isMesh) {
        o.castShadow = false; o.receiveShadow = false; o.frustumCulled = false;
        if (o.isSkinnedMesh) skinned++;
        const idx = o.geometry && o.geometry.index;
        tri += idx ? idx.count / 3 : (o.geometry?.attributes?.position?.count || 0) / 3;
      }
    });
    return { name, scene: gltf.scene, scale, offsetY: -box.min.y * scale, clips, clipNames: Object.keys(clips), tris: Math.round(tri), skinned };
  }));
  for (const r of results) {
    if (r.status === 'fulfilled') out.push(r.value);
    else console.warn('[city] person load failed', r.reason && r.reason.message);
    if (onProgress) onProgress(out.length, urls.length);
  }
  return out;
}

/** 沿路线两侧步行的成人比例低多边形行人（R7：保留 9 个 CC0 GLB 的加载/统计接口，但视觉改为程序化成人头身比，避免 Q 版大头娃娃割裂街景） */
export function createCityPedestrians(scene, city, models, { count = 10, seed = 1, collides = null } = {}) {
  const group = new THREE.Group(); group.name = 'city-people'; scene.add(group);
  const items = [];
  if (!models.length) {
    return { group, items, update() {}, info: () => ({ models: 0, active: 0 }) };
  }
  let s0 = seed >>> 0;
  const rnd = () => { s0 = (s0 * 1664525 + 1013904223) >>> 0; return s0 / 4294967296; };
  function spotAt(s, prefSide, prefLane) {
    const p = sampleRoute(city, s);
    const lanes = [prefLane, 9.3, 9.9, 10.5, 11.2, 8.86];
    const sides = [prefSide, -prefSide];
    let fallback = null;
    for (const side of sides) for (const lane of lanes) {
      const lat = side * lane;
      const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
      if (!fallback) fallback = { x, z, side, lane, ok: false };
      if (!collides || !collides(x, z)) return { x, z, side, lane, ok: true };
    }
    return fallback;
  }
  function place(it, heroS, first = false) {
    const dir = it.dir;
    // R8（P2）：不再把 4 个人挤在人行道上“立正排排站”——首次落位摊开到 ±(9..70)m，且同侧最小间距 4.5m
    let cand = it.s, side = it.side, lane = it.browse ? 11.4 : (9.2 + rnd() * 1.9);
    for (let tr = 0; tr < 10; tr++) {
      const off = first ? (rnd() < 0.5 ? -1 : 1) * (9 + rnd() * 61) : dir * (12 + rnd() * 55);
      cand = Math.max(2, Math.min(city.total - 2, heroS + off));
      let clash = false;
      for (const o of items) if (o !== it && o.side === side && Math.abs(o.s - cand) < 4.5) { clash = true; break; }
      if (!clash) break;
    }
    it.s = cand;
    it.lane = lane;
    it.speed = it.browse ? 0 : (1.0 + rnd() * 0.5);
    const sp = spotAt(it.s, side, it.lane);
    it.side = sp.side; it.lane = sp.lane;
  }
  const CLOTHES = [0x35414d, 0x5a4c42, 0x485246, 0x6f4540, 0x7b7d82, 0x3d5560, 0x8c7c63, 0x2d3039];
  const PANTS = [0x23262d, 0x2b2e36, 0x363840, 0x44403a];
  const SKIN = [0xdba982, 0xc99672, 0xe2b892, 0xbd8b66];
  const HAIR = [0x1b1816, 0x2a201a, 0x392b21, 0x141414, 0x4a3a2c];
  // 2026-12-20 生态补强（v2）：行人从「全是步行者 + 5 个橱窗浏览」扩为 5 种街坊——
  //  walker 通勤步行 / phone 边走路边看手机（举手机、低头、步速慢）/ jog 慢跑（大步幅大摆臂）/
  //  elder 慢走微驼 / browser 橱窗浏览（在「看橱窗」与「刷手机」之间切换）；雨天一半以上撑伞。
  const KINDS = ['walker', 'walker', 'browser', 'phone', 'walker', 'elder', 'walker', 'phone', 'walker', 'walker', 'jog', 'browser'];
  for (let i = 0; i < count; i++) {
    const m = models[i % models.length];
    const holder = new THREE.Group();
    group.add(holder);
    const side = i % 2 ? 1 : -1;
    const kind = i % 8 === 2 ? 'browser' : i % 8 === 5 ? 'phone' : i % 10 === 3 ? 'jog' : i % 9 === 4 ? 'elder' : 'walker';
    const browse = kind === 'browser';
    const speed = browse ? 0 : kind === 'jog' ? 2.5 + rnd() * 0.6 : kind === 'phone' ? 0.78 + rnd() * 0.22 : kind === 'elder' ? 0.62 + rnd() * 0.24 : 1.0 + rnd() * 0.5;
    const it = { holder, model: m.name, kind, side, dir: i % 4 < 2 ? 1 : -1, s: 0, lane: 10.0, speed, browse,
      state: browse ? 'browse' : 'walk', stateT: 0, stateDur: 2.6 + rnd() * 3.0, umb: i % 7 !== 0, phase: rnd() * 6.28,
      rate: kind === 'jog' ? 5.4 + rnd() * 1.0 : kind === 'elder' ? 2.9 + rnd() * 0.5 : 3.7 + rnd() * 0.95,
      legAmp: kind === 'jog' ? 0.64 + rnd() * 0.12 : kind === 'elder' ? 0.28 + rnd() * 0.08 : kind === 'phone' ? 0.30 + rnd() * 0.1 : 0.42 + rnd() * 0.16,
      armAmp: kind === 'jog' ? 0.52 + rnd() * 0.1 : kind === 'elder' ? 0.18 + rnd() * 0.06 : kind === 'phone' ? 0.12 + rnd() * 0.05 : 0.30 + rnd() * 0.15,
      yawJit: (rnd() - 0.5) * 0.1,
      cloth: CLOTHES[Math.floor(rnd() * CLOTHES.length)], pants: PANTS[Math.floor(rnd() * PANTS.length)], skin: SKIN[Math.floor(rnd() * SKIN.length)], hair: HAIR[Math.floor(rnd() * HAIR.length)],
      hs: kind === 'elder' ? 0.86 + rnd() * 0.07 : kind === 'jog' ? 0.95 + rnd() * 0.08 : 0.9 + rnd() * 0.14 };
    place(it, 0, true);
    items.push(it);
  }
  // 2026-12-20 城市线视觉升级（主控线 A）：同 9 个 InstancedMesh 内提质——躯干/腿/臂 方块→圆角胶囊（保持原枢轴与外包尺寸）、
  // 头/发/伞面提分段；drawCalls 仍为 9（ecology-review/city-smoke 断言口径不变）
  const N = items.length;
  const pv = (w, h, d, ty) => { const g = new THREE.BoxGeometry(w, h, d); if (ty) g.translate(0, ty, 0); return g; };
  const cap = (r, len, ty, cs = 4, rs = 10) => { const g = new THREE.CapsuleGeometry(r, len, cs, rs); if (ty) g.translate(0, ty, 0); return g; };
  const mat = () => new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.84, metalness: 0.02 });
  const torsoM = new THREE.InstancedMesh(cap(0.175, 0.22, 0, 5, 12), mat(), N);
  const headM = new THREE.InstancedMesh(new THREE.SphereGeometry(0.105, 16, 12), mat(), N);
  const hairM = new THREE.InstancedMesh(new THREE.SphereGeometry(0.109, 14, 10, 0, Math.PI * 2, 0, Math.PI * 0.58), mat(), N);
  const legM = new THREE.InstancedMesh(cap(0.07, 0.68, -0.41, 4, 10), mat(), N * 2);
  const armM = new THREE.InstancedMesh(cap(0.05, 0.46, -0.28, 4, 10), mat(), N * 2);
  // R8（P2）：行人接地影（单 InstancedMesh，1 draw call）——脚下椭圆软阴影，解决“悬空/无阴影纸片人”
  const pedShadowTex = (() => {
    const c = document.createElement('canvas'); c.width = c.height = 64; const g = c.getContext('2d');
    const gr = g.createRadialGradient(32, 32, 2, 32, 32, 31);
    gr.addColorStop(0, 'rgba(0,0,0,.94)'); gr.addColorStop(.52, 'rgba(0,0,0,.68)'); gr.addColorStop(1, 'rgba(0,0,0,0)');
    g.fillStyle = gr; g.fillRect(0, 0, 64, 64); return new THREE.CanvasTexture(c);
  })();
  const shadowGeo = new THREE.PlaneGeometry(1, 1); shadowGeo.rotateX(-Math.PI / 2);
  // R9/R10（P2）：接地影加深并放大一圈，02 远处/暗底行人也明确“落地”
  const shadowM = new THREE.InstancedMesh(shadowGeo, new THREE.MeshBasicMaterial({ map: pedShadowTex, transparent: true, opacity: 0.95, color: 0x000000, depthWrite: false, toneMapped: false, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 }), N);
  shadowM.name = 'ped-contact-shadows'; shadowM.frustumCulled = false; shadowM.renderOrder = 1;
  // 2026-12-20 新增：手机微光（1 个 draw call）+ 雨天雨伞（伞面 + 伞杆，2 个 draw call，非雨天隐藏）
  const phoneM = new THREE.InstancedMesh(new THREE.BoxGeometry(0.075, 0.14, 0.018), new THREE.MeshStandardMaterial({ color: 0x1a2430, emissive: 0xa8d8ff, emissiveIntensity: 0.95, roughness: 0.3 }), N);
  phoneM.name = 'ped-phone';
  const umbCanopyM = new THREE.InstancedMesh(new THREE.ConeGeometry(0.62, 0.24, 12, 1, true), new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.5, metalness: 0.08, side: THREE.DoubleSide, transparent: true, opacity: 0.86 }), N);
  const umbShaftM = new THREE.InstancedMesh(new THREE.CylinderGeometry(0.013, 0.013, 0.82, 6), new THREE.MeshStandardMaterial({ color: 0x9aa1ad, roughness: 0.4, metalness: 0.7 }), N);
  umbCanopyM.name = 'ped-umbrella-canopy'; umbShaftM.name = 'ped-umbrella-shaft';
  for (const m of [torsoM, headM, hairM, legM, armM, shadowM, phoneM, umbCanopyM, umbShaftM]) { m.frustumCulled = false; group.add(m); }
  umbCanopyM.visible = false; umbShaftM.visible = false;
  torsoM.name = 'ped-torso'; headM.name = 'ped-head'; hairM.name = 'ped-hair'; legM.name = 'ped-legs'; armM.name = 'ped-arms';
  const UMB_COLORS = [0x1c2f45, 0x202226, 0xd6a41e, 0x7f93a4, 0x7a2f2b, 0x2c4d46, 0x4d3a68];
  const cTmp = new THREE.Color();
  items.forEach((it, i) => {
    torsoM.setColorAt(i, cTmp.setHex(it.cloth));
    armM.setColorAt(i * 2, cTmp.setHex(it.cloth).multiplyScalar(0.92)); armM.setColorAt(i * 2 + 1, cTmp.setHex(it.cloth).multiplyScalar(0.92));
    headM.setColorAt(i, cTmp.setHex(it.skin));
    hairM.setColorAt(i, cTmp.setHex(it.hair));
    legM.setColorAt(i * 2, cTmp.setHex(it.pants)); legM.setColorAt(i * 2 + 1, cTmp.setHex(it.pants).multiplyScalar(0.9));
    umbCanopyM.setColorAt(i, cTmp.setHex(UMB_COLORS[i % UMB_COLORS.length]));
  });
  for (const m of [torsoM, headM, hairM, legM, armM, umbCanopyM]) if (m.instanceColor) m.instanceColor.needsUpdate = true;
  const dummy = new THREE.Object3D(); dummy.rotation.order = 'YXZ';
  const zero = new THREE.Matrix4().makeScale(0, 0, 0);
  const Y = 0.16;
  let umbShown = false;
  function update(dt, heroS, time, paused = false, rain = 0) {
    const showUmb = rain > 0.22 && !paused;
    if (showUmb !== umbShown) { umbShown = showUmb; umbCanopyM.visible = showUmb; umbShaftM.visible = showUmb; }
    for (let i = 0; i < items.length; i++) {
      const it = items[i];
      if (!paused) {
        it.stateT += dt;
        if (it.browse) {
          if (Math.abs(it.s - heroS) > 96) place(it, heroS, false);
          if (it.stateT > it.stateDur) { it.stateT = 0; it.stateDur = 2.6 + rnd() * 3.0; it.state = it.state === 'browse' ? 'phone' : 'browse'; }
        } else {
          const adv = it.dir * it.speed * dt;
          let ns = it.s + adv;
          if (ns < 1 || ns > city.total - 1) { it.dir *= -1; ns = Math.max(1, Math.min(city.total - 1, it.s - adv * 0.2)); }
          if (Math.abs(ns - heroS) > 96) { place(it, heroS, false); }
          else {
            const sp = collides ? spotAt(ns, it.side, it.lane) : null;
            if (!sp || sp.ok) { it.s = ns; if (sp) { it.side = sp.side; it.lane = sp.lane; } }
            else { it.dir *= -1; }
          }
        }
      }
      const p = sampleRoute(city, it.s);
      const lat = it.side * it.lane;
      const wx = it.browse ? 0 : Math.sin(time * 0.35 + it.phase) * 0.07;
      const x = p.x + p.rx * lat - p.tz * wx, z = p.z + p.rz * lat + p.tx * wx;
      it.holder.position.set(x, Y, z);
      // 步行者沿行进方向（带 ±0.05 rad 朝向抖动）；橱窗浏览者面向店铺、缓慢左右张望，不再全员“立正”
      let yaw;
      if (it.browse) yaw = Math.atan2(it.side * p.rx, it.side * p.rz) + Math.sin(time * 0.32 + it.phase) * 0.14;
      else yaw = Math.atan2(it.dir * p.tx, it.dir * p.tz) + it.yawJit;
      it.holder.rotation.y = yaw;
      const vis = Math.abs(it.s - heroS) < 105;
      it.holder.visible = vis;
      if (!vis) { torsoM.setMatrixAt(i, zero); headM.setMatrixAt(i, zero); hairM.setMatrixAt(i, zero); legM.setMatrixAt(i * 2, zero); legM.setMatrixAt(i * 2 + 1, zero); armM.setMatrixAt(i * 2, zero); armM.setMatrixAt(i * 2 + 1, zero); shadowM.setMatrixAt(i, zero); phoneM.setMatrixAt(i, zero); umbCanopyM.setMatrixAt(i, zero); umbShaftM.setMatrixAt(i, zero); continue; }
      const s = it.hs;
      const ph = time * it.rate * (0.85 + 0.15 * it.speed) + it.phase;
      const walking = !paused && !it.browse;
      const sw = walking ? Math.sin(ph) : 0;
      const bob = walking ? Math.abs(Math.cos(ph)) * (it.kind === 'jog' ? 0.052 : it.kind === 'elder' ? 0.02 : 0.03) : (it.browse && !paused ? Math.sin(time * 1.25 + it.phase) * 0.005 : 0);
      const rx = Math.cos(yaw), rz = -Math.sin(yaw);
      const fx = Math.sin(yaw), fz = Math.cos(yaw);
      const isPhone = (it.kind === 'phone' && !paused) || (it.browse && it.state === 'phone' && !paused);
      const leanX = it.browse ? (isPhone ? 0.05 : 0) : it.kind === 'jog' ? 0.17 : it.kind === 'elder' ? 0.14 : isPhone ? 0.09 : 0.065;
      // 接地影：椭圆软影贴在人行道面上（比脚底略高 0.012m，避免与铺砖 z-fighting）；R10 放大到 1.04×0.66
      dummy.position.set(x, Y + 0.012, z); dummy.rotation.set(0, yaw, 0); dummy.scale.set(1.04 * s, 1, 0.66 * s); dummy.updateMatrix(); shadowM.setMatrixAt(i, dummy.matrix);
      // 躯干（R10：步行者随步相前倾、扭转与侧倾；慢跑更前倾，老人微驼，看手机者低头）
      dummy.position.set(x, Y + bob + 1.06 * s, z);
      dummy.rotation.set(leanX, yaw + (it.browse || isPhone ? 0 : 0.07 * sw), it.browse ? Math.sin(time * 0.5 + it.phase) * 0.03 : 0.045 * sw);
      dummy.scale.set(1.04 * s, s, 1.0 * s); dummy.updateMatrix(); torsoM.setMatrixAt(i, dummy.matrix);
      // 头（成人约 0.23m 高，带下颌感的椭圆；浏览者轻转头部，看手机者低头）
      dummy.position.set(x + fx * (isPhone ? 0.03 * s : 0), Y + bob + 1.475 * s - (isPhone ? 0.02 * s : 0), z + fz * (isPhone ? 0.03 * s : 0));
      dummy.rotation.set(it.browse ? (isPhone ? 0.34 : 0) : (isPhone ? 0.42 : -0.035), yaw + (it.browse ? Math.sin(time * 0.45 + it.phase) * 0.28 : (isPhone ? 0 : -0.035 * sw)), 0);
      dummy.scale.set(0.92 * s, 1.14 * s, 0.96 * s); dummy.updateMatrix(); headM.setMatrixAt(i, dummy.matrix);
      dummy.position.set(x - Math.sin(yaw + (it.browse ? Math.sin(time * 0.45 + it.phase) * 0.28 : 0)) * 0.018, Y + bob + 1.50 * s, z - Math.cos(yaw) * 0.018); dummy.rotation.set(0, yaw, 0); dummy.scale.set(s, s, s); dummy.updateMatrix(); hairM.setMatrixAt(i, dummy.matrix);
      // 双腿交替迈步（每人不同步频/步幅；慢跑大步幅，老人小步幅；驻足者并脚）
      for (let k = 0; k < 2; k++) {
        const sd = k ? 1 : -1, ang = sw * it.legAmp * sd;
        dummy.position.set(x + rx * sd * 0.105 * s, Y + 0.84 * s, z + rz * sd * 0.105 * s);
        dummy.rotation.set(ang, yaw, 0); dummy.scale.set(s, s, s); dummy.updateMatrix(); legM.setMatrixAt(i * 2 + k, dummy.matrix);
      }
      // 双臂：反相摆动（慢跑大摆臂）；看手机者右臂屈肘举机到胸前；驻足者手臂小幅自然晃动
      for (let k = 0; k < 2; k++) {
        const sd = k ? 1 : -1;
        if (isPhone && k === 1) {
          dummy.position.set(x + rx * 0.16 * s + fx * 0.17 * s, Y + bob + 1.29 * s, z + rz * 0.16 * s + fz * 0.17 * s);
          dummy.rotation.set(-1.15, yaw, 0); dummy.scale.set(s, s * 0.82, s); dummy.updateMatrix(); armM.setMatrixAt(i * 2 + k, dummy.matrix);
        } else {
          const ang = it.browse ? Math.sin(time * 0.6 + it.phase + k * 1.7) * 0.05 : (-sw * it.armAmp * sd + 0.04 * sd);
          dummy.position.set(x + rx * sd * 0.255 * s, Y + bob + 1.30 * s, z + rz * sd * 0.255 * s);
          dummy.rotation.set(ang, yaw, sd * 0.07); dummy.scale.set(s, s, s); dummy.updateMatrix(); armM.setMatrixAt(i * 2 + k, dummy.matrix);
        }
      }
      // 手机微光（1 个 draw call，举在胸前）
      if (isPhone) {
        dummy.position.set(x + fx * 0.32 * s + rx * 0.08 * s, Y + bob + 1.33 * s, z + fz * 0.32 * s + rz * 0.08 * s);
        dummy.rotation.set(-0.5, yaw, 0); dummy.scale.set(s, s, s); dummy.updateMatrix(); phoneM.setMatrixAt(i, dummy.matrix);
      } else phoneM.setMatrixAt(i, zero);
      // 雨天雨伞（instanced：伞面 + 伞杆；多数行人带伞，i%7===0 没带）
      if (showUmb && it.umb && vis) {
        const tiltX = 0.06 * Math.sin(time * 2.2 + it.phase) + 0.03 * (it.dir || 1), tiltZ = 0.07 * Math.sin(time * 1.4 + it.phase);
        dummy.position.set(x + rx * 0.06 * s + fx * 0.05 * s, Y + 1.88 * s + bob, z + rz * 0.06 * s + fz * 0.05 * s);
        dummy.rotation.set(tiltX, yaw, tiltZ); dummy.scale.set(s, s, s); dummy.updateMatrix(); umbCanopyM.setMatrixAt(i, dummy.matrix);
        dummy.position.set(x + rx * 0.06 * s + fx * 0.05 * s, Y + 1.46 * s + bob, z + rz * 0.06 * s + fz * 0.05 * s);
        dummy.rotation.set(tiltX, yaw, tiltZ); dummy.scale.set(s, s, s); dummy.updateMatrix(); umbShaftM.setMatrixAt(i, dummy.matrix);
      } else { umbCanopyM.setMatrixAt(i, zero); umbShaftM.setMatrixAt(i, zero); }
    }
    torsoM.instanceMatrix.needsUpdate = true; headM.instanceMatrix.needsUpdate = true; hairM.instanceMatrix.needsUpdate = true; legM.instanceMatrix.needsUpdate = true; armM.instanceMatrix.needsUpdate = true; shadowM.instanceMatrix.needsUpdate = true; phoneM.instanceMatrix.needsUpdate = true;
    if (umbShown) { umbCanopyM.instanceMatrix.needsUpdate = true; umbShaftM.instanceMatrix.needsUpdate = true; }
  }
  // 初始摆位（避免首帧塌在原点）
  update(0, 0, 0, true);
  return {
    group, items, update,
    info: () => {
      const kinds = {}, states = {};
      for (const it of items) { kinds[it.kind] = (kinds[it.kind] || 0) + 1; const stt = it.kind === 'phone' ? 'phone' : it.browse ? it.state : it.kind === 'jog' ? 'jog' : it.kind === 'elder' ? 'elder' : 'walk'; states[stt] = (states[stt] || 0) + 1; }
      return { models: [...new Set(items.map(i => i.model))], active: items.filter(i => i.holder.visible).length, total: items.length, kinds, states, drawCalls: 9, umbrellaVisible: umbShown, clips: items[0]?.model ? models[0].clipNames : [], tris: models.map(m => [m.name, m.tris, m.skinned]), detail: { version: 'v2.1', limbs: 'capsule', torso: [5, 12], head: [16, 12], leg: [4, 10], arm: [4, 10] } };
    }
  };
}

/** 轻量 AI 车流（R4 细节 + R5 动效）：可辨认的电鸡 + 骑手（前后双轮、前挡板、座垫、尾箱、头灯/尾灯、双臂、头盔与面部、彩色衣帽），沿路线双向循环并带轻微车身晃动与头灯光斑 */
export function createCityTraffic(scene, city, { count = 10, seed = 7 } = {}) {
  const rnd0 = seed >>> 0;
  let s0 = rnd0;
  const rnd = () => { s0 = (s0 * 1664525 + 1013904223) >>> 0; return s0 / 4294967296; };
  const N = count;
  const mk = (geo, mat, n = N) => { const m = new THREE.InstancedMesh(geo, mat, n); m.frustumCulled = false; m.instanceMatrix.setUsage(THREE.DynamicDrawUsage); scene.add(m); return m; };
  const paintMat = () => new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.4, metalness: 0.32 });
  // 2026-12-20 城市线视觉升级（主控线 A）：车体/挡板/尾箱/座垫 改用圆角盒（RoundedBox 2 段），轮毂加浅色轮辋实例（+1 draw call → 13），
  // 骑手躯干/手臂改胶囊、头盔/面部提分段；实例数、配色、运动逻辑与 info() 字段口径不变
  const body = mk(new RoundedBoxGeometry(0.44, 0.30, 1.24, 2, 0.07), paintMat());          // 车架主体
  const shield = mk(new RoundedBoxGeometry(0.44, 0.64, 0.10, 2, 0.045), paintMat());      // 前挡板 / 腿盾
  const cargo = mk(new RoundedBoxGeometry(0.46, 0.40, 0.42, 2, 0.05), new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.72, metalness: 0.06 })); // 尾箱
  const seat = mk(new RoundedBoxGeometry(0.40, 0.12, 0.60, 2, 0.05), new THREE.MeshStandardMaterial({ color: 0x24211e, roughness: 0.88 }));
  const wheelGeo = new THREE.CylinderGeometry(0.28, 0.28, 0.09, 20); wheelGeo.rotateZ(Math.PI / 2);
  const wheel = mk(wheelGeo, new THREE.MeshStandardMaterial({ color: 0x101113, roughness: 0.94 }), N * 2);
  const rimGeo = new THREE.CylinderGeometry(0.15, 0.15, 0.102, 16); rimGeo.rotateZ(Math.PI / 2);
  const rim = mk(rimGeo, new THREE.MeshStandardMaterial({ color: 0xb9c0c8, roughness: 0.36, metalness: 0.72 }), N * 2);
  const torso = mk(new THREE.CapsuleGeometry(0.19, 0.44, 6, 14), new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.86 })); // 骑手躯干
  // R5：头盔（压扁半球）+ 面部小球 + 双臂；替代 R4 的“桃色圆球头 + 胶囊无手臂”
  const helmetGeo = new THREE.SphereGeometry(0.185, 18, 12, 0, Math.PI * 2, 0, Math.PI * 0.64); helmetGeo.scale(1, 0.82, 1.05);
  const helmet = mk(helmetGeo, new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.42, metalness: 0.12, side: THREE.DoubleSide }));
  const face = mk(new THREE.SphereGeometry(0.132, 16, 12), new THREE.MeshStandardMaterial({ color: 0xc99873, roughness: 0.78 }));
  const arm = mk(new THREE.CapsuleGeometry(0.05, 0.9, 3, 10), new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.88 }), N * 2);
  const tail = mk(new THREE.BoxGeometry(0.28, 0.07, 0.045), new THREE.MeshBasicMaterial({ color: 0xff3a2a, toneMapped: false }));         // 尾灯
  const light = mk(new THREE.BoxGeometry(0.17, 0.10, 0.045), new THREE.MeshBasicMaterial({ color: 0xfff0c4, toneMapped: false }));        // 头灯
  // 头灯在湿/干路面上的暖色光斑（单实例化，贴地加色；夜间/雨夜可见度更高）
  const glowTex = (() => {
    const c = document.createElement('canvas'); c.width = c.height = 128; const g = c.getContext('2d');
    const gr = g.createRadialGradient(64, 64, 1, 64, 64, 62);
    gr.addColorStop(0, 'rgba(255,238,200,.85)'); gr.addColorStop(.28, 'rgba(255,224,174,.42)'); gr.addColorStop(.62, 'rgba(255,212,150,.14)'); gr.addColorStop(1, 'rgba(255,200,130,0)');
    g.fillStyle = gr; g.fillRect(0, 0, 128, 128);
    const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; return t;
  })();
  const glowGeo = new THREE.PlaneGeometry(1, 1); glowGeo.rotateX(-Math.PI / 2);
  const glow = mk(glowGeo, new THREE.MeshBasicMaterial({ map: glowTex, transparent: true, opacity: 0.24, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }), N);
  glow.renderOrder = 2;
  const col = new THREE.Color();
  // 车漆 / 尾箱 / 衣服 / 头盔：明度与区分度更高，仍保持城市通勤低饱和色系
  const palette = [0xe8e6e0, 0x6d7680, 0xb8352a, 0x3c6f9e, 0xd6b04a, 0x45a291, 0x8d949c, 0xe5e2da];
  const cargoPal = [0xd6b04a, 0x343a42, 0xe2ded4, 0x3c6f9e, 0x8d949c, 0xb8352a, 0xd6b04a, 0x4b535c];
  const clothPal = [0xdcd7ca, 0x8ea2b8, 0xc99b4a, 0xa8483f, 0x6f8a72, 0xcfcbc0, 0x4a6fa0, 0xbdb7aa];
  const headPal = [0xe8e4dc, 0xc23c32, 0x356aa0, 0xd6b04a, 0x2e3238, 0x45a291, 0xe8e4dc, 0xb8352a];
  const items = [];
  const stats = { pullovers: 0 };
  for (let i = 0; i < N; i++) {
    const dir = i % 2 ? 1 : -1;
    // 2026-12-20 生态补强（v2）：车流分型（外卖 delivery / 通勤 commuter）+ 临停状态机（外卖骑手每 35–95 s 路边停靠 4–7 s）
    const kind = i % 3 === 0 ? 'delivery' : 'commuter';
    const spd = (dir > 0 ? 1 : -1) * (4.2 + rnd() * 2.8);
    items.push({ s: (i + 0.5) * (city.total / N), dir, kind, lane: dir > 0 ? 4.6 : -4.6, speed: spd, baseSpeed: spd, state: 'cruise', stateT: 0, stateDur: 0, nextPullIn: 30 + rnd() * 65, phase: 0.08 + rnd() * 0.12 });
    const pc = palette[Math.floor(rnd() * palette.length)];
    body.setColorAt(i, col.setHex(pc)); shield.setColorAt(i, col);
    cargo.setColorAt(i, col.setHex(cargoPal[Math.floor(rnd() * cargoPal.length)]));
    const cloth = clothPal[Math.floor(rnd() * clothPal.length)];
    torso.setColorAt(i, col.setHex(cloth)); arm.setColorAt(i * 2, col); arm.setColorAt(i * 2 + 1, col);
    helmet.setColorAt(i, col.setHex(headPal[Math.floor(rnd() * headPal.length)]));
  }
  for (const m of [body, shield, cargo, torso, arm, helmet]) if (m.instanceColor) m.instanceColor.needsUpdate = true;
  const M = new THREE.Matrix4(), Q = new THREE.Quaternion(), Qg = new THREE.Quaternion(), P = new THREE.Vector3(), Pg = new THREE.Vector3(), S = new THREE.Vector3(1, 1, 1), Sg = new THREE.Vector3(1.7, 1, 2.8), E = new THREE.Euler(), Eg = new THREE.Euler();
  const UP = new THREE.Vector3(0, 1, 0), DV = new THREE.Vector3(), SD = new THREE.Vector3();
  let tt = 0;
  function update(dt, heroS) {
    tt += dt;
    for (let i = 0; i < N; i++) {
      const it = items[i];
      let laneOff = 0;
      let speedMul = 1 + 0.07 * Math.sin(tt * 1.9 + i * 1.7);
      if (it.state === 'pullover') {
        // 外卖临停：向路缘靠 0.75 m，4–7 s 后起步
        it.stateT += dt;
        laneOff = 0.75 * Math.sign(it.lane);
        speedMul = Math.max(0, 1 - it.stateT / 0.9); // 0.9 s 内刹停
        if (it.stateT > it.stateDur) { it.state = 'cruise'; it.stateT = 0; it.nextPullIn = 35 + rnd() * 60; it.speed = it.baseSpeed * 0.55; }
      } else {
        it.nextPullIn -= dt;
        if (it.kind === 'delivery' && it.nextPullIn <= 0 && Math.abs(it.s - heroS) < 110) {
          it.state = 'pullover'; it.stateT = 0; it.stateDur = 4 + rnd() * 3; it.nextPullIn = 9999; stats.pullovers++;
        }
        it.speed += (it.baseSpeed - it.speed) * Math.min(1, dt * 1.4);
        // 巡行蛇形：外卖骑手更明显，通勤车轻微
        laneOff = Math.sin(tt * 0.7 + i * 1.3) * (it.kind === 'delivery' ? 0.28 : 0.1);
      }
      it.s += it.speed * speedMul * dt;
      // 以玩家为中心的 300 m 循环窗；窗落到路线起点/终点之外时用路线内的 [lo, hi] 兜底，
      // 避免 s 被夹在 1 m 处来回加/减 300 卡死（2026-12-20 生态验证发现的起点附近车辆原地不动）
      const lo = Math.max(2, heroS - 150), hi = Math.min(city.total - 2, heroS + 150);
      if (it.s < lo) it.s += 300;
      else if (it.s > hi) it.s -= 300;
      it.s = Math.max(lo, Math.min(hi, it.s));
      const p = sampleRoute(city, it.s);
      const fx = it.dir * p.tx, fz = it.dir * p.tz;
      const yaw = Math.atan2(fx, fz);
      const x = p.x + p.rx * (it.lane + laneOff), z = p.z + p.rz * (it.lane + laneOff);
      const lean = Math.sin(tt * 2.6 + it.phase * 60 + i) * 0.022; // R5 动效：轻微左右晃动，不再是刚体滑动
      Q.setFromEuler(E.set(0, yaw, lean));
      const put = (mesh, idx, d, y) => { P.set(x + fx * d, y, z + fz * d); M.compose(P, Q, S); mesh.setMatrixAt(idx, M); };
      put(body, i, 0, 0.56);
      put(shield, i, 0.52, 0.86);
      put(cargo, i, -0.60, 1.03);
      put(seat, i, -0.16, 0.83);
      put(wheel, i * 2, 0.58, 0.28);
      put(wheel, i * 2 + 1, -0.58, 0.28);
      put(rim, i * 2, 0.58, 0.28);
      put(rim, i * 2 + 1, -0.58, 0.28);
      put(torso, i, -0.15, 1.16);
      put(helmet, i, -0.13, 1.655);
      put(face, i, -0.045, 1.60);
      put(tail, i, -0.845, 0.62);
      put(light, i, 0.635, 0.80);
      // 双臂：肩 → 车把（沿前向/右向求向量，用圆柱从肩连到手）
      const rvx = fz, rvz = -fx;
      for (let q = 0; q < 2; q++) {
        const sgn = q ? 1 : -1;
        const shx = x + fx * -0.02 + rvx * (sgn * 0.205), shy = 1.36, shz = z + fz * -0.02 + rvz * (sgn * 0.205);
        const hx = x + fx * 0.36 + rvx * (sgn * 0.22), hy = 1.03, hz = z + fz * 0.36 + rvz * (sgn * 0.22);
        DV.set(hx - shx, hy - shy, hz - shz); const len = DV.length() || 0.01; DV.divideScalar(len);
        Qg.setFromUnitVectors(UP, DV); Pg.set((shx + hx) / 2, (shy + hy) / 2, (shz + hz) / 2); SD.set(1, len, 1);
        M.compose(Pg, Qg, SD); arm.setMatrixAt(i * 2 + q, M);
      }
      // 头灯光斑（只随朝向 yaw，不随车身晃动）
      Qg.setFromEuler(Eg.set(0, yaw, 0)); Pg.set(x + fx * 1.85, 0.107, z + fz * 1.85);
      M.compose(Pg, Qg, Sg); glow.setMatrixAt(i, M);
    }
    body.instanceMatrix.needsUpdate = true; shield.instanceMatrix.needsUpdate = true; cargo.instanceMatrix.needsUpdate = true;
    seat.instanceMatrix.needsUpdate = true; wheel.instanceMatrix.needsUpdate = true; rim.instanceMatrix.needsUpdate = true; torso.instanceMatrix.needsUpdate = true;
    helmet.instanceMatrix.needsUpdate = true; face.instanceMatrix.needsUpdate = true; arm.instanceMatrix.needsUpdate = true;
    tail.instanceMatrix.needsUpdate = true; light.instanceMatrix.needsUpdate = true; glow.instanceMatrix.needsUpdate = true;
  }
  function info() {
    const states = {}, kinds = {};
    for (const it of items) { states[it.state] = (states[it.state] || 0) + 1; kinds[it.kind] = (kinds[it.kind] || 0) + 1; }
    return { count: items.length, states, kinds, pullovers: stats.pullovers, drawCalls: 13, detail: { version: 'v2.1', body: 'rounded-box', rim: true, torso: [6, 14], helmet: [18, 12], arm: 'capsule' }, items: items.map(it => ({ s: +it.s.toFixed(1), dir: it.dir, kind: it.kind, state: it.state, speed: +it.speed.toFixed(2) })) };
  }
  return { items, update, info };
}