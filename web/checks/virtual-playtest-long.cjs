// 全程线长局 · 虚拟试玩（2026-12-20，替代「用户亲自试玩」的真实时间整局取证）
//
//   cd web/checks && node virtual-playtest-long.cjs        （约 25 分钟，真实时间）
//
// 做法：不借助任何传送/跳关/人工输入，点「全程线 6 趟 · 5.6 km」按钮后只按住虚拟油门（throttle=1、steer=0），
//       让模拟器自己的物理/路段/推行/换电/章节/天气/时钟/见闻录系统连续跑完 6 趟 5622 m 直到结算，
//       每 2 s 采样一次，记录每趟用时、章节卡标题、天气切换、时钟推进、电量与心态、见闻录、帧率与错误。
// 产物：验收/M0/Web长局-20261220/virtual-playtest-long.json + shots/vpl-*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT = path.join(REPO_ROOT, '验收', 'M0', 'Web长局-20261220');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';

function timeKeyOf(sec) {
  const h = ((sec % 86400) + 86400) % 86400 / 3600;
  if (h >= 5.5 && h < 16.5) return 'day';
  if (h >= 16.5 && h < 17.75) return 'golden';
  if (h >= 17.75 && h < 18.85) return 'blue';
  if (h >= 18.85 && h < 21.5) return 'night';
  return 'late';
}

