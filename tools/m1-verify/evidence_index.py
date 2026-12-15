#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""M1 验收证据汇总器：扫描工程内约定的证据落点，生成《M1 验收包索引》。

证据落点约定（与 M1 方案表 A / 表 B 的「证据落点」列一致）：
  - `game/Logs/m1-*.json`        引擎侧门禁 / 行为 / 事件 / 手感 / 稳定性台账
  - `验收/M1/**`                 截图、性能报告、频谱图、光照统计等验收证据
  - `.build-logs/*.log`          构建日志（Android / 鸿蒙 / WebGL）
  - `经验沉淀/*.md`              结论性记录

判定口径（严格按需求文档 12.10「没有证据的完成不算完成」）：
  已覆盖 —— 证据文件存在、有内容、且不是模拟器数据；仅代表「证据已产出」，仍需人工签字。
  未覆盖 —— 有证据但不合格：模拟器数据、文件里自称未验证/未覆盖、只有部分证据。
  缺证据 —— 证据文件不存在，或只写了非路径证据（如「录屏」「盲听记录」）而文件不在约定落点。
  模拟器数据一律不判为「已覆盖」。

证据类型三分（机器自检 / 文档声称 / 人工验收）不可混同：
  机器自检 —— 由脚本或命令实跑产出，带退出码与关键输出，可复跑复现。
  文档声称 —— 方案 / 决策记录 / 报告里的陈述，没有本轮实跑背书。
  人工验收 —— 人看画面、听声音、签字才能确认，脚本不可替代。
  证据文件用 `<!-- m1-evidence: status=… kind=… -->` 声明自己的状态与类型；
  索引里的「人工验收」缺口来自 证据/M1/证据登记.json 的 gaps 字段。

用法：
  python tools/m1-verify/evidence_index.py                 # 扫描并写 验收/M1/验收包索引.md
  python tools/m1-verify/evidence_index.py --plan 规划/M1-内容型垂直切片-设计方案.md
  python tools/m1-verify/evidence_index.py --out 验收/M1/验收包索引.md --json 验收/M1/验收包索引.json
