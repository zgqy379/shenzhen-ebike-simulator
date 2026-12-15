#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""核对 资产/ 下所有入库文件与 资产清单.csv 的 SHA-256 是否一致。"""
import csv
import hashlib
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def main():
    csv_path = os.path.join(ROOT, "资产清单.csv")
    ok = miss = bad = 0
    with open(csv_path, encoding="utf-8-sig") as f:
        for row in csv.DictReader(f):
            rel = row["文件"]
            if rel == "—" or not row["SHA256"] or row["SHA256"] == "—":
                continue
            path = os.path.join(ROOT, rel.replace("/", os.sep))
            if not os.path.isfile(path):
                print(f"[缺失] {rel}")
                miss += 1
                continue
            got = sha256(path)
            if got != row["SHA256"]:
                print(f"[不符] {rel}\n  清单 {row['SHA256']}\n  实际 {got}")
                bad += 1
            else:
                ok += 1
    print(f"通过 {ok}，缺失 {miss}，不符 {bad}")
    return 1 if (miss or bad) else 0


if __name__ == "__main__":
    sys.exit(main())
