/* 三态光照 × 三态路面 参数口径表 —— 本实验台的唯一数值来源。
 *
 * 口径来源（只在这里写一次，页面与说明文档都引用本表）：
 *   需求文档 9.3 光照与时段      17:30 黄金时刻 / 18:30 蓝调 / 19:30+ 夜
 *   需求文档 9.4 天气视觉        晴（强对比、长阴影）/ 小雨（湿润反光）/ 暴雨（雨幕、积水涟漪、远景雾化）
 *   需求文档 9.6 后期处理清单    ACES 色调映射、Bloom、体积雾、调色、暗角、胶片颗粒
 *   需求文档 9.1 风格取向        青橙调色：黄昏偏暖、夜景偏青绿、湿地面高光偏冷
 *   规划/M1-内容型垂直切片-设计方案.md §2.4
 *                                时段预设 3 套（黄昏 / 蓝调 / 夜）、湿地面用平面反射贴图 + smoothness 贴图
 *
 * 重要：除标注「需求基准」的量外，其余全部是 **web 端视觉调校值**，
 * 用来提前定观感方向，不是引擎结论。引擎侧实跑标定前一律按「待标定」处理。
 *
 * 本文件不包含任何玩法数值（速度 / 刹车 / 抓地力 / 车流 / 事件），避免在 web/ 里养第二套规则。
 */

/* ---------------- 三态光照 ---------------- */

export const LIGHTING = {
  clear: {
    id: 'clear',
    label: '晴',
    time: '午间',
    desc: '需求 9.4「晴：强对比、长阴影、玻璃反光」；按 9.3 的日间档取高角度太阳、冷调天光、弱雾。',
    skyTop: 0x2f6cb4, skyHorizon: 0xc3d6e6, skyGlow: 0x9fb9d2, cityGlow: 0.35,
    skySunColor: 0xfff6e2, skySunSize: 0.026, skyStars: 0.0,
    sunDir: [0.34, 0.88, 0.33], sunColor: 0xfff2d8, sunIntensity: 3.0, sunShadow: 1,
    hemiSky: 0xaac9ee, hemiGround: 0x55534c, hemiIntensity: 1.05,
    ambientColor: 0xdce7f4, ambientIntensity: 0.24,
    fogColor: 0xb4c8da, fogDensity: 0.0055,
    exposure: 0.95,
    bloomStrength: 0.22, bloomRadius: 0.55, bloomThreshold: 0.96,
    gradeShadow: 0x3a4f66, gradeHighlight: 0xfff3dd, gradeSat: 0.88, gradeContrast: 1.03,
    vignette: 0.30, grain: 0.005,
    lampIntensity: 0.0, lampEmissive: 0.06, neonIntensity: 0.25, coneStrength: 0.0, windowLit: 0.05,
  },
  dusk: {
    id: 'dusk',
    label: '黄昏',
    time: '17:30–18:30',
    desc: '需求 9.3「17:30 低角度暖光、长阴影 / 18:30 天光转暗、霓虹初亮」；按 9.1 青橙调色取暖橙主光 + 冷影。',
    skyTop: 0x2b2f57, skyHorizon: 0xf08a3c, skyGlow: 0xff7a2e, cityGlow: 0.6,
    skySunColor: 0xffc27a, skySunSize: 0.05, skyStars: 0.12,
    sunDir: [0.86, 0.19, 0.47], sunColor: 0xff9a52, sunIntensity: 2.2, sunShadow: 1,
    hemiSky: 0x7076a8, hemiGround: 0x3a3026, hemiIntensity: 0.95,
    ambientColor: 0xff9c62, ambientIntensity: 0.42,
    fogColor: 0xb06545, fogDensity: 0.0135,
    exposure: 1.12,
    bloomStrength: 0.50, bloomRadius: 0.50, bloomThreshold: 0.90,
    gradeShadow: 0x2b3f6b, gradeHighlight: 0xffb066, gradeSat: 1.12, gradeContrast: 1.08,
    vignette: 0.55, grain: 0.010,
    lampIntensity: 0.5, lampEmissive: 0.8, neonIntensity: 0.70, coneStrength: 0.45, windowLit: 0.55,
  },
  night: {
    id: 'night',
    label: '夜',
    time: '19:30+',
    desc: '需求 9.3「19:30 夜：路灯、店招、车灯，霓虹主导 / 冷青 + 暖点光 / 湿热感」；路灯与店招按 9.3 纪律做自发光贴片 + 地面光斑，不做实时点光。',
    skyTop: 0x03060d, skyHorizon: 0x121e30, skyGlow: 0x33200f, cityGlow: 0.85,
    skySunColor: 0xcfe0ff, skySunSize: 0.02, skyStars: 1.0,
    sunDir: [-0.35, 0.62, -0.70], sunColor: 0x9dc0ff, sunIntensity: 0.42, sunShadow: 0,
    hemiSky: 0x2c4368, hemiGround: 0x10151f, hemiIntensity: 0.95,
    ambientColor: 0x3d527a, ambientIntensity: 0.55,
    fogColor: 0x070d18, fogDensity: 0.0255,
    exposure: 1.3,
    bloomStrength: 0.85, bloomRadius: 0.45, bloomThreshold: 0.72,
    gradeShadow: 0x0d2233, gradeHighlight: 0x8ef0ff, gradeSat: 1.2, gradeContrast: 1.14,
    vignette: 0.85, grain: 0.016,
    lampIntensity: 1.0, lampEmissive: 2.2, neonIntensity: 1.0, coneStrength: 1.0, windowLit: 1.0,
  },
};

export const LIGHTING_ORDER = ['clear', 'dusk', 'night'];

/* ---------------- 三态路面 ---------------- */

export const ROAD = {
  dry: {
    id: 'dry',
    label: '干地',
    desc: '需求 4.3「晴＝基准状态」；需求 9.4「晴：强对比、长阴影、玻璃反光」，路面哑光、无反射、无雨。',
    wetness: 0.0,          // 0 = 干（哑光），1 = 满湿（积水）
    rainAmount: 0.0,       // 雨粒密度倍率
    rippleAmount: 0.0,     // 地面涟漪强度
    splashAmount: 0.0,     // 溅水强度
    fogBoost: 1.0,         // 路面态对雾浓度的加成（暴雨能见度下降）
    dropletAmount: 0.0,    // 镜头水珠
  },
  wet: {
    id: 'wet',
    label: '雨后湿地',
    desc: '需求 9.4「小雨：雨丝、地面湿润反光」；命名与数值沿用 web/experiments/dry-wet-motor 的「干 / 小雨 / 暴雨」三态口径（湿路主要影响制动与起步，那部分在本页只做观感）。',
    wetness: 0.62,
    rainAmount: 0.18,      // 雨后残余细雨
    rippleAmount: 0.30,
    splashAmount: 0.35,
    fogBoost: 1.2,
    dropletAmount: 0.18,
  },
  storm: {
    id: 'storm',
    label: '暴雨积水',
    desc: '需求 9.4「暴雨：雨幕、镜头水珠、积水涟漪、远景雾化」；对应 M1 方案 §2.4 的暴雨预设（雨幕粒子 + 地面涟漪 + 镜头水珠）。',
    wetness: 1.0,
    rainAmount: 1.0,
    rippleAmount: 1.0,
    splashAmount: 1.0,
    fogBoost: 1.9,         // 能见度下降：雾浓度 ×1.9
    dropletAmount: 1.0,
  },
};

export const ROAD_ORDER = ['dry', 'wet', 'storm'];

/* ---------------- 可调倍率（面板滑块） ---------------- */

export const MULTIPLIERS = {
  rain:      { label: '雨强度', min: 0, max: 1.5, step: 0.01, def: 1, unit: '倍' },
  neon:      { label: '霓虹强度', min: 0, max: 2, step: 0.01, def: 1, unit: '倍' },
  fog:       { label: '雾浓度', min: 0, max: 2.5, step: 0.01, def: 1, unit: '倍' },
  exposure:  { label: '曝光', min: 0.5, max: 1.6, step: 0.01, def: 1, unit: '倍' },
};

/* ---------------- 待引擎侧实跑标定的参数（页面与文档共用一份） ---------------- */

export const PENDING = [
  '太阳 / 月亮角度与色温：现在按需求 9.3 的时段描述手填，引擎侧要用真实 HDRI 烘焙 + 太阳角实测。',
  '直射光强度与阴影贴图：现在用单方向光 + 跟随镜头的正交阴影相机，引擎侧要换 CSM 并标定低/中/高档。',
  '雾密度：现在用 FogExp2 的经验值，引擎侧要按体积雾 / 高度雾分别标定，WebGL 档还要再降。',
  'Bloom 阈值与强度：现在用 UnrealBloomPass 的经验值，引擎侧要按 URP Volume Bloom 重标（霓虹与车灯分开定阈）。',
  '湿地面反射：现在是平面反射（Reflector），锐利且不吃雾；引擎侧要按 M1 方案用平面反射贴图 + smoothness 贴图（高档 SSR）。',
  '路面粗糙度 / 积水遮罩：现在的干湿差异是 shader 里 mix 出来的，引擎侧要用真实 roughness / smoothness 贴图 + 积水深度分布。',
  '雨粒密度与速度：现在是 GPU 实例化雨条 + 固定下落速度，引擎侧要接真实粒子与风场。',
  '路面涟漪 / 溅水：现在是自写 additive 圆环与精灵，引擎侧要按 PBR 涟漪法线 + 粒子溅射重做。',
  '曝光与 ACES：现在用 three 的 ACESFilmicToneMapping，引擎侧要核对 URP 的 ACES / AgX 与曝光曲线。',
  '霓虹自发光强度（>1 的 HDR 值）：现在按经验给，引擎侧要用真实发光材质 + 发光图定标。',
];

/* ---------------- 展平与插值工具 ---------------- */

export const COLOR_KEYS = new Set([
  'skyTop', 'skyHorizon', 'skyGlow', 'skySunColor',
  'sunColor', 'hemiSky', 'hemiGround', 'ambientColor', 'fogColor',
  'gradeShadow', 'gradeHighlight',
]);

export const VEC_KEYS = new Set(['sunDir']);

/** 把光照态与路面态合并成一个扁平的渲染参数表（光照在前，路面覆盖同名键）。 */
export function mergeParams(lightingId, roadId) {
  return { ...LIGHTING[lightingId], ...ROAD[roadId] };
}

/** 在两个扁平参数表之间插值（颜色按 sRGB 数值线性插值，够用且稳定）。 */
export function lerpParams(out, from, to, t) {
  for (const key of Object.keys(to)) {
    const a = from[key], b = to[key];
    if (typeof b === 'number' && typeof a === 'number') out[key] = a + (b - a) * t;
    else if (Array.isArray(b)) out[key] = b.map((v, i) => a[i] + (v - a[i]) * t);
    else out[key] = b;
  }
  return out;
}
