# 04 · 交互音效覆盖审查与 cue 表（交互音效设计师）
## 1. 角色与范围
只做覆盖审查、缺口分级与 cue/资产设计，不改任何产品代码、资产或其它文档。对象：Web 经典线（`audio.js`/`events46.js`/`sim.js`）+ 城市线（`city_main.js`/`city.html`）。全集口径：核心 12（`sim.js` EVENT_CYCLE）+ `events46.js` EXTRA_EVENTS 68，去重 **80 个事件 id**（统计见 `.box-agent-scratch/audio-expert-4/analysis.json`）；依据需求 10.1–10.2（第 816–842 行），现有资产 manifest（event 23 / ui 4 / vehicle 6）。
## 2. 结论摘要
1. 80 事件中 **43 条在 EVENT_CUES 有条目**（audio.js:57–101）：30 条挂专属事件资产，13 条纯复用泛化 uiClick/uiConfirm/uiBack；**37 条无专属 cue**，弹出与结果只靠 `outcome()` 兜底双音。
2. 薄弱点：选择型交通/规则/人物事件缺场景声；支付音触发面极窄；失控/打滑/绞衣缺碰撞声；城市线除鸣笛外全部交互静默。
3. 闲置资产 `evHighBeamHorn`、`evMisidentified` 未被引用（`evMegaphone` 已用于 R01，`thunder2` 随机选用），按第 5、6 节回填。
4. 新增 **30 个程序化合成事件音效**（numpy 合成、无外部采样），其余全部复用现有资产；cue 表可直接抄进 `audio.js`。
## 3. 覆盖缺口清单（P0 / P1 / P2）
**P0 — 关键反馈缺失，必须补**
- **37 事件无专属 cue**（analysis.json `missing_cue`）：W04 W05 W07 W08 W09 A07 A08 P11 P12 F07 F08 F09 F10 F11 T11 T12 T13 T14 T15 R09 R10 R11 W10 W11 W12 P13 P14 P15 P16 P17 A09 A10 F12 F13 F14 F15；选择型（T11–T15/R09/R11/A07/A09/A10/P11–P17）弹窗与选择后场景声为零。
- **支付反馈面窄**：`main.js:666` 仅 toast 以「在「」开头才调 `payment()`；P03 转房租、P04 肠粉、P11 买伞、P12 栗子、P17 收尾、A01/A04/A06 赔款均无 `evPayment`（audio.js:778–782）。
- **意外失控声不全**：A07 打滑、A08 刹车发软、A09 卡死、A10 绞衣无打滑/失控/绞紧声；现有碰撞仅覆盖 A01/A04/A06（audio.js:90–94）。

**P1 — 区分度与身份感不足**
- **13 事件纯泛化 UI**（analysis.json `rely_generic`）：R08 P01 P02 P03 P04 P06 P07 P08 P09 P10 A03 F04 F05；人物/风景事件无身份声。`outcome()`（audio.js:865–894）good→uiConfirm、bad/warn→uiBack、info→uiClick，warn 与 bad 同音色；`sting()`（896–904）同套双音，缺独立结局动机。
- **换电/修车/补给声薄**：P05 换电有 `evBatterySwap`，修车紧刹/打气、歇脚落座无扳手/打气泵/落座声；城市线 16 打卡仅 toast（`city_main.js:343–345`），无盖章音，经典线本身无打卡概念。

**P2 — 资产闲置与重复风险**：`evHighBeamHorn` 挂 T13 窄错车、`evMisidentified` 挂 T09/P16 人际招呼；选择按钮先 `uiConfirm`（main.js:764）、resolve 后 `outcome()` 再播一次，需在 UI 层去重。
## 4. 80 事件完整 cue 表
> 格式对齐 `audio.js` 的 `c(name, gain, delay, pan, bus)`；标签〔现有=沿用现状；复用=挂现有资产；新增=需合成；泛化=仅 UI 双音〕。

