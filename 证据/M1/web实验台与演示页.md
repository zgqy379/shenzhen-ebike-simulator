# 证据 · web 轻量原型检查与干湿实验台（既有产出转写）

<!-- m1-evidence: status=已覆盖 kind=机器自检 -->

- 证据类型：**机器自检数据**（`web/checks/*.cjs` 实跑生成的结果文件）+ 只读转写
- 关联验收项：A6（晴/暴雨天气·原型侧）、A12（三种光照·原型侧）、B9（界面回归·原型侧）、B14（手感硬门槛·原型侧）、A2 / B30（浏览器实测记录）
- 原始输出留档：`证据/M1/raw/web-checks.txt`（只读转写）
- 被核对对象：`web/checks/web-qa-result.json`（47 项）、`web/checks/dry-wet-lab-result.json`（16 项）、`证据/web-审查-2026-12-14/result.json`（2 条页面记录 + 2 张 PNG）

## 为什么本条不能在本轮复跑

`web/checks/*.cjs` 会把结果**写回** `web/checks/*.json`，而 `web/` 属于本次的只读受约束目录，因此**不重跑检查脚本**，只转写既有结果文件。

复跑命令（仅在允许写入 `web/checks/` 时执行）：

```powershell
cd E:\深圳电鸡模拟器
node web\checks\web-qa-checks.cjs
node web\checks\dry-wet-lab-checks.cjs
```

本次留档来源：`证据/M1/raw/web-checks.txt`（转写命令 `python 证据\M1\tools\collect_readonly_evidence.py`，退出码 0）。

## 关键输出（原样摘录）

```
[web-qa-result.json] total=47 passed=47 failed=0 ranAt=2026-12-14T00:59:29.835Z base=http://127.0.0.1:61665/web/index.html
[dry-wet-lab-result.json] target=http://127.0.0.1:59642/web/experiments/dry-wet-motor/index.html total=16 passed=16 failed=0
[证据/web-审查-2026-12-14/result.json] ranAt=2026-12-13T16:58:23.244Z records=2
```

`web-qa-result.json` 的 47 项覆盖（全部通过，摘录）：

```
冒烟3 WebGL 实际出帧 | frames 41 → 84
冒烟6 4.5 秒接近 20 km/h（需求 5.3） | 19.5 km/h 用时 4.42 s
冒烟7 不超过 25 km/h 上限（需求 5.3） | 25.00 km/h
深度2 低速转弯半径实测 ≥ 1.8 m（需求 5.3） | 实测 3.150 m @ 10.8 km/h
深度3 高速转弯半径实测 ≥ 1.8 m（需求 5.3） | 实测 4.726 m @ 23.4 km/h
深度7 10 个 AI 车辆始终在车道内 | 10 辆，最大 |x|=0.582 m
深度9 30 秒连续输入后仍在出帧 | frames 4193 → 6431
深度10 draw call 在中档预算内（≤300） | calls 127, triangles 7990
深度14 手机横屏 844×390 HUD 不越界 | 全部在视口内
深度16 手机竖屏 390×844 HUD 不越界 | 全部在视口内
新增3 模拟按键后音频播放，playbackRate 随速度单调变化 | rate 0.079→0.742，主频 566 Hz @ 18.6 km/h
新增13 演示页 rain-neon：无错误 / 无外部请求 | draw call 629
```

`dry-wet-lab-result.json` 的 16 项（全部通过，摘录）：

```
实验5 页面显式标注「不是引擎实测」 | 横幅含免责与证据边界
实验6 列出需引擎侧复核的结论 | 7 条待复核
实验7 三种路面条件可切换且结果不同 | 制动 干 3.20 / 小雨 3.84 / 暴雨 4.48 m；起步打滑 干 0.00 s → 暴雨 1.38 s
实验8 干地 0→20 km/h 用时与需求 5.3 同量级（±25%） | 4.72 s（需求 5.3 = 4.5 s；实验台为简化模型，仅作量级对照）
实验10 重复运行离散度可读且有统计量 | n=8，制动距离 CV=0.00%，表 6 行
实验16 重复运行同种子结果可复现 | 同种子同 n → 同结果
```

页面审查记录（`证据/web-审查-2026-12-14/result.json`）：

```
实验台·暴雨预设   consoleErrors: []  consoleWarnings: []  externalRequests: []  failedResponses: []
演示页·雨夜霓虹   consoleErrors: []  consoleWarnings: []  externalRequests: []  failedResponses: []
```

## 边界（机器自检 ≠ 人工验收；原型 ≠ 引擎）

- `web/` 是 **Three.js 轻量原型**，不是团结引擎工程。本证据证明的是「原型侧行为正确」，**不能顶替引擎侧验收**：方案 B9 要求把浏览器原型的 133 项自动检查**移植到引擎侧**并全过，引擎侧 `game/Logs/m1-ui-checks.json` 从未产出。
- 干湿实验台的页面**自己声明「不是引擎实测」**，并列出 7 条待引擎复核结论；实验 8 的 4.72 s 是简化模型量级对照，**不是** 2.5 手感硬门槛的测量。
- 原型的 draw call 127 / triangles 7990 属于原型预算，**不能**与引擎的 ≤300 draw call 门槛对照。
- 「画面好不好看、听感对不对」仍需人工目检与试听。

## 人工验收缺口

| 缺口 | 说明 |
| --- | --- |
| 引擎侧 UI 回归 | 133 项检查尚未移植到团结引擎侧 |
| 引擎侧手感测量 | 干/湿刹车距离、0→20 km/h、最小转弯半径、倾角仍需引擎脚本测量（`game/Logs/m1-handfeel.json` 缺） |
| 三态光照目检 | 原型有暴雨/夜预设，但引擎三态截图与盲判未做 |
