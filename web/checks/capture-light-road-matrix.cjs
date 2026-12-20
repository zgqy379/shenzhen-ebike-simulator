// 三态光照 × 干湿路面对照实验台 —— 截图取证。
//
//   cd web/checks && node capture-light-road-matrix.cjs
// 产物：web/experiments/light-road-matrix/screenshots/*.png + result.json
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT_DIR = path.join(REPO_ROOT, 'web', 'experiments', 'light-road-matrix', 'screenshots');

// [文件名, 光照态, 路面态, 机位, 说明]
const SHOTS = [
  ['01-晴-干地.png', 'clear', 'dry', 'street', '晴 × 干地：强对比、长阴影、哑光路面'],
  ['02-晴-雨后湿地.png', 'clear', 'wet', 'street', '晴 × 雨后湿地：白天的湿润反光'],
  ['03-黄昏-干地.png', 'dusk', 'dry', 'street', '黄昏 × 干地：低角度暖光、长影'],
  ['04-黄昏-雨后湿地.png', 'dusk', 'wet', 'street', '黄昏 × 雨后湿地：暖光 + 霓虹初亮'],
  ['05-夜-干地.png', 'night', 'dry', 'street', '夜 × 干地：路灯与霓虹主导，路面反光弱'],
  ['06-夜-雨后湿地.png', 'night', 'wet', 'street', '夜 × 雨后湿地：湿地霓虹倒影'],
  ['07-夜-暴雨积水.png', 'night', 'storm', 'street', '夜 × 暴雨积水：雨幕、积水涟漪、能见度下降'],
  ['08-主视觉-雨夜霓虹.png', 'night', 'storm', 'neon', '主视觉：雨夜霓虹招牌 + 湿地倒影（霓虹仰视机位）'],
  ['09-主视觉-雨夜霓虹路口.png', 'night', 'wet', 'cross', '主视觉：雨夜霓虹路口俯瞰'],
  ['10-黄昏-暴雨积水.png', 'dusk', 'storm', 'cross', '黄昏 × 暴雨积水：雾化远景'],
];

async function shoot(browser, url, out, label, cfg) {
  const rec = { label, out, consoleErrors: [], consoleWarnings: [], externalRequests: [], failedResponses: [] };
  const page = await browser.newPage({ viewport: { width: 1440, height: 810 } });
  page.on('console', m => {
    if (m.type() === 'error') rec.consoleErrors.push(m.text());
    if (m.type() === 'warning') rec.consoleWarnings.push(m.text());
  });
  page.on('pageerror', e => rec.consoleErrors.push('pageerror: ' + e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(r.status() + ' ' + r.url()); });
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') rec.externalRequests.push(r.url());
  });
  await page.goto(url, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__lab && window.__lab.ready, null, { timeout: 30000 });
  // 冻结时间轴（雨与涟漪在动，截图必须冻结才能逐张对比）
  await page.evaluate(() => window.__lab.setPaused(true));
  await page.evaluate(([l, r, v]) => {
    window.__lab.setLighting(l, true);
    window.__lab.setRoad(r, true);
    window.__lab.setView(v);
  }, [cfg.lighting, cfg.road, cfg.view]);
  await page.waitForTimeout(1600);   // 等机位过渡走完并稳定若干帧
  const st = await page.evaluate(() => window.__lab.state());
  rec.state = { lighting: st.lighting, road: st.road, view: st.view, fps: st.fps, drawCalls: st.drawCalls, triangles: st.triangles, nonFiniteSamples: st.nonFiniteSamples };
  await page.screenshot({ path: path.join(OUT_DIR, out) });
  await page.close();
  return rec;
}

(async () => {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/experiments/light-road-matrix/index.html`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const recs = [];
  for (const [out, lighting, road, view, label] of SHOTS) {
    recs.push(await shoot(browser, base, out, label, { lighting, road, view }));
  }
  await browser.close();
  server.close();

  fs.writeFileSync(path.join(OUT_DIR, 'result.json'), JSON.stringify({
    ranAt: new Date().toISOString(),
    note: 'web 端视觉与观感实验台截图，非引擎渲染结果',
    combos: SHOTS.map(s => ({ file: s[0], lighting: s[1], road: s[2], view: s[3], label: s[4] })),
    records: recs
  }, null, 2));

  let bad = 0;
  for (const r of recs) {
    const s = r.state || {};
    console.log(`${r.out}  ${r.label}  | error ${r.consoleErrors.length} / warning ${r.consoleWarnings.length} / 外部请求 ${r.externalRequests.length} / 失败请求 ${r.failedResponses.length} | fps ${s.fps} / dc ${s.drawCalls} / tri ${s.triangles} / NaN ${s.nonFiniteSamples}`);
    for (const e of r.consoleErrors.concat(r.consoleWarnings)) { console.log('   ' + e); bad++; }
    if (r.consoleErrors.length || r.consoleWarnings.length || r.externalRequests.length || r.failedResponses.length) bad++;
  }
  console.log(`截图已写入 ${OUT_DIR}`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('脚本异常：', e); process.exit(2); });
