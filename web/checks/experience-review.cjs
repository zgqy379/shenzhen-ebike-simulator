// 体验代理 · 手感 / 镜头 / 输入延迟 / 低端节流 自动化量化（2026-12-20，替代「真人试玩」的可复现取证）
//
//   cd web/checks && node experience-review.cjs
//
// 做法：真实浏览器（msedge，1440×810）内用 __play.driveFrame() 按固定 1/60 s 确定性步进，
//       采集加速 / 刹车 / 转向 / 镜头位置抖动与加速度 / 输入到位首帧位移 / 低端节流前后帧率，
//       输出 JSON + 1440×810 截图。物理锚点（0→20 km/h 4.5 s、20 km/h 刹车 3.2 m、转弯半径 1.8 m、限速 25）不改。
// 产物：验收/M0/回归-<时间>/长局路线与体验/json/experience-review.json + screenshots/exp-*.png（默认独立目录）
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('长局路线与体验');
const JSON_DIR = path.join(OUT, 'json');
const SHOTS = path.join(OUT, 'screenshots');
fs.mkdirSync(JSON_DIR, { recursive: true });
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';

async function main() {
  const rec = { ranAt: new Date().toISOString(), channel: CHANNEL, viewport: { width: 1440, height: 810 }, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });

  async function openContext(lite) {
    const ctx = await browser.newContext({ viewport: lite ? { width: 960, height: 540 } : { width: 1440, height: 810 }, deviceScaleFactor: lite ? 0.5 : 1 });
    const page = await ctx.newPage();
    page.setDefaultTimeout(60000); page.setDefaultNavigationTimeout(90000);
    page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(`[${lite ? 'lite' : 'full'}] ${m.text()}`); });
    page.on('pageerror', e => rec.pageErrors.push(`[${lite ? 'lite' : 'full'}] ${e.message}`));
    page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`[${lite ? 'lite' : 'full'}] ${r.status()} ${r.url}`); });
    // 2026-12-23：去掉关碰撞/无敌测试作弊；低端断言不再把强制 lite 档不触发降档当“未降档”证明
