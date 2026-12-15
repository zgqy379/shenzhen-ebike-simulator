// 双主题验证 · 一次目标一个 TaskSpace（2026-12-13）
const fs = await import('node:fs/promises');

const PAGE_URL = 'file:///' +
  ['E:', '深圳电鸡模拟器', 'UI设计', '10-双主题验证页-v0.1.html']
    .map(encodeURIComponent).join('/');

const OUT_JSON = 'E:/深圳电鸡模拟器/.box-agent-scratch/dual-theme-result.json';
const OUT_TXT  = 'E:/深圳电鸡模拟器/.box-agent-scratch/dual-theme-summary.txt';
const OUT_PNG  = 'E:/深圳电鸡模拟器/UI设计/验收截图/双主题验证-v0.1.png';

const task = await taskSpace('深圳电鸡模拟器双主题验证');
const page = task.page('p1');
await page.goto(PAGE_URL);
await page.waitForFunction(() => typeof window.__runCheck === 'function', undefined, { timeout: 15000 });

const result = await page.evaluate(() => window.__runCheck());
await fs.writeFile(OUT_JSON, JSON.stringify(result, null, 2), 'utf8');

const lines = [];
lines.push('time: ' + result.time);
lines.push('statics total=' + result.statics.total + ' fails=' + result.statics.fails.length);
for (const f of result.statics.fails) {
  lines.push('STATIC FAIL: ' + f.theme + ' ' + f.label + ' ' + f.ratio + ' < ' + f.gate);
}
lines.push('algo darkWorst=' + result.algo.darkWorst + ' lightWorst=' + result.algo.lightWorst);
lines.push('algo scanFails=' + result.algo.scanFails.length);
for (const x of result.algo.scanFails) {
  lines.push('ALGO FAIL: scene=' + x.scene + ' alpha=' + x.alpha + ' ratio=' + x.secondaryRatio);
}
await fs.writeFile(OUT_TXT, lines.join('\n'), 'utf8');

await page.screenshot({ path: OUT_PNG });
console.log(lines.join('\n'));
console.log('screenshot: ' + OUT_PNG);

await task.finish({ keep: [] });
