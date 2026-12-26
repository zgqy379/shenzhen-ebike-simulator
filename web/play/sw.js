// 深圳电鸡模拟器 Web 成品线 Service Worker（离线可玩）
// 首包瘦身（2026-12-18）：安装阶段只预缓存「核心壳」（HTML / JS / JSON / 字体 / wasm，约 6 MB），
// 激活并接管页面后在后台分批预热大体积素材（贴图 jpg / 模型 glb / 音频 ogg，precache-manifest-assets.json）。
// 策略：缓存优先、运行时同源 GET 回填；导航请求离线回退 index.html；Range 请求走网络。
const CACHE = 'szdq-web-play-v18';
const CORE = [
  './',
  './index.html',
  './manifest.webmanifest',
  './icon.svg',
  './audio/manifest.json',
  './precache-manifest-assets.json',
  './src/main.js',
  './src/sim.js',
  './src/long_world.js',
  './src/route_map.js',
  './src/street_dressing.js',
  './src/hero_fx.js',
  './src/events46.js',
  './src/codex.js',
  './src/config.js',
  './src/input.js',
  './src/hud.js',
  './src/audio.js',
  './src/voice.js',
  './src/climate.js',
  './src/climate_fx.js',
  './src/traffic.js',
  './src/pedestrians.js',
  './city.html',
  './src/city_main.js',
  './src/city_map.js',
  './src/characters.js',
  './data/city-route.json'
];

async function readList(url) {
  try {
    const res = await fetch(url, { cache: 'no-store' });
    if (!res.ok) return null;
    const arr = await res.json();
    return Array.isArray(arr) && arr.length ? arr : null;
  } catch (e) { return null; }
}

// 后台预热大体积素材：并发 6、失败跳过、已在缓存里直接跳过
async function warmAssets() {
  try {
    const list = await readList('./precache-manifest-assets.json');
    if (!list) return;
    const cache = await caches.open(CACHE);
    let i = 0;
    const worker = async () => {
      while (i < list.length) {
        const u = list[i++];
        try {
          const hit = await cache.match(u);
          if (hit) continue;
          const res = await fetch(new Request(u, { cache: 'reload' }));
          if (res && res.ok) await cache.put(u, res);
        } catch (e) { /* 单个素材失败不阻塞其余 */ }
      }
    };
    await Promise.all(Array.from({ length: 6 }, worker));
    const marker = await caches.open(CACHE);
    await marker.put('./__assets_warm__', new Response(String(list.length), { headers: { 'content-type': 'text/plain' } }));
  } catch (e) { /* 预热失败不影响页面 */ }
}

self.addEventListener('install', (event) => {
  event.waitUntil((async () => {
    const cache = await caches.open(CACHE);
    let list = CORE;
    const manifest = await readList('./precache-manifest.json');
    if (manifest) list = manifest.concat(['./precache-manifest-assets.json']);
    await Promise.allSettled(list.map(async (u) => {
      try { await cache.add(new Request(u, { cache: 'reload' })); } catch (e) { /* 单个资源失败不阻塞安装 */ }
    }));
    await self.skipWaiting();
  })());
});

self.addEventListener('activate', (event) => {
  event.waitUntil((async () => {
    const keys = await caches.keys();
    await Promise.all(keys.filter(k => k.startsWith('szdq-web-play-') && k !== CACHE).map(k => caches.delete(k)));
    await self.clients.claim();
    await warmAssets(); // 首包先可用，大素材后台补齐离线缓存
  })());
});

self.addEventListener('fetch', (event) => {
  const req = event.request;
  if (req.method !== 'GET') return;
  let url;
  try { url = new URL(req.url); } catch (e) { return; }
  if (url.origin !== self.location.origin) return;
  // Range 请求（音频拖拽等）走网络，不进缓存
  if (req.headers.has('range')) return;
  // network-first-v18-core：HTML/JS/JSON 核心壳联网优先，在线立即拿到新版本；离线回退缓存。媒体/模型仍缓存优先省流量。
  const isCoreCode = req.mode === 'navigate' || url.pathname.endsWith('.html') || url.pathname.endsWith('.js') || url.pathname.endsWith('.json');
  event.respondWith((async () => {
    const cache = await caches.open(CACHE);
    if (url.pathname.endsWith('/__assets_warm__')) return new Response('ok');
    if (isCoreCode) {
      try {
        const net = await fetch(new Request(req, { cache: 'no-cache' }));
        if (net && net.ok && net.type === 'basic') cache.put(req, net.clone()).catch(() => {});
        return net;
      } catch (e) {
        const hitCore = await cache.match(req, { ignoreSearch: true });
        if (hitCore) return hitCore;
        if (req.mode === 'navigate') {
          const shell = await cache.match('./index.html');
          if (shell) return shell;
        }
        throw e;
      }
    }
    const hit = await cache.match(req, { ignoreSearch: true });
    if (hit) return hit;
    try {
      const res = await fetch(req);
      if (res && res.ok && res.type === 'basic') cache.put(req, res.clone()).catch(() => {});
      return res;
    } catch (e) {
      if (req.mode === 'navigate') {
        const shell = await cache.match('./index.html');
        if (shell) return shell;
      }
      throw e;
    }
  })());
});