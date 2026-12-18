const path = require('path');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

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
  await p.evaluate(() => window.__play.triggerEvent('R01'));
  await sleep(200);
  const ev = await p.evaluate(() => window.__play.getEvent());
  console.log('EVENT', JSON.stringify(ev));
  await p.evaluate(() => window.__play.choose(0));
  await sleep(200);
  await p.evaluate(() => window.__play.teleport(-795));
  await p.evaluate(() => window.__play.finish());
  await sleep(300);
  const res = await p.evaluate(() => {
    const hud = document.getElementById('hud');
    return {
      phase: window.__play.getState().phase,
      resultVisible: !document.getElementById('result-screen').classList.contains('hidden'),
      hudClass: hud.className,
      hudHidden: hud.classList.contains('hidden'),
      chronicle: document.getElementById('result-chronicle') ? document.getElementById('result-chronicle').textContent : null,
      chronicleAll: document.getElementById('result-chronicle-all') ? document.getElementById('result-chronicle-all').textContent : null,
      ending: document.getElementById('result-ending').textContent
    };
  });
  console.log('RESULT', JSON.stringify(res, null, 1));

  // 店铺 → 暂停路径
  await p.evaluate(() => window.__play.restart());
  await sleep(200);
  await p.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  const op = await p.evaluate(() => window.__play.interact());
  console.log('SHOP OPEN', JSON.stringify(op));
  await p.evaluate(() => window.__play.press('pause'));
  await sleep(300);
  const sp = await p.evaluate(() => {
    const st = window.__play.getState();
    return { phase: st.phase, paused: st.phase === 'paused', shopChoice: window.__play.shopChoice(), panelHidden: document.getElementById('shop-screen').classList.contains('hidden'), pauseVisible: !document.getElementById('pause-screen').classList.contains('hidden') };
  });
  console.log('SHOP+PAUSE', JSON.stringify(sp));

  // 再开店铺 → Esc 关闭
  await p.evaluate(() => window.__play.restart());
  await sleep(200);
  await p.evaluate(() => window.__play.teleport(-22));
  await sleep(150);
  await p.evaluate(() => window.__play.interact());
  await p.keyboard.press('Escape');
  await sleep(200);
  const esc = await p.evaluate(() => ({ shopChoice: window.__play.shopChoice(), panelHidden: document.getElementById('shop-screen').classList.contains('hidden') }));
  console.log('SHOP ESC', JSON.stringify(esc));
  console.log('errors', errs);
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });
