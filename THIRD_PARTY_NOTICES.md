# Third-Party Notices

本文件汇总「深圳电鸡模拟器」仓库与发行包中使用的全部第三方素材、字体、库与数据，以及各自许可与署名。
除下表列出的第三方内容外，其余贴图、模型、音频、shader、代码与文案均为本项目自制（程序化生成或手写）。
逐资产的来源 URL、作者与 SHA-256 见 `资产/资产清单.csv` / `资产/资产清单.json`、`game/Assets/Config/AssetLedger.json`、
`web/play/assets/CREDITS.md`、`web/showcase/CREDITS.md`、`game/Assets/Models/Characters/CREDITS.md`。

## 1. Stability AI — Stable Fast 3D

**Powered by Stability AI**

This Stability AI Model is licensed under the Stability AI Community License, Copyright © Stability AI Ltd. All Rights Reserved.

Used in this repository for the M0 delivery-rider insulated box (`Delivery_Box_SF3D.obj`, `DeliveryBox_BaseColor.png`, `DeliveryBox_Normal.png`, `EBDetail_DeliveryBox.mat`), generated on 2026-12-17 via the official `stabilityai/stable-fast-3d` Hugging Face Space from project-owned concept art (`资产/图生3D/input/delivery_box_raw.png`). The model was modified: mesh scaled to scooter rack coordinates, exported to OBJ, textures extracted as 1024×1024 PNG, and packaged as a Unity URP/Lit material.

The full Stability AI Community License text is shipped inside every game build as `StreamingAssets/LICENSE_stability_community.txt` alongside `StreamingAssets/THIRD_PARTY_NOTICES.txt` (source copy in repository: `资产/图生3D/LICENSE_stability_community.md`). Contact/entity: individual project under US$1,000,000 annual revenue; if that threshold is exceeded, an enterprise license from Stability AI is required.

Also used for the Web build: `web/showcase/assets/models/scooter_sf3d_8k.glb` (electric scooter prop, generated 2026-12-17 on the same Space from `资产/图生3D/input/scooter_1024.png`, Draco-compressed for Web). Both Web GLBs are decoded with Google Draco (`web/showcase/vendor/jsm/libs/draco/`, Apache License 2.0) via three.js `DRACOLoader` (MIT).

## 2. 角色模型

### 2.1 Antony - LOD Man character（CC BY 4.0，需署名）

- 作者：Egunoff（https://sketchfab.com/3d-models/5d85c11507974daea2b9410c58ee23aa）
- 许可：Creative Commons Attribution 4.0 International（CC BY 4.0）https://creativecommons.org/licenses/by/4.0/
- 修改：Web 端经 paprika3D 优化并以 meshopt 压缩（`web/play/assets/antony-lod-man-character-5d85c1.glb`）；Windows 端由 `tools/export_win_characters.py` 转为 Unity 用 FBX/prefab（`game/Assets/Models/Characters/`），并接入 `RiderRig` 解析式 IK 骑行/推行/步行姿态。
- 署名文本：**"Antony - LOD Man character" by Egunoff, licensed under CC BY 4.0. Optimized for the web by paprika3D.**

### 2.2 Gobkit Free Character Pack（CC0 1.0）

- 来源：https://gobkit.com/api/free （说明 https://gobkit.com/about ）
- 许可：CC0 1.0 Universal（公共领域贡献，无署名义务，此处自愿注明）
- 内容：9 个现代职业角色（OfficeLady / ItEngineer / SecurityGuard / DeliveryRider / OfficeWorker / Student / GrandmaShopper / FoodCourier / AirTraveller），用于 Web 端行人（`web/play/assets/people/*.glb`）与 Windows 端街景行人（`game/Assets/Models/Characters/`）。

## 3. 字体

| 字体 | 许可 | 用途与位置 |
| --- | --- | --- |
| Noto Sans SC（Regular 子集） | SIL Open Font License 1.1 | 引擎内 UI 随包字体 `game/Assets/Resources/Fonts/NotoSansSC-Regular.otf`（许可文本 `NotoSansSC-LICENSE.txt`） |
| 思源黑体 Source Han Sans TW Heavy | SIL Open Font License 1.1 | `UI设计/字体/SourceHanSansTW-Heavy.otf`（`SourceHanSans-OFL.txt`） |
| 得意黑 SmileySans Oblique | SIL Open Font License 1.1 | Web 标题字体 `UI设计/字体/SmileySans-Oblique.ttf`（`SZDQ-Display-OFL.txt`） |
| Barlow SemiBold | SIL Open Font License 1.1 | Web 数字/英文标签字体 `UI设计/字体/Barlow-SemiBold.ttf`（`SZDQ-Digit-OFL.txt`） |

## 3.1 随包许可文件（StreamingAssets）

每次正式构建均在 `StreamingAssets/` 内置以下可直接查阅的许可全文：`LICENSE.txt`（自制代码 MIT 许可与范围说明）、`THIRD_PARTY_NOTICES.txt`（第三方署名汇总）、`LICENSE_stability_community.txt`（Stability AI Community License 全文）、`Fonts/SmileySans-OFL.txt`、`Fonts/Barlow-OFL.txt`、`Fonts/NotoSansSC-LICENSE.txt`（字体 OFL 1.1 全文）。游戏内「设置」页同时展示 Antony（CC BY 4.0）、Powered by Stability AI 与地图 © OpenStreetMap contributors 署名。

## 4. 代码库与工具

| 组件 | 许可 | 位置 |
| --- | --- | --- |
| three.js r160（含 GLTFLoader / BufferGeometryUtils / SkeletonUtils / GTAOPass / SSRPass 等 addon） | MIT License，Copyright © 2010-2023 three.js authors（https://github.com/mrdoob/three.js） | `web/vendor/three.module.js`、`web/showcase/vendor/jsm/`、`web/play/vendor/` |
| Google Draco（网格压缩解码器） | Apache License 2.0（https://github.com/google/draco） | `web/showcase/vendor/jsm/libs/draco/`、`web/play/` 预缓存 |
| Unity URP / TextMeshPro / Timeline / uGUI / glTFast / Meshopt 等包 | 各自 Unity Companion / 开源许可（见 `game/Packages/packages-lock.json`） | `game/Packages/` |

## 5. 贴图与 HDRI（CC0 1.0）

- **Poly Haven**（https://polyhaven.com/ ）：HDRI（`sunset_jhbcentral_1k.hdr`、`kloofendal_48d_partly_cloudy_puresky_1k.hdr`、`modern_evening_street_1k.hdr` 等）、PBR 贴图（`asphalt_02`、`concrete_tiles_02`、`brushed_concrete`、`brick_wall_006`、`metal_plate` 等）。CC0 1.0，无需署名，来源与作者逐项登记在 `资产/资产清单.csv` 与 `资产/来源证据/`。
- **ambientCG**（https://ambientcg.com/ ）：PBR 贴图（`concrete_pavement`、`painted_concrete` 等）。CC0 1.0，逐项登记同上。

## 6. 地图与地理数据（Web 真实地图模式）

- 地图数据：© OpenStreetMap contributors，Open Database License（ODbL）https://www.openstreetmap.org/copyright
- 路线计算：OSRM 公共演示服务；建筑/道路/绿地/水系来自 Overpass API。抓取脚本 `web/tools/fetch-city-route.py`，产物 `web/play/data/city-route.json`。

## 7. 音频

- `音频/M1五层/`、`音频/电机声/`、`game/Assets/Resources/Audio/`、`web/play/audio/` 下的全部电机声、环境声、事件音、UI 音与配乐均为本项目程序化合成（`tools/audio/`），不含第三方采样。
- `web/play/assets/voice/` 下 63 段角色人声（`voice_manifest.json` version 3，14 位说话人，中/粤/英，总 478.07 s）由本项目使用定制语音生成工具制作（非系统 TTS），文案、角色与生成记录见 `web/checks/build_voice_assets.py`；旧 32 段版本与 8 个 Windows SAPI WAV 已移除。边界：已做文本级粤/英文审校，未做人耳试听与母语者复听；正式商店上架前需按目标平台对合成语音的披露规则确认。
