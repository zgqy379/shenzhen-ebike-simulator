#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""由 资产清单.json 生成 资产清单.csv（每个文件一行，含来源/许可/校验和）。"""
import csv
import json
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

GAPS = [
    ("店招霓虹发光面板（霓虹字、灯箱发光贴图）", "缺口", "CC0 库无现成霓虹/发光招牌贴图",
     "自制：引擎侧 emissive 材质 + 程序化/自绘文字贴花；面板底材用 painted_metal_shutter"),
    ("深圳本地特有材质（握手楼瓷砖、防盗网、遮阳棚、骑楼柱面、特色卷帘门）", "缺口",
     "CC0 库无深圳本地建筑构件扫描件",
     "以 CC0 砖墙/瓷砖/涂装金属为底，引擎侧程序化贴花与自绘招牌；不引入来源不明素材"),
    ("道路标线贴花（停止线、斑马线、箭头、自行车标识）", "缺口", "标线按需求 12.3 由程序化生成",
     "引擎侧程序化贴花，不下载；如需真实感再补 ambientCG 标线资产"),
    ("地面湿滑变体（雨后反射）", "派生", "无需外部素材", "引擎侧由 asphalt_02 派生：覆盖粗糙度 + 平滑法线，不单独入库"),
    ("非机动车道绿/红涂层颜色", "派生", "无需外部素材", "引擎侧对 painted_concrete 调色（Albedo Tint），不另下贴图"),
]

FIELDS = ["用途", "状态", "资产名", "类型", "来源站点", "来源页面URL", "作者", "许可",
          "下载日期", "入库分辨率", "文件", "通道", "格式", "字节", "SHA256", "说明"]

# 每个资产的入库状态（直接使用 / 部分派生 / 派生）
STATE = {
    "asphalt_02": "直接使用（湿滑变体另在引擎侧派生，见缺口表）",
    "painted_concrete": "直接使用（涂层颜色在引擎侧染色，见缺口表）",
    "painted_metal_shutter": "部分直接使用（面板底材）＋霓虹发光层自制",
}


def main():
    data = json.load(open(os.path.join(ROOT, "资产清单.json"), encoding="utf-8"))
    rows = []
    for a in data["资产"]:
        for m in a["详细"]:
            rows.append({
                "用途": a["M1 用途"], "状态": STATE.get(a["slug"], "直接使用"),
                "资产名": a["资产名"], "类型": a["类型"], "来源站点": a["来源站点"],
                "来源页面URL": a["来源页面"], "作者": a["作者"], "许可": a["许可"],
                "下载日期": a["下载日期"], "入库分辨率": m["分辨率"], "文件": m["文件"],
                "通道": m["通道"], "格式": m["格式"], "字节": m["字节"], "SHA256": m["sha256"],
                "说明": a["用途说明"] + f"；许可证据 {a['许可证据']}",
            })
    for use, state, reason, plan in GAPS:
        rows.append({
            "用途": use, "状态": state, "资产名": "—", "类型": "缺口/派生", "来源站点": "—",
            "来源页面URL": "—", "作者": "—", "许可": "—", "下载日期": "—", "入库分辨率": "—",
            "文件": "—", "通道": "—", "格式": "—", "字节": 0, "SHA256": "—",
            "说明": f"{reason}；{plan}",
        })
    out = os.path.join(ROOT, "资产清单.csv")
    with open(out, "w", encoding="utf-8-sig", newline="") as f:
        w = csv.DictWriter(f, fieldnames=FIELDS)
        w.writeheader()
        w.writerows(rows)
    total = sum(r["字节"] for r in rows)
    print(f"写出 {out}：{len(rows)} 行（资产 {len(data['资产'])} 项 + 缺口/派生 {len(GAPS)} 条），"
          f"入库总体积 {total / 1048576:.2f} MB")


if __name__ == "__main__":
    main()
