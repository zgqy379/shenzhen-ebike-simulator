// M0 画质层（Look-Dev）资产生成器：批处理入口，幂等可复跑。
//   Tuanjie.exe -batchmode -nographics -projectPath <game> -executeMethod M0LookDevSetup.BuildAll -logFile <log>
//
// 生成物（全部在 Resources/LookDev 下，运行时由 CinematicLook 通过 Resources.Load 读取）：
//   - LookDev_Volume.asset      URP VolumeProfile：ACES 色调映射 / Bloom / 对比饱和 / 白平衡 / 青橙分离色调 / 暗角 / 胶片颗粒
//   - LookDev_Skybox.mat        Skybox/Panoramic + sunset_jhbcentral_1k.hdr
//   - LookDev_TailLight.mat     红色自发光尾灯（URP/Lit + _EMISSION）
//   - LookDevProfile.asset      LookDevProfile：天空/光照/雾/材质映射/窗灯/尾灯引用与参数
//   - Assets/Textures/LookDev/WindowEmission.png  程序化窗灯自发光贴图（8×10 格，约 44% 亮灯，暖/冷/窗帘变化）
//
// 同时把 game/Assets/Settings/UniversalRenderer.asset 的 postProcessData 指向 URP 自带 PostProcessData.asset
// （原本为 null，导致 URP 后期通道根本不会创建）。
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

[InitializeOnLoad]
public static class M0LookDevSetup
{
    private const string Marker = "[LookDevSetup]";
    private const string LookDevResDir = "Assets/Resources/LookDev";
    private const string WindowTexDir = "Assets/Textures/LookDev";
    private const string WindowTexPath = WindowTexDir + "/WindowEmission.png";
    private const string SkyboxPath = LookDevResDir + "/LookDev_Skybox.mat";
    private const string VolumePath = LookDevResDir + "/LookDev_Volume.asset";
    private const string TailPath = LookDevResDir + "/LookDev_TailLight.mat";
    private const string ProfilePath = LookDevResDir + "/LookDevProfile.asset";
    private const string HdriPath = "Assets/Textures/CC0/HDRI/sunset_jhbcentral_1k.hdr";
    private const string Cc0MatDir = "Assets/Materials/CC0";
    private const string RendererAssetPath = "Assets/Settings/UniversalRenderer.asset";
    private const string UrpPostProcessDataPath = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";

    private static readonly string[] AllFixPaths =
    {
        LookDevResDir, SkyboxPath, VolumePath, TailPath, ProfilePath,
        WindowTexDir, WindowTexPath
    };

    static M0LookDevSetup()
    {
        // 只为触发编译；批处理入口由 -executeMethod 调用。
    }

