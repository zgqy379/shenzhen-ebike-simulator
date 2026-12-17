#!/usr/bin/env python3
"""画质截图的图像指标（与 Assets/Editor/M0LookDevProbe.cs 同一套公式）。

用法：
  python game/Tools/lookdev_metrics.py <输出.json> <图1.png> [图2.png ...]

只依赖 ffmpeg（把 PNG 解成 rgb24 原始像素）；无第三方 Python 库。
指标：平均亮度(Rec.709)、p5/p50/p95、对比度(亮度标准差)、暗部占比(<12)、高光占比(>235)、
      饱和度、色彩丰富度(Hasler-Süsstrunk)、冷暖差(meanR-meanB)、Sobel 边缘密度。
"""
import json
import math
import subprocess
import sys


def load_rgb(path):
    probe = subprocess.run(
        ["ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
         "stream=width,height", "-of", "csv=p=0:s=x", path],
        capture_output=True, text=True, check=True)
    w, h = [int(x) for x in probe.stdout.strip().split("x")]
    raw = subprocess.run(
        ["ffmpeg", "-v", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
        capture_output=True, check=True).stdout
    if len(raw) != w * h * 3:
        raise RuntimeError("unexpected raw size %d for %s (%dx%d)" % (len(raw), path, w, h))
    return w, h, raw


def luma(r, g, b):
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


def metrics(path):
    w, h, raw = load_rgb(path)
    n = w * h
    hist = [0] * 256
    sum_l = sum_l2 = 0.0
    sum_r = sum_g = sum_b = sum_sat = 0.0
    sum_rg = sum_rg2 = sum_yb = sum_yb2 = 0.0
    dark = bright = 0
    step = 3
    count = 0
    for i in range(0, n, step):
        o = i * 3
        r = raw[o]; g = raw[o + 1]; b = raw[o + 2]
        l = luma(r, g, b)
        sum_l += l; sum_l2 += l * l
        sum_r += r; sum_g += g; sum_b += b
        if l < 12.0: dark += 1
        if l > 235.0: bright += 1
        hist[int(l + 0.5)] += 1
        mx = max(r, g, b); mn = min(r, g, b)
        sum_sat += (mx - mn) / mx if mx > 0.5 else 0.0
        rg = r - g
        yb = 0.5 * (r + g) - b
        sum_rg += rg; sum_rg2 += rg * rg
        sum_yb += yb; sum_yb2 += yb * yb
        count += 1

    mean_l = sum_l / count
    var_l = max(0.0, sum_l2 / count - mean_l * mean_l)
    mean_rg = sum_rg / count; mean_yb = sum_yb / count
    std_rg = math.sqrt(max(0.0, sum_rg2 / count - mean_rg * mean_rg))
    std_yb = math.sqrt(max(0.0, sum_yb2 / count - mean_yb * mean_yb))
    colorfulness = math.sqrt(std_rg * std_rg + std_yb * std_yb) + 0.3 * math.sqrt(mean_rg * mean_rg + mean_yb * mean_yb)

    def pct(q):
        target = int(math.ceil(q * count))
        acc = 0
        for v in range(256):
            acc += hist[v]
            if acc >= target:
                return v
        return 255

    edge_sum = 0.0
    edge_n = 0
    stride = 2
    for y in range(1, h - 1, stride):
        row = y * w * 3
        up = row - w * 3
        dn = row + w * 3
        for x in range(1, w - 1, stride):
            c = x * 3
            l00 = luma(raw[up + c - 3], raw[up + c - 2], raw[up + c - 1])
            l01 = luma(raw[up + c], raw[up + c + 1], raw[up + c + 2])
            l02 = luma(raw[up + c + 3], raw[up + c + 4], raw[up + c + 5])
            l10 = luma(raw[row + c - 3], raw[row + c - 2], raw[row + c - 1])
            l12 = luma(raw[row + c + 3], raw[row + c + 4], raw[row + c + 5])
            l20 = luma(raw[dn + c - 3], raw[dn + c - 2], raw[dn + c - 1])
            l21 = luma(raw[dn + c], raw[dn + c + 1], raw[dn + c + 2])
            l22 = luma(raw[dn + c + 3], raw[dn + c + 4], raw[dn + c + 5])
            gx = -l00 + l02 - 2 * l10 + 2 * l12 - l20 + l22
            gy = -l00 - 2 * l01 - l02 + l20 + 2 * l21 + l22
            edge_sum += math.sqrt(gx * gx + gy * gy)
            edge_n += 1

    return {
        "file": path.replace("\\", "/"),
        "width": w,
        "height": h,
        "meanLum": round(mean_l, 2),
        "p5": pct(0.05),
        "p50": pct(0.50),
        "p95": pct(0.95),
        "contrast": round(math.sqrt(var_l), 2),
        "darkRatio": round(dark / count, 4),
        "brightRatio": round(bright / count, 4),
        "saturation": round(sum_sat / count, 4),
        "colorfulness": round(colorfulness, 2),
        "warmCool": round((sum_r - sum_b) / count, 2),
        "edgeDensity": round(edge_sum / edge_n if edge_n else 0.0, 3),
        "meanR": round(sum_r / count, 2),
        "meanG": round(sum_g / count, 2),
        "meanB": round(sum_b / count, 2),
    }


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        sys.exit(2)
    out = sys.argv[1]
    items = [metrics(p) for p in sys.argv[2:]]
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"generatedBy": "game/Tools/lookdev_metrics.py", "images": items}, f, ensure_ascii=False, indent=2)
    for m in items:
        print("%-52s meanLum=%6.2f p95=%3d dark=%5.1f%% colorfulness=%5.1f edge=%6.2f warmCool=%6.2f" % (
            m["file"].split("/")[-1], m["meanLum"], m["p95"], m["darkRatio"] * 100.0,
            m["colorfulness"], m["edgeDensity"], m["warmCool"]))


if __name__ == "__main__":
    main()
