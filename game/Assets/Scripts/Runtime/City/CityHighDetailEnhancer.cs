using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// P8.1c · 城市模式高模/高细节增强（独立附加模块，不改动 CityModeDirector 的场景生成）：
///   1) 立面/人行道贴图升级：1024px 立面 albedo+emission、细节铺装（Resources/City/city_facade_* / city_pavement_*）；
///   2) 行道树替换：隐藏原 96 面低模叶球，按同一条路线/同一种子重建 554 棵高模树 + 终点广场 6 棵
///      （锥形树干+主枝+次枝+ 232 片 alpha 裁切叶片/棵，按路线每 120m 分块合并交给视锥剔除）；
///   3) 近景街墙立面增强：按相机 92m 流式生成真实几何窗台/窗套/竖梃、空调外机、阳台挑板与栏杆、
///      楼层腰线、底层店面立柱；原低模网格不删除，只叠加近景几何；
///   4) 终点白石洲广场软装：花池绿篱、长椅、垃圾桶、入口矮桩、广场灯，补 04 机位广场偏空。
/// 非城市模式或资源缺失时安静退化；对外只读状态供日志与复验脚本核对。
/// </summary>
[DefaultExecutionOrder(650)]
public sealed class CityHighDetailEnhancer : MonoBehaviour
{
    public static CityHighDetailEnhancer Instance { get; private set; }

    public bool Applied { get; private set; }
    public int TexturesUpgraded { get; private set; }
    public int TreesRebuilt { get; private set; }
    public int LeavesBuilt { get; private set; }
    public int TreeTriangles { get; private set; }
    public int TreeChunks { get; private set; }
    public int PlazaTreesBuilt { get; private set; }
    public int PlazaPropsBuilt { get; private set; }
    public int ReliefBlocksTotal { get; private set; }
    public int ActiveReliefBlocks { get; private set; }
    public int ReliefTriangles { get; private set; }
    public string LastError { get; private set; }

    private const float ReliefRadiusM = 92f;
    private const int LeavesPerTree = 232;
    private const float TreeChunkM = 120f;

    private bool _done;
    private float _nextScan;
    private float _deadline;
    private float _enteredCityAt = -1f;
    private GameObject _appliedRootGo;
    private float _nextReliefCheck;
    private Vector3 _lastReliefCam;

    private Transform _root;
    private Transform _reliefRoot;
    private Mesh _reliefTrimMesh;
    private Mesh _reliefFrameMesh;
    private Mesh _reliefAcMesh;
    private Material _matTrim;
    private Material _matFrame;
    private Material _matAc;
    private readonly List<BlockDesc> _blocks = new List<BlockDesc>();
    private int _reliefBuilds;

    private sealed class BlockDesc
    {
        public Vector3 front;
        public Vector3 tan;
        public Vector3 nFront;
        public float width;
        public float height;
        public int kind; // 0 tower, 1 residential, 2 commercial
        public uint seed;
    }

    private sealed class MeshBuf
    {
        public readonly List<Vector3> V = new List<Vector3>();
        public readonly List<Vector3> N = new List<Vector3>();
        public readonly List<Vector2> U = new List<Vector2>();
        public readonly List<int> T = new List<int>();

        public int VertCount { get { return V.Count; } }
        public int TriCount { get { return T.Count / 3; } }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2 ua, Vector2 ub, Vector2 uc)
        {
            int i = V.Count;
            V.Add(a); V.Add(b); V.Add(c);
            N.Add(na); N.Add(nb); N.Add(nc);
            U.Add(ua); U.Add(ub); U.Add(uc);
            T.Add(i); T.Add(i + 1); T.Add(i + 2);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd,
            Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            int i = V.Count;
            V.Add(a); V.Add(b); V.Add(c); V.Add(d);
            N.Add(na); N.Add(nb); N.Add(nc); N.Add(nd);
            U.Add(ua); U.Add(ub); U.Add(uc); U.Add(ud);
            T.Add(i); T.Add(i + 1); T.Add(i + 2);
            T.Add(i); T.Add(i + 2); T.Add(i + 3);
        }

        public Mesh ToMesh(string name)
        {
            Mesh m = new Mesh();
            m.name = name;
            if (V.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(V);
            m.SetNormals(N);
            m.SetUVs(0, U);
            m.SetTriangles(T, 0);
            m.RecalculateBounds();
            return m;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        // r8 修复：与 CityShopfrontEnhancer 同源——从主菜单进 City 也应享受 1024px 立面贴图与高模行道树；
        // 仅在 City 激活后开始 150s 超时计时，M0 模式永不触发、对 soak 零影响。
        if (Instance != null) return;
        GameObject go = new GameObject("[CityHighDetailEnhancer]");
        DontDestroyOnLoad(go);
        go.AddComponent<CityHighDetailEnhancer>();
    }

    private void Awake()
    {
        Instance = this;
        _deadline = 0f;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_reliefTrimMesh != null) Destroy(_reliefTrimMesh);
        if (_reliefFrameMesh != null) Destroy(_reliefFrameMesh);
        if (_reliefAcMesh != null) Destroy(_reliefAcMesh);
    }

    private void Update()
    {
        CityModeDirector inst = CityModeDirector.Instance;
        bool inCity = inst != null && inst.Active && inst.World != null && inst.World.root != null;
        if (!inCity)
        {
            _enteredCityAt = -1f;
            return;
        }
        if (Applied && _appliedRootGo != null && inst.World.root != _appliedRootGo)
        {
            Applied = false;
            _done = false;
            _blocks.Clear();
            _reliefBuilds = 0;
        }
        if (!_done)
        {
            if (_enteredCityAt < 0f) _enteredCityAt = Time.realtimeSinceStartup;
            _deadline = _enteredCityAt + 150f;
            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + 0.25f;
            if (TryApply())
            {
                _appliedRootGo = inst.World.root;
                return;
            }
            if (Time.realtimeSinceStartup > _deadline)
            {
                _done = true;
                if (string.IsNullOrEmpty(LastError)) LastError = "timeout waiting for City_World";
                Debug.LogWarning("[CityHD] 高模增强未生效：" + LastError);
            }
            return;
        }
        if (Applied) UpdateRelief(false);
    }

