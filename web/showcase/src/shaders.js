// 标杆街段 · 核心着色器集合（Three.js r160 / WebGL2）
// 约束：所有自定义 shader 输出线性 HDR 颜色，由 EffectComposer 的 OutputPass 统一做 ACES + sRGB。

export const SKY_VERT = /* glsl */`
varying vec3 vDir;
void main() {
  vDir = normalize(position);
  vec4 mv = modelViewMatrix * vec4(position, 1.0);
  gl_Position = projectionMatrix * mv;
}
`;

export const SKY_FRAG = /* glsl */`
precision highp float;
varying vec3 vDir;
uniform vec3 uTop;
uniform vec3 uHorizon;
uniform vec3 uGround;
uniform vec3 uCloudColor;
uniform vec3 uSunDir;
uniform vec3 uSunColor;
uniform vec3 uCityColor;
uniform float uCloud;
uniform float uCityGlow;
uniform float uTime;

float hash21(vec2 p) {
  p = fract(p * vec2(123.34, 456.21));
  p += dot(p, p + 45.32);
  return fract(p.x * p.y);
}
float noise(vec2 p) {
  vec2 i = floor(p), f = fract(p);
  f = f * f * (3.0 - 2.0 * f);
  float a = hash21(i);
  float b = hash21(i + vec2(1.0, 0.0));
  float c = hash21(i + vec2(0.0, 1.0));
  float d = hash21(i + vec2(1.0, 1.0));
  return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}
float fbm(vec2 p) {
  float s = 0.0, a = 0.5;
  for (int i = 0; i < 5; i++) {
    s += a * noise(p);
    p = p * 2.03 + vec2(17.3, 9.1);
    a *= 0.5;
  }
  return s;
}

void main() {
  vec3 d = normalize(vDir);
  float h = clamp(d.y, 0.0, 1.0);
  vec3 col = mix(uHorizon, uTop, pow(h, 0.48));
  col = mix(uGround, col, smoothstep(-0.10, 0.015, d.y));

  // 城市方向的云层 / 雨云
  vec2 cuv = d.xz / (max(d.y, 0.0) + 0.16) * 1.15 + vec2(uTime * 0.0035, uTime * 0.0012);
  float c1 = fbm(cuv * 1.25);
  float c2 = fbm(cuv * 2.7 + vec2(11.3, 4.2));
  float cloudMask = smoothstep(0.36, 0.76, c1 * 0.70 + c2 * 0.30);
  cloudMask *= smoothstep(-0.03, 0.18, d.y);
  float cloudShade = 0.55 + 0.85 * c2 + 0.35 * fbm(cuv * 4.6 + vec2(3.1, 9.4));
  col = mix(col, uCloudColor * cloudShade, cloudMask * uCloud);

  // 城市天际线漫射辉光（雨夜霓虹打在低云上的脏橙色）
  float az = atan(d.x, -d.z);
  float lobes = 0.52 + 0.48 * sin(az * 3.0 + 0.6) * sin(az * 7.0 - 1.2);
  float city = pow(1.0 - h, 5.2) * lobes * 0.85 + pow(1.0 - h, 18.0) * 0.55;
  col += uCityColor * city * uCityGlow * (0.55 + 0.45 * cloudMask);

  // 太阳 / 月亮
  vec3 sd = normalize(uSunDir);
  float sdot = max(dot(d, sd), 0.0);
  col += uSunColor * (pow(sdot, 1400.0) * 6.0 + pow(sdot, 48.0) * 0.35 + pow(sdot, 6.0) * 0.08);

  gl_FragColor = vec4(col, 1.0);
}
`;

