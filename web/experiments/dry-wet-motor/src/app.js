// 干湿路面与电机响应对照实验台 —— 交互层。
//
// 数据流：params.js（需求基准） → anchors.js → model.js（数值模型） → 本文件渲染 / 导出。
// 本文件不含任何游戏规则、事件或玩法逻辑，只做参数实验与观感比较。

import { ANCHORS, CONDITIONS, REQUIREMENT_SOURCES } from './anchors.js';
import {
  LAB_PARAMS, CONDITION_KEYS,
  simulateAccel, simulateBrake, simulateCoast, simulateSteer,
  motorCurve, motorSpeedLimit, regenPower,
  makeRng, stats
} from './model.js';

// ---------- 可调参数定义 ----------
// src 字段标注口径来源；src 里没有的即实验台假设值。
const MOTOR_PARAMS = [
  { key: 'motorPowerW', label: '额定功率', unit: 'W', min: 100, max: 1500, step: 10, src: REQUIREMENT_SOURCES.motorRatedW },
  { key: 'baseRpm', label: '恒扭矩段上限转速', unit: 'rpm', min: 100, max: 2000, step: 10, src: '实验台假设：扭矩曲线拐点' },
  { key: 'gearRatio', label: '齿比', unit: '电机转/轮转', min: 4, max: 30, step: 0.5, src: '实验台假设：决定轮端扭矩与极速' },
  { key: 'maxRpm', label: '电机最高转速', unit: 'rpm', min: 1000, max: 12000, step: 100, src: '实验台假设：决定理论极速' },
  { key: 'motorEfficiency', label: '传动效率', unit: '×', min: 0.5, max: 0.98, step: 0.01, src: '实验台假设' },
  { key: 'regenStrength', label: '动能回收强度', unit: '占额定功率', min: 0, max: 1, step: 0.05, src: '实验台假设：收油回馈力度' }
];

const VEHICLE_PARAMS = [
  { key: 'massKg', label: '整车 + 骑手质量', unit: 'kg', min: 40, max: 160, step: 1, src: '实验台假设' },
  { key: 'driveLoadShare', label: '驱动轮法向载荷占比', unit: '×', min: 0.2, max: 1, step: 0.01, src: '实验台假设：决定湿路起步打滑门槛' },
  { key: 'steerLagTau', label: '转向一阶滞后 τ', unit: 's', min: 0.02, max: 0.5, step: 0.01, src: '实验台假设：决定转向响应' },
  { key: 'rollResist', label: '滚阻系数 Crr', unit: '×', min: 0.002, max: 0.05, step: 0.001, src: '实验台假设' },
  { key: 'dragArea', label: '风阻面积 CdA', unit: 'm²', min: 0.1, max: 1.2, step: 0.01, src: '实验台假设' }
];

const state = {
  condition: 'dry',
  runs: 8,
  seed: 20261214,
  params: { ...LAB_PARAMS }
};

// ---------- 计算 ----------
function buildModelParams() {
  const p = { ...state.params, wheelRadiusM: ANCHORS.wheelRadiusM };
  p.muLong = { ...LAB_PARAMS.muLong };
  p.muLat = { ...LAB_PARAMS.muLat };
  return p;
}

// 单次运行（带附着扰动）
function runOnce(p, condKey, jitter) {
  const cond = CONDITIONS[condKey];
  const muL = p.muLong[condKey];
  const muT = p.muLat[condKey];
  const accel = simulateAccel(ANCHORS, p, cond, muL, jitter);
  const brake = simulateBrake(ANCHORS, p, cond, muL, jitter);
  const coast = simulateCoast(ANCHORS, p, muL, jitter);
  const steer = simulateSteer(ANCHORS, p, cond, muT, 20);
  const steer25 = simulateSteer(ANCHORS, p, cond, muT, 25);
  return { accel, brake, coast, steer, steer25, condKey };
}

