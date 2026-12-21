// 音频客观检验 + 语音层校验（2026-12-21 连续 5.6 km 长局现行口径）
//
//   cd web/checks && node audio-objective.cjs
//
// 在真实浏览器（msedge）内用 decodeAudioData 解码 82 个 Ogg（含 11 类环境/事件/UI/电机音）与 63 段定制多语种角色人声 OGG，独立重算：
//   真峰值、峰值 dBFS、RMS/近似 LUFS、削波比例、低/中/高频段能量、循环首尾接缝相关性、时长；
// 与 manifest 声明的 lufs_i / peak_dbfs 做容差交叉核对；校验 63 段定制语音 = 18 剧情 + 21 店铺（7 店 × 中/粤/英）+ 18 主角独白（6 街区 × 3 语）+ 6 街坊吆喝（2 处 × 3 语），非系统 TTS。
// 产物：验收/M0/回归-<时间>/声音与语音客观检验/audio-objective.json + audio-objective-峰值分布.png（默认独立目录，不覆盖历史证据）
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const { evidenceDir } = require('./evidence.cjs');

const OUT = evidenceDir('声音与语音客观检验');
const JSON_DIR = OUT;
const SHOTS = OUT;
fs.mkdirSync(JSON_DIR, { recursive: true });
fs.mkdirSync(SHOTS, { recursive: true });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const CHANNEL = process.env.PW_CHANNEL || 'msedge';

async function main() {
  const rec = { ranAt: new Date().toISOString(), channel: CHANNEL, viewport: { width: 1440, height: 810 }, checks: [], consoleErrors: [], pageErrors: [], failedResponses: [], screenshots: [], metrics: {} };
  const check = (name, ok, detail) => { rec.checks.push({ name, ok: !!ok, detail: detail === undefined ? null : detail }); console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}${detail !== undefined ? '  ' + JSON.stringify(detail) : ''}`); };
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play`;
  const browser = await chromium.launch({ channel: CHANNEL, headless: true, args: (process.env.SZDQ_BROWSER_ARGS || '').split(',').filter(Boolean) });
  const page = await browser.newPage({ viewport: { width: 1440, height: 810 } });
  page.setDefaultTimeout(60000); page.setDefaultNavigationTimeout(90000);
  page.on('console', m => { if (m.type() === 'error') rec.consoleErrors.push(m.text()); });
  page.on('pageerror', e => rec.pageErrors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) rec.failedResponses.push(`${r.status()} ${r.url()}`); });

  try {
    await page.goto(`${base}/index.html?nosw=1&autoq=0&ao=0`, { waitUntil: 'load', timeout: 120000 });
    await page.waitForFunction(() => window.__play && window.__play.ready === true, null, { timeout: 120000 });

    const result = await page.evaluate(async (base) => {
      const ctx = new AudioContext();
      const analyze = (buf) => {
        const ch = buf.getChannelData(0);
        const n = ch.length;
        const Fs = buf.sampleRate;
        let peak = 0, sum = 0, clip = 0;
        for (let i = 0; i < n; i++) { const v = Math.abs(ch[i]); sum += ch[i] * ch[i]; if (v > peak) peak = v; if (v >= 0.9999) clip++; }
        const rms = Math.sqrt(sum / n);
        const peakDbfs = 20 * Math.log10(peak + 1e-12);
        const rmsDbfs = 20 * Math.log10(rms + 1e-12);
        // 粗分频段：一阶低通 250Hz / 2kHz
        const aL = 2 * Math.PI * 250 / (Fs + 2 * Math.PI * 250);
        const aM = 2 * Math.PI * 2000 / (Fs + 2 * Math.PI * 2000);
        let xl = 0, xm = 0, low = 0, mid = 0, high = 0;
        for (let i = 0; i < n; i++) { const v = ch[i]; xl = (1 - aL) * xl + aL * v; xm = (1 - aM) * xm + aM * v; const l = xl; const m = xm - l; const h = v - xm; low += l * l; mid += m * m; high += h * h; }
        const tot = low + mid + high + 1e-12;
        const bands = { low: +(low / tot).toFixed(3), mid: +(mid / tot).toFixed(3), high: +(high / tot).toFixed(3) };
        // 循环首尾接缝：样本相关性（噪声床相位敏感，仅作参考）+ 首尾电平差（dB，电平连续性主判据）
        const w = Math.max(1, Math.min(Math.floor(0.3 * Fs), Math.floor(n / 4)));
        let head = 0, tail = 0, dot = 0, hn = 0, tn = 0;
        for (let i = 0; i < w; i++) { const a = ch[i], b = ch[n - w + i]; dot += a * b; hn += a * a; tn += b * b; }
        const seam = hn > 0 && tn > 0 ? dot / Math.sqrt(hn * tn) : 0;
        const rmsHead = Math.sqrt(hn / w), rmsTail = Math.sqrt(tn / w);
        const levelGapDb = +(20 * Math.log10((rmsHead + 1e-12) / (rmsTail + 1e-12))).toFixed(2);
        const levelGapAbs = +Math.abs(levelGapDb).toFixed(2);
        // 近似集成 LUFS：0.4s 块 RMS，简单门限
        const blk = Math.max(1, Math.floor(0.4 * Fs));
        const blockPow = [];
        for (let s = 0; s < n; s += blk) { let p = 0; const e = Math.min(n, s + blk); for (let i = s; i < e; i++) p += ch[i] * ch[i]; blockPow.push(p / (e - s)); }
        const gateAbs = Math.pow(10, -70 / 10);
        const kept = blockPow.filter(p => p > gateAbs);
        const meanPow = kept.length ? kept.reduce((a, b) => a + b, 0) / kept.length : 0;
        const lufsI = +(-0.691 + 10 * Math.log10(meanPow + 1e-12)).toFixed(2);
        return { duration: +(n / Fs).toFixed(3), sampleRate: Fs, channels: buf.numberOfChannels, peak: +peak.toFixed(4), peakDbfs: +peakDbfs.toFixed(2), rmsDbfs: +rmsDbfs.toFixed(2), clipRatio: +(clip / n).toFixed(6), bands, seamCorr: +seam.toFixed(3), levelGapDb, levelGapAbs, lufsI };
      };
      async function decodeOne(url) {
        const r = await fetch(url, { cache: 'no-store' });
        if (!r.ok) return { error: 'http ' + r.status };
        const ab = await r.arrayBuffer();
        const buf = await ctx.decodeAudioData(ab.slice(0));
        return analyze(buf);
      }
      const manifest = await (await fetch(base + '/audio/manifest.json', { cache: 'no-store' })).json();
      const audio = [];
      for (const [key, meta] of Object.entries(manifest.files || {})) {
        try { const m = await decodeOne(base + '/audio/' + meta.file); audio.push({ key, category: meta.category || meta.layer || 'other', loop: !!meta.loop, declaredLufs: meta.lufs_i, declaredPeak: meta.peak_dbfs, declaredSeam: meta.loop_seam_ratio, ...m }); }
        catch (e) { audio.push({ key, category: meta.category || 'other', decodeError: String(e && e.message || e) }); }
      }
      // 2026-12-21：语音层已由 8 个系统 SAPI WAV 升级为定制多语种角色人声 OGG（v3 = 63 段，见 assets/voice/voice_manifest.json）。
      const vm = await (await fetch(base + '/assets/voice/voice_manifest.json', { cache: 'no-store' })).json();
      const voiceFiles = (vm.clips || []).map(c => c.file);
      const voice = [];
      for (const f of voiceFiles) {
        try { const m = await decodeOne(base + '/assets/voice/' + f); voice.push({ file: f, ...m }); }
        catch (e) { voice.push({ file: f, decodeError: String(e && e.message || e) }); }
      }
      return { audio, voice, voiceStats: vm.stats || null, voiceSpeakers: vm.speakers || {}, voiceLangs: vm.languages || [], categories: Object.keys(manifest.files || {}).reduce((a, k) => { const c = manifest.files[k].category || 'other'; a[c] = (a[c] || 0) + 1; return a; }, {}) };
    }, base);

    rec.metrics.audio = result.audio;
    rec.metrics.voice = result.voice;
    rec.metrics.categories = result.categories;

    const audioOk = result.audio.filter(x => !x.decodeError);
    const audioFail = result.audio.filter(x => x.decodeError);
    const clipped = audioOk.filter(x => x.clipRatio >= 1e-4 || x.peakDbfs >= -0.1);
    const silent = audioOk.filter(x => x.rmsDbfs < -60);
    const loops = audioOk.filter(x => x.loop);
    const hardSeam = loops.filter(x => x.levelGapAbs > 10);
    const watchSeam = loops.filter(x => x.levelGapAbs > 3 && x.levelGapAbs <= 10);
    const seamReport = loops.map(x => ({ key: x.key, levelGapDb: x.levelGapDb, seamCorr: x.seamCorr, declaredSeam: x.declaredSeam ?? null }));
    const cats = Object.keys(result.categories);
    const cross = audioOk.filter(x => x.declaredPeak != null).map(x => ({ key: x.key, declared: x.declaredPeak, measured: x.peakDbfs, diff: +(x.peakDbfs - x.declaredPeak).toFixed(2) }));
    const crossBad = cross.filter(x => Math.abs(x.diff) > 4);

    check('音频·解码：82 个 Ogg 全部解码成功，失败 0', audioFail.length === 0 && audioOk.length === 82, { decoded: audioOk.length, failed: audioFail.map(x => x.key) });
    check('音频·削波：无硬削波（峰值 < 0.999，削波样本比 < 1e-4）', clipped.length === 0, { worst: audioOk.reduce((m, x) => x.peakDbfs < (m ? m.peakDbfs : 99) ? x : m, null) && { peakDbfs: Math.max(...audioOk.map(x => x.peakDbfs)), clipMax: Math.max(...audioOk.map(x => x.clipRatio)) }, clipped: clipped.map(x => x.key) });
    check('音频·响度：无破损静音片段（RMS > −60 dBFS）', silent.length === 0, { silent: silent.map(x => x.key) });
    check('音频·循环接缝：无断裂级接缝（首尾电平差 ≤10 dB）；3–10 dB 列为待真人耳验观察项（样本相关性对噪声床不适用）',
      hardSeam.length === 0,
      { hardBreak: hardSeam.map(x => ({ key: x.key, levelGapDb: x.levelGapDb })), watch: watchSeam.map(x => ({ key: x.key, levelGapDb: x.levelGapDb, declaredSeam: x.declaredSeam })), seamReport });
    check('音频·分类覆盖：11 个分类各至少 1 个文件', cats.length === 11 && cats.every(c => result.categories[c] >= 1), result.categories);
    check('音频·峰值交叉核对：实测峰值与 manifest 声明差 ≤ 4 dB（Opus 解码容差）', crossBad.length === 0, { checked: cross.length, bad: crossBad });

    const voiceOk = result.voice.filter(x => !x.decodeError);
    const voiceBad = result.voice.filter(x => x.decodeError);
    const voiceShape = voiceOk.filter(x => !(x.channels === 1 && x.duration >= 0.5 && x.duration <= 25 && x.peakDbfs <= -0.3 && x.rmsDbfs > -50));
    const vs = result.voiceStats || {};
    check('语音·资产：63 段定制多语种角色人声 OGG 全部存在且可解码（非系统 TTS）', voiceBad.length === 0 && voiceOk.length === 63 && vs.clipCount === 63, { decoded: voiceOk.length, failed: voiceBad.map(x => x.file), stats: vs, langs: result.voiceLangs });
    check('语音·多语种覆盖：18 剧情 + 21 店铺（7 店 × 中/粤/英）+ 18 主角独白（6 街区 × 3 语）+ 6 街坊吆喝（2 处 × 3 语），14 位说话人',
      vs.storyClips === 18 && vs.shopClips === 21 && vs.monoClips === 18 && vs.passerClips === 6 && vs.distinctSpeakers === 14 && vs.totalDuration > 450,
      { stats: vs, speakerCount: Object.keys(result.voiceSpeakers || {}).length });
    check('语音·形态：单声道、时长 0.5–25 s、无削波（峰值 ≤ −0.3 dBFS）、RMS > −50 dBFS', voiceShape.length === 0, { bad: voiceShape.map(x => ({ file: x.file, channels: x.channels, duration: x.duration, peakDbfs: x.peakDbfs, rmsDbfs: x.rmsDbfs })), voice: voiceOk.map(x => ({ file: x.file, duration: x.duration, peakDbfs: x.peakDbfs, rmsDbfs: x.rmsDbfs })) });

    // 图：峰值 dBFS 分布（音频 + 语音）
    await page.evaluate((rows) => {
      const ok = rows.filter(r => r.peakDbfs != null);
      const bars = ok.map(r => { const h = Math.max(2, Math.round((r.peakDbfs + 24) / 24 * 120)); return `<div class="bar" title="${r.key || r.file} ${r.peakDbfs} dBFS"><div class="fill" style="height:${h}px"></div><div class="lbl">${(r.key || r.file).slice(0, 7)}</div></div>`; }).join('');
      document.body.innerHTML = `<div class="wrap"><h2>音频/语音客观检验 · 峰值 dBFS 分布（${ok.length} 项）</h2><div class="axis">−24 dBFS ─────────── 0 dBFS</div><div class="row">${bars}</div><div class="note">越高越接近削波红线；语音 OGG 为 63 段定制多语种角色人声（非系统 TTS）。</div></div>`;
      const st = document.createElement('style'); st.textContent = `.wrap{font-family:system-ui,sans-serif;color:#111;padding:24px}h2{margin:0 0 12px}.axis{font-size:12px;color:#555;margin-bottom:8px}.row{display:flex;align-items:flex-end;gap:3px;flex-wrap:wrap}.bar{display:flex;flex-direction:column;align-items:center;width:26px}.fill{width:16px;background:#3b82f6}.bar .lbl{font-size:8px;color:#444;margin-top:3px}.note{margin-top:14px;font-size:12px;color:#666}`; document.head.appendChild(st);
    }, result.audio.concat(result.voice));
    await sleep(150);
    await page.screenshot({ path: path.join(SHOTS, 'audio-objective-峰值分布.png') });
    rec.screenshots.push({ file: 'audio-objective-峰值分布.png', label: '音频/语音峰值 dBFS 分布 1440×810' });

    check('稳定性：音频/语音加载全程无控制台错误、页异常、失败请求', rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0,
      { consoleErrors: rec.consoleErrors, pageErrors: rec.pageErrors, failedResponses: rec.failedResponses });
  } catch (e) {
    rec.fatal = String(e && e.stack ? e.stack : e);
    rec.checks.push({ name: 'fatal: 脚本异常', ok: false, detail: rec.fatal });
    console.error('[FATAL]', rec.fatal);
  }

  rec.summary = { total: rec.checks.length, passed: rec.checks.filter(c => c.ok).length, failed: rec.checks.filter(c => !c.ok).length, consoleErrors: rec.consoleErrors.length, pageErrors: rec.pageErrors.length, failedResponses: rec.failedResponses.length };
  fs.writeFileSync(path.join(JSON_DIR, 'audio-objective.json'), JSON.stringify(rec, null, 2));
  console.log('--- 汇总 ---');
  console.log(`音频客观检验 ${rec.summary.passed}/${rec.summary.total} 通过；控制台错误 ${rec.summary.consoleErrors} / 页面异常 ${rec.summary.pageErrors} / 失败请求 ${rec.summary.failedResponses}`);
  await browser.close(); server.close();
  process.exit(rec.summary.failed === 0 && rec.consoleErrors.length === 0 && rec.pageErrors.length === 0 && rec.failedResponses.length === 0 ? 0 : 1);
}
main().catch(e => { console.error(e); process.exit(2); });
