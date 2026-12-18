const fs = require('fs');
const r = JSON.parse(fs.readFileSync(require('path').join(__dirname, '..', 'retest-result.json'), 'utf8'));
for (const [vp, pages] of Object.entries(r.viewports)) {
  console.log('\n########## ' + vp);
  for (const [pk, m] of Object.entries(pages)) {
    console.log('\n=== ' + pk + ' START doc=' + JSON.stringify(m.start.doc) + ' aria=' + m.start.ariaCount + ' rmCss=' + m.start.rmCss + ' meta=' + m.start.viewportContent);
    const small = m.start.controls.filter(c => c.rect.w < 44 || c.rect.h < 44);
    console.log('  controls=' + m.start.controls.length + ' <44=' + small.length);
    for (const c of small) console.log('    - ' + c.tag + '#' + c.id + ' "' + c.name + '" ' + JSON.stringify(c.rect) + ' fs=' + c.fs + ' cr=' + c.cr);
    const noname = m.start.controls.filter(c => c.missingName);
    if (noname.length) { console.log('  missingName:'); for (const c of noname) console.log('    * ' + c.tag + '#' + c.id + ' ' + JSON.stringify(c.rect)); }
    console.log('  dialogs: ' + JSON.stringify(m.start.dialogs));
    console.log('  tabTrace: ' + m.start.tabTrace.map(t => t.id || t.tag).join(' → '));
    if (m.ride && !m.ride.error) {
      const rc = m.ride.controls.filter(c => c.rect.w < 44 || c.rect.h < 44);
      console.log('  RIDE controls=' + m.ride.controls.length + ' <44=' + rc.length);
      for (const c of rc) console.log('    r- ' + c.tag + '#' + c.id + ' "' + c.name + '" ' + JSON.stringify(c.rect));
      const cc = m.ride.containers;
      for (const k of ['route-card', 'mini-card', 'speed-cluster', 'top-actions', 'pad-left', 'pad-right', 'joy-zone', 'btn-throttle', 'btn-brake', 'btn-horn']) {
        if (cc[k]) console.log('    c- ' + k + ' shown=' + cc[k].shown + ' ' + JSON.stringify(cc[k].rect));
      }
    }
  }
}
console.log('\n########## flows');
console.log(JSON.stringify(r.flows, null, 1).slice(0, 5000));
console.log('\n########## offline');
console.log('core', JSON.stringify(r.offline.core.mb), 'assets', JSON.stringify(r.offline.assets.mb), 'total', r.offline.totalMB);
console.log('core largest:', r.offline.core.largest.map(x => x.u + '=' + (x.size / 1024).toFixed(0) + 'KB').join(' | '));
