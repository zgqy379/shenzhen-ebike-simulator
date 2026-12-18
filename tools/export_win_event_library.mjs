// 把 Web 成品线 web/play/src/events46.js 的 46 条扩展事件（事件、选择、后果、上下文规则、事件池、
// 默认选择、轮换表、各段间隔）导出为 Windows/引擎侧公共 JSON：
//   game/Assets/Config/Rules/events_library.json
// 口径与 Web 完全一致（键名沿用 events46.js 的短名 status/wallet/time/kind/visual/chronicle/battery/batterySet/spend/climate），
// 不增删字段、不改数值；12 条 M1 事件只记 id（定义由 game/Assets/Config/Events/*.json 提供，运行时合并成 58 条）。
// 用法：node tools/export_win_event_library.mjs
import { EXTRA_EVENTS, EXTRA_OUTCOMES, EXTRA_AUTO, EXTRA_DEFAULT_CHOICE, EVENT_CONTEXT, SECTION_EVENT_POOLS } from '../web/play/src/events46.js';
import { writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const OUT = path.join(HERE, '..', 'game', 'Assets', 'Config', 'Rules', 'events_library.json');

export const M1_EVENTS = ['T01', 'T02', 'T03', 'T04', 'R01', 'R02', 'R05', 'R06', 'W01', 'A05', 'F01', 'F02'];
export const EVENT_CYCLE = ['R01', 'T03', 'T02', 'W01', 'T04', 'A05', 'F01', 'F02', 'T01', 'R06', 'R02', 'R05'];
export const DEFAULT_CHOICE = { R01: 0, R02: 0, R05: 0, T02: 1, T03: 0, T04: 1, A05: 1, W01: 1, ...EXTRA_DEFAULT_CHOICE };
export const INTERVALS = { S1: [10, 15], S2: [8, 12], S3: [6, 9], S4: [8, 12], S5: [8, 12] };

const events = [];
for (const [id, doc] of Object.entries(EXTRA_EVENTS)) {
  const hasChoices = Array.isArray(doc.choices) && doc.choices.length > 0;
  const outcomes = hasChoices ? EXTRA_OUTCOMES[id] : [EXTRA_AUTO[id]];
  if (!outcomes || outcomes.some(o => !o)) throw new Error(`${id}: 缺后果（choices=${hasChoices}）`);
  if (hasChoices && outcomes.length !== doc.choices.length) throw new Error(`${id}: 后果数 ${outcomes.length} ≠ 选项数 ${doc.choices.length}`);
  events.push({
    id,
    name: doc.name,
    category: doc.category,
    categoryLabel: doc.categoryLabel,
    trigger: (doc.trigger && doc.trigger.conditions && doc.trigger.conditions[0]) || '',
    subtitle: (doc.feedback && doc.feedback.subtitle) || '',
    durationSeconds: doc.durationSeconds || null,
    mode: hasChoices ? 'choice' : 'auto',
    choices: hasChoices ? doc.choices.map((c, i) => ({ id: `${id}-C${i + 1}`, label: c.label, consequence: c.consequence })) : [],
    outcomes
  });
}

const allIds = new Set([...M1_EVENTS, ...events.map(e => e.id)]);
for (const key of Object.keys(EVENT_CONTEXT)) if (!allIds.has(key)) throw new Error(`EVENT_CONTEXT ${key} 不在事件库`);
for (const [sec, pool] of Object.entries(SECTION_EVENT_POOLS)) for (const id of pool) if (!allIds.has(id)) throw new Error(`pools ${sec} 引用了未知事件 ${id}`);
for (const id of Object.keys(DEFAULT_CHOICE)) if (!allIds.has(id)) throw new Error(`defaultChoice ${id} 不在事件库`);

const lib = {
  schemaVersion: 1,
  generatedBy: 'tools/export_win_event_library.mjs（P3 Windows 同步 Web 成品线 · 事件库 58）',
  source: 'web/play/src/events46.js（EXTRA_EVENTS / EXTRA_OUTCOMES / EXTRA_AUTO / EXTRA_DEFAULT_CHOICE / EVENT_CONTEXT / SECTION_EVENT_POOLS）+ web/play/src/sim.js（DEFAULT_CHOICE / EVENT_CYCLE / scheduleNext）',
  note: '46 条扩展事件（webExtended）+ 12 条 M1 事件（m1Events，定义见 Config/Events/*.json）= 58。键名与 Web 一致；Windows 侧 RideEventScheduler/EndingEvaluator 读本文件。',
  m1Events: M1_EVENTS,
  eventCount: allIds.size,
  extensionCount: events.length,
  events,
  context: EVENT_CONTEXT,
  pools: SECTION_EVENT_POOLS,
  defaultChoice: DEFAULT_CHOICE,
  eventCycle: EVENT_CYCLE,
  intervals: INTERVALS
};

writeFileSync(OUT, JSON.stringify(lib, null, 2) + '\n', 'utf8');
console.log(`wrote ${OUT}: events=${events.length} m1=${M1_EVENTS.length} total=${allIds.size} context=${Object.keys(EVENT_CONTEXT).length} pools=${Object.keys(SECTION_EVENT_POOLS).map(k => k + ':' + SECTION_EVENT_POOLS[k].length).join(' ')}`);