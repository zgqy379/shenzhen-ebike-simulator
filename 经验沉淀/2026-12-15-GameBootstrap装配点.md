# 2026-12-15 · GameBootstrap 装配点：六模块从「骨架」到「真正吃上真实配置」

## 问题

六模块骨架（Core / Config / Save / Game / Agents / World / Input / Platform / UI / Runtime / Events）与 Config 全套都已在 main 上，但**没有任何装配点把它们接通**。开工前核实到的四个断点：

1. `game/Assets/Scripts/Game/GameBootstrap.cs.meta` 的 `guid = 9983b3d049d49b3780c2bf4058da9d00`，在全部 `.unity` / `.prefab` 中搜不到 → `GameBootstrap` 从未挂进任何场景。
2. 全库 `AddModule` 只有 `GameBootstrap.cs` 的定义和 `EventDirectorModule.cs` 的注释，**零实际调用**。
3. `game/Assets/Scenes/M1_Segment.unity` 里 `m_Script` 集合为空 → 纯几何场景，无运行时脚本。
4. `GameBootstrap.configSubFolder` 默认 `Sample`，即便挂起来也只读 6 文档 / 23 条目的样例集，不是 36 文档 / 241 条目的真实集。

环境校正：任务书写「main HEAD a736d80」，实际本机 `main` 已在其上有一个本地提交 `6687438`（W5/W8 口径定版并修复离线自检引用）。本轮基于 `6687438` 工作树开展，未提交。

## 原因

1. **依赖方向把装配点卡死了**：`SZDQ.Game` 不能引用 `SZDQ.Events`（后者已引用 Game，反向引用成环）；`SZDQ.Game` 也看不到 `M0GameModule`（后者在 Assembly-CSharp）。所以「让 GameBootstrap 自己注册模块」在现有 asmdef 布局下不可行。
2. **场景是手工资产**：三个场景都在版本控制里，手改 YAML 既会撞并行任务，又会让「装配点」变成一次性手工操作，后续新场景还得重做一遍。
3. **默认配置值滞后**：真实配置集在上一轮（f1393bb）已收敛到 0 错误，`Sample` 只是历史默认值，没人回头改。

## 做法

### 装配方案：运行时胶水层，不碰场景

新增 `game/Assets/Scripts/Runtime/GameBootstrapAutoWire.cs`（Assembly-CSharp，不进任何 asmdef）。选它的理由：

- 顶层胶水层能同时看到 `SZDQ.Game`（GameBootstrap / IGameModule）、`SZDQ.Events`（EventDirectorModule）和 `M0GameModule`，正好绕开上面的成环约束——这也是 `M0GameModule` 注释里「界面数据源只能在胶水层做」的同一条边界。
- 沿用项目里 `M1PerfStats.cs` 的 `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]` 先例：场景加载完成后自动建物体、装配、启动，零场景 YAML 改动。
- 幂等：`FindObjectOfType<GameBootstrap>()` 发现场景已经手挂就跳过；建出来的物体 `DontDestroyOnLoad`，跨场景不重复装配。

**Awake 时序**：先 `go.SetActive(false)` → `AddComponent<GameBootstrap>` → 写 `configFolder/configSubFolder` → `AddModule` ×2 → `DontDestroyOnLoad` → `SetActive(true)`。这样 `Awake` 触发时读到的已经是真实配置与两个已注册模块，不依赖字段序列化默认值。

**装配顺序固定**：`M0GameModule`（先装输入 / 世界 / UI / 平台服务、HUD 快照源）→ `EventDirectorModule`（后从 `context.Config` 建事件目录与 director）。

**配置切真实集**：`GameBootstrap.configSubFolder` 默认值 `Sample` → `""`；胶水层同时显式赋 `ConfigSubFolder = ""`。`ConfigLoader.Load(root, null)` 即读 `Assets/Config/{Events,Rules,Tuning,AI,UI}`。双保险：胶水路径显式、手工挂路径也正确。

### 防 M0 双跑

选**遗留场景名单 + 显式关断开关**，不用白名单：

- 跳过名单 `LegacyScenes = { "M0Demo", "AssetChainDemo" }`，按 `SceneManager.GetActiveScene().name` 判定（忽略大小写）。M0 老逻辑（AICruiser / RiderController / M0Hud / M0TrafficPool）继续独占这两个场景。
- 命令行 `-m1-wiring-off` 可整体关断，便于回归老行为；新增未知场景默认会被装配，符合「新场景即 M1」的推进方向，不用每次改名单。
- 没选白名单：白名单要求每加一个 M1 场景就改一次代码，容易漏配；当前遗留场景只有两个，名单短且显式，风险可控。
- 没选「场景里放标记组件」：那等于改场景 YAML，违反本轮硬边界。

### 离线验证扩展

新增 `game/Assets/Tests/Shared/BootstrapWiringChecks.cs`（纯 C#，32 位 hex guid 的 .meta），在 `Program.cs` 汇总并落 `game/Logs/m1-wiring-selfcheck.json`。23 条 `WIR/` 断言覆盖：

- 装配点：`AfterSceneLoad` 回调、自建物体、`SetActive(false/true)` 时序、已有 bootstrap 时幂等、`AddModule` 签名未变；
- 配置：胶水显式置空、未指向 `Sample`、GameBootstrap 默认值已切空，`ConfigLoader.Load(root, null)` 真读真实集且文档/条目 > 0、错误 = 0；
- 装配顺序：`M0GameModule` 先于 `EventDirectorModule`，且各 `AddModule` 一次，两个类确实实现 `IGameModule`；
- M0 防污染：跳过名单与关断开关存在、三个场景 YAML 均未挂 GameBootstrap guid；
- 元信息：新增 .meta 为 32 位小写 hex、本轮新增与改动源文件 CR 字节为 0。

**诚实边界**：Unity 侧代码不能被 selfcheck 编译，装配顺序 / Awake 时序这类断言是**源码契约静态校验**，不是运行时行为证明；运行时证据文件 `game/Logs/m1-wiring-runtime.json` 只在编辑器或实机跑起来后生成，本轮没有。

## 证据

- 离线自检：基线 **222 / 0** → 扩展后 **245 / 0**（新增 23 条 `WIR/` 断言，失败 0）。命令：`dotnet run --project game/Tools/selfcheck/SelfCheck.csproj -- --game game --config-diagnostics`。
- 装配点专项证据：`game/Logs/m1-wiring-selfcheck.json`（passed=23 / failed=0，totalPassed=245 / totalFailed=0）。
- 全量与 S3 证据（本轮复跑覆盖）：`game/Logs/m1-phase1-selfcheck.json`、`game/Logs/m1-s3-segment-selfcheck.json`。
- 配置诊断：`game/Logs/m1-real-config-diagnostics.json` → 真实集 36 文档 / 241 条目 / **0 错误**，Sample 集 6 / 23 / 0。
- 离线编译（**未启动团结编辑器**，只调编辑器安装目录下的 Roslyn）：`game/Tools/compile-check.ps1 -Project game -Only runtime` → `Runtime (Assembly-CSharp) : 11 个源文件`、`[OK] 编译通过`。日志 `game/Logs/m1-wiring-compile-check.log`。这条证明胶水脚本能编过（含 GameBootstrap / M0GameModule / EventDirectorModule / JsonValue 引用），不证明运行期行为。
- 换行符：胶水脚本、两个新 .meta、Shared 断言、GameBootstrap.cs、Program.cs 与四份证据 JSON 的 CR 字节均为 0。
- 三个 `.unity` 场景本体 `git status` 干净，未改；工作树里 `M0Demo.unity.meta` / `AssetChainDemo.unity.meta` 的 56→32 位 guid 修复是**开工前既有**改动，非本轮所为。

## 独立发现（本轮未修）：M0Demo 的 AICruiser 脚本断链

- `game/Assets/Scenes/M0Demo.unity` 中 `m_Script` 引用 `c0232d7109f2f204f93c2cfe8d647617` **14 次**。
- 当前 `game/Assets/Scripts/Runtime/AICruiser.cs.meta` 的 guid 是 `3e6d7e848c579899b435e6e625ae6ae3`，两者不一致。
- 全 `Assets/` 范围搜 `c0232d7109f2f204f93c2cfe8d647617`，**只出现在 M0Demo.unity**，没有任何 .meta 与之对应 → 判定为断链：M0Demo 里那 14 个 AI 巡航脚本引用在编辑器里会显示为 Missing Script。
- **本轮未修**：修它要么改场景 YAML（违反硬边界），要么改 `AICruiser.cs.meta` 的 guid（会牵连其它引用），需作为独立任务并先确认 14 处引用的预期组件。这条断链也解释了为什么 M0Demo 的 AI 行为此前只能靠 `M0TrafficPool` 侧观察。

## 改动文件

新增：`game/Assets/Scripts/Runtime/GameBootstrapAutoWire.cs`（+.meta）、`game/Assets/Tests/Shared/BootstrapWiringChecks.cs`（+.meta）、本文档；本地证据 `game/Logs/m1-wiring-selfcheck.json`、`game/Logs/m1-wiring-compile-check.log`（Logs 不入库）。
修改：`game/Assets/Scripts/Game/GameBootstrap.cs`（默认值 + tooltip）、`game/Tools/selfcheck/Program.cs`（接入断言与证据）。
未提交 git；未启动团结编辑器；未碰任何场景 YAML 与开工前 M 状态文件（BuildScript.cs / M0TrafficPool.cs / MotorSound.cs / 各文档 / 任务看板.md）。

## 未验证

- 编辑器 Play 下的实际装配 dry-run：两个模块的 `Initialize` / `Tick` / `Shutdown` 调用顺序、`Awake` 时序、`DontDestroyOnLoad` 行为（硬边界禁止启动编辑器）。
- `game/Logs/m1-wiring-runtime.json` 运行时证据未生成（同上）。
- M1_Segment 场景里两个模块实际吃下真实配置的运行期结果；HUD 是否真的收到快照、事件是否真的触发（当前 `EventDirectorModule` 的 `SetRideState` / `PushSignal` 尚无玩法侧调用方，属后续 Story）。
- `-m1-wiring-off` 在 M0Demo 上的实机回归；Windows / Android / 鸿蒙带新胶水的出包与运行。
