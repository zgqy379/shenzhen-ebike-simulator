// W4 / ES-003 / ES-004 / ES-005 微应对 Web 成品线纯 Node 自测（零浏览器依赖，可直接在 GitHub 免费 runner 跑）
// 用法：node web/checks/micro-responses-node.mjs [--out <证据目录>]
// 原则：
//   1) 直接 import 线上 web/play/src/sim.js，并用真实 loadGameConfig()（读 game/Assets/Config/Events/*.json）；
//   2) 不使用 clearTransient / setInvuln 等抹除状态接口（clearTransient 仅在被测的 reset 之外绝不用来伪造通过）；
//   3) 严格验证 listeners.microResponse 总线回调真实收到（防 2026-12-23 batterySwap 漏登白名单静默丢回调重演）；
//   4) 验证同种子长局下「做大量微应对 vs 完全不做」最终数值与 computeEnding 结局逐位一致。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');

const args = process.argv.slice(2);
let outDir = path.join(ROOT, '验收', '跨端微应对-20261224', 'node');
for (let i = 0; i < args.length - 1; i++) if (args[i] === '--out') outDir = args[i];
fs.mkdirSync(outDir, { recursive: true });

globalThis.location = { href: 'http://localhost/web/play/index.html' };
globalThis.fetch = async (u) => {
  const p = decodeURIComponent(String(u).replace('http://localhost/', ''));
  try { return { ok: true, json: async () => JSON.parse(fs.readFileSync(p, 'utf8')) }; }
  catch { return { ok: false, status: 404, json: async () => ({}) }; }
};

const { loadGameConfig } = await import(pathToFileURL(path.join(ROOT, 'web/play/src/config.js')).href);
const simMod = await import(pathToFileURL(path.join(ROOT, 'web/play/src/sim.js')).href);
const { createSim, computeEnding } = simMod;
const cfg = await loadGameConfig();

let pass = 0;
const failures = [];
const checkRows = [];
const metrics = {};
function ck(name, ok, detail = '') {
  checkRows.push({ name, ok: !!ok, detail });
  if (ok) { pass++; console.log(`[PASS] ${name}${detail ? ' — ' + detail : ''}`); }
  else { failures.push(name); console.log(`[FAIL] ${name} — ${detail}`); }
}

const M1_IDS = ['T01', 'T02', 'T03', 'T04', 'R01', 'R02', 'R05', 'R06', 'W01', 'A05', 'F01', 'F02'];
const MICRO_IDS = ['T01', 'R06', 'W01', 'F01', 'F02'];
const EXPECT_MICRO = { T01: 3, R06: 2, W01: 3, F01: 2, F02: 2 };

function fresh(weather = 'day-clear') {
  const s = createSim(structuredClone(cfg), { seed: 424242, weather });
  s.setAutoEvents(false);
  s.start();
  return s;
}

function snapKeyFields(st) {
  return JSON.stringify({
    wallet: st.wallet, status: st.status, battery: st.battery, clockSec: st.clockSec,
    fines: st.fines, crashes: st.crashes, stun: st.stun, distance: st.distance,
    z: st.z, x: st.x, speed: st.speed, heading: st.heading, weather: st.weather,
    eventsResolved: st.eventsResolved, rideSec: st.rideSec, pushing: st.pushing,
    chronicle: st.chronicle, eventsSeen: st.eventsSeen, leg: st.leg, district: st.district
  });
}

// 1. 配置同源与 ES-003 覆盖
{
  const mCountOk = MICRO_IDS.every(id => Array.isArray(cfg.events[id]?.microResponses) && cfg.events[id].microResponses.length === EXPECT_MICRO[id]);
  const shapes = M1_IDS.map(id => {
    const d = cfg.events[id] || {};
    const ch = (d.choices || []).length;
    const mr = (d.microResponses || []).length;
    return `${id}:${ch}+${mr}=${ch + mr}`;
  });
  metrics.m1ResponseBreakdown = shapes.join(', ');
  ck('config.loadGameConfigLoadsRealMicroResponsesFromEventsJson', mCountOk,
    MICRO_IDS.map(id => `${id}=${cfg.events[id]?.microResponses?.length ?? -1}`).join(', '));
  ck('config.ES003_all12M1ChoicesPlusMicroAtLeast2', M1_IDS.every(id => {
    const d = cfg.events[id] || {};
    return (d.choices || []).length + (d.microResponses || []).length >= 2;
  }), shapes.join(', '));
  const allClean = MICRO_IDS.every(id => cfg.events[id].microResponses.every(m => m.affectsOutcome !== true && m.action && (m.subtitleMonologue || m.text)));
  ck('config.W4_microAffectsOutcomeFalseAndTextPresent', allClean, 'all affectsOutcome !== true');
}

