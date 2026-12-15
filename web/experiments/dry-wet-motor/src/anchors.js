// 需求口径锚点：从 web/src/params.js（单一数据源）取基准值，不在本文件重复写数字。
// 只取「需求 5.3 / 4.3 的基准值」，不受 URL 查询串覆盖影响 —— 实验台默认值必须等于需求口径。
import { PARAM_DEFS, WEATHER_PRESETS } from '../../../src/params.js';

const base = key => PARAM_DEFS[key].base;

export const ANCHORS = {
  // 需求 5.3
  maxSpeedMs: base('maxSpeed') / 3.6,
  accelTimeS: base('accelTime'),
  brakeDistanceM: base('brakeDistance'),
  minTurnRadius: base('minTurnRadius'),
  turnRadiusGain: base('turnRadiusGain'),
  maxLeanRad: (base('maxLean') * Math.PI) / 180,
  maxLeanDeg: base('maxLean'),
  wheelRadiusM: base('wheelRadius'),
  // 需求 4.3
  rainBrakeMul: base('rainBrakeMul'),
  stormBrakeMul: base('stormBrakeMul'),
  // 需求 4.3 车辆表：新国标电鸡 400 W
  motorRatedW: 400
};

// 三种路面条件的刹车倍数口径：干 ×1.0（需求 5.3 基准），小雨 ×1.2 / 暴雨 ×1.4（需求 4.3）
export const CONDITIONS = {
  dry: { key: 'dry', label: '干路面', brakeMul: 1, src: '需求 5.3 干地 3.2 m（×1.0）' },
  rain: { key: 'rain', label: '小雨', brakeMul: ANCHORS.rainBrakeMul, src: '需求 4.3 小雨：抓地力下降、刹车距离 ×1.2' },
  storm: { key: 'storm', label: '暴雨', brakeMul: ANCHORS.stormBrakeMul, src: '需求 4.3 暴雨：刹车距离 ×1.4、积水路段' }
};

// 需求出处文案（页面与导出共用）
export const REQUIREMENT_SOURCES = {
  maxSpeed: '需求 5.3 最高速度 25 km/h（新国标上限，不提供破解）',
  accelTime: '需求 5.3 0→20 km/h 加速 4.5 s（加速迟滞感）',
  brakeDistance: '需求 5.3 刹车距离（20 km/h 干地）3.2 m',
  minTurnRadius: '需求 5.3 最小转弯半径 1.8 m（窄巷可通行）',
  maxLean: '需求 5.3 车身最大倾角 18°（过弯自动减速）',
  rainBrakeMul: '需求 4.3 小雨：刹车距离 ×1.2',
  stormBrakeMul: '需求 4.3 暴雨：刹车距离 ×1.4',
  motorRatedW: '需求 4.3 车辆表：新国标电鸡 25 km/h、400 W、合规',
  turnRadiusGain: '工程实现值：半径 = 最小转弯半径 + 系数 × 速度（原型原为写死 0.45）'
};

export const WEATHER_STAGE = WEATHER_PRESETS;
