import { formatClock, ROUTE, sectionAt, LONG_LEGS, LONG_ROUTE_SEGMENTS } from './sim.js';
import { WEATHER_LABELS } from './config.js';
import { LEGACY_META } from './climate.js';

const $ = (id) => document.getElementById(id);

export function createHud(cfg) {
  const el = {
    hud: $('hud'), loader: $('loader'), loaderText: $('loader-text'),
    start: $('start-screen'), pause: $('pause-screen'), result: $('result-screen'),
    speed: $('speed'), batteryBar: $('battery-bar'), batteryVal: $('battery-val'),
    statusBar: $('status-bar'), statusVal: $('status-val'), wallet: $('wallet'),
    clock: $('clock'), weatherName: $('weather-name'), routeFill: $('route-fill'),
    routePos: $('route-pos'), routeDest: $('route-dest'), routeZone: $('route-zone'), routeChapterPrefix: $('route-chapter-prefix'), routeHint: $('route-hint'), routeTitle: $('route-title'), pushBadge: $('push-badge'), eco: $('eco-badge'),
    banner: $('event-banner'), evCat: $('event-cat'), evName: $('event-name'), evTimer: $('event-timer'),
    evTitle: $('event-title'), evDesc: $('event-desc'), evChoices: $('event-choices'), evMicroFeedback: $('event-micro-feedback'),
    toast: $('toast'), flash: $('flash'),
    resultKicker: $('result-kicker'), resultEnding: $('result-ending'), resultSub: $('result-sub'),
    resultStats: $('result-stats'), resultChronicle: $('result-chronicle'),
    btnMute: $('btn-mute'), btnMute2: $('btn-mute2'), btnQuality: $('btn-quality'),
    btnCam: $('btn-cam'), btnMusic: $('btn-music'),
    shopPrompt: $('shop-prompt'), photoUI: $('photo-ui'), photoCount: $('photo-count'),
    saveCode: $('save-code'), saveInput: $('save-code-input'), btnCopyCode: $('btn-copy-code'),
    btnImportCode: $('btn-import-code'), resultChronicleAll: $('result-chronicle-all'),
    clockDay: $('clock-day'), startKicker: $('start-kicker'), startLead: $('start-lead'),
    ruleWarn: $('rule-warn'), loaderRetry: $('loader-retry'), pauseStats: $('pause-stats'),
    shopScreen: $('shop-screen'), shopName: $('shop-name'), shopDesc: $('shop-desc'), shopChoices: $('shop-choices'), btnShopCancel: $('btn-shop-cancel'), shopMarks: $('shop-marks'),
    chapterCard: $('chapter-card'), chapterKicker: $('chapter-kicker'), chapterTitle: $('chapter-title'), chapterSub: $('chapter-sub'), chapterMeta: $('chapter-meta'), chapterWish: $('chapter-wish'), btnStartLong: $('btn-start-long')
  };
  let cfgRef = cfg || { events: {} };
  let toastTimer = 0;
  let flashTimer = 0;
  let chapterTimer = 0;
  const handlers = {};

  function on(name, fn) { handlers[name] = fn; }
  function fire(name, ...a) { if (handlers[name]) handlers[name](...a); }

  el.routeDest.textContent = `${Math.round(ROUTE.length)} m`;

  // 开始界面：经典场景 chips（兼容旧入口，点击后走 legacy 规则）
  document.querySelectorAll('#weather-choice [data-weather]').forEach(b => b.addEventListener('click', () => {
    fire('weather', b.dataset.weather);
  }));
  document.querySelectorAll('#pause-weather [data-weather]').forEach(b => b.addEventListener('click', () => fire('weather', b.dataset.weather)));
  // 开始/暂停界面：季节 × 时段 × 天气组合 chips（fire('climate', { season|time|condition })）
  for (const [sel, key] of [['#season-choice [data-season]', 'season'], ['#pause-season [data-season]', 'season'], ['#time-choice [data-time]', 'time'], ['#pause-time [data-time]', 'time'], ['#condition-choice [data-condition]', 'condition'], ['#pause-condition [data-condition]', 'condition']]) {
    document.querySelectorAll(sel).forEach(b => b.addEventListener('click', () => fire('climate', { [key]: b.dataset[key] })));
  }
  $('btn-start').addEventListener('click', () => fire('start'));
  if (el.btnStartLong) el.btnStartLong.addEventListener('click', () => fire('startLong'));
  $('btn-pause').addEventListener('click', () => fire('pause'));
  $('btn-resume').addEventListener('click', () => fire('resume'));
  $('btn-restart-pause').addEventListener('click', () => fire('restart'));
  $('btn-again').addEventListener('click', () => fire('restart'));
  $('btn-result-menu').addEventListener('click', () => fire('menu'));
  el.btnMute.addEventListener('click', () => fire('mute'));
  el.btnMute2.addEventListener('click', () => fire('mute'));
  el.btnQuality.addEventListener('click', () => fire('quality'));
  el.btnCam.addEventListener('click', () => fire('camera'));
  el.btnMusic.addEventListener('click', () => fire('music'));
  el.shopPrompt.addEventListener('click', () => fire('interact'));
  el.btnCopyCode.addEventListener('click', () => fire('copyCode'));
  el.btnImportCode.addEventListener('click', () => fire('importCode', (el.saveInput.value || '').trim()));
  el.saveInput.addEventListener('keydown', (e) => { if (e.key === 'Enter') fire('importCode', (el.saveInput.value || '').trim()); });
  /* aria-pressed 初始同步（迭代 2 / M-R-03） */
  document.querySelectorAll('.chip').forEach(c => { if (!c.hasAttribute('aria-pressed')) c.setAttribute('aria-pressed', String(c.classList.contains('active'))); });
  if (el.loaderRetry) el.loaderRetry.addEventListener('click', () => location.reload());
  if (el.btnShopCancel) el.btnShopCancel.addEventListener('click', () => fire('shopCancel'));

  return {
    el, on, fire,
    setConfig(c) { if (c) cfgRef = c; },
    setLoaderText(t) { if (el.loaderText) el.loaderText.textContent = t; },
    hideLoader() { if (el.loader) { el.loader.classList.add('hidden'); setTimeout(() => { el.loader.style.display = 'none'; }, 700); } },
    fail(msg) { if (el.loaderText) el.loaderText.textContent = msg; if (el.loader) el.loader.classList.add('error'); },
    showStart() {
      el.start.classList.remove('hidden'); el.hud.classList.add('hidden'); el.pause.classList.add('hidden'); el.result.classList.add('hidden');
      document.body.classList.remove('keys-faded');
      this.hideShop(); this.hideEvent(); this.setShopPrompt(null); this.setRuleWarn(''); this.hideChapter();
      setTimeout(() => { try { $('btn-start') && $('btn-start').focus({ preventScroll: true }); } catch (e) {} }, 60);
    },
    showPlaying() { el.start.classList.add('hidden'); el.pause.classList.add('hidden'); el.result.classList.add('hidden'); el.hud.classList.remove('hidden'); this.setRuleWarn(''); this.hideShop(); document.body.classList.remove('keys-faded'); },
    showChapter(chapter, leg, total) {
      if (!el.chapterCard || !chapter) return;
      if (el.chapterKicker) el.chapterKicker.textContent = `全程线 · 第 ${leg} / ${total} 段`;
      if (el.chapterTitle) el.chapterTitle.textContent = chapter.title || `第 ${leg} 段`;
      if (el.chapterSub) el.chapterSub.textContent = chapter.sub || '';
      if (el.chapterMeta) el.chapterMeta.textContent = `${chapter.weatherLabel || ''} · ${chapter.tag || ''}`.replace(/^ · | · $/g, '');
      // 归人六愿：每段章节卡带上本段顺路心愿（可选，不做也能到站）
      if (el.chapterWish) el.chapterWish.textContent = chapter.wish ? `本段心愿 · ${chapter.wish.title}｜${chapter.wish.hint}` : '';
      // 先收起再显示并强制回流：即使上一段的章节卡还没自动淡出，也能重新播放淡入动画
      el.chapterCard.classList.add('hidden');
      void el.chapterCard.offsetWidth;
      el.chapterCard.classList.remove('hidden');
      clearTimeout(chapterTimer);
      chapterTimer = setTimeout(() => this.hideChapter(), 6200);
    },
    hideChapter() { clearTimeout(chapterTimer); if (el.chapterCard) el.chapterCard.classList.add('hidden'); },
    showPause(b, st) {
      if (b) {
        this.setRuleWarn(''); this.hideShop();
        if (el.pauseStats && st) {
          const t = `用时 ${String(Math.floor((st.rideSec || 0) / 60)).padStart(2, '0')}:${String(Math.floor((st.rideSec || 0) % 60)).padStart(2, '0')}`;
          if (st.long) {
            const wish = LONG_LEGS[Math.max(0, Math.min(LONG_LEGS.length - 1, (st.leg || 1) - 1))].wish;
            const doneN = (st.wishesDone || []).length;
            el.pauseStats.textContent = `第 ${st.leg} / ${st.totalLegs} 段 · 进度 ${Math.round(st.distance)} / ${Math.round(st.totalDistance || ROUTE.length)} m · 电量 ${Math.round(st.battery)}% · 心态 ${Math.round(st.status)} · ${t} · 已化解 ${st.eventsResolved} 个事件 · 本段心愿：${wish.title}（${wish.hint}） · 已达成 ${doneN} / ${LONG_LEGS.length}`;
          } else {
            el.pauseStats.textContent = `进度 ${Math.round(st.distance)} / 800 m · 电量 ${Math.round(st.battery)}% · 心态 ${Math.round(st.status)} · ${t} · 已化解 ${st.eventsResolved} 个事件`;
          }
        }
      }
      el.pause.classList.toggle('hidden', !b);
    },
    showResult(ending, st, best, extra = {}) {
      el.result.classList.remove('hidden');
      el.hud.classList.add('hidden');
      document.body.classList.remove('keys-faded');
      this.hideShop(); this.hideEvent(); this.setShopPrompt(null); this.setRuleWarn(''); this.hideChapter();
      el.resultKicker.textContent = `${formatClock(st.clockSec)} · 白石洲城中村${st.long ? ` · 全程线 ${st.legsCompleted || st.totalLegs} / ${st.totalLegs} 段` : ''}`;
      el.resultEnding.textContent = ending.title;
      el.resultSub.textContent = ending.sub;
      const stats = [
        ['到家时间', formatClock(st.clockSec)],
        ['骑行里程', `${Math.round(st.distance)} m`],
        ['剩余电量', `${st.battery.toFixed(1)}%`],
        ['心态', String(Math.round(st.status))],
        ['钱包', st.wallet < 0 ? `-¥ ${-st.wallet}（欠费）` : `¥ ${st.wallet}`],
        ['被罚次数', `${st.fines} 次`],
        ['化解事件', `${st.eventsResolved} 个`],
        ['沿路消费', `${st.purchased || 0} 次`]
      ];
      if (st.long) {
        stats.splice(2, 0, ['全程段数', `${st.legsCompleted || st.totalLegs} / ${st.totalLegs} 段`]);
        stats.splice(3, 0, ['中途换电', `${st.batterySwaps || 0} 次`]);
        stats.splice(4, 0, ['顺路心愿', `${(st.wishesDone || []).length} / ${LONG_LEGS.length}`]);
        // 归人六愿 · 剧情收尾（按达成数给一句收束，接在结局副文案后）
        const wn = (st.wishesDone || []).length;
        const tail = wn >= LONG_LEGS.length ? '六件小事都有了着落。推开门，屋里的灯还亮着。' : wn >= 3 ? '几件小事有了着落，剩下的留给下一段夜路。' : '这趟路只顾着赶，下次不妨在街边停一停。';
        if (el.resultSub) el.resultSub.textContent = `${ending.sub} ${tail}`;
      }
      el.resultStats.innerHTML = stats.map(([k, v]) => `<div class="result-stat"><div class="k">${k}</div><div class="v">${v}</div></div>`).join('');
      const parts = [];
      if (st.chronicle.length) parts.push(`本局见闻：${st.chronicle.join('、')}`);
      if (st.long) {
        const wl = (st.legWishes || []).map(w => `${w.title}${w.done ? '✓' : '·未成'}`);
        if (wl.length) parts.push(`归人六愿 ${(st.wishesDone || []).length} / ${LONG_LEGS.length}：${wl.join('、')}`);
      }
      const seen = Array.isArray(st.eventsSeen) ? st.eventsSeen.length : (st.eventsResolved || 0);
      const totalEv = st.eventTotal || 58;
      const ends = (extra.endings || []);
      parts.push(`事件进度 ${seen} / ${totalEv} · 结局解锁 ${ends.length} / 7${extra.newEnding ? `（本局新解锁：${extra.newEnding}）` : ''}`);
      if (best && st.long) parts.push(`本地最佳：${best.bestEnding || '—'} · 长局最快到家 ${best.longBestTime || '—'} · 全程 ${best.longRuns || 0} 局`);
      else if (best) parts.push(`本地最佳：${best.bestEnding || '—'} · 最快到家 ${best.bestTime || '—'} · 共 ${best.runs || 0} 局`);
      el.resultChronicle.textContent = parts.join('　|　');
      const all = extra.allChronicle || [];
      if (el.resultChronicleAll) el.resultChronicleAll.textContent = `见闻录（跨局保存 ${all.length} 条）：${all.length ? all.join('、') : '尚未解锁'}`;
      if (el.saveCode) el.saveCode.textContent = extra.saveCode || '—';
    },
    setSaveCode(code) { if (el.saveCode) el.saveCode.textContent = code || '—'; },
    // 规则预警条（超速 / 逆行 / 驶入机动车道）：空字符串表示隐藏
    setRuleWarn(text, kind = 'warn') {
      if (!el.ruleWarn) return;
      if (!text) { el.ruleWarn.classList.add('hidden'); el.ruleWarn.textContent = ''; el.ruleWarn.dataset.kind = ''; return; }
      if (el.ruleWarn.textContent !== text) el.ruleWarn.textContent = text;
      el.ruleWarn.dataset.kind = kind;
      el.ruleWarn.classList.remove('hidden');
    },
    setShopPrompt(spot, pos) {
      if (!el.shopPrompt) return;
      if (!spot) { el.shopPrompt.classList.add('hidden'); return; }
      el.shopPrompt.classList.remove('hidden');
      const isTouchP = document.body.classList.contains('touch');
      const cacheKey = spot.id + (isTouchP ? '|t' : '|k');
      if (el.shopPrompt.dataset.spot !== cacheKey) {
        el.shopPrompt.dataset.spot = cacheKey;
        el.shopPrompt.innerHTML = `<kbd>${isTouchP ? '点' : 'E'}</kbd><span>进店看看 ${spot.name} · ${spot.item} ¥${spot.cost} 起（心态 +${spot.status}）</span>`;
      }
      if (pos) {
        // 迭代 4：气泡锚定门头（bottom 由箭头指向投影点，不再贴在路中央/车尾）
        el.shopPrompt.style.left = pos.x + 'px'; el.shopPrompt.style.top = pos.y + 'px'; el.shopPrompt.style.bottom = 'auto';
        el.shopPrompt.style.transform = 'translate(-50%, calc(-100% - 12px))';
        el.shopPrompt.dataset.rawX = String(pos.rawX ?? Math.round(pos.x));
        el.shopPrompt.dataset.rawY = String(pos.rawY ?? Math.round(pos.y));
        el.shopPrompt.dataset.clamped = String(!!pos.clamped);
        el.shopPrompt.dataset.spot = el.shopPrompt.dataset.spot || '';
      }
    },
    setShopMarks(list) {
      const box = el.shopMarks; if (!box) return;
      const html = (list || []).map(m => `<div class="shop-mark" style="left:${m.x}px;top:${m.y}px">已购 · ${m.name}</div>`).join('');
      if (box.dataset.html !== html) { box.dataset.html = html; box.innerHTML = html; }
    },
    showShop(choice) {
      if (!el.shopScreen || !choice || !choice.shop) return;
      const shopBatteryNow = arguments.length > 1 && typeof arguments[1] === 'number' ? arguments[1] : 0;
      const s = choice.shop;
      el.shopName.textContent = s.name;
      const isTouchS = document.body.classList.contains('touch');
      el.shopDesc.textContent = isTouchS
        ? `${choice.options.length - 1} 种可选 · 可买吃食也可在下方换电柜付费换电（¥8 回满，点下方换电按钮）。停车慢慢选。`
        : `${choice.options.length - 1} 种可选 · 可买吃食也可在下方换电柜付费换电（¥8 回满，按 B 键）。停车慢慢选。`;
      el.shopChoices.innerHTML = choice.options.map((o, i) => `<button class="shop-choice" data-shop-choice="${i}"><span><strong>${o.label}</strong><small>${o.desc}</small></span><b>${o.cost ? '¥' + o.cost : '不买'}</b></button>`).join('');
      el.shopChoices.querySelectorAll('[data-shop-choice]').forEach(b => b.addEventListener('click', () => fire('shopChoose', Number(b.dataset.shopChoice))));
      // 店铺换电柜按钮放在 #shop-choices 容器外，避免改变商品选项数量选择器；支持键盘 B 键或点击
      if (el.shopScreen && !el.shopScreen.querySelector('#btn-shop-swap')) {
        const sb = document.createElement('button');
        sb.id = 'btn-shop-swap';
        sb.type = 'button';
        sb.className = 'shop-swap-btn';
        sb.style.cssText = 'margin-top:8px;width:100%;min-height:44px;cursor:pointer;border-radius:8px;border:1px solid rgba(255,176,32,0.5);background:rgba(255,176,32,0.14);color:#FFD479;font-size:13px;font-weight:600;';
        sb.addEventListener('click', () => fire('shopSwap'));
        el.shopChoices.insertAdjacentElement('afterend', sb);
      }
      const sbEl = el.shopScreen ? el.shopScreen.querySelector('#btn-shop-swap') : null;
      if (sbEl) sbEl.textContent = document.body.classList.contains('touch')
        ? `换电柜换电（点这里回满 100% · ¥8） · 当前电量 ${Math.round(shopBatteryNow)}%`
        : `换电柜换电（回满 100% · ¥8 · 按 B 键） · 当前电量 ${Math.round(shopBatteryNow)}%`;
      const wasHidden = el.shopScreen.classList.contains('hidden');
      el.shopScreen.classList.remove('hidden');
      if (wasHidden) { try { const f = el.shopChoices.querySelector('button'); if (f) f.focus({ preventScroll: true }); } catch (e) {} }
    },
    hideShop() { if (el.shopScreen) el.shopScreen.classList.add('hidden'); },
    setPhotoUI(on, count = 0) {
      if (el.photoUI) el.photoUI.classList.toggle('hidden', !on);
      if (el.photoCount) el.photoCount.textContent = on ? `拍照模式 · ${count} 张` : '拍照模式';
    },
    setMusicUI(on) { if (el.btnMusic) el.btnMusic.textContent = on ? '配乐：开' : '配乐：关'; },
    setWeatherUI(key) {
      // 旧接口兼容：经典场景 → 同步映射到季节/时段/天气 chip 高亮
      const meta = LEGACY_META[key] || { season: 'summer', time: 'night', weather: 'storm', label: WEATHER_LABELS[key] || key, seasonLabel: '夏', timeLabel: '入夜', weatherLabel: '暴雨' };
      this.setClimateUI(meta, key);
    },
    setClimateUI(meta, legacyKey = null) {
      if (!meta) return;
      if (el.weatherName) el.weatherName.textContent = meta.label || '';
      if (el.clockDay) el.clockDay.textContent = `${meta.seasonLabel || ''} · ${meta.timeLabel || ''} · 下班`;
      if (el.startKicker) el.startKicker.textContent = `深圳 · ${meta.seasonLabel || ''} · ${meta.timeLabel || ''} · ${meta.weatherLabel || ''} · 下班路`;
      const setP = (sel, fn) => document.querySelectorAll(sel).forEach(b => { const on = fn(b); b.classList.toggle('active', on); b.setAttribute('aria-pressed', String(on)); });
      setP('#season-choice [data-season], #pause-season [data-season]', b => b.dataset.season === meta.season);
      setP('#time-choice [data-time], #pause-time [data-time]', b => b.dataset.time === meta.time);
      setP('#condition-choice [data-condition], #pause-condition [data-condition]', b => b.dataset.condition === meta.weather);
      setP('#weather-choice [data-weather], #pause-weather [data-weather]', b => !!legacyKey && b.dataset.weather === legacyKey);
    },
    setMuteUI(muted) {
      if (el.btnMute) el.btnMute.textContent = muted ? '静音' : '声音';
      if (el.btnMute2) el.btnMute2.textContent = muted ? '声音：关' : '声音：开';
    },
    setQualityUI(aoOn) { if (el.btnQuality) el.btnQuality.textContent = aoOn ? '画质：高（GTAO 开）' : '画质：标准（GTAO 关）'; },
    setCamUI(label) { if (el.btnCam) el.btnCam.title = `切换视角 (V) · 当前：${label}`; },

    update(st, weatherRule) {
      el.speed.textContent = String(Math.round(st.speed * 3.6));
      const bat = Math.max(0, Math.min(100, st.battery));
      el.batteryBar.style.width = `${bat}%`;
      el.batteryVal.textContent = `${Math.round(bat)}%`;
      const sta = Math.max(0, Math.min(100, st.status));
      el.statusBar.style.width = `${sta}%`;
      el.statusVal.textContent = String(Math.round(sta));
      // W-11：罚款可把钱包扣为负；负数时明确写成「-¥ 152 · 欠费」（警示色 + title 说明口径），不再只显示裸负号
      if (st.wallet < 0) {
        el.wallet.textContent = `-¥ ${-st.wallet} · 欠费`;
        el.wallet.title = `罚款超出余额，已欠费 ¥${-st.wallet}（到终点时按「钱包见底」结算）`;
      } else {
        el.wallet.textContent = `¥ ${st.wallet}`;
        if (el.wallet.title) el.wallet.removeAttribute('title');
      }
      el.wallet.classList.toggle('debt', st.wallet < 0);
      el.clock.textContent = formatClock(st.clockSec);
      el.eco.classList.toggle('on', !!st.eco);
      const totalDist = Math.max(1, st.totalDistance || ROUTE.length);
      const pct = Math.max(0, Math.min(100, (st.distance / totalDist) * 100));
      el.routeFill.style.width = `${pct}%`;
      el.routePos.textContent = st.long ? `${(st.distance / 1000).toFixed(2)} km` : `${Math.round(st.distance)} m`;
      if (el.routeDest) {
        const destText = st.long ? `距白石洲 ${(Math.max(0, totalDist - st.distance) / 1000).toFixed(2)} km` : `${Math.round(totalDist)} m`;
        if (el.routeDest.textContent !== destText) el.routeDest.textContent = destText;
      }
      const sec = sectionAt(st.z, st.long);
      const legIdx = Math.max(0, Math.min((LONG_ROUTE_SEGMENTS || []).length - 1, (st.leg || 1) - 1));
      const seg = LONG_ROUTE_SEGMENTS && LONG_ROUTE_SEGMENTS[legIdx];
      if (el.routeChapterPrefix) el.routeChapterPrefix.textContent = st.long ? `第 ${st.leg}/${st.totalLegs || 6} 段` : '第一章 · 下班回家';
      if (el.routeZone) el.routeZone.textContent = st.long ? `${sec.id} ${sec.name}` : `${sec.id} ${sec.name}`;
      if (el.routeTitle) {
        const segName = seg && seg.segName ? seg.segName.replace(/\s*·\s*/g, ' · ') : (sec.name || '下班回家');
        el.routeTitle.textContent = st.long ? segName : '科苑路 → 白石洲城中村';
      }
      if (el.routeHint) el.routeHint.textContent = sec.hint || '';
      if (el.pushBadge) el.pushBadge.classList.toggle('on', !!st.pushing);
      if (weatherRule && weatherRule.combo) {
        if (el.weatherName) el.weatherName.textContent = weatherRule.label || '';
      } else {
        const wl = WEATHER_LABELS[st.weather] || '';
        if (el.weatherName) el.weatherName.textContent = `${wl}${weatherRule && weatherRule.short && wl !== weatherRule.short ? ' · ' + weatherRule.short : ''}`;
      }
    },

    setEventMode(mode) {
      if (!el.banner) return;
      if (mode !== el.banner.dataset.mode) el.banner.dataset.mode = mode;
    },
    renderActiveEvent(active, beat) {
      if (!el.banner) return;
      el.banner.classList.remove('hidden');
      el.banner.dataset.micro = '0';
      el.banner.dataset.bannerKey = '';
      if (el.evMicroFeedback) { el.evMicroFeedback.hidden = true; el.evMicroFeedback.textContent = ''; }
      const d = active.doc || {};
      el.banner.dataset.cat = d.category || 'rule';
      el.evCat.textContent = d.categoryLabel || ({ rule: '规则类', traffic: '交通类', weather: '天气类', people: '人物类', accident: '意外类', scenery: '风景类' }[d.category] || '事件');
      el.evName.textContent = ''; // 事件编号不对外露（UI-17）
      el.evTitle.textContent = d.name || active.id;
      el.evDesc.textContent = (d.feedback && d.feedback.subtitle) || (d.trigger && d.trigger.conditions && d.trigger.conditions[0]) || d.name || '';
      el.evTimer.textContent = `${Math.max(0, active.timer).toFixed(1)}s`;
      if (el.banner.dataset.eventId !== active.id || el.evChoices.querySelector('.ev-micro')) {
        el.banner.dataset.eventId = active.id;
        el.evChoices.innerHTML = active.choices.map((c, i) =>
          `<button class="ev-choice" data-choice="${i}"><kbd>${i + 1}</kbd><span class="ev-body"><span class="ev-label">${c.label}</span><small>${c.consequence || ''}</small></span></button>`).join('');
        el.evChoices.querySelectorAll('[data-choice]').forEach(b => b.addEventListener('click', () => fire('choose', Number(b.dataset.choice))));
      }
    },
    renderBannerEvent(banner, beat) {
      if (!el.banner) return;
      el.banner.classList.remove('hidden');
      const d = (cfgRef.events && cfgRef.events[banner.id]) || {};
      el.banner.dataset.cat = d.category || banner.category || 'info';
      el.evCat.textContent = d.categoryLabel || ({ traffic: '交通类', rule: '规则类', weather: '天气类', people: '人物类', scenery: '风景类', accident: '意外类' }[d.category] || '见闻');
      el.evName.textContent = '';
      el.evTitle.textContent = d.name || banner.title || banner.id;
      el.evDesc.textContent = banner.desc || d.feedback && d.feedback.subtitle || '';
      el.evTimer.textContent = `${Math.max(0, banner.timer).toFixed(1)}s`;
      const mrs = Array.isArray(banner.microResponses) ? banner.microResponses : [];
      const bKey = `${banner.id}#${banner.uid || 0}#${mrs.length}`;
      el.banner.dataset.micro = mrs.length > 0 ? '1' : '0';
      if (el.banner.dataset.bannerKey !== bKey) {
        el.banner.dataset.bannerKey = bKey;
        el.banner.dataset.eventId = banner.id;
        el.evChoices.innerHTML = '';
        for (let i = 0; i < mrs.length; i++) {
          const b = document.createElement('button');
          b.type = 'button';
          b.className = 'ev-micro';
          b.dataset.microIdx = String(i);
          b.setAttribute('aria-label', `微应对：${mrs[i].action}（不影响事件结果）`);
          const kbd = document.createElement('kbd');
          kbd.textContent = String(i + 1);
          const span = document.createElement('span');
          span.textContent = mrs[i].action;
          b.appendChild(kbd);
          b.appendChild(span);
          b.addEventListener('click', () => { b.blur(); fire('micro', i); });
          el.evChoices.appendChild(b);
        }
      }
      const used = banner.usedMicroIds || [];
      el.evChoices.querySelectorAll('.ev-micro').forEach((b, i) => {
        if (mrs[i]) b.classList.toggle('used', used.includes(mrs[i].id));
      });
      if (el.evMicroFeedback) {
        const show = mrs.length > 0;
        el.evMicroFeedback.hidden = !show;
        if (show) el.evMicroFeedback.textContent = banner.microFeedback
          ? `回应：${banner.microFeedback}`
          : (document.body.classList.contains('touch') ? '点击上方按钮回应 · 不改事件结果' : `微应对（按 1–${mrs.length} 或点击，不改事件结果）`);
      }
    },
    hideEvent() {
      if (!el.banner) return;
      el.banner.classList.add('hidden');
      el.banner.dataset.eventId = '';
      el.banner.dataset.bannerKey = '';
      el.banner.dataset.micro = '0';
      el.evChoices.innerHTML = '';
      if (el.evMicroFeedback) { el.evMicroFeedback.hidden = true; el.evMicroFeedback.textContent = ''; }
    },

    toast(text, kind = 'info', ms = 2600) {
      if (!el.toast || !text) return;
      el.toast.textContent = text;
      el.toast.className = `show ${kind}`;
      clearTimeout(toastTimer);
      toastTimer = setTimeout(() => { el.toast.className = ''; }, ms);
    },
    flash(kind = 'rain') {
      if (!el.flash) return;
      el.flash.style.background = kind === 'lightning'
        ? 'radial-gradient(ellipse at 50% 30%, rgba(232,244,255,.94), rgba(160,200,255,.55) 45%, rgba(80,120,220,.2) 75%, transparent 100%)'
        : kind === 'golden'
        ? 'radial-gradient(ellipse at 50% 40%, rgba(255,196,110,.45), rgba(255,140,60,.18) 60%, transparent 85%)'
        : kind === 'splash' ? 'radial-gradient(ellipse at 50% 70%, rgba(190,225,255,.55), rgba(120,170,230,.25) 55%, transparent 80%)'
          : kind === 'crash' ? 'radial-gradient(ellipse at center, rgba(255,90,90,.35), rgba(120,20,20,.25) 65%, transparent 90%)'
            : 'radial-gradient(ellipse at center, rgba(255,255,255,0) 40%, rgba(120,180,255,.35))';
      el.flash.classList.add('on');
      clearTimeout(flashTimer);
      flashTimer = setTimeout(() => el.flash.classList.remove('on'), kind === 'lightning' ? 220 : 140);
    }
  };
}