| 事件 | cue 清单 |
| --- | --- |
| R01 | evR01Drone g=0.68 d=0 pan=0 sfx〔现有〕<br>evMegaphone g=0.5 d=0.55 pan=-0.1 sfx〔现有〕 |
| T03 | evT03Headon g=0.78 d=0 pan=0.1 sfx〔现有〕 |
| T02 | evT02GroupStart g=0.7 d=0 pan=0 sfx〔现有〕 |
| W01 | evW01RainSurge g=0.76 d=0 pan=0 sfx〔现有〕 |
| T04 | evT04ParkedBlock g=0.66 d=0 pan=0 sfx〔现有〕 |
| A05 | evA05Splash g=0.65 d=0 pan=0 sfx〔现有〕 |
| F01 | evF01Sunset g=0.72 d=0 pan=0 sfx〔现有〕 |
| F02 | evF02LightsShow g=0.72 d=0 pan=0 sfx〔现有〕 |
| T01 | evT01RiderPass g=0.72 d=0 pan=0.25 sfx〔现有〕 |
| R06 | evR05WrongLane g=0.6 d=0 pan=0 sfx〔现有〕 |
| R02 | evR02Stop g=0.72 d=0 pan=0 sfx〔现有〕 |
| R05 | evR05WrongLane g=0.68 d=0 pan=0 sfx〔现有〕 |
| T05 | evT01RiderPass g=0.5 d=0 pan=0 sfx〔现有〕 |
| T06 | evT04ParkedBlock g=0.52 d=0 pan=0 sfx〔现有〕 |
| T07 | evT04ParkedBlock g=0.52 d=0 pan=0 sfx〔现有〕 |
| T08 | evT04ParkedBlock g=0.55 d=0 pan=0 sfx〔现有〕 |
| T09 | evT01RiderPass g=0.46 d=0 pan=-0.25 sfx〔现有〕 |
| T10 | evT01RiderPass g=0.6 d=0 pan=0.22 sfx〔现有〕 |
| R03 | evR06Fine g=0.58 d=0 pan=0 sfx〔现有〕 |
| R04 | evR05WrongLane g=0.68 d=0 pan=0 sfx〔现有〕 |
| R07 | evR02Stop g=0.5 d=0 pan=0 sfx〔现有〕 |
| R08 | uiConfirm g=0.55 d=0 pan=0 ui〔泛化〕 |
| W02 | evA05Splash g=0.65 d=0 pan=0 sfx〔现有〕 |
| W03 | evW01RainSurge g=0.5 d=0 pan=0 sfx〔现有〕 |
| W04 | evW04HumidFog g=0.55 d=0 pan=0 sfx〔新增〕 |
| W05 | evW05HeatHaze g=0.55 d=0 pan=0 sfx〔新增〕 |
| W06 | thunder1 g=0.62 d=0 pan=0 amb〔现有〕 |
| P01 | uiClick g=0.45 d=0 pan=0 ui〔泛化〕<br>evT01RiderPass g=0.35 d=0 pan=0.2 sfx〔复用〕 |
| P02 | uiConfirm g=0.52 d=0 pan=0 ui〔泛化〕 |
| P03 | uiBack g=0.48 d=0 pan=0 ui〔泛化〕 |
| P04 | uiConfirm g=0.52 d=0 pan=0 ui〔泛化〕 |
| P05 | evBatterySwap g=0.62 d=0 pan=0 sfx〔现有〕 |
| P06 | uiClick g=0.45 d=0 pan=0 ui〔泛化〕 |
| P07 | uiClick g=0.48 d=0 pan=0 ui〔泛化〕 |
| P08 | uiClick g=0.45 d=0 pan=0 ui〔泛化〕 |
| P09 | uiBack g=0.52 d=0 pan=0 ui〔泛化〕 |
| P10 | uiClick g=0.45 d=0 pan=0 ui〔泛化〕 |
| A01 | evGuardrail g=0.62 d=0 pan=0 sfx〔现有〕 |
| A02 | evLostNavigation g=0.6 d=0 pan=0 sfx〔现有〕 |
| A03 | uiBack g=0.52 d=0 pan=0 ui〔泛化〕 |
| A04 | evCollision g=0.65 d=0 pan=0 sfx〔现有〕 |
| A06 | evGuardrail g=0.5 d=0 pan=0 sfx〔现有〕 |
| F03 | evF01Sunset g=0.6 d=0 pan=0 sfx〔现有〕 |
| F04 | evF01Sunset g=0.45 d=0 pan=0 sfx〔复用〕 |
| F05 | uiConfirm g=0.52 d=0 pan=0 ui〔泛化〕 |
| F06 | evF01Sunset g=0.65 d=0 pan=0 sfx〔现有〕 |
| W07 | evW01RainSurge g=0.55 d=0 pan=0 sfx〔复用〕 |
| W08 | evW08TyphoonAlert g=0.6 d=0 pan=0 sfx〔新增〕 |
| W09 | evW09ColdWind g=0.55 d=0 pan=0 sfx〔新增〕 |
| A07 | evA07SkidLine g=0.6 d=0 pan=0 sfx〔新增〕 |
| A08 | evA08SoftBrake g=0.5 d=0 pan=0 sfx〔新增〕 |
| P11 | evP11Umbrella g=0.6 d=0 pan=0 sfx〔新增〕 |
| P12 | evP12Chestnut g=0.55 d=0 pan=0 sfx〔新增〕 |
| F07 | evF01Sunset g=0.55 d=0 pan=0 sfx〔复用〕 |
| F08 | evF08Cicada g=0.55 d=0 pan=0 sfx〔新增〕 |
| F09 | evF01Sunset g=0.55 d=0 pan=0 sfx〔复用〕 |
| F10 | evF01Sunset g=0.5 d=0 pan=0 sfx〔复用〕 |
| F11 | evF11Hotpot g=0.6 d=0 pan=0 sfx〔新增〕 |
| T11 | evT11WaterMist g=0.55 d=0 pan=0 sfx〔新增〕 |
| T12 | evT12ReverseBeep g=0.55 d=0 pan=0 sfx〔新增〕 |
| T13 | evT13BusPass g=0.6 d=0 pan=0 sfx〔新增〕<br>evHighBeamHorn g=0.45 d=0.1 pan=-0.2 sfx〔复用〕 |
| T14 | evT14TunnelEcho g=0.55 d=0 pan=0 sfx〔新增〕 |
| T15 | evT15HardBrake g=0.6 d=0 pan=0 sfx〔新增〕<br>vehBrake g=0.5 d=0 pan=0 veh〔复用〕 |
| R09 | evR09FlagKnock g=0.5 d=0 pan=0 sfx〔新增〕 |
| R10 | evR10HeadlightOn g=0.5 d=0 pan=0 sfx〔新增〕 |
| R11 | evR11BagJiggle g=0.5 d=0 pan=0 sfx〔新增〕 |
| W10 | evW10Heatwave g=0.5 d=0 pan=0 sfx〔新增〕 |
| W11 | evW11Crosswind g=0.55 d=0 pan=0 sfx〔新增〕 |
| W12 | evW12ColdRain g=0.55 d=0 pan=0 sfx〔新增〕 |
| P13 | evP13SquareDance g=0.5 d=0 pan=0 sfx〔新增〕 |
| P14 | evP14Chess g=0.5 d=0 pan=0 sfx〔新增〕 |
| P15 | evP15SignLamp g=0.5 d=0 pan=0 sfx〔新增〕 |
| P16 | vehHorn g=0.5 d=0 pan=0.1 sfx〔复用〕 |
| P17 | evP17RollerShutter g=0.6 d=0 pan=0 sfx〔新增〕 |
| A09 | evA09NavFreeze g=0.5 d=0 pan=0 sfx〔新增〕 |
| A10 | evA10RaincoatJammed g=0.6 d=0 pan=0 sfx〔新增〕 |
| F12 | evF01Sunset g=0.6 d=0 pan=0 sfx〔复用〕 |
| F13 | evF13NeonRain g=0.55 d=0 pan=0 sfx〔新增〕 |
| F14 | evF14Rooftop g=0.5 d=0 pan=0 sfx〔新增〕 |
| F15 | evF15BeamPole g=0.5 d=0 pan=0 sfx〔新增〕 |
## 5. 新增音效资产清单（30 个，numpy 程序化合成）
> 全部自制/原创、无第三方采样；层 `sfx`；参考响度对标现有 event 资产（LUFS -16～-23，peak -0.8～-12.6）；合成栈同 `tools/audio/build_web_audio.py`。

