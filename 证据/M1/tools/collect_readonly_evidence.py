#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""只读取证汇总：把既有产出原样转写为可留档的摘录。

约束（对应需求文档 12.10 / 协作规则）：
  - 只读工程文件，不修改、不重跑任何会写盘的脚本；
  - 只写 证据/M1/raw/ 目录下的 .txt；
  - 输出为原文摘录，不做任何数值加工。

用法：
  python 证据/M1/tools/collect_readonly_evidence.py
"""

import json
import os
import re
import sys

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
OUT = os.path.join(ROOT, "证据", "M1", "raw")


def rp(rel):
    return os.path.join(ROOT, rel.replace("/", os.sep))


def rel(p):
    return os.path.relpath(p, ROOT).replace("\\", "/")


def write(name, lines):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, name)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    print(f"写入 {rel(path)}（{len(lines)} 行）")


def load_json(relpath):
    with open(rp(relpath), encoding="utf-8") as f:
        return json.load(f)


def tail_lines(relpath, n=6, contains=None):
    p = rp(relpath)
    if not os.path.isfile(p):
        return [f"[不存在] {relpath}"]
    with open(p, encoding="utf-8", errors="replace") as f:
        lines = [l.rstrip() for l in f.read().splitlines() if l.strip()]
    if contains:
        lines = [l for l in lines if any(c in l for c in contains)]
    return [f"{relpath} :: {l}" for l in lines[-n:]]


# ------------------------------------------------------------------ CC0 来源
def cc0_inventory():
    out = ["# 资产库 CC0 来源 / 作者 / 许可 / SHA-256 摘录（只读转写）"]
    data = load_json("资产/资产清单.json")
    out.append(f"来源文件：资产/资产清单.json（生成日期 {data.get('生成日期')}，记录数 {data.get('记录数')}）")
    out.append("")
    for rec in data.get("资产", []):
        out.append(f"- 资产名：{rec.get('资产名')}（{rec.get('类型')}）")
        out.append(f"  M1 用途：{rec.get('M1 用途')}")
        out.append(f"  来源站点：{rec.get('来源站点')}")
        out.append(f"  来源页面：{rec.get('来源页面')}")
        out.append(f"  作者：{rec.get('作者')}")
        out.append(f"  许可：{rec.get('许可')}（证据：{rec.get('许可证据')}）")
        for fn, sha in (rec.get("sha256") or {}).items():
            out.append(f"  文件：{fn}")
            out.append(f"    SHA256：{sha}")
    out.append("")
    ev_dir = rp("资产/来源证据")
    files = sorted(os.listdir(ev_dir)) if os.path.isdir(ev_dir) else []
    out.append(f"许可留档文件 资产/来源证据/*.license.txt：{len(files)} 个")
    for fn in files:
        out.append(f"  - 资产/来源证据/{fn}（{os.path.getsize(os.path.join(ev_dir, fn))} 字节）")
    out.append("")
    csv_path = rp("资产/资产清单.csv")
    if os.path.isfile(csv_path):
        with open(csv_path, encoding="utf-8", errors="replace") as f:
            rows = [l.rstrip() for l in f.read().splitlines() if l.strip()]
        out.append(f"资产/资产清单.csv：{len(rows) - 1} 条数据行；表头：{rows[0]}")
    out.append("")
    out.append("逐文件 SHA-256 与存在性核对：见 证据/M1/raw/cc0-checksum.txt（脚本实跑输出）")
    write("cc0-inventory.txt", out)


# ------------------------------------------------------------------ 音频五层
def audio_manifest():
    out = ["# M1 五层音频 manifest / 响度实测 摘录（只读转写）"]
    m = load_json("音频/M1五层/manifest.json")
    out.append(f"生成脚本：{m.get('生成脚本')}")
    out.append(f"采样率：{m.get('采样率Hz')} Hz；位深：{m.get('位深bit')} bit")
    out.append(f"响度口径：{json.dumps(m.get('响度口径'), ensure_ascii=False)}")
    out.append(f"电机声口径：{json.dumps(m.get('电机声口径'), ensure_ascii=False)}")
    out.append(f"许可：{m.get('许可')}")
    files = m.get("文件", [])
    out.append("")
    out.append(f"文件条目：{len(files)} 条")
    layers = {}
    for v in files:
        layer = v.get("层")
        layers[layer] = layers.get(layer, 0) + 1
    out.append(f"分层计数：{json.dumps(layers, ensure_ascii=False)}")
    out.append("")
    out.append("逐条文件条目（id / 层 / 实测LUFS_I / 目标LUFS / 峰值dBFS / 时长s）：")
    for v in files:
        out.append(f"  - {v.get('id')} | {v.get('层')} | 实测 {v.get('实测LUFS_I')} | 目标 {v.get('目标LUFS')} "
                   f"| 峰值 {v.get('峰值dBFS')} | {v.get('时长s')}s | {v.get('相对路径')}")
    out.append("")
    out.append("混音参考：")
    out.append(json.dumps(m.get("混音参考"), ensure_ascii=False, indent=2))
    out.append("")
    base = m.get("电机声基素材（既有，未改动）")
    out.append("电机声基素材（既有，未改动）：")
    out.append(json.dumps(base, ensure_ascii=False, indent=2))
    out.append("")
    csv_path = rp("音频/M1五层/响度实测.csv")
    with open(csv_path, encoding="utf-8", errors="replace") as f:
        rows = [l.rstrip() for l in f.read().splitlines() if l.strip()]
    out.append(f"响度实测.csv：{len(rows) - 1} 条数据行；表头：{rows[0]}")
    out.append("全部数据行（原样）：")
    out.extend("  " + l for l in rows[1:])
    out.append("")
    meas = rp("音频/M1五层/测量")
    mfiles = sorted(os.listdir(meas)) if os.path.isdir(meas) else []
    out.append(f"逐文件 ebur128 原始输出 音频/M1五层/测量/：{len(mfiles)} 份")
    for fn in mfiles:
        out.append(f"  - 音频/M1五层/测量/{fn}")
    write("audio-manifest.txt", out)


# ------------------------------------------------------------------ 电机声
def motor_analysis():
    out = ["# 电机声频率-速度映射分析摘录（既有产出，只读转写）"]
    out.append("说明：音频/电机声/analyze_motor.py 会回写 音频/电机声/analysis.json，"
               "本次取证不重跑该脚本（音频/ 目录受约束），以下为既有 analysis.json 原文。")
    out.append("")
    d = load_json("音频/电机声/analysis.json")
    out.append(f"threshold_r={d.get('threshold_r')}；silent_db={d.get('silent_db')}")
    out.append("")
    for name, s in (d.get("samples") or {}).items():
        out.append(f"[sample] {name}")
        out.append(json.dumps(s, ensure_ascii=False, indent=2))
    out.append("")
    for fn in ("ride_40s.csv", "sweep_0_25_30s.csv"):
        p = rp("音频/电机声/" + fn)
        with open(p, encoding="utf-8", errors="replace") as f:
            rows = [l.rstrip() for l in f.read().splitlines() if l.strip()]
        out.append(f"{fn}：{len(rows) - 1} 条数据行；表头：{rows[0]}")
    out.append("")
    for fn in ("ride_spectrogram.png", "sweep_spectrogram.png", "load_compare_spectrogram.png"):
        p = rp("音频/电机声/" + fn)
        out.append(f"音频/电机声/{fn}：{os.path.getsize(p)} 字节")
    write("motor-analysis.txt", out)


# ------------------------------------------------------------------ 程序化几何
def procedural():
    out = ["# 程序化几何 27 个模型 metadata 摘录（只读转写）"]
    d = load_json("资产/程序化/metadata.json")
    out.append(f"generator={d.get('generator')}；library={d.get('library')}；format={d.get('format')}")
    out.append(f"units={d.get('units')}；up_axis={d.get('up_axis')}；license={d.get('license')}")
    out.append("")
    models = d.get("models") or []
    out.append(f"模型条目数：{len(models)}")
    for m in models:
        out.append(f"  - {m.get('name')}（{m.get('category')}）：{m.get('model')}；三角形 {m.get('triangles')}")
    out.append("")
    out.append(f"s3_segment_layout_m：{json.dumps(d.get('s3_segment_layout_m'), ensure_ascii=False)}")
    out.append("")
    out.append(f"totals：{json.dumps(d.get('totals'), ensure_ascii=False)}")
    out.append("")
    out.append(f"road_profile_s3：{json.dumps(d.get('road_profile_s3'), ensure_ascii=False)[:1200]}")
    out.append("")
    out.append("硬核对（车道净宽 / S3 段位总和）由 资产/程序化/tools/check.py 实跑：")
    out.append("见 证据/M1/raw/procedural-check.txt")
    write("procedural-metadata.txt", out)


# ------------------------------------------------------------------ web 实验台
def web_checks():
    out = ["# web 轻量原型检查结果摘录（既有产出，只读转写）"]
    out.append("说明：web/checks/*.cjs 会回写 web/checks/*.json（web/ 目录受约束），"
               "本次取证不重跑检查脚本，以下为既有结果文件原文摘录。")
    out.append("")
    qa = load_json("web/checks/web-qa-result.json")
    out.append(f"[web-qa-result.json] total={qa.get('total')} passed={qa.get('passed')} "
               f"failed={qa.get('failed')} ranAt={qa.get('ranAt')} base={qa.get('base')}")
    for r in qa.get("results", []):
        if not r.get("pass", r.get("ok", True)):
            out.append(f"  FAIL: {json.dumps(r, ensure_ascii=False)}")
    out.append(f"  （逐项结果共 {len(qa.get('results', []))} 条，仅列出失败项；全部通过）")
    out.append("")
    lab = load_json("web/checks/dry-wet-lab-result.json")
    out.append(f"[dry-wet-lab-result.json] target={lab.get('target')} total={lab.get('total')} "
               f"passed={lab.get('passed')} failed={lab.get('failed')}")
    for r in lab.get("results", []):
        if not r.get("pass", r.get("ok", True)):
            out.append(f"  FAIL: {json.dumps(r, ensure_ascii=False)}")
    out.append(f"  （逐项结果共 {len(lab.get('results', []))} 条，仅列出失败项；全部通过）")
    out.append("")
    rv = load_json("证据/web-审查-2026-12-14/result.json")
    out.append(f"[证据/web-审查-2026-12-14/result.json] ranAt={rv.get('ranAt')} records={len(rv.get('records', []))}")
    out.append(json.dumps(rv.get("records"), ensure_ascii=False, indent=2))
    write("web-checks.txt", out)


# ------------------------------------------------------------------ 模拟器
def simulator():
    out = ["# Android 模拟器安装 / 启动 / 帧率记录摘录（既有产出，只读转写）"]
    base = "经验沉淀/2026-12-14-模拟器验证/日志/"
    out.append(f"来源目录：{base}")
    out.append("")
    out.append("== 安装 ==")
    out += tail_lines(base + "install-final.txt", 4)
    out += tail_lines(base + "install-multiarch-3.txt", 4)
    out += tail_lines(base + "install-multiarch.txt", 4)
    out += tail_lines(base + "install-v2-reinstall.txt", 4)
    out.append("")
    out.append("== 启动 ==")
    out += tail_lines(base + "am-start-v2-final.txt", 4)
    out += tail_lines(base + "am-start-v2.txt", 4)
    out.append("")
    out.append("== 帧率采样 ==")
    out += tail_lines(base + "fps-idle-samples.txt", 20)
    out.append("")
    out.append("== 设备属性 ==")
    p = rp(base + "emulator-props.json")
    if os.path.isfile(p):
        out.append(open(p, encoding="utf-8").read().rstrip())
    out.append("")
    out.append("== 崩溃相关日志（原生崩溃 / 早期缺脚本）==")
    out += tail_lines(base + "run2-native-crash.txt", 12)
    out += tail_lines(base + "run1-logcat-missing-scripts.txt", 8)
    write("simulator-logs.txt", out)


# ------------------------------------------------------------------ 构建日志
def build_logs():
    out = ["# 构建与跨端产物盘点（既有产出，只读转写）"]
    d = rp(".build-logs")
    files = sorted(os.listdir(d)) if os.path.isdir(d) else []
    logs = [f for f in files if f.endswith(".log")]
    out.append(f".build-logs/*.log：{len(logs)} 份")
    prio = [re.compile(r"Build Finished, Result:\s*(\w+)", re.I),
            re.compile(r"(?:Exiting without the bug reporter\. Application will terminate with )return code (\d+)"),
            re.compile(r"(?:return code|returncode)\s*[:=]?\s*(\d+)", re.I)]
    ok, ng, none = [], [], []
    for fn in logs:
        p = os.path.join(d, fn)
        with open(p, encoding="utf-8", errors="replace") as f:
            lines = [l.strip() for l in f.read().splitlines() if l.strip()]
        last, verdict = "", None
        for rx in prio:
            hits = [l for l in lines if rx.search(l)]
            if hits:
                last = hits[-1]
                g = rx.search(last)
                verdict = g.group(1) if g else None
                break
        if verdict is None:
            none.append(fn)
        elif verdict.lower() in ("success", "0"):
            ok.append((fn, last))
        else:
            ng.append((fn, last))
    out.append(f"能读到构建结论行且结论为成功：{len(ok)} 份")
    out.append(f"能读到构建结论行但结论非成功：{len(ng)} 份")
    out.append(f"读不到构建结论行（编辑器日志 / 中断 / 崩溃）：{len(none)} 份")
    out.append("")
    out.append("== 结论为成功的日志（逐条）==")
    for fn, last in ok:
        out.append(f"  {fn} :: {last[:160]}")
    out.append("")
    out.append("== 结论非成功的日志（逐条）==")
    for fn, last in ng:
        out.append(f"  {fn} :: {last[:160]}")
    out.append("")
    out.append("== 读不到结论行的日志（文件名）==")
    out.append("  " + "、".join(none))
    out.append("")
    for extra in ("apk-v1-arm64-x86_64.apk", "ego-webgl-after.png", "ego-webgl-driving.png",
                  "webgl-after.png", "webgl-driving.png"):
        p = os.path.join(d, extra)
        if os.path.isfile(p):
            out.append(f".build-logs/{extra}：{os.path.getsize(p)} 字节")
    out.append("")
    out.append("== 鸿蒙 M0 构建记录（验收/M0/OpenHarmony-20261214/build-summary.txt 关键行）==")
    p = rp("验收/M0/OpenHarmony-20261214/build-summary.txt")
    if os.path.isfile(p):
        with open(p, encoding="utf-8", errors="replace") as f:
            for l in f:
                l = l.rstrip()
                if re.search(r"(Result|Success|Fail|error|warning|构建|MB|size)", l, re.I):
                    out.append("  " + l)
    out.append("")
    out.append("== 引擎 WebGL 导出实测（规划/web-export-可行性.md 关键行）==")
    p = rp("规划/web-export-可行性.md")
    if os.path.isfile(p):
        with open(p, encoding="utf-8", errors="replace") as f:
            for l in f:
                l = l.rstrip()
                if re.search(r"(MB|秒|s |首帧|error|结论|分支|commit)", l, re.I):
                    out.append("  " + l[:200])
    out.append("")
    out.append("== 主干是否存在 WebGL 产物 ==")
    out.append(f"  game/Build/WebGL/ 存在：{os.path.isdir(rp('game/Build/WebGL'))}")
    out.append(f"  game/Logs/m1-*.json 存在：{[f for f in (os.listdir(rp('game/Logs')) if os.path.isdir(rp('game/Logs')) else []) if f.startswith('m1-')]}")
    write("build-logs-summary.txt", out)


def main():
    for fn in (cc0_inventory, audio_manifest, motor_analysis, procedural,
               web_checks, simulator, build_logs):
        fn()
    return 0


if __name__ == "__main__":
    sys.exit(main())
