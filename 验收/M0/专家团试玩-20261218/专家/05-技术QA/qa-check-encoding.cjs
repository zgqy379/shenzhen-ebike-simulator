const fs = require('fs');
const path = require('path');
const root = 'E:/深圳电鸡模拟器/web/play';
const exts = ['.js', '.html', '.json', '.md', '.css', '.webmanifest'];
const bom = [], crlf = [];
function walk(d) {
  for (const f of fs.readdirSync(d)) {
    const p = path.join(d, f);
    const st = fs.statSync(p);
    if (st.isDirectory()) { if (f !== 'node_modules' && f !== 'data') walk(p); continue; }
    if (!exts.includes(path.extname(f))) continue;
    const b = fs.readFileSync(p);
    if (b[0] === 0xEF && b[1] === 0xBB && b[2] === 0xBF) bom.push(p);
    let c = 0;
    for (let i = 0; i < b.length - 1; i++) if (b[i] === 13 && b[i + 1] === 10) c++;
    if (c > 0) crlf.push(p + ' (' + c + ')');
  }
}
walk(root);
console.log('BOM files:', bom.length); bom.forEach(x => console.log('  ', x));
console.log('CRLF files:', crlf.length); crlf.forEach(x => console.log('  ', x));
