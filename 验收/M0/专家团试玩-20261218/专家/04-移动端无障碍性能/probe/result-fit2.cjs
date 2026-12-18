// 聚焦复测：经典结算面板在两视口的可见性、面板/按钮 rect、内容溢出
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
    await page.evaluate(() => window.__play.finish()); await sleep(1000);
    const res = await page.evaluate(() => {
      const screen = document.getElementById('result-screen');
      const panel = screen.querySelector('.panel');
      const pr = panel ? panel.getBoundingClientRect() : null;
      const btns = [...screen.querySelectorAll('button, a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 18), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return {
        visible: !screen.classList.contains('hidden'),
        panel: pr ? { x: Math.round(pr.x), y: Math.round(pr.y), w: Math.round(pr.width), h: Math.round(pr.height) } : null,
        btns,
        doc: { sh: document.documentElement.scrollHeight, ch: document.documentElement.clientHeight },
        screenScroll: { sh: screen.scrollHeight, ch: screen.clientHeight }
      };
    });
    await page.screenshot({ path: path.join(__dirname, '..', 'shots', `classic-result2-${vp.key}.png`) });
    out[vp.key] = res;
    await ctx.close();
  }
  fs.writeFileSync(path.join(__dirname, '..', 'probe-result-fit2.json'), JSON.stringify(out, null, 1));
  console.log(JSON.stringify(out, null, 1));
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });
function sleep(ms) { return new Promise(r => setTimeout(r, ms)); }
