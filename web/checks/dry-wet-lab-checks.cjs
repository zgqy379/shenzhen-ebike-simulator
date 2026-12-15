// 干湿路面与电机响应对照实验台 —— 自动检查
//
// 运行（自带静态服务器，不需要另起 python http.server）：
//   cd web/checks && npm i && node dry-wet-lab-checks.cjs
// 需要本机 Edge：chromium.launch({ channel: 'msedge', headless: true })。
// 也可指向已有服务器：node dry-wet-lab-checks.cjs --url http://127.0.0.1:8765/web/experiments/dry-wet-motor/index.html
// 结果写到脚本同目录的 dry-wet-lab-result.json；任一项失败则退出码 1。
const { chromium } = require('playwright-core');
const fs = require('fs');
const path = require('path');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const URL_ARG = process.argv.find(a => a.startsWith('--url='));
let BASE = URL_ARG ? URL_ARG.slice(6) : (process.env.WEB_BASE_URL || '');
const results = [];
let consoleErrors = [];
let consoleWarnings = [];
let badResponses = [];
let externalRequests = [];

async function check(name, fn) {
  const t0 = Date.now();
  try {
    const detail = await fn();
    results.push({ name, ok: true, detail: detail == null ? '' : String(detail), ms: Date.now() - t0 });
    console.log(`PASS  ${name}${detail ? '  — ' + detail : ''}`);
  } catch (e) {
    results.push({ name, ok: false, detail: e.message, ms: Date.now() - t0 });
    console.log(`FAIL  ${name}  — ${e.message}`);
  }
}
function assert(cond, msg) { if (!cond) throw new Error(msg); }

