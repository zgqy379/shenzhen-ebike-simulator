# 第三方素材与许可（web/showcase）

本目录使用的全部第三方素材如下。除下表列出的素材外，其余贴图、模型、shader、代码均为本项目自制（Canvas 程序化生成或手写代码）。

## Poly Haven CC0 PBR 贴图

来源：https://polyhaven.com/ ，全部为 CC0 1.0 Universal（公共领域贡献，无需署名，保留记录以便审计）。

| 贴图组 | 用途 | 文件 |
| --- | --- | --- |
| `asphalt_02` | 路面颗粒/湿沥青微表面 | `assets/tex/asphalt_02_{Diffuse,Rough,nor_gl,AO}.jpg` |
| `concrete_tiles_02` | 人行道地砖 | `assets/tex/concrete_tiles_02_{Diffuse,Rough,nor_gl,AO}.jpg` |
| `brushed_concrete` | 建筑混凝土/水泥墙 | `assets/tex/brushed_concrete_{Diffuse,Rough,nor_gl,AO}.jpg` |
| `brick_wall_006` | 砖混住宅立面 | `assets/tex/brick_wall_006_{Diffuse,Rough,nor_gl,AO}.jpg` |
| `metal_plate` | 金属板/卷闸/机车金属件 | `assets/tex/metal_plate_{Diffuse,Rough,nor_gl}.jpg` |

CC0 1.0 全文：https://creativecommons.org/publicdomain/zero/1.0/

## Stability AI Stable Fast 3D（外卖保温箱 / 电鸡 GLB）

- 文件：`assets/models/delivery_box_sf3d_8k.glb`（7,568 顶点 / 13,690 三角面，含 BaseColor/Normal 贴图）、`assets/models/scooter_sf3d_8k.glb`（电鸡，1024 贴图）。两者均已用 Draco 压缩（分别 585,440→226,372 B、774,916→345,024 B），原始 GLB 保留在 `资产/图生3D/raw/`。
- 来源：输入概念图 `资产/图生3D/input/delivery_box_raw.png`、`scooter_1024.png`（本项目 AI 生成），经 Stability AI 官方 Stable Fast 3D Space 生成；完整生成与转换记录见 `资产/图生3D/README.md`。
- 许可：**Stability AI Community License**（年收入低于 100 万美元可免费商用，需随附协议副本与声明）。协议副本见 `资产/图生3D/LICENSE_stability_community.md`，全项目第三方声明见根目录 `THIRD_PARTY_NOTICES.md`。

**Powered by Stability AI**

## Google Draco（网格压缩解码器）

- 文件：`vendor/jsm/loaders/DRACOLoader.js`（three.js r160 官方 addon，MIT）、`vendor/jsm/libs/draco/{draco_decoder.js,draco_decoder.wasm,draco_wasm_wrapper.js,draco_encoder.js,README.md}`（Apache License 2.0，https://github.com/google/draco ）。
- 用途：解码经 `@gltf-transform/cli` Draco 压缩的 SF3D GLB。

## Three.js r160

- 文件：`vendor/three.module.js` 与 `vendor/jsm/`（postprocessing 含 GTAOPass、shaders 含 GTAOShader/PoissonDenoiseShader、math/SimplexNoise、geometries/RoundedBoxGeometry、objects/Reflector、loaders/GLTFLoader、utils/BufferGeometryUtils、FXAAShader 等）。
- 许可：MIT License，版权归 three.js authors（https://github.com/mrdoob/three.js ）。本地 vendor 化，无 CDN 引用。

## 字体

页面 HUD 使用系统中文字体回退（`system-ui, "Microsoft YaHei", "PingFang SC", sans-serif`），无随包字体文件；Canvas 招牌文字同样走系统字体。