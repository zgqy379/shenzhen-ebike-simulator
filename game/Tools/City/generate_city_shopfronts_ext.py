# -*- coding: utf-8 -*-
"""r9 城中村扩展店招图集与门牌/市井横幅图集生成器（纯 PIL + OFL 得意黑/思源黑体原创绘制，无第三方素材）。

产出（登记进 AssetLedger 并随 Resources/City 进包）：
  1) game/Assets/Resources/City/city_shopfronts_ext32.png  —— 4096x512，32 列 x 128x512 竖式灯箱招牌
     （新增 32 种原 16 列之外的城中村真实业态词条，叠加后街上可见店招达 16+32=48 列词条）
  2) game/Assets/Resources/City/city_plates_banners.png    —— 2048x1024，8 列 x 8 行（每格 256x128）共 64 格
     （前 32 格蓝底白字深圳城中村门牌号；后 32 格市井红布横幅/手写牌/提示语）

同时把词条索引写到 game/Tools/City/city_shopfronts_ext_index.json（不放进 Resources，无需额外台账）。
"""
import json
import os
from PIL import Image, ImageDraw, ImageFont, ImageFilter

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))
FONT_DIR = os.path.join(REPO, 'game', 'Assets', 'Resources', 'Fonts')
FONT_BOLD = os.path.join(FONT_DIR, 'SmileySans-Oblique.ttf')
FONT_REG = os.path.join(FONT_DIR, 'NotoSansSC-Regular.otf')


from fontTools.ttLib import TTFont as FTFont
_CMAP = None

def _cmap():
    global _CMAP
    if _CMAP is None:
        _CMAP = FTFont(FONT_BOLD).getBestCmap()
    return _CMAP


def assert_chars_supported(texts):
    cmap = _cmap()
    missing = []
    for s in texts:
        for ch in s:
            if ord(ch) not in cmap:
                missing.append(ch)
    assert not missing, f"SmileySans font missing glyphs: {sorted(set(missing))}"


def font(size, bold=True):
    # 统一使用 OFL 得意黑完整 TTF（NotoSansSC-Regular.otf 为项目子集字体含缺字风险）
    return ImageFont.truetype(FONT_BOLD, size)


def draw_fit_center(draw, box, text, max_size, min_size, fill):
    x0, y0, x1, y1 = box
    bw = (x1 - x0) - 4
    bh = (y1 - y0) - 4
    chosen = None
    for sz in range(max_size, min_size - 1, -1):
        fnt = font(sz, True)
        bb = draw.textbbox((0, 0), text, font=fnt)
        tw, th = bb[2] - bb[0], bb[3] - bb[1]
        if tw <= bw and th <= bh:
            chosen = (fnt, bb, tw, th)
            break
    if chosen is None:
        fnt = font(min_size, True)
        bb = draw.textbbox((0, 0), text, font=fnt)
        tw, th = bb[2] - bb[0], bb[3] - bb[1]
        chosen = (fnt, bb, tw, th)
    fnt, bb, tw, th = chosen
    tx = x0 + (x1 - x0 - tw) * 0.5 - bb[0]
    ty = y0 + (y1 - y0 - th) * 0.5 - bb[1]
    draw.text((tx, ty), text, font=fnt, fill=fill)


