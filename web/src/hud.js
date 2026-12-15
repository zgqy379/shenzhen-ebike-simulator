// HUD 绑定：只更新变化的文本，避免每帧写 DOM。
export function createHud(batteryStart = 40) {
  const speedEl = document.getElementById('speed');
  const batteryEl = document.getElementById('battery');
  const batteryFill = document.getElementById('battery-fill');
  const distanceEl = document.getElementById('distance');
  const fadeEl = document.getElementById('fade');
  const toastEl = document.getElementById('toast');
  let lastSpeed = -1, lastDist = -1, lastBattery = -1;
  let toastTimer = 0;

  function update(s) {
    const kmh = Math.round(s.speed * 3.6);
    if (kmh !== lastSpeed) { speedEl.textContent = kmh; lastSpeed = kmh; }
    const dist = Math.round(s.distance);
    if (dist !== lastDist) { distanceEl.textContent = dist; lastDist = dist; }
    const b = Math.round(s.battery);
    if (b !== lastBattery) {
      batteryEl.textContent = b;
      batteryFill.style.width = Math.max(4, (b / batteryStart) * 100) + '%';
      batteryFill.style.background = b < 15 ? 'var(--danger)' : 'var(--success)';
      lastBattery = b;
    }
  }

  function toast(msg, ms = 2200) {
    toastEl.textContent = msg;
    toastEl.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { toastEl.hidden = true; }, ms);
  }

  function setFade(on) { fadeEl.classList.toggle('on', on); }

  return { update, toast, setFade };
}
