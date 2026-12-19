# Windows 端 P10 · 全界面入口补齐

- 日期：2026-12-19
- 负责人：本会话 agent
- 上游：P9 界面与交互补齐（设计复审 6.7/10 通过；残余 W-PLAY-07「仍仅 `-city` 入口、无主菜单/暂停」等转 P10）
- 目标：把用户问的「游戏现在有几种界面」里 Windows 端缺失的界面全部补上——开始/主菜单、暂停菜单、设置页、角色与载具选择、手机浮层（导航 / 消息 / 见闻·存档），并接通「主菜单 → 城市 → 暂停/设置/换装 → 返回主菜单 / 重新开始」完整链路。

## 1. 交付范围

| 模块 | 文件 | 说明 |
| --- | --- | --- |
| 界面总控 | `game/Assets/Scripts/Runtime/Menu/GameMenuController.cs` | `[DefaultExecutionOrder(190)]`、`DontDestroyOnLoad` 单例 + `sceneLoaded` 重载状态机。主菜单：深色左侧品牌区「深圳电鸡模拟器」+ 右侧 5 项（开始骑行 / 角色与载具 / 见闻录与存档码 / 设置 / 退出游戏）；暂停菜单（Esc）：继续骑行 / 角色与载具 / 设置 / 重新开始本程 / 返回主菜单 + 进度/时间/钱包/店铺/路段/心态；设置页：画质 自动·流畅·均衡·电影、声音 静音/开启、显示 全屏/窗口；存档码面板：SZDQ1 复制/导入/合并；`SZDQ_MENU_PROBE=1` 强制主菜单、`SZDQ_MENU_TOUR=1` 包内 10 图巡览。普通双击（无自动化参数）默认停在主菜单；`-city` 仍直达城市保持 P8/P9 探针口径 |
| 角色与载具 | `game/Assets/Scripts/Runtime/Menu/RiderLoadout.cs` | 4 套下班装（白衬衫·下班装 / 浅蓝衬衫·清爽 / 炭灰外套·夜行 / 暖橙马甲·醒目）改骑手 `Topmat`/`Bottommat` 克隆材质颜色；5 款车漆（石墨灰 / 珍珠白 / 碧波蓝 / 暖阳黄 / 暗夜黑）改 `EBDetail_Body` 的 `_BaseColor/_Smoothness`；保留原贴图/法线；PlayerPrefs `szdq_menu_outfit_v1`、`szdq_menu_paint_v1`；`[RuntimeInitializeOnLoadMethod]` + `sceneLoaded` 给骑手挂 `RiderLoadoutView`；`Update` 对「sceneLoaded 现场挂载错过 Start 协程」做幂等兜底 |
| 存档桥接 | `game/Assets/Scripts/Runtime/Menu/MenuSaveStore.cs` | 主菜单未进城市即可读写 `city_best_p9.json`，复用 `P9BestFile`/`P9SavePayload` 与 `CityInteractionDirector.Checksum/Base64UrlEncode/Base64UrlDecode/FormatClock`，`Load/Persist/BuildCode/MergeCode/Normalize/SummaryLine` |
| 手机浮层 | `game/Assets/Scripts/Runtime/City/CityHud.cs` | Tab/J 旧见闻页替换为居中手机外框（刘海/状态栏/三 Tab）：导航（回家路线/进度/下一家店/天气/七店进度点）、消息（下班打卡 + 最新 Toast + 最近见闻）、见闻·存档（里程/店铺/照片/心态 + 条目 + SZDQ1 码框/复制/导入）；`PhoneTab`/`PhoneTabCount=3`/`SetPhoneTab`；收工结算卡 278→330px，新增「再来一程」「返回主菜单」 |
| 集成 | `City/CityModeDirector.cs`、`City/CityInteractionDirector.cs`、`LookDev/GraphicsQualityDirector.cs`、`M0Sfx.cs` | `LaunchOverride`（0 自动/1 强制城市/-1 强制主菜单）+ `sceneLoaded` 重挂城市；暂停时设置 `M0Input.InputLocked` 并早退；`GraphicsQualityDirector.SetAutoMode()/SetPinnedTier()`；`M0Sfx.SetMuted(bool)` |
| 探针 | `game/Assets/Editor/WinP10Probe.cs` | 编辑器 PlayMode 探针：主菜单 / 角色载具 / 设置 / 存档码 / 开始骑行 / 手机 / 暂停 / 返回主菜单与重启 8 项，输出 `win-p10-probe.json`；测试前备份存档与偏好、结束自动还原 |
| 门禁 | `tools/win_iteration_review.py` | `PROBES` 增 P10；新增 `check_p10_evidence`（探针逐项复核 + 1280/1024 两轮 10 图复核），总数 70→73 |

