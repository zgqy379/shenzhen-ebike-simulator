// 真实地图模式主程序：车公庙 B口 → 白石洲 B口（OSRM 7.8 km + OSM 走廊）
import * as THREE from 'three';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { SSRPass } from 'three/addons/postprocessing/SSRPass.js';
import { GTAOPass } from 'three/addons/postprocessing/GTAOPass.js';
import { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';
import { ShaderPass } from 'three/addons/postprocessing/ShaderPass.js';
import { OutputPass } from 'three/addons/postprocessing/OutputPass.js';
import { loadCityData, buildCityMap, routeQuery, sampleRoute, roadNameAt } from './city_map.js';
import { loadRider, loadPeople, createCityPedestrians, createCityTraffic } from './characters.js';
import { RoundedBoxGeometry } from '../../showcase/vendor/jsm/geometries/RoundedBoxGeometry.js';
import { createAudio } from './audio.js';

const params = new URLSearchParams(location.search);
const $ = (id) => document.getElementById(id);
const canvas = $('scene');
const FIXED = 1 / 60;
const UI = {};

const LOOKS = {
  // 视觉迭代 R2（光影）：黄昏金橙低阳 + 蓝紫环境；入夜/雨夜抬暗部 + 饱和霓虹发光面 + 湿反射 + 双色主角色补光
  day: {
    label: '白天 15:30', time: '15:30', skyTop: 0x1a55bd, skyHor: 0xbad7ef, fog: 0xcfd3cf, fogDensity: 0.00070,
    // 2026-12-19 录屏审查 W-01 修复：R8 把太阳压到 31° 并把半球光降到 0.60 后，默认「白天 15:30」的背阴立面与沥青近乎全黑（观感像夜晚）。
    // 改为太阳 44° 斜上方 + 半球天光 1.35（背阴面靠天光提亮）+ 深天蓝/暖灰地面反光 + 曝光 1.12，路面与立面回到正常白天亮度。
    sun: 0xfff0d2, sunI: 4.6, sunPos: [66, 46, -36], hemiSky: 0xbcd6f8, hemiGround: 0xa39683, hemiI: 2.05, facade: 1.2,
    exposure: 1.12, emissive: 0.03, glow: 0.0, lamp: 0.15, head: 14, wet: 0, rain: 0, sign: 0.92, win: 0.68, reflect: 0, roadBright: 1.06, roadGlow: 0, bounceWarm: [0xffe0c0, 1.8], bounceCool: [0xb8d0ff, 1.45], ssrOpacity: 0.3, cloud: 0.52, bloom: 0.25, brief: '白天 · 晴'
  },
  dusk: {
    label: '黄昏 17:40', time: '17:40', skyTop: 0x1f2a63, skyHor: 0xff9a58, fog: 0xd98a5e, fogDensity: 0.0013,
    sun: 0xff8f48, sunI: 3.2, sunPos: [92, 11, -8], hemiSky: 0x6f76c8, hemiGround: 0xb4673d, hemiI: 1.25,
    exposure: 1.08, emissive: 0.5, glow: 0.10, lamp: 1.9, head: 30, wet: 0.18, rain: 0, sign: 1.25, win: 0.9, reflect: 0.07, roadBright: 0.86, roadGlow: 0.1,
    bounceWarm: [0xffc498, 2.4], bounceCool: [0x9a9cff, 1.6], ssrOpacity: 0.52, cloud: 0.5, bloom: 0.62, brief: '黄昏'
  },
  night: {
    label: '入夜 20:00', time: '20:00', skyTop: 0x060a1e, skyHor: 0x2b1c4a, fog: 0x17132e, fogDensity: 0.00125,
    sun: 0x8fb2ff, sunI: 0.55, sunPos: [-30, 60, 25], hemiSky: 0x4c5f9e, hemiGround: 0x4a3345, hemiI: 1.55,
    exposure: 1.2, emissive: 1.5, glow: 0.10, lamp: 3.0, head: 55, wet: 0.24, rain: 0, sign: 1.75, win: 1.1, reflect: 0.26, roadBright: 1.22, roadGlow: 0.26,
    bounceWarm: [0xffd0b8, 2.0], bounceCool: [0x7fb7ff, 2.0], ssrOpacity: 0.72, cloud: 0.28, bloom: 0.8, brief: '入夜'
  },
  rain: {
    label: '雨夜 21:10', time: '21:10', skyTop: 0x04071a, skyHor: 0x281d47, fog: 0x14122b, fogDensity: 0.0024,
    sun: 0x86a8f0, sunI: 0.45, sunPos: [-25, 55, 25], hemiSky: 0x435292, hemiGround: 0x40304a, hemiI: 1.42,
    exposure: 1.10, emissive: 1.15, glow: 0.10, lamp: 2.8, head: 60, wet: 0.92, rain: 0.52, sign: 1.45, win: 0.78, reflect: 0.46, roadBright: 0.88, roadGlow: 0.16,
    bounceWarm: [0xffd0c0, 2.2], bounceCool: [0x80c0ff, 2.4], ssrOpacity: 0.92, cloud: 0.18, bloom: 0.88, brief: '雨夜'
  }
};

// 定位：城市模式 = 「自由兜风 / 路线挑战」。两种玩法共用同一条 7.8 km 真实走廊：
//   free      自由兜风：不赶时间，可离开路线钻进支路，到白石洲 B口即完成；
//   challenge 路线挑战：沿路线尽快骑到终点，按有效用时评 S / A / B / C，并记录本地最佳。
const MODE_INFO = {
  free: { name: '自由兜风', kicker: '自由兜风 · 车公庙 → 白石洲', goal: '回白石洲', btn: '开始兜风 · 7.8 km', desc: '自由兜风：不赶时间，沿路线看风景，也可以拐进任意支路；到白石洲 B口即完成。', rideGoal: '自由兜风 · 不限时' },
  challenge: { name: '路线挑战', kicker: '路线挑战 · 计时中', goal: '终点 · 白石洲 B口', btn: '开始挑战 · 7.8 km', desc: '路线挑战：沿路线尽快骑到白石洲 B口，按有效用时评 S（≤16:00）/ A（≤20:00）/ B（≤26:00）/ C，记录本地最佳。', rideGoal: '评级 S ≤16:00' }
};
const MAX_KMH = 33.1;            // 33 km/h 解限（9.2 m/s → 33.1 km/h），均速不会超过它
const MIN_AVG_SEC = 30;          // 有效骑行不足 30 s 视为演示/异常，均速与评级显示「—」
const CHALLENGE_TIERS = [{ id: 'S', sec: 16 * 60 }, { id: 'A', sec: 20 * 60 }, { id: 'B', sec: 26 * 60 }];
const BEST_KEY = 'szdq_city_best_v1';
// 迭代 3（P&S-03 / PS-R2-04）：城市轻量内容层——沿途打卡点（自动盖章）+ 路边补给站（按 E 歇脚），自由兜风与路线挑战共用
// 2026-12-20 体量补强：7 打卡 → 16 打卡、3 补给 → 8 补给、4 路遇 → 16 路遇，并新增跨局「城市行记」本地累积（szdq_city_codex_v1）
const CITY_STAMPS = [
  { id: 'st1', s: 620, name: '车公庙天桥' }, { id: 'st2', s: 1250, name: '天安数码城' },
  { id: 'st3', s: 1680, name: '深南大道花坛' }, { id: 'st4', s: 2260, name: '香蜜湖天桥' },
  { id: 'st5', s: 2780, name: '香蜜湖路牌' }, { id: 'st6', s: 3260, name: '侨城东路口' },
  { id: 'st7', s: 3900, name: '华强北天桥' }, { id: 'st8', s: 4390, name: '锦绣路口' },
  { id: 'st9', s: 5050, name: '燕南路骑楼' }, { id: 'st10', s: 5560, name: '沙河街天桥' },
  { id: 'st11', s: 6150, name: '华侨城路口' }, { id: 'st12', s: 6640, name: '白石洲东口' },
  { id: 'st13', s: 6960, name: '白石洲夜市口' }, { id: 'st14', s: 7250, name: '白石洲村口牌坊' },
  { id: 'st15', s: 7520, name: '白石洲 B 口' }, { id: 'st16', s: 7660, name: '楼下肠粉店' }
];
const CITY_STOPS = [
  { id: 'cp1', s: 1450, name: '车公庙 24H 便利店', item: '矿泉水', line: '刚下班？进来拿瓶水，坐门口吹会儿空调再走。', ask: '去白石洲怎么走？', reply: '出门靠右走非机动车道，跟着路边那条虚线路标走，别钻主路。' },
  { id: 'cp2', s: 3400, name: '华强北凉茶铺', item: '凉茶', line: '凉茶刚煲好，苦是苦点，回甘。', ask: '前面路口怎么拐？', reply: '过了华强北天桥靠右，进燕南路，骑楼底下好走。' },
  { id: 'cp3', s: 5850, name: '白石洲糖水铺', item: '绿豆沙', line: '绿豆沙还温着，今晚最后一锅。', ask: '村口还有多远？', reply: '前面华侨城路口再一直走，看到牌坊就到家了，村口慢点。' },
  { id: 'cp4', s: 760, name: '泰然路修车摊', item: '打气', line: '后胎有点软？来，打气不要钱，顺手给你紧一下螺丝。', ask: '这车能骑到白石洲吗？', reply: '慢点骑，一路沿着辅道走，天黑前肯定到。' },
  { id: 'cp5', s: 2100, name: '香蜜湖报刊亭', item: '矿泉水', line: '冰的常温的都有，骑累了就歇两分钟。', ask: '这附近哪段路好骑？', reply: '前面天桥底下有树荫，靠右走非机动车道最舒服。' },
  { id: 'cp6', s: 4300, name: '侨城东糖水车', item: '绿豆沙', line: '糖水车刚支好，三块一碗，解暑。', ask: '燕南路还有多远？', reply: '再往前骑十来分钟，看到骑楼就到了。' },
  { id: 'cp7', s: 6650, name: '白石洲凉粉摊', item: '凉粉', line: '凉粉是自家磨的，来一碗再进村？', ask: '村口牌坊在哪？', reply: '前面不远，看到牌坊就往右拐，巷子里慢点骑。' },
  { id: 'cp8', s: 7480, name: '白石洲炒粉档', item: '炒粉', line: '炒粉刚出锅，加蛋不加价，最后一份咯。', ask: 'B 口怎么走？', reply: '直走到底就是 B 口，楼下那家肠粉店还亮着灯。' }
];
// 迭代 4（P&S-03）：轻量路遇事件——纯 Web 随机触发，不依赖引擎；自由兜风与路线挑战共用
const ENCOUNTERS = [
  { id: 'repair', title: '路边修车阿伯', text: '阿伯敲了敲你的车架：“链条有点响，要不要上点油？不要钱。”', choices: [{ label: '上点油', reply: '阿伯两下搞定：“再骑两公里，链条还是顺的。”' }, { label: '摆摆手赶路', reply: '“赶着回家啊，慢点骑。”' }] },
  { id: 'courier', title: '并排的外卖小哥', text: '等红灯时，一个外卖小哥凑过来：“同路啊？去白石洲？”', choices: [{ label: '按两下喇叭', reply: '嘀嘀两声，他笑着比了个大拇指，先溜进前面车缝。' }, { label: '点点头', reply: '“走咯，前面路口见。”' }] },
  { id: 'rain', title: '天色压下来了', text: '远处压过来一片乌云，风里带着潮气，路灯提前亮了几盏。', choices: [{ label: '靠路边慢点骑', reply: '你收了收电门，轮胎压过井盖的声音都清楚了。' }, { label: '趁没下雨赶紧走', reply: '风从耳边过去，前面高楼的玻璃暗了一截。' }] },
  { id: 'tea', title: '巷口凉茶摊', text: '路边一张折叠桌，阿姨摇着蒲扇：“三块一碗，下火。”', choices: [{ label: '来一碗', reply: '苦味过去之后，喉咙回了一点甘。' }, { label: '下次再喝', reply: '“后生仔，少熬夜。”' }] },
  { id: 'guard', title: '园区门口的保安', text: '保安大哥冲你点点头：“又加班？路上慢点，前面路口灯坏了。”', choices: [{ label: '道一声谢', reply: '他摆了摆手，转身把道闸又抬了抬。' }, { label: '按一下喇叭', reply: '“嘀”一声，他笑着回了个礼。' }] },
  { id: 'student', title: '并排骑车的学生', text: '两个穿校服的学生并排骑车，后座的书包带子拖得老长。', choices: [{ label: '提醒一句', reply: '“带子要卷进轮子啦！”他们回头一吐舌头，赶紧把带子掖好。' }, { label: '从左边超过去', reply: '你绕过去时，他们还在为谁骑得更慢争个不停。' }] },
  { id: 'busker', title: '天桥下的吉他手', text: '天桥下有人抱着吉他唱老歌，前面摆着打开的琴盒。', choices: [{ label: '停下来听一首', reply: '一首歌唱完，你往琴盒里放了两块钱，他冲你点头致意。' }, { label: '赶路要紧', reply: '歌声被风吹散在身后。' }] },
  { id: 'dance', title: '广场舞阿姨', text: '小广场上音乐正响，领舞的阿姨冲你招手：“靓仔，来跳一支？”', choices: [{ label: '笑着摆摆手', reply: '阿姨们笑成一团，舞步没停。' }, { label: '停边上看一会儿', reply: '看了半支，你拧动电门重新上路。' }] },
  { id: 'dog', title: '遛狗的阿伯', text: '阿伯牵着一条柯基在路边等红绿灯，柯基扭头盯着你的电鸡。', choices: [{ label: '夸它一句', reply: '“它叫土豆。”阿伯笑得合不拢嘴。' }, { label: '慢慢绕开', reply: '柯基的目光一直追着你拐过路口。' }] },
  { id: 'clerk', title: '便利店夜班店员', text: '便利店夜班店员在门口伸懒腰，看见你路过：“还没收工啊？”', choices: [{ label: '回一句“快了”', reply: '“我也是。”她笑了笑，转身回了店里。' }, { label: '按一下喇叭', reply: '喇叭轻响，玻璃门上的风铃跟着晃了一下。' }] },
  { id: 'lost', title: '问路的游客', text: '一对拖着行李箱的游客举着手机问你：“帅哥，白石洲地铁口往哪边走？”', choices: [{ label: '给他们指路', reply: '你把方向指给他们，行李箱的轮子咕噜咕噜走远了。' }, { label: '说也不太清楚', reply: '“没事没事，我们跟着导航走。”他们笑着道了谢。' }] },
  { id: 'puddle', title: '路边的积水', text: '前面一辆轿车慢慢靠边，车轮正好压在一摊积水边上。', choices: [{ label: '提前绕开', reply: '你远远绕到水洼另一侧，裤脚干干净净。' }, { label: '加速冲过去', reply: '水花溅起来，好在没怎么沾到。' }] },
  { id: 'drone', title: '头顶的无人机', text: '头顶的无人机悬停了一下，喇叭里传来温和的提醒：“前方非机动车道请靠右骑行。”', choices: [{ label: '往右收一收', reply: '你靠右骑好，无人机嗡嗡地飞走了。' }, { label: '抬头看看', reply: '无人机已经飞远，只剩一个小黑点。' }] },
  { id: 'balloon', title: '卖气球的婆婆', text: '天桥边一位婆婆握着几只发光气球，冲路过的孩子摇着手腕。', choices: [{ label: '冲婆婆笑笑', reply: '婆婆也笑了，气球在风里晃成一片光。' }, { label: '继续赶路', reply: '身后的气球慢慢变小。' }] },
  { id: 'sweetcart', title: '收摊的糖水车', text: '一辆糖水车正在收摊，老板把最后几碗装进打包袋：“最后两碗，半价。”', choices: [{ label: '带走一份', reply: '甜味顺着夜风一路陪你到下一个路口。' }, { label: '谢过继续走', reply: '老板把灯收进车里，推着车慢慢走了。' }] },
  { id: 'cat', title: '巷口的橘猫', text: '巷口台阶上蹲着一只橘猫，见你减速，慵懒地抬了抬眼皮。', choices: [{ label: '学一声猫叫', reply: '橘猫“喵”地回了一句，又趴了回去。' }, { label: '慢慢骑过去', reply: '它目送你拐过下一个路口。' }] }
];
// 城市行记（跨局累积）：把每局盖到的章、歇过的脚、路遇过的人合并进 localStorage
const CITY_CODEX_KEY = 'szdq_city_codex_v1';
function loadCityCodex() {
  try { const o = JSON.parse(localStorage.getItem(CITY_CODEX_KEY) || 'null'); if (o && Array.isArray(o.stamps)) return { stamps: o.stamps, stops: Array.isArray(o.stops) ? o.stops : [], encounters: Array.isArray(o.encounters) ? o.encounters : [], runs: o.runs || 0 }; } catch (e) {}
  return { stamps: [], stops: [], encounters: [], runs: 0 };
}
function mergeCityCodex() {
  const c = loadCityCodex();
  const merge = (a, b) => { const out = new Set([...a, ...b]); return [...out]; };
  c.stamps = merge(c.stamps, state.stamps); c.stops = merge(c.stops, state.stops);
  c.encounters = merge(c.encounters, state.encounters.map(e => e.id)); c.runs = (c.runs || 0) + 1;
  try { localStorage.setItem(CITY_CODEX_KEY, JSON.stringify(c)); } catch (e) {}
  return c;
}
const VIEWS = ['chase', 'first', 'far'];
const VIEW_LABELS = { chase: '追尾', first: '第一人称', far: '远景' };

const state = {
  reducedMotion: !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches),
  ready: false, phase: 'ready', time: 'day', quality: 'movie', lite: params.get('lite') === '1',
  paused: false, collisions: params.get('collisions') !== '0', hideHud: false,
  elapsed: 0, audioOn: false,
  mode: params.get('mode') === 'challenge' ? 'challenge' : 'free',
  confirmOpen: false, result: null,
  stamps: [], stops: [], prompt: null, returning: null,
  // 迭代 4：城市基础交互（鸣笛 / 拍照 / 视角 / 店铺对话 / 路遇）
  view: 'chase', hornCount: 0, _hornAt: -9,
  photoOn: false, photoAz: 0.55, photoEl: 0.3, photoDist: 8.2, photoCount: 0, photoDrag: null,
  dialogue: null, encounter: null, encounterNext: 26, encounterCounter: 0, encounters: []
};
// 2026-12-20 声音补强：城市线接入与经典线同一套五层音频引擎（电机/环境/配乐/事件/UI），替换原先裸方波鸣笛
const audio = createAudio();
// 城市线分区锚点（米）：S1 园区 <1200 · S2 主干道 1200–4800 · S4 骑楼 4800–6400 · S5 村口 ≥6400
function citySection(s) {
  const d = Number(s) || 0;
  if (d < 1200) return 'S1';
  if (d < 4800) return 'S2';
  if (d < 6400) return 'S4';
  return 'S5';
}
function syncAudio() {
  const aPhase = state.phase === 'ready' ? 'menu' : state.phase === 'finished' ? 'result' : 'playing';
  audio.update(hero.speed * 3.6, (input.throttle || 0) * 0.85, {
    section: citySection(hero.s),
    phase: aPhase,
    paused: state.paused || !!state.confirmOpen,
    photo: state.photoOn,
    rainAmount: state.time === 'rain' ? 0.95 : 0,
    activeEventId: (state.encounter || state.dialogue) ? 'city-interact' : null,
    mood: state.time, // 城市线按时段（day/dusk/night/rain）切换配乐权重（audio.js MOOD_MUSIC）
    throttle: input.throttle || 0, brake: input.brake || 0, steer: input.steer || 0
  });
}
function refreshAudioUi() {
  const as = audio.state();
  state.audioOn = !as.muted;
  const mb = $('btn-mute'), mus = $('btn-music');
  if (mb) { mb.textContent = as.muted ? '声音：关' : '声音：开'; mb.setAttribute('aria-pressed', String(!as.muted)); }
  if (mus) { mus.textContent = as.musicOn ? '配乐：开' : '配乐：关'; mus.setAttribute('aria-pressed', String(!!as.musicOn)); }
  return state.audioOn;
}
const hero = { x: 0, z: 0, heading: 0, speed: 0, lean: 0, wheelAngle: 0, s: 0, lat: 6.9, offRoute: false, crashT: 0, finished: false };
const input = { throttle: 0, brake: 0, steer: 0 };
const pressed = new Set();
const virtual = { throttle: false, brake: false, left: false, right: false };
let city = null, map = null, scene = null, camera = null, renderer = null, composer = null;
let renderPass = null, ssrPass = null, gtaoPass = null, bloomPass = null, outputPass = null;
// HDR 清洗：负值/NaN/超大高光（个别金属/玻璃像素）会被 Bloom 模糊核放大成整块黑斑，先钳制再进 Bloom
const CleanShader = {
  uniforms: { tDiffuse: { value: null } },
  vertexShader: `varying vec2 vUv; void main(){ vUv = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }`,
  fragmentShader: `uniform sampler2D tDiffuse; varying vec2 vUv;
    void main(){
      vec4 c = texture2D(tDiffuse, vUv);
      bool bad = !(c.r == c.r) || !(c.g == c.g) || !(c.b == c.b) || !(c.r < 1.0e4) || !(c.g < 1.0e4) || !(c.b < 1.0e4);
      c.rgb = bad ? vec3(0.0) : clamp(c.rgb, vec3(0.0), vec3(24.0));
      gl_FragColor = c;
    }`
};
let cleanPass = null;
let sun = null, hemi = null, bounceWarm = null, bounceCool = null, sky = null, skyMat = null;
let heroRoot = null, scooter = null, rider = null, riderFallback = null, headlight = null, headTarget = null, heroShadow = null;
let peds = null, traffic = null, rainLines = null, rainPos = null, rainVel = null, rainLen = null;
// 视觉迭代 R5（动效）：近景斜雨幕（实例化窄条，带半透明渐变与风斜）+ 地面雨滴涟漪环
let rainNear = null, rainNearData = null, splashFx = null;
let miniCtx = null, lastHud = 0, lastMini = 0, toastTimer = 0, camSnap = true;
let glInfo = 'unknown', software = false;
let frames = { fps: 0, calls: 0, tris: 0 }, fpsAcc = 0, fpsCnt = 0, statAcc = 0;
const cam = { pos: new THREE.Vector3(), look: new THREE.Vector3(), fov: 58 };
let debugCam = null;
const _v = new THREE.Vector3(), _look = new THREE.Vector3();
const soft = (id) => (UI[id] ? UI[id].textContent : '');

