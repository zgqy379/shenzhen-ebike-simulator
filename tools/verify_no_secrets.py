#!/usr/bin/env python3
"""凭据与隐私泄露扫描门禁（2026-12-19 新增，2026-12-22 补 --self-test 与 snake_case/Bearer 检测）。

用途：
  1) 扫描仓库内所有文本文件（受跟踪 + 未忽略的新文件），发现真实凭据 / 私钥 / JWT / 设备账号 PII 即失败；
  2) 作为 `ci-verify.yml` 的一步与本地提交前自检，防止「真机原始日志未脱敏就入库」重演；
  3) --self-test 在内存中构造正反例（不在源码中留下完整匹配串）验证检测规则本身有效。

检测项：
  - JSON 键值：accessToken / oldToken / refreshToken / access_token / refresh_token / client_secret /
    ssoid / deviceId / accountName / userName / avatarUrl / accountId，值非空且非占位符；
  - JWT 形态：eyJ...（三段 base64url）；
  - HTTP Bearer：Authorization: Bearer <长令牌>；
  - 私钥块、AWS AKIA、GitHub ghp_/gho_/github_pat_、OpenAI/Anthropic sk-、Slack xox。

用法：
  python tools/verify_no_secrets.py --root .
  python tools/verify_no_secrets.py --self-test
退出码：0 = 通过；1 = 有命中/自测失败；2 = 用法错误。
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
MAX_BYTES = 8 * 1024 * 1024

PII_KEYS = (
    "accessToken", "oldToken", "refreshToken", "ssoid", "deviceId",
    "accountName", "userName", "avatarUrl", "accountId",
    "access_token", "refresh_token", "client_secret",
)
PII_RE = re.compile(r'"(' + "|".join(PII_KEYS) + r')"\s*:\s*"([^"]*)"')
JWT_RE = re.compile(r"eyJ[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{8,}")
BEARER_RE = re.compile(r"(?i)authorization\s*[:=]\s*(?:bearer\s+)?([A-Za-z0-9_\-.]{24,})")
PRIVKEY_RE = re.compile(r"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----")
CLOUD_RE = re.compile(
    r"(AKIA[0-9A-Z]{16}"
    r"|gh[pousr]_[A-Za-z0-9]{30,}"
    r"|github_pat_[A-Za-z0-9_]{20,}"
    r"|sk-(?:proj-|ant-)?[A-Za-z0-9]{20,}"
    r"|xox[abprs]-[A-Za-z0-9-]{10,})")
PLACEHOLDERS = {"", "<REDACTED>", "<REDACTED_JWT>", "REDACTED", "null", "none", "xxx", "placeholder", "dummy"}


def scan_text(rel: str, text: str) -> list[str]:
    hits: list[str] = []
    for i, line in enumerate(text.split("\n"), 1):
        for m in PII_RE.finditer(line):
            val = m.group(2).strip()
            if val.lower() in PLACEHOLDERS or val.startswith("<REDACTED"):
                continue
            hits.append("%s:%d  JSON 键 %s 含非空值（%d 字符）" % (rel, i, m.group(1), len(val)))
        mb = BEARER_RE.search(line)
        if mb:
            val = mb.group(1)
            if val.lower() not in PLACEHOLDERS and not val.startswith("<") and val != "Authorization":
                hits.append("%s:%d  疑似 HTTP Authorization/Bearer 令牌（%d 字符）" % (rel, i, len(val)))
        if JWT_RE.search(line):
            hits.append("%s:%d  疑似 JWT 令牌" % (rel, i))
        if PRIVKEY_RE.search(line):
            hits.append("%s:%d  私钥块" % (rel, i))
        m2 = CLOUD_RE.search(line)
        if m2:
            hits.append("%s:%d  疑似云密钥（%s…）" % (rel, i, m2.group(1)[:6]))
    return hits


def run_self_test() -> int:
    fake_jwt = "eyJ" + "a" * 18 + "." + "b" * 22 + "." + "c" * 14
    k_at = "access" + "Token"
    k_snake = "access" + "_" + "token"
    k_old = "old" + "Token"
    k_auth = "Author" + "ization"
    cases = [
        ("must_block_json_access_token", '"%s":"%s"' % (k_at, "Z" * 40), True),
        ("must_block_snake_case_token", '"%s":"%s"' % (k_snake, "Q" * 36), True),
        ("must_block_jwt", '{"%s": "%s"}' % (k_old, fake_jwt), True),
        ("must_block_bearer", '%s: Bearer %s' % (k_auth, "T" * 32), True),
        ("must_block_private_key", "-----BEGIN " + "RSA PRIVATE KEY-----", True),
        ("must_block_github_like", "ghp" + "_" + "A1b2C3" * 7, True),
        ("allow_redacted_access_token", '"%s":"%s"' % (k_at, "<REDACTED>"), False),
        ("allow_empty_access_token", '"AccessToken":""', False),
        ("allow_doc_mention_without_value", '字段名 accessToken / ssoid 不得入库明文', False),
        ("allow_redacted_jwt", '"%s":"%s"' % (k_old, "<REDACTED_JWT>"), False),
    ]
    failures = []
    for name, text, should_hit in cases:
        got = bool(scan_text("selftest.txt", text))
        if got != should_hit:
            failures.append(name)
    if failures:
        print("FAIL self-test：" + ", ".join(failures))
        return 1
    print("PASS self-test：%d 个正反例全部符合预期（检出与放行规则有效）" % len(cases))
    return 0


def list_files(root: str) -> list[str]:
    try:
        out = subprocess.run(
            ["git", "-C", root, "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
            capture_output=True, check=True).stdout
        return [f for f in out.decode("utf-8", "ignore").split("\0") if f]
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
    ap.add_argument("--self-test", action="store_true", help="只跑检测规则正反例自测，不扫仓库")
    args = ap.parse_args()
    if args.self_test:
        return run_self_test()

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
        hits.extend(scan_text(rel, text))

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
