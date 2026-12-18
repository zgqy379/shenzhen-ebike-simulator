// 复测探针（迭代2）：回填 QA-11 / QA-R-01 / QA-R-02 + 新增店铺层/事件密度/第一人称隐藏/转向提示/可达性/错误重试/竖屏。
// 不改游戏代码、不改既有 checks 脚本。用法：node 本文件.cjs
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));

const EVID = path.join(__dirname, 'evidence');
fs.mkdirSync(EVID, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

async function measureEl(page, ids) {
  return page.evaluate((ids) => {
    const out = {};
    for (const id of ids) {
      const el = document.getElementById(id);
      if (!el) { out[id] = { missing: true }; continue; }
      const cs = getComputedStyle(el); const r = el.getBoundingClientRect();
      out[id] = {
        opacity: cs.opacity, visibility: cs.visibility, display: cs.display, inert: el.inert,
        ariaPressed: el.getAttribute('aria-pressed'),
        rect: { w: +r.width.toFixed(1), h: +r.height.toFixed(1) },
        text: (el.textContent || '').trim().slice(0, 60)
      };
    }
    return out;
  }, ids);
}

function toastInfo(page) {
  return page.evaluate(() => {
    const el = document.getElementById('toast');
    if (!el) return { missing: true };
    const cs = getComputedStyle(el);
    return {
      parent: el.parentElement ? el.parentElement.id || el.parentElement.tagName : null,
      visibility: cs.visibility, opacity: cs.opacity, show: el.classList.contains('show'),
      text: (el.textContent || '').trim(), position: cs.position, zIndex: cs.zIndex
    };
  });
}

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const errors = [];
  const browser = await chromium.launch({
    channel: 'msedge', headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu']
  });
  const R = { ranAt: new Date().toISOString(), city: {}, cityTouch: {}, classic: {}, classicPortrait: {}, errors: [] };

  // ============ 城市 · 桌面 ============
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const p = await ctx.newPage();
  p.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  p.on('pageerror', e => errors.push('city: ' + e.message));
  await p.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await p.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);

  // R-01 按钮去「H」键名
  R.city.labels = await measureEl(p, ['btn-hud', 'btn-restore-hud', 'btn-route']);
  R.city.toastParentRest = await toastInfo(p);

  // 开始骑行
  await p.evaluate(() => window.__city.start());
  await sleep(300);

  // 暂停冻结回归（事件密度提高后是否仍冻结）
  const s0 = await p.evaluate(() => window.__city.freezeSample());
  await p.evaluate(() => window.__city.pause());
  await sleep(1200);
  const s1 = await p.evaluate(() => window.__city.freezeSample());
  const cmp = (a, b, k) => {
    const A = a[k] || [], B = b[k] || [];
    if (!A.length) return null;
    return +Math.max(...A.map((v, i) => Math.abs((B[i] ?? v) - v))).toFixed(3);
  };
  R.city.pauseFreeze = {
    before: s0, after: s1,
    traffic: cmp(s0, s1, 'trafficS'), peds: cmp(s0, s1, 'pedsX'), rain: cmp(s0, s1, 'rain'),
    elapsed: { before: s0.elapsed, after: s1.elapsed }, paused: true
  };
  await p.evaluate(() => window.__city.resume());

  // R-02 <30s 自由兜风不计 freeRuns；≥30s 计数
  await p.evaluate(() => window.__city.resetBest());
  await p.evaluate(() => window.__city.setMode('free'));
  await p.evaluate(() => window.__city.setElapsed(10));
  await p.evaluate(() => window.__city.finish());
  const r10 = await p.evaluate(() => ({ result: window.__city.getResult(), best: window.__city.getBest() }));
  await p.evaluate(() => window.__city.restart());
  await p.evaluate(() => window.__city.setMode('free'));
  await p.evaluate(() => window.__city.setElapsed(60));
  await p.evaluate(() => window.__city.finish());
  const r60 = await p.evaluate(() => ({ result: window.__city.getResult(), best: window.__city.getBest() }));
  R.city.freeRuns = {
    tenSec: { timed: r10.result && r10.result.timed, freeRuns: r10.best.freeRuns },
    sixtySec: { timed: r60.result && r60.result.timed, freeRuns: r60.best.freeRuns }
  };

  // QA-11 隐藏 HUD 时 toast 仍可见（toast 已移出 #hud、fixed 定位）
  await p.evaluate(() => window.__city.restart());
  await sleep(200);
  await p.click('#btn-hud');
  await sleep(150);
  await p.evaluate(() => window.__city.resetToRoute());
  await sleep(150);
  R.city.toastWhileHidden = await toastInfo(p);
  R.city.hudAfterHide = await p.evaluate(() => {
    const hud = document.getElementById('hud');
    const cs = getComputedStyle(hud);
    return { visibility: cs.visibility, opacity: cs.opacity, restore: getComputedStyle(document.getElementById('btn-restore-hud')).display };
  });
  await p.screenshot({ path: path.join(EVID, 'rt2-city-toast-hidden.png') });

  // 偏航 → 回路线
  const off = await p.evaluate(() => window.__city.offRouteForTest(800, 40));
  R.city.offRoute = { offRoute: off.offRoute, turn: off.turn, lateral: off.lateral, road: off.road };
  const back = await p.evaluate(() => window.__city.resetToRoute());
  R.city.returnRoute = { offRoute: back.offRoute, turn: back.turn, lateral: back.lateral, road: back.road };

  // 可达性：chips aria-pressed；叠层 inert
  R.city.a11y = await p.evaluate(() => {
    const chips = [...document.querySelectorAll('#cli-mode .chip, #cli-time .chip')].map(c => ({ t: c.textContent.trim(), pressed: c.getAttribute('aria-pressed') }));
    const overlays = ['start-screen', 'pause-screen', 'confirm-screen', 'result-screen'].map(id => {
      const el = document.getElementById(id);
      return { id, inert: el ? el.inert : null, hidden: el ? el.classList.contains('hidden') : null };
    });
    return { chips, overlays };
  });

  // ============ 城市 · 触屏 844×390 ============
  const ctxT = await browser.newContext({ viewport: { width: 844, height: 390 } });
  const pt = await ctxT.newPage();
  pt.on('console', m => { if (m.type() === 'error') errors.push('cityTouch: ' + m.text()); });
  pt.on('pageerror', e => errors.push('cityTouch: ' + e.message));
  await pt.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1&touch=1`, { waitUntil: 'load' });
  await pt.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);
  R.cityTouch.topActions = await pt.evaluate(() => [...document.querySelectorAll('#top-actions button')].map(b => {
    const r = b.getBoundingClientRect(); const cs = getComputedStyle(b);
    return { id: b.id, text: b.textContent.trim(), w: +r.width.toFixed(1), h: +r.height.toFixed(1), vis: cs.visibility };
  }));
  await pt.evaluate(() => window.__city.start());
  await sleep(200);
  R.cityTouch.routeBtn = await pt.evaluate(() => {
    const el = document.getElementById('btn-route'); if (!el) return { missing: true };
    const r = el.getBoundingClientRect(); const cs = getComputedStyle(el);
    return { text: el.textContent.trim(), w: +r.width.toFixed(1), h: +r.height.toFixed(1), vis: cs.visibility, display: cs.display };
  });
  // 触屏隐藏 → 恢复
  await pt.click('#btn-hud');
  await sleep(150);
  R.cityTouch.hideHud = await pt.evaluate(() => ({ restore: getComputedStyle(document.getElementById('btn-restore-hud')).display }));
  await pt.click('#btn-restore-hud');
  await sleep(150);
  R.cityTouch.restoreHud = await pt.evaluate(() => {
    const hud = document.getElementById('hud'); return { visibility: getComputedStyle(hud).visibility, hudHidden: hud.classList.contains('hidden') };
  });
  // 城市竖屏：到家结算后旋转，不横向溢出、主按钮可及
  await pt.evaluate(() => window.__city.finish());
  await sleep(400);
  await pt.setViewportSize({ width: 390, height: 844 });
  await sleep(400);
  R.cityTouch.portrait = await pt.evaluate(() => {
    const de = document.documentElement;
    const again = document.getElementById('btn-again');
    const r = again ? again.getBoundingClientRect() : null;
    const hint = document.getElementById('rotate-hint');
    return { overflowX: de.scrollWidth - de.clientWidth, docScroll: de.scrollWidth, docClient: de.clientWidth,
      hintDisp: hint ? getComputedStyle(hint).display : null,
      again: again ? { w: +r.width.toFixed(1), h: +r.height.toFixed(1), bottom: +r.bottom.toFixed(1), vis: getComputedStyle(again).visibility } : null };
  });
  await pt.screenshot({ path: path.join(EVID, 'rt2-city-touch.png') });

  // ============ 经典 · 桌面 ============
  const ctxC = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const pc = await ctxC.newPage();
  pc.on('console', m => { if (m.type() === 'error') errors.push('classic: ' + m.text()); });
  pc.on('pageerror', e => errors.push('classic: ' + e.message));
  await pc.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1`, { waitUntil: 'load' });
  await pc.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);
  // 先开局（phase riding），店铺交互才可用
  await pc.evaluate(() => window.__play.start());
  await sleep(200);

  // 店铺层：打开 → 看一下不买
  await pc.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  const opened = await pc.evaluate(() => { const r = window.__play.interact(); return { r, shop: window.__play.shopChoice() }; });
  R.classic.shopOpen = await pc.evaluate(() => {
    const scr = document.getElementById('shop-screen');
    const cs = getComputedStyle(scr);
    const btns = [...document.querySelectorAll('#shop-choices button')].map(b => ({ text: b.textContent.trim(), h: +b.getBoundingClientRect().height.toFixed(1) }));
    return { visible: !scr.classList.contains('hidden'), display: cs.display, name: document.getElementById('shop-name').textContent, btns, cancel: !!document.getElementById('btn-shop-cancel') };
  });
  R.classic.shopWalletBefore = await pc.evaluate(() => window.__play.getState());
  // 取消（只是看看）
  await pc.evaluate(() => window.__play.cancelShop());
  await sleep(150);
  R.classic.shopLeave = await pc.evaluate(() => {
    const st = window.__play.getState();
    return { visible: !document.getElementById('shop-screen').classList.contains('hidden'), wallet: st.wallet, purchased: st.purchased, shopChoice: window.__play.shopChoice() };
  });

  // 重新打开 → 购买
  await pc.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await pc.evaluate(() => window.__play.interact());
  R.classic.shopBuy = await pc.evaluate(() => {
    const st0 = window.__play.getState();
    const r = window.__play.chooseShop(0);
    const st1 = window.__play.getState();
    return { bought: r && r.bought, wallet: [st0.wallet, st1.wallet], status: [st0.status, st1.status], purchased: st1.purchased, shopChoice: window.__play.shopChoice(), panelHidden: document.getElementById('shop-screen').classList.contains('hidden') };
  });

  // Esc 关闭店铺面板
  await pc.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await pc.evaluate(() => window.__play.interact());
  await pc.keyboard.press('Escape');
  await sleep(150);
  R.classic.shopEsc = await pc.evaluate(() => ({ shopChoice: window.__play.shopChoice(), panelHidden: document.getElementById('shop-screen').classList.contains('hidden') }));

  // 店铺打开时按暂停：先取消店铺再进暂停态（暂停面板可见即视为已暂停）；先重置到骑行态避免上一步暂停残留
  await pc.evaluate(() => window.__play.restart());
  await sleep(200);
  await pc.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await pc.evaluate(() => window.__play.interact());
  await pc.evaluate(() => window.__play.press('pause'));
  await sleep(300);
  R.classic.shopPause = await pc.evaluate(() => {
    const st = window.__play.getState();
    const pauseVisible = !document.getElementById('pause-screen').classList.contains('hidden');
    return { paused: pauseVisible, phase: st.phase, shopChoice: window.__play.shopChoice(), panelHidden: document.getElementById('shop-screen').classList.contains('hidden'), pauseVisible };
  });

  // 第一人称：后视镜/仪表/屏幕/护盾隐藏；追尾恢复
  await pc.evaluate(() => window.__play.setCamera('first'));
  await sleep(150);
  R.classic.firstPerson = await pc.evaluate(() => window.__play.getFirstPerson());
  await pc.evaluate(() => window.__play.setCamera('chase'));
  await sleep(150);
  R.classic.chasePerson = await pc.evaluate(() => window.__play.getFirstPerson());

  // 错误态重试按钮（先解除 loader 隐藏，与自检 C-14 同口径）
  R.classic.errorRetry = await pc.evaluate(() => {
    const l = document.getElementById('loader');
    l.style.display = 'flex';
    const disp = window.__play.testFail('测试加载失败（QA 探针）');
    const el = document.getElementById('loader-retry');
    if (!el) return { missing: true };
    const r = el.getBoundingClientRect(); const cs = getComputedStyle(el);
    const out = { display: cs.display, h: +r.height.toFixed(1), w: +r.width.toFixed(1), text: el.textContent.trim(), err: l.classList.contains('error') };
    l.style.display = 'none'; l.classList.remove('error');
    return out;
  });
  await pc.evaluate(() => location.reload());
  await pc.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);

  // 事件密度 / 结算事件进度：先触发并化解一个事件，再到家
  const cfg = await pc.evaluate(() => window.__play.getConfig());
  R.classic.eventConfig = { eventCount: cfg.events.length, eventTotal: cfg.values ? Object.keys(cfg.events).length : null };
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
    return { ending: h.resultEnding, chronicle: chronicleEl ? chronicleEl.textContent : '', chronicleAll: h.chronicleAll, eventVisible: h.eventVisible, hudHidden: h.hudHidden, eventsResolved: st.eventsResolved, stateChronicle: st.chronicle, resultVisible: h.resultVisible };
  });
  await pc.screenshot({ path: path.join(EVID, 'rt2-classic-result.png') });

  // toast 父节点（不在 #hud 内）
  R.classic.toastParent = await toastInfo(pc);

  // ============ 经典 · 竖屏 390×844（触屏上下文） ============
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
    const de = document.documentElement;
    const hint = document.getElementById('rotate-hint');
    const again = document.getElementById('btn-again');
    const ra = again ? again.getBoundingClientRect() : null;
    return {
      overflowX: de.scrollWidth - de.clientWidth,
      docScroll: de.scrollWidth, docClient: de.clientWidth,
      hintDisp: hint ? getComputedStyle(hint).display : null,
      hintText: hint ? hint.textContent.trim() : null,
      again: again ? { w: +ra.width.toFixed(1), h: +ra.height.toFixed(1), bottom: +ra.bottom.toFixed(1), vis: getComputedStyle(again).visibility } : null
    };
  });
  await pp.screenshot({ path: path.join(EVID, 'rt2-classic-portrait.png') });

  R.errors = errors;
  fs.writeFileSync(path.join(__dirname, 'qa-retest2-result.json'), JSON.stringify(R, null, 2));
  console.log('done. errors=', errors.length);
  await browser.close(); server.close();
}

main().catch(e => { console.error(e); process.exit(1); });