// 湿沥青 + 平面反射 + 积水 + 雨滴涟漪 + 灯光池
export const ROAD_SHADER = {
  name: 'WetRoadShader',
  uniforms: {
    color: { value: null },
    tDiffuse: { value: null },
    textureMatrix: { value: null },
    tAsphalt: { value: null },
    tNormal: { value: null },
    tRough: { value: null },
    tAO: { value: null },
    uTime: { value: 0 },
    uWetness: { value: 1 },
    uRain: { value: 1 },
    uReflectStrength: { value: 1 },
    uFogColor: { value: null },
    uFogDensity: { value: 0.016 },
    uAmbient: { value: null },
    uAsphaltTint: { value: null },
    uSunDir: { value: null },
    uSunColor: { value: null },
    uLampPos: { value: [] },
    uLampColor: { value: [] }
  },
  vertexShader: /* glsl */`
    uniform mat4 textureMatrix;
    varying vec4 vUv;
    varying vec3 vWorldPos;
    void main() {
      vUv = textureMatrix * vec4(position, 1.0);
      vec4 wp = modelMatrix * vec4(position, 1.0);
      vWorldPos = wp.xyz;
      gl_Position = projectionMatrix * viewMatrix * wp;
    }
  `,
  fragmentShader: /* glsl */`
    precision highp float;
    uniform vec3 color;
    uniform sampler2D tDiffuse;
    uniform sampler2D tAsphalt;
    uniform sampler2D tNormal;
    uniform sampler2D tRough;
    uniform sampler2D tAO;
    uniform float uTime;
    uniform float uWetness;
    uniform float uRain;
    uniform float uReflectStrength;
    uniform vec3 uFogColor;
    uniform float uFogDensity;
    uniform vec3 uAmbient;
    uniform vec3 uAsphaltTint;
    uniform vec3 uSunDir;
    uniform vec3 uSunColor;
    uniform vec4 uSunShadow; // x: 阴影边界 x, y: 过渡宽度, z: 强度, w: 开关
    uniform vec3 uLampPos[8];
    uniform vec3 uLampColor[8];
    varying vec4 vUv;
    varying vec3 vWorldPos;

    float hash21(vec2 p) {
      p = fract(p * vec2(123.34, 456.21));
      p += dot(p, p + 45.32);
      return fract(p.x * p.y);
    }
    float noise(vec2 p) {
      vec2 i = floor(p), f = fract(p);
      f = f * f * (3.0 - 2.0 * f);
      return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
                 mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
    }
    float fbm(vec2 p) {
      float s = 0.0, a = 0.5;
      for (int i = 0; i < 4; i++) {
        s += a * noise(p);
        p = p * 2.07 + vec2(13.1, 7.7);
        a *= 0.5;
      }
      return s;
    }
    float rippleField(vec2 p, float t) {
      float sum = 0.0;
      for (int i = 0; i < 2; i++) {
        vec2 pp = p * (i == 0 ? 1.0 : 1.63) + vec2(float(i) * 3.17, 1.91);
        vec2 cell = floor(pp);
        vec2 f = fract(pp) - 0.5;
        float h = fract(sin(dot(cell, vec2(127.1, 311.7))) * 43758.5453);
        float phase = fract(t * (0.75 + h * 0.85) + h * 7.0);
        float d = length(f);
        float ring;
        float q = (d - phase * 0.42) * 24.0;
        ring = exp(-q * q);
        ring *= (1.0 - phase) * smoothstep(0.44, 0.18, d);
        sum += ring;
      }
      return sum;
    }

    void main() {
      vec2 w = vWorldPos.xz;
      vec2 uvA = w * vec2(0.115, 0.115);
      vec2 uvN = w * vec2(0.17, 0.17);

      float wet = clamp(uWetness, 0.0, 1.0);

      // ---- 积水分布：低洼噪声 + 路缘沟 + 车辙水膜 ----
      float n1 = fbm(w * vec2(0.135, 0.085) + vec2(4.1, 7.3));
      float n2 = fbm(w * vec2(0.31, 0.19) + vec2(-3.7, 1.2));
      float gx = (vWorldPos.x + 8.45) / 0.62;
      float gx2 = (vWorldPos.x - 7.95) / 0.5;
      float gutter = exp(-gx * gx) + 0.75 * exp(-gx2 * gx2);
      float wx = (vWorldPos.x + 3.6) / 0.75;
      float wx2 = (vWorldPos.x - 4.1) / 0.85;
      float wheelTrack = exp(-wx * wx) + exp(-wx2 * wx2);
      float puddleRaw = n1 * 0.82 + n2 * 0.28 + gutter * 0.34 + wheelTrack * 0.08;
      float puddle = smoothstep(0.58, 0.75, puddleRaw) * smoothstep(0.14, 0.76, wet);
      puddle = clamp(puddle + gutter * 0.36 * smoothstep(0.30, 0.85, wet), 0.0, 1.0);

      // ---- 法线与粗糙度 ----
      vec3 nm1 = texture2D(tNormal, uvN).xyz * 2.0 - 1.0;
      vec3 nm2 = texture2D(tNormal, uvN * 0.38 + vec2(0.31, 0.17)).xyz * 2.0 - 1.0;
      vec2 slope = nm1.xy * 0.72 + nm2.xy * 0.38;

      float rgh = texture2D(tRough, uvA).r;
      float roughWet = mix(0.78, 0.13, wet) * (1.0 - puddle * 0.86);
      roughWet = mix(roughWet, roughWet * 0.7 + rgh * 0.3, 0.35);

      vec2 rgrad = vec2(0.0);
      if (uRain > 0.01 && puddle > 0.08) {
        float e = 0.012;
        vec2 rp = w * 3.1;
        float r0 = rippleField(rp, uTime);
        float rx = rippleField(rp + vec2(e, 0.0), uTime);
        float rz = rippleField(rp + vec2(0.0, e), uTime);
        rgrad = vec2(r0 - rx, r0 - rz) * uRain * puddle;
      }

      vec3 N = normalize(vec3(slope.x * 0.32 * (1.0 - puddle * 0.6) - rgrad.x * 2.6,
                              1.0,
                              slope.y * 0.32 * (1.0 - puddle * 0.6) - rgrad.y * 2.6));
      vec3 V = normalize(cameraPosition - vWorldPos);
      float NdV = max(dot(N, V), 0.0);
      float fres = 0.035 + 0.965 * pow(clamp(1.0 - NdV, 0.0, 1.0), 4.2);

      // ---- 平面反射采样 ----
      vec2 reflUv = vUv.xy / max(vUv.w, 1e-5);
      vec2 distUv = slope * vec2(0.012, 0.017) * mix(0.95, 0.26, puddle) * (0.2 + wet)
                  + rgrad * vec2(0.028, 0.034);
      float blur = roughWet * 0.012 + 0.0012;
      vec2 b = vec2(blur, blur * 0.72);
      vec3 refl = texture2D(tDiffuse, clamp(reflUv + distUv, 0.002, 0.998)).rgb * 0.36;
      refl += texture2D(tDiffuse, clamp(reflUv + distUv + vec2(b.x, 0.0), 0.002, 0.998)).rgb * 0.16;
      refl += texture2D(tDiffuse, clamp(reflUv + distUv - vec2(b.x, 0.0), 0.002, 0.998)).rgb * 0.16;
      refl += texture2D(tDiffuse, clamp(reflUv + distUv + vec2(0.0, b.y), 0.002, 0.998)).rgb * 0.16;
      refl += texture2D(tDiffuse, clamp(reflUv + distUv - vec2(0.0, b.y), 0.002, 0.998)).rgb * 0.16;

      // ---- 沥青底色 ----
      vec3 albedo = texture2D(tAsphalt, uvA).rgb * uAsphaltTint;
      float ao = texture2D(tAO, uvA).r;
      albedo *= mix(1.0, 0.34, wet) * (0.62 + 0.38 * ao);
      // 电鸡道：偏冷绿旧漆面
      float inBike = smoothstep(-8.62, -8.5, vWorldPos.x) * (1.0 - smoothstep(-6.05, -5.92, vWorldPos.x));
      albedo = mix(albedo, albedo * vec3(0.78, 0.92, 0.87) + vec3(0.004, 0.009, 0.008), inBike * 0.72);

      // ---- 近景灯光池（6 路灯 + 主角/车灯，共 8 盏）----
      vec3 diff = vec3(0.0);
      vec3 spec = vec3(0.0);
      float specPow = mix(10.0, 300.0, 1.0 - roughWet);
      vec3 sunDir = normalize(uSunDir);
      float sunNdl = max(dot(N, sunDir), 0.0);
      // 晴天右侧楼群投到路面的软阴影（路面是自定义 shader，不参与引擎阴影贴图）
      float sunShade = 1.0;
      if (uSunShadow.w > 0.001) {
        float bld = smoothstep(uSunShadow.x - uSunShadow.y, uSunShadow.x + uSunShadow.y, vWorldPos.x);
        float gap = 0.84 + 0.16 * noise(vec2(vWorldPos.z * 0.27, 3.7));
        sunShade = 1.0 - uSunShadow.z * bld * gap;
      }
      diff += uSunColor * sunNdl * sunShade;
      vec3 sunH = normalize(sunDir + V);
      spec += uSunColor * pow(max(dot(N, sunH), 0.0), specPow) * 0.55 * sunShade;
      for (int i = 0; i < 8; i++) {
        vec3 L = uLampPos[i] - vWorldPos;
        float d2 = dot(L, L);
        float d = sqrt(d2);
        L /= max(d, 1e-4);
        float att = 1.0 / (1.0 + 0.035 * d2);
        att *= smoothstep(0.0, 1.0, 1.0 - d / 46.0);
        float ndl = max(dot(N, L), 0.0);
        vec3 H = normalize(L + V);
        float sp = pow(max(dot(N, H), 0.0), specPow);
        diff += uLampColor[i] * att * ndl;
        spec += uLampColor[i] * att * sp;
      }

      vec3 col = albedo * (uAmbient + diff * 0.62);
      // 非水洼区域保持湿沥青颗粒的哑光散射，只有低洼积水与车辙处形成清晰镜面：破「整条街泡成镜子湖」
      col += spec * (0.02 + wet * (0.12 + 0.62 * puddle)) * 0.5;

      float reflWeight = wet * mix(0.035, 1.0, puddle) * mix(0.28, 1.0, fres) * uReflectStrength;
      col += refl * reflWeight * 1.06;

      // 极轻微水膜散射（让深处不是死黑）
      col += uAmbient * wet * 0.035 * (0.4 + puddle);

      // 数值保护：任何 NaN/Inf 都会在 Bloom 模糊里扩散成整屏黑
      if (!(abs(col.r) <= 1e18 && abs(col.g) <= 1e18 && abs(col.b) <= 1e18)) {
        col = vec3(1.0, 0.0, 1.0);
      }

      // ---- 雾 ----
      float dist = length(cameraPosition - vWorldPos);
      float fogF = 1.0 - exp(-uFogDensity * uFogDensity * dist * dist);
      col = mix(col, uFogColor, clamp(fogF, 0.0, 1.0));

      gl_FragColor = vec4(col, 1.0);
    }
  `
};

export const RAIN_VERT = /* glsl */`
attribute vec3 aOffset;
attribute float aSpeed;
attribute vec2 aSize;
uniform float uTime;
uniform float uHeight;
uniform float uWind;
varying vec2 vUv;
varying float vFade;
void main() {
  vUv = uv;
  vec3 c = aOffset;
  float fall = mod(aOffset.y + uTime * aSpeed, uHeight);
  c.y = uHeight - fall;
  c.x += (uHeight - c.y) * uWind;
  vec4 mv = modelViewMatrix * vec4(c, 1.0);
  vec3 axis = normalize((modelViewMatrix * vec4(uWind * 0.6, 1.0, 0.0, 0.0)).xyz);
  vec3 toCam = normalize(-mv.xyz);
  vec3 cr = cross(axis, toCam);
  float cl = length(cr);
  vec3 right = cl > 1e-4 ? cr / cl : vec3(1.0, 0.0, 0.0);
  mv.xyz += right * (position.x * aSize.x) + axis * (position.y * aSize.y);
  // 近处雨滴迅速淡出（避免粗白长条糊脸），远处柔和消失；略随机亮度让雨幕有层次
  float nearFade = smoothstep(1.8, 7.5, -mv.z);
  float farFade = 1.0 - smoothstep(20.0, 42.0, -mv.z);
  float bright = 0.55 + 0.45 * fract(aOffset.x * 13.7 + aOffset.z * 7.3);
  vFade = nearFade * farFade * bright;
  gl_Position = projectionMatrix * mv;
}
`;

