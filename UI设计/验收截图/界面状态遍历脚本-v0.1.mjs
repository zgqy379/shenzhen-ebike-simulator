// 2026-12-13 · UI 五状态自动遍历（引擎无关）
// 驱动 05-prototype-v0.5.html 自带评审面板（页面 × 状态 × 档位），
// 按 CFG 适用性跳过「本页不适用」的组合，采集控件语义与状态条可见性，
// 输出结果 JSON 与每屏代表截图。对应 TC-UI-02（页面五状态）。
const fs = await import('node:fs/promises');

const ROOT = 'E:/深圳电鸡模拟器';
const PAGE = ROOT + '/UI设计/05-prototype-v0.5.html';
const OUT_DIR = ROOT + '/UI设计/验收截图';
const SHOT_DIR = OUT_DIR + '/states';
const OUT_JSON = OUT_DIR + '/界面状态遍历-result.json';
const url = (p) => 'file:///' + p.split('/').map(encodeURIComponent).join('/');

await fs.mkdir(SHOT_DIR, { recursive: true }).catch(() => {});

const task = await taskSpace('UI 五状态遍历');
const page = await task.newPage();
await page.goto(url(PAGE));
await page.waitForLoadState('load', { timeout: 30000 });
await page.waitForTimeout(1200);

const readPanel = () => page.evaluate(() => {
  const q = (g) => Array.from(document.querySelectorAll('#' + g + ' button'))
    .map((b) => b.getAttribute('data-' + ({ 'rv-screens': 'screen', 'rv-tiers': 'tier', 'rv-states': 'state' }[g])));
  return {
    screens: q('rv-screens'), tiers: q('rv-tiers'), states: q('rv-states'),
    status: document.getElementById('rv-status')?.textContent || '',
    screen: document.getElementById('device')?.getAttribute('data-screen'),
    state: document.getElementById('device')?.getAttribute('data-state'),
    tier: document.getElementById('device')?.getAttribute('data-tier'),
    disabled: document.querySelectorAll('#device [disabled]').length,
    ariaDisabled: document.querySelectorAll('#device [aria-disabled="true"]').length,
    busy: document.getElementById('screens')?.getAttribute('aria-busy') === 'true',
    errHidden: document.getElementById('bar-error')?.hidden !== false,
    permHidden: document.getElementById('bar-notice')?.hidden !== false,
    visibleScreens: Array.from(document.querySelectorAll('#device .screen'))
      .filter((el) => getComputedStyle(el).display !== 'none').length,
  };
});

const panel = await readPanel();
const screens = panel.screens;
const states = panel.states;
const rows = [];
let shotCount = 0;

for (const s of screens) {
  await page.click(`css:#rv-screens button[data-screen="${s}"]`);
  await page.waitForTimeout(250);
  let shotForScreen = 0;
  for (const st of states) {
    await page.click(`css:#rv-states button[data-state="${st}"]`);
    await page.waitForTimeout(220);
    const r = await readPanel();
    const na = /不适用/.test(r.status);
    // 期望：非「不适用」时，状态与 device 一致；error/permission 态对应状态条可见
    const expectErr = st === 'error' && !na ? false : null;
    const expectPerm = st === 'permission' && !na ? false : null;
    const fails = [];
    if (!na && r.state !== st) fails.push('stateMismatch');
    if (expectErr === false && r.errHidden) fails.push('errBarHidden');
    if (expectPerm === false && r.permHidden) fails.push('permBarHidden');
    if (r.busy && st !== 'loading') fails.push('unexpectedBusy');
    rows.push({
      screen: s, state: st, tier: r.tier, notApplicable: na, statusText: r.status,
      disabled: r.disabled, ariaDisabled: r.ariaDisabled, busy: r.busy,
      visibleScreens: r.visibleScreens, fails,
    });
    // 截图：每屏主态 + 第一个特殊态（error > permission > empty）
    const wantShot = st === 'main' || (shotForScreen === 1 && ['error', 'permission', 'empty'].indexOf(st) >= 0)
      || (shotForScreen === 0 && st !== 'main');
    if (!na && wantShot) {
      await page.screenshot({ path: `${SHOT_DIR}/states-${s}-${st}.png`, fullPage: true });
      shotCount++; shotForScreen++;
    }
  }
}

const summary = {
  generatedAt: new Date().toISOString(),
  combos: rows.length,
  applicable: rows.filter((r) => !r.notApplicable).length,
  skipped: rows.filter((r) => r.notApplicable).length,
  shots: shotCount,
  totalFails: rows.reduce((n, r) => n + r.fails.length, 0),
  failRows: rows.filter((r) => r.fails.length),
};
await fs.writeFile(OUT_JSON, JSON.stringify({ summary, rows }, null, 2), 'utf8');
console.log(`OK combos=${summary.combos} applicable=${summary.applicable} skipped=${summary.skipped} shots=${shotCount} fails=${summary.totalFails}`);
await task.finish({ keep: [] });
