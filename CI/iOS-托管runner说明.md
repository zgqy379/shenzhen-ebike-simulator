# iOS CI 改用 GitHub 托管 macOS runner 说明

> 变更时间：2026-12-16　|　任务：M0-CLOSE-02　|　负责人：路远行（发布运营）
> 涉及文件：`.github/workflows/ios.yml`（本次唯一改动的工作流）、本文档。
> **未提交、未 push**。是否能跑出包，须由人工审批 push 后看 CI 实际结果。

## 1. 改了什么

| 项 | 改动前 | 改动后 |
| --- | --- | --- |
| Runner | `runs-on: [self-hosted, macOS, ARM64]`（依赖用户自己的 Mac） | `runs-on: macos-15`（GitHub 托管，公开仓库免费） |
| Xcode | 假定 runner 已装好 | 新增 `Select Xcode` 步：优先选已安装的 Xcode 16.4/16.3/16.2/16，接受 license 并打印版本；非 16.x 时给出 warning |
| 引擎定位 | 依赖仓库变量 `TUANJIE_EDITOR_PATH` 指向自托管机绝对路径，缺失即失败 | 新增 `Locate or install Tuanjie editor` 步：先读 `vars.TUANJIE_EDITOR_PATH`，再看镜像常见安装路径，最后可选按 `vars.TUANJIE_MACOS_PKG_URL` 下载安装；都找不到时明确失败 |
| License 激活 | 无条件要求三个 secret，缺失即失败 | 改为**可选**：有 `UNITY_EMAIL`/`UNITY_PASSWORD`/`UNITY_SERIAL` 才激活，缺失时 warning 后继续（构建步会报授权错误）；不新增任何凭据要求 |
| 预检 | 校验 `BuildIOSCI` 入口 | 保留该校验，另加团结引擎 1.11.3 版本断言 |
| 产物口径 | `BuildIOSCI` → `CODE_SIGNING_ALLOWED=NO` → Payload/zip → `ShenzhenEbikeSim-unsigned.ipa` → upload-artifact | **完全保留**；只在 job 级显式写了 `CODE_SIGNING_ALLOWED: "NO"` |
| 触发方式 | 仅 `workflow_dispatch` | **保留不变**（理由见 §5） |

已核实：`BuildScript.BuildIOSCI()` 确实存在于 `game/Assets/Editor/BuildScript.cs:292`，调用 `Build("iOS-CI", ResolveTarget("iOS"), Path.Combine(BuildRoot, "iOS"))`，输出 `Build/iOS`，与工作流 `BUILD_DIR: game/Build/iOS` 对齐。**不是缺口**。

## 2. 为什么选 `macos-15`（而不是 `macos-latest` 或 `macos-14`）

| 标签 | 结论 | 理由 |
| --- | --- | --- |
| `macos-14` | ❌ 不用 | 已于 **2026-11-02 退役**，GitHub 托管镜像不再提供该标签；写了就是必然排不到 runner |
| `macos-latest` | ❌ 不用 | 现已指向 **macOS 26**，镜像只带 Xcode 26.x。本项目是团结引擎 1.11.3（Unity 2022.3.62t20）的国内 fork，未在 Xcode 26 上验证，风险高；且 `-latest` 会静默漂移，今天绿明天可能红 |
| `macos-15` | ✅ 采用 | 固定版本（macOS 15 Sequoia），Apple silicon M1 / arm64，默认 **Xcode 16.4**，可切 16.0–16.3；公开仓库标准 runner 免费；按第三方集成文档 Xcode 16.3+ 的 zlib 变更需 Unity ≥ 2022.3.60f1，本项目 2022.3.62t20 满足；架构与原 `ARM64` 假设一致；镜像支持至 2027 年底 |

补充：M1 托管 runner 为 3 CPU / 7 GB 内存 / 14 GB SSD。若后续构建出现 OOM 或磁盘不足，备选 `macos-15-intel`（4 CPU / 14 GB 内存、同免费额度），需重新安装 Intel 版引擎。

## 3. 前置条件（必须说清，不能假装已经可用）

1. **团结引擎 1.11.3 可执行文件**：托管镜像**不预装**。二选一：
   - 仓库变量 `TUANJIE_EDITOR_PATH`：指向 runner 上已安装引擎的可执行文件（CI 环境路径，不是本机路径）；
   - 仓库变量 `TUANJIE_MACOS_PKG_URL`：1.11.3 macOS Apple silicon 安装包直链，仅在找不到编辑器时下载安装。
   两者都为空时，第二步预检会明确 `::error::` 失败。**注意**：官网下载页的常规入口需要登录团结账号；如果直链也需鉴权，则本方案无法做到「零配置」，需另行决定如何提供安装包——这一条未验证，见 §5。
