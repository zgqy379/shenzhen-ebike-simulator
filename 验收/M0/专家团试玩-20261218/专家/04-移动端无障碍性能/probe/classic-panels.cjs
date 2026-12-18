// 复测经典 暂停/结算 面板在两视口的适配：panel scrollHeight、按钮 rect、是否超出视口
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
    await new Promise(r => setTimeout(r, 800));
    await page.click('#btn-start'); await new Promise(r => setTimeout(r, 500));
    // 暂停面板
    await page.keyboard.press('Escape'); await new Promise(r => setTimeout(r, 400));
    const pause = await page.evaluate(() => {
      const panel = document.querySelector('#pause-screen .panel');
      const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#pause-screen button')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 16), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return { panel: { y: Math.round(r.y), h: Math.round(r.height), sh: panel.scrollHeight }, vh: innerHeight, btns };
    });
    await page.keyboard.press('Escape'); await new Promise(r => setTimeout(r, 300));
    // 结算面板
    await page.evaluate(() => window.__play.finish()); await new Promise(r => setTimeout(r, 1000));
    const result = await page.evaluate(() => {
      const scr = document.getElementById('result-screen');
      const panel = scr.querySelector('.panel');
      const r = panel.getBoundingClientRect();
      const btns = [...document.querySelectorAll('#result-screen button, #result-screen a')].map(b => { const x = b.getBoundingClientRect(); return { name: (b.textContent || '').trim().slice(0, 16), rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; });
      return { visible: !scr.classList.contains('hidden'), panel: { y: Math.round(r.y), h: Math.round(r.height), sh: panel.scrollHeight }, vh: innerHeight, btns };
    });
    await page.screenshot({ path: path.join(__dirname, '..', 'shots', `retest-classic-${vp.key}.png`) });
    out[vp.key] = { pause, result };
    await ctx.close();
  }
  fs.writeFileSync(path.join(__dirname, '..', 'retest-classic-panels.json'), JSON.stringify(out, null, 1));
  console.log(JSON.stringify(out, null, 1));
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });
