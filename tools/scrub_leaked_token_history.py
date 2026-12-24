#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""OPPO/HEYTAP 泄露令牌的 git 历史核查与安全清洗工具（绝不 push，不代吊销）。

背景：2026-12-15 真机 logcat 把 OPPO/HEYTAP 账号 JSON（accessToken / oldToken(JWT) / ssoid / deviceId）
写入 验收/M1/真机-OPPO-Pad3Pro-20261215/raw/logcat-full.txt，提交 398e7c3 进入公开 main 历史。
当前 HEAD 文件已于 2026-12-19 脱敏，但历史 blob 仍在公开 GitHub 上。

重要顺序：
  1) 账号持有人先在 OPPO/欢太账号安全中心「退出全部已登录设备 + 修改密码」吊销旧令牌；
  2) 再运行本脚本清洗本地历史（必须先备份 bundle，且明确二次确认参数）；
  3) 强推 origin 前必须人工确认并处理现有 worktree/协作者；本脚本永不执行 git push。

默认只读：
  python tools/scrub_leaked_token_history.py                 # dry-run：列出哪些历史提交仍含敏感值（脱敏摘要）
执行本地清洗（需先吊销令牌并显式给两个确认参数）：
  python tools/scrub_leaked_token_history.py --apply --i-have-revoked-token
"""
from __future__ import annotations

import argparse
import datetime
import os
import pathlib
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import verify_no_secrets  # noqa: E402

TARGET_PATH = "验收/M1/真机-OPPO-Pad3Pro-20261215/raw/logcat-full.txt"


def run(args, check=True, binary=False):
    p = subprocess.run(args, capture_output=True, check=check)
    return p.stdout if binary else p.stdout.decode("utf-8", "replace")


def find_commits_with_token(root: str) -> tuple[list[str], list[str]]:
    # 先找出触碰过路径的提交中哪些版本含敏感值，取它们的 blob sha；
    # 再批量解析所有分支提交的路径 blob sha，把继承该泄露版本的中间提交一并精确计入。
    touching = run(["git", "-C", root, "rev-list", "--all", "--", TARGET_PATH]).split()
    dirty_blobs = set()
    for c in touching:
        raw = run(["git", "-C", root, "show", "%s:%s" % (c, TARGET_PATH)], check=False)
        if raw and verify_no_secrets.scan_text(TARGET_PATH, raw):
            sha = run(["git", "-C", root, "rev-parse", "%s:%s" % (c, TARGET_PATH)]).strip()
            if sha:
                dirty_blobs.add(sha)
    all_commits = run(["git", "-C", root, "rev-list", "--all"]).split()
    if not all_commits or not dirty_blobs:
        return all_commits, []
    stdin_text = "".join("%s:%s\n" % (c, TARGET_PATH) for c in all_commits)
    p = subprocess.run(["git", "-C", root, "cat-file", "--batch-check=%(objectname)"],
                       input=stdin_text.encode("utf-8"), capture_output=True, check=True)
    lines = p.stdout.decode("utf-8", "replace").splitlines()
    containing = []
    dirty_commits = []
    for c, out_line in zip(all_commits, lines):
        # 缺失路径时输出 "<sha> missing"，只比较 40 位纯 hash 行
        blob = out_line.strip().split()[0] if out_line.strip() else ""
        if len(blob) == 40 and all(ch in "0123456789abcdef" for ch in blob.lower()):
            containing.append(c)
            if blob in dirty_blobs:
                dirty_commits.append(c)
    return containing, dirty_commits


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")))
    ap.add_argument("--apply", action="store_true", help="实际重写本地 git 历史（默认仅 dry-run）")
    ap.add_argument("--i-have-revoked-token", action="store_true", help="确认已在 OPPO/欢太账号后台吊销旧令牌")
    args = ap.parse_args()
    root = args.root

    print("[1/4] 扫描历史中 %s 的敏感值分布（全程不打印 token 值）..." % TARGET_PATH)
    commits, dirty = find_commits_with_token(root)
    print("      该文件在历史中出现的提交数：%d；仍含未脱敏敏感值的提交数：%d" % (len(commits), len(dirty)))
    if dirty:
        print("      最早污染提交：%s；最近污染提交：%s" % (dirty[-1][:12], dirty[0][:12]))

    wt = run(["git", "-C", root, "worktree", "list", "--porcelain"])
    wt_count = sum(1 for line in wt.splitlines() if line.startswith("worktree "))
    print("      当前关联 worktree 数：%d" % wt_count)

    if not args.apply:
        print("\n[dry-run 未做任何修改] 清洗步骤与命令说明：")
        print("  A. 账号持有人先吊销令牌（手机/平板或浏览器登录 OPPO/欢太账号 → 账号安全 → 登录设备 → 退出全部设备；并修改账号密码）。")
        print("  B. 吊销后先确认没有其它 agent 正在写库、清理或 detached 其它 worktree（本机当前 worktree 多，git filter-branch 会重写分支引用）。")
        print("  C. 再执行：python tools/scrub_leaked_token_history.py --apply --i-have-revoked-token")
        print("  D. 本地复核通过后，由人工决定是否 git push --force-with-lease 并通知 GitHub Support 清缓存（fork/PR 缓存不会被强推自动清除）。")
        return 0

    if not args.i_have_revoked_token:
        print("拒绝执行 --apply：必须先确认旧令牌已在账号侧吊销（--i-have-revoked-token）。", file=sys.stderr)
        return 2
    status = run(["git", "-C", root, "status", "--porcelain"]).strip()
    if status:
        print("拒绝执行：工作区或暂存区不干净。请先提交或妥善 stash 后再清洗历史。", file=sys.stderr)
        return 2
    if wt_count > 1:
        print("拒绝执行：检测到 %d 个关联 worktree。请先在保留主 worktree 的前提下移除/detach 其它临时 worktree（不要强删未备份文件），再运行本脚本。"
              % wt_count, file=sys.stderr)
        for line in wt.splitlines():
            if line.startswith("worktree "):
                print("  - " + line, file=sys.stderr)
        return 3

    ts = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    backup_dir = pathlib.Path(root) / ".temp" / ("git-history-backup-" + ts)
    backup_dir.mkdir(parents=True, exist_ok=True)
    bundle = backup_dir / "all-refs-before-scrub.bundle"
    print("[2/4] 备份全部引用到本地 bundle：%s" % bundle)
    run(["git", "-C", root, "bundle", "create", str(bundle), "--all"])
    run(["git", "-C", root, "bundle", "verify", str(bundle)])

    # 从历史 index 中移除原始 logcat（当前 HEAD 磁盘上的脱敏文件保留不动，清洗后作为新文件重新 add 或保持未跟踪脱敏版）
    print("[3/4] 使用 git filter-branch --index-filter 从历史移除原始 logcat 文件（不改工作区脱敏文件）...")
    env = dict(os.environ)
    env["FILTER_BRANCH_SQUELCH_WARNING"] = "1"
    idx_script = 'git rm --cached --ignore-unmatch "%s"' % TARGET_PATH
    subprocess.run(
        ["git", "-C", root, "filter-branch", "-f", "--prune-empty", "--index-filter", idx_script, "--", "--all"],
        env=env, check=True)

    print("[4/4] 清理本地引用与 reflog（仅限本地仓库，不触碰远端）...")
    run(["git", "-C", root, "reflog", "expire", "--expire=now", "--all"])
    subprocess.run(["git", "-C", root, "gc", "--prune=now"], check=True)

    # 历史清洗后 verify_no_secrets --all-history 复核（这里直接再扫该文件路径）
    remaining_commits = run(["git", "-C", root, "rev-list", "--all", "--", TARGET_PATH]).split()
    print("清洗后历史中仍引用该路径的提交数：%d（应为 0）" % len(remaining_commits))
    print("备份 bundle 位于：%s（本地保留在 E 盘，不入库）" % bundle)
    print("注意：清洗后历史里已不含该 logcat 路径；工作区磁盘上的脱敏版文件保留未动，会显示为未跟踪/变更，"
          "请人工执行 git add \"%s\" 后补一次提交，再考虑强推。" % TARGET_PATH)
    print("注意：本脚本未执行 push。若需更新远端，请在人工复核后执行 git push --force-with-lease，并检查 GitHub PR/fork 缓存。")
    return 0 if not remaining_commits else 1


if __name__ == "__main__":
    sys.exit(main())
