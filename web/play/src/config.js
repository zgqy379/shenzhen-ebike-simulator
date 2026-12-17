// 数据层：从 game/Assets/Config 读取同一套 JSON（与团结引擎端共源），
// 读取失败时回落到需求文档基准值，保证 Web 端离线/独立部署也能玩。
const CONFIG_ROOT = new URL('../../game/Assets/Config/', location.href).href;

const FALLBACK = {
  maxSpeedKmh: 25,
  accelTime0to20s: 4.5,
  brakeDistance20DryM: 3.2,
  minTurnRadiusM: 1.8,
  maxLeanDeg: 18,
  scrapeStunSeconds: 0.6,
  batteryPer100mPercent: 1,
  batteryStartPercent: 40,
  batteryEcoModeThreshold: 15,
  batteryEcoModeSpeedLimitKmh: 15,
  clockStart: '18:00',
  walletStartYuan: 50,
  statusStart: 70
};

async function fetchJson(path) {
  const res = await fetch(new URL(path, CONFIG_ROOT), { cache: 'no-store' });
  if (!res.ok) throw new Error(`${path}: HTTP ${res.status}`);
  return res.json();
}

function itemsToMap(doc) {
  const m = {};
  for (const it of doc.items || []) if (it && it.key) m[it.key] = it.value;
  return m;
}

// 事件后果兜底（数值以 game/Assets/Config/Tuning/event_outcomes.json 与 Rules/penalties.json 为准）
export const EVENT_OUTCOME_FALLBACK = {
  T01: { status: 0, wallet: 0, time: 0 },
  T02: { status: 0, wallet: 0, time: 0 },
  T03: { status: 0, wallet: 0, time: 0 },
  T04: { status: 0, wallet: 0, time: 0 },
  R01: { status: 0, wallet: -50, time: 0 },
  R02: { status: 0, wallet: -50, time: 0 },
  R05: { status: 0, wallet: 0, time: 0 },
  R06: { status: 0, wallet: -50, time: 0 },
  W01: { status: 0, wallet: 0, time: 0 },
  A05: { status: -10, wallet: 0, time: 0 },
  F01: { status: 5, wallet: 0, time: 0 },
  F02: { status: 3, wallet: 0, time: 0 }
};

export async function loadGameConfig() {
  const diag = { sources: [], errors: [] };
  const values = { ...FALLBACK };
  const events = {};
  let eventOutcomes = {};
  const penalties = {};

  async function grab(path, label) {
    try {
      const doc = await fetchJson(path);
      diag.sources.push(label);
      return doc;
    } catch (e) {
      diag.errors.push(String(e.message || e));
      return null;
    }
  }

  const [handfeel, core, outcomes, penaltiesDoc, spawnRules, eventIdsDoc] = await Promise.all([
    grab('Tuning/handfeel.json', 'Tuning/handfeel.json'),
    grab('Tuning/core_values.json', 'Tuning/core_values.json'),
    grab('Tuning/event_outcomes.json', 'Tuning/event_outcomes.json'),
    grab('Rules/penalties.json', 'Rules/penalties.json'),
    grab('Rules/event_spawn_rules.json', 'Rules/event_spawn_rules.json'),
    grab('Events/R01.json', 'Events/*.json')
  ]);

  if (handfeel) Object.assign(values, mapKnown(itemsToMap(handfeel), values));
  if (core) Object.assign(values, mapKnown(itemsToMap(core), values));

  if (outcomes) {
    for (const it of outcomes.items || []) {
      if (!it || !it.id) continue;
      eventOutcomes[it.id] = {
        status: typeof it.statusDelta === 'number' ? it.statusDelta : null,
        wallet: typeof it.walletDeltaYuan === 'number' ? it.walletDeltaYuan : null,
        time: typeof it.timeCostSeconds === 'number' ? it.timeCostSeconds : null,
        chronicleUnlock: it.chronicleUnlock || null,
        source: it.source || ''
      };
    }
  }
  if (penaltiesDoc) {
    for (const it of penaltiesDoc.items || []) {
      if (it && it.id) penalties[it.id] = it;
    }
  }

  // 逐事件读取 12 个 M1 事件（以 event_spawn_rules 中列出的 M1 事件 + 已知清单为准）
  const EVENT_IDS = ['T01', 'T02', 'T03', 'T04', 'R01', 'R02', 'R05', 'R06', 'W01', 'A05', 'F01', 'F02'];
  await Promise.all(EVENT_IDS.map(async (id) => {
    const doc = await grab(`Events/${id}.json`, `Events/${id}.json`);
    if (doc) events[id] = doc;
  }));

  const cfg = {
    diag,
    raw: values,
    maxSpeedKmh: values.maxSpeedKmh,
    accelTime0to20s: values.accelTime0to20s,
    brakeDistance20DryM: values.brakeDistance20DryM,
    minTurnRadiusM: values.minTurnRadiusM,
    maxLeanDeg: values.maxLeanDeg,
    scrapeStunSeconds: values.scrapeStunSeconds,
    batteryPer100mPercent: values.batteryPer100mPercent,
    batteryStartPercent: values.batteryStartPercent,
    batteryEcoModeThreshold: values.batteryEcoModeThreshold,
    batteryEcoModeSpeedLimitKmh: values.batteryEcoModeSpeedLimitKmh,
    clockStart: values.clockStart,
    walletStartYuan: typeof values.walletStartYuan === 'number' ? values.walletStartYuan : 50,
    statusStart: typeof values.statusStart === 'number' ? values.statusStart : 70,
    events,
    eventOutcomes,
    penalties,
    spawnRules: spawnRules ? spawnRules.items || [] : [],
    tide: 0.4 // 1 game minute per real second（与 web 实验台 time-advance 的 1x 口径一致）
  };
  return cfg;
}