| key | 文件名 | 时长 | 合成要点 | 层 | 参考响度 |
| --- | --- | --- | --- | --- | --- |
| evW04HumidFog | ev_w04_humid_fog.ogg | 1.6s | 低鸣 120Hz 缓起伏 + 2.4k 带通滴水脉冲 4–6 滴 | sfx | LUFS -22 / peak -10 |
| evW05HeatHaze | ev_w05_heat_haze.ogg | 1.6s | 稀疏蝉鸣 5.2k 颤音 + 热气低频嗡 90Hz | sfx | LUFS -20 / peak -8 |
| evW08TyphoonAlert | ev_w08_typhoon_alert.ogg | 1.8s | 宽带风噪低通扫 300→900Hz + 棚布抖动短脉冲 | sfx | LUFS -19 / peak -6 |
| evW09ColdWind | ev_w09_cold_wind.ogg | 1.6s | 200Hz 带通风钻隙起伏 + 1.8k 细高短啸 | sfx | LUFS -21 / peak -9 |
| evA07SkidLine | ev_a07_skid_line.ogg | 1.0s | 胎擦滑音 800→400Hz 噪声下滑 + 车身晃动低频两拍 | sfx | LUFS -18 / peak -5 |
| evA08SoftBrake | ev_a08_soft_brake.ogg | 0.9s | 捏闸空行程细丝摩擦噪声 + 管线回弹轻响 | sfx | LUFS -21 / peak -10 |
| evP11Umbrella | ev_p11_umbrella.ogg | 0.8s | 塑料伞面撑开抖落高频噪声 0.25s；尾音层叠 evPayment 两音 | sfx | LUFS -18 / peak -7 |
| evP12Chestnut | ev_p12_chestnut.ogg | 1.2s | 铁锅翻炒颗粒短噪声簇 3–5 粒 + 纸袋窸窣窄带高频 | sfx | LUFS -20 / peak -9 |
| evF08Cicada | ev_f08_cicada.ogg | 2.0s | 蝉鸣长段 5.0–5.6k 颤音复合，自然淡出 | sfx | LUFS -20 / peak -8 |
| evF11Hotpot | ev_f11_hotpot.ogg | 1.8s | 锅勺轻碰两响 + 蒸汽嘶声高通白噪 0.8s + 暖调人声低通底噪 | sfx | LUFS -21 / peak -10 |
| evT11WaterMist | ev_t11_water_mist.ogg | 0.9s | 水雾扫过宽带噪声扫频 + 洒水车两音动机 660/880 方波短奏 | sfx | LUFS -19 / peak -7 |
| evT12ReverseBeep | ev_t12_reverse_beep.ogg | 0.8s | 倒车滴滴双频 800/1000Hz 方波三短循环 | sfx | LUFS -18 / peak -6 |
| evT13BusPass | ev_t13_bus_pass.ogg | 1.6s | 大型车低频掠过 60–120Hz 噪声带通，音量左右扫 | sfx | LUFS -18 / peak -5 |
| evT14TunnelEcho | ev_t14_tunnel_echo.ogg | 1.4s | 电机基频短音 + 短混响尾 IR 1.2s/衰减 2.6，洞壁回声感 | sfx | LUFS -20 / peak -9 |
| evT15HardBrake | ev_t15_hard_brake.ogg | 1.2s | 刹车尖叫 2.2k 锯齿下滑 + 纸箱晃撞木腔两响 | sfx | LUFS -18 / peak -5 |
| evR09FlagKnock | ev_r09_flag_knock.ogg | 0.7s | 木柄轻敲车把两响：200Hz 木腔 + 高频点 | sfx | LUFS -20 / peak -9 |
| evR10HeadlightOn | ev_r10_headlight_on.ogg | 0.6s | 开关咔哒短噪声瞬态 + 灯组通电 120Hz 正弦 0.3s | sfx | LUFS -20 / peak -9 |
| evR11BagJiggle | ev_r11_bag_jiggle.ogg | 0.9s | 软包摩擦低频噪声起伏 + 挂袋闷响三短 | sfx | LUFS -21 / peak -10 |
| evW10Heatwave | ev_w10_heatwave.ogg | 1.4s | 柏油蒸腾低频嗡 + 稀疏蝉鸣 | sfx | LUFS -21 / peak -10 |
| evW11Crosswind | ev_w11_crosswind.ogg | 1.4s | 楼缝穿堂阵风噪声冲过 0.5s + 单车倒地木腔一响 | sfx | LUFS -19 / peak -7 |
| evW12ColdRain | ev_w12_cold_rain.ogg | 1.6s | 细密冷雨高频雨粒（比 ambHeavyRain 更细更疏）+ 夜风短起伏 | sfx | LUFS -22 / peak -11 |
| evP13SquareDance | ev_p13_square_dance.ogg | 1.6s | 远景广场舞音响：低频鼓点两拍 + 模糊人声嘈杂，低 gain 远景 | sfx | LUFS -23 / peak -12 |
| evP14Chess | ev_p14_chess.ogg | 1.0s | 棋子拍木桌一响：木腔 + 脆点 + 围观轻语底噪 | sfx | LUFS -21 / peak -10 |
| evP15SignLamp | ev_p15_sign_lamp.ogg | 0.9s | 踮脚金属轻碰 + 灯牌通电暖嗡 150Hz 正弦 | sfx | LUFS -21 / peak -10 |
| evP17RollerShutter | ev_p17_roller_shutter.ogg | 1.4s | 卷闸门哗啦金属板抖动噪声 0.6s + 落锁轻撞 | sfx | LUFS -19 / peak -7 |
| evA09NavFreeze | ev_a09_nav_freeze.ogg | 1.2s | 卡顿嘀嗒两声方波短音、节奏发涩 + 点按无效轻响 | sfx | LUFS -21 / peak -10 |
| evA10RaincoatJammed | ev_a10_raincoat_jammed.ogg | 1.2s | 布料绞紧窄带噪声渐强 + 后轮咯噔木腔一响 | sfx | LUFS -19 / peak -7 |
| evF13NeonRain | ev_f13_neon_rain.ogg | 1.8s | 雨打水洼短促水滴脉冲簇 + 霓虹电流轻哼 180Hz 微颤 | sfx | LUFS -21 / peak -10 |
| evF14Rooftop | ev_f14_rooftop.ogg | 1.8s | 夜风 + 远处电视人声低通嘈杂断续 + 空调滴水两滴 | sfx | LUFS -22 / peak -11 |
| evF15BeamPole | ev_f15_beam_pole.ogg | 1.4s | 路灯低频嗡鸣 + 湿路反射宽带低噪 | sfx | LUFS -21 / peak -10 |
## 6. 城市线交互音效设计
**现状证据**：鸣笛 `city_main.js:437–460` 仅 392/494Hz 方波合成、未加载 vehHorn；拍照 494–506、视角 461–469、暂停 1066–1076、结算 571–619、补给/路遇 361–435、打卡 343–345 全部无声；`city.html:273–285` 无静音/配乐钮；城市线独立 `audioCtx`（130），未接入经典线音频图。

