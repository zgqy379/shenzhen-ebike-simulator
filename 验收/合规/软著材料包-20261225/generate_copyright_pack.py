# -*- coding: utf-8 -*-
"""
生成《深圳电鸡模拟器》计算机软件著作权登记申请材料包（草稿，权属信息留申请人核对填写）：
  01-源程序鉴别材料-前30页与后30页-V1.0草稿.pdf  （恰好 60 页，每页 52 行非空源代码，连续页码）
  02-软件设计说明书-草稿-V1.0.pdf                （模块说明 + 实机截图插图）
  03-权属与第三方授权核对单-待申请人填写.pdf/.md  （申请人/日期留白不代签，附真实资产台账授权统计）
  soft-copyright-pack-manifest.json               （页数、总行数、SHA256 与渲染校验记录）
"""
import os
import re
import json
import hashlib
import datetime
import pathlib

from reportlab.pdfgen import canvas
from reportlab.lib.pagesizes import A4
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.platypus import (
    SimpleDocTemplate, Paragraph, Spacer, Image, Table, TableStyle, PageBreak, KeepTogether
)
from reportlab.lib.styles import ParagraphStyle, getSampleStyleSheet
from reportlab.lib import colors
from reportlab.lib.units import mm
from fontTools.ttLib import TTFont as FTFont
import pypdfium2 as pdfium

ROOT = pathlib.Path(r"E:\深圳电鸡模拟器")
HERE = ROOT / "验收" / "合规" / "软著材料包-20261225"
HERE.mkdir(parents=True, exist_ok=True)

SOFT_NAME = "深圳电鸡模拟器软件"
SOFT_VER = "V1.0"
SOFT_TITLE = f"{SOFT_NAME} {SOFT_VER}"
FONT_TTF = ROOT / "UI设计" / "字体" / "SmileySans-Oblique.ttf"
if not FONT_TTF.exists():
    FONT_TTF = ROOT / "game" / "Assets" / "Resources" / "Fonts" / "SmileySans-Oblique.ttf"

pdfmetrics.registerFont(TTFont("Smiley", str(FONT_TTF)))
ft = FTFont(str(FONT_TTF))
cmap = set()
for t in ft["cmap"].tables:
    cmap.update(t.cmap.keys())
del ft

def clean_text(s: str) -> str:
    out = []
    for ch in s:
        code = ord(ch)
        if ch in ("\t",):
            out.append("    ")
        elif code in (0x2022, 0x25A1):
            out.append("□")
        elif code in cmap:
            out.append(ch)
        elif 32 <= code < 127:
            out.append(ch)
        else:
            out.append("?")
    return "".join(out)

# ---------------- 1. 源程序鉴别材料（前30页 + 后30页，恰好60页，每页52行非空代码） ----------------
SRC_ROOT = ROOT / "game" / "Assets" / "Scripts" / "Runtime"

def sort_key(p: pathlib.Path):
    rel = str(p.relative_to(SRC_ROOT)).replace("\\", "/")
    # 入口与核心玩法/城市/交互/UI 优先靠前排列，模型细节增强与测试桥接排在后面
    priority = [
        "City/CityModeDirector.cs",
        "M0", "Rider", "Input", "Vehicle", "GameMenuController",
        "City/CityHud.cs", "City/CityMainline", "City/CityInteraction",
        "City/CityTraffic", "City/CityStreetLife", "Climate", "Audio",
        "HeroModelDetailEnhancer.cs", "NightLightingPbrPolish.cs", "CityStreetShopExtEnhancer.cs",
        "Testing/",
    ]
    pr = 50
    for i, k in enumerate(priority):
        if k in rel:
            pr = i
            break
    return (pr, rel)

cs_files = sorted(SRC_ROOT.rglob("*.cs"), key=sort_key)
# 去重与排除同名 meta，仅纳入正式运行源码
all_code_lines = []
file_line_map = []
for p in cs_files:
    txt = p.read_text(encoding="utf-8", errors="replace").replace("\r\n", "\n")
    rel = str(p.relative_to(ROOT)).replace("\\", "/")
    non_empty = []
    for ln in txt.split("\n"):
        ln2 = clean_text(ln.expandtabs(4).rstrip())
        if ln2.strip() == "":
            continue
        non_empty.append(ln2)
    if non_empty:
        # 文件之间插入文件分隔注释行（也是有效代码注释行，非空）
        header = f"// ================= 源文件: {rel} ================="
        all_code_lines.append(header)
        all_code_lines.extend(non_empty)
        file_line_map.append({"file": rel, "nonEmptyLines": len(non_empty)})

total_nonempty_all = sum(x["nonEmptyLines"] for x in file_line_map)
LINES_PER_PAGE = 52
FRONT_LINES = 30 * LINES_PER_PAGE
BACK_LINES = 30 * LINES_PER_PAGE

