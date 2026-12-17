// 深圳电鸡模拟器 Web 成品线 Service Worker（离线可玩）
// 策略：安装时预缓存核心壳 + 运行时同源 GET 全部缓存优先、网络回填；导航请求离线回退 index.html。
const CACHE = 'szdq-web-play-v8';
const CORE = [
  './',
  './index.html',
  './manifest.webmanifest',
  './icon.svg',
  './audio/manifest.json',
  './src/main.js',
  './src/sim.js',
  './src/events46.js',
  './src/config.js',
  './src/input.js',
  './src/hud.js',
  './src/audio.js',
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

self.addEventListener('install', (event) => {
  event.waitUntil((async () => {
    const cache = await caches.open(CACHE);
    let list = CORE;
    try {
      const res = await fetch('./precache-manifest.json', { cache: 'no-store' });
      if (res.ok) { const arr = await res.json(); if (Array.isArray(arr) && arr.length) list = arr; }
    } catch (e) { /* 回退 CORE 列表 */ }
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
  event.respondWith((async () => {
    const cache = await caches.open(CACHE);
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