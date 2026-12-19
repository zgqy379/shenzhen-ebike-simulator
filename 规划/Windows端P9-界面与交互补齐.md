# Windows 端 P9 · 界面与交互补齐

- 日期：2026-12-19
- 负责人：本会话 agent
- 上游：P8.1 城市视觉返工（设计复审 6.1/10 有条件通过，W-ART-18 / W-PLAY-07 转 P9）
- 目标：把 Windows 城市模式从「跑街演示」补齐到与 Web 对齐的正式界面与交互层：正式「收工 · 路牌与仪表」HUD、第一人称 3D 仪表、电影镜头、7 家店铺互动、拍照模式、见闻录 / `SZDQ1` 存档码、收工结算。

## 1. 交付范围

| 模块 | 文件 | 说明 |
| --- | --- | --- |
| 字体 | `game/Assets/Resources/Fonts/{SmileySans-Oblique.ttf,Barlow-SemiBold.ttf,*-OFL.txt}`、`RuntimeFont.cs` | 简体维持得意黑可单独用（标题/中文/弹层）＋数字 Barlow-SemiBold；`Get()` NotoSansSC 兜底；`GetDisplay()/GetDigits()` 供 HUD/UI 使用。繁体版预留整包换思源黑体 Heavy（本包不改） |
| 输入 | `M0Input.cs` | `InputLocked`、P9 键：E/P/V/C/Tab/J/Enter/Esc、1–4 选择、拍照 A/D/W/S 环绕缩放、鼠标左键拖动 |
| 镜头 | `ChaseCamera.cs` | `chase/first/far/cine-side/cine-front` 五机位；`CycleView()`、`NextCinematic()`、`SetCameraMode(mode, seconds)`、`SnapToTarget()`、`CameraLabel`、`IsCinematic`、`CinematicRemaining`；first 隐藏骑手 `visualRoot`；电影镜头 3 s 自动回基础视角 |
| 3D 仪表 | `CityDashboard.cs` | 256×128 点阵贴图，URP Unlit `_Cull=0`，挂 rider 根（不在 visualRoot 下，第一人称可见）；plane `(0,1.255,0.60)`、housing `(0,1.247,0.626)`、stem `(0,1.12,0.635)`；显示时钟/速度/电量；`DrawGlyph` 行翻转让字形正立 |
| 街景生命 | `CityStreetLife.cs` | 10 名骨骼行人（`skeletal=10 walkAnims=10`）+ 终点广场/街边 props（包内 63） |
| 交互总控 | `CityInteractionDirector.cs` | 7 店 16 商品（与 Web 同价/心态/耗时/左右侧）、摊位 7、店铺提示/购买/余额不足/离开/已访问拦截、拍照模式、见闻录、`SZDQ1` 导入导出（校验算法与 Web 逐位一致）、收工结算（7 结局规则、最佳用时取小、runs 取大）、`SZDQ_CITY_P9_TOUR=1` 8 图巡览 |
| 正式 HUD | `CityHud.cs` | OnGUI 玻璃拟态：左上路线卡（标题/进度/路名/剩余）、顶部时钟+天气、右上 4 chips（钱包/心态/店铺/镜头）、左下环形速度表+电量/限速/里程、右下键位卡、底部店铺 callout、Toast、电影镜头标、店铺菜单、拍照三分线叠层、见闻录/存档码、收工结算卡；`SelfCheck()`/`ValidateLayout()` 供探针 |
| 集成 | `CityModeDirector.cs`、`M0Hud.cs`、`RiderController.cs` | 城市模式创建 `CityInteractionDirector`；旧 M0Hud 城市模式早退；巡览期间跳过 `UpdateShots`；`FreezeMotion()` 供拍照/巡览冻结 |
| 探针 | `game/Assets/Editor/WinP9Probe.cs` | 10 项检查 + 7 张 RT 图，输出 `win-p9-probe.json` |
| 门禁 | `tools/win_iteration_review.py` | `PROBES` 增 P9；新增 `check_p9_evidence`：探针 JSON 逐项复核 + 包内 8 图/日志复核 |

## 2. 关键规格与对齐

- 店铺（格式 `id 侧 位置分位`，位置 `StartS + frac*(Total-StartS)`）：`sugar` L 0.0800（老街糖水铺：芝麻糊 5/6/4、杨枝甘露 8/8/5）、`tea` L 0.2175（手打柠檬茶：手打柠檬茶 6/6/4、鸡蛋仔 7/7/5）、`ball` R 0.3625（潮汕牛肉丸：牛肉丸汤 10/8/6、湿炒牛河 16/12/10）、`rice` L 0.5050（隆江猪脚饭：猪脚饭 15/12/10、卤蛋 3/3/2）、`noodle` L 0.6500（肠粉王：鸡蛋肠粉 8/7/5、牛肉肠粉 12/10/7、豆浆 3/4/2）、`conv` R 0.7975（24H 便利店：热豆浆 4/5/3、茶叶蛋 3/4/2）、`bbq` L 0.9325（不夜城烧烤：烤肠 6/6/4、炒粉 12/10/8、冰可乐 4/4/2）；商品格 `价格/心态/耗时`。
- 存档码：`SZDQ1-<base64url(UTF8 json)>.<checksum>`，payload `{v:1,c,e,t,ts,r}`，`h=7; h=(h*31+codePoint)>>>0; base36`；导入长度 ≤4096、校验前缀/版本/校验和；合并 chronicle 去重、单条 ≤60、上限 200；runs 取大；ending 规则；最佳用时取小。
- 第一人称：Web 端不显示 3D 仪表；Windows 按 P9 规格做「第一人称可见车头仪表」，以 3D 点阵屏实现并保留 HUD 读数。
- 收工：到达 `Total-6` 内触发 `MarkFinished`，`RideComplete=true` 后禁进店/禁拍照、可开见闻录、重复调用幂等。

## 3. 验收命令与证据

- 离线编译：`pwsh -NoProfile -File game\Tools\compile-check.ps1 -Out "$env:TEMP\ebike-compile-check-p9d"` → 15 程序集全过。
- 探针：清空 `SZDQ_*` 环境变量后 `Tuanjie.exe -batchmode -projectPath E:\深圳电鸡模拟器\game -executeMethod WinP9Probe.Run -logFile .build-logs\p9-probe.log` → `pass=True` 10/10，exit=0，输出 `验收/Windows/P9-界面与交互补齐-20261219/win-p9-probe.json` + `探针RT/` 7 图。
- 构建：`$env:SZDQ_WIN_BUILD_DIR='E:\深圳电鸡模拟器\.build-logs\win-p9\build'` + `-executeMethod BuildScript.BuildWindowsW3` → `result=Succeeded sizeMB=288.94 time=00:00:15.97`，`error CS` 0；日志归档 `win-p9-build.log`。
- 包内巡览：`SZDQ_CITY_P9_TOUR=1` + `ShenzhenEbikeSim.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -city "-cityshot-dir=<绝对目录>" -logFile <log>` → `TOUR BEGIN` → 8 张 `shot` → `TOUR FINISH shots=8`；输出 `包内实跑/` 8 张 1280×720 PNG（453–1,185 KB）；1024×700 同法复跑 8/8，归档 `响应式1024x700/` 2 图。`-cityshot-dir=` 必须等号形式。
- 门禁：`python tools\win_iteration_review.py` → **70/70**，记录 `验收/Windows/迭代闭环/review-2026-12-19T13-11-06-165Z.json`。
- 设计/专家审查：`设计团队审查报告-P9界面与交互补齐-20261219.md`（6.7/10 通过，P0=0 P1=0）、`专家团审查报告-第10轮.md`（技术通过）。

## 4. 关键坑与处理

1. **巡览/探针截图分工**：WinP9Probe 用 RenderTexture 拍 3D 场景（无 IMGUI HUD），正式 HUD 必须在打包 exe 里由 `SZDQ_CITY_P9_TOUR=1` 的 OnGUI 实拍；巡览设置 `IsP9TourActive` 让 `CityModeDirector.UpdateShots` 让路。
2. **3D 仪表位置/字形**：最初挂 rider 下面向/位置使第一人称看不到；改挂 rider 根并前置 0.60、上移 1.255；`DrawGlyph` 行坐标上下翻转后文字正立。第一人称只隐藏 `visualRoot`，仪表留在视野底中（视口 x=0.5 y=0.182）。
3. **巡览店铺提示点**：店铺在左侧 16.4 m，停在 `S-12` 追尾画面看不到摊/提示点偏；改 `S-15`（仍在 16 m 提示半径内）稳定触发。
4. **正式 HUD 可读性**：首轮包内实拍发现路线卡 0.66 透明度透出 3D 店招/地铁字、长路名溢出压「剩余」、结算卡后残留 Toast、chip「见闻」与见闻录「店铺 1/7」口径不一；依次用 `DrawGlass(fillAlpha=0.98)`、`FitText` 实测裁剪 + 右对齐留白、`!RideComplete` 抑制 Toast、chip 改「店铺」修正并重拍。
5. **编辑器 batchmode 限制**：`ScreenCapture` 在编辑器不落盘（`fileExistsInEditor=false`）；拍照落盘留 W-QA-18 在 P10 包内取证。
6. **并行会话**：工作区可能有别的会话产物（`CityShopfrontEnhancer.cs`、`AssetLedger.json`、`web/**` 等），禁止 `git add -A`；P9 证据包构建时包含该店招增强器（截图店招更清晰），但 P9 不提交、不依赖它。

## 5. 结果与边界

- 探针 10/10；包内 1280×720 8 图 + 1024×700 2 图；门禁 70/70；设计复审 6.7/10 通过（P0=0 P1=0）。
- 残留 P2：W-UI-01（3D 仪表外挂平板造型）、W-UI-02（1024 小字/站牌露出）、W-UI-03（提示条压骑手/外摆锚点弱）、W-QA-18（快门落盘未包内取证）、W-ART-18（低模残余）、W-PLAY-07（仍仅 `-city` 入口、无主菜单/暂停、车流 0）→ P10。
- 城市截图仅作低模城市原型视觉，不得作写实宣传；P5.1 听感与 P7/P8.1/P9 人工目检待用户本人确认。