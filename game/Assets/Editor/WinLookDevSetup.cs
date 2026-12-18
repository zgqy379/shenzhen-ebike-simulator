// W1 Windows 端 LookDev 迁移与光照骨架生成器：批处理入口，幂等可复跑。
//   Tuanjie.exe -batchmode -nographics -projectPath <game> -executeMethod WinLookDevSetup.BuildAll -logFile <log>
//
// 生成物：
//   1) Assets/Textures/CC0/HDRI/ 新增 3 张 HDRI（从仓库 资产/HDRI 拷入，Poly Haven CC0）
//   2) Resources/LookDev/WinSky_{Day,Dusk,Blue,Night}.mat   Skybox/Panoramic 天空盒 ×4
//   3) Resources/LookDev/WinVol_{Day,Dusk,Blue,Night}.asset URP VolumeProfile ×4（ACES/Bloom/青橙/暗角/颗粒）
//   4) Assets/Settings/UniversalRenderer_Cinema.asset       克隆现有 renderer + SSAO（半分辨率）
//   5) Assets/Settings/UniversalRP_Cinema.asset             CSM 4 级 + 软阴影 + HDR 调色 + 阴影距离 120m
//   6) QualitySettings 档 5（Ultra，Standalone 默认档）→ Cinema 管线；档 0–4 不动（WebGL=3 / 移动端=2 不受影响）
//   7) Resources/LookDev/WinTimeOfDay.asset                 时段五关键帧（口径迁移 web/experiments/time-advance，全部标待标定）
//
// 设计边界：不改既有 UniversalRP.asset / UniversalRenderer.asset / LookDevProfile.asset，
// 不碰任何场景 YAML 与 M0_* 材质；既有 M0LookDevSetup / M0LookDevProbe / 自动跑测口径不受影响。
using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

[InitializeOnLoad]
public static class WinLookDevSetup
{
    private const string Marker = "[WinLookDev]";
    private const string ResDir = "Assets/Resources/LookDev";
    private const string HdriDir = "Assets/Textures/CC0/HDRI";
    private const string SettingsDir = "Assets/Settings";
    private const string BaseRendererPath = SettingsDir + "/UniversalRenderer.asset";
    private const string CinemaRendererPath = SettingsDir + "/UniversalRenderer_Cinema.asset";
    private const string CinemaUrpPath = SettingsDir + "/UniversalRP_Cinema.asset";
    private const string TimeOfDayPath = ResDir + "/WinTimeOfDay.asset";
    private const string RepoHdriDir = "../../资产/HDRI"; // 相对 game/

    // HDRI：文件名 → 天空盒后缀（Poly Haven CC0，来源见 资产/资产清单.csv）
    // Night 不用 shanghai_bund 真实照片 HDRI：含可识别真实地标（美术红线 3.4）且绿霓虹塔穿帮 → 程序化夜空
    private static readonly string[][] HdriSets =
    {
        new[] { "kloofendal_48d_partly_cloudy_puresky_1k.hdr", "Day", "1.0" },
        new[] { "sunset_jhbcentral_1k.hdr", "Dusk", "1.05" },
        new[] { "modern_evening_street_1k.hdr", "Blue", "0.9" },
    };

    private static readonly System.Collections.Generic.List<string> CreatedPaths =
        new System.Collections.Generic.List<string>();

    static WinLookDevSetup() { }