export const RAIN_FRAG = /* glsl */`
precision highp float;
uniform vec3 uColor;
uniform float uOpacity;
varying vec2 vUv;
varying float vFade;
void main() {
  float head = smoothstep(0.0, 0.22, vUv.y);
  float tail = 1.0 - smoothstep(0.38, 1.0, vUv.y);
  float a = head * tail * vFade * uOpacity;
  if (a < 0.003) discard;
  gl_FragColor = vec4(uColor, a);
}
`;

export const RIPPLE_VERT = /* glsl */`
attribute vec3 aOffset;
attribute float aPhase;
attribute float aScale;
uniform float uTime;
uniform vec3 uCamPos;
varying vec2 vUv;
varying float vAlpha;
void main() {
  vUv = uv;
  float period = 0.85 + fract(aPhase * 7.31) * 1.0;
  float t = fract(uTime / period + aPhase);
  float radius = 0.035 + t * (0.24 * aScale);
  vec3 wp = aOffset + vec3(position.x * radius, 0.0, position.z * radius);
  float dcam = distance(wp.xz, uCamPos.xz);
  float fade = smoothstep(34.0, 5.0, dcam) * smoothstep(1.4, 3.8, dcam);
  vAlpha = pow(1.0 - t, 2.0) * fade * smoothstep(0.0, 0.07, t);
  gl_Position = projectionMatrix * viewMatrix * vec4(wp, 1.0);
}
`;

