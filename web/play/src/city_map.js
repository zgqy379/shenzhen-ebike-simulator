// 真实地图模式：车公庙 → 白石洲（OSRM 路线 + OSM 沿线建筑/道路/绿地/水系）
// 坐标：+X 东、+Z 南（-Z 北），单位米，原点为路线平均经纬度
import * as THREE from 'three';

export const CITY_DEFAULT_URL = './data/city-route.json';

export async function loadCityData(url = CITY_DEFAULT_URL) {
  const res = await fetch(url, { cache: 'no-cache' });
  if (!res.ok) throw new Error('city-route.json HTTP ' + res.status);
  const data = await res.json();
  const flat = data.route.points;
  const pts = [];
  for (let i = 0; i < flat.length; i += 2) pts.push({ x: flat[i], z: flat[i + 1], s: data.route.cum[i / 2] });
  const segs = data.route.segments || [];
  const total = pts[pts.length - 1].s;
  let acc = 0;
  const segBounds = [];
  const sum = segs.reduce((a, b) => a + (b.dist || 0), 0) || 1;
  const rawNames = segs.map(sg => ((sg.name || '').trim().match(/无名|未命名/) ? '' : (sg.name || '').trim()));
  for (let i = 0; i < segs.length; i++) {
    const sg = segs[i];
    const s0 = acc / sum * total;
    acc += sg.dist || 0;
    const s1 = acc / sum * total;
    let name = rawNames[i];
    if (!name) {
      // 无名支路兜底（迭代 2 / CUL-10）：取前后最近的有名路段，至少保留可读路名，不出现「无名支路」
      let before = ''; for (let j = i - 1; j >= 0; j--) { if (rawNames[j]) { before = rawNames[j]; break; } }
      let after = ''; for (let j = i + 1; j < rawNames.length; j++) { if (rawNames[j]) { after = rawNames[j]; break; } }
      name = before && after && before !== after ? `${before} → ${after} 支路口` : (before || after ? `${before || after}辅路支路口` : '深南大道辅路');
    }
    segBounds.push({ s0, s1, name });
  }
  return { raw: data, pts, total, segBounds };
}

export function routeQuery(city, x, z) {
  const pts = city.pts;
  let best = 1e18, bs = 0, btx = 0, btz = -1, bl = 0;
  for (let i = 0; i < pts.length - 1; i++) {
    const a = pts[i], b = pts[i + 1];
    const dx = b.x - a.x, dz = b.z - a.z;
    const l2 = dx * dx + dz * dz || 1e-6;
    let t = ((x - a.x) * dx + (z - a.z) * dz) / l2;
    t = Math.max(0, Math.min(1, t));
    const qx = a.x + dx * t, qz = a.z + dz * t;
    const d2 = (x - qx) * (x - qx) + (z - qz) * (z - qz);
    if (d2 < best) {
      best = d2;
      const l = Math.sqrt(l2);
      btx = dx / l; btz = dz / l;
      bs = a.s + (b.s - a.s) * t;
      bl = (x - qx) * (-btz) + (z - qz) * btx;
    }
  }
  return { dist: Math.sqrt(best), s: bs, lateral: bl, tx: btx, tz: btz, heading: Math.atan2(-btx, -btz) };
}

export function sampleRoute(city, s) {
  const pts = city.pts;
  const sc = Math.max(0, Math.min(city.total, s));
  let i = 0;
  while (i < pts.length - 2 && pts[i + 1].s < sc) i++;
  const a = pts[i], b = pts[i + 1];
  const t = (sc - a.s) / Math.max(1e-6, b.s - a.s);
  const dx = b.x - a.x, dz = b.z - a.z;
  const l = Math.hypot(dx, dz) || 1;
  const tx = dx / l, tz = dz / l;
  return { x: a.x + dx * t, z: a.z + dz * t, s: sc, tx, tz, rx: -tz, rz: tx, heading: Math.atan2(-tx, -tz) };
}

export function roadNameAt(city, s) {
  for (const b of city.segBounds) if (s >= b.s0 && s <= b.s1) return b.name;
  return city.segBounds.length ? city.segBounds[city.segBounds.length - 1].name : '深南大道';
}

