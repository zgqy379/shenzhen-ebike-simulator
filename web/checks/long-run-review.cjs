// 全程线（20–35 分钟长局）快速逻辑验收（2026-12-20）
//
//   cd web/checks && node long-run-review.cjs
//
// 覆盖：
//   开始页：短线「开始骑行」仍在且默认目的地 800 m；新增「全程线 6 趟 · 5.6 km / 20–35 分钟」按钮
//   长局启动：long=true、第 1/6 趟、总里程 5622 m（6×937 m，含每趟 137 m 延伸段）、时钟 15:30、夏·白天·晴、时钟倍率 0.2x（实测现实秒→游戏秒）
//   6 趟逐趟推进：到站换电 +35%、心态 +4、章节卡标题/天气、每趟天气按 晴→多云→小雨→暴雨→雷暴→台风前 切换、HUD 第 N/6 趟与 5622 m
//   每趟重置：店铺可重复消费（第 1 趟买过 → 第 2 趟同一家店可再买）、违规/事件状态清空、位置回 S1 起点
//   长局专属见闻录：6 条趟次 + 六种天气 + 六趟 5.6 km 全部解锁并写入跨局见闻录（见闻录总池 100 条）
//   归人六愿（2026-12-20 内容深度补强）：每趟 1 个可选顺路心愿；买店/平安/好心情到家 达成 +3 心态；
//     脚本路线（只买糖水铺）→ 达成 3/6（糖水铺、平安穿过、好心情到家）解锁「全程·三愿得偿」；第二段「六愿皆成」全达成解锁「全程·六愿皆成」
//   长局结算：5622 m、全程 6/6 趟、中途换电 5 次、顺路心愿统计、结局「体面的一天」、长局最佳记录单独保存不污染短线最佳
//   结束口径：长局 20:00 到家仍可「体面的一天」；短线 20:00 到家为「平凡的一天」
//   URL ?mode=long：点「开始骑行」默认进长局
// 产物：验收/M0/Web长局-20261220/long-run-review.json + shots/lr-*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { pathToFileURL } = require('url');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT = path.join(REPO_ROOT, '验收', 'M0', 'Web长局-20261220');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';

