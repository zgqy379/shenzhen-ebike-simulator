// 纯 Node 规则与手感真实性回归测试（2026-12-23，零浏览器依赖，可直接在 GitHub 免费 runner 跑）
// 用法：node web/checks/sim-rules-node.mjs
// 原则：
//   1) 直接 import 线上 web/play/src/sim.js 并读真实 game/Assets/Config JSON；
//   2) 严禁 clearTransient / setInvuln / setCollisions(false) 抹掉事件或作弊；
//   3) 模拟驾驶的 Bot 只读取玩家在屏幕上可见的信息（选项 label/consequence 文本、店铺按钮文字里的心态/价格、HUD 电量/钱包），
//      绝不读隐藏 outcomes 数值表（对应原 virtual-playtest-long 的上帝视角 BEST 评分表）。

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');

globalThis.location = { href: 'http://localhost/web/play/index.html' };
globalThis.fetch = async (u) => {
  const p = decodeURIComponent(String(u).replace('http://localhost/', ''));
  try { return { ok: true, json: async () => JSON.parse(fs.readFileSync(p, 'utf8')) }; }
  catch { return { ok: false, status: 404, json: async () => ({}) }; }
};

const { loadGameConfig } = await import(pathToFileURL(path.join(ROOT, 'web/play/src/config.js')).href);
const simMod = await import(pathToFileURL(path.join(ROOT, 'web/play/src/sim.js')).href);
const { createSim, ROUTE, PUSH_WALK_SPEED_KMH, BATTERY_SWAP_COST_YUAN, LONG_END_Z } = simMod;
const cfg = await loadGameConfig();

let pass = 0;
const failures = [];
function ck(name, ok, detail = '') {
  if (ok) { pass++; console.log(`[PASS] ${name}${detail ? ' — ' + detail : ''}`); }
  else { failures.push(name); console.log(`[FAIL] ${name} — ${detail}`); }
}

function fresh(weather = 'day-clear') {
  const s = createSim(structuredClone(cfg), { weather });
  s.setAutoEvents(false);
  s.start();
  return s;
}

// ---------- 1. 物理手感锚点（按需求精确工况测 0→20 与 20→0，不拿 0→25 充数） ----------
function measurePhysics(weather) {
  const s = fresh(weather);
  s.setSection('S3'); s.state.z = -260; s.state.section = 'S3';
  // 0→20 km/h：从静止加到刚好 >=20 km/h 的时间
  let t20 = 0;
  while (s.state.speed * 3.6 < 20 && t20 < 30) { s.step(1 / 60, { throttle: 1, brake: 0, steer: 0 }); t20 += 1 / 60; }
  // 从稳态 20 km/h 刹到 0（干地/雨天）：先把速度精确收敛到 20（不超过），测刹停距离
  s.state.speed = 20 / 3.6; s.state.stun = 0;
  const z0 = s.state.z;
  let guard = 0;
  while (s.state.speed > 0 && guard < 60 * 30) { s.step(1 / 60, { throttle: 0, brake: 1, steer: 0 }); guard++; }
  return { t20: +t20.toFixed(3), brakeM: +(z0 - s.state.z).toFixed(3) };
}
const dry = measurePhysics('day-clear');
const rain = measurePhysics('night-rain');
ck('physics.0to20WithinSpecTolerance', dry.t20 >= 4.5 * 0.85 && dry.t20 <= 4.5 * 1.15, `0->20=${dry.t20}s（规范 4.5s±15%）`);
ck('physics.brake20to0WithinSpecTolerance', dry.brakeM >= 3.2 * 0.85 && dry.brakeM <= 3.2 * 1.15, `20->0 干刹=${dry.brakeM}m（规范 3.2m±15%）`);
const rainRatio = +(rain.brakeM / dry.brakeM).toFixed(3);
ck('physics.rainBrakeRatio14', rainRatio >= 1.33 && rainRatio <= 1.47, `雨刹/干刹=${rainRatio}（规范 ×1.4）`);

