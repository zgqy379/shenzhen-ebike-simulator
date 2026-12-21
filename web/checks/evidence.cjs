// 证据落盘目录助手（2026-12-21）
// 目标：自动化检查不再覆盖历史验收目录。
// - 默认每次运行生成独立目录：验收/M0/回归-YYYYMMDD-HHmm/<子目录>/
// - CI 可设 SZDQ_EVIDENCE_ROOT=验收/M0/CI-<run_id>，所有脚本共用同一根目录，便于上传 artifact
// - 各脚本原有的显式覆盖环境变量（SZDQ_SMOKE_OUT 等）仍优先
const fs = require('fs');
const path = require('path');
const { REPO_ROOT } = require('./static-server.cjs');

function stamp(d = new Date()) {
  const p = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}${p(d.getMonth() + 1)}${p(d.getDate())}-${p(d.getHours())}${p(d.getMinutes())}${p(d.getSeconds())}`;
}

function runRoot() {
  if (process.env.SZDQ_EVIDENCE_ROOT) return path.resolve(REPO_ROOT, process.env.SZDQ_EVIDENCE_ROOT);
  return path.join(REPO_ROOT, '验收', 'M0', `回归-${stamp()}`);
}

function evidenceDir(sub) {
  const dir = path.join(runRoot(), sub);
  fs.mkdirSync(dir, { recursive: true });
  return dir;
}

module.exports = { REPO_ROOT, runRoot, evidenceDir };