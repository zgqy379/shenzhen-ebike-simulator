using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 2026-12-21（W-PERF-04 性能预算收口）：按画质档做场景 LOD / 装饰裁剪。
///   - AI 车流：电影档近处（≤32 m）保留高细节电鸡 prefab（EB_电鸡精细，约 2.86 万三角形/辆），远处改用低模代理；
///              均衡/流畅档全部改用低模代理（共享单网格 4 子材质：车漆/深色件/上衣/头盔，约 420 三角形/辆，含两轮/挡板/车把/骑手四肢）。
///   - 静态装饰（仅流畅档）：隐藏 M0Art 合并网格中的 窗框/金属饰条/水洼/木饰 四组（合计约 7.5 万三角形，4 个 draw call），
///     其余（墙体/玻璃/雨棚/招牌/行道树/护栏/路面等）保持不变；切回均衡/电影档立即恢复。
/// 背景：M0Demo 静态场景按材质合并成「一条 200 m 长的整块网格」，视锥剔除对它无效；
/// 12-20 包回归时流畅档稳态 ~70 万三角形、均衡 ~176 万，主因是 14 辆 AI 全用高模 + 静态装饰全开。
/// </summary>
[DefaultExecutionOrder(60)]
public sealed class NpcVisualLod : MonoBehaviour
{
    public const string Marker = "[AILod]";
    private const int SubPaint = 0;
    private const int SubDark = 1;
    private const int SubShirt = 2;
    private const int SubHelmet = 3;
    private const float CinemaLodDistance = 32f;
    private static readonly string[] SmoothHiddenGroups =
    {
        "M0Art_M0Art_FrameDark", "M0Art_M0Art_TrimMetal", "M0Art_M0Art_Puddle", "M0Art_M0Art_Wood",
    };

    private sealed class CarEntry
    {
        public AICruiser car;
        public Transform visual;
        public GameObject proxy;
        public GameObject proxySingle;
        public Renderer[] fullRenderers;
        public int applied = -1;
    }

    private static NpcVisualLod _instance;
    private static Mesh _proxyMesh;
    private readonly List<CarEntry> _cars = new List<CarEntry>();
    private readonly List<Renderer> _decor = new List<Renderer>();
    private static readonly Dictionary<string, Mesh> _singleProxyMeshes = new Dictionary<string, Mesh>();
    private static Material _singleProxyMat;
    private sealed class FoliageBackup { public MeshFilter mf; public Mesh orig; public Mesh low; }
    private readonly List<FoliageBackup> _foliage = new List<FoliageBackup>();
    private float _nextScan;
    private float _nextLod;
    private int _appliedTier = -1;
    private int _proxyCars;
    private int _fullCars;
    private bool _logged;
    private int _lastLoggedTier = -1;
    private float _lastLogTime;
    private Camera _cam;

    public static int ProxyCars { get { return _instance != null ? _instance._proxyCars : 0; } }
    public static int FullCars { get { return _instance != null ? _instance._fullCars : 0; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (_instance != null) return;
        if (FindObjectOfType<AICruiser>() == null) return;
        GameObject go = new GameObject("NpcVisualLod");
        _instance = go.AddComponent<NpcVisualLod>();
        GraphicsQualityDirector.OnTierChanged += _instance.OnTierChanged;
    }

    private void OnDestroy()
    {
        GraphicsQualityDirector.OnTierChanged -= OnTierChanged;
        RestoreFoliageMeshes();
        if (_instance == this) _instance = null;
    }

    private static int TierForCurrent()
    {
        GraphicsQualityDirector dir = GraphicsQualityDirector.Instance;
        if (dir == null || !dir.Applied) return -1; // 导演尚未接管：保持 prefab 原样（全细节）
        switch (dir.CurrentTier)
        {
            case GraphicsQualityDirector.QualityTier.Cinema: return 0;
            case GraphicsQualityDirector.QualityTier.Balanced: return 1;
            default: return 2;
        }
    }

    private void OnTierChanged(GraphicsQualityDirector.QualityTier tier)
    {
        _appliedTier = -1;
    }

    private void LateUpdate()
    {
        int tier = TierForCurrent();
        if (tier < 0) return;
        if (Time.unscaledTime >= _nextScan || _cars.Count == 0)
        {
            _nextScan = Time.unscaledTime + 2f;
            Rescan();
        }
        if (tier != _appliedTier)
        {
            _appliedTier = tier;
            ApplyTierDecor(tier);
            if (tier != 0) ApplyCars(false, 0f);
        }
        if (tier == 0 && Time.unscaledTime >= _nextLod)
        {
            _nextLod = Time.unscaledTime + 0.15f;
            ApplyCars(true, CinemaLodDistance);
        }
    }

    private void Rescan()
    {
        AICruiser[] found = FindObjectsOfType<AICruiser>();
        for (int i = 0; i < found.Length; i++)
        {
            AICruiser car = found[i];
            if (car == null) continue;
            bool known = false;
            for (int k = 0; k < _cars.Count; k++) if (_cars[k].car == car) { known = true; break; }
            if (known) continue;
            Transform visual = car.transform.Find("Visual");
            if (visual == null)
            {
                M0ScooterAnimator anim = car.GetComponentInChildren<M0ScooterAnimator>(true);
                if (anim != null) visual = anim.transform;
            }
            if (visual == null) continue;
            CarEntry e = new CarEntry();
            e.car = car;
            e.visual = visual;
            e.fullRenderers = visual.GetComponentsInChildren<Renderer>(true);
            e.proxy = BuildProxy(car.transform, visual, e.fullRenderers);
            e.proxy.SetActive(false);
            _cars.Add(e);
        }
        if (_cam == null) _cam = Camera.main;
        if (_decor.Count == 0)
        {
            for (int i = 0; i < SmoothHiddenGroups.Length; i++)
            {
                GameObject go = GameObject.Find(SmoothHiddenGroups[i]);
                if (go == null) continue;
                Renderer r = go.GetComponent<Renderer>();
                if (r == null) r = go.GetComponentInChildren<Renderer>(true);
                if (r != null) _decor.Add(r);
            }
        }
    }

    private void ApplyTierDecor(int tier)
    {
        bool hide = tier == 2;
        for (int i = 0; i < _decor.Count; i++)
        {
            if (_decor[i] == null) continue;
            // 只切渲染器 enabled，不动 GameObject.active（避免影响其它按名称查找的逻辑）
            if (_decor[i].enabled != !hide) _decor[i].enabled = !hide;
        }
        // 2026-12-26：流畅档树冠合并网格低面簇化（M0Art 合并网格跨度长无法被视锥剔除，两组合计 17.6 万三角形）
        ApplySmoothFoliage(hide);
    }

    private void ApplySmoothFoliage(bool smooth)
    {
        string[] names = { "M0Art_M0Art_Foliage", "M0Art_M0Art_FoliageLight" };
        for (int n = 0; n < names.Length; n++)
        {
            GameObject go = GameObject.Find(names[n]);
            if (go == null || !go.activeInHierarchy) continue; // 不碰 City 模式或其它隐藏旧场景对象
            MeshFilter mf = go.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            FoliageBackup bk = null;
            for (int i = 0; i < _foliage.Count; i++) if (_foliage[i].mf == mf) { bk = _foliage[i]; break; }
            if (bk == null)
            {
                bk = new FoliageBackup { mf = mf, orig = mf.sharedMesh, low = null };
                _foliage.Add(bk);
            }
            if (smooth)
            {
                if (bk.low == null) bk.low = BuildLowPolyCanopy(bk.orig, 1.35f);
                if (mf.sharedMesh != bk.low) mf.sharedMesh = bk.low;
            }
            else if (mf.sharedMesh != bk.orig)
            {
                mf.sharedMesh = bk.orig;
            }
        }
        if (_foliage.Count > 0)
        {
            FoliageBackup b0 = _foliage[0];
            if (b0.low != null && b0.mf != null && b0.mf.sharedMesh == b0.low)
                Debug.Log(Marker + " smoothFoliageLowPoly active blobs=" + (b0.low.vertexCount / 26) + " lowTris=" + (b0.low.triangles.Length / 3));
        }
    }

    private void RestoreFoliageMeshes()
    {
        for (int i = 0; i < _foliage.Count; i++)
        {
            FoliageBackup b = _foliage[i];
            if (b != null && b.mf != null && b.orig != null && b.mf.sharedMesh != b.orig)
                b.mf.sharedMesh = b.orig;
        }
        _foliage.Clear();
    }

    // 把合并树冠顶点按体素聚合为中心+尺寸簇，每簇生成一个 48 三角形低面椭球（树冠体积与轮廓保持，面数降约 85%）。
    private static Mesh BuildLowPolyCanopy(Mesh src, float cell)
    {
        Vector3[] sv = src.vertices;
        Dictionary<long, Bounds> cells = new Dictionary<long, Bounds>();
        for (int i = 0; i < sv.Length; i++)
        {
            Vector3 p = sv[i];
            int ix = Mathf.FloorToInt(p.x / cell), iy = Mathf.FloorToInt(p.y / (cell * 0.75f)), iz = Mathf.FloorToInt(p.z / cell);
            long key = ((long)ix * 73856093L) ^ ((long)iy * 19349663L) ^ ((long)iz * 83492791L);
            if (!cells.TryGetValue(key, out Bounds b)) b = new Bounds(p, Vector3.zero);
            else b.Encapsulate(p);
            cells[key] = b;
        }
        // 单位低面椭球模板：lon=8, lat=3（顶/底扇 + 中间环共 48 三角形）
        List<Vector3> tv = new List<Vector3>(), tn = new List<Vector3>();
        List<int> tt = new List<int>();
        tv.Add(new Vector3(0f, 0.5f, 0f)); tn.Add(Vector3.up);
        for (int r = 1; r <= 3; r++)
        {
            float phi = Mathf.PI * r / 4f; // r=1..3 -> 45°,90°,135°
            for (int s = 0; s < 8; s++)
            {
                float th = Mathf.PI * 2f * s / 8f;
                Vector3 n = new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th));
                tv.Add(n); tn.Add(n.normalized);
            }
        }
        tv.Add(new Vector3(0f, -0.5f, 0f)); tn.Add(Vector3.down);
        for (int s = 0; s < 8; s++)
        {
            int a = 1 + s, b = 1 + (s + 1) % 8;
            tt.Add(0); tt.Add(b); tt.Add(a); // 顶部扇（绕序朝外）
            for (int r = 1; r <= 2; r++)
            {
                int a0 = 1 + (r - 1) * 8 + s, b0 = 1 + (r - 1) * 8 + (s + 1) % 8;
                int a1 = 1 + r * 8 + s, b1 = 1 + r * 8 + (s + 1) % 8;
                tt.Add(a0); tt.Add(b0); tt.Add(a1);
                tt.Add(b0); tt.Add(b1); tt.Add(a1);
            }
            int la = 1 + 2 * 8 + s, lb = 1 + 2 * 8 + (s + 1) % 8, bot = tv.Count - 1;
            tt.Add(la); tt.Add(lb); tt.Add(bot); // 底部扇
        }

