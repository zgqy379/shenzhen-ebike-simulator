// 诊断3：城市雨夜暂停时，雨线粒子是否冻结（不改游戏文件）
const path = require('path');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu'] });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  await page.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1&time=rain`, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);
  await page.evaluate(() => window.__city.start());
  await sleep(300);
  const snap = () => page.evaluate(() => {
    const r = window.__city._objs.rainLines;
    if (!r || !r.visible) return { visible: false };
    const arr = r.geometry.attributes.position.array;
    return { visible: true, sample: Array.from(arr.slice(0, 12)).map(v => +v.toFixed(2)) };
  });
  const before = await snap();
  await page.evaluate(() => window.__city.pause());
  await sleep(2200);
  const after = await snap();
  console.log('RAIN before', JSON.stringify(before));
  console.log('RAIN after ', JSON.stringify(after));
  if (before.visible && after.visible) {
    const delta = before.sample.map((v, i) => Math.abs(after.sample[i] - v));
    console.log('sample max delta', Math.max(...delta).toFixed(3), 'mean', (delta.reduce((a, b) => a + b, 0) / delta.length).toFixed(3));
  }
  await page.screenshot({ path: path.join(__dirname, 'evidence', 'diag3-rain-pause.png') });
  await ctx.close();
  await browser.close();
  server.close();
})().catch(e => { console.error(e); process.exit(1); });
