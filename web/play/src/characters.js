// 高模骑手 + 骨骼动画行人与 AI 车流
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { MeshoptDecoder } from 'three/addons/libs/meshopt_decoder.module.js';
import * as SkeletonUtils from 'three/addons/utils/SkeletonUtils.js';
import { sampleRoute } from './city_map.js';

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

/** 加载写实高模骑手（Antony, CC BY 4.0, meshopt GLB），返回带骨骼姿态函数的对象 */
export async function loadRider(url = RIDER_URL) {
  const loader = new GLTFLoader().setMeshoptDecoder(MeshoptDecoder);
  const gltf = await loader.loadAsync(url);
  const root = gltf.scene;
  root.updateMatrixWorld(true);
  const box = new THREE.Box3().setFromObject(root);
  const height = Math.max(0.1, box.max.y - box.min.y);
  const scale = 1.78 / height;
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
  const holderOffset = { x: 0, y: 0.03, z: 0.17 };
  const toModel = (x, y, z) => new THREE.Vector3(-x, y - holderOffset.y, -z + holderOffset.z);
  const IK = {
    lArm: { upper: 'lArm', lower: 'lForeArm', end: 'lHand', target: toModel(-0.30, 1.07, -0.39), pole: [0.9, -0.5, -0.55] },
    rArm: { upper: 'rArm', lower: 'rForeArm', end: 'rHand', target: toModel(0.30, 1.07, -0.39), pole: [-0.9, -0.5, -0.55] },
    lUpLeg: { upper: 'lUpLeg', lower: 'lLeg', end: 'lFoot', target: toModel(-0.21, 0.47, 0.0), pole: [0.55, 0.3, 1.0] },
    rUpLeg: { upper: 'rUpLeg', lower: 'rLeg', end: 'rFoot', target: toModel(0.21, 0.47, 0.0), pole: [-0.55, 0.3, 1.0] }
  };
  // 躯干微调（x 正为前倾）
  const offsets = {
    hips: [0.10, 0, 0], spine: [0.10, 0, 0], spine1: [0.10, 0, 0], spine2: [0.08, 0, 0], neck: [-0.10, 0, 0], head: [-0.12, 0, 0],
    lShoulder: [0, 0, 0], rShoulder: [0, 0, 0]
  };
  const rootBasePos = root.position.clone();
  const rootShift = { y: -0.07, z: -0.10 };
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

/** 沿路线两侧步行的骨骼动画行人（SkeletonUtils.clone + AnimationMixer） */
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
    const ahead = dir > 0 ? (18 + rnd() * 58) : -(18 + rnd() * 58);
    it.s = Math.max(2, Math.min(city.total - 2, heroS + (first ? (rnd() * 2 - 1) * 70 : ahead)));
    if (first) it.s = Math.max(2, Math.min(city.total - 2, heroS + (rnd() * 2 - 1) * 70));
    it.lane = 9.5 + rnd() * 1.1;
    it.speed = 1.05 + rnd() * 0.55;
    const sp = spotAt(it.s, it.side, it.lane);
    it.side = sp.side; it.lane = sp.lane;
  }
  for (let i = 0; i < count; i++) {
    const m = models[i % models.length];
    const obj = SkeletonUtils.clone(m.scene);
    obj.scale.setScalar(m.scale);
    const holder = new THREE.Group(); holder.add(obj);
    obj.position.y = m.offsetY;
    group.add(holder);
    const mixer = new THREE.AnimationMixer(obj);
    const pick = (names) => { for (const n of names) if (m.clips[n]) return m.clips[n]; return null; };
    const walkClip = pick(['walk', 'walking']) || m.clips.idle || Object.values(m.clips)[0];
    const idleClip = pick(['idle']) || walkClip;
    const walkAct = walkClip ? mixer.clipAction(walkClip) : null;
    const idleAct = idleClip && idleClip !== walkClip ? mixer.clipAction(idleClip) : null;
    if (walkAct) { walkAct.play(); walkAct.time = rnd() * Math.max(0.1, walkClip.duration); }
    if (idleAct) { idleAct.play(); idleAct.setEffectiveWeight(0); }
    const side = i % 2 ? 1 : -1;
    const it = { holder, mixer, walkAct, idleAct, model: m.name, side, dir: i % 4 < 2 ? 1 : -1, s: 0, lane: 10.0, speed: 1.2, phase: rnd() * 6.28, wave: rnd() > 0.5 };
    place(it, 0, true);
    items.push(it);
  }
  const Y = 0.16;
  function update(dt, heroS, time, paused = false) {
    for (const it of items) {
      if (!paused) {
        const adv = it.dir * it.speed * dt;
        let ns = it.s + adv;
        if (ns < 1 || ns > city.total - 1) { it.dir *= -1; ns = Math.max(1, Math.min(city.total - 1, it.s - adv * 0.2)); }
        if (Math.abs(ns - heroS) > 96) { place(it, heroS, false); }
        else {
          const sp = collides ? spotAt(ns, it.side, it.lane) : null;
          if (!sp || sp.ok) { it.s = ns; if (sp) { it.side = sp.side; it.lane = sp.lane; } }
          else { it.dir *= -1; }
        }
        it.mixer.update(dt);
      }
      const p = sampleRoute(city, it.s);
      const lat = it.side * it.lane;
      const wx = Math.sin(time * 0.35 + it.phase) * 0.06;
      const x = p.x + p.rx * lat - p.tz * wx, z = p.z + p.rz * lat + p.tx * wx;
      it.holder.position.set(x, Y, z);
      const fx = it.dir * p.tx, fz = it.dir * p.tz;
      it.holder.rotation.y = Math.atan2(fx, fz);
      it.holder.visible = Math.abs(it.s - heroS) < 105;
    }
  }
  return {
    group, items, update,
    info: () => ({ models: [...new Set(items.map(i => i.model))], active: items.filter(i => i.holder.visible).length, total: items.length, clips: items[0]?.model ? models[0].clipNames : [], tris: models.map(m => [m.name, m.tris, m.skinned]) })
  };
}

/** 轻量 AI 车流（R4 细节）：8 个 InstancedMesh 组成可辨认的电鸡 + 骑手（前后双轮、前挡板、座垫、尾箱、头灯、尾灯、彩色衣帽），沿路线双向循环 */
export function createCityTraffic(scene, city, { count = 10, seed = 7 } = {}) {
  const rnd0 = seed >>> 0;
  let s0 = rnd0;
  const rnd = () => { s0 = (s0 * 1664525 + 1013904223) >>> 0; return s0 / 4294967296; };
  const N = count;
  const mk = (geo, mat, n = N) => { const m = new THREE.InstancedMesh(geo, mat, n); m.frustumCulled = false; m.instanceMatrix.setUsage(THREE.DynamicDrawUsage); scene.add(m); return m; };
  const paintMat = () => new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.4, metalness: 0.32 });
  const body = mk(new THREE.BoxGeometry(0.44, 0.30, 1.24), paintMat());          // 车架主体
  const shield = mk(new THREE.BoxGeometry(0.44, 0.64, 0.10), paintMat());        // 前挡板 / 腿盾
  const cargo = mk(new THREE.BoxGeometry(0.46, 0.40, 0.42), new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.72, metalness: 0.06 })); // 尾箱
  const seat = mk(new THREE.BoxGeometry(0.40, 0.12, 0.60), new THREE.MeshStandardMaterial({ color: 0x24211e, roughness: 0.88 }));
  const wheelGeo = new THREE.CylinderGeometry(0.28, 0.28, 0.09, 12); wheelGeo.rotateZ(Math.PI / 2);
  const wheel = mk(wheelGeo, new THREE.MeshStandardMaterial({ color: 0x101113, roughness: 0.94 }), N * 2);
  const torso = mk(new THREE.CapsuleGeometry(0.19, 0.44, 3, 8), new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.86 })); // 骑手躯干
  const head = mk(new THREE.SphereGeometry(0.17, 12, 10), new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.62 }));        // 头盔 / 头
  const tail = mk(new THREE.BoxGeometry(0.28, 0.07, 0.045), new THREE.MeshBasicMaterial({ color: 0xff3a2a, toneMapped: false }));         // 尾灯
  const light = mk(new THREE.BoxGeometry(0.17, 0.10, 0.045), new THREE.MeshBasicMaterial({ color: 0xfff0c4, toneMapped: false }));        // 头灯
  const col = new THREE.Color();
  // 车漆 / 尾箱 / 衣服 / 头盔-肤色：均提高明度与区分度，不再是一团黑疙瘩
  const palette = [0xe8e6e0, 0x6d7680, 0xb8352a, 0x3c6f9e, 0xd6b04a, 0x45a291, 0x8d949c, 0xe5e2da];
  const cargoPal = [0xd6b04a, 0x343a42, 0xe2ded4, 0x3c6f9e, 0x8d949c, 0xb8352a, 0xd6b04a, 0x4b535c];
  const clothPal = [0xe8e3d8, 0x8ea2b8, 0xd0a24a, 0xb44a40, 0x6f8a72, 0xd6d2c8, 0x4a6fa0, 0xc9c3b6];
  const headPal = [0xd9a77f, 0xe8e4dc, 0xc23c32, 0x356aa0, 0xd6b04a, 0x2e3238, 0xd9a77f, 0xe8e4dc];
  const items = [];
  for (let i = 0; i < N; i++) {
    const dir = i % 2 ? 1 : -1;
    items.push({ s: (i + 0.5) * (city.total / N), dir, lane: dir > 0 ? 4.6 : -4.6, speed: (dir > 0 ? 1 : -1) * (4.2 + rnd() * 2.8), phase: 0.08 + rnd() * 0.12 });
    const pc = palette[Math.floor(rnd() * palette.length)];
    body.setColorAt(i, col.setHex(pc)); shield.setColorAt(i, col);
    cargo.setColorAt(i, col.setHex(cargoPal[Math.floor(rnd() * cargoPal.length)]));
    torso.setColorAt(i, col.setHex(clothPal[Math.floor(rnd() * clothPal.length)]));
    head.setColorAt(i, col.setHex(headPal[Math.floor(rnd() * headPal.length)]));
  }
  for (const m of [body, shield, cargo, torso, head]) if (m.instanceColor) m.instanceColor.needsUpdate = true;
  const M = new THREE.Matrix4(), Q = new THREE.Quaternion(), P = new THREE.Vector3(), S = new THREE.Vector3(1, 1, 1), E = new THREE.Euler();
  function update(dt, heroS) {
    for (let i = 0; i < N; i++) {
      const it = items[i];
      it.s += it.speed * dt;
      if (it.s > heroS + 150) it.s -= 300;
      if (it.s < heroS - 150) it.s += 300;
      it.s = Math.max(1, Math.min(city.total - 1, it.s));
      const p = sampleRoute(city, it.s);
      const fx = it.dir * p.tx, fz = it.dir * p.tz;
      const yaw = Math.atan2(fx, fz);
      const x = p.x + p.rx * it.lane, z = p.z + p.rz * it.lane;
      Q.setFromEuler(E.set(0, yaw, 0));
      const put = (mesh, idx, d, y) => { P.set(x + fx * d, y, z + fz * d); M.compose(P, Q, S); mesh.setMatrixAt(idx, M); };
      put(body, i, 0, 0.56);
      put(shield, i, 0.52, 0.86);
      put(cargo, i, -0.60, 1.03);
      put(seat, i, -0.16, 0.83);
      put(wheel, i * 2, 0.58, 0.28);
      put(wheel, i * 2 + 1, -0.58, 0.28);
      put(torso, i, -0.15, 1.16);
      put(head, i, -0.10, 1.66);
      put(tail, i, -0.845, 0.62);
      put(light, i, 0.635, 0.80);
    }
    body.instanceMatrix.needsUpdate = true; shield.instanceMatrix.needsUpdate = true; cargo.instanceMatrix.needsUpdate = true;
    seat.instanceMatrix.needsUpdate = true; wheel.instanceMatrix.needsUpdate = true;
    torso.instanceMatrix.needsUpdate = true; head.instanceMatrix.needsUpdate = true; tail.instanceMatrix.needsUpdate = true; light.instanceMatrix.needsUpdate = true;
  }
  return { items, update };
}