// ---------- 2. 步行街推行：松手即停不自走，按住推车 ≤4 km/h，不耗电 ----------
{
  const s = fresh();
  s.setSection('S4'); s.state.z = -550; s.state.speed = 0;
  for (let i = 0; i < 600; i++) s.step(1 / 60, { throttle: 0, brake: 0, steer: 0 });
  ck('push.zeroInputStopsNotSelfPropels', s.state.speed === 0, `10s 零输入后速度=${(s.state.speed * 3.6).toFixed(3)} km/h`);

  s.state.speed = 0;
  const b0 = s.state.battery;
  for (let i = 0; i < 180; i++) s.step(1 / 60, { throttle: 1, brake: 0, steer: 0 });
  ck('push.holdingThrottleWalkSpeed', s.state.speed * 3.6 > 1.5 && s.state.speed * 3.6 <= PUSH_WALK_SPEED_KMH + 0.1 && s.state.battery === b0,
    `推车速度=${(s.state.speed * 3.6).toFixed(2)} km/h，电量不变=${s.state.battery === b0}`);

  for (let i = 0; i < 180; i++) s.step(1 / 60, { throttle: 0, brake: 0, steer: 0 });
  ck('push.releaseThrottleDeceleratesToStop', s.state.speed <= 0.05, `松开油门 3s 后速度=${(s.state.speed * 3.6).toFixed(3)} km/h`);
}

// ---------- 3. 电量 0% 与钱包 <0 只能推车（修旧版 15 km/h 照骑） ----------
{
  const s = fresh();
  s.state.z = -300; s.state.battery = 0; s.state.wallet = -20;
  for (let i = 0; i < 600; i++) s.step(1 / 60, { throttle: 1, brake: 0, steer: 0 });
  ck('rules.zeroBatteryWalletDebtWalkPushOnly', s.state.pushing === true && s.state.speed * 3.6 <= PUSH_WALK_SPEED_KMH + 0.05,
    `电量0+欠费满油门速度=${(s.state.speed * 3.6).toFixed(2)} km/h（不得按 15 km/h 骑）`);

  s.state.battery = 50; s.state.wallet = -1;
  for (let i = 0; i < 300; i++) s.step(1 / 60, { throttle: 1, brake: 0, steer: 0 });
  ck('rules.walletNegativeWalkPushOnly', s.state.pushing === true && s.state.speed * 3.6 <= PUSH_WALK_SPEED_KMH + 0.05, `钱包 -1 时速度=${(s.state.speed * 3.6).toFixed(2)} km/h`);

  s.state.wallet = 50; s.state.battery = 10;
  for (let i = 0; i < 300; i++) s.step(1 / 60, { throttle: 1, brake: 0, steer: 0 });
  ck('rules.ecoBattery15LimitStillRidesAt15', s.state.pushing === false && s.state.speed * 3.6 >= 14.8 && s.state.speed * 3.6 <= 15.05, `电量10%未耗尽速度=${(s.state.speed * 3.6).toFixed(2)} km/h`);
}

// ---------- 4. 付费换电柜规则（距离、价格、已买过吃的的店也能换电、不白送） ----------
{
  const s = fresh();
  s.reset({ long: true }); s.start(); s.setAutoEvents(false);
  // 远离店铺：不能换电
  s.state.z = -500; s.state.battery = 40; s.state.wallet = 50; s.state.speed = 0;
  const rFar = s.swapBattery();
  ck('swap.rejectFarFromCabinet', !rFar.ok && rFar.reason === 'no-cabinet' && s.state.battery === 40, `far=${JSON.stringify(rFar)}`);

  // 找第 2 家未访问过的店位置（从 state 内部 activeShops 或预设 shop z）
  const shopZ = s.state.shops ? null : null;
  // 用长按刹车靠近已知店铺：LONG_SHOPS 可从 sim 模块拿
  const shops = simMod.LONG_SHOPS || [];
  const targetShop = shops[1] || shops[0];
  s.state.z = targetShop.z + 1.0; s.state.speed = 0; s.state.battery = 50; s.state.wallet = 50;
  for (let i = 0; i < 5; i++) s.step(1 / 60, { throttle: 0, brake: 1, steer: 0 });
  s.state.speed = 0;
  const r1 = s.swapBattery();
  ck('swap.paidSwapAtShopCosts8AndRefills100', r1.ok && s.state.battery === 100 && s.state.wallet === 50 - BATTERY_SWAP_COST_YUAN && s.state.batterySwaps === 1,
    `res=${JSON.stringify(r1)}`);

  // 满电不再换（防白扣钱）
  const rFull = s.swapBattery();
  ck('swap.noChargeWhenFull', !rFull.ok && s.state.wallet === 50 - BATTERY_SWAP_COST_YUAN, JSON.stringify(rFull));

  // 把这家店标记为已买过吃的（模拟买过东西后仍可使用换电柜）
  s.state.battery = 40; s.state.shopsVisited.push(targetShop.id);
  const r2 = s.swapBattery();
  ck('swap.reusableAfterFoodPurchase', r2.ok && s.state.battery === 100 && s.state.batterySwaps === 2, JSON.stringify(r2));

  // 钱包不足拒绝
  s.state.battery = 30; s.state.wallet = 3;
  const rPoor = s.swapBattery();
  ck('swap.rejectInsufficientFunds', !rPoor.ok && s.state.battery === 30 && s.state.wallet === 3, JSON.stringify(rPoor));
}

// ---------- 5. 跨界无白送：不清事件弹窗、不加电不加心态、不重置违规计时/见过标记 ----------
{
  const s = fresh();
  s.setAutoEvents(true);
  s.reset({ long: true }); s.start(); s.setAutoEvents(true);
  s.state.battery = 38; s.state.status = 65;
  // 在边界前制造一个主动选择弹窗（不自动作答）并记录违规冷却
  const zBefore = s.state.z;
  // 放在 D1 末尾前 2m：LONG_END_Z 边界 -895（第 1 段 937m）
  s.state.z = -893; s.state.speed = 20 / 3.6; s.state.x = -7.15;
  s.triggerEvent('R02'); // choice 事件
  const modalBefore = s.activeEvent && s.activeEvent.id;
  s.state.offLaneTime = 1.8; s.state.violationCooldown = 5;
  for (let i = 0; i < 500 && s.state.leg < 2; i++) s.step(1 / 60, { throttle: 1, brake: 0, steer: 0 });
  ck('boundary.legAdvancedWithoutFreeJuice', s.state.leg === 2 && s.state.battery < 38.5 && s.state.battery >= 36 && s.state.batterySwaps === 0 && s.state.status <= 65,
    `leg=${s.state.leg} battery=${s.state.battery.toFixed(1)} swaps=${s.state.batterySwaps} status=${s.state.status}`);
  ck('boundary.modalSurvivesBoundaryAndNoViolationWipe', modalBefore === 'R02' && s.activeEvent && s.activeEvent.id === 'R02' && s.state.violationCooldown > 0,
    `activeNow=${s.activeEvent && s.activeEvent.id}, cooldown=${s.state.violationCooldown.toFixed(2)}`);
}

// ---------- 6. 经济底线与店铺耗时单位 ----------
{
  const s = fresh();
  s.state.wallet = 8;
  // A05 非罚款 -10 心态（wallet 0）不适用；找 spend=true 或负 wallet 非罚款分支：
  // 用 P04 或扩展事件里 wallet<0 && spend 的分支，若无则直接用罚款验证欠费不受底线保护
  s.triggerEvent('R01');
  if (s.activeEvent) {
    const w0 = s.state.wallet;
    s.choose(0);
    ck('economy.trafficFineCanCauseNegativeWallet', s.state.wallet === w0 - 50 && s.state.wallet < 0 && s.state.fines === 1,
      `罚款后钱包=${s.state.wallet}（起始 ${w0}）`);
  }
  // 非罚款扣款封顶在余额：从真实扩展库找一个非罚款负钱包分支打开测试
  const libJson = JSON.parse(fs.readFileSync(path.join(ROOT, 'game/Assets/Config/Rules/events_library.json'), 'utf8'));
  let testedNonFine = false, detailNonFine = '';
  for (const item of libJson.events) {
    const cand = (item.outcomes || []).findIndex(o => (o.wallet || 0) < 0 && o.spend);
    if (cand < 0) continue;
    const s2 = fresh();
    s2.state.wallet = 8;
    s2.triggerEvent(item.id);
    if (s2.activeEvent) {
      const out = s2.state.wallet;
      const r = s2.choose(cand);
      testedNonFine = s2.state.wallet >= 0 && r.walletDelta >= -out && r.walletDelta < 0;
      detailNonFine = `${item.id}#${cand}：钱包 ${out} → ${s2.state.wallet}，实际扣款 ${r.walletDelta}（原始开销应 >=${out} 被截断）`;
      break;
    }
  }
  ck('economy.nonFineSpendCappedAtBalanceZero', testedNonFine, detailNonFine || '未找到可打开的非罚款负钱包分支');
}

// ---------- 7. 整局长线三组对照实验（全程真实 step，不调用 clearTransient，不开无敌/关碰撞） ----------
const SPEC_ENDING_IDS = new Set(['no-ride', 'fines', 'push-home', 'rough', 'midnight-snack', 'decent', 'ordinary']);

// 实验 A：40% 电出发、拒绝换电对照组（关闭随机事件，隔离电量-里程变量）
function runControlledNoSwap() {
  const s = createSim(structuredClone(cfg), { weather: 'day-clear' });
  s.reset({ long: true }); s.start(); s.setAutoEvents(false);
  let hitZeroAtM = null;
  for (let i = 0; i < 60 * 5400 && s.state.phase === 'riding'; i++) {
    s.step(1 / 60, { throttle: 1, brake: 0, steer: 0 });
    if (s.state.battery <= 0.01 && hitZeroAtM === null) hitZeroAtM = s.state.distance;
  }
  return { st: s.state, hitZeroAtM };
}

// 实验 B：40% 电出发、电量低时进店柜付费换电实验组（关闭随机事件，验证电量经济与 20–35 分钟节奏）
function runControlledPaidSwap() {
  const s = createSim(structuredClone(cfg), { weather: 'day-clear' });
  s.reset({ long: true }); s.start(); s.setAutoEvents(false);
  const shops = simMod.LONG_SHOPS || [];
  let simWallSec = 0;
  const swapLog = [];
  for (let i = 0; i < 30 * 3600 && s.state.phase === 'riding'; i++) {
    const st = s.state;
    const near = shops.find(sh => Math.abs(st.z - sh.z) <= 3.6);
    const needSwap = st.battery < 28;
    let input = { throttle: 1, brake: 0, steer: 0 };
    if (needSwap && near) {
      if (st.speed * 3.6 > 6) input = { throttle: 0, brake: 1, steer: 0 };
      else {
        if (st.wallet >= BATTERY_SWAP_COST_YUAN) {
          const w0 = st.wallet;
          const r = s.swapBattery();
          if (r.ok) swapLog.push(`leg${st.leg}: -¥${w0 - st.wallet} bat=${st.battery}`);
        }
        input = { throttle: 0.2, brake: 0, steer: 0 };
      }
    }
    s.step(1 / 30, input);
    simWallSec += 1 / 30;
  }
  return { st: s.state, simWallSec, swapLog };
}

