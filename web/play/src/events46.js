// Web 成品线扩展事件库：把需求第 7 章的 46 个事件补齐（M1 配置源只提供 12 个），并追加 12 个季节/天气/时段事件（共 58 个）；
// 2026-12-20 生态与体量补强：再追加 22 个深圳下班路事件（T11–T15 / R09–R11 / W10–W12 / P13–P17 / A09–A10 / F12–F15），合计 80 个。
// 2026-12-20 内容深度补强：再追加 20 个事件（T16–T19 / R12–R13 / W13–W15 / P18–P23 / A11–A12 / F16–F18），合计 100 个；
// 每个新事件都带 1 条独立事件见闻，事件见闻 45→65 条。
// 结构与 game/Assets/Config/Events/*.json 对齐：id/name/category/categoryLabel/trigger/feedback/choices/durationSeconds。
const CAT = { traffic: '交通类', rule: '规则类', weather: '天气类', people: '人物类', accident: '意外类', scenery: '风景类' };
const mk = (id, name, category, trigger, desc, choices) => ({
  id, name, category, categoryLabel: CAT[category],
  trigger: { conditions: Array.isArray(trigger) ? trigger : [trigger] },
  feedback: { subtitle: desc },
  ...(choices ? {
    durationSeconds: 6.0,
    choices: choices.map(([label, consequence], i) => ({ id: `${id}-C${i + 1}`, label, consequence }))
  } : {}),
  webExtended: true
});

