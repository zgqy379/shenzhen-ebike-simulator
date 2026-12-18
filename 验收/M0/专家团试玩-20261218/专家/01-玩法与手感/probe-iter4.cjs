// 01-玩法与手感 · 迭代4 复测探针（只读状态/结构，不改游戏文件）
// 用法：node probe-iter4.cjs；复用 static-server + playwright-core；不引用绝对 FPS。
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
    channel: 'msedge', headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu']
  });
  const probe = {};

  // ---------- 经典：店铺锚定 / 高亮 / 已购标记 ----------
  const ctx1 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page1 = await ctx1.newPage();
  page1.on('console', m => { if (m.type() === 'error') errors.push('classic: ' + m.text()); });
  page1.on('pageerror', e => errors.push('classic: ' + e.message));

  await page1.goto(`http://127.0.0.1:${port}/web/play/index.html?nosw=1&seed=20261217&lite=1`, { waitUntil: 'load' });
  await page1.waitForFunction(() => window.__play && window.__play.getState, { timeout: 8000 });
  await page1.evaluate(() => window.__play.start());
  await sleep(300);

  await page1.evaluate(() => window.__play.teleport(-22, -7));
  await sleep(100);
  probe.classicShopOpen = await page1.evaluate(() => {
    const r = window.__play.interact();
    const anchor = window.__play.shopAnchorInfo ? window.__play.shopAnchorInfo() : null;
    return { r, anchor };
  });
  await page1.evaluate(() => window.__play.chooseShop(window.__play.shopChoice().options.length - 1));
  await sleep(100);

  await page1.evaluate(() => window.__play.teleport(-22, -7));
  await sleep(100);
  const buyRes = await page1.evaluate(() => { window.__play.interact(); return window.__play.chooseShop(0); });
  await sleep(100);
  probe.classicShopBuy = await page1.evaluate((buyRes) => ({
    buyRes,
    state: window.__play.getState(),
    marksText: document.getElementById('shop-marks').textContent.trim(),
    marksHtml: document.getElementById('shop-marks').innerHTML
  }), buyRes);
  await ctx1.close();

  // ---------- 城市：鸣笛 / 视角循环 / 拍照 / 对话分支 / 路遇 ----------
  const ctx2 = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 1 });
  const page2 = await ctx2.newPage();
  page2.on('console', m => { if (m.type() === 'error') errors.push('city: ' + m.text()); });
  page2.on('pageerror', e => errors.push('city: ' + e.message));

  await page2.goto(`http://127.0.0.1:${port}/web/play/city.html?nosw=1&lite=1`, { waitUntil: 'load' });
  await page2.waitForFunction(() => window.__city && window.__city.getState, { timeout: 8000 });
  await page2.evaluate(() => window.__city.start());
  await sleep(200);

  probe.cityHorn = await page2.evaluate(() => window.__city.horn());
  const viewSeq = await page2.evaluate(() => { const s = []; for (let i = 0; i < 3; i++) s.push(window.__city.cycleView()); return s; });
  probe.cityViewCycle = { seq: viewSeq, inter: await page2.evaluate(() => window.__city.getInteractions()) };
  probe.cityFirstPerson = await page2.evaluate(() => { window.__city.setView('first'); const i = window.__city.getInteractions(); return { view: i.view, heroVisible: i.heroVisible }; });
  await page2.evaluate(() => window.__city.setView('chase'));

  // 拍照模式：进入 → 环绕/缩放 → 拍一张 → 退出
  probe.cityPhotoOn = await page2.evaluate(() => window.__city.togglePhoto());
  probe.cityPhotoOrbitZoom = await page2.evaluate(() => ({ orbit: window.__city.photoOrbit(12, -4), zoom: window.__city.photoZoom(-1.0) }));
  probe.cityPhotoShot = await page2.evaluate(() => window.__city.photoCapture());
  probe.cityPhotoOff = await page2.evaluate(() => { window.__city.togglePhoto(); const i = window.__city.getInteractions(); return { photoOn: i.photoOn, photoCount: i.photoCount, hudVisible: getComputedStyle(document.getElementById('hud')).visibility }; });

  // 路边店对话：进店 → 问路（不关闭）→ 补给
  await page2.evaluate(() => window.__city.teleport(1450, 6.9));
  await sleep(180);
  probe.cityDialogueOpen = await page2.evaluate(() => ({ acted: window.__city.interactStop(), inter: window.__city.getInteractions(), promptVis: !document.getElementById('city-prompt').classList.contains('hidden') }));
  probe.cityDialogueAsk = await page2.evaluate(() => ({ res: window.__city.chooseDialogue('ask'), inter: window.__city.getInteractions() }));
  probe.cityDialogueSupply = await page2.evaluate(() => ({ res: window.__city.chooseDialogue('supply'), collect: window.__city.collectibles(), inter: window.__city.getInteractions() }));

  // 路遇：触发 → 冻结用时 → 选择
  probe.cityEncounterStart = await page2.evaluate(() => { window.__city.triggerEncounter(); return { inter: window.__city.getInteractions(), elapsed: window.__city.getState().elapsed }; });
  await sleep(300);
  probe.cityEncounterFrozen = await page2.evaluate(() => ({ inter: window.__city.getInteractions(), elapsed: window.__city.getState().elapsed }));
  probe.cityEncounterDone = await page2.evaluate(() => ({ res: window.__city.chooseEncounter(0), inter: window.__city.getInteractions() }));

  // 结算额外行
  await page2.evaluate(() => window.__city.finish());
  await sleep(180);
  probe.cityResult = await page2.evaluate(() => ({
    result: window.__city.getResult(),
    extra: document.getElementById('result-extra').textContent,
    visible: !document.getElementById('result-screen').classList.contains('hidden')
  }));
  await ctx2.close();

  await browser.close();
  server.close();
  probe.errors = errors;
  fs.writeFileSync(path.join(OUT_DIR, 'probe-iter4-result.json'), JSON.stringify(probe, null, 2), 'utf8');
  console.log('iter4 probe done; errors=' + errors.length);
}

main().catch(e => { console.error(e); process.exit(1); });
