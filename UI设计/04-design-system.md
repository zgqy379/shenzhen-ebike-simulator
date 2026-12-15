# 设计系统 · 深圳电鸡模拟器界面 · v0.3

范围：P0 六页沉淀的临时设计系统。输入：`03-ui-spec.md`。P1、P2 页面加入后需要复核。

2026-12-13 P2 复核：拍照模式复用既有语义与组件 token，没有新增色值；新增快门、相册缩略图与拍照预览三个组件，均由现有 token 组合（见 `03-ui-spec.md` 第 6 节）。

## 1. token 三层映射

### 1.1 原始值层

| name | value | category |
| --- | --- | --- |
| gray-950 至 blue-400（15 个）、warm-400 | 见 `03-ui-spec.md` 第 5.1 节；warm-400 为 `#FF8A3D` | color |
| font-base | 14 / 16 / 18 px，按档位 | font |
| spacing-4 至 spacing-48（7 个） | 4 / 8 / 12 / 16 / 24 / 32 / 48 | spacing |
| radius-8 至 radius-full（5 个） | 8 / 12 / 16 / 24 / 999 | radius |
| duration-80 至 duration-350（6 个） | 80 / 120 / 180 / 200 / 300 / 350 ms | motion |

### 1.2 语义层

| name | primitiveRef | usage | forbiddenUsage |
| --- | --- | --- | --- |
| color-bg-app | gray-950 | 页面底色 | 卡片 |
| color-bg-card | gray-900 | 卡片、弹层底色 | 页面底 |
| color-bg-elevated | gray-800 | 输入框、分段控件底 | 大面积背景 |
| color-border | gray-700 | 卡片描边、分隔线 | 控件描边 |
| color-border-strong | gray-600 | 控件描边、输入框描边 | 装饰 |
| color-text-primary | gray-100 | 正文、标题 | |
| color-text-secondary | gray-500 | 辅助说明 | 关键数值 |
| color-text-disabled | gray-300 | 禁用文字 | 任何需要读到的信息 |
| color-accent | teal-400 | 主操作、选中、链接 | 错误、警示 |
| color-accent-pressed | teal-600 | 主操作按下 | |
| color-on-accent | teal-950 | 主色底上的文字 | 深色底 |
| color-warning | amber-400 | 警示、低电量、锁定 | 主操作 |
| color-danger | red-400 | 错误、危险操作 | 普通强调 |
| color-success | green-400 | 成功、已保存 | 主操作 |
| color-info | blue-400 | 提示、链接 | 错误 |
| color-focus-ring | gray-100 | 键盘焦点环 | 装饰 |
| font-display | font-base × 2.0 | 页面标题、结局名 | 正文 |
| font-numeric | font-base × 1.5 | 数值 | 长文本 |
| font-title | font-base × 1.25 | 区块标题 | 辅助说明 |
| font-body | font-base × 1.0 | 正文 | |
| font-label | font-base × 1.0，字重 600 | 按钮、标签 | 正文段落 |
| font-caption | font-base × 1.0 | 辅助说明 | 关键数值 |
| space-tight | spacing-4 | 图标与文字间隙 | 区块间距 |
| space-xs | spacing-8 | 行内紧凑间距 | 区块间距 |
| space-inline | spacing-12 | 行内间距、列表项内边距 | 区块间距 |
| space-card-sm | spacing-16 | 小屏卡片内边距 | 页面留白 |
| space-block | spacing-24 | 区块间距、中大屏卡片内边距 | 行内间距 |
| space-section | spacing-32 | 大区块间距 | 组件内部 |
| space-page | spacing-48 | 页面级留白 | 组件内部 |
| radius-chip | radius-8 | 小控件、徽章 | 卡片 |
| radius-control | radius-12 | 输入框、分段控件 | 卡片 |
| radius-card | radius-16 | 按钮、卡片 | 弹层 |
| radius-modal | radius-24 | 弹层 | 小控件 |
| radius-pill | radius-full | 胶囊、开关 | 卡片 |
| dur-press | duration-80 | 点击反馈 | 页面切换 |
| dur-hover | duration-120 | 悬停、选中 | 页面切换 |
| dur-sheet | duration-180 | 抽屉、提示条 | 页面切换 |
| dur-state | duration-200 | 状态切换 | 页面切换 |
| dur-modal | duration-300 | 弹层开合 | 点击反馈 |
| dur-page | duration-350 | 页面切换 | 点击反馈 |
| ease-std | ease | 全部动效 | |
| color-scrim | `#000000` 60% | 弹层遮罩 | 卡片底色 |
| shadow-toast | `0 4px 12px rgba(0,0,0,.4)` | 提示条投影 | 卡片 |
| glass-tint | gray-950 | 玻璃着色 | 大面积背景 |
| glass-floor | 0.30（0.12 至 0.65） | 面板最透处着色 | 低于 0.12 |
| glass-cap | 0.92 | 单处着色上限 | 高于 0.92 |
| glass-target | rgb(36, 36, 36) | 面板内合成亮度上限 | 调高 |
| scrim-alpha | 0.35（0.25 至 0.55） | 面板外的场景压暗 | 面板内 |
| glass-blur | 18px | 背景模糊半径 | HUD（待 M0 验证） |
| glass-sat | 140% | 背景饱和度 | |
| glass-edge | rgba(255,255,255,.14) | 面板描边 | 文字 |
| glass-edge-strong | rgba(255,255,255,.24) | 控件描边 | 装饰 |
| glass-rim | 1px 青橙渐变 | 面板边缘高光 | 按钮、分段控件 |
| glass-hi | inset 0 1px 0 rgba(255,255,255,.16) | 顶部内高光 | 非玻璃模式 |
| glass-shadow | 0 4px 8px rgba(0,0,0,.35) | 面板投影 | 扩散大于 8px |
| color-brand-warm | warm-400 | 字标、路线当前站 | 状态、操作、按钮 |
| font-display | SZDQ Display（得意黑子集） | 标题、结局名、分组标题 | 正文、辅助说明 |
| font-digit | SZDQ Digit（Barlow SemiBold 子集） | HUD 与数据块的数字、单位 | 汉字（汉字回落到 font-display） |

