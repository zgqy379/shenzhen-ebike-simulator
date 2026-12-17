// Web 高保真标杆街段（web/showcase）—— 自动化截图、消融与性能取证
//
//   cd web/checks && node capture-showcase.cjs
// 产物：验收/M0/Web标杆街段-20261217/*.png + result.json
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT_DIR = path.join(REPO_ROOT, '验收', 'M0', 'Web标杆街段-20261217');

// [文件名, 预设, 机位, 冻结时间, 特性覆盖, 说明]
const SHOTS = [
  ['01-雨夜霓虹-主视觉.png', 'night-rain', 'hero', 2.0, null, '雨夜霓虹主视觉：街景纵深、湿路平面反射、霓虹、雨幕、来车与主角电鸡'],
  ['02-雨夜霓虹-贴地积水.png', 'night-rain', 'low', 2.0, null, '贴地积水机位：路面微表面、水洼反射、路缘沟反光'],
  ['03-雨夜霓虹-霓虹仰视.png', 'night-rain', 'neon', 2.0, null, '霓虹仰视机位：左立面底商、竖向侧招、雨棚、空调机与阳台'],
  ['04-雨夜霓虹-电鸡道推进.png', 'night-rain', 'ride', 4.5, null, '电鸡道推进机位：沿电鸡道骑行的第一人称视角'],
  ['05-雨夜霓虹-主角电鸡近景.png', 'night-rain', 'scooter', 2.0, null, '主角电鸡后 3/4 近景：车体、骑手、外卖箱 GLB、尾灯与后视镜'],
  ['06-雨夜霓虹-主角电鸡前侧.png', 'night-rain', 'scooter-front', 2.0, null, '主角电鸡前侧近景：前盾、大灯、车把、前叉与车轮细节'],
  ['07-雨夜霓虹-来车近景.png', 'night-rain', 'car', 2.0, null, '来车近景：车头灯组、前脸、湿路反光与光锥'],
  ['08-黄昏雨后-主视觉.png', 'dusk-wet', 'hero', 2.0, null, '黄昏雨后主视觉：暖色低角度天光、长阴影、残留湿路反射'],
  ['09-黄昏雨后-贴地积水.png', 'dusk-wet', 'low', 2.0, null, '黄昏雨后贴地机位：暖色倒影与路缘细节'],
  ['10-晴日街景-主视觉.png', 'day-clear', 'hero', 2.0, null, '晴日街景主视觉：自然光、阴影、材质本色'],
  ['11-晴日街景-贴地积水.png', 'day-clear', 'low', 2.0, null, '晴日街景贴地机位：干燥路面与路缘、盲道、井盖'],
  ['12-消融-雨夜关雨幕.png', 'night-rain', 'hero', 2.0, { rain: false }, '消融：关闭雨幕与涟漪后的雨夜街景'],
  ['13-消融-雨夜关辉光.png', 'night-rain', 'hero', 2.0, { bloom: false }, '消融：关闭 Bloom 后的雨夜街景'],
  ['14-消融-雨夜关调色.png', 'night-rain', 'hero', 2.0, { grade: false }, '消融：关闭电影调色后的雨夜街景']
];

