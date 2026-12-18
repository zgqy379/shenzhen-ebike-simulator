// 诊断2：非 lite 正式路径下，事件卡打开时直接到家，结算界面是否残留事件卡 / HUD
const path = require('path');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu'] });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  await page.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1`, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
  await page.evaluate(() => window.__play.start());
  await sleep(200);
  await page.evaluate(() => window.__play.triggerEvent('T03'));
  await sleep(200);
  const before = await page.evaluate(() => ({ event: window.__play.getEvent(), hud: window.__play.getHud() }));
  await page.evaluate(() => window.__play.finish());
  await sleep(900);
  const after = await page.evaluate(() => ({
    state: window.__play.getState(),
    hud: window.__play.getHud(),
    resultHidden: document.getElementById('result-screen').classList.contains('hidden'),
    hudClass: document.getElementById('hud').className,
    hudOpacity: getComputedStyle(document.getElementById('hud')).opacity,
    bannerHidden: document.getElementById('event-banner').classList.contains('hidden'),
    bannerTitle: document.getElementById('event-title').textContent,
    bannerText: document.getElementById('event-desc').textContent
  }));
  console.log('BEFORE', JSON.stringify(before, null, 2));
  console.log('AFTER', JSON.stringify(after, null, 2));
  await page.screenshot({ path: path.join(__dirname, 'evidence', 'diag2-classic-event-residue.png') });
  await ctx.close();
  await browser.close();
  server.close();
})().catch(e => { console.error(e); process.exit(1); });
