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
  // 低饱和琥珀姜黄雨衣面料（不那么荧光刺眼，哑光磨砂 PVC）
  const ponchoMat = new THREE.MeshStandardMaterial({ color: 0xcfa032, roughness: 0.52, metalness: 0.02, transparent: true, opacity: 0.84, side: THREE.DoubleSide, depthWrite: false });
  function makePoncho() {
    const g = new THREE.Group();
    // 布面雨披（无尖顶圆锥）：肩部平缓 yoke + 背部/两侧自然垂坠 + 下摆外扩与布褶，骑姿披风形状。
    // hero 局部：-Z 为车头前方，+Z 为车尾后方；披风包覆后背与两肩，前襟敞口让双手握把。
    const segU = 24, segV = 8;
    const pos = [], uvs = [], idx = [];
    const thetaMax = 2.18; // 从正前方两侧包到后背（正面开口约 ±55° 外留给手臂/车把）
    for (let j = 0; j <= segV; j++) {
      const v = j / segV; // 0 肩 -> 1 下摆
      const y = 1.34 - v * 0.54; // 肩 1.34 → 腰臀下摆 0.80
      const rx = 0.205 + v * 0.155; // 横向往外扩
      const rz = 0.145 + v * 0.115; // 前后厚度外扩
      for (let i = 0; i <= segU; i++) {
        const u01 = i / segU;
        const a = Math.PI * 0.5 + thetaMax - u01 * (thetaMax * 2); // u=0 左前侧 -> 绕后背(+Z) -> 右前侧
        const fold = Math.sin(u01 * Math.PI * 9) * 0.011 * (0.3 + v * 0.7);
        const x = Math.cos(a) * (rx + fold);
        const z = Math.sin(a) * (rz + fold) + 0.035 + v * 0.045; // 后背略向后飘 (+Z)
        // 下摆自然波浪
        const yy = y + (j === segV ? Math.sin(u01 * Math.PI * 5) * 0.018 : 0);
        pos.push(x, yy, z);
        uvs.push(u01, v);
      }
    }
    for (let j = 0; j < segV; j++) {
      for (let i = 0; i < segU; i++) {
        const a = j * (segU + 1) + i, b = a + 1, c = a + segU + 1, d = c + 1;
        idx.push(a, c, b, b, c, d);
      }
    }
    const capeGeo = new THREE.BufferGeometry();
    capeGeo.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    capeGeo.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
    capeGeo.setIndex(idx); capeGeo.computeVertexNormals();
    const cape = new THREE.Mesh(capeGeo, ponchoMat);
    cape.castShadow = false; cape.name = 'rain-poncho-drape';
    g.add(cape);

    // 雨衣领口防雨圈（不再用大半球兜帽壳盖住头盔形成蘑菇罩）：浅灰头盔直接露出，后颈一小段护颈圈贴合
    const hoodMat = new THREE.MeshStandardMaterial({ color: 0xc49a30, roughness: 0.56, metalness: 0.02 });
    const hoodRim = new THREE.Mesh(new THREE.TorusGeometry(0.132, 0.022, 8, 20), hoodMat);
    hoodRim.rotation.x = Math.PI / 2; hoodRim.scale.set(1.06, 0.92, 1); hoodRim.position.set(0, 1.39, 0.02);
    hoodRim.name = 'rain-poncho-collar-rim';
    g.add(hoodRim);
    // 领口抽绳圈贴合颈部（扁椭圆小圈，非圆球）
    const collar = new THREE.Mesh(new THREE.TorusGeometry(0.118, 0.016, 6, 18), ponchoMat);
    collar.rotation.x = Math.PI / 2; collar.scale.set(1.05, 0.86, 1); collar.position.set(0, 1.355, 0.02);
    g.add(collar);
    // 背部横向银灰反光条（贴合布面弧度，雨夜后车一眼能看见）
    const reflMat = new THREE.MeshStandardMaterial({ color: 0xd8dee2, roughness: 0.34, metalness: 0.25 });
    const reflGeo = new THREE.CylinderGeometry(0.172, 0.182, 0.032, 16, 1, true, -Math.PI * 0.42, Math.PI * 0.84);
    const refl = new THREE.Mesh(reflGeo, reflMat);
    refl.scale.set(1, 1, 0.92); refl.rotation.y = Math.PI; // 让弧段位于后背 (+Z) 侧
    // Cylinder theta 0 在 +Z？直接放在后背用扁带几何更直观：
    refl.visible = false; g.add(refl);
    const band = new THREE.Mesh(new THREE.BoxGeometry(0.29, 0.028, 0.008), reflMat);
    band.position.set(0, 1.08, 0.238); band.rotation.x = -0.08;
    g.add(band);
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
  const SPRAY_N = 18;
  const sprayPos = new Float32Array(SPRAY_N * 3);
  const spraySeed = [];
  for (let i = 0; i < SPRAY_N; i++) spraySeed.push({ ph: i / SPRAY_N, rear: i % 3 !== 0, lat: (i % 2 ? 1 : -1) * (0.4 + (i % 4) * 0.3) });
  const sprayGeo = new THREE.BufferGeometry(); sprayGeo.setAttribute('position', new THREE.BufferAttribute(sprayPos, 3));
  // 水雾粒子贴图：柔边圆形水滴（避免 PointsMaterial 默认方块点）
  // 极柔高斯雾团贴图 + 低透明灰白水汽（不再是一颗颗有硬心的白圆珠）
  const sprayTex = (() => { const c = document.createElement('canvas'); c.width = c.height = 64; const g = c.getContext('2d'); const gr = g.createRadialGradient(32, 32, 0, 32, 32, 32); gr.addColorStop(0, 'rgba(255,255,255,0.34)'); gr.addColorStop(0.35, 'rgba(240,244,248,0.18)'); gr.addColorStop(0.7, 'rgba(232,238,244,0.05)'); gr.addColorStop(1, 'rgba(232,238,244,0)'); g.fillStyle = gr; g.fillRect(0, 0, 64, 64); return new THREE.CanvasTexture(c); })();
  const sprayMat = new THREE.PointsMaterial({ color: 0xbfc9d2, size: 0.16, map: sprayTex, transparent: true, opacity: 0.20, depthWrite: false, sizeAttenuation: true, blending: THREE.NormalBlending });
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
        const lift = Math.sin(t * Math.PI) * (0.22 + level * 0.18); // 弧线雾团，不贴着地面铺白点
        sprayPos[i * 3] = sx + s.lat * (0.06 + t * 0.30);
        sprayPos[i * 3 + 1] = 0.16 + lift + t * 0.08;
        sprayPos[i * 3 + 2] = sz + (s.rear ? 1 : 0.45) * back * 0.75;
      }
      sprayGeo.attributes.position.needsUpdate = true;
      sprayMat.opacity = 0.12 + level * 0.16;
      sprayMat.size = 0.14 + level * 0.12;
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