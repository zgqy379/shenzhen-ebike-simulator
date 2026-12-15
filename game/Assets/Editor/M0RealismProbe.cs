// M0 写实度验证三张对比图（批处理模式，需要图形设备，不要加 -nographics）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod M0RealismProbe.Run -logFile <log>
//
// 目的（验收标准 3.1 写实度验证 / 需求 13.2）：
//   同一场景、同一机位三张图：
//     A 仅程序化材质（当前 M0 程序化纯色 URP/Lit）
//     B 加 CC0 扫描材质（道路/人行道/建筑换成 资产/材质 的 CC0 贴图）
//     C 加 HDRI 光照（B + 1K HDRI 天空盒 + 环境光/反射来自 HDRI + 反射探针重抓）
//   产物：验收/M0/写实度-20261215/{A-仅程序化材质,B-加CC0扫描材质,C-加HDRI光照}.png + realism-probe.json
// 说明：在 Play 模式下渲染到 RenderTexture（走 URP 正常渲染循环，反射探针 OnAwake 已抓景）；
//       材质替换与天空盒只改运行时内存，不保存场景。CC0 贴图/材质会导入到 game/Assets（可入库）。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class M0RealismProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[M0Realism]";
    private const double TimeoutSeconds = 300.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;
    private const int SettleFrames = 4;

    private const string KeyActive = "M0Realism.Active";
    private const string KeyStage = "M0Realism.Stage";
    private const string KeyStartTicks = "M0Realism.StartTicks";
    private const string KeyOk = "M0Realism.Ok";

    private const string Cc0MatDir = "Assets/Materials/CC0";
    private const string Cc0TexDir = "Assets/Textures/CC0";
    private const string HdriAssetPath = Cc0TexDir + "/HDRI/sunset_jhbcentral_1k.hdr";

    private static readonly string[] Slugs =
    {
        "asphalt_02", "concrete_pavement", "brick_wall_006", "Facade021A", "painted_concrete"
    };

    private static int _frame;
    private static int _aRetries;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static int _swappedRenderers;
    private static string _hdriStatus = "";

    private static string OutDir
    {
        get
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "M0", "写实度-20261215"));
        }
    }

    static M0RealismProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
        Debug.Log(Marker + " InitializeOnLoad: update callback registered");
    }

    /// <summary>批处理入口：把 CC0 新导入资产（贴图/材质/文件夹）的 Base64 meta guid 改写为 AssetDatabase 的 hex guid。
    /// 团结 2022.3 在 Refresh 导入新资产时会把 .meta 的 guid 写成 44 字符 Base64，而材质/场景引用的是内存 hex；
    /// 不修的话重启编辑器后贴图断链。这里只改 meta 文件文本，不 ImportAsset（避免它再写回 Base64）。</summary>
    public static void FixMetaGuids()
    {
        int fixedCount = 0, total = 0, skipped = 0;
        string dataRoot = Application.dataPath;
        string[] dirs = { Path.Combine(dataRoot, "Textures"), Path.Combine(dataRoot, "Materials", "CC0") };
        for (int d = 0; d < dirs.Length; d++)
        {
            if (!Directory.Exists(dirs[d])) continue;
            string[] allDirs = Directory.GetDirectories(dirs[d], "*", SearchOption.AllDirectories);
            for (int i = 0; i < allDirs.Length; i++)
            {
                string ap = ToAssetPath(allDirs[i], dataRoot);
                if (ap != null) fixedCount += FixOneMeta(ap, ref total, ref skipped);
            }
            fixedCount += FixOneMeta(ToAssetPath(dirs[d], dataRoot), ref total, ref skipped);
            string[] allFiles = Directory.GetFiles(dirs[d], "*", SearchOption.AllDirectories);
            for (int i = 0; i < allFiles.Length; i++)
            {
                if (allFiles[i].EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                string ap = ToAssetPath(allFiles[i], dataRoot);
                if (ap != null) fixedCount += FixOneMeta(ap, ref total, ref skipped);
            }
        }
        Debug.Log(Marker + " FixMetaGuids done: fixed=" + fixedCount + "; total=" + total + "; skipped=" + skipped);
        if (Application.isBatchMode) EditorApplication.delayCall += delegate { EditorApplication.Exit(0); };
    }

    private static string ToAssetPath(string fullPath, string dataRoot)
    {
        string norm = fullPath.Replace('\\', '/');
        string root = dataRoot.Replace('\\', '/').TrimEnd('/');
        if (!norm.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)) return null;
        return "Assets/" + norm.Substring(root.Length + 1);
    }

    private static int FixOneMeta(string assetPath, ref int total, ref int skipped)
    {
        string metaPath = assetPath + ".meta";
        if (!File.Exists(metaPath)) { skipped++; return 0; }
        total++;
        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (string.IsNullOrEmpty(guid) || guid.Length != 32)
        {
            skipped++;
            Debug.LogWarning(Marker + " FixMetaGuids skip (not hex): " + assetPath + " -> '" + guid + "'");
            return 0;
        }
        string text = File.ReadAllText(metaPath);
        string updated = System.Text.RegularExpressions.Regex.Replace(
            text, @"^guid: .+$", "guid: " + guid, System.Text.RegularExpressions.RegexOptions.Multiline);
        if (updated == text) return 0;
        File.WriteAllText(metaPath, updated, new System.Text.UTF8Encoding(false));
        return 1;
    }

    /// <summary>批处理入口。</summary>
    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode
                  + "; graphics=" + SystemInfo.graphicsDeviceType + "; unity=" + Application.unityVersion);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));

        try
        {
            Directory.CreateDirectory(OutDir);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log(Marker + " scene opened: " + scene.name + "; outDir=" + OutDir);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " scene open FAILED: " + e.Message);
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }

        try
        {
            PrepareCc0Assets();
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " prepare CC0 assets FAILED: " + e);
            Finish(false, "prepare-failed: " + e.Message);
            return;
        }

        SessionState.SetString(KeyStage, "request-play");
        EditorApplication.isPlaying = true;
        Debug.Log(Marker + " EditorApplication.isPlaying = true");
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;

        string stage = SessionState.GetString(KeyStage, "");
        if (stage == "done") return;

        long ticks;
        double elapsed = 0.0;
        if (long.TryParse(SessionState.GetString(KeyStartTicks, ""), NumberStyles.Integer,
                          CultureInfo.InvariantCulture, out ticks) && ticks > 0)
        {
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        }
        if (elapsed > TimeoutSeconds)
        {
            Debug.LogError(Marker + " TIMEOUT at stage=" + stage);
            Finish(false, "timeout at stage " + stage);
            return;
        }

        if (stage == "open-scene" || stage == "request-play" || stage == "waiting-play")
        {
            if (Application.isPlaying)
            {
                Debug.Log(Marker + " PLAY ENTERED: frame=" + Time.frameCount
                          + "; scene=" + SceneManager.GetActiveScene().name);
                SessionState.SetString(KeyStage, "preparing");
                _frame = 0;
                _cam = Camera.main;
            }
            return;
        }

        if (stage == "stopping-play")
        {
            bool stillPlaying = EditorApplication.isPlaying;
            long stopTicks;
            double stopElapsed = 0.0;
            if (long.TryParse(SessionState.GetString("M0Realism.StopTicks", ""), NumberStyles.Integer,
                              CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
            {
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            }
            // 正常：Play 已退出；兜底：退出 Play 卡住超过 6 秒也直接结束（产物已落盘）
            if (stillPlaying && stopElapsed < 6.0) return;
            Debug.Log(Marker + " PLAY EXITED (isPlaying=" + stillPlaying + ", waited="
                      + stopElapsed.ToString("F1", CultureInfo.InvariantCulture) + "s)");
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }

        if (!Application.isPlaying) return;

        if (stage == "preparing")
        {
            _frame++;
            if (_frame < WarmupFrames) return;

            if (_cam == null) _cam = Camera.main;
            if (_cam == null)
            {
                Finish(false, "no-camera");
                return;
            }

            ChaseCamera chase = _cam.GetComponent<ChaseCamera>();
            if (chase != null) chase.enabled = false;
            M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();
            if (hud != null) hud.visible = false;

            // 固定机位：非机动车道上方看前方道路、两侧建筑与路灯（同一机位拍三张）。
            _cam.transform.position = new Vector3(4.4f, 2.4f, 8f);
            _cam.transform.rotation = Quaternion.Euler(6f, 0f, 0f);
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.115f, 0.110f, 0.135f);
            _cam.fieldOfView = 62f;

            _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _rt.name = "M0RealismRT";
            _rt.antiAliasing = 1;
            _cam.targetTexture = _rt;

            _frame = 0;
            SessionState.SetString(KeyStage, "capture-a");
            Debug.Log(Marker + " preparing done; camera fixed at (4.4,2.4,8) rot (6,0,0); rt=" + Width + "x" + Height);
            return;
        }

        if (stage == "capture-a")
        {
            _frame++;
            if (_frame < SettleFrames) return;
            float avg = SaveRt("A-仅程序化材质.png");
            // 刚进 Play 时偶尔读到未渲染完的 RT（纯黑）；等几帧重试，最多 4 次。
            if (avg >= 0f && avg < 2f && _aRetries < 4)
            {
                _aRetries++;
                _frame = 0;
                Debug.Log(Marker + " capture-a too dark (avgLum=" + avg.ToString("F2", CultureInfo.InvariantCulture)
                          + "), retry " + _aRetries);
                return;
            }
            _swappedRenderers = SwapToCc0();
            _frame = 0;
            SessionState.SetString(KeyStage, "capture-b");
            Debug.Log(Marker + " capture-a done; swapped renderers=" + _swappedRenderers);
            return;
        }

        if (stage == "capture-b")
        {
            _frame++;
            if (_frame < SettleFrames) return;
            SaveRt("B-加CC0扫描材质.png");
            _hdriStatus = ApplyHdri(_cam);
            _frame = 0;
            SessionState.SetString(KeyStage, "capture-c");
            Debug.Log(Marker + " capture-b done; hdri=" + _hdriStatus);
            return;
        }

        if (stage == "capture-c")
        {
            _frame++;
            if (_frame < SettleFrames) return;
            SaveRt("C-加HDRI光照.png");
            bool ok = WriteJson();
            SessionState.SetBool(KeyOk, ok);
            // 先恢复相机目标与 RT，再退出 Play：带 targetTexture 退出 Play 会卡在域重载（2026-12-16 实测 TIMEOUT）
            if (_cam != null) _cam.targetTexture = null;
            RenderTexture.active = null;
            if (_rt != null)
            {
                _rt.Release();
                UnityEngine.Object.DestroyImmediate(_rt);
                _rt = null;
            }
            SessionState.SetString(KeyStage, "stopping-play");
            SessionState.SetString("M0Realism.StopTicks", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            EditorApplication.isPlaying = false;
            Debug.Log(Marker + " capture-c done; jsonOk=" + ok + "; stop play requested");
            return;
        }

    }

    // ---------------- 渲染与截图 ----------------

    private static float SaveRt(string fileName)
    {
        if (_rt == null)
        {
            Debug.LogError(Marker + " SaveRt: rt is null");
            return -1f;
        }
        RenderTexture.active = _rt;
        Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        Color32[] px = tex.GetPixels32();
        double sum = 0.0;
        int n = 0;
        for (int i = 0; i < px.Length; i += 97)
        {
            sum += (px[i].r + px[i].g + px[i].b) / 3.0;
            n++;
        }
        float avg = n > 0 ? (float)(sum / n) : 0f;
        string path = Path.Combine(OutDir, fileName);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        Debug.Log(Marker + " saved " + path + " (" + new FileInfo(path).Length + " bytes, avgLum="
                  + avg.ToString("F1", CultureInfo.InvariantCulture) + ")");
        return avg;
    }

    private static Material LoadMat(string name)
    {
        return AssetDatabase.LoadAssetAtPath<Material>(Cc0MatDir + "/" + name + ".mat");
    }

    private static int SwapToCc0()
    {
        Dictionary<string, Material> map = new Dictionary<string, Material>
        {
            { "M0_RoadWet", LoadMat("CC0_Asphalt") },
            { "M0_Sidewalk", LoadMat("CC0_ConcretePavement") },
            { "M0_BuildingA", LoadMat("CC0_BrickWall") },
            { "M0_BuildingB", LoadMat("CC0_Facade") },
            { "M0_BuildingC", LoadMat("CC0_PaintedConcrete") },
        };
        int swapped = 0;
        MeshRenderer[] renderers = UnityEngine.Object.FindObjectsOfType<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer r = renderers[i];
            if (r == null || r.sharedMaterial == null) continue;
            Material dst;
            if (map.TryGetValue(r.sharedMaterial.name, out dst) && dst != null)
            {
                r.sharedMaterial = dst;
                swapped++;
            }
        }
        return swapped;
    }

    private static string ApplyHdri(Camera cam)
    {
        Texture2D hdr = AssetDatabase.LoadAssetAtPath<Texture2D>(HdriAssetPath);
        if (hdr == null) return "hdr-missing";
        Shader skyShader = Shader.Find("Skybox/Panoramic");
        if (skyShader == null) return "skybox-shader-missing";

        Material sky = new Material(skyShader);
        sky.SetTexture("_MainTex", hdr);
        sky.SetFloat("_Exposure", 1.0f);
        sky.SetFloat("_Rotation", 0f);

        RenderSettings.skybox = sky;
        RenderSettings.ambientMode = AmbientMode.Skybox;
        RenderSettings.ambientIntensity = 1.0f;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        if (cam != null) cam.clearFlags = CameraClearFlags.Skybox;

        int probes = 0;
        ReflectionProbe[] all = UnityEngine.Object.FindObjectsOfType<ReflectionProbe>();
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null) continue;
            all[i].RenderProbe();
            probes++;
        }
        return "skybox=Skybox/Panoramic; ambient=Skybox; reflection=Skybox; probesRerendered=" + probes;
    }

    private static bool WriteJson()
    {
        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("M0RealismProbe（编辑器 Play 模式渲染到 RT）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("scene", JsonValue.String("Assets/Scenes/M0Demo.unity"));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("camera", JsonValue.String("pos=(4.4,2.4,8) rot=(6,0,0) fov=62（固定机位，禁用 ChaseCamera，隐藏 HUD）"));
        root.Set("swappedRenderers", JsonValue.Number(_swappedRenderers));
        root.Set("hdri", JsonValue.String(_hdriStatus));
        root.Set("cc0Materials", JsonValue.String("CC0_Asphalt(asphalt_02) / CC0_ConcretePavement(concrete_pavement) / CC0_BrickWall(brick_wall_006) / CC0_Facade(Facade021A) / CC0_PaintedConcrete(painted_concrete)"));
        root.Set("hdriSource", JsonValue.String("资产/HDRI/sunset_jhbcentral/sunset_jhbcentral_1k.hdr → " + HdriAssetPath));

        JsonValue files = JsonValue.NewArray();
        string[] names = { "A-仅程序化材质.png", "B-加CC0扫描材质.png", "C-加HDRI光照.png" };
        bool allExist = true;
        for (int i = 0; i < names.Length; i++)
        {
            string p = Path.Combine(OutDir, names[i]);
            bool exists = File.Exists(p);
            if (!exists) allExist = false;
            JsonValue f = JsonValue.NewObject();
            f.Set("file", JsonValue.String(names[i]));
            f.Set("exists", JsonValue.Bool(exists));
            f.Set("bytes", JsonValue.Number(exists ? new FileInfo(p).Length : 0));
            files.Add(f);
        }
        root.Set("files", files);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("threeImagesExist", JsonValue.Bool(allExist));
        checks.Set("cc0Swapped", JsonValue.Bool(_swappedRenderers > 0));
        checks.Set("hdriApplied", JsonValue.Bool(_hdriStatus.StartsWith("skybox=", StringComparison.Ordinal)));
        root.Set("checks", checks);

        bool pass = allExist && _swappedRenderers > 0 && _hdriStatus.StartsWith("skybox=", StringComparison.Ordinal);
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "realism-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass);
        return pass;
    }

    // ---------------- CC0 资产导入 ----------------

    private static void PrepareCc0Assets()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        string srcRoot = Path.Combine(repoRoot, "资产");

        // 1) 复制贴图（只复制需要的通道：diff/Color、nor/NormalGL、rough/Roughness、ao/AmbientOcclusion）
        for (int i = 0; i < Slugs.Length; i++)
        {
            string slug = Slugs[i];
            string srcDir = Path.Combine(srcRoot, "材质", slug);
            string dstDir = Path.Combine(Application.dataPath, "Textures", "CC0", slug);
            if (!Directory.Exists(srcDir)) continue;
            Directory.CreateDirectory(dstDir);
            string[] files = Directory.GetFiles(srcDir, "*.jpg");
            for (int k = 0; k < files.Length; k++)
            {
                string fn = Path.GetFileName(files[k]);
                if (!IsNeededChannel(fn)) continue;
                string dst = Path.Combine(dstDir, fn);
                if (!File.Exists(dst) || new FileInfo(dst).Length != new FileInfo(files[k]).Length)
                {
                    File.Copy(files[k], dst, true);
                }
            }
        }

        // 2) 复制 HDRI
        string hdriSrc = Path.Combine(srcRoot, "HDRI", "sunset_jhbcentral", "sunset_jhbcentral_1k.hdr");
        string hdriDst = Path.Combine(Application.dataPath, "Textures", "CC0", "HDRI", "sunset_jhbcentral_1k.hdr");
        Directory.CreateDirectory(Path.GetDirectoryName(hdriDst));
        if (!File.Exists(hdriDst) || new FileInfo(hdriDst).Length != new FileInfo(hdriSrc).Length)
        {
            File.Copy(hdriSrc, hdriDst, true);
        }

        AssetDatabase.Refresh();

        // 3) 设置贴图导入参数
        for (int i = 0; i < Slugs.Length; i++)
        {
            string slug = Slugs[i];
            string assetDir = Cc0TexDir + "/" + slug;
            if (!AssetDatabase.IsValidFolder(assetDir)) continue;
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { assetDir });
            for (int k = 0; k < guids.Length; k++)
            {
                string p = AssetDatabase.GUIDToAssetPath(guids[k]);
                string fn = Path.GetFileName(p).ToLowerInvariant();
                bool normal = fn.Contains("_nor_") || fn.Contains("normalgl");
                bool linear = fn.Contains("_rough_") || fn.Contains("roughness") || fn.Contains("_ao_") || fn.Contains("ambientocclusion");
                ConfigureTexture(p, normal, linear, false);
            }
        }
        ConfigureTexture(HdriAssetPath, false, true, true);

        // 4) 建 CC0 材质（URP/Lit）
        EnsureFolder(Cc0MatDir);
        CreateOrLoadLit("CC0_Asphalt", "asphalt_02", "asphalt_02_diff_1k.jpg", "asphalt_02_nor_1k.jpg", "asphalt_02_ao_1k.jpg",
            new Vector2(3f, 60f), 0.88f, 0f, true);
        CreateOrLoadLit("CC0_ConcretePavement", "concrete_pavement", "concrete_pavement_diff_1k.jpg", "concrete_pavement_nor_1k.jpg", "concrete_pavement_ao_1k.jpg",
            new Vector2(2f, 50f), 0.55f, 0f, false);
        CreateOrLoadLit("CC0_BrickWall", "brick_wall_006", "brick_wall_006_diff_1k.jpg", "brick_wall_006_nor_1k.jpg", "brick_wall_006_ao_1k.jpg",
            new Vector2(2f, 2f), 0.35f, 0f, false);
        CreateOrLoadLit("CC0_Facade", "Facade021A", "Facade021A_1K_Color.jpg", "Facade021A_1K_NormalGL.jpg", "Facade021A_1K_AmbientOcclusion.jpg",
            new Vector2(3f, 3f), 0.78f, 0.10f, false);
        CreateOrLoadLit("CC0_PaintedConcrete", "painted_concrete", "painted_concrete_diff_1k.jpg", "painted_concrete_nor_1k.jpg", "painted_concrete_ao_1k.jpg",
            new Vector2(2f, 2f), 0.42f, 0f, false);

        AssetDatabase.SaveAssets();
        Debug.Log(Marker + " CC0 assets prepared: textures=" + Cc0TexDir + "; materials=" + Cc0MatDir);
    }

    private static bool IsNeededChannel(string fileName)
    {
        string fn = fileName.ToLowerInvariant();
        return fn.Contains("_diff_") || fn.Contains("_color")
               || fn.Contains("_nor_") || fn.Contains("normalgl")
               || fn.Contains("_rough_") || fn.Contains("roughness")
               || fn.Contains("_ao_") || fn.Contains("ambientocclusion");
    }

    private static void ConfigureTexture(string assetPath, bool normal, bool linear, bool hdri)
    {
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        TextureImporter imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (imp == null) return;
        imp.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        imp.sRGBTexture = !normal && !linear;
        imp.maxTextureSize = 1024;
        imp.wrapMode = hdri ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        imp.mipmapEnabled = !hdri;
        imp.SaveAndReimport();
    }

    private static Material CreateOrLoadLit(string name, string slug, string diffFile, string norFile, string aoFile,
        Vector2 tiling, float smoothness, float metallic, bool clearCoat)
    {
        string matPath = Cc0MatDir + "/" + name + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (m == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            m = new Material(sh);
            m.name = name;
            AssetDatabase.CreateAsset(m, matPath);
            FixMetaGuid(matPath);
        }

        string dir = Cc0TexDir + "/" + slug + "/";
        Texture2D diff = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + diffFile);
        Texture2D nor = string.IsNullOrEmpty(norFile) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(dir + norFile);
        Texture2D ao = string.IsNullOrEmpty(aoFile) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(dir + aoFile);

        if (m.HasProperty("_BaseMap"))
        {
            m.SetTexture("_BaseMap", diff);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetTextureOffset("_BaseMap", Vector2.zero);
        }
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
        if (nor != null && m.HasProperty("_BumpMap"))
        {
            m.SetTexture("_BumpMap", nor);
            m.SetFloat("_BumpScale", 1f);
            m.EnableKeyword("_NORMALMAP");
        }
        if (ao != null && m.HasProperty("_OcclusionMap"))
        {
            m.SetTexture("_OcclusionMap", ao);
            m.SetFloat("_OcclusionStrength", 1f);
        }
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (clearCoat && m.HasProperty("_ClearCoatMask"))
        {
            m.SetFloat("_ClearCoatMask", 0.60f);
            if (m.HasProperty("_ClearCoatSmoothness")) m.SetFloat("_ClearCoatSmoothness", 0.95f);
            m.EnableKeyword("_CLEARCOAT");
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parent)) return;
        parent = parent.Replace("\\", "/");
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    private static void FixMetaGuid(string assetPath)
    {
        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (string.IsNullOrEmpty(guid) || guid.Length != 32) return;
        string metaPath = assetPath + ".meta";
        if (!File.Exists(metaPath)) return;
        string text = File.ReadAllText(metaPath);
        string updated = System.Text.RegularExpressions.Regex.Replace(
            text, @"^guid: .+$", "guid: " + guid, System.Text.RegularExpressions.RegexOptions.Multiline);
        if (updated == text) return;
        File.WriteAllText(metaPath, updated, new System.Text.UTF8Encoding(false));
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
    }

    private static void Finish(bool ok, string reason)
    {
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        if (Application.isBatchMode)
        {
            EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
        }
    }
}
