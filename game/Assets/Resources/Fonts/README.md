# Fonts

P9 正式 HUD 字体（2026-12-19 从 `UI设计/字体/` 复制，许可均为 OFL 1.1，可随游戏分发）：

- `SmileySans-Oblique.ttf`：得意黑 Smiley Sans v2.0.1，显示字体（标题、中文标签、正文）；许可见 `SmileySans-OFL.txt`。
- `Barlow-SemiBold.ttf`：Barlow SemiBold，数字/仪表读数；许可见 `Barlow-OFL.txt`。
- `NotoSansSC-Regular.otf`：Noto Sans SC Regular 子集，OFL 1.1（见 `NotoSansSC-LICENSE.txt`）。
  - 来源：https://github.com/notofonts/noto-cjk （`Sans/SubsetOTF/SC/NotoSansSC-Regular.otf`）
  - 生成：`python -m fontTools.subset NotoSansSC-Regular.full.otf --text-file=font-charset.txt --output-file=NotoSansSC-Regular.otf --layout-features='*' --no-hinting`
  - 用于 `RuntimeFont.Get()`（旧 M0Hud / TextMesh / 探针兜底），解决 WebGL 无系统字体回退导致中文空白的问题（2026-12-16 浏览器实测发现）。

`RuntimeFont.GetDisplay()` 取得意黑，`RuntimeFont.GetDigits()` 取 Barlow；繁体版整包按既定口径换思源黑体 Heavy（`UI设计/字体/SourceHanSansTW-Heavy.otf`），本包仍为简体版。