// 首包瘦身（2026-12-18）：把 Service Worker 预缓存清单拆成两层，幂等可重复运行。
//   precache-manifest.json        → 核心壳（HTML / JS / JSON / 字体 / wasm），安装阶段预缓存，首包 ≈ 6 MB
//   precache-manifest-assets.json → 大体积素材（jpg / glb / ogg 等），激活后由 sw.js 后台并发预热
// 用法：node web/checks/build-precache.cjs
const fs = require('fs');
const path = require('path');
const ROOT = path.resolve(__dirname, '..', 'play');
const CORE_F = path.join(ROOT, 'precache-manifest.json');
const ASSET_F = path.join(ROOT, 'precache-manifest-assets.json');
const MEDIA = new Set(['.jpg', '.jpeg', '.png', '.webp', '.glb', '.gltf', '.ogg', '.mp3', '.wav', '.mp4', '.webm']);
const read = (f) => { try { const a = JSON.parse(fs.readFileSync(f, 'utf8')); return Array.isArray(a) ? a : []; } catch (e) { return []; } };
const all = [...new Set([...read(CORE_F), ...read(ASSET_F)])].sort();
const size = (u) => { try { return fs.statSync(path.join(ROOT, u)).size; } catch (e) { return 0; } };
const core = [], assets = [], missing = [];
for (const u of all) {
  const abs = path.join(ROOT, u);
  if (!fs.existsSync(abs)) { missing.push(u); continue; }
  (MEDIA.has(path.extname(u).toLowerCase()) ? assets : core).push(u);
}
if (missing.length) console.log('pruned missing:', missing.join(', '));
fs.writeFileSync(CORE_F, JSON.stringify(core, null, 2) + '\n');
fs.writeFileSync(ASSET_F, JSON.stringify(assets, null, 2) + '\n');
const mb = (arr) => (arr.reduce((s, u) => s + size(u), 0) / 1048576).toFixed(2) + ' MB';
console.log(`core  : ${core.length} 项 ${mb(core)}`);
console.log(`assets: ${assets.length} 项 ${mb(assets)}`);