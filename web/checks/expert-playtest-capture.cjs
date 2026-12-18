// 专家团试玩 · 共享取证脚本（仅取证与度量，不改游戏逻辑）
//
//   node web/checks/expert-playtest-capture.cjs
// 产物：验收/M0/专家团试玩-20261218/采集/
//   classic/*.png  经典五段章节（桌面 1440×810 + 触屏 844×390）
//   city/*.png     真实地图模式（桌面 1440×810 + 触屏 844×390）
//   ui/*.json      每张截图时刻的 UI 度量（字号/对比度/点击热区/重叠/滚动溢出/可见文本）
//   playtest-metrics.json  汇总（加载耗时、FPS、控制台错误、状态值）
//
// 用法：node web/checks/expert-playtest-capture.cjs [--only=classic|city]
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const ONLY = (process.argv.find(a => a.startsWith('--only=')) || '').split('=')[1] || '';
let SHARED = null;
const OUT = path.join(REPO_ROOT, '验收', 'M0', '专家团试玩-20261218', '采集');
const DIR = { classic: path.join(OUT, 'classic'), city: path.join(OUT, 'city'), ui: path.join(OUT, 'ui') };
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

function ensureDirs() { for (const d of [DIR.classic, DIR.city, DIR.ui]) fs.mkdirSync(d, { recursive: true }); }