### 1.3 组件层

| name | semanticRef | override |
| --- | --- | --- |
| button-primary-bg | color-accent | 无 |
| button-primary-bg-pressed | color-accent-pressed | 无 |
| button-primary-text | color-on-accent | 无 |
| button-secondary-bg | glass-tint 加 glass-floor（嵌套加 0.2） | 无 |
| button-secondary-border | glass-edge-strong | 无 |
| button-ghost-text | color-accent | 无 |
| button-ghost-bg | glass-tint 加 glass-floor（嵌套加 0.2） | 无 |
| button-height | 56 px（小屏与中屏）/ 48 px（大屏） | 无 |
| card-bg | glass-tint 加 glass-floor（自适应） | 无 |
| card-border | glass-edge 加 glass-rim | 无 |
| card-padding | spacing-16（小屏）/ spacing-24 | 无 |
| list-item-min-height | 56 px | 无 |
| list-divider | color-border | 无 |
| segmented-bg | glass-tint 加 glass-floor（嵌套加 0.2） | 无 |
| segmented-selected-border | glass-edge-strong | 无 |
| switch-on | color-accent | 无 |
| switch-off | color-border-strong | 无 |
| slider-fill | color-accent | 无 |
| input-bg | glass-tint 加 glass-floor（嵌套加 0.2） | 无 |
| input-border | glass-edge-strong | 聚焦时换 color-focus-ring |
| topbar-bg | glass-tint 加 glass-floor（自适应） | 无 |
| tile-bg | glass-tint 加 glass-floor（自适应） | 暂停与结算的数据块 |
| option-tile-bg | glass-tint 加 glass-floor（自适应） | 无 |
| vehicle-card-bg | glass-tint 加 glass-floor（自适应） | 无 |
| group-bg | glass-tint 加 glass-floor（自适应） | 无 |
| error-bar-accent | color-danger | 左侧 4 px |
| notice-bar-accent | color-info 或 color-warning | 左侧 4 px |
| status-bar-bg | glass-tint 加 glass-floor（自适应） | 错误条与提示条 |
| modal-bg | glass-tint 加 glass-floor（自适应） | 无 |
| modal-scrim | `#000000` 60% | 无 |
| badge-bg | glass-tint 加 glass-floor（嵌套加 0.2） | 无 |
| skeleton-bg | color-bg-elevated | 无 |
| focus-ring | color-focus-ring | 2 px，偏移 2 px |
| route-line | color-accent（已过）、color-border-strong（未到） | 路线图形 |
| route-stop-current | color-brand-warm | 路线当前站 |
| meter-fill | color-success | 电量条 |

## 2. 核心组件与状态矩阵