// 46 个新增事件（12 个 M1 事件来自 game/Assets/Config/Events，共 58 个）
export const EXTRA_EVENTS = {
  T05: mk('T05', '公交车进站，乘客下车横穿', 'traffic', 'S2 公交站', '公交车进站挡住去路，下车乘客从车头前横穿。', [
    ['减速让行', '停在站台前等乘客过完，损失一点时间'],
    ['鸣笛提醒', '按喇叭提醒，乘客被吓一跳嘟囔两句'],
    ['绕到左侧', '借机动车道绕过公交车，贴着车流走']
  ]),
  T06: mk('T06', '开门杀', 'traffic', 'S2 / S4 路边停车', '路边停车位有车门正在打开，留出的缝隙很窄。', [
    ['保持距离', '提前留出一米，安全通过'],
    ['贴太近', '车门突然弹开，被撞个正着']
  ]),
  T07: mk('T07', '共享单车堆占道', 'traffic', 'S2 地铁口', '地铁口停了一排共享单车，横七竖八占住非机动车道。', [
    ['绕行', '从车堆外侧绕过去'],
    ['帮忙挪一辆', '把挡路的车挪到线内，耽误一点时间']
  ]),
  T08: mk('T08', '快递三轮堵在窄巷', 'traffic', 'S5 城中村窄巷', '一辆快递三轮停在窄巷正中间卸货，只留一条侧缝。', [
    ['等一会儿', '等小哥卸完这一车，损失一点时间'],
    ['从侧面挤', '硬挤过去，车把蹭了三轮一下'],
    ['帮把手', '搭把手搬两箱，小哥连声道谢']
  ]),
  T09: mk('T09', '摩的在地铁口招揽', 'traffic', 'S2 / S5 地铁口', '几个摩的师傅蹲在地铁口招揽生意，冲你喊“靓仔搭车不”。', [
    ['聊两句', '“下班啦？慢点骑。” 你笑了笑'],
    ['无视路过', '拧把往前走，各走各的']
  ]),
  T10: mk('T10', '鬼探头', 'traffic', 'S2 / S4 停着的车缝', '路边停着的车缝里，突然窜出一个低头看手机的人。', [
    ['减速预判', '提前把速度压下来，贴着对方身边停下'],
    ['加速通过', '想抢在对方前面穿过去，差点撞上']
  ]),

  R03: mk('R03', '闯红灯被电子警察抓拍', 'rule', '任何路口闯红灯', '红灯还亮着，电子警察的补光灯一闪。', null),
  R04: mk('R04', '误入一级限行区', 'rule', 'S4 步行街入口', '前面就是电子市场步行街，一级限行区，电动自行车全天禁行。', [
    ['掉头绕路', '掉头绕行侧路，多花一点时间'],
    ['下车推行', '关掉电门，推着车慢慢走过去']
  ]),
  R07: mk('R07', '头盔 / 车牌检查', 'rule', 'S3 / S5 随机', '路边执勤的师傅抬手示意你靠边，例行检查头盔和车牌。', null),
  R08: mk('R08', '后座载人', 'rule', '同事顺路搭车', '同事发来消息：“顺路带我一程呗？”', [
    ['答应', '省下同事打车钱，但被拦会罚 50'],
    ['拒绝', '“今天不顺路”，自己骑回家']
  ]),

  W02: mk('W02', '积水路段', 'weather', '暴雨后 S5', '巷口低洼处积了一大片水，看不清底下有多深。', [
    ['慢速通过', '慢慢趟过去，鞋边溅了点水'],
    ['下车推', '关电推过去，稳是稳，就是慢'],
    ['硬冲', '拧到底冲过去，电机抖了两下']
  ]),
  W03: mk('W03', '台风前大风', 'weather', '特定天气局', '台风前的大风一阵一阵，横风把车往路边推。', null),
  W04: mk('W04', '回南天', 'weather', '特定天气局', '回南天，地砖和墙面都在冒汗，刹车得提前。', null),
  W05: mk('W05', '烈日高温', 'weather', '夏季特定局', '太阳还没落山，电池被晒得发烫，极速掉了。', null),
  W06: mk('W06', '雷暴', 'weather', '随机', '闪电劈开天幕，路灯闪了两下灭了，视野一下暗下来。', null),

  P01: mk('P01', '外卖骑手求助', 'people', 'S2 / S3 随机', '一个外卖骑手车坏了，求你帮忙把这一单捎到前面路口。', [
    ['帮送一单', '绕路帮忙送餐，收到跑腿费和一声谢谢'],
    ['拒绝', '“我也赶时间”，各走各的']
  ]),
  P02: mk('P02', '同事消息（约夜宵）', 'people', '随机', '同事发消息：“到家没？晚点城中村烧烤走一个？”', [
    ['答应', '“等我到家！” 心情一下轻了'],
    ['拒绝', '“今天太累了”，有点失落']
  ]),
  P03: mk('P03', '房东催租', 'people', 'S5 城中村', '房东发来消息：“这个月房租方便转一下吗？”', [
    ['立刻转', '先把房租转了，踏实'],
    ['说明天', '“明天发工资转”，心里有点过意不去']
  ]),
  P04: mk('P04', '肠粉摊', 'people', 'S5 城中村巷口', '巷口肠粉摊冒着热气，老板问：“靓仔，食咩？”', [
    ['来一份（8 元）', '热腾腾的鸡蛋肠粉，心态 +15'],
    ['不买', '晚安，回家睡觉']
  ]),
  P05: mk('P05', '修车铺', 'people', 'S5 城中村', '村口修车铺还亮着灯，师傅抬头问：“换电还是修车？”', [
    ['换电（10 元）', '电量回满，心里踏实'],
    ['修车（8 元）', '紧一紧刹车、打足气'],
    ['聊两句', '听师傅讲了几句这条街的故事']
  ]),
  P06: mk('P06', '迷路游客问路', 'people', 'S3 / S4', '一个游客举着手机问路：“请问深圳湾公园怎么走？”', [
    ['指路', '给他指了方向，他连声道谢'],
    ['无视', '掏出耳机装作没听见']
  ]),
  P07: mk('P07', '街头艺人 / 直播', 'people', 'S4 商业街', '街口有个年轻人支着补光灯直播唱歌，里三层外三层围着。', [
    ['停下看一会儿', '听着听着，忘了时间，回家晚了一点'],
    ['路过', '从人群边上绕过去']
  ]),
  P08: mk('P08', '代驾 / 醉汉', 'people', 'S4 / S5 深夜', '一个喝多了的哥们扶着路边栏杆，手机掉在地上。', [
    ['绕开', '“不好意思借过”，加快脚步'],
    ['帮一把', '帮他捡起手机，扶到路边坐下']
  ]),
  P09: mk('P09', '小孩追球冲出', 'people', 'S5 城中村', '一个皮球滚到巷子中间，一个小孩跟着追了出来。', [
    ['急刹', '一把捏死刹车，在小孩面前停住'],
    ['加速', '想抢过去，结果带倒了小孩']
  ]),
  P10: mk('P10', '老人慢慢走', 'people', 'S5 城中村', '一位老人拎着菜慢慢走在巷子中间，没有听见身后的车声。', [
    ['耐心等', '慢慢跟在后面，等他侧身让路'],
    ['绕行', '从旁边挤过去，差点蹭到菜篮子']
  ]),

  A01: mk('A01', '爆胎 / 掉链', 'accident', '随机（车况差时概率上升）', '后轮“啪”的一声，车身一歪——爆胎了。', null),
  A02: mk('A02', '电池没电', 'accident', '电量归零', '电表掉到 0，电机嗡地一声停了。', null),
  A03: mk('A03', '手机没电', 'accident', '电量低', '手机只剩 1%，导航黑屏，接下来只能看路牌了。', null),
  A04: mk('A04', '撞到外卖箱，餐洒了', 'accident', 'T 类碰撞', '追尾了前面骑手的外卖箱，汤汤水水洒了一地。', null),
  A06: mk('A06', '停放时被刮', 'accident', 'S2 / S5 停车', '车停在路边，回来时发现侧板多了一道长长的划痕。', null),

  F03: mk('F03', '海湾与跨海大桥', 'scenery', 'S3 特定位置', '楼宇缝隙尽头，海湾和跨海大桥亮起一串灯。', null),
  F04: mk('F04', '城中村“一线天”与晾衣杆', 'scenery', 'S5 城中村', '握手楼之间只露出一线天，竹竿上晾着的衣服在风里晃。', null),
  F05: mk('F05', '深夜肠粉摊的热气', 'scenery', 'S5 深夜局', '肠粉摊蒸笼掀开，一团白汽腾腾升起。', null),
  F06: mk('F06', '雨后彩虹', 'scenery', '暴雨后', '雨停了一会儿，楼缝之间挂着一道淡淡的彩虹。', null),

  // ===== 四季 / 全天候追加 12 事件（春木棉、夏雷雨与凤凰木、秋晴空与簕杜鹃、冬湿冷与打边炉；雨天白线、回南天刹车、雨天卖伞、糖炒栗子） =====
  W07: mk('W07', '午后雷阵雨', 'weather', '夏季晴/多云白天', '刚才还晒得发烫，转眼乌云压过来，豆大的雨点砸在车把上。', null),
  W08: mk('W08', '台风白色预警', 'weather', '夏秋台风季', '手机弹出台风白色预警，沿街商铺开始收棚，风一阵紧过一阵。', null),
  W09: mk('W09', '冬日湿冷海风', 'weather', '冬季', '冬天不下雪，海风裹着湿气往领口里钻，手指有点僵。', null),
  A07: mk('A07', '雨天白线打滑', 'accident', '雨天 / 积水路面', '斑马线白漆一沾水像抹了油，后轮轻轻摆了一下。', [
    ['稳住车把，轻点后刹', '车身晃了一下稳住，慢慢压过白线'],
    ['一把捏死后刹', '后轮横着甩出去，连人带车摔在白线旁']
  ]),
  A08: mk('A08', '回南天刹车发软', 'accident', '春季回南天', '潮气钻进刹车线管，第一下捏闸有点软。', null),
  P11: mk('P11', '雨天卖伞阿婆', 'people', '雨天 S2 / S4 / S5', '地铁口阿婆举着一排透明塑料伞，冲你喊：“靓仔，十蚊一把。”', [
    ['买一把（10 元）', '伞柄还带着阿婆手心的温度'],
    ['摆摆手', '雨点顺着帽檐往下滴，你继续往前骑']
  ]),
  P12: mk('P12', '秋夜糖炒栗子', 'people', '秋冬傍晚 / 夜间 S3–S5', '路口糖炒栗子的锅冒着焦糖香，纸袋在灯下泛着油光。', [
    ['来一袋（8 元）', '热乎乎的栗子，把秋夜的风都压下去了'],
    ['闻闻味儿就走', '闻了两口香气，继续往回赶']
  ]),
  F07: mk('F07', '木棉花开', 'scenery', '春季晴天', '木棉不知什么时候开了，一树橙红砸在灰白的楼群之间。', null),
  F08: mk('F08', '凤凰花开', 'scenery', '夏季晴天', '凤凰木烧了一树红，蝉声把午后的路拉得很长。', null),
  F09: mk('F09', '秋日晴空', 'scenery', '秋季晴天', '秋天的深圳难得通透，远处的梧桐山轮廓清清楚楚。', null),
  F10: mk('F10', '簕杜鹃爬满阳台', 'scenery', '春秋 S4 / S5', '城中村的阳台被簕杜鹃压弯了腰，紫红一片从防盗网里溢出来。', null),
  F11: mk('F11', '冬夜打边炉', 'scenery', '冬季夜晚 S5', '巷口打边炉的蒸汽糊了半条街，玻璃窗上全是水汽。', null),

  // ===== 2026-12-20 生态与体量补强：22 个新事件（交通 5 / 规则 3 / 天气 3 / 人物 5 / 意外 2 / 风景 4） =====
  T11: mk('T11', '洒水车慢行', 'traffic', 'S1–S3 晴/多云白天', '前面一辆洒水车哼着曲子慢慢靠边喷水，水雾扫过整条非机动车道。', [
    ['靠边等水车过去', '你在路沿停下，等水雾散开再走，裤脚保住了'],
    ['加速从水雾里穿过去', '水点打湿半边身子，凉快是凉快，鞋也湿了']
  ]),
  T12: mk('T12', '巷口倒车的外卖车', 'traffic', 'S4 / S5 巷口', '巷口一辆外卖电动车正倒着退出来，车尾箱几乎堵住半条巷子。', [
    ['捏闸等它倒完', '你停在巷口等了几秒，小哥探头说了声不好意思'],
    ['侧身从缝里挤过去', '车把蹭到后视镜，两边都晃了一下']
  ]),
  T13: mk('T13', '通勤大巴并线', 'traffic', 'S3 辅道', '一辆通勤大巴打着右转灯缓缓向辅道并线，车身把后视镜整个挡住了。', [
    ['减速让大巴先并进来', '你松了电门，大巴并进来时司机冲你抬了抬手'],
    ['贴着车尾抢过去', '大巴车尾几乎擦着你的车把，后背一阵发凉'],
    ['长按喇叭提醒', '喇叭响了两声，大巴犹豫了一下，还是并了进来']
  ]),
  T14: mk('T14', '天桥下的短隧道', 'traffic', 'S3 天桥下穿', '下了天桥就是一段短隧道，洞口的白光刺得人眯眼，里面的回声把电机声放大了。', [
    ['开灯减速进洞', '车灯照亮了隧道壁上的反光条，回声一路跟着你'],
    ['直接冲进去', '眼睛花了一瞬，出来才看清前面的减速带']
  ]),
  T15: mk('T15', '前车急刹', 'traffic', 'S2 / S3', '前面的电动车突然一把急刹，后座绑着的纸箱往前一栽。', [
    ['跟着急刹', '你一把捏住刹车，两车之间只剩半个车轮的距离'],
    ['猛打方向绕开', '车头一歪从旁边擦过去，后轮在标线上打了个滑']
  ]),

  R09: mk('R09', '越线停车', 'rule', '路口停止线', '红灯亮着，你的前轮已经压过了白色停止线，路口的志愿者举起了小旗。', [
    ['往后倒回线内', '你蹬着地把车退回线内，旁边的人冲你点点头'],
    ['装作没看见', '志愿者走过来敲了敲你的车把：“往后退一点。”']
  ]),
  R10: mk('R10', '夜行开灯', 'rule', '入夜 / 深夜', '天黑了，你的车灯还没开，前面保安亭的师傅冲你指了指车头。', null),
  R11: mk('R11', '车把挂物', 'rule', 'S2 / S4', '车把上挂着三袋菜和一箱快递，转弯时车把沉得发飘。', [
    ['把东西挪进车筐放稳', '你靠边把袋子重新码好，车把一下轻了'],
    ['就这么慢慢骑', '转弯时袋子甩来甩去，车头总是不听使唤']
  ]),

  W10: mk('W10', '秋老虎', 'weather', '秋季晴/多云白天', '秋老虎发威，柏油路面蒸起一层晃眼的热浪。', null),
  W11: mk('W11', '穿堂风', 'weather', '春/夏 傍晚', '一阵穿堂风从楼缝里灌下来，路边的共享单车倒了一排。', null),
  W12: mk('W12', '寒潮夜雨', 'weather', '冬季夜晚', '冷空气到了，雨丝细得像雾，手套很快湿透。', null),

  P13: mk('P13', '广场舞阿姨', 'people', 'S2 / S4 夜晚', '小广场上音响开得震天响，领舞的阿姨冲你招手：“靓仔，跳一曲再走啊！”', [
    ['停下来看一会儿', '你靠在车边看了半支舞，阿姨们转圈时冲你笑'],
    ['摆摆手继续赶路', '你笑了笑拧动电门，音响声落在身后']
  ]),
  P14: mk('P14', '村口象棋', 'people', 'S5 傍晚 / 夜晚', '村口榕树下两个阿伯杀得正酣，棋盘边围了一圈人，一个阿伯抬头让你评评理。', [
    ['凑过去看两眼', '你支了一招，红方阿伯一拍大腿：“后生仔会下棋！”'],
    ['笑笑骑过', '“观棋不语真君子。”阿伯冲你背影喊了一句']
  ]),
  P15: mk('P15', '便利店的小灯牌', 'people', 'S4 / S5 夜晚', '便利店门口，夜班店员正踮脚挂“关东煮”的小灯牌，差一点点够不着。', [
    ['搭把手帮她挂好', '灯牌挂正了，暖黄的灯把门口照得像个小太阳'],
    ['按了两下喇叭走开', '店员回头看了一眼，又踮起了脚']
  ]),
  P16: mk('P16', '代驾师傅', 'people', 'S4 / S5 深夜', '路边一个代驾师傅折叠车收得飞快，冲你点点头：“同行啊？今晚单多不多？”', [
    ['回一句“快收工了”', '“那敢情好，早点回家睡觉。”他跨上折叠车先走了'],
    ['点点头继续骑', '你们在路口分开，各自汇入夜色']
  ]),
  P17: mk('P17', '收摊的肠粉摊', 'people', 'S5 深夜', '巷口肠粉摊开始收摊，老板刮干净最后一点米浆，问你要不要带走一份收尾的。', [
    ['来一份收尾的（6 元）', '最后一份鸡蛋肠粉，老板多淋了一勺豉油'],
    ['让老板早点收工', '“好嘞，你也慢点骑。”老板拉下了卷闸门']
  ]),

  A09: mk('A09', '导航卡死', 'accident', 'S2 / S3 路口', '手机导航突然卡死在路口，箭头原地打转，语音也没声了。', [
    ['靠边停车重新打开导航', '你停在树荫下重启了导航，路线重新规划好了'],
    ['凭记忆往前骑', '你凭着记忆拐进辅道，差点骑过头']
  ]),
  A10: mk('A10', '雨衣卷进后轮', 'accident', '雨天', '雨衣下摆被风掀起，一角卷进了后轮，裤腿被拽得生疼。', [
    ['停车把雨衣拽出来', '你靠边停稳，把雨衣下摆重新掖好，裤脚湿了一截'],
    ['硬蹬着继续骑', '后轮“咯噔”一声，雨衣撕开一道口子，人也差点摔倒']
  ]),

  F12: mk('F12', '深圳湾晚霞', 'scenery', '黄昏 / 蓝调 晴或多云', '骑上天桥，远处深圳湾的天空烧起了半场晚霞。', null),
  F13: mk('F13', '霓虹雨夜', 'scenery', '雨天 S4 / S5', '雨点落在水洼里，把霓虹招牌揉成一片晃动的光。', null),
  F14: mk('F14', '天台灯火', 'scenery', '深夜 S5', '抬头看，握手楼的天台上还亮着一排灯，有人在收衣服，有人在乘凉。', null),
  F15: mk('F15', '桥下光柱', 'scenery', '夜晚 S3', '立交桥墩下，一排路灯把光柱打在湿漉漉的路面上。', null),

  // ===== 2026-12-20 内容深度补强：20 个新事件（交通 4 / 规则 2 / 天气 3 / 人物 6 / 意外 2 / 风景 3）=====
  T16: mk('T16', '放学潮涌上辅道', 'traffic', 'S2 / S4 傍晚', '前面小学刚好放学，接孩子的家长和书包把辅道占去了一半。', [
    ['减速跟在家长后面', '你松了电门慢慢跟，一个小男孩回头冲你挥了挥手'],
    ['从人群缝隙穿过去', '车把擦过一个书包带，家长回头瞪了你一眼']
  ]),
  T17: mk('T17', '桥下突然掉头', 'traffic', 'S3 桥下', '桥墩阴影里，一辆网约车没打灯就突然掉头，车头正对过来。', [
    ['提前松电门让行', '你远远松开电门，网约车司机抬手示意了一下'],
    ['按喇叭抢过去', '喇叭响成一片，两车在桥下僵了半秒才错开']
  ]),
  T18: mk('T18', '快递车颠掉纸箱', 'traffic', 'S2 / S3 快递三轮', '前面快递三轮轧过减速带，一个纸箱“咚”地颠落在非机动车道上。', [
    ['按喇叭喊停小哥', '小哥刹住车跑回来，连声道谢，把纸箱重新码好'],
    ['绕开继续走', '你绕开纸箱往前骑，后视镜里小哥还没发现']
  ]),
  T19: mk('T19', '婚车车队缓行', 'traffic', 'S3 晚高峰', '一列扎着鲜花的婚车打着双闪慢慢开，把最右车道压得死死的。', [
    ['跟着车队耐心等', '你跟在婚车后面慢慢挪，头车还冲你比了个心'],
    ['找缝隙超过去', '你贴着婚车车头挤过去，被后车按了一长声喇叭']
  ]),

  R12: mk('R12', '头盔还挂在车把上', 'rule', '路口头盔检查', '路口执勤师傅冲你指了指车把——头盔还挂在那儿，忘了戴。', [
    ['靠边停车戴好头盔', '你停稳、扣好卡扣，师傅点了点头：“戴好再走。”'],
    ['低头装没看见', '你硬着头皮往前骑，身后传来一声哨响']
  ]),
  R13: mk('R13', '施工围挡临时封路', 'rule', 'S3 路口施工', '路口立起一排蓝色施工围挡，工人举着牌子示意非机动车从侧巷绕行。', [
    ['听指挥从侧巷绕行', '你拐进侧巷，多绕了两个路口才回到主路'],
    ['趁空档硬闯过去', '你从围挡缝里钻过去，被现场协管拦下教育了一番']
  ]),

  W13: mk('W13', '台风前商铺收棚', 'weather', '台风前预警', '风一阵紧过一阵，沿街店主忙着收遮阳棚，一块帆布被风掀得啪啪响。', [
    ['搭把手帮店主压住帆布', '你和店主一起把棚子收好，他塞给你一瓶水：“后生仔，好嘢！”'],
    ['按喇叭绕开', '你绕开收棚的人群，帆布在风里拍得猎猎作响']
  ]),
  W14: mk('W14', '下水道反涌', 'weather', '暴雨积水路段', '雨下得太急，路边井盖咕嘟咕嘟往外冒水，在路面顶起一道小水柱。', [
    ['绕开水柱走外侧', '你提前变到外侧，绕开那道浑黄的小水柱'],
    ['直接冲过去', '水花溅了一裤腿，鞋里瞬间灌满了水']
  ]),
  W15: mk('W15', '雨后积水里的倒影', 'weather', '雨后转多云 / 回南天', '雨停了一会儿，路面薄薄一层积水把整条街的灯和招牌都倒映了下来。', null),

  P18: mk('P18', '同事借雨衣', 'people', '雨天同路', '同路的同事没带伞，在公交站台下缩着脖子给你发消息：“你包里有雨衣吗？”', [
    ['把备用雨衣借给他', '你把包里的备用雨衣递过去，他千恩万谢地套上'],
    ['说自己也就这一件', '你回了句“我就一件”，对方的头像暗了下去']
  ]),
  P19: mk('P19', '巷口阿婆卖荔枝', 'people', '夏季 S5 傍晚', '巷口阿婆守着一筐带叶的糯米糍，见你骑过来，忙举起一袋：“靓仔，今日刚摘嘅！”', [
    ['来一袋（12 元）', '阿婆多抓了一把塞进袋子，荔枝还带着傍晚的凉气'],
    ['摆摆手往前走', '你冲阿婆笑笑，她收回手，把竹筐往阴凉处挪了挪']
  ]),
  P20: mk('P20', '修车摊老陈打气', 'people', 'S2 / S5 修车摊', '修车摊的老陈正蹲在地上补胎，抬头冲你的前轮努了努嘴：“气不太足喔。”', [
    ['打个气（2 元）', '你花两块钱把前后轮打足气，骑起来一下轻快了'],
    ['聊两句再走', '你蹲下来和老陈聊了几句，他说这条街的铺租又涨了']
  ]),
  P21: mk('P21', '环卫阿姨的三轮', 'people', 'S5 夜晚 / 深夜', '巷口环卫阿姨的三轮车灯坏了，她打着手电一点点扫路边的落叶。', [
    ['停下车灯帮她照一会儿', '你把车灯对着她照了好一会儿，她直起腰连声道谢'],
    ['绕过去继续赶路', '你从她身边绕过去，手电光在身后晃了晃']
  ]),
  P22: mk('P22', '外卖柜前的小哥们', 'people', 'S1 写字楼外卖柜', '楼下外卖柜前挤着几个跑单的小哥，最急的那个手里还拎着两单。', [
    ['让赶时间的小哥先放', '你往旁边让了让，小哥说了声“唔该”飞快地存好餐'],
    ['自己先取了再说', '你低头取了自己的快递，身后小哥叹了口气']
  ]),
  P23: mk('P23', '裁缝铺的穿针活', 'people', 'S5 巷尾裁缝铺', '巷尾裁缝铺的灯还亮着，阿姨举着针线眯着眼，半天没把线穿进去。', [
    ['停下来帮阿姨穿根线', '你接过针线一下就穿好了，阿姨笑着夸你眼神好'],
    ['笑笑骑车过去', '你冲阿姨点点头，继续往家赶']
  ]),

  A11: mk('A11', '手机滑进车筐缝', 'accident', 'S2 / S3 颠簸路段', '过减速带时手机从支架上滑了下来，一路滑进了车筐的缝隙里。', [
    ['靠边停车再捡', '你稳稳靠边停下，把手机从筐缝里抠了出来，屏幕完好'],
    ['单手扶着车把去摸', '你单手去摸手机，车头猛地一歪，差点蹭上路缘']
  ]),
  A12: mk('A12', '后视镜糊了一层水汽', 'accident', '雨天', '雨一下，左右后视镜很快糊了一层水汽，后方的车灯只剩两团模糊的光。', [
    ['靠边擦干再走', '你用纸巾把两面后视镜擦得干干净净，后方路况一下清楚了'],
    ['伸手胡乱抹一把', '你边骑边抹，镜面越抹越花，身后一辆车贴着你按了喇叭']
  ]),

  F16: mk('F16', '深南大道灯光长廊', 'scenery', '蓝调 / 夜晚 S2 / S3', '深南大道的路灯一盏接一盏亮到天边，像一条望不到头的暖色长廊。', null),
  F17: mk('F17', '榕树下的粤剧声', 'scenery', '夜晚 / 深夜 S5', '村口大榕树下，一台旧收音机正放着粤剧，几位阿伯摇着蒲扇跟着哼。', null),
  F18: mk('F18', '雨停后的第一缕晚风', 'scenery', '雨后转晴 黄昏 / 蓝调', '雨停了，云缝里漏下一线天光，晚风带着湿树叶的味道迎面吹过来。', null)
};

