import * as THREE from 'three';

// ---------------------------------------------------------------------------
// 基础工具
// ---------------------------------------------------------------------------
export function makeRng(seed) {
  let s = (seed >>> 0) || 1;
  return () => { s = (Math.imul(s, 1664525) + 1013904223) >>> 0; return s / 4294967296; };
}

export function canvas2d(w, h) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  const g = c.getContext('2d');
  return [c, g];
}

export function canvasTex(c, { srgb = true, wrap = false, aniso = 1 } = {}) {
  const t = new THREE.CanvasTexture(c);
  if (srgb) t.colorSpace = THREE.SRGBColorSpace;
  if (wrap) { t.wrapS = t.wrapT = THREE.RepeatWrapping; }
  t.anisotropy = aniso;
  t.needsUpdate = true;
  return t;
}

const FONT = '"Microsoft YaHei", "PingFang SC", "Noto Sans SC", "SimHei", sans-serif';

// ---------------------------------------------------------------------------
// CC0 PBR（Poly Haven）加载
// ---------------------------------------------------------------------------
const TEX_FILES = {
  asphalt: 'asphalt_02',
  tiles: 'concrete_tiles_02',
  concrete: 'brushed_concrete',
  brick: 'brick_wall_006',
  metal: 'metal_plate'
};

export async function loadPBR(renderer) {
  const loader = new THREE.TextureLoader();
  const aniso = Math.min(8, renderer.capabilities.getMaxAnisotropy());
  const base = new URL('../assets/tex/', import.meta.url);
  const out = {};
  const jobs = [];
  for (const [key, asset] of Object.entries(TEX_FILES)) {
    out[key] = {};
    const maps = [
      ['map', 'Diffuse', true],
      ['normal', 'nor_gl', false],
      ['rough', 'Rough', false],
      ['ao', 'AO', false]
    ];
    for (const [slot, suffix, srgb] of maps) {
      if (key === 'metal' && (slot === 'ao' || slot === 'rough')) {
        // metal_plate 有 Rough，没 AO；下面跳过 AO
      }
      if (key === 'metal' && slot === 'ao') continue;
      const file = `${asset}_${suffix}.jpg`;
      const url = new URL(file, base).href;
      jobs.push(loader.loadAsync(url).then(t => {
        t.wrapS = t.wrapT = THREE.RepeatWrapping;
        t.colorSpace = srgb ? THREE.SRGBColorSpace : THREE.NoColorSpace;
        t.anisotropy = aniso;
        out[key][slot] = t;
      }).catch(err => {
        console.warn('[showcase] texture failed', file, err);
      }));
    }
  }
  await Promise.all(jobs);
  return out;
}

export function cloneRepeat(tex, rx, ry) {
  if (!tex) return null;
  const t = tex.clone();
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(rx, ry);
  t.needsUpdate = true;
  return t;
}

// ---------------------------------------------------------------------------
// 窗格图集：4×4 = 16 种窗内状态（暖帘 / 冷白 / 电视蓝 / 暗玻璃 / 百叶）
// ---------------------------------------------------------------------------
export function makeWindowAtlas(aniso = 1) {
  const S = 1024, CELL = 256;
  const [c, g] = canvas2d(S, S);
  const rnd = makeRng(20261217);
  g.fillStyle = '#05070a'; g.fillRect(0, 0, S, S);

  const variants = [];
  // 0-7 暗窗（略多暗窗更接近真实住宅楼夜间亮灯率）
  for (let i = 0; i < 8; i++) variants.push({ lit: false, kind: i % 4, extra: i });
  // 8-15 亮窗
  for (let i = 0; i < 8; i++) variants.push({ lit: true, kind: i });

  variants.forEach((v, idx) => {
    const col = idx % 4, row = Math.floor(idx / 4);
    const x0 = col * CELL, y0 = row * CELL;
    g.save();
    g.beginPath(); g.rect(x0, y0, CELL, CELL); g.clip();
    if (!v.lit) {
      const grad = g.createLinearGradient(x0, y0, x0 + CELL, y0 + CELL);
      if (v.kind === 0) { grad.addColorStop(0, '#0a1726'); grad.addColorStop(1, '#03070d'); }
      else if (v.kind === 1) { grad.addColorStop(0, '#162233'); grad.addColorStop(0.55, '#070c15'); grad.addColorStop(1, '#0a1018'); }
      else if (v.kind === 2) { grad.addColorStop(0, '#1b1d22'); grad.addColorStop(1, '#080a0e'); }
      else { grad.addColorStop(0, '#0b1a20'); grad.addColorStop(1, '#04080b'); }
      g.fillStyle = grad; g.fillRect(x0, y0, CELL, CELL);
      // 极暗的室内轮廓（比纯黑更有层次）
      g.fillStyle = 'rgba(90,120,160,.07)';
      if (v.extra % 2 === 0) g.fillRect(x0 + 24, y0 + 176, 110 + v.extra * 6, 70);
      else g.fillRect(x0 + 150, y0 + 90, 60, 150);
      // 窗帘竖褶 / 百叶
      if (v.kind === 2) {
        g.fillStyle = 'rgba(120,125,130,.16)';
        for (let y = y0 + 6; y < y0 + CELL; y += 12) g.fillRect(x0 + 6, y, CELL - 12, 4);
      } else {
        g.strokeStyle = 'rgba(150,175,205,.10)'; g.lineWidth = 3;
        for (let k = 0; k < 7; k++) {
          const x = x0 + 20 + k * 34 + rnd() * 8;
          g.beginPath(); g.moveTo(x, y0); g.lineTo(x + 8 + rnd() * 14, y0 + CELL); g.stroke();
        }
      }
      // 玻璃斜向反光
      g.fillStyle = 'rgba(170,210,255,.07)';
      g.beginPath(); g.moveTo(x0 + 20, y0 + CELL); g.lineTo(x0 + 120, y0); g.lineTo(x0 + 168, y0); g.lineTo(x0 + 68, y0 + CELL); g.fill();
    } else {
      const palette = [
        ['#ffe0b2', '#a15a2a', '#24130c'],
        ['#ffe9c4', '#9a6a3c', '#22160e'],
        ['#ffeed0', '#8e6a44', '#1d150f'],
        ['#d8efff', '#4f6d86', '#0e1720'],
        ['#cfe3f5', '#4e6176', '#0d141d'],
        ['#e6d7ff', '#5b4c7a', '#120f1c'],
        ['#ffd7a0', '#8a4a24', '#1d0f08'],
        ['#d2f5e0', '#3d6e56', '#0b1812']
      ];
      const [c1, c2, c3] = palette[v.kind % palette.length];
      const grad = g.createRadialGradient(x0 + CELL * (0.3 + rnd() * 0.4), y0 + CELL * 0.32, 10, x0 + CELL / 2, y0 + CELL / 2, CELL * 0.82);
      grad.addColorStop(0, c1); grad.addColorStop(0.55, c2); grad.addColorStop(1, c3);
      g.fillStyle = grad; g.fillRect(x0, y0, CELL, CELL);
      // 室内暗部家具 / 剪影
      g.fillStyle = 'rgba(12,10,12,.55)';
      if (v.kind % 3 === 0) {
        g.fillRect(x0 + 30, y0 + 170, 90, 86); g.fillRect(x0 + 150, y0 + 186, 74, 70);
      } else if (v.kind % 3 === 1) {
        g.fillRect(x0 + 20, y0 + 186, 216, 26);
        g.beginPath(); g.arc(x0 + 170, y0 + 120, 28, 0, Math.PI * 2); g.fill();
        g.fillRect(x0 + 158, y0 + 140, 24, 46);
      } else {
        g.fillRect(x0 + 186, y0 + 132, 44, 124);
        g.fillRect(x0 + 34, y0 + 198, 92, 58);
      }
      // 吊灯 / 台灯亮点
      const lampX = x0 + 70 + rnd() * 120, lampY = y0 + 48 + rnd() * 50;
      const lg = g.createRadialGradient(lampX, lampY, 2, lampX, lampY, 58);
      lg.addColorStop(0, 'rgba(255,255,240,.95)'); lg.addColorStop(0.3, 'rgba(255,230,170,.55)'); lg.addColorStop(1, 'rgba(255,200,120,0)');
      g.fillStyle = lg; g.fillRect(x0, y0, CELL, CELL);
      // 百叶 / 半掩窗帘
      if (v.kind % 4 === 1) {
        g.fillStyle = 'rgba(20,14,10,.55)';
        for (let y = y0; y < y0 + 86; y += 10) g.fillRect(x0, y, CELL, 5);
      } else if (v.kind % 4 === 2) {
        g.fillStyle = 'rgba(35,18,10,.42)';
        g.fillRect(x0, y0, 60 + rnd() * 20, CELL);
        g.fillRect(x0 + CELL - 52, y0, 52, CELL);
        g.strokeStyle = 'rgba(20,10,6,.35)'; g.lineWidth = 3;
        for (let k = 0; k < 5; k++) {
          g.beginPath(); g.moveTo(x0 + 8 + k * 10, y0); g.lineTo(x0 + 4 + k * 10, y0 + CELL); g.stroke();
        }
      }
      // 窗框内沿阴影
      g.strokeStyle = 'rgba(0,0,0,.6)'; g.lineWidth = 16; g.strokeRect(x0 + 8, y0 + 8, CELL - 16, CELL - 16);
    }
    // 玻璃污渍与雨痕
    g.strokeStyle = 'rgba(190,220,255,.10)'; g.lineWidth = 2;
    for (let k = 0; k < 5; k++) {
      const x = x0 + rnd() * CELL;
      g.beginPath(); g.moveTo(x, y0 + rnd() * 80); g.lineTo(x + (rnd() - 0.5) * 10, y0 + 120 + rnd() * 130); g.stroke();
    }
    g.restore();
  });
  return canvasTex(c, { aniso });
}

