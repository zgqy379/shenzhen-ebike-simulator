// 内容体量可达性验证（2026-12-20，替代「亲自通关 / 亲自试玩」的自动化取证）
//
//   cd web/checks && node content-review.cjs
//
// 覆盖：
//   经典线：见闻录总池 100 条（65 事件见闻 + 25 街坊见闻 + 10 全程线长局专属）完整/无重名；35 条街坊/长局见闻逐条可达（纯函数 evaluateCodex：路段/店铺/四季/五时段/天气/连续长局 6 段+6 天气+归人六愿）
//   2026-12-20 内容深度补强：事件 80→100（新 20 事件各带 1 条见闻）、长局「归人六愿」+ 三愿/六愿两条见闻
//           实机流程：走完 5 段触发 5 条路段见闻；依次进 7 家店买 1 份触发 7 条味道见闻；切气候 1.2 s 时累积器按季节/时段/天气正确累加
//           7 个结局逐一无障碍触发（体面的一天 / 平凡的一天 / 狼狈的一天 / 罚款单 / 推车回家 / 今天不宜骑车 / 夜宵局）
//   城市线：16 个打卡点全部盖章、8 个补给点全部歇脚、16 个路遇事件全部触发并记录；结算文案口径正确
//           跨局「城市行记」去重合并（第 2 趟只打卡 1 个 → 累计仍 16，已骑 2 趟）
// 产物：验收/M0/回归-<时间>/Web生态与体量/content-review.json（默认独立目录，不覆盖历史证据）
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { pathToFileURL } = require('url');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('Web生态与体量');
fs.mkdirSync(OUT, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';

async function main() {
  const rec = { ranAt: new Date().toISOString(), lite: LITE, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], metrics: {} };
  const check = (name, ok, detail) => {
    rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail });
    console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`);
  };
  const { EXTRA_OUTCOMES, EXTRA_AUTO } = await import(pathToFileURL(path.join(REPO_ROOT, 'web', 'play', 'src', 'events46.js')).href);
  const { CODEX_ENTRIES, CODEX_DWELL_SECONDS, evaluateCodex } = await import(pathToFileURL(path.join(REPO_ROOT, 'web', 'play', 'src', 'codex.js')).href);

  // ===== 1. 见闻录 70 条总池（静态，不依赖浏览器）=====
  const m1 = JSON.parse(fs.readFileSync(path.join(REPO_ROOT, 'game', 'Assets', 'Config', 'Tuning', 'event_outcomes.json'), 'utf8'));
  const eventChron = new Set();
  let placeholderCount = 0;
  for (const it of m1.items) {
    if (!it.chronicleUnlock) continue;
    if (/待内容侧/.test(it.chronicleUnlock)) { placeholderCount++; continue; } // M1 配置占位；运行时 F02 用兜底标题「大厦亮灯」
    eventChron.add(it.chronicleUnlock);
  }
  eventChron.add('大厦亮灯'); // sim.js CHRONICLE_FALLBACK.F02（运行时实际写入的标题）
  for (const arr of Object.values(EXTRA_OUTCOMES)) for (const o of arr) if (o && o.chronicle) eventChron.add(o.chronicle);
  for (const o of Object.values(EXTRA_AUTO)) if (o && o.chronicle) eventChron.add(o.chronicle);
  const codexTitles = CODEX_ENTRIES.map(e => e.title);
  const codexTitleSet = new Set(codexTitles);
  const overlapTitles = [...eventChron].filter(t => codexTitleSet.has(t));
  rec.metrics.chroniclePool = { event: eventChron.size, codex: CODEX_ENTRIES.length, overlap: overlapTitles, total: eventChron.size + CODEX_ENTRIES.length - overlapTitles.length, placeholderInConfig: placeholderCount, eventTitles: [...eventChron] };
  check('经典+全程·见闻录体量：65 条事件见闻 + 25 条街坊见闻 + 10 条全程线专属 = 100 条，无重名（对齐 M3「见闻录 60+」）',
    eventChron.size === 65 && CODEX_ENTRIES.length === 35 && overlapTitles.length === 0 && rec.metrics.chroniclePool.total === 100 && codexTitleSet.size === 35,
    { event: eventChron.size, codex: CODEX_ENTRIES.length, long: CODEX_ENTRIES.filter(e => e.id.startsWith('long-')).length, overlap: overlapTitles.length, total: rec.metrics.chroniclePool.total });

  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  async function openPage(tag, viewport) {
    const ctx = await browser.newContext({ viewport: viewport || { width: 960, height: 540 } });
    const page = await ctx.newPage();
    page.setDefaultTimeout(LITE ? 120000 : 60000);
    page.setDefaultNavigationTimeout(LITE ? 180000 : 90000);
    page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(`[${tag}] ${m.text()}`); });
    page.on('pageerror', e => rec.pageErrors.push(`[${tag}] ${e.message}`));
    page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`[${tag}] ${r.status()} ${r.url()}`); });
    return { ctx, page };
  }

  try {
    // ===== 2. 经典线：街坊见闻逐条可达（纯函数 evaluateCodex + 浏览器读取真实店铺/路段 id）=====
    const { ctx: cCtx, page: cPage } = await openPage('classic');
    await cPage.goto(`${base}/index.html?seed=7&nosw=1&ao=0&dpr=0.5&lite=1`, { waitUntil: 'load', timeout: 120000 });
    await cPage.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    const ids = await cPage.evaluate(async () => {
      const m = await import('./src/sim.js');
      return { shops: m.SHOP_SPOTS.map(s => ({ id: s.id, name: s.name, z: s.z, goods: s.goods.map(g => g.cost) })), sections: m.SECTIONS.map(s => s.id) };
    });
    const reachable = new Map();
    const unlock = (entries) => { for (const e of entries) reachable.set(e.id, e.title); };
    for (const sid of ids.sections) unlock(evaluateCodex({ chronicle: [], visitedSections: [sid], shopsVisited: [] }, { accum: {} }));
    for (const s of ids.shops) unlock(evaluateCodex({ chronicle: [], visitedSections: [], shopsVisited: [s.id] }, { accum: {} }));
    for (const k of ['spring', 'summer', 'autumn', 'winter']) unlock(evaluateCodex({ chronicle: [] }, { accum: { season: { [k]: CODEX_DWELL_SECONDS } } }));
    for (const k of ['day', 'golden', 'blue', 'night', 'late']) unlock(evaluateCodex({ chronicle: [] }, { accum: { time: { [k]: CODEX_DWELL_SECONDS } } }));
    for (const k of ['clear', 'cloudy', 'light-rain', 'storm', 'thunder', 'typhoon', 'humid']) unlock(evaluateCodex({ chronicle: [] }, { accum: { condition: { [k]: CODEX_DWELL_SECONDS } } }));
    // 连续长局专属 10 条：只有 long=true 且完成 6 段 / 集齐 6 种天气 / 完成 6 个心愿才解锁
    const WISHES6 = ['wish-sugar', 'wish-tea', 'wish-ball', 'wish-safe', 'wish-conv', 'wish-home'];
    const longFull = evaluateCodex({ chronicle: [], visitedSections: [], shopsVisited: [], long: true, legsCompleted: 6, longWeathers: ['clear', 'cloudy', 'light-rain', 'storm', 'thunder', 'typhoon'], wishesDone: WISHES6 }, { accum: {} });
    unlock(longFull);
    const missingCodex = CODEX_ENTRIES.filter(e => !reachable.has(e.id)).map(e => e.id);
    const belowDwell = evaluateCodex({ chronicle: [] }, { accum: { season: { spring: CODEX_DWELL_SECONDS - 0.1 }, time: { day: 5 }, condition: { clear: 19.9 } } }).length;
    const alreadyHave = evaluateCodex({ chronicle: [codexTitles[0]], visitedSections: ['S1'], shopsVisited: [] }, { accum: {} }).filter(e => e.title === codexTitles[0]).length;
    // 边界：短线不误解锁长局条目；连续长局只到第 1 段只解锁 long-leg1；完成 3 个心愿只解锁三愿、不误解锁六愿
    const shortNoLong = evaluateCodex({ chronicle: [], long: false, legsCompleted: 6, longWeathers: ['clear', 'cloudy', 'light-rain', 'storm', 'thunder', 'typhoon'], wishesDone: WISHES6 }, { accum: {} }).filter(e => e.id.startsWith('long-')).length;
    const longLeg1Only = evaluateCodex({ chronicle: [], long: true, legsCompleted: 1, longWeathers: ['clear'], wishesDone: ['wish-sugar'] }, { accum: {} }).filter(e => e.id.startsWith('long-')).map(e => e.id).join(',');
    const wishEdge = evaluateCodex({ chronicle: [], long: true, legsCompleted: 3, longWeathers: ['clear', 'cloudy', 'light-rain'], wishesDone: WISHES6.slice(0, 3) }, { accum: {} }).filter(e => e.id.startsWith('long-wish')).map(e => e.id).join(',');
    rec.metrics.codexReachable = { total: CODEX_ENTRIES.length, reached: reachable.size, missing: missingCodex, shops: ids.shops.map(s => s.id), longFull: longFull.map(e => e.id), shortNoLong, longLeg1Only, wishEdge };
    check('经典+全程·街坊/长局见闻可达性：35 条（5 路段 + 7 味道 + 4 季 + 5 时段 + 4 天气 + 10 全程线）逐条可由对应条件解锁；未满 20 秒/已拥有/短线不误触发长局条目',
      missingCodex.length === 0 && reachable.size === 35 && belowDwell === 0 && alreadyHave === 0 && longFull.length === 10 && shortNoLong === 0 && longLeg1Only === 'long-leg1' && wishEdge === 'long-wish3',
      { reached: reachable.size, missing: missingCodex, belowDwell, alreadyHave, longFull: longFull.length, shortNoLong, longLeg1Only, wishEdge });
    const wishInfo = await cPage.evaluate(async () => { const m = await import('./src/sim.js'); return m.LONG_LEGS.map(l => ({ leg: l.leg, id: l.wish && l.wish.id, kind: l.wish && l.wish.kind, shop: l.wish && l.wish.shop, title: l.wish && l.wish.title, hint: l.wish && l.wish.hint })); });
    check('全程·归人六愿：连续 6 段各 1 个顺路心愿（4 段买店 + 1 段平安 + 1 段好心情到家），id 唯一、标题/提示非空',
      wishInfo.length === 6 && new Set(wishInfo.map(w => w.id)).size === 6 && wishInfo.every(w => w.id && w.title && w.hint && w.title.length >= 4) && wishInfo.filter(w => w.kind === 'buy').length === 4 && wishInfo.some(w => w.kind === 'safe') && wishInfo.some(w => w.kind === 'home'),
      wishInfo.map(w => `${w.leg}:${w.id}:${w.kind}${w.shop ? ':' + w.shop : ''}`));

    // ===== 3. 经典线实机：五段 + 七家店 → 见闻录实际写入 =====
    await cPage.click('#btn-start', { timeout: 60000 });
    await sleep(900);
    await cPage.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setInvuln(99999); window.__play.resetSave(); });
    for (const z of [-140, -370, -590, -710]) { await cPage.evaluate((zz) => window.__play.teleport(zz, -7.15), z); await sleep(320); }
    const afterSec = await cPage.evaluate(() => ({ st: window.__play.getState(), info: window.__play.codexInfo() }));
    const secTitles = CODEX_ENTRIES.filter(e => e.id.startsWith('sec-')).map(e => e.title);
    rec.metrics.sectionUnlock = { visitedSections: afterSec.st.visitedSections, chronicle: afterSec.st.chronicle };
    check('经典·实机：依次进入 S1–S5 五段，5 条路段见闻写入本局见闻录（含 toast 提示来源）',
      afterSec.st.visitedSections.length === 5 && secTitles.every(t => afterSec.st.chronicle.includes(t)),
      { visitedSections: afterSec.st.visitedSections, hasAll: secTitles.every(t => afterSec.st.chronicle.includes(t)) });

    const shopLog = [];
    for (const s of ids.shops) {
      const minCost = Math.min(...s.goods);
      const idx = s.goods.indexOf(minCost); // 选该店最便宜的一档，7 家合计 ≤ 50 元起始钱包
      const r = await cPage.evaluate(async ({ z, idx }) => {
        const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
        P.teleport(z, -7.15); P.setSpeed(0); await sleep(420);
        const prompt = P.getState().shopPrompt;
        const opened = P.interact(); await sleep(160);
        const choice = P.shopChoice();
        const res = P.chooseShop(idx); await sleep(140);
        const st = P.getState();
        return { prompt: prompt && prompt.id, opened: !!(opened && opened.ok), choiceShop: choice && choice.shop && choice.shop.id, choiceCount: choice ? choice.options.length : 0, res, shopsVisited: st.shopsVisited, chronicle: st.chronicle, wallet: st.wallet };
      }, { z: s.z, idx });
      shopLog.push({ id: s.id, prompt: r.prompt, choiceShop: r.choiceShop, choiceCount: r.choiceCount, bought: r.res && r.res.bought, item: r.res && r.res.item, cost: r.res && r.res.cost, wallet: r.wallet });
    }
    const shopTitles = CODEX_ENTRIES.filter(e => e.id.startsWith('shop-')).map(e => e.title);
    const afterShop = await cPage.evaluate(() => window.__play.getState());
    rec.metrics.shopUnlock = { log: shopLog, shopsVisited: afterShop.shopsVisited, chronicle: afterShop.chronicle, wallet: afterShop.wallet };
    check('经典·实机：7 家店逐一进店买一份（选最便宜档，合计 ≤50 元）→ 7 条味道见闻写入见闻录',
      shopLog.length === 7 && shopLog.every(s => s.bought === true && s.prompt === s.id && s.choiceShop === s.id && s.choiceCount >= 3) && afterShop.shopsVisited.length === 7 && shopTitles.every(t => afterShop.chronicle.includes(t)),
      { shops: shopLog.map(s => `${s.id}:${s.bought ? 'ok' : 'fail'}¥${s.cost}`), walletLeft: afterShop.wallet, shopTitlesAll: shopTitles.every(t => afterShop.chronicle.includes(t)) });

    // 气候累积器接线：切到 春·黄昏·小雨 连续骑 1.4 s → 三个维度累积器都在涨
    await cPage.evaluate(() => { window.__play.teleport(-300, -7.15); window.__play.setSpeed(10); window.__play.setClimate({ season: 'spring', time: 'golden', weather: 'light-rain' }); });
    await sleep(1500);
    const accum = await cPage.evaluate(() => window.__play.codexInfo().accum);
    rec.metrics.climateAccum = accum;
    check('经典·见闻录累积器：切到 春·黄昏·小雨 骑行 1.5 s → season/time/condition 三维时长同步累加（≥1.0 s）',
      (accum.season.spring || 0) >= 1.0 && (accum.time.golden || 0) >= 1.0 && (accum.condition['light-rain'] || 0) >= 1.0,
      accum);

    // 结算界面与跨局见闻录
    await cPage.evaluate(() => window.__play.finish());
    await sleep(600);
    const cRes = await cPage.evaluate(() => ({ hud: window.__play.getHud(), st: window.__play.getState(), chron: window.__play.getChronicle(), info: window.__play.codexInfo() }));
    rec.metrics.classicResult = { ending: cRes.hud.resultEnding, chronicleAll: cRes.hud.chronicleAll.slice(0, 200), chronLen: cRes.chron.length, chron: cRes.chron, unlocked: cRes.info.unlockedCount };
    check('经典·结算：12 条新见闻（5 路段 + 7 味道）进入跨局见闻录并显示在结算页',
      cRes.hud.resultVisible === true && seedCount(cRes.st.chronicle, secTitles.concat(shopTitles)) === 12 && seedCount(cRes.chron, secTitles.concat(shopTitles)) === 12 && cRes.hud.chronicleAll.includes('味道·'),
      { ending: cRes.hud.resultEnding, has12: seedCount(cRes.st.chronicle, secTitles.concat(shopTitles)), crossRun: cRes.chron.length });
    function seedCount(list, wanted) { return wanted.filter(t => list.includes(t)).length; }

    // ===== 4. 经典线：7 个结局逐一触发 =====
    const endings = await cPage.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      async function scen(name, fn) {
        P.restart(); P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(0); P.setClock(18 * 3600 + 20 * 60);
        await sleep(240);
        await fn(P, sleep);
        const pre = P.getState();
        P.finish(); await sleep(520);
        return { ending: (document.getElementById('result-ending') || {}).textContent || '', pre: { status: pre.status, wallet: pre.wallet, fines: pre.fines, crashes: pre.crashes, clockSec: Math.round(pre.clockSec), hasSnack: pre.chronicle.includes('夜宵局') } };
      }
      const out = {};
      out.decent = await scen('decent', async () => {});
      out.ordinary = await scen('ordinary', async (P, sleep) => { P.triggerEvent('R07'); await sleep(120); P.choose(0); await sleep(140); });
      out.rough = await scen('rough', async (P, sleep) => {
        P.setInvuln(0); P.crash('x'); await sleep(80); P.setInvuln(0); P.crash('x'); await sleep(80);
        P.triggerEvent('T06'); await sleep(120); P.choose(1); await sleep(140);
      });
      out.fines = await scen('fines', async (P, sleep) => {
        // 两次真实罚款（R01 机动车道 -50 + R03 闯红灯 -50）：钱包 50-100=-50 → 「罚款单」优先于「推车回家」
        P.triggerEvent('R01'); await sleep(120); P.choose(0); await sleep(140);
        P.triggerEvent('R03'); await sleep(120); P.choose(0); await sleep(140);
      });
      out.pushHome = await scen('pushHome', async (P, sleep) => {
        // 无罚款，纯消费把钱包花成负数（A04 赔餐盒 -25 / P09#1 医药费 -20 / A06 补漆 -12，均为 spend）→ 「推车回家」
        P.triggerEvent('A04'); await sleep(120); P.choose(0); await sleep(140);
        P.triggerEvent('P09'); await sleep(120); P.choose(1); await sleep(140);
        P.triggerEvent('A06'); await sleep(120); P.choose(0); await sleep(140);
      });
      out.noRide = await scen('noRide', async (P, sleep) => {
        P.setInvuln(0); P.crash('x'); await sleep(80); P.setInvuln(0); P.crash('x'); await sleep(80); P.setInvuln(0); P.crash('x'); await sleep(100);
      });
      out.midnightSnack = await scen('midnightSnack', async (P, sleep) => { P.triggerEvent('P02'); await sleep(120); P.choose(0); await sleep(140); });
      return out;
    });
    rec.metrics.endings = endings;
    const expectEndings = [
      ['decent', '体面的一天', e => e.pre.status >= 70 && e.pre.fines === 0],
      ['ordinary', '平凡的一天', e => e.pre.status >= 30 && e.pre.status < 70],
      ['rough', '狼狈的一天', e => e.pre.status < 30 && e.pre.crashes < 3],
      ['fines', '罚款单', e => e.pre.fines >= 2],
      ['pushHome', '推车回家', e => e.pre.wallet < 0 && e.pre.fines < 2],
      ['noRide', '今天不宜骑车', e => e.pre.crashes >= 3],
      ['midnightSnack', '夜宵局', e => e.pre.hasSnack === true && e.pre.status >= 60 && e.pre.fines === 0]
    ];
    for (const [key, title, cond] of expectEndings) {
      const e = endings[key];
      check(`经典·结局「${title}」：流程可达且结算标题一致`, !!e && e.ending === title && cond(e), e ? { ending: e.ending, ...e.pre } : null);
    }
    await cCtx.close();

    // ===== 5. 城市线：16 打卡 + 8 补给 + 16 路遇 全部可达 + 跨局行记 =====
    const { ctx: yCtx, page: yPage } = await openPage('city');
    await yPage.goto(`${base}/city.html?nosw=1${LITE ? '&lite=1&dpr=0.75' : ''}`, { waitUntil: 'load', timeout: 180000 });
    await yPage.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 180000 });
    await yPage.evaluate(() => { window.__city.resetBest(); window.__city.resetCodex(); });
    await yPage.click('#btn-start', { timeout: 60000 });
    await sleep(900);
    const content = await yPage.evaluate(() => { window.__city.setElapsed(0); return window.__city.contentInfo(); });
    rec.metrics.cityContentInfo = { stamps: content.stamps.length, stops: content.stops.length, encounters: content.encounters.length, encounterTitles: content.encounters.map(e => e.title) };
    check('城市·内容池：16 个打卡点 / 8 个补给点 / 16 个路遇事件（每个路遇含标题与 ≥2 选项）',
      content.stamps.length === 16 && content.stops.length === 8 && content.encounters.length === 16 && content.encounters.every(e => e.title && e.title.length >= 2 && e.choiceCount >= 2),
      rec.metrics.cityContentInfo);

    // 5.1 打卡 16 个
    const stampLog = [];
    for (const st of content.stamps) {
      const r = await yPage.evaluate(async (z) => { window.__city.teleport(z, 6.9); await new Promise(r => setTimeout(r, 280)); return window.__city.collectibles().stamps; }, st.s);
      stampLog.push({ id: st.id, got: r.includes(st.id), n: r.length });
    }
    const stampsNow = await yPage.evaluate(() => window.__city.collectibles().stamps);
    rec.metrics.cityStamps = { log: stampLog, count: stampsNow.length, ids: stampsNow };
    check('城市·打卡可达性：逐个经过 16 个打卡点 → 16/16 自动盖章且不重复',
      stampsNow.length === 16 && content.stamps.every(s => stampsNow.includes(s.id)) && new Set(stampsNow).size === 16,
      { count: stampsNow.length, ids: stampsNow });

    // 5.2 补给 8 个（靠近 → 提示 → 进店对话 → 补给）
    const stopLog = [];
    for (const sp of content.stops) {
      const r = await yPage.evaluate(async (z) => {
        const C = window.__city; const sleep = ms => new Promise(r => setTimeout(r, ms));
        C.teleport(z, 6.9); await sleep(320);
        const prompt = C.collectibles().prompt;
        C.interactStop(); await sleep(160);
        const dlg = C.getInteractions().dialogue;
        C.chooseDialogue(1); await sleep(220);
        const col = C.collectibles();
        return { prompt, dlgStop: dlg && dlg.stop, stops: col.stops, promptAfter: col.prompt };
      }, sp.s);
      stopLog.push({ id: sp.id, prompt: r.prompt, dlg: r.dlgStop, got: r.stops.includes(sp.id), n: r.stops.length, promptAfter: r.promptAfter });
    }
    const stopsNow = await yPage.evaluate(() => window.__city.collectibles().stops);
    rec.metrics.cityStops = { log: stopLog, count: stopsNow.length, ids: stopsNow };
    check('城市·补给可达性：逐个靠近 8 个补给点 → 提示「按 E 进店」→ 对话选补给 → 8/8 记录',
      stopsNow.length === 8 && content.stops.every(s => stopsNow.includes(s.id)) && stopLog.every(s => s.prompt === s.id && s.dlg === s.id && s.got === true && s.promptAfter === null),
      { count: stopsNow.length, log: stopLog.map(s => `${s.id}:${s.got ? 'ok' : 'fail'}`) });

    // 5.3 路遇 16 个
    const encLog = [];
    for (const e of content.encounters) {
      const r = await yPage.evaluate(async (id) => {
        const C = window.__city; const sleep = ms => new Promise(r => setTimeout(r, ms));
        const before = C.getInteractions().encounters.length;
        const ok = C.triggerEncounter(id); await sleep(140);
        const open = C.getInteractions().encounter;
        C.chooseEncounter(0); await sleep(160);
        const list = C.getInteractions().encounters;
        return { ok: !!ok, openId: open && open.id, title: open && open.title, choiceCount: open ? open.choices.length : 0, afterCount: list.length, last: list.length ? list[list.length - 1].id : null, before };
      }, e.id);
      encLog.push({ id: e.id, ...r, got: r.afterCount === r.before + 1 && r.last === e.id });
    }
    const encNow = await yPage.evaluate(() => window.__city.getInteractions().encounters);
    rec.metrics.cityEncounters = { log: encLog.map(x => `${x.id}:${x.got ? 'ok' : 'fail'}`), count: encNow.length };
    check('城市·路遇可达性：逐个触发 16 个路遇事件并选择 → 16/16 弹出、选择后记录且计数递增',
      encNow.length === 16 && content.encounters.every(e => encNow.some(x => x.id === e.id)) && encLog.every(x => x.got === true && x.openId === x.id && x.title && x.choiceCount >= 2),
      { count: encNow.length, log: rec.metrics.cityEncounters.log });

    // 5.4 结算 + 跨局行记
    const res1 = await yPage.evaluate(async () => {
      const C = window.__city; const sleep = ms => new Promise(r => setTimeout(r, ms));
      C.finish(); await sleep(650);
      const r = C.getResult();
      return { result: r, extra: (document.getElementById('result-extra') || {}).textContent || '', codex: C.codexInfo(), resultVisible: !document.getElementById('result-screen').classList.contains('hidden') };
    });
    rec.metrics.cityResult1 = { extra: res1.extra, codex: res1.codex, mode: res1.result && res1.result.mode, stamps: res1.result && res1.result.stamps.length, stops: res1.result && res1.result.stops.length, encounters: res1.result && res1.result.encounters.length };
    check('城市·结算口径：沿途打卡 16/16 · 路边补给 8/8 · 路遇 16 次；行记累计 16/8/16 · 已骑 1 趟',
      res1.resultVisible === true && res1.result.stamps.length === 16 && res1.result.stops.length === 8 && res1.result.encounters.length === 16 &&
      /沿途打卡 16 \/ 16/.test(res1.extra) && /路边补给 8 \/ 8/.test(res1.extra) && /路遇 16 次/.test(res1.extra) &&
      /行记累计：打卡 16\/16 · 补给 8\/8 · 路遇 16\/16 · 已骑 1 趟/.test(res1.extra) &&
      res1.result.codex.stamps.length === 16 && res1.result.codex.stops.length === 8 && res1.result.codex.encounters.length === 16 && res1.result.codex.runs === 1,
      { extra: res1.extra, codex: res1.codex });

    const res2 = await yPage.evaluate(async () => {
      const C = window.__city; const sleep = ms => new Promise(r => setTimeout(r, ms));
      C.restart(); await sleep(500);
      C.setElapsed(0);
      C.teleport(620, 6.9); await sleep(360);
      C.finish(); await sleep(650);
      const r = C.getResult();
      return { result: r, extra: (document.getElementById('result-extra') || {}).textContent || '', codex: C.codexInfo() };
    });
    rec.metrics.cityResult2 = { extra: res2.extra, codex: res2.codex, runStamps: res2.result && res2.result.stamps };
    check('城市·跨局行记：第 2 趟只打卡 1 个点 → 本局 1 个，累计仍 16（去重合并），已骑 2 趟',
      res2.result.stamps.length === 1 && res2.result.stamps[0] === 'st1' && res2.result.codex.stamps.length === 16 && res2.result.codex.stops.length === 8 && res2.result.codex.encounters.length === 16 && res2.result.codex.runs === 2 && /已骑 2 趟/.test(res2.extra) && res2.codex.runs === 2,
      { runStamps: res2.result.stamps, codex: res2.result.codex, extra: res2.extra });
    await yCtx.close();
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(OUT, 'content-review.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`检查 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close();
  server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();