// 重复运行 + 统计
function runRepeated(p, condKey) {
  const rng = makeRng(state.seed);
  const runs = [];
  for (let i = 0; i < state.runs; i++) {
    const jitter = (rng() * 2 - 1) * 0.03;   // ±3% 附着扰动
    runs.push(runOnce(p, condKey, jitter));
  }
  const pick = (f) => runs.map(f).filter(v => Number.isFinite(v));
  return {
    runs,
    stat: {
      t020: stats(pick(r => r.accel.t020)),
      accelDist20: stats(pick(r => r.accel.x020)),
      accelDist25: stats(pick(r => r.accel.x0025)),
      brakeDist: stats(pick(r => r.brake.distance)),
      brakeTime: stats(pick(r => r.brake.time)),
      coastDecel: stats(pick(r => r.coast.decel)),
      coastV3: stats(pick(r => r.coast.v3)),
      slipTime: stats(pick(r => r.accel.slipTime)),
      utilMin: stats(pick(r => r.accel.utilMin))
    }
  };
}

// 三个条件都算一遍（曲线同图对照）
function computeAll() {
  const p = buildModelParams();
  const per = {};
  for (const k of CONDITION_KEYS) {
    const rep = runRepeated(p, k);
    const jitter = 0;
    const nominal = runOnce(p, k, jitter);
    per[k] = { ...rep, nominal, mean: rep.stat };
  }
  return { p, per };
}

// ---------- 渲染 ----------
const $ = id => document.getElementById(id);

function fmt(v, digits = 2) {
  if (!Number.isFinite(v)) return '—';
  return v.toFixed(digits);
}

function renderConditionSeg() {
  const seg = $('cond-seg');
  seg.innerHTML = '';
  for (const k of CONDITION_KEYS) {
    const b = document.createElement('button');
    b.type = 'button';
    b.textContent = CONDITIONS[k].label;
    b.setAttribute('aria-pressed', String(state.condition === k));
    b.dataset.cond = k;
    b.addEventListener('click', () => { state.condition = k; render(); });
    seg.appendChild(b);
  }
  const c = CONDITIONS[state.condition];
  $('cond-note').innerHTML =
    `当前：<b>${c.label}</b>　刹车倍数 ×${c.brakeMul}　<span class="req">${c.src}</span>`;
}

function renderSliders(defs, hostId) {
  const host = $(hostId);
  host.innerHTML = '';
  for (const d of defs) {
    const lab = document.createElement('label');
    lab.className = 'row';
    const val = state.params[d.key];
    lab.innerHTML =
      `<span class="lab"><span>${d.label}</span><span class="val" data-v="${d.key}">${val} ${d.unit}</span></span>` +
      `<input type="range" data-k="${d.key}" min="${d.min}" max="${d.max}" step="${d.step}" value="${val}">` +
      `<span class="src">${d.src}</span>`;
    const input = lab.querySelector('input');
    input.addEventListener('input', () => {
      state.params[d.key] = Number(input.value);
      const v = lab.querySelector('[data-v]');
      v.textContent = `${input.value} ${d.unit}`;
      render();
    });
    host.appendChild(lab);
  }
}

function row(label, dry, rain, storm, unit, digits = 2, higherIsBetter = false) {
  const d = (v, base) => {
    // 基准为 0 时百分比无定义（除零）→ 不显示百分比，避免出现 Inf%
    if (!Number.isFinite(v) || !Number.isFinite(base) || base === 0) return '';
    const rel = ((v - base) / Math.abs(base)) * 100;
    const sign = rel >= 0 ? '+' : '';
    return `${sign}${rel.toFixed(0)}%`;
  };
  const better = (v, base) => {
    if (!Number.isFinite(v) || !Number.isFinite(base) || base === 0) return '';
    const ok = higherIsBetter ? v > base : v < base;
    return Math.abs(v - base) < 1e-9 ? '' : (ok ? '优' : '劣');
  };
  return `<tr><td>${label}</td>` +
    `<td class="num dry">${fmt(dry, digits)}</td>` +
    `<td class="num rain">${fmt(rain, digits)}</td>` +
    `<td class="num storm">${fmt(storm, digits)}</td>` +
    `<td class="delta">${d(rain, dry)} / ${d(storm, dry)} ${better(rain, dry)}${better(storm, dry)}</td>` +
    `<td class="req">${unit}</td></tr>`;
}