// 2. 五个微应对事件逐索引测试（含总线回调白名单、重复微应对、零状态变更）
let totalMicroCallsVerified = 0;
for (const id of MICRO_IDS) {
  const s = fresh();
  let busCalls = 0;
  const busPayloads = [];
  s.on('microResponse', (p) => { busCalls++; busPayloads.push(p); });
  const trig = s.triggerEvent(id);
  ck(`microBus.${id}_triggerAutoDoesNotEmitMicroEvent`, busCalls === 0 && trig && trig.kind === 'auto', `kind=${trig && trig.kind} busCalls=${busCalls}`);

  const refBanner = s.banner;
  const mrs = refBanner.microResponses || [];
  let okAll = mrs.length === EXPECT_MICRO[id];
  let localCalls = 0;
  for (let i = 0; i < mrs.length; i++) {
    // 索引 i 做一次，再对第一个微应对额外重复一次验证可重复与 usedMicroIds 去重
    const reps = i === 0 ? 2 : 1;
    for (let r = 0; r < reps; r++) {
      const before = snapKeyFields(s.state);
      const timerBefore = refBanner.timer;
      const rObj = s.offerMicroResponse(i);
      localCalls++;
      if (!rObj || rObj.walletDelta !== 0 || rObj.statusDelta !== 0 || rObj.timeDeltaSec !== 0 || !rObj.text) okAll = false;
      if (snapKeyFields(s.state) !== before) okAll = false;
      if (refBanner.timer !== timerBefore || s.banner !== refBanner || s.activeEvent !== null) okAll = false;
      if (refBanner.microFeedback !== rObj.text) okAll = false;
    }
  }
  totalMicroCallsVerified += localCalls;
  ck(`microBus.${id}_allIndicesZeroStateDeltaAndBusDelivered`, okAll && busCalls === localCalls
    && busPayloads.every(p => p.eventId === id) && refBanner.usedMicroIds.length === mrs.length,
    `microLen=${mrs.length} localCalls=${localCalls} busCalls=${busCalls} usedDedup=${refBanner.usedMicroIds.length}`);
}

// 3. 非模态骑行不阻塞、倒计时照常自然结束、参数与模态互斥守卫
{
  const s = fresh();
  ck('guard.idleBannerNullReturnsNull', s.offerMicroResponse(0) === null, '');
  s.triggerEvent('T01');
  const mrsLen = s.banner.microResponses.length;
  const before = snapKeyFields(s.state);
  const badInputs = s.offerMicroResponse(-1) === null && s.offerMicroResponse(999) === null
    && s.offerMicroResponse(1.5) === null && s.offerMicroResponse('MR-NOPE') === null;
  ck('guard.invalidIndicesNonIntegerUnknownIdRejected', badInputs && snapKeyFields(s.state) === before, '');

  // 横幅 3.6s 内持续满油门骑行：车要往前走，倒计时不能被微应对重置，3.6s 后自然关闭
  const z0 = s.state.z;
  let elapsed = 0;
  let didMicroAt1s = false, didMicroAt2s = false;
  while (elapsed < 3.7) {
    s.step(0.05, { throttle: 1, brake: 0, steer: 0 });
    elapsed += 0.05;
    if (!didMicroAt1s && elapsed >= 1.0) { didMicroAt1s = true; s.offerMicroResponse(0); }
    if (!didMicroAt2s && elapsed >= 2.0) { didMicroAt2s = true; s.offerMicroResponse(mrsLen - 1); }
  }
  ck('guard.bannerNonModalRiderMovesAndTimerClosesNaturally', s.state.z < z0 - 1.0 && s.banner === null,
    `dz=${(s.state.z - z0).toFixed(2)}m bannerAfter3.7s=${s.banner ? 'still-open' : 'null'}`);

  s.triggerEvent('T02');
  ck('guard.choiceModalOpenRejectsMicroAndChooseStillWorks', s.activeEvent !== null && s.offerMicroResponse(0) === null, `activeEvent=${s.activeEvent && s.activeEvent.id}`);
  const er0 = s.state.eventsResolved;
  const cr = s.choose(0);
  ck('guard.choiceModalResolveUnaffectedByRejectedMicro', cr !== null && s.state.eventsResolved === er0 + 1 && s.activeEvent === null, `eventsResolved ${er0}->${s.state.eventsResolved}`);
}