// ---------------------------------------------------------------------------
// 沿街店铺室内（1024×512，自发光）
// ---------------------------------------------------------------------------
const SHOP_KINDS = ['convenience', 'noodle', 'tea', 'bbq', 'repair', 'dessert', 'shutter'];

function drawProducts(g, x, y, w, h, rnd, tint) {
  const cols = ['#ff6b6b', '#ffd166', '#6ee7b7', '#7dd3fc', '#f0abfc', '#fca5a5', '#fde68a', '#a7f3d0', '#93c5fd', '#fb923c'];
  const rows = 4;
  for (let r = 0; r < rows; r++) {
    const ry = y + 10 + r * (h / rows);
    g.fillStyle = 'rgba(10,10,12,.65)'; g.fillRect(x, ry + h / rows - 10, w, 5);
    for (let cx = x + 6; cx < x + w - 6; cx += 11 + rnd() * 6) {
      if (rnd() < 0.16) continue;
      const pw = 7 + rnd() * 5, ph = 9 + rnd() * 14;
      g.fillStyle = cols[(rnd() * cols.length) | 0];
      g.globalAlpha = 0.65 + rnd() * 0.3;
      g.fillRect(cx, ry + h / rows - 12 - ph, pw, ph);
    }
  }
  g.globalAlpha = 1;
  if (tint) { g.fillStyle = tint; g.fillRect(x, y, w, h); }
}