function renderCompare(res) {
  const { per } = res;
  const g = k => per[k].nominal;
  const rows = [
    row('0→20 km/h 用时', g('dry').accel.t020, g('rain').accel.t020, g('storm').accel.t020, 's', 2, false),
    row('0→20 km/h 距离', g('dry').accel.x020, g('rain').accel.x020, g('storm').accel.x020, 'm', 1, false),
    row('0→25 km/h 距离', g('dry').accel.x0025, g('rain').accel.x0025, g('storm').accel.x0025, 'm', 1, false),
    row('20 km/h 制动距离', g('dry').brake.distance, g('rain').brake.distance, g('storm').brake.distance, 'm', 2, false),
    row('20 km/h 制动时间', g('dry').brake.time, g('rain').brake.time, g('storm').brake.time, 's', 2, false),
    row('起步打滑持续时间', g('dry').accel.slipTime, g('rain').accel.slipTime, g('storm').accel.slipTime, 's', 2, false),
    row('牵引利用率最低值', g('dry').accel.utilMin, g('rain').accel.utilMin, g('storm').accel.utilMin, '×', 2, true),
    row('20 km/h 稳态转弯半径', g('dry').steer.radiusTarget, g('rain').steer.radiusTarget, g('storm').steer.radiusTarget, 'm', 2, false),
    row('20 km/h 有效转弯半径（受附着限）', g('dry').steer.radiusEffective, g('rain').steer.radiusEffective, g('storm').steer.radiusEffective, 'm', 2, false),
    row('20 km/h 所需侧向加速度', g('dry').steer.aReq, g('rain').steer.aReq, g('storm').steer.aReq, 'm/s²', 2, false),
    row('抓地上限（侧向）', g('dry').steer.aGrip, g('rain').steer.aGrip, g('storm').steer.aGrip, 'm/s²', 2, true),
    row('安全过弯速度（抓地）', g('dry').steer.safeSpeedGrip, g('rain').steer.safeSpeedGrip, g('storm').steer.safeSpeedGrip, 'km/h', 1, true),
    row('转向 90% 响应时间', g('dry').steer.resp90, g('rain').steer.resp90, g('storm').steer.resp90, 's', 3, false),
    row('收油 3 s 滑行减速', g('dry').coast.decel, g('rain').coast.decel, g('storm').coast.decel, 'm/s²', 3, false)
  ];
  $('cmp-table').innerHTML =
    `<thead><tr><th>量</th><th>干路面</th><th>小雨</th><th>暴雨</th><th>雨 vs 干</th><th>单位</th></tr></thead><tbody>${rows.join('')}</tbody>`;

  const cd = g('dry'), cr = g('rain'), cs = g('storm');
  $('cmp-note').innerHTML =
    `需求对照：干地 0→20 km/h 用时 <b>${fmt(cd.accel.t020)} s</b>（需求 5.3 = ${ANCHORS.accelTimeS} s）；` +
    `干地 20 km/h 制动距离 <b>${fmt(cd.brake.distance)} m</b>（需求 5.3 = ${ANCHORS.brakeDistanceM} m）；` +
    `小雨制动距离 <b>${fmt(cr.brake.distance)} m</b>（= ${ANCHORS.brakeDistanceM} × ${ANCHORS.rainBrakeMul}）；` +
    `暴雨 <b>${fmt(cs.brake.distance)} m</b>（= ${ANCHORS.brakeDistanceM} × ${ANCHORS.stormBrakeMul}）。` +
    `<br>当前条件「${CONDITIONS[state.condition].label}」：起步打滑 ${fmt(g(state.condition).accel.slipTime)} s，` +
    `转向 90% 响应 ${fmt(g(state.condition).steer.resp90, 3)} s。`;
}

function renderStats(res) {
  const { per } = res;
  const k = state.condition;
  const s = per[k].stat;
  const items = [
    ['0→20 km/h 用时', s.t020, 's', 3],
    ['0→20 km/h 距离', s.accelDist20, 'm', 3],
    ['20 km/h 制动距离', s.brakeDist, 'm', 3],
    ['20 km/h 制动时间', s.brakeTime, 's', 3],
    ['起步打滑持续时间', s.slipTime, 's', 3],
    ['收油 3 s 滑行减速', s.coastDecel, 'm/s²', 4]
  ];
  const rows = items.map(([label, st, unit, dg]) => {
    const cvBadge = Number.isFinite(st.cv)
      ? (st.cv < 1 ? '<span class="badge ok">稳定</span>' : st.cv < 5 ? '<span class="badge">可用</span>' : '<span class="badge warn">离散大</span>')
      : '<span class="badge warn">无数据</span>';
    return `<tr><td>${label}</td><td class="num">${st.n}</td><td class="num">${fmt(st.mean, dg)}</td>` +
      `<td class="num">${fmt(st.sd, dg)}</td><td class="num">${fmt(st.cv, 2)}%</td>` +
      `<td class="num">${fmt(st.min, dg)} ~ ${fmt(st.max, dg)}</td><td>${unit}</td><td>${cvBadge}</td></tr>`;
  });
  $('stat-table').innerHTML =
    `<thead><tr><th>量</th><th>n</th><th>均值</th><th>标准差</th><th>变异系数</th><th>极值</th><th>单位</th><th>稳定度</th></tr></thead>` +
    `<tbody>${rows.join('')}</tbody>`;
}