// 新事件的选择后果（顺序与 EXTRA_EVENTS[id].choices 一致）
export const EXTRA_OUTCOMES = {
  T05: [
    { status: 0, wallet: 0, time: 6, text: '你在站台前减速让行，等乘客陆陆续续过完。', kind: 'good' },
    { status: -2, wallet: 0, time: 2, text: '喇叭吓了乘客一跳，对方回头嘟囔了两句。', kind: 'warn' },
    { status: -3, wallet: 0, time: 4, text: '从左侧绕进车流，一辆轿车贴着你按了长喇叭。', kind: 'warn' }
  ],
  T06: [
    { status: 0, wallet: 0, time: 2, text: '你远远留出一米，车门弹开时刚好擦着车把过去。', kind: 'good' },
    { status: -15, wallet: 0, time: 12, text: '车门“砰”地弹开，你连人带车倒在路边。', kind: 'bad', visual: 'crash' }
  ],
  T07: [
    { status: 0, wallet: 0, time: 3, text: '你从车堆外侧绕过去，脚差点碰到一辆倒地的车。', kind: 'warn' },
    { status: 4, wallet: 0, time: 20, text: '你把挡路的单车一辆辆扶正摆好，路过的大姐说了声谢谢。', kind: 'good', chronicle: '运维的一天' }
  ],
  T08: [
    { status: -1, wallet: 0, time: 15, text: '你等小哥卸完货，三轮突突地开走了。', kind: 'warn' },
    { status: -6, wallet: 0, time: 5, text: '硬挤过去，车把在铁皮上刮出一道白印。', kind: 'bad' },
    { status: 3, wallet: 0, time: 12, text: '你搭手搬了两箱，小哥塞给你一瓶水。', kind: 'good' }
  ],
  T09: [
    { status: 2, wallet: 0, time: 10, text: '“下班啦？慢点骑啊。” 深圳的夜晚也没那么冷。', kind: 'good', chronicle: '摩的师傅' },
    { status: 0, wallet: 0, time: 0, text: '你拧把往前，风声盖过了身后的吆喝。', kind: 'info' }
  ],
  T10: [
    { status: 1, wallet: 0, time: 4, text: '你提前减速，那个看手机的人抬头时，离你只有半米。', kind: 'good' },
    { status: -15, wallet: 0, time: 12, text: '你加速冲过去，对方突然横移，两车撞在一起。', kind: 'bad', visual: 'crash' }
  ],
  R03: [
    { status: -5, wallet: -50, time: 6, text: '“您已闯红灯，罚款 50 元。” 短信比你先到路口。', kind: 'bad', visual: 'police' }
  ],
  R04: [
    { status: -2, wallet: 0, time: 20, text: '你掉头绕行侧巷，多绕了一段路才回到正轨。', kind: 'warn' },
    { status: 2, wallet: 0, time: 15, text: '你关掉电门，推着车穿过熙熙攘攘的步行街。', kind: 'good', chronicle: '限行区' }
  ],
  R07: [
    { status: -2, wallet: 0, time: 6, text: '“头盔戴好，反光镜也调一调。” 检查通过，口头提醒。', kind: 'warn' }
  ],
  R08: [
    { status: 2, wallet: 20, time: 6, text: '同事跳上后座，一路上笑得很大声，还给你转了 20 块，说请你喝瓶水。', kind: 'good', chronicle: '捎同事一程' },
    { status: -2, wallet: 0, time: 0, text: '你回了句“不顺路”，手机那头沉默了一会儿。', kind: 'warn' }
  ],
  W02: [
    { status: 0, wallet: 0, time: 6, text: '你慢慢趟过积水，水花刚到踏板边缘。', kind: 'good' },
    { status: 1, wallet: 0, time: 15, text: '你下车推过去，虽然慢，但没让电机进水。', kind: 'good' },
    { status: -6, wallet: 0, time: 8, text: '冲过去时水花溅了一身，电机咔哒响了两声，电量掉了一截。', kind: 'warn', battery: -6 }
  ],
  W03: [{ status: -3, wallet: 0, time: 6, text: '一阵横风扫过来，你压低身体把稳车把。', kind: 'warn' }],
  W04: [{ status: -2, wallet: 0, time: 4, text: '镜片起了雾，墙面和地面都湿漉漉的。', kind: 'warn' }],
  W05: [{ status: -4, wallet: 0, time: 4, text: '电池温度过高，控制器自动降了功率。', kind: 'warn', battery: -3 }],
  W06: [{ status: -3, wallet: 0, time: 5, text: '一道闪电过后，整条街的灯暗了一瞬。', kind: 'warn', visual: 'rain' }],
  P01: [
    { status: 3, wallet: 12, time: 25, text: '你帮那位骑手把餐送到路口，他硬塞给你 12 块跑腿费。', kind: 'good', chronicle: '帮骑手送餐' },
    { status: 0, wallet: 0, time: 0, text: '你摇了摇头，骑着车汇入车流。', kind: 'info' }
  ],
  P02: [
    { status: 4, wallet: 0, time: 15, text: '你回了个“等我到家”，脚步都轻了。', kind: 'good', chronicle: '夜宵局' },
    { status: -1, wallet: 0, time: 0, text: '“今天太累了，改天吧。” 手机暗下去。', kind: 'info' }
  ],
  P03: [
    { status: 2, wallet: -15, spend: true, time: 2, text: '你先转了一部分房租，心里踏实些。', kind: 'warn' },
    { status: -2, wallet: 0, time: 0, text: '“明天发工资转。” 发完消息叹了口气。', kind: 'warn' }
  ],
  P04: [
    { status: 15, wallet: -8, spend: true, time: 5, text: '热腾腾的鸡蛋肠粉下肚，一天的火气都顺了。', kind: 'good' },
    { status: 0, wallet: 0, time: 0, text: '你冲老板笑了笑，继续往家赶。', kind: 'info' }
  ],
  P05: [
    { status: 2, wallet: -10, spend: true, time: 10, text: '换了新电池，电量回到 100%，又能再战五百米。', kind: 'good', batterySet: 100 },
    { status: 2, wallet: -8, spend: true, time: 8, text: '师傅紧了紧刹车、打足气，没收你手工费。', kind: 'good' },
    { status: 3, wallet: 0, time: 8, text: '听师傅讲了几句这条街的掌故。', kind: 'good', chronicle: '修车铺师傅' }
  ],
  P06: [
    { status: 3, wallet: 0, time: 10, text: '你给他指了地铁口的方向，他连说“谢谢谢谢”。', kind: 'good', chronicle: '给游客指路' },
    { status: -1, wallet: 0, time: 0, text: '你装作没听见，加快了速度。', kind: 'info' }
  ],
  P07: [
    { status: 5, wallet: 0, time: 12, text: '你停下车听了一首歌，围观的人跟着打拍子。', kind: 'good' },
    { status: 0, wallet: 0, time: 0, text: '你从人群边上绕了过去。', kind: 'info' }
  ],
  P08: [
    { status: 0, wallet: 0, time: 0, text: '你绕开他，脚下快了两步。', kind: 'info' },
    { status: 5, wallet: 8, time: 18, text: '你把他扶到路边，他清醒了点，非要塞给你 8 块钱打车费。', kind: 'good', chronicle: '送醉汉回家' }
  ],
  P09: [
    { status: 3, wallet: 0, time: 4, text: '一声急刹，后轮打滑停住——球滚到你脚边，小孩也被妈妈抱了回去。', kind: 'good' },
    { status: -18, wallet: -20, spend: true, time: 14, text: '你加速冲过去，车把带倒了小孩。家长冲出来，赔了医药费。', kind: 'bad', visual: 'crash' }
  ],
  P10: [
    { status: 3, wallet: 0, time: 8, text: '你跟在他身后慢慢挪，他侧身让路时冲你点了点头。', kind: 'good' },
    { status: -4, wallet: 0, time: 2, text: '你从旁边硬挤过去，菜篮子晃了两下，老人回头瞪了你一眼。', kind: 'bad' }
  ],
  A01: [
    { status: -6, wallet: -8, spend: true, time: 20, text: '后轮彻底瘪了。你推着车找到修车铺，花了 8 块钱。', kind: 'bad', visual: 'crash', chronicle: '推车找修车铺' }
  ],
  A02: [
    { status: -5, wallet: 0, time: 15, text: '电量归零，你只能推着车走完剩下的路。', kind: 'bad' }
  ],
  A03: [
    { status: -3, wallet: 0, time: 5, text: '手机黑屏了，接下来的路只能靠路牌和记忆。', kind: 'warn' }
  ],
  A04: [
    { status: -8, wallet: -25, spend: true, time: 10, text: '餐盒洒了一地，你赔了 25 块钱。', kind: 'bad', visual: 'crash' }
  ],
  A06: [
    { status: -4, wallet: -12, spend: true, time: 4, text: '侧板多了一道划痕，补漆花了 12 块。', kind: 'warn' }
  ],
  F03: [{ status: 5, wallet: 0, time: 0, text: '楼宇缝隙尽头，海湾和跨海大桥亮起一串灯。', kind: 'good', visual: 'golden', chronicle: '海湾与跨海大桥' }],
  F04: [{ status: 3, wallet: 0, time: 0, text: '握手楼之间只露出一线天，晾衣杆上的衣服在风里晃。', kind: 'good', chronicle: '一线天与晾衣杆' }],
  F05: [{ status: 8, wallet: 0, time: 0, text: '蒸笼掀开，一团白汽升起来，是深夜巷口最暖的一盏灯。', kind: 'good', chronicle: '深夜肠粉摊' }],
  F06: [{ status: 5, wallet: 0, time: 0, text: '雨停了一会儿，楼缝之间挂着一道淡淡的彩虹。', kind: 'good', visual: 'golden', chronicle: '雨后彩虹' }],
  A07: [
    { status: 1, wallet: 0, time: 4, text: '你稳住车把，轻点后刹，后轮在斑马线前轻轻摆了一下停住。', kind: 'good' },
    { status: -15, wallet: 0, time: 12, text: '后刹一把捏死，后轮横着甩出去，你连人带车摔在白线旁。', kind: 'bad', visual: 'crash' }
  ],
  P11: [
    { status: 6, wallet: -10, spend: true, time: 3, text: '你买了一把透明塑料伞。阿婆连声道谢，伞柄还带着她手心的温度。', kind: 'good', chronicle: '雨天买伞' },
    { status: 0, wallet: 0, time: 0, text: '你摆摆手，雨点顺着帽檐往下滴。', kind: 'info' }
  ],
  P12: [
    { status: 10, wallet: -8, spend: true, time: 3, text: '纸袋里的糖炒栗子烫手，剥开一颗，甜味把秋夜的风都压下去了。', kind: 'good', chronicle: '糖炒栗子' },
    { status: 0, wallet: 0, time: 0, text: '你闻了闻锅里的焦糖香，继续往回赶。', kind: 'info' }
  ],
  // ===== 2026-12-20 新增 22 事件的选择后果 =====
  T11: [
    { status: 0, wallet: 0, time: 6, text: '你在路沿边停下，等洒水车慢慢开过去，水雾在身后落了一地。', kind: 'good', chronicle: '洒水车' },
    { status: -2, wallet: 0, time: 0, text: '水点劈头盖脸落下来，半边身子凉透了，倒是精神了不少。', kind: 'warn' }
  ],
  T12: [
    { status: 0, wallet: 0, time: 5, text: '你停在巷口等它倒完，小哥探头出来：“唔好意思，马上走！”', kind: 'good', chronicle: '巷口倒车' },
    { status: -3, wallet: 0, time: 2, text: '你侧着车身从缝里挤过去，后视镜在墙上刮出“刺啦”一声。', kind: 'warn' }
  ],
  T13: [
    { status: 1, wallet: 0, time: 4, text: '你松开电门让大巴并了进来，司机在车窗里冲你抬了抬手。', kind: 'good', chronicle: '让行大巴' },
    { status: -8, wallet: 0, time: 8, text: '大巴车尾擦着你的车把过去，你被逼到路缘石上，心跳漏了半拍。', kind: 'bad' },
    { status: -1, wallet: 0, time: 2, text: '喇叭响了两声，大巴迟疑了一下，还是别了进来。', kind: 'warn' }
  ],
  T14: [
    { status: 1, wallet: 0, time: 3, text: '车灯照亮了隧道壁上的反光条，电机声在洞里嗡嗡回响。', kind: 'good', chronicle: '隧道回声' },
    { status: -3, wallet: 0, time: 0, text: '眼睛花了一瞬，冲出洞口才看清前面的减速带，颠得手发麻。', kind: 'warn' }
  ],
  T15: [
    { status: 2, wallet: 0, time: 2, text: '你一把捏住刹车，两车之间只剩半个车轮的距离，纸箱晃了晃没掉。', kind: 'good', chronicle: '有惊无险' },
    { status: -6, wallet: 0, time: 5, text: '你猛打方向从旁边擦过去，后轮在标线上打了个滑，惊出一身汗。', kind: 'warn' }
  ],
  R09: [
    { status: 1, wallet: 0, time: 0, text: '你蹬着地把车退回线内，旁边的志愿者冲你点了点头。', kind: 'good', chronicle: '守线' },
    { status: -3, wallet: 0, time: 2, text: '志愿者走过来敲了敲你的车把：“靓仔，往后退一点。”', kind: 'warn' }
  ],
  R11: [
    { status: 1, wallet: 0, time: 4, text: '你靠边把菜和快递码进车筐，车把一下子就稳了。', kind: 'good', chronicle: '车把减负' },
    { status: -3, wallet: 0, time: 0, text: '袋子随着转弯甩来甩去，车头总是不听使唤。', kind: 'warn' }
  ],
  P13: [
    { status: 4, wallet: 0, time: 8, text: '你靠在车边看了半支舞，阿姨们转圈时冲你笑，一天的疲惫散了些。', kind: 'good', chronicle: '广场舞' },
    { status: 0, wallet: 0, time: 0, text: '你笑了笑拧动电门，音响声很快落在身后。', kind: 'info' }
  ],
  P14: [
    { status: 3, wallet: 0, time: 5, text: '你支了一招，红方阿伯一拍大腿：“后生仔，会下棋！”', kind: 'good', chronicle: '村口象棋' },
    { status: 0, wallet: 0, time: 0, text: '“观棋不语真君子。”阿伯冲你的背影喊了一句。', kind: 'info' }
  ],
  P15: [
    { status: 3, wallet: 0, time: 3, text: '灯牌挂正了，暖黄的灯把便利店门口照得像个小太阳。店员连声道谢。', kind: 'good', chronicle: '关东煮小灯牌' },
    { status: 0, wallet: 0, time: 0, text: '你按了两下喇叭走开，后视镜里店员又踮起了脚。', kind: 'info' }
  ],
  P16: [
    { status: 2, wallet: 0, time: 2, text: '“那敢情好，早点回家睡觉。”代驾师傅跨上折叠车，先你一步汇入夜色。', kind: 'good', chronicle: '代驾师傅' },
    { status: 0, wallet: 0, time: 0, text: '你点了点头，在路口和他分开。', kind: 'info' }
  ],
  P17: [
    { status: 10, wallet: -6, spend: true, time: 4, text: '最后一份鸡蛋肠粉，老板多淋了一勺豉油，说收摊的粉最香。', kind: 'good', chronicle: '收摊肠粉' },
    { status: 1, wallet: 0, time: 0, text: '“好嘞，你也慢点骑。”卷闸门哗啦一声拉了下来。', kind: 'info' }
  ],
  A09: [
    { status: 0, wallet: 0, time: 8, text: '你停在树荫下重启了导航，路线重新规划好了，心里也踏实了。', kind: 'good', chronicle: '认路' },
    { status: -2, wallet: 0, time: 0, text: '你凭着记忆拐进辅道，差点骑过头，又折返了一小段。', kind: 'warn' }
  ],
  A10: [
    { status: 0, wallet: 0, time: 4, text: '你靠边停稳，把雨衣下摆重新掖好，裤脚湿了一截。', kind: 'good', chronicle: '雨衣' },
    { status: -8, wallet: 0, time: 6, text: '后轮“咯噔”一声，雨衣撕开一道口子，人也差点被带倒。', kind: 'bad', visual: 'crash' }
  ],
  // ===== 2026-12-20 新增 20 事件的选择后果（16 个选择事件，4 个自动事件见 EXTRA_AUTO）=====
  T16: [
    { status: 1, wallet: 0, time: 4, text: '你松了电门慢慢跟在家长后面，一个小男孩回头冲你挥了挥手。', kind: 'good', chronicle: '校门口让行' },
    { status: -3, wallet: 0, time: 0, text: '车把擦过一个书包带，家长回头瞪了你一眼：“赶投胎啊！”', kind: 'warn' }
  ],
  T17: [
    { status: 1, wallet: 0, time: 3, text: '你远远松开电门，网约车掉完头，司机抬手冲你示意了一下。', kind: 'good', chronicle: '桥下预判' },
    { status: -5, wallet: 0, time: 0, text: '你按着喇叭抢过去，两车在桥下僵了半秒才错开，后背惊出一层汗。', kind: 'warn' }
  ],
  T18: [
    { status: 2, wallet: 0, time: 3, text: '你按了两下喇叭，快递小哥刹住车跑回来，连声道谢把纸箱重新码好。', kind: 'good', chronicle: '喊停快递车' },
    { status: 0, wallet: 0, time: 0, text: '你绕开纸箱继续往前骑，后视镜里小哥还没发现。', kind: 'info' }
  ],
  T19: [
    { status: 1, wallet: 0, time: 5, text: '你跟在婚车后面慢慢挪，头车司机从车窗里冲你比了个心。', kind: 'good', chronicle: '婚车队伍' },
    { status: -3, wallet: 0, time: 0, text: '你贴着婚车车头挤过去，被后面的车按了一长声喇叭。', kind: 'warn' }
  ],
  R12: [
    { status: 1, wallet: 0, time: 3, text: '你靠边停稳、扣好头盔卡扣，执勤师傅点了点头：“戴好再走。”', kind: 'good', chronicle: '戴好头盔' },
    { status: -4, wallet: 0, time: 0, text: '你低头装没看见往前骑，身后传来一声哨响和一句“前面那位！”', kind: 'warn' }
  ],
  R13: [
    { status: 1, wallet: 0, time: 12, text: '你听指挥拐进侧巷，多绕了两个路口才回到主路，倒是看见一条安静的老街。', kind: 'good', chronicle: '听指挥绕行' },
    { status: -6, wallet: -30, time: 6, text: '你趁空档从围挡缝里钻过去，被现场协管拦下教育了一番，还吃了一笔罚单。', kind: 'bad', visual: 'police' }
  ],
  W13: [
    { status: 4, wallet: 0, time: 10, text: '你和店主一起把帆布压住收好，他塞给你一瓶水：“后生仔，好嘢！”', kind: 'good', chronicle: '帮店主收棚' },
    { status: -1, wallet: 0, time: 0, text: '你按了下喇叭绕开，帆布在风里拍得猎猎作响，店主一个人有点手忙脚乱。', kind: 'warn' }
  ],
  W14: [
    { status: 1, wallet: 0, time: 5, text: '你提前变到外侧，绕开了那道咕嘟冒水的井盖。', kind: 'good', chronicle: '绕开反涌' },
    { status: -4, wallet: 0, time: 0, text: '你直接冲过去，浑水溅了一裤腿，鞋里瞬间灌满了水。', kind: 'warn' }
  ],
  P18: [
    { status: 3, wallet: 0, time: 4, text: '你把包里的备用雨衣递过去，同事套上后千恩万谢地冲你挥手。', kind: 'good', chronicle: '借出雨衣' },
    { status: -1, wallet: 0, time: 0, text: '你回了句“我就一件”，对方的头像暗了下去。', kind: 'info' }
  ],
  P19: [
    { status: 9, wallet: -12, spend: true, time: 4, text: '阿婆多抓了一把塞进袋子，荔枝还带着傍晚的凉气，剥开一颗甜到心里。', kind: 'good', chronicle: '村口荔枝' },
    { status: 0, wallet: 0, time: 0, text: '你冲阿婆笑笑，她收回手，把竹筐往阴凉处挪了挪。', kind: 'info' }
  ],
  P20: [
    { status: 2, wallet: -2, spend: true, time: 2, text: '你花两块钱把前后轮打足了气，骑起来一下轻快了不少。', kind: 'good', chronicle: '修车摊打气' },
    { status: 1, wallet: 0, time: 5, text: '你蹲下来和老陈聊了几句，他说这条街的铺租又涨了。', kind: 'info' }
  ],
  P21: [
    { status: 4, wallet: 0, time: 10, text: '你把车灯对着她照了好一会儿，环卫阿姨直起腰，连声道谢。', kind: 'good', chronicle: '帮环卫阿姨照亮' },
    { status: 0, wallet: 0, time: 0, text: '你从她身边绕过去，手电光在身后晃了晃。', kind: 'info' }
  ],
  P22: [
    { status: 2, wallet: 0, time: 2, text: '你往旁边让了让，最急的那个小哥说了声“唔该”，飞快地存好餐跑了。', kind: 'good', chronicle: '让小哥先放' },
    { status: 0, wallet: 0, time: 0, text: '你低头取了自己的快递，身后的小哥轻轻叹了口气。', kind: 'info' }
  ],
  P23: [
    { status: 3, wallet: 0, time: 6, text: '你接过针线一下就穿好了，阿姨笑着夸你眼神好，说现在的后生仔手真巧。', kind: 'good', chronicle: '裁缝铺穿针' },
    { status: 0, wallet: 0, time: 0, text: '你冲阿姨点点头，继续往家赶。', kind: 'info' }
  ],
  A11: [
    { status: 0, wallet: 0, time: 4, text: '你稳稳靠边停下，把手机从筐缝里抠了出来，屏幕完好无损。', kind: 'good', chronicle: '停车捡手机' },
    { status: -5, wallet: 0, time: 0, text: '你单手去摸手机，车头猛地一歪，差点蹭上路缘，惊出一身冷汗。', kind: 'warn' }
  ],
  A12: [
    { status: 1, wallet: 0, time: 3, text: '你用纸巾把两面后视镜擦得干干净净，后方的路况一下清楚了。', kind: 'good', chronicle: '擦干后视镜' },
    { status: -2, wallet: 0, time: 0, text: '你边骑边抹，镜面越抹越花，身后一辆车贴着你按了喇叭。', kind: 'warn' }
  ]
};