async function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const url = `http://127.0.0.1:${port}/web/showcase/index.html?preset=night-rain&cam=hero&paused=1&t=2`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const page = await browser.newPage({ viewport: { width: 1440, height: 810 } });
  const rec = { url, consoleErrors: [], consoleWarnings: [], pageErrors: [], externalRequests: [], failedResponses: [], requests: [] };
  page.on('console', m => {
    if (m.type() === 'error') rec.consoleErrors.push(m.text());
    if (m.type() === 'warning') rec.consoleWarnings.push(m.text());
  });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(r.status() + ' ' + r.url()); });
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') rec.externalRequests.push(r.url());
  });

  const shotsOut = [];
  let fatal = null;
  try {
    const t0 = Date.now();
    await page.goto(url, { waitUntil: 'load', timeout: 60000 });
    await page.waitForFunction(() => window.__showcase && window.__showcase.ready === true, null, { timeout: 90000 });
    rec.loadMs = Date.now() - t0;

    for (const [file, preset, cam, t, feats, label] of SHOTS) {
      await page.evaluate(([p, c, tt, ff]) => {
        const s = window.__showcase;
        s.setFeature('rain', true); s.setFeature('bloom', true); s.setFeature('grade', true); s.setFeature('shadows', true);
        s.setPreset(p);
        s.seek(tt);
        s.setCamera(c);
        if (ff) { for (const k of Object.keys(ff)) s.setFeature(k, ff[k]); }
      }, [preset, cam, t, feats || null]);
      await page.waitForTimeout(450);
      const st = await page.evaluate(() => window.__showcase.state());
      await page.screenshot({ path: path.join(OUT_DIR, file) });
      shotsOut.push({ file, preset, cam, t, feats: feats || null, label, state: { calls: st.calls, tris: st.tris, drawSize: st.drawSize } });
      console.log(`[shot] ${file}  calls=${st.calls} tris=${st.tris}`);
    }

    // 运行态性能（不暂停，真实 rAF 节奏）
    await page.evaluate(() => {
      const s = window.__showcase;
      s.setFeature('rain', true); s.setFeature('bloom', true); s.setFeature('grade', true); s.setFeature('shadows', true);
      s.setPreset('night-rain'); s.setCamera('hero'); s.setTime(2.0); s.setPaused(false);
    });
    await page.waitForTimeout(5000);
    const liveNight = await page.evaluate(() => window.__showcase.state());
    await page.screenshot({ path: path.join(OUT_DIR, '15-雨夜霓虹-运行态.png') });
    await page.evaluate(() => { window.__showcase.setPreset('day-clear'); });
    await page.waitForTimeout(4000);
    const liveDay = await page.evaluate(() => window.__showcase.state());
    await page.screenshot({ path: path.join(OUT_DIR, '16-晴日街景-运行态.png') });
    await page.evaluate(() => { window.__showcase.setPreset('dusk-wet'); });
    await page.waitForTimeout(4000);
    const liveDusk = await page.evaluate(() => window.__showcase.state());
    rec.live = {
      nightRain: { fps: liveNight.fps, calls: liveNight.calls, tris: liveNight.tris },
      duskWet: { fps: liveDusk.fps, calls: liveDusk.calls, tris: liveDusk.tris },
      dayClear: { fps: liveDay.fps, calls: liveDay.calls, tris: liveDay.tris },
      gpu: liveNight.gpu
    };
  } catch (e) {
    fatal = e.stack || String(e);
    try { await page.screenshot({ path: path.join(OUT_DIR, '_failure.png') }); } catch (_) { }
    try {
      const text = await page.evaluate(() => document.getElementById('loader-text') ? document.getElementById('loader-text').textContent : '');
      rec.loaderText = text;
    } catch (_) { }
  } finally {
    await browser.close();
    server.close();
  }

  const result = {
    ranAt: new Date().toISOString(),
    note: 'Web 端 Three.js 高保真标杆街段（web/showcase）自动化取证；非团结引擎/Windows 构建结果',
    fatal, loadMs: rec.loadMs || null, live: rec.live || null,
    shots: shotsOut,
    consoleErrors: rec.consoleErrors, consoleWarnings: rec.consoleWarnings, pageErrors: rec.pageErrors,
    externalRequests: rec.externalRequests, failedResponses: rec.failedResponses, loaderText: rec.loaderText || null
  };
  fs.writeFileSync(path.join(OUT_DIR, 'result.json'), JSON.stringify(result, null, 2));

  console.log('--- 汇总 ---');
  console.log(`加载 ${rec.loadMs || '?'} ms; 截图 ${shotsOut.length}/${SHOTS.length}`);
  console.log(`控制台错误 ${rec.consoleErrors.length} / 页面异常 ${rec.pageErrors.length} / 警告 ${rec.consoleWarnings.length} / 外部请求 ${rec.externalRequests.length} / 失败请求 ${rec.failedResponses.length}`);
  for (const e of rec.consoleErrors.slice(0, 12)) console.log('  ERR ' + e);
  for (const e of rec.pageErrors.slice(0, 12)) console.log('  PAGEERR ' + e);
  for (const e of rec.consoleWarnings.slice(0, 12)) console.log('  WARN ' + e);
  for (const e of rec.failedResponses.slice(0, 12)) console.log('  HTTP ' + e);
  for (const e of rec.externalRequests.slice(0, 12)) console.log('  EXT ' + e);
  if (rec.live) console.log(`运行态 fps：夜雨 ${rec.live.nightRain.fps.toFixed(1)} / 黄昏 ${rec.live.duskWet.fps.toFixed(1)} / 晴日 ${rec.live.dayClear.fps.toFixed(1)}；GPU=${rec.live.gpu}`);
  if (fatal) console.log('FATAL: ' + fatal);
  console.log('输出目录：' + OUT_DIR);
  const bad = fatal || rec.consoleErrors.length || rec.pageErrors.length || rec.externalRequests.length || rec.failedResponses.length || shotsOut.length !== SHOTS.length;
  process.exit(bad ? 1 : 0);
}

main().catch(e => { console.error(e); process.exit(2); });