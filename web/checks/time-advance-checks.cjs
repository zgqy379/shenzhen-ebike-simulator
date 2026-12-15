// 时段连续推进实验台 · 自动检查（自带静态服务器，仓库根挂载）
//
//   cd web/checks && node time-advance-checks.cjs
//
// 结果写 time-advance-result.json；任一项失败退出码 1。

const { chromium } = require('playwright-core');
const fs = require('fs');
const path = require('path');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT = path.join(__dirname, 'time-advance-result.json');

const results = [];
function record(name, ok, detail) {
  results.push({ name, ok, detail });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}  — ${detail}`);
}

(async () => {
  const { server, port } = await startServer();
  const url = `http://127.0.0.1:${port}/web/experiments/time-advance/index.html`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const page = await browser.newPage({ viewport: { width: 1024, height: 720 } });
  const consoleErrors = [], consoleWarnings = [], pageErrors = [], external = [], failed = [];
  page.on('console', m => {
    if (m.type() === 'error') consoleErrors.push(m.text());
    if (m.type() === 'warning') consoleWarnings.push(m.text());
  });
  page.on('pageerror', e => pageErrors.push(String(e.message)));
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') external.push(r.url());
  });
  page.on('response', r => { if (r.status() >= 400) failed.push(r.status() + ' ' + r.url()); });

  const t0 = Date.now();
  const resp = await page.goto(url, { waitUntil: 'load' });
  record('检查1 页面加载无 404 / 5xx', resp.status() < 400, `HTTP ${resp.status()}，${Date.now() - t0} ms`);

  await page.waitForFunction(() => window.__lab && window.__lab.ready === true, null, { timeout: 30000 });
  record('检查2 无未捕获异常', pageErrors.length === 0, `${pageErrors.length} 个未捕获异常`);
  record('检查3 控制台无 error / warning', consoleErrors.length === 0 && consoleWarnings.length === 0,
    `${consoleErrors.length} error / ${consoleWarnings.length} warning`);
  record('检查4 零外部请求（离线可跑）', external.length === 0, `${external.length} 外部请求`);
  record('检查5 页面显式标注「不是引擎渲染结果」',
    await page.evaluate(() => document.body.textContent.includes('不是引擎渲染结果')),
    '页面含免责标注');
  record('检查6 列出待引擎侧标定的视觉参数（≥5 条）',
    await page.evaluate(() => document.querySelectorAll('#todo-list li').length >= 5),
    `${await page.evaluate(() => document.querySelectorAll('#todo-list li').length)} 条待引擎标定`);
  record('检查7 面板与入口为中文',
    await page.evaluate(() => {
      const txt = document.querySelector('.panel').textContent;
      return txt.includes('时间轴') && txt.includes('路面态') && txt.includes('播放');
    }), '面板全中文，时间轴 / 路面 / 播放齐全');

  // 关键帧命中：17:30 = dusk 帧、19:30 = night 帧（数值与对照实验台一致）
  const dusk = await page.evaluate(() => {
    window.__lab.setTime(17.5);
    return window.__lab.state().params;
  });
  record('检查8 17:30 命中 dusk 关键帧',
    Math.abs(dusk.exposure - 1.12) < 1e-6 && Math.abs(dusk.fogDensity - 0.0135) < 1e-6 &&
    Math.abs(dusk.bloomStrength - 0.5) < 1e-6 && Math.abs(dusk.lampIntensity - 0.5) < 1e-6 &&
    Math.abs(dusk.neonIntensity - 0.7) < 1e-6,
    `曝光 ${dusk.exposure} / 雾 ${dusk.fogDensity} / Bloom ${dusk.bloomStrength} / 路灯 ${dusk.lampIntensity} / 霓虹 ${dusk.neonIntensity}`);

  const night = await page.evaluate(() => {
    window.__lab.setTime(19.5);
    return window.__lab.state().params;
  });
  record('检查9 19:30 命中 night 关键帧',
    Math.abs(night.exposure - 1.3) < 1e-6 && Math.abs(night.fogDensity - 0.0255) < 1e-6 &&
    Math.abs(night.bloomStrength - 0.85) < 1e-6 && Math.abs(night.lampIntensity - 1.0) < 1e-6 &&
    Math.abs(night.neonIntensity - 1.0) < 1e-6,
    `曝光 ${night.exposure} / 雾 ${night.fogDensity} / Bloom ${night.bloomStrength} / 路灯 ${night.lampIntensity} / 霓虹 ${night.neonIntensity}`);

  // 18:30 蓝调是独立锚点（不是 dusk/night 的中点）
  const blue = await page.evaluate(() => {
    window.__lab.setTime(18.5);
    return window.__lab.state().params;
  });
  const midExposure = (1.12 + 1.3) / 2;
  record('检查10 18:30 蓝调为独立锚点（非中点插值）',
    Math.abs(blue.exposure - 1.2) < 1e-6 && Math.abs(blue.gradeSat - 1.25) < 1e-6 &&
    Math.abs(blue.lampIntensity - 0.75) < 1e-6 && Math.abs(blue.neonIntensity - 0.85) < 1e-6 &&
    Math.abs(blue.exposure - midExposure) > 1e-6,
    `曝光 ${blue.exposure}（dusk/night 中点应为 ${midExposure.toFixed(2)}）/ 调色饱和 ${blue.gradeSat} / 路灯 ${blue.lampIntensity} / 霓虹 ${blue.neonIntensity}`);

  // 时间钳制
  const clamped = await page.evaluate(() => {
    window.__lab.setTime(15);
    const lo = window.__lab.hour();
    window.__lab.setTime(22);
    const hi = window.__lab.hour();
    return { lo, hi };
  });
  record('检查11 时间钳制在 16:00–21:00', clamped.lo === 16 && clamped.hi === 21,
    `setTime(15) → ${clamped.lo}；setTime(22) → ${clamped.hi}`);

  // 播放推进
  const adv = await page.evaluate(async () => {
    window.__lab.setTime(17.5);
    window.__lab.pause();
    window.__lab.play();
    await new Promise(r => setTimeout(r, 1000));
    const h = window.__lab.hour();
    window.__lab.pause();
    return { h, playing: window.__lab.playing() };
  });
  record('检查12 播放推进时间单调增加', adv.h > 17.5 && adv.playing === false,
    `播放 1 s 后 hour = ${adv.h.toFixed(3)}（速度 1x = 1 游戏分钟/真实秒）`);

  // 路面切换
  const roadState = await page.evaluate(() => {
    window.__lab.setRoad('storm');
    const s = window.__lab.state();
    const rain = window.__lab.rendererState().rainInstances;
    window.__lab.setRoad('dry');
    return { wetness: s.params.wetness, rain };
  });
  record('检查13 路面态切换生效（暴雨 → 满湿全雨）',
    roadState.wetness === 1 && roadState.rain === 9000,
    `湿度 ${roadState.wetness} / 雨实例 ${roadState.rain}`);

  // 倍率滑块
  const mult = await page.evaluate(() => {
    window.__lab.setTime(19.5);
    const eff = window.__lab.setParam('neon', 2);
    const rs = window.__lab.rendererState();
    window.__lab.setParam('neon', 1);
    return { eff, bloom: rs.bloomStrength };
  });
  record('检查14 倍率滑块实时生效（霓虹 ×2）',
    mult.eff === '2.00' && Math.abs(mult.bloom - 0.85) < 1e-6,
    `生效值 ${mult.eff}（霓虹 ×2 不改 Bloom，Bloom 仍为 ${mult.bloom}）`);

  // 帧缓冲与参数有限性
  const check = await page.evaluate(() => window.__lab.check);
  record('检查15 帧缓冲无 NaN / Inf', check.nonFiniteSamples === 0 && check.ok,
    `采样 ${check.sampled} 个，非有限 ${check.nonFiniteSamples}`);
  const finite = await page.evaluate(() => {
    const p = window.__lab.state().params;
    return Object.values(p).every(v => typeof v !== 'number' || Number.isFinite(v));
  });
  record('检查16 全部生效参数为有限值', finite, '全部有限');

  // 无横向溢出
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth <= 1024);
  record('检查17 页面无横向溢出', overflow, `scrollWidth ${await page.evaluate(() => document.documentElement.scrollWidth)} ≤ 1024`);

  // 15 组合（5 关键帧 × 3 路面）均可渲染
  const combos = await page.evaluate(async () => {
    const hours = [16.0, 17.5, 18.5, 19.5, 21.0];
    const roads = ['dry', 'wet', 'storm'];
    let bad = [];
    for (const h of hours) {
      window.__lab.setTime(h);
      for (const r of roads) {
        window.__lab.setRoad(r);
        await new Promise(res => requestAnimationFrame(() => res()));
        const c = window.__lab.check;
        if (!c || !c.ok || c.nonFiniteSamples > 0) bad.push(`${h}/${r}`);
      }
    }
    window.__lab.setTime(17.5);
    window.__lab.setRoad('dry');
    return { bad, total: hours.length * roads.length };
  });
  record('检查18 十五种组合（5 时间 × 3 路面）均可渲染且不报错',
    combos.bad.length === 0, `${combos.total - combos.bad.length}/${combos.total} 通过` +
    (combos.bad.length ? `，失败：${combos.bad.join(', ')}` : ''));

  await browser.close();
  server.close();

  const failedCount = results.filter(r => !r.ok).length;
  fs.writeFileSync(OUT, JSON.stringify({
    target: url, ranAt: new Date().toISOString(), total: results.length,
    passed: results.length - failedCount, failed: failedCount, results,
  }, null, 2));
  console.log(`\n${results.length - failedCount}/${results.length} 通过，结果写入 ${OUT}`);
  process.exit(failedCount ? 1 : 0);
})().catch(e => { console.error('脚本异常：', e); process.exit(2); });
