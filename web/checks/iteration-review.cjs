// 自我迭代闭环 · 可重复自检 / 复玩入口（2026-12-18 建立）
//
//   cd web/checks && node iteration-review.cjs
//
// 作用：不依赖 GPU 帧率门限，按「专家团试玩问题清单」逐条做可回归的 DOM / 交互度量：
//   · 经典 1440×810：开始界面 HUD 不透出、Tab 可达性、Tab 拍照仍可用、844×390 结算一屏内
//   · 经典触屏 844×390：开始界面四行气候 + 主按钮同屏、触控热区（≥44 / 主控 ≥56）、事件卡不与触控层重叠、结算可达
//   · 城市 1440×810：开始 HUD 隐藏、自由兜风 / 路线挑战两档、暂停面板、结算均速口径
//   · 城市触屏 844×390：热区、速度簇与方向键不重叠、暂停入口、隐藏后浮钮恢复、结算不溢出
//   · 对比度：--faint / --dim 相对暖黑底 ≥ 4.5:1
// 产物：验收/M0/迭代闭环/review-latest.json（+ 带时间戳快照）、iterations.jsonl（追加一行摘要）、shots/*.png
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('迭代闭环');
const SHOTS = path.join(OUT, 'shots');
fs.mkdirSync(SHOTS, { recursive: true });

const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';
const LITE = process.env.SZDQ_SMOKE_LITE === '1';
const checks = [];
const metrics = {};
const errors = [];
const shots = [];
const check = (name, ok, detail) => { checks.push({ name, ok: !!ok, detail }); console.log(`${ok ? '[PASS]' : '[FAIL]'} ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
async function shot(page, name) { const f = path.join(SHOTS, name); await page.screenshot({ path: f }); shots.push(name); }

// 相对亮度 / 对比度（WCAG 2.x）
function parseRGB(s) { const m = String(s).match(/rgba?\(([^)]+)\)/); if (!m) return [0, 0, 0, 1]; const p = m[1].split(',').map(Number); return [p[0], p[1], p[2], p.length > 3 ? p[3] : 1]; }
function lum([r, g, b]) { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); }
function contrast(fg, bg) { const a = fg[3] == null ? 1 : fg[3]; const comp = [fg[0] * a + bg[0] * (1 - a), fg[1] * a + bg[1] * (1 - a), fg[2] * a + bg[2] * (1 - a)]; const l1 = lum(comp), l2 = lum(bg); const hi = Math.max(l1, l2), lo = Math.min(l1, l2); return (hi + 0.05) / (lo + 0.05); }

const RECT_JS = `(sel) => { const el = document.querySelector(sel); if (!el) return null; const r = el.getBoundingClientRect(); const cs = getComputedStyle(el); const vis = cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0.05 && r.width > 0 && r.height > 0; return { x: r.x, y: r.y, w: r.width, h: r.height, right: r.right, bottom: r.bottom, vis }; }`;
const overlap = (a, b) => { if (!a || !b || !a.vis || !b.vis) return 0; const w = Math.min(a.right, b.right) - Math.max(a.x, b.x); const h = Math.min(a.bottom, b.bottom) - Math.max(a.y, b.y); return w > 0 && h > 0 ? +(w * h).toFixed(1) : 0; };
const targetSizes = (page, selectors) => page.evaluate((sels) => {
  const out = {};
  for (const sel of sels) {
    const els = [...document.querySelectorAll(sel)].filter(el => { const r = el.getBoundingClientRect(); const cs = getComputedStyle(el); return el.getClientRects().length > 0 && cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0.05 && r.width > 0 && r.height > 0; });
    out[sel] = els.map(el => { const r = el.getBoundingClientRect(); return { w: Math.round(r.width), h: Math.round(r.height), t: (el.textContent || '').trim().slice(0, 10) }; });
  }
  return out;
}, selectors);
function newPage(browser, url, viewport, mobile) {
  return browser.newPage(Object.assign({ viewport }, mobile ? { isMobile: true, hasTouch: true, deviceScaleFactor: 2 } : {}));
}
function hook(page, tag) {
  page.on('console', m => { if (m.type() === 'error') errors.push(`[${tag}] console: ${m.text()}`); });
  page.on('pageerror', e => errors.push(`[${tag}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 400) errors.push(`[${tag}] ${r.status()} ${r.url()}`); });
}

async function classicDesktop(browser, base) {
  const page = await newPage(browser, null, { width: 1440, height: 810 }, false); hook(page, 'classic-desktop');
  await page.goto(`${base}/web/play/index.html?nosw=1`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__play && window.__play.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 90000 });
  await sleep(500);
  // 1) 开始界面 HUD 不透出 + 焦点
  const startEnv = await page.evaluate(() => {
    const hud = document.getElementById('hud'); const cs = getComputedStyle(hud); const tip = document.querySelector('.rules-tip'); const city = document.getElementById('btn-city');
    return { startVis: cs.visibility, startOp: cs.opacity, active: document.activeElement && (document.activeElement.id || document.activeElement.tagName), rules: tip ? tip.textContent : '', rulesVisible: tip ? getComputedStyle(tip).display !== 'none' : false, city: city ? city.textContent : '', meta: document.querySelector('.start-meta').textContent };
  });
  metrics.classicStart = startEnv;
  check('C-01 开始界面不透出 HUD（visibility hidden / opacity 0）', startEnv.startVis === 'hidden' || +startEnv.startOp < 0.05, { vis: startEnv.startVis, op: startEnv.startOp });
  check('C-02 开始界面展示规则提示与「自由兜风 / 路线挑战」入口', startEnv.rulesVisible && startEnv.rules.includes('靠右走非机动车道') && startEnv.city.includes('自由兜风') && startEnv.city.includes('路线挑战'), { rules: startEnv.rules.slice(0, 24), city: startEnv.city });
  check('C-03 进入页面后焦点在开始按钮（键盘可直接 Enter 出发）', startEnv.active === 'btn-start', { active: startEnv.active });
  // 2) Tab 可达性：连续 Tab 应落到多个可聚焦按钮上
  const visited = [];
  for (let i = 0; i < 10; i++) {
    await page.keyboard.press('Tab'); await sleep(60);
    visited.push(await page.evaluate(() => { const a = document.activeElement; return { tag: a ? a.tagName : '', id: a && a.id || '', t: (a && a.textContent || '').trim().slice(0, 12) }; }));
  }
  const nonBody = visited.filter(v => v.tag === 'BUTTON' || v.tag === 'A' || v.tag === 'INPUT');
  const uniq = [...new Set(visited.map(v => v.id || v.t))];
  metrics.classicTab = visited;
  check('C-04 开始界面 Tab 键在按钮间正常走焦点（≥ 5 个不同控件，非全部落 body）', nonBody.length >= 8 && uniq.length >= 5 && !visited.every(v => v.tag === 'BODY'), { uniq: uniq.length, sample: visited.slice(0, 6) });
  // 3) 进入骑行：Tab 拍照仍可用（焦点不在控件上时）
  await page.click('#btn-start'); await sleep(900);
  const ride = await page.evaluate(() => ({ st: window.__play.getState(), active: document.activeElement && document.activeElement.tagName, ruleWarnEl: !!document.getElementById('rule-warn'), hud: window.__play.getHud() }));
  await page.keyboard.press('Tab'); await sleep(300);
  const ph1 = await page.evaluate(() => window.__play.photoState().on);
  await page.keyboard.press('Tab'); await sleep(300);
  const ph2 = await page.evaluate(() => window.__play.photoState().on);
  metrics.classicPhoto = { ph1, ph2 };
  check('C-05 骑行中 Tab 仍可进入 / 退出拍照模式（焦点不抢按钮）', ph1 === true && ph2 === false, { ph1, ph2 });
  check('C-06 规则预警条已就位（#rule-warn），HUD 可见', ride.ruleWarnEl === true && ride.st.section, { section: ride.st.section });
  // 迭代 2：店铺选择层（E 打开 → 只看不买 / 来一份）
  await page.evaluate(() => { window.__play.teleport(-22, -7.0); window.__play.setSpeed(0); window.__play.setHeading(0); window.__play.setInvuln(8); }); await sleep(450);
  const w0 = await page.evaluate(() => window.__play.getState().wallet);
  const shopAnchor = await page.evaluate(() => ({ info: window.__play.shopAnchorInfo(), hl: window.__play.shopHighlightInfo(), promptVis: !document.getElementById('shop-prompt').classList.contains('hidden'), promptText: document.getElementById('shop-prompt').textContent }));
  metrics.classicShopAnchor = shopAnchor;
  check('C-13 经典店铺气泡锚定门头：投影点取门头上沿（非路中央/车尾），气泡位于锚点上方 12px 且箭指锚点；当前目标店铺门头出现高亮（7 家经典 + 7 家长局共 13 家描边就位，糖水同位）',
    shopAnchor.promptVis && shopAnchor.info.anchor && shopAnchor.info.anchor.spot === 'sugar' && shopAnchor.info.dataset && shopAnchor.info.dataset.clamped === 'false' && Math.abs(shopAnchor.info.anchor.rawY - shopAnchor.info.anchor.y) <= 1 && Math.abs(shopAnchor.info.rect.cx - shopAnchor.info.anchor.x) <= 2 && Math.abs((shopAnchor.info.anchor.y - 12) - shopAnchor.info.rect.bottom) <= 2 && shopAnchor.info.anchor.y < 480 && shopAnchor.hl.count === 13 && shopAnchor.hl.target === 'sugar' && shopAnchor.hl.visible.some(k => k === 'sugar' || k.startsWith('sugar@')) && shopAnchor.hl.visibleMat === true, { anchor: shopAnchor.info.anchor, rect: shopAnchor.info.rect, dataset: shopAnchor.info.dataset, hl: shopAnchor.hl });
  await page.keyboard.press('e'); await sleep(350);
  const shop1 = await page.evaluate(() => ({ vis: !document.getElementById('shop-screen').classList.contains('hidden'), name: document.getElementById('shop-name').textContent, btns: [...document.querySelectorAll('#shop-choices .shop-choice')].map(b => b.textContent.trim()), desc: (document.getElementById('shop-desc') || {}).textContent || '', wallet: window.__play.getState().wallet, cancel: !!document.getElementById('btn-shop-cancel') }));
  check('C-08 店铺选择层：按 E 弹出面板（店名 + 分层商品 2 项：小吃·芝麻糊 / 饮料·杨枝甘露 + 不买出口，无冗余取消钮），确认前钱包不变', shop1.vis && shop1.name.includes('糖水') && shop1.btns.length === 3 && shop1.btns[0].includes('小吃') && shop1.btns[0].includes('芝麻糊') && shop1.btns[1].includes('饮料') && shop1.btns[1].includes('杨枝甘露') && shop1.btns[2].includes('看看') && shop1.wallet === w0 && shop1.cancel === false && /2 种可选/.test(shop1.desc), shop1);
  await page.click('#shop-choices .shop-choice[data-shop-choice="2"]'); await sleep(300);
  const shopLeave = await page.evaluate(() => ({ vis: !document.getElementById('shop-screen').classList.contains('hidden'), st: window.__play.getState() }));
  check('C-09 选「只是看看」：关闭面板、不扣钱、不计已访、不耗时', shopLeave.vis === false && shopLeave.st.wallet === w0 && shopLeave.st.purchased === 0 && !shopLeave.st.shopsVisited.includes('sugar'), { vis: shopLeave.vis, wallet: shopLeave.st.wallet, purchased: shopLeave.st.purchased });
  await page.keyboard.press('e'); await sleep(300);
  await page.click('#shop-choices .shop-choice[data-shop-choice="0"]'); await sleep(300);
  const shopBuy = await page.evaluate(() => ({ st: window.__play.getState(), vis: !document.getElementById('shop-screen').classList.contains('hidden') }));
  const statusBeforeBuy = shopLeave.st.status;
  check('C-10 选「小吃·芝麻糊」：扣 ¥5、心态 +6、记为已访并关闭面板', shopBuy.vis === false && shopBuy.st.wallet === w0 - 5 && shopBuy.st.shopsVisited.includes('sugar') && shopBuy.st.purchased === 1 && shopBuy.st.status === Math.min(100, statusBeforeBuy + 6), { wallet: [w0, shopBuy.st.wallet], status: [statusBeforeBuy, shopBuy.st.status], purchased: shopBuy.st.purchased });
  const mark = await page.evaluate(() => ({ n: document.querySelectorAll('#shop-marks .shop-mark').length, txt: [...document.querySelectorAll('#shop-marks .shop-mark')].map(e => e.textContent.trim()) }));
  check('C-10b 已购店铺在门头位置显示「已购」标记（#shop-marks 层）', mark.n >= 1 && mark.txt.some(s => s.includes('已购')), mark);
  const hlBuy = await page.evaluate(() => window.__play.shopHighlightInfo());
  check('C-13b 已购店铺门头高亮保持常亮（visited 含 sugar 且高亮可见），不随进店气泡关闭而消失', hlBuy.visited.includes('sugar') && hlBuy.visible.some(k => k === 'sugar' || k.startsWith('sugar@')) && hlBuy.visibleMat === true, hlBuy);
  // 暂停面板行程数据
  await page.keyboard.press('Escape'); await sleep(350);
  const pauseStats = await page.evaluate(() => ({ paused: window.__play.getHud().pauseVisible, text: (document.getElementById('pause-stats') || {}).textContent || '', shopHidden: document.getElementById('shop-screen').classList.contains('hidden') }));
  check('C-11 暂停面板展示本局行程数据（进度 / 电量 / 心态 / 用时 / 化解事件）', pauseStats.paused === true && /进度 \d+ \/ 800 m/.test(pauseStats.text) && pauseStats.text.includes('电量') && pauseStats.text.includes('心态') && pauseStats.text.includes('用时') && pauseStats.text.includes('已化解'), pauseStats);
  await page.click('#btn-resume'); await sleep(300);
  // 第一人称：隐藏后视镜黑盘与重复仪表
  await page.evaluate(() => { window.__play.setCamera('first'); window.__play.renderNow(); }); await sleep(200);
  const fp1 = await page.evaluate(() => window.__play.getFirstPerson());
  await page.evaluate(() => { window.__play.setCamera('chase'); window.__play.renderNow(); }); await sleep(200);
  const fp0 = await page.evaluate(() => window.__play.getFirstPerson());
  check('C-12 第一人称隐藏后视镜 / 风挡 / 车把仪表（不再大黑盘与仪表重复），追尾视角恢复', fp1.cameraMode === 'first' && fp1.mirrorsVisible === false && fp1.dashVisible === false && fp1.screenVisible === false && fp1.shieldVisible === false && fp0.cameraMode === 'chase' && fp0.mirrorsVisible === true && fp0.dashVisible === true, { first: fp1, chase: fp0 });
  // 事件编号不外露 + 天气标签去重
  await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.triggerEvent('P01'); }); await sleep(450);
  const evHead = await page.evaluate(() => { const en = document.getElementById('event-name'); const wc = document.getElementById('weather-chip'); return { evName: en ? en.textContent : 'none', evDisp: en ? getComputedStyle(en).display : '', weatherDisp: wc ? getComputedStyle(wc).display : '', clock: (document.getElementById('clock-day') || {}).textContent || '' }; });
  check('C-13 事件头不再外露编号（T03/P01），顶部天气标签不与时钟卡重复', evHead.evDisp === 'none' && evHead.weatherDisp === 'none' && evHead.clock.trim().length > 0, evHead);
  await page.evaluate(() => window.__play.choose(0)); await sleep(300);
  // 错误态重试按钮
  const retry = await page.evaluate(() => { const l = document.getElementById('loader'); l.style.display = 'flex'; const disp = window.__play.testFail('模拟：WebGL 初始化失败'); const b = document.getElementById('loader-retry'); const r = b.getBoundingClientRect(); const out = { disp, err: l.classList.contains('error'), h: Math.round(r.height), w: Math.round(r.width), text: b.textContent.trim() }; l.style.display = 'none'; l.classList.remove('error'); return out; });
  check('C-14 加载/WebGL 失败态出现可点的「重新加载」重试按钮（≥44 高）', retry.err === true && retry.disp !== 'none' && retry.h >= 44 && retry.text.includes('重新加载'), retry);
  check('C-15 无障碍语义：chips 带 aria-pressed，画布可聚焦且有标签', await page.evaluate(() => { const chips = [...document.querySelectorAll('#start-screen .chip, #pause-screen .chip')]; const cv = document.getElementById('scene'); return chips.length >= 15 && chips.every(c => c.hasAttribute('aria-pressed')) && chips.some(c => c.getAttribute('aria-pressed') === 'true') && cv.getAttribute('tabindex') === '0' && (cv.getAttribute('aria-label') || '').includes('骑行场景'); }), {});
  const inertState = await page.evaluate(() => { const ids = ['start-screen', 'pause-screen', 'result-screen', 'shop-screen']; return Object.fromEntries(ids.map(id => { const el = document.getElementById(id); const hidden = el.classList.contains('hidden'); return [id, { hidden, inert: el.inert === true, aria: el.getAttribute('aria-hidden') === 'true' }]; })); });
  check('C-15b 经典隐藏遮罩与 inert/aria-hidden 对称（开始/暂停/结算/店铺四层一致）', Object.values(inertState).every(v => v.hidden ? (v.inert && v.aria) : (!v.inert && !v.aria)), inertState);
  // 4) 844×390 结算界面不溢出
  await page.setViewportSize({ width: 844, height: 390 });
  await page.evaluate(() => { window.__play.setPhoto(false); });
  await page.evaluate(() => window.__play.finish());
  await sleep(900);
  for (let i = 0; i < 60; i++) { if (await page.evaluate(() => !document.getElementById('result-screen').classList.contains('hidden'))) break; await sleep(100); }
  const res = await page.evaluate((rectSrc) => {
    const R = eval(rectSrc);
    const panel = document.querySelector('#result-screen .panel');
    const ids = ['result-ending', 'result-sub', 'result-stats', 'result-chronicle', 'save-code', 'btn-again', 'btn-result-menu'];
    const rects = Object.fromEntries(ids.map(id => [id, R('#' + id)]));
    const fit = ids.every(id => { const r = rects[id]; return r && r.vis && r.bottom <= innerHeight + 0.5 && r.y >= -0.5; });
    return { vh: innerHeight, panelScroll: panel.scrollHeight, panelClient: panel.clientHeight, fit, rects, ch: document.getElementById('save-code').textContent.length };
  }, RECT_JS);  metrics.classicResult844 = { vh: res.vh, panelScroll: res.panelScroll, panelClient: res.panelClient, fit: res.fit, btnAgainBottom: res.rects['btn-again'] && res.rects['btn-again'].bottom, endingBottom: res.rects['result-ending'] && res.rects['result-ending'].bottom };
  check('C-07 经典 844×390 结算：标题/数据/存档码/两按钮全部在一屏内，无需内部滚动（修复前按钮被挤出）', res.fit === true && res.panelScroll <= res.panelClient + 2, metrics.classicResult844);
  const resProg = await page.evaluate(() => document.getElementById('result-chronicle').textContent);
  check('C-16 经典结算展示事件进度 X/100 与结局解锁 X/7', /事件进度 \d+ \/ 100/.test(resProg) && /结局解锁 \d+ \/ 7/.test(resProg), { text: resProg.slice(0, 120) });
  await shot(page, 'classic-result-844x390.png');
  const contrastInfo = await page.evaluate(() => ({ bg: getComputedStyle(document.body).backgroundColor, faint: (() => { const el = document.querySelector('.result-stat .k'); return el ? getComputedStyle(el).color : ''; })(), sub: (() => { const el = document.getElementById('result-sub'); return getComputedStyle(el).color; })() }));
  await page.close();
  return contrastInfo;
}

