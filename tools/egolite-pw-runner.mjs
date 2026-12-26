// 在 egolite 自带运行时（ego-browser nodejs）内原样执行官方 playwright-core 断言脚本。
// 用法：
//   ego-browser nodejs < tools/egolite-pw-runner.mjs
// 环境变量：
//   SZDQ_EGOLITE_PW_SCRIPTS  逗号分隔脚本名（默认 play-smoke.cjs,city-smoke.cjs,continuous-probe.cjs）
//   SZDQ_SMOKE_LITE         1（与 CI 一致 lite 模式）或 0（完整画质与帧率门槛）
//   SZDQ_EGOLITE_PW_TAG     证据目录标签（写入 验收/M0/egolite-official-<tag>/...）
const fsMod = await import("node:fs");
const pathMod = await import("node:path");
const mbMod = await import("node:module");
const fs = fsMod.default || fsMod;
const path = pathMod.default || pathMod;
const moduleBuiltin = mbMod.default || mbMod;

const ROOT = "E:/深圳电鸡模拟器";
let fileCfg = {};
try { fileCfg = JSON.parse(fs.readFileSync("C:/szdq-build/egolite-pw-config.json", "utf8")); } catch (e) {}
const LITE = fileCfg.lite !== undefined ? !!fileCfg.lite : true;
const TAG = fileCfg.tag || ("run-" + Date.now());
const realProcessExit = process.exit.bind(process);
const EVID_ROOT_NAME = `egolite-official-${TAG}`;
const EVID_ROOT_ABS = path.join(ROOT, "验收", "M0", EVID_ROOT_NAME);
fs.mkdirSync(EVID_ROOT_ABS, { recursive: true });

process.env.SZDQ_SMOKE_LITE = LITE ? "1" : "0";
delete process.env.SZDQ_SMOKE_OUT;

const createRequire = moduleBuiltin.createRequire;
const Module = moduleBuiltin;
const req = createRequire(path.join(ROOT, "web/checks/__egolite_pw_runner__.cjs"));

const t = await taskSpace("szdq-pw-official-runner");
try { const existing = await t.pages(); for (const ep0 of existing) { try { await ep0.close(); } catch (e) {} } } catch (e) {}
const keeperPage = await t.newPage(); try { await keeperPage.goto("about:blank"); } catch (e) {}
const allPollers = new Set();
const allEpages = new Set();

function mapConsoleArgs(args) {
  return (args || []).map(a => {
    if (!a) return "";
    if (a.value !== undefined) return typeof a.value === "object" ? JSON.stringify(a.value) : String(a.value);
    return a.description || a.preview || a.className || "";
  }).join(" ");
}

function normalizeKey(k) {
  if (typeof k !== "string") return k;
  if (/^Key[A-Z]$/.test(k)) return k[3].toLowerCase();
  if (/^Digit\d$/.test(k)) return k[5];
  return k;
}

function withTimeout(promise, ms, label) {
  let timer = null;
  return Promise.race([
    Promise.resolve(promise).finally(() => { if (timer) clearTimeout(timer); }),
    new Promise((_, rej) => { timer = setTimeout(() => rej(new Error(`${label} timeout after ${ms}ms`)), ms); })
  ]);
}

async function wrapPage(ep, ctx) {
  allEpages.add(ep);
  const listeners = new Map();
  let timeoutMs = 30000;
  let navTimeoutMs = 60000;
  let closed = false;
  let polling = false;

  async function applyViewport() {
    try {
      if (ctx.viewport) {
        await ep.cdp("Emulation.setDeviceMetricsOverride", {
          width: ctx.viewport.width, height: ctx.viewport.height,
          deviceScaleFactor: ctx.deviceScaleFactor || 1, mobile: !!ctx.isMobile
        });
      }
      await ep.cdp("Emulation.setTouchEmulationEnabled", { enabled: !!ctx.hasTouch });
      await ep.cdp("Runtime.enable");
      await ep.cdp("Network.enable");
      await ep.cdp("Page.enable");
      if (ctx.offline) await applyOffline(true);
    } catch (e) { /* ignore non-fatal init command issues */ }
  }
  async function applyOffline(on) {
    await ep.cdp("Network.enable");
    await ep.cdp("Network.emulateNetworkConditions", {
      offline: !!on, latency: on ? 0 : 0,
      downloadThroughput: on ? 0 : -1, uploadThroughput: on ? 0 : -1
    });
  }

  const poller = setInterval(async () => {
    if (polling || closed) return;
    polling = true;
    try {
      const evs = await ep.events();
      for (const ev of (evs || [])) {
        const m = ev && ev.method;
        const p = ev && ev.params || {};
        if (m === "Runtime.consoleAPICalled") {
          const set = listeners.get("console");
          if (set && set.size) {
            const msg = { type: () => p.type === "warning" ? "warning" : p.type, text: () => mapConsoleArgs(p.args) };
            for (const cb of set) { try { cb(msg); } catch (e) {} }
          }
        } else if (m === "Runtime.exceptionThrown") {
          const set = listeners.get("pageerror");
          if (set && set.size) {
            const ed = p.exceptionDetails || {};
            const msgText = (ed.exception && (ed.exception.description || String(ed.exception.value))) || ed.text || "pageerror";
            for (const cb of set) { try { cb({ message: msgText, toString: () => msgText }); } catch (e) {} }
          }
        } else if (m === "Network.responseReceived") {
          const set = listeners.get("response");
          if (set && set.size) {
            const r = p.response || {};
            const obj = { status: () => r.status || 0, url: () => r.url || "" };
            for (const cb of set) { try { cb(obj); } catch (e) {} }
          }
        } else if (m === "Network.requestWillBeSent") {
          const set = listeners.get("request");
          const u = (p.request && p.request.url) || "";
          // Playwright page.on('request') 不含扩展自身 content script 拉取的 chrome-extension:// 资源；过滤并计数留痕
          if (u.startsWith("chrome-extension:") || u.startsWith("devtools:")) { api.__extFiltered = (api.__extFiltered || 0) + 1; continue; }
          if (set && set.size) {
            const obj = { url: () => u };
            for (const cb of set) { try { cb(obj); } catch (e) {} }
          }
        }
      }
    } catch (e) { /* page may be closing */ } finally {
      polling = false;
    }
  }, 200);

  const api = {
    __ep: ep,
    __ctx: ctx,
    on(ev, cb) {
      if (!listeners.has(ev)) listeners.set(ev, new Set());
      listeners.get(ev).add(cb);
      return api;
    },
    off(ev, cb) { if (listeners.has(ev)) listeners.get(ev).delete(cb); },
    setDefaultTimeout(ms) { timeoutMs = Number(ms) || 30000; },
    setDefaultNavigationTimeout(ms) { navTimeoutMs = Number(ms) || 60000; },
    async goto(url, opts = {}) {
      return withTimeout(ep.goto(url, { timeout: opts.timeout || navTimeoutMs, waitUntil: opts.waitUntil || "load" }), (opts.timeout || navTimeoutMs) + 15000, "goto " + url);
    },
    async reload(opts = {}) {
      return withTimeout(ep.reload(opts), (opts.timeout || navTimeoutMs) + 15000, "reload");
    },
    async evaluate(fn, ...rest) {
      if (typeof fn === "string") {
        return ep.evaluate(new Function("return (" + fn + ");"));
      }
      const runOnce = () => {
        if (!rest.length || rest[0] === undefined) return ep.evaluate(fn);
        const clean = JSON.parse(JSON.stringify(rest[0], (_, v) => v === undefined ? null : v));
        return ep.evaluate(fn, clean);
      };
      try { return await runOnce(); }
      catch (e) {
        const s = String(e && e.message || e);
        if (s.includes("page-execution safety limit") && String(fn).includes("renderNow")) {
          await ep.waitForTimeout(1200);
          return runOnce();
        }
        throw e;
      }
    },
    async waitForFunction(fn, arg, opts) {
      const to = (opts && opts.timeout) || timeoutMs || 60000;
      const a2 = arg === undefined ? undefined : JSON.parse(JSON.stringify(arg, (_, v) => v === undefined ? null : v));
      return withTimeout(a2 === undefined ? ep.waitForFunction(fn, undefined, { timeout: to }) : ep.waitForFunction(fn, a2, { timeout: to }), to + 15000, "waitForFunction");
    },
    async screenshot(opts) { return ep.screenshot(opts || {}); },
    async click(sel, opts = {}) { return withTimeout(ep.click(sel, { timeout: opts.timeout || timeoutMs }), (opts.timeout || timeoutMs) + 10000, "click " + sel); },
    async tap(sel, opts = {}) {
      // 触屏 tap：优先真实鼠标/指针点击（按钮绑定 click 事件），失败退回 DOM click
      try { return await withTimeout(ep.click(sel, { timeout: opts.timeout || timeoutMs }), (opts.timeout || timeoutMs) + 8000, "tap " + sel); }
      catch (e) { return api.evaluate((s) => { const el = document.querySelector(s); if (el) el.click(); }, sel); }
    },
    async dispatchEvent(sel, type, init = {}) {
      return ep.evaluate(({ sel, type, init }) => {
        const el = document.querySelector(sel);
        if (!el) throw new Error("dispatchEvent target not found: " + sel);
        const EvCtor = /^pointer/i.test(type) && typeof PointerEvent === "function" ? PointerEvent
          : /^mouse/i.test(type) && typeof MouseEvent === "function" ? MouseEvent : Event;
        const ev = new EvCtor(type, Object.assign({ bubbles: true, cancelable: true, composed: true }, init));
        el.dispatchEvent(ev);
      }, { sel, type, init });
    },
    locator(sel) {
      return {
        async boundingBox() {
          return ep.evaluate((s) => {
            const el = document.querySelector(s);
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { x: r.left, y: r.top, width: r.width, height: r.height };
          }, sel);
        },
        async count() { return ep.evaluate((s) => document.querySelectorAll(s).length, sel); },
        async innerText() { return ep.evaluate((s) => { const e = document.querySelector(s); return e ? e.innerText : ""; }, sel); },
        async textContent() { return ep.evaluate((s) => { const e = document.querySelector(s); return e ? e.textContent : ""; }, sel); }
      };
    },
    keyboard: {
      down: async (k) => ep.keyboard.down(normalizeKey(k)),
      up: async (k) => ep.keyboard.up(normalizeKey(k)),
      press: async (k) => ep.keyboard.press(normalizeKey(k)),
    },
    mouse: {
      move: async (x, y) => ep.mouse.move(x, y),
      down: async (o) => ep.mouse.down(o),
      up: async (o) => ep.mouse.up(o),
      click: async (x, y) => ep.mouse.click(x, y),
    },
    async close() {
      closed = true;
      clearInterval(poller);
      allPollers.delete(poller);
      try { await ep.close(); } catch (e) {}
    },
    __stopPoller() { closed = true; clearInterval(poller); allPollers.delete(poller); },
  };
  allPollers.add(poller);
  await applyViewport();
  return api;
}

function createFakeBrowser(task) {
  const ctxs = new Set();
  const browser = {
    async newContext(opts = {}) {
      const ctx = {
        viewport: opts.viewport || { width: 1280, height: 720 },
        deviceScaleFactor: opts.deviceScaleFactor || 1,
        hasTouch: !!opts.hasTouch,
        isMobile: !!opts.isMobile,
        offline: false,
        pages: new Set(),
        async newPage() {
          const ep = await task.newPage();
          const wp = await wrapPage(ep, ctx);
          ctx.pages.add(wp);
          return wp;
        },
        async setOffline(on) {
          ctx.offline = !!on;
          for (const p of ctx.pages) {
            try { await epApply(p, ctx.offline); } catch (e) {}
          }
          async function epApply(p, v) {
            await p.__ep.cdp("Network.enable");
            await p.__ep.cdp("Network.emulateNetworkConditions", { offline: v, latency: 0, downloadThroughput: v ? 0 : -1, uploadThroughput: v ? 0 : -1 });
          }
        },
        async close() {
          for (const p of [...ctx.pages]) { try { await p.close(); } catch (e) {} }
          ctx.pages.clear();
        }
      };
      ctxs.add(ctx);
      return ctx;
    },
    async newPage(opts = {}) {
      const c = await browser.newContext(opts || {});
      return c.newPage();
    },
    async close() { for (const c of [...ctxs]) { try { await c.close(); } catch (e) {} } },
    isConnected() { return true; }
  };
  return browser;
}

// Hook require('playwright-core') inside ego runtime
const origLoad = Module._load;
let currentFakeBrowser = null;
Module._load = function (request, parent, isMain) {
  if (request === "playwright-core" || request === "playwright") {
    return { chromium: { launch: async () => currentFakeBrowser || (currentFakeBrowser = createFakeBrowser(t)) } };
  }
  return origLoad.apply(this, arguments);
};

const scripts = (Array.isArray(fileCfg.scripts) ? fileCfg.scripts.join(",") : "play-smoke.cjs,city-smoke.cjs,continuous-probe.cjs").split(",").map(s => s.trim()).filter(Boolean);
const runs = [];

for (const script of scripts) {
  currentFakeBrowser = createFakeBrowser(t);
  process.env.SZDQ_SMOKE_LITE = LITE ? "1" : "0";
  process.env.SZDQ_EVIDENCE_ROOT = `验收/M0/${EVID_ROOT_NAME}`;
  // 防止连续脚本并发串台（均为同步启动、await 完成后再跑下一个）
  process.exitCode = undefined;
  let exited = false, exitCode = 0;
  const origExit = process.exit.bind(process);
  process.exit = (code) => { exited = true; exitCode = Number(code) || 0; return undefined; };

  const t0 = Date.now();
  const full = path.join(ROOT, "web", "checks", script);
  const scriptResultSub = script === "play-smoke.cjs" ? "Web成品线" : (script === "city-smoke.cjs" ? "真实地图" : "连续长局探针");
  console.log(`[egolite-pw] START ${script} lite=${LITE}`);

  let timedOut = false;
  const finishPromise = new Promise((resolve) => {
    let done = false;
    const finish = (code) => { if (!done) { done = true; resolve(code); } };
    try {
      req.cache && (delete req.cache[full]);
      if (Module._cache && Module._cache[full]) delete Module._cache[full];
    } catch (e) {}
    try {
      req(full);
    } catch (e) {
      console.error("script sync throw:", e);
      finish(1);
      return;
    }
    const iv = setInterval(() => {
      if (exited) { clearInterval(iv); finish(exitCode); }
      else if (process.exitCode !== undefined && process.exitCode !== null) {
        // exitCode 赋值发生在脚本所有落盘完成后
        setTimeout(() => { clearInterval(iv); finish(Number(process.exitCode) || 0); }, 600);
      }
    }, 400);
  });

  const timeoutMs = 22 * 60 * 1000;
  const code = await Promise.race([
    finishPromise,
    new Promise((res) => setTimeout(() => { timedOut = true; res(-999); }, timeoutMs))
  ]);
  process.exit = origExit;
  const prevExitCode = process.exitCode;
  process.exitCode = undefined;
  for (const p of [...allPollers]) clearInterval(p);
  allPollers.clear();
  // 关闭本脚本打开的页（逐个 context close）
  if (currentFakeBrowser) { try { await currentFakeBrowser.close(); } catch (e) {} }

  runs.push({ script, exitCode: code, timedOut, wallSec: +((Date.now() - t0) / 1000).toFixed(1), processExitCodeAtEnd: prevExitCode });
  console.log(`[egolite-pw] END ${script} exitCode=${code} timedOut=${timedOut} wall=${runs[runs.length - 1].wallSec}s`);
}

const summary = { tag: TAG, lite: LITE, evidenceRoot: `验收/M0/${EVID_ROOT_NAME}`, runs, allPass: runs.length > 0 && runs.every(r => r.exitCode === 0) };
const outFile = path.join(EVID_ROOT_ABS, "egolite-runner-summary.json");
fs.writeFileSync(outFile, JSON.stringify(summary, null, 2) + "\n", "utf8");
console.log("EGOLITE_OFFICIAL_SUMMARY " + JSON.stringify(summary));
await t.finish({ keep: [] });
realProcessExit(summary.allPass ? 0 : 1);