function drawChart(canvas, series, opts) {
  const dpr = window.devicePixelRatio || 1;
  const cssW = canvas.clientWidth || 900;
  const cssH = Number(canvas.getAttribute('height'));
  canvas.width = Math.round(cssW * dpr);
  canvas.height = Math.round(cssH * dpr);
  const ctx = canvas.getContext('2d');
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, cssW, cssH);

  const padL = 46, padR = 14, padT = 12, padB = 30;
  const w = cssW - padL - padR, h = cssH - padT - padB;
  const xMax = opts.xMax, yMax = opts.yMax;

  ctx.strokeStyle = 'rgba(255,255,255,.10)';
  ctx.fillStyle = '#9AA4AE';
  ctx.font = '11px system-ui';
  ctx.lineWidth = 1;
  for (let i = 0; i <= 4; i++) {
    const y = padT + (h * i) / 4;
    ctx.beginPath(); ctx.moveTo(padL, y); ctx.lineTo(padL + w, y); ctx.stroke();
    ctx.textAlign = 'right'; ctx.textBaseline = 'middle';
    ctx.fillText(fmt(yMax - (yMax * i) / 4, opts.yDigits), padL - 6, y);
  }
  for (let i = 0; i <= 5; i++) {
    const x = padL + (w * i) / 5;
    ctx.beginPath(); ctx.moveTo(x, padT); ctx.lineTo(x, padT + h); ctx.stroke();
    ctx.textAlign = 'center'; ctx.textBaseline = 'top';
    ctx.fillText(fmt((xMax * i) / 5, 0), x, padT + h + 6);
  }
  ctx.textAlign = 'left';
  ctx.fillText(opts.xLabel, padL, cssH - 12);
  ctx.save();
  ctx.translate(12, padT + h / 2);
  ctx.rotate(-Math.PI / 2);
  ctx.textAlign = 'center';
  ctx.fillText(opts.yLabel, 0, 0);
  ctx.restore();

  for (const s of series) {
    if (!s.points || s.points.length === 0) continue;
    ctx.strokeStyle = s.color;
    ctx.lineWidth = s.width || 2;
    ctx.setLineDash(s.dash || []);
    ctx.beginPath();
    let started = false;
    for (const p of s.points) {
      const px = padL + (Math.min(p.x, xMax) / xMax) * w;
      const py = padT + h - (Math.min(p.y, yMax) / yMax) * h;
      if (!started) { ctx.moveTo(px, py); started = true; } else ctx.lineTo(px, py);
    }
    ctx.stroke();
    ctx.setLineDash([]);
  }
}