    public bool TryApply()
    {
        if (Applied) return true;
        CityModeDirector inst = CityModeDirector.Instance;
        if (inst == null || !inst.Active || inst.World == null || inst.World.root == null || inst.Data == null) return false;
        _root = inst.World.root.transform;
        if (_root.Find("City_Mesh_ground") == null) return false;
        try
        {
            UpgradeTextures();
            BuildTrees(inst);
            BuildBlockTable(inst);
            CreateReliefObjects();
            UpdateRelief(true);
            Applied = true;
            _done = true;
            Debug.Log("[CityHD] 城市高模增强已应用：textures=" + TexturesUpgraded
                + " trees=" + TreesRebuilt + " plazaTrees=" + PlazaTreesBuilt + " treeChunks=" + TreeChunks
                + " leaves=" + LeavesBuilt + " treeTris=" + TreeTriangles
                + " plazaProps=" + PlazaPropsBuilt
                + " blocks=" + ReliefBlocksTotal + " reliefTris=" + ReliefTriangles
                + " activeBlocks=" + ActiveReliefBlocks);
        }
        catch (Exception e)
        {
            LastError = e.GetType().Name + ": " + e.Message;
            _done = true;
            Debug.LogWarning("[CityHD] 高模增强失败（保留原场景）：" + LastError);
        }
        return Applied;
    }

    // ------------------------------------------------------------------ textures
    private void UpgradeTextures()
    {
        int n = 0;
        n += UpgradeFacade("City_Mesh_facadeTower", "tower", new Color(0.96f, 1.0f, 1.10f), 0.32f, 0.08f);
        n += UpgradeFacade("City_Mesh_facadeRes", "residential", new Color(1.16f, 0.98f, 0.80f), 0.16f, 0f);
        n += UpgradeFacade("City_Mesh_facadeComm", "commercial", new Color(1.12f, 0.96f, 0.76f), 0.24f, 0.03f);
        n += UpgradePavement("City_Mesh_walk", "City/city_pavement_walk", "City_Sidewalk_HD", 0.22f);
        n += UpgradePavement("City_Mesh_ground", "City/city_pavement_ground", "City_Ground_HD", 0.10f);
        TexturesUpgraded = n;
    }

