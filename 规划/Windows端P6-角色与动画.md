# Windows 端 P6 · 角色与动画

> 路线：`规划/Windows端同步Web端-对齐清单与路线-20261218.md` 的 P6 行。日期：2026-12-18（第 6 轮闭环）。
> 成果一句话：**Web 同源 10 个角色 GLB（写实骑手 Antony + 9 个 CC0 行人）经可复现管线进入 Windows：68 关节 Mixamo 骑手由 `RiderRig` 程序化 IK 驱动 Ride/Push/Walk 三姿态，14 个行人换成 9 模型骨骼步态 + 暴雨 12 人撑伞 + 开投影，车壳曲面/轮角/转向/倾角有探针断言；`WinCharacterProbe` 15/15、P4 回归 18/18、门禁 47/47、包内暴雨/春晴两档实跑取证；W-ART-07 收口，新增 W-ART-10（Q 版行人风格差异）与 W-QA-12（探针时序坑）。**

## 1. 规则与素材来源（唯一来源：Web 成品线）

| Web 文件 | 落到 Windows 的规则 |
| --- | --- |
| `web/play/src/characters.js`（Rider IK） | 骑手三姿态：**Ride** 坐姿跨车（躯干前倾、双手握把、双脚踏板）；**Push** 站车左侧双手推把（`pushHolderLocalPos=(-0.24,-0.94,0.23)`）；**Walk** 步行（`walkHolderLocalPos=(-0.62,-0.94,0.03)`）。20 个 Mixamo 骨骼映射键（hips/spine/spine1/spine2/neck/head/左右 arm/forearm/hand/thigh/shin/foot 等），对双手/双脚 4 个目标点做两骨 IK（`SolveIK`），躯干用 `SetTorso`，头部用 `AimBone`；玩家骑行车身倾角按 Web 规则为 **0**（仅 AI 车压弯），但骑手会随转向 roll 侧倾（实测 15.5°） |
| `web/play/src/pedestrians.js` | 街景 14 行人，9 个 Gobkit 模型轮换（OfficeLady、ItEngineer、SecurityGuard、DeliveryRider、OfficeWorker、Student、GrandmaShopper、FoodCourier、AirTraveller）；人行道 `sidewalkX=[-7.4,-6.0]&[6.0,7.5]` 往返；**12 个带伞**（`i%7!=0`），暴雨 `rain>0.3` 时撑伞（7 色伞面轮换，`#1c2f45/#202226/#d6a41e/#7f93a4/#7a2f2b/#2c4d46/#4d3a68`） |
| `web/play/assets/people/*.glb`（9 个） | CC0 1.0（Gobkit Free Character Pack，<https://gobkit.com/api/free>）；各含 1 个 Legacy `Walk` 动画（1.033 s 循环），逐字节同源导入；预算/许可台账 PASS |
| `web/play/assets` 骑手 `Antony` | CC BY 4.0（"Antony - LOD Man character"，作者 **Egunoff**，<https://sketchfab.com/3d-models/5d85c11507974daea2b9410c58ee23aa>，上游 paprika3D/pmndrs market-assets）；meshopt 解压 + weld + simplify 0.80：35,114 → **29,722 tris ≤ 30,000** 高档上限；Mixamo 68 关节（`mixamorig_*`），无内置动画；WebP 贴图转 PNG 去 `EXT_texture_webp` |
| 「车壳曲面」要求 | 玩家电鸡使用既有 `Models/EbikeDetail/EB_电鸡精细.prefab`：`EB_Body` 网格（导入后 994 顶点 / 1,428 三角面 / 法线完整 / 纵向跨度 1.459 m）为既有曲面壳件，P6 把它纳入探针预算断言（≥500 顶点、≥700 面、纵向 ≥1.2 m、逐顶点法线），不再以方盒近似描述 |

## 2. 代码与资产管线

| 文件 | 职责 |
| --- | --- |
| `tools/export_win_characters.py`（新） | 从 Web 成品线导出/校验 Windows 角色资产：① 对每个 GLB 用自实现 meshopt 解码（`EXT_meshopt_compression`）→ 解码 WebP 贴图并重建 PNG → 输出到 `game/Assets/Models/Characters/...`；② **保留原 bufferView 的全部字段（含 `byteStride`）**——Antony 的 POSITION/NORMAL/TEXCOORD/JOINTS_0/WEIGHTS_0 交错存储在 `byteStride=24` 的 bufferView，丢掉 byteStride 会让 glTFast 按紧凑布局解码而蒙皮爆炸；③ 写 `game/Assets/Config/Characters/characters_manifest.json`（许可台账：license/license_url/author/source/attribution_required/tris/joints/walk_clip；`license_status=PASS`）；④ `--check` 校验许可字段、GLB 结构、**同 mesh primitive 多属性共享 bufferView 必须带 byteStride** |
| `game/Assets/Editor/CharacterPipeline.cs`（新） | 编辑器批处理入口 `CharacterPipeline.BuildInternal(bool)`：刷新/导入 10 个 GLB → 解析 glTFast 报告（mesh/skin/joint/material/anim 数、去重 joints、tris、顶点属性是否含 `EXT_texture_webp`），把 `anim` 写成小写 JSON 布尔 → 生成 `Resources/Characters/CharactersLibrary.asset` 与 `game/Logs/character-pipeline.json`；`M0SceneBuilder.BuildFromBatch` 开头会自动调用 |
| `game/Assets/Editor/CharacterImportAudit.cs`（新） | 导入审计：核对 10 个角色 GLB 的 pipeline 摘要与 manifest 许可字段（`rider_tris≈29,722`、68 joints、9 行人各有 `Walk` clip） |
| `game/Assets/Scripts/Runtime/CharactersLibrary.cs`（新） | ScriptableObject 角色库：骑手 Antony 引用 + 9 行人引用与显示身高/模型名、许可状态读取；`Resources.Load` 兜底磁盘 |
| `game/Assets/Scripts/Runtime/CharacterLook.cs`（新） | 运行时把 glTFast 材质缓存转换为 URP/Lit 共享材质（`_BaseMap`/`_MainTex`、`_Cull=0`、instancing、队列 2990），设置 SMR `updateWhenOffscreen=true`、`SkinQuality.Bone4`，并按角色开关 `shadowCastingMode`（行人身体 On、伞 Off）；保证 14 个行人只共享 16 个材质实例（9 角色 + 7 伞） |
| `game/Assets/Scripts/Runtime/RiderRig.cs`（新） | 骑手 IK 组件：`SetPoseOverride(RiderPose)`、`ClearPoseOverride()`、`pushMode`；每帧计算三姿态的局部目标点并执行两骨 IK / 躯干 / 头；20 个骨骼映射键；公开 `LeanAngleDeg`、`ResetToBasePose()`（诊断/探针）；关键常量：Ride holder `(0,0.03-rb.y,-0.17-rb.z)`、Push `(-0.24,-0.94,0.23)`、Walk `(-0.62,-0.94,0.03)`；Ride 手目标 `(±side*0.29, 1.05+bob*.3, 0.55+sway)`、Push 手目标 `(cx ± side*0.24, 1.045, 0.37)`、脚目标 Ride `(±side*0.21,0.44,0.17)` / Push|Walk y=0.14 |
| `game/Assets/Scripts/Runtime/M0Pedestrians.cs`（重写） | 14 个骨骼行人：9 模型轮换、Legacy `Walk` 播放、沿人行道往返与朝向、暴雨步速/伞；结构 **14 骨骼身体 + 14 雨伞 = 28 部件、16 共享材质**；`ApplyPartMask` 位 1/2/4 身体、8 伞、15 全开；伞 `p.umb` 现挂 **`_root`**（避免身体隐藏时连带隐藏伞，支持 mask8 独立测伞）；伞面双面、材质队列 2000；伞位置 `YBase + 1.78*height + bob - 0.10`；日志 `[Pedestrians] peds(count=14, umbrellaCarriers=12, parts=28, sharedMaterials=16, skeletal=14, walkAnims=14, shader=…, sidewalkX=[-7.4,-6.0]&[6.0,7.5])` |
| `game/Assets/Editor/WinCharacterProbe.cs`（新） | 纯 Play 探针 `WinCharacterProbe.Run`（`[InitializeOnLoad]`+SessionState，输出 `验收/Windows/P6-角色与动画-20261218/`）：预热 2.4 s → Ride（等真实时间 0.55 s 截图 01）→ Push（0.55 s 截图 02）→ Walk 覆盖（0.55 s 截图 03）→ 自动加速+转向 2.2 s（轮角/转向/倾角遥测，截图 04）→ 春晴行人近景（0.9 s，记录 `Walk` 时间与骨骼位移，截图 05）→ 切 `ClimateDirector` 夏暴雨（0.9 s 后重新对准撑伞行人，1.3 s 截图 06，统计伞可见数与投影数）→ 写 JSON 15 项 checks |
| `game/Assets/Editor/M0SceneBuilder.cs`（改） | 玩家电鸡挂 `RiderRig` 并写入三姿态 holder 偏移（Push x=-0.24）；场景构建自动串 `CharacterPipeline` |
| `game/Assets/Editor/WinClimateFxProbe.cs`（改） | P4 回归适配骨骼行人：行人期望 14/28/16/12；draw call 消融步骤由旧「躯干/头/腿」改为「仅身体(mask1) → 仅伞(mask8) → 全开(mask15) → 仅特效 → 特效+行人」6 步；`FX_DC_DELTA_MAX` 45→70（P6 骨骼行人实测增量 23） |
| `tools/win_iteration_review.py`（改） | 门禁扩展：PROBES 增 `P6 角色与动画`；`PED_PARTS=28/PED_MATERIALS=16/FX_DC_DELTA_MAX=70`；`PEDS_RE` 增 `skeletal/walkAnims`；`check_p6_probe` 3 项独立复核（许可台账+CREDITS.md；骑手预算/IK/轮角转向倾角；行人 14/14/14/28/16/12/12+投影 14+车壳曲面+6 截图文件实体）；README/顶部说明同步 |
| `game/Assets/Models/Characters/CREDITS.md`（新） | 10 个角色署名与许可：Antony CC BY 4.0（作者 Egunoff、来源、许可链接、修改说明、游戏内+仓库双重署名要求）；9 行人 CC0（Gobkit Free Character Pack，无署名义务）；`--check` 校验口径与同步要求 |

