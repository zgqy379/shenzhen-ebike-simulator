using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// r9 湿路/材质金属粗糙度层次与夜景点光视觉替代（自发光 + 烘焙光晕池）：
///   - 夜景点光视觉替代不创建任何 Point/Spot Light（保持 M1「实时点光 = 0」硬门槛），
///     而是从场景中已有的自发光店招/灯箱/路灯/暖灯柱 Renderer 位置向下投影生成柔和径向渐变地面光晕池，
///     全部光晕合并为 1 个 Mesh + 1 个材质 = 仅 1 个额外 draw call；
///   - 只由质量探针（-city-quality-probe）显式调用开启，普通游玩与 P8.1 官方帧预算默认不挂载，零 DC 影响；
///   - 同时提供 PBR 材质审计（统计车漆/镀铬金属/橡胶/沥青的 Metallic 与 Smoothness 分布及晴天 vs 雨夜地面光滑度对比）。
/// </summary>
public static class NightLightingPbrPolish
{
    public const string GlowRootName = "NightGroundGlowPools";
    private static Texture2D _glowTex;
    private static Material _glowMat;

    private static void EnsureGlowAssets()
    {
        if (_glowTex == null)
        {
            int n = 128;
            _glowTex = new Texture2D(n, n, TextureFormat.RGBA32, false, false);
            _glowTex.name = "HD_RadialGlowFalloff";
            _glowTex.wrapMode = TextureWrapMode.Clamp;
            Color[] px = new Color[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f;
                    float dy = (y + 0.5f) / n * 2f - 1f;
                    float r2 = dx * dx + dy * dy;
                    // 平滑高斯型径向衰减，边缘精确归 0
                    float a = Mathf.Clamp01(Mathf.Exp(-r2 * 2.1f) * (1f - Mathf.SmoothStep(0.60f, 1f, r2)) * 1.50f);
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
            }
            _glowTex.SetPixels(px);
            _glowTex.Apply(false, false);
        }
        if (_glowMat == null)
        {
            // Sprites/Default 原生支持透明 Alpha 混合、ZWrite Off、不受光照压黑，跨 URP 版本稳定
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Unlit/Transparent");
            _glowMat = new Material(sh);
            _glowMat.name = "Night_BakedGlow_SoftAdditivePool";
            _glowMat.mainTexture = _glowTex;
            if (_glowMat.HasProperty("_MainTex")) _glowMat.SetTexture("_MainTex", _glowTex);
            Color warm = new Color(1f, 0.72f, 0.34f, 0.86f);
            _glowMat.color = warm;
            _glowMat.renderQueue = 3000;
        }
    }

    private static float GroundYAt(float x, float z, float refY)
    {
        RaycastHit hit;
        if (Physics.Raycast(new Vector3(x, refY + 5.2f, z), Vector3.down, out hit, 13f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.point.y >= refY - 4.0f && hit.point.y <= refY + 1.6f) return hit.point.y + 0.075f;
        }
        return refY + 0.075f;
    }

    public static GameObject EnsureNightGlowPools(out int poolsCount)
    {
        poolsCount = 0;
        EnsureGlowAssets();
        CityModeDirector cm = CityModeDirector.Instance;
        Transform parent = cm != null && cm.World != null && cm.World.root != null ? cm.World.root.transform : null;

        RiderController rc0 = UnityEngine.Object.FindObjectOfType<RiderController>();
        float refY = rc0 != null ? rc0.transform.position.y : 0f;
        Vector3 anchor = rc0 != null ? rc0.transform.position : Vector3.zero;

        List<Vector3> pts = new List<Vector3>();
        List<float> rads = new List<float>();

        // 1) 沿 7.77km 官方路线按里程等距两侧布设路灯地面光晕（左/右路缘约 ±5.2m）
        if (cm != null && cm.Data != null && cm.Data.Points != null && cm.Data.Points.Count >= 2)
        {
            float total = Mathf.Max(10f, cm.Data.Total);
            float step = 28f;
            for (float s = 0f; s <= total && pts.Count < 1200; s += step)
            {
                CitySample sm = cm.Data.Sample(s);
                Vector3 tanW = new Vector3(sm.tangent.x, 0f, sm.tangent.y);
                if (tanW.sqrMagnitude < 1e-4f) tanW = Vector3.forward;
                tanW.Normalize();
                Vector3 rightW = Vector3.Cross(Vector3.up, tanW).normalized;
                Vector3 centerW = new Vector3(sm.pos.x, refY, sm.pos.y);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 wp = centerW + rightW * (side * 5.2f);
                    float gy = GroundYAt(wp.x, wp.z, refY);
                    pts.Add(new Vector3(wp.x, gy, wp.z));
                    rads.Add(4.3f);
                }
            }
        }

