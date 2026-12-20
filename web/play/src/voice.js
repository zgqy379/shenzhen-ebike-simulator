// 语音层（2026-12-20 长局路线与体验补强）：离线合成中文人声片段（Windows SAPI System.Speech，本机 Huihui zh-CN），
// 资产在 assets/voice/，16-bit / 22.05 kHz 单声道 WAV。这里只做加载与播放兜底，不依赖音频总线；
// 浏览器自动播放策略：语音只在用户手势（开始骑行 / 进店）之后调用 playVoice 才会出声。
// 边界：SAPI 离线音色为系统桌面语音，自然度/情感不及商业 TTS；未做配音对口型与多语种。

const VOICE_CLIPS = {
  leg1: { src: '../assets/voice/leg1.wav', label: '第 1 趟开场', kind: 'chapter' },
  leg2: { src: '../assets/voice/leg2.wav', label: '第 2 趟开场', kind: 'chapter' },
  leg3: { src: '../assets/voice/leg3.wav', label: '第 3 趟开场', kind: 'chapter' },
  leg4: { src: '../assets/voice/leg4.wav', label: '第 4 趟开场', kind: 'chapter' },
  leg5: { src: '../assets/voice/leg5.wav', label: '第 5 趟开场', kind: 'chapter' },
  leg6: { src: '../assets/voice/leg6.wav', label: '第 6 趟开场', kind: 'chapter' },
  'call-sugar': { src: '../assets/voice/call-sugar.wav', label: '糖水铺叫卖', kind: 'call' },
  'call-tea': { src: '../assets/voice/call-tea.wav', label: '柠檬茶叫卖', kind: 'call' }
};

const shopVoiceByShop = { sugar: 'call-sugar', tea: 'call-tea' };
const pool = {};

function clipUrl(name) {
  const c = VOICE_CLIPS[name];
  return c ? new URL(c.src, import.meta.url).href : null;
}

export function voiceClips() {
  return Object.fromEntries(Object.entries(VOICE_CLIPS).map(([k, v]) => [k, { ...v, src: clipUrl(k) }]));
}

export function shopVoice(shopId) {
  return shopVoiceByShop[shopId] || null;
}

// 播放指定片段；返回是否命中可用片段。失败（自动播放拦截/解码失败）静默兜底，不阻塞骑行。
export function playVoice(name, opts = {}) {
  const url = clipUrl(name);
  if (!url) return false;
  try {
    let a = pool[name];
    if (!a) { a = new Audio(url); pool[name] = a; }
    a.currentTime = 0;
    a.volume = Math.max(0, Math.min(1, opts.volume ?? 0.8));
    const p = a.play();
    if (p && typeof p.catch === 'function') p.catch(() => {});
    return true;
  } catch (e) {
    return false;
  }
}

export function stopVoice(name) {
  const a = pool[name];
  if (a) { try { a.pause(); a.currentTime = 0; } catch (e) {} }
}

export function stopAllVoice() {
  for (const k of Object.keys(pool)) stopVoice(k);
}
