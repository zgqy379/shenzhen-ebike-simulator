# P11 界面打磨与拍照取证 · 证据包（2026-12-20）

- 基线：`728144f`（P10），隔离 worktree `feat/p11-polish`；不含并行会话未提交的 X-02..X-04/V3 电鸡/VehicleGarage/Web 改动。
- `win-p11-build.log`：Windows-W3 清洁构建，`result=Succeeded sizeMB=274.67 time=00:00:20.90 errors=0 warnings=38`，无 `error CS`。
- `win-p10-probe.json` / `win-p10-probe.log`：`WinP10Probe.Run -garage-off`，pass=True 8/8；测试后恢复原存档与偏好。
- `win-p10-tour.log` + `包内实跑/`：`SZDQ_MENU_TOUR=1` 1280×720，10 张 PNG；含 `[MenuP10] photo evidence ... bytes=509155 png=True count=1 err=`。
- `win-p10-tour-1024.log` + `响应式1024x700/`：同法 1024×700，10 张 PNG；拍照日志 `bytes=413386 png=True count=1 err=`。
- `拍照取证/szdq-city-photo-01.png`：1280 轮真实快门输出（509,155 B，PNG 头核验），无 HUD。
- 界面实拍 10 图：`p10-01-主菜单`（概念主视觉）/`p10-02-角色与载具`（收起看效果）/`p10-03-设置`（收工记录+查看存档码）/`p10-04-主菜单-见闻录存档码`/`p10-05-暂停菜单`/`p10-06-暂停-设置`/`p10-07-暂停-角色与载具`/`p10-08-手机-导航`/`p10-09-手机-消息`/`p10-10-手机-见闻存档`。
- 门禁：主工作区 `python tools\win_iteration_review.py` 78/78；详见 `验收/Windows/迭代闭环/`。