# 32 种新增城中村竖式灯箱词条：(文字 2~5 字, 辅文短标签, 底色RGB, 字色RGB, 边框RGB, 风格)
EXT32 = [
    ("隆江猪脚饭", "十五年卤味", (176, 24, 18), (255, 238, 170), (255, 205, 80), "redgold"),
    ("潮汕砂锅粥", "虾蟹现煲", (18, 38, 66), (255, 248, 228), (80, 160, 230), "blue"),
    ("广式凉茶", "癍痧三块钱", (24, 88, 46), (246, 236, 196), (220, 196, 110), "green"),
    ("潮汕夜豆浆", "深夜热豆浆", (232, 214, 168), (36, 30, 24), (130, 90, 40), "cream"),
    ("糖水铺", "杨枝甘露", (198, 52, 92), (255, 244, 232), (255, 180, 200), "pink"),
    ("潮汕粿条", "牛骨清汤", (36, 42, 50), (255, 214, 110), (220, 160, 60), "darkgold"),
    ("化州糖水", "香芋西米", (236, 228, 204), (168, 34, 28), (180, 60, 40), "cream"),
    ("牛杂煲", "老广炭炉", (48, 26, 18), (255, 198, 92), (190, 120, 50), "wood"),
    ("手打柠檬茶", "爆打香水柠", (192, 226, 66), (28, 48, 20), (110, 160, 30), "lime"),
    ("24小时士多", "烟酒饮料", (26, 92, 168), (255, 255, 255), (150, 210, 255), "blue"),
    ("深井烧鹅", "脆皮例牌", (146, 30, 22), (255, 224, 140), (250, 190, 70), "redgold"),
    ("客家腌面", "三及第汤", (236, 186, 62), (78, 20, 14), (130, 40, 20), "yellow"),
    ("湛江生蚝", "蒜蓉炭烤", (22, 34, 44), (110, 232, 190), (70, 180, 150), "neon"),
    ("茂名香油鸡", "白切老字号", (172, 38, 24), (255, 244, 220), (255, 210, 130), "redgold"),
    ("现炒板栗", "糖炒热栗", (96, 52, 26), (255, 232, 180), (210, 150, 80), "wood"),
    ("猪肉丸粉", "手打生丸", (232, 236, 240), (28, 66, 126), (40, 90, 160), "cream"),
    ("柳州螺蛳粉", "加鸭脚加辣", (196, 42, 24), (255, 238, 180), (255, 210, 110), "redgold"),
    ("重庆小面", "豌杂麻辣", (182, 26, 20), (255, 246, 210), (255, 180, 60), "redgold"),
    ("陕西肉夹馍", "凉皮冰峰", (232, 216, 182), (120, 28, 18), (160, 60, 30), "cream"),
    ("老上海馄饨", "荠菜大馄饨", (24, 72, 120), (245, 248, 255), (120, 190, 255), "blue"),
    ("东北饺子馆", "手工现包", (164, 28, 22), (255, 240, 210), (250, 200, 100), "redgold"),
    ("湘赣木桶饭", "现炒盖码", (214, 168, 64), (74, 22, 16), (120, 50, 24), "yellow"),
    ("湖南攸县粉", "杀猪粉", (34, 76, 56), (236, 246, 220), (140, 200, 130), "green"),
    ("顺德双皮奶", "水牛奶制", (244, 240, 232), (110, 38, 28), (180, 100, 80), "cream"),
    ("普宁豆干", "炸豆干配韭菜", (236, 214, 160), (160, 32, 22), (170, 70, 30), "yellow"),
    ("汕尾菜茶", "传统小吃", (28, 96, 82), (238, 250, 240), (130, 210, 190), "green"),
    ("澳门猪扒包", "菠萝油奶茶", (222, 154, 44), (80, 30, 18), (150, 80, 20), "yellow"),
    ("港式菠萝油", "丝袜奶茶", (28, 120, 88), (255, 246, 210), (220, 190, 100), "green"),
    ("公厕往前50米", "文明如厕", (28, 82, 152), (255, 255, 255), (180, 220, 255), "blue"),
    ("电动车换电", "新国标电池", (36, 156, 92), (255, 255, 255), (180, 255, 210), "green"),
    ("丰巢快递柜", "24小时取件", (236, 168, 28), (40, 30, 16), (110, 80, 20), "yellow"),
    ("城中村剪发", "快剪十五元", (44, 52, 62), (240, 240, 240), (160, 170, 180), "darkgold"),
]

