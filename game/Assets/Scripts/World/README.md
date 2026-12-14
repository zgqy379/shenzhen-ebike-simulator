# SZDQ.World —— 路段与环境

**职责**：路段的加载与实例化。**环境（光照、雾、天空盒）仍由 M0 的 `SetupEnvironment` 负责。**

## 入口类型

| 类型 | 说明 |
| --- | --- |
| `IWorldSegmentProvider` | 路段提供接口：上层用这个接口拿路段，不碰具体实现。 |
| `RouteSegmentLoader` | 实现上面接口：读 JSON → 按 schema 校验 → 生成几何计划（`RoutePlan`）。失败返回 false + 错误文本，不抛异常。 |
| `RouteSegmentBuilder` | 把几何计划实例化成场景物体（网格 + 反射探针）。材质由调用方注入解析器（运行时拿不到 AssetDatabase）。 |

## 依赖

```
SZDQ.World → SZDQ.Config
```

校验与解析仍在 `SZDQ.Config`（纯 C#，可离线测）；这一层只负责「找文件 → 调它 → 把错误翻译成人话」。

## 与编辑器版的关系

编辑器版 `Assets/Editor/Segment/SegmentSceneBuilder.cs` 负责「落场景资产 + 导出逐物体清单」，
**实例化逻辑现在只有一份**（这里的 `RouteSegmentBuilder`），两边共用，避免漂移。

## 用法

```csharp
IWorldSegmentProvider provider = new RouteSegmentLoader();
RoutePlan plan; string error;
if (provider.LoadPlan(segmentPath, schemaPath, out plan, out error))
{
    GameObject root;
    RouteSegmentBuilder.Instantiate(plan, parent, group => material, out root);
}
```
