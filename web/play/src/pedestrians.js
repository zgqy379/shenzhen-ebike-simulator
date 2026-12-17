import * as THREE from 'three';
import { ROUTE, mulberry32 } from './sim.js';

// 人行道行人（需求 8.1 / 7 章街景生命感）：InstancedMesh 4 个绘制调用承载全部行人。
// 左右两侧人行道各一列来回行走；只做环境氛围，不参与碰撞（主角被路缘限制在非机动车道/机动车道内）。
export function createPedestrians(scene, { seed = 7788, count = 14 } = {}) {
  const rnd = mulberry32(seed);
  const torsoGeo = new THREE.CapsuleGeometry(0.155, 0.42, 3, 8);
  const headGeo = new THREE.SphereGeometry(0.115, 10, 8);
  const legGeo = new THREE.BoxGeometry(0.115, 0.48, 0.13);
  const legGeo2 = legGeo.clone();
  const bodyMat = new THREE.MeshStandardMaterial({ roughness: 0.86, metalness: 0.0, vertexColors: false });
  const headMat = new THREE.MeshStandardMaterial({ color: 0xd8b498, roughness: 0.75 });
  const legMat = new THREE.MeshStandardMaterial({ color: 0x1a1e26, roughness: 0.86 });
  const torso = new THREE.InstancedMesh(torsoGeo, bodyMat, count);
  const head = new THREE.InstancedMesh(headGeo, headMat, count);
  const legL = new THREE.InstancedMesh(legGeo, legMat, count);
  const legR = new THREE.InstancedMesh(legGeo2, legMat, count);
  // 雨天雨伞（8 边形伞面 + 细伞杆各 1 个 InstancedMesh）：深圳暴雨街头最常见的风景线
  const umbCanopyGeo = new THREE.ConeGeometry(0.62, 0.24, 8, 1, true);
  const umbShaftGeo = new THREE.CylinderGeometry(0.013, 0.013, 0.82, 4);
  const umbCanopyMat = new THREE.MeshStandardMaterial({ roughness: 0.5, metalness: 0.08, side: THREE.DoubleSide, transparent: true, opacity: 0.86 });
  const umbShaftMat = new THREE.MeshStandardMaterial({ color: 0x9aa1ad, roughness: 0.4, metalness: 0.7 });
  const umbCanopy = new THREE.InstancedMesh(umbCanopyGeo, umbCanopyMat, count);
  const umbShaft = new THREE.InstancedMesh(umbShaftGeo, umbShaftMat, count);
  torso.castShadow = true; head.castShadow = true;
  for (const m of [torso, head, legL, legR, umbCanopy, umbShaft]) { m.frustumCulled = false; m.instanceMatrix.setUsage(THREE.DynamicDrawUsage); scene.add(m); }
  umbCanopy.visible = false; umbShaft.visible = false;
  const umbPalette = [0x1c2f45, 0x202226, 0xd6a41e, 0x7f93a4, 0x7a2f2b, 0x2c4d46, 0x4d3a68];
  const palette = [0x2b3a4e, 0x522b33, 0x2c4a44, 0x6c5a3a, 0x3d3459, 0x8b8f96, 0x1e242c, 0x7a3d2a];
  const col = new THREE.Color();
  const items = [];
  const pickZ = (zBase) => zBase - rnd() * 80;
  for (let i = 0; i < count; i++) {
    const side = i % 2 === 0 ? -1 : 1;
    const x = side < 0 ? -11.6 + rnd() * 1.4 : 10.2 + rnd() * 1.5;
    const dir = rnd() < 0.5 ? 1 : -1;
    items.push({
      x, z: pickZ(ROUTE.startZ - 12 - Math.floor(i / 2) * 55), side, dir,
      speed: 1.05 + rnd() * 0.55, phase: rnd() * Math.PI * 2,
      height: 0.92 + rnd() * 0.16, sway: rnd() * 0.4
    });
    col.setHex(palette[i % palette.length]).multiplyScalar(0.8);
    torso.setColorAt(i, col);
  }
  torso.instanceColor.needsUpdate = true;
  for (let i = 0; i < count; i++) {
    col.setHex(umbPalette[i % umbPalette.length]);
    umbCanopy.setColorAt(i, col);
  }
  umbCanopy.instanceColor.needsUpdate = true;
  items.forEach((p, i) => { p.umbrella = i % 7 !== 0; });
  const dummy = new THREE.Object3D();
  const yBase = 0.142;
  let umbShown = false;

  function update(dt, playerZ, time, rain = 0) {
    const showUmb = rain > 0.3;
    if (showUmb !== umbShown) { umbShown = showUmb; umbCanopy.visible = showUmb; umbShaft.visible = showUmb; }
    for (let i = 0; i < count; i++) {
      const p = items[i];
      p.z += p.dir * p.speed * dt;
      // 循环：保持在玩家前后 ±90 m 内
      const behind = p.dir > 0 ? p.z > playerZ + 55 : p.z < playerZ - 62;
      if (behind || Math.abs(p.z - playerZ) > 96) {
        p.z = p.dir > 0 ? playerZ - 58 - rnd() * 26 : playerZ + 46 + rnd() * 20;
        p.z = Math.max(ROUTE.endZ + 6, Math.min(ROUTE.startZ + 8, p.z));
      }
      const stride = Math.sin(time * p.speed * 4.2 + p.phase);
      const bob = Math.abs(Math.cos(time * p.speed * 4.2 + p.phase)) * 0.03;
      const ry = p.dir > 0 ? 0 : Math.PI;
      // 躯干
      dummy.position.set(p.x, yBase + 0.86 + bob, p.z);
      dummy.rotation.set(0.06, ry, p.sway * 0.06 * Math.sin(time * 1.1 + p.phase));
      dummy.scale.set(1, p.height, 1);
      dummy.updateMatrix();
      torso.setMatrixAt(i, dummy.matrix);
      // 头
      dummy.position.set(p.x, yBase + 1.36 * p.height + bob, p.z);
      dummy.rotation.set(0, ry, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      head.setMatrixAt(i, dummy.matrix);
      // 双腿（前后摆动）
      const sw = stride * 0.42;
      dummy.position.set(p.x - 0.075, yBase + 0.36 + bob * 0.4, p.z - Math.sin(sw) * 0.13);
      dummy.rotation.set(sw, ry, 0); dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      legL.setMatrixAt(i, dummy.matrix);
      dummy.position.set(p.x + 0.075, yBase + 0.36 + bob * 0.4, p.z + Math.sin(sw) * 0.13);
      dummy.rotation.set(-sw, ry, 0);
      dummy.updateMatrix();
      legR.setMatrixAt(i, dummy.matrix);
      // 雨伞：随步态轻微晃动；少数没带伞的人（i%7===0）缩放为 0 隐藏
      if (p.umbrella) {
        const tiltX = 0.07 * Math.sin(time * 2.2 + p.phase) + p.dir * 0.04;
        const tiltZ = p.sway * 0.08 * Math.sin(time * 1.4 + p.phase);
        dummy.position.set(p.x + 0.1, yBase + 1.7 * p.height + bob, p.z + 0.06 * p.dir);
        dummy.rotation.set(tiltX, ry, tiltZ); dummy.scale.set(1, 1, 1);
        dummy.updateMatrix();
        umbCanopy.setMatrixAt(i, dummy.matrix);
        dummy.position.set(p.x + 0.1, yBase + 1.3 * p.height + bob, p.z + 0.06 * p.dir);
        dummy.rotation.set(tiltX, ry, tiltZ);
        dummy.updateMatrix();
        umbShaft.setMatrixAt(i, dummy.matrix);
      } else {
        dummy.position.set(0, -10, 0); dummy.rotation.set(0, 0, 0); dummy.scale.set(0.0001, 0.0001, 0.0001);
        dummy.updateMatrix();
        umbCanopy.setMatrixAt(i, dummy.matrix);
        umbShaft.setMatrixAt(i, dummy.matrix);
      }
    }
    torso.instanceMatrix.needsUpdate = true;
    head.instanceMatrix.needsUpdate = true;
    legL.instanceMatrix.needsUpdate = true;
    legR.instanceMatrix.needsUpdate = true;
    if (showUmb) { umbCanopy.instanceMatrix.needsUpdate = true; umbShaft.instanceMatrix.needsUpdate = true; }
  }

  function setVisible(v) { for (const m of [torso, head, legL, legR, umbCanopy, umbShaft]) m.visible = !!v && (m !== umbCanopy && m !== umbShaft || umbShown); }
  function info() { return { umbrellaVisible: umbCanopy.visible, items: items.map(p => ({ x: +p.x.toFixed(2), z: +p.z.toFixed(2), dir: p.dir, umbrella: !!p.umbrella })) }; }
  return { items, update, setVisible, info, meshes: [torso, head, legL, legR, umbCanopy, umbShaft] };
}