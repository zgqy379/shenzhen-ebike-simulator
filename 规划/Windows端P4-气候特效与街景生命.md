# Windows 端 P4 · 气候特效与街景生命

> 路线：`规划/Windows端同步Web端-对齐清单与路线-20261218.md` 的 P4 行。日期：2026-12-18（第 4 轮闭环）。
> 成果一句话：**春花瓣 / 秋落叶 / 夏浮尘 / 台风与暴雨碎屑 4 套季节粒子 + 雨后彩虹 + 雷暴闪电补光 + 14 名街景行人（雨天 12 人撑伞）按 Web `climate_fx.js` / `pedestrians.js` 同规则落到 Windows 包内；探针 18/18、门禁 52/52、包内暴雨与春晴两档实跑取证。**

## 1. 规则与素材来源（唯一来源：Web 成品线）

| Web 文件 | 落到 Windows 的规则 |
| --- | --- |
| `web/play/src/climate_fx.js` | 4 套粒子：petals max 88 / leaves 64 / debris 52 / motes 40；数量表（与 Web 逐项一致）：春花瓣 clear 72 / cloudy 58 / light-rain 24 / humid 20；秋落叶 clear·cloudy 54 / light-rain 22 / 湿天气（storm·thunder·typhoon）10 / 其它 6；碎屑 typhoon 46 / storm 18 / 其它 0；浮尘 夏（day·golden × clear·cloudy）32、春（day·golden × clear）20。随机序列 mulberry32(20261218) 同序（每实例取色 1 次后 wx,wy,wz,vx,vy,vz,phase,spin,size,sway 共 10 次）。积分公式同 Web（debris：ax=3.8+vx·2.2+wind·7，ay=vy·0.35，az=−1.1+vz·1.4；mote：vx·0.3+sin(t·0.7+ph)·0.12；petal/leaf：wind·7.5·wk（wk 1.6 / 1.3）+ sin(t·1.6+ph)·sway）。彩虹 56 段弧、色相 0.78→0.0、s 0.58，湿天气转 clear/cloudy 自动亮 18 s |
| `web/play/src/pedestrians.js` | 14 行人（左右人行道各 7），mulberry32(7788) 同序；速度 1.05+r·0.55 m/s、身高 0.92+r·0.16 m、摆幅/相位同序；`umbrella = i % 7 != 0` → 12 人带伞；`showUmb = rain > 0.3`（WeatherRain：storm .88 / thunder .82 / typhoon .38 显示；light-rain .28 / humid .03 / clear / cloudy 不显示）；绕玩家 ±55/62/96 m 前后循环重置夹 [6,194]；不参与碰撞 |
| `ClimateDirector.cs` 的 `ClimateCatalog`（P1） | 天气 → 风速 `WeatherWind`（clear .08 / cloudy .12 / light-rain .12 / storm .24 / thunder .28 / typhoon .62 / humid .05）与 `WeatherRain` |

## 2. 代码

| 文件 | 职责 |
| --- | --- |
| `game/Assets/Scripts/Runtime/LookDev/ClimateFxDirector.cs`（新） | `[DefaultExecutionOrder(215)]` 单例：4 个 `ParticleSystem`（petals 88 / leaves 64 / debris 52 / motes 40）+ 程序化 64×64 贴图（petal 水滴 / leaf 叶形 / debris 五边形 / mote 径向圆斑）+ `Sprites/Default` 材质；`LateUpdate` 手动积分 + 以相机为中心 28×8.94×26 盒取模循环（x ±14、y 0.06..9、z cam.z−20..+6）；`SetParticles` 写 position/startColor(α=opacity×nearFade)/startSize=quad×size/rotation=(phase+t·spin·sp)·Rad2Deg（sp：debris 3.2 / mote 0.25 / 其它 1.0）；**贴脸渐隐**（距相机 0.8 m 透明 → 2.2 m 满强度，Windows 侧观感修正）；彩虹 56 段 × 径向 7 圈顶点色网格（`ApplyRainbowOpacity` 改 mesh.colors alpha，位置 (cam.x, 0, cam.z + 105)——Unity 相机朝 +z，Web 朝 −z 用 z−105）；湿天气转 clear/cloudy 自动 `SetRainbow(18)`；CLI `-climate-rainbow=<sec>`、`-climate-fx-off`；暴露 `FxVisible/PetalCount/LeafCount/DebrisCount/MoteCount/Wind/RainbowVisible/RainbowSec/RainbowOpacity/LastStatus`；日志 `[ClimateFx] fx(...)` |
| `game/Assets/Scripts/Runtime/M0Pedestrians.cs`（新） | `[DefaultExecutionOrder(160)]`，`[RuntimeInitializeOnLoadMethod(AfterSceneLoad)] Bootstrap()` 条件：非 `-pedestrians-off`、场景有 `RiderController` 且有 `M0_Sidewalk`；14 行人，每人 4 渲染器：Torso（Capsule 0.31×height·0.365）、Head（Sphere 0.23，#d8b498）、Legs（Cube 0.23×0.48×0.14，单块摆动 sw=stride·0.42）、Umbrella（程序化合并网格：8 边锥 r=0.62 h=0.24 + 6 边杆 y −0.81..+0.15）；`BodyParts=56`、`SharedMaterials=17`（躯干 8 色×0.8 + 头 + 腿 + 伞 7 色）；步态 stride=sin(t·speed·4.2+phase)、bob=|cos|·0.03、躯干 Euler(3.44, ry, sway·0.06·sin(t·1.1+phase)·Rad2Deg)；伞位随 tiltX/tiltZ 摆动；全部部件 `shadowCastingMode=Off`、材质 `enableInstancing=true` 且 **`renderQueue=2990`**（避开 WinSSAO DepthNormals 预通道对不透明队列的二次绘制，仍 ZWrite On，雨幕 Sprites/Default q3000 之后画）；`SetVisible/SetUmbrellaOverride/ApplyPartMask`（诊断位掩码）、`PartMask/UmbrellaVisible/UmbrellaCarriers/BodyParts/SharedMaterials/RainValue/LastStatus`；日志 `[Pedestrians] peds(...)` |
| `game/Assets/Scripts/Runtime/LookDev/ClimateDirector.cs`（改） | 新增 `FlashBoost/FlashFillIntensity/FlashBoostPeak/FlashFillPeak` 与 `M0_FlashFill`（无阴影方向光，色 0.84,0.90,1.0，Euler(52,−28,0)）；`ApplyWeather`：`flashEnv = clamp01(_flashLeft / 0.10)` → `postExposure = pe + flashEnv×1.3`（`EffectivePostExposure` 仍只记基值 pe，保 P1 断言）、`_flashFill.intensity = 2.4×flashEnv`；`Apply` 末尾调用 `ClimateFxDirector.Ensure().Apply(season, time, weather)`；`Apply` 重置 Flash* 与补光 |
| `game/Assets/Editor/WinClimateFxProbe.cs`（新） | 纯 Play 多阶段探针 `WinClimateFxProbe.Run`（`[InitializeOnLoad]` + SessionState，`SZDQ_CLIMATEFX_PROBE_DIR` 可覆盖输出，默认 `验收/Windows/P4-气候特效与街景生命-20261218/`）：固定机位 (4.4,2.4,8) rot(6,0,0) fov62 1600×900、禁 ChaseCamera、隐 HUD；9 锚点（春晴 / 夏晴 / 秋晴 / 夏台风前 / 夏暴雨 / 夏雷暴（先拍常态 06a 再等 FlashBoost>0.3 拍闪电瞬间 06）/ 夏黄昏晴雨后彩虹 07 / 夏小雨 08 / 冬晴 09）+ 消融（10/11 春晴特效开/关、12/13 暴雨行人开/关）+ 自动彩虹（雷暴→同帧切夏晴，RainbowSec≈17.96）+ 行人特写 14/15 + draw call 7 段测量（`Time.timeScale=0` 冻结 AI，全关 565 → 仅躯干 576 → 仅头 576 → 仅腿 576 → 行人全开 598 → 仅 FX 567 → FX+行人 600）；18 项 `checks` 键→布尔 |
| `tools/win_iteration_review.py` | 门禁 32 → 52 项：+P4 探针（及 3 项独立复核：9 锚点季节粒子/风速/雨伞对照 Web 规则表、闪电峰值>0.75 且补光>1.8 与彩虹仅黄昏锚点且 autoRainbowSec∈[10,25]、行人 14/56/17/12 + 粒子盒 0 越界 + dc 增量 0–45）；每份含 `[ClimateFx]` 的包内日志 2 项（计数/风速/visible 对照 Web 规则并核对 `[Climate] applied` 的 season/time/weather；`[Pedestrians]` 14/12/56/17）；+「至少一份包内日志同时带 [ClimateFx] 与 [Pedestrians]」汇总；旧 P2/P3 日志无这些行不触发新检查 |

**边界（如实）**：行人是**占位级造型**（胶囊躯干 + 球头 + 单块腿，无手臂、无独立双腿、无投影），不是 P6 角色动画产物；行人不参与碰撞、不阻挡玩家；S4/S5 专属街景与收窄视觉未做（W-ART-06 仍 open·P8）；第 3 轮建议里的非 R01 事件 HUD 呈现（W-PLAY-03）、7 结局接结算（W-PLAY-05）、AI 车流阻挡玩法评审（W-PLAY-02）不在本包范围，仍 open。

## 3. 验证证据

- 探针 `WinClimateFxProbe.Run`（`.build-logs/p4-climate-fx-probe-j.log`）：**pass=true，18/18**，输出 `验收/Windows/P4-气候特效与街景生命-20261218/win-climate-fx-probe.json`。
  - 9 锚点粒子/风速：春晴 petals 72 / motes 20 / wind 0.08；夏晴 motes 32；秋晴 leaves 54；夏台风前 debris 46 / wind 0.62 / 伞 True；夏暴雨 debris 18 / wind 0.24 / 伞 True；夏雷暴 全 0 / wind 0.28 / 伞 True；夏黄昏晴 motes 32 / rainbowVisible True / opacity 0.45；夏小雨 全 0 / 伞 False；冬晴 全 0 / 对照。
  - 闪电：`lightningAnchor5` lumNormal 38.54 → lumFlash 103.6，boostPeak 0.926、fillPeak 2.22；常态帧 06a 与闪电帧 06 分开归档。
  - 消融：春晴特效开/关像素差 0.451（ratio 0.0027，>0.20 阈值）；暴雨行人开/关差 3.54（ratio 0.0515，>0.20）；自动彩虹 17.96 s。
  - 行人：`autoInstalled=true count=14 bodyParts=56 sharedMaterials=17 umbrellaCarriers=12 sidewalkOk=true movedDelta=0.373`；粒子盒检查 `checked=92 violations=0`（x −9.45..18.14，y 0.35..8.74，z −11.69..13.5）。
  - draw call（`Time.timeScale=0`，`ProfilerRecorder(Render,"Draw Calls Count")` 有效）：全关 565 → 仅 FX 567（+2）→ 行人全开 598（+33）→ 全开 600（**总增量 35**，门禁预算 0–45）。
  - 探针迭代（`.build-logs/p4-climate-fx-probe-a..j.log`）：a 版 3 FAIL（期望表 ExpDebris[5] 误写 18，Web 实为 thunder 0；rainActive 误用 Lightning；dc 109 偏高→关投影 109→90）→ c 版彩虹不可见（顶点色只在内外两圈、alpha 全 0 → 改径向 7 圈 + z+105 + `_Color/_RendererColor` white）→ d 版卡死 600 s（`UpdateDrawCallSteps` 与 `AblationUpdate` 双重 `_subFrames++`，偶数步进踩不到 ==25）→ e 版 dc 漂移（AI 车流在动）→ 加 `Time.timeScale=0` → f 版 WinSSAO 预通道让行人每渲染器 2 dc（66/88）→ g 版 `renderQueue=2990` + 精简 4 渲染器/人 → h 版闪电峰值随帧率 0.83–0.93、阈值改 0.75 → i 版加行人特写 → j 版加贴脸渐隐，终版通过。
- P1 回归：`WinClimateProbe.Run`（`.build-logs/p1-climate-probe-regress.log`）**pass=true，11/11 无 FAIL**；meanLum 夏晴 67.2 / 夏阴 51.09 / 小雨 46.35 / 暴雨 38.78 / 雷暴 38.55 / 台风前 44.08 / 回南天 54.22 / 秋晴 68.01 / 冬晴 67.96；pe 0.03 / −0.08 / −0.12 / −0.29 / −0.31 / −0.19 / −0.19 / 0.03 / 0.03；雨粒 546 / 2022 / 2408 / 1456；storm/thunder flashes=1。P1 的 9 张图与 `win-climate-probe.json` 因新增行人/季节粒子已重拍并一并入库。
- 构建（`.build-logs\win-iter\build.log`，第二遍）：`[ConfigBundle] 写入 47 个配置 JSON`、`[BUILD] Windows-W3 结束：result=Succeeded sizeMB=155.12 time=00:00:13.98 errors=50 warnings=74`，**`error CS` 0 行**。第一遍构建出现 2 行 `error CS0246/CS0103 ClimateFxDirector could not be found`（Tundra 「requires additional run」同进程自动重试成功），留档 `.build-logs/win-iter/build-attempt1-transient-cs0246.log`；重打即 0 行（同 W-QA-07 现象）。
- 包内实跑（`-wet-road … -m0-event-autochoice -m0-event-autodrive -m0-event-autoquit -p3-event-rotation`）：
  - 暴雨（`.build-logs/win-iter/run-p4-storm.log`）：`[Climate] applied(season=summer, time=day, weather=storm, hour=16.00, wetness=1.00, brakeMul=1.40, lightning=True, label=夏 · 白天 · 暴雨)`、`[ClimateFx] fx(season=summer, time=day, weather=storm, wind=0.24, petals=0, leaves=0, debris=18, motes=0, visible=True)`、`[Pedestrians] peds(count=14, umbrellaCarriers=12, parts=56, sharedMaterials=17, …)`；`[M0Loop] 本轮结算 轮=1 用时=60.1s 里程=195m 最高速=25.0km/h 钱包=-50 状态=0 分支=R01/R01-C1(靠边接受检查)`；截图 `16-夏暴雨-包内实跑-开局.png`（HUD 气候行 + 人行道行人撑黄/深色伞 + 雨条 + 湿反光）、`17-…-S2.png`、`18-…-S3.png`、`19-…-结算卡.png`、`m0-loop-rounds-暴雨.json`。
  - 春晴（`.build-logs/win-iter/run-p4-spring.log`）：`[Climate] applied(season=spring, time=day, weather=clear, hour=16.00, wetness=0.03, brakeMul=1.00, lightning=False, label=春 · 白天 · 晴)`、`[ClimateFx] fx(season=spring, time=day, weather=clear, wind=0.08, petals=72, leaves=0, debris=0, motes=20, visible=True)`、`[Pedestrians] peds(14/12/56/17)`；结算 `用时=60.4s 里程=195m 钱包=-50`；截图 `20-春晴-包内实跑-开局.png`（行人无伞 + 人行道旁粉色花瓣小点）、`21-…-S2.png`、`22-…-结算卡.png`、`m0-loop-rounds-春晴.json`。
