const path = require('path');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const snap = (p, tag) => p.evaluate((tag) => {
  const st = window.__play.getState();
  return { tag, phase: st.phase, shopChoice: !!window.__play.shopChoice(),
    panelHidden: document.getElementById('shop-screen').classList.contains('hidden'),
    pauseVisible: !document.getElementById('pause-screen').classList.contains('hidden'),
    activeEvent: !!window.__play.getEvent() };
}, tag);

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu'] });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const p = await ctx.newPage();
  const errs = []; p.on('pageerror', e => errs.push(e.message));
  await p.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1`, { waitUntil: 'load' });
  await p.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await sleep(300);
  await p.evaluate(() => window.__play.start());
  await sleep(200);

  await p.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await p.evaluate(() => window.__play.interact());
  console.log('1 open', JSON.stringify(await snap(p, 'open')));
  await p.evaluate(() => window.__play.cancelShop());
  await sleep(150);
  console.log('2 leave', JSON.stringify(await snap(p, 'leave')));

  await p.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await p.evaluate(() => window.__play.interact());
  await p.evaluate(() => window.__play.chooseShop(0));
  await sleep(150);
  console.log('3 buy', JSON.stringify(await snap(p, 'buy')));

  await p.evaluate(() => window.__play.restart());
  await sleep(200);
  await p.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await p.evaluate(() => window.__play.interact());
  await p.keyboard.press('Escape');
  await sleep(200);
  console.log('4 esc', JSON.stringify(await snap(p, 'esc')));

  await p.evaluate(() => window.__play.restart());
  await sleep(200);
  await p.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  const op = await p.evaluate(() => window.__play.interact());
  console.log('5 interact ret', JSON.stringify(op));
  await p.evaluate(() => window.__play.press('pause'));
  await sleep(300);
  console.log('6 pause', JSON.stringify(await snap(p, 'pause')));
  // 再试真实 Esc
  await p.evaluate(() => window.__play.restart());
  await sleep(200);
  await p.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await p.evaluate(() => window.__play.interact());
  await p.keyboard.press('Escape');
  await sleep(200);
  console.log('7 esc2', JSON.stringify(await snap(p, 'esc2')));
  console.log('errors', errs);
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });
