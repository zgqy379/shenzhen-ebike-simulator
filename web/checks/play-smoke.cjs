// Web 成品线垂直切片（web/play）—— 自动回归与截图取证
//
//   cd web/checks && node play-smoke.cjs
// 产物：验收/M0/Web成品线-20261217/*.png + result.json
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const OUT_DIR = path.join(REPO_ROOT, '验收', 'M0', 'Web成品线-20261217');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

async function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play/index.html`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const rec = {
    ranAt: new Date().toISOString(),
    url: base,
    checks: [],
    consoleErrors: [], consoleWarnings: [], pageErrors: [], failedResponses: [], externalRequests: [],
    screenshots: [], metrics: {}
  };
  function attach(page, tag) {
    page.on('console', m => {
      if (m.type() === 'error') rec.consoleErrors.push(`[${tag}] ${m.text()}`);
      if (m.type() === 'warning') rec.consoleWarnings.push(`[${tag}] ${m.text()}`);
    });
    page.on('pageerror', e => rec.pageErrors.push(`[${tag}] ${e.message}`));
    page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`[${tag}] ${r.status()} ${r.url()}`); });
    page.on('request', r => {
      try { const u = new URL(r.url()); if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') rec.externalRequests.push(r.url()); } catch (e) {}
    });
  }
  function check(name, ok, detail) {
    rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail });
    console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`);
  }
  async function shot(page, file, label) {
    const p = path.join(OUT_DIR, file);
    await page.screenshot({ path: p });
    rec.screenshots.push({ file, label });
    console.log(`[shot] ${file}`);
  }

  const context = await browser.newContext({ viewport: { width: 1440, height: 810 } });
  const page = await context.newPage();
  attach(page, 'desktop');
  let fatal = null;
  try {
    const t0 = Date.now();
    await page.goto(`${base}?weather=night-rain&seed=12345`, { waitUntil: 'load', timeout: 60000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 90000 });
    rec.metrics.loadMs = Date.now() - t0;
    check('load: 场景与配置加载完成', rec.metrics.loadMs < 60000, { loadMs: rec.metrics.loadMs });

    // 配置来自 game/Assets/Config
    const cfgInfo = await page.evaluate(() => window.__play.getConfig());
    rec.metrics.config = { sources: cfgInfo.sources.length, errors: cfgInfo.errors, events: cfgInfo.events.length, values: cfgInfo.values };
    check('config: 读取 game/Assets/Config 成功', cfgInfo.sources.length >= 4 && cfgInfo.events.length >= 10, { sources: cfgInfo.sources.length, events: cfgInfo.events.length, errors: cfgInfo.errors });
    check('config: 参数与需求基准一致', cfgInfo.values.maxSpeedKmh === 25 && cfgInfo.values.accelTime0to20s === 4.5 && cfgInfo.values.brakeDistance20DryM === 3.2 && cfgInfo.values.minTurnRadiusM === 1.8 && cfgInfo.values.maxLeanDeg === 18 && cfgInfo.values.batteryStartPercent === 40, cfgInfo.values);

    // 开始界面
    await sleep(600);
    await shot(page, '01-开始界面.png', '开始界面：标题、天气选择、操作说明');
    const startVisible = await page.evaluate(() => window.__play.getHud().startVisible);
    check('ui: 加载后显示开始界面', startVisible === true);

    await page.click('#btn-start');
    await sleep(900);
    const hud0 = await page.evaluate(() => window.__play.getHud());
    check('start: 点击开始后进入骑行 HUD', hud0.startVisible === false, hud0);
    await page.evaluate(() => window.__play.setAutoEvents(false));

    // 油门 + 加速
    await page.keyboard.down('w');
    await sleep(1600);
    let st = await page.evaluate(() => window.__play.getState());
    const hud1 = await page.evaluate(() => window.__play.getHud());
    rec.metrics.after1600ms = { speedKmh: +(st.speed * 3.6).toFixed(2), z: +st.z.toFixed(2), hudSpeed: hud1.speed };
    check('ride: 按住 W 前进且 HUD 速度一致', st.speed > 0.8 && Math.abs(Number(hud1.speed) - Math.round(st.speed * 3.6)) <= 1, { speedKmh: +(st.speed * 3.6).toFixed(1), hud: hud1.speed, z: +st.z.toFixed(1) });
    check('ride: 0→20 km/h 加速迟滞（1.6s 内未超过 20）', st.speed * 3.6 < 20, { speedKmh: +(st.speed * 3.6).toFixed(1) });
    await shot(page, '02-骑行-雨夜.png', '雨夜骑行：追尾镜头、HUD、湿路反射');

    // 最高速度硬上限
    await sleep(4800);
    st = await page.evaluate(() => window.__play.getState());
    rec.metrics.topSpeedKmh = +(st.speed * 3.6).toFixed(2);
    check('ride: 最高速度硬上限 ≤ 25 km/h', st.speed * 3.6 <= 25.05 && st.speed * 3.6 > 22, { speedKmh: +(st.speed * 3.6).toFixed(2) });
    // 刹车
    const zBeforeBrake = st.z;
    await page.keyboard.up('w');
    await page.keyboard.down('s');
    await sleep(1500);
    await page.keyboard.up('s');
    st = await page.evaluate(() => window.__play.getState());
    rec.metrics.afterBrake = { speedKmh: +(st.speed * 3.6).toFixed(2), dz: +(st.z - zBeforeBrake).toFixed(2) };
    check('ride: 刹车减速', st.speed * 3.6 < 10, { speedKmh: +(st.speed * 3.6).toFixed(2) });

    // 转向与倾角
    const xBefore = st.x;
    await page.keyboard.down('a');
    await page.keyboard.down('w');
    await sleep(700);
    st = await page.evaluate(() => window.__play.getState());
    await page.keyboard.up('w');
    await page.keyboard.up('a');
    rec.metrics.turn = { dx: +(st.x - xBefore).toFixed(2), headingDeg: +(st.heading * 180 / Math.PI).toFixed(1), leanDeg: +(st.lean * 180 / Math.PI).toFixed(1) };
    check('ride: A 左转改变航向/横移', st.heading > 0.05 || st.x < xBefore - 0.1, rec.metrics.turn);
    check('ride: 倾角 ≤ 18°', Math.abs(st.lean * 180 / Math.PI) <= 18.2, { leanDeg: +(st.lean * 180 / Math.PI).toFixed(1) });

    // 视角切换 V
    await page.keyboard.press('v');
    await sleep(200);
    const cam1 = (await page.evaluate(() => window.__play.stats())).camera;
    await page.keyboard.press('v');
    await sleep(200);
    const cam2 = (await page.evaluate(() => window.__play.stats())).camera;
    await page.keyboard.press('v');
    await sleep(200);
    const cam3 = (await page.evaluate(() => window.__play.stats())).camera;
    check('camera: V 在追尾/第一人称/远景间切换', cam1 === 'first' && cam2 === 'far' && cam3 === 'chase', { cam1, cam2, cam3 });

    // 鸣笛 F + 音频状态（无手势自动播放降级不报错）
    await page.keyboard.press('f');
    await sleep(300);
    const audioSt = await page.evaluate(() => window.__play.audioState());
    rec.metrics.audio = audioSt;
    check('audio: Web Audio 已启动（样本或降级状态）', audioSt.ready === true || audioSt.contextState !== 'none', audioSt);

    // 事件：选择型 T03
    await page.evaluate(() => { window.__play.teleport(-48, -7.0); window.__play.setHeading(0); });
    await page.evaluate(() => window.__play.triggerEvent('T03'));
    await sleep(450);
    let ev = await page.evaluate(() => window.__play.getEvent());
    let hudEv = await page.evaluate(() => window.__play.getHud());
    check('event: T03 弹出选择型事件横幅', ev && ev.kind === 'choice' && ev.id === 'T03' && ev.choices.length === 3 && hudEv.eventVisible, { id: ev && ev.id, choices: ev && ev.choices && ev.choices.length });
    await shot(page, '03-事件-逆行电鸡.png', '事件横幅：T03 逆行电动车迎面而来（三选项）');
    const stBefore = await page.evaluate(() => window.__play.getState());
    await page.keyboard.press('3'); // 对冲 → 摔车后果
    await sleep(500);
    st = await page.evaluate(() => window.__play.getState());
    ev = await page.evaluate(() => window.__play.getEvent());
    check('event: 数字键 3 选择后事件解决并扣状态', !ev && st.eventsResolved === 1 && st.status === stBefore.status - 15, { eventsResolved: st.eventsResolved, statusBefore: stBefore.status, statusAfter: st.status });

    // 事件：自动型 W01 暴雨切换天气
    await page.evaluate(() => { window.__play.setWeather('day-clear'); });
    await sleep(500);
    const stBeforeW = await page.evaluate(() => window.__play.getState());
    await page.evaluate(() => window.__play.triggerEvent('W01'));
    await sleep(600);
    st = await page.evaluate(() => window.__play.getState());
    const statsW = await page.evaluate(() => window.__play.stats());
    check('event: W01 突降暴雨切换为雨夜场景并扣心态', st.weather === 'night-rain' && statsW.weather === 'night-rain' && st.status === stBeforeW.status - 2, { weather: st.weather, status: st.status });

    // 违规检测：走机动车道触发 R01 无人机喊话
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.teleport(-70, -4.6); window.__play.setHeading(0); });
    await page.keyboard.down('w');
    await sleep(4200);
    await page.keyboard.up('w');
    ev = await page.evaluate(() => window.__play.getEvent());
    check('event: 进入机动车道 2.5s 触发 R01 无人机喊话', ev && ev.id === 'R01' && ev.kind === 'choice', ev && { id: ev.id, kind: ev.kind });
    if (ev && ev.id === 'R01') {
      await shot(page, '04-事件-无人机喊话.png', '违规触发：R01 无人机空中喊话');
      const w0 = (await page.evaluate(() => window.__play.getState())).wallet;
      await page.evaluate(() => window.__play.choose(0));
      await sleep(400);
      st = await page.evaluate(() => window.__play.getState());
      check('event: R01 靠边接受检查扣 50 元并计入罚款', st.wallet === w0 - 50 && st.fines === 1, { walletBefore: w0, walletAfter: st.wallet, fines: st.fines });
    }

    // 暂停 / 继续
    await page.keyboard.press('Escape');
    await sleep(400);
    const pausedHud = await page.evaluate(() => window.__play.getHud());
    check('pause: Esc 打开暂停面板', pausedHud.pauseVisible === true);
    await shot(page, '05-暂停面板.png', '暂停面板：天气切换、画质开关、继续/重开');
    await page.click('#btn-resume');
    await sleep(350);
    check('pause: 点击继续恢复骑行', (await page.evaluate(() => window.__play.getHud())).pauseVisible === false);

    // FPS 采样（骑行中）
    await page.keyboard.down('w');
    await sleep(1800);
    const statsRun = await page.evaluate(() => window.__play.stats());
    rec.metrics.runStats = statsRun;
    await page.keyboard.up('w');
    check('perf: 运行态可测帧率', statsRun.fps > 20, { fps: +statsRun.fps.toFixed(1), calls: statsRun.calls, tris: statsRun.tris, renderer: statsRun.renderer });

    // 到家结算
    await page.evaluate(() => window.__play.teleport(-179.2, -7.0));
    await page.keyboard.down('w');
    await sleep(900);
    await page.keyboard.up('w');
    await page.waitForFunction(() => window.__play.getHud().resultVisible === true, null, { timeout: 8000 });
    await sleep(650);
    const resultHud = await page.evaluate(() => window.__play.getHud());
    st = await page.evaluate(() => window.__play.getState());
    rec.metrics.result = { ending: resultHud.resultEnding, state: { clock: resultHud.clock, wallet: st.wallet, status: st.status, distance: +st.distance.toFixed(1), eventsResolved: st.eventsResolved, fines: st.fines } };
    check('finish: 到达终点弹出结算', resultHud.resultVisible === true && resultHud.resultEnding.length > 0 && st.phase === 'finished', rec.metrics.result);
    await shot(page, '06-结算界面.png', '到家结算：结局、到家时间、里程、电量、心态、钱包与事件');

    // 重开
    await page.click('#btn-again');
    await sleep(700);
    st = await page.evaluate(() => window.__play.getState());
    check('restart: 再来一局重置状态', st.phase === 'riding' && Math.abs(st.distance) < 2 && st.eventsResolved === 0 && st.wallet === 50, { phase: st.phase, distance: +st.distance.toFixed(2), wallet: st.wallet });

    // 晴日 / 黄昏画面
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setWeather('day-clear'); window.__play.teleport(-30, -7.0); });
    await page.keyboard.down('w');
    await sleep(1800);
    await shot(page, '07-骑行-晴日.png', '晴日骑行：日间街景与 HUD');
    await page.keyboard.up('w');
    await page.evaluate(() => { window.__play.setWeather('dusk-wet'); window.__play.teleport(-60, -7.0); });
    await page.keyboard.down('w');
    await sleep(1500);
    await shot(page, '08-骑行-黄昏.png', '黄昏骑行：雨后暖色天光与湿路倒影');
    await page.keyboard.up('w');
    rec.metrics.live = await page.evaluate(() => window.__play.stats());
  } catch (e) {
    fatal = String(e && e.stack ? e.stack : e);
    console.error('[fatal]', fatal);
  }
  await context.close();

  // 移动端触屏（横屏手机 + 触屏控件）
  try {
    const mctx = await browser.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true, deviceScaleFactor: 2 });
    const mp = await mctx.newPage();
    attach(mp, 'mobile');
    await mp.goto(`${base}?weather=night-rain&seed=777&touch=1`, { waitUntil: 'load', timeout: 60000 });
    await mp.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 90000 });
    await mp.tap('#btn-start');
    await sleep(900);
    await mp.evaluate(() => window.__play.setAutoEvents(false));
    const touchUI = await mp.evaluate(() => ({
      bodyTouch: document.body.classList.contains('touch'),
      display: getComputedStyle(document.getElementById('touch-ui')).display,
      joy: !!document.getElementById('joy-zone')
    }));
    check('mobile: 触屏环境启用虚拟摇杆与踏板', touchUI.bodyTouch && touchUI.display !== 'none' && touchUI.joy, touchUI);
    // 用真实 pointer 事件按住油门
    const box = await mp.locator('#btn-throttle').boundingBox();
    if (box) {
      await mp.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
      await mp.dispatchEvent('#btn-throttle', 'pointerdown', { pointerId: 11, pointerType: 'touch', isPrimary: true, clientX: box.x + box.width / 2, clientY: box.y + box.height / 2 });
      await sleep(1200);
      const mst = await mp.evaluate(() => window.__play.getState());
      rec.metrics.mobile = { speedKmh: +(mst.speed * 3.6).toFixed(2) };
      check('mobile: 按住油门踏板电鸡加速', mst.speed * 3.6 > 1, rec.metrics.mobile);
      await mp.dispatchEvent('#btn-throttle', 'pointerup', { pointerId: 11, pointerType: 'touch', isPrimary: true });
    }
    await sleep(250);
    await shot(mp, '09-移动端触屏-横屏.png', '手机横屏：虚拟摇杆 + 油门/刹车/鸣笛踏板');
    await mctx.close();
  } catch (e) {
    check('mobile: 触屏流程', false, String(e && e.message ? e.message : e));
  }

  await browser.close();
  await server.close();

  rec.fatal = fatal;
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length, externalRequests: rec.externalRequests.length };
  fs.writeFileSync(path.join(OUT_DIR, 'result.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`检查 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses} / 外部请求 ${rec.summary.externalRequests}`);
  if (rec.summary.consoleErrors) console.log(rec.consoleErrors.join('\n'));
  if (rec.fatal) console.log(rec.fatal);
  process.exitCode = (rec.summary.failed === 0 && !fatal && rec.summary.pageErrors === 0) ? 0 : 1;
}

main().catch(e => { console.error(e); process.exit(1); });