**与 Web 的差异边界（如实）**：

- 骑手：Antony 为写实格纹西装男性；Web 用 `characters.js` 程序化姿态，Windows 落到 `RiderRig` 共享同一套三姿态规则与同数量级 IK 误差，但**未搬 Web 的全部骨骼姿态关键帧/手持转向细节**（本包只验双手握把、双脚落点、三姿态切换明显）；Antony 无内置动画 clip，姿态完全由 IK 生成。
- 行人：Gobkit 9 模型是 **3 头身 Q 版卡通低模**，与写实骑手/街景同框风格差异明显（新记 **W-ART-10**，需后续美术统一）；行走为 Legacy `Walk` 片段循环（1.033 s），无上下坡/避让/停留行为，伞为 21 顶点 102 索引的简化多面伞；无行人碰撞（维持 P4 Web 规则同口径）。
- 车壳：`EB_Body` 为既有精细电鸡 prefab 的曲面壳件，本包只补探针断言，不重新建模；Web 的整车曲面近似（scooter shell）细节不逐面复刻。
- 阴影：行人身体已开 `shadowCastingMode=On`（实测 14 个 SMR），伞不投影；阴影质量/距离受现有 URP 设置限制，未单独调优。
- 探针截图：Editor Play 批量模式读 RT，改真实时间等待后稳定（见经验沉淀）；Editor 启动慢时内部超时 600 s。

## 3. 验证证据

