// 输入抽象层（需求 5.1）：所有平台统一到 转向 / 油门 / 刹车 / 鸣笛 / 回头看 / 视角切换 / 选择 / 暂停。
export function createInput({ onAnyGesture, canPhotoTab } = {}) {
  const state = {
    throttle: 0, brake: 0, steer: 0,
    left: false, right: false,
    lookBack: false, horn: false
  };
  const virtual = { throttle: 0, brake: 0, steer: 0, left: false, right: false, lookBack: false };
  const keyState = { throttle: false, brake: false, left: false, right: false, lookBack: false };
  const edges = { camera: false, pause: false, mute: false, horn: false, choice: 0, photo: false, interact: false, cinematic: false, capture: false, batterySwap: false };
  const touch = { throttle: false, brake: false, horn: false, steer: 0, joyActive: false };
  let gamepadSteer = 0, gamepadThrottle = 0, gamepadBrake = 0;
  let lastHornDown = false, lastPad = {};

  function gesture() { try { onAnyGesture && onAnyGesture(); } catch (e) {} }

  const keyMap = {
    KeyW: 'throttle', ArrowUp: 'throttle',
    KeyS: 'brake', ArrowDown: 'brake', Space: 'brake',
    KeyA: 'left', ArrowLeft: 'left',
    KeyD: 'right', ArrowRight: 'right',
    KeyQ: 'lookBack'
  };

  window.addEventListener('keydown', (e) => {
    const tag = e.target && e.target.tagName;
    if (tag && /input|textarea|select/i.test(tag)) return;
    // 键盘可达性（2026-12-18）：焦点在按钮/链接上时，Space / Enter / Tab 交还原生行为（激活、走焦点顺序）
    const onControl = !!(e.target && e.target.closest && e.target.closest('button, a, [role="button"]'));
    if (onControl && (e.code === 'Space' || e.code === 'Enter' || e.code === 'Tab')) return;
    gesture();
    const k = keyMap[e.code];
    if (k) { keyState[k] = true; e.preventDefault(); return; }
    if (e.repeat) return;
    if (e.code === 'KeyV') edges.camera = true;
    else if (e.code === 'Escape' || e.code === 'KeyP') { edges.pause = true; e.preventDefault(); }
    else if (e.code === 'KeyM') edges.mute = true;
    else if (e.code === 'KeyF') { edges.horn = true; state.horn = true; }
    else if (e.code === 'Digit1') edges.choice = 1;
    else if (e.code === 'Digit2') edges.choice = 2;
    else if (e.code === 'Digit3') edges.choice = 3;
    else if (e.code === 'KeyE') edges.interact = true;
    else if (e.code === 'KeyB') edges.batterySwap = true;
    else if (e.code === 'KeyC') edges.cinematic = true;
    else if (e.code === 'Enter') edges.capture = true;
    else if (e.code === 'Tab') {
      // Tab=拍照仅在游玩中生效；菜单/暂停/结算界面让 Tab 正常在可聚焦控件间移动
      const allow = typeof canPhotoTab === 'function' ? !!canPhotoTab() : true;
      if (allow) { e.preventDefault(); edges.photo = true; }
    }
  });
  window.addEventListener('keyup', (e) => {
    const onControl = !!(e.target && e.target.closest && e.target.closest('button, a, [role="button"]'));
    if (onControl && (e.code === 'Space' || e.code === 'Enter')) return;
    const k = keyMap[e.code];
    if (k) { keyState[k] = false; e.preventDefault(); }
    if (e.code === 'KeyF') state.horn = false;
  });
  window.addEventListener('blur', () => {
    keyState.throttle = keyState.brake = keyState.left = keyState.right = keyState.lookBack = false;
    touch.throttle = touch.brake = touch.horn = false; touch.joyActive = false; touch.steer = 0;
    state.horn = false;
  });

  // ---------- 触屏 ----------
  const $ = (id) => document.getElementById(id);
  function bindHold(el, on, off) {
    if (!el) return;
    const down = (e) => { e.preventDefault(); gesture(); el.classList.add('down'); on(); try { el.setPointerCapture(e.pointerId); } catch (err) {} };
    const up = (e) => { e.preventDefault(); el.classList.remove('down'); off(); };
    el.addEventListener('pointerdown', down);
    el.addEventListener('pointerup', up);
    el.addEventListener('pointercancel', up);
    el.addEventListener('lostpointercapture', up);
  }
  bindHold($('btn-throttle'), () => { touch.throttle = true; }, () => { touch.throttle = false; });
  bindHold($('btn-brake'), () => { touch.brake = true; }, () => { touch.brake = false; });
  bindHold($('btn-horn'), () => { touch.horn = true; edges.horn = true; state.horn = true; }, () => { touch.horn = false; state.horn = false; });

  const joy = $('joy-zone'), knob = $('joy-knob');
  if (joy && knob) {
    let joyId = null, cx = 0, cy = 0;
    joy.setAttribute('role', 'slider'); joy.setAttribute('tabindex', '0'); joy.setAttribute('aria-label', '转向摇杆'); joy.setAttribute('aria-valuemin', '-1'); joy.setAttribute('aria-valuemax', '1'); joy.setAttribute('aria-valuenow', '0'); joy.setAttribute('aria-valuetext', '居中');
    const joyKey = (e) => {
      const down = e.type === 'keydown';
      if (e.code === 'ArrowLeft' || e.code === 'KeyA') { virtual.left = down; e.preventDefault(); }
      else if (e.code === 'ArrowRight' || e.code === 'KeyD') { virtual.right = down; e.preventDefault(); }
      const v = (virtual.left ? 1 : 0) - (virtual.right ? 1 : 0);
      joy.setAttribute('aria-valuenow', String(v)); joy.setAttribute('aria-valuetext', v > 0 ? '左转' : v < 0 ? '右转' : '居中');
      knob.style.transform = `translate(${v * 34}px, 0px)`;
    };
    joy.addEventListener('keydown', joyKey); joy.addEventListener('keyup', joyKey); joy.addEventListener('blur', () => { virtual.left = false; virtual.right = false; joy.setAttribute('aria-valuenow', '0'); knob.style.transform = 'translate(0,0)'; });
    const setJoy = (e) => {
      const dx = e.clientX - cx, dy = e.clientY - cy;
      const max = 46;
      const nx = Math.max(-1, Math.min(1, dx / max));
      const ny = Math.max(-1, Math.min(1, dy / max));
      touch.steer = -nx; // 向左拖 → 左转（steer 正 = 左）
      knob.style.transform = `translate(${nx * 34}px, ${ny * 22}px)`;
      joy.setAttribute('aria-valuenow', String(Number((-nx).toFixed(2)))); joy.setAttribute('aria-valuetext', -nx > 0.15 ? '左转' : -nx < -0.15 ? '右转' : '居中');
    };
    joy.addEventListener('pointerdown', (e) => {
      e.preventDefault(); gesture();
      const r = joy.getBoundingClientRect();
      cx = r.left + r.width / 2; cy = r.top + r.height / 2; joyId = e.pointerId; touch.joyActive = true;
      try { joy.setPointerCapture(e.pointerId); } catch (err) {}
      setJoy(e);
    });
    joy.addEventListener('pointermove', (e) => { if (e.pointerId === joyId && touch.joyActive) { e.preventDefault(); setJoy(e); } });
    const endJoy = (e) => {
      if (joyId !== null && e.pointerId !== joyId) return;
      joyId = null; touch.joyActive = false; touch.steer = 0; knob.style.transform = 'translate(0,0)'; joy.setAttribute('aria-valuenow', '0'); joy.setAttribute('aria-valuetext', '居中');
    };
    joy.addEventListener('pointerup', endJoy);
    joy.addEventListener('pointercancel', endJoy);
    joy.addEventListener('lostpointercapture', endJoy);
  }

  function pollGamepad() {
    gamepadSteer = 0; gamepadThrottle = 0; gamepadBrake = 0;
    let pad = null;
    try {
      const pads = navigator.getGamepads ? navigator.getGamepads() : [];
      for (const p of pads) if (p && p.connected) { pad = p; break; }
    } catch (e) { pad = null; }
    if (!pad) return;
    const ax = pad.axes[0] || 0;
    gamepadSteer = Math.abs(ax) > 0.14 ? -ax : 0;
    const rt = pad.buttons[7] ? pad.buttons[7].value : 0;
    const lt = pad.buttons[6] ? pad.buttons[6].value : 0;
    gamepadThrottle = rt > 0.08 ? rt : 0;
    gamepadBrake = lt > 0.08 ? lt : 0;
    const pressed = (i) => pad.buttons[i] && pad.buttons[i].pressed;
    const edge = (name, i) => { const now = !!pressed(i); if (now && !lastPad[name]) edges[name === 'x' ? 'horn' : name] = true; lastPad[name] = now; };
    edge('x', 2); edge('camera', 3); edge('pause', 9); edge('mute', 8); edge('interact', 0); edge('cinematic', 1);
  }

  function sample() {
    pollGamepad();
    const steer = Math.max(-1, Math.min(1,
      (keyState.left ? 1 : 0) - (keyState.right ? 1 : 0) + virtual.steer + (virtual.left ? 1 : 0) - (virtual.right ? 1 : 0) + touch.steer + gamepadSteer));
    state.throttle = Math.max(keyState.throttle ? 1 : 0, virtual.throttle, touch.throttle ? 1 : 0, gamepadThrottle);
    state.brake = Math.max(keyState.brake ? 1 : 0, virtual.brake, touch.brake ? 1 : 0, gamepadBrake);
    state.steer = steer;
    state.lookBack = keyState.lookBack || virtual.lookBack;
    state.horn = keyState.horn || touch.horn || state.horn;
    if (state.horn && !lastHornDown) edges.horn = true;
    lastHornDown = state.horn;
    return state;
  }

  return {
    sample, state,
    consume(name) { const v = edges[name]; if (name === 'choice') edges.choice = 0; else edges[name] = false; return v; },
    peek(name) { return edges[name]; },
    setVirtual(obj) { Object.assign(virtual, obj); },
    key(name, on) { if (name in keyState) keyState[name] = !!on; },
    press(name) { edges[name] = true; }
  };
}