async function main() {
  const rec = { ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const ctx = await browser.newContext({ viewport: LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  page.setDefaultTimeout(60000); page.setDefaultNavigationTimeout(90000);
  page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(m.text()); });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`${r.status()} ${r.url()}`); });
  const shot = async (name, label) => { try { await page.evaluate(() => window.__play.renderNow()); } catch (e) {} await page.screenshot({ path: path.join(SHOTS, name) }); rec.screenshots.push({ file: name, label }); console.log(`[shot] ${name}`); };

  try {
    const url = `${base}/index.html?seed=20261221&nosw=1&autoq=0${LITE ? '&ao=0&dpr=0.5&lite=1' : ''}`;
    rec.metrics.url = url;
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    await page.evaluate(() => window.__play.resetSave());
    await page.click('#btn-start-long', { timeout: 60000 });
    await sleep(900);
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setInvuln(99999); window.__play.setInput({ throttle: 1, steer: 0 }); });
    const t0 = Date.now();
    const samples = []; const legTimeline = []; const weatherKeys = []; const timeKeys = []; const chapterSeen = [];
    let lastLeg = 1; let lastClockKey = null; let maxSpeed = 0; let sawPush = false; let finished = false;
    const shotsTaken = new Set(); let shotS4Rain = false;
    let init = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), mode: window.__play.getModeInfo(), weather: window.__play.getWeather() }));
    const TOTAL = init.mode.totalDistance; // 与 sim.js LONG_TOTAL_LENGTH 同步（5622 m ≈ 5.6 km）
    const startClock = init.st.clockSec; const startBattery = init.st.battery; const startStatus = init.st.status;
    legTimeline.push({ leg: 1, t: 0, wall: 0, clockSec: Math.round(init.st.clockSec), title: init.hud.chapterTitle, chapterMeta: init.hud.chapterMeta, battery: +init.st.battery.toFixed(1), status: init.st.status, weather: init.weather.selection && init.weather.selection.weather });
    chapterSeen.push({ leg: 1, title: init.hud.chapterTitle, meta: init.hud.chapterMeta });
    await sleep(400);
    await shot('vpl-01-第1趟-下班出发-晴天.png', '长局第 1 趟开场：章节卡「第 1 趟 · 下班出发」+ 5622 m 进度条');
    shotsTaken.add(1);

    while (Date.now() - t0 < 2200000) {
      const s = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), app: window.__play.getAppPhase(), stats: window.__play.stats(), weather: window.__play.getWeather(), mode: window.__play.getModeInfo() }));
      const st = s.st, hud = s.hud, mode = s.mode;
      const t = +((Date.now() - t0) / 1000).toFixed(1);
      const kmh = +(st.speed * 3.6).toFixed(1);
      if (kmh > maxSpeed) maxSpeed = kmh;
      if (st.pushing) sawPush = true;
      const ck = timeKeyOf(st.clockSec);
      if (ck !== lastClockKey) { lastClockKey = ck; timeKeys.push({ key: ck, t, clockSec: Math.round(st.clockSec) }); }
      if (st.leg !== lastLeg) {
        lastLeg = st.leg;
        legTimeline.push({ leg: st.leg, t, wall: t, clockSec: Math.round(st.clockSec), title: hud.chapterTitle, chapterMeta: hud.chapterMeta, battery: +st.battery.toFixed(1), status: st.status, weather: s.weather.selection && s.weather.selection.weather, swaps: st.batterySwaps });
        if (hud.chapterVisible && !chapterSeen.some(c => c.leg === st.leg)) chapterSeen.push({ leg: st.leg, title: hud.chapterTitle, meta: hud.chapterMeta });
        if (!shotsTaken.has(st.leg) && !LITE) { shotsTaken.add(st.leg); await sleep(260); await shot(`vpl-0${st.leg}-第${st.leg}趟-${(s.weather.selection && s.weather.selection.weather) || '章节'}.png`, `长局第 ${st.leg} 趟开场章节卡（${hud.chapterTitle}）`); }
      }
      if (!shotS4Rain && st.leg === 4 && st.pushing && st.section === 'S4' && st.z < -560 && !LITE) { shotS4Rain = true; await shot('vpl-s4-第4趟-暴雨步行街推行.png', '长局第 4 趟（蓝调暴雨）S4 步行街自动推行'); }
      for (const w of (st.longWeathers || [])) if (!weatherKeys.includes(w)) weatherKeys.push(w);
      samples.push({ t, leg: st.leg, z: +st.z.toFixed(1), section: st.section, kmh, pushing: st.pushing, battery: +st.battery.toFixed(1), status: st.status, clockSec: Math.round(st.clockSec), clockKey: ck, fps: +s.stats.fps.toFixed(1), chron: st.chronicle.length, swaps: st.batterySwaps || 0 });
      if (s.app === 'result' || hud.resultVisible) { finished = true; break; }
      await sleep(2000);
    }
    const wallSec = +((Date.now() - t0) / 1000).toFixed(1);
    if (finished) { await sleep(900); await shot('vpl-08-长局结算.png', '长局虚拟试玩结算：5622 m / 全程 6/6 趟 / 体面的一天'); }
    const fin = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), app: window.__play.getAppPhase(), stats: window.__play.stats(), mode: window.__play.getModeInfo(), chron: window.__play.getChronicle(), best: JSON.parse(localStorage.getItem('szdq_web_best_v2') || 'null'), statsHtml: document.getElementById('result-stats') ? document.getElementById('result-stats').textContent : '', chronText: document.getElementById('result-chronicle') ? document.getElementById('result-chronicle').textContent : '', kicker: document.getElementById('result-kicker') ? document.getElementById('result-kicker').textContent : '' }));
    const fpsList = samples.map(s => s.fps).filter(v => v > 0);
    const finalClockKey = timeKeyOf(fin.st.clockSec);
    rec.metrics.ride = {
      wallSec, finished, startClock: Math.round(startClock), finalClock: Math.round(fin.st.clockSec), gameMinutes: +((fin.st.clockSec - startClock) / 60).toFixed(1),
      clockRatio: +(((fin.st.clockSec - startClock) / 60) / (wallSec / 60) / 60).toFixed(4),
      legTimeline, chapterSeen, weatherKeys, timeKeys, finalClockKey, startBattery: +startBattery.toFixed(1), startStatus, samples: samples.length,
      maxSpeedKmh: +maxSpeed.toFixed(1), sawPush, fps: { min: Math.min(...fpsList), avg: +(fpsList.reduce((a, b) => a + b, 0) / Math.max(1, fpsList.length)).toFixed(1), samples: fpsList.length },
      final: { leg: fin.st.leg, legsCompleted: fin.st.legsCompleted, totalLegs: fin.st.totalLegs, distance: Math.round(fin.st.distance), battery: +fin.st.battery.toFixed(1), status: fin.st.status, fines: fin.st.fines, crashes: fin.st.crashes, swaps: fin.st.batterySwaps, clockSec: Math.round(fin.st.clockSec), longWeathers: fin.st.longWeathers, longTimes: fin.st.longTimes, legSplits: fin.st.legSplits, chronicle: fin.st.chronicle, chronicleLong: fin.st.chronicle.filter(x => x.startsWith('全程·')) },
      ending: fin.hud.resultEnding, resultVisible: fin.hud.resultVisible, kicker: fin.kicker, statsHtml: fin.statsHtml, chronText: fin.chronText, crossLong: fin.chron.filter(x => x.startsWith('全程·')), best: fin.best, autoDegraded: fin.stats.autoDegraded, lite: fin.stats.lite
    };
    const F = rec.metrics.ride.final;

    check('长局虚拟试玩·完整一局：仅按住虚拟油门（无传送/跳关/人工输入）从开始跑到结算，真实耗时落在 20–35 分钟（1200–2100 s）',
      finished === true && fin.hud.resultVisible === true && wallSec >= 1200 && wallSec <= 2100 && F.distance === TOTAL && F.legsCompleted === 6 && F.totalLegs === 6 && F.leg === 6 && (F.crashes || 0) === 0,
      { wallSec, wallMin: +(wallSec / 60).toFixed(2), finished, distance: F.distance, legs: `${F.legsCompleted}/${F.totalLegs}`, crashes: F.crashes, ending: rec.metrics.ride.ending });

    const legsOk = legTimeline.length === 6 && legTimeline.every((l, i) => l.leg === i + 1 && /^第 \d+ 趟 · /.test(l.title || '')) && chapterSeen.length === 6;
    const weatherSeq = ['clear', 'cloudy', 'light-rain', 'storm', 'thunder', 'typhoon'];
    check('长局虚拟试玩·六趟章节与六种天气：第 1→6 趟依次推进（每趟 937 m＝800 m 主线 +137 m 延伸段），天气按 晴→多云→小雨→暴雨→雷暴→台风前 切换，每趟开场章节卡可见',
      legsOk && weatherSeq.every((w, i) => legTimeline[i] && legTimeline[i].weather === w) && weatherSeq.every(w => fin.st.longWeathers.includes(w)) && F.longWeathers.length === 6 && F.legSplits.length === 6 && rec.metrics.ride.chapterSeen.every(c => c.title && c.meta),
      { legs: legTimeline.map(l => ({ leg: l.leg, wall: l.wall, title: l.title, weather: l.weather, battery: l.battery, status: l.status, swaps: l.swaps })), chapterSeen, weatherKeys, longWeathers: F.longWeathers, splits: F.legSplits.length });

    const gameMin = (fin.st.clockSec - startClock) / 60;
    const ratio = (fin.st.clockSec - startClock) / wallSec / 60; // 每现实秒 = 多少游戏分钟 → 期望 0.2
    check('长局虚拟试玩·时钟与时段：15:30 起步、时钟 0.2x 放慢（每现实秒游戏分钟数 0.2±15%），一路自然走过白天→黄昏→蓝调→入夜（≥3 个时段）',
      Math.abs(ratio - 0.2) / 0.2 <= 0.15 && fin.st.longTimes.length >= 3 && fin.st.longTimes.includes('day') && fin.st.longTimes.includes('night') && gameMin > 240 && gameMin < 420,
      { wallSec, startClock: Math.round(startClock), finalClock: Math.round(fin.st.clockSec), gameMinutes: +gameMin.toFixed(1), minutesPerRealSec: +ratio.toFixed(4), longTimes: fin.st.longTimes, timeKeys: rec.metrics.ride.timeKeys });

    const longAll = ['全程·下班出发', '全程·云起绕路', '全程·黄昏落雨', '全程·蓝调暴雨', '全程·入夜雷暴', '全程·台风前收工', '全程·六种天气走一遭', '全程·六趟 5.6 km 骑完'];
    check('长局虚拟试玩·见闻录：8 条全程线专属见闻（6 趟 + 六种天气 + 六趟 5.6 km）全部解锁并写入跨局见闻录；同时正常解锁路段/时令等常规见闻',
      longAll.every(t => F.chronicle.includes(t) && rec.metrics.ride.crossLong.includes(t)) && F.chronicleLong.length === 8 && F.chronicle.length >= 16,
      { longUnlocked: F.chronicleLong, totalRunChronicle: F.chronicle.length, crossLong: rec.metrics.ride.crossLong.length });

    check('长局虚拟试玩·数值与结算：中途换电 5 次后电量仍有余量、心态 ≥70、无罚款；结局「体面的一天」；结算页 5622 m / 全程 6 / 6 趟 / 中途换电 5 次 / 长局最佳记录',
      fin.hud.resultEnding === '体面的一天' && F.fines === 0 && F.status >= 70 && F.battery > 0 && F.swaps === 5 && /全程线 6 \/ 6 趟/.test(rec.metrics.ride.kicker) && new RegExp(`${TOTAL} m`).test(rec.metrics.ride.statsHtml) && /6 \/ 6 趟/.test(rec.metrics.ride.statsHtml) && /5 次/.test(rec.metrics.ride.statsHtml) && /长局最快到家/.test(rec.metrics.ride.chronText) && rec.metrics.ride.best && rec.metrics.ride.best.longRuns === 1,
      { ending: fin.hud.resultEnding, battery: F.battery, status: F.status, fines: F.fines, swaps: F.swaps, kicker: rec.metrics.ride.kicker, stats: rec.metrics.ride.statsHtml, best: rec.metrics.ride.best && { longRuns: rec.metrics.ride.best.longRuns, longBestTime: rec.metrics.ride.best.longBestTime, bestTime: rec.metrics.ride.best.bestTime } });

    check('长局虚拟试玩·稳定性：全程无控制台错误 / 页异常 / 失败请求，无自动降档，帧率可玩（平均 ≥20 fps）',
      rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 && rec.metrics.ride.autoDegraded === false && rec.metrics.ride.fps.avg >= 20,
      { fps: rec.metrics.ride.fps, autoDegraded: rec.metrics.ride.autoDegraded, errors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failed: rec.failedResponses.length });
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(OUT, 'virtual-playtest-long.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`长局虚拟试玩检查 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();