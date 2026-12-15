// light-road-matrix 取证脚本：3 张代表组合截图（晴/干、黄昏/湿、夜/暴雨×霓虹仰视）
//
//   cd web/checks && node capture-light-road.cjs
//
// 产物：web/experiments/light-road-matrix/screenshots/*.png + result.json

const { chromium } = require('playwright-core');
const fs = require('fs');
const path = require('path');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const SHOT_DIR = path.join(REPO_ROOT, 'web', 'experiments', 'light-road-matrix', 'screenshots');

(async () => {
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  const { server, port } = await startServer();
  const url = `http://127.0.0.1:${port}/web/experiments/light-road-matrix/index.html`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const page = await browser.newPage({ viewport: { width: 1280, height: 720 } });
  const rec = { consoleErrors: [], consoleWarnings: [], externalRequests: [], failed: [], shots: [] };
  page.on('console', m => {
    if (m.type() === 'error') rec.consoleErrors.push(m.text());
    if (m.type() === 'warning') rec.consoleWarnings.push(m.text());
  });
  page.on('pageerror', e => rec.consoleErrors.push('pageerror: ' + e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failed.push(r.status() + ' ' + r.url()); });
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') rec.externalRequests.push(r.url());
  });

  await page.goto(url, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__lab && window.__lab.ready === true, null, { timeout: 30000 });
  const check = await page.evaluate(() => window.__lab.check);

  const shots = [
    ['clear-dry-street.png', ['clear', 'dry'], 'street', '晴·干地·街道平视'],
    ['dusk-wet-street.png', ['dusk', 'wet'], 'street', '黄昏·雨后湿地·街道平视'],
    ['night-storm-neon.png', ['night', 'storm'], 'neon', '夜·暴雨积水·霓虹仰视'],
  ];
  for (const [file, [light, road], view, label] of shots) {
    await page.evaluate(([l, r, v]) => {
      window.__lab.setLighting(l, true);
      window.__lab.setRoad(r, true);
      window.__lab.setView(v);
    }, [light, road, view]);
    await new Promise(r => setTimeout(r, 1500));   // 等机位与状态稳定
    await page.screenshot({ path: path.join(SHOT_DIR, file) });
    const st = await page.evaluate(() => window.__lab.state());
    rec.shots.push({ file, label, lighting: st.lighting, road: st.road, view: st.view,
                     fps: st.fps, drawCalls: st.drawCalls, triangles: st.triangles,
                     nonFinite: st.nonFiniteSamples });
    console.log(`${file}: ${label} fps=${st.fps} dc=${st.drawCalls} tri=${st.triangles} nonFinite=${st.nonFiniteSamples}`);
  }

  await browser.close();
  server.close();
  fs.writeFileSync(path.join(SHOT_DIR, 'result.json'),
    JSON.stringify({ ranAt: new Date().toISOString(), check, consoleErrors: rec.consoleErrors,
                     consoleWarnings: rec.consoleWarnings, externalRequests: rec.externalRequests,
                     failed: rec.failed, shots: rec.shots }, null, 2));

  const bad = rec.consoleErrors.length || rec.consoleWarnings.length || rec.externalRequests.length ||
    rec.failed.length || rec.shots.some(s => s.nonFinite > 0);
  console.log(`完成 3 张；error ${rec.consoleErrors.length} / warning ${rec.consoleWarnings.length} / 外部请求 ${rec.externalRequests.length}`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('脚本异常：', e); process.exit(2); });
