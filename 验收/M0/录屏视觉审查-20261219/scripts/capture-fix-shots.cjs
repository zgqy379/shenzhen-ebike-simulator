// 修复复核截图脚本：对 Web 成品线（五段章节 index.html / 真实地图 city.html）按固定机位截图，用于前后对照。
// 用法（仓库根执行）：
//   node 验收/M0/录屏视觉审查-20261219/scripts/capture-fix-shots.cjs --tag=before
//   node 验收/M0/录屏视觉审查-20261219/scripts/capture-fix-shots.cjs --tag=after --only=city
// 产物：验收/M0/录屏视觉审查-20261219/after/<tag>/<id>.jpg + result.json
const path = require('path');
const fs = require('fs');
const { chromium } = require(path.join(__dirname, '..', '..', '..', '..', 'web', 'checks', 'node_modules', 'playwright-core'));
const { REPO_ROOT, startServer } = require(path.join(__dirname, '..', '..', '..', '..', 'web', 'checks', 'static-server.cjs'));

function arg(name, def) { const hit = process.argv.find(a => a.startsWith(`--${name}=`)); return hit ? hit.slice(name.length + 3) : def; }
const TAG = arg('tag', 'after');
const ONLY = arg('only', '');
const OUT = path.join(REPO_ROOT, '验收', 'M0', '录屏视觉审查-20261219', 'after', TAG);
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

// 城市模式机位：time + 路线里程 s（与录屏 web-city 的 0.2 km 路口 / 45 s 等时间点对照）
const CITY_SHOTS = [
  { id: 'city-day-s060', time: 'day', s: 60, wait: 1200 },
  { id: 'city-day-s200', time: 'day', s: 200, wait: 1200 },
  { id: 'city-day-s300', time: 'day', s: 300, wait: 1200 },
  { id: 'city-day-s620', time: 'day', s: 620, wait: 1200 },
  { id: 'city-day-s1450', time: 'day', s: 1450, wait: 1200 },
  { id: 'city-dusk-s93', time: 'dusk', s: 93, wait: 1200 },
  { id: 'city-night-s1450', time: 'night', s: 1432, wait: 1200 }
];
// 五段章节机位：z 为世界坐标（与 sim.js 五段分界对照），climate 可选
const CLASSIC_SHOTS = [
  { id: 'classic-S1-booth-z38', z: 38, x: -7.1, climate: { season: 'summer', time: 'day', condition: 'clear' }, speed: 9, wait: 900 },
  { id: 'classic-S1-shed-z15', z: 15, x: -7.1, climate: { season: 'summer', time: 'day', condition: 'clear' }, speed: 9, wait: 900 },
  { id: 'classic-S1-lane-z-10', z: -10, x: -7.0, climate: { season: 'summer', time: 'day', condition: 'clear' }, speed: 12, wait: 1200 },
  { id: 'classic-S2-planters-z-130', z: -130, x: -7.0, climate: { season: 'summer', time: 'day', condition: 'clear' }, speed: 20, wait: 1200 },
  { id: 'classic-S3-trees-z-262', z: -262, x: -7.0, climate: { season: 'summer', time: 'day', condition: 'clear' }, speed: 20, wait: 1200 },
  { id: 'classic-S3-gantry-z-300', z: -300, x: -7.0, climate: { season: 'summer', time: 'day', condition: 'clear' }, speed: 20, wait: 1200 },
  { id: 'classic-S4-arch-z-536', z: -536, x: -1.5, climate: { season: 'summer', time: 'golden', condition: 'light-rain' }, speed: 16, wait: 1200 },
  { id: 'classic-S4-push-z-560', z: -560, x: -1.5, climate: { season: 'summer', time: 'golden', condition: 'light-rain' }, speed: 16, wait: 1500 },
  { id: 'classic-S4-push-z-600', z: -600, x: -1.5, climate: { season: 'summer', time: 'golden', condition: 'light-rain' }, speed: 16, wait: 1500 },
  { id: 'classic-S5-alley-z-690', z: -690, x: -6.9, climate: { season: 'summer', time: 'night', condition: 'light-rain' }, speed: 9, wait: 1500 },
  { id: 'classic-S5-alley-z-730', z: -730, x: -6.9, climate: { season: 'summer', time: 'night', condition: 'light-rain' }, speed: 9, wait: 1500 },
  { id: 'classic-S5-end-z-746', z: -746, x: -6.9, climate: { season: 'summer', time: 'night', condition: 'light-rain' }, speed: 9, wait: 1500 },
  { id: 'classic-S5-end-z-753', z: -753, x: -6.9, climate: { season: 'summer', time: 'night', condition: 'light-rain' }, speed: 9, wait: 1500 }
];

