import * as THREE from 'three';

/**
 * 2026-12-26 Web 事件场景演出：为 T05（公交车进站，乘客下车横穿）补齐与文案一致的场景元素。
 * - 巴士停在外侧公交站带（x=-9.4，紧邻非机动车道 x∈[-8.15,-5.75] 外缘），车头朝 -Z（与骑行前进方向一致）；
 * - 3 名乘客在巴士门口与非机动车道内侧之间往返横穿（x∈[-8.25,-5.2]，覆盖车道中心 -6.95），双腿自然摆动；
 * - 纯视觉 Group，不加入 traffic/world 碰撞集合，不影响玩家物理与规则判定；事件结束立即隐藏清理。
 */
export function createEventStaging(scene) {
  const root = new THREE.Group();
  root.name = 'web-event-staging';
  root.visible = false;
  scene.add(root);

  const mats = {
    body: new THREE.MeshStandardMaterial({ color: 0xd9dde0, roughness: 0.55, metalness: 0.05 }),
    teal: new THREE.MeshStandardMaterial({ color: 0x147d75, roughness: 0.5, metalness: 0.05 }),
    glass: new THREE.MeshStandardMaterial({ color: 0x162430, roughness: 0.25, metalness: 0.25 }),
    dark: new THREE.MeshStandardMaterial({ color: 0x1c2024, roughness: 0.8 }),
    plate: new THREE.MeshStandardMaterial({ color: 0xeab308, roughness: 0.5 }),
    shirtA: new THREE.MeshStandardMaterial({ color: 0x3b6ea5, roughness: 0.8 }),
    shirtB: new THREE.MeshStandardMaterial({ color: 0xc98a2b, roughness: 0.8 }),
    shirtC: new THREE.MeshStandardMaterial({ color: 0xd8d3c8, roughness: 0.8 }),
    pants: new THREE.MeshStandardMaterial({ color: 0x262c36, roughness: 0.85 }),
    skin: new THREE.MeshStandardMaterial({ color: 0xd3ab89, roughness: 0.8 }),
  };

  function box(parent, w, h, d, mat, x, y, z, name) {
    const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), mat);
    m.position.set(x, y, z);
    if (name) m.name = name;
    m.castShadow = false; m.receiveShadow = false;
    parent.add(m);
    return m;
  }

  // 巴士：长约 10.2m（沿 Z），宽 2.4m（沿 X），车头朝 -Z
  const bus = new THREE.Group();
  bus.name = 'web-stage-bus-t05';
  box(bus, 2.4, 2.05, 10.2, mats.body, 0, 1.75, 0, 'body');
  box(bus, 2.3, 0.16, 10.0, mats.body, 0, 2.86, 0);
  box(bus, 1.3, 0.24, 3.4, mats.body, 0, 3.04, 0.4);
  box(bus, 0.04, 0.32, 10.0, mats.teal, 1.21, 1.05, 0);
  box(bus, 0.04, 0.32, 10.0, mats.teal, -1.21, 1.05, 0);
  box(bus, 0.04, 0.78, 8.8, mats.glass, 1.21, 2.05, 0.1, 'side-window-r');
  box(bus, 0.04, 0.78, 8.8, mats.glass, -1.21, 2.05, 0.1, 'side-window-l');
  box(bus, 2.16, 0.95, 0.05, mats.glass, 0, 2.0, -5.11, 'windshield-front');
  box(bus, 2.16, 0.95, 0.05, mats.glass, 0, 2.0, 5.11, 'window-rear');
  box(bus, 2.32, 0.32, 0.05, mats.teal, 0, 1.05, 5.12, 'stripe-rear');
  box(bus, 1.4, 0.2, 0.05, mats.dark, 0, 2.62, -5.12, 'route-led-front');
  box(bus, 0.46, 0.18, 0.04, mats.plate, 0, 0.62, -5.14);
  box(bus, 2.2, 0.2, 9.6, mats.dark, 0, 0.48, 0);
  for (const z of [-3.2, 3.2]) {
    box(bus, 0.28, 0.78, 0.78, mats.dark, -1.08, 0.39, z);
    box(bus, 0.28, 0.78, 0.78, mats.dark, 1.08, 0.39, z);
  }
  root.add(bus);

  // 3 名行人：髋部 Group 驱动左右腿摆动，沿 X 横穿（面朝行进方向）
  const walkers = [];
  const shirtMats = [mats.shirtA, mats.shirtB, mats.shirtC];
  for (let i = 0; i < 3; i++) {
    const w = new THREE.Group();
    w.name = `web-stage-crosser-${i}`;
    const hip = new THREE.Group();
    hip.position.y = 0.82;
    w.add(hip);
    box(hip, 0.36, 0.54, 0.22, shirtMats[i], 0, 0.27, 0); // 躯干
    box(hip, 0.20, 0.22, 0.20, mats.skin, 0, 0.66, 0); // 头
    const legL = new THREE.Group(), legR = new THREE.Group();
    legL.position.set(-0.1, 0, 0); legR.position.set(0.1, 0, 0);
    box(legL, 0.12, 0.78, 0.13, mats.pants, 0, -0.4, 0);
    box(legR, 0.12, 0.78, 0.13, mats.pants, 0, -0.4, 0);
    hip.add(legL); hip.add(legR);
    root.add(w);
    walkers.push({ root: w, hip, legL, legR, phase: i * 1.4 });
  }

  let active = false;
  let t = 0;
  let spawnBusZ = 0;
  let lastSpawnCount = 0;

  function clear() {
    active = false;
    root.visible = false;
  }

  function update(dt, info) {
    const want = info && info.visible && info.activeEventId === 'T05';
    if (want && !active) {
      active = true;
      t = 0;
      spawnBusZ = info.riderZ - 20.0;
      bus.position.set(-9.4, 0.02, spawnBusZ);
      bus.rotation.set(0, 0, 0);
      root.visible = true;
      lastSpawnCount++;
    } else if (!want && active) {
      clear();
    }
    if (!active) return;

    t += Math.max(0, dt || 0);
    for (let i = 0; i < walkers.length; i++) {
      const w = walkers[i];
      const u = (t * 0.36 + i * 0.27) % 1; // 0..1 单程循环
      // 从巴士门口 x=-8.25 走到车道内侧 x=-5.2 后折返（三角波往返）
      const tri = u < 0.5 ? u * 2 : (1 - u) * 2;
      const x = -8.25 + tri * 3.05;
      const dir = u < 0.5 ? 1 : -1; // dir=+1 向 +X 走
      w.root.position.set(x, 0.02, spawnBusZ + 2.6 + i * 1.5);
      w.root.rotation.y = dir > 0 ? Math.PI / 2 : -Math.PI / 2;
      const ph = t * 7.5 + w.phase;
      w.legL.rotation.x = Math.sin(ph) * 0.45;
      w.legR.rotation.x = -Math.sin(ph) * 0.45;
    }
  }

  function info() {
    return {
      active,
      rootVisible: root.visible,
      busWorldZ: active ? spawnBusZ : null,
      crosserCount: active ? walkers.length : 0,
      crosserPositions: walkers.map(w => [+w.root.position.x.toFixed(2), +w.root.position.y.toFixed(2), +w.root.position.z.toFixed(2)]),
      lastSpawnCount,
      trianglesApprox: 24 * 12 + 3 * 4 * 12, // 车顶/车窗少量盒体，仅作规模参考
    };
  }

  return { root, update, info, dispose: clear };
}