function watchPage(page, label) {
  page.on('console', m => {
    if (m.type() === 'error') consoleErrors.push(`[${label}] ${m.text()}`);
    if (m.type() === 'warning') consoleWarnings.push(`[${label}] ${m.text()}`);
  });
  page.on('pageerror', e => consoleErrors.push(`[${label}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 400) badResponses.push(r.status() + ' ' + r.url()); });
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.hostname !== '127.0.0.1' && u.protocol !== 'data:' && u.protocol !== 'blob:') externalRequests.push(r.url());
  });
  return page;
}

const num = v => (typeof v === 'number' ? v : Number(v));

(async () => {
  let server = null;
  if (!BASE) {
    const started = await startServer(REPO_ROOT);
    server = started.server;
    BASE = `http://127.0.0.1:${started.port}/web/experiments/dry-wet-motor/index.html`;
    console.log(`自带静态服务器：仓库根 ${REPO_ROOT} → ${BASE}\n`);
  } else {
    console.log(`使用外部服务器：${BASE}\n`);
  }
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const page = watchPage(await browser.newPage({ viewport: { width: 1280, height: 900 } }), '实验台');
  await page.goto(BASE, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__lab && window.__lab.ready, null, { timeout: 30000 });

  await check('实验1 页面加载无 404 / 5xx', async () => {
    await page.waitForTimeout(400);
    assert(badResponses.length === 0, '出现失败请求：' + badResponses.join(' | '));
    return page.url();
  });

  await check('实验2 无未捕获异常', async () => {
    const errs = consoleErrors.filter(e => e.includes('pageerror'));
    assert(errs.length === 0, errs.join(' | '));
    return '0 个未捕获异常';
  });

  await check('实验3 控制台无 error / warning', async () => {
    assert(consoleErrors.length === 0, consoleErrors.slice(0, 3).join(' | '));
    assert(consoleWarnings.length === 0, consoleWarnings.slice(0, 3).join(' | '));
    return '0 error / 0 warning';
  });

  await check('实验4 零外部请求（离线可跑）', async () => {
    assert(externalRequests.length === 0, externalRequests.slice(0, 3).join(' | '));
    return '0 外部请求';
  });

  await check('实验5 页面显式标注「不是引擎实测」', async () => {
    const txt = await page.evaluate(() => document.querySelector('.banner').innerText);
    assert(txt.includes('不是引擎实测'), '横幅缺少「不是引擎实测」');
    assert(txt.includes('不能直接当作验收证据'), '横幅缺少「不能直接当作验收证据」');
    return '横幅含免责与证据边界';
  });

  await check('实验6 列出需引擎侧复核的结论', async () => {
    const n = await page.evaluate(() => document.querySelectorAll('#todo-list li').length);
    assert(n >= 5, `复核清单只有 ${n} 条`);
    return `${n} 条待复核`;
  });

  await check('实验7 三种路面条件可切换且结果不同', async () => {
    const seen = {};
    for (const k of ['dry', 'rain', 'storm']) {
      await page.evaluate(c => window.__lab.setCondition(c), k);
      const r = await page.evaluate(() => window.__lab.getResults());
      seen[k] = r.conditions[k].nominal;
    }
    const d = seen.dry.brake_dist_20_m, r = seen.rain.brake_dist_20_m, s = seen.storm.brake_dist_20_m;
    assert(Math.abs(d - 3.2) < 0.05, `干地制动距离 ${d} 未对齐需求 5.3 的 3.2 m`);
    assert(Math.abs(r / d - 1.2) < 0.01, `小雨倍率 ${(r / d).toFixed(3)} ≠ 需求 4.3 的 ×1.2`);
    assert(Math.abs(s / d - 1.4) < 0.01, `暴雨倍率 ${(s / d).toFixed(3)} ≠ 需求 4.3 的 ×1.4`);
    assert(seen.dry.launch_slip_time_s < seen.storm.launch_slip_time_s,
      `湿路起步打滑未比干路多（干 ${seen.dry.launch_slip_time_s} s vs 暴雨 ${seen.storm.launch_slip_time_s} s）`);
    return `制动 干 ${d.toFixed(2)} / 小雨 ${r.toFixed(2)} / 暴雨 ${s.toFixed(2)} m；起步打滑 干 ${seen.dry.launch_slip_time_s.toFixed(2)} s → 暴雨 ${seen.storm.launch_slip_time_s.toFixed(2)} s`;
  });

  await check('实验8 干地 0→20 km/h 用时与需求 5.3 同量级（±25%）', async () => {
    const r = await page.evaluate(() => window.__lab.getResults());
    const t = r.conditions.dry.nominal.accel_0_20_s;
    assert(Number.isFinite(t), '用时为 NaN');
    assert(t > 3.3 && t < 5.7, `干地 0→20 km/h 用时 ${t.toFixed(2)} s 偏离需求 5.3 的 4.5 s 超过 25%`);
    return `${t.toFixed(2)} s（需求 5.3 = 4.5 s；实验台为简化模型，仅作量级对照）`;
  });

  await check('实验9 所有量测值非 NaN / 无穷', async () => {
    const r = await page.evaluate(() => window.__lab.getResults());
    const bad = [];
    for (const [ck, c] of Object.entries(r.conditions)) {
      for (const [mk, mv] of Object.entries(c.nominal)) {
        if (typeof mv === 'boolean') continue;                 // 布尔标志（是否侧滑等）不是量测值
        if (!Number.isFinite(mv)) bad.push(`${ck}.${mk}=${mv}`);
      }
      for (const [sk, sv] of Object.entries(c.repeated)) {
        if (sk === 'runs') continue;                          // 重复次数，不是统计量
        if (typeof sv !== 'object' || sv === null) { bad.push(`${ck}.${sk} 不是统计对象`); continue; }
        for (const f of ['mean', 'sd', 'cv', 'min', 'max']) {
          if (!Number.isFinite(sv[f])) bad.push(`${ck}.${sk}.${f}=${sv[f]}`);
        }
      }
    }
    assert(bad.length === 0, '非有限值：' + bad.slice(0, 6).join(' | '));
    return '全部有限';
  });

  await check('实验10 重复运行离散度可读且有统计量', async () => {
    const r = await page.evaluate(() => window.__lab.getResults());
    const rep = r.conditions.dry.repeated;
    assert(rep.runs >= 3, `重复次数 ${rep.runs} < 3`);
    assert(Number.isFinite(rep.brake_dist_20_m.cv), '制动距离变异系数非有限值');
    const rows = await page.evaluate(() => document.querySelectorAll('#stat-table tbody tr').length);
    assert(rows >= 5, `离散度表只有 ${rows} 行`);
    return `n=${rep.runs}，制动距离 CV=${rep.brake_dist_20_m.cv.toFixed(2)}%，表 ${rows} 行`;
  });

  await check('实验11 电机参数可调且结果随之改变', async () => {
    const before = await page.evaluate(() => window.__lab.getResults().conditions.dry.nominal.accel_0_20_s);
    await page.evaluate(() => window.__lab.setParam('gearRatio', 20));
    const afterGear = await page.evaluate(() => window.__lab.getResults().conditions.dry.nominal.accel_0_20_s);
    await page.evaluate(() => window.__lab.setParam('regenStrength', 1));
    const coastAfter = await page.evaluate(() => window.__lab.getResults().conditions.dry.nominal.coast_decel_3s);
    await page.evaluate(() => { window.__lab.setParam('gearRatio', 12); window.__lab.setParam('regenStrength', 0.35); });
    const restored = await page.evaluate(() => window.__lab.getResults().conditions.dry.nominal.accel_0_20_s);
    assert(Math.abs(before - afterGear) > 1e-6, '齿比变化对加速无影响');
    assert(Math.abs(before - restored) < 1e-9, '参数未能复原');
    assert(coastAfter > 0.1, `动能回收强度拉满后滑行减速 ${coastAfter} 太小`);
    return `齿比 12→20：0→20 用时 ${before.toFixed(2)}→${afterGear.toFixed(2)} s；回收拉满滑行减速 ${coastAfter.toFixed(3)} m/s²`;
  });

  await check('实验12 CSV 导出格式与内容正确', async () => {
    const csv = await page.evaluate(() => window.__lab.getCSV());
    assert(csv.startsWith('﻿'), 'CSV 缺少 UTF-8 BOM（与 资产/资产清单.csv 约定不一致）');
    const lines = csv.split('\r\n').filter(Boolean);
    assert(lines.length >= 16, `CSV 只有 ${lines.length} 行`);
    assert(lines[0].includes('条件') && lines[0].includes('指标') && lines[0].includes('变异系数%'), 'CSV 表头不符');
    assert(csv.includes('干路面') && csv.includes('小雨') && csv.includes('暴雨'), 'CSV 缺少三条件');
    assert(!/NaN|Infinity/.test(csv), 'CSV 含 NaN / Infinity');
    return `${lines.length} 行，表头 + 三条件齐全，无 NaN`;
  });

  await check('实验13 JSON 导出含参数、需求锚点与免责声明', async () => {
    const json = await page.evaluate(() => JSON.stringify(window.__lab.getResults()));
    const o = JSON.parse(json);
    assert(o.disclaimer.includes('不是引擎实测'), 'JSON 缺免责声明');
    assert(o.requirement_anchors.max_speed_kmh === 25, 'JSON 需求锚点最高速度不是 25');
    assert(o.requirement_anchors.accel_0_20_kmh_s === 4.5, 'JSON 需求锚点加速不是 4.5');
    assert(o.requirement_anchors.brake_distance_dry_20kmh_m === 3.2, 'JSON 需求锚点刹车距离不是 3.2');
    assert(o.requirement_anchors.min_turn_radius_m === 1.8, 'JSON 需求锚点转弯半径不是 1.8');
    assert(o.requirement_anchors.max_lean_deg === 18, 'JSON 需求锚点倾角不是 18');
    assert(o.requirement_anchors.motor_rated_w === 400, 'JSON 需求锚点功率不是 400');
    assert(o.model_boundaries.length >= 4, 'JSON 缺模型边界说明');
    assert(o.lab_params_assumed.motorPowerW === 400, 'JSON 生效参数不是 400 W');
    return `锚点 ${Object.keys(o.requirement_anchors).length} 项、边界 ${o.model_boundaries.length} 条`;
  });

  await check('实验14 需求口径与实验台假设分开标注', async () => {
    const o = await page.evaluate(() => window.__lab.getResults());
    assert(o.param_sources.motorPowerW.includes('需求 4.3'), '额定功率未标注需求出处');
    assert(o.param_sources.massKg.includes('实验台假设'), '质量未标注为实验台假设');
    assert(o.param_sources.muLong.includes('实验台假设'), 'μ 未标注为实验台假设');
    return '需求锚点与假设参数分离标注';
  });

  await check('实验15 页面无横向溢出', async () => {
    await page.setViewportSize({ width: 1024, height: 800 });
    await page.waitForTimeout(300);
    const ov = await page.evaluate(() => ({
      sw: document.documentElement.scrollWidth, iw: window.innerWidth
    }));
    assert(ov.sw <= ov.iw + 1, `溢出：scrollWidth ${ov.sw} > ${ov.iw}`);
    await page.setViewportSize({ width: 1280, height: 900 });
    return `scrollWidth ${ov.sw} ≤ ${ov.iw}`;
  });

  await check('实验16 重复运行同种子结果可复现', async () => {
    const a = await page.evaluate(() => JSON.stringify(window.__lab.getResults().conditions.storm.repeated.brake_dist_20_m));
    await page.evaluate(() => window.__lab.setRuns(12));
    const b = await page.evaluate(() => JSON.stringify(window.__lab.getResults().conditions.storm.repeated.brake_dist_20_m));
    assert(a !== b, '改变重复次数后统计量应当变化（说明统计确实随 n 重算）');
    await page.evaluate(() => window.__lab.setRuns(8));
    const c = await page.evaluate(() => JSON.stringify(window.__lab.getResults().conditions.storm.repeated.brake_dist_20_m));
    assert(a === c, '同种子同重复次数 → 结果不可复现');
    return '同种子同 n → 同结果；改 n → 统计随之变化';
  });

  await browser.close();
  if (server) server.close();

  const out = path.join(__dirname, 'dry-wet-lab-result.json');
  fs.writeFileSync(out, JSON.stringify({
    target: BASE,
    total: results.length,
    passed: results.filter(r => r.ok).length,
    failed: results.filter(r => !r.ok).length,
    results
  }, null, 2), 'utf8');

  const failed = results.filter(r => !r.ok);
  console.log(`\n${results.length - failed.length}/${results.length} 通过，结果写入 ${out}`);
  process.exit(failed.length ? 1 : 0);
})().catch(e => { console.error(e); process.exit(1); });
