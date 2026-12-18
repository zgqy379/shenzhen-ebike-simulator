// 01-玩法与手感 · 迭代1 复测探针（只读状态/结构/叠层，不改任何游戏文件）
// 用法：node probe-retest.cjs
// 复用 web/checks 的 static-server 与 playwright-core；不引用绝对 FPS，只验证逻辑/状态/UI 结构。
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
    channel: 'msedge',
    headless: true,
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
  probe.classicReady = await page1.evaluate(() => ({
    state: window.__play.getState(), hud: window.__play.getHud(),
    onboard: localStorage.getItem('szdq_onboard_v1')
  }));

  await page1.evaluate(() => window.__play.start());
  await sleep(250);
  probe.classicAfterStart = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud(), onboard: localStorage.getItem('szdq_onboard_v1') }));

  // T03 事件卡 + 选择
  await page1.evaluate(() => window.__play.triggerEvent('T03'));
  await sleep(150);
  probe.classicEventT03 = await page1.evaluate(() => ({ event: window.__play.getEvent(), hud: window.__play.getHud() }));
  const choiceRes = await page1.evaluate(() => window.__play.choose(0));
  await sleep(150);
  const afterChoice = await page1.evaluate(() => ({
    toast: document.getElementById('toast') ? document.getElementById('toast').textContent : '',
    state: window.__play.getState(), hud: window.__play.getHud()
  }));
  probe.classicAfterChoice = { choiceRes, ...afterChoice };

  // S4 步行街推行
  await page1.evaluate(() => window.__play.teleport(-590, -7));
  await sleep(150);
  probe.classicSectionS4 = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud() }));

  // 驶入机动车道（x=3.6），观察规则预警条
  await page1.evaluate(() => window.__play.teleport(30, 3.6));
  await sleep(700);
  probe.classicOfflaneWarn = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud() }));

  // 结算
  await page1.evaluate(() => window.__play.finish());
  await sleep(150);
  probe.classicResult = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud() }));
  await ctx1.close();

  // ---------- 真实地图 · 自由兜风 ----------
  const ctx2 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page2 = await ctx2.newPage();
  page2.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  page2.on('pageerror', e => errors.push('city: ' + e.message));

  await page2.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await page2.waitForFunction(() => window.__city && window.__city.getState, { timeout: 8000 });
  probe.cityReady = await page2.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));

  await page2.evaluate(() => window.__city.start());
  await sleep(300);
  probe.cityFreeRiding = await page2.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));

  // 暂停冻结：快照两次，比对车流/雨线/行人/计时
  await page2.evaluate(() => window.__city.pause());
  const freeze1 = await page2.evaluate(() => window.__city.freezeSample());
  await sleep(600);
  const freeze2 = await page2.evaluate(() => window.__city.freezeSample());
  probe.cityPauseFreeze = { paused: true, sample1: freeze1, sample2: freeze2, unchanged: JSON.stringify(freeze1) === JSON.stringify(freeze2) };

  await page2.evaluate(() => window.__city.resume());
  await sleep(200);
  probe.cityResume = await page2.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));

  // 退出二次确认 → 取消 → 再次退出 → 确认回开始
  const ask = await page2.evaluate(() => window.__city.askExit());
  probe.cityAskExit = { confirmOpen: ask, hud: await page2.evaluate(() => window.__city.getHud()) };
  await page2.evaluate(() => window.__city.closeConfirm());
  probe.cityCloseConfirm = await page2.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));
  await page2.evaluate(() => window.__city.askExit());
  await page2.evaluate(() => { const b = document.getElementById('btn-confirm-exit'); if (b) b.click(); });
  await sleep(150);
  probe.cityAfterConfirmExit = await page2.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));
  await ctx2.close();

  // ---------- 真实地图 · 路线挑战（?mode=challenge） ----------
  const ctx3 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page3 = await ctx3.newPage();
  page3.on('console', m => { if (m.type() === 'error') errors.push('city-ch: ' + m.text()); });
  page3.on('pageerror', e => errors.push('city-ch: ' + e.message));

  await page3.goto(`http://127.0.0.1:${port}/web/play/city.html?mode=challenge&nosw=1&lite=1`, { waitUntil: 'load' });
  await page3.waitForFunction(() => window.__city && window.__city.getState, { timeout: 8000 });
  probe.cityChallengeReady = await page3.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));
  await page3.evaluate(() => window.__city.start());
  await sleep(200);
  // 18:20 = 1100s，预期评级 A、均速 25.4、写本地最佳
  await page3.evaluate(() => window.__city.setElapsed(1100));
  await page3.evaluate(() => window.__city.finish());
  await sleep(150);
  probe.cityChallengeResult = await page3.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud(), result: window.__city.getResult(), best: window.__city.getBest() }));

  // 短局（<30s）：均速应显示 —
  await page3.evaluate(() => window.__city.start());
  await page3.evaluate(() => window.__city.setElapsed(20));
  await page3.evaluate(() => window.__city.finish());
  await sleep(150);
  probe.cityShortResult = await page3.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud(), result: window.__city.getResult() }));
  await ctx3.close();

  await browser.close();
  server.close();
  probe.errors = errors;
  fs.writeFileSync(path.join(OUT_DIR, 'probe-retest-result.json'), JSON.stringify(probe, null, 2), 'utf8');
  console.log('retest probe done; errors=' + errors.length);
}

main().catch(e => { console.error(e); process.exit(1); });
