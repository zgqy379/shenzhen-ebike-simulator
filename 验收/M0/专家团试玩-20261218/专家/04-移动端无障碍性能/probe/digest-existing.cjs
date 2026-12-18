// 读取既有 ui/*.json，输出紧凑摘要：视口/滚动/小热区/低对比/重叠/容器
const fs = require('fs');
const path = require('path');
const DIR = path.join(__dirname, '..', '..', '..', '采集', 'ui');
const files = fs.readdirSync(DIR).filter(f => f.endsWith('.json')).sort();

for (const f of files) {
  const j = JSON.parse(fs.readFileSync(path.join(DIR, f), 'utf8'));
  const vp = j.viewport, doc = j.doc;
  console.log('\n=== ' + f + '  [' + vp.w + 'x' + vp.h + ' dpr=' + vp.dpr + '] body="' + j.bodyClasses + '"');
  console.log('  doc scroll: w=' + doc.sw + ' cw=' + doc.cw + ' h=' + doc.sh + ' ch=' + doc.ch +
    '  overflowX=' + (doc.sw > doc.cw + 1) + ' overflowY=' + (doc.sh > doc.ch + 1));
  const st = j.smallTargets || [];
  if (st.length) {
    console.log('  smallTargets (<40px): ' + st.length);
    for (const t of st) console.log('    - ' + t.sel + ' | "' + t.text + '" | ' + JSON.stringify(t.rect));
  }
  const lc = j.lowContrast || [];
  if (lc.length) {
    console.log('  lowContrast (<3.0 & <18px): ' + lc.length);
    for (const t of lc.slice(0, 25)) console.log('    - fs=' + t.fs + ' cr=' + t.contrast + ' ' + t.sel + ' | "' + t.text + '" | ' + JSON.stringify(t.rect));
  }
  const op = j.overlapPairs || [];
  if (op.length) { console.log('  overlapPairs:'); for (const o of op) console.log('    - ' + o.a + ' × ' + o.b + ' area=' + o.area); }
  const so = j.subOverlaps || [];
  if (so.length) { console.log('  subOverlaps:'); for (const o of so) console.log('    - ' + o.a + ' × ' + o.b + ' area=' + o.area); }
  const ct = j.containers || {};
  const shown = Object.entries(ct).filter(([, v]) => v && v.shown).map(([k, v]) => k + '(' + JSON.stringify(v.rect) + ')');
  if (shown.length) console.log('  containers: ' + shown.join('  '));
  const it = j.interactive || [];
  if (it.length) {
    console.log('  interactive: ' + it.length);
    for (const b of it) console.log('    * ' + b.sel + ' | "' + b.text + '" | ' + JSON.stringify(b.rect) + ' fs=' + b.fs + ' cr=' + b.contrast);
  }
}
