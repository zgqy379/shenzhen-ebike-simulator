# 证据完整性事故披露与恢复记录（诚实留档，不隐瞒）

- **发生时间**：2026-12-25 22:51:20 左右
- **归档时间**：2026-12-25 22:58:21
- **受影响文件**：`验收/Windows/W4微应对真实键鼠取证-20261225-r8d/w4-ui-external-evidence.json`
- **事故经过**：
  为修复 W4 外部键鼠补跑 Step B 读取滞后状态的问题，agent 用脚本生成 `run_final9e_w4_input_fix2.py` 时，对源脚本 `run_final9e_w4_input_fix.py` 做了基于 `def send_cmd_and_wait` 起止位置的文本切片替换，意外把紧跟该函数之后的模块级 `WORK` / `ARCH` 独立路径重设语句一并删除，使 `WORK`/`ARCH` 回退到 AST 提取的 `run_r8_w4_input_probe.py` 默认常量（`r8-w4-input-work` 与历史目录 `W4微应对真实键鼠取证-20261225-r8d`）。
  该次运行游戏启动后提前退出（`RuntimeError('game exited early rc=0')`），脚本收尾将本次失败摘要（671 字节，`fatalError` 非空）写入了历史 `r8d` 目录的 `w4-ui-external-evidence.json`（误写副本已备份在本目录 `misplaced-fix2-wrote-this-to-r8d.json`）。
- **影响范围核查**：
  - `r8d` 目录下共 8 个文件，其余 7 个文件（5 张原始截图 PNG、`w4-ui-shots.json`、`w4-ui-state.json`）修改时间仍为原始 00:42~00:47，SHA256 与 Git HEAD 逐一比对**完全一致，零改动**（已用 `git ls-files` 全量比对验证）。
  - 没有任何文件被删除；本事故为「1 个 JSON 被误覆盖写入」。
- **恢复措施与字节级验证**：
  - 从本地 Git 对象库 `HEAD`（与刚 push 的 phase1 同源）用 `git show HEAD:<rel>` 取回原始 blob 字节并原样写回（`write_bytes`）。
  - 原始字节长度：`3571` 字节。
  - 原始/恢复后 SHA256：`7f9db0b387e71f4a350c447f01e596dcf3af3f930d8ef824711e92eaf66f40a6`。
  - 恢复后文件实测 SHA256：`7f9db0b387e71f4a350c447f01e596dcf3af3f930d8ef824711e92eaf66f40a6`（两者**严格一致**）。
  - 恢复后 `git diff` 输出为空（`''`），即该文件在工作区与已提交远端版本 100% 无差异，历史证据已字节级完全复原。
- **预防整改**：
  1. 后续任何 W4/外部取证派生脚本**不再使用跨段文本切片拼接**，一律手写独立完整脚本；
  2. 脚本顶部硬编码全新独立 `WORK`/`ARCH`（`-fix3`），并在运行时硬断言 `ARCH.name.endswith("-fix3")` 且目标归档目录为空，从物理上禁止写入任何历史目录；
  3. 本事故报告与误写副本一并公开提交 Git，完整留痕。