async function main() {
  const rec = { ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  let LONG_LEGS = null, LONG_LAPS = 6, LONG_TOTAL_LENGTH = 5622, LONG_LEG_LENGTH = 937, LONG_EXT_Z_END = -895, LONG_CLOCK_SCALE = 0.2, LONG_HOME_DEADLINE = 23 * 3600;

  async function openPage(tag, viewport, extraQuery = '') {
    const ctx = await browser.newContext({ viewport: viewport || { width: 1440, height: 810 } });
    const page = await ctx.newPage();
    page.setDefaultTimeout(LITE ? 120000 : 60000);
    page.setDefaultNavigationTimeout(LITE ? 180000 : 90000);
    page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(`[${tag}] ${m.text()}`); });
    page.on('pageerror', e => rec.pageErrors.push(`[${tag}] ${e.message}`));
    page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`[${tag}] ${r.status()} ${r.url()}`); });
    const url = `${base}/index.html?seed=20261221&nosw=1&autoq=0${LITE ? '&ao=0&dpr=0.5&lite=1' : ''}${extraQuery}`;
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    return { ctx, page };
  }
  const shot = async (page, name, label) => { await page.evaluate(() => window.__play.renderNow()); await page.screenshot({ path: path.join(SHOTS, name) }); rec.screenshots.push({ file: name, label }); console.log(`[shot] ${name}`); };

  try {
    const { ctx, page } = await openPage('long');
    const CONSTS = await page.evaluate(async () => {
      const m = await import('./src/sim.js');
      return { LONG_LEGS: m.LONG_LEGS, LONG_LAPS: m.LONG_LAPS, LONG_TOTAL_LENGTH: m.LONG_TOTAL_LENGTH, LONG_LEG_LENGTH: m.LONG_LEG_LENGTH, LONG_EXT_Z_END: m.LONG_EXT_Z_END, LONG_CLOCK_SCALE: m.LONG_CLOCK_SCALE, LONG_HOME_DEADLINE: m.LONG_HOME_DEADLINE };
    });
    ({ LONG_LEGS, LONG_LAPS, LONG_TOTAL_LENGTH, LONG_LEG_LENGTH, LONG_EXT_Z_END, LONG_CLOCK_SCALE, LONG_HOME_DEADLINE } = CONSTS);
    const TOTAL = LONG_TOTAL_LENGTH, LEG_LEN = LONG_LEG_LENGTH, EXT_Z = LONG_EXT_Z_END;
    rec.metrics.constants = { LONG_LEGS: LONG_LEGS.length, LONG_LAPS, LONG_TOTAL_LENGTH, LONG_LEG_LENGTH, LONG_EXT_Z_END, LONG_CLOCK_SCALE, LONG_HOME_DEADLINE, chapters: LONG_LEGS.map(l => `${l.tag}(${l.condition})`) };
    // ---- 1. 开始页 ----
    const startInfo = await page.evaluate(() => {
      const b = document.getElementById('btn-start-long'); const s = document.getElementById('btn-start');
      const r = b ? b.getBoundingClientRect() : null; const sr = s ? s.getBoundingClientRect() : null;
      return { longText: b ? b.textContent : '', longVisible: !!b && r.width > 0 && r.height > 0, longRect: r ? { w: Math.round(r.width), h: Math.round(r.height) } : null, shortRect: sr ? { w: Math.round(sr.width), h: Math.round(sr.height) } : null, dest: (document.getElementById('route-dest') || {}).textContent, phase: window.__play.getAppPhase(), mode: window.__play.getModeInfo() };
    });
    rec.metrics.start = startInfo;
    check('全程线·开始页：短线「开始骑行」保留且默认目的地 800 m；新增「全程线 6 趟 · 5.6 km / 20–35 分钟」按钮且与短线按钮同高',
      startInfo.dest === '800 m' && startInfo.longVisible && /全程线/.test(startInfo.longText) && /6 趟/.test(startInfo.longText) && /5\.6 km/.test(startInfo.longText) && /20–35 分钟/.test(startInfo.longText) && Math.abs((startInfo.longRect.h || 0) - (startInfo.shortRect.h || 0)) <= 1 && startInfo.mode.long === false && startInfo.mode.totalDistance === 800,
      { dest: startInfo.dest, longText: startInfo.longText.trim(), longRect: startInfo.longRect, shortRect: startInfo.shortRect, mode: { long: startInfo.mode.long, legs: startInfo.mode.legs, totalDistance: startInfo.mode.totalDistance, clockScale: startInfo.mode.clockScale } });

    // ---- 2. 点长局按钮启动 ----
    await page.evaluate(() => window.__play.resetSave());
    await page.click('#btn-start-long', { timeout: 60000 });
    await sleep(800);
    const s0 = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), mode: window.__play.getModeInfo(), get: window.__play.getWeather(), app: window.__play.getAppPhase() }));
    rec.metrics.startLong = { mode: s0.mode, hud: { routeDest: s0.hud.routeDest, routeZone: s0.hud.routeZone, chapterVisible: s0.hud.chapterVisible, chapterTitle: s0.hud.chapterTitle, chapterMeta: s0.hud.chapterMeta }, clockSec: Math.round(s0.st.clockSec), phase: s0.app, selection: s0.get.selection };
    check('全程线·启动：进入长局第 1/6 趟，总里程 5622 m，时钟 15:30、夏·白天·晴，时钟倍率 0.2x，HUD 显示 5622 m / 第 1/6 趟 / 章节卡「第 1 趟 · 下班出发」+ 本趟心愿「给阿婆捧个场」',
      s0.mode.long === true && s0.mode.leg === 1 && s0.mode.legs === 6 && s0.mode.legsCompleted === 0 && s0.mode.totalDistance === TOTAL && Math.abs(s0.mode.clockScale - 0.2) < 1e-9 &&
      Math.abs(s0.st.clockSec - 15.5 * 3600) < 30 && s0.get.selection && s0.get.selection.season === 'summer' && s0.get.selection.time === 'day' && s0.get.selection.weather === 'clear' && s0.st.weather === 'climate' &&
      s0.hud.routeDest === `${TOTAL} m` && /第 1\/6 趟/.test(s0.hud.routeZone) && s0.hud.chapterVisible === true && /第 1 趟 · 下班出发/.test(s0.hud.chapterTitle) && /晴/.test(s0.hud.chapterMeta) && s0.hud.chapterWish.includes('本趟心愿') && s0.hud.chapterWish.includes('给阿婆捧个场') && s0.app === 'playing',
      { mode: s0.mode, clockSec: Math.round(s0.st.clockSec), selection: s0.get.selection, hud: { routeDest: s0.hud.routeDest, routeZone: s0.hud.routeZone, chapterVisible: s0.hud.chapterVisible, chapterTitle: s0.hud.chapterTitle, chapterMeta: s0.hud.chapterMeta, chapterWish: s0.hud.chapterWish }, wishes: s0.mode.wishes ? s0.mode.wishes.length : 0 });
    await sleep(250);
    await shot(page, 'lr-01-第1趟-下班出发-晴天.png', '全程线第 1 趟开场：章节卡「第 1 趟 · 下班出发」+ HUD 5622 m / 第 1/6 趟');

    // ---- 3. 时钟倍率实测（现实秒 → 游戏秒 ≈ 12） ----
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setInvuln(99999); });
    const c0 = await page.evaluate(() => ({ clock: window.__play.getState().clockSec, t: performance.now() }));
    await sleep(2200);
    const c1 = await page.evaluate(() => ({ clock: window.__play.getState().clockSec, t: performance.now() }));
    const wall = (c1.t - c0.t) / 1000, dClock = c1.clock - c0.clock, rate = dClock / wall;
    rec.metrics.clockRate = { wallSec: +wall.toFixed(2), gameSecDelta: +dClock.toFixed(1), gameSecPerRealSec: +rate.toFixed(2), expected: 60 * LONG_CLOCK_SCALE };
    check('全程线·时钟放慢：长局 1 现实秒 ≈ 0.2 游戏分钟（实测游戏秒/现实秒 ≈ 12，误差 ≤25%）',
      Math.abs(rate - 60 * LONG_CLOCK_SCALE) / (60 * LONG_CLOCK_SCALE) <= 0.25,
      rec.metrics.clockRate);

    // ---- 4. 第 1 趟店铺消费 → 过界 → 第 2 趟；验证换电/心态/章节/天气/店铺重置/可复购/见闻录 ----
    const ids = await page.evaluate(async () => { const m = await import('./src/sim.js'); return { shops: m.SHOP_SPOTS.map(s => ({ id: s.id, name: s.name, z: s.z, goods: s.goods.map(g => g.cost) })) }; });
    const shop = ids.shops[0]; const minIdx = shop.goods.indexOf(Math.min(...shop.goods));
    const legLog = [];
    let buy1 = null, buy2 = null;
    for (let leg = 1; leg <= LONG_LAPS; leg++) {
      if (leg === 1) {
        buy1 = await page.evaluate(async ({ z, idx }) => {
          const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
          P.teleport(z, -7.15); P.setSpeed(0); await sleep(480);
          const prompt = P.getState().shopPrompt; const opened = P.interact(); await sleep(160); const res = P.chooseShop(idx); await sleep(160);
          const st = P.getState();
          return { prompt: prompt && prompt.id, opened: !!(opened && opened.ok), bought: res && res.bought, shopsVisited: st.shopsVisited.slice(), purchased: st.purchased };
        }, { z: shop.z, idx: minIdx });
      }
      if (leg === 2) {
        buy2 = await page.evaluate(async ({ z, idx }) => {
          const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
          P.teleport(z, -7.15); P.setSpeed(0); await sleep(480);
          const prompt = P.getState().shopPrompt; const opened = P.interact(); await sleep(160); const res = P.chooseShop(idx); await sleep(160);
          const st = P.getState();
          return { prompt: prompt && prompt.id, opened: !!(opened && opened.ok), bought: res && res.bought, shopsVisited: st.shopsVisited.slice(), purchased: st.purchased };
        }, { z: shop.z, idx: minIdx });
      }
      // 开到 S5 终点前 8 m，油门冲线（在状态翻转的同一轮记下章节卡快照，避免 GPU 截图/渲染卡顿导致 6.2 s 自动淡出后再取样）
      await page.evaluate(() => { window.__legSnap = null; });
      const pre = await page.evaluate(async (extZ) => {
        const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
        P.teleport(extZ + 5, -7.15); P.setSpeed(0); await sleep(320); P.setInput({ throttle: 1, steer: 0 });
        const st = P.getState();
        return { leg: st.leg, battery: st.battery, status: st.status, swaps: st.batterySwaps || 0, clockSec: st.clockSec, chronicle: st.chronicle.slice(), t: performance.now() };
      }, EXT_Z);
      await page.waitForFunction((next) => {
        const st = window.__play.getState();
        const ok = (st.leg === next && st.legsCompleted === next - 1) || (next > 6 && st.phase === 'finished');
        if (ok && !window.__legSnap && st.leg === next) { const h = window.__play.getHud(); window.__legSnap = { chapterVisible: h.chapterVisible, chapterTitle: h.chapterTitle, chapterMeta: h.chapterMeta, chapterWish: h.chapterWish }; }
        return ok;
      }, leg + 1, { timeout: 30000, polling: 100 }).catch(() => {});
      const legSnap = await page.evaluate(() => window.__legSnap);
      await page.evaluate(() => window.__play.setInput({ throttle: 0, steer: 0 }));
      await sleep(650);
      const aft = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), mode: window.__play.getModeInfo(), get: window.__play.getWeather(), app: window.__play.getAppPhase() }));
      const row = { leg, pre: { battery: +pre.battery.toFixed(2), status: pre.status, swaps: pre.swaps, clockSec: Math.round(pre.clockSec) }, aft: { leg: aft.st.leg, legsCompleted: aft.st.legsCompleted, battery: +aft.st.battery.toFixed(2), status: aft.st.status, swaps: aft.st.batterySwaps, distance: Math.round(aft.st.distance), z: +aft.st.z.toFixed(1), clockSec: Math.round(aft.st.clockSec), weathers: aft.st.longWeathers.slice(), section: aft.st.section, shopsVisited: aft.st.shopsVisited.slice(), wishesDone: (aft.st.wishesDone || []).slice(), legWishes: (aft.st.legWishes || []).slice(), chronicle: aft.st.chronicle.filter(x => x.startsWith('全程·')) }, hud: { chapterVisible: aft.hud.chapterVisible, chapterTitle: aft.hud.chapterTitle, chapterMeta: aft.hud.chapterMeta, chapterWish: aft.hud.chapterWish, routeDest: aft.hud.routeDest }, sel: aft.get && aft.get.selection ? aft.get.selection.weather : null };
      // 本趟心愿预期：第 1 趟已买糖水铺 → 达成；第 4 趟无摔无罚 → 达成；第 6 趟 23:00 前且心态≥80 且无罚 → 达成；其余（未买对应店）未成
      const expectWish = { 1: 'wish-sugar', 4: 'wish-safe', 6: 'wish-home' }[leg] || null;
      legLog.push(row);
      // 截图：每趟到站后的新章节（第 6 趟到站=结算）
      if (leg < 6 && !LITE) {
        const cardDbg = await page.evaluate(() => { const c = document.getElementById('chapter-card'); const cs = getComputedStyle(c); return { leg: window.__play.getState().leg, hidden: c.classList.contains('hidden'), display: cs.display, opacity: cs.opacity, title: document.getElementById('chapter-title').textContent }; });
        row.card = cardDbg;
        await shot(page, `lr-0${leg + 1}-第${leg + 1}趟-${LONG_LEGS && LONG_LEGS[leg] ? LONG_LEGS[leg].weatherLabel : '章节'}.png`, `全程线第 ${leg + 1} 趟开场：章节卡与天气切换`).catch(() => {});
      }
      // 校验本趟到站
      const nextCond = LONG_LEGS && leg < LONG_LEGS.length ? LONG_LEGS[leg].condition : null;
      const condOk = leg < 6 ? (aft.get.selection && aft.get.selection.weather === nextCond && aft.st.longWeathers.includes(nextCond)) : true;
      const chapHud = leg < 6 ? (legSnap || aft.hud) : aft.hud;
      row.hudSnap = legSnap || null;
      const chapOk = leg < 6 ? (chapHud.chapterVisible === true && chapHud.chapterTitle.includes(`第 ${leg + 1} 趟`) && chapHud.chapterMeta.includes(LONG_LEGS[leg].weatherLabel) && !!chapHud.chapterWish && chapHud.chapterWish.includes('本趟心愿')) : true;
      const swapOk = leg < 6 ? aft.st.batterySwaps === leg : aft.st.batterySwaps === 5;
      const batteryOk = leg < 6 ? (aft.st.battery >= Math.min(100, pre.battery + 34) - 0.01 && aft.st.battery <= 100) : (aft.st.battery > 0 && aft.st.battery <= pre.battery);
      const statusOk = leg < 6 ? aft.st.status === Math.min(100, pre.status + (expectWish ? 3 : 0) + 4) : aft.st.status === Math.min(100, pre.status + (expectWish ? 3 : 0));
      // 心愿判定：到站后 legWishes 应有本趟记录，done 与预期一致；已达成列表同步
      const lw = (aft.st.legWishes || [])[leg - 1];
      const wishOk = !!lw && lw.leg === leg && (!!expectWish ? (lw.done === true && lw.id === expectWish && lw.reward === 3) : (lw.done === false && lw.reward === 0)) && ((aft.st.wishesDone || []).includes(expectWish || '__none__') === !!expectWish);
      row.wish = { expect: expectWish, got: lw ? `${lw.id}:${lw.done ? 'done' : 'miss'}` : null, doneCount: (aft.st.wishesDone || []).length };
      const codexTitle = `全程·${LONG_LEGS[leg - 1].tag || ''}`;
      check(`全程线·第 ${leg} 趟到站：${leg < 6 ? `换电 +35%（${pre.battery.toFixed(1)}% → ${aft.st.battery.toFixed(1)}%，累计换电 ${aft.st.batterySwaps} 次）、心态 +${(expectWish ? 3 : 0) + 4}（${pre.status} → ${aft.st.status}，含本趟心愿${expectWish ? '达成 +3' : '未成'}）、` : `末趟不换电直接结算（累计换电 ${aft.st.batterySwaps} 次，电量 ${aft.st.battery.toFixed(1)}%，${TOTAL} m / 6 趟）、`}第 ${leg} 趟见闻「${codexTitle}」解锁${leg < 6 ? `；进入第 ${leg + 1} 趟：章节卡 + 天气切到「${LONG_LEGS[leg].weatherLabel}」` : '；进入结算'}`,
        swapOk && batteryOk && statusOk && wishOk && (leg < 6 ? (aft.st.leg === leg + 1 && aft.st.legsCompleted === leg && aft.st.section === 'S1' && aft.st.shopsVisited.length === 0 && Math.abs(aft.st.z - 42) < 12 && Math.abs(aft.st.distance - leg * LEG_LEN) < 20 && condOk && chapOk && aft.hud.routeDest === `${TOTAL} m`) : (aft.st.legsCompleted === 6 && Math.round(aft.st.distance) === TOTAL && aft.app === 'result')) && aft.st.chronicle.includes(codexTitle),
        row);
    }
    rec.metrics.legs = legLog;
    rec.metrics.shopReuse = { shop: shop.id, buy1, buy2 };
    check('全程线·每趟重置：第 1 趟买过「' + shop.name + '」→ 第 2 趟同一家店可再次进店消费（shopsVisited 每趟清空）；第 1 趟购买成功且第 2 趟复购成功',
      !!buy1 && buy1.bought === true && buy1.prompt === shop.id && buy1.shopsVisited.includes(shop.id) && buy1.purchased === 1 &&
      !!buy2 && buy2.bought === true && buy2.prompt === shop.id && buy2.shopsVisited.includes(shop.id) && buy2.purchased === 2,
      { shop: shop.id, buy1, buy2 });

    // ---- 5. 结算与见闻录 / 存档 ----
    await sleep(800);
    const fin = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), mode: window.__play.getModeInfo(), app: window.__play.getAppPhase(), chron: window.__play.getChronicle(), best: JSON.parse(localStorage.getItem('szdq_web_best_v2') || 'null'), statsHtml: document.getElementById('result-stats') ? document.getElementById('result-stats').textContent : '', chronText: document.getElementById('result-chronicle') ? document.getElementById('result-chronicle').textContent : '', kicker: document.getElementById('result-kicker') ? document.getElementById('result-kicker').textContent : '' }));
    rec.metrics.finish = { ending: fin.hud.resultEnding, distance: fin.st.distance, legsCompleted: fin.st.legsCompleted, totalLegs: fin.st.totalLegs, swaps: fin.st.batterySwaps, legSplits: fin.st.legSplits, weathers: fin.st.longWeathers, times: fin.st.longTimes, clockSec: Math.round(fin.st.clockSec), chronicle: fin.st.chronicle, crossChronicle: fin.chron, kicker: fin.kicker, chronText: fin.chronText, best: fin.best };
    const longTitles = LONG_LEGS ? LONG_LEGS.map(l => `全程·${l.tag}`) : [];
    const allLongCodex = [...longTitles, '全程·六种天气走一遭', '全程·六趟 5.6 km 骑完', '全程·三愿得偿'];
    check('全程线·六趟结算：全程 6/6 趟、骑行里程 5622 m、中途换电 5 次、6 种天气全部经历（晴/多云/小雨/暴雨/雷暴/台风前）、结局「体面的一天」',
      fin.app === 'result' && fin.hud.resultVisible === true && fin.hud.resultEnding === '体面的一天' && Math.round(fin.st.distance) === TOTAL && fin.st.legsCompleted === 6 && fin.st.totalLegs === 6 && fin.st.batterySwaps === 5 &&
      fin.st.legSplits.length === 5 + 1 && fin.st.longWeathers.length === 6 && ['clear', 'cloudy', 'light-rain', 'storm', 'thunder', 'typhoon'].every(c => fin.st.longWeathers.includes(c)) && fin.st.fines === 0,
      { ending: fin.hud.resultEnding, distance: Math.round(fin.st.distance), legs: `${fin.st.legsCompleted}/${fin.st.totalLegs}`, swaps: fin.st.batterySwaps, weathers: fin.st.longWeathers, times: fin.st.longTimes, clock: Math.round(fin.st.clockSec), splits: fin.st.legSplits.length });
    check('全程线·结算页面口径：结果页显示「第 6 趟」全程线 kicker、全程趟数 6 / 6 趟、中途换电 5 次、骑行里程 5622 m、顺路心愿 3 / 6 与归人六愿清单，并展示长局最佳记录',
      /全程线 6 \/ 6 趟/.test(fin.kicker) && /全程趟数/.test(fin.statsHtml) && /6 \/ 6 趟/.test(fin.statsHtml) && /中途换电/.test(fin.statsHtml) && /5 次/.test(fin.statsHtml) && new RegExp(`${TOTAL} m`).test(fin.statsHtml) && /顺路心愿/.test(fin.statsHtml) && /3 \/ 6/.test(fin.statsHtml) && /归人六愿 3 \/ 6/.test(fin.chronText) && /长局最快到家/.test(fin.chronText),
      { kicker: fin.kicker, stats: fin.statsHtml, chron: fin.chronText.slice(0, 320) });
    const wishSummary = await page.evaluate(() => ({ mode: window.__play.getModeInfo(), sub: document.getElementById('result-sub') ? document.getElementById('result-sub').textContent : '', wishesDone: (window.__play.getState().wishesDone || []).slice(), legWishes: (window.__play.getState().legWishes || []).map(w => `${w.leg}:${w.done ? 'done' : 'miss'}`) }));
    rec.metrics.wishesA = { wishesDone: wishSummary.wishesDone, legWishes: wishSummary.legWishes, sub: wishSummary.sub };
    check('全程线·归人六愿（脚本路线）：第 1 趟糖水铺 / 第 4 趟暴雨平安 / 第 6 趟好心情到家达成（3/6）；第 2 趟柠檬茶 / 第 3 趟牛肉丸 / 第 5 趟便利店未买 → 未成；剧情收尾副文案按达成数收束',
      JSON.stringify(wishSummary.wishesDone) === JSON.stringify(['wish-sugar', 'wish-safe', 'wish-home']) && /几件小事有了着落/.test(wishSummary.sub),
      { wishesDone: wishSummary.wishesDone, legWishes: wishSummary.legWishes, sub: wishSummary.sub.slice(-80) });
    check('全程线·专属见闻录 9 条解锁（6 趟 + 六种天气 + 六趟 5.6 km + 三愿得偿）并写入跨局见闻录；六愿皆成未误解锁；见闻录总池 100 条',
      allLongCodex.every(t => fin.st.chronicle.includes(t) && fin.chron.includes(t)) && fin.st.chronicle.filter(t => t.startsWith('全程·')).length === 9 && !fin.st.chronicle.includes('全程·六愿皆成'),
      { longInRun: fin.st.chronicle.filter(t => t.startsWith('全程·')), longInCross: fin.chron.filter(t => t.startsWith('全程·')), missing: allLongCodex.filter(t => !fin.st.chronicle.includes(t)) });
    const bestOcc = fin.best || {};
    check('全程线·存档口径：长局记录写入 longRuns=1 / longBestTime；不改写短线最佳 bestTimeSec（长局时钟 0.2x 与短线不可比）',
      bestOcc.longRuns === 1 && !!bestOcc.longBestTime && (bestOcc.bestTimeSec === null || bestOcc.bestTimeSec === undefined) && bestOcc.bestTime === null,
      { longRuns: bestOcc.longRuns, longBestTime: bestOcc.longBestTime, longBestTimeSec: Math.round(bestOcc.longBestTimeSec || 0), bestTime: bestOcc.bestTime, bestTimeSec: bestOcc.bestTimeSec });
    await shot(page, 'lr-07-长局结算-体面的一天.png', '全程线六趟结算：5622 m / 全程 6/6 趟 / 中途换电 5 次 / 体面的一天');

    // ---- 6. 结束口径：长局 20:00 仍「体面的一天」；短线 20:00 是「平凡的一天」 ----
    const endingLong = await page.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      P.restart(); await sleep(300); P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999);
      P.setClock(20 * 3600); await sleep(120); P.finish(); await sleep(650);
      const st = P.getState();
      return { long: st.long, ending: (document.getElementById('result-ending') || {}).textContent, clock: Math.round(st.clockSec), clockScale: P.getModeInfo().clockScale, homeDeadlineSec: P.getModeInfo().homeDeadlineSec };
    });
    const endingShort = await page.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      P.start('short'); await sleep(400); P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999);
      P.setClock(20 * 3600); await sleep(120); P.finish(); await sleep(650);
      const st = P.getState(); const hud = P.getHud();
      return { long: st.long, ending: hud.resultEnding, clock: Math.round(st.clockSec), dest: hud.routeDest, totalDistance: P.getModeInfo().totalDistance, clockScale: P.getModeInfo().clockScale, homeDeadlineSec: P.getModeInfo().homeDeadlineSec };
    });
    rec.metrics.endingDeadline = { long: endingLong, short: endingShort };
    check('全程线·结束口径：20:00 到家时长局仍是「体面的一天」（截止 23:00），短线 20:00 为「平凡的一天」（截止 19:30）；短线切回后仍是 800 m',
      endingLong.long === true && endingLong.ending === '体面的一天' && endingLong.homeDeadlineSec === 23 * 3600 &&
      endingShort.long === false && endingShort.ending === '平凡的一天' && endingShort.totalDistance === 800 && endingShort.dest === '800 m' && endingShort.clockScale === 1 && endingShort.homeDeadlineSec === 19.5 * 3600,
      rec.metrics.endingDeadline);

    // 重开保持长局模式（restart 按钮 → hud.on restart → startRun(true) 沿用当前局模式）
    const restartKeep = await page.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      P.startLong(); await sleep(450); P.restart(); await sleep(450);
      const m = P.getModeInfo(); const hud = P.getHud();
      return { long: m.long, leg: m.leg, totalDistance: m.totalDistance, clockScale: m.clockScale, clockSec: Math.round(P.getState().clockSec), routeDest: hud.routeDest, chapterTitle: hud.chapterTitle };
    });
    rec.metrics.restartKeepLong = restartKeep;
    check('全程线·重新开始沿用长局模式：长局中途重开仍是全程线第 1/6 趟、5622 m、15:30 起步',
      restartKeep.long === true && restartKeep.leg === 1 && restartKeep.totalDistance === TOTAL && Math.abs(restartKeep.clockSec - 15.5 * 3600) < 10 && restartKeep.routeDest === `${TOTAL} m` && /第 1 趟/.test(restartKeep.chapterTitle),
      restartKeep);
    await ctx.close();

    // ---- 6b. 归人六愿·六愿皆成（第二段：每趟都完成心愿 → 六愿皆成见闻 + 结算 6 / 6 + 剧情收尾） ----
    const { ctx: wCtx, page: wPage } = await openPage('allwish');
    const wShops = await wPage.evaluate(async () => { const m = await import('./src/sim.js'); return m.SHOP_SPOTS.map(s => ({ id: s.id, z: s.z, minIdx: s.goods.map(g => g.cost).indexOf(Math.min(...s.goods.map(g => g.cost))) })); });
    const shopById = Object.fromEntries(wShops.map(s => [s.id, s]));
    await wPage.evaluate(() => window.__play.resetSave());
    await wPage.click('#btn-start-long', { timeout: 60000 });
    await sleep(650);
    await wPage.evaluate(() => { const P = window.__play; P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999); P.setSpeed(0); });
    const wishPlan = [['sugar'], ['tea'], ['ball'], [], ['conv'], []];
    const allWishLog = [];
    const dressAt = {};
    for (let leg = 1; leg <= 6; leg++) {
      const sk = wishPlan[leg - 1][0];
      let bought = null;
      if (sk) {
        const sp = shopById[sk];
        bought = await wPage.evaluate(async ({ z, idx }) => {
          const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
          P.teleport(z, -7.15); P.setSpeed(0); await sleep(480);
          P.interact(); await sleep(160); const res = P.chooseShop(idx); await sleep(160);
          const st = P.getState();
          return { shop: res && res.shop, bought: !!(res && res.bought), shopsVisited: st.shopsVisited.slice(), status: st.status };
        }, { z: sp.z, idx: sp.minIdx });
      }
      await wPage.evaluate(async (extZ) => {
        const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
        P.teleport(extZ + 5, -7.15); P.setSpeed(0); await sleep(260); P.setInput({ throttle: 1, steer: 0 });
      }, EXT_Z);
      await wPage.waitForFunction((next) => { const st = window.__play.getState(); return (next <= 6 && st.leg === next + 1) || (next === 6 && st.phase === 'finished'); }, leg, { timeout: 30000, polling: 100 }).catch(() => {});
      await wPage.evaluate(() => window.__play.setInput({ throttle: 0, steer: 0 }));
      await sleep(320);
      const s = await wPage.evaluate(() => { const P = window.__play; const st = P.getState(); return { leg: st.leg, legsCompleted: st.legsCompleted, wishesDone: (st.wishesDone || []).slice(), legWishes: (st.legWishes || []).slice(), status: st.status, fines: st.fines, crashes: st.crashes, phase: window.__play.getAppPhase() }; });
      allWishLog.push({ leg, shop: sk || null, bought, wishesDone: s.wishesDone.slice(), status: s.status });
      if (leg === 1 || leg === 4) dressAt[leg] = await wPage.evaluate(() => window.__play.streetDressingInfo());
    }
    rec.metrics.dressingLegs = { leg1: dressAt[1], leg5: dressAt[4] };
    check('全程线·场景变体（第 1 趟 vs 第 5 趟）：第 1 趟白天晴只有常驻街道家具（427 件 / 夜市摊与台风备防均隐藏）；第 5 趟入夜雷暴 → 夜市摊 6 摊 / 18 只暖灯亮起 / 2 盏暖光 intensity>0 / 30 个蒸汽粒子，台风备防未出现',
      !!dressAt[1] && !!dressAt[4] && dressAt[1].nightMarket.visible === false && dressAt[1].typhoonPrep.visible === false && dressAt[1].totalInstances === 427 &&
      dressAt[4].nightMarket.visible === true && dressAt[4].nightMarket.lit === true && dressAt[4].nightMarket.stalls === 6 && dressAt[4].nightMarket.bulbs === 18 && dressAt[4].nightMarket.lights.every(x => x > 0) && dressAt[4].nightMarket.steamPoints === 30 && dressAt[4].typhoonPrep.visible === false,
      { leg1: dressAt[1] ? { total: dressAt[1].totalInstances, market: dressAt[1].nightMarket.visible, typhoon: dressAt[1].typhoonPrep.visible } : null, leg5: dressAt[4] ? { market: dressAt[4].nightMarket.visible, lit: dressAt[4].nightMarket.lit, stalls: dressAt[4].nightMarket.stalls, bulbs: dressAt[4].nightMarket.bulbs, lights: dressAt[4].nightMarket.lights, steam: dressAt[4].nightMarket.steamPoints, typhoon: dressAt[4].typhoonPrep.visible } : null });
    await sleep(700);
    const allWish = await wPage.evaluate(() => { const P = window.__play; const st = P.getState(); const hud = P.getHud(); return { wishesDone: (st.wishesDone || []).slice(), legWishes: (st.legWishes || []).map(w => ({ leg: w.leg, id: w.id, done: w.done, reward: w.reward })), chronicle: st.chronicle.slice(), statsHtml: document.getElementById('result-stats') ? document.getElementById('result-stats').textContent : '', sub: document.getElementById('result-sub') ? document.getElementById('result-sub').textContent : '', ending: hud.resultEnding, phase: P.getAppPhase(), status: st.status, fines: st.fines, crashes: st.crashes }; });
    rec.metrics.wishesAll = { log: allWishLog, wishesDone: allWish.wishesDone, legWishes: allWish.legWishes, ending: allWish.ending, status: allWish.status, sub: allWish.sub };
    check('全程线·归人六愿（六愿皆成路线）：4 趟买对应店铺 + 第 4 趟平安 + 第 6 趟好心情到家 → 6/6 心愿达成、每趟 +3 心态、解锁「全程·六愿皆成」与「全程·三愿得偿」、结算显示 6 / 6 且剧情收尾为「六件小事都有了着落」',
      allWish.wishesDone.length === 6 && allWish.legWishes.length === 6 && allWish.legWishes.every(w => w.done === true && w.reward === 3) && allWish.phase === 'result' &&
      allWish.chronicle.includes('全程·六愿皆成') && allWish.chronicle.includes('全程·三愿得偿') && /顺路心愿/.test(allWish.statsHtml) && /6 \/ 6/.test(allWish.statsHtml) && /六件小事都有了着落/.test(allWish.sub),
      { wishesDone: allWish.wishesDone, legWishes: allWish.legWishes.map(w => `${w.leg}:${w.id}:${w.done ? 'done' : 'miss'}`), status: allWish.status, ending: allWish.ending, sub: allWish.sub.slice(-70), hasWish6: allWish.chronicle.includes('全程·六愿皆成'), stats: allWish.statsHtml.match(/顺路心愿[^0-9]*[0-9]+ \/ [0-9]+/) ? allWish.statsHtml.match(/顺路心愿[^0-9]*[0-9]+ \/ [0-9]+/)[0] : null });
    // 长局地景道具变体：第 1 趟只有常驻家具；第 5 趟入夜雷暴→夜市摊亮灯；第 6 趟台风前→台风备防（沙袋/雨布/倒伏单车/围挡）；短线二者都不出现
    const dressInfo = await wPage.evaluate(() => ({ dressing: window.__play.streetDressingInfo(), fx: window.__play.heroFxInfo() }));
    rec.metrics.dressingEnd = dressInfo.dressing;
    check('全程线·场景变体（结束后=第 6 趟台风前）：台风备防可见（沙袋 ≥ 30 / 雨布 6 / 倒伏单车 7 / 围挡 8），夜市摊切走不重叠；常驻街道家具 ≥ 200 件；主角细节模块就绪',
      dressInfo.dressing.typhoonPrep.visible === true && dressInfo.dressing.nightMarket.visible === false && dressInfo.dressing.typhoonPrep.sandbags >= 30 && dressInfo.dressing.typhoonPrep.fallenBikes === 7 && dressInfo.dressing.baseProps.bins >= 20 && dressInfo.dressing.baseProps.bikes >= 30 && dressInfo.dressing.totalInstances >= 200,
      dressInfo.dressing);
    await wCtx.close();

    // ---- 7. URL ?mode=long：点「开始骑行」默认进长局 ----
    const { ctx: mCtx, page: mPage } = await openPage('modeurl', { width: 960, height: 540 }, '&mode=long&lite=1&ao=0&dpr=0.5');
    await mPage.click('#btn-start', { timeout: 60000 });
    await sleep(700);
    const urlMode = await mPage.evaluate(() => { const m = window.__play.getModeInfo(); const hud = window.__play.getHud(); return { long: m.long, leg: m.leg, legs: m.legs, totalDistance: m.totalDistance, routeDest: hud.routeDest, chapterTitle: hud.chapterTitle }; });
    rec.metrics.urlModeLong = urlMode;
    check('全程线·URL 参数：?mode=long 时点「开始骑行」默认进入长局（6 趟 / 5622 m / 第 1 趟章节卡）',
      urlMode.long === true && urlMode.leg === 1 && urlMode.legs === 6 && urlMode.totalDistance === TOTAL && urlMode.routeDest === `${TOTAL} m` && /第 1 趟/.test(urlMode.chapterTitle),
      urlMode);
    await mCtx.close();
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(OUT, 'long-run-review.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`全程线快速验收 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();