    /// <summary>批处理入口：生成全部画质资产并写报告。</summary>
    public static void BuildAll()
    {
        try
        {
            EnsureFolder("Assets/Resources");
            EnsureFolder(LookDevResDir);
            EnsureFolder("Assets/Textures");
            EnsureFolder(WindowTexDir);

            bool windowOk = BuildWindowTexture();
            Material skybox = BuildSkyboxMaterial();
            VolumeProfile volume = BuildVolumeProfile();
            Material tail = BuildTailMaterial();
            bool postDataOk = WirePostProcessData();
            bool cc0Ok = TuneCc0Materials();
            bool profileOk = BuildProfileAsset(skybox, volume, tail);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            int fixedGuids = 0;
            for (int i = 0; i < AllFixPaths.Length; i++)
            {
                if (FixMetaGuid(AllFixPaths[i])) fixedGuids++;
            }

            bool pass = windowOk && skybox != null && volume != null && tail != null && postDataOk && cc0Ok && profileOk;
            string report = "{\n"
                + "  \"generatedBy\": \"M0LookDevSetup\",\n"
                + "  \"windowTexture\": " + (windowOk ? "true" : "false") + ",\n"
                + "  \"skyboxMaterial\": " + (skybox != null ? "true" : "false") + ",\n"
                + "  \"volumeProfile\": " + (volume != null ? "true" : "false") + ",\n"
                + "  \"tailLightMaterial\": " + (tail != null ? "true" : "false") + ",\n"
                + "  \"postProcessDataWired\": " + (postDataOk ? "true" : "false") + ",\n"
                + "  \"cc0MaterialsTuned\": " + (cc0Ok ? "true" : "false") + ",\n"
                + "  \"profileAsset\": " + (profileOk ? "true" : "false") + ",\n"
                + "  \"fixedMetaGuids\": " + fixedGuids + ",\n"
                + "  \"pass\": " + (pass ? "true" : "false") + "\n"
                + "}\n";
            string logDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            Directory.CreateDirectory(logDir);
            string reportPath = Path.Combine(logDir, "m0-lookdev-setup.json");
            File.WriteAllText(reportPath, report, new UTF8Encoding(false));
            Debug.Log(Marker + " done: pass=" + pass + "; report=" + reportPath + "; fixedMetaGuids=" + fixedGuids);
            Finish(pass ? 0 : 2);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " FAILED: " + e);
            Finish(2);
        }
    }

    private static void Finish(int code)
    {
        if (Application.isBatchMode)
        {
            EditorApplication.delayCall += delegate { EditorApplication.Exit(code); };
        }
    }

    // ---------------- 窗灯自发光贴图 ----------------

    private static bool BuildWindowTexture()
    {
        const int size = 512;
        const int cols = 6;
        const int rows = 10;
        int cellW = size / cols;
        int cellH = size / rows;

        Color32[] px = new Color32[size * size];
        for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 255);

        System.Random rng = new System.Random(20261216);
        Color[] palette =
        {
            new Color(1.00f, 0.80f, 0.52f), // 暖黄
            new Color(1.00f, 0.66f, 0.36f), // 琥珀
            new Color(1.00f, 0.90f, 0.74f), // 暖白
            new Color(0.68f, 0.82f, 1.00f)  // 冷白（电视/日光灯）
        };
        int[] paletteWeights = { 45, 22, 20, 13 };
        int litCount = 0;

        for (int row = 0; row < rows; row++)
        {
            for (int col = 0; col < cols; col++)
            {
                if (rng.NextDouble() > 0.38) continue; // 约 62% 不亮

                Color baseCol = PickWeighted(rng, palette, paletteWeights);
                float brightness = 0.45f + (float)rng.NextDouble() * 0.50f;
                int x0 = col * cellW + 24 + rng.Next(3);
                int x1 = (col + 1) * cellW - 24 - rng.Next(3);
                int y0 = row * cellH + 9 + rng.Next(3);
                int y1 = (row + 1) * cellH - 10 - rng.Next(3);
                int curtain = rng.Next(4); // 0 无 / 1 左半 / 2 下半 / 3 右半
                int mullionY = y0 + (y1 - y0) * 45 / 100;
                int mullionX = (x0 + x1) / 2;

                for (int y = y0; y < y1; y++)
                {
                    float ty = (float)(y - y0) / Mathf.Max(1, y1 - y0 - 1);
                    for (int x = x0; x < x1; x++)
                    {
                        float v = brightness * Mathf.Lerp(1.10f, 0.80f, ty);
                        // 窗框十字分隔：让发光块读起来像窗，不像贴纸
                        if (y == mullionY || x == mullionX) v *= 0.42f;
                        bool covered = false;
                        if (curtain == 1 && x < mullionX) covered = true;
                        else if (curtain == 3 && x >= mullionX) covered = true;
                        else if (curtain == 2 && y < mullionY) covered = true;
                        if (covered) v *= 0.32f;

                        Color c = baseCol * v;
                        px[y * size + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255), 255);
                    }
                }
                litCount++;
            }
        }

        Texture2D tex = new Texture2D(size, size, TextureFormat.RGB24, false);
        tex.SetPixels32(px);
        tex.Apply();
        File.WriteAllBytes(WindowTexPath, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);

        AssetDatabase.ImportAsset(WindowTexPath, ImportAssetOptions.ForceUpdate);
        TextureImporter imp = AssetImporter.GetAtPath(WindowTexPath) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = true;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.filterMode = FilterMode.Bilinear;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = 512;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.SaveAndReimport();
        }
        Debug.Log(Marker + " window texture built: " + WindowTexPath + "; litWindows=" + litCount + "/" + (cols * rows));
        return File.Exists(WindowTexPath);
    }

    private static Color PickWeighted(System.Random rng, Color[] colors, int[] weights)
    {
        int total = 0;
        for (int i = 0; i < weights.Length; i++) total += weights[i];
        int roll = rng.Next(total);
        int acc = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            acc += weights[i];
            if (roll < acc) return colors[i];
        }
        return colors[0];
    }

    // ---------------- 天空盒 ----------------

    private static Material BuildSkyboxMaterial()
    {
        Shader shader = Shader.Find("Skybox/Panoramic");
        if (shader == null)
        {
            Debug.LogError(Marker + " 找不到 Skybox/Panoramic shader");
            return null;
        }
        Texture2D hdr = AssetDatabase.LoadAssetAtPath<Texture2D>(HdriPath);
        if (hdr == null)
        {
            Debug.LogError(Marker + " 找不到 HDRI：" + HdriPath);
            return null;
        }

        Material sky = AssetDatabase.LoadAssetAtPath<Material>(SkyboxPath);
        if (sky == null)
        {
            sky = new Material(shader);
            sky.name = "LookDev_Skybox";
            AssetDatabase.CreateAsset(sky, SkyboxPath);
        }
        sky.shader = shader;
        sky.SetTexture("_MainTex", hdr);
        if (sky.HasProperty("_Mapping")) sky.SetFloat("_Mapping", 1f);   // Latitude Longitude
        if (sky.HasProperty("_ImageType")) sky.SetFloat("_ImageType", 0f); // 360
        if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", 1.05f);
        if (sky.HasProperty("_Rotation")) sky.SetFloat("_Rotation", 0f);
        EditorUtility.SetDirty(sky);
        Debug.Log(Marker + " skybox material: " + SkyboxPath + "; hdri=" + hdr.name);
        return sky;
    }

    // ---------------- 后期 VolumeProfile ----------------

    private static VolumeProfile BuildVolumeProfile()
    {
        VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "LookDev_Volume";
            AssetDatabase.CreateAsset(profile, VolumePath);
        }

        Tonemapping tm = GetOrAdd<Tonemapping>(profile);
        tm.mode.Override(TonemappingMode.ACES);

        Bloom bloom = GetOrAdd<Bloom>(profile);
        bloom.threshold.Override(0.95f);
        bloom.intensity.Override(0.72f);
        bloom.scatter.Override(0.65f);
        bloom.tint.Override(new Color(1f, 0.92f, 0.84f, 1f));
        bloom.highQualityFiltering.Override(true);
        bloom.dirtIntensity.Override(0f);

        ColorAdjustments ca = GetOrAdd<ColorAdjustments>(profile);
        ca.postExposure.Override(0.45f);
        ca.contrast.Override(15f);
        ca.saturation.Override(12f);
        ca.colorFilter.Override(Color.white);
        ca.hueShift.Override(0f);

        WhiteBalance wb = GetOrAdd<WhiteBalance>(profile);
        wb.temperature.Override(10f);
        wb.tint.Override(0f);

        SplitToning st = GetOrAdd<SplitToning>(profile);
        st.shadows.Override(new Color(0.36f, 0.47f, 0.64f, 1f));
        st.highlights.Override(new Color(0.70f, 0.52f, 0.32f, 1f));
        st.balance.Override(0f);

        Vignette vg = GetOrAdd<Vignette>(profile);
        vg.color.Override(Color.black);
        vg.intensity.Override(0.28f);
        vg.smoothness.Override(0.45f);
        vg.rounded.Override(false);

        FilmGrain fg = GetOrAdd<FilmGrain>(profile);
        fg.type.Override(FilmGrainLookup.Thin1);
        fg.intensity.Override(0.18f);
        fg.response.Override(0.8f);

        EditorUtility.SetDirty(profile);
        Debug.Log(Marker + " volume profile: " + VolumePath + "; components=" + profile.components.Count);
        return profile;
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

    // ---------------- 尾灯材质 ----------------

    private static Material BuildTailMaterial()
    {
        Material tail = AssetDatabase.LoadAssetAtPath<Material>(TailPath);
        if (tail == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null)
            {
                Debug.LogError(Marker + " 找不到 URP/Lit shader");
                return null;
            }
            tail = new Material(sh);
            tail.name = "LookDev_TailLight";
            AssetDatabase.CreateAsset(tail, TailPath);
        }
        if (tail.HasProperty("_BaseColor")) tail.SetColor("_BaseColor", new Color(0.10f, 0.012f, 0.012f, 1f));
        if (tail.HasProperty("_Smoothness")) tail.SetFloat("_Smoothness", 0.62f);
        if (tail.HasProperty("_EmissionColor"))
        {
            tail.EnableKeyword("_EMISSION");
            tail.SetColor("_EmissionColor", new Color(4.2f, 0.28f, 0.16f, 1f));
        }
        tail.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(tail);
        Debug.Log(Marker + " tail light material: " + TailPath);
        return tail;
    }

    // ---------------- 后期数据接线 ----------------

    private static bool WirePostProcessData()
    {
        PostProcessData postData = AssetDatabase.LoadAssetAtPath<PostProcessData>(UrpPostProcessDataPath);
        if (postData == null)
        {
            Debug.LogError(Marker + " 找不到 URP 默认 PostProcessData：" + UrpPostProcessDataPath);
            return false;
        }
        UniversalRendererData rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererAssetPath);
        if (rendererData == null)
        {
            Debug.LogError(Marker + " 找不到 UniversalRendererData：" + RendererAssetPath);
            return false;
        }
        SerializedObject so = new SerializedObject(rendererData);
        SerializedProperty prop = so.FindProperty("postProcessData");
        if (prop == null)
        {
            Debug.LogError(Marker + " UniversalRendererData 没有 postProcessData 字段");
            return false;
        }
        prop.objectReferenceValue = postData;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(rendererData);
        AssetDatabase.SaveAssets();
        Debug.Log(Marker + " postProcessData wired -> " + UrpPostProcessDataPath);
        return true;
    }

    // ---------------- CC0 材质调校（黄昏湿路基调） ----------------

    /// <summary>统一调整 5 个 CC0 材质的底色/平铺/粗糙度，让砖缝与路面尺度更接近真实，并压暗成黄昏基调。</summary>
    private static bool TuneCc0Materials()
    {
        bool ok = true;
        ok &= TuneCc0("CC0_Asphalt", new Color(0.80f, 0.82f, 0.86f, 1f), new Vector2(3f, 60f), 0.92f, 0.05f, 1.0f);
        ok &= TuneCc0("CC0_ConcretePavement", new Color(0.70f, 0.72f, 0.77f, 1f), new Vector2(2f, 50f), 0.58f, 0.02f, 1.0f);
        ok &= TuneCc0("CC0_BrickWall", new Color(0.85f, 0.80f, 0.77f, 1f), new Vector2(3f, 3f), 0.35f, 0.00f, 1.0f);
        ok &= TuneCc0("CC0_Facade", new Color(0.72f, 0.75f, 0.80f, 1f), new Vector2(3f, 3f), 0.78f, 0.10f, 1.0f);
        ok &= TuneCc0("CC0_PaintedConcrete", new Color(0.70f, 0.72f, 0.78f, 1f), new Vector2(2f, 2f), 0.42f, 0.00f, 1.0f);
        // 路灯灯头提亮：配合 Bloom 在黄昏里出暖色光晕（场景里 M0_LampHead 自发光 3.2/2.55/1.75 → 5.5/4.3/2.8）
        Material lamp = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M0/M0_LampHead.mat");
        if (lamp != null && lamp.HasProperty("_EmissionColor"))
        {
            lamp.EnableKeyword("_EMISSION");
            lamp.SetColor("_EmissionColor", new Color(5.5f, 4.3f, 2.8f, 1f));
            EditorUtility.SetDirty(lamp);
        }
        Debug.Log(Marker + " cc0 materials tuned: " + ok + "; lampHead boosted=" + (lamp != null));
        return ok;
    }

    private static bool TuneCc0(string name, Color tint, Vector2 tiling, float smoothness, float metallic, float bumpScale)
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(Cc0MatDir + "/" + name + ".mat");
        if (m == null)
        {
            Debug.LogWarning(Marker + " TuneCc0 缺材质：" + name);
            return false;
        }
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
        if (m.HasProperty("_BaseMap")) m.SetTextureScale("_BaseMap", tiling);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", bumpScale);
        EditorUtility.SetDirty(m);
        return true;
    }

    // ---------------- 画质配置资产 ----------------

    private static bool BuildProfileAsset(Material skybox, VolumeProfile volume, Material tail)
    {
        LookDevProfile profile = AssetDatabase.LoadAssetAtPath<LookDevProfile>(ProfilePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<LookDevProfile>();
            AssetDatabase.CreateAsset(profile, ProfilePath);
        }

        profile.skyboxMaterial = skybox;
        profile.volumeProfile = volume;
        profile.tailLightMaterial = tail;
        profile.windowEmissionMap = AssetDatabase.LoadAssetAtPath<Texture2D>(WindowTexPath);

        profile.ambientIntensity = 1.0f;
        profile.reflectionIntensity = 1.0f;
        profile.fogColor = new Color(0.26f, 0.20f, 0.24f, 1f);
        profile.fogDensity = 0.012f;

        profile.sunEuler = new Vector3(8f, -28f, 0f);
        profile.sunColor = new Color(1.00f, 0.58f, 0.34f, 1f);
        profile.sunIntensity = 1.55f;
        profile.fillColor = new Color(0.48f, 0.60f, 0.92f, 1f);
        profile.fillIntensity = 0.28f;

        profile.roadMaterial = AssetDatabase.LoadAssetAtPath<Material>(Cc0MatDir + "/CC0_Asphalt.mat");
        profile.sidewalkMaterial = AssetDatabase.LoadAssetAtPath<Material>(Cc0MatDir + "/CC0_ConcretePavement.mat");
        profile.buildingAMaterial = AssetDatabase.LoadAssetAtPath<Material>(Cc0MatDir + "/CC0_BrickWall.mat");
        profile.buildingBMaterial = AssetDatabase.LoadAssetAtPath<Material>(Cc0MatDir + "/CC0_Facade.mat");
        profile.buildingCMaterial = AssetDatabase.LoadAssetAtPath<Material>(Cc0MatDir + "/CC0_PaintedConcrete.mat");
        profile.windowEmissionColor = new Color(1.9f, 1.5f, 1.15f, 1f);

        EditorUtility.SetDirty(profile);

        bool ok = skybox != null && volume != null && tail != null
                  && profile.windowEmissionMap != null
                  && profile.roadMaterial != null && profile.sidewalkMaterial != null
                  && profile.buildingAMaterial != null && profile.buildingBMaterial != null && profile.buildingCMaterial != null;
        Debug.Log(Marker + " profile asset: " + ProfilePath + "; complete=" + ok);
        return ok;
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

    /// <summary>团结 2022.3 导入新资产偶尔把 .meta guid 写成 44 字符 Base64；这里改回 AssetDatabase 的 32 位 hex。</summary>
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
