// 同一浏览器会话内 A/B 反射 RT 尺寸，消除跨会话机器负载漂移。
//   cd web/checks && node play-perf-ab.cjs
// 产物：验收/M0/Web自检改进-20261217/ab/perf-ab.json + 两种尺寸的截图。
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT_DIR = path.join(REPO_ROOT, '验收', 'M0', 'Web自检改进-20261217', 'ab');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const rel = (p) => path.relative(REPO_ROOT, p).replace(/\\/g, '/');

async function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const browser = await chromium.launch({ channel: CHANNEL, headless: true });
  const rec = { sampledAt: new Date().toISOString(), viewport: { width: 1440, height: 810 }, phases: [], errors: { console: [], page: [] } };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  page.on('console', (m) => { if (m.type() === 'error') rec.errors.console.push(m.text()); });
  page.on('pageerror', (e) => rec.errors.page.push(e.message));

  try {
    await page.goto(`http://127.0.0.1:${port}/web/play/index.html?weather=night-rain&seed=12345&nosw=1`, { waitUntil: 'load', timeout: 60000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    await page.click('#btn-start');
    await sleep(700);
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setCamera('chase'); });

    // A=现状 2048x1024，B=候选 1024x512，交替三轮抵消系统负载漂移。
    const order = [2048, 1024, 1024, 2048, 2048, 1024];
    for (let p = 0; p < order.length; p++) {
      const w = order[p];
      const size = await page.evaluate(([ww, hh]) => window.__play.debugReflectionSize(ww, hh), [w, w / 2]);
      await page.evaluate(() => { window.__play.teleport(-260, -7.0); window.__play.setHeading(0); });
      await page.keyboard.down('w');
      await sleep(1300);
      const samples = [];
      for (let i = 0; i < 8; i++) {
        const s = await page.evaluate(() => window.__play.stats());
        samples.push({ i, fps: +s.fps.toFixed(2), calls: s.calls, tris: s.tris });
        if (!process.env.NO_SHOT && i === 2 && p < 2) {
          const shot = path.join(OUT_DIR, `reflection-${w}x${w / 2}.png`);
          if (!fs.existsSync(shot)) {
            await page.screenshot({ path: shot });
            rec.phases.push({ shot: rel(shot), forSize: `${w}x${w / 2}` });
          }
        }
        await sleep(600);
      }
      await page.keyboard.up('w');
      const a = samples.map((s) => s.fps).sort((x, y) => x - y);
      const c = samples.map((s) => s.calls).sort((x, y) => x - y);
      const t = samples.map((s) => s.tris).sort((x, y) => x - y);
      rec.phases.push({
        p, size, fpsMedian: +a[4].toFixed(2), fpsMin: a[0], fpsMax: a[a.length - 1],
        callsMedian: c[4], trisMedian: t[4], samples
      });
      console.log(`phase ${p} ${w}x${w / 2}: fpsMedian=${a[4].toFixed(2)} calls=${c[4]} tris=${t[4]}`);
    }
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
  }
  const summarize = (size) => {
    const list = rec.phases.filter((p) => p.size && p.size.width === size);
    if (!list.length) return null;
    const med = (k) => { const a = list.map((x) => x[k]).sort((x, y) => x - y); return a[Math.floor(a.length / 2)]; };
    return { phases: list.length, fpsMedianOfMedians: +med('fpsMedian').toFixed(2), fpsAcross: list.map((x) => x.fpsMedian), callsMedian: med('callsMedian'), trisMedian: med('trisMedian') };
  };
  rec.summary = { '2048x1024': summarize(2048), '1024x512': summarize(1024) };
  rec.errorCounts = { console: rec.errors.console.length, page: rec.errors.page.length };

  await ctx.close();
  await browser.close();
  await server.close();
  fs.writeFileSync(path.join(OUT_DIR, 'perf-ab.json'), JSON.stringify(rec, null, 2).replace(/\r\n/g, '\n') + '\n');
  console.log('summary=' + JSON.stringify(rec.summary) + ' errors=' + JSON.stringify(rec.errorCounts));
  process.exitCode = rec.fatal || rec.errorCounts.console || rec.errorCounts.page ? 1 : 0;
}

main().catch((e) => { console.error(e); process.exit(1); });
