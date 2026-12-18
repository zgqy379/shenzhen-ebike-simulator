// Web 成品线扩展事件库：把需求第 7 章的 46 个事件补齐（M1 配置源只提供 12 个），并追加 12 个季节/天气/时段事件，共 58 个。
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
  F11: mk('F11', '冬夜打边炉', 'scenery', '冬季夜晚 S5', '巷口打边炉的蒸汽糊了半条街，玻璃窗上全是水汽。', null)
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
    { status: -5, wallet: -200, time: 6, text: '“您已闯红灯，罚款 200 元。” 短信比你先到路口。', kind: 'bad', visual: 'police' }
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
  ]
};

// 无选择事件：自动生效的结果
export const EXTRA_AUTO = {
  R03: { status: -5, wallet: -200, time: 6, text: '“您已闯红灯，罚款 200 元。” 短信比你先到路口。', kind: 'bad', visual: 'police' },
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
  F06: { status: 5, wallet: 0, time: 0, text: '雨停了一会儿，楼缝之间挂着一道淡淡的彩虹。', kind: 'good', visual: 'golden', chronicle: '雨后彩虹', climate: { condition: 'clear' } }
};

export const EXTRA_DEFAULT_CHOICE = {
  T05: 0, T06: 0, T07: 0, T08: 0, T09: 1, T10: 0,
  R04: 1, R08: 1, W02: 1, A07: 0, P11: 1, P12: 1,
  P01: 1, P02: 1, P03: 1, P04: 1, P05: 2, P06: 0, P07: 1, P08: 0, P09: 0, P10: 0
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
  T09: { times: ['night', 'late'] }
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
  S1: ['F01', 'P02', 'R07', 'T01', 'F02', 'F07', 'F09'],
  S2: ['T05', 'T06', 'T07', 'T09', 'T10', 'R02', 'R08', 'P02', 'P06', 'T01', 'T03', 'T04', 'W07', 'W08', 'P11', 'A07', 'F10'],
  S3: ['R01', 'T03', 'T02', 'W01', 'T04', 'A05', 'F01', 'F02', 'T01', 'R06', 'R02', 'R05', 'R03', 'R07', 'W03', 'W04', 'W05', 'W06', 'P06', 'F03', 'F06', 'T10', 'P01', 'W07', 'W08', 'W09', 'F07', 'F08', 'F09', 'F10', 'A07', 'A08', 'P12'],
  S4: ['R04', 'T10', 'T06', 'P07', 'P06', 'A06', 'T04', 'F06', 'T05', 'W01', 'P11', 'P12', 'F10', 'W07', 'W09', 'A08'],
  S5: ['T08', 'T09', 'P04', 'P05', 'P09', 'P10', 'P03', 'F04', 'F05', 'W02', 'A01', 'A02', 'A03', 'R07', 'R06', 'T03', 'P08', 'W07', 'W08', 'W09', 'F10', 'F11', 'A07', 'A08', 'P11', 'P12']
};