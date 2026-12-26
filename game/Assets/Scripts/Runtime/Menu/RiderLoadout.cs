using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 角色与载具选择（主菜单 / 暂停菜单共用）：
///   - 角色：4 套下班装，改骑手 Antony 的 Topmat / Bottommat（颜色相乘，保留原贴图）；
///   - 载具：10 款电鸡统一由 VehicleGarage + vehicle_catalog.json 管理（漆色、配件、参数、存档），
///     本类不再改电鸡车身材质，避免与 VehicleAppearance 的 MaterialPropertyBlock 互相覆盖。
///   - 角色选择写入 PlayerPrefs，进入城市模式或重载场景后自动套用。
/// 说明：PaintDef / SetPaint 等旧 API 仅为兼容 P10 探针源文件保留，UI 与实车不再使用。
/// </summary>
public static class RiderLoadout
{
    public struct OutfitDef
    {
        public string name;
        public string tag;
        public string desc;
        public Color top;
        public Color bottom;
    }

    public struct PaintDef
    {
        public string name;
        public string tag;
        public string desc;
        public Color color;
        public float smoothness;
    }

    public const int OutfitCount = 4;
    public const int PaintCount = 5;
    public const string OutfitPrefKey = "szdq_menu_outfit_v1";
    public const string PaintPrefKey = "szdq_menu_paint_v1";

    private static readonly OutfitDef[] Outfits =
    {
        new OutfitDef { name = "白衬衫 · 下班装", tag = "默认", desc = "白衬衫配深色西裤，刚打卡下班的标准装束。",
            top = new Color(0.96f, 0.96f, 0.94f, 1f), bottom = new Color(0.16f, 0.17f, 0.20f, 1f) },
        new OutfitDef { name = "浅蓝衬衫 · 清爽", tag = "通勤", desc = "浅蓝衬衫配藏青裤，晚风里更显轻快。",
            top = new Color(0.55f, 0.72f, 0.86f, 1f), bottom = new Color(0.12f, 0.15f, 0.22f, 1f) },
        new OutfitDef { name = "炭灰外套 · 夜行", tag = "耐脏", desc = "炭灰外套配黑裤，适合暴雨天和夜路。",
            top = new Color(0.22f, 0.24f, 0.27f, 1f), bottom = new Color(0.10f, 0.10f, 0.12f, 1f) },
        new OutfitDef { name = "暖橙马甲 · 醒目", tag = "安全", desc = "暖橙色上衣，在黄昏车流里更醒目。",
            top = new Color(0.92f, 0.53f, 0.16f, 1f), bottom = new Color(0.13f, 0.14f, 0.16f, 1f) },
    };

    private static readonly PaintDef[] Paints =
    {
        new PaintDef { name = "石墨灰", tag = "经典", desc = "最稳妥的通勤配色，耐看耐脏。",
            color = new Color(0.285f, 0.300f, 0.320f, 1f), smoothness = 0.64f },
        new PaintDef { name = "珍珠白", tag = "轻巧", desc = "干净明亮，傍晚路灯下最显眼。",
            color = new Color(0.86f, 0.87f, 0.84f, 1f), smoothness = 0.72f },
        new PaintDef { name = "碧波蓝", tag = "长续航", desc = "深青蓝车漆，跨区跑远路也不慌。",
            color = new Color(0.10f, 0.42f, 0.50f, 1f), smoothness = 0.68f },
        new PaintDef { name = "暖阳黄", tag = "醒目", desc = "黄昏里最亮眼的一抹黄，路口更容易被看见。",
            color = new Color(0.93f, 0.62f, 0.10f, 1f), smoothness = 0.60f },
        new PaintDef { name = "暗夜黑", tag = "低调", desc = "低调的黑色车漆，夜路通勤更沉稳。",
            color = new Color(0.055f, 0.060f, 0.070f, 1f), smoothness = 0.50f },
    };

    public static OutfitDef GetOutfit(int index)
    {
        return Outfits[Wrap(index, OutfitCount)];
    }

    public static PaintDef GetPaint(int index)
    {
        return Paints[Wrap(index, PaintCount)];
    }

    public static int OutfitIndex
    {
        get { return Wrap(PlayerPrefs.GetInt(OutfitPrefKey, 0), OutfitCount); }
    }

    public static int PaintIndex
    {
        get { return Wrap(PlayerPrefs.GetInt(PaintPrefKey, 0), PaintCount); }
    }

