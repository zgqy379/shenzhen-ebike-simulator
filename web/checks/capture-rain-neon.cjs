// rain-neon 关键帧与 A/B 取证脚本（复现 README「复现证据」一节）
//
//   cd web/checks && node capture-rain-neon.cjs
//
// 产物（全部写入 web/demos/rain-neon/screenshots/）：
//   shot1-advance.png / shot2-crossing.png / shot3-neon.png   3 张关键帧（t=4/15/24，冻结）
//   ab-rain-off.png / ab-reflect-off.png / ab-bloom-off.png  3 张 A/B 对照（基线 t=15）
//   analysis.json   像素指标（在浏览器内解码 PNG 计算，零新依赖）
//   result.json     原始运行记录（http / gl / draw call / NaN / 控制台 / 外部请求）
//
// 像素口径与 analysis.json 的 metric_definitions 一致；colored_pixels 的定义为
// max(R,G,B) - min(R,G,B) > 50（通道极差超过 50/255 视为有彩色倾向）。

const { chromium } = require('playwright-core');
const fs = require('fs');
const path = require('path');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const SHOT_DIR = path.join(REPO_ROOT, 'web', 'demos', 'rain-neon', 'screenshots');

// 在浏览器里解码 PNG 并计算指标（避免 Node 侧引入图像库）
async function analyze(page, file) {
  const b64 = fs.readFileSync(path.join(SHOT_DIR, file)).toString('base64');
  return await page.evaluate(async (b64) => {
    const img = await createImageBitmap(await (await fetch('data:image/png;base64,' + b64)).blob());
    const c = document.createElement('canvas');
    c.width = img.width; c.height = img.height;
    const ctx = c.getContext('2d');
    ctx.drawImage(img, 0, 0);
    const d = ctx.getImageData(0, 0, c.width, c.height).data;
    const n = d.length / 4;
    const h = c.height;
    let meanLum = 0, maxLum = 0, lowerSum = 0, lowerN = 0;
    let gt180 = 0, gt40 = 0, colored = 0, lowerGt120 = 0;
    for (let i = 0, p = 0; i < d.length; i += 4, p++) {
      const r = d[i], g = d[i + 1], b = d[i + 2];
      const lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
      meanLum += lum;
      if (lum > maxLum) maxLum = lum;
      if (lum > 180) gt180++;
      if (lum > 40) gt40++;
      const mx = Math.max(r, g, b), mn = Math.min(r, g, b);
      if (mx - mn > 50) colored++;
      if (p >= (h / 2) * c.width) {
        lowerSum += lum; lowerN++;
        if (lum > 120) lowerGt120++;
      }
    }
    return {
      mean_lum: +(meanLum / n).toFixed(2),
      max_lum: +maxLum.toFixed(1),
      pct_lum_gt_180: +(100 * gt180 / n).toFixed(3),
      pct_lum_gt_40: +(100 * gt40 / n).toFixed(2),
      colored_pixels: colored,
      lower_half_rows: `[360,720)`,
      lower_half_mean_lum: +(lowerSum / lowerN).toFixed(2),
      lower_half_pct_gt_120: +(100 * lowerGt120 / lowerN).toFixed(3),
      not_black: meanLum / n > 4,
      has_neon: colored > 10000,
    };
  }, b64);
}

// A/B 差异：与基线逐像素比对（口径：单像素三通道绝对差之和 > 2 记为变化像素）
async function abDiff(page, baseB64, file) {
  const b64 = fs.readFileSync(path.join(SHOT_DIR, file)).toString('base64');
  return await page.evaluate(async (arg) => {
    const b64 = arg.b64, baseB64 = arg.baseB64;
    async function px(b64) {
      const img = await createImageBitmap(await (await fetch('data:image/png;base64,' + b64)).blob());
      const c = document.createElement('canvas');
      c.width = img.width; c.height = img.height;
      const ctx = c.getContext('2d');
      ctx.drawImage(img, 0, 0);
      return ctx.getImageData(0, 0, c.width, c.height).data;
    }
    const a = await px(baseB64), b = await px(b64);
    let changed = 0, sumDiff = 0;
    for (let i = 0; i < a.length; i += 4) {
      const s = Math.abs(a[i] - b[i]) + Math.abs(a[i + 1] - b[i + 1]) + Math.abs(a[i + 2] - b[i + 2]);
      sumDiff += s;
      if (s > 2) changed++;
    }
    const n = a.length / 4;
    return {
      diff_threshold_sum_abs_rgb_gt: 2,
      mean_abs_diff_per_channel: +(sumDiff / (3 * n)).toFixed(3),
      pct_pixels_changed: +(100 * changed / n).toFixed(2),
      effect_visible: changed / n > 0.01,
    };
  }, { b64, baseB64 });
}

