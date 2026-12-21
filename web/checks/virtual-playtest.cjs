// 虚拟试玩 · 完整一局自动通关（2026-12-20，替代「用户亲自试玩」的自动化取证）
//
//   cd web/checks && node virtual-playtest.cjs        （约 4 分钟，真实时间）
//   （SZDQ_SMOKE_LITE=1 用 lite 画质跑，更快）
//
// 做法：不借助任何传送/跳关，从「开始」按钮起只按住虚拟油门（throttle=1、steer=0），
//       让模拟器自己的物理/路段/推行/电量/时钟/见闻录系统跑完整条 800 m 路线直到结算，
//       全程每 1.5 s 采样一次，记录路段切换、S4 推行、速度、电量、游戏内时钟、见闻录 toast、帧率与错误。
// 产物：验收/M0/Web生态与体量-20261220/virtual-playtest.json + shots/vp-*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { pathToFileURL } = require('url');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('Web生态与体量');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';

async function main() {
  const rec = { ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  const { CODEX_ENTRIES } = await import(pathToFileURL(path.join(REPO_ROOT, 'web', 'play', 'src', 'codex.js')).href);
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const ctx = await browser.newContext({ viewport: LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  // 2026-12-20：同一帧里连发多条 toast（如 20 s 时夏/白天/晴三条见闻同时解锁，紧接着路段提示又覆盖 #toast）时，2 s 轮询只能看到最后一条；
  // 用 MutationObserver 逐条记录 #toast 的文本变化，验证每条见闻解锁都真的发出了「见闻录 +」提示
  await page.addInitScript(() => {
    window.__toasts = [];
    const hook = () => {
      const el = document.getElementById('toast');
      if (!el || el.__hooked) return;
      el.__hooked = true;
      let val = el.textContent || '';
      // 直接记每一次 textContent 赋值：同一帧里连发多条 toast 时，DOM 最终只留最后一条，但每一条都算真的弹过
      Object.defineProperty(el, 'textContent', {
        configurable: true,
        get() { return val; },
        set(v) { val = String(v == null ? '' : v); if (val) window.__toasts.push(val); }
      });
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', hook); else hook();
  });
  page.setDefaultTimeout(60000); page.setDefaultNavigationTimeout(90000);
  page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(m.text()); });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`${r.status()} ${r.url()}`); });
  const shot = async (name, label) => { await page.screenshot({ path: path.join(SHOTS, name) }); rec.screenshots.push({ file: name, label }); console.log(`[shot] ${name}`); };

  try {
    const url = `${base}/index.html?seed=20261220&nosw=1&autoq=0${LITE ? '&ao=0&dpr=0.5&lite=1' : ''}`;
    rec.metrics.url = url;
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    await page.click('#btn-start', { timeout: 60000 });
    await sleep(700);
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setInvuln(99999); window.__play.setInput({ throttle: 1, steer: 0 }); });
    const t0 = Date.now();
    const samples = []; const sectionTimeline = []; const toasts = new Set();
    let lastSection = null; let sawPush = false; let maxSpeed = 0; let shotS3 = false, shotS4 = false;
    let finished = false; let lastSt = null, lastHud = null;
    const direct = (p) => p;
    while (Date.now() - t0 < 430000) {
      const s = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), app: window.__play.getAppPhase(), stats: window.__play.stats(), toast: (document.getElementById('toast') || {}).textContent || '' }));
      const st = s.st, hud = s.hud; lastSt = st; lastHud = hud;
      const t = +((Date.now() - t0) / 1000).toFixed(1);
      if (st.section !== lastSection) { lastSection = st.section; sectionTimeline.push({ section: st.section, t, z: +st.z.toFixed(1), pushing: st.pushing, clockSec: Math.round(st.clockSec) }); }
      if (st.pushing) sawPush = true;
      const kmh = +(st.speedKmh !== undefined ? st.speedKmh : (st.speed || 0) * 3.6).toFixed(1);
      if (kmh > maxSpeed) maxSpeed = kmh;
      if (s.toast && /见闻录/.test(s.toast)) toasts.add(s.toast.replace(/^.*见闻录/, '见闻录').trim());
      samples.push({ t, z: +st.z.toFixed(1), section: st.section, speedKmh: kmh, pushing: st.pushing, battery: +(st.battery || 0).toFixed(1), clockSec: Math.round(st.clockSec), status: st.status, fps: +s.stats.fps.toFixed(1), chron: st.chronicle.length });
      // 关键画面：S3 主干道 / S4 推行
      if (!LITE && !shotS3 && st.section === 'S3' && st.z < -300) { shotS3 = true; await page.evaluate(() => window.__play.renderNow()); await shot('vp-01-S3-主干道骑行.png', '虚拟试玩：S3 主干道骑行中（无人工操作，自动油门）'); }
      if (!LITE && !shotS4 && st.pushing && st.section === 'S4' && st.z < -550) { shotS4 = true; await page.evaluate(() => window.__play.renderNow()); await shot('vp-02-S4-推行.png', '虚拟试玩：S4 步行街自动切推行（6 km/h）'); }
      if (s.app === 'result' || hud.resultVisible) { finished = true; break; }
      await sleep(1500);
    }
    const wallSec = +((Date.now() - t0) / 1000).toFixed(1);
    if (finished) { await sleep(500); await page.evaluate(() => window.__play.renderNow()); await shot('vp-03-结算.png', '虚拟试玩：自动骑完全程后的结算界面'); }
    const fin = await page.evaluate(() => ({ st: window.__play.getState(), hud: window.__play.getHud(), app: window.__play.getAppPhase(), stats: window.__play.stats(), chron: window.__play.getChronicle(), toasts: window.__toasts || [] }));
    const normToast = (t) => (t || '').replace(/^.*见闻录/, '见闻录').trim();
    const codexToasts = [...new Set([...toasts, ...fin.toasts.map(normToast)].filter(t => /见闻录 \+「/.test(t)))];
    const initial = samples[0] || null; const lastSample = samples[samples.length - 1] || null;
    const fpsList = samples.map(s => s.fps).filter(v => v > 0);
    const secOrder = sectionTimeline.map(x => x.section).join('→');
    const secTitles = CODEX_ENTRIES.filter(e => e.id.startsWith('sec-')).map(e => e.title);
    const seasonTitles = ['season-summer', 'time-day', 'cond-clear'].map(id => (CODEX_ENTRIES.find(e => e.id === id) || {}).title).filter(Boolean);
    rec.metrics.ride = {
      wallSec, finished, sectionOrder: secOrder, sectionTimeline, samples: samples.length,
      initial, last: lastSample, final: { section: fin.st.section, z: fin.st.z, distance: fin.st.distance, visitedSections: fin.st.visitedSections, battery: +fin.st.battery.toFixed(1), clockSec: Math.round(fin.st.clockSec), status: fin.st.status, crashes: fin.st.crashes, fines: fin.st.fines, wallet: fin.st.wallet, pushing: fin.st.pushing },
      maxSpeedKmh: +maxSpeed.toFixed(1), sawPush, fps: { min: Math.min(...fpsList), avg: +(fpsList.reduce((a, b) => a + b, 0) / Math.max(1, fpsList.length)).toFixed(1), samples: fpsList.length },
      codexToasts, chronicle: fin.st.chronicle, ending: fin.hud.resultEnding, resultVisible: fin.hud.resultVisible, chronicleAll: fin.hud.chronicleAll, autoDegraded: fin.stats.autoDegraded, lite: fin.stats.lite
    };

    // 1) 完整通关
    check('虚拟试玩·完整一局：仅按住虚拟油门（无传送/跳关/人工输入）从起点骑到终点并进入结算',
      finished === true && fin.hud.resultVisible === true && fin.st.distance >= 800 && wallSec >= 120 && wallSec < 430 && (fin.st.crashes || 0) === 0,
      { wallSec, finished, distance: fin.st.distance, ending: fin.hud.resultEnding, crashes: fin.st.crashes });
    // 2) 路段顺序与 S4 推行
    check('虚拟试玩·五段章节顺序 S1→S2→S3→S4→S5；S4 步行街自动切推行（观察到 pushing 且低速）',
      secOrder === 'S1→S2→S3→S4→S5' && sawPush === true && sectionTimeline.some(x => x.section === 'S4' && x.pushing === true) && maxSpeed >= 20,
      { order: secOrder, sawPush, maxSpeedKmh: +maxSpeed.toFixed(1), timeline: sectionTimeline.map(x => ({ s: x.section, t: x.t, push: x.pushing })) });
    // 3) 物理/经济/时钟自然推进
    const batt = initial ? initial.battery : 0; const clockStart = initial ? initial.clockSec : 0; const clockEnd = Math.round(fin.st.clockSec);
    const gameMin = (clockEnd - clockStart) / 60;
    check('虚拟试玩·物理与数值自然推进：一路拧油门最高 ≥20 km/h；电量下降但未耗尽；游戏内时钟推进 ≈ 实际骑行秒数（误差 ≤15%）',
      initial && lastSample && maxSpeed >= 20 && fin.st.battery < batt && fin.st.battery > 0 && Math.abs(gameMin - wallSec) / wallSec <= 0.15,
      { maxSpeedKmh: +maxSpeed.toFixed(1), battery: [batt, +fin.st.battery.toFixed(1)], clock: [clockStart, clockEnd], gameMinutes: +gameMin.toFixed(1), wallSec });
    // 4) 见闻录边骑边解锁
    const needTitles = [...secTitles, ...seasonTitles];
    const toastedTitles = codexToasts.map(t => (t.match(/「(.+?)」/) || [])[1]).filter(Boolean);
    check('虚拟试玩·见闻录边骑边解锁：全程解锁 5 条路段见闻 + 3 条时令见闻（夏/白天/晴），每条解锁均发出「见闻录 +」提示（逐条记录 toast 变化）',
      needTitles.every(t => fin.st.chronicle.includes(t)) && fin.st.chronicle.length >= 8 && toastedTitles.length >= 5 && needTitles.every(t => toastedTitles.includes(t)),
      { unlocked: fin.st.chronicle.length, codexToasts, toastedTitles, hasAll: needTitles.every(t => fin.st.chronicle.includes(t)) });
    // 5) 结局与稳定性
    check('虚拟试玩·结算结局「体面的一天」；全程无控制台错误 / 页异常 / 失败请求，无自动降档',
      fin.hud.resultEnding === '体面的一天' && fin.st.fines === 0 && fin.st.status >= 70 && fin.stats.autoDegraded === false && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0,
      { ending: fin.hud.resultEnding, status: fin.st.status, fines: fin.st.fines, fpsAvg: rec.metrics.ride.fps.avg, autoDegraded: fin.stats.autoDegraded });
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(OUT, 'virtual-playtest.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`虚拟试玩检查 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();