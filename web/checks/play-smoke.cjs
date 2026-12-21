// Web 成品线 S3 完整版（web/play）—— 自动回归与截图取证
//
//   cd web/checks && node play-smoke.cjs
// 产物：验收/M0/Web成品线-S3-20261217/*.png + result.json
// 可用环境变量：PW_CHANNEL=chromium 供 CI 使用（默认 msedge）；
// SZDQ_SMOKE_LITE=1 供无 GPU 的 CI 软件渲染使用（960×540、ao=0、dpr=0.5、放宽动作/等待超时与帧率门限）。
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

// SZDQ_SMOKE_OUT 仅改证据落盘目录，便于自检 before/after 对照；未指定时写入当次独立证据目录，避免覆盖历史验收。
const OUT_DIR = process.env.SZDQ_SMOKE_OUT ? path.join(REPO_ROOT, '验收', 'M0', process.env.SZDQ_SMOKE_OUT) : evidenceDir('Web成品线');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LAUNCH_ARGS = (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean);
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const Q_LITE = LITE ? '&ao=0&dpr=0.5&lite=1' : '';
const VIEW = LITE ? { width: 960, height: 540 } : { width: 1440, height: 810 };
const VIEW_PWA = LITE ? { width: 960, height: 540 } : { width: 1280, height: 720 };
const SLOW_TIMEOUT = LITE ? 120000 : 30000;
const WAIT_TIMEOUT = LITE ? 60000 : 8000;
const MIN_FPS_DESKTOP = LITE ? 8 : 20;
const MIN_FPS_MOBILE = LITE ? 8 : 12;

