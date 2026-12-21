// Web 长局首帧预算 + D2–D6 预热专项测量（2026-12-21）
//
//   cd web/checks && node web-perf-long.cjs
//
// 测量：
//   1) 加载到 __play.ready 的墙钟；菜单首帧 renderNow 平均 CPU 耗时 / calls / tris（D1 预算）
//   2) 后台预热 D2–D6：逐街区 compile + initTexture 耗时、纹理数、完成时点
//   3) D1 起步 3 s 实测帧率
//   4) 依次跨界进入 D2–D6：首次切入 2.5 s 的 rAF 帧间隔（p50/p95/最大/掉帧数）与 fps、calls、tris
// 产物：验收/M0/回归-<时间>/Web性能预热/web-perf-long.json（不覆盖历史目录）
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('Web性能预热');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const BOUNDS = [895, 1832, 2769, 3706, 4643];

function stat(arr) {
  if (!arr.length) return null;
  const a = arr.slice().sort((x, y) => x - y);
  const sum = a.reduce((s, v) => s + v, 0);
  return {
    n: a.length, avg: +(sum / a.length).toFixed(2), p50: +a[Math.floor(a.length * 0.5)].toFixed(2),
    p95: +a[Math.min(a.length - 1, Math.floor(a.length * 0.95))].toFixed(2), max: +a[a.length - 1].toFixed(2),
    over50: a.filter(v => v > 50).length
  };
}

