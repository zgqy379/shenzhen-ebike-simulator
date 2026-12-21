// city-route.json 静态数据契约断言（不需要浏览器）
const fs = require('fs');
const path = require('path');
const { REPO_ROOT, evidenceDir } = require('./evidence.cjs');

const file = path.join(REPO_ROOT, 'web', 'play', 'data', 'city-route.json');
const data = JSON.parse(fs.readFileSync(file, 'utf8'));
const checks = [];
const ck = (name, ok, info) => { checks.push({ name, ok: !!ok, info }); console.log((ok ? 'PASS ' : 'FAIL ') + name + (info !== undefined ? ' :: ' + info : '')); };
const isNum = (v) => typeof v === 'number' && Number.isFinite(v);
const polyOk = (arr, allowLine) => Array.isArray(arr) && arr.length >= (allowLine ? 4 : 6) && arr.length % 2 === 0 && arr.every(isNum);

ck('version', data.version === 1, data.version);
ck('sources.attribution', Array.isArray(data.sources) && data.sources.length >= 2 && data.sources.some(s => /OpenStreetMap/i.test(s)) && data.sources.some(s => /OSRM/i.test(s)), data.sources && data.sources.join(' | '));
ck('origin', data.origin && isNum(data.origin.lat) && isNum(data.origin.lon), JSON.stringify(data.origin));
const r = data.route || {};
ck('route.points.cum', Array.isArray(r.points) && Array.isArray(r.cum) && r.points.length === r.cum.length * 2 && r.cum.length >= 2, `points=${r.points && r.points.length} cum=${r.cum && r.cum.length}`);
const cumMono = Array.isArray(r.cum) && r.cum.every(isNum) && r.cum[0] === 0 && r.cum.every((v, i) => i === 0 || v >= r.cum[i - 1]);
ck('route.cum.monotonicZeroBased', cumMono, r.cum ? `first=${r.cum[0]} last=${r.cum[r.cum.length - 1]}` : '');
ck('route.distance', isNum(r.distance) && Math.abs(r.distance - r.cum[r.cum.length - 1]) <= 0.5 && r.distance > 7000 && r.distance < 8500, `distance=${r.distance} lastCum=${r.cum[r.cum.length - 1]}`);
ck('route.geo', Array.isArray(r.geo) && r.geo.length >= 4 && r.geo.length % 2 === 0 && r.geo.every(isNum) && r.geo[0] > 113.8 && r.geo[0] < 114.2 && r.geo[1] > 22.4 && r.geo[1] < 22.7, `len=${r.geo && r.geo.length} start=${r.geo && r.geo.slice(0, 2).join(',')}`);
ck('route.startEnd', r.start && r.end && r.start.name && r.end.name && isNum(r.start.lat) && isNum(r.end.lat), `${r.start && r.start.name} -> ${r.end && r.end.name}`);
const segs = Array.isArray(r.segments) ? r.segments : [];
const segSum = segs.reduce((a, b) => a + (isNum(b.dist) ? b.dist : 0), 0);
ck('route.segments', segs.length > 0 && segs.every(s => isNum(s.dist) && s.dist > 0 && typeof s.name === 'string') && Math.abs(segSum - r.distance) / r.distance <= 0.01, `n=${segs.length} sum=${segSum.toFixed(1)} distance=${r.distance}`);

const cnt = data.counts || {};
for (const k of ['buildings', 'roads', 'greens', 'waters']) {
  ck(`counts.${k}`, Array.isArray(data[k]) && cnt[k] === data[k].length && data[k].length > 0, `counts=${cnt[k]} actual=${data[k] && data[k].length}`);
}
ck('counts.boxes', isNum(cnt.boxes) && cnt.boxes >= 0, cnt.boxes);
const badPoly = (arr, extra, allowLine) => {
  if (!Array.isArray(arr)) return 'not-array';
  for (let i = 0; i < arr.length; i++) {
    const o = arr[i];
    if (!o || !polyOk(o.c, allowLine)) return `bad-c@${i}`;
    if (extra && !extra(o)) return `bad-extra@${i}`;
  }
  return '';
};
ck('buildings.shape', !badPoly(data.buildings, o => isNum(o.h) && o.h > 0), badPoly(data.buildings, o => isNum(o.h) && o.h > 0) || `n=${data.buildings.length}`);
ck('roads.shape', !badPoly(data.roads, o => isNum(o.w) && o.w > 0, true), badPoly(data.roads, o => isNum(o.w) && o.w > 0, true) || `n=${data.roads.length}`);
ck('greens.shape', !badPoly(data.greens), badPoly(data.greens) || `n=${data.greens.length}`);
ck('waters.shape', !badPoly(data.waters), badPoly(data.waters) || `n=${data.waters.length}`);

const failed = checks.filter(c => !c.ok);
const out = { file: 'web/play/data/city-route.json', total: checks.length, passed: checks.length - failed.length, failed: failed.length, checks, summary: { distance: r.distance, points: r.points && r.points.length / 2, segments: segs.length, buildings: data.buildings && data.buildings.length, roads: data.roads && data.roads.length, greens: data.greens && data.greens.length, waters: data.waters && data.waters.length } };
const dir = evidenceDir('Web成品线');
fs.writeFileSync(path.join(dir, 'city-data-contract.json'), JSON.stringify(out, null, 2) + '\n');
console.log(`SUMMARY ${out.passed}/${out.total} -> ${path.join(dir, 'city-data-contract.json')}`);
process.exit(failed.length ? 1 : 0);