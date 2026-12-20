import * as THREE from 'three';
import { ROUTE, SHOP_SPOTS, mulberry32 } from './sim.js';

// 人行道行人（需求 8.1 / 7 章街景生命感）：InstancedMesh 承载全部行人。
// 2026-12-20 生态补强（v2）：
//  - 14 人 → 32 人，7 种街坊类型：通勤 commuter / 看手机 phone / 外卖小哥步行 courier / 学生 student / 老人 elder /
//    橱窗驻足 browser（站在店门口看橱窗、刷手机）/ 摊主 vendor（S4 步行街与 S5 深巷的固定摊主）
//  - 行为状态机：walk（行走）↔ pause（停步张望/看手机）→ walk；browser ↔ phone（在橱窗前与手机间切换）；vendor 固定微晃
//  - 新增 4 个绘制调用：双臂摆动、背包/外卖箱、手机微光；10 个 InstancedMesh 共享材质与几何，全部行人只增 4 个 draw call
//  - 只做环境氛围，不参与碰撞（主角被路缘限制在非机动车道/机动车道内）
export function createPedestrians(scene, { seed = 7788, count = 32 } = {}) {
  const rnd = mulberry32(seed);
  const torsoGeo = new THREE.CapsuleGeometry(0.155, 0.42, 3, 8);
  const headGeo = new THREE.SphereGeometry(0.115, 10, 8);
  const legGeo = new THREE.BoxGeometry(0.115, 0.48, 0.13);
  const legGeo2 = legGeo.clone();
  const armGeo = new THREE.BoxGeometry(0.085, 0.44, 0.095);
  const bagGeo = new THREE.BoxGeometry(0.32, 0.4, 0.2);
  const phoneGeo = new THREE.BoxGeometry(0.075, 0.14, 0.016);
  const bodyMat = new THREE.MeshStandardMaterial({ roughness: 0.86, metalness: 0.0, vertexColors: false });
  const headMat = new THREE.MeshStandardMaterial({ color: 0xd8b498, roughness: 0.75 });
  const legMat = new THREE.MeshStandardMaterial({ color: 0x1a1e26, roughness: 0.86 });
  const armMat = new THREE.MeshStandardMaterial({ roughness: 0.86, metalness: 0.0 });
  const bagMat = new THREE.MeshStandardMaterial({ roughness: 0.74, metalness: 0.04 });
  const phoneMat = new THREE.MeshStandardMaterial({ color: 0x1a2430, emissive: 0xa8d8ff, emissiveIntensity: 0.9, roughness: 0.3 });
  const torso = new THREE.InstancedMesh(torsoGeo, bodyMat, count);
  const head = new THREE.InstancedMesh(headGeo, headMat, count);
  const legL = new THREE.InstancedMesh(legGeo, legMat, count);
  const legR = new THREE.InstancedMesh(legGeo2, legMat, count);
  const armL = new THREE.InstancedMesh(armGeo, armMat, count);
  const armR = new THREE.InstancedMesh(armGeo, armMat, count);
  const bag = new THREE.InstancedMesh(bagGeo, bagMat, count);
  const phone = new THREE.InstancedMesh(phoneGeo, phoneMat, count);
  // 雨天雨伞（8 边形伞面 + 细伞杆各 1 个 InstancedMesh）：深圳暴雨街头最常见的风景线
  const umbCanopyGeo = new THREE.ConeGeometry(0.62, 0.24, 8, 1, true);
  const umbShaftGeo = new THREE.CylinderGeometry(0.013, 0.013, 0.82, 4);
  const umbCanopyMat = new THREE.MeshStandardMaterial({ roughness: 0.5, metalness: 0.08, side: THREE.DoubleSide, transparent: true, opacity: 0.86 });
  const umbShaftMat = new THREE.MeshStandardMaterial({ color: 0x9aa1ad, roughness: 0.4, metalness: 0.7 });
  const umbCanopy = new THREE.InstancedMesh(umbCanopyGeo, umbCanopyMat, count);
  const umbShaft = new THREE.InstancedMesh(umbShaftGeo, umbShaftMat, count);
  const meshes = [torso, head, legL, legR, armL, armR, bag, phone, umbCanopy, umbShaft];
  torso.castShadow = true; head.castShadow = true;
  for (const m of meshes) { m.frustumCulled = false; m.instanceMatrix.setUsage(THREE.DynamicDrawUsage); scene.add(m); }
  umbCanopy.visible = false; umbShaft.visible = false;
  const umbPalette = [0x1c2f45, 0x202226, 0xd6a41e, 0x7f93a4, 0x7a2f2b, 0x2c4d46, 0x4d3a68];
  const palette = [0x2b3a4e, 0x522b33, 0x2c4a44, 0x6c5a3a, 0x3d3459, 0x8b8f96, 0x1e242c, 0x7a3d2a, 0x3f5a6e, 0x5a4a3a, 0x2e4d5a, 0x6a2f3a];
  const bagPalette = [0xc7921c, 0x1c4f96, 0xb04a1c, 0x2a3038, 0x3d4a5a, 0x5a3a2a];
  const col = new THREE.Color();
  const dummy = new THREE.Object3D();
  const yBase = 0.142;
  const SIDEWALK = { L: [-11.6, -10.2], R: [10.2, 11.7] };
  const sideX = (side) => side < 0 ? SIDEWALK.L[0] + rnd() * (SIDEWALK.L[1] - SIDEWALK.L[0]) : SIDEWALK.R[0] + rnd() * (SIDEWALK.R[1] - SIDEWALK.R[0]);

  // 橱窗驻足点：7 家路边店门口（与 SHOP_SPOTS 同源）；摊主点：S4 电子市场步行街 + S5 深巷
  const browserSpots = SHOP_SPOTS.map((s, k) => ({ x: s.side === 'L' ? -11.75 + (k % 2) * 0.25 : 11.5 - (k % 2) * 0.25, z: s.z + 1.2 - (k % 3) * 0.9, side: s.side === 'L' ? -1 : 1 }));
  const vendorSpots = [];
  for (let z = -540; z >= -648; z -= 27) vendorSpots.push({ x: 10.55 + (vendorSpots.length % 2) * 0.45, z, side: 1 });
  for (let z = -676; z >= -738; z -= 31) vendorSpots.push({ x: -11.45 + (vendorSpots.length % 2) * 0.35, z, side: -1 });

  const WALK_KINDS = ['commuter', 'phone', 'courier', 'student', 'elder', 'commuter', 'student'];
  function makeWalker(i, z) {
    const archetype = WALK_KINDS[i % WALK_KINDS.length];
    const side = i % 2 === 0 ? -1 : 1;
    const dir = rnd() < 0.5 ? 1 : -1;
    const spec = {
      commuter: { speed: [1.12, 1.5], height: [0.94, 1.04], bag: false, phone: false, stoop: 0.06, pauseChance: 0.10 },
      phone: { speed: [0.8, 1.08], height: [0.92, 1.02], bag: false, phone: true, stoop: 0.1, pauseChance: 0.55 },
      courier: { speed: [1.5, 1.92], height: [0.94, 1.03], bag: true, phone: false, stoop: 0.1, pauseChance: 0.12 },
      student: { speed: [1.16, 1.46], height: [0.84, 0.94], bag: true, phone: false, stoop: 0.05, pauseChance: 0.22 },
      elder: { speed: [0.62, 0.88], height: [0.88, 0.97], bag: false, phone: false, stoop: 0.17, pauseChance: 0.3 }
    }[archetype];
    return {
      i, archetype, side, dir, stationary: false, state: 'walk', stateT: 0,
      x: sideX(side), baseX: 0, z, speed: spec.speed[0] + rnd() * (spec.speed[1] - spec.speed[0]),
      phase: rnd() * Math.PI * 2, height: spec.height[0] + rnd() * (spec.height[1] - spec.height[0]),
      sway: rnd() * 0.4, hasBag: spec.bag, hasPhone: spec.phone, stoop: spec.stoop,
      pauseChance: spec.pauseChance, pauseDur: 1.6 + rnd() * 2.6, lookYaw: 0, lookTarget: 0, lookT: rnd() * 2
    };
  }
  function spotFor(kind) {
    const spots = kind === 'vendor' ? vendorSpots : browserSpots;
    return spots[Math.floor(rnd() * spots.length)];
  }
  function makeStationary(i, kind) {
    const sp = spotFor(kind);
    const archetype = kind === 'vendor' ? 'vendor' : 'browser';
    return {
      i, archetype, side: sp.side, dir: sp.side < 0 ? 1 : -1, stationary: true, state: kind, stateT: 0,
      x: sp.x, baseX: sp.x, z: sp.z, speed: 0, phase: rnd() * Math.PI * 2,
      height: kind === 'vendor' ? 0.9 + rnd() * 0.08 : 0.93 + rnd() * 0.1,
      sway: rnd() * 0.5, hasBag: kind === 'vendor' ? rnd() < 0.4 : rnd() < 0.45,
      hasPhone: kind === 'browser' && rnd() < 0.7, stoop: kind === 'vendor' ? 0.1 : 0.07,
      pauseChance: 0, pauseDur: 0, lookYaw: 0, lookTarget: 0, lookT: rnd() * 2
    };
  }

  const items = [];
  const N_BROWSER = Math.max(3, Math.round(count * 0.12));
  const N_VENDOR = Math.max(3, Math.round(count * 0.12));
  const N_WALK = count - N_BROWSER - N_VENDOR;
  for (let i = 0; i < N_WALK; i++) items.push(makeWalker(i, ROUTE.startZ - 10 - i * (760 / N_WALK) - rnd() * 12));
  for (let i = 0; i < N_BROWSER; i++) items.push(makeStationary(N_WALK + i, 'browser'));
  for (let i = 0; i < N_VENDOR; i++) items.push(makeStationary(N_WALK + N_BROWSER + i, 'vendor'));

  for (let i = 0; i < count; i++) {
    col.setHex(palette[i % palette.length]).multiplyScalar(0.8);
    torso.setColorAt(i, col);
    armL.setColorAt(i, col); armR.setColorAt(i, col);
    col.setHex(bagPalette[i % bagPalette.length]);
    bag.setColorAt(i, col);
    col.setHex(umbPalette[i % umbPalette.length]);
    umbCanopy.setColorAt(i, col);
  }
  torso.instanceColor.needsUpdate = true; armL.instanceColor.needsUpdate = true; armR.instanceColor.needsUpdate = true;
  bag.instanceColor.needsUpdate = true; umbCanopy.instanceColor.needsUpdate = true;
  items.forEach((p, i) => { p.umbrella = i % 7 !== 0; p.index = i; });
  let umbShown = false;

  function respawnWalker(p, playerZ) {
    // 保持行人在玩家前后可见区间：从玩家前方走来或从身后赶上
    const dir = rnd() < 0.5 ? 1 : -1;
    p.dir = dir;
    p.z = dir > 0 ? playerZ - 58 - rnd() * 26 : playerZ + 46 + rnd() * 20;
    p.z = Math.max(ROUTE.endZ + 6, Math.min(ROUTE.startZ + 8, p.z));
    p.x = sideX(p.side);
    p.state = 'walk'; p.stateT = 0;
  }
  function respawnStationary(p, playerZ) {
    // 只在玩家附近 ±90 m 的空位里挪：优先选离玩家 25–85 m 的下一处
    for (let k = 0; k < 6; k++) {
      const sp = spotFor(p.archetype === 'vendor' ? 'vendor' : 'browser');
      const dz = sp.z - playerZ;
      if (Math.abs(dz) > 22 && Math.abs(dz) < 92) { p.x = p.baseX = sp.x; p.z = sp.z; p.side = sp.side; return; }
    }
    const sp = spotFor(p.archetype === 'vendor' ? 'vendor' : 'browser');
    p.x = p.baseX = sp.x; p.z = sp.z; p.side = sp.side;
  }

  function update(dt, playerZ, time, rain = 0) {
    const showUmb = rain > 0.3;
    if (showUmb !== umbShown) { umbShown = showUmb; umbCanopy.visible = showUmb; umbShaft.visible = showUmb; }
    for (let i = 0; i < count; i++) {
      const p = items[i];
      // —— 状态机 ——
      p.stateT += dt;
      if (p.stationary) {
        if (p.stateT > p.lookT) {
          p.lookT = p.stateT + 2.4 + rnd() * 3.4;
          if (p.archetype === 'browser' && p.hasPhone) p.state = p.state === 'browse' ? 'phone' : 'browse';
          p.lookTarget = (p.state === 'phone') ? 0 : (rnd() - 0.5) * 1.5;
        }
        p.lookYaw += (p.lookTarget - p.lookYaw) * Math.min(1, dt * 2.2);
      } else {
        if (p.state === 'walk') {
          p.z += p.dir * p.speed * dt;
          // 停步张望/看手机：按类型概率触发，停 1.6–4.2 s
          if (p.pauseChance > 0 && rnd() < p.pauseChance * dt * 0.22) { p.state = 'pause'; p.stateT = 0; }
        } else if (p.state === 'pause') {
          if (p.stateT > p.pauseDur) { p.state = 'walk'; p.stateT = 0; p.pauseDur = 1.6 + rnd() * 2.6; }
        }
        // 循环：保持在玩家前后 ±90 m 内
        const behind = p.dir > 0 ? p.z > playerZ + 55 : p.z < playerZ - 62;
        if (behind || Math.abs(p.z - playerZ) > 96) respawnWalker(p, playerZ);
      }
      if (p.stationary && Math.abs(p.z - playerZ) > 102) respawnStationary(p, playerZ);

      // —— 姿态 ——
      const moving = p.state === 'walk';
      const walking = !p.stationary && (moving || p.stateT < 0.12);
      const stepPhase = time * (p.stationary ? 1 : p.speed) * 4.2 + p.phase;
      const stride = walking ? Math.sin(stepPhase) : Math.sin(time * 1.1 + p.phase) * 0.08;
      const bob = walking ? Math.abs(Math.cos(stepPhase)) * 0.03 : Math.abs(Math.sin(time * 1.3 + p.phase)) * 0.006;
      const lookYaw = p.stationary ? p.lookYaw : (p.state === 'pause' ? Math.sin(time * 0.9 + p.phase) * 0.5 : 0);
      // 朝向：行走者按 dir；驻足者面向店门/摊位（左列朝 -x，右列朝 +x）
      const ry = p.stationary ? (p.side < 0 ? -Math.PI / 2 : Math.PI / 2) + lookYaw : ((p.dir > 0 ? 0 : Math.PI) + lookYaw);
      const facingZ = Math.cos(ry); // 局部正前方在 +z 方向上的投影
      const yawTilt = p.state === 'phone' || (p.state === 'pause' && p.hasPhone) ? 0.14 : 0;
      // 躯干
      dummy.position.set(p.x, yBase + 0.86 + bob, p.z);
      dummy.rotation.set(p.stoop + yawTilt, ry, p.sway * 0.06 * Math.sin(time * 1.1 + p.phase));
      dummy.scale.set(1, p.height, 1);
      dummy.updateMatrix();
      torso.setMatrixAt(i, dummy.matrix);
      // 头
      dummy.position.set(p.x + Math.sin(ry) * 0.035, yBase + (1.36 - p.stoop * 0.6) * p.height + bob, p.z + facingZ * 0.035);
      dummy.rotation.set(p.stoop * 0.5 + yawTilt * 0.8, ry, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      head.setMatrixAt(i, dummy.matrix);
      // 双腿（前后摆动）
      const sw = stride * 0.42;
      const legSwing = Math.sin(sw) * 0.13;
      dummy.position.set(p.x - Math.cos(ry) * 0.075, yBase + 0.36 + bob * 0.4, p.z - legSwing);
      dummy.rotation.set(sw, ry, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      legL.setMatrixAt(i, dummy.matrix);
      dummy.position.set(p.x + Math.cos(ry) * 0.075, yBase + 0.36 + bob * 0.4, p.z + legSwing);
      dummy.rotation.set(-sw, ry, 0);
      dummy.updateMatrix();
      legR.setMatrixAt(i, dummy.matrix);
      // 双臂：行走时与腿反向摆动；看手机时右臂抬到胸前
      const armSw = sw * 0.62;
      const phoneUp = p.state === 'phone' || (p.state === 'pause' && p.hasPhone);
      const armBob = bob * 0.6;
      dummy.position.set(p.x - Math.cos(ry) * 0.2, yBase + 1.08 + armBob - Math.abs(armSw) * 0.05, p.z + facingZ * (0.03 + Math.sin(armSw) * 0.1));
      dummy.rotation.set(-armSw, ry, 0); dummy.scale.set(1, p.height, 1);
      dummy.updateMatrix();
      armL.setMatrixAt(i, dummy.matrix);
      if (phoneUp) {
        dummy.position.set(p.x + Math.cos(ry) * 0.16 + Math.sin(ry) * 0.16, yBase + 1.12 * p.height + bob, p.z + facingZ * 0.2);
        dummy.rotation.set(-1.15, ry, 0); dummy.scale.set(1, p.height * 0.78, 1);
      } else {
        dummy.position.set(p.x + Math.cos(ry) * 0.2, yBase + 1.08 + armBob - Math.abs(armSw) * 0.05, p.z - facingZ * (0.03 + Math.sin(armSw) * 0.1));
        dummy.rotation.set(armSw, ry, 0); dummy.scale.set(1, p.height, 1);
      }
      dummy.updateMatrix();
      armR.setMatrixAt(i, dummy.matrix);
      // 背包 / 外卖箱（挂在背后）
      if (p.hasBag) {
        dummy.position.set(p.x - Math.sin(ry) * 0.2, yBase + 1.06 * p.height + bob, p.z - facingZ * 0.2);
        dummy.rotation.set(p.stoop * 0.6, ry, 0); dummy.scale.set(1, p.height, 1);
      } else {
        dummy.position.set(0, -10, 0); dummy.rotation.set(0, 0, 0); dummy.scale.set(0.0001, 0.0001, 0.0001);
      }
      dummy.updateMatrix();
      bag.setMatrixAt(i, dummy.matrix);
      // 手机微光（屏幕朝向持机人）
      if (phoneUp) {
        dummy.position.set(p.x + Math.sin(ry) * 0.26 + Math.cos(ry) * 0.14, yBase + 1.3 * p.height + bob - (p.state === 'phone' ? 0.02 : 0), p.z + facingZ * 0.26 - Math.cos(ry) * 0.0);
        dummy.rotation.set(-0.5, ry, 0); dummy.scale.set(1, 1, 1);
      } else {
        dummy.position.set(0, -10, 0); dummy.rotation.set(0, 0, 0); dummy.scale.set(0.0001, 0.0001, 0.0001);
      }
      dummy.updateMatrix();
      phone.setMatrixAt(i, dummy.matrix);
      // 雨伞：随步态轻微晃动；少数没带伞的人（i%7===0）缩放为 0 隐藏
      if (showUmb && p.umbrella) {
        const tiltX = 0.07 * Math.sin(time * 2.2 + p.phase) + p.dir * 0.04;
        const tiltZ = p.sway * 0.08 * Math.sin(time * 1.4 + p.phase);
        dummy.position.set(p.x + 0.1, yBase + 1.7 * p.height + bob, p.z + 0.06 * p.dir);
        dummy.rotation.set(tiltX, ry, tiltZ); dummy.scale.set(1, 1, 1);
        dummy.updateMatrix();
        umbCanopy.setMatrixAt(i, dummy.matrix);
        dummy.position.set(p.x + 0.1, yBase + 1.3 * p.height + bob, p.z + 0.06 * p.dir);
        dummy.rotation.set(tiltX, ry, tiltZ);
        dummy.updateMatrix();
        umbShaft.setMatrixAt(i, dummy.matrix);
      } else {
        dummy.position.set(0, -10, 0); dummy.rotation.set(0, 0, 0); dummy.scale.set(0.0001, 0.0001, 0.0001);
        dummy.updateMatrix();
        umbCanopy.setMatrixAt(i, dummy.matrix);
        umbShaft.setMatrixAt(i, dummy.matrix);
      }
    }
    for (const m of [torso, head, legL, legR, armL, armR, bag, phone]) m.instanceMatrix.needsUpdate = true;
    if (showUmb) { umbCanopy.instanceMatrix.needsUpdate = true; umbShaft.instanceMatrix.needsUpdate = true; }
  }

  function setVisible(v) { for (const m of meshes) m.visible = !!v && ((m !== umbCanopy && m !== umbShaft) || umbShown); }
  function info() {
    const archetypes = {}, states = {};
    for (const p of items) { archetypes[p.archetype] = (archetypes[p.archetype] || 0) + 1; states[p.state] = (states[p.state] || 0) + 1; }
    return {
      umbrellaVisible: umbCanopy.visible, count, drawCalls: meshes.length, archetypes, states,
      items: items.map(p => ({ x: +p.x.toFixed(2), z: +p.z.toFixed(2), dir: p.dir, umbrella: !!p.umbrella, archetype: p.archetype, state: p.state, phone: p.state === 'phone' || (p.state === 'pause' && p.hasPhone) }))
    };
  }
  return { items, update, setVisible, info, meshes };
}