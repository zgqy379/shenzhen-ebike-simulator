// 临时调试：加载页面并打印控制台输出与 __lab 状态
const { chromium } = require('playwright-core');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const url = `http://127.0.0.1:${port}/web/experiments/light-road-matrix/index.html`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
  page.on('console', m => console.log('[console:' + m.type() + ']', m.text()));
  page.on('pageerror', e => console.log('[pageerror]', e.message, e.stack));
  page.on('requestfailed', r => console.log('[reqfail]', r.url(), r.failure() && r.failure().errorText));
  page.on('response', r => { if (r.status() >= 400) console.log('[http]', r.status(), r.url()); });
  await page.goto(url, { waitUntil: 'load' });
  await page.waitForTimeout(4000);
  const s = await page.evaluate(() => ({
    hasLab: !!window.__lab,
    ready: window.__lab && window.__lab.ready,
    check: window.__lab && window.__lab.check,
    state: window.__lab && window.__lab.state && window.__lab.state(),
  }));
  console.log('STATE:', JSON.stringify(s, null, 2).slice(0, 2000));
  await browser.close();
  server.close();
})().catch(e => { console.error(e); process.exit(1); });
