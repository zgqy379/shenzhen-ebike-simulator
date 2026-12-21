// 长局街区语音自动调度 + 语音独立设置 + 口型/多语种覆盖自动化验收（2026-12-21）
// 验证：① 第 1 段剧情播完自动接主角独白 mono-d1（不抢话、不重复）；
//      ② 到华强北雨棚街/沙尾夜市自动播街坊吆喝 passer-d3/d5；
//      ③ 主角独白/街坊吆喝标签与口型驱动；中/粤/英三语 63 段覆盖；
//      ④ 暂停面板独立语音音量滑块 + 对白字幕开关（隐藏/恢复字幕、localStorage 持久化）。
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

(async () => {
  const out = evidenceDir('Web长局街区生命与语音');
  fs.mkdirSync(out, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const CHANNEL = process.env.PW_CHANNEL || 'msedge';
  const LAUNCH_ARGS = (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean);
  const base = `http://127.0.0.1:${port}/web/play/index.html?seed=20261220&nosw=1&autoq=0`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: LAUNCH_ARGS });
  const page = await browser.newPage({ viewport: { width: 1440, height: 810 } });
  const errors = [];
  page.on('pageerror', e => errors.push(String(e && e.stack || e)));
  page.on('console', m => { if (m.type() === 'error') errors.push('console: ' + m.text()); });
  const checks = [];
  const ck = (name, ok, detail = '') => { checks.push({ name, ok: !!ok, detail }); console.log(`${ok ? '[PASS]' : '[FAIL]'} ${name}${detail ? ' — ' + detail : ''}`); };
  const report = { at: new Date().toISOString(), checks };
  try {
    await page.goto(base, { waitUntil: 'domcontentloaded' });
    await page.waitForFunction(() => window.__play && window.__play.ready, null, { timeout: 120000 });
    await page.evaluate(() => window.__play.voiceReady());
    await sleep(300);

    const meta = await page.evaluate(() => {
      const info = window.__play.voiceInfo();
      const clips = window.__play.voiceClips();
      const ids = Object.keys(clips);
      const ui = { vol: !!document.getElementById('voice-vol'), sub: !!document.getElementById('btn-subtitle'), volOut: (document.getElementById('voice-vol-out') || {}).textContent, subText: (document.getElementById('btn-subtitle') || {}).textContent, subPressed: (document.getElementById('btn-subtitle') || {}).getAttribute('aria-pressed') };
      const langs = { zh: 0, yue: 0, en: 0 };
      for (const id of ids) { const l = clips[id].lang; if (langs[l] !== undefined) langs[l]++; }
      const kinds = {};
      for (const id of ids) { const k = clips[id].kind || 'story'; kinds[k] = (kinds[k] || 0) + 1; }
      const multi = { mono: ['zh', 'yue', 'en'].every(l => !!clips['mono-d1-' + l]), passer: ['zh', 'yue', 'en'].every(l => !!clips['passer-d3-' + l]), shop: ['zh', 'yue', 'en'].every(l => !!clips['shop-sugar-' + l]) };
      return { stats: info.stats, clipCount: ids.length, langs, kinds, multi, ui, settings: window.__play.getVoiceSettings() };
    });
    report.meta = meta;
    ck('voice.63clipsAndLangs', meta.clipCount === 63 && meta.stats.clipCount === 63 && meta.langs.zh >= 21 && meta.langs.yue >= 21 && meta.langs.en >= 21 && meta.multi.mono && meta.multi.passer && meta.multi.shop, JSON.stringify({ n: meta.clipCount, langs: meta.langs, kinds: meta.kinds }));
    ck('voice.settingsUiPresent', meta.ui.vol && meta.ui.sub && meta.ui.subPressed === 'true' && meta.ui.volOut === '88%' && /对白字幕：开/.test(meta.ui.subText || ''), JSON.stringify(meta.ui));

    // 实时采样：开始全程线，观察 story-d1 → mono-d1 自动衔接
    // 先在菜单里同步跑完 D2–D6 着色器预热（无 GPU 环境编译会阻塞主线程数秒，避免把开场剧情消耗掉）
    await page.evaluate(() => { window.__play.prewarmLongWorld(); });
    const immediate = await page.evaluate(() => { window.__play.setAutoEvents(false); window.__play.startLong(); return { v: window.__play.getVoiceState(), ls: window.__play.longVoiceState(), phase: window.__play.getAppPhase() }; });
    report.immediate = immediate;
    const seen = new Map();
    const sample = async (ms, stopWhen = null) => {
      const t0 = Date.now();
      while (Date.now() - t0 < ms) {
        const snap = await page.evaluate(() => ({ v: window.__play.getVoiceState(), ls: window.__play.longVoiceState(), dom: document.getElementById('dialogue-text') ? document.getElementById('dialogue-text').textContent.slice(0, 36) : '' }));
        const v = snap.v || {};
        if (v.speaking && v.clipId) {
          if (!seen.has(v.clipId)) seen.set(v.clipId, { clipId: v.clipId, kind: v.kind, speaker: v.speaker, lang: v.lang, resolvedLang: v.resolvedLang, text: (v.text || v.subtitle || '').slice(0, 42), duration: v.duration, mouthMax: 0 });
          const rec = seen.get(v.clipId);
          rec.mouthMax = Math.max(rec.mouthMax, +(v.mouthOpen || 0).toFixed(2));
          report.live = { speaking: v.speaking, clipId: v.clipId, kind: v.kind, subtitleText: snap.dom };
        }
        if (stopWhen && stopWhen(seen, snap)) break;
        await sleep(150);
      }
    };
    // D1：等 story-d1 播完并由调度器自动播 mono-d1
    await sample(26000, (s, snap) => s.has('mono-d1-zh') && !snap.v.speaking && snap.ls.monoPlayed.includes(1));
    const d1 = { seen: [...seen.keys()], monoPlayed: await page.evaluate(() => window.__play.longVoiceState().monoPlayed), voiceState: await page.evaluate(() => window.__play.getVoiceState()) };
    report.d1 = d1;
    ck('auto.storyThenMonoD1', seen.has('story-d1-zh') && seen.has('mono-d1-zh') && d1.monoPlayed.includes(1), JSON.stringify({ seen: d1.seen, monoPlayed: d1.monoPlayed }));
    const m1 = seen.get('mono-d1-zh') || {};
    ck('auto.monoKindMouth', m1.kind === 'mono' && m1.mouthMax > 0.2 && (m1.text || '').length > 5 && /阿明|主角/.test(m1.speaker || ''), JSON.stringify(m1));

    // 字幕开关：在 mono 播报时隐藏 / 恢复；独立音量滑块持久化
    await page.evaluate(() => { window.__play.stopDialogue(); window.__play.playDialogue('mono-d2', { kind: 'mono', stage: 2 }); });
    await sleep(350);
    const subTest = await page.evaluate(async () => {
      const layer = document.getElementById('dialogue-layer');
      const txt = document.getElementById('dialogue-text');
      const btn = document.getElementById('btn-subtitle');
      const before = { display: getComputedStyle(txt).display, text: txt.textContent.slice(0, 20), kind: document.getElementById('dialogue-kind').textContent, ds: layer.dataset.subtitles, pressed: btn.getAttribute('aria-pressed') };
      btn.click();
      await new Promise(r => setTimeout(r, 150));
      const off = { display: getComputedStyle(txt).display, ds: layer.dataset.subtitles, pressed: btn.getAttribute('aria-pressed'), text: btn.textContent, stored: JSON.parse(localStorage.getItem('szdq-voice-settings-v1') || '{}') };
      const vol = document.getElementById('voice-vol');
      vol.value = '35'; vol.dispatchEvent(new Event('input', { bubbles: true }));
      await new Promise(r => setTimeout(r, 150));
      const volOn = { settings: window.__play.getVoiceSettings(), out: document.getElementById('voice-vol-out').textContent, stored: JSON.parse(localStorage.getItem('szdq-voice-settings-v1') || '{}') };
      btn.click();
      await new Promise(r => setTimeout(r, 150));
      const on = { display: getComputedStyle(txt).display, ds: layer.dataset.subtitles, pressed: btn.getAttribute('aria-pressed'), text: btn.textContent };
      vol.value = '88'; vol.dispatchEvent(new Event('input', { bubbles: true }));
      return { before, off, volOn, on, after: window.__play.getVoiceSettings() };
    });
    report.settings = subTest;
    ck('settings.subtitleToggle', subTest.before.display !== 'none' && subTest.off.display === 'none' && subTest.off.ds === 'off' && subTest.off.pressed === 'false' && subTest.off.stored.subtitles === false && subTest.on.display !== 'none' && subTest.on.ds === 'on' && subTest.on.pressed === 'true', JSON.stringify({ before: subTest.before.display, off: subTest.off, on: subTest.on }));
    ck('settings.voiceVolumeIndependent', Math.abs(subTest.volOn.settings.volume - 0.35) < 0.001 && subTest.volOn.out === '35%' && Math.abs(subTest.volOn.stored.volume - 0.35) < 0.001 && Math.abs(subTest.after.volume - 0.88) < 0.001, JSON.stringify({ v: subTest.volOn, after: subTest.after.volume }));
    ck('settings.monoKindLabel', subTest.before.kind.includes('主角独白') && subTest.before.text.length > 4, JSON.stringify({ kind: subTest.before.kind, text: subTest.before.text }));

    // D3 华强北雨棚街：传送到 D3b，先自动独白 mono-d3，再自动街坊吆喝 passer-d3
    await page.evaluate(() => { window.__play.stopDialogue(); window.__play.teleport(-2215, -7.1); window.__play.setInvuln(60); window.__play.setAutoEvents(false); window.__play.dismissTransient(); });
    await sample(34000, (s, snap) => s.has('mono-d3-zh') && s.has('passer-d3-zh') && !snap.v.speaking && snap.ls.passerPlayed.includes('d3'));
    const d3state = await page.evaluate(() => window.__play.longVoiceState());
    report.d3 = { seen: [...seen.keys()], state: d3state };
    ck('auto.monoPasserD3', seen.has('mono-d3-zh') && seen.has('passer-d3-zh') && d3state.monoPlayed.includes(3) && d3state.passerPlayed.includes('d3'), JSON.stringify({ seen: [...seen.keys()], state: d3state }));
    const p3 = seen.get('passer-d3-zh') || {};
    ck('auto.passerKindMouth', p3.kind === 'passer' && p3.mouthMax > 0.2 && (p3.text || '').length > 5 && /街坊/.test(p3.speaker || ''), JSON.stringify(p3));

    // D5 沙尾夜市：自动独白 mono-d5 + 街坊吆喝 passer-d5
    await page.evaluate(() => { window.__play.stopDialogue(); window.__play.teleport(-3985, -7.1); window.__play.setInvuln(60); window.__play.setAutoEvents(false); window.__play.dismissTransient(); });
    await sleep(250);
    await sample(36000, (s, snap) => s.has('mono-d5-zh') && s.has('passer-d5-zh') && !snap.v.speaking && snap.ls.passerPlayed.includes('d5'));
    const d5state = await page.evaluate(() => window.__play.longVoiceState());
    report.d5 = { seen: [...seen.keys()], state: d5state };
    ck('auto.monoPasserD5', seen.has('mono-d5-zh') && seen.has('passer-d5-zh') && d5state.monoPlayed.includes(5) && d5state.passerPlayed.includes('d5'), JSON.stringify({ seen: [...seen.keys()], state: d5state }));

    // 多语种：独白/街坊英文版 + 标签 + 口型；确认不回落中文
    const multiTest = await page.evaluate(async () => {
      const wait = (ms) => new Promise(r => setTimeout(r, ms));
      window.__play.stopDialogue();
      const out = [];
      for (const [base, kind] of [['mono-d4', 'mono'], ['passer-d5', 'passer'], ['shop-sugar', 'shop']]) {
        window.__play.setVoiceLang('en');
        window.__play.playDialogue(base, { kind, stage: 4 });
        await wait(420);
        const v = window.__play.getVoiceState();
        out.push({ base, kind, clipId: v.clipId, resolvedLang: v.resolvedLang, fallback: !!v.fallback, kindLabel: document.getElementById('dialogue-kind').textContent, mouthOpen: v.mouthOpen, speaker: v.speaker, text: (v.text || '').slice(0, 36) });
      }
      window.__play.setVoiceLang('zh');
      window.__play.stopDialogue();
      return out;
    });
    report.multi = multiTest;
    ck('multi.enNoFallback', multiTest.every(m => m.resolvedLang === 'en' && m.fallback === false && m.clipId.endsWith('-en') && m.mouthOpen > 0.1), JSON.stringify(multiTest.map(m => `${m.clipId}:${m.fallback}:${m.kindLabel}`)));
    ck('multi.kindLabels', multiTest[0].kindLabel.includes('主角独白') && multiTest[1].kindLabel.includes('街坊吆喝') && multiTest[2].kindLabel.includes('店头招呼'), multiTest.map(m => m.kindLabel).join(' / '));

    report.errors = errors;
    ck('errors.zero', errors.length === 0, errors.join(' | ').slice(0, 200));
    await page.screenshot({ path: path.join(out, 'long-voice-settings.png') });
    report.summary = { total: checks.length, pass: checks.filter(c => c.ok).length, fail: checks.filter(c => !c.ok).length };
  } catch (e) {
    report.fatal = String(e && e.stack || e);
    console.error(e);
  } finally {
    fs.writeFileSync(path.join(out, 'long-voice-review.json'), JSON.stringify(report, null, 2));
    await browser.close(); server.close();
  }
  const sum = report.summary || { total: checks.length, pass: checks.filter(c => c.ok).length, fail: checks.filter(c => !c.ok).length };
  console.log('SUMMARY', JSON.stringify(sum));
  process.exit(sum.fail || report.fatal ? 1 : 0);
})();