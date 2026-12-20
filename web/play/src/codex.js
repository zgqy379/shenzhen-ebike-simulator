// 街坊见闻录 · 骑出来的城市见闻（2026-12-20 生态与体量补强）
// 事件产出 45 条见闻 + 这里 25 条「骑过、买过、熬过」自动解锁的见闻 = 见闻录总池 70 条（对齐需求 M3「见闻录 60+」的内容体量）。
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

export const CODEX_ENTRIES = [
  ...CODEX_SECTION, ...CODEX_SHOPS, ...CODEX_SEASONS, ...CODEX_TIMES, ...CODEX_CONDITIONS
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
  return out;
}