export const RIPPLE_FRAG = /* glsl */`
precision highp float;
uniform vec3 uColor;
uniform float uOpacity;
varying vec2 vUv;
varying float vAlpha;
void main() {
  float d = length(vUv - 0.5) * 2.0;
  float ring;
  float qq = (d - 0.78) / 0.055;
  ring = exp(-qq * qq);
  float a = ring * vAlpha * uOpacity * 0.8;
  if (a < 0.004) discard;
  gl_FragColor = vec4(uColor, a);
}
`;

export const CONE_VERT = /* glsl */`
varying vec2 vUv;
varying vec3 vWorldPos;
varying vec3 vNormalW;
varying vec3 vViewDir;
void main() {
  vUv = uv;
  vec4 wp = modelMatrix * vec4(position, 1.0);
  vWorldPos = wp.xyz;
  vNormalW = normalize(mat3(modelMatrix) * normal);
  vViewDir = normalize(cameraPosition - wp.xyz);
  gl_Position = projectionMatrix * viewMatrix * wp;
}
`;

export const CONE_FRAG = /* glsl */`
precision highp float;
uniform vec3 uColor;
uniform float uStrength;
uniform float uTime;
uniform float uSeed;
varying vec2 vUv;
varying vec3 vWorldPos;
varying vec3 vNormalW;
varying vec3 vViewDir;

float hash(vec3 p) {
  return fract(sin(dot(p, vec3(12.9898, 78.233, 37.719))) * 43758.5453);
}
float vnoise(vec3 p) {
  vec3 i = floor(p), f = fract(p);
  f = f * f * (3.0 - 2.0 * f);
  return mix(mix(mix(hash(i), hash(i + vec3(1,0,0)), f.x),
                 mix(hash(i + vec3(0,1,0)), hash(i + vec3(1,1,0)), f.x), f.y),
             mix(mix(hash(i + vec3(0,0,1)), hash(i + vec3(1,0,1)), f.x),
                 mix(hash(i + vec3(0,1,1)), hash(i + vec3(1,1,1)), f.x), f.y), f.z);
}
void main() {
  float facing = pow(abs(dot(normalize(vNormalW), normalize(vViewDir))), 1.5);
  float vh = clamp(vUv.y, 0.0, 1.0);          // 0 = 灯下 / 1 = 灯头（视几何而定，做双向柔和）
  float along = smoothstep(0.0, 0.18, vh) * (1.0 - smoothstep(0.72, 1.0, vh) * 0.35);
  float grain = 0.62 + 0.38 * vnoise(vec3(vWorldPos.xz * 0.9, vWorldPos.y * 0.55 + uTime * 0.35 + uSeed));
  float a = facing * along * grain * uStrength;
  gl_FragColor = vec4(uColor * a, a);
}
`;

