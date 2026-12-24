#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""W-ART-09 闪电过曝独立像素复核：读取 ExperiencePolishEvidence 产出的基线与闪电连拍 PNG，
对中央 3D 区域（避开上下 HUD 边条）计算平均灰度亮度比，验证「闪电确实变亮但不再整屏泛白」。
历史问题单 W-ART-09 描述：闪电峰值整屏亮度 +169% 近乎泛白（亮度比约 2.69）。修复后目标区间 1.06~1.75（+6%~+75%，肉眼明确可见但不冲白）。
"""
import argparse
import json
import sys
from pathlib import Path

from PIL import Image, ImageStat


def roi_mean_luma(path: Path):
    with Image.open(path) as im:
        im = im.convert("RGB")
        w, h = im.size
        box = (int(w * 0.25), int(h * 0.18), int(w * 0.75), int(h * 0.60))
        crop = im.crop(box).convert("L")
        st = ImageStat.Stat(crop)
        return float(st.mean[0]), (w, h), box


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--dir", required=True, help="ExperiencePolishEvidence 输出目录")
    args = ap.parse_args()
    d = Path(args.dir)
    rep_p = d / "experience-polish-evidence.json"
    out = {"dir": str(d), "pass": False}
    if not rep_p.exists():
        out["error"] = "missing experience-polish-evidence.json"
        print(json.dumps(out, ensure_ascii=False, indent=2))
        return 1
    rep = json.loads(rep_p.read_text(encoding="utf-8"))
    base_files = sorted(p for p in d.glob("07-*.png"))
    burst = rep.get("flashBurst") or []
    if not base_files or not burst:
        out["error"] = "missing baseline or burst entries"
        print(json.dumps(out, ensure_ascii=False, indent=2))
        return 1
    base_path = base_files[0]
    base_luma, size, box = roi_mean_luma(base_path)
    samples = []
    for s in burst:
        p = d / s["file"]
        if not p.exists():
            continue
        lum, _, _ = roi_mean_luma(p)
        samples.append({"file": s["file"], "roiLuma": round(lum, 3), "ratio": round(lum / max(base_luma, 1e-6), 4),
                        "flashBoost": s.get("flashBoost"), "postExposure": s.get("postExposure")})
    peak = max(samples, key=lambda x: x["ratio"]) if samples else {"ratio": 0.0}
    ratio = peak["ratio"]
    # 判据：基线有效 + 连拍齐全 + 闪电确实提亮（>=1.06）但峰值不再冲白（<=1.75，远小于旧版约 2.69）
    probe_ok = bool(rep.get("pass")) and base_luma > 8.0
    ok = probe_ok and len(samples) == len(burst) and 1.06 <= ratio <= 1.75
    out = {
        "pass": ok,
        "imageSize": list(size),
        "roiBox": list(box),
        "baselineFile": base_path.name,
        "baselineRoiMeanLuma": round(base_luma, 3),
        "samples": samples,
        "peakRatio": round(ratio, 4),
        "peakBrightnessIncreasePct": round((ratio - 1.0) * 100.0, 2),
        "oldIssueApproxRatio": 2.69,
        "targetRange": [1.06, 1.75],
        "criteria": "probe.pass==true, baseline luma>8, burst count match, 1.06 <= peakRatio <= 1.75",
    }
    (d / "flash-luma-verify.json").write_text(
        json.dumps(out, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n"
    )
    print(json.dumps(out, ensure_ascii=False, indent=2))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
