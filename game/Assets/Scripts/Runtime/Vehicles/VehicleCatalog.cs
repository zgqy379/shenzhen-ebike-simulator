using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 一款可选载具的静态配置（来自 Resources/Vehicles/vehicle_catalog.json）。
/// 只描述外观套件与操控参数，所有载具均不突破新国标 25 km/h 硬上限。
/// </summary>
[Serializable]
public class VehicleEntry
{
    public string id;
    public int number;
    public string name;
    public string shortName;
    public string category;
    public string tag;
    public string description;
    public float[] paint;
    public float smoothness;
    public float maxSpeedKmh;
    public float zeroTo20Seconds;
    public float brakeDistance20DryM;
    public float minTurnRadiusM;
    public float maxLeanDeg;
    public float wetnessFactor;
    public float batteryDrainPercentPerKm;
    public float massKg;
    public bool deliveryBox;
    public string kit;

    public Color PaintColor
    {
        get
        {
            if (paint != null && paint.Length >= 3) return new Color(paint[0], paint[1], paint[2], 1f);
            return new Color(0.285f, 0.300f, 0.320f, 1f);
        }
    }

    /// <summary>满电到空电的理论续航（km）。</summary>
    public float RangeKm
    {
        get { return 100f / Mathf.Max(0.5f, batteryDrainPercentPerKm); }
    }
}

[Serializable]
public class VehicleCatalogData
{
    public int version;
    public string generatedAt;
    public float baseRangeKm;
    public VehicleEntry[] vehicles;
}

/// <summary>
/// 10 款可选载具目录。优先读 Resources/Vehicles/vehicle_catalog.json；读不到时用内置兜底（同样 10 款）。
/// </summary>
public static class VehicleCatalog
{
    public const string ResourcePath = "Vehicles/vehicle_catalog";

