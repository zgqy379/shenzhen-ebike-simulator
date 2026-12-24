// 确定性游戏模拟（与渲染/DOM 解耦）。
// 固定步长由 main.js 以 1/60 s 调用 step(dt, input)；本文件内所有数值来自 game/Assets/Config（由 config.js 读入）
// 或需求文档 5.3 / 4.2 / 4.4 基准值，且带明确出处。
import { getChoiceOutcomes } from './config.js';
import { EXTRA_EVENTS, EXTRA_OUTCOMES, EXTRA_AUTO, EXTRA_DEFAULT_CHOICE, SECTION_EVENT_POOLS, eventMatchesClimate } from './events46.js';
import { CODEX_ENTRIES, evaluateCodex } from './codex.js';
import { timeOfDayAt } from './climate.js';

// Web 五段路线（需求 6.2 五段结构在 800 m 上压缩呈现）：S1 园区出口 → S2 商务区辅道 → S3 主干道三分离 → S4 电子市场步行街（禁行，只能推行）→ S5 城中村深巷到家
export const SECTIONS = [
  { id: 'S1', name: '写字楼园区出口', zNear: 46, zFar: -60, limitKmh: 10, hint: '园区路 · 限速 10' },
  { id: 'S2', name: '商务区辅道', zNear: -60, zFar: -220, limitKmh: 25, hint: '辅道 · 公交站' },
  { id: 'S3', name: '主干道三分离', zNear: -220, zFar: -520, limitKmh: 25, hint: '三分离 · 天桥与无人机' },
  { id: 'S4', name: '电子市场步行街', zNear: -520, zFar: -660, limitKmh: 6, push: true, hint: '步行街 · 请下车推行' },
  { id: 'S5', name: '城中村深巷', zNear: -660, zFar: -758, limitKmh: 10, xMin: -8.05, xMax: -5.65, hint: '深巷 · 家就在前面' }
];
export function sectionAt(z, long = false) {
  if (long) return longSectionAt(z);
  for (const s of SECTIONS) if (z > s.zFar && z <= s.zNear) return s;
  return SECTIONS[SECTIONS.length - 1];
}

export const ROUTE = {
  startZ: 42,
  endZ: -758,
  length: 800,
  startX: -7.15,
  bikeLaneL: -8.15,
  bikeLaneR: -5.75,
  roadMaxX: 7.3,
  laneCenterX: -7.0
};

// 长局 5.6 km 连续路线（2026-12-21）：不再每趟跳回 S1 拼 6 次，而是 6 个 937 m 街区首尾相接、
// 从车公庙一路连续骑到白石洲（z 从 42 连续递减到 -5580，总长 5622 m；每 937 m 切换一个街区/天气/叙事段落）。
// 旧延伸段常量保留导出仅做兼容（已不再单独计算），新口径以 LONG_START_Z / LONG_END_Z / LONG_DISTRICTS 为准。
export const LONG_EXT_M = 137;
export const LONG_EXT_Z_END = ROUTE.endZ - LONG_EXT_M; // 旧值 -895（现为第 1→2 街区边界）
export const LONG_LEG_LENGTH = 937; // 每街区 937 m
export const LONG_LAPS = 6;
export const LONG_TOTAL_LENGTH = LONG_LEG_LENGTH * LONG_LAPS; // 5622 m ≈ 5.6 km
export const LONG_START_Z = ROUTE.startZ; // 42
export const LONG_END_Z = LONG_START_Z - LONG_TOTAL_LENGTH; // -5580
export const LONG_CLOCK_SCALE = 0.2; // 1 现实秒 = 0.2 游戏分钟（短线仍为 1 秒 = 1 分钟）
export const LONG_HOME_DEADLINE = 23 * 3600; // 长局「准点到家」放宽到 23:00（短线仍为 19:30）
// 2026-12-23 规则真实性修正：跨街区不再白送 +35% 电 / +4 心态（保留导出名兼容读取方，值置 0）。
// 需求 3.2 主角下班起始电量 40%（不变）；电量恢复只能找换电柜付费换电。
export const LONG_LEG_BATTERY_BONUS = 0;
export const LONG_LEG_STATUS_BONUS = 0;
export const BATTERY_SWAP_COST_YUAN = 8;
export const PUSH_WALK_SPEED_KMH = 4.0;

// 连续路线 6 段叙事（内部仍用 leg 1..6 表示当前所在街区段，UI 统一称「第 N 段」；段与段之间不重置位置，只路过换电站补给）
export const LONG_LEGS = [
  { leg: 1, title: '第 1 段 · 车公庙出发', sub: '从科苑路园区出来，汇入深南辅道一路向西。5.6 公里路，这才刚开始。', condition: 'clear', weatherLabel: '晴', tag: '车公庙出发',
    wish: { id: 'wish-sugar', title: '给阿婆捧个场', hint: '在「老街糖水铺」买一份', kind: 'buy', shop: 'sugar', reward: 3, done: '糖水还温着，阿婆多给了一勺芝麻糊。' } },
  { leg: 2, title: '第 2 段 · 农林路晚高峰', sub: '天桥下全是下班的车流。小林打电话来，托你顺路带杯柠檬茶。', condition: 'cloudy', weatherLabel: '多云', tag: '农林路晚高峰',
    wish: { id: 'wish-tea', title: '帮小林带杯柠檬茶', hint: '在「农林路·手打柠檬茶」买一杯', kind: 'buy', shop: 'tea', reward: 3, done: '小林在电话那头喊：“到了请我喝奶茶！”' } },
  { leg: 3, title: '第 3 段 · 华强北落雨', sub: '雨点敲在电子市场的雨棚上，华强北的灯先亮了。', condition: 'light-rain', weatherLabel: '小雨', tag: '华强北落雨',
    wish: { id: 'wish-ball', title: '落雨天吃口热的', hint: '在「华强北·潮汕牛肉丸」买一碗热汤', kind: 'buy', shop: 'ball', reward: 3, done: '一碗热汤下肚，雨点敲在棚布上都顺耳了。' } },
  { leg: 4, title: '第 4 段 · 侨城东蓝调暴雨', sub: '一场急雨把侨城东大道浇成镜子，涵洞前积了水，走高基带才稳。', condition: 'storm', weatherLabel: '暴雨', tag: '侨城东蓝调暴雨',
    wish: { id: 'wish-safe', title: '暴雨里稳稳穿过', hint: '这一段不摔车、不被罚', kind: 'safe', reward: 3, done: '雨幕里一路没摔没罚，你给自己比了个大拇指。' } },
  { leg: 5, title: '第 5 段 · 沙尾夜市雷暴', sub: '雷声压过楼顶，沙尾夜市支起雨棚，还有一段路才到家。', condition: 'thunder', weatherLabel: '雷暴', tag: '沙尾夜市雷暴',
    wish: { id: 'wish-conv', title: '入夜去便利店补给', hint: '在「沙尾·24H 便利店」买点热的', kind: 'buy', shop: 'conv', reward: 3, done: '夜班店员递来热豆浆：“雷这么大，慢点骑啊。”' } },
  { leg: 6, title: '第 6 段 · 白石洲台风前', sub: '风起来了，雨点变稀。穿过白石洲的握手楼深巷，家就在前面。', condition: 'typhoon', weatherLabel: '台风前', tag: '白石洲台风前',
    wish: { id: 'wish-home', title: '带着好心情收工', hint: '23:00 前到家，心态不低于 80', kind: 'home', minStatus: 80, reward: 3, done: '推开门的那一刻，屋里的灯还亮着。' } }
];
LONG_LEGS[0].leg = 1;

// 长局 6 个街区的完整路线档案（连续路线，非重复拼接）：每段 937 m，有独立街名、地标、店铺、事件焦点与起止 z。
export const LONG_ROUTE_SEGMENTS = [
  { leg: 1, segName: '车公庙·深南辅道', landmark: '彩田立交环岛', detour: '沿立交辅道直行', shop: 'sugar', focus: ['T01', 'F01', 'F02'], lengthM: LONG_LEG_LENGTH, startZ: 42, endZ: -895, note: '晴日傍晚，从园区汇入深南辅道' },
  { leg: 2, segName: '农林路·晚高峰', landmark: '山姆路口人行天桥', detour: '天桥下穿辅道', shop: 'tea', focus: ['T02', 'T04', 'R05'], lengthM: LONG_LEG_LENGTH, startZ: -895, endZ: -1832, note: '多云晚高峰，穿过天桥与仓储超市' },
  { leg: 3, segName: '华强北·电子市场', landmark: '华强北牌坊与雨棚街', detour: '牌坊下推车穿过步行街', shop: 'ball', focus: ['W01', 'A05', 'T03'], lengthM: LONG_LEG_LENGTH, startZ: -1832, endZ: -2769, note: '小雨敲棚，电子市场霓虹亮起' },
  { leg: 4, segName: '侨城东大道·涵洞高基', landmark: '积水涵洞与高架桥', detour: '涵洞旁高基带绕行', shop: 'rice', focus: ['W01', 'R01', 'R05'], lengthM: LONG_LEG_LENGTH, startZ: -2769, endZ: -3706, note: '蓝调暴雨，走高基带穿过积水涵洞' },
  { leg: 5, segName: '沙尾路·雷暴夜市', landmark: '沙尾夜市牌坊与烧烤排档', shop: 'conv', detour: '夜市棚区慢行', focus: ['R02', 'R06', 'T03'], lengthM: LONG_LEG_LENGTH, startZ: -3706, endZ: -4643, note: '雷暴入夜，夜市棚区灯火通明' },
  { leg: 6, segName: '白石洲·台风深巷', landmark: '村口大榕树与握手楼深巷', shop: 'bbq', detour: '深巷直插到楼下', focus: ['F02', 'F01'], lengthM: LONG_LEG_LENGTH, startZ: -4643, endZ: -5580, note: '风起雨稀，穿过深巷就到家' }
];
export const LONG_DISTRICTS = LONG_ROUTE_SEGMENTS;
export function routeSegmentForLeg(leg) { return LONG_ROUTE_SEGMENTS[Math.max(0, Math.min(LONG_ROUTE_SEGMENTS.length - 1, leg - 1))] || null; }

// 连续路线街区定位：按 z 落到 6 个 937 m 街区之一（z=42 → 1；z=-5580 → 6）
export function longDistrictAt(z) {
  const idx = Math.max(0, Math.min(LONG_LAPS - 1, Math.floor((LONG_START_Z - z) / LONG_LEG_LENGTH)));
  return LONG_ROUTE_SEGMENTS[idx];
}
// 长局各街区内部的可玩规则分区：D1 保留 S1–S5 规则并把 S5 延伸到 -895；D2–D6 各不相同（限速/步行街推行/涵洞窄道/夜市慢行/深巷收窄）。
const L_S = (id, district, name, limitKmh, pool, extra = {}) => ({ id, district, name, limitKmh, pool, hint: `${name} · 限速 ${limitKmh}`, ...extra });
const LONG_ZONE_D2 = L_S('D2', 2, '农林路晚高峰', 25, 'S3');
const LONG_ZONE_D3A = L_S('D3a', 3, '华强北电子市场街', 25, 'S2');
const LONG_ZONE_D3B = L_S('D3b', 3, '华强北步行街', 6, 'S4', { push: true, hint: '步行街 · 请下车推行' });
const LONG_ZONE_D3C = L_S('D3c', 3, '华强北雨棚街', 25, 'S3');
const LONG_ZONE_D4A = L_S('D4a', 4, '侨城东大道', 25, 'S3');
const LONG_ZONE_D4B = L_S('D4b', 4, '涵洞高基段', 15, 'S2', { xMin: -7.85, xMax: -5.55, hint: '涵洞高基 · 慢行 15' });
const LONG_ZONE_D4C = L_S('D4c', 4, '侨城东高架下', 25, 'S3');
const LONG_ZONE_D5 = L_S('D5', 5, '沙尾路夜市', 15, 'S2', { hint: '夜市慢行 · 限速 15' });
const LONG_ZONE_D6A = L_S('D6a', 6, '白石洲村口', 15, 'S5', { hint: '村口 · 限速 15' });
const LONG_ZONE_D6B = L_S('D6b', 6, '白石洲深巷', 10, 'S5', { xMin: -8.05, xMax: -5.65, hint: '深巷 · 家就在前面' });
export function longSectionAt(z) {
  if (z > -895) {
    if (z <= -660) return { ...SECTIONS[4], zFar: -895, district: 1, pool: 'S5' };
    const s = SECTIONS.find(x => z > x.zFar && z <= x.zNear) || SECTIONS[0];
    return { ...s, district: 1, pool: s.id };
  }
  if (z > -1832) return LONG_ZONE_D2;
  if (z > -2769) {
    if (z > -2180) return LONG_ZONE_D3A;
    if (z > -2360) return LONG_ZONE_D3B;
    return LONG_ZONE_D3C;
  }
  if (z > -3706) {
    if (z > -3220) return LONG_ZONE_D4A;
    if (z > -3460) return LONG_ZONE_D4B;
    return LONG_ZONE_D4C;
  }
  if (z > -4643) return LONG_ZONE_D5;
  if (z > -5200) return LONG_ZONE_D6A;
  return LONG_ZONE_D6B;
}

// 路边可互动店铺（沿 800 m 路线分布；x 为人行道侧，靠近路边减速后按 E 购买，需求 7 章「店铺外摆/互动」）
export const SHOP_SPOTS = [
  { id: 'sugar', name: '老街糖水铺', item: '芝麻糊', z: -22, cost: 5, status: 6, clock: 4, side: 'L' },
  { id: 'tea', name: '手打柠檬茶', item: '柠檬茶', z: -132, cost: 6, status: 6, clock: 4, side: 'L' },
  { id: 'ball', name: '潮汕牛肉丸', item: '牛肉丸汤', z: -248, cost: 10, status: 8, clock: 6, side: 'R' },
  { id: 'rice', name: '隆江猪脚饭', item: '猪脚饭', z: -362, cost: 15, status: 12, clock: 10, side: 'L' },
  { id: 'noodle', name: '肠粉王', item: '鸡蛋肠粉', z: -478, cost: 8, status: 7, clock: 5, side: 'L' },
  { id: 'conv', name: '24H 便利店', item: '热豆浆', z: -596, cost: 4, status: 5, clock: 3, side: 'R' },
  { id: 'bbq', name: '不夜城烧烤', item: '烤肠', z: -704, cost: 6, status: 6, clock: 4, side: 'L' }
];
// 迭代 3（P&S-07）：每家店提供 2–3 个商品档位（主食 / 小吃 / 饮料），不同价格、心态与耗时权衡
const SHOP_GOODS = {
  sugar: [{ tier: '小吃', item: '芝麻糊', cost: 5, status: 6, clock: 4 }, { tier: '饮料', item: '杨枝甘露', cost: 8, status: 8, clock: 5 }],
  tea: [{ tier: '饮料', item: '手打柠檬茶', cost: 6, status: 6, clock: 4 }, { tier: '小吃', item: '鸡蛋仔', cost: 7, status: 7, clock: 5 }],
  ball: [{ tier: '小吃', item: '牛肉丸汤', cost: 10, status: 8, clock: 6 }, { tier: '主食', item: '湿炒牛河', cost: 16, status: 12, clock: 10 }],
  rice: [{ tier: '主食', item: '隆江猪脚饭', cost: 15, status: 12, clock: 10 }, { tier: '小吃', item: '卤蛋', cost: 3, status: 3, clock: 2 }],
  noodle: [{ tier: '小吃', item: '鸡蛋肠粉', cost: 8, status: 7, clock: 5 }, { tier: '主食', item: '牛肉肠粉', cost: 12, status: 10, clock: 7 }, { tier: '饮料', item: '豆浆', cost: 3, status: 4, clock: 2 }],
  conv: [{ tier: '饮料', item: '热豆浆', cost: 4, status: 5, clock: 3 }, { tier: '小吃', item: '茶叶蛋', cost: 3, status: 4, clock: 2 }],
  bbq: [{ tier: '小吃', item: '烤肠', cost: 6, status: 6, clock: 4 }, { tier: '主食', item: '炒粉', cost: 12, status: 10, clock: 8 }, { tier: '饮料', item: '冰可乐', cost: 4, status: 4, clock: 2 }]
};
SHOP_SPOTS.forEach(s => { s.goods = SHOP_GOODS[s.id]; });

// 长局 5.6 km 连续路线上的店铺（沿 6 个街区分段分布，z 为全程连续坐标；不再集中在前 800 m）
export const LONG_SHOPS = [
  { id: 'sugar', name: '老街糖水铺', item: '芝麻糊', z: -22, cost: 5, status: 6, clock: 4, side: 'L', district: 1 },
  { id: 'tea', name: '农林路·手打柠檬茶', item: '柠檬茶', z: -1320, cost: 6, status: 6, clock: 4, side: 'L', district: 2 },
  { id: 'ball', name: '华强北·潮汕牛肉丸', item: '牛肉丸汤', z: -2420, cost: 10, status: 8, clock: 6, side: 'R', district: 3 },
  { id: 'rice', name: '侨城东·隆江猪脚饭', item: '猪脚饭', z: -3010, cost: 15, status: 12, clock: 10, side: 'L', district: 4 },
  { id: 'noodle', name: '沙尾·肠粉王', item: '鸡蛋肠粉', z: -3820, cost: 8, status: 7, clock: 5, side: 'L', district: 5 },
  { id: 'conv', name: '沙尾·24H 便利店', item: '热豆浆', z: -3990, cost: 4, status: 5, clock: 3, side: 'R', district: 5 },
  { id: 'bbq', name: '沙尾·不夜城烧烤', item: '烤肠', z: -4230, cost: 6, status: 6, clock: 4, side: 'L', district: 5 }
];
LONG_SHOPS.forEach(s => { s.goods = SHOP_GOODS[s.id] || SHOP_GOODS.conv; });
export function activeShops(st) { return st && st.long ? LONG_SHOPS : SHOP_SPOTS; }

// 需求 4.3 天气对手感的影响：晴 ×1.0，小雨 ×1.2，暴雨 ×1.4；路面湿滑同时影响视觉与刹车距离。
// dusk-to-night 为 S3「黄昏→入夜」连续时段：刹车倍率由 1.2 随游戏时钟渐变到 1.4（见 currentWeatherRule）。
export const WEATHER_RULES = {
  'night-rain': { label: '雨夜霓虹', short: '暴雨', brakeMul: 1.4, rainAmount: 0.88 },
  'dusk-wet': { label: '黄昏雨后', short: '小雨', brakeMul: 1.2, rainAmount: 0.22 },
  'day-clear': { label: '晴日街景', short: '晴', brakeMul: 1.0, rainAmount: 0.0 },
  'dusk-to-night': { label: '黄昏→入夜', short: '连续时段', brakeMul: 1.3, rainAmount: 0.55 }
};

// 事件首次触发时的默认选择（倒计时结束或玩家不操作时使用，取「最稳妥」项）
const DEFAULT_CHOICE = { R01: 0, R02: 0, R05: 0, T02: 1, T03: 0, T04: 1, A05: 1, W01: 1, ...EXTRA_DEFAULT_CHOICE };

const CHRONICLE_FALLBACK = {
  T01: '机动车道上的骑手',
  F02: '大厦亮灯'
};

// 事件顺序（S3 800 m 全量 12 事件轮转；触发间隔仍按 8–12 s；高压后再进下一轮）
const EVENT_CYCLE = ['R01', 'T03', 'T02', 'W01', 'T04', 'A05', 'F01', 'F02', 'T01', 'R06', 'R02', 'R05'];

export function mulberry32(seed) {
  let a = seed >>> 0;
  return function () {
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export function formatClock(sec) {
  sec = ((Math.round(sec) % 86400) + 86400) % 86400;
  const h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60);
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`;
}

function parseClock(text, fallbackSec) {
  if (typeof text !== 'string') return fallbackSec;
  const m = /^(\d{1,2}):(\d{2})$/.exec(text.trim());
  if (!m) return fallbackSec;
  return (+m[1]) * 3600 + (+m[2]) * 60;
}

export function computeEnding(s) {
  // 需求 4.4 失败与结局优先级
  if (s.crashes >= 3) return {
    id: 'no-ride', title: '今天不宜骑车',
    sub: `${formatClock(s.clockSec)} 到家，车筐歪着，裤子破了两个洞。今天先这样吧。车停好，明天再骑慢一点。`
  };
  // 2026-12-20 可达性修复：两次罚款 = 100 元 > 起始 50 + 全部事件收入 40，钱包必为负；
  // 若「推车回家（钱包 <0）」先判，「罚款单」在当前数值下永远不可达。故被罚 ≥2 次优先判「罚款单」，
  // 「推车回家」仍覆盖 电量归零 / 单次罚款+消费致负 / 纯消费致负。
  if (s.fines >= 2) return {
    id: 'fines', title: '罚款单',
    sub: `一路被罚了 ${s.fines} 次。把车停好，你盯着手机里的扣款短信看了很久。明天还是老老实实靠右骑吧。`
  };
  if (s.battery <= 0 || s.wallet < 0) return {
    id: 'push-home', title: '推车回家',
    // W-11：钱包为负时明确说明是「罚款欠费」，而不是含糊的「钱包见底」
    sub: `${s.wallet < 0 ? (s.fines > 0 ? `一路罚款把钱包扣成了负数（欠 ¥${-s.wallet}）` : `钱包见底（欠 ¥${-s.wallet}）`) : '电量见底'}${s.battery <= 0 && s.wallet < 0 ? '，电量也耗尽了' : ''}。你推着车走完最后一段，楼道灯一闪一闪。推车的几百米比想象中长。`
  };
  if (s.status < 30) return {
    id: 'rough', title: '狼狈的一天',
    sub: `湿透的鞋、发麻的手、满脑子嗡嗡声。到家只想倒头就睡。热水器要等一会儿，先坐吧。`
  };
  const homeBy = s.long ? LONG_HOME_DEADLINE : 19.5 * 3600; // 长局六趟绕路，准点口径放宽到 23:00；短线保持 19:30
  if (s.status >= 60 && s.fines === 0 && s.clockSec <= homeBy && Array.isArray(s.chronicle) && s.chronicle.includes('夜宵局')) return {
    id: 'midnight-snack', title: '夜宵局',
    sub: `${formatClock(s.clockSec)} 到家。同事已经在村口烧烤摊占好位子，这一天的疲惫有地方放了。`
  };
  if (s.status >= 70 && s.fines === 0 && s.clockSec <= homeBy) return {
    id: 'decent', title: '体面的一天',
    sub: `${formatClock(s.clockSec)} 到家。没被罚，心态还在。把车推进楼道，充电器插上，今天也算体面收工。`
  };
  return {
    id: 'ordinary', title: '平凡的一天',
    sub: `${formatClock(s.clockSec)} 到家。普通的下班路，普通的深圳夜晚。路灯把影子拉得很长，楼下便利店的灯还亮着。`
  };
}

export function createSim(cfg, { seed = 20261217, weather = 'night-rain' } = {}) {
  const rnd = mulberry32(seed);
  // 合并 Web 扩展事件库（68 个）到 M1 配置源（12 个），共 80 个事件
  if (cfg && cfg.events) for (const [id, doc] of Object.entries(EXTRA_EVENTS)) if (!cfg.events[id]) cfg.events[id] = doc;
  const startClock = parseClock(cfg.clockStart, 18 * 3600);
  const st = {
    phase: 'ready', // ready | riding | finished
    weather,
    section: 'S1', pushing: false, r04Shown: false, visitedSections: ['S1'],
    x: ROUTE.startX, z: ROUTE.startZ, heading: 0, speed: 0, lean: 0,
    wheelAngle: 0, distance: 0, battery: cfg.batteryStartPercent, status: cfg.statusStart, steerSmooth: 0,
    wallet: cfg.walletStartYuan, clockSec: startClock, rideSec: 0,
    fines: 0, crashes: 0, stun: 0, invuln: 0,
    // W-14（R-01 复核）：违规触发的 R01/R06 每局各只触发一次，避免一直骑在机动车道/逆行时每 ~10 s 循环弹同一张卡并重复扣款
    offLaneTime: 0, wrongWayTime: 0, violationCooldown: 0, violationSeen: { R01: false, R06: false },
    eventsResolved: 0, chronicle: [], lastEventId: null, eventsSeen: [], eventTotal: Object.keys(cfg.events || {}).length,
    eco: false, finishedAt: null, shopsVisited: [], shopPrompt: null, purchased: 0,
    // 全程线（长局）字段：短线模式保持 long=false / leg=1 / totalDistance=800，不影响既有断言
    // 连续路线：district=当前街区 1..6；leg 同步表示当前段；无每趟重置/传送
    long: false, leg: 1, district: 1, totalLegs: 1, legsCompleted: 0, totalDistance: ROUTE.length, batterySwaps: 0, legSplits: [], longWeathers: [], longTimes: [],
    // 旧延伸段字段保留兼容（新连续路线不再使用 ext；extM 恒 0）
    ext: false, extM: 0,
    // 归人六愿（2026-12-20）：wishesDone = 已达成的愿望 id；legWishes = 每趟评估记录；legStart = 本趟起点累计值（用于判定本趟无罚/无摔）
    wishesDone: [], legWishes: [], legStart: { fines: 0, crashes: 0, purchased: 0 }
  };
  let eventTimer = 5.0;
  let eventCursor = 0;
  let autoEvents = true;
  let activeEvent = null; // { id, doc, choices, outcomes, timer, total, elapsed, slow, auto, bannerOnly }
  let banner = null;      // { uid, id, title, desc, timer, microResponses, microFeedback, usedMicroIds }（W4 微应对挂在非模态横幅窗口上）
  let bannerSeq = 0;
  let climateRule = null; // 组合气候规则（季节×时段×天气），存在时 st.weather='climate'，优先于 WEATHER_RULES
  let climateCtx = null;  // { season, time, condition } 用于事件自动轮换上下文过滤
  const listeners = { weather: [], climate: [], event: [], eventResolved: [], microResponse: [], toast: [], finish: [], crash: [], shopOpen: [], shopClose: [], batterySwap: [], codex: [], leg: [], section: [] };
  const on = (k, fn) => { if (listeners[k]) listeners[k].push(fn); };
  const emit = (k, ...a) => { for (const fn of listeners[k] || []) fn(...a); };

  // 见闻录第二类（2026-12-20）：按「在某季节/时段/天气里骑够 20 秒 / 买过某店 / 走过某段」自动解锁；累积器不持久化，随 reset 清零
  const codexAccum = { season: {}, time: {}, condition: {} };
  let codexTick = 0;
  function tickCodex(force = false) {
    if (!force && (codexTick += 1) % 15 !== 0) return; // 约每 15 帧（0.25 s）判定一次，开销可忽略
    const fresh = evaluateCodex(st, { climate: climateCtx, accum: codexAccum });
    for (const e of fresh) {
      if (st.chronicle.includes(e.title)) continue;
      st.chronicle.push(e.title);
      emit('codex', e);
      emit('toast', { text: `见闻录 +「${e.title}」`, kind: 'good', codex: true });
    }
  }
  function resetCodexAccum() { codexAccum.season = {}; codexAccum.time = {}; codexAccum.condition = {}; codexTick = 0; }

  function timeNorm() {
    // 18:00 → 19:15 视为黄昏入夜过渡（0→1），之后保持深夜
    return Math.max(0, Math.min(1, (st.clockSec - 18 * 3600) / (75 * 60)));
  }
  function currentWeatherRule() {
    if (st.weather === 'climate' && climateRule) return climateRule;
    const base = WEATHER_RULES[st.weather] || WEATHER_RULES['night-rain'];
    if (st.weather === 'dusk-to-night') {
      const t = timeNorm();
      return { ...base, brakeMul: 1.2 + 0.2 * t, rainAmount: 0.22 + 0.66 * t };
    }
    return base;
  }

  function reset(opts = {}) {
    if (opts.climateRule) { climateRule = opts.climateRule; climateCtx = opts.climateCtx || climateCtx; st.weather = 'climate'; }
    else if (opts.weather) { st.weather = opts.weather; climateRule = null; climateCtx = null; }
    const isLong = !!opts.long;
    Object.assign(st, {
      phase: 'ready', section: 'S1', pushing: false, r04Shown: false, visitedSections: ['S1'], x: ROUTE.startX, z: ROUTE.startZ, heading: 0, speed: 0, lean: 0,
      wheelAngle: 0, distance: 0, battery: cfg.batteryStartPercent, status: cfg.statusStart, steerSmooth: 0,
      wallet: cfg.walletStartYuan, clockSec: typeof opts.clockSec === 'number' ? opts.clockSec : startClock, rideSec: 0,
      fines: 0, crashes: 0, stun: 0, invuln: 0, offLaneTime: 0, wrongWayTime: 0, violationCooldown: 0, violationSeen: { R01: false, R06: false },
      eventsResolved: 0, chronicle: [], lastEventId: null, eventsSeen: [], eventTotal: Object.keys(cfg.events || {}).length, eco: false, finishedAt: null,
      shopsVisited: [], shopPrompt: null, purchased: 0,
      long: isLong, leg: 1, district: 1, totalLegs: isLong ? LONG_LAPS : 1, legsCompleted: 0,
      totalDistance: isLong ? LONG_TOTAL_LENGTH : ROUTE.length, batterySwaps: 0, legSplits: [],
      longWeathers: [], longTimes: [], wishesDone: [], legWishes: [], legStart: { fines: 0, crashes: 0, purchased: 0 },
      ext: false, extM: 0
    });
    eventTimer = 5.0; eventCursor = 0; activeEvent = null; banner = null; shopChoice = null;
    resetCodexAccum();
  }

  function recordLegEnv(legIdx = st.leg) {
    if (!st.long) return;
    const chapter = LONG_LEGS[Math.max(0, Math.min(LONG_LAPS - 1, legIdx - 1))];
    const cond = chapter && chapter.condition;
    if (cond && !st.longWeathers.includes(cond)) st.longWeathers.push(cond);
    const tk = timeOfDayAt(st.clockSec);
    if (!st.longTimes.includes(tk)) st.longTimes.push(tk);
  }

  function start() {
    if (st.phase === 'finished') reset();
    st.phase = 'riding';
    recordLegEnv();
    tickCodex(true);
    emit('weather', st.weather, currentWeatherRule());
  }

  function recordLegSplit(legIdx) {
    const chapter = LONG_LEGS[Math.max(0, Math.min(LONG_LAPS - 1, legIdx - 1))];
    const wish = st.legWishes.find(w => w.leg === legIdx) || null;
    const seg = routeSegmentForLeg(legIdx);
    st.legSplits.push({
      leg: legIdx,
      title: chapter ? chapter.title : `第 ${legIdx} 段`,
      district: seg ? seg.leg : legIdx,
      weather: chapter ? chapter.condition : null,
      clockSec: Math.round(st.clockSec),
      rideSec: Math.round(st.rideSec),
      status: Math.round(st.status),
      battery: Math.round(st.battery),
      wish: wish ? wish.id : null,
      wishDone: !!(wish && wish.done),
      segment: seg ? { segName: seg.segName, landmark: seg.landmark, detour: seg.detour, shop: seg.shop, focus: seg.focus.slice(), lengthM: seg.lengthM, legLengthM: LONG_LEG_LENGTH } : null
    });
  }

  // 归人六愿（2026-12-20）：每趟结束时评估本趟心愿；达成→心态 +reward、记入 wishesDone（供见闻录/结算/剧情收尾使用）
  // 只在长局生效；同一趟只评估一次（幂等），短线/已评估直接返回 null/旧记录
  function evalLegWish(legIdx) {
    if (!st.long) return null;
    const chapter = LONG_LEGS[legIdx - 1];
    const w = chapter && chapter.wish;
    if (!w) return null;
    const existing = st.legWishes.find(x => x.leg === legIdx);
    if (existing) return existing;
    const start = st.legStart || { fines: 0, crashes: 0, purchased: 0 };
    let done = false;
    if (w.kind === 'buy') done = st.shopsVisited.includes(w.shop);
    else if (w.kind === 'safe') done = (st.fines - start.fines) === 0 && (st.crashes - start.crashes) === 0;
    else if (w.kind === 'home') done = st.clockSec <= LONG_HOME_DEADLINE && st.status >= (w.minStatus || 80) && st.fines === 0;
    const rec = { leg: legIdx, id: w.id, title: w.title, hint: w.hint, done, reward: done ? (w.reward || 0) : 0, text: done ? w.done : '' };
    st.legWishes.push(rec);
    if (done) {
      if (!st.wishesDone.includes(w.id)) st.wishesDone.push(w.id);
      if (rec.reward) st.status = Math.min(100, st.status + rec.reward);
    }
    return rec;
  }

  // 连续路线进入下一街区：不清空位置/速度/朝向（不传送、不重复拼接）；不做免费换电、不清事件弹窗、不清违规计时、不送无敌
  function startNextLeg() {
    const done = st.leg;
    const wish = evalLegWish(done); // 先结算本段心愿（+心态），再记录本段快照与换电补给
    recordLegSplit(done);
    st.legsCompleted = done;
    st.leg = Math.min(LONG_LAPS, done + 1);
    st.district = longDistrictAt(st.z).leg;
    const chapter = LONG_LEGS[st.leg - 1];
    // 连续路线：保留当前位置 x/z/heading/speed，只更新所在分区
    st.section = sectionAt(st.z, true).id;
    st.pushing = !!sectionAt(st.z, true).push;
    st.r04Shown = false;
    st.distance = Math.max(0, Math.min(LONG_TOTAL_LENGTH, ROUTE.startZ - st.z));
    // 跨界只记录心愿与段快照：电量不白送（换电必须走 swapBattery 付费）、未答完的事件继续有效、违规计时按时间自然衰减
    const batteryBefore = st.battery;
    st.legStart = { fines: st.fines, crashes: st.crashes, purchased: st.purchased };
    eventTimer = Math.max(eventTimer, 2.0);
    recordLegEnv(st.leg);
    tickCodex(true);
    emit('leg', {
      completed: done, leg: st.leg, total: LONG_LAPS,
      distance: st.distance, chapter,
      batteryBefore, battery: st.battery, swaps: st.batterySwaps,
      statusBonus: LONG_LEG_STATUS_BONUS, status: st.status,
      wish: wish ? { ...wish } : null, wishesDone: st.wishesDone.slice(),
      clockSec: st.clockSec, weathers: st.longWeathers.slice(), times: st.longTimes.slice()
    });
    emit('section', sectionAt(st.z, true), null);
  }

  function finish() {
    if (st.phase === 'finished') return;
    if (st.long) {
      // 末段心愿（带着好心情收工）在结算前评估，+心态 后参与 computeEnding
      if (!st.legWishes.some(w => w.leg === LONG_LAPS)) evalLegWish(LONG_LAPS);
      // 长局收尾兜底：确保结算是完整 6 段 / 5622 m / 换电 5 次口径（连续路线在第 6 段结束）
      if (st.legsCompleted < LONG_LAPS) {
        if (st.legSplits.length < LONG_LAPS || st.legSplits[st.legSplits.length - 1].leg !== LONG_LAPS) recordLegSplit(LONG_LAPS);
        st.legsCompleted = LONG_LAPS;
        st.leg = LONG_LAPS;
        st.district = LONG_LAPS;
      }
      st.distance = LONG_TOTAL_LENGTH;
      st.totalDistance = LONG_TOTAL_LENGTH;
    }
    tickCodex(true);
    st.phase = 'finished';
    st.speed = 0;
    st.finishedAt = computeEnding(st);
    activeEvent = null; banner = null; shopChoice = null;
    emit('finish', st.finishedAt);
  }

  function isWalkPushState() {
    const sec = sectionAt(st.z, st.long);
    // 需求 4.2：S4 路段推行、电量 0% 只能推车、钱包 <0 只能推车
    return !!sec.push || st.battery <= 0.001 || st.wallet < 0;
  }

  function maxSpeedMs() {
    if (isWalkPushState()) {
      const sec = sectionAt(st.z, st.long);
      return Math.min(PUSH_WALK_SPEED_KMH, sec.limitKmh || PUSH_WALK_SPEED_KMH) / 3.6;
    }
    const lim = st.battery < cfg.batteryEcoModeThreshold ? cfg.batteryEcoModeSpeedLimitKmh : cfg.maxSpeedKmh;
    return Math.min(25, lim) / 3.6;
  }

  function eventDoc(id) { return (cfg.events && cfg.events[id]) || null; }

  function titleOf(id) {
    const d = eventDoc(id);
    return d && d.name ? d.name : id;
  }
  function descOf(id) {
    const d = eventDoc(id);
    if (!d) return '';
    if (d.feedback && d.feedback.subtitle) return d.feedback.subtitle;
    const c = (d.choices || []).map(x => x.consequence).filter(Boolean).join('；');
    const trig = d.trigger && Array.isArray(d.trigger.conditions) ? d.trigger.conditions[0] : '';
    return trig || c || '';
  }

  function scheduleNext() {
    // 短线 800m（3–5 分钟）沿用原切片密度；长局 5.6km（20–35 分钟）用长局专属间隔，否则一局会弹 160+ 次卡片让人读不过来
    // （2026-12-23 Node 纯逻辑实测：旧间隔在真实规则下一局长测弹出 169 次作答、靠电池免费 batterySet 事件才不断电）。
    const shortRanges = { S1: [10, 15], S2: [8, 12], S3: [6, 9], S4: [8, 12], S5: [8, 12] };
    const longRanges = { S1: [46, 64], S2: [38, 52], S3: [34, 48], S4: [36, 50], S5: [32, 48] };
    const sec = sectionAt(st.z, st.long);
    const r = (st.long ? longRanges : shortRanges)[sec.pool || sec.id] || (st.long ? [34, 48] : [8, 12]);
    eventTimer = r[0] + rnd() * (r[1] - r[0]);
  }

  // 规则类事件中，R01（走机动车道/逆行无人机）、R06（逆行被罚）、R04（误入步行街）由实际违规/进段检测触发，
  // R03（闯红灯抓拍，Web 版无真实闯红灯判定）不参与随机抽取——否则守规骑行也会被随机罚款，破坏 0 罚款路线与归人六愿。
  const POOL_SKIP = new Set(['R01', 'R03', 'R04', 'R06']);
  function pickAutoEvent() {
    const sec = sectionAt(st.z, st.long);
    const pool = SECTION_EVENT_POOLS[sec.pool || sec.id] || EVENT_CYCLE;
    const ctx = climateCtx;
    const seen = Array.isArray(st.eventsSeen) ? st.eventsSeen : [];
    // 长局 6 趟会把各段事件池跑完：优先「没见过的 + 符合气候上下文」→「没见过的」→「符合上下文」→「仅不与上个重复」
    const passes = [];
    if (st.long) {
      if (ctx) passes.push((id) => !seen.includes(id) && eventMatchesClimate(id, ctx));
      passes.push((id) => !seen.includes(id));
    }
    if (ctx) passes.push((id) => eventMatchesClimate(id, ctx));
    passes.push(() => true);
    for (const ok of passes) {
      for (let k = 0; k < pool.length; k++) {
        const idx = (eventCursor + k) % pool.length;
        const id = pool[idx];
        if (id && id !== st.lastEventId && !POOL_SKIP.has(id) && eventDoc(id) && ok(id)) { eventCursor = (idx + 1) % pool.length; return id; }
      }
    }
    for (let k = 0; k < EVENT_CYCLE.length; k++) {
      const idx = (eventCursor + k) % EVENT_CYCLE.length;
      const id = EVENT_CYCLE[idx];
      if (!POOL_SKIP.has(id) && id !== st.lastEventId && eventDoc(id)) { eventCursor = (idx + 1) % EVENT_CYCLE.length; return id; }
    }
    return EVENT_CYCLE[eventCursor++ % EVENT_CYCLE.length];
  }

  function openEvent(id, opts = {}) {
    const doc = eventDoc(id);
    if (!doc) return null;
    const got = getChoiceOutcomes(id, doc);
    const choices = (got.choices && got.choices.length) ? got.choices : (doc.choices || []);
    const list = EXTRA_OUTCOMES[id] || got.list || [];
    st.lastEventId = id;
    if (Array.isArray(st.eventsSeen) && !st.eventsSeen.includes(id)) st.eventsSeen.push(id);
    if (!choices || choices.length === 0) {
      // 无选择事件：auto 原后果照常立即生效；W4 / ES-003 微应对挂在横幅窗口上，只改即时反馈不改结果
      const outcome = autoOutcome(id);
      const mrs = Array.isArray(doc.microResponses)
        ? doc.microResponses.filter(m => m && m.affectsOutcome !== true && m.action)
        : [];
      banner = {
        uid: ++bannerSeq,
        id, title: doc.name || id, desc: descOf(id), timer: 3.6, total: 3.6, category: doc.category || 'info', autoResult: outcome,
        microResponses: mrs.map(m => ({
          id: m.id || `${id}-MR`, action: m.action, text: m.text || '',
          subtitleMonologue: m.subtitleMonologue || '', sfxFeedback: m.sfxFeedback || ''
        })),
        microFeedback: '', usedMicroIds: []
      };
      emit('event', { kind: 'auto', id, doc, result: outcome });
      return { kind: 'auto', id, result: outcome };
    }
    const total = Math.max(6, Number(doc.durationSeconds) || 6);
    activeEvent = {
      id, doc, choices,
      outcomes: choices.map((c, i) => list[i] || { status: 0, wallet: 0, time: 0, text: c.consequence || '', kind: 'info', visual: null }),
      timer: total, total, elapsed: 0,
      slow: true
    };
    emit('event', { kind: 'choice', id, doc, active: activeEvent });
    return activeEvent;
  }

  function autoOutcome(id) {
    // 来自 Tuning/event_outcomes.json 的条目（兜底值见 config.js）
    if (EXTRA_AUTO[id]) return resolveValues(EXTRA_AUTO[id]);
    if (id === 'R06') return resolveValues({ status: -5, wallet: -50, time: 8, text: '逆行被逮个正着，罚款 50，心态 -5。', kind: 'bad', visual: 'police', chronicle: null });
    if (id === 'W01') return resolveValues({ status: -2, wallet: 0, time: 0, text: '暴雨来了。视线变差，刹车距离 ×1.4，路面反光。', kind: 'warn', visual: 'rain', chronicle: null, weather: 'night-rain' });
    if (id === 'F01') return resolveValues({ status: 5, wallet: 0, time: 0, text: '晚霞刚好落在楼缝里。你放慢了一点速度。', kind: 'good', visual: 'golden', chronicle: null, climate: { time: 'golden', condition: 'clear' } });
    if (id === 'F02') return resolveValues({ status: 3, wallet: 0, time: 0, text: '写字楼群开始亮灯，玻璃幕墙一层层亮了。', kind: 'good', visual: 'lights', chronicle: CHRONICLE_FALLBACK.F02, climate: { time: 'night', condition: 'cloudy' } });
    if (id === 'T01') return resolveValues({ status: 0, wallet: 0, time: 0, text: '一个外卖骑手从机动车道飞驰而过，尾灯一眨眼就没影了。', kind: 'info', visual: null, chronicle: CHRONICLE_FALLBACK.T01 });
    return resolveValues({ status: 0, wallet: 0, time: 0, text: '', kind: 'info', visual: null, chronicle: null });
  }

  function resolveValues(o) {
    const statusBefore = st.status, walletBefore = st.wallet;
    st.status = Math.max(0, Math.min(100, st.status + (o.status || 0)));
    const rawWallet = o.wallet || 0;
    const isFineCost = rawWallet < 0 && !o.spend;
    // 与 Windows RulesCore 同源：非罚款日常花销不透支（钱包最低扣到 0，现金不足按余额结清），违章罚款才可造成负钱包欠款
    const appliedWallet = (!isFineCost && rawWallet < 0) ? Math.max(rawWallet, -st.wallet) : rawWallet;
    st.wallet += appliedWallet;
    if (o.time) st.clockSec += o.time;
    if (o.battery) st.battery = Math.max(0, st.battery + o.battery);
    if (typeof o.batterySet === 'number') st.battery = Math.max(0, Math.min(100, o.batterySet));
    if (o.wallet < 0 && !o.spend) st.fines += 1;
    if (o.weather) { st.weather = o.weather; climateRule = null; climateCtx = null; emit('weather', st.weather, currentWeatherRule()); }
    // 长局按章天气固定：事件里的气候变化不生效，避免把 6 趟章节天气/时钟打乱
    if (o.climate && st.weather === 'climate' && !st.long) emit('climate', o.climate);
    if (o.chronicle && !st.chronicle.includes(o.chronicle)) st.chronicle.push(o.chronicle);
    return {
      statusDelta: st.status - statusBefore,
      walletDelta: st.wallet - walletBefore,
      text: o.text, kind: o.kind || 'info', visual: o.visual || null,
      chronicle: o.chronicle || null, batteryDelta: o.battery || 0, climate: o.climate || null
    };
  }

  function applyChoice(active, idx) {
    const out = active.outcomes[idx];
    const r = resolveValues(out);
    st.eventsResolved++;
    st.lastEventId = active.id;
    if (r.chronicle && !st.chronicle.includes(r.chronicle)) st.chronicle.push(r.chronicle);
    return r;
  }

  function choose(idx) {
    if (!activeEvent) return null;
    const active = activeEvent;
    const i = idx >= 0 && idx < active.outcomes.length ? idx : (DEFAULT_CHOICE[active.id] ?? 0);
    activeEvent = null;
    const result = applyChoice(active, i);
    scheduleNext();
    emit('eventResolved', { id: active.id, choiceIndex: i, result });
    return result;
  }

  function tickEvent(dt) {
    if (shopChoice) return; // 店铺选择层打开时暂停事件计时，避免对话中被事件扣分
    if (banner) {
      banner.timer -= dt;
      if (banner.timer <= 0) banner = null;
    }
    if (activeEvent) {
      activeEvent.timer -= dt;
      activeEvent.elapsed += dt;
      if (activeEvent.timer <= 0) choose(DEFAULT_CHOICE[activeEvent.id] ?? 0);
      return;
    }
    if (banner) return;
    if (!autoEvents) return;
    // 2026-12-19 录屏审查 W-06：最后 20 m（家门口前）不再弹新的自动事件，避免骑着「房东催租」这类卡片到达终点、把到家画面和结算挡住
    if (st.z <= (st.long ? LONG_END_Z + 24 : ROUTE.endZ + 20)) return;
    eventTimer -= dt;
    if (eventTimer <= 0) {
      openEvent(pickAutoEvent());
    }
  }

  // W4 / ES-005 微应对：不结算事件、不消费 RNG、不改钱包/心态/时钟/电量/天气/见闻录，只改即时字幕/音效反馈
  function offerMicroResponse(indexOrId) {
    if (!banner || !Array.isArray(banner.microResponses) || banner.microResponses.length === 0) return null;
    if (activeEvent || shopChoice) return null;
    let idx = -1;
    if (typeof indexOrId === 'number') {
      if (!Number.isInteger(indexOrId)) return null;
      idx = indexOrId;
    } else if (typeof indexOrId === 'string') {
      idx = banner.microResponses.findIndex(m => m.id === indexOrId);
    } else {
      return null;
    }
    const m = idx >= 0 && idx < banner.microResponses.length ? banner.microResponses[idx] : null;
    if (!m) return null;
    const text = m.subtitleMonologue || m.text || m.action;
    banner.microFeedback = text;
    if (!banner.usedMicroIds.includes(m.id)) banner.usedMicroIds.push(m.id);
    const payload = {
      eventId: banner.id, microId: m.id, microIndex: idx, action: m.action,
      text, sfxFeedback: m.sfxFeedback || '', walletDelta: 0, statusDelta: 0, timeDeltaSec: 0
    };
    emit('microResponse', payload);
    return payload;
  }

  function triggerEvent(id) {
    // 调试 / 自动化测试入口：强制触发指定事件
    if (activeEvent) return { busy: true, active: activeEvent.id };
    banner = null;
    const r = openEvent(id);
    return r;
  }

  // 路边店铺外摆互动：靠近且速度 ≤ 8 km/h 时可按 E 消费（每店一次）
  function findNearbyShop() {
    if (st.phase !== 'riding' || activeEvent) return null;
    if (st.speed * 3.6 > 8.5) return null;
    for (const s of activeShops(st)) {
      if (st.shopsVisited.includes(s.id)) continue;
      if (Math.abs(st.z - s.z) <= 4.2) return s;
    }
    return null;
  }

  // 店铺换电柜付费换电（与 Windows 主线同规则：店旁或店面板内换电，¥8 回满 100%，电量已充满不换）
  function swapBattery() {
    if (st.phase !== 'riding') return { ok: false, reason: 'not-riding' };
    // 换电柜可重复使用：不能复用 findNearbyShop（它会排除买过吃的的店）；只看距离 <=4.2m，且需在非弹窗静止状态由玩家靠近触发
    const nearShop = shopChoice ? shopChoice.shop : (() => {
      for (const s of activeShops(st)) if (Math.abs(st.z - s.z) <= 4.2) return s;
      return null;
    })();
    if (!nearShop) {
      emit('toast', { text: `附近没有店铺换电柜。请减速到 8 km/h 以下靠近店铺（或进店按 B），花 ¥${BATTERY_SWAP_COST_YUAN} 换电。`, kind: 'warn' });
      return { ok: false, reason: 'no-cabinet' };
    }
    if (st.battery >= 99.5) {
      emit('toast', { text: '当前电量接近满电，无需换电。', kind: 'info' });
      return { ok: false, reason: 'full' };
    }
    if (st.wallet < BATTERY_SWAP_COST_YUAN) {
      emit('toast', { text: `换电需要 ¥${BATTERY_SWAP_COST_YUAN}，当前钱包 ¥${Math.round(st.wallet)} 不够。`, kind: 'warn' });
      return { ok: false, reason: 'no-money' };
    }
    st.wallet -= BATTERY_SWAP_COST_YUAN;
    st.battery = 100;
    st.batterySwaps += 1;
    st.eco = false;
    emit('batterySwap', { cost: BATTERY_SWAP_COST_YUAN, battery: st.battery, wallet: st.wallet, swaps: st.batterySwaps, shopId: nearShop.id });
    emit('toast', { text: `在「${nearShop.name}」换电柜换了块满电电池（¥${BATTERY_SWAP_COST_YUAN}），电量 100%。`, kind: 'good', main: '换电完成 · 电量 100%', sub: `换电柜 -¥${BATTERY_SWAP_COST_YUAN} · 钱包 ¥${Math.round(st.wallet)}` });
    return { ok: true, cost: BATTERY_SWAP_COST_YUAN, battery: st.battery, wallet: st.wallet, swaps: st.batterySwaps };
  }

  // 店铺选择层（迭代 2 / P&S-07）：按 E 打开面板，2–3 个选项（买 / 不买），确认后才结算
  let shopChoice = null;
  function interact() {
    const s = st.shopPrompt || findNearbyShop();
    if (!s) return null;
    if (st.shopsVisited.includes(s.id)) return null;
    shopChoice = {
      shop: s,
      options: [
        ...s.goods.map(g => ({ id: 'buy', tier: g.tier, item: g.item, label: `${g.tier} · ${g.item}`, desc: `心态 +${g.status} · 花 ¥${g.cost} · 耽误 ${g.clock} 分钟`, cost: g.cost, status: g.status, clock: g.clock })),
        { id: 'leave', label: '只是看看', desc: '不花钱，也不耽误时间', cost: 0 }
      ]
    };
    emit('shopOpen', shopChoice);
    return { id: s.id, ok: true, ask: true, shop: s, options: shopChoice.options };
  }
  function chooseShop(idx = 0) {
    if (!shopChoice) return null;
    const { shop: s, options } = shopChoice;
    const opt = options[idx] || options[0];
    shopChoice = null;
    emit('shopClose');
    if (activeEvent) activeEvent.timer = Math.max(activeEvent.timer, 3.0);
    eventTimer = Math.max(eventTimer, 2.5);
    if (opt.id !== 'buy') {
      emit('toast', { text: `在「${s.name}」看了看，没买。`, kind: 'info' });
      return { id: s.id, ok: true, bought: false };
    }
    const item = opt.item || s.item, cost = opt.cost ?? s.cost, addStatus = opt.status ?? s.status, addClock = opt.clock ?? s.clock;
    if (st.wallet < cost) {
      emit('toast', { text: `钱包只剩 ${st.wallet} 元，买不起${item}。`, kind: 'warn' });
      return { id: s.id, ok: false, reason: 'no-money' };
    }
    st.wallet -= cost;
    st.status = Math.min(100, st.status + addStatus);
    st.clockSec += addClock * 60; // addClock 单位是分钟（UI 文案“耽误 X 分钟”），clockSec 单位是秒——修正旧版把分钟直接当秒加的 bug
    st.shopsVisited.push(s.id);
    st.purchased += 1;
    st.shopPrompt = null;
    tickCodex(true);
    const text = `在「${s.name}」买了一份${item}（¥${cost}）。心态 +${addStatus}，耽误 ${addClock} 分钟。`;
    emit('toast', { text, kind: 'good', main: `在「${s.name}」买了${item}`, sub: `¥${cost} · 心态 +${addStatus} · ${addClock} 分钟` });
    return { id: s.id, ok: true, bought: true, item, cost, status: addStatus, clock: addClock, text };
  }
  function cancelShop() { if (!shopChoice) return { ok: true }; shopChoice = null; emit('shopClose'); if (activeEvent) activeEvent.timer = Math.max(activeEvent.timer, 3.0); eventTimer = Math.max(eventTimer, 2.5); return { ok: true, cancelled: true }; }
  function crash(reason = 'collision') {
    if (st.phase !== 'riding' || st.invuln > 0) return false;
    st.speed = 0; st.stun = 1.0; st.invuln = 1.6;
    st.crashes += 1;
    st.status = Math.max(0, st.status - 15);
    st.clockSec += 8;
    emit('toast', { text: reason === 'car' ? '和汽车剐蹭了！心态 -15，损失 8 秒' : '摔车了！心态 -15，损失 8 秒', kind: 'bad' });
    emit('crash', { reason });
    return true;
  }

  function step(dt, input) {
    if (st.phase !== 'riding') return;
    // 事件决策时进入慢动作（0.3x），给玩家读选项的时间；要求文档 5.2 事件镜头 ≤3s 的降级处理
    const scale = activeEvent && activeEvent.slow ? 0.3 : 1;
    const d = dt * scale;
    // 事件计时按真实时间，不受慢动作影响（否则 6s 变成 20s）
    tickEvent(dt);

    st.rideSec += d;
    // 时间：短线 1 现实秒 = 1 游戏分钟；长局时钟放慢（1 现实秒 = 0.2 游戏分钟），让 6 趟走完仍是傍晚→入夜
    st.clockSec += d * 60 * (st.long ? LONG_CLOCK_SCALE : 1);
    if (st.invuln > 0) st.invuln = Math.max(0, st.invuln - d);
    if (st.violationCooldown > 0) st.violationCooldown = Math.max(0, st.violationCooldown - d);

    const brakeMul = currentWeatherRule().brakeMul;
    const sec = sectionAt(st.z, st.long);
    const baseMaxMs = maxSpeedMs();
    // 分路段限速：S1 10 km/h、S5 10 km/h、S2/S3 25 km/h；S4 步行街禁行电动车，只能推行（电门无效，上限 6 km/h）
    const maxMs = Math.min(baseMaxMs, sec.limitKmh / 3.6);
    const brakeDist = cfg.brakeDistance20DryM * brakeMul;
    const brakeDecel = Math.pow(20 / 3.6, 2) / (2 * brakeDist);
    const accel = (20 / 3.6) / cfg.accelTime0to20s;

    const throttle = Math.max(0, Math.min(1, Number(input.throttle) || 0));
    const brake = Math.max(0, Math.min(1, Number(input.brake) || 0));
    let steer = Math.max(-1, Math.min(1, Number(input.steer) || 0));

    const walkPush = isWalkPushState();
    st.pushing = walkPush;
    st.pushReason = !walkPush ? '' : (sec.push ? 'zone' : (st.battery <= 0.001 ? 'battery' : 'wallet'));
    if (st.stun > 0) {
      st.stun = Math.max(0, st.stun - d);
      st.speed = Math.max(0, st.speed - 8 * d);
      steer = 0;
    } else if (walkPush) {
      // 步行推车（路段禁行 / 电量 0% / 欠费推车）：电门驱动的是人推车步行（约 4 km/h），不是电机自走；
      // 松开油门即减速停下，绝不零输入自走。电机不工作（driveLoad 由主层看 pushing 归零）。
      if (brake > 0) st.speed = Math.max(0, st.speed - brakeDecel * brake * d);
      else if (st.speed > maxMs) st.speed = Math.max(maxMs, st.speed - 4.5 * d);
      else if (throttle > 0) st.speed = Math.min(maxMs, st.speed + 0.9 * throttle * d);
      else st.speed = Math.max(0, st.speed - 1.5 * d);
    } else if (throttle > 0 && brake <= 0) {
      st.speed = Math.min(maxMs, st.speed + accel * throttle * d);
    } else if (brake > 0) {
      st.speed = Math.max(0, st.speed - brakeDecel * brake * d);
    } else {
      st.speed = Math.max(0, st.speed - 0.3 * d);
    }
    // 新国标硬上限 + 分路段限速（任何输入不可超）
    st.speed = Math.min(st.speed, maxMs);

    // 转向输入平滑（手感补强）：steerSmooth 在 0→1 间随帧率独立地逼近输入转向，减少瞬间打满带来的方向/镜头甩动；转弯半径锚点 1.8 m 不变
    const steerEase = Math.min(1, 6.5 * d);
    st.steerSmooth += (steer - st.steerSmooth) * steerEase;
    if (st.speed > 0.05) {
      const radius = cfg.minTurnRadiusM + 0.45 * st.speed;
      st.heading += st.steerSmooth * (st.speed / radius) * d;
    }
    const dx = -Math.sin(st.heading) * st.speed * d;
    const dz = -Math.cos(st.heading) * st.speed * d;
    st.x += dx; st.z += dz;
    // 碰撞边界：左侧路缘 / 右侧人行道；S5 深巷车道收窄（需求 6.6 最窄处仅容一车）
    let hitEdge = false;
    const xMin = sec.xMin ?? ROUTE.bikeLaneL;
    const xMax = sec.xMax ?? ROUTE.roadMaxX;
    if (st.x < xMin) { st.x = xMin; hitEdge = true; }
    if (st.x > xMax) { st.x = xMax; hitEdge = true; }
    if (hitEdge) st.speed = Math.min(st.speed, 1.5);
    st.wheelAngle -= (st.speed * d) / 0.31;
    const moved = Math.hypot(dx, dz);
    // 连续路线按全程累计里程：z 从 42 连续递减到 -5580，总长 5622 m；短线为 42→-758（800 m）
    st.distance = Math.max(0, Math.min(st.long ? LONG_TOTAL_LENGTH : ROUTE.length, ROUTE.startZ - st.z));
    st.ext = false; st.extM = 0;
    // 推行不耗电
    if (!walkPush) st.battery = Math.max(0, st.battery - (moved / 100) * cfg.batteryPer100mPercent);
    st.eco = st.battery < cfg.batteryEcoModeThreshold;
    // 分段切换：emit 'section' 给 HUD/场景；刚进 S4 若车速 > 10 km/h 触发 R04「误入一级限行区」
    const nextSec = sectionAt(st.z, st.long);
    if (nextSec.id !== sec.id) {
      const prev = sec.id;
      st.section = nextSec.id;
      if (!st.visitedSections.includes(nextSec.id)) st.visitedSections.push(nextSec.id);
      tickCodex(true);
      emit('section', nextSec, prev);
      if ((nextSec.id === 'S4' || nextSec.id === 'D3b') && !st.r04Shown) {
        st.r04Shown = true;
        if (st.speed * 3.6 > 10 && !activeEvent && !banner) triggerEvent('R04');
      }
    }

    // 过弯倾角：上限 18°（需求 5.3）
    const norm = st.speed / (cfg.maxSpeedKmh / 3.6);
    const maxLean = (cfg.maxLeanDeg * Math.PI) / 180;
    const targetLean = st.steerSmooth * maxLean * Math.min(1, norm * 1.1);
    st.lean += (targetLean - st.lean) * (1 - Math.exp(-6 * d));

    // 违规检测（走机动车道 / 逆行）→ 触发 R01 无人机喊话或 R06 逆行被罚
    const inMotorLane = !walkPush && st.x > ROUTE.bikeLaneR + 0.15; // 推行（非骑乘）不按骑电动车走机动车道处罚
    st.offLaneTime = inMotorLane ? st.offLaneTime + d : Math.max(0, st.offLaneTime - d * 2);
    const normHeading = Math.atan2(Math.sin(st.heading), Math.cos(st.heading));
    const wrongWay = !walkPush && Math.abs(normHeading) > Math.PI * 0.55 && st.speed > 1.5;
    st.wrongWayTime = wrongWay ? st.wrongWayTime + d : Math.max(0, st.wrongWayTime - d * 2);
    if (st.violationCooldown <= 0 && !activeEvent && !banner) {
      // W-14（R-01 复核）：每局每种违规只自动执法一次；之后再犯只保留 HUD 规则预警条（驶入机动车道/逆行提示），不再循环弹卡扣款
      if (st.wrongWayTime > 2.0) {
        st.wrongWayTime = 0;
        if (!st.violationSeen.R06) { st.violationSeen.R06 = true; st.violationCooldown = 8; triggerEvent('R06'); }
      } else if (st.offLaneTime > 2.5) {
        st.offLaneTime = 0;
        if (!st.violationSeen.R01) { st.violationSeen.R01 = true; st.violationCooldown = 8; triggerEvent('R01'); }
      }
    }

    st.shopPrompt = findNearbyShop();

    // 见闻录：累积「在当下季节/时段/天气里骑了多久」，并周期判定解锁
    if (climateCtx) {
      if (climateCtx.season) codexAccum.season[climateCtx.season] = (codexAccum.season[climateCtx.season] || 0) + d;
      if (climateCtx.time) codexAccum.time[climateCtx.time] = (codexAccum.time[climateCtx.time] || 0) + d;
      if (climateCtx.condition) codexAccum.condition[climateCtx.condition] = (codexAccum.condition[climateCtx.condition] || 0) + d;
    }
    tickCodex();

    // 连续 5.6 km 路线（2026-12-21）：跨过 937 m 街区边界时只切换街区/天气/叙事，不重置 z、不跳回起点；骑到 -5580 才到家
    if (st.long) {
      const here = longDistrictAt(st.z);
      st.district = here.leg;
      if (here.leg > st.leg && st.leg < LONG_LAPS) startNextLeg();
      if (st.z <= LONG_END_Z) {
        st.z = LONG_END_Z;
        st.distance = LONG_TOTAL_LENGTH;
        st.district = LONG_LAPS;
        finish();
      }
    } else if (st.z <= ROUTE.endZ) {
      st.z = ROUTE.endZ;
      st.distance = ROUTE.length;
      finish();
    }
  }

  return {
    state: st, route: ROUTE,
    reset, start, step, choose, triggerEvent, offerMicroResponse, crash, finish, interact, chooseShop, cancelShop, findNearbyShop, swapBattery, timeNorm,
    isWalkPush: isWalkPushState,
    get activeEvent() { return activeEvent; },
    get banner() { return banner; },
    get eventTimer() { return eventTimer; },
    get shopChoice() { return shopChoice; },
    clearTransient() { activeEvent = null; banner = null; shopChoice = null; },
    currentWeatherRule, maxSpeedMs, on,
    setAutoEvents(v) { autoEvents = !!v; },
    setWeather(w) { if (WEATHER_RULES[w]) { st.weather = w; climateRule = null; climateCtx = null; emit('weather', w, currentWeatherRule()); } },
    // 组合气候（季节×时段×天气）：只更新模拟侧规则与上下文，不主动 emit，避免与 main 的 UI 状态互相回声
    setClimate(rule, ctx) {
      climateRule = rule || null; climateCtx = ctx || null;
      if (climateRule) st.weather = 'climate';
      else if (st.weather === 'climate') st.weather = 'night-rain';
    },
    climateContext() { return climateCtx; },
    setSection(id, silent = false) { const s = SECTIONS.find(x => x.id === id); if (s) { st.section = s.id; if (!st.visitedSections.includes(s.id)) st.visitedSections.push(s.id); tickCodex(true); if (!silent) emit('section', s, null); } },
    codexInfo() { return { pool: CODEX_ENTRIES.length, titles: CODEX_ENTRIES.map(e => e.title), accum: JSON.parse(JSON.stringify(codexAccum)), unlockedCount: st.chronicle.length }; }
  };
}