## 2. 关键规格

- 启动判定：强制主菜单 = 命令行 `-menu` 或 `SZDQ_MENU_PROBE=1` / `SZDQ_MENU_TOUR=1`；`-city`、`SZDQ_CITY_PROBE`、`SZDQ_CITY_P9_TOUR` 等自动化参数仍直达城市；batchmode 默认不挂主菜单（除非强制 probe）；`-garage-off` 视为非自动化参数（不抑制主菜单）。
- 暂停：Esc 打开时 `Time.timeScale=0`、`M0Input.InputLocked=true`；店铺/手机/拍照弹层打开时 Esc 归 `CityInteractionDirector` 关闭，菜单层用 `_wasModalLastFrame` 吞掉同帧 Esc，避免「关弹层顺手开暂停」；暂停内可开设置/角色载具，换装即时套到骑手；恢复时还原时间与输入。
- 画质：主菜单设置写 `szdq_menu_quality_v1`，自动=0 / 流畅=1 / 均衡=2 / 电影=3；命令行 `-quality=...` 仍优先用于探针与包内取证。
- 静音：写 `szdq_menu_muted_v1`，走 `M0Sfx.SetMuted` 与 M 键同效。
- 全屏：写 `szdq_menu_fullscreen_v1` 并维护 `FullscreenDesired` 意图值（编辑器 batchmode 下 `Screen.fullScreen` setter 可能不改实际值，面板与探针按意图/偏好判定；包内真实全屏由用户端验证）。
- 存档：SZDQ1 格式与 P9 完全相同，主菜单导入合并后立即持久化；探针测试结束恢复原存档与偏好，不污染用户存档。
- 包内巡览：`SZDQ_MENU_TOUR=1` → 主菜单 4 图 → 点「开始骑行」重载 → 城市暂停/设置/角色/手机 6 图，共 10 图；必须加 `-garage-off` 避免并行 `VehicleGarage` 自动弹窗。

## 3. 验收命令与证据

- 离线编译：`pwsh -NoProfile -File game\Tools\compile-check.ps1 -Out "$env:TEMP\ebike-compile-check-p10"` → 15 程序集全过（Runtime 59 源文件、Editor 44 源文件）。
- 探针：清 `SZDQ_CITY_*` 后 `Tuanjie.exe -batchmode -projectPath E:\深圳电鸡模拟器\game -executeMethod WinP10Probe.Run -garage-off -logFile .build-logs\p10-probe.log` → `pass=True` 8/8，exit=0，输出 `验收/Windows/P10-全界面入口补齐-20261219/win-p10-probe.json`。
- 构建：`$env:SZDQ_WIN_BUILD_DIR='E:\深圳电鸡模拟器\.build-logs\win-p10\build'` + `BuildScript.BuildWindowsW3` → `result=Succeeded sizeMB=289.04 time=00:00:17.16 error CS 0`；日志归档 `win-p10-build.log`。
- 包内巡览 1280×720：`SZDQ_MENU_TOUR=1` + `ShenzhenEbikeSim.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -garage-off "-cityshot-dir=<绝对目录>" -logFile <log>` → `TOUR BEGIN` → 10 张 shot → `TOUR FINISH shots=10`，exit=0、0 Exception；归档 `包内实跑/` 10 张（271–628 KB）。
- 响应式 1024×700：同法 `-screen-width 1024 -screen-height 700` → 10/10，归档 `响应式1024x700/` 10 张（254–528 KB）。
- 门禁：`python tools\win_iteration_review.py` → **73/73**（+P10 PROBES + `check_p10_evidence` 3 项），记录 `验收/Windows/迭代闭环/review-2026-12-19T14-24-12-216Z.json`、`review-latest.json`。
- 独立审查：`设计团队审查报告-P10全界面入口补齐-20261219.md`（6.8/10 通过，P0=0 P1=0）、`专家团审查报告-第11轮.md`（技术通过）。

