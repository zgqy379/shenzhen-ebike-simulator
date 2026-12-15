import * as THREE from 'three';
import { Reflector } from 'three/addons/objects/Reflector.js';
import { canvas2d, makeTexture, mulberry32 } from './textures.js';

/* ------------------------------------------------------------------ *
 * 路面层：哑光基底 → 平面反射镜 → 半透明湿沥青 → 积水涟漪
 * 口径：需求 9.3「湿地面反射：低档用屏幕空间反射简化版或平面反射贴图」
 *      规划/M1 §2.4「半透明湿沥青叠在反射层之上，用粗糙度贴图控制湿区镜面/干区哑光」
 * 湿沥青的 alpha / 粗糙度用 onBeforeCompile 注入的 uniform 控制，
 * 这样三态路面之间可以平滑过渡而不必切贴图。
 * ------------------------------------------------------------------ */

const P = Math.PI / 2;
const WET_LEN = 160;          // 湿沥青覆盖长度（z 方向）
const WET_Z = -40;            // 覆盖中心（近景到中景）
const WET_W = 22;             // 覆盖宽度

/* 积水遮罩：R = 小水洼（雨后湿地），G = 大水洼（暴雨积水） */
function makePuddleMask(renderer) {
  const S = 512;
  const [c, g] = canvas2d(S, S);
  const rnd = mulberry32(90210);
  g.fillStyle = '#000000'; g.fillRect(0, 0, S, S);
  g.globalCompositeOperation = 'lighter';
  for (let i = 0; i < 90; i++) {                 // 小水洼
    const x = rnd() * S, y = rnd() * S, r = 6 + rnd() * 20;
    const rg = g.createRadialGradient(x, y, 0, x, y, r);
    rg.addColorStop(0, 'rgba(255,0,0,1)');
    rg.addColorStop(0.6, 'rgba(190,0,0,0.85)');
    rg.addColorStop(1, 'rgba(0,0,0,0)');
    g.fillStyle = rg; g.beginPath(); g.arc(x, y, r, 0, Math.PI * 2); g.fill();
  }
  for (let i = 0; i < 26; i++) {                 // 大水洼
    const x = rnd() * S, y = rnd() * S, r = 18 + rnd() * 52;
    const rg = g.createRadialGradient(x, y, 0, x, y, r);
    rg.addColorStop(0, 'rgba(0,255,0,1)');
    rg.addColorStop(0.55, 'rgba(0,200,0,0.9)');
    rg.addColorStop(1, 'rgba(0,0,0,0)');
    g.fillStyle = rg; g.beginPath(); g.arc(x, y, r, 0, Math.PI * 2); g.fill();
  }
  g.globalCompositeOperation = 'source-over';
  const t = makeTexture(c, false, renderer);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  return t;
}

/* 沥青底色贴图（程序化颗粒） */
function makeAsphaltTex(renderer) {
  const S = 512;
  const [c, g] = canvas2d(S, S);
  const rnd = mulberry32(4242);
  g.fillStyle = '#4a4f56'; g.fillRect(0, 0, S, S);
  for (let i = 0; i < 18000; i++) {
    const x = rnd() * S, y = rnd() * S, v = 40 + Math.floor(rnd() * 60);
    g.fillStyle = `rgba(${v},${v + 2},${v + 6},0.45)`;
    g.fillRect(x, y, 1 + rnd() * 2, 1 + rnd() * 2);
  }
  for (let i = 0; i < 24; i++) {                  // 油污 / 修补
    const x = rnd() * S, y = rnd() * S, r = 12 + rnd() * 40;
    const rg = g.createRadialGradient(x, y, 0, x, y, r);
    rg.addColorStop(0, 'rgba(24,24,28,0.5)'); rg.addColorStop(1, 'rgba(24,24,28,0)');
    g.fillStyle = rg; g.beginPath(); g.arc(x, y, r, 0, Math.PI * 2); g.fill();
  }
  const t = makeTexture(c, true, renderer);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(6, 40);
  return t;
}

