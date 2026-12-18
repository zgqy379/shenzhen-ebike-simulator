# Windows 端角色资产署名与许可（CREDITS）

本目录 `Assets/Models/Characters/` 的 10 个 GLB 来自 Web 端同源资产（`web/play/assets/`），由
`tools/export_win_characters.py` 预处理并登记台账 `game/Assets/Config/Characters/characters_manifest.json`。
台账状态：`license_status = PASS`（10/10 许可字段齐全、可再分发）。

## 骑手：Antony（CC BY 4.0，必须署名）

- 作品：**"Antony - LOD Man character"**，作者 **Egunoff**
- 来源：<https://sketchfab.com/3d-models/5d85c11507974daea2b9410c58ee23aa>
- 许可：**CC BY 4.0** — <https://creativecommons.org/licenses/by/4.0/>
- 上游优化：paprika3D（<https://github.com/pmndrs/market-assets>）
- Windows 端修改：meshopt 解压（`EXT_meshopt_compression`）；weld + simplify 0.80（35,114 → 29,722 tris）；
  WebP 贴图转 PNG（移除 `EXT_texture_webp`）；保留 `KHR_mesh_quantization` 与交错顶点 `byteStride`。
- 署名要求：全球发行须保留作者、来源链接、许可链接与修改说明；游戏内制作名单与仓库 `CREDITS.md` 双重署名。
- 关节：Mixamo 命名 68 关节（`mixamorig_*`），无内置动画（骑行/推行/步行由 `RiderRig.cs` 程序化 IK 驱动）。

## 行人：Gobkit Free Character Pack（CC0 1.0，无署名义务）

9 个角色：OfficeLady、ItEngineer、SecurityGuard、DeliveryRider、OfficeWorker、Student、
GrandmaShopper、FoodCourier、AirTraveller。

- 来源：Gobkit Free Character Pack — <https://gobkit.com/api/free>（关于页 <https://gobkit.com/about>）
- 许可：**CC0 1.0 Universal (Public Domain Dedication)** — <https://creativecommons.org/publicdomain/zero/1.0/>
- Windows 端修改：无（与 `web/play/assets/people` 字节一致）；运行时由 `CharacterLook.cs` 将 glTFast 材质
  转为 URP/Lit 共享材质，Legacy 动画播放 `Walk` clip（1.033 s）。

## 许可核查

- 逐文件核对：`tools/export_win_characters.py --check`（errors=0；校验许可字段、GLB 结构、交错 `byteStride`）。
- 预算：主角 29,722 tris ≤ 30,000 高档上限；`rider_within_budget = true`。
- 本文件与 `web/play/assets/CREDITS.md` 同源；如 Web 端更新角色资产，须重新导出并同步本文件与台账。