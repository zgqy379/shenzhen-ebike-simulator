// 补测：经典模式结算/暂停面板在 844×390 与 390×844 的尺寸与按钮热区
const { chromium } = require('E:/深圳电鸡模拟器/web/checks/node_modules/playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('E:/深圳电鸡模拟器/web/checks/static-server.cjs');

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const out = {};
  for (const vp of [{ key: '844x390', w: 844, h: 390 }, { key: '390x844', w: 390, h: 844 }]) {
    const ctx = await browser.newContext({ viewport: { width: vp.w, height: vp.h }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 });
    const page = await ctx.newPage();
    await page.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&touch=1`, { waitUntil: 'load', timeout: 90000 });
    await page.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(() => {});
    await sleep(800);
    await page.click('#btn-start'); await sleep(500);
    // 暂停面板
    await page.keyboard.press('Escape'); await sleep(400);
    const pause = await page.evaluate(() => {
      const panel = document.querySelector('#pause-screen .panel');
      const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#pause-screen button, #pause-screen a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 18), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return { panel: { x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height) }, btns, doc: { sh: document.documentElement.scrollHeight, ch: document.documentElement.clientHeight } };
    });
    await page.keyboard.press('Escape'); await sleep(300);
    // 结算面板
    await page.evaluate(() => window.__play.finish()); await sleep(800);
    const result = await page.evaluate(() => {
      const panel = document.querySelector('#result-screen .panel');
      const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#result-screen button, #result-screen a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 18), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      const visible = !document.getElementById('result-screen').classList.contains('hidden');
      return { visible, panel: { x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height) }, btns, doc: { sh: document.documentElement.scrollHeight, ch: document.documentElement.clientHeight } };
    });
    await page.screenshot({ path: path.join(__dirname, '..', 'shots', `classic-result-${vp.key}.png`) });
    out[vp.key] = { pause, result };
    await ctx.close();
  }
  fs.writeFileSync(path.join(__dirname, '..', 'probe-result-fit.json'), JSON.stringify(out, null, 1));
  console.log(JSON.stringify(out, null, 1));
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });
function sleep(ms) { return new Promise(r => setTimeout(r, ms)); }
