// 设备矩阵 / 视口适配验证（2026-12-20，替代「真机实测」的自动化取证）
//
//   cd web/checks && node device-matrix-review.cjs
//
// 覆盖：
//   经典线 5 组视口：1920×1080 / 1366×768 / 1280×720（桌面）· 844×390（手机横屏触控）· 390×844（手机竖屏）
//   城市线 2 组视口（补既有 1440×810 / 844×390 / 390×844 之外的常见桌面）：1920×1080 · 1366×768
// 每组检查：无横向溢出；开始界面主按钮在屏内且热区 ≥44；点击开始后 HUD 可见；速度簇/顶部操作在屏内；竖屏给出横屏提示
// 产物：验收/M0/Web生态与体量-20261220/device-matrix.json + shots/dm-*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('Web生态与体量');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';

const CLASSIC_VIEWS = [
  { id: 'desktop-1920x1080', width: 1920, height: 1080, touch: false, portrait: false, shot: true },
  { id: 'laptop-1366x768', width: 1366, height: 768, touch: false, portrait: false },
  { id: 'laptop-1280x720', width: 1280, height: 720, touch: false, portrait: false },
  { id: 'phone-landscape-844x390', width: 844, height: 390, touch: true, portrait: false, shot: true },
  { id: 'phone-portrait-390x844', width: 390, height: 844, touch: true, portrait: true }
];
const CITY_VIEWS = [
  { id: 'city-desktop-1920x1080', width: 1920, height: 1080, touch: false, portrait: false, shot: true },
  { id: 'city-laptop-1366x768', width: 1366, height: 768, touch: false, portrait: false }
];

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const rec = { ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: { classic: {}, city: {} } };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  async function openView(tag, v) {
    const ctx = await browser.newContext(Object.assign({ viewport: { width: v.width, height: v.height }, hasTouch: !!v.touch, isMobile: !!v.touch }, v.touch ? { userAgent: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Mobile Safari/537.36' } : {}));
    const page = await ctx.newPage();
    page.setDefaultTimeout(LITE ? 120000 : 60000);
    page.setDefaultNavigationTimeout(LITE ? 180000 : 90000);
    page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(`[${tag}] ${m.text()}`); });
    page.on('pageerror', e => rec.pageErrors.push(`[${tag}] ${e.message}`));
    page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`[${tag}] ${r.status()} ${r.url()}`); });
    return { ctx, page };
  }
  const RECT = `(sel) => { const el = document.querySelector(sel); if (!el) return null; const r = el.getBoundingClientRect(); const cs = getComputedStyle(el); const vis = cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0.05 && r.width > 0 && r.height > 0; return { x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height), right: Math.round(r.right), bottom: Math.round(r.bottom), vis, disp: cs.display }; }`;
  const inView = (r, vw, vh) => !!r && r.vis && r.x >= -1 && r.y >= -1 && r.right <= vw + 1 && r.bottom <= vh + 1;

  try {
    // ---------- 经典线 5 组视口 ----------
    for (const v of CLASSIC_VIEWS) {
      const { ctx, page } = await openView(`classic:${v.id}`, v);
      const url = `${base}/index.html?seed=11&nosw=1&autoq=0${LITE ? '&ao=0&dpr=0.5&lite=1' : ''}`;
      await page.goto(url, { waitUntil: 'load', timeout: LITE ? 180000 : 90000 });
      await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });
      await sleep(450);
      const s0 = await page.evaluate((rectSrc) => {
        const R = eval(rectSrc); const rh = document.getElementById('rotate-hint');
        return {
          overflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth,
          btnStart: R('#btn-start'), rotateDisp: rh ? getComputedStyle(rh).display : 'none', rotateText: rh ? rh.textContent : '',
          panelScroll: (() => { const p = document.querySelector('#start-screen .panel'); return p ? p.scrollHeight - p.clientHeight : 0; })()
        };
      }, RECT);
      const baseOk = s0.overflowX <= 1 && inView(s0.btnStart, v.width, v.height) && s0.btnStart.h >= 44 && s0.btnStart.w >= 44;
      let ride = null;
      if (v.portrait) {
        rec.metrics.classic[v.id] = { start: { overflowX: s0.overflowX, btnStart: s0.btnStart, rotateDisp: s0.rotateDisp }, portraitHint: s0.rotateDisp !== 'none' && /横屏/.test(s0.rotateText) };
        check(`设备矩阵·经典 ${v.width}×${v.height}（竖屏）：显示横屏提示、无横向溢出`,
          s0.overflowX <= 1 && s0.rotateDisp !== 'none' && /横屏/.test(s0.rotateText), rec.metrics.classic[v.id]);
      } else {
        await page.click('#btn-start', { timeout: 30000 });
        await sleep(LITE ? 1400 : 950);
        const s1 = await page.evaluate((rectSrc) => {
          const R = eval(rectSrc); const hud = document.getElementById('hud'); const cs = getComputedStyle(hud);
          return {
            overflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth,
            hudVis: !hud.classList.contains('hidden') && cs.display !== 'none' && cs.visibility !== 'hidden',
            speed: R('#speed'),
            state: { phase: window.__play.getAppPhase(), section: window.__play.getState().section }
          };
        }, RECT);
        ride = s1;
        rec.metrics.classic[v.id] = { start: { overflowX: s0.overflowX, btnStart: s0.btnStart }, ride: { overflowX: s1.overflowX, hudVis: s1.hudVis, speed: s1.speed, state: s1.state } };
        check(`设备矩阵·经典 ${v.width}×${v.height}（${v.touch ? '触控横屏' : '桌面'}）：开始界面不溢出 · 主按钮 ≥44 · 开始后 HUD 可见且速度簇在屏内`,
          baseOk && s1.overflowX <= 1 && s1.hudVis === true && inView(s1.speed, v.width, v.height) && s1.state.phase === 'playing',
          { start: { overflowX: s0.overflowX, btn: s0.btnStart && { w: s0.btnStart.w, h: s0.btnStart.h } }, ride: { overflowX: s1.overflowX, hudVis: s1.hudVis, speed: s1.speed } });
        if (v.shot) {
          await page.evaluate(() => window.__play.renderNow());
          const f = `dm-classic-${v.width}x${v.height}.png`;
          await page.screenshot({ path: path.join(SHOTS, f) });
          rec.screenshots.push({ file: f, label: `设备矩阵：经典线 ${v.width}×${v.height} 骑行 HUD` });
        }
      }
      await ctx.close();
    }

    // ---------- 城市线：补 2 组常见桌面视口 ----------
    for (const v of CITY_VIEWS) {
      const { ctx, page } = await openView(`city:${v.id}`, v);
      const url = `${base}/city.html?nosw=1&autoq=0${LITE ? '&lite=1&dpr=0.75' : ''}`;
      await page.goto(url, { waitUntil: 'load', timeout: 180000 });
      await page.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 180000 });
      await sleep(450);
      const s0 = await page.evaluate((rectSrc) => {
        const R = eval(rectSrc);
        return { overflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth, btnStart: R('#btn-start'), modes: [...document.querySelectorAll('#start-screen .chip')].map(c => c.textContent.trim()) };
      }, RECT);
      await page.click('#btn-start', { timeout: 30000 });
      await sleep(LITE ? 1600 : 1100);
      const s1 = await page.evaluate((rectSrc) => {
        const R = eval(rectSrc); const hud = document.getElementById('hud'); const cs = getComputedStyle(hud);
        return {
          overflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth,
          hudVis: !hud.classList.contains('hidden') && cs.display !== 'none' && cs.visibility !== 'hidden',
          speedCluster: R('#speed-cluster'), topActions: ['#btn-quality', '#btn-pause', '#btn-hud', '#btn-exit'].map(k => ({ k, ...R(k) })),
          mini: R('#mini-card'), state: { phase: window.__city.getState().phase, mode: window.__city.getMode() }
        };
      }, RECT);
      const topsOk = s1.topActions.every(t => inView(t, v.width, v.height) && t.h >= 32); // 桌面鼠标热区：36 px 高、屏内可见
      rec.metrics.city[v.id] = { start: { overflowX: s0.overflowX, btnStart: s0.btnStart, modes: s0.modes }, ride: { overflowX: s1.overflowX, hudVis: s1.hudVis, speedCluster: s1.speedCluster, topActions: s1.topActions, mini: s1.mini, state: s1.state } };
      check(`设备矩阵·城市 ${v.width}×${v.height}：开始界面不溢出 · 主按钮 ≥44 · 开始后 HUD 可见 · 速度簇/顶部操作/小地图均在屏内`,
        s0.overflowX <= 1 && inView(s0.btnStart, v.width, v.height) && s0.btnStart.h >= 44 && s1.overflowX <= 1 && s1.hudVis === true && inView(s1.speedCluster, v.width, v.height) && topsOk && inView(s1.mini, v.width, v.height) && s1.state.phase === 'playing',
        { start: { overflowX: s0.overflowX, btn: s0.btnStart && { w: s0.btnStart.w, h: s0.btnStart.h } }, ride: { overflowX: s1.overflowX, hudVis: s1.hudVis, speedCluster: s1.speedCluster, tops: s1.topActions.map(t => ({ k: t.k, ok: inView(t, v.width, v.height) && t.h >= 32 })), mini: s1.mini } });
      if (v.shot) {
        await page.evaluate(() => window.__city.renderNow());
        const f = `dm-city-${v.width}x${v.height}.png`;
        await page.screenshot({ path: path.join(SHOTS, f) });
        rec.screenshots.push({ file: f, label: `设备矩阵：城市线 ${v.width}×${v.height} 自由兜风 HUD` });
      }
      await ctx.close();
    }
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(OUT, 'device-matrix.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`设备矩阵检查 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close();
  server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();