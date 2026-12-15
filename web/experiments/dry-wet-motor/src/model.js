// 干湿路面 / 电机响应对照实验：数值模型（纯函数，无 DOM、无物理引擎、无第三方依赖）。
//
// 口径边界（重要）：
//   需求基准值不写在这里，由 app.js 从 web/src/params.js（单一数据源）注入：
//     需求 5.3：最高速度 25 km/h、0→20 km/h 4.5 s、20 km/h 干地刹车距离 3.2 m、
//               最小转弯半径 1.8 m、车身最大倾角 18°
//     需求 4.3：小雨刹车距离 ×1.2、暴雨 ×1.4、新国标电鸡 400 W、雨天抓地力下降
//   本文件里的质量 / 滚阻 / 风阻 / 传动效率 / 齿比 / 基速 / 摩擦系数 μ /
//   驱动轮载荷占比 / 转向一阶滞后，全部是「实验台假设参数」，不是需求基准，
//   页面与说明文档里必须按这个口径标注，不得当验收证据。
//
// 模型范围：一维纵向动力学（牵引力受附着上限、滚阻、风阻）+ 运动学转向（需求 5.3 半径公式）。
// 不建模：车轮转动惯量、载荷转移、ABS/TCS、悬挂与路面不平、电池内阻、骑手姿态。

export const LAB_PARAMS = {
  // ---- 整车（实验台假设） ----
  massKg: 85,              // 骑手 + 整车
  rollResist: 0.012,       // 滚阻系数 Crr
  airDensity: 1.2,         // kg/m³
  dragArea: 0.35,          // CdA
  driveLoadShare: 0.45,    // 驱动轮承担的法向载荷占比（湿路起步打滑的关键假设）
  steerLagTau: 0.12,       // 转向一阶滞后时间常数（s）

  // ---- 电机（实验台假设；额定功率 400 W 出自需求 4.3 车辆表） ----
  motorPowerW: 400,        // 额定功率（需求 4.3：新国标电鸡 400 W）
  motorEfficiency: 0.85,   // 电机 + 传动综合效率
  baseRpm: 400,            // 恒扭矩段上限转速（与额定功率共同决定扭矩曲线）
  gearRatio: 12,           // 齿比（电机转数 / 车轮转数）
  maxRpm: 4000,            // 电机最高转速
  regenStrength: 0.35,     // 动能回收强度（占额定功率的比例）

  // ---- 摩擦系数 μ（实验台假设；需求只说「雨天抓地力下降」，没给数） ----
  muLong: { dry: 1.00, rain: 0.50, storm: 0.40 },
  muLat: { dry: 1.00, rain: 0.80, storm: 0.70 }
};

export const CONDITION_KEYS = ['dry', 'rain', 'storm'];
export const CONDITION_LABEL = { dry: '干路面', rain: '小雨', storm: '暴雨' };

const G = 9.81;

// 需求 5.3 干地 20 km/h 刹车 3.2 m → 等效匀减速；需求 4.3 的倍率作用在距离上
export function brakeDecel(anchors, brakeMul) {
  const v20 = 20 / 3.6;
  const aDry = (v20 * v20) / (2 * anchors.brakeDistanceM);
  return aDry / brakeMul;
}

// 电机在车轮侧的驱动力需求（N）：恒扭矩段 + 恒功率段。
// v = 0 时取恒扭矩值（电机静止仍有力矩），否则起步会永远为 0。
export function motorForce(v, p) {
  const omegaBase = (p.baseRpm * 2 * Math.PI) / 60;
  const torqueCap = (p.gearRatio * (p.motorPowerW / omegaBase) * p.motorEfficiency) / p.wheelRadiusM;
  if (v <= 0.05) return torqueCap;
  const omegaMotor = (p.gearRatio * v) / p.wheelRadiusM;
  const powerCap = (p.motorPowerW * p.motorEfficiency) / v;
  return Math.min(torqueCap, powerCap);
}

// 电机最高转速对应的理论车速（m/s）
export function motorSpeedLimit(p) {
  return ((p.maxRpm * 2 * Math.PI) / 60) * p.wheelRadiusM / p.gearRatio;
}

// 动能回收时的制动力（N）与回馈功率（W）：回馈功率恒定，力随速度下降
export function regenForce(v, p) {
  if (v <= 0.05 || p.regenStrength <= 0) return 0;
  return (p.regenStrength * p.motorPowerW * p.motorEfficiency) / v;
}
export function regenPower(v, p) {
  return v > 0.05 ? p.regenStrength * p.motorPowerW * p.motorEfficiency : 0;
}

// 纵向一步积分。
// 制动口径：需求 5.3 的「刹车距离 3.2 m @20 km/h」是整车净减速（含滚阻风阻）后的距离，
// 所以先由目标距离反推净减速度，再把阻力算进去求轮胎需要提供的力，最后与附着上限比。
function step(state, dt, throttle, brake, p, mu) {
  const { massKg, rollResist, airDensity, dragArea, driveLoadShare } = p;
  const gripDrive = mu * driveLoadShare * massKg * G;   // 驱动轮附着上限
  const gripBrake = mu * massKg * G;                    // 制动（前后轮合计，实验台简化）

  const rolling = state.v > 0.01 ? rollResist * massKg * G : 0;
  const aero = 0.5 * airDensity * dragArea * state.v * state.v;

  let fg = 0;        // 轮胎对地面的作用力（正 = 向前）
  let demand = 0;    // 轮胎需要提供的力（正 = 驱动，负 = 制动力）
  let slip = false;
  let a;

  if (throttle) {
    demand = motorForce(state.v, p);
    fg = Math.min(demand, gripDrive);
    slip = demand > gripDrive + 1e-9;
    a = (fg - rolling - aero) / massKg;
  } else if (brake) {
    const aReq = state.brakeDecel;                      // 目标净减速度
    const tireNeed = Math.max(0, massKg * aReq - rolling - aero);
    demand = -tireNeed;
    const applied = Math.min(tireNeed, gripBrake);
    slip = tireNeed > gripBrake + 1e-9;
    fg = -applied;
    a = -(applied + rolling + aero) / massKg;
  } else {
    const r = regenForce(state.v, p);
    demand = -r;
    const applied = Math.min(r, gripDrive);   // 动能回收作用在驱动轮上
    slip = r > gripDrive + 1e-9;
    fg = -applied;
    a = -(applied + rolling + aero) / massKg;
  }

  const nv = Math.max(0, Math.min(state.vMax, state.v + a * dt));
  const nx = state.x + ((state.v + nv) / 2) * dt;

  return {
    v: nv,
    x: nx,
    t: state.t + dt,
    fg,
    demand,
    slip,
    util: Math.abs(demand) > 1e-6 ? Math.abs(fg / demand) : 1,
    a
  };
}

// 加速实验：静止起步全油门，记录 0→20 km/h 用时与距离、打滑指标。
export function simulateAccel(anchors, p, condition, mu, jitter = 0) {
  const dt = 0.005;
  const st = { v: 0, x: 0, t: 0, vMax: anchors.maxSpeedMs, brakeDecel: brakeDecel(anchors, condition.brakeMul) };
  const series = [];
  let t020 = null, x020 = null, t0025 = null, x0025 = null;
  let slipTime = 0, gapPeak = 0, utilMin = 1;
  const muEff = mu * (1 + jitter);

  while (st.t < 30 && st.v < anchors.maxSpeedMs - 1e-6) {
    const s = step(st, dt, true, false, p, muEff);
    if (s.slip) { slipTime += dt; gapPeak = Math.max(gapPeak, s.demand - s.fg); }
    utilMin = Math.min(utilMin, s.util);
    Object.assign(st, s);
    if (t020 === null && st.v * 3.6 >= 20) { t020 = st.t; x020 = st.x; }
    if (t0025 === null && st.v * 3.6 >= 25) { t0025 = st.t; x0025 = st.x; }
    if (series.length === 0 || st.t - series[series.length - 1].t >= 0.05) {
      series.push({ t: st.t, v: st.v * 3.6, fg: s.fg, util: s.util });
    }
  }
  return { t020, x020, t0025, x0025, vEnd: st.v * 3.6, xEnd: st.x, slipTime, gapPeak, utilMin, series };
}

// 制动实验：从 20 km/h 全制动，记录距离与时间。
export function simulateBrake(anchors, p, condition, mu, jitter = 0) {
  const dt = 0.005;
  const st = { v: 20 / 3.6, x: 0, t: 0, vMax: anchors.maxSpeedMs, brakeDecel: brakeDecel(anchors, condition.brakeMul) };
  const series = [];
  const muEff = mu * (1 + jitter);
  while (st.v > 0.001 && st.t < 20) {
    const s = step(st, dt, false, true, p, muEff);
    Object.assign(st, s);
    if (series.length === 0 || st.t - series[series.length - 1].t >= 0.05) {
      series.push({ t: st.t, v: st.v * 3.6, fg: s.fg });
    }
  }
  return { distance: st.x, time: st.t, series };
}

// 收油滑行 / 动能回收实验：从 20 km/h 松油门，记录 3 秒后的速度与减速度。
export function simulateCoast(anchors, p, mu, jitter = 0) {
  const dt = 0.005;
  const st = { v: 20 / 3.6, x: 0, t: 0, vMax: anchors.maxSpeedMs, brakeDecel: 0 };
  const series = [];
  const muEff = mu * (1 + jitter);
  let v3 = null;
  while (st.t < 3.2) {
    const s = step(st, dt, false, false, p, muEff);
    Object.assign(st, s);
    if (v3 === null && st.t >= 3) v3 = st.v * 3.6;
    if (series.length === 0 || st.t - series[series.length - 1].t >= 0.05) {
      series.push({ t: st.t, v: st.v * 3.6 });
    }
  }
  const vEnd = v3 === null ? st.v * 3.6 : v3;
  // 减速度用 m/s²（速度差先转 m/s）
  return { v3: vEnd, decel: ((20 - vEnd) / 3) / 3.6, power: regenPower(20 / 3.6, p), series };
}

// 转向实验：给定速度下满舵的稳态转弯半径、所需侧向加速度、倾角，以及两个安全速度上限。
// 倾角按需求 5.3 视为「过弯自动减速」的触发阈值，不当作摩擦上限。
export function simulateSteer(anchors, p, condition, muLat, speedKmh) {
  const v = speedKmh / 3.6;
  const radiusTarget = anchors.minTurnRadius + anchors.turnRadiusGain * v;   // 需求 5.3 + 工程系数
  const aReq = (v * v) / radiusTarget;
  const aGrip = muLat * G;
  const leanDeg = Math.atan(aReq / G) * 180 / Math.PI;
  const resp90 = 2.302585 * p.steerLagTau;
  // 侧滑时实际可用的最小半径（要更缓的弯）
  const radiusGrip = aGrip > 1e-6 ? (v * v) / aGrip : Infinity;
  // 满舵偏航率：目标（按需求半径公式）受附着上限截断
  const yawRateTarget = v / radiusTarget;          // rad/s
  const yawRateMax = Math.min(yawRateTarget, aGrip / v);
  const yawRateLimited = yawRateMax < yawRateTarget - 1e-9;
  const radiusEffective = yawRateMax > 1e-9 ? v / yawRateMax : Infinity;
  // 解 v² / (R0 + k v) = a  →  安全过弯速度
  const safeSpeed = (a) => {
    const k = anchors.turnRadiusGain, R0 = anchors.minTurnRadius;
    const disc = (a * k) ** 2 + 4 * a * R0;
    return ((a * k + Math.sqrt(disc)) / 2) * 3.6;
  };
  return {
    speedKmh,
    radiusTarget,
    radiusGrip,
    radiusEffective,
    yawRateTarget,
    yawRateMax,
    yawRateLimited,
    aReq,
    aGrip,
    gripMargin: aGrip - aReq,
    leanDeg,
    leanOverLimit: leanDeg > anchors.maxLeanDeg + 1e-6,
    slip: aReq > aGrip + 1e-9,
    resp90,
    safeSpeedGrip: safeSpeed(aGrip),
    safeSpeedLean: safeSpeed(G * Math.tan(anchors.maxLeanRad))
  };
}

// 电机扭矩曲线采样（画图用）：恒扭矩段 + 恒功率段
export function motorCurve(anchors, p) {
  const out = [];
  const omegaBase = (p.baseRpm * 2 * Math.PI) / 60;
  for (let v = 0; v <= anchors.maxSpeedMs; v += 0.1) {
    const omegaMotor = (p.gearRatio * v) / p.wheelRadiusM;
    const torque = omegaMotor > 1e-6
      ? Math.min(p.motorPowerW / omegaMotor, p.motorPowerW / omegaBase)
      : p.motorPowerW / omegaBase;
    out.push({
      vKmh: v * 3.6,
      torqueNm: torque,
      forceN: (torque * p.gearRatio * p.motorEfficiency) / p.wheelRadiusM
    });
  }
  return out;
}

// 确定性随机（重复运行的扰动用）：mulberry32
export function makeRng(seed) {
  let a = seed >>> 0;
  return function () {
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// 统计：均值 / 标准差 / 变异系数 / 极值
// 均值为 0 时变异系数无定义（除零）→ 记 0（恒为零的量本身没有离散）
export function stats(values) {
  const arr = values.filter(v => Number.isFinite(v));
  if (arr.length === 0) return { n: 0, mean: NaN, sd: NaN, cv: NaN, min: NaN, max: NaN };
  const mean = arr.reduce((s, v) => s + v, 0) / arr.length;
  const sd = Math.sqrt(arr.reduce((s, v) => s + (v - mean) ** 2, 0) / arr.length);
  return {
    n: arr.length,
    mean,
    sd,
    cv: mean !== 0 ? (sd / Math.abs(mean)) * 100 : 0,
    min: Math.min(...arr),
    max: Math.max(...arr)
  };
}