async function captureCity(browser, base, rec) {
  const url = `${base}/web/play/city.html?nosw=1`;
  const page = await browser.newPage({ viewport: { width: 1440, height: 810 } });
  page.setDefaultTimeout(45000); page.setDefaultNavigationTimeout(120000);
  page.on('console', m => { if (m.type() === 'error') rec.cityErrors.push(m.text()); });
  page.on('pageerror', e => rec.cityErrors.push('pageerror: ' + e.message));
  await page.goto(url, { waitUntil: 'load', timeout: 120000 });
  await page.waitForFunction(() => window.__city && (window.__city.ready === true || window.__city.error), null, { timeout: 180000 });
  await page.evaluate(() => {
    const c = window.__city; c.start(); c.hud(true);
    const st = document.createElement('style'); st.id = 'fix-hide-ui';
    st.textContent = '#btn-restore-hud,#hud,#top-actions,.overlay,.toast,#toast,#city-prompt,#photo-ui,#rotate-hint,#city-dialogue,#city-event{display:none!important}';
    document.head.appendChild(st);
  });
  await sleep(700);
  for (const sh of CITY_SHOTS) {
    await page.evaluate((sh) => { const c = window.__city; c.setPhoto(false); c.setDebugCam(null); c.setTime(sh.time); c.teleport(sh.s, 6.9); c.setInput({ throttle: 1, brake: 0, steer: 0 }); }, sh);
    await sleep(sh.wait);
    await page.evaluate(() => window.__city.setInput({ throttle: 0 }));
    const st = await page.evaluate(() => { const c = window.__city; const g = c.getState(); const s = c.stats(); return { fps: +s.fps.toFixed(1), calls: s.calls, time: g.time, s: g.s, speedKmh: g.speedKmh, quality: s.quality }; });
    const file = `${sh.id}.jpg`;
    await page.screenshot({ path: path.join(OUT, file), type: 'jpeg', quality: 88 });
    rec.city.push({ file, id: sh.id, state: st });
    console.log('[city]', file, JSON.stringify(st));
  }
  await page.close();
}

async function captureClassic(browser, base, rec) {
  const url = `${base}/web/play/index.html?nosw=1&seed=20261217`;
  const page = await browser.newPage({ viewport: { width: 1440, height: 810 } });
  page.setDefaultTimeout(45000); page.setDefaultNavigationTimeout(120000);
  page.on('console', m => { if (m.type() === 'error') rec.classicErrors.push(m.text()); });
  page.on('pageerror', e => rec.classicErrors.push('pageerror: ' + e.message));
  await page.goto(url, { waitUntil: 'load', timeout: 120000 });
  await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
  await page.evaluate(() => { window.__play.resetSave(); window.__play.start(); window.__play.setAutoEvents(false); window.__play.setInvuln(99999); });
  await sleep(500);
  for (const sh of CLASSIC_SHOTS) {
    await page.evaluate((sh) => {
      const p = window.__play;
      p.setClimate(sh.climate, true);
      p.teleport(sh.z, sh.x);
      p.setHeading(0);
      p.setSpeed(sh.speed || 10);
    }, sh);
    await sleep(sh.wait);
    const st = await page.evaluate(() => { const p = window.__play; const s = p.getState(); const h = p.getHud(); const c = p.stats(); return { fps: +c.fps.toFixed(1), calls: c.calls, section: s.section, pushing: s.pushing, z: +s.z.toFixed(1), speed: h.speed, pushBadge: h.pushOn, wallet: h.wallet, climate: c.climate, camera: c.camera }; });
    const file = `${sh.id}.jpg`;
    await page.screenshot({ path: path.join(OUT, file), type: 'jpeg', quality: 88 });
    rec.classic.push({ file, id: sh.id, state: st });
    console.log('[classic]', file, JSON.stringify(st));
  }
  await page.close();
}

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: ['--enable-gpu', '--ignore-gpu-blocklist'] });
  const rec = { tag: TAG, ranAt: new Date().toISOString(), cityErrors: [], classicErrors: [], city: [], classic: [] };
  try {
    if (ONLY !== 'classic') await captureCity(browser, base, rec);
    if (ONLY !== 'city') await captureClassic(browser, base, rec);
  } catch (e) { rec.fatal = String(e && e.stack || e); console.error('[fatal]', rec.fatal); }
  finally {
    fs.writeFileSync(path.join(OUT, 'result.json'), JSON.stringify(rec, null, 2));
    await browser.close();
    try { server.close(); } catch (e) {}
  }
  console.log(`[done] ${OUT} cityErr=${rec.cityErrors.length} classicErr=${rec.classicErrors.length}`);
  if (rec.fatal) process.exitCode = 1;
})();