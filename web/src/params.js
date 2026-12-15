// 手感与场景参数：单一数据源。
// 规则：
//   1. base 恒等于需求文档的基准值（5.3 手感参数、4.3 天气/时段），改 base 等于改需求基准。
//   2. URL 查询串可覆盖任意一项（?maxSpeed=30&weather=storm）；非法值回落 base 并在参数面板标记。
//   3. 视觉类参数（雨量、湿度、能见度、灯光、环境光）由 weather 预设派生，未显式覆盖时跟随预设。
//
// 出处缩写：需求 5.3 = 深圳电鸡模拟器-需求文档.md §5.3；需求 4.3 = §4.3 派生系统。

// 啸叫主频 = 30.5047 Hz 每 km/h（25 km/h 时约 763 Hz）。
// 出处：音频/电机声/analysis.json → model_hz_per_kmh（离线合成 + 频谱分析实测拟合）。
export const K_WHINE_HZ_PER_KMH = 30.5047;

// 电气频率 = 啸叫主频 / 6（合成器用 6 次谐波作主频）。用于确定循环片段长度。
export const K_ELEC_HZ_PER_KMH = K_WHINE_HZ_PER_KMH / 6;

export const PARAM_DEFS = {
  // ---------- 需求 5.3：手感参数 ----------
  maxSpeed: {
    base: 25, unit: 'km/h', min: 5, max: 60,
    label: '最高速度', src: '需求 5.3 最高速度 25 km/h（新国标上限，不提供破解）'
  },
  accelTime: {
    base: 4.5, unit: 's', min: 1, max: 20,
    label: '0→20 km/h 加速', src: '需求 5.3 0→20 km/h 加速 4.5 s（加速迟滞感）'
  },
  brakeDistance: {
    base: 3.2, unit: 'm', min: 0.5, max: 15,
    label: '20 km/h 干地刹车距离', src: '需求 5.3 刹车距离（20 km/h 干地）3.2 m'
  },
  minTurnRadius: {
    base: 1.8, unit: 'm', min: 0.5, max: 8,
    label: '最小转弯半径', src: '需求 5.3 最小转弯半径 1.8 m（窄巷可通行）'
  },
  maxLean: {
    base: 18, unit: '°', min: 0, max: 45,
    label: '车身最大倾角', src: '需求 5.3 车身最大倾角 18°（过弯自动减速）'
  },
  scrapeStun: {
    base: 0.6, unit: 's', min: 0, max: 5,
    label: '轻微剐蹭硬直', src: '需求 5.3 轻微剐蹭硬直 0.6 s（轻微剐蹭不扣状态）'
  },
  turnRadiusGain: {
    base: 0.45, unit: 'm/(m/s)', min: 0, max: 2,
    label: '转弯半径速度系数', src: '工程实现：半径 = 最小转弯半径 + 系数 × 速度（原型原为写死 0.45）'
  },
  batteryPer100m: {
    base: 1, unit: '%/100m', min: 0, max: 10,
    label: '电量消耗', src: '需求 5.3 电量消耗（20 km/h）约 1%/100 m'
  },
  batteryStart: {
    base: 40, unit: '%', min: 0, max: 100,
    label: '初始电量', src: '需求 4.2 主角下班状态电量 40%'
  },

  // ---------- 需求 4.3：天气 / 时段 ----------
  weather: {
    base: 'clear', options: ['clear', 'rain', 'storm', 'night'],
    label: '天气 / 时段预设', src: '需求 4.3 天气（晴 / 小雨 / 暴雨）与时段（夜）'
  },
  brakeMul: {
    base: 1, unit: '×', min: 0.5, max: 3,
    label: '刹车距离倍数（生效）', src: '需求 4.3：晴 ×1.0，小雨 ×1.2，暴雨 ×1.4；由 weather 决定，可直接覆盖'
  },
  rainBrakeMul: {
    base: 1.2, unit: '×', min: 0.5, max: 3,
    label: '小雨刹车倍数', src: '需求 4.3 小雨：刹车距离 ×1.2'
  },
  stormBrakeMul: {
    base: 1.4, unit: '×', min: 0.5, max: 3,
    label: '暴雨刹车倍数', src: '需求 4.3 暴雨：刹车距离 ×1.4'
  },

  // ---------- 需求 4.3：与画面相关的可调项（由 weather 预设派生） ----------
  rainAmount: {
    base: 0, unit: '强度', min: 0, max: 1,
    label: '雨量', src: '需求 4.3 天气：雨丝 / 雨幕 / 镜头水珠（画面）'
  },
  wetness: {
    base: 0.15, unit: '湿度', min: 0, max: 1,
    label: '路面湿度 / 反光', src: '需求 4.3 小雨、暴雨：地面湿润反光（画面）'
  },
  fogFar: {
    base: 190, unit: 'm', min: 30, max: 300,
    label: '能见度（雾远端）', src: '需求 4.3 暴雨：视线受限、远景雾化（画面）'
  },
  lampBoost: {
    base: 1, unit: '×', min: 0, max: 3,
    label: '路灯 / 店招亮度', src: '需求 4.3 时段：入夜照明差、路面反光（画面）'
  },
  ambientBoost: {
    base: 1, unit: '×', min: 0.1, max: 2,
    label: '环境光 / 太阳光', src: '需求 4.3 天气与时段：晴暗对比（画面）'
  },

  // ---------- 工程实现值（非需求基准，仅原型用） ----------
  wheelRadius: {
    base: 0.31, unit: 'm', min: 0.1, max: 0.6,
    label: '车轮半径', src: '原型几何值（模型比例），不是需求基准'
  },
  drag: {
    base: 0.3, unit: 'm/s²', min: 0, max: 3,
    label: '滑行阻力减速度', src: '原型实现值（松油门滑行），不是需求基准'
  }
};

// 天气 / 时段预设：画面参数 + 刹车倍数的来源。
// brakeMul 不写在这里，由 values.rainBrakeMul / values.stormBrakeMul 现算（这样改了倍数基准就跟着变）。
export const WEATHER_PRESETS = {
  clear: {
    label: '晴', stage: 'S3 主干道 · 18:42',
    rainAmount: 0, wetness: 0.15, fogFar: 190, lampBoost: 1, ambientBoost: 1
  },
  rain: {
    label: '小雨', stage: 'S3 主干道 · 小雨',
    rainAmount: 0.45, wetness: 0.7, fogFar: 130, lampBoost: 1.25, ambientBoost: 0.8
  },
  storm: {
    label: '暴雨', stage: 'S3 主干道 · 暴雨',
    rainAmount: 1, wetness: 1, fogFar: 75, lampBoost: 1.7, ambientBoost: 0.5
  },
  night: {
    label: '夜', stage: 'S3 主干道 · 夜 21:07',
    rainAmount: 0, wetness: 0.25, fogFar: 140, lampBoost: 2.2, ambientBoost: 0.32
  }
};

// 从生效值推导物理量（单位：m、s、m/s）
export function derive(v) {
  return {
    maxSpeedMs: v.maxSpeed / 3.6,
    accel: (20 / 3.6) / v.accelTime,                                  // m/s²
    brake: Math.pow(20 / 3.6, 2) / (2 * v.brakeDistance * v.brakeMul), // m/s²（负向减速幅值）
    brakeDistanceAt20: v.brakeDistance * v.brakeMul,
    maxLeanRad: v.maxLean * Math.PI / 180,
    turnRadiusAt25: v.minTurnRadius + v.turnRadiusGain * (25 / 3.6),
    batteryPer100m: v.batteryPer100m
  };
}

// 数值只认十进制：空串、空白、十六进制（0x10）、Infinity 一律视为非法值。
// 原因：Number('') === 0 会让「?maxLean=」被当成 0 生效（maxLean 的 min 恰好是 0），
// 看上去覆盖成功、实际把倾角基准改没了。
const NUM_RE = /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/;

// 读取 URL 查询串 → 生效参数。非法 / 越界 / 非数值一律回落 base，并在 invalid 里登记原因。
export function loadParams(search = (typeof location !== 'undefined' ? location.search : '')) {
  const q = new URLSearchParams(search);
  const explicit = {};
  const invalid = [];
  const unknown = [];

  for (const [key, raw] of q) {
    const def = PARAM_DEFS[key];
    if (!def) { unknown.push(key); continue; }
    const text = String(raw).trim();
    if (def.options) {
      if (!def.options.includes(text)) {
        invalid.push({ key, raw, reason: `取值须为 ${def.options.join(' / ')}` });
        continue;
      }
      explicit[key] = text;
      continue;
    }
    if (!NUM_RE.test(text)) { invalid.push({ key, raw, reason: '不是有效数字' }); continue; }
    const n = Number(text);
    if (!Number.isFinite(n)) { invalid.push({ key, raw, reason: '不是有限数字' }); continue; }
    if (n < def.min || n > def.max) {
      invalid.push({ key, raw, reason: `超出允许范围 ${def.min}–${def.max}` });
      continue;
    }
    explicit[key] = n;
  }

  const base = {};
  for (const [k, d] of Object.entries(PARAM_DEFS)) base[k] = d.base;

  const values = { ...base, ...explicit };
  const weather = values.weather;
  const preset = WEATHER_PRESETS[weather];
  for (const [k, v] of Object.entries(preset)) {
    if (k !== 'label' && k !== 'stage' && !(k in explicit)) values[k] = v;
  }
  // 刹车倍数：晴 ×1.0；小雨 / 暴雨取对应基准（可被覆盖），显式 brakeMul 优先。
  if (!('brakeMul' in explicit)) {
    values.brakeMul = weather === 'rain' ? values.rainBrakeMul
      : weather === 'storm' ? values.stormBrakeMul : 1;
  }

  return { values, base, explicit, invalid, unknown, weather, derived: derive(values) };
}

// 面板显示用：格式化 + 状态标记
export function describeParam(key, p) {
  const def = PARAM_DEFS[key];
  const value = p.values[key];
  const invalid = p.invalid.find(i => i.key === key);
  const state = invalid ? `非法值「${invalid.raw}」已回落基准（${invalid.reason}）`
    : key in p.explicit ? `URL 覆盖：${p.explicit[key]}`
      : def.base !== value ? `预设派生（weather=${p.weather}）` : '基准值';
  return { key, label: def.label, unit: def.unit, src: def.src, value, base: def.base, state, invalid: !!invalid };
}
