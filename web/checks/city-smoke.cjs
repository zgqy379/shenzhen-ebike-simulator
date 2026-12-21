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
const { evidenceDir } = require('./evidence.cjs');

const OUT_DIR = process.env.SZDQ_CITY_OUT ? path.join(REPO_ROOT, '验收', 'M0', process.env.SZDQ_CITY_OUT) : evidenceDir('Web真实地图');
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
    check('map(迭代4): 车道虚线细分并在转弯口让出（不切角）+ 长直路节奏道具（里程牌 ≥ 20 / 候车亭 ≥ 6）',
      city.lane && city.lane.subdiv === 6 && city.lane.dashes > 2000 && city.lane.turnDashesSkipped > 20 && city.rhythm && city.rhythm.markers >= 20 && city.rhythm.shelters >= 6,
      { lane: city.lane, rhythm: city.rhythm });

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

    // ---------- 5b. 定位：自由兜风 / 路线挑战（开始界面） ----------
    const startUi = await page.evaluate(() => ({
      modes: [...document.querySelectorAll('#cli-mode .chip')].map(c => ({ k: c.dataset.mode, t: c.textContent.trim(), active: c.classList.contains('active') })),
      emoji: /[\u{1F000}-\u{1FAFF}\u{2600}-\u{27BF}\u{FE0F}]/u.test(document.body.innerText),
      text: document.body.innerText,
      foot: document.querySelector('.start-foot').innerText,
      kicker: document.querySelector('#start-screen .kicker').textContent
    }));
    rec.metrics.startUi = { modes: startUi.modes, kicker: startUi.kicker, emoji: startUi.emoji };
    check('mode: 开始界面提供「自由兜风 / 路线挑战 · 计时」两档玩法（默认自由兜风）',
      startUi.modes.length === 2 && startUi.modes[0].k === 'free' && startUi.modes[0].active === true && startUi.modes[1].k === 'challenge' && startUi.modes[0].t.includes('兜风') && startUi.modes[1].t.includes('挑战'),
      startUi.modes);
    check('copy: 城市页面无 emoji、无开发期标注（OSM 2026-12 / WEB 成品线），注明合成鸣笛音与数据署名',
      startUi.emoji === false && !/OSM 2026|WEB 成品线/.test(startUi.text) && startUi.foot.includes('OpenStreetMap') && /鸣笛|音频/.test(startUi.foot), { emoji: startUi.emoji, kicker: startUi.kicker, foot: startUi.foot });
    const keyHelp = await page.evaluate(() => document.querySelector('#start-screen .keys').innerText);
    check('copy(迭代4): 开始界面键位说明含 E 进店 / F 鸣笛 / V 视角 / T 拍照', /E/.test(keyHelp) && /F/.test(keyHelp) && /V/.test(keyHelp) && /T/.test(keyHelp) && /进店|补给/.test(keyHelp) && /鸣笛/.test(keyHelp) && /视角/.test(keyHelp) && /拍照/.test(keyHelp), { keyHelp });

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
    await sleep(400);
    const stBackMid = await page.evaluate(() => window.__city.getState());
    await sleep(2600);
    const stBack = await page.evaluate(() => window.__city.getState());
    rec.metrics.resetRoute = { offLateral: stOff.lateral, offFlag: stOff.offRoute, midReturning: stBackMid.returning, midLateral: stBackMid.lateral, backLateral: stBack.lateral, backOff: stBack.offRoute };
    check('ride: 偏离路线（lat 40m）按 R 进入骑回过程（非瞬移），约 2.6s 骑回路线（|lat| ≤ 7.4、offRoute=false）',
      stOff.offRoute === true && stBackMid.returning === true && Math.abs(stBackMid.lateral) > 7.4
      && Math.abs(stBack.lateral) <= 7.4 && stBack.offRoute === false && stBack.returning === false, rec.metrics.resetRoute);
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
    const modeTexts = Object.fromEntries(looks.map(l => [l[0], rec.metrics['look_' + l[0]].mode]));
    const emojiRe = /[\u{1F000}-\u{1FAFF}\u{2600}-\u{27BF}\u{FE0F}]/u;
    check('copy: 时段标签为纯文字（白天 · 晴 / 黄昏 / 入夜 / 雨夜），无 emoji', !emojiRe.test(Object.values(modeTexts).join('')) && modeTexts.day === '白天 · 晴' && modeTexts.dusk === '黄昏' && modeTexts.night === '入夜' && modeTexts.rain === '雨夜', modeTexts);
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

    // ---------- 10. 暂停面板 / 冻结 / HUD 隐藏恢复 / 退出确认 ----------
    await page.evaluate(() => window.__city.resetBest());
    await page.keyboard.press('KeyH');
    await sleep(250);
    const hid = await page.evaluate(() => ({ hide: document.body.classList.contains('hide-hud'), restore: window.__city.getHud().restoreVisible }));
    await page.click('#btn-restore-hud');
    await sleep(300);
    const shown = await page.evaluate(() => ({ hide: document.body.classList.contains('hide-hud'), restore: window.__city.getHud().restoreVisible, speed: window.__city.getHud().speed }));
    check('ui: H 键隐藏 HUD 后出现「显示界面」浮钮，点它即可恢复（不再软锁）', hid.hide === true && hid.restore === true && shown.hide === false && shown.restore === false && shown.speed !== '', { hid, shown });

    await page.evaluate(() => { window.__city.setTime('rain'); window.__city.teleport(300, 6.9); });
    await sleep(350);
    await page.keyboard.press('Escape');
    await sleep(200);
    const pa = await page.evaluate(() => ({ st: window.__city.getState(), hud: window.__city.getHud(), sample: window.__city.freezeSample() }));
    await sleep(1200);
    const pb = await page.evaluate(() => ({ st: window.__city.getState(), hud: window.__city.getHud(), sample: window.__city.freezeSample() }));
    rec.metrics.pause = { pa: pa.sample, pb: pb.sample, elapsedA: pa.st.elapsed, elapsedB: pb.st.elapsed };
    check('pause: Esc 弹出真正的暂停面板（继续 / 重新开始 / 结束并退出），HUD 隐藏', pa.st.paused === true && pa.hud.pauseVisible === true && pa.hud.hudHidden === true && pb.hud.pauseVisible === true, { paused: pa.st.paused, pauseVisible: pa.hud.pauseVisible, hudHidden: pa.hud.hudHidden });
    check('pause: 暂停 1.2s 内车流 / 行人 / 雨线 / 计时全部冻结',
      JSON.stringify(pa.sample.trafficS) === JSON.stringify(pb.sample.trafficS) && JSON.stringify(pa.sample.rain) === JSON.stringify(pb.sample.rain) && JSON.stringify(pa.sample.pedsX) === JSON.stringify(pb.sample.pedsX) && Math.abs(pb.sample.elapsed - pa.sample.elapsed) < 0.05,
      { traffic: [pa.sample.trafficS, pb.sample.trafficS], rain: [pa.sample.rain, pb.sample.rain], peds: [pa.sample.pedsX, pb.sample.pedsX], elapsed: [pa.sample.elapsed, pb.sample.elapsed] });
    await shot('07-暂停面板.png', '城市模式暂停面板：继续骑行 / 重新开始 / 结束并退出 + 时段切换');
    await page.click('#btn-resume');
    await sleep(300);
    const resumed = await page.evaluate(() => ({ paused: window.__city.getState().paused, pauseVisible: window.__city.getHud().pauseVisible, hudHidden: window.__city.getHud().hudHidden }));
    check('pause: 点「继续骑行」→ 恢复骑行，面板收起，HUD 回来', resumed.paused === false && resumed.pauseVisible === false && resumed.hudHidden === false, resumed);

    await page.click('#btn-exit');
    await sleep(250);
    const cf = await page.evaluate(() => ({ st: window.__city.getState(), hud: window.__city.getHud() }));
    await page.click('#btn-confirm-cancel');
    await sleep(300);
    const cfCancel = await page.evaluate(() => ({ st: window.__city.getState(), hud: window.__city.getHud() }));
    check('exit: 骑行中点「退出」先弹确认，不直接丢进度；取消后继续骑行', cf.hud.confirmVisible === true && cf.hud.startVisible === false && cf.st.phase === 'playing' && cfCancel.hud.confirmVisible === false && cfCancel.st.paused === false && cfCancel.st.phase === 'playing', { confirmShown: cf.hud.confirmVisible, pausedAfterCancel: cfCancel.st.paused });
    await page.keyboard.press('Escape');
    await sleep(200);
    await page.click('#btn-quit-city');
    await sleep(250);
    const quitConfirm = await page.evaluate(() => ({ st: window.__city.getState(), hud: window.__city.getHud() }));
    check('exit: 暂停面板点「结束并退出」同样走二次确认', quitConfirm.hud.confirmVisible === true && quitConfirm.hud.startVisible === false && quitConfirm.st.phase === 'playing', { confirmVisible: quitConfirm.hud.confirmVisible, phase: quitConfirm.st.phase });
    await page.click('#btn-confirm-exit');
    await sleep(350);
    const quitDone = await page.evaluate(() => ({ st: window.__city.getState(), hud: window.__city.getHud() }));
    check('exit: 确认退出 → 回到开始界面、elapsed 归零、HUD 隐藏', quitDone.st.phase === 'ready' && quitDone.hud.startVisible === true && quitDone.hud.hudHidden === true && quitDone.st.elapsed === 0, { phase: quitDone.st.phase, elapsed: quitDone.st.elapsed, start: quitDone.hud.startVisible });
    await page.click('#btn-start');
    await sleep(LITE ? 400 : 700);
    await page.evaluate(() => window.__city.setTime('day'));
    await sleep(200);

    // ---------- 11. 终点结算（均速口径）→ 再骑一次 → 路线挑战评级与最佳 → 返回开始 ----------
    const elBefore = await page.evaluate(() => window.__city.getState().elapsed);
    await page.evaluate(() => window.__city.finish());
    await sleep(450);
    const res = await page.evaluate(() => ({
      st: window.__city.getState(),
      visible: !document.getElementById('result-screen').classList.contains('hidden'),
      dist: document.getElementById('r-dist').textContent, time: document.getElementById('r-time').textContent, avg: document.getElementById('r-avg').textContent,
      rating: document.getElementById('r-rating').textContent, best: document.getElementById('result-best').textContent,
      result: window.__city.getResult(), hud: window.__city.getHud()
    }));
    rec.metrics.result = { dist: res.dist, time: res.time, avg: res.avg, rating: res.rating, phase: res.st.phase, elapsedBefore: elBefore, mode: res.st.mode };
    check('finish: 到达终点 → 结算页显示（7.8 km、用时 mm:ss）',
      res.st.phase === 'finished' && res.visible === true && res.hud.resultVisible === true && res.dist === '7.8 km' && /^\d+:\d{2}$/.test(res.time), rec.metrics.result);
    check('finish: 有效时长 < 30s 时均速显示「—」而非荒谬值（旧口径曾显示 27985.3 km/h）', res.avg === '—' && res.result && res.result.avg === null && res.result.timed === false, { avg: res.avg, result: res.result });
    await shot('06-终点结算.png', '终点结算：白石洲 B口 · 7.8 km 真实地图里程、有效用时、均速口径');
    await page.click('#btn-again');
    await sleep(LITE ? 400 : 700);
    const again = await page.evaluate(() => ({ st: window.__city.getState(), resHidden: document.getElementById('result-screen').classList.contains('hidden') }));
    check('finish: 点「再骑一次」→ 回到起点重新骑行（s≈40、elapsed 归零）',
      again.st.phase === 'playing' && again.resHidden === true && Math.abs(again.st.s - 40) < 6 && again.st.elapsed < 2, { phase: again.st.phase, s: again.st.s, elapsed: again.st.elapsed });

    // 正常时长：有效 20:00 骑完 7.7737 km → 均速 23.3 km/h（钳制上限 33.1）
    await page.evaluate(() => { window.__city.setElapsed(1200); window.__city.finish(); });
    await sleep(350);
    const res2 = await page.evaluate(() => ({ avg: document.getElementById('r-avg').textContent, time: document.getElementById('r-time').textContent, rating: document.getElementById('r-rating').textContent, result: window.__city.getResult() }));
    const avgNum = parseFloat(res2.avg);
    check('finish: 均速 = 实际里程 ÷ 有效时长（20:00 → 23.3 km/h），不超过 33.1 km/h 上限；自由兜风不评级', res2.time === '20:00' && Math.abs(avgNum - 23.3) < 0.15 && avgNum <= 33.1 && res2.rating === '—' && res2.result.mode === 'free', { avg: res2.avg, time: res2.time, rating: res2.rating });
    await page.click('#btn-again');
    await sleep(LITE ? 400 : 700);
    await page.evaluate(() => { window.__city.setElapsed(60); window.__city.finish(); });
    await sleep(300);
    const res3 = await page.evaluate(() => ({ avg: document.getElementById('r-avg').textContent, result: window.__city.getResult() }));
    check('finish: 均速钳制上限 33.1 km/h（60s 骑完 → 显示 33.1 而非 466.4）', res3.avg === '33.1' && res3.result.avg === 33.1, { avg: res3.avg });
    await page.click('#btn-back-start');
    await sleep(400);

    // 路线挑战：计时 + 评级 S/A/B/C + 本地最佳
    await page.click('#cli-mode .chip[data-mode="challenge"]');
    await sleep(200);
    const chStart = await page.evaluate(() => ({ mode: window.__city.getMode(), btn: document.getElementById('btn-start').textContent, desc: document.getElementById('mode-desc').textContent, kicker: document.getElementById('route-kicker').textContent, goal: document.getElementById('ride-goal').textContent }));
    check('mode: 开始界面可切到「路线挑战 · 计时」（按钮/说明/HUD 目标同步变化）', chStart.mode === 'challenge' && chStart.btn.includes('挑战') && chStart.desc.includes('评 S') && chStart.kicker.includes('路线挑战'), chStart);
    await page.click('#btn-start');
    await sleep(LITE ? 400 : 700);
    await page.evaluate(() => { window.__city.setElapsed(1100); window.__city.finish(); });
    await sleep(350);
    const chA = await page.evaluate(() => ({ rating: document.getElementById('r-rating').textContent, best: document.getElementById('result-best').textContent, title: document.getElementById('result-title').textContent, time: document.getElementById('r-time').textContent, result: window.__city.getResult(), saved: window.__city.getBest() }));
    rec.metrics.challenge = { first: { time: chA.time, rating: chA.rating, best: chA.best, saved: chA.saved } };
    check('challenge: 18:20（1100s）→ 评级 A，写入本地最佳 18:20', chA.title === '路线挑战完成' && chA.rating === 'A' && chA.time === '18:20' && chA.saved.bestSec === 1100 && chA.saved.bestRating === 'A' && chA.best.includes('18:20'), { rating: chA.rating, time: chA.time, saved: chA.saved, best: chA.best });
    await shot('08-挑战结算.png', '路线挑战结算：有效用时、均速、评级与本地最佳');
    await page.click('#btn-again');
    await sleep(LITE ? 400 : 700);
    const chTimer = await page.evaluate(() => ({ timer: document.getElementById('ride-timer').textContent, kicker: document.getElementById('route-kicker').textContent, goal: document.getElementById('ride-goal').textContent }));
    await page.evaluate(() => { window.__city.setElapsed(900); window.__city.finish(); });
    await sleep(350);
    const chS = await page.evaluate(() => ({ rating: document.getElementById('r-rating').textContent, best: document.getElementById('result-best').textContent, result: window.__city.getResult(), saved: window.__city.getBest() }));
    rec.metrics.challenge.second = { timer: chTimer, rating: chS.rating, best: chS.best, saved: chS.saved };
    check('challenge: HUD 显示计时与目标；15:00（900s）→ 评级 S 并刷新最佳（PB）', chTimer.timer.startsWith('用时 ') && chTimer.goal.length > 0 && chTimer.kicker.includes('路线挑战') && chS.rating === 'S' && chS.saved.bestSec === 900 && chS.saved.bestRating === 'S' && chS.saved.challengeRuns === 2 && chS.best.includes('本局刷新最佳'), { timer: chTimer, rating: chS.rating, saved: chS.saved, best: chS.best });
    await page.click('#btn-back-start');
    await sleep(400);
    await page.click('#cli-mode .chip[data-mode="free"]');
    await sleep(200);
    const st1 = await page.evaluate(() => ({ st: window.__city.getState(), start: window.__city.getHud().startVisible, hudHidden: window.__city.getHud().hudHidden, btn: document.getElementById('btn-start').textContent, mode: window.__city.getMode() }));
    check('finish: 回到开始界面（phase=ready、HUD 隐藏），可切回「自由兜风」', st1.st.phase === 'ready' && st1.start === true && st1.hudHidden === true && st1.mode === 'free' && st1.btn.includes('兜风'), { phase: st1.st.phase, start: st1.start, mode: st1.mode });
    await page.click('#btn-start');
    await sleep(LITE ? 400 : 700);
    const freeRun = await page.evaluate(() => ({ mode: window.__city.getState().mode, kicker: document.getElementById('route-kicker').textContent, goal: document.getElementById('ride-goal').textContent }));
    check('mode: 自由兜风 HUD 显示「自由兜风」定位与打卡进度目标（不限时）', freeRun.mode === 'free' && freeRun.kicker.includes('自由兜风') && /打卡 \d+\/16/.test(freeRun.goal), freeRun);
    const ecoC = await page.evaluate(() => ({ people: window.__city.peopleInfo(), traffic: window.__city.trafficInfo(), codex: window.__city.codexInfo(), col: window.__city.collectibles() }));
    rec.metrics.cityEcology = { people: { total: ecoC.people.total, active: ecoC.people.active, kinds: ecoC.people.kinds, drawCalls: ecoC.people.drawCalls }, traffic: { count: ecoC.traffic.count, kinds: ecoC.traffic.kinds, states: ecoC.traffic.states }, totals: ecoC.codex.totals };
    check('eco: 城市生态 v2（40 名 5 类行人 / 10 辆 2 类车流 / 内容池 16 打卡 + 8 补给 + 16 路遇）',
      ecoC.people.total === 40 && ['walker', 'browser', 'phone', 'jog', 'elder'].every(k => (ecoC.people.kinds[k] || 0) >= 1) && ecoC.people.drawCalls === 9 &&
      ecoC.traffic.count === 10 && (ecoC.traffic.kinds.delivery || 0) >= 1 && (ecoC.traffic.kinds.commuter || 0) >= 1 &&
      ecoC.col.stampTotal === 16 && ecoC.col.stopTotal === 8 && ecoC.codex.totals.encounters === 16,
      { kinds: ecoC.people.kinds, traffic: ecoC.traffic.kinds, totals: ecoC.codex.totals });

    // ---------- 11b. 迭代 4：城市基础交互（店铺对话分支 / 鸣笛 / 视角 / 拍照 / 路遇） ----------
    await page.evaluate(() => window.__city.teleport(1450, 6.9));
    await sleep(LITE ? 350 : 450);
    const promptI4 = await page.evaluate(() => ({ text: document.getElementById('city-prompt').textContent, vis: !document.getElementById('city-prompt').classList.contains('hidden'), col: window.__city.collectibles() }));
    await page.keyboard.press('KeyE');
    await sleep(220);
    const dlgOpen = await page.evaluate(() => ({ vis: !document.getElementById('city-dialogue').classList.contains('hidden'), title: document.getElementById('dlg-name').textContent, line: document.getElementById('dlg-line').textContent, inter: window.__city.getInteractions(), inert: document.getElementById('city-dialogue').inert }));
    check('iter4: 靠近路边店显示「按 E 进店」；按 E 打开对话分支（店名/店主台词，未直接记补给）',
      promptI4.vis && /按 E 进店/.test(promptI4.text) && dlgOpen.vis && dlgOpen.title.includes('便利店') && dlgOpen.line.length > 6 && dlgOpen.inter.dialogue && dlgOpen.inter.dialogue.stop === 'cp1' && dlgOpen.inter.encounter === null && !dlgOpen.inert, { prompt: promptI4.text, dlg: dlgOpen });
    await page.keyboard.press('Digit2');
    await sleep(180);
    const dlgAsk = await page.evaluate(() => ({ reply: document.getElementById('dlg-reply').textContent, vis: !document.getElementById('dlg-reply').classList.contains('hidden'), inter: window.__city.getInteractions() }));
    check('iter4: 对话分支「问路」给出下一段指引，面板保持打开且不消耗补给',
      /店主：“.+”.*琥珀色|非机动车道/.test(dlgAsk.reply) && dlgAsk.vis && dlgAsk.inter.dialogue && dlgAsk.inter.dialogue.asked === true, { reply: dlgAsk.reply, dialogue: dlgAsk.inter.dialogue });
    await shot('09-路边店对话.png', '迭代 4：城市路边店轻量对话分支（问路回复 + 补给/先走）');
    await page.keyboard.press('Digit1');
    await sleep(260);
    const dlgDone = await page.evaluate(() => ({ col: window.__city.collectibles(), hidden: document.getElementById('city-dialogue').classList.contains('hidden'), toast: document.getElementById('toast').textContent, inter: window.__city.getInteractions() }));
    check('iter4: 对话选择「补给」→ 记录歇脚 1/3、关闭对话、提示含店名',
      dlgDone.hidden && dlgDone.col.stops.includes('cp1') && dlgDone.col.stops.length === 1 && /歇了口气/.test(dlgDone.toast) && dlgDone.inter.dialogue === null, { col: dlgDone.col, toast: dlgDone.toast });

    const horn1 = await page.evaluate(() => ({ before: window.__city.getInteractions().hornCount }));
    await page.keyboard.press('KeyF');
    await sleep(120);
    const horn2 = await page.evaluate(() => ({ inter: window.__city.getInteractions(), btn: !!document.getElementById('btn-horn') }));
    check('iter4: F 键鸣笛 → 计数器 +1，触屏「喇叭」按钮在 DOM 中可用', horn2.inter.hornCount === horn1.before + 1 && horn2.btn === true, { before: horn1.before, after: horn2.inter.hornCount, btn: horn2.btn });

    await page.keyboard.press('KeyV');
    await sleep(180);
    const v1 = await page.evaluate(() => ({ view: window.__city.getView(), inter: window.__city.getInteractions(), label: document.getElementById('btn-view').textContent }));
    await shot('10-视角-第一人称.png', '迭代 4：城市第一人称视角（隐藏车身，仪表/街道前方视野）');
    await page.keyboard.press('KeyV');
    await sleep(180);
    const v2 = await page.evaluate(() => ({ view: window.__city.getView(), inter: window.__city.getInteractions() }));
    await shot('11-视角-远景.png', '迭代 4：城市远景视角（更高更远，看清车道与街景层次）');
    await page.keyboard.press('KeyV');
    await sleep(150);
    const v3 = await page.evaluate(() => window.__city.getView());
    check('iter4: V 键循环三种视角（追尾 → 第一人称隐藏车身 → 远景 → 追尾），按钮文字同步',
      v1.view === 'first' && v1.inter.heroVisible === false && /第一人称/.test(v1.label) && v2.view === 'far' && v2.inter.heroVisible === true && v3 === 'chase', { v1: { view: v1.view, heroVisible: v1.inter.heroVisible, label: v1.label }, v2: v2.view, v3 });

    await page.keyboard.press('KeyT');
    await sleep(320);
    const ph = await page.evaluate(() => ({ inter: window.__city.getInteractions(), photoUi: !document.getElementById('photo-ui').classList.contains('hidden'), body: document.body.classList.contains('photo-mode'), hudOp: getComputedStyle(document.getElementById('hud')).opacity, hudVis: getComputedStyle(document.getElementById('hud')).visibility }));
    await shot('12-拍照模式.png', '迭代 4：城市拍照模式（隐藏 HUD、可拖拽环绕/缩放/拍一张）');
    const ph2 = await page.evaluate(() => { const o = window.__city.photoOrbit(60, 12); const z = window.__city.photoZoom(-1); const c = window.__city.photoCapture(); return { o, z, c, inter: window.__city.getInteractions() }; });
    await page.keyboard.press('KeyT');
    await sleep(LITE ? 700 : 350);
    const ph3 = await page.evaluate(() => ({ inter: window.__city.getInteractions(), photoUi: !document.getElementById('photo-ui').classList.contains('hidden'), body: document.body.classList.contains('photo-mode'), hudOp: getComputedStyle(document.getElementById('hud')).opacity, hudVis: getComputedStyle(document.getElementById('hud')).visibility }));
    check('iter4: T 键进入拍照模式（隐藏 HUD、显示拍照栏）；可环绕/缩放/拍一张（计数+1）；T 退出恢复 HUD',
      ph.inter.photoOn === true && ph.photoUi && ph.body && ph.hudOp === '0' && ph.hudVis === 'hidden' && ph2.o.az !== ph.inter.photo.az && ph2.o.el !== ph.inter.photo.el && ph2.z < 8 && ph2.c.count === 1 && ph2.c.bytes > 10000 && ph3.inter.photoOn === false && ph3.photoUi === false && ph3.body === false && ph3.hudVis !== 'hidden' && parseFloat(ph3.hudOp) > 0.5, { ph, ph2, ph3 });

    const encTrig = await page.evaluate(() => { const ok = window.__city.triggerEncounter('courier'); return { ok, inter: window.__city.getInteractions(), vis: !document.getElementById('city-event').classList.contains('hidden'), title: document.getElementById('ev-title').textContent }; });
    const elEncA = await page.evaluate(() => window.__city.getState().elapsed);
    await sleep(LITE ? 500 : 650);
    const elEncB = await page.evaluate(() => window.__city.getState().elapsed);
    await page.click('#btn-ev-1');
    await sleep(220);
    const encDone = await page.evaluate(() => ({ inter: window.__city.getInteractions(), hidden: document.getElementById('city-event').classList.contains('hidden'), toast: document.getElementById('toast').textContent }));
    check('iter4: 路遇事件弹出（暂停用时，1.2 选项按钮可点）→ 选择后记录、关闭并重排下次触发',
      encTrig.ok && encTrig.vis && encTrig.title.includes('外卖小哥') && Math.abs(elEncB - elEncA) < 0.12 && encDone.hidden && encDone.inter.encounter === null && encDone.inter.encounters.length === 1 && encDone.inter.encounters[0].id === 'courier' && encDone.inter.encounterNext > 30, { title: encTrig.title, el: [elEncA, elEncB], encDone });

    // 结算补充：路遇次数 / 拍照 / 鸣笛 / 视角写入 result
    await page.evaluate(() => window.__city.finish());
    await sleep(300);
    const resI4 = await page.evaluate(() => ({ extra: document.getElementById('result-extra').textContent, result: window.__city.getResult() }));
    check('iter4: 结算补充「路遇 1 次」与 interactions 字段（hornCount/photoCount/encounters/view）',
      /路遇 1 次/.test(resI4.extra) && resI4.result && resI4.result.encounters.length === 1 && resI4.result.hornCount === horn2.inter.hornCount && resI4.result.photoCount === 1 && resI4.result.view === 'chase', { extra: resI4.extra, result: resI4.result });
    await page.click('#btn-back-start');
    await sleep(350);
    await page.click('#btn-start');
    await sleep(LITE ? 350 : 500);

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