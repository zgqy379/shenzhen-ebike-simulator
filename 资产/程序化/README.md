# M1 程序化场景几何

零预算下的道路／道具／建筑几何来源：**全部由本仓库的脚本程序化生成**，不含任何第三方模型，
许可为自制。1 单位 = 1 米，Y 轴向上，Z 轴沿路段前进方向。

## 目录

| 路径 | 内容 |
| --- | --- |
| `tools/geomlib.py` | 网格库：三角面累积、glTF 2.0 (.glb) 导出、包围盒统计、软件正交预览渲染 |
| `tools/generate.py` | 生成器：全部资产定义 + 参数表 + 主流程 |
| `tools/check.py` | 自检：直接回读 .glb/.png/metadata.json 核对三角面数、包围盒、尺度口径 |
| `models/<类别>/*.glb` | 几何本体（27 件） |
| `preview/<类别>/*.png` | 每件一张正交预览图（640×480） |
| `metadata.json` | 参数 ↔ 产物对应关系；每件的三角面数、包围盒、关键尺寸、尺度核对结论 |

## 运行

```powershell
# 全量生成（幂等，覆盖输出）
python 资产/程序化/tools/generate.py

# 改参数复跑
python 资产/程序化/tools/generate.py --set bike_lane_width=1.85 --set segment_length=12
python 资产/程序化/tools/generate.py --set seed=7 --set tower_floors=20

# 用外部参数文件
python 资产/程序化/tools/generate.py --params 资产/程序化/tools/params.json

# 产物自检（回读文件本身，退出码 0 = 全过）
python 资产/程序化/tools/check.py
```

`--out` 可指定输出根目录；默认 `资产/程序化/`。

## 导入方式

选 **glTF 2.0 二进制（.glb）**，因为它单文件自包含、引擎侧可程序化读、且便于脚本化校验。

- **团结引擎（Unity 2022.3 兼容）**：包管理器安装 **glTFast**（Unity GLTFast，MIT）或
  **UnityGLTF**；导入后按需在 Inspector 里把 Scale Factor 设为 1、勾选
  `Import > Generate Lightmap UV`（如需烘焙）。**注意**：本批几何没有 UV 与贴图坐标
  （材质由 CC0 材质任务接），导入时不要开 `Import Normals` 之外的重算法线选项，
  否则会覆盖脚本算好的平面法线。
- **若必须用 FBX**：用 Blender 批量转（`File > Import > glTF 2.0` → `Export > FBX`），
  导出时勾 `Apply Unit Scale=1.0`、`Apply Transform`，并**不要**勾 `Resample All`。
  单位口径一旦被 Blender 缩放到 0.01，非机动车道会变成 1.9 cm，尺度核对立刻失效。
- **Web / glTF 运行时**：可直接由 three.js `GLTFLoader` 或 glTFast 加载。

## 尺度口径来源

| 项 | 值 | 来源 |
| --- | --- | --- |
| 非机动车道净宽 | 1.9 m（可在 1.8–2.0 调） | M1 方案 §2.1/§4.2、需求 13.3；`check.py` 硬核对 |
| 机动车道宽 | 3.5 m × 每向 3 条 = 双向六车道 | 需求 6.2 S3「双向六车道主干道」 |
| 中央分隔带 | 2.0 m | 派生（三分离主干道常规） |
| 硬隔离占位宽 | 0.6 m | 派生 |
| 路缘 | 0.2 m 宽 × 0.15 m 高 | 派生 |
| 人行道 | 3.0 m | 派生 |
| S3 子段 | 300 / 120 / 200 / 180 m，合计 800 m | M1 方案 §2.1（`check.py` 核对总和 = 800） |
| 跨线桥下净空 | 5.4 m | 派生（需容小客车与公交） |
| 路灯总高 | 9.0 m | 派生（主干道照明 ≥8 m） |
| 写字楼层高 | 3.0 m | 派生 |
| 握手楼层高 | 3.0 m | 派生（城中村常见 2.8–3.0） |

标「派生」的是需求文档未给具体数字、由本任务按常规工程口径取的值；
**需求或方案里明确写死的口径（1.8–2.0 m、800 m 分段、六车道）一律照抄，未自行缩放**。

## 边界

- 本目录只做几何。**材质与 HDRI 由另一任务负责**，这里的材质槽只是占位灰
  （`metadata.json` 的 `material_slots_placeholder` 列出了每个模型需要哪些材质槽）。
- **主角与载具（电鸡）不在本目录**，由「主角载具 3D 资产链」任务负责。
- 产物暂不导入 `game/`：资产链验证通过后再由后续步骤导入，本轮未改 `game/` 与 `web/`。
