using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// R11 · 城市模式高保真店招/橱窗增强（独立附加模块，不改动 CityModeDirector 的场景生成）：
///   - 资产：Resources/City/city_shopfronts_16.png（4096×512，16 列 × 256×512，见
///     game/Tools/City/generate_city_shopfronts.py 与 city_shopfronts_16.json）；
///   - 触发：城市模式（-city / SZDQ_CITY_PROBE=1）加载完成后，等待
///     `City_Mesh_shopfront` 出现（CityModeDirector 运行时生成），把原来 4 列 128×256 的
///     程序化拟字图集重映射到 16 列真实中文店名图集（糖水铺/牛肉丸/柠檬茶/云吞面…），
///     并把材质换成带轻微自发的背光灯箱版本；非城市模式或资源缺失时什么都不做；
///   - 为什么放独立组件：与 Windows P8.1 的 CityModeDirector 并行开发时零文件冲突，
///     任何一项缺失/改名都会安静退化回原图集，不影响城市模式其他逻辑；
///   - 对外只读状态：Applied / QuadsRemapped / AtlasLoaded / LastError，供探针与日志核对。
/// </summary>
[DefaultExecutionOrder(600)]
public sealed class CityShopfrontEnhancer : MonoBehaviour
{
    public const string AtlasResourcePath = "City/city_shopfronts_16";
    public const string TargetObjectName = "City_Mesh_shopfront";
    public const string TargetMaterialName = "City_Shopfront";
    public const int Columns = 16;

    public static CityShopfrontEnhancer Instance { get; private set; }

    public bool Applied { get; private set; }
    public bool AtlasLoaded { get; private set; }
    public int QuadsRemapped { get; private set; }
    public int MirroredQuads { get; private set; }
    public int UniqueBays { get; private set; }
    public string LastError { get; private set; }

    // 16 开间的展示顺序：错开相邻开间，避免同款店招并排；每个索引 0..15 恰好一次。
    private static readonly int[] BayOrder =
    {
        0, 5, 10, 15, 2, 7, 12, 1, 4, 9, 14, 3, 6, 11, 8, 13
    };

