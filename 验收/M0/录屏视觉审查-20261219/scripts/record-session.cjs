// 录屏取证脚本：用 Playwright recordVideo 录制 web/play 成品线的真实游玩过程（只取证，不改游戏逻辑）。
//
// 用法（在仓库根执行）：
//   node web/checks/record-session.cjs --mode=classic --seconds=170 --tag=web-classic
//   node web/checks/record-session.cjs --mode=city    --seconds=60  --tag=web-city
//   node web/checks/record-session.cjs --mode=classic --seconds=35  --tag=web-night-rain --query=weather=night-rain
// 可选：--out=<目录>（默认 验收/M0/录屏视觉审查-20261219/raw）、--seed=、--dpr=、--headed=1
// 产物：<out>/<tag>.webm（Playwright 原始录屏）、<out>/<tag>.timeline.json（逐秒状态时间线，供审查定位）
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

function arg(name, def) {
  const hit = process.argv.find(a => a.startsWith(`--${name}=`));
  return hit ? hit.slice(name.length + 3) : def;
}
const MODE = arg('mode', 'classic');
const SECONDS = parseFloat(arg('seconds', MODE === 'city' ? '60' : '170'));
const TAG = arg('tag', `web-${MODE}`);
const OUT = path.resolve(REPO_ROOT, arg('out', path.join('验收', 'M0', '录屏视觉审查-20261219', 'raw')));
const EXTRA_QUERY = arg('query', '');
const SEED = arg('seed', '20261217');
const HEADED = arg('headed', '0') === '1';
const STEER = arg('steer', '1') === '1';
const JUMP = arg('jump', '0') === '1';   // 未跑完全程时，结尾用调试 API 跳到 S4 / S5 起点补录各一段
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const sleep = ms => new Promise(r => setTimeout(r, ms));
const LAUNCH_ARGS = ['--enable-gpu', '--ignore-gpu-blocklist',
  ...(process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean)];

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}`;
  const q = MODE === 'city'
    ? `seed=${SEED}&nosw=1${EXTRA_QUERY ? '&' + EXTRA_QUERY : ''}`
    : `seed=${SEED}&nosw=1${EXTRA_QUERY ? '&' + EXTRA_QUERY : ''}`;
  const url = `${base}/web/play/${MODE === 'city' ? 'city.html' : 'index.html'}?${q}`;

  const browser = await chromium.launch({ channel: CHANNEL, headless: !HEADED, args: LAUNCH_ARGS });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 810 }, recordVideo: { dir: OUT, size: { width: 1440, height: 810 } } });
  const page = await ctx.newPage();
  const errs = [];
  page.on('pageerror', e => errs.push('pageerror: ' + String(e && e.message || e)));
  page.on('console', m => { if (m.type() === 'error') errs.push('console.error: ' + m.text()); });
  page.on('requestfailed', r => errs.push('requestfailed: ' + r.url()));

  const timeline = [];
  let t0 = Date.now();
  const mark = (kind, extra = {}) => timeline.push({ t: +((Date.now() - t0) / 1000).toFixed(2), kind, ...extra });

  await page.goto(url, { waitUntil: 'load', timeout: 120000 });
  if (MODE === 'city') await page.waitForFunction(() => window.__city && (window.__city.ready === true || window.__city.error), null, { timeout: 180000 });
  else await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });

  const info = await page.evaluate((mode) => {
    const api = mode === 'city' ? window.__city : window.__play;
    try { return { stats: api.stats(), hud: api.getHud() }; } catch (e) { return { error: String(e) }; }
  }, MODE);
  mark('ready', info);
  await sleep(1600); // 开始界面停留，录入菜单画面

  const tStart = Date.now();
  t0 = Date.now();
  await page.click('#btn-start', { timeout: 20000 });
  await sleep(300);
  mark('start');
  await page.keyboard.down('w');

  // 轻量转向动作：只做小幅车道内摆动，让倾角/镜头有变化可看，不刻意撞路缘
  const steerAt = [16, 34, 52, 70, 88, 106, 124, 142];
  const steerDone = new Set();
  const handled = new Set();
  let cardOpen = false;
  let lastSection = null, lastRule = '', lastPush = null, lastEventId = null, ended = false, endT = null;
  let lastSample = 0;
  while (Date.now() - tStart < SECONDS * 1000) {
    const s = await page.evaluate((mode) => {
      const api = mode === 'city' ? window.__city : window.__play;
      const hud = api.getHud();
      let ev = null, st = null;
      try { st = api.getState(); } catch (e) {}
      try {
        if (mode === 'city') {
          const dlg = (st && st.dialogue) || (hud && hud.dialogue) || null;
          const enc = st && st.encounter ? st.encounter : null;
          if (dlg) ev = { kind: 'dialogue', id: dlg };
          else if (enc) ev = { kind: 'encounter', id: enc };
        } else ev = api.getEvent();
      } catch (e) {}
      let stats = null; try { stats = api.stats(); } catch (e) {}
      return { hud, ev, st, stats };
    }, MODE);
    const hud = s.hud || {};
    const now = (Date.now() - tStart) / 1000;

    if (MODE !== 'city') {
      if (hud.section && hud.section !== lastSection) { lastSection = hud.section; mark('section', { section: hud.section, zone: hud.routeZone, limitHint: hud.routeHint }); }
      if (hud.pushOn !== lastPush) { lastPush = hud.pushOn; mark('pushMode', { on: hud.pushOn }); }
      if ((hud.ruleWarn || '') !== lastRule) { lastRule = hud.ruleWarn || ''; if (lastRule) mark('ruleWarn', { text: lastRule }); }
    }
    if (s.ev) {
      if (s.ev.id !== lastEventId) { lastEventId = s.ev.id; mark('event', { kind: s.ev.kind, id: s.ev.id, title: s.ev.title || null }); }
      if (!cardOpen && (s.ev.kind === 'choice' || s.ev.kind === 'dialogue' || s.ev.kind === 'encounter')) {
        cardOpen = true;
        mark('eventChoiceShow', { id: s.ev.id, title: hud.eventTitle || s.ev.id, choices: s.ev.choices ? s.ev.choices.map(c => c.label) : [] });
        await sleep(2000); // 停留约 2 s 让事件卡/对话框可读
        await page.keyboard.press('1');
        mark('eventChoose', { id: s.ev.id, pick: 1 });
        continue;
      }
    } else if (cardOpen) cardOpen = false;
    // 城市模式：不转向时直行会偏航停住，偏航后调用调试 API 回到主路线（等同按 R）；回来后要重按油门
    if (MODE === 'city' && s.st && s.st.offRoute) {
      try { await page.evaluate(() => window.__city.resetToRoute()); mark('resetToRoute'); } catch (e) {}
      await sleep(300);
      await page.keyboard.up('w'); await page.keyboard.down('w');
    }
    // 轻转向
    if (STEER) for (const at of steerAt) {
      if (!steerDone.has(at) && now >= at) {
        steerDone.add(at);
        const key = steerDone.size % 2 === 1 ? 'd' : 'a';
        await page.keyboard.down(key); await sleep(320); await page.keyboard.up(key);
        mark('steer', { key });
      }
    }
    if (hud.resultVisible) { ended = true; endT = now; mark('result', { ending: hud.resultEnding }); break; }
    if (now - lastSample >= 2) {
      lastSample = now;
      mark('sample', {
        speed: hud.speed, battery: hud.battery, clock: hud.clock, zone: hud.routeZone || hud.road || null,
        sec: hud.section || (s.st && s.st.s ? Math.round(s.st.s) + '/' + Math.round(s.st.total) : null),
        fps: s.stats && s.stats.fps ? +s.stats.fps.toFixed(1) : null, calls: s.stats ? s.stats.calls : null,
        push: hud.pushOn, warn: hud.ruleWarn || ''
      });
    }
    await sleep(180);
  }
  await page.keyboard.up('w');
  if (!ended && JUMP && MODE !== 'city') {
    for (const z of [-532, -668]) {
      await page.evaluate((zz) => window.__play.teleport(zz), z);
      await sleep(700);
      mark('teleport', { z });
      await page.keyboard.down('w');
      await sleep(16000);
      await page.keyboard.up('w');
    }
  }
  await sleep(ended ? 3200 : 600);
  mark('stop', { ended, endT });
  if (ended) {
    const endInfo = await page.evaluate((mode) => {
      const api = mode === 'city' ? window.__city : window.__play;
      try { return { hud: api.getHud(), state: api.getState() }; } catch (e) { return null; }
    }, MODE);
    timeline.push({ t: +((Date.now() - t0) / 1000).toFixed(2), kind: 'endState', ...(endInfo || {}) });
  }

  const video = page.video();
  await ctx.close();
  const vpath = await video.path();
  await browser.close();
  await new Promise(r => server.close(r));
  const final = path.join(OUT, `${TAG}.webm`);
  try { if (fs.existsSync(final)) fs.unlinkSync(final); fs.renameSync(vpath, final); } catch (e) { errs.push('rename: ' + e.message); }
  const result = { tag: TAG, mode: MODE, url, startedAt: new Date().toISOString(), seconds: SECONDS, video: final, renderer: info && info.stats && info.stats.renderer, errors: errs, timeline };
  fs.writeFileSync(path.join(OUT, `${TAG}.timeline.json`), JSON.stringify(result, null, 1));
  console.log(JSON.stringify({ tag: TAG, video: final, errors: errs.length, events: timeline.filter(x => x.kind === 'event').length, sections: timeline.filter(x => x.kind === 'section').map(x => x.section), ended }, null, 1));
})().catch(e => { console.error('FAILED', e && e.stack || e); process.exit(1); });