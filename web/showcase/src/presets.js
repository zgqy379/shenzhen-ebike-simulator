export const PRESETS = {
  'night-rain': {
    label: '雨夜霓虹',
    env: 'night-rain',
    sky: { top: '#030712', horizon: '#14273f', ground: '#04060a', cloudColor: '#223654', cloud: 0.95, cityColor: '#ff9158', cityGlow: 0.72, sunColor: '#7f96d8' },
    fog: { color: '#0c1828', density: 0.0078 },
    exposure: 1.2,
    sun: { dir: [-0.4, 0.72, -0.35], color: '#8fa8e0', intensity: 0.3, shadow: false, roadColor: '#1a2740', road: 1.0 },
    hemi: { sky: '#566d99', ground: '#232831', intensity: 1.0 },
    skylineTint: 0.72,
    windowGlow: 0.95, windowBase: 0.2, shopGlow: 0.68, neon: 1.12,
    lamp: { color: '#ffbf85', panel: 1.4, light: 88, cone: 0.85, glow: 0.9, road: 4.2 },
    hero: { color: '#ffe8c4', spot: 58, glow: 0.8, road: 3.0, spotColor: '#ffe8c4', lampR: 3.0, lampG: 2.75, lampB: 2.25 },
    tailGlow: 0.95,
    car: { color: '#fff2dc', spot: 110, cone: 0.8, road: 3.6, spotColor: '#fff2dc', lampR: 3.4, lampG: 3.0, lampB: 2.3, glow: 0.75 },
    rain: 0.88, wind: 0.11, wetness: 1.0, reflectStrength: 1.0, asphaltTint: '#8c9299', mist: 1.0,
    camFill: { intensity: 4.5, color: '#b6ccf2', distance: 10 }, heroRim: 4.5, heroFill: 2.6,
    roadAmbient: { color: '#2c3c58', scale: 0.6 },
    bloom: { strength: 0.44, radius: 0.5, threshold: 0.88 },
    grade: { saturation: 1.05, contrast: 1.04, vignette: 0.68, grain: 0.018, chroma: 0.0008, shadowTint: '#eaf2ff', highlightTint: '#fff4e6' }
  },
  'dusk-wet': {
    label: '黄昏雨后',
    env: 'dusk-wet',
    sky: { top: '#162a5c', horizon: '#e88a60', ground: '#120d12', cloudColor: '#8c5f82', cloud: 0.78, cityColor: '#ff9a5c', cityGlow: 0.26, sunColor: '#ffd6a0' },
    fog: { color: '#6e4658', density: 0.0048 },
    exposure: 1.08,
    sun: { dir: [0.25, 0.22, -0.94], color: '#ffb678', intensity: 2.4, shadow: true, roadColor: '#ff9b6b', road: 0.8 },
    hemi: { sky: '#9a86c4', ground: '#382a26', intensity: 0.95 },
    skylineTint: 0.48,
    windowGlow: 0.62, windowBase: 0.25, shopGlow: 0.80, neon: 0.95,
    lamp: { color: '#ffc48f', panel: 0.9, light: 34, cone: 0.5, glow: 0.68, road: 2.2 },
    hero: { color: '#ffe8c4', spot: 16, glow: 0.55, road: 1.6, spotColor: '#ffe8c4', lampR: 2.1, lampG: 1.95, lampB: 1.7 },
    tailGlow: 0.8,
    car: { color: '#fff2dc', spot: 55, cone: 0.5, road: 2.0, spotColor: '#fff2dc', lampR: 2.6, lampG: 2.4, lampB: 1.9, glow: 0.55 },
    rain: 0.22, wind: 0.09, wetness: 0.88, reflectStrength: 0.9, asphaltTint: '#8f8d92', mist: 0.7,
    camFill: { intensity: 2.2, color: '#d8c4e6', distance: 9 }, heroRim: 1.4, heroFill: 0.8,
    roadAmbient: { color: '#5a4a66', scale: 0.52 },
    bloom: { strength: 0.38, radius: 0.5, threshold: 0.9 },
    grade: { saturation: 1.06, contrast: 1.03, vignette: 0.64, grain: 0.014, chroma: 0.0008, shadowTint: '#e6e2ff', highlightTint: '#fff0dc' }
  },
  'day-clear': {
    label: '晴日街景',
    env: 'day-clear',
    sky: { top: '#1a5ec8', horizon: '#b0d4f2', ground: '#55585e', cloudColor: '#ffffff', cloud: 0.78, cityColor: '#ffffff', cityGlow: 0.0, sunColor: '#fff6dd' },
    fog: { color: '#a8c6e2', density: 0.0022 },
    exposure: 1.36,
    sun: { dir: [0.42, 0.82, 0.24], color: '#fff0d2', intensity: 8.6, shadow: true, roadColor: '#ffe9c8', road: 2.5 },
    sunShadow: { edge: 1.2, soft: 1.9, strength: 0.76 },
    hemi: { sky: '#cfe4ff', ground: '#8a7b68', intensity: 2.0 },
    skylineTint: 0.7,
    windowGlow: 0.0, windowBase: 0.2, shopGlow: 0.78, neon: 0.72,
    lamp: { color: '#ffd9b0', panel: 0.02, light: 0, cone: 0.0, glow: 0.0, road: 0.0 },
    hero: { color: '#ffe8c4', spot: 0, glow: 0.0, road: 0.0, spotColor: '#ffe8c4', lampR: 0.55, lampG: 0.57, lampB: 0.6 },
    tailGlow: 0.3,
    car: { color: '#fff2dc', spot: 0, cone: 0.0, road: 0.0, spotColor: '#fff2dc', lampR: 0.55, lampG: 0.57, lampB: 0.6, glow: 0.0 },
    rain: 0.0, wind: 0.08, wetness: 0.04, reflectStrength: 0.28, asphaltTint: '#b0afab', mist: 0.1,
    roadAmbient: { color: '#c2d4ec', scale: 0.95 },
    bloom: { strength: 0.12, radius: 0.38, threshold: 1.05 },
    grade: { saturation: 1.02, contrast: 1.0, vignette: 0.35, grain: 0.006, chroma: 0.0004, shadowTint: '#f3f7ff', highlightTint: '#fffdf7' }
  }
};

// 两套预设之间按 t∈[0,1] 深度插值（用于「黄昏→入夜」连续时段；颜色按 sRGB 十六进制线性插值）
export function blendPresets(a, b, t) {
  const k = Math.max(0, Math.min(1, t));
  const hexLerp = (x, y) => {
    const px = parseInt(x.slice(1), 16), py = parseInt(y.slice(1), 16);
    const r = Math.round(((px >> 16) & 255) * (1 - k) + ((py >> 16) & 255) * k);
    const g = Math.round(((px >> 8) & 255) * (1 - k) + ((py >> 8) & 255) * k);
    const bl = Math.round((px & 255) * (1 - k) + (py & 255) * k);
    return '#' + ((1 << 24) | (r << 16) | (g << 8) | bl).toString(16).slice(1);
  };
  const lerp = (x, y) => {
    if (typeof x === 'number' && typeof y === 'number') return x + (y - x) * k;
    if (typeof x === 'string' && typeof y === 'string' && x[0] === '#' && y[0] === '#' && x.length === 7 && y.length === 7) return k <= 0 ? x : k >= 1 ? y : hexLerp(x, y);
    if (Array.isArray(x) && Array.isArray(y)) return x.map((v, i) => lerp(v, y[i] ?? v));
    if (x && typeof x === 'object' && y && typeof y === 'object') {
      const out = {};
      for (const key of new Set([...Object.keys(x), ...Object.keys(y)])) {
        if (key in x && key in y) out[key] = lerp(x[key], y[key]);
        else out[key] = key in x ? x[key] : y[key];
      }
      return out;
    }
    return k < 0.5 ? x : y;
  };
  const out = lerp(a, b);
  out.label = k < 0.5 ? a.label : b.label;
  out.env = k < 0.55 ? a.env : b.env;
  out._blend = k;
  return out;
}
