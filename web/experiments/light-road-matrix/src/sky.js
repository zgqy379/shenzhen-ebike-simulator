import * as THREE from 'three';

/* ------------------------------------------------------------------ *
 * 夜空天幕（程序化渐变 + 城市光污染 + 日/月盘 + 星空）
 * 三态光照靠它区分：天顶色、地平色、光污染色、日月方向与色温、星空强度。
 * 需求 9.3「17:30 黄金时刻 / 18:30 蓝调 / 19:30 夜」的视觉口径。
 * ------------------------------------------------------------------ */

export function buildSky(scene) {
  const uniforms = {
    uTop: { value: new THREE.Color(0x05070e) },
    uHorizon: { value: new THREE.Color(0x16202e) },
    uGlow: { value: new THREE.Color(0x3a2418) },
    uSunDir: { value: new THREE.Vector3(0.3, 0.5, -0.8).normalize() },
    uSunColor: { value: new THREE.Color(0xfff0d0) },
    uSunSize: { value: 0.03 },
    uStars: { value: 0 },
    uCityGlow: { value: 0.5 },
  };
  const mat = new THREE.ShaderMaterial({
    side: THREE.BackSide, depthWrite: false, fog: false,
    uniforms,
    vertexShader: `
      varying vec3 vP;
      void main(){ vP = position; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }`,
    fragmentShader: `
      uniform vec3 uTop, uHorizon, uGlow, uSunColor, uSunDir;
      uniform float uSunSize, uStars, uCityGlow;
      varying vec3 vP;
      float hash31(vec3 p){
        p = fract(p * 0.3183099 + vec3(0.1, 0.2, 0.3));
        p *= 17.0;
        return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
      }
      void main(){
        vec3 d = normalize(vP);
        float h = clamp(d.y * 1.4 + 0.08, 0.0, 1.0);
        vec3 c = mix(uHorizon, uTop, pow(h, 0.7));
        // 城市光污染：地平线附近的暖色辉光
        float glow = exp(-abs(d.y) * 9.0) * uCityGlow;
        c += uGlow * glow;
        // 日/月盘 + 周围光晕
        float sd = max(dot(d, normalize(uSunDir)), 0.0);
        float disc = smoothstep(1.0 - uSunSize, 1.0 - uSunSize * 0.35, sd);
        float halo = pow(sd, 90.0) * 0.55 + pow(sd, 12.0) * 0.18;
        c += uSunColor * (disc * 1.6 + halo);
        // 星空：只有夜里出现
        if (uStars > 0.001 && d.y > 0.02){
          vec3 g = floor(d * 260.0);
          float hsh = hash31(g);
          float star = smoothstep(0.9975, 0.9995, hsh);
          c += vec3(0.85, 0.9, 1.0) * star * uStars * (0.5 + 0.5 * hash31(g + 3.7));
        }
        gl_FragColor = vec4(c, 1.0);
      }`,
  });
  const sky = new THREE.Mesh(new THREE.SphereGeometry(300, 32, 20), mat);
  sky.frustumCulled = false;
  scene.add(sky);
  return { sky, uniforms };
}
