// 迭代3 补测：经典骑行态踏板/摇杆/鸣笛 与事件卡的矩形重叠（横屏/竖屏）
const { chromium } = require('E:/深圳电鸡模拟器/web/checks/node_modules/playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('E:/深圳电鸡模拟器/web/checks/static-server.cjs');
const OUT = path.join(__dirname, '..');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const out = {};
  for (const vp of [{ key: '844x390', w: 844, h: 390 }, { key: '390x844', w: 390, h: 844 }]) {
    const ctx = await browser.newContext({ viewport: { width: vp.w, height: vp.h }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 });
    const page = await ctx.newPage();
    await page.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&touch=1`, { waitUntil: 'load', timeout: 90000 });
    await page.waitForFunction(() => window.__play && (window.__play.ready || window.__play.error), null, { timeout: 120000 }).catch(() => {});
    await sleep(1000);
    await page.click('#btn-start'); await sleep(500);
    await page.keyboard.down('KeyW'); await sleep(800); await page.keyboard.up('KeyW');
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.triggerEvent('T03'); });
    await sleep(600);
    const data = await page.evaluate(() => {
      const b = document.getElementById('event-banner').getBoundingClientRect();
      const ids = ['btn-throttle', 'btn-brake', 'btn-horn', 'joy-zone'];
      const pads = ids.map(id => { const el = document.getElementById(id); if (!el) return null; const x = el.getBoundingClientRect(); return { id, rect: { x: Math.round(x.x), y: Math.round(x.y), w: Math.round(x.width), h: Math.round(x.height) } }; }).filter(Boolean);
      const banner = { x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height) };
      const overlap = pads.map(p => { const q = banner; const qr = q.x + q.w, qb = q.y + q.h; const pr = p.rect.x + p.rect.w, pb = p.rect.y + p.rect.h; const ox = Math.max(0, Math.min(qr, pr) - Math.max(q.x, p.rect.x)); const oy = Math.max(0, Math.min(qb, pb) - Math.max(q.y, p.rect.y)); return { id: p.id, area: Math.round(ox * oy), pad: p.rect }; });
      return { banner, overlap };
    });
    out[vp.key] = data;
    await ctx.close();
  }
  fs.writeFileSync(path.join(OUT, 'retest3-pad-overlap.json'), JSON.stringify(out, null, 1));
  console.log(JSON.stringify(out, null, 1));
  await browser.close(); server.close();
})().catch(e => { console.error(e); process.exit(1); });
