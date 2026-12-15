// 一次性取证脚本：把实验台与演示页各截一张图，同时收集控制台错误 / 警告 / 外部请求，
// 结果写进 证据/web-审查-2026-12-14/result.json。
//
//   cd web/checks && node capture-evidence.cjs
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT_DIR = path.join(REPO_ROOT, '证据', 'web-审查-2026-12-14');

async function shoot(browser, url, out, label, after) {
  const rec = { label, url, consoleErrors: [], consoleWarnings: [], externalRequests: [], failedResponses: [] };
  const page = await browser.newPage({ viewport: { width: 1280, height: 720 } });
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
  await page.waitForFunction(() => window.__proto || window.__demo, null, { timeout: 30000 });
  await new Promise(r => setTimeout(r, 2500));       // 让雨 / 反射 / 雨幕进入稳定状态
  if (after) await after(page);
  await page.screenshot({ path: path.join(OUT_DIR, out) });
  await page.close();
  return rec;
}

(async () => {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer();
  const base = `http://127.0.0.1:${port}/web`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const recs = [];
  recs.push(await shoot(browser, `${base}/index.html?weather=storm`, '实验台-暴雨.png', '实验台·暴雨预设',
    async page => { await page.keyboard.down('KeyW'); await new Promise(r => setTimeout(r, 3000)); await page.keyboard.up('KeyW'); }));
  recs.push(await shoot(browser, `${base}/demos/rain-neon/index.html`, '演示页-路口横切.png', '演示页·雨夜霓虹',
    async page => {
      await page.waitForFunction(() => window.__demo && window.__demo.ready, null, { timeout: 30000 });
      await page.evaluate(() => { window.__demo.seek(15); window.__demo.pause(true); });
      await new Promise(r => setTimeout(r, 1200));
    }));
  await browser.close();
  server.close();

  const summary = { ranAt: new Date().toISOString(), records: recs };
  fs.writeFileSync(path.join(OUT_DIR, 'result.json'), JSON.stringify(summary, null, 2));
  for (const r of recs) {
    console.log(`${r.label}: error ${r.consoleErrors.length} / warning ${r.consoleWarnings.length} / 外部请求 ${r.externalRequests.length} / 失败请求 ${r.failedResponses.length}`);
    for (const e of r.consoleErrors.concat(r.consoleWarnings)) console.log('   ' + e);
  }
  const bad = recs.some(r => r.consoleErrors.length || r.consoleWarnings.length || r.externalRequests.length || r.failedResponses.length);
  console.log(`结果已写入 ${path.join(OUT_DIR, 'result.json')}`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('脚本异常：', e); process.exit(2); });
