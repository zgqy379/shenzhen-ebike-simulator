// 模型精度专项验收（2026-12-20，自动化替代「亲自试玩 / 真机实测」）
//
//   cd web/checks && node model-precision-review.cjs
//   （无 GPU 环境可加 SZDQ_SMOKE_LITE=1）
//
// 覆盖（经典线）：
//   主角骑手：Antony 蒙皮 GLB（CC BY 4.0，城市线同源）已接入 + 全盔挂到头骨 + 手→车把 / 脚→踏板 IK 贴合误差
//   电鸡精度：后轮毂电机鼓包 / 胎纹贴图 / 车削轮辋在位；主角网格/三角面预算
//   视角互斥：追尾可见骑手 → 第一人称隐藏骑手与风挡 → 切回恢复
//   雨夜联动：雨披仍挂在 userData.rider 组上（poncho=true / ponchoMesh=true）且 GLB 骑手可见
//   行人 v3.1：40 人 10 类 / 20 InstancedMesh / 部件口径不变 + 四肢胶囊化几何版本
//   车流：12 辆 / 2 类 / 2 逆行 / 状态机字段不变
//   街景：427 件常驻家具计数口径不变
//   性能预算：桌面晴天追尾 3 s 实测 fps / calls / tris 上限
//   0 控制台错误 / 0 页面异常 / 0 失败请求
// 产物：验收/M0/Web模型精度-20261220/model-precision-review.json + shots/mp-*.png（1440×810）
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('Web模型精度');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const VIEW = LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 };
const LITE_Q = '&ao=0&dpr=0.5&lite=1';

// 性能预算（桌面；与 play-smoke 的 MIN_FPS_DESKTOP=20 对齐，另设 calls/tris 上限防无节制堆面）
// 性能预算（桌面·夏 白天 晴，teleport(-260,-7.0) 油门，连续 12 次 ×250 ms 采样取均值：
  // 因为 GTAO/反射隔帧渲染，单次 stats() 的 calls/tris 会在 1.0M↔2.1M 间跳动，单点对比会失真）
  const BUDGET = { minFps: LITE ? 8 : 20, avgMaxCalls: 2300, avgMaxTris: 2400000 }; // 模型精度专项预算（非需求 11.6 高档 600 DC 预算；本测试不断言 600）