export function makeShopTexture(kind, aniso = 1) {
  const W = 1024, H = 512;
  const [c, g] = canvas2d(W, H);
  const rnd = makeRng(kind.split('').reduce((a, ch) => a * 31 + ch.charCodeAt(0), 7) >>> 0);

  if (kind === 'shutter') {
    // 关闭的卷帘门 + 小广告
    const grad = g.createLinearGradient(0, 0, 0, H);
    grad.addColorStop(0, '#22262b'); grad.addColorStop(1, '#101316');
    g.fillStyle = grad; g.fillRect(0, 0, W, H);
    for (let y = 0; y < H; y += 16) {
      g.fillStyle = 'rgba(0,0,0,.42)'; g.fillRect(0, y + 12, W, 4);
      g.fillStyle = 'rgba(255,255,255,.07)'; g.fillRect(0, y + 2, W, 4);
    }
    // 褪色海报 / 小广告
    for (let i = 0; i < 9; i++) {
      const x = 60 + rnd() * 820, y = 80 + rnd() * 300;
      g.save(); g.translate(x, y); g.rotate((rnd() - 0.5) * 0.06);
      g.fillStyle = ['#d8c9a3', '#c96a5a', '#7ea7c9', '#d7d1c2'][i % 4];
      g.globalAlpha = 0.55 + rnd() * 0.25;
      g.fillRect(0, 0, 70 + rnd() * 80, 40 + rnd() * 70);
      g.fillStyle = 'rgba(30,24,18,.55)';
      for (let l = 0; l < 4; l++) g.fillRect(8, 10 + l * 12, 40 + rnd() * 40, 4);
      g.restore();
    }
    g.globalAlpha = 1;
    // 潮渍
    const stain = g.createLinearGradient(0, H - 160, 0, H);
    stain.addColorStop(0, 'rgba(0,0,0,0)'); stain.addColorStop(1, 'rgba(10,14,10,.75)');
    g.fillStyle = stain; g.fillRect(0, 0, W, H);
    return canvasTex(c, { aniso });
  }

  if (kind === 'convenience') {
    const grad = g.createLinearGradient(0, 0, 0, H);
    grad.addColorStop(0, '#f4fbff'); grad.addColorStop(0.55, '#d6ecf7'); grad.addColorStop(1, '#7d9cb4');
    g.fillStyle = grad; g.fillRect(0, 0, W, H);
    // 天花灯管
    for (let i = 0; i < 5; i++) {
      g.fillStyle = 'rgba(255,255,255,.95)';
      g.fillRect(40 + i * 195, 16, 150, 12);
      g.fillStyle = 'rgba(180,235,255,.25)';
      g.fillRect(30 + i * 195, 28, 170, 36);
    }
    // 后墙货架
    g.fillStyle = 'rgba(45,66,82,.35)'; g.fillRect(0, 150, 700, 300);
    drawProducts(g, 20, 150, 220, 290, rnd);
    drawProducts(g, 250, 150, 220, 290, rnd);
    drawProducts(g, 480, 150, 200, 290, rnd);
    // 右侧冷柜
    const fg = g.createLinearGradient(730, 80, 730, 470);
    fg.addColorStop(0, '#9be7ff'); fg.addColorStop(1, '#2b6d91');
    g.fillStyle = fg; g.fillRect(720, 80, 270, 390);
    g.strokeStyle = '#e8f8ff'; g.lineWidth = 8; g.strokeRect(724, 84, 262, 382);
    g.beginPath(); g.moveTo(860, 84); g.lineTo(860, 466); g.stroke();
    for (let s = 0; s < 4; s++) {
      const sy = 110 + s * 86;
      g.fillStyle = 'rgba(8,30,44,.65)'; g.fillRect(734, sy + 70, 244, 8);
      for (let x = 744; x < 970; x += 18) {
        g.fillStyle = ['#ffdf7e', '#ff8d7a', '#8fe3ff', '#c8f7a8', '#ffffff'][(rnd() * 5) | 0];
        g.globalAlpha = 0.85; g.fillRect(x, sy + 20 + rnd() * 20, 12, 46); g.globalAlpha = 1;
      }
    }
    // 收银台 / 人形剪影
    g.fillStyle = 'rgba(22,30,38,.75)'; g.fillRect(200, 380, 380, 120);
    g.beginPath(); g.arc(560, 336, 30, 0, Math.PI * 2); g.fill();
    g.fillRect(530, 365, 60, 100);
    // 地面反光
    const fl = g.createLinearGradient(0, 470, 0, H);
    fl.addColorStop(0, 'rgba(180,225,255,.12)'); fl.addColorStop(1, 'rgba(20,40,55,.45)');
    g.fillStyle = fl; g.fillRect(0, 460, W, H - 460);
    // 玻璃贴纸
    g.fillStyle = 'rgba(255,255,255,.72)';
    g.font = `700 36px ${FONT}`; g.fillText('24H', 792, 70);
  } else if (kind === 'noodle') {
    const grad = g.createLinearGradient(0, 0, 0, H);
    grad.addColorStop(0, '#ffd9a1'); grad.addColorStop(0.5, '#d98b43'); grad.addColorStop(1, '#4c2a14');
    g.fillStyle = grad; g.fillRect(0, 0, W, H);
    // 瓷砖墙
    g.strokeStyle = 'rgba(255,240,210,.18)'; g.lineWidth = 2;
    for (let x = 0; x < W; x += 54) { g.beginPath(); g.moveTo(x, 0); g.lineTo(x, 330); g.stroke(); }
    for (let y = 0; y < 330; y += 44) { g.beginPath(); g.moveTo(0, y); g.lineTo(W, y); g.stroke(); }
    // 菜单灯箱
    g.fillStyle = '#2b140b'; g.fillRect(60, 36, 420, 140);
    g.strokeStyle = '#ffca7a'; g.lineWidth = 3; g.strokeRect(60, 36, 420, 140);
    g.fillStyle = '#ffe6b8'; g.font = `700 38px ${FONT}`; g.fillText('潮汕牛肉粿条', 84, 86);
    g.fillStyle = 'rgba(255,225,175,.78)'; g.font = `500 24px ${FONT}`;
    g.fillText('牛肉丸汤 · 湿炒牛河 · 猪脚饭', 84, 132);
    g.fillStyle = '#ff9d5c'; g.fillText('¥15 起', 390, 132);
    // 出餐口暖光
    const pg = g.createRadialGradient(620, 200, 10, 620, 200, 170);
    pg.addColorStop(0, 'rgba(255,244,200,.95)'); pg.addColorStop(0.5, 'rgba(255,180,90,.5)'); pg.addColorStop(1, 'rgba(255,140,50,0)');
    g.fillStyle = pg; g.fillRect(430, 40, 380, 320);
    // 吊灯
    for (let i = 0; i < 4; i++) {
      const lx = 120 + i * 190, ly = 80 + (i % 2) * 20;
      g.fillStyle = 'rgba(40,24,12,.7)'; g.fillRect(lx - 2, 0, 4, ly);
      const lg = g.createRadialGradient(lx, ly, 2, lx, ly, 58);
      lg.addColorStop(0, 'rgba(255,252,225,1)'); lg.addColorStop(0.25, 'rgba(255,208,120,.65)'); lg.addColorStop(1, 'rgba(255,180,80,0)');
      g.fillStyle = lg; g.fillRect(lx - 60, ly - 60, 120, 120);
    }
    // 后厨人影 + 蒸汽
    g.fillStyle = 'rgba(32,16,8,.8)';
    g.beginPath(); g.arc(700, 300, 26, 0, Math.PI * 2); g.fill();
    g.fillRect(668, 324, 64, 90);
    g.fillStyle = 'rgba(255,240,220,.13)';
    for (let i = 0; i < 8; i++) g.fillRect(540 + i * 32, 220 - rnd() * 80, 18, 160);
    // 前景桌凳
    g.fillStyle = 'rgba(24,12,6,.88)';
    for (let t = 0; t < 4; t++) {
      const tx = 90 + t * 220;
      g.fillRect(tx, 392, 120, 12); g.fillRect(tx + 14, 404, 10, 78); g.fillRect(tx + 96, 404, 10, 78);
      g.beginPath(); g.arc(tx + 150, 420, 22, 0, Math.PI * 2); g.fill();
    }
  } else if (kind === 'tea') {
    const grad = g.createLinearGradient(0, 0, 0, H);
    grad.addColorStop(0, '#fff6c9'); grad.addColorStop(0.55, '#f4c95d'); grad.addColorStop(1, '#5a3c16');
    g.fillStyle = grad; g.fillRect(0, 0, W, H);
    // 菜单板
    g.fillStyle = '#13261f'; g.fillRect(230, 26, 610, 188);
    g.strokeStyle = '#ffe78f'; g.lineWidth = 5; g.strokeRect(230, 26, 610, 188);
    g.fillStyle = '#fff3b8'; g.font = `700 54px ${FONT}`; g.fillText('柠檬茶 · 手打鲜果', 258, 96);
    g.fillStyle = '#9ef0c0'; g.font = `600 30px ${FONT}`;
    g.fillText('鸭屎香柠檬茶', 258, 148); g.fillText('杨枝甘露', 536, 148);
    g.fillStyle = '#ffb3c7'; g.fillText('¥12', 470, 148); g.fillText('¥18', 690, 148);
    // 柜台与设备
    g.fillStyle = 'rgba(20,34,28,.85)'; g.fillRect(0, 336, W, 176);
    g.fillStyle = 'rgba(255,232,160,.28)'; g.fillRect(0, 336, W, 14);
    for (let i = 0; i < 6; i++) {
      const x = 90 + i * 150;
      g.fillStyle = 'rgba(220,245,235,.55)'; g.fillRect(x, 270, 54, 70);
      g.fillStyle = '#6b4a17'; g.fillRect(x + 16, 244, 8, 34);
      g.fillStyle = ['#ffd84d', '#ff9d6b', '#c9ef7f', '#ff7fa5'][i % 4];
      g.fillRect(x + 4, 330, 46, 10);
    }
    // 顶部射灯
    for (let i = 0; i < 6; i++) {
      const lx = 90 + i * 165;
      const lg = g.createRadialGradient(lx, 20, 2, lx, 20, 80);
      lg.addColorStop(0, 'rgba(255,255,230,1)'); lg.addColorStop(0.3, 'rgba(255,220,120,.45)'); lg.addColorStop(1, 'rgba(255,200,90,0)');
      g.fillStyle = lg; g.fillRect(lx - 80, 0, 160, 100);
    }
    // 店员
    g.fillStyle = 'rgba(18,28,22,.85)';
    g.beginPath(); g.arc(820, 244, 26, 0, Math.PI * 2); g.fill();
    g.fillRect(790, 270, 60, 76);
    // 海报
    g.fillStyle = '#f0ffe8'; g.fillRect(56, 96, 130, 170);
    g.fillStyle = '#318f5a'; g.font = `700 32px ${FONT}`; g.fillText('手打', 76, 146); g.fillText('柠檬茶', 68, 190);
  } else if (kind === 'bbq') {
    const grad = g.createLinearGradient(0, 0, 0, H);
    grad.addColorStop(0, '#2b0c08'); grad.addColorStop(0.5, '#5c1c0c'); grad.addColorStop(1, '#170706');
    g.fillStyle = grad; g.fillRect(0, 0, W, H);
    // 炭火红光
    const fire = g.createRadialGradient(520, 360, 10, 520, 360, 360);
    fire.addColorStop(0, 'rgba(255,170,70,.95)'); fire.addColorStop(0.3, 'rgba(255,90,30,.5)'); fire.addColorStop(1, 'rgba(120,20,5,0)');
    g.fillStyle = fire; g.fillRect(0, 0, W, H);
    // 烤架
    g.fillStyle = 'rgba(12,8,8,.9)'; g.fillRect(310, 350, 430, 92);
    for (let i = 0; i < 14; i++) {
      g.fillStyle = ['#ffb347', '#ff6b35', '#ffd27a'][i % 3];
      g.globalAlpha = 0.85;
      g.fillRect(328 + i * 28, 356 + (i % 2) * 4, 16, 26);
    }
    g.globalAlpha = 1;
    // 菜单黑板
    g.fillStyle = 'rgba(8,6,6,.85)'; g.fillRect(70, 40, 380, 170);
    g.strokeStyle = '#ffb347'; g.lineWidth = 3; g.strokeRect(70, 40, 380, 170);
    g.fillStyle = '#ffe1a8'; g.font = `700 40px ${FONT}`; g.fillText('炭烤 · 夜宵', 94, 96);
    g.fillStyle = '#ffb88a'; g.font = `500 26px ${FONT}`; g.fillText('烤生蚝 / 羊肉串 / 炒粉', 94, 144);
    g.fillText('啤酒买二送一', 94, 180);
    // 暖灯串
    for (let i = 0; i < 12; i++) {
      const lx = 60 + i * 82, ly = 264 + Math.sin(i * 1.3) * 14;
      const lg = g.createRadialGradient(lx, ly, 1, lx, ly, 30);
      lg.addColorStop(0, 'rgba(255,238,170,1)'); lg.addColorStop(0.4, 'rgba(255,170,70,.5)'); lg.addColorStop(1, 'rgba(255,120,40,0)');
      g.fillStyle = lg; g.fillRect(lx - 30, ly - 30, 60, 60);
    }
    // 食客剪影
    g.fillStyle = 'rgba(10,7,7,.92)';
    for (let p = 0; p < 3; p++) {
      const x = 760 + p * 78;
      g.beginPath(); g.arc(x, 300, 22, 0, Math.PI * 2); g.fill();
      g.fillRect(x - 24, 322, 48, 110);
    }
    // 烟雾
    g.fillStyle = 'rgba(255,220,200,.07)';
    for (let i = 0; i < 7; i++) g.fillRect(340 + i * 52, 140 + rnd() * 90, 44, 240);
  } else if (kind === 'repair') {
    const grad = g.createLinearGradient(0, 0, 0, H);
    grad.addColorStop(0, '#172027'); grad.addColorStop(0.55, '#26313a'); grad.addColorStop(1, '#0e1317');
    g.fillStyle = grad; g.fillRect(0, 0, W, H);
    // 日光灯管
    for (let i = 0; i < 3; i++) {
      g.fillStyle = '#e8fbff'; g.fillRect(110 + i * 280, 18, 190, 10);
      g.fillStyle = 'rgba(120,220,255,.22)'; g.fillRect(100 + i * 280, 28, 210, 50);
    }
    // 工具墙
    g.fillStyle = 'rgba(10,14,18,.6)'; g.fillRect(40, 110, 470, 300);
    for (let i = 0; i < 22; i++) {
      const x = 58 + (i % 11) * 40, y = 126 + Math.floor(i / 11) * 132;
      g.fillStyle = ['#9fb3c2', '#d6a65e', '#7d8b96', '#c26b5a'][i % 4];
      g.fillRect(x, y, 8 + (i % 3) * 5, 62 + (i % 4) * 12);
      g.fillStyle = 'rgba(0,0,0,.45)'; g.fillRect(x + 2, y + 14, 4, 30);
    }
    // 待修电鸡剪影
    g.strokeStyle = '#c7d3dd'; g.lineWidth = 8;
    g.beginPath(); g.arc(710, 404, 56, 0, Math.PI * 2); g.stroke();
    g.beginPath(); g.arc(904, 404, 56, 0, Math.PI * 2); g.stroke();
    g.beginPath(); g.moveTo(710, 404); g.lineTo(780, 328); g.lineTo(856, 332); g.lineTo(904, 404); g.stroke();
    g.fillStyle = '#3d4b58'; g.fillRect(760, 300, 110, 38);
    // 零件箱与电池
    g.fillStyle = '#263a4d'; g.fillRect(60, 420, 170, 76);
    g.fillStyle = '#ffb347'; g.font = `700 30px ${FONT}`; g.fillText('换电 · 补胎 · 修刹', 250, 468);
    g.fillStyle = 'rgba(255,120,60,.25)'; g.fillRect(60, 420, 170, 8);
    // 招牌贴
    g.fillStyle = '#17372f'; g.fillRect(560, 80, 390, 150);
    g.strokeStyle = '#7fffd4'; g.lineWidth = 4; g.strokeRect(560, 80, 390, 150);
    g.fillStyle = '#c6ffe9'; g.font = `700 42px ${FONT}`; g.fillText('电动车维修', 594, 142);
    g.fillStyle = '#8ad1ff'; g.font = `500 24px ${FONT}`; g.fillText('电池 · 控制器 · 刹车 · 24H 上门', 594, 190);
  } else { // dessert / 糖水铺
    const grad = g.createLinearGradient(0, 0, 0, H);
    grad.addColorStop(0, '#fff2d4'); grad.addColorStop(0.55, '#f0b872'); grad.addColorStop(1, '#5b3817');
    g.fillStyle = grad; g.fillRect(0, 0, W, H);
    g.fillStyle = '#3c1f0f'; g.fillRect(40, 34, 470, 128);
    g.strokeStyle = '#ffe2a8'; g.lineWidth = 4; g.strokeRect(40, 34, 470, 128);
    g.fillStyle = '#fff0cf'; g.font = `700 46px ${FONT}`; g.fillText('老街糖水铺', 72, 92);
    g.fillStyle = '#ffd39b'; g.font = `500 26px ${FONT}`; g.fillText('绿豆沙 · 芝麻糊 · 双皮奶 · 龟苓膏', 72, 136);
    // 锅/保温桶
    for (let i = 0; i < 4; i++) {
      const x = 90 + i * 190;
      const bg = g.createLinearGradient(x, 300, x, 470);
      bg.addColorStop(0, '#e7e2d6'); bg.addColorStop(1, '#7e7768');
      g.fillStyle = bg; g.fillRect(x, 318, 130, 140);
      g.fillStyle = '#c9c1b2'; g.fillRect(x - 8, 306, 146, 18);
      g.fillStyle = 'rgba(255,245,210,.55)'; g.fillRect(x + 12, 346, 106, 12);
      g.fillStyle = 'rgba(40,24,12,.75)'; g.font = `700 30px ${FONT}`; g.fillText(['绿豆沙', '芝麻糊', '双皮奶', '龟苓膏'][i], x + 22, 400);
    }
    // 顶部暖灯
    for (let i = 0; i < 5; i++) {
      const lx = 80 + i * 215;
      const lg = g.createRadialGradient(lx, 20, 2, lx, 20, 100);
      lg.addColorStop(0, 'rgba(255,250,220,1)'); lg.addColorStop(0.35, 'rgba(255,205,120,.4)'); lg.addColorStop(1, 'rgba(255,180,80,0)');
      g.fillStyle = lg; g.fillRect(lx - 100, 0, 200, 130);
    }
    // 店员
    g.fillStyle = 'rgba(30,18,10,.84)';
    g.beginPath(); g.arc(820, 250, 26, 0, Math.PI * 2); g.fill();
    g.fillRect(790, 276, 60, 90);
  }

  // 统一做一层玻璃脏污 + 四周压暗 + 反光
  const vg = g.createLinearGradient(0, 0, W, H);
  vg.addColorStop(0, 'rgba(255,255,255,.05)'); vg.addColorStop(0.5, 'rgba(0,0,0,0)'); vg.addColorStop(1, 'rgba(0,0,0,.25)');
  g.fillStyle = vg; g.fillRect(0, 0, W, H);
  g.save();
  g.globalAlpha = 0.12; g.strokeStyle = '#dff3ff'; g.lineWidth = 3;
  for (let i = 0; i < 8; i++) {
    const x = rnd() * W;
    g.beginPath(); g.moveTo(x, 0); g.lineTo(x + (rnd() - 0.5) * 26, H); g.stroke();
  }
  g.restore();
  return canvasTex(c, { aniso });
}

