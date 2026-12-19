# Windows 端 P11 · 界面打磨与拍照取证（2026-12-20）

## 1. 目标与范围

接 P10 复审残余 P2 与 P9 遗留 QA 项，在不触碰并行会话未提交改动（录屏视觉审查 X-02..X-04、V3 电鸡、载具车库、Web 改动）的前提下，基于 `728144f` 开隔离 worktree 完成：

1. **W-UI-05**：主菜单背景从 M0Demo Q 版街景换成 1920×1080 概念主视觉，页脚显式标注「主视觉为概念图（非实机画面）」。
2. **W-UI-06**：暂停/主菜单序号右移 10px；设置面板 480→540s、行距 62→58，补「收工记录」+「查看存档码」行，并清掉设置页底部内部技术文案。
3. **W-UI-04（缓解）**：角色与载具面板新增「收起看效果」按钮，更新副标题与提示；真正侧栏/3D 预览窗留后续。
4. **W-QA-18**：包内巡览真实调用 `CapturePhoto()`，等待 `ScreenCapture` 异步落盘，核对 PNG 文件头、字节数并归档；门禁新增 P11 检查。
5. **清洁构建回归**：隔离 worktree 重新跑 compile-check / WinP10Probe / Windows 构建 / 1280×720 + 1024×700 两轮 10 图巡览。

## 2. 改动清单

| 文件 | 改动 |
| --- | --- |
| `game/Assets/Scripts/Runtime/Menu/GameMenuController.cs` | 主菜单 `MenuBackdrop()` 读 `Resources/Menu/main_menu_bg`、右移放大 1.12×、1D 256px 渐变贴图 `MenuLeftGradient()`（避免分带条纹）、左缘补色；页脚加概念图标注；`DrawMenuItem`/`DrawPauseItem` 序号 `xMax-58s` 宽 34s、文字宽 `-72s`；设置 `ph=540s`、`rowH=58s`、新增收工记录行 +「查看存档码」、提示去掉自动化/命令行字样；角色载具底部改 `pw-426s`，新增「收起看效果」按钮与 `ShowNotice` 提示；`CityTourRoutine` 手机三 Tab 关闭后进入拍照模式→`OrbitPhoto(140,-24)`→`CapturePhoto()`→等落盘→校验 PNG 头→打印 `[MenuP10] photo evidence ...`→退出拍照→`TOUR FINISH shots=10` |
| `game/Assets/Resources/Menu/main_menu_bg.jpg` (+`.meta`) | 1920×1080 JPEG q86 342,179 B；源 `美术方向/01-写字楼下班-黄昏-v2.png` 裁掉底部白条（保留 2048×1146）再缩放 |
| `game/Assets/Resources/Menu/README.md` (+`.meta`) | 资源来源、用途、诚实标注与许可说明 |
| `tools/win_iteration_review.py` | `PROBES` 增 P11 探针回归条目；新增 `check_p11_evidence` 4 项（探针 8/8、清洁构建+两轮 10 图含主菜单 >280KB、W-QA-18 快门落盘与字节匹配、界面打磨代码/资源复核），接入 `main()`；73→78 项 |
| `验收/Windows/迭代闭环/问题清单.csv` | W-UI-05/W-UI-06/W-QA-18 改「已修复·P11」；W-UI-04 改「部分关闭·P11」；W-PLAY-07 复测证据同步主视觉已补、车流 0 仍在 |
| `验收/Windows/P11-界面打磨与拍照取证-20261220/` | `win-p10-probe.json/log`、`win-p11-build.log`、`win-p10-tour.log`、`win-p10-tour-1024.log`、`包内实跑/10.png`、`响应式1024x700/10.png`、`拍照取证/szdq-city-photo-01.png`、`README.md` |

## 3. 验收结果

