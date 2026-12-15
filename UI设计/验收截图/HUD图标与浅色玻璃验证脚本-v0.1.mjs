// 2026-12-13 · HUD 线性图标 + 浅色玻璃定稿 验证截图（ego lite）
const fs = await import('node:fs/promises');

const ROOT = 'E:/深圳电鸡模拟器';
const OUT_DIR = ROOT + '/UI设计/验收截图/';
const OUT_JSON = 'E:/深圳电鸡模拟器/.box-agent-scratch/hud-20261213/result.json';
const url = (p) => 'file:///' + p.split('/').map(encodeURIComponent).join('/');
const P11 = url(ROOT + '/UI设计/11-ride-hud-prototype-v0.1.html');
const P10 = url(ROOT + '/UI设计/10-双主题验证页-v0.1.html');
const PHUD = url(ROOT + '/美术方向/HUD示意/HUD-v0.2-三档示意.html');

const task = await taskSpace('HUD 图标与浅色玻璃验证');
const page = await task.newPage();
const results = {};

// 1) 11 原型：三档深色 + 大屏浅色（含 __runCheck）
await page.goto(P11);
await page.waitForLoadState('load', { timeout: 30000 });
await page.waitForTimeout(1200);
for (const t of ['s', 'm', 'l']) {
  await page.click(`css=button[data-tier="${t}"]`);
  await page.waitForTimeout(500);
  results['ride-' + t + '-dark'] = await page.evaluate(() => window.__runCheck());
  await page.screenshot({ path: OUT_DIR + `ride-hud-v0.1-${t}-dark.png`, fullPage: true });
}
await page.click('css=#themeBtn');
await page.waitForTimeout(500);
results['ride-l-light'] = await page.evaluate(() => window.__runCheck());
await page.screenshot({ path: OUT_DIR + 'ride-hud-v0.1-l-light.png', fullPage: true });

// 2) 10 双主题验证页：跑检查 + 截图
await page.goto(P10);
await page.waitForLoadState('load', { timeout: 30000 });
await page.waitForTimeout(800);
const dual = await page.evaluate(() => window.__runCheck());
await page.screenshot({ path: OUT_DIR + '双主题验证-v0.1.png', fullPage: true });

// 3) HUD v0.2 三档示意整页截图
await page.goto(PHUD);
await page.waitForLoadState('load', { timeout: 30000 });
await page.waitForTimeout(1200);
await page.screenshot({ path: ROOT + '/美术方向/HUD示意/HUD-v0.2-三档截图.png', fullPage: true });

await fs.writeFile(OUT_JSON, JSON.stringify({ hud: results, dual }, null, 2), 'utf8');
console.log('OK ' + Object.keys(results).join(',') + ' dualFails=' + dual.statics.fails.length + '/' + dual.algo.scanFails.length);
await task.finish({ keep: [] });