// 无选择事件：自动生效的结果
export const EXTRA_AUTO = {
  R03: { status: -5, wallet: -50, time: 6, text: '“您已闯红灯，罚款 50 元。” 短信比你先到路口。', kind: 'bad', visual: 'police' },
  R07: { status: -2, wallet: 0, time: 6, text: '“头盔戴好，反光镜也调一调。” 检查通过，口头提醒。', kind: 'warn' },
  W03: { status: -3, wallet: 0, time: 6, text: '一阵横风扫过来，你压低身体把稳车把。', kind: 'warn', climate: { condition: 'typhoon' } },
  W04: { status: -2, wallet: 0, time: 4, text: '镜面起了雾，墙面和地面都湿漉漉的。', kind: 'warn', climate: { condition: 'humid' } },
  W05: { status: -4, wallet: 0, time: 4, text: '太阳晒得电池发烫，控制器自动降了功率。', kind: 'warn', battery: -3, climate: { time: 'day', condition: 'clear' } },
  W06: { status: -3, wallet: 0, time: 5, text: '一道闪电劈开天幕，整条街的灯暗了一瞬，雷声才追上来。', kind: 'warn', visual: 'rain', climate: { condition: 'thunder' } },
  W07: { status: -2, wallet: 0, time: 0, text: '午后雷阵雨说来就来，豆大的雨点砸在车把上，路面转眼积起水光。', kind: 'warn', visual: 'rain', climate: { condition: 'thunder' } },
  W08: { status: -1, wallet: 0, time: 4, text: '台风白色预警弹出，沿街商铺开始收棚，横风一阵紧过一阵。', kind: 'warn', climate: { condition: 'typhoon' } },
  W09: { status: -1, wallet: 0, time: 2, text: '冬天不下雪，海风裹着湿气往领口里钻，手指有点僵。', kind: 'warn', climate: { condition: 'cloudy' } },
  A08: { status: -2, wallet: 0, time: 3, text: '回南天的潮气钻进刹车线管，第一下捏闸有点软，你赶紧放慢车速。', kind: 'warn' },
  F07: { status: 4, wallet: 0, time: 0, text: '木棉不知什么时候开了，一树橙红砸在灰白的楼群之间。', kind: 'good', visual: 'petals', chronicle: '木棉花开' },
  F08: { status: 4, wallet: 0, time: 0, text: '凤凰木烧了一树红，蝉声把午后的路拉得很长。', kind: 'good', visual: 'petals', chronicle: '凤凰花开' },
  F09: { status: 5, wallet: 0, time: 0, text: '秋天的深圳难得通透，远处的梧桐山轮廓清清楚楚。', kind: 'good', visual: 'golden', chronicle: '秋日晴空' },
  F10: { status: 3, wallet: 0, time: 0, text: '城中村的阳台被簕杜鹃压弯了腰，紫红一片从防盗网里溢出来。', kind: 'good', chronicle: '簕杜鹃爬满阳台' },
  F11: { status: 6, wallet: 0, time: 0, text: '巷口打边炉的蒸汽糊了半条街，玻璃窗上全是水汽。', kind: 'good', chronicle: '冬夜打边炉' },
  A01: { status: -6, wallet: -8, spend: true, time: 20, text: '后轮彻底瘪了。你推着车找到修车铺，花了 8 块钱。', kind: 'bad', visual: 'crash', chronicle: '推车找修车铺' },
  A02: { status: -5, wallet: 0, time: 15, text: '电量归零，你只能推着车走完剩下的路。', kind: 'bad' },
  A03: { status: -3, wallet: 0, time: 5, text: '手机黑屏了，接下来的路只能靠路牌和记忆。', kind: 'warn' },
  A04: { status: -8, wallet: -25, spend: true, time: 10, text: '餐盒洒了一地，你赔了 25 块钱。', kind: 'bad', visual: 'crash' },
  A06: { status: -4, wallet: -12, spend: true, time: 4, text: '侧板多了一道划痕，补漆花了 12 块。', kind: 'warn' },
  F03: { status: 5, wallet: 0, time: 0, text: '楼宇缝隙尽头，海湾和跨海大桥亮起一串灯。', kind: 'good', visual: 'golden', chronicle: '海湾与跨海大桥' },
  F04: { status: 3, wallet: 0, time: 0, text: '握手楼之间只露出一线天，晾衣杆上的衣服在风里晃。', kind: 'good', chronicle: '一线天与晾衣杆' },
  F05: { status: 8, wallet: 0, time: 0, text: '蒸笼掀开，一团白汽升起来，是深夜巷口最暖的一盏灯。', kind: 'good', chronicle: '深夜肠粉摊' },
  F06: { status: 5, wallet: 0, time: 0, text: '雨停了一会儿，楼缝之间挂着一道淡淡的彩虹。', kind: 'good', visual: 'golden', chronicle: '雨后彩虹', climate: { condition: 'clear' } },
  // ===== 2026-12-20 新增无选择（自动）事件 =====
  R10: { status: 0, wallet: 0, time: 2, text: '你伸手拧开车灯，一束暖黄的光落在前面，心里踏实了。', kind: 'good', chronicle: '夜行开灯' },
  W10: { status: -2, wallet: 0, time: 0, text: '秋老虎发威，柏油路面蒸起一层晃眼的热浪，后背全是汗。', kind: 'warn', chronicle: '秋老虎', climate: { condition: 'clear' } },
  W11: { status: -1, wallet: 0, time: 2, text: '穿堂风从楼缝里灌下来，路边共享单车倒了一排，你压低了身子。', kind: 'warn', chronicle: '穿堂风' },
  W12: { status: -2, wallet: 0, time: 2, text: '寒潮夜里的雨丝细得像雾，手套很快就湿透了。', kind: 'warn', chronicle: '寒潮夜雨', visual: 'rain' },
  F12: { status: 5, wallet: 0, time: 0, text: '天桥上望去，深圳湾的天空烧起了半场晚霞。', kind: 'good', visual: 'golden', chronicle: '深圳湾晚霞' },
  F13: { status: 4, wallet: 0, time: 0, text: '雨点落在水洼里，把霓虹招牌揉成一片晃动的光。', kind: 'good', visual: 'rain', chronicle: '霓虹雨夜' },
  F14: { status: 4, wallet: 0, time: 0, text: '握手楼的天台上还亮着一排灯，有人在收衣服，有人在乘凉。', kind: 'good', chronicle: '天台灯火' },
  F15: { status: 3, wallet: 0, time: 0, text: '立交桥墩下，一排路灯把光柱打在湿漉漉的路面上。', kind: 'good', chronicle: '桥下光柱' },
  // ===== 2026-12-20 新增 4 个无选择（自动）事件 =====
  W15: { status: 4, wallet: 0, time: 0, text: '雨停了一会儿，路面的积水把整条街的灯和招牌都倒映了下来。', kind: 'good', visual: 'cloudy', chronicle: '雨后倒影' },
  F16: { status: 4, wallet: 0, time: 0, text: '深南大道的路灯一盏接一盏亮到天边，像一条望不到头的暖色长廊。', kind: 'good', visual: 'golden', chronicle: '灯光长廊' },
  F17: { status: 4, wallet: 0, time: 0, text: '村口大榕树下，一台旧收音机正放着粤剧，几位阿伯摇着蒲扇跟着哼。', kind: 'good', chronicle: '榕树下的粤剧' },
  F18: { status: 5, wallet: 0, time: 0, text: '雨停了，云缝里漏下一线天光，晚风带着湿树叶的味道迎面吹过来。', kind: 'good', visual: 'golden', chronicle: '雨后的晚风' }
};