function toast(text, ms = 2400) {
  const el = $('toast'); if (!el) return;
  el.textContent = text; el.classList.add('show'); toastTimer = ms / 1000;
}
function setLoader(text, pct) {
  const t = $('loader-text'); if (t) t.textContent = text;
  const bar = document.querySelector('#loader-bar > i'); if (bar && pct != null) bar.style.width = Math.round(pct * 100) + '%';
}
function fail(msg) {
  console.error('[city]', msg);
  const box = $('error-box'); if (box) { box.style.display = 'block'; const m = $('error-msg'); if (m) m.textContent = String(msg); }
  const rb = $('btn-retry'); if (rb) rb.onclick = () => location.reload();
  window.__city = { ready: false, error: String(msg) };
}
function loadBest() {
  try { const raw = JSON.parse(localStorage.getItem(BEST_KEY) || 'null'); if (raw && typeof raw === 'object') return { freeRuns: raw.freeRuns || 0, challengeRuns: raw.challengeRuns || 0, bestSec: typeof raw.bestSec === 'number' ? raw.bestSec : null, bestRating: raw.bestRating || null }; } catch (e) { /* 隐私模式忽略 */ }
  return { freeRuns: 0, challengeRuns: 0, bestSec: null, bestRating: null };
}
function saveBest(next) { try { localStorage.setItem(BEST_KEY, JSON.stringify(next)); } catch (e) { /* 忽略 */ } }
function fmtSec(t) { const s = Math.max(0, Math.round(t)); return `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; }
function ratingFor(t) { for (const tier of CHALLENGE_TIERS) if (t <= tier.sec) return tier.id; return 'C'; }

// 视觉迭代 R2（光影）：主角接触投影（柔和椭圆暗斑），夜间/背光时把车与人“压”在路面上
function makeBlobTex() {
  const c = document.createElement('canvas'); c.width = c.height = 128;
  const g = c.getContext('2d');
  const gr = g.createRadialGradient(64, 64, 4, 64, 64, 62);
  gr.addColorStop(0, 'rgba(0,0,0,.9)'); gr.addColorStop(.55, 'rgba(0,0,0,.5)'); gr.addColorStop(1, 'rgba(0,0,0,0)');
  g.fillStyle = gr; g.fillRect(0, 0, 128, 128);
  const t = new THREE.CanvasTexture(c); return t;
}

function makeSky() {
  const geo = new THREE.SphereGeometry(950, 32, 16);
  skyMat = new THREE.ShaderMaterial({
    side: THREE.BackSide, depthWrite: false, fog: false,
    uniforms: {
      top: { value: new THREE.Color(0x2c66ad) }, hor: { value: new THREE.Color(0xc9dcec) },
      sunDir: { value: new THREE.Vector3(0.4, 0.6, -0.5).normalize() }, sunCol: { value: new THREE.Color(0xfff3dd) },
      cloud: { value: 0.34 }, night: { value: 0.0 }
    },
    vertexShader: `varying vec3 vDir; void main(){ vDir = normalize(position); gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }`,
    fragmentShader: `
      precision highp float; varying vec3 vDir;
      uniform vec3 top; uniform vec3 hor; uniform vec3 sunDir; uniform vec3 sunCol; uniform float cloud; uniform float night;
      float hash(vec2 p){ return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123); }
      float noise(vec2 p){ vec2 i=floor(p), f=fract(p); f=f*f*(3.0-2.0*f);
        return mix(mix(hash(i), hash(i+vec2(1.,0.)), f.x), mix(hash(i+vec2(0.,1.)), hash(i+vec2(1.,1.)), f.x), f.y); }
      float fbm(vec2 p){ float s=0.0, a=0.5; for(int i=0;i<4;i++){ s+=a*noise(p); p=p*2.03+vec2(11.3,7.1); a*=0.5; } return s; }
      void main(){
        vec3 d = normalize(vDir);
        float h = smoothstep(-0.08, 0.68, d.y);
        vec3 col = mix(hor, top, h);
        // 地平线辉光带：让黄昏/夜晚的地平线有城市余晖，而不是一条生硬的渐变边
        col += hor * 0.3 * exp(-max(d.y, 0.0) * 8.0);
        float sd = max(dot(d, normalize(sunDir)), 0.0);
        col += sunCol * (pow(sd, 420.0) * 2.4 + pow(sd, 10.0) * 0.5 + pow(sd, 3.0) * 0.12);
        if (d.y > 0.01) {
          vec2 uv = d.xz / (d.y + 0.22) * 1.15;
          float n = fbm(uv * 1.3 + vec2(0.3, 0.7));
          float n2 = fbm(uv * 2.8 + vec2(5.1, 2.3));
          float c = smoothstep(0.43, 0.8, n + n2 * 0.16) * cloud * smoothstep(0.004, 0.11, d.y);
          vec3 lit = mix(hor * 1.15, vec3(1.0), 0.3) + sunCol * pow(sd, 5.0) * 0.4;
          vec3 shade = mix(top * 0.6, hor * 0.5, 0.35);
          vec3 cc = mix(shade, lit, smoothstep(0.25, 0.85, n2 + (1.0 - d.y) * 0.25));
          cc *= 1.0 - night * 0.58;
          col = mix(col, cc, c);
        }
        gl_FragColor = vec4(col, 1.0);
      }`
  });
  const m = new THREE.Mesh(geo, skyMat); m.frustumCulled = false; m.renderOrder = -10; m.name = 'sky';
  return m;
}

// 2026-12-20 城市线视觉升级（主控线 A）：旧版方盒拼装 → 车削轮辋 + 胎纹凹凸 + 轮毂电机 + 挤出前盾 + 圆角车身/座垫/尾箱 + 后视镜/减震/侧撑
// 车把 (±0.30,1.06,-0.39)、踏板面 y=0.435、座垫顶 y≈0.905 与 loadRider 的 IK 目标保持一致（不动骑手姿态）
function buildScooter() {
  const root = new THREE.Group(); root.name = 'scooter'; root.rotation.order = 'YXZ';
  const PI = Math.PI;
  // 胎纹凹凸贴图（Canvas 人字纹，与经典线同款；Torus UV 环绕）
  const treadTex = (() => {
    try {
      const c = document.createElement('canvas'); c.width = 64; c.height = 16; const g = c.getContext('2d');
      g.fillStyle = '#808080'; g.fillRect(0, 0, 64, 16); g.strokeStyle = '#1c1c1c'; g.lineWidth = 3;
      for (let i = -2; i < 6; i++) { g.beginPath(); g.moveTo(i * 16, 0); g.lineTo(i * 16 + 12, 16); g.stroke(); g.beginPath(); g.moveTo(i * 16 + 16, 0); g.lineTo(i * 16 + 4, 16); g.stroke(); }
      const t = new THREE.CanvasTexture(c); t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(1, 40); return t;
    } catch (e) { return null; }
  })();
  const paint = new THREE.MeshStandardMaterial({ color: 0xe6e0d0, roughness: 0.34, metalness: 0.3, envMapIntensity: 1.35 });
  const dark = new THREE.MeshStandardMaterial({ color: 0x343a42, roughness: 0.58, metalness: 0.28 });
  const rubber = new THREE.MeshStandardMaterial({ color: 0x1a1c1f, roughness: 0.94, bumpMap: treadTex || null, bumpScale: treadTex ? 0.8 : 1 });
  const metal = new THREE.MeshStandardMaterial({ color: 0xa6adb4, roughness: 0.28, metalness: 0.82, envMapIntensity: 1.3 });
  const seatMat = new THREE.MeshStandardMaterial({ color: 0x2b2724, roughness: 0.8 });
  const accent = new THREE.MeshStandardMaterial({ color: 0x2f8f86, roughness: 0.4, metalness: 0.35 });
  const mirrorMat = new THREE.MeshStandardMaterial({ color: 0x9fb0c0, roughness: 0.08, metalness: 1.0, envMapIntensity: 1.8 });
  const add = (geo, mat, x, y, z, rx = 0, ry = 0, rz = 0, parent = root) => { const m = new THREE.Mesh(geo, mat); m.position.set(x, y, z); m.rotation.set(rx, ry, rz); m.castShadow = true; m.receiveShadow = true; parent.add(m); return m; };
  const rbox = (w, h, d, r = 0.04) => new RoundedBoxGeometry(w, h, d, 2, Math.min(r, Math.min(w, h, d) * 0.45));
  const tube = (a, b, r, mat, seg = 10, parent = root) => {
    const va = new THREE.Vector3(...a), vb = new THREE.Vector3(...b); const dir = vb.clone().sub(va); const len = dir.length();
    const m = new THREE.Mesh(new THREE.CylinderGeometry(r, r, len, seg), mat);
    m.position.copy(va).add(vb).multiplyScalar(0.5);
    m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), dir.normalize());
    m.castShadow = true; parent.add(m); return m;
  };
  const extrudeZY = (pts, width, mat, bevel = 0.028) => {
    const s = new THREE.Shape(); pts.forEach(([z, y], i) => { if (i === 0) s.moveTo(-z, y); else s.lineTo(-z, y); }); s.closePath();
    const geo = new THREE.ExtrudeGeometry(s, { depth: width, bevelEnabled: bevel > 0, bevelThickness: bevel, bevelSize: bevel, bevelSegments: 2, curveSegments: 4, steps: 1 });
    geo.translate(0, 0, -width / 2); geo.rotateY(PI / 2);
    const m = new THREE.Mesh(geo, mat); m.castShadow = true; m.receiveShadow = true; root.add(m); return m;
  };
  // —— 车轮组（Torus 胎 + 车削轮辋 + 圆角辐条；后轮毂电机鼓包，前刹车盘）——
  const wheels = [];
  const mkCityWheel = (z, isRear) => {
    const g = new THREE.Group(); g.position.set(0, 0.245, z); root.add(g);
    add(new THREE.TorusGeometry(0.185, 0.06, 16, 40), rubber, 0, 0, 0, 0, PI / 2, 0, g);
    const rimPts = [new THREE.Vector2(0.036, -0.03), new THREE.Vector2(0.088, -0.036), new THREE.Vector2(0.104, -0.022), new THREE.Vector2(0.104, 0.022), new THREE.Vector2(0.088, 0.036), new THREE.Vector2(0.036, 0.03)];
    add(new THREE.LatheGeometry(rimPts, 26), metal, 0, 0, 0, 0, 0, PI / 2, g);
    add(new THREE.CylinderGeometry(0.044, 0.044, 0.1, 14), dark, 0, 0, 0, 0, 0, PI / 2, g);
    for (let i = 0; i < 5; i++) add(new THREE.CapsuleGeometry(0.014, 0.102, 3, 8), metal, 0, 0, 0, (i / 5) * PI * 2, 0, 0, g);
    if (isRear) {
      add(new THREE.CylinderGeometry(0.082, 0.082, 0.118, 20), dark, 0, 0, 0, 0, 0, PI / 2, g);
      add(new THREE.CylinderGeometry(0.046, 0.046, 0.128, 16), metal, 0, 0, 0, 0, 0, PI / 2, g);
    } else {
      add(new THREE.CylinderGeometry(0.086, 0.086, 0.012, 18), metal, 0.07, 0, 0, 0, 0, PI / 2, g);
      add(new THREE.BoxGeometry(0.03, 0.07, 0.09), accent, 0.07, 0.03, 0.1, 0, 0, 0, g);
    }
    return g;
  };
  wheels.push(mkCityWheel(-0.64, false), mkCityWheel(0.58, true));
  // —— 踏板 + 底盘 ——
  add(rbox(0.42, 0.09, 0.84, 0.03), paint, 0, 0.39, 0.0);
  add(rbox(0.34, 0.14, 0.72, 0.04), dark, 0, 0.30, 0.02);
  // —— 前围板（挤出轮廓，替代方盒）+ 前脸下沿 ——
  extrudeZY([[-0.34, 0.74], [-0.45, 0.95], [-0.385, 1.09], [-0.285, 1.04], [-0.29, 0.8], [-0.31, 0.58], [-0.42, 0.45], [-0.34, 0.37], [-0.18, 0.46], [-0.22, 0.72]], 0.4, paint, 0.028);
  add(rbox(0.34, 0.16, 0.12, 0.04), paint, 0, 0.52, -0.5, -0.35, 0, 0);
  // —— 后车身 / 侧围 / 后挡泥板 ——
  add(rbox(0.48, 0.35, 0.78, 0.09), paint, 0, 0.55, 0.34);
  add(rbox(0.5, 0.16, 0.46, 0.06), paint, 0, 0.5, 0.36);
  add(rbox(0.42, 0.36, 0.16, 0.05), paint, 0, 0.54, 0.76, 0.25, 0, 0);
  for (const s of [-1, 1]) add(rbox(0.02, 0.055, 0.5, 0.01), accent, s * 0.243, 0.6, 0.34);
  // —— 座垫（前低后高，圆角）——
  add(rbox(0.4, 0.1, 0.68, 0.045), seatMat, 0, 0.855, 0.28);
  add(rbox(0.4, 0.13, 0.28, 0.05), seatMat, 0, 0.9, 0.58);
  // —— 后货架 + 尾箱 ——
  add(rbox(0.42, 0.04, 0.36, 0.015), dark, 0, 0.93, 0.9);
  for (const s of [-1, 1]) { tube([s * 0.17, 0.92, 0.72], [s * 0.17, 0.82, 1.04], 0.016, dark, 8); tube([s * 0.17, 0.82, 1.04], [s * 0.17, 0.6, 1.0], 0.016, dark, 8); }
  add(rbox(0.46, 0.42, 0.4, 0.055), new THREE.MeshStandardMaterial({ color: 0x3d444c, roughness: 0.52, metalness: 0.16 }), 0, 1.15, 0.94);
  add(rbox(0.47, 0.05, 0.41, 0.02), new THREE.MeshStandardMaterial({ color: 0xffc23a, roughness: 0.46 }), 0, 1.24, 0.94);
  add(new THREE.BoxGeometry(0.3, 0.04, 0.015), new THREE.MeshStandardMaterial({ color: 0xe8ecf0, roughness: 0.4, emissive: 0x555c66, emissiveIntensity: 0.5 }), 0, 1.0, 1.145);
  // —— 车把 / 立管 / 后视镜（镜壳 + 镜片，替代旧版小方块）——
  add(new THREE.CylinderGeometry(0.038, 0.048, 0.52, 12), dark, 0, 0.92, -0.44, 0.22, 0, 0);
  add(new THREE.CylinderGeometry(0.024, 0.024, 0.66, 12), metal, 0, 1.06, -0.39, 0, 0, PI / 2);
  for (const s of [-1, 1]) {
    add(new THREE.CylinderGeometry(0.034, 0.034, 0.14, 12), rubber, s * 0.3, 1.06, -0.39, 0, 0, PI / 2);
    tube([s * 0.27, 1.07, -0.4], [s * 0.35, 1.24, -0.39], 0.012, dark, 8);
    add(new THREE.CylinderGeometry(0.074, 0.074, 0.026, 16), dark, s * 0.35, 1.27, -0.39, PI / 2, 0, 0);
    add(new THREE.CircleGeometry(0.06, 16), mirrorMat, s * 0.35, 1.27, -0.372);
  }
  // 仪表小屏
  add(rbox(0.2, 0.08, 0.05, 0.02), dark, 0, 1.0, -0.35, -0.3, 0, 0);
  add(new THREE.PlaneGeometry(0.14, 0.048), new THREE.MeshBasicMaterial({ color: new THREE.Color(0.16, 0.75, 0.95), toneMapped: false }), 0, 1.005, -0.324, -0.3, 0, 0);
  // —— 前叉 / 前挡泥板 / 后减震 / 侧撑 ——
  for (const s of [-1, 1]) add(new THREE.CylinderGeometry(0.025, 0.03, 0.7, 10), metal, s * 0.09, 0.6, -0.57, 0.16, 0, 0);
  add(rbox(0.2, 0.06, 0.46, 0.03), paint, 0, 0.51, -0.64, 0.06, 0, 0);
  for (const s of [-1, 1]) tube([s * 0.17, 0.29, 0.58], [s * 0.17, 0.5, 0.44], 0.024, dark, 8);
  tube([-0.2, 0.28, 0.2], [-0.29, 0.04, 0.28], 0.014, dark, 8);
  // —— 挡风玻璃 + 细边框 ——
  const shield = add(new THREE.PlaneGeometry(0.46, 0.42), new THREE.MeshStandardMaterial({ color: 0xcfe2ee, transparent: true, opacity: 0.24, roughness: 0.12, metalness: 0.1, side: THREE.DoubleSide }), 0, 1.23, -0.49, -0.32, 0, 0);
  for (const s of [-1, 1]) tube([s * 0.22, 1.04, -0.47], [s * 0.2, 1.42, -0.56], 0.01, dark, 6);
  tube([-0.2, 1.43, -0.56], [0.2, 1.43, -0.56], 0.01, dark, 6);
  // —— 前灯 / 转向灯 / 尾灯 / 牌照 ——
  const lampMat = new THREE.MeshStandardMaterial({ color: 0xfff6dc, emissive: 0xfff1c8, emissiveIntensity: 2.2, roughness: 0.2 });
  const lens = add(new THREE.SphereGeometry(0.085, 18, 12), lampMat, 0, 0.9, -0.555); lens.scale.set(1.12, 0.8, 0.42);
  add(new THREE.TorusGeometry(0.088, 0.014, 8, 22), dark, 0, 0.9, -0.545);
  for (const s of [-1, 1]) add(new THREE.SphereGeometry(0.024, 10, 8), new THREE.MeshStandardMaterial({ color: 0xff9a2a, emissive: 0x6b3200, emissiveIntensity: 0.9 }), s * 0.17, 0.9, -0.53);
  add(new THREE.BoxGeometry(0.3, 0.05, 0.04), new THREE.MeshStandardMaterial({ color: 0xff3a26, emissive: 0xff2a18, emissiveIntensity: 2.4 }), 0, 0.62, 0.85);
  add(new THREE.BoxGeometry(0.26, 0.14, 0.02), new THREE.MeshStandardMaterial({ color: 0xeeeae0, roughness: 0.58 }), 0, 0.49, 0.87);
  add(new THREE.BoxGeometry(0.1, 0.026, 0.015), new THREE.MeshStandardMaterial({ color: 0xd7ef45, roughness: 0.44, emissive: 0x2f3a08, emissiveIntensity: 0.7 }), 0, 0.7, 0.865);
  // 前照灯（真实 SpotLight）
  headlight = new THREE.SpotLight(0xffeccb, 16, 48, 0.52, 0.55, 1.4);
  headlight.position.set(0, 0.92, -0.52);
  headTarget = new THREE.Object3D(); headTarget.position.set(0, 0.35, -12);
  root.add(headlight, headTarget); headlight.target = headTarget;
  return { root, wheels, paint, shield, lampMat };
}

function snapCamera() {
  const p = sampleRoute(city, hero.s);
  const fx = -Math.sin(hero.heading), fz = -Math.cos(hero.heading);
  cam.pos.set(hero.x - fx * 5.4 + Math.cos(hero.heading) * 0.55, 2.15, hero.z - fz * 5.4 - Math.sin(hero.heading) * 0.55);
  cam.look.set(hero.x + fx * 8, 1.3, hero.z + fz * 8);
  camera.position.copy(cam.pos); camera.lookAt(cam.look);
}

function placeHeroAt(s, lat = 6.9) {
  const p = sampleRoute(city, Math.max(2, Math.min(city.total - 2, s)));
  const px = p.x + p.rx * lat, pz = p.z + p.rz * lat;
  // 以实际落点的最近路段为准回正车头与里程（拐角处 lat 偏移会让最近点跳到下一段）
  const q = routeQuery(city, px, pz);
  hero.x = px; hero.z = pz;
  hero.s = q.s; hero.lat = q.lateral;
  hero.heading = hero.offRoute !== undefined && Math.abs(q.lateral) > 17 ? p.heading : q.heading;
  hero.speed = 0; hero.lean = 0; hero.crashT = 0; hero.offRoute = Math.abs(q.lateral) > 17;
  if (heroRoot) { heroRoot.position.set(hero.x, 0, hero.z); heroRoot.rotation.set(0, hero.heading, 0); }
  camSnap = true;
}
const START_S = 40;

function resetToRoute() {
  const q = routeQuery(city, hero.x, hero.z);
  if (!hero.offRoute) {
    placeHeroAt(q.s, Math.max(-7.4, Math.min(7.4, q.lateral)));
    state.turn = { arrow: '↑', text: '已回到路线 · ' + roadNameAt(city, q.s) };
    if (UI['turn-arrow']) UI['turn-arrow'].textContent = state.turn.arrow;
    if (UI['turn-text']) UI['turn-text'].textContent = state.turn.text;
    toast('已在路线上 · ' + roadNameAt(city, q.s), 1500);
    return;
  }
  // 迭代 3（P&S-04）：偏航后不瞬移，沿一条可见的回骑路线骑回右侧非机动车道；途中显示引导箭头与进度
  const _p = sampleRoute(city, q.s); const _tx = _p.x + _p.rx * 6.9, _tz = _p.z + _p.rz * 6.9; const _dist = Math.hypot(_tx - hero.x, _tz - hero.z);
  const _sec = Math.max(1.4, Math.min(2.6, _dist / 10));
  state.returning = { t: 0, dur: _sec, fromX: hero.x, fromZ: hero.z, toS: q.s, toLat: 6.9 };
  state.turn = { arrow: '↩', text: `正在骑回主路 · 约 ${_sec.toFixed(1)} 秒` };
  if (UI['turn-arrow']) UI['turn-arrow'].textContent = state.turn.arrow;
  if (UI['turn-text']) UI['turn-text'].textContent = state.turn.text;
  toast('正在骑回主路 · 跟着引导箭头走', 1800);
}
function checkExplore() {
  if (state.phase !== 'playing' || state.paused) return;
  if (!hero.offRoute && !state.returning) {
    for (const s of CITY_STAMPS) {
      if (!state.stamps.includes(s.id) && Math.abs(hero.s - s.s) < 22) {
        state.stamps.push(s.id);
        try { audio.stamp(); } catch (e) {}
        toast(`打卡 · ${s.name}（${state.stamps.length}/${CITY_STAMPS.length}）`, 2000);
      }
    }
  }
  let near = null;
  if (!hero.offRoute && !state.returning) for (const st of CITY_STOPS) if (!state.stops.includes(st.id) && Math.abs(hero.s - st.s) < 48) { near = st; break; }
  state.prompt = near;
  const modalOpen = !!(state.dialogue || state.encounter || state.photoOn);
  const showPrompt = !!(near && !modalOpen);
  const cp = UI['city-prompt'];
  if (cp) { if (showPrompt) { cp.textContent = `按 E 进店 · ${near.name}（${near.item}）`; cp.classList.remove('hidden'); } else cp.classList.add('hidden'); }
  const ib = $('btn-interact');
  if (ib) ib.style.display = (showPrompt && document.body.classList.contains('touch')) ? 'inline-flex' : 'none';
  if (UI['ride-goal'] && state.mode === 'free') UI['ride-goal'].textContent = `打卡 ${state.stamps.length}/${CITY_STAMPS.length}`;
}
// 迭代 4：进店先开轻量对话分支（1 补给 / 2 问路 / 3 先走）；补给后记录并关闭
function interactStop() {
  if (state.phase !== 'playing' || state.paused || state.returning || state.photoOn || state.dialogue || state.encounter) return false;
  const st = state.prompt; if (!st || state.stops.includes(st.id)) return false;
  state.dialogue = { stop: st, asked: false };
  resetInputs();
  try { audio.uiClick(); } catch (e) {}
  const el = $('city-dialogue');
  if (el) {
    $('dlg-name').textContent = st.name;
    $('dlg-line').textContent = st.line;
    const rep = $('dlg-reply'); rep.textContent = ''; rep.classList.add('hidden');
    const sb = $('dlg-supply'); if (sb) sb.textContent = `补给 · ${st.item}（记录歇脚）`;
    const ab = $('dlg-ask'); if (ab) ab.textContent = st.ask;
    el.classList.remove('hidden'); el.inert = false; el.setAttribute('aria-hidden', 'false');
    const f = $('dlg-supply'); if (f) { try { f.focus({ preventScroll: true }); } catch (e) {} }
  }
  if (UI['city-prompt']) UI['city-prompt'].classList.add('hidden');
  const ib = $('btn-interact'); if (ib) ib.style.display = 'none';
  document.body.classList.add('dialogue-open');
  return true;
}
function closeDialogue() {
  if (!state.dialogue) return false;
  state.dialogue = null;
  try { audio.uiBack(); } catch (e) {}
  const el = $('city-dialogue'); if (el) { el.classList.add('hidden'); el.inert = true; el.setAttribute('aria-hidden', 'true'); }
  document.body.classList.remove('dialogue-open');
  if (document.activeElement && document.activeElement.blur) document.activeElement.blur();
  return true;
}
function chooseDialogue(choice) {
  const d = state.dialogue; if (!d) return false;
  const c = typeof choice === 'string' ? choice : (choice === 1 || choice === '1' ? 'supply' : (choice === 2 || choice === '2' ? 'ask' : 'leave'));
  if (c === 'supply') {
    const st = d.stop;
    if (!state.stops.includes(st.id)) state.stops.push(st.id);
    try { audio.rest(); } catch (e) {}
    toast(`在「${st.name}」歇了口气 · 补给 ${state.stops.length}/${CITY_STOPS.length}`, 2200);
    closeDialogue();
    return true;
  }
  if (c === 'ask') {
    const rep = $('dlg-reply');
    if (rep) { rep.textContent = `店主：“${d.stop.reply}”`; rep.classList.remove('hidden'); }
    d.asked = true;
    try { audio.uiConfirm(); } catch (e) {}
    return { asked: true, reply: d.stop.reply };
  }
  closeDialogue();
  return false;
}
// 路遇事件：行进中每约 32–52 秒触发一次；弹出时冻结物理与用时，1/2 选择后继续
function triggerEncounter(id) {
  if (state.phase !== 'playing' || state.paused || state.photoOn || state.dialogue || state.encounter) return false;
  const e = (id && ENCOUNTERS.find(x => x.id === id)) || ENCOUNTERS[(state.encounterCounter || 0) % ENCOUNTERS.length];
  state.encounter = { id: e.id, title: e.title, text: e.text, choices: e.choices.map(c => c.label), _def: e };
  resetInputs();
  try { audio.uiClick(); } catch (e) {}
  const el = $('city-event');
  if (el) {
    $('ev-title').textContent = e.title; $('ev-text').textContent = e.text;
    e.choices.forEach((c, i) => { const b = $('btn-ev-' + i); if (b) b.textContent = `${i + 1} · ${c.label}`; });
    el.classList.remove('hidden'); el.inert = false; el.setAttribute('aria-hidden', 'false');
    const f = $('btn-ev-0'); if (f) { try { f.focus({ preventScroll: true }); } catch (err) {} }
  }
  document.body.classList.add('event-open');
  return true;
}
function chooseEncounter(i) {
  const e = state.encounter; if (!e) return false;
  const def = e._def; const idx = Math.max(0, Math.min(def.choices.length - 1, Number(i) || 0)); const c = def.choices[idx];
  state.encounters.push({ id: def.id, choice: c.label });
  state.encounterCounter = (state.encounterCounter || 0) + 1;
  state.encounter = null;
  const el = $('city-event'); if (el) { el.classList.add('hidden'); el.inert = true; el.setAttribute('aria-hidden', 'true'); }
  document.body.classList.remove('event-open');
  if (document.activeElement && document.activeElement.blur) document.activeElement.blur();
  state.encounterNext = state.elapsed + 32 + Math.random() * 20;
  try { audio.uiConfirm(); } catch (e) {}
  toast(c.reply, 2600);
  return { id: def.id, choice: c.label, reply: c.reply, count: state.encounters.length };
}
function playHorn() {
  if (state.phase !== 'playing' || state.paused || state.photoOn || state.dialogue || state.encounter || state.confirmOpen) return false;
  const now = performance.now() / 1000;
  if (now - state._hornAt < 0.16) return false;
  state._hornAt = now; state.hornCount = (state.hornCount || 0) + 1;
  try { audio.start(); audio.horn(); refreshAudioUi(); } catch (e) { /* 无音频设备时静默 */ }
  const hb = $('btn-horn'); if (hb) { hb.classList.add('hit'); setTimeout(() => hb.classList.remove('hit'), 180); }
  return { count: state.hornCount };
}
function setView(v) {
  if (!VIEW_LABELS[v]) return state.view;
  const changed = state.view !== v;
  state.view = v;
  document.body.dataset.view = v;
  const b = $('btn-view'); if (b) b.textContent = '视角：' + VIEW_LABELS[v];
  if (state.phase === 'playing') { toast('视角 · ' + VIEW_LABELS[v], 1100); if (changed) { try { audio.uiClick(); } catch (e) {} } }
  camSnap = true;
  return state.view;
}
function cycleView() { return setView(VIEWS[(VIEWS.indexOf(state.view) + 1) % VIEWS.length]); }
function setPhotoMode(on) {
  const want = !!on;
  if (want && (state.phase !== 'playing' || state.paused || state.confirmOpen || state.dialogue || state.encounter)) return false;
  const wasPhoto = state.photoOn;
  state.photoOn = want;
  if (wasPhoto !== want && state.phase === 'playing') { try { audio.uiClick(); } catch (e) {} }
  document.body.classList.toggle('photo-mode', state.photoOn);
  const ui = $('photo-ui'); if (ui) { ui.classList.toggle('hidden', !state.photoOn); ui.inert = !state.photoOn; ui.setAttribute('aria-hidden', String(!state.photoOn)); }
  const pb = $('btn-photo'); if (pb) pb.setAttribute('aria-pressed', String(state.photoOn));
  if (state.photoOn) { state.photoAz = hero.heading - 0.55; state.photoEl = 0.3; state.photoDist = 8.2; resetInputs(); camSnap = true; const sb = $('btn-photo-shot'); if (sb) { try { sb.focus({ preventScroll: true }); } catch (e) {} } }
  else { if (document.activeElement && document.activeElement.blur) document.activeElement.blur(); const pbtn = $('btn-photo'); if (pbtn) { try { pbtn.focus({ preventScroll: true }); } catch (e) {} } }
  return state.photoOn;
}
function togglePhoto() { return setPhotoMode(!state.photoOn); }
function photoOrbit(dx, dy) {
  if (!state.photoOn) return false;
  state.photoAz -= dx * 0.0055;
  state.photoEl = Math.max(0.06, Math.min(1.15, state.photoEl + dy * 0.004));
  return { az: +state.photoAz.toFixed(3), el: +state.photoEl.toFixed(3), dist: +state.photoDist.toFixed(2) };
}
function photoZoom(delta) {
  if (!state.photoOn) return false;
  state.photoDist = Math.max(3.2, Math.min(16, state.photoDist + delta));
  return +state.photoDist.toFixed(2);
}
function photoCapture() {
  if (!state.photoOn) return null;
  renderFrame(0.016, true);
  let dataUrl = '';
  try { dataUrl = renderer.domElement.toDataURL('image/png'); } catch (e) { dataUrl = ''; }
  state.photoCount = (state.photoCount || 0) + 1;
  const pc = $('photo-count'); if (pc) pc.textContent = `已拍 ${state.photoCount} 张`;
  if (dataUrl) {
    try { const a = document.createElement('a'); a.href = dataUrl; a.download = `szdq-city-${Date.now()}.png`; document.body.appendChild(a); a.click(); a.remove(); } catch (e) {}
  }
  try { audio.photoShutter(); } catch (e) {}
  toast(`已拍照 · 第 ${state.photoCount} 张`, 1400);
  return { count: state.photoCount, bytes: dataUrl ? dataUrl.length : 0 };
}
function closeModalStates() {
  closeDialogue();
  if (state.encounter) { state.encounter = null; const el = $('city-event'); if (el) { el.classList.add('hidden'); el.inert = true; el.setAttribute('aria-hidden', 'true'); } document.body.classList.remove('event-open'); }
  if (state.photoOn) setPhotoMode(false);
}
function resetInteraction() {
  closeModalStates();
  state.encounters = []; state.encounterCounter = 0; state.encounterNext = 26;
}

let onboardShown = false;
function setMode(mode) {
  if (!MODE_INFO[mode]) return state.mode;
  state.mode = mode;
  document.querySelectorAll('#cli-mode .chip').forEach(c => { const on = c.dataset.mode === mode; c.classList.toggle('active', on); c.setAttribute('aria-pressed', String(on)); });
  document.body.classList.toggle('mode-free', mode === 'free');
  document.body.classList.toggle('mode-challenge', mode === 'challenge');
  const info = MODE_INFO[mode];
  if (UI['btn-start']) UI['btn-start'].textContent = info.btn;
  if (UI['mode-desc']) UI['mode-desc'].textContent = info.desc;
  syncModeLabels();
  return state.mode;
}
function syncModeLabels() {
  const info = MODE_INFO[state.mode];
  if (UI['route-kicker']) UI['route-kicker'].textContent = state.phase === 'finished' ? `${info.name} · 已完成` : info.kicker;
  if (UI['route-goal']) UI['route-goal'].textContent = info.goal;
  if (UI['ride-goal']) UI['ride-goal'].textContent = info.rideGoal;
}
function resetInputs() { pressed.clear(); virtual.throttle = virtual.brake = virtual.left = virtual.right = false; input.throttle = input.brake = input.steer = 0; }
function showOverlay(id, on) { const el = $(id); if (el) { el.classList.toggle('hidden', !on); el.inert = !on; el.setAttribute('aria-hidden', String(!on)); if (on) { const f = el.querySelector('button,[href],input'); if (f) { try { f.focus({ preventScroll: true }); } catch (e) {} } } } }

let keysTimer = 0;
function armKeysFade() { clearTimeout(keysTimer); document.body.classList.remove('keys-faded'); keysTimer = setTimeout(() => { if (state.phase === 'playing' && !state.paused) document.body.classList.add('keys-faded'); }, 12000); }
function startRide() {
  if (state.phase === 'finished') state.phase = 'ready';
  resetInteraction();
  state.elapsed = 0; state.paused = false; state.confirmOpen = false; hero.finished = false; hero.speed = 0; hero.lean = 0;
  state.result = null; state.stamps = []; state.stops = []; state.prompt = null; state.returning = null;
  state.hornCount = 0; state.photoCount = 0; state.encounterNext = 26;
  resetInputs();
  placeHeroAt(START_S, 6.9);
  snapCamera();
  state.phase = 'playing';
  try { audio.start(); refreshAudioUi(); } catch (e) {}
  armKeysFade();
  showOverlay('start-screen', false); showOverlay('result-screen', false); showOverlay('pause-screen', false); showOverlay('confirm-screen', false);
  if (state.hideHud) toggleHud(); else $('hud').classList.remove('hidden');
  if (document.activeElement && document.activeElement.blur) document.activeElement.blur();
  syncModeLabels(); updateHud(true);
  window.__city && (window.__city.phase = 'playing');
  if (!onboardShown) { onboardShown = true; setTimeout(() => { if (state.phase === 'playing' && !state.paused) toast('规则：靠右走非机动车道 · 支路可自由探索 · 按 R 回到最近路线', 3600); }, 900); }
}
function backToStart() {
  clearTimeout(keysTimer); document.body.classList.remove('keys-faded');
  resetInteraction();
  state.phase = 'ready'; state.paused = false; state.confirmOpen = false; state.elapsed = 0; hero.speed = 0; hero.finished = false; state.returning = null; state.prompt = null;
  try { audio.setPaused(false); audio.setPhase('menu'); } catch (e) {}
  resetInputs();
  showOverlay('result-screen', false); showOverlay('pause-screen', false); showOverlay('confirm-screen', false);
  $('hud').classList.add('hidden'); showOverlay('start-screen', true);
  if (state.hideHud) toggleHud();
  placeHeroAt(START_S, 6.9); snapCamera();
  syncModeLabels(); updateHud(true);
  window.__city && (window.__city.phase = 'ready');
}
function finishRide() {
  if (state.phase !== 'playing') return;
  closeModalStates();
  state.phase = 'finished'; state.paused = false; state.confirmOpen = false; hero.speed = 0; hero.finished = true;
  resetInputs();
  showOverlay('pause-screen', false); showOverlay('confirm-screen', false);
  const km = city.total / 1000;
  const t = Math.max(0, state.elapsed);
  const isChallenge = state.mode === 'challenge';
  // 均速口径（2026-12-18 决策）：实际里程 ÷ 有效骑行时长（不含暂停），物理上限 33.1 km/h；有效时长 < 30 s 显示「—」
  const timed = t >= MIN_AVG_SEC;
  const avg = timed ? Math.min(MAX_KMH, km / (t / 3600)) : null;
  const rating = isChallenge && timed ? ratingFor(t) : '—';
  $('r-dist').textContent = km.toFixed(1) + ' km';
  $('r-time').textContent = `${Math.floor(t / 60)}:${String(Math.floor(t % 60)).padStart(2, '0')}`;
  $('r-avg').textContent = avg == null ? '—' : avg.toFixed(1);
  $('r-rating').textContent = rating;
  $('r-rating-label').textContent = isChallenge ? '挑战评级' : '评级（仅挑战）';
  $('result-title').textContent = isChallenge ? '路线挑战完成' : '兜风到家';
  $('result-sub').textContent = isChallenge
    ? `车公庙 → 白石洲，一路向前冲到底，评级见下。${timed ? '沿路线一路向前，没有白拧的每一把电门。' : '骑行时间过短，本局不计入评级。'}`
    : `不赶时间，沿路慢慢兜回白石洲。${timed ? '晚风刚刚好。' : '骑行时间不足 30 秒，本次不计入记录。'}`;
  // 本地最佳：挑战记最快用时与评级，兜风记完成次数
  const best = loadBest();
  let bestLine = '';
  if (isChallenge) {
    if (timed) {
      best.challengeRuns = (best.challengeRuns || 0) + 1;
      const isPB = best.bestSec == null || t < best.bestSec;
      if (isPB) { best.bestSec = Math.round(t); best.bestRating = rating; }
      saveBest(best);
      bestLine = `路线挑战最佳：${fmtSec(best.bestSec)} · 评级 ${best.bestRating || '—'} · 已挑战 ${best.challengeRuns} 次${isPB ? ' · 本局刷新最佳' : ''}`;
    } else {
      bestLine = best.bestSec != null ? `路线挑战最佳：${fmtSec(best.bestSec)} · 评级 ${best.bestRating || '—'}` : '路线挑战最佳：暂无有效记录（需有效骑行 ≥ 30 秒）';
    }
  } else {
    if (timed) { best.freeRuns = (best.freeRuns || 0) + 1; saveBest(best); }
    const tail = best.bestSec != null ? ` · 路线挑战最佳 ${fmtSec(best.bestSec)}（${best.bestRating || '—'}）` : ' · 试试「路线挑战」留下计时记录';
    bestLine = timed ? `自由兜风完成 ${best.freeRuns} 次${tail}` : `自由兜风：骑行不足 30 秒，本次不计入记录${tail}`;
  }
  $('result-best').textContent = bestLine;
  // 2026-12-20：跨局「城市行记」累积（打卡/补给/路遇去重合并），结算额外行保留原口径并在后面追加累计
  const codexNow = mergeCityCodex();
  const codexLine = `行记累计：打卡 ${codexNow.stamps.length}/${CITY_STAMPS.length} · 补给 ${codexNow.stops.length}/${CITY_STOPS.length} · 路遇 ${codexNow.encounters.length}/${ENCOUNTERS.length} · 已骑 ${codexNow.runs} 趟`;
  const extra = $('result-extra'); if (extra) extra.textContent = `沿途打卡 ${state.stamps.length} / ${CITY_STAMPS.length} · 路边补给 ${state.stops.length} / ${CITY_STOPS.length} · 路遇 ${state.encounters.length} 次${state.mode === 'free' ? ' · 兜风闭环：打卡 + 歇脚 + 到家' : ''} · ${codexLine}`;
  state.result = { mode: state.mode, km, elapsed: +t.toFixed(2), avg: avg == null ? null : +avg.toFixed(1), rating, timed, best, stamps: [...state.stamps], stops: [...state.stops], encounters: state.encounters.map(e => ({ ...e })), hornCount: state.hornCount || 0, photoCount: state.photoCount || 0, view: state.view, codex: { stamps: [...codexNow.stamps], stops: [...codexNow.stops], encounters: [...codexNow.encounters], runs: codexNow.runs }, autoDegraded: !!state.autoDegraded };
  syncModeLabels();
  showOverlay('result-screen', true);
  try { audio.setPhase('result'); audio.ratingSting(rating); } catch (e) {}
}

function applyLook(key) {
  const L = LOOKS[key] || LOOKS.day;
  state.time = LOOKS[key] ? key : 'day';
  scene.fog.color.setHex(L.fog); scene.fog.density = L.fogDensity;
  renderer.toneMappingExposure = L.exposure;
  sun.color.setHex(L.sun); sun.intensity = L.sunI;
  const [sx, sy, sz] = L.sunPos; sun.position.set(hero.x + sx, sy, hero.z + sz); sun.target.position.set(hero.x, 0, hero.z); sun.target.updateMatrixWorld();
  hemi.color.setHex(L.hemiSky); hemi.groundColor.setHex(L.hemiGround); hemi.intensity = L.hemiI;
  bounceWarm.color.setHex(L.bounceWarm[0]); bounceWarm.intensity = L.bounceWarm[1];
  bounceCool.color.setHex(L.bounceCool[0]); bounceCool.intensity = L.bounceCool[1];
  headlight.intensity = L.head;
  if (skyMat) {
    skyMat.uniforms.top.value.setHex(L.skyTop); skyMat.uniforms.hor.value.setHex(L.skyHor);
    // R8（P2）：天空太阳光斑方位与平行主光解耦并偏转 26°，避免 06 远景里太阳圆盘贴着高楼屋顶边缘露出亮黄细条（屋顶设备的颜色 NaN 残块另由 city_map.js addBox 修复）
    { const cs = Math.cos(0.45), sn = Math.sin(0.45); skyMat.uniforms.sunDir.value.set(sx * cs + sz * sn, sy, -sx * sn + sz * cs).normalize(); skyMat.uniforms.sunCol.value.setHex(L.sun); }
    skyMat.uniforms.cloud.value = L.cloud; skyMat.uniforms.night.value = key === 'night' || key === 'rain' ? 1 : 0;
  }
  map.applyLook({ emissive: L.emissive, glow: L.glow, lamp: L.lamp, wet: L.wet, sign: L.sign, win: L.win, reflect: L.reflect, roadBright: L.roadBright, roadGlow: L.roadGlow, hint: state.phase === 'ready' ? 0.4 : 0.62 });
  if (rainLines) { rainLines.visible = L.rain > 0 && !state.reducedMotion; rainLines.material.opacity = L.rain * 0.62; }
  if (rainNear) { rainNear.visible = L.rain > 0 && !state.reducedMotion; rainNear.material.opacity = L.rain * 0.44; }
  if (splashFx) { splashFx.mesh.visible = L.rain > 0 && !state.reducedMotion; splashFx.mesh.material.opacity = L.rain * 0.50; }
  if (ssrPass) ssrPass.opacity = L.ssrOpacity;
  if (bloomPass) bloomPass.strength = L.bloom;
  document.querySelectorAll('#cli-time .chip, #pause-time .chip').forEach(c => { const on = c.dataset.time === state.time; c.classList.toggle('active', on); c.setAttribute('aria-pressed', String(on)); });
  if (UI['ride-time']) UI['ride-time'].textContent = L.time;
  if (UI['ride-mode']) UI['ride-mode'].textContent = L.brief;
}

function applyQuality(q) {
  state.quality = q;
  const movie = q === 'movie', balanced = q === 'balanced';
  if (renderPass) renderPass.enabled = !movie;
  if (ssrPass) ssrPass.enabled = movie;
  if (gtaoPass) gtaoPass.enabled = q !== 'fast' && params.get('ao') !== '0';
  if (bloomPass) bloomPass.enabled = q !== 'fast';
  const nm = q === 'movie' ? '电影' : q === 'balanced' ? '均衡' : '流畅';
  if (UI['btn-quality']) UI['btn-quality'].textContent = '画质：' + nm;
  if (UI['ride-quality']) UI['ride-quality'].textContent = nm + '画质';
}

// 自动降档（2026-12-20，替代真机摸底的第一道保险）：帧率持续低于阈值 → 电影 → 均衡 → 流畅 逐级下调并提示；
// 阈值/持续时间可用 URL 参数覆盖（?autofps=40&autoqsec=2，低端设备模拟用），?autoq=0 可关闭
const CITY_AUTO_FPS = Math.max(1, parseFloat(params.get('autofps') || '24') || 24);
const CITY_AUTO_SEC = Math.max(1, parseFloat(params.get('autoqsec') || '6') || 6);
let cityAutoLowT = 0;
function checkCityAutoQuality(statDt) {
  if (state.lite || params.get('autoq') === '0' || state.phase !== 'playing' || state.paused || state.photoOn || state.dialogue || state.encounter) { cityAutoLowT = 0; return; }
  const order = ['movie', 'balanced', 'fast'];
  const idx = order.indexOf(state.quality);
  if (frames.fps > 0 && frames.fps < CITY_AUTO_FPS && idx >= 0 && idx < order.length - 1) {
    cityAutoLowT += statDt;
    if (cityAutoLowT >= CITY_AUTO_SEC) {
      const from = state.quality, to = order[idx + 1];
      applyQuality(to);
      state.autoDegraded = true; state.autoDegradedFrom = from; state.autoDegradedTo = to;
      state.autoDegradedAt = +state.elapsed.toFixed(1); state.autoDegradedFps = +frames.fps.toFixed(1);
      cityAutoLowT = 0;
      toast(`帧率偏低，画质已自动切到「${to === 'balanced' ? '均衡' : '流畅'}」`, 2600);
    }
  } else cityAutoLowT = 0;
}

function updatePhysics(dt) {
  if (state.phase !== 'playing' || state.paused || state.photoOn || state.dialogue || state.encounter) return;
  state.elapsed += dt;
  // 迭代 4：偶发路遇（自由兜风与路线挑战共用）；触发时冻结本帧物理与用时；骑回主路途中不打断
  if (!state.returning && state.elapsed >= state.encounterNext) { state.encounterNext = state.elapsed + 9999; if (triggerEncounter()) return; }
  if (state.returning) {
    const r = state.returning; r.t += dt; const k = Math.min(1, r.t / r.dur); const ease = k * k * (3 - 2 * k);
    const p = sampleRoute(city, r.toS); const tx = p.x + p.rx * r.toLat, tz = p.z + p.rz * r.toLat;
    const nx = r.fromX + (tx - r.fromX) * ease, nz = r.fromZ + (tz - r.fromZ) * ease;
    const dx = tx - hero.x, dz = tz - hero.z; if (Math.hypot(dx, dz) > 0.05) hero.heading = Math.atan2(-dx, -dz);
    hero.x = nx; hero.z = nz; hero.speed = 3.4; hero.lean = 0.12;
    const q = routeQuery(city, hero.x, hero.z); hero.s = q.s; hero.lat = q.lateral; hero.offRoute = Math.abs(q.lateral) > 17;
    if (k >= 1) { state.returning = null; placeHeroAt(q.s, 6.9); toast('已回到最近路线 · ' + roadNameAt(city, q.s), 1800); }
    return;
  }
  const thr = Math.max(pressed.has('KeyW') || pressed.has('ArrowUp') || virtual.throttle ? 1 : 0, input.throttle || 0);
  const brk = Math.max(pressed.has('KeyS') || pressed.has('ArrowDown') || pressed.has('Space') || virtual.brake ? 1 : 0, input.brake || 0);
  const left = pressed.has('KeyA') || pressed.has('ArrowLeft') || virtual.left ? 1 : 0;
  const right = pressed.has('KeyD') || pressed.has('ArrowRight') || virtual.right ? 1 : 0;
  const steer = (left - right) + (input.steer || 0);
  const maxSpeed = 9.2; // 33 km/h 解限
  if (thr > 0) hero.speed += 4.1 * thr * dt;
  if (brk > 0) hero.speed -= 8.2 * brk * dt;
  hero.speed -= hero.speed * (0.12 + 0.01 * hero.speed) * dt;
  if (hero.speed < 0) hero.speed = 0;
  if (hero.speed > maxSpeed) hero.speed = Math.max(maxSpeed, hero.speed - 6 * dt);
  const sn = Math.min(1, hero.speed / maxSpeed);
  const rate = 1.75 - 1.05 * sn;
  hero.heading += Math.max(-1, Math.min(1, steer)) * rate * dt * (0.42 + 0.58 * Math.min(1, hero.speed / 2.2 + 0.15));
  const fx = -Math.sin(hero.heading), fz = -Math.cos(hero.heading);
  let nx = hero.x + fx * hero.speed * dt, nz = hero.z + fz * hero.speed * dt;
  // 走廊边界（距路线 168 m）内推
  const qn = routeQuery(city, nx, nz);
  if (Math.abs(qn.lateral) > 168) {
    const over = qn.lateral - Math.sign(qn.lateral) * 168;
    nx += qn.tz * over; nz -= qn.tx * over; hero.speed *= 0.86;
  }
  // 建筑碰撞：先尝试滑动，再回退
  if (state.collisions && map.collides(nx, nz)) {
    const okX = !map.collides(nx, hero.z), okZ = !map.collides(hero.x, nz);
    if (okX) { nz = hero.z; hero.speed *= 0.55; toastOnce('蹭到建筑 · 已减速', 1.4); }
    else if (okZ) { nx = hero.x; hero.speed *= 0.55; toastOnce('蹭到建筑 · 已减速', 1.4); }
    else { nx = hero.x; nz = hero.z; hero.speed *= 0.15; hero.crashT = 0.5; toastOnce('撞到建筑 · 往路中间靠', 1.4); }
  }
  hero.x = nx; hero.z = nz;
  const q = routeQuery(city, hero.x, hero.z);
  hero.s = q.s; hero.lat = q.lateral; hero.offRoute = Math.abs(q.lateral) > 17;
  hero.lean = THREE.MathUtils.damp(hero.lean, Math.max(-0.34, Math.min(0.34, steer * sn * 0.3)), 8, dt);
  hero.wheelAngle += hero.speed * dt / 0.245;
  hero.crashT = Math.max(0, hero.crashT - dt);
  if (hero.s >= city.total - 40) finishRide();
}
let toastOnceT = 0, toastOnceMsg = '';
function toastOnce(msg, cd) {
  const now = performance.now() / 1000;
  if (toastOnceMsg === msg && now < toastOnceT) return;
  toastOnceMsg = msg; toastOnceT = now + cd; toast(msg, 1300);
}

function updateCamera(dt) {
  const fx = -Math.sin(hero.heading), fz = -Math.cos(hero.heading);
  const rx = Math.cos(hero.heading), rz = -Math.sin(hero.heading);
  const sn = Math.min(1, hero.speed / 9.2);
  if (state.photoOn) {
    // 迭代 4：拍照模式——绕车自由环绕（拖拽旋转 / 滚轮缩放），物理与用时冻结
    const el = Math.max(0.06, Math.min(1.15, state.photoEl)), dist = state.photoDist;
    const horiz = Math.cos(el) * dist;
    _v.set(hero.x + Math.sin(state.photoAz) * horiz, Math.max(0.38, 1.15 + Math.sin(el) * dist), hero.z + Math.cos(state.photoAz) * horiz);
    _look.set(hero.x, 1.12, hero.z);
    cam.pos.lerp(_v, 1 - Math.exp(-dt * 9)); cam.look.lerp(_look, 1 - Math.exp(-dt * 9));
  } else if (state.phase === 'ready') {
    const t = performance.now() / 1000;
    const drift = Math.sin(t * 0.18) * 0.5;
    _v.set(hero.x - fx * 5.8 + rx * (0.9 + drift), 2.25, hero.z - fz * 5.8 + rz * (0.9 + drift));
    _look.set(hero.x + fx * 26, 3.4, hero.z + fz * 26);
    cam.pos.lerp(_v, 1 - Math.exp(-dt * 2.4)); cam.look.lerp(_look, 1 - Math.exp(-dt * 2.4));
  } else if (state.view === 'first') {
    // 第一人称：车头上方略前，隐藏车身；前进视野更近
    _v.set(hero.x + fx * 0.72, 1.44 + sn * 0.03, hero.z + fz * 0.72);
    cam.pos.lerp(_v, 1 - Math.exp(-dt * (camSnap ? 40 : 18)));
    _look.set(hero.x + fx * 14, 1.28 + sn * 0.02, hero.z + fz * 14);
    cam.look.lerp(_look, 1 - Math.exp(-dt * 18));
  } else if (state.view === 'far') {
    // 远景：拉高拉远，能看清车道、街景层次与前方路线走向
    const chaseDist = 10.6 + sn * 1.4, chaseH = 4.7 + sn * 0.35;
    _v.set(hero.x - fx * chaseDist + rx * 0.35, chaseH, hero.z - fz * chaseDist + rz * 0.35);
    cam.pos.lerp(_v, 1 - Math.exp(-dt * (camSnap ? 30 : 4.2)));
    _look.set(hero.x + fx * 12, 0.9, hero.z + fz * 12);
    cam.look.lerp(_look, 1 - Math.exp(-dt * 6));
  } else {
    const chaseDist = 5.2 + sn * 0.6, chaseH = 2.18 + sn * 0.12;
    _v.set(hero.x - fx * chaseDist + rx * 0.5, chaseH, hero.z - fz * chaseDist + rz * 0.5);
    cam.pos.lerp(_v, 1 - Math.exp(-dt * (camSnap ? 30 : 5.2)));
    _look.set(hero.x + fx * 7.5, 1.28 + sn * 0.05, hero.z + fz * 7.5);
    cam.look.lerp(_look, 1 - Math.exp(-dt * (camSnap ? 30 : 8)));
  }
  camSnap = false;
  if (debugCam) {
    // 调试机位：相对主角朝向的偏移（负 oz 为车后，正 ox 为右侧）
    const d = debugCam;
    _v.set(hero.x + rx * d.ox + fx * d.oz, d.oy, hero.z + rz * d.ox + fz * d.oz);
    _look.set(hero.x + fx * d.lz + rx * d.lx, d.ly, hero.z + fz * d.lz + rz * d.lx);
    cam.pos.copy(_v); cam.look.copy(_look);
  }
  camera.position.copy(cam.pos); camera.lookAt(cam.look);
  const baseFov = state.photoOn ? 48 : (state.phase === 'ready' ? 50 : (state.view === 'first' ? 62 : (state.view === 'far' ? 55 : 58)));
  cam.fov = THREE.MathUtils.damp(cam.fov, baseFov + (state.photoOn ? 0 : sn * 7), 4, dt);
  camera.fov = cam.fov; camera.updateProjectionMatrix();
}

function drawMiniMap(force = false) {
  if (!city || !map || !miniCtx) return;
  const now = performance.now() / 1000;
  if (!force && now - lastMini < 0.09) return;
  lastMini = now;
  const g = miniCtx, S = 220;
  g.drawImage(map.miniMap.canvas, 0, 0);
  const tx = map.miniMap.tx, tz = map.miniMap.tz;
  // 行人 / 车流
  if (peds) for (const it of peds.items) { if (!it.holder.visible) continue; g.fillStyle = 'rgba(242,236,224,.55)'; g.fillRect(tx(it.holder.position.x) - 1, tz(it.holder.position.z) - 1, 2, 2); }
  if (traffic) for (const it of traffic.items) { const p = sampleRoute(city, it.s); g.fillStyle = 'rgba(255,205,120,.5)'; g.fillRect(tx(p.x + p.rx * it.lane) - 1, tz(p.z + p.rz * it.lane) - 1, 2, 2); }
  // 终点
  const e = city.pts[city.pts.length - 1];
  g.strokeStyle = '#3ecf7e'; g.lineWidth = 1.6; g.beginPath(); g.arc(tx(e.x), tz(e.z), 6 + Math.sin(now * 2.2) * 1.2, 0, 6.28); g.stroke();
  // 玩家
  const px = tx(hero.x), pz = tz(hero.z);
  g.save(); g.translate(px, pz); g.rotate(-hero.heading);
  g.fillStyle = '#f6b51d'; g.strokeStyle = '#1a1204'; g.lineWidth = 1.4;
  g.beginPath(); g.moveTo(0, -8); g.lineTo(5.2, 5.5); g.lineTo(0, 2.8); g.lineTo(-5.2, 5.5); g.closePath(); g.fill(); g.stroke();
  g.restore();
}

function updateHud(force = false) {
  if (!city || !map) return;
  const now = performance.now();
  if (!force && now - lastHud < 80) return;
  checkExplore();
  lastHud = now;
  const kmh = Math.round(hero.speed * 3.6);
  UI['speed-num'].textContent = String(kmh);
  UI['speed-fill'].style.width = Math.min(100, kmh / 33 * 100) + '%';
  UI['route-progress'].style.width = Math.min(100, hero.s / city.total * 100) + '%';
  UI['prog-km'].textContent = `${(hero.s / 1000).toFixed(1)} / ${(city.total / 1000).toFixed(1)} km`;
  UI['prog-pct'].textContent = Math.round(hero.s / city.total * 100) + '%';
  UI['route-left'].textContent = ((city.total - hero.s) / 1000).toFixed(1) + ' km';
  const road = roadNameAt(city, hero.s);
  UI['route-road'].textContent = hero.offRoute ? '自由探索中' : road;
  let next = null; for (const b of city.segBounds) if (b.s0 > hero.s + 3) { next = b.name; break; }
  UI['route-next'].textContent = next || '白石洲 B口';
  const brief = (LOOKS[state.time] || LOOKS.day).brief;
  UI['ride-mode'].textContent = hero.offRoute ? `${brief} · 自由探索` : brief;
  UI['mini-km'].textContent = ((city.total - hero.s) / 1000).toFixed(1) + ' km';
  if (UI['ride-timer']) UI['ride-timer'].textContent = `用时 ${fmtSec(state.elapsed)}`;
  // 转向提示（迭代 2 / P&S-04）：沿路线前瞻 140 m 内第一个 >24° 的转折，给出左/右转与距离；偏航时提示按 R / 点「回路线」
  {
    let arrow = '↑', text = '直行';
    if (state.returning) { arrow = '↩'; text = state.turn && state.turn.text ? state.turn.text : '正在骑回主路…'; }
    else if (hero.offRoute) { arrow = '↺'; text = window.matchMedia && (window.matchMedia('(pointer: coarse)').matches || params.get('touch') === '1') ? '已偏航 · 点「回路线」骑回' : '已偏航 · 按 R 骑回主路'; }
    else {
      const wrap = (a) => { while (a > Math.PI) a -= 2 * Math.PI; while (a < -Math.PI) a += 2 * Math.PI; return a; };
      let turn = null;
      for (let d = 12; d <= 140; d += 8) {
        const p2 = sampleRoute(city, Math.min(city.total - 1, hero.s + d));
        const a = wrap(p2.heading - hero.heading);
        if (Math.abs(a) > 0.42) { turn = { dir: a > 0 ? 1 : -1, d }; break; }
      }
      if (turn) { arrow = turn.dir > 0 ? '↰' : '↱'; text = `${turn.dir > 0 ? '左转' : '右转'} ${turn.d} m`; }
      else { const nx = city.pts[city.pts.length - 1]; text = `直行 · 距终点 ${((city.total - hero.s) / 1000).toFixed(1)} km`; }
    }
    if (UI['turn-arrow']) UI['turn-arrow'].textContent = arrow;
    if (UI['turn-text']) UI['turn-text'].textContent = text;
    state.turn = { arrow, text };
  }
  if (UI['route-kicker']) UI['route-kicker'].textContent = state.phase === 'finished' ? `${MODE_INFO[state.mode].name} · 已完成` : (state.mode === 'challenge' && state.paused ? '路线挑战 · 已暂停' : MODE_INFO[state.mode].kicker);
  drawMiniMap(force);
}

function worldFrozen() { return state.paused || state.confirmOpen || state.phase !== 'playing' || state.photoOn || !!state.dialogue || !!state.encounter; }

function updateFx(dt, t) {
  const L = LOOKS[state.time];
  // 太阳阴影跟随主角
  sun.position.set(hero.x + L.sunPos[0], L.sunPos[1], hero.z + L.sunPos[2]);
  sun.target.position.set(hero.x, 0, hero.z); sun.target.updateMatrixWorld();
  // 双色补光跟随主角朝向：暖色右前（店铺/路灯侧）、冷色左后（天空/霓虹反射侧）
  const hfx = -Math.sin(hero.heading), hfz = -Math.cos(hero.heading), hrx = Math.cos(hero.heading), hrz = -Math.sin(hero.heading);
  bounceWarm.position.set(hero.x + hrx * 1.9 + hfx * 1.0, 2.5, hero.z + hrz * 1.9 + hfz * 1.0);
  bounceCool.position.set(hero.x - hrx * 1.9 - hfx * 0.8, 2.7, hero.z - hrz * 1.9 - hfz * 0.8);
  if (heroShadow) {
    heroShadow.position.set(hero.x, 0.092, hero.z);
    heroShadow.rotation.set(-Math.PI / 2, 0, hero.heading);
    heroShadow.visible = heroRoot.visible;
  }
  if (sky) { sky.position.set(camera.position.x, 0, camera.position.z); }
  // 主角（第一人称隐藏车身；拍照模式恢复可见）
  heroRoot.position.set(hero.x, 0, hero.z);
  heroRoot.rotation.set(0, hero.heading, hero.lean);
  heroRoot.visible = !(state.view === 'first' && !state.photoOn && state.phase !== 'ready');
  if (scooter) { scooter.wheels[0].rotation.x = hero.wheelAngle; scooter.wheels[1].rotation.x = hero.wheelAngle; }
  if (rider) {
    rider.pose(t, Math.min(1, hero.speed / 9.2), hero.lean, input.steer || ((pressed.has('KeyA') || pressed.has('ArrowLeft') || virtual.left ? 1 : 0) - (pressed.has('KeyD') || pressed.has('ArrowRight') || virtual.right ? 1 : 0)));
    rider.holder.rotation.z = -hero.lean * 0.42;
  }
  if (riderFallback) riderFallback.visible = !rider;
  const frozen = worldFrozen();
  if (peds && !frozen) peds.update(dt, hero.s, t, false, (LOOKS[state.time] || LOOKS.day).rain || 0);
  if (traffic && !frozen) traffic.update(dt, hero.s);
  // 雨：暂停 / 退出确认时冻结雨线（不再下落）
  if (rainLines && rainLines.visible && dt > 0 && !frozen) {
    const n = rainVel.length;
    for (let i = 0; i < n; i++) {
      rainPos[i * 6 + 1] -= rainVel[i] * dt; rainPos[i * 6 + 4] -= rainVel[i] * dt;
      rainPos[i * 6] -= 3.0 * dt; rainPos[i * 6 + 3] -= 3.0 * dt;
      if (rainPos[i * 6 + 1] < 0.1) {
        const x = camera.position.x + (Math.random() - 0.5) * 46, z = camera.position.z + (Math.random() - 0.5) * 46, y = 16 + Math.random() * 8;
        rainPos[i * 6] = x; rainPos[i * 6 + 1] = y; rainPos[i * 6 + 2] = z;
        rainPos[i * 6 + 3] = x + rainLen[i] * 0.17; rainPos[i * 6 + 4] = y - rainLen[i]; rainPos[i * 6 + 5] = z;
      }
    }
    rainLines.geometry.attributes.position.needsUpdate = true;
  }
  // R5 动效：近景斜雨幕 + 地面雨滴涟漪（只在雨夜、非暂停/非减少动效时更新）
  if (rainNear && rainNear.visible && dt > 0 && !frozen) {
    const camDir = camera.getWorldDirection(_v);
    const headYaw = Math.atan2(camDir.x, camDir.z);
    const dummy = rainNearData.dummy, items = rainNearData.items;
    for (let i = 0; i < items.length; i++) {
      const it = items[i];
      it.y -= it.vel * dt; it.x -= 3.0 * dt;
      if (it.y < 0.15) { it.x = camera.position.x + (Math.random() - 0.5) * 18; it.z = camera.position.z + (Math.random() - 0.5) * 18; it.y = 8 + Math.random() * 10; }
      dummy.position.set(it.x, it.y, it.z);
      dummy.rotation.set(0, headYaw, -0.175, 'YXZ');
      dummy.scale.set(it.w, it.len, 1);
      dummy.updateMatrix();
      rainNear.setMatrixAt(i, dummy.matrix);
    }
    rainNear.instanceMatrix.needsUpdate = true;
  }
  if (splashFx && splashFx.mesh.visible && dt > 0 && !frozen) {
    const items = splashFx.items, dummy = splashFx.dummy, col = splashFx.col;
    const fx = -Math.sin(hero.heading), fz = -Math.cos(hero.heading);
    for (let i = 0; i < items.length; i++) {
      const it = items[i];
      it.age += dt;
      if (it.age >= it.life) {
        it.age = 0; it.life = 0.34 + Math.random() * 0.3;
        const d = 3 + Math.random() * 17, lat = (Math.random() - 0.5) * 20;
        it.x = hero.x + fx * d + (-fz) * lat; it.z = hero.z + fz * d + fx * lat;
      }
      const t = it.age / it.life, r = 0.045 + t * (0.15 + it.maxR * 0.22);
      dummy.position.set(it.x, 0.108, it.z); dummy.rotation.set(-Math.PI / 2, 0, 0); dummy.scale.set(r * 2, r * 2 * (0.72 + 0.28 * t), 1);
      dummy.updateMatrix(); splashFx.mesh.setMatrixAt(i, dummy.matrix);
      const k = (1 - t) * (1 - t); col.setScalar(0.25 + k * 0.95); splashFx.mesh.setColorAt(i, col);
    }
    splashFx.mesh.instanceMatrix.needsUpdate = true; if (splashFx.mesh.instanceColor) splashFx.mesh.instanceColor.needsUpdate = true;
  }
  if (toastTimer > 0) { toastTimer -= dt; if (toastTimer <= 0) $('toast').classList.remove('show'); }
}

function renderFrame(dt, doRender = true) {
  const t = performance.now() / 1000;
  updateFx(dt, t);
  updateCamera(dt);
  updateHud();
  if (!doRender) return;
  renderer.info.reset();
  if (state.lite || state.quality === 'fast') renderer.render(scene, camera);
  else if (composer) composer.render(dt);
  else renderer.render(scene, camera);
  frames.calls = renderer.info.render.calls;
  frames.tris = renderer.info.render.triangles;
}

function bindInput() {
  window.addEventListener('keydown', (e) => {
    if (['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Space'].includes(e.code)) {
      const tag = e.target && e.target.tagName;
      if (!(tag === 'BUTTON' && e.code === 'Space')) e.preventDefault();
    }
    if (e.repeat) return;
    // 迭代 4：对话 / 路遇 / 拍照模式的键盘分流（阻止移动键穿透）
    if (state.dialogue) {
      if (e.code === 'Digit1' || e.code === 'Numpad1' || e.code === 'KeyE') chooseDialogue('supply');
      else if (e.code === 'Digit2' || e.code === 'Numpad2') chooseDialogue('ask');
      else if (e.code === 'Escape' || e.code === 'Digit3' || e.code === 'Numpad3') closeDialogue();
      return;
    }
    if (state.encounter) {
      if (e.code === 'Digit1' || e.code === 'Numpad1') chooseEncounter(0);
      else if (e.code === 'Digit2' || e.code === 'Numpad2') chooseEncounter(1);
      return;
    }
    if (state.photoOn) {
      if (e.code === 'KeyT' || e.code === 'Escape') setPhotoMode(false);
      else if (e.code === 'Enter' || e.code === 'KeyF') photoCapture();
      return;
    }
    if (state.confirmOpen) { if (e.code === 'Escape' || e.code === 'KeyP') closeConfirm(); return; }
    pressed.add(e.code);
    if (e.code === 'KeyR') { if (state.phase === 'playing' && !state.paused) { resetToRoute(); } }
    if (e.code === 'KeyE') { if (state.phase === 'playing' && !state.paused) interactStop(); }
    if (e.code === 'KeyF') playHorn();
    if (e.code === 'KeyV') cycleView();
    if (e.code === 'KeyT') togglePhoto();
    if (e.code === 'KeyH') toggleHud();
    if (e.code === 'KeyM') { try { audio.start(); audio.toggleMute(); refreshAudioUi(); } catch (err) {} }
    if (e.code === 'Escape' || e.code === 'KeyP') togglePause();
  });
  window.addEventListener('keyup', (e) => pressed.delete(e.code));
  window.addEventListener('blur', () => { pressed.clear(); virtual.throttle = virtual.brake = virtual.left = virtual.right = false; });
  // 拍照模式：单指拖拽环绕、双指捏合缩放、滚轮缩放（触屏与桌面共用）
  const photoPtrs = new Map(); let pinchDist = 0;
  canvas.addEventListener('pointerdown', (e) => {
    if (!state.photoOn) return;
    photoPtrs.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (photoPtrs.size === 1) state.photoDrag = { id: e.pointerId, x: e.clientX, y: e.clientY };
    else if (photoPtrs.size === 2) { const a = [...photoPtrs.values()]; pinchDist = Math.hypot(a[0].x - a[1].x, a[0].y - a[1].y); state.photoDrag = null; }
    try { canvas.setPointerCapture(e.pointerId); } catch (err) {}
  });
  canvas.addEventListener('pointermove', (e) => {
    if (!state.photoOn || !photoPtrs.has(e.pointerId)) return;
    photoPtrs.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (photoPtrs.size >= 2) {
      const a = [...photoPtrs.values()]; const d = Math.hypot(a[0].x - a[1].x, a[0].y - a[1].y);
      if (pinchDist > 0 && d > 0) photoZoom((pinchDist - d) * 0.02);
      pinchDist = d; return;
    }
    if (!state.photoDrag || state.photoDrag.id !== e.pointerId) return;
    const dx = e.clientX - state.photoDrag.x, dy = e.clientY - state.photoDrag.y;
    state.photoDrag.x = e.clientX; state.photoDrag.y = e.clientY;
    photoOrbit(dx, dy);
  });
  const endPhotoDrag = (e) => {
    photoPtrs.delete(e.pointerId);
    if (photoPtrs.size === 1) { const [id, p] = [...photoPtrs.entries()][0]; state.photoDrag = { id, x: p.x, y: p.y }; pinchDist = 0; }
    else if (photoPtrs.size === 0) { state.photoDrag = null; pinchDist = 0; }
  };
  canvas.addEventListener('pointerup', endPhotoDrag); canvas.addEventListener('pointercancel', endPhotoDrag);
  canvas.addEventListener('wheel', (e) => { if (!state.photoOn) return; e.preventDefault(); photoZoom(Math.sign(e.deltaY) * 0.8); }, { passive: false });
  document.querySelectorAll('#cli-time .chip, #pause-time .chip').forEach(c => c.addEventListener('click', () => applyLook(c.dataset.time)));
  document.querySelectorAll('#cli-mode .chip').forEach(c => c.addEventListener('click', () => setMode(c.dataset.mode)));
  $('btn-start').addEventListener('click', startRide);
  $('btn-again').addEventListener('click', startRide);
  $('btn-back-start').addEventListener('click', backToStart);
  $('btn-quality').addEventListener('click', () => {
    const order = ['movie', 'balanced', 'fast'];
    applyQuality(order[(order.indexOf(state.quality) + 1) % order.length]);
  });
  $('btn-hud').addEventListener('click', toggleHud);
  $('btn-restore-hud').addEventListener('click', toggleHud);
  $('btn-pause').addEventListener('click', () => togglePause());
  $('btn-exit').addEventListener('click', askExit);
  const routeBtn = $('btn-route'); if (routeBtn) routeBtn.addEventListener('click', () => { if (state.phase === 'playing' && !state.paused && !state.confirmOpen) resetToRoute(); });
  const intBtn = $('btn-interact'); if (intBtn) intBtn.addEventListener('click', () => interactStop());
  const hornBtn = $('btn-horn'); if (hornBtn) hornBtn.addEventListener('click', () => playHorn());
  const viewBtn = $('btn-view'); if (viewBtn) viewBtn.addEventListener('click', () => cycleView());
  const photoBtn = $('btn-photo'); if (photoBtn) photoBtn.addEventListener('click', () => togglePhoto());
  const photoShot = $('btn-photo-shot'); if (photoShot) photoShot.addEventListener('click', () => photoCapture());
  const photoExit = $('btn-photo-exit'); if (photoExit) photoExit.addEventListener('click', () => setPhotoMode(false));
  const muteBtn = $('btn-mute'); if (muteBtn) muteBtn.addEventListener('click', () => { try { audio.start(); audio.toggleMute(); refreshAudioUi(); audio.uiClick(); } catch (e) {} });
  const musicBtn = $('btn-music'); if (musicBtn) musicBtn.addEventListener('click', () => { try { audio.start(); audio.toggleMusic(); refreshAudioUi(); audio.uiClick(); } catch (e) {} });
  const dlgSupply = $('dlg-supply'); if (dlgSupply) dlgSupply.addEventListener('click', () => chooseDialogue('supply'));
  const dlgAsk = $('dlg-ask'); if (dlgAsk) dlgAsk.addEventListener('click', () => chooseDialogue('ask'));
  const dlgLeave = $('dlg-leave'); if (dlgLeave) dlgLeave.addEventListener('click', () => closeDialogue());
  const ev0 = $('btn-ev-0'); if (ev0) ev0.addEventListener('click', () => chooseEncounter(0));
  const ev1 = $('btn-ev-1'); if (ev1) ev1.addEventListener('click', () => chooseEncounter(1));
  $('btn-resume').addEventListener('click', () => togglePause(false));
  $('btn-restart-city').addEventListener('click', () => { showOverlay('pause-screen', false); startRide(); });
  $('btn-quit-city').addEventListener('click', askExit);
  $('btn-confirm-cancel').addEventListener('click', closeConfirm);
  $('btn-confirm-exit').addEventListener('click', () => { state.confirmOpen = false; showOverlay('confirm-screen', false); backToStart(); });
  document.querySelectorAll('.touch-pad button').forEach(b => {
    const k = b.dataset.k;
    const on = (e) => { e.preventDefault(); virtual[k] = true; };
    const off = (e) => { e.preventDefault(); virtual[k] = false; };
    b.addEventListener('pointerdown', on); b.addEventListener('pointerup', off); b.addEventListener('pointercancel', off); b.addEventListener('pointerleave', off);
  });
  if (window.matchMedia && (window.matchMedia('(pointer: coarse)').matches || params.get('touch') === '1')) document.body.classList.add('touch');
}
function toggleHud() {
  state.hideHud = !state.hideHud;
  document.body.classList.toggle('hide-hud', state.hideHud);
  if (UI['btn-hud']) UI['btn-hud'].textContent = state.hideHud ? '显示界面' : '隐藏界面';
  const rb = $('btn-restore-hud'); if (rb) rb.setAttribute('aria-hidden', state.hideHud ? 'false' : 'true');
}
// 真正的暂停：冻结物理、车流、行人与雨线，并弹出暂停面板（触屏与键盘都可到达）
function togglePause(force) {
  if (state.confirmOpen || state.photoOn || state.dialogue || state.encounter) return;
  if (state.phase !== 'playing' && state.phase !== 'paused') return;
  const wantPause = force === undefined ? !state.paused : !!force;
  if (wantPause === state.paused) { showOverlay('pause-screen', state.paused); return; }
  state.paused = wantPause;
  resetInputs();
  try { if (wantPause) audio.uiBack(); else audio.uiClick(); } catch (e) {}
  showOverlay('pause-screen', state.paused);
  if (UI['btn-pause']) UI['btn-pause'].textContent = state.paused ? '继续' : '暂停';
  updateHud(true);
}
function askExit() {
  if (state.phase !== 'playing') return;
  state.confirmOpen = true; state.confirmFromPaused = state.paused;
  resetInputs();
  const sub = $('confirm-sub');
  if (sub) sub.textContent = state.mode === 'challenge' ? '路线挑战还没到终点，现在退出不会保存本局成绩。' : `才骑了 ${Math.round(hero.s)} m（全程 7.8 km），现在退出不保存本局记录。`;
  showOverlay('pause-screen', false); showOverlay('confirm-screen', true);
}
function closeConfirm() {
  if (!state.confirmOpen) return;
  state.confirmOpen = false; showOverlay('confirm-screen', false);
  if (state.confirmFromPaused && state.phase === 'playing') { state.paused = true; showOverlay('pause-screen', true); }
}

function setupResize() {
  const onResize = () => {
    const w = window.innerWidth, h = window.innerHeight;
    const dpr = Math.min(params.get('dpr') ? parseFloat(params.get('dpr')) : Math.min(window.devicePixelRatio || 1, 1.25), 2);
    renderer.setPixelRatio(dpr); renderer.setSize(w, h, false);
    camera.aspect = w / h; camera.updateProjectionMatrix();
    if (composer) { composer.setPixelRatio(dpr); composer.setSize(w, h); }
  };
  window.addEventListener('resize', onResize);
}

async function main() {
  Object.assign(UI, {
    'speed-num': $('speed-num'), 'speed-fill': $('speed-fill'), 'btn-quality': $('btn-quality'), 'ride-quality': $('ride-quality'),
    'ride-time': $('ride-time'), 'ride-mode': $('ride-mode'), 'route-progress': $('route-progress'), 'route-left': $('route-left'),
    'route-road': $('route-road'), 'route-next': $('route-next'), 'prog-km': $('prog-km'), 'prog-pct': $('prog-pct'), 'mini-km': $('mini-km'),
    'btn-hud': $('btn-hud'), 'toast': $('toast'),
    'route-kicker': $('route-kicker'), 'route-goal': $('route-goal'), 'ride-timer': $('ride-timer'), 'ride-goal': $('ride-goal'),
    'btn-start': $('btn-start'), 'mode-desc': $('mode-desc'), 'turn-arrow': $('turn-arrow'), 'turn-text': $('turn-text'), 'city-prompt': $('city-prompt')
  });
  try {
    renderer = new THREE.WebGLRenderer({ canvas, antialias: false, powerPreference: 'high-performance', stencil: false, preserveDrawingBuffer: true });
  } catch (e) { fail('WebGL2 初始化失败：' + e.message); return; }
  const dpr = Math.min(params.get('dpr') ? parseFloat(params.get('dpr')) : Math.min(window.devicePixelRatio || 1, 1.25), 2);
  renderer.setPixelRatio(dpr); renderer.setSize(window.innerWidth, window.innerHeight, false);
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.0;
  renderer.shadowMap.enabled = !state.lite;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  renderer.info.autoReset = false;
  try {
    const gl = renderer.getContext(); const ext = gl.getExtension('WEBGL_debug_renderer_info');
    glInfo = ext ? gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
  } catch (e) { glInfo = 'unavailable'; }
  software = /swiftshader|llvmpipe|software/i.test(glInfo);

  setLoader('读取 OSRM 路线与 OSM 建筑…', 0.12);
  city = await loadCityData();
  scene = new THREE.Scene();
  scene.fog = new THREE.FogExp2(0xbfd3e4, 0.00095);
  camera = new THREE.PerspectiveCamera(58, window.innerWidth / window.innerHeight, 0.12, 1600);
  sky = makeSky(); scene.add(sky);
  hemi = new THREE.HemisphereLight(0xbcd9ff, 0x7d705e, 1.05); scene.add(hemi);
  sun = new THREE.DirectionalLight(0xfff3dd, 3.3); sun.castShadow = !state.lite;
  sun.shadow.mapSize.set(2048, 2048);
  sun.shadow.camera.near = 1; sun.shadow.camera.far = 260;
  sun.shadow.camera.left = -48; sun.shadow.camera.right = 48; sun.shadow.camera.top = 48; sun.shadow.camera.bottom = -48;
  sun.shadow.bias = -0.0005; sun.shadow.normalBias = 0.05;
  scene.add(sun, sun.target);
  bounceWarm = new THREE.PointLight(0xffe0b6, 2.6, 6.5, 2); scene.add(bounceWarm);
  bounceCool = new THREE.PointLight(0x9dc4ff, 1.8, 7.5, 2); scene.add(bounceCool);

  setLoader('按 OSM 轮廓搭建 368 栋建筑与 547 条道路…', 0.3);
  map = buildCityMap(scene, city, { aniso: Math.min(8, renderer.capabilities.getMaxAnisotropy()) });
  setLoader('加载写实骑手与骨骼行人…', 0.58);
  const sc = buildScooter(); heroRoot = sc.root; scooter = sc; scene.add(heroRoot);
  heroShadow = new THREE.Mesh(new THREE.CircleGeometry(1, 24), new THREE.MeshBasicMaterial({ map: makeBlobTex(), transparent: true, opacity: 0.55, depthWrite: false, toneMapped: false }));
  heroShadow.scale.set(0.72, 1.35, 1); heroShadow.renderOrder = 1; heroShadow.name = 'hero-contact-shadow'; scene.add(heroShadow);
  // 兜底骑手（模型加载失败时仍可见）
  riderFallback = new THREE.Mesh(new THREE.CapsuleGeometry(0.24, 0.62, 4, 10), new THREE.MeshStandardMaterial({ color: 0x252b33, roughness: 0.8 }));
  riderFallback.position.set(0, 1.05, 0.2); heroRoot.add(riderFallback); riderFallback.visible = false;
  try {
    rider = await loadRider();
    // R3 材质：深色衣物略提亮，避免逆光下只剩纯黑剪影（保留原有贴图与肤色）
    try {
      const lift = new THREE.Color(0x8b93a2);
      rider.holder.traverse(o => {
        if (!o.isMesh || !o.material) return;
        const ms = Array.isArray(o.material) ? o.material : [o.material];
        for (const m of ms) { if (m && m.color) { m.color.lerp(lift, 0.14); m.needsUpdate = true; } }
      });
    } catch (e) { /* 材质提亮失败不影响主流程 */ }
    heroRoot.add(rider.holder);
    rider.holder.position.set(rider.holderOffset.x, rider.holderOffset.y, rider.holderOffset.z);
    rider.holder.rotation.y = Math.PI; // 模型面向 +Z，电鸡车头朝 -Z
    rider.holder.rotation.order = 'YXZ';
    scooter.shield.visible = true;
  } catch (e) { console.warn('[city] rider load failed', e); rider = null; riderFallback.visible = true; }
  setLoader('加载 9 位 CC0 骨骼行人…', 0.72);
  let peopleModels = [];
  try { peopleModels = await loadPeople(undefined, { onProgress: (n, total) => setLoader(`加载骨骼行人 ${n}/${total}…`, 0.72 + 0.16 * n / total) }); } catch (e) { console.warn('[city] people load failed', e); }
  peds = createCityPedestrians(scene, city, peopleModels, { count: 40, seed: 20261218, collides: (x, z) => map.collides(x, z, 0.25) });
  traffic = createCityTraffic(scene, city, { count: 10, seed: 7 });

  // 雨层 1：远景细线（LineSegments，跟随相机循环；R5 加长并带风斜，等粗白竖线问题由近景层补厚度层次）
  const RN = 650;
  rainPos = new Float32Array(RN * 6); rainVel = new Float32Array(RN); rainLen = new Float32Array(RN);
  for (let i = 0; i < RN; i++) {
    const x = (Math.random() - 0.5) * 46, z = (Math.random() - 0.5) * 46, y = Math.random() * 22;
    rainLen[i] = 0.7 + Math.random() * 0.85;
    rainPos[i * 6] = x; rainPos[i * 6 + 1] = y; rainPos[i * 6 + 2] = z;
    rainPos[i * 6 + 3] = x + rainLen[i] * 0.17; rainPos[i * 6 + 4] = y - rainLen[i]; rainPos[i * 6 + 5] = z;
    rainVel[i] = 15 + Math.random() * 9;
  }
  const rainGeo = new THREE.BufferGeometry(); rainGeo.setAttribute('position', new THREE.BufferAttribute(rainPos, 3));
  rainLines = new THREE.LineSegments(rainGeo, new THREE.LineBasicMaterial({ color: 0x93a8cc, transparent: true, opacity: 0.21, depthWrite: false }));
  rainLines.frustumCulled = false; rainLines.visible = false; scene.add(rainLines);
  // 雨层 2：近景斜雨幕——实例化窄条（自带竖向渐隐 + 横向柔边），有粗细长短差异与斜切，不再是一排等粗竖线
  const rainStreakTex = (() => {
    const c = document.createElement('canvas'); c.width = 32; c.height = 128; const g = c.getContext('2d');
    const gr = g.createLinearGradient(0, 0, 0, 128);
    gr.addColorStop(0, 'rgba(220,232,255,0)'); gr.addColorStop(.16, 'rgba(220,232,255,.55)'); gr.addColorStop(.5, 'rgba(236,242,255,.95)'); gr.addColorStop(.84, 'rgba(210,226,255,.45)'); gr.addColorStop(1, 'rgba(210,226,255,0)');
    g.fillStyle = gr; g.fillRect(5, 0, 22, 128);
    g.globalCompositeOperation = 'destination-in';
    const gh = g.createLinearGradient(0, 0, 32, 0); gh.addColorStop(0, 'rgba(0,0,0,0)'); gh.addColorStop(.5, 'rgba(0,0,0,1)'); gh.addColorStop(1, 'rgba(0,0,0,0)');
    g.fillStyle = gh; g.fillRect(0, 0, 32, 128);
    const t = new THREE.CanvasTexture(c); return t;
  })();
  const RN2 = 340;
  const nearItems = [];
  for (let i = 0; i < RN2; i++) nearItems.push({ x: (Math.random() - 0.5) * 22, y: 1 + Math.random() * 14, z: (Math.random() - 0.5) * 22, vel: 11 + Math.random() * 8, len: 0.70 + Math.random() * 0.85, w: 0.010 + Math.random() * 0.018 });
  const rainNearGeo = new THREE.PlaneGeometry(1, 1);
  rainNear = new THREE.InstancedMesh(rainNearGeo, new THREE.MeshBasicMaterial({ map: rainStreakTex, transparent: true, opacity: 0, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false, side: THREE.DoubleSide }), RN2);
  rainNear.frustumCulled = false; rainNear.visible = false; rainNear.name = 'rain-near'; scene.add(rainNear);
  rainNearData = { items: nearItems, dummy: new THREE.Object3D() };
  // 雨层 3：地面雨滴涟漪/水花（实例化圆环，扩散渐隐；只落在车头前方路面）
  const rippleTex = (() => {
    const c = document.createElement('canvas'); c.width = c.height = 128; const g = c.getContext('2d');
    g.strokeStyle = 'rgba(255,255,255,.95)'; g.lineWidth = 7; g.beginPath(); g.arc(64, 64, 44, 0, 6.283); g.stroke();
    g.strokeStyle = 'rgba(255,255,255,.45)'; g.lineWidth = 3.5; g.beginPath(); g.arc(64, 64, 28, 0, 6.283); g.stroke();
    let sr0 = 6611; const r = () => { sr0 = (sr0 * 1664525 + 1013904223) >>> 0; return sr0 / 4294967296; };
    for (let i = 0; i < 8; i++) { const a = r() * 6.283, d = 46 + r() * 12; g.fillStyle = 'rgba(255,255,255,.8)'; g.beginPath(); g.arc(64 + Math.cos(a) * d, 64 + Math.sin(a) * d, 2 + r() * 2.4, 0, 6.283); g.fill(); }
    const t = new THREE.CanvasTexture(c); return t;
  })();
  const SN = 84;
  const splashItems = [];
  for (let i = 0; i < SN; i++) splashItems.push({ x: (Math.random() - .5) * 20, z: (Math.random() - .5) * 20, age: Math.random() * 0.5, life: 0.38 + Math.random() * 0.3, maxR: Math.random() * 0.28 });
  const splashMesh = new THREE.InstancedMesh(new THREE.PlaneGeometry(1, 1), new THREE.MeshBasicMaterial({ map: rippleTex, transparent: true, opacity: 0, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false }), SN);
  splashMesh.frustumCulled = false; splashMesh.visible = false; splashMesh.name = 'rain-ripples'; splashMesh.renderOrder = 3; scene.add(splashMesh);
  splashFx = { mesh: splashMesh, items: splashItems, dummy: new THREE.Object3D(), col: new THREE.Color() };

  // 后处理
  composer = new EffectComposer(renderer);
  composer.setPixelRatio(dpr); composer.setSize(window.innerWidth, window.innerHeight);
  renderPass = new RenderPass(scene, camera);
  ssrPass = new SSRPass({ renderer, scene, camera, width: Math.round(window.innerWidth * dpr), height: Math.round(window.innerHeight * dpr), selects: map.ssrSelects });
  ssrPass.opacity = 0.4; ssrPass.maxDistance = 85; ssrPass.thickness = 0.035; ssrPass.blur = true; ssrPass.fresnel = true;
  // SSR 步数封顶：默认对角线像素数（~1600 步）对集成显卡过重，128 步已足够路面/湿地的反射拖尾
  const SSR_STEPS = Math.max(24, parseInt(params.get('ssrsteps') || '128', 10) || 128);
  const capSsrSteps = () => { if (ssrPass && ssrPass.ssrMaterial) { ssrPass.ssrMaterial.defines.MAX_STEP = SSR_STEPS; ssrPass.ssrMaterial.needsUpdate = true; } };
  capSsrSteps();
  gtaoPass = new GTAOPass(scene, camera, window.innerWidth, window.innerHeight);
  gtaoPass.output = GTAOPass.OUTPUT.Default; gtaoPass.blendIntensity = 0.82;
  gtaoPass.updateGtaoMaterial({ radius: 1.15, distanceExponent: 1.35, thickness: 1.2, scale: 1.05, samples: 12, distanceFallOff: 1.0 });
  gtaoPass.updatePdMaterial({ lumaPhi: 8, depthPhi: 2, normalPhi: 3, radius: 6, radiusExponent: 1.7, rings: 2, samples: 8 });
  const origGtaoSetSize = gtaoPass.setSize.bind(gtaoPass);
  gtaoPass.setSize = (w, h) => origGtaoSetSize(Math.max(1, Math.round(w * 0.5)), Math.max(1, Math.round(h * 0.5)));
  // GTAO 的 GBuffer 渲染只保留实体几何：隐藏天空球、雨线、叠加提示与无深度写入的透明面片（同经典成品线做法）
  const baseRenderOverride = gtaoPass.renderOverride.bind(gtaoPass);
  gtaoPass.renderOverride = (r, overrideMaterial, renderTarget, clearColor, clearAlpha) => {
    const hidden = [];
    const hide = (o) => { if (o && o.visible) { o.visible = false; hidden.push(o); } };
    hide(sky); hide(rainLines);
    scene.traverse(o => {
      if (!o.visible) return;
      if (o.isSprite) hide(o);
      else if (o.isLine || o.isPoints) hide(o);
      else if (o.isMesh && o.material) {
        const ms = Array.isArray(o.material) ? o.material : [o.material];
        if (ms.some(m => m.transparent && !m.depthWrite)) hide(o);
      }
    });
    const prevAuto = r.shadowMap.autoUpdate;
    r.shadowMap.autoUpdate = false;
    baseRenderOverride(r, overrideMaterial, renderTarget, clearColor, clearAlpha);
    r.shadowMap.autoUpdate = prevAuto;
    hidden.forEach(o => { o.visible = true; });
  };
  bloomPass = new UnrealBloomPass(new THREE.Vector2(window.innerWidth, window.innerHeight), 0.35, 0.68, 0.82);
  outputPass = new OutputPass();
  cleanPass = new ShaderPass(CleanShader);
  composer.addPass(renderPass); composer.addPass(ssrPass); composer.addPass(gtaoPass); composer.addPass(cleanPass); composer.addPass(bloomPass); composer.addPass(outputPass);
  capSsrSteps();
  const origSsrSetSize = ssrPass.setSize.bind(ssrPass);
  ssrPass.setSize = (w, h) => { origSsrSetSize(w, h); capSsrSteps(); };

  const qParam = params.get('quality');
  let q = ['movie', 'balanced', 'fast'].includes(qParam) ? qParam : (state.lite || software ? 'fast' : 'movie');
  if (params.get('ssr') === '0' && q === 'movie') q = 'balanced';
  applyQuality(q);
  if (params.get('dpr')) setupResize(); else setupResize();
  // 初始时段
  const tParam = LOOKS[params.get('time')] ? params.get('time') : 'day';
  placeHeroAt(START_S, 6.9);
  applyLook(tParam);
  miniCtx = $('minimap').getContext('2d');
  bindInput();
  // 首次手势解锁音频（浏览器自动播放策略）；点击「开始兜风」时 startRide 也会再调一次
  const unlockCityAudio = () => { try { audio.start(); refreshAudioUi(); } catch (e) {} };
  window.addEventListener('pointerdown', unlockCityAudio, { once: true, passive: true });
  window.addEventListener('keydown', unlockCityAudio, { once: true });
  refreshAudioUi();
  setMode(state.mode);
  if (state.mode === 'challenge') syncModeLabels();

  // 预热一帧
  updateFx(0, 0); updateCamera(0.016); updateHud(true); snapCamera(); updateCamera(0.016);
  if (!state.lite) { try { renderFrame(0.016, true); } catch (e) { console.warn('[city] first render failed', e); } }

  document.querySelectorAll('.overlay').forEach(el => { const hid = el.classList.contains('hidden'); el.inert = hid; el.setAttribute('aria-hidden', String(hid)); });
  for (const id of ['city-dialogue', 'city-event', 'photo-ui']) { const el = $(id); if (el && el.classList.contains('hidden')) { el.inert = true; el.setAttribute('aria-hidden', 'true'); } }
  document.querySelectorAll('#cli-mode .chip, #cli-time .chip, #pause-time .chip').forEach(c => c.setAttribute('aria-pressed', String(c.classList.contains('active'))));
  document.body.classList.toggle('mode-free', state.mode === 'free');
  document.body.classList.toggle('mode-challenge', state.mode === 'challenge');
  setLoader('就绪', 1);
  await new Promise(r => setTimeout(r, 80));
  $('loader').classList.add('hidden');
  showOverlay('start-screen', true);
  state.ready = true;
  window.__city = {
    ready: true, version: '0.3.0',
    start: () => startRide(), restart: () => { startRide(); }, backToStart,
    setMode(m) { return setMode(m === 'challenge' ? 'challenge' : 'free'); },
    getMode: () => state.mode,
    setTime(key) { if (LOOKS[key]) applyLook(key); return state.time; },
    getTime: () => state.time,
    setQuality(q) { if (['movie', 'balanced', 'fast'].includes(q)) applyQuality(q); return state.quality; },
    getQuality: () => state.quality,
    teleport(s, lat = 6.9) { placeHeroAt(s, lat); applyLook(state.time); updateFx(0, 0); updateCamera(0.016); updateHud(true); snapCamera(); updateCamera(0.016); return this.getState(); },
    setInput(o = {}) { Object.assign(input, o); },
    key(name, on) { if (on) pressed.add(name); else pressed.delete(name); },
    setCollisions(v) { state.collisions = !!v; },
    pause() { if (state.phase === 'playing' && !state.paused) togglePause(true); return state.paused; },
    resume() { if (state.paused) togglePause(false); return state.paused; },
    togglePause() { togglePause(); return state.paused; },
    askExit() { askExit(); return state.confirmOpen; },
    closeConfirm() { closeConfirm(); return state.confirmOpen; },
    resetToRoute() { if (state.phase === 'playing') resetToRoute(); return this.getState(); },
    roadNames() { const s = new Set(); for (const b of city.segBounds) s.add(b.name); return [...s]; },
    offRouteForTest(s = 800, lat = 40) { const p = sampleRoute(city, s); hero.x = p.x + p.rx * lat; hero.z = p.z + p.rz * lat; hero.s = s; hero.lat = lat; hero.offRoute = Math.abs(lat) > 17; if (heroRoot) heroRoot.position.set(hero.x, 0, hero.z); updateHud(true); return this.getState(); },
    setElapsed(sec) { state.elapsed = Math.max(0, Number(sec) || 0); state.encounterNext = Math.max(state.encounterNext || 0, state.elapsed + 30); updateHud(true); return state.elapsed; },
    interactStop: () => interactStop(),
    chooseDialogue: (c) => chooseDialogue(c === undefined ? 1 : c),
    closeDialogue: () => closeDialogue(),
    horn: () => playHorn(),
    audioState: () => audio.state(),
    audioStart: async () => { try { await audio.start(); refreshAudioUi(); } catch (e) {} return audio.state(); },
    toggleMute: () => { const m = audio.toggleMute(); refreshAudioUi(); return m; },
    toggleMusic: () => { const on = audio.toggleMusic(); refreshAudioUi(); return on; },
    cycleView: () => cycleView(),
    setView: (v) => setView(v),
    getView: () => state.view,
    togglePhoto: () => togglePhoto(),
    setPhoto: (on) => setPhotoMode(on),
    photoOrbit: (dx, dy) => photoOrbit(dx, dy),
    photoZoom: (d) => photoZoom(d),
    photoCapture: () => photoCapture(),
    triggerEncounter: (id) => triggerEncounter(id),
    chooseEncounter: (i) => chooseEncounter(i === undefined ? 0 : i),
    getInteractions: () => ({ view: state.view, hornCount: state.hornCount || 0, photoOn: state.photoOn, photoCount: state.photoCount || 0, photo: { az: +state.photoAz.toFixed(3), el: +state.photoEl.toFixed(3), dist: +state.photoDist.toFixed(2) }, dialogue: state.dialogue ? { stop: state.dialogue.stop.id, asked: !!state.dialogue.asked, line: state.dialogue.stop.line, reply: state.dialogue.stop.reply } : null, encounter: state.encounter ? { id: state.encounter.id, title: state.encounter.title, choices: [...state.encounter.choices] } : null, encounters: state.encounters.map(e => ({ ...e })), encounterNext: +state.encounterNext.toFixed(1), heroVisible: heroRoot ? heroRoot.visible : null }),
    collectibles: () => ({ stamps: [...state.stamps], stops: [...state.stops], stampTotal: CITY_STAMPS.length, stopTotal: CITY_STOPS.length, prompt: state.prompt ? state.prompt.id : null, returning: !!state.returning }),
    getResult() { return state.result ? JSON.parse(JSON.stringify(state.result)) : null; },
    getBest() { return loadBest(); },
    resetBest() { try { localStorage.removeItem(BEST_KEY); } catch (e) {} return true; },
    finish() { placeHeroAt(city.total - 39, 6.9); finishRide(); },
    renderNow() { renderFrame(0.016, true); return true; },
    renderFrame: (dt = 0.016) => renderFrame(dt, true),
    stats() { return { fps: frames.fps, calls: frames.calls, tris: frames.tris, renderer: glInfo, software, lite: state.lite, quality: state.quality, time: state.time, phase: state.phase, paused: state.paused, mode: state.mode, autoDegraded: !!state.autoDegraded }; },
    getState() { return { phase: state.phase, time: state.time, quality: state.quality, paused: state.paused, confirmOpen: state.confirmOpen, mode: state.mode, reducedMotion: state.reducedMotion, turn: state.turn || null, elapsed: +state.elapsed.toFixed(2), speedKmh: +(hero.speed * 3.6).toFixed(1), s: +hero.s * 1, total: +city.total.toFixed(1), lateral: +hero.lat.toFixed(2), offRoute: hero.offRoute, road: roadNameAt(city, hero.s), x: +hero.x.toFixed(1), z: +hero.z.toFixed(1), heading: +hero.heading.toFixed(3), offRouteLimit: 168, stamps: [...state.stamps], stops: [...state.stops], returning: !!state.returning, prompt: state.prompt ? state.prompt.id : null, view: state.view, photoOn: state.photoOn, photoCount: state.photoCount || 0, hornCount: state.hornCount || 0, dialogue: state.dialogue ? state.dialogue.stop.id : null, encounter: state.encounter ? state.encounter.id : null, encounterCount: state.encounters.length, section: citySection(hero.s), audioOn: state.audioOn }; },
    cityInfo() { return { ...map.info(), ssrSelects: map.ssrSelects.map(o => o.name), ssrEnabled: !!(ssrPass && ssrPass.enabled), gtaoEnabled: !!(gtaoPass && gtaoPass.enabled), ssrOpacity: ssrPass ? ssrPass.opacity : 0 }; },
    peopleInfo() { return peds.info(); },
    trafficInfo() { return traffic.info(); },
    codexInfo() { const c = loadCityCodex(); return { stamps: [...c.stamps], stops: [...c.stops], encounters: [...c.encounters], runs: c.runs || 0, totals: { stamps: CITY_STAMPS.length, stops: CITY_STOPS.length, encounters: ENCOUNTERS.length } }; },
    // 只读：内容池清单（自动化可达性验证用，不含位置之外的隐藏数据）
    contentInfo() {
      return {
        stamps: CITY_STAMPS.map(s => ({ id: s.id, s: s.s, name: s.name })),
        stops: CITY_STOPS.map(s => ({ id: s.id, s: s.s, name: s.name })),
        encounters: ENCOUNTERS.map(e => ({ id: e.id, title: e.title, choiceCount: (e.choices || []).length }))
      };
    },
    resetCodex() { try { localStorage.removeItem(CITY_CODEX_KEY); } catch (e) {} return loadCityCodex(); },
    // 暂停冻结取证：车流位置快照 / 雨线首顶点快照
    freezeSample() {
      const tv = traffic.items.slice(0, 3).map(it => +it.s.toFixed(3));
      const rp = rainPos ? [+rainPos[0].toFixed(3), +rainPos[1].toFixed(3), +rainPos[2].toFixed(3)] : null;
      const pd = peds.items.slice(0, 2).map(it => +it.holder.position.x.toFixed(3));
      return { trafficS: tv, rain: rp, pedsX: pd, elapsed: +state.elapsed.toFixed(2) };
    },
    riderInfo() { return rider ? { ...rider.stats, loaded: true } : { loaded: false }; },
    autoQualityInfo() { return { degraded: !!state.autoDegraded, from: state.autoDegradedFrom || null, to: state.autoDegradedTo || null, at: state.autoDegradedAt ?? null, fps: state.autoDegradedFps ?? null, threshold: CITY_AUTO_FPS, seconds: CITY_AUTO_SEC, current: state.quality }; },
    riderBones() { return rider ? Object.fromEntries(Object.entries(rider.bones).map(([k, b]) => [k, b ? b.name : null])) : {}; },
    setRiderOffset(k, arr) { if (rider && rider.offsets[k]) { rider.offsets[k] = arr.slice(0, 3); return true; } return false; },
    setRiderPose(o = {}) { if (!rider) return false; Object.assign(rider.offsets, o); return true; },
    setRiderYaw(deg) { if (rider) { rider.holder.rotation.y = deg * Math.PI / 180; return true; } return false; },
    setRiderPos(x, y, z) { if (rider) { rider.holder.position.set(x, y, z); return true; } return false; },
    heroFocus() { camSnap = true; snapCamera(); return true; },
    hud(v) { state.hideHud = v === false ? !state.hideHud : !!v; if (v === undefined) toggleHud(); else document.body.classList.toggle('hide-hud', state.hideHud); return state.hideHud; },
    getHud() { return { speed: soft('speed-num'), road: soft('route-road'), left: soft('route-left'), progress: soft('prog-pct'), pct: soft('prog-pct'), quality: soft('ride-quality'), kicker: soft('route-kicker'), timer: soft('ride-timer'), rating: soft('r-rating'), avg: soft('r-avg'), dist: soft('r-dist'), rtime: soft('r-time'), best: soft('result-best'), mode: state.mode, modeDesc: soft('mode-desc'), startBtn: soft('btn-start'), modeChip: soft('ride-mode'), resultVisible: !$('result-screen').classList.contains('hidden'), startVisible: !$('start-screen').classList.contains('hidden'), pauseVisible: !$('pause-screen').classList.contains('hidden'), confirmVisible: !$('confirm-screen').classList.contains('hidden'), hudHidden: ($('hud') ? $('hud').classList.contains('hidden') : true) || document.body.classList.contains('hide-hud') || ['start-screen', 'result-screen', 'pause-screen', 'confirm-screen'].some(id => $(id) && !$(id).classList.contains('hidden')), restoreVisible: (() => { const r = $('btn-restore-hud'); if (!r) return false; const cs = getComputedStyle(r); return cs.display !== 'none' && cs.visibility !== 'hidden'; })() }; },
    debugPose() { return rider ? { offsets: rider.offsets, holderRot: rider.holder.rotation.toArray(), holderPos: rider.holder.position.toArray(), joints: rider.debugJoints ? rider.debugJoints() : null } : null; },
    _passes: { gtaoPass, ssrPass, bloomPass, renderPass, outputPass, cleanPass },
    _objs: { peds, traffic, map, scene, camera, heroRoot, rider, sky, rainLines, rainNear, splashFx },
    setDebugCam(o) { debugCam = o ? { ox: o.ox ?? 0, oy: o.oy ?? 2.2, oz: o.oz ?? -5.5, lx: o.lx ?? 0, ly: o.ly ?? 1.0, lz: o.lz ?? 0 } : null; camSnap = true; return !!debugCam; }
  };
  lastHud = 0;
  let lastT = performance.now();
  function loop(now) {
    const raw = Math.max(0, (now - lastT) / 1000); lastT = now;
    const dt = Math.min(raw, 0.05);
    updatePhysics(dt);
    try { syncAudio(); } catch (e) { /* 音频异常不影响骑行 */ }
    if (!state.lite) renderFrame(dt, true);
    else { updateFx(dt, now / 1000); updateCamera(dt); updateHud(); }
    if (raw > 0) { fpsAcc += 1 / Math.max(raw, 0.0001); fpsCnt++; }
    statAcc += raw;
    if (statAcc > 0.5) {
      const statDt = statAcc; statAcc = 0;
      frames.fps = fpsCnt ? fpsAcc / fpsCnt : 0; fpsAcc = 0; fpsCnt = 0;
      checkCityAutoQuality(statDt);
    }
    if (window.__city) window.__city._tick = (window.__city._tick || 0) + 1;
    requestAnimationFrame(loop);
  }
  lastT = performance.now();
  requestAnimationFrame(loop);
  if (params.get('test') === '1') { startRide(); }
  if ('serviceWorker' in navigator && !params.has('nosw') && location.protocol.startsWith('http')) {
    navigator.serviceWorker.register('./sw.js').catch(() => {});
  }
}

main().catch(err => fail(err && err.stack ? err.stack : err));