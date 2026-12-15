import * as THREE from 'three';

// 手感参数全部来自 src/params.js（单一数据源，默认值 = 需求 5.3 / 4.3 基准值）。
// 这里不再写死任何手感常量：MAX_SPEED / ACCEL / BRAKE / DRAG / WHEEL_R 都由 params 派生。
const wheelGeo = new THREE.TorusGeometry(0.24, 0.07, 8, 18);
wheelGeo.rotateY(Math.PI / 2);
const hubGeo = new THREE.CylinderGeometry(0.05, 0.05, 0.14, 8);
hubGeo.rotateZ(Math.PI / 2);

function buildScooter({ body = 0x8a8f94, accent = 0x2ec4b6, rider = 0x1f242b, helmet = 0xb9bfc5, withRider = true, wheelR = 0.31 } = {}) {
  const g = new THREE.Group();
  const bodyMat = new THREE.MeshStandardMaterial({ color: body, roughness: 0.42, metalness: 0.35 });
  const darkMat = new THREE.MeshStandardMaterial({ color: 0x14171a, roughness: 0.6, metalness: 0.2 });
  const accentMat = new THREE.MeshStandardMaterial({ color: accent, roughness: 0.4, metalness: 0.3 });
  const riderMat = new THREE.MeshStandardMaterial({ color: rider, roughness: 0.85 });
  const helmetMat = new THREE.MeshStandardMaterial({ color: helmet, roughness: 0.32, metalness: 0.1 });
  const headMat = new THREE.MeshStandardMaterial({ color: 0xfff1d6, emissive: 0xffd9a0, emissiveIntensity: 2.4 });
  const tailMat = new THREE.MeshStandardMaterial({ color: 0x5a1414, emissive: 0xff3b30, emissiveIntensity: 2.2 });

  const wheels = [];
  for (const z of [-0.55, 0.5]) {
    const w = new THREE.Mesh(wheelGeo, darkMat);
    w.position.set(0, wheelR, z);
    w.castShadow = true;
    g.add(w);
    wheels.push(w);
    const hub = new THREE.Mesh(hubGeo, accentMat);
    hub.position.copy(w.position);
    g.add(hub);
  }

  const deck = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.09, 0.8), bodyMat);
  deck.position.set(0, 0.39, 0);
  deck.castShadow = true; g.add(deck);

  const tail = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.28, 0.44), bodyMat);
  tail.position.set(0, 0.52, 0.42); tail.castShadow = true; g.add(tail);

  const seat = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.1, 0.5), darkMat);
  seat.position.set(0, 0.76, 0.3); g.add(seat);

  const column = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.6, 0.1), bodyMat);
  column.position.set(0, 0.64, -0.44); column.rotation.x = -0.16; column.castShadow = true; g.add(column);

  const bar = new THREE.Mesh(new THREE.CylinderGeometry(0.022, 0.022, 0.56, 8), darkMat);
  bar.rotation.z = Math.PI / 2; bar.position.set(0, 0.98, -0.49); g.add(bar);

  const head = new THREE.Mesh(new THREE.SphereGeometry(0.07, 10, 8), headMat);
  head.position.set(0, 0.84, -0.54); g.add(head);

  const tailLight = new THREE.Mesh(new THREE.BoxGeometry(0.16, 0.06, 0.05), tailMat);
  tailLight.position.set(0, 0.52, 0.65); g.add(tailLight);

  if (withRider) {
    for (const sx of [-1, 1]) {
      const leg = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.36, 0.12), riderMat);
      leg.position.set(sx * 0.11, 0.62, 0.0); g.add(leg);
    }
    const torso = new THREE.Mesh(new THREE.CapsuleGeometry(0.16, 0.3, 4, 8), riderMat);
    torso.position.set(0, 1.04, 0.03); torso.rotation.x = 0.26; torso.castShadow = true; g.add(torso);
    for (const sx of [-1, 1]) {
      const arm = new THREE.Mesh(new THREE.CapsuleGeometry(0.05, 0.34, 4, 6), riderMat);
      arm.position.set(sx * 0.16, 1.0, -0.24); arm.rotation.x = 1.05; arm.rotation.z = sx * 0.22; g.add(arm);
    }
    const helm = new THREE.Mesh(new THREE.SphereGeometry(0.14, 12, 10), helmetMat);
    helm.position.set(0, 1.34, -0.04); helm.scale.set(1, 0.95, 1.1); g.add(helm);
  }

  g.userData.wheels = wheels;
  return g;
}

export function createPlayer(scene, params) {
  const v = params.values;
  const d = params.derived;
  const group = buildScooter({ body: 0x9aa4ae, accent: 0x2ec4b6, rider: 0x232a31, helmet: 0xc9ced3, wheelR: v.wheelRadius });
  group.rotation.order = 'YXZ';
  scene.add(group);
  const state = { x: 0, z: 0, heading: 0, speed: 0, battery: v.batteryStart, distance: 0, lean: 0 };

  function update(dt, input) {
    if (input.throttle) state.speed = Math.min(d.maxSpeedMs, state.speed + d.accel * dt);
    else if (input.brake) state.speed = Math.max(0, state.speed - d.brake * dt);
    else state.speed = Math.max(0, state.speed - v.drag * dt);

    const steer = (input.left ? 1 : 0) - (input.right ? 1 : 0);
    const norm = state.speed / d.maxSpeedMs;
    if (state.speed > 0.05) {
      // 转弯半径不低于需求 5.3 的最小转弯半径：半径 = 最小半径 + 系数 × 速度
      const radius = v.minTurnRadius + v.turnRadiusGain * state.speed;
      state.heading += steer * (state.speed / radius) * dt;
    }
    state.x += -Math.sin(state.heading) * state.speed * dt;
    state.z += -Math.cos(state.heading) * state.speed * dt;
    // 原型限定在道路与人行道范围内，不穿进建筑
    state.x = THREE.MathUtils.clamp(state.x, -3.1, 6.7);
    state.distance += state.speed * dt;
    state.battery = Math.max(0, v.batteryStart - state.distance / 100 * v.batteryPer100m);
    // 车身倾角上限 = 需求 5.3 的 18°（原型原为写死 0.34 rad ≈ 19.5°，超出需求）
    state.lean = THREE.MathUtils.damp(state.lean, steer * d.maxLeanRad * norm, 6, dt);

    group.position.set(state.x, 0, state.z);
    group.rotation.set(0, state.heading, state.lean);
    for (const w of group.userData.wheels) w.rotation.x -= state.speed * dt / v.wheelRadius;
  }

  return { group, state, update };
}

export function createTraffic(scene, params, count = 10) {
  const wheelR = params.values.wheelRadius;
  const bodies = [0x8a8f94, 0x5b6570, 0x27406b, 0x7a2e3a, 0x2f5d4a, 0xb59b6d, 0x6b7580, 0x3a4148];
  const accents = [0x2ec4b6, 0xffb020, 0xff8a3d, 0x5fd38d, 0x4da3ff];
  const items = [];
  for (let i = 0; i < count; i++) {
    const grp = buildScooter({
      body: bodies[i % bodies.length],
      accent: accents[i % accents.length],
      rider: 0x1d2228,
      helmet: [0xc9ced3, 0x2c333b, 0xb59b6d][i % 3],
      withRider: true,
      wheelR
    });
    const z = -6 - i * 13;
    // 初始横向位置只随机一次：group.position 与 item.x 必须是同一个值，
    // 否则首帧会把车放在另一个位置上（肉眼是一下跳位）。
    const x = (Math.random() - 0.5) * 1.3;
    grp.position.set(x, 0, z);
    scene.add(grp);
    items.push({ group: grp, wheels: grp.userData.wheels, speed: 3.4 + Math.random() * 3, x, z, phase: Math.random() * Math.PI * 2 });
  }

  function update(dt, player) {
    for (const a of items) {
      const dz = a.z - player.z;
      if (dz < 0 && dz > -10 && Math.abs(a.x - player.x) < 1.3) {
        a.x += (a.x >= player.x ? 1 : -1) * 0.9 * dt;
      }
      a.x = THREE.MathUtils.clamp(a.x, -0.8, 0.8);
      a.z -= a.speed * dt;
      if (a.z < player.z - 70) {
        a.z = player.z + 95;
        a.x = (Math.random() - 0.5) * 1.3;
        a.speed = 3.4 + Math.random() * 3;
      } else if (a.z > player.z + 130) {
        a.z = player.z + 95;
      }
      a.group.position.set(a.x, 0, a.z);
      a.group.rotation.z = Math.sin(performance.now() * 0.001 + a.phase) * 0.02;
      for (const w of a.wheels) w.rotation.x -= a.speed * dt / wheelR;
    }
  }

  return { update, items };
}