// ---------------------------------------------------------------------------
// 霓虹招牌 / 店招
// ---------------------------------------------------------------------------
function drawSign(g, width, height, text, opts = {}) {
  const {
    vertical = false,
    color = '#f6b51d',
    accent = '#54e8ff',
    sub = '',
    dark = '#090b0f',
    border = true
  } = opts;
  const rnd = makeRng(text.charCodeAt(0) * 977 + width + height);

  if (vertical) {
    // 竖向灯箱：深色板 + 侧边灯带 + 竖排字
    const bg = g.createLinearGradient(0, 0, width, 0);
    bg.addColorStop(0, '#05070a'); bg.addColorStop(0.5, dark); bg.addColorStop(1, '#05070a');
    g.fillStyle = bg; g.fillRect(0, 0, width, height);
    g.fillStyle = 'rgba(255,255,255,.035)';
    for (let i = 0; i < 20; i++) g.fillRect(0, rnd() * height, width, 1 + rnd() * 3);
    // 边框霓虹管
    g.shadowColor = accent; g.shadowBlur = 18;
    g.strokeStyle = accent; g.lineWidth = 7;
    g.strokeRect(16, 16, width - 32, height - 32);
    g.shadowBlur = 0;
    // 竖排字
    const chars = [...text];
    const n = chars.length;
    const maxH = height - 100;
    const size = Math.min(width * 0.72, maxH / n * 0.9);
    g.textAlign = 'center'; g.textBaseline = 'middle';
    g.font = `800 ${size}px ${FONT}`;
    g.shadowColor = color; g.shadowBlur = 28;
    chars.forEach((ch, i) => {
      const y = 50 + (i + 0.5) * (maxH / n);
      g.fillStyle = color;
      g.fillText(ch, width / 2, y);
      g.shadowBlur = 12;
      g.fillText(ch, width / 2, y);
      g.shadowBlur = 28;
      g.globalAlpha = 0.8; g.fillStyle = '#ffffff'; g.shadowBlur = 0;
      g.fillText(ch, width / 2, y);
      g.globalAlpha = 1;
    });
    g.shadowBlur = 0;
  } else {
    const bg = g.createLinearGradient(0, 0, 0, height);
    bg.addColorStop(0, dark); bg.addColorStop(1, '#050608');
    g.fillStyle = bg; g.fillRect(0, 0, width, height);
    // 污渍 / 老化
    g.fillStyle = 'rgba(255,255,255,.035)';
    for (let i = 0; i < 26; i++) g.fillRect(rnd() * width, rnd() * height, 10 + rnd() * 80, 1 + rnd() * 2);
    g.fillStyle = 'rgba(0,0,0,.25)';
    for (let i = 0; i < 12; i++) g.fillRect(rnd() * width, 0, 2 + rnd() * 6, height);
    if (border) {
      g.shadowColor = accent; g.shadowBlur = 14;
      g.strokeStyle = accent; g.lineWidth = 4;
      g.strokeRect(10, 10, width - 20, height - 20);
      g.shadowBlur = 0;
    }
    // 主标题自适应
    const subSize = sub ? height * 0.19 : 0;
    const availW = width - 56;
    let size = height * 0.56;
    g.font = `800 ${size}px ${FONT}`;
    const mw = g.measureText(text).width;
    if (mw > availW) size *= availW / mw;
    g.font = `800 ${size}px ${FONT}`;
    g.textAlign = 'center'; g.textBaseline = 'middle';
    const ty = sub ? height * 0.42 : height * 0.5;
    g.shadowColor = color; g.shadowBlur = 28;
    g.fillStyle = color;
    g.fillText(text, width / 2, ty);
    g.shadowBlur = 10;
    g.fillText(text, width / 2, ty);
    // 亮芯（略偏白，仍带色调）
    g.shadowBlur = 0;
    g.globalAlpha = 0.86;
    g.fillStyle = color;
    g.fillText(text, width / 2, ty);
    g.globalAlpha = 0.5;
    g.fillStyle = '#ffffff';
    g.fillText(text, width / 2, ty);
    g.globalAlpha = 1;
    if (sub) {
      g.font = `600 ${subSize}px ${FONT}`;
      g.fillStyle = accent;
      g.shadowColor = accent; g.shadowBlur = 10;
      g.fillText(sub, width / 2, height * 0.77);
      g.shadowBlur = 0;
    }
  }
}