// 实验 C：开启自动事件的真实整局（只读玩家可见文本做选项判断；按路况巡航，店旁付费换电）
function runSmartCommuter() {
  const s = createSim(structuredClone(cfg), { weather: 'day-clear' });
  s.reset({ long: true }); s.start(); s.setAutoEvents(true);
  const shops = simMod.LONG_SHOPS || [];
  let simWallSec = 0, eventOpenSec = 0, choicesMadeByPlayer = 0;
  for (let i = 0; i < 30 * 3600 && s.state.phase === 'riding'; i++) {
    const st = s.state;
    let input = { throttle: 1, brake: 0, steer: 0 };
    if (s.activeEvent) {
      eventOpenSec += 1 / 30;
      if (eventOpenSec >= 0.8) {
        let bestIdx = 0, bestScore = -9999;
        s.activeEvent.choices.forEach((c, idx) => {
          const sc = visibleTextScore(c.label, c.consequence);
          if (sc > bestScore) { bestScore = sc; bestIdx = idx; }
        });
        s.choose(bestIdx);
        choicesMadeByPlayer++;
        eventOpenSec = 0;
      } else {
        input.throttle = 0;
      }
    } else {
      eventOpenSec = 0;
      const near = shops.find(sh => Math.abs(st.z - sh.z) <= 3.5);
      if (st.battery < 30 && st.wallet >= BATTERY_SWAP_COST_YUAN && near) {
        if (st.speed * 3.6 > 6) input = { throttle: 0, brake: 1, steer: 0 };
        else { s.swapBattery(); input = { throttle: 0.3, brake: 0, steer: 0 }; }
      }
    }
    s.step(1 / 30, input);
    simWallSec += 1 / 30;
  }
  return { st: s.state, simWallSec, choicesMadeByPlayer };
}

function visibleTextScore(label, consequence) {
  const s = `${label || ''} ${consequence || ''}`;
  let score = 0;
  const good = ['靠右', '让行', '减速', '停下', '等待', '配合', '掉头', '下车', '推行', '稳住', '缓缓', '解释', '耐心', '推车', '绕'];
  const bad = ['逃离', '加速逃', '抢行', '硬闯', '对冲', '争执', '闯红灯', '逆行', '继续往前', '硬挤'];
  for (const w of good) if (s.includes(w)) score += 3;
  for (const w of bad) if (s.includes(w)) score -= 6;
  return score;
}

const expA = runControlledNoSwap();
ck('longRun.A_noSwapDrainsBatteryAndForcesWalking', expA.hitZeroAtM !== null && expA.hitZeroAtM < 5000 && expA.st.rideSec > 2100,
  `40% 电在 ${Math.round(expA.hitZeroAtM || 0)} m 耗尽归零；不换电全程用时 ${(expA.st.rideSec / 60).toFixed(1)} 分钟（>35 分钟惩罚成立）`);

const expB = runControlledPaidSwap();
const stB1 = expB.st;
const expectedWallet = 50 - BATTERY_SWAP_COST_YUAN * stB1.batterySwaps;
ck('longRun.B_paidSwapEnables20to35minCompletion', stB1.phase === 'finished' && stB1.rideSec >= 1200 && stB1.rideSec <= 2100 && stB1.batterySwaps >= 1 && stB1.battery > 5,
  `付费换电 ${stB1.batterySwaps} 次后全程 ${(stB1.rideSec / 60).toFixed(2)} 分钟，到达电量 ${stB1.battery.toFixed(1)}%，结局=${stB1.finishedAt && stB1.finishedAt.title}`);
ck('longRun.B_exactPaidMoneyConservation', Math.abs(stB1.wallet - expectedWallet) < 1e-6,
  `起始 ¥50 → 终点 ¥${stB1.wallet}，换电 ${stB1.batterySwaps} 次×¥8 理论钱包 ¥${expectedWallet}（无白送）`);

const expC = runSmartCommuter();
const stC = expC.st;
ck('longRun.C_autoEventsPacingHumanReadable', stC.eventsResolved >= 15 && stC.eventsResolved <= 65,
  `开启自动事件整局共触发/解决 ${stC.eventsResolved} 次（要求 15–65 次区间，不再 160+ 轰炸），主动作答 ${expC.choicesMadeByPlayer} 次`);
