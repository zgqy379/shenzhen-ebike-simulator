// 真实地图模式：车公庙 → 白石洲（OSRM 路线 + OSM 沿线建筑/道路/绿地/水系）
// 坐标：+X 东、+Z 南（-Z 北），单位米，原点为路线平均经纬度
import * as THREE from 'three';
import { mergeVertices } from 'three/addons/utils/BufferGeometryUtils.js';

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
        // 2026-12-19 W-01：玻璃幕墙底色从深海军蓝（#2c3d4d–#33485a，白天整片读成黑楼）改成反射天空的浅蓝灰，背阴面也能读出玻璃质感
        const gl = g.createLinearGradient(x, y, x + cw, y + ch);
        gl.addColorStop(0, '#5f7a94'); gl.addColorStop(.55, '#adc9df'); gl.addColorStop(1, '#6b859e');
        g.fillStyle = gl; g.fillRect(x + padX, y + padY, cw - padX * 2, ch - padY * 2);
        g.strokeStyle = 'rgba(22,32,42,.85)'; g.lineWidth = 3; g.strokeRect(x + padX, y + padY, cw - padX * 2, ch - padY * 2);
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
        // R2 光影：发光窗不再一律暖白/冷白，混入品红/紫/薄荷等霓虹色，给夜景立面提供彩色光源
        const a = 0.55 + rnd() * 0.42;
        const q = rnd();
        ge.fillStyle = q < 0.46 ? `rgba(255,198,128,${a})` : q < 0.70 ? `rgba(140,214,255,${a})` : q < 0.86 ? `rgba(255,120,212,${a})` : q < 0.94 ? `rgba(178,146,255,${a})` : `rgba(140,255,200,${a})`;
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

