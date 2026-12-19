#!/usr/bin/env python3
"""生成城市模式 16 开间高保真店招/橱窗图集（R11 / P8.1+ 视觉资产）。

为什么有它：Unity 城市模式 P8.1 的 `MakeShopfrontTexture()` 只有 4 列、128×256 的
程序化拟字格，整条 7.8 km 只有 4 种招牌且文字不可读，放大后像马赛克色块。
本脚本用仓库自带 OFL 字体《得意黑》(UI设计/字体/SmileySans-Oblique.ttf) 烘焙
16 个有真实中文店名（与 Web 城市模式底商池一致、无真实品牌）的底层店面图集：
每列一个开间 256×512，上方是背光灯箱招牌（真店名 + 边框 + 光晕），
下方是橱窗/玻璃门（室内暖光、吊灯、菜单、货架、柜台、玻璃反光）。

输出：
  game/Assets/Resources/City/city_shopfronts_16.png   4096×512 RGBA（16 列）
  game/Assets/Resources/City/city_shopfronts_16.json  开间索引/店名（台账）

用法：python game/Tools/City/generate_city_shopfronts.py
"""
from __future__ import annotations

import json
import math
import os
import random
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = next(p for p in Path(__file__).resolve().parents if (p / "UI设计").exists())
FONT = ROOT / "UI设计" / "字体" / "SmileySans-Oblique.ttf"
OUT_DIR = Path(sys.argv[1]) if len(sys.argv) > 1 else (ROOT / "game" / "Assets" / "Resources" / "City")
OUT_NAME = "city_shopfronts_16"

CELL_W, CELL_H = 256, 512
COLS = 16
ATLAS_W, ATLAS_H = CELL_W * COLS, CELL_H

# (店名, 招牌底色, 招牌强调色/字色底调, 室内色调, 类型, 小副标)
SHOPS = [
    ("糖水铺",   (146, 43, 26),  (255, 226, 168), (255, 176, 96),  "food",   "现熬"),
    ("牛肉丸",   (158, 32, 30),  (255, 232, 186), (255, 150, 92),  "food",   "手打"),
    ("猪脚饭",   (170, 88, 22),  (255, 240, 204), (255, 168, 88),  "food",   "卤味"),
    ("便利店",   (22, 74, 132),  (214, 240, 255), (208, 236, 238), "retail", "24H"),
    ("贴膜",     (18, 78, 110),  (190, 248, 255), (150, 222, 242), "service", "手机"),
    ("电鸡快修", (18, 104, 74),  (226, 255, 214), (176, 232, 190), "service", "维修"),
    ("快递驿站", (120, 82, 16),  (255, 244, 196), (255, 214, 132), "service", "寄存"),
    ("石磨肠粉", (186, 64, 32),  (255, 244, 214), (255, 190, 118), "food",   "现磨"),
    ("柠檬茶",   (176, 142, 18), (255, 252, 200), (255, 232, 128), "drink",  "手打"),
    ("云吞面",   (150, 36, 42),  (255, 238, 200), (255, 172, 108), "food",   "竹升"),
    ("烧烤档",   (58, 26, 24),   (255, 170, 90),  (255, 128, 72),  "food",   "宵夜"),
    ("鲜果捞",   (26, 106, 42),  (236, 255, 208), (196, 240, 150), "retail", "鲜切"),
    ("剪艺理发", (132, 26, 38),  (255, 232, 232), (238, 206, 222), "service", "造型"),
    ("街坊药房", (14, 98, 60),   (226, 255, 232), (190, 240, 222), "retail", "药房"),
    ("巷口早餐", (128, 72, 24),  (255, 240, 196), (255, 184, 104), "food",   "早点"),
    ("阿嬷奶茶", (128, 44, 78),  (255, 236, 214), (255, 190, 168), "drink",  "手作"),
]


def _lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(3))


def _vgrad(size, top, bottom):
    w, h = size
    img = Image.new("RGB", (1, h))
    px = img.load()
    for y in range(h):
        px[0, y] = _lerp(top, bottom, y / max(1, h - 1))
    return img.resize((w, h))


def _fit_font(text, max_w, max_size, min_size=18):
    size = max_size
    while size > min_size:
        f = ImageFont.truetype(str(FONT), size)
        bb = f.getbbox(text)
        if bb[2] - bb[0] <= max_w and bb[3] - bb[1] <= max_size:
            return f
        size -= 1
    return ImageFont.truetype(str(FONT), min_size)


def _centered_text(draw, box, text, font, fill, stroke=None, stroke_w=0, dx=0, dy=0):
    x0, y0, x1, y1 = box
    bb = font.getbbox(text)
    tw, th = bb[2] - bb[0], bb[3] - bb[1]
    x = x0 + (x1 - x0 - tw) / 2 - bb[0] + dx
    y = y0 + (y1 - y0 - th) / 2 - bb[1] + dy
    draw.text((x, y), text, font=font, fill=fill, stroke_width=stroke_w, stroke_fill=stroke)


def draw_shop(name, bg, fg, interior, kind, tag, rng: random.Random) -> Image.Image:
    img = Image.new("RGB", (CELL_W, CELL_H), (20, 20, 24))
    d = ImageDraw.Draw(img, "RGBA")

    # ---------- 1. 招牌灯箱 (top y 0..126) ----------
    # 外框：深色铝框 + 内嵌灯箱，留出上/左/右 6px 结构边
    d.rectangle([0, 0, CELL_W, 126], fill=(18, 19, 23))
    d.rectangle([0, 0, CELL_W, 5], fill=(58, 56, 54))            # 顶部檐口亮边
    lx0, ly0, lx1, ly1 = 7, 10, CELL_W - 8, 114
    panel = _vgrad((lx1 - lx0, ly1 - ly0), _lerp(bg, (255, 255, 255), 0.10), _lerp(bg, (0, 0, 0), 0.22))
    img.paste(panel, (lx0, ly0))
    # 灯管热区：中央横条更亮，模拟灯箱内部灯管
    glow = Image.new("RGBA", (CELL_W, CELL_H), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    cx = (lx0 + lx1) // 2
    gd.ellipse([cx - 96, ly0 + 4, cx + 96, ly0 + 72], fill=(255, 246, 214, 74))
    gd.rectangle([lx0 + 6, ly0 + 4, lx1 - 6, ly0 + 14], fill=(255, 250, 226, 52))
    glow = glow.filter(ImageFilter.GaussianBlur(13))
    glow = glow.crop((0, 0, CELL_W, 128))
    img.paste(glow, (0, 0), glow)
    d = ImageDraw.Draw(img, "RGBA")
    # 内描边 + 角标
    d.rectangle([lx0 + 3, ly0 + 3, lx1 - 3, ly1 - 3], outline=(255, 248, 226, 148), width=2)
    d.rectangle([lx0, ly0, lx1, ly1], outline=(80, 78, 76, 255), width=1)
    # 主店名：粗体 + 深色描边 + 暖白字，保证 10~40 m 可读（4 字店名也尽量填满灯箱）
    text_w = 210 if len(name) >= 3 else 196
    font = _fit_font(name, text_w, 48 if len(name) <= 2 else (46 if len(name) == 3 else 43))
    _centered_text(d, (lx0 + 2, ly0 + 1, lx1 - 2, ly1 - 6), name, font, (255, 249, 232),
                   stroke=_lerp(bg, (0, 0, 0), 0.62), stroke_w=2, dy=1, dx=1)
    _centered_text(d, (lx0 + 2, ly0 + 1, lx1 - 2, ly1 - 6), name, font, (255, 249, 232),
                   stroke=None, dy=-1, dx=-1)
    # 小副标（左上/右上角小圆角签：现熬 / 24H / 手打…）
    tag_font = ImageFont.truetype(str(FONT), 21)
    tb = tag_font.getbbox(tag)
    tw = tb[2] - tb[0] + 14
    tx = lx1 - tw - 8
    d.rounded_rectangle([tx, ly0 + 7, tx + tw, ly0 + 34], radius=5, fill=(*_lerp(bg, (0, 0, 0), 0.55), 236))
    _centered_text(d, (tx, ly0 + 5, tx + tw, ly0 + 33), tag, tag_font, _lerp(fg, bg, 0.08))
    # 招牌下沿压条 / 阴影
    d.rectangle([0, 118, CELL_W, 130], fill=(16, 16, 19))
    d.rectangle([0, 118, CELL_W, 120], fill=(*_lerp(bg, (255, 255, 255), 0.22), 255))

    # ---------- 2. 橱窗与玻璃门 (y 130..470) ----------
    pans = [(10, 86), (92, 168), (174, 244)]   # 两扇橱窗 + 一扇玻璃门
    x_frame = (14, 15, 18)
    d.rectangle([0, 130, CELL_W, 472], fill=x_frame)
    for pi, (px0, px1) in enumerate(pans):
        pw = px1 - px0
        top, bot = 138, 448
        # 室内背景：上亮下暗（顶灯照亮天花板与后墙）
        pimg = _vgrad((pw, bot - top), _lerp(interior, (255, 255, 255), 0.42), _lerp(interior, (32, 22, 16), 0.46))
        img.paste(pimg, (px0, top))
        # 顶部灯带
        d.rectangle([px0 + 4, top + 3, px1 - 5, top + 9], fill=(255, 248, 222))
        d.rectangle([px0 + 4, top + 10, px1 - 5, top + 16], fill=(255, 236, 190, 120))
        # 后墙/墙面细节按类型
        if kind == "food":
            # 吊灯 + 菜单牌 / 蒸笼（按窗格变化，避免三联窗复制粘贴）+ 蒸汽
            for k in range(1 if pi == 1 else 2):
                lxp = px0 + 16 + k * (pw - 34)
                d.line([(lxp + 6, top + 10), (lxp + 6, top + 32)], fill=(40, 30, 24), width=1)
                d.ellipse([lxp - 2, top + 30, lxp + 14, top + 40], fill=(255, 224, 150))
                d.ellipse([lxp + 1, top + 33, lxp + 11, top + 42], fill=(255, 250, 224))
            mx0, mx1 = px0 + 4, px1 - 4
            if pi == 1:
                # 蒸笼/汤锅：三层竹蒸笼 + 大白汤锅，暖光蒸汽
                bx = px0 + pw // 2
                for tier in range(3):
                    wy = top + 166 - tier * 22
                    d.rounded_rectangle([bx - 26, wy, bx + 26, wy + 20], radius=3, fill=(*_lerp((206, 160, 92), interior, 0.25), 255))
                    d.rectangle([bx - 26, wy + 17, bx + 26, wy + 20], fill=(92, 64, 34))
                    d.rectangle([bx - 22, wy + 3, bx + 22, wy + 6], fill=(236, 196, 124, 200))
                d.rectangle([bx - 30, top + 164, bx + 30, top + 168], fill=(92, 64, 34))
                d.ellipse([px0 + 6, top + 178, px0 + 38, top + 198], fill=(236, 232, 222))
                d.ellipse([px0 + 10, top + 181, px0 + 34, top + 191], fill=(*_lerp(bg, (255, 236, 200), 0.35), 255))
                steam_y0 = top + 100
            else:
                # 菜单条（悬挂深色牌 + 浅色字条）
                d.rectangle([mx0, top + 44, mx1, top + 96], fill=(*_lerp(bg, (0, 0, 0), 0.35), 235))
                d.rectangle([mx0, top + 44, mx1, top + 47], fill=(255, 236, 196))
                for row in range(3):
                    y = top + 54 + row * 13
                    d.rectangle([mx0 + 5, y, mx1 - 22, y + 5], fill=(255, 240, 208, 210))
                    d.rectangle([mx1 - 17, y, mx1 - 6, y + 5], fill=(255, 206, 124, 220))
                steam_y0 = top + 148
            # 柜台 + 碗/锅
            d.rectangle([px0 + 2, top + 190, px1 - 2, bot], fill=(*_lerp(bg, (18, 14, 12), 0.78), 255))
            d.rectangle([px0 + 2, top + 190, px1 - 2, top + 194], fill=(255, 204, 138, 210))
            for k in range(2 if pi == 1 else 3):
                lxp = px0 + 12 + k * 24
                d.ellipse([lxp, top + 180, lxp + 16, top + 190], fill=(250, 240, 218))
                d.ellipse([lxp + 2, top + 182, lxp + 14, top + 188], fill=(*_lerp(bg, (120, 60, 24), 0.55), 255))
            if pi != 2 or rng.random() < 0.5:
                sx = px0 + rng.randint(16, 44)
                steam = Image.new("RGBA", (CELL_W, CELL_H), (0, 0, 0, 0))
                sd = ImageDraw.Draw(steam)
                for k in range(3):
                    sd.ellipse([sx + k * 5 - 6, steam_y0 - k * 10, sx + k * 5 + 10, steam_y0 + 20 - k * 10], fill=(255, 250, 240, 34))
                steam = steam.filter(ImageFilter.GaussianBlur(4)).crop((0, 0, CELL_W, 472))
                img.paste(steam, (0, 0), steam)
                d = ImageDraw.Draw(img, "RGBA")
        elif kind == "drink":
            # 亮色菜单墙 + 饮品杯排 + 柜台（中间窗格换一张大海报，避免三联重复）
            if pi == 1:
                d.rectangle([px0 + 8, top + 34, px1 - 8, top + 132], fill=(*_lerp(bg, (255, 246, 224), 0.18), 240))
                d.rectangle([px0 + 8, top + 34, px1 - 8, top + 132], outline=(255, 244, 214, 200), width=2)
                big_font = ImageFont.truetype(str(FONT), 30)
                _centered_text(d, (px0 + 8, top + 40, px1 - 8, top + 76), "鲜萃", big_font, (255, 248, 226))
                _centered_text(d, (px0 + 8, top + 78, px1 - 8, top + 114), tag, ImageFont.truetype(str(FONT), 26), (255, 232, 170))
                # 大杯奶茶插画
                bx = px0 + pw // 2
                d.polygon([(bx - 17, top + 150), (bx + 17, top + 150), (bx + 12, top + 196), (bx - 12, top + 196)], fill=(250, 232, 204))
                d.rectangle([bx - 15, top + 158, bx + 15, top + 174], fill=(*_lerp(bg, (160, 96, 40), 0.45), 255))
                d.rectangle([bx - 3, top + 130, bx + 3, top + 152], fill=(255, 236, 190))
                for k in range(3):
                    d.ellipse([bx - 12 + k * 8, top + 186, bx - 6 + k * 8, top + 192], fill=(70, 44, 30))
            else:
                d.rectangle([px0 + 4, top + 26, px1 - 4, top + 104], fill=(*_lerp(interior, (255, 255, 255), 0.55), 236))
                for row in range(4):
                    y = top + 34 + row * 17
                    d.rectangle([px0 + 9, y, px0 + 38, y + 8], fill=(*_lerp(bg, (40, 30, 20), 0.45), 230))
                    d.rectangle([px1 - 26, y, px1 - 9, y + 8], fill=(*_lerp(bg, (40, 30, 20), 0.30), 220))
                # 杯架/杯子剪影
                for k in range(4):
                    cxp = px0 + 10 + k * ((pw - 26) // 3)
                    d.polygon([(cxp, top + 166), (cxp + 12, top + 166), (cxp + 10, top + 186), (cxp + 2, top + 186)], fill=(255, 246, 228))
                    d.rectangle([cxp + 4, top + 156, cxp + 8, top + 166], fill=(255, 236, 190))
            d.rectangle([px0 + 1, top + 200, px1 - 1, bot], fill=(*_lerp(bg, (36, 26, 20), 0.66), 255))
            d.rectangle([px0 + 1, top + 200, px1 - 1, top + 205], fill=(255, 238, 200, 225))
        elif kind == "retail":
            # 多层货架 + 彩色商品 + 冷柜亮条
            for row in range(4):
                sy = top + 58 + row * 44
                d.rectangle([px0 + 4, sy + 30, px1 - 4, sy + 34], fill=(52, 46, 42))
                x = px0 + 7
                while x < px1 - 12:
                    w = rng.randint(5, 11)
                    h = rng.randint(14, 26)
                    col = rng.choice([(238, 96, 74), (250, 206, 92), (110, 196, 132), (116, 178, 240), (246, 240, 226), (214, 128, 196), (240, 152, 76)])
                    col = _lerp(col, interior, 0.24)
                    d.rectangle([x, sy + 30 - h, x + w, sy + 30], fill=col)
                    x += w + rng.randint(2, 4)
            d.rectangle([px0 + 1, top + 214, px1 - 1, bot], fill=(*_lerp(bg, (30, 28, 26), 0.62), 255))
            d.rectangle([px0 + 1, top + 214, px1 - 1, top + 219], fill=(240, 244, 236, 200))
        else:
            # service：告示/海报墙 + 工作台 + 工具/货架
            for row in range(3):
                for col_i in range(2):
                    x = px0 + 6 + col_i * ((pw - 12) // 2)
                    w = (pw - 16) // 2
                    y = top + 34 + row * 36
                    tint = _lerp(bg, (250, 244, 228), 0.45 + 0.12 * col_i)
                    d.rectangle([x, y, x + w, y + 28], fill=(*tint, 230))
                    d.rectangle([x + 3, y + 4, x + w - 3, y + 9], fill=(*_lerp(bg, (255, 255, 255), 0.25), 230))
                    d.rectangle([x + 3, y + 14, x + w - 8, y + 17], fill=(*_lerp(bg, (20, 20, 20), 0.25), 190))
                    d.rectangle([x + 3, y + 21, x + w - 14, y + 24], fill=(*_lerp(bg, (20, 20, 20), 0.25), 170))
            # 工作台与设备剪影
            d.rectangle([px0 + 2, top + 174, px1 - 2, top + 184], fill=(46, 42, 40))
            d.rectangle([px0 + 8, top + 186, px1 - 8, bot], fill=(*_lerp(bg, (24, 24, 26), 0.7), 255))
            bx = px0 + 14
            d.rectangle([bx, top + 148, bx + 26, top + 174], fill=(30, 32, 36))
            d.rectangle([bx + 4, top + 152, bx + 22, top + 164], fill=(120, 210, 226, 210))
            d.rectangle([px1 - 34, top + 156, px1 - 10, top + 174], fill=(210, 214, 220, 180))

        # 底部踢脚（不锈钢/深色石材）
        d.rectangle([px0, bot, px1, 462], fill=(34, 34, 38))
        d.rectangle([px0, bot, px1, bot + 3], fill=(112, 108, 102))

        # 玻璃反光斜纹 + 轻微污渍渐变（alpha 叠加到已绘制的窗格上）
        gl = Image.new("RGBA", (pw, bot - top), (0, 0, 0, 0))
        gld = ImageDraw.Draw(gl)
        for k in range(3):
            x0 = rng.randint(-20, pw - 10)
            w = rng.randint(5, 15)
            gld.polygon([(x0, 0), (x0 + w, 0), (x0 + w + 34, bot - top), (x0 + 34, bot - top)], fill=(255, 255, 255, 20))
        gld.rectangle([0, int((bot - top) * 0.72), pw, bot - top], fill=(20, 14, 10, 22))
        img_rgba = img.convert("RGBA")
        img_rgba.alpha_composite(gl, (px0, top))
        img = img_rgba.convert("RGB")
        d = ImageDraw.Draw(img, "RGBA")

    # 竖梃高光 + 玻璃门外把手与营业牌
    for x in (88, 90, 170, 172):
        d.line([(x, 132), (x, 468)], fill=(82, 78, 72), width=1)
    # 门：中横档 + 推拉把手 + 挂着的「营业中」
    dx0, dx1 = pans[2]
    d.rectangle([dx0 + 2, 286, dx1 - 2, 291], fill=(60, 54, 48))
    d.rectangle([dx0 + 30, 236, dx0 + 36, 292], fill=(196, 190, 176))
    d.rectangle([dx0 + 30, 236, dx0 + 32, 292], fill=(246, 240, 220))
    if rng.random() < 0.7:
        sf = ImageFont.truetype(str(FONT), 17)
        d.rounded_rectangle([dx0 + 4, 146, dx1 - 4, 170], radius=3, fill=(*_lerp(bg, (255, 255, 255), 0.08), 240), outline=(255, 242, 204), width=1)
        _centered_text(d, (dx0 + 4, 144, dx1 - 4, 170), "营业中", sf, (255, 246, 220))

    # ---------- 3. 窗台 / 雨棚投影 / 底座 (y 470..512) ----------
    d.rectangle([0, 462, CELL_W, 476], fill=(58, 54, 50))
    d.rectangle([0, 462, CELL_W, 465], fill=(126, 118, 106))
    d.rectangle([0, 476, CELL_W, CELL_H], fill=(26, 27, 31))
    d.rectangle([0, 476, CELL_W, 480], fill=(52, 50, 48))
    for k in range(0, CELL_W, 32):
        d.line([(k, 480), (k, 511)], fill=(18, 19, 22), width=1)
    # 整体 vignette：四边略压暗，竖向相邻开间有接缝
    d.rectangle([0, 0, 2, CELL_H], fill=(10, 10, 12))
    d.rectangle([CELL_W - 2, 0, CELL_W, CELL_H], fill=(10, 10, 12))
    return img


def main():
    rng = random.Random(20261219)
    atlas = Image.new("RGB", (ATLAS_W, ATLAS_H), (16, 16, 19))
    manifest = {"schemaVersion": 1, "asset": OUT_NAME, "cell": [CELL_W, CELL_H], "cols": COLS,
                "font": "UI设计/字体/SmileySans-Oblique.ttf (OFL 1.1)", "shops": []}
    for i, (name, bg, fg, interior, kind, tag) in enumerate(SHOPS):
        cell = draw_shop(name, bg, fg, interior, kind, tag, rng)
        atlas.paste(cell, (i * CELL_W, 0))
        manifest["shops"].append({"index": i, "name": name, "kind": kind, "tag": tag})
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    out_png = OUT_DIR / f"{OUT_NAME}.png"
    atlas.save(out_png, optimize=True)
    (OUT_DIR / f"{OUT_NAME}.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {out_png} {atlas.size} {out_png.stat().st_size} bytes")
    print(f"wrote {OUT_DIR / (OUT_NAME + '.json')} ({len(SHOPS)} shops)")


if __name__ == "__main__":
    main()