// 迭代 3：低端 / 移动 GPU 性能探测（保守版，硬超时，失败如实写 unsupported，不编造数据）
// 用法：node low-gpu-probe-iter3.cjs
const fs = require('fs');
const path = require('path');
const { chromium } = require('playwright-core');
const { startServer, REPO_ROOT } = require('./static-server.cjs');

const OUT = path.join(REPO_ROOT, '验收', 'M0', '迭代闭环', 'low-gpu-probe.json');
const HARD_MS = 55000;
const rec = { ranAt: new Date().toISOString(), status: 'pending', method: 'msedge headless + CDP CPU 4x throttle + SwiftShader (--use-angle=swiftshader) 采样 rAF', probes: {}, notes: [] };
let server = null, browser = null, finished = false;
function finish(code) {
  if (finished) return; finished = true;
  try { fs.mkdirSync(path.dirname(OUT), { recursive: true }); fs.writeFileSync(OUT, JSON.stringify(rec, null, 2) + '\n'); } catch (e) {}
  try { if (browser) browser.close().catch(() => {}); } catch (e) {}
  try { if (server) server.close(); } catch (e) {}
  setTimeout(() => process.exit(code || 0), 300);
}
setTimeout(() => {
  rec.status = 'timeout';
  rec.notes.push(`总耗时超过 ${HARD_MS}ms，强制结束；已完成的探测见 probes，其余记未验证`);
  finish(0);
}, HARD_MS).unref();

async function sample(page, ms) {
  return page.evaluate((dur) => new Promise((resolve) => {
    const ts = []; let start = 0;
    function tick(t) {
      if (!start) start = t;
      ts.push(t);
      if (t - start < dur) requestAnimationFrame(tick);
      else {
        const ds = []; for (let i = 1; i < ts.length; i++) ds.push(ts[i] - ts[i - 1]);
        const sorted = [...ds].sort((a, b) => a - b);
        const span = (ts[ts.length - 1] - ts[0]) / 1000;
        resolve({ frames: ts.length, seconds: +span.toFixed(2), avgFps: +(ds.length / span).toFixed(1), p95ms: +(sorted[Math.floor(sorted.length * 0.95)] || 0).toFixed(1), maxMs: +(sorted[sorted.length - 1] || 0).toFixed(1) });
      }
    }
    requestAnimationFrame(tick);
  }), ms);
}

(async () => {
  const { server: srv, port } = await startServer(REPO_ROOT);
  server = srv;
  const base = `http://127.0.0.1:${port}`;
  // 1) 正常 GPU 渲染器信息 + 基线帧率
  try {
    browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--enable-gpu'] });
    const page = await browser.newPage({ viewport: { width: 1440, height: 810 } });
    await page.goto(`${base}/web/play/city.html?nosw=1`, { waitUntil: 'load', timeout: 30000 });
    await page.waitForFunction(() => window.__city && window.__city.ready, null, { timeout: 30000 });
    const gpu = await page.evaluate(() => { try { const c = document.createElement('canvas'); const gl = c.getContext('webgl2') || c.getContext('webgl'); const ext = gl && gl.getExtension('WEBGL_debug_renderer_info'); return ext ? { renderer: gl.getParameter(ext.UNMASKED_RENDERER_WEBGL), vendor: gl.getParameter(ext.UNMASKED_VENDOR_WEBGL) } : { renderer: 'unknown' }; } catch (e) { return { error: String(e) }; } });
    await page.click('#btn-start').catch(() => {});
    await new Promise(r => setTimeout(r, 1200));
    const baseSample = await sample(page, 4000);
    rec.probes.desktopGpu = { gpu, fps: baseSample };
    await page.close();
    await browser.close(); browser = null;
  } catch (e) { rec.probes.desktopGpu = { error: String(e).slice(0, 300) }; rec.notes.push('桌面 GPU 基线探测失败：' + String(e).slice(0, 160)); try { if (browser) await browser.close(); } catch (_) {} browser = null; }

  // 2) 低端近似：SwiftShader 软件渲染 + 4x CPU 节流，限制在 18s 内完成
  try {
    browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu'] });
    const ctx = await browser.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true });
    const page = await ctx.newPage();
    const cdp = await ctx.newCDPSession(page);
    await page.goto(`${base}/web/play/city.html?nosw=1&touch=1`, { waitUntil: 'domcontentloaded', timeout: 20000 });
    await page.waitForFunction(() => window.__city && window.__city.ready, null, { timeout: 20000 });
    const gpu = await page.evaluate(() => { try { const c = document.createElement('canvas'); const gl = c.getContext('webgl2') || c.getContext('webgl'); const ext = gl && gl.getExtension('WEBGL_debug_renderer_info'); return ext ? { renderer: gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) } : { renderer: 'unknown' }; } catch (e) { return { error: String(e) }; } });
    await cdp.send('Emulation.setCPUThrottlingRate', { rate: 4 });
    await page.tap('#btn-start').catch(() => {});
    await new Promise(r => setTimeout(r, 1500));
    const s = await Promise.race([sample(page, 5000), new Promise((_, rej) => setTimeout(() => rej(new Error('sample timeout 14s')), 14000))]);
    rec.probes.softwareLowEnd = { gpu, throttle: '4x CPU + SwiftShader', fps: s };
    rec.status = 'measured';
    rec.notes.push('softwareLowEnd 为 MS Edge headless SwiftShader 软件渲染 + 4x CPU 节流的近似值，不等同真实低端手机帧率；真机帧率仍属未验证项');
    await browser.close(); browser = null;
  } catch (e) {
    rec.probes.softwareLowEnd = { error: String(e).slice(0, 300) };
    rec.notes.push('SwiftShader 低端近似探测未取得数据（超时/启动失败），低端与移动真机帧率记为未验证');
    rec.status = rec.status === 'pending' ? 'partial' : rec.status;
    try { if (browser) await browser.close(); } catch (_) {}
  }
  if (rec.status === 'pending') rec.status = 'partial';
  finish(0);
})();