// 页面内度量：可见文本元素、交互热区、重叠、溢出、对比度（近似）
const IN_PAGE_METRICS = () => {
  function parseColor(s) {
    const m = String(s || '').match(/rgba?\(([^)]+)\)/);
    if (!m) return null;
    const p = m[1].split(',').map(Number);
    return { r: p[0] || 0, g: p[1] || 0, b: p[2] || 0, a: p.length > 3 ? p[3] : 1 };
  }
  function lum(c) {
    const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
    return 0.2126 * f(c.r) + 0.7152 * f(c.g) + 0.0722 * f(c.b);
  }
  function blend(top, bottom) {
    const a = top.a;
    return { r: top.r * a + bottom.r * (1 - a), g: top.g * a + bottom.g * (1 - a), b: top.b * a + bottom.b * (1 - a), a: 1 };
  }
  function effBg(el) {
    const layers = [];
    let n = el;
    while (n && n.nodeType === 1) {
      const c = parseColor(getComputedStyle(n).backgroundColor);
      if (c && c.a > 0.01) { layers.push(c); if (c.a >= 0.85) break; }
      n = n.parentElement;
    }
    let base = { r: 12, g: 11, b: 10, a: 1 };
    for (let i = layers.length - 1; i >= 0; i--) base = blend(layers[i], base);
    return base;
  }
  function contrast(el) {
    const cs = getComputedStyle(el);
    const fg = parseColor(cs.color);
    if (!fg) return null;
    const bg = effBg(el);
    const fgc = fg.a < 1 ? blend(fg, bg) : fg;
    const L1 = lum(fgc), L2 = lum(bg);
    const hi = Math.max(L1, L2), lo = Math.min(L1, L2);
    return +((hi + 0.05) / (lo + 0.05)).toFixed(2);
  }
  function r(el) { const b = el.getBoundingClientRect(); return { x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height) }; }
  function shown(el) {
    const cs = getComputedStyle(el);
    if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity) === 0) return false;
    const b = el.getBoundingClientRect();
    return b.width > 0.5 && b.height > 0.5;
  }
  function path(el) {
    let p = el.tagName.toLowerCase();
    if (el.id) p += '#' + el.id;
    if (el.classList.length) p += '.' + [...el.classList].slice(0, 2).join('.');
    return p;
  }
  function ownText(el) {
    let t = '';
    for (const n of el.childNodes) if (n.nodeType === 3) t += n.nodeValue;
    return t.replace(/\s+/g, ' ').trim();
  }
  const all = [...document.querySelectorAll('body *')].filter(shown);
  const textEls = [];
  const seenText = new Set();
  for (const el of all) {
    const tag = el.tagName.toLowerCase();
    if (['script', 'style', 'canvas', 'svg', 'path'].includes(tag)) continue;
    const t = ownText(el);
    if (!t) continue;
    const cs = getComputedStyle(el);
    const rct = r(el);
    const item = {
      sel: path(el), text: t.slice(0, 90), rect: rct,
      fs: +parseFloat(cs.fontSize).toFixed(1), fw: cs.fontWeight, color: cs.color,
      contrast: contrast(el), letterSpacing: cs.letterSpacing,
      overflowX: el.scrollWidth > el.clientWidth + 1 && cs.overflow !== 'visible',
      whiteSpace: cs.whiteSpace
    };
    const key = item.sel + '|' + item.text + '|' + rct.x + ',' + rct.y;
    if (!seenText.has(key)) { seenText.add(key); textEls.push(item); }
  }
  const interactive = [];
  for (const el of all) {
    const tag = el.tagName.toLowerCase();
    const isBtn = tag === 'button' || tag === 'a' || tag === 'input' || el.getAttribute('role') === 'button' || el.hasAttribute('tabindex') && el.matches('canvas,input');
    if (!isBtn) continue;
    const cs = getComputedStyle(el);
    if (cs.pointerEvents === 'none') continue;
    const rct = r(el);
    interactive.push({
      sel: path(el), text: (el.textContent || el.value || el.getAttribute('aria-label') || '').replace(/\s+/g, ' ').trim().slice(0, 60) || el.getAttribute('title') || '',
      rect: rct, fs: +parseFloat(cs.fontSize).toFixed(1), contrast: contrast(el),
      disabled: !!el.disabled, href: el.getAttribute('href') || undefined, title: el.getAttribute('title') || undefined
    });
  }
  // 关键界面容器同时可见性 / 重叠
  const containers = ['hud', 'start-screen', 'pause-screen', 'result-screen', 'event-banner', 'photo-ui', 'touch-ui', 'loader', 'shop-prompt', 'toast', 'top-actions', 'route-card', 'mini-card', 'speed-cluster', 'hint-bar'];
  const vis = {};
  for (const id of containers) {
    const el = document.getElementById(id);
    if (!el) continue;
    const cs = getComputedStyle(el);
    const b = el.getBoundingClientRect();
    vis[id] = { shown: shown(el), display: cs.display, opacity: cs.opacity, pointerEvents: cs.pointerEvents, rect: r(el), text: id.endsWith('screen') ? (el.innerText || '').replace(/\n{2,}/g, '\n').trim().slice(0, 1800) : undefined };
  }
  const overlapPairs = [];
  const ids = Object.keys(vis).filter(k => vis[k].shown && !['toast', 'loader', 'shop-prompt'].includes(k));
  for (let i = 0; i < ids.length; i++) for (let j = i + 1; j < ids.length; j++) {
    const a = vis[ids[i]].rect, b = vis[ids[j]].rect;
    const ix = Math.max(0, Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x));
    const iy = Math.max(0, Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y));
    if (ix * iy > 400) overlapPairs.push({ a: ids[i], b: ids[j], area: ix * iy });
  }
  // 子元素重叠（HUD 内部 / top-actions 与其它）
  const pairEls = [];
  for (const id of ['hud', 'top-actions', 'touch-ui', 'photo-ui']) {
    const c = document.getElementById(id);
    if (!c || !shown(c)) continue;
    for (const ch of c.querySelectorAll(':scope > *, :scope > * > button, :scope > button')) if (shown(ch)) pairEls.push(ch);
  }
  const subOverlaps = [];
  for (let i = 0; i < pairEls.length; i++) for (let j = i + 1; j < pairEls.length; j++) {
    const A = pairEls[i], B = pairEls[j];
    if (A.contains(B) || B.contains(A)) continue;
    const a = r(A), b = r(B);
    const ix = Math.max(0, Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x));
    const iy = Math.max(0, Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y));
    if (ix * iy > 200) subOverlaps.push({ a: path(A) + ':' + ownText(A).slice(0, 16), b: path(B) + ':' + ownText(B).slice(0, 16), area: ix * iy });
  }
  const smallTargets = interactive.filter(t => t.rect.w < 40 || t.rect.h < 40).map(t => ({ sel: t.sel, text: t.text, rect: t.rect }));
  const lowContrast = textEls.filter(t => t.contrast !== null && t.contrast < 3.0 && t.fs < 18).map(t => ({ sel: t.sel, text: t.text, fs: t.fs, contrast: t.contrast, color: t.color }));
  return {
    at: new Date().toISOString(),
    viewport: { w: innerWidth, h: innerHeight, dpr: devicePixelRatio },
    bodyClasses: document.body.className,
    doc: { sw: document.documentElement.scrollWidth, cw: document.documentElement.clientWidth, sh: document.documentElement.scrollHeight, ch: document.documentElement.clientHeight },
    containers: vis, overlapPairs, subOverlaps,
    textCount: textEls.length, textEls, interactive, smallTargets, lowContrast
  };
};

