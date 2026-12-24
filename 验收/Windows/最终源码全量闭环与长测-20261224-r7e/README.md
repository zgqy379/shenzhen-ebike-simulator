# 最终源码全量闭环与长测（r7e · 2026-12-24）

- 源码提交：`4970705a86ed4afc2ab4e3a0019871ea503cf012`（仅 `CityModeDirector.cs` 领航修复，运行时 `.cs` 115 个合并 SHA `d6f9673f...`）。
- 本目录由 `C:\szdq-build\r7e-win-evidence` 原样归档（文本统一 LF，逐文件源 SHA256 见 `provenance-manifest.json`）。
- 闪电：`ExperiencePolish-1..3`，外部 `verify_flash_luma.py` 3/3 PASS，`peakRatio` 见 `win-suite-status.json`；峰值黑面片人眼确认消除。
- `CityMainline`：35/35 PASS；`rotation-r7e-spring` / `rotation-r7e-storm`：S1→S5 均 PASS。
- **首轮 M0 十局耐久（`Endurance10`）失败证据原样保留未删改**：10/10 完成、S1→S5 全对、限速/距离/事件台账/零异常均过，唯第 8 局在 S3 尾 `R01` 事件停车后于 S4 入口棱线（`z≈136.7→142m`）以 0.4–0.7 km/h 顶磨 **75.26s** 后自恢复，致 `no_deadlock_stall_per_round` 与 `internal_report_pass_flag` 两项不过（17 项过 15 项）。
- 机器完全空闲后的独立十局复测另存于 `验收/Windows/M0十局耐久空闲复测-20261224-r7e/`，两轮结果在 v3 报告中一并披露。
- P8 / P8.1 的 6x 包内实跑日志副本 `p8-run-city.log` / `p81-run-city2.log` 一并附上（两趟均自然 FINISH 至 s≈7771m）。
