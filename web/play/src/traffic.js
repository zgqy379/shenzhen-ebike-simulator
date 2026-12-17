import * as THREE from 'three';
import { ROUTE, mulberry32 } from './sim.js';

// 轻量 AI 车流：外卖骑手 / 普通电动车（需求 8.1：15–25 km/h 守规矩为主，25–45 km/h 外卖骑手穿插）。
// 几何体共享、材质共享，控制 draw call 增量。
export function createTraffic(scene, { seed = 4242, count = 7, model = null } = {}) {
  const rnd = mulberry32(seed);
  const bodies = [0x2e3d4b, 0x6b2430, 0x2b5a50, 0x8a8f94, 0x3a4a66, 0x7a6237, 0x2a2e34];
  const geo = {
    body: new THREE.BoxGeometry(0.36, 0.3, 1.18),
    deck: new THREE.BoxGeometry(0.3, 0.08, 0.5),
    column: new THREE.BoxGeometry(0.09, 0.56, 0.1),
    seat: new THREE.BoxGeometry(0.3, 0.08, 0.5),
    wheel: new THREE.CylinderGeometry(0.24, 0.24, 0.09, 10),
    torso: new THREE.CapsuleGeometry(0.15, 0.28, 3, 8),
    head: new THREE.SphereGeometry(0.135, 10, 8),
    tail: new THREE.BoxGeometry(0.15, 0.05, 0.04),
    crate: new THREE.BoxGeometry(0.36, 0.3, 0.34)
  };
  geo.wheel.rotateZ(Math.PI / 2);
  const darkMat = new THREE.MeshStandardMaterial({ color: 0x0b0d10, roughness: 0.78, metalness: 0.15 });
  const jacketMat = new THREE.MeshStandardMaterial({ color: 0x1b2530, roughness: 0.82 });
  const helmetMat = new THREE.MeshStandardMaterial({ color: 0x2a3440, roughness: 0.35, metalness: 0.15 });
  const tailMat = new THREE.MeshStandardMaterial({ color: 0x400a08, emissive: 0xff2a18, emissiveIntensity: 2.2, roughness: 0.3 });
  const crateMat = new THREE.MeshStandardMaterial({ color: 0xb98a2c, roughness: 0.7, metalness: 0.1 });

  const items = [];
  function makeBike(i) {
    const g = new THREE.Group();
    if (model) {
      // 图生3D 骑手+电鸡 GLB（SF3D rider_scooter，已归一化到 1.72 m 高、底对齐 y=0）
      const c = model.clone(true);
      c.rotation.y = Math.PI;
      c.traverse((o) => { if (o.isMesh) { o.castShadow = true; o.receiveShadow = true; } });
      g.add(c);
      const tail = new THREE.Mesh(geo.tail, tailMat); tail.position.set(0, 0.62, 0.7); g.add(tail);
      g.userData = { wheels: [] };
      scene.add(g);
      return g;
    }
    const bodyMat = new THREE.MeshStandardMaterial({ color: bodies[i % bodies.length], roughness: 0.34, metalness: 0.5, envMapIntensity: 1.2 });
    const body = new THREE.Mesh(geo.body, bodyMat); body.position.set(0, 0.56, 0.06); body.castShadow = true; g.add(body);
    const col = new THREE.Mesh(geo.column, bodyMat); col.position.set(0, 0.78, -0.42); col.rotation.x = -0.16; g.add(col);
    const seat = new THREE.Mesh(geo.seat, darkMat); seat.position.set(0, 0.76, 0.28); g.add(seat);
    for (const z of [-0.5, 0.46]) {
      const w = new THREE.Mesh(geo.wheel, darkMat); w.position.set(0, 0.24, z); g.add(w);
    }
    const torso = new THREE.Mesh(geo.torso, jacketMat); torso.position.set(0, 1.08, 0.08); torso.rotation.x = 0.26; torso.castShadow = true; g.add(torso);
    const head = new THREE.Mesh(geo.head, helmetMat); head.position.set(0, 1.42, -0.02); g.add(head);
    const tail = new THREE.Mesh(geo.tail, tailMat); tail.position.set(0, 0.58, 0.72); g.add(tail);
    if (i % 2 === 0) { // 外卖箱
      const crate = new THREE.Mesh(geo.crate, crateMat); crate.position.set(0, 0.98, 0.58); g.add(crate);
    }
    g.userData = { wheels: g.children.filter(c => c.geometry === geo.wheel) };
    scene.add(g);
    return g;
  }

  function place(a, z) {
    // 车道分布：多数在非机动车道（x -7.9..-5.9），少数在机动车道（x 0.5..4.5）
    a.lane = rnd() < 0.32 ? 1 : 0;
    a.x = a.lane === 0 ? -7.8 + rnd() * 1.7 : 0.4 + rnd() * 4.2;
    a.laneX = a.x;
    a.z = z;
    // 外卖骑手偏快（需求 8.1：25–45 km/h，但为可玩性在 demo 中取 4.5–7.5 m/s），普通 3.2–5.2 m/s
    a.delivery = a.lane === 0 && rnd() < 0.45;
    a.speed = a.delivery ? 4.8 + rnd() * 2.6 : 3.3 + rnd() * 1.9;
    a.phase = rnd() * Math.PI * 2;
    a.group.position.set(a.x, 0, a.z);
  }

  for (let i = 0; i < count; i++) {
    const group = makeBike(i);
    const a = { group, wheels: group.userData.wheels };
    place(a, ROUTE.startZ - 13 - i * 14 - rnd() * 6);
    items.push(a);
  }

  let t = 0;
  function update(dt, player) {
    t += dt;
    const narrowAlley = player.z < -655; // S5 城中村深巷：只保留非机动车道里的车，机动车道车在巷内不出现
    for (const a of items) {
      if (narrowAlley && a.lane === 1) { a.group.visible = false; continue; }
      a.group.visible = true;
      a.z -= a.speed * dt;
      // 玩家前方同车道时轻微横向避让（需求 8.2 避让）
      const dz = a.z - player.z;
      if (a.lane === 0 && dz < 0 && dz > -9 && Math.abs(a.x - player.x) < 1.1) {
        a.x += (a.x >= player.x ? 1 : -1) * 0.7 * dt;
        a.x = Math.max(-8.0, Math.min(-5.9, a.x));
      } else {
        a.x += (a.laneX - a.x) * (1 - Math.exp(-0.8 * dt));
      }
      // 循环：始终在玩家前方再生（适配 800 m 长路线）
      if (a.z < player.z - 85 || a.z < ROUTE.endZ + 4) {
        a.z = player.z - 22 - rnd() * 48;
        if (a.z > ROUTE.startZ - 2) a.z = ROUTE.startZ - 12 - rnd() * 20;
        a.lane = rnd() < 0.32 ? 1 : 0;
        a.laneX = a.lane === 0 ? -7.8 + rnd() * 1.7 : 0.4 + rnd() * 4.2;
        a.x = a.laneX;
        a.speed = a.delivery ? 4.8 + rnd() * 2.6 : 3.3 + rnd() * 1.9;
      }
      if (a.z < player.z - 85) a.z = player.z - 30;
      if (a.z > player.z + 30) a.z = Math.max(ROUTE.endZ + 10, player.z - 20 - rnd() * 40);
      a.group.position.set(a.x, 0, a.z);
      a.group.rotation.y = 0.02 * Math.sin(t * 1.3 + a.phase);
      a.group.rotation.z = 0.015 * Math.sin(t * 2.1 + a.phase);
      for (const w of a.wheels) w.rotation.x -= (a.speed * dt) / 0.24;
    }
  }

  function setVisible(v) { for (const a of items) a.group.visible = !!v; }
  return { items, update, setVisible };
}