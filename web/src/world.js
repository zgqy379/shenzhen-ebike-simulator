import * as THREE from 'three';

// 参考系契约：1 单位 = 1 米；+Y 向上；前进方向 = -Z；地面 y = 0。
export const ROAD = { length: 480, period: 40, halfWidth: 8 };

const COLORS = {
  sky: 0x0b1216,
  asphalt: 0x14181b,
  bikeLane: 0x171c20,
  sidewalk: 0x23282d,
  curb: 0x3a4148,
  fence: 0x8a929a,
  marking: 0xd7dde2,
  building: 0x1b2026,
  lamp: 0xffb020,
  teal: 0x2ec4b6,
  warm: 0xff8a3d
};

function makeEnvTexture() {
  const c = document.createElement('canvas');
  c.width = 512; c.height = 256;
  const g = c.getContext('2d');
  const grad = g.createLinearGradient(0, 0, 0, 256);
  grad.addColorStop(0, '#0A1A24');
  grad.addColorStop(0.45, '#1E4652');
  grad.addColorStop(0.56, '#C4643A');
  grad.addColorStop(0.62, '#3A2A22');
  grad.addColorStop(1, '#0E1114');
  g.fillStyle = grad; g.fillRect(0, 0, 512, 256);
  const tex = new THREE.CanvasTexture(c);
  tex.mapping = THREE.EquirectangularReflectionMapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function makeWindowTexture() {
  const c = document.createElement('canvas');
  c.width = 256; c.height = 256;
  const g = c.getContext('2d');
  g.fillStyle = '#0d1013'; g.fillRect(0, 0, 256, 256);
  const warm = ['#ffd9a0', '#ffb020', '#ff8a3d', '#9fe8ff', '#e8f4ff'];
  for (let y = 6; y < 250; y += 18) {
    for (let x = 6; x < 250; x += 14) {
      if (Math.random() < 0.42) {
        g.fillStyle = warm[(Math.random() * warm.length) | 0];
        g.globalAlpha = 0.35 + Math.random() * 0.6;
        g.fillRect(x, y, 8, 10);
      }
    }
  }
  g.globalAlpha = 1;
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function makeDashTexture() {
  const c = document.createElement('canvas');
  c.width = 32; c.height = 128;
  const g = c.getContext('2d');
  g.clearRect(0, 0, 32, 128);
  g.fillStyle = '#d7dde2';
  g.fillRect(10, 0, 12, 64);
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(1, ROAD.length / 8);
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function makeGlowTexture() {
  const c = document.createElement('canvas');
  c.width = 64; c.height = 64;
  const g = c.getContext('2d');
  const grad = g.createRadialGradient(32, 32, 2, 32, 32, 31);
  grad.addColorStop(0, 'rgba(255,190,110,.95)');
  grad.addColorStop(0.45, 'rgba(255,170,80,.35)');
  grad.addColorStop(1, 'rgba(255,150,60,0)');
  g.fillStyle = grad; g.fillRect(0, 0, 64, 64);
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function makeSignTexture(hue) {
  const c = document.createElement('canvas');
  c.width = 128; c.height = 64;
  const g = c.getContext('2d');
  g.fillStyle = 'rgba(8,10,12,.9)'; g.fillRect(0, 0, 128, 64);
  g.strokeStyle = hue; g.lineWidth = 3; g.strokeRect(3, 3, 122, 58);
  g.fillStyle = hue;
  // 抽象字形，不写真实文字与品牌
  for (let i = 0; i < 3; i++) {
    const x = 18 + i * 34;
    g.fillRect(x, 18, 20, 4);
    g.fillRect(x, 26, 4, 18);
    g.fillRect(x + 16, 26, 4, 18);
    g.fillRect(x, 44, 20, 4);
  }
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

export function createWorld(scene, renderer, params) {
  scene.background = new THREE.Color(COLORS.sky);
  scene.fog = new THREE.Fog(COLORS.sky, 35, 190);

  // 环境贴图：给湿地面与金属提供反射
  const pmrem = new THREE.PMREMGenerator(renderer);
  const env = pmrem.fromEquirectangular(makeEnvTexture()).texture;
  scene.environment = env;
  pmrem.dispose();

  const hemi = new THREE.HemisphereLight(0x7fb6c9, 0x1a1d20, 0.55);
  scene.add(hemi);
  const sun = new THREE.DirectionalLight(0xffb07a, 1.15);
  sun.position.set(26, 22, 18);
  sun.castShadow = true;
  sun.shadow.mapSize.set(1024, 1024);
  sun.shadow.camera.near = 1; sun.shadow.camera.far = 90;
  sun.shadow.camera.left = -36; sun.shadow.camera.right = 36;
  sun.shadow.camera.top = 36; sun.shadow.camera.bottom = -36;
  sun.shadow.bias = -0.0005;
  scene.add(sun, sun.target);
  const fill = new THREE.DirectionalLight(0x4d7f9e, 0.35);
  fill.position.set(-18, 12, -24);
  scene.add(fill);

  const root = new THREE.Group();
  scene.add(root);

  // ---------- 地面与道路 ----------
  const ground = new THREE.Mesh(
    new THREE.PlaneGeometry(2400, 2400),
    new THREE.MeshStandardMaterial({ color: 0x0d1013, roughness: 0.9, metalness: 0 })
  );
  ground.rotation.x = -Math.PI / 2; ground.position.y = -0.03; ground.receiveShadow = true;
  root.add(ground);

  const roadMat = new THREE.MeshStandardMaterial({ color: COLORS.asphalt, roughness: 0.3, metalness: 0.22, envMapIntensity: 1.1 });
  const road = new THREE.Mesh(new THREE.PlaneGeometry(8.4, ROAD.length), roadMat);
  road.rotation.x = -Math.PI / 2; road.position.set(2.9, 0, -ROAD.length / 2 + 40); road.receiveShadow = true;
  root.add(road);

  const laneMat = new THREE.MeshStandardMaterial({ color: COLORS.bikeLane, roughness: 0.34, metalness: 0.18, envMapIntensity: 1 });
  const lane = new THREE.Mesh(new THREE.PlaneGeometry(2.2, ROAD.length), laneMat);
  lane.rotation.x = -Math.PI / 2; lane.position.set(0, 0.006, -ROAD.length / 2 + 40); lane.receiveShadow = true;
  root.add(lane);

  // 人行道 + 路缘
  const walkMat = new THREE.MeshStandardMaterial({ color: COLORS.sidewalk, roughness: 0.75, metalness: 0.05 });
  const walk = new THREE.Mesh(new THREE.BoxGeometry(3.0, 0.14, ROAD.length), walkMat);
  walk.position.set(-2.7, 0.07, -ROAD.length / 2 + 40); walk.receiveShadow = true;
  root.add(walk);
  const curb = new THREE.Mesh(new THREE.BoxGeometry(0.16, 0.15, ROAD.length), new THREE.MeshStandardMaterial({ color: COLORS.curb, roughness: 0.7 }));
  curb.position.set(-1.28, 0.075, -ROAD.length / 2 + 40);
  root.add(curb);

  // 车道线：自行车道边线（实线）+ 机动车道虚线
  const edgeMat = new THREE.MeshBasicMaterial({ color: COLORS.marking, transparent: true, opacity: 0.8 });
  const edge = new THREE.Mesh(new THREE.PlaneGeometry(0.1, ROAD.length), edgeMat);
  edge.rotation.x = -Math.PI / 2; edge.position.set(-1.12, 0.012, -ROAD.length / 2 + 40);
  root.add(edge);
  const dash = new THREE.Mesh(new THREE.PlaneGeometry(0.12, ROAD.length), new THREE.MeshBasicMaterial({ map: makeDashTexture(), transparent: true, opacity: 0.75 }));
  dash.rotation.x = -Math.PI / 2; dash.position.set(4.1, 0.012, -ROAD.length / 2 + 40);
  root.add(dash);

  // ---------- 护栏 ----------
  const postGeo = new THREE.BoxGeometry(0.06, 0.95, 0.06);
  const postMat = new THREE.MeshStandardMaterial({ color: COLORS.fence, roughness: 0.45, metalness: 0.6 });
  const postCount = Math.floor(ROAD.length / 2.5);
  const posts = new THREE.InstancedMesh(postGeo, postMat, postCount);
  const m = new THREE.Matrix4();
  for (let i = 0; i < postCount; i++) {
    m.makeTranslation(1.16, 0.475, 40 - i * 2.5);
    posts.setMatrixAt(i, m);
  }
  posts.instanceMatrix.needsUpdate = true; posts.castShadow = true;
  root.add(posts);
  for (const y of [0.45, 0.88]) {
    const rail = new THREE.Mesh(new THREE.BoxGeometry(0.05, 0.05, ROAD.length), postMat);
    rail.position.set(1.16, y, -ROAD.length / 2 + 40);
    root.add(rail);
  }

  // ---------- 建筑 ----------
  // 布局必须以 ROAD.length（480 m）为周期，否则跨接缝时建筑会跳变。
  // 做法：每栋建筑的位置 / 尺寸 / 立面只由「侧 + 序号」决定（不再用随机流），
  // 同一排复制两圈，第二圈整体偏移 480 m —— 接缝两侧内容严格对齐。
  const BUILDING_STEP = 24;                                   // 间距整除 480
  const BUILDINGS_PER_CYCLE = ROAD.length / BUILDING_STEP;    // 20 栋 / 圈
  const BUILDING_CYCLES = 2;
  // 确定性哈希：同一个序号永远得到同一组参数（跨圈一致）
  function hash01(i) {
    let x = Math.imul(i ^ 0x9e3779b9, 0x85ebca6b) >>> 0;
    x ^= x >>> 13; x = Math.imul(x, 0xc2b2ae35) >>> 0; x ^= x >>> 16;
    return (x >>> 0) / 4294967296;
  }
  const boxGeo = new THREE.BoxGeometry(1, 1, 1);
  const winTex = makeWindowTexture();
  const facades = [0, 1, 2, 3].map(i => {
    const t = winTex.clone();
    t.needsUpdate = true;
    t.repeat.set(2 + i, 3 + i);
    return new THREE.MeshStandardMaterial({ color: COLORS.building, roughness: 0.85, metalness: 0.05, emissive: 0xffffff, emissiveMap: t, emissiveIntensity: 0.55 });
  });
  const buildings = [];
  let seed = 7;
  const rand = () => { seed = (seed * 16807) % 2147483647; return seed / 2147483647; };
  for (let side of [-1, 1]) {
    for (let k = 0; k < BUILDINGS_PER_CYCLE; k++) {
      const s = (side < 0 ? 0 : 1000) + k;
      const w = 9 + hash01(s) * 8, d = 9 + hash01(s + 7) * 8, height = 9 + hash01(s + 13) * 20;
      const zOffset = hash01(s + 29) * 10;                        // 随机偏移，但由序号决定 → 周期内重复
      const facade = facades[Math.floor(hash01(s + 41) * facades.length) % facades.length];
      for (let c = 0; c < BUILDING_CYCLES; c++) {
        const z = 36 - BUILDING_STEP * k - zOffset - ROAD.length * c;
        const b = new THREE.Mesh(boxGeo, facade);
        b.scale.set(w, height, d);
        b.position.set(side < 0 ? -6.5 - w / 2 : 8.8 + w / 2, height / 2, z);
        b.castShadow = true; b.receiveShadow = true;
        root.add(b);
        buildings.push({ side, k, cycle: c, z, w, h: height, d });
      }
    }
  }

  // 远景天际线
  for (let i = 0; i < 14; i++) {
    const h = 30 + rand() * 50;
    const b = new THREE.Mesh(boxGeo, facades[0]);
    b.scale.set(10 + rand() * 10, h, 10);
    b.position.set((rand() - 0.5) * 160, h / 2, -180 - rand() * 160);
    root.add(b);
  }

  // ---------- 店招 ----------
  const signColors = ['#2EC4B6', '#FF8A3D', '#FFB020', '#5FD38D', '#4DA3FF'];
  for (let i = 0; i < 10; i++) {
    const tex = makeSignTexture(signColors[i % signColors.length]);
    const sign = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 1.3), new THREE.MeshBasicMaterial({ map: tex, transparent: true }));
    const left = i % 2 === 0;
    sign.position.set(left ? -6.4 : 8.7, 3.2 + (i % 3) * 1.4, 20 - i * 48);
    sign.rotation.y = left ? Math.PI / 2 : -Math.PI / 2;
    root.add(sign);
  }

  // ---------- 路灯 ----------
  const lampCount = Math.floor(ROAD.length / 20);
  const poleGeo = new THREE.CylinderGeometry(0.06, 0.08, 6.4, 8);
  const poleMat = new THREE.MeshStandardMaterial({ color: 0x3c434a, roughness: 0.5, metalness: 0.5 });
  const poles = new THREE.InstancedMesh(poleGeo, poleMat, lampCount);
  const headGeo = new THREE.BoxGeometry(0.7, 0.12, 0.32);
  const headMat = new THREE.MeshStandardMaterial({ color: 0x2a2f34, emissive: COLORS.lamp, emissiveIntensity: 2.2 });
  const heads = new THREE.InstancedMesh(headGeo, headMat, lampCount);
  const glowPos = [];
  for (let i = 0; i < lampCount; i++) {
    const z = 34 - i * 20;
    m.makeTranslation(-2.55, 3.2, z); poles.setMatrixAt(i, m);
    m.makeTranslation(-2.2, 6.42, z); heads.setMatrixAt(i, m);
    glowPos.push(-2.2, 6.35, z);
  }
  poles.instanceMatrix.needsUpdate = true; heads.instanceMatrix.needsUpdate = true;
  poles.castShadow = true;
  root.add(poles, heads);
  const glowGeo = new THREE.BufferGeometry();
  glowGeo.setAttribute('position', new THREE.Float32BufferAttribute(glowPos, 3));
  const glow = new THREE.Points(glowGeo, new THREE.PointsMaterial({ map: makeGlowTexture(), size: 3.4, transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, color: 0xffc26e }));
  root.add(glow);

  // ---------- 积水 ----------
  const puddleMat = new THREE.MeshStandardMaterial({ color: 0x0a0d10, roughness: 0.05, metalness: 0.55, envMapIntensity: 1.4, transparent: true, opacity: 0.88 });
  const puddleGeo = new THREE.CircleGeometry(1, 20);
  // 480 / 30 = 16，位置与形状用 i 决定，整组在循环接缝处完全重复
  for (let i = 0; i < 16; i++) {
    const p = new THREE.Mesh(puddleGeo, puddleMat);
    p.rotation.x = -Math.PI / 2;
    p.scale.set(0.7 + ((i * 37) % 16) / 10, 0.4 + ((i * 13) % 8) / 10, 1);
    p.position.set(-0.4 + ((i * 29) % 55) / 10, 0.009, 24 - i * 30);
    root.add(p);
  }

  // ---------- 雨（需求 4.3 天气：雨丝 / 雨幕） ----------
  const RAIN_COUNT = 1200;
  const rainPos = new Float32Array(RAIN_COUNT * 3);
  for (let i = 0; i < RAIN_COUNT; i++) {
    rainPos[i * 3] = (Math.random() - 0.5) * 50;
    rainPos[i * 3 + 1] = Math.random() * 20;
    rainPos[i * 3 + 2] = (Math.random() - 0.5) * 80 - 20;
  }
  const rainGeo = new THREE.BufferGeometry();
  rainGeo.setAttribute('position', new THREE.BufferAttribute(rainPos, 3));
  const rainMat = new THREE.PointsMaterial({ color: 0xbfd8e8, size: 0.07, transparent: true, opacity: 0.5, depthWrite: false });
  const rain = new THREE.Points(rainGeo, rainMat);
  rain.visible = false;
  rain.frustumCulled = false;
  root.add(rain);

  // ---------- 天气 / 时段预设（需求 4.3）→ 画面 ----------
  const SKY = { clear: 0x0b1216, rain: 0x0d141a, storm: 0x151b20, night: 0x04070a };
  function applyWeather() {
    const v = params.values;
    scene.background = new THREE.Color(SKY[params.weather] ?? COLORS.sky);
    scene.fog.far = v.fogFar;
    hemi.intensity = 0.55 * v.ambientBoost;
    sun.intensity = 1.15 * v.ambientBoost;
    headMat.emissiveIntensity = 2.2 * v.lampBoost;
    roadMat.roughness = 0.3 - 0.24 * v.wetness;
    roadMat.envMapIntensity = 1.1 + 0.8 * v.wetness;
    laneMat.roughness = 0.34 - 0.28 * v.wetness;
    laneMat.envMapIntensity = 1 + 0.8 * v.wetness;
    puddleMat.opacity = 0.55 + 0.43 * v.wetness;
    rain.visible = v.rainAmount > 0.02;
    rainMat.opacity = 0.55 * v.rainAmount;
    rainGeo.setDrawRange(0, Math.floor(RAIN_COUNT * v.rainAmount));
  }
  applyWeather();

  return {
    // 建筑布局（副本）：自动检查用它验证 480 m 周期一致性
    buildings: () => buildings.map(b => ({ ...b })),
    update(dt, playerState) {
      // 阴影跟随玩家，保持有限的阴影范围
      sun.target.position.set(playerState.x, 0, playerState.z);
      sun.position.set(playerState.x + 26, 22, playerState.z + 18);
      sun.target.updateMatrixWorld();
      // 雨：整体跟随玩家，雨点循环下落
      if (rain.visible) {
        const arr = rainGeo.attributes.position.array;
        for (let i = 1; i < arr.length; i += 3) {
          arr[i] -= 16 * dt;
          if (arr[i] < 0) arr[i] += 20;
        }
        rainGeo.attributes.position.needsUpdate = true;
        rain.position.set(playerState.x, 0, playerState.z);
      }
    }
  };
}