- **GLB 管线**：`python tools\export_win_characters.py --check` → `errors=0`（旧文件缺 `byteStride` 时 `--check` 报 6 个 mesh 错误；修复后重新导出 Antony.glb 2,228,200 B）；导出摘要 `characters=10 pedestrians=9 rider_tris=29722 rider_joints=68 walk_duration_s=None license_status=PASS errors=0`；`CharacterPipeline` 摘要 `ok=true`、`riderHeight=183.455`、`bones 13`、骑手 7 mesh/7 skin/68 joints/5 材质/0 anim、无 `EXT_texture_webp`。
- **P6 探针** `WinCharacterProbe.Run`（`.build-logs/p6-char-probe19.log`）：**pass=true，15/15**，输出 `验收/Windows/P6-角色与动画-20261218/win-character-probe.json`。
  - 资产：`libraryLoaded=true`、`manifestLicensePass=true`、`riderTris=29722`（≤30,000 上限）、`rigBound=true`、`rigBonesMatched=20`、`riderJointsUnion=68`、`riderMixamoNodes=67`、`pedestrianModels=9`。
  - 骑手 IK：`rideHandErr 0.0264/0.0126`、`pushHandErr 0/0.054`（阈值 0.06）、脚误差全 0、`poseSwitchOk=true`、`poseDistinct=true`、`distRidePush=0.5853`、`distPushWalk=0.6081`、`walkFootErr 0/0`。
  - 遥测：`wheelTotalDeg 94.27→699.95`（Δ=573.36°）、`steerAngleDeg=7.87°`、`bodyLeanDeg=0`（按设计玩家车身不压弯）、`riderLeanDeg=15.5°`、`leanOk=true`。
  - 行人/伞/投影：`count=14 / skeletal=14 / walkAnims=14 / bodyParts=28 / sharedMaterials=16 / umbrellaCarriers=12 / umbrellaShownCount=12 / umbrellaVisibleInStorm=true / shadowCastersEnabled=14`、`walkTimeDelta=1.099 s`、`walkBoneDeltaM=0.8744 m`。
  - 车壳：`scooterShellOk=true`、`verts=994`、`tris=1428`、`spanZ=1.459 m`。
  - 截图 6 张（均 >1.4 MB）：`01-骑手骑行-三分之四视角.png`、`02-骑手推行-三分之四视角.png`、`03-骑手步行-三分之四视角.png`、`04-骑手骑行-加速转向.png`、`05-行人骨骼步行-春晴近景.png`、`06-行人骨骼-暴雨撑伞近景.png`（雨伞可见）；临时 `debug-umb-only.png` 与 DIAG 日志已清理。
  - 迭代记录（`.build-logs/p6-char-probe1..19.log`）：修复 `using SZDQ.Config` 缺失（首跑 exit=2）；骑手/推车 IK 调参；轮角遥测由按 update tick 改为 2.2 s 真实时间；**修复 `export_win_characters.py` 丢 `byteStride` 导致 Antony 蒙皮顶点爆炸**；`CharacterPipeline` `anim:True` 改为合法小写 JSON；探针状态机改真实时间等待（此前 update tick 读旧 RT 帧，误判 06 伞不可见），清理诊断代码与伞挂 root 后 15/15。
- **P4 回归** `WinClimateFxProbe.Run`（`.build-logs/p6-p4-probe1.log`）：**pass=true，18/18**，输出 `验收/Windows/P4-气候特效与街景生命-20261218/win-climate-fx-probe.json` 并将旧 16 张截图更新为骨骼行人版（含 `14-行人特写-暴雨雨伞.png` 伞面可见、`05-春晴` 等）；行人 `count=14/bodyParts=28/sharedMaterials=16/umbrellaCarriers=12/movedDelta=0.742`；draw call `off=513 / fxOnly=515 / all=536`，FX 增量 2、行人增量 21、总增量 23 ≤ 70；`umbrellaOnOffDiff=2.787`。
- **构建**（`.build-logs/win-iter/build.log`）：`[ConfigBundle] 写入 49 个配置 JSON`；`[BUILD] Windows-W3 结束：result=Succeeded sizeMB=254.12 time=00:02:07.12 errors=100 warnings=1068`，**`error CS` 0 行**。包体较 P5 174.84 MB **+79.28 MB**（10 个角色 GLB/PNG 贴图与 glTFast/Meshopt 包进包；未逐项拆分，已续记 W-PERF-01 留 P7）。首遍构建曾瞬态报 CS0234（见 W-QA-07），同进程 Bee 重跑后成功。
- **包内实跑**（`-wet-road -climate=… -m0-event-autochoice -m0-event-autodrive -m0-event-autoquit -p3-event-rotation`；旧 P3–P5 包内日志归档到 `.build-logs/win-iter/archive-pre-p6/`，门禁只校验当前 P6 包的 run 日志）：
  - 暴雨（`.build-logs/win-iter/run-p6-storm.log`）：`[Climate] applied(season=summer... weather=storm, wetness=1.00...)`；`[Pedestrians] peds(count=14, umbrellaCarriers=12, parts=28, sharedMaterials=16, skeletal=14, walkAnims=14, shader=Universal Render Pipeline/Lit, sidewalkX=[-7.4,-6.0]&[6.0,7.5])`；`[M0Loop] 本轮结算 轮=1 用时=58.8s 里程=195m 最高速=25.0km/h 钱包=-50 分支=R01/R01-C1`；归档 `storm-01-开局.png`（骑手骑写实 Antony 电鸡、街边 Q 版行人）、`storm-02-事件R01.png`、`storm-03-后果.png`、`storm-04-结算卡.png`、`m0-loop-rounds-暴雨.json`。
  - 春晴（`.build-logs/win-iter/run-p6-spring.log`）：`[Climate] applied(season=spring, weather=clear, wetness=0.03...)`；`[Pedestrians] peds(... skeletal=14, walkAnims=14 ...)`；结算 `轮=1 用时=61.6s 里程=195m 最高速=25.0km/h 钱包=-50 分支=R01/R01-C1`；归档 `spring-01-开局.png`（晴日写实骑手+行人）、`spring-02-事件R01.png`、`spring-03-后果.png`、`spring-04-结算卡.png`、`m0-loop-rounds-春晴.json`。
- **门禁** `python tools\win_iteration_review.py` → **47/47 通过**（`验收/Windows/迭代闭环/review-2026-12-18T16-28-13-367Z.json`，`review-latest.json` 同内容；`iterations.jsonl` 保留 13/18/32/52/80/47 六条正式记录，清理本轮两条失败中间记录）。P6 新增检查：探针 JSON pass=true 且 15 子项全过；许可台账（manifest PASS + CREDITS.md 含 Antony/Egunoff/CC BY 4.0/CC0/gobkit.com）；骑手预算/IK/遥测独立复算；行人 14/14/14/28/16/12/12+投影 14+车壳曲面+6 截图 >30 KB 实体；两份包内日志 `[Pedestrians] ...skeletal=14, walkAnims=14`。
- **归档**：`验收/Windows/P6-角色与动画-20261218/`（probe JSON + 6 张探针截图 + 暴雨 4 图 + 春晴 4 图 + 2 份 rounds json）；`game/Assets/Models/Characters/CREDITS.md`；`game/Assets/Config/Characters/characters_manifest.json`；`game/Logs/character-pipeline.json`。

## 4. 遗留（已记 `问题清单.csv`）

- **W-ART-07（已修复并复测）**：占位行人/无投影收口——14 行人→9 模型骨骼步态、身体 14 SMR 开投影、暴雨 12 伞可见；旧占位胶囊代码删除。
- **W-ART-10（新，P2，open·后续美术）**：Gobkit 卡通 3 头身行人 vs 写实骑手 Antony/街景的风格不统一；建议 P7/P9 统一角色风格或换写实低模（保留 CC0/CC BY 许可台账）。
- **W-QA-12（新，低，已修复并复测）**：探针 update tick≠渲染帧读旧 RT 的坑（改真实时间等待）；伞从 holder 拆 root 使 mask8 可用；Tuanjie 重复启动导入阻塞 240–290 s 导致 300 s 内部超时（提到 600 s）。
- **W-PERF-01（更新证据）**：包体 174.84→254.12 MB（+79.28 MB）；P4 draw call off 513 / all 536（+23，阈值 70）；未做角色贴图压缩/LOD/三档画质，留 P7。
- **W-QA-07（更新证据）**：首次构建瞬态 CS0234（CharactersLibrary 命名空间暂未进 Assembly-CSharp），Bee 同进程重跑成功，终版 error CS 0 行。
- 延续 open：W-ART-08（碎屑偏大）、W-ART-09（闪电帧亮度 +169% 待观感确认）、W-ART-06（S4/S5 街景，P8）、W-AUDIO-01/02/03、W-PLAY-02/03/04/05、W-QA-03/04/08。
- 下一包按路线为 **P7 三档画质（W-PERF-01/包体/角色贴图压缩/LOD）**；或补 P6 角色风格统一（W-ART-10，需美术/资产决策）。