## 4. 关键坑与修复

1. **sceneLoaded 重载后 `RuntimeInitializeOnLoadMethod` 不再触发**：首次点「开始骑行」重载后城市未启动，只有 legacy M0 在跑。改 `GameMenuController` 为 `DontDestroyOnLoad` 并订阅 `SceneManager.sceneLoaded`，城市/菜单两套状态在 `OnSceneLoaded` 重建；`CityModeDirector`、`RiderLoadout` 同样订阅；`LaunchOverride` 跨重载保留。
2. **角色载具底部重叠**：首轮实拍「当前：…」说明与「恢复默认」按钮同起点叠字。改为按钮 116px 固定左置、说明从 `panel.x+158px` 起并 `FitText` 截断；1280/1024 复拍无重叠。
3. **场景重载后骑手换装未套用**：`RiderLoadoutView` 在 `sceneLoaded` 回调中现场 `AddComponent`，其 `Start` 协程在该时序下未生效（探针 `not-applied`）。给视图加 `Update` 幂等兜底（key 变化或 `not-applied` 就补 `ApplyNow`）；复测城市首帧即 `outfit=浅蓝衬衫 · 清爽 / paint=碧波蓝`、重启后 `炭灰外套 · 夜行 / 暗夜黑` 均套用成功（changed=4）。
4. **编辑器 `Screen.fullScreen` 不翻转**：`ToggleFullscreenSetting` 原先读回 `Screen.fullScreen` 写偏好，batchmode 下永远 false。改维护 `FullscreenDesired` 意图值写偏好与面板显示；探针改为验证意图与偏好往返，实际全屏切换留用户端验证。
5. **探针存档检测误报**：探针在 `Run()` 读 `Application.persistentDataPath` 得到空路径导致 `diskOk=false` 且结束未还原存档；改统一用 `MenuSaveStore.SavePath` 并把备份放 `SessionState`，复测 `diskOk=true` 且测试后原存档（3 次/最佳 19:14）原样还原。
6. **暂停内 Esc 双触发**：菜单层在 `CityInteractionDirector` 之后执行，若先关店铺/手机再判 Esc 会顺手开暂停；加 `_wasModalLastFrame` 吞同帧 Esc。
7. **声音按钮文案**：「静音·开」语义含糊，改「声音开启·点击静音」/「已静音·点击恢复」；设置页底部去掉命令行提示改为用户向说明。
8. **并行会话**：工作区同时存在 `Vehicles/VehicleGarage`、`EbikeDetail` V3、`CityHighDetailEnhancer` R12 等未提交改动；P10 不依赖它们，包内巡览与探针一律 `-garage-off`、探针写 `-garage-off` 命令行；`EnterMainMenuState` 反射禁用已存在的 `VehicleGarage`，避免双弹窗。

## 5. 结果与边界

- 探针 8/8；包内 1280×720 10 图 + 1024×700 10 图；门禁 73/73；设计复审 6.8/10 通过（P0=0 P1=0）。
- 残余 P2：W-UI-04 角色与载具面板居中遮挡骑手（已改文案「收起面板即可看到」，建议 P11 做侧栏或独立 3D 预览）；W-UI-05 主菜单背景仍是 M0Demo 街景（含 Q 版行人/车库小屋），待接城市实景或专用主视觉；W-UI-06 1024×700 暂停按钮右侧编号略贴边、设置页行间留白偏大；W-PLAY-07 车流 0 仍在；W-UI-01/02/03、W-QA-18、W-ART-18 延续未动。
- 全屏切换的真实显示器变化未在编辑器/包内自动化验证（仅验证意图与偏好持久化）；繁体版整包换思源黑体尚未做；P5.1 听感与 P7/P8.1/P9/P10 人工目检待用户本人确认。
- 城市截图仅作低模城市原型视觉，不得作写实宣传；P10 证据构建的包包含并行会话未提交的 V3 电鸡、载具车库、R12 高模、店招增强等代码，P10 自有改动不依赖它们。