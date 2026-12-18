const r = require('../retest-result.json');
for (const vp of ['landscape-844x390', 'portrait-390x844']) {
  const c = r.viewports[vp].classic.start.controls;
  console.log('\n== ' + vp + ' classic start controls ==');
  for (const x of c) console.log(' ', (x.id || x.cls), '[' + x.name + ']', JSON.stringify(x.rect), 'fs=' + x.fs, 'cr=' + x.cr, 'aria=' + x.ariaLabel);
}
console.log('\n== city landscape resultPanel ==');
console.log(JSON.stringify(r.flows['city-landscape-844x390'].resultPanel, null, 1));
console.log('\n== city landscape pause ==', JSON.stringify(r.flows['city-landscape-844x390'].pause));
console.log('\n== city landscape confirm ==', JSON.stringify(r.flows['city-landscape-844x390'].confirm));
console.log('\n== city portrait resultPanel ==');
console.log(JSON.stringify(r.flows['city-portrait-390x844'].resultPanel, null, 1));
