// 干湿路面与电机响应对照实验台 —— 截图取证。
//
//   cd web/checks && node capture-dry-wet-lab.cjs
// 产物：web/experiments/dry-wet-motor/screenshots/*.png + result.json
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT_DIR = path.join(REPO_ROOT, 'web', 'experiments', 'dry-wet-motor', 'screenshots');

async function shoot(browser, url, out, label, after) {
  const rec = { label, url, consoleErrors: [], consoleWarnings: [], externalRequests: [], failedResponses: [] };
  const page = await browser.newPage({ viewport: { width: 1280, height: 1000 } });
  page.on('console', m => {
    if (m.type() === 'error') rec.consoleErrors.push(m.text());
    if (m.type() === 'warning') rec.consoleWarnings.push(m.text());
  });
  page.on('pageerror', e => rec.consoleErrors.push('pageerror: ' + e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(r.status() + ' ' + r.url()); });
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') rec.externalRequests.push(r.url());
  });
  await page.goto(url, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__lab && window.__lab.ready, null, { timeout: 30000 });
  await new Promise(r => setTimeout(r, 800));
  if (after) await after(page);
  await page.screenshot({ path: path.join(OUT_DIR, out), fullPage: true });
  await page.close();
  return rec;
}

(async () => {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer();
  const base = `http://127.0.0.1:${port}/web/experiments/dry-wet-motor/index.html`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const recs = [];
  recs.push(await shoot(browser, base, '干路面.png', '干路面', async page => {
    await page.evaluate(() => window.__lab.setCondition('dry'));
  }));
  recs.push(await shoot(browser, base, '暴雨.png', '暴雨', async page => {
    await page.evaluate(() => window.__lab.setCondition('storm'));
  }));
  recs.push(await shoot(browser, base, '电机参数调节.png', '电机参数调节（齿比 20 / 回收拉满）', async page => {
    await page.evaluate(() => { window.__lab.setParam('gearRatio', 20); window.__lab.setParam('regenStrength', 1); });
  }));
  await browser.close();
  server.close();

  fs.writeFileSync(path.join(OUT_DIR, 'result.json'), JSON.stringify({
    ranAt: new Date().toISOString(),
    note: '实验台数值模型截图，非引擎实测证据',
    records: recs
  }, null, 2));
  for (const r of recs) {
    console.log(`${r.label}: error ${r.consoleErrors.length} / warning ${r.consoleWarnings.length} / 外部请求 ${r.externalRequests.length} / 失败请求 ${r.failedResponses.length}`);
    for (const e of r.consoleErrors.concat(r.consoleWarnings)) console.log('   ' + e);
  }
  console.log(`截图已写入 ${OUT_DIR}`);
  process.exit(0);
})().catch(e => { console.error('脚本异常：', e); process.exit(2); });