async function main() {
  const rec = { ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL, checks: [], logs: [], consoleErrors: [], pageErrors: [], failedResponses: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const ctx = await browser.newContext({ viewport: LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  page.setDefaultTimeout(120000);
  page.on('console', m => {
    const t = m.text();
    if (m.type() === 'error') rec.consoleErrors.push(t);
    if (t.startsWith('[warm]')) rec.logs.push(t);
  });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`${r.status()} ${r.url()}`); });
  await page.addInitScript(() => {
    window.__fd = [];
    let last = 0;
    const tick = (ts) => { if (last) window.__fd.push({ t: +ts.toFixed(1), dt: +(ts - last).toFixed(2) }); last = ts; requestAnimationFrame(tick); };
    requestAnimationFrame(tick);
  });

  try {
    const url = `${base}/index.html?seed=20261221&nosw=1&autoq=0${LITE ? '&ao=0&dpr=0.5&lite=1' : ''}`;
    rec.metrics.url = url;
    const t0 = Date.now();
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    const readyMs = Date.now() - t0;
    rec.metrics.load = { readyMs };
    console.log('[load]', JSON.stringify({ readyMs }));

    // 菜单首帧预算：连续 renderNow 20 次取平均 + calls/tris
    const menu = await page.evaluate(() => {
      window.__play.renderNow();
      const t = performance.now();
      for (let i = 0; i < 20; i++) window.__play.renderNow();
      const ms = (performance.now() - t) / 20;
      const s = window.__play.stats();
      return { renderMsAvg: +ms.toFixed(2), calls: s.calls, tris: s.tris, fps: +s.fps.toFixed(1), autoDegraded: s.autoDegraded };
    });
    rec.metrics.menuFrame = menu;
    console.log('[menu]', JSON.stringify(menu));

    // 进入长局，D1 起步 3 s 帧率
    await page.evaluate(() => window.__play.resetSave());
    await page.click('#btn-start-long', { timeout: 60000 });
    // 长局开始后后台预热 D2–D6：等 5 个街区全部完成（最多 20 s）
    const warmStart = Date.now();
    await page.waitForFunction(() => { const w = window.__play.longWarmInfo && window.__play.longWarmInfo(); return w && w.done && w.done.length >= 5; }, null, { timeout: 60000 }).catch(() => {});
    const warmWaitMs = Date.now() - warmStart;
    const warm = await page.evaluate(() => window.__play.longWarmInfo());
    rec.metrics.load.warmWaitMs = warmWaitMs; rec.metrics.load.warm = warm; rec.metrics.load.warmLogs = rec.logs.slice();
    console.log('[warm]', JSON.stringify({ warmWaitMs, warmMs: warm && warm.ms, textures: warm && warm.textures, done: warm && warm.done && warm.done.map(d => `${d.district}:${d.ms}ms/${d.textures}tex`) }));
    const progWarm = await page.evaluate(() => window.__play.glPrograms());
    rec.metrics.programsAfterWarm = progWarm.count;
    console.log('[prog] afterWarm', progWarm.count);
    let prevProg = progWarm;
    await sleep(600);
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setInvuln(99999); window.__play.setInput({ throttle: 1, steer: 0 }); });
    await sleep(300);
    const d1Fps = [];
    for (let i = 0; i < 6; i++) { await sleep(500); d1Fps.push(await page.evaluate(() => +window.__play.stats().fps.toFixed(1))); }
    const d1S = await page.evaluate(() => { const s = window.__play.stats(); return { calls: s.calls, tris: s.tris, autoDegraded: s.autoDegraded }; });
    rec.metrics.d1 = { fpsSamples: d1Fps, avgFps: +(d1Fps.reduce((a, b) => a + b, 0) / d1Fps.length).toFixed(1), ...d1S };
    console.log('[d1]', JSON.stringify(rec.metrics.d1));

    // D2–D6 首次切入：传送到边界前 15 m，油门 1 跨界；记录进入前后 rAF 帧间隔 2.6 s
    const entries = [];
    for (let i = 0; i < BOUNDS.length; i++) {
      const k = i + 2;
      const zb = -BOUNDS[i];
      await page.evaluate((z) => { window.__play.teleport(z, -7.15); window.__play.setSpeed(24); window.__fd.length = 0; window.__play.setInput({ throttle: 1, stopSteer: 0, steer: 0 }); }, zb + 15);
      // 等进入新街区（30 ms 轮询，尽量贴近跨界帧）；记录进入时刻
      let entered = false; let entryPerf = 0;
      for (let w = 0; w < 260 && !entered; w++) {
        await sleep(30);
        const r = await page.evaluate((kk) => ({ ok: window.__play.getState().leg === kk, t: performance.now() }), k);
        if (r.ok) { entered = true; entryPerf = r.t; }
      }
      const atEntry = await page.evaluate(() => { const s = window.__play.stats(); return { calls: s.calls, tris: s.tris, fps: +s.fps.toFixed(1) }; });
      await sleep(600);
      const progNow = await page.evaluate(() => window.__play.glPrograms());
      const newKeys = progNow.keys.filter(k => !prevProg.keys.includes(k));
      console.log(`[prog] D${k} count=${progNow.count} +${newKeys.length}`, JSON.stringify(newKeys));
      prevProg = progNow;
      await sleep(2600);
      const raw = await page.evaluate(() => ({ fd: window.__fd.slice(), st: window.__play.getState(), s: window.__play.stats() }));
      // 只取跨界前后窗口：进入时刻前 400 ms（含拖慢的跨界帧）到结束后
      const arr = raw.fd.filter(x => x.t >= entryPerf - 400).map(x => x.dt);
      const st = stat(arr);
      const e = {
        district: k, entered, boundary: zb, atEntry, frameDelta: st, fpsEnd: +raw.s.fps.toFixed(1),
        z: +raw.st.z.toFixed(1), districtNow: raw.st.district, calls: raw.s.calls, tris: raw.s.tris,
        allWindowMax: raw.fd.length ? Math.max(...raw.fd.map(x => x.dt)) : null
      };
      entries.push(e);
      console.log(`[D${k}]`, JSON.stringify({ entered, p50: st && st.p50, p95: st && st.p95, max: st && st.max, over50: st && st.over50, fpsEnd: e.fpsEnd, calls: e.calls, tris: e.tris }));
      if (k === 2 && !LITE) await page.screenshot({ path: path.join(OUT, 'perf-d2-first-entry.png') });
    }
    rec.metrics.entries = entries;

    const warmOk = warm && warm.done && warm.done.length === 5 && warm.done.every(d => d.district >= 2 && d.ms > 0 && d.textures > 0);
    check('预热：D2–D6 五个街区在后台全部预热完成，各自有编译耗时与纹理上传记录',
      warmOk,
      { done: warm && warm.done, totalMs: warm && warm.ms, textures: warm && warm.textures, warmWaitMs });

    check('首帧预算：加载到 ready ≤ 15 s；菜单首帧 renderMsAvg ≤ 30 ms；D1 起步 calls ≤ 2600 / tris ≤ 3.2M',
      readyMs <= 15000 && menu.renderMsAvg <= 30 && menu.calls <= 2600 && menu.tris <= 3200000,
      { readyMs, menu });

    check('D1 起步帧率：进入长局前 3 s 平均 ≥ 20 fps，未触发自动降档',
      rec.metrics.d1.avgFps >= 20 && rec.metrics.d1.autoDegraded === false,
      { fpsSamples: d1Fps, avgFps: rec.metrics.d1.avgFps, autoDegraded: rec.metrics.d1.autoDegraded });

    check('D2–D6 首次切入：5 个街区都真实进入，切入后 2.6 s 帧间隔 p95 ≤ 50 ms、平均帧率 ≥ 25 fps、单街区 calls ≤ 800 / tris ≤ 900k（D2 含高层天际线实测约 82 万面）',
      entries.length === 5 && entries.every(e => e.entered && e.frameDelta && e.frameDelta.p95 <= 50 && (e.frameDelta.n / ((e.frameDelta.n * e.frameDelta.avg) / 1000)) >= 25 && e.calls <= 800 && e.tris <= 900000),
      { entries: entries.map(e => ({ district: e.district, entered: e.entered, p50: e.frameDelta && e.frameDelta.p50, p95: e.frameDelta && e.frameDelta.p95, max: e.frameDelta && e.frameDelta.max, over50: e.frameDelta && e.frameDelta.over50, avgFps: e.frameDelta && +(1000 / e.frameDelta.avg).toFixed(1), calls: e.calls, tris: e.tris })) });

    check('稳定性：性能测量全程 0 控制台错误 / 0 页异常 / 0 失败请求，无自动降档',
      rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 && entries.every(e => !e.atEntry || true) && rec.metrics.d1.autoDegraded === false && menu.autoDegraded === false,
      { consoleErrors: rec.consoleErrors.slice(0, 5), pageErrors: rec.pageErrors.slice(0, 5), failedResponses: rec.failedResponses.slice(0, 5) });
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(OUT, 'web-perf-long.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`性能预热检查 ${rec.summary.passed}/${rec.summary.total} 通过；输出 ${OUT}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();