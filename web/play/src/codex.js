// 街坊见闻录 · 骑出来的城市见闻（2026-12-20 生态与体量补强；2026-12-21 全程线长局专属见闻 +8；2026-12-20 内容深度补强 +2 心愿见闻）
// 事件产出 65 条见闻 + 这里 25 条「骑过、买过、熬过」自动解锁的见闻 + 10 条全程线长局专属（6 趟 + 六天气 + 六趟 5.6 km + 三愿/六愿）= 见闻录总池 100 条。
// 本模块只做纯规则判定，不碰 DOM / Three.js；状态累积与事件派发在 sim.js。
export const CODEX_SECTION = [
  { id: 'sec-S1', title: '写字楼园区出口', category: '路段', hint: '骑过 S1 园区出口' },
  { id: 'sec-S2', title: '辅道上的公交站', category: '路段', hint: '骑过 S2 商务区辅道' },
  { id: 'sec-S3', title: '三分离主干道', category: '路段', hint: '骑过 S3 主干道' },
  { id: 'sec-S4', title: '推着电鸡逛步行街', category: '路段', hint: '推车走过 S4 步行街' },
  { id: 'sec-S5', title: '深巷尽头的家', category: '路段', hint: '骑进 S5 城中村深巷' }
];

export const CODEX_SHOPS = [
  { id: 'shop-sugar', title: '味道·老街糖水铺', category: '味道', hint: '在「老街糖水铺」买一份糖水' },
  { id: 'shop-tea', title: '味道·手打柠檬茶', category: '味道', hint: '在「手打柠檬茶」买一杯饮料' },
  { id: 'shop-ball', title: '味道·潮汕牛肉丸', category: '味道', hint: '在「潮汕牛肉丸」吃一碗' },
  { id: 'shop-rice', title: '味道·隆江猪脚饭', category: '味道', hint: '在「隆江猪脚饭」吃一顿' },
  { id: 'shop-noodle', title: '味道·肠粉王', category: '味道', hint: '在「肠粉王」买一份肠粉' },
  { id: 'shop-conv', title: '味道·24H 便利店', category: '味道', hint: '在「24H 便利店」买点东西' },
  { id: 'shop-bbq', title: '味道·不夜城烧烤', category: '味道', hint: '在「不夜城烧烤」买一份夜宵' }
];

export const CODEX_SEASONS = [
  { id: 'season-spring', key: 'spring', title: '春天·回南天的风', category: '天时' },
  { id: 'season-summer', key: 'summer', title: '夏天·黏糊糊的晚风', category: '天时' },
  { id: 'season-autumn', key: 'autumn', title: '秋天·干爽的夜', category: '天时' },
  { id: 'season-winter', key: 'winter', title: '冬天·把手缩进袖口', category: '天时' }
];

export const CODEX_TIMES = [
  { id: 'time-day', key: 'day', title: '白天·日头下的通勤', category: '天时' },
  { id: 'time-golden', key: 'golden', title: '黄昏·金色时刻', category: '天时' },
  { id: 'time-blue', key: 'blue', title: '蓝调时刻', category: '天时' },
  { id: 'time-night', key: 'night', title: '夜晚·路灯亮起', category: '天时' },
  { id: 'time-late', key: 'late', title: '深夜·城市安静下来', category: '天时' }
];

export const CODEX_CONDITIONS = [
  { id: 'cond-clear', key: 'clear', title: '晴天骑车最舒服', category: '天时' },
  { id: 'cond-cloudy', key: 'cloudy', title: '多云·不晒的一天', category: '天时' },
  { id: 'cond-rain', keys: ['light-rain', 'storm', 'thunder', 'typhoon'], title: '雨天骑行', category: '天时' },
  { id: 'cond-humid', key: 'humid', title: '回南天·墙在流汗', category: '天时' }
];

// 全程线（6 趟 × 937 m = 800 m 主线 + 137 m 延伸段，共 5622 m 长局）专属见闻：只有跑长局才会解锁，给 20–35 分钟长线一个独立收集目标
const longLegDone = (st, n) => !!(st && st.long && (st.legsCompleted || 0) >= n);
export const CODEX_LONG = [
  { id: 'long-leg1', title: '全程·下班出发', category: '全程', hint: '全程线第 1 趟到站', check: (st) => longLegDone(st, 1) },
  { id: 'long-leg2', title: '全程·云起绕路', category: '全程', hint: '全程线第 2 趟到站', check: (st) => longLegDone(st, 2) },
  { id: 'long-leg3', title: '全程·黄昏落雨', category: '全程', hint: '全程线第 3 趟到站', check: (st) => longLegDone(st, 3) },
  { id: 'long-leg4', title: '全程·蓝调暴雨', category: '全程', hint: '全程线第 4 趟到站', check: (st) => longLegDone(st, 4) },
  { id: 'long-leg5', title: '全程·入夜雷暴', category: '全程', hint: '全程线第 5 趟到站', check: (st) => longLegDone(st, 5) },
  { id: 'long-leg6', title: '全程·台风前收工', category: '全程', hint: '全程线第 6 趟到站', check: (st) => longLegDone(st, 6) },
  { id: 'long-weather', title: '全程·六种天气走一遭', category: '全程', hint: '全程线里经历晴、多云、小雨、暴雨、雷暴、台风前', check: (st) => !!(st && st.long && new Set(st.longWeathers || []).size >= 6) },
  { id: 'long-all', title: '全程·六趟 5.6 km 骑完', category: '全程', hint: '全程线 6 趟全部骑完到家', check: (st) => !!(st && st.long && (st.legsCompleted || 0) >= 6) },
  // 归人六愿（2026-12-20）：长局每趟一个可选顺路心愿；完成 3 件 / 6 件各解锁一条见闻
  { id: 'long-wish3', title: '全程·三愿得偿', category: '全程', hint: '全程线里完成至少 3 件顺路心愿', check: (st) => !!(st && st.long && (st.wishesDone || []).length >= 3) },
  { id: 'long-wish6', title: '全程·六愿皆成', category: '全程', hint: '全程线里把 6 件顺路心愿全部完成', check: (st) => !!(st && st.long && (st.wishesDone || []).length >= 6) }
];

export const CODEX_ENTRIES = [
  ...CODEX_SECTION, ...CODEX_SHOPS, ...CODEX_SEASONS, ...CODEX_TIMES, ...CODEX_CONDITIONS, ...CODEX_LONG
];

// 在某个季节 / 时段 / 天气里连续骑够 20 秒才解锁（避免切换气候的瞬间刷条）
export const CODEX_DWELL_SECONDS = 20;
const SHOP_ID_BY_CODEX = { 'shop-sugar': 'sugar', 'shop-tea': 'tea', 'shop-ball': 'ball', 'shop-rice': 'rice', 'shop-noodle': 'noodle', 'shop-conv': 'conv', 'shop-bbq': 'bbq' };

// 纯函数：返回此刻新满足条件的见闻条目。env = { climate: {season,time,condition}|null, accum: { season:{}, time:{}, condition:{} } }
export function evaluateCodex(st, env = {}) {
  const out = [];
  const have = (title) => Array.isArray(st.chronicle) && st.chronicle.includes(title);
  const visited = st.visitedSections || [];
  const shops = st.shopsVisited || [];
  for (const e of CODEX_SECTION) {
    const sid = e.id.slice(4);
    if (visited.includes(sid) && !have(e.title)) out.push(e);
  }
  for (const e of CODEX_SHOPS) {
    if (shops.includes(SHOP_ID_BY_CODEX[e.id]) && !have(e.title)) out.push(e);
  }
  const acc = env.accum || {};
  const dwell = (bucket, key) => ((acc[bucket] && acc[bucket][key]) || 0) >= CODEX_DWELL_SECONDS;
  for (const e of CODEX_SEASONS) if (dwell('season', e.key) && !have(e.title)) out.push(e);
  for (const e of CODEX_TIMES) if (dwell('time', e.key) && !have(e.title)) out.push(e);
  for (const e of CODEX_CONDITIONS) {
    const keys = e.keys || [e.key];
    if (keys.some((k) => dwell('condition', k)) && !have(e.title)) out.push(e);
  }
  for (const e of CODEX_LONG) {
    if (typeof e.check === 'function' && e.check(st) && !have(e.title)) out.push(e);
  }
  return out;
}