async function main() {
  ensureDirs();
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: CHANNEL, headless: true });
  const summary = { ranAt: new Date().toISOString(), steps: [], shots: [], ui: [], errors: [], metrics: {} };
  SHARED = summary;
  const pushErr = (where, e) => { const m = `${where}: ${e && e.message ? e.message : e}`; summary.errors.push(m); console.log('[ERR] ' + m); };

  let uiSeq = 0;
  async function capture(page, group, file, label, opts = {}) {
    if (opts.lite) await page.evaluate(() => { if (window.__play && window.__play.renderNow) window.__play.renderNow(); if (window.__city && window.__city.renderNow) window.__city.renderNow(); });
    const p = path.join(group === 'city' ? DIR.city : DIR.classic, file);
    await page.screenshot({ path: p });
    summary.shots.push({ group, file, label });
    console.log('[shot] ' + group + '/' + file);
    try {
      const ui = await page.evaluate(IN_PAGE_METRICS);
      uiSeq++;
      ui.id = `${group}-${file.replace(/\.png$/, '')}`;
      ui.label = label;
      fs.writeFileSync(path.join(DIR.ui, `${ui.id}.json`), JSON.stringify(ui, null, 1));
      summary.ui.push({ id: ui.id, label, textCount: ui.textCount, smallTargets: ui.smallTargets.length, lowContrast: ui.lowContrast.length, overlapPairs: ui.overlapPairs, subOverlaps: ui.subOverlaps, doc: ui.doc, viewport: ui.viewport });
    } catch (e) { pushErr('ui:' + file, e); }
  }
  async function diag(page, name) {
    try {
      const info = await page.evaluate(() => {
        const r = { title: document.title, bodyClass: document.body.className };
        if (window.__play && window.__play.ready) {
          r.state = window.__play.getState && (() => { const s = window.__play.getState(); delete s.eventsLog; return { phase: s.phase, z: s.z, x: s.x, speed: s.speed, battery: s.battery, status: s.status, wallet: s.wallet, clockSec: s.clockSec, section: s.section, pushing: s.pushing, weather: s.weather }; })();
          try { r.hud = window.__play.getHud(); } catch (e) {}
          try { r.stats = window.__play.stats && window.__play.stats(); } catch (e) {}
          try { r.config = window.__play.getConfig && (() => { const c = window.__play.getConfig(); return { values: c.values, errors: c.errors }; })(); } catch (e) {}
        }
        if (window.__city && window.__city.ready) {
          r.cityState = window.__city.getState();
          r.cityStats = window.__city.stats();
          r.cityHud = window.__city.getHud();
          r.cityInfo = window.__city.cityInfo();
        }
        return r;
      });
      summary.metrics[name] = info;
    } catch (e) { pushErr('diag:' + name, e); }
  }

  try {
    if (ONLY !== 'city') await classic(browser, port, capture, diag, pushErr);
    if (ONLY !== 'classic') await city(browser, port, capture, diag, pushErr);
  } catch (e) { pushErr('main', e); }
  try { await browser.close(); } catch (e) {}
  try { server.close(); } catch (e) {}
  fs.writeFileSync(path.join(OUT, 'playtest-metrics.json'), JSON.stringify(summary, null, 1));
  console.log(`[done] shots=${summary.shots.length} ui=${summary.ui.length} errors=${summary.errors.length}`);
}