// 4. 五个微应对事件 A/B 同种子对照（带微应对 vs 不带微应对，触发即结算 + 5s 模拟后全等）
{
  const rows = [];
  let allEq = true;
  for (const id of MICRO_IDS) {
    const a = fresh(), b = fresh();
    a.triggerEvent(id); b.triggerEvent(id);
    // 两端初态应完全一致
    for (let i = 0; i < b.banner.microResponses.length; i++) b.offerMicroResponse(i);
    for (let t = 0; t < 100; t++) {
      a.step(0.05, { throttle: 0.8, brake: 0, steer: 0.05 });
      b.step(0.05, { throttle: 0.8, brake: 0, steer: 0.05 });
    }
    const eq = snapKeyFields(a.state) === snapKeyFields(b.state) && a.banner === null && b.banner === null;
    if (!eq) allEq = false;
    rows.push(`${id}=${eq ? 'eq' : 'DIFF'}`);
  }
  ck('parity.perEventAfterAutoResolveAnd5sSim_AvsBIdentical', allEq, rows.join(', '));
}

// 5. 长局自然调度 A/B 同种子 2400s 对照（0 手动 triggerEvent，真实池调度 + 微应对全部点遍）
function botSteer(st) {
  const laneX = -7.15;
  const dx = laneX - st.x;
  const s = dx * 0.35 - st.heading * 1.2;
  return Math.max(-1, Math.min(1, s));
}
function botChooseIndex(sim) {
  const ev = sim.activeEvent;
  if (!ev) return 0;
  // 只看屏幕可见的选项文案（label/consequence），不读隐藏 outcomes
  const n = ev.choices.length;
  for (let i = 0; i < n; i++) {
    const t = `${ev.choices[i].label} ${ev.choices[i].consequence || ''}`;
    if (!/罚|赔|撞|摔|抢|争执|继续/.test(t)) return i;
  }
  return 0;
}