function renderCharts(res) {
  const { per, p } = res;
  const colors = { dry: '#5FD38D', rain: '#4DA3FF', storm: '#FF8A3D' };
  drawChart($('chart-accel'),
    CONDITION_KEYS.map(k => ({
      color: colors[k], width: 2,
      points: per[k].nominal.accel.series.map(s => ({ x: s.t, y: s.v }))
    })),
    { xMax: 10, yMax: 30, xLabel: '时间 t（s）', yLabel: '速度（km/h）', yDigits: 0 });

  $('legend').innerHTML = CONDITION_KEYS.map(k =>
    `<span class="badge" style="color:${colors[k]};border-color:${colors[k]}55">${CONDITIONS[k].label}</span>`).join(' ')
    + `<span class="req">　同一模型、同一参数，只切换路面条件</span>`;

  const curve = motorCurve(ANCHORS, p);
  drawChart($('chart-torque'),
    [
      { color: '#2EC4B6', width: 2, points: curve.map(c => ({ x: c.vKmh, y: c.torqueNm })) }
    ],
    { xMax: ANCHORS.maxSpeedMs * 3.6, yMax: Math.max(...curve.map(c => c.torqueNm)) * 1.15, xLabel: '车速（km/h）', yLabel: '电机扭矩（N·m）', yDigits: 1 });

  const limitKmh = motorSpeedLimit(p) * 3.6;
  const regenW = regenPower(20 / 3.6, p);
  $('torque-note').innerHTML =
    `齿比 ${p.gearRatio} × 传动效率 ${p.motorEfficiency}：恒扭矩段到 ${p.baseRpm} rpm，` +
    `恒功率段 ${p.motorPowerW} W。电机 ${p.maxRpm} rpm 对应理论极速 <b>${fmt(limitKmh, 1)} km/h</b>` +
    `（需求 5.3 硬上限 ${fmt(ANCHORS.maxSpeedMs * 3.6, 0)} km/h，实际取小）。` +
    ` 20 km/h 收油回馈功率 <b>${fmt(regenW, 0)} W</b>，等效减速 ${fmt(regenW / (p.massKg * 20 / 3.6), 3)} m/s²。`;
}

function renderTodo(res) {
  const { per } = res;
  const g = k => per[k].nominal;
  const items = [
    `干湿<b>加速</b>差异（当前模型小雨 ${fmt(g('rain').accel.t020)} s / 暴雨 ${fmt(g('storm').accel.t020)} s vs 干 ${fmt(g('dry').accel.t020)} s）只是模型推算，引擎侧要用同一套脚本化测量复核。`,
    `干湿<b>制动距离</b>（干 ${fmt(g('dry').brake.distance)} m / 小雨 ${fmt(g('rain').brake.distance)} m / 暴雨 ${fmt(g('storm').brake.distance)} m）必须由引擎实跑确认是否等于需求 4.3 的 ×1.2 / ×1.4 口径。`,
    `<b>低速起步打滑</b>的门槛取决于驱动轮载荷占比与 μ 这两个实验台假设值，引擎侧要用真实轮胎摩擦模型重测。`,
    `<b>转向响应</b>（90% 响应 ${fmt(g('dry').steer.resp90, 3)} s）来自假设的转向滞后 τ，引擎侧要接真实输入与车身响应。`,
    `<b>电机扭矩曲线 / 齿比 / 最高转速</b>是实验台假设（需求只给了 400 W 额定功率与 25 km/h 上限），引擎侧电机配置必须实测定标。`,
    `<b>动能回收</b>的回馈力度、电量回灌与手感（收油拖拽感）在本模型里只有一维近似，需要引擎侧实跑听感与 HUD 反馈验证。`,
    `<b>25 km/h 硬上限</b>在任何输入下都不得突破 —— 本实验台已按需求 5.3 截断，引擎侧要用硬断言复现。`
  ];
  $('todo-list').innerHTML = items.map(t => `<li>${t}</li>`).join('');
}

