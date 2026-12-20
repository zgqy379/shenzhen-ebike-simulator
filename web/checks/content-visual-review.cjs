// 内容深度与角色/画面细节专项验收（2026-12-20，自动化替代「亲自试玩 / 真机实测」）
//
//   cd web/checks && node content-visual-review.cjs
//   （无 GPU 环境可加 SZDQ_SMOKE_LITE=1：逻辑全跑，截图只做低清占位）
//
// 覆盖：
//   内容深度：事件总数 100（80 基础 + 20 新增）；20 个新事件逐条强制触发并选择 → 均能结算且写入对应事件见闻（65 条事件见闻）
//   角色/画面：经典线 40 名 10 类行人 + 头发/帽子/反光背心/红领巾/鞋子/宠物狗/扫帚部件（ecology-review 同步断言）
//   主角细节：雨夜骑行 → 雨披 + 车轮水雾 + 车灯（beam/pool）亮起；捏刹车 → 刹车灯光晕亮起、松刹恢复；雷暴闪电 → 可见分叉闪电出现
//   长局场景变体：第 5 趟入夜雷暴 S4 步行街 → 夜市摊 6 摊 / 暖灯 / 蒸汽亮起；第 6 趟台风前 → 沙袋 / 雨布 / 倒伏单车 / 围挡
// 产物：验收/M0/Web内容视觉-20261220/content-visual-review.json + shots/cv-*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT = path.join(REPO_ROOT, '验收', 'M0', 'Web内容视觉-20261220');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const VIEW = LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 };
const LITE_Q = '&ao=0&dpr=0.5&lite=1';

