import * as THREE from 'three';
import { ROUTE, SHOP_SPOTS, mulberry32 } from './sim.js';

// 人行道行人（需求 8.1 / 7 章街景生命感）：InstancedMesh 承载全部行人。
// 2026-12-20 生态补强（v2）：14 人 → 32 人，7 种街坊类型。
// 2026-12-20 内容深度补强（v3）：32 人 7 类 → 40 人 10 类，补齐街道上「有身份的人」：
//  - 新增 3 类：kid 放学校服（红领巾 + 小黄帽）、sanitation 环卫工（橙反光背心 + 扫帚，停步扫地）、
//    dogWalker 遛狗人（牵一只小土狗，狗跟着小跑）
//  - 角色细节部件：头发 hair（6 种发色）、帽子/头盔 hat、反光背心 vest、红领巾 scarf、眼睛 eyes、
//    鞋子 shoes（每只脚一只，共 2×count 实例）、宠物狗 dogBody/dogHead/dogTail、扫帚 broom
//  - 全部仍是 InstancedMesh，共享材质与几何；drawCalls 由 10 → 20，行人只做氛围不参与碰撞
export function createPedestrians(scene, { seed = 7788, count = 40 } = {}) {
  const rnd = mulberry32(seed);
  // 2026-12-20 模型精度（审计 P1/P2/P3）：同 20 个 InstancedMesh 内提质——四肢方块→圆角胶囊（同外包尺寸，零 drawCall 增量）、
  // 躯干胶囊/头部球体提分段、头发/帽子提分段；parts 统计口径与实例数不变
  const torsoGeo = new THREE.CapsuleGeometry(0.16, 0.41, 6, 14);
  const headGeo = new THREE.SphereGeometry(0.115, 16, 12);
  const legGeo = new THREE.CapsuleGeometry(0.058, 0.364, 4, 12);
  const legGeo2 = legGeo.clone();
  const armGeo = new THREE.CapsuleGeometry(0.044, 0.352, 4, 10);
  // 肩关节挂点修正（2026-12-23）：把几何原点移到胶囊顶端（肩部），绕肩旋转而不是绕臂中段旋转，摆臂时肩部绝不脱臼
  armGeo.translate(0, -0.22, 0);
  const bagGeo = new THREE.BoxGeometry(0.32, 0.4, 0.2);
  const phoneGeo = new THREE.BoxGeometry(0.075, 0.14, 0.016);
  const hairGeo = new THREE.SphereGeometry(0.123, 12, 8, 0, Math.PI * 2, 0, Math.PI * 0.56);
  const hatGeo = new THREE.CylinderGeometry(0.132, 0.15, 0.085, 16);
  const vestGeo = new THREE.BoxGeometry(0.34, 0.3, 0.26);
  const scarfGeo = new THREE.BoxGeometry(0.2, 0.11, 0.035);
  const eyesGeo = new THREE.BoxGeometry(0.086, 0.017, 0.012);
  const shoeGeo = new THREE.BoxGeometry(0.128, 0.075, 0.23);
  const dogBodyGeo = new THREE.CapsuleGeometry(0.075, 0.24, 4, 10); dogBodyGeo.rotateX(Math.PI / 2);
  const dogHeadGeo = new THREE.SphereGeometry(0.075, 12, 8);
  const dogTailGeo = new THREE.BoxGeometry(0.03, 0.03, 0.17);
  const broomGeo = new THREE.BoxGeometry(0.032, 0.032, 1.35);
  const bodyMat = new THREE.MeshStandardMaterial({ roughness: 0.86, metalness: 0.0, vertexColors: false });
  const headMat = new THREE.MeshStandardMaterial({ color: 0xd8b498, roughness: 0.75 });
  const legMat = new THREE.MeshStandardMaterial({ color: 0x1a1e26, roughness: 0.86 });
  const armMat = new THREE.MeshStandardMaterial({ roughness: 0.86, metalness: 0.0 });
  const bagMat = new THREE.MeshStandardMaterial({ roughness: 0.74, metalness: 0.04 });
  const phoneMat = new THREE.MeshStandardMaterial({ color: 0x1a2430, emissive: 0xa8d8ff, emissiveIntensity: 0.9, roughness: 0.3 });
  const hairMat = new THREE.MeshStandardMaterial({ roughness: 0.82, metalness: 0.0 });
  const hatMat = new THREE.MeshStandardMaterial({ roughness: 0.62, metalness: 0.05 });
  const vestMat = new THREE.MeshStandardMaterial({ roughness: 0.58, metalness: 0.02, emissive: 0xffffff, emissiveIntensity: 0.12 });
  const scarfMat = new THREE.MeshStandardMaterial({ color: 0xd42a1e, roughness: 0.72 });
  const eyesMat = new THREE.MeshStandardMaterial({ color: 0x15120f, roughness: 0.5 });
  const shoeMat = new THREE.MeshStandardMaterial({ roughness: 0.7, metalness: 0.02 });
  const dogMat = new THREE.MeshStandardMaterial({ roughness: 0.85 });
  const broomMat = new THREE.MeshStandardMaterial({ color: 0xb08a4a, roughness: 0.78 });
  const torso = new THREE.InstancedMesh(torsoGeo, bodyMat, count);
  const head = new THREE.InstancedMesh(headGeo, headMat, count);
  const legL = new THREE.InstancedMesh(legGeo, legMat, count);
  const legR = new THREE.InstancedMesh(legGeo2, legMat, count);
  const armL = new THREE.InstancedMesh(armGeo, armMat, count);
  const armR = new THREE.InstancedMesh(armGeo, armMat, count);
  const bag = new THREE.InstancedMesh(bagGeo, bagMat, count);
  const phone = new THREE.InstancedMesh(phoneGeo, phoneMat, count);
  const hair = new THREE.InstancedMesh(hairGeo, hairMat, count);
  const hat = new THREE.InstancedMesh(hatGeo, hatMat, count);
  const vest = new THREE.InstancedMesh(vestGeo, vestMat, count);
  const scarf = new THREE.InstancedMesh(scarfGeo, scarfMat, count);
  const eyes = new THREE.InstancedMesh(eyesGeo, eyesMat, count);
  const shoes = new THREE.InstancedMesh(shoeGeo, shoeMat, count * 2);
  const dogBody = new THREE.InstancedMesh(dogBodyGeo, dogMat, count);
  const dogHead = new THREE.InstancedMesh(dogHeadGeo, dogMat, count);
  const dogTail = new THREE.InstancedMesh(dogTailGeo, dogMat, count);
  const broom = new THREE.InstancedMesh(broomGeo, broomMat, count);
  // 雨天雨伞（8 边形伞面 + 细伞杆各 1 个 InstancedMesh）：深圳暴雨街头最常见的风景线
  const umbCanopyGeo = new THREE.ConeGeometry(0.62, 0.24, 12, 1, true);
  const umbShaftGeo = new THREE.CylinderGeometry(0.013, 0.013, 0.82, 6);
  const umbCanopyMat = new THREE.MeshStandardMaterial({ roughness: 0.5, metalness: 0.08, side: THREE.DoubleSide, transparent: true, opacity: 0.86 });
  const umbShaftMat = new THREE.MeshStandardMaterial({ color: 0x9aa1ad, roughness: 0.4, metalness: 0.7 });
  const umbCanopy = new THREE.InstancedMesh(umbCanopyGeo, umbCanopyMat, count);
  const umbShaft = new THREE.InstancedMesh(umbShaftGeo, umbShaftMat, count);
  const meshes = [torso, head, legL, legR, armL, armR, bag, phone, hair, hat, vest, scarf, eyes, shoes, dogBody, dogHead, dogTail, broom, umbCanopy, umbShaft];
  torso.castShadow = true; head.castShadow = true;
  for (const m of meshes) { m.frustumCulled = false; m.instanceMatrix.setUsage(THREE.DynamicDrawUsage); scene.add(m); }
  umbCanopy.visible = false; umbShaft.visible = false;
  const umbPalette = [0x1c2f45, 0x202226, 0xd6a41e, 0x7f93a4, 0x7a2f2b, 0x2c4d46, 0x4d3a68];
  const palette = [0x2b3a4e, 0x522b33, 0x2c4a44, 0x6c5a3a, 0x3d3459, 0x8b8f96, 0x1e242c, 0x7a3d2a, 0x3f5a6e, 0x5a4a3a, 0x2e4d5a, 0x6a2f3a];
  const bagPalette = [0xc7921c, 0x1c4f96, 0xb04a1c, 0x2a3038, 0x3d4a5a, 0x5a3a2a];
  const hairPalette = [0x14110f, 0x1d1714, 0x2a1c14, 0x3b2a1e, 0x14110f, 0x6a6058, 0x4a3222, 0x1d1714];
  const shoePalette = [0x1c1c1e, 0xe6e2d8, 0x2a2f38, 0x5a3a2a, 0x14161a];
  const dogPalette = [0x8a5a2c, 0x2b2520, 0xd8c8a8, 0x6a4a30, 0xc89a5a];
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

  // 8 类行走者循环排布，保证 40 人里每一类都出现 ≥3 次（kid 校服 / sanitation 环卫 / dogWalker 遛狗）
  const WALK_KINDS = ['commuter', 'student', 'phone', 'courier', 'elder', 'kid', 'sanitation', 'dogWalker', 'commuter', 'student', 'phone', 'courier', 'kid', 'elder', 'dogWalker', 'sanitation'];
  const SPECS = {
    commuter: { speed: [1.12, 1.5], height: [0.94, 1.04], bag: false, phone: false, stoop: 0.06, pauseChance: 0.10 },
    phone: { speed: [0.8, 1.08], height: [0.92, 1.02], bag: false, phone: true, stoop: 0.1, pauseChance: 0.55 },
    courier: { speed: [1.5, 1.92], height: [0.94, 1.03], bag: true, phone: false, stoop: 0.1, pauseChance: 0.12, hat: 'helmet', vest: 0xffd23a },
    student: { speed: [1.16, 1.46], height: [0.84, 0.94], bag: true, phone: false, stoop: 0.05, pauseChance: 0.22 },
    elder: { speed: [0.62, 0.88], height: [0.88, 0.97], bag: false, phone: false, stoop: 0.17, pauseChance: 0.3 },
    kid: { speed: [1.0, 1.32], height: [0.68, 0.79], bag: false, phone: false, stoop: 0.02, pauseChance: 0.26, scarf: true, hat: 'bucket' },
    sanitation: { speed: [0.5, 0.76], height: [0.9, 0.98], bag: false, phone: false, stoop: 0.22, pauseChance: 0.5, hat: 'cap', vest: 0xff6a1a, broom: true },
    dogWalker: { speed: [0.85, 1.15], height: [0.92, 1.03], bag: false, phone: false, stoop: 0.06, pauseChance: 0.3, dog: true }
  };
  function makeWalker(i, z) {
    const archetype = WALK_KINDS[i % WALK_KINDS.length];
    const side = i % 2 === 0 ? -1 : 1;
    const dir = rnd() < 0.5 ? 1 : -1;
    const spec = SPECS[archetype];
    return {
      i, archetype, side, dir, stationary: false, state: 'walk', stateT: 0,
      x: sideX(side), baseX: 0, z, speed: spec.speed[0] + rnd() * (spec.speed[1] - spec.speed[0]),
      phase: rnd() * Math.PI * 2, height: spec.height[0] + rnd() * (spec.height[1] - spec.height[0]),
      sway: rnd() * 0.4, hasBag: spec.bag, hasPhone: spec.phone, stoop: spec.stoop,
      pauseChance: spec.pauseChance, pauseDur: 1.6 + rnd() * 2.6, lookYaw: 0, lookTarget: 0, lookT: rnd() * 2,
      hat: spec.hat || null, vest: spec.vest || null, scarf: !!spec.scarf, broom: !!spec.broom, dog: !!spec.dog,
      dogSlot: i, dogSide: rnd() < 0.5 ? -1 : 1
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
      pauseChance: 0, pauseDur: 0, lookYaw: 0, lookTarget: 0, lookT: rnd() * 2,
      hat: kind === 'vendor' && rnd() < 0.5 ? 'cap' : null, vest: kind === 'vendor' && rnd() < 0.3 ? 0xff6a1a : null,
      scarf: false, broom: false, dog: false, dogSlot: -1, dogSide: 1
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
    const p = items[i];
    col.setHex(palette[i % palette.length]).multiplyScalar(0.8);
    torso.setColorAt(i, col);
    armL.setColorAt(i, col); armR.setColorAt(i, col);
    col.setHex(bagPalette[i % bagPalette.length]);
    bag.setColorAt(i, col);
    col.setHex(umbPalette[i % umbPalette.length]);
    umbCanopy.setColorAt(i, col);
    col.setHex(p.archetype === 'elder' ? 0xb8b2a8 : hairPalette[i % hairPalette.length]);
    hair.setColorAt(i, col);
    if (p.hat === 'helmet') col.setHex(0xf2c21a);
    else if (p.hat === 'cap') col.setHex(0xd8581c);
    else if (p.hat === 'bucket') col.setHex(0xf6c81c);
    else col.setHex(0x2a3038);
    hat.setColorAt(i, col);
    if (p.vest) col.setHex(p.vest); else col.setHex(0x333a44);
    vest.setColorAt(i, col);
    if (p.broom) col.setHex(0xb08a4a); else col.setHex(0xcccccc);
    broom.setColorAt(i, col);
    col.setHex(p.archetype === 'kid' ? 0xe8e4dc : (p.archetype === 'sanitation' ? 0x23262a : shoePalette[i % shoePalette.length]));
    shoes.setColorAt(i * 2, col); shoes.setColorAt(i * 2 + 1, col);
    col.setHex(dogPalette[(p.dogSlot >= 0 ? p.dogSlot : i) % dogPalette.length]);
    dogBody.setColorAt(i, col); dogHead.setColorAt(i, col); dogTail.setColorAt(i, col);
  }
  torso.instanceColor.needsUpdate = true; armL.instanceColor.needsUpdate = true; armR.instanceColor.needsUpdate = true;
  bag.instanceColor.needsUpdate = true; umbCanopy.instanceColor.needsUpdate = true;
  hair.instanceColor.needsUpdate = true; hat.instanceColor.needsUpdate = true; vest.instanceColor.needsUpdate = true;
  broom.instanceColor.needsUpdate = true; shoes.instanceColor.needsUpdate = true;
  dogBody.instanceColor.needsUpdate = true; dogHead.instanceColor.needsUpdate = true; dogTail.instanceColor.needsUpdate = true;
  items.forEach((p, i) => { p.umbrella = i % 7 !== 0; p.index = i; });
  let umbShown = false;
  const HIDE = (mesh, idx) => {
    dummy.position.set(0, -10, 0); dummy.rotation.set(0, 0, 0); dummy.scale.set(0.0001, 0.0001, 0.0001);
    dummy.updateMatrix(); mesh.setMatrixAt(idx, dummy.matrix);
  };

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
      const sweeping = p.broom && p.state === 'pause' && p.stateT > 0.25; // 环卫工停步 → 挥扫帚
      const lookYaw = p.stationary ? p.lookYaw : (p.state === 'pause' ? Math.sin(time * 0.9 + p.phase) * (sweeping ? 0.28 : 0.5) : 0);
      // 朝向：行走者按 dir；驻足者面向店门/摊位（左列朝 -x，右列朝 +x）
      const ry = p.stationary ? (p.side < 0 ? -Math.PI / 2 : Math.PI / 2) + lookYaw : ((p.dir > 0 ? 0 : Math.PI) + lookYaw);
      const sinRy = Math.sin(ry), cosRy = Math.cos(ry);
      const facingZ = cosRy; // 局部正前方在 +z 方向上的投影
      const yawTilt = p.state === 'phone' || (p.state === 'pause' && p.hasPhone) ? 0.14 : 0;
      const stoopNow = p.stoop + (sweeping ? 0.16 : 0) + (p.state === 'phone' ? 0.04 : 0);
      // 躯干
      dummy.position.set(p.x, yBase + 0.86 + bob, p.z);
      dummy.rotation.set(stoopNow + yawTilt, ry, p.sway * 0.06 * Math.sin(time * 1.1 + p.phase));
      dummy.scale.set(1, p.height, 1);
      dummy.updateMatrix();
      torso.setMatrixAt(i, dummy.matrix);
      // 头
      const headX = p.x + sinRy * 0.035, headY = yBase + (1.36 - p.stoop * 0.6) * p.height + bob, headZ = p.z + facingZ * 0.035;
      dummy.position.set(headX, headY, headZ);
      dummy.rotation.set(p.stoop * 0.5 + yawTilt * 0.8, ry, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      head.setMatrixAt(i, dummy.matrix);
      // 头发（半球场盖在头顶后侧，统一随头转）
      dummy.position.set(headX - sinRy * 0.012, headY + 0.022, headZ - facingZ * 0.012);
      dummy.rotation.set((p.stoop * 0.5 + yawTilt * 0.8) + 0.1, ry, 0);
      dummy.scale.set(p.height * 0.96 + 0.04, 1.02, p.height * 0.96 + 0.04);
      dummy.updateMatrix();
      hair.setMatrixAt(i, dummy.matrix);
      // 眼睛（脸前一条深色眼线，随头部朝向；低头看手机时下移）
      dummy.position.set(headX + sinRy * 0.112, headY + 0.012 - yawTilt * 0.05, headZ + facingZ * 0.112);
      dummy.rotation.set(yawTilt * 0.8, ry, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      eyes.setMatrixAt(i, dummy.matrix);
      // 帽子 / 头盔（按类型：外卖头盔 / 环卫橙帽 / 校服小黄帽 / 摊主便帽）
      if (p.hat) {
        const hs = p.hat === 'helmet' ? 1.16 : (p.hat === 'bucket' ? 1.02 : 1.0);
        dummy.position.set(headX, headY + 0.075, headZ);
        dummy.rotation.set(0.04, ry, 0); dummy.scale.set(hs, p.hat === 'helmet' ? 1.15 : 1, hs * (p.hat === 'helmet' ? 1.25 : 1));
        dummy.updateMatrix();
        hat.setMatrixAt(i, dummy.matrix);
      } else HIDE(hat, i);
      // 反光背心（环卫橙 / 外卖黄 / 特别勤快的摊主）
      if (p.vest) {
        dummy.position.set(p.x, yBase + 0.9 * p.height + bob * p.height, p.z);
        dummy.rotation.set(stoopNow + yawTilt, ry, p.sway * 0.06 * Math.sin(time * 1.1 + p.phase));
        dummy.scale.set(1, p.height, 1);
        dummy.updateMatrix();
        vest.setMatrixAt(i, dummy.matrix);
      } else HIDE(vest, i);
      // 红领巾（小学生胸前，随步态轻微晃）
      if (p.scarf) {
        dummy.position.set(p.x + sinRy * 0.155, yBase + 1.17 * p.height + bob, p.z + facingZ * 0.155);
        dummy.rotation.set(stoopNow + 0.22, ry, 0); dummy.scale.set(1, 1, 1);
        dummy.updateMatrix();
        scarf.setMatrixAt(i, dummy.matrix);
      } else HIDE(scarf, i);
      // 双腿（前后摆动）
      const sw = stride * 0.42;
      const legSwing = Math.sin(sw) * 0.13;
      dummy.position.set(p.x - cosRy * 0.075, yBase + 0.36 + bob * 0.4, p.z - legSwing);
      dummy.rotation.set(sw, ry, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      legL.setMatrixAt(i, dummy.matrix);
      dummy.position.set(p.x + cosRy * 0.075, yBase + 0.36 + bob * 0.4, p.z + legSwing);
      dummy.rotation.set(-sw, ry, 0);
      dummy.updateMatrix();
      legR.setMatrixAt(i, dummy.matrix);
      // 鞋子（每只脚一只实例；抬起的那只略前伸）
      dummy.position.set(p.x - cosRy * 0.075, yBase + 0.042 + Math.max(0, Math.abs(legSwing) * 0.25) + bob * 0.4, p.z - legSwing + facingZ * 0.035);
      dummy.rotation.set(sw * 0.35, ry, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      shoes.setMatrixAt(i * 2, dummy.matrix);
      dummy.position.set(p.x + cosRy * 0.075, yBase + 0.042 + Math.max(0, Math.abs(legSwing) * 0.25) + bob * 0.4, p.z + legSwing + facingZ * 0.035);
      dummy.rotation.set(-sw * 0.35, ry, 0);
      dummy.updateMatrix();
      shoes.setMatrixAt(i * 2 + 1, dummy.matrix);
      // 双臂：行走时与腿反向摆动；看手机时右臂抬到胸前；扫地时双臂前伸左右摆
      const armSw = sw * 0.62;
      const phoneUp = p.state === 'phone' || (p.state === 'pause' && p.hasPhone);
      const armBob = bob * 0.6;
      const sweepA = sweeping ? Math.sin(time * 5.2 + p.phase) * 0.42 : 0;
      // 肩锚点嵌在躯干肩弧内（躯干中心 yBase+0.86*h、肩半径 0.16，肩点取 0.155 横向、1.16 高度），臂端始终留在肩内
      const shY = yBase + (1.16 - p.stoop * 0.35) * p.height + bob;
      const shDX = cosRy * 0.155, shDZ = facingZ * 0.02;
      dummy.position.set(p.x - shDX, shY, p.z - shDZ);
      dummy.rotation.set(sweeping ? -0.65 + sweepA : -armSw, ry, 0); dummy.scale.set(1, p.height, 1);
      dummy.updateMatrix();
      armL.setMatrixAt(i, dummy.matrix);
      if (phoneUp) {
        // 看手机时右臂绕右肩关节前抬（底端向胸前摆起），上端保持嵌在右肩
        dummy.position.set(p.x + shDX * 1.02, shY, p.z + shDZ * 0.5);
        dummy.rotation.set(-1.05, ry, 0); dummy.scale.set(1, p.height * 0.9, 1);
      } else if (sweeping) {
        dummy.position.set(p.x + shDX, shY, p.z + shDZ);
        dummy.rotation.set(-0.65 - sweepA, ry, 0); dummy.scale.set(1, p.height, 1);
      } else {
        dummy.position.set(p.x + shDX, shY, p.z + shDZ);
        dummy.rotation.set(armSw, ry, 0); dummy.scale.set(1, p.height, 1);
      }
      dummy.updateMatrix();
      armR.setMatrixAt(i, dummy.matrix);
      // 扫帚（环卫工专属：斜握在身前；扫地时随手臂左右扫）
      if (p.broom) {
        dummy.position.set(p.x + sinRy * 0.34 + cosRy * (0.16 + sweepA * 0.28), yBase + 0.56 + bob, p.z + facingZ * 0.34 - sinRy * (0.16 + sweepA * 0.28));
        dummy.rotation.set(1.05 + sweepA * 0.6, ry, 0.12 + sweepA * 0.35); dummy.scale.set(1, 1, 1);
        dummy.updateMatrix();
        broom.setMatrixAt(i, dummy.matrix);
      } else HIDE(broom, i);
      // 背包 / 外卖箱（挂在背后）
      if (p.hasBag) {
        dummy.position.set(p.x - sinRy * 0.2, yBase + 1.06 * p.height + bob, p.z - facingZ * 0.2);
        dummy.rotation.set(p.stoop * 0.6, ry, 0); dummy.scale.set(1, p.height, 1);
      } else HIDE(bag, i);
      // 手机微光（屏幕朝向持机人）
      if (phoneUp) {
        dummy.position.set(p.x + sinRy * 0.26 + cosRy * 0.14, yBase + 1.3 * p.height + bob - (p.state === 'phone' ? 0.02 : 0), p.z + facingZ * 0.26 - cosRy * 0.0);
        dummy.rotation.set(-0.5, ry, 0); dummy.scale.set(1, 1, 1);
      } else HIDE(phone, i);
      // 宠物狗（遛狗人前方 0.8 m 小跑：身体 / 头 / 尾巴；停步时狗原地嗅地摇尾）
      if (p.dog) {
        const trot = walking ? Math.sin(stepPhase * 1.55) : 0;
        const dogFwd = 0.82 + trot * 0.07;
        const dogX = p.x + sinRy * dogFwd + cosRy * 0.2 * p.dogSide;
        const dogZ = p.z + facingZ * dogFwd - sinRy * 0.2 * p.dogSide;
        const dogBob = walking ? Math.abs(Math.sin(stepPhase * 1.55 + 0.4)) * 0.035 : Math.abs(Math.sin(time * 1.2 + p.phase)) * 0.008;
        const dogY = yBase + 0.3 + dogBob;
        const dogRy = ry + (walking ? Math.sin(stepPhase * 0.7) * 0.08 : Math.sin(time * 0.8 + p.phase) * 0.35); // 走直线、停步左右张望
        dummy.position.set(dogX, dogY, dogZ);
        dummy.rotation.set(0, dogRy, 0); dummy.scale.set(1, 1, 1);
        dummy.updateMatrix();
        dogBody.setMatrixAt(i, dummy.matrix);
        const dsin = Math.sin(dogRy), dcos = Math.cos(dogRy);
        dummy.position.set(dogX + dsin * 0.22, dogY + 0.07 + (walking ? 0 : Math.sin(time * 2.2 + p.phase) * 0.01), dogZ + dcos * 0.22);
        dummy.rotation.set(walking ? 0.12 : 0.3 + Math.sin(time * 1.6 + p.phase) * 0.15, dogRy, 0); dummy.scale.set(1, 0.92, 1.05);
        dummy.updateMatrix();
        dogHead.setMatrixAt(i, dummy.matrix);
        dummy.position.set(dogX - dsin * 0.25, dogY + 0.09 + Math.sin(time * (walking ? 8.5 : 5.0) + p.phase) * 0.03, dogZ - dcos * 0.25);
        dummy.rotation.set(-0.55, dogRy + Math.sin(time * (walking ? 7 : 4) + p.phase) * 0.35, 0); dummy.scale.set(1, 1, 1);
        dummy.updateMatrix();
        dogTail.setMatrixAt(i, dummy.matrix);
      } else { HIDE(dogBody, i); HIDE(dogHead, i); HIDE(dogTail, i); }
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
        HIDE(umbCanopy, i);
        HIDE(umbShaft, i);
      }
    }
    for (const m of [torso, head, legL, legR, armL, armR, bag, phone, hair, hat, vest, scarf, eyes, shoes, dogBody, dogHead, dogTail, broom]) m.instanceMatrix.needsUpdate = true;
    if (showUmb) { umbCanopy.instanceMatrix.needsUpdate = true; umbShaft.instanceMatrix.needsUpdate = true; }
  }

  function setVisible(v) { for (const m of meshes) m.visible = !!v && ((m !== umbCanopy && m !== umbShaft) || umbShown); }
  function info() {
    const archetypes = {}, states = {};
    for (const p of items) { archetypes[p.archetype] = (archetypes[p.archetype] || 0) + 1; states[p.state] = (states[p.state] || 0) + 1; }
    return {
      umbrellaVisible: umbCanopy.visible, count, drawCalls: meshes.length, archetypes, states,
      // 2026-12-20 模型精度：几何细化版本（四肢改圆角胶囊、躯干/头/发/帽/伞提分段；实例数与 drawCalls 不变）
      detail: { version: 'v3.1', limbs: 'capsule', torso: [6, 14], head: [16, 12], leg: [4, 12], arm: [4, 10] },
      parts: { hair: true, hat: items.filter(p => p.hat).length, vest: items.filter(p => p.vest).length, scarf: items.filter(p => p.scarf).length, shoes: count * 2, dogs: items.filter(p => p.dog).length, brooms: items.filter(p => p.broom).length },
      items: items.map(p => ({ x: +p.x.toFixed(2), z: +p.z.toFixed(2), dir: p.dir, umbrella: !!p.umbrella, archetype: p.archetype, state: p.state, phone: p.state === 'phone' || (p.state === 'pause' && p.hasPhone), dog: !!p.dog }))
    };
  }
  return { items, update, setVisible, info, meshes };
}