// ---------- 导出 ----------
function buildPayload(res) {
  const { p, per } = res;
  return {
    generator: 'web/experiments/dry-wet-motor（干湿路面与电机响应对照实验台）',
    disclaimer: '此为实验台数值模型，不是引擎实测；本页结果不能直接当作验收证据。',
    generated_at: new Date().toISOString(),
    seed: state.seed,
    runs: state.runs,
    condition_selected: state.condition,
    requirement_anchors: {
      max_speed_kmh: ANCHORS.maxSpeedMs * 3.6,
      accel_0_20_kmh_s: ANCHORS.accelTimeS,
      brake_distance_dry_20kmh_m: ANCHORS.brakeDistanceM,
      min_turn_radius_m: ANCHORS.minTurnRadius,
      max_lean_deg: ANCHORS.maxLeanDeg,
      rain_brake_mul: ANCHORS.rainBrakeMul,
      storm_brake_mul: ANCHORS.stormBrakeMul,
      motor_rated_w: ANCHORS.motorRatedW
    },
    lab_params_assumed: p,
    param_sources: {
      motorPowerW: REQUIREMENT_SOURCES.motorRatedW,
      baseRpm: '实验台假设：扭矩曲线拐点',
      gearRatio: '实验台假设：决定轮端扭矩与极速',
      maxRpm: '实验台假设：决定理论极速',
      motorEfficiency: '实验台假设',
      regenStrength: '实验台假设：收油回馈力度',
      massKg: '实验台假设',
      driveLoadShare: '实验台假设：决定湿路起步打滑门槛',
      steerLagTau: '实验台假设：决定转向响应',
      rollResist: '实验台假设',
      dragArea: '实验台假设',
      muLong: '实验台假设：需求只说雨天抓地力下降，未给数值',
      muLat: '实验台假设：需求只说雨天抓地力下降，未给数值'
    },
    model_boundaries: [
      '一维纵向动力学 + 运动学转向；无物理引擎',
      '不含车轮转动惯量、载荷转移、ABS/TCS、悬挂与路面不平、电池内阻、骑手操作误差',
      '摩擦系数与整车参数为实验台假设值，不是需求基准',
      '需求基准值取自 web/src/params.js 单一数据源'
    ],
    conditions: Object.fromEntries(CONDITION_KEYS.map(k => {
      const n = per[k].nominal;
      const s = per[k].stat;
      return [k, {
        label: CONDITIONS[k].label,
        brake_mul: CONDITIONS[k].brakeMul,
        source: CONDITIONS[k].src,
        nominal: {
          accel_0_20_s: n.accel.t020,
          accel_dist_20_m: n.accel.x020,
          accel_dist_25_m: n.accel.x0025,
          brake_dist_20_m: n.brake.distance,
          brake_time_20_s: n.brake.time,
          launch_slip_time_s: n.accel.slipTime,
          launch_traction_util_min: n.accel.utilMin,
          steer_radius_20_m: n.steer.radiusTarget,
          steer_radius_effective_20_m: n.steer.radiusEffective,
          steer_a_req_20: n.steer.aReq,
          steer_a_grip_20: n.steer.aGrip,
          steer_yaw_rate_max_20_rad_s: n.steer.yawRateMax,
          steer_yaw_limited: n.steer.yawRateLimited,
          steer_lean_deg: n.steer.leanDeg,
          steer_safe_speed_grip_kmh: n.steer.safeSpeedGrip,
          steer_safe_speed_lean_kmh: n.steer.safeSpeedLean,
          steer_resp90_s: n.steer.resp90,
          coast_decel_3s: n.coast.decel,
          coast_v_after_3s_kmh: n.coast.v3,
          regen_power_w: n.coast.power
        },
        repeated: {
          runs: state.runs,
          accel_0_20_s: s.t020,
          accel_dist_20_m: s.accelDist20,
          brake_dist_20_m: s.brakeDist,
          brake_time_20_s: s.brakeTime,
          launch_slip_time_s: s.slipTime,
          coast_decel_3s: s.coastDecel
        }
      }];
    }))
  };
}