async function classicTouch(browser, base) {
  const page = await newPage(browser, null, { width: 844, height: 390 }, true); hook(page, 'classic-touch');
  await page.goto(`${base}/web/play/index.html?nosw=1&touch=1`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__play && window.__play.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 90000 });
  await sleep(500);
  const start = await page.evaluate((rectSrc) => {
    const R = eval(rectSrc); const panel = document.querySelector('#start-screen .panel');
    const rows = [...document.querySelectorAll('#start-screen .climate-row')].filter(r => getComputedStyle(r).display !== 'none').length;
    const btn = R('#btn-start'); const city = R('#btn-city'); const vh = innerHeight;
    return { vh, rows, btnBottom: btn && btn.bottom, cityBottom: city && city.bottom, panelScroll: panel.scrollHeight, panelClient: panel.clientHeight, docScroll: document.documentElement.scrollHeight, docClient: document.documentElement.clientHeight };
  }, RECT_JS);
  metrics.classicTouchStart = start;
  check('T-01 经典触屏 844×390 开始：四行气候 + 开始 + 城市入口同屏，无内部滚动', start.rows === 4 && start.btnBottom <= start.vh - 2 && start.cityBottom <= start.vh + 1 && start.panelScroll <= start.panelClient + 2 && start.docScroll <= start.docClient + 2, start);
  const startTargets = await targetSizes(page, ['#start-screen .chip', '#btn-start', '#btn-city', '#start-screen .import-row .chip']);
  metrics.classicTouchStartTargets = startTargets;
  const smallStart = [...startTargets['#start-screen .chip'], ...startTargets['#btn-start'], ...startTargets['#btn-city']].filter(t => t.h < 44 || t.w < 44);
  check('T-02 经典触屏开始界面热区 ≥ 44×44（气候 chips / 开始 / 城市入口）', smallStart.length === 0 && startTargets['#start-screen .chip'].length >= 15, { count: startTargets['#start-screen .chip'].length, small: smallStart.slice(0, 8) });
  const metaRule = await page.evaluate(() => document.querySelector('.start-meta').textContent);
  check('T-02b 触屏开始页规则摘要虽隐藏，但入口元信息一行保留「靠右行 · 不逆行 · 步行街推车」', metaRule.includes('靠右行') && metaRule.includes('不逆行') && metaRule.includes('步行街推车'), { meta: metaRule });
  await shot(page, 'classic-touch-start-844x390.png');
  await page.tap('#btn-start'); await sleep(1000);
  const ride = await page.evaluate((rectSrc) => { const R = eval(rectSrc); return { st: window.__play.getState(), throttle: R('#btn-throttle'), brake: R('#btn-brake'), horn: R('#btn-horn'), hud: window.__play.getHud() }; }, RECT_JS);
  const pedals = [ride.throttle, ride.brake, ride.horn].filter(Boolean);
  metrics.classicTouchRide = { throttle: ride.throttle, brake: ride.brake, horn: ride.horn, hudHidden: ride.hud && ride.hud.hudHidden };
  check('T-03 经典触屏主控热区 ≥ 56×56（油门 / 刹车 / 鸣笛 = 需求 56dp）', pedals.length === 3 && pedals.every(p => p.w >= 56 && p.h >= 56), pedals.map(p => `${Math.round(p.w)}×${Math.round(p.h)}`));
  check('T-04 经典触屏骑行中开始界面已隐藏、HUD 可见', ride.hud && ride.hud.startVisible === false && ride.st.section, { start: ride.hud && ride.hud.startVisible });
  const joyState0 = await page.evaluate(() => { const j = document.getElementById('joy-zone'); return { role: j.getAttribute('role'), tab: j.getAttribute('tabindex'), label: j.getAttribute('aria-label'), now: j.getAttribute('aria-valuenow'), min: j.getAttribute('aria-valuemin'), max: j.getAttribute('aria-valuemax'), text: j.getAttribute('aria-valuetext') }; });
  await page.focus('#joy-zone'); await page.keyboard.down('ArrowLeft'); await sleep(220);
  const joyState1 = await page.evaluate(() => { const j = document.getElementById('joy-zone'); return { now: j.getAttribute('aria-valuenow'), text: j.getAttribute('aria-valuetext') }; });
  await page.keyboard.up('ArrowLeft'); await sleep(160);
  const joyState2 = await page.evaluate(() => document.getElementById('joy-zone').getAttribute('aria-valuenow'));
  metrics.classicJoystick = { joyState0, joyState1, joyState2 };
  check('T-04b 转向摇杆具备 slider 语义（role/tabindex/aria-label/valuemin/max/now/valuetext），键盘 ← 可驱动并复位', joyState0.role === 'slider' && joyState0.tab === '0' && joyState0.label && joyState0.min === '-1' && joyState0.max === '1' && joyState0.now === '0' && joyState0.text && +joyState1.now > 0 && joyState1.text.includes('左') && joyState2 === '0', { joyState0, joyState1, joyState2 });
  // 事件卡与触控层是否重叠
  await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.triggerEvent('P01'); }); await sleep(600);
  const ev = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const e = window.__play.getEvent(); return { e, banner: R('#event-banner'), throttle: R('#btn-throttle'), brake: R('#btn-brake'), horn: R('#btn-horn'), joy: R('#joy-zone') }; }, RECT_JS);
  const evOverlaps = [['throttle', ev.throttle], ['brake', ev.brake], ['horn', ev.horn], ['joy', ev.joy]].map(([k, r]) => ({ k, area: overlap(ev.banner, r) })).filter(o => o.area > 0);
  metrics.classicTouchEvent = { event: ev.e && ev.e.id, banner: ev.banner, overlaps: evOverlaps };
  check('T-05 经典触屏事件卡不与油门/刹车/鸣笛/摇杆重叠（含油门右上角：事件卡右缘不越过油门左缘）', ev.e && ev.e.kind === 'choice' && evOverlaps.length === 0 && ev.banner && ev.throttle && ev.banner.right <= ev.throttle.x + 0.5, { event: ev.e && ev.e.id, overlaps: evOverlaps, bannerRight: ev.banner && Math.round(ev.banner.right), throttleLeft: ev.throttle && Math.round(ev.throttle.x) });
  await shot(page, 'classic-touch-event-844x390.png');
  await page.evaluate(() => window.__play.choose(0)); await sleep(400);
  await page.evaluate(() => window.__play.finish());
  await sleep(900);
  for (let i = 0; i < 60; i++) { if (await page.evaluate(() => !document.getElementById('result-screen').classList.contains('hidden'))) break; await sleep(100); }
  const tRes = await page.evaluate((rectSrc) => {
    const R = eval(rectSrc);
    const panel = document.querySelector('#result-screen .panel');
    const ids = ['result-ending', 'result-sub', 'result-stats', 'result-chronicle', 'save-code', 'btn-again', 'btn-result-menu'];
    const rects = Object.fromEntries(ids.map(id => [id, R('#' + id)]));
    const fit = ids.every(id => { const r = rects[id]; return r && r.vis && r.bottom <= innerHeight + 0.5 && r.y >= -0.5; });
    return { fit, panelScroll: panel.scrollHeight, panelClient: panel.clientHeight, again: rects['btn-again'], menu: rects['btn-result-menu'] };
  }, RECT_JS);  metrics.classicTouchResult = tRes;
  check('T-06 经典触屏 844×390 结算：主/次按钮均在屏内且在折叠线以上，热区 ≥ 44', tRes.fit && tRes.again.h >= 44 && tRes.menu.h >= 44, { fit: tRes.fit, panelScroll: tRes.panelScroll, panelClient: tRes.panelClient, again: tRes.again && { bottom: tRes.again.bottom, h: tRes.again.h }, menu: tRes.menu && { bottom: tRes.menu.bottom, h: tRes.menu.h } });
  await shot(page, 'classic-touch-result-844x390.png');
  // 竖屏：出现横屏提示，结算按钮可及且无横向溢出
  await page.setViewportSize({ width: 390, height: 844 }); await sleep(400);
  const portraitClassic = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const rh = document.getElementById('rotate-hint'); return { hintDisp: rh ? getComputedStyle(rh).display : 'none', hintText: rh ? rh.textContent : '', overflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth, again: R('#btn-again') }; }, RECT_JS);
  check('T-07 经典触屏竖屏：显示横屏提示、无横向溢出、结算重玩按钮可及', portraitClassic.hintDisp !== 'none' && portraitClassic.hintText.includes('横屏') && portraitClassic.overflowX <= 1 && portraitClassic.again && portraitClassic.again.vis && portraitClassic.again.w >= 44, portraitClassic);
  await page.close();
}