async function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play/index.html`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: LAUNCH_ARGS });
  const rec = {
    ranAt: new Date().toISOString(),
    url: base,
    lite: LITE,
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
    if (LITE) await page.evaluate(() => window.__play && window.__play.renderNow && window.__play.renderNow());
    const p = path.join(OUT_DIR, file);
    await page.screenshot({ path: p });
    rec.screenshots.push({ file, label });
    console.log(`[shot] ${file}`);
  }

  // ================= 桌面端主流程 =================
  const context = await browser.newContext({ viewport: VIEW });
  const page = await context.newPage();
  page.setDefaultTimeout(SLOW_TIMEOUT);
  page.setDefaultNavigationTimeout(LITE ? 120000 : 60000);
  attach(page, 'desktop');
  let fatal = null;
  try {
    const t0 = Date.now();
    await page.goto(`${base}?weather=night-rain&seed=12345&nosw=1${Q_LITE}`, { waitUntil: 'load', timeout: LITE ? 120000 : 60000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    rec.metrics.loadMs = Date.now() - t0;
    check('load: 场景与配置加载完成', rec.metrics.loadMs < 90000, { loadMs: rec.metrics.loadMs });

    const cfgInfo = await page.evaluate(() => window.__play.getConfig());
    rec.metrics.config = { sources: cfgInfo.sources.length, errors: cfgInfo.errors, events: cfgInfo.events.length, values: cfgInfo.values };
    check('config: 读取 game/Assets/Config 成功（12 M1 + 88 扩展 = 100 事件）', cfgInfo.sources.length >= 4 && cfgInfo.events.length === 100, { sources: cfgInfo.sources.length, events: cfgInfo.events.length, errors: cfgInfo.errors });
    check('config: 参数与需求基准一致', cfgInfo.values.maxSpeedKmh === 25 && cfgInfo.values.accelTime0to20s === 4.5 && cfgInfo.values.brakeDistance20DryM === 3.2 && cfgInfo.values.minTurnRadiusM === 1.8 && cfgInfo.values.maxLeanDeg === 18 && cfgInfo.values.batteryStartPercent === 40, cfgInfo.values);

    const wi = await page.evaluate(() => window.__play.worldInfo());
    rec.metrics.world = { streetLength: wi.street.length, routeLength: wi.route.length, buildings: wi.buildings, signs: wi.signs, traffic: wi.traffic, pedestrians: wi.pedestrians, shops: wi.shops };
    check('world: S3 长街 800m 路线 + 建筑/招牌/行人/店铺/车流就位', wi.route.length >= 800 && wi.street.length >= 850 && wi.buildings > 100 && wi.signs > 200 && wi.pedestrians >= 30 && wi.traffic >= 10 && wi.shops >= 6, rec.metrics.world);
    const eco0 = await page.evaluate(() => window.__play.ecologyInfo());
    rec.metrics.ecology = eco0;
    check('eco: 生态 v3 就位（40 名 10 类行人含校服/环卫/遛狗人/摊主/看手机；12 辆 2 类车流含 2 辆逆行）',
      eco0.pedestrians.count === 40 && ['commuter', 'phone', 'courier', 'student', 'elder', 'kid', 'sanitation', 'dogWalker', 'browser', 'vendor'].every(k => (eco0.pedestrians.archetypes[k] || 0) >= 1) && eco0.pedestrians.drawCalls === 20 &&
      eco0.traffic.count >= 12 && (eco0.traffic.kinds.delivery || 0) >= 1 && (eco0.traffic.kinds.commuter || 0) >= 1 && eco0.traffic.wrongWay >= 2,
      { p: eco0.pedestrians, t: eco0.traffic });

    await sleep(700);
    await shot(page, '01-开始界面.png', '开始界面：800m S3 长街、经典四场景选择、操作说明、存档码导入（经典雨夜入口）');
    check('ui: 加载后显示开始界面', (await page.evaluate(() => window.__play.getHud().startVisible)) === true);

    await page.click('#btn-start', { timeout: SLOW_TIMEOUT });
    await sleep(LITE ? 1400 : 900);
    const hud0 = await page.evaluate(() => window.__play.getHud());
    check('start: 点击开始后进入骑行 HUD', hud0.startVisible === false && hud0.routeDest === '800 m', { routeDest: hud0.routeDest, weather: hud0.weather });
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.resetSave(); });

    // 油门 + 加速
    await page.keyboard.down('w');
    await sleep(1600);
    let st = await page.evaluate(() => window.__play.getState());
    const hud1 = await page.evaluate(() => window.__play.getHud());
    rec.metrics.after1600ms = { speedKmh: +(st.speed * 3.6).toFixed(2), z: +st.z.toFixed(2), hudSpeed: hud1.speed };
    check('ride: 按住 W 前进且 HUD 速度一致', st.speed > 0.8 && Math.abs(Number(hud1.speed) - Math.round(st.speed * 3.6)) <= 1, { speedKmh: +(st.speed * 3.6).toFixed(1), hud: hud1.speed, z: +st.z.toFixed(1) });
    check('ride: 0→20 km/h 加速迟滞（1.6s 内未超过 20）', st.speed * 3.6 < 20, { speedKmh: +(st.speed * 3.6).toFixed(1) });
    await shot(page, '02-骑行-雨夜.png', '雨夜骑行：追尾镜头、HUD、湿路反射、800m 长街');

    await sleep(2600);
    st = await page.evaluate(() => window.__play.getState());
    rec.metrics.s1LimitKmh = +(st.speed * 3.6).toFixed(2);
    check('section: S1 园区出口限速 10 km/h（按住 W 到底也不超）', st.speed * 3.6 <= 10.05 && st.speed * 3.6 > 8, { speedKmh: rec.metrics.s1LimitKmh, section: st.section });
    // 切到 S3 主干道测试新国标 25 km/h 硬上限 + 刹车
    await page.keyboard.up('w');
    await page.evaluate(() => { window.__play.teleport(-300, -7.0); window.__play.setHeading(0); window.__play.setSpeed(0); });
    await page.keyboard.down('w');
    await sleep(6000);
    st = await page.evaluate(() => window.__play.getState());
    rec.metrics.topSpeedKmh = +(st.speed * 3.6).toFixed(2);
    check('ride: S3 最高速度硬上限 ≤ 25 km/h', st.speed * 3.6 <= 25.05 && st.speed * 3.6 > 22, { speedKmh: +(st.speed * 3.6).toFixed(2), section: st.section });
    const zBeforeBrake = st.z;
    await page.keyboard.up('w');
    await page.keyboard.down('s');
    await sleep(1500);
    await page.keyboard.up('s');
    st = await page.evaluate(() => window.__play.getState());
    rec.metrics.afterBrake = { speedKmh: +(st.speed * 3.6).toFixed(2), dz: +(st.z - zBeforeBrake).toFixed(2) };
    check('ride: 刹车减速（雨夜 ×1.4 制动距离）', st.speed * 3.6 < 10, { speedKmh: +(st.speed * 3.6).toFixed(2) });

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

    // 视角切换 V + 第一人称 3D 仪表盘
    await page.evaluate(() => window.__play.teleport(-40, -7.0));
    await page.evaluate(() => window.__play.setHeading(0));
    await page.keyboard.down('w');
    await sleep(900);
    await page.keyboard.press('v');
    await sleep(500);
    const cam1 = (await page.evaluate(() => window.__play.stats())).camera;
    const camPosFirst = (await page.evaluate(() => window.__play.getCamera())).pos;
    await shot(page, '11-第一人称-仪表盘.png', '第一人称视角：车把 3D 数字仪表盘（速度/电量/时钟）');
    await page.keyboard.press('v');
    await sleep(350);
    const cam2 = (await page.evaluate(() => window.__play.stats())).camera;
    await page.keyboard.press('v');
    await sleep(350);
    const cam3 = (await page.evaluate(() => window.__play.stats())).camera;
    await page.keyboard.up('w');
    check('camera: V 在追尾/第一人称/远景间切换', cam1 === 'first' && cam2 === 'far' && cam3 === 'chase', { cam1, cam2, cam3, firstPos: camPosFirst.map(v => +v.toFixed(2)) });

    // 五段场景装配 + 图生3D 资产加载（scooter 为 Draco 压缩 GLB，验证 DRACOLoader 解码链路）
    const secInfo = await page.evaluate(() => window.__play.getSections());
    rec.metrics.sections = { models: secInfo.models, counts: secInfo.counts, visible: secInfo.visible, rootParent: secInfo.rootParent };
    check('sections: 五段场景装配 + SF3D 电鸡（Draco）解码加载成功', secInfo.models && secInfo.models.scooter === true && secInfo.rootVisible === true && secInfo.rootParent === 'Scene' && secInfo.counts && Object.keys(secInfo.counts).length === 5 && Object.values(secInfo.visible).some(Boolean), { models: secInfo.models, counts: secInfo.counts, visible: secInfo.visible });

    // ===== 五段路线：S4 步行街（R04 限行 + 推行）、S5 深巷收窄 + 五段专属场景截图 =====
    await page.evaluate(() => { window.__play.setWeather('dusk-wet'); window.__play.teleport(-516, -7.0); window.__play.setHeading(0); window.__play.setCamera('chase'); window.__play.setSpeed(22); });
    await page.keyboard.down('w');
    await sleep(500);
    await page.keyboard.up('w');
    await sleep(700);
    const evR04 = await page.evaluate(() => window.__play.getEvent());
    st = await page.evaluate(() => window.__play.getState());
    check('section: 超速驶入 S4 步行街触发 R04「误入一级限行区」', st.section === 'S4' && evR04 && evR04.id === 'R04' && evR04.kind === 'choice' && evR04.choices.length === 2, { section: st.section, z: +st.z.toFixed(1), event: evR04 && evR04.id });
    await shot(page, '15-S4-误入步行街-R04.png', 'S4 电子市场步行街入口：牌楼 + 限行公告牌 + R04 事件（掉头 / 下车推行）');
    if (evR04 && evR04.id === 'R04') {
      await page.evaluate(() => window.__play.choose(1));
      await sleep(300);
      st = await page.evaluate(() => window.__play.getState());
      const hR04 = await page.evaluate(() => window.__play.getHud());
      check('section: 选择推行 → 进入推车模式（限速 6 km/h、HUD 推行徽标、解锁「限行区」）', st.pushing === true && st.section === 'S4' && st.speed * 3.6 <= 6.05 && hR04.pushOn === true && hR04.routeZone.includes('S4') && st.chronicle.includes('限行区'), { pushing: st.pushing, speedKmh: +(st.speed * 3.6).toFixed(2), pushOn: hR04.pushOn, chronicle: st.chronicle });
    }
    const batBefore = (await page.evaluate(() => window.__play.getState())).battery;
    await page.keyboard.down('w');
    await sleep(1600);
    await page.keyboard.up('w');
    st = await page.evaluate(() => window.__play.getState());
    check('section: S4 步行街电门无效（推行 ≤ 6 km/h、不耗电）', st.speed * 3.6 <= 6.05 && st.battery === batBefore && st.pushing === true, { speedKmh: +(st.speed * 3.6).toFixed(2), batteryBefore: batBefore, batteryAfter: st.battery });
    await page.evaluate(() => window.__play.teleport(-546, -7.15));
    await sleep(900);
    await shot(page, '16-S4-步行街-灯笼与地砖.png', 'S4 步行街中段：灯笼串、地砖铺装、摊位遮阳棚、霓虹竖招、推行徽标');

    await page.evaluate(() => { window.__play.teleport(-690, -5.0); window.__play.setHeading(0); });
    await page.keyboard.down('w');
    await sleep(1500);
    await page.keyboard.up('w');
    st = await page.evaluate(() => window.__play.getState());
    const hS5 = await page.evaluate(() => window.__play.getHud());
    check('section: S5 深巷车道收窄 + 限速 10 km/h', st.section === 'S5' && st.x <= -5.65 + 0.02 && st.x >= -8.06 && st.speed * 3.6 <= 10.05 && hS5.section === 'S5' && hS5.pushOn === false, { section: st.section, x: +st.x.toFixed(2), speedKmh: +(st.speed * 3.6).toFixed(2), routeHint: hS5.routeHint });
    await sleep(500);
    await shot(page, '17-S5-城中村深巷.png', 'S5 城中村深巷：握手楼夹墙、晾衣杆、空调外机、竖招牌、肠粉摊与家门口');

    await page.evaluate(() => { window.__play.setWeather('dusk-wet'); window.__play.teleport(40, -7.15); window.__play.setHeading(0); });
    await sleep(900);
    await shot(page, '18-S1-写字楼园区出口.png', 'S1 写字楼园区出口：园区门架、道闸、保安亭、充电桩棚、导视牌与停放的电鸡');
    await page.evaluate(() => window.__play.teleport(-96, -7.15));
    await sleep(900);
    await shot(page, '19-S2-商务区辅道.png', 'S2 商务区辅道：公交站台/候车亭、地铁口、咖啡外摆、绿篱花箱与停放车辆');
    await page.evaluate(() => window.__play.teleport(-268, -7.15));
    await sleep(900);
    await shot(page, '19b-S3-路牌门架与人行天桥.png', 'S3 主干道三分离：蓝色路牌门架、人行天桥、隔离花箱护栏');
    await page.evaluate(() => { window.__play.setWeather('night-rain'); window.__play.teleport(-50, -7.0); window.__play.setHeading(0); });
    await sleep(400);

    // 音频：五层总线 + 自适应分层配乐 + 路段环境 + 连续电机合成 + 事件音效库
    await page.keyboard.press('f');
    await sleep(300);
    const audioSt = await page.evaluate(() => window.__play.audioState());
    const step0 = audioSt.musicStep;
    await sleep(1000);
    const audioSt2 = await page.evaluate(() => window.__play.audioState());
    rec.metrics.audio = {
      ready: audioSt2.ready, context: audioSt2.contextState, musicOn: audioSt2.musicOn,
      musicStep0: step0, musicStep1: audioSt2.musicStep, buffers: audioSt2.bufferCount,
      fallbackMusic: audioSt2.fallbackMusic
    };
    check('audio: Web Audio 启动且分层配乐在推进（90 BPM / 12 小节）', (audioSt2.ready || audioSt2.contextState !== 'none') && audioSt2.musicOn === true && audioSt2.musicStep > step0, rec.metrics.audio);

    // 等 48 项 Ogg Opus 资产全部解码（异步不阻塞开始；失败 0）
    let aAssets = null;
    try {
      await page.waitForFunction(() => {
        const a = window.__play.audioState();
        return a.assetsTotal > 0 && a.assetsLoaded >= a.assetsTotal;
      }, null, { timeout: WAIT_TIMEOUT });
      aAssets = await page.evaluate(() => window.__play.audioState());
    } catch (e) {
      aAssets = await page.evaluate(() => window.__play.audioState());
    }
    rec.metrics.audio.assets = {
      total: aAssets.assetsTotal, loaded: aAssets.assetsLoaded, failed: aAssets.assetsFailed,
      ready: aAssets.assetsReady, buffers: aAssets.bufferCount, layerSources: aAssets.layerSources,
      fallbackMusic: aAssets.fallbackMusic
    };
    check('audio: 全部 Ogg Opus 资产解码（2026-12-20 起含 33 项新事件音效 + musicLead 动机轨，读取 manifest 计数）',
      aAssets.assetsTotal >= 82 && aAssets.assetsLoaded === aAssets.assetsTotal && aAssets.assetsFailed === 0 &&
      aAssets.assetsReady === true && aAssets.bufferCount === aAssets.assetsTotal &&
      ['musicMain', 'musicTension', 'musicRhythm', 'musicRelease', 'musicLead'].every(k => (aAssets.layerSources || []).includes(k)) && aAssets.layerSources.length === 5 && aAssets.fallbackMusic === false,
      rec.metrics.audio.assets);

    // 分层配乐 / 环境层：随 S1→S3→S4→S5 与天气切换
    async function audioAtZ(z) {
      await page.evaluate((zz) => window.__play.teleport(zz, -7.0), z);
      await sleep(450);
      return await page.evaluate(() => {
        const a = window.__play.audioState();
        return { section: a.section, layers: a.layers, amb: a.amb };
      });
    }
    const l1 = await audioAtZ(-50);
    const l3 = await audioAtZ(-300);
    const l4 = await audioAtZ(-600);
    const l5 = await audioAtZ(-700);
    rec.metrics.audio.layers = { S1: l1.layers, S3: l3.layers, S4: l4.layers, S5: l5.layers };
    rec.metrics.audio.amb = { S1: l1.amb, S4: l4.amb, S5: l5.amb };
    check('audio: 动态分层配乐随路段切换（S1 园区→S3 三分离→S4 步行街→S5 深巷）',
      l1.section === 'S1' && l3.section === 'S3' && l4.section === 'S4' && l5.section === 'S5' &&
      l4.layers.rhythm > l1.layers.rhythm + 0.25 && l4.layers.rhythm > l3.layers.rhythm + 0.08 &&
      l5.layers.release > l3.layers.release + 0.35 && l5.layers.release > l5.layers.main,
      rec.metrics.audio.layers);
    check('audio: 五段环境层 + 暴雨层随场景/天气响应（舒适化母带后 HEAVY_RAIN_WEIGHT=0.65，S1 园区遮挡 ×0.78）',
      l1.amb.rainAmount > 0.8 && l1.amb.weights.bedCity > 0.3 && l1.amb.weights.ambOffice > 0.5 && l1.amb.weights.ambHeavyRain > 0.35 &&
      l4.amb.weights.ambMarket > 0.8 && l5.amb.weights.ambVillage > 0.8,
      { S1: l1.amb.weights, S4: l4.amb.weights, S5: l5.amb.weights });

    // 连续电机合成：10 km/h → 20 km/h 频率线性翻倍，6 阶啸叫 = 6·f_e
    await page.evaluate(() => { window.__play.teleport(-300, -7.0); window.__play.setSpeed(0); });
    await sleep(300);
    const m0 = (await page.evaluate(() => window.__play.audioState())).motor;
    await page.evaluate(() => window.__play.setSpeed(10));
    await sleep(350);
    const m1 = (await page.evaluate(() => window.__play.audioState())).motor;
    await page.evaluate(() => window.__play.setSpeed(20));
    await sleep(350);
    const m2 = (await page.evaluate(() => window.__play.audioState())).motor;
    const hzRatio = m2.hz / Math.max(0.001, m1.hz);
    rec.metrics.audio.motor = { m0, m1, m2, hzRatio: +hzRatio.toFixed(3) };
    check('audio: 电机连续合成频率随车速线性变化（f_e=5.0841Hz/km/h，6 阶啸叫）',
      m1.hz > 45 && m1.hz < 58 && m2.hz > 95 && m2.hz < 108 && Math.abs(hzRatio - 2) < 0.12 &&
      Math.abs(m2.whineHz - m2.hz * 6) < 0.6 && m2.active === true && m2.gain > 0.02 &&
      m2.mode === 'synth+sample' && m2.windGain > m1.windGain && m0.active === false,
      rec.metrics.audio.motor);

    // 载具喇叭触发记录
    await page.evaluate(() => { window.__play.teleport(-50, -7.0); window.__play.setSpeed(0); });
    await sleep(250);
    const beforeSfx = await page.evaluate(() => window.__play.audioState());
    await page.keyboard.press('f');
    await sleep(260);
    const afterHorn = await page.evaluate(() => window.__play.audioState());
    check('audio: 新国标喇叭采样触发（vehHorn，替换旧 392/494Hz 方波）',
      afterHorn.lastSfx === 'vehHorn' && afterHorn.sfxCount > beforeSfx.sfxCount,
      { hornSfx: afterHorn.lastSfx, sfxCount: [beforeSfx.sfxCount, afterHorn.sfxCount], recent: (afterHorn.recentSfx || []).slice(-4).map(x => x.name) });

    // 店铺互动
    await page.evaluate(() => { window.__play.teleport(-22, -7.0); window.__play.setSpeed(0); window.__play.setHeading(0); });
    await sleep(550);
    const hudShop = await page.evaluate(() => window.__play.getHud());
    await shot(page, '13-店铺互动.png', '路边店铺互动提示：老街糖水铺（芝麻糊 ¥5 起，心态 +6）');
    const stShop0 = await page.evaluate(() => window.__play.getState());
    await page.keyboard.press('e');
    await sleep(350);
    // 迭代 2：店铺选择层 —— 按 E 先打开面板（买 / 只看不买），确认前不扣钱
    const shopPanel = await page.evaluate(() => { const el = document.getElementById('shop-screen'); const cs = el ? getComputedStyle(el) : null; const btns = [...document.querySelectorAll('#shop-choices .shop-choice')].map(b => b.textContent.trim()); return { vis: el && !el.classList.contains('hidden') && cs.visibility !== 'hidden', name: (document.getElementById('shop-name') || {}).textContent, btns, wallet: window.__play.getState().wallet, choice: !!window.__play.shopChoice(), cancel: !!document.getElementById('btn-shop-cancel') }; });
    check('shop: 按 E 弹出店铺选择层（店名 + 分层商品 2 项：小吃·芝麻糊 / 饮料·杨枝甘露 + 不买出口；底栏冗余取消钮已移除），确认前不扣钱不耗时', shopPanel.vis === true && shopPanel.name.includes('糖水') && shopPanel.btns.length === 3 && shopPanel.btns[0].includes('小吃') && shopPanel.btns[0].includes('芝麻糊') && shopPanel.btns[1].includes('饮料') && shopPanel.btns[1].includes('杨枝甘露') && shopPanel.btns[2].includes('看看') && shopPanel.cancel === false && shopPanel.wallet === stShop0.wallet, shopPanel);
    await page.click('#shop-choices .shop-choice[data-shop-choice="0"]');
    await sleep(300);
    st = await page.evaluate(() => window.__play.getState());
    check('shop: 选「来一份」后消费 ¥5、心态 +6、记入已访店铺，面板关闭', st.wallet === stShop0.wallet - 5 && st.status === Math.min(100, stShop0.status + 6) && st.shopsVisited.includes('sugar') && st.purchased === 1 && !(await page.evaluate(() => !!window.__play.shopChoice() && !document.getElementById('shop-screen').classList.contains('hidden'))), { walletBefore: stShop0.wallet, walletAfter: st.wallet, statusBefore: stShop0.status, statusAfter: st.status, purchased: st.purchased });
    await sleep(350);
    check('shop: 同一家店不可重复购买', (await page.evaluate(() => window.__play.getState())).purchased === 1);
    const shopMarks = await page.evaluate(() => ({ marks: [...document.querySelectorAll('#shop-marks .shop-mark')].map(e => e.textContent.trim()), layerZ: getComputedStyle(document.getElementById('shop-marks')).zIndex }));
    check('shop: 购买后街边门头出现已购标记（#shop-marks 独立层，不遮挡交互）', shopMarks.marks.length >= 1 && shopMarks.marks.some(s => s.includes('已购')) && +shopMarks.layerZ >= 20, shopMarks);
    const sfxAfterShop = await page.evaluate(() => window.__play.audioState());
    check('audio: 店铺消费成功触发支付音效（evPayment）',
      (sfxAfterShop.recentSfx || []).some(x => x.name === 'evPayment'),
      { recent: (sfxAfterShop.recentSfx || []).slice(-5).map(x => x.name) });

    // 事件：选择型 T03（自动切电影·迎面镜头）
    await page.evaluate(() => { window.__play.teleport(-48, -7.0); window.__play.setHeading(0); window.__play.setSpeed(0); });
    await page.evaluate(() => window.__play.triggerEvent('T03'));
    await sleep(650);
    let ev = await page.evaluate(() => window.__play.getEvent());
    let hudEv = await page.evaluate(() => window.__play.getHud());
    const camOnT03 = (await page.evaluate(() => window.__play.getCamera())).mode;
    check('event: T03 弹出选择型事件横幅', ev && ev.kind === 'choice' && ev.id === 'T03' && ev.choices.length === 3 && hudEv.eventVisible, { id: ev && ev.id, choices: ev && ev.choices && ev.choices.length });
    check('cinematic: T03 迎面事件自动切电影·迎面镜头（≤3s）', camOnT03 === 'cine-front', { mode: camOnT03 });
    await shot(page, '03-事件-逆行电鸡.png', '事件横幅：T03 逆行电鸡迎面而来（电影·迎面镜头 + 三选项）');
    const stBefore = await page.evaluate(() => window.__play.getState());
    await page.keyboard.press('3');
    await sleep(500);
    await page.evaluate(() => window.__play.setCamera('chase'));
    st = await page.evaluate(() => window.__play.getState());
    ev = await page.evaluate(() => window.__play.getEvent());
    check('event: 数字键 3 选择后事件解决并扣状态', !ev && st.eventsResolved === stBefore.eventsResolved + 1 && st.status === stBefore.status - 15, { eventsResolvedBefore: stBefore.eventsResolved, eventsResolvedAfter: st.eventsResolved, statusBefore: stBefore.status, statusAfter: st.status });
    const sfxT03 = await page.evaluate(() => { const a = window.__play.audioState(); return { lastCueId: a.lastCueId, recent: (a.recentSfx || []).map(x => x.name), lastOutcome: a.lastOutcome, sfxCount: a.sfxCount }; });
    check('audio: 事件 cue 音效库触发（T03 → evT03Headon）',
      sfxT03.lastCueId === 'T03' && sfxT03.recent.includes('evT03Headon') && sfxT03.sfxCount > 0,
      { lastCueId: sfxT03.lastCueId, lastOutcome: sfxT03.lastOutcome, recent: sfxT03.recent.slice(-6) });

    // 事件：自动型 W01 暴雨切换天气
    await page.evaluate(() => window.__play.setWeather('day-clear'));
    await sleep(500);
    const stBeforeW = await page.evaluate(() => window.__play.getState());
    await page.evaluate(() => window.__play.triggerEvent('W01'));
    await sleep(600);
    st = await page.evaluate(() => window.__play.getState());
    const statsW = await page.evaluate(() => window.__play.stats());
    check('event: W01 突降暴雨切换为雨夜场景并扣心态', st.weather === 'night-rain' && statsW.weather === 'night-rain' && st.status === stBeforeW.status - 2, { weather: st.weather, statusBefore: stBeforeW.status, statusAfter: st.status });

    // 违规检测：走机动车道触发 R01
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

    // 事件慢动作 / 暂停边界
    await page.evaluate(() => { window.__play.teleport(-90, -7.0); window.__play.setSpeed(0); window.__play.setHeading(0); window.__play.triggerEvent('T04'); window.__play.setCamera('chase'); });
    await sleep(300);
    const ev1 = await page.evaluate(() => window.__play.getEvent());
    await page.keyboard.press('Escape');
    await sleep(200);
    const ev2a = await page.evaluate(() => window.__play.getEvent());
    await sleep(650);
    const ev2 = await page.evaluate(() => window.__play.getEvent());
    const pausedHud = await page.evaluate(() => window.__play.getHud());
    check('pause: Esc 打开暂停面板', pausedHud.pauseVisible === true);
    check('pause: 暂停时事件倒计时冻结', ev2a && ev2 && Math.abs(ev2a.timer - ev2.timer) < 0.01 && ev2.timer <= ev1.timer + 0.001, { beforePause: ev1 && +ev1.timer.toFixed(2), pausedA: ev2a && +ev2a.timer.toFixed(2), pausedB: ev2 && +ev2.timer.toFixed(2) });
    await shot(page, '05-暂停面板.png', '暂停面板：四季/五时段/七种天气 + 经典四场景切换、画质开关、声音/配乐开关、继续/重开');
    await page.click('#btn-resume');
    await sleep(450);
    const ev3 = await page.evaluate(() => window.__play.getEvent());
    check('pause: 继续后事件倒计时恢复且面板关闭', (await page.evaluate(() => window.__play.getHud().pauseVisible)) === false && ev3 && ev2 && ev3.timer < ev2.timer - 0.15, { resumedTimer: ev3 && +ev3.timer.toFixed(2) });
    await page.evaluate(() => window.__play.choose(1));
    await sleep(250);

    // 黄昏 → 入夜 连续时段
    await page.evaluate(() => { window.__play.teleport(-100, -7.0); window.__play.setSpeed(0); window.__play.setWeather('dusk-to-night'); window.__play.setClock(18 * 3600 + 300); });
    await sleep(900);
    const hudDusk = await page.evaluate(() => window.__play.getHud());
    await shot(page, '10-连续时段-黄昏.png', '黄昏 → 入夜 连续时段：18:05 黄昏雨后色调（刹车 ×1.2 起步）');
    await page.evaluate(() => window.__play.setClock(18 * 3600 + 70 * 60));
    await sleep(1000);
    const hudNight = await page.evaluate(() => window.__play.getHud());
    await shot(page, '10b-连续时段-入夜.png', '黄昏 → 入夜 连续时段：19:10 雨夜霓虹色调（刹车 ×1.4）');
    const stDusk = await page.evaluate(() => window.__play.getState());
    check('time: 黄昏→入夜 连续时段随游戏时钟插值切换', stDusk.weather === 'dusk-to-night' && hudDusk.weather.includes('黄昏') && hudNight.weather.includes('黄昏') && stDusk.clockSec > 19 * 3600, { weather: stDusk.weather, duskLabel: hudDusk.weather, nightLabel: hudNight.weather });

    // 电影镜头：手动 C 循环 side → front，3s 自动回落追尾
    await page.evaluate(() => { window.__play.setWeather('night-rain'); window.__play.teleport(-130, -7.0); window.__play.setHeading(0); window.__play.setCamera('chase'); });
    await page.keyboard.down('w');
    await sleep(1200);
    await page.keyboard.press('c');
    await sleep(600);
    const cine1 = await page.evaluate(() => window.__play.getCamera());
    await shot(page, '12-电影镜头-侧移.png', '电影镜头 1：低机位侧向跟拍（≤3s 自动回追尾）');
    let cineFellBack = true;
    try {
      await page.waitForFunction(() => window.__play.getCamera().mode === 'chase', null, { timeout: WAIT_TIMEOUT });
    } catch { cineFellBack = false; }
    const cineAfter = (await page.evaluate(() => window.__play.getCamera())).mode;
    await page.evaluate(() => window.__play.cinematic('cine-front'));
    await sleep(550);
    const cine2 = await page.evaluate(() => window.__play.getCamera());
    await shot(page, '12b-电影镜头-迎面.png', '电影镜头 2：车头前上方倒拍迎面镜头');
    await page.keyboard.up('w');
    check('cinematic: C 触发侧移镜头且 3s 自动回落；cine-front 可独立触发', cine1.mode === 'cine-side' && cine1.cineTimer > 0 && cine1.cineTimer <= 3.01 && cineFellBack && cineAfter === 'chase' && cine2.mode === 'cine-front' && cine2.cineTimer > 0 && cine2.cineTimer <= 3.01, { side: cine1.mode, sideTimer: +cine1.cineTimer.toFixed(2), fellBack: cineFellBack, after: cineAfter, front: cine2.mode, frontTimer: +cine2.cineTimer.toFixed(2) });
    await page.evaluate(() => window.__play.setCamera('chase'));

    // 拍照模式
    await page.evaluate(() => { window.__play.teleport(-170, -7.0); window.__play.setSpeed(0); window.__play.setHeading(0); });
    await sleep(450);
    await page.evaluate(() => window.__play.setPhoto(true));
    await sleep(500);
    const photoHud = await page.evaluate(() => window.__play.getHud());
    const d0 = (await page.evaluate(() => window.__play.getState())).distance;
    await page.keyboard.down('w');
    await sleep(650);
    await page.keyboard.up('w');
    const d1 = (await page.evaluate(() => window.__play.getState())).distance;
    check('photo: Tab 进入拍照模式（暂停模拟、隐藏 HUD、取景框显示）', photoHud.photoVisible === true && photoHud.bodyClass.includes('photo-mode') && Math.abs(d1 - d0) < 0.05, { photoVisible: photoHud.photoVisible, bodyClass: photoHud.bodyClass, distDelta: +(d1 - d0).toFixed(3) });
    const orb0 = await page.evaluate(() => window.__play.photoOrbit(120, 60));
    await page.evaluate(() => window.__play.photoZoom(-1.6));
    await sleep(500);
    const shotRes = await page.evaluate(() => window.__play.photoCapture());
    await sleep(300);
    await shot(page, '14-拍照模式.png', '拍照模式：自由轨道机位、取景框与拍摄计数');
    const ps = await page.evaluate(() => window.__play.photoState());
    check('photo: 轨道旋转 / 缩放 / 拍摄导出 JPEG 成功', orb0 && shotRes && shotRes.count === 1 && shotRes.length > 8000 && shotRes.prefix.startsWith('data:image/jpeg') && ps.on === true, { orbit: orb0, capture: shotRes && { count: shotRes.count, length: shotRes.length, prefix: shotRes.prefix } });
    await page.evaluate(() => window.__play.setPhoto(false));
    await sleep(300);
    const afterPhoto = await page.evaluate(() => window.__play.getHud());
    check('photo: 退出拍照恢复 HUD 与骑行', afterPhoto.photoVisible === false && !afterPhoto.bodyClass.includes('photo-mode'), { bodyClass: afterPhoto.bodyClass });

    // 性能采样（骑行中）
    await page.evaluate(() => { window.__play.teleport(-260, -7.0); window.__play.setHeading(0); });
    await page.keyboard.down('w');
    await sleep(2000);
    const statsRun = await page.evaluate(() => window.__play.stats());
    rec.metrics.runStats = statsRun;
    await page.keyboard.up('w');
    check('perf: 桌面运行态帧率', LITE ? statsRun.fps > 0 : statsRun.fps > MIN_FPS_DESKTOP, { fps: +statsRun.fps.toFixed(1), calls: statsRun.calls, tris: statsRun.tris, renderer: statsRun.renderer, lite: LITE, note: LITE ? 'lite 模式跳过逐帧 GL 绘制，仅验证主循环与统计可读，不代表真实渲染帧率' : undefined });

    // 见闻录（先解锁 F02 见闻），到家结算
    await page.evaluate(() => window.__play.triggerEvent('F02'));
    await sleep(500);
    const chronBefore = (await page.evaluate(() => window.__play.getState())).chronicle;
    await page.evaluate(() => window.__play.teleport(-757.4, -7.0));
    await page.evaluate(() => { window.__play.setHeading(0); window.__play.setSpeed(14); });
    await page.keyboard.down('w');
    await sleep(1600);
    await page.keyboard.up('w');
    await page.waitForFunction(() => window.__play.getHud().resultVisible === true, null, { timeout: WAIT_TIMEOUT });
    await sleep(700);
    const resultHud = await page.evaluate(() => window.__play.getHud());
    st = await page.evaluate(() => window.__play.getState());
    rec.metrics.result = { ending: resultHud.resultEnding, state: { clock: resultHud.clock, wallet: st.wallet, status: st.status, distance: +st.distance.toFixed(1), eventsResolved: st.eventsResolved, fines: st.fines, purchased: st.purchased }, saveCodePrefix: resultHud.saveCode.slice(0, 12) };
    check('finish: 到达 800m 终点弹出结算', resultHud.resultVisible === true && resultHud.resultEnding.length > 0 && st.phase === 'finished' && Math.abs(st.distance - 800) < 2, rec.metrics.result);
    check('save: 结算展示校验存档码与跨局见闻录', /^SZDQ1-[A-Za-z0-9_-]+\.[0-9a-z]+$/.test(resultHud.saveCode) && resultHud.chronicleAll.includes('见闻录') && chronBefore.length >= 1, { codeLen: resultHud.saveCode.length, chronicle: chronBefore });
    await shot(page, '06-结算界面.png', '到家结算：结局、8 项统计、跨局见闻录、存档码、再来一局');

    // 存档码导出 / 清空 / 导入
    const code = await page.evaluate(() => window.__play.exportSaveCode());
    await page.evaluate(() => window.__play.resetSave());
    const cleared = await page.evaluate(() => window.__play.getChronicle());
    const imp = await page.evaluate((c) => window.__play.importSaveCode(c), code);
    const bad = await page.evaluate(() => window.__play.importSaveCode('SZDQ1-broken.zzz'));
    const restored = await page.evaluate(() => window.__play.getChronicle());
    check('save: 存档码清空后导入可恢复见闻录，损坏码被校验拒绝', cleared.length === 0 && imp.ok === true && restored.length === chronBefore.length && bad.ok === false, { cleared: cleared.length, imported: imp.ok, restored: restored.length, bad: bad.error });

    // 重开
    await page.click('#btn-again');
    await sleep(800);
    st = await page.evaluate(() => window.__play.getState());
    check('restart: 再来一局重置状态', st.phase === 'riding' && Math.abs(st.distance) < 2 && st.eventsResolved === 0 && st.wallet === 50, { phase: st.phase, distance: +st.distance.toFixed(2), wallet: st.wallet });

    // 晴日 / 黄昏画面（800m 长街中段）
    await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setWeather('day-clear'); window.__play.teleport(-300, -7.0); });
    await page.keyboard.down('w');
    await sleep(1900);
    await shot(page, '07-骑行-晴日.png', '晴日骑行：S3 长街中段、沿街底商、行道树与行人');
    await page.keyboard.up('w');
    await page.evaluate(() => { window.__play.setWeather('dusk-wet'); window.__play.teleport(-420, -7.0); });
    await page.keyboard.down('w');
    await sleep(1600);
    await shot(page, '08-骑行-黄昏.png', '黄昏骑行：雨后暖色天光与湿路倒影');
    await page.keyboard.up('w');
    rec.metrics.live = await page.evaluate(() => window.__play.stats());

    // 可选：碰撞回归（碰撞开启状态下撞一下）
    await page.evaluate(() => { window.__play.setCollisions(true); window.__play.setWeather('night-rain'); window.__play.teleport(-500, -7.0); window.__play.setHeading(0); window.__play.setSpeed(0); });
    await sleep(1100);
    await page.evaluate(() => window.__play.crash('bike'));
    await sleep(250);
    st = await page.evaluate(() => window.__play.getState());
    check('crash: 摔车扣心态 15 / 损失 8 秒 / 1s 硬直', st.crashes >= 1 && st.stun > 0 && st.status <= 70 - 15 + 1, { crashes: st.crashes, stun: +st.stun.toFixed(2), status: st.status });
  } catch (e) {
    fatal = String(e && e.stack ? e.stack : e);
    console.error('[fatal]', fatal);
  }
  await context.close();

  // ================= 移动端触屏 =================
  try {
    const mctx = await browser.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true, deviceScaleFactor: LITE ? 1 : 2 });
    const mp = await mctx.newPage();
    mp.setDefaultTimeout(SLOW_TIMEOUT);
    mp.setDefaultNavigationTimeout(LITE ? 120000 : 60000);
    attach(mp, 'mobile');
    await mp.goto(`${base}?weather=night-rain&seed=777&touch=1&nosw=1${LITE ? '&ao=0&dpr=0.75&lite=1' : ''}`, { waitUntil: 'load', timeout: LITE ? 120000 : 60000 });
    await mp.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    const mStart = await mp.evaluate(() => {
      const p = document.querySelector('#start-screen .panel');
      const b = document.getElementById('btn-start').getBoundingClientRect();
      return { startTop: Math.round(b.top), startBottom: Math.round(b.bottom), vh: innerHeight, scrollH: p.scrollHeight, clientH: p.clientHeight, rows: document.querySelectorAll('#start-screen .climate-row').length };
    });
    check('mobile: 844×390 开始界面四行气候选择与主按钮同屏，不出现内部滚动', mStart.rows === 4 && mStart.startBottom <= mStart.vh - 16 && mStart.startTop >= 0 && mStart.scrollH <= mStart.clientH + 1, mStart);
    await mp.tap('#btn-start', { timeout: SLOW_TIMEOUT });
    await sleep(LITE ? 1400 : 900);
    await mp.evaluate(() => { window.__play.setAutoEvents(false); window.__play.setCollisions(false); });
    const touchUI = await mp.evaluate(() => ({
      bodyTouch: document.body.classList.contains('touch'),
      display: getComputedStyle(document.getElementById('touch-ui')).display,
      joy: !!document.getElementById('joy-zone')
    }));
    check('mobile: 触屏环境启用虚拟摇杆与踏板', touchUI.bodyTouch && touchUI.display !== 'none' && touchUI.joy, touchUI);
    const box = await mp.locator('#btn-throttle').boundingBox();
    if (box) {
      await mp.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
      await mp.dispatchEvent('#btn-throttle', 'pointerdown', { pointerId: 11, pointerType: 'touch', isPrimary: true, clientX: box.x + box.width / 2, clientY: box.y + box.height / 2 });
      await sleep(LITE ? 3200 : 2200);
      const mst = await mp.evaluate(() => window.__play.getState());
      const mstats = await mp.evaluate(() => window.__play.stats());
      rec.metrics.mobile = { speedKmh: +(mst.speed * 3.6).toFixed(2), fps: +mstats.fps.toFixed(1), calls: mstats.calls, tris: mstats.tris };
      check('mobile: 按住油门踏板电鸡加速', mst.speed * 3.6 > 1, rec.metrics.mobile);
      check('mobile: 模拟移动视口帧率可测', mstats.fps > MIN_FPS_MOBILE, { fps: rec.metrics.mobile.fps, calls: mstats.calls, lite: LITE, note: LITE ? 'lite 模式帧率仅代表主循环，不代表真实渲染帧率' : undefined });
      await mp.dispatchEvent('#btn-throttle', 'pointerup', { pointerId: 11, pointerType: 'touch', isPrimary: true });
    }
    await sleep(300);
    await shot(mp, '09-移动端触屏-横屏.png', '手机横屏 844×390：虚拟摇杆 + 油门/刹车/鸣笛踏板 + 紧凑 HUD');
    await mctx.close();
  } catch (e) {
    check('mobile: 触屏流程', false, String(e && e.message ? e.message : e));
  }

  // ================= PWA 离线 =================
  try {
    const octx = await browser.newContext({ viewport: VIEW_PWA });
    const op = await octx.newPage();
    op.setDefaultTimeout(SLOW_TIMEOUT);
    op.setDefaultNavigationTimeout(LITE ? 120000 : 60000);
    attach(op, 'offline');
    await op.goto(`${base}?weather=day-clear&seed=99${Q_LITE}`, { waitUntil: 'load', timeout: LITE ? 120000 : 60000 });
    await op.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    const swInfo = await op.evaluate(async () => {
      const manifest = !!document.querySelector('link[rel="manifest"]');
      if (!('serviceWorker' in navigator)) return { manifest, supported: false };
      const reg = await navigator.serviceWorker.ready;
      const t0 = Date.now();
      while (!navigator.serviceWorker.controller && Date.now() - t0 < 8000) await new Promise(r => setTimeout(r, 150));
      return { manifest, supported: true, scope: reg.scope, controller: !!navigator.serviceWorker.controller };
    });
    await sleep(3000); // 等首屏贴图/音频/配置进入运行时缓存
    const cacheInfo = await op.evaluate(async () => {
      const keys = await caches.keys();
      let n = 0;
      for (const k of keys) n += (await (await caches.open(k)).keys()).length;
      return { caches: keys, entries: n };
    });
    await octx.setOffline(true);
    await op.reload({ waitUntil: 'load', timeout: LITE ? 120000 : 60000 });
    await op.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    const offCfg = await op.evaluate(() => window.__play.getConfig());
    const offHud = await op.evaluate(() => window.__play.getHud());
    check('pwa: Service Worker 注册并控制页面，离线刷新后游戏仍可加载', swInfo.manifest && swInfo.supported && swInfo.controller && cacheInfo.entries > 20 && offCfg.sources.length >= 18 && offHud.startVisible === true, { sw: swInfo, cache: cacheInfo, offlineSources: offCfg.sources.length });
    await octx.setOffline(false);
    await octx.close();
  } catch (e) {
    check('pwa: Service Worker 注册并控制页面，离线刷新后游戏仍可加载', false, String(e && e.message ? e.message : e));
  }

  // ================= 100 事件库全量扫测 + 扩展结局「夜宵局」 =================
  try {
    const ectx = await browser.newContext({ viewport: VIEW_PWA });
    const ep = await ectx.newPage();
    ep.setDefaultTimeout(SLOW_TIMEOUT);
    ep.setDefaultNavigationTimeout(LITE ? 120000 : 60000);
    attach(ep, 'events');
    await ep.goto(`${base}?test=1&weather=night-rain&seed=4242&nosw=1${Q_LITE}`, { waitUntil: 'load', timeout: LITE ? 120000 : 60000 });
    await ep.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    const sweep = await ep.evaluate(() => {
      const p = window.__play; p.setAutoEvents(false); p.setCollisions(false);
      const ids = p.getConfig().events;
      const missing = [], autoIds = [], choiceIds = [];
      let badChoice = null;
      for (const id of ids) {
        p.triggerEvent(id);
        const ev = p.getEvent();
        if (!ev || ev.id !== id) { missing.push(id); continue; }
        if (ev.kind === 'choice') { choiceIds.push(id); const res = p.choose(0); if (!res) badChoice = id; }
        else autoIds.push(id);
      }
      return { total: ids.length, missing, auto: autoIds.length, choice: choiceIds.length, autoIds, badChoice, resolved: p.getState().eventsResolved };
    });
    rec.metrics.eventLibrary = sweep;
    check('events: 100 事件库全部可触发（12 M1 + 88 扩展，含四季/天气/人物新事件）', sweep.total === 100 && sweep.missing.length === 0 && sweep.auto + sweep.choice === 100 && !sweep.badChoice && sweep.resolved === sweep.choice, sweep);
    await ep.evaluate(() => { window.__play.restart(); window.__play.setAutoEvents(false); window.__play.setCollisions(false); window.__play.setClock(18 * 3600 + 20 * 60); });
    await sleep(500);
    await ep.evaluate(() => { window.__play.triggerEvent('P02'); });
    await sleep(250);
    const p02ev = await ep.evaluate(() => window.__play.getEvent());
    await ep.evaluate(() => window.__play.choose(0));
    await sleep(250);
    const p02 = await ep.evaluate(() => { const s = window.__play.getState(); window.__play.finish(); return { chronicle: s.chronicle, status: s.status, fines: s.fines, clockSec: s.clockSec }; });
    await ep.waitForFunction(() => window.__play.getHud().resultVisible === true, null, { timeout: WAIT_TIMEOUT });
    await sleep(250);
    const res2 = await ep.evaluate(() => window.__play.getHud());
    check('ending: 答应同事夜宵局 → 结算结局「夜宵局」', p02ev && p02ev.id === 'P02' && p02ev.choices.length === 2 && p02.chronicle.includes('夜宵局') && res2.resultEnding === '夜宵局', { event: p02ev && p02ev.id, ...p02, ending: res2.resultEnding });
    await shot(ep, '20-结局-夜宵局.png', '扩展结局：答应同事夜宵局 → 结算「夜宵局」（P02 + 见闻录）');
    await ectx.close();
  } catch (e) {
    check('events: 100 事件库与扩展结局', false, String(e && e.message ? e.message : e));
  }

  // ================= 气候系统：默认日景 + 四季 × 五时段 × 七种天气 + 事件联动 =================
  try {
    const cctx = await browser.newContext({ viewport: VIEW });
    const cp = await cctx.newPage();
    cp.setDefaultTimeout(SLOW_TIMEOUT);
    cp.setDefaultNavigationTimeout(LITE ? 120000 : 60000);
    attach(cp, 'climate');
    await cp.goto(`${base}?seed=20261218&nosw=1${Q_LITE}`, { waitUntil: 'load', timeout: LITE ? 120000 : 60000 });
    await cp.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });
    await sleep(800);

    // 1) 无参数默认：夏 · 白天 · 晴
    const def0 = await cp.evaluate(() => { const p = window.__play; return { w: p.getWeather(), c: p.getClimate(), hud: p.getHud() }; });
    rec.metrics.climateDefault = { selection: def0.w.selection, label: def0.w.meta && def0.w.meta.label, current: def0.c.current, fx: def0.c.fx };
    check('climate: 无参数默认进入「夏 · 白天 · 晴」日景（不再默认雨夜）',
      def0.w.weather === 'climate' && def0.w.selection && def0.w.selection.season === 'summer' && def0.w.selection.time === 'day' && def0.w.selection.weather === 'clear' &&
      def0.w.meta && def0.w.meta.label === '夏 · 白天 · 晴' && def0.c.current && def0.c.current.combo === true && def0.c.current.env === 'day-clear' &&
      def0.c.current.exposure >= 1.4 && def0.c.current.sun >= 9 && def0.c.current.rain === 0 && def0.c.brakeMul === 1 && def0.c.fx.motes > 0 && def0.hud.startVisible === true,
      { selection: def0.w.selection, label: def0.w.meta && def0.w.meta.label, current: def0.c.current, fx: def0.c.fx, clockStart: def0.hud.clock });
    await shot(cp, '21-开始界面-默认夏白天晴.png', '无参数默认：夏 · 白天 · 晴（浅色渐变菜单让出右侧日景街道，含四季/五时段/七种天气选择）');

    // 2) 开始菜单 chip：春 / 黄昏 / 小雨
    await cp.evaluate(() => window.__play.resetSave());
    await cp.click('#season-choice [data-season="spring"]');
    await cp.click('#time-choice [data-time="golden"]');
    await cp.click('#condition-choice [data-condition="light-rain"]');
    await sleep(500);
    const menuPick = await cp.evaluate(() => ({ w: window.__play.getWeather(), c: window.__play.getClimate(), hud: window.__play.getHud(), st: window.__play.getState(), kicker: document.getElementById('start-kicker').textContent }));
    check('climate: 开始菜单点击 春/黄昏/小雨 → 选择与 HUD/开场标语同步且时钟跳到 17:20',
      menuPick.w.selection && menuPick.w.selection.season === 'spring' && menuPick.w.selection.time === 'golden' && menuPick.w.selection.weather === 'light-rain' &&
      menuPick.w.meta.label === '春 · 黄昏 · 小雨' && menuPick.c.current.rain >= 0.28 && menuPick.c.brakeMul === 1.2 &&
      menuPick.st.clockSec === 17 * 3600 + 20 * 60 && menuPick.hud.weather === '春 · 黄昏 · 小雨' && menuPick.kicker.includes('春 · 黄昏 · 小雨') && menuPick.c.current.season === 'spring' && menuPick.c.current.timeKey === 'golden',
      { selection: menuPick.w.selection, label: menuPick.w.meta && menuPick.w.meta.label, stateClockSec: menuPick.st.clockSec, kicker: menuPick.kicker, weatherHud: menuPick.hud.weather, brakeMul: menuPick.c.brakeMul });

    // 回到夏·白天·晴并开始骑行
    await cp.evaluate(() => window.__play.setClimate({ season: 'summer', time: 'day', condition: 'clear' }, true));
    await cp.click('#btn-start', { timeout: SLOW_TIMEOUT });
    await sleep(LITE ? 1400 : 900);
    await cp.evaluate(() => { const p = window.__play; p.setAutoEvents(false); p.setCollisions(false); p.teleport(-300, -7.0); p.setHeading(0); });
    await cp.keyboard.down('w');
    await sleep(1700);
    const dayHud = await cp.evaluate(() => ({ hud: window.__play.getHud(), st: window.__play.getState(), cs: window.__play.stats() }));
    await shot(cp, '22-骑行-夏白天晴.png', '默认日景骑行：夏 · 白天 · 晴——蓝天、阳光投影、明亮沥青路面与沿街底商');
    await cp.keyboard.up('w');
    check('climate: 骑行 HUD 时钟/天气与 combo 状态一致（15:3x · 夏 · 白天 · 晴）',
      /^15:3\d$/.test(dayHud.hud.clock) && dayHud.hud.weather === '夏 · 白天 · 晴' && dayHud.st.weather === 'climate' && dayHud.cs.weather === 'climate' && dayHud.cs.climate === '夏 · 白天 · 晴',
      { clock: dayHud.hud.clock, weatherHud: dayHud.hud.weather, stWeather: dayHud.st.weather, statsWeather: dayHud.cs.weather, statsClimate: dayHud.cs.climate });

    // 3) 暂停面板 chip：冬 / 蓝调 / 小雨
    await cp.keyboard.press('Escape');
    await sleep(300);
    await cp.click('#pause-season [data-season="winter"]');
    await cp.click('#pause-time [data-time="blue"]');
    await cp.click('#pause-condition [data-condition="light-rain"]');
    await sleep(500);
    const pausePick = await cp.evaluate(() => ({ w: window.__play.getWeather(), c: window.__play.getClimate(), hud: window.__play.getHud() }));
    await shot(cp, '30-暂停面板-气候切换.png', '暂停面板：四季/五时段/七种天气 + 经典四场景四行 chips（当前 冬 · 蓝调 · 小雨）');
    await cp.click('#btn-resume');
    await sleep(500);
    const pauseAfter = await cp.evaluate(() => window.__play.getHud());
    check('climate: 暂停面板切换 冬/蓝调/小雨 → 湿路反光、刹车 ×1.2、HUD 同步并恢复骑行',
      pausePick.w.selection && pausePick.w.selection.season === 'winter' && pausePick.w.selection.time === 'blue' && pausePick.w.selection.weather === 'light-rain' &&
      pausePick.w.meta.label === '冬 · 蓝调 · 小雨' && pausePick.c.current.rain >= 0.28 && pausePick.c.current.wetness >= 0.74 && pausePick.c.current.reflect >= 0.78 && pausePick.c.brakeMul === 1.2 &&
      pausePick.c.foliage === 'winter' && pausePick.hud.pauseVisible === true && pauseAfter.pauseVisible === false && pauseAfter.weather === '冬 · 蓝调 · 小雨' && pauseAfter.clock === '18:05',
      { selection: pausePick.w.selection, label: pausePick.w.meta && pausePick.w.meta.label, current: pausePick.c.current, brakeMul: pausePick.c.brakeMul, foliage: pausePick.c.foliage, hudAfter: pauseAfter.weather, clockAfter: pauseAfter.clock });
    await cp.evaluate(() => { const p = window.__play; p.teleport(-430, -7.0); p.setHeading(0); p.setSpeed(0); });
    await cp.keyboard.down('w');
    await sleep(1500);
    await shot(cp, '25-冬-蓝调-小雨.png', '冬 · 蓝调 · 小雨：冷蓝海风天色、湿亮反光路面、路灯与车灯提前亮起');
    await cp.keyboard.up('w');

    // 4) 四季：树冠染色 + 季节粒子
    const seasonRes = await cp.evaluate(() => {
      const p = window.__play; const out = {};
      for (const s of ['spring', 'summer', 'autumn', 'winter']) {
        p.setClimate({ season: s, time: 'day', condition: 'clear' }, true);
        p.renderNow(); // 让气候粒子/树冠染色在下一帧生效后再取样
        const c = p.getClimate();
        out[s] = { petals: c.fx.petals, leaves: c.fx.leaves, motes: c.fx.motes, debris: c.fx.debris, foliage: c.foliage, sun: c.current.sun, exposure: c.current.exposure, env: c.current.env, season: c.current.season };
      }
      return out;
    });
    rec.metrics.climateSeasons = seasonRes;
    check('climate: 四季切换 → 树冠染色与季节粒子（春花瓣 72+浮尘 20 / 夏浮尘 32 / 秋落叶 54 / 冬无叶）',
      seasonRes.spring.petals === 72 && seasonRes.spring.motes === 20 && seasonRes.spring.foliage === 'spring' && seasonRes.spring.season === 'spring' &&
      seasonRes.summer.petals === 0 && seasonRes.summer.motes === 32 && seasonRes.summer.foliage === 'summer' &&
      seasonRes.autumn.leaves === 54 && seasonRes.autumn.foliage === 'autumn' && seasonRes.autumn.season === 'autumn' &&
      seasonRes.winter.foliage === 'winter' && seasonRes.winter.petals === 0 && seasonRes.winter.leaves === 0 && seasonRes.winter.sun < seasonRes.summer.sun, seasonRes);
    await cp.evaluate(() => { const p = window.__play; p.setClimate({ season: 'spring', time: 'day', condition: 'clear' }, true); p.teleport(-430, -7.0); p.setHeading(0); p.setSpeed(0); });
    await cp.keyboard.down('w');
    await sleep(1500);
    await shot(cp, '23-春-白天-晴.png', '春 · 白天 · 晴：木棉花瓣飘落、嫩绿树冠与明亮日景');
    await cp.keyboard.up('w');
    await cp.evaluate(() => { const p = window.__play; p.setClimate({ season: 'autumn', time: 'day', condition: 'clear' }, true); p.teleport(-530, -7.0); p.setHeading(0); p.setSpeed(0); });
    await cp.keyboard.down('w');
    await sleep(1500);
    await shot(cp, '24-秋-白天-晴.png', '秋 · 白天 · 晴：金黄树冠与飘落秋叶、通透暖阳');
    await cp.keyboard.up('w');

    // 5) 五时段：太阳光强单调递减 + 时钟/环境对应
    const timeRes = await cp.evaluate(() => {
      const p = window.__play; const out = {};
      for (const t of ['day', 'golden', 'blue', 'night', 'late']) {
        p.setClimate({ season: 'summer', time: t, condition: 'clear' }, true);
        p.renderNow();
        const c = p.getClimate();
        out[t] = { sun: c.current.sun, exposure: c.current.exposure, env: c.current.env, timeKey: c.current.timeKey, clock: p.getHud().clock, hud: p.getHud().weather };
      }
      return out;
    });
    rec.metrics.climateTimes = timeRes;
    check('climate: 五时段（白天/黄昏/蓝调/入夜/深夜）→ 太阳光强单调递减，时钟 15:30→17:20→18:05→19:30→22:30',
      timeRes.day.clock === '15:30' && timeRes.golden.clock === '17:20' && timeRes.blue.clock === '18:05' && timeRes.night.clock === '19:30' && timeRes.late.clock === '22:30' &&
      timeRes.day.hud === '夏 · 白天 · 晴' && timeRes.golden.hud === '夏 · 黄昏 · 晴' && timeRes.blue.hud === '夏 · 蓝调 · 晴' && timeRes.night.hud === '夏 · 入夜 · 晴' && timeRes.late.hud === '夏 · 深夜 · 晴' &&
      timeRes.day.env === 'day-clear' && timeRes.golden.env === 'dusk-wet' && timeRes.blue.env === 'night-rain' && timeRes.night.env === 'night-rain' && timeRes.late.env === 'night-rain' &&
      timeRes.day.sun > timeRes.golden.sun && timeRes.golden.sun > timeRes.blue.sun && timeRes.blue.sun > timeRes.night.sun && timeRes.night.sun > timeRes.late.sun &&
      timeRes.day.exposure > 1.4 && timeRes.day.exposure > timeRes.golden.exposure && timeRes.golden.exposure > timeRes.blue.exposure,
      timeRes);

    // 6) 七种天气：雨量 / 湿度 / 风 / 反光 / 刹车 / 闪电 / 粒子
    const condRes = await cp.evaluate(() => {
      const p = window.__play; p.setClimate({ season: 'summer', time: 'day', condition: 'clear' }, true);
      const out = {};
      for (const k of ['clear', 'cloudy', 'light-rain', 'storm', 'thunder', 'typhoon', 'humid']) {
        p.setClimate({ condition: k }, true);
        p.renderNow();
        const c = p.getClimate(); const h = p.getHud();
        out[k] = { rain: c.current.rain, wetness: c.current.wetness, wind: c.current.wind, reflect: c.current.reflect, sun: c.current.sun, exposure: c.current.exposure, env: c.current.env, brakeMul: c.brakeMul, lightning: !!(c.meta && c.meta.lightning), debris: c.fx.debris, hud: h.weather, label: c.meta && c.meta.label };
      }
      return out;
    });
    rec.metrics.climateConditions = condRes;
    check('climate: 七种天气（晴/阴/小雨/暴雨/雷暴/台风前/回南天）→ 雨量/湿度/风/反光/刹车/闪电/粒子各异',
      condRes.clear.rain === 0 && condRes.clear.env === 'day-clear' && condRes.clear.brakeMul === 1 && condRes.clear.lightning === false && condRes.clear.label === '夏 · 白天 · 晴' &&
      condRes.cloudy.rain === 0 && condRes.cloudy.wetness >= 0.2 && condRes.cloudy.brakeMul === 1.05 && condRes.cloudy.sun < 3 && condRes.cloudy.env === 'dusk-wet' &&
      condRes['light-rain'].rain >= 0.28 && condRes['light-rain'].wetness >= 0.74 && condRes['light-rain'].reflect >= 0.78 && condRes['light-rain'].brakeMul === 1.2 && condRes['light-rain'].lightning === false &&
      condRes.storm.rain >= 0.88 && condRes.storm.wetness === 1 && condRes.storm.brakeMul === 1.4 && condRes.storm.lightning === true && condRes.storm.debris === 18 && condRes.storm.env === 'night-rain' &&
      condRes.thunder.rain >= 0.82 && condRes.thunder.brakeMul === 1.4 && condRes.thunder.lightning === true && condRes.thunder.exposure > 1.2 && condRes.thunder.exposure < 1.4 && condRes.thunder.sun >= 3 &&
      condRes.typhoon.rain >= 0.38 && condRes.typhoon.wind >= 0.6 && condRes.typhoon.brakeMul === 1.25 && condRes.typhoon.debris === 46 && condRes.typhoon.lightning === false &&
      condRes.humid.rain <= 0.05 && condRes.humid.wetness >= 0.9 && condRes.humid.reflect >= 0.85 && condRes.humid.brakeMul === 1.15 && condRes.humid.lightning === false && condRes.humid.label === '夏 · 白天 · 回南天',
      condRes);

    // 7) 事件库 × 气候上下文过滤
    const elig = await cp.evaluate(() => {
      const p = window.__play;
      const snap = (sel) => {
        p.setClimate(sel, true);
        const out = {};
        for (const id of ['W01', 'W04', 'W07', 'W08', 'W09', 'F02', 'F06', 'F07', 'F08', 'F09', 'F10', 'F11', 'A07', 'A08', 'P11', 'P12']) out[id] = p.climateEventEligible(id);
        return out;
      };
      return {
        summerDayClear: snap({ season: 'summer', time: 'day', condition: 'clear' }),
        springDayClear: snap({ season: 'spring', time: 'day', condition: 'clear' }),
        springDayHumid: snap({ season: 'spring', time: 'day', condition: 'humid' }),
        autumnDayClear: snap({ season: 'autumn', time: 'day', condition: 'clear' }),
        winterNightClear: snap({ season: 'winter', time: 'night', condition: 'clear' })
      };
    });
    rec.metrics.climateEligibility = elig;
    check('climate: 事件库按季节/时段/天气过滤（夏白天=雷阵雨/凤凰花；春=木棉/回南天；秋=晴空；冬夜=打边炉）',
      elig.summerDayClear.W07 === true && elig.summerDayClear.F08 === true && elig.summerDayClear.F07 === false && elig.summerDayClear.F09 === false && elig.summerDayClear.W01 === false && elig.summerDayClear.F06 === false && elig.summerDayClear.F02 === false &&
      elig.springDayClear.F07 === true && elig.springDayClear.W04 === true && elig.springDayClear.A08 === false && elig.springDayClear.F08 === false &&
      elig.springDayHumid.A08 === true && elig.springDayHumid.F06 === true && elig.springDayHumid.A07 === true && elig.springDayHumid.P11 === false && elig.springDayHumid.F07 === false &&
      elig.autumnDayClear.F09 === true && elig.autumnDayClear.F10 === true && elig.autumnDayClear.W08 === true && elig.autumnDayClear.F11 === false && elig.autumnDayClear.P12 === false &&
      elig.winterNightClear.W09 === true && elig.winterNightClear.F11 === true && elig.winterNightClear.P12 === true && elig.winterNightClear.F10 === false && elig.winterNightClear.W08 === false && elig.winterNightClear.F08 === false,
      elig);

    // 8) 画面截图：夏白天雷暴（闪电定格）、春白天回南天、秋入夜台风前
    await cp.evaluate(() => { const p = window.__play; p.setClimate({ season: 'summer', time: 'day', condition: 'thunder' }, true); p.teleport(-300, -7.0); p.setHeading(0); p.setSpeed(0); });
    await cp.keyboard.down('w');
    await sleep(1500);
    await cp.evaluate(() => window.__play.lightning(0.45));
    await sleep(950);
    await shot(cp, '26-夏-白天-雷暴-闪电.png', '夏 · 白天 · 雷暴：白昼灰蓝云层与湿亮路面不压成深夜 + 闪电瞬时补光（0.45 强度定格取证）');
    await cp.evaluate(() => window.__play.clearLightning());
    await cp.keyboard.up('w');
    await cp.evaluate(() => { const p = window.__play; p.setClimate({ season: 'spring', time: 'day', condition: 'humid' }, true); p.teleport(-480, -7.0); p.setHeading(0); p.setSpeed(0); });
    await cp.keyboard.down('w');
    await sleep(1500);
    await shot(cp, '27-春-白天-回南天.png', '春 · 白天 · 回南天：白雾潮气、玻璃般湿反光与低饱和天色');
    await cp.keyboard.up('w');
    await cp.evaluate(() => { const p = window.__play; p.setClimate({ season: 'autumn', time: 'night', condition: 'typhoon' }, true); p.teleport(-430, -7.0); p.setHeading(0); p.setSpeed(0); });
    await cp.keyboard.down('w');
    await sleep(1500);
    await shot(cp, '28-秋-入夜-台风前.png', '秋 · 入夜 · 台风前：风压阴云、纸屑碎物横飞、霓虹与湿路反光');
    await cp.keyboard.up('w');

    // 9) 事件联动：W07 午后雷阵雨 → 2.2s 过渡到雷暴
    await cp.evaluate(() => { const p = window.__play; p.setClimate({ season: 'summer', time: 'day', condition: 'clear' }, true); p.teleport(-300, -7.0); p.setHeading(0); p.setSpeed(0); });
    await sleep(400);
    await cp.evaluate(() => window.__play.triggerEvent('W07'));
    await sleep(800);
    const w07mid = await cp.evaluate(() => { const c = window.__play.getClimate(); const t = document.getElementById('toast'); return { trans: c.transition, selection: c.selection, label: c.meta && c.meta.label, stWeather: window.__play.getState().weather, toast: t ? t.textContent : '' }; });
    await cp.waitForFunction(() => { const c = window.__play.getClimate(); return c.transition === false && c.current && c.current.condition === 'thunder'; }, null, { timeout: WAIT_TIMEOUT });
    await sleep(350);
    const w07done = await cp.evaluate(() => { const c = window.__play.getClimate(); const s = window.__play.getState(); return { trans: c.transition, meta: c.meta && c.meta.label, current: c.current, brakeMul: c.brakeMul, hud: window.__play.getHud().weather, status: s.status, weather: s.weather, fx: c.fx }; });
    check('climate: 事件 W07 午后雷阵雨 → 2.2s 平滑过渡到 夏·白天·雷暴（曝光 1.25 可读、刹车 ×1.4、提示条）',
      w07mid.trans === true && w07mid.selection && w07mid.selection.weather === 'thunder' && w07mid.label === '夏 · 白天 · 雷暴' && w07mid.stWeather === 'climate' &&
      w07mid.toast.length > 0 && (w07mid.toast.includes('雷暴') || w07mid.toast.includes('雷阵雨') || w07mid.toast.includes('天气突变')) &&
      w07done.trans === false && w07done.meta === '夏 · 白天 · 雷暴' && w07done.current.condition === 'thunder' && w07done.current.timeKey === 'day' && w07done.current.exposure > 1.2 && w07done.current.exposure < 1.4 &&
      w07done.current.sun >= 3 && w07done.brakeMul === 1.4 && w07done.weather === 'climate' && w07done.hud === '夏 · 白天 · 雷暴' && w07done.status < 70,
      { mid: w07mid, done: w07done });

    // 10) 事件联动：F06 雨后彩虹 → 雨停转晴 + 彩虹弧 20s
    await cp.evaluate(() => { const p = window.__play; p.setClimate({ season: 'summer', time: 'day', condition: 'light-rain' }, true); p.teleport(-300, -7.0); p.setHeading(0); p.setSpeed(0); });
    await sleep(400);
    await cp.evaluate(() => window.__play.triggerEvent('F06'));
    await sleep(800);
    const f06mid = await cp.evaluate(() => { const c = window.__play.getClimate(); return { label: c.meta && c.meta.label, condition: c.meta && c.meta.weather, trans: c.transition, rainbowVisible: c.fx.rainbowVisible, rainbowSec: c.fx.rainbowSec }; });
    await cp.waitForFunction(() => { const c = window.__play.getClimate(); return c.transition === false && c.current && c.current.condition === 'clear'; }, null, { timeout: WAIT_TIMEOUT });
    await sleep(500);
    const f06done = await cp.evaluate(() => { const c = window.__play.getClimate(); const s = window.__play.getState(); return { trans: c.transition, meta: c.meta && c.meta.label, current: c.current, rainbowVisible: c.fx.rainbowVisible, rainbowSec: c.fx.rainbowSec, env: c.current.env, rain: c.current.rain, hud: window.__play.getHud().weather, chronicle: s.chronicle }; });
    await shot(cp, '29-事件-雨后彩虹.png', '事件 F06 雨后彩虹：雨停转晴，彩虹弧横跨楼缝天空（20s 渐隐）');
    check('climate: 事件 F06 雨后彩虹 → 雨停转晴（夏·白天·晴）+ 彩虹弧可见 + 见闻录',
      f06mid.condition === 'clear' && f06mid.label === '夏 · 白天 · 晴' && f06mid.rainbowVisible === true && f06mid.rainbowSec > 0 &&
      f06done.trans === false && f06done.meta === '夏 · 白天 · 晴' && f06done.current.condition === 'clear' && f06done.env === 'day-clear' && f06done.rain === 0 &&
      f06done.rainbowVisible === true && f06done.rainbowSec > 0 && f06done.hud === '夏 · 白天 · 晴' && f06done.chronicle.includes('雨后彩虹'),
      { mid: f06mid, done: { ...f06done, chronicle: f06done.chronicle.slice(-4) } });

    // 11) 事件联动：F07 木棉花开 → 春季花瓣爆发 + 见闻录
    await cp.evaluate(() => { const p = window.__play; p.setClimate({ season: 'spring', time: 'day', condition: 'clear' }, true); p.teleport(-430, -7.0); p.setHeading(0); p.setSpeed(0); });
    await sleep(500);
    const f07before = await cp.evaluate(() => { const c = window.__play.getClimate(); return { petals: c.fx.petals, chron: window.__play.getState().chronicle }; });
    await cp.evaluate(() => window.__play.triggerEvent('F07'));
    await sleep(700);
    const f07after = await cp.evaluate(() => { const c = window.__play.getClimate(); const s = window.__play.getState(); return { petals: c.fx.petals, label: c.meta && c.meta.label, chron: s.chronicle, status: s.status }; });
    check('climate: 事件 F07 木棉花开 → 春·白天·晴花瓣爆发（56 片）+ 见闻录',
      f07before.petals === 72 && !f07before.chron.includes('木棉花开') && f07after.petals === 56 && f07after.label === '春 · 白天 · 晴' && f07after.chron.includes('木棉花开'),
      { before: { petals: f07before.petals }, after: { petals: f07after.petals, label: f07after.label, chron: f07after.chron.slice(-4) } });
    await cctx.close();
  } catch (e) {
    check('climate: 四季 × 五时段 × 七种天气系统', false, String(e && e.message ? e.message : e));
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