function toCSV(res) {
  const head = ['条件', '刹车倍数', '指标', '数值', '单位', '重复次数', '均值', '标准差', '变异系数%', '口径来源'];
  const lines = [head.join(',')];
  const push = (cond, mul, metric, value, unit, src, st) => {
    lines.push([
      cond, mul, metric,
      Number.isFinite(value) ? value.toFixed(4) : '',
      unit, state.runs,
      st && Number.isFinite(st.mean) ? st.mean.toFixed(4) : '',
      st && Number.isFinite(st.sd) ? st.sd.toFixed(4) : '',
      st && Number.isFinite(st.cv) ? st.cv.toFixed(3) : '',
      src
    ].join(','));
  };
  for (const k of CONDITION_KEYS) {
    const n = res.per[k].nominal, s = res.per[k].stat;
    const mul = CONDITIONS[k].brakeMul, src = CONDITIONS[k].src;
    push(CONDITIONS[k].label, mul, '0→20km/h用时', n.accel.t020, 's', src, s.t020);
    push(CONDITIONS[k].label, mul, '0→20km/h距离', n.accel.x020, 'm', src, s.accelDist20);
    push(CONDITIONS[k].label, mul, '0→25km/h距离', n.accel.x0025, 'm', src, s.accelDist25);
    push(CONDITIONS[k].label, mul, '20km/h制动距离', n.brake.distance, 'm', src, s.brakeDist);
    push(CONDITIONS[k].label, mul, '20km/h制动时间', n.brake.time, 's', src, s.brakeTime);
    push(CONDITIONS[k].label, mul, '起步打滑持续时间', n.accel.slipTime, 's', src, s.slipTime);
    push(CONDITIONS[k].label, mul, '牵引利用率最低值', n.accel.utilMin, '×', src, s.utilMin);
    push(CONDITIONS[k].label, mul, '20km/h稳态转弯半径', n.steer.radiusTarget, 'm', src, null);
    push(CONDITIONS[k].label, mul, '20km/h有效转弯半径(受附着限)', n.steer.radiusEffective, 'm', src, null);
    push(CONDITIONS[k].label, mul, '20km/h所需侧向加速度', n.steer.aReq, 'm/s²', src, null);
    push(CONDITIONS[k].label, mul, '侧向抓地上限', n.steer.aGrip, 'm/s²', src, null);
    push(CONDITIONS[k].label, mul, '安全过弯速度(抓地)', n.steer.safeSpeedGrip, 'km/h', src, null);
    push(CONDITIONS[k].label, mul, '安全过弯速度(倾角上限)', n.steer.safeSpeedLean, 'km/h', src, null);
    push(CONDITIONS[k].label, mul, '转向90%响应时间', n.steer.resp90, 's', src, null);
    push(CONDITIONS[k].label, mul, '收油3s滑行减速', n.coast.decel, 'm/s²', src, s.coastDecel);
    push(CONDITIONS[k].label, mul, '收油3s后速度', n.coast.v3, 'km/h', src, s.coastV3);
    push(CONDITIONS[k].label, mul, '动能回馈功率', n.coast.power, 'W', src, null);
  }
  // CSV 用 UTF-8 BOM（与 资产/资产清单.csv 一致，Excel 直接打开不乱码）
  return '﻿' + lines.join('\r\n') + '\r\n';
}

function download(name, content, mime) {
  const blob = new Blob([content], { type: mime });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function stamp() {
  const d = new Date();
  const p = n => String(n).padStart(2, '0');
  return `dry-wet-motor-lab · ${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
}

// ---------- 主渲染 ----------
function render() {
  const res = computeAll();
  renderConditionSeg();
  renderCompare(res);
  renderStats(res);
  renderCharts(res);
  renderTodo(res);
  $('stamp').textContent = stamp();
  window.__lab = {
    ready: true,
    getState: () => JSON.parse(JSON.stringify({
      condition: state.condition,
      runs: state.runs,
      seed: state.seed,
      params: state.params
    })),
    getResults: () => buildPayload(res),
    getCSV: () => toCSV(res),
    setCondition: (k) => { if (CONDITIONS[k]) { state.condition = k; render(); } },
    setParam: (k, v) => { if (k in state.params) { state.params[k] = Number(v); render(); } },
    setRuns: (n) => { state.runs = Math.max(1, Math.min(60, Number(n) || 1)); render(); }
  };
}

renderConditionSeg();
renderSliders(MOTOR_PARAMS, 'motor-params');
renderSliders(VEHICLE_PARAMS, 'vehicle-params');
$('runs').addEventListener('input', e => {
  state.runs = Number(e.target.value);
  $('runs-val').textContent = e.target.value;
  render();
});
$('seed').addEventListener('input', e => {
  state.seed = Number(e.target.value);
  $('seed-val').textContent = e.target.value;
  render();
});
$('exp-csv').addEventListener('click', () => {
  download(`dry-wet-motor-lab_${Date.now()}.csv`, toCSV(computeAll()), 'text/csv;charset=utf-8');
});
$('exp-json').addEventListener('click', () => {
  download(`dry-wet-motor-lab_${Date.now()}.json`, JSON.stringify(buildPayload(computeAll()), null, 2), 'application/json;charset=utf-8');
});
$('exp-copy').addEventListener('click', async () => {
  const text = JSON.stringify(buildPayload(computeAll()), null, 2);
  try {
    await navigator.clipboard.writeText(text);
    $('exp-copy').textContent = '已复制 ✓';
  } catch {
    $('exp-copy').textContent = '复制失败（浏览器拒绝）';
  }
  setTimeout(() => { $('exp-copy').textContent = '复制 JSON 到剪贴板'; }, 1800);
});

addEventListener('resize', () => render());

render();