async function main() {
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const rec = { ranAt: new Date().toISOString(), lite: LITE, channel: CHANNEL, budget: BUDGET, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  const ctx = await browser.newContext({ viewport: VIEW });
  const page = await ctx.newPage();
  page.setDefaultTimeout(LITE ? 120000 : 60000);
  page.setDefaultNavigationTimeout(LITE ? 180000 : 90000);
  page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(m.text()); });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`${r.status()} ${r.url()}`); });
  const shot = async (name, label) => {
    await page.evaluate(() => window.__play.renderNow());
    await page.screenshot({ path: path.join(SHOTS, name) });
    rec.screenshots.push({ file: name, label });
    console.log(`[shot] ${name}`);
  };
  const setPhotoView = async (az, el, dist) => {
    await page.evaluate(({ az, el, dist }) => {
      const P = window.__play; const ps = P.photoState();
      P.photoOrbit(-(az - ps.az) / 0.006, (el - ps.el) / 0.004); P.photoZoom(dist - ps.dist);
    }, { az, el, dist });
    await sleep(450);
  };

  try {
    await page.goto(`${base}/index.html?seed=20261220&nosw=1&autoq=0${LITE ? LITE_Q : ''}`, { waitUntil: 'load', timeout: LITE ? 180000 : 90000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 180000 });

    // ---- 1. 主角骑手：蒙皮 GLB 接入 ----
    const init = await page.evaluate(() => ({ hero: window.__play.heroModelInfo(), stats: window.__play.stats(), fx: window.__play.heroFxInfo(), ped: window.__play.pedestriansInfo(), traffic: window.__play.trafficInfo(), dress: window.__play.streetDressingInfo() }));
    rec.metrics.init = { hero: init.hero, stats: { calls: init.stats.calls, tris: init.stats.tris, renderer: init.stats.renderer }, ped: { count: init.ped.count, drawCalls: init.ped.drawCalls, detail: init.ped.detail, parts: init.ped.parts }, traffic: { count: init.traffic.count, kinds: init.traffic.kinds, wrongWay: init.traffic.wrongWay }, dressTotal: init.dress.totalInstances };
    const h = init.hero;
    check('主角骑手·Antony 蒙皮 GLB 已接入经典线（非程序化兜底）：35,114 三角面 / 7 个蒙皮 primitive / ≥19 根映射骨骼',
      h.glb === true && h.fallbackProcedural === false && h.tris >= 35000 && h.skinned >= 7 && h.bones >= 19,
      { glb: h.glb, fallbackProcedural: h.fallbackProcedural, tris: h.tris, skinned: h.skinned, bones: h.bones });
    check('主角骑手·全盔随头骨联动（helmetRig 挂到 mixamorig_Head_* 骨骼，不再悬浮或丢盔）',
      h.helmetAttached === true && /Head/i.test(String(h.helmetParent || '')) && h.joints && Array.isArray(h.joints.head),
      { helmetAttached: h.helmetAttached, helmetParent: h.helmetParent, headJoint: h.joints ? h.joints.head : null });
    const ik = h.ikError || {};
    check('主角骑手·IK 贴合：双手到车把握点误差 ≤ 3 cm、双脚到踏板踝点误差 ≤ 1 cm',
      !!ik && ik.lHand <= 0.03 && ik.rHand <= 0.03 && ik.lFoot <= 0.01 && ik.rFoot <= 0.01,
      ik);
    check('主角电鸡·程序化精度细化在位：后轮毂电机鼓包 + 车削轮辋/胎纹贴图（wheelMotor / 三角面与网格预算）',
      h.wheelMotor === true && h.heroTrisApprox >= 60000 && h.heroTrisApprox <= 85000 && h.heroMeshes <= 140,
      { wheelMotor: h.wheelMotor, heroTrisApprox: h.heroTrisApprox, heroMeshes: h.heroMeshes });

    // ---- 2. 行人 v3.1 / 车流 / 街景 口径未破坏 ----
    const p = init.ped, pr = p.parts;
    check('行人 v3.1：40 人 10 类 / 20 个 InstancedMesh / 部件口径不变（帽盔≥12、反光背心≥7、红领巾≥4、鞋 80、狗≥3、扫帚≥3），四肢改圆角胶囊不改计数',
      p.count === 40 && Object.keys(p.archetypes).length === 10 && p.drawCalls === 20 && pr.hair === true && pr.hat >= 12 && pr.vest >= 7 && pr.scarf >= 4 && pr.shoes === 80 && pr.dogs >= 3 && pr.brooms >= 3 && p.detail && p.detail.version === 'v3.1' && p.detail.limbs === 'capsule',
      { count: p.count, drawCalls: p.drawCalls, detail: p.detail, parts: pr });
    check('AI 车流口径不变：12 辆 / delivery 与 commuter 两类均在 / 2 辆逆行 / 巡航状态机',
      init.traffic.count === 12 && init.traffic.kinds.delivery >= 1 && init.traffic.kinds.commuter >= 1 && init.traffic.wrongWay === 2 && init.traffic.states && (init.traffic.states.cruise || 0) >= 1,
      { count: init.traffic.count, kinds: init.traffic.kinds, wrongWay: init.traffic.wrongWay, states: init.traffic.states });
    check('常驻街景道具 427 件计数口径不变（共享单车轮胎提分段不改实例数）',
      init.dress.totalInstances === 427 && init.dress.baseProps.bikes === 36 && init.dress.baseProps.bins === 21 && init.dress.baseProps.cones === 15,
      { total: init.dress.totalInstances, bikes: init.dress.baseProps.bikes });

    // ---- 3. 开始骑行：白天追尾 / 拍照近景 ----
    await page.click('#btn-start', { timeout: 60000 });
    await sleep(600);
    await page.evaluate(() => {
      const P = window.__play;
      P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999);
      P.setClimate({ season: 'summer', time: 'day', weather: 'clear' }, true);
      P.teleport(-300, -7.15); P.setSpeed(0); P.setHeading(0); P.setInput({ throttle: 0, brake: 0 });
    });
    await sleep(1100);
    await shot('mp-01-主角骑手-白天追尾.png', '经典线白天追尾视角：Antony 蒙皮骑手（格纹衬衫/手部握把/全盔）+ 电鸡轮毂电机/胎纹');
    const chaseVis = await page.evaluate(() => ({ riderVisible: window.__play.heroModelInfo().riderVisible, cam: window.__play.stats().camera }));
    check('视角互斥·追尾：GLB 坐姿骑手可见', chaseVis.riderVisible === true && chaseVis.cam === 'chase', chaseVis);

    // 第一人称隐藏
    await page.evaluate(() => window.__play.setCamera('first'));
    await sleep(500);
    const fp = await page.evaluate(() => ({ hero: window.__play.heroModelInfo(), fp: window.__play.getFirstPerson(), cam: window.__play.stats().camera }));
    check('视角互斥·第一人称：骑手（含头盔/蒙皮网格）与风挡隐藏，不穿镜头',
      fp.cam === 'first' && fp.hero.riderVisible === false && fp.fp.shieldVisible === false && fp.hero.helmetAttached === true,
      { riderVisible: fp.hero.riderVisible, shieldVisible: fp.fp.shieldVisible, cam: fp.cam });
    await shot('mp-02-第一人称-骑手隐藏.png', '第一人称视角：骑手与风挡隐藏，只留车把/仪表');
    await page.evaluate(() => window.__play.setCamera('chase'));
    await sleep(600);
    const backVis = await page.evaluate(() => window.__play.heroModelInfo().riderVisible);
    check('视角互斥·切回追尾：骑手恢复可见', backVis === true, { riderVisible: backVis });

    // 拍照模式近景（侧视 / 前 3/4 / 车轮）
    await page.evaluate(() => window.__play.setPhoto(true));
    await sleep(450);
    await setPhotoView(Math.PI / 2, 0.12, 3.1);
    await shot('mp-03-主角骑手-侧视近景.png', '拍照模式侧视近景：骑手前倾骑行姿态、双手握把、双脚踩踏板、全盔随头骨');
    await setPhotoView(Math.PI * 0.78, 0.18, 2.9);
    await shot('mp-04-主角-前34近景.png', '拍照模式前 3/4 近景：面部护目镜、格纹衬衫、前盾/大灯/车把');
    await setPhotoView(Math.PI * 0.32, 0.06, 1.85);
    await shot('mp-05-电鸡后轮-轮辋电机近景.png', '拍照模式后侧低机位：后轮毂电机鼓包、车削轮辋、胎纹凹凸、尾灯牌照');
    await page.evaluate(() => { window.__play.setPhoto(false); window.__play.setCamera('chase'); });
    await sleep(400);

    // ---- 4. 雨夜骑行：雨披仍挂 rider 组 + GLB 角色可见 ----
    await page.evaluate(() => { const P = window.__play; P.setWeather('night-rain'); P.teleport(-300, -7.15); P.setSpeed(16); P.setInput({ throttle: 1, steer: 0 }); });
    await sleep(1200);
    const rain = await page.evaluate(() => ({ fx: window.__play.heroFxInfo(), hero: window.__play.heroModelInfo(), weather: window.__play.getWeather().weather }));
    rec.metrics.rain = { weather: rain.weather, poncho: rain.fx.poncho, ponchoMesh: rain.fx.ponchoMesh, spray: rain.fx.spray, lamp: rain.fx.lamp, beam: rain.fx.beamVisible, pool: rain.fx.poolVisible, glb: rain.hero.glb, riderVisible: rain.hero.riderVisible };
    check('雨夜联动·雨披与车灯：poncho=true / ponchoMesh=true（挂在新的 rider 组上不丢）+ GLB 骑手可见 + 车灯光束/地面光斑亮起',
      rain.fx.poncho === true && rain.fx.ponchoMesh === true && rain.hero.glb === true && rain.hero.riderVisible === true && rain.fx.beamVisible === true && rain.fx.poolVisible === true,
      rec.metrics.rain);
    await shot('mp-06-雨夜骑行-雨披骑手.png', '雨夜骑行追尾：黄色雨披覆盖 Antony 骑手 + 车轮水雾 + 车灯');
    await page.evaluate(() => window.__play.setPhoto(true));
    await sleep(450);
    await setPhotoView(Math.PI / 2, 0.12, 3.0);
    await shot('mp-07-雨夜骑行-侧视近景.png', '雨夜拍照侧视：雨披兜帽/盔顶、车灯光束、湿路反光');
    await page.evaluate(() => { window.__play.setPhoto(false); window.__play.setCamera('chase'); });
    await sleep(500);
    await page.evaluate(() => window.__play.setInput({ throttle: 0, brake: 0 }));

    // ---- 5. 行人近景（沿用 content-visual 的取景逻辑：找一名新增类型行人，把轨道相机放到行人正前方回看） ----
    await page.evaluate(() => { const P = window.__play; P.setAutoEvents(false); P.setCollisions(false); P.setInvuln(99999); P.setClimate({ season: 'summer', time: 'day', weather: 'clear' }, true); P.teleport(-566, -6.9); P.setSpeed(0); P.setHeading(0); });
    await sleep(1000);
    const pedShot = await page.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      const items = P.pedestriansInfo().items;
      const NEW = ['kid', 'sanitation', 'dogWalker'];
      const inZone = (i, a, b) => i.x < 0 && NEW.includes(i.archetype) && i.z > a && i.z < b;
      let pick = null;
      for (const arch of ['dogWalker', 'sanitation', 'kid']) { pick = items.find(i => inZone(i, -680, -500) && i.archetype === arch && i.dir > 0); if (pick) break; }
      if (!pick) pick = items.find(i => inZone(i, -700, -400) && i.dir > 0) || items.find(i => inZone(i, -700, -400));
      if (!pick) return null;
      const camX = Math.max(-10.6, Math.min(-6.5, pick.x + 0.9));
      P.teleport(pick.z + 4.6, camX); P.setHeading(0); P.setSpeed(0); P.setInput({ throttle: 0, brake: 0 });
      P.setPhoto(true);
      const st = P.getState();
      const w = P.pedestriansInfo().items.find(i => i.archetype === pick.archetype && i.x < 0 && Math.abs(i.z - (pick.z + 1.6)) < 6) || pick;
      const dx = w.x - st.x, dz = w.z - st.z; const heroDist = Math.hypot(dx, dz);
      const targetAz = Math.atan2(dx, dz), targetEl = 0.05, targetDist = Math.max(2.4, Math.min(11, heroDist + 3.2));
      const ps0 = P.photoState(); const norm = (a) => { while (a > Math.PI) a -= Math.PI * 2; while (a < -Math.PI) a += Math.PI * 2; return a; };
      P.photoOrbit(-norm(targetAz - ps0.az) / 0.006, (targetEl - ps0.el) / 0.004); P.photoZoom(targetDist - ps0.dist);
      await sleep(600); P.renderNow();
      const ps = P.photoState();
      return { archetype: pick.archetype, dir: pick.dir, pickedZ: +pick.z.toFixed(1), photo: { az: +ps.az.toFixed(2), el: +ps.el.toFixed(2), dist: +ps.dist.toFixed(2), on: ps.on } };
    });
    rec.metrics.pedShot = pedShot;
    await shot('mp-08-行人v31-近景.png', `经典白天·拍照模式行人近景（${pedShot ? pedShot.archetype : '—'}）：圆角胶囊四肢 / 提分段头身 / 伞面提分段`);
    await page.evaluate(() => { window.__play.setPhoto(false); window.__play.setCamera('chase'); });
    await sleep(400);

    // ---- 6. AI 车流近景：先冻结（拍照模式），把主角停在一辆巡航车流旁 1.3 m，轨道相机越过车流回看主角 ----
    const trafficShot = await page.evaluate(async () => {
      const P = window.__play; const sleep = ms => new Promise(r => setTimeout(r, ms));
      P.setWeather('night-rain'); P.setSpeed(0); P.setInput({ throttle: 0, brake: 0 });
      await sleep(200);
      const spots = P.trafficSpots();
      const pick = spots.filter(s => s.state === 'cruise').sort((a, b) => (a.kind === 'commuter' ? 0 : 1) - (b.kind === 'commuter' ? 0 : 1))[0];
      P.setPhoto(true); // 冻结车流
      await sleep(300);
      P.teleport(pick.z + 0.4, pick.x + 1.35); P.setHeading(0); P.setSpeed(0); P.setInput({ throttle: 0, brake: 0 });
      await sleep(300);
      const st = P.getState();
      const dx = pick.x - st.x, dz = pick.z - st.z; const heroDist = Math.hypot(dx, dz);
      const targetAz = Math.atan2(dx, dz), targetEl = 0.1, targetDist = Math.max(2.4, Math.min(9, heroDist + 3.4));
      const ps0 = P.photoState(); const norm = (a) => { while (a > Math.PI) a -= Math.PI * 2; while (a < -Math.PI) a += Math.PI * 2; return a; };
      P.photoOrbit(-norm(targetAz - ps0.az) / 0.006, (targetEl - ps0.el) / 0.004); P.photoZoom(targetDist - ps0.dist);
      await sleep(600); P.renderNow();
      const ps = P.photoState();
      return { pick, hero: { x: st.x, z: st.z }, photo: { az: +ps.az.toFixed(2), el: +ps.el.toFixed(2), dist: +ps.dist.toFixed(2) } };
    });
    rec.metrics.trafficShot = trafficShot;
    await shot('mp-09-AI车流-雨夜近景.png', '雨夜拍照：主角 Antony 骑手与 AI 车流（程序化简化骑手仍在，作为诚实边界对照）同框');
    await page.evaluate(() => { window.__play.setPhoto(false); window.__play.setCamera('chase'); });
    await sleep(500);

    // ---- 7. 性能预算：夏·白天·晴，teleport(-260,-7.0) 油门，连续 24 × 250 ms 采样取均值（GTAO/反射隔帧→单点采样会 2× 跳动；12 采样会因相位随机偏高撞线，2026-12-21 加长到 6 s 平滑隔帧抖动） ----
    await page.evaluate(() => { const P = window.__play; P.setClimate({ season: 'summer', time: 'day', weather: 'clear' }, true); P.teleport(-260, -7.0); P.setHeading(0); P.setInvuln(99999); P.setCollisions(false); P.setAutoEvents(false); P.setInput({ throttle: 1, steer: 0 }); });
    await sleep(1500); // 等镜头/气候过渡稳定
    const samples = [];
    for (let i = 0; i < 24; i++) { await sleep(250); const s = await page.evaluate(() => window.__play.stats()); samples.push({ fps: +Number(s.fps).toFixed(1), calls: s.calls, tris: s.tris, deg: s.autoDegraded }); }
    const avg = (k) => +(samples.reduce((a, b) => a + b[k], 0) / samples.length).toFixed(2);
    const perf = { fpsAvg: avg('fps'), fpsMin: Math.min(...samples.map(s => s.fps)), callsAvg: Math.round(avg('calls')), callsMax: Math.max(...samples.map(s => s.calls)), trisAvg: Math.round(avg('tris')), trisMax: Math.max(...samples.map(s => s.tris)), autoDegraded: samples.some(s => s.deg), samples: samples.map(s => `${s.fps}|${s.calls}|${s.tris}`) };
    rec.metrics.perf = { ...perf, renderer: init.stats.renderer, note: '对照：上一轮 play-smoke 单点采样 1766 calls / 1,149,245 tris / 39.3 fps（隔帧渲染单点波动大，仅作量级参考）' };
    check(`性能预算（桌面·白天晴·均值 24 采样）：fps 均值 ≥ ${BUDGET.minFps} / draw calls 均值 ≤ ${BUDGET.avgMaxCalls} / 三角面均值 ≤ ${(BUDGET.avgMaxTris / 1e6).toFixed(1)}M / 未触发自动降档`,
      (LITE ? perf.fpsAvg > 0 : perf.fpsAvg >= BUDGET.minFps) && perf.callsAvg <= BUDGET.avgMaxCalls && perf.trisAvg <= BUDGET.avgMaxTris && perf.autoDegraded === false,
      perf);
    await shot('mp-10-运行态-性能采样帧.png', '性能采样同帧（z=-260 非机动车道·白天晴）：Antony 骑手 + 街景 + 车流 + 行人');
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }
  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length, screenshots: rec.screenshots.length };
  fs.writeFileSync(path.join(OUT, 'model-precision-review.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`模型精度验收 ${rec.summary.passed}/${rec.summary.total} 通过；截图 ${rec.summary.screenshots} 张；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main();