export function makeSignTexture(text, opts = {}) {
  const { vertical = false, width = vertical ? 256 : 512, height = vertical ? 768 : 160, aniso = 1 } = opts;
  const [c, g] = canvas2d(width, height);
  drawSign(g, width, height, text, opts);
  return canvasTex(c, { aniso });
}

// 多块招牌打进同一张图集（合并 draw call 用）；每个格子四边留 pad 像素防 mip 渗色
export function makeSignAtlas(items, opts = {}) {
  const { width = 640, height = 100, cols = 4, aniso = 1, pad = 4, vertical = false, bg = '#040507' } = opts;
  const rows = Math.max(1, Math.ceil(items.length / cols));
  const [c, g] = canvas2d(cols * width, rows * height);
  g.fillStyle = bg; g.fillRect(0, 0, c.width, c.height);
  items.forEach((it, i) => {
    const col = i % cols, row = Math.floor(i / cols);
    g.save();
    g.beginPath(); g.rect(col * width, row * height, width, height); g.clip();
    g.translate(col * width + pad, row * height + pad);
    g.scale((width - 2 * pad) / width, (height - 2 * pad) / height);
    drawSign(g, width, height, it.text, { ...it, vertical: it.vertical ?? vertical });
    g.restore();
    if (it.dim) { g.fillStyle = `rgba(0,0,0,${it.dim})`; g.fillRect(col * width, row * height, width, height); }
  });
  return canvasTex(c, { aniso });
}

