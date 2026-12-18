// 05-技术QA · 探索性探针（只读状态/结构/叠层，不改任何游戏文件）
// 用法：在 web/checks 目录下  node ..\验收\M0\专家团试玩-20261218\专家\05-技术QA\qa-probe.cjs
// 或直接： node 本文件.cjs（脚本内自动解析 REPO_ROOT 与 playwright-core）
// 不引用绝对 FPS；只验证逻辑/状态/叠层/文案自洽。
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));

const OUT_DIR = __dirname;
const EVID = path.join(OUT_DIR, 'evidence');
fs.mkdirSync(EVID, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

// 采集一组 UI 元素的可见性（computed opacity / display / rect / 文本）
async function collectUi(page, ids) {
  return page.evaluate((ids) => {
    const out = {};
    for (const id of ids) {
      const el = document.getElementById(id);
      if (!el) { out[id] = { missing: true }; continue; }
      const cs = getComputedStyle(el);
      const r = el.getBoundingClientRect();
      out[id] = {
        opacity: cs.opacity, display: cs.display, visibility: cs.visibility,
        pointerEvents: cs.pointerEvents,
        rect: { x: +r.x.toFixed(1), y: +r.y.toFixed(1), w: +r.width.toFixed(1), h: +r.height.toFixed(1) },
        text: (el.textContent || '').trim().slice(0, 60)
      };
    }
    return out;
  }, ids);
}

async function collectButtons(page, rootId) {
  return page.evaluate((rootId) => {
    const root = document.getElementById(rootId) || document.body;
    const btns = [...root.querySelectorAll('button')].map(b => {
      const cs = getComputedStyle(b); const r = b.getBoundingClientRect();
      return { text: (b.textContent || '').trim(), id: b.id || '', visible: cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0 && r.width > 0, rect: { w: +r.width.toFixed(1), h: +r.height.toFixed(1) } };
    });
    return btns;
  }, rootId);
}

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const errors = [];
  const browser = await chromium.launch({
    channel: 'msedge', headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu']
  });

  const probe = { ranAt: new Date().toISOString(), city: {}, classic: {}, touch: {}, errors: [] };

  // ============ 城市 · 桌面 ============
  const ctxC = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const pc = await ctxC.newPage();
  pc.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  pc.on('pageerror', e => errors.push('city: ' + e.message));

  await pc.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await pc.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);

  // C-A1 开始界面：HUD 各部件是否仍可见（叠层/互斥）
  probe.city.a1_startHud = await collectUi(pc, ['hud', 'route-card', 'mini-card', 'speed-cluster', 'top-actions', 'hint-bar', 'start-screen', 'result-screen']);
  probe.city.a1_state = await pc.evaluate(() => window.__city.getState());
  probe.city.a1_hudApi = await pc.evaluate(() => window.__city.getHud());
  await pc.screenshot({ path: path.join(EVID, 'city-a1-start.png') });

  // C-A2 进入骑行 → 暂停 → 观察车流/行人是否冻结
  await pc.evaluate(() => window.__city.start());
  await sleep(500);
  const snapBefore = await pc.evaluate(() => {
    const t = window.__city._objs.traffic;
    const p = window.__city._objs.peds;
    return {
      traffic: t.items.map(i => +i.s.toFixed(3)),
      peds: p.items.map(i => (+i.holder.position.z).toFixed(2)),
      hero: { s: +window.__city.getState().s.toFixed(2), elapsed: window.__city.getState().elapsed }
    };
  });
  await pc.evaluate(() => window.__city.pause());
  await sleep(2600);
  const snapAfter = await pc.evaluate(() => {
    const t = window.__city._objs.traffic;
    const p = window.__city._objs.peds;
    return {
      traffic: t.items.map(i => +i.s.toFixed(3)),
      peds: p.items.map(i => (+i.holder.position.z).toFixed(2)),
      hero: { s: +window.__city.getState().s.toFixed(2), elapsed: window.__city.getState().elapsed },
      paused: window.__city.getState().paused,
      rainVisible: window.__city._objs.rainLines ? window.__city._objs.rainLines.visible : null
    };
  });
  const deltas = snapBefore.traffic.map((v, i) => Math.abs(snapAfter.traffic[i] - v));
  const pedDeltas = snapBefore.peds.map((v, i) => Math.abs(snapAfter.peds[i] - v));
  probe.city.a2_pauseFreeze = {
    before: snapBefore, after: snapAfter,
    trafficMaxDelta: +Math.max(...deltas).toFixed(3),
    trafficMeanDelta: +(deltas.reduce((a, b) => a + b, 0) / deltas.length).toFixed(3),
    pedsMaxDelta: +Math.max(...pedDeltas).toFixed(3),
    pedsMeanDelta: +(pedDeltas.reduce((a, b) => a + b, 0) / pedDeltas.length).toFixed(3)
  };
  await pc.screenshot({ path: path.join(EVID, 'city-a2-pause.png') });

  // C-A3 恢复 → 传送终点 → 结算：读数与 HUD 残留
  await pc.evaluate(() => window.__city.resume());
  await sleep(200);
  await pc.evaluate(() => { const st = window.__city.getState(); window.__city.teleport(st.total - 39); });
  await sleep(200);
  await pc.evaluate(() => window.__city.finish());
  await sleep(400);
  probe.city.a3_result = await pc.evaluate(() => ({
    state: window.__city.getState(),
    hud: window.__city.getHud(),
    texts: {
      dist: document.getElementById('r-dist') ? document.getElementById('r-dist').textContent : null,
      time: document.getElementById('r-time') ? document.getElementById('r-time').textContent : null,
      avg: document.getElementById('r-avg') ? document.getElementById('r-avg').textContent : null
    },
    bodyClass: document.body.className
  }));
  probe.city.a3_resultHud = await collectUi(pc, ['hud', 'route-card', 'mini-card', 'speed-cluster', 'top-actions', 'hint-bar', 'result-screen']);
  // 均速口径复核：total km / (elapsed h)
  probe.city.a3_avgRecompute = await pc.evaluate(() => {
    const s = window.__city.getState();
    return { totalKm: +(s.total / 1000).toFixed(2), elapsedSec: s.elapsed, impliedKmh: +((s.total / 1000) / Math.max(1, s.elapsed) * 3600).toFixed(1) };
  });
  await pc.screenshot({ path: path.join(EVID, 'city-a3-result.png') });

  // C-A4 再骑一次后状态是否清零；退出是否直接丢进度且不清状态
  await pc.evaluate(() => window.__city.start());
  await sleep(200);
  probe.city.a4_afterReplay = await pc.evaluate(() => window.__city.getState());
  await pc.evaluate(() => { const b = document.getElementById('btn-exit'); if (b) b.click(); });
  await sleep(200);
  probe.city.a4_afterExit = await pc.evaluate(() => window.__city.getState());
  await ctxC.close();

  // ============ 城市 · 触屏（?touch=1） ============
  const ctxT = await browser.newContext({ viewport: { width: 844, height: 390 }, deviceScaleFactor: 2, hasTouch: true });
  const pt = await ctxT.newPage();
  pt.on('console', m => { if (m.type() === 'error') errors.push('city-touch: ' + m.text()); });
  pt.on('pageerror', e => errors.push('city-touch: ' + e.message));
  await pt.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1&touch=1`, { waitUntil: 'load' });
  await pt.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);

  probe.touch.b1_topActions = await collectButtons(pt, 'top-actions');
  probe.touch.b1_bodyClass = await pt.evaluate(() => document.body.className);
  await pt.evaluate(() => window.__city.start());
  await sleep(300);
  probe.touch.b2_rideButtons = await collectButtons(pt, 'hud');
  // 触屏点「隐藏界面 H」后：是否还留可见控件可恢复
  await pt.evaluate(() => { const b = document.getElementById('btn-hud'); if (b) b.click(); });
  await sleep(200);
  probe.touch.b3_afterHide = await pt.evaluate(() => ({
    bodyClass: document.body.className,
    visibleButtons: [...document.querySelectorAll('button')].map(b => {
      const cs = getComputedStyle(b); const r = b.getBoundingClientRect();
      return { text: (b.textContent || '').trim(), id: b.id || '', visible: cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0 && r.width > 0 };
    }).filter(x => x.visible)
  }));
  await pt.screenshot({ path: path.join(EVID, 'city-b3-touch-hidden.png') });
  await ctxT.close();

  // ============ 经典五段 · 桌面 ============
  const ctxK = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const pk = await ctxK.newPage();
  pk.on('console', m => { if (m.type() === 'error') errors.push('classic: ' + m.text()); });
  pk.on('pageerror', e => errors.push('classic: ' + e.message));

  await pk.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1`, { waitUntil: 'load' });
  await pk.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);

  // K-A1 开始界面 HUD 叠层
  probe.classic.a1_startHud = await collectUi(pk, ['hud', 'route-card', 'telemetry', 'top-right', 'touch-ui', 'start-screen']);
  probe.classic.a1_hudApi = await pk.evaluate(() => window.__play.getHud());

  // K-A2 拍照进出视角是否恢复
  await pk.evaluate(() => window.__play.start());
  await sleep(300);
  await pk.evaluate(() => window.__play.setCamera('first'));
  const cam0 = await pk.evaluate(() => window.__play.getCamera().mode);
  await pk.evaluate(() => window.__play.setPhoto(true));
  const photoOn = await pk.evaluate(() => window.__play.photoState());
  await pk.evaluate(() => window.__play.setPhoto(false));
  const cam1 = await pk.evaluate(() => window.__play.getCamera().mode);
  probe.classic.a2_photoRestore = { camBefore: cam0, photoOn, camAfter: cam1, restored: cam0 === cam1 };
  await pk.screenshot({ path: path.join(EVID, 'classic-a2-photo.png') });

  // K-A3 事件中暂停：事件倒计时是否冻结
  await pk.evaluate(() => window.__play.triggerEvent('T03'));
  await sleep(150);
  const ev0 = await pk.evaluate(() => window.__play.getEvent());
  await pk.evaluate(() => window.__play.pause());
  await sleep(1500);
  const ev1 = await pk.evaluate(() => ({ event: window.__play.getEvent(), hud: window.__play.getHud() }));
  await pk.evaluate(() => window.__play.resume());
  probe.classic.a3_eventPauseFreeze = {
    timerBefore: ev0 ? ev0.timer : null,
    timerAfter: ev1.event ? ev1.event.timer : null,
    pauseVisible: ev1.hud.pauseVisible
  };

  // K-A4 结算：店铺提示残留 / HUD 隐藏 / 读数
  await pk.evaluate(() => window.__play.teleport(-704, -7));
  await sleep(700);
  const shopBefore = await pk.evaluate(() => window.__play.getHud());
  await pk.evaluate(() => window.__play.finish());
  await sleep(450);
  const afterFinish = await pk.evaluate(() => ({
    hud: window.__play.getHud(),
    state: window.__play.getState(),
    bodyClass: document.body.className,
    resultText: document.getElementById('result-ending') ? document.getElementById('result-ending').textContent : null
  }));
  probe.classic.a4_result = {
    shopPromptBeforeFinish: { visible: shopBefore.shopPromptVisible, text: shopBefore.shopPromptText },
    afterFinish: afterFinish,
    hudComputed: await collectUi(pk, ['hud', 'shop-prompt', 'result-screen'])
  };
  await pk.screenshot({ path: path.join(EVID, 'classic-a4-result.png') });

  // K-A5 非法存档码导入：是否给出可读报错且不崩
  const imp = await pk.evaluate(() => window.__play.importSaveCode('SZDQ1-notvalid.xx'));
  await sleep(150);
  probe.classic.a5_importInvalid = await pk.evaluate((imp) => ({
    result: imp,
    toast: document.getElementById('toast') ? document.getElementById('toast').textContent : '',
    toastClass: document.getElementById('toast') ? document.getElementById('toast').className : ''
  }), imp);
  await ctxK.close();

  await browser.close();
  server.close();

  probe.errors = errors;
  fs.writeFileSync(path.join(OUT_DIR, 'qa-probe-result.json'), JSON.stringify(probe, null, 2), 'utf8');
  console.log('QA probe done; errors=' + errors.length);
}

main().catch(e => { console.error(e); process.exit(1); });
