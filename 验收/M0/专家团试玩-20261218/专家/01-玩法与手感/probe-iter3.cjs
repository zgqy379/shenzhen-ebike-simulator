// 01-玩法与手感 · 迭代3 复测探针（只读状态/结构，不改游戏文件）
// 用法：node probe-iter3.cjs；复用 static-server + playwright-core；不引用绝对 FPS。
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));

const OUT_DIR = __dirname;
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const errors = [];
  const browser = await chromium.launch({
    channel: 'msedge', headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu']
  });
  const probe = {};

  // ---------- 经典五段 ----------
  const ctx1 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page1 = await ctx1.newPage();
  page1.on('console', m => { if (m.type() === 'error') errors.push('classic: ' + m.text()); });
  page1.on('pageerror', e => errors.push('classic: ' + e.message));

  await page1.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1`, { waitUntil: 'load' });
  await page1.waitForFunction(() => window.__play && window.__play.getState, { timeout: 8000 });

  // 四层遮罩 inert/aria 对称（初始均隐藏）
  probe.classicOverlayA11y = await page1.evaluate(() => {
    const ids = ['start-screen', 'pause-screen', 'result-screen', 'shop-screen'];
    const out = {};
    for (const id of ids) {
      const el = document.getElementById(id);
      out[id] = { hidden: el.classList.contains('hidden'), inert: el.inert, ariaHidden: el.getAttribute('aria-hidden') };
    }
    return out;
  });

  await page1.evaluate(() => window.__play.start());
  await sleep(300);

  // 店铺选择层：分层商品 + 看看
  await page1.evaluate(() => window.__play.teleport(-22, -7));
  await sleep(100);
  const shopOpen = await page1.evaluate(() => {
    const before = { wallet: window.__play.getState().wallet };
    const r = window.__play.interact();
    const panelVisible = !document.getElementById('shop-screen').classList.contains('hidden');
    return { before, r, panelVisible, shopChoice: window.__play.shopChoice() };
  });
  probe.classicShopOpen = shopOpen;

  // 只是看看：不扣钱、不计已访
  const leaveIdx = shopOpen.r.options.length - 1;
  const leaveRes = await page1.evaluate((idx) => window.__play.chooseShop(idx), leaveIdx);
  await sleep(100);
  const leaveState = await page1.evaluate(() => ({
    state: window.__play.getState(),
    panelVisible: !document.getElementById('shop-screen').classList.contains('hidden')
  }));
  probe.classicShopLeave = { leaveRes, ...leaveState };

  // 再次靠近，买第一份
  await page1.evaluate(() => window.__play.teleport(-22, -7));
  await sleep(100);
  await page1.evaluate(() => window.__play.interact());
  const buyRes = await page1.evaluate(() => window.__play.chooseShop(0));
  await sleep(100);
  const buyState = await page1.evaluate(() => ({
    state: window.__play.getState(),
    panelVisible: !document.getElementById('shop-screen').classList.contains('hidden'),
    marksText: document.getElementById('shop-marks').textContent.trim(),
    marksHtml: document.getElementById('shop-marks').innerHTML
  }));
  probe.classicShopBuy = { buyRes, ...buyState };

  // 摇杆 slider 语义 + 键盘驱动
  probe.joystickA11y = await page1.evaluate(() => {
    const joy = document.getElementById('joy-zone');
    const attrs = { role: joy.getAttribute('role'), tabindex: joy.getAttribute('tabindex'), label: joy.getAttribute('aria-label'), min: joy.getAttribute('aria-valuemin'), max: joy.getAttribute('aria-valuemax'), now: joy.getAttribute('aria-valuenow'), text: joy.getAttribute('aria-valuetext') };
    const kd = new KeyboardEvent('keydown', { code: 'ArrowLeft', bubbles: true });
    joy.dispatchEvent(kd);
    const after = { now: joy.getAttribute('aria-valuenow'), text: joy.getAttribute('aria-valuetext') };
    const ku = new KeyboardEvent('keyup', { code: 'ArrowLeft', bubbles: true });
    joy.dispatchEvent(ku);
    return { attrs, after };
  });

  await ctx1.close();

  // ---------- 真实地图 · 自由兜风 ----------
  const ctx2 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page2 = await ctx2.newPage();
  page2.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  page2.on('pageerror', e => errors.push('city: ' + e.message));

  await page2.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await page2.waitForFunction(() => window.__city && window.__city.getState, { timeout: 8000 });
  probe.cityFreeReady = await page2.evaluate(() => ({
    state: window.__city.getState(),
    goal: document.getElementById('ride-goal').textContent,
    promptEl: !!document.getElementById('city-prompt'),
    interactBtn: !!document.getElementById('btn-interact'),
    extra: document.getElementById('result-extra') ? document.getElementById('result-extra').textContent : null
  }));

  await page2.evaluate(() => window.__city.start());
  await sleep(200);

  // 打卡点 st1（s=620）
  await page2.evaluate(() => window.__city.teleport(620, 6.9));
  await sleep(180);
  probe.cityStamp1 = await page2.evaluate(() => ({
    state: window.__city.getState(),
    collect: window.__city.collectibles(),
    goal: document.getElementById('ride-goal').textContent
  }));

  // 补给站 cp1（s=1450）：提示 → 按 E 歇脚 → 不可重复
  await page2.evaluate(() => window.__city.teleport(1450, 6.9));
  await sleep(180);
  const nearStop = await page2.evaluate(() => ({
    state: window.__city.getState(),
    collect: window.__city.collectibles(),
    promptText: document.getElementById('city-prompt').textContent,
    promptVis: !document.getElementById('city-prompt').classList.contains('hidden')
  }));
  probe.cityStopNear = nearStop;
  const stop1 = await page2.evaluate(() => ({ acted: window.__city.interactStop(), collect: window.__city.collectibles(), promptVis: !document.getElementById('city-prompt').classList.contains('hidden') }));
  probe.cityStop1 = stop1;
  const stopDup = await page2.evaluate(() => ({ acted: window.__city.interactStop(), collect: window.__city.collectibles() }));
  probe.cityStopDup = stopDup;

  // 偏航 → 渐进骑回（非瞬移）；与 review 脚本同一 evaluate 内触发，避免中间帧改变偏航态
  const offNav = await page2.evaluate(() => {
    const s = window.__city.offRouteForTest(800, 40);
    const a = { st: s, text: document.getElementById('turn-text').textContent, arrow: document.getElementById('turn-arrow').textContent };
    window.__city.resetToRoute();
    const m = { st: window.__city.getState(), text: document.getElementById('turn-text').textContent, arrow: document.getElementById('turn-arrow').textContent };
    return { a, m };
  });
  probe.cityReturnA = { state: offNav.m.st, arrow: offNav.m.arrow, text: offNav.m.text, offRouteAtTrigger: offNav.a.st.offRoute };
  await sleep(700);
  probe.cityReturnMid = await page2.evaluate(() => ({ state: window.__city.getState(), arrow: document.getElementById('turn-arrow').textContent, text: document.getElementById('turn-text').textContent }));
  await sleep(2300);
  probe.cityReturnEnd = await page2.evaluate(() => ({
    state: window.__city.getState(),
    arrow: document.getElementById('turn-arrow').textContent,
    text: document.getElementById('turn-text').textContent
  }));

  // 兜风结算：额外行
  await page2.evaluate(() => window.__city.finish());
  await sleep(180);
  probe.cityFreeResult = await page2.evaluate(() => ({
    result: window.__city.getResult(),
    extra: document.getElementById('result-extra').textContent,
    resultVisible: !document.getElementById('result-screen').classList.contains('hidden')
  }));
  await ctx2.close();

  // ---------- 真实地图 · 路线挑战 ----------
  const ctx3 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page3 = await ctx3.newPage();
  page3.on('console', m => { if (m.type() === 'error') errors.push('city-ch: ' + m.text()); });
  page3.on('pageerror', e => errors.push('city-ch: ' + e.message));

  await page3.goto(`http://127.0.0.1:${port}/web/play/city.html?mode=challenge&nosw=1&lite=1`, { waitUntil: 'load' });
  await page3.waitForFunction(() => window.__city && window.__city.getState, { timeout: 8000 });
  await page3.evaluate(() => window.__city.start());
  await page3.evaluate(() => window.__city.setElapsed(1100));
  await page3.evaluate(() => window.__city.finish());
  await sleep(180);
  probe.cityChallengeResult = await page3.evaluate(() => ({
    result: window.__city.getResult(),
    best: window.__city.getBest(),
    extra: document.getElementById('result-extra').textContent,
    panelRect: (() => { const p = document.querySelector('#result-screen .panel'); if (!p) return null; const r = p.getBoundingClientRect(); return { x: Math.round(r.x), w: Math.round(r.width), text: getComputedStyle(p).textAlign }; })()
  }));
  await ctx3.close();

  await browser.close();
  server.close();
  probe.errors = errors;
  fs.writeFileSync(path.join(OUT_DIR, 'probe-iter3-result.json'), JSON.stringify(probe, null, 2), 'utf8');
  console.log('iter3 probe done; errors=' + errors.length);
}

main().catch(e => { console.error(e); process.exit(1); });
