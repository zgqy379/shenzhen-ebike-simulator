// 复测探针（迭代3）：打卡/补给/骑回渐进/分层商品/已购标记/摇杆无障碍/竖屏/回归项。
// 不改产品代码、不改既有 checks 脚本。用法：node 本文件.cjs
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));

const EVID = path.join(__dirname, 'evidence');
fs.mkdirSync(EVID, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

async function overlaySnap(page) {
  return page.evaluate(() => {
    const ids = ['start-screen', 'pause-screen', 'confirm-screen', 'result-screen'];
    return Object.fromEntries(ids.map(id => {
      const el = document.getElementById(id);
      return [id, el ? { hidden: el.classList.contains('hidden'), inert: el.inert, aria: el.getAttribute('aria-hidden') } : null];
    }));
  });
}

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const errors = [];
  const browser = await chromium.launch({
    channel: 'msedge', headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu']
  });
  const R = { ranAt: new Date().toISOString(), city: {}, cityTouch: {}, classic: {}, classicTouch: {}, classicPortrait: {}, errors: [] };

  // ============ 城市 · 桌面 ============
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const p = await ctx.newPage();
  p.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  p.on('pageerror', e => errors.push('city: ' + e.message));
  await p.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await p.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);

  // 文案回归：无「H」键名
  R.city.labels = await p.evaluate(() => ({
    hud: document.getElementById('btn-hud').textContent.trim(),
    restore: document.getElementById('btn-restore-hud').textContent.trim()
  }));

  await p.evaluate(() => window.__city.start());
  await sleep(300);

  // 打卡点：teleport 到 st1 (s=620)
  await p.evaluate(() => window.__city.teleport(620));
  await sleep(200);
  R.city.stamp1 = await p.evaluate(() => ({
    col: window.__city.collectibles(),
    goal: document.getElementById('ride-goal').textContent.trim()
  }));

  // 补给站：teleport 到 cp1 (s=1450)，先出提示再歇脚
  await p.evaluate(() => window.__city.teleport(1450));
  await sleep(200);
  R.city.stopPrompt = await p.evaluate(() => ({
    col: window.__city.collectibles(),
    prompt: document.getElementById('city-prompt').textContent.trim(),
    promptVisible: !document.getElementById('city-prompt').classList.contains('hidden')
  }));
  await p.evaluate(() => window.__city.interactStop());
  await sleep(200);
  R.city.stopUsed = await p.evaluate(() => ({ col: window.__city.collectibles(), promptVisible: !document.getElementById('city-prompt').classList.contains('hidden') }));

  // 骑回过程：偏航 → 回路线 → 分段采样
  await p.evaluate(() => window.__city.offRouteForTest(800, 40));
  const off = await p.evaluate(() => window.__city.getState());
  await p.evaluate(() => window.__city.resetToRoute());
  const samples = [];
  for (let i = 0; i < 5; i++) {
    samples.push(await p.evaluate((i) => {
      const st = window.__city.getState();
      return { t: +(i * 0.8).toFixed(1), returning: st.returning, offRoute: st.offRoute, lateral: st.lateral, turn: st.turn };
    }, i));
    await sleep(800);
  }
  R.city.returning = { offRouteBefore: { offRoute: off.offRoute, turn: off.turn }, samples };

  // 结算 extra
  await p.evaluate(() => window.__city.finish());
  await sleep(400);
  R.city.result = await p.evaluate(() => {
    const extra = document.getElementById('result-extra');
    const res = window.__city.getResult();
    return { extra: extra ? extra.textContent.trim() : null, result: res };
  });

  // 暂停冻结回归
  await p.evaluate(() => window.__city.restart());
  await sleep(200);
  const s0 = await p.evaluate(() => window.__city.freezeSample());
  await p.evaluate(() => window.__city.pause());
  await sleep(1200);
  const s1 = await p.evaluate(() => window.__city.freezeSample());
  const cmp = (a, b, k) => { const A = a[k] || [], B = b[k] || []; return A.length ? +Math.max(...A.map((v, i) => Math.abs((B[i] ?? v) - v))).toFixed(3) : null; };
  R.city.freeze = { traffic: cmp(s0, s1, 'trafficS'), peds: cmp(s0, s1, 'pedsX'), rain: cmp(s0, s1, 'rain'), elapsed: [s0.elapsed, s1.elapsed] };
  await p.evaluate(() => window.__city.resume());

  // 无障碍：chips aria-pressed + 叠层 inert
  const cityChips = await p.evaluate(() => [...document.querySelectorAll('#cli-mode .chip, #cli-time .chip')].map(c => ({ t: c.textContent.trim(), pressed: c.getAttribute('aria-pressed') })));
  R.city.a11y = { chips: cityChips, overlays: await overlaySnap(p) };

  // ============ 城市 · 触屏 + 竖屏 ============
  const ctxT = await browser.newContext({ viewport: { width: 844, height: 390 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 });
  const pt = await ctxT.newPage();
  pt.on('console', m => { if (m.type() === 'error') errors.push('cityTouch: ' + m.text()); });
  pt.on('pageerror', e => errors.push('cityTouch: ' + e.message));
  await pt.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1&touch=1`, { waitUntil: 'load' });
  await pt.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);
  await pt.evaluate(() => window.__city.start());
  await sleep(200);
  R.cityTouch.routeBtn = await pt.evaluate(() => {
    const el = document.getElementById('btn-route'); if (!el) return { missing: true };
    const r = el.getBoundingClientRect(); return { text: el.textContent.trim(), w: +r.width.toFixed(1), h: +r.height.toFixed(1), vis: getComputedStyle(el).visibility };
  });
  await pt.evaluate(() => window.__city.finish());
  await sleep(400);
  await pt.setViewportSize({ width: 390, height: 844 });
  await sleep(400);
  R.cityTouch.portrait = await pt.evaluate(() => {
    const de = document.documentElement;
    const hint = document.getElementById('rotate-hint');
    const again = document.getElementById('btn-again');
    const r = again ? again.getBoundingClientRect() : null;
    return { overflowX: de.scrollWidth - de.clientWidth, hintDisp: hint ? getComputedStyle(hint).display : null, hintBg: hint ? getComputedStyle(hint).backgroundColor : null,
      again: again ? { w: +r.width.toFixed(1), h: +r.height.toFixed(1), bottom: +r.bottom.toFixed(1), vis: getComputedStyle(again).visibility } : null };
  });
  await pt.screenshot({ path: path.join(EVID, 'rt3-city-portrait.png') });

  // ============ 经典 · 桌面 ============
  const ctxC = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const pc = await ctxC.newPage();
  pc.on('console', m => { if (m.type() === 'error') errors.push('classic: ' + m.text()); });
  pc.on('pageerror', e => errors.push('classic: ' + e.message));
  await pc.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1`, { waitUntil: 'load' });
  await pc.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);
  await pc.evaluate(() => window.__play.start());
  await sleep(200);

  // 店铺分层商品
  await pc.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await pc.evaluate(() => window.__play.interact());
  R.classic.shopOpen = await pc.evaluate(() => {
    const btns = [...document.querySelectorAll('#shop-choices button')].map(b => ({ text: b.textContent.trim() }));
    return { name: document.getElementById('shop-name').textContent, desc: document.getElementById('shop-desc').textContent.trim(), btns };
  });
  await pc.evaluate(() => window.__play.chooseShop(0));
  await sleep(150);
  R.classic.shopBuy = await pc.evaluate(() => {
    const st = window.__play.getState();
    const marks = [...document.querySelectorAll('#shop-marks .shop-mark')].map(m => m.textContent.trim());
    return { wallet: st.wallet, status: st.status, purchased: st.purchased, marks };
  });

  // 叠层 inert / aria-hidden（MutationObserver 同步）
  R.classic.overlays = await overlaySnap(pc);

  // 摇杆 slider 语义与键盘 ←/→ 在触屏上下文测量（#touch-ui 桌面隐藏，无法 focus）
  await pc.evaluate(() => window.__play.triggerEvent('R01'));
  await sleep(150);
  R.classic.eventLayout = await pc.evaluate(() => {
    const banner = document.getElementById('event-banner');
    const throttle = document.getElementById('btn-throttle');
    const b = banner.getBoundingClientRect(); const t = throttle.getBoundingClientRect();
    return { banner: { left: +b.left.toFixed(1), right: +b.right.toFixed(1), bottom: +b.bottom.toFixed(1) }, throttle: { left: +t.left.toFixed(1), right: +t.right.toFixed(1) }, visible: !banner.classList.contains('hidden') };
  });
  await pc.evaluate(() => window.__play.choose(0));
  await sleep(150);

  // 第一人称隐藏回归（切换后等待帧同步）
  await pc.evaluate(() => window.__play.setCamera('first'));
  await sleep(150);
  R.classic.firstPerson = await pc.evaluate(() => window.__play.getFirstPerson());
  await pc.evaluate(() => window.__play.setCamera('chase'));
  await sleep(150);
  R.classic.chasePerson = await pc.evaluate(() => window.__play.getFirstPerson());

  // 错误态重试回归
  R.classic.errorRetry = await pc.evaluate(() => {
    const l = document.getElementById('loader'); l.style.display = 'flex';
    window.__play.testFail('测试加载失败（QA 探针）');
    const el = document.getElementById('loader-retry'); const r = el.getBoundingClientRect();
    const out = { display: getComputedStyle(el).display, h: +r.height.toFixed(1), w: +r.width.toFixed(1), text: el.textContent.trim() };
    l.style.display = 'none'; l.classList.remove('error'); return out;
  });
  await pc.evaluate(() => location.reload());
  await pc.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);

  // 结算事件进度/结局解锁回归
  await pc.evaluate(() => window.__play.start());
  await sleep(150);
  await pc.evaluate(() => window.__play.triggerEvent('R01'));
  await sleep(150);
  await pc.evaluate(() => window.__play.choose(0));
  await sleep(150);
  await pc.evaluate(() => window.__play.teleport(-795));
  await pc.evaluate(() => window.__play.finish());
  await sleep(800);
  R.classic.result = await pc.evaluate(() => {
    const h = window.__play.getHud(); const st = window.__play.getState();
    const chronicleEl = document.getElementById('result-chronicle');
    return { ending: h.resultEnding, chronicle: chronicleEl ? chronicleEl.textContent : '', hudHidden: h.hudHidden, resultVisible: h.resultVisible, eventsResolved: st.eventsResolved };
  });
  await pc.screenshot({ path: path.join(EVID, 'rt3-classic-result.png') });

  // ============ 经典 · 触屏事件卡避让 ============
  const ctxT2 = await browser.newContext({ viewport: { width: 844, height: 390 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 });
  const pt2 = await ctxT2.newPage();
  pt2.on('console', m => { if (m.type() === 'error') errors.push('classicTouch: ' + m.text()); });
  pt2.on('pageerror', e => errors.push('classicTouch: ' + e.message));
  await pt2.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1&touch=1`, { waitUntil: 'load' });
  await pt2.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);
  await pt2.evaluate(() => window.__play.start());
  await sleep(150);
  await pt2.evaluate(() => window.__play.triggerEvent('R01'));
  await sleep(200);
  R.classicTouch.eventLayout = await pt2.evaluate(() => {
    const banner = document.getElementById('event-banner');
    const throttle = document.getElementById('btn-throttle');
    const brake = document.getElementById('btn-brake');
    const b = banner.getBoundingClientRect();
    const t = throttle.getBoundingClientRect();
    const br = brake.getBoundingClientRect();
    const overlapThrottle = b.right > t.left && b.bottom > t.top;
    const overlapBrake = b.right > br.left && b.bottom > br.top;
    return { visible: !banner.classList.contains('hidden'), banner: { left: +b.left.toFixed(1), right: +b.right.toFixed(1), bottom: +b.bottom.toFixed(1) },
      throttle: { left: +t.left.toFixed(1), right: +t.right.toFixed(1) }, brake: { left: +br.left.toFixed(1), right: +br.right.toFixed(1) }, overlapThrottle, overlapBrake };
  });
  // 摇杆 slider 语义 + 键盘 ←/→（保持按下读数，松开复位）
  R.classicTouch.joy = await pt2.evaluate(() => {
    const joy = document.getElementById('joy-zone');
    if (!joy) return { missing: true };
    return { role: joy.getAttribute('role'), tabindex: joy.getAttribute('tabindex'), label: joy.getAttribute('aria-label'),
      min: joy.getAttribute('aria-valuemin'), max: joy.getAttribute('aria-valuemax'), now: joy.getAttribute('aria-valuenow'), text: joy.getAttribute('aria-valuetext') };
  });
  await pt2.evaluate(() => document.getElementById('joy-zone').focus());
  await pt2.evaluate(() => ({ active: document.activeElement && document.activeElement.id }));
  await pt2.keyboard.down('ArrowRight');
  await sleep(100);
  R.classicTouch.joyRight = await pt2.evaluate(() => { const j = document.getElementById('joy-zone'); return { now: j.getAttribute('aria-valuenow'), text: j.getAttribute('aria-valuetext') }; });
  await pt2.keyboard.up('ArrowRight');
  await sleep(100);
  await pt2.keyboard.down('ArrowLeft');
  await sleep(100);
  R.classicTouch.joyLeft = await pt2.evaluate(() => { const j = document.getElementById('joy-zone'); return { now: j.getAttribute('aria-valuenow'), text: j.getAttribute('aria-valuetext') }; });
  await pt2.keyboard.up('ArrowLeft');
  await pt2.evaluate(() => document.getElementById('joy-zone').blur());
  await sleep(100);
  R.classicTouch.joyBlur = await pt2.evaluate(() => { const j = document.getElementById('joy-zone'); return { now: j.getAttribute('aria-valuenow'), text: j.getAttribute('aria-valuetext') }; });
  await pt2.screenshot({ path: path.join(EVID, 'rt3-classic-touch-event.png') });

  // ============ 经典 · 竖屏 ============
  const ctxP = await browser.newContext({ viewport: { width: 844, height: 390 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 });
  const pp = await ctxP.newPage();
  pp.on('console', m => { if (m.type() === 'error') errors.push('portrait: ' + m.text()); });
  pp.on('pageerror', e => errors.push('portrait: ' + e.message));
  await pp.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1&touch=1`, { waitUntil: 'load' });
  await pp.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);
  await pp.evaluate(() => window.__play.start());
  await sleep(150);
  await pp.evaluate(() => window.__play.finish());
  await sleep(200);
  await pp.setViewportSize({ width: 390, height: 844 });
  await sleep(400);
  R.classicPortrait.overflow = await pp.evaluate(() => {
    const de = document.documentElement; const hint = document.getElementById('rotate-hint'); const again = document.getElementById('btn-again');
    const r = again ? again.getBoundingClientRect() : null;
    return { overflowX: de.scrollWidth - de.clientWidth, hintDisp: hint ? getComputedStyle(hint).display : null,
      again: again ? { w: +r.width.toFixed(1), h: +r.height.toFixed(1), bottom: +r.bottom.toFixed(1), vis: getComputedStyle(again).visibility } : null };
  });
  await pp.screenshot({ path: path.join(EVID, 'rt3-classic-portrait.png') });

  R.errors = errors;
  fs.writeFileSync(path.join(__dirname, 'qa-retest3-result.json'), JSON.stringify(R, null, 2));
  console.log('done. errors=', errors.length);
  await browser.close(); server.close();
}

main().catch(e => { console.error(e); process.exit(1); });