    public static void SetOutfit(int index)
    {
        index = Wrap(index, OutfitCount);
        PlayerPrefs.SetInt(OutfitPrefKey, index);
        PlayerPrefs.Save();
        ApplyToScene();
    }

    public static void SetPaint(int index)
    {
        index = Wrap(index, PaintCount);
        PlayerPrefs.SetInt(PaintPrefKey, index);
        PlayerPrefs.Save();
        ApplyToScene();
    }

    public static void ResetDefaults()
    {
        PlayerPrefs.SetInt(OutfitPrefKey, 0);
        PlayerPrefs.SetInt(PaintPrefKey, 0);
        PlayerPrefs.Save();
        ApplyToScene();
    }

    /// <summary>把当前 PlayerPrefs 里的装扮套到场景里的骑手（若存在）。返回是否找到骑手。</summary>
    public static bool ApplyToScene()
    {
        RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (rider == null) return false;
        RiderLoadoutView view = rider.GetComponent<RiderLoadoutView>();
        if (view == null) view = rider.gameObject.AddComponent<RiderLoadoutView>();
        view.ApplyNow();
        return true;
    }

    public static string DescribeScene()
    {
        RiderLoadoutView view = UnityEngine.Object.FindObjectOfType<RiderLoadoutView>();
        return view != null ? view.LastStatus : "no-rider-loadout-view";
    }

    private static bool _sceneHooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!_sceneHooked)
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            _sceneHooked = true;
        }
        AttachToRider();
    }

    private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        AttachToRider();
    }

    private static void AttachToRider()
    {
        RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (rider == null) return;
        RiderLoadoutView view = rider.GetComponent<RiderLoadoutView>();
        if (view == null) rider.gameObject.AddComponent<RiderLoadoutView>();
    }

    private static int Wrap(int value, int count)
    {
        int m = value % count;
        return m < 0 ? m + count : m;
    }
}

/// <summary>挂在 RiderController 所在物体上：缓存原始材质，克隆后按 PlayerPrefs 换色，不污染共享材质。</summary>
public sealed class RiderLoadoutView : MonoBehaviour
{
    private sealed class MatSlot
    {
        public Renderer renderer;
        public Material original;
        public Material work;
        public int kind; // 1 top, 2 bottom, 3 helmet
        public int materialIndex;
    }
    private static Texture2D _plainCottonTex;

