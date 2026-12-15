import * as THREE from 'three';
import { mulberry32, canvas2d, makeTexture, makeFacade, makeNeonTexture, makeNeonMaterial } from './textures.js';

/* ------------------------------------------------------------------ *
 * 街道骨架：一条南北向的深圳城中村次干道
 * 参照需求 9.2 的资产清单与 6.x 的 S5 城中村入口段落：
 * 握手楼、空调外机、晾衣杆、底商招牌、护栏、隔离柱、跨街电线。
 * 目标是「一眼能看出是深圳街景 + 有纵深」，不是空旷平面。
 * 重复物件一律用 InstancedMesh，把 draw call 压在百级以内。
 * ------------------------------------------------------------------ */

const P = Math.PI / 2;

export function buildStreet(scene, renderer, seed = 20261214) {
  const rnd = mulberry32(seed);
  const refs = {
    neonMaterials: [],      // 霓虹自发光材质（受 neonIntensity 控制）
    facadeMaterials: [],    // 建筑贴图材质（受 facadeLit 控制窗户自发光）
    lampPoolMaterials: [],
  };

  const dummy = new THREE.Object3D();
  const inst = (geo, mat, count) => {
    const m = new THREE.InstancedMesh(geo, mat, count);
    m.instanceMatrix.setUsage(THREE.StaticDrawUsage);
    scene.add(m);
    return m;
  };

  /* ---------------- 人行道 / 路缘 ---------------- */
  const curbMat = new THREE.MeshStandardMaterial({ color: 0x6e7379, roughness: 0.85 });
  const walkTex = (() => {
    const S = 256; const [c, g] = canvas2d(S, S);
    g.fillStyle = '#55585c'; g.fillRect(0, 0, S, S);
    for (let y = 0; y < S; y += 32) for (let x = 0; x < S; x += 32) {
      g.fillStyle = `rgba(${88 + rnd() * 44},${90 + rnd() * 40},${92 + rnd() * 38},0.55)`;
      g.fillRect(x + 1, y + 1, 30, 30);
    }
    const t = makeTexture(c, true, renderer);
    t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(2, 22);
    return t;
  })();
  const walkMat = new THREE.MeshStandardMaterial({ map: walkTex, color: 0xb8bcc0, roughness: 0.8 });
  for (const sx of [-1, 1]) {
    const walk = new THREE.Mesh(new THREE.BoxGeometry(5.2, 0.18, 260), walkMat);
    walk.position.set(sx * 13.6, 0.09, -80); walk.receiveShadow = true; scene.add(walk);
    const curb = new THREE.Mesh(new THREE.BoxGeometry(0.34, 0.26, 260), curbMat);
    curb.position.set(sx * 11.1, 0.13, -80); curb.receiveShadow = true; scene.add(curb);
  }

  /* ---------------- 标线（实例化） ---------------- */
  const paintW = new THREE.MeshStandardMaterial({ color: 0xd8dce0, roughness: 0.55, metalness: 0.05 });
  const paintY = new THREE.MeshStandardMaterial({ color: 0xb99a3e, roughness: 0.5, metalness: 0.08 });
  const whiteSpots = [];
  const yellowSpots = [];
  for (let z = 16; z > -140; z -= 9) {           // 中心双黄虚线
    yellowSpots.push([-0.24, z], [0.24, z]);
  }
  for (const z of [8, -22]) {                    // 导向箭头
    whiteSpots.push([-3.2, z, 0.5, 2.4], [-3.2, z + 1.6, 1.5, 0.5]);
  }
  for (const z of [16, -34]) {                   // 两处斑马线
    for (let x = -5.0; x <= 5.0; x += 1.35) whiteSpots.push([x, z, 0.6, 3.6]);
  }
  const whiteMesh = inst(new THREE.BoxGeometry(1, 0.02, 1), paintW, whiteSpots.length);
  whiteSpots.forEach((s, i) => {
    dummy.position.set(s[0], 0.014, s[1]);
    dummy.scale.set(s[2], 1, s[3]);
    dummy.updateMatrix(); whiteMesh.setMatrixAt(i, dummy.matrix);
  });
  whiteMesh.instanceMatrix.needsUpdate = true;
  const yellowMesh = inst(new THREE.BoxGeometry(0.16, 0.02, 4.2), paintY, yellowSpots.length);
  yellowSpots.forEach((s, i) => {
    dummy.position.set(s[0], 0.014, s[1]); dummy.scale.set(1, 1, 1);
    dummy.updateMatrix(); yellowMesh.setMatrixAt(i, dummy.matrix);
  });
  yellowMesh.instanceMatrix.needsUpdate = true;
  // 车道边缘白实线
  const edgeMat = new THREE.MeshStandardMaterial({ color: 0xd8dce0, roughness: 0.55, metalness: 0.05 });
  for (const sx of [-1, 1]) {
    const line = new THREE.Mesh(new THREE.BoxGeometry(0.16, 0.02, 260), edgeMat);
    line.position.set(sx * 5.2, 0.014, -80); scene.add(line);
  }

  /* ---------------- 护栏 + 隔离柱 ---------------- */
  const railMat = new THREE.MeshStandardMaterial({ color: 0x9aa0a6, roughness: 0.45, metalness: 0.6 });
  const postSpots = [];
  for (const sx of [-1, 1]) for (let z = 14; z > -60; z -= 2.4) postSpots.push([sx * 10.8, z]);
  const postMesh = inst(new THREE.BoxGeometry(0.08, 0.95, 0.08), railMat, postSpots.length);
  postSpots.forEach((s, i) => {
    dummy.position.set(s[0], 0.62, s[1]); dummy.scale.set(1, 1, 1);
    dummy.updateMatrix(); postMesh.setMatrixAt(i, dummy.matrix);
  });
  postMesh.instanceMatrix.needsUpdate = true;
  postMesh.castShadow = true;
  for (const sx of [-1, 1]) {
    for (const h of [0.9, 0.5]) {
      const bar = new THREE.Mesh(new THREE.BoxGeometry(0.07, 0.07, 74), railMat);
      bar.position.set(sx * 10.8, h, -23); scene.add(bar);
    }
  }
  const bollardSpots = [];
  for (const sx of [-1, 1]) for (let z = -6; z > -44; z -= 3.0) bollardSpots.push([sx * 9.4, z]);
  const bollardMesh = inst(new THREE.CylinderGeometry(0.075, 0.09, 0.9, 10),
    new THREE.MeshStandardMaterial({ color: 0xb9bec3, roughness: 0.5 }), bollardSpots.length);
  const bandMesh = inst(new THREE.CylinderGeometry(0.082, 0.082, 0.16, 10),
    new THREE.MeshStandardMaterial({ color: 0xffffff, emissive: 0xff2f4d, emissiveIntensity: 0.0, roughness: 0.4 }), bollardSpots.length);
  bollardSpots.forEach((s, i) => {
    dummy.position.set(s[0], 0.45, s[1]); dummy.scale.set(1, 1, 1);
    dummy.updateMatrix(); bollardMesh.setMatrixAt(i, dummy.matrix);
    dummy.position.set(s[0], 0.68, s[1]);
    dummy.updateMatrix(); bandMesh.setMatrixAt(i, dummy.matrix);
  });
  bollardMesh.instanceMatrix.needsUpdate = true;
  bandMesh.instanceMatrix.needsUpdate = true;
  refs.bandMat = bandMesh.material;

  /* ---------------- 建筑：两侧握手楼 + 远景楼群 ---------------- */
  const buildingBody = new THREE.MeshStandardMaterial({ color: 0x2a2d33, roughness: 0.88, metalness: 0.06 });
  const wallTones = ['#3a3d42', '#4a443c', '#33383a', '#454038', '#2f3438'];
  function building(x, z, w, d, h, wall) {
    const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), buildingBody.clone());
    const { map, emissive } = makeFacade(rnd, { wall }, renderer);
    m.material.map = map;
    m.material.emissiveMap = emissive;
    m.material.emissive = new THREE.Color(0xffd9a8);
    m.material.emissiveIntensity = 0.0;
    m.position.set(x, h / 2, z);
    m.castShadow = true; m.receiveShadow = true;
    scene.add(m);
    refs.facadeMaterials.push(m.material);
    return m;
  }
  const rows = [
    { sx: -1, list: [[-18.5, 8, 9, 12, 22], [-19.5, -6, 10, 13, 26], [-20, -20, 9, 12, 30], [-21, -34, 11, 14, 34], [-20.5, -50, 10, 13, 38]] },
    { sx: 1, list: [[18.5, 4, 9, 12, 20], [19.5, -10, 10, 13, 28], [20, -26, 9, 12, 33], [21, -42, 11, 14, 37]] },
  ];
  for (const row of rows) {
    for (const [x, z, w, d, h] of row.list) {
      building(x, z, w, d, h, wallTones[Math.floor(rnd() * wallTones.length)]);
    }
  }
  for (let i = 0; i < 7; i++) {
    building(-46 + i * 16, -78 - rnd() * 14, 12 + rnd() * 6, 12, 26 + rnd() * 22, wallTones[i % wallTones.length]);
  }

  /* ---------------- 楼体附件：空调外机、晾衣杆与衣服 ---------------- */
  const acSpots = [];
  for (const row of rows) {
    for (const [x, z, w, dd, h] of row.list) {
      const face = x - row.sx * (w / 2);
      for (let k = 0; k < 12; k++) {
        acSpots.push([face - row.sx * 0.32, 4 + Math.floor(rnd() * (h - 6)), z + (rnd() - 0.5) * (dd - 2), row.sx]);
      }
    }
  }
  const acMesh = inst(new THREE.BoxGeometry(0.9, 0.7, 0.6),
    new THREE.MeshStandardMaterial({ color: 0xc6cacd, roughness: 0.6, metalness: 0.25 }), acSpots.length);
  acSpots.forEach((s, i) => {
    dummy.position.set(s[0], s[1], s[2]);
    dummy.rotation.set(0, s[3] > 0 ? 0 : Math.PI, 0);
    dummy.scale.set(1, 1, 1);
    dummy.updateMatrix(); acMesh.setMatrixAt(i, dummy.matrix);
  });
  acMesh.instanceMatrix.needsUpdate = true;

  const rodSpots = [];
  const clothGroups = new Map();       // 颜色 → 位置数组（每种颜色一个 InstancedMesh）
  const clothColors = [0xd94f6a, 0x4f8fd9, 0xe0c04f, 0x5fd38d, 0xd9d9dd, 0xe07a3d];
  for (const row of rows) {
    for (const [x, z, w, dd, h] of row.list) {
      const face = x - row.sx * (w / 2);
      for (let k = 0; k < 3; k++) {
        const y = 5 + Math.floor(rnd() * (h - 8));
        const off = (rnd() - 0.5) * (dd - 3);
        rodSpots.push([face - row.sx * 0.75, y, z + off]);
        for (let c = 0; c < 2 + Math.floor(rnd() * 2); c++) {
          const ci = Math.floor(rnd() * clothColors.length);
          if (!clothGroups.has(ci)) clothGroups.set(ci, []);
          clothGroups.get(ci).push([face - row.sx * 0.75, y - 0.45, z + off - 0.4 + c * 0.5, row.sx]);
        }
      }
    }
  }
  const rodMesh = inst(new THREE.CylinderGeometry(0.035, 0.035, 1.5, 6),
    new THREE.MeshStandardMaterial({ color: 0x8b9096, roughness: 0.6, metalness: 0.4 }), rodSpots.length);
  rodSpots.forEach((s, i) => {
    dummy.position.set(s[0], s[1], s[2]);
    dummy.rotation.set(0, 0, P); dummy.scale.set(1, 1, 1);
    dummy.updateMatrix(); rodMesh.setMatrixAt(i, dummy.matrix);
  });
  rodMesh.instanceMatrix.needsUpdate = true;
  for (const [ci, list] of clothGroups) {
    const cm = inst(new THREE.PlaneGeometry(0.55, 0.8),
      new THREE.MeshStandardMaterial({ color: clothColors[ci], roughness: 0.95, side: THREE.DoubleSide }), list.length);
    list.forEach((s, i) => {
      dummy.position.set(s[0], s[1], s[2]);
      dummy.rotation.set(0, s[3] > 0 ? -P : P, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix(); cm.setMatrixAt(i, dummy.matrix);
    });
    cm.instanceMatrix.needsUpdate = true;
  }

  /* ---------------- 霓虹招牌 ---------------- */
  function neonSign(text, colorHex, hdr, w, h, pos, rotY, vertical = false) {
    const canvas = makeNeonTexture(text, colorHex, vertical);
    const mat = makeNeonMaterial(null, hdr, 1.0);
    mat.uniforms.uMap.value = makeTexture(canvas, true, renderer);
    const m = new THREE.Mesh(new THREE.PlaneGeometry(w, h), mat);
    m.position.set(pos[0], pos[1], pos[2]);
    m.rotation.y = rotY;
    scene.add(m);
    refs.neonMaterials.push(mat);
    return m;
  }
  neonSign('深巷小食', '#ff4d4d', [1.0, 0.22, 0.18], 5.2, 1.6, [13.9, 5.0, 2], -P);
  neonSign('便利店', '#5bff9b', [0.28, 1.0, 0.48], 4.0, 1.3, [13.9, 4.2, -7], -P);
  neonSign('深 城 夜 宵', '#ff3fb0', [1.0, 0.18, 0.62], 1.8, 6.0, [12.6, 9.2, -13], -P, true);
  neonSign('手机维修', '#ffb02e', [1.0, 0.62, 0.12], 4.4, 1.4, [13.9, 6.2, -18], -P);
  neonSign('五金电器', '#3fe6ff', [0.16, 0.86, 1.0], 5.0, 1.5, [13.9, 4.6, -32], -P);
  neonSign('按摩', '#3fe6ff', [0.16, 0.86, 1.0], 1.5, 4.6, [-13.4, 8.4, 3], P, true);
  neonSign('汽修', '#ffb02e', [1.0, 0.62, 0.12], 2.4, 2.4, [-13.9, 6.0, -8], P);
  neonSign('大排档', '#ff8a3d', [1.0, 0.48, 0.14], 4.8, 1.5, [-13.9, 4.4, -22], P);
  neonSign('美发', '#ff3fb0', [1.0, 0.18, 0.62], 3.6, 1.4, [-13.9, 5.6, -36], P);
  neonSign('客家菜', '#ffd23f', [1.0, 0.78, 0.18], 4.0, 1.3, [4.6, 7.4, -26], 0);

  /* ---------------- 路灯：灯头自发光 + 光锥 + 地面光斑（实例化） ---------------- */
  const poleMat = new THREE.MeshStandardMaterial({ color: 0x2c3037, roughness: 0.6, metalness: 0.5 });
  const lampHeadMat = new THREE.MeshStandardMaterial({
    color: 0x241f18, emissive: 0xffb066, emissiveIntensity: 0.0, roughness: 0.4,
  });
  const coneMat = new THREE.ShaderMaterial({
    transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, side: THREE.DoubleSide, fog: false,
    uniforms: { uColor: { value: new THREE.Color(0xffb066) }, uStrength: { value: 0.0 } },
    vertexShader: `
      varying vec2 vUv;
      void main(){
        vUv = uv;
        vec4 mv = vec4(position, 1.0);
        #ifdef USE_INSTANCING
          mv = instanceMatrix * mv;
        #endif
        gl_Position = projectionMatrix * modelViewMatrix * mv;
      }`,
    fragmentShader: `
      uniform vec3 uColor; uniform float uStrength; varying vec2 vUv;
      void main(){
        float fall = pow(1.0 - vUv.y, 2.0);
        float a = fall * uStrength;
        if (a < 0.002) discard;
        gl_FragColor = vec4(uColor * a, a);
      }`,
  });
  const lampSpots = [];
  for (const sx of [-1, 1]) for (const z of [10, -6, -22, -38]) lampSpots.push([sx, z]);
  const lampPole = inst(new THREE.CylinderGeometry(0.09, 0.13, 6.2, 8), poleMat, lampSpots.length);
  const lampArm = inst(new THREE.BoxGeometry(1.9, 0.1, 0.1), poleMat, lampSpots.length);
  const lampHead = inst(new THREE.BoxGeometry(0.62, 0.18, 0.36), lampHeadMat, lampSpots.length);
  const lampCone = inst(new THREE.ConeGeometry(1.5, 5.9, 20, 1, true), coneMat, lampSpots.length);
  const poolTex = (() => {
    const [c, g] = canvas2d(128, 128);
    const rg = g.createRadialGradient(64, 64, 0, 64, 64, 64);
    rg.addColorStop(0, 'rgba(255,255,255,0.9)');
    rg.addColorStop(0.5, 'rgba(255,255,255,0.25)');
    rg.addColorStop(1, 'rgba(255,255,255,0)');
    g.fillStyle = rg; g.fillRect(0, 0, 128, 128);
    return makeTexture(c, true, renderer);
  })();
  const poolMat = new THREE.MeshBasicMaterial({
    map: poolTex, color: 0xffa557, transparent: true, blending: THREE.AdditiveBlending,
    depthWrite: false, opacity: 0.0,
  });
  const lampPool = inst(new THREE.PlaneGeometry(6.4, 6.4), poolMat, lampSpots.length);
  lampSpots.forEach((s, i) => {
    const sx = s[0], z = s[1];
    dummy.position.set(sx * 10.2, 3.1, z); dummy.rotation.set(0, 0, 0); dummy.scale.set(1, 1, 1);
    dummy.updateMatrix(); lampPole.setMatrixAt(i, dummy.matrix);
    dummy.position.set(sx * 9.3, 6.1, z);
    dummy.updateMatrix(); lampArm.setMatrixAt(i, dummy.matrix);
    dummy.position.set(sx * 8.45, 6.0, z);
    dummy.updateMatrix(); lampHead.setMatrixAt(i, dummy.matrix);
    dummy.position.set(sx * 8.45, 3.1, z);
    dummy.updateMatrix(); lampCone.setMatrixAt(i, dummy.matrix);
    dummy.position.set(sx * 8.45, 0.03, z); dummy.rotation.set(-P, 0, 0);
    dummy.updateMatrix(); lampPool.setMatrixAt(i, dummy.matrix);
  });
  for (const m of [lampPole, lampArm, lampHead, lampCone, lampPool]) m.instanceMatrix.needsUpdate = true;
  lampPole.castShadow = true;
  refs.lampHeadMat = lampHeadMat;
  refs.coneMat = coneMat;
  refs.lampPoolMat = poolMat;

  /* ---------------- 跨街电线（合到一条 LineSegments） ---------------- */
  const wirePts = [];
  for (let k = 0; k < 7; k++) {
    const z = 2 - k * 11 + rnd() * 4;
    const y = 8.5 + rnd() * 4.5;
    const sag = 1.4 + rnd() * 1.6;
    let prev = null;
    for (let i = 0; i <= 12; i++) {
      const t = i / 12;
      const p = new THREE.Vector3(-11 + t * 22, y - Math.sin(t * Math.PI) * sag, z + Math.sin(t * 3.1) * 0.3);
      if (prev) wirePts.push(prev, p);
      prev = p;
    }
  }
  for (let k = 0; k < 5; k++) {
    const x = 9.6 + k * 0.32;
    let prev = null;
    for (let z = 20; z > -60; z -= 8) {
      const p = new THREE.Vector3(x, 7.4 + Math.sin(z * 0.2) * 0.35, z);
      if (prev) wirePts.push(prev, p);
      prev = p;
    }
  }
  const wireGeo = new THREE.BufferGeometry().setFromPoints(wirePts);
  scene.add(new THREE.LineSegments(wireGeo, new THREE.LineBasicMaterial({ color: 0x0e1218 })));

  /* ---------------- 近景主角的电鸡（尺度参照物） ---------------- */
  const ebike = new THREE.Group();
  const frameMat = new THREE.MeshStandardMaterial({ color: 0x2b3a4a, roughness: 0.35, metalness: 0.6 });
  const bodyMat = new THREE.MeshStandardMaterial({ color: 0xd8dde2, roughness: 0.3, metalness: 0.3 });
  const tyreMat = new THREE.MeshStandardMaterial({ color: 0x14161a, roughness: 0.95 });
  const ebikeLampMat = new THREE.MeshStandardMaterial({
    color: 0xffffff, emissive: 0xfff0d0, emissiveIntensity: 0.0, roughness: 0.2,
  });
  {
    const deck = new THREE.Mesh(new THREE.BoxGeometry(0.42, 0.16, 1.3), bodyMat);
    deck.position.set(0, 0.42, 0); ebike.add(deck);
    const seat = new THREE.Mesh(new THREE.BoxGeometry(0.34, 0.12, 0.5), frameMat);
    seat.position.set(0, 0.72, -0.35); ebike.add(seat);
    const post = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.05, 0.9, 8), frameMat);
    post.position.set(0, 0.62, 0.55); post.rotation.x = -0.18; ebike.add(post);
    const bar = new THREE.Mesh(new THREE.BoxGeometry(0.62, 0.06, 0.06), frameMat);
    bar.position.set(0, 1.05, 0.62); ebike.add(bar);
    for (const z of [0.62, -0.62]) {
      const w = new THREE.Mesh(new THREE.CylinderGeometry(0.31, 0.31, 0.13, 18), tyreMat);
      w.rotation.z = P; w.position.set(0, 0.31, z); ebike.add(w);
    }
    const lamp = new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.12, 0.06), ebikeLampMat);
    lamp.position.set(0, 0.95, 0.68); ebike.add(lamp);
  }
  ebike.position.set(-7.2, 0, 6.5); ebike.rotation.y = 0.35;
  ebike.traverse(o => { if (o.isMesh) o.castShadow = true; });
  scene.add(ebike);
  refs.ebikeLampMat = ebikeLampMat;

  /* ---------------- 远处信号灯 ---------------- */
  const tailMat = new THREE.MeshBasicMaterial({ color: 0xff2b3c });
  for (const [x, y, z] of [[-4.6, 4.2, -46], [4.6, 4.2, -58]]) {
    const t = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.18, 0.08), tailMat);
    t.position.set(x, y, z); scene.add(t);
  }
  const signalPost = new THREE.Mesh(new THREE.CylinderGeometry(0.07, 0.09, 5.4, 8), poleMat);
  signalPost.position.set(-6.4, 2.7, -46); scene.add(signalPost);

  return refs;
}
