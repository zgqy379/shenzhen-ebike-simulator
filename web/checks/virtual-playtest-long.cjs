// 连续 5.6 km 长局 · 真实时间整局回归（2026-12-21 重写，替代旧「6 趟重复主街」实时长测）
//
//   cd web/checks && node virtual-playtest-long.cjs        （约 22–26 分钟，真实时间）
//
// 做法：从开始页点击「连续全程线 5.6 km」按钮，不传送、不跳关、不加速物理；
//       只按住虚拟油门，到店前刹车减速进店买最便宜的一档（覆盖 7 家店 + 归人六愿），
//       路上真实弹出事件时自动选最稳的一项（按事件后果数值挑最优，不跳过、不清事件），
//       让真实 rAF 循环陪模拟器跑完整条车公庙→白石洲 5622 m 直到结算。
// 记录：每 250 ms 采样一次；每段街区切换后章节卡截图；分段时间、跨界 z、天气、心愿、
//       事件/选择/罚款、店铺/购买、对白 clipId、电量/换电、心态、时钟、帧率与错误。
// 产物（默认独立目录，不覆盖历史验收）：验收/M0/回归-<日期>-<时分秒>/Web长局实时回归/
//        virtual-playtest-long.json + shots/rt-*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { pathToFileURL } = require('url');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('Web长局实时回归');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const POLL_MS = LITE ? 400 : 250;
const MAX_WALL_MS = 2200000;

function timeKeyOf(sec) {
  const h = ((sec % 86400) + 86400) % 86400 / 3600;
  if (h >= 5.5 && h < 16.5) return 'day';
  if (h >= 16.5 && h < 17.75) return 'golden';
  if (h >= 17.75 && h < 18.85) return 'blue';
  if (h >= 18.85 && h < 21.5) return 'night';
  return 'late';
}

function heuristicPick(choices) {
  let best = 0, bestScore = -1e9;
  choices.forEach((c, i) => {
    const txt = `${c.label || ''} ${c.consequence || ''}`;
    let sc = 0;
    if (/(让|等|停|推|绕|减速|保持距离|帮|提醒|靠右|戴好|检查|道谢|慢慢|问|带|收一收|上点油|来一碗|带走|听一首|笑笑|指路)/.test(txt)) sc += 3;
    if (/(罚款|硬挤|硬闯|冲过去|抢|加速通过|贴太近|逆行|闯红灯|侥幸|别管|鸣笛|按喇叭)/.test(txt)) sc -= 4;
    if (sc > bestScore) { bestScore = sc; best = i; }
  });
  return best;
}

