// 深圳电鸡模拟器 · web/ 手感与场景实验台 —— 自动检查
// 34 项旧检查（冒烟 16 + 深度 18）+ 6 项参数 / 音频检查 + 7 项 2026-12-14 审查新增 = 47 项。
//
// 运行（自带静态服务器，不需要另起 python http.server）：
//   cd web/checks && npm i && node web-qa-checks.cjs
// 需要本机 Edge：chromium.launch({ channel: 'msedge' })。
// 也可指向已有服务器：node web-qa-checks.cjs --url http://127.0.0.1:8765/web/index.html
// 结果写到脚本同目录的 web-qa-result.json；任一项失败则退出码 1。
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');

const URL_ARG = process.argv.find(a => a.startsWith('--url='));
let BASE = URL_ARG ? URL_ARG.slice(6) : (process.env.WEB_BASE_URL || '');
const results = [];
let consoleErrors = [];
let consoleWarnings = [];
let badResponses = [];
let externalRequests = [];   // 非 127.0.0.1 的请求：web 必须离线可跑

// 极简静态服务器在 static-server.cjs（与 capture-evidence.cjs 共用）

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

// 每个页面都挂上监听：控制台、失败请求、外部请求统一汇总，最后一项检查一次性核对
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

async function newPage(browser, query = '') {
  const page = watchPage(await browser.newPage({ viewport: { width: 1280, height: 800 } }), '实验台');
  await page.goto(BASE + query, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__proto && window.__proto.ready, null, { timeout: 30000 });
  return page;
}

// 演示页（雨夜霓虹）：独立目录，用自己的就绪信号 window.__demo.ready
async function newDemoPage(browser, query = '') {
  const url = BASE.replace(/index\.html(\?.*)?$/, 'demos/rain-neon/index.html') + query;
  const page = watchPage(await browser.newPage({ viewport: { width: 1280, height: 720 } }), '演示页');
  await page.goto(url, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__demo && window.__demo.ready, null, { timeout: 30000 });
  return page;
}
const state = page => page.evaluate(() => window.__proto.getState());

// 维持目标速度（油门 / 刹车闭环），返回是否全程在限速内
async function holdSpeed(page, target, seconds) {
  const t0 = Date.now();
  let maxSpeed = 0;
  while (Date.now() - t0 < seconds * 1000) {
    const s = await state(page);
    maxSpeed = Math.max(maxSpeed, s.speed);
    await page.evaluate(({ t, s }) => {
      window.__proto.setInput('throttle', s.speed < t);
      window.__proto.setInput('brake', s.speed > t + 0.25);
    }, { t: target, s });
    await page.waitForTimeout(50);
  }
  await page.evaluate(() => { window.__proto.setInput('throttle', false); window.__proto.setInput('brake', false); });
  return maxSpeed;
}

// 实测转弯半径：弧长(位置差累加) ÷ 航向变化。
// 要点：①先把速度稳定到目标值再计量；②弧长用位置差（模拟内的真实位移），
//      不用 ∫速度·墙钟时间——游戏里 dt 被钳到 0.05 s，墙钟时间不等于模拟时间；
//      ③窗口按「模拟时间」计（与游戏同样的 dt 钳制），并检查测量期间有没有撞到横向钳制。
async function measureRadius(page, target, simSeconds = 0.7) {
  await page.evaluate(() => { window.__proto.setInput('left', false); window.__proto.setInput('right', false); });
  const res = await page.evaluate(async ({ target, simSeconds }) => {
    const P = window.__proto;
    const t0 = performance.now();
    let prev = performance.now();
    let arc = 0, h0 = null, h1 = 0, n = 0, measuring = false, clamped = false, spd = 0, simT = 0, last = null;
    return await new Promise(resolve => {
      function step() {
        const now = performance.now();
        const dt = Math.min((now - prev) / 1000, 0.05); prev = now;
        const s = P.getState();
        P.setInput('throttle', s.speed < target);
        P.setInput('brake', s.speed > target + 0.25);
        if (!measuring && s.speed >= target - 0.1) { measuring = true; last = s; h0 = s.heading; }
        if (measuring) {
          P.setInput('left', true);
          arc += Math.hypot(s.x - last.x, s.z - last.z);
          h1 = s.heading; spd = s.speed; n++; simT += dt;
          if (s.x <= -3.09 || s.x >= 6.69) clamped = true;
          last = s;
        }
        if (performance.now() - t0 < 15000 && !(measuring && simT >= simSeconds)) requestAnimationFrame(step);
        else {
          P.setInput('left', false); P.setInput('throttle', false); P.setInput('brake', false);
          const dh = Math.abs(h1 - (h0 === null ? h1 : h0));
          resolve({ arc, dh, radius: dh > 1e-6 ? arc / dh : Infinity, n, speed: spd, clamped, simT });
        }
      }
      requestAnimationFrame(step);
    });
  }, { target, simSeconds });
  return res;
}

