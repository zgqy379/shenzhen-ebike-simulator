#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""增量补登台账新 SCOPE 缺项（保留历史 319 条记录原样不覆盖），随后由 verify_asset_ledger.py 独立复核。"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ledger_packaged_external  # noqa: E402


def main():
    root = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
    total = ledger_packaged_external.merge_into_ledger(root)
    print('台账合并完成，当前条目总数：%d（历史条目字段未改动）' % total)
    return 0


if __name__ == '__main__':
    sys.exit(main())