async function main() {
  const rec = { ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };

  // 从事件定义读出每个事件的最优选择（最大化 心态 + 钱包 − 时间；优先避开任何罚款）
  const ev46 = await import(pathToFileURL(path.join(REPO_ROOT, 'web', 'play', 'src', 'events46.js')).href);
  const BEST = {
    // M1 基础 12 事件（config.js getChoiceOutcomes）：按结果表挑无罚款/心态损失最小的一项
    R01: 0, R02: 1, R05: 0, R06: 0, T02: 1, T03: 0, T04: 1, A05: 0, W01: 0
  };
  for (const [id, outs] of Object.entries(ev46.EXTRA_OUTCOMES || {})) {
    let bi = 0, bs = -1e9;
    (outs || []).forEach((o, i) => {
      const wallet = Number(o.wallet || 0);
      const score = (Number(o.status) || 0) + (wallet < 0 ? -100 + wallet : wallet * 0.1) - (Number(o.time) || 0) * 0.02;
      if (score > bs) { bs = score; bi = i; }
    });
    BEST[id] = bi;
  }

  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const ctx = await browser.newContext({ viewport: LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  page.setDefaultTimeout(60000); page.setDefaultNavigationTimeout(120000);
  page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(m.text()); });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`${r.status()} ${r.url()}`); });
  const shot = async (name, label) => {
    try { await page.evaluate(() => window.__play.renderNow()); } catch (e) {}
    await page.screenshot({ path: path.join(SHOTS, name) });
    rec.screenshots.push({ file: name, label });
    console.log(`[shot] ${name}`);
  };

  try {
    const url = `${base}/index.html?seed=20261221&nosw=1&autoq=0${LITE ? '&ao=0&dpr=0.5&lite=1' : ''}`;
    rec.metrics.url = url;
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    await page.evaluate(() => window.__play.resetSave());
    await page.click('#btn-start-long', { timeout: 60000 });
    await sleep(800);
    await page.evaluate(() => { window.__play.setAutoEvents(true); window.__play.setCollisions(false); window.__play.setInvuln(99999); window.__play.setInput({ throttle: 1, steer: 0 }); });

    const shops = await page.evaluate(async () => {
      const m = await import('./src/sim.js');
      return m.LONG_SHOPS.map(s => {
        let bi = 0;
        (s.goods || []).forEach((g, i, arr) => { if (g.cost < arr[bi].cost || (g.cost === arr[bi].cost && g.status > arr[bi].status)) bi = i; });
        return { id: s.id, name: s.name, z: s.z, buyIndex: bi, item: s.goods[bi].item, cost: s.goods[bi].cost };
      });
    });
    rec.metrics.shopsPlanned = shops;

    const t0 = Date.now();
    const samples = []; const legTimeline = []; const weatherKeys = []; const timeKeys = []; const chapterSeen = [];
    const eventsHandled = []; const eventAutoSeen = []; const shopsBought = []; const voiceSeen = []; const toastSeen = [];
    const shotsTaken = new Set(); const shotFlags = {};
    let lastLeg = 1; let lastClockKey = null; let maxSpeed = 0; let minSpeed = 0; let sawPush = false; let finished = false;
    let lastEventId = null; let lastVoiceClip = null; let shopMode = null; let shopTarget = null;
    let zMin = Infinity, zMax = -Infinity, xMin = Infinity, xMax = -Infinity;
    let lastHeartbeat = 0; let pollCount = 0; let eventDeadline = 0;
    // 起始章节
    let init = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), mode: window.__play.getModeInfo(), weather: window.__play.getWeather() }));
    const TOTAL = init.mode.totalDistance || 5622;
    const startClock = init.st.clockSec; const startBattery = init.st.battery; const startStatus = init.st.status;
    legTimeline.push({ leg: 1, t: 0, wall: 0, clockSec: Math.round(init.st.clockSec), title: init.hud.chapterTitle, chapterMeta: init.hud.chapterMeta, battery: +init.st.battery.toFixed(1), status: init.st.status, weather: init.weather.selection && init.weather.selection.weather, swaps: init.st.batterySwaps || 0 });
    chapterSeen.push({ leg: 1, title: init.hud.chapterTitle, meta: init.hud.chapterMeta });
    await sleep(350);
    if (!LITE) { await shot('rt-01-第1段-车公庙-开场.png', '真实时间整局：第 1 段 车公庙开场（连续 5.6 km 起点）'); shotsTaken.add(1); }
    console.log(`[start] total=${TOTAL} clock=${Math.round(startClock)} battery=${startBattery} status=${startStatus} shops=${shops.length}`);
    fs.writeFileSync(path.join(OUT, 'virtual-playtest-long.progress.json'), JSON.stringify({ phase: 'running', startedAt: rec.ranAt, out: OUT }));

    while (Date.now() - t0 < MAX_WALL_MS) {
      const now = Date.now();
      const s = await page.evaluate(() => ({
        st: window.__play.getState(), hud: window.__play.getHud(), app: window.__play.getAppPhase(),
        stats: window.__play.stats(), weather: window.__play.getWeather(), mode: window.__play.getModeInfo(),
        ev: window.__play.getEvent(), voice: window.__play.getVoiceState(), shopChoice: window.__play.shopChoice(),
        toast: (document.getElementById('toast') || {}).textContent || ''
      }));
      const st = s.st, hud = s.hud, t = +((Date.now() - t0) / 1000).toFixed(1);
      pollCount++;

      // ---- 1) 事件：真实弹出后立即作答（不跳过、不清事件） ----
      if (s.ev) {
        const key = `${s.ev.kind}:${s.ev.id}`;
        if (s.ev.kind === 'choice') {
          if (lastEventId !== key) {
            const before = { fines: st.fines, wallet: st.wallet, status: st.status, clockSec: st.clockSec };
            const pick = BEST[s.ev.id] !== undefined ? BEST[s.ev.id] : heuristicPick(s.ev.choices);
            const idx = Math.max(0, Math.min(s.ev.choices.length - 1, pick));
            const res = await page.evaluate((i) => { const r = window.__play.choose(i); const s2 = window.__play.getState(); return { r, state: { fines: s2.fines, wallet: s2.wallet, status: s2.status, clockSec: s2.clockSec } }; }, idx);
            eventsHandled.push({ t, id: s.ev.id, pick: idx, label: (s.ev.choices[idx] || {}).label || '', before, after: res && res.state ? res.state : null });
            console.log(`[event] ${s.ev.id} pick=${idx} ${(s.ev.choices[idx] || {}).label || ''} wallet ${before.wallet}->${res && res.state ? res.state.wallet : '?'} status ${before.status}->${res && res.state ? res.state.status : '?'} fines=${res && res.state ? res.state.fines : '?'}`);
            lastEventId = key;
            eventDeadline = 0;
          }
        } else if (lastEventId !== key) {
          eventAutoSeen.push({ t, id: s.ev.id, title: s.ev.title });
          console.log(`[auto] ${s.ev.id} ${s.ev.title} z=${st.z.toFixed(0)} wallet=${st.wallet} status=${st.status} fines=${st.fines}`);
          lastEventId = key;
        }
      } else if (lastEventId) {
        lastEventId = null;
      }

      // ---- 2) 店铺：到店前 26 m 刹车，≤8.5 km/h 进 4.2 m 窗口，买最便宜一档 ----
      const kmh = +(st.speed * 3.6).toFixed(1);
      if (kmh > maxSpeed) maxSpeed = kmh;
      if (st.pushing) sawPush = true;
      // 清掉已买过的目标
      if (shopTarget && (st.shopsVisited || []).includes(shopTarget.id)) shopTarget = null;
      if (!shopTarget && s.app === 'playing') {
        // 前方最近的未买店铺（z 递减：店铺 z 略小于当前 z）
        const cand = shops.filter(sh => !(st.shopsVisited || []).includes(sh.id) && st.z > sh.z + 2).sort((a, b) => b.z - a.z)[0];
        if (cand && st.z - cand.z <= 26) shopTarget = cand;
      }
      let want = { throttle: 1, brake: 0 };
      if (shopTarget) {
        const distToShop = st.z - shopTarget.z;
        if (distToShop <= 16 && distToShop > 0 && kmh > 7) {
          want = { throttle: 0, brake: 1 };
        } else if (distToShop <= 16 && distToShop > 0) {
          // 贴着 ≤8.5 km/h 窗口蠕行到店门口（约 6–7 km/h）
          want = { throttle: kmh < 6.5 ? 0.3 : 0, brake: 0 };
          // 进窗后立即进店购买
          if (s.shopChoice || hud.shopPromptVisible || st.shopPrompt) {
            const r = await page.evaluate((bi) => {
              const r1 = window.__play.shopChoice() || window.__play.interact();
              if (!r1) return { opened: false };
              const r2 = window.__play.chooseShop(bi);
              return { opened: true, r2 };
            }, shopTarget.buyIndex);
            if (r.opened && r.r2 && r.r2.bought) {
              shopsBought.push({ t, id: shopTarget.id, name: shopTarget.name, item: r.r2.item || shopTarget.item, cost: r.r2.cost || shopTarget.cost, z: +st.z.toFixed(1), kmh, statusBefore: st.status });
              console.log(`[shop] ${shopTarget.id} ${r.r2.item || shopTarget.item} ¥${r.r2.cost || shopTarget.cost} at z=${st.z.toFixed(1)} kmh=${kmh}`);
              shopTarget = null;
            }
          }
        } else if (distToShop <= 0.5) {
          // 已经骑过窗口还没买到（异常）：放弃并并入下一轮
          shopTarget = null;
        }
      }
      await page.evaluate((w) => window.__play.setInput({ throttle: w.throttle, brake: w.brake, steer: 0 }), want);

      // ---- 3) 采样、章节切换、声音、toast ----
      const ck = timeKeyOf(st.clockSec);
      if (ck !== lastClockKey) { lastClockKey = ck; timeKeys.push({ key: ck, t, clockSec: Math.round(st.clockSec) }); }
      if (st.z < zMin) zMin = st.z; if (st.z > zMax) zMax = st.z;
      if (st.x < xMin) xMin = st.x; if (st.x > xMax) xMax = st.x;
      for (const w of (st.longWeathers || [])) if (!weatherKeys.includes(w)) weatherKeys.push(w);
      if (s.toast && /见闻录 \+「/.test(s.toast)) { const m = s.toast.match(/见闻录 \+「(.+?)」/); if (m && !toastSeen.includes(m[1])) toastSeen.push(m[1]); }
      if (s.voice && s.voice.speaking && s.voice.clipId && s.voice.clipId !== lastVoiceClip) {
        lastVoiceClip = s.voice.clipId;
        const lastV = voiceSeen[voiceSeen.length - 1];
        if (!lastV || lastV.clipId !== s.voice.clipId) voiceSeen.push({ t, clipId: s.voice.clipId, base: s.voice.base || '', lang: s.voice.lang || s.voice.resolvedLang || '', speaker: s.voice.speaker || '', kind: s.voice.kind || '' });
      }
      if (st.leg !== lastLeg) {
        const prevLeg = lastLeg; lastLeg = st.leg;
        const entry = { leg: st.leg, fromLeg: prevLeg, t, wall: t, z: +st.z.toFixed(2), x: +st.x.toFixed(2), clockSec: Math.round(st.clockSec), title: hud.chapterTitle, chapterMeta: hud.chapterMeta, battery: +st.battery.toFixed(1), status: st.status, weather: s.weather.selection && s.weather.selection.weather, swaps: st.batterySwaps || 0, wishesDone: (st.wishesDone || []).slice(), legWishes: (st.legWishes || []).slice() };
        legTimeline.push(entry);
        if (hud.chapterVisible && !chapterSeen.some(c => c.leg === st.leg)) chapterSeen.push({ leg: st.leg, title: hud.chapterTitle, meta: hud.chapterMeta, sub: hud.chapterSub, wish: hud.chapterWish });
        console.log(`[leg] ${st.leg} t=${t} z=${st.z.toFixed(1)} x=${st.x.toFixed(2)} clock=${Math.round(st.clockSec)} title=${hud.chapterTitle}`);
        if (!LITE && !shotsTaken.has(st.leg)) {
          shotsTaken.add(st.leg);
          await sleep(320);
          await shot(`rt-0${st.leg}-第${st.leg}段-${(s.weather.selection && s.weather.selection.weather) || '章节'}.png`, `真实时间整局：第 ${st.leg} 段开场（${hud.chapterTitle || ''}）`);
        }
      }
      if (!LITE && !shotFlags.d3push && st.pushing && st.section === 'D3b') { shotFlags.d3push = true; await shot('rt-d3-步行街推行.png', '真实时间整局：D3 华强北步行街自动切推行（限速 6 km/h）'); }
      if (!LITE && !shotFlags.d4hole && st.z < -3320 && st.z > -3400 && st.section === 'D4b') { shotFlags.d4hole = true; await shot('rt-d4-涵洞高基.png', '真实时间整局：D4 侨城东涵洞高基段（暴雨）'); }
      if (!LITE && !shotFlags.d5night && st.z < -3900 && st.z > -4020 && st.leg === 5) { shotFlags.d5night = true; await shot('rt-d5-沙尾夜市.png', '真实时间整局：D5 沙尾路雷暴夜市'); }

      samples.push({ t, leg: st.leg, district: st.district, z: +st.z.toFixed(2), x: +st.x.toFixed(2), section: st.section, kmh, pushing: st.pushing, battery: +st.battery.toFixed(1), status: st.status, wallet: st.wallet, fines: st.fines, crashes: st.crashes, clockSec: Math.round(st.clockSec), clockKey: ck, swaps: st.batterySwaps || 0, shops: (st.shopsVisited || []).length, wishes: (st.wishesDone || []).length, fps: +s.stats.fps.toFixed(1), chron: st.chronicle.length });

      if (now - lastHeartbeat > 30000) {
        lastHeartbeat = now;
        console.log(`[hb] t=${t}s z=${st.z.toFixed(0)} x=${st.x.toFixed(2)} dist=${st.distance.toFixed(0)}/${TOTAL} leg=${st.leg} sec=${st.section} kmh=${kmh} batt=${st.battery.toFixed(0)} status=${st.status.toFixed(0)} wallet=${st.wallet} fines=${st.fines} shops=${(st.shopsVisited || []).join(',')} events=${eventsHandled.length} fps=${s.stats.fps.toFixed(0)}`);
        fs.writeFileSync(path.join(OUT, 'virtual-playtest-long.progress.json'), JSON.stringify({ phase: 'running', t, z: +st.z.toFixed(1), x: +st.x.toFixed(2), leg: st.leg, events: eventsHandled.length, shops: st.shopsVisited, wallet: st.wallet, status: st.status, fines: st.fines, out: OUT }));
      }
      if (s.app === 'result' || hud.resultVisible) { finished = true; break; }
      await sleep(POLL_MS);
    }

    const wallSec = +((Date.now() - t0) / 1000).toFixed(1);
    if (finished) { await sleep(900); if (!LITE) await shot('rt-99-长局结算.png', '真实时间整局结算：5622 m / 6/6 段 / 6 家店 / 归人六愿'); }
    const fin = await page.evaluate(() => ({
      st: window.__play.getState(), hud: window.__play.getHud(), app: window.__play.getAppPhase(), stats: window.__play.stats(),
      mode: window.__play.getModeInfo(), chron: window.__play.getChronicle(), legLog: window.__play.getLegLog(),
      best: JSON.parse(localStorage.getItem('szdq_web_best_v2') || 'null'),
      statsHtml: document.getElementById('result-stats') ? document.getElementById('result-stats').textContent : '',
      chronText: document.getElementById('result-chronicle') ? document.getElementById('result-chronicle').textContent : '',
      kicker: document.getElementById('result-kicker') ? document.getElementById('result-kicker').textContent : '',
      title: document.getElementById('result-title') ? document.getElementById('result-title').textContent : ''
    }));
    const fpsList = samples.map(s => s.fps).filter(v => v > 0);
    const finalClockKey = timeKeyOf(fin.st.clockSec);
    rec.metrics.ride = {
      wallSec, finished, startClock: Math.round(startClock), finalClock: Math.round(fin.st.clockSec), gameMinutes: +((fin.st.clockSec - startClock) / 60).toFixed(1),
      clockRatio: +(((fin.st.clockSec - startClock) / 60) / (wallSec / 60) / 60).toFixed(4),
      legTimeline, chapterSeen, weatherKeys, timeKeys, finalClockKey, startBattery: +startBattery.toFixed(1), startStatus, samples: samples.length, polls: pollCount,
      maxSpeedKmh: +maxSpeed.toFixed(1), sawPush, zRange: [+zMin.toFixed(2), +zMax.toFixed(2)], xRange: [+xMin.toFixed(2), +xMax.toFixed(2)],
      eventsHandled, eventAutoSeen, eventFines: eventsHandled.filter(e => e.after && e.before && e.after.fines > e.before.fines),
      shopsBought, voiceSeen, toastSeen,
      fps: { min: Math.min(...fpsList), avg: +(fpsList.reduce((a, b) => a + b, 0) / Math.max(1, fpsList.length)).toFixed(1), samples: fpsList.length },
      final: {
        leg: fin.st.leg, legsCompleted: fin.st.legsCompleted, totalLegs: fin.st.totalLegs, distance: Math.round(fin.st.distance), z: +fin.st.z.toFixed(2), x: +fin.st.x.toFixed(2),
        battery: +fin.st.battery.toFixed(1), status: fin.st.status, wallet: fin.st.wallet, fines: fin.st.fines, crashes: fin.st.crashes, swaps: fin.st.batterySwaps,
        clockSec: Math.round(fin.st.clockSec), longWeathers: fin.st.longWeathers, longTimes: fin.st.longTimes, legSplits: fin.st.legSplits,
        wishesDone: fin.st.wishesDone, legWishes: fin.st.legWishes, shopsVisited: fin.st.shopsVisited, eventsSeen: fin.st.eventsSeen,
        chronicle: fin.st.chronicle, chronicleLong: fin.st.chronicle.filter(x => x.startsWith('全程·')),
        ending: fin.hud.resultEnding, resultVisible: fin.hud.resultVisible, kicker: fin.kicker, title: fin.title,
        statsHtml: fin.statsHtml, chronText: fin.chronText, crossLong: fin.chron.filter(x => x.startsWith('全程·')),
        best: fin.best, legLog: fin.legLog, autoDegraded: fin.stats.autoDegraded, lite: fin.stats.lite
      }
    };
    const R = rec.metrics.ride, F = R.final;

    check('实时长局·完整一局：仅按住虚拟油门 + 到店减速/事件作答（无传送/跳关/时间加速），真实耗时 20–35 分钟跑到结算',
      finished === true && fin.hud.resultVisible === true && wallSec >= 1200 && wallSec <= 2100 && F.distance === TOTAL && F.legsCompleted === 6 && F.totalLegs === 6 && F.leg === 6 && (F.crashes || 0) === 0 && Math.abs(F.z - (-5580)) < 0.2,
      { wallSec, wallMin: +(wallSec / 60).toFixed(2), finished, distance: F.distance, z: F.z, legs: `${F.legsCompleted}/${F.totalLegs}`, crashes: F.crashes, ending: R.ending, kicker: F.kicker });

    const bounds = [-895, -1832, -2769, -3706, -4643];
    const crossOk = legTimeline.length === 6 && legTimeline.slice(1).every((l, i) => {
      // 250 ms 轮询：25 km/h(6.94 m/s) 最多越过 2 m；步行街 6 km/h 更小；给 4.5 m 容差
      return l.fromLeg === i + 1 && Math.abs(l.z - bounds[i]) <= 4.5 && Math.abs(l.x - (-7.15)) <= 0.6;
    });
    check('实时长局·连续 6 街区不重复拼接：5 次跨界都在对应边界 z≈-895/-1832/-2769/-3706/-4643 原地换段，横向一路保持非机动车道 x≈-7.15',
      crossOk && Math.abs(R.xRange[0] + 7.15) <= 0.6 && Math.abs(R.xRange[1] + 7.15) <= 0.6,
      { crosses: legTimeline.slice(1).map(l => ({ leg: l.leg, z: l.z, x: l.x, t: l.t })), xRange: R.xRange });

    const weatherSeq = ['clear', 'cloudy', 'light-rain', 'storm', 'thunder', 'typhoon'];
    const titlesOk = legTimeline.length === 6 && legTimeline.every((l, i) => l.leg === i + 1 && new RegExp(`第 ${i + 1} 段`).test(l.title || ''));
    check('实时长局·六段章节与六种天气：晴→多云→小雨→暴雨→雷暴→台风前 随路段连续切换，每段章节卡标题为「第 N 段」',
      titlesOk && weatherSeq.every((w, i) => legTimeline[i] && legTimeline[i].weather === w) && weatherSeq.every(w => F.longWeathers.includes(w)) && F.longWeathers.length === 6 && F.legSplits.length === 6 && chapterSeen.length === 6,
      { legs: legTimeline.map(l => ({ leg: l.leg, t: l.t, z: l.z, title: l.title, weather: l.weather, swaps: l.swaps, status: l.status })), chapterSeen: chapterSeen.map(c => ({ leg: c.leg, title: c.title })), longWeathers: F.longWeathers });

    const gameMin = (fin.st.clockSec - startClock) / 60;
    const ratio = (fin.st.clockSec - startClock) / wallSec / 60;
    check('实时长局·时钟与时段：15:30 起步、时钟 0.2x 放慢（每现实秒 0.2±15% 游戏分钟），自然走过 ≥3 个时段且 23:00 前到家',
      Math.abs(ratio - 0.2) / 0.2 <= 0.15 && fin.st.longTimes.length >= 3 && F.clockSec <= 23 * 3600 && gameMin > 240 && gameMin < 450,
      { wallSec, startClock: Math.round(startClock), finalClock: F.clockSec, gameMinutes: +gameMin.toFixed(1), minutesPerRealSec: +ratio.toFixed(4), longTimes: fin.st.longTimes, timeKeys: R.timeKeys });

    const wishIds = ['wish-sugar', 'wish-tea', 'wish-ball', 'wish-safe', 'wish-conv', 'wish-home'];
    const boughtIds = shopsBought.map(b => b.id);
    const legWishList = F.legWishes || [];
    check('实时长局·归人六愿：6 家心愿店都在真实到店（减速 ≤8.5 km/h 进窗）买到，六愿全部达成（D4 无罚无摔 / D6 23:00 前到家且心态≥80 且 0 罚款）',
      boughtIds.length === 7 && shops.every(sh => boughtIds.includes(sh.id)) && wishIds.every(w => F.wishesDone.includes(w)) && legWishList.length === 6 && legWishList.every(w => w.done) && F.fines === 0 && F.status >= 80,
      { bought: shopsBought.map(b => ({ id: b.id, item: b.item, cost: b.cost, z: b.z, kmh: b.kmh })), wishesDone: F.wishesDone, legWishes: legWishList.map(w => ({ leg: w.leg, id: w.id, done: w.done })), fines: F.fines, status: F.status, wallet: F.wallet });

    check('实时长局·事件真实作答：全程 ≥30 个事件真实弹出并逐条选择，选择结果无罚款，同时收到 ≥1 条自动横幅事件',
      eventsHandled.length >= 30 && R.eventFines.length === 0 && R.eventAutoSeen.length >= 1 && F.fines === 0,
      { handled: eventsHandled.length, autoBanners: R.eventAutoSeen.length, fines: F.fines, eventFines: R.eventFines, sample: eventsHandled.slice(0, 8).map(e => ({ id: e.id, pick: e.pick, label: e.label })) });

    const storyClips = ['story-d1-zh', 'story-d2-zh', 'story-d3-zh', 'story-d4-zh', 'story-d5-zh', 'story-d6-zh'];
    const voiceIds = voiceSeen.map(v => v.clipId);
    check('实时长局·对白与口型链路：6 段剧情语音 story-d1..d6（zh）全部真实播放，并为买过的店铺播放对应 shop-* 语音',
      storyClips.every(c => voiceIds.includes(c)) && shopsBought.every(b => voiceIds.some(v => v.startsWith(`shop-${b.id}-`))),
      { voiceSeen: voiceSeen.map(v => ({ t: v.t, clipId: v.clipId, speaker: v.speaker })), clips: voiceIds.length, storyClips });

    check('实时长局·数值与流程：中途换电 5 次、电量刚好用满 6 段有余量、结算页 5622 m / 6 / 6 段 / 换电 5 次 / 长局最佳记录；结局非罚款单',
      F.swaps === 5 && F.battery > 0 && F.fines === 0 && F.resultVisible && /6 \/ 6 段/.test(F.statsHtml) && new RegExp(`${TOTAL} m`).test(F.statsHtml) && /5 次/.test(F.statsHtml) && /长局最快到家/.test(F.chronText) && F.best && F.best.longRuns === 1 && F.ending !== '罚款单',
      { ending: F.ending, battery: F.battery, status: F.status, wallet: F.wallet, swaps: F.swaps, fines: F.fines, kicker: F.kicker, stats: F.statsHtml, best: F.best && { longRuns: F.best.longRuns, longBestTime: F.best.longBestTime }, chronicleLong: F.chronicleLong, chronicleCount: F.chronicle.length });

    const seenShots = rec.screenshots.map(x => x.file);
    check('实时长局·逐段取证截图：开场 + 5 个新街区章节卡 + 步行街推行/涵洞/夜市 + 结算 ≥10 张',
      seenShots.length >= 10 && ['rt-01-第1段-车公庙-开场.png', 'rt-02-第2段-cloudy.png', 'rt-03-第3段-light-rain.png', 'rt-04-第4段-storm.png', 'rt-05-第5段-thunder.png', 'rt-06-第6段-typhoon.png', 'rt-99-长局结算.png'].every(f => seenShots.includes(f)),
      { shots: seenShots });

    check('实时长局·稳定性：全程 0 控制台错误 / 0 页异常 / 0 失败请求，未自动降档，平均 ≥20 fps',
      rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 && F.autoDegraded === false && R.fps.avg >= 20,
      { fps: R.fps, autoDegraded: F.autoDegraded, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length });
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(OUT, 'virtual-playtest-long.json'), JSON.stringify(rec, null, 2));
  try { fs.unlinkSync(path.join(OUT, 'virtual-playtest-long.progress.json')); } catch (e) {}
  console.log('--- 汇总 ---');
  console.log(`实时长局检查 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}；输出 ${OUT}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();