- **隔离 worktree**：`E:\深圳电鸡模拟器\.worktrees\p11`（分支 `feat/p11-polish`，基线 `728144f`），不碰主工作区并行未提交改动。
- **离线编译**：`compile-check` 15/15（Runtime 55、Editor 43 源文件）。
- **探针**：`WinP10Probe.Run -garage-off` → `pass=True` 8/8，exit=0。
- **构建**：`result=Succeeded sizeMB=274.67 time=00:00:20.90 errors=0 warnings=38`，`error CS` 0。
- **包内巡览**：`SZDQ_MENU_TOUR=1 -garage-off` 1280×720 10/10、1024×700 10/10，exit=0，无 Exception；日志 `[MenuP10] TOUR FINISH shots=10`。
- **W-QA-18 快门落盘**：1280 日志 `exists=True bytes=509155 png=True count=1 err=`；1024 日志 `exists=True bytes=413386 png=True count=1 err=`；归档 `拍照取证/szdq-city-photo-01.png` 509,155 B，PNG 文件头核验通过且与日志字节数一致；照片为 1280×720 无 HUD 实拍（骑手/电鸡侧面，背景街边店铺）。
- **门禁**：`python tools\win_iteration_review.py` → **78/78**（见 `验收/Windows/迭代闭环/review-latest.json`）。

## 4. 关键坑

1. 隔离 worktree 首次 import/构建需重编 URP shader 变体，超过 4 分钟（两次被外层超时中断）；从主工作区 `game/Library` 复制 `ShaderCache`、`Bee`、`PlayerDataCache` 后构建 16–21 秒完成。主工作区并行构建仍在跑时只杀自己项目路径对应的进程。
2. `Start-Process` 返回的 PID 未必是真正的 `Tuanjie.exe` 子进程；构建完成以日志 `[BUILD] Windows-W3 结束` 为准，清理时按 `Win32_Process.CommandLine` 匹配 `.worktrees\p11\` 精确停止。
3. 分带绘制深→透明渐变会出竖向条纹；改用 256×1 RGBA32 贴图 + `ScaleMode.StretchToFill` 一次绘制即平滑。
4. 主菜单概念图不能只换底图：原左侧 56% 不透明块会遮住骑手且留着 M0Demo 质感；改为 1D 渐变 + 主视觉右移 8% 放大 1.12×，骑手落在品牌区与右栏之间；页脚必须标注非实机画面。
5. `ScreenCapture` 异步写盘：等待 `IsCapturingPhoto` 结束之外还要轮询 `File.Exists` 至多 1.2s；归档前删除旧 `CityPhotos/szdq-city-photo-01.png` 防止旧文件造成假阳性，并核对归档字节数与日志一致。
6. Unity 在隔离 worktree 构建时会改写 `ConfigBundle.json` 与 `UniversalRenderer.asset`（与 P11 无关），提交前 `git checkout --` 还原。
7. 清洁 worktree 缺少历史 `.build-logs/win-iter` 运行日志，门禁会误报 P7/P8/P8.1 包内实跑失败；需在主工作区（历史日志齐全）运行门禁得到 78/78。

## 5. 边界与下一步

- 清洁包 274.67 MB 只含提交基线 `728144f + P11`，**不含**并行会话未提交的 X-02..X-04 录屏修复、V3 电鸡、VehicleGarage、Web 改动；不拿该包宣称这些能力。
- 全屏真实切换、鼠标真实点击回放、P5.1 听感、P7/P8.1/P9/P10 人工目检仍待用户/人工；P11 未重跑 10min soak/帧预算（未改城市/性能路径）。
- 残余 P2：W-UI-04 真正 3D 预览/侧栏；概念主视觉与实机低模画面落差；W-PLAY-07 车流 AI 为 0；W-UI-01/02/03、W-ART-18 残余；繁体版整包思源黑体 Heavy 未做。
- 下一步：P12 可与并行会话的载具统一入口/录屏修复合流，做全量回归、成品包与用户验收单；优先补 W-UI-04 真预览与车流 AI。