(async () => {
  // 没指定 --url / WEB_BASE_URL 时，自带静态服务器（仓库根 → 127.0.0.1 随机端口）
  let server = null;
  if (!BASE) {
    const started = await startServer(REPO_ROOT);
    server = started.server;
    BASE = `http://127.0.0.1:${started.port}/web/index.html`;
    console.log(`自带静态服务器：仓库根 ${REPO_ROOT} → ${BASE}\n`);
  } else {
    console.log(`使用外部服务器：${BASE}\n`);
  }
  const browser = await chromium.launch({ channel: 'msedge', headless: true });

  // ================= 冒烟与手感（16 项） =================
  let page = await newPage(browser);

  await check('冒烟1 页面与静态资源无 404 / 5xx', async () => {
    await page.waitForTimeout(500);
    assert(badResponses.length === 0, '出现失败请求：' + badResponses.join(' | '));
    return `${page.url()}`;
  });

  await check('冒烟2 无页面异常（pageerror）', async () => {
    const errs = consoleErrors.filter(e => e.includes('pageerror'));
    assert(errs.length === 0, errs.join(' | '));
    return '0 个未捕获异常';
  });

  await check('冒烟3 WebGL 实际出帧', async () => {
    const a = await page.evaluate(() => window.__proto.stats().frames);
    await page.waitForTimeout(600);
    const b = await page.evaluate(() => window.__proto.stats().frames);
    assert(b > a && b > 10, `帧数未增长（${a} → ${b}）`);
    const gl = await page.evaluate(() => !!document.querySelector('canvas'));
    assert(gl, '没有 canvas');
    return `frames ${a} → ${b}`;
  });

  await check('冒烟4 初始静止（速度 0）', async () => {
    const s = await state(page);
    assert(s.speed === 0, '速度不是 0：' + s.speed);
    assert(s.distance === 0, '里程不是 0');
    return 'speed 0';
  });

  await check('冒烟5 油门响应（按住 W 速度上升）', async () => {
    await page.keyboard.down('KeyW');
    await page.waitForTimeout(1000);
    const s = await state(page);
    await page.keyboard.up('KeyW');
    assert(s.speed > 0.5, '速度没上升：' + s.speed);
    return `1 s 后 ${(s.speed * 3.6).toFixed(1)} km/h`;
  });

  await check('冒烟6 4.5 秒接近 20 km/h（需求 5.3）', async () => {
    await page.evaluate(() => window.__proto.teleport(0));
    const t0 = Date.now();
    await page.keyboard.down('KeyW');
    let kmh = 0, tHit = 0;
    while (Date.now() - t0 < 7000) {
      const s = await state(page);
      kmh = s.speed * 3.6;
      if (kmh >= 19.5) { tHit = (Date.now() - t0) / 1000; break; }
      await page.waitForTimeout(40);
    }
    await page.keyboard.up('KeyW');
    assert(tHit > 0, '没到 19.5 km/h');
    // 墙钟时间受无头浏览器帧调度影响（游戏把 dt 钳到 0.05 s），给 ±20% 窗口
    assert(tHit > 3.8 && tHit < 5.6, `到 19.5 km/h 用了 ${tHit.toFixed(2)} s（应约 4.5 s）`);
    const g = await page.evaluate(() => window.__proto.getParams());
    assert(Math.abs(g.derived.accel - (20 / 3.6) / 4.5) < 1e-9, '加速度派生值与需求 5.3 不符');
    return `19.5 km/h 用时 ${tHit.toFixed(2)} s（模拟内 accel=${g.derived.accel.toFixed(4)} m/s²）`;
  });

  await check('冒烟7 不超过 25 km/h 上限（需求 5.3）', async () => {
    await page.evaluate(() => window.__proto.teleport(0));
    await page.keyboard.down('KeyW');
    await page.waitForTimeout(9000);
    const s = await state(page);
    await page.keyboard.up('KeyW');
    const kmh = s.speed * 3.6;
    assert(kmh <= 25.01, `超速：${kmh.toFixed(2)} km/h`);
    assert(kmh > 24, `没能到上限：${kmh.toFixed(2)} km/h`);
    return `${kmh.toFixed(2)} km/h`;
  });

  await check('冒烟8 HUD 速度与内部状态一致', async () => {
    const s = await state(page);
    const hud = await page.evaluate(() => window.__proto.getHud());
    assert(Number(hud.speed) === Math.round(s.speed * 3.6), `HUD ${hud.speed} vs 状态 ${Math.round(s.speed * 3.6)}`);
    return `HUD ${hud.speed} km/h`;
  });

  await check('冒烟9 HUD 电量与内部状态一致', async () => {
    const s = await state(page);
    const hud = await page.evaluate(() => window.__proto.getHud());
    assert(Number(hud.battery) === Math.round(s.battery), `HUD ${hud.battery} vs 状态 ${Math.round(s.battery)}`);
    return `HUD ${hud.battery}%`;
  });

  await check('冒烟10 HUD 里程随移动更新', async () => {
    await page.evaluate(() => window.__proto.teleport(0));
    await page.keyboard.down('KeyW');
    await page.waitForTimeout(1500);
    await page.keyboard.up('KeyW');
    const s = await state(page);
    const hud = await page.evaluate(() => window.__proto.getHud());
    assert(Number(hud.distance) === Math.round(s.distance), `HUD ${hud.distance} vs 状态 ${s.distance.toFixed(2)}`);
    assert(s.distance > 3, '里程没走起来');
    return `里程 ${hud.distance} m`;
  });

  await check('冒烟11 刹车降速', async () => {
    const before = (await state(page)).speed;
    await page.keyboard.down('KeyS');
    await page.waitForTimeout(800);
    const after = (await state(page)).speed;
    await page.keyboard.up('KeyS');
    assert(after < before - 1, `刹车无效：${before} → ${after}`);
    return `${(before * 3.6).toFixed(1)} → ${(after * 3.6).toFixed(1)} km/h`;
  });

  await check('冒烟12 左转方向正确（航向左偏）', async () => {
    await page.evaluate(() => window.__proto.teleport(0));
    const x0 = (await state(page)).x;
    await page.evaluate(() => { window.__proto.setInput('throttle', true); window.__proto.setInput('left', true); });
    await page.waitForTimeout(1200);
    const s = await state(page);
    await page.evaluate(() => { window.__proto.setInput('throttle', false); window.__proto.setInput('left', false); });
    assert(s.heading > 0.05, '航向没往左转：' + s.heading);
    assert(s.x < x0 - 0.05, `横向没往左移：Δx=${(s.x - x0).toFixed(3)}`);
    return `heading ${s.heading.toFixed(3)} rad, Δx ${(s.x - x0).toFixed(2)} m`;
  });

  await check('冒烟13 右转方向正确（航向右偏）', async () => {
    await page.evaluate(() => window.__proto.teleport(0));
    const x0 = (await state(page)).x;
    await page.evaluate(() => { window.__proto.setInput('throttle', true); window.__proto.setInput('right', true); });
    await page.waitForTimeout(1200);
    const s = await state(page);
    await page.evaluate(() => { window.__proto.setInput('throttle', false); window.__proto.setInput('right', false); });
    assert(s.heading < -0.05, '航向没往右转：' + s.heading);
    assert(s.x > x0 + 0.05, `横向没往右移：Δx=${(s.x - x0).toFixed(3)}`);
    return `heading ${s.heading.toFixed(3)} rad, Δx ${(s.x - x0).toFixed(2)} m`;
  });

  await check('冒烟14 窗口缩放无横向溢出', async () => {
    await page.setViewportSize({ width: 1024, height: 768 });
    await page.waitForTimeout(400);
    const ov = await page.evaluate(() => ({
      sw: document.documentElement.scrollWidth, iw: window.innerWidth,
      bw: document.body.scrollWidth
    }));
    assert(ov.sw <= ov.iw + 1 && ov.bw <= ov.iw + 1, `溢出：scrollWidth ${ov.sw}/${ov.bw} > ${ov.iw}`);
    await page.setViewportSize({ width: 1280, height: 800 });
    return `scrollWidth ${ov.sw} ≤ ${ov.iw}`;
  });

  await check('冒烟15 控制台无报错', async () => {
    assert(consoleErrors.length === 0, consoleErrors.slice(0, 3).join(' | '));
    return '0 条 error';
  });

  await check('冒烟16 HUD 数值非 NaN / 无空值', async () => {
    const hud = await page.evaluate(() => window.__proto.getHud());
    for (const k of ['speed', 'distance', 'battery']) {
      assert(hud[k] !== '' && !Number.isNaN(Number(hud[k])), `${k} = "${hud[k]}"`);
    }
    return JSON.stringify(hud);
  });

  // ================= 深度与对抗性（18 项） =================
  await check('深度1 零速按转向键不会原地转向', async () => {
    await page.evaluate(() => window.__proto.teleport(0));
    await page.waitForTimeout(200);
    const before = await state(page);
    await page.evaluate(() => { window.__proto.setInput('left', true); window.__proto.setInput('right', true); });
    await page.waitForTimeout(1000);
    const after = await state(page);
    await page.evaluate(() => { window.__proto.setInput('left', false); window.__proto.setInput('right', false); });
    assert(Math.abs(after.heading - before.heading) < 1e-6, `航向变了：${before.heading} → ${after.heading}`);
    return 'heading 不变';
  });

  let rLow = null, rHigh = null;
  await check('深度2 低速转弯半径实测 ≥ 1.8 m（需求 5.3）', async () => {
    await page.evaluate(() => window.__proto.teleport(0));
    await page.evaluate(() => { window.__proto.setInput('left', false); });
    rLow = await measureRadius(page, 3.0, 0.7);
    assert(!rLow.clamped, '测量期间撞到横向钳制，半径失真');
    assert(rLow.radius >= 1.8, `半径 ${rLow.radius.toFixed(3)} m < 1.8 m`);
    const expect = 1.8 + 0.45 * rLow.speed;
    assert(Math.abs(rLow.radius - expect) / expect < 0.2, `半径 ${rLow.radius.toFixed(3)} 与公式值 ${expect.toFixed(3)} 偏差过大`);
    return `实测 ${rLow.radius.toFixed(3)} m @ ${(rLow.speed * 3.6).toFixed(1)} km/h（公式 ${expect.toFixed(3)} m）`;
  });

  await check('深度3 高速转弯半径实测 ≥ 1.8 m（需求 5.3）', async () => {
    await page.evaluate(() => window.__proto.teleport(0));
    rHigh = await measureRadius(page, 6.5, 0.7);
    assert(!rHigh.clamped, '测量期间撞到横向钳制，半径失真');
    assert(rHigh.radius >= 1.8, `半径 ${rHigh.radius.toFixed(3)} m < 1.8 m`);
    const expect = 1.8 + 0.45 * rHigh.speed;
    assert(Math.abs(rHigh.radius - expect) / expect < 0.2, `半径 ${rHigh.radius.toFixed(3)} 与公式值 ${expect.toFixed(3)} 偏差过大`);
    return `实测 ${rHigh.radius.toFixed(3)} m @ ${(rHigh.speed * 3.6).toFixed(1)} km/h（公式 ${expect.toFixed(3)} m）`;
  });

  await check('深度4 高速转弯半径大于低速', async () => {
    assert(rLow && rHigh, '缺少半径数据');
    assert(rHigh.radius > rLow.radius, `高速 ${rHigh.radius.toFixed(3)} 未大于低速 ${rLow.radius.toFixed(3)}`);
    return `${rLow.radius.toFixed(3)} → ${rHigh.radius.toFixed(3)} m`;
  });

  async function holdTurnAndWatchX(page, key) {
    await page.evaluate(() => window.__proto.teleport(0));
    await page.evaluate((k) => { window.__proto.setInput('throttle', true); window.__proto.setInput(k, true); }, key);
    let minX = 99, maxX = -99;
    for (let i = 0; i < 60; i++) {
      const s = await state(page);
      minX = Math.min(minX, s.x); maxX = Math.max(maxX, s.x);
      await page.waitForTimeout(100);
    }
    await page.evaluate(() => { window.__proto.setInput('throttle', false); window.__proto.setInput('left', false); window.__proto.setInput('right', false); });
    return { minX, maxX };
  }

  await check('深度5 长按左转不穿出道路（横向钳制）', async () => {
    const r = await holdTurnAndWatchX(page, 'left');
    assert(r.minX >= -3.11, `穿出左侧：min x=${r.minX}`);
    assert(r.maxX <= 6.71, `穿出右侧：max x=${r.maxX}`);
    return `x ∈ [${r.minX.toFixed(2)}, ${r.maxX.toFixed(2)}] m（道路范围 -3.1…6.7）`;
  });

  await check('深度6 长按右转不穿出道路（横向钳制）', async () => {
    const r = await holdTurnAndWatchX(page, 'right');
    assert(r.minX >= -3.11, `穿出左侧：min x=${r.minX}`);
    assert(r.maxX <= 6.71, `穿出右侧：max x=${r.maxX}`);
    return `x ∈ [${r.minX.toFixed(2)}, ${r.maxX.toFixed(2)}] m（道路范围 -3.1…6.7）`;
  });

  await check('深度7 10 个 AI 车辆始终在车道内', async () => {
    let worst = 0, n = 0;
    for (let i = 0; i < 20; i++) {
      const ai = await page.evaluate(() => window.__proto.aiInfo());
      n = ai.length;
      for (const a of ai) worst = Math.max(worst, Math.abs(a.x));
      await page.waitForTimeout(120);
    }
    assert(n === 10, `AI 数量 ${n} ≠ 10`);
    assert(worst <= 0.81, `AI 超出车道：|x|=${worst.toFixed(3)}`);
    return `10 辆，最大 |x|=${worst.toFixed(3)} m`;
  });

  await check('深度8 AI 车流随玩家循环（前后都有车）', async () => {
    // 把玩家放到 AI 车队前方：落后超过 70 m 的 AI 会回收到玩家前方 95 m 处
    await page.evaluate(() => window.__proto.teleport(30));
    await page.waitForTimeout(2000);
    const ai = await page.evaluate(() => window.__proto.aiInfo());
    const pz = (await state(page)).z;
    const ahead = ai.filter(a => a.z > pz).length;
    const behind = ai.filter(a => a.z < pz).length;
    assert(ahead > 0 && behind > 0, `分布异常：前 ${ahead} 后 ${behind}`);
    return `前 ${ahead} 辆 / 后 ${behind} 辆（玩家 z=${pz.toFixed(0)}）`;
  });

  await check('深度9 30 秒连续输入后仍在出帧', async () => {
    const f0 = await page.evaluate(() => window.__proto.stats().frames);
    const t0 = Date.now();
    while (Date.now() - t0 < 30000) {
      await page.evaluate(() => {
        window.__proto.setInput('throttle', true);
        window.__proto.setInput('left', Math.random() < 0.5);
        window.__proto.setInput('right', Math.random() < 0.5);
      });
      await page.waitForTimeout(120);
    }
    await page.evaluate(() => { window.__proto.setInput('throttle', false); window.__proto.setInput('left', false); window.__proto.setInput('right', false); });
    const f1 = await page.evaluate(() => window.__proto.stats().frames);
    assert(f1 > f0, '30 秒后停止出帧');
    return `frames ${f0} → ${f1}`;
  });

  await check('深度10 draw call 在中档预算内（≤300）', async () => {
    const s = await page.evaluate(() => window.__proto.stats());
    assert(s.calls <= 300, `draw call ${s.calls} > 300`);
    return `calls ${s.calls}, triangles ${s.triangles}`;
  });

  await check('深度11 跨越 480 m 循环接缝位置连续', async () => {
    // 采样竞态修复：z 与 wrapCount 必须在同一次 evaluate、同一个 JS turn 里读，
    // 否则两次独立的 page.evaluate 之间可能插进一帧，读到「计数已加、z 未跳」的旧 z。
    await page.evaluate(() => window.__proto.teleport(-430));
    const w0 = await page.evaluate(() => window.__proto.wrapCount());
    const samples = await page.evaluate(async (seconds) => {
      const P = window.__proto;
      P.setInput('throttle', true);
      const out = [];
      const t0 = performance.now();
      return await new Promise(resolve => {
        function step() {
          const s = P.getState();
          const w = P.wrapCount();     // 与 z 同一次读取，中间不跨 turn
          out.push({ z: s.z, w });
          if (performance.now() - t0 < seconds * 1000) requestAnimationFrame(step);
          else { P.setInput('throttle', false); resolve(out); }
        }
        requestAnimationFrame(step);
      });
    }, 12);
    const i = samples.findIndex(s => s.w > w0);
    assert(i > 0, '没观察到接缝');
    const pre = samples[i - 1], post = samples[i];
    const jump = post.z - pre.z;
    // 游戏在同一 tick 内完成「越过 -440 → z += 480」，外部采样看不到跳变前的 z<-440 那一帧，
    // 只能看到接缝前一帧（仍略大于 -440）与接缝后那一帧（已回绕）。
    assert(pre.z >= -440.001 && pre.z < -430, `接缝前一帧 z=${pre.z.toFixed(2)} 不在 -440 阈值附近`);
    assert(post.z > -5 && post.z < 45, `接缝后位置不在路段内：z=${post.z.toFixed(2)}`);
    assert(Math.abs(Math.abs(jump) - 480) < 5, `接缝跳变 ${jump.toFixed(2)} m，不是 ±480 m`);
    assert(post.w - pre.w === 1, `接缝应只跨一次循环，实际 ${post.w - pre.w} 次`);
    return `接缝前 ${pre.z.toFixed(2)} → 接缝后 ${post.z.toFixed(2)}（跳变 ${jump.toFixed(2)} m）`;
  });

  await check('深度12 接缝触发淡入遮罩', async () => {
    await page.evaluate(() => window.__proto.teleport(-430));
    await page.evaluate(() => { window.__proto.setInput('throttle', true); });
    let faded = false;
    for (let i = 0; i < 200 && !faded; i++) {
      faded = await page.evaluate(() => window.__proto.fadeOn());
      await page.waitForTimeout(25);
    }
    await page.evaluate(() => { window.__proto.setInput('throttle', false); });
    assert(faded, '接缝处没有触发淡入遮罩');
    return 'fade 触发';
  });

  await check('深度13 接缝后状态无 NaN', async () => {
    const s = await state(page);
    for (const k of Object.keys(s)) {
      if (typeof s[k] === 'number') assert(Number.isFinite(s[k]), `${k} = ${s[k]}`);
    }
    return JSON.stringify(s);
  });

  await check('深度14 手机横屏 844×390 HUD 不越界', async () => {
    await page.setViewportSize({ width: 844, height: 390 });
    await page.waitForTimeout(400);
    const bad = await page.evaluate(() => {
      const ids = ['speed', 'battery', 'distance', 'stage-text', 'audio-state', 'cap-limit'];
      const out = [];
      for (const id of ids) {
        const el = document.getElementById(id);
        if (!el) continue;
        const r = el.getBoundingClientRect();
        if (r.width === 0 && r.height === 0) continue;
        if (r.left < -1 || r.top < -1 || r.right > window.innerWidth + 1 || r.bottom > window.innerHeight + 1) {
          out.push(`${id} ${JSON.stringify({ l: r.left, t: r.top, r: r.right, b: r.bottom })}`);
        }
      }
      return out;
    });
    assert(bad.length === 0, '越界：' + bad.join(' | '));
    return '全部在视口内';
  });

  await check('深度15 手机横屏无横向溢出', async () => {
    const ov = await page.evaluate(() => ({ sw: document.documentElement.scrollWidth, iw: window.innerWidth }));
    assert(ov.sw <= ov.iw + 1, `scrollWidth ${ov.sw} > ${ov.iw}`);
    return `scrollWidth ${ov.sw} ≤ ${ov.iw}`;
  });

  await check('深度16 手机竖屏 390×844 HUD 不越界', async () => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(400);
    const bad = await page.evaluate(() => {
      const ids = ['speed', 'battery', 'distance', 'stage-text', 'audio-state', 'cap-limit'];
      const out = [];
      for (const id of ids) {
        const el = document.getElementById(id);
        if (!el) continue;
        const r = el.getBoundingClientRect();
        if (r.width === 0 && r.height === 0) continue;
        if (r.left < -1 || r.top < -1 || r.right > window.innerWidth + 1 || r.bottom > window.innerHeight + 1) {
          out.push(`${id} ${JSON.stringify({ l: r.left, t: r.top, r: r.right, b: r.bottom })}`);
        }
      }
      return out;
    });
    assert(bad.length === 0, '越界：' + bad.join(' | '));
    return '全部在视口内';
  });

  await check('深度17 手机竖屏无横向溢出', async () => {
    const ov = await page.evaluate(() => ({ sw: document.documentElement.scrollWidth, iw: window.innerWidth }));
    assert(ov.sw <= ov.iw + 1, `scrollWidth ${ov.sw} > ${ov.iw}`);
    return `scrollWidth ${ov.sw} ≤ ${ov.iw}`;
  });

  await check('深度18 无控制台警告', async () => {
    assert(consoleWarnings.length === 0, consoleWarnings.slice(0, 3).join(' | '));
    return '0 条 warning';
  });

  await page.close();

  // ================= 新增（6 项） =================
  await check('新增1 URL 参数注入生效（数值 / 枚举 / 预设派生）', async () => {
    const p = await newPage(browser, '?maxSpeed=30&weather=storm&brakeMul=1.4');
    const g = await p.evaluate(() => window.__proto.getParams());
    assert(g.values.maxSpeed === 30, 'maxSpeed 未生效：' + g.values.maxSpeed);
    assert(g.values.weather === 'storm', 'weather 未生效：' + g.values.weather);
    assert(g.values.brakeMul === 1.4, 'brakeMul 未生效：' + g.values.brakeMul);
    assert(g.values.rainAmount === 1, '暴雨预设未派生：rainAmount=' + g.values.rainAmount);
    assert(g.values.fogFar === 75, '暴雨预设未派生：fogFar=' + g.values.fogFar);
    await p.close();
    return 'maxSpeed 30 / storm 预设 / brakeMul 1.4';
  });

  await check('新增2 getParams 回读与注入值一致，非法值回落基准', async () => {
    const p = await newPage(browser, '?maxSpeed=30&accelTime=abc&brakeDistance=999&unknownKey=1');
    const g = await p.evaluate(() => window.__proto.getParams());
    assert(g.values.maxSpeed === 30, '注入值未回读：' + g.values.maxSpeed);
    assert(g.base.maxSpeed === 25, '基准值不对：' + g.base.maxSpeed);
    assert(g.values.accelTime === 4.5, 'NaN 未回落基准：' + g.values.accelTime);
    assert(g.values.brakeDistance === 3.2, '越界值未回落基准：' + g.values.brakeDistance);
    assert(g.invalid.length === 2, `invalid 条数 ${g.invalid.length} ≠ 2`);
    assert(g.invalid[0].key === 'accelTime' && g.invalid[1].key === 'brakeDistance', 'invalid 记录不对');
    assert(g.unknown.includes('unknownKey'), '未知参数未记录');
    await p.close();
    return '非法 2 项回落基准，未知 1 项记录';
  });

  await check('新增3 模拟按键后音频播放，playbackRate 随速度单调变化', async () => {
    const p = await newPage(browser);
    await p.keyboard.down('KeyW');
    const samples = [];
    for (let i = 0; i < 10; i++) {
      await p.waitForTimeout(400);
      samples.push(await p.evaluate(() => window.__proto.audioState()));
    }
    await p.keyboard.up('KeyW');
    const a = samples[samples.length - 1];
    assert(a.playing, '音频没进入播放状态：' + JSON.stringify(a));
    assert(a.contextState === 'running', 'AudioContext 未运行：' + a.contextState);
    assert(a.ready, '样本未就绪');
    let mono = true;
    for (let i = 1; i < samples.length; i++) if (samples[i].playbackRate < samples[i - 1].playbackRate - 1e-6) mono = false;
    assert(mono, 'playbackRate 非单调递增：' + samples.map(s => s.playbackRate.toFixed(3)).join(','));
    assert(a.playbackRate > 0.2, `末态 playbackRate 太小：${a.playbackRate}`);
    const expect = 30.5047 * a.speedKmh;
    assert(Math.abs(a.freqHz - expect) < 1, `主频估算 ${a.freqHz.toFixed(1)} 与 30.5047×${a.speedKmh.toFixed(2)} 不符`);
    await p.close();
    return `rate ${samples[0].playbackRate.toFixed(3)}→${a.playbackRate.toFixed(3)}，主频 ${a.freqHz.toFixed(0)} Hz @ ${a.speedKmh.toFixed(1)} km/h`;
  });

  await check('新增4 改参数后速度上限随之变化', async () => {
    const p = await newPage(browser, '?maxSpeed=12');
    await p.keyboard.down('KeyW');
    await p.waitForTimeout(7000);
    const s = await state(p);
    await p.keyboard.up('KeyW');
    const kmh = s.speed * 3.6;
    assert(kmh <= 12.2, `上限未生效：${kmh.toFixed(2)} km/h`);
    assert(kmh > 11, `没到新上限：${kmh.toFixed(2)} km/h`);
    const g = await p.evaluate(() => window.__proto.getParams());
    assert(g.derived.maxSpeedMs === 12 / 3.6, '派生上限不对');
    await p.close();
    return `maxSpeed=12 → 实测上限 ${kmh.toFixed(2)} km/h`;
  });

  await check('新增5 M 键静音开关生效', async () => {
    const p = await newPage(browser);
    await p.keyboard.down('KeyW');
    await p.waitForTimeout(2500);
    await p.keyboard.up('KeyW');
    const before = await p.evaluate(() => window.__proto.audioState());
    assert(before.playing, '静音前应在播放');
    await p.keyboard.press('KeyM');
    await p.waitForTimeout(400);
    const muted = await p.evaluate(() => window.__proto.audioState());
    assert(muted.muted === true, '未进入静音态');
    assert(muted.gain === 0, `静音后增益应为 0，实际 ${muted.gain}`);
    assert(muted.playing === false, '静音后不应报为 playing');
    await p.keyboard.press('KeyM');
    await p.waitForTimeout(400);
    const back = await p.evaluate(() => window.__proto.audioState());
    assert(back.muted === false && back.gain > 0, '取消静音失败：' + JSON.stringify(back));
    await p.close();
    return '静音 / 取消静音';
  });

  await check('新增6 参数面板可见，读到生效值与基准值', async () => {
    const p = await newPage(browser, '?maxSpeed=30');
    await p.keyboard.press('KeyP');
    await p.waitForTimeout(300);
    const panel = await p.evaluate(() => {
      const el = document.getElementById('panel');
      if (!el || el.hidden) return null;
      return { text: el.innerText, rows: el.querySelectorAll('tbody tr').length };
    });
    assert(panel, '按 P 后面板没显示');
    assert(panel.rows >= 20, `参数行数 ${panel.rows} 偏少`);
    assert(panel.text.includes('最高速度'), '面板缺少参数名');
    assert(panel.text.includes('30 km/h'), '面板没显示生效值 30');
    assert(panel.text.includes('25 km/h'), '面板没显示基准值 25');
    assert(panel.text.includes('需求 5.3'), '面板没显示需求出处');
    await p.keyboard.press('KeyP');
    await p.waitForTimeout(200);
    const hidden = await p.evaluate(() => document.getElementById('panel').hidden);
    assert(hidden === true, '再按 P 没收起');
    await p.close();
    return `${panel.rows} 行参数，显示生效值与基准值`;
  });

  // ================= 2026-12-14 代码审查新增（7 项） =================
  await check('新增7 参数解析边界：空值 / 非法枚举 / 十六进制一律回落基准', async () => {
    const p = await newPage(browser, '?maxLean=&weather=hail&minTurnRadius=0x10&maxSpeed=30');
    const g = await p.evaluate(() => window.__proto.getParams());
    assert(g.values.maxLean === 18, `空值没被当成非法：maxLean=${g.values.maxLean}`);
    assert(g.values.weather === 'clear', `非法枚举没回落：weather=${g.values.weather}`);
    assert(g.values.minTurnRadius === 1.8, `十六进制没回落：minTurnRadius=${g.values.minTurnRadius}`);
    assert(g.values.maxSpeed === 30, `正常数值没生效：maxSpeed=${g.values.maxSpeed}`);
    assert(g.invalid.length === 3, `invalid 条数 ${g.invalid.length} ≠ 3`);
    assert(g.invalid.map(i => i.key).join(',') === 'maxLean,weather,minTurnRadius',
      'invalid 记录不对：' + g.invalid.map(i => i.key).join(','));
    await p.close();
    return '空值 / 非法枚举 / 十六进制 3 项回落基准，正常值 30 生效';
  });

  await check('新增8 夜预设的画面参数与刹车倍数派生正确', async () => {
    const p = await newPage(browser, '?weather=night');
    const g = await p.evaluate(() => window.__proto.getParams());
    assert(g.values.lampBoost === 2.2, `lampBoost=${g.values.lampBoost} ≠ 2.2`);
    assert(g.values.ambientBoost === 0.32, `ambientBoost=${g.values.ambientBoost} ≠ 0.32`);
    assert(g.values.fogFar === 140, `fogFar=${g.values.fogFar} ≠ 140`);
    assert(g.values.wetness === 0.25, `wetness=${g.values.wetness} ≠ 0.25`);
    assert(g.values.rainAmount === 0, `rainAmount=${g.values.rainAmount} ≠ 0`);
    assert(g.values.brakeMul === 1, `夜不是雨 / 暴雨，brakeMul 应为 1，实际 ${g.values.brakeMul}`);
    const stage = await p.evaluate(() => document.getElementById('stage-text').textContent);
    assert(stage.includes('夜'), 'HUD 路段文案没跟着预设走：' + stage);
    await p.close();
    return 'lampBoost 2.2 / ambient 0.32 / fogFar 140 / brakeMul 1';
  });

  await check('新增9 低速时音高与主频模型一致（不被速率下限截断）', async () => {
    const p = await newPage(browser);
    await p.keyboard.down('KeyW');
    await p.waitForTimeout(200);
    await p.keyboard.up('KeyW');
    await p.waitForFunction(() => window.__proto.audioState().ready, null, { timeout: 15000 });
    await holdSpeed(p, 3 / 3.6, 1.2);            // 稳住低速区间
    const r = await p.evaluate(() => {
      const s = window.__proto.getState();
      const a = window.__proto.audioState();
      return { kmh: s.speed * 3.6, rate: a.playbackRate, freq: a.freqHz, v: a.speedKmh };
    });
    assert(r.kmh > 0.5 && r.kmh < 8, `速度不在低速区间：${r.kmh.toFixed(2)} km/h`);
    assert(Math.abs(r.rate - r.v / 25) < 1e-6,
      `playbackRate ${r.rate.toFixed(4)} 与 v/25=${(r.v / 25).toFixed(4)} 不符（速率下限截断了）`);
    assert(Math.abs(r.freq - 30.5047 * r.v) < 0.5,
      `主频 ${r.freq.toFixed(1)} 与 30.5047×${r.v.toFixed(2)} 不符`);
    await p.close();
    return `${r.kmh.toFixed(2)} km/h → rate ${r.rate.toFixed(4)}，主频 ${r.freq.toFixed(1)} Hz`;
  });

  await check('新增10 场景建筑以 480 m 为周期重复（接缝内容连续）', async () => {
    const p = await newPage(browser);
    const layout = await p.evaluate(() => window.__proto.buildingLayout());
    assert(layout.length > 0, '没有建筑布局数据');
    const byKey = new Map();
    for (const b of layout) {
      const k = `${b.side}|${b.k}`;
      if (!byKey.has(k)) byKey.set(k, []);
      byKey.get(k).push(b);
    }
    let pairs = 0;
    for (const [, arr] of byKey) {
      const c0 = arr.find(b => b.cycle === 0);
      const c1 = arr.find(b => b.cycle === 1);
      assert(c0 && c1, '同一栋建筑没有第二圈的副本');
      assert(Math.abs((c0.z - c1.z) - 480) < 1e-6,
        `两圈位置差不是 480 m：${c0.z.toFixed(3)} vs ${c1.z.toFixed(3)}`);
      assert(c0.w === c1.w && c0.h === c1.h && c0.d === c1.d, '两圈尺寸不一致');
      pairs++;
    }
    await p.close();
    return `${pairs} 对建筑：两圈位置差均 480 m、尺寸一致`;
  });

  await check('新增11 参数面板读数与 getParams 一致', async () => {
    const p = await newPage(browser, '?maxSpeed=30&accelTime=3');
    await p.keyboard.press('KeyP');
    await p.waitForTimeout(300);
    const r = await p.evaluate(() => {
      const g = window.__proto.getParams();
      const rows = [...document.querySelectorAll('#panel tbody tr')].map(tr => ({
        label: tr.children[0].textContent, value: tr.children[1].textContent,
        base: tr.children[2].textContent, state: tr.children[3].textContent
      }));
      return { values: g.values, rows };
    });
    const speedRow = r.rows.find(x => x.label.includes('最高速度'));
    assert(speedRow, '面板没有最高速度这一行');
    assert(speedRow.value.startsWith('30 '), `面板生效值不对：${speedRow.value}`);
    assert(speedRow.base.startsWith('25 '), `面板基准值不对：${speedRow.base}`);
    const accelRow = r.rows.find(x => x.label.includes('0→20'));
    assert(accelRow && accelRow.value.startsWith('3 '), `加速行生效值不对：${accelRow && accelRow.value}`);
    assert(r.rows.length === Object.keys(r.values).length,
      `面板行数 ${r.rows.length} 与参数数 ${Object.keys(r.values).length} 不一致`);
    await p.keyboard.press('KeyP');
    await p.close();
    return `${r.rows.length} 行，读数与 getParams 一致`;
  });

  await check('新增12 所有页面 0 error / 0 warning / 0 失败请求 / 0 外部请求', async () => {
    assert(consoleErrors.length === 0, 'console error：' + consoleErrors.slice(0, 3).join(' | '));
    assert(consoleWarnings.length === 0, 'console warning：' + consoleWarnings.slice(0, 3).join(' | '));
    assert(badResponses.length === 0, '失败请求：' + badResponses.slice(0, 3).join(' | '));
    assert(externalRequests.length === 0, '外部请求：' + externalRequests.slice(0, 3).join(' | '));
    return `error ${consoleErrors.length} / warning ${consoleWarnings.length} / 失败请求 ${badResponses.length} / 外部请求 ${externalRequests.length}`;
  });

  await check('新增13 演示页 rain-neon：无错误 / 无外部请求 / 自检通过 / 无 NaN', async () => {
    const p = await newDemoPage(browser);
    const st = await p.evaluate(() => window.__demo.state());
    const ck = await p.evaluate(() => window.__demo.check);
    assert(ck, '演示页没有自检结果');
    assert(ck.problems.length === 0, '演示页自检问题：' + ck.problems.join(' | '));
    assert(ck.nonFiniteSamples === 0, `半精度缓冲里有 ${ck.nonFiniteSamples} 个非有限值`);
    assert(st.nan === 0, `NaN 采样计数 ${st.nan}`);
    assert(st.errors.length === 0, '演示页运行错误：' + st.errors.join(' | '));
    assert(st.dc > 0, '演示页 draw call 为 0');
    await p.close();
    return `自检问题 ${ck.problems.length} / 非有限值 ${ck.nonFiniteSamples} / draw call ${st.dc}`;
  });

  await browser.close();
  if (server) server.close();

  const failed = results.filter(r => !r.ok);
  const summary = {
    total: results.length, passed: results.length - failed.length, failed: failed.length,
    ranAt: new Date().toISOString(), base: BASE, results
  };
  fs.writeFileSync(path.join(__dirname, 'web-qa-result.json'), JSON.stringify(summary, null, 2));
  console.log(`\n合计 ${summary.total} 项：通过 ${summary.passed}，失败 ${summary.failed}`);
  console.log(`结果已写入 ${path.join(__dirname, 'web-qa-result.json')}`);
  if (failed.length) {
    console.log('失败项：');
    for (const f of failed) console.log(` - ${f.name}: ${f.detail}`);
    process.exit(1);
  }
})().catch(e => { console.error('脚本异常：', e); process.exit(2); });