        Mesh outM = new Mesh();
        outM.name = "SmoothFoliageLowPoly";
        if (cells.Count * tv.Count > 65000) outM.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        List<Vector3> vs = new List<Vector3>(cells.Count * tv.Count);
        List<Vector3> ns = new List<Vector3>(cells.Count * tv.Count);
        List<Vector2> uvs = new List<Vector2>(cells.Count * tv.Count);
        List<int> ts = new List<int>(cells.Count * tt.Count);
        foreach (KeyValuePair<long, Bounds> kv in cells)
        {
            Bounds b = kv.Value;
            Vector3 c = b.center;
            Vector3 size = new Vector3(Mathf.Max(0.68f, b.size.x * 0.5f + 0.35f), Mathf.Max(0.52f, b.size.y * 0.5f + 0.28f), Mathf.Max(0.68f, b.size.z * 0.5f + 0.35f));
            int baseIdx = vs.Count;
            for (int k = 0; k < tv.Count; k++)
            {
                Vector3 u = tv[k];
                vs.Add(c + Vector3.Scale(u, size));
                ns.Add(tn[k]);
                uvs.Add(new Vector2(0.5f, 0.5f));
            }
            for (int k = 0; k < tt.Count; k++) ts.Add(baseIdx + tt[k]);
        }
        outM.SetVertices(vs); outM.SetNormals(ns); outM.SetUVs(0, uvs); outM.SetTriangles(ts, 0);
        outM.RecalculateBounds();
        return outM;
    }

    private void ApplyCars(bool distanceLod, float lodDistance)
    {
        float camZ = 0f;
        bool hasCam = false;
        if (distanceLod)
        {
            if (_cam == null) _cam = Camera.main;
            if (_cam != null) { camZ = _cam.transform.position.z; hasCam = true; }
        }
        int full = 0, proxy = 0;
        for (int i = 0; i < _cars.Count; i++)
        {
            CarEntry e = _cars[i];
            if (e.car == null || e.visual == null || e.proxy == null) continue;
            bool wantProxy = !distanceLod;
            if (distanceLod && hasCam)
            {
                float dz = Mathf.Abs(e.car.transform.position.z - camZ);
                wantProxy = dz > lodDistance;
            }
            bool smoothSingle = (_appliedTier == 2);
            if (wantProxy && smoothSingle && e.proxySingle == null)
                e.proxySingle = BuildSingleProxy(e.car.transform, e.visual, e.fullRenderers);
            bool useSingle = wantProxy && smoothSingle && e.proxySingle != null;
            bool useMulti = wantProxy && !useSingle;

            if (e.visual.gameObject.activeSelf != !wantProxy) e.visual.gameObject.SetActive(!wantProxy);
            if (e.proxy.activeSelf != useMulti) e.proxy.SetActive(useMulti);
            if (e.proxySingle != null && e.proxySingle.activeSelf != useSingle) e.proxySingle.SetActive(useSingle);
            e.applied = wantProxy ? 1 : 0;
            if (wantProxy) proxy++; else full++;
        }
        // 日志限流（2026-12-21）：只在切档、首帧或车数变化且距上次日志 ≥2 s 时打印，避免 0.15 s 一次的 [AILod] 刷屏拖慢 soak I/O。
        bool changed = full != _fullCars || proxy != _proxyCars;
        _proxyCars = proxy;
        _fullCars = full;
        bool due = _appliedTier != _lastLoggedTier || !_logged || (changed && Time.unscaledTime - _lastLogTime >= 2f);
        if (due)
        {
            _logged = true;
            _lastLoggedTier = _appliedTier;
            _lastLogTime = Time.unscaledTime;
            Debug.Log(Marker + " tier=" + _appliedTier + " fullCars=" + full + " proxyCars=" + proxy
                + " proxyMeshTris=" + (_proxyMesh != null ? _proxyMesh.triangles.Length / 3 : 0)
                + (distanceLod ? " distanceLod=" + lodDistance.ToString("F0") + "m" : " allProxy"));
        }
    }

    private static Material FindMat(Renderer[] rends, string goName, string matName)
    {
        for (int i = 0; i < rends.Length; i++)
            if (rends[i] != null && rends[i].sharedMaterial != null && rends[i].name == goName) return rends[i].sharedMaterial;
        for (int i = 0; i < rends.Length; i++)
            if (rends[i] != null && rends[i].sharedMaterial != null && rends[i].sharedMaterial.name == matName) return rends[i].sharedMaterial;
        return rends.Length > 0 && rends[0] != null ? rends[0].sharedMaterial : null;
    }

    // 流畅档单材质顶点色代理：与 4 子材质代理几何完全相同（复用 AddBox/AddWheel），但按材质颜色写入顶点色，
    // 1 个网格 1 个子材质 -> 10 辆 AI 车从 ~40 DC 降到 10 DC。材质配色来自各车原材质 _BaseColor。
    private static GameObject BuildSingleProxy(Transform carRoot, Transform visual, Renderer[] rends)
    {
        Shader sh = Shader.Find("SZDQ/SmoothProxyLit");
        if (sh == null || !sh.isSupported) return BuildProxy(carRoot, visual, rends); // 兜底回退旧代理

        Material paint = FindMat(rends, "EB_Body", "EBDetail_Body");
        Material dark = FindMat(rends, "EB_Body_Dark", "EBDetail_Dark");
        Material shirt = FindMat(rends, "Rider_Shirt", "EBDetail_Shirt");
        Material helmet = FindMat(rends, "Rider_Helmet", "EBDetail_Helmet");
        Color cp = ColOf(paint, new Color(0.3f, 0.33f, 0.36f));
        Color cd = ColOf(dark, new Color(0.08f, 0.09f, 0.10f));
        Color cs = ColOf(shirt, new Color(0.3f, 0.4f, 0.6f));
        Color ch = ColOf(helmet, new Color(0.75f, 0.75f, 0.75f));
        string key = cp.ToString() + "|" + cd.ToString() + "|" + cs.ToString() + "|" + ch.ToString();

        Mesh mesh;
        if (!_singleProxyMeshes.TryGetValue(key, out mesh) || mesh == null)
        {
            List<Vector3> v = new List<Vector3>(); List<int> t = new List<int>(); List<Color> cols = new List<Color>();
            AddColBox(v, t, cols, new Vector3(0f, 0.52f, -0.32f), new Vector3(0.26f, 0.30f, 0.60f), 0f, cp);
            AddColBox(v, t, cols, new Vector3(0f, 0.60f, 0.455f), new Vector3(0.30f, 0.64f, 0.09f), -16f, cp);
            AddColBox(v, t, cols, new Vector3(0f, 0.47f, 0.55f), new Vector3(0.11f, 0.06f, 0.36f), 0f, cp);

            AddColBox(v, t, cols, new Vector3(0f, 0.30f, 0.00f), new Vector3(0.30f, 0.075f, 0.56f), 0f, cd);
            AddColBox(v, t, cols, new Vector3(0f, 0.77f, -0.30f), new Vector3(0.25f, 0.075f, 0.52f), -3f, cd);
            AddColBox(v, t, cols, new Vector3(0f, 0.86f, 0.455f), new Vector3(0.06f, 0.44f, 0.06f), -14f, cd);
            AddColBox(v, t, cols, new Vector3(0f, 1.055f, 0.41f), new Vector3(0.58f, 0.05f, 0.05f), 0f, cd);
            AddColBox(v, t, cols, new Vector3(0f, 0.60f, -0.625f), new Vector3(0.13f, 0.08f, 0.05f), 0f, cd);
            AddColWheel(v, t, cols, new Vector3(0f, 0.21f, 0.55f), 0.21f, 0.045f, cd);
            AddColWheel(v, t, cols, new Vector3(0f, 0.21f, -0.50f), 0.21f, 0.045f, cd);
            AddColBox(v, t, cols, new Vector3(-0.10f, 0.86f, 0.10f), new Vector3(0.115f, 0.115f, 0.38f), -6f, cd);
            AddColBox(v, t, cols, new Vector3(0.10f, 0.86f, 0.10f), new Vector3(0.115f, 0.115f, 0.38f), -6f, cd);
            AddColBox(v, t, cols, new Vector3(-0.11f, 0.54f, 0.26f), new Vector3(0.10f, 0.36f, 0.10f), -10f, cd);
            AddColBox(v, t, cols, new Vector3(0.11f, 0.54f, 0.26f), new Vector3(0.10f, 0.36f, 0.10f), -10f, cd);

            AddColBox(v, t, cols, new Vector3(0f, 1.20f, -0.10f), new Vector3(0.35f, 0.52f, 0.24f), 10f, cs);
            AddColBox(v, t, cols, new Vector3(-0.21f, 1.20f, 0.17f), new Vector3(0.085f, 0.085f, 0.52f), 34f, cs);
            AddColBox(v, t, cols, new Vector3(0.21f, 1.20f, 0.17f), new Vector3(0.085f, 0.085f, 0.52f), 34f, cs);

            AddColBox(v, t, cols, new Vector3(0f, 1.585f, -0.02f), new Vector3(0.215f, 0.235f, 0.235f), 6f, ch);

            mesh = new Mesh();
            mesh.name = "AILodProxySingleMatMesh";
            mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.SetColors(cols);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            _singleProxyMeshes[key] = mesh;
        }
        if (_singleProxyMat == null)
        {
            _singleProxyMat = new Material(sh) { name = "AILodSingleProxyMat" };
            _singleProxyMat.enableInstancing = true;
        }
        GameObject go = new GameObject("VisualLODSingle");
        go.transform.SetParent(carRoot, false);
        go.transform.localPosition = visual.localPosition;
        go.transform.localRotation = visual.localRotation;
        go.transform.localScale = visual.localScale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = _singleProxyMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        go.SetActive(false);
        return go;
    }

    private static Color ColOf(Material m, Color fallback)
    {
        if (m == null) return fallback;
        if (m.HasProperty("_BaseColor")) return m.GetColor("_BaseColor");
        if (m.HasProperty("_Color")) return m.GetColor("_Color");
        return m.color;
    }

    private static void AddColBox(List<Vector3> v, List<int> t, List<Color> cols, Vector3 c, Vector3 s, float pitch, Color col)
    {
        int b = v.Count;
        AddBox(v, t, c, s, pitch);
        for (int i = b; i < v.Count; i++) cols.Add(col);
    }

    private static void AddColWheel(List<Vector3> v, List<int> t, List<Color> cols, Vector3 c, float r, float hw, Color col)
    {
        int b = v.Count;
        AddWheel(v, t, c, r, hw);
        for (int i = b; i < v.Count; i++) cols.Add(col);
    }

    private static GameObject BuildProxy(Transform carRoot, Transform visual, Renderer[] rends)
    {
        if (_proxyMesh == null) _proxyMesh = BuildProxyMesh();
        Material paint = FindMat(rends, "EB_Body", "EBDetail_Body");
        Material dark = FindMat(rends, "EB_Body_Dark", "EBDetail_Dark");
        Material shirt = FindMat(rends, "Rider_Shirt", "EBDetail_Shirt");
        Material helmet = FindMat(rends, "Rider_Helmet", "EBDetail_Helmet");
        if (dark == null) dark = paint;
        if (shirt == null) shirt = paint;
        if (helmet == null) helmet = paint;
        Material[] mats = { paint, dark, shirt, helmet };
        for (int i = 0; i < mats.Length; i++) if (mats[i] != null) mats[i].enableInstancing = GpuInstancingPolicy.Enabled;

        GameObject go = new GameObject("VisualLOD");
        go.transform.SetParent(carRoot, false);
        go.transform.localPosition = visual.localPosition;
        go.transform.localRotation = visual.localRotation;
        go.transform.localScale = visual.localScale;
        MeshFilter mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = _proxyMesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = mats;
        mr.shadowCastingMode = HasShadowCaster(rends)
            ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = true;
        return go;
    }

    private static bool HasShadowCaster(Renderer[] rends)
    {
        for (int i = 0; i < rends.Length; i++)
            if (rends[i] != null && rends[i].shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.On) return true;
        return false;
    }

    // ---------------- 代理网格（共享） ----------------

private static Mesh BuildProxyMesh()
    {
        List<Vector3>[] subV = new List<Vector3>[4];
        List<int>[] subT = new List<int>[4];
        for (int i = 0; i < 4; i++) { subV[i] = new List<Vector3>(); subT[i] = new List<int>(); }

        // --- 车漆（paint）：后车身、前挡板（后倾 16°）、前泥瓦 ---
        AddBox(subV[SubPaint], subT[SubPaint], new Vector3(0f, 0.52f, -0.32f), new Vector3(0.26f, 0.30f, 0.60f), 0f);
        AddBox(subV[SubPaint], subT[SubPaint], new Vector3(0f, 0.60f, 0.455f), new Vector3(0.30f, 0.64f, 0.09f), -16f);
        AddBox(subV[SubPaint], subT[SubPaint], new Vector3(0f, 0.47f, 0.55f), new Vector3(0.11f, 0.06f, 0.36f), 0f);

        // --- 深色件（dark）：踏板、车座、立管、车把、尾灯座、后泥瓦、两轮 ---
        AddBox(subV[SubDark], subT[SubDark], new Vector3(0f, 0.30f, 0.00f), new Vector3(0.30f, 0.075f, 0.56f), 0f);
        AddBox(subV[SubDark], subT[SubDark], new Vector3(0f, 0.77f, -0.30f), new Vector3(0.25f, 0.075f, 0.52f), -3f);
        AddBox(subV[SubDark], subT[SubDark], new Vector3(0f, 0.86f, 0.455f), new Vector3(0.06f, 0.44f, 0.06f), -14f);
        AddBox(subV[SubDark], subT[SubDark], new Vector3(0f, 1.055f, 0.41f), new Vector3(0.58f, 0.05f, 0.05f), 0f);
        AddBox(subV[SubDark], subT[SubDark], new Vector3(0f, 0.60f, -0.625f), new Vector3(0.13f, 0.08f, 0.05f), 0f);
        AddWheel(subV[SubDark], subT[SubDark], new Vector3(0f, 0.21f, 0.55f), 0.21f, 0.045f);
        AddWheel(subV[SubDark], subT[SubDark], new Vector3(0f, 0.21f, -0.50f), 0.21f, 0.045f);
        // 骑手裤腿（深色）：大腿 + 小腿
        AddBox(subV[SubDark], subT[SubDark], new Vector3(-0.10f, 0.86f, 0.10f), new Vector3(0.115f, 0.115f, 0.38f), -6f);
        AddBox(subV[SubDark], subT[SubDark], new Vector3(0.10f, 0.86f, 0.10f), new Vector3(0.115f, 0.115f, 0.38f), -6f);
        AddBox(subV[SubDark], subT[SubDark], new Vector3(-0.11f, 0.54f, 0.26f), new Vector3(0.10f, 0.36f, 0.10f), -10f);
        AddBox(subV[SubDark], subT[SubDark], new Vector3(0.11f, 0.54f, 0.26f), new Vector3(0.10f, 0.36f, 0.10f), -10f);

        // --- 上衣（shirt）：躯干（前倾 10°）+ 双臂（前伸下探 34°）---
        AddBox(subV[SubShirt], subT[SubShirt], new Vector3(0f, 1.20f, -0.10f), new Vector3(0.35f, 0.52f, 0.24f), 10f);
        AddBox(subV[SubShirt], subT[SubShirt], new Vector3(-0.21f, 1.20f, 0.17f), new Vector3(0.085f, 0.085f, 0.52f), 34f);
        AddBox(subV[SubShirt], subT[SubShirt], new Vector3(0.21f, 1.20f, 0.17f), new Vector3(0.085f, 0.085f, 0.52f), 34f);
        // 外卖箱（shirt，仅外卖骑手由 prefab 的 Delivery_Box 控制；代理统一不画箱，保持简单）

        // --- 头盔（helmet）：头部 ---
        AddBox(subV[SubHelmet], subT[SubHelmet], new Vector3(0f, 1.585f, -0.02f), new Vector3(0.215f, 0.235f, 0.235f), 6f);

        Mesh m = new Mesh();
        m.name = "AILodProxyMesh";
        List<Vector3> allV = new List<Vector3>();
        List<int> allT = new List<int>();
        List<int> subStart = new List<int>(4);
        List<int> subCount = new List<int>(4);
        for (int s = 0; s < 4; s++)
        {
            int baseV = allV.Count;
            allV.AddRange(subV[s]);
            subStart.Add(allT.Count);
            subCount.Add(subT[s].Count);
            for (int i = 0; i < subT[s].Count; i++) allT.Add(subT[s][i] + baseV);
        }
        m.SetVertices(allV);
        m.subMeshCount = 4;
        for (int s = 0; s < 4; s++) m.SetTriangles(allT.GetRange(subStart[s], subCount[s]), s);
        m.RecalculateBounds();
        return m;
    }

    /// <summary>盒体；pitchDeg 绕 X 轴俯仰（正值 = 顶部/前方朝 +z 前倾）。</summary>
    private static void AddBox(List<Vector3> v, List<int> t, Vector3 c, Vector3 s, float pitchDeg)
    {
        int b = v.Count;
        float hx = s.x * 0.5f, hy = s.y * 0.5f, hz = s.z * 0.5f;
        float a = pitchDeg * Mathf.Deg2Rad;
        float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
        for (int k = 0; k < 8; k++)
        {
            float ly = ((k & 2) != 0 ? hy : -hy);
            float lz = ((k & 4) != 0 ? hz : -hz);
            float lx = ((k & 1) != 0 ? hx : -hx);
            // 顺序与旧版一致：0(-x,-y,-z) 1(+x,-y,-z) 2(-x,+y,-z) 3(+x,+y,-z) 4(-x,-y,+z) 5(+x,-y,+z) 6(-x,+y,+z) 7(+x,+y,+z)
            float ry = ly * ca - lz * sa;
            float rz = ly * sa + lz * ca;
            v.Add(new Vector3(c.x + lx, c.y + ry, c.z + rz));
        }
        int[] tri =
        {
            0, 2, 1, 2, 3, 1, // -z
            4, 5, 6, 5, 7, 6, // +z
            0, 4, 2, 4, 6, 2, // -x
            1, 3, 5, 3, 7, 5, // +x
            2, 6, 3, 6, 7, 3, // +y
            0, 1, 4, 1, 5, 4  // -y
        };
        for (int i = 0; i < tri.Length; i++) t.Add(b + tri[i]);
    }

    private static void AddWheel(List<Vector3> v, List<int> t, Vector3 c, float r, float halfW)
    {
        const int N = 10;
        int b = v.Count;
        for (int k = 0; k < N; k++)
        {
            float a = k * Mathf.PI * 2f / N;
            float y = c.y + Mathf.Cos(a) * r;
            float z = c.z + Mathf.Sin(a) * r;
            v.Add(new Vector3(c.x - halfW, y, z)); // A_k = b + 2k
            v.Add(new Vector3(c.x + halfW, y, z)); // B_k = b + 2k + 1
        }
        for (int k = 0; k < N; k++)
        {
            int k2 = (k + 1) % N;
            int A0 = b + k * 2, B0 = A0 + 1, A1 = b + k2 * 2, B1 = A1 + 1;
            t.Add(A0); t.Add(A1); t.Add(B1);
            t.Add(A0); t.Add(B1); t.Add(B0);
        }
        // 两侧端面（双面写，避免绕序问题）
        for (int k = 1; k < N - 1; k++)
        {
            int A0 = b, A1 = b + k * 2, A2 = b + (k + 1) * 2;
            t.Add(A0); t.Add(A1); t.Add(A2);
            t.Add(A0); t.Add(A2); t.Add(A1);
            int B0 = b + 1, B1 = B0 + k * 2, B2 = B0 + (k + 1) * 2;
            t.Add(B0); t.Add(B1); t.Add(B2);
            t.Add(B0); t.Add(B2); t.Add(B1);
        }
    }
}
