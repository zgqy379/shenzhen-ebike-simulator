// 临时静态服务器：给团结 WebGL 构建产物用。只做 MIME 正确 + brotli/gzip 预压缩文件分发。
// 用法：node serve-webgl.mjs <dir> <port>
import http from 'node:http';
import { createReadStream, statSync } from 'node:fs';
import { extname, join, normalize } from 'node:path';

const dir = process.argv[2];
const port = Number(process.argv[3] || 8099);
const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.wasm': 'application/wasm',
  '.data': 'application/octet-stream',
  '.unityweb': 'application/octet-stream',
  '.mem': 'application/octet-stream',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.svg': 'image/svg+xml',
  '.css': 'text/css; charset=utf-8',
  '.ico': 'image/x-icon',
  '.symbols.json': 'application/json; charset=utf-8',
};

http.createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost');
  let p = normalize(decodeURIComponent(url.pathname)).replace(/^([/\\])+/, '');
  if (p === '' || p.endsWith('/')) p += 'index.html';
  const file = join(dir, p);
  if (!file.startsWith(dir)) { res.writeHead(403).end('forbidden'); return; }

  let body = file;
  let enc = null;
  // 团结的 .unityweb 本身就是 Brotli 压缩包：带 Content-Encoding: br 交给浏览器解，
  // 首屏更快（Unity 官方提示）；没有该头时由 loader 自带的 Brotli 解压器兜底。
  if (/\.unityweb$/.test(p)) enc = 'br';
  else for (const [ext, e] of [['.br', 'br'], ['.gz', 'gzip']]) {
    try { if (statSync(file + ext).isFile()) { body = file + ext; enc = e; break; } } catch { }
  }
  let st;
  try { st = statSync(body); } catch { res.writeHead(404).end('not found: ' + p); console.log('404', p); return; }
  const head = { 'Content-Type': MIME[extname(p).toLowerCase()] || 'application/octet-stream', 'Cache-Control': 'no-store' };
  if (enc) head['Content-Encoding'] = enc;
  res.writeHead(200, head);
  console.log('200', p, enc || '-', st.size);
  createReadStream(body).pipe(res);
}).listen(port, '127.0.0.1', () => console.log(`serving ${dir} at http://127.0.0.1:${port}/`));