"""

import argparse
import glob
import json
import os
import re
import struct
import sys
from datetime import datetime

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

DEFAULT_PLAN = os.path.join("规划", "M1-内容型垂直切片-设计方案.md")
DEFAULT_REGISTRY = os.path.join("证据", "M1", "证据登记.json")
PATH_EXT = (".md", ".json", ".png", ".jpg", ".jpeg", ".webp", ".log", ".apk", ".wav", ".txt", ".csv", ".gif")
LANDS = {
    "已覆盖": 3,
    "未覆盖": 2,
    "未验证": 1,
    "缺证据": 0,
}
KINDS = ("机器自检", "文档声称", "人工验收")

# 方案里写成口语的证据名 → 约定落点里的实际路径
NAME_ALIAS = {
    "性能报告": "验收/M1/性能报告.md",
    "频谱图": "验收/M1/频谱图.png",
    "光照统计": "验收/M1/光照统计.json",
    "细节物表": "验收/M1/细节物表.md",
}
# 人工验收项（脚本不可替代）
MANUAL_ITEMS = [
    ("折叠屏展开 / 折叠切换不中断", "验收标准.md 5.2、需求 13.3 跨端",
     "无折叠屏真机；工程侧只能用「窗口尺寸变化不中断」等价验证，真机形态必须人工"),
    ("手柄输入（映射 + 200 ms 内反映）", "验收标准.md 5.2、需求 13.3 操作",
     "无手柄真机；只能靠模拟器输入注入，真实手柄延迟与死区必须人工"),
    ("音频盲听（路段辨识 ≥60%、3 人 ≥2 人正确）", "验收标准.md 2.6、需求 10.2",
     "需要真机播放与主观记录，脚本只能出频谱图"),
    ("鸿蒙真机跑通一局", "验收标准.md 5.1、M1 方案 B28",
     "鸿蒙出包尚未成功，且真机需人工签名"),
    ("iOS 真机 / 模拟器冒烟", "验收标准.md 5.1、M1 方案 B29",
     "本机无 iOS 设备，只能靠 CI 出未签名 IPA"),
    ("主观审美与盲判（光照三态、镜头眩晕、试玩手感）", "验收标准.md 2.1 / 2.2 / 2.7",
     "需要人看画面、听声音、记录判断，脚本无法替代"),
    ("个人版资质与上架相关操作", "需求文档 12.x / 约定",
     "账号、许可、资质认证一律由人工完成"),
]


# ---------------------------------------------------------------- 工具
def repo_rel(path, root):
    try:
        return os.path.relpath(path, root).replace("\\", "/")
    except ValueError:
        return path


def looks_like_path(token):
    if token.startswith("同 ") or token in ("同上", "同左"):
        return False
    if "/" in token or "\\" in token:
        return True
    return token.lower().endswith(PATH_EXT)


def parse_plan(path):
    """解析 M1 方案的表 A / 表 B（只取这两个小节内的行），返回条目列表。"""
    with open(path, encoding="utf-8") as f:
        lines = f.read().splitlines()
    items = []
    section = ""
    for ln in lines:
        s = ln.strip()
        if s.startswith("###"):
            section = s.lstrip("#").strip()
            continue
        if not re.match(r"^表\s*[AB]\b", section):
            continue
        if not s.startswith("|"):
            continue
        cells = [c.strip() for c in s.strip().strip("|").split("|")]
        if len(cells) < 6:
            continue
        if not re.fullmatch(r"[AB]\d+", cells[0]):
            continue
        items.append({
            "id": cells[0],
            "source": cells[1],
            "requirement": cells[2],
            "mechanism": cells[3],
            "evidence_cell": cells[4],
            "plan_status": cells[5],
        })
    return items


def extract_evidence_tokens(cell):
    """从证据落点单元格里抽出：路径候选、别名引用、描述性人工证据。"""
    paths, aliases, manual = [], [], []
    for tok in re.findall(r"`([^`]+)`", cell):
        if re.fullmatch(r"同\s*[AB]\d+", tok):
            aliases.append(tok.replace("同 ", "").strip())
        elif looks_like_path(tok):
            paths.append(tok)
    # 别名可能没被反引号包住（表 B 里直接写「同 A16」）
    for m in re.finditer(r"同\s*([AB]\d+)", re.sub(r"`[^`]+`", "", cell)):
        if m.group(1) not in aliases:
            aliases.append(m.group(1))
    # 没被反引号包起来的部分（描述性）
    rest = re.sub(r"`[^`]+`", "", cell).strip()
    for piece in re.split(r"[、,，；;]", rest):
        piece = piece.strip()
        if not piece or re.fullmatch(r"同\s*[AB]\d+", piece) or piece in ("同上", "同左"):
            if piece in ("同上", "同左"):
                aliases.append("__prev__")
            continue
        clean = re.sub(r"[（(].*?[)）]", "", piece).strip()
        if clean in NAME_ALIAS:
            paths.append(NAME_ALIAS[clean])
            continue
        manual.append(piece)
    return paths, aliases, manual


def load_registry(path):
    """读证据登记表（可无）：路径别名、落点补充文件、逐条判定与理由。"""
    if not path or not os.path.isfile(path):
        return {"path_alias": {}, "token_files": {}, "items": {}}
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    data.setdefault("path_alias", {})
    data.setdefault("token_files", {})
    data.setdefault("items", {})
    return data


def resolve(root, token, registry=None):
    """把证据落点解析成实际存在的文件列表（支持通配、别名与登记表补充）。"""
    token = token.replace("\\", "/")
    cands = [os.path.join(root, token)]
    if token in NAME_ALIAS:
        cands.append(os.path.join(root, NAME_ALIAS[token]))
    if registry:
        alias = registry.get("path_alias", {}).get(token)
        if alias:
            cands.append(os.path.join(root, alias.replace("\\", "/")))
    abs_cands = []
    if os.path.isabs(token):
        abs_cands = [token]
    hits = []
    for c in cands + abs_cands:
        if any(ch in c for ch in "*?["):
            hits += [h for h in glob.glob(c, recursive=True) if os.path.isfile(h)]
        elif os.path.isfile(c):
            hits.append(c)
    # 性能报告：采样器产出在 验收/M1/性能采样/<时间戳>/m1-perf-report.md
    if not hits and token.endswith("性能报告.md"):
        hits += [h for h in glob.glob(os.path.join(root, "验收", "M1", "**", "m1-perf-report.md"), recursive=True)
                 if os.path.isfile(h)]
    # 登记表补充：同一落点还由哪些证据文件支撑
    if registry:
        for extra in registry.get("token_files", {}).get(token, []):
            p = os.path.join(root, extra.replace("\\", "/"))
            if os.path.isfile(p):
                hits.append(p)
    return sorted(set(hits))


DIRECTIVE = re.compile(r"<!--\s*m1-evidence:\s*status=([^;\s]+)\s*kind=([^;\s]+)\s*-->")


def read_directive(path):
    """读证据文件自己的状态 / 类型声明；没有声明返回 (None, None)。"""
    if not path.lower().endswith(".md"):
        return None, None
    try:
        with open(path, encoding="utf-8") as f:
            head = f.read(4000)
    except OSError:
        return None, None
    m = DIRECTIVE.search(head)
    if not m:
        return None, None
    return m.group(1).strip(), m.group(2).strip()



def png_size(path):
    try:
        with open(path, "rb") as f:
            head = f.read(33)
        if head[:8] == b"\x89PNG\r\n\x1a\n" and head[12:16] == b"IHDR":
            w, h = struct.unpack(">II", head[16:24])
            return f"{w}×{h}"
    except Exception:
        pass
    return None


def classify_file(path):
    """返回 (状态, 摘要, 证据类型)。状态 ∈ 已覆盖 / 未覆盖 / 未验证 / 缺证据。"""
    name = os.path.basename(path)
    try:
        size = os.path.getsize(path)
    except OSError:
        return "缺证据", "无法读取", "机器自检"
    if size == 0:
        return "缺证据", "文件为空", "机器自检"
    lower = name.lower()
    # 证据文件自己声明的状态与类型优先于启发式判定
    st, kind = read_directive(path)
    if st:
        head = ""
        try:
            with open(path, encoding="utf-8") as f:
                for line in f:
                    if line.startswith("#"):
                        head = line.strip().lstrip("#").strip()
                        break
        except OSError:
            pass
        return st, (f"文件自述：{st}（{kind}）；标题：{head}" if head else f"文件自述：{st}（{kind}）"), kind
    doc_like = ("规划" in path.replace("\\", "/").split("/")) or name == "决策记录.md"
    kind = "文档声称" if doc_like else "机器自检"
    if lower.endswith(".json"):
        try:
            with open(path, encoding="utf-8") as f:
                data = json.load(f)
        except Exception as e:
            return "未覆盖", f"JSON 解析失败：{e}", kind
        s = data.get("summary") if isinstance(data, dict) else None
        summary_bits = []
        if isinstance(s, dict):
            for k in ("is_emulator", "tier", "avg_fps", "first_frame_s", "crashes", "anrs"):
                if k in s:
                    summary_bits.append(f"{k}={s[k]}")
        keys = list(data.keys())[:8] if isinstance(data, dict) else []
        sim = False
        if isinstance(data, dict):
            sim = bool(data.get("simulator")) or bool((s or {}).get("is_emulator"))
        if isinstance(data, dict) and data.get("verified") is False:
            return "未验证", "文件自述 verified=false；" + "；".join(summary_bits), kind
        if sim:
            return "未覆盖", "模拟器数据，不作真机基线；" + "；".join(summary_bits), kind
        head = ("顶层字段：" + "、".join(keys)) if keys else "数组型 JSON"
        return "已覆盖", (head + ("；" + "；".join(summary_bits) if summary_bits else "")), kind
    if lower.endswith(".md"):
        try:
            with open(path, encoding="utf-8") as f:
                text = f.read()
        except Exception as e:
            return "未覆盖", f"读取失败：{e}", kind
        head = ""
        for line in text.splitlines():
            if line.startswith("#"):
                head = line.strip().lstrip("#").strip()
                break
        if not head:
            body = [l.strip() for l in text.splitlines() if l.strip()]
            head = body[0][:120] if body else ""
        marks = [m for m in ("未覆盖", "未验证", "缺证据", "模拟器") if m in text]
        if marks:
            return "未覆盖", f"标题：{head}；文中含标记：{'、'.join(marks)}", kind
        return "已覆盖", f"标题：{head}（{len(text.splitlines())} 行）", kind
    if lower.endswith(".png") or lower.endswith(".jpg") or lower.endswith(".jpeg") or lower.endswith(".webp"):
        dim = png_size(path)
        return "已覆盖", f"截图 {dim or '尺寸未知'}（{size // 1024} KB）—— 存在即已覆盖，目检仍需人工", kind
    if lower.endswith(".log"):
        with open(path, encoding="utf-8", errors="replace") as f:
            tail = f.read().strip().splitlines()[-1:] or [""]
        return "已覆盖", f"构建日志 {size // 1024} KB；末行：{tail[0][:100]}", kind
    return "已覆盖", f"文件 {size // 1024} KB", kind



def worst(statuses):
    return min(statuses, key=lambda s: LANDS.get(s, 0)) if statuses else "缺证据"


# ---------------------------------------------------------------- 主流程
def build_index(root, plan_path, args):
    with open(plan_path, encoding="utf-8") as f:
        plan_text = f.read()
    items = parse_plan(plan_path)
    registry = load_registry(getattr(args, "registry", None))
    reg_items = registry.get("items", {})

    by_id = {it["id"]: it for it in items}
    resolved_cache = {}
    it_paths = {}

    def get_paths(item_id):
        if item_id in resolved_cache:
            return resolved_cache[item_id]
        it = by_id.get(item_id)
        if not it:
            resolved_cache[item_id] = ([], [], [])
            return ([], [], [])
        paths, aliases, manual = extract_evidence_tokens(it["evidence_cell"])
        res = []
        for p in paths:
            for f in resolve(root, p, registry):
                res.append((p, f))
        it_paths[item_id] = paths
        resolved_cache[item_id] = (res, aliases, manual)
        return res, aliases, manual

    prev_map = {items[i]["id"]: (items[i - 1]["id"] if i else None) for i in range(len(items))}

    def collect(item_id, depth=0):
        """返回 (找到的 (token, 文件) 列表, 期望的 token 列表)，别名链递归解析。"""
        res, aliases, _ = get_paths(item_id)
        found = list(res)
        expected = list(it_paths.get(item_id, []))
        aliases = [prev_map.get(item_id) if a == "__prev__" else a for a in aliases]
        if not found and aliases and depth < 5:
            for al in aliases:
                if not al:
                    continue
                f2, e2 = collect(al, depth + 1)
                found += f2
                expected += e2
        return found, expected

    def alias_chain(item_id, depth=0):
        """该条目继承的别名链（含自身），用于继承登记表的判定与证据。"""
        chain = [item_id]
        aliases = get_paths(item_id)[1]
        aliases = [prev_map.get(item_id) if a == "__prev__" else a for a in aliases]
        for al in aliases:
            if al and al not in chain and depth < 5:
                chain += alias_chain(al, depth + 1)
        return chain

    def reg_files(item_id):
        """登记表里声明的附加证据文件（沿别名链继承）。"""
        out = []
        for iid in alias_chain(item_id):
            for rel in (reg_items.get(iid, {}).get("files") or []):
                p = os.path.join(root, rel.replace("\\", "/"))
                if os.path.isfile(p):
                    out.append((iid, p))
                else:
                    out.append((iid, p))  # 缺失也记录，渲染时提示
        return out

    def reg_field(item_id, field):
        """沿别名链取登记表的第一个非空字段。"""
        for iid in alias_chain(item_id):
            v = reg_items.get(iid, {}).get(field)
            if v:
                return v
        return None

    rows = []
    prev_id = None
    for it in items:
        aliases = get_paths(it["id"])[1]
        aliases = [prev_id if a == "__prev__" else a for a in aliases]
        res, expected = collect(it["id"])
        # 别名继承（如「同 A16」「同上」）
        for al in aliases:
            f2, e2 = collect(al)
            res = res + f2
            expected = expected + e2
        # 登记表补充的证据
        for src, p in reg_files(it["id"]):
            res = res + [(f"登记表:{src}", p)]
        evidences = []
        statuses = []
        seen_pairs = set()
        for token, f in res:
            if (token, f) in seen_pairs:
                continue
            seen_pairs.add((token, f))
            st, summ, kind = classify_file(f)
            statuses.append(st)
            evidences.append({"token": token, "path": f, "rel": repo_rel(f, root),
                              "status": st, "summary": summ, "kind": kind})
        # 每个期望的路径候选都必须能落到文件，否则计「缺证据」
        missing_tokens = []
        for tok in dict.fromkeys(expected):
            hits = [e for e in evidences if e["token"] == tok]
            if not hits:
                missing_tokens.append(tok)
                statuses.append("缺证据")
        computed = worst(statuses) if statuses else "缺证据"
        declared = reg_field(it["id"], "status")
        gaps = reg_field(it["id"], "gaps") or []
        reason = reg_field(it["id"], "reason")
        kinds = []
        for e in evidences:
            if e["kind"] and e["kind"] not in kinds:
                kinds.append(e["kind"])
        item_status = declared or computed
        rows.append({
            "id": it["id"], "source": it["source"], "requirement": it["requirement"],
            "mechanism": it["mechanism"], "evidence_cell": it["evidence_cell"],
            "plan_status": it["plan_status"], "status": item_status,
            "computed_status": computed, "declared_status": declared,
            "reason": reason, "gaps": gaps, "evidence_kinds": kinds,
            "evidences": evidences, "missing_evidence": missing_tokens,
            "manual_evidence": get_paths(it["id"])[2], "aliases": aliases,
        })
        prev_id = it["id"]

    # 约定的证据落点清单（role=验收证据 的才算验收产物；参考件不计入覆盖统计）
    landing = [
        ("game/Logs/m1-*.json", "引擎侧门禁 / 行为 / 事件 / 手感 / 稳定性台账", True, "验收证据"),
        ("验收/M1/截图/**", "三档截图、三态光照截图、每事件截图", True, "验收证据"),
        ("验收/M1/*.md", "性能报告、光照统计、细节物表等验收文档", True, "验收证据"),
        ("验收/M1/性能采样/**", "本工具产出的性能采样原始数据与报告（现有为模拟器数据）", True, "验收证据"),
        (".build-logs/*.log", "Android / 鸿蒙 / WebGL 构建日志（按决策记录不入库）", False, "参考"),
        ("证据/M1/**", "本轮整理的机器自检证据与原始输出留档", True, "验收证据"),
        ("经验沉淀/*.md", "结论性记录与做法沉淀（过程记录）", False, "参考"),
    ]

    landing_rows = []
    referenced = set()
    for r in rows:
        for e in r["evidences"]:
            referenced.add(os.path.normcase(e["path"]))
    for pat, desc, scoped, role in landing:
        hits = [h for h in glob.glob(os.path.join(root, pat), recursive=True) if os.path.isfile(h)]
        if pat.endswith("/**"):
            hits += [h for h in glob.glob(os.path.join(root, pat[:-3], "**", "*"), recursive=True)
                     if os.path.isfile(h)]
        hits = sorted(set(hits))
        orphans = [h for h in hits if os.path.normcase(h) not in referenced
                   and os.path.basename(h) != "验收包索引.md"] if scoped else []
        landing_rows.append({"pattern": pat, "desc": desc, "count": len(hits), "role": role,
                              "files": hits, "orphans": orphans})
    return rows, landing_rows, plan_text


def existence_check(root):
    """按真实文件路径核对关键证据：台账与音频，逐条看源文件是否真的在磁盘上。

    不看登记字符串，只看 JSON 里写的路径在磁盘上是否存在。
    """
    out = []

    # 资产台账
    ledger_rel = "game/Assets/Config/AssetLedger.json"
    ledger = os.path.join(root, ledger_rel.replace("/", os.sep))
    if os.path.isfile(ledger):
        with open(ledger, encoding="utf-8") as f:
            data = json.load(f)
        assets = data.get("assets") or []
        missing = [a.get("id") for a in assets
                   if not os.path.isfile(os.path.join(root, (a.get("sourcePath") or "").replace("/", os.sep)))]
        out.append({
            "name": "资产台账", "file": ledger_rel, "records": len(assets),
            "missing": missing,
            "note": f"逐条核对 sourcePath：{len(assets) - len(missing)} 条在磁盘上，{len(missing)} 条缺失",
        })
    else:
        out.append({"name": "资产台账", "file": ledger_rel, "records": 0, "missing": [],
                    "note": "台账文件不存在"})

    # M1 五层音频
    man_rel = "音频/M1五层/manifest.json"
    man = os.path.join(root, man_rel.replace("/", os.sep))
    if os.path.isfile(man):
        with open(man, encoding="utf-8") as f:
            data = json.load(f)
        files = data.get("文件") or []
        paths = [(x.get("id") or x.get("文件名"), x.get("相对路径")) for x in files]
        mix = (data.get("混音参考") or {}).get("文件")
        if mix:
            paths.append(("混音参考", mix))
        missing = [pid for pid, p in paths if not p or not os.path.isfile(os.path.join(root, p.replace("/", os.sep)))]
        out.append({
            "name": "M1 五层音频", "file": man_rel, "records": len(paths),
            "missing": missing,
            "note": f"逐条核对相对路径（{len(files)} 条素材 + 混音参考）：{len(paths) - len(missing)} 个在磁盘上，{len(missing)} 个缺失",
        })
    else:
        out.append({"name": "M1 五层音频", "file": man_rel, "records": 0, "missing": [],
                    "note": "manifest 不存在"})
    return out


def render(root, rows, landing_rows, args, out_rel, checks=None):
    checks = checks or []
    now = datetime.now().isoformat(timespec="seconds")
    L = []
    L.append("# M1 验收包索引")
    L.append("")
    L.append(f"- 生成时间：{now}")
    L.append(f"- 生成工具：`tools/m1-verify/evidence_index.py`（可复跑）")
    L.append(f"- 验收项来源：`{os.path.relpath(args.plan, root).replace(os.sep, '/')}`（表 A 共 "
             f"{len([r for r in rows if r['id'].startswith('A')])} 条、表 B 共 "
             f"{len([r for r in rows if r['id'].startswith('B')])} 条）")
    L.append("")
    L.append("> **判定口径**：已覆盖 = 证据文件存在且有内容、且不是模拟器数据（仍需人工签字）；"
             "未覆盖 = 有证据但不合格（模拟器数据 / 文件自述未验证 / 只覆盖一部分）；"
             "缺证据 = 约定落点里找不到文件。**模拟器数据不计入通过**（需求文档 12.10）。")
    L.append("")
    L.append("> **三类证据不可混同**：**机器自检** = 脚本或命令实跑产出，带退出码与关键输出，可复跑复现；"
             "**文档声称** = 方案 / 决策记录 / 报告里的陈述，没有本轮实跑背书；"
             "**人工验收** = 人看画面、听声音、签字才能确认，脚本不可替代。"
             "**本索引里的「已覆盖」只代表机器证据已产出，不等于验收通过**——"
             "凡「人工缺口」非空的条目，一律标注「仅机器证据，人工验收未完成」。")
    L.append("")
    counts = {k: len([r for r in rows if r["status"] == k]) for k in LANDS}
    L.append("| 状态 | 条目数 | 含义 |")
    L.append("| --- | --- | --- |")
    L.append(f"| 已覆盖 | {counts['已覆盖']} | 证据已产出（仍需人工签字确认） |")
    L.append(f"| 未覆盖 | {counts['未覆盖']} | 有证据但不合格（模拟器数据 / 自述未验证 / 只有部分证据） |")
    L.append(f"| 未验证 | {counts['未验证']} | 证据存在但明确标注未验证 |")
    L.append(f"| 缺证据 | {counts['缺证据']} | 约定落点里没有对应文件 |")
    L.append(f"| **合计** | **{len(rows)}** | |")
    L.append("")
    kinds_count = {k: len([r for r in rows if k in r["evidence_kinds"]]) for k in KINDS}
    L.append(f"证据类型分布：机器自检 {kinds_count['机器自检']} 条 / 文档声称 {kinds_count['文档声称']} 条 / "
             f"人工验收未完成 {len([r for r in rows if r['gaps']])} 条。")
    L.append("")

    L.append("## 1. 逐条验收项")
    L.append("")
    L.append("| # | 出处 | 验收要求（摘要） | 方案声称状态 | 证据状态 | 证据类型 | 证据文件 |")
    L.append("| --- | --- | --- | --- | --- | --- | --- |")
    for r in rows:
        ev = r["evidences"]
        if ev:
            links = []
            for e in ev:
                link = os.path.relpath(e["path"], os.path.dirname(os.path.join(root, out_rel)))
                link = link.replace("\\", "/")
                links.append(f"[{os.path.basename(e['path'])}]({link})")
            evtxt = "<br>".join(links)
        else:
            evtxt = "**（无）**"
        if r["manual_evidence"]:
            evtxt += "<br>*需人工：*" + "、".join(r["manual_evidence"][:4]) + ("…" if len(r["manual_evidence"]) > 4 else "")
        if r.get("missing_evidence"):
            evtxt += "<br>*缺落点：*" + "、".join(f"`{m}`" for m in r["missing_evidence"])
        if r.get("gaps"):
            evtxt += "<br>*人工缺口：*" + "、".join(r["gaps"])
        if r.get("reason"):
            evtxt += "<br>*理由：*" + r["reason"]
        req = r["requirement"].replace("|", "／")
        status = f"**{r['status']}**"
        if r["status"] == "已覆盖" and r.get("gaps"):
            status += "<br>（仅机器证据，人工验收未完成）"
        kinds = "+".join(r["evidence_kinds"]) or "—"
        L.append(f"| {r['id']} | {r['source']} | {req} | {r['plan_status']} | {status} | {kinds} | {evtxt} |")
    L.append("")
    diff = [r for r in rows if r.get("declared_status") and r["declared_status"] != r["computed_status"]]
    if diff:
        L.append("### 1.1 登记表显式判定与自动判定不一致的条目")
        L.append("")
        L.append("自动判定 = 按方案落点扫描文件得到的结果；显式判定 = 登记表 `证据/M1/证据登记.json` 里"
                 "写明的状态与理由。两者不一致时以显式判定为准，理由如下（逐条可审）。")
        L.append("")
        L.append("| 验收项 | 显式判定 | 自动判定 | 理由 |")
        L.append("| --- | --- | --- | --- |")
        for r in diff:
            L.append(f"| {r['id']} | {r['declared_status']} | {r['computed_status']} | {r.get('reason') or ''} |")
        L.append("")

    registry = load_registry(getattr(args, "registry", None))
    alias = registry.get("path_alias", {})
    if alias:
        L.append("### 1.2 落点路径校正（方案里写错、实际在别处的路径）")
        L.append("")
        L.append("方案表里的落点路径写错时，索引按登记表 `证据/M1/证据登记.json` 的 `path_alias` "
                 "解析到**真实文件路径**再判存在性，不按写错的字符串判缺证据。"
                 "（对应冲突清单 PATH-01 / ACCEPT-01；方案与需求口径文件本轮未改动。）")
        L.append("")
        L.append("| 方案里写的落点 | 实际文件路径 | 实际是否存在 |")
        L.append("| --- | --- | --- |")
        for bad, good in alias.items():
            ok = os.path.isfile(os.path.join(root, good.replace("\\", "/")))
            L.append(f"| `{bad}` | `{good}` | {'存在' if ok else '**不存在**'} |")
        L.append("")

    L.append("## 2. 证据摘要（逐文件）")
    L.append("")
    L.append("| 验收项 | 文件 | 状态 | 类型 | 内容摘要 |")
    L.append("| --- | --- | --- | --- | --- |")
    for r in rows:
        for e in r["evidences"]:
            L.append(f"| {r['id']} | `{e['rel']}` | {e['status']} | {e['kind']} | {e['summary']} |")
        for m in r.get("missing_evidence", []):
            L.append(f"| {r['id']} | `{m}` | 缺证据 | — | 约定落点里没有这个文件 |")
    L.append("")

    missing = [r for r in rows if r["status"] in ("缺证据", "未验证")]
    L.append("### 2.1 关键证据按真实文件路径的存在性核对")
    L.append("")
    L.append("不按登记字符串判定，直接打开证据文件、逐条把它写的路径在磁盘上核一遍。")
    L.append("")
    L.append("| 证据 | 文件 | 记录数 | 核对结果 | 缺失项 |")
    L.append("| --- | --- | --- | --- | --- |")
    for c in checks:
        miss = "、".join(c["missing"][:10]) + ("…" if len(c["missing"]) > 10 else "") if c["missing"] else "无"
        L.append(f"| {c['name']} | `{c['file']}` | {c['records']} | {c['note']} | {miss} |")
    L.append("")

    L.append("## 3. 缺失 / 未验证证据清单")
    L.append("")
    if missing:
        L.append("| 验收项 | 状态 | 缺什么 |")
        L.append("| --- | --- | --- |")
        for r in missing:
            want = r["evidence_cell"]
            got = "、".join(e["rel"] for e in r["evidences"]) or "（无）"
            extra = ("；原因：" + r["reason"]) if r.get("reason") else ""
            L.append(f"| {r['id']} | {r['status']} | 期望：`{want}`；现有：{got}{extra} |")
    else:
        L.append("无。")
    L.append("")


    L.append("## 4. 约定证据落点盘点")
    L.append("")
    L.append("| 落点 | 内容 | 文件数 | 角色 | 状态 |")
    L.append("| --- | --- | --- | --- | --- |")
    for lr in landing_rows:
        if lr.get("role") == "参考":
            st = "参考（不计入覆盖统计）"
        else:
            st = "已覆盖" if lr["count"] else "缺证据"
        L.append(f"| `{lr['pattern']}` | {lr['desc']} | {lr['count']} | {lr.get('role', '验收证据')} | {st} |")
    L.append("")
    orphan_all = []
    for lr in landing_rows:
        for o in lr["orphans"]:
            orphan_all.append((lr["pattern"], o))
    if orphan_all:
        L.append("### 4.1 已存在但未被任何验收项引用的证据（孤儿）")
        L.append("")
        for pat, o in orphan_all:
            L.append(f"- `{repo_rel(o, root)}`（来自 `{pat}`）")
        L.append("")

    L.append("## 5. 必须人工完成的验收项")
    L.append("")
    L.append("| 验收项 | 依据 | 为什么脚本做不了 |")
    L.append("| --- | --- | --- |")
    for name, basis, why in MANUAL_ITEMS:
        L.append(f"| {name} | {basis} | {why} |")
    L.append("")

    L.append("## 6. 复跑方式")
    L.append("")
    L.append("```powershell")
    L.append("python tools/m1-verify/evidence_index.py")
    L.append("python tools/m1-verify/perf_sampler.py --serial <设备> --tier mid --duration 1800 --sessions 10")
    L.append("```")
    L.append("")
    L.append("本轮新增的机器自检证据（各自带复跑命令、退出码与原样输出）：")
    L.append("")
    L.append("```powershell")
    L.append("python tools/verify_asset_ledger.py        # 资产台账 162 条 SHA-256")
    L.append("python \"资产\\工具\\核对校验和.py\"              # CC0 资产校验和")
    L.append("python tools/audio/verify_m1_audio.py      # 五层音频响度与循环接缝")
    L.append("python \"资产\\程序化\\tools\\check.py\"          # 程序化几何 27 模型回读核对")
    L.append("python CI/verify_project.py               # 工程与 CI 流水线预检")
    L.append("python 证据/M1/tools/collect_readonly_evidence.py   # 既有产出的只读转写")
    L.append("```")
    L.append("")
    L.append("本索引不修改任何工程文件，只读扫描；重跑会覆盖本文件。")
    L.append("")
    return "\n".join(L)


def main(argv=None):
    ap = argparse.ArgumentParser(description="M1 验收证据汇总器：扫描约定证据落点，生成《M1 验收包索引》")
    ap.add_argument("--root", help="仓库根目录（默认脚本上级两级）")
    ap.add_argument("--plan", help=f"验收项来源方案文件（默认 {DEFAULT_PLAN}）")
    ap.add_argument("--registry", help=f"证据登记表（默认 {DEFAULT_REGISTRY}）")
    ap.add_argument("--out", default=os.path.join("验收", "M1", "验收包索引.md"), help="Markdown 索引输出路径")
    ap.add_argument("--json", dest="json_out", default=os.path.join("验收", "M1", "验收包索引.json"),
                    help="JSON 索引输出路径")
    args = ap.parse_args(argv)

    root = os.path.abspath(args.root or os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
    args.plan = os.path.abspath(args.plan or os.path.join(root, DEFAULT_PLAN))
    if not os.path.exists(args.plan):
        print(f"找不到验收项来源文件：{args.plan}", file=sys.stderr)
        return 2
    args.registry = os.path.abspath(args.registry or os.path.join(root, DEFAULT_REGISTRY))
    out_path = os.path.abspath(args.out if os.path.isabs(args.out) else os.path.join(root, args.out))
    json_path = os.path.abspath(args.json_out if os.path.isabs(args.json_out) else os.path.join(root, args.json_out))
    os.makedirs(os.path.dirname(out_path), exist_ok=True)

    rows, landing_rows, _ = build_index(root, args.plan, args)
    md = render(root, rows, landing_rows, args, os.path.relpath(out_path, root), checks=existence_check(root))
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(md)
    payload = {
        "generated_at": datetime.now().isoformat(timespec="seconds"),
        "root": root,
        "plan": repo_rel(args.plan, root),
        "registry": repo_rel(args.registry, root) if os.path.isfile(args.registry) else None,
        "summary": {k: len([r for r in rows if r["status"] == k]) for k in LANDS},
        "summary_computed": {k: len([r for r in rows if r["computed_status"] == k]) for k in LANDS},
        "items": [{k: v for k, v in r.items() if k != "evidences"} |
                  {"evidences": [{**e, "path": None} for e in r["evidences"]]} for r in rows],
        "landing": [{**lr, "files": [repo_rel(f, root) for f in lr["files"]],
                     "orphans": [repo_rel(f, root) for f in lr["orphans"]]} for lr in landing_rows],
        "manual_items": [{"name": n, "basis": b, "why": w} for n, b, w in MANUAL_ITEMS],
    }
    with open(json_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(payload, f, ensure_ascii=False, indent=2)
    print(f"已生成：\n  {out_path}\n  {json_path}")
    for k in LANDS:
        print(f"  {k}: {payload['summary'][k]} 条")
    return 0



if __name__ == "__main__":
    sys.exit(main())
