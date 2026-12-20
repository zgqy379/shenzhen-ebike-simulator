// 2026-12-20 复核验证：R-01 违规循环弹卡扣款（W-14 修正：违规触发的 R01/R06 每局各只自动触发一次）
// 用法（仓库根）：node 验收/M0/录屏视觉审查-20261219/scripts/verify-violation-once.cjs --tag=r01
// 做法：经典线（play/index.html）关掉自动事件与碰撞，把车放到机动车道（x=2.0）持续骑 40 s，统计 R01 触发次数与钱包变化；
//       再把车放到非机动车道朝后骑（逆行）40 s，统计 R06 触发次数与钱包变化。
// 产物：验收/M0/录屏视觉审查-20261219/after/<tag>/result.json + r01-*.jpg
const { chromium } = require('../../../../web/checks/node_modules/playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require(path.resolve(__dirname, '../../../../web/checks/static-server.cjs'));

function arg(name, def) { const hit = process.argv.find(a => a.startsWith(`--${name}=`)); return hit ? hit.slice(name.length + 3) : def; }
const TAG = arg('tag', 'r01');
const OUT = path.join(REPO_ROOT, '验收', 'M0', '录屏视觉审查-20261219', 'after', TAG);
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function runViolation(page, { name, z, x, heading, seconds, expectId }) {
  const rec = { name, expectId, seconds, events: [], shots: [], samples: [] };
  await page.evaluate(({ z, x, heading }) => {
    window.__play.teleport(z, x); window.__play.setHeading(heading); window.__play.setSpeed(15);
  }, { z, x, heading });
  await page.keyboard.down('w');
  const t0 = Date.now();
  let shotTaken = false, openId = null;
  while (Date.now() - t0 < seconds * 1000) {
    const s = await page.evaluate(() => {
      const ev = window.__play.getEvent(); const g = window.__play.getState();
      return { ev, wallet: g.wallet, fines: g.fines, status: g.status, x: +g.x.toFixed(2), z: +g.z.toFixed(1), speed: +g.speed.toFixed(2), seen: g.violationSeen };
    });
    if (s.ev && s.ev.kind === 'choice') {
      if (openId !== s.ev.id) {
        openId = s.ev.id;
        rec.events.push({ id: s.ev.id, atSec: +((Date.now() - t0) / 1000).toFixed(1), walletBefore: s.wallet });
        if (!shotTaken && s.ev.id === expectId) {
          shotTaken = true;
          await page.screenshot({ path: path.join(OUT, `${name}-card.jpg`), type: 'jpeg', quality: 88 });
          rec.shots.push(`${name}-card.jpg`);
        }
      }
      await sleep(700);
      await page.evaluate(() => window.__play.choose(0));
      const last = rec.events[rec.events.length - 1];
      if (last && !last.resolvedAt) {
        const a = await page.evaluate(() => { const g = window.__play.getState(); return { wallet: g.wallet, fines: g.fines }; });
        last.resolvedAt = +((Date.now() - t0) / 1000).toFixed(1); last.walletAfter = a.wallet; last.fines = a.fines;
      }
    } else if (s.ev && s.ev.kind === 'auto') {
      if (openId !== s.ev.id + ':auto') {
        openId = s.ev.id + ':auto';
        // R06 在 config 里无选项：直接按自动横幅结算（立即扣款），这里同样记为一次触发
        const g = await page.evaluate(() => { const a = window.__play.getState(); return { wallet: a.wallet, fines: a.fines }; });
        rec.events.push({ id: s.ev.id, kind: 'auto', atSec: +((Date.now() - t0) / 1000).toFixed(1), walletAfter: g.wallet, fines: g.fines, resolvedAt: +((Date.now() - t0) / 1000).toFixed(1) });
      }
    } else if (!s.ev) openId = null;
    if (rec.samples.length < 400) rec.samples.push({ t: +((Date.now() - t0) / 1000).toFixed(1), x: s.x, z: s.z, speed: s.speed, wallet: s.wallet });
    await sleep(250);
  }
  await page.keyboard.up('w');
  const end = await page.evaluate(() => { const g = window.__play.getState(); return { wallet: g.wallet, fines: g.fines, status: g.status, seen: g.violationSeen, eventsResolved: g.eventsResolved }; });
  rec.end = end;
  // 压缩采样：每 5 s 留一点，便于看车确实一直待在违规位置
  rec.samples = rec.samples.filter((_, i) => i % 20 === 0);
  return rec;
}

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const url = `http://127.0.0.1:${port}/web/play/index.html?seed=20261217&nosw=1`;
  const browser = await chromium.launch({ channel: process.env.PW_CHANNEL || 'msedge', headless: true, args: ['--enable-gpu', '--ignore-gpu-blocklist', '--mute-audio'] });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await ctx.newPage();
  const errs = [];
  page.on('pageerror', e => errs.push('pageerror: ' + String(e && e.message || e)));
  page.on('console', m => { if (m.type() === 'error') errs.push('console.error: ' + m.text()); });
  const out = { tag: TAG, errs, runs: [] };
  try {
    await page.goto(url, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });
    await sleep(1200);
    await page.click('#btn-start', { timeout: 20000 });
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); });
    await sleep(1200);
    // 1) 机动车道（S3 主干道段 z=-300，x=2.0 > bikeLaneR+0.15=-5.6）
    const r01 = await runViolation(page, { name: 'r01-motorlane', z: -300, x: 2.0, heading: 0, seconds: 40, expectId: 'R01' });
    out.runs.push(r01);
    await sleep(1500);
    // 2) 非机动车道逆行（x=-7.0，朝后 heading=π）
    const r06 = await runViolation(page, { name: 'r06-wrongway', z: -250, x: -7.0, heading: Math.PI, seconds: 40, expectId: 'R06' });
    out.runs.push(r06);
    // 3) 断言
    const ck = [];
    ck.push({ check: 'R01 只触发一次（40 s 持续在机动车道）', pass: r01.events.filter(e => e.id === 'R01').length === 1, got: r01.events.map(e => e.id) });
    ck.push({ check: 'R01 后钱包只扣一次 50', pass: r01.events.filter(e => e.id === 'R01').length >= 1 ? r01.events[0].walletAfter === r01.events[0].walletBefore - 50 && r01.end.wallet === r01.events[0].walletAfter : false, got: { before: r01.events[0] && r01.events[0].walletBefore, after: r01.events[0] && r01.events[0].walletAfter, end: r01.end.wallet, fines: r01.end.fines } });
    ck.push({ check: 'R06 只触发一次（40 s 持续逆行）', pass: r06.events.filter(e => e.id === 'R06').length === 1, got: r06.events.map(e => e.id) });
    ck.push({ check: 'R06 全程只扣一次 50', pass: r06.end.wallet === r01.end.wallet - 50 && r06.end.fines === r01.end.fines + 1, got: { walletBefore: r01.end.wallet, walletEnd: r06.end.wallet, finesBefore: r01.end.fines, finesEnd: r06.end.fines } });
    out.checks = ck;
    out.pass = ck.every(c => c.pass);
    out.errs = errs;
  } catch (e) { out.error = String(e && e.stack || e); }
  fs.writeFileSync(path.join(OUT, 'result.json'), JSON.stringify(out, null, 2));
  await browser.close(); server.close();
  console.log(JSON.stringify({ tag: out.tag, errs: out.errs, checks: out.checks, pass: out.pass, error: out.error, runs: out.runs.map(r => ({ name: r.name, events: r.events, end: r.end, s0: r.samples.slice(0, 3), sN: r.samples.slice(-2) })) }, null, 1));
  process.exit(out.error || !out.pass ? 1 : 0);
})();