    private bool _done;
    private float _nextScan;
    private float _deadline;
    private float _enteredCityAt = -1f;
    private GameObject _appliedRoot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        // r8 修复：旧逻辑只在启动即带 -city 时挂载，导致玩家从主菜单点「开始骑行」进入 City 时中文店招完全不生效。
        // 改为全模式常驻轻量监听，仅在 CityModeDirector.Active 时开始扫描与超时计时，非 City 模式零开销直接返回。
        if (Instance != null) return;
        GameObject go = new GameObject("[CityShopfrontEnhancer]");
        DontDestroyOnLoad(go);
        go.AddComponent<CityShopfrontEnhancer>();
    }

    private void Awake()
    {
        Instance = this;
        _deadline = 0f;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        CityModeDirector ci = CityModeDirector.Instance;
        bool inCity = ci != null && ci.Active && ci.World != null && ci.World.root != null;
        if (!inCity)
        {
            _enteredCityAt = -1f;
            return;
        }
        if (Applied && _appliedRoot != ci.World.root)
        {
            // City 世界对象被销毁重建（如返回主菜单后重新开始）时，新世界网格需要重新映射店招 UV。
            Applied = false;
            _done = false;
            QuadsRemapped = 0;
            MirroredQuads = 0;
        }
        if (_done) return;
        if (_enteredCityAt < 0f) _enteredCityAt = Time.realtimeSinceStartup;
        _deadline = _enteredCityAt + 90f;
        if (Time.unscaledTime < _nextScan) return;
        _nextScan = Time.unscaledTime + 0.25f;
        if (TryApply())
        {
            _appliedRoot = ci.World.root;
            return;
        }
        if (Time.realtimeSinceStartup > _deadline)
        {
            _done = true;
            if (string.IsNullOrEmpty(LastError)) LastError = "timeout waiting for " + TargetObjectName;
            Debug.LogWarning("[CitySigns] 店招增强未生效（保留原图集）：" + LastError);
        }
    }

    /// <summary>尝试对当前城市网格应用 16 开间店招图集；成功返回 true 并置 Applied。</summary>
    public bool TryApply()
    {
        if (Applied) return true;
        MeshRenderer mr = FindTargetRenderer();
        if (mr == null) return false;

        Texture2D atlas = Resources.Load<Texture2D>(AtlasResourcePath);
        if (atlas == null)
        {
            LastError = "atlas missing: Resources/" + AtlasResourcePath;
            _done = true;
            return false;
        }
        AtlasLoaded = true;

        MeshFilter mf = mr.GetComponent<MeshFilter>();
        Mesh mesh = mf != null ? mf.sharedMesh : null;
        if (mesh == null)
        {
            LastError = "target has no sharedMesh";
            _done = true;
            return false;
        }

        Vector2[] uv = mesh.uv;
        Vector3[] verts = mesh.vertices;
        Vector3[] norms = mesh.normals;
        if (uv == null || verts == null || norms == null || uv.Length < 4 || uv.Length % 4 != 0
            || verts.Length != uv.Length || norms.Length != uv.Length)
        {
            LastError = "unexpected mesh layout: uv=" + (uv == null ? "null" : uv.Length.ToString())
                + " verts=" + (verts == null ? "null" : verts.Length.ToString());
            _done = true;
            return false;
        }

        int quads = uv.Length / 4;
        var bays = new HashSet<int>();
        for (int q = 0; q < quads; q++)
        {
            int i0 = q * 4;
            float mid = (uv[i0].x + uv[i0 + 1].x + uv[i0 + 2].x + uv[i0 + 3].x) * 0.25f;
            int oldCol = Mathf.Clamp(Mathf.FloorToInt(mid / 0.25f), 0, 3);
            // 仅处理旧 4 列图集的开间 UV（u 落在 0.004–0.996 且宽度约 0.242）；其余四边形原样保留。
            float uMin = float.MaxValue, uMax = float.MinValue;
            for (int k = 0; k < 4; k++)
            {
                float u = uv[i0 + k].x;
                if (u < uMin) uMin = u;
                if (u > uMax) uMax = u;
            }
            if (uMax - uMin < 0.20f || uMax - uMin > 0.26f) continue;

            // 街道两侧街墙的四边面绕序不同，其中一侧的 u 轴相对观察者是反的，直接套用会左右镜像。
            // 以 cross(up, normal) 与 u 增方向的点积判别：包内实测（build3，2026-12-19）该点积 > 0
            // 的一侧需翻转 local 才正读（< 0 的一侧原本正读，翻转反而变反字）。
            Vector3 tangent = verts[i0 + 1] - verts[i0];     // u 增大方向（a→b）
            Vector3 up = verts[i0 + 3] - verts[i0];          // v 增大方向（a0→a1）
            Vector3 screenRight = Vector3.Cross(up, norms[i0]);
            bool mirrored = Vector3.Dot(tangent, screenRight) > 0f;
            if (mirrored) MirroredQuads++;

            // 2026-12-19 录屏审查 X-03：旧版每 16 个开间用同一顺序 BayOrder[q & 15] → 每 16 间店名原样复读，
            // 同屏左右两侧/前后开间频繁出现同名店（「便利店」「云吞面」左右各一家）。改为错位轮转：
            // 步长 5 与 16 互质保证相邻开间不同名，每满 16 间再错 3 位，整条街的同名重复被推远。
            int bay = BayOrder[(q * 5 + (q >> 4) * 3) & 15];
            bays.Add(bay);
            float oldColU = oldCol * 0.25f;
            for (int k = 0; k < 4; k++)
            {
                Vector2 t = uv[i0 + k];
                float local = Mathf.Clamp01((t.x - oldColU - 0.004f) / 0.242f);
                if (mirrored) local = 1f - local;
                // 每列 256 px：左右各留约 10 px 透明安全边（0.04 列宽），内容占 92%。
                t.x = (bay + 0.04f + local * 0.92f) / Columns;
                uv[i0 + k] = t;
            }
            QuadsRemapped++;
        }

        if (QuadsRemapped == 0)
        {
            LastError = "no shopfront quads matched expected UV range";
            _done = true;
            return false;
        }

        mesh.uv = uv;

        Material src = mr.sharedMaterial;
        if (src != null)
        {
            Material mat = new Material(src);
            mat.name = "City_Shopfront_16";
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", atlas);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", atlas);
            mat.EnableKeyword("_EMISSION");
            if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", atlas);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", new Color(0.72f, 0.64f, 0.50f, 1f));
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.36f);
            mr.sharedMaterial = mat;
        }

        UniqueBays = bays.Count;
        Applied = true;
        _done = true;
        LastError = null;
        Debug.Log("[CitySigns] 16 开间中文店招图集已应用：quads=" + QuadsRemapped + " mirrored=" + MirroredQuads + " bays=" + UniqueBays + " atlas=" + atlas.width + "x" + atlas.height);
        return true;
    }

    private static MeshRenderer FindTargetRenderer()
    {
        GameObject go = GameObject.Find(TargetObjectName);
        if (go != null)
        {
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null) return mr;
        }
        // 兜底：按材质名找（防止以后网格节点改名）
        MeshRenderer[] all = FindObjectsOfType<MeshRenderer>();
        for (int i = 0; i < all.Length; i++)
        {
            Material m = all[i].sharedMaterial;
            if (m != null && m.name == TargetMaterialName) return all[i];
        }
        return null;
    }
}