// 迭代2 复测探针：核对 M-R-01…07 与首轮部分项；不改游戏代码。输出 retest2-result.json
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
  function r(el) { const b = el.getBoundingClientRect(); return { x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height) }; }
  const focusable = [...document.querySelectorAll('button,a,input,select,textarea,[tabindex]')].filter(el => {
    const cs = getComputedStyle(el); return cs.display !== 'none' && cs.visibility !== 'hidden' && el.offsetParent !== null;
  });
  const controls = focusable.map(el => {
    const label = (el.textContent || '').trim() || el.getAttribute('aria-label') || el.title || '';
    return { tag: el.tagName.toLowerCase(), id: el.id, name: label.slice(0, 30), rect: r(el), fs: +parseFloat(getComputedStyle(el).fontSize).toFixed(1), cr: contrast(el), missingName: !label, ariaLabel: !!el.getAttribute('aria-label'), ariaPressed: el.getAttribute('aria-pressed'), tabIndex: el.tabIndex };
  });
  const chips = [...document.querySelectorAll('.chip')].map(c => ({ name: (c.textContent || '').trim().slice(0, 14), pressed: c.getAttribute('aria-pressed'), active: c.classList.contains('active'), rect: r(c) }));
  const canvas = document.getElementById('scene');
  const canvasInfo = canvas ? { tabindex: canvas.tabIndex, ariaLabel: canvas.getAttribute('aria-label'), role: canvas.getAttribute('role') } : null;
  const overlays = [...document.querySelectorAll('.overlay')].map(o => ({ id: o.id, hidden: o.classList.contains('hidden'), inert: !!o.inert, ariaHidden: o.getAttribute('aria-hidden') }));
  const hint = document.getElementById('rotate-hint');
  const hintInfo = hint ? { display: getComputedStyle(hint).display, text: hint.textContent.trim() } : null;
  const retry = document.getElementById('loader-retry');
  const retryInfo = retry ? { exists: true, minHeight: getComputedStyle(retry).minHeight, display: getComputedStyle(retry).display, rect: r(retry) } : { exists: false };
  const mini = document.getElementById('mini-card');
  const miniInfo = mini ? { rect: r(mini) } : null;
  const startFoot = document.querySelector('.start-foot a');
  const footInfo = startFoot ? { rect: r(startFoot), h: Math.round(startFoot.getBoundingClientRect().height) } : null;
  let rmCss = false;
  try { for (const ss of document.styleSheets) { for (const rule of ss.cssRules) { if (rule.media && /prefers-reduced-motion/.test(rule.media.mediaText)) rmCss = true; } } } catch (e) {}
  const meta = document.querySelector('meta[name=viewport]');
  return {
    viewport: { w: innerWidth, h: innerHeight, dpr: devicePixelRatio },
    body: document.body.className,
    doc: { sw: document.documentElement.scrollWidth, cw: document.documentElement.clientWidth, sh: document.documentElement.scrollHeight, ch: document.documentElement.clientHeight },
    controls, chips, canvasInfo, overlays, hintInfo, retryInfo, miniInfo, footInfo,
    ariaCount: document.querySelectorAll('[aria-label],[aria-pressed],[role],[aria-current],[aria-hidden]').length,
    rmCss, viewportContent: meta ? meta.content : ''
  };
};

async function tabTrace(page, n = 12) {
  const seq = [];
  for (let i = 0; i < n; i++) {
    await page.keyboard.press('Tab');
    const a = await page.evaluate(() => { const el = document.activeElement; if (!el || el === document.body) return { tag: 'body', id: '' }; return { tag: el.tagName.toLowerCase(), id: el.id, name: (el.textContent || '').trim().slice(0, 20) }; });
    seq.push(a);
  }
  return seq;
}

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const result = { viewports: {}, flows: {}, offline: {} };
  const VPS = [
    { key: 'landscape-844x390', viewport: { width: 844, height: 390 }, isMobile: true, hasTouch: true, dpr: 2 },
    { key: 'portrait-390x844', viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, dpr: 2 }
  ];
  const PAGES = { classic: `/web/play/index.html?nosw=1&seed=20261217&touch=1`, city: `/web/play/city.html?nosw=1&touch=1` };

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
      const start = await page.evaluate(IN_PAGE);
      start.tabTrace = await tabTrace(page, 12);
      const rmState = await page.evaluate(() => { try { const s = window.__play ? window.__play.getState() : window.__city.getState(); return { reducedMotion: s.reducedMotion, phase: s.phase, paused: s.paused }; } catch (e) { return { err: String(e) }; } });
      result.viewports[vp.key][pk] = { start, rmState, errs };
      console.log(`[vp] ${vp.key} ${pk} controls=${start.controls.length} chips=${start.chips.length} aria=${start.ariaCount} rmCss=${start.rmCss} doc=${JSON.stringify(start.doc)}`);
      await ctx.close();
    }
  }

  // 流程：经典 开始→事件→暂停面板→结算；城市 开始→暂停→确认→结算
  for (const vp of VPS) {
    // 经典
    const cctx = await browser.newContext({ viewport: vp.viewport, isMobile: vp.isMobile, hasTouch: vp.hasTouch, deviceScaleFactor: vp.dpr });
    const cp = await cctx.newPage();
    await cp.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&touch=1`, { waitUntil: 'load', timeout: 90000 });
    await cp.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(() => {});
    await sleep(1000);
    await cp.click('#btn-start'); await sleep(500);
    await cp.keyboard.down('KeyW'); await sleep(1200); await cp.keyboard.up('KeyW');
    await cp.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.triggerEvent('T03'); });
    await sleep(600);
    const ev = await cp.evaluate(() => ({ visible: !document.getElementById('event-banner').classList.contains('hidden'), banner: (() => { const b = document.getElementById('event-banner').getBoundingClientRect(); return { x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height) }; })() }));
    await cp.keyboard.press('Digit1'); await sleep(500);
    await cp.keyboard.press('Escape'); await sleep(400);
    const pause = await cp.evaluate(() => {
      const scr = document.getElementById('pause-screen'); const panel = scr.querySelector('.panel'); const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#pause-screen button')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 16), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return { visible: !scr.classList.contains('hidden'), panel: { y: Math.round(r.y), h: Math.round(r.height), sh: panel.scrollHeight }, vh: innerHeight, btns };
    });
    await cp.keyboard.press('Escape'); await sleep(300);
    await cp.evaluate(() => window.__play.finish()); await sleep(1000);
    const resultPanel = await cp.evaluate(() => {
      const scr = document.getElementById('result-screen'); const panel = scr.querySelector('.panel'); const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#result-screen button, #result-screen a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 16), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return { visible: !scr.classList.contains('hidden'), panel: { y: Math.round(r.y), h: Math.round(r.height), sh: panel.scrollHeight }, vh: innerHeight, btns };
    });
    result.flows[`classic-${vp.key}`] = { ev, pause, result: resultPanel };
    await cp.screenshot({ path: path.join(OUT, 'shots', `retest2-classic-${vp.key}.png`) });
    await cctx.close();

    // 城市
    const uctx = await browser.newContext({ viewport: vp.viewport, isMobile: vp.isMobile, hasTouch: vp.hasTouch, deviceScaleFactor: vp.dpr });
    const up = await uctx.newPage();
    await up.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&touch=1`, { waitUntil: 'load', timeout: 90000 });
    await up.waitForFunction(() => window.__city && (window.__city.ready || window.__city.error), null, { timeout: 120000 }).catch(() => {});
    await sleep(1000);
    await up.click('#btn-start'); await sleep(500);
    await up.click('#btn-pause'); await sleep(400);
    const cityPause = await up.evaluate(() => ({ visible: !document.getElementById('pause-screen').classList.contains('hidden'), buttons: [...document.querySelectorAll('#pause-screen button')].map(b => (b.textContent || '').trim().slice(0, 16)) }));
    await up.click('#btn-resume'); await sleep(300);
    await up.click('#btn-exit'); await sleep(300);
    const confirm = await up.evaluate(() => ({ visible: !document.getElementById('confirm-screen').classList.contains('hidden'), buttons: [...document.querySelectorAll('#confirm-screen button')].map(b => (b.textContent || '').trim().slice(0, 16)) }));
    await up.evaluate(() => window.__city.finish()); await sleep(800);
    const cityResult = await up.evaluate(() => {
      const scr = document.getElementById('result-screen'); const panel = scr.querySelector('.panel'); const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#result-screen button, #result-screen a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 16), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return { visible: !scr.classList.contains('hidden'), panel: { y: Math.round(r.y), h: Math.round(r.height), sh: panel.scrollHeight }, vh: innerHeight, btns };
    });
    result.flows[`city-${vp.key}`] = { cityPause, confirm, cityResult };
    await up.screenshot({ path: path.join(OUT, 'shots', `retest2-city-${vp.key}.png`) });
    await uctx.close();
  }

  // 离线体积复核
  const core = JSON.parse(fs.readFileSync(path.join(REPO_ROOT, 'web/play/precache-manifest.json'), 'utf8'));
  const assets = JSON.parse(fs.readFileSync(path.join(REPO_ROOT, 'web/play/precache-manifest-assets.json'), 'utf8'));
  const base = path.join(REPO_ROOT, 'web/play');
  const sum = (list) => { let t = 0, miss = 0; for (const u of list) { try { t += fs.statSync(path.resolve(base, u)).size; } catch (e) { miss++; } } return { count: list.length, mb: +(t / 1048576).toFixed(2), missing: miss }; };
  result.offline = { core: sum(core), assets: sum(assets), totalMB: +((sum(core).mb + sum(assets).mb)).toFixed(2) };

  fs.writeFileSync(path.join(OUT, 'retest2-result.json'), JSON.stringify(result, null, 1));
  await browser.close(); server.close();
  console.log('[done] offline core', result.offline.core.mb, 'assets', result.offline.assets.mb, 'total', result.offline.totalMB);
})().catch(e => { console.error(e); process.exit(1); });
