// 连续 5.6 km 长局自动化验收探针（2026-12-21）
// 验证：① 6 街区完整连续路线（D1 实骑跨过 5 个边界直到 -5580 到家，不重置 z/x、不拼回起点）；
//      ② D2–D6 独立街区场景与地标随街区切换、旧经典层隐藏、车流关闭；
//      ③ 32 段定制多语种语音（非系统 TTS）+ 口型驱动 + 语种切换 + 店铺语音。
const { chromium } = require('playwright-core');
const path = require('path');
const fs = require('fs');
const { REPO_ROOT, startServer } = require('./static-server.cjs');
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
(async () => {
  const out = path.join(REPO_ROOT, '验收', 'M0', 'Web连续长局-20261221', 'probe');
  fs.mkdirSync(out, { recursive: true });
  const { server, port } = await startServer(REPO_ROOT);
  const base = `http://127.0.0.1:${port}/web/play/index.html?seed=20261220&nosw=1&autoq=0`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const page = await browser.newPage({ viewport: { width: 1440, height: 810 } });
  const errors = [];
  page.on('pageerror', e => errors.push(String(e && e.stack || e)));
  page.on('console', m => { if (m.type() === 'error') errors.push('console: ' + m.text()); });
  await page.goto(base, { waitUntil: 'domcontentloaded' });
  try {
    await page.waitForFunction(() => window.__play && window.__play.ready, null, { timeout: 120000 });
  } catch (e) {
    console.log('LOAD FAIL', await page.evaluate(() => document.body.innerText.slice(0, 500)), errors.slice(0, 8));
    await browser.close(); server.close(); process.exit(1);
  }
  const report = { at: new Date().toISOString(), steps: {} };
  await page.evaluate(() => window.__play.startLong());
  await sleep(1500);
  const info0 = await page.evaluate(async () => {
    await window.__play.voiceReady();
    return {
      mode: window.__play.getModeInfo(),
      voice: window.__play.voiceInfo(),
      longWorld: window.__play.longWorldInfo(),
      map: window.__play.routeMapInfo(),
      diag: window.__play.districtNow(),
      stats: window.__play.stats(),
      voiceState: window.__play.getVoiceState()
    };
  });
  report.steps.boot = {
    ready: true,
    leg: info0.mode.leg, totalDistance: info0.mode.totalDistance, continuous: info0.mode.continuous,
    voiceStats: info0.voice.stats,
    longWorldDistricts: info0.longWorld && info0.longWorld.districts.map(d => d.leg + ':' + d.name),
    routeMapVisible: info0.map.visible,
    routeMapLegend: info0.map.legend,
    diag: info0.diag,
    voiceState: { speaking: info0.voiceState.speaking, clipId: info0.voiceState.clipId, mouthOpen: info0.voiceState.mouthOpen, portraitFrames: info0.voiceState.portraitFrames, speaker: info0.voiceState.speaker },
    stats: { calls: info0.stats.calls, tris: info0.stats.tris, autoDegraded: info0.stats.autoDegraded }
  };
  console.log('BOOT', JSON.stringify(report.steps.boot));
  await page.screenshot({ path: path.join(out, 'probe-d1.png') });

  // 里程 / 街区 / 店铺全量档案
  const catalog = await page.evaluate(() => {
    const clips = window.__play.voiceClips();
    return {
      mode: window.__play.getModeInfo(),
      longWorld: window.__play.longWorldInfo(),
      clips: Object.values(clips || {}).map(c => ({ id: c.id, base: c.base, lang: c.lang, kind: c.kind, speaker: c.speaker, text: c.text ? c.text.slice(0, 24) : '' }))
    };
  });
  report.catalog = {
    segments: catalog.mode.segments || null,
    districtCount: catalog.longWorld.districts.length,
    clipCount: catalog.clips.length,
    langs: [...new Set(catalog.clips.map(c => c.lang))],
    speakers: [...new Set(catalog.clips.map(c => c.speaker))],
    kinds: [...new Set(catalog.clips.map(c => c.kind))]
  };
  console.log('CATALOG', JSON.stringify({ segments: report.catalog.segments && report.catalog.segments.length, districtCount: report.catalog.districtCount, clipCount: report.catalog.clipCount, langs: report.catalog.langs, speakers: report.catalog.speakers.length, kinds: report.catalog.kinds }));

  // 各街区地标取景（传送到地标前，套用该段天气气候，播放该段定制对白，截口型/地图/场景）
  const spots = [
    [2, -1300, 'd2', '山姆路口人行天桥'],
    [3, -2262, 'd3', '华强北牌坊与雨棚街'],
    [4, -3168, 'd4', '积水涵洞与高架桥'],
    [5, -3920, 'd5', '沙尾夜市牌坊与烧烤排档'],
    [6, -4760, 'd6', '村口大榕树与握手楼深巷']
  ];
  report.steps.spots = [];
  await page.evaluate(() => { window.__play.stopDialogue(); window.__play.setAutoEvents(false); window.__play.dismissTransient(); });
  for (const [d, z, tag, landmark] of spots) {
    await page.evaluate(({ d, z }) => {
      window.__play.stopDialogue();
      window.__play.teleport(z, -7.1);
      window.__play.previewLongClimate(d);
      window.__play.dismissTransient();
      window.__play.playDialogue('story-d' + d, { lang: 'zh', kind: 'story', stage: d, force: true });
    }, { d, z });
    await sleep(900);
    await page.evaluate(() => window.__play.dismissTransient());
    await page.evaluate(() => window.__play.renderNow());
    await sleep(180);
    const st = await page.evaluate(() => {
      const v = window.__play.getVoiceState();
      const lm = window.__play.routeMapInfo();
      const dn = window.__play.districtNow();
      const stt = window.__play.stats();
      const state = window.__play.getState();
      return {
        dn, longWorldCurrent: window.__play.longWorldInfo().current,
        stats: { calls: stt.calls, tris: stt.tris, fps: Math.round(stt.fps * 10) / 10, autoDegraded: stt.autoDegraded },
        weather: stt.climate || stt.weather,
        map: lm.last && { leg: lm.last.leg, distance: lm.last.distance, progress: +lm.last.progress.toFixed(3), landmark: lm.last.landmark },
        voice: { speaking: v.speaking, clipId: v.clipId, lang: v.lang, resolvedLang: v.resolvedLang, speaker: v.speaker, subtitle: (v.subtitle || '').slice(0, 40), mouthOpen: v.mouthOpen, mouthShape: v.mouthShape, portraitFrames: v.portraitFrames },
        state: { z: +state.z.toFixed(1), leg: state.leg, district: state.district, section: state.section, pushing: state.pushing, distance: Math.round(state.distance) },
        hudTitle: document.getElementById('route-title') ? document.getElementById('route-title').textContent : ''
      };
    });
    st.spot = tag; st.landmark = landmark;
    report.steps.spots.push(st);
    console.log('SPOT', tag, JSON.stringify(st));
    await page.screenshot({ path: path.join(out, `probe-${tag}.png`) });
  }

  // 语种切换 + 店铺语音 + 口型采样（中 → 粤 → 英）
  const langTest = await page.evaluate(async () => {
    const wait = (ms) => new Promise(r => setTimeout(r, ms));
    window.__play.stopDialogue();
    window.__play.setAutoEvents(false);
    window.__play.teleport(-370, -7.1);
    window.__play.dismissTransient();
    await wait(150);
    const res = [];
    for (const lang of ['zh', 'yue', 'en']) {
      window.__play.setVoiceLang(lang);
      window.__play.playDialogue('story-d2', { kind: 'story', stage: 2, force: true });
      await wait(120);
      let maxOpen = 0, frames0 = 0, frames1 = 0, first = null;
      const t0 = performance.now();
      while (performance.now() - t0 < 1100) {
        const v = window.__play.getVoiceState();
        if (!first) { first = { speaking: v.speaking, elapsed: v.elapsed, frames: v.portraitFrames, clip: v.clipId }; frames0 = v.portraitFrames || 0; }
        maxOpen = Math.max(maxOpen, v.mouthOpen || 0);
        frames1 = v.portraitFrames || 0;
        await wait(30);
      }
      const v = window.__play.getVoiceState();
      res.push({ lang, clipId: v.clipId, resolvedLang: v.resolvedLang, fallback: v.fallback, speaker: v.speaker, subtitle: (v.subtitle || '').slice(0, 55), first, maxMouthOpen: +maxOpen.toFixed(2), portraitFramesDelta: frames1 - frames0, frames: frames1 });
    }
    window.__play.stopDialogue();
    window.__play.playDialogue('shop-tea', { kind: 'shop' });
    await wait(500);
    const sv = window.__play.getVoiceState();
    const shopVoice = { clipId: sv.clipId, resolvedLang: sv.resolvedLang, speaker: sv.speaker, subtitle: (sv.subtitle || '').slice(0, 40), mouthOpen: sv.mouthOpen, kind: sv.kind };
    window.__play.stopDialogue();
    window.__play.setVoiceLang('zh');
    return { langTest: res, shopVoice };
  });
  report.steps.langTest = langTest;
  console.log('LANG', JSON.stringify(langTest));

  // 店铺已购记录跨街区保留 + D1→D2 实骑过界（不重置 x/z/店铺记录）
  const shopCross = await page.evaluate(() => {
    window.__play.stopDialogue();
    window.__play.startLong();
    window.__play.setAutoEvents(false);
    window.__play.teleport(-22, -7.1);
    const prompt = window.__play.getHud().shopPromptVisible;
    const ask = window.__play.interact();
    const bought = window.__play.chooseShop(0);
    const afterBuy = window.__play.getState();
    window.__play.teleport(-894.2, -7.1);
    const beforeCross = window.__play.getState();
    window.__play.advanceSim(4, { throttle: 1, brake: 0, steer: 0, autoDismiss: true, render: false });
    const afterCross = window.__play.getState();
    return {
      prompt, ask: ask && { ok: ask.ok, ask: ask.ask, shop: ask.shop && ask.shop.id }, bought: bought && { ok: bought.ok, bought: bought.bought, item: bought.item, cost: bought.cost },
      afterBuy: { shopsVisited: afterBuy.shopsVisited, wallet: afterBuy.wallet, status: afterBuy.status, purchased: afterBuy.purchased },
      beforeCross: { z: +beforeCross.z.toFixed(2), x: +beforeCross.x.toFixed(2), leg: beforeCross.leg },
      afterCross: { z: +afterCross.z.toFixed(2), x: +afterCross.x.toFixed(2), leg: afterCross.leg, district: afterCross.district, shopsVisited: afterCross.shopsVisited, swaps: afterCross.batterySwaps }
    };
  });
  report.steps.shopCross = shopCross;
  console.log('SHOPCROSS', JSON.stringify(shopCross));

  // 完整连续骑行：从起点一路骑到 -5580，不传送、不重置，跨过 5 个边界直到结算
  await page.evaluate(() => {
    window.__play.stopDialogue();
    window.__play.startLong();
    window.__play.setAutoEvents(false);
    window.__play.dismissTransient();
  });
  await sleep(400);
  const legLogBefore = await page.evaluate(() => window.__play.getLegLog().length);
  const run = await page.evaluate(() => {
    const t0 = performance.now();
    window.__play.advanceSim(4200, { throttle: 1, brake: 0, steer: 0, autoDismiss: true, render: false });
    const ms = Math.round(performance.now() - t0);
    const st = window.__play.getState();
    return {
      ms, phase: st.phase, z: +st.z.toFixed(2), x: +st.x.toFixed(2), distance: Math.round(st.distance),
      leg: st.leg, district: st.district, legsCompleted: st.legsCompleted, batterySwaps: st.batterySwaps,
      battery: Math.round(st.battery), status: Math.round(st.status), fines: st.fines, crashes: st.crashes,
      purchased: st.purchased, rideSec: Math.round(st.rideSec), clockSec: Math.round(st.clockSec),
      wishesDone: st.wishesDone, visitedSections: st.visitedSections, shopsVisited: st.shopsVisited,
      legSplits: st.legSplits.map(s => ({ leg: s.leg, distance: s.distance ?? null, duration: s.duration ?? null })),
      mode: window.__play.getModeInfo()
    };
  });
  const legLog = (await page.evaluate(() => window.__play.getLegLog())).slice(legLogBefore);
  report.steps.fullRun = { run, legLog };
  console.log('RUN', JSON.stringify({ phase: run.phase, z: run.z, x: run.x, distance: run.distance, leg: run.leg, legsCompleted: run.legsCompleted, swaps: run.batterySwaps, rideSec: run.rideSec, ms: run.ms, legSplits: run.legSplits.length }));
  console.log('LEGLOG', JSON.stringify(legLog));
  await sleep(1200);
  await page.evaluate(() => window.__play.renderNow());
  await sleep(300);
  const finalHud = await page.evaluate(() => { const h = window.__play.getHud(); return { resultVisible: h.resultVisible, resultEnding: h.resultEnding, routePos: h.routePos, routeDest: h.routeDest, routeZone: h.routeZone }; });
  report.steps.fullRun.finalHud = finalHud;
  console.log('FINAL', JSON.stringify(finalHud));
  await page.screenshot({ path: path.join(out, 'probe-finish.png') });

  report.errors = errors.slice(0, 20);
  // ---------- 断言汇总 ----------
  const checks = [];
  const ck = (name, ok, detail = '') => { checks.push({ name, ok: !!ok, detail }); if (!ok) console.log('FAIL', name, detail); };
  const boot = report.steps.boot;
  ck('boot.ready', boot.ready === true);
  ck('boot.continuous5622', boot.totalDistance === 5622 && boot.continuous === true && boot.leg === 1, `totalDistance=${boot.totalDistance}`);
  ck('voice.32clips', boot.voiceStats.clipCount === 32 && boot.voiceStats.storyClips === 18 && boot.voiceStats.shopClips === 14, JSON.stringify(boot.voiceStats));
  ck('voice.12speakers', boot.voiceStats.distinctSpeakers === 12 && boot.voiceStats.totalDuration > 250, `speakers=${boot.voiceStats.distinctSpeakers}, dur=${boot.voiceStats.totalDuration}`);
  ck('voice.langsKinds', report.catalog.langs.join(',') === 'zh,yue,en' && report.catalog.kinds.includes('story') && report.catalog.kinds.includes('shop') && report.catalog.speakers.length === 12, `${report.catalog.langs} / ${report.catalog.speakers.length}`);
  ck('world.5newDistricts', report.catalog.districtCount === 5 && report.catalog.segments.length === 6, `districts=${report.catalog.districtCount}, segments=${report.catalog.segments.length}`);
  ck('map.visible6nodes', boot.routeMapVisible === true && boot.routeMapLegend.length === 6, JSON.stringify(boot.routeMapLegend));
  const SP = report.steps.spots;
  ck('spots.all6districts', SP.length === 5 && SP.every((s, i) => s.dn.district === i + 2 && s.longWorldCurrent === i + 2 && s.map.leg === i + 2), SP.map(s => s.dn.district).join(','));
  ck('spots.classicHiddenTrafficOff', SP.every(s => s.dn.classicLayer === false && s.dn.sectionsRootVisible === false && s.dn.trafficVisible === false), SP.map(s => s.dn.sectionsRootVisible + '/' + s.dn.trafficVisible).join(','));
  ck('spots.dialoguePerDistrict', SP.every((s, i) => s.voice.clipId === `story-d${i + 2}-zh` && s.voice.speaking && s.voice.portraitFrames > 0 && s.voice.subtitle.length > 5), SP.map(s => s.voice.clipId + ':' + s.voice.portraitFrames).join(','));
  ck('spots.hudTitleFixed', SP.every(s => s.hudTitle === '车公庙 → 白石洲城中村'), SP[0] && SP[0].hudTitle);
  const LT = report.steps.langTest.langTest;
  ck('lang.zhYueEn', LT.length === 3 && LT[0].clipId === 'story-d2-zh' && LT[1].clipId === 'story-d2-yue' && LT[2].clipId === 'story-d2-en' && LT.every(x => !x.fallback && x.resolvedLang === x.lang), LT.map(x => x.clipId).join(','));
  ck('lip.mouthAnimates', LT.every(x => x.maxMouthOpen > 0.3 && x.portraitFramesDelta > 3), LT.map(x => `${x.lang}:open${x.maxMouthOpen}/f${x.portraitFramesDelta}`).join(','));
  ck('lang.shopVoice', report.steps.langTest.shopVoice.clipId === 'shop-tea-zh' && report.steps.langTest.shopVoice.kind === 'shop' && report.steps.langTest.shopVoice.subtitle.length > 3, JSON.stringify(report.steps.langTest.shopVoice));
  const SC = report.steps.shopCross;
  ck('shop.buyThenKeepAcrossBoundary', SC.bought && SC.bought.bought && SC.afterBuy.shopsVisited.includes('sugar') && SC.afterCross.leg === 2 && SC.afterCross.z < -895 && SC.afterCross.z > -905 && Math.abs(SC.afterCross.x - (-7.1)) < 0.02 && SC.afterCross.shopsVisited.includes('sugar'), `z=${SC.afterCross.z}, x=${SC.afterCross.x}, visited=${SC.afterCross.shopsVisited}`);
  const FR = report.steps.fullRun, LL = FR.legLog || [];
  ck('run.finished5622', FR.run.phase === 'finished' && FR.run.distance === 5622 && Math.abs(FR.run.z - (-5580)) < 0.01, `phase=${FR.run.phase}, dist=${FR.run.distance}, z=${FR.run.z}`);
  ck('run.6legs5swaps', FR.run.legsCompleted === 6 && FR.run.leg === 6 && FR.run.district === 6 && FR.run.batterySwaps === 5 && FR.run.legSplits.length === 6, `completed=${FR.run.legsCompleted}, swaps=${FR.run.batterySwaps}, splits=${FR.run.legSplits.length}`);
  const bounds = [-895, -1832, -2769, -3706, -4643];
  ck('run.5continuousBoundaries', LL.length === 5 && LL.every((e, i) => e.leg === i + 2 && e.z <= bounds[i] && e.z >= bounds[i] - 8 && Math.abs(e.x - (-7.15)) < 0.02), LL.map(e => `${e.leg}@${e.z}/x${e.x}`).join(','));
  ck('run.rideTime20to35min', FR.run.rideSec >= 1200 && FR.run.rideSec <= 2100, `rideSec=${FR.run.rideSec} (${(FR.run.rideSec / 60).toFixed(1)} min)`);
  ck('run.cleanEnding', FR.finalHud.resultVisible === true && FR.finalHud.resultEnding === '体面的一天' && FR.run.fines === 0 && FR.run.crashes === 0, JSON.stringify(FR.finalHud));
  ck('errors.zero', report.errors.length === 0, report.errors.join(' | ').slice(0, 200));
  report.checks = checks;
  report.summary = { total: checks.length, pass: checks.filter(c => c.ok).length, fail: checks.filter(c => !c.ok).length };
  fs.writeFileSync(path.join(out, 'probe-report.json'), JSON.stringify(report, null, 2));
  console.log('SUMMARY', JSON.stringify(report.summary));
  checks.forEach(c => console.log(`${c.ok ? '[PASS]' : '[FAIL]'} ${c.name}${c.detail ? ' — ' + c.detail : ''}`));
  await browser.close(); server.close();
  process.exit(report.summary.fail ? 1 : 0);
})().catch(e => { console.error(e); process.exit(1); });