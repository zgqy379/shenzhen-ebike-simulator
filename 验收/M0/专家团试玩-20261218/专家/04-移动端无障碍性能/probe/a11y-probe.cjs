// 专家 04 · 移动端/无障碍/性能 轻量探针（只读，不改游戏代码）
// 度量：两视口滚动高度、热区尺寸与无名控件、aria 数量、reduced-motion 支持、
// Tab 焦点可达性、键盘流程、结算面板适配、离线预缓存体积。不做 FPS/加载排名。
const { chromium } = require('E:/深圳电鸡模拟器/web/checks/node_modules/playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('E:/深圳电鸡模拟器/web/checks/static-server.cjs');

const OUT = path.join(__dirname, '..');
const SHOT = path.join(OUT, 'shots');
fs.mkdirSync(SHOT, { recursive: true });

const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';

const IN_PAGE = () => {
  function parseColor(s) { const m = String(s || '').match(/rgba?\(([^)]+)\)/); if (!m) return null; const p = m[1].split(',').map(Number); return { r: p[0] || 0, g: p[1] || 0, b: p[2] || 0, a: p.length > 3 ? p[3] : 1 }; }
  function lum(c) { const f = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c.r) + 0.7152 * f(c.g) + 0.0722 * f(c.b); }
  function effBg(el) { const layers = []; let n = el; while (n && n.nodeType === 1) { const c = parseColor(getComputedStyle(n).backgroundColor); if (c && c.a > 0.01) { layers.push(c); if (c.a >= 0.85) break; } n = n.parentElement; } let base = { r: 12, g: 11, b: 10, a: 1 }; for (let i = layers.length - 1; i >= 0; i--) { const a = layers[i].a; base = { r: layers[i].r * a + base.r * (1 - a), g: layers[i].g * a + base.g * (1 - a), b: layers[i].b * a + base.b * (1 - a) }; } return base; }
  function contrast(el) { const cs = getComputedStyle(el); const fg = parseColor(cs.color); if (!fg) return null; const bg = effBg(el); const fgc = fg.a < 1 ? { r: fg.r * fg.a + bg.r * (1 - fg.a), g: fg.g * fg.a + bg.g * (1 - fg.a), b: fg.b * fg.a + bg.b * (1 - fg.a) } : fg; const L1 = lum(fgc), L2 = lum(bg); const hi = Math.max(L1, L2), lo = Math.min(L1, L2); return +((hi + 0.05) / (lo + 0.05)).toFixed(2); }
  function r(el) { const b = el.getBoundingClientRect(); return { x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height) }; }
  const focusable = [...document.querySelectorAll('button,a,input,select,textarea,[tabindex]')].filter(el => {
    const cs = getComputedStyle(el);
    return cs.display !== 'none' && cs.visibility !== 'hidden' && el.offsetParent !== null;
  });
  const controls = focusable.map(el => {
    const label = (el.textContent || '').trim() || el.getAttribute('aria-label') || el.title || '';
    return {
      tag: el.tagName.toLowerCase(), id: el.id, cls: String(el.className).slice(0, 30),
      name: label.slice(0, 40), rect: r(el),
      fs: +parseFloat(getComputedStyle(el).fontSize).toFixed(1),
      cr: contrast(el),
      missingName: !label,
      ariaLabel: !!el.getAttribute('aria-label'),
      tabIndex: el.tabIndex
    };
  });
  let rmCss = false;
  try { for (const ss of document.styleSheets) { for (const rule of ss.cssRules) { if (rule.media && /prefers-reduced-motion/.test(rule.media.mediaText)) rmCss = true; } } } catch (e) {}
  const containers = {};
  for (const id of ['hud', 'start-screen', 'pause-screen', 'result-screen', 'event-banner', 'touch-ui', 'top-actions', 'route-card', 'mini-card', 'speed-cluster', 'speed-cluster', 'shop-prompt', 'toast']) {
    const el = document.getElementById(id); if (!el) continue; const b = el.getBoundingClientRect(); const cs = getComputedStyle(el);
    containers[id] = { shown: cs.display !== 'none' && cs.visibility !== 'hidden' && b.width > 0.5, rect: r(el) };
  }
  return {
    viewport: { w: innerWidth, h: innerHeight, dpr: devicePixelRatio },
    body: document.body.className,
    doc: { sw: document.documentElement.scrollWidth, cw: document.documentElement.clientWidth, sh: document.documentElement.scrollHeight, ch: document.documentElement.clientHeight },
    controls, containers,
    ariaCount: document.querySelectorAll('[aria-label],[aria-pressed],[role],[aria-current],[aria-hidden]').length,
    rmCss,
    rmMatch: window.matchMedia('(prefers-reduced-motion: reduce)').matches,
    hasMetaViewport: !!document.querySelector('meta[name=viewport]'),
    viewportContent: (document.querySelector('meta[name=viewport]') || {}).content || ''
  };
};

async function tabTrace(page, n = 12) {
  const seq = [];
  for (let i = 0; i < n; i++) {
    await page.keyboard.press('Tab');
    const a = await page.evaluate(() => {
      const el = document.activeElement;
      if (!el || el === document.body) return { tag: 'body', name: '' };
      return { tag: el.tagName.toLowerCase(), id: el.id, name: (el.textContent || '').trim().slice(0, 30), rect: (() => { const b = el.getBoundingClientRect(); return { x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height) }; })() };
    });
    seq.push(a);
  }
  return seq;
}

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: CHANNEL, headless: true });
  const result = { viewports: {}, flows: {}, offline: {} };

  const VPS = [
    { key: 'landscape-844x390', viewport: { width: 844, height: 390 }, isMobile: true, hasTouch: true, dpr: 2 },
    { key: 'portrait-390x844', viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, dpr: 2 }
  ];
  const PAGES = {
    classic: `/web/play/index.html?nosw=1&seed=20261217&touch=1`,
    city: `/web/play/city.html?nosw=1&touch=1`
  };

  for (const vp of VPS) {
    result.viewports[vp.key] = {};
    for (const [pk, url] of Object.entries(PAGES)) {
      const ctx = await browser.newContext({ viewport: vp.viewport, isMobile: vp.isMobile, hasTouch: vp.hasTouch, deviceScaleFactor: vp.dpr, userAgent: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Mobile Safari/537.36' });
      const page = await ctx.newPage();
      const errs = [];
      page.on('console', m => { if (m.type() === 'error') errs.push(m.text()); });
      await page.goto(`http://127.0.0.1:${port}${url}`, { waitUntil: 'load', timeout: 90000 });
      await page.waitForFunction(() => (window.__play && (window.__play.ready || window.__play.error)) || (window.__city && (window.__city.ready || window.__city.error)), null, { timeout: 120000 }).catch(() => {});
      await sleep(1200);
      const metrics = await page.evaluate(IN_PAGE);
      const tabs = await tabTrace(page, 12);
      metrics.tabTrace = tabs;
      // 骑行态（触屏上下文）：经典按住油门，城市按油门，再采一次 HUD 度量
      try {
        if (pk === 'classic') { await page.keyboard.down('KeyW'); await sleep(1400); }
        else { await page.evaluate(() => { if (window.__city && window.__city.teleport) window.__city.teleport(1200, 6.9); }); await sleep(1000); }
        metrics.ride = await page.evaluate(IN_PAGE);
        await page.screenshot({ path: path.join(SHOT, `${pk}-${vp.key}-ride.png`) });
      } catch (e) { metrics.rideError = String(e); }
      result.viewports[vp.key][pk] = metrics;
      console.log(`[vp] ${vp.key} ${pk} controls=${metrics.controls.length} aria=${metrics.ariaCount} rmCss=${metrics.rmCss} doc=${JSON.stringify(metrics.doc)} errs=${errs.length}`);
      await ctx.close();
    }
  }

  // ---------- 键盘流程（桌面上下文，纯键盘可达性） ----------
  const kctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const kp = await kctx.newPage();
  const kErr = [];
  kp.on('console', m => { if (m.type() === 'error') kErr.push(m.text()); });
  await kp.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217`, { waitUntil: 'load', timeout: 90000 });
  await kp.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(() => {});
  await sleep(1000);
  const kStart = await kp.evaluate(() => ({ startVisible: !document.getElementById('start-screen').classList.contains('hidden'), focusable: [...document.querySelectorAll('button,a,input')].filter(e => e.offsetParent !== null).map(e => (e.textContent || '').trim().slice(0, 24)) }));
  const kTabs = await tabTrace(kp, 16);
  // 用回车/空格能否触发开始按钮（焦点在 body 时）
  await kp.keyboard.press('Enter'); await sleep(300);
  const afterEnter = await kp.evaluate(() => window.__play.getState().phase);
  // 点击进入后走完整流程（脚本点击，验证事件/暂停/结算链路存在）
  await kp.click('#btn-start'); await sleep(600);
  await kp.keyboard.down('KeyW'); await sleep(1400); await kp.keyboard.up('KeyW');
  await kp.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.triggerEvent('T03'); });
  await sleep(700);
  const evVisible = await kp.evaluate(() => !document.getElementById('event-banner').classList.contains('hidden'));
  await kp.keyboard.press('Digit1'); await sleep(700);
  await kp.keyboard.press('Escape'); await sleep(500);
  const pauseVisible = await kp.evaluate(() => !document.getElementById('pause-screen').classList.contains('hidden'));
  await kp.keyboard.press('Escape'); await sleep(400);
  await kp.evaluate(() => window.__play.finish()); await sleep(900);
  const resultVisible = await kp.evaluate(() => !document.getElementById('result-screen').classList.contains('hidden'));
  await kp.click('#btn-again'); await sleep(600);
  const afterAgain = await kp.evaluate(() => window.__play.getState().phase);
  result.flows.classicKeyboard = { kStart, kTabs, afterEnter, evVisible, pauseVisible, resultVisible, afterAgain, kErr };

  // 城市模式：结算面板在两视口的适配
  for (const vp of VPS) {
    const cctx = await browser.newContext({ viewport: vp.viewport, isMobile: vp.isMobile, hasTouch: vp.hasTouch, deviceScaleFactor: vp.dpr });
    const cp = await cctx.newPage();
    await cp.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&touch=1`, { waitUntil: 'load', timeout: 90000 });
    await cp.waitForFunction(() => window.__city && (window.__city.ready || window.__city.error), null, { timeout: 120000 }).catch(() => {});
    await sleep(1000);
    await cp.click('#btn-start'); await sleep(500);
    await cp.evaluate(() => window.__city.finish()); await sleep(900);
    const res = await cp.evaluate(() => {
      const panel = document.querySelector('#result-screen .panel');
      const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#result-screen button, #result-screen a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 20), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return { panel: { x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height) }, vh: innerHeight, vw: innerWidth, btns, doc: { sh: document.documentElement.scrollHeight, ch: document.documentElement.clientHeight } };
    });
    await cp.screenshot({ path: path.join(SHOT, `city-result-${vp.key}.png`) });
    result.flows[`cityResult-${vp.key}`] = res;
    await cctx.close();
  }

  // ---------- 离线预缓存体积 ----------
  const manifest = JSON.parse(fs.readFileSync(path.join(REPO_ROOT, 'web/play/precache-manifest.json'), 'utf8'));
  const base = path.join(REPO_ROOT, 'web', 'play');
  let total = 0, missing = [];
  const perFile = manifest.map(u => {
    const abs = path.resolve(base, u);
    let size = 0;
    try { size = fs.statSync(abs).size; } catch (e) { missing.push(u); }
    total += size;
    return { u, size };
  }).sort((a, b) => b.size - a.size);
  result.offline = { count: manifest.length, totalBytes: total, totalMB: +(total / 1048576).toFixed(2), missing, largest: perFile.slice(0, 12) };

  fs.writeFileSync(path.join(OUT, 'probe-result.json'), JSON.stringify(result, null, 1));
  await browser.close(); server.close();
  console.log('[done] offline', result.offline.count, result.offline.totalMB, 'MB; missing', missing.length);
})().catch(e => { console.error(e); process.exit(1); });
