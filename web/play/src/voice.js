// 语音 / 多语种对白 / 口型层（2026-12-21 收口：63 段定制人声 / 14 说话人 / 中·粤·英各 21 段，替换旧 8 句系统 SAPI 与 32 段版本）
// 资产：assets/voice/*.ogg（定制角色人声，63 段：6 街区剧情 × 中/粤/英 18 段 + 7 家店 × 中/粤/英 21 段
// + 6 段主角独白 × 中/粤/英 18 段 + 2 处街坊吆喝 × 中/粤/英 6 段，14 位说话人），非系统 TTS；
// 浏览器自动播放策略：只在用户手势（开始骑行/进店/切语种）后播放；被拦截时仍展示字幕与口型时间线，不阻塞骑行。
const VOICE_ROOT = new URL('../assets/voice/', import.meta.url);
const LANGS = ['zh', 'yue', 'en'];
const LANG_LABEL = { zh: '中文', yue: '粤语', en: 'English' };
const LANG_SHORT = { zh: '中', yue: '粵', en: 'EN' };

let manifest = null;
let lipData = null;
let index = new Map();
let initPromise = null;
let ready = false;
let initError = null;
let currentLang = 'zh';

const audioPool = new Map();
let active = null; // { base, clip, lang, startedAt, duration, frames, audio, hideAt, text, speaker, kind }
let rafId = 0;
let ui = null;
let state = { speaking: false, base: null, clipId: null, lang: currentLang, elapsed: 0, frame: 0, mouthOpen: 0, mouthShape: 0, portraitFrames: 0, subtitle: '', speaker: '' };

function safeStorageGet(key) { try { return localStorage.getItem(key); } catch (e) { return null; } }
function safeStorageSet(key, val) { try { localStorage.setItem(key, val); } catch (e) {} }

const savedLang = safeStorageGet('szdq-voice-lang');
if (savedLang && LANGS.includes(savedLang)) currentLang = savedLang;

// 语音独立设置（2026-12-21）：语音音量独立于环境/配乐/SE，字幕开关持久化到 localStorage
const SETTINGS_KEY = 'szdq-voice-settings-v1';
const DEFAULT_VOICE_SETTINGS = { volume: 0.88, subtitles: true };
function loadVoiceSettings() {
  try {
    const raw = JSON.parse(safeStorageGet(SETTINGS_KEY) || 'null');
    if (raw && typeof raw === 'object') {
      const v = Number(raw.volume);
      return {
        volume: Number.isFinite(v) ? Math.max(0, Math.min(1, v)) : DEFAULT_VOICE_SETTINGS.volume,
        subtitles: raw.subtitles !== false
      };
    }
  } catch (e) {}
  return { ...DEFAULT_VOICE_SETTINGS };
}
let voiceSettings = loadVoiceSettings();
function persistVoiceSettings() { safeStorageSet(SETTINGS_KEY, JSON.stringify(voiceSettings)); }
export function getVoiceSettings() { return { ...voiceSettings }; }
export function setVoiceVolume(v) {
  const n = Number(v);
  if (!Number.isFinite(n)) return { ...voiceSettings };
  voiceSettings = { ...voiceSettings, volume: Math.max(0, Math.min(1, n)) };
  persistVoiceSettings();
  if (active && active.audio) { try { active.audio.volume = voiceSettings.volume; } catch (e) {} }
  refreshVoiceSettingsUI();
  return { ...voiceSettings };
}
export function setSubtitles(on) {
  voiceSettings = { ...voiceSettings, subtitles: !!on };
  persistVoiceSettings();
  applySubtitleVisibility();
  refreshVoiceSettingsUI();
  return { ...voiceSettings };
}
function applySubtitleVisibility() {
  ensureUi();
  if (ui && ui.text) {
    ui.text.style.display = voiceSettings.subtitles ? '' : 'none';
    ui.text.setAttribute('aria-hidden', voiceSettings.subtitles ? 'false' : 'true');
  }
  if (ui && ui.layer) ui.layer.dataset.subtitles = voiceSettings.subtitles ? 'on' : 'off';
}
function refreshVoiceSettingsUI() {
  if (typeof document === 'undefined') return;
  const vol = document.getElementById('voice-vol');
  const out = document.getElementById('voice-vol-out');
  if (vol) vol.value = String(Math.round(voiceSettings.volume * 100));
  if (out) out.textContent = `${Math.round(voiceSettings.volume * 100)}%`;
  const sub = document.getElementById('btn-subtitle');
  if (sub) {
    sub.textContent = `对白字幕：${voiceSettings.subtitles ? '开' : '关'}`;
    sub.setAttribute('aria-pressed', voiceSettings.subtitles ? 'true' : 'false');
    sub.dataset.subtitles = voiceSettings.subtitles ? 'on' : 'off';
  }
}

function clipSrc(file) { return new URL(file, VOICE_ROOT).href; }
function normalizeLang(lang) { return LANGS.includes(lang) ? lang : currentLang; }

export function initVoice() {
  if (initPromise) return initPromise;
  initPromise = (async () => {
    try {
      const [mr, lr] = await Promise.all([
        fetch(new URL('voice_manifest.json', VOICE_ROOT)),
        fetch(new URL('lip_sync.json', VOICE_ROOT))
      ]);
      if (!mr.ok) throw new Error('manifest HTTP ' + mr.status);
      manifest = await mr.json();
      try { lipData = lr.ok ? await lr.json() : null; } catch (e) { lipData = null; }
      index = new Map();
      for (const c of manifest.clips || []) {
        const lip = lipData && lipData.clips ? lipData.clips[c.id] : null;
        index.set(c.id, { ...c, src: clipSrc(c.file), lip: lip || null });
      }
      ready = true;
      buildUi();
      refreshLangButton();
    } catch (e) {
      initError = String(e && e.message || e);
      ready = false;
    }
  })();
  return initPromise;
}

export function voiceReady() { return initVoice(); }

export function resolveClip(base, lang) {
  const l = normalizeLang(lang);
  const direct = index.get(`${base}-${l}`);
  if (direct) return { ...direct, resolvedLang: l, fallback: false };
  // 店铺只有中/粤：English 模式回落中文并明确标记（不冒充英文配音）
  const fb = index.get(`${base}-zh`) || index.get(`${base}-yue`);
  if (fb) return { ...fb, resolvedLang: fb.lang, fallback: fb.lang !== l };
  if (index.has(base)) return { ...index.get(base), resolvedLang: index.get(base).lang, fallback: false };
  return null;
}

export function voiceInfo() {
  return {
    ready, error: initError, lang: currentLang, langs: LANGS.slice(),
    generator: manifest ? manifest.generator : null,
    route: manifest ? manifest.route : null,
    stats: manifest ? { ...manifest.stats } : null,
    speakers: manifest ? manifest.speakers : {},
    clips: manifest ? manifest.clips.map(c => ({ ...c })) : [],
    lipFps: lipData ? lipData.fps : 0
  };
}

export function voiceClips() {
  const out = {};
  for (const [id, c] of index) out[id] = { ...c, src: c.src };
  return out;
}

export function getVoiceLang() { return currentLang; }
export function setVoiceLang(lang, opts = {}) {
  if (!LANGS.includes(lang)) return currentLang;
  currentLang = lang;
  safeStorageSet('szdq-voice-lang', lang);
  refreshLangButton();
  if (opts.replay && active && active.base) {
    const base = active.base;
    let kind = active.kind;
    playDialogue(base, { kind, force: true });
  }
  return currentLang;
}
export function cycleVoiceLang() {
  const i = LANGS.indexOf(currentLang);
  const next = LANGS[(i + 1) % LANGS.length];
  return setVoiceLang(next, { replay: true });
}
function refreshLangButton() {
  const btn = typeof document !== 'undefined' ? document.getElementById('btn-lang') : null;
  if (btn) {
    btn.textContent = `语种 ${LANG_SHORT[currentLang]}`;
    btn.title = `切换配音/字幕语种（L）：当前 ${LANG_LABEL[currentLang]}`;
    btn.dataset.lang = currentLang;
  }
}

export function shopVoice(shopId) { return shopId ? `shop-${shopId}` : null; }

// 兼容旧调用：name 可以是 base（story-d1 / shop-sugar）或完整 clip id
export function playVoice(name, opts = {}) { return playDialogue(name, opts); }

export function getVoiceState() {
  if (typeof window !== 'undefined') {
    window.__voiceDiag = { ...state, ready, lang: currentLang, clipCount: index.size, settings: { ...voiceSettings } };
  }
  return { ...state, ready, lang: currentLang, clipCount: index.size, settings: { ...voiceSettings } };
}

export function playDialogue(base, opts = {}) {
  if (!base) return false;
  if (!ready) { initVoice(); return false; }
  const wantLang = normalizeLang(opts.lang || currentLang);
  let clip = resolveClip(base, wantLang);
  if (!clip && index.has(base)) clip = { ...index.get(base), resolvedLang: index.get(base).lang, fallback: false };
  if (!clip) return false;
  stopDialogue(true);
  buildUi();
  const lip = clip.lip || { fps: 30, open: [], shape: [] };
  const frames = Math.max(1, (lip.open && lip.open.length) || Math.round((clip.duration || 3) * 30));
  const duration = clip.duration || frames / (lip.fps || 30);
  let audio = null;
  try {
    audio = new Audio(clip.src);
    audio.volume = Math.max(0, Math.min(1, opts.volume ?? voiceSettings.volume));
    const p = audio.play();
    if (p && typeof p.catch === 'function') p.catch(() => {});
  } catch (e) { audio = null; }
  active = {
    base, clip, kind: opts.kind || clip.kind || 'story', lang: wantLang, resolvedLang: clip.resolvedLang,
    startedAt: performance.now(), duration, frames, lip, audio, hideAt: 0, speaker: clip.speaker, fallback: clip.fallback,
    text: clip.text, portraitFrames: 0, stage: opts.stage || null
  };
  state = {
    speaking: true, base, clipId: clip.id, lang: wantLang, resolvedLang: clip.resolvedLang, fallback: !!clip.fallback,
    elapsed: 0, frame: 0, mouthOpen: 0, mouthShape: 0, portraitFrames: 0, subtitle: clip.text,
    speaker: (manifest && manifest.speakers && manifest.speakers[clip.speaker] && manifest.speakers[clip.speaker].name) || clip.speaker,
    kind: active.kind, duration, frames, text: clip.text, fallbackLang: clip.fallback ? clip.lang : null
  };
  renderDialogueDom(active);
  if (typeof window !== 'undefined') {
    const layer = document.getElementById('dialogue-layer');
    if (layer) { layer.classList.remove('hidden'); layer.dataset.speaking = '1'; layer.dataset.base = base; layer.dataset.clip = clip.id; layer.dataset.lang = wantLang; }
  }
  startLoop();
  getVoiceState();
  return true;
}

export function stopDialogue(silent = false) {
  if (active && active.audio) { try { active.audio.pause(); active.audio.currentTime = 0; } catch (e) {} }
  if (active) { active = null; }
  if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
  if (!silent) {
    state = { ...state, speaking: false, mouthOpen: 0, mouthShape: 0 };
    const layer = document.getElementById('dialogue-layer');
    if (layer) { layer.classList.add('hidden'); layer.dataset.speaking = '0'; }
    getVoiceState();
  }
}

export function stopVoice(name) {
  if (!name || (active && (active.base === name || active.clip.id === name))) stopDialogue();
}
export function stopAllVoice() { stopDialogue(); }

function startLoop() {
  if (rafId) cancelAnimationFrame(rafId);
  const tick = () => {
    if (!active) return;
    const now = performance.now();
    let elapsed = (now - active.startedAt) / 1000;
    if (active.audio && !active.audio.paused && Number.isFinite(active.audio.currentTime) && active.audio.currentTime > 0.01) {
      elapsed = active.audio.currentTime;
    }
    const fps = active.lip.fps || 30;
    const frame = Math.max(0, Math.min(active.frames - 1, Math.floor(elapsed * fps)));
    const openArr = active.lip.open || [];
    const shapeArr = active.lip.shape || [];
    const rawOpen = openArr[frame] ?? 0;
    const shape = shapeArr[frame] ?? 0;
    const ended = elapsed >= active.duration + (active.audio && active.audio.paused ? 1.6 : 0.18);
    const mouthOpen = ended ? 0 : rawOpen;
    const mouthShape = ended ? 0 : shape;
    state = {
      ...state,
      speaking: !ended, elapsed: Number(elapsed.toFixed(2)), frame,
      mouthOpen, mouthShape, portraitFrames: active.portraitFrames,
      activeLipSampleCount: openArr.length
    };
    drawPortrait(active, mouthOpen, mouthShape, frame, elapsed, ended);
    updateDialogueDom(active, elapsed, mouthOpen, shape);
    getVoiceState();
    if (ended) {
      if (!active.hideAt) active.hideAt = now + 900;
      if (now >= active.hideAt) {
        const finished = active;
        active = null; rafId = 0;
        state = { ...state, speaking: false, mouthOpen: 0, mouthShape: 0 };
        const layer = document.getElementById('dialogue-layer');
        if (layer) { layer.classList.add('hidden'); layer.dataset.speaking = '0'; }
        if (finished && finished.audio) { try { finished.audio.pause(); } catch (e) {} }
        getVoiceState();
        return;
      }
    }
    rafId = requestAnimationFrame(tick);
  };
  rafId = requestAnimationFrame(tick);
}

function ensureUi() {
  if (typeof document === 'undefined' || ui) return ui;
  let layer = document.getElementById('dialogue-layer');
  if (!layer) {
    layer = document.createElement('div');
    layer.id = 'dialogue-layer';
    layer.className = 'hidden';
    layer.setAttribute('role', 'status');
    layer.setAttribute('aria-live', 'polite');
    layer.innerHTML = `
      <canvas id="dialogue-portrait" width="200" height="220" aria-hidden="true"></canvas>
      <div class="dialogue-body">
        <div class="dialogue-head">
          <span id="dialogue-speaker"></span>
          <span id="dialogue-lang"></span>
          <span id="dialogue-kind"></span>
        </div>
        <div id="dialogue-text"></div>
        <div class="dialogue-bar"><i id="dialogue-progress"></i></div>
      </div>`;
    document.body.appendChild(layer);
  }
  // 语种切换按钮（若 HTML 未提供则动态补一个到 .top-right）
  if (!document.getElementById('btn-lang')) {
    const top = document.querySelector('.top-right');
    if (top) {
      const b = document.createElement('button');
      b.className = 'icon-btn';
      b.id = 'btn-lang';
      b.type = 'button';
      b.textContent = '语种 中';
      b.title = '切换配音/字幕语种（L）';
      top.insertBefore(b, top.querySelector('#btn-cam'));
      b.addEventListener('click', (e) => { e.stopPropagation(); cycleVoiceLang(); });
    }
  }
  const btn = document.getElementById('btn-lang');
  if (btn && !btn.dataset.bound) {
    btn.dataset.bound = '1';
    btn.addEventListener('click', (e) => { e.stopPropagation(); cycleVoiceLang(); });
  }
  if (typeof window !== 'undefined' && !window.__voiceKeyBound) {
    window.__voiceKeyBound = true;
    window.addEventListener('keydown', (ev) => {
      if (ev.code !== 'KeyL' || ev.ctrlKey || ev.metaKey || ev.altKey) return;
      const t = ev.target;
      if (t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA')) return;
      cycleVoiceLang();
    });
  }
  const vol = document.getElementById('voice-vol');
  if (vol && !vol.dataset.bound) {
    vol.dataset.bound = '1';
    vol.addEventListener('input', () => setVoiceVolume(Number(vol.value) / 100));
  }
  const sub = document.getElementById('btn-subtitle');
  if (sub && !sub.dataset.bound) {
    sub.dataset.bound = '1';
    sub.addEventListener('click', (e) => { e.stopPropagation(); setSubtitles(!voiceSettings.subtitles); });
  }
  ui = {
    layer, canvas: document.getElementById('dialogue-portrait'),
    speaker: document.getElementById('dialogue-speaker'),
    lang: document.getElementById('dialogue-lang'),
    kind: document.getElementById('dialogue-kind'),
    text: document.getElementById('dialogue-text'),
    progress: document.getElementById('dialogue-progress')
  };
  if (ui.canvas) ui.ctx = ui.canvas.getContext('2d');
  applySubtitleVisibility();
  refreshVoiceSettingsUI();
  return ui;
}
function buildUi() { ensureUi(); refreshLangButton(); refreshVoiceSettingsUI(); }

function renderDialogueDom(a) {
  ensureUi();
  if (!ui) return;
  const sp = (manifest && manifest.speakers && manifest.speakers[a.speaker]) || { name: a.speaker, role: '', color: '#f6b51d' };
  ui.layer.style.setProperty('--speaker-color', sp.color || '#f6b51d');
  ui.speaker.textContent = `${sp.name || a.speaker}${sp.role ? ' · ' + sp.role : ''}`;
  ui.lang.textContent = `语种 ${LANG_SHORT[a.resolvedLang] || a.resolvedLang}${a.fallback ? `（${LANG_LABEL[a.resolvedLang]}）` : ''}`;
  ui.lang.dataset.lang = a.resolvedLang;
  ui.lang.dataset.fallback = a.fallback ? '1' : '0';
  ui.kind.textContent = a.kind === 'shop' ? '店头招呼'
    : a.kind === 'mono' ? `主角独白${a.stage ? ` · 第 ${a.stage} 段` : ''}`
    : a.kind === 'passer' ? '街坊吆喝'
    : (a.stage ? `第 ${a.stage} 段` : '路边对白');
  ui.text.textContent = a.text;
  ui.progress.style.width = '0%';
  ui.layer.dataset.speaker = a.speaker;
  ui.layer.dataset.lang = a.resolvedLang;
  applySubtitleVisibility();
  drawPortrait(a, 0, 0, 0, 0, false);
}
function updateDialogueDom(a, elapsed, open, shape) {
  if (!ui) return;
  const p = Math.max(0, Math.min(1, elapsed / Math.max(0.1, a.duration)));
  ui.progress.style.width = `${(p * 100).toFixed(1)}%`;
  ui.layer.dataset.mouthOpen = String(open);
  ui.layer.dataset.mouthShape = String(shape);
}

// —— 口型立绘：Canvas 2D 14 位角色（发型/帽子/围裙/眼镜按角色区分，含主角阿明与街坊阿姨），下颌与嘴型随包络帧变化 ——
function drawPortrait(a, open, shape, frame, elapsed, ended) {
  ensureUi();
  if (!ui || !ui.ctx) return;
  const ctx = ui.ctx;
  const W = 200, H = 220;
  const sp = (manifest && manifest.speakers && manifest.speakers[a.speaker]) || { color: '#f6b51d', hair: '#1f2937', skin: '#e8b98a', style: 'short' };
  const headBob = ended ? 0 : Math.sin(elapsed * 5.2) * (1 + open * 2.2);
  const blink = !ended && ((Math.floor(elapsed * 10) % 41) === 0);
  ctx.clearRect(0, 0, W, H);
  // 背景圆 + 暖光
  const bg = ctx.createRadialGradient(100, 96, 12, 100, 110, 130);
  bg.addColorStop(0, 'rgba(255,255,255,0.10)');
  bg.addColorStop(0.55, 'rgba(18,16,13,0.92)');
  bg.addColorStop(1, 'rgba(8,8,7,0.98)');
  ctx.fillStyle = bg; ctx.fillRect(0, 0, W, H);
  ctx.strokeStyle = sp.color || '#f6b51d'; ctx.globalAlpha = 0.55; ctx.lineWidth = 3;
  ctx.beginPath(); ctx.arc(100, 104, 88, 0, Math.PI * 2); ctx.stroke(); ctx.globalAlpha = 1;
  // 肩膀 / 衣服
  ctx.fillStyle = sp.color || '#f6b51d';
  ctx.beginPath(); ctx.moveTo(22, 220); ctx.quadraticCurveTo(32, 166, 74, 156); ctx.lineTo(126, 156); ctx.quadraticCurveTo(168, 166, 178, 220); ctx.closePath(); ctx.fill();
  ctx.fillStyle = 'rgba(0,0,0,0.22)';
  ctx.beginPath(); ctx.moveTo(84, 160); ctx.lineTo(100, 188); ctx.lineTo(116, 160); ctx.closePath(); ctx.fill();
  // 脖子
  ctx.fillStyle = shade(sp.skin || '#e8b98a', -18);
  ctx.beginPath(); ctx.roundRect ? ctx.roundRect(86, 132 + headBob * 0.4, 28, 30, 8) : ctx.rect(86, 132, 28, 30); ctx.fill();
  const cy = 98 + headBob;
  // 后发
  ctx.fillStyle = sp.hair || '#1f2937';
  if (sp.style === 'bun' || sp.style === 'ponytail') {
    ctx.beginPath(); ctx.arc(sp.style === 'bun' ? 100 : 146, sp.style === 'bun' ? 34 : 104 + headBob, sp.style === 'bun' ? 22 : 24, 0, Math.PI * 2); ctx.fill();
  }
  // 脸
  ctx.fillStyle = sp.skin || '#e8b98a';
  ctx.beginPath(); ctx.ellipse(100, cy + 2, 46, 52, 0, 0, Math.PI * 2); ctx.fill();
  // 耳朵
  ctx.beginPath(); ctx.ellipse(54, cy + 6, 7, 11, 0, 0, Math.PI * 2); ctx.fill();
  ctx.beginPath(); ctx.ellipse(146, cy + 6, 7, 11, 0, 0, Math.PI * 2); ctx.fill();
  // 前发 / 帽子
  ctx.fillStyle = sp.hair || '#1f2937';
  if (sp.style === 'cap' || sp.style === 'hat') {
    ctx.beginPath(); ctx.ellipse(100, cy - 36, 50, 22, 0, Math.PI, 0); ctx.fill();
    if (sp.style === 'hat') { ctx.fillStyle = '#f97316'; ctx.beginPath(); ctx.ellipse(100, cy - 38, 58, 13, 0, 0, Math.PI * 2); ctx.fill(); ctx.fillRect(72, cy - 60, 56, 22); }
    else { ctx.fillStyle = '#334155'; ctx.beginPath(); ctx.ellipse(100, cy - 38, 50, 20, 0, Math.PI, 0); ctx.fill(); ctx.fillStyle = '#1e293b'; ctx.fillRect(52, cy - 38, 96, 8); }
  } else {
    ctx.beginPath(); ctx.moveTo(54, cy - 6); ctx.quadraticCurveTo(60, cy - 62, 104, cy - 54); ctx.quadraticCurveTo(146, cy - 50, 146, cy - 2); ctx.quadraticCurveTo(122, cy - 28, 92, cy - 28); ctx.quadraticCurveTo(68, cy - 26, 54, cy - 6); ctx.fill();
  }
  // 眼睛
  ctx.strokeStyle = '#1c1917'; ctx.fillStyle = '#1c1917'; ctx.lineWidth = 3; ctx.lineCap = 'round';
  if (blink) {
    ctx.beginPath(); ctx.moveTo(74, cy - 2); ctx.lineTo(88, cy + 1); ctx.moveTo(112, cy + 1); ctx.lineTo(126, cy - 2); ctx.stroke();
  } else {
    ctx.beginPath(); ctx.arc(81, cy, 3.4, 0, Math.PI * 2); ctx.arc(119, cy, 3.4, 0, Math.PI * 2); ctx.fill();
    ctx.beginPath(); ctx.moveTo(72, cy - 12); ctx.quadraticCurveTo(81, cy - 17, 90, cy - 12); ctx.moveTo(110, cy - 12); ctx.quadraticCurveTo(119, cy - 17, 128, cy - 12); ctx.stroke();
  }
  // 眼镜（老陈）
  if (a.speaker === 'chen') {
    ctx.strokeStyle = '#111827'; ctx.lineWidth = 2.4;
    ctx.beginPath(); ctx.arc(81, cy, 13, 0, Math.PI * 2); ctx.arc(119, cy, 13, 0, Math.PI * 2); ctx.moveTo(94, cy); ctx.lineTo(106, cy); ctx.stroke();
  }
  // 眉毛（随开口轻微抬起）
  ctx.strokeStyle = shade(sp.hair || '#1f2937', 12); ctx.lineWidth = 3;
  const browDy = -open * 2;
  ctx.beginPath(); ctx.moveTo(70, cy - 20 + browDy); ctx.lineTo(90, cy - 23 + browDy); ctx.moveTo(110, cy - 23 + browDy); ctx.lineTo(130, cy - 20 + browDy); ctx.stroke();
  // 嘴部：viseme 0 静息 / 1 张嘴 A / 2 圆唇 O / 3 扁唇 E,I；开口度驱动下颌
  const mo = Math.max(0, Math.min(1, open));
  const jaw = mo * 10;
  ctx.fillStyle = '#7f1d1d';
  const mx = 100, my = cy + 26;
  if (mo < 0.08) {
    ctx.strokeStyle = '#7f1d1d'; ctx.lineWidth = 3.2;
    ctx.beginPath(); ctx.moveTo(mx - 13, my); ctx.quadraticCurveTo(mx, my + 4, mx + 13, my); ctx.stroke();
  } else if (shape === 2) {
    const rw = 8 + mo * 3, rh = 6 + jaw * 0.85;
    ctx.beginPath(); ctx.ellipse(mx, my + 1, rw, rh, 0, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = 'rgba(255,255,255,0.14)'; ctx.beginPath(); ctx.ellipse(mx, my + 1 + rh * 0.3, rw * 0.55, rh * 0.25, 0, 0, Math.PI * 2); ctx.fill();
  } else if (shape === 3) {
    const rw = 14 + mo * 6, rh = 3 + jaw * 0.55;
    ctx.beginPath(); ctx.ellipse(mx, my + 1, rw, rh, 0, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = '#f8fafc'; ctx.fillRect(mx - rw + 3, my - rh + 1, rw * 2 - 6, Math.max(2, rh * 0.45));
  } else {
    const rw = 11 + mo * 5, rh = 4 + jaw * 0.95;
    ctx.beginPath(); ctx.ellipse(mx, my + 2, rw, rh, 0, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = 'rgba(255,255,255,0.16)'; ctx.beginPath(); ctx.ellipse(mx, my + 2 + rh * 0.25, rw * 0.6, rh * 0.28, 0, 0, Math.PI * 2); ctx.fill();
  }
  // 说话声波弧线
  if (mo > 0.15) {
    ctx.strokeStyle = sp.color || '#f6b51d'; ctx.globalAlpha = 0.45 + mo * 0.4; ctx.lineWidth = 2.5;
    for (let k = 0; k < 2; k++) {
      ctx.beginPath(); ctx.arc(160, cy + 26, 12 + k * 9 + mo * 5, -0.55, 0.55); ctx.stroke();
    }
    ctx.globalAlpha = 1;
  }
  // 记录确实画过口型帧
  a.portraitFrames += 1;
  if (ui.canvas) ui.canvas.dataset.frames = String(a.portraitFrames);
}

function shade(hex, amt) {
  const m = /^#?([0-9a-f]{6})$/i.exec(hex || '');
  if (!m) return hex;
  const n = parseInt(m[1], 16);
  const r = Math.max(0, Math.min(255, ((n >> 16) & 255) + amt));
  const g = Math.max(0, Math.min(255, ((n >> 8) & 255) + amt));
  const b = Math.max(0, Math.min(255, (n & 255) + amt));
  return `rgb(${r},${g},${b})`;
}

if (typeof window !== 'undefined') {
  window.addEventListener('DOMContentLoaded', () => { buildUi(); initVoice(); refreshLangButton(); });
  if (document.readyState !== 'loading') { buildUi(); initVoice(); refreshLangButton(); }
}