// 视觉迭代 R4（细节）：底商 8 开间 / 2048×256 物理分辨率的一店一貌立面——
// 招牌按开间裁切并自适应字号（不再溢出拼接），8 间不重名；橱窗加入透视天花/侧墙/地面、
// 后墙纵深、吊灯、按店型区分的内容剪影（餐饮菜单柜台 / 零售货架 / 维修工具与车影 / 服务柜台）。
// 视觉迭代 R8（P2）：底商由 8 开间扩到 16 开间（同名招牌周期 27m→54m，08/07 同屏不重复）；字号收进开间留边，避免近景被屏幕边缘切字
const GROUND_BAYS = 16;
function makeGroundTex(aniso) {
  const K = 2, bays = GROUND_BAYS, bw = 128, LW = bays * bw, LH = 128;
  const c = document.createElement('canvas'); c.width = LW * K; c.height = LH * K;
  const g = c.getContext('2d'); g.scale(K, K);
  const e = document.createElement('canvas'); e.width = LW * K; e.height = LH * K;
  const ge = e.getContext('2d'); ge.scale(K, K);
  const rnd = seeded(61218);
  g.fillStyle = '#25282c'; g.fillRect(0, 0, LW, LH);
  ge.fillStyle = '#000'; ge.fillRect(0, 0, LW, LH);
  const pool = [
    { nm: '糖水铺', ac: '255,176,60', bg: '#231a11', kind: 'food' },
    { nm: '牛肉丸', ac: '255,90,70', bg: '#241313', kind: 'food' },
    { nm: '猪脚饭', ac: '255,120,60', bg: '#21150f', kind: 'food' },
    { nm: '便利店', ac: '60,220,245', bg: '#0e1e28', kind: 'retail' },
    { nm: '电鸡快修', ac: '70,255,160', bg: '#0c1d15', kind: 'repair' },
    { nm: '快递驿站', ac: '185,115,255', bg: '#1a1428', kind: 'service' },
    { nm: '石磨肠粉', ac: '255,200,80', bg: '#1a1812', kind: 'food' },
    { nm: '柠檬茶', ac: '150,245,95', bg: '#172015', kind: 'drink' },
    { nm: '云吞面', ac: '255,160,70', bg: '#1e160f', kind: 'food' },
    { nm: '烧烤档', ac: '255,95,65', bg: '#201211', kind: 'food' },
    { nm: '鲜果捞', ac: '70,245,175', bg: '#101e18', kind: 'retail' },
    // R9（P2）：05 右缘卡在开间中段，3–4 字店名都会切末字；改 2 字“贴膜”（24px 字号），居中后整词完整入画
    { nm: '贴膜', ac: '90,175,255', bg: '#101927', kind: 'service' },
    { nm: '剪艺理发', ac: '255,100,200', bg: '#211221', kind: 'service' },
    { nm: '街坊药房', ac: '90,240,185', bg: '#0f1c17', kind: 'retail' },
    { nm: '巷口早餐', ac: '255,180,55', bg: '#1e180f', kind: 'food' },
    { nm: '阿嬷奶茶', ac: '255,140,95', bg: '#1d140e', kind: 'drink' },
    { nm: '鹏城通讯', ac: '60,180,255', bg: '#0d1824', kind: 'service' },
    { nm: '电动车行', ac: '255,205,70', bg: '#1b1916', kind: 'repair' }
  ];
  // 8 间不重名 + 每栋楼 U 偏移错开，避免整条街反复出现同一组店名
  const order = pool.map((_, i) => i);
  for (let i = order.length - 1; i > 0; i--) { const j = Math.floor(rnd() * (i + 1)); const t = order[i]; order[i] = order[j]; order[j] = t; }
  const PALS = {
    food: { map: ['#5e4028', '#3b291b', '#1a120d'], em: ['255,196,124', '255,156,90', '120,76,42'] },
    drink: { map: ['#57343a', '#342128', '#160f12'], em: ['255,166,142', '236,116,116', '118,54,60'] },
    retail: { map: ['#2f4d5b', '#20333d', '#0e171d'], em: ['142,226,255', '92,180,228', '48,102,134'] },
    repair: { map: ['#2a403b', '#1c2b29', '#0c1413'], em: ['112,246,192', '74,198,154', '38,102,84'] },
    service: { map: ['#3b3a5b', '#262640', '#11111d'], em: ['186,170,255', '140,122,232', '64,56,118'] }
  };
  for (let b = 0; b < bays; b++) {
    const x0 = b * bw, S = pool[order[b]], ac = S.ac, nm = S.nm, kind = S.kind;
    // R5：每 3 间有 1 间灯箱调暗（深夜打烊/省电），远景不再连成等密度彩虹灯带，仍保留 2/3 亮店招节律
    const litSign = b % 2 === 0;
    // ---- 招牌带（0–32）：底色 + 霓虹描边 + 自适应字号（裁切在开间内，杜绝溢出重字） ----
    g.fillStyle = S.bg; g.fillRect(x0 + 4, 1, bw - 8, 30);
    g.fillStyle = `rgb(${ac})`; g.fillRect(x0 + 4, 1, bw - 8, 2.6); g.fillRect(x0 + 4, 28.4, bw - 8, 2.6); g.fillRect(x0 + 7, 5, 2.6, 21);
    const sg = g.createLinearGradient(0, 4, 0, 28); sg.addColorStop(0, `rgba(${ac},.20)`); sg.addColorStop(1, 'rgba(0,0,0,0)');
    g.fillStyle = sg; g.fillRect(x0 + 11, 4, bw - 17, 24);
    const fs = Math.min(24, Math.floor((bw - 44) / nm.length));
    const fam = b % 3 === 1 ? '"KaiTi","STKaiti","Microsoft YaHei",serif' : (b % 3 === 2 ? '"SimSun","Songti SC","Microsoft YaHei",serif' : '"Microsoft YaHei","PingFang SC",sans-serif');
    g.save(); g.beginPath(); g.rect(x0 + 10, 2, bw - 14, 28); g.clip();
    g.font = `bold ${fs}px ${fam}`; g.textBaseline = 'middle'; g.textAlign = 'center';
    g.shadowColor = `rgba(${ac},.75)`; g.shadowBlur = 5; g.fillStyle = '#fff6e6'; g.fillText(nm, x0 + bw / 2 + (nm.length <= 2 ? -17 : -5), 16.5); g.shadowBlur = 0;
    g.restore();
    ge.fillStyle = litSign ? `rgba(${ac},.60)` : `rgba(${ac},.14)`; ge.fillRect(x0 + 4, 1, bw - 8, 2.6); ge.fillRect(x0 + 4, 28.4, bw - 8, 2.6); ge.fillRect(x0 + 7, 5, 2.6, 21);
    ge.save(); ge.beginPath(); ge.rect(x0 + 10, 2, bw - 14, 28); ge.clip();
    ge.font = `bold ${fs}px ${fam}`; ge.textBaseline = 'middle'; ge.textAlign = 'center';
    ge.fillStyle = litSign ? `rgba(${ac},.95)` : `rgba(${ac},.30)`; ge.fillText(nm, x0 + bw / 2 + (nm.length <= 2 ? -17 : -5), 16.5);
    ge.restore();

    // ---- 橱窗 / 卷闸门（36–114） ----
    const shutter = rnd() < 0.12;
    const wx = x0 + 10, wy = 38, ww = bw - 20, wh = 76;
    if (shutter) {
      const shg = g.createLinearGradient(0, wy, 0, wy + wh); shg.addColorStop(0, '#4c5158'); shg.addColorStop(1, '#3a3e44');
      g.fillStyle = shg; g.fillRect(wx, wy, ww, wh);
      g.strokeStyle = 'rgba(16,18,22,.5)'; g.lineWidth = 1;
      for (let yy = wy + 4; yy < wy + wh; yy += 5) { g.beginPath(); g.moveTo(wx, yy); g.lineTo(wx + ww, yy); g.stroke(); }
      g.fillStyle = 'rgba(18,20,24,.55)'; g.fillRect(wx, wy + wh - 12, ww, 12);
      g.fillStyle = 'rgba(12,14,17,.5)'; g.fillRect(wx, wy, 3, wh); g.fillRect(wx + ww - 3, wy, 3, wh);
      // 招租 / 营业告示（两种样式，避免千篇一律）
      if (rnd() > 0.45) {
        g.fillStyle = '#d8d0bd'; g.fillRect(wx + ww * 0.5 - 15, wy + 14, 30, 36);
        g.fillStyle = '#b34a3e'; g.fillRect(wx + ww * 0.5 - 12, wy + 18, 24, 6);
        g.fillStyle = 'rgba(40,44,48,.72)'; for (let q = 0; q < 4; q++) g.fillRect(wx + ww * 0.5 - 11, wy + 29 + q * 4.4, 16 + (q % 2) * 5, 1.8);
      } else {
        g.fillStyle = `rgba(${ac},.22)`; g.fillRect(wx + ww * 0.5 - 19, wy + 16, 38, 28);
        g.strokeStyle = `rgba(${ac},.8)`; g.lineWidth = 1.5; g.strokeRect(wx + ww * 0.5 - 19, wy + 16, 38, 28);
        g.fillStyle = `rgb(${ac})`; g.font = 'bold 13px "Microsoft YaHei",sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText('招租', wx + ww * 0.5, wy + 30);
      }
      ge.fillStyle = 'rgba(24,16,10,.25)'; ge.fillRect(wx, wy, ww, wh);
    } else {
      const P = PALS[kind];
      // 室内底色（上暖下暗）
      const gl = g.createLinearGradient(0, wy, 0, wy + wh);
      gl.addColorStop(0, P.map[0]); gl.addColorStop(.45, P.map[1]); gl.addColorStop(1, P.map[2]);
      g.fillStyle = gl; g.fillRect(wx, wy, ww, wh);
      // ---- 透视盒体：后墙 / 侧墙 / 天花 / 地面，制造纵深 ----
      const bx0 = wx + ww * 0.15, bx1 = wx + ww * 0.85, by0 = wy + 13, by1 = wy + wh * 0.64;
      g.fillStyle = 'rgba(6,8,11,.42)';
      g.beginPath(); g.moveTo(wx, wy); g.lineTo(bx0, by0); g.lineTo(bx0, by1); g.lineTo(wx, wy + wh); g.closePath(); g.fill();
      g.beginPath(); g.moveTo(wx + ww, wy); g.lineTo(bx1, by0); g.lineTo(bx1, by1); g.lineTo(wx + ww, wy + wh); g.closePath(); g.fill();
      g.fillStyle = 'rgba(7,8,11,.5)'; g.beginPath(); g.moveTo(wx, wy); g.lineTo(wx + ww, wy); g.lineTo(bx1, by0); g.lineTo(bx0, by0); g.closePath(); g.fill();
      const bwg = g.createLinearGradient(0, by0, 0, by1);
      bwg.addColorStop(0, `rgba(${P.em[0]},.62)`); bwg.addColorStop(.55, `rgba(${P.em[1]},.36)`); bwg.addColorStop(1, `rgba(${P.em[2]},.2)`);
      g.fillStyle = bwg; g.fillRect(bx0, by0, bx1 - bx0, by1 - by0);
      // 天花灯槽（透视梯形）
      g.fillStyle = `rgba(${P.em[0]},.5)`; g.beginPath(); g.moveTo(wx + ww * .18, wy + 2.2); g.lineTo(wx + ww * .82, wy + 2.2); g.lineTo(bx1 - 4, by0 + 2.4); g.lineTo(bx0 + 4, by0 + 2.4); g.closePath(); g.fill();
      // 地面透视（靠后亮、靠前暗）
      const fl = g.createLinearGradient(0, by1, 0, wy + wh);
      fl.addColorStop(0, `rgba(${P.em[1]},.24)`); fl.addColorStop(1, 'rgba(6,8,10,.5)');
      g.fillStyle = fl; g.beginPath(); g.moveTo(bx0, by1); g.lineTo(bx1, by1); g.lineTo(wx + ww, wy + wh); g.lineTo(wx, wy + wh); g.closePath(); g.fill();
      // 吊灯（细线 + 发光灯罩 + 地面小光斑）
      const lampXs = [0.22, 0.5, 0.78];
      for (let k = 0; k < lampXs.length; k++) {
        const lx = wx + ww * lampXs[k], ly = by0 + 4 + (k % 2) * 2.5;
        g.strokeStyle = 'rgba(10,11,14,.85)'; g.lineWidth = 1.1; g.beginPath(); g.moveTo(lx, wy + 2); g.lineTo(lx, ly - 1.5); g.stroke();
        g.fillStyle = 'rgba(255,242,216,.95)'; g.beginPath(); g.arc(lx, ly, 2.2, 0, 6.283); g.fill();
        g.fillStyle = `rgba(${P.em[0]},.28)`; g.beginPath(); g.arc(lx, ly, 5.0, 0, 6.283); g.fill();
        ge.fillStyle = `rgba(${P.em[0]},.95)`; ge.beginPath(); ge.arc(lx, ly, 2.8, 0, 6.283); ge.fill();
      }
      // ---- 店型内容剪影（后墙 → 中景 → 前景柜台/桌面） ----
      const bwd = bx1 - bx0, bhd = by1 - by0;
      if (kind === 'food' || kind === 'drink') {
        // 后墙菜单灯箱：2 行发亮菜牌 + 小字行
        g.fillStyle = 'rgba(12,10,8,.72)'; g.fillRect(bx0 + bwd * .12, by0 + 3, bwd * .58, bhd * .34);
        for (let r = 0; r < 2; r++) for (let q = 0; q < 3; q++) {
          g.fillStyle = `rgba(${P.em[0]},${.5 + rnd() * .25})`; g.fillRect(bx0 + bwd * (.15 + q * .185), by0 + 5 + r * 6.2, bwd * .16, 4.2);
        }
        // 后操作台 + 蒸笼/锅/瓶（圆与矩形剪影）
        g.fillStyle = 'rgba(24,17,12,.78)'; g.fillRect(bx0 + 2, by1 - 7, bwd - 4, 7);
        for (let q = 0; q < 5; q++) { g.fillStyle = `rgba(${P.em[1]},.45)`; g.fillRect(bx0 + 6 + q * (bwd - 12) / 5, by1 - 11 - (q % 2) * 2, 5, 5); }
        // 前景吧台 + 高脚凳（压暗剪影，产生前后层次）
        g.fillStyle = 'rgba(10,12,14,.78)'; g.fillRect(wx + ww * .1, wy + wh - 17, ww * .8, 4);
        g.fillStyle = 'rgba(255,232,198,.16)'; g.fillRect(wx + ww * .1, wy + wh - 17, ww * .8, 1.2);
        for (let q = 0; q < 3; q++) { const sx = wx + ww * (.24 + q * .26); g.fillStyle = 'rgba(10,12,14,.8)'; g.fillRect(sx - 1.4, wy + wh - 14, 2.8, 12); g.beginPath(); g.arc(sx, wy + wh - 14, 4.6, 0, 6.283); g.fill(); }
        if (kind === 'drink') { // 吧台杯瓶 & 吸管筒
          for (let q = 0; q < 4; q++) { g.fillStyle = `rgba(${P.em[0]},.65)`; g.fillRect(wx + ww * (.16 + q * .055), wy + wh - 24, 3.2, 7); }
        }
        ge.fillStyle = `rgba(${P.em[0]},.24)`; ge.fillRect(bx0, by0, bwd, bhd * .42);
      } else if (kind === 'retail') {
        // 后墙货架 3 层（透视缩小），每层彩色商品块 + 价签
        for (let r = 0; r < 3; r++) {
          const sy = by0 + 5 + r * (bhd - 10) / 3, sh = (bhd - 12) / 3 - 2;
          g.fillStyle = 'rgba(10,12,14,.55)'; g.fillRect(bx0 + 3, sy + sh, bwd - 6, 1.6);
          for (let q = 0; q < 7; q++) {
            const px = bx0 + 5 + q * (bwd - 10) / 7;
            g.fillStyle = `hsla(${Math.floor(rnd() * 360)},52%,${48 + rnd() * 18}%,${.55 + rnd() * .3})`;
            g.fillRect(px, sy + 1 + rnd() * 2, (bwd - 14) / 7 - 1.2, sh - 2 - rnd() * 2);
          }
        }
        // 顶部吊牌（分区指示）
        g.fillStyle = `rgba(${P.em[0]},.55)`; g.fillRect(bx0 + bwd * .36, by0 - 1, bwd * .28, 4.5);
        // 收银台
        g.fillStyle = 'rgba(9,11,14,.8)'; g.fillRect(wx + ww * .58, wy + wh - 22, ww * .3, 14);
        g.fillStyle = `rgba(${P.em[0]},.4)`; g.fillRect(wx + ww * .6, wy + wh - 25, 8, 4);
        ge.fillStyle = `rgba(${P.em[0]},.22)`; ge.fillRect(bx0, by0 + 3, bwd, bhd * .55);
      } else if (kind === 'repair') {
        // 后墙洞洞板 + 工具剪影（扳手/螺丝刀/挂件）
        g.fillStyle = 'rgba(10,14,13,.66)'; g.fillRect(bx0 + 3, by0 + 3, bwd * .6, bhd * .44);
        g.strokeStyle = `rgba(${P.em[0]},.55)`; g.lineWidth = 1.4;
        for (let q = 0; q < 4; q++) { const tx = bx0 + 9 + q * (bwd * .52) / 4; g.beginPath(); g.moveTo(tx, by0 + 7); g.lineTo(tx, by0 + bhd * .36); g.stroke(); g.beginPath(); g.arc(tx, by0 + 7, 2, 0, 6.283); g.stroke(); }
        // 举升架上的电鸡侧影：两轮 + 车架 + 车把 + 座
        const sx = bx0 + bwd * .68, sy = by1 - 2, sr = 6.2;
        g.strokeStyle = 'rgba(8,11,10,.85)'; g.lineWidth = 2.2;
        g.beginPath(); g.arc(sx, sy, sr, 0, 6.283); g.stroke(); g.beginPath(); g.arc(sx + 19, sy, sr, 0, 6.283); g.stroke();
        g.beginPath(); g.moveTo(sx, sy); g.lineTo(sx + 6, sy - 12); g.lineTo(sx + 15, sy - 12); g.lineTo(sx + 19, sy); g.stroke();
        g.beginPath(); g.moveTo(sx + 15, sy - 12); g.lineTo(sx + 17, sy - 20); g.lineTo(sx + 12, sy - 21); g.stroke();
        g.lineWidth = 3; g.beginPath(); g.moveTo(sx + 5, sy - 15); g.lineTo(sx + 12, sy - 15); g.stroke();
        // 工作台 + 零件盒
        g.fillStyle = 'rgba(9,12,12,.8)'; g.fillRect(wx + ww * .1, wy + wh - 19, ww * .38, 10);
        g.fillStyle = `rgba(${P.em[1]},.4)`; for (let q = 0; q < 3; q++) g.fillRect(wx + ww * .13 + q * 8, wy + wh - 23, 6, 4);
        ge.fillStyle = `rgba(${P.em[0]},.2)`; ge.fillRect(bx0, by0 + 3, bwd, bhd * .5);
      } else {
        // service（驿站/维修/理发/通讯）：后墙格架 + 柜台 + 屏幕/货格亮点
        g.fillStyle = 'rgba(9,11,16,.62)'; g.fillRect(bx0 + 4, by0 + 3, bwd - 8, bhd * .45);
        for (let r = 0; r < 2; r++) for (let q = 0; q < 5; q++) {
          const lit = rnd() > .4;
          g.fillStyle = lit ? `rgba(${P.em[0]},${.35 + rnd() * .3})` : 'rgba(24,26,36,.8)';
          g.fillRect(bx0 + 7 + q * (bwd - 16) / 5, by0 + 6 + r * (bhd * .43) / 2, (bwd - 22) / 5, (bhd * .43) / 2 - 3);
        }
        // 柜台 + 立式屏/收银机
        g.fillStyle = 'rgba(8,10,14,.82)'; g.fillRect(wx + ww * .14, wy + wh - 22, ww * .55, 13);
        g.fillStyle = `rgba(${P.em[0]},.6)`; g.fillRect(wx + ww * .5, wy + wh - 28, 9, 6);
        ge.fillStyle = `rgba(${P.em[0]},.26)`; ge.fillRect(bx0, by0 + 3, bwd, bhd * .4);
      }
      // 玻璃斜反光带（比 R3 略清晰，表现玻璃面）
      g.save(); g.beginPath(); g.rect(wx, wy, ww, wh); g.clip();
      g.fillStyle = 'rgba(235,244,255,.085)'; g.beginPath(); g.moveTo(wx + ww * 0.10, wy + wh); g.lineTo(wx + ww * 0.32, wy); g.lineTo(wx + ww * 0.47, wy); g.lineTo(wx + ww * 0.25, wy + wh); g.fill();
      g.fillStyle = 'rgba(235,244,255,.05)'; g.beginPath(); g.moveTo(wx + ww * 0.44, wy + wh); g.lineTo(wx + ww * 0.66, wy); g.lineTo(wx + ww * 0.72, wy); g.lineTo(wx + ww * 0.5, wy + wh); g.fill();
      g.restore();
      // 门框窗框：竖梃 + 横档
      g.fillStyle = 'rgba(8,10,13,.86)';
      for (const u of [0.35, 0.68]) g.fillRect(wx + ww * u - 1.6, wy, 3.2, wh);
      g.fillRect(wx, wy + 11.5, ww, 2.6); g.fillRect(wx, wy, ww, 2.4); g.fillRect(wx, wy + wh - 2.6, ww, 2.6);
      // 门（部分开间）：深色窄框 + 把手 + 门缝暖光
      if (rnd() > 0.4) {
        const doorLeft = rnd() > .5, dw = 19, dx = doorLeft ? wx + 2 : wx + ww - 2 - dw;
        g.fillStyle = 'rgba(7,9,12,.86)'; g.fillRect(dx, wy + 9, dw, wh - 9);
        g.strokeStyle = 'rgba(205,200,185,.42)'; g.lineWidth = 1.2; g.strokeRect(dx + 1.4, wy + 10.4, dw - 2.8, wh - 11.8);
        g.fillStyle = 'rgba(215,210,195,.78)'; g.fillRect(dx + (doorLeft ? dw - 4 : 2.6), wy + 46, 1.6, 9);
        g.fillStyle = `rgba(${P.em[0]},.25)`; g.fillRect(dx + (doorLeft ? dw : 0), wy + 11, 1.2, wh - 13);
      }
      // 玻璃贴纸 / 海报（只贴在不挡主门的一侧）
      if (rnd() > 0.4) {
        const px = wx + ww * .72, py = wy + 17 + rnd() * 4, pw = 17, ph = 20;
        g.fillStyle = 'rgba(12,15,19,.4)'; g.fillRect(px + 1, py + 1, pw, ph);
        g.fillStyle = rnd() > .5 ? '#e2d8c2' : `rgba(${P.em[0]},.88)`; g.fillRect(px, py, pw, ph);
        g.fillStyle = 'rgba(170,56,46,.9)'; g.fillRect(px + 2.5, py + 3, pw - 5, 4);
        g.fillStyle = 'rgba(32,36,42,.75)'; for (let q = 0; q < 3; q++) g.fillRect(px + 2.5, py + 10 + q * 3.2, pw - 6 - (q % 2) * 3, 1.3);
      }
      // 自发光层：保留室内色相与灯位，叠黑窗框/门
      ge.save(); ge.beginPath(); ge.rect(wx, wy, ww, wh); ge.clip();
      const gg = ge.createLinearGradient(0, wy, 0, wy + wh);
      gg.addColorStop(0, `rgba(${P.em[0]},.30)`); gg.addColorStop(.55, `rgba(${P.em[1]},.20)`); gg.addColorStop(1, `rgba(${P.em[2]},.10)`);
      ge.fillStyle = gg; ge.fillRect(wx, wy, ww, wh);
      ge.restore();
      ge.fillStyle = 'rgba(4,5,7,.7)'; for (const u of [0.35, 0.68]) ge.fillRect(wx + ww * u - 1.6, wy, 3.2, wh); ge.fillRect(wx, wy + 11.5, ww, 2.6); ge.fillRect(wx, wy, ww, 2.4); ge.fillRect(wx, wy + wh - 2.6, ww, 2.6);
    }
    // 首层壁柱 / 踢脚（压暗收口）
    g.fillStyle = '#282a2e'; g.fillRect(x0, 0, 6, LH); g.fillStyle = 'rgba(130,126,118,.32)'; g.fillRect(x0 + 6, 0, 2, LH);
    g.fillStyle = '#202226'; g.fillRect(x0, LH - 10, bw, 10);
    // 门楣雨棚阴影
    g.fillStyle = 'rgba(12,14,16,.55)'; g.fillRect(x0 + 4, 32, bw - 8, 4.5);
    ge.fillStyle = 'rgba(0,0,0,.85)'; ge.fillRect(x0, 0, 6, LH); ge.fillRect(x0, LH - 10, bw, 10); ge.fillRect(x0 + 4, 32, bw - 8, 4.5);
  }
  const map = new THREE.CanvasTexture(c); map.colorSpace = THREE.SRGBColorSpace; map.wrapS = map.wrapT = THREE.RepeatWrapping; map.anisotropy = aniso;
  const emissiveMap = new THREE.CanvasTexture(e); emissiveMap.colorSpace = THREE.SRGBColorSpace; emissiveMap.wrapS = emissiveMap.wrapT = THREE.RepeatWrapping; emissiveMap.anisotropy = aniso;
  return { map, emissiveMap };
}
function makeRadialTex() {
  const c = document.createElement('canvas'); c.width = c.height = 128;
  const g = c.getContext('2d');
  const gr = g.createRadialGradient(64, 64, 2, 64, 64, 62);
  gr.addColorStop(0, 'rgba(255,228,190,.58)'); gr.addColorStop(.35, 'rgba(255,214,160,.24)'); gr.addColorStop(1, 'rgba(255,190,120,0)');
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

// 视觉迭代 R2（光影）：店铺橱窗贴图——用带色温的货架/灯带/门框/反光取代纯色发光板，并压低整体亮度防过曝
function makeShopWinTex(accent) {
  const W = 256, H = 96, K = 2;
  const c = document.createElement('canvas'); c.width = W * K; c.height = H * K;
  const g = c.getContext('2d'); g.scale(K, K);
  const base = g.createLinearGradient(0, 0, 0, H);
  base.addColorStop(0, '#46382a'); base.addColorStop(.5, '#281f17'); base.addColorStop(1, '#110e0b');
  g.fillStyle = base; g.fillRect(0, 0, W, H);
  g.globalAlpha = 0.28; g.fillStyle = accent; g.fillRect(0, 0, W, H); g.globalAlpha = 1;
  const ceil = g.createLinearGradient(0, 0, 0, H);
  ceil.addColorStop(0, 'rgba(255,226,184,.55)'); ceil.addColorStop(.35, 'rgba(255,202,142,.2)'); ceil.addColorStop(1, 'rgba(0,0,0,0)');
  g.fillStyle = ceil; g.fillRect(0, 0, W, H);
  for (let r = 0; r < 3; r++) {
    const y = 22 + r * 20;
    g.fillStyle = 'rgba(18,14,11,.5)'; g.fillRect(8, y + 11, W - 16, 4);
    for (let x = 14; x < W - 14; x += 19) {
      g.fillStyle = `hsla(${(x * 7 + r * 53) % 360},46%,50%,.34)`;
      g.fillRect(x, y, 10, 10);
    }
  }
  g.fillStyle = 'rgba(8,10,12,.86)';
  for (const x of [W * 0.34, W * 0.67]) g.fillRect(x - 2, 0, 4, H);
  g.fillRect(0, 0, W, 4); g.fillRect(0, H - 5, W, 5);
  g.fillStyle = 'rgba(8,10,12,.8)'; g.fillRect(W * 0.71, 12, W * 0.16, H - 12);
  g.strokeStyle = 'rgba(224,214,196,.32)'; g.lineWidth = 1.5; g.strokeRect(W * 0.71 + 2, 14, W * 0.16 - 4, H - 16);
  g.save(); g.globalAlpha = 0.08; g.fillStyle = '#fff';
  g.beginPath(); g.moveTo(W * 0.1, H); g.lineTo(W * 0.28, 0); g.lineTo(W * 0.38, 0); g.lineTo(W * 0.2, H); g.fill(); g.restore();
  const bot = g.createLinearGradient(0, H - 22, 0, H);
  bot.addColorStop(0, 'rgba(0,0,0,0)'); bot.addColorStop(1, 'rgba(0,0,0,.6)');
  g.fillStyle = bot; g.fillRect(0, H - 22, W, 22);
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 4; return t;
}

// 视觉迭代 R3（材质）：竖向霓虹侧招贴图（从建筑立面伸向人行道上方，沿街可见的发光实体）
function makeBladeTex(name, sub, accent) {
  // R4 细节：2× 物理分辨率（256×1024）＋ 更大字重与暗描边，远看仍是清楚的四字竖招而不是一团糊光
  const W = 128, H = 512, K = 2;
  const c = document.createElement('canvas'); c.width = W * K; c.height = H * K;
  const g = c.getContext('2d'); g.scale(K, K);
  const bg = g.createLinearGradient(0, 0, W, H);
  bg.addColorStop(0, '#0b0e14'); bg.addColorStop(.5, '#131019'); bg.addColorStop(1, '#07090d');
  g.fillStyle = bg; g.fillRect(0, 0, W, H);
  // 霓虹描边（外晕 + 实线）
  g.strokeStyle = accent; g.globalAlpha = .24; g.lineWidth = 12; g.strokeRect(6, 6, W - 12, H - 12); g.globalAlpha = 1;
  g.lineWidth = 4.5; g.strokeRect(7, 7, W - 14, H - 14);
  g.strokeStyle = 'rgba(255,255,255,.35)'; g.lineWidth = 1.2; g.strokeRect(10.5, 10.5, W - 21, H - 21);
  // 顶部 24H 徽章
  g.fillStyle = accent; g.beginPath(); g.arc(W / 2, 32, 14, 0, 6.283); g.fill();
  g.fillStyle = '#080a0e'; g.font = 'bold 16px Arial,sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText('24H', W / 2, 33);
  g.fillStyle = accent; g.fillRect(24, 54, W - 48, 2);
  // R8（P2）：竖排店名加大字芯并统一为亮白芯（不再隔字换色），加粗深描边 + 外晕，远处青/绿竖招也能辨字
  const chars = [...name].slice(0, 4);
  const fs = chars.length >= 4 ? 64 : 72;
  const step = chars.length >= 4 ? 86 : 96;
  const cy = 248, y0 = cy - (chars.length - 1) * step * 0.5;
  g.font = `bold ${fs}px "Microsoft YaHei","PingFang SC",sans-serif`; g.textAlign = 'center'; g.textBaseline = 'middle';
  for (let i = 0; i < chars.length; i++) {
    const y = y0 + i * step;
    g.lineWidth = 7; g.strokeStyle = 'rgba(4,6,9,.95)'; g.strokeText(chars[i], W / 2, y);
    g.shadowColor = accent; g.shadowBlur = 8;
    g.fillStyle = '#fff6e8'; g.fillText(chars[i], W / 2, y);
    g.shadowBlur = 0;
  }
  g.fillStyle = accent; g.fillRect(24, H - 42, W - 48, 2);
  g.fillStyle = 'rgba(255,248,236,.92)'; g.font = 'bold 15px "Microsoft YaHei","PingFang SC",sans-serif'; g.fillText((sub || '').slice(0, 4), W / 2, H - 22);
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 8; return t;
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
  // 视觉迭代 R1（结构）：uv 尺度按「贴图列数 × 开间」「贴图行数 × 层高」换算（旧实现一个 4×3 窗格贴图被压进 1 个开间/1 层，窗格缩小 3–4 倍，远景糊成点阵）
  const groups = {
    office: { pos: [], nor: [], uv: [], col: [], idx: [], bay: 3.4, floor: 3.5, cols: 4, rows: 3 },
    residential: { pos: [], nor: [], uv: [], col: [], idx: [], bay: 3.6, floor: 3.0, cols: 3, rows: 3 },
    village: { pos: [], nor: [], uv: [], col: [], idx: [], bay: 2.8, floor: 2.9, cols: 4, rows: 4 }
  };
  // 首层底商（所有建筑类型共用一套贴图与材质，合并为 1 个 draw call；贴图内 4 开间一排）
  const ground = { pos: [], nor: [], uv: [], col: [], idx: [] };
  const roof = { pos: [], nor: [], col: [] };
  const colliders = [];
  const rnd = seeded(20261218);
  const BASE_H = 4.15, PARAPET_H = 0.75;
  function pushQuad(arr, baseVerts, x1, z1, x2, z2, yb, yt, nx, nz, u0, u1, v0, v1, tr, tg, tb, cb, ct, wsign, ex, ez) {
    const base = arr.pos.length / 3;
    arr.pos.push(x1, yb, z1, x2, yb, z2, x2, yt, z2, x1, yt, z1);
    arr.nor.push(nx, 0, nz, nx, 0, nz, nx, 0, nz, nx, 0, nz);
    arr.uv.push(u0, v0, u1, v0, u1, v1, u0, v1);
    arr.col.push(tr * cb, tg * cb, tb * cb, tr * cb, tg * cb, tb * cb, tr * ct, tg * ct, tb * ct, tr * ct, tg * ct, tb * ct);
    if ((-ez) * nx + ex * nz >= 0) arr.idx.push(base, base + 1, base + 2, base, base + 2, base + 3);
    else arr.idx.push(base, base + 2, base + 1, base, base + 3, base + 2);
  }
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
    const baseH = Math.min(h, BASE_H);
    const hasUpper = h > baseH + 0.4;
    const uScale = G.bay * G.cols, vScale = G.floor * G.rows;
    // R4 细节：底商贴图为 8 开间，每栋楼沿周长起点随机错开，避免整条街同一组店名按固定间距复读
    const groundOff = rnd();
    for (let i = 0; i < n; i++) {
      const x1 = flat[i * 2], z1 = flat[i * 2 + 1];
      const j = (i + 1) % n;
      const x2 = flat[j * 2], z2 = flat[j * 2 + 1];
      const ex = x2 - x1, ez = z2 - z1, el = Math.hypot(ex, ez);
      if (el < 0.4) continue;
      // 外法线由多边形有向面积决定（投影后 +X 东、+Z 南，绕序与地理坐标相反）
      const nx = wsign * ez / el, nz = -wsign * ex / el;
      // R3 材质：环向为逆时针(wsign>0)的楼栋，边方向在室外观感里指向屏幕左，需反向 U 保证底商店名从左到右正向可读。
      // R8（P2）：U 必须沿整圈周长连续（groundOff − perim/…），旧实现逐边交换 gu0/gu1 会在每个转角产生 1–2 个开间的相位跳变，
      // 导致两面临街墙在转角处各显示半截招牌、视觉叠成“糖水铺吞面”这类错字；连续后转角两侧开间自然衔接。
      const su = wsign > 0 ? -1 : 1;
      const gu0 = groundOff + su * perim / (G.bay * GROUND_BAYS), gu1 = groundOff + su * (perim + el) / (G.bay * GROUND_BAYS);
      pushQuad(ground, 0, x1, z1, x2, z2, 0, baseH, nx, nz, gu0, gu1, 0, baseH / BASE_H, tr, tg, tb, 0.84, 1.0, wsign, ex, ez);
      // 标准层
      if (hasUpper) {
        const u0 = perim / uScale, u1 = (perim + el) / uScale;
        const v0 = baseH / vScale, v1 = h / vScale;
        const cb = 0.62 + 0.38 * (baseH / h);
        pushQuad(G, 0, x1, z1, x2, z2, baseH, h, nx, nz, wsign > 0 ? u1 : u0, wsign > 0 ? u0 : u1, v0, v1, tr, tg, tb, cb, 1.0, wsign, ex, ez);
      }
      // 女儿墙：楼顶轮廓收口，代替原来光秃的平顶（非索引三角形，和屋顶多边形共用同一 BufferGeometry）
      const pc = 0.36;
      const pr = 0.52 + rnd() * 0.08, pg = 0.50 + rnd() * 0.08, pb = 0.46 + rnd() * 0.08;
      const pv = [[x1, h, z1], [x2, h, z2], [x2, h + PARAPET_H, z2], [x1, h, z1], [x2, h + PARAPET_H, z2], [x1, h + PARAPET_H, z1]];
      for (const [px, py, pz] of pv) { roof.pos.push(px, py, pz); roof.nor.push(nx, 0, nz); roof.col.push(pr * pc, pg * pc, pb * pc); }
      perim += el;
    }
    // 屋顶
    const rr = 0.15 + rnd() * 0.05, rg = 0.16 + rnd() * 0.05, rb = 0.17 + rnd() * 0.05;
    addPolyGeometry(roof.pos, roof.nor, roof.col, flat, h + 0.05, rr, rg, rb);
    // 屋顶机房：只给中高层，收小体量、压回冷灰混凝土色（配合 addBox 颜色通道修复，不再出现亮黄残块）
    if (h >= 45) {
      const cx = (minx + maxx) / 2, cz = (minz + maxz) / 2;
      const bw = Math.min(maxx - minx, maxz - minz) * (0.12 + rnd() * 0.10);
      const bh = 1.2 + rnd() * 1.8;
      addBox(roof.pos, roof.nor, roof.col, cx + (rnd() - .5) * (maxx - minx) * 0.22, h, cz + (rnd() - .5) * (maxz - minz) * 0.22, bw, bh, bw, 0.075, 0.08, 0.09);
      // R5/R8：天线/桅杆用深冷钢灰（深色细杆不抢天际线，颜色通道修复后按设定正常着色）
      if (h >= 80) addBox(roof.pos, roof.nor, roof.col, cx, h + bh, cz, 0.16, 5 + rnd() * 4, 0.16, 0.11, 0.12, 0.14);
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
  if (ground.idx.length) {
    const gtex = makeGroundTex(aniso);
    const gmat = new THREE.MeshStandardMaterial({
      map: gtex.map, emissiveMap: gtex.emissiveMap, emissive: 0xffffff, emissiveIntensity: 0.06,
      roughness: 0.68, metalness: 0.10, vertexColors: true, side: THREE.FrontSide
    });
    mats.ground = gmat;
    const gg = new THREE.BufferGeometry();
    gg.setAttribute('position', new THREE.Float32BufferAttribute(ground.pos, 3));
    gg.setAttribute('normal', new THREE.Float32BufferAttribute(ground.nor, 3));
    gg.setAttribute('uv', new THREE.Float32BufferAttribute(ground.uv, 2));
    gg.setAttribute('color', new THREE.Float32BufferAttribute(ground.col, 3));
    gg.setIndex(ground.idx);
    const gm = new THREE.Mesh(gg, gmat);
    gm.castShadow = false; gm.receiveShadow = true; gm.name = 'buildings-ground';
    meshes.push(gm);
  }
  const roofMat = new THREE.MeshStandardMaterial({ vertexColors: true, roughness: 0.88, metalness: 0.04, side: THREE.DoubleSide });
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
  // R8（P2）：内层 quad 参数曾命名为 b，遮蔽了外层的蓝色通道 b，导致 col.push(r,g,b) 把顶点数组写进 Float32 颜色缓冲区变成 NaN，
  // 屋顶机房/天线因此被 GPU 渲染成亮黄色残块（06 塔顶黄斑的真因）；改名 p0..p3 后恢复深冷钢灰。
  const quad = (p0, p1, p2, p3, nx, ny, nz) => {
    pos.push(...p0, ...p1, ...p2, ...p0, ...p2, ...p3);
    for (let i = 0; i < 6; i++) { nor.push(nx, ny, nz); col.push(r, g, b); }
  };
  quad([x0, y1, z1], [x1, y1, z1], [x1, y1, z0], [x0, y1, z0], 0, 1, 0);
  quad([x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1], 0, 0, 1);
  quad([x1, y0, z0], [x0, y0, z0], [x0, y1, z0], [x1, y1, z0], 0, 0, -1);
  quad([x1, y0, z1], [x1, y0, z0], [x1, y1, z0], [x1, y1, z1], 1, 0, 0);
  quad([x0, y0, z0], [x0, y0, z1], [x0, y1, z1], [x0, y1, z0], -1, 0, 0);
}

// 绕 Y 轴旋转的盒子（只推 5 个面，省底面无用三角），写入 pos/nor/col 数组；用于把 17 块店招的背板/立柱/橱窗框合并为 1 个 mesh
function pushOrientedBox(pos, nor, col, cx, cy, cz, w, h, d, yaw, r, g, b) {
  const x0 = -w / 2, x1 = w / 2, y0 = -h / 2, y1 = h / 2, z0 = -d / 2, z1 = d / 2;
  const ca = Math.cos(yaw), sa = Math.sin(yaw);
  const wp = (lx, ly, lz) => [cx + lx * ca + lz * sa, cy + ly, cz - lx * sa + lz * ca];
  const wn = (nx, ny, nz) => [nx * ca + nz * sa, ny, -nx * sa + nz * ca];
  const quad = (a, b2, c, d2, nx, ny, nz) => {
    const n = wn(nx, ny, nz);
    for (const lp of [a, b2, c, a, c, d2]) {
      const p = wp(lp[0], lp[1], lp[2]);
      pos.push(p[0], p[1], p[2]); nor.push(n[0], n[1], n[2]); col.push(r, g, b);
    }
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

  // 视觉迭代 R3（材质）：512² 多层沥青（大色斑/修补块/粗骨料/细砂/裂缝油渍）＋粗糙度分区贴图（水洼低粗糙、干区高粗糙）
  const asphaltTex = (() => {
    const S = 512;
    const c = document.createElement('canvas'); c.width = c.height = S; const g = c.getContext('2d');
    g.fillStyle = '#353b43'; g.fillRect(0, 0, S, S);
    const rnd = seeded(9911);
    // R4 细节：柔和大尺度色斑（旧值 .06–.19 在白天读成大片油污/破补丁），只保留轻微磨损层次
    for (let i = 0; i < 18; i++) {
      const x = rnd() * S, y = rnd() * S, r = 46 + rnd() * 110;
      const gr = g.createRadialGradient(x, y, 2, x, y, r);
      const dark = rnd() > 0.55; const a = 0.02 + rnd() * 0.045;
      gr.addColorStop(0, dark ? `rgba(20,24,29,${a})` : `rgba(126,134,142,${a})`); gr.addColorStop(1, 'rgba(0,0,0,0)');
      g.fillStyle = gr; g.beginPath(); g.arc(x, y, r, 0, 6.283); g.fill();
    }
    // 沥青修补方块 / 旧补丁边线（细线、低对比，不再像大块补丁）
    for (let i = 0; i < 3; i++) {
      const x = rnd() * (S - 140), y = rnd() * (S - 90), w = 60 + rnd() * 70, h = 36 + rnd() * 44;
      g.fillStyle = `rgba(22,26,31,${0.04 + rnd() * 0.04})`; g.fillRect(x, y, w, h);
      g.strokeStyle = 'rgba(16,19,22,.18)'; g.lineWidth = 1.2; g.strokeRect(x, y, w, h);
    }
    // 粗骨料 + 细砂粒（多尺度、低对比，避免远处一片均匀噪点）
    for (let i = 0; i < 10500; i++) {
      const v = 58 + rnd() * 78; const sz = 0.7 + rnd() * 2.2;
      g.fillStyle = `rgba(${v},${v + 3},${v + 7},${0.12 + rnd() * 0.22})`;
      g.fillRect(rnd() * S, rnd() * S, sz, sz);
    }
    for (let i = 0; i < 900; i++) {
      g.fillStyle = `rgba(155,165,174,${0.08 + rnd() * 0.16})`;
      g.fillRect(rnd() * S, rnd() * S, 1 + rnd() * 1.4, 1 + rnd() * 1.4);
    }
    // 裂缝 / 灌缝沥青线
    const rnd2 = seeded(3321);
    for (let i = 0; i < 9; i++) {
      g.strokeStyle = `rgba(20,24,28,${0.12 + rnd2() * 0.13})`; g.lineWidth = 0.7 + rnd2() * 1.1;
      g.beginPath(); let x = rnd2() * S, y = rnd2() * S; g.moveTo(x, y);
      for (let s = 0; s < 4; s++) { x += (rnd2() - 0.35) * 70; y += 18 + rnd2() * 44; g.quadraticCurveTo(x + (rnd2() - 0.5) * 26, y - 12, x, y); }
      g.stroke();
    }
    // 油渍 / 轮胎磨亮暗印
    for (let i = 0; i < 5; i++) {
      const x = rnd() * S, y = rnd() * S, r = 14 + rnd() * 24;
      const gr = g.createRadialGradient(x, y, 1, x, y, r);
      gr.addColorStop(0, 'rgba(9,11,14,.35)'); gr.addColorStop(.6, 'rgba(9,11,14,.14)'); gr.addColorStop(1, 'rgba(9,11,14,0)');
      g.fillStyle = gr; g.beginPath(); g.arc(x, y, r, 0, 6.283); g.fill();
    }
    const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.wrapS = t.wrapT = THREE.RepeatWrapping; t.anisotropy = aniso; return t;
  })();
  // 粗糙度贴图：暗 = 光滑积水区（低粗糙度），亮 = 干燥磨损区；与光照 wet 参数相乘
  const roadRoughTex = (() => {
    const S = 256;
    const c = document.createElement('canvas'); c.width = c.height = S; const g = c.getContext('2d');
    g.fillStyle = '#b4b4b4'; g.fillRect(0, 0, S, S);
    const rnd = seeded(7731);
    for (let i = 0; i < 20; i++) {
      const x = rnd() * S, y = rnd() * S, rx = 20 + rnd() * 58, ry = 12 + rnd() * 34;
      g.save(); g.translate(x, y); g.scale(1, ry / rx);
      const gr = g.createRadialGradient(0, 0, 2, 0, 0, rx);
      const smooth = rnd() > 0.38;
      gr.addColorStop(0, smooth ? 'rgba(70,70,70,.85)' : 'rgba(232,232,232,.55)');
      gr.addColorStop(.6, smooth ? 'rgba(96,96,96,.45)' : 'rgba(220,220,220,.28)');
      gr.addColorStop(1, 'rgba(180,180,180,0)');
      g.fillStyle = gr; g.beginPath(); g.arc(0, 0, rx, 0, 6.283); g.fill(); g.restore();
    }
    for (let i = 0; i < 30; i++) {
      g.strokeStyle = `rgba(${rnd() > 0.5 ? '230,230,230' : '90,90,90'},${0.08 + rnd() * 0.12})`; g.lineWidth = 1 + rnd() * 3;
      g.beginPath(); const y = rnd() * S; g.moveTo(0, y); g.lineTo(S, y + (rnd() - 0.5) * 14); g.stroke();
    }
    const t = new THREE.CanvasTexture(c); t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(2.5, 0.7); return t;
  })();
  // 2026-12-19 录屏审查 W-07：旧贴图 4×4 大块浅米色方砖 + 极亮底色，贴近镜头时整片人行道读成「横贯画面的巨型斑马线」。
  // 改为 8×8 细砖（错缝）+ 低对比砖色 + 深一点的砖缝，白天近景是一块正常的人行道铺装。
  const walkTex = (() => {
    const c = document.createElement('canvas'); c.width = c.height = 256; const g = c.getContext('2d');
    g.fillStyle = '#6f6c66'; g.fillRect(0, 0, 256, 256);
    const rnd = seeded(4711);
    const N = 8, S = 256 / N;
    for (let y = 0; y < N; y++) for (let x = 0; x < N + 1; x++) {
      const off = (y % 2) * S * 0.5; // 错缝
      const v = 112 + rnd() * 20;
      g.fillStyle = `rgb(${v + 4},${v},${v - 7})`;
      g.fillRect(x * S - off + 1, y * S + 1, S - 2, S - 2);
    }
    g.strokeStyle = 'rgba(44,42,38,.5)'; g.lineWidth = 1.4;
    for (let i = 0; i <= N; i++) { g.beginPath(); g.moveTo(0, i * S); g.lineTo(256, i * S); g.stroke(); }
    const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.wrapS = t.wrapT = THREE.RepeatWrapping; t.anisotropy = aniso; return t;
  })();

  const roadMat = new THREE.MeshStandardMaterial({ map: asphaltTex, roughnessMap: roadRoughTex, color: 0xd6dade, roughness: 0.58, metalness: 0.14, emissive: 0x16284a, emissiveIntensity: 0, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  const roadBaseColor = roadMat.color.clone();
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
  const sideRoadMat = new THREE.MeshStandardMaterial({ map: asphaltTex.clone(), roughnessMap: roadRoughTex, color: 0xb8bec4, roughness: 0.68, metalness: 0.08, emissive: 0x16284a, emissiveIntensity: 0 });
  sideRoadMat.map.repeat.set(2, 1); sideRoadMat.map.needsUpdate = true;
  const sideRoadBaseColor = sideRoadMat.color.clone();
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

  // 行道树（视觉迭代 R1 结构）：去棒棒糖球——树干 + 3 根分叉枝 + 5 团不规则冠幅
  // 性能：5 团合并成 1 个树冠几何（中心团细分 1、侧团细分 0，共 160 三角/棵），单 InstancedMesh + 实例色，仍 3 个 draw call
  const treeRnd = seeded(8088);
  const trunks = [], leaves = [];
  for (let s = 12, k = 0; s < city.total - 8; s += 21, k++) {
    const p = sampleRoute(city, s);
    for (const side of [-1, 1]) {
      if (treeRnd() < 0.18) continue;
      const lat = side * (12.4 + treeRnd() * 0.5);
      const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
      const sc = 0.68 + treeRnd() * 0.24; // R3 材质：整体收小 18%，避免近景树冠遮天、与楼体尺度失衡
      if (collidesWith(colliders, x, z)) continue;
      trunks.push({ x, z, sc });
      leaves.push({ x, z, sc, hue: treeRnd(), yaw: treeRnd() * 6.283 });
    }
  }
  const trunkMesh = new THREE.InstancedMesh(new THREE.CylinderGeometry(0.11, 0.19, 3.1, 6), new THREE.MeshStandardMaterial({ color: 0x3b2e24, roughness: 0.95 }), trunks.length);
  // 5→4 团：中心团细分 1（圆润主冠）+ 3 团侧冠细分 0（打破球形轮廓），共 140 三角/棵
  const BLOB_DEF = [
    { detail: 1, ox: 0, oy: 3.88, oz: 0, sx: 1.38, sy: 1.02, sz: 1.32, shade: 1.0 },
    { detail: 0, ox: 0.92, oy: 3.66, oz: 0.18, sx: 1.06, sy: 0.88, sz: 1.12, shade: 0.90 },
    { detail: 0, ox: -0.86, oy: 3.70, oz: 0.26, sx: 1.12, sy: 0.92, sz: 1.06, shade: 0.94 },
    { detail: 0, ox: 0.10, oy: 3.62, oz: -0.92, sx: 1.08, sy: 0.88, sz: 1.10, shade: 1.02 }
  ];
  // R4 细节（材质补漏）：程序化叶簇斑驳贴图（多数为亮叶面、少量暗缝），打破平涂单色 + 面片感
  const leafTex = (() => {
    const S = 256, c = document.createElement('canvas'); c.width = c.height = S; const g = c.getContext('2d');
    g.fillStyle = '#d5dbd2'; g.fillRect(0, 0, S, S);
    const r = seeded(99173);
    for (let i = 0; i < 260; i++) { // 暗叶缝
      const x = r() * S, y = r() * S, a = r() * 6.283, w = 3 + r() * 8, h = 1.4 + r() * 3.4;
      g.save(); g.translate(x, y); g.rotate(a); g.fillStyle = `rgba(70,92,68,${0.10 + r() * 0.20})`; g.beginPath(); g.ellipse(0, 0, w, h, 0, 0, 6.283); g.fill(); g.restore();
    }
    for (let i = 0; i < 420; i++) { // 受光叶面
      const x = r() * S, y = r() * S, a = r() * 6.283, w = 2.4 + r() * 6.5, h = 1.2 + r() * 2.8;
      g.save(); g.translate(x, y); g.rotate(a); g.fillStyle = `rgba(248,252,236,${0.12 + r() * 0.22})`; g.beginPath(); g.ellipse(0, 0, w, h, 0, 0, 6.283); g.fill(); g.restore();
    }
    for (let i = 0; i < 26; i++) { // 细枝暗线
      const x = r() * S, y = r() * S, a = r() * 6.283, len = 12 + r() * 24;
      g.strokeStyle = `rgba(60,70,58,${0.18 + r() * 0.18})`; g.lineWidth = 0.8 + r() * 1.2;
      g.beginPath(); g.moveTo(x, y); g.lineTo(x + Math.cos(a) * len, y + Math.sin(a) * len); g.stroke();
    }
    const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.wrapS = t.wrapT = THREE.RepeatWrapping; t.anisotropy = 4; return t;
  })();
  const leafGeo = (() => {
    const pos = [], col = [], uvs = [];
    for (const D of BLOB_DEF) {
      const g = new THREE.IcosahedronGeometry(1, D.detail);
      const pa = g.attributes.position, ua = g.attributes.uv;
      for (let i = 0; i < pa.count; i++) {
        let vx = pa.getX(i), vy = pa.getY(i), vz = pa.getZ(i);
        const k = 0.86 + 0.15 * Math.sin(vx * 5.3 + vy * 4.1 + vz * 6.7 + D.ox * 2.1) + 0.05 * Math.sin(vx * 11.1 + vz * 9.7);
        vx *= k * D.sx; vy *= k * D.sy; vz *= k * D.sz;
        pos.push(vx + D.ox, vy + D.oy, vz + D.oz);
        // 预烘焙团块明暗 + 冠底压暗（顶点色与实例色相乘）；R4 加大上亮下暗反差，冠底更沉
        const up = Math.max(0, Math.min(1, (vy + 1.0) * 0.5));
        const sh = D.shade * (0.50 + 0.50 * up);
        col.push(sh, sh, sh);
        uvs.push(ua ? ua.getX(i) * 1.5 : 0, ua ? ua.getY(i) * 1.5 : 0);
      }
      g.dispose();
    }
    let geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    geo.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
    geo.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
    // R4：Icosahedron 是非索引面片，直接 computeVertexNormals 仍是硬折面；焊接顶点后重算法线得到平滑团块受光
    geo = mergeVertices(geo, 1e-3);
    geo.computeVertexNormals();
    return geo;
  })();
  // R4 细节（材质补漏）：取消 flatShading（不再像折纸多面体），叠加叶簇斑驳贴图 + 降饱和橄榄绿实例色
  const leafMesh = new THREE.InstancedMesh(leafGeo, new THREE.MeshStandardMaterial({ color: 0xffffff, map: leafTex, emissive: 0x20382a, emissiveIntensity: 0.55, roughness: 0.9, metalness: 0.0, vertexColors: true }), leaves.length);
  const leafMatRef = leafMesh.material;
  const branchMesh = new THREE.InstancedMesh(new THREE.CylinderGeometry(0.05, 0.088, 1.75, 3, 1, true), new THREE.MeshStandardMaterial({ color: 0x3b2e24, roughness: 0.95, side: THREE.DoubleSide }), leaves.length * 3);
  const M = new THREE.Matrix4(), Q = new THREE.Quaternion(), QB = new THREE.Quaternion(), S = new THREE.Vector3(), P = new THREE.Vector3(), C = new THREE.Color();
  const UP = new THREE.Vector3(0, 1, 0), DIR = new THREE.Vector3();
  trunks.forEach((t, i) => { P.set(t.x, 1.55 * t.sc, t.z); S.set(t.sc, t.sc, t.sc); Q.identity(); M.compose(P, Q, S); trunkMesh.setMatrixAt(i, M); });
  leaves.forEach((t, i) => {
    P.set(t.x, 0, t.z); S.set(t.sc, t.sc, t.sc); Q.setFromAxisAngle(UP, t.yaw); M.compose(P, Q, S); leafMesh.setMatrixAt(i, M);
    // R4：橄榄绿/深绿自然绿化（黄绿→深绿），压暗降饱和；地图贴图的叶簇亮斑再补一点层次
    // R8（P2）：夜间霓虹环境下树冠不再是一团近黑绿块；基色略提亮，并随路灯/夜景强度补一点冷绿环境自发光
    C.setHSL(0.215 + t.hue * 0.065, 0.27 + t.hue * 0.11, 0.135 + t.hue * 0.055);
    leafMesh.setColorAt(i, C);
    for (let b = 0; b < 3; b++) {
      const ang = t.yaw + b * 2.094, tilt = 0.62 + 0.1 * Math.sin(t.hue * 9 + b);
      DIR.set(Math.sin(tilt) * Math.cos(ang), Math.cos(tilt), Math.sin(tilt) * Math.sin(ang)).normalize();
      const bx = t.x + DIR.x * 0.82 * t.sc, by = 2.62 * t.sc + DIR.y * 0.82 * t.sc, bz = t.z + DIR.z * 0.82 * t.sc;
      QB.setFromUnitVectors(UP, DIR); Q.copy(QB); P.set(bx, by, bz); S.set(t.sc, t.sc, t.sc);
      M.compose(P, Q, S); branchMesh.setMatrixAt(i * 3 + b, M);
    }
  });
  if (leafMesh.instanceColor) leafMesh.instanceColor.needsUpdate = true;
  trunkMesh.castShadow = true; leafMesh.castShadow = true; leafMesh.receiveShadow = true; branchMesh.castShadow = true;
  trunkMesh.name = 'trees-trunks'; leafMesh.name = 'trees-leaves'; branchMesh.name = 'trees-branches'; root.add(trunkMesh, leafMesh, branchMesh);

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
  const poleMesh = new THREE.InstancedMesh(new THREE.CylinderGeometry(0.065, 0.105, 7.7, 7), poleMat, poles.length);
  const armMesh = new THREE.InstancedMesh(new THREE.BoxGeometry(1.78, 0.08, 0.11), poleMat, poles.length);
  const lampMat = new THREE.MeshStandardMaterial({ color: 0xfff1d4, emissive: 0xffcf8a, emissiveIntensity: 0.55, roughness: 0.4 });
  const headMesh = new THREE.InstancedMesh(new THREE.BoxGeometry(0.5, 0.1, 0.24), lampMat, poles.length);
  const glowTex = makeRadialTex();
  const glowMat = new THREE.MeshBasicMaterial({ map: glowTex, transparent: true, opacity: 0.0, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false });
  const glowMesh = new THREE.InstancedMesh(new THREE.PlaneGeometry(7.2, 7.2), glowMat, glowPts.length);
  glowMesh.renderOrder = 2;
  const hq = new THREE.Quaternion();
  poles.forEach((l, i) => {
    Q.identity(); P.set(l.x, 3.85, l.z); S.set(1, 1, 1); M.compose(P, Q, S); poleMesh.setMatrixAt(i, M);
    // 灯臂朝路心：局部 +X 经 rotY(yaw) 后对齐 (dx,dz)（旧实现 yaw 用反，灯臂横在路侧、灯头悬空）
    const dx = -l.side * l.rx, dz = -l.side * l.rz;
    const yaw = Math.atan2(-dz, dx);
    hq.setFromAxisAngle(new THREE.Vector3(0, 1, 0), yaw);
    P.set(l.x + dx * 0.72, 7.50, l.z + dz * 0.72); S.set(1, 1, 1); M.compose(P, hq, S); armMesh.setMatrixAt(i, M);
    P.set(l.x + dx * 1.54, 7.43, l.z + dz * 1.54); M.compose(P, hq, S); headMesh.setMatrixAt(i, M);
  });
  glowPts.forEach((g, i) => { Q.setFromAxisAngle(new THREE.Vector3(1, 0, 0), -Math.PI / 2); P.set(g.x, 0.105, g.z); S.set(1, 1, 1); M.compose(P, Q, S); glowMesh.setMatrixAt(i, M); });
  root.add(poleMesh, armMesh, headMesh, glowMesh);

  // 视觉迭代 R1（结构）：路侧护栏 + 人行道果皮箱，打破「空荡走廊」并给道路一个真实尺度边界
  const railSkip = [[22, 54], [1428, 1472], [3378, 3422], [5828, 5872], [city.total - 56, city.total - 18]];
  const railAllowed = (s) => !railSkip.some(([a, b]) => s >= a && s <= b);
  const railPos = [], railIdx = [], railPosts = [];
  const RAIL_OFF = 8.94, RAIL_Y1 = 0.54, RAIL_Y2 = 0.94, RAIL_T = 0.032;
  for (const off of [-RAIL_OFF, RAIL_OFF]) {
    let run = [];
    const flushRun = () => {
      if (run.length >= 2) {
        for (const yc of [RAIL_Y1, RAIL_Y2]) {
          const base = railPos.length / 3;
          for (const q of run) {
            const x = q.x + q.rx * off, z = q.z + q.rz * off;
            railPos.push(x, yc - RAIL_T, z, x, yc + RAIL_T, z);
          }
          for (let i = 0; i < run.length - 1; i++) {
            const a = base + i * 2, b = a + 1, c = a + 2, d = a + 3;
            railIdx.push(a, b, c, b, d, c);
          }
        }
      }
      run = [];
    };
    for (let s = 24; s < city.total - 20; s += 4.8) {
      if (!railAllowed(s)) { flushRun(); continue; }
      const p = sampleRoute(city, s);
      run.push(p);
    }
    flushRun();
    for (let s = 28; s < city.total - 22; s += 6.4) {
      if (!railAllowed(s)) continue;
      const p = sampleRoute(city, s);
      railPosts.push({ x: p.x + p.rx * off, z: p.z + p.rz * off });
    }
  }
  const railGeo = new THREE.BufferGeometry();
  railGeo.setAttribute('position', new THREE.Float32BufferAttribute(railPos, 3));
  railGeo.setIndex(railIdx); railGeo.computeVertexNormals();
  const railMat = new THREE.MeshStandardMaterial({ color: 0x8d949c, roughness: 0.44, metalness: 0.58, side: THREE.DoubleSide });
  const railMesh = new THREE.Mesh(railGeo, railMat); railMesh.name = 'roadside-guardrail'; railMesh.receiveShadow = true; root.add(railMesh);
  const postGeo = new THREE.CylinderGeometry(0.055, 0.075, 1.0, 3, 1, true);
  const railPostMesh = new THREE.InstancedMesh(postGeo, railMat, railPosts.length);
  railPosts.forEach((pp, i) => { P.set(pp.x, 0.64, pp.z); Q.identity(); S.set(1, 1, 1); M.compose(P, Q, S); railPostMesh.setMatrixAt(i, M); });
  railPostMesh.name = 'roadside-guardrail-posts'; root.add(railPostMesh);
  // 果皮箱：沿人行道外侧每 96m 一个，左右交替（避开建筑轮廓）
  const binRnd = seeded(5512);
  const bins = [];
  for (let s = 70, i = 0; s < city.total - 60; s += 96, i++) {
    const p = sampleRoute(city, s);
    const side = i % 2 ? 1 : -1;
    const lat = side * (12.85 + binRnd() * 0.5);
    const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
    if (collidesWith(colliders, x, z)) continue;
    bins.push({ x, z });
  }
  const binMat = new THREE.MeshStandardMaterial({ color: 0x3d4a46, roughness: 0.72, metalness: 0.18 });
  const binMesh = new THREE.InstancedMesh(new THREE.CylinderGeometry(0.26, 0.29, 0.86, 10), binMat, bins.length);
  bins.forEach((b, i) => { P.set(b.x, 0.59, b.z); Q.identity(); S.set(1, 1, 1); M.compose(P, Q, S); binMesh.setMatrixAt(i, M); });
  binMesh.castShadow = true; binMesh.name = 'sidewalk-bins'; root.add(binMesh);

  // 沿街店招 + 雨棚
  const signWords = [
    ['福记糖水', '港式甜品', '#2b160c', '#ffe3ad', '#ffb02e'], ['潮汕牛肉丸', '手打鲜丸', '#1b1518', '#fff1e8', '#ff4b3c'],
    ['隆江猪脚饭', '现卤现卖', '#2a120d', '#ffd9a3', '#ff6b2e'], ['便利驿站', '24H', '#082029', '#e7fbff', '#22e0ff'],
    ['电鸡快修', '换胎·补胎·电池', '#0d2018', '#d8ffe6', '#32ff9a'], ['快递代收', '驿站', '#1d1630', '#efe3ff', '#b06bff'],
    ['石磨肠粉', '早餐·宵夜', '#161a1e', '#fff2cc', '#ffc340'], ['手打柠檬茶', '少冰少糖', '#1b2613', '#ecffd8', '#9dff4f'],
    ['巷口云吞面', '竹升面', '#23170f', '#ffe7c2', '#ff9f43'], ['烧烤大排档', '生蚝·烤串', '#1f1212', '#ffd6c2', '#ff5a3c'],
    ['鲜果捞', '当季水果', '#0f221a', '#e2ffee', '#2dffae'], ['手机维修', '贴膜·换屏', '#101a2b', '#dbe9ff', '#3fa9ff'],
    ['剪艺理发', '洗剪吹', '#261226', '#ffe0f4', '#ff4fc8'], ['街坊药房', '医保定点', '#102019', '#d9ffe8', '#3dffb8'],
    ['巷口早餐', '豆浆·油条·包子', '#231c10', '#fff0c8', '#ffb02e'], ['阿嬷奶茶', '手作·现煮', '#21160f', '#ffe8cf', '#ff8f5a'],
    ['鹏城通讯', '5G 营业厅', '#0c1c2e', '#d8eeff', '#22a8ff'], ['电动车行', '以旧换新', '#1c1a1c', '#f5f5f5', '#ffcc33']
  ];
  const signs = [], signMats = [], winMats = [], signSpots = [];
  const sb = { pos: [], nor: [], col: [] };
  for (let i = 0; i < signWords.length; i++) {
    const s = 260 + i * (city.total - 520) / signWords.length;
    const p = sampleRoute(city, s);
    const side = i % 2 ? 1 : -1;
    const lat = side * 12.15;
    const x = p.x + p.rx * lat, z = p.z + p.rz * lat;
    if (collidesWith(colliders, x + p.rx * side * 1.2, z + p.rz * side * 1.2)) continue;
    const [name, sub, bg, fg, ac] = signWords[i];
    const tex = makeSignTex(name, sub, bg, fg, ac);
    const mat = new THREE.MeshBasicMaterial({ map: tex, toneMapped: false, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2 }); signMats.push(mat);
    const plane = new THREE.Mesh(new THREE.PlaneGeometry(5.8, 1.45), mat);
    // 面向路心（-side 方向）
    const nx = -side * p.rx, nz = -side * p.rz;
    plane.position.set(x, 3.35, z);
    plane.rotation.y = Math.atan2(nx, nz);
    root.add(plane); signs.push(plane); signSpots.push({ s, side, ac });
    // R3 材质：竖向霓虹侧招（从建筑立面伸向人行道上方，沿街两侧可读的发光实体）
    const bladeMat = new THREE.MeshBasicMaterial({ map: makeBladeTex(name, sub, ac), toneMapped: false, side: THREE.DoubleSide });
    signMats.push(bladeMat);
    const blade = new THREE.Mesh(new THREE.PlaneGeometry(0.82, 3.3), bladeMat);
    blade.position.set(x + nx * 1.15, 4.42, z + nz * 1.15); // R10：再降 0.23m，拍照环绕 05 外框顶部也离开画缘
    blade.rotation.y = Math.atan2(p.tx, p.tz);
    blade.name = 'sign-blade-' + i; root.add(blade);
    // 灯箱背板 + 两根落地立柱 + 橱窗框（全部合并进同一个 sign-frames mesh，只加 1 个 draw call）
    // R8（P2）：灯箱背板/立柱与发光面拉开 ≥0.1m，消除单侧店招在 20m 斜视时的 z-fighting 点阵（05 左侧“报刊亭”花屏根因）
    pushOrientedBox(sb.pos, sb.nor, sb.col, x - nx * 0.17, 3.35, z - nz * 0.17, 5.96, 1.62, 0.12, plane.rotation.y, 0.045, 0.05, 0.06);
    for (const d of [-2.55, 2.55]) {
      addBox(sb.pos, sb.nor, sb.col, x - nx * 0.17 + p.tx * d, 0.16, z - nz * 0.17 + p.tz * d, 0.11, 2.52, 0.11, 0.085, 0.095, 0.11);
    }
    pushOrientedBox(sb.pos, sb.nor, sb.col, x - nx * 0.09, 1.45, z - nz * 0.09, 5.78, 1.9, 0.1, plane.rotation.y, 0.04, 0.044, 0.052);
    // 雨棚
    const aw = new THREE.Mesh(new THREE.BoxGeometry(5.8, 0.14, 1.5), new THREE.MeshStandardMaterial({ color: new THREE.Color(ac).multiplyScalar(0.55), roughness: 0.8 }));
    aw.position.set(x + nx * 0.5, 2.55, z + nz * 0.5); aw.rotation.y = plane.rotation.y; aw.castShadow = true;
    root.add(aw);
    // 暖/冷色橱窗灯箱（R2：带内容贴图 + 亮度由 applyLook 控制）
    const winMat = new THREE.MeshBasicMaterial({ map: makeShopWinTex(ac), toneMapped: false, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2 }); winMats.push(winMat);
    const win = new THREE.Mesh(new THREE.PlaneGeometry(5.4, 1.7), winMat);
    win.position.set(x + nx * 0.045, 1.45, z + nz * 0.045); win.rotation.y = plane.rotation.y; root.add(win);
  }
  if (sb.pos.length) {
    const sg = new THREE.BufferGeometry();
    sg.setAttribute('position', new THREE.Float32BufferAttribute(sb.pos, 3));
    sg.setAttribute('normal', new THREE.Float32BufferAttribute(sb.nor, 3));
    sg.setAttribute('color', new THREE.Float32BufferAttribute(sb.col, 3));
    const sm = new THREE.Mesh(sg, new THREE.MeshStandardMaterial({ vertexColors: true, roughness: 0.56, metalness: 0.34 }));
    sm.castShadow = true; sm.name = 'sign-frames'; root.add(sm);
  }

  // 视觉迭代 R5（动效/雨夜氛围）：湿地面霓虹倒影——从路缘/店招根部向路心拉出的横向（垂直立面）倒影束
  // 单 InstancedMesh（1 draw call）。旧实现沿街纵向铺条，远看是无源色块；现改为垂直于路缘、亮头贴路缘向外衰减 + 水波断纹。
  const streakTex = (() => {
    const W = 128, H = 512;
    const interp = (t, st) => {
      if (t <= st[0][0]) return st[0][1];
      for (let i = 1; i < st.length; i++) if (t <= st[i][0]) { const a = st[i - 1], b = st[i]; return a[1] + (b[1] - a[1]) * (t - a[0]) / (b[0] - a[0]); }
      return st[st.length - 1][1];
    };
    // R9（P2 微调）：横向包络加宽并给中轴亮核做二次衰减，避免宽条像“细线灯带”；竖向仍亮头在店招脚下、尾部渐隐
    const vEnv = (v) => interp(v, [[0, 0], [.03, .34], [.08, 1.0], [.17, .78], [.32, .46], [.5, .22], [.7, .085], [.87, .025], [1, 0]]);
    const hEnv = (u) => interp(u, [[0, 0], [.10, 0], [.22, .22], [.34, .74], [.5, 1], [.66, .74], [.78, .22], [.9, 0], [1, 0]]);
    const rv = seeded(412), cores = [];
    for (let i = 0; i < 5; i++) cores.push({ x: 64 + (rv() - 0.5) * W * 0.24, y0: 4 + rv() * 42, len: 280 + rv() * 168, wd: 2.2 + rv() * 2.2, amp: 0.26 + rv() * 0.12, mid: 0.05 });
    const rr = seeded(771), breaks = [];
    for (let i = 0; i < 34; i++) breaks.push({ y: Math.floor(rr() * H), dep: rr(), bw: W * (0.26 + rr() * 0.34), bx: rr(), th: 0.8 + rr() * 2.0 });
    const c = document.createElement('canvas'); c.width = W; c.height = H;
    const g = c.getContext('2d'); const im = g.createImageData(W, H); const d = im.data;
    for (let y = 0; y < H; y++) {
      const v = y / H; const ve = vEnv(v) * (v > 0.72 ? Math.max(0, 1 - (v - 0.72) / 0.28) : 1);
      for (let x = 0; x < W; x++) {
        const u = x / W; let a = ve * hEnv(u) * 0.46 * (0.86 + 0.14 * Math.sin(x * 1.31 + 0.7)) * (0.72 + 0.32 * Math.exp(-Math.pow((u - 0.5) / 0.11, 2)));
        for (const co of cores) {
          if (y < co.y0 || y > co.y0 + co.len) continue;
          const dx = x - co.x; const wy = Math.exp(-Math.pow(dx / co.wd, 2) * 0.9);
          if (wy < 0.01) continue;
          const tt = (y - co.y0) / co.len; const env = Math.sin(Math.PI * Math.min(1, tt)) * (co.mid + (co.amp - co.mid) * Math.exp(-tt * 4));
          a += wy * env * hEnv(u);
        }
        for (const bk of breaks) {
          if (y < bk.y || y > bk.y + bk.th) continue;
          const ux = bk.bx + bk.bw / W; if (u < bk.bx || u > ux) continue;
          const edge = Math.sin(Math.PI * (u - bk.bx) / (ux - bk.bx)); const by = Math.sin(Math.PI * (y - bk.y) / bk.th);
          a *= 1 - Math.min(0.6, (0.05 + v * 0.24 + bk.dep * 0.14) * 2.0 * edge * by);
        }
        const o = (y * W + x) * 4; d[o] = 255; d[o + 1] = 255; d[o + 2] = 255; d[o + 3] = Math.max(0, Math.min(255, Math.round(a * 255)));
      }
    }
    g.putImageData(im, 0, 0);
    const t = new THREE.CanvasTexture(c); t.anisotropy = aniso; return t;
  })();
  const streakMat = new THREE.MeshBasicMaterial({ map: streakTex, transparent: true, opacity: 0, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false, side: THREE.DoubleSide });
  const streaks = [];
  const grayMix = new THREE.Color(0x8f9199);
  // 与底商店名同源的霓虹色板（同一批色相），保证倒影色能在上方店招找到来源
  const shopPal = ['#e0a050', '#d86a6a', '#e07a58', '#4fc8dc', '#5fd898', '#b07ad8', '#e0c060', '#6fc0e8'];
  // R7/R9：湿路倒影沿「行车方向」拉长（真实镜面倒影在视线里朝店招正下方竖直延伸），而非横跨车道；
  // R9 增加可选 tilt，让并排倒影略向路心/路缘分叉，不再像等距平行的彩色灯带
  function addStreak(s0, side, latAbs, len, w, color, mul, gray = 0.12, tilt = 0) {
    const p = sampleRoute(city, s0);
    const lat = side * latAbs;
    const col = new THREE.Color(color); col.lerp(grayMix, gray); col.multiplyScalar(mul);
    // 亮端朝 +s（店招脚下），向镜头来向（-s）拖出渐隐长尾
    streaks.push({ x: p.x + p.rx * lat, z: p.z + p.rz * lat, yaw: Math.atan2(p.tx, p.tz) + tilt, w, l: len, col });
  }
  // ① 大店招落点：沿路方向拉长的窄条倒影束
  for (const sp of signSpots) {
    const len = 8.2, side = sp.side;
    addStreak(sp.s - len * 0.42, side, 6.7, len, 2.1, sp.ac, 0.68, 0.12);
  }
  // ②b 重点街段：按 16 开间底商（连续周长 UV）实测店招位置/颜色对齐
  // 03 雨夜：电鸡快修(绿) s≈303.5 / 电动车行(琥珀) s≈308 / 巷口早餐(橙) s≈312.5
  // 05·07：云吞面(琥珀) s≈648.3 / 柠檬茶(绿) s≈652.5 / 快递驿站(紫) s≈658
  // R9：宽度 1.5→2.0+，长度/亮度/横向落点与 tilt 各自错开，避免三条等宽等长平行像彩虹灯带
  for (const fs of [
    { s: 303.5, len: 11.5, w: 2.30, lat: 7.0, col: '#46ffa0', mul: 0.80, tilt: -0.045 },
    { s: 308.0, len: 9.8, w: 2.20, lat: 6.3, col: '#ffcd46', mul: 0.80, tilt: 0.050 },
    { s: 312.5, len: 12.0, w: 2.10, lat: 5.9, col: '#ffb437', mul: 0.72, tilt: 0.020 },
    { s: 648.3, len: 12.0, w: 2.35, lat: 6.1, col: '#ffa050', mul: 0.90, tilt: 0.055 },
    { s: 652.5, len: 6.4, w: 1.95, lat: 7.2, col: '#96f55f', mul: 0.60, tilt: -0.060 },
    { s: 658.0, len: 9.8, w: 2.25, lat: 5.5, col: '#b973ff', mul: 0.74, tilt: 0.030 }
  ]) addStreak(fs.s - fs.len * 0.5 + 0.4, 1, fs.lat, fs.len, fs.w, fs.col, fs.mul, 0.05, fs.tilt);
  // ② 沿街底商倒影：只贴 +side 路缘一侧，细长弱条，顺路向短拖尾
  const sr = seeded(22917);
  for (let s = 22; s < city.total - 22; s += 9.2) {
    const p = sampleRoute(city, s);
    const p2 = sampleRoute(city, Math.min(city.total - 2, s + 8));
    if (Math.abs(p2.heading - p.heading) > 0.3) continue;
    const len = 4.0 + sr() * 1.8, w = 1.1 + sr() * 0.45;
    addStreak(s - len * 0.22, 1, 6.6, len, w, shopPal[Math.floor(sr() * shopPal.length)], 0.4, 0.16);
  }
  const streakGeo = new THREE.PlaneGeometry(1, 1); streakGeo.rotateX(-Math.PI / 2);
  const streakMesh = new THREE.InstancedMesh(streakGeo, streakMat, streaks.length);
  const _sq = new THREE.Quaternion(), _sp = new THREE.Vector3(), _ss = new THREE.Vector3(), _sm = new THREE.Matrix4(), _yAxis = new THREE.Vector3(0, 1, 0);
  streaks.forEach((k, i) => {
    _sq.setFromAxisAngle(_yAxis, k.yaw); _sp.set(k.x, 0.103, k.z); _ss.set(k.w, 1, k.l); _sm.compose(_sp, _sq, _ss);
    streakMesh.setMatrixAt(i, _sm); streakMesh.setColorAt(i, k.col);
  });
  streakMesh.name = 'wet-neon-streaks'; streakMesh.frustumCulled = false; streakMesh.visible = false; streakMesh.renderOrder = 2; root.add(streakMesh);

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
  const look = { emissive: 0.06, glow: 0.0, hint: 0.62, lamp: 0.55, wet: 0, sign: 1, win: 0.8, reflect: 0 };
  function applyLook(o) {
    Object.assign(look, o);
    // R2 光影：自发光统一压到中高亮度以下，色相保留、避免 ACES 前就削顶成白板
    const emMul = { ground: 0.42, village: 0.8, office: 0.68, residential: 0.6, roof: 0.5 };
    for (const k of Object.keys(B.mats)) B.mats[k].emissiveIntensity = look.emissive * (emMul[k] || 0.75);
    glowMat.opacity = look.glow;
    lampMat.emissiveIntensity = look.lamp;
    leafMatRef.emissiveIntensity = 0.24 + Math.min(2.2, look.lamp || 0) * 0.2;
    hintMat.opacity = look.hint;
    for (const m of signMats) m.color.setScalar(look.sign);
    for (const m of winMats) m.color.setScalar(look.win);
    streakMat.opacity = look.reflect || 0;
    streakMesh.visible = (look.reflect || 0) > 0.01;
    roadMat.color.copy(roadBaseColor).multiplyScalar(look.roadBright ?? 1);
    sideRoadMat.color.copy(sideRoadBaseColor).multiplyScalar(look.roadBright ?? 1);
    // 夜间城市天光在湿沥青上的漫反射底色（避免纯黑死区，给倒影留出承载面）
    roadMat.emissiveIntensity = look.roadGlow || 0;
    sideRoadMat.emissiveIntensity = (look.roadGlow || 0) * 0.7;
    // R4 细节：干燥时把粗糙度整体拉高，避免粗糙度贴图里的“水洼暗区”在白天反射出无源蓝斑；湿时保持原来的低粗糙
    const wet = look.wet || 0;
    // 2026-12-19 录屏审查 W-01：场景没有环境贴图，office 幕墙原先恒为 metalness 0.28 / roughness 0.46，
    // 金属度只吃漫反射不补反射，白天背阴立面整片发黑。干燥时按普通玻璃/涂层处理（低金属度、较高粗糙度），湿夜再保留镜面感。
    if (B.mats.office) { B.mats.office.metalness = 0.04 + wet * 0.4; B.mats.office.roughness = 0.74 - wet * 0.36; }
    const fb = look.facade ?? 1;
    for (const k of ['office', 'residential', 'village', 'ground']) if (B.mats[k]) B.mats[k].color.setScalar(fb);
    roadMat.roughness = 0.56 + Math.max(0, 0.06 - wet) * 6.5 - wet * 0.44;
    roadMat.metalness = 0.16 + wet * 0.36;
    walkMat.roughness = 0.86 - wet * 0.5;
    sideRoadMat.roughness = 0.66 + Math.max(0, 0.06 - wet) * 4.0 - wet * 0.5;
    sideRoadMat.metalness = 0.08 + wet * 0.32;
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