export const SIGN_VERT = /* glsl */`
varying vec2 vUv;
varying vec3 vWorldPos;
void main() {
  vUv = uv;
  vec4 wp = modelMatrix * vec4(position, 1.0);
  vWorldPos = wp.xyz;
  gl_Position = projectionMatrix * viewMatrix * wp;
}
`;

export const SIGN_FRAG = /* glsl */`
precision highp float;
uniform sampler2D map;
uniform vec3 uTint;
uniform float uIntensity;
uniform float uFlicker;
uniform float uSeed;
uniform float uTime;
uniform vec3 uFogColor;
uniform float uFogDensity;
varying vec2 vUv;
varying vec3 vWorldPos;
void main() {
  vec4 c = texture2D(map, vUv);
  if (c.a < 0.02) discard;
  float buzz = 1.0 - uFlicker * 0.22 * (0.5 + 0.5 * sin(uTime * 61.0 + uSeed * 4.0)) * (0.45 + 0.55 * sin(uTime * 6.7 + uSeed));
  float dip = 1.0 - uFlicker * 0.35 * step(0.965, fract(sin(floor(uTime * 11.0 + uSeed) * 91.7) * 4113.3));
  vec3 col = c.rgb * uTint * uIntensity * buzz * dip;
  float dist = length(cameraPosition - vWorldPos);
  float fogF = 1.0 - exp(-uFogDensity * uFogDensity * dist * dist);
  col = mix(col, uFogColor, clamp(fogF, 0.0, 1.0));
  gl_FragColor = vec4(col, c.a);
}
`;

// 后处理：线性 HDR 阶段的调色、暗角、色散、颗粒（后面接 OutputPass 做 ACES + sRGB）
export const GRADE_SHADER = {
  name: 'ShowcaseGradeShader',
  uniforms: {
    tDiffuse: { value: null },
    uTime: { value: 0 },
    uVignette: { value: 0.75 },
    uGrain: { value: 0.022 },
    uChroma: { value: 0.0012 },
    uSaturation: { value: 1.06 },
    uContrast: { value: 1.04 },
    uShadowTint: { value: null },
    uHighlightTint: { value: null }
  },
  vertexShader: /* glsl */`
    varying vec2 vUv;
    void main() {
      vUv = uv;
      gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
    }
  `,
  fragmentShader: /* glsl */`
    precision highp float;
    uniform sampler2D tDiffuse;
    uniform float uTime;
    uniform float uVignette;
    uniform float uGrain;
    uniform float uChroma;
    uniform float uSaturation;
    uniform float uContrast;
    uniform vec3 uShadowTint;
    uniform vec3 uHighlightTint;
    varying vec2 vUv;
    float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
    void main() {
      vec2 d = vUv - 0.5;
      vec2 ca = d * uChroma;
      vec3 col;
      col.r = texture2D(tDiffuse, vUv + ca).r;
      col.g = texture2D(tDiffuse, vUv).g;
      col.b = texture2D(tDiffuse, vUv - ca).b;

      float l = dot(col, vec3(0.2126, 0.7152, 0.0722));
      col = mix(vec3(l), col, uSaturation);
      col = (col - 0.5) * uContrast + 0.5;
      // 分离色调：暗部偏冷青、高光偏暖，分别乘性影响
      col *= mix(uShadowTint, uHighlightTint, smoothstep(0.05, 1.4, l));

      float v = smoothstep(1.0, 0.24, length(d * vec2(1.0, 0.86)) * 1.42);
      col *= mix(1.0, v, uVignette);

      float n = hash(vUv * vec2(1931.3, 2217.1) + fract(uTime) * 37.0);
      col += (n - 0.5) * uGrain;
      gl_FragColor = vec4(max(col, 0.0), 1.0);
    }
  `
};