- 门禁 `python tools/win_iteration_review.py` → **52/52 通过**（`review-2026-12-18T10-23-11-325Z.json`）。
  - 反例（临时副本/临时改名，自测后校验 SHA256 还原）：A 缺 P4 探针 JSON → 48/49 FAIL「探针 P4 气候特效与街景生命：JSON 存在且 pass=true」；B 篡改探针台风 debris 46→40 → 51/52 FAIL「P4 探针：9 锚点季节粒子/风速/雨伞与 Web 规则独立复核一致」；C 篡改实跑日志 debris 18→30 且 parts 56→40 → 21/23 FAIL 2 项；C2 删掉日志 `[ClimateFx]` 行 → 21/22 FAIL「至少一份包内运行日志同时带 [ClimateFx] 与 [Pedestrians] 证据行」。
- 截图归档 `验收/Windows/P4-气候特效与街景生命-20261218/`：探针 01–15（含 06a 雷暴常态）+ 包内实跑 16–22 + `win-climate-fx-probe.json` + `m0-loop-rounds-{暴雨,春晴}.json`。

## 4. 遗留（已记 `问题清单.csv`）

- **W-ART-07（新，P2，open·P6）**：行人占位造型（胶囊躯干 + 球头 + 单块腿，无手臂、无投影），近景显假人感；特写近处伞面被画面边缘截断；留 P6 角色动画统一替换。
- **W-ART-08（新，低，open）**：碎屑粒子在 2.2 m 渐隐外仍显偏大（图 04 左上白色碎屑像小云团）；下轮可换贴图/再压尺寸。
- **W-ART-09（新，P2，open·待观感确认）**：雷暴闪电帧整屏亮度 38.5→103.6（+169%），补光 2.4×0.1 s 包络；瞬时帧可接受但需结合人眼观感与光敏安全复核（单闪 0.1 s、间隔 4–9 s）。
- **W-PERF-01（更新证据）**：P4 探针口径（冻结 AI、SSAO 开）基线 565 → 600 dc（FX +2、行人 +33，增量 35 在 0–45 预算内）；带 `-wet-road` 的 P1 实测稳态 950–1003 dc 仍超约 600 参考线，留 P7 三档画质统一处理。
- **W-QA-07（更新证据）**：新增 `ClimateFxDirector.cs` 后第一次构建再次出现 Tundra 附加重试 2 行 `error CS`（同进程自动恢复 Succeeded），第二遍构建 0 行；留档 `build-attempt1-transient-cs0246.log`。
- **W-ART-06（更新证据）**：P4 已补街景生命（行人/伞/季节粒子/彩虹/闪电补光），包内图 16/17 可见撑伞行人；但 S4/S5 仍无专属街景与收窄视觉，open·P8。
- 延续 open：W-PLAY-02（AI 车流物理阻挡）、W-PLAY-03（非 R01 事件无 HUD 呈现）、W-PLAY-04（短局两气候同序列）、W-PLAY-05（7 结局未接结算）、W-QA-03（EbikeDetail 悬空 guid）、W-QA-04（构建摘要 errors=50 噪声）、W-QA-08（Web 仍用自带常量，P8）。
- 下一包按路线为 P5 五层音频（`web/play/audio/` 48 项 Ogg、`AudioDirector`，需用户试听签收）或 P6 角色动画。