// ---------------------------------------------------------------------------
// 路面标线 / 细节贴图
// ---------------------------------------------------------------------------
function wearPaint(g, w, h, rnd, paint, holes = 90) {
  g.fillStyle = paint; g.fillRect(0, 0, w, h);
  g.globalCompositeOperation = 'destination-out';
  for (let i = 0; i < holes; i++) {
    const x = rnd() * w, y = rnd() * h;
    g.globalAlpha = 0.25 + rnd() * 0.6;
    g.beginPath();
    g.ellipse(x, y, 1 + rnd() * 7, 1 + rnd() * 4, rnd() * 3, 0, Math.PI * 2);
    g.fill();
  }
  // 裂纹
  g.globalAlpha = 0.8; g.strokeStyle = '#000'; g.lineWidth = 1.5;
  for (let i = 0; i < 7; i++) {
    g.beginPath();
    let x = rnd() * w, y = rnd() * h;
    g.moveTo(x, y);
    for (let k = 0; k < 4; k++) { x += (rnd() - 0.5) * 16; y += rnd() * 14; g.lineTo(x, y); }
    g.stroke();
  }
  g.globalCompositeOperation = 'source-over';
  g.globalAlpha = 1;
}

export function makeRoadLineTex(kind = 'solid', aniso = 1) {
  const [c, g] = canvas2d(64, 512);
  const rnd = makeRng(kind.length * 131 + 17);
  if (kind === 'dash') {
    g.clearRect(0, 0, 64, 512);
    wearPaint(g, 64, 512, rnd, '#d9d8d0', 160);
    g.globalCompositeOperation = 'destination-out';
    g.fillRect(0, 0, 64, 190); g.fillRect(0, 420, 64, 92);
    g.globalCompositeOperation = 'source-over';
    const tex = canvasTex(c, { wrap: true, aniso });
    tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
    return tex;
  }
  wearPaint(g, 64, 512, rnd, '#d9d6ca', 100);
  return canvasTex(c, { wrap: true, aniso });
}

export function makeCrosswalkTex(aniso = 1) {
  const W = 1024, H = 256;
  const [c, g] = canvas2d(W, H);
  const rnd = makeRng(77123);
  g.clearRect(0, 0, W, H);
  const n = 11;
  for (let i = 0; i < n; i++) {
    const x = 20 + i * ((W - 40) / n);
    wearPaint(g, 44, H, rnd, '#d8d5c8', 26);
    g.save(); g.translate(x, 0); g.drawImage(g.canvas, 0, 0, 44, H, x, 0, 44, H); g.restore();
  }
  // 上面 drawImage 的循环用法会把 canvas 自身重绘乱；改成干净重画
  g.clearRect(0, 0, W, H);
  for (let i = 0; i < n; i++) {
    const x = 16 + i * ((W - 32) / n);
    g.fillStyle = '#d8d5c8';
    g.fillRect(x, 0, 42, H);
    g.globalCompositeOperation = 'destination-out';
    for (let k = 0; k < 22; k++) {
      g.globalAlpha = 0.25 + rnd() * 0.55;
      g.beginPath(); g.ellipse(x + rnd() * 42, rnd() * H, 1 + rnd() * 6, 1 + rnd() * 5, rnd() * 3, 0, Math.PI * 2); g.fill();
    }
    g.globalCompositeOperation = 'source-over'; g.globalAlpha = 1;
  }
  return canvasTex(c, { aniso });
}