    public static VehicleCatalogData Load()
    {
        TextAsset asset = Resources.Load<TextAsset>(ResourcePath);
        if (asset != null && !string.IsNullOrEmpty(asset.text))
        {
            try
            {
                VehicleCatalogData data = JsonUtility.FromJson<VehicleCatalogData>(asset.text);
                if (data != null && data.vehicles != null && data.vehicles.Length == 10) return data;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VehicleGarage] 载具目录 JSON 解析失败，使用内置兜底：" + e.Message);
            }
        }
        return BuildDefaults();
    }

    public static int IndexOfId(VehicleCatalogData data, string id)
    {
        if (data == null || data.vehicles == null) return -1;
        for (int i = 0; i < data.vehicles.Length; i++)
        {
            if (string.Equals(data.vehicles[i].id, id, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    private static VehicleCatalogData BuildDefaults()
    {
        VehicleCatalogData data = new VehicleCatalogData();
        data.version = 1;
        data.generatedAt = "2026-12-19";
        data.baseRangeKm = 20f;
        data.vehicles = new[]
        {
            Make("standard", 1, "石墨灰 · 新国标通勤版", "石墨灰", "新国标电鸡", "初始 · 最稳妥",
                "标准 48V 锂电、单人座垫、后货架，操控均衡，刚下班就骑它回家。",
                new[] { 0.285f, 0.300f, 0.320f }, 0.64f, 25f, 4.5f, 3.2f, 1.8f, 18f, 1f, 5f, 95f, false, "standard"),
            Make("light", 2, "珍珠白 · 轻巧版", "珍珠白", "新国标电鸡", "轻 9 kg · 起步快",
                "车身更轻、车漆更亮，前篮能装一杯冰美式和雨衣，钻城中村巷子最灵活。",
                new[] { 0.86f, 0.87f, 0.84f }, 0.72f, 25f, 4.05f, 3.05f, 1.65f, 19f, 1.10f, 5.4f, 86f, false, "light_basket"),
            Make("longrange", 3, "碧波蓝 · 长续航版", "碧波蓝", "新国标电鸡", "续航 +50% · 车身更重",
                "双电池包分挂两侧，能量密度更高，跨区跑远路都不慌；车重增加，起步略慢。",
                new[] { 0.10f, 0.42f, 0.50f }, 0.68f, 25f, 4.95f, 3.45f, 1.9f, 17f, 1f, 3.33f, 112f, false, "longrange_panniers"),
            Make("delivery", 4, "暖阳黄 · 外卖快送版", "暖阳黄", "外卖电鸡", "带保温箱 · 接单首选",
                "后货架装了 40L 保温餐箱，车把带手机支架；整车配重靠后，过弯别太猛。",
                new[] { 0.93f, 0.62f, 0.10f }, 0.60f, 25f, 4.4f, 3.3f, 1.85f, 17f, 1f, 4.5f, 106f, true, "delivery_phone"),
            Make("delivery_long", 5, "琥珀橙 · 外卖远航版", "琥珀橙", "外卖电鸡", "带箱 + 副电 · 续航 +30%",
                "外卖远航特化：保温箱加侧挂副电池，午晚高峰连跑不断电；满配状态最重。",
                new[] { 0.82f, 0.36f, 0.06f }, 0.58f, 25f, 5.15f, 3.55f, 1.9f, 16f, 0.98f, 3.85f, 120f, true, "delivery_long"),
            Make("rain", 6, "暗夜黑 · 雨棚版", "暗夜黑", "雨棚电鸡", "雨天专属 · 侧风敏感",
                "连体雨棚遮住头顶，前挡风雨帘挡雨；迎风面积大，侧风天要握稳车把。",
                new[] { 0.055f, 0.06f, 0.07f }, 0.50f, 24f, 4.75f, 3.4f, 1.9f, 13f, 1.25f, 5.2f, 110f, false, "canopy"),
            Make("used", 7, "铁锈红 · 二手练手车", "铁锈红", "二手电鸡", "电池老化 · 续航 −30%",
                "修车铺淘来的老伙计，右侧换过一块黑面板、缠着胶带；电池只剩七成，刹车偏软，胜在便宜耐造。",
                new[] { 0.40f, 0.11f, 0.09f }, 0.32f, 23f, 5.05f, 4.35f, 1.85f, 17f, 1.15f, 7.15f, 99f, false, "used_patch"),
            Make("fold", 8, "薄荷绿 · 折叠通勤版", "薄荷绿", "折叠电鸡", "最轻 82 kg · 转向灵活",
                "小轮径折叠车架，车把下方多一道折叠锁扣，前挂卷口小包；遇暴雨可以折起来改乘地铁。",
                new[] { 0.42f, 0.72f, 0.58f }, 0.70f, 24f, 3.95f, 3.35f, 1.55f, 16f, 1.12f, 5.65f, 82f, false, "fold_hinge"),
            Make("cargo", 9, "钢青蓝 · 重载工装版", "钢青蓝", "重载电鸡", "大前篮 + 护杠 · 车重 128 kg",
                "加粗前货架与后侧护栏，能扛一整箱水；车重最大、加速最慢，但跑起来特别稳。",
                new[] { 0.20f, 0.30f, 0.40f }, 0.48f, 24f, 5.5f, 3.85f, 1.95f, 16f, 0.95f, 5.6f, 128f, false, "cargo_heavy"),
            Make("offroad", 10, "苔原绿 · 跨界探险版", "苔原绿", "跨界电鸡", "双辅灯 + 护杠 · 湿地更稳",
                "车头加装双圆辅灯与灯罩护网，车身两侧有防摔护杠、底部护板；抓地更稳，适合雨夜烂路。",
                new[] { 0.22f, 0.30f, 0.18f }, 0.45f, 25f, 4.55f, 3.25f, 1.8f, 20f, 0.88f, 5.45f, 118f, false, "offroad_guard"),
        };
        return data;
    }

    private static VehicleEntry Make(string id, int number, string name, string shortName, string category, string tag,
        string description, float[] paint, float smoothness, float maxSpeedKmh, float zeroTo20Seconds,
        float brakeDistance20DryM, float minTurnRadiusM, float maxLeanDeg, float wetnessFactor,
        float batteryDrainPercentPerKm, float massKg, bool deliveryBox, string kit)
    {
        VehicleEntry e = new VehicleEntry();
        e.id = id;
        e.number = number;
        e.name = name;
        e.shortName = shortName;
        e.category = category;
        e.tag = tag;
        e.description = description;
        e.paint = paint;
        e.smoothness = smoothness;
        e.maxSpeedKmh = maxSpeedKmh;
        e.zeroTo20Seconds = zeroTo20Seconds;
        e.brakeDistance20DryM = brakeDistance20DryM;
        e.minTurnRadiusM = minTurnRadiusM;
        e.maxLeanDeg = maxLeanDeg;
        e.wetnessFactor = wetnessFactor;
        e.batteryDrainPercentPerKm = batteryDrainPercentPerKm;
        e.massKg = massKg;
        e.deliveryBox = deliveryBox;
        e.kit = kit;
        return e;
    }
}