| 交互 | 触发点 | 建议 cue | 总线/增益 | 防重入 |
| --- | --- | --- | --- | --- |
| 开始骑行 | btn-start | uiConfirm + 淡入 bedCity/ambNightStreet | ui 0.7 / amb 渐变 | 单手势一次 |
| 暂停/继续 | togglePause | 暂停 uiBack 0.55；继续 uiClick 0.50 | ui | 状态未变不重播 |
| 鸣笛 | playHorn | 复用 vehHorn，替换现方波合成 | sfx 0.85 pan 0.05 | 节流 0.16s，冷却 0.22s |
| 打卡盖章 | 驶入 stamp 半径 | 新增 evCityStamp：橡皮戳砸纸+轻回弹 | sfx 0.60 方位 pan | 已盖章不触发 |
| 补给开门/歇脚 | interactStop | 开门 uiClick 0.50；落定新增 evCityRest 落座餐具轻碰 | ui/sfx 0.55 | 一次补给一声 |
| 问路对话 | 弹出/回复 | 弹出 uiClick；回复落定 uiConfirm；对白不配音（字幕承载） | ui 0.45/0.52 | 回复一声 |
| 路遇弹出/选择 | triggerEncounter/chooseEncounter | 弹出 uiClick；好 uiConfirm/坏 uiBack/中性 uiClick；reply 不叠第二声 | ui 0.50 | 结局与点选去重 |
| 拍照 | photoCapture | 复用 photoShutter；进出拍照 uiClick 0.45 | ui 0.90/0.45 | 快门 0.3s 防重入 |
| 视角切换 | setView | uiClick | ui 0.45 | 0.18s 节流 |
| 结算·兜风 | finishRide free | evF01Sunset 0.70 + uiConfirm | sfx/ui | 定格一声 |
| 结算·S/A/B | rating | S 新增上行三音 0.70；A uiConfirm 0.60；B/— uiClick 0.50 | sfx/ui | 仅挑战局评级音 |
| 静音/配乐 | 待补 mini-btn | 复用 setMuted/setMusic，切换 uiClick | ui 0.50 | 状态翻转才播音 |
| toast 配音 | 全局 | 常规不配音；仅打卡/补给/结算/错误提示 | ui | 同类 1.2s 不重复 |