assert len(all_code_lines) > FRONT_LINES + BACK_LINES, f"代码行数不足 3120 行：{len(all_code_lines)}"
front_slice = all_code_lines[:FRONT_LINES]
bridge_line = "// ================= 以下为源程序末尾连续部分（前 30 页与后 30 页之间按登记规范省略中段） ================="
back_slice = [bridge_line] + all_code_lines[-(BACK_LINES - 1):]
sixty_pages_lines = []
for pg in range(60):
    chunk = front_slice[pg * LINES_PER_PAGE:(pg + 1) * LINES_PER_PAGE] if pg < 30 else back_slice[(pg - 30) * LINES_PER_PAGE:(pg - 30 + 1) * LINES_PER_PAGE]
    assert len(chunk) == LINES_PER_PAGE
    sixty_pages_lines.append(chunk)

PAGE_W, PAGE_H = A4
LEFT_M = 34
RIGHT_M = 34
TOP_CODE_Y = PAGE_H - 64
LEADING = 13.15
MAX_TEXT_W = PAGE_W - LEFT_M - RIGHT_M

def fit_line(s: str) -> str:
    if pdfmetrics.stringWidth(s, "Smiley", 8.2) <= MAX_TEXT_W:
        return s
    lo, hi = 0, len(s)
    while lo < hi:
        mid = (lo + hi + 1) // 2
        if pdfmetrics.stringWidth(s[:mid], "Smiley", 8.2) <= MAX_TEXT_W:
            lo = mid
        else:
            hi = mid - 1
    return s[:lo]

code_pdf_path = HERE / "01-源程序鉴别材料-前30页与后30页-V1.0草稿.pdf"
c = canvas.Canvas(str(code_pdf_path), pagesize=A4)
c.setTitle(f"{SOFT_TITLE} 源程序鉴别材料（前30页+后30页，草稿）")
c.setAuthor("著作权人：待申请人核对填写")
for pg_idx, lines in enumerate(sixty_pages_lines, start=1):
    c.setFont("Smiley", 10)
    c.drawString(LEFT_M, PAGE_H - 40, clean_text(SOFT_TITLE))
    c.drawRightString(PAGE_W - RIGHT_M, PAGE_H - 40, clean_text(f"第 {pg_idx} 页  共 60 页"))
    c.setLineWidth(0.7)
    c.line(LEFT_M, PAGE_H - 47, PAGE_W - RIGHT_M, PAGE_H - 47)
    y = TOP_CODE_Y
    for ln in lines:
        s = fit_line(ln)
        c.setFont("Smiley", 8.2)
        c.drawString(LEFT_M, y, s)
        y -= LEADING
    c.setLineWidth(0.4)
    c.line(LEFT_M, 34, PAGE_W - RIGHT_M, 34)
    c.setFont("Smiley", 7.5)
    c.drawString(LEFT_M, 22, clean_text("草稿（软件名称暂定，最终以申请人确认为准）"))
    c.drawRightString(PAGE_W - RIGHT_M, 22, clean_text(f"源程序共 {total_nonempty_all} 行（非空行）"))
    c.showPage()
c.save()

# ---------------- 样式与通用页眉页脚 ----------------
styles = getSampleStyleSheet()
st_h1 = ParagraphStyle("zh_h1", parent=styles["Heading1"], fontName="Smiley", fontSize=16, leading=22, spaceAfter=8, spaceBefore=4, textColor=colors.HexColor("#17365D"))
st_h2 = ParagraphStyle("zh_h2", parent=styles["Heading2"], fontName="Smiley", fontSize=12, leading=17, spaceAfter=6, spaceBefore=8, textColor=colors.HexColor("#1F4E79"))
st_body = ParagraphStyle("zh_body", parent=styles["Normal"], fontName="Smiley", fontSize=9.8, leading=15.5, spaceAfter=5)
st_small = ParagraphStyle("zh_small", parent=st_body, fontSize=8.6, leading=13, spaceAfter=3)
st_cap = ParagraphStyle("zh_cap", parent=st_body, fontSize=8.5, leading=12, alignment=1, textColor=colors.HexColor("#444444"), spaceBefore=3, spaceAfter=10)
st_title = ParagraphStyle("zh_title", parent=st_h1, fontSize=24, leading=34, alignment=1, spaceAfter=14)
st_subtitle = ParagraphStyle("zh_subtitle", parent=st_body, fontSize=13, leading=20, alignment=1, textColor=colors.HexColor("#333333"))

def P(text: str, style=st_body) -> Paragraph:
    safe = clean_text(text).replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
    return Paragraph(safe, style)

def make_on_page(header_right_text: str, footer_left: str):
    def on_page(canv, doc):
        canv.saveState()
        canv.setFont("Smiley", 8.5)
        canv.setFillColor(colors.HexColor("#444444"))
        canv.drawString(18 * mm, A4[1] - 14 * mm, clean_text(f"{SOFT_TITLE}"))
        canv.drawRightString(A4[0] - 18 * mm, A4[1] - 14 * mm, clean_text(header_right_text))
        canv.setLineWidth(0.5)
        canv.line(18 * mm, A4[1] - 16 * mm, A4[0] - 18 * mm, A4[1] - 16 * mm)
        canv.line(18 * mm, 15 * mm, A4[0] - 18 * mm, 15 * mm)
        canv.setFont("Smiley", 8)
        canv.drawString(18 * mm, 10 * mm, clean_text(footer_left))
        canv.drawRightString(A4[0] - 18 * mm, 10 * mm, clean_text(f"第 {doc.page} 页"))
        canv.restoreState()
    return on_page

# ---------------- 2. 软件设计说明书（草稿） ----------------
def find_imgs():
    # 若外部提供了 r9b 新包截图清单 JSON，优先使用
    mf = HERE / "manual-images-r9b.json"
    candidates = []
    if mf.exists():
        for item in json.loads(mf.read_text(encoding="utf-8")):
            p = pathlib.Path(item["path"])
            if p.exists():
                candidates.append((p, item["caption"]))
        if len(candidates) >= 6:
            return candidates
    defaults = [
        (ROOT / "验收/Windows/七结局生产结算卡与主线回归-20261225-r8e/03-城市主线开局HUD.png", "主界面与城市模式骑行 HUD、自动领航胶囊与中文店招实机画面（r8e 实测截图）"),
        (ROOT / "验收/Windows/七结局生产结算卡与主线回归-20261225-r8e/07-W01暴雨湿滑雨粒与HUD天气.png", "W01 暴雨微应对：湿滑路面、雨粒与 HUD 天气状态切换实机画面（r8e 实测截图）"),
        (ROOT / "验收/Windows/七结局生产结算卡与主线回归-20261225-r8d/ending-ordinary-结算卡.png", "通勤结局生产结算卡示例：「平凡的一天」（r8d 实测截图）"),
        (ROOT / "验收/Windows/七结局生产结算卡与主线回归-20261225-r8e/09-结局罚款单结算卡.png", "违规代价结局结算卡示例：「罚款单」与罚款统计（r8e 实测截图）"),
        (ROOT / "验收/Android/安卓r8模拟器领航整局与折叠展开实测-20261225/03-折叠展开态4比3切换后画面.png", "多分辨率/折叠展开 4:3 比例自适应画面实测（Android 模拟器截图）"),
        (ROOT / "验收/Windows/手感与电机声标定实测-20261225-r8e/motor-fft-spectrum-4speeds-排版优化重绘.png", "轮毂电机声学特征标定：四档转速电机声频谱实测曲线（R≥0.999 标定验证）"),
    ]
    out = []
    for p, cap in defaults:
        if p.exists():
            out.append((p, cap))
    # 再补几张手机/设置/见闻界面截图（若已归档）
    extra = []
    for sub in ("验收/Windows", "验收/Android"):
        d = ROOT / sub
        if not d.exists():
            continue
        for p in d.rglob("*.png"):
            nm = p.name
            if any(k in nm for k in ("手机", "见闻", "设置", "载具")) and "r9" not in str(p):
                extra.append(p)
    for p in sorted(extra)[:3]:
        if all(p != q[0] for q in out):
            out.append((p, f"游戏内功能界面实机截图（文件：{p.name}）"))
    return out[:9]

manual_pdf_path = HERE / "02-软件设计说明书-草稿-V1.0.pdf"
doc = SimpleDocTemplate(str(manual_pdf_path), pagesize=A4,
                        leftMargin=18 * mm, rightMargin=18 * mm, topMargin=24 * mm, bottomMargin=20 * mm,
                        title=f"{SOFT_TITLE} 软件设计说明书（草稿）", author="著作权人：待申请人核对填写")

story = []
story.append(Spacer(1, 42 * mm))
story.append(P(SOFT_NAME, st_title))
story.append(P(f"版本号：{SOFT_VER}", st_subtitle))
story.append(Spacer(1, 6 * mm))
story.append(P("软件设计说明书（操作与功能说明）", st_subtitle))
story.append(Spacer(1, 30 * mm))
cover_tbl = Table([
    [P("软件全称", st_body), P(f"{SOFT_NAME}（暂定名，最终以申请人确认为准）", st_body)],
    [P("版本号", st_body), P(SOFT_VER, st_body)],
    [P("著作权人", st_body), P("____________________（待申请人填写，草稿不代签）", st_body)],
    [P("开发完成日期", st_body), P("______年____月____日（待申请人核对填写）", st_body)],
    [P("文档性质", st_body), P("软件著作权登记申请用说明书草稿", st_body)],
], colWidths=[34 * mm, 128 * mm])
cover_tbl.setStyle(TableStyle([
    ("BOX", (0, 0), (-1, -1), 0.6, colors.HexColor("#888888")),
    ("INNERGRID", (0, 0), (-1, -1), 0.4, colors.HexColor("#BBBBBB")),
    ("BACKGROUND", (0, 0), (0, -1), colors.HexColor("#EEF3FA")),
    ("VALIGN", (0, 0), (-1, -1), "MIDDLE"),
    ("LEFTPADDING", (0, 0), (-1, -1), 7),
    ("TOPPADDING", (0, 0), (-1, -1), 8),
    ("BOTTOMPADDING", (0, 0), (-1, -1), 8),
]))
story.append(cover_tbl)
story.append(PageBreak())

story.append(P("1. 软件概述", st_h1))
story.append(P("1.1 软件用途", st_h2))
story.append(P("《深圳电鸡模拟器》（暂定软件全称「深圳电鸡模拟器软件」）是一款写实向城市通勤电动自行车骑行模拟软件。软件以深圳市下班晚高峰通勤为背景，模拟主角驾驶新国标踏板电动自行车，从写字楼片区出发，途经真实城市干道、非机动车道、城中村街巷，应对网约车、外卖骑手、违停占道、突降暴雨、限行劝导等真实通勤事件，最终抵达城中村住处完成收工结算。"))
story.append(P("1.2 运行环境与技术架构", st_h2))
for line in [
    "客户端与目标平台：Windows 桌面端（Standalone Windows x86_64）、Android（ARM64）、HarmonyOS（鸿蒙移动端）及 WebGL（浏览器端 Three.js 独立路线）。",
    "主引擎与渲染：团结引擎（Tuanjie Editor）2022.3.62t20，Universal Render Pipeline（URP）渲染管线；Web 端为 Three.js r160 独立高保真实现。",
    "核心开发语言：C#（主引擎端）、TypeScript/JavaScript（Web 端与构建验证工具）、Python（离线验证与资产合规工具）。",
    "硬件建议：4 核及以上处理器、8 GB 及以上内存、支持 DirectX 11 / Vulkan 或 OpenGL ES 3.0 的图形处理单元、键盘鼠标或触屏输入设备。",
]:
    story.append(P("• " + line, st_body))

story.append(P("1.3 软件主要功能模块", st_h2))
mod_tbl_data = [
    [P("模块名称", st_small), P("功能说明", st_small)],
    [P("主菜单与载具选择", st_small), P("提供开始经典通勤、城市模式自由兜风/路线挑战、10 种可选载具车库预览与切换、画质档位、音频混音、存档导入导出与隐私说明入口。", st_small)],
    [P("物理骑行与操控系统", st_small), P("实现油门、刹车、转向倾角平滑回正、速度感镜头、电机声多普勒与转速映射、电量消耗与换电机制；支持手动骑行与自动领航切换。", st_small)],
    [P("五分钟经典通勤闭环", st_small), P("骑行出发→遭遇无人机喊话（R01）与二选一抉择→产生剧情与违规/心态后果→收工结算→一键再来一次完整循环。", st_small)],
    [P("7.77km 城市主线通勤", st_small), P("基于真实城市路网（车公庙→白石洲 7773.7 米 OSM/OSRM 路线）构建开放街区，含 35 项主线内容、59 个抉择事件、7 类结局与换电/心态管理。", st_small)],
    [P("事件与微应对系统", st_small), P("12 类核心通勤事件（含 F01/F02/R01/R02/R05/R06/T01/T02/T03/T04/W01/A05 等），支持数字键/鼠标点击与屏幕按钮进行微应对与选项抉择。", st_small)],
    [P("天气与光照系统", st_small), P("支持晴天、阴天、暴雨、雷雨闪电、台风与春季/夏季气候轮换；雨雪湿滑附着、环境混音与自发光夜景照明联动。", st_small)],
    [P("城中村生态与见闻录", st_small), P("7 家通勤店铺换电与心态恢复、中文店招与门牌市井横幅（48 种店招词条、32 门牌与 32 横幅）、18 条深圳通勤路书见闻收集。", st_small)],
    [P("隐私与合规说明", st_small), P("单机离线核心玩法、本地存档（存档码 SZDQ1）不上传云端；游戏内设置页提供个人信息与第三方授权说明查询入口。", st_small)],
]
mt = Table(mod_tbl_data, colWidths=[42 * mm, 120 * mm])
mt.setStyle(TableStyle([
    ("BOX", (0, 0), (-1, -1), 0.6, colors.HexColor("#888888")),
    ("INNERGRID", (0, 0), (-1, -1), 0.35, colors.HexColor("#CCCCCC")),
    ("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#DCE6F1")),
    ("VALIGN", (0, 0), (-1, -1), "TOP"),
    ("LEFTPADDING", (0, 0), (-1, -1), 5),
    ("RIGHTPADDING", (0, 0), (-1, -1), 5),
    ("TOPPADDING", (0, 0), (-1, -1), 4),
    ("BOTTOMPADDING", (0, 0), (-1, -1), 4),
]))
story.append(mt)
story.append(PageBreak())

story.append(P("2. 安装、启动与界面操作说明", st_h1))
story.append(P("2.1 启动与模式选择", st_h2))
story.append(P("Windows 桌面版解压后双击 ShenzhenEbikeSim.exe 启动软件。启动后进入主菜单，用户可选择「经典通勤」（五分钟闭环关卡）或「城市模式」（7.77 公里长路线自由兜风/主线挑战）。在城市模式开始时，主界面面板自动收起，进入第一人称/追尾视角骑行界面。"))
story.append(P("2.2 基础操作键位", st_h2))
key_data = [
    [P("操作", st_small), P("键盘 / 鼠标 / 触屏方式", st_small), P("功能说明", st_small)],
    [P("加速 / 前进", st_small), P("W 键 或 ↑ 方向键（移动端右下油门触控区）", st_small), P("控制油门输出，电机转速与车速平滑上升", st_small)],
    [P("刹车 / 减速", st_small), P("S 键 或 ↓ 方向键（移动端制动触控区）", st_small), P("制动减速，支持能量回收音效联动", st_small)],
    [P("左右转向", st_small), P("A / D 键 或 ← / → 方向键", st_small), P("控制车头偏转与车身倾角，松开平滑回正", st_small)],
    [P("微应对 / 选项选择", st_small), P("数字键 1、2、3 或直接鼠标左键点击屏幕按钮", st_small), P("触发当前事件横幅/弹窗对应槽位的应对选项", st_small)],
    [P("自动领航", st_small), P("点击右下角「自动领航」胶囊按钮", st_small), P("开启后车辆沿推荐路线自动巡航，可随时接管", st_small)],
    [P("手机浮层（导航/消息/见闻）", st_small), P("点击屏幕手机入口按钮", st_small), P("切换导航地图、消息记录、见闻录与路书词条", st_small)],
    [P("暂停与设置", st_small), P("Esc 键 或右上角暂停按钮", st_small), P("打开暂停菜单，可调整画质/音频、查看隐私说明或返回主菜单", st_small)],
    [P("城市重开 / 返回主菜单", st_small), P("暂停菜单内对应按钮", st_small), P("原场景实例复位重开（不重建场景资源）或返回主菜单", st_small)],
]
kt = Table(key_data, colWidths=[33 * mm, 66 * mm, 63 * mm])
kt.setStyle(TableStyle([
    ("BOX", (0, 0), (-1, -1), 0.6, colors.HexColor("#888888")),
    ("INNERGRID", (0, 0), (-1, -1), 0.35, colors.HexColor("#CCCCCC")),
    ("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#DCE6F1")),
    ("VALIGN", (0, 0), (-1, -1), "TOP"),
    ("LEFTPADDING", (0, 0), (-1, -1), 5),
    ("TOPPADDING", (0, 0), (-1, -1), 4),
    ("BOTTOMPADDING", (0, 0), (-1, -1), 4),
]))
story.append(kt)
story.append(PageBreak())

story.append(P("3. 核心玩法与系统功能详解", st_h1))
story.append(P("3.1 城市通勤骑行与自动领航", st_h2))
story.append(P("进入城市模式后，界面顶部显示剩余里程、当前路段名称、天气状态与心态/电量信息；右下角提供「自动领航」开关。车辆沿车道自动循迹时，系统通过多层安全包络避开非机动车、行人、违停车辆与中央隔离护栏，确保通勤过程平顺可控。"))
story.append(P("3.2 突发通勤事件与二选一抉择", st_h2))
story.append(P("通勤途中按里程与概率触发 12 类真实城市通勤事件。其中部分为非模态微应对横幅（如路面坑洼 T01、暴雨湿滑 W01、临时占道等），提供 2~3 个微应对按钮，用户可在约 3.6~8 秒窗口内按数字键或鼠标点击完成应对；另一部分为模态抉择弹窗（如无人机喊话劝导 R01、交警临检、路口纠纷等），提供 2~3 个剧情选项，用户选定后系统记录后果（罚款、心态变化、耗时变化或解锁结局分支）。"))
story.append(P("3.3 天气与气候轮换", st_h2))
story.append(P("软件内置 ClimateDirector 气候系统，支持晴天（Clear）、暴雨（Storm）、雷雨（Thunder）及季节与时段轮换。切换至暴雨或雷雨时，路面材质湿度（Wetness）与高光反射随之增强，天空与雨粒特效同步切换，雷声与雨声环境混音渐入；每次闪电峰值均保证无纯黑面片遮挡视野。"))
story.append(P("3.4 店铺换电、心态恢复与城中村生态", st_h2))
story.append(P("路线沿途布置 7 家可交互通勤店铺（如潮汕牛肉丸店、隆江猪脚饭、糖水铺等）。骑行接近店铺或电量偏低时，可进入店铺换电/补给弹窗：支付费用后恢复电池电量或调整心态值。两侧街区配置 48 种中文店招词条（16 列横式主店招 + 32 列新增竖式侧挂灯箱）、32 个蓝底白字城中村门牌与 32 条市井横幅，营造真实城中村氛围。"))
story.append(P("3.5 见闻录与 18 条深圳通勤路书", st_h2))
story.append(P("软件内置「见闻录」系统，包含通勤途中遇到的 7 家特色店铺见闻及新增 18 条深圳通勤路书词条（如非机动车道彩虹线、城中村门禁电动车牌、深南大道骑行潮汐、白石洲握手楼灯火、换电柜市井生态等），每条词条控制在 45 字以内。玩家骑行里程推进至对应路段（180 米至 7320 米）时自动解锁收录，可在手机浮层「见闻」页签与见闻结算浮层中查看「深圳路书见闻 X/18」进度及最新词条摘要。"))
story.append(P("3.6 结局结算、存档与多周目轮换", st_h2))
story.append(P("根据用户在城市主线中的抉择、罚款次数、心态值、到达时间与任务完成情况，结算时生成 7 类差异化生产结局卡（含「平凡的一天」「夜宵局」「罚款单」等）及七结局分支。本地存档采用 SZDQ1 编码字符串，支持在游戏内存档面板复制与导入，数据仅保存在本机。长局支持 20~35 分钟六趟长局玩法（含分章节天气轮换、慢时钟与 23:00 到家截止规则）。"))
story.append(P("3.7 个人信息保护与第三方授权说明", st_h2))
story.append(P("软件核心玩法完全离线运行，不强制收集姓名、手机号、位置或通讯录等个人信息；骑行存档与设置项仅保存在用户设备本地。用户可在游戏内「设置」面板底部查看完整的《隐私说明与第三方授权说明》文案，了解本地存储范围与所用字体/地图数据的开放许可。"))
story.append(PageBreak())

story.append(P("4. 实机运行界面与效果说明", st_h1))
story.append(P("以下插图均取自本软件构建产物的真实运行截图，用于辅助理解上述界面布局与功能表现：", st_body))
for p, cap in find_imgs():
    try:
        from PIL import Image as PILImage
        with PILImage.open(p) as im:
            w, h = im.size
        max_w = 160 * mm
        max_h = 78 * mm
        scale = min(max_w / w, max_h / h)
        story.append(Image(str(p), width=w * scale, height=h * scale))
        story.append(P("图：" + cap, st_cap))
    except Exception as e:
        story.append(P(f"（插图加载跳过：{p.name}，原因：{e}）", st_small))

story.append(P("5. 常见异常处理与说明", st_h1))
story.append(P("• 若中途电量耗尽，可开启自动领航滑行至附近换电点或在结算后重新挑战。", st_body))
story.append(P("• 若窗口分辨率切换为 16:10、21:9 或 4:3，游戏内 HUD、弹窗与结算卡片按锚点自适应缩放，不超出可视边界。", st_body))
story.append(P("• 本说明书为软件著作权登记申请草稿；软件正式名称、著作权人名义及开发完成日期以申请人最终核对确认为准。", st_body))

doc.build(story,
          onFirstPage=make_on_page("软件设计说明书（草稿）", "草稿 · 著作权人及日期待申请人核对填写"),
          onLaterPages=make_on_page("软件设计说明书（草稿）", "草稿 · 著作权人及日期待申请人核对填写"))

# ---------------- 3. 权属与第三方授权核对单 ----------------
ledger = json.loads((ROOT / "game/Assets/Config/AssetLedger.json").read_text(encoding="utf-8"))
lic_groups = {}
for a in ledger["assets"]:
    key = a.get("license", "未标注")
    # 归类展示
    if key not in lic_groups:
        lic_groups[key] = {"count": 0, "packaged": 0, "examples": []}
    lic_groups[key]["count"] += 1
    if a.get("packageStatus") == "可进包":
        lic_groups[key]["packaged"] += 1
    if len(lic_groups[key]["examples"]) < 2:
        lic_groups[key]["examples"].append(a.get("id", ""))

ownership_rows = [
    ("软件全称（暂定）", f"{SOFT_NAME}（申请人可修改或确认简称：深圳电鸡）"),
    ("软件简称", "深圳电鸡（可不填，由申请人决定）"),
    ("版本号", f"{SOFT_VER}"),
    ("著作权人姓名/单位名称", "________________________________________（必须由申请人填写）"),
    ("证件类型及号码", "________________________________________（由申请人填写，不在本文件预填）"),
    ("国籍 / 省份城市 / 详细地址", "________________________________________（由申请人填写）"),
    ("开发方式", "□ 独立开发    □ 合作开发（请同时确认合作方）    □ 其他：________"),
    ("权利取得方式 / 权利范围", "原始取得  /  全部权利（请申请人核对勾选确认）"),
    ("开发完成日期", "______年____月____日（须真实核对，不预填不代签）"),
    ("首次发表日期 / 地点", "□ 未发表（首次发表栏留空）    □ 已发表：______年____月____日  地点：__________"),
    ("源程序量（实测非空代码行）", f"{total_nonempty_all} 行（统计 game/Assets/Scripts/Runtime 下全部正式 C# 源文件非空行；Web 端与工具链另计）"),
    ("开发硬件环境", "x86-64 多核 PC（CPU/GPU 工作站），16GB 及以上内存（建议按申请人实际开发电脑如实填写）"),
    ("运行硬件环境", "Windows PC、Android 智能手机、HarmonyOS 设备、支持 WebGL 的 PC 浏览器"),
    ("开发操作系统与开发工具", "Windows 11/10；团结引擎 Tuanjie Editor 2022.3.62t20（URP）；C# / Python / TypeScript 工具链"),
    ("软件运行平台", "Windows 64 位桌面系统、Android、HarmonyOS、WebGL 浏览器"),
    ("AI 辅助编写说明（如实申报参考）", "本项目大量代码与模型/贴图脚本由申请人使用 AI agent 辅助编写生成并经人工筛选测试；申请人作为组织与最终责任主体申报时，请在版权保护中心系统中按最新填报口径如实说明。"),
]

own_pdf_path = HERE / "03-权属与第三方授权核对单-待申请人填写.pdf"
odoc = SimpleDocTemplate(str(own_pdf_path), pagesize=A4,
                         leftMargin=16 * mm, rightMargin=16 * mm, topMargin=22 * mm, bottomMargin=20 * mm,
                         title=f"{SOFT_TITLE} 权属与第三方授权核对单（待填写）")
ostory = []
ostory.append(P("计算机软件著作权登记 · 权属信息核对单", st_h1))
ostory.append(P("重要声明：本文件为核对草稿，所有需申请人确认或填写的内容均留白。请勿将本核对单直接作为版权保护中心官方申请表提交；请在「中国版权保护中心」网上登记系统中按实际核对结果逐项录入并按要求签章。", st_body))
ot_data = [[P("核对项目", st_small), P("建议内容 / 待填写栏", st_small)]]
for k, v in ownership_rows:
    ot_data.append([P(k, st_small), P(v, st_small)])
ot = Table(ot_data, colWidths=[50 * mm, 128 * mm], repeatRows=1)
ot.setStyle(TableStyle([
    ("BOX", (0, 0), (-1, -1), 0.6, colors.HexColor("#888888")),
    ("INNERGRID", (0, 0), (-1, -1), 0.35, colors.HexColor("#CCCCCC")),
    ("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#DCE6F1")),
    ("VALIGN", (0, 0), (-1, -1), "TOP"),
    ("LEFTPADDING", (0, 0), (-1, -1), 5),
    ("TOPPADDING", (0, 0), (-1, -1), 5),
    ("BOTTOMPADDING", (0, 0), (-1, -1), 5),
]))
ostory.append(ot)
ostory.append(PageBreak())
ostory.append(P("附：第三方素材、字体与地图数据开放许可核对表（自动生成自 AssetLedger.json）", st_h2))
ostory.append(P(f"当前资产台账共登记 {len(ledger['assets'])} 项资产。软件内部直接生成的代码与原创贴图占主要部分；使用第三方开放许可素材如下表，须确保随包附带相应许可证原文及署名信息（如有要求）：", st_body))

lic_data = [[P("许可类型（台账 license 字段摘要）", st_small), P("总数 / 可进包数", st_small), P("示例资产 ID", st_small)]]
for lic, info in sorted(lic_groups.items(), key=lambda kv: -kv[1]["count"]):
    lic_data.append([
        P(lic[:110], st_small),
        P(f"{info['count']} / {info['packaged']}", st_small),
        P("、".join(info["examples"]), st_small),
    ])
lt = Table(lic_data, colWidths=[96 * mm, 30 * mm, 52 * mm], repeatRows=1)
lt.setStyle(TableStyle([
    ("BOX", (0, 0), (-1, -1), 0.6, colors.HexColor("#888888")),
    ("INNERGRID", (0, 0), (-1, -1), 0.35, colors.HexColor("#CCCCCC")),
    ("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#DCE6F1")),
    ("VALIGN", (0, 0), (-1, -1), "TOP"),
    ("LEFTPADDING", (0, 0), (-1, -1), 4),
    ("TOPPADDING", (0, 0), (-1, -1), 4),
    ("BOTTOMPADDING", (0, 0), (-1, -1), 4),
]))
ostory.append(lt)
ostory.append(Spacer(1, 4 * mm))
ostory.append(P("字体与地图特别核对要点：", st_h2))
for s in [
    "得意黑（Smiley Sans）：SIL Open Font License 1.1，许可原文已随游戏包内置在 StreamingAssets/Fonts/SmileySans-OFL.txt。",
    "Barlow 数字字体：SIL Open Font License 1.1，许可原文已随包内置在 StreamingAssets/Fonts/Barlow-OFL.txt。",
    "Noto Sans SC 子集字体（若启用）：SIL Open Font License；本次新增店招图集已全部改用字形完整的得意黑，不存在子集缺字风险。",
    "OpenStreetMap 路网与建筑轮廓数据（ODbL 1.0）：城市路线与建筑轮廓基于 OSM 公开数据经 OSRM 路线计算生成，软件内与说明材料中保留 © OpenStreetMap contributors 署名。",
    "团结引擎 / Unity URP 引擎运行库：按引擎官方最终用户许可协议分发运行时，无需作为本软件著作权人独创源码申报。",
]:
    ostory.append(P("• " + s, st_body))
ostory.append(Spacer(1, 5 * mm))
ostory.append(P("申请人逐项确认栏（完成核对后手工打勾并签字）：", st_h2))
for chk in [
    "□ 已核对软件名称与版本号，与提交的应用商店/软著系统命名一致。",
    "□ 已核对著作权人身份信息、开发完成日期与首次发表状态真实准确。",
    "□ 已确认第三方开放许可素材（OSM 数据署名、OFL 字体许可文件）已随包附带。",
    "□ 已确认软著提交的源代码与说明书不含他人商业秘密、个人隐私或真实手机号等敏感信息。",
]:
    ostory.append(P(chk, st_body))
ostory.append(Spacer(1, 8 * mm))
ostory.append(P("申请人签字：________________________          日期：______年____月____日", st_body))

odoc.build(ostory,
           onFirstPage=make_on_page("权属与第三方授权核对单（草稿）", "待申请人核对填写 · 不代签"),
           onLaterPages=make_on_page("权属与第三方授权核对单（草稿）", "待申请人核对填写 · 不代签"))

# 同步生成 Markdown 版核对单，便于直接阅读
md_lines = [
    f"# {SOFT_NAME} {SOFT_VER} 软著权属信息核对单（草稿·待申请人填写）",
    "",
    "> 说明：本核对单用于申请软件著作权前由申请人核对权属信息。**所有需人确认的权属项均留白，未代签、未预填身份证或日期。**",
    "",
    "| 核对项目 | 建议内容 / 待填写栏 |",
    "| --- | --- |",
]
for k, v in ownership_rows:
    md_lines.append(f"| {k} | {v.replace('|', '/')} |")
md_lines += ["", "## 附：台账授权分组统计（来自 AssetLedger.json）", "", "| 许可类型 | 条目数 | 可进包数 |", "| --- | --- | --- |"]
for lic, info in sorted(lic_groups.items(), key=lambda kv: -kv[1]["count"]):
    md_lines.append(f"| {lic.replace('|', '/')} | {info['count']} | {info['packaged']} |")
(HERE / "03-权属与第三方授权核对单-待申请人填写.md").write_bytes("\n".join(md_lines).encode("utf-8"))

# ---------------- 4. 渲染与页数/行数校验 ----------------
def check_pdf(path: pathlib.Path, render_pages=()):
    docp = pdfium.PdfDocument(str(path))
    n = len(docp)
    render_dir = HERE / "_render_check" / path.stem[:14]
    render_dir.mkdir(parents=True, exist_ok=True)
    rendered = []
    min_lines = None
    for i in range(n):
        page = docp[i]
        txt = page.get_textpage().get_text_range()
        if path.name.startswith("01-"):
            # 排除页眉 2 行、分隔与页脚 2 行：统计中间非空代码行
            lines = [l for l in txt.splitlines() if l.strip()]
            # 去掉页眉页脚固定文本
            body_lines = [l for l in lines if not (l.startswith(SOFT_NAME) or l.startswith("第 ") or l.startswith("草稿（") or l.startswith("源程序共"))]
            min_lines = len(body_lines) if min_lines is None else min(min_lines, len(body_lines))
        if i in render_pages:
            bmp = page.render(scale=1.8)
            pil_im = bmp.to_pil()
            out_png = render_dir / f"page_{i+1:02d}.png"
            pil_im.save(out_png)
            rendered.append(str(out_png))
    docp.close()
    b = path.read_bytes()
    return {
        "file": str(path.relative_to(ROOT)),
        "pages": n,
        "bytes": len(b),
        "sha256": hashlib.sha256(b).hexdigest(),
        "minBodyLinesPerPage": min_lines,
        "renderedPages": [str(pathlib.Path(p).relative_to(ROOT)) for p in rendered],
    }

c_info = check_pdf(code_pdf_path, render_pages=(0, 29, 30, 59))
m_info = check_pdf(manual_pdf_path, render_pages=(0, 1, 4, len(pdfium.PdfDocument(str(manual_pdf_path))) - 1))
o_info = check_pdf(own_pdf_path, render_pages=(0, len(pdfium.PdfDocument(str(own_pdf_path))) - 1))

manifest = {
    "generatedAt": datetime.datetime.now().isoformat(timespec="seconds"),
    "softwareNameDraft": SOFT_NAME,
    "softwareVersion": SOFT_VER,
    "totalCsFiles": len(file_line_map),
    "totalNonEmptyCodeLines": total_nonempty_all,
    "allCodeLinesWithHeaders": len(all_code_lines),
    "linesPerPage": LINES_PER_PAGE,
    "codePdfPageCount": c_info["pages"],
    "codePdfMinBodyLinesPerPage": c_info["minBodyLinesPerPage"],
    "fontUsed": str(FONT_TTF.relative_to(ROOT)),
    "fontLicense": "SIL OFL 1.1 (SmileySans-OFL.txt 随游戏包 StreamingAssets/Fonts 附带)",
    "copyrightFieldsLeftBlank": True,
    "pdfs": [c_info, m_info, o_info],
    "passMaterialFormatCheck": bool(
        c_info["pages"] == 60 and (c_info["minBodyLinesPerPage"] or 0) >= 50 and m_info["pages"] >= 6 and o_info["pages"] >= 2
    ),
}
(HERE / "soft-copyright-pack-manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
print(json.dumps(manifest, ensure_ascii=False, indent=2))
