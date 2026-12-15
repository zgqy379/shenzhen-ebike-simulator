import * as THREE from 'three';
import { mulberry32 } from './textures.js';

/* ------------------------------------------------------------------ *
 * 天气层：雨丝（GPU 实例化）、地面溅水、镜头水珠
 * 口径：需求 9.4「小雨：雨丝、地面湿润反光、车灯晕开」
 *      需求 9.4「暴雨：雨幕、镜头水珠、积水涟漪、远景雾化」
 * 雨强度用 uIntensity 控制可见雨条数量与亮度，三态路面之间平滑过渡。
 * ------------------------------------------------------------------ */

const RAIN_MAX = 9000;

export function buildWeather(scene, renderer) {
  const rnd = mulberry32(13579);

  /* ---------------- 雨丝 ---------------- */
  const rainGeo = new THREE.InstancedBufferGeometry();
  const quad = new THREE.PlaneGeometry(1, 1);
  rainGeo.index = quad.index;
  rainGeo.setAttribute('position', quad.attributes.position);
  rainGeo.setAttribute('uv', quad.attributes.uv);
  const aOffset = new Float32Array(RAIN_MAX * 3);
  const aSpeed = new Float32Array(RAIN_MAX);
  const aSize = new Float32Array(RAIN_MAX * 2);
  const RAIN_R = 24, RAIN_H = 20;
  for (let i = 0; i < RAIN_MAX; i++) {
    aOffset[i * 3 + 0] = (rnd() * 2 - 1) * RAIN_R;
    aOffset[i * 3 + 1] = rnd() * RAIN_H;
    aOffset[i * 3 + 2] = (rnd() * 2 - 1) * RAIN_R;
    aSpeed[i] = 11 + rnd() * 12;
    aSize[i * 2 + 0] = 0.014 + rnd() * 0.018;
    aSize[i * 2 + 1] = 0.55 + rnd() * 1.0;
  }
  rainGeo.setAttribute('aOffset', new THREE.InstancedBufferAttribute(aOffset, 3));
  rainGeo.setAttribute('aSpeed', new THREE.InstancedBufferAttribute(aSpeed, 1));
  rainGeo.setAttribute('aSize', new THREE.InstancedBufferAttribute(aSize, 2));
  rainGeo.instanceCount = 0;

  const rainUniforms = {
    uTime: { value: 0 },
    uHeight: { value: RAIN_H },
    uColor: { value: new THREE.Color(0x9fc8ff) },
    uOpacity: { value: 0.0 },
    uIntensity: { value: 0.0 },
  };
  const rainMat = new THREE.ShaderMaterial({
    transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, fog: false,
    uniforms: rainUniforms,
    vertexShader: `
      attribute vec3 aOffset; attribute float aSpeed; attribute vec2 aSize;
      uniform float uTime; uniform float uHeight; uniform float uIntensity;
      varying vec2 vUv; varying float vFade;
      void main(){
        vUv = uv;
        vec3 c = aOffset;
        float fall = mod(aOffset.y + uTime * aSpeed, uHeight);
        c.y = uHeight - fall;
        vec4 mv = modelViewMatrix * vec4(c, 1.0);
        vec3 axis = normalize((modelViewMatrix * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
        vec3 toCam = normalize(-mv.xyz);
        vec3 right = normalize(cross(axis, toCam));
        mv.xyz += right * (position.x * aSize.x * (0.6 + uIntensity * 0.8))
                + axis * (position.y * aSize.y * (0.6 + uIntensity * 0.7));
        vFade = smoothstep(1.0, 6.0, -mv.z) * (1.0 - smoothstep(26.0, 46.0, -mv.z));
        gl_Position = projectionMatrix * mv;
      }`,
    fragmentShader: `
      uniform vec3 uColor; uniform float uOpacity;
      varying vec2 vUv; varying float vFade;
      void main(){
        float head = smoothstep(0.0, 0.28, vUv.y);
        float tail = 1.0 - smoothstep(0.45, 1.0, vUv.y);
        float a = head * tail * vFade * uOpacity;
        if (a < 0.004) discard;
        gl_FragColor = vec4(uColor * a, a);
      }`,
  });
  const rain = new THREE.Mesh(rainGeo, rainMat);
  rain.frustumCulled = false;
  rain.renderOrder = 4;
  scene.add(rain);

  /* ---------------- 溅水（地面上的小水花） ---------------- */
  const SPLASH_MAX = 700;
  const splashGeo = new THREE.InstancedBufferGeometry();
  splashGeo.index = quad.index;
  splashGeo.setAttribute('position', quad.attributes.position);
  splashGeo.setAttribute('uv', quad.attributes.uv);
  const sOffset = new Float32Array(SPLASH_MAX * 3);
  const sPhase = new Float32Array(SPLASH_MAX);
  const sScale = new Float32Array(SPLASH_MAX);
  for (let i = 0; i < SPLASH_MAX; i++) {
    sOffset[i * 3 + 0] = (rnd() * 2 - 1) * 10;
    sOffset[i * 3 + 1] = 0;
    sOffset[i * 3 + 2] = (rnd() * 2 - 1) * 34 + 4;
    sPhase[i] = rnd();
    sScale[i] = 0.16 + rnd() * 0.3;
  }
  splashGeo.setAttribute('aOffset', new THREE.InstancedBufferAttribute(sOffset, 3));
  splashGeo.setAttribute('aPhase', new THREE.InstancedBufferAttribute(sPhase, 1));
  splashGeo.setAttribute('aScale', new THREE.InstancedBufferAttribute(sScale, 1));
  splashGeo.instanceCount = 0;

  const splashUniforms = {
    uTime: { value: 0 },
    uAmount: { value: 0 },
    uColor: { value: new THREE.Color(0xcfe0ff) },
  };
  const splashMat = new THREE.ShaderMaterial({
    transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, fog: false,
    uniforms: splashUniforms,
    vertexShader: `
      attribute vec3 aOffset; attribute float aPhase; attribute float aScale;
      uniform float uTime; uniform float uAmount;
      varying vec2 vUv; varying float vA;
      void main(){
        vUv = uv;
        float life = fract(uTime * 1.7 + aPhase);
        vA = (1.0 - life) * uAmount;
        vec3 p = aOffset + vec3(0.0, life * 0.45, 0.0);
        vec4 mv = modelViewMatrix * vec4(p, 1.0);
        vec3 toCam = normalize(-mv.xyz);
        vec3 right = normalize(cross(vec3(0.0, 1.0, 0.0), toCam));
        vec3 up = normalize(cross(toCam, right));
        float s = aScale * (0.4 + life * 0.9);
        mv.xyz += right * (position.x * s) + up * (position.y * s * 0.7);
        vA *= smoothstep(1.0, 6.0, -mv.z) * (1.0 - smoothstep(24.0, 40.0, -mv.z));
        gl_Position = projectionMatrix * mv;
      }`,
    fragmentShader: `
      uniform vec3 uColor; varying vec2 vUv; varying float vA;
      void main(){
        float d = length(vUv - 0.5) * 2.0;
        float ring = smoothstep(1.0, 0.55, d) * smoothstep(0.35, 0.75, d);
        float a = ring * vA;
        if (a < 0.004) discard;
        gl_FragColor = vec4(uColor * a, a);
      }`,
  });
  const splash = new THREE.Mesh(splashGeo, splashMat);
  splash.frustumCulled = false;
  splash.renderOrder = 3;
  scene.add(splash);

  /* ---------------- 低空雾团（暴雨时更浓，制造体积感） ---------------- */
  const [mc, mg] = (() => {
    const c = document.createElement('canvas'); c.width = 256; c.height = 256;
    return [c, c.getContext('2d')];
  })();
  {
    const rg = mg.createRadialGradient(128, 128, 10, 128, 128, 128);
    rg.addColorStop(0, 'rgba(255,255,255,0.32)');
    rg.addColorStop(1, 'rgba(255,255,255,0)');
    mg.fillStyle = rg; mg.fillRect(0, 0, 256, 256);
  }
  const mistTex = makeMistTexture(mc, renderer);
  const mists = [];
  for (let i = 0; i < 6; i++) {
    const mat = new THREE.MeshBasicMaterial({
      map: mistTex, color: 0x8aa2c4, transparent: true, opacity: 0.0,
      depthWrite: false, blending: THREE.AdditiveBlending,
    });
    const m = new THREE.Mesh(new THREE.PlaneGeometry(38, 7), mat);
    m.position.set((rnd() - 0.5) * 40, 1.0 + rnd() * 1.6, (rnd() - 0.5) * 70 - 10);
    m.userData.phase = rnd() * 6.28;
    m.userData.baseX = m.position.x;
    scene.add(m); mists.push(m);
  }

  return { rain, rainMat, rainUniforms, rainGeo, splash, splashMat, splashUniforms, splashGeo, mists };
}

function makeMistTexture(canvas, renderer) {
  const t = new THREE.CanvasTexture(canvas);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = Math.min(4, renderer.capabilities.getMaxAnisotropy());
  t.needsUpdate = true;
  return t;
}
