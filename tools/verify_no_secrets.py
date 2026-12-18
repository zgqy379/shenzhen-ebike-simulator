#!/usr/bin/env python3
"""凭据与隐私泄露扫描门禁（2026-12-19 新增，对应 P0-1 事故）。

用途：
  1) 扫描仓库内所有文本文件（受跟踪 + 未忽略的新文件），发现真实凭据 / 私钥 / JWT / 设备账号 PII 即失败；
  2) 作为 `ci-verify.yml` 的一步与本地提交前自检，防止「真机原始日志未脱敏就入库」重演。

检测项：
  - JSON 键值：accessToken / oldToken / refreshToken / ssoid / deviceId / accountName / userName / avatarUrl
    值非空且不是 <REDACTED> / <REDACTED_JWT> 占位符；
  - JWT 形态：eyJ...eyJ...签名（三段 base64url）；
  - 私钥块：-----BEGIN ... PRIVATE KEY-----；
  - 常见云密钥：AWS AKIA...、GitHub ghp_/gho_/github_pat_、OpenAI/Anthropic sk-...、Slack xox?-...。

用法：
  python tools/verify_no_secrets.py            # 仓库根执行
  python tools/verify_no_secrets.py --root .
退出码：0 = 通过；1 = 有命中；2 = 用法错误。
"""
from __future__ import annotations

import argparse
import os
import re
import subprocess
import sys

BINARY_EXT = {
    ".png", ".jpg", ".jpeg", ".webp", ".gif", ".ico", ".bmp",
    ".glb", ".gltf", ".bin", ".fbx", ".obj", ".hdr", ".exr", ".dds", ".tga", ".psd",
    ".wav", ".ogg", ".mp3", ".m4a", ".mp4", ".mov",
    ".ttf", ".otf", ".woff", ".woff2",
    ".dll", ".so", ".wasm", ".zip", ".pdf", ".apk", ".aab", ".jar", ".class", ".pyc",
}
MAX_BYTES = 8 * 1024 * 1024  # 单文件上限 8MB（日志/证据足够覆盖，避免误伤大二进制）

PII_KEYS = ("accessToken", "oldToken", "refreshToken", "ssoid", "deviceId",
            "accountName", "userName", "avatarUrl", "accountId")
PII_RE = re.compile(r'"(' + "|".join(PII_KEYS) + r')"\s*:\s*"([^"]*)"')
JWT_RE = re.compile(r"eyJ[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{8,}")
PRIVKEY_RE = re.compile(r"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----")
CLOUD_RE = re.compile(
    r"(AKIA[0-9A-Z]{16}"
    r"|gh[pousr]_[A-Za-z0-9]{30,}"
    r"|github_pat_[A-Za-z0-9_]{20,}"
    r"|sk-(?:proj-|ant-)?[A-Za-z0-9]{20,}"
    r"|xox[abprs]-[A-Za-z0-9-]{10,})")
PLACEHOLDERS = {"", "<REDACTED>", "<REDACTED_JWT>", "REDACTED", "null", "none", "xxx"}


def list_files(root: str) -> list[str]:
    try:
        out = subprocess.run(
            ["git", "-C", root, "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
            capture_output=True, check=True).stdout
        files = [f for f in out.decode("utf-8", "ignore").split("\0") if f]
    except Exception:
        files = []
        for dp, dn, fn in os.walk(root):
            dn[:] = [d for d in dn if d not in {".git", "Library", "node_modules", "Temp", "Build", "Builds"}]
            for f in fn:
                files.append(os.path.relpath(os.path.join(dp, f), root))
    return files


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=".")
    args = ap.parse_args()
    root = os.path.abspath(args.root)

    hits: list[str] = []
    scanned = 0
    for rel in list_files(root):
        ext = os.path.splitext(rel)[1].lower()
        if ext in BINARY_EXT:
            continue
        path = os.path.join(root, rel)
        try:
            if not os.path.isfile(path) or os.path.getsize(path) > MAX_BYTES:
                continue
            with open(path, encoding="utf-8", errors="ignore") as fh:
                text = fh.read()
        except OSError:
            continue
        if "\0" in text[:4096]:
            continue
        scanned += 1
        lines = text.split("\n")
        for i, line in enumerate(lines, 1):
            for m in PII_RE.finditer(line):
                val = m.group(2).strip()
                if val.lower() in PLACEHOLDERS or val.startswith("<REDACTED"):
                    continue
                hits.append("%s:%d  JSON 键 %s 含非空值（%d 字符）" % (rel, i, m.group(1), len(val)))
            if JWT_RE.search(line):
                hits.append("%s:%d  疑似 JWT 令牌" % (rel, i))
            if PRIVKEY_RE.search(line):
                hits.append("%s:%d  私钥块" % (rel, i))
            m2 = CLOUD_RE.search(line)
            if m2:
                hits.append("%s:%d  疑似云密钥（%s…）" % (rel, i, m2.group(1)[:6]))

    if hits:
        print("FAIL：发现 %d 处疑似凭据/隐私泄漏（请脱敏后再入库）：" % len(hits))
        for h in hits[:50]:
            print("  - " + h)
        if len(hits) > 50:
            print("  ... 其余 %d 处省略" % (len(hits) - 50))
        return 1
    print("PASS：扫描 %d 个文本文件，未发现凭据/私钥/JWT/设备账号 PII（占位符 <REDACTED> 已放行）" % scanned)
    return 0


if __name__ == "__main__":
    sys.exit(main())
