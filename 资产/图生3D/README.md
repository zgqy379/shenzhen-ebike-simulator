# 图生 3D 资产管线（2026-12-17 首件落地）

本目录保存「图片 → 3D → 团结引擎」的首件实际产出与源文件：M0 外卖骑手电动车后座保温箱。

## 结果

- 输入概念图：`input/delivery_box_raw.png`（AI 生成，1536×1536 RGBA，透明背景，无人物/无文字/无 Logo，未使用 rembg/RMBG 去背景）
- 实际使用的生成 Space：Stability AI 官方 `stabilityai/stable-fast-3d` Hugging Face Space（000 匿名可跑；TRELLIS.2 官方 Space 因匿名 ZeroGPU 配额已满未能生成，见 `验收/M0/图生3D-20261217/验收报告.md`）
- 生成参数：输入原图直接上传（检测到 alpha，跳过 Space 内置去背景）；Foreground Ratio 0.85；Remeshing = Triangle；Target Vertex Count = 8000；Texture Size = 1024
- 运行版源模型：`raw/delivery_box_sf3d_8k.glb`（7,568 顶点 / 13,690 三角面 / 585,440 字节，含 1024 BaseColor + Normal）
- 高模留档：`raw/delivery_box_sf3d.glb`（20,018 顶点 / 37,100 三角面 / 1,264,816 字节，仅作对照，不进包）
- 转换脚本：`convert_sf3d_to_unity.py`（等比 0.53 缩放；x 居中、底 y=0.8295、中心 z=-0.64；黄色反光条朝 -Z，面向追尾相机）
- 引擎落地：`game/Assets/Models/EbikeDetail/Delivery_Box_SF3D.obj` + `game/Assets/Textures/EbikeDetail/DeliveryBox_*.png` + `EBDetail_DeliveryBox.mat`；`EB_电鸡精细.prefab` 的 `Delivery_Box` 节点改用新网格，旧程序化 `Delivery_Box.obj` 保留未启用
- 验证：`M0ArtProbe.Run` 14/14 通过，截图与 JSON 在 `验收/M0/图生3D-20261217/`（重点看 `07-外卖骑手-近景.png`）

## 复跑方式

1. 用带透明通道、单物体、主体占画面约 70–85% 的概念图；不要使用 rembg 默认 RMBG-2.0（CC BY-NC 非商用）。
2. 打开 `https://stabilityai-stable-fast-3d.hf.space`，上传 RGBA PNG，选择参数后点 Run，下载 GLB。
3. 替换 `raw/delivery_box_sf3d_8k.glb` 后运行 `python 资产/图生3D/convert_sf3d_to_unity.py`。
4. 运行团结引擎批处理 `EbikeDetailPipeline.Build`，再运行 `M0ArtProbe.Run`（注意不要传 `-quit`，否则 Play 模式探针会立即退出）。

## 许可与署名（必须保留）

Stable Fast 3D 使用 **Stability AI Community License**：年收入低于 100 万美元可免费商用；分发时须提供协议副本、保留 `Notice` 文本中的版权声明，并在产品文档显著标注 **“Powered by Stability AI”**。项目根目录 `THIRD_PARTY_NOTICES.md` 与 `game/Assets/StreamingAssets/THIRD_PARTY_NOTICES.txt` 已随仓库/构建分发；完整协议副本为 `LICENSE_stability_community.md`。

## 已知边界

- SF3D 输出是单一闭合网格，不能直接拆轮、绑骨或做转向动画；适合外卖箱这类静态硬表面/软包道具，主角电鸡仍走程序化模块。
- 贴图带有一定烘焙光照；在项目黄昏光下通过材质 `_BaseColor = (0.62, 0.62, 0.63)`、`_Smoothness = 0.22`、`_BumpScale = 0.8` 压回深色防雨布观感。
- 13,690 面/件对移动端偏高，M0 当前 Windows/WebGL 优先可接受；后续移动端优化时可按顶点 4000–6000 再出一版 LOD。