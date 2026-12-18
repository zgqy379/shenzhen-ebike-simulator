const fs = require('fs');
const r = JSON.parse(fs.readFileSync(require('path').join(__dirname, '..', 'probe-result.json'), 'utf8'));
for (const [vp, pages] of Object.entries(r.viewports)) {
  console.log('\n########## ' + vp);
  for (const [pk, m] of Object.entries(pages)) {
    console.log('\n=== ' + pk + '  body=' + m.body + ' doc=' + JSON.stringify(m.doc) + ' aria=' + m.ariaCount + ' rmCss=' + m.rmCss + ' rmMatch=' + m.rmMatch);
    const small = m.controls.filter(c => c.rect.w < 44 || c.rect.h < 44);
    console.log('  controls=' + m.controls.length + ' <44px=' + small.length);
    for (const c of small) console.log('    - ' + c.tag + '#' + c.id + ' "' + c.name + '" ' + JSON.stringify(c.rect) + ' fs=' + c.fs + ' cr=' + c.cr + ' missingName=' + c.missingName);
    const noname = m.controls.filter(c => c.missingName);
    if (noname.length) { console.log('  missingName:'); for (const c of noname) console.log('    * ' + c.tag + '#' + c.id + ' ' + JSON.stringify(c.rect)); }
    console.log('  tabTrace:');
    for (const t of m.tabTrace) console.log('    -> ' + t.tag + '#' + t.id + ' "' + t.name + '" ' + JSON.stringify(t.rect));
    if (m.ride) {
      const rc = m.ride.controls.filter(c => c.rect.w < 44 || c.rect.h < 44);
      console.log('  RIDE controls=' + m.ride.controls.length + ' <44=' + rc.length + ' containers=' + Object.entries(m.ride.containers).filter(([,v])=>v.shown).map(([k,v])=>k+JSON.stringify(v.rect)).join(' | '));
      for (const c of rc) console.log('    r- ' + c.tag + '#' + c.id + ' "' + c.name + '" ' + JSON.stringify(c.rect));
    }
  }
}
console.log('\n########## flows');
console.log(JSON.stringify(r.flows, null, 1).slice(0, 6000));
console.log('\n########## offline');
console.log(JSON.stringify(r.offline, null, 1).slice(0, 3000));
