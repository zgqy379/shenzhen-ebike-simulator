// 迭代1 复测探针：不改游戏代码，只做 DOM/CSS/交互状态/热区/可达性度量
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
    const cs = getComputedStyle(el);
    return cs.display !== 'none' && cs.visibility !== 'hidden' && el.offsetParent !== null;
  });
  const controls = focusable.map(el => {
    const label = (el.textContent || '').trim() || el.getAttribute('aria-label') || el.title || '';
    return { tag: el.tagName.toLowerCase(), id: el.id, cls: String(el.className).slice(0, 26), name: label.slice(0, 34), rect: r(el), fs: +parseFloat(getComputedStyle(el).fontSize).toFixed(1), cr: contrast(el), missingName: !label, ariaLabel: !!el.getAttribute('aria-label'), ariaPressed: el.getAttribute('aria-pressed') };
  });
  let rmCss = false;
  try { for (const ss of document.styleSheets) { for (const rule of ss.cssRules) { if (rule.media && /prefers-reduced-motion/.test(rule.media.mediaText)) rmCss = true; } } } catch (e) {}
  const hud = document.getElementById('hud');
  const hudCs = hud ? getComputedStyle(hud) : null;
  const containers = {};
  for (const id of ['hud', 'start-screen', 'pause-screen', 'result-screen', 'confirm-screen', 'event-banner', 'touch-ui', 'top-actions', 'route-card', 'mini-card', 'speed-cluster', 'joy-zone', 'btn-throttle', 'btn-brake', 'btn-horn', 'pad-left', 'pad-right']) {
    const el = document.getElementById(id); if (!el) continue; const b = el.getBoundingClientRect(); const cs = getComputedStyle(el);
    containers[id] = { shown: cs.display !== 'none' && cs.visibility !== 'hidden' && b.width > 0.5, rect: r(el), pe: cs.pointerEvents, vis: cs.visibility };
  }
  const meta = document.querySelector('meta[name=viewport]');
  return {
    viewport: { w: innerWidth, h: innerHeight, dpr: devicePixelRatio },
    body: document.body.className,
    doc: { sw: document.documentElement.scrollWidth, cw: document.documentElement.clientWidth, sh: document.documentElement.scrollHeight, ch: document.documentElement.clientHeight },
    controls, containers,
    ariaCount: document.querySelectorAll('[aria-label],[aria-pressed],[role],[aria-current],[aria-hidden]').length,
    dialogs: [...document.querySelectorAll('[role=dialog]')].map(d => ({ id: d.id, modal: d.getAttribute('aria-modal'), labelled: !!d.getAttribute('aria-labelledby') })),
    rmCss,
    viewportContent: meta ? meta.content : '',
    hudHiddenByOverlay: hudCs ? (hudCs.visibility === 'hidden' || hudCs.pointerEvents === 'none') : null
  };
};

async function tabTrace(page, n = 12) {
  const seq = [];
  for (let i = 0; i < n; i++) {
    await page.keyboard.press('Tab');
    const a = await page.evaluate(() => {
      const el = document.activeElement;
      if (!el || el === document.body) return { tag: 'body', name: '', id: '' };
      return { tag: el.tagName.toLowerCase(), id: el.id, name: (el.textContent || '').trim().slice(0, 24) };
    });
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
      const start = await page.evaluate(IN_PAGE);
      const tabs = await tabTrace(page, 12);
      start.tabTrace = tabs;
      // 骑行态度量
      let ride = null;
      try {
        if (pk === 'classic') { await page.keyboard.down('KeyW'); await sleep(1300); }
        else { await page.evaluate(() => { if (window.__city && window.__city.teleport) window.__city.teleport(1200, 6.9); }); await sleep(1000); }
        ride = await page.evaluate(IN_PAGE);
      } catch (e) { ride = { error: String(e) }; }
      result.viewports[vp.key][pk] = { start, ride, errs };
      console.log(`[vp] ${vp.key} ${pk} startControls=${start.controls.length} aria=${start.ariaCount} rmCss=${start.rmCss} doc=${JSON.stringify(start.doc)}`);
      await ctx.close();
    }
  }

  // ---- 流程复测：经典键盘链路；城市暂停/确认 ----
  const kctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const kp = await kctx.newPage();
  await kp.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217`, { waitUntil: 'load', timeout: 90000 });
  await kp.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(() => {});
  await sleep(1000);
  const kbStart = await kp.evaluate(() => ({ startVisible: !document.getElementById('start-screen').classList.contains('hidden'), focusable: [...document.querySelectorAll('button,a,input')].filter(e => e.offsetParent !== null).map(e => (e.textContent || '').trim().slice(0, 20)) }));
  const kbTabs = await tabTrace(kp, 14);
  // 焦点落在开始按钮后按 Enter
  await kp.evaluate(() => document.getElementById('btn-start').focus());
  await kp.keyboard.press('Enter'); await sleep(500);
  const afterEnter = await kp.evaluate(() => window.__play.getState().phase);
  // 事件 → 数字键 → 暂停 → 继续
  await kp.keyboard.down('KeyW'); await sleep(1200); await kp.keyboard.up('KeyW');
  await kp.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.triggerEvent('T03'); });
  await sleep(600);
  const evVisible = await kp.evaluate(() => !document.getElementById('event-banner').classList.contains('hidden'));
  await kp.keyboard.press('Digit1'); await sleep(600);
  await kp.keyboard.press('Escape'); await sleep(400);
  const pauseVisible = await kp.evaluate(() => !document.getElementById('pause-screen').classList.contains('hidden'));
  await kp.keyboard.press('Escape'); await sleep(400);
  result.flows.classicKeyboard = { kbStart, kbTabs, afterEnter, evVisible, pauseVisible };

  // 城市：开始 → 点暂停 → 面板 → 继续 → 退出 → 确认
  for (const vp of VPS) {
    const cctx = await browser.newContext({ viewport: vp.viewport, isMobile: vp.isMobile, hasTouch: vp.hasTouch, deviceScaleFactor: vp.dpr });
    const cp = await cctx.newPage();
    await cp.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&touch=1`, { waitUntil: 'load', timeout: 90000 });
    await cp.waitForFunction(() => window.__city && (window.__city.ready || window.__city.error), null, { timeout: 120000 }).catch(() => {});
    await sleep(1000);
    await cp.click('#btn-start'); await sleep(500);
    const ride = await cp.evaluate(IN_PAGE);
    await cp.click('#btn-pause'); await sleep(400);
    const pause = await cp.evaluate(() => ({ visible: !document.getElementById('pause-screen').classList.contains('hidden'), buttons: [...document.querySelectorAll('#pause-screen button')].map(b => (b.textContent || '').trim().slice(0, 16)) }));
    await cp.click('#btn-resume'); await sleep(300);
    await cp.click('#btn-exit'); await sleep(300);
    const confirm = await cp.evaluate(() => ({ visible: !document.getElementById('confirm-screen').classList.contains('hidden'), buttons: [...document.querySelectorAll('#confirm-screen button')].map(b => (b.textContent || '').trim().slice(0, 16)) }));
    // 结算面板尺寸
    await cp.evaluate(() => window.__city.finish()); await sleep(800);
    const resultPanel = await cp.evaluate(() => {
      const panel = document.querySelector('#result-screen .panel');
      const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#result-screen button, #result-screen a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 18), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return { panel: { x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height), sh: panel.scrollHeight }, vh: innerHeight, btns };
    });
    result.flows[`city-${vp.key}`] = { ride, pause, confirm, resultPanel };
    await cctx.close();
  }

  // ---- 离线体积 ----
  const core = JSON.parse(fs.readFileSync(path.join(REPO_ROOT, 'web/play/precache-manifest.json'), 'utf8'));
  const assets = JSON.parse(fs.readFileSync(path.join(REPO_ROOT, 'web/play/precache-manifest-assets.json'), 'utf8'));
  const base = path.join(REPO_ROOT, 'web/play');
  const sum = (list) => { let t = 0, miss = 0; const rows = list.map(u => { let size = 0; try { size = fs.statSync(path.resolve(base, u)).size; } catch (e) { miss++; } t += size; return { u, size }; }); return { count: list.length, bytes: t, mb: +(t / 1048576).toFixed(2), missing: miss, largest: rows.sort((a, b) => b.size - a.size).slice(0, 10) }; };
  result.offline = { core: sum(core), assets: sum(assets), totalMB: +((sum(core).bytes + sum(assets).bytes) / 1048576).toFixed(2) };

  fs.writeFileSync(path.join(OUT, 'retest-result.json'), JSON.stringify(result, null, 1));
  await browser.close(); server.close();
  console.log('[done] offline core', result.offline.core.mb, 'MB / assets', result.offline.assets.mb, 'MB / total', result.offline.totalMB, 'MB');
})().catch(e => { console.error(e); process.exit(1); });
