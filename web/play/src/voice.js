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
  // 电影插画式半身像（低饱和暖灰/制服色系 + 暖橙轮廓光 + 虚化街窗底景）：去掉圆头豆豆眼贴纸感，嘴型仍由 viseme 驱动
  const mo = Math.max(0, Math.min(1, open));
  const jaw = mo * 9;
  const skin = sp.skin || '#d8b08c';
  const hair = sp.hair || '#262423';
  const accent = sp.color || '#f6b51d';
  ctx.clearRect(0, 0, W, H);
  const bg = ctx.createLinearGradient(0, 0, W, H);
  bg.addColorStop(0, '#1d2228'); bg.addColorStop(0.6, '#141312'); bg.addColorStop(1, '#0d0c0b');
  ctx.fillStyle = bg; ctx.fillRect(0, 0, W, H);
  // 虚化街窗/店灯光斑底景（按角色说话人类型给冷暖环境微差）
  for (let k = 0; k < 7; k++) {
    const bx = 18 + ((k * 47 + a.speaker.length * 13) % 164), by = 22 + ((k * 61) % 130);
    ctx.fillStyle = k % 2 === 0 ? 'rgba(246,181,29,0.055)' : 'rgba(130,180,210,0.045)';
    ctx.beginPath(); ctx.arc(bx, by, 12 + (k % 3) * 7, 0, Math.PI * 2); ctx.fill();
  }
  // 细画框与暖色轮廓线（取代圆环卡通底）
  ctx.strokeStyle = 'rgba(242,236,224,0.14)'; ctx.lineWidth = 1.5; ctx.strokeRect(5, 5, W - 10, H - 10);
  ctx.strokeStyle = accent; ctx.globalAlpha = 0.7; ctx.lineWidth = 2.5;
  ctx.beginPath(); ctx.moveTo(5, 46); ctx.lineTo(5, 5); ctx.lineTo(46, 5); ctx.stroke(); ctx.globalAlpha = 1;

  const cx = 100, cy = 96 + headBob * 0.8;
  // 肩膀与外套：衣服用低饱和版角色色（向深灰压 55%），不再整块荧光色
  const coat = shade(accent, -36);
  ctx.fillStyle = coat;
  ctx.beginPath(); ctx.moveTo(18, 220); ctx.quadraticCurveTo(26, 168, 72, 154); ctx.lineTo(128, 154); ctx.quadraticCurveTo(174, 168, 182, 220); ctx.closePath(); ctx.fill();
  // 衣领与内搭（白领衬衫白领口/围裙V领区分）
  ctx.fillStyle = sp.style === 'cap' || a.speaker === 'me' ? '#e8e4dc' : 'rgba(20,18,16,0.78)';
  ctx.beginPath(); ctx.moveTo(80, 154); ctx.lineTo(100, 190); ctx.lineTo(120, 154); ctx.lineTo(108, 156); ctx.lineTo(100, 172); ctx.lineTo(92, 156); ctx.closePath(); ctx.fill();
  // 颈部与下颌投影
  ctx.fillStyle = shade(skin, -26);
  ctx.beginPath(); ctx.roundRect ? ctx.roundRect(86, 128 + headBob * 0.3, 28, 32, 6) : ctx.rect(86, 128, 28, 32); ctx.fill();

  // 后侧头发（发髻/马尾）
  ctx.fillStyle = hair;
  if (sp.style === 'bun') { ctx.beginPath(); ctx.arc(100, cy - 50, 20, 0, Math.PI * 2); ctx.fill(); }
  else if (sp.style === 'ponytail') { ctx.beginPath(); ctx.ellipse(142, cy - 10, 18, 32, 0.25, 0, Math.PI * 2); ctx.fill(); }

  // 头部：稍修长自然的椭圆脸型（不是圆球脸），左暖右冷柔和明暗面
  ctx.fillStyle = shade(skin, -8);
  ctx.beginPath(); ctx.ellipse(cx, cy + 4, 38, 47, 0, 0, Math.PI * 2); ctx.fill();
  ctx.fillStyle = skin;
  ctx.beginPath(); ctx.ellipse(cx - 5, cy + 2, 33, 45, 0, 0, Math.PI * 2); ctx.fill();
  // 耳廓
  ctx.fillStyle = shade(skin, -14);
  ctx.beginPath(); ctx.ellipse(62, cy + 6, 5.5, 10, -0.1, 0, Math.PI * 2); ctx.fill();

  // 发型 / 头盔帽
  ctx.fillStyle = hair;
  if (sp.style === 'cap') {
    ctx.fillStyle = '#3b424c'; ctx.beginPath(); ctx.ellipse(100, cy - 32, 42, 22, 0, Math.PI, 0); ctx.fill();
    ctx.fillStyle = '#272d35'; ctx.fillRect(58, cy - 34, 84, 6);
  } else if (sp.style === 'hat') {
    ctx.fillStyle = '#b96f25'; ctx.beginPath(); ctx.ellipse(100, cy - 36, 50, 11, 0, 0, Math.PI * 2); ctx.fill();
    ctx.beginPath(); ctx.roundRect ? ctx.roundRect(68, cy - 62, 64, 26, 8) : ctx.rect(68, cy - 62, 64, 26); ctx.fill();
  } else {
    ctx.beginPath(); ctx.moveTo(61, cy - 2); ctx.quadraticCurveTo(60, cy - 52, 102, cy - 47); ctx.quadraticCurveTo(140, cy - 44, 139, cy - 2);
    ctx.quadraticCurveTo(118, cy - 24, 92, cy - 24); ctx.quadraticCurveTo(72, cy - 22, 61, cy - 2); ctx.fill();
  }

  // 眉眼：细眼线与自然眉（不做大圆豆眼），眨眼线更柔和
  ctx.strokeStyle = '#2a2421'; ctx.lineCap = 'round';
  if (blink) {
    ctx.lineWidth = 2.2;
    ctx.beginPath(); ctx.moveTo(76, cy - 1); ctx.lineTo(89, cy); ctx.moveTo(112, cy); ctx.lineTo(125, cy - 1); ctx.stroke();
  } else {
    ctx.lineWidth = 2.1;
    ctx.beginPath(); ctx.moveTo(76, cy - 2); ctx.quadraticCurveTo(82, cy - 5, 89, cy - 2); ctx.moveTo(112, cy - 2); ctx.quadraticCurveTo(118, cy - 5, 125, cy - 2); ctx.stroke();
    ctx.fillStyle = '#231f1d'; ctx.beginPath(); ctx.arc(83, cy - 1, 2.1, 0, Math.PI * 2); ctx.arc(118, cy - 1, 2.1, 0, Math.PI * 2); ctx.fill();
  }
  // 鼻影细线（增加面部立体感而非贴纸平面）
  ctx.strokeStyle = 'rgba(90,56,36,0.35)'; ctx.lineWidth = 1.8;
  ctx.beginPath(); ctx.moveTo(100, cy + 2); ctx.lineTo(97, cy + 14); ctx.lineTo(102, cy + 15); ctx.stroke();
  if (a.speaker === 'chen') {
    ctx.strokeStyle = '#1e242c'; ctx.lineWidth = 2.2;
    ctx.beginPath(); ctx.roundRect ? ctx.roundRect(71, cy - 9, 24, 17, 5) : ctx.rect(71, cy - 9, 24, 17); ctx.stroke();
    ctx.beginPath(); ctx.roundRect ? ctx.roundRect(106, cy - 9, 24, 17, 5) : ctx.rect(106, cy - 9, 24, 17); ctx.stroke();
    ctx.beginPath(); ctx.moveTo(95, cy - 2); ctx.lineTo(106, cy - 2); ctx.stroke();
  }
  // 眉毛随开口微抬
  ctx.strokeStyle = shade(hair, 8); ctx.lineWidth = 2.6;
  ctx.beginPath(); ctx.moveTo(72, cy - 13 - open * 2); ctx.quadraticCurveTo(82, cy - 16 - open * 2, 91, cy - 13 - open * 2);
  ctx.moveTo(110, cy - 13 - open * 2); ctx.quadraticCurveTo(119, cy - 16 - open * 2, 129, cy - 13 - open * 2); ctx.stroke();

  // 嘴部与下颌：自然唇色与口型开合（viseme 1/2/3）
  const mx = 100, my = cy + 27 + jaw * 0.25;
  if (mo < 0.08) {
    ctx.strokeStyle = '#7c4442'; ctx.lineWidth = 2.4;
    ctx.beginPath(); ctx.moveTo(mx - 10, my); ctx.quadraticCurveTo(mx, my + 2.5, mx + 10, my); ctx.stroke();
  } else {
    const rw = shape === 2 ? 5.5 + mo * 2.5 : (shape === 3 ? 11 + mo * 3 : 8 + mo * 3.5);
    const rh = shape === 2 ? 4 + jaw * 0.65 : (shape === 3 ? 2.5 + jaw * 0.45 : 3.5 + jaw * 0.72);
    ctx.fillStyle = '#6d3534';
    ctx.beginPath(); ctx.ellipse(mx, my + 1, rw, rh, 0, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = 'rgba(245,236,226,0.55)'; ctx.fillRect(mx - rw * 0.72, my - rh + 1.5, rw * 1.44, Math.max(1.2, rh * 0.28));
    // 下巴轻微下移增强说话动势
    ctx.strokeStyle = 'rgba(110,70,50,0.28)'; ctx.lineWidth = 1.6;
    ctx.beginPath(); ctx.moveTo(cx - 14, cy + 42 + jaw * 0.35); ctx.quadraticCurveTo(cx, cy + 48 + jaw * 0.5, cx + 14, cy + 42 + jaw * 0.35); ctx.stroke();
  }
  // 右侧暖色轮廓光 + 克制的声波细线
  ctx.strokeStyle = accent; ctx.globalAlpha = 0.38; ctx.lineWidth = 2;
  ctx.beginPath(); ctx.ellipse(cx, cy + 4, 38.5, 47.5, 0, -0.5, 0.55); ctx.stroke(); ctx.globalAlpha = 1;
  if (mo > 0.18) {
    ctx.strokeStyle = accent; ctx.globalAlpha = 0.35 + mo * 0.3; ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(160, cy + 14); ctx.lineTo(160 + mo * 10, cy + 14); ctx.moveTo(162, cy + 22); ctx.lineTo(168 + mo * 14, cy + 22); ctx.stroke();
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