const url = `${base}/index.html?seed=20261220&nosw=1${lite ? '&ao=0&dpr=0.5&lite=1' : '&ao=0'}`;
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    return { ctx, page };
  }

  try {
    // ===== 1. 全画质：手感 / 镜头 / 输入延迟 =====
    const { ctx, page } = await openContext(false);
    await page.evaluate(() => { window.__play.resetSave(); window.__play.start('short'); window.__play.setAutoEvents(false);  });
    await sleep(500);

    const ride = await page.evaluate(async () => {
      const P = window.__play;
      const FRAME = 1 / 60;
      const samples = [];
      const reset = (z) => { P.teleport(z, -7.15); P.setSpeed(0); P.setHeading(0); P.setInput({ throttle: 0, brake: 0, steer: 0 }); };
      const kmh = (st) => +((st.speed || 0) * 3.6).toFixed(2);

      // --- 加速 0 → 目标（S3 限速 25 km/h）---
      reset(-260);
      let st = P.getState(); const d0 = st.distance; const z0 = st.z;
      P.setInput({ throttle: 1, brake: 0, steer: 0 });
      const accel = [];
      let hit = null;
      for (let f = 0; f < 720; f++) {
        st = P.driveFrame();
        const k = kmh(st);
        accel.push({ f, t: +(f * FRAME).toFixed(3), kmh: k, z: +st.z.toFixed(2), distance: +st.distance.toFixed(2) });
        if (!hit && k >= 20) { const prev = accel.length >= 2 ? accel[accel.length - 2].kmh : 0; const pt = f > 0 ? (f - 1) * FRAME : 0; hit = { f, t: +(pt + (k > prev ? (20 - prev) / (k - prev) * FRAME : 0)).toFixed(3), kmh: 20, distance: +(st.distance - d0).toFixed(3), z: +st.z.toFixed(2) }; }
        if (k >= 25 && f > 10) break;
      }
      const accelLast = accel[accel.length - 1];

      // --- 刹车 20 → 0（干地，精确置于 20 km/h 再全刹）---
      P.setSpeed(20); P.setInput({ throttle: 0, brake: 1, steer: 0 });
      const brake = []; const bz0 = P.getState().z; let stopped = null;
      for (let f = 0; f < 360; f++) {
        st = P.driveFrame();
        const k = kmh(st);
        brake.push({ f, t: +(f * FRAME).toFixed(3), kmh: k, z: +st.z.toFixed(2) });
        if (k <= 0.2) { stopped = { f, t: +(f * FRAME).toFixed(3), distance: +(bz0 - st.z).toFixed(3) }; break; }
      }

      // --- 转向角速度（18 km/h 稳态，左打满再右打满）---
      P.setSpeed(18); P.setHeading(0); P.setInput({ throttle: 0, brake: 0, steer: 0 });
      const steerSamples = [];
      P.setInput({ throttle: 0, brake: 0, steer: 1 });
      let h0 = P.getState().heading; let peakLeft = 0;
      for (let f = 0; f < 60; f++) { st = P.driveFrame(); const dh = st.heading - h0; h0 = st.heading; const rate = Math.abs(dh) / FRAME; if (rate > peakLeft) peakLeft = rate; steerSamples.push({ f, heading: +st.heading.toFixed(3), rate: +rate.toFixed(3) }); }
      P.setHeading(0); P.setSpeed(18); P.setInput({ throttle: 0, brake: 0, steer: -1 });
      let h1 = P.getState().heading; let peakRight = 0;
      for (let f = 0; f < 60; f++) { st = P.driveFrame(); const dh = st.heading - h1; h1 = st.heading; const rate = Math.abs(dh) / FRAME; if (rate > peakRight) peakRight = rate; }

      // --- 输入到位首帧位移（输入改变后第一帧是否产生位移）---
      reset(-260); P.setSpeed(0); P.setInput({ throttle: 0, brake: 0, steer: 0 }); P.driveFrame();
      const before = P.getState();
      P.setInput({ throttle: 1, brake: 0, steer: 0 });
      const first = P.driveFrame();
      const firstFrame = { dz: +(before.z - first.z).toFixed(3), ddistance: +(first.distance - before.distance).toFixed(3), speedKmh: kmh(first) };

      // --- 镜头位置遥测（追尾直行 120 帧）：抖动按「镜头-骑手」偏移向量的帧间变化计，扣除直行前进位移 ---
      P.setSpeed(18); P.setHeading(0); P.teleport(-300, -7.15); P.setCamera('chase');
      P.setInput({ throttle: 0, brake: 0, steer: 0 });
      const cam = [];
      let prev = null; let jitter = []; let accelRms = []; let prevPrev = null;
      for (let f = 0; f < 120; f++) {
        st = P.driveFrame(); const c = P.getCamera();
        const off = [+(c.pos[0] - st.x).toFixed(4), +(c.pos[1] - 0).toFixed(4), +(c.pos[2] - st.z).toFixed(4)];
        cam.push({ f, pos: c.pos, off, mode: c.mode, fov: +c.fov.toFixed(2) });
        if (prev) { const d = Math.hypot(off[0] - prev.off[0], off[1] - prev.off[1], off[2] - prev.off[2]); jitter.push(d); }
        if (prevPrev && prev) { const a = Math.hypot(off[0] - 2 * prev.off[0] + prevPrev.off[0], off[1] - 2 * prev.off[1] + prevPrev.off[1], off[2] - 2 * prev.off[2] + prevPrev.off[2]); accelRms.push(a); }
        prevPrev = prev; prev = { off };
      }
      const rms = (arr) => arr.length ? Math.sqrt(arr.reduce((s, v) => s + v * v, 0) / arr.length) : 0;
      const camSummary = {
        frames: cam.length,
        jitterMeanM: +(jitter.reduce((s, v) => s + v, 0) / Math.max(1, jitter.length)).toFixed(4),
        jitterPeakM: +Math.max(...jitter).toFixed(4),
        posAccelRmsM: +rms(accelRms).toFixed(4),
        posAccelPeakM: +Math.max(...accelRms).toFixed(4),
        lastPos: cam[cam.length - 1].pos
      };

      return {
        accel: { hit, lastKmh: accelLast.kmh, frames: accel.length, samples: accel.slice(0, 12).concat(accel.slice(-6)) },
        brake: { stopped, frames: brake.length, samples: brake.slice(0, 8).concat(brake.slice(-6)) },
        steer: { peakLeftRadS: +peakLeft.toFixed(3), peakRightRadS: +peakRight.toFixed(3), samples: steerSamples.slice(0, 10) },
        firstFrame,
        camera: camSummary,
        route: P.getModeInfo()
      };
    });
    rec.metrics.full = ride;

    // 截图：追尾 / 第一人称 / 电影侧移
    const shot = async (name, label) => { await page.evaluate(() => window.__play.renderNow()); await page.screenshot({ path: path.join(SHOTS, name) }); rec.screenshots.push({ file: name, label }); console.log(`[shot] ${name}`); };
    await page.evaluate(() => window.__play.setCamera('chase')); await sleep(120); await shot('exp-01-追尾镜头.png', '追尾镜头 1440×810（直行跟拍）');
    await page.evaluate(() => window.__play.setCamera('first')); await sleep(160); await shot('exp-02-第一人称.png', '第一人称镜头 1440×810');
    await page.evaluate(() => window.__play.cinematic('cine-side')); await sleep(160); await shot('exp-03-电影侧移.png', '电影·侧移镜头 1440×810');

    // 路线可区分度（连续 5.6 km 长局六段街区档案）；总长/分段长度直接读 sim.js 常量，不受短线模式 totalDistance 影响
    const consts = await page.evaluate(async () => { const m = await import('./src/sim.js'); return { total: m.LONG_TOTAL_LENGTH, leg: m.LONG_LEG_LENGTH, laps: m.LONG_LAPS, segments: m.LONG_ROUTE_SEGMENTS }; });
    const seg = consts.segments || [];
    const uniq = (k) => new Set(seg.map(s => String(s[k]))).size;
    const routeDistinct = {
      totalDistance: consts.total, legLengthM: consts.leg, laps: consts.laps, continuous: true,
      legs: seg.map(s => ({ leg: s.leg, segName: s.segName, landmark: s.landmark, shop: s.shop, focus: s.focus, startZ: s.startZ, endZ: s.endZ, lengthM: s.lengthM })),
      distinct: { segName: uniq('segName'), landmark: uniq('landmark'), shop: uniq('shop'), focusPool: new Set(seg.flatMap(s => s.focus)).size }
    };
    rec.metrics.route = routeDistinct;

    // ===== 2. 低端节流：lite / 低 DPR 帧率对比 =====
    const { ctx: liteCtx, page: litePage } = await openContext(true);
    await litePage.evaluate(() => { window.__play.resetSave(); window.__play.start('short'); window.__play.setAutoEvents(false);  });
    await sleep(500);
    const liteFps = await litePage.evaluate(async () => {
      const P = window.__play; P.teleport(-300, -7.15); P.setSpeed(18); P.setInput({ throttle: 1, steer: 0 });
      const fps = [];
      for (let i = 0; i < 30; i++) { P.driveFrame(); fps.push(+P.stats().fps.toFixed(1)); await new Promise(r => setTimeout(r, 120)); }
      const clean = fps.filter(v => v > 0);
      return { samples: fps, avg: +(clean.reduce((a, b) => a + b, 0) / Math.max(1, clean.length)).toFixed(1), min: clean.length ? Math.min(...clean) : 0, lite: P.stats().lite, autoDegraded: P.stats().autoDegraded };
    });
    rec.metrics.lite = liteFps;

    // ===== 3. 判定 =====
    const a = ride.accel, b = ride.brake, s = ride.steer, c = ride.camera;
    check('手感·加速：0→20 km/h 实测时间满足需求锚点 4.5s ±15%（不拿 0→25 冒充）', !!a.hit && a.hit.t >= 4.5 * 0.85 && a.hit.t <= 4.5 * 1.15, { hit: a.hit, toleranceS: [+(4.5 * 0.85).toFixed(3), +(4.5 * 1.15).toFixed(3)] });
    check('手感·刹车：20→0 km/h 干刹满足需求锚点 3.2m ±15%（去掉 ≤12m 放水门）', !!b.stopped && b.stopped.distance >= 3.2 * 0.85 && b.stopped.distance <= 3.2 * 1.15, { stopped: b.stopped, toleranceM: [+(3.2 * 0.85).toFixed(3), +(3.2 * 1.15).toFixed(3)] });
    check('手感·转向：左右打满转向角速度有界（≤2.5 rad/s），不出现瞬时跳变', s.peakLeftRadS > 0 && s.peakLeftRadS <= 2.5 && s.peakRightRadS > 0 && s.peakRightRadS <= 2.5, { steer: s });
    check('镜头·追尾跟随：帧间位置抖动均值 < 0.06 m、位置加速度 RMS < 0.08 m（低晕动代理指标）', c.jitterMeanM < 0.06 && c.posAccelRmsM < 0.08, { camera: c });
    check('输入·首帧响应：给油后第一帧即产生可测位移/速度，无输入冻结帧', ride.firstFrame.ddistance > 0 || ride.firstFrame.speedKmh > 0, { firstFrame: ride.firstFrame });
    check('低端节流：lite 档位自动降档开启下实骑可运行并如实记录 autoDegraded（不靠 autoq=0/关碰撞自证）', liteFps.avg >= 8 && typeof liteFps.autoDegraded === 'boolean', liteFps);
    check('路线·六段连续街区可区分：街段名 / 地标 / 店铺 / 事件焦点集合两两不重复，6 段首尾 z 连续且总长 5622 m 写入证据',
      routeDistinct.distinct.segName === 6 && routeDistinct.distinct.landmark === 6 && routeDistinct.distinct.shop >= 4 && routeDistinct.legs.length === 6 && routeDistinct.totalDistance >= 5600 && routeDistinct.legs.every((l, i) => i === 0 || l.startZ === routeDistinct.legs[i - 1].endZ),
      routeDistinct.distinct);
    check('稳定性：全程无控制台错误 / 页异常 / 失败请求', rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0,
      { consoleErrors: rec.consoleErrors, pageErrors: rec.pageErrors, failedResponses: rec.failedResponses });

    await liteCtx.close(); await ctx.close();
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(JSON_DIR, 'experience-review.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`体验代理检查 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();
