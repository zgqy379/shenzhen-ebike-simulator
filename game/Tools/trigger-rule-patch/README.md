# trigger.rule 补丁生成器

**问题**：`game/Assets/Config/Events/*.json` 的触发条件是散文（`trigger.by` / `trigger.conditions`），
事件框架先读可选的 `trigger.rule`，缺失时回落到内置 `M1TriggerTable`。这让触发逻辑有一半不在配置里。

**本工具**：把内置映射导出成 `trigger.rule` 对象，写入 **补丁副本**（不碰 `Config/Events`），供数据会话评审后复制。

```bash
dotnet run --project game/Tools/trigger-rule-patch/TriggerRulePatch.csproj
```

产物：

| 路径 | 内容 |
| --- | --- |
| `out/Events/<ID>.json` | 完整事件 JSON，只在 `trigger` 下新增 `rule`，其余字段逐字保留 |
| `out/patch-report.json` | 12 个事件的规则种类、信号、是否解析为「配置来源」 |

当前实跑：**12 / 12 解析为配置来源（`TriggerRuleRef.Config`）**，退出码 0。

## 评审要点（数据会话）

1. `distanceM` 窗口来自 `trigger.by` 里写明的子段（T02 300–420、T04 620–800、R05 0–300、F01/F02 420–620），
   请与 S3 段描述 JSON 的节点位置核对；
2. `randomChancePerSecond = 0.1`（W01）对应 8–12 s 间隔，密度曲线节点位置落地后按 `scheduler.json` 校准；
3. `minViolationSeconds = 2`（R01）与 `Rules/event_spawn_rules.json` 的违规判定阈值核对。

## 采用方式

```bash
# 评审通过后（示例，逐文件确认后再覆盖）
cp game/Tools/trigger-rule-patch/out/Events/*.json game/Assets/Config/Events/
dotnet run --project game/Tools/events-selftest/EventsSelfCheck.csproj
```

事件自检里每个事件的 `trigger_source` 会从「内置适配表兜底」变为「配置自带 trigger.rule」；
全部 12 个都变后，可删掉 `M1TriggerTable`（或保留作迁移期兜底）。

## 边界

- 补丁不改任何既有字段；已在自检里比对 T01 除 `rule` 外与原文件一致。
- 规则种类与信号的语义见 `game/Assets/Scripts/Events/README.md` 的 `trigger.rule` 结构说明。