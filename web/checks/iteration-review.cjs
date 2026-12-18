// 自我迭代闭环 · 可重复自检 / 复玩入口（2026-12-18 建立）
//
//   cd web/checks && node iteration-review.cjs
//
// 作用：不依赖 GPU 帧率门限，按「专家团试玩问题清单」逐条做可回归的 DOM / 交互度量：
//   · 经典 1440×810：开始界面 HUD 不透出、Tab 可达性、Tab 拍照仍可用、844×390 结算一屏内
//   · 经典触屏 844×390：开始界面四行气候 + 主按钮同屏、触控热区（≥44 / 主控 ≥56）、事件卡不与触控层重叠、结算可达
//   · 城市 1440×810：开始 HUD 隐藏、自由兜风 / 路线挑战两档、暂停面板、结算均速口径
//   · 城市触屏 844×390：热区、速度簇与方向键不重叠、暂停入口、隐藏后浮钮恢复、结算不溢出
//   · 对比度：--faint / --dim 相对暖黑底 ≥ 4.5:1
// 产物：验收/M0/迭代闭环/review-latest.json（+ 带时间戳快照）、iterations.jsonl（追加一行摘要）、shots/*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT = path.join(REPO_ROOT, '验收', 'M0', '迭代闭环');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });

const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const checks = [];
const metrics = {};
const errors = [];
const shots = [];
const check = (name, ok, detail) => { checks.push({ name, ok: !!ok, detail }); console.log(`${ok ? '[PASS]' : '[FAIL]'} ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
async function shot(page, name) { const f = path.join(SHOTS, name); await page.screenshot({ path: f }); shots.push(name); }

// 相对亮度 / 对比度（WCAG 2.x）
function parseRGB(s) { const m = String(s).match(/rgba?\(([^)]+)\)/); if (!m) return [0, 0, 0, 1]; const p = m[1].split(',').map(Number); return [p[0], p[1], p[2], p.length > 3 ? p[3] : 1]; }
function lum([r, g, b]) { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); }
function contrast(fg, bg) { const a = fg[3] == null ? 1 : fg[3]; const comp = [fg[0] * a + bg[0] * (1 - a), fg[1] * a + bg[1] * (1 - a), fg[2] * a + bg[2] * (1 - a)]; const l1 = lum(comp), l2 = lum(bg); const hi = Math.max(l1, l2), lo = Math.min(l1, l2); return (hi + 0.05) / (lo + 0.05); }

const RECT_JS = `(sel) => { const el = document.querySelector(sel); if (!el) return null; const r = el.getBoundingClientRect(); const cs = getComputedStyle(el); const vis = cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0.05 && r.width > 0 && r.height > 0; return { x: r.x, y: r.y, w: r.width, h: r.height, right: r.right, bottom: r.bottom, vis }; }`;
const overlap = (a, b) => { if (!a || !b || !a.vis || !b.vis) return 0; const w = Math.min(a.right, b.right) - Math.max(a.x, b.x); const h = Math.min(a.bottom, b.bottom) - Math.max(a.y, b.y); return w > 0 && h > 0 ? +(w * h).toFixed(1) : 0; };
const targetSizes = (page, selectors) => page.evaluate((sels) => {
  const out = {};
  for (const sel of sels) {
    const els = [...document.querySelectorAll(sel)].filter(el => { const r = el.getBoundingClientRect(); const cs = getComputedStyle(el); return el.getClientRects().length > 0 && cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0.05 && r.width > 0 && r.height > 0; });
    out[sel] = els.map(el => { const r = el.getBoundingClientRect(); return { w: Math.round(r.width), h: Math.round(r.height), t: (el.textContent || '').trim().slice(0, 10) }; });
  }
  return out;
}, selectors);
function newPage(browser, url, viewport, mobile) {
  return browser.newPage(Object.assign({ viewport }, mobile ? { isMobile: true, hasTouch: true, deviceScaleFactor: 2 } : {}));
}
function hook(page, tag) {
  page.on('console', m => { if (m.type() === 'error') errors.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => errors.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 400) errors.push(`[${tag}] ${r.status()} ${r.url()}`); });
}

async function classicDesktop(browser, base) {
  const page = await newPage(browser, null, { width: 1440, height: 810 }, false); hook(page, 'classic-desktop');
  await page.goto(`${base}/web/play/index.html?nosw=1`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__play && window.__play.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 90000 });
  await sleep(500);
  // 1) 开始界面 HUD 不透出 + 焦点
  const startEnv = await page.evaluate(() => {
    const hud = document.getElementById('hud'); const cs = getComputedStyle(hud); const tip = document.querySelector('.rules-tip'); const city = document.getElementById('btn-city');
    return { startVis: cs.visibility, startOp: cs.opacity, active: document.activeElement && (document.activeElement.id || document.activeElement.tagName), rules: tip ? tip.textContent : '', rulesVisible: tip ? getComputedStyle(tip).display !== 'none' : false, city: city ? city.textContent : '', meta: document.querySelector('.start-meta').textContent };
  });
  metrics.classicStart = startEnv;
  check('C-01 开始界面不透出 HUD（visibility hidden / opacity 0）', startEnv.startVis === 'hidden' || +startEnv.startOp < 0.05, { vis: startEnv.startVis, op: startEnv.startOp });
  check('C-02 开始界面展示规则提示与「自由兜风 / 路线挑战」入口', startEnv.rulesVisible && startEnv.rules.includes('靠右走非机动车道') && startEnv.city.includes('自由兜风') && startEnv.city.includes('路线挑战'), { rules: startEnv.rules.slice(0, 24), city: startEnv.city });
  check('C-03 进入页面后焦点在开始按钮（键盘可直接 Enter 出发）', startEnv.active === 'btn-start', { active: startEnv.active });
  // 2) Tab 可达性：连续 Tab 应落到多个可聚焦按钮上
  const visited = [];
  for (let i = 0; i < 10; i++) {
    await page.keyboard.press('Tab'); await sleep(60);
    visited.push(await page.evaluate(() => { const a = document.activeElement; return { tag: a ? a.tagName : '', id: a && a.id || '', t: (a && a.textContent || '').trim().slice(0, 12) }; }));
  }
  const nonBody = visited.filter(v => v.tag === 'BUTTON' || v.tag === 'A' || v.tag === 'INPUT');
  const uniq = [...new Set(visited.map(v => v.id || v.t))];
  metrics.classicTab = visited;
  check('C-04 开始界面 Tab 键在按钮间正常走焦点（≥ 5 个不同控件，非全部落 body）', nonBody.length >= 8 && uniq.length >= 5 && !visited.every(v => v.tag === 'BODY'), { uniq: uniq.length, sample: visited.slice(0, 6) });
  // 3) 进入骑行：Tab 拍照仍可用（焦点不在控件上时）
  await page.click('#btn-start'); await sleep(900);
  const ride = await page.evaluate(() => ({ st: window.__play.getState(), active: document.activeElement && document.activeElement.tagName, ruleWarnEl: !!document.getElementById('rule-warn'), hud: window.__play.getHud() }));
  await page.keyboard.press('Tab'); await sleep(300);
  const ph1 = await page.evaluate(() => window.__play.photoState().on);
  await page.keyboard.press('Tab'); await sleep(300);
  const ph2 = await page.evaluate(() => window.__play.photoState().on);
  metrics.classicPhoto = { ph1, ph2 };
  check('C-05 骑行中 Tab 仍可进入 / 退出拍照模式（焦点不抢按钮）', ph1 === true && ph2 === false, { ph1, ph2 });
  check('C-06 规则预警条已就位（#rule-warn），HUD 可见', ride.ruleWarnEl === true && ride.st.section, { section: ride.st.section });
  // 4) 844×390 结算界面不溢出
  await page.setViewportSize({ width: 844, height: 390 });
  await page.evaluate(() => { window.__play.setPhoto(false); });
  await page.evaluate(() => window.__play.finish());
  await page.waitForFunction(() => !document.getElementById('result-screen').classList.contains('hidden'), null, { timeout: 10000 });
  await sleep(500);
  const res = await page.evaluate((rectSrc) => {
    const R = eval(rectSrc);
    const panel = document.querySelector('#result-screen .panel');
    const ids = ['result-ending', 'result-sub', 'result-stats', 'result-chronicle', 'save-code', 'btn-again', 'btn-result-menu'];
    const rects = Object.fromEntries(ids.map(id => [id, R('#' + id)]));
    const fit = ids.every(id => { const r = rects[id]; return r && r.vis && r.bottom <= innerHeight + 0.5 && r.y >= -0.5; });
    return { vh: innerHeight, panelScroll: panel.scrollHeight, panelClient: panel.clientHeight, fit, rects, ch: document.getElementById('save-code').textContent.length };
  }, RECT_JS);
  metrics.classicResult844 = { vh: res.vh, panelScroll: res.panelScroll, panelClient: res.panelClient, fit: res.fit, btnAgainBottom: res.rects['btn-again'] && res.rects['btn-again'].bottom, endingBottom: res.rects['result-ending'] && res.rects['result-ending'].bottom };
  check('C-07 经典 844×390 结算：标题/数据/存档码/两按钮全部在一屏内，无需内部滚动（修复前按钮被挤出）', res.fit === true && res.panelScroll <= res.panelClient + 2, metrics.classicResult844);
  await shot(page, 'classic-result-844x390.png');
  const contrastInfo = await page.evaluate(() => ({ bg: getComputedStyle(document.body).backgroundColor, faint: (() => { const el = document.querySelector('.result-stat .k'); return el ? getComputedStyle(el).color : ''; })(), sub: (() => { const el = document.getElementById('result-sub'); return getComputedStyle(el).color; })() }));
  await page.close();
  return contrastInfo;
}

async function classicTouch(browser, base) {
  const page = await newPage(browser, null, { width: 844, height: 390 }, true); hook(page, 'classic-touch');
  await page.goto(`${base}/web/play/index.html?nosw=1&touch=1`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__play && window.__play.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 90000 });
  await sleep(500);
  const start = await page.evaluate((rectSrc) => {
    const R = eval(rectSrc); const panel = document.querySelector('#start-screen .panel');
    const rows = [...document.querySelectorAll('#start-screen .climate-row')].filter(r => getComputedStyle(r).display !== 'none').length;
    const btn = R('#btn-start'); const city = R('#btn-city'); const vh = innerHeight;
    return { vh, rows, btnBottom: btn && btn.bottom, cityBottom: city && city.bottom, panelScroll: panel.scrollHeight, panelClient: panel.clientHeight, docScroll: document.documentElement.scrollHeight, docClient: document.documentElement.clientHeight };
  }, RECT_JS);
  metrics.classicTouchStart = start;
  check('T-01 经典触屏 844×390 开始：四行气候 + 开始 + 城市入口同屏，无内部滚动', start.rows === 4 && start.btnBottom <= start.vh - 2 && start.cityBottom <= start.vh + 1 && start.panelScroll <= start.panelClient + 2 && start.docScroll <= start.docClient + 2, start);
  const startTargets = await targetSizes(page, ['#start-screen .chip', '#btn-start', '#btn-city', '#start-screen .import-row .chip']);
  metrics.classicTouchStartTargets = startTargets;
  const smallStart = [...startTargets['#start-screen .chip'], ...startTargets['#btn-start'], ...startTargets['#btn-city']].filter(t => t.h < 44 || t.w < 44);
  check('T-02 经典触屏开始界面热区 ≥ 44×44（气候 chips / 开始 / 城市入口）', smallStart.length === 0 && startTargets['#start-screen .chip'].length >= 15, { count: startTargets['#start-screen .chip'].length, small: smallStart.slice(0, 8) });
  await shot(page, 'classic-touch-start-844x390.png');
  await page.tap('#btn-start'); await sleep(1000);
  const ride = await page.evaluate((rectSrc) => { const R = eval(rectSrc); return { st: window.__play.getState(), throttle: R('#btn-throttle'), brake: R('#btn-brake'), horn: R('#btn-horn'), hud: window.__play.getHud() }; }, RECT_JS);
  const pedals = [ride.throttle, ride.brake, ride.horn].filter(Boolean);
  metrics.classicTouchRide = { throttle: ride.throttle, brake: ride.brake, horn: ride.horn, hudHidden: ride.hud && ride.hud.hudHidden };
  check('T-03 经典触屏主控热区 ≥ 56×56（油门 / 刹车 / 鸣笛 = 需求 56dp）', pedals.length === 3 && pedals.every(p => p.w >= 56 && p.h >= 56), pedals.map(p => `${Math.round(p.w)}×${Math.round(p.h)}`));
  check('T-04 经典触屏骑行中开始界面已隐藏、HUD 可见', ride.hud && ride.hud.startVisible === false && ride.st.section, { start: ride.hud && ride.hud.startVisible });
  // 事件卡与触控层是否重叠
  await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.triggerEvent('P01'); }); await sleep(600);
  const ev = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const e = window.__play.getEvent(); return { e, banner: R('#event-banner'), throttle: R('#btn-throttle'), brake: R('#btn-brake'), horn: R('#btn-horn'), joy: R('#joy-zone') }; }, RECT_JS);
  const evOverlaps = [['throttle', ev.throttle], ['brake', ev.brake], ['horn', ev.horn], ['joy', ev.joy]].map(([k, r]) => ({ k, area: overlap(ev.banner, r) })).filter(o => o.area > 0);
  metrics.classicTouchEvent = { event: ev.e && ev.e.id, banner: ev.banner, overlaps: evOverlaps };
  check('T-05 经典触屏事件卡不与油门/刹车/鸣笛/摇杆重叠（修复前事件卡压住触控层）', ev.e && ev.e.kind === 'choice' && evOverlaps.length === 0, { event: ev.e && ev.e.id, overlaps: evOverlaps });
  await shot(page, 'classic-touch-event-844x390.png');
  await page.evaluate(() => window.__play.choose(0)); await sleep(400);
  await page.evaluate(() => window.__play.finish());
  await page.waitForFunction(() => !document.getElementById('result-screen').classList.contains('hidden'), null, { timeout: 10000 });
  await sleep(500);
  const tRes = await page.evaluate((rectSrc) => {
    const R = eval(rectSrc); const panel = document.querySelector('#result-screen .panel');
    const again = R('#btn-again'); const menu = R('#btn-result-menu');
    return { vh: innerHeight, again, menu, panelScroll: panel.scrollHeight, panelClient: panel.clientHeight, fit: !!again && !!menu && again.vis && menu.vis && again.bottom <= innerHeight + 0.5 && menu.bottom <= innerHeight + 0.5 && panel.scrollHeight <= panel.clientHeight + 2 };
  }, RECT_JS);
  metrics.classicTouchResult = tRes;
  check('T-06 经典触屏 844×390 结算：主/次按钮均在屏内且在折叠线以上，热区 ≥ 44', tRes.fit && tRes.again.h >= 44 && tRes.menu.h >= 44, { fit: tRes.fit, panelScroll: tRes.panelScroll, panelClient: tRes.panelClient, again: tRes.again && { bottom: tRes.again.bottom, h: tRes.again.h }, menu: tRes.menu && { bottom: tRes.menu.bottom, h: tRes.menu.h } });
  await shot(page, 'classic-touch-result-844x390.png');
  await page.close();
}

async function cityDesktop(browser, base) {
  const page = await newPage(browser, null, { width: 1440, height: 810 }, false); hook(page, 'city-desktop');
  await page.goto(`${base}/web/play/city.html?nosw=1`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 90000 });
  await sleep(500);
  const startEnv = await page.evaluate(() => { const hud = document.getElementById('hud'); const cs = getComputedStyle(hud); return { vis: cs.visibility, op: cs.opacity, modes: [...document.querySelectorAll('#cli-mode .chip')].map(c => c.textContent.trim()), emoji: /[\u{1F000}-\u{1FAFF}\u{2600}-\u{27BF}\u{FE0F}]/u.test(document.body.innerText), kicker: document.querySelector('#start-screen .kicker').textContent }; });
  metrics.cityStart = startEnv;
  check('D-01 城市开始界面不透出 HUD（修复前 HUD 叠在开始卡片上）', startEnv.vis === 'hidden' || +startEnv.op < 0.05, { vis: startEnv.vis, op: startEnv.op });
  check('D-02 开始界面明示「自由兜风 / 路线挑战」，全页无 emoji、无开发期标注', startEnv.modes.length === 2 && startEnv.modes[0].includes('兜风') && startEnv.modes[1].includes('挑战') && startEnv.emoji === false && !/WEB 成品线|OSM 2026/.test(startEnv.kicker), startEnv);
  await page.click('#btn-start'); await sleep(1200);
  await page.keyboard.press('Escape'); await sleep(400);
  const pause = await page.evaluate(() => { const cs = getComputedStyle(document.getElementById('pause-screen')); return { paused: window.__city.getState().paused, vis: cs.visibility, op: cs.opacity, hudVis: getComputedStyle(document.getElementById('hud')).visibility, buttons: ['btn-resume', 'btn-restart-city', 'btn-quit-city'].map(id => !!document.getElementById(id)), pauseVisible: window.__city.getHud().pauseVisible }; });
  metrics.cityPause = pause;
  check('D-03 城市 Esc 弹出暂停面板（继续 / 重新开始 / 结束并退出），HUD 同时隐藏', pause.paused === true && pause.vis !== 'hidden' && +pause.op > 0.9 && pause.buttons.every(Boolean) && pause.hudVis === 'hidden', pause);
  await shot(page, 'city-pause-1440x810.png');
  await page.click('#btn-resume'); await sleep(350);
  await page.click('#cli-mode .chip[data-mode="challenge"]').catch(async () => { await page.evaluate(() => window.__city.backToStart()); await page.click('#cli-mode .chip[data-mode="challenge"]'); });
  await sleep(250);
  await page.click('#btn-start'); await sleep(1000);
  const chHud = await page.evaluate(() => ({ kicker: document.getElementById('route-kicker').textContent, timer: document.getElementById('ride-timer').textContent, goal: document.getElementById('ride-goal').textContent, mode: window.__city.getState().mode }));
  metrics.cityChallengeHud = chHud;
  check('D-04 路线挑战 HUD：定位 kicker + 计时 + 目标（评级线）', chHud.mode === 'challenge' && chHud.kicker.includes('路线挑战') && chHud.timer.startsWith('用时 ') && chHud.goal.includes('评级'), chHud);
  await page.evaluate(() => { window.__city.setElapsed(1100); window.__city.finish(); }); await sleep(600);
  const res = await page.evaluate((rectSrc) => { const R = eval(rectSrc); return { avg: document.getElementById('r-avg').textContent, time: document.getElementById('r-time').textContent, rating: document.getElementById('r-rating').textContent, best: document.getElementById('result-best').textContent, panel: R('#result-screen .panel'), btnAgain: R('#btn-again'), emoji: /[\u{1F000}-\u{1FAFF}\u{2600}-\u{27BF}\u{FE0F}]/u.test(document.body.innerText) }; }, RECT_JS);
  metrics.cityResult = res;
  check('D-05 城市结算均速口径：18:20 → 25.4 km/h、评级 A、有本地最佳；结果页无 emoji', res.time === '18:20' && res.avg === '25.4' && res.rating === 'A' && res.best.includes('18:20') && res.emoji === false, { time: res.time, avg: res.avg, rating: res.rating, best: res.best });
  await shot(page, 'city-result-1440x810.png');
  const contrastInfo = await page.evaluate(() => ({ bg: getComputedStyle(document.body).backgroundColor, sub: getComputedStyle(document.querySelector('#result-screen .rsub')).color, faint: getComputedStyle(document.querySelector('#result-screen #result-grid span')).color }));
  await page.close();
  return contrastInfo;
}

async function cityTouch(browser, base) {
  const page = await newPage(browser, null, { width: 844, height: 390 }, true); hook(page, 'city-touch');
  await page.goto(`${base}/web/play/city.html?nosw=1&touch=1`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 90000 });
  await sleep(500);
  const start = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const panel = document.querySelector('#start-screen .panel'); return { vh: innerHeight, btn: R('#btn-start'), panelScroll: panel.scrollHeight, panelClient: panel.clientHeight }; }, RECT_JS);
  const tStart = await targetSizes(page, ['#start-screen .chip', '#btn-start']);
  metrics.cityTouchStart = { start, targets: tStart };
  const smallStart = [...tStart['#start-screen .chip'], ...tStart['#btn-start']].filter(t => t.h < 44 || t.w < 44);
  check('D-06 城市触屏 844×390 开始界面一屏内（主按钮不被挤出）+ 热区 ≥ 44', start.btn && start.btn.bottom <= start.vh + 1 && start.panelScroll <= start.panelClient + 2 && smallStart.length === 0, { btnBottom: start.btn && start.btn.bottom, vh: start.vh, scroll: [start.panelScroll, start.panelClient], small: smallStart.slice(0, 6) });
  await shot(page, 'city-touch-start-844x390.png');
  await page.tap('#btn-start'); await sleep(1300);
  const ride = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const keys = ['#speed-cluster', '#pad-left', '#pad-right', '#top-actions', '#route-card', '#mini-card', '#hud', '#btn-quality', '#btn-pause', '#btn-hud', '#btn-exit']; return { hudRect: R('#hud'), ...Object.fromEntries(keys.map(k => [k, R(k)])) }; }, RECT_JS);
  metrics.cityTouchRide = ride;
  const pairs = [['#speed-cluster', '#pad-left'], ['#speed-cluster', '#pad-right'], ['#route-card', '#mini-card'], ['#top-actions', '#pad-left'], ['#top-actions', '#pad-right'], ['#top-actions', '#mini-card'], ['#speed-cluster', '#route-card']].map(([a, b]) => ({ a, b, area: overlap(ride[a], ride[b]) })).filter(o => o.area > 0);
  check('D-07 城市触屏骑行：速度簇不与 ◀▶ 重叠，顶部操作条不压方向/踏板/小地图（修复前速度簇压住 ◀）', ride['#hud'] && pairs.length === 0, pairs);
  const btns = ['#btn-quality', '#btn-pause', '#btn-hud', '#btn-exit'].map(k => ({ k, w: ride[k] && Math.round(ride[k].w), h: ride[k] && Math.round(ride[k].h), vis: ride[k] && ride[k].vis }));
  const pads = await targetSizes(page, ['.touch-pad button']);
  const padSizes = Object.values(pads)[0] || [];
  metrics.cityTouchTargets = { btns, pads: padSizes };
  check('D-08 城市触屏热区：顶部操作 4 键 ≥ 44（且暂停入口可点），方向/踏板 ≥ 56', ride['#btn-pause'] && ride['#btn-pause'].vis && btns.every(b => b.vis && b.h >= 44 && b.w >= 44) && padSizes.length === 4 && padSizes.every(p => p.h >= 56 && p.w >= 56), { btns, pads: padSizes });
  await shot(page, 'city-touch-ride-844x390.png');
  // 触屏暂停入口 + 面板
  await page.tap('#btn-pause'); await sleep(450);
  const tp = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const btns = ['#btn-resume', '#btn-restart-city', '#btn-quit-city'].map(k => ({ k, ...R(k) })); return { paused: window.__city.getState().paused, vis: getComputedStyle(document.getElementById('pause-screen')).visibility, btns, vh: innerHeight }; }, RECT_JS);
  metrics.cityTouchPause = tp;
  check('D-09 城市触屏有暂停入口：点「暂停」弹出面板，三键均在屏内且热区 ≥ 44（修复前触屏无暂停）', tp.paused === true && tp.vis !== 'hidden' && tp.btns.every(b => b.vis && b.h >= 44 && b.bottom <= tp.vh + 1), { paused: tp.paused, btns: tp.btns.map(b => ({ k: b.k, h: Math.round(b.h), bottom: Math.round(b.bottom) })) });
  await shot(page, 'city-touch-pause-844x390.png');
  await page.tap('#btn-resume'); await sleep(400);
  // 隐藏界面后浮钮恢复
  await page.tap('#btn-hud'); await sleep(350);
  const hid = await page.evaluate(() => ({ hudVis: getComputedStyle(document.getElementById('hud')).visibility, restore: (() => { const r = document.getElementById('btn-restore-hud'); const c = getComputedStyle(r); const b = r.getBoundingClientRect(); return { display: c.display, vis: c.visibility, w: Math.round(b.width), h: Math.round(b.height) }; })() }));
  await page.tap('#btn-restore-hud'); await sleep(350);
  const restored = await page.evaluate(() => ({ hudVis: getComputedStyle(document.getElementById('hud')).visibility, hudHidden: document.body.classList.contains('hide-hud'), restoreDisplay: getComputedStyle(document.getElementById('btn-restore-hud')).display }));
  metrics.cityTouchHide = { hid, restored };
  check('D-10 城市触屏隐藏界面后出现「显示界面 H」浮钮（≥44），一点即恢复（修复前隐藏后全黑软锁）', hid.hudVis === 'hidden' && hid.restore.display !== 'none' && hid.restore.h >= 44 && restored.hudVis !== 'hidden' && restored.hudHidden === false && restored.restoreDisplay === 'none', { hid, restored });
  // 结算不溢出（844×390 触屏）
  await page.evaluate(() => { window.__city.setElapsed(900); window.__city.finish(); }); await sleep(600);
  const tr = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const panel = document.querySelector('#result-screen .panel'); const ids = ['result-kicker', 'result-title', 'result-sub', 'result-grid', 'result-best', 'btn-again', 'btn-back-start']; const rects = Object.fromEntries(ids.map(id => [id, R('#' + id)])); const again = R('#btn-again'); return { vh: innerHeight, panelScroll: panel.scrollHeight, panelClient: panel.clientHeight, fit: ids.every(id => rects[id] && rects[id].vis && (rects[id].bottom <= innerHeight + 1 || id === 'result-sub')) && again && again.bottom <= innerHeight + 1, again, rects }; }, RECT_JS);
  metrics.cityTouchResult = tr;
  check('D-11 城市触屏 844×390 结算：核心数据与重玩按钮在屏内（无折叠线以下的操作）', tr.fit && tr.again.h >= 44, { fit: tr.fit, scroll: [tr.panelScroll, tr.panelClient], again: tr.again && { bottom: tr.again.bottom, h: tr.again.h } });
  await shot(page, 'city-touch-result-844x390.png');
  await page.close();
}

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true });
  let contrastData = {};
  try {
    const c1 = await classicDesktop(browser, base);
    await classicTouch(browser, base);
    const c2 = await cityDesktop(browser, base);
    await cityTouch(browser, base);
    const bg = [12, 11, 10];
    contrastData = {
      classic: { faintOnBg: +contrast(parseRGB(c1.faint), bg).toFixed(2), subOnBg: +contrast(parseRGB(c1.sub), bg).toFixed(2) },
      city: { subOnBg: +contrast(parseRGB(c2.sub), bg).toFixed(2), faintOnBg: +contrast(parseRGB(c2.faint), bg).toFixed(2) }
    };
    check('X-01 对比度：弱化文字（--faint / 副文）对暖黑底 ≥ 4.5:1（修复前 --faint .45 仅 3.97）', contrastData.classic.faintOnBg >= 4.5 && contrastData.classic.subOnBg >= 4.5 && contrastData.city.subOnBg >= 4.5 && contrastData.city.faintOnBg >= 4.5, contrastData);
  } catch (e) {
    check('fatal: 自检流程完整执行', false, String(e && e.stack ? e.stack : e));
  }
  await browser.close(); await server.close();
  const passed = checks.filter(c => c.ok).length;
  const rec = { ranAt: new Date().toISOString(), lite: LITE, summary: { total: checks.length, passed, failed: checks.length - passed, consoleErrors: errors.length }, errors, checks, metrics, contrast: contrastData, shots };
  fs.writeFileSync(path.join(OUT, 'review-latest.json'), JSON.stringify(rec, null, 2) + '\n');
  fs.writeFileSync(path.join(OUT, `review-${rec.ranAt.replace(/[:.]/g, '-')}.json`), JSON.stringify(rec, null, 2) + '\n');
  fs.appendFileSync(path.join(OUT, 'iterations.jsonl'), JSON.stringify({ ranAt: rec.ranAt, lite: LITE, total: rec.summary.total, passed, failed: rec.summary.failed, consoleErrors: errors.length, failedChecks: checks.filter(c => !c.ok).map(c => c.name) }) + '\n');
  console.log('--- 汇总 ---');
  console.log(`自检 ${passed}/${checks.length} 通过；控制台/网络错误 ${errors.length}`);
  if (errors.length) console.log(errors.join('\n'));
  process.exit(passed === checks.length && errors.length === 0 ? 0 : 1);
})();