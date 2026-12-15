# CI 流水线说明（深圳电鸡模拟器）

本目录是**跨端构建流水线**的使用说明。当前仓库共有 4 个工作流，全部在 `.github/workflows/` 下。

| 工作流 | 做什么 | Runner | 触发 | 产物 | 现在能跑通吗 |
| --- | --- | --- | --- | --- | --- |
| `ci-verify.yml` | 静态校验：工作流 YAML 语法、工程静态前提（引擎版本 / 构建入口 / 依赖清单 / 忽略规则 / 无发布动作 / 无明文凭据） | GitHub 托管 `ubuntu-latest` | push 到 `main`（限 CI 与工程配置相关路径）、手动 | 校验日志 artifact | ✅ **是**，不需要引擎、不需要 License、不需要账号 |
| `android.yml` | Android APK 构建（`BuildScript.BuildAndroidCI`） | 团结云开发 mobile runner | push 到 `main`（限 `game/**`）、手动 | `ShenzhenEbikeSim-Android-<版本>` artifact（保留 30 天） | ⚠️ 需要团结云工程 + 匹配的 runner 标签（见下） |
| `webgl.yml` | WebGL 导出（`BuildScript.BuildWeb`） | 团结云开发 mobile runner | push 到 `main`、手动（可指定分支） | `ShenzhenEbikeSim-WebGL-<版本>` artifact（保留 30 天） | ⚠️ 入口未合入主工程；可用手动触发指定 `feat/web-export-2026-12` 先跑 |
| `ios.yml` | iOS 未签名 IPA + 模拟器冒烟 | **自托管 macOS**（`[self-hosted, macOS, ARM64]`） | push 到 `main`、手动 | `ShenzhenEbikeSim-iOS-unsigned-<run_id>` artifact + 日志/冒烟截图 artifact | ❌ 需要人工准备 macOS runner、引擎与 License，且 `BuildIOSCI` 入口尚不存在 |

> 平台构建一律「**只上传产物**」：没有签名、没有上架商店、没有创建 Release、没有推送镜像、没有部署站点。
> `CI/verify_project.py` 会把这几条当作硬规则检查，出现就判 FAIL。

## 一、触发方式

- 手动触发：GitHub 仓库页面 → Actions → 选工作流 → Run workflow。
- `webgl.yml` 的手动触发多一个输入框 `branch`：填 `feat/web-export-2026-12` 可以在**未合并分支**上直接跑 WebGL 构建
  （工作流会用这个值 checkout，产物同样归档）。
- 自动触发只挂在 `main` 的 push 上（团结云开发侧只保证支持这一种；`pull_request` 触发未经核实，暂不挂）。

## 二、产物与保留策略

| 产物 | 命名 | 保留 | 说明 |
| --- | --- | --- | --- |
| Android APK | `ShenzhenEbikeSim-Android-<buildVersion>` | 30 天 | 来自 `tj-builder` 的 `buildsPath` |
| WebGL 包 | `ShenzhenEbikeSim-WebGL-<buildVersion>` | 30 天 | `game/Build/WebGL/` 的完整 WebGL 输出（Brotli 压缩） |
| iOS 未签名 IPA | `ShenzhenEbikeSim-iOS-unsigned-<run_id>` | 30 天 | `ShenzhenEbikeSim-unsigned.ipa`（未签名，仅供验收归档） |
| 构建日志 | `*-buildlog-<run_id>` | 14 天 | 只在构建失败时上传，用于排障 |
| 静态校验日志 | `ci-verify-log-<run_id>` | 14 天 | `ci-verify.yml` 的输出 |

**构建日志不入 Git 的既有决定未被违反**：`.gitignore` 里的 `.build-logs/` 继续生效，CI 只把日志作为 artifact 暂存，
不写回仓库目录。证据与结论抄进 `经验沉淀/`。

## 三、缓存策略

- 缓存路径：`game/Library/PackageCache`（**只缓存依赖包**）。
- 缓存键：`pkgcache-<平台>-<hash(game/Packages/manifest.json, game/ProjectSettings/ProjectVersion.txt)>`，
  旧键前缀回落（`restore-keys`）。
- 不缓存整个 `game/Library/`：里面有带本机绝对路径的序列化产物，跨机复用不可靠，体积也压不下来。
- 缓存步骤带 `continue-on-error: true`：缓存服务不可用时不应让整个构建失败。

## 四、需要的 secret / 变量（只列名字与用途，仓库内不存任何值）

| 名称 | 类型 | 用途 | 谁来配 |
| --- | --- | --- | --- |
| `UNITY_EMAIL` | secret | 团结引擎命令行激活 License 的账号 | 人工在 CI 平台配置 |
| `UNITY_PASSWORD` | secret | 同上，账号密码 | 人工在 CI 平台配置 |
| `UNITY_SERIAL` | secret | 团结引擎个人版序列号 | 人工在 CI 平台配置 |
| `TUANJIE_EDITOR_PATH` | repository variable | 自托管 macOS runner 上团结引擎可执行文件的绝对路径 | 人工在 CI 平台配置 |

Android 与 WebGL 两条流水线**不需要仓库 secret**：License 由团结云侧提供，产物由 `tj-builder` 直接产出。

## 五、必须人工处理 / 必须先合并才能生效的项（按阻塞程度排序）

1. **团结云开发工程接入 + runner 标签替换**（阻塞 Android / WebGL）
   仓库里的 `runs-on: windows-server-2022-tuanjie-1.11.3-mobile-8c-16g` 是**按官方标签格式写的占位值**，
   必须换成控制台实际给出的、与团结 1.11.3 匹配的 mobile 标签。工作流里的「Assert engine version matches runner」
   步会在工程版本与预期不符时直接失败，避免用错引擎版本构建出不一致的包。
   接入步骤见 `CI/README-Android-CI.md`（团结云工程用 Git 同步本仓库 + GitHub PAT）。
2. **`BuildWeb` 入口未合入主工程**（阻塞 WebGL 在 `main` 上自动触发）
   `BuildWeb` 只在分支 `feat/web-export-2026-12`（提交 `74da067`）。合入前可用手动触发 + `branch` 输入跑该分支；
   合入后 `main` 上直接可用。工作流的预检步会给出这两条修复路径。
3. **`com.unity.visualscripting` 需从 `game/Packages/manifest.json` 移除**（阻塞 WebGL 编译）
   WebGL 平台没有 `UnityEngine.AIModule`，该包会导致编译失败。属于依赖清单变更，需项目侧拍板后再改。
4. **iOS：自托管 macOS runner + 引擎 + License + `BuildIOSCI` 入口**（阻塞 iOS 整条线）
   - GitHub 托管 macOS runner 上没有团结引擎、也没有 License，**直接不可用**；托管 macOS 分钟数免费与否不解决问题。
   - 备选是团结云开发的 macOS 构建机型（若存在），可改用与 `android.yml` 同样的 `tj-builder` 写法；
     该机型是否存在**未经核实**，故未写死在工作流里。
   - `game/Assets/Editor/BuildScript.cs` 还没有 `BuildIOSCI`（只做 `BuildPipeline.BuildPlayer`、不签名不导出），
     需要在 `game/` 侧补一个入口（本次任务不改 `game/`）。
5. **iOS 签名与上架**（本期不做）
   本期只要「CI 构建成功 + 模拟器冒烟」，产出未签名 IPA。签名证书、描述文件、TestFlight/App Store 提交
   一律由人工在后续里程碑处理，仓库内不得出现任何证书或密钥。
6. **国内网络下的依赖拉取**（可能阻塞任何一次真实构建）
   - 本机：`dl.google.com` 直连不可达，Android 构建走 ASCII 别名路径 `E:\sz-ebike-build\game` + 代理环境变量
     （`HTTP_PROXY/HTTPS_PROXY`），这也是当初选云构建的原因。
   - 云 runner：若 runner 出网受限，Gradle / npm / Unity 包管理器的下载会超时。需要人工在 runner 环境或
     团结云项目设置里配好代理或国内镜像，**不要把代理地址写进仓库**。

## 六、现在没有人工介入能跑到什么程度

- ✅ `ci-verify.yml`：现在就能跑。仓库内已用 `python CI/verify_project.py --root .` 本地跑通（当前 20 项 OK / 0 FAIL），
  该脚本同时被工作流调用，退出码非 0 即失败。
- ⚠️ `android.yml` / `webgl.yml`：语法与静态前提已自检通过（YAML 可解析、预检逻辑已写），但**一次都没有真实执行过**——
  需要团结云工程接入 + 标签替换后才能拿到第一条真实构建日志。
- ❌ `ios.yml`：除人工项外，`BuildIOSCI` 入口还不存在，预检步会按设计失败并给出提示。

## 七、本地复跑静态校验

```powershell
cd E:\深圳电鸡模拟器
python CI\verify_project.py --root .
```

退出码 0 = 无 FAIL。脚本只做静态检查（读文本、读文件），**不会启动引擎、不碰工程、不需要任何凭据**。
