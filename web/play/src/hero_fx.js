import * as THREE from 'three';

// 主角与天气动态细节（2026-12-20 内容深度补强 · 角色与画面细节）
//  - 雨披：下雨（rain > 0.25）时骑手/推行者自动披上半透明黄色雨披 + 兜帽（第一人称自动隐藏）
//  - 车轮水雾：雨天/湿路且车速上来后，前后轮甩出白色水雾粒子（挂在 hero 局部坐标，随车倾斜）
//  - 可见闪电：雷暴触发时在玩家前方天空生成一道分叉闪电（短暂可见并随脉冲淡出），不再只有全屏闪白
//  - 刹车灯：捏刹车时尾灯变亮发红 + 尾部红色光晕 sprite（不改 world.applyPreset 的基准色，松刹后恢复）
//  - 车灯：入夜/暴雨/雷暴/台风前自动亮起暖色前照灯光束 + 地面光斑
export function createHeroFx(scene, hero) {
  const u = hero.userData || {};
  const rider = u.rider || null;
  const walker = u.walker || null;
  const tailMat = u.mats && u.mats.tail ? u.mats.tail : null;
  const baseTail = new THREE.Color(2.4, 0.12, 0.06);
  let tailBaseCaptured = false;

  // ---------- 1) 雨披 ----------
  const ponchoMat = new THREE.MeshStandardMaterial({ color: 0xf2b61c, roughness: 0.32, metalness: 0.02, transparent: true, opacity: 0.66, side: THREE.DoubleSide, depthWrite: false });
  function makePoncho() {
    const g = new THREE.Group();
    // 斗篷主体：上窄下宽的敞口圆锥罩住躯干与车把
    const cape = new THREE.Mesh(new THREE.ConeGeometry(0.5, 0.86, 12, 1, true), ponchoMat);
    cape.scale.set(1.08, 1, 0.86); cape.position.set(0, 1.12, 0.12); cape.rotation.x = 0.14; cape.castShadow = false;
    g.add(cape);
    // 兜帽：罩在全盔外
    const hood = new THREE.Mesh(new THREE.SphereGeometry(0.195, 12, 9, 0, Math.PI * 2, 0, Math.PI * 0.62), ponchoMat);
    hood.scale.set(1.0, 1.02, 1.1); hood.position.set(0, 1.56, 0.0);
    g.add(hood);
    // 领口系带 + 前襟披缝
    const tie = new THREE.Mesh(new THREE.TorusGeometry(0.13, 0.016, 5, 12), ponchoMat);
    tie.rotation.x = Math.PI / 2 - 0.1; tie.position.set(0, 1.38, 0.04);
    g.add(tie);
    // 披面反光条（雨夜可见）
    for (const s of [-1, 1]) {
      const strip = new THREE.Mesh(new THREE.BoxGeometry(0.05, 0.03, 0.03), u.mats && u.mats.reflect ? u.mats.reflect : ponchoMat);
      strip.position.set(s * 0.26, 1.15, -0.2); strip.rotation.x = 0.6; strip.rotation.z = s * 0.5;
      g.add(strip);
    }
    g.visible = false;
    return g;
  }
  const ponchoRider = rider ? makePoncho() : null;
  if (ponchoRider) rider.add(ponchoRider);
  const ponchoWalker = walker ? makePoncho() : null;
  if (ponchoWalker) {
    ponchoWalker.position.set(0, 0.04, -0.04);
    ponchoWalker.visible = false;
    walker.add(ponchoWalker);
  }

  // ---------- 2) 车轮水雾（hero 局部坐标粒子） ----------
  const SPRAY_N = 28;
  const sprayPos = new Float32Array(SPRAY_N * 3);
  const spraySeed = [];
  for (let i = 0; i < SPRAY_N; i++) spraySeed.push({ ph: i / SPRAY_N, rear: i % 3 !== 0, lat: (i % 2 ? 1 : -1) * (0.4 + (i % 4) * 0.3) });
  const sprayGeo = new THREE.BufferGeometry(); sprayGeo.setAttribute('position', new THREE.BufferAttribute(sprayPos, 3));
  // 水雾粒子贴图：柔边圆形水滴（避免 PointsMaterial 默认方块点）
  const sprayTex = (() => { const c = document.createElement('canvas'); c.width = c.height = 32; const g = c.getContext('2d'); const gr = g.createRadialGradient(16, 16, 1, 16, 16, 15); gr.addColorStop(0, 'rgba(255,255,255,0.95)'); gr.addColorStop(0.45, 'rgba(232,243,255,0.55)'); gr.addColorStop(1, 'rgba(232,243,255,0)'); g.fillStyle = gr; g.fillRect(0, 0, 32, 32); return new THREE.CanvasTexture(c); })();
  const sprayMat = new THREE.PointsMaterial({ color: 0xdce8f2, size: 0.1, map: sprayTex, transparent: true, opacity: 0.42, depthWrite: false, sizeAttenuation: true });
  const spray = new THREE.Points(sprayGeo, sprayMat); spray.frustumCulled = false; spray.name = 'hero-wheel-spray'; spray.visible = false; hero.add(spray);
  const sprayState = { visible: false, level: 0 };

  // ---------- 3) 刹车灯光晕 ----------
  const glowTex = (() => {
    try {
      const c = document.createElement('canvas'); c.width = 64; c.height = 64;
      const ctx = c.getContext('2d'); const g = ctx.createRadialGradient(32, 32, 2, 32, 32, 32);
      g.addColorStop(0, 'rgba(255,90,60,1)'); g.addColorStop(0.35, 'rgba(255,40,20,0.55)'); g.addColorStop(1, 'rgba(255,0,0,0)');
      ctx.fillStyle = g; ctx.fillRect(0, 0, 64, 64);
      const t = new THREE.CanvasTexture(c); return t;
    } catch (e) { return null; }
  })();
  const brakeGlowMat = new THREE.SpriteMaterial({ map: glowTex, color: 0xff5a3a, transparent: true, opacity: 0, depthWrite: false, blending: THREE.AdditiveBlending });
  const brakeGlow = new THREE.Sprite(brakeGlowMat);
  brakeGlow.position.set(0, 0.6, 0.95); brakeGlow.scale.set(0.85, 0.85, 1); hero.add(brakeGlow);
  const brakeState = { on: false, level: 0 };

  // ---------- 4) 前照灯光束 + 地面光斑 ----------
  const beamGeo = new THREE.ConeGeometry(1.25, 5.4, 16, 1, true);
  beamGeo.translate(0, -2.7, 0); beamGeo.rotateX(Math.PI / 2);
  const beamMat = new THREE.MeshBasicMaterial({ color: 0xfff0c8, transparent: true, opacity: 0.055, depthWrite: false, blending: THREE.AdditiveBlending, side: THREE.DoubleSide });
  const beam = new THREE.Mesh(beamGeo, beamMat); beam.position.set(0, 0.66, -0.5); beam.rotation.x = -0.075; beam.frustumCulled = false; beam.name = 'hero-headlight-beam'; hero.add(beam);
  const poolMat = new THREE.MeshBasicMaterial({ map: glowTex, color: 0xffe8b8, transparent: true, opacity: 0.2, depthWrite: false, blending: THREE.AdditiveBlending });
  const pool = new THREE.Mesh(new THREE.PlaneGeometry(4.6, 6.2), poolMat);
  pool.rotation.x = -Math.PI / 2; pool.position.set(0, 0.025, -3.9); pool.name = 'hero-headlight-pool'; hero.add(pool);
  const lampState = { on: false };

  // ---------- 5) 可见闪电 ----------
  const boltMat = new THREE.MeshBasicMaterial({ color: 0xe6f0ff, toneMapped: false, transparent: true, opacity: 0.95, blending: THREE.AdditiveBlending, depthWrite: false });
  const bolt = new THREE.Group(); bolt.name = 'lightning-bolt'; bolt.visible = false; scene.add(bolt);
  const boltSegs = [];
  for (let i = 0; i < 9; i++) { const m = new THREE.Mesh(new THREE.CylinderGeometry(0.24, 0.24, 1, 5), boltMat); m.frustumCulled = false; bolt.add(m); boltSegs.push(m); }
  // 分叉
  for (let i = 0; i < 3; i++) { const m = new THREE.Mesh(new THREE.CylinderGeometry(0.1, 0.1, 1, 4), boltMat); m.frustumCulled = false; bolt.add(m); boltSegs.push(m); }
  const boltState = { life: 0, dur: 0.44, x: 0, y: 0, z: 0 };
  const _a = new THREE.Vector3(), _b = new THREE.Vector3(), _d = new THREE.Vector3(), _mid = new THREE.Vector3(), _up = new THREE.Vector3(0, 1, 0), _q = new THREE.Quaternion();
  function placeSeg(mesh, a, b) {
    _d.copy(b).sub(a); const len = _d.length();
    if (len < 0.001) { mesh.scale.set(0.0001, 0.0001, 0.0001); return; }
    _mid.copy(a).add(b).multiplyScalar(0.5);
    mesh.position.copy(_mid);
    _q.setFromUnitVectors(_up, _d.normalize());
    mesh.quaternion.copy(_q);
    mesh.scale.set(1, len, 1);
  }
  function redirectBolt(playerZ) {
    // 闪电落点：玩家前方 34–60 m 的街道上空走廊（x 限制在路面上方 ±7 m，保证从追尾视角能穿过楼缝看到完整闪电）
    const z = playerZ - (34 + Math.random() * 26);
    const x = (Math.random() < 0.5 ? -1 : 1) * (2.2 + Math.random() * 4.8);
    boltState.x = x; boltState.y = 0; boltState.z = z;
    bolt.position.set(0, 0, 0);
    // 主干 9 段：从云顶 y≈56 折向街道上空 y≈8
    let px = x, py = 54 + Math.random() * 10, pz = z - 4;
    for (let i = 0; i < 9; i++) {
      const ny = py - (5.2 + Math.random() * 2.4);
      const nx = Math.max(-7.5, Math.min(7.5, px + (Math.random() - 0.5) * 3.6)), nz = pz + (Math.random() - 0.5) * 2.2;
      _a.set(px, py, pz); _b.set(nx, ny, nz);
      placeSeg(boltSegs[i], _a, _b);
      if (i === 3 || i === 5) {
        // 分叉：从主干节点斜向下伸出
        const bi = 9 + (i === 3 ? 0 : i === 5 ? 1 : 2);
        const bx = Math.max(-8, Math.min(8, nx + (Math.random() < 0.5 ? -1 : 1) * (2.5 + Math.random() * 2.5))), by = ny - (4 + Math.random() * 3.5), bz2 = nz + (Math.random() - 0.5) * 2;
        placeSeg(boltSegs[bi], _b.clone(), new THREE.Vector3(bx, by, bz2));
      }
      px = nx; py = ny; pz = nz;
    }
    placeSeg(boltSegs[11], new THREE.Vector3(px, py, pz), new THREE.Vector3(Math.max(-8, Math.min(8, px + (Math.random() - 0.5) * 4)), 4, pz + (Math.random() - 0.5) * 2));
  }
  function strikeBolt(playerZ) {
    boltState.life = boltState.dur;
    redirectBolt(Number.isFinite(playerZ) ? playerZ : 0);
    bolt.visible = true;
  }

  const infoState = { poncho: false, spray: false, brake: false, lamp: false, bolt: false };

  function update(dt, time, o = {}) {
    const rain = Number(o.rain) || 0;
    const wet = Number(o.wetness) || 0;
    const speed = Number(o.speed) || 0;
    const pushing = !!o.pushing;
    const firstPerson = !!o.firstPerson;
    const raining = rain > 0.25;
    // 雨披
    const showPonchoR = raining && !!ponchoRider && !pushing;
    if (ponchoRider) ponchoRider.visible = showPonchoR;
    if (ponchoWalker) ponchoWalker.visible = raining && pushing && !firstPerson;
    infoState.poncho = showPonchoR || (raining && pushing && !firstPerson);
    // 车轮水雾：湿路 + 有速度；速度越快粒子拖得越长越亮
    const sprayOn = (wet > 0.25 || rain > 0.3) && speed > 1.6 && !pushing;
    const level = sprayOn ? Math.min(1, (speed - 1.2) / 7) * (0.55 + Math.min(0.45, wet * 0.5 + rain * 0.3)) : 0;
    if (sprayOn) {
      for (let i = 0; i < SPRAY_N; i++) {
        const s = spraySeed[i];
        const t = (time * (1.7 + level * 1.2) + s.ph) % 1; // 0→1 生命周期
        const sx = s.rear ? 0 : 0;
        const sz = s.rear ? 0.72 : -0.66;
        const back = t * (0.9 + speed * 0.22);
        const lift = t * (0.55 + level * 0.3) - t * t * 0.85;
        sprayPos[i * 3] = sx + s.lat * (0.1 + t * 0.42);
        sprayPos[i * 3 + 1] = Math.max(0.03, 0.16 + lift * 0.55 + (s.rear ? 0.06 : 0));
        sprayPos[i * 3 + 2] = sz + (s.rear ? 1 : 0.55) * back;
      }
      sprayGeo.attributes.position.needsUpdate = true;
      sprayMat.opacity = 0.28 + level * 0.42;
      sprayMat.size = 0.085 + level * 0.09;
    }
    if (spray.visible !== sprayOn) spray.visible = sprayOn;
    sprayState.visible = sprayOn; sprayState.level = +level.toFixed(3); infoState.spray = sprayOn;
    // 刹车灯：尾灯提亮 + 红色光晕
    if (tailMat) {
      if (!o.braking && !brakeState.on) { baseTail.copy(tailMat.color); tailBaseCaptured = true; }
      if (!tailBaseCaptured) { baseTail.copy(tailMat.color); tailBaseCaptured = true; }
    }
    const braking = !!o.braking && !o.reducedMotion;
    brakeState.on = braking;
    brakeState.level = braking ? 1 : 0;
    if (tailMat) {
      if (braking) tailMat.color.setRGB(baseTail.r * 1.9 + 0.4, baseTail.g * 2.4 + 0.2, baseTail.b * 2.0 + 0.1);
      else tailMat.color.copy(baseTail);
    }
    brakeGlowMat.opacity = braking ? 0.85 : 0;
    if (brakeGlow.visible !== braking) brakeGlow.visible = braking;
    infoState.brake = braking;
    // 前照灯：入夜/暗天气自动亮；第一人称保留地面光斑、隐藏穿过镜头的光束锥
    const dark = !!o.dark && !pushing;
    if (beam.visible !== (dark && !firstPerson)) beam.visible = dark && !firstPerson;
    if (pool.visible !== dark) pool.visible = dark;
    lampState.on = dark;
    infoState.lamp = dark;
    // 可见闪电：跟随脉冲淡出，两次高频闪烁（真实闪电的复闪感）；hold>0 时定格供截图/调试
    if (boltState.life > 0 && o.hold > 0) {
      boltState.life = boltState.dur;
      boltMat.opacity = 0.95; bolt.visible = true;
    } else if (boltState.life > 0) {
      boltState.life = Math.max(0, boltState.life - dt);
      const k = boltState.life / boltState.dur;
      const flicker = k > 0.82 ? 1 : (k > 0.62 ? 0.25 : (k > 0.42 ? 0.9 : Math.min(1, k * 1.6)));
      boltMat.opacity = Math.max(0, flicker) * 0.95;
      bolt.visible = boltMat.opacity > 0.03;
      if (boltState.life <= 0) bolt.visible = false;
    } else if (bolt.visible) bolt.visible = false;
    infoState.bolt = bolt.visible;
  }

  function info() {
    return {
      ...infoState,
      sprayLevel: sprayState.level,
      bolt: { ...infoState.bolt ? true : false, visible: bolt.visible, x: +boltState.x.toFixed(1), z: +boltState.z.toFixed(1) },
      glow: +brakeGlowMat.opacity.toFixed(2), beamVisible: beam.visible, poolVisible: pool.visible,
      ponchoMesh: !!ponchoRider, ponchoOpacity: ponchoMat.opacity
    };
  }
  return { update, strikeBolt, info, objects: { ponchoRider, ponchoWalker, spray, brakeGlow, beam, pool, bolt, beamMat, poolMat, boltMat, brakeGlowMat } };
}