ck('longRun.C_autoEventsFinishesWithValidEndingAndTime', stC.phase === 'finished' && stC.finishedAt && SPEC_ENDING_IDS.has(stC.finishedAt.id) && stC.rideSec >= 1200 && stC.rideSec <= 2100,
  `结局=${stC.finishedAt && stC.finishedAt.title}（${stC.finishedAt && stC.finishedAt.id}），rideSec=${(stC.rideSec / 60).toFixed(2)} 分钟，换电 ${stC.batterySwaps} 次，钱包 ¥${stC.wallet}，心态 ${stC.status}`);

function runThrottleOnlyWooden() {
  const s = createSim(structuredClone(cfg), { weather: 'day-clear' });
  s.reset({ long: true }); s.start(); s.setAutoEvents(true);
  for (let i = 0; i < 60 * 7200 && s.state.phase === 'riding'; i++) {
    s.step(1 / 60, { throttle: 1, brake: 0, steer: 0 });
  }
  return s.state;
}
const stWood = runThrottleOnlyWooden();
const woodDecent = stWood.phase === 'finished' && stWood.finishedAt && stWood.finishedAt.id === 'decent';
ck('longRun.throttleOnlyWoodenDoesNotGetDecentForFree', !woodDecent && (stWood.battery <= 1 || stWood.fines >= 1),
  `木头人（从不做选择/不换电）结局=${stWood.finishedAt ? stWood.finishedAt.title : '未到家(' + Math.round(stWood.distance) + 'm)'}，电量=${stWood.battery.toFixed(1)}%，罚款=${stWood.fines}，推车=${stWood.pushing}`);

// 4b. 事件订阅总线回归：batterySwap 必须真实回调订阅者（曾因 listeners 白名单漏键导致订阅静默失败）
{
  const s = fresh();
  s.reset({ long: true }); s.start(); s.setAutoEvents(false);
  const targetShop = (simMod.LONG_SHOPS || [])[1] || (simMod.LONG_SHOPS || [])[0];
  s.state.z = targetShop.z + 1.0; s.state.speed = 0; s.state.battery = 50; s.state.wallet = 50;
  let fired = 0, lastPayload = null;
  s.on('batterySwap', (p) => { fired++; lastPayload = p; });
  const r = s.swapBattery();
  ck('swap.batterySwapEventDeliveredToSubscribers', r.ok && fired === 1 && lastPayload && lastPayload.cost === BATTERY_SWAP_COST_YUAN,
    `fired=${fired} cost=${lastPayload && lastPayload.cost} r=${JSON.stringify(r)}`);
}

const report = { generatedAt: new Date().toISOString(), pass, fail: failures.length, passTotal: pass + failures.length, failures, physics: { dry, rain, rainRatio }, controlledSwapSummary: { phase: stB1.phase, rideSec: stB1.rideSec, battery: stB1.battery, batterySwaps: stB1.batterySwaps, wallet: stB1.wallet, ending: stB1.finishedAt }, autoEventsSummary: { phase: stC.phase, rideSec: stC.rideSec, eventsResolved: stC.eventsResolved, battery: stC.battery, batterySwaps: stC.batterySwaps, wallet: stC.wallet, status: stC.status, ending: stC.finishedAt }, woodenSummary: { phase: stWood.phase, rideSec: stWood.rideSec, distance: stWood.distance, battery: stWood.battery, status: stWood.status, ending: stWood.finishedAt } };
const outDir = process.env.SZDQ_NODE_RULES_OUT || path.join(ROOT, '验收', 'Web', 'Node规则回归-20261223');
fs.mkdirSync(outDir, { recursive: true });
fs.writeFileSync(path.join(outDir, 'sim-rules-node-report.json'), JSON.stringify(report, null, 2) + '\n', 'utf8');
console.log(`SUMMARY: ${pass}/${pass + failures.length} PASS, fail=${failures.length} -> ${outDir}`);
process.exit(failures.length ? 1 : 0);
