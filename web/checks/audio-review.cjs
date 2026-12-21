// Web 成品线音频运行时回归（经典线 web/play/index.html + 真实地图城市线 web/play/city.html）
//
//   node web/checks/audio-review.cjs
// 产物：验收/M0/回归-<时间>/Web声音补强/audio-review.json（默认独立目录，不覆盖历史证据）
// 说明：无头浏览器 + 自动播放放行参数，跑真实 WebAudio 运行时（解码头、配乐五层、总线守卫、事件 cue、城市线五层接入）。
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT_DIR = evidenceDir('Web声音补强');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const EXTRA_ARGS = (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean);
const LAUNCH_ARGS = ['--autoplay-policy=no-user-gesture-required', ...EXTRA_ARGS];
const VIEW = { width: 960, height: 540 };

async function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: LAUNCH_ARGS });
  const rec = {
    ranAt: new Date().toISOString(), checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], metrics: {}
  };
  function attach(page, tag) {
    page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(`[${tag}] ${m.text()}`); });
    page.on('pageerror', e => rec.pageErrors.push(`[${tag}] ${e.message}`));
    page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`[${tag}] ${r.status()} ${r.url()}`); });
  }
  function check(name, ok, detail) {
    rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail });
    console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`);
  }
  async function waitAssets(page) {
    try {
      await page.waitForFunction(() => {
        const a = window.__play && window.__play.audioState && window.__play.audioState();
        return a && a.assetsTotal > 0 && (a.assetsReady || a.assetsLoaded >= a.assetsTotal);
      }, null, { timeout: 120000 });
    } catch (e) {}
    return await page.evaluate(() => window.__play.audioState());
  }

  // ================= 经典线 =================
  const page = await browser.newPage({ viewport: VIEW });
  page.setDefaultTimeout(30000);
  attach(page, 'classic');
  try {
    await page.goto(`${base}/index.html?weather=night-rain&seed=12345&nosw=1&ao=0&dpr=0.5&lite=1`, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });
    const menu0 = await page.evaluate(() => window.__play.audioState());
    rec.metrics.classicMenu = { phase: menu0.phase, layers: menu0.layers, guard: menu0.guard, assetsTotal: menu0.assetsTotal };
    check('classic: 菜单相位配乐权重（main>0 且 lead>0，无张力）', menu0.phase === 'menu' && menu0.layers.main > 0.4 && menu0.layers.lead > 0 && menu0.layers.tension === 0, menu0.layers);
    check('classic: 运行时主总线守卫已配置（P5.1 口径：Threshold −6 / Ratio 2.5 / Ceiling −1 dBFS）',
      menu0.guard.thresholdDb === -6 && menu0.guard.ratio === 2.5 && menu0.guard.ceiling <= 0.90 && menu0.guard.ceiling >= 0.85 && menu0.guard.masterLevel === 0.91, menu0.guard);

    await page.click('#btn-start', { timeout: 30000 });
    await sleep(1200);
    let a = await waitAssets(page);
    rec.metrics.classicAssets = { total: a.assetsTotal, loaded: a.assetsLoaded, failed: a.assetsFailed, buffers: a.bufferCount, contextState: a.contextState, layerSources: a.layerSources };
    check('classic: 全部 Ogg Opus 资产解码成功（82 项：含 musicLead 动机轨，失败 0）',
      a.assetsTotal >= 82 && a.assetsLoaded === a.assetsTotal && a.assetsFailed === 0 && a.bufferCount === a.assetsTotal && a.fallbackMusic === false, rec.metrics.classicAssets);
    check('classic: 配乐五层音源在同一锚点起播（main/tension/rhythm/release/lead）',
      ['musicMain', 'musicTension', 'musicRhythm', 'musicRelease', 'musicLead'].every(k => (a.layerSources || []).includes(k)) && a.contextState === 'running', { layerSources: a.layerSources, contextState: a.contextState });

    // 路段分层：S1 → S3 → S4 → S5
    async function audioAtZ(z) {
      await page.evaluate((zz) => window.__play.teleport(zz, -7.0), z);
      await sleep(450);
      const s = await page.evaluate(() => { const x = window.__play.audioState(); return { section: x.section, layers: x.layers, amb: x.amb }; });
      return s;
    }
    const l1 = await audioAtZ(-50), l3 = await audioAtZ(-300), l4 = await audioAtZ(-600), l5 = await audioAtZ(-700);
    rec.metrics.classicLayers = { S1: l1.layers, S3: l3.layers, S4: l4.layers, S5: l5.layers };
    check('classic: 动态配乐随路段切换且五层权重随路段变化（S4 节奏升、S5 释放层升、lead 全程存在）',
      l1.section === 'S1' && l3.section === 'S3' && l4.section === 'S4' && l5.section === 'S5' &&
      l4.layers.rhythm > l1.layers.rhythm + 0.25 && l4.layers.rhythm > l3.layers.rhythm + 0.08 &&
      l5.layers.release > l3.layers.release + 0.35 && l5.layers.release > l5.layers.main &&
      [l1, l3, l4, l5].every(x => x.layers.lead > 0), rec.metrics.classicLayers);

    // 电机连续合成跟随速度
    await page.evaluate(() => { window.__play.teleport(-300, -7.0); window.__play.setSpeed(0); });
    await sleep(300);
    await page.evaluate(() => window.__play.setSpeed(10));
    await sleep(350);
    const m1 = (await page.evaluate(() => window.__play.audioState())).motor;
    await page.evaluate(() => window.__play.setSpeed(20));
    await sleep(350);
    const m2 = (await page.evaluate(() => window.__play.audioState())).motor;
    rec.metrics.classicMotor = { m1, m2 };
    check('classic: 电机连续合成随速度变化（10→20 km/h 频率约翻倍，6 阶啸叫）',
      m1.hz > 45 && m1.hz < 58 && m2.hz > 95 && m2.hz < 108 && Math.abs(m2.hz / Math.max(0.001, m1.hz) - 2) < 0.12 && Math.abs(m2.whineHz - m2.hz * 6) < 0.6 && m2.active === true, { hz10: m1.hz, hz20: m2.hz, whineHz: m2.whineHz, mode: m2.mode });

    // 喇叭（墙钟冷却不阻塞首次）
    await page.evaluate(() => { window.__play.teleport(-50, -7.0); window.__play.setSpeed(0); });
    await sleep(250);
    const beforeHorn = await page.evaluate(() => window.__play.audioState());
    await page.keyboard.press('f');
    await sleep(280);
    const afterHorn = await page.evaluate(() => window.__play.audioState());
    check('classic: 新国标喇叭采样 vehHorn 触发', afterHorn.lastSfx === 'vehHorn' && afterHorn.sfxCount > beforeHorn.sfxCount, { lastSfx: afterHorn.lastSfx });

    // 事件 cue + 张力层 + 结果音
    await page.evaluate(() => { window.__play.teleport(-48, -7.0); window.__play.setHeading(0); window.__play.setSpeed(0); window.__play.setAutoEvents(false); });
    await page.evaluate(() => window.__play.triggerEvent('T03'));
    await sleep(500);
    const evA = await page.evaluate(() => { const x = window.__play.audioState(); return { lastCueId: x.lastCueId, activeEventId: x.activeEventId, layers: x.layers, recent: (x.recentSfx || []).map(y => y.name) }; });
    check('classic: 事件 cue 触发（T03 → evT03Headon）且张力层抬升、主旋律让位',
      evA.lastCueId === 'T03' && evA.recent.includes('evT03Headon') && evA.activeEventId === 'T03' && evA.layers.tension >= 0.5 && evA.layers.lead > 0, evA);
    await page.evaluate(() => window.__play.choose(0));
    await sleep(400);
    const evB = await page.evaluate(() => ({ extra: (() => { const x = window.__play.audioState(); return { lastOutcome: x.lastOutcome, lastSfx: x.lastSfx, recent: (x.recentSfx || []).map(y => y.name).slice(-5) }; })() }));
    check('classic: 选择结果触发 outcome 音效并记录', !!evB.extra.lastOutcome && evB.extra.lastOutcome.eventId === 'T03' && (!!evB.extra.lastOutcome.sfx || evB.extra.lastOutcome.skipped === false), evB.extra);
    await page.evaluate(() => window.__play.setCamera('chase'));

    // 暂停 duck（0.28）与恢复
    const prePause = await page.evaluate(() => window.__play.audioState());
    await page.evaluate(() => window.__play.pause());
    await sleep(350);
    const inPause = await page.evaluate(() => window.__play.audioState());
    await page.evaluate(() => window.__play.resume());
    await sleep(350);
    const postPause = await page.evaluate(() => window.__play.audioState());
    rec.metrics.classicPause = { pre: prePause.layers.main, paused: inPause.layers.main, post: postPause.layers.main, pausedFlag: inPause.paused };
    check('classic: 暂停配乐 duck（main×0.28）且恢复', inPause.paused === true && Math.abs(inPause.layers.main / Math.max(0.001, prePause.layers.main) - 0.28) < 0.06 && postPause.paused === false && Math.abs(postPause.layers.main - prePause.layers.main) < 0.02, rec.metrics.classicPause);

    // 静音 / 配乐开关
    await page.keyboard.press('m');
    await sleep(300);
    const muted = await page.evaluate(() => window.__play.audioState());
    await page.keyboard.press('m');
    await sleep(250);
    const musicOff = await page.evaluate(() => window.__play.musicToggle());
    await sleep(250);
    const mo = await page.evaluate(() => window.__play.audioState());
    await page.evaluate(() => window.__play.musicToggle());
    check('classic: M 键静音/恢复 + 配乐开关（muted 翻转、musicOn=false）',
      muted.muted === true && mo.musicOn === false && musicOff === false, { muted: muted.muted, musicOn: mo.musicOn });

    // 强制结算（结果相位：释放层主导 + 主旋律）
    await page.evaluate(() => window.__play.finish());
    await sleep(600);
    const resA = await page.evaluate(() => window.__play.audioState());
    check('classic: 结算相位配乐（release 主导 + lead>0）', resA.phase === 'result' && resA.layers.release >= 0.8 && resA.layers.lead > 0, { phase: resA.phase, layers: resA.layers });
  } catch (e) {
    check('classic: 运行时异常中断', false, String(e && e.stack || e));
  } finally {
    await page.close();
  }

  // ================= 城市线 =================
  const cp = await browser.newPage({ viewport: VIEW });
  cp.setDefaultTimeout(30000);
  attach(cp, 'city');
  try {
    await cp.goto(`${base}/city.html?nosw=1&lite=1&dpr=0.75`, { waitUntil: 'load', timeout: 120000 });
    await cp.waitForFunction(() => window.__city && (window.__city.ready === true || window.__city.error), null, { timeout: 180000 });
    const c0 = await cp.evaluate(() => ({ st: window.__city.getState(), a: window.__city.audioState ? window.__city.audioState() : null, muteBtn: !!document.getElementById('btn-mute'), musicBtn: !!document.getElementById('btn-music') }));
    check('city: 城市线接入共享音频引擎（audioState 可用 + 声音/配乐按钮存在）', !!c0.a && c0.muteBtn && c0.musicBtn && c0.a.phase === 'menu', { phase: c0.a && c0.a.phase, muteBtn: c0.muteBtn, musicBtn: c0.musicBtn });

    await cp.click('#btn-start', { timeout: 30000 });
    await cp.waitForFunction(() => window.__city.getState().phase === 'playing', null, { timeout: 30000 });
    await sleep(800);
    await cp.evaluate(() => window.__city.audioStart());
    let ca = await cp.evaluate(() => window.__city.audioState());
    try {
      await cp.waitForFunction(() => { const x = window.__city.audioState(); return x.assetsTotal > 0 && x.assetsReady; }, null, { timeout: 120000 });
      ca = await cp.evaluate(() => window.__city.audioState());
    } catch (e) {}
    rec.metrics.cityAssets = { total: ca.assetsTotal, loaded: ca.assetsLoaded, failed: ca.assetsFailed, buffers: ca.bufferCount, contextState: ca.contextState, layerSources: ca.layerSources };
    check('city: 五层音频（电机/环境/配乐/事件/UI）资产解码完整（82 项，失败 0，五层音源就位）',
      ca.assetsTotal >= 82 && ca.assetsLoaded === ca.assetsTotal && ca.assetsFailed === 0 && ca.bufferCount === ca.assetsTotal &&
      ['musicMain', 'musicTension', 'musicRhythm', 'musicRelease', 'musicLead'].every(k => (ca.layerSources || []).includes(k)), rec.metrics.cityAssets);

    // 行驶 → 电机音频激活
    await cp.evaluate(() => { window.__city.setInput({ throttle: 1 }); });
    await sleep(1400);
    const runA = await cp.evaluate(() => { const a = window.__city.audioState(); const s = window.__city.getState(); return { speedKmh: s.speedKmh, motor: a.motor, layers: a.layers, mood: a.mood, section: a.section }; });
    rec.metrics.cityRide = runA;
    check('city: 骑行时电机连续合成激活并随速度出声', runA.speedKmh > 3 && runA.motor.active === true && runA.motor.gain > 0.01 && runA.motor.hz > 20, runA);
    await cp.evaluate(() => { window.__city.setInput({ throttle: 0 }); window.__city.setSpeed && window.__city.setSpeed(0); });

    // 时段 mood 与分区权重
    async function cityAt(s, time) {
      await cp.evaluate(([ss, tt]) => { window.__city.setTime(tt); window.__city.teleport(ss); }, [s, time]);
      await sleep(450);
      return await cp.evaluate(() => { const a = window.__city.audioState(); const s = window.__city.getState(); return { section: a.section, mood: a.mood, layers: a.layers, amb: a.amb, time: s.time }; });
    }
    const day = await cityAt(800, 'day');
    const dusk = await cityAt(3000, 'dusk');
    const night = await cityAt(6800, 'night');
    const rain = await cityAt(5200, 'rain');
    rec.metrics.cityMoods = { day, dusk, night, rain };
    check('city: 四时段 mood 驱动配乐权重（day 节奏高 / dusk 抬 release / night 降节奏抬 release / rain 联动 tension）',
      day.mood === 'day' && day.section === 'S1' && day.layers.rhythm > 0.3 && Math.abs(day.layers.release - 0.10) < 0.02 &&
      dusk.mood === 'dusk' && dusk.section === 'S2' && Math.abs(dusk.layers.release - 0.25) < 0.02 && Math.abs(dusk.layers.lead - 0.20) < 0.02 &&
      night.mood === 'night' && night.section === 'S5' && night.layers.release >= 0.39 && night.layers.release <= 0.56 && Math.abs(night.layers.rhythm - 0.10) < 0.02 &&
      rain.mood === 'rain' && rain.section === 'S4' && Math.abs(rain.layers.tension - 0.10) < 0.02 && Math.abs(rain.layers.main - 0.60) < 0.02,
      { day: day.layers, dusk: dusk.layers, night: night.layers, rain: rain.layers });
    check('city: 雨夜环境层联动（rainAmount≈0.95，暴雨组 0.65×0.95^1.1×0.62≈0.38 + 雨噪）', rain.amb.rainAmount > 0.9 && (rain.amb.weights.ambHeavyRain || 0) > 0.3 && (rain.amb.weights.bedCity || 0) > 0.2, rain.amb);

    // 喇叭（替换旧自建 AudioContext 392/494Hz 方波）
    await cp.evaluate(() => window.__city.setTime('day'));
    await sleep(250);
    const hb = await cp.evaluate(() => ({ horn: window.__city.getInteractions().hornCount, sfx: window.__city.audioState().sfxCount }));
    await cp.evaluate(() => window.__city.horn());
    await sleep(260);
    const ha = await cp.evaluate(() => { const a = window.__city.audioState(); return { horn: window.__city.getInteractions().hornCount, lastSfx: a.lastSfx, sfxCount: a.sfxCount, recent: (a.recentSfx || []).map(x => x.name).slice(-4) }; });
    rec.metrics.cityHorn = { before: hb, after: ha };
    check('city: 城市线鸣笛接入共享引擎（hornCount+1 且 vehHorn 出队）', ha.horn === hb.horn + 1 && ha.lastSfx === 'vehHorn' && ha.sfxCount > hb.sfx, rec.metrics.cityHorn);

    // UI 音效钩子（拍照模式切换 → uiClick）
    const s0 = await cp.evaluate(() => window.__city.audioState().sfxCount);
    await cp.evaluate(() => window.__city.togglePhoto());
    await sleep(250);
    const s1 = await cp.evaluate(() => { const a = window.__city.audioState(); return { sfx: a.sfxCount, lastSfx: a.lastSfx }; });
    await cp.evaluate(() => window.__city.togglePhoto());
    check('city: 拍照模式切换触发 UI 音效', s1.sfx > s0 && s1.lastSfx === 'uiClick', { before: s0, after: s1 });
    await sleep(500);

    // 暂停 duck 与恢复
    const cpPreS = await cp.evaluate(() => { const a = window.__city.audioState(); return { main: a.layers.main, photo: a.photo, paused: a.paused }; });
    const cpPre = cpPreS.main;
    await cp.evaluate(() => window.__city.pause());
    await sleep(350);
    const cpP = await cp.evaluate(() => { const a = window.__city.audioState(); return { paused: a.paused, main: a.layers.main }; });
    await cp.evaluate(() => window.__city.resume());
    await sleep(350);
    const cpPost = await cp.evaluate(() => window.__city.audioState().layers.main);
    check('city: 暂停配乐 duck 0.28 且恢复', cpP.paused === true && Math.abs(cpP.main / Math.max(0.001, cpPre) - 0.28) < 0.06 && Math.abs(cpPost - cpPre) < 0.03, { pre: cpPre, paused: cpP.main, post: cpPost });

    // 静音 / 配乐按钮文本与状态
    await cp.click('#btn-mute');
    await sleep(250);
    const mOff = await cp.evaluate(() => ({ a: window.__city.audioState(), txt: document.getElementById('btn-mute').textContent, audioOn: window.__city.getState().audioOn }));
    await cp.click('#btn-mute');
    await sleep(200);
    await cp.click('#btn-music');
    await sleep(250);
    const musOff = await cp.evaluate(() => ({ on: window.__city.audioState().musicOn, txt: document.getElementById('btn-music').textContent, layers: window.__city.audioState().layers }));
    await cp.click('#btn-music');
    await sleep(200);
    const musOn = await cp.evaluate(() => ({ on: window.__city.audioState().musicOn, txt: document.getElementById('btn-music').textContent }));
    rec.metrics.cityToggles = { mute: mOff, musicOff: musOff, musicOn: musOn };
    check('city: 声音/配乐按钮状态与文案同步（静音→audioOn=false；配乐关→musicOn=false、文案「配乐：关」→ 恢复「配乐：开」）',
      mOff.a.muted === true && mOff.audioOn === false && mOff.txt.includes('关') && musOff.on === false && musOff.txt.includes('关') && musOn.on === true && musOn.txt.includes('开'), rec.metrics.cityToggles);

    // 结算：result 相位 + 评级 sting
    await cp.evaluate(() => window.__city.finish());
    await sleep(700);
    const fin = await cp.evaluate(() => { const a = window.__city.audioState(); const s = window.__city.getState(); const r = window.__city.getResult(); return { phase: s.phase, aPhase: a.phase, layers: a.layers, lastSting: a.lastSting, rating: r && r.rating }; });
    rec.metrics.cityFinish = fin;
    check('city: 结算相位配乐（result：release 主导）+ 评级提示音写入 lastSting',
      fin.phase === 'finished' && fin.aPhase === 'result' && fin.layers.release >= 0.8 && !!fin.lastSting, fin);
  } catch (e) {
    check('city: 运行时异常中断', false, String(e && e.stack || e));
  } finally {
    await cp.close();
  }

  await browser.close();
  server.close();
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length };
  fs.writeFileSync(path.join(OUT_DIR, 'audio-review.json'), JSON.stringify(rec, null, 2) + '\n');
  console.log(`\nSUMMARY ${rec.summary.passed}/${rec.summary.total} passed, consoleErrors=${rec.consoleErrors.length}, pageErrors=${rec.pageErrors.length}, failedResponses=${rec.failedResponses.length}`);
  if (rec.consoleErrors.length) console.log('consoleErrors:', rec.consoleErrors.slice(0, 5));
  if (rec.pageErrors.length) console.log('pageErrors:', rec.pageErrors.slice(0, 5));
  if (rec.failedResponses.length) console.log('failedResponses:', rec.failedResponses.slice(0, 5));
  process.exit(rec.summary.failed ? 1 : 0);
}
main().catch(e => { console.error(e); process.exit(2); });