// 临时目检探针：经典线主角模型精度（Antony 骑手/头盔/车轮/踏步）——仅用于本轮迭代调参，不算正式验收
const path = require('path');
const fs = require('fs');
const CHECKS = process.env.SZDQ_CHECKS || 'E:/深圳电鸡模拟器/web/checks';
const { chromium } = require(path.join(CHECKS, 'node_modules', 'playwright-core'));
const { REPO_ROOT, startServer } = require(path.join(CHECKS, 'static-server.cjs'));
const OUT = path.join(REPO_ROOT, '验收', 'M0', 'Web模型精度-20261220', 'probe');
fs.mkdirSync(OUT, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  const errs = [];
  page.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') errs.push(`[${m.type()}] ${m.text()}`); });
  page.on('pageerror', e => errs.push('[pageerror] ' + e.message));
  page.on('response', r => { if (r.status() >= 400) errs.push(`[http ${r.status()}] ${r.url()}`); });
  await page.goto(`${base}/index.html?seed=20261220&nosw=1&autoq=0`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });
  const info = await page.evaluate(() => ({ hero: window.__play.heroModelInfo(), stats: window.__play.stats(), fx: window.__play.heroFxInfo() }));
  console.log('INFO', JSON.stringify(info));
  // 开始 + 白天追尾
  await page.click('#btn-start', { timeout: 60000 });
  await sleep(500);
  await page.evaluate(() => { const P = window.__play; P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999); P.setClimate({ season: 'summer', time: 'day', weather: 'clear' }, true); P.teleport(-300, -7.15); P.setSpeed(0); P.setHeading(0); P.setInput({ throttle: 0, brake: 0 }); });
  await sleep(900);
  const shot = async (name) => { await page.evaluate(() => window.__play.renderNow()); await page.screenshot({ path: path.join(OUT, name) }); console.log('shot', name); };
  await shot('p01-day-chase.png');
  // 拍照模式侧视近景
  await page.evaluate(async () => { const P = window.__play; P.setPhoto(true); await new Promise(r => setTimeout(r, 400)); });
  for (const [name, az, el, dist] of [['p02-day-side.png', Math.PI / 2, 0.12, 3.2], ['p03-day-front34.png', Math.PI * 0.78, 0.18, 3.0], ['p04-day-rear34.png', Math.PI * 0.25, 0.22, 3.0]]) {
    await page.evaluate(({ az, el, dist }) => {
      const P = window.__play; const ps = P.photoState();
      P.photoOrbit(-((az - ps.az)) / 0.006, (el - ps.el) / 0.004); P.photoZoom(dist - ps.dist);
    }, { az, el, dist });
    await sleep(500);
    await shot(name);
  }
  await page.evaluate(() => { window.__play.setPhoto(false); window.__play.setCamera('chase'); });
  // 雨夜骑行
  await page.evaluate(() => { const P = window.__play; P.setWeather('night-rain'); P.teleport(-300, -7.15); P.setSpeed(16); P.setInput({ throttle: 1, steer: 0 }); });
  await sleep(900);
  await shot('p05-night-rain-chase.png');
  await page.evaluate(() => { window.__play.setPhoto(true); });
  await sleep(400);
  await page.evaluate(() => { const P = window.__play; const ps = P.photoState(); P.photoOrbit(-((Math.PI / 2) - ps.az) / 0.006, (0.12 - ps.el) / 0.004); P.photoZoom(3.0 - ps.dist); });
  await sleep(400);
  await shot('p06-night-rain-side.png');
  await page.evaluate(() => { window.__play.setPhoto(false); window.__play.setCamera('first'); });
  await sleep(500);
  await shot('p07-first-person.png');
  console.log('ERRS', JSON.stringify(errs.slice(0, 20)));
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });