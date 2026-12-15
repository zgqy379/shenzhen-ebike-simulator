// 参数面板：只读的「当前生效参数 vs 需求基准值」对照表 + 电机声状态。
// 不是正式 UI 设计稿，是实验台自检工具；按 P 键开关。

import { PARAM_DEFS, describeParam } from './params.js';

export function createPanel(params, audio) {
  const el = document.createElement('div');
  el.id = 'panel';
  el.className = 'glass';
  el.hidden = true;

  const head = document.createElement('div');
  head.className = 'panel-head';
  head.innerHTML = '<span class="panel-title">手感 / 场景实验台参数</span><span class="panel-hint">P 开关</span>';
  el.appendChild(head);

  const table = document.createElement('table');
  table.className = 'panel-table';
  table.innerHTML = '<thead><tr><th>参数</th><th>生效值</th><th>基准值</th><th>状态</th><th>需求出处</th></tr></thead>';
  const tbody = document.createElement('tbody');
  table.appendChild(tbody);
  el.appendChild(table);

  const audioBox = document.createElement('div');
  audioBox.className = 'panel-audio';
  el.appendChild(audioBox);

  const foot = document.createElement('div');
  foot.className = 'panel-foot';
  foot.textContent = 'URL 覆盖示例：?maxSpeed=30&weather=storm&brakeMul=1.4&accelTime=3 · M 静音 · 非法值自动回落基准';
  el.appendChild(foot);

  document.body.appendChild(el);

  const rows = new Map();
  for (const key of Object.keys(PARAM_DEFS)) {
    const d = describeParam(key, params);
    const tr = document.createElement('tr');
    tr.innerHTML = `<td>${d.label}</td><td class="num"></td><td class="num base"></td><td class="state"></td><td class="src"></td>`;
    tbody.appendChild(tr);
    rows.set(key, tr);
  }

  function fmt(v) {
    return typeof v === 'number' ? (Math.round(v * 1000) / 1000).toString() : String(v);
  }

  function update() {
    for (const [key, tr] of rows) {
      const d = describeParam(key, params);
      const cells = tr.children;
      cells[1].textContent = fmt(d.value) + (d.unit ? ' ' + d.unit : '');
      cells[2].textContent = fmt(d.base) + (d.unit ? ' ' + d.unit : '');
      cells[3].textContent = d.state;
      cells[3].className = 'state' + (d.invalid ? ' bad' : (key in params.explicit ? ' over' : (d.value !== d.base ? ' derived' : '')));
      cells[4].textContent = d.src;
    }
    const a = audio.state();
    const status = a.error ? `异常：${a.error}`
      : !a.ready ? '未启动（按任意键 / 点击页面后启动 AudioContext）'
        : a.muted ? '静音（M 切换）'
          : a.playing ? '播放中' : `已就绪但未播放（AudioContext: ${a.contextState}）`;
    audioBox.innerHTML =
      `<b>电机声</b>　${status}<br>` +
      `playbackRate ${a.playbackRate.toFixed(3)}　增益 ${a.gain.toFixed(3)}　主频估算 ${a.freqHz.toFixed(1)} Hz　` +
      `当前 ${a.speedKmh.toFixed(1)} km/h　样本 ${a.sample}`;
  }

  function toggle(force) {
    el.hidden = force === undefined ? !el.hidden : !force;
    if (!el.hidden) update();
    return !el.hidden;
  }

  function visible() { return !el.hidden; }

  update();
  return { el, toggle, update, visible };
}
