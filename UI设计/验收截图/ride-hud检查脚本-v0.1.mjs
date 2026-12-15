// 骑行 HUD 原型 v0.1 复检 + 截图 r2（2026-12-13，修复命中/字号后）
const fs = await import('node:fs/promises');
const PAGE_URL = 'file:///' +
  ['E:', '深圳电鸡模拟器', 'UI设计', '11-ride-hud-prototype-v0.1.html']
    .map(encodeURIComponent).join('/');
const OUT_DIR = 'E:/深圳电鸡模拟器/UI设计/验收截图/';
const OUT_JSON = 'E:/深圳电鸡模拟器/.box-agent-scratch/ride-hud-result.json';
const OUT_TXT  = 'E:/深圳电鸡模拟器/.box-agent-scratch/ride-hud-summary.txt';

const task = await taskSpace('骑行 HUD 原型检查');
const page = task.page('p1');
await page.goto(PAGE_URL);
await page.waitForLoadState('load', { timeout: 30000 });
await page.waitForTimeout(1200);

const results = {};
for (const tier of ['s', 'm', 'l']) {
  await page.click(`css=button[data-tier="${tier}"]`);
  await page.waitForTimeout(500);
  results[tier + '-dark'] = await page.evaluate(() => window.__runCheck());
  await page.screenshot({ path: OUT_DIR + `ride-hud-v0.1-${tier}-dark.png`, fullPage: true });
}
await page.click('css=#themeBtn');
await page.waitForTimeout(400);
results['l-light'] = await page.evaluate(() => window.__runCheck());
await page.screenshot({ path: OUT_DIR + 'ride-hud-v0.1-l-light.png', fullPage: true });

const lines = [];
for (const [k, r] of Object.entries(results)) {
  lines.push(`${k}: touch=${r.touchPx} gate=${r.hitGate} baseFont=${r.baseFont} minFont=${r.minFont} bannerCentered=${r.bannerCentered} fails=${r.fails.length}`);
  for (const f of r.fails) lines.push('  FAIL ' + f);
}
await fs.writeFile(OUT_JSON, JSON.stringify(results, null, 2), 'utf8');
await fs.writeFile(OUT_TXT, lines.join('\n'), 'utf8');
console.log(lines.join('\n'));
await task.finish({ keep: [] });