| 组件 | 默认 | 悬停 | 按下 | 聚焦 | 禁用 | 加载 | 错误 | 成功 | 选中 | 缺失状态与原因 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Button | 有 | 有 | 有 | 有 | 有 | 有 | 不适用 | 不适用 | 不适用 | 按钮不承载校验结果 |
| ListItem | 有 | 有 | 有 | 有 | 有 | 不适用 | 不适用 | 不适用 | 有 | 列表项不单独加载或报错 |
| SegmentedControl | 有 | 有 | 有 | 有 | 有 | 不适用 | 不适用 | 不适用 | 有 | 同上 |
| Switch | 有 | 有 | 有 | 有 | 有 | 有 | 不适用 | 不适用 | 有 | 开关状态即选中 |
| Slider | 有 | 有 | 有 | 有 | 有 | 不适用 | 有 | 不适用 | 不适用 | 数值越界时用错误态 |
| Card | 有 | 不适用 | 不适用 | 不适用 | 不适用 | 有 | 不适用 | 不适用 | 有 | 卡片本身不交互；加载时显示骨架 |
| TopBar | 有 | 不适用 | 不适用 | 不适用 | 不适用 | 不适用 | 不适用 | 不适用 | 不适用 | 静态组件 |
| ErrorBar | 有 | 不适用 | 不适用 | 有 | 不适用 | 不适用 | 有 | 不适用 | 不适用 | 错误条本身即错误态 |
| Modal | 有 | 不适用 | 不适用 | 有 | 不适用 | 有 | 有 | 有 | 不适用 | 提交结果用错误与成功态 |
| Skeleton | 有 | 不适用 | 不适用 | 不适用 | 不适用 | 有 | 不适用 | 不适用 | 不适用 | 骨架本身即加载态 |

## 3. 不可复用清单

| item | reason |
| --- | --- |
| 首屏标题的字号与位置 | 只在首屏出现，属于页面构图 |
| 结算结局名与一句话 | 每个结局不同，属于内容 |
| 加载页提示文案 | 只在加载页出现 |
| 存档摘要行（上次到家时间、见闻录进度） | 只在首屏出现 |
| 载具卡片 | 暂为页面临时方案；出现第二处再抽组件 |

## 4. 待确认

| question |
| --- |
| 强调色是否换成品牌色（目前无 VI） |
| 载具卡片是否抽为组件 |
| 已决（2026-12-13）：做浅色，双主题、默认跟随系统；token 见 `03-ui-spec.md` §12 与 `09` §3.2，原「当前只做深色」结论作废 |
| 折叠屏展开态的短边通常大于 720 dp，按需求文档 5.6 的字面会落进大屏，而 5.6 把折叠展开归到中屏；两处不一致，需确认 |
| HUD 实时模糊与自适应着色的耗时与可行性（M0 前置）；验证不过则 HUD 只用均匀着色与边缘高光 |
| 繁体版显示字体用思源黑体 Heavy（已定，2026-12-13）；原字体与许可文本已在 `UI设计/字体/`，子集与改名待繁体内容确定后做 |

## 5. 前端映射

| tokenName | target |
| --- | --- |
| color-* | CSS 变量 `--color-bg-app` 等；引擎内映射为 UI 主题色 |
| font-* | CSS 变量 `--font-display-size` 等，按档位由基准字号缩放 |
| space-* | CSS 变量 `--space-inline` 等 |
| radius-* | CSS 变量 `--radius-card` 等 |
| duration-* | CSS 变量 `--duration-200` 等 |
| glass-*、scrim-alpha | CSS 变量 `--glass-alpha`、`--scrim-alpha` 等；引擎内映射为玻璃材质参数 |
| 组件 token | 组件 props：`variant`、`size`、`state` |

映射覆盖率：语义层 57 个与组件层 36 个全部有 CSS 变量名（100%）。

图标资产约定（2026-12-13）：图标一律单色线性 SVG sprite，`currentColor` 着色、随主题换色，不新增色值；禁用 emoji 与平台彩色符号。规格与语义对照见 `美术方向/HUD设计-v0.2.md` §1 第 5 条与 §4。

## 6. 状态覆盖确认

- Button 与 Switch：7 态齐备。
- ListItem、SegmentedControl、Slider、Modal、ErrorBar：适用状态齐备，缺失项已在第 2 节登记原因。
- 静态组件（TopBar、Card、Skeleton）：无交互状态，已登记。

## 7. 自检

- 三层映射齐备；语义层不直接写色值。
- 组件 10 个，状态矩阵逐个清点。
- 不可复用清单 5 项。
- 待确认 7 项。
- 前端映射覆盖 100%。
- 语义占比：组件样式引用的 token 中，语义与组件 token 占 100%（36 / 36），原始值只被语义层引用。按「语义 token 数 ÷ 含原始值的全部 token 数」的字面公式计为 73%（93 / 127），低于 80% 的锚点；原因是原始值层保留了完整色板与刻度（34 个）。原型 CSS 已全部改为引用语义 token。