    public static void BuildAll()
    {
        try
        {
            EnsureFolder("Assets/Resources");
            EnsureFolder(ResDir);
            EnsureFolder("Assets/Textures/CC0");
            EnsureFolder(HdriDir);

            bool hdriOk = ImportHdris();
            bool skyOk = BuildSkyboxes();
            bool volOk = BuildVolumes();
            bool cinemaOk = BuildCinemaPipeline();
            bool qualityOk = WireQualityTier5();
            bool todOk = BuildTimeOfDayProfile();
            bool brightOk = TuneUrbanBrightness();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            int fixedGuids = 0;
            for (int i = 0; i < CreatedPaths.Count; i++)
                if (FixMetaGuid(CreatedPaths[i])) fixedGuids++;

            bool pass = hdriOk && skyOk && volOk && cinemaOk && qualityOk && todOk && brightOk;
            string report = "{\n"
                + "  \"generatedBy\": \"WinLookDevSetup\",\n"
                + "  \"hdrisImported\": " + B(hdriOk) + ",\n"
                + "  \"skyboxes\": " + B(skyOk) + ",\n"
                + "  \"volumes\": " + B(volOk) + ",\n"
                + "  \"cinemaPipeline\": " + B(cinemaOk) + ",\n"
                + "  \"qualityTier5Wired\": " + B(qualityOk) + ",\n"
                + "  \"timeOfDayProfile\": " + B(todOk) + ",\n"
                + "  \"urbanBrightness\": " + B(brightOk) + ",\n"
                + "  \"fixedMetaGuids\": " + fixedGuids + ",\n"
                + "  \"pendingCalibration\": true,\n"
                + "  \"pass\": " + B(pass) + "\n"
                + "}\n";
            string logDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            Directory.CreateDirectory(logDir);
            string reportPath = Path.Combine(logDir, "win-lookdev-setup.json");
            File.WriteAllText(reportPath, report, new UTF8Encoding(false));
            Debug.Log(Marker + " done: pass=" + pass + "; report=" + reportPath);
            Finish(pass ? 0 : 2);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " FAILED: " + e);
            Finish(2);
        }
    }

    private static string B(bool b) { return b ? "true" : "false"; }

    private static void Finish(int code)
    {
        if (Application.isBatchMode)
            EditorApplication.delayCall += delegate { EditorApplication.Exit(code); };
    }

    // ---------------- 1) HDRI 导入 ----------------

    private static bool ImportHdris()
    {
        bool ok = true;
        string srcRoot = Path.GetFullPath(Path.Combine(Application.dataPath, RepoHdriDir));
        for (int i = 0; i < HdriSets.Length; i++)
        {
            string file = HdriSets[i][0];
            string dst = HdriDir + "/" + file;
            if (!File.Exists(dst))
            {
                string src = Path.Combine(srcRoot, Path.GetFileNameWithoutExtension(file).Replace("_1k", ""), file);
                if (!File.Exists(src))
                {
                    // 目录名与文件名前缀不完全一致时全目录搜
                    string[] found = Directory.GetFiles(srcRoot, file, SearchOption.AllDirectories);
                    if (found.Length == 0) { Debug.LogError(Marker + " 缺 HDRI 源：" + file); ok = false; continue; }
                    src = found[0];
                }
                File.Copy(src, dst);
            }
            AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceUpdate);
            TextureImporter imp = AssetImporter.GetAtPath(dst) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Default;
                imp.textureShape = TextureImporterShape.Texture2D;
                imp.sRGBTexture = false; // HDR 环境贴图为线性数据
                imp.mipmapEnabled = true;
                imp.maxTextureSize = 1024;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.SaveAndReimport();
            }
            CreatedPaths.Add(dst);
            Debug.Log(Marker + " hdri ready: " + dst);
        }
        return ok;
    }

    // ---------------- 2) 天空盒 ----------------

    private static bool BuildSkyboxes()
    {
        Shader shader = Shader.Find("Skybox/Panoramic");
        if (shader == null) { Debug.LogError(Marker + " 找不到 Skybox/Panoramic"); return false; }
        bool ok = true;
        for (int i = 0; i < HdriSets.Length; i++)
        {
            string path = ResDir + "/WinSky_" + HdriSets[i][1] + ".mat";
            Texture2D hdr = AssetDatabase.LoadAssetAtPath<Texture2D>(HdriDir + "/" + HdriSets[i][0]);
            if (hdr == null) { Debug.LogError(Marker + " HDRI 未导入：" + HdriSets[i][0]); ok = false; continue; }            Material sky = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (sky == null)
            {
                sky = new Material(shader);
                sky.name = "WinSky_" + HdriSets[i][1];
                AssetDatabase.CreateAsset(sky, path);
            }
            sky.shader = shader;
            sky.SetTexture("_MainTex", hdr);
            if (sky.HasProperty("_Mapping")) sky.SetFloat("_Mapping", 1f);
            if (sky.HasProperty("_ImageType")) sky.SetFloat("_ImageType", 0f);
            float exposure;
            float.TryParse(HdriSets[i][2], System.Globalization.NumberStyles.Float,
                           System.Globalization.CultureInfo.InvariantCulture, out exposure);
            if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", exposure);
            EditorUtility.SetDirty(sky);
            CreatedPaths.Add(path);
        }
        // Night：程序化夜空（无真实地标）
        string nightPath = ResDir + "/WinSky_Night.mat";
        Texture2D nightTex = BuildProceduralNightSky();
        Material nightSky = AssetDatabase.LoadAssetAtPath<Material>(nightPath);
        if (nightSky == null)
        {
            nightSky = new Material(shader);
            nightSky.name = "WinSky_Night";
            AssetDatabase.CreateAsset(nightSky, nightPath);
        }
        nightSky.shader = shader;
        if (nightTex != null) nightSky.SetTexture("_MainTex", nightTex);
        if (nightSky.HasProperty("_Mapping")) nightSky.SetFloat("_Mapping", 1f);
        if (nightSky.HasProperty("_ImageType")) nightSky.SetFloat("_ImageType", 0f);
        if (nightSky.HasProperty("_Exposure")) nightSky.SetFloat("_Exposure", 1.0f);
        EditorUtility.SetDirty(nightSky);
        CreatedPaths.Add(nightPath);
        if (nightTex == null) ok = false;
        return ok;
    }

    /// <summary>程序化夜空 equirect（1024×512）：深青蓝渐变 + 地平线城市光晕（暖+青）+ 星点；无真实地标。</summary>
    private static Texture2D BuildProceduralNightSky()
    {
        const string texPath = "Assets/Textures/LookDev/NightSky_Procedural.png";
        EnsureFolder("Assets/Textures");
        EnsureFolder("Assets/Textures/LookDev");
        const int W = 1024, H = 512;
        Color[] px = new Color[W * H];
        System.Random rng = new System.Random(20261217);
        for (int y = 0; y < H; y++)
        {
            float v = y / (float)(H - 1); // 0 天顶 → 1 天底
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W;
                Color c;
                if (v < 0.5f)
                {
                    float t = v / 0.5f;
                    c = Color.Lerp(new Color(0.010f, 0.016f, 0.038f), new Color(0.043f, 0.075f, 0.130f), t * t);
                    // 地平线光晕：暖橙城市光 + 青冷霓虹块
                    float band = Mathf.Exp(-Mathf.Pow((v - 0.485f) / 0.055f, 2f));
                    c += new Color(0.30f, 0.17f, 0.07f) * band * (0.5f + 0.5f * Mathf.Sin(u * 6.2831f * 3f + 1.3f));
                    c += new Color(0.04f, 0.20f, 0.24f) * band * (0.5f + 0.5f * Mathf.Sin(u * 6.2831f * 5f + 4.1f));
                    // 星点
                    if (v < 0.42f && rng.NextDouble() < 0.0016)
                    {
                        float s = 0.35f + (float)rng.NextDouble() * 0.5f;
                        c += new Color(s, s, s * 1.05f);
                    }
                }
                else
                {
                    c = new Color(0.008f, 0.010f, 0.014f);
                }
                px[y * W + x] = c;
            }
        }
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        tex.SetPixels(px);
        tex.Apply();
        File.WriteAllBytes(texPath, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
        TextureImporter imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Default;
            imp.textureShape = TextureImporterShape.Texture2D;
            imp.sRGBTexture = true;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = 1024;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.SaveAndReimport();
        }
        CreatedPaths.Add(texPath);
        Debug.Log(Marker + " procedural night sky: " + texPath);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
    }

    // ---------------- 3) 后期 Volume ×4 ----------------
    // 数值口径迁移自 web/experiments/time-advance/src/states.js（web 视觉调校值，待引擎标定）：
    // postExposure = log2(three exposure)；contrast/saturation = (three 值 - 1) × 100；
    // SplitToning = gradeShadow/gradeHighlight；Bloom ≈ bloomStrength/bloomThreshold。

    private sealed class VolSpec
    {
        public string name;
        public float exposureEV, contrast, saturation, bloomIntensity, bloomThreshold, vignette, wbTemp;
        public Color shadowTint, highlightTint;
    }

    private static readonly VolSpec[] VolSpecs =
    {
        new VolSpec { name = "Day",  exposureEV = 0.03f, contrast = 5f,  saturation = -5f, bloomIntensity = 0.28f, bloomThreshold = 0.96f, vignette = 0.17f, wbTemp = 0f,
                      shadowTint = Hex(0x42536b), highlightTint = Hex(0xffe9d2) },
        new VolSpec { name = "Dusk", exposureEV = 0.16f, contrast = 8f,  saturation = 12f, bloomIntensity = 0.50f, bloomThreshold = 0.90f, vignette = 0.25f, wbTemp = 10f,
                      shadowTint = Hex(0x2b3f6b), highlightTint = Hex(0xffb066) },
        new VolSpec { name = "Blue", exposureEV = 0.26f, contrast = 12f, saturation = 25f, bloomIntensity = 0.62f, bloomThreshold = 0.82f, vignette = 0.31f, wbTemp = 0f,
                      shadowTint = Hex(0x123a5e), highlightTint = Hex(0x9fe8ff) },
        new VolSpec { name = "Night", exposureEV = 1.35f, contrast = 14f, saturation = 20f, bloomIntensity = 0.85f, bloomThreshold = 0.72f, vignette = 0.22f, wbTemp = -8f,
                      shadowTint = Hex(0x0d2233), highlightTint = Hex(0x8ef0ff) },
    };

    private static Color Hex(int h)
    {
        return new Color(((h >> 16) & 255) / 255f, ((h >> 8) & 255) / 255f, (h & 255) / 255f, 1f);
    }

    private static bool BuildVolumes()
    {
        bool ok = true;
        for (int i = 0; i < VolSpecs.Length; i++)
        {
            VolSpec s = VolSpecs[i];
            string path = ResDir + "/WinVol_" + s.name + ".asset";
            VolumeProfile p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (p == null)
            {
                p = ScriptableObject.CreateInstance<VolumeProfile>();
                p.name = "WinVol_" + s.name;
                AssetDatabase.CreateAsset(p, path);
            }
            Tonemapping tm = GetOrAdd<Tonemapping>(p);
            tm.mode.Override(TonemappingMode.ACES);

            Bloom bloom = GetOrAdd<Bloom>(p);
            bloom.threshold.Override(s.bloomThreshold);
            bloom.intensity.Override(s.bloomIntensity);
            bloom.scatter.Override(0.6f);
            bloom.highQualityFiltering.Override(true);

            ColorAdjustments ca = GetOrAdd<ColorAdjustments>(p);
            ca.postExposure.Override(s.exposureEV);
            ca.contrast.Override(s.contrast);
            ca.saturation.Override(s.saturation);

            WhiteBalance wb = GetOrAdd<WhiteBalance>(p);
            wb.temperature.Override(s.wbTemp);

            SplitToning st = GetOrAdd<SplitToning>(p);
            st.shadows.Override(s.shadowTint);
            st.highlights.Override(s.highlightTint);
            st.balance.Override(0f);

            Vignette vg = GetOrAdd<Vignette>(p);
            vg.color.Override(Color.black);
            vg.intensity.Override(s.vignette);
            vg.smoothness.Override(0.45f);

            FilmGrain fg = GetOrAdd<FilmGrain>(p);
            fg.type.Override(FilmGrainLookup.Thin1);
            fg.intensity.Override(0.15f);
            fg.response.Override(0.8f);

            EditorUtility.SetDirty(p);
            CreatedPaths.Add(path);
            Debug.Log(Marker + " volume: " + path + " components=" + p.components.Count);
        }
        return ok;
    }

    private static T GetOrAdd<T>(VolumeProfile profile) where T : VolumeComponent
    {
        T comp;
        if (profile.TryGet<T>(out comp) && comp != null) return comp;
        comp = profile.Add<T>(true);
        comp.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
        AssetDatabase.AddObjectToAsset(comp, profile);
        return comp;
    }

    // ---------------- 4) Cinema 管线（克隆 renderer + SSAO；新 URP 资产 CSM/软阴影/HDR） ----------------

    private static bool BuildCinemaPipeline()
    {
        UniversalRendererData baseRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(BaseRendererPath);
        if (baseRenderer == null) { Debug.LogError(Marker + " 缺基础 renderer：" + BaseRendererPath); return false; }

        // 4a) 克隆 renderer（继承全部 shader 引用与 postProcessData），挂 SSAO
        UniversalRendererData cinemaRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(CinemaRendererPath);
        if (cinemaRenderer == null)
        {
            cinemaRenderer = UnityEngine.Object.Instantiate(baseRenderer);
            cinemaRenderer.name = "UniversalRenderer_Cinema";
            AssetDatabase.CreateAsset(cinemaRenderer, CinemaRendererPath);
        }
        bool ssaoOk = AddSsao(cinemaRenderer);
        bool planarOk = AddPlanarReflection(cinemaRenderer);
        CreatedPaths.Add(CinemaRendererPath);

        // 4b) URP 资产：走 URP 自己的 Create（与 UrpSetup 同法，反射调用）
        UniversalRenderPipelineAsset cinemaUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(CinemaUrpPath);
        if (cinemaUrp == null)
        {
            MethodInfo mCreate = typeof(UniversalRenderPipelineAsset).GetMethod(
                "Create", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(ScriptableRendererData) }, null);
            if (mCreate == null) { Debug.LogError(Marker + " UniversalRenderPipelineAsset.Create(ScriptableRendererData) 不存在"); return false; }
            cinemaUrp = mCreate.Invoke(null, new object[] { cinemaRenderer }) as UniversalRenderPipelineAsset;
            if (cinemaUrp == null) { Debug.LogError(Marker + " Create 返回 null"); return false; }
            cinemaUrp.name = "UniversalRP_Cinema";
            AssetDatabase.CreateAsset(cinemaUrp, CinemaUrpPath);
        }

        SerializedObject so = new SerializedObject(cinemaUrp);
        SetInt(so, "m_ShadowCascadeCount", 2);          // 需求 9.3 级联阴影；4 级时三角形 2.504M 超 11.6 高档预算 2.5M，降 2 级
        SetInt(so, "m_SoftShadowsSupported", 1);        // 软阴影
        SetInt(so, "m_SoftShadowQuality", 1);           // 中档软阴影（核显预算）
        SetInt(so, "m_ColorGradingMode", 1);            // HDR 调色（9.1/9.6）
        SetInt(so, "m_ShadowDistance", 50);             // 与基线同距；90m 时阴影 caster 翻倍致 draw call 峰值 763 超 600 预算
        SetInt(so, "m_MainLightShadowmapResolution", 2048);
        SetInt(so, "m_MSAA", 2);                        // 2x MSAA（核显折中）
        SetFloat(so, "m_RenderScale", 1f);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(cinemaUrp);
        CreatedPaths.Add(CinemaUrpPath);
        Debug.Log(Marker + " cinema pipeline: ssao=" + ssaoOk + "; planar=" + planarOk + "; urp=" + CinemaUrpPath);
        return ssaoOk && planarOk;
    }

    /// <summary>把 PlanarReflectionFeature 挂到 Cinema renderer（index 1，SSAO 之后）；幂等。</summary>
    private static bool AddPlanarReflection(UniversalRendererData data)
    {
        UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(data));
        for (int i = 0; i < subs.Length; i++)
            if (subs[i] is PlanarReflectionFeature) AssetDatabase.RemoveObjectFromAsset(subs[i]);

        PlanarReflectionFeature feat = ScriptableObject.CreateInstance<PlanarReflectionFeature>();
        feat.name = "WinPlanarReflection";
        feat.settings.textureSize = 512;
        feat.settings.planeHeight = 0.03f; // 高于叠加层 0.02 → 反射斜裁剪裁掉叠加层防自反馈
        feat.settings.overlayLayer = WetRoadLook.OverlayLayer;
        AssetDatabase.AddObjectToAsset(feat, data);

        SerializedObject so = new SerializedObject(data);
        SerializedProperty features = so.FindProperty("m_RendererFeatures");
        SerializedProperty map = so.FindProperty("m_RendererFeatureMap");
        if (features == null || map == null) { Debug.LogError(Marker + " renderer 无 m_RendererFeatures"); return false; }
        int idx = features.arraySize; // 追加在 SSAO 之后
        features.arraySize = idx + 1;
        features.GetArrayElementAtIndex(idx).objectReferenceValue = feat;
        string g;
        long localId;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out g, out localId);
        map.arraySize = idx + 1;
        map.GetArrayElementAtIndex(idx).longValue = localId;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(data);
        Debug.Log(Marker + " planar reflection feature added at index " + idx);
        return true;
    }

    private static void SetInt(SerializedObject so, string prop, int v)
    {
        SerializedProperty p = so.FindProperty(prop);
        if (p != null) p.intValue = v;
        else Debug.LogWarning(Marker + " 字段不存在（跳过）：" + prop);
    }

    private static void SetFloat(SerializedObject so, string prop, float v)
    {
        SerializedProperty p = so.FindProperty(prop);
        if (p != null) p.floatValue = v;
        else Debug.LogWarning(Marker + " 字段不存在（跳过）：" + prop);
    }

    private static bool AddSsao(UniversalRendererData data)
    {
        // 团结定制 URP 14.2.0-t1 的 ScreenSpaceAmbientOcclusion 是 internal → 反射创建
        Type ssaoType = null;
        Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
        for (int i = 0; i < asms.Length; i++)
        {
            ssaoType = asms[i].GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
            if (ssaoType != null) break;
        }
        if (ssaoType == null) { Debug.LogError(Marker + " 找不到 SSAO 类型（URP 程序集未加载？）"); return false; }

        // 幂等：清掉旧 SSAO 子资产再挂
        UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(data));
        for (int i = 0; i < subs.Length; i++)
            if (subs[i] != null && subs[i].GetType() == ssaoType) AssetDatabase.RemoveObjectFromAsset(subs[i]);

        ScriptableObject ssao = ScriptableObject.CreateInstance(ssaoType);
        ssao.name = "WinSSAO";
        AssetDatabase.AddObjectToAsset(ssao, data);

        // 半分辨率 + 中等强度（核显预算；数值待标定）。字段名按包内源码：m_Settings.Downsample/Intensity/Radius
        SerializedObject fso = new SerializedObject(ssao);
        SetBoolByPaths(fso, new[] { "m_Settings.Downsample", "m_Settings.m_Downsample" }, true);
        SetFloatByPaths(fso, new[] { "m_Settings.Intensity", "m_Settings.m_Intensity" }, 1.6f);
        SetFloatByPaths(fso, new[] { "m_Settings.Radius", "m_Settings.m_Radius" }, 0.06f);
        SetIntByPaths(fso, new[] { "m_Settings.BlurQuality" }, 1); // Medium（核显）
        SetIntByPaths(fso, new[] { "m_Settings.Source" }, 0);     // Depth：免法线预pass（DepthNormals 时 draw call 峰值 724 超 11.6 高档 600 预算）
        fso.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject so = new SerializedObject(data);
        SerializedProperty features = so.FindProperty("m_RendererFeatures");
        SerializedProperty map = so.FindProperty("m_RendererFeatureMap");
        if (features == null || map == null) { Debug.LogError(Marker + " renderer 无 m_RendererFeatures"); return false; }
        features.arraySize = 1;
        features.GetArrayElementAtIndex(0).objectReferenceValue = ssao;
        string g;
        long localId;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(ssao, out g, out localId);
        map.arraySize = 1;
        map.GetArrayElementAtIndex(0).longValue = localId;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(data);
        Debug.Log(Marker + " SSAO added; localId=" + localId);
        return true;
    }

    private static void SetIntByPaths(SerializedObject so, string[] paths, int v)
    {
        for (int i = 0; i < paths.Length; i++)
        {
            SerializedProperty p = so.FindProperty(paths[i]);
            if (p != null) { p.intValue = v; return; }
        }
        Debug.LogWarning(Marker + " SSAO int 字段未找到：" + paths[0]);
    }

    private static void SetBoolByPaths(SerializedObject so, string[] paths, bool v)
    {
        for (int i = 0; i < paths.Length; i++)
        {
            SerializedProperty p = so.FindProperty(paths[i]);
            if (p != null) { p.boolValue = v; return; }
        }
        Debug.LogWarning(Marker + " SSAO bool 字段未找到：" + paths[0]);
    }

    private static void SetFloatByPaths(SerializedObject so, string[] paths, float v)
    {
        for (int i = 0; i < paths.Length; i++)
        {
            SerializedProperty p = so.FindProperty(paths[i]);
            if (p != null) { p.floatValue = v; return; }
        }
        Debug.LogWarning(Marker + " SSAO float 字段未找到：" + paths[0]);
    }

    // ---------------- 5) QualitySettings 档 5 → Cinema ----------------

    private static bool WireQualityTier5()
    {
        UnityEngine.Object[] objs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
        if (objs == null || objs.Length == 0) { Debug.LogError(Marker + " 读不到 QualitySettings"); return false; }
        SerializedObject so = new SerializedObject(objs[0]);
        SerializedProperty tier = so.FindProperty("m_QualitySettings.Array.data[5].customRenderPipeline");
        if (tier == null) { Debug.LogError(Marker + " QualitySettings 档 5 customRenderPipeline 字段不存在"); return false; }
        UniversalRenderPipelineAsset cinema = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(CinemaUrpPath);
        if (cinema == null) return false;
        tier.objectReferenceValue = cinema;
        so.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
        Debug.Log(Marker + " quality tier 5 (Ultra / Standalone default) -> " + CinemaUrpPath);
        return true;
    }

    // ---------------- 城区亮度（用户反馈：城区夜应灯火通明，非郊区稀疏路灯） ----------------
    // 绝对值设定（幂等）：抬窗灯/店招/路灯/橱窗自发光 + 夜环境光，使城区夜明亮可信。

    private static bool TuneUrbanBrightness()
    {
        bool ok = true;
        LookDevProfile look = AssetDatabase.LoadAssetAtPath<LookDevProfile>(ResDir + "/LookDevProfile.asset");
        if (look != null)
        {
            look.windowEmissionColor = new Color(2.8f, 2.2f, 1.6f);
            EditorUtility.SetDirty(look);
        }
        else ok = false;

        ok &= SetEmission("Assets/Materials/M0/M0_LampHead.mat", new Color(10f, 8f, 5f));
        ok &= SetEmission("Assets/Materials/M0Art/M0Art_GlassLitWarm.mat", new Color(2.0f, 1.9f, 1.7f));
        ok &= SetEmission("Assets/Materials/M0Art/M0Art_GlassLitCool.mat", new Color(1.7f, 1.9f, 2.0f));
        ok &= SetEmission("Assets/Materials/M0Art/M0Art_ShopLitWarm.mat", new Color(2.2f, 2.0f, 1.7f));
        ok &= SetEmission("Assets/Materials/M0Art/M0Art_ShopTea.mat", new Color(2.2f, 2.0f, 1.7f));
        ok &= SetEmission("Assets/Materials/M0Art/M0Art_ShopFood.mat", new Color(2.2f, 2.0f, 1.7f));
        ok &= SetEmission("Assets/Materials/M0Art/M0Art_ShopLitCool.mat", new Color(1.9f, 2.1f, 2.2f));
        ok &= SetEmission("Assets/Materials/M0Art/M0Art_ShopConv.mat", new Color(1.9f, 2.1f, 2.2f));
        ok &= SetEmission("Assets/Materials/M0Art/M0Art_ShopRepair.mat", new Color(1.5f, 1.4f, 1.3f));
        string[] signs = { "SignFood", "SignTea", "SignService", "SignConv", "SignNotice",
                           "SignVTea", "SignVFood", "SignVService", "SignVConv" };
        for (int i = 0; i < signs.Length; i++)
            ok &= SetEmission("Assets/Materials/M0Art/M0Art_" + signs[i] + ".mat", new Color(2.6f, 2.6f, 2.6f));
        Debug.Log(Marker + " urban brightness tuned: " + ok);
        return ok;
    }

    private static bool SetEmission(string path, Color emission)
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { Debug.LogWarning(Marker + " 缺材质（跳过）：" + path); return true; } // 缺失不视为失败
        if (!m.HasProperty("_EmissionColor")) return true;
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", emission);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(m);
        return true;
    }

    // ---------------- 6) 时段五关键帧 ----------------
    // 口径来源：web/experiments/time-advance/src/states.js（需求 9.3 锚点）；全部数值待引擎标定。

    private static bool BuildTimeOfDayProfile()
    {
        TimeOfDayProfile tod = AssetDatabase.LoadAssetAtPath<TimeOfDayProfile>(TimeOfDayPath);
        if (tod == null)
        {
            tod = ScriptableObject.CreateInstance<TimeOfDayProfile>();
            AssetDatabase.CreateAsset(tod, TimeOfDayPath);
        }
        tod.startHour = 16f;
        tod.endHour = 21f;
        tod.gameMinutesPerRealSecond = 1f;
        tod.keyframes.Clear();

        tod.keyframes.Add(Key("16:00 傍晚前", 16.0f, "Day", "Day",
            new Vector3(0.55f, 0.72f, 0.42f), Hex(0xffe4c0), 2.6f, Hex(0xbcc4cc), 0.007f, 1.00f, 1.0f));
        tod.keyframes.Add(Key("17:30 黄昏", 17.5f, "Dusk", "Dusk",
            new Vector3(0.86f, 0.19f, 0.47f), Hex(0xff9a52), 2.2f, Hex(0xb06545), 0.0135f, 0.72f, 1.0f));
        tod.keyframes.Add(Key("18:30 蓝调", 18.5f, "Blue", "Blue",
            new Vector3(0.62f, 0.10f, 0.78f), Hex(0x7f9fd8), 0.85f, Hex(0x24344c), 0.019f, 0.62f, 1.0f));
        tod.keyframes.Add(Key("19:30 夜", 19.5f, "Night", "Night",
            new Vector3(-0.35f, 0.62f, -0.70f), Hex(0x9dc0ff), 0.75f, Hex(0x1a2634), 0.014f, 1.0f, 1.0f));
        tod.keyframes.Add(Key("21:00 深夜", 21.0f, "Night", "Night",
            new Vector3(-0.55f, 0.35f, -0.76f), Hex(0x8fa8d8), 0.40f, Hex(0x141e2a), 0.018f, 0.75f, 1.0f));
        // 夜/深夜：平直环境光抬暗部（城区夜应灯火通明，环境光给足城市光晕）
        tod.keyframes[3].ambientMode = 1;
        tod.keyframes[3].ambientColor = new Color(0.450f, 0.490f, 0.580f);
        tod.keyframes[4].ambientMode = 1;
        tod.keyframes[4].ambientColor = new Color(0.220f, 0.260f, 0.340f);

        EditorUtility.SetDirty(tod);
        CreatedPaths.Add(TimeOfDayPath);

        bool complete = true;
        for (int i = 0; i < tod.keyframes.Count; i++)
            if (tod.keyframes[i].skybox == null || tod.keyframes[i].volume == null) complete = false;
        Debug.Log(Marker + " timeOfDay profile: keyframes=" + tod.keyframes.Count + "; complete=" + complete);
        return complete;
    }

    private static TimeOfDayProfile.Keyframe Key(string label, float hour, string skySuffix, string volSuffix,
        Vector3 sunDir, Color sunColor, float sunIntensity, Color fogColor, float fogDensity,
        float ambientIntensity, float reflectionIntensity)
    {
        // web 的 sunDir 是「太阳所在方向」，Unity 平行光 forward 是「光线行进方向」→ LookRotation(-dir)
        Quaternion rot = Quaternion.LookRotation(-sunDir.normalized);
        return new TimeOfDayProfile.Keyframe
        {
            label = label,
            hour = hour,
            skybox = AssetDatabase.LoadAssetAtPath<Material>(ResDir + "/WinSky_" + skySuffix + ".mat"),
            volume = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ResDir + "/WinVol_" + volSuffix + ".asset"),
            sunEuler = rot.eulerAngles,
            sunColor = sunColor,
            sunIntensity = sunIntensity,
            fogColor = fogColor,
            fogDensity = fogDensity,
            ambientIntensity = ambientIntensity,
            reflectionIntensity = reflectionIntensity,
        };
    }

    // ---------------- 工具 ----------------

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parent)) return;
        parent = parent.Replace("\\", "/");
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    /// <summary>团结 2022.3 导入新资产偶尔把 .meta guid 写成 Base64；改回 32 位 hex（沿用 M0LookDevSetup 做法）。</summary>
    private static bool FixMetaGuid(string assetPath)
    {
        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (string.IsNullOrEmpty(guid) || guid.Length != 32) return false;
        string metaPath = assetPath + ".meta";
        if (!File.Exists(metaPath)) return false;
        string text = File.ReadAllText(metaPath);
        string updated = Regex.Replace(text, @"^guid: .+$", "guid: " + guid, RegexOptions.Multiline);
        if (updated == text) return false;
        File.WriteAllText(metaPath, updated, new UTF8Encoding(false));
        return true;
    }
}