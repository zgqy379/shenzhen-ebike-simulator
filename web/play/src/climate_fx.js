// 气候粒子与天气特效（Three.js）：春花/秋叶/夏日浮尘/台风碎屑 + 闪电事件 + 雨后彩虹
// 全部程序化、确定性种子；不引入外部贴图与网络资源。
import * as THREE from 'three';

function mulberry32(seed) {
  let a = seed >>> 0;
  return function () {
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function makeRainbow() {
  const seg = 56, inner = 26, outer = 29.2;
  const pos = [], aT = [], aU = [], idx = [];
  for (let i = 0; i <= seg; i++) {
    const u = i / seg;
    const th = Math.PI * (0.04 + 0.92 * u);
    const cx = Math.cos(th), sy = Math.sin(th);
    pos.push(cx * inner, sy * inner, 0, cx * outer, sy * outer, 0);
    aT.push(0, 1); aU.push(u, u);
    if (i < seg) { const k = i * 2; idx.push(k, k + 2, k + 1, k + 1, k + 2, k + 3); }
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  geo.setAttribute('aT', new THREE.Float32BufferAttribute(aT, 1));
  geo.setAttribute('aU', new THREE.Float32BufferAttribute(aU, 1));
  geo.setIndex(idx);
  const mat = new THREE.ShaderMaterial({
    transparent: true, depthWrite: false, side: THREE.DoubleSide,
    uniforms: { uOpacity: { value: 0 } },
    vertexShader: `attribute float aT; attribute float aU; varying float vT; varying float vU;
      void main(){ vT = aT; vU = aU; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }`,
    fragmentShader: `uniform float uOpacity; varying float vT; varying float vU;
      vec3 hsv2rgb(vec3 c){ vec4 K = vec4(1.0, 2.0/3.0, 1.0/3.0, 3.0); vec3 p = abs(fract(c.xxx + K.xyz) * 6.0 - K.www); return c.z * mix(vec3(1.0), clamp(p - K.xxx, 0.0, 1.0), c.y); }
      void main(){
        float h = mix(0.78, 0.0, vT);
        vec3 col = hsv2rgb(vec3(h, 0.58, 1.0));
        float edge = smoothstep(0.0, 0.07, vU) * smoothstep(1.0, 0.93, vU) * smoothstep(0.0, 0.08, vT) * smoothstep(1.0, 0.92, vT);
        gl_FragColor = vec4(col, edge * uOpacity * 0.55);
      }`
  });
  const mesh = new THREE.Mesh(geo, mat);
  mesh.visible = false; mesh.frustumCulled = false; mesh.renderOrder = 2;
  mesh.name = 'climate-rainbow';
  return mesh;
}

// 程序化粒子贴图：花瓣 / 叶片 / 纸屑 / 浮尘（白色形状 + alpha 通道，实例颜色负责染色）
function makeParticleTex(kind) {
  const c = document.createElement('canvas');
  c.width = 64; c.height = 64;
  const g = c.getContext('2d');
  g.clearRect(0, 0, 64, 64);
  const grad = g.createRadialGradient(32, 26, 2, 32, 32, 34);
  grad.addColorStop(0, 'rgba(255,255,255,1)');
  grad.addColorStop(0.75, 'rgba(255,255,255,.92)');
  grad.addColorStop(1, 'rgba(255,255,255,.55)');
  g.fillStyle = grad;
  if (kind === 'petal') {
    g.beginPath();
    g.moveTo(32, 4);
    g.bezierCurveTo(52, 14, 58, 38, 32, 61);
    g.bezierCurveTo(6, 38, 12, 14, 32, 4);
    g.closePath();
    g.fill();
    g.globalCompositeOperation = 'destination-out';
    g.strokeStyle = 'rgba(0,0,0,.22)'; g.lineWidth = 2;
    g.beginPath(); g.moveTo(32, 12); g.quadraticCurveTo(36, 34, 32, 55); g.stroke();
  } else if (kind === 'leaf') {
    g.beginPath();
    g.moveTo(32, 4);
    g.quadraticCurveTo(56, 22, 46, 44);
    g.quadraticCurveTo(40, 56, 32, 61);
    g.quadraticCurveTo(24, 56, 18, 44);
    g.quadraticCurveTo(8, 22, 32, 4);
    g.closePath();
    g.fill();
    g.globalCompositeOperation = 'destination-out';
    g.strokeStyle = 'rgba(0,0,0,.3)'; g.lineWidth = 2;
    g.beginPath(); g.moveTo(32, 8); g.lineTo(32, 59); g.stroke();
    g.lineWidth = 1.2;
    for (const y of [22, 32, 42]) {
      g.beginPath(); g.moveTo(32, y); g.lineTo(19, y + 7); g.stroke();
      g.beginPath(); g.moveTo(32, y); g.lineTo(45, y + 7); g.stroke();
    }
  } else if (kind === 'debris') {
    g.beginPath();
    g.moveTo(8, 14); g.lineTo(46, 6); g.lineTo(58, 32); g.lineTo(40, 58); g.lineTo(12, 48); g.lineTo(18, 30);
    g.closePath();
    g.fill();
  } else {
    g.beginPath();
    const rg = g.createRadialGradient(32, 32, 0, 32, 32, 30);
    rg.addColorStop(0, 'rgba(255,255,255,1)');
    rg.addColorStop(0.45, 'rgba(255,255,255,.75)');
    rg.addColorStop(1, 'rgba(255,255,255,0)');
    g.fillStyle = rg;
    g.arc(32, 32, 30, 0, Math.PI * 2);
    g.fill();
  }
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  if (THREE.SRGBColorSpace) tex.needsUpdate = true;
  return tex;
}

export function createClimateFx(scene) {
  const rand = mulberry32(20261218);
  const dummy = new THREE.Object3D();
  const color = new THREE.Color();

  function makeSet({ count, w, h, colors, opacity, scale, tex }) {
    const geo = new THREE.PlaneGeometry(w, h);
    const mat = new THREE.MeshBasicMaterial({ color: 0xffffff, map: tex, side: THREE.DoubleSide, transparent: true, opacity, depthWrite: false, toneMapped: false, fog: false, alphaTest: 0.04 });
    const mesh = new THREE.InstancedMesh(geo, mat, count);
    mesh.count = 0; mesh.visible = false; mesh.frustumCulled = false; mesh.renderOrder = 5;
    mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    const data = [];
    for (let i = 0; i < count; i++) {
      mesh.setColorAt(i, color.set(colors[Math.floor(rand() * colors.length)]));
      data.push({
        wx: (rand() * 2 - 1) * 16, wy: 0.3 + rand() * 8.5, wz: -30 + rand() * 34,
        vx: (rand() * 2 - 1) * 0.35, vy: -(0.35 + rand() * 0.55), vz: (rand() * 2 - 1) * 0.25,
        phase: rand() * 6.283, spin: 0.5 + rand() * 1.7, size: scale * (0.7 + rand() * 0.7), sway: 0.4 + rand() * 0.7
      });
    }
    mesh.instanceColor.needsUpdate = true;
    scene.add(mesh);
    return { mesh, data, count };
  }

  const texPetal = makeParticleTex('petal'), texLeaf = makeParticleTex('leaf'), texDebris = makeParticleTex('debris'), texMote = makeParticleTex('mote');
  const petals = makeSet({ count: 88, w: 0.16, h: 0.16, colors: ['#ffc7d9', '#ffe1ec', '#ff9fbe', '#fff3f7', '#ff7fa8'], opacity: 0.95, scale: 1.15, tex: texPetal });
  const leaves = makeSet({ count: 64, w: 0.2, h: 0.2, colors: ['#d29a3a', '#b96a26', '#e0b14b', '#9a5522', '#c9882f'], opacity: 0.95, scale: 1.1, tex: texLeaf });
  const debris = makeSet({ count: 52, w: 0.22, h: 0.18, colors: ['#e9e2d2', '#cfd6da', '#c8a25a', '#9aa5a8', '#ffd7a0'], opacity: 0.8, scale: 1.0, tex: texDebris });
  const motes = makeSet({ count: 40, w: 0.12, h: 0.12, colors: ['#ffe7a8', '#fff2c8', '#ffd98a'], opacity: 0.6, scale: 1.0, tex: texMote });

  const rainbow = makeRainbow();
  scene.add(rainbow);

  let rainbowTimer = 0, rainbowPeak = 18;
  let burstPetals = 0, burstLeaves = 0;
  let lightningCooldown = 3.5;
  let last = { petals: 0, leaves: 0, debris: 0, motes: 0 };
  let lastRainbow = 0;

  function updateSet(set, activeN, dt, time, camera, wind, mode) {
    const n = Math.max(0, Math.min(set.count, activeN));
    set.mesh.visible = n > 0;
    set.mesh.count = n;
    if (!n) return;
    const dims = set.data.length;
    for (let i = 0; i < n; i++) {
      const d = set.data[i];
      let ax = d.vx, ay = d.vy, az = d.vz;
      if (mode === 'debris') {
        ax = 3.8 + d.vx * 2.2; ay = d.vy * 0.35; az = -1.1 + d.vz * 1.4;
        d.wx += (ax + wind * 7.0) * dt; d.wz += az * dt; d.wy += ay * dt;
      } else if (mode === 'mote') {
        d.wx += (ax * 0.3 + Math.sin(time * 0.7 + d.phase) * 0.12) * dt;
        d.wy += (ay * 0.15 + Math.sin(time * 0.9 + d.phase * 1.4) * 0.16) * dt;
        d.wz += az * 0.3 * dt;
      } else {
        const wk = mode === 'petal' ? 1.6 : 1.3;
        d.wx += (ax + wind * 7.5 * wk + Math.sin(time * 1.6 + d.phase) * d.sway) * dt;
        d.wy += (ay + Math.sin(time * 2.1 + d.phase * 1.8) * 0.28) * dt;
        d.wz += (az + Math.cos(time * 1.4 + d.phase) * d.sway * 0.8 - wind * 1.8) * dt;
      }
      // 以相机为中心 28×9×26 盒内循环（取模支持 teleport/高速移动后立即铺满）
      const cx = camera.position.x, cz = camera.position.z;
      const mod = (v, m) => ((v % m) + m) % m;
      d.wx = cx - 14 + mod(d.wx - (cx - 14), 28);
      d.wz = cz - 20 + mod(d.wz - (cz - 20), 26);
      d.wy = 0.06 + mod(d.wy - 0.06, 8.94);
      dummy.position.set(d.wx, d.wy, d.wz);
      const sp = mode === 'debris' ? 3.2 : mode === 'mote' ? 0.25 : 1.0;
      dummy.rotation.set(d.phase + time * d.spin * sp, d.phase * 1.3 + time * d.spin * 0.7 * sp, d.phase * 0.7 + time * d.spin * 0.9 * sp);
      dummy.scale.setScalar(d.size);
      dummy.updateMatrix();
      set.mesh.setMatrixAt(i, dummy.matrix);
    }
    set.mesh.instanceMatrix.needsUpdate = true;
    void dims;
  }

  return {
    meshes: [petals.mesh, leaves.mesh, debris.mesh, motes.mesh, rainbow],
    update(dt, time, camera, opts = {}) {
      const season = opts.season || 'summer';
      const cond = opts.condition || 'clear';
      const tod = opts.time || 'day';
      const wind = Number(opts.wind) || 0;
      const active = opts.active !== false;
      const wet = cond === 'storm' || cond === 'thunder' || cond === 'typhoon';
      if (burstPetals > 0) burstPetals = Math.max(0, burstPetals - dt);
      if (burstLeaves > 0) burstLeaves = Math.max(0, burstLeaves - dt);

      let petalN = 0, leafN = 0, debrisN = 0, moteN = 0;
      if (active) {
        if (burstPetals > 0) petalN = 56;
        else if (season === 'spring') petalN = cond === 'clear' ? 72 : cond === 'cloudy' ? 58 : cond === 'light-rain' ? 24 : cond === 'humid' ? 20 : 0;
        if (burstLeaves > 0) leafN = 46;
        else if (season === 'autumn') leafN = cond === 'clear' || cond === 'cloudy' ? 54 : cond === 'light-rain' ? 22 : wet ? 10 : 6;
        if (cond === 'typhoon') debrisN = 46;
        else if (cond === 'storm') debrisN = 18;
        if (season === 'summer' && (tod === 'day' || tod === 'golden') && (cond === 'clear' || cond === 'cloudy')) moteN = 32;
        else if (season === 'spring' && (tod === 'day' || tod === 'golden') && cond === 'clear') moteN = 20;
      }
      const safeDt = Math.min(0.05, Math.max(0, dt));
      updateSet(petals, petalN, safeDt, time, camera, wind, 'petal');
      updateSet(leaves, leafN, safeDt, time, camera, wind, 'leaf');
      updateSet(debris, debrisN, safeDt, time, camera, wind, 'debris');
      updateSet(motes, moteN, safeDt, time, camera, wind, 'mote');
      last = { petals: petalN, leaves: leafN, debris: debrisN, motes: moteN };

      // 闪电：雷暴/暴雨时随机触发（返回给 main 做画面闪白 + 雷鸣 + 瞬时补光）
      let lightning = false;
      if (active && opts.lightning && !opts.paused) {
        lightningCooldown -= dt;
        if (lightningCooldown <= 0) {
          lightningCooldown = (cond === 'thunder' ? 4.5 : 7.5) + rand() * 5.5;
          lightning = true;
        }
      } else if (!active || !opts.lightning) {
        lightningCooldown = Math.max(lightningCooldown, 2.2);
      }

      // 彩虹
      if (rainbowTimer > 0) {
        rainbowTimer = Math.max(0, rainbowTimer - dt);
        const k = Math.min(1, (rainbowPeak - rainbowTimer) / 1.5) * Math.min(1, rainbowTimer / 2.5);
        rainbow.material.uniforms.uOpacity.value = Math.max(0, k) * 0.85;
        rainbow.visible = true;
        rainbow.position.set(camera.position.x, 0, camera.position.z - 105);
      } else {
        rainbow.visible = false;
        rainbow.material.uniforms.uOpacity.value = 0;
      }
      lastRainbow = rainbowTimer;
      return { lightning, counts: last, rainbow: rainbowTimer > 0, rainbowSec: +rainbowTimer.toFixed(2) };
    },
    burst(kind) {
      if (kind === 'petals' || kind === 'petal') burstPetals = 6.0;
      else if (kind === 'leaves' || kind === 'leaf') burstLeaves = 6.0;
    },
    setRainbow(sec = 18) { rainbowPeak = Math.max(1, sec); rainbowTimer = rainbowPeak; },
    forceLightning() { lightningCooldown = 0.05; },
    state() { return { ...last, rainbowSec: +lastRainbow.toFixed(2), rainbowVisible: rainbow.visible }; }
  };
}