export const EXTRA_DEFAULT_CHOICE = {
  T05: 0, T06: 0, T07: 0, T08: 0, T09: 1, T10: 0,
  R04: 1, R08: 1, W02: 1, A07: 0, P11: 1, P12: 1,
  P01: 1, P02: 1, P03: 1, P04: 1, P05: 2, P06: 0, P07: 1, P08: 0, P09: 0, P10: 0,
  T11: 0, T12: 0, T13: 0, T14: 0, T15: 0, R09: 0, R11: 0, P13: 0, P14: 0, P15: 0, P16: 0, P17: 1, A09: 0, A10: 0,
  T16: 0, T17: 0, T18: 0, T19: 0, R12: 0, R13: 0, W13: 0, W14: 0, P18: 0, P19: 1, P20: 0, P21: 0, P22: 0, P23: 0, A11: 0, A12: 0
};

// 事件 × 季节/时段/天气适配（只约束自动轮换；调试 triggerEvent 仍可强制触发任意事件）
export const EVENT_CONTEXT = {
  W01: { conditions: ['storm', 'thunder', 'light-rain', 'typhoon'] },
  W02: { conditions: ['storm', 'thunder', 'light-rain', 'humid', 'typhoon'] },
  W03: { seasons: ['summer', 'autumn'] },
  W04: { seasons: ['spring'] },
  W05: { seasons: ['summer'], times: ['day', 'golden'], conditions: ['clear', 'cloudy'] },
  W06: { seasons: ['summer', 'spring', 'autumn'], conditions: ['storm', 'thunder', 'typhoon', 'cloudy'] },
  W07: { seasons: ['summer'], times: ['day', 'golden', 'blue'], conditions: ['clear', 'cloudy'] },
  W08: { seasons: ['summer', 'autumn'], conditions: ['clear', 'cloudy', 'typhoon', 'humid'] },
  W09: { seasons: ['winter'], conditions: ['clear', 'cloudy', 'light-rain', 'humid'] },
  F01: { times: ['golden', 'blue'], conditions: ['clear', 'cloudy', 'light-rain'] },
  F02: { times: ['blue', 'night'] },
  F03: { times: ['blue', 'night'] },
  F05: { times: ['night', 'late'] },
  F06: { conditions: ['light-rain', 'cloudy', 'humid', 'storm', 'thunder'] },
  F07: { seasons: ['spring'], times: ['day', 'golden'], conditions: ['clear', 'cloudy'] },
  F08: { seasons: ['summer'], times: ['day', 'golden'], conditions: ['clear', 'cloudy'] },
  F09: { seasons: ['autumn'], times: ['day', 'golden'], conditions: ['clear', 'cloudy'] },
  F10: { seasons: ['autumn', 'spring'], times: ['day', 'golden', 'blue'] },
  F11: { seasons: ['winter'], times: ['blue', 'night', 'late'] },
  A07: { conditions: ['light-rain', 'storm', 'thunder', 'typhoon', 'humid'] },
  A08: { seasons: ['spring'], conditions: ['humid', 'light-rain', 'cloudy'] },
  P04: { times: ['golden', 'blue', 'night', 'late'] },
  P07: { times: ['golden', 'blue', 'night'] },
  P08: { times: ['night', 'late'] },
  P11: { conditions: ['light-rain', 'storm', 'thunder', 'typhoon'] },
  P12: { seasons: ['autumn', 'winter'], times: ['blue', 'night', 'late'] },
  T09: { times: ['night', 'late'] },
  // 2026-12-20 新增事件的时段/季节/天气上下文
  T11: { times: ['day', 'golden'], conditions: ['clear', 'cloudy'] },
  R10: { times: ['blue', 'night', 'late'] },
  W10: { seasons: ['autumn'], times: ['day', 'golden'], conditions: ['clear', 'cloudy'] },
  W11: { seasons: ['spring', 'summer'], times: ['golden', 'blue'], conditions: ['clear', 'cloudy', 'humid'] },
  W12: { seasons: ['winter'], times: ['night', 'late'], conditions: ['light-rain', 'cloudy', 'humid'] },
  P13: { times: ['blue', 'night', 'late'] },
  P14: { times: ['golden', 'blue', 'night'] },
  P15: { times: ['night', 'late'] },
  P16: { times: ['night', 'late'] },
  P17: { times: ['night', 'late'] },
  A10: { conditions: ['light-rain', 'storm', 'thunder', 'typhoon', 'humid'] },
  F12: { times: ['golden', 'blue'], conditions: ['clear', 'cloudy'] },
  F13: { conditions: ['light-rain', 'storm', 'thunder', 'typhoon'] },
  F14: { times: ['night', 'late'] },
  F15: { times: ['night', 'late'] },
  // 2026-12-20 内容深度补强：20 个新事件的时段/季节/天气上下文
  T16: { times: ['golden', 'blue'] },
  T19: { times: ['golden', 'blue', 'night'] },
  R13: { times: ['day', 'golden', 'blue'] },
  W13: { conditions: ['typhoon', 'storm'] },
  W14: { conditions: ['storm', 'thunder', 'typhoon'] },
  W15: { conditions: ['cloudy', 'humid', 'light-rain'], times: ['golden', 'blue', 'night'] },
  P18: { conditions: ['light-rain', 'storm', 'thunder', 'typhoon', 'humid'] },
  P19: { seasons: ['summer'], times: ['golden', 'blue', 'night'] },
  P21: { times: ['night', 'late'] },
  P23: { times: ['blue', 'night', 'late'] },
  A12: { conditions: ['light-rain', 'storm', 'thunder', 'typhoon', 'humid'] },
  F16: { times: ['blue', 'night', 'late'], conditions: ['clear', 'cloudy'] },
  F17: { times: ['night', 'late'] },
  F18: { conditions: ['cloudy', 'light-rain', 'humid'], times: ['golden', 'blue'] }
};