function mapKnown(src, dest) {
  const out = {};
  for (const k of Object.keys(dest)) if (k in src && src[k] != null) out[k] = src[k];
  return out;
}

// 事件选择后果表（数值来自配置 + 需求 4.4 的假设值，假设值统一标注）
// 返回 { label, result, effect: {status,wallet,time}, text, toastKind, visual }
export function getChoiceOutcomes(eventId, doc) {
  const choices = (doc && doc.choices) || [];
  const table = {
    R01: [
      { status: 0, wallet: -50, time: 12, text: '靠边停车接受检查。无人机嗡地一声停在头顶，罚了 50 元。', kind: 'bad', visual: 'drone' },
      { status: -10, wallet: -50, time: 25, text: '你拧把想跑，无人机一路跟着，前面路口被铁骑拦下。罚款 50，心态 -10。', kind: 'bad', visual: 'drone' }
    ],
    R02: [
      { status: 0, wallet: -50, time: 12, text: '配合出示了行驶记录，按最低档罚了 50 元。', kind: 'bad', visual: 'police' },
      { status: -3, wallet: 0, time: 18, text: '解释了两句，铁骑看你也不容易，口头提醒后放行。', kind: 'warn', visual: 'police' },
      { status: -12, wallet: -100, time: 20, text: '越说越僵，罚款加倍到 100，心态 -12。', kind: 'bad', visual: 'police' }
    ],
    R05: [
      { status: 0, wallet: 0, time: 6, text: '掉头回到非机动车道。多绕几米，心里踏实。', kind: 'good', visual: null },
      { status: -5, wallet: -50, time: 10, text: '硬着头皮继续走，前方路口被拦下，罚 50、心态 -5。', kind: 'bad', visual: 'police' }
    ],
    R06: [
      { status: -5, wallet: -50, time: 8, text: '逆行被逮个正着，罚款 50，心态 -5。', kind: 'bad', visual: 'police' }
    ],
    T02: [
      { status: 0, wallet: 0, time: 0, text: '跟着车流一起挤出去，居然没擦到。', kind: 'good', visual: null },
      { status: 0, wallet: 0, time: 14, text: '留在停止线后等队列走完，损失 14 秒。', kind: 'warn', visual: null },
      { status: -12, wallet: 0, time: 10, text: '抢行被夹在车缝里，剐蹭了一下，心态 -12。', kind: 'bad', visual: null }
    ],
    T03: [
      { status: 0, wallet: 0, time: 0, text: '往右让了一把，对方贴着护栏过去了。', kind: 'good', visual: null },
      { status: 0, wallet: 0, time: 0, text: '按了两声喇叭，对面减速靠边了。', kind: 'good', visual: null },
      { status: -15, wallet: 0, time: 15, text: '对冲摔车了。人没事，车把歪了，心态 -15。', kind: 'bad', visual: 'crash' }
    ],
    T04: [
      { status: -3, wallet: 0, time: 0, text: '借机动车道绕过去，心惊胆战但没被拍。', kind: 'warn', visual: null },
      { status: 0, wallet: 0, time: 20, text: '老老实实等车主挪车，损失 20 秒。', kind: 'warn', visual: null },
      { status: -8, wallet: 0, time: 6, text: '从人行道挤过去蹭到了路人，被骂了两句，心态 -8。', kind: 'bad', visual: null }
    ],
    A05: [
      { status: -10, wallet: 0, time: 0, text: '按了喇叭，水还是溅了一裤腿。心态 -10。', kind: 'bad', visual: 'splash' },
      { status: -10, wallet: 0, time: 0, text: '算了，忍了。湿袜子贴着脚踝，心态 -10。', kind: 'bad', visual: 'splash' }
    ],
    W01: [
      { status: -2, wallet: 0, time: 0, text: '雨突然大起来。穿上雨衣，视线变差，刹车距离 ×1.4。', kind: 'warn', visual: 'rain' },
      { status: -2, wallet: 0, time: 0, text: '雨突然大起来。找个屋檐躲了两分钟，心态 -2。', kind: 'warn', visual: 'rain' }
    ],
    T01: [],
    F01: [],
    F02: []
  };
  const list = table[eventId] || [];
  return { choices, list };
}

export const WEATHER_LABELS = {
  'night-rain': '雨夜霓虹',
  'dusk-wet': '黄昏雨后',
  'day-clear': '晴日街景',
  'dusk-to-night': '黄昏→入夜',
  'storm': '暴雨'
};