// 05-技术QA 轻量交互探针（只读状态/结构，不改任何游戏文件）
// 用法：node probe-expert-playtest.cjs
// 复用 web/checks 的 static-server 与 playwright-core；不引用绝对 FPS，只验证逻辑/状态/UI 结构。
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));
const { chromium } = require(path.join(REPO_ROOT, 'web', 'checks', 'node_modules', 'playwright-core'));

const OUT_DIR = __dirname;
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const errors = [];
  const browser = await chromium.launch({
    channel: 'msedge',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu']
  });

  const probe = {};

  // ---------- 经典五段 ----------
  const ctx1 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page1 = await ctx1.newPage();
  page1.on('console', m => { if (m.type() === 'error') errors.push('classic: ' + m.text()); });
  page1.on('pageerror', e => errors.push('classic: ' + e.message));

  await page1.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1`, { waitUntil: 'load' });
  await page1.waitForFunction(() => window.__play && window.__play.getState, { timeout: 8000 });
  probe.classicReady = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud() }));

  await page1.evaluate(() => window.__play.start());
  await sleep(300);
  probe.classicAfterStart = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud() }));

  // T03 事件卡
  await page1.evaluate(() => window.__play.triggerEvent('T03'));
  await sleep(150);
  probe.classicEventT03 = await page1.evaluate(() => ({ event: window.__play.getEvent(), hud: window.__play.getHud() }));

  // 选第 1 项
  const choiceRes = await page1.evaluate(() => window.__play.choose(0));
  await sleep(150);
  const afterChoice = await page1.evaluate(() => ({
    toast: document.getElementById('toast') ? document.getElementById('toast').textContent : '',
    toastClass: document.getElementById('toast') ? document.getElementById('toast').className : '',
    state: window.__play.getState(),
    hud: window.__play.getHud()
  }));
  probe.classicAfterChoice = { choiceRes, ...afterChoice };

  // 推到 S4 步行街（z=-590 在 S4 [-660,-520]），看推行徽标与提示
  await page1.evaluate(() => window.__play.teleport(-590, -7));
  await sleep(150);
  probe.classicSectionS4 = await page1.evaluate(() => ({
    state: window.__play.getState(),
    hud: window.__play.getHud(),
    sections: window.__play.getSections()
  }));

  // 推到 S5 深巷
  await page1.evaluate(() => window.__play.teleport(-710, -6.9));
  await sleep(150);
  probe.classicSectionS5 = await page1.evaluate(() => ({ state: window.__play.getState(), hud: window.__play.getHud() }));

  // 店铺提示：扫几段看 shopPrompt 文本
  probe.classicShopPrompts = await page1.evaluate(async () => {
    const out = [];
    for (const z of [40, -100, -260, -400, -560, -700]) {
      window.__play.teleport(z, -7);
      await new Promise(r => setTimeout(r, 60));
      const hud = window.__play.getHud();
      out.push({ z, visible: hud.shopPromptVisible, text: hud.shopPromptText || '' });
    }
    return out;
  });

  await ctx1.close();

  // ---------- 真实地图 ----------
  const ctx2 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page2 = await ctx2.newPage();
  page2.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  page2.on('pageerror', e => errors.push('city: ' + e.message));

  await page2.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await page2.waitForFunction(() => window.__city && window.__city.getState, { timeout: 8000 });
  probe.cityReady = await page2.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));

  await page2.evaluate(() => window.__city.start());
  await sleep(400);
  probe.cityAfterStart = await page2.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));

  // 暂停
  await page2.evaluate(() => window.__city.pause());
  await sleep(150);
  probe.cityPaused = await page2.evaluate(() => ({
    state: window.__city.getState(),
    toast: document.getElementById('toast') ? document.getElementById('toast').textContent : ''
  }));

  // 退出回开始界面
  await page2.evaluate(() => { const b = document.getElementById('btn-exit'); if (b) b.click(); });
  await sleep(150);
  probe.cityAfterExit = await page2.evaluate(() => ({ state: window.__city.getState(), hud: window.__city.getHud() }));

  await ctx2.close();
  await browser.close();
  server.close();

  probe.errors = errors;
  fs.writeFileSync(path.join(OUT_DIR, 'probe-result.json'), JSON.stringify(probe, null, 2), 'utf8');
  console.log('probe done; errors=' + errors.length);
}

main().catch(e => { console.error(e); process.exit(1); });
