// Web 成品线性能自检探针：固定机位/天气/视口，连续采样 FPS / drawCalls / triangles。
//   cd web/checks && node play-perf-probe.cjs before
//   cd web/checks && node play-perf-probe.cjs after
// 产物：验收/M0/Web自检改进-20261217/<label>/perf.json + 截图。
// 只做性能取证，不改被测页面逻辑；与 play-smoke.cjs 共用静态服务器。
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const label = process.argv[2] || 'before';
if (!/^[a-z0-9-]+$/.test(label)) throw new Error('label 只能是小写字母/数字/连字符');
const OUT_DIR = path.join(REPO_ROOT, '验收', 'M0', 'Web自检改进-20261217', label);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const rel = (p) => path.relative(REPO_ROOT, p).replace(/\\/g, '/');

async function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play/index.html`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true });
  const rec = {
    phase: label,
    sampledAt: new Date().toISOString(),
    viewport: { width: 1440, height: 810 },
    scenario: 'night-rain / chase / z=-260 / W held / 12 samples x 700ms',
    samples: [], screenshots: [],
    errors: { console: [], page: [], failedResponses: [] }
  };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  page.on('console', (m) => { if (m.type() === 'error') rec.errors.console.push(m.text()); });
  page.on('pageerror', (e) => rec.errors.page.push(e.message));
  page.on('response', (r) => { if (r.status() >= 400) rec.errors.failedResponses.push(`${r.status()} ${r.url()}`); });

  try {
    await page.goto(`${base}?weather=night-rain&seed=12345&nosw=1`, { waitUntil: 'load', timeout: 60000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    await page.click('#btn-start');
    await sleep(700);
    await page.evaluate(() => {
      window.__play.setAutoEvents(false);
      window.__play.setCollisions(false);
      window.__play.setCamera('chase');
      window.__play.teleport(-260, -7.0);
      window.__play.setHeading(0);
    });
    await page.keyboard.down('w');
    await sleep(1500); // 进入稳定骑行，避开起步瞬态
    for (let i = 0; i < 12; i++) {
      const s = await page.evaluate(() => window.__play.stats());
      rec.samples.push({ i, fps: +s.fps.toFixed(2), calls: s.calls, tris: s.tris, ao: s.ao, weather: s.weather, camera: s.camera });
      if (i === 3) {
        const shot = path.join(OUT_DIR, 'perf-night-rain.png');
        await page.screenshot({ path: shot });
        rec.screenshots.push({ file: rel(shot), label: '固定机位雨夜骑行（与 before/after 对照）' });
      }
      await sleep(700);
    }
    await page.keyboard.up('w');

    // 黄昏湿路第二组短采样：检查降采样是否伤及另一种光照观感
    await page.evaluate(() => { window.__play.setWeather('dusk-wet'); window.__play.teleport(-300, -7.0); });
    await page.keyboard.down('w');
    await sleep(1400);
    const dusk = [];
    for (let i = 0; i < 6; i++) {
      const s = await page.evaluate(() => window.__play.stats());
      dusk.push({ i, fps: +s.fps.toFixed(2), calls: s.calls, tris: s.tris });
      await sleep(700);
    }
    rec.duskSamples = dusk;
    const duskShot = path.join(OUT_DIR, 'perf-dusk-wet.png');
    await page.screenshot({ path: duskShot });
    rec.screenshots.push({ file: rel(duskShot), label: '固定机位黄昏湿路骑行' });
    await page.keyboard.up('w');
    const info = await page.evaluate(() => window.__play.stats());
    rec.renderer = info.renderer;
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
  }

  function summarize(list) {
    if (!list.length) return null;
    const med = (k) => { const a = list.map((x) => x[k]).sort((x, y) => x - y); return a[Math.floor(a.length / 2)]; };
    return {
      n: list.length,
      fpsMedian: +med('fps').toFixed(2),
      fpsMin: Math.min(...list.map((x) => x.fps)),
      fpsMax: Math.max(...list.map((x) => x.fps)),
      callsMedian: med('calls'),
      callsMin: Math.min(...list.map((x) => x.calls)),
      callsMax: Math.max(...list.map((x) => x.calls)),
      trisMedian: med('tris'),
      trisMin: Math.min(...list.map((x) => x.tris)),
      trisMax: Math.max(...list.map((x) => x.tris))
    };
  }
  rec.summary = { nightRain: summarize(rec.samples), duskWet: summarize(rec.duskSamples || []) };
  rec.errorCounts = { console: rec.errors.console.length, page: rec.errors.page.length, failedResponses: rec.errors.failedResponses.length };

  await ctx.close();
  await browser.close();
  await server.close();
  const out = path.join(OUT_DIR, 'perf.json');
  fs.writeFileSync(out, JSON.stringify(rec, null, 2).replace(/\r\n/g, '\n') + '\n');
  console.log(`${label}: ${JSON.stringify(rec.summary)} errors=${JSON.stringify(rec.errorCounts)}${rec.fatal ? ' FATAL=' + rec.fatal : ''}`);
  process.exitCode = rec.fatal || rec.errorCounts.console || rec.errorCounts.page ? 1 : 0;
}

main().catch((e) => { console.error(e); process.exit(1); });