async function cityDesktop(browser, base) {
  const page = await newPage(browser, null, { width: 1440, height: 810 }, false); hook(page, 'city-desktop');
  await page.goto(`${base}/web/play/city.html?nosw=1`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 90000 });
  await sleep(500);
  const startEnv = await page.evaluate(() => { const hud = document.getElementById('hud'); const cs = getComputedStyle(hud); return { vis: cs.visibility, op: cs.opacity, modes: [...document.querySelectorAll('#cli-mode .chip')].map(c => c.textContent.trim()), emoji: /[\u{1F000}-\u{1FAFF}\u{2600}-\u{27BF}\u{FE0F}]/u.test(document.body.innerText), kicker: document.querySelector('#start-screen .kicker').textContent }; });
  metrics.cityStart = startEnv;
  check('D-01 城市开始界面不透出 HUD（修复前 HUD 叠在开始卡片上）', startEnv.vis === 'hidden' || +startEnv.op < 0.05, { vis: startEnv.vis, op: startEnv.op });
  check('D-02 开始界面明示「自由兜风 / 路线挑战」，全页无 emoji、无开发期标注', startEnv.modes.length === 2 && startEnv.modes[0].includes('兜风') && startEnv.modes[1].includes('挑战') && startEnv.emoji === false && !/WEB 成品线|OSM 2026/.test(startEnv.kicker), startEnv);
  await page.click('#btn-start'); await sleep(1200);
  await page.keyboard.press('Escape'); await sleep(400);
  const pause = await page.evaluate(() => { const cs = getComputedStyle(document.getElementById('pause-screen')); return { paused: window.__city.getState().paused, vis: cs.visibility, op: cs.opacity, hudVis: getComputedStyle(document.getElementById('hud')).visibility, buttons: ['btn-resume', 'btn-restart-city', 'btn-quit-city'].map(id => !!document.getElementById(id)), pauseVisible: window.__city.getHud().pauseVisible }; });
  metrics.cityPause = pause;
  check('D-03 城市 Esc 弹出暂停面板（继续 / 重新开始 / 结束并退出），HUD 同时隐藏', pause.paused === true && pause.vis !== 'hidden' && +pause.op > 0.9 && pause.buttons.every(Boolean) && pause.hudVis === 'hidden', pause);
  await shot(page, 'city-pause-1440x810.png');
  await page.click('#btn-resume'); await sleep(350);
  // 迭代 2：兜风 HUD 不显示走表 / 无名支路已消除 / 转向提示 / 偏航提示与回路线
  const freeExtra = await page.evaluate(() => { const roads = window.__city.roadNames(); const t = document.getElementById('ride-timer'); const th = document.getElementById('turn-hint'); return { timerDisp: getComputedStyle(t).display, roads, badRoad: roads.filter(r => /无名/.test(r)), turnText: document.getElementById('turn-text').textContent, turnArrow: document.getElementById('turn-arrow').textContent, turnVis: th ? getComputedStyle(th).display !== 'none' : false, toastParent: document.getElementById('toast').parentElement.id || document.getElementById('toast').parentElement.tagName }; });
  check('D-12 城市兜风 HUD 不显示计时（与路线挑战区分），路线提示含转向', freeExtra.timerDisp === 'none' && freeExtra.turnVis === true && /左转|右转|直行/.test(freeExtra.turnText), freeExtra);
  check('D-13 城市路名兜底不再出现「无名支路」（改前后有名路段/辅路支路口）', freeExtra.roads.length > 3 && freeExtra.badRoad.length === 0 && freeExtra.roads.every(r => r && r.length >= 2), { count: freeExtra.roads.length, sample: freeExtra.roads.slice(0, 6), bad: freeExtra.badRoad });
  check('D-14 提示 toast 已移出 #hud 容器（隐藏 HUD 时仍可见）', freeExtra.toastParent !== 'hud', { parent: freeExtra.toastParent });
  const offNav = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const s = window.__city.offRouteForTest(800, 40); const a = { st: s, text: document.getElementById('turn-text').textContent }; window.__city.resetToRoute(); const m = { st: window.__city.getState(), text: document.getElementById('turn-text').textContent }; return { a, m }; }, RECT_JS);
  await sleep(700);
  const offNavMid = await page.evaluate(() => ({ st: window.__city.getState(), text: document.getElementById('turn-text').textContent }));
  await sleep(2300);
  const offNavEnd = await page.evaluate(() => ({ st: window.__city.getState(), text: document.getElementById('turn-text').textContent }));
  metrics.cityRideBack = { a: offNav.a.st, mid: offNavMid.st, end: offNavEnd.st, midText: offNavMid.text, endText: offNavEnd.text };
  check('D-15 偏航提示「回路线骑回」→ 回正不再是瞬移：先进入正在骑回主路状态与引导箭头，途中仍在回骑，约 2.6s 内回到路线', offNav.a && offNav.a.st.offRoute === true && /偏航/.test(offNav.a.text) && offNav.m.st.returning === true && /正在骑回主路/.test(offNav.m.text) && offNavMid.st.returning === true && Math.abs(offNavMid.st.lateral) < Math.abs(offNav.a.st.lateral) && offNavEnd.st.returning === false && offNavEnd.st.offRoute === false && Math.abs(offNavEnd.st.lateral) <= 7.4, { a: offNav.a.st.offRoute, afterTrigger: offNav.m, mid: offNavMid.st, end: offNavEnd.st });
  // 迭代 3 P&S-03 / PS-R2-04：城市轻量内容层（打卡点 + 路边补给站 + 结算统计 + 兜风目标）
  const col1 = await page.evaluate((rectSrc) => { const R = eval(rectSrc); window.__city.teleport(618, 6.9); return { st: window.__city.getState(), toast: (document.getElementById('toast') || {}).textContent || '', goal: (document.getElementById('ride-goal') || {}).textContent || '', promptVis: !document.getElementById('city-prompt').classList.contains('hidden') }; }, RECT_JS);
  await sleep(450);
  const col2 = await page.evaluate(() => ({ col: window.__city.collectibles(), toast: (document.getElementById('toast') || {}).textContent || '', goal: (document.getElementById('ride-goal') || {}).textContent || '', promptVis: !document.getElementById('city-prompt').classList.contains('hidden'), promptText: (document.getElementById('city-prompt') || {}).textContent || '' }));
  check('D-19 城市兜风内容层：经过打卡点自动盖章（1/16），兜风目标显示打卡进度', col2.col.stamps.length === 1 && col2.col.stamps[0] === 'st1' && /打卡 1\/16/.test(col2.goal), { col: col2.col, goal: col2.goal, toast: col2.toast });
  await page.evaluate(() => window.__city.teleport(1450, 6.9)); await sleep(450);
  const stop1 = await page.evaluate(() => ({ col: window.__city.collectibles(), vis: !document.getElementById('city-prompt').classList.contains('hidden'), text: document.getElementById('city-prompt').textContent }));
  await page.keyboard.press('e'); await sleep(300);
  const stopDlg = await page.evaluate(() => ({ vis: !document.getElementById('city-dialogue').classList.contains('hidden'), title: document.getElementById('dlg-name').textContent, line: document.getElementById('dlg-line').textContent, inter: window.__city.getInteractions(), inert: document.getElementById('city-dialogue').inert }));
  await page.keyboard.press('2'); await sleep(220);
  const stopAsk = await page.evaluate(() => ({ reply: document.getElementById('dlg-reply').textContent, replyVis: !document.getElementById('dlg-reply').classList.contains('hidden'), inter: window.__city.getInteractions() }));
  await page.keyboard.press('1'); await sleep(320);
  const stop2 = await page.evaluate(() => ({ col: window.__city.collectibles(), toast: document.getElementById('toast').textContent, promptVis: !document.getElementById('city-prompt').classList.contains('hidden'), dlgVis: !document.getElementById('city-dialogue').classList.contains('hidden'), inter: window.__city.getInteractions() }));
  metrics.cityCollect = { stop1, stopDlg, stopAsk, stop2 };
  check('D-20 城市路边店对话分支：靠近显示「按 E 进店」；按 E 打开对话（店名/台词），2 问路给出店主回复且保持打开，1 补给记录 1/3 并关闭，提示隐藏', stop1.vis && /按 E 进店/.test(stop1.text) && stop1.col.prompt === 'cp1' && stopDlg.vis && stopDlg.title.includes('便利店') && stopDlg.line.length > 6 && stopDlg.inter.dialogue && stopDlg.inter.dialogue.stop === 'cp1' && stopDlg.inert === false && stopAsk.replyVis && /店主：“.+”/.test(stopAsk.reply) && stopAsk.inter.dialogue && stopAsk.inter.dialogue.asked === true && stop2.col.stops.includes('cp1') && stop2.col.stops.length === 1 && /歇了口气/.test(stop2.toast) && stop2.promptVis === false && stop2.dlgVis === false && stop2.col.prompt === null, { stop1, stopDlg, stopAsk, stop2 });
  // 迭代 4：城市基础交互（鸣笛 / 视角 / 拍照 / 路遇）
  const hornA = await page.evaluate(() => window.__city.getInteractions().hornCount);
  await page.keyboard.press('f'); await sleep(160);
  const hornB = await page.evaluate(() => ({ n: window.__city.getInteractions().hornCount, btn: !!document.getElementById('btn-horn'), audio: window.__city.getState().audioOn }));
  check('D-22 城市鸣笛：F 键触发（计数器 +1，合成音惰性初始化不抛错），触屏「喇叭」按钮存在', hornB.n === hornA + 1 && hornB.btn === true, { before: hornA, after: hornB.n, btn: hornB.btn });
  await page.keyboard.press('v'); await sleep(220);
  const view1 = await page.evaluate(() => ({ v: window.__city.getView(), inter: window.__city.getInteractions(), label: document.getElementById('btn-view').textContent }));
  await page.keyboard.press('v'); await sleep(220);
  const view2 = await page.evaluate(() => ({ v: window.__city.getView(), inter: window.__city.getInteractions() }));
  await page.keyboard.press('v'); await sleep(180);
  const view3 = await page.evaluate(() => window.__city.getView());
  check('D-23 城市视角循环：V 键 追尾 → 第一人称（隐藏车身）→ 远景 → 追尾，按钮文字同步', view1.v === 'first' && view1.inter.heroVisible === false && /第一人称/.test(view1.label) && view2.v === 'far' && view2.inter.heroVisible === true && view3 === 'chase', { view1: { v: view1.v, heroVisible: view1.inter.heroVisible, label: view1.label }, view2: view2.v, view3 });
  await page.keyboard.press('t'); await sleep(350);
  const photoOn = await page.evaluate(() => ({ inter: window.__city.getInteractions(), ui: !document.getElementById('photo-ui').classList.contains('hidden'), body: document.body.classList.contains('photo-mode'), hudOp: getComputedStyle(document.getElementById('hud')).opacity, shotBtn: document.getElementById('btn-photo-shot'), active: document.activeElement && document.activeElement.id }));
  const photoAct = await page.evaluate(() => { const o = window.__city.photoOrbit(50, 10); const z = window.__city.photoZoom(-1); const c = window.__city.photoCapture(); return { o, z, c, inter: window.__city.getInteractions() }; });
  await shot(page, 'city-photo-mode-1440x810.png');
  await page.keyboard.press('t'); await sleep(700);
  const photoOff = await page.evaluate(() => ({ inter: window.__city.getInteractions(), ui: !document.getElementById('photo-ui').classList.contains('hidden'), body: document.body.classList.contains('photo-mode'), hudOp: getComputedStyle(document.getElementById('hud')).opacity, hudVis: getComputedStyle(document.getElementById('hud')).visibility }));
  check('D-24 城市拍照模式：T 进入（隐藏 HUD/显示拍照栏），拖拽函数环绕 + 缩放 + 拍一张计数 1（输出 PNG dataURL），T 退出恢复 HUD', photoOn.inter.photoOn === true && photoOn.ui && photoOn.body && photoOn.hudOp === '0' && photoOn.shotBtn && photoOn.active === 'btn-photo-shot' && photoAct.o.az !== photoOn.inter.photo.az && photoAct.o.el !== photoOn.inter.photo.el && photoAct.z < 8 && photoAct.c.count === 1 && photoAct.c.bytes > 10000 && photoOff.inter.photoOn === false && photoOff.ui === false && photoOff.body === false && photoOff.hudVis !== 'hidden' && parseFloat(photoOff.hudOp) > 0.5, { photoOn, photoAct, photoOff });
  const encTrig = await page.evaluate(() => { const ok = window.__city.triggerEncounter('repair'); return { ok, inter: window.__city.getInteractions(), vis: !document.getElementById('city-event').classList.contains('hidden'), title: document.getElementById('ev-title').textContent, opts: [document.getElementById('btn-ev-0').textContent, document.getElementById('btn-ev-1').textContent] }; });
  const encElapsedA = await page.evaluate(() => window.__city.getState().elapsed);
  await sleep(600);
  const encElapsedB = await page.evaluate(() => window.__city.getState().elapsed);
  await page.click('#btn-ev-0'); await sleep(260);
  const encDone = await page.evaluate(() => ({ inter: window.__city.getInteractions(), hidden: document.getElementById('city-event').classList.contains('hidden'), toast: document.getElementById('toast').textContent }));
  check('D-25 城市路遇事件：随机事件弹窗（2 个选项）弹出期间用时/物理冻结，选择后记录、关闭并重排下次触发', encTrig.ok && encTrig.vis && encTrig.title.includes('修车') && encTrig.opts.length === 2 && Math.abs(encElapsedB - encElapsedA) < 0.12 && encDone.hidden && encDone.inter.encounter === null && encDone.inter.encounters.length === 1 && encDone.inter.encounters[0].id === 'repair' && encDone.inter.encounterNext > encElapsedB, { title: encTrig.title, elapsed: [encElapsedA, encElapsedB], encDone });
  const ariaCity = await page.evaluate(() => ({ chips: [...document.querySelectorAll('#cli-mode .chip, #cli-time .chip')].map(c => c.getAttribute('aria-pressed')), startInert: document.getElementById('start-screen').inert, pauseInert: document.getElementById('pause-screen').inert }));
  check('D-16 城市无障碍语义：模式/时段 chips 有 aria-pressed，隐藏的暂停层 inert', ariaCity.chips.every(v => v === 'true' || v === 'false') && ariaCity.chips.includes('true') && ariaCity.startInert === true && ariaCity.pauseInert === true, ariaCity);
  await page.click('#cli-mode .chip[data-mode="challenge"]').catch(async () => { await page.evaluate(() => window.__city.backToStart()); await page.click('#cli-mode .chip[data-mode="challenge"]'); });
  await sleep(250);
  await page.click('#btn-start'); await sleep(1000);
  const chHud = await page.evaluate(() => ({ kicker: document.getElementById('route-kicker').textContent, timer: document.getElementById('ride-timer').textContent, goal: document.getElementById('ride-goal').textContent, mode: window.__city.getState().mode }));
  metrics.cityChallengeHud = chHud;
  check('D-04 路线挑战 HUD：定位 kicker + 计时 + 目标（评级线）', chHud.mode === 'challenge' && chHud.kicker.includes('路线挑战') && chHud.timer.startsWith('用时 ') && chHud.goal.includes('评级'), chHud);
  await page.evaluate(() => { window.__city.setElapsed(1100); window.__city.finish(); }); await sleep(600);
  const res = await page.evaluate((rectSrc) => { const R = eval(rectSrc); return { avg: document.getElementById('r-avg').textContent, time: document.getElementById('r-time').textContent, rating: document.getElementById('r-rating').textContent, best: document.getElementById('result-best').textContent, panel: R('#result-screen .panel'), btnAgain: R('#btn-again'), emoji: /[\u{1F000}-\u{1FAFF}\u{2600}-\u{27BF}\u{FE0F}]/u.test(document.body.innerText) }; }, RECT_JS);
  metrics.cityResult = res;
  const extraRes = await page.evaluate(() => ({ extra: (document.getElementById('result-extra') || {}).textContent || '', result: window.__city.getResult && window.__city.getResult(), panelX: Math.round(document.getElementById('result-screen').querySelector('.panel').getBoundingClientRect().left), panelW: Math.round(document.getElementById('result-screen').querySelector('.panel').getBoundingClientRect().width), vw: innerWidth }));
  check('D-05 城市结算均速口径：18:20 → 25.4 km/h、评级 A、有本地最佳；结果页无 emoji；额外行展示沿途打卡/补给/路遇', res.time === '18:20' && res.avg === '25.4' && res.rating === 'A' && res.best.includes('18:20') && res.emoji === false && /沿途打卡/.test(extraRes.extra) && /路边补给/.test(extraRes.extra) && /路遇 \d+ 次/.test(extraRes.extra), { time: res.time, avg: res.avg, rating: res.rating, best: res.best, extra: extraRes.extra });
  check('D-21 两模式结算版式统一：城市结算改为左对齐收据式面板（左缘与经典同为 clamp(20px,6vw,96px) 侧留白，面板 ≤600 宽）', extraRes.panelX <= Math.max(100, extraRes.vw * 0.08) + 2 && extraRes.panelW <= 600 && extraRes.panelX < extraRes.vw / 3, extraRes);
  await shot(page, 'city-result-1440x810.png');
  const contrastInfo = await page.evaluate(() => ({ bg: getComputedStyle(document.body).backgroundColor, sub: getComputedStyle(document.querySelector('#result-screen .rsub')).color, faint: getComputedStyle(document.querySelector('#result-screen #result-grid span')).color }));
  await page.close();
  return contrastInfo;
}