export function eventMatchesClimate(id, ctx) {
  const rule = EVENT_CONTEXT[id];
  if (!rule || !ctx) return true;
  if (rule.seasons && !rule.seasons.includes(ctx.season)) return false;
  if (rule.times && !rule.times.includes(ctx.time)) return false;
  if (rule.conditions && !rule.conditions.includes(ctx.condition)) return false;
  return true;
}

// 各段事件池（需求 7.2–7.7 触发场景映射到 Web 五段路线；含四季/天气/时段事件）
export const SECTION_EVENT_POOLS = {
  S1: ['F01', 'P02', 'R07', 'T01', 'F02', 'F07', 'F09', 'T11', 'R09', 'W10', 'R12', 'P22', 'W15'],
  S2: ['T05', 'T06', 'T07', 'T09', 'T10', 'R02', 'R08', 'P02', 'P06', 'T01', 'T03', 'T04', 'W07', 'W08', 'P11', 'A07', 'F10', 'T11', 'T13', 'T15', 'R09', 'R11', 'A09', 'F15', 'T16', 'T18', 'R12', 'W13', 'W14', 'W15', 'P18', 'P20', 'A11', 'A12', 'F16'],
  S3: ['R01', 'T03', 'T02', 'W01', 'T04', 'A05', 'F01', 'F02', 'T01', 'R06', 'R02', 'R05', 'R03', 'R07', 'W03', 'W04', 'W05', 'W06', 'P06', 'F03', 'F06', 'T10', 'P01', 'W07', 'W08', 'W09', 'F07', 'F08', 'F09', 'F10', 'A07', 'A08', 'P12', 'T11', 'T13', 'T14', 'T15', 'R10', 'R11', 'W10', 'W11', 'A09', 'F12', 'F15', 'T17', 'T18', 'T19', 'R12', 'R13', 'W14', 'W15', 'P18', 'A11', 'A12', 'F16', 'F18'],
  S4: ['R04', 'T10', 'T06', 'P07', 'P06', 'A06', 'T04', 'F06', 'T05', 'W01', 'P11', 'P12', 'F10', 'W07', 'W09', 'A08', 'T12', 'R11', 'A10', 'P13', 'P15', 'F13', 'T16', 'R12', 'W13', 'P18', 'A12', 'F18', 'P21'],
  S5: ['T08', 'T09', 'P04', 'P05', 'P09', 'P10', 'P03', 'F04', 'F05', 'W02', 'A01', 'A02', 'A03', 'R07', 'R06', 'T03', 'P08', 'W07', 'W08', 'W09', 'F10', 'F11', 'A07', 'A08', 'P11', 'P12', 'T12', 'R10', 'W11', 'W12', 'A10', 'P13', 'P14', 'P15', 'P16', 'P17', 'F13', 'F14', 'R12', 'W13', 'W14', 'W15', 'P18', 'P19', 'P20', 'P21', 'P23', 'A12', 'F17', 'F18']
};