function seeded(seed) {
  let a = seed >>> 0;
  return () => {
    a |= 0; a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function pointInPoly(x, z, flat) {
  let inside = false;
  const n = flat.length / 2;
  for (let i = 0, j = n - 1; i < n; j = i++) {
    const xi = flat[i * 2], zi = flat[i * 2 + 1];
    const xj = flat[j * 2], zj = flat[j * 2 + 1];
    if (((zi > z) !== (zj > z)) && (x < (xj - xi) * (z - zi) / ((zj - zi) || 1e-9) + xi)) inside = !inside;
  }
  return inside;
}

function makeFacadeTex(kind, aniso) {
  const size = 256;
  const c = document.createElement('canvas'); c.width = c.height = size;
  const g = c.getContext('2d');
  const e = document.createElement('canvas'); e.width = e.height = size;
  const ge = e.getContext('2d');
  ge.fillStyle = '#000'; ge.fillRect(0, 0, size, size);
  const rnd = seeded(kind === 'office' ? 7331 : kind === 'village' ? 9187 : 5521);
  const cols = kind === 'village' ? 4 : kind === 'residential' ? 3 : 4;
  const rows = kind === 'village' ? 4 : 3;
  if (kind === 'office') {
    const bg = g.createLinearGradient(0, 0, size, size);
    bg.addColorStop(0, '#4d6072'); bg.addColorStop(.5, '#6f8598'); bg.addColorStop(1, '#3f5263');
    g.fillStyle = bg; g.fillRect(0, 0, size, size);
  } else if (kind === 'village') {
    g.fillStyle = '#8d857a'; g.fillRect(0, 0, size, size);
    for (let i = 0; i < 40; i++) { g.fillStyle = `rgba(${40 + rnd() * 50},${38 + rnd() * 40},${34 + rnd() * 36},.16)`; g.fillRect(rnd() * size, rnd() * size, 30 + rnd() * 60, 10 + rnd() * 24); }
  } else {
    g.fillStyle = '#b0a594'; g.fillRect(0, 0, size, size);
    for (let i = 0; i < 20; i++) { g.fillStyle = `rgba(90,80,70,${0.03 + rnd() * 0.05})`; g.fillRect(rnd() * size, 0, 6 + rnd() * 16, size); }
  }
  const cw = size / cols, ch = size / rows;
  for (let r = 0; r < rows; r++) {
    for (let q = 0; q < cols; q++) {
      const x = q * cw, y = r * ch;
      const padX = kind === 'office' ? 5 : 12, padY = kind === 'office' ? 6 : 16;
      if (kind === 'office') {
        const gl = g.createLinearGradient(x, y, x + cw, y + ch);
        gl.addColorStop(0, '#2c3d4d'); gl.addColorStop(.55, '#8fb2c6'); gl.addColorStop(1, '#33485a');
        g.fillStyle = gl; g.fillRect(x + padX, y + padY, cw - padX * 2, ch - padY * 2);
        g.strokeStyle = 'rgba(15,24,32,.85)'; g.lineWidth = 3; g.strokeRect(x + padX, y + padY, cw - padX * 2, ch - padY * 2);
      } else {
        g.fillStyle = '#2a2e33'; g.fillRect(x + padX, y + padY, cw - padX * 2, ch - padY * 2);
        const gl = g.createLinearGradient(x, y, x + cw, y + ch);
        gl.addColorStop(0, '#334854'); gl.addColorStop(1, '#1d2a32');
        g.fillStyle = gl; g.fillRect(x + padX + 2, y + padY + 2, cw - padX * 2 - 4, ch - padY * 2 - 4);
        if (kind === 'residential' && rnd() > 0.4) { g.fillStyle = 'rgba(210,205,195,.55)'; g.fillRect(x + 4, y + ch - 12, cw - 8, 5); }
        if (kind === 'village' && rnd() > 0.45) { g.fillStyle = '#b9bcbf'; g.fillRect(x + padX - 5, y + ch - 15, 12, 9); }
      }
      const litChance = kind === 'village' ? 0.42 : kind === 'office' ? 0.3 : 0.26;
      if (rnd() < litChance) {
        ge.fillStyle = rnd() > 0.45 ? `rgba(255,214,150,${0.55 + rnd() * 0.45})` : `rgba(190,224,255,${0.5 + rnd() * 0.4})`;
        ge.fillRect(x + padX + 2, y + padY + 2, cw - padX * 2 - 4, ch - padY * 2 - 4);
      }
    }
  }
  // 楼层横梁
  g.fillStyle = kind === 'office' ? 'rgba(18,26,34,.7)' : 'rgba(70,62,54,.55)';
  for (let r = 0; r <= rows; r++) g.fillRect(0, r * ch - 3, size, 6);
  const map = new THREE.CanvasTexture(c); map.colorSpace = THREE.SRGBColorSpace; map.wrapS = map.wrapT = THREE.RepeatWrapping; map.anisotropy = aniso;
  const emissiveMap = new THREE.CanvasTexture(e); emissiveMap.colorSpace = THREE.SRGBColorSpace; emissiveMap.wrapS = emissiveMap.wrapT = THREE.RepeatWrapping; emissiveMap.anisotropy = aniso;
  return { map, emissiveMap };
}

function makeRadialTex() {
  const c = document.createElement('canvas'); c.width = c.height = 128;
  const g = c.getContext('2d');
  const gr = g.createRadialGradient(64, 64, 2, 64, 64, 62);
  gr.addColorStop(0, 'rgba(255,220,170,.95)'); gr.addColorStop(.35, 'rgba(255,200,130,.42)'); gr.addColorStop(1, 'rgba(255,180,90,0)');
  g.fillStyle = gr; g.fillRect(0, 0, 128, 128);
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; return t;
}

function makeSignTex(text, sub, bg, fg, accent) {
  const c = document.createElement('canvas'); c.width = 512; c.height = 128;
  const g = c.getContext('2d');
  g.fillStyle = bg; g.fillRect(0, 0, 512, 128);
  g.fillStyle = accent; g.fillRect(0, 0, 14, 128); g.fillRect(0, 116, 512, 12);
  g.fillStyle = fg; g.font = 'bold 62px "Microsoft YaHei","PingFang SC",sans-serif'; g.textBaseline = 'middle'; g.textAlign = 'left';
  g.fillText(text, 34, 58);
  if (sub) { g.font = 'bold 22px "Barlow SemiBold",Arial,sans-serif'; g.fillStyle = accent; g.textAlign = 'right'; g.fillText(sub, 494, 92); }
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 4; return t;
}

function buildRibbon(city, offA, offB, y, opts = {}) {
  const pts = city.pts;
  const pos = [], uv = [], nor = [], idx = [];
  const n = pts.length;
  for (let i = 0; i < n; i++) {
    const p = pts[i];
    const pa = pts[Math.max(0, i - 1)], pb = pts[Math.min(n - 1, i + 1)];
    let tx = pb.x - pa.x, tz = pb.z - pa.z; const l = Math.hypot(tx, tz) || 1; tx /= l; tz /= l;
    const rx = -tz, rz = tx;
    for (const off of [offA, offB]) {
      pos.push(p.x + rx * off, y, p.z + rz * off);
      nor.push(0, 1, 0);
      uv.push((off - offA) / Math.max(0.01, offB - offA), p.s / (opts.tile || 4));
    }
  }
  for (let i = 0; i < n - 1; i++) {
    const a = i * 2, b = a + 1, c = a + 2, d = a + 3;
    idx.push(a, b, c, b, d, c);
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('normal', new THREE.Float32BufferAttribute(nor, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx);
  return g;
}

// 迭代 4：车道虚线细分（每段 6 段小弦，沿曲线采样局部切线），并在转弯口自动让出、避免直虚线切角生硬
function buildDashes(city, offset, y, colorHex, opts = {}) {
  const pos = [], idx = [];
  const SUB = 6, DASH = 3.2, STEP = 9, w = 0.075;
  const wrap = (a) => { while (a > Math.PI) a -= Math.PI * 2; while (a < -Math.PI) a += Math.PI * 2; return a; };
  const stats = opts.stats || null;
  for (let s = 2; s < city.total - 2; s += STEP) {
    const mid = s + DASH * 0.5;
    if (opts.skipCorners) {
      const pa = sampleRoute(city, Math.max(0, mid - 7)), pb = sampleRoute(city, Math.min(city.total, mid + 7));
      if (Math.abs(wrap(pb.heading - pa.heading)) > 0.34) { if (stats) stats.turnDashesSkipped = (stats.turnDashesSkipped || 0) + 1; continue; }
    }
    let prevBase = -1;
    for (let k = 0; k <= SUB; k++) {
      const ss = Math.min(city.total - 0.01, s + DASH * k / SUB);
      const q = sampleRoute(city, ss);
      const q0 = sampleRoute(city, Math.max(0, ss - 0.55)), q1 = sampleRoute(city, Math.min(city.total, ss + 0.55));
      let tx = q1.x - q0.x, tz = q1.z - q0.z; const l = Math.hypot(tx, tz) || 1; tx /= l; tz /= l;
      const rx = -tz, rz = tx;
      const cx = q.x + rx * offset, cz = q.z + rz * offset;
      const base = pos.length / 3;
      pos.push(cx - rx * w, y, cz - rz * w, cx + rx * w, y, cz + rz * w);
      if (k > 0) idx.push(prevBase, prevBase + 1, base, prevBase + 1, base + 1, base);
      prevBase = base;
    }
    if (stats) stats.dashes = (stats.dashes || 0) + 1;
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setIndex(idx); g.computeVertexNormals();
  return new THREE.Mesh(g, new THREE.MeshStandardMaterial({ color: colorHex, roughness: 0.7, metalness: 0.02, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2 }));
}

function buildRibbonMesh(city, offA, offB, y, mat, tile) {
  const m = new THREE.Mesh(buildRibbon(city, offA, offB, y, { tile }), mat);
  m.receiveShadow = true;
  return m;
}

function addPolyGeometry(pos, nor, col, flat, y, cr, cg, cb) {
  const contour = [];
  for (let i = 0; i < flat.length; i += 2) contour.push(new THREE.Vector2(flat[i], flat[i + 1]));
  let faces;
  try { faces = THREE.ShapeUtils.triangulateShape(contour, []); } catch (e) { return; }
  for (const f of faces) {
    const a = contour[f[0]];
    let b = contour[f[1]], c = contour[f[2]];
    if (!a || !b || !c) continue;
    // 朝上法线：按 (x, z) 叉积判断绕序
    const ax = a.x, az = a.y, bx = b.x, bz = b.y, cx = c.x, cz = c.y;
    const up = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
    if (up > 0) { const tmp = b; b = c; c = tmp; }
    pos.push(a.x, y, a.y, b.x, y, b.y, c.x, y, c.y);
    nor.push(0, 1, 0, 0, 1, 0, 0, 1, 0);
    col.push(cr, cg, cb, cr, cg, cb, cr, cg, cb);
  }
}

function buildBuildings(city, aniso) {
  const data = city.raw;
  const groups = {
    office: { pos: [], nor: [], uv: [], col: [], idx: [], bay: 3.4, floor: 3.5 },
    residential: { pos: [], nor: [], uv: [], col: [], idx: [], bay: 3.6, floor: 3.0 },
    village: { pos: [], nor: [], uv: [], col: [], idx: [], bay: 2.8, floor: 2.9 }
  };
  const roof = { pos: [], nor: [], col: [] };
  const colliders = [];
  const rnd = seeded(20261218);
  for (let bi = 0; bi < data.buildings.length; bi++) {
    const b = data.buildings[bi];
    const kind = b.k === 'tower' || b.k === 'commercial' ? 'office' : (b.k === 'village' ? 'village' : 'residential');
    const G = groups[kind];
    const flat = b.c, n = flat.length / 2;
    const h = b.h;
    let minx = 1e9, maxx = -1e9, minz = 1e9, maxz = -1e9;
    for (let i = 0; i < n; i++) { const x = flat[i * 2], z = flat[i * 2 + 1]; minx = Math.min(minx, x); maxx = Math.max(maxx, x); minz = Math.min(minz, z); maxz = Math.max(maxz, z); }
    colliders.push({ minx, maxx, minz, maxz, flat });
    // 外墙
    let perim = 0;
    const tint = 0.82 + rnd() * 0.22;
    const tr = tint, tg = tint * (0.96 + rnd() * 0.06), tb = tint * (0.92 + rnd() * 0.08);
    let area2 = 0;
    for (let i = 0; i < n; i++) { const j = (i + 1) % n; area2 += flat[i * 2] * flat[j * 2 + 1] - flat[j * 2] * flat[i * 2 + 1]; }
    const wsign = area2 >= 0 ? 1 : -1;
    for (let i = 0; i < n; i++) {
      const x1 = flat[i * 2], z1 = flat[i * 2 + 1];
      const j = (i + 1) % n;
      const x2 = flat[j * 2], z2 = flat[j * 2 + 1];
      const ex = x2 - x1, ez = z2 - z1, el = Math.hypot(ex, ez);
      if (el < 0.4) continue;
      // 外法线由多边形有向面积决定（投影后 +X 东、+Z 南，绕序与地理坐标相反）
      const nx = wsign * ez / el, nz = -wsign * ex / el;
      const u0 = perim / G.bay, u1 = (perim + el) / G.bay;
      const v1 = h / G.floor;
      const base = G.pos.length / 3;
      G.pos.push(x1, 0, z1, x2, 0, z2, x2, h, z2, x1, h, z1);
      G.nor.push(nx, 0, nz, nx, 0, nz, nx, 0, nz, nx, 0, nz);
      G.uv.push(u0, 0, u1, 0, u1, v1, u0, v1);
      const c0 = 0.56, c1 = 1.0;
      G.col.push(tr * c0, tg * c0, tb * c0, tr * c0, tg * c0, tb * c0, tr * c1, tg * c1, tb * c1, tr * c1, tg * c1, tb * c1);
      // 绕序与朝外法线一致（外法线 = (-ez, 0, ex) 时保持，否则翻转）
      if ((-ez) * nx + ex * nz >= 0) G.idx.push(base, base + 1, base + 2, base, base + 2, base + 3);
      else G.idx.push(base, base + 2, base + 1, base, base + 3, base + 2);
      perim += el;
    }
    // 屋顶
    const rr = 0.2 + rnd() * 0.07, rg = 0.21 + rnd() * 0.07, rb = 0.22 + rnd() * 0.07;
    addPolyGeometry(roof.pos, roof.nor, roof.col, flat, h + 0.05, rr, rg, rb);
    // 屋顶设备/机房：高楼的轮廓细节
    if (h >= 22) {
      const cx = (minx + maxx) / 2, cz = (minz + maxz) / 2;
      const bw = Math.min(maxx - minx, maxz - minz) * (0.18 + rnd() * 0.16);
      const bh = 1.6 + rnd() * 3.2;
      addBox(roof.pos, roof.nor, roof.col, cx + (rnd() - .5) * (maxx - minx) * 0.3, h, cz + (rnd() - .5) * (maxz - minz) * 0.3, bw, bh, bw, 0.3, 0.31, 0.33);
      if (h >= 70) addBox(roof.pos, roof.nor, roof.col, cx, h + bh, cz, 0.22, 7 + rnd() * 6, 0.22, 0.55, 0.56, 0.58);
    }
  }
  const meshes = [];
  const mats = {};
  for (const kind of ['office', 'residential', 'village']) {
    const G = groups[kind];
    if (!G.idx.length) continue;
    const tex = makeFacadeTex(kind, aniso);
    const mat = new THREE.MeshStandardMaterial({
      map: tex.map, emissiveMap: tex.emissiveMap, emissive: 0xffffff, emissiveIntensity: 0.06,
      roughness: kind === 'office' ? 0.46 : 0.82, metalness: kind === 'office' ? 0.28 : 0.06,
      vertexColors: true, side: THREE.FrontSide
    });
    mats[kind] = mat;
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(G.pos, 3));
    g.setAttribute('normal', new THREE.Float32BufferAttribute(G.nor, 3));
    g.setAttribute('uv', new THREE.Float32BufferAttribute(G.uv, 2));
    g.setAttribute('color', new THREE.Float32BufferAttribute(G.col, 3));
    g.setIndex(G.idx);
    const m = new THREE.Mesh(g, mat);
    m.castShadow = true; m.receiveShadow = true; m.name = 'buildings-' + kind;
    meshes.push(m);
  }
  const roofMat = new THREE.MeshStandardMaterial({ vertexColors: true, roughness: 0.88, metalness: 0.08 });
  const rg = new THREE.BufferGeometry();
  rg.setAttribute('position', new THREE.Float32BufferAttribute(roof.pos, 3));
  rg.setAttribute('normal', new THREE.Float32BufferAttribute(roof.nor, 3));
  rg.setAttribute('color', new THREE.Float32BufferAttribute(roof.col, 3));
  const roofMesh = new THREE.Mesh(rg, roofMat); roofMesh.receiveShadow = true; roofMesh.name = 'roofs';
  meshes.push(roofMesh);
  return { meshes, mats, colliders };
}

function addBox(pos, nor, col, cx, y0, cz, w, h, d, r, g, b) {
  const x0 = cx - w / 2, x1 = cx + w / 2, z0 = cz - d / 2, z1 = cz + d / 2, y1 = y0 + h;
  const quad = (a, b, c, d2, nx, ny, nz) => {
    pos.push(...a, ...b, ...c, ...a, ...c, ...d2);
    for (let i = 0; i < 6; i++) { nor.push(nx, ny, nz); col.push(r, g, b); }
  };
  quad([x0, y1, z1], [x1, y1, z1], [x1, y1, z0], [x0, y1, z0], 0, 1, 0);
  quad([x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1], 0, 0, 1);
  quad([x1, y0, z0], [x0, y0, z0], [x0, y1, z0], [x1, y1, z0], 0, 0, -1);
  quad([x1, y0, z1], [x1, y0, z0], [x1, y1, z0], [x1, y1, z1], 1, 0, 0);
  quad([x0, y0, z0], [x0, y0, z1], [x0, y1, z1], [x0, y1, z0], -1, 0, 0);
}

function buildFlatPolys(items, y, color, vertexColor = false) {
  const pos = [], nor = [], col = [];
  const rnd = seeded(31337);
  for (const it of items) {
    const tint = 0.82 + rnd() * 0.3;
    addPolyGeometry(pos, nor, col, it.c, y, 1 * tint, 1 * tint, 1 * tint);
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('normal', new THREE.Float32BufferAttribute(nor, 3));
  const mat = new THREE.MeshStandardMaterial({ color, roughness: 0.94, metalness: 0.0, vertexColors: true });
  const m = new THREE.Mesh(g, mat); m.receiveShadow = true;
  return m;
}

function buildRoadsGeometry(city) {
  const pos = [], idx = [], uv = [];
  for (const rd of city.raw.roads) {
    if (rd.k === 'foot' || rd.k === 'cycle') continue;
    const flat = rd.c, n = flat.length / 2;
    if (n < 2) continue;
    const half = Math.min(11, Math.max(2.2, (rd.w || 6) * 0.45));
    const base = pos.length / 3;
    for (let i = 0; i < n; i++) {
      const px = flat[i * 2], pz = flat[i * 2 + 1];
      const ax = i > 0 ? flat[(i - 1) * 2] : px, az = i > 0 ? flat[(i - 1) * 2 + 1] : pz;
      const bx = i < n - 1 ? flat[(i + 1) * 2] : px, bz = i < n - 1 ? flat[(i + 1) * 2 + 1] : pz;
      let tx = bx - ax, tz = bz - az; const l = Math.hypot(tx, tz) || 1; tx /= l; tz /= l;
      const rx = -tz, rz = tx;
      pos.push(px - rx * half, 0.05, pz - rz * half, px + rx * half, 0.05, pz + rz * half);
      uv.push(0, i * 0.2, 1, i * 0.2);
    }
    for (let i = 0; i < n - 1; i++) {
      const a = base + i * 2, b = a + 1, c = a + 2, d = a + 3;
      idx.push(a, b, c, b, d, c);
    }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx); g.computeVertexNormals();
  return g;
}

export function buildCityMap(scene, city, { aniso = 4 } = {}) {
  const root = new THREE.Group(); root.name = 'city-root'; scene.add(root);
  const raw = city.raw;
  // 走廊地面（整块深色底 + 路线半宽 170m 的覆盖带）
  let minx = 1e9, maxx = -1e9, minz = 1e9, maxz = -1e9;
  for (const p of city.pts) { minx = Math.min(minx, p.x); maxx = Math.max(maxx, p.x); minz = Math.min(minz, p.z); maxz = Math.max(maxz, p.z); }
  const pad = 210;
  const ground = new THREE.Mesh(
    new THREE.PlaneGeometry(maxx - minx + pad * 2, maxz - minz + pad * 2),
    new THREE.MeshStandardMaterial({ color: 0x2d333a, roughness: 0.96, metalness: 0.02 })
  );
  ground.rotation.x = -Math.PI / 2; ground.position.set((minx + maxx) / 2, -0.02, (minz + maxz) / 2); ground.receiveShadow = true;
  root.add(ground);

  // 程序化沥青/人行道贴图
  const asphaltTex = (() => {
    const c = document.createElement('canvas'); c.width = c.height = 256; const g = c.getContext('2d');
    g.fillStyle = '#3d434b'; g.fillRect(0, 0, 256, 256);
    const rnd = seeded(9911);
    for (let i = 0; i < 2600; i++) { const v = 74 + rnd() * 54; g.fillStyle = `rgba(${v},${v + 2},${v + 5},${0.15 + rnd() * 0.25})`; g.fillRect(rnd() * 256, rnd() * 256, 1 + rnd() * 2.2, 1 + rnd() * 2.2); }
    g.strokeStyle = 'rgba(24,27,31,.35)'; g.lineWidth = 1.2; for (let i = 0; i < 6; i++) { g.beginPath(); const y = rnd() * 256; g.moveTo(0, y); g.bezierCurveTo(80, y + rnd() * 12 - 6, 160, y + rnd() * 12 - 6, 256, y + rnd() * 8 - 4); g.stroke(); }
    const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.wrapS = t.wrapT = THREE.RepeatWrapping; t.anisotropy = aniso; return t;
  })();
  const walkTex = (() => {
    const c = document.createElement('canvas'); c.width = c.height = 128; const g = c.getContext('2d');
    g.fillStyle = '#8b8880'; g.fillRect(0, 0, 128, 128);
    const rnd = seeded(4711);
    for (let y = 0; y < 4; y++) for (let x = 0; x < 4; x++) { const v = 128 + rnd() * 26; g.fillStyle = `rgb(${v},${v - 3},${v - 8})`; g.fillRect(x * 32 + 1, y * 32 + 1, 30, 30); }
    g.strokeStyle = 'rgba(50,48,44,.55)'; g.lineWidth = 2; for (let i = 0; i <= 4; i++) { g.beginPath(); g.moveTo(i * 32, 0); g.lineTo(i * 32, 128); g.stroke(); g.beginPath(); g.moveTo(0, i * 32); g.lineTo(128, i * 32); g.stroke(); }
    const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.wrapS = t.wrapT = THREE.RepeatWrapping; t.anisotropy = aniso; return t;
  })();

  const roadMat = new THREE.MeshStandardMaterial({ map: asphaltTex, color: 0xd6dade, roughness: 0.58, metalness: 0.14, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  roadMat.map.repeat.set(4, 1);
  const roadMesh = buildRibbonMesh(city, -8.5, 8.5, 0.08, roadMat, 6.5);
  roadMesh.name = 'road-surface'; root.add(roadMesh);
  const walkMat = new THREE.MeshStandardMaterial({ map: walkTex, color: 0xd8d4cc, roughness: 0.86, metalness: 0.04 });
  const sidewalkL = buildRibbonMesh(city, -13.6, -8.9, 0.16, walkMat, 2.2);
  const sidewalkR = buildRibbonMesh(city, 8.9, 13.6, 0.16, walkMat, 2.2);
  sidewalkL.name = sidewalkR.name = 'sidewalk'; root.add(sidewalkL, sidewalkR);
  // 路缘
  const curbMat = new THREE.MeshStandardMaterial({ color: 0x9a9892, roughness: 0.78 });
  root.add(buildRibbonMesh(city, -8.82, -8.62, 0.17, curbMat), buildRibbonMesh(city, 8.62, 8.82, 0.17, curbMat));
  // 侧路（OSM 路网）
  const sideRoadMat = new THREE.MeshStandardMaterial({ map: asphaltTex.clone(), color: 0xb8bec4, roughness: 0.68, metalness: 0.08 });
  sideRoadMat.map.repeat.set(2, 1); sideRoadMat.map.needsUpdate = true;
  const sideRoads = new THREE.Mesh(buildRoadsGeometry(city), sideRoadMat); sideRoads.receiveShadow = true; sideRoads.name = 'side-roads'; root.add(sideRoads);
  // 标线
  const yellowMat = new THREE.MeshStandardMaterial({ color: 0xc7a33a, roughness: 0.7, emissive: 0x2a2005, emissiveIntensity: 0.25 });
  const whiteMat = new THREE.MeshStandardMaterial({ color: 0xd9dde0, roughness: 0.7, emissive: 0x141618, emissiveIntensity: 0.2 });
  root.add(buildRibbonMesh(city, -0.34, -0.22, 0.096, yellowMat, 4), buildRibbonMesh(city, 0.22, 0.34, 0.096, yellowMat, 4));
  const laneStats = { dashes: 0, turnDashesSkipped: 0 };
  for (const off of [-5.75, -2.95, 2.95, 5.75]) root.add(buildDashes(city, off, 0.098, 0xd9dde0, { skipCorners: true, stats: laneStats }));
  root.add(buildRibbonMesh(city, -8.25, -8.12, 0.097, whiteMat, 4), buildRibbonMesh(city, 8.12, 8.25, 0.097, whiteMat, 4));
  // 骑行路线引导带（右侧非机动车道上的琥珀色虚线；转弯处不跳过，连续引导）
  const hintMat = new THREE.MeshBasicMaterial({ color: 0xf6b51d, transparent: true, opacity: 0.62, depthWrite: false });
  const hint = buildDashes(city, 6.9, 0.102, 0xf6b51d); hint.material = hintMat; root.add(hint);

  // 建筑
  const B = buildBuildings(city, aniso);
  B.meshes.forEach(m => root.add(m));
  const colliders = B.colliders;
  // 绿地 / 水系
  const greens = buildFlatPolys(raw.greens || [], 0.055, 0x2f5a38);
  const waters = buildFlatPolys(raw.waters || [], 0.045, 0x1d3b4d);
  waters.material.roughness = 0.12; waters.material.metalness = 0.65;
  root.add(greens, waters);

  // 行道树（InstancedMesh 2 个 draw call）
  const treeRnd = seeded(8088);
  const trunks = [], leaves = [];
  for (let s = 12, k = 0; s < city.total - 8; s += 21, k++) {
    const p = sampleRoute(city, s);
    for (const side of [-1, 1]) {
      if (treeRnd() < 0.18) continue;
      const lat = side * (12.4 + treeRnd() * 0.5);
      const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
      const sc = 0.85 + treeRnd() * 0.45;
      if (collidesWith(colliders, x, z)) continue;
      trunks.push({ x, z, sc });
      leaves.push({ x, z, sc: sc * (0.9 + treeRnd() * 0.25), hue: treeRnd() });
    }
  }
  const trunkMesh = new THREE.InstancedMesh(new THREE.CylinderGeometry(0.12, 0.2, 2.8, 6), new THREE.MeshStandardMaterial({ color: 0x4b3a2c, roughness: 0.94 }), trunks.length);
  const leafMesh = new THREE.InstancedMesh(new THREE.IcosahedronGeometry(1.55, 1), new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.86, metalness: 0.0 }), leaves.length);
  const M = new THREE.Matrix4(), Q = new THREE.Quaternion(), S = new THREE.Vector3(), P = new THREE.Vector3(), C = new THREE.Color();
  trunks.forEach((t, i) => { P.set(t.x, 1.4 * t.sc, t.z); S.set(t.sc, t.sc, t.sc); Q.identity(); M.compose(P, Q, S); trunkMesh.setMatrixAt(i, M); });
  leaves.forEach((t, i) => {
    const sy = t.sc * (1.05 + (t.hue - 0.5) * 0.25);
    P.set(t.x, 3.35 * t.sc, t.z); S.set(t.sc, sy, t.sc); Q.setFromAxisAngle(new THREE.Vector3(0, 1, 0), t.hue * 6.28); M.compose(P, Q, S); leafMesh.setMatrixAt(i, M);
    C.setHSL(0.31 + t.hue * 0.05, 0.34 + t.hue * 0.12, 0.24 + t.hue * 0.08); leafMesh.setColorAt(i, C);
  });
  trunkMesh.castShadow = true; leafMesh.castShadow = true; leafMesh.receiveShadow = true;
  trunkMesh.name = 'trees-trunks'; leafMesh.name = 'trees-leaves'; root.add(trunkMesh, leafMesh);

  // 路灯 + 地面光斑
  const lampRnd = seeded(1207);
  const poles = [], glowPts = [];
  for (let s = 10, k = 0; s < city.total; s += 30, k++) {
    const p = sampleRoute(city, s);
    const side = k % 2 ? 1 : -1;
    const lat = side * 9.55;
    const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
    poles.push({ x, z, side, rx: p.rx, rz: p.rz, tx: p.tx, tz: p.tz });
    glowPts.push({ x: x - side * p.rx * 1.5, z: z - side * p.rz * 1.5 });
  }
  const poleMat = new THREE.MeshStandardMaterial({ color: 0x4b5158, roughness: 0.55, metalness: 0.62 });
  const poleMesh = new THREE.InstancedMesh(new THREE.CylinderGeometry(0.055, 0.09, 7.6, 6), poleMat, poles.length);
  const armMesh = new THREE.InstancedMesh(new THREE.BoxGeometry(1.65, 0.075, 0.11), poleMat, poles.length);
  const lampMat = new THREE.MeshStandardMaterial({ color: 0xfff1d4, emissive: 0xffcf8a, emissiveIntensity: 0.55, roughness: 0.4 });
  const headMesh = new THREE.InstancedMesh(new THREE.BoxGeometry(0.46, 0.09, 0.22), lampMat, poles.length);
  const glowTex = makeRadialTex();
  const glowMat = new THREE.MeshBasicMaterial({ map: glowTex, transparent: true, opacity: 0.0, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false });
  const glowMesh = new THREE.InstancedMesh(new THREE.PlaneGeometry(11, 11), glowMat, glowPts.length);
  glowMesh.renderOrder = 2;
  const hq = new THREE.Quaternion();
  poles.forEach((l, i) => {
    Q.identity(); P.set(l.x, 3.8, l.z); S.set(1, 1, 1); M.compose(P, Q, S); poleMesh.setMatrixAt(i, M);
    // 灯臂朝路心
    const yaw = Math.atan2(-l.side * l.rx, -l.side * l.rz);
    hq.setFromAxisAngle(new THREE.Vector3(0, 1, 0), yaw);
    P.set(l.x - l.side * l.rx * 0.8, 7.52, l.z - l.side * l.rz * 0.8); S.set(1, 1, 1); M.compose(P, hq, S); armMesh.setMatrixAt(i, M);
    P.set(l.x - l.side * l.rx * 1.55, 7.45, l.z - l.side * l.rz * 1.55); M.compose(P, hq, S); headMesh.setMatrixAt(i, M);
  });
  glowPts.forEach((g, i) => { Q.setFromAxisAngle(new THREE.Vector3(1, 0, 0), -Math.PI / 2); P.set(g.x, 0.105, g.z); S.set(1, 1, 1); M.compose(P, Q, S); glowMesh.setMatrixAt(i, M); });
  root.add(poleMesh, armMesh, headMesh, glowMesh);

  // 沿街店招 + 雨棚
  const signWords = [
    ['福记糖水', '港式甜品', '#2b1a10', '#ffe3ad', '#f6b51d'], ['潮汕牛肉丸', '手打鲜丸', '#1b1d22', '#f4f1e8', '#d94a35'],
    ['隆江猪脚饭', '现卤现卖', '#2a120d', '#ffd9a3', '#e0662f'], ['便利驿站', '24H', '#0f2630', '#e7f7ff', '#35b6d9'],
    ['电鸡快修', '换胎·补胎·电池', '#122018', '#d8ffe6', '#3ecf7e'], ['快递代收', '驿站', '#211a2d', '#efe3ff', '#9a7bea'],
    ['石磨肠粉', '早餐·宵夜', '#161a1e', '#fff2cc', '#f6b51d'], ['手打柠檬茶', '少冰少糖', '#1b2613', '#ecffd8', '#8fd14f'],
    ['巷口云吞面', '竹升面', '#23170f', '#ffe7c2', '#e8a53c'], ['烧烤大排档', '生蚝·烤串', '#1f1212', '#ffd6c2', '#e2543a'],
    ['鲜果捞', '当季水果', '#12221a', '#e2ffee', '#42c68a'], ['手机维修', '贴膜·换屏', '#121a2b', '#dbe9ff', '#528fe0'],
    ['剪艺理发', '洗剪吹', '#26121f', '#ffe0f1', '#d95fa8'], ['街坊药房', '医保定点', '#132019', '#d9ffe8', '#3bc47a'],
    ['巷口早餐', '豆浆·油条·包子', '#231c10', '#fff0c8', '#f0a62c'], ['阿嬷奶茶', '手作·现煮', '#21160f', '#ffe8cf', '#df8d4a'],
    ['鹏城通讯', '5G 营业厅', '#0e1c2b', '#d8eeff', '#3d98e0'], ['电动车行', '以旧换新', '#1c1c1e', '#f5f5f5', '#f6b51d']
  ];
  const signs = [];
  for (let i = 0; i < signWords.length; i++) {
    const s = 260 + i * (city.total - 520) / signWords.length;
    const p = sampleRoute(city, s);
    const side = i % 2 ? 1 : -1;
    const lat = side * 12.15;
    const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
    if (collidesWith(colliders, x + p.rx * side * 1.2, z + p.rz * side * 1.2)) continue;
    const [name, sub, bg, fg, ac] = signWords[i];
    const tex = makeSignTex(name, sub, bg, fg, ac);
    const mat = new THREE.MeshBasicMaterial({ map: tex, toneMapped: false });
    const plane = new THREE.Mesh(new THREE.PlaneGeometry(5.8, 1.45), mat);
    // 面向路心（-side 方向）
    const nx = -side * p.rx, nz = -side * p.rz;
    plane.position.set(x, 3.35, z);
    plane.rotation.y = Math.atan2(nx, nz);
    root.add(plane); signs.push(plane);
    // 雨棚
    const aw = new THREE.Mesh(new THREE.BoxGeometry(5.8, 0.14, 1.5), new THREE.MeshStandardMaterial({ color: new THREE.Color(ac).multiplyScalar(0.55), roughness: 0.8 }));
    aw.position.set(x + nx * 0.5, 2.55, z + nz * 0.5); aw.rotation.y = plane.rotation.y; aw.castShadow = true;
    root.add(aw);
    // 暖色橱窗条
    const win = new THREE.Mesh(new THREE.PlaneGeometry(5.4, 1.7), new THREE.MeshBasicMaterial({ color: new THREE.Color(ac).lerp(new THREE.Color(0xffe4b0), 0.6), toneMapped: false }));
    win.position.set(x + nx * 0.04, 1.45, z + nz * 0.04); win.rotation.y = plane.rotation.y; root.add(win);
  }

  // 地标 / 路牌：起点、终点门架 + 路名牌
  function addGate(s, title, sub, color) {
    const p = sampleRoute(city, s);
    const postMat = new THREE.MeshStandardMaterial({ color: 0x22262b, roughness: 0.5, metalness: 0.5 });
    for (const side of [-1, 1]) {
      const post = new THREE.Mesh(new THREE.BoxGeometry(0.28, 6.4, 0.28), postMat);
      post.position.set(p.x + p.rx * side * 10.2, 3.2, p.z + p.rz * side * 10.2); post.castShadow = true; root.add(post);
    }
    const tex = makeSignTex(title, sub, '#101214', '#f2ece0', color);
    const board = new THREE.Mesh(new THREE.PlaneGeometry(14.5, 3.2), new THREE.MeshBasicMaterial({ map: tex, toneMapped: false }));
    board.position.set(p.x, 6.4, p.z);
    const nx = -p.tx, nz = -p.tz; // 面向出发点（来车方向）
    board.rotation.y = Math.atan2(nx, nz);
    root.add(board);
  }
  addGate(34, '车公庙 B口', '下班线 · 车公庙 → 白石洲', '#f6b51d');
  addGate(city.total - 42, '白石洲 B口', '到家 · 全程 7.8 km', '#3ecf7e');
  // 途中路名牌
  for (const s of [980, 1600, 3400, 5200, 6900]) {
    const nm = roadNameAt(city, s);
    const p = sampleRoute(city, s);
    const tex = makeSignTex(nm, `${(s / 1000).toFixed(1)} km`, '#0b2a58', '#f4f7fb', '#f6b51d');
    const board = new THREE.Mesh(new THREE.PlaneGeometry(4.6, 1.15), new THREE.MeshBasicMaterial({ map: tex, toneMapped: false }));
    const lat = 9.9;
    board.position.set(p.x + p.rx * lat, 3.3, p.z + p.rz * lat);
    board.rotation.y = Math.atan2(-p.rx, -p.rz);
    root.add(board);
    const pole = new THREE.Mesh(new THREE.CylinderGeometry(0.06, 0.07, 3.9, 6), new THREE.MeshStandardMaterial({ color: 0x5b6168, metalness: 0.6, roughness: 0.5 }));
    pole.position.set(p.x + p.rx * lat, 1.95, p.z + p.rz * lat); root.add(pole);
  }
  // 迭代 4：长直路段的空间节奏（沿途小里程牌 + 公交候车亭，稀疏布置、不堆砌）
  const rhythm = { markers: 0, shelters: 0 };
  const rhythmMat = new THREE.MeshStandardMaterial({ color: 0x3a4048, roughness: 0.55, metalness: 0.45 });
  const shelterRoofMat = new THREE.MeshStandardMaterial({ color: 0x2a3038, roughness: 0.66, metalness: 0.12 });
  const benchMat = new THREE.MeshStandardMaterial({ color: 0x8a5a2b, roughness: 0.75 });
  for (let s = 180, i = 0; s < city.total - 180; s += 270, i++) {
    const p = sampleRoute(city, s);
    const side = i % 2 ? 1 : -1;
    const lat = side * 10.9;
    const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
    if (collidesWith(colliders, x, z)) continue;
    const nm = roadNameAt(city, s);
    const tex = makeSignTex(nm, `距起点 ${(s / 1000).toFixed(1)} km`, '#0b2a58', '#f4f7fb', '#f6b51d');
    const board = new THREE.Mesh(new THREE.PlaneGeometry(2.7, 0.92), new THREE.MeshBasicMaterial({ map: tex, toneMapped: false }));
    board.position.set(x, 2.72, z); board.rotation.y = Math.atan2(-side * p.rx, -side * p.rz);
    root.add(board);
    const pole = new THREE.Mesh(new THREE.CylinderGeometry(0.045, 0.055, 2.75, 6), rhythmMat);
    pole.position.set(x, 1.38, z); root.add(pole);
    rhythm.markers++;
  }
  for (let s = 560, i = 0; s < city.total - 220; s += 760, i++) {
    const p = sampleRoute(city, s);
    const side = i % 2 ? 1 : -1;
    const lat = side * 12.35;
    const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
    if (collidesWith(colliders, x, z) || collidesWith(colliders, x - side * p.rx * 0.7, z - side * p.rz * 0.7)) continue;
    const grp = new THREE.Group(); grp.name = 'bus-shelter'; root.add(grp);
    for (const dz of [-1.55, 1.55]) {
      const post = new THREE.Mesh(new THREE.BoxGeometry(0.1, 2.55, 0.1), rhythmMat);
      post.position.set(x - side * p.rx * 0.55 + p.tx * dz, 1.28, z - side * p.rz * 0.55 + p.tz * dz); grp.add(post);
    }
    const roof = new THREE.Mesh(new THREE.BoxGeometry(1.7, 0.1, 3.7), shelterRoofMat);
    roof.position.set(x - side * p.rx * 0.35, 2.58, z - side * p.rz * 0.35);
    roof.rotation.y = Math.atan2(-p.tx, -p.tz); roof.castShadow = true; grp.add(roof);
    const board = new THREE.Mesh(new THREE.PlaneGeometry(1.5, 2.1), new THREE.MeshStandardMaterial({ color: 0x6f7f8f, roughness: 0.3, metalness: 0.08, transparent: true, opacity: 0.24, side: THREE.DoubleSide }));
    board.position.set(x - side * p.rx * 0.58, 1.35, z - side * p.rz * 0.58);
    board.rotation.y = Math.atan2(-p.rx * side, -p.rz * side); grp.add(board);
    const bench = new THREE.Mesh(new THREE.BoxGeometry(0.42, 0.08, 2.5), benchMat);
    bench.position.set(x - side * p.rx * 0.42, 0.52, z - side * p.rz * 0.42);
    bench.rotation.y = Math.atan2(-p.tx, -p.tz); grp.add(bench);
    rhythm.shelters++;
  }

  // 起终点地面光圈（不占额外 draw call 太多）
  for (const [s, col] of [[32, 0xf6b51d], [city.total - 40, 0x3ecf7e]]) {
    const p = sampleRoute(city, s);
    const ring = new THREE.Mesh(new THREE.RingGeometry(7.0, 7.35, 48), new THREE.MeshBasicMaterial({ color: col, transparent: true, opacity: 0.62, side: THREE.DoubleSide, toneMapped: false }));
    ring.rotation.x = -Math.PI / 2; ring.position.set(p.x, 0.11, p.z); root.add(ring);
  }

  // ---------- 碰撞（建筑多边形）----------
  const grid = new Map();
  const CELL = 90;
  function cellKey(cx, cz) { return cx + ',' + cz; }
  colliders.forEach((c, i) => {
    const x0 = Math.floor(c.minx / CELL), x1 = Math.floor(c.maxx / CELL), z0 = Math.floor(c.minz / CELL), z1 = Math.floor(c.maxz / CELL);
    for (let x = x0; x <= x1; x++) for (let z = z0; z <= z1; z++) { const k = cellKey(x, z); if (!grid.has(k)) grid.set(k, []); grid.get(k).push(i); }
  });
  function collidesWith(list, x, z) { for (const c of list) if (x >= c.minx && x <= c.maxx && z >= c.minz && z <= c.maxz && pointInPoly(x, z, c.flat)) return true; return false; }
  function collides(x, z, radius = 0.42) {
    const cx = Math.floor(x / CELL), cz = Math.floor(z / CELL);
    const seen = new Set();
    for (let ox = -1; ox <= 1; ox++) for (let oz = -1; oz <= 1; oz++) {
      const arr = grid.get(cellKey(cx + ox, cz + oz)); if (!arr) continue;
      for (const i of arr) {
        if (seen.has(i)) continue; seen.add(i);
        const c = colliders[i];
        if (x < c.minx - radius || x > c.maxx + radius || z < c.minz - radius || z > c.maxz + radius) continue;
        if (pointInPoly(x, z, c.flat) || pointInPoly(x + radius, z, c.flat) || pointInPoly(x - radius, z, c.flat) || pointInPoly(x, z + radius, c.flat) || pointInPoly(x, z - radius, c.flat)) return true;
      }
    }
    return false;
  }

  // 供渲染层调节的材质与对象
  const look = { emissive: 0.06, glow: 0.0, hint: 0.62, lamp: 0.55 };
  function applyLook(o) {
    Object.assign(look, o);
    for (const k of Object.keys(B.mats)) B.mats[k].emissiveIntensity = look.emissive * (k === 'village' ? 1.35 : k === 'office' ? 0.9 : 0.75);
    glowMat.opacity = look.glow;
    lampMat.emissiveIntensity = look.lamp;
    hintMat.opacity = look.hint;
    roadMat.roughness = 0.56 - (look.wet || 0) * 0.42;
    roadMat.metalness = 0.16 + (look.wet || 0) * 0.28;
    walkMat.roughness = 0.86 - (look.wet || 0) * 0.45;
    sideRoadMat.roughness = 0.66 - (look.wet || 0) * 0.48;
  }

  // 小地图底图（世界坐标 → 离屏 canvas，一次绘制）
  function buildMiniMap(size = 220) {
    const c = document.createElement('canvas'); c.width = c.height = size; const g = c.getContext('2d');
    const pad = 12; const w = size - pad * 2, h = size - pad * 2;
    // 北在上：x 东→右，z 南→下
    const sx = w / (maxx - minx), sz = h / (maxz - minz);
    const sc = Math.min(sx, sz);
    const ox = (size - (maxx - minx) * sc) / 2, oz = (size - (maxz - minz) * sc) / 2;
    const tx = (x) => ox + (x - minx) * sc, tz = (z) => oz + (z - minz) * sc;
    g.fillStyle = '#0c0e10'; g.fillRect(0, 0, size, size);
    // 道路
    for (const rd of raw.roads) {
      if (rd.k === 'foot' || rd.k === 'cycle') continue;
      g.strokeStyle = rd.k === 'arterial' ? 'rgba(190,198,206,.7)' : 'rgba(130,138,146,.5)';
      g.lineWidth = rd.k === 'arterial' ? 3 : 1.4; g.beginPath();
      for (let i = 0; i < rd.c.length; i += 2) { const X = tx(rd.c[i]), Y = tz(rd.c[i + 1]); if (i === 0) g.moveTo(X, Y); else g.lineTo(X, Y); }
      g.stroke();
    }
    // 建筑（只画高的）
    g.fillStyle = 'rgba(70,78,86,.8)';
    for (const b of raw.buildings) { g.beginPath(); for (let i = 0; i < b.c.length; i += 2) { const X = tx(b.c[i]), Y = tz(b.c[i + 1]); if (i === 0) g.moveTo(X, Y); else g.lineTo(X, Y); } g.closePath(); g.fill(); }
    // 路线
    g.strokeStyle = '#f6b51d'; g.lineWidth = 3.2; g.lineJoin = 'round'; g.beginPath();
    for (let i = 0; i < city.pts.length; i++) { const X = tx(city.pts[i].x), Y = tz(city.pts[i].z); if (i === 0) g.moveTo(X, Y); else g.lineTo(X, Y); }
    g.stroke();
    // 终点
    const e = city.pts[city.pts.length - 1];
    g.fillStyle = '#3ecf7e'; g.beginPath(); g.arc(tx(e.x), tz(e.z), 4.2, 0, 6.28); g.fill();
    return { canvas: c, tx, tz, sc, minx, maxx, minz, maxz };
  }
  const mini = buildMiniMap(220);

  return {
    root, roadMesh, sidewalkL, sidewalkR, sideRoads, hint, greens, waters,
    buildings: B.meshes, buildingMats: B.mats, treeCount: leaves.length, lampCount: poles.length, signCount: signs.length,
    colliders, collides, applyLook, miniMap: mini,
    bounds: { minx, maxx, minz, maxz },
    ssrSelects: [roadMesh, sideRoads],
    info() {
      return {
        routeM: +city.total.toFixed(1), buildings: raw.buildings.length, roads: raw.roads.length,
        greens: (raw.greens || []).length, waters: (raw.waters || []).length,
        trees: leaves.length, lamps: poles.length, signs: signs.length,
        lane: { ...laneStats, subdiv: 6 }, rhythm: { ...rhythm },
        rhythmProps: rhythm.markers + rhythm.shelters,
        buildingMeshes: B.meshes.length, drawRootChildren: root.children.length,
        bounds: { minx: +minx.toFixed(0), maxx: +maxx.toFixed(0), minz: +minz.toFixed(0), maxz: +maxz.toFixed(0) }
      };
    }
  };
}