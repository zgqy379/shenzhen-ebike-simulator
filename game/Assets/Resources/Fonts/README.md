# Fonts

- `NotoSansSC-Regular.otf`：Noto Sans SC Regular 子集，OFL 1.1（见 `NotoSansSC-LICENSE.txt`）。
  - 来源：https://github.com/notofonts/noto-cjk （`Sans/SubsetOTF/SC/NotoSansSC-Regular.otf`）
  - 生成：`python -m fontTools.subset NotoSansSC-Regular.full.otf --text-file=font-charset.txt --output-file=NotoSansSC-Regular.otf --layout-features='*' --no-hinting`
  - charset 收集自 `game/Assets/Scripts/Runtime/**/*.cs` 与 `game/Assets/Config/**/*.json` 当前全部用字 + ASCII + 常用中文标点（P8 城市模式新增文案后为 1,574 个源码字符 / cmap 1,575 字形，356,600 B，约 348 KB；2026-12-19 更新）。
  - 用于 `RuntimeFont.Get()`，解决 WebGL 无系统字体回退导致 HUD / 事件面板中文全部空白的问题（2026-12-16 浏览器实测）。
  - 新增文案用字超出当前字符集时，重新收集 charset 并子集化。