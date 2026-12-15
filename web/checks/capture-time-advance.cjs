// time-advance 取证脚本：5 个时间锚点 + 1 个插值中间态，共 6 张截图
//
//   cd web/checks && node capture-time-advance.cjs
//
// 产物：web/experiments/time-advance/screenshots/*.png + result.json
// 取证口径：
//   - 5 锚点（16:00 / 17:30 / 18:30 / 19:30 / 21:00）各配代表性路面态与机位；
//   - 18:00 是 17:30→18:30 的线性插值中间态，用于证明「连续推进」不是离散硬切；
//   - 每张记录 hour / road / view / fps / drawCalls / triangles / nonFinite 与曝光等生效参数。

const { chromium } = require('playwright-core');
const fs = require('fs');
const path = require('path');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const SHOT_DIR = path.join(REPO_ROOT, 'web', 'experiments', 'time-advance', 'screenshots');

(async () => {
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  const { server, port } = await startServer();
  const url = `http://127.0.0.1:${port}/web/experiments/time-advance/index.html`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const page = await browser.newPage({ viewport: { width: 1280, height: 720 } });
  const rec = { consoleErrors: [], consoleWarnings: [], externalRequests: [], failed: [], shots: [] };
  page.on('console', m => {
    if (m.type() === 'error') rec.consoleErrors.push(m.text());
    if (m.type() === 'warning') rec.consoleWarnings.push(m.text());
  });
  page.on('pageerror', e => rec.consoleErrors.push('pageerror: ' + e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failed.push(r.status() + ' ' + r.url()); });
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') rec.externalRequests.push(r.url());
  });

  await page.goto(url, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__lab && window.__lab.ready === true, null, { timeout: 30000 });
  const check = await page.evaluate(() => window.__lab.check);

  const shots = [
    ['t1600-dry-street.png',   16.0, 'dry',   'street', '16:00 傍晚前·干地·街道平视'],
    ['t1730-wet-street.png',   17.5, 'wet',   'street', '17:30 黄昏·雨后湿地·街道平视'],
    ['t1800-mid-street.png',   18.0, 'wet',   'street', '18:00 插值中间态·雨后湿地·街道平视（连续推进证据）'],
    ['t1830-blue-street.png',  18.5, 'dry',   'street', '18:30 蓝调·干地·街道平视（独立锚点）'],
    ['t1930-storm-neon.png',   19.5, 'storm', 'neon',   '19:30 夜·暴雨积水·霓虹仰视'],
    ['t2100-wet-cross.png',    21.0, 'wet',   'cross',  '21:00 深夜·雨后湿地·路口俯瞰'],
  ];
  for (const [file, hour, road, view, label] of shots) {
    await page.evaluate(({ h, r, v }) => {
      window.__lab.pause();
      window.__lab.setTime(h);
      window.__lab.setRoad(r);
      window.__lab.setView(v);
    }, { h: hour, r: road, v: view });
    await new Promise(r => setTimeout(r, 1500));   // 等机位过渡（0.8 s）与状态稳定
    await page.screenshot({ path: path.join(SHOT_DIR, file) });
    const st = await page.evaluate(() => ({ s: window.__lab.state(), r: window.__lab.rendererState() }));
    rec.shots.push({ file, label, hour: st.s.hour, road: st.s.road, view: st.s.view,
                     fps: st.s.fps, drawCalls: st.s.drawCalls, triangles: st.s.triangles,
                     nonFinite: st.s.nonFiniteSamples,
                     exposure: st.r.exposure, bloomStrength: st.r.bloomStrength,
                     fogDensity: st.r.fogDensity, wetness: st.r.wetness,
                     rainInstances: st.r.rainInstances });
    console.log(`${file}: ${label} hour=${st.s.hour} fps=${st.s.fps} dc=${st.s.drawCalls} tri=${st.s.triangles} nonFinite=${st.s.nonFiniteSamples}`);
  }

  // 天空带像素分析：17:30 → 18:00 → 18:30 三张同机位截图的顶部 12% 天空带平均色，
  // 证明中间态既不同于两端、亮度又单调过渡（连续推进的客观证据，不依赖主观观感）。
  const skyFiles = ['t1730-wet-street.png', 't1800-mid-street.png', 't1830-blue-street.png'];
  const sky = await page.evaluate(async (files) => {
    const out = {};
    for (const f of files) {
      const resp = await fetch('screenshots/' + f);
      const bmp = await createImageBitmap(await resp.blob());
      const cv = document.createElement('canvas');
      cv.width = bmp.width; cv.height = bmp.height;
      const ctx = cv.getContext('2d');
      ctx.drawImage(bmp, 0, 0);
      const bandH = Math.max(1, Math.floor(bmp.height * 0.12));
      const d = ctx.getImageData(0, 0, bmp.width, bandH).data;
      let r = 0, g = 0, b = 0; const n = d.length / 4;
      for (let i = 0; i < d.length; i += 4) { r += d[i]; g += d[i + 1]; b += d[i + 2]; }
      out[f] = { r: +(r / n).toFixed(1), g: +(g / n).toFixed(1), b: +(b / n).toFixed(1) };
      bmp.close();
    }
    return out;
  }, skyFiles);
  const lum = (c) => 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
  const diff = (a, b) => (Math.abs(a.r - b.r) + Math.abs(a.g - b.g) + Math.abs(a.b - b.b)) / 3;
  const [dusk, mid, blue] = skyFiles.map(f => sky[f]);
  const skyTransition = {
    metric_definitions: '天空带 = 截图顶部 12% 行的平均 RGB（0–255）；亮度 = 0.2126R+0.7152G+0.0722B；差异 = 三通道绝对差均值',
    bands: sky,
    luminance: { dusk: +lum(dusk).toFixed(1), mid: +lum(mid).toFixed(1), blue: +lum(blue).toFixed(1) },
    diffMidVsDusk: +diff(mid, dusk).toFixed(1),
    diffMidVsBlue: +diff(mid, blue).toFixed(1),
    midDistinct: diff(mid, dusk) > 2 && diff(mid, blue) > 2,
    luminanceMonotonic: lum(dusk) > lum(mid) && lum(mid) > lum(blue),
  };
  console.log(`天空带：dusk L=${skyTransition.luminance.dusk} mid L=${skyTransition.luminance.mid} blue L=${skyTransition.luminance.blue}；mid 区别于两端=${skyTransition.midDistinct}，亮度单调=${skyTransition.luminanceMonotonic}`);

  await browser.close();
  server.close();
  fs.writeFileSync(path.join(SHOT_DIR, 'result.json'),
    JSON.stringify({ ranAt: new Date().toISOString(), check, consoleErrors: rec.consoleErrors,
                     consoleWarnings: rec.consoleWarnings, externalRequests: rec.externalRequests,
                     failed: rec.failed, shots: rec.shots, skyTransition }, null, 2));

  const bad = rec.consoleErrors.length || rec.consoleWarnings.length || rec.externalRequests.length ||
    rec.failed.length || rec.shots.some(s => s.nonFinite > 0) ||
    !skyTransition.midDistinct || !skyTransition.luminanceMonotonic;
  console.log(`完成 ${rec.shots.length} 张；error ${rec.consoleErrors.length} / warning ${rec.consoleWarnings.length} / 外部请求 ${rec.externalRequests.length}`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('脚本异常：', e); process.exit(2); });