PLATES_32 = [
    "白石洲东四坊47栋", "白石洲西二坊112号", "白石洲塘头一坊9号", "新洲祠堂村8巷3号",
    "上下沙椰树村26栋", "车公庙泰然工贸201栋", "石厦北二街5号102", "沙嘴一坊64栋103",
    "大冲新城花园2栋", "岗厦村东四坊15号", "梅林新村26栋1单元", "下梅林河背村41号",
    "景田北七街3号铺", "八卦岭宿舍区12栋", "园岭新村88栋104", "南油生活区A区7栋",
    "桂庙新村32号", "白石洲东三坊91号", "西丽新围村16栋", "水围村七街12栋",
    "皇岗新村二期18号", "沙尾东村14巷5号", "上沙东村九巷2号", "布尾村24号101",
    "景乐新村南区9栋", "清湖老村二巷11号", "大浪劳动者广场东", "固戍海滨新村3巷",
    "坪洲径贝新村22号", "翻身47区怡景北", "西乡盐田新一村6号", "白石洲沙河街42号",
]

BANNERS_32 = [
    ("本栋楼房 房东直租", (176, 34, 28), (255, 246, 224)),
    ("电动车禁止入楼入户", (208, 48, 28), (255, 255, 240)),
    ("飞线充电 危险隐患", (232, 192, 48), (36, 24, 12)),
    ("隆江猪脚饭 十五元", (188, 38, 26), (255, 234, 170)),
    ("旺铺招租 电话138", (232, 222, 194), (188, 32, 24)),
    ("文明停车 请勿占道", (32, 96, 168), (255, 255, 255)),
    ("老地方大排档", (38, 30, 26), (250, 214, 120)),
    ("汤粉炒粉 现点现炒", (168, 28, 22), (255, 240, 210)),
    ("清仓特价 十元三件", (224, 60, 30), (255, 248, 220)),
    ("前方施工 请慢行", (232, 178, 28), (40, 28, 12)),
    ("摩托车电动车维修", (28, 88, 150), (255, 255, 255)),
    ("收废品 旧家电空调", (236, 228, 200), (40, 40, 36)),
    ("凉茶三块钱一杯", (26, 92, 50), (246, 238, 200)),
    ("禁止高空抛物", (196, 42, 28), (255, 248, 236)),
    ("本店支持扫码换电", (30, 138, 88), (255, 255, 255)),
    ("潮汕汤粉王", (198, 46, 28), (255, 238, 180)),
    ("深漂之家 公寓出租", (230, 218, 188), (150, 34, 24)),
    ("厨房重地 闲人免进", (48, 46, 44), (246, 240, 226)),
    ("牛皮癣广告举报电话", (234, 226, 204), (44, 70, 130)),
    ("今日特价 例汤免费", (186, 36, 28), (255, 234, 170)),
    ("请看管好随身物品", (36, 92, 152), (255, 255, 255)),
    ("巷内慢行 小心孩童", (232, 184, 40), (40, 28, 14)),
    ("手工包子 现磨豆浆", (228, 204, 150), (128, 30, 20)),
    ("夜市烧烤 营业至三点", (36, 34, 40), (255, 190, 90)),
    ("垃圾分类 定时投放", (38, 124, 76), (255, 255, 255)),
    ("菜鸟驿站 取件请排队", (236, 150, 30), (40, 28, 14)),
    ("剪发十五元不办卡", (44, 56, 70), (246, 246, 246)),
    ("温馨提示 小心地滑", (232, 196, 52), (36, 26, 12)),
    ("房东直租 免中介费", (178, 32, 26), (255, 244, 224)),
    ("潮汕生腌 配白粥", (28, 64, 108), (240, 246, 255)),
    ("充电柜已满请稍候", (40, 144, 92), (255, 255, 255)),
    ("愿你平安到家", (186, 42, 34), (255, 236, 180)),
]


def draw_noise_grain(img, strength=5):
    # 轻微纸纹/金属灯箱明暗颗粒感（确定性伪随机，可复现）
    import random
    rnd = random.Random(20261225)
    w, h = img.size
    px = img.load()
    for y in range(0, h, 2):
        for x in range(0, w, 2):
            d = rnd.randint(-strength, strength)
            r, g, b = px[x, y][:3]
            px[x, y] = (max(0, min(255, r + d)), max(0, min(255, g + d)), max(0, min(255, b + d)))
    return img


def draw_center(draw, box, text, fnt, fill):
    x0, y0, x1, y1 = box
    bb = draw.textbbox((0, 0), text, font=fnt)
    tw, th = bb[2] - bb[0], bb[3] - bb[1]
    tx = x0 + (x1 - x0 - tw) * 0.5 - bb[0]
    ty = y0 + (y1 - y0 - th) * 0.5 - bb[1]
    draw.text((tx, ty), text, font=fnt, fill=fill)


def make_vertical_atlas():
    W, H = 4096, 512
    img = Image.new('RGB', (W, H), (20, 22, 26))
    draw = ImageDraw.Draw(img)
    for i, (txt, sub, bg, fg, border, style) in enumerate(EXT32):
        ox = i * 128
        # 灯箱外框金属铝壳与发光内芯
        draw.rectangle([ox, 0, ox + 127, H - 1], fill=(38, 40, 44))
        draw.rectangle([ox + 6, 6, ox + 121, H - 7], fill=bg)
        draw.rectangle([ox + 11, 11, ox + 116, H - 12], outline=border, width=3)
        # 竖式侧挂灯箱顶部吊环/角码细节
        draw.rectangle([ox + 46, 0, ox + 82, 5], fill=(120, 124, 130))

        # 竖排 3~5 字（>4 字的合理拆分字号，保证 512 高度内竖排舒适放下）
        chars = list(txt)
        n = len(chars)
        avail_top, avail_bot = 44, 398
        cell_h = (avail_bot - avail_top) / n
        fsz = min(82, int(cell_h * 0.94), int(96 * (3.6 / max(3.6, n)) + 6))
        fnt = font(fsz, True)
        for k, ch in enumerate(chars):
            cy0 = avail_top + k * cell_h
            cy1 = cy0 + cell_h
            # 霓虹风格加一层柔光阴影模拟自发光灯箱
            if style == 'neon':
                draw_center(draw, (ox + 6, cy0 + 2, ox + 122, cy1 + 2), ch, fnt, (12, 50, 40))
            draw_center(draw, (ox + 6, cy0, ox + 122, cy1), ch, fnt, fg)

        # 底部辅文小招牌：自适应字号收缩在框内居中，绝不裁字不缺字
        sub_col = fg if style != 'neon' else border
        sub_chars = list(sub)
        if len(sub_chars) <= 4:
            draw_fit_center(draw, (ox + 14, 404, ox + 114, 480), sub, 26, 16, sub_col)
        elif len(sub_chars) <= 5:
            # 4~5 字单行稍小字号，一行排下更自然
            draw_fit_center(draw, (ox + 13, 418, ox + 115, 470), sub, 23, 15, sub_col)
        else:
            mid = (len(sub_chars) + 1) // 2
            s1, s2 = ''.join(sub_chars[:mid]), ''.join(sub_chars[mid:])
            draw_fit_center(draw, (ox + 14, 404, ox + 114, 442), s1, 21, 15, sub_col)
            draw_fit_center(draw, (ox + 14, 442, ox + 114, 482), s2, 21, 15, sub_col)

    draw_noise_grain(img, 4)
    out = os.path.join(REPO, 'game', 'Assets', 'Resources', 'City', 'city_shopfronts_ext32.png')
    img.save(out, 'PNG', optimize=True)
    return out


def make_plate_banner_atlas():
    W, H = 2048, 1024
    img = Image.new('RGB', (W, H), (60, 62, 66))
    draw = ImageDraw.Draw(img)

    # 前 32 格门牌（row 0..3，每行 8 格；蓝底白字反光门牌）
    for i, txt in enumerate(PLATES_32):
        r, c = i // 8, i % 8
        ox, oy = c * 256, r * 128
        draw.rectangle([ox, oy, ox + 255, oy + 127], fill=(20, 72, 146))
        draw.rectangle([ox + 5, oy + 5, ox + 250, oy + 122], outline=(236, 244, 255), width=3)
        # 顶部二维码小方块占位纹理 + 右上小字「粤B」
        draw.rectangle([ox + 14, oy + 14, ox + 38, oy + 38], outline=(230, 240, 255), width=2)
        draw.rectangle([ox + 19, oy + 19, ox + 26, oy + 26], fill=(230, 240, 255))
        draw.rectangle([ox + 28, oy + 28, ox + 34, oy + 34], fill=(230, 240, 255))
        draw_fit_center(draw, (ox + 210, oy + 10, ox + 242, oy + 36), "深", 18, 14, (230, 240, 255))
        # 门牌主文（4~8 字自适应字号）
        fsize = 30 if len(txt) <= 8 else 26
        draw_fit_center(draw, (ox + 20, oy + 36, ox + 236, oy + 92), txt, 31, 20, (250, 252, 255))
        # 底部门牌小字「粤海街道 / 城中村管理」按奇偶换真实街道名
        street = ["沙河街道", "粤海街道", "南头街道", "福田街道", "香蜜湖街道", "沙头街道"][i % 6]
        draw_fit_center(draw, (ox + 20, oy + 95, ox + 236, oy + 119), street, 17, 13, (210, 228, 250))

    # 后 32 格市井横幅（row 4..7）
    for j, (txt, bg, fg) in enumerate(BANNERS_32):
        i = 32 + j
        r, c = i // 8, i % 8
        ox, oy = c * 256, r * 128
        draw.rectangle([ox, oy, ox + 255, oy + 127], fill=(86, 70, 56))
        # 横幅布料褶皱与缝边
        draw.rectangle([ox + 4, oy + 22, ox + 251, oy + 106], fill=bg)
        draw.line([(ox + 4, oy + 27), (ox + 251, oy + 27)], fill=tuple(max(0, int(v * 0.82)) for v in bg), width=2)
        draw.line([(ox + 4, oy + 101), (ox + 251, oy + 101)], fill=tuple(min(255, int(v * 1.12)) for v in bg), width=2)
        # 左右系绳孔
        draw.ellipse([ox + 10, oy + 58, ox + 20, oy + 68], fill=(50, 44, 38))
        draw.ellipse([ox + 235, oy + 58, ox + 245, oy + 68], fill=(50, 44, 38))
        fsize = 29 if len(txt) <= 8 else 25
        draw_fit_center(draw, (ox + 26, oy + 32, ox + 230, oy + 96), txt, 30, 18, fg)

    draw_noise_grain(img, 5)
    out = os.path.join(REPO, 'game', 'Assets', 'Resources', 'City', 'city_plates_banners.png')
    img.save(out, 'PNG', optimize=True)
    return out


def main():
    all_texts = list(PLATES_32) + [s[1] for s in EXT32] + [e[0] for e in EXT32] + [b[0] for b in BANNERS_32]
    all_texts += ["深"] + ["沙河街道", "粤海街道", "南头街道", "福田街道", "香蜜湖街道", "沙头街道"]
    assert_chars_supported(all_texts)
    print("cmap check OK for all characters, total strings=", len(all_texts))
    p1 = make_vertical_atlas()
    p2 = make_plate_banner_atlas()
    idx = {
        'atlasExt32': {'file': 'Resources/City/city_shopfronts_ext32.png', 'columns': 32, 'cell': [128, 512], 'entries': [e[0] for e in EXT32]},
        'platesBanners': {'file': 'Resources/City/city_plates_banners.png', 'grid': [8, 8], 'cell': [256, 128], 'plates32': PLATES_32, 'banners32': [b[0] for b in BANNERS_32]},
    }
    ip = os.path.join(os.path.dirname(__file__), 'city_shopfronts_ext_index.json')
    with open(ip, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(idx, f, ensure_ascii=False, indent=2)
        f.write('\n')
    for p in (p1, p2):
        print('generated', p, os.path.getsize(p), 'bytes')
    print('index', ip)


if __name__ == '__main__':
    main()