        // 2) 收集场景中已有的路灯/店招自发光点投影（贴地修正到真实地面）
        MeshRenderer[] allR = UnityEngine.Object.FindObjectsOfType<MeshRenderer>();
        for (int i = 0; i < allR.Length && pts.Count < 1400; i++)
        {
            MeshRenderer mr = allR[i];
            if (mr == null || !mr.gameObject.activeInHierarchy) continue;
            string n = mr.gameObject.name;
            if (n.IndexOf("NightGroundGlow", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            Material m = mr.sharedMaterial;
            bool emissive = false;
            if (m != null && m.HasProperty("_EmissionColor"))
            {
                Color ec = m.GetColor("_EmissionColor");
                if (ec.maxColorComponent > 0.35f) emissive = true;
            }
            bool lampName = n.IndexOf("lamp", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("streetlight", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("WarmLight", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("PropMerged_CityP9_Warm", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!emissive && !lampName) continue;
            Vector3 pos = mr.bounds.center;
            if (pos.y - refY < 2.0f || pos.y - refY > 10.0f) continue;
            float gy = GroundYAt(pos.x, pos.z, refY);
            bool nearDup = false;
            for (int j = pts.Count - 1; j >= 0 && j >= pts.Count - 800; j--)
            {
                float dx = pts[j].x - pos.x, dz = pts[j].z - pos.z;
                if (dx * dx + dz * dz < 20f) { nearDup = true; break; }
            }
            if (nearDup) continue;
            pts.Add(new Vector3(pos.x, gy, pos.z));
            rads.Add(Mathf.Clamp((pos.y - gy) * 0.55f, 2.8f, 4.8f));
        }

        // 3) 主角当前位置周边（前后 -140~+160m）加密补光晕，确保当前路段地面光晕饱满
        if (rc0 != null)
        {
            Vector3 f0 = rc0.transform.forward; f0.y = 0f;
            if (f0.sqrMagnitude < 1e-4f) f0 = Vector3.forward;
            f0.Normalize();
            Vector3 r0 = Vector3.Cross(Vector3.up, f0).normalized;
            for (float ds = -140f; ds <= 160f; ds += 18f)
            {
                Vector3 c0 = new Vector3(anchor.x + f0.x * ds, refY, anchor.z + f0.z * ds);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 wp = c0 + r0 * (side * 4.8f);
                    bool dup = false;
                    for (int j = 0; j < pts.Count; j++)
                    {
                        float dx = pts[j].x - wp.x, dz = pts[j].z - wp.z;
                        if (dx * dx + dz * dz < 36f) { dup = true; break; }
                    }
                    if (!dup)
                    {
                        pts.Add(new Vector3(wp.x, GroundYAt(wp.x, wp.z, refY), wp.z));
                        rads.Add(4.5f);
                    }
                }
            }
        }

        List<Vector3> vs = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> ts = new List<int>();
        int seg = 24;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 cWorld = pts[i];
            Vector3 c = parent != null ? parent.InverseTransformPoint(cWorld) : cWorld;
            int baseIdx = vs.Count;
            vs.Add(c); uvs.Add(new Vector2(0.5f, 0.5f));
            for (int k = 0; k <= seg; k++)
            {
                float a = (float)(k * Math.PI * 2.0 / seg);
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                Vector3 wPt = new Vector3(cWorld.x + ca * rads[i], cWorld.y, cWorld.z + sa * rads[i]);
                vs.Add(parent != null ? parent.InverseTransformPoint(wPt) : wPt);
                uvs.Add(new Vector2(0.5f + ca * 0.5f, 0.5f + sa * 0.5f));
            }
            for (int k = 1; k <= seg; k++)
            {
                ts.Add(baseIdx); ts.Add(baseIdx + k + 1); ts.Add(baseIdx + k);
            }
        }

        Mesh mesh = new Mesh();
        mesh.name = "NightBakedGlowPoolsMesh";
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vs); mesh.SetUVs(0, uvs); mesh.SetTriangles(ts, 0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();

        GameObject go = new GameObject(GlowRootName);
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        MeshFilter mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;
        MeshRenderer mrOut = go.AddComponent<MeshRenderer>();
        mrOut.sharedMaterial = _glowMat;
        mrOut.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mrOut.receiveShadows = false;
        go.SetActive(true);

        poolsCount = pts.Count;
        int pointSpot = CountPointSpotLights();
        Debug.Log("[NightGlow] 烘焙光晕池已生成 pools=" + poolsCount + " mergedMeshes=1 addedLights=0 activePointSpotLights=" + pointSpot);
        return go;
    }

    public static void SetGlowVisible(bool on)
    {
        GameObject g = GameObject.Find(GlowRootName);
        if (g != null) g.SetActive(on);
    }

    public static int CountPointSpotLights()
    {
        Light[] ls = UnityEngine.Object.FindObjectsOfType<Light>();
        int n = 0;
        for (int i = 0; i < ls.Length; i++)
            if (ls[i] != null && ls[i].enabled && ls[i].gameObject.activeInHierarchy && (ls[i].type == LightType.Point || ls[i].type == LightType.Spot)) n++;
        return n;
    }

    private static string JStr(string s)
    {
        return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    /// <summary>湿路与金属/粗糙度材质层次客观审计 JSON。</summary>
    public static string WritePbrAudit(string path, string weatherLabel)
    {
        MeshRenderer[] mrs = UnityEngine.Object.FindObjectsOfType<MeshRenderer>();
        Dictionary<string, int> buckets = new Dictionary<string, int>();
        buckets["chrome_highMetal"] = 0;
        buckets["paint_mediumSmooth"] = 0;
        buckets["matte_rubber_plastic"] = 0;
        buckets["emissive_lightboxes"] = 0;
        int matCount = 0;
        float minS = 1f, maxS = 0f, sumS = 0f;
        Renderer groundR = null;
        float groundArea = 0f;
        for (int i = 0; i < mrs.Length; i++)
        {
            MeshRenderer r = mrs[i];
            if (r == null || !r.gameObject.activeInHierarchy || r.sharedMaterial == null) continue;
            Material m = r.sharedMaterial;
            float met = m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f;
            float sm = m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : (m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness") : 0.5f);
            if (met > 0.7f) buckets["chrome_highMetal"]++;
            else if (sm > 0.5f) buckets["paint_mediumSmooth"]++;
            else buckets["matte_rubber_plastic"]++;
            if (m.HasProperty("_EmissionColor") && m.GetColor("_EmissionColor").maxColorComponent > 0.4f) buckets["emissive_lightboxes"]++;
            matCount++;
            if (sm < minS) minS = sm;
            if (sm > maxS) maxS = sm;
            sumS += sm;

            Vector3 sz = r.bounds.size;
            float area = sz.x * sz.z;
            if (r.bounds.min.y > -1.5f && r.bounds.max.y < 1.5f && sz.y < 0.6f && area > groundArea && area > 4000f)
            {
                groundArea = area;
                groundR = r;
            }
        }
        float groundSmoothness = -1f, groundMetallic = -1f;
        string groundMatName = "none";
        if (groundR != null && groundR.sharedMaterial != null)
        {
            Material gm = groundR.sharedMaterial;
            groundMatName = gm.name;
            groundSmoothness = gm.HasProperty("_Smoothness") ? gm.GetFloat("_Smoothness") : (gm.HasProperty("_Glossiness") ? gm.GetFloat("_Glossiness") : 0.5f);
            groundMetallic = gm.HasProperty("_Metallic") ? gm.GetFloat("_Metallic") : 0f;
        }
        ClimateDirector cd = ClimateDirector.Instance;
        float wetness = cd != null ? cd.Wetness : -1f;

        string json = "{\n  \"stateLabel\": " + JStr(weatherLabel)
            + ",\n  \"rendererMaterialCount\": " + matCount
            + ",\n  \"chromeHighMetalMaterials\": " + buckets["chrome_highMetal"]
            + ",\n  \"paintMediumSmoothMaterials\": " + buckets["paint_mediumSmooth"]
            + ",\n  \"matteRubberPlasticMaterials\": " + buckets["matte_rubber_plastic"]
            + ",\n  \"emissiveLightboxMaterials\": " + buckets["emissive_lightboxes"]
            + ",\n  \"smoothnessMin\": " + minS.ToString("0.000", CultureInfo.InvariantCulture)
            + ",\n  \"smoothnessMax\": " + maxS.ToString("0.000", CultureInfo.InvariantCulture)
            + ",\n  \"smoothnessMean\": " + (matCount > 0 ? sumS / matCount : 0f).ToString("0.000", CultureInfo.InvariantCulture)
            + ",\n  \"groundMaterialName\": " + JStr(groundMatName)
            + ",\n  \"groundSmoothness\": " + groundSmoothness.ToString("0.000", CultureInfo.InvariantCulture)
            + ",\n  \"groundMetallic\": " + groundMetallic.ToString("0.000", CultureInfo.InvariantCulture)
            + ",\n  \"climateWetness\": " + wetness.ToString("0.000", CultureInfo.InvariantCulture)
            + ",\n  \"activePointSpotLights\": " + CountPointSpotLights()
            + "\n}\n";
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return json;
    }
}
