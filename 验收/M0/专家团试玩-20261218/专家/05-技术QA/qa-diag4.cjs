// 诊断4：雨夜暂停后连续采样，确认是否完全冻结（排除单帧残留）；并验证暂停遮罩阻断按钮穿透
const path = require('path');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu'] });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  const errs = []; page.on('pageerror', e => errs.push(e.message));

  // 雨夜
  await page.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1&time=rain`, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);
  await page.evaluate(() => window.__city.start());
  await sleep(300);
  await page.evaluate(() => window.__city.pause());
  await sleep(200);
  const samples = [];
  for (let i = 0; i < 3; i++) {
    samples.push(await page.evaluate(() => window.__city.freezeSample()));
    await sleep(600);
  }
  const d = (a, b, k) => {
    const A = a[k] || [], B = b[k] || [];
    if (!A.length) return null;
    return +Math.max(...A.map((v, i) => Math.abs((B[i] ?? v) - v))).toFixed(3);
  };
  console.log('RAIN samples', JSON.stringify(samples, null, 1));
  console.log('RAIN s1->s2 max deltas', JSON.stringify({ traffic: d(samples[1], samples[2], 'trafficS'), rain: d(samples[1], samples[2], 'rain'), peds: d(samples[1], samples[2], 'pedsX') }));
  console.log('RAIN elapsed', samples.map(s => s.elapsed));

  // 白天暂停：遮罩是否阻断顶部按钮穿透；点画质不应改变画质
  await page.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__city && window.__city.getState, { timeout: 60000 });
  await sleep(300);
  await page.evaluate(() => window.__city.start());
  await sleep(200);
  const q0 = await page.evaluate(() => window.__city.getQuality());
  await page.evaluate(() => window.__city.pause());
  await sleep(200);
  await page.click('#btn-quality').catch(() => {});
  await sleep(150);
  const q1 = await page.evaluate(() => window.__city.getQuality());
  console.log('QUALITY before/after paused click', q0, q1, 'blocked=', q0 === q1);
  // 暂停面板按钮可见且可点
  const pauseBtns = await page.evaluate(() => [...document.querySelectorAll('#pause-screen button')].map(b => ({ id: b.id, t: b.textContent.trim(), vis: getComputedStyle(b).visibility })));
  console.log('PAUSE buttons', JSON.stringify(pauseBtns));
  await page.screenshot({ path: path.join(__dirname, 'evidence', 'rt-pause-blocked.png') });

  console.log('errors', errs);
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });
