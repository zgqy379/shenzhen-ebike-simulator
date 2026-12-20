import * as THREE from 'three';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { ROUTE, SHOP_SPOTS, mulberry32 } from './sim.js';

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
    // 2026-12-20 模型精度（审计 H20）：只提共享几何分段与圆角化（仍一份 geometry 多车复用、材质按色缓存），不新增 mesh / 断言口径不变
    wheel: new THREE.CylinderGeometry(0.24, 0.24, 0.09, 18),
    rim: new THREE.CylinderGeometry(0.125, 0.125, 0.095, 14),
    hub: new THREE.CylinderGeometry(0.05, 0.05, 0.11, 10),
    torso: new THREE.CapsuleGeometry(0.155, 0.3, 6, 14),
    head: new THREE.SphereGeometry(0.145, 16, 12),
    // 2026-12-19 W-04 二轮：加大头盔沿（短圆柱帽檐/后沿），正面看是全盔，背面看也不再是一颗光球
    headRim: new THREE.CylinderGeometry(0.152, 0.158, 0.045, 18),
    tail: new THREE.BoxGeometry(0.15, 0.05, 0.04),
    crate: new THREE.BoxGeometry(0.38, 0.34, 0.38),
    crateLid: new THREE.BoxGeometry(0.4, 0.05, 0.4),
    bar: new THREE.BoxGeometry(0.52, 0.045, 0.045),
    shield: new THREE.BoxGeometry(0.42, 0.52, 0.07),
    lamp: new THREE.BoxGeometry(0.14, 0.09, 0.04),
    arm: new THREE.CapsuleGeometry(0.047, 0.35, 3, 10),
    thigh: new THREE.CapsuleGeometry(0.07, 0.24, 3, 10),
    shin: new THREE.CapsuleGeometry(0.055, 0.26, 3, 10),
    shoe: new THREE.BoxGeometry(0.095, 0.07, 0.24),
    visor: new THREE.BoxGeometry(0.21, 0.075, 0.03),
    stripe: new THREE.BoxGeometry(0.26, 0.055, 0.31),
    fender: new THREE.CylinderGeometry(0.27, 0.27, 0.1, 18, 1, true, 0, Math.PI),
    plate: new THREE.BoxGeometry(0.2, 0.11, 0.02)
  };
  geo.wheel.rotateZ(Math.PI / 2);
  geo.fender.rotateZ(Math.PI / 2); geo.fender.rotateX(Math.PI);
  const darkMat = new THREE.MeshStandardMaterial({ color: 0x15181c, roughness: 0.8, metalness: 0.12 });
  const tyreMat = new THREE.MeshStandardMaterial({ color: 0x0d0f11, roughness: 0.92 });
  const rimMat = new THREE.MeshStandardMaterial({ color: 0x848c96, roughness: 0.42, metalness: 0.78, envMapIntensity: 1.15 });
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
    // 2026-12-21 性能收口：同材质静态部件按材质合并成 1 个 mesh（视觉不变，12 车共省约 110 draw call；车轮仍独立以便滚动）
    const _m4 = new THREE.Matrix4(), _q = new THREE.Quaternion(), _e = new THREE.Euler(), _v = new THREE.Vector3(), _sv = new THREE.Vector3();
    const merged = (parts, mat, cast = false) => {
      const gs = parts.map(p => {
        const c = p.g.clone();
        _e.set(...(p.r || [0, 0, 0])); _q.setFromEuler(_e);
        _v.set(...p.p); _sv.set(...(p.s || [1, 1, 1]));
        _m4.compose(_v, _q, _sv);
        c.applyMatrix4(_m4);
        return c;
      });
      const mesh = new THREE.Mesh(mergeGeometries(gs, false), mat);
      mesh.castShadow = cast; g.add(mesh); return mesh;
    };
    merged([
      { g: geo.body, p: [0, 0.56, 0.06] }, { g: geo.column, p: [0, 0.8, -0.42], r: [-0.16, 0, 0] },
      { g: geo.shield, p: [0, 0.8, -0.46], r: [-0.16, 0, 0] }, { g: geo.fender, p: [0, 0.28, 0.46] }
    ], bodyMat, true);
    merged([
      { g: geo.deck, p: [0, 0.4, -0.2] }, { g: geo.seat, p: [0, 0.76, 0.3] }, { g: geo.bar, p: [0, 1.05, -0.5] },
      { g: geo.shoe, p: [-0.13, 0.46, -0.25] }, { g: geo.shoe, p: [0.13, 0.46, -0.25] }
    ], darkMat);
    const lamp = new THREE.Mesh(geo.lamp, lampMat); lamp.position.set(0, 0.9, -0.5); g.add(lamp);
    for (const z of [-0.5, 0.46]) {
      const w = new THREE.Mesh(geo.wheel, tyreMat); w.position.set(0, 0.24, z); w.castShadow = true; g.add(w);
    }
    // 两轮轮辋合并为 1 个静态 mesh（材质/位置等价）
    merged([{ g: geo.rim, p: [0, 0.24, -0.5] }, { g: geo.rim, p: [0, 0.24, 0.46] }], rimMat);
    const tail = new THREE.Mesh(geo.tail, tailMat); tail.position.set(0, 0.62, 0.68); g.add(tail);
    const plate = new THREE.Mesh(geo.plate, plateMat); plate.position.set(0, 0.5, 0.71); plate.rotation.x = 0.18; g.add(plate);
    if (delivery) { // 外卖箱：黄箱 + 深色盖 + 反光条
      const crate = new THREE.Mesh(geo.crate, crateMat); crate.position.set(0, 1.02, 0.66); crate.castShadow = true; g.add(crate);
      const lid = new THREE.Mesh(geo.crateLid, crateLidMat); lid.position.set(0, 1.2, 0.66); g.add(lid);
    }
    // 躯干反光条（外卖骑手再加箱体反光条），同材质合并
    merged(delivery
      ? [{ g: geo.stripe, p: [0, 1.12, 0.085], r: [0.26, 0, 0], s: [0.95, 1, 0.95] }, { g: geo.stripe, p: [0, 1.03, 0.66], s: [1.02, 1, 1.02] }]
      : [{ g: geo.stripe, p: [0, 1.12, 0.085], r: [0.26, 0, 0], s: [0.95, 1, 0.95] }], stripeMat);
    // —— 骑手 ——
    merged([{ g: geo.torso, p: [0, 1.12, 0.12], r: [0.26, 0, 0] },
      { g: geo.arm, p: [-0.215, 1.15, -0.16], r: [1.12, 0, 0.12] }, { g: geo.arm, p: [0.215, 1.15, -0.16], r: [1.12, 0, -0.12] }
    ], jacketMat, true);
    const head = new THREE.Mesh(geo.head, helmetMat); head.position.set(0, 1.47, 0.03); head.scale.set(0.97, 1.03, 1.08); head.castShadow = true; g.add(head);
    merged([{ g: geo.headRim, p: [0, 1.415, 0.025], s: [1, 1, 1.08] }, { g: geo.visor, p: [0, 1.46, -0.1] }], visorMat);
    merged([{ g: geo.thigh, p: [-0.115, 0.84, 0], r: [-0.62, 0, 0] }, { g: geo.thigh, p: [0.115, 0.84, 0], r: [-0.62, 0, 0] },
      { g: geo.shin, p: [-0.13, 0.6, -0.2], r: [0.22, 0, 0] }, { g: geo.shin, p: [0.13, 0.6, -0.2], r: [0.22, 0, 0] }
    ], pantsMat);
    g.userData = { wheels: g.children.filter(c => c.geometry === geo.wheel) };
    scene.add(g);
    return g;
  }

  function laneXFor(lane) { return lane === 0 ? -7.85 + rnd() * 1.65 : 0.4 + rnd() * 4.2; }
  function baseSpeedFor(a) { return a.delivery ? 4.8 + rnd() * 2.6 : 3.3 + rnd() * 1.9; }
  const stats = { overtakes: 0, pullovers: 0, yields: 0 };
  function place(a, z) {
    // 车道分布：多数在非机动车道（x -7.9..-5.9），少数在机动车道（x 0.5..4.5）
    const wrongWay = !!a.wrongWay;
    a.lane = wrongWay ? 0 : (rnd() < 0.32 ? 1 : 0);
    // 逆行骑手（i%6===5，约 2/12）沿 +z 朝玩家骑来：走非机动车道靠内一侧（-6.6..-6.1）
    a.laneX = wrongWay ? -6.6 + rnd() * 0.5 : laneXFor(a.lane);
    a.x = a.laneX;
    a.z = z;
    a.dir = wrongWay ? 1 : -1;
    a.kind = a.delivery ? 'delivery' : 'commuter';
    // 外卖骑手偏快（需求 8.1：25–45 km/h，但为可玩性在 demo 中取 4.8–7.4 m/s），普通 3.3–5.2 m/s
    a.baseSpeed = baseSpeedFor(a);
    a.speed = a.baseSpeed;
    a.state = 'cruise'; a.stateT = 0; a.stateDur = 0; a.overtakeX = 0; a.pulloverX = 0;
    a.weaveAmp = a.delivery ? 0.22 : 0.08; a.weavePhase = rnd() * Math.PI * 2;
    a.phase = rnd() * Math.PI * 2; a.rolling = false;
    a.group.position.set(a.x, 0, a.z);
    a.group.rotation.y = a.dir === 1 ? Math.PI : 0;
  }

  for (let i = 0; i < count; i++) {
    const delivery = i % 2 === 0 || rnd() < 0.3;
    const group = makeBike(i, delivery);
    const a = { group, wheels: group.userData.wheels, delivery, wrongWay: i % 6 === 5, kindSeed: i };
    place(a, ROUTE.startZ - 13 - i * 14 - rnd() * 6);
    items.push(a);
  }

  function recycle(a, player) {
    if (a.dir === 1) {
      // 逆行骑手：从玩家前方远处骑过来（-z 侧），越过玩家后回到前方
      a.z = Math.max(ROUTE.endZ + 8, Math.min(player.z - 34, player.z - 46 - rnd() * 34));
      a.lane = 0; a.laneX = -6.6 + rnd() * 0.5; a.x = a.laneX;
    } else {
      a.z = player.z - 22 - rnd() * 48;
      if (a.z > ROUTE.startZ - 2) a.z = ROUTE.startZ - 12 - rnd() * 20;
      a.lane = rnd() < 0.32 ? 1 : 0;
      a.laneX = laneXFor(a.lane);
      a.x = a.laneX;
    }
    a.state = 'cruise'; a.stateT = 0; a.rolling = false;
    a.baseSpeed = baseSpeedFor(a); a.speed = a.baseSpeed;
  }

  let t = 0;
  function update(dt, player) {
    t += dt;
    const narrowAlley = player.z < -655; // S5 城中村深巷：只保留非机动车道里的车，机动车道车在巷内不出现
    for (const a of items) {
      if (narrowAlley && a.lane === 1) { a.group.visible = false; continue; }
      a.group.visible = true;
      a.stateT += dt;
      // —— 行为状态机（2026-12-20 生态补强 v2）——
      //  cruise 巡行 → overtake 借道超车 / pullover 外卖临停 / yield 跟车礼让 → cruise
      const dzP = (a.z - player.z) * -a.dir; // 玩家在 AI 行驶方向前方为正（米）
      const sameLaneNear = a.lane === 0 && dzP > -11 && dzP < 6.5 && Math.abs(a.x - player.x) < 1.05;
      if (a.state === 'overtake' || a.state === 'pullover' || a.state === 'yield') {
        if (a.stateT > a.stateDur) { a.state = 'cruise'; a.stateT = 0; a.stateDur = 0; }
      } else {
        if (a.dir === -1 && a.delivery && a.lane === 0 && a.speed > 1.2 && a.z > player.z - 70 && a.z < player.z - 5) {
          // 外卖临停：送餐到店门口，靠边停 4–7 s 再走
          for (const sp of SHOP_SPOTS) {
            const gap = a.z - sp.z;
            if (gap > -0.2 && gap < 0.7 && rnd() < 0.5) {
              a.state = 'pullover'; a.stateT = 0; a.stateDur = 4 + rnd() * 3.2;
              a.pulloverX = sp.side === 'L' ? -7.96 : -5.94;
              stats.pullovers++;
              break;
            }
          }
          // 借道超车：前方同向同车道有慢车 → 横移 0.85 m 借道并提速 12%
          if (a.state === 'cruise') for (const b of items) {
            if (b === a || b.dir !== a.dir) continue;
            const dzAhead = (a.z - b.z) * -a.dir;
            if (dzAhead > 0.4 && dzAhead < 5.5 && Math.abs(b.x - a.x) < 0.8 && a.speed > b.speed + 0.25) {
              a.state = 'overtake'; a.stateT = 0; a.stateDur = 2.0 + rnd() * 1.4;
              a.overtakeX = Math.max(-8.02, Math.min(-5.9, b.x + (a.x >= b.x ? 0.85 : -0.85)));
              stats.overtakes++;
              break;
            }
          }
        }
        // 礼让：同车道玩家在正前方 1.2–6 m，按概率不绕行而是减速跟一段（其余照样横移绕开）
        if (sameLaneNear && dzP > 1.2 && dzP < 6 && a.state === 'cruise' && !a.rolling) {
          a.rolling = true;
          if (a.dir === -1 && rnd() < 0.3) { a.state = 'yield'; a.stateT = 0; a.stateDur = 1.4 + rnd() * 0.8; stats.yields++; }
        }
        if (!sameLaneNear) a.rolling = false;
      }
      // —— 速度 ——
      if (a.state === 'pullover') {
        a.speed = Math.max(0, a.speed - 7.0 * dt);
      } else if (a.state === 'yield') {
        const want = Math.max(0, Math.min(a.baseSpeed, (player.speed || 0) + 0.4));
        a.speed += (want - a.speed) * Math.min(1, dt * 2.6);
      } else {
        const want = a.baseSpeed * (a.state === 'overtake' ? 1.12 : 1);
        a.speed += (want - a.speed) * Math.min(1, dt * 1.5);
      }
      // —— 横向 ——
      const side = a.x >= player.x ? 1 : -1;
      let targetX = a.laneX;
      let dodge = false;
      if (sameLaneNear && a.state !== 'pullover' && a.state !== 'yield') {
        // 玩家附近的横向避让（需求 8.2）：同车道 11 m 内（前方或后方来车）按 1.6 m/s 横移绕开，不再穿过主角
        targetX = Math.max(-8.0, Math.min(-5.88, player.x + side * 1.0));
        if (Math.abs(targetX - player.x) < 0.85) targetX = Math.max(-8.0, Math.min(-5.88, player.x - side * 1.0));
        dodge = true;
      } else if (a.state === 'overtake' && a.lane === 0) {
        targetX = a.overtakeX;
      } else if (a.state === 'pullover') {
        targetX = a.pulloverX || a.laneX;
      }
      const weave = (a.state === 'cruise' && a.dir === -1 && a.lane === 0) ? Math.sin(t * 0.8 + a.weavePhase) * a.weaveAmp : 0;
      const k = dodge ? 2.6 : (a.state === 'pullover' ? 1.2 : 1.0);
      a.x += (targetX + weave - a.x) * (1 - Math.exp(-k * dt));
      if (a.lane === 0) a.x = Math.max(-8.05, Math.min(-5.85, a.x));
      // —— 位移 ——
      a.z += a.dir * a.speed * dt;
      // 循环：顺行始终在玩家前方再生；逆行越过玩家后回到前方远处
      if (a.dir === 1) {
        if (a.z > player.z + 24 || Math.abs(a.z - player.z) > 96) recycle(a, player);
      } else if (a.z < player.z - 85 || a.z < ROUTE.endZ + 4 || a.z > player.z + 32 || Math.abs(a.z - player.z) > 96) {
        recycle(a, player);
      }
      a.group.position.set(a.x, 0, a.z);
      a.group.rotation.y = (a.dir === 1 ? Math.PI : 0) + 0.02 * Math.sin(t * 1.3 + a.phase);
      a.group.rotation.z = 0.015 * Math.sin(t * 2.1 + a.phase);
      for (const w of a.wheels) w.rotation.x -= (a.speed * dt) / 0.24;
    }
  }

  function setVisible(v) { for (const a of items) a.group.visible = !!v; }
  function info() {
    const states = {}, kinds = {}; let wrongWay = 0;
    for (const a of items) {
      states[a.state] = (states[a.state] || 0) + 1;
      kinds[a.kind] = (kinds[a.kind] || 0) + 1;
      if (a.dir === 1) wrongWay++;
    }
    return {
      count: items.length, states, kinds, wrongWay,
      overtakes: stats.overtakes, pullovers: stats.pullovers, yields: stats.yields,
      items: items.map(a => ({ x: +a.x.toFixed(2), z: +a.z.toFixed(2), lane: a.lane, dir: a.dir, state: a.state, kind: a.kind, speed: +a.speed.toFixed(2) }))
    };
  }
  return { items, update, setVisible, info };
}