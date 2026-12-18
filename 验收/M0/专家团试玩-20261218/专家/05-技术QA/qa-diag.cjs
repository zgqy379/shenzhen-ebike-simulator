// 临时诊断：确认 :has 选择器支持、结算遮罩类与 HUD 计算样式（不改游戏文件）
const path = require('path');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu'] });
  for (const lite of ['1', '0']) {
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
    const page = await ctx.newPage();
    await page.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&lite=${lite}`, { waitUntil: 'load' });
    await page.waitForFunction(() => window.__play && window.__play.getState, { timeout: 60000 });
    await page.evaluate(() => window.__play.start());
    await sleep(200);
    await page.evaluate(() => window.__play.finish());
    await sleep(500);
    const diag = await page.evaluate(() => ({
      ua: navigator.userAgent,
      hasSupports: CSS.supports('selector(:has(#a))'),
      resultHidden: document.getElementById('result-screen').classList.contains('hidden'),
      hudOpacity: getComputedStyle(document.getElementById('hud')).opacity,
      hudClasses: document.getElementById('hud').className,
      bodyMatch: !!document.body.querySelector('#result-screen:not(.hidden)')
    }));
    console.log(`lite=${lite}`, JSON.stringify(diag, null, 2));
    await page.screenshot({ path: path.join(__dirname, 'evidence', `diag-classic-result-lite-${lite}.png`) });
    await ctx.close();
  }
  await browser.close();
  server.close();
})().catch(e => { console.error(e); process.exit(1); });
