# 证据 · 工程自检与 CI 流水线预检（机器自检）

<!-- m1-evidence: status=已覆盖 kind=机器自检 -->

- 证据类型：**机器自检**（脚本实跑，退出码 0）
- 关联验收项：A17 / B6（跨端）、B29（iOS CI 出 IPA）、B27 / B28 / B30（各端构建入口是否齐备）
- 原始输出留档：`证据/M1/raw/ci-verify.txt`（本轮实跑，原样保存）
- 被核对对象：`game/` 工程结构、`.github/workflows/*.yml`、`CI/verify_project.py`

## 复跑命令

```powershell
cd E:\深圳电鸡模拟器
python CI/verify_project.py
```

退出码：`0`

## 关键输出（原样摘录）

```
[OK]   存在 game/ProjectSettings/ProjectVersion.txt
[OK]   存在 game/Packages/manifest.json
[OK]   存在 game/Assets/Editor/BuildScript.cs
[OK]   存在 game/.gitignore
[OK]   存在 .gitignore
[OK]   引擎版本 团结 1.11.3（Unity 基线 2022.3.62t20）
[OK]   BuildScript 有 BuildAndroidCI（Android 云构建入口）
[OK]   game/.gitignore 忽略 Library/（缓存可安全跨 CI 复用）
[OK]   game/.gitignore 忽略 Build/（构建产物不入库）
[OK]   根 .gitignore 忽略 .build-logs/（构建日志不入 Git 的既有决定成立）
[OK]   .github/workflows/android.yml 有 runs-on
[OK]   .github/workflows/android.yml 无发布/外部副作用动作
[OK]   .github/workflows/android.yml 含缓存步骤
[OK]   .github/workflows/ci-verify.yml 有 runs-on
[OK]   .github/workflows/ci-verify.yml 无发布/外部副作用动作
[OK]   .github/workflows/ios.yml 有 runs-on
[OK]   .github/workflows/ios.yml 无发布/外部副作用动作
[OK]   .github/workflows/ios.yml 含缓存步骤
[OK]   .github/workflows/webgl.yml 有 runs-on
[OK]   .github/workflows/webgl.yml 无发布/外部副作用动作
[OK]   .github/workflows/webgl.yml 含缓存步骤
[WARN] manifest.json 仍含 com.unity.visualscripting：WebGL 平台编不过（无 UnityEngine.AIModule），WebGL 流水线需先移除（需项目侧拍板）
[WARN] BuildScript 缺 BuildWeb（WebGL 导出入口（M1 Web 交付，尚未合入主工程））→ 对应流水线会在预检步失败
[WARN] BuildScript 缺 BuildIOSCI（iOS 未签名 IPA 入口（尚未合入主工程））→ 对应流水线会在预检步失败
[WARN] .github/workflows/ci-verify.yml 未见缓存步骤（Library/PackageCache 冷启动慢）

汇总：OK 21 / WARN 4 / FAIL 0
```

## 这份证据说明什么

| 事项 | 结论 |
| --- | --- |
| 工程骨架与 `.gitignore` 纪律 | 21 项 OK，覆盖工程文件存在性、引擎版本、构建产物与构建日志不入库、CI 工作流无发布副作用 |
| Android CI 入口 | 已就位（`BuildAndroidCI`） |
| WebGL 流水线 | **预检会失败**：`BuildWeb` 未合入主工程，且 `com.unity.visualscripting` 在 WebGL 平台编译不过 |
| iOS 未签名 IPA | **预检会失败**：`BuildIOSCI` 未合入主工程 |
| FAIL 项 | 0 |

## 边界（机器自检 ≠ 人工验收）

- 这是**仓库结构与配置层面的自检**，不涉及任何一次真实云端流水线执行；本轮**没有** GitHub Actions 的运行记录。
- 「CI 构建出未签名 IPA」（方案 B29）与「CI 端 WebGL 出包」在当前工程状态下**做不到**，因为两个构建入口都还没合入主工程——这不是本证据能补上的缺口，只能靠改工程（`game/` 本轮受约束）。
- 账号、签名、提交表单由人做，agent 只准备材料。