export function makeTactileTex(aniso = 1) {
  const [c, g] = canvas2d(128, 128);
  g.fillStyle = '#b98d25'; g.fillRect(0, 0, 128, 128);
  g.fillStyle = 'rgba(0,0,0,.18)';
  for (let y = 0; y < 128; y += 32) for (let x = 0; x < 128; x += 32) g.fillRect(x + 6, y + 6, 20, 20);
  g.fillStyle = '#d8ad3e';
  for (let y = 16; y < 128; y += 32) for (let x = 16; x < 128; x += 32) {
    g.beginPath(); g.arc(x, y, 8, 0, Math.PI * 2); g.fill();
  }
  const t = canvasTex(c, { wrap: true, aniso });
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  return t;
}

export function makeBikeIconTex(aniso = 1) {
  const S = 256;
  const [c, g] = canvas2d(S, S);
  g.clearRect(0, 0, S, S);
  g.strokeStyle = 'rgba(226,226,214,.88)'; g.lineWidth = 11; g.lineCap = 'round';
  g.beginPath(); g.arc(78, 170, 40, 0, Math.PI * 2); g.stroke();
  g.beginPath(); g.arc(188, 170, 40, 0, Math.PI * 2); g.stroke();
  g.beginPath(); g.moveTo(78, 170); g.lineTo(114, 112); g.lineTo(166, 112); g.lineTo(188, 170); g.stroke();
  g.beginPath(); g.moveTo(114, 112); g.lineTo(136, 170); g.lineTo(166, 112); g.stroke();
  g.beginPath(); g.moveTo(166, 112); g.lineTo(158, 84); g.moveTo(140, 84); g.lineTo(176, 84); g.stroke();
  // 箭头
  g.fillStyle = 'rgba(226,226,214,.85)';
  g.beginPath(); g.moveTo(128, 20); g.lineTo(152, 52); g.lineTo(136, 52); g.lineTo(136, 74); g.lineTo(120, 74); g.lineTo(120, 52); g.lineTo(104, 52); g.closePath(); g.fill();
  return canvasTex(c, { aniso });
}

export function makeManholeTex(aniso = 1) {
  const [c, g] = canvas2d(256, 256);
  const rnd = makeRng(911);
  const grad = g.createRadialGradient(128, 128, 8, 128, 128, 128);
  grad.addColorStop(0, '#343a40'); grad.addColorStop(0.72, '#252a2f'); grad.addColorStop(1, '#12161a');
  g.fillStyle = grad; g.fillRect(0, 0, 256, 256);
  g.strokeStyle = 'rgba(200,210,220,.24)'; g.lineWidth = 5;
  for (let r = 26; r < 124; r += 22) { g.beginPath(); g.arc(128, 128, r, 0, Math.PI * 2); g.stroke(); }
  for (let i = 0; i < 16; i++) {
    const a = i / 16 * Math.PI * 2;
    g.beginPath(); g.moveTo(128 + Math.cos(a) * 24, 128 + Math.sin(a) * 24); g.lineTo(128 + Math.cos(a) * 122, 128 + Math.sin(a) * 122); g.stroke();
  }
  for (let i = 0; i < 30; i++) {
    g.fillStyle = `rgba(0,0,0,${0.08 + rnd() * 0.18})`;
    g.fillRect(rnd() * 256, rnd() * 256, 4 + rnd() * 18, 2 + rnd() * 8);
  }
  return canvasTex(c, { aniso });
}

export function makeGlowTex(colorCenter = 'rgba(255,255,255,1)', colorMid = 'rgba(255,255,255,.35)') {
  const [c, g] = canvas2d(128, 128);
  const grad = g.createRadialGradient(64, 64, 2, 64, 64, 62);
  grad.addColorStop(0, colorCenter);
  grad.addColorStop(0.28, colorMid);
  grad.addColorStop(1, 'rgba(255,255,255,0)');
  g.fillStyle = grad; g.fillRect(0, 0, 128, 128);
  const t = canvasTex(c);
  return t;
}

export function makeStreakTex() {
  const [c, g] = canvas2d(256, 32);
  const grad = g.createLinearGradient(0, 0, 256, 0);
  grad.addColorStop(0, 'rgba(255,255,255,0)');
  grad.addColorStop(0.5, 'rgba(255,255,255,.9)');
  grad.addColorStop(1, 'rgba(255,255,255,0)');
  g.fillStyle = grad; g.fillRect(0, 16, 256, 2);
  const vg = g.createLinearGradient(0, 0, 0, 32);
  vg.addColorStop(0, 'rgba(0,0,0,0)'); vg.addColorStop(0.5, 'rgba(255,255,255,.28)'); vg.addColorStop(1, 'rgba(0,0,0,0)');
  g.fillStyle = vg; g.fillRect(0, 0, 256, 32);
  return canvasTex(c);
}

export function makeSpillTex() {
  const [c, g] = canvas2d(128, 128);
  const grad = g.createRadialGradient(64, 64, 4, 64, 64, 62);
  grad.addColorStop(0, 'rgba(255,255,255,.85)');
  grad.addColorStop(0.4, 'rgba(255,255,255,.35)');
  grad.addColorStop(1, 'rgba(255,255,255,0)');
  g.fillStyle = grad; g.fillRect(0, 0, 128, 128);
  return canvasTex(c);
}

export function makeAwningTex(c1 = '#b73232', c2 = '#ead9bd') {
  const [c, g] = canvas2d(256, 128);
  for (let i = 0; i < 8; i++) {
    g.fillStyle = i % 2 ? c1 : c2;
    g.fillRect(i * 32, 0, 32, 128);
  }
  // 污渍
  const sh = g.createLinearGradient(0, 0, 0, 128);
  sh.addColorStop(0, 'rgba(0,0,0,.05)'); sh.addColorStop(1, 'rgba(0,0,0,.38)');
  g.fillStyle = sh; g.fillRect(0, 0, 256, 128);
  const t = canvasTex(c, { wrap: true });
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  return t;
}

export function makeRoadSignTex(aniso = 1) {
  const [c, g] = canvas2d(512, 256);
  g.fillStyle = '#0e5aa7'; g.fillRect(0, 0, 512, 256);
  g.strokeStyle = '#f2f6fa'; g.lineWidth = 10; g.strokeRect(10, 10, 492, 236);
  g.fillStyle = '#f4f8fc'; g.textAlign = 'center';
  g.font = `800 98px ${FONT}`; g.fillText('科技园路', 256, 122);
  g.font = `600 32px ${FONT}`; g.fillText('KEJIYUAN RD', 256, 178);
  g.font = `600 26px ${FONT}`; g.fillText('← 深南大道   科技南路 →', 256, 224);
  // 做旧
  g.fillStyle = 'rgba(0,0,0,.12)';
  for (let i = 0; i < 20; i++) g.fillRect((i * 97) % 512, (i * 53) % 256, 30, 2);
  return canvasTex(c, { aniso });
}