(async () => {
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  const { server, port } = await startServer();
  const url = `http://127.0.0.1:${port}/web/demos/rain-neon/index.html`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });

  const rec = { http: null, gl: null, perShot: [], fpsSamples: [], state: null, check: null,
                consoleMsgs: [], pageErrors: [], failed: [], externalRequests: [] };
  const page = await browser.newPage({ viewport: { width: 1280, height: 720 } });
  page.on('console', m => rec.consoleMsgs.push(`[${m.type()}] ${m.text()}`));
  page.on('pageerror', e => rec.pageErrors.push(String(e.message)));
  page.on('response', r => { if (r.status() >= 400) rec.failed.push(r.status() + ' ' + r.url()); });
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') rec.externalRequests.push(r.url());
  });

  const resp = await page.goto(url, { waitUntil: 'load' });
  rec.http = resp.status();
  rec.gl = await page.evaluate(() => {
    const c = document.createElement('canvas');
    const gl = c.getContext('webgl2');
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    return {
      vendor: ext ? gl.getParameter(ext.UNMASKED_VENDOR_WEBGL) : gl.getParameter(gl.VENDOR),
      renderer: ext ? gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER),
      version: gl.getParameter(gl.VERSION),
    };
  });
  await page.waitForFunction(() => window.__demo && window.__demo.ready === true, null, { timeout: 30000 });

  // 帧率采样 6 × 1 s（只作参考，不作性能基线）
  for (let i = 0; i < 6; i++) {
    const fps = await page.evaluate(() => new Promise(res => {
      let n = 0; const t0 = performance.now();
      const tick = () => { n++; if (performance.now() - t0 < 1000) requestAnimationFrame(tick); else res(n); };
      requestAnimationFrame(tick);
    }));
    rec.fpsSamples.push(fps + ' fps');
  }

  // 3 张关键帧：seek + 冻结 + 等 1.2 s（雨 / 反射进入稳定态）
  const shots = [
    ['shot1-advance.png', 4],
    ['shot2-crossing.png', 15],
    ['shot3-neon.png', 24],
  ];
  const analysis = {};
  for (const [file, t] of shots) {
    await page.evaluate((t) => { window.__demo.seek(t); window.__demo.pause(true); }, t);
    await new Promise(r => setTimeout(r, 1200));
    await page.screenshot({ path: path.join(SHOT_DIR, file) });
    const st = await page.evaluate(() => window.__demo.state());
    rec.perShot.push({ name: file.replace('.png', ''), t, drawCalls: st.dc, nan: st.nan });
    analysis[file] = await analyze(page, file);
    console.log(`${file}: dc=${st.dc} nan=${st.nan} meanLum=${analysis[file].mean_lum}`);
  }

  // A/B 对照：基线 shot2（t=15），逐个关掉效果再截图，最后恢复
  const baseB64 = fs.readFileSync(path.join(SHOT_DIR, 'shot2-crossing.png')).toString('base64');

  for (const [file, key] of [['ab-rain-off.png', 'rain'], ['ab-reflect-off.png', 'reflect'], ['ab-bloom-off.png', 'bloom']]) {
    await page.evaluate(() => { window.__demo.seek(15); window.__demo.pause(true); });
    await page.evaluate((k) => window.__demo.set(k, false), key);
    await new Promise(r => setTimeout(r, 1200));
    await page.screenshot({ path: path.join(SHOT_DIR, file) });
    analysis[file] = await abDiff(page, baseB64, file);
    await page.evaluate((k) => window.__demo.set(k, true), key);
    console.log(`${file}: changed=${analysis[file].pct_pixels_changed}%`);
  }

  rec.state = await page.evaluate(() => window.__demo.state());
  rec.check = await page.evaluate(() => window.__demo.check);
  await browser.close();
  server.close();

  fs.writeFileSync(path.join(SHOT_DIR, 'analysis.json'),
    JSON.stringify({ metric_definitions: {
      lum: '0.2126R + 0.7152G + 0.0722B（0-255，sRGB 近似）',
      lower_half: '像素行 [h/2, h)',
      colored_pixels: 'max(R,G,B) - min(R,G,B) > 50（通道极差超过 50/255 视为有彩色倾向）',
      ab_diff: '单像素三通道绝对差之和 > 2 记为变化像素',
      ab_base: 'shot2-crossing.png（t=15s）',
    }, ...analysis }, null, 2));
  fs.writeFileSync(path.join(SHOT_DIR, 'result.json'), JSON.stringify(rec, null, 2));

  const bad = rec.pageErrors.length || rec.failed.length || rec.externalRequests.length ||
    rec.perShot.some(s => s.nan > 0);
  console.log(`完成：关键帧 3 + A/B 3；pageerror ${rec.pageErrors.length} / 失败请求 ${rec.failed.length} / 外部请求 ${rec.externalRequests.length}`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('脚本异常：', e); process.exit(2); });
