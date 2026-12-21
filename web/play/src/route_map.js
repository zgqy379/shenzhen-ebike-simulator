// 全程连续路线地图（2026-12-21）：一条从车公庙到白石洲的完整 5.6 km 路带，6 个 937 m 街区分段着色，
// 玩家指针按连续里程 distance/5622 单向推进（不跳回起点、不重复拼接），并标出 7 家沿途店铺与地标。
export function createRouteMap({ districts, shops, totalLength, endZ }) {
  const LABELS = ['车公庙', '农林路', '华强北', '侨城东', '沙尾', '白石洲'];
  const COLORS = ['#f6b51d', '#38bdf8', '#f472b6', '#818cf8', '#fb923c', '#34d399'];
  const LANDMARKS = ['彩田立交', '人行天桥', '华强北牌坊', '积水涵洞·高基', '夜市牌坊', '村口大榕树'];
  const nodeShopDist = (shop) => Math.max(0, Math.min(totalLength, 42 - shop.z));
  let visible = false;
  let collapsed = false;
  let lastInfo = null;

  const el = document.createElement('aside');
  el.id = 'route-map';
  el.className = 'hidden';
  el.setAttribute('aria-label', '全程 5.6 公里连续路线地图');
  el.innerHTML = `
    <div class="rm-head">
      <div><b>全程地图</b><span class="rm-sub">5.6 km · 6 街区连续路线</span></div>
      <button type="button" id="rm-toggle" class="rm-toggle" title="收起/展开地图 (T)" aria-label="收起或展开地图">收起</button>
    </div>
    <canvas id="rm-canvas" width="640" height="336"></canvas>
    <div class="rm-foot"><span id="rm-pos">0.00 / 5.62 km</span><span id="rm-landmark">—</span></div>
    <div class="rm-legend"><span><i class="rm-dot done"></i>已过</span><span><i class="rm-dot cur"></i>当前</span><span><i class="rm-dot next"></i>前方</span><span><i class="rm-dot shop"></i>店铺</span></div>`;
  document.body.appendChild(el);
  const canvas = el.querySelector('#rm-canvas');
  const ctx = canvas.getContext('2d');
  const btn = el.querySelector('#rm-toggle');
  const setCollapsed = (v) => {
    collapsed = !!v;
    el.classList.toggle('collapsed', collapsed);
    btn.textContent = collapsed ? '展开' : '收起';
    btn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
    const mb = document.getElementById('btn-map');
    if (mb) mb.classList.toggle('active', visible && !collapsed);
    if (!collapsed && lastInfo) draw(lastInfo);
  };
  btn.addEventListener('click', (e) => { e.stopPropagation(); setCollapsed(!collapsed); });
  const hudMapBtn = document.getElementById('btn-map');
  if (hudMapBtn) hudMapBtn.addEventListener('click', (e) => { e.stopPropagation(); toggle(); });
  window.addEventListener('keydown', (ev) => {
    if (ev.code !== 'KeyT' || ev.ctrlKey || ev.metaKey || ev.altKey) return;
    const t = ev.target;
    if (t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA')) return;
    if (visible) toggle();
  });

  // 一条横贯 560×150 视野的连续 S 形路带（左上车公庙 → 右下白石洲），上下留足标签空间不重叠
  const ctrl = [
    [58, 238], [126, 214], [194, 146], [262, 170], [330, 126], [398, 150], [462, 118], [530, 140], [594, 116]
  ];
  const ctrlPts = new Float32Array(ctrl.length * 2);
  ctrl.forEach((p, i) => { ctrlPts[i * 2] = p[0]; ctrlPts[i * 2 + 1] = p[1]; });
  // 采样成折线并预计算弧长，保证按里程均匀取点
  const samples = [];
  const STEPS = 160;
  for (let i = 0; i <= STEPS; i++) {
    const t = i / STEPS;
    const p = catmull(ctrl, t);
    samples.push(p);
  }
  const arc = [0];
  for (let i = 1; i < samples.length; i++) {
    arc.push(arc[i - 1] + Math.hypot(samples[i][0] - samples[i - 1][0], samples[i][1] - samples[i - 1][1]));
  }
  const totalArc = arc[arc.length - 1];
  function pointAt(t) {
    const target = Math.max(0, Math.min(1, t)) * totalArc;
    let lo = 0, hi = arc.length - 1;
    while (lo < hi - 1) {
      const mid = (lo + hi) >> 1;
      if (arc[mid] <= target) lo = mid; else hi = mid;
    }
    const f = (target - arc[lo]) / Math.max(1e-6, arc[hi] - arc[lo]);
    const a = samples[lo], b = samples[hi];
    // 切向角，用于车头小三角
    const ang = Math.atan2(b[1] - a[1], b[0] - a[0]);
    return { x: a[0] + (b[0] - a[0]) * f, y: a[1] + (b[1] - a[1]) * f, ang };
  }
  function catmull(pts, t) {
    const n = pts.length - 1;
    const s = Math.max(0, Math.min(0.9999, t)) * n;
    const i = Math.floor(s);
    const f = s - i;
    const p0 = pts[Math.max(0, i - 1)], p1 = pts[i], p2 = pts[Math.min(n, i + 1)], p3 = pts[Math.min(n, i + 2)];
    const f2 = f * f, f3 = f2 * f;
    const x = 0.5 * ((2 * p1[0]) + (-p0[0] + p2[0]) * f + (2 * p0[0] - 5 * p1[0] + 4 * p2[0] - p3[0]) * f2 + (-p0[0] + 3 * p1[0] - 3 * p2[0] + p3[0]) * f3);
    const y = 0.5 * ((2 * p1[1]) + (-p0[1] + p2[1]) * f + (2 * p0[1] - 5 * p1[1] + 4 * p2[1] - p3[1]) * f2 + (-p0[1] + 3 * p1[1] - 3 * p2[1] + p3[1]) * f3);
    return [x, y];
  }
  function drawPolyline(fracStart, fracEnd, width, style, dash = null) {
    if (fracEnd <= fracStart) return;
    const i0 = Math.round(fracStart * STEPS), i1 = Math.round(fracEnd * STEPS);
    ctx.beginPath();
    for (let i = i0; i <= i1; i++) {
      const p = samples[Math.max(0, Math.min(STEPS, i))];
      if (i === i0) ctx.moveTo(p[0], p[1]); else ctx.lineTo(p[0], p[1]);
    }
    ctx.lineWidth = width; ctx.strokeStyle = style; ctx.lineCap = 'round'; ctx.lineJoin = 'round';
    if (dash) ctx.setLineDash(dash); else ctx.setLineDash([]);
    ctx.stroke(); ctx.setLineDash([]);
  }
  function label(ctx2, text, x, y, color, align = 'center', size = 20) {
    ctx2.font = `600 ${size}px "Microsoft YaHei", "PingFang SC", sans-serif`;
    ctx2.textAlign = align; ctx2.textBaseline = 'middle';
    ctx2.lineWidth = 5; ctx2.strokeStyle = 'rgba(8,8,7,0.92)'; ctx2.strokeText(text, x, y);
    ctx2.fillStyle = color; ctx2.fillText(text, x, y);
  }
  function draw(info) {
    lastInfo = info;
    const W = canvas.width, H = canvas.height;
    ctx.clearRect(0, 0, W, H);
    // 底板与经纬网
    ctx.fillStyle = 'rgba(10,10,9,0.94)'; ctx.fillRect(0, 0, W, H);
    ctx.strokeStyle = 'rgba(255,255,255,0.045)'; ctx.lineWidth = 1;
    for (let x = 0; x < W; x += 40) { ctx.beginPath(); ctx.moveTo(x, 0); ctx.lineTo(x, H); ctx.stroke(); }
    for (let y = 0; y < H; y += 40) { ctx.beginPath(); ctx.moveTo(0, y); ctx.lineTo(W, y); ctx.stroke(); }
    // 路带底
    drawPolyline(0, 1, 30, 'rgba(0,0,0,0.55)');
    drawPolyline(0, 1, 22, '#2b2925');
    // 6 个街区各自着色（未走灰色 → 已走亮色）
    for (let i = 0; i < 6; i++) {
      const a = i / 6, b = (i + 1) / 6;
      const passed = info.progress >= a;
      drawPolyline(a + 0.004, b - 0.004, 10, passed ? COLORS[i] : hexA(COLORS[i], 0.28));
    }
    drawPolyline(0, info.progress, 3, '#fff7e6', [8, 10]);
    // 起点/终点圆点（文字并入节点标签，避免和 1/6 节点重叠）
    const p0 = pointAt(0), p1 = pointAt(1);
    ctx.fillStyle = '#f6b51d'; ctx.beginPath(); ctx.arc(p0.x, p0.y, 8, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = '#34d399'; ctx.beginPath(); ctx.arc(p1.x, p1.y, 8, 0, Math.PI * 2); ctx.fill();
    // 7 家店铺标记（沿路带的垂直偏移）
    for (const s of info.shops || []) {
      const t = s.dist / totalLength;
      const p = pointAt(t);
      const nx = -Math.sin(p.ang), ny = Math.cos(p.ang);
      const side = s.shop.side === 'L' ? -1 : 1;
      const sx = p.x + nx * 17 * side, sy = p.y + ny * 17 * side;
      ctx.fillStyle = s.visited ? 'rgba(255,255,255,0.22)' : '#fbbf24';
      ctx.strokeStyle = 'rgba(8,8,7,0.9)'; ctx.lineWidth = 2;
      ctx.beginPath(); ctx.roundRect ? ctx.roundRect(sx - 5.5, sy - 5.5, 11, 11, 3) : ctx.rect(sx - 5.5, sy - 5.5, 11, 11); ctx.fill(); ctx.stroke();
    }
    // 6 个街区节点 + 名称 / 地标（上下交错，字号收紧，避免相邻节点挤在一起）
    for (let i = 0; i < 6; i++) {
      const t = i / 6;
      const p = pointAt(t);
      const passed = info.progress >= t;
      const current = info.leg === i + 1;
      ctx.beginPath(); ctx.arc(p.x, p.y, current ? 11 : 8, 0, Math.PI * 2);
      ctx.fillStyle = current ? '#fff7e6' : (passed ? COLORS[i] : '#171614');
      ctx.fill();
      ctx.lineWidth = 3; ctx.strokeStyle = current ? COLORS[i] : hexA(COLORS[i], passed ? 1 : 0.65); ctx.stroke();
      const above = (i % 2 === 0);
      const name = i === 0 ? '起点 车公庙' : (i === 5 ? '到家 白石洲' : `${i + 1} ${LABELS[i]}`);
      const ly = p.y + (above ? -31 : 30);
      label(ctx, name, p.x, ly, current ? COLORS[i] : (passed ? '#e7e0d2' : 'rgba(231,224,210,0.62)'), 'center', current ? 19 : 17);
      label(ctx, LANDMARKS[i], p.x, ly + (above ? -19 : 18), passed ? 'rgba(231,224,210,0.72)' : 'rgba(231,224,210,0.4)', 'center', 13);
    }
    // 玩家位置：按全程连续里程插值，不吸回节点
    const pp = pointAt(info.progress);
    ctx.save();
    ctx.translate(pp.x, pp.y); ctx.rotate(pp.ang);
    ctx.fillStyle = '#fff7e6'; ctx.strokeStyle = '#0c0b0a'; ctx.lineWidth = 3;
    ctx.beginPath(); ctx.moveTo(13, 0); ctx.lineTo(-8, -8); ctx.lineTo(-4, 0); ctx.lineTo(-8, 8); ctx.closePath(); ctx.fill(); ctx.stroke();
    ctx.restore();
    ctx.beginPath(); ctx.arc(pp.x, pp.y, 18 + (info.pulse || 0) * 8, 0, Math.PI * 2);
    ctx.strokeStyle = `rgba(246,181,29,${0.45 - (info.pulse || 0) * 0.3})`; ctx.lineWidth = 3; ctx.stroke();
    // 顶部信息条
    const cur = info.leg || 1;
    label(ctx, `${cur}/6 · ${LABELS[cur - 1]} → ${LANDMARKS[cur - 1]}`, W / 2, 23, '#f2ece0', 'center', 18);
  }
  function hexA(hex, a) {
    const m = /^#?([0-9a-f]{6})$/i.exec(hex || '');
    if (!m) return hex;
    const n = parseInt(m[1], 16);
    return `rgba(${(n >> 16) & 255},${(n >> 8) & 255},${n & 255},${a})`;
  }

  function update(st) {
    if (!st) return;
    const isLong = !!st.long;
    visible = isLong;
    el.classList.toggle('hidden', !isLong);
    const btnMap = document.getElementById('btn-map');
    if (btnMap) btnMap.classList.toggle('active', isLong && !collapsed);
    if (!isLong) return;
    const distance = Math.max(0, Math.min(totalLength, st.distance || 0));
    const progress = distance / totalLength;
    const shopInfo = (shops || []).map(s => ({
      shop: s, dist: nodeShopDist(s), visited: (st.shopsVisited || []).includes(s.id)
    }));
    const leg = st.leg || 1;
    const info = {
      long: true, distance: Math.round(distance * 10) / 10, totalLength, progress, leg,
      shops: shopInfo, visitedCount: shopInfo.filter(s => s.visited).length,
      pulse: (performance.now() % 1600) / 1600,
      district: districts && districts[leg - 1] ? districts[leg - 1].segName : '',
      landmark: LANDMARKS[leg - 1]
    };
    lastInfo = info;
    const posEl = el.querySelector('#rm-pos');
    const lmEl = el.querySelector('#rm-landmark');
    if (posEl) posEl.textContent = `${(distance / 1000).toFixed(2)} / ${(totalLength / 1000).toFixed(2)} km`;
    if (lmEl) lmEl.textContent = `${leg}/6 ${info.district} · ${info.landmark}`;
    if (!collapsed) draw(info);
  }
  function toggle() { setCollapsed(!collapsed); return !collapsed; }
  function info() {
    return { visible, collapsed, last: lastInfo, legend: LABELS.slice(), colors: COLORS.slice(), landmarks: LANDMARKS.slice() };
  }
  return { el, update, toggle, setCollapsed, info };
}