# M1 CC0 材质与 HDRI 素材库

本目录是 M1 内容型垂直切片所需的 **PBR 材质与 HDRI 环境光的入库件**，全部来自 CC0 源站（Poly Haven、ambientCG），零预算、无需注册、无需付费、可商用。
素材清单与来源许可见 `资产清单.csv`（一行一个文件）与 `资产清单.json`（完整元数据）。

> 本目录**不在** `game/Assets/` 下：编辑器实例由其它任务占用，且素材要经 12.7 门禁后再由引擎侧导入（见 `规划/M1-内容型垂直切片-设计方案.md` §4.2、需求 12.8 台账）。

## 目录结构

```
资产/
├─ 材质/<slug>/     # 每个材质一个目录，文件名 <slug>_<通道>_1k.jpg
├─ HDRI/<slug>/     # 每个 HDRI 一个目录，<slug>_1k.hdr（RGBE equirect）
├─ 来源证据/        # 每个资产抓下来的许可文字片段（<slug>.license.txt）
├─ 工具/            # 下载脚本与校验脚本（可复跑）
├─ 资产清单.csv     # 一行一个文件：用途 / 来源 URL / 作者 / 许可 / 分辨率 / SHA-256
├─ 资产清单.json    # 同一份数据的结构化版本（按资产聚合，含文件级明细）
└─ README.md
```

## 来源与许可（逐项可核对）

| 站点 | 许可 | 核对方式 |
| --- | --- | --- |
| Poly Haven | CC0 1.0 | 每个资产在 `资产清单.csv` 里给出**具体资产页面 URL**；`来源证据/<slug>.license.txt` 是抓取当天该页面上的许可文字片段；作者与源站最大分辨率取自 `https://api.polyhaven.com/info/<slug>` |
| ambientCG | CC0 1.0 | 同上，资产页面 `https://ambientcg.com/a/<AssetID>`；许可文字片段见 `来源证据/<AssetID>.license.txt` |

- Poly Haven 资产作者逐项写在清单的「作者」列（`/info/<slug>` 的 `authors` 字段，格式「摄影 / 处理 / 天空编辑」）。
- ambientCG 的站点 API 不返回作者字段，资产页也未公开标注作者，故「作者」列写明为社区贡献者并在备注中指向来源页面——**没有编造署名**。
- CC0 不要求署名，但按需求 12.8，来源与许可仍逐件登记，以便进 `game/Config/AssetLedger.json` 台账。

## 材质清单（M1 用途 → 文件）

入库分辨率统一 **1024×1024（1K）**，与需求 9.5「单张 ≤1024」的中档口径一致。

| M1 用途 | 资产 | 来源 | 通道 | 体积 | 状态 |
| --- | --- | --- | --- | --- | --- |
| 沥青路面（机动车道与一般路面） | Asphalt 02（Poly Haven） | <https://polyhaven.com/a/asphalt_02> | 基色 / 法线 / 粗糙度 / AO | 2.91 MB | 直接使用；**湿滑变体在引擎侧派生** |
| 非机动车道涂层基材（绿/红涂层） | Painted Concrete（Poly Haven） | <https://polyhaven.com/a/painted_concrete> | 同上 | 2.74 MB | 引擎侧染色后使用 |
| 混凝土（人行道、花箱、建筑基座） | Concrete Layers 02（Poly Haven） | <https://polyhaven.com/a/concrete_layers_02> | 同上 | 2.15 MB | 直接使用 |
| 混凝土（路口、路缘、跨线桥体块） | Concrete Pavement（Poly Haven） | <https://polyhaven.com/a/concrete_pavement> | 同上 | 3.29 MB | 直接使用 |
| 砖墙（城中村握手楼、旧楼外墙） | Brick Wall 006（Poly Haven） | <https://polyhaven.com/a/brick_wall_006> | 同上 | 3.15 MB | 直接使用 |
| 瓷砖/地砖（底商与骑楼地面） | Floor Tiles 08（Poly Haven） | <https://polyhaven.com/a/floor_tiles_08> | 同上 | 1.01 MB | 直接使用 |
| 金属（护栏、充电桩、空调外机、垃圾桶） | Metal Plate（Poly Haven） | <https://polyhaven.com/a/metal_plate> | 同上 | 2.67 MB | 直接使用 |
| 金属旧化（配电箱、垃圾棚、旧护栏） | Rusty Metal 02（Poly Haven） | <https://polyhaven.com/a/rusty_metal_02> | 同上 | 1.49 MB | 直接使用 |
| 店招面板底材（卷帘门、店招背板） | Painted Metal Shutter（Poly Haven） | <https://polyhaven.com/a/painted_metal_shutter> | 同上 | 2.07 MB | 底材直接使用；**霓虹发光层自制** |
| 玻璃幕墙（写字楼立面） | Facade 021 A（ambientCG） | <https://ambientcg.com/a/Facade021A> | 基色 / 法线(GL) / 粗糙度 / AO / **自发光** | 2.48 MB | 直接使用；自发光供夜间窗光 |
| 塑料件（外卖箱、车壳、坐垫壳体） | Plastic 018 B（ambientCG） | <https://ambientcg.com/a/Plastic018B> | 基色 / 法线(GL) / 粗糙度 | 2.80 MB | 直接使用（该资产无 AO 通道） |

材质合计 **26.76 MB**。

## HDRI 清单（时段预设 → 天光）

