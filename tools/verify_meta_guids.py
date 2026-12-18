#!/usr/bin/env python3
"""资产 guid 卫生门禁（2026-12-19 新增，对应 P0-2）。

检查三件事：
  1) game/Assets 下全部 .meta 的 guid 必须是 32 位小写 hex（禁止团结偶发的 56 位 Base64）；
  2) game/Assets 内 guid 不得重复；
  3) game/Assets 内场景/预制体/材质/资产/JSON 的 hex guid 引用必须能在 game/Assets 或
     game/Library/PackageCache 里找到对应 .meta（悬空引用 = 0）；无 PackageCache 时（如 CI 干净检出）
     跳过第 3 项并给出 NOTE。
     遗留豁免：Assets/Scenes/AssetChainDemo.unity、Assets/Models/Ebike/EB_主角电鸡.prefab 是
     2026-12-14 旧电鸡管线的未引用资产（不在 Build Settings、无任何资产引用），已登记为 LEGACY_ALLOW；
     新资产不得再进豁免名单。

用法：python tools/verify_meta_guids.py [--root .]
退出码：0 通过；1 失败。
"""
from __future__ import annotations

import argparse
import collections
import os
import re
import sys

LEGACY_ALLOW = {
    "Assets/Scenes/AssetChainDemo.unity",
    "Assets/Models/Ebike/EB_主角电鸡.prefab",
}
HEX32 = re.compile(r"^[0-9a-f]{32}$")
GUID_LINE = re.compile(r"^guid:\s*(\S+)\s*$", re.M)
GUID_REF = re.compile(r"guid:\s*([0-9a-f]{32})\b")
REF_EXT = (".unity", ".prefab", ".mat", ".asset", ".json")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=".")
    args = ap.parse_args()
    root = os.path.abspath(args.root)
    assets = os.path.join(root, "game", "Assets")
    if not os.path.isdir(assets):
        print("FAIL：找不到 game/Assets")
        return 1

    metas = []
    for dp, dn, fn in os.walk(assets):
        for f in fn:
            if f.endswith(".meta"):
                metas.append(os.path.join(dp, f))
    metas.sort()

    bad_format, guids, no_guid = [], {}, []
    for mp in metas:
        rel = os.path.relpath(mp, root).replace("\\", "/")
        try:
            txt = open(mp, encoding="utf-8", errors="ignore").read()
        except OSError:
            continue
        m = GUID_LINE.search(txt)
        if not m:
            no_guid.append(rel)
            continue
        g = m.group(1)
        if not HEX32.match(g):
            bad_format.append((rel, g[:16]))
        guids.setdefault(g, []).append(rel)
    dups = {g: ps for g, ps in guids.items() if len(ps) > 1}

    # 已知集合（Assets + PackageCache）
    known = set(guids.keys())
    pkg_cache = os.path.join(root, "game", "Library", "PackageCache")
    has_pkg = os.path.isdir(pkg_cache)
    if has_pkg:
        for dp, dn, fn in os.walk(pkg_cache):
            for f in fn:
                if f.endswith(".meta"):
                    try:
                        txt = open(os.path.join(dp, f), encoding="utf-8", errors="ignore").read()
                        m = GUID_LINE.search(txt)
                        if m:
                            known.add(m.group(1))
                    except OSError:
                        pass

    dangling = collections.defaultdict(list)
    allowed_hits = 0
    if has_pkg:
        for dp, dn, fn in os.walk(assets):
            for f in fn:
                if not f.endswith(REF_EXT):
                    continue
                fp = os.path.join(dp, f)
                rel = os.path.relpath(fp, root).replace("\\", "/")
                asset_rel = rel[len("game/"):] if rel.startswith("game/") else rel
                try:
                    txt = open(fp, encoding="utf-8", errors="ignore").read()
                except OSError:
                    continue
                miss = []
                for g in set(GUID_REF.findall(txt)):
                    if g.startswith("00000000") or g in known:
                        continue
                    miss.append(g)
                if miss:
                    if asset_rel in LEGACY_ALLOW:
                        allowed_hits += len(miss)
                    else:
                        dangling[asset_rel] = miss

    print("资产 guid 卫生检查：.meta %d 个；非 hex32 %d；缺 guid %d；重复 guid %d 组" % (
        len(metas), len(bad_format), len(no_guid), len(dups)))
    if bad_format:
        for rel, g in bad_format[:20]:
            print("  FAIL 非 hex32 guid：%s (%s…)" % (rel, g))
        if len(bad_format) > 20:
            print("  ... 其余 %d 个省略" % (len(bad_format) - 20))
    if no_guid:
        for rel in no_guid[:10]:
            print("  FAIL 缺 guid 行：%s" % rel)
    if dups:
        for g, ps in list(dups.items())[:10]:
            print("  FAIL 重复 guid %s：%s" % (g, ps))
    if not has_pkg:
        print("  NOTE 无 game/Library/PackageCache（干净检出/CI），跳过悬空引用检查")
    elif dangling:
        total = sum(len(v) for v in dangling.values())
        print("  FAIL 悬空 guid 引用 %d 处 / %d 个文件：" % (total, len(dangling)))
        for rel, miss in list(dangling.items())[:12]:
            print("    %s: %d 处（%s）" % (rel, len(miss), ", ".join(m[:8] for m in miss[:3])))
    else:
        print("  PASS 悬空 guid 引用 0 处" + ("（遗留豁免 %d 处：AssetChainDemo / EB_主角电鸡.prefab）" % allowed_hits if allowed_hits else ""))

    ok = not bad_format and not no_guid and not dups and (not has_pkg or not dangling)
    print("== 结果：%s ==" % ("全部通过" if ok else "失败"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
