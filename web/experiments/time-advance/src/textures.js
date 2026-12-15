import * as THREE from 'three';

/* ------------------------------------------------------------------ *
 * 街道场景（程序化，零外部美术资产）
 * 目标：一段有纵深感的深圳城中村街道视角 —— 握手楼、空调外机、晾衣杆、
 * 垂直霓虹招牌、路灯、跨街电线、护栏、隔离柱、斑马线。
 * 所有贴图与几何都在运行时生成，本项目自写，无第三方着色器移植。
 * ------------------------------------------------------------------ */

const TAU = Math.PI * 2;

function mulberry32(a) {
  return function () {
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function canvas2d(w, h) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  return [c, c.getContext('2d')];
}

function makeTexture(canvas, srgb, renderer) {
  const t = new THREE.CanvasTexture(canvas);
  if (srgb) t.colorSpace = THREE.SRGBColorSpace;
  if (renderer) t.anisotropy = Math.min(8, renderer.capabilities.getMaxAnisotropy());
  t.needsUpdate = true;
  return t;
}

/* ---------- 立面贴图：瓷砖墙 + 窗格 + 空调机位 + 水渍 ---------- */
function makeFacade(rnd, opts, renderer) {
  const W = 256, H = 512;
  const [c, g] = canvas2d(W, H);
  const [e, eg] = canvas2d(W, H);   // 自发光贴图：夜里亮着的窗
  eg.fillStyle = '#000000'; eg.fillRect(0, 0, W, H);

  const wall = opts.wall;
  g.fillStyle = wall; g.fillRect(0, 0, W, H);

  // 瓷砖网格
  const tile = 16;
  g.strokeStyle = 'rgba(0,0,0,0.10)'; g.lineWidth = 1;
  for (let y = 0; y < H; y += tile) { g.beginPath(); g.moveTo(0, y + .5); g.lineTo(W, y + .5); g.stroke(); }
  for (let x = 0; x < W; x += tile) { g.beginPath(); g.moveTo(x + .5, 0); g.lineTo(x + .5, H); g.stroke(); }

  // 窗格
  const cols = 4, rows = 8;
  const lit = new Set();
  for (let r = 0; r < rows; r++) {
    for (let col = 0; col < cols; col++) {
      const x = 12 + col * 60, y = 18 + r * 62;
      const w = 42, h = 34;
      g.fillStyle = 'rgba(20,24,30,0.92)'; g.fillRect(x, y, w, h);
      g.strokeStyle = 'rgba(255,255,255,0.10)'; g.strokeRect(x + .5, y + .5, w - 1, h - 1);
      // 窗内：随机亮灯（自发光贴图）
      if (rnd() < 0.55) {
        lit.add(r + ':' + col);
        const warm = rnd() < 0.7;
        const c1 = warm ? [255, 196, 120] : [150, 200, 255];
        const a = 0.55 + rnd() * 0.45;
        eg.fillStyle = `rgba(${c1[0]},${c1[1]},${c1[2]},${a})`;
        eg.fillRect(x + 3, y + 3, w - 6, h - 6);
        g.fillStyle = `rgba(${c1[0]},${c1[1]},${c1[2]},0.22)`;
        g.fillRect(x + 3, y + 3, w - 6, h - 6);
      }
      // 窗框分隔
      g.fillStyle = 'rgba(0,0,0,0.35)'; g.fillRect(x + w / 2 - 1, y, 2, h);
      // 防盗栏（城中村特征）
      if (rnd() < 0.4) {
        g.strokeStyle = 'rgba(30,34,40,0.7)'; g.lineWidth = 1;
        for (let i = 1; i < 5; i++) { g.beginPath(); g.moveTo(x + i * w / 5, y); g.lineTo(x + i * w / 5, y + h); g.stroke(); }
      }
    }
  }

  // 空调外机位：墙上浅色方块 + 阴影
  for (let i = 0; i < 14; i++) {
    const x = 6 + Math.floor(rnd() * 4) * 60 + rnd() * 8;
    const y = 24 + Math.floor(rnd() * 8) * 62 + rnd() * 10;
    g.fillStyle = 'rgba(0,0,0,0.28)'; g.fillRect(x + 3, y + 3, 26, 20);
    g.fillStyle = 'rgba(206,210,214,0.92)'; g.fillRect(x, y, 26, 20);
    g.strokeStyle = 'rgba(90,95,100,0.9)'; g.lineWidth = 1;
    g.beginPath(); g.arc(x + 13, y + 10, 7, 0, TAU); g.stroke();
  }

  // 水渍 / 泛潮
  for (let i = 0; i < 26; i++) {
    const x = rnd() * W, y = rnd() * H, r = 8 + rnd() * 40;
    const rg = g.createRadialGradient(x, y, 0, x, y, r);
    rg.addColorStop(0, 'rgba(30,34,36,0.16)'); rg.addColorStop(1, 'rgba(30,34,36,0)');
    g.fillStyle = rg; g.beginPath(); g.arc(x, y, r, 0, TAU); g.fill();
  }
  // 底部返潮（回南天口径）
  const wet = g.createLinearGradient(0, H, 0, H - 120);
  wet.addColorStop(0, 'rgba(40,48,52,0.45)'); wet.addColorStop(1, 'rgba(40,48,52,0)');
  g.fillStyle = wet; g.fillRect(0, H - 120, W, 120);

  return { map: makeTexture(c, true, renderer), emissive: makeTexture(e, true, renderer) };
}

/* ---------- 霓虹招牌贴图 ---------- */
function makeNeonTexture(text, color, vertical) {
  const W = vertical ? 128 : 512, H = vertical ? 512 : 128;
  const [c, g] = canvas2d(W, H);
  g.clearRect(0, 0, W, H);
  g.textAlign = 'center'; g.textBaseline = 'middle';
  g.shadowColor = color; g.shadowBlur = 26;
  g.fillStyle = color;
  const chars = vertical ? text.split('') : [text];
  const fs = vertical ? 84 : 72;
  g.font = `bold ${fs}px "Microsoft YaHei","PingFang SC",sans-serif`;
  if (vertical) chars.forEach((ch, i) => g.fillText(ch, W / 2, 66 + i * 92));
  else g.fillText(text, W / 2, H / 2 + 4);
  g.shadowBlur = 0; g.fillStyle = '#ffffff';
  if (vertical) chars.forEach((ch, i) => g.fillText(ch, W / 2, 66 + i * 92));
  else g.fillText(text, W / 2, H / 2 + 4);
  return c;
}

/* ---------- 本项目自写的霓虹材质（HDR 自发光 + 雾） ---------- */
function makeNeonMaterial(map, hdr, intensity) {
  return new THREE.ShaderMaterial({
    transparent: true, depthWrite: true, fog: true,
    uniforms: THREE.UniformsUtils.merge([
      THREE.UniformsLib.fog,
      { uMap: { value: null }, uColor: { value: new THREE.Vector3(...hdr) }, uIntensity: { value: intensity } },
    ]),
    vertexShader: `
      #include <fog_pars_vertex>
      varying vec2 vUv; uniform vec3 uColor;
      void main(){
        vUv = uv;
        vec4 mvPosition = modelViewMatrix * vec4(position, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }`,
    fragmentShader: `
      #include <fog_pars_fragment>
      uniform sampler2D uMap; uniform vec3 uColor; uniform float uIntensity;
      varying vec2 vUv;
      void main(){
        vec4 t = texture2D(uMap, vUv);
        if (t.a < 0.02) discard;
        gl_FragColor = vec4(t.rgb * uColor * uIntensity, t.a);
        #include <fog_fragment>
      }`,
  });
}

export { mulberry32, canvas2d, makeTexture, makeNeonMaterial, makeFacade, makeNeonTexture };
