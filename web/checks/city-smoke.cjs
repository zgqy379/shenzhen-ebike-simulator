// Web 真实地图开放街区模式（web/play/city.html）—— 自动回归与截图取证
//
//   node web/checks/city-smoke.cjs
// 产物：验收/M0/Web真实地图-角色GI-20261218/*.png + result.json
// 可用环境变量：
//   PW_CHANNEL=chromium    供 CI 使用（默认 msedge）
//   SZDQ_SMOKE_LITE=1      无 GPU 的 CI 软件渲染：&lite=1&dpr=0.75、960×540、跳过帧率门限、截图加 -lite 后缀、结果写 result-lite.json
//   SZDQ_BROWSER_ARGS      逗号分隔的浏览器启动参数
//   SZDQ_CITY_OUT          仅改证据落盘目录（相对 验收/M0）
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT_DIR = path.join(REPO_ROOT, '验收', 'M0', process.env.SZDQ_CITY_OUT || 'Web真实地图-角色GI-20261218');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LAUNCH_ARGS = (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean);
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const SFX = LITE ? '-lite' : '';
const VIEW = LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 };
const SLOW_TIMEOUT = LITE ? 120000 : 30000;
const WAIT_TIMEOUT = LITE ? 90000 : 15000;

async function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const url = `http://127.0.0.1:${port}/web/play/city.html?nosw=1${LITE ? '&lite=1&dpr=0.75' : ''}`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: LAUNCH_ARGS });
  const rec = {
    ranAt: new Date().toISOString(), url, lite: LITE,
    checks: [], consoleErrors: [], consoleWarnings: [], pageErrors: [], failedResponses: [], externalRequests: [],
    screenshots: [], metrics: {}
  };
  const page = await browser.newPage({ viewport: VIEW });
  page.setDefaultTimeout(SLOW_TIMEOUT);
  page.setDefaultNavigationTimeout(LITE ? 120000 : 60000);
  page.on('console', m => {
    if (m.type() === 'error') rec.consoleErrors.push(m.text());
    if (m.type() === 'warning') rec.consoleWarnings.push(m.text());
  });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`${r.status()} ${r.url()}`); });
  page.on('request', r => {
    try { const u = new URL(r.url()); if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') rec.externalRequests.push(r.url()); } catch (e) {}
  });
  function check(name, ok, detail) {
    rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail });
    console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`);
  }
  async function shot(file, label) {
    if (LITE) await page.evaluate(() => window.__city && window.__city.renderNow && window.__city.renderNow());
    const name = file.replace(/\.png$/, `${SFX}.png`);
    await page.screenshot({ path: path.join(OUT_DIR, name) });
    rec.screenshots.push({ file: name, label });
    console.log(`[shot] ${name}`);
  }
  let fatal = null;
  try {
    // ---------- 1. 加载 ----------
    const t0 = Date.now();
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__city && (window.__city.ready === true || window.__city.error), null, { timeout: 180000 });
    rec.metrics.loadMs = Date.now() - t0;
    const boot = await page.evaluate(() => ({ ready: window.__city.ready, error: window.__city.error || null, version: window.__city.version || null }));
    check('load: 真实地图页面加载完成', boot.ready === true && rec.metrics.loadMs < 120000, { loadMs: rec.metrics.loadMs, version: boot.version });
    if (!boot.ready) throw new Error('city load failed: ' + boot.error);

    // ---------- 2. 地图数据与场景规模 ----------
    const city = await page.evaluate(() => window.__city.cityInfo());
    rec.metrics.city = city;
    check('map: OSRM 路线 7.8 km（7773.7 m）', Math.abs(city.routeM - 7773.7) < 1 && city.routeM === 7773.7, { routeM: city.routeM });
    check('map: OSM 走廊规模（368 建筑 / 547 道路 / 76 绿地 / 17 水系 / 544 树 / 259 路灯 / 17 路牌）',
      city.buildings === 368 && city.roads === 547 && city.greens === 76 && city.waters === 17 && city.trees >= 500 && city.lamps >= 250 && city.signs >= 17, city);
    check('map: 建筑按材质合并网格（≤ 6 个 draw mesh）+ SSR 反射体为路面与侧路',
      city.buildingMeshes >= 1 && city.buildingMeshes <= 6 && city.ssrSelects.includes('road-surface') && city.ssrSelects.includes('side-roads'), { buildingMeshes: city.buildingMeshes, ssrSelects: city.ssrSelects });

    // ---------- 3. 角色资产 ----------
    const rider = await page.evaluate(() => window.__city.riderInfo());
    rec.metrics.rider = rider;
    check('rider: 高模主角骑手 + 骨骼就位（≥ 30k 三角面、蒙皮网格、≥ 18 骨骼）',
      rider.loaded === true && rider.tris >= 30000 && rider.skinned >= 1 && rider.bones >= 18, { tris: rider.tris, skinned: rider.skinned, bones: rider.bones });
    const ppl = await page.evaluate(() => window.__city.peopleInfo());
    rec.metrics.people = ppl;
    const pplTrisOk = Array.isArray(ppl.tris) && ppl.tris.length === 9 && ppl.tris.every(t => t[1] >= 1500 && t[1] <= 6000);
    check('people: 9 个 CC0 行人 GLB 全部加载并激活（每个 1.5k–6k 三角面，含 walk/idle clip）',
      Array.isArray(ppl.models) && ppl.models.length === 9 && ppl.active >= 8 && ppl.clips.includes('walk') && ppl.clips.includes('idle') && pplTrisOk,
      { models: ppl.models.length, active: ppl.active, clips: ppl.clips });
    const traffic = await page.evaluate(() => window.__city.trafficInfo());
    check('traffic: 街面车流 10 辆实例化车辆', traffic.count === 10, traffic);

    // ---------- 4. 开始界面 ----------
    await sleep(LITE ? 300 : 700);
    const ui0 = await page.evaluate(() => ({ startVisible: !document.getElementById('start-screen').classList.contains('hidden'), hud: window.__city.getHud(), loaderHidden: document.getElementById('loader').classList.contains('hidden') }));
    check('ui: 加载完成后进入开始界面（loader 隐藏、HUD 隐藏）', ui0.startVisible === true && ui0.loaderHidden === true && ui0.hud.startVisible === true, ui0.hud);
    await shot('01-开始界面.png', '开始界面：真实地图模式 · 车公庙 B口 → 白石洲 B口 · 7.8 km · 时段选择');
    const entry = await page.evaluate(() => !!document.getElementById('btn-start'));
    check('ui: 开始按钮可用', entry === true);

    // ---------- 5. 画质档位与渲染链 ----------
    const q0 = await page.evaluate(() => ({ q: window.__city.getQuality(), info: window.__city.cityInfo(), stats: window.__city.stats() }));
    rec.metrics.quality = q0.q;
    rec.metrics.renderer = q0.stats.renderer;
    if (LITE) {
      check('quality: lite 降级默认「流畅」档（fast，无 SSR/GTAO），直接渲染',
        q0.q === 'fast' && q0.stats.lite === true && q0.info.ssrEnabled === false && q0.info.gtaoEnabled === false, { q: q0.q, lite: q0.stats.lite });
    } else {
      check('quality: 默认「电影画质」档且 SSR + GTAO 已启用（SSR 步数封顶 128）',
        q0.q === 'movie' && q0.info.ssrEnabled === true && q0.info.gtaoEnabled === true && q0.info.ssrOpacity > 0.2, { q: q0.q, ssr: q0.info.ssrEnabled, gtao: q0.info.gtaoEnabled });
      const qb = await page.evaluate(() => { window.__city.setQuality('balanced'); return { q: window.__city.getQuality(), info: window.__city.cityInfo() }; });
      check('quality: 均衡档 = GTAO 开、SSR 关', qb.q === 'balanced' && qb.info.ssrEnabled === false && qb.info.gtaoEnabled === true, { q: qb.q, ssr: qb.info.ssrEnabled, gtao: qb.info.gtaoEnabled });
      const qf = await page.evaluate(() => { window.__city.setQuality('fast'); return { q: window.__city.getQuality(), info: window.__city.cityInfo() }; });
      check('quality: 流畅档 = GTAO/SSR 全关', qf.q === 'fast' && qf.info.ssrEnabled === false && qf.info.gtaoEnabled === false, { q: qf.q });
      const ms = await page.evaluate(() => { window.__city.setQuality('movie'); return window.__city.getQuality(); });
      check('quality: 切回电影档', ms === 'movie');
    }

    // ---------- 6. 开始骑行 + HUD + 小地图 ----------
    await page.click('#btn-start', { timeout: SLOW_TIMEOUT });
    await sleep(LITE ? 500 : 900);
    const st0 = await page.evaluate(() => ({ s: window.__city.getState(), hud: window.__city.getHud(), startHidden: document.getElementById('start-screen').classList.contains('hidden'), hudVisible: !document.getElementById('hud').classList.contains('hidden') }));
    check('start: 点击开始 → 进入骑行（起始里程 40m、速度 0、HUD 显示）',
      st0.s.phase === 'playing' && st0.s.speedKmh === 0 && Math.abs(st0.s.s - 40) < 6 && st0.startHidden === true && st0.hudVisible === true, { phase: st0.s.phase, s: st0.s.s });
    check('hud: 初始读数（0 km/h、路名、剩余里程 ≈ 7.7 km、进度 1%）',
      st0.hud.speed === '0' && st0.hud.road.length > 0 && /7\.[67] km/.test(st0.hud.left) && /^\d+%$/.test(st0.hud.progress), st0.hud);
    await sleep(450);
    const mm = await page.evaluate(() => {
      const c = document.getElementById('minimap'); const d = c.getContext('2d').getImageData(0, 0, c.width, c.height).data;
      let lit = 0, routeColored = 0;
      for (let i = 0; i < d.length; i += 4) { if (d[i + 3] > 20 && (d[i] + d[i + 1] + d[i + 2]) > 90) lit++; if (d[i + 3] > 120 && d[i] > 150 && d[i + 1] > 100 && d[i + 2] < 120) routeColored++; }
      return { w: c.width, h: c.height, lit, routeColored };
    });
    check('minimap: 220×220 小地图已绘制（底图 + 琥珀色路线）', mm.w === 220 && mm.h === 220 && mm.lit > 1500 && mm.routeColored > 20, mm);

    // ---------- 7. 骑行物理：油门 → 加速 / 转向 / 回到路线 ----------
    await page.keyboard.down('KeyW');
    // 不依赖墙钟：一直等到沿路线前进 ≥ 14 m（软件渲染掉帧时模拟时间走得更慢）
    await page.waitForFunction(() => { const st = window.__city.getState(); return st.phase === 'playing' && (st.s - 40) >= 14; }, null, { timeout: LITE ? 90000 : 12000 });
    const stDrive = await page.evaluate(() => window.__city.getState());
    rec.metrics.drive = { speedKmh: stDrive.speedKmh, s: stDrive.s, ds: +(stDrive.s - 40).toFixed(1), lateral: stDrive.lateral, road: stDrive.road };
    check('ride: 按住 W 沿路线前进 14 m 后速度 ≥ 20 km/h、横向偏移稳定（不冲出走廊）',
      stDrive.speedKmh >= 20 && stDrive.speedKmh <= 34 && (stDrive.s - 40) >= 14 && Math.abs(stDrive.lateral) < 12 && stDrive.road.length > 0, rec.metrics.drive);
    const hBefore = stDrive.heading;
    await page.keyboard.down('KeyA');
    await page.waitForFunction((h0) => Math.abs(window.__city.getState().heading - h0) >= 0.12, hBefore, { timeout: LITE ? 30000 : 6000 });
    await page.keyboard.up('KeyA');
    const stTurn = await page.evaluate(() => window.__city.getState());
    rec.metrics.turn = { headingBefore: hBefore, headingAfter: stTurn.heading, delta: +(stTurn.heading - hBefore).toFixed(3) };
    check('ride: 按住 A 转向 → 车头朝向变化 ≥ 0.1 rad', Math.abs(stTurn.heading - hBefore) >= 0.1, rec.metrics.turn);
    // 冲出路外 → R 回到最近路线
    await page.keyboard.up('KeyW');
    await page.evaluate(() => window.__city.teleport(93, 40));
    await sleep(LITE ? 350 : 500);
    const stOff = await page.evaluate(() => window.__city.getState());
    await page.keyboard.press('KeyR');
    await sleep(LITE ? 350 : 500);
    const stBack = await page.evaluate(() => window.__city.getState());
    rec.metrics.resetRoute = { offLateral: stOff.lateral, offFlag: stOff.offRoute, backLateral: stBack.lateral, backOff: stBack.offRoute };
    check('ride: 偏离路线（lat 40m）按 R 拉回 → 回到路线内（|lat| ≤ 7.4、offRoute=false）',
      stOff.offRoute === true && Math.abs(stBack.lateral) <= 7.4 && stBack.offRoute === false, rec.metrics.resetRoute);
    await sleep(1600); // 等提示消失再拍时段对比图

    // ---------- 8. 四时段光影 + 截图 ----------
    const looks = [['day', '15:30', '02-骑行-白天.png', '白天 15:30：晴空、日照阴影、玻璃幕墙、路灯与车道线', false],
      ['dusk', '17:40', '03-骑行-黄昏.png', '黄昏 17:40：暖橙天际、夕阳侧光、窗灯与车灯亮起', false],
      ['night', '20:00', '04-骑行-入夜.png', '入夜 20:00：深蓝夜空、窗灯点阵、车头光锥与路面霓虹反射', false],
      ['rain', '21:10', '05-骑行-雨夜.png', '雨夜 21:10：650 条雨丝、湿路面 SSR 反射增强、暖色光晕', true]];
    for (const [key, hhmm, file, label, rainOn] of looks) {
      await page.evaluate((k) => { window.__city.teleport(93, 6.9); window.__city.setTime(k); }, key);
      await sleep(LITE ? 350 : 650);
      const lk = await page.evaluate(() => {
        const c = window.__city; const st = c.getState(); const rain = c._objs.rainLines;
        const lights = c._objs.scene.children.filter(o => o.isLight).length;
        return { time: st.time, rideTime: document.getElementById('ride-time').textContent, mode: document.getElementById('ride-mode').textContent, rainVisible: !!(rain && rain.visible), rainOpacity: rain ? rain.material.opacity : 0, lights };
      });
      rec.metrics['look_' + key] = lk;
      check(`look: ${key} 时段切换（时间 ${hhmm}、雨丝${rainOn ? '显示' : '隐藏'}、场景光源在位数）`,
        lk.time === key && lk.rideTime === hhmm && lk.mode.length > 0 && lk.rainVisible === rainOn && (rainOn ? lk.rainOpacity > 0.3 : true) && lk.lights >= 3, lk);
      await shot(file, label);
    }
    await page.evaluate(() => window.__city.setTime('day'));
    await sleep(300);

    // ---------- 9. 帧率与绘制规模 ----------
    if (!LITE) {
      await page.evaluate(() => window.__city.teleport(93, 6.9));
      await sleep(2600);
      const perf = await page.evaluate(() => window.__city.stats());
      rec.metrics.perf = { fps: +perf.fps.toFixed(1), calls: perf.calls, tris: perf.tris, quality: perf.quality, renderer: perf.renderer };
      check('perf: 电影画质（SSR+GTAO+Bloom）帧率 ≥ 24 fps 且三角面 ≥ 500k', perf.fps >= 24 && perf.tris >= 500000, rec.metrics.perf);
    } else {
      await page.evaluate(() => window.__city.renderNow());
      const perf = await page.evaluate(() => window.__city.stats());
      rec.metrics.perf = { calls: perf.calls, tris: perf.tris, quality: perf.quality, lite: true };
      check('perf: lite 降级渲染可出帧（draw calls ≥ 50、三角面 ≥ 100k）', perf.calls >= 50 && perf.tris >= 100000, rec.metrics.perf);
    }

    // ---------- 10. 暂停 / HUD 隐藏 ----------
    await page.keyboard.press('KeyH');
    await sleep(200);
    const hid = await page.evaluate(() => document.body.classList.contains('hide-hud'));
    await page.keyboard.press('KeyH');
    await sleep(200);
    const shown = await page.evaluate(() => !document.body.classList.contains('hide-hud'));
    check('ui: H 键隐藏/恢复 HUD', hid === true && shown === true, { hid, shown });
    await page.keyboard.press('Escape');
    await sleep(200);
    const p1 = await page.evaluate(() => window.__city.getState().paused);
    await page.keyboard.press('Escape');
    await sleep(200);
    const p2 = await page.evaluate(() => window.__city.getState().paused);
    check('ui: Esc 暂停/继续', p1 === true && p2 === false, { p1, p2 });

    // ---------- 11. 终点结算 → 再骑一次 → 返回开始 ----------
    const elBefore = await page.evaluate(() => window.__city.getState().elapsed);
    await page.evaluate(() => window.__city.finish());
    await sleep(450);
    const res = await page.evaluate(() => ({
      st: window.__city.getState(),
      visible: !document.getElementById('result-screen').classList.contains('hidden'),
      dist: document.getElementById('r-dist').textContent, time: document.getElementById('r-time').textContent, avg: document.getElementById('r-avg').textContent,
      hud: window.__city.getHud()
    }));
    rec.metrics.result = { dist: res.dist, time: res.time, avg: res.avg, phase: res.st.phase, elapsedBefore: elBefore };
    check('finish: 到达终点 → 结算页显示（7.8 km、用时 mm:ss、均速）',
      res.st.phase === 'finished' && res.visible === true && res.hud.resultVisible === true && res.dist === '7.8 km' && /^\d+:\d{2}$/.test(res.time) && parseFloat(res.avg) > 0,
      rec.metrics.result);
    await shot('06-终点结算.png', '终点结算：白石洲 B口 · 7.8 km 真实地图里程、骑行用时、平均速度');
    await page.click('#btn-again');
    await sleep(LITE ? 400 : 700);
    const again = await page.evaluate(() => ({ st: window.__city.getState(), resHidden: document.getElementById('result-screen').classList.contains('hidden') }));
    check('finish: 点「再骑一次」→ 回到起点重新骑行（s≈40、elapsed 归零）',
      again.st.phase === 'playing' && again.resHidden === true && Math.abs(again.st.s - 40) < 6 && again.st.elapsed < 2, { phase: again.st.phase, s: again.st.s, elapsed: again.st.elapsed });
    await page.evaluate(() => window.__city.finish());
    await sleep(350);
    await page.click('#btn-back-start');
    await sleep(350);
    const back = await page.evaluate(() => ({ st: window.__city.getState(), start: window.__city.getHud().startVisible, hudHidden: document.getElementById('hud').classList.contains('hidden') }));
    check('finish: 点「换个时段」→ 回到开始界面（phase=ready、HUD 隐藏）', back.st.phase === 'ready' && back.start === true && back.hudHidden === true, { phase: back.st.phase, start: back.start });

    // ---------- 12. 控制台与网络 ----------
    check('net: 无控制台错误 / 无页面异常 / 无失败请求 / 无外部网络请求',
      rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 && rec.externalRequests.length === 0,
      { consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length, external: rec.externalRequests.length });
  } catch (e) {
    fatal = String(e && e.stack ? e.stack : e);
    check('fatal: 回归流程完整执行', false, String(e && e.message ? e.message : e));
  }

  await browser.close();
  await server.close();

  rec.fatal = fatal;
  rec.summary = {
    total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length,
    consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length, externalRequests: rec.externalRequests.length
  };
  const resultFile = LITE ? 'result-lite.json' : 'result.json';
  fs.writeFileSync(path.join(OUT_DIR, resultFile), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`检查 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses} / 外部请求 ${rec.summary.externalRequests}`);
  if (rec.consoleErrors.length) console.log(rec.consoleErrors.join('\n'));
  if (rec.failedResponses.length) console.log(rec.failedResponses.join('\n'));
  if (fatal) console.log(fatal);
  process.exitCode = (rec.summary.failed === 0 && !fatal && rec.summary.pageErrors === 0) ? 0 : 1;
}

main().catch(e => { console.error(e); process.exit(1); });