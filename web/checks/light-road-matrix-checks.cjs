// 三态光照 × 干湿路面对照实验台 —— 自动检查
//
// 运行（自带静态服务器，不需要另起 python）：
//   cd web/checks && npm i && node light-road-matrix-checks.cjs
// 需要本机 Edge：chromium.launch({ channel: 'msedge', headless: true })。
// 也可指向已有服务器：node light-road-matrix-checks.cjs --url http://127.0.0.1:8765/web/experiments/light-road-matrix/index.html
// 结果写到脚本同目录的 light-road-matrix-result.json；任一项失败则退出码 1。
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

(async () => {
  let server = null;
  if (!BASE) {
    const started = await startServer(REPO_ROOT);
    server = started.server;
    BASE = `http://127.0.0.1:${started.port}/web/experiments/light-road-matrix/index.html`;
    console.log(`自带静态服务器：仓库根 ${REPO_ROOT} → ${BASE}\n`);
  } else {
    console.log(`使用外部服务器：${BASE}\n`);
  }
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const page = watchPage(await browser.newPage({ viewport: { width: 1280, height: 900 } }), '实验台');
  await page.goto(BASE, { waitUntil: 'load' });
  await page.waitForFunction(() => window.__lab && window.__lab.ready, null, { timeout: 30000 });

  await check('实验1 页面加载无 404 / 5xx', async () => {
    await page.waitForTimeout(600);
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

  await check('实验5 页面显式标注「不是引擎渲染结果」', async () => {
    const txt = await page.evaluate(() => document.body.innerText);
    assert(txt.includes('不是引擎渲染结果'), '页面缺少「不是引擎渲染结果」');
    assert(txt.includes('实验台'), '页面缺少「实验台」字样');
    return '页面含免责标注';
  });

  await check('实验6 列出待引擎侧标定的视觉参数（≥5 条）', async () => {
    const n = await page.evaluate(() => document.querySelectorAll('#todo-list li').length);
    assert(n >= 5, `待标定清单只有 ${n} 条`);
    return `${n} 条待引擎标定`;
  });

  await check('实验7 面板与入口为中文', async () => {
    const txt = await page.evaluate(() => document.querySelector('.panel').innerText);
    for (const w of ['光照态', '路面态', '观察机位', '帧率', 'DrawCall', '关键参数']) {
      assert(txt.includes(w), `面板缺少中文项「${w}」`);
    }
    assert(txt.includes('晴') && txt.includes('黄昏') && txt.includes('夜'), '面板缺少三态光照按钮');
    assert(txt.includes('干地') && txt.includes('雨后湿地') && txt.includes('暴雨积水'), '面板缺少三态路面按钮');
    return '面板全中文，三态按钮齐全';
  });

  await check('实验8 三态光照可切换且参数明显不同', async () => {
    const seen = {};
    for (const id of ['clear', 'dusk', 'night']) {
      await page.evaluate(i => window.__lab.setLighting(i, true), id);
      await page.waitForTimeout(120);
      seen[id] = await page.evaluate(() => window.__lab.state().params);
    }
    const exposure = ['clear', 'dusk', 'night'].map(k => seen[k].exposure);
    const fog = ['clear', 'dusk', 'night'].map(k => seen[k].fogDensity);
    const bloom = ['clear', 'dusk', 'night'].map(k => seen[k].bloomStrength);
    assert(new Set(exposure).size === 3, `三态曝光未各自不同：${exposure}`);
    assert(new Set(fog).size === 3, `三态雾浓度未各自不同：${fog}`);
    assert(bloom[2] > bloom[1] && bloom[1] > bloom[0], `Bloom 未按 晴<黄昏<夜 递增：${bloom}`);
    assert(seen.clear.sunIntensity > seen.dusk.sunIntensity, '晴的直射光未强于黄昏');
    assert(seen.night.lampIntensity === 1 && seen.clear.lampIntensity === 0, '路灯强度未按 夜亮 / 晴灭 区分');
    return `曝光 ${exposure.join('/')}；雾 ${fog.join('/')}；Bloom ${bloom.join('/')}`;
  });

  await check('实验9 三态路面可切换且观感参数明显不同', async () => {
    const seen = {};
    for (const id of ['dry', 'wet', 'storm']) {
      await page.evaluate(i => window.__lab.setRoad(i, true), id);
      await page.waitForTimeout(120);
      seen[id] = await page.evaluate(() => window.__lab.state().params);
    }
    assert(seen.dry.wetness === 0 && seen.storm.wetness === 1, '干/积水的湿度不是 0/1');
    assert(seen.wet.wetness > 0 && seen.wet.wetness < 1, '雨后湿地湿度不是中间值');
    assert(seen.dry.rainAmount === 0 && seen.storm.rainAmount === 1, '干/暴雨的雨量不是 0/1');
    assert(seen.storm.rippleAmount > seen.wet.rippleAmount, '暴雨涟漪未强于雨后湿地');
    assert(seen.storm.fogBoost > seen.dry.fogBoost, '暴雨能见度未低于干地');
    return `湿度 ${seen.dry.wetness}/${seen.wet.wetness}/${seen.storm.wetness}；雨量 ${seen.dry.rainAmount}/${seen.wet.rainAmount}/${seen.storm.rainAmount}`;
  });

  await check('实验10 干地哑光、湿地与积水可见反射差异', async () => {
    const r = await page.evaluate(() => {
      const out = {};
      for (const id of ['dry', 'wet', 'storm']) {
        window.__lab.setRoad(id, true);
        out[id] = { reflector: window.__lab.state().params.wetness };
      }
      return out;
    });
    // 反射层可见性由湿度驱动：干地不画反射镜，湿/积水画
    const vis = await page.evaluate(() => {
      const read = () => {
        let v = null;
        // 通过场景对象查询反射镜可见性
        const api = window.__lab;
        v = api.reflectorVisible ? api.reflectorVisible() : null;
        return v;
      };
      window.__lab.setRoad('dry', true);
      const dry = read();
      window.__lab.setRoad('storm', true);
      const storm = read();
      return { dry, storm };
    });
    assert(vis.dry === false, `干地仍绘制反射镜（visible=${vis.dry}）`);
    assert(vis.storm === true, `积水态未绘制反射镜（visible=${vis.storm}）`);
    return '干地无反射镜，积水有反射镜';
  });

  await check('实验11 帧率与 draw call 为真实读数且非零', async () => {
    await page.evaluate(() => { window.__lab.setLighting('night', true); window.__lab.setRoad('wet', true); });
    await page.waitForTimeout(1500);
    const s = await page.evaluate(() => window.__lab.state());
    assert(Number.isFinite(s.fps) && s.fps > 0, `帧率读数异常：${s.fps}`);
    assert(Number.isFinite(s.drawCalls) && s.drawCalls > 10, `draw call 读数异常：${s.drawCalls}`);
    assert(Number.isFinite(s.triangles) && s.triangles > 1000, `三角形读数异常：${s.triangles}`);
    return `fps ${s.fps} / draw call ${s.drawCalls} / 三角形 ${s.triangles}`;
  });

  await check('实验12 帧缓冲无 NaN / Inf', async () => {
    const c = await page.evaluate(() => window.__lab.check);
    assert(c && c.ok, `自检未通过：${JSON.stringify(c)}`);
    assert(c.nonFiniteSamples === 0, `非有限采样 ${c.nonFiniteSamples} 个`);
    assert(c.sampled > 0, '未取到帧缓冲样本');
    return `采样 ${c.sampled} 个，非有限 0`;
  });

  await check('实验13 全部生效参数为有限值', async () => {
    const bad = await page.evaluate(() => {
      const p = window.__lab.state().params;
      const out = [];
      for (const [k, v] of Object.entries(p)) {
        if (typeof v === 'number' && !Number.isFinite(v)) out.push(k);
        if (Array.isArray(v) && !v.every(Number.isFinite)) out.push(k);
      }
      return out;
    });
    assert(bad.length === 0, '非有限参数：' + bad.join(', '));
    return '全部有限';
  });

  await check('实验14 状态切换是平滑过渡（中间态既非起点也非终点）', async () => {
    await page.evaluate(() => window.__lab.setLighting('clear', true));
    await page.waitForTimeout(200);
    await page.evaluate(() => window.__lab.setLighting('night', false));
    await page.waitForTimeout(320);   // 过渡 0.9 s，取中途
    const mid = await page.evaluate(() => window.__lab.state().params.exposure);
    await page.waitForTimeout(1200);
    const end = await page.evaluate(() => window.__lab.state().params.exposure);
    const start = await page.evaluate(() => { window.__lab.setLighting('clear', true); return window.__lab.state().params.exposure; });
    assert(mid > Math.min(start, end) && mid < Math.max(start, end),
      `过渡不是渐变：起点 ${start} / 中间 ${mid} / 终点 ${end}`);
    return `曝光 晴 ${start} → 中间 ${mid.toFixed(3)} → 夜 ${end}`;
  });

  await check('实验15 关键参数滑块可调且实时生效', async () => {
    const before = await page.evaluate(() => window.__lab.rendererState());
    const eff = await page.evaluate(() => window.__lab.setParam('exposure', 1.5));
    const after = await page.evaluate(() => window.__lab.rendererState());
    assert(after.exposure > before.exposure, `曝光滑块无效：${before.exposure} → ${after.exposure}`);
    const beforeRain = await page.evaluate(() => window.__lab.rendererState().rainInstances);
    await page.evaluate(() => window.__lab.setParam('rain', 1.5));
    const afterRain = await page.evaluate(() => window.__lab.rendererState().rainInstances);
    assert(afterRain > beforeRain, `雨强度滑块无效：${beforeRain} → ${afterRain}`);
    const beforeFog = await page.evaluate(() => window.__lab.rendererState().fogDensity);
    await page.evaluate(() => window.__lab.setParam('fog', 2));
    const afterFog = await page.evaluate(() => window.__lab.rendererState().fogDensity);
    assert(afterFog > beforeFog, `雾浓度滑块无效：${beforeFog} → ${afterFog}`);
    await page.evaluate(() => { window.__lab.setParam('exposure', 1); window.__lab.setParam('neon', 1); window.__lab.setParam('rain', 1); window.__lab.setParam('fog', 1); });
    return `曝光 ${before.exposure.toFixed(2)}→${after.exposure.toFixed(2)}；雨实例 ${beforeRain}→${afterRain}；雾 ${beforeFog.toFixed(4)}→${afterFog.toFixed(4)}`;
  });

  await check('实验16 三个观察机位可切换', async () => {
    for (const v of ['cross', 'neon', 'street']) {
      const ok = await page.evaluate(id => window.__lab.setView(id), v);
      assert(ok, `机位 ${v} 切换失败`);
      await page.waitForTimeout(120);
    }
    return '三个机位均可切换';
  });

  await check('实验17 页面无横向溢出', async () => {
    await page.setViewportSize({ width: 1024, height: 800 });
    await page.waitForTimeout(300);
    const ov = await page.evaluate(() => ({ sw: document.documentElement.scrollWidth, iw: window.innerWidth }));
    assert(ov.sw <= ov.iw + 1, `溢出：scrollWidth ${ov.sw} > ${ov.iw}`);
    await page.setViewportSize({ width: 1280, height: 900 });
    return `scrollWidth ${ov.sw} ≤ ${ov.iw}`;
  });

  await check('实验18 九种组合均可渲染且不报错', async () => {
    for (const l of ['clear', 'dusk', 'night']) {
      for (const r of ['dry', 'wet', 'storm']) {
        await page.evaluate(([a, b]) => { window.__lab.setLighting(a, true); window.__lab.setRoad(b, true); }, [l, r]);
        await page.waitForTimeout(90);
        const s = await page.evaluate(() => window.__lab.state());
        assert(s.nonFiniteSamples === 0, `${l}/${r} 出现非有限采样`);
      }
    }
    assert(consoleErrors.length === 0, '组合切换过程中出现控制台错误：' + consoleErrors.slice(0, 2).join(' | '));
    assert(consoleWarnings.length === 0, '组合切换过程中出现控制台警告：' + consoleWarnings.slice(0, 2).join(' | '));
    return '9 组合全部通过';
  });

  await browser.close();
  if (server) server.close();

  const out = path.join(__dirname, 'light-road-matrix-result.json');
  fs.writeFileSync(out, JSON.stringify({
    target: BASE,
    ranAt: new Date().toISOString(),
    total: results.length,
    passed: results.filter(r => r.ok).length,
    failed: results.filter(r => !r.ok).length,
    results
  }, null, 2), 'utf8');

  const failed = results.filter(r => !r.ok);
  console.log(`\n${results.length - failed.length}/${results.length} 通过，结果写入 ${out}`);
  process.exit(failed.length ? 1 : 0);
})().catch(e => { console.error(e); process.exit(1); });