async function cityTouch(browser, base) {
  const page = await newPage(browser, null, { width: 844, height: 390 }, true); hook(page, 'city-touch');
  await page.goto(`${base}/web/play/city.html?nosw=1&touch=1`, { waitUntil: 'load', timeout: 90000 });
  await page.waitForFunction(() => window.__city && window.__city.ready && getComputedStyle(document.getElementById('start-screen')).visibility !== 'hidden', null, { timeout: 90000 });
  await sleep(500);
  const start = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const panel = document.querySelector('#start-screen .panel'); return { vh: innerHeight, btn: R('#btn-start'), panelScroll: panel.scrollHeight, panelClient: panel.clientHeight }; }, RECT_JS);
  const tStart = await targetSizes(page, ['#start-screen .chip', '#btn-start']);
  metrics.cityTouchStart = { start, targets: tStart };
  const smallStart = [...tStart['#start-screen .chip'], ...tStart['#btn-start']].filter(t => t.h < 44 || t.w < 44);
  check('D-06 城市触屏 844×390 开始界面一屏内（主按钮不被挤出）+ 热区 ≥ 44', start.btn && start.btn.bottom <= start.vh + 1 && start.panelScroll <= start.panelClient + 2 && smallStart.length === 0, { btnBottom: start.btn && start.btn.bottom, vh: start.vh, scroll: [start.panelScroll, start.panelClient], small: smallStart.slice(0, 6) });
  await shot(page, 'city-touch-start-844x390.png');
  await page.tap('#btn-start'); await sleep(1300);
  const ride = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const keys = ['#speed-cluster', '#pad-left', '#pad-right', '#top-actions', '#route-card', '#mini-card', '#hud', '#btn-quality', '#btn-pause', '#btn-hud', '#btn-exit']; return { hudRect: R('#hud'), ...Object.fromEntries(keys.map(k => [k, R(k)])) }; }, RECT_JS);
  metrics.cityTouchRide = ride;
  const pairs = [['#speed-cluster', '#pad-left'], ['#speed-cluster', '#pad-right'], ['#route-card', '#mini-card'], ['#top-actions', '#pad-left'], ['#top-actions', '#pad-right'], ['#top-actions', '#mini-card'], ['#speed-cluster', '#route-card']].map(([a, b]) => ({ a, b, area: overlap(ride[a], ride[b]) })).filter(o => o.area > 0);
  check('D-07 城市触屏骑行：速度簇不与 ◀▶ 重叠，顶部操作条不压方向/踏板/小地图（修复前速度簇压住 ◀）', ride['#hud'] && pairs.length === 0, pairs);
  const btns = ['#btn-quality', '#btn-pause', '#btn-hud', '#btn-exit'].map(k => ({ k, w: ride[k] && Math.round(ride[k].w), h: ride[k] && Math.round(ride[k].h), vis: ride[k] && ride[k].vis }));
  const pads = await targetSizes(page, ['.touch-pad button']);
  const padSizes = Object.values(pads)[0] || [];
  metrics.cityTouchTargets = { btns, pads: padSizes };
  check('D-08 城市触屏热区：顶部操作 4 键 ≥ 44（且暂停入口可点），方向/踏板 ≥ 56', ride['#btn-pause'] && ride['#btn-pause'].vis && btns.every(b => b.vis && b.h >= 44 && b.w >= 44) && padSizes.length === 4 && padSizes.every(p => p.h >= 56 && p.w >= 56), { btns, pads: padSizes });
  const t2 = await page.evaluate((rectSrc) => { const R = eval(rectSrc); return { routeBtn: R('#btn-route'), routeText: document.getElementById('btn-route').textContent, mini: R('#mini-card'), startFoot: R('#start-screen .start-foot a'), toastParent: document.getElementById('toast').parentElement.id || document.getElementById('toast').parentElement.tagName }; }, RECT_JS);
  check('D-17 城市触屏「回路线」按钮可见且 ≥44 热区，小地图卡片收敛到 ≤150 宽，返回锚点 ≥44 高', t2.routeBtn && t2.routeBtn.vis && t2.routeBtn.h >= 44 && t2.routeBtn.w >= 44 && t2.routeText.includes('回路线') && t2.mini.w <= 150 && (!t2.startFoot || !t2.startFoot.vis || t2.startFoot.h >= 44) && t2.toastParent !== 'hud', t2);
  // 迭代 4：触屏快捷操作（喇叭 / 视角 / 拍照）热区与避让 + 实际点击
  const tr4 = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const ids = ['#touch-actions', '#btn-horn', '#btn-view', '#btn-photo', '#top-actions', '#pad-left', '#pad-right', '#mini-card', '#route-card']; const rects = Object.fromEntries(ids.map(k => [k, R(k)])); return { rects, disp: getComputedStyle(document.getElementById('touch-actions')).display, vw: innerWidth, vh: innerHeight }; }, RECT_JS);
  const tr4R = tr4.rects;
  const ov4 = [['#touch-actions', '#pad-left'], ['#touch-actions', '#pad-right'], ['#touch-actions', '#top-actions'], ['#touch-actions', '#mini-card'], ['#touch-actions', '#route-card'], ['#touch-actions', '#speed-cluster']].map(([a, b]) => ({ a, b, area: overlap(tr4R[a], tr4R[b]) })).filter(o => o.area > 0);
  const tr4Btns = ['#btn-horn', '#btn-view', '#btn-photo'].map(k => tr4R[k]);
  metrics.cityTouchActions = { disp: tr4.disp, rects: tr4R, overlaps: ov4 };
  check('D-27 城市触屏快捷操作：喇叭 / 视角 / 拍照 三键可见且 ≥44，整条操作带不与方向键/踏板/顶部操作/小地图/路线牌重叠、不出屏',
    tr4.disp === 'flex' && tr4Btns.every(b => b && b.vis && b.h >= 44 && b.w >= 44 && b.x >= 0 && b.right <= tr4.vw + 1 && b.bottom <= tr4.vh + 1) && ov4.length === 0, { disp: tr4.disp, btns: tr4Btns.map(b => b && { w: Math.round(b.w), h: Math.round(b.h), y: Math.round(b.y), bottom: Math.round(b.bottom) }), overlaps: ov4 });
  // 迭代 4 / 专家 2 ACT-01：歇脚钮纳入触屏热区枚举（近点可见且 ≥44，逃离后隐藏）
  const intNear = await page.evaluate((rectSrc) => { const R = eval(rectSrc); window.__city.teleport(1450, 6.9); return { promptVis: !document.getElementById('city-prompt').classList.contains('hidden') }; }, RECT_JS);
  await sleep(450);
  const intStop = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const b = R('#btn-interact'); return { b, promptVis: !document.getElementById('city-prompt').classList.contains('hidden'), disp: getComputedStyle(document.getElementById('btn-interact')).display }; }, RECT_JS);
  await page.evaluate(() => window.__city.teleport(618, 6.9)); await sleep(350);
  const intAway = await page.evaluate(() => ({ disp: getComputedStyle(document.getElementById('btn-interact')).display }));
  metrics.cityTouchInteract = { near: intNear, stop: intStop, away: intAway };
  check('D-27b 城市触屏「歇脚/进店」钮：近店可见且 ≥44 热区，离开店位后隐藏', intNear.promptVis && intStop.b && intStop.b.vis && intStop.b.h >= 44 && intStop.b.w >= 44 && intStop.promptVis && intAway.disp === 'none', { near: intNear, b: intStop.b && { w: Math.round(intStop.b.w), h: Math.round(intStop.b.h), vis: intStop.b.vis }, away: intAway.disp });
  const h0t = await page.evaluate(() => window.__city.getInteractions().hornCount);
  await page.tap('#btn-horn'); await sleep(180);
  const h1t = await page.evaluate(() => window.__city.getInteractions().hornCount);
  await page.tap('#btn-view'); await sleep(220);
  const v1t = await page.evaluate(() => ({ v: window.__city.getView(), inter: window.__city.getInteractions() }));
  await page.tap('#btn-view'); await sleep(180); await page.tap('#btn-view'); await sleep(180);
  await page.tap('#btn-photo'); await sleep(350);
  const pt1 = await page.evaluate(() => ({ inter: window.__city.getInteractions(), ui: !document.getElementById('photo-ui').classList.contains('hidden'), exitVis: getComputedStyle(document.getElementById('btn-photo-exit')).display !== 'none' }));
  await page.tap('#btn-photo-exit'); await sleep(300);
  const pt2 = await page.evaluate(() => ({ inter: window.__city.getInteractions(), ui: !document.getElementById('photo-ui').classList.contains('hidden'), active: document.activeElement && document.activeElement.id }));
  check('D-28 城市触屏快捷操作可点：点喇叭计数 +1、点视角切第一人称、点拍照进入并可由「退出」返回（焦点回拍照键）', h1t === h0t + 1 && v1t.v === 'first' && v1t.inter.heroVisible === false && pt1.inter.photoOn === true && pt1.ui && pt1.exitVis && pt2.inter.photoOn === false && pt2.ui === false && pt2.active === 'btn-photo', { horn: [h0t, h1t], view: v1t.v, heroVisible: v1t.inter.heroVisible, pt1, pt2 });
  await shot(page, 'city-touch-ride-844x390.png');
  // 触屏暂停入口 + 面板
  await page.tap('#btn-pause'); await sleep(450);
  const tp = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const btns = ['#btn-resume', '#btn-restart-city', '#btn-quit-city'].map(k => ({ k, ...R(k) })); return { paused: window.__city.getState().paused, vis: getComputedStyle(document.getElementById('pause-screen')).visibility, btns, vh: innerHeight }; }, RECT_JS);
  metrics.cityTouchPause = tp;
  check('D-09 城市触屏有暂停入口：点「暂停」弹出面板，三键均在屏内且热区 ≥ 44（修复前触屏无暂停）', tp.paused === true && tp.vis !== 'hidden' && tp.btns.every(b => b.vis && b.h >= 44 && b.bottom <= tp.vh + 1), { paused: tp.paused, btns: tp.btns.map(b => ({ k: b.k, h: Math.round(b.h), bottom: Math.round(b.bottom) })) });
  await shot(page, 'city-touch-pause-844x390.png');
  await page.tap('#btn-resume'); await sleep(400);
  // 隐藏界面后浮钮恢复
  await page.tap('#btn-hud'); await sleep(350);
  const hid = await page.evaluate(() => ({ hudVis: getComputedStyle(document.getElementById('hud')).visibility, restore: (() => { const r = document.getElementById('btn-restore-hud'); const c = getComputedStyle(r); const b = r.getBoundingClientRect(); return { display: c.display, vis: c.visibility, w: Math.round(b.width), h: Math.round(b.height) }; })() }));
  await page.tap('#btn-restore-hud'); await sleep(350);
  const restored = await page.evaluate(() => ({ hudVis: getComputedStyle(document.getElementById('hud')).visibility, hudHidden: document.body.classList.contains('hide-hud'), restoreDisplay: getComputedStyle(document.getElementById('btn-restore-hud')).display }));
  metrics.cityTouchHide = { hid, restored };
  check('D-10 城市触屏隐藏界面后出现「显示界面」浮钮（≥44），一点即恢复（修复前隐藏后全黑软锁）', hid.hudVis === 'hidden' && hid.restore.display !== 'none' && hid.restore.h >= 44 && restored.hudVis !== 'hidden' && restored.hudHidden === false && restored.restoreDisplay === 'none', { hid, restored });
  // 结算不溢出（844×390 触屏）
  await page.evaluate(() => { window.__city.setElapsed(900); window.__city.finish(); }); await sleep(600);
  const tr = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const panel = document.querySelector('#result-screen .panel'); const ids = ['result-kicker', 'result-title', 'result-sub', 'result-grid', 'result-best', 'btn-again', 'btn-back-start']; const rects = Object.fromEntries(ids.map(id => [id, R('#' + id)])); const again = R('#btn-again'); return { vh: innerHeight, panelScroll: panel.scrollHeight, panelClient: panel.clientHeight, fit: ids.every(id => rects[id] && rects[id].vis && (rects[id].bottom <= innerHeight + 1 || id === 'result-sub')) && again && again.bottom <= innerHeight + 1, again, rects }; }, RECT_JS);
  metrics.cityTouchResult = tr;
  check('D-11 城市触屏 844×390 结算：核心数据与重玩按钮在屏内（无折叠线以下的操作）', tr.fit && tr.again.h >= 44, { fit: tr.fit, scroll: [tr.panelScroll, tr.panelClient], again: tr.again && { bottom: tr.again.bottom, h: tr.again.h } });
  await shot(page, 'city-touch-result-844x390.png');
  // 竖屏提示：触屏竖屏时显示横屏提示且页面不横向溢出
  await page.setViewportSize({ width: 390, height: 844 }); await sleep(400);
  const portraitCity = await page.evaluate((rectSrc) => { const R = eval(rectSrc); const rh = document.getElementById('rotate-hint'); const rs = getComputedStyle(document.getElementById('result-screen')); return { hintDisp: rh ? getComputedStyle(rh).display : 'none', hintText: rh ? rh.textContent : '', hintBg: rh ? getComputedStyle(rh).backgroundColor : '', overflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth, resultBtn: R('#btn-again'), overlayBg: rs.backgroundColor + ' ' + rs.backgroundImage }; }, RECT_JS);
  check('D-18 城市触屏竖屏：显示横屏提示（含深色背板）、全屏遮罩压暗、不横向溢出、结算主按钮可及 ≥44', portraitCity.hintDisp !== 'none' && portraitCity.hintText.includes('横屏') && portraitCity.overflowX <= 1 && portraitCity.resultBtn && portraitCity.resultBtn.vis && portraitCity.resultBtn.w >= 44 && portraitCity.overlayBg && portraitCity.overlayBg.includes('0.96'), portraitCity);
  await page.close();
}