export function makePlateTex(text = '深D·E8888', blue = false) {
  const [c, g] = canvas2d(256, 96);
  g.fillStyle = blue ? '#1b4fa6' : '#eef1ea'; g.fillRect(0, 0, 256, 96);
  g.strokeStyle = blue ? '#f2f5f8' : '#111'; g.lineWidth = 6; g.strokeRect(5, 5, 246, 86);
  g.fillStyle = blue ? '#f6f8fb' : '#111'; g.textAlign = 'center'; g.textBaseline = 'middle';
  g.font = `800 46px ${FONT}`; g.fillText(text, 128, 52);
  return canvasTex(c);
}

// ---------------------------------------------------------------------------
// 环境反射贴图（equirect canvas → PMREM）
// ---------------------------------------------------------------------------
export function makeEnvTexture(preset) {
  const W = 1024, H = 512;
  const [c, g] = canvas2d(W, H);
  const sky = g.createLinearGradient(0, 0, 0, H);
  if (preset === 'day-clear') {
    sky.addColorStop(0, '#2a63b8'); sky.addColorStop(0.42, '#9bc8f4'); sky.addColorStop(0.5, '#e8f3ff');
    sky.addColorStop(0.51, '#4a4c50'); sky.addColorStop(1, '#14161a');
    g.fillStyle = sky; g.fillRect(0, 0, W, H);
    const sun = g.createRadialGradient(W * 0.72, H * 0.22, 4, W * 0.72, H * 0.22, 180);
    sun.addColorStop(0, 'rgba(255,255,245,1)'); sun.addColorStop(0.25, 'rgba(255,245,220,.55)'); sun.addColorStop(1, 'rgba(255,240,210,0)');
    g.fillStyle = sun; g.fillRect(0, 0, W, H * 0.5);
    g.fillStyle = 'rgba(255,255,255,.35)';
    for (let i = 0; i < 10; i++) {
      const x = (i * 137 + 40) % W, y = 70 + (i * 41) % 120;
      g.beginPath(); g.ellipse(x, y, 90, 16, 0, 0, Math.PI * 2); g.fill();
    }
  } else if (preset === 'dusk-wet') {
    sky.addColorStop(0, '#101f46'); sky.addColorStop(0.32, '#3f4a85'); sky.addColorStop(0.46, '#cf6f68');
    sky.addColorStop(0.51, '#ffab68'); sky.addColorStop(0.53, '#3b2a2a'); sky.addColorStop(1, '#100e14');
    g.fillStyle = sky; g.fillRect(0, 0, W, H);
    const sun = g.createRadialGradient(W * 0.25, H * 0.48, 4, W * 0.25, H * 0.48, 160);
    sun.addColorStop(0, 'rgba(255,240,200,1)'); sun.addColorStop(0.3, 'rgba(255,150,80,.6)'); sun.addColorStop(1, 'rgba(255,120,60,0)');
    g.fillStyle = sun; g.fillRect(0, 0, W, H);
  } else {
    sky.addColorStop(0, '#03050c'); sky.addColorStop(0.34, '#07101f'); sky.addColorStop(0.48, '#121f36');
    sky.addColorStop(0.52, '#1d2332'); sky.addColorStop(0.56, '#0a0d13'); sky.addColorStop(1, '#050608');
    g.fillStyle = sky; g.fillRect(0, 0, W, H);
    // 低空脏橙 + 雨夜霓虹
    const glow = g.createLinearGradient(0, H * 0.4, 0, H * 0.56);
    glow.addColorStop(0, 'rgba(255,120,60,0)'); glow.addColorStop(0.55, 'rgba(255,130,70,.28)'); glow.addColorStop(1, 'rgba(255,110,50,0)');
    g.fillStyle = glow; g.fillRect(0, H * 0.36, W, H * 0.24);
    const cols = ['rgba(255,70,160,.85)', 'rgba(60,230,255,.8)', 'rgba(255,170,70,.85)', 'rgba(120,110,255,.8)', 'rgba(90,255,180,.7)'];
    for (let i = 0; i < 16; i++) {
      const x = (i * 73 + 30) % W, y = H * (0.47 + (i % 4) * 0.012), r = 34 + (i * 13) % 48;
      const rg = g.createRadialGradient(x, y, 2, x, y, r);
      rg.addColorStop(0, cols[i % cols.length]); rg.addColorStop(1, 'rgba(0,0,0,0)');
      g.fillStyle = rg; g.fillRect(x - r, y - r, r * 2, r * 2);
    }
  }
  const t = new THREE.CanvasTexture(c);
  t.mapping = THREE.EquirectangularReflectionMapping;
  t.colorSpace = THREE.SRGBColorSpace;
  return t;
}

// 远景塔楼立面：混凝土底 + 规则窗格 + 楼层横带（近景天际线用，受光/雾影响）
export function makeTowerTex() {
  const [c, g] = canvas2d(256, 512);
  const rnd = makeRng(20261217);
  g.fillStyle = '#6f7883'; g.fillRect(0, 0, 256, 512);
  // 竖向渐变（顶部略暗）
  const vg = g.createLinearGradient(0, 0, 0, 512);
  vg.addColorStop(0, 'rgba(70,82,98,.55)'); vg.addColorStop(0.5, 'rgba(145,154,165,0)'); vg.addColorStop(1, 'rgba(70,74,80,.35)');
  g.fillStyle = vg; g.fillRect(0, 0, 256, 512);
  // 楼层横带
  for (let y = 0; y < 512; y += 20) {
    g.fillStyle = 'rgba(52,58,66,.35)'; g.fillRect(0, y, 256, 2);
  }
  // 窗格
  for (let y = 6; y < 506; y += 20) {
    for (let x = 8; x < 246; x += 22) {
      const lit = rnd() < 0.08;
      g.fillStyle = lit ? '#e6d4a6' : (rnd() < 0.5 ? '#1f2833' : '#27313d');
      g.fillRect(x, y, 13, 12);
      g.fillStyle = 'rgba(180,198,214,.22)'; g.fillRect(x, y, 13, 2);
      g.fillStyle = 'rgba(20,24,28,.35)'; g.fillRect(x + 3, y + 11, 7, 2);
    }
  }
  // 竖向竖向分隔线
  for (let x = 0; x < 256; x += 88) {
    g.fillStyle = 'rgba(60,66,74,.3)'; g.fillRect(x, 0, 3, 512);
  }
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.anisotropy = 4;
  return t;
}

export { SHOP_KINDS };