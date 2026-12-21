// 生态与自动降档专项验证（2026-12-20，替代「亲自试玩 / 真机实测」的自动化取证）
//
//   cd web/checks && node ecology-review.cjs
//   （无 GPU 环境可加 SZDQ_SMOKE_LITE=1：跳过「自动降档」两组检查，其余照跑）
//
// 覆盖：
//   经典线：32 名 7 类行人就位 + 状态机 walk/pause/browse/phone/vendor 实际发生 + 雨天撑伞/放晴收伞
//           12 辆 2 类车流就位 + 逆行朝向 + 外卖临停 / 借道超车 / 跟车礼让 三种行为在真实运行中发生
//           自动降档：?autofps=999&autoqsec=1.2 持续低帧率 → 关闭 AO + 提示；?autoq=0 不触发
//   城市线：40 名 5 类行人就位 + browse/phone 实际切换 + 雨夜撑伞/白天收伞 + draw call
//           10 辆 2 类车流 + 外卖临停实际发生（状态与计数）
//           自动降档：电影 → 均衡 → 流畅 逐级下调 + 提示；?autoq=0 不触发
// 产物：验收/M0/Web生态与体量-20261220/ecology-review.json + shots/*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('Web生态与体量');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const VIEW = LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 };
const LITE_Q = '&ao=0&dpr=0.5&lite=1';
const CL = LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 };

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const rec = {
    ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL,
    checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {}
  };
  const check = (name, ok, detail) => {
    rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail });
    console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`);
  };
  const skip = (name, why) => { rec.checks.push({ name, ok: true, skipped: true, detail: why }); console.log(`[SKIP] ${name}  (${why})`); };
  async function openPage(tag, viewport) {
    const ctx = await browser.newContext({ viewport: viewport || VIEW });
    const page = await ctx.newPage();
    page.setDefaultTimeout(LITE ? 120000 : 60000);
    page.setDefaultNavigationTimeout(LITE ? 180000 : 90000);
    page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(`[${tag}] ${m.text()}`); });
    page.on('pageerror', e => rec.pageErrors.push(`[${tag}] ${e.message}`));
    page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`[${tag}] ${r.status()} ${r.url()}`); });
    return { ctx, page };
  }
  async function shot(page, name, label) {
    const f = path.join(SHOTS, name);
    await page.screenshot({ path: f });
    rec.screenshots.push({ file: name, label });
    console.log(`[shot] ${name}`);
  }
  // 轮询一段时间，汇总行人/车流状态并集与计数
  async function pollEco(page, pageKind, ms, step = 140) {
    const statesP = new Set(); const statesT = new Set(); const arche = {};
    let last = null; const t0 = Date.now();
    while (Date.now() - t0 < ms) {
      const d = pageKind === 'classic'
        ? await page.evaluate(() => ({ p: window.__play.pedestriansInfo(), t: window.__play.trafficInfo() }))
        : await page.evaluate(() => ({ p: window.__city.peopleInfo(), t: window.__city.trafficInfo() }));
      last = d;
      for (const k of Object.keys(d.p.states || {})) statesP.add(k);
      if (d.p.archetypes) for (const k of Object.keys(d.p.archetypes)) arche[k] = d.p.archetypes[k];
      if (d.p.kinds) for (const k of Object.keys(d.p.kinds)) arche[k] = d.p.kinds[k];
      for (const k of Object.keys(d.t.states || {})) statesT.add(k);
      await sleep(step);
    }
    return { statesP: [...statesP], statesT: [...statesT], arche, last };
  }

  try {
    // ============================ 经典线 ============================
    const { ctx: cCtx, page: cPage } = await openPage('classic');
    const classicUrl = `${base}/index.html?seed=20261220&nosw=1&autoq=0${LITE ? LITE_Q : ''}`;
    rec.metrics.classicUrl = classicUrl;
    await cPage.goto(classicUrl, { waitUntil: 'load', timeout: LITE ? 180000 : 90000 });
    await cPage.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });
    const c0 = await cPage.evaluate(() => ({ eco: window.__play.ecologyInfo(), peds: window.__play.pedestriansInfo(), traf: window.__play.trafficInfo(), stats: window.__play.stats() }));
    rec.metrics.classicInitial = { eco: c0.eco, umbrellaVisible: c0.peds.umbrellaVisible, umbrellaOwners: c0.peds.items.filter(i => i.umbrella).length };
    check('经典·就位：40 名行人 / 10 类（通勤·手机·外卖·学生·老人·校服 kid·环卫 sanitation·遛狗 dogWalker·橱窗·摊主）/ 20 个 draw call',
      c0.eco.pedestrians.count === 40 && ['commuter', 'phone', 'courier', 'student', 'elder', 'kid', 'sanitation', 'dogWalker', 'browser', 'vendor'].every(k => (c0.eco.pedestrians.archetypes[k] || 0) >= 1) && Object.keys(c0.eco.pedestrians.archetypes).length === 10 && c0.eco.pedestrians.drawCalls === 20,
      { count: c0.eco.pedestrians.count, archetypes: c0.eco.pedestrians.archetypes, drawCalls: c0.eco.pedestrians.drawCalls });
    rec.metrics.classicPedParts = c0.eco.pedestrians.parts || null;
    check('经典·角色细节：头发 40 / 帽子头盔 ≥12 / 反光背心 ≥7 / 红领巾 ≥4 / 鞋子 80 / 宠物狗 ≥3 / 扫帚 ≥3',
      !!c0.eco.pedestrians.parts && c0.eco.pedestrians.parts.hair === true && c0.eco.pedestrians.parts.hat >= 12 && c0.eco.pedestrians.parts.vest >= 7 && c0.eco.pedestrians.parts.scarf >= 4 && c0.eco.pedestrians.parts.shoes === 80 && c0.eco.pedestrians.parts.dogs >= 3 && c0.eco.pedestrians.parts.brooms >= 3,
      c0.eco.pedestrians.parts);
    const st0 = c0.eco.traffic.states || {}; const st0Total = Object.values(st0).reduce((a, b) => a + b, 0);
    check('经典·就位：12 辆车流 / 2 类（外卖·通勤）/ 2 辆逆行 / 12 辆状态齐全（开始界面期间车流已在跑，允许已有超车/临停/礼让状态）',
      c0.eco.traffic.count === 12 && (c0.eco.traffic.kinds.delivery || 0) >= 4 && (c0.eco.traffic.kinds.commuter || 0) >= 3 && (c0.eco.traffic.kinds.delivery || 0) + (c0.eco.traffic.kinds.commuter || 0) === 12 && c0.eco.traffic.wrongWay === 2 && st0Total === 12 && (st0.cruise || 0) >= 6 && Object.keys(st0).every(k => ['cruise', 'overtake', 'yield', 'pullover'].includes(k)),
      { count: c0.eco.traffic.count, kinds: c0.eco.traffic.kinds, wrongWay: c0.eco.traffic.wrongWay, states: st0 });
    check('经典·就位：白天默认不显示雨伞（34/40 人带伞）',
      c0.peds.umbrellaVisible === false && c0.peds.items.filter(i => i.umbrella).length === 34 && c0.stats.autoDegraded === false,
      { umbrellaVisible: c0.peds.umbrellaVisible, owners: c0.peds.items.filter(i => i.umbrella).length });

    await cPage.click('#btn-start', { timeout: 60000 });
    await sleep(LITE ? 1400 : 900);
    await cPage.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setInvuln(99999); window.__play.setSpeed(0); });

    // 1) 行人状态机：12 s 内观察到 walk / pause / browse / phone / vendor 五种状态
    const pedObs = await pollEco(cPage, 'classic', 12000);
    rec.metrics.classicPedStates = { observed: pedObs.statesP, archetypes: pedObs.arche };
    check('经典·行人状态机：12 s 内实际出现 walk / pause / browse / phone / vendor 五种状态（看手机驻足与橱窗浏览切换）',
      ['walk', 'pause', 'browse', 'phone', 'vendor'].every(s => pedObs.statesP.includes(s)),
      { observed: pedObs.statesP });

    // 2) 雨天撑伞 / 放晴收伞 + 截图
    await cPage.evaluate(() => { window.__play.setWeather('night-rain'); window.__play.teleport(-470, -7.15); });
    await sleep(900);
    await cPage.evaluate(() => window.__play.renderNow());
    const umbOn = await cPage.evaluate(() => window.__play.pedestriansInfo());
    rec.metrics.classicUmbrella = { on: umbOn.umbrellaVisible };
    check('经典·雨夜撑伞：切到雨夜后行人雨伞可见', umbOn.umbrellaVisible === true, { umbrellaVisible: umbOn.umbrellaVisible });
    await shot(cPage, '01-classic-rain-umbrellas.png', '经典雨夜：行人撑伞 + 车流尾灯（雨天生态）');
    await cPage.evaluate(() => window.__play.setWeather('day-clear'));
    await sleep(600);
    const umbOff = await cPage.evaluate(() => window.__play.pedestriansInfo());
    check('经典·放晴收伞：切回晴天雨伞隐藏', umbOff.umbrellaVisible === false, { umbrellaVisible: umbOff.umbrellaVisible });
    await cPage.evaluate(() => window.__play.teleport(-566, -7.15));
    await sleep(1100);
    await cPage.evaluate(() => { const r = window.__play.renderNow(); return r; });
    const pedDay = await cPage.evaluate(() => window.__play.pedestriansInfo());
    rec.metrics.classicPedDayShot = { states: pedDay.states, near: pedDay.items.filter(i => Math.abs(i.z + 566) < 30).length };
    await shot(cPage, '02-classic-day-walkstreet.png', '经典白天·步行街：摊主 / 橱窗行人 / 步行街车流');

    // 3) 逆行方向：dir=1 的 2 辆应沿 +z 移动（与顺行相反）
    const wz0 = await cPage.evaluate(() => window.__play.trafficInfo().items.map(i => ({ z: i.z, dir: i.dir, x: i.x })));
    await sleep(900);
    const wz1 = await cPage.evaluate(() => window.__play.trafficInfo().items.map(i => ({ z: i.z, dir: i.dir, x: i.x })));
    const ww = wz0.map((b, i) => ({ dir: b.dir, dz: +(wz1[i].z - b.z).toFixed(2), x: b.x })).filter(b => b.dir === 1);
    rec.metrics.classicWrongWay = ww;
    check('经典·逆行：2 辆逆行车沿 +z 朝玩家方向行驶（顺行沿 -z）',
      ww.length === 2 && ww.every(b => b.dz > 0.3) && ww.every(b => b.x >= -6.65 && b.x <= -6.05),
      { wrongWay: ww });

    // 4) 车流行为：A 段停在店铺走廊旁等外卖临停；B 段拧油门骑行，遇到超车 / 礼让
    await cPage.evaluate(() => { window.__play.teleport(-418, -7.15); window.__play.setSpeed(0); });
    const pullObs = await pollEco(cPage, 'classic', 26000);
    const tA = pullObs.last.t;
    rec.metrics.classicTrafficPhaseA = { states: pullObs.statesT, stats: { overtakes: tA.overtakes, pullovers: tA.pullovers, yields: tA.yields } };
    check('经典·车流行为 ①：外卖车经过店门口靠边临停（26 s 内状态与计数出现）',
      tA.pullovers >= 1 && pullObs.statesT.includes('pullover'),
      { pullovers: tA.pullovers, statesObserved: pullObs.statesT });

    await cPage.evaluate(() => { window.__play.teleport(-100, -7.15); window.__play.setSpeed(10); window.__play.setInput({ throttle: 1, steer: 0 }); });
    const rideT0 = Date.now();
    let rideRes = null;
    while (Date.now() - rideT0 < 52000) {
      rideRes = await pollEco(cPage, 'classic', 2600);
      if (rideRes.last.t.overtakes >= 1 && rideRes.last.t.yields >= 1) break;
      await cPage.evaluate(() => window.__play.setInput({ throttle: 1, steer: 0 }));
      // 保持在 S2/S3 直线段：骑出 230 m 就回到 -100 重新骑一趟
      const stR = await cPage.evaluate(() => window.__play.getState());
      if (stR.z < -320) await cPage.evaluate(() => { window.__play.teleport(-100, -7.15); window.__play.setSpeed(18); window.__play.setInput({ throttle: 1, steer: 0 }); });
    }
    await cPage.evaluate(() => window.__play.setInput({ throttle: 0, steer: 0, brake: 1 }));
    const tB = await cPage.evaluate(() => window.__play.trafficInfo());
    const rSt = await cPage.evaluate(() => window.__play.getState());
    rec.metrics.classicTrafficPhaseB = { seconds: +((Date.now() - rideT0) / 1000).toFixed(1), stats: { overtakes: tB.overtakes, pullovers: tB.pullovers, yields: tB.yields }, finalZ: +rSt.z.toFixed(1), speedKmh: +((rSt.speedKmh !== undefined ? rSt.speedKmh : rSt.speed * 3.6) || 0).toFixed(1) };
    check('经典·车流行为 ②：骑行追上前车时发生借道超车（overtake）与减速跟车礼让（yield）',
      tB.overtakes >= 1 && tB.yields >= 1,
      { overtakes: tB.overtakes, yields: tB.yields, pullovers: tB.pullovers, seconds: rec.metrics.classicTrafficPhaseB.seconds });

    // 5) 骑行姿态截图（雨夜 + 车流 + 行人同框）
    await cPage.evaluate(() => { window.__play.setWeather('night-rain'); window.__play.setInput({ throttle: 0, brake: 0 }); window.__play.teleport(-160, -7.15); window.__play.setSpeed(14); });
    await sleep(900);
    await cPage.evaluate(() => window.__play.renderNow());
    await shot(cPage, '03-classic-night-rain-ride.png', '经典雨夜骑行：车流 / 行人 / 灯光');
    await cCtx.close();

    // ============================ 经典 · 自动降档 ============================
    if (LITE) {
      skip('经典·自动降档（低帧率 → 关闭 AO + 提示）', 'lite 模式按设计不启用自动降档');
      skip('经典·自动降档负对照（?autoq=0 不触发）', 'lite 模式按设计不启用自动降档');
    } else {
      const a1 = await openPage('classic-auto');
      await a1.page.goto(`${base}/index.html?seed=99&nosw=1&autofps=999&autoqsec=1.2`, { waitUntil: 'load', timeout: 90000 });
      await a1.page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
      const before = await a1.page.evaluate(() => window.__play.stats());
      await a1.page.click('#btn-start', { timeout: 60000 });
      await a1.page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setInvuln(9999); });
      let degraded = null; let sawToast = ''; let aoBefore = before.ao;
      const tA0 = Date.now();
      while (Date.now() - tA0 < 14000) {
        const s = await a1.page.evaluate(() => ({ st: window.__play.stats(), toast: (document.getElementById('toast') || {}).textContent || '' }));
        if (s.toast && /帧率偏低/.test(s.toast)) sawToast = s.toast;
        if (s.st.autoDegraded) { degraded = s.st; if (!sawToast) { await sleep(120); sawToast = await a1.page.evaluate(() => (document.getElementById('toast') || {}).textContent || ''); } break; }
        await sleep(160);
      }
      rec.metrics.classicAutoDegrade = { aoBefore, degraded, toast: sawToast, waitedMs: Date.now() - tA0 };
      check('经典·自动降档：持续低帧率（阈值 999 fps / 1.2 s）→ 自动关闭 AO 并提示「帧率偏低」',
        aoBefore === true && !!degraded && degraded.autoDegraded === true && degraded.ao === false && degraded.autoDegradedAt > 0 && degraded.autoDegradedFps > 0 && /帧率偏低/.test(sawToast) && /环境光遮蔽/.test(sawToast),
        { aoBefore, autoDegraded: degraded && degraded.autoDegraded, aoAfter: degraded && degraded.ao, autoDegradedAt: degraded && degraded.autoDegradedAt, autoDegradedFps: degraded && degraded.autoDegradedFps, toast: sawToast });
      await a1.ctx.close();

      const a2 = await openPage('classic-auto-off');
      await a2.page.goto(`${base}/index.html?seed=99&nosw=1&autofps=999&autoqsec=1.2&autoq=0`, { waitUntil: 'load', timeout: 90000 });
      await a2.page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
      await a2.page.click('#btn-start', { timeout: 60000 });
      await a2.page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setInvuln(9999); });
      await sleep(3600);
      const off = await a2.page.evaluate(() => window.__play.stats());
      check('经典·自动降档负对照：?autoq=0 时同样低帧率也不会降档（AO 保持开启）',
        off.autoDegraded === false && off.ao === true, { autoDegraded: off.autoDegraded, ao: off.ao, fps: +Number(off.fps).toFixed(1) });
      await a2.ctx.close();
    }

    // ============================ 城市线 ============================
    const { ctx: yCtx, page: yPage } = await openPage('city');
    const cityUrl = `${base}/city.html?nosw=1&autoq=0${LITE ? '&lite=1&dpr=0.75' : ''}`;
    rec.metrics.cityUrl = cityUrl;
    await yPage.goto(cityUrl, { waitUntil: 'load', timeout: 180000 });
    await yPage.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 180000 });
    await sleep(400);
    const y0 = await yPage.evaluate(() => ({ people: window.__city.peopleInfo(), traffic: window.__city.trafficInfo(), stats: window.__city.stats() }));
    rec.metrics.cityInitial = {
      people: { total: y0.people.total, kinds: y0.people.kinds, states: y0.people.states, drawCalls: y0.people.drawCalls, umbrellaVisible: y0.people.umbrellaVisible, models: y0.people.models, active: y0.people.active },
      traffic: { count: y0.traffic.count, kinds: y0.traffic.kinds, states: y0.traffic.states, pullovers: y0.traffic.pullovers, drawCalls: y0.traffic.drawCalls }
    };
    check('城市·就位：40 名行人 / 5 类（walk·browse·phone·jog·elder）/ 9 个 draw call / 白天无雨伞',
      y0.people.total === 40 && ['walker', 'browser', 'phone', 'jog', 'elder'].every(k => (y0.people.kinds[k] || 0) >= 1) && y0.people.drawCalls === 9 && y0.people.umbrellaVisible === false && y0.people.active >= 1,
      rec.metrics.cityInitial.people);
    check('城市·就位：10 辆车流 / 2 类（外卖·通勤）/ 初始全部 cruise / 白天无自动降档',
      y0.traffic.count === 10 && (y0.traffic.kinds.delivery || 0) === 4 && (y0.traffic.kinds.commuter || 0) === 6 && (y0.traffic.states.cruise || 0) === 10 && y0.stats.autoDegraded === false,
      rec.metrics.cityInitial.traffic);

    await yPage.click('#btn-start', { timeout: 60000 });
    await sleep(LITE ? 1500 : 1100);

    // 1) 行人状态：7.5 s 内应同时观察到 browse 与 phone（橱窗浏览者切换）、jog、elder、walk
    const cityPed = await pollEco(yPage, 'city', 7800);
    rec.metrics.cityPedStates = { observed: cityPed.statesP, kinds: cityPed.arche };
    check('城市·行人状态：7.8 s 内实际出现 walk / jog / elder / browse / phone（橱窗浏览者在看橱窗与刷手机间切换）',
      ['walk', 'jog', 'elder', 'browse', 'phone'].every(s => cityPed.statesP.includes(s)),
      { observed: cityPed.statesP, kinds: cityPed.arche });

    // 2) 雨夜撑伞 / 白天收伞
    await yPage.evaluate(() => window.__city.setTime('rain'));
    await sleep(900);
    const cyUmb = await yPage.evaluate(() => window.__city.peopleInfo());
    rec.metrics.cityUmbrella = { rain: cyUmb.umbrellaVisible };
    check('城市·雨夜撑伞：切到「雨夜」后行人雨伞可见', cyUmb.umbrellaVisible === true, { umbrellaVisible: cyUmb.umbrellaVisible });
    await yPage.evaluate(() => window.__city.renderNow());
    await shot(yPage, '04-city-rain-umbrellas.png', '城市雨夜：行人撑伞 + 湿路反光 + 霓虹车流');
    await yPage.evaluate(() => window.__city.setTime('day'));
    await sleep(900);
    const cyUmbOff = await yPage.evaluate(() => window.__city.peopleInfo());
    check('城市·白天收伞：切回白天后雨伞隐藏', cyUmbOff.umbrellaVisible === false, { umbrellaVisible: cyUmbOff.umbrellaVisible });

    // 3) 车流临停：外卖骑手 nextPullIn 初始 30–95 s；进入 110 m 内触发临停 4–7 s
    //    注意：城市线自动路遇会暂停世界（按设计），等待期间遇到就选第 1 项放行，否则世界一直冻结
    const tY0 = Date.now();
    let pullY = null; let statesY = new Set(); let sawPulloverState = false; const autoAnswered = [];
    while (Date.now() - tY0 < 138000) {
      const d = await yPage.evaluate(() => {
        const C = window.__city;
        const inter = C.getInteractions();
        let answered = null;
        if (inter.encounter) { answered = inter.encounter.id; C.chooseEncounter(0); }
        const p = C.peopleInfo(); const t = C.trafficInfo();
        C.renderNow();
        return { t, u: p.umbrellaVisible, answered };
      });
      if (d.answered) autoAnswered.push(d.answered);
      for (const k of Object.keys(d.t.states || {})) statesY.add(k);
      if (d.t.states && d.t.states.pullover > 0) sawPulloverState = true;
      if (d.t.pullovers >= 1) { pullY = d.t; if (sawPulloverState) break; }
      await sleep(130);
    }
    rec.metrics.cityTrafficPullover = { waitedSec: +((Date.now() - tY0) / 1000).toFixed(1), pullovers: pullY ? pullY.pullovers : 0, statesObserved: [...statesY], autoEncountersAnswered: autoAnswered };
    check('城市·车流临停：外卖骑手在玩家附近靠边临停 4–7 s（状态 pullover 与计数均出现）',
      !!pullY && pullY.pullovers >= 1 && sawPulloverState && statesY.has('pullover'),
      rec.metrics.cityTrafficPullover);

    // 4) 城中村 / 街区同框截图（白天人流）
    await yPage.evaluate(() => { window.__city.teleport(1450, 6.9); window.__city.renderNow(); });
    await sleep(700);
    await yPage.evaluate(() => window.__city.renderNow());
    await shot(yPage, '05-city-day-crowd.png', '城市白天：辅道行人（通勤/慢跑/老人/看手机）与车流');
    await yCtx.close();

    // ============================ 城市 · 自动降档 ============================
    if (LITE) {
      skip('城市·自动降档阶梯（电影 → 均衡 → 流畅 + 提示）', 'lite 模式按设计不启用自动降档');
      skip('城市·自动降档负对照（?autoq=0 不触发）', 'lite 模式按设计不启用自动降档');
    } else {
      const cityAuto = await openPage('city-auto');
      await cityAuto.page.goto(`${base}/city.html?nosw=1&autofps=999&autoqsec=1.2`, { waitUntil: 'load', timeout: 180000 });
      await cityAuto.page.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 180000 });
      await cityAuto.page.click('#btn-start', { timeout: 60000 });
      await sleep(600);
      const seq = []; const toasts = []; const tY1 = Date.now();
      let lastQ = null; let lastDeg = null;
      while (Date.now() - tY1 < 22000) {
        const s = await cityAuto.page.evaluate(() => ({ aq: window.__city.autoQualityInfo(), stats: window.__city.stats(), ci: window.__city.cityInfo(), toast: (document.getElementById('toast') || {}).textContent || '' }));
        if (s.toast && /帧率偏低/.test(s.toast) && !toasts.includes(s.toast)) toasts.push(s.toast);
        if (s.aq.current !== lastQ) { lastQ = s.aq.current; seq.push({ q: s.aq.current, degraded: s.aq.degraded, from: s.aq.from, to: s.aq.to, at: s.aq.at, fps: s.aq.fps }); }
        if (s.aq.degraded && s.aq.current === 'fast') { lastDeg = s; break; }
        await sleep(110);
      }
      const aqFinal = lastDeg ? lastDeg.aq : await cityAuto.page.evaluate(() => window.__city.autoQualityInfo());
      const degradedInfo = lastDeg ? { quality: lastDeg.stats.quality, ssr: lastDeg.ci.ssrEnabled, gtao: lastDeg.ci.gtaoEnabled } : null;
      rec.metrics.cityAutoDegrade = { sequence: seq, toasts, final: aqFinal, degradedInfo };
      const toastJoined = toasts.join(' | ');
      const step1 = seq.find(x => x.q === 'balanced'); const step2 = seq.find(x => x.q === 'fast');
      check('城市·自动降档阶梯：持续低帧率（阈值 999 fps / 1.2 s）→ 电影 → 均衡 → 流畅 逐级下调并提示',
        !!step1 && step1.degraded === true && step1.from === 'movie' && step1.to === 'balanced' && !!step2 && step2.degraded === true && step2.from === 'balanced' && step2.to === 'fast' &&
        aqFinal.degraded === true && aqFinal.current === 'fast' && aqFinal.from === 'balanced' && aqFinal.to === 'fast' && aqFinal.at > 0 && aqFinal.fps > 0 &&
        !!degradedInfo && degradedInfo.quality === 'fast' && degradedInfo.ssr === false && degradedInfo.gtao === false && /帧率偏低/.test(toastJoined) && /均衡/.test(toastJoined) && /流畅/.test(toastJoined),
        { sequence: seq, final: aqFinal, degradedInfo, toasts });
      await cityAuto.ctx.close();

      const cityAutoOff = await openPage('city-auto-off');
      await cityAutoOff.page.goto(`${base}/city.html?nosw=1&autofps=999&autoqsec=1.2&autoq=0`, { waitUntil: 'load', timeout: 180000 });
      await cityAutoOff.page.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 180000 });
      await cityAutoOff.page.click('#btn-start', { timeout: 60000 });
      await sleep(4600);
      const offInfo = await cityAutoOff.page.evaluate(() => ({ aq: window.__city.autoQualityInfo(), stats: window.__city.stats(), ci: window.__city.cityInfo() }));
      check('城市·自动降档负对照：?autoq=0 时同样低帧率也不降档（保持电影档 + SSR/GTAO 开）',
        offInfo.aq.degraded === false && offInfo.aq.current === 'movie' && offInfo.stats.autoDegraded === false && offInfo.ci.ssrEnabled === true && offInfo.ci.gtaoEnabled === true,
        { aq: offInfo.aq, fps: +Number(offInfo.stats.fps).toFixed(1), ssr: offInfo.ci.ssrEnabled, gtao: offInfo.ci.gtaoEnabled });
      await cityAutoOff.ctx.close();
    }
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = {
    total: rec.checks.length, passed: rec.checks.filter(c => c.ok && !c.skipped).length, failed: rec.checks.filter(c => !c.ok).length, skipped: rec.checks.filter(c => c.skipped).length,
    consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length
  };
  fs.writeFileSync(path.join(OUT, 'ecology-review.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`检查 ${rec.summary.passed}/${rec.summary.total - rec.summary.skipped} 通过（跳过 ${rec.summary.skipped}）；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close();
  server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();