2. **License（引擎授权，不是签名证书）**：团结引擎批处理构建依法必须有已激活许可证。既有的三个 secret（`UNITY_EMAIL`/`UNITY_PASSWORD`/`UNITY_SERIAL`）若已配置，工作流会自动激活；未配置则跳过，构建步会因授权失败。
   - 团结官方文档：命令行 `-serial/-username/-password` 激活只适用于 Plus/Pro；**个人版无序列号、需 Hub 激活**。若仓库只有个人版 License，本工作流现有激活命令不适用，需人工决定改用许可证文件方式。
   - **本任务未要求用户提供任何账号、密码、证书或序列号**；上述只是对既有配置的可选复用说明。
3. **网络**：runner 需能访问 GitHub、Unity 包管理器与（如启用）安装包直链。仓库内不写任何代理地址。
4. **不需要**：苹果开发者账号、签名证书、描述文件、TestFlight/App Store 提交权限——本期只出未签名 IPA。

## 4. push 后如何验证

本改动**尚未提交、尚未 push**。人工审批后：

1. 在 GitHub 仓库页面：Actions → **iOS Build (unsigned IPA)** → Run workflow（当前只有手动触发）。
2. 或用 CLI（任选其一，需本机已装 `gh` 并登录）：

```bash
gh workflow run ios.yml
gh run list --workflow ios.yml --limit 5
gh run view <RUN_ID> --log
```

3. 逐项检查日志里的关键步骤（对应工作流步骤名）：
   - `Preflight - iOS build prerequisites`：通过（含 `BuildIOSCI` 与 1.11.3 断言）。
   - `Select Xcode (16.x, compatible with Unity 2022.3)`：输出应为 `Xcode 16.x`。
   - `Locate or install Tuanjie editor`：打印引擎可执行文件路径；若报 `::error::`，说明两个仓库变量都未提供。
   - `Activate Tuanjie license (optional, only when secrets exist)`：有 secret 时激活成功；无 secret 时应只有 `::warning::`。
   - `Build Xcode project (iOS)`：`.build-logs/ios-build.log` 里应出现 `[BUILD] iOS-CI 结束：result=Succeeded`。
   - `Package unsigned IPA (simulator build)`：`game/Build/iOS/ShenzhenEbikeSim-unsigned.ipa` 存在且非空。
   - `Simulator smoke test`：`continue-on-error: true`，截图在 `.build-logs/ios-smoke/launch.png`；失败不影响产物归档。
4. 产物：Actions 运行页底部下载 `ShenzhenEbikeSim-iOS-unsigned-<run_id>`（30 天）和 `ShenzhenEbikeSim-iOS-logs-<run_id>`（14 天）。
5. 静态自检（本地可读，不动引擎、不要凭据）：`python CI/verify_project.py --root .`

## 5. 已知限制 / 未验证项（重点）

- **未本地实跑**：当前开发机无 macOS，无法在本机验证工作流；YAML 语法与静态前提可做本地检查，但**引擎能否在托管 runner 装起来、能否激活 License、能否出 .app 并冒烟，全部只能在 push 后由 CI 结果判定**。
- **免费 ≠ 可跑通**：托管 macOS runner 免费只解决机器成本；团结引擎安装包与许可证仍是需要解决的前置条件。本次改动把「自托管机器」换掉了，但没有（也不能在本任务内凭空）解决引擎分发与授权。
- **引擎安装包直链未验证**：`TUANJIE_MACOS_PKG_URL` 只是一个机制；是否存在免登录、可直接 `curl` 的 1.11.3 arm64 安装包，未核实。
- **个人版 License 的命令行激活路径不适用**：见 §3.2。
- **模拟器冒烟口径**：`BuildScript.BuildIOSCI()` 未显式设置 `iOSSDKVersion.SimulatorSDK`，产出的 `.app` 是否为模拟器可执行包未经实跑确认；若 `simctl install` 失败，需由程基岩在 `game/` 侧调整构建入口（本次不改 `game/`）。
- **资源约束**：M1 runner 7 GB 内存 / 14 GB 磁盘，Unity iOS + Xcode 可能吃紧。
- **无苹果真机**：项目侧没有 iOS 真机，本产物只供归档，不构成真机验收证据；不得在验收报告里写成已通过 iOS 真机验收。
- **触发策略未放开**：仍只手动触发。首次跑通前挂 push 会产生必然失败的红构建，故保持注释状态。

## 6. 审计

- 只改了 `.github/workflows/ios.yml`，未碰 `android.yml` / `ci-verify.yml` / `webgl.yml` / `任务看板.md`。
- 文件内无账号、密码、序列号、证书、密钥，无本机绝对路径；文本 LF。
- 未执行 `git commit` / `git push` / 任何发布动作；上线与触发方式变更由人工审批。
