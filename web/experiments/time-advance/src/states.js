/* 时段连续推进 参数口径表 —— 本实验台的唯一数值来源。
 *
 * 口径来源（只在这里写一次，页面与说明文档都引用本表）：
 *   需求文档 9.3 光照与时段      17:30 低角度暖光（黄金时刻）/ 18:30 天光转暗（蓝调时刻）/ 19:30 夜
 *   需求文档 9.3 风格            18:30 青橙对比最强；19:30 冷青 + 暖点光、湿热感
 *   需求文档 9.4 天气视觉        晴（强对比）/ 小雨（湿润反光）/ 暴雨（雨幕、涟漪、远景雾化）
 *   需求文档 9.6 后期处理清单    ACES、Bloom、体积雾、调色、暗角、胶片颗粒
 *   规划/M1-内容型垂直切片-设计方案.md §2.4  时段预设 + 湿地面平面反射贴图
 *
 * 时间轴：16:00 → 21:00（下班通勤核心时段），五个关键帧：
 *   16:00 傍晚前（太阳偏暖、天色将转、路灯霓虹未亮）
 *   17:30 黄昏（= 对照实验台 dusk 态，需求 9.3 黄金时刻锚点）
 *   18:30 蓝调（需求 9.3 独立锚点：青橙对比最强、路灯渐亮、霓虹初亮）
 *   19:30 夜（= 对照实验台 night 态，需求 9.3 夜锚点）
 *   21:00 深夜（更暗、雾更浓、霓虹依旧——夜市时段）
 * 相邻关键帧之间按时间线性插值（颜色按 sRGB 数值），推进时画面连续。
 *
 * 重要：除标注「需求基准」的量外，其余全部是 **web 端视觉调校值**，
 * 用来提前验证「时段连续推进」的观感方向，不是引擎结论。
 * 引擎侧实跑标定前一律按「待标定」处理。
 *
 * 本文件不包含任何玩法数值（速度 / 刹车 / 车流 / 事件），避免在 web/ 里养第二套规则。
 */

/* ---------------- 时间关键帧（16:00 → 21:00） ---------------- */

export const T_START = 16.0;      // 时间轴起点（小时，浮点）
export const T_END = 21.0;        // 时间轴终点
export const ANCHORS = [16.0, 17.5, 18.5, 19.5, 21.0];

export const FRAMES = {
  '16.0': {
    id: 't16', label: '16:00 傍晚前', time: '16:00',
    desc: '需求 9.3 时段轴起点：太阳仍高但已偏暖、天色开始转、路灯与霓虹未亮。',
    skyTop: 0x3f7fbf, skyHorizon: 0xd9b490, skyGlow: 0xc08a60, cityGlow: 0.42,
    skySunColor: 0xffe8c8, skySunSize: 0.03, skyStars: 0.0,
    sunDir: [0.55, 0.72, 0.42], sunColor: 0xffe4c0, sunIntensity: 2.6, sunShadow: 1,
    hemiSky: 0x9fb6d8, hemiGround: 0x5a5348, hemiIntensity: 0.92,
    ambientColor: 0xe8d2b8, ambientIntensity: 0.24,
    fogColor: 0xbcc4cc, fogDensity: 0.007,
    exposure: 1.02,
    bloomStrength: 0.28, bloomRadius: 0.55, bloomThreshold: 0.96,
    gradeShadow: 0x42536b, gradeHighlight: 0xffe9d2, gradeSat: 0.95, gradeContrast: 1.05,
    vignette: 0.38, grain: 0.006,
    lampIntensity: 0.0, lampEmissive: 0.06, neonIntensity: 0.18, coneStrength: 0.0, windowLit: 0.10,
  },
  '17.5': {
    id: 't1730', label: '17:30 黄昏', time: '17:30',
    desc: '需求 9.3「17:30 低角度暖光、长阴影；黄金时刻、玻璃幕墙反光；暖橙 + 冷影」。数值与对照实验台 dusk 态一致。',
    skyTop: 0x2b2f57, skyHorizon: 0xf08a3c, skyGlow: 0xff7a2e, cityGlow: 0.6,
    skySunColor: 0xffc27a, skySunSize: 0.05, skyStars: 0.12,
    sunDir: [0.86, 0.19, 0.47], sunColor: 0xff9a52, sunIntensity: 2.2, sunShadow: 1,
    hemiSky: 0x6d6ea2, hemiGround: 0x2b2520, hemiIntensity: 0.72,
    ambientColor: 0xff9c62, ambientIntensity: 0.26,
    fogColor: 0xb06545, fogDensity: 0.0135,
    exposure: 1.12,
    bloomStrength: 0.50, bloomRadius: 0.50, bloomThreshold: 0.90,
    gradeShadow: 0x2b3f6b, gradeHighlight: 0xffb066, gradeSat: 1.12, gradeContrast: 1.08,
    vignette: 0.55, grain: 0.010,
    lampIntensity: 0.5, lampEmissive: 0.8, neonIntensity: 0.70, coneStrength: 0.45, windowLit: 0.55,
  },
  '18.5': {
    id: 't1830', label: '18:30 蓝调', time: '18:30',
    desc: '需求 9.3 独立锚点「18:30 天光转暗；蓝调时刻、霓虹初亮；青橙对比最强」：天空转深青蓝、路灯渐亮、霓虹初亮，调色饱和度拉到最高。',
    skyTop: 0x0d1c3a, skyHorizon: 0x2e4a6b, skyGlow: 0x1c3550, cityGlow: 0.72,
    skySunColor: 0x9db8e8, skySunSize: 0.022, skyStars: 0.45,
    sunDir: [0.62, 0.10, 0.78], sunColor: 0x7f9fd8, sunIntensity: 0.85, sunShadow: 0,
    hemiSky: 0x2c3f63, hemiGround: 0x141a26, hemiIntensity: 0.62,
    ambientColor: 0x4a5f86, ambientIntensity: 0.28,
    fogColor: 0x24344c, fogDensity: 0.019,
    exposure: 1.2,
    bloomStrength: 0.62, bloomRadius: 0.48, bloomThreshold: 0.82,
    gradeShadow: 0x123a5e, gradeHighlight: 0x9fe8ff, gradeSat: 1.25, gradeContrast: 1.12,
    vignette: 0.68, grain: 0.013,
    lampIntensity: 0.75, lampEmissive: 1.5, neonIntensity: 0.85, coneStrength: 0.7, windowLit: 0.8,
  },
  '19.5': {
    id: 't1930', label: '19:30 夜', time: '19:30',
    desc: '需求 9.3「19:30 夜：路灯、店招、车灯；湿热感、霓虹主导；冷青 + 暖点光」。数值与对照实验台 night 态一致。',
    skyTop: 0x03060d, skyHorizon: 0x121e30, skyGlow: 0x33200f, cityGlow: 0.85,
    skySunColor: 0xcfe0ff, skySunSize: 0.02, skyStars: 1.0,
    sunDir: [-0.35, 0.62, -0.70], sunColor: 0x9dc0ff, sunIntensity: 0.42, sunShadow: 0,
    hemiSky: 0x1b2c46, hemiGround: 0x080b12, hemiIntensity: 0.5,
    ambientColor: 0x2a3a58, ambientIntensity: 0.3,
    fogColor: 0x070d18, fogDensity: 0.0255,
    exposure: 1.3,
    bloomStrength: 0.85, bloomRadius: 0.45, bloomThreshold: 0.72,
    gradeShadow: 0x0d2233, gradeHighlight: 0x8ef0ff, gradeSat: 1.2, gradeContrast: 1.14,
    vignette: 0.85, grain: 0.016,
    lampIntensity: 1.0, lampEmissive: 2.2, neonIntensity: 1.0, coneStrength: 1.0, windowLit: 1.0,
  },
  '21.0': {
    id: 't21', label: '21:00 深夜', time: '21:00',
    desc: '时间轴终点：比 19:30 更暗、雾更浓、路灯依旧、霓虹与夜市招牌全亮（需求 4.3 车流 21:00 后降到 40% 的时段）。',
    skyTop: 0x01030a, skyHorizon: 0x0b1422, skyGlow: 0x241a0c, cityGlow: 0.9,
    skySunColor: 0xb8c8e8, skySunSize: 0.018, skyStars: 1.0,
    sunDir: [-0.55, 0.35, -0.76], sunColor: 0x8fa8d8, sunIntensity: 0.28, sunShadow: 0,
    hemiSky: 0x131f33, hemiGround: 0x05080e, hemiIntensity: 0.42,
    ambientColor: 0x1d2a44, ambientIntensity: 0.26,
    fogColor: 0x04080f, fogDensity: 0.032,
    exposure: 1.34,
    bloomStrength: 0.9, bloomRadius: 0.44, bloomThreshold: 0.68,
    gradeShadow: 0x081c30, gradeHighlight: 0x8ef0ff, gradeSat: 1.22, gradeContrast: 1.16,
    vignette: 0.9, grain: 0.017,
    lampIntensity: 1.0, lampEmissive: 2.2, neonIntensity: 1.0, coneStrength: 1.0, windowLit: 0.85,
  },
};

/* ---------------- 路面态（正交维度，需求 9.4） ---------------- */

export const ROAD = {
  dry: {
    id: 'dry', label: '干地',
    desc: '需求 4.3「晴＝基准状态」；路面哑光、无反射、无雨。',
    wetness: 0.0, rainAmount: 0.0, rippleAmount: 0.0, splashAmount: 0.0,
    fogBoost: 1.0, dropletAmount: 0.0,
  },
  wet: {
    id: 'wet', label: '雨后湿地',
    desc: '需求 9.4「小雨：雨丝、地面湿润反光」；命名与数值沿用 dry-wet-motor 的三态口径。',
    wetness: 0.62, rainAmount: 0.18, rippleAmount: 0.30, splashAmount: 0.35,
    fogBoost: 1.2, dropletAmount: 0.18,
  },
  storm: {
    id: 'storm', label: '暴雨积水',
    desc: '需求 9.4「暴雨：雨幕、镜头水珠、积水涟漪、远景雾化」。',
    wetness: 1.0, rainAmount: 1.0, rippleAmount: 1.0, splashAmount: 1.0,
    fogBoost: 1.9, dropletAmount: 1.0,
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

/* ---------------- 待引擎侧实跑标定的参数 ---------------- */

export const PENDING = [
  '太阳 / 月亮角度与色温：现在按需求 9.3 的时段描述手填关键帧，引擎侧要用真实 HDRI 烘焙 + 太阳角实测。',
  '直射光强度与阴影贴图：现在用单方向光 + 跟随镜头的正交阴影相机，引擎侧要换 CSM 并标定低/中/高档。',
  '雾密度：现在用 FogExp2 的经验关键帧，引擎侧要按体积雾 / 高度雾分别标定，WebGL 档还要再降。',
  'Bloom 阈值与强度：引擎侧要按 URP Volume Bloom 重标（霓虹与车灯分开定阈）。',
  '湿地面反射：现在是平面反射（Reflector），锐利且不吃雾；引擎侧要按 M1 方案用平面反射贴图 + smoothness 贴图（高档 SSR）。',
  '路面粗糙度 / 积水遮罩：现在的干湿差异是 shader 里 mix 出来的，引擎侧要用真实 roughness / smoothness 贴图。',
  '雨粒密度与速度：现在是 GPU 实例化雨条 + 固定下落速度，引擎侧要接真实粒子与风场。',
  '曝光与 ACES：现在用 three 的 ACESFilmicToneMapping，引擎侧要核对 URP 的 ACES / AgX 与曝光曲线（连续时段下曝光曲线的形状尤其要实测）。',
  '霓虹自发光强度（>1 的 HDR 值）：引擎侧要用真实发光材质 + 发光图定标。',
  '时段关键帧之间的插值曲线：现在按时间线性插值，引擎侧要按真实天体高度角定曲线（黄昏转蓝调的拐点不在正中间）。',
];

/* ---------------- 展平与插值工具 ---------------- */

export const COLOR_KEYS = new Set([
  'skyTop', 'skyHorizon', 'skyGlow', 'skySunColor',
  'sunColor', 'hemiSky', 'hemiGround', 'ambientColor', 'fogColor',
  'gradeShadow', 'gradeHighlight',
]);

export const VEC_KEYS = new Set(['sunDir']);

/** 把时间（小时，浮点）解析为当前生效的扁平渲染参数表：关键帧插值 + 路面覆盖。 */
export function paramsAtTime(t, roadId) {
  const keys = ANCHORS;
  let i = 0;
  while (i < keys.length - 1 && t > keys[i + 1]) i++;
  const a = keys[i], b = keys[i + 1] ?? keys[i];
  let u = 0;
  if (b > a) u = Math.max(0, Math.min(1, (t - a) / (b - a)));
  const from = FRAMES[a.toFixed(1)], to = FRAMES[b.toFixed(1)] ?? FRAMES[a.toFixed(1)];
  const out = {};
  for (const key of Object.keys(to)) {
    const va = from[key], vb = to[key];
    if (typeof vb === 'number' && typeof va === 'number') out[key] = va + (vb - va) * u;
    else if (Array.isArray(vb)) out[key] = vb.map((v, k) => va[k] + (v - va[k]) * u);
    else out[key] = vb;
  }
  return { ...out, ...ROAD[roadId] };
}

/** 时间是否恰好落在锚点上。 */
export function atAnchor(t) {
  return ANCHORS.some(a => Math.abs(a - t) < 1e-6);
}
