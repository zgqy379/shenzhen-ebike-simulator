using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// r9 城中村扩展店招与门牌/市井横幅增强（独立附加层，绝不改动原 16 开间图集与其 UV 映射）：
///   - 新增 32 列竖式侧挂灯箱图集 city_shopfronts_ext32.png（32 种原 16 列之外的新店招词条；与原 16 列叠加后共 48 种店招词条）；
///   - 新增 8x8 门牌与市井横幅图集 city_plates_banners.png（32 个深圳城中村蓝底白字门牌 + 32 条市井横幅）；
///   - 全部侧招合并为 1 个 MeshRenderer（仅 +1 DC），门牌+横幅合并为 1 个 MeshRenderer（仅 +1 DC），共仅 +2 DC；
///   - 只在 City 模式激活时挂到 cm.World.root 下，M0 模式下不生成，避免影响 M0 玩法与 M0 耐久碰撞检查；
///   - 正反双面独立 UV 正读，无镜像字。
/// </summary>
public sealed class CityStreetShopExtEnhancer : MonoBehaviour
{
    private const string RootName = "City_Shopfront_Ext32_Root";
    public static bool Applied { get; private set; }
    public static int VerticalSignQuads { get; private set; }
    public static int PlateBannerQuads { get; private set; }

    private GameObject _spawnedRoot;
    private Transform _boundWorldRoot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        GameObject go = new GameObject("[CityStreetShopExtEnhancer]");
        DontDestroyOnLoad(go);
        go.AddComponent<CityStreetShopExtEnhancer>();
    }

    private float _nextScan;

    private void Update()
    {
        if (Time.unscaledTime < _nextScan) return;
        _nextScan = Time.unscaledTime + 0.5f;

        CityModeDirector cm = CityModeDirector.Instance;
        bool ready = cm != null && cm.Active && cm.World != null && cm.World.root != null && cm.Data != null
                     && cm.Data.Total > 100f;
        if (!ready)
        {
            if (_spawnedRoot != null) Destroy(_spawnedRoot);
            _spawnedRoot = null;
            _boundWorldRoot = null;
            Applied = false;
            return;
        }
        Transform wroot = cm.World.root.transform;
        if (_spawnedRoot != null && _boundWorldRoot == wroot) return;

        TryBuild(cm, wroot);
    }

    private void TryBuild(CityModeDirector cm, Transform wroot)
    {
        if (wroot.Find(RootName) != null)
        {
            _spawnedRoot = wroot.Find(RootName).gameObject;
            _boundWorldRoot = wroot;
            Applied = true;
            return;
        }

        Texture2D texSigns = Resources.Load<Texture2D>("City/city_shopfronts_ext32");
        Texture2D texPlates = Resources.Load<Texture2D>("City/city_plates_banners");
        if (texSigns == null || texPlates == null)
        {
            Debug.LogWarning("[CityShopExt] 扩展图集 Resources 未找到，跳过：signs=" + (texSigns != null) + " plates=" + (texPlates != null));
            return;
        }

        _spawnedRoot = new GameObject(RootName);
        _spawnedRoot.transform.SetParent(wroot, false);
        _boundWorldRoot = wroot;

        CityRouteData d = cm.Data;
        float total = d.Total;
        float groundY = 0.045f;

        // ---------- 1. 竖式侧挂外挑灯箱（合并成 1 个 Mesh / 1 DC） ----------
        List<Vector3> sv = new List<Vector3>();
        List<Vector2> suv = new List<Vector2>();
        List<int> st = new List<int>();
        int signCount = 0;
        int idx = 0;
        for (float s = 48f; s < total - 50f; s += 19.5f)
        {
            // 左右交替悬挂 + 每 5 个一组两侧同时出现，形成街巷两侧自然密度
            bool both = (idx % 5 == 3);
            if (both)
            {
                AddHangingSign(d, s, 1f, groundY, idx, sv, suv, st);
                AddHangingSign(d, s + 4.5f, -1f, groundY, idx + 7, sv, suv, st);
                signCount += 2;
            }
            else
            {
                float side = (idx % 2 == 0) ? 1f : -1f;
                AddHangingSign(d, s, side, groundY, idx, sv, suv, st);
                signCount++;
            }
            idx++;
        }

        Mesh signMesh = new Mesh();
        signMesh.name = "City_ShopExt_Signs_MergedMesh";
        signMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        signMesh.SetVertices(sv); signMesh.SetUVs(0, suv); signMesh.SetTriangles(st, 0);
        signMesh.RecalculateNormals(); signMesh.RecalculateBounds();

        GameObject signsGo = new GameObject("City_ShopExt_Signs_32Cols");
        signsGo.transform.SetParent(_spawnedRoot.transform, false);
        signsGo.AddComponent<MeshFilter>().sharedMesh = signMesh;
        MeshRenderer smr = signsGo.AddComponent<MeshRenderer>();
        smr.sharedMaterial = MakeAtlasMat("City_ShopExt_Signs_Mat", texSigns, 0.52f);
        smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        smr.receiveShadows = true;

        // ---------- 2. 蓝底白字门牌与市井横幅（合并成 1 个 Mesh / 1 DC） ----------
        List<Vector3> pv = new List<Vector3>();
        List<Vector2> puv = new List<Vector2>();
        List<int> pt = new List<int>();
        int pbCount = 0;
        int pIdx = 0;
        // 门牌：每 27m 两侧贴墙各挂一块（每隔 3 个只做单侧，更像真实门牌）
        for (float s = 36f; s < total - 40f; s += 27f)
        {
            for (int sideI = 0; sideI < 2; sideI++)
            {
                if (sideI == 1 && (pIdx % 3 == 0)) continue;
                float side = sideI == 0 ? 1f : -1f;
                int plateCell = (pIdx * 7 + sideI * 13) % 32; // 0..31 门牌格
                float yP = groundY + 2.28f + ((pIdx % 3) * 0.04f);
                AddWallPlate(d, s + sideI * 8.3f, side, yP, 0.72f, 0.36f, plateCell, 8, pv, puv, pt);
                pbCount++;
            }
            pIdx++;
        }
        // 市井横幅：每 41m 两侧各挂一条（横跨门头上方的市井红布/告示）
        int bIdx = 0;
        for (float s = 62f; s < total - 60f; s += 41f)
        {
            for (int sideI = 0; sideI < 2; sideI++)
            {
                if (sideI == 1 && (bIdx % 2 == 1)) continue;
                float side = sideI == 0 ? 1f : -1f;
                int bannerCell = 32 + ((bIdx * 11 + sideI * 5) % 32); // 32..63 横幅格
                float yB = groundY + 3.02f;
                AddWallPlate(d, s + sideI * 16.7f, side, yB, 2.16f, 1.08f, bannerCell, 8, pv, puv, pt);
                pbCount++;
            }
            bIdx++;
        }

        Mesh plateMesh = new Mesh();
        plateMesh.name = "City_PlateBanner_MergedMesh";
        plateMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        plateMesh.SetVertices(pv); plateMesh.SetUVs(0, puv); plateMesh.SetTriangles(pt, 0);
        plateMesh.RecalculateNormals(); plateMesh.RecalculateBounds();

        GameObject plateGo = new GameObject("City_PlateBanner_Merged");
        plateGo.transform.SetParent(_spawnedRoot.transform, false);
        plateGo.AddComponent<MeshFilter>().sharedMesh = plateMesh;
        MeshRenderer pmr = plateGo.AddComponent<MeshRenderer>();
        pmr.sharedMaterial = MakeAtlasMat("City_PlateBanner_Mat", texPlates, 0.22f);
        pmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pmr.receiveShadows = true;

        VerticalSignQuads = signCount;
        PlateBannerQuads = pbCount;
        Applied = true;
        Debug.Log("[CityShopExt] 扩展城中村店招与门牌已应用：新增竖式灯箱图集列数=32（合计可见词条 16+32=48） 侧招块数=" + signCount
            + " 门牌与横幅块数=" + pbCount + " 新增DC=2 点光新增=0");
    }

    private static Material MakeAtlasMat(string name, Texture2D tex, float emissionStrength)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material m = new Material(sh);
        m.name = name;
        m.color = Color.white;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.32f);
        m.EnableKeyword("_EMISSION");
        if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", tex);
        if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", new Color(0.58f, 0.54f, 0.48f) * emissionStrength * 2f);
        m.enableInstancing = true;
        return m;
    }

    private static void AddQuadDoubleSided(List<Vector3> vs, List<Vector2> uvs, List<int> ts,
        Vector3 center, Vector3 viewerRight, Vector3 up, float w, float h, float u0, float v0, float u1, float v1)
    {
        Vector3 hw = viewerRight * (w * 0.5f), hh = up * (h * 0.5f);
        Vector2 uvBL = new Vector2(u0, v0), uvBR = new Vector2(u1, v0), uvTR = new Vector2(u1, v1), uvTL = new Vector2(u0, v1);
        // 正面（朝 -forward 的读者看，viewerRight 已定义其右手方向）
        AddSingleQuad(vs, uvs, ts, center - hw - hh, center + hw - hh, center + hw + hh, center - hw + hh, uvBL, uvBR, uvTR, uvTL);
        // 背面（对面读者右手为 -viewerRight）
        AddSingleQuad(vs, uvs, ts, center + hw - hh, center - hw - hh, center - hw + hh, center + hw + hh, uvBL, uvBR, uvTR, uvTL);
    }

    private static void AddSingleQuad(List<Vector3> vs, List<Vector2> uvs, List<int> ts,
        Vector3 bl, Vector3 br, Vector3 tr, Vector3 tl, Vector2 uvBL, Vector2 uvBR, Vector2 uvTR, Vector2 uvTL)
    {
        int b = vs.Count;
        vs.Add(bl); vs.Add(br); vs.Add(tr); vs.Add(tl);
        uvs.Add(uvBL); uvs.Add(uvBR); uvs.Add(uvTR); uvs.Add(uvTL);
        ts.Add(b); ts.Add(b + 1); ts.Add(b + 2);
        ts.Add(b); ts.Add(b + 2); ts.Add(b + 3);
    }

    private static void AddHangingSign(CityRouteData d, float s, float side, float groundY, int seedIdx,
        List<Vector3> vs, List<Vector2> uvs, List<int> ts)
    {
        if (s < 8f || s > d.Total - 8f) return;
        CitySample sm = d.Sample(s);
        // 挂在两侧人行道外沿（lat≈±12.0m），外挑灯箱板面水平长边沿 right 方向伸出，正反两面法线沿路线切向（骑车迎面正读）
        Vector2 p2 = sm.pos + sm.right * (side * 11.95f);
        float yc = groundY + 3.55f + ((seedIdx * 7) % 5) * 0.26f;
        Vector3 center = new Vector3(p2.x, yc, p2.y);
        Vector3 fwd = new Vector3(sm.tangent.x, 0f, sm.tangent.y).normalized;
        Vector3 rightWorld = Vector3.Cross(Vector3.up, fwd).normalized; // 朝 +fwd 看时的右手方向
        float u0 = (float)(seedIdx % 32) / 32f;
        float u1 = u0 + 1f / 32f;
        // 正面：读者从起点朝终点看（视线 +fwd），看到法线为 -fwd 的面；其右手方向就是 rightWorld
        AddSingleQuad(vs, uvs, ts,
            center - rightWorld * 0.33f - Vector3.up * 1.32f,
            center + rightWorld * 0.33f - Vector3.up * 1.32f,
            center + rightWorld * 0.33f + Vector3.up * 1.32f,
            center - rightWorld * 0.33f + Vector3.up * 1.32f,
            new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u1, 1f), new Vector2(u0, 1f));
        // 背面：对面读者视线为 -fwd，其右手方向是 -rightWorld
        AddSingleQuad(vs, uvs, ts,
            center + rightWorld * 0.33f - Vector3.up * 1.32f,
            center - rightWorld * 0.33f - Vector3.up * 1.32f,
            center - rightWorld * 0.33f + Vector3.up * 1.32f,
            center + rightWorld * 0.33f + Vector3.up * 1.32f,
            new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u1, 1f), new Vector2(u0, 1f));
    }

    private static void AddWallPlate(CityRouteData d, float s, float side, float yCenter, float w, float h, int cellIndex, int gridCols,
        List<Vector3> vs, List<Vector2> uvs, List<int> ts)
    {
        if (s < 8f || s > d.Total - 8f) return;
        CitySample sm = d.Sample(s);
        Vector2 p2 = sm.pos + sm.right * (side * 12.20f);
        Vector3 center = new Vector3(p2.x, yCenter, p2.y);
        Vector3 fwd = new Vector3(sm.tangent.x, 0f, sm.tangent.y).normalized;
        Vector3 rightWorld = Vector3.Cross(Vector3.up, fwd).normalized;
        // 墙面读者从路心朝该侧墙面看：视线方向约为 +side*rightWorld，读者右手方向 = side>0 时朝 +fwd，side<0 时朝 -fwd
        Vector3 viewerRight = side > 0f ? fwd : -fwd;

        int r = cellIndex / gridCols, c = cellIndex % gridCols;
        float cellUv = 1f / gridCols;
        // 留 2% UV 内缩防跨格 bleeding
        float pad = cellUv * 0.025f;
        float u0 = c * cellUv + pad, u1 = (c + 1) * cellUv - pad;
        float v1 = 1f - r * cellUv - pad, v0 = v1 - cellUv + pad * 2f;
        v0 = 1f - (r + 1) * cellUv + pad;
        AddSingleQuad(vs, uvs, ts,
            center - viewerRight * (w * 0.5f) - Vector3.up * (h * 0.5f),
            center + viewerRight * (w * 0.5f) - Vector3.up * (h * 0.5f),
            center + viewerRight * (w * 0.5f) + Vector3.up * (h * 0.5f),
            center - viewerRight * (w * 0.5f) + Vector3.up * (h * 0.5f),
            new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1));
    }
}