{
  const a = createSim(structuredClone(cfg), { seed: 20261224, weather: 'day-clear' });
  const b = createSim(structuredClone(cfg), { seed: 20261224, weather: 'day-clear' });
  a.reset({ long: true }); b.reset({ long: true });
  a.setAutoEvents(true); b.setAutoEvents(true);
  a.start(); b.start();

  let microCallsB = 0, firstDiffAt = null;
  const dt = 0.1;
  const totalSteps = 24000; // 2400 s
  for (let k = 0; k < totalSteps; k++) {
    // A 驾驶
    if (a.activeEvent) a.choose(botChooseIndex(a));
    if (a.shopChoice) a.cancelShop();
    a.step(dt, { throttle: 1, brake: 0, steer: botSteer(a.state) });

    // B 驾驶 + 横幅微应对（不改任何状态数值）
    if (b.activeEvent) b.choose(botChooseIndex(b));
    if (b.shopChoice) b.cancelShop();
    if (b.banner && Array.isArray(b.banner.microResponses) && b.banner.microResponses.length > 0 && k % 5 === 0) {
      for (let mi = 0; mi < b.banner.microResponses.length; mi++) {
        // 每 0.5s 对当前横幅所有微应对槽位轮点一次（可重复、去重不影响结果）
        if (mi === (Math.floor(k / 5) % b.banner.microResponses.length)) {
          if (b.offerMicroResponse(mi)) microCallsB++;
        }
      }
    }
    b.step(dt, { throttle: 1, brake: 0, steer: botSteer(b.state) });

    if (k % 20 === 0 && snapKeyFields(a.state) !== snapKeyFields(b.state)) {
      firstDiffAt = +(k * dt).toFixed(1);
      break;
    }
    if (a.state.phase === 'finished' || b.state.phase === 'finished') break;
  }

  const sameEnd = JSON.stringify(computeEnding(a.state)) === JSON.stringify(computeEnding(b.state));
  metrics.longRun2400 = {
    simTimeSec: +(totalSteps * dt).toFixed(0),
    microCallsB,
    eventsSeenA: a.state.eventsSeen.length,
    eventsResolvedA: a.state.eventsResolved,
    phaseA: a.state.phase, phaseB: b.state.phase,
    distanceA: +a.state.distance.toFixed(2), distanceB: +b.state.distance.toFixed(2),
    walletA: a.state.wallet, walletB: b.state.wallet,
    batteryA: +a.state.battery.toFixed(3), batteryB: +b.state.battery.toFixed(3),
    endingId: computeEnding(a.state).id,
    firstDiffAtSimSec: firstDiffAt
  };
  ck('longRun.AntiVacuous_longModeBActuallyPerformedManyMicro', microCallsB >= 15, `microCallsB=${microCallsB}`);
  ck('longRun.ES005_2400sNaturalLongCommuteStateIdentical', firstDiffAt === null && snapKeyFields(a.state) === snapKeyFields(b.state),
    firstDiffAt !== null ? `firstDiffAt=${firstDiffAt}s` : `z=${a.state.z.toFixed(1)}m dist=${a.state.distance.toFixed(1)}m wallet=${a.state.wallet} bat=${a.state.battery.toFixed(2)} leg=${a.state.leg}`);
  ck('longRun.ES005_computeEndingIdentical', sameEnd, `ending=${computeEnding(a.state).id}`);
}

// 6. PWA 缓存版本与静态 DOM/触控尺寸检查
{
  const sw = fs.readFileSync(path.join(ROOT, 'web/play/sw.js'), 'utf8');
  const html = fs.readFileSync(path.join(ROOT, 'web/play/index.html'), 'utf8');
  // 2026-12-26 正式更新：v17 cache-first 使老访客无法收到新代码，升 v18 且核心壳改 network-first（见 决策记录.md）
  ck('pwa.cacheVersionBumpedToV18AndNetworkFirstCore', sw.includes("szdq-web-play-v18") && sw.includes('./src/sim.js') && sw.includes('./src/hud.js') && sw.includes("req.mode === 'navigate'") && sw.includes('network-first-v18-core'), 'cache=szdq-web-play-v18');
  ck('dom.microFeedbackElementAnd48pxTouchTargetPresent', html.includes('id="event-micro-feedback"') && html.includes('.ev-micro') && html.includes('min-height: 48px'), 'ev-micro-feedback & min-height:48px');
}

const report = {
  pass: failures.length === 0 && pass > 0,
  passedCount: pass,
  totalCount: pass + failures.length,
  failedCount: failures.length,
  failures,
  metrics: { ...metrics, isolatedMicroCallsVerified: totalMicroCallsVerified },
  checks: checkRows,
  note: '纯 Node 零浏览器测试：直接驱动线上 sim.js 与真实 Config/Events/*.json，验证 W4 微应对与 listeners 白名单总线。'
};
fs.writeFileSync(path.join(outDir, 'micro-responses-node-report.json'), JSON.stringify(report, null, 2) + '\n', { encoding: 'utf8' });
// 确保 LF
const rp = path.join(outDir, 'micro-responses-node-report.json');
fs.writeFileSync(rp, fs.readFileSync(rp, 'utf8').replace(/\r\n/g, '\n'), 'utf8');

console.log('========================================');
console.log(`[micro-node] 通过 ${pass} / ${pass + failures.length}，失败 ${failures.length}`);
process.exit(report.pass ? 0 : 1);
