// 临时性能探针：与 play-smoke 同点（-260,-7.0，白天晴，油门 2.5 s）× 连续采样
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
  page.on('console', m => { if (m.type() === 'error') errs.push(m.text()); });
  await page.goto(`${base}/index.html?seed=20261220&nosw=1&autoq=0`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });
  const m0 = await page.evaluate(() => window.__play.stats());
  console.log('MENU', JSON.stringify({ fps: +m0.fps.toFixed(1), calls: m0.calls, tris: m0.tris, climate: m0.climate }));
  await page.click('#btn-start', { timeout: 60000 });
  await sleep(600);
  await page.evaluate(() => { const P = window.__play; P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999); P.setClimate({ season: 'summer', time: 'day', weather: 'clear' }, true); P.teleport(-260, -7.0); P.setHeading(0); P.setInput({ throttle: 1, steer: 0 }); });
  for (let i = 0; i < 5; i++) { await sleep(1000); const s = await page.evaluate(() => window.__play.stats()); console.log('T' + (i + 1), JSON.stringify({ fps: +s.fps.toFixed(1), calls: s.calls, tris: s.tris, deg: s.autoDegraded, cam: s.camera })); }
  await page.screenshot({ path: path.join(OUT, 'perf-day-clear.png') });
  await page.evaluate(() => { const P = window.__play; P.setWeather('night-rain'); });
  await sleep(1200);
  for (let i = 0; i < 3; i++) { await sleep(1000); const s = await page.evaluate(() => window.__play.stats()); console.log('RAIN' + (i + 1), JSON.stringify({ fps: +s.fps.toFixed(1), calls: s.calls, tris: s.tris, deg: s.autoDegraded })); }
  console.log('ERRS', errs.length);
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });