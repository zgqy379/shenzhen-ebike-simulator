const fs = require('fs');
const h = fs.readFileSync('E:/深圳电鸡模拟器/web/play/index.html', 'utf8');
const i = h.indexOf('<div id="hud"');
const j = h.indexOf('<div id="toast"');
const seg = h.slice(i, j);
const opens = (seg.match(/<div\b/g) || []).length;
const closes = (seg.match(/<\/div>/g) || []).length;
console.log('hud-open index', i, 'toast index', j);
console.log('opens', opens, 'closes', closes, 'balanced', opens === closes);
// 从 hud 开标签起做栈扫描，定位 toast 的父级
let depth = 0, parent = null;
const tokens = h.slice(i).match(/<div\b[^>]*>|<!--[\s\S]*?-->|<\/div>/g) || [];
for (const t of tokens) {
  if (t === '</div>') { depth--; if (depth === 0) break; continue; }
  if (t.startsWith('<!--')) continue;
  depth++;
}
console.log('hud closing depth reached:', depth);