    private int UpgradeFacade(string objName, string kind, Color emissionColor, float smoothness, float metallic)
    {
        Transform t = _root.Find(objName);
        if (t == null) return 0;
        MeshRenderer mr = t.GetComponent<MeshRenderer>();
        if (mr == null) return 0;
        Texture2D alb = Resources.Load<Texture2D>("City/city_facade_" + kind + "_albedo");
        Texture2D emi = Resources.Load<Texture2D>("City/city_facade_" + kind + "_emission");
        if (alb == null) return 0;
        Material m = CloneSourceMat(mr.sharedMaterial, "City_Facade_" + kind + "_HD");
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
        if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", alb);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", alb);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (emi != null)
        {
            m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", emi);
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emissionColor);
        }
        mr.sharedMaterial = m;
        return 1;
    }

    private int UpgradePavement(string objName, string resPath, string matName, float smoothness)
    {
        Transform t = _root.Find(objName);
        if (t == null) return 0;
        MeshRenderer mr = t.GetComponent<MeshRenderer>();
        if (mr == null) return 0;
        Texture2D tex = Resources.Load<Texture2D>(resPath);
        if (tex == null) return 0;
        Material m = CloneSourceMat(mr.sharedMaterial, matName);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
        if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        mr.sharedMaterial = m;
        return 1;
    }

    private static Material CloneSourceMat(Material src, string name)
    {
        Material m;
        if (src != null)
        {
            m = new Material(src);
        }
        else
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            m = new Material(sh);
        }
        m.name = name;
        return m;
    }

    // ------------------------------------------------------------------ high detail trees
    private void BuildTrees(CityModeDirector inst)
    {
        Transform tf = _root.Find("City_Mesh_foliage");
        Transform tt = _root.Find("City_Mesh_trunk");
        MeshRenderer oldFoliage = tf != null ? tf.GetComponent<MeshRenderer>() : null;
        MeshRenderer oldTrunk = tt != null ? tt.GetComponent<MeshRenderer>() : null;
        if (oldFoliage == null)
        {
            LastError = "City_Mesh_foliage missing";
            return;
        }
        Texture2D leafTex = Resources.Load<Texture2D>("City/city_leaf_palette");
        Texture2D barkTex = Resources.Load<Texture2D>("City/city_bark");
        if (leafTex == null || barkTex == null)
        {
            LastError = "tree textures missing";
            return;
        }
        leafTex.wrapMode = TextureWrapMode.Clamp;
        barkTex.wrapMode = TextureWrapMode.Repeat;

        Material barkMat = CloneSourceMat(oldTrunk != null ? oldTrunk.sharedMaterial : oldFoliage.sharedMaterial, "City_HD_Bark");
        Material leafMat = CloneSourceMat(oldFoliage.sharedMaterial, "City_HD_Leaves");
        SetupSolidMat(barkMat, Color.white, 0.08f, 0f, barkTex);
        SetupSolidMat(leafMat, Color.white, 0.22f, 0f, leafTex);
        if (leafMat.HasProperty("_Cull")) leafMat.SetFloat("_Cull", 0f);
        // 叶片用 alpha 裁切出真实叶形轮廓（URP Lit _ALPHATEST_ON），配合双面渲染。
        if (leafMat.HasProperty("_AlphaClip")) leafMat.SetFloat("_AlphaClip", 1f);
        if (leafMat.HasProperty("_Cutoff")) leafMat.SetFloat("_Cutoff", 0.45f);
        leafMat.EnableKeyword("_ALPHATEST_ON");
        leafMat.SetOverrideTag("RenderType", "TransparentCutout");
        leafMat.renderQueue = 2450;

        // 按路线 s 每 120m 分块合并（原先 554 棵全并成两张网格，视锥外也被整份提交 GPU；
        // 分块后交给 Unity 视锥剔除，实测仍保持同样外观，远景块不参与绘制）。
        SortedDictionary<int, MeshBuf[]> chunks = new SortedDictionary<int, MeshBuf[]>();
        CityRouteData data = inst.Data;
        uint seed = 20261219u;
        int treeIdx = 0;
        int leafCount = 0;
        for (float s = 12f; s <= data.Total - 12f; s += 14f)
        {
            // 2026-12-19 X-04（录屏审查后补）：折点（转角）前后 9 m 不栽高模行道树——旧版只按 14 m 等距撒，
            // 会把树种在路口转角的人行道扇形里，追尾镜头过弯时树干正挡在镜头前（s≈206 处实测）。
            {
                int nv = 1; float dVert = 999f;
                for (int vi = 1; vi + 1 < data.Points.Count; vi++)
                {
                    float dv = Mathf.Abs(s - data.Cum[vi]);
                    if (dv < dVert) { dVert = dv; nv = vi; }
                }
                float turn = 0f;
                if (nv >= 1 && nv + 1 < data.Points.Count)
                {
                    Vector2 ta = data.Points[nv] - data.Points[nv - 1], tb = data.Points[nv + 1] - data.Points[nv];
                    turn = Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(ta.x, ta.y) * Mathf.Rad2Deg, Mathf.Atan2(tb.x, tb.y) * Mathf.Rad2Deg));
                }
                if (dVert < 9f && turn > 15f) { treeIdx++; continue; }
            }
            CitySample sm = data.Sample(s);
            float side = (treeIdx % 2 == 0) ? 1f : -1f;
            float lat = side * (7.55f + Hash01(seed + (uint)treeIdx * 17u) * 0.35f);
            Vector2 p2 = sm.pos + sm.right * lat;
            float scale = 0.85f + Hash01(seed + (uint)treeIdx * 31u) * 0.35f;
            MeshBuf[] cb = GetTreeChunk(chunks, Mathf.FloorToInt(s / TreeChunkM));
            AddHighDetailTree(cb[0], cb[1], new Vector3(p2.x, 0f, p2.y), scale, (uint)treeIdx, ref leafCount);
            treeIdx++;
        }
        if (treeIdx == 0) return;

        // 终点广场（白石洲 B 口）补 6 棵同款高模树：地铁口占 +right 侧，开阔侧在 -right；
        // 校核点：t 沿终点切线（终点收口街墙在 t=17.5m），lat 沿 right（±25m 广场内）。
        CitySample endS = data.Sample(data.Total);
        Vector3 endT = new Vector3(endS.tangent.x, 0f, endS.tangent.y).normalized;
        Vector3 endR = new Vector3(endS.right.x, 0f, endS.right.y).normalized;
        Vector3 endO = new Vector3(endS.pos.x, 0f, endS.pos.y);
        float[,] plazaTrees =
        {
            { 4.2f, -15.4f, 1.02f }, { 11.0f, -14.0f, 1.10f },
            { 5.6f, -22.0f, 0.94f }, { 12.2f, -21.4f, 1.04f },
            { 3.0f, 21.8f, 0.95f }, { 11.6f, 22.0f, 1.00f },
        };
        for (int i = 0; i < plazaTrees.GetLength(0); i++)
        {
            Vector3 p = endO + endT * plazaTrees[i, 0] + endR * plazaTrees[i, 1];
            MeshBuf[] cb = GetTreeChunk(chunks, Mathf.FloorToInt((data.Total + plazaTrees[i, 0]) / TreeChunkM));
            AddHighDetailTree(cb[0], cb[1], p, plazaTrees[i, 2], (uint)(8000 + i), ref leafCount);
        }
        PlazaTreesBuilt = plazaTrees.GetLength(0);

        int barkTrisTotal = 0, leafTrisTotal = 0;
        foreach (KeyValuePair<int, MeshBuf[]> kv in chunks)
        {
            string suffix = kv.Key.ToString("000");
            MeshBuf cb0 = kv.Value[0], cb1 = kv.Value[1];
            if (cb0.TriCount > 0)
                CreateMeshObject("City_HD_Trunks_" + suffix, cb0.ToMesh("City_HD_Trunks_" + suffix), barkMat, false); // r9HD_Final7：树干与树冠统一关阴影投射，削减 cinema 双级联 DC 峰值
            if (cb1.TriCount > 0)
                CreateMeshObject("City_HD_Foliage_" + suffix, cb1.ToMesh("City_HD_Foliage_" + suffix), leafMat, false); // r9e：多簇树冠关阴影投射、保树干阴影，削减双级联批次
            barkTrisTotal += cb0.TriCount;
            leafTrisTotal += cb1.TriCount;
        }
        TreeChunks = chunks.Count;
        // 只隐藏原低模树的两个渲染器，不删除对象，保留统计与兜底。
        oldFoliage.enabled = false;
        if (oldTrunk != null) oldTrunk.enabled = false;

        TreesRebuilt = treeIdx;
        LeavesBuilt = leafCount;
        TreeTriangles = barkTrisTotal + leafTrisTotal;
        Debug.Log("[CityHD] 高模行道树已替换：trees=" + treeIdx + " plazaTrees=" + PlazaTreesBuilt
            + " chunks=" + TreeChunks + " leaves=" + leafCount
            + " tris=" + TreeTriangles + " (foliageTris=" + leafTrisTotal + " barkTris=" + barkTrisTotal + ")");
        BuildPlazaDressing(inst);
    }

    private static MeshBuf[] GetTreeChunk(SortedDictionary<int, MeshBuf[]> chunks, int idx)
    {
        MeshBuf[] bufs;
        if (!chunks.TryGetValue(idx, out bufs))
        {
            bufs = new MeshBuf[] { new MeshBuf(), new MeshBuf() };
            chunks[idx] = bufs;
        }
        return bufs;
    }

    // ------------------------------------------------------------------ 终点广场软装（补 W-ART-18「04 广场偏空」）
    private void BuildPlazaDressing(CityModeDirector inst)
    {
        CitySample endS = inst.Data.Sample(inst.Data.Total);
        Vector3 T = new Vector3(endS.tangent.x, 0f, endS.tangent.y).normalized;
        Vector3 R = new Vector3(endS.right.x, 0f, endS.right.y).normalized;
        Vector3 O = new Vector3(endS.pos.x, 0f, endS.pos.y);
        Quaternion rotT = Quaternion.LookRotation(T, Vector3.up);

        Material matConc = CloneRootMat("City_Mesh_curb", "City_HD_PlazaConcrete");
        Material matBench = CloneRootMat("City_Mesh_bench", "City_HD_PlazaBench");
        Material matMetal = CloneRootMat("City_Mesh_metal", "City_HD_PlazaMetal");
        Material matHedge = CloneRootMat("City_Mesh_green", "City_HD_PlazaHedge");
        Material matLamp = CloneRootMat("City_Mesh_lampHead", "City_HD_PlazaLamp");
        if (matHedge != null)
        {
            if (matHedge.HasProperty("_BaseColor")) matHedge.SetColor("_BaseColor", new Color(0.16f, 0.33f, 0.14f));
            if (matHedge.HasProperty("_Smoothness")) matHedge.SetFloat("_Smoothness", 0.10f);
        }

        MeshBuf conc = new MeshBuf();
        MeshBuf wood = new MeshBuf();
        MeshBuf metal = new MeshBuf();
        MeshBuf hedge = new MeshBuf();
        MeshBuf lamps = new MeshBuf();
        int props = 0;

        // 3 组花池 + 修剪绿篱（开阔侧 -R，沿 T 方向成排）
        float[] planterT = { 3.4f, 8.4f, 13.0f };
        float planterLat = -18.4f;
        for (int i = 0; i < planterT.Length; i++)
        {
            Vector3 c = O + T * planterT[i] + R * planterLat;
            AddBox(conc, c + Vector3.up * 0.275f, new Vector3(0.95f, 0.55f, 2.2f), rotT);
            AddBox(hedge, c + Vector3.up * 0.77f, new Vector3(0.74f, 0.44f, 1.98f), rotT);
            AddBox(conc, c + Vector3.up * 0.56f, new Vector3(1.02f, 0.06f, 2.26f), rotT);
            props++;
        }
        // 2 张带靠背长椅 + 2 个垃圾桶（靠 -R 一侧，面向广场中心）
        float[] benchT = { 5.9f, 11.2f };
        for (int i = 0; i < benchT.Length; i++)
        {
            Vector3 c = O + T * benchT[i] + R * (-12.9f);
            AddBox(wood, c + Vector3.up * 0.46f, new Vector3(0.46f, 0.08f, 1.9f), rotT);
            AddBox(wood, c + Vector3.up * 0.76f - R * 0.21f, new Vector3(0.07f, 0.46f, 1.9f), rotT);
            AddBox(metal, c + Vector3.up * 0.22f + T * 0.78f, new Vector3(0.08f, 0.44f, 0.12f), rotT);
            AddBox(metal, c + Vector3.up * 0.22f - T * 0.78f, new Vector3(0.08f, 0.44f, 0.12f), rotT);
            props++;
        }
        float[] binT = { 7.4f, 9.8f };
        for (int i = 0; i < binT.Length; i++)
        {
            Vector3 c = O + T * binT[i] + R * (-12.6f);
            AddBox(metal, c + Vector3.up * 0.42f, new Vector3(0.42f, 0.84f, 0.42f), rotT);
            AddBox(metal, c + Vector3.up * 0.86f, new Vector3(0.46f, 0.05f, 0.46f), rotT);
            props++;
        }
        // 广场入口一排矮桩（沿 T=1.2m，lat -24..-8，避开中央非机动车道）
        for (float lat = -24f; lat <= -8.5f; lat += 2.2f)
        {
            Vector3 c = O + T * 1.2f + R * lat;
            AddBox(conc, c + Vector3.up * 0.30f, new Vector3(0.16f, 0.60f, 0.16f), rotT);
            AddBox(metal, c + Vector3.up * 0.62f, new Vector3(0.21f, 0.06f, 0.21f), rotT);
            props++;
        }
        // 2 盏广场灯（-R 侧两角，灯臂朝广场中心 +R）
        float[] lampT = { 2.0f, 14.5f };
        float lampLat = -23.6f;
        for (int i = 0; i < lampT.Length; i++)
        {
            Vector3 baseP = O + T * lampT[i] + R * lampLat;
            AddBox(metal, baseP + Vector3.up * 2.45f, new Vector3(0.10f, 4.9f, 0.10f), rotT);
            Vector3 armDir = (R * 1.35f + Vector3.up * 0.0f).normalized;
            Vector3 armMid = baseP + Vector3.up * 4.86f + armDir * 0.68f;
            AddBox(metal, armMid, new Vector3(0.075f, 0.075f, 1.36f), Quaternion.LookRotation(armDir, Vector3.up));
            Vector3 headP = baseP + Vector3.up * 4.82f + armDir * 1.36f;
            AddBox(lamps, headP, new Vector3(0.42f, 0.11f, 0.22f), rotT);
            props++;
        }

        if (conc.TriCount > 0)
        {
            CreateMeshObject("City_HD_PlazaConcrete", conc.ToMesh("City_HD_PlazaConcrete"), matConc, true);
            CreateMeshObject("City_HD_PlazaHedge", hedge.ToMesh("City_HD_PlazaHedge"), matHedge, true);
            CreateMeshObject("City_HD_PlazaBench", wood.ToMesh("City_HD_PlazaBench"), matBench, true);
            CreateMeshObject("City_HD_PlazaMetal", metal.ToMesh("City_HD_PlazaMetal"), matMetal, true);
            CreateMeshObject("City_HD_PlazaLamps", lamps.ToMesh("City_HD_PlazaLamps"), matLamp, false);
        }
        PlazaPropsBuilt = props;
    }

    private Material CloneRootMat(string meshName, string matName)
    {
        Transform t = _root.Find(meshName);
        Material src = (t != null) ? t.GetComponent<Renderer>()?.sharedMaterial : null;
        return CloneSourceMat(src, matName);
    }

    private static void SetupSolidMat(Material m, Color baseColor, float smoothness, float metallic, Texture2D tex)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
        if (m.HasProperty("_Color")) m.SetColor("_Color", baseColor);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (tex != null)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }
        if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);
        m.DisableKeyword("_EMISSION");
    }

    private void CreateMeshObject(string name, Mesh mesh, Material mat, bool shadows)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(_root, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        mr.receiveShadows = true;
    }

    private static void AddHighDetailTree(MeshBuf bark, MeshBuf leaves, Vector3 p, float scale, uint idx, ref int leafCount)
    {
        float yaw = Hash01(idx * 2654435761u + 3u) * Mathf.PI * 2f;
        Vector3 dirXZ = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
        Vector3 lean = dirXZ * (0.04f + 0.06f * Hash01(idx * 2246822519u + 5u)) * scale;

        // 树干：根径 0.23m → 胸径 0.15m → 分叉处 0.10m，五环渐变
        Vector3[] tc = new Vector3[5];
        tc[0] = p + Vector3.up * 0.02f;
        tc[1] = p + Vector3.up * (0.20f * scale);
        tc[2] = p + Vector3.up * (1.05f * scale) + lean * 0.25f;
        tc[3] = p + Vector3.up * (1.90f * scale) + lean * 0.65f;
        tc[4] = p + Vector3.up * (2.68f * scale) + lean;
        float[] tr = { 0.235f * scale, 0.175f * scale, 0.150f * scale, 0.126f * scale, 0.102f * scale };
        AddTube(bark, tc, tr, 8, 2f, 0f, 1.3f);

        // 树冠 5 团叶簇（相对树根，单位：m @ scale=1）
        Vector3[] lobeOff =
        {
            new Vector3(0.00f, 4.02f, 0.00f),
            new Vector3(0.86f, 3.62f, 0.44f),
            new Vector3(-0.78f, 3.70f, -0.52f),
            new Vector3(0.48f, 3.55f, -0.80f),
            new Vector3(-0.52f, 3.66f, 0.78f),
        };
        float[] lrx = { 1.50f, 1.05f, 1.08f, 0.95f, 0.96f };
        float[] lry = { 1.18f, 0.86f, 0.88f, 0.78f, 0.80f };
        int[] lcount = { 88, 38, 38, 34, 34 };
        float yaw2 = Hash01(idx * 3266489917u + 9u) * Mathf.PI * 2f;
        float cy2 = Mathf.Cos(yaw2), sy2 = Mathf.Sin(yaw2);
        Vector3[] lobeC = new Vector3[5];
        for (int l = 0; l < 5; l++)
        {
            Vector3 o = lobeOff[l];
            float ox = o.x * cy2 - o.z * sy2;
            float oz = o.x * sy2 + o.z * cy2;
            lobeC[l] = p + new Vector3(ox, o.y, oz) * scale;
        }

        // 主枝：树干顶/上部 → 5 团叶簇中心偏下
        Vector3 trunkTop = tc[4];
        Vector3 trunkLow = tc[3];
        for (int l = 0; l < 5; l++)
        {
            Vector3 start = (l == 0 ? trunkTop : Vector3.Lerp(trunkLow, trunkTop, 0.35f + 0.15f * l)) - Vector3.up * (0.10f * l);
            Vector3 end = lobeC[l] - Vector3.up * (0.22f * scale);
            Vector3 mid = (start + end) * 0.5f + Vector3.up * (0.14f * scale) + (end - start) * 0.08f;
            Vector3[] bc = { start, mid, end };
            float br = l == 0 ? 0.085f : 0.070f;
            float[] brad = { br * scale, br * 0.62f * scale, br * 0.30f * scale };
            AddTube(bark, bc, brad, 6, 1.5f, 0.4f, 1.1f);
        }
        // 次枝：每团叶簇 1~2 根，末端伸向树冠外缘
        for (int l = 1; l < 5; l++)
        {
            uint h = idx * 747796405u + (uint)l * 2891336453u + 17u;
            float a = Hash01(h) * Mathf.PI * 2f;
            float rr = 0.55f + 0.35f * Hash01(h + 31u);
            Vector3 outDir = new Vector3(Mathf.Cos(a), 0.35f + 0.35f * Hash01(h + 47u), Mathf.Sin(a)).normalized;
            Vector3 s0 = Vector3.Lerp(trunkTop, lobeC[l], 0.55f);
            Vector3 e0 = lobeC[l] + outDir * (rr * lrx[l] * scale);
            Vector3[] tw = { s0, (s0 + e0) * 0.5f + Vector3.up * (0.10f * scale), e0 };
            float[] twr = { 0.040f * scale, 0.028f * scale, 0.013f * scale };
            AddTube(bark, tw, twr, 5, 1f, 0.6f, 1.0f);
        }

        // 叶片：每团按比例在椭球壳内分布，朝外生长；每片 4 顶点 2 三角形（材质双面）
        for (int l = 0; l < 5; l++)
        {
            int cnt = l == 4 ? Mathf.Max(0, LeavesPerTree - (lcount[0] + lcount[1] + lcount[2] + lcount[3])) : lcount[l];
            uint baseH = idx * 2654435761u + (uint)l * 977u + 23u;
            for (int k = 0; k < cnt; k++)
            {
                uint h = baseH + (uint)k * 7919u;
                float u1 = Hash01(h + 1u), u2 = Hash01(h + 2u), u3 = Hash01(h + 3u), u4 = Hash01(h + 4u), u5 = Hash01(h + 5u), u6 = Hash01(h + 6u);
                float z = 2f * u1 - 1f;
                float phi = 6.2831853f * u2;
                float xy = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
                float dx = xy * Mathf.Cos(phi);
                float dy = z;
                float dz = xy * Mathf.Sin(phi);
                float frac = 0.56f + 0.50f * Mathf.Pow(u3, 0.55f);
                Vector3 pos = lobeC[l] + new Vector3(dx * lrx[l] * frac, dy * lry[l] * frac, dz * lrx[l] * frac) * scale;
                // 椭球外法线
                Vector3 n = new Vector3(dx / lrx[l], dy / lry[l], dz / lrx[l]).normalized;
                Vector3 ln = (n + Vector3.up * 0.32f + new Vector3(u4 - 0.5f, u5 - 0.5f, u6 - 0.5f) * 0.55f).normalized;
                Vector3 refV = Mathf.Abs(ln.y) > 0.90f ? Vector3.forward : Vector3.up;
                Vector3 t1 = Vector3.Cross(ln, refV).normalized;
                Vector3 t2 = Vector3.Cross(ln, t1);
                float ang = u5 * 6.2831853f;
                Vector3 axis = (t1 * Mathf.Cos(ang) + t2 * Mathf.Sin(ang)).normalized;
                Vector3 sd = Vector3.Cross(ln, axis).normalized;
                float len = (0.40f + 0.24f * u4) * scale;
                float wid = len * (0.48f + 0.14f * u6);
                Vector3 baseP = pos - axis * (len * 0.5f);
                Vector3 tipP = pos + axis * (len * 0.5f);
                Vector3 leftP = pos - sd * (wid * 0.5f) + ln * (wid * 0.10f);
                Vector3 rightP = pos + sd * (wid * 0.5f) + ln * (wid * 0.10f);
                int band = ((int)(u6 * 7.99f)) & 3;
                float v0 = band * 0.25f + 0.012f, v1 = v0 + 0.226f, vm = (v0 + v1) * 0.5f;
                leaves.Tri(baseP, leftP, tipP, ln, ln, ln, new Vector2(0.5f, v0), new Vector2(0.02f, vm), new Vector2(0.5f, v1));
                leaves.Tri(baseP, tipP, rightP, ln, ln, ln, new Vector2(0.5f, v0), new Vector2(0.5f, v1), new Vector2(0.98f, vm));
                leafCount++;
            }
        }
    }

    private static void AddTube(MeshBuf b, Vector3[] c, float[] rad, int sides, float uRep, float vStart, float vScale)
    {
        int n = c.Length;
        if (n < 2) return;
        Vector3 overall = (c[n - 1] - c[0]);
        if (overall.sqrMagnitude < 1e-6f) return;
        Vector3 axis0 = overall.normalized;
        Vector3 refV = Mathf.Abs(Vector3.Dot(axis0, Vector3.up)) > 0.92f ? Vector3.forward : Vector3.up;
        Vector3 bx = Vector3.Cross(axis0, refV).normalized;
        Vector3 bz = Vector3.Cross(axis0, bx).normalized;

        float[] cum = new float[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + (c[i] - c[i - 1]).magnitude;

        // 每个环的顶点
        Vector3[,] vs = new Vector3[n, sides];
        Vector3[,] ns = new Vector3[n, sides];
        for (int i = 0; i < n; i++)
        {
            for (int s = 0; s < sides; s++)
            {
                float a = 6.2831853f * s / sides;
                Vector3 radial = bx * Mathf.Cos(a) + bz * Mathf.Sin(a);
                vs[i, s] = c[i] + radial * rad[i];
                ns[i, s] = radial;
            }
        }
        for (int i = 0; i < n - 1; i++)
        {
            float v0 = vStart + cum[i] / vScale;
            float v1 = vStart + cum[i + 1] / vScale;
            for (int s = 0; s < sides; s++)
            {
                int s2 = (s + 1) % sides;
                float u0 = s / (float)sides * uRep;
                float u1 = (s + 1) / (float)sides * uRep;
                Vector3 a = vs[i, s], b2 = vs[i, s2], c2 = vs[i + 1, s2], d = vs[i + 1, s];
                Vector3 na = ns[i, s], nb = ns[i, s2], nc = ns[i + 1, s2], nd = ns[i + 1, s];
                b.Quad(a, b2, c2, d, na, nb, nc, nd,
                    new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1));
            }
        }
    }

    private static float Hash01(uint x)
    {
        x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
        return (x & 0x00ffffff) / 16777216f;
    }

    // ------------------------------------------------------------------ facade relief blocks
    private void BuildBlockTable(CityModeDirector inst)
    {
        _blocks.Clear();
        CityRouteData data = inst.Data;
        uint wallSeed = 20261219u;
        int id = 0;
        for (int sideIdx = 0; sideIdx < 2; sideIdx++)
        {
            int side = sideIdx == 0 ? -1 : 1;
            int blockIdx = 0;
            float sCursor = 14f;
            float sWallEnd = side > 0 ? data.Total - 24f : data.Total - 5f;
            while (sCursor < sWallEnd)
            {
                uint h0 = wallSeed + (uint)(sideIdx * 7919 + blockIdx * 131);
                float hs = Hash01(h0);
                bool village = sCursor > data.Total - 950f;
                float width = village ? 7.0f + hs * 3.2f : 9.0f + hs * 5.2f;
                float sMid = sCursor + width * 0.5f;
                float gapPhase = Hash01(h0 + 77u);
                bool specialGap = Mathf.Abs(sMid - 620f) < 13f || Mathf.Abs(sMid - 7160f) < 22f;
                bool rawGap = (blockIdx % 8 == 4) || gapPhase < 0.06f;
                bool lowKiosk = rawGap && !specialGap;
                bool gap = specialGap;
                if (!gap)
                {
                    CitySample sm = data.Sample(sMid);
                    Vector3 tanV = new Vector3(sm.tangent.x, 0f, sm.tangent.y);
                    Vector3 rightV = new Vector3(sm.right.x, 0f, sm.right.y);
                    float h1 = Hash01(h0 + 211u);
                    float h2 = Hash01(h0 + 503u);
                    float h3 = Hash01(h0 + 887u);
                    float innerLat = lowKiosk ? 14.0f : (village ? 13.05f + h1 * 0.9f : 13.15f + h1 * 2.2f);
                    float depth = lowKiosk ? 4.8f : (village ? 8.0f + h2 * 2.6f : 9.0f + h2 * 5.0f);
                    float height;
                    if (lowKiosk) height = 4.35f;
                    else if (village) height = 11.0f + h2 * 10.5f;
                    else if (h3 > 0.86f) height = 21.0f + h2 * 13.0f;
                    else height = 7.6f + h3 * 10.5f;
                    Vector3 frontCenter = new Vector3(sm.pos.x, 0f, sm.pos.y) + rightV * (side * innerLat);
                    Vector3 fcL = frontCenter - tanV * (width * 0.5f);
                    Vector3 fcR = frontCenter + tanV * (width * 0.5f);
                    CityQuery cqC = data.Query(frontCenter.x, frontCenter.z);
                    bool bendClash = cqC.dist < innerLat - 2.2f
                        || data.Query(fcL.x, fcL.z).dist < 8.4f
                        || data.Query(fcR.x, fcR.z).dist < 8.4f;
                    if (!bendClash && !lowKiosk && height > 5.2f)
                    {
                        float pick = Hash01(h0 + 1201u);
                        int kind;
                        if (village) kind = pick < 0.62f ? 1 : 2;
                        else kind = pick < 0.38f ? 0 : (pick < 0.68f ? 2 : 1);
                        Vector3 outward = rightV * side;
                        BlockDesc b = new BlockDesc();
                        b.front = frontCenter;
                        b.tan = tanV;
                        b.nFront = -outward;
                        b.width = width;
                        b.height = height;
                        b.kind = kind;
                        b.seed = h0;
                        _blocks.Add(b);
                    }
                    id++;
                }
                sCursor += width + (village ? 0.20f : 0.35f);
                blockIdx++;
            }
        }
        // 终点收口街墙 4 块（与 CityModeDirector 的 capLat/capH 一致）
        {
            CitySample capS = data.Sample(data.Total);
            Vector3 capT = new Vector3(capS.tangent.x, 0f, capS.tangent.y);
            Vector3 capR = new Vector3(capS.right.x, 0f, capS.right.y);
            Vector3 capO = new Vector3(capS.pos.x, 0f, capS.pos.y);
            float[] capLat = { -20.25f, -6.75f, 6.75f, 20.25f };
            float[] capH = { 13.5f, 17.5f, 14.5f, 19.0f };
            for (int i = 0; i < capLat.Length; i++)
            {
                uint ch = wallSeed + (uint)(9100 + i * 37);
                BlockDesc b = new BlockDesc();
                b.front = capO + capT * 17.5f + capR * capLat[i];
                b.tan = capR;
                b.nFront = -capT;
                b.width = 13.5f;
                b.height = capH[i];
                b.kind = i % 2 == 0 ? 1 : 2;
                b.seed = ch;
                _blocks.Add(b);
            }
        }
        ReliefBlocksTotal = _blocks.Count;
    }

    private void CreateReliefObjects()
    {
        Material srcTrim = null, srcFrame = null, srcAc = null;
        Transform tcurb = _root.Find("City_Mesh_curb");
        Transform tmetal = _root.Find("City_Mesh_metal");
        if (tcurb != null) { MeshRenderer r = tcurb.GetComponent<MeshRenderer>(); if (r != null) srcTrim = r.sharedMaterial; }
        if (tmetal != null) { MeshRenderer r = tmetal.GetComponent<MeshRenderer>(); if (r != null) srcFrame = r.sharedMaterial; }
        srcAc = srcTrim;

        _matTrim = CloneSourceMat(srcTrim, "City_HD_Trim");
        SetupSolidMat(_matTrim, new Color(0.62f, 0.58f, 0.52f), 0.18f, 0f, null);
        _matFrame = CloneSourceMat(srcFrame, "City_HD_Frame");
        SetupSolidMat(_matFrame, new Color(0.20f, 0.22f, 0.26f), 0.46f, 0.35f, null);
        _matAc = CloneSourceMat(srcAc, "City_HD_AC");
        SetupSolidMat(_matAc, new Color(0.76f, 0.75f, 0.71f), 0.24f, 0.05f, null);

        GameObject rootGo = new GameObject("City_HD_FacadeRelief");
        rootGo.transform.SetParent(_root, false);
        _reliefRoot = rootGo.transform;
        _reliefTrimMesh = CreateReliefRenderer("Relief_Trim", _matTrim);
        _reliefFrameMesh = CreateReliefRenderer("Relief_Frame", _matFrame);
        _reliefAcMesh = CreateReliefRenderer("Relief_AC", _matAc);
    }

    private Mesh CreateReliefRenderer(string name, Material mat)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(_reliefRoot, false);
        Mesh m = new Mesh();
        m.name = "City_HD_" + name;
        m.indexFormat = IndexFormat.UInt32;
        m.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = m;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off; // r9e：立面浮雕在建筑阴影内，关阴影投射保留 receiveShadows 省批次
        mr.receiveShadows = true;
        return m;
    }

    private void UpdateRelief(bool force)
    {
        if (_reliefRoot == null) return;
        Camera cam = Camera.main;
        if (cam == null) cam = FindObjectOfType<Camera>();
        if (cam == null) return;
        Vector3 cp = cam.transform.position;
        cp.y = 0f;
        if (!force)
        {
            if (Time.unscaledTime < _nextReliefCheck) return;
            _nextReliefCheck = Time.unscaledTime + 0.20f;
            if ((cp - _lastReliefCam).sqrMagnitude < 9f) return;
        }
        _lastReliefCam = cp;
        RebuildRelief(cp);
    }

    private void RebuildRelief(Vector3 cp)
    {
        MeshBuf trim = new MeshBuf();
        MeshBuf frame = new MeshBuf();
        MeshBuf ac = new MeshBuf();
        int active = 0;
        float r2 = ReliefRadiusM * ReliefRadiusM;
        for (int i = 0; i < _blocks.Count; i++)
        {
            BlockDesc b = _blocks[i];
            Vector3 a = b.front - b.tan * (b.width * 0.5f);
            float t = Mathf.Clamp01(Vector3.Dot(cp - a, b.tan) / b.width);
            Vector3 closest = a + b.tan * (t * b.width);
            Vector3 d = closest - cp;
            if (d.x * d.x + d.z * d.z > r2) continue;
            BuildBlockRelief(b, trim, frame, ac);
            active++;
        }
        ApplyReliefMesh(_reliefTrimMesh, trim);
        ApplyReliefMesh(_reliefFrameMesh, frame);
        ApplyReliefMesh(_reliefAcMesh, ac);
        ActiveReliefBlocks = active;
        ReliefTriangles = trim.TriCount + frame.TriCount + ac.TriCount;
        _reliefBuilds++;
        if (_reliefBuilds <= 3 || _reliefBuilds % 40 == 0)
            Debug.Log("[CityHD] 近景立面几何：" + active + " 栋 / tris=" + ReliefTriangles + " (trim=" + trim.TriCount + " frame=" + frame.TriCount + " ac=" + ac.TriCount + ")");
    }

    private static void ApplyReliefMesh(Mesh mesh, MeshBuf buf)
    {
        if (mesh == null) return;
        mesh.Clear();
        if (buf.VertCount == 0) return;
        if (buf.VertCount > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(buf.V);
        mesh.SetNormals(buf.N);
        mesh.SetUVs(0, buf.U);
        mesh.SetTriangles(buf.T, 0);
        mesh.RecalculateBounds();
    }

    private static void BuildBlockRelief(BlockDesc b, MeshBuf trim, MeshBuf frame, MeshBuf ac)
    {
        Quaternion rot = Quaternion.LookRotation(b.tan, Vector3.up);
        float hw = b.width * 0.5f;
        float uBase = 0.13f;
        float fx0, fx1, fy0, fy1;
        if (b.kind == 0) { fx0 = 0.170f; fx1 = 0.830f; fy0 = 0.225f; fy1 = 0.815f; }
        else if (b.kind == 1) { fx0 = 0.245f; fx1 = 0.755f; fy0 = 0.265f; fy1 = 0.790f; }
        else { fx0 = 0.105f; fx1 = 0.895f; fy0 = 0.205f; fy1 = 0.770f; }

        // 底层店面立柱：每开间一根，轻微突出橱窗面（橱窗面在 nFront*0.12）
        int bays = Mathf.Max(1, Mathf.RoundToInt(b.width / 4.3f));
        for (int j = 0; j <= bays; j++)
        {
            float tj = -hw + (b.width * j) / bays;
            if (j == 0) tj += 0.09f;
            if (j == bays) tj -= 0.09f;
            Vector3 c = WallPoint(b, tj, 2.26f, 0.165f);
            AddBox(frame, c, new Vector3(0.20f, 4.22f, 0.17f), rot);
        }

        // 楼层腰线（住宅/商业）
        if (b.kind != 0)
        {
            for (int r = 2; r <= 40; r++)
            {
                float yb = -0.02f + (r + fy0) * 2f;
                float yt = -0.02f + (r + fy1) * 2f;
                if (yt > b.height - 0.15f) break;
                float beltY = -0.02f + r * 2f + 0.02f;
                if (beltY < 4.50f || beltY > b.height - 0.2f) continue;
                Vector3 c = WallPoint(b, 0f, beltY, 0.045f);
                AddBox(trim, c, new Vector3(0.10f, 0.085f, b.width - 0.16f), rot);
            }
        }

        // 幕墙竖向铝翅（塔楼）
        if (b.kind == 0)
        {
            int c0 = Mathf.FloorToInt(uBase * 8f);
            int c1 = Mathf.CeilToInt((uBase + b.width / 12f) * 8f);
            for (int c = c0; c <= c1; c++)
            {
                float tb = (c - uBase * 8f) * 1.5f;
                if (tb < 0.10f || tb > b.width - 0.10f) continue;
                Vector3 cpt = WallPoint(b, tb - hw, (4.56f + b.height) * 0.5f, 0.075f);
                AddBox(frame, cpt, new Vector3(0.14f, Mathf.Max(0.2f, b.height - 4.56f), 0.07f), rot);
            }
        }

        int cStart = Mathf.FloorToInt(uBase * 8f + 0.11f / 1.5f) - 1;
        int cEnd = Mathf.CeilToInt(uBase * 8f + b.width / 1.5f);
        for (int r = 2; r <= 40; r++)
        {
            float yb = -0.02f + (r + fy0) * 2f;
            float yt = -0.02f + (r + fy1) * 2f;
            if (yt > b.height - 0.15f) break;
            if (yb < 4.50f) continue;
            for (int c = cStart; c <= cEnd; c++)
            {
                // 坐标原点从墙左端 fL 换算到墙中心 frontCenter（t ∈ [-hw, +hw]）
                float t0 = ((c + fx0) - uBase * 8f) * 1.5f - hw;
                float t1 = ((c + fx1) - uBase * 8f) * 1.5f - hw;
                if (t1 < -hw + 0.12f) continue;
                if (t0 > hw - 0.12f) continue;
                float ta = Mathf.Max(t0, -hw + 0.10f);
                float tb = Mathf.Min(t1, hw - 0.10f);
                if (tb - ta < 0.32f) continue;
                float tc = (ta + tb) * 0.5f;
                float tw = tb - ta;
                float th = yt - yb;
                float yc = (yb + yt) * 0.5f;
                uint hh = b.seed + (uint)(r * 197 + c * 53 + 7);

                // 窗台（所有类型）
                AddBox(trim, WallPoint(b, tc, yb - 0.045f, 0.080f), new Vector3(0.17f, 0.075f, tw + 0.22f), rot);

                if (b.kind == 1 || b.kind == 2)
                {
                    // 窗套上沿与两侧
                    AddBox(trim, WallPoint(b, tc, yt + 0.045f, 0.045f), new Vector3(0.09f, 0.065f, tw + 0.18f), rot);
                    AddBox(frame, WallPoint(b, tc - tw * 0.5f - 0.035f, yc, 0.040f), new Vector3(0.075f, th, 0.065f), rot);
                    AddBox(frame, WallPoint(b, tc + tw * 0.5f + 0.035f, yc, 0.040f), new Vector3(0.075f, th, 0.065f), rot);
                }
                else
                {
                    // 塔楼窗两侧细竖梃
                    AddBox(frame, WallPoint(b, tc - tw * 0.5f - 0.030f, yc, 0.055f), new Vector3(0.095f, th + 0.08f, 0.050f), rot);
                    AddBox(frame, WallPoint(b, tc + tw * 0.5f + 0.030f, yc, 0.055f), new Vector3(0.095f, th + 0.08f, 0.050f), rot);
                }

                // 住宅阳台
                if (b.kind == 1 && Hash01(hh + 19u) > 0.70f)
                {
                    float slabY = yb - 0.30f;
                    float bw = tw + 0.66f;
                    float bd = 0.86f;
                    AddBox(trim, WallPoint(b, tc, slabY, bd * 0.5f), new Vector3(bd, 0.12f, bw), rot);
                    float railY = slabY + 0.06f + 1.00f;
                    AddBox(frame, WallPoint(b, tc, railY, bd - 0.03f), new Vector3(0.055f, 0.06f, bw), rot);
                    AddBox(frame, WallPoint(b, tc, slabY + 0.52f, bd - 0.03f), new Vector3(0.045f, 0.045f, bw), rot);
                    AddBox(frame, WallPoint(b, tc - bw * 0.5f + 0.03f, slabY + 0.53f, bd * 0.5f), new Vector3(bd, 0.055f, 0.055f), rot);
                    AddBox(frame, WallPoint(b, tc + bw * 0.5f - 0.03f, slabY + 0.53f, bd * 0.5f), new Vector3(bd, 0.055f, 0.055f), rot);
                }

                // 空调外机
                float acProb = b.kind == 1 ? 0.58f : (b.kind == 2 ? 0.72f : 2f);
                if (Hash01(hh + 101u) > acProb)
                {
                    float sideSign = Hash01(hh + 131u) > 0.5f ? 1f : -1f;
                    float at = tc + sideSign * (tw * 0.5f + 0.46f);
                    if (at - 0.42f < -hw + 0.12f || at + 0.42f > hw - 0.12f) at = tc;
                    float ay = Mathf.Max(yb - 0.52f, 4.70f);
                    if (ay + 0.28f < b.height - 0.12f)
                        AddBox(ac, WallPoint(b, at, ay, 0.18f), new Vector3(0.34f, 0.52f, 0.78f), rot);
                }
            }
        }
    }

    private static Vector3 WallPoint(BlockDesc b, float t, float y, float depth)
    {
        return b.front + b.tan * t + b.nFront * depth + Vector3.up * y;
    }

    private static void AddBox(MeshBuf b, Vector3 center, Vector3 size, Quaternion rot)
    {
        Vector3 half = size * 0.5f;
        Vector3 ax = rot * Vector3.right;
        Vector3 ay = rot * Vector3.up;
        Vector3 az = rot * Vector3.forward;
        Vector3[] corners = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            float sx = (i & 1) == 0 ? -1f : 1f;
            float sy = (i & 2) == 0 ? -1f : 1f;
            float sz = (i & 4) == 0 ? -1f : 1f;
            corners[i] = center + ax * (half.x * sx) + ay * (half.y * sy) + az * (half.z * sz);
        }
        Vector2 u0 = new Vector2(0f, 0f), u1 = new Vector2(0f, 1f), u2 = new Vector2(1f, 1f), u3 = new Vector2(1f, 0f);
        // six faces with outward normals, matching CityModeDirector.AddBox
        Face(b, corners[0], corners[1], corners[3], corners[2], -ax, u0, u1, u2, u3);
        Face(b, corners[5], corners[4], corners[6], corners[7], ax, u0, u1, u2, u3);
        Face(b, corners[4], corners[5], corners[1], corners[0], -ay, u0, u1, u2, u3);
        Face(b, corners[2], corners[3], corners[7], corners[6], ay, u0, u1, u2, u3);
        Face(b, corners[4], corners[0], corners[2], corners[6], -az, u0, u1, u2, u3);
        Face(b, corners[1], corners[5], corners[7], corners[3], az, u0, u1, u2, u3);
    }

    private static void Face(MeshBuf b, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n, Vector2 u0, Vector2 u1, Vector2 u2, Vector2 u3)
    {
        b.Tri(p0, p1, p2, n, n, n, u0, u1, u2);
        b.Tri(p0, p2, p3, n, n, n, u0, u2, u3);
    }
}