(async () => {
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true });
  let contrastData = {};
  try {
    const c1 = await classicDesktop(browser, base);
    await classicTouch(browser, base);
    const c2 = await cityDesktop(browser, base);
    await cityTouch(browser, base);
    const bg = [12, 11, 10];
    contrastData = {
      classic: { faintOnBg: +contrast(parseRGB(c1.faint), bg).toFixed(2), subOnBg: +contrast(parseRGB(c1.sub), bg).toFixed(2) },
      city: { subOnBg: +contrast(parseRGB(c2.sub), bg).toFixed(2), faintOnBg: +contrast(parseRGB(c2.faint), bg).toFixed(2) }
    };
    check('X-01 对比度：弱化文字（--faint / 副文）对暖黑底 ≥ 4.5:1（修复前 --faint .45 仅 3.97）', contrastData.classic.faintOnBg >= 4.5 && contrastData.classic.subOnBg >= 4.5 && contrastData.city.subOnBg >= 4.5 && contrastData.city.faintOnBg >= 4.5, contrastData);
  } catch (e) {
    check('fatal: 自检流程完整执行', false, String(e && e.stack ? e.stack : e));
  }
  await browser.close(); await server.close();
  const passed = checks.filter(c => c.ok).length;
  const rec = { ranAt: new Date().toISOString(), lite: LITE, summary: { total: checks.length, passed, failed: checks.length - passed, consoleErrors: errors.length }, errors, checks, metrics, contrast: contrastData, shots };
  fs.writeFileSync(path.join(OUT, 'review-latest.json'), JSON.stringify(rec, null, 2) + '\n');
  fs.writeFileSync(path.join(OUT, `review-${rec.ranAt.replace(/[:.]/g, '-')}.json`), JSON.stringify(rec, null, 2) + '\n');
  fs.appendFileSync(path.join(OUT, 'iterations.jsonl'), JSON.stringify({ ranAt: rec.ranAt, lite: LITE, total: rec.summary.total, passed, failed: rec.summary.failed, consoleErrors: errors.length, failedChecks: checks.filter(c => !c.ok).map(c => c.name) }) + '\n');
  console.log('--- 汇总 ---');
  console.log(`自检 ${passed}/${checks.length} 通过；控制台/网络错误 ${errors.length}`);
  if (errors.length) console.log(errors.join('\n'));
  process.exit(passed === checks.length && errors.length === 0 ? 0 : 1);
})();