| M1 用途 | 资产 | 来源 | 说明 |
| --- | --- | --- | --- |
| 黄昏城市天光（17:30） | Joburg Central Sunset（Poly Haven） | <https://polyhaven.com/a/sunset_jhbcentral> | 城市天际线落日 |
| 蓝调 / 傍晚街景天光（18:30） | Modern Evening Street（Poly Haven） | <https://polyhaven.com/a/modern_evening_street> | 街面 + 街道灯光起 |
| 夜景天光（19:30+） | Shanghai Bund（Poly Haven） | <https://polyhaven.com/a/shanghai_bund> | 中国城市霓虹天际线，最贴合深圳夜景基调 |
| 晴天补光（环境反射与日光底子） | Kloofendal 48d Partly Cloudy（Pure Sky）（Poly Haven） | <https://polyhaven.com/a/kloofendal_48d_partly_cloudy_puresky> | 纯天空，无地面，便于单独打日光 |

均为 1024×512 equirect `.hdr`（RGBE），HDRI 合计 **6.00 MB**。

## 缺口与派生（不做假素材）

以下项目在 CC0 库里确实没有合适成品，按需求「不硬凑、不用来源不明资源」处理，**未下载任何替代品**：

| 项目 | 状态 | 原因 | 方案 |
| --- | --- | --- | --- |
| 店招霓虹发光面板（霓虹字、灯箱发光贴图） | 缺口 | Poly Haven 无 emissive/neon 贴图，ambientCG 搜 "neon" 0 结果 | 自制：引擎侧 emissive 材质 + 程序化/自绘文字贴花；面板底材用 Painted Metal Shutter |
| 深圳本地特有材质（握手楼瓷砖、防盗网、遮阳棚、骑楼柱面、特色卷帘门） | 缺口 | CC0 库无深圳本地建筑构件扫描件 | 以 CC0 砖墙/瓷砖/涂装金属为底，引擎侧程序化贴花与自绘招牌 |
| 道路标线贴花（停止线、斑马线、箭头、自行车标识） | 缺口 | 需求 12.3 定标线由程序化生成 | 引擎侧程序化贴花，不下载 |
| 地面湿滑变体（雨后反射） | 派生 | 无需外部素材 | 引擎侧由 Asphalt 02 派生：覆盖粗糙度 + 平滑法线，不单独入库 |
| 非机动车道绿/红涂层颜色 | 派生 | 无需外部素材 | 引擎侧对 Painted Concrete 做 Albedo Tint |

## 体积与预算

| 项 | 数值 |
| --- | --- |
| 入库总体积 | **32.77 MB**（48 个文件：材质 44 + HDRI 4） |
| 需求 9.5 场景贴图预算 | ≤250 MB → 本批占约 13% |
| 引擎导入后估算占用 | 1K 贴图按 ASTC/ETC2 压缩 + mip，单张约 1.0–1.7 MB，44 张约 50–75 MB；4 张 1K HDRI 转 Cubemap 后约 25–30 MB；**合计估 80–110 MB**，仍在 250 MB 预算内 |

压缩与取舍建议：

- **入库只带 1K**，这是需求 9.5 的中档口径，也是移动端包体最稳的选择。
- 若要升级 2K：Poly Haven 单材质 4 通道 2K JPG 约 4–8 MB，整批升级会让总量涨到 120 MB 上下，**不建议整批升**；只对玩家近景的沥青与店招两项升 2K（约 +10 MB）。
- **建议不进包的大文件**：源站的 4K / 8K / 16K 版本（如 Asphalt 02 的 8K 基色 JPG 38.8 MB、PNG 133 MB；HDRI 的 2K–16K 版本）、ambientCG 的 4K/8K ZIP、Poly Haven 的 PNG 与 EXR 版本——本批一律没下载，也没留原始压缩包。
- 引擎侧如需**位移（Displacement）**通道，Poly Haven 源站有（`Displacement` 贴图），按需单独取 1K，不预先入库。

## 引擎侧导入注意（容易踩的坑）

1. **法线方向**：Poly Haven 用的是 `nor_gl`（OpenGL 约定），Unity 常规导入即可；ambientCG 保留的是 `NormalGL`，**不要用 `NormalDX`**，否则凹凸反了。
2. **金属度未入库**：Poly Haven 与 ambientCG 的 metalness 贴图本批没取。金属类材质在引擎侧按常量给（金属 1.0 / 混凝土 0 / 塑料 0）；需要逐像素金属度再单独补 ambientCG 的 `Metalness` 通道。
3. **AO 是单通道**，Unity 导入时按需要决定是否走 SSAO 或直接乘进基色，别当颜色贴图用。
4. **HDRI 用法**：`.hdr` 导入为 Reflection Probe / 环境光源，1K 精度对反射与天光够用；**实时点光 = 0** 的纪律不变，店招与路灯的地面光斑仍走方案 §4.2 的「烘焙光照图 + 发光贴片」自制路线。
5. **玻璃幕墙的夜间窗光**：Facade 021 A 带 `Emission` 通道，可直接驱动夜间窗格自发光，不必额外做实时灯光。

## 复核方式

```powershell
# 1) 重跑下载（会重新拉取并重算 SHA-256；需要本机代理 http://127.0.0.1:7890）
python 资产\工具\下载与核对.py

# 2) 生成清单 CSV
python 资产\工具\生成清单CSV.py

# 3) 核对入库文件与清单中的 SHA-256 是否一致（退出码 0 = 全部通过）
python 资产\工具\核对校验和.py
```

清单里每条都带来源页面 URL、作者、许可、许可证据文件、分辨率、通道、体积与 SHA-256，核对时不需要凭印象。

## 未做 / 已知限制

- 未做引擎导入与实机目检（引擎实例由其它任务占用，且需过 12.7 门禁）。
- 未做贴图在引擎里的 tiling 与配饰（`Scale`）标定，需要在场景生成器里定。
- ambientCG 的两个资产未标注作者（站点不提供该字段），已在清单里如实写明。
- 全部 HDRI 为 1K；若夜景反射需要更细的城市轮廓，可单张升到 2K（单张 +6 MB 以内）。
