// 复测探针（迭代1）：逐条复核第一轮 QA-01…11，不改游戏代码/他人脚本。
// 用法：node 本文件.cjs（脚本内解析 REPO_ROOT 与 playwright-core）
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));

const OUT_DIR = __dirname;
const EVID = path.join(OUT_DIR, 'evidence');
fs.mkdirSync(EVID, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

async function measure(page, ids) {
  return page.evaluate((ids) => {
    const out = {};
    for (const id of ids) {
      const el = document.getElementById(id);
      if (!el) { out[id] = { missing: true }; continue; }
      const cs = getComputedStyle(el); const r = el.getBoundingClientRect();
      out[id] = {
        opacity: cs.opacity, visibility: cs.visibility, display: cs.display,
        rect: { w: +r.width.toFixed(1), h: +r.height.toFixed(1) }, text: (el.textContent || '').trim().slice(0, 50)
      };
    }
    return out;
  }, ids);
}

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const errors = [];
  const browser = await chromium.launch({
    channel: 'msedge', headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu']
  });
  const R = { ranAt: new Date().toISOString(), city: {}, classic: {}, touch: {}, rain: {}, keyboard: {}, errors: [] };

  // ============ 城市 · 桌面 ============
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const p = await ctx.newPage();
  p.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  p.on('pageerror', e => errors.push('city: ' + e.message));

  await p.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await p.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);

  // RT-1 开始界面 HUD 隐藏（QA-04）
  R.city.startHud = await measure(p, ['hud', 'route-card', 'mini-card', 'speed-cluster', 'top-actions', 'hint-bar', 'start-screen']);
  R.city.startHudApi = await p.evaluate(() => window.__city.getHud());

  // RT-2 暂停冻结（QA-01）：车流/雨线/行人/elapsed
  await p.evaluate(() => window.__city.start());
  await sleep(300);
  const s0 = await p.evaluate(() => window.__city.freezeSample());
  await p.evaluate(() => window.__city.pause());
  await sleep(1200);
  const s1 = await p.evaluate(() => window.__city.freezeSample());
  const cmp = (a, b, key) => {
    const A = a[key] || [], B = b[key] || [];
    if (!Array.isArray(A) || !A.length) return null;
    return { maxDelta: +Math.max(...A.map((v, i) => Math.abs((B[i] ?? v) - v))).toFixed(3), meanDelta: +(A.reduce((s, v, i) => s + Math.abs((B[i] ?? v) - v), 0) / A.length).toFixed(3) };
  };
  R.city.pauseFreeze = {
    before: s0, after: s1,
    traffic: cmp(s0, s1, 'trafficS'), peds: cmp(s0, s1, 'pedsX'),
    rain: cmp(s0, s1, 'rain'), elapsed: { before: s0.elapsed, after: s1.elapsed },
    paused: await p.evaluate(() => window.__city.getState().paused)
  };
  await p.screenshot({ path: path.join(EVID, 'rt-city-pause.png') });
  await p.evaluate(() => window.__city.resume());

  // RT-3 退出确认（QA-07）+ 取消 / 确认退出（QA-09 残留）
  await p.evaluate(() => window.__city.askExit());
  await sleep(150);
  R.city.exitConfirm = await p.evaluate(() => ({
    confirmVisible: window.__city.getHud().confirmVisible,
    sub: document.getElementById('confirm-sub').textContent,
    state: window.__city.getState()
  }));
  await p.evaluate(() => window.__city.closeConfirm());
  R.city.exitCancel = await p.evaluate(() => ({ confirmVisible: window.__city.getHud().confirmVisible, paused: window.__city.getState().paused }));
  await p.evaluate(() => window.__city.askExit());
  await p.click('#btn-confirm-exit');
  await sleep(150);
  R.city.exitAfter = await p.evaluate(() => window.__city.getState());

  // RT-4 结算均速/评级/最佳（QA-03）
  async function finishCase(label, mode, elapsedSec) {
    await p.evaluate((m) => window.__city.setMode(m), mode);
    await p.evaluate(() => window.__city.start());
    await sleep(120);
    await p.evaluate((t) => window.__city.setElapsed(t), elapsedSec);
    await p.evaluate(() => window.__city.finish());
    await sleep(200);
    const r = await p.evaluate(() => ({
      texts: {
        dist: document.getElementById('r-dist').textContent,
        time: document.getElementById('r-time').textContent,
        avg: document.getElementById('r-avg').textContent,
        rating: document.getElementById('r-rating').textContent,
        label: document.getElementById('r-rating-label').textContent,
        best: document.getElementById('result-best').textContent
      },
      result: window.__city.getResult(),
      best: window.__city.getBest()
    }));
    return { label, ...r };
  }
  R.city.cases = [];
  R.city.cases.push(await finishCase('challenge-1100s-A', 'challenge', 1100));
  R.city.cases.push(await finishCase('challenge-900s-S-PB', 'challenge', 900));
  R.city.cases.push(await finishCase('free-1200s', 'free', 1200));
  R.city.cases.push(await finishCase('free-60s-clamp', 'free', 60));
  R.city.cases.push(await finishCase('free-10s-tooShort', 'free', 10));

  // RT-5 结算界面 HUD 隐藏（QA-05）
  R.city.resultHud = await measure(p, ['hud', 'route-card', 'mini-card', 'speed-cluster', 'top-actions', 'hint-bar', 'result-screen']);
  R.city.resultHudApi = await p.evaluate(() => window.__city.getHud());
  await p.screenshot({ path: path.join(EVID, 'rt-city-result.png') });

  // RT-6 隐藏界面后恢复浮钮（QA-06）
  await p.evaluate(() => window.__city.backToStart());
  await sleep(150);
  await p.evaluate(() => window.__city.start());
  await sleep(150);
  await p.click('#btn-hud');
  await sleep(150);
  R.city.hideHud = await p.evaluate(() => {
    const h = window.__city.getHud();
    return { hideHud: h.hudHidden, restoreVisible: h.restoreVisible };
  });
  await p.click('#btn-restore-hud');
  await sleep(150);
  R.city.restoreHud = await p.evaluate(() => window.__city.getHud());
  await ctx.close();

  // ============ 城市 · 触屏 ============
  const ctxT = await browser.newContext({ viewport: { width: 844, height: 390 }, deviceScaleFactor: 2, hasTouch: true });
  const pt = await ctxT.newPage();
  pt.on('console', m => { if (m.type() === 'error') errors.push('city-touch: ' + m.text()); });
  pt.on('pageerror', e => errors.push('city-touch: ' + e.message));
  await pt.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1&touch=1`, { waitUntil: 'load' });
  await pt.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);
  R.touch.topActions = await pt.evaluate(() => [...document.querySelectorAll('#top-actions button')].map(b => ({ id: b.id, text: b.textContent.trim(), rect: { w: +b.getBoundingClientRect().width.toFixed(1), h: +b.getBoundingClientRect().height.toFixed(1) } })));
  await pt.evaluate(() => window.__city.start());
  await sleep(200);
  // 触屏暂停入口（QA-02）
  await pt.click('#btn-pause');
  await sleep(200);
  R.touch.pause = await pt.evaluate(() => ({ paused: window.__city.getState().paused, pauseVisible: window.__city.getHud().pauseVisible }));
  R.touch.pauseButtons = await pt.evaluate(() => [...document.querySelectorAll('#pause-screen button')].map(b => ({ id: b.id, text: b.textContent.trim(), h: +b.getBoundingClientRect().height.toFixed(1) })));
  await pt.evaluate(() => window.__city.resume());
  // 触屏隐藏后恢复浮钮
  await pt.click('#btn-hud');
  await sleep(150);
  R.touch.hideHud = await pt.evaluate(() => ({ hideHud: window.__city.getHud().hudHidden, restoreVisible: window.__city.getHud().restoreVisible }));
  await pt.screenshot({ path: path.join(EVID, 'rt-city-touch-hide.png') });
  await pt.click('#btn-restore-hud');
  await sleep(150);
  R.touch.restoreHud = await pt.evaluate(() => window.__city.getHud());
  await ctxT.close();

  // ============ 城市 · 雨夜暂停冻结（QA-01 雨线） ============
  const ctxR = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const pr = await ctxR.newPage();
  pr.on('console', m => { if (m.type() === 'error') errors.push('rain: ' + m.text()); });
  await pr.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1&time=rain`, { waitUntil: 'load' });
  await pr.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);
  await pr.evaluate(() => window.__city.start());
  await sleep(200);
  const r0 = await pr.evaluate(() => window.__city.freezeSample());
  await pr.evaluate(() => window.__city.pause());
  await sleep(1200);
  const r1 = await pr.evaluate(() => window.__city.freezeSample());
  R.rain.pauseFreeze = { before: r0, after: r1, rain: cmp(r0, r1, 'rain'), paused: await pr.evaluate(() => window.__city.getState().paused) };
  await pr.screenshot({ path: path.join(EVID, 'rt-city-rain-pause.png') });
  await ctxR.close();

  // ============ 经典 · 桌面 ============
  const ctxK = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const pk = await ctxK.newPage();
  pk.on('console', m => { if (m.type() === 'error') errors.push('classic: ' + m.text()); });
  pk.on('pageerror', e => errors.push('classic: ' + e.message));
  await pk.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1`, { waitUntil: 'load' });
  await pk.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);

  // RT-7 开始界面焦点 / Tab 可达性（键盘透传）
  R.keyboard.startActive = await pk.evaluate(() => ({ active: document.activeElement && document.activeElement.id, tag: document.activeElement && document.activeElement.tagName }));
  const tabSeq = [];
  for (let i = 0; i < 6; i++) {
    await pk.keyboard.press('Tab');
    await sleep(60);
    tabSeq.push(await pk.evaluate(() => ({ id: document.activeElement && document.activeElement.id, tag: document.activeElement && document.activeElement.tagName, text: (document.activeElement && document.activeElement.textContent || '').trim().slice(0, 12) })));
  }
  R.keyboard.tabSeq = tabSeq;

  // RT-8 事件中直接到家：事件卡是否清理（QA-10）
  await pk.evaluate(() => window.__play.start());
  await sleep(200);
  await pk.evaluate(() => window.__play.triggerEvent('T03'));
  await sleep(150);
  await pk.evaluate(() => window.__play.finish());
  await sleep(450);
  R.classic.resultEvent = await pk.evaluate(() => ({
    hud: window.__play.getHud(),
    state: window.__play.getState(),
    bannerHidden: document.getElementById('event-banner').classList.contains('hidden'),
    eventTitle: document.getElementById('event-title').textContent
  }));
  await pk.screenshot({ path: path.join(EVID, 'rt-classic-result.png') });

  // RT-9 拍照进出视角恢复（回归）
  await pk.evaluate(() => window.__play.start());
  await sleep(150);
  await pk.evaluate(() => window.__play.setCamera('first'));
  const cam0 = await pk.evaluate(() => window.__play.getCamera().mode);
  await pk.evaluate(() => window.__play.setPhoto(true));
  const photoOn = await pk.evaluate(() => window.__play.photoState());
  await pk.evaluate(() => window.__play.setPhoto(false));
  const cam1 = await pk.evaluate(() => window.__play.getCamera().mode);
  R.classic.photoRestore = { camBefore: cam0, photoOn, camAfter: cam1, restored: cam0 === cam1 };
  await ctxK.close();

  await browser.close();
  server.close();
  R.errors = errors;
  fs.writeFileSync(path.join(OUT_DIR, 'qa-retest-result.json'), JSON.stringify(R, null, 2), 'utf8');
  console.log('retest done; errors=' + errors.length);
}

main().catch(e => { console.error(e); process.exit(1); });
