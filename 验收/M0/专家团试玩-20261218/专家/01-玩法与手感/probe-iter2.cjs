// 01-玩法与手感 · 迭代2 复测探针（只读状态/结构，不改游戏文件）
// 用法：node probe-iter2.cjs；复用 static-server + playwright-core；不引用绝对 FPS。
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
  probe.classicReady = await page1.evaluate(() => ({ onboard: window.__play.getOnboard(), state: window.__play.getState(), hud: window.__play.getHud() }));

  await page1.evaluate(() => window.__play.start());
  await sleep(300);
  probe.classicAfterStart = await page1.evaluate(() => ({ onboard: window.__play.getOnboard(), state: window.__play.getState(), hud: window.__play.getHud() }));

  // 店铺选择层：先看「只是看看」
  await page1.evaluate(() => window.__play.teleport(-22, -7));
  await sleep(100);
  const shopOpen = await page1.evaluate(() => { const r = window.__play.interact(); return { r, shopChoice: window.__play.shopChoice(), wallet: window.__play.getState().wallet, panelVisible: !document.getElementById('shop-screen').classList.contains('hidden') }; });
  probe.classicShopOpen = shopOpen;
  const leaveRes = await page1.evaluate(() => window.__play.chooseShop(1));
  await sleep(100);
  const leaveState = await page1.evaluate(() => ({ state: window.__play.getState(), panelVisible: !document.getElementById('shop-screen').classList.contains('hidden') }));
  probe.classicShopLeave = { leaveRes, ...leaveState };

  // 再次靠近店铺，买一份
  await page1.evaluate(() => window.__play.teleport(-22, -7));
  await sleep(100);
  await page1.evaluate(() => window.__play.interact());
  const buyRes = await page1.evaluate(() => window.__play.chooseShop(0));
  await sleep(100);
  const buyState = await page1.evaluate(() => ({ state: window.__play.getState(), panelVisible: !document.getElementById('shop-screen').classList.contains('hidden') }));
  probe.classicShopBuy = { buyRes, ...buyState };

  // 第一人称构件显隐
  await page1.evaluate(() => window.__play.setCamera('first'));
  await sleep(100);
  probe.firstPerson = await page1.evaluate(() => window.__play.getFirstPerson());
  await page1.evaluate(() => window.__play.setCamera('chase'));
  await sleep(100);
  probe.chaseCamera = await page1.evaluate(() => window.__play.getFirstPerson());

  // 规则预警 + 结算清理
  await page1.evaluate(() => window.__play.teleport(30, 3.6));
  await sleep(700);
  probe.classicOfflaneWarn = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud() }));
  await page1.evaluate(() => window.__play.finish());
  await sleep(150);
  probe.classicResult = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud(), chronicleAll: document.getElementById('result-chronicle-all').textContent }));
  await ctx1.close();

  // ---------- 真实地图 · 自由兜风 ----------
  const ctx2 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page2 = await ctx2.newPage();
  page2.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  page2.on('pageerror', e => errors.push('city: ' + e.message));

  await page2.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await page2.waitForFunction(() => window.__city && window.__city.getState, { timeout: 8000 });
  probe.cityFreeReady = await page2.evaluate(() => ({
    state: window.__city.getState(), hud: window.__city.getHud(),
    timerDisplay: getComputedStyle(document.getElementById('ride-timer')).display,
    routeBtn: !!document.getElementById('btn-route')
  }));

  await page2.evaluate(() => window.__city.start());
  await sleep(200);
  const off = await page2.evaluate(() => window.__city.offRouteForTest(800, 40));
  await sleep(100);
  probe.cityOffRoute = await page2.evaluate(() => ({ state: window.__city.getState(), turn: { arrow: document.getElementById('turn-arrow').textContent, text: document.getElementById('turn-text').textContent } }));
  await page2.evaluate(() => window.__city.resetToRoute());
  await sleep(100);
  probe.cityBackOnRoute = await page2.evaluate(() => ({ state: window.__city.getState() }));
  await ctx2.close();

  // ---------- 真实地图 · 路线挑战 ----------
  const ctx3 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page3 = await ctx3.newPage();
  page3.on('console', m => { if (m.type() === 'error') errors.push('city-ch: ' + m.text()); });
  page3.on('pageerror', e => errors.push('city-ch: ' + e.message));

  await page3.goto(`http://127.0.0.1:${port}/web/play/city.html?mode=challenge&nosw=1&lite=1`, { waitUntil: 'load' });
  await page3.waitForFunction(() => window.__city && window.__city.getState, { timeout: 8000 });
  probe.cityChallengeReady = await page3.evaluate(() => ({
    state: window.__city.getState(), hud: window.__city.getHud(),
    timerDisplay: getComputedStyle(document.getElementById('ride-timer')).display
  }));
  await page3.evaluate(() => window.__city.start());
  await page3.evaluate(() => window.__city.setElapsed(1100));
  await page3.evaluate(() => window.__city.finish());
  await sleep(150);
  probe.cityChallengeResult = await page3.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud(), result: window.__city.getResult(), best: window.__city.getBest() }));
  await ctx3.close();

  await browser.close();
  server.close();
  probe.errors = errors;
  fs.writeFileSync(path.join(OUT_DIR, 'probe-iter2-result.json'), JSON.stringify(probe, null, 2), 'utf8');
  console.log('iter2 probe done; errors=' + errors.length);
}

main().catch(e => { console.error(e); process.exit(1); });
