const { chromium } = require('E:/深圳电鸡模拟器/web/checks/node_modules/playwright-core');
const { REPO_ROOT, startServer } = require('E:/深圳电鸡模拟器/web/checks/static-server.cjs');
(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  for (const vp of [{ key: '844x390', w: 844, h: 390 }, { key: '390x844', w: 390, h: 844 }]) {
    const ctx = await browser.newContext({ viewport: { width: vp.w, height: vp.h }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 });
    const page = await ctx.newPage();
    await page.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&touch=1`, { waitUntil: 'load', timeout: 90000 });
    await page.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(() => {});
    await new Promise(r => setTimeout(r, 800));
    await page.click('#btn-start'); await new Promise(r => setTimeout(r, 500));
    const st0 = await page.evaluate(() => window.__play.getState().phase);
    await page.evaluate(() => window.__play.finish());
    await new Promise(r => setTimeout(r, 1000));
    const dbg = await page.evaluate(() => {
      const s = document.getElementById('result-screen');
      const cs = getComputedStyle(s);
      const panel = s.querySelector('.panel');
      const pr = panel.getBoundingClientRect();
      const btns = [...s.querySelectorAll('button, a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 16), y: Math.round(x.y), h: Math.round(x.height), w: Math.round(x.width) }; });
      return { phase: window.__play.getState().phase, cls: s.className, display: cs.display, overflowY: cs.overflowY, panel: { y: Math.round(pr.y), h: Math.round(pr.height), sh: panel.scrollHeight }, btns };
    });
    console.log(vp.key, 'startPhase=', st0, JSON.stringify(dbg, null, 1));
    await ctx.close();
  }
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });
