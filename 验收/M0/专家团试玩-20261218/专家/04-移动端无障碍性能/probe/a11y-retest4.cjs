// 迭代4 复测探针：城市触屏三键热区/对比/安全区/重叠（横屏+竖屏）、弹窗 inert/焦点、拍照 HUD 隐藏与焦点。只读，不改产品代码。输出 retest4-result.json
const { chromium } = require('E:/深圳电鸡模拟器/web/checks/node_modules/playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('E:/深圳电鸡模拟器/web/checks/static-server.cjs');
const OUT = path.join(__dirname, '..');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

const IN_PAGE = () => {
  function parseColor(s) { const m = String(s || '').match(/rgba?\(([^)]+)\)/); if (!m) return null; const p = m[1].split(',').map(Number); return { r: p[0] || 0, g: p[1] || 0, b: p[2] || 0, a: p.length > 3 ? p[3] : 1 }; }
  function lum(c) { const f = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c.r) + 0.7152 * f(c.g) + 0.0722 * f(c.b); }
  function effBg(el) { const layers = []; let n = el; while (n && n.nodeType === 1) { const c = parseColor(getComputedStyle(n).backgroundColor); if (c && c.a > 0.01) { layers.push(c); if (c.a >= 0.85) break; } n = n.parentElement; } let base = { r: 12, g: 11, b: 10, a: 1 }; for (let i = layers.length - 1; i >= 0; i--) { const a = layers[i].a; base = { r: layers[i].r * a + base.r * (1 - a), g: layers[i].g * a + base.g * (1 - a), b: layers[i].b * a + base.b * (1 - a) }; } return base; }
  function contrast(el) { const cs = getComputedStyle(el); const fg = parseColor(cs.color); if (!fg) return null; const bg = effBg(el); const fgc = fg.a < 1 ? { r: fg.r * fg.a + bg.r * (1 - fg.a), g: fg.g * fg.a + bg.g * (1 - fg.a), b: fg.b * fg.a + bg.b * (1 - fg.a) } : fg; const L1 = lum(fgc), L2 = lum(bg); const hi = Math.max(L1, L2), lo = Math.min(L1, L2); return +((hi + 0.05) / (lo + 0.05)).toFixed(2); }
  function r(el) { if (!el) return null; const b = el.getBoundingClientRect(); return { x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height), bottom: Math.round(b.bottom) }; }
  const ids = ['#touch-actions', '#btn-horn', '#btn-view', '#btn-photo', '#top-actions', '#pad-left', '#pad-right', '#mini-card', '#route-card', '#speed-cluster', '#city-prompt', '#photo-ui', '#photo-bar'];
  const rects = Object.fromEntries(ids.map(k => [k, r(document.querySelector(k))]));
  const btns = ['#btn-horn', '#btn-view', '#btn-photo'].map(k => { const el = document.querySelector(k); const b = el.getBoundingClientRect(); return { id: k, label: (el.textContent || '').trim() || el.getAttribute('aria-label'), rect: r(el), w: Math.round(b.width), h: Math.round(b.height), cr: contrast(el), ariaPressed: el.getAttribute('aria-pressed'), tabIndex: el.tabIndex }; });
  const rect = (a, b) => { if (!a || !b) return 0; const ox = Math.max(0, Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x)); const oy = Math.max(0, Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y)); return Math.round(ox * oy); };
  const overlaps = ['#pad-left', '#pad-right', '#top-actions', '#mini-card', '#route-card', '#speed-cluster'].map(k => ({ other: k, area: rect(rects['#touch-actions'], rects[k]) }));
  const overlays = [...document.querySelectorAll('.city-modal, .overlay')].map(o => ({ id: o.id, hidden: o.classList.contains('hidden'), inert: !!o.inert, ariaHidden: o.getAttribute('aria-hidden') }));
  return { vw: innerWidth, vh: innerHeight, body: document.body.className, rects, btns, overlaps, overlays, doc: { sw: document.documentElement.scrollWidth, cw: document.documentElement.clientWidth } };
};

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const result = { viewports: {}, flows: {} };
  const VPS = [
    { key: 'landscape-844x390', viewport: { width: 844, height: 390 } },
    { key: 'portrait-390x844', viewport: { width: 390, height: 844 } }
  ];

  for (const vp of VPS) {
    const ctx = await browser.newContext({ viewport: vp.viewport, isMobile: true, hasTouch: true, deviceScaleFactor: 2 });
    const page = await ctx.newPage();
    const errs = [];
    page.on('console', m => { if (m.type() === 'error') errs.push(m.text()); });
    await page.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&touch=1`, { waitUntil: 'load', timeout: 90000 });
    await page.waitForFunction(() => window.__city && (window.__city.ready || window.__city.error), null, { timeout: 120000 }).catch(() => {});
    await sleep(1000);
    // 进入骑行
    await page.click('#btn-start'); await sleep(500);
    await page.keyboard.down('KeyW'); await sleep(800); await page.keyboard.up('KeyW');
    const ride = await page.evaluate(IN_PAGE);
    // 拍照模式：HUD 隐藏 + 焦点落点
    await page.click('#btn-photo'); await sleep(400);
    const photo = await page.evaluate(() => {
      const hud = document.getElementById('hud');
      const cs = hud ? getComputedStyle(hud) : null;
      const photoUi = document.getElementById('photo-ui');
      const active = document.activeElement;
      return {
        hudHidden: cs ? cs.visibility === 'hidden' || cs.display === 'none' : null,
        hudPointer: cs ? cs.pointerEvents : null,
        photoUiHidden: photoUi.classList.contains('hidden'),
        photoUiAriaHidden: photoUi.getAttribute('aria-hidden'),
        active: active && active !== document.body ? { id: active.id, tag: active.tagName.toLowerCase(), label: (active.textContent || '').trim().slice(0, 20) } : null,
        photoBarVisible: !document.getElementById('photo-bar').classList.contains('hidden'),
        touchActionsHidden: document.getElementById('touch-actions').offsetParent === null
      };
    });
    await page.click('#btn-photo-exit'); await sleep(300);
    // 触发路遇事件（直接调内部 API），核对 dialog inert/aria/焦点
    await page.evaluate(() => window.__city.triggerEncounter());
    const modal = await page.evaluate(() => {
      const el = document.getElementById('city-event');
      const active = document.activeElement;
      return { hidden: el.classList.contains('hidden'), inert: !!el.inert, ariaHidden: el.getAttribute('aria-hidden'), role: el.getAttribute('role'), ariaModal: el.getAttribute('aria-modal'), labelledBy: el.getAttribute('aria-labelledby'), active: active && active !== document.body ? { id: active.id, label: (active.textContent || '').trim().slice(0, 20) } : null };
    });
    result.viewports[vp.key] = { ride, photo, modal, errs };
    await page.screenshot({ path: path.join(OUT, 'shots', `retest4-city-${vp.key}.png`) });
    await ctx.close();
  }

  fs.writeFileSync(path.join(OUT, 'retest4-result.json'), JSON.stringify(result, null, 1));
  await browser.close(); server.close();
  console.log('[done] viewports', Object.keys(result.viewports).join(','));
})().catch(e => { console.error(e); process.exit(1); });
