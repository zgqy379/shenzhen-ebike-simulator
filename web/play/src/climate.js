// 四季 × 全天候气候系统（Web 成品线）
// 把「时段（白天/黄昏/蓝调/入夜/深夜）× 天气（晴/阴/小雨/暴雨/雷暴/台风前/回南天）× 季节（春/夏/秋/冬）」
// 组合成一份与 showcase world.applyPreset 完全同构的预设；旧 4 套场景（night-rain / dusk-wet / day-clear / dusk-to-night）
// 继续保留原版观感并作为分享链接/自动化测试兼容入口。
import { PRESETS } from '../../showcase/src/presets.js';

const deep = (o) => JSON.parse(JSON.stringify(o));
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

function hexToRgb(hex) {
  const n = parseInt(String(hex || '#000000').slice(1), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}
function rgbToHex(r, g, b) {
  return '#' + ((1 << 24) | (clamp(Math.round(r), 0, 255) << 16) | (clamp(Math.round(g), 0, 255) << 8) | clamp(Math.round(b), 0, 255)).toString(16).slice(1);
}
export function mixHex(a, b, t) {
  const A = hexToRgb(a), B = hexToRgb(b);
  const k = clamp(t, 0, 1);
  return rgbToHex(A[0] + (B[0] - A[0]) * k, A[1] + (B[1] - A[1]) * k, A[2] + (B[2] - A[2]) * k);
}
function luma(hex) {
  const [r, g, b] = hexToRgb(hex);
  return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
}

export const SEASONS = {
  spring: { label: '春', desc: '回南天 · 木棉与簕杜鹃' },
  summer: { label: '夏', desc: '午后雷阵雨 · 凤凰木' },
  autumn: { label: '秋', desc: '通透晴空 · 落羽杉与簕杜鹃' },
  winter: { label: '冬', desc: '湿冷海风 · 冬夜打边炉' }
};
export const TIMES = {
  day: { label: '白天', clock: 15 * 3600 + 30 * 60 },
  golden: { label: '黄昏', clock: 17 * 3600 + 20 * 60 },
  blue: { label: '蓝调', clock: 18 * 3600 + 5 * 60 },
  night: { label: '入夜', clock: 19 * 3600 + 30 * 60 },
  late: { label: '深夜', clock: 22 * 3600 + 30 * 60 }
};
export const CONDITIONS = {
  clear: { label: '晴', short: '晴', rain: 0, brakeMul: 1.0, lightning: false, wind: 0.08 },
  cloudy: { label: '阴', short: '阴', rain: 0, brakeMul: 1.05, lightning: false, wind: 0.12 },
  'light-rain': { label: '小雨', short: '小雨', rain: 0.28, brakeMul: 1.2, lightning: false, wind: 0.12 },
  storm: { label: '暴雨', short: '暴雨', rain: 0.88, brakeMul: 1.4, lightning: true, wind: 0.24 },
  thunder: { label: '雷暴', short: '雷暴', rain: 0.82, brakeMul: 1.4, lightning: true, wind: 0.28 },
  typhoon: { label: '台风前', short: '台风前', rain: 0.38, brakeMul: 1.25, lightning: false, wind: 0.62 },
  humid: { label: '回南天', short: '回南天', rain: 0.03, brakeMul: 1.15, lightning: false, wind: 0.05 }
};
export const SEASON_KEYS = Object.keys(SEASONS);
export const TIME_KEYS = Object.keys(TIMES);
export const CONDITION_KEYS = Object.keys(CONDITIONS);
export const LEGACY_KEYS = ['night-rain', 'dusk-wet', 'day-clear', 'dusk-to-night'];

// 时段基准预设（全部字段与 showcase PRESETS 同构，供 blendPresets 深度插值）
const SUN_SHADOW_ZERO = { edge: 1.2, soft: 2.0, strength: 0 };
const TIME_PRESETS = {
  day: {
    label: '白天', env: 'day-clear',
    sky: { top: '#1657c2', horizon: '#a9d1f2', ground: '#5b5e62', cloudColor: '#ffffff', cloud: 0.62, cityColor: '#ffffff', cityGlow: 0.0, sunColor: '#fff4d6' },
    fog: { color: '#a6c8e4', density: 0.0016 },
    exposure: 1.44,
    sun: { dir: [0.38, 0.78, 0.2], color: '#fff2d8', intensity: 9.4, shadow: true, roadColor: '#ffeacb', road: 2.8 },
    sunShadow: { edge: 1.2, soft: 1.9, strength: 0.82 },
    hemi: { sky: '#d6e9ff', ground: '#9a8568', intensity: 2.4 },
    skylineTint: 0.8,
    windowGlow: 0.0, windowBase: 0.22, shopGlow: 0.98, neon: 1.02,
    lamp: { color: '#ffd9b0', panel: 0.02, light: 0, cone: 0.0, glow: 0.0, road: 0.0 },
    hero: { color: '#ffe8c4', spot: 0, glow: 0.0, road: 0.0, spotColor: '#ffe8c4', lampR: 0.6, lampG: 0.62, lampB: 0.65 },
    tailGlow: 0.35,
    car: { color: '#fff2dc', spot: 0, cone: 0.0, road: 0.0, spotColor: '#fff2dc', lampR: 0.6, lampG: 0.62, lampB: 0.65, glow: 0.0 },
    rain: 0.0, wind: 0.07, wetness: 0.03, reflectStrength: 0.22, asphaltTint: '#b6b5b1', mist: 0.06,
    camFill: { intensity: 1.4, color: '#dbe9ff', distance: 9 }, heroRim: 0.8, heroFill: 0.5,
    roadAmbient: { color: '#cfe0f4', scale: 1.05 },
    bloom: { strength: 0.12, radius: 0.38, threshold: 1.05 },
    grade: { saturation: 1.08, contrast: 1.03, vignette: 0.32, grain: 0.005, chroma: 0.0003, shadowTint: '#f4f8ff', highlightTint: '#fffdf6' }
  },
  golden: {
    label: '黄昏', env: 'dusk-wet',
    sky: { top: '#2e5fa8', horizon: '#f4b06a', ground: '#5a4238', cloudColor: '#ffe4c4', cloud: 0.55, cityColor: '#ffb36b', cityGlow: 0.08, sunColor: '#ffd9a0' },
    fog: { color: '#e2a878', density: 0.0022 },
    exposure: 1.26,
    sun: { dir: [0.52, 0.26, -0.62], color: '#ffbf7a', intensity: 6.2, shadow: true, roadColor: '#ffb57a', road: 1.7 },
    sunShadow: { edge: 1.3, soft: 2.0, strength: 0.64 },
    hemi: { sky: '#c6d6f0', ground: '#86634a', intensity: 1.48 },
    skylineTint: 0.62,
    windowGlow: 0.28, windowBase: 0.22, shopGlow: 0.95, neon: 0.95,
    lamp: { color: '#ffc48f', panel: 0.15, light: 0, cone: 0, glow: 0.12, road: 0.3 },
    hero: { color: '#ffe8c4', spot: 8, glow: 0.22, road: 0.5, spotColor: '#ffe8c4', lampR: 1.2, lampG: 1.1, lampB: 0.95 },
    tailGlow: 0.5,
    car: { color: '#fff2dc', spot: 18, cone: 0.15, road: 0.6, spotColor: '#fff2dc', lampR: 1.2, lampG: 1.12, lampB: 0.95, glow: 0.18 },
    rain: 0.0, wind: 0.09, wetness: 0.1, reflectStrength: 0.35, asphaltTint: '#a99f96', mist: 0.18,
    camFill: { intensity: 1.8, color: '#f2d6c4', distance: 9 }, heroRim: 1.3, heroFill: 0.7,
    roadAmbient: { color: '#c9b6a8', scale: 0.72 },
    bloom: { strength: 0.26, radius: 0.44, threshold: 0.96 },
    grade: { saturation: 1.1, contrast: 1.02, vignette: 0.48, grain: 0.008, chroma: 0.0006, shadowTint: '#eef2ff', highlightTint: '#fff0da' }
  },
  blue: {
    label: '蓝调', env: 'night-rain',
    sky: { top: '#0a1a40', horizon: '#4a6a9a', ground: '#0a0e18', cloudColor: '#7c86a8', cloud: 0.55, cityColor: '#ffc07a', cityGlow: 0.55, sunColor: '#b6c6ff' },
    fog: { color: '#1c2d4a', density: 0.0042 },
    exposure: 1.14,
    sun: { dir: [0.25, 0.22, -0.94], color: '#c8d4ff', intensity: 1.15, shadow: true, roadColor: '#7f9cd0', road: 0.8 },
    sunShadow: { edge: 1.2, soft: 2.0, strength: 0.25 },
    hemi: { sky: '#7a92c8', ground: '#2a2c38', intensity: 1.05 },
    skylineTint: 0.7, windowGlow: 0.88, windowBase: 0.2, shopGlow: 0.92, neon: 1.05,
    lamp: { color: '#ffc48f', panel: 1.0, light: 55, cone: 0.7, glow: 0.75, road: 3.0 },
    hero: { color: '#ffe8c4', spot: 30, glow: 0.65, road: 2.0, spotColor: '#ffe8c4', lampR: 2.2, lampG: 2.0, lampB: 1.8 },
    tailGlow: 0.8,
    car: { color: '#fff2dc', spot: 80, cone: 0.65, road: 2.6, spotColor: '#fff2dc', lampR: 2.8, lampG: 2.5, lampB: 2.0, glow: 0.6 },
    rain: 0.0, wind: 0.1, wetness: 0.12, reflectStrength: 0.6, asphaltTint: '#8e929a', mist: 0.35,
    camFill: { intensity: 2.8, color: '#aec2ec', distance: 10 }, heroRim: 2.4, heroFill: 1.4,
    roadAmbient: { color: '#3c4f78', scale: 0.62 },
    bloom: { strength: 0.42, radius: 0.5, threshold: 0.86 },
    grade: { saturation: 1.06, contrast: 1.04, vignette: 0.62, grain: 0.014, chroma: 0.0008, shadowTint: '#e8f0ff', highlightTint: '#fff0de' }
  },
  night: {
    label: '入夜', env: 'night-rain',
    sky: { top: '#040918', horizon: '#182742', ground: '#03050a', cloudColor: '#2c3a58', cloud: 0.45, cityColor: '#ff9a5c', cityGlow: 0.62, sunColor: '#8fa8e0' },
    fog: { color: '#0c1728', density: 0.0066 },
    exposure: 1.2,
    sun: { dir: [-0.4, 0.72, -0.35], color: '#8fa8e0', intensity: 0.24, shadow: false, roadColor: '#1a2748', road: 0.9 },
    sunShadow: SUN_SHADOW_ZERO,
    hemi: { sky: '#546a98', ground: '#222833', intensity: 0.95 },
    skylineTint: 0.72, windowGlow: 0.98, windowBase: 0.2, shopGlow: 0.86, neon: 1.12,
    lamp: { color: '#ffbf85', panel: 1.3, light: 80, cone: 0.8, glow: 0.85, road: 3.8 },
    hero: { color: '#ffe8c4', spot: 46, glow: 0.75, road: 2.7, spotColor: '#ffe8c4', lampR: 3.0, lampG: 2.75, lampB: 2.25 },
    tailGlow: 0.9,
    car: { color: '#fff2dc', spot: 100, cone: 0.75, road: 3.2, spotColor: '#fff2dc', lampR: 3.2, lampG: 2.9, lampB: 2.2, glow: 0.7 },
    rain: 0.0, wind: 0.1, wetness: 0.12, reflectStrength: 0.65, asphaltTint: '#858b94', mist: 0.4,
    camFill: { intensity: 4.0, color: '#b6ccf2', distance: 10 }, heroRim: 3.8, heroFill: 2.2,
    roadAmbient: { color: '#2a3a58', scale: 0.55 },
    bloom: { strength: 0.5, radius: 0.52, threshold: 0.84 },
    grade: { saturation: 1.05, contrast: 1.05, vignette: 0.66, grain: 0.016, chroma: 0.0008, shadowTint: '#eaf2ff', highlightTint: '#fff4e6' }
  },
  late: {
    label: '深夜', env: 'night-rain',
    sky: { top: '#02040c', horizon: '#101a2e', ground: '#020307', cloudColor: '#202b42', cloud: 0.35, cityColor: '#ff9158', cityGlow: 0.45, sunColor: '#7f96d8' },
    fog: { color: '#09121f', density: 0.007 },
    exposure: 1.14,
    sun: { dir: [-0.4, 0.72, -0.35], color: '#8fa8e0', intensity: 0.2, shadow: false, roadColor: '#15213a', road: 0.7 },
    sunShadow: SUN_SHADOW_ZERO,
    hemi: { sky: '#4a5e88', ground: '#1c212b', intensity: 0.8 },
    skylineTint: 0.64, windowGlow: 0.72, windowBase: 0.18, shopGlow: 0.55, neon: 1.0,
    lamp: { color: '#ffb77a', panel: 1.1, light: 70, cone: 0.7, glow: 0.75, road: 3.4 },
    hero: { color: '#ffe8c4', spot: 46, glow: 0.75, road: 2.7, spotColor: '#ffe8c4', lampR: 3.0, lampG: 2.75, lampB: 2.25 },
    tailGlow: 0.9,
    car: { color: '#fff2dc', spot: 100, cone: 0.75, road: 3.2, spotColor: '#fff2dc', lampR: 3.2, lampG: 2.9, lampB: 2.2, glow: 0.7 },
    rain: 0.0, wind: 0.1, wetness: 0.14, reflectStrength: 0.62, asphaltTint: '#7c838d', mist: 0.45,
    camFill: { intensity: 3.6, color: '#aebfe8', distance: 10 }, heroRim: 3.2, heroFill: 1.9,
    roadAmbient: { color: '#24324e', scale: 0.45 },
    bloom: { strength: 0.48, radius: 0.52, threshold: 0.84 },
    grade: { saturation: 1.02, contrast: 1.06, vignette: 0.72, grain: 0.018, chroma: 0.0008, shadowTint: '#e6efff', highlightTint: '#fff4e6' }
  }
};

export function timeOfDayAt(clockSec) {
  const t = ((Number(clockSec) % 86400) + 86400) % 86400;
  const h = t / 3600;
  if (h >= 5.5 && h < 16.5) return 'day';
  if (h >= 16.5 && h < 17.75) return 'golden';
  if (h >= 17.75 && h < 18.85) return 'blue';
  if (h >= 18.85 && h < 21.5) return 'night';
  return 'late';
}

export function canonicalClockForLegacy(key) {
  if (key === 'day-clear') return TIMES.day.clock;
  if (key === 'dusk-wet') return TIMES.golden.clock;
  if (key === 'night-rain') return TIMES.night.clock;
  return 18 * 3600;
}

function applyCondition(p, condKey, timeKey) {
  const c = CONDITIONS[condKey] || CONDITIONS.clear;
  const dark = ['blue', 'night', 'late'].includes(timeKey);
  const dayish = timeKey === 'day' || timeKey === 'golden';
  p.condition = condKey;
  p.lightning = !!c.lightning;
  p.wind = c.wind;
  p.rain = c.rain;
  p.wetness = clamp(p.wetness, 0, 1);
  p.env = TIME_PRESETS[timeKey].env;

  if (condKey === 'clear') {
    p.rain = 0;
    p.wetness = timeKey === 'day' ? 0.03 : dark ? 0.07 : 0.08;
    p.reflectStrength = Math.min(p.reflectStrength, dark ? 0.66 : 0.34);
    p.wind = 0.08;
    p.foliageTint = '#ffffff';
    return p;
  }

  if (condKey === 'cloudy') {
    p.sky.top = mixHex(p.sky.top, dark ? '#2b3442' : '#5d6f86', 0.72);
    p.sky.horizon = mixHex(p.sky.horizon, dark ? '#3a4658' : '#c3ccd6', 0.7);
    p.sky.ground = mixHex(p.sky.ground, '#4e535b', 0.65);
    p.sky.cloudColor = mixHex(p.sky.cloudColor, '#d8dee6', 0.8);
    p.sky.cloud = Math.max(p.sky.cloud, 0.96);
    p.sky.cityGlow *= 0.3;
    p.sun.intensity *= 0.28;
    p.sun.color = mixHex(p.sun.color, '#dfe7f0', 0.6);
    if (p.sunShadow) p.sunShadow.strength *= 0.35;
    p.hemi.sky = mixHex(p.hemi.sky, '#bcc8d6', 0.55);
    p.hemi.ground = mixHex(p.hemi.ground, '#777b80', 0.5);
    p.hemi.intensity *= 1.05;
    p.fog.color = mixHex(p.fog.color, '#9aa7b5', 0.65);
    p.fog.density = Math.max(p.fog.density, 0.0018) * 1.35 + 0.0008;
    p.exposure *= 0.97;
    p.windowGlow = Math.max(p.windowGlow, dark ? p.windowGlow : 0.18);
    p.shopGlow = Math.max(p.shopGlow, 0.9);
    p.neon = Math.max(p.neon, 0.95);
    p.wetness = Math.max(p.wetness, 0.2);
    p.reflectStrength = Math.max(p.reflectStrength, 0.36);
    p.mist *= 1.3;
    p.roadAmbient.color = mixHex(p.roadAmbient.color, '#9aa7b8', 0.5);
    p.roadAmbient.scale *= 0.86;
    p.grade.saturation *= 0.94;
    p.env = dark ? 'night-rain' : 'dusk-wet';
    return p;
  }

  if (condKey === 'light-rain') {
    if (dayish) {
      p.sky.top = mixHex(p.sky.top, '#394f66', 0.68);
      p.sky.horizon = mixHex(p.sky.horizon, '#94a2b2', 0.62);
      p.sky.ground = mixHex(p.sky.ground, '#3e444b', 0.6);
      p.sky.cloudColor = mixHex(p.sky.cloudColor, '#aab4c0', 0.75);
      p.sky.cloud = Math.max(p.sky.cloud, 0.95);
      p.sun.intensity *= 0.38;
      p.sun.color = mixHex(p.sun.color, '#cfd9e6', 0.65);
      if (p.sunShadow) p.sunShadow.strength *= 0.32;
      p.exposure *= timeKey === 'day' ? 0.9 : 1.0;
      p.hemi.intensity *= 0.98;
    } else {
      p.sky.top = mixHex(p.sky.top, '#0a1626', 0.5);
      p.sky.horizon = mixHex(p.sky.horizon, '#243447', 0.5);
      p.sky.cloudColor = mixHex(p.sky.cloudColor, '#3a4a5e', 0.7);
      p.sky.cloud = Math.max(p.sky.cloud, 0.95);
      p.sun.intensity *= 0.6;
      p.exposure *= 1.02;
    }
    p.hemi.sky = mixHex(p.hemi.sky, '#8fa2b8', 0.4);
    p.fog.color = mixHex(p.fog.color, '#5f7184', 0.65);
    p.fog.density = Math.max(p.fog.density, 0.0032) * 1.45 + 0.0006;
    p.rain = 0.28;
    p.wetness = Math.max(p.wetness, 0.74);
    p.reflectStrength = Math.max(p.reflectStrength, 0.78);
    p.windowGlow = Math.max(p.windowGlow, dark ? p.windowGlow : 0.25);
    p.shopGlow = Math.max(p.shopGlow, 0.9);
    p.neon = Math.max(p.neon, 0.98);
    p.lamp.panel = Math.max(p.lamp.panel, dark ? p.lamp.panel : 0.45);
    p.lamp.light = Math.max(p.lamp.light, dark ? p.lamp.light : 16);
    p.lamp.cone = Math.max(p.lamp.cone, dark ? p.lamp.cone : 0.28);
    p.lamp.glow = Math.max(p.lamp.glow, dark ? p.lamp.glow : 0.3);
    p.lamp.road = Math.max(p.lamp.road, dark ? p.lamp.road : 1.2);
    p.roadAmbient.color = mixHex(p.roadAmbient.color, '#627180', 0.5);
    p.roadAmbient.scale *= 0.86;
    p.mist = Math.max(p.mist, 0.55);
    p.asphaltTint = mixHex(p.asphaltTint, '#7d848c', 0.55);
    p.grade.saturation *= 0.97;
    p.grade.contrast *= 1.01;
    p.bloom.strength = Math.max(p.bloom.strength, 0.26);
    p.env = dark ? 'night-rain' : 'dusk-wet';
    return p;
  }

  if (condKey === 'storm' || condKey === 'thunder') {
    if (timeKey === 'day' || timeKey === 'golden') {
      // 午后雷阵雨/暴雨：保留白天的可读性（明亮灰蓝云层、湿亮路面、少量提前亮起的灯），不要压成深夜
      p.sky.top = mixHex(p.sky.top, '#4a6278', 0.85);
      p.sky.horizon = mixHex(p.sky.horizon, '#94a6b6', 0.8);
      p.sky.ground = mixHex(p.sky.ground, '#525a62', 0.75);
      p.sky.cloudColor = mixHex(p.sky.cloudColor, '#768594', 0.88);
      p.sky.cloud = 1.0;
      p.sky.cityGlow = Math.max(p.sky.cityGlow, 0.06);
      p.sun.intensity = Math.min(p.sun.intensity, 3.2);
      p.sun.color = '#d0dae6';
      p.sun.shadow = true;
      if (p.sunShadow) p.sunShadow.strength *= 0.26;
      p.hemi.sky = '#b9c6d4'; p.hemi.ground = '#6f7479';
      p.hemi.intensity = timeKey === 'day' ? 2.7 : 2.0;
      p.fog.color = '#6f8090';
      p.fog.density = timeKey === 'day' ? 0.004 : 0.0048;
      p.exposure = timeKey === 'day' ? 1.32 : 1.1;
      p.windowGlow = Math.max(p.windowGlow, 0.18);
      p.windowBase = 0.2;
      p.shopGlow = Math.max(p.shopGlow, 0.88);
      p.neon = Math.max(p.neon, 0.96);
      p.lamp.panel = Math.max(p.lamp.panel, 0.22);
      p.lamp.light = Math.max(p.lamp.light, 14);
      p.lamp.cone = Math.max(p.lamp.cone, 0.22);
      p.lamp.glow = Math.max(p.lamp.glow, 0.3);
      p.lamp.road = Math.max(p.lamp.road, 0.9);
      p.hero.spot = Math.max(p.hero.spot, 24);
      p.hero.glow = Math.max(p.hero.glow, 0.55);
      p.car.spot = Math.max(p.car.spot, 40);
      p.car.glow = Math.max(p.car.glow, 0.4);
      p.tailGlow = Math.max(p.tailGlow, 0.7);
      p.camFill.intensity = Math.max(p.camFill.intensity, 2.0);
      p.heroRim = Math.max(p.heroRim || 0, 1.8);
      p.heroFill = Math.max(p.heroFill || 0, 1.0);
      p.roadAmbient.color = '#93a3b4';
      p.roadAmbient.scale = 1.0;
      p.bloom = { strength: 0.18, radius: 0.46, threshold: 1.0 };
      p.grade.saturation = 0.98; p.grade.contrast = 1.04; p.grade.vignette = 0.44;
      p.lightning = condKey === 'thunder' || condKey === 'storm';
    } else {
      const nr = deep(PRESETS['night-rain']);
      for (const k of ['sky', 'fog', 'sun', 'hemi', 'lamp', 'hero', 'car', 'roadAmbient', 'bloom', 'grade', 'camFill']) p[k] = nr[k];
      p.exposure = timeKey === 'late' ? 1.12 : 1.2;
      p.windowGlow = timeKey === 'late' ? 0.86 : 0.95;
      p.shopGlow = timeKey === 'late' ? 0.6 : 0.68;
      p.neon = 1.12;
      p.sky = deep(nr.sky);
      p.sky.cloud = 0.98;
      if (timeKey === 'blue') p.sky.horizon = mixHex(p.sky.horizon, '#3a5170', 0.35);
      p.sunShadow = SUN_SHADOW_ZERO;
      p.camFill = deep(nr.camFill);
      p.heroRim = nr.heroRim; p.heroFill = nr.heroFill;
      p.grade = deep(nr.grade);
    }
    p.sunShadow = p.sunShadow || SUN_SHADOW_ZERO;
    p.foliageTint = '#ffffff';
    p.rain = condKey === 'thunder' ? 0.82 : 0.88;
    p.wetness = 1.0;
    p.reflectStrength = 1.0;
    p.asphaltTint = '#8c9299';
    p.mist = 1.0;
    p.wind = condKey === 'thunder' ? 0.28 : 0.24;
    p.env = 'night-rain';
    if (condKey === 'thunder') {
      p.sky.top = mixHex(p.sky.top, '#20303f', 0.2);
      p.fog.density = Math.max(p.fog.density, 0.0052) + 0.0004;
      p.exposure *= 0.95;
      p.grade.vignette = Math.min(0.66, p.grade.vignette + 0.04);
      p.lightning = true;
    }
    return p;
  }

  if (condKey === 'typhoon') {
    p.sky.top = mixHex(p.sky.top, dark ? '#1a2a3a' : '#2e4354', 0.62);
    p.sky.horizon = mixHex(p.sky.horizon, dark ? '#3a5064' : '#95a6b4', 0.58);
    p.sky.cloudColor = mixHex(p.sky.cloudColor, '#6f7e8e', 0.8);
    p.sky.cloud = 0.98;
    p.sun.intensity *= 0.4;
    if (p.sunShadow) p.sunShadow.strength *= 0.25;
    p.hemi.sky = mixHex(p.hemi.sky, '#9fb0c0', 0.35);
    p.hemi.intensity *= 0.96;
    p.fog.color = mixHex(p.fog.color, '#7f8f9c', 0.55);
    p.fog.density = Math.max(p.fog.density, 0.003) * 1.35 + 0.001;
    p.exposure *= timeKey === 'day' ? 0.92 : 1.04;
    p.rain = 0.38;
    p.wetness = Math.max(p.wetness, 0.6);
    p.reflectStrength = Math.max(p.reflectStrength, 0.68);
    p.wind = 0.62;
    p.mist = Math.max(p.mist, 0.78);
    p.windowGlow = Math.max(p.windowGlow, dark ? p.windowGlow : 0.38);
    p.shopGlow = Math.max(p.shopGlow, 0.95);
    p.neon = Math.max(p.neon, 1.0);
    p.lamp.panel = Math.max(p.lamp.panel, dark ? p.lamp.panel : 0.5);
    p.lamp.light = Math.max(p.lamp.light, dark ? p.lamp.light : 22);
    p.lamp.cone = Math.max(p.lamp.cone, dark ? p.lamp.cone : 0.35);
    p.lamp.glow = Math.max(p.lamp.glow, dark ? p.lamp.glow : 0.35);
    p.lamp.road = Math.max(p.lamp.road, dark ? p.lamp.road : 1.5);
    p.roadAmbient.color = mixHex(p.roadAmbient.color, '#6f8394', 0.45);
    p.roadAmbient.scale *= dark ? 1.0 : 0.86;
    if (dark) { p.camFill.intensity = Math.max(p.camFill.intensity || 0, 4.6); p.roadAmbient.color = mixHex(p.roadAmbient.color, '#8fa4bc', 0.4); }
    p.grade.saturation *= 0.99;
    p.grade.contrast *= 1.02;
    p.env = dark ? 'night-rain' : 'dusk-wet';
    p.foliageTint = '#ffffff';
    return p;
  }

  if (condKey === 'humid') {
    p.sky.top = mixHex(p.sky.top, dark ? '#26394a' : '#7d93a6', 0.55);
    p.sky.horizon = mixHex(p.sky.horizon, dark ? '#5b6c78' : '#c2ced2', 0.7);
    p.sky.ground = mixHex(p.sky.ground, '#6e777c', 0.55);
    p.sky.cloudColor = mixHex(p.sky.cloudColor, '#c8cfd2', 0.75);
    p.sky.cloud = Math.max(p.sky.cloud, 0.86);
    p.sun.intensity *= 0.45;
    p.sun.color = mixHex(p.sun.color, '#d9e2e6', 0.6);
    if (p.sunShadow) p.sunShadow.strength *= 0.3;
    p.hemi.intensity *= 1.08;
    p.hemi.sky = mixHex(p.hemi.sky, '#c2d0d6', 0.45);
    p.fog.color = mixHex(p.fog.color, '#a6b3b8', 0.78);
    p.fog.density = Math.max(p.fog.density, 0.0042) * 1.8 + 0.0012;
    p.exposure *= 0.98;
    p.rain = 0.03;
    p.wetness = 0.9;
    p.reflectStrength = Math.max(p.reflectStrength, 0.85);
    p.wind = 0.05;
    p.mist = Math.max(1.6, p.mist * 1.8);
    p.windowGlow = Math.max(p.windowGlow, dark ? p.windowGlow : 0.24);
    p.shopGlow = Math.max(p.shopGlow, 0.92);
    p.neon = Math.max(p.neon, 0.98);
    p.roadAmbient.color = mixHex(p.roadAmbient.color, '#8a9aa4', 0.6);
    p.roadAmbient.scale *= 0.95;
    p.grade.saturation *= 0.9;
    p.grade.contrast *= 0.95;
    p.bloom.strength *= 0.8;
    p.bloom.threshold += 0.08;
    p.env = dark ? 'night-rain' : 'dusk-wet';
    p.foliageTint = '#ffffff';
    return p;
  }

  return p;
}

function applySeason(p, seasonKey, timeKey) {
  const dark = ['blue', 'night', 'late'].includes(timeKey);
  if (seasonKey === 'spring') {
    p.foliageTint = '#e6ffd9';
    p.sun.color = mixHex(p.sun.color, '#fff2dc', 0.25);
    p.hemi.intensity *= 1.02;
    p.grade.saturation *= 1.03;
    p.fog.color = mixHex(p.fog.color, '#bfe0d2', 0.12);
  } else if (seasonKey === 'summer') {
    p.foliageTint = '#d9ffe0';
    p.sun.intensity *= 1.06;
    p.sky.top = mixHex(p.sky.top, '#1264d8', 0.12);
    p.grade.saturation *= 1.05;
  } else if (seasonKey === 'autumn') {
    p.foliageTint = '#ffe2a6';
    p.sun.color = mixHex(p.sun.color, '#ffd2a0', 0.45);
    p.sun.intensity *= 1.02;
    p.sky.top = mixHex(p.sky.top, '#2a66c0', 0.08);
    p.fog.density *= 0.85;
    p.fog.color = mixHex(p.fog.color, '#e6c8a8', 0.22);
    p.grade.saturation *= 1.04;
    p.grade.highlightTint = mixHex(p.grade.highlightTint, '#fff0d4', 0.4);
  } else if (seasonKey === 'winter') {
    p.foliageTint = '#cfdce0';
    p.sun.color = mixHex(p.sun.color, '#dfeaff', 0.4);
    p.sun.intensity *= 0.86;
    p.hemi.intensity *= 0.93;
    p.sky.top = mixHex(p.sky.top, '#6f8db5', 0.18);
    p.fog.density *= 1.12;
    p.fog.color = mixHex(p.fog.color, '#c4d2de', 0.25);
    p.grade.saturation *= 0.94;
    p.grade.contrast *= 1.02;
    if (dark) p.windowGlow = Math.min(1.1, p.windowGlow + 0.04);
  }
  p.season = seasonKey;
  p.seasonLabel = SEASONS[seasonKey].label;
  return p;
}

export function composeClimate({ season = 'summer', weather = 'clear', clockSec = TIMES.day.clock, time = null } = {}) {
  const sk = SEASONS[season] ? season : 'summer';
  const wk = CONDITIONS[weather] ? weather : 'clear';
  // time 显式传入时以所选时段为准（避免游戏时钟推进 1 分钟/秒导致白天 1 分钟后就自动跳到黄昏）；否则按时钟推算
  const timeKey = TIMES[time] ? time : timeOfDayAt(clockSec);
  const p = applyCondition(deep(TIME_PRESETS[timeKey]), wk, timeKey);
  applySeason(p, sk, timeKey);
  const meta = {
    mode: 'combo', combo: true,
    season: sk, seasonLabel: SEASONS[sk].label,
    time: timeKey, timeLabel: TIMES[timeKey].label,
    weather: wk, weatherLabel: CONDITIONS[wk].label, short: CONDITIONS[wk].short,
    label: `${SEASONS[sk].label} · ${TIMES[timeKey].label} · ${CONDITIONS[wk].label}`,
    clockSec,
    rainAmount: p.rain, wind: p.wind, wetness: p.wetness,
    brakeMul: CONDITIONS[wk].brakeMul, lightning: !!p.lightning,
    env: p.env
  };
  p.label = meta.label; p.short = meta.short;
  p.combo = true; p.mode = 'combo';
  p.rainAmount = p.rain;
  p.brakeMul = meta.brakeMul;
  p.timeKey = timeKey;
  return { preset: p, meta };
}

export const LEGACY_META = {
  'night-rain': { mode: 'legacy', combo: false, key: 'night-rain', season: 'summer', seasonLabel: '夏', time: 'night', timeLabel: '入夜', weather: 'storm', weatherLabel: '暴雨', short: '暴雨', label: '雨夜霓虹', lightning: true, wind: 0.11, wetness: 1.0, brakeMul: 1.4, rainAmount: 0.88, env: 'night-rain' },
  'dusk-wet': { mode: 'legacy', combo: false, key: 'dusk-wet', season: 'autumn', seasonLabel: '秋', time: 'golden', timeLabel: '黄昏', weather: 'light-rain', weatherLabel: '小雨', short: '小雨', label: '黄昏雨后', lightning: false, wind: 0.09, wetness: 0.88, brakeMul: 1.2, rainAmount: 0.22, env: 'dusk-wet' },
  'day-clear': { mode: 'legacy', combo: false, key: 'day-clear', season: 'summer', seasonLabel: '夏', time: 'day', timeLabel: '白天', weather: 'clear', weatherLabel: '晴', short: '晴', label: '晴日街景', lightning: false, wind: 0.08, wetness: 0.03, brakeMul: 1.0, rainAmount: 0.0, env: 'day-clear' },
  'dusk-to-night': { mode: 'dynamic', combo: false, key: 'dusk-to-night', season: 'autumn', seasonLabel: '秋', time: 'golden', timeLabel: '黄昏→入夜', weather: 'light-rain', weatherLabel: '小雨', short: '连续时段', label: '黄昏→入夜', lightning: false, wind: 0.1, wetness: 0.9, brakeMul: 1.3, rainAmount: 0.55, env: 'dusk-wet' }
};

export function selectionFromLegacy(key, clockSec) {
  if (key === 'dusk-to-night') {
    const tk = timeOfDayAt(clockSec);
    return { season: 'autumn', time: tk, weather: 'light-rain' };
  }
  const m = LEGACY_META[key] || LEGACY_META['night-rain'];
  return { season: m.season, time: m.time, weather: m.weather };
}

// 旧场景兼容预设：保留原始观感，只补齐 blendPresets 所需字段与季节染色字段
export function legacyPreset(key) {
  const k = PRESETS[key] ? key : 'night-rain';
  const p = deep(PRESETS[k]);
  p.foliageTint = '#ffffff';
  p.combo = false;
  p.mode = 'legacy';
  p.env = PRESETS[k].env;
  p.condition = LEGACY_META[k] ? LEGACY_META[k].weather : 'storm';
  p.season = LEGACY_META[k] ? LEGACY_META[k].season : 'summer';
  p.timeKey = LEGACY_META[k] ? LEGACY_META[k].time : 'night';
  p.rainAmount = p.rain;
  p.brakeMul = LEGACY_META[k] ? LEGACY_META[k].brakeMul : 1.4;
  p.lightning = k === 'night-rain' || k === 'dusk-to-night';
  if (k === 'dusk-wet') p.sunShadow = { edge: 1.2, soft: 1.9, strength: 0.45 };
  return p;
}

export function legacyMeta(key, extra = {}) {
  const m = LEGACY_META[key] || LEGACY_META['night-rain'];
  return { ...m, ...extra };
}

export function climateContext(meta) {
  if (!meta) return { season: 'summer', time: 'night', condition: 'storm' };
  return { season: meta.season || 'summer', time: meta.time || 'day', condition: meta.weather || 'clear' };
}