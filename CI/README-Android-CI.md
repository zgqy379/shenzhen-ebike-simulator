---
AIGC:
    Label: "1"
    ContentProducer: 001191440300708461136T1XGW3
    ProduceID: 0318fdbb00196b734d2da6db32d25afd_188992a9f6fb11f1b4df52540072b1e8
    ReservedCode1: jYdjJ1nhrzavTNe8+HJtPhFCw6AaA6L8hzoePvpdPkTiQdj+wwc2qPdKQa3582jVjcxekOK9WE0qi924sLCRv/FXb4NUkQLPQJFKHTKz3MILZJuAn67nmj2o0t7vNrEB+08megHsrzBoP3jQS2OEmhOA632ayDxNOsL8mDRCNHCZ3il1O+SaTlRtdpQ=
    ContentPropagator: 001191440300708461136T1XGW3
    PropagateID: 0318fdbb00196b734d2da6db32d25afd_188992a9f6fb11f1b4df52540072b1e8
    ReservedCode2: jYdjJ1nhrzavTNe8+HJtPhFCw6AaA6L8hzoePvpdPkTiQdj+wwc2qPdKQa3582jVjcxekOK9WE0qi924sLCRv/FXb4NUkQLPQJFKHTKz3MILZJuAn67nmj2o0t7vNrEB+08megHsrzBoP3jQS2OEmhOA632ayDxNOsL8mDRCNHCZ3il1O+SaTlRtdpQ=
---

# Android 出包 CI 接入说明（方案 C）

> 总览（四个工作流、secret 清单、必须人工处理的项）见 `CI/README.md`；本文只讲 Android 这条线的接入细节。


## 一、结论先说

GitHub 托管的 Actions Runner **无法直接构建本项目**，原因有两条硬约束：

| 约束 | 说明 |
| --- | --- |
| 引擎不存在 | 团结引擎未预装在 GitHub 托管 Runner 上，需自行下载安装（官方下载页为动态渲染，无稳定直链），单次构建启动成本极高 |
| 授权不存在 | 团结引擎构建必须持有已激活 License。个人版激活要么走 Tuanjie Hub 登录，要么命令行 `-username/-password/-serial` 激活，账号密码必须落到仓库 Secret 里 |

因此方案 C 的实际落地形态是：**工作流用 GitHub Actions 语法编写，Runner 用团结云开发（devops.unity.cn）的云端机器**。团结云开发本身就是 GitHub Actions 的扩展实现，语法一致，且云构建机器预装了团结引擎与自带的 JDK / Android SDK / Android NDK，正好绕开本机 `dl.google.com` 不可达导致 Gradle 依赖下载超时的问题。

## 二、三条路线对比

| 路线 | 依赖 | 能否绕开本机外网 | 许可证 | 落地难度 |
| --- | --- | --- | --- | --- |
| A 国内 Maven 镜像 | 改 Gradle 仓库配置 | 部分（AGP 未必全量镜像） | 本机已有 | 中，且易因镜像缺包失败 |
| B 纯 ASCII 路径 + 本机构建 | 把工程迁到 `E:\sz-ebike-build` | 否 | 本机已有 | 低，但仍卡 Gradle 下载 |
| **C 云构建（本方案）** | 团结云开发账号 + GitHub PAT | **是** | 由云平台侧提供 | 低，仓库侧已就绪 |

## 三、仓库侧已完成的准备

1. `.github/workflows/android.yml`
   - `runs-on` 使用团结云 mobile Runner 标签
   - `actions/tj-builder@v3`，`targetPlatform: Android`，`projectPath: ./game`
   - `buildMethod: BuildScript.BuildAndroidCI`
   - 产物通过 `actions/tj-upload-artifact@v2` 归档

2. `game/Assets/Editor/BuildScript.cs`
   - 新增 `BuildAndroidCI()`：CI 专用入口，不覆盖工具链路径，直接使用云构建提供的 SDK / NDK / JDK
   - `ConfigureAndroidTools()` 增加存在性判断：编辑器未内置 Android 模块（云构建机器常见）时跳过覆盖并回到环境变量 / 平台默认工具链，避免把不存在的路径写进设置导致构建失败

