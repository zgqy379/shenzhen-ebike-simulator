using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// P10 角色与载具选择（主菜单 / 暂停菜单共用）：
///   - 角色：4 套下班装，改骑手 Antony 的 Topmat / Bottommat（颜色相乘，保留原贴图）；
///   - 载具：5 套车漆，改电鸡 EBDetail_Body 的 _BaseColor / _Smoothness（保留 V3 漆面法线贴图）；
///   - 选择写入 PlayerPrefs，进入城市模式或重载场景后自动套用；选择面板点击即实时预览。
/// 不依赖 Vehicles/ 车载车库（并行会话产物），独立可用。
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
        public int kind; // 0 paint, 1 top, 2 bottom
    }

    private readonly List<MatSlot> _slots = new List<MatSlot>();
    private RiderController _rider;
    private string _lastAppliedKey = "";
    public string LastStatus { get; private set; } = "not-applied";
    public int PaintSlots { get; private set; }
    public int TopSlots { get; private set; }
    public int BottomSlots { get; private set; }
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
        // 这里做幂等兜底：未套用或选项变化时补一次 ApplyNow。
        string key = RiderLoadout.OutfitIndex + ":" + RiderLoadout.PaintIndex;
        if (_lastAppliedKey == key && LastStatus != "not-applied") return;
        ApplyNow();
    }

    public void ApplyNow()
    {
        if (_rider == null) _rider = GetComponent<RiderController>();
        if (_rider == null) _rider = FindObjectOfType<RiderController>();
        if (_slots.Count == 0) Collect();
        if (_slots.Count == 0)
        {
            LastStatus = "no-materials";
            return;
        }

        int oi = RiderLoadout.OutfitIndex;
        int pi = RiderLoadout.PaintIndex;
        RiderLoadout.OutfitDef outfit = RiderLoadout.GetOutfit(oi);
        RiderLoadout.PaintDef paint = RiderLoadout.GetPaint(pi);

        int changed = 0;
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
            if (slot.kind == 0)
            {
                SetColor(slot.work, paint.color);
                if (slot.work.HasProperty("_Smoothness")) slot.work.SetFloat("_Smoothness", paint.smoothness);
            }
            else if (slot.kind == 1)
            {
                SetColor(slot.work, outfit.top);
            }
            else
            {
                SetColor(slot.work, outfit.bottom);
            }
            if (slot.renderer.sharedMaterial != slot.work)
            {
                slot.renderer.sharedMaterial = slot.work;
                changed++;
            }
            else
            {
                // 同一 material 实例换了颜色，无需重挂
            }
        }

        HasPaint = PaintSlots > 0;
        HasTop = TopSlots > 0;
        HasBottom = BottomSlots > 0;
        AppliedPaintColor = paint.color;
        AppliedTopColor = outfit.top;
        AppliedBottomColor = outfit.bottom;
        _lastAppliedKey = oi + ":" + pi;
        LastStatus = "outfit=" + outfit.name + " (top=" + TopSlots + ") paint=" + paint.name
            + " (body=" + PaintSlots + ") bottom=" + BottomSlots + " changed=" + changed;
    }

    private void Collect()
    {
        _slots.Clear();
        PaintSlots = TopSlots = BottomSlots = 0;
        if (_rider == null) _rider = GetComponent<RiderController>();
        Transform root = _rider != null ? _rider.visualRoot : null;
        if (root == null && _rider != null) root = _rider.transform;
        if (root == null) return;
        Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rends.Length; i++)
        {
            Renderer r = rends[i];
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            for (int m = 0; m < mats.Length; m++)
            {
                Material mat = mats[m];
                if (mat == null) continue;
                string mn = mat.name ?? "";
                int kind = -1;
                if (mn == "EBDetail_Body" || mn.StartsWith("M0Art_Paint_", StringComparison.OrdinalIgnoreCase))
                    kind = 0;
                else if (mn.IndexOf("Topmat", StringComparison.OrdinalIgnoreCase) >= 0)
                    kind = 1;
                else if (mn.IndexOf("Bottommat", StringComparison.OrdinalIgnoreCase) >= 0)
                    kind = 2;
                if (kind < 0) continue;
                // 已是我们克隆的材质（第二次进入同一物体）时从它恢复原始引用不可行，直接跳过并复用现有 material。
                if (mn.EndsWith("_Loadout", StringComparison.Ordinal))
                {
                    MatSlot existing = new MatSlot { renderer = r, original = mat, work = mat, kind = kind };
                    // 用现有材质作为基底继续调色（不重复克隆）。
                    existing.original = mat;
                    existing.work = mat;
                    _slots.Add(existing);
                    CountKind(kind);
                    continue;
                }
                _slots.Add(new MatSlot { renderer = r, original = mat, work = null, kind = kind });
                CountKind(kind);
            }
        }
    }

    private void CountKind(int kind)
    {
        if (kind == 0) PaintSlots++;
        else if (kind == 1) TopSlots++;
        else BottomSlots++;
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