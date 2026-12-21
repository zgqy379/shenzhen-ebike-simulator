// 自带的极简静态服务器：只用 node 标准库，把仓库根挂到 127.0.0.1 的随机端口。
// 电机声样本在 音频/电机声/ 下，必须从仓库根提供，所以根目录固定为 REPO_ROOT。
// web-qa-checks.cjs 与 capture-evidence.cjs 共用这一份实现。
const path = require('path');
const fs = require('fs');
const http = require('http');

const REPO_ROOT = path.resolve(__dirname, '..', '..');   // 仓库根

const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8', '.wav': 'audio/wav', '.ogg': 'audio/ogg', '.mp3': 'audio/mpeg', '.png': 'image/png',
  '.jpg': 'image/jpeg', '.woff2': 'font/woff2', '.ttf': 'font/ttf', '.svg': 'image/svg+xml',
  '.webmanifest': 'application/manifest+json; charset=utf-8', '.glb': 'model/gltf-binary', '.wasm': 'application/wasm'
};

function startServer(root = REPO_ROOT, port = 0) {
  const server = http.createServer((req, res) => {
    const rel = decodeURIComponent(req.url.split('?')[0]);
    let file = path.join(root, rel);
    if (!file.startsWith(root)) { res.writeHead(403); res.end(); return; }
    if (fs.existsSync(file) && fs.statSync(file).isDirectory()) file = path.join(file, 'index.html');
    if (!fs.existsSync(file)) { res.writeHead(404); res.end('not found'); return; }
    res.writeHead(200, { 'Content-Type': MIME[path.extname(file).toLowerCase()] || 'application/octet-stream' });
    fs.createReadStream(file).pipe(res);
  });
  return new Promise(resolve => server.listen(port, '127.0.0.1', () => resolve({ server, port: server.address().port })));
}

module.exports = { REPO_ROOT, startServer };

// 本地试听入口：node web/checks/static-server.cjs [端口]（默认 8123）
if (require.main === module) {
  const port = Number(process.argv[2]) || 8123;
  startServer(REPO_ROOT, port).then(({ port: p }) => {
    console.log(`Serving ${REPO_ROOT}`);
    console.log(`Web 长局：http://127.0.0.1:${p}/web/play/index.html?mode=long`);
    console.log(`经典短线：http://127.0.0.1:${p}/web/play/index.html`);
  });
}