## 四、需要你做的接入动作

1. 登录 https://devops.unity.cn ，确认账号当前套餐（页面标注有免费版）。
2. 新建项目 → 选择「从 Git 同步」，填写：
   - Git 仓库链接：`https://github.com/zgqy379/shenzhen-ebike-simulator.git`
   - Git 用户名：`zgqy379`
   - Git 访问令牌：**GitHub Personal Access Token（不要填密码）**，scopes 至少 `repo`
3. 同步完成后，在云构建里开启自动构建，工作流文件即仓库中的 `.github/workflows/android.yml`。
4. 把 `runs-on` 替换为控制台给出的、与工程引擎版本 **团结 1.11.3 / 2022.3.62t20** 匹配的 mobile 标签。官方文档示例值为 `windows-server-2022-tuanjie-1.2.0-mobile-8c-16g`，版本号需以控制台实际清单为准。
5. 手动触发一次构建，在「构建记录」里下载 APK。

## 四点五、本机侧新发现（2026-12-13 编译校验日志）——结论已于同日 23:56 纠正

用 `Tuanjie.exe -batchmode` 启动本机编辑器做脚本校验时，日志出现：

```
Native extension for Android target not found
Native extension for OpenHarmony target not found
Native extension for WindowsStandalone target not found
```

**纠正（2026-12-13 23:56，本会话 agent 实测）**：这段日志**不能**说明本机缺 Android 模块。原先据此写下的「本机编辑器当前未安装 Android Build Support 模块」「本机也无法直接出 APK，必须先在 Tuanjie Hub 补装」是错误结论，已作废。证据：

1. 三个 target 同时报 not found，而本机 `Editor/Data/PlaybackEngines/` 下 `AndroidPlayer/`、`OpenHarmonyPlayer/`、`windowsstandalonesupport/` 三个目录**都存在**（AndroidPlayer 内 NDK、OpenJDK、SDK、`UnityEditor.Android.Extensions.dll` 齐全）。若真是缺模块，不可能三个同时缺又同时装着。
2. **本机已于 2026-12-13 22:07 成功产出 APK**：`game/Build/Android/ShenzhenEbikeSim.apk`，26,968,024 字节（25.72 MB）。独立验证：zip 184 条目、无损坏文件；`aapt2 dump badging` 读出包名 `com.szdq.shenzhenebike`、versionName 0.1.0、targetSdk 35、label「深圳电鸡模拟器」；含 `AndroidManifest.xml` / `classes.dex` / `resources.arsc` 与 `lib/armeabi-v7a/` 原生库。
3. 该记录写于 21:42，APK 产出在 22:07 —— 相差 25 分钟。`Native extension ... not found` 更可能是脚本校验所在的 batchmode 进程未能加载 native 扩展（探针进程环境），而非本机安装状态。

**走云构建的理由仍然成立**（零预算下免本机工具链、runner 路径为 ASCII、不受本机网络影响），但**不是因为本机缺模块**。本机 Android 构建链路已打通，见 `任务看板.md` Android 构建链路行。

顺带修正：同一个 batchmode 进程（PID 28924）已终止，工程不会被锁。

## 五、已知风险与验收口径

- **首轮耗时长**：`game/Library` 未入库（`.gitignore` 已排除），云端首次导入工程需要完整资源导入，可能十几分钟到数十分钟，属正常现象。
- **未配签名**：当前输出为引擎默认签名的 APK，仅供真机安装验证；上架前需补 keystore 与签名配置。
- **水印政策**：个人版免费使用的资质限制以团结官方授权政策为准，商用或超出财务规模门槛会触发打包后显示水印。
- **验收标准**：云构建日志出现 `[BUILD] Android-CI 结束：result=Succeeded`，且 artifact 内存在 `ShenzhenEbikeSim.apk`。

## 六、若必须留在 GitHub 托管 Runner

唯一可行做法是自托管 Runner：把本机注册为 Runner，由 GitHub 派发任务到本机执行。但这样构建仍跑在本机，`dl.google.com` 不可达的问题原样存在，等于退回路线 B，不具备方案 C 的意义。
*（内容由AI生成，仅供参考）*