export function buildRoad(scene, renderer) {
  const mask = makePuddleMask(renderer);

  // 1) 哑光基底：远处路面常态，保证任何湿度下都有实体地面（不透空）
  const baseMat = new THREE.MeshStandardMaterial({
    map: makeAsphaltTex(renderer), color: 0x7d838b, roughness: 0.92, metalness: 0.08,
  });
  const base = new THREE.Mesh(new THREE.PlaneGeometry(320, 320), baseMat);
  base.rotation.x = -P;
  base.position.set(0, 0, -80);
  base.receiveShadow = true;
  scene.add(base);

  // 2) 平面反射层（镜面）：湿路的霓虹与路灯倒影
  const reflector = new Reflector(new THREE.PlaneGeometry(WET_W, WET_LEN), {
    clipBias: 0.004, textureWidth: 512, textureHeight: 512, color: 0x5a6470,
  });
  reflector.rotation.x = -P;
  reflector.position.set(0, 0.002, WET_Z);
  scene.add(reflector);

  // 反射时把湿沥青层与涟漪藏掉，否则它们会被镜像进倒影里（自反射重影）
  const reflectorRender = reflector.onBeforeRender;
  reflector.onBeforeRender = function (...args) {
    const a = asphaltMesh.visible, r = ripple.visible;
    asphaltMesh.visible = false; ripple.visible = false;
    reflectorRender.apply(this, args);
    asphaltMesh.visible = a; ripple.visible = r;
  };

  // 3) 湿沥青层（半透明）：干区哑光、湿区镜面、积水区近乎全透
  const uniforms = {
    uWetness: { value: 0 },
    uPuddleA: { value: 0 },
    uPuddleB: { value: 0 },
    uMask: { value: mask },
  };
  const asphalt = new THREE.MeshStandardMaterial({
    map: makeAsphaltTex(renderer), color: 0x9aa0a8,
    roughness: 0.9, metalness: 0.12, transparent: true, depthWrite: false,
  });
  asphalt.onBeforeCompile = (shader) => {
    Object.assign(shader.uniforms, uniforms);
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', `#include <common>
        uniform float uWetness; uniform float uPuddleA; uniform float uPuddleB; uniform sampler2D uMask;`)
      .replace('#include <map_fragment>', `#include <map_fragment>
        // 积水遮罩按世界尺度取样（vMapUv 已含沥青贴图的 repeat 缩放）
        vec3 mk = texture2D(uMask, vMapUv * vec2(0.46, 1.08)).rgb;
        float pud = clamp(max(mk.r * uPuddleA, mk.g * uPuddleB), 0.0, 1.0);
        diffuseColor.rgb *= mix(1.0, mix(0.74, 0.40, pud), uWetness);`)
      .replace('#include <roughnessmap_fragment>', `#include <roughnessmap_fragment>
        roughnessFactor = mix(mix(0.92, 0.30, uWetness), 0.05, pud);`)
      .replace('#include <metalnessmap_fragment>', `#include <metalnessmap_fragment>
        metalnessFactor = mix(0.10, 0.55, uWetness) * (1.0 - pud * 0.7);`)
      .replace('#include <alphamap_fragment>', `#include <alphamap_fragment>
        // alpha 越低越透，反射层越明显；干地全不透明 → 哑光
        float baseA = mix(1.0, 0.70, uWetness);
        diffuseColor.a *= mix(baseA, 0.05, pud);`);
  };
  asphalt.customProgramCacheKey = () => 'road-wet-v1';

  const asphaltMesh = new THREE.Mesh(new THREE.PlaneGeometry(WET_W, WET_LEN), asphalt);
  asphaltMesh.rotation.x = -P;
  asphaltMesh.position.set(0, 0.006, WET_Z);
  asphaltMesh.renderOrder = 1;
  asphaltMesh.receiveShadow = true;
  scene.add(asphaltMesh);

  // 4) 雨滴涟漪（叠加在积水上，自写 shader）
  const rippleUniforms = {
    uTime: { value: 0 },
    uStrength: { value: 0 },
    uColor: { value: new THREE.Color(0xbcd8ff) },
  };
  const ripple = new THREE.Mesh(
    new THREE.PlaneGeometry(WET_W, WET_LEN),
    new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, fog: false,
      uniforms: rippleUniforms,
      vertexShader: `
        varying vec2 vW;
        void main(){
          vec4 wp = modelMatrix * vec4(position, 1.0);
          vW = wp.xz;
          gl_Position = projectionMatrix * viewMatrix * wp;
        }`,
      fragmentShader: `
        uniform float uTime; uniform float uStrength; uniform vec3 uColor;
        varying vec2 vW;
        float hash21(vec2 p){ return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
        void main(){
          if (uStrength <= 0.001) discard;
          float acc = 0.0;
          for (int i = 0; i < 2; i++){
            float fi = float(i);
            float sc = 1.6 + fi * 0.9;
            vec2 cell = floor(vW * sc);
            for (int ox = -1; ox <= 1; ox++){
              for (int oy = -1; oy <= 1; oy++){
                vec2 o = vec2(float(ox), float(oy));
                float h1 = hash21(cell + o + fi * 17.0);
                vec2 jitter = vec2(hash21(cell + o + fi + 5.1), hash21(cell + o + fi + 9.3));
                vec2 c = (cell + o + jitter) / sc;
                float r = length(vW - c);
                float phase = fract(uTime * (0.9 + h1 * 0.8) + h1 * 7.3);
                float ring = smoothstep(0.035, 0.0, abs(r - phase * 0.55)) * (1.0 - phase);
                acc += ring * step(0.45, h1);
              }
            }
          }
          acc = clamp(acc, 0.0, 1.0) * uStrength;
          if (acc < 0.004) discard;
          gl_FragColor = vec4(uColor * acc, acc);
        }`,
    })
  );
  ripple.rotation.x = -P;
  ripple.position.set(0, 0.009, WET_Z);
  ripple.renderOrder = 2;
  scene.add(ripple);

  return { reflector, asphalt, asphaltMesh, base, ripple, uniforms, rippleUniforms };
}