**无音效会显「死」的关键时刻**：①打卡盖章；②补给站坐下歇脚；③路遇弹窗与选择落定；④到家结算评级定格（S/A 高光区分）；⑤鸣笛被回应；⑥拍照快门；⑦大风/阵雨阵风掠过；⑧暂停/继续切换。城市线另需新增 3 个资产：evCityStamp（盖章）、evCityRest（歇脚）、evStingS（S 级上行三音），合成要点同第 5 节规格。
## 7. 并发上限与防重入建议
- **总线并发**：ui 2 路（超出丢最旧 uiClick）；sfx 4 路；veh 2 路；amb 常驻不计；music 1 组；碰撞/摔倒音可打断低优先 sfx。
- **防重入与冷却**：同资产 300ms 内只放一声；事件级沿用 `eventCue` 0.5s 同 id 去重（audio.js:852–853）。载具冷却沿用 accel 2.0s / brake 1.2s / turn 2.4s / horn 0.22s（audio.js:1000–1011、787–788）；雷暴 12s 冷却（audio.js:217、697–699）。
- **uiClick 泛滥防护**：全局 120ms 内只放一声，弹窗/选择/菜单共用 ui 总线，连点只记最后一次；outcome 与点选音去重（cue-duplicate 机制从 sfx 扩到 ui 层）。阵风/阵雨事件音不得与 amb 雨层叠成噪声墙。
## 8. 诚实边界
- 未做人工试听；增益/延时/声像/响度均为设计值，需后续自动化断言复核：每条事件/交互有非空反馈、并发上限不突破、防重入生效。
- 城市线独立 `audioCtx`，未接入经典线 `createAudio`；6.2 复用项落地前需先决定抽公共总线还是城市线自建等价总线。
- 语音对白/NPC 人声本期无合成资产，城市线对话只给交互音；需求 10.2 的 S1 闸机/电梯、S2 报站/咖啡机等路段碎片声，本轮只核对经典线 amb 循环覆盖，未逐条取证。本报告未改任何产品文件；临时脚本与统计在 `.box-agent-scratch/audio-expert-4/`。

## 补记（2026-12-20 实施期）：事件池由 80 扩到 100
评审快照基于 80 事件；并行工作流随后把 \web/play/src/events46.js\ 扩到 100 条（新增 T16–T19、R12–R13、W13–W15、P18–P23、A11–A12、F16–F18）。实施时已按同一设计原则补齐映射：EVENT_CUES 覆盖 100/100，新增 20 条复用映射（如 T16→evT02GroupStart+evT01RiderPass、W13→evW08TyphoonAlert、P19→evP12Chestnut、F16→evF02LightsShow），并新增 30 个缺口资产（含城市 3 资产 evCityStamp/evCityRest/evStingS）与 20 个新合成器；离线审计 100 事件全部有非空 cue 且所引资产均存在，详见 \验收/M0/Web声音补强-20261220/audio-analysis.json\。
