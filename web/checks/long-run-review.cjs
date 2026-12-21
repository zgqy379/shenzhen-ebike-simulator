// 2026-12-21 起：旧「6 趟 × 937 m 重复拼接」长局已被用户否决并替换为一条连续 5.6 km（6 街区 D1–D6）路线。
// 旧 long-run-review 断言（每趟回 S1、店铺重置、延伸段 137 m、8 句 SAPI 语音）全部作废；
// 本入口保留为兼容别名，实际执行新的连续长局验收脚本 continuous-probe.cjs（21 项断言）。
const { spawnSync } = require('child_process');
const path = require('path');
console.log('[long-run-review] 旧 6 趟拼接口径已于 2026-12-21 废弃，转交 continuous-probe.cjs（连续 5.6 km 长局验收）');
const r = spawnSync(process.execPath, [path.join(__dirname, 'continuous-probe.cjs')], { stdio: 'inherit' });
process.exit(r.status === null ? 1 : r.status);