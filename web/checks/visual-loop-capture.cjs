// GTA6 参考视觉迭代——固定机位截图 + 轻量基线采样（仅城市模式 city.html）
// 用法：node web/checks/visual-loop-capture.cjs <tag> [outRoot]
// 默认产物：.box-agent-scratch/visual-loop/shots-<tag>/{01..06}.png + result.json
// 机位固定：6 个固定机位（含骑行中 / 车流行人动画中 / 拍照环绕旋转中）
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const TAG = process.argv[2] || 'r0';
const OUT_ROOT = process.argv[3] || path.join(REPO_ROOT, '.box-agent-scratch', 'visual-loop');
const OUT_DIR = path.join(OUT_ROOT, 'shots-' + TAG);
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_VIS_LITE === '1';
const VIEW = LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 };

const SHOTS = [
  { id: '01-chase-dusk-s93', time: 'dusk', s: 93, mode: 'chase', throttle: 1, wait: 1500, label: '黄昏主干道 · 追尾骑行中（车流/行人动画）' },
  { id: '02-street-dusk-s2600', time: 'dusk', s: 2600, cam: { ox: 3.8, oy: 1.55, oz: -1.2, lx: -1.8, ly: 2.6, lz: 26 }, wait: 900, label: '黄昏街景 · 路侧低机位看街道纵深' },
  { id: '03-chase-rain-s300', time: 'rain', s: 300, mode: 'chase', throttle: 1, wait: 1500, label: '雨夜 · 追尾骑行中（雨丝/湿路反射）' },
  { id: '04-neon-night-s1450', time: 'night', s: 1432, cam: { ox: 2.9, oy: 1.65, oz: -3.5, lx: -1.6, ly: 2.2, lz: 18 }, wait: 900, label: '入夜沿街店铺 · 人行道侧低机位（主角 + 底商）' },
  { id: '05-photo-orbit-night-s650', time: 'night', s: 650, photoOrbit: [85, -18], photoRotate: true, wait: 700, label: '入夜 · 拍照模式环绕旋转中（旋转中的帧）' },
  { id: '06-far-day-s5050', time: 'day', s: 5050, mode: 'far', throttle: 1, wait: 1500, label: '白天 · 远景骑行中（建筑体量与街道尺度）' },
  { id: '07-neon-sign-night-s650', time: 'night', s: 648, cam: { ox: -4.3, oy: 1.75, oz: -8.2, lx: 4.6, ly: 2.9, lz: 12 }, wait: 900, label: '入夜 · 店招霓虹与湿路倒影（路心机位）' }
];

async function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const url = `http://127.0.0.1:${port}/web/play/city.html?nosw=1${LITE ? '&lite=1&dpr=0.75' : ''}`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true });
  const rec = { tag: TAG, ranAt: new Date().toISOString(), url, lite: LITE, shots: [], perf: {}, consoleErrors: [], pageErrors: [], failedResponses: [] };
  const page = await browser.newPage({ viewport: VIEW });
  page.setDefaultTimeout(45000);
  page.setDefaultNavigationTimeout(90000);
  page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(m.text()); });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`${r.status()} ${r.url()}`); });
  try {
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__city && (window.__city.ready === true || window.__city.error), null, { timeout: 120000 });
    const boot = await page.evaluate(() => ({ ready: window.__city.ready, error: window.__city.error || null, stats: window.__city.stats() }));
    if (!boot.ready) throw new Error('city load failed: ' + boot.error);
    rec.boot = boot;
    await page.evaluate(() => {
      const c = window.__city;
      c.start();
      c.hud(true);
      const st = document.createElement('style'); st.id = 'vis-loop-hide-ui';
      st.textContent = '#btn-restore-hud,#hud,#top-actions,.overlay,.toast,#toast,#city-prompt,#photo-ui,#rotate-hint,#city-dialogue,#city-event{display:none!important}';
      document.head.appendChild(st);
    });
    await sleep(600);
    // 基线帧率与内存（骑行中，黄昏 s=600，电影画质）
    await page.evaluate(() => { const c = window.__city; c.teleport(600, 6.9); c.setTime('dusk'); c.setInput({ throttle: 1, brake: 0, steer: 0 }); });
    await sleep(700);
    const FPS_SAMPLES = [];
    for (let i = 0; i < 6; i++) {
      await sleep(500);
      FPS_SAMPLES.push(await page.evaluate(() => ({ fps: +window.__city.stats().fps.toFixed(1), calls: window.__city.stats().calls, tris: window.__city.stats().tris, heap: performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1048576) : null })));
    }
    await page.evaluate(() => window.__city.setInput({ throttle: 0 }));
    const fpsVals = FPS_SAMPLES.map(s => s.fps).filter(v => v > 0);
    rec.perf.baselineDusk = { sample: FPS_SAMPLES, avgFps: +(fpsVals.reduce((a, b) => a + b, 0) / Math.max(1, fpsVals.length)).toFixed(1), quality: boot.stats.quality, renderer: boot.stats.renderer };

    for (const sh of SHOTS) {
      await page.evaluate((sh) => {
        const c = window.__city;
        c.setPhoto(false);
        c.setView(sh.mode || 'chase');
        c.setDebugCam(sh.cam || null);
        c.setTime(sh.time);
        c.teleport(sh.s, 6.9);
        c.setInput({ throttle: sh.throttle || 0, brake: 0, steer: 0 });
        if (sh.photoRotate) { c.setPhoto(true); }
      }, sh);
      await sleep(sh.wait || 800);
      if (sh.photoRotate) {
        // 旋转中途：开始环绕拖拽，120ms 后抓帧（相机仍在插值转动中）
        // R5：环绕目标转到临街一侧（朝路右侧底商灯箱），确保旋转机位能同时看到店招实体与湿路倒影
        await page.evaluate(() => { window.__city.photoOrbit(85, -18); });
        await sleep(110);
      }
      const st = await page.evaluate(() => {
        const c = window.__city; const s = c.stats(); const g = c.getState();
        return { fps: +s.fps.toFixed(1), calls: s.calls, tris: s.tris, heap: performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1048576) : null, time: g.time, s: g.s, speedKmh: g.speedKmh, photoOn: g.photoOn, view: g.view, phase: g.phase };
      });
      const file = sh.id + '.png';
      await page.screenshot({ path: path.join(OUT_DIR, file) });
      rec.shots.push({ file, label: sh.label, state: st });
      console.log(`[shot] ${file} fps=${st.fps} calls=${st.calls} tris=${st.tris} heap=${st.heap} speed=${st.speedKmh} photo=${st.photoOn}`);
      await page.evaluate(() => window.__city.setInput({ throttle: 0 }));
      if (sh.photoRotate) await page.evaluate(() => window.__city.setPhoto(false));
    }
    // 轻量交互回归：视角循环、鸣笛、拍照开关、键盘推进
    await page.evaluate(() => { window.__city.setDebugCam(null); window.__city.teleport(93, 6.9); window.__city.setTime('day'); });
    await sleep(250);
    const inter = await page.evaluate(async () => {
      const c = window.__city; const out = {};
      const v0 = c.getView(); c.cycleView(); out.viewCycle = v0 !== c.getView(); c.setView('chase');
      const h0 = c.getInteractions().hornCount; c.horn(); out.horn = c.getInteractions().hornCount === h0 + 1;
      c.setPhoto(true); out.photoOn = c.getInteractions().photoOn; c.photoOrbit(0.3, 0.05); c.setPhoto(false); out.photoOff = !c.getInteractions().photoOn;
      const s0 = c.getState().s; c.setInput({ throttle: 1 }); await new Promise(r => setTimeout(r, 900)); c.setInput({ throttle: 0 });
      out.moved = c.getState().s > s0 + 0.5;
      out.errors = 0; return out;
    });
    rec.interactions = inter;
    const finalStats = await page.evaluate(() => ({ stats: window.__city.stats(), heapMB: performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1048576) : null }));
    rec.perf.final = finalStats;
  } catch (e) {
    rec.fatal = e.stack || String(e);
    console.error('[fatal]', rec.fatal);
  } finally {
    fs.writeFileSync(path.join(OUT_DIR, 'result.json'), JSON.stringify(rec, null, 2));
    await browser.close();
    try { server.close(); } catch (e) {}
  }
  console.log(`[done] ${OUT_DIR} errors=${rec.consoleErrors.length + rec.pageErrors.length} baselineAvgFps=${rec.perf.baselineDusk && rec.perf.baselineDusk.avgFps}`);
  if (rec.fatal) process.exitCode = 1;
}
main();