    private static Texture2D PlainCottonTex()
    {
        if (_plainCottonTex != null) return _plainCottonTex;
        _plainCottonTex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        _plainCottonTex.wrapMode = TextureWrapMode.Repeat;
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                byte v = (byte)(246 + ((x * 7 + y * 13) % 5) - 2);
                _plainCottonTex.SetPixel(x, y, new Color32(v, v, v, 255));
            }
        _plainCottonTex.Apply(false, false);
        _plainCottonTex.hideFlags = HideFlags.HideAndDontSave;
        return _plainCottonTex;
    }

    private readonly List<MatSlot> _slots = new List<MatSlot>();
    private RiderController _rider;
    private string _lastAppliedKey = "";
    public string LastStatus { get; private set; } = "not-applied";
    // 旧 P10 探针字段（兼容编译）；电鸡漆色已统一由 VehicleGarage 管理，这里恒为 0/false。
    public int PaintSlots { get; private set; }
    public int TopSlots { get; private set; }
    public int BottomSlots { get; private set; }
    public int HelmetSlots { get; private set; }
    public Color AppliedHelmetColor { get; private set; }
    public bool HasPaint { get; private set; }
    public bool HasTop { get; private set; }
    public bool HasBottom { get; private set; }
    public Color AppliedPaintColor { get; private set; }
    public Color AppliedTopColor { get; private set; }
    public Color AppliedBottomColor { get; private set; }

    private System.Collections.IEnumerator Start()
    {
        yield return null;
        ApplyNow();
    }

    private void Update()
    {
        // 场景重载后组件是在 sceneLoaded 回调里现场挂上的，Start 协程可能错过首帧；
        // 这里做幂等兜底：未套用或装扮变化时补一次 ApplyNow（车漆由 VehicleGarage 负责）。
        string key = RiderLoadout.OutfitIndex + "|" + PlayerPrefs.GetString("sv_vehicle_id_v1", "standard");
        if (_lastAppliedKey == key && LastStatus != "not-applied" && _slots.Count > 0) return;
        // 增强器外层衬衫在稍后帧才挂入 visualRoot：若槽位数变化自动重扫并套用
        ApplyNow();
    }

    public void ApplyNow()
    {
        if (_rider == null) _rider = GetComponent<RiderController>();
        if (_rider == null) _rider = FindObjectOfType<RiderController>();
        // 外层增强衬衫可能在首帧后挂上：发现未登记的 Shirt 槽位时补扫一次（不会重复添加已登记槽）
        if (_slots.Count == 0 || NeedsCollectRefresh()) Collect();
        if (_slots.Count == 0)
        {
            LastStatus = "no-materials";
            return;
        }

        int oi = RiderLoadout.OutfitIndex;
        RiderLoadout.OutfitDef outfit = RiderLoadout.GetOutfit(oi);
        RiderLoadout.PaintDef legacyPaint = RiderLoadout.GetPaint(RiderLoadout.PaintIndex);
        Color helmetCol = oi == 2 ? new Color(0.62f, 0.65f, 0.68f, 1f) : new Color(0.80f, 0.81f, 0.82f, 1f); // 浅灰头盔

        int changed = 0;
        Dictionary<Renderer, Material[]> pending = new Dictionary<Renderer, Material[]>();
        for (int i = 0; i < _slots.Count; i++)
        {
            MatSlot slot = _slots[i];
            if (slot.renderer == null || slot.original == null) continue;
            if (slot.work == null)
            {
                slot.work = new Material(slot.original);
                slot.work.hideFlags = HideFlags.DontSave;
                slot.work.name = slot.original.name + "_Loadout";
            }
            Color target = slot.kind == 1 ? outfit.top : (slot.kind == 2 ? outfit.bottom : helmetCol);
            SetColor(slot.work, target);
            // 去掉衬衫/裤子贴图里的格纹底纹，改细棉麻微纹，白衬衫才真正是干净白衬衫。
            if (slot.kind == 1 || slot.kind == 2)
            {
                Texture2D cotton = PlainCottonTex();
                if (slot.work.HasProperty("_BaseMap")) slot.work.SetTexture("_BaseMap", cotton);
                if (slot.work.HasProperty("_MainTex")) slot.work.SetTexture("_MainTex", cotton);
            }
            if (slot.kind == 3 && slot.work.HasProperty("_Smoothness")) slot.work.SetFloat("_Smoothness", 0.32f);

            Material[] arr;
            if (!pending.TryGetValue(slot.renderer, out arr))
            {
                arr = slot.renderer.sharedMaterials;
                if (arr == null || arr.Length == 0) arr = new[] { slot.original };
                else arr = (Material[])arr.Clone();
                pending[slot.renderer] = arr;
            }
            if (slot.materialIndex >= 0 && slot.materialIndex < arr.Length && arr[slot.materialIndex] != slot.work)
            {
                arr[slot.materialIndex] = slot.work;
                changed++;
            }
        }
        foreach (KeyValuePair<Renderer, Material[]> kv in pending)
        {
            bool diff = false;
            Material[] cur = kv.Key.sharedMaterials;
            for (int k = 0; k < kv.Value.Length; k++) if (cur == null || k >= cur.Length || cur[k] != kv.Value[k]) { diff = true; break; }
            if (diff) kv.Key.sharedMaterials = kv.Value;
        }

        // 非外卖载具不背白色餐箱：按当前已应用/已存载具强制对齐双层 Delivery_Box 状态。
        string vid = PlayerPrefs.GetString("sv_vehicle_id_v1", "standard");
        VehicleCatalogData cat = VehicleCatalog.Load();
        bool wantBox = VehicleAppearance.LastDeliveryBoxApplied ? VehicleAppearance.LastAppliedDeliveryBox : (vid != "standard" && vid != "light" && vid != "longrange");
        if (cat != null && cat.vehicles != null)
        {
            int vi = VehicleCatalog.IndexOfId(cat, vid);
            if (vi >= 0) wantBox = cat.vehicles[vi].deliveryBox;
        }
        Transform rootT = _rider != null && _rider.visualRoot != null ? _rider.visualRoot : transform;
        VehicleAppearance.SetDeliveryBoxActive(rootT, wantBox);
        if (!wantBox) VehicleAppearance.SetDeliveryBoxActive(rootT, false);

        PaintSlots = 0;
        HasPaint = false;
        HasTop = TopSlots > 0;
        HasBottom = BottomSlots > 0;
        AppliedPaintColor = legacyPaint.color;
        AppliedTopColor = outfit.top;
        AppliedBottomColor = outfit.bottom;
        AppliedHelmetColor = helmetCol;
        _lastAppliedKey = oi + "|" + vid;
        LastStatus = "outfit=" + outfit.name + " (top=" + TopSlots + ") bottom=" + BottomSlots + " helmet=" + HelmetSlots + " deliveryBox=" + wantBox + " changed=" + changed;
    }

    private void Collect()
    {
        for (int i = 0; i < _slots.Count; i++)
            if (_slots[i].work != null && _slots[i].work != _slots[i].original) Destroy(_slots[i].work);
        _slots.Clear();
        PaintSlots = TopSlots = BottomSlots = HelmetSlots = 0;
        if (_rider == null) _rider = GetComponent<RiderController>();
        Transform root = _rider != null ? _rider.visualRoot : null;
        if (root == null && _rider != null) root = _rider.transform;
        if (root == null) return;
        Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rends.Length; i++)
        {
            Renderer r = rends[i];
            if (r == null || r.gameObject == null) continue;
            string goName = r.gameObject.name ?? "";
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            for (int m = 0; m < mats.Length; m++)
            {
                Material mat = mats[m];
                if (mat == null) continue;
                string mn = mat.name ?? "";
                string baseMn = mn.EndsWith("_Loadout", StringComparison.Ordinal) ? mn.Substring(0, mn.Length - 8) : mn;
                int kind = -1;
                // 2026-12-26 修复：EB_电鸡精细 prefab 的节点叫 Rider_Shirt / Rider_Pants / Rider_Helmet，
                // 旧版只认 Topmat/Bottommat 导致白衬衫完全没套上！现同时认节点名与材质名，且绝不动电鸡车身材质。
                if (goName == "Rider_Shirt" || baseMn.IndexOf("Topmat", StringComparison.OrdinalIgnoreCase) >= 0
                    || baseMn.IndexOf("Shirt", StringComparison.OrdinalIgnoreCase) >= 0
                    || baseMn.IndexOf("OfficeShirt", StringComparison.OrdinalIgnoreCase) >= 0)
                    kind = 1;
                else if (goName == "Rider_Pants" || baseMn.IndexOf("Bottommat", StringComparison.OrdinalIgnoreCase) >= 0
                    || baseMn.IndexOf("Pants", StringComparison.OrdinalIgnoreCase) >= 0)
                    kind = 2;
                else if (goName == "Rider_Helmet" || baseMn.IndexOf("Helmet", StringComparison.OrdinalIgnoreCase) >= 0)
                    kind = 3;
                if (kind < 0) continue;
                // 头盔外罩/深色合并件如果与 Shirt/Pants 共享材质已由 goName 区分；同一 renderer 同一材质槽只记一次
                bool dup = false;
                for (int k = 0; k < _slots.Count; k++) if (_slots[k].renderer == r && _slots[k].materialIndex == m) { dup = true; break; }
                if (dup) continue;
                _slots.Add(new MatSlot { renderer = r, original = mat, work = null, kind = kind, materialIndex = m });
                CountKind(kind);
            }
        }
    }

    private bool NeedsCollectRefresh()
    {
        Transform root = _rider != null && _rider.visualRoot != null ? _rider.visualRoot : null;
        if (root == null) return false;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.gameObject.name != "Rider_Shirt") continue;
            bool found = false;
            for (int i = 0; i < _slots.Count; i++) if (_slots[i].renderer == r) { found = true; break; }
            if (!found) return true;
        }
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.sharedMaterial == null || r.sharedMaterial.name.IndexOf("OfficeShirt", StringComparison.OrdinalIgnoreCase) < 0) continue;
            bool found = false;
            for (int i = 0; i < _slots.Count; i++) if (_slots[i].renderer == r) { found = true; break; }
            if (!found) return true;
        }
        return false;
    }

    private void CountKind(int kind)
    {
        if (kind == 0) PaintSlots++;
        else if (kind == 1) TopSlots++;
        else if (kind == 2) BottomSlots++;
        else HelmetSlots++;
    }

    private static void SetColor(Material m, Color c)
    {
        c.a = 1f;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    private void OnDestroy()
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            MatSlot slot = _slots[i];
            if (slot.work != null && slot.work != slot.original)
            {
                if (Application.isPlaying) Destroy(slot.work);
                else DestroyImmediate(slot.work);
            }
        }
        _slots.Clear();
    }
}