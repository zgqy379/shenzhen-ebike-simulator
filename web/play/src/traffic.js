import * as THREE from 'three';
import { ROUTE, mulberry32 } from './sim.js';

// 轻量 AI 车流：外卖骑手 / 普通电动车（需求 8.1：15–25 km/h 守规矩为主，25–45 km/h 外卖骑手穿插）。
// 几何体共享、材质共享，控制 draw call 增量。
// 2026-12-19 录屏审查 W-04 / W-09 修复：
//  1) 旧兜底骑手只是「深色胶囊躯干 + 深色球头 + 深蓝车壳」，远看是无细节的黑色胶囊，跟在主角旁边还会被误认成「不明深蓝球体」；
//     现改为可读的程序化骑手：头盔（带面罩/尾条）+ 分色外套（外卖骑手为黄/蓝/橙马甲 + 反光条）+ 双臂握把 + 双腿踏在踏板上 + 鞋子，车头加灯罩、转向灯、挡泥板与外卖箱盖条。
//  2) 同车道会车/超车时，AI 以 1.6 m/s 横移绕开主角（旧值 0.7 m/s 并仅在前方 9 m 内生效，后方来车会直接穿过主角）。
export function createTraffic(scene, { seed = 4242, count = 7, model = null } = {}) {
  const rnd = mulberry32(seed);
  const bodies = [0x3a4c5e, 0x7a2c38, 0x2f6a5e, 0x9aa0a6, 0x44567a, 0x8a7040, 0x343a42];
  // 2026-12-19 W-04 二轮：首版骑手配色在白天强光下过于玩具化（亮黄球头 + 亮紫外套，像气球人）→ 整体去饱和、压暗；
  // 头盔不再用与外套同色的亮黄，改为白/黑/灰/暗红/深蓝这类真实头盔色
  const jacketsDelivery = [0xc08a1c, 0x1c4f96, 0xb04a1c];
  const jacketsPlain = [0x44546a, 0x64403f, 0x3a5a50, 0x5e6470, 0x4c4566, 0x6f5a46];
  const helmets = [0xc9cacd, 0x24272d, 0x7e838a, 0x7e2a24, 0x2a548c];
  const geo = {
    body: new THREE.BoxGeometry(0.36, 0.3, 1.18),
    deck: new THREE.BoxGeometry(0.3, 0.08, 0.5),
    column: new THREE.BoxGeometry(0.09, 0.56, 0.1),
    seat: new THREE.BoxGeometry(0.3, 0.08, 0.5),
    wheel: new THREE.CylinderGeometry(0.24, 0.24, 0.09, 10),
    torso: new THREE.CapsuleGeometry(0.155, 0.3, 3, 10),
    head: new THREE.SphereGeometry(0.145, 12, 10),
    // 2026-12-19 W-04 二轮：加大头盔沿（短圆柱帽檐/后沿），正面看是全盔，背面看也不再是一颗光球
    headRim: new THREE.CylinderGeometry(0.152, 0.158, 0.045, 12),
    tail: new THREE.BoxGeometry(0.15, 0.05, 0.04),
    crate: new THREE.BoxGeometry(0.38, 0.34, 0.38),
    crateLid: new THREE.BoxGeometry(0.4, 0.05, 0.4),
    bar: new THREE.BoxGeometry(0.52, 0.045, 0.045),
    shield: new THREE.BoxGeometry(0.42, 0.52, 0.07),
    lamp: new THREE.BoxGeometry(0.14, 0.09, 0.04),
    arm: new THREE.CylinderGeometry(0.048, 0.044, 0.44, 7),
    thigh: new THREE.CylinderGeometry(0.075, 0.065, 0.36, 7),
    shin: new THREE.CylinderGeometry(0.06, 0.05, 0.36, 7),
    shoe: new THREE.BoxGeometry(0.095, 0.07, 0.24),
    visor: new THREE.BoxGeometry(0.21, 0.075, 0.03),
    stripe: new THREE.BoxGeometry(0.26, 0.055, 0.31),
    fender: new THREE.CylinderGeometry(0.27, 0.27, 0.1, 10, 1, true, 0, Math.PI),
    plate: new THREE.BoxGeometry(0.2, 0.11, 0.02)
  };
  geo.wheel.rotateZ(Math.PI / 2);
  geo.fender.rotateZ(Math.PI / 2); geo.fender.rotateX(Math.PI);
  const darkMat = new THREE.MeshStandardMaterial({ color: 0x15181c, roughness: 0.8, metalness: 0.12 });
  const tyreMat = new THREE.MeshStandardMaterial({ color: 0x0d0f11, roughness: 0.92 });
  const tailMat = new THREE.MeshStandardMaterial({ color: 0x400a08, emissive: 0xff2a18, emissiveIntensity: 2.2, roughness: 0.3 });
  const lampMat = new THREE.MeshStandardMaterial({ color: 0x2a2a26, emissive: 0xfff0c8, emissiveIntensity: 1.5, roughness: 0.25 });
  const plateMat = new THREE.MeshStandardMaterial({ color: 0xe9e9e2, roughness: 0.6 });
  const visorMat = new THREE.MeshStandardMaterial({ color: 0x10161d, roughness: 0.12, metalness: 0.35 });
  const crateMat = new THREE.MeshStandardMaterial({ color: 0xc7921c, roughness: 0.7, metalness: 0.06 });
  const crateLidMat = new THREE.MeshStandardMaterial({ color: 0x22262c, roughness: 0.7 });
  const stripeMat = new THREE.MeshStandardMaterial({ color: 0xd8dde2, emissive: 0x8a939c, emissiveIntensity: 0.45, roughness: 0.4 });
  const jacketMats = new Map(), helmetMats = new Map(), pantsMats = new Map(), bodyMats = new Map();
  const cached = (map, hex, extra = {}) => { if (!map.has(hex)) map.set(hex, new THREE.MeshStandardMaterial({ color: hex, roughness: 0.82, ...extra })); return map.get(hex); };

  const items = [];
  function makeBike(i, delivery) {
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
    const bodyMat = cached(bodyMats, bodies[i % bodies.length], { roughness: 0.34, metalness: 0.45, envMapIntensity: 1.2 });
    const jacketHex = delivery ? jacketsDelivery[i % jacketsDelivery.length] : jacketsPlain[(i * 3 + 1) % jacketsPlain.length];
    const jacketMat = cached(jacketMats, jacketHex);
    const helmetHex = delivery ? [0xc9cacd, 0x24272d, 0x2a548c, 0x7e838a][i % 4] : helmets[(i * 2 + 1) % helmets.length];
    const helmetMat = cached(helmetMats, helmetHex, { roughness: 0.32, metalness: 0.18 });
    const pantsMat = cached(pantsMats, [0x1e2632, 0x2b3440, 0x3a3f48, 0x24303c][i % 4]);
    // —— 车体（车头朝 -Z）——
    const body = new THREE.Mesh(geo.body, bodyMat); body.position.set(0, 0.56, 0.06); body.castShadow = true; g.add(body);
    const deck = new THREE.Mesh(geo.deck, darkMat); deck.position.set(0, 0.4, -0.2); g.add(deck);
    const col = new THREE.Mesh(geo.column, bodyMat); col.position.set(0, 0.8, -0.42); col.rotation.x = -0.16; g.add(col);
    const shield = new THREE.Mesh(geo.shield, bodyMat); shield.position.set(0, 0.8, -0.46); shield.rotation.x = -0.16; shield.castShadow = true; g.add(shield);
    const lamp = new THREE.Mesh(geo.lamp, lampMat); lamp.position.set(0, 0.9, -0.5); g.add(lamp);
    const bar = new THREE.Mesh(geo.bar, darkMat); bar.position.set(0, 1.05, -0.5); g.add(bar);
    const seat = new THREE.Mesh(geo.seat, darkMat); seat.position.set(0, 0.76, 0.3); g.add(seat);
    for (const z of [-0.5, 0.46]) {
      const w = new THREE.Mesh(geo.wheel, tyreMat); w.position.set(0, 0.24, z); w.castShadow = true; g.add(w);
    }
    const fender = new THREE.Mesh(geo.fender, bodyMat); fender.position.set(0, 0.28, 0.46); g.add(fender);
    const tail = new THREE.Mesh(geo.tail, tailMat); tail.position.set(0, 0.62, 0.68); g.add(tail);
    const plate = new THREE.Mesh(geo.plate, plateMat); plate.position.set(0, 0.5, 0.71); plate.rotation.x = 0.18; g.add(plate);
    if (delivery) { // 外卖箱：黄箱 + 深色盖 + 反光条
      const crate = new THREE.Mesh(geo.crate, crateMat); crate.position.set(0, 1.02, 0.66); crate.castShadow = true; g.add(crate);
      const lid = new THREE.Mesh(geo.crateLid, crateLidMat); lid.position.set(0, 1.2, 0.66); g.add(lid);
      const cs = new THREE.Mesh(geo.stripe, stripeMat); cs.position.set(0, 1.03, 0.66); cs.scale.set(1.02, 1, 1.02); g.add(cs);
    }
    // —— 骑手 ——
    const torso = new THREE.Mesh(geo.torso, jacketMat); torso.position.set(0, 1.12, 0.12); torso.rotation.x = 0.26; torso.castShadow = true; g.add(torso);
    const stripe = new THREE.Mesh(geo.stripe, stripeMat); stripe.position.set(0, 1.12, 0.085); stripe.rotation.x = 0.26; stripe.scale.set(0.95, 1, 0.95); g.add(stripe);
    const head = new THREE.Mesh(geo.head, helmetMat); head.position.set(0, 1.47, 0.03); head.scale.set(0.97, 1.03, 1.08); head.castShadow = true; g.add(head);
    const rim = new THREE.Mesh(geo.headRim, visorMat); rim.position.set(0, 1.415, 0.025); rim.scale.set(1, 1, 1.08); g.add(rim);
    const visor = new THREE.Mesh(geo.visor, visorMat); visor.position.set(0, 1.46, -0.1); g.add(visor);
    // 手臂：肩 → 车把（向 -Z 下方倾斜）
    for (const s of [-1, 1]) {
      const arm = new THREE.Mesh(geo.arm, jacketMat); arm.position.set(s * 0.215, 1.15, -0.16); arm.rotation.x = 1.12; arm.rotation.z = s * -0.12; g.add(arm);
      // 腿：大腿（膝盖向前）+ 小腿（向下踩在踏板）+ 鞋
      const thigh = new THREE.Mesh(geo.thigh, pantsMat); thigh.position.set(s * 0.115, 0.84, 0.0); thigh.rotation.x = -0.62; g.add(thigh);
      const shin = new THREE.Mesh(geo.shin, pantsMat); shin.position.set(s * 0.13, 0.6, -0.2); shin.rotation.x = 0.22; g.add(shin);
      const shoe = new THREE.Mesh(geo.shoe, darkMat); shoe.position.set(s * 0.13, 0.46, -0.25); g.add(shoe);
    }
    g.userData = { wheels: g.children.filter(c => c.geometry === geo.wheel) };
    scene.add(g);
    return g;
  }

  function laneXFor(lane) { return lane === 0 ? -7.85 + rnd() * 1.65 : 0.4 + rnd() * 4.2; }
  function place(a, z) {
    // 车道分布：多数在非机动车道（x -7.9..-5.9），少数在机动车道（x 0.5..4.5）
    a.lane = rnd() < 0.32 ? 1 : 0;
    a.x = a.laneX = laneXFor(a.lane);
    a.z = z;
    // 外卖骑手偏快（需求 8.1：25–45 km/h，但为可玩性在 demo 中取 4.8–7.4 m/s），普通 3.3–5.2 m/s
    a.speed = a.delivery ? 4.8 + rnd() * 2.6 : 3.3 + rnd() * 1.9;
    a.phase = rnd() * Math.PI * 2;
    a.group.position.set(a.x, 0, a.z);
  }

  for (let i = 0; i < count; i++) {
    const delivery = i % 2 === 0 || rnd() < 0.3;
    const group = makeBike(i, delivery);
    const a = { group, wheels: group.userData.wheels, delivery };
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
      // 玩家附近的横向避让（需求 8.2）：同车道 9 m 内（前方或后方来车）按较快的 1.6 m/s 横移绕开，不再穿过主角
      const dz = a.z - player.z;
      let targetX = a.laneX;
      if (a.lane === 0 && dz < 6.5 && dz > -11 && Math.abs(a.x - player.x) < 1.05) {
        const side = a.x >= player.x ? 1 : -1;
        targetX = Math.max(-8.0, Math.min(-5.88, player.x + side * 1.0));
        // 若另一侧更宽裕则换边
        if (Math.abs(targetX - player.x) < 0.85) targetX = Math.max(-8.0, Math.min(-5.88, player.x - side * 1.0));
        a.x += (targetX - a.x) * (1 - Math.exp(-2.6 * dt));
      } else {
        a.x += (a.laneX - a.x) * (1 - Math.exp(-0.8 * dt));
      }
      // 循环：始终在玩家前方再生（适配 800 m 长路线）
      if (a.z < player.z - 85 || a.z < ROUTE.endZ + 4) {
        a.z = player.z - 22 - rnd() * 48;
        if (a.z > ROUTE.startZ - 2) a.z = ROUTE.startZ - 12 - rnd() * 20;
        a.lane = rnd() < 0.32 ? 1 : 0;
        a.laneX = laneXFor(a.lane);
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