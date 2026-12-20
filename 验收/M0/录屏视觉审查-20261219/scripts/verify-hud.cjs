// 2026-12-19 修复验证：W-11 钱包欠费口径 + W-12 HUD 对比度（play 成品线，1440×810）
// 用法（仓库根）：node 验收/M0/录屏视觉审查-20261219/scripts/verify-hud.cjs --tag=wip-hud
// 产物：验收/M0/录屏视觉审查-20261219/after/<tag>/hud-*.jpg + result.json
const { chromium } = require('../../../../web/checks/node_modules/playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require(path.resolve(__dirname, '../../../../web/checks/static-server.cjs'));

function arg(name, def) { const hit = process.argv.find(a => a.startsWith(`--${name}=`)); return hit ? hit.slice(name.length + 3) : def; }
const TAG = arg('tag', 'wip-hud');
const OUT = path.join(REPO_ROOT, '验收', 'M0', '录屏视觉审查-20261219', 'after', TAG);
const sleep = ms => new Promise(r => setTimeout(r, ms));

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const url = `http://127.0.0.1:${port}/web/play/index.html?seed=20261217&nosw=1`;
  const browser = await chromium.launch({ channel: process.env.PW_CHANNEL || 'msedge', headless: true, args: ['--enable-gpu', '--ignore-gpu-blocklist'] });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  const errs = [];
  page.on('pageerror', e => errs.push('pageerror: ' + String(e && e.message || e)));
  page.on('console', m => { if (m.type() === 'error') errs.push('console.error: ' + m.text()); });
  const out = { tag: TAG, errs, steps: [] };
  try {
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });
    await sleep(1200);
    await page.click('#btn-start', { timeout: 20000 });
    await page.evaluate(() => window.__play.setAutoEvents(false));
    await sleep(1500);
    // 1) 正常 HUD（键位提示条在 12 s 内可见）：W-12 对比度
    const hud0 = await page.evaluate(() => {
      const w = document.getElementById('wallet'), hb = document.querySelector('.hint-bar'), ib = document.querySelector('.icon-btn');
      const cs = (e) => { const s = getComputedStyle(e); return { color: s.color, bg: s.backgroundColor, fontSize: s.fontSize, fontWeight: s.fontWeight, opacity: s.opacity, visible: s.display !== 'none' && s.visibility !== 'hidden' }; };
      return { walletText: w.textContent, walletClass: w.className, wallet: cs(w), hint: hb ? { text: hb.textContent.slice(0, 24), faded: document.body.classList.contains('keys-faded'), ...cs(hb) } : null, iconBtn: ib ? cs(ib) : null };
    });
    out.steps.push({ step: 'hud-normal', ...hud0 });
    await page.screenshot({ path: path.join(OUT, 'hud-1-normal.jpg'), type: 'jpeg', quality: 90 });

    // 2) 触发两次逆行罚款 R06：50 → 0 → -50（欠费）
    for (let i = 0; i < 2; i++) {
      const r = await page.evaluate(() => { const ok = window.__play.triggerEvent('R06'); return ok; });
      await sleep(600);
      const st = await page.evaluate(() => { const g = window.__play.getState(); return { wallet: g.wallet, fines: g.fines, status: g.status }; });
      out.steps.push({ step: 'fine-' + (i + 1), ok: r !== undefined, ...st });
    }
    await sleep(900);
    const hud1 = await page.evaluate(() => {
      const w = document.getElementById('wallet'); const s = getComputedStyle(w);
      return { walletText: w.textContent, walletClass: w.className, color: s.color, fontSize: s.fontSize, title: w.title, state: (() => { const g = window.__play.getState(); return { wallet: g.wallet, fines: g.fines }; })() };
    });
    out.steps.push({ step: 'hud-debt', ...hud1 });
    await page.screenshot({ path: path.join(OUT, 'hud-2-debt.jpg'), type: 'jpeg', quality: 90 });

    // 3) 到家结算：push-home 结局 + 钱包文案
    await page.evaluate(() => window.__play.finish());
    await sleep(1800);
    const res = await page.evaluate(() => {
      const r = document.getElementById('result'); const sub = document.getElementById('result-sub');
      const stats = [...document.querySelectorAll('#result-stats .result-stat')].map(e => e.textContent.trim());
      return { resultHidden: r ? r.classList.contains('hidden') : null, sub: sub ? sub.textContent : '', stats, title: r ? r.querySelector('h1,h2,.result-title')?.textContent : null };
    });
    out.steps.push({ step: 'result', ...res });
    await page.screenshot({ path: path.join(OUT, 'hud-3-result.jpg'), type: 'jpeg', quality: 90 });
  } catch (e) { out.error = String(e && e.stack || e); }
  out.errs = errs;
  fs.writeFileSync(path.join(OUT, 'result.json'), JSON.stringify(out, null, 2));
  await browser.close(); server.close();
  console.log(JSON.stringify(out, null, 1));
  process.exit(out.error ? 1 : 0);
})();