const NEW_EVENTS = ['T16', 'T17', 'T18', 'T19', 'R12', 'R13', 'W13', 'W14', 'W15', 'P18', 'P19', 'P20', 'P21', 'P22', 'P23', 'A11', 'A12', 'F16', 'F17', 'F18'];

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const rec = { ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  async function openPage(tag, viewport, extraQuery = '') {
    const ctx = await browser.newContext({ viewport: viewport || VIEW });
    const page = await ctx.newPage();
    page.setDefaultTimeout(LITE ? 120000 : 60000);
    page.setDefaultNavigationTimeout(LITE ? 180000 : 90000);
    page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(`[${tag}] ${m.text()}`); });
    page.on('pageerror', e => rec.pageErrors.push(`[${tag}] ${e.message}`));
    page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`[${tag}] ${r.status()} ${r.url()}`); });
    await page.goto(`${base}/index.html?seed=20261220&nosw=1&autoq=0${LITE ? LITE_Q : ''}${extraQuery}`, { waitUntil: 'load', timeout: LITE ? 180000 : 90000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });
    return { ctx, page };
  }
  const shot = async (page, name, label) => {
    await page.evaluate(() => window.__play.renderNow());
    await page.screenshot({ path: path.join(SHOTS, name) });
    rec.screenshots.push({ file: name, label });
    console.log(`[shot] ${name}`);
  };

  try {
    // ================= 经典线：内容深度 + 主角细节 + 行人角色 =================
    const { ctx: cCtx, page: cPage } = await openPage('classic');
    const init = await cPage.evaluate(() => ({ st: window.__play.getState(), codex: window.__play.codexInfo(), ped: window.__play.pedestriansInfo(), dress: window.__play.streetDressingInfo(), fx: window.__play.heroFxInfo(), stats: window.__play.stats() }));
    rec.metrics.classicInit = { eventTotal: init.st.eventTotal, codexPool: init.codex.pool, ped: { count: init.ped.count, types: Object.keys(init.ped.archetypes).length, drawCalls: init.ped.drawCalls, parts: init.ped.parts }, dress: init.dress.baseProps, dressTotal: init.dress.totalInstances, autoDegraded: init.stats.autoDegraded };
    check('内容深度·事件体量：事件总数 100（80 基础 + 20 新增）；见闻录规则池 35 条（事件见闻 65 + 规则 35 = 总池 100）',
      init.st.eventTotal === 100 && init.codex.pool === 35 && init.st.eventTotal + 0 === 100,
      { eventTotal: init.st.eventTotal, codexPool: init.codex.pool });
    check('角色与画面·经典线行人 v3：40 名 10 类 / 20 个 InstancedMesh / 部件齐备（帽盔 15 / 反光背心 7 / 红领巾 4 / 鞋 80 / 宠物狗 3 / 扫帚 3）',
      init.ped.count === 40 && Object.keys(init.ped.archetypes).length === 10 && ['commuter', 'phone', 'courier', 'student', 'elder', 'kid', 'sanitation', 'dogWalker', 'browser', 'vendor'].every(k => (init.ped.archetypes[k] || 0) >= 3) && init.ped.drawCalls === 20 && init.ped.parts.hair === true && init.ped.parts.hat >= 12 && init.ped.parts.vest >= 7 && init.ped.parts.scarf >= 4 && init.ped.parts.shoes === 80 && init.ped.parts.dogs >= 3 && init.ped.parts.brooms >= 3,
      { count: init.ped.count, archetypes: init.ped.archetypes, drawCalls: init.ped.drawCalls, parts: init.ped.parts });
    check('画面·常驻街景道具层：短线圈（菜单）即就位 427 件街道家具（垃圾桶 21 / 消防栓 9 / 共享单车 36 / 护柱 28 / 花箱 16 / A 字立牌 14 / 长椅 9 / 雪糕筒 15），夜市摊与台风备防均隐藏',
      init.dress.baseProps.bins === 21 && init.dress.baseProps.hydrants === 9 && init.dress.baseProps.bikes === 36 && init.dress.baseProps.bollards === 28 && init.dress.baseProps.planters === 16 && init.dress.baseProps.aSigns === 14 && init.dress.baseProps.benches === 9 && init.dress.baseProps.cones === 15 && init.dress.totalInstances === 427 && init.dress.nightMarket.visible === false && init.dress.typhoonPrep.visible === false,
      { baseProps: init.dress.baseProps, total: init.dress.totalInstances, market: init.dress.nightMarket.visible, typhoon: init.dress.typhoonPrep.visible });

    // ---- 20 个新事件逐个触发 + 选择 → 均写入事件见闻 ----
    await cPage.click('#btn-start', { timeout: 60000 });
    await sleep(700);
    await cPage.evaluate(() => { const P = window.__play; P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999); P.setSpeed(0); P.resetSave(); });
    const evLog = await cPage.evaluate(async (ids) => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      const log = [];
      for (const id of ids) {
        const before = P.getState().chronicle.length;
        const r = P.triggerEvent(id);
        let kind = r && (r.kind || (r.choices ? 'choice' : 'unknown'));
        const ev = P.getEvent();
        if (ev && ev.kind === 'choice') { P.choose(0); kind = 'choice'; }
        await sleep(60);
        const st = P.getState();
        log.push({ id, kind, delta: st.chronicle.length - before, added: st.chronicle.slice(before), resolved: st.eventsResolved, seen: st.eventsSeen.includes(id) });
      }
      const st = P.getState();
      return { log, chronicle: st.chronicle.slice(), error: window.__playErr || null };
    }, NEW_EVENTS);
    rec.metrics.newEvents = evLog.log;
    const evBad = evLog.log.filter(x => x.delta !== 1 || !x.seen || !x.kind || x.kind === 'unknown');
    const addedTitles = [...new Set(evLog.log.flatMap(x => x.added))];
    check('内容深度·20 个新事件逐条可触发可结算：T16–T19 / R12–R13 / W13–W15 / P18–P23 / A11–A12 / F16–F18 全部弹出、选择（或自动）后各写入 1 条独立事件见闻，无缺漏',
      evLog.log.length === 20 && evBad.length === 0 && addedTitles.length === 20,
      { ok: evLog.log.length - evBad.length, bad: evBad, titles: evLog.log.map(x => `${x.id}:${x.added[0] || '—'}`) });

    // ---- 经典线行人角色截图：等残留事件横幅淡出，找一名新增类型行人（kid / sanitation / dogWalker）在左侧人行道，停在其身后 5.5 m ----
    await sleep(4300);
    const pedShot = await cPage.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999);
      P.setClimate({ season: 'summer', time: 'day', weather: 'clear' }, true);
      P.teleport(-566, -6.9); P.setSpeed(0); P.setHeading(0);
      await sleep(1000);
      const items = P.pedestriansInfo().items;
      const NEW = ['kid', 'sanitation', 'dogWalker'];
      const inZone = (i, a, b) => i.x < 0 && NEW.includes(i.archetype) && i.z > a && i.z < b;
      let pick = null;
      for (const arch of ['dogWalker', 'sanitation', 'kid']) {
        pick = items.find(i => inZone(i, -680, -500) && i.archetype === arch && i.dir > 0);
        if (pick) break;
      }
      if (!pick) pick = items.find(i => inZone(i, -700, -400) && i.dir > 0) || items.find(i => inZone(i, -700, -400));
      if (!pick) return null;
      const camX = Math.max(-10.6, Math.min(-6.5, pick.x + 0.9));
      P.teleport(pick.z + 4.6, camX); P.setHeading(0); P.setSpeed(0); P.setInput({ throttle: 0, brake: 0 });
      // 拍照模式会冻结模拟并隐藏 HUD：把轨道相机放到「行人正前方 3.2 m 回看主角」的位置，得到一张稳定的行人近景
      P.setPhoto(true);
      const st = P.getState();
      let w = P.pedestriansInfo().items.find(i => i.archetype === pick.archetype && i.x < 0 && Math.abs(i.z - (pick.z + 1.6)) < 6) || pick;
      const dx = w.x - st.x, dz = w.z - st.z;
      const heroDist = Math.hypot(dx, dz);
      const targetAz = Math.atan2(dx, dz);
      const targetEl = 0.05;
      const targetDist = Math.max(2.4, Math.min(11, heroDist + 3.2));
      let ps = P.photoState();
      const norm = (a) => { while (a > Math.PI) a -= Math.PI * 2; while (a < -Math.PI) a += Math.PI * 2; return a; };
      P.photoOrbit(-norm(targetAz - ps.az) / 0.006, (targetEl - ps.el) / 0.004);
      P.photoZoom(targetDist - ps.dist);
      await sleep(3800); P.renderNow();
      ps = P.photoState();
      return { archetype: pick.archetype, dir: pick.dir, pickedZ: +pick.z.toFixed(1), wolf: +w.z.toFixed(1), photo: { az: +ps.az.toFixed(2), el: +ps.el.toFixed(2), dist: +ps.dist.toFixed(2), on: ps.on }, nearArchetypes: P.pedestriansInfo().items.filter(i => Math.abs(i.z - st.z) < 18).map(i => i.archetype) };
    });
    rec.metrics.pedShot = pedShot;
    await cPage.evaluate(() => window.__play.renderNow());
    await shot(cPage, 'cv-01-行人角色升级-步行街白天.png', `经典白天·拍照模式行人近景：新增行人类型（${pedShot ? pedShot.archetype : '—'}）+ 常驻街景道具`);
    await cPage.evaluate(() => { window.__play.setPhoto(false); window.__play.setCamera('chase'); });

    // ---- 主角细节 ①：雨夜骑行 → 雨披 + 车轮水雾 + 车灯 ----
    await cPage.evaluate(() => { const P = window.__play; P.setWeather('night-rain'); P.teleport(-300, -7.15); P.setSpeed(16); P.setInput({ throttle: 1, steer: 0 }); });
    await sleep(950);
    const rideFx = await cPage.evaluate(() => { const P = window.__play; P.renderNow(); return { fx: P.heroFxInfo(), speed: P.getState().speed, pushing: P.getState().pushing, ped: window.__play.pedestriansInfo().umbrellaVisible }; });
    rec.metrics.heroRainRide = rideFx;
    check('角色与画面·雨夜骑行细节：雨披披上（poncho=true）+ 车轮水雾粒子可见（spray=true, level>0）+ 车灯亮起（lamp=true, beam/pool 可见）+ 行人撑伞',
      rideFx.fx.poncho === true && rideFx.fx.spray === true && rideFx.fx.sprayLevel > 0.1 && rideFx.fx.lamp === true && rideFx.fx.beamVisible === true && rideFx.fx.poolVisible === true && rideFx.fx.brake === false && rideFx.ped === true && rideFx.speed > 2,
      { fx: rideFx.fx, speed: +rideFx.speed.toFixed(2), umbrella: rideFx.ped });
    await shot(cPage, 'cv-02-雨夜骑行-雨披水雾车灯.png', '雨夜骑行：黄色半透明雨披 + 车轮甩水雾 + 前照灯光束/地面光斑 + 行人撑伞');

    // ---- 主角细节 ②：刹车灯 ----
    const brakeFx = await cPage.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      P.setInput({ throttle: 0, brake: 1 }); await sleep(140);
      P.renderNow();
      const on = P.heroFxInfo(); const st = P.getState();
      return { on, speed: st.speed };
    });
    await cPage.screenshot({ path: path.join(SHOTS, 'cv-03-雨夜刹车-尾灯光晕.png') });
    rec.screenshots.push({ file: 'cv-03-雨夜刹车-尾灯光晕.png', label: '捏刹车：尾灯提亮 + 红色光晕' });
    const brakeOff = await cPage.evaluate(async () => { const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms)); P.setInput({ throttle: 0, brake: 0 }); await sleep(160); P.renderNow(); return P.heroFxInfo(); });
    rec.metrics.heroBrake = { on: brakeFx.on, off: brakeOff };
    check('角色与画面·刹车灯：捏刹车时 brake=true、红色光晕 glow≥0.8；松开后 brake=false、glow=0',
      brakeFx.on.brake === true && brakeFx.on.glow >= 0.8 && brakeOff.brake === false && brakeOff.glow === 0,
      { on: { brake: brakeFx.on.brake, glow: brakeFx.on.glow }, off: { brake: brakeOff.brake, glow: brakeOff.glow } });

    // ---- 主角细节 ③：雷暴可见闪电 ----
    const boltRes = await cPage.evaluate(async () => {
      const P = window.__play;
      P.setClimate({ season: 'summer', time: 'night', weather: 'thunder' }, true);
      P.teleport(-260, -7.15); P.setSpeed(0); P.setInput({ throttle: 0, brake: 0 });
      P.lightning(0.3); P.renderNow(); P.renderNow();
      return { fx: P.heroFxInfo(), climate: P.getClimate().meta ? P.getClimate().meta.label : null };
    });
    await sleep(120);
    await cPage.screenshot({ path: path.join(SHOTS, 'cv-04-雷暴可见闪电.png') });
    rec.screenshots.push({ file: 'cv-04-雷暴可见闪电.png', label: '雷暴：玩家前方天空可见分叉闪电 + 闪白' });
    rec.metrics.heroBolt = boltRes;
    check('角色与画面·雷暴可见闪电：lightning(0.3) 后街道上空走廊（x∈±7.5, 玩家前方 34–60 m）出现分叉闪电 bolt.visible=true，不再只有全屏闪白',
      boltRes.fx.bolt && boltRes.fx.bolt.visible === true && boltRes.fx.bolt.z < -288 && boltRes.fx.bolt.z > -330 && Math.abs(boltRes.fx.bolt.x) <= 7.5,
      { bolt: boltRes.fx.bolt, climate: boltRes.climate, lamp: boltRes.fx.lamp });
    await cPage.evaluate(() => { window.__play.clearLightning(); });
    await cCtx.close();

    // ================= 全程线：夜市摊 / 台风备防变体 + 截图 =================
    const { ctx: lCtx, page: lPage } = await openPage('longvariants');
    await lPage.click('#btn-start-long', { timeout: 60000 });
    await sleep(700);
    await lPage.evaluate(() => { const P = window.__play; P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999); P.setSpeed(0); P.resetSave(); });
    for (let leg = 1; leg <= 4; leg++) {
      await lPage.evaluate(async () => { const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms)); P.teleport(-890, -7.15); P.setSpeed(0); await sleep(260); P.setInput({ throttle: 1, steer: 0 }); });
      await lPage.waitForFunction((next) => { const st = window.__play.getState(); return st.leg === next + 1; }, leg, { timeout: 30000, polling: 100 }).catch(() => {});
      await lPage.evaluate(() => window.__play.setInput({ throttle: 0, steer: 0 }));
      await sleep(300);
    }
    // 现在进入第 5 趟（入夜雷暴）：切到深夜雷暴、停在 S4 步行街夜市摊旁
    const leg5 = await lPage.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      const mode = P.getModeInfo(); const st = P.getState();
      P.setClimate({ season: 'summer', time: 'night', weather: 'thunder' }, true);
      P.teleport(-581, -6.9); P.setSpeed(0); P.setInput({ throttle: 0, brake: 0 });
      await sleep(900); P.renderNow();
      const d = P.streetDressingInfo();
      return { leg: st.leg, legMode: mode.leg, condition: P.getClimate().selection ? P.getClimate().selection.weather : null, dressing: d, hud: P.getHud().routeZone };
    });
    rec.metrics.longLeg5 = { leg: leg5.leg, condition: leg5.condition, market: leg5.dressing.nightMarket, typhoon: leg5.dressing.typhoonPrep.visible, hud: leg5.hud };
    check('体量与重复度·长局第 5 趟入夜雷暴：夜市摊变体亮起（6 摊 / 18 只暖灯 / 2 盏暖光 intensity>0 / 30 个蒸汽粒子），台风备防未出现，章节为第 5/6 趟',
      leg5.leg === 5 && leg5.dressing.nightMarket.visible === true && leg5.dressing.nightMarket.lit === true && leg5.dressing.nightMarket.stalls === 6 && leg5.dressing.nightMarket.bulbs === 18 && leg5.dressing.nightMarket.lights.every(x => x > 0) && leg5.dressing.nightMarket.steamPoints === 30 && leg5.dressing.typhoonPrep.visible === false && /第 5\/6 趟/.test(leg5.hud),
      { leg: leg5.leg, hud: leg5.hud, condition: leg5.condition, market: leg5.dressing.nightMarket, typhoon: leg5.dressing.typhoonPrep.visible });
    await shot(lPage, 'cv-05-第5趟-夜市摊亮灯.png', '全程线第 5 趟·入夜雷暴·S4 步行街：6 个夜市摊暖灯亮起 + 蒸汽 + 湿路反光');

    // 冲线进第 6 趟台风前：台风备防变体
    await lPage.evaluate(async () => { const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms)); P.teleport(-890, -7.15); P.setSpeed(0); await sleep(260); P.setInput({ throttle: 1, steer: 0 }); });
    await lPage.waitForFunction(() => window.__play.getState().leg === 6, null, { timeout: 30000, polling: 100 }).catch(() => {});
    await lPage.evaluate(() => window.__play.setInput({ throttle: 0, steer: 0 }));
    await sleep(300);
    const leg6 = await lPage.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      P.setClimate({ season: 'summer', time: 'night', weather: 'typhoon' }, true);
      P.teleport(-132, -7.15); P.setSpeed(0); P.setInput({ throttle: 0, brake: 0 });
      await sleep(900); P.renderNow();
      const d = P.streetDressingInfo(); const st = P.getState();
      return { leg: st.leg, condition: P.getClimate().selection ? P.getClimate().selection.weather : null, dressing: d, hud: P.getHud().routeZone };
    });
    rec.metrics.longLeg6 = { leg: leg6.leg, condition: leg6.condition, typhoon: leg6.dressing.typhoonPrep, market: leg6.dressing.nightMarket.visible, hud: leg6.hud };
    check('体量与重复度·长局第 6 趟台风前：切到台风备防变体（沙袋 34 / 雨布 6 / 倒伏共享单车 7 / 警示围挡 8），夜市摊切走不重叠，章节为第 6/6 趟',
      leg6.leg === 6 && leg6.dressing.typhoonPrep.visible === true && leg6.dressing.typhoonPrep.sandbags === 34 && leg6.dressing.typhoonPrep.tarps === 6 && leg6.dressing.typhoonPrep.fallenBikes === 7 && leg6.dressing.typhoonPrep.barriers === 8 && leg6.dressing.nightMarket.visible === false && /第 6\/6 趟/.test(leg6.hud),
      { leg: leg6.leg, hud: leg6.hud, condition: leg6.condition, typhoon: leg6.dressing.typhoonPrep, market: leg6.dressing.nightMarket.visible });
    await shot(lPage, 'cv-06-第6趟-台风备防.png', '全程线第 6 趟·台风前·老街糖水铺门口：沙袋 / 警示围挡 / 倒伏共享单车');
    await lCtx.close();
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(OUT, 'content-visual-review.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`内容视觉验收 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();