async function classic(browser, port, capture, diag, pushErr) {
  const base = `http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217`;
  console.log('\n=== 经典五段章节 · 桌面 1440×810 ===');
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  const errs = { console: [], page: [], failed: [], external: [] };
  page.on('console', m => { if (m.type() === 'error') errs.console.push(m.text()); });
  page.on('pageerror', e => errs.page.push(e.message));
  page.on('response', r => { if (r.status() >= 400) errs.failed.push(`${r.status()} ${r.url()}`); });
  page.on('request', r => { try { const u = new URL(r.url()); if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') errs.external.push(r.url()); } catch (e) {} });
  try {
    const t0 = Date.now();
    await page.goto(base, { waitUntil: 'load', timeout: 90000 });
    await page.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(e => pushErr('classic wait', e));
    await sleep(1200);
    await diag(page, 'classic-desktop-ready');
    console.log('classic load ms', Date.now() - t0);
    await capture(page, 'classic', 'A01-开始界面-桌面.png', '经典五段 · 开始界面（夏·白天·晴，1440×810）');
    await page.click('#btn-start').catch(e => pushErr('classic click start', e));
    await sleep(600);
    await page.keyboard.down('KeyW'); await sleep(1600);
    await capture(page, 'classic', 'A02-骑行-加速中-夏白天晴.png', '经典五段 · 起步骑行中（按住 W 约 1.6 s）');
    await sleep(1400); await page.keyboard.up('KeyW');
    await diag(page, 'classic-riding');
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.triggerEvent('T03'); }).catch(e => pushErr('classic trigger', e));
    await sleep(700);
    await capture(page, 'classic', 'A03-事件卡-逆行电鸡.png', '经典五段 · 事件卡（T03 逆行电动车）');
    await page.keyboard.press('Digit1').catch(e => pushErr('classic choose', e));
    await sleep(900);
    await capture(page, 'classic', 'A04-事件结果-选择后.png', '经典五段 · 选择第 1 项后的反馈');
    await page.evaluate(() => window.__play.teleport(-22, -7.0)).catch(e => pushErr('classic teleport shop', e));
    await sleep(600);
    await capture(page, 'classic', 'A05-店铺互动提示.png', '经典五段 · 靠近糖水铺的 E 互动提示');
    await page.keyboard.press('KeyE').catch(e => pushErr('classic shop E', e));
    await sleep(700);
    await capture(page, 'classic', 'A06-店铺选择层.png', '经典五段 · 店铺选择层（来一份 / 只是看看）');
    await page.click('#shop-choices .shop-choice[data-shop-choice="0"]').catch(e => pushErr('classic shop choose', e));
    await sleep(700);
    await capture(page, 'classic', 'A06b-店铺购买后.png', '经典五段 · 购买后 toast 与心态/钱包变化');
    await page.keyboard.press('Escape').catch(e => pushErr('classic esc', e));
    await sleep(700);
    await capture(page, 'classic', 'A07-暂停面板.png', '经典五段 · 暂停面板');
    await page.keyboard.press('Escape').catch(e => pushErr('classic esc2', e));
    await sleep(500);
    await page.keyboard.press('KeyV').catch(e => pushErr('classic V', e));
    await sleep(800);
    await capture(page, 'classic', 'A08-第一人称视角.png', '经典五段 · V 切换第一人称 + 3D 仪表');
    await page.evaluate(() => window.__play.setCamera('chase')).catch(e => pushErr('classic cam chase', e));
    await sleep(500);
    await page.keyboard.press('Tab').catch(e => pushErr('classic tab', e));
    await sleep(800);
    await capture(page, 'classic', 'A09-拍照模式.png', '经典五段 · Tab 拍照模式');
    await page.keyboard.press('Tab').catch(e => pushErr('classic tab2', e));
    await sleep(500);
    await page.evaluate(() => window.__play.setClimate({ season: 'summer', time: 'day', condition: 'clear' })).catch(e => pushErr('classic climate day', e));
    await sleep(300);
    await page.evaluate(() => window.__play.teleport(-560, -7.0)).catch(e => pushErr('classic S4', e));
    await sleep(900);
    await capture(page, 'classic', 'A10-S4步行街-推车.png', '经典五段 · S4 电子市场步行街（推车模式）');
    await page.evaluate(() => window.__play.teleport(-700, -6.85)).catch(e => pushErr('classic S5', e));
    await sleep(900);
    await capture(page, 'classic', 'A11-S5城中村深巷.png', '经典五段 · S5 城中村深巷');
    await page.evaluate(() => window.__play.setClimate({ season: 'summer', time: 'golden', condition: 'clear' })).catch(e => pushErr('classic climate golden', e));
    await sleep(900);
    await page.evaluate(() => window.__play.teleport(-260, -7.0)).catch(e => pushErr('classic S2', e));
    await sleep(900);
    await capture(page, 'classic', 'A12-黄昏-S2商务区辅道.png', '经典五段 · 黄昏（17:20）· S2 商务区辅道（已修正：传送回 S2，不再沿用 S5 位置）');
    await page.evaluate(() => window.__play.setClimate({ season: 'summer', time: 'night', condition: 'storm' })).catch(e => pushErr('classic climate night', e));
    await sleep(900);
    await capture(page, 'classic', 'A13-入夜-暴雨.png', '经典五段 · 入夜 + 暴雨');
    await page.evaluate(() => window.__play.finish()).catch(e => pushErr('classic finish', e));
    await sleep(1200);
    let resultShown = false;
    for (let i = 0; i < 60; i++) { try { if (await page.evaluate(() => !document.getElementById('result-screen').classList.contains('hidden'))) { resultShown = true; break; } } catch (_) {} await sleep(100); }
    if (!resultShown) pushErr('classic result wait', new Error('result-screen still hidden after 6s'));
    await sleep(500);
    await capture(page, 'classic', 'A14-结算界面.png', '经典五段 · 结算界面');
    await diag(page, 'classic-result');
  } catch (e) { pushErr('classic desktop flow', e); }
  summary_errs_push('classic-desktop', errs);
  await ctx.close();

  // ---------- 移动横屏 ----------
  console.log('\n=== 经典五段章节 · 触屏 844×390 ===');
  const mctx = await browser.newContext({ viewport: { width: 844, height: 390 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2, userAgent: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Mobile Safari/537.36' });
  const mp = await mctx.newPage();
  const merrs = { console: [], page: [], failed: [] };
  mp.on('console', m => { if (m.type() === 'error') merrs.console.push(m.text()); });
  mp.on('pageerror', e => merrs.page.push(e.message));
  mp.on('response', r => { if (r.status() >= 400) merrs.failed.push(`${r.status()} ${r.url()}`); });
  try {
    await mp.goto(base + '&touch=1', { waitUntil: 'load', timeout: 90000 });
    await mp.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(e => pushErr('classic mobile wait', e));
    await sleep(1200);
    await capture(mp, 'classic', 'B01-开始界面-移动横屏844x390.png', '经典五段 · 触屏开始界面 844×390');
    await mp.tap('#btn-start').catch(async () => { await mp.click('#btn-start').catch(e => pushErr('mobile start', e)); });
    await sleep(900);
    await capture(mp, 'classic', 'B02-骑行-移动横屏.png', '经典五段 · 触屏骑行 HUD 与虚拟摇杆/踏板');
    await mp.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.triggerEvent('T03'); }).catch(e => pushErr('mobile trigger', e));
    await sleep(700);
    await capture(mp, 'classic', 'B03-事件卡-移动横屏.png', '经典五段 · 触屏事件卡');
    await mp.tap('.ev-choice, #event-choices button, #event-choices .choice').catch(e => pushErr('mobile choice tap', e));
    await sleep(600);
    await mp.tap('#btn-pause').catch(e => pushErr('mobile pause tap', e));
    await sleep(700);
    await capture(mp, 'classic', 'B04-暂停-移动横屏.png', '经典五段 · 触屏暂停面板');
  } catch (e) { pushErr('classic mobile flow', e); }
  summary_errs_push('classic-mobile', merrs);
  await mctx.close();

  // ---------- 竖屏快速检查 ----------
  console.log('\n=== 经典五段章节 · 竖屏 390×844 ===');
  const pctx = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2, userAgent: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Mobile Safari/537.36' });
  const pp = await pctx.newPage();
  try {
    await pp.goto(base + '&touch=1', { waitUntil: 'load', timeout: 90000 });
    await pp.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(e => pushErr('portrait wait', e));
    await sleep(1200);
    await capture(pp, 'classic', 'B05-开始界面-竖屏390x844.png', '经典五段 · 竖屏 390×844 开始界面（横屏为主，仅供检查）');
  } catch (e) { pushErr('portrait flow', e); }
  await pctx.close();

  function summary_errs_push(name, e) {
    SHARED.errors.push(...e.console.map(x => `[${name}] console: ${x}`));
    SHARED.errors.push(...e.page.map(x => `[${name}] pageerror: ${x}`));
    if (e.failed && e.failed.length) SHARED.errors.push(...e.failed.map(x => `[${name}] http: ${x}`));
    if (e.external && e.external.length) SHARED.errors.push(...e.external.map(x => `[${name}] external: ${x}`));
  }
}

async function city(browser, port, capture, diag, pushErr) {
  const base = `http://127.0.0.1:${port}/web/play/city.html?nosw=1`;
  console.log('\n=== 真实地图模式 · 桌面 1440×810 ===');
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  const errs = { console: [], page: [], failed: [], external: [] };
  page.on('console', m => { if (m.type() === 'error') errs.console.push(m.text()); });
  page.on('pageerror', e => errs.page.push(e.message));
  page.on('response', r => { if (r.status() >= 400) errs.failed.push(`${r.status()} ${r.url()}`); });
  page.on('request', r => { try { const u = new URL(r.url()); if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') errs.external.push(r.url()); } catch (e) {} });
  try {
    const t0 = Date.now();
    await page.goto(base, { waitUntil: 'load', timeout: 90000 });
    await page.waitForFunction(() => window.__city && (window.__city.ready || window.__city.error), null, { timeout: 120000 }).catch(e => pushErr('city wait', e));
    await sleep(1500);
    await diag(page, 'city-desktop-ready');
    console.log('city load ms', Date.now() - t0);
    await capture(page, 'city', 'C01-开始界面-桌面.png', '真实地图 · 开始界面（桌面 1440×810）');
    await page.click('#btn-start').catch(e => pushErr('city start', e));
    await sleep(700);
    await page.keyboard.down('KeyW'); await sleep(2400);
    await capture(page, 'city', 'C02-骑行-白天.png', '真实地图 · 白天 15:30 骑行中');
    await sleep(1600); await page.keyboard.up('KeyW');
    await diag(page, 'city-riding');
    await page.evaluate(() => window.__city.teleport(1800, 6.9)).catch(e => pushErr('city tp 1800', e));
    await sleep(900);
    await capture(page, 'city', 'C03-骑行-中段1800m.png', '真实地图 · 路线中段（s=1800 m）路名与街景');
    await page.evaluate(() => window.__city.setTime('dusk')).catch(e => pushErr('city dusk', e));
    await sleep(900);
    await capture(page, 'city', 'C04-骑行-黄昏.png', '真实地图 · 黄昏 17:40');
    await page.evaluate(() => window.__city.setTime('night')).catch(e => pushErr('city night', e));
    await sleep(900);
    await capture(page, 'city', 'C05-骑行-入夜.png', '真实地图 · 入夜 20:00');
    await page.evaluate(() => window.__city.setTime('rain')).catch(e => pushErr('city rain', e));
    await sleep(900);
    await capture(page, 'city', 'C06-骑行-雨夜.png', '真实地图 · 雨夜 21:10');
    await page.keyboard.press('Escape').catch(e => pushErr('city esc', e));
    await sleep(500);
    await capture(page, 'city', 'C07-暂停.png', '真实地图 · Esc 暂停后的界面');
    await page.keyboard.press('Escape').catch(e => pushErr('city esc2', e));
    await sleep(400);
    await page.keyboard.press('KeyH').catch(e => pushErr('city H', e));
    await sleep(500);
    await capture(page, 'city', 'C08-隐藏界面H.png', '真实地图 · H 隐藏界面');
    await page.keyboard.press('KeyH').catch(e => pushErr('city H2', e));
    await sleep(300);
    await page.evaluate(() => { window.__city.setElapsed(1200); window.__city.finish(); }).catch(e => pushErr('city finish', e));
    await sleep(900);
    await capture(page, 'city', 'C09-终点结算.png', '真实地图 · 终点结算（自由兜风 · 有效用时 20:00 · 均速 23.3 km/h）');
    await diag(page, 'city-result');
  } catch (e) { pushErr('city desktop flow', e); }
  SHARED.errors.push(...errs.console.map(x => `[city-desktop] console: ${x}`), ...errs.page.map(x => `[city-desktop] pageerror: ${x}`));
  await ctx.close();

  console.log('\n=== 真实地图模式 · 触屏 844×390 ===');
  const mctx = await browser.newContext({ viewport: { width: 844, height: 390 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2, userAgent: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Mobile Safari/537.36' });
  const mp = await mctx.newPage();
  const merrs = { console: [], page: [], failed: [] };
  mp.on('console', m => { if (m.type() === 'error') merrs.console.push(m.text()); });
  mp.on('pageerror', e => merrs.page.push(e.message));
  mp.on('response', r => { if (r.status() >= 400) merrs.failed.push(`${r.status()} ${r.url()}`); });
  try {
    await mp.goto(base + '&touch=1', { waitUntil: 'load', timeout: 90000 });
    await mp.waitForFunction(() => window.__city && (window.__city.ready || window.__city.error), null, { timeout: 120000 }).catch(e => pushErr('city mobile wait', e));
    await sleep(1500);
    await capture(mp, 'city', 'D01-开始界面-移动横屏844x390.png', '真实地图 · 触屏开始界面 844×390');
    await mp.tap('#btn-start').catch(async () => { await mp.click('#btn-start').catch(e => pushErr('city mobile start', e)); });
    await sleep(900);
    await capture(mp, 'city', 'D02-骑行-移动横屏.png', '真实地图 · 触屏骑行 HUD 与触控按钮');
    await mp.tap('#btn-exit').catch(e => pushErr('city mobile exit', e));
    await sleep(700);
    await capture(mp, 'city', 'D03-退出确认.png', '真实地图 · 触屏骑行中点「退出」→ 二次确认（不再直接丢进度）');
    await mp.tap('#btn-confirm-exit').catch(e => pushErr('city mobile confirm exit', e));
    await sleep(700);
    await capture(mp, 'city', 'D04-确认退出后-回到开始界面.png', '真实地图 · 确认退出后回到开始界面');
  } catch (e) { pushErr('city mobile flow', e); }
  SHARED.errors.push(...merrs.console.map(x => `[city-mobile] console: ${x}`), ...merrs.page.map(x => `[city-mobile] pageerror: ${x}`));
  await mctx.close();
}

main().catch(e => { console.error(e); process.exit(1); });