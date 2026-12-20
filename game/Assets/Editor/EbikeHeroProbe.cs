// 主角电鸡 V3（hero-v3-20261219）编辑器批处理验收探针：
//   在临时空场景里实例化 EB_电鸡精细.prefab（隐藏骑手旧网格与外卖箱，只拍电鸡本体），
//   搭建三灯影棚 + 实时反射探针 + ACES 后期，用 Camera.Render 直出多视角 PNG 到
//   验收/M0/电鸡模型精度升级-20261219/，并写 ebike-hero-probe.json（材质/网格门禁 + 逐图指标）。
// 批处理入口：
//   Tuanjie.exe -batchmode -quit -projectPath <game> -executeMethod EbikeHeroProbe.Run -logFile <log>
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class EbikeHeroProbe
{
    private const string Marker = "[EBIKE-HERO]";
    private const string PrefabPath = "Assets/Models/EbikeDetail/EB_电鸡精细.prefab";
    private const string EvidenceRel = "验收/M0/电鸡模型精度升级-20261219";
    private const int Width = 1600;
    private const int Height = 1000;

    private struct Shot
    {
        public string File;
        public Vector3 Eye;
        public Vector3 Target;
        public float Fov;
        public Shot(string f, Vector3 e, Vector3 t, float fov) { File = f; Eye = e; Target = t; Fov = fov; }
    }

    private static readonly Shot[] Shots =
    {
        new Shot("01-前四分之三.png", new Vector3(1.55f, 1.12f, 2.75f), new Vector3(0f, 0.62f, 0.02f), 28f),
        new Shot("02-后四分之三.png", new Vector3(-1.55f, 1.16f, -2.70f), new Vector3(0f, 0.62f, -0.02f), 28f),
        new Shot("03-正侧视.png", new Vector3(3.35f, 0.86f, 0f), new Vector3(0f, 0.60f, 0f), 25f),
        new Shot("04-大灯仪表近景.png", new Vector3(0.62f, 1.22f, 1.42f), new Vector3(0f, 0.94f, 0.50f), 27f),
        new Shot("05-牌照尾灯近景.png", new Vector3(-0.52f, 0.80f, -1.52f), new Vector3(0f, 0.60f, -0.74f), 30f),
        new Shot("06-前轮前叉近景.png", new Vector3(0.95f, 0.30f, 1.18f), new Vector3(0f, 0.26f, 0.60f), 28f),
        new Shot("07-轮毂电机与减震近景.png", new Vector3(-0.95f, 0.42f, -1.05f), new Vector3(-0.02f, 0.30f, -0.56f), 30f),
    };

    public static void Run()
    {
        try
        {
            string gameRoot = Directory.GetParent(Application.dataPath).FullName.Replace("\\", "/");
            string projectRoot = Directory.GetParent(gameRoot).FullName.Replace("\\", "/");
            string outDir = projectRoot + "/" + EvidenceRel;
            Directory.CreateDirectory(outDir);
            Debug.Log(Marker + " begin; out=" + outDir + " batch=" + Application.isBatchMode);

            // ---------- 1. 临时空场景 ----------
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.60f, 0.72f);
            RenderSettings.ambientEquatorColor = new Color(0.30f, 0.32f, 0.36f);
            RenderSettings.ambientGroundColor = new Color(0.12f, 0.115f, 0.11f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1.0f;
            QualitySettings.shadowDistance = 12f;

            // 影棚天空（只用于金属反射与环境光，相机背景仍是纯色）
            Shader skyShader = Shader.Find("Skybox/Procedural");
            if (skyShader != null)
            {
                Material sky = new Material(skyShader);
                sky.SetFloat("_SunSize", 0.035f);
                sky.SetFloat("_AtmosphereThickness", 0.90f);
                sky.SetColor("_SkyTint", new Color(0.42f, 0.47f, 0.56f));
                sky.SetColor("_GroundColor", new Color(0.06f, 0.06f, 0.065f));
                sky.SetFloat("_Exposure", 0.35f);
                // 把程序化天空的太阳转到 +Z（车尾方向），避免相机 01（朝 -Z 看）在光滑地面/金属上反射到刺眼的天空太阳
                if (sky.HasProperty("_Rotation")) sky.SetFloat("_Rotation", 180f);
                RenderSettings.skybox = sky;
            }

            // ---------- 2. 灯光 ----------
            // 三灯影棚（按灯位 + LookAt 定向，避免欧拉角方向歧义）：
            // 暖主光在右前上方，冷补光在左前方，冷轮廓光在左后上方勾边
            CreateLightAt("KeyLight", new Vector3(2.4f, 3.6f, 3.8f), new Vector3(0f, 0.62f, 0f), new Color(1.0f, 0.92f, 0.80f), 2.65f, true);
            CreateLightAt("FillLight", new Vector3(-3.2f, 1.6f, 2.6f), new Vector3(0f, 0.62f, 0f), new Color(0.62f, 0.76f, 1.0f), 0.95f, false);
            CreateLightAt("RimLight", new Vector3(-1.2f, 2.6f, -4.2f), new Vector3(0f, 0.62f, 0f), new Color(0.80f, 0.89f, 1.0f), 1.90f, false);
            // 正面柔光（无阴影）：保证 01/04/06 等正面机位的前围、头罩与仪表有清晰可读的受光面
            CreateLightAt("FrontFill", new Vector3(2.0f, 1.6f, 3.2f), new Vector3(0f, 0.62f, 0f), new Color(1.0f, 0.95f, 0.88f), 1.45f, false);

            // ---------- 3. 地面 ----------
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "StudioFloor";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(1.6f, 1f, 1.6f);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");
            Material floorMat = new Material(lit);
            floorMat.SetColor("_BaseColor", new Color(0.060f, 0.062f, 0.068f));
            floorMat.SetColor("_Color", new Color(0.060f, 0.062f, 0.068f));
            floorMat.SetFloat("_Metallic", 0.0f);
            floorMat.SetFloat("_Smoothness", 0.06f);
            // 影棚地面用纯漫反射：关掉高光与环境反射，避免低机位视角把轮廓光反射成整片白地
            floorMat.SetFloat("_SpecularHighlights", 0f);
            floorMat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            floorMat.SetFloat("_EnvironmentReflections", 0f);
            floorMat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            ground.GetComponent<Renderer>().sharedMaterial = floorMat;
            ground.GetComponent<Collider>().enabled = false;
            Debug.Log(Marker + " floor shader=" + (floorMat.shader != null ? floorMat.shader.name : "NULL") + " litFound=" + (lit != null) + " base=" + floorMat.GetColor("_BaseColor"));

            // ---------- 4. 实例化电鸡 ----------
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Finish(outDir, false, "prefab missing", new List<string>(), null); return; }
            GameObject bike = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            bike.transform.position = Vector3.zero;
            bike.transform.rotation = Quaternion.identity;
            // 只拍电鸡本体：隐藏旧骑手（运行时由 RiderAntony 替换）与外卖箱（配送变体才激活）
            int hidden = 0;
            foreach (Transform t in bike.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("Rider_") || t.name == "Delivery_Box")
                {
                    if (t.gameObject.activeSelf) hidden++;
                    t.gameObject.SetActive(false);
                }
            }

            // ---------- 5. 相机 + 实时反射探针 + 后期 ----------
            var camGo = new GameObject("HeroCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.020f, 0.024f, 0.032f);
            cam.nearClipPlane = 0.04f;
            cam.farClipPlane = 80f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            UniversalAdditionalCameraData camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;
            camData.antialiasing = AntialiasingMode.None;
            camData.renderShadows = true;

            var probeGo = new GameObject("StudioReflectionProbe");
            probeGo.transform.position = new Vector3(0f, 1.1f, 0f);
            ReflectionProbe rp = probeGo.AddComponent<ReflectionProbe>();
            rp.mode = ReflectionProbeMode.Realtime;
            rp.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            rp.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            rp.clearFlags = ReflectionProbeClearFlags.Skybox;
            rp.size = new Vector3(30f, 30f, 30f);
            rp.resolution = 256;
            rp.hdr = true;
            rp.importance = 1;
            rp.boxProjection = false;
            rp.RenderProbe();
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = rp.realtimeTexture != null ? rp.realtimeTexture : rp.texture;

            // 后期：ACES 色调映射 + 轻 Bloom
            var volGo = new GameObject("HeroPostVolume");
            Volume vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 20f;
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            Tonemapping tm = profile.Add<Tonemapping>(true);
            tm.mode.value = TonemappingMode.ACES;
            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.value = 1.05f;
            bloom.intensity.value = 0.32f;
            bloom.scatter.value = 0.62f;
            Vignette vig = profile.Add<Vignette>(true);
            vig.intensity.value = 0.24f;
            vig.smoothness.value = 0.42f;
            ColorAdjustments ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.value = 0.85f;
            ca.contrast.value = 8f;
            ca.saturation.value = 6f;
            vol.sharedProfile = profile;

            // ---------- 6. 材质 / 网格门禁 ----------
            var matReport = CollectMaterialReport(bike);
            var meshReport = CollectMeshReport(bike);
            bool gates = (bool)meshReport["gatesPass"] && (bool)matReport["gatesPass"];
            Debug.Log(Marker + " gates=" + gates + " hiddenLegacyNodes=" + hidden);

            // ---------- 7. 逐视角渲染 ----------
            // 预热一次：批处理首次渲染会触发 URP 变体/阴影图初始化，直接出图可能丢掉首帧灯光；先用小 RT 渲染丢弃
            {
                Camera wc = cam;
                wc.transform.position = Shots[0].Eye;
                wc.transform.LookAt(Shots[0].Target, Vector3.up);
                wc.fieldOfView = Shots[0].Fov;
                RenderTexture warm = new RenderTexture(320, 200, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                warm.Create();
                RenderCameraTo(wc, warm);
                RenderTexture prevA = RenderTexture.active;
                RenderTexture.active = warm;
                Texture2D wipe = new Texture2D(320, 200, TextureFormat.RGB24, false);
                wipe.ReadPixels(new Rect(0, 0, 320, 200), 0, 0);
                RenderTexture.active = prevA;
                UnityEngine.Object.DestroyImmediate(wipe);
                warm.Release();
                UnityEngine.Object.DestroyImmediate(warm);
                // 再渲染一次相同视角（这次结果也丢弃），确保首帧管线状态完全建立
                warm = new RenderTexture(320, 200, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                warm.Create();
                RenderCameraTo(wc, warm);
                warm.Release();
                UnityEngine.Object.DestroyImmediate(warm);
                Debug.Log(Marker + " warmup done");
            }
            var shotLines = new List<string>();
            bool allShotsOk = true;
            foreach (Shot s in Shots)
            {
                cam.transform.position = s.Eye;
                cam.transform.LookAt(s.Target, Vector3.up);
                cam.fieldOfView = s.Fov;
                string path = outDir + "/" + s.File;
                ImgMetric m;
                bool ok = RenderShot(cam, path, Width, Height, out m);
                if (!ok) allShotsOk = false;
                Debug.Log(Marker + " shot " + s.File + " ok=" + ok + " bytes=" + m.bytes + " meanLum=" + m.meanLum.ToString("F1", CultureInfo.InvariantCulture) + " edge=" + m.edgeDensity.ToString("F1", CultureInfo.InvariantCulture));
                shotLines.Add(ShotJson(s, path, ok, m));
            }

            // ---------- 8. 车漆变体验证：把 EBDetail_Body 换成 M0Art_Paint_Blue 再拍一张 ----------
            Material paintBlue = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M0Art/M0Art_Paint_Blue.mat");
            Material bodyMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/EbikeDetail/EBDetail_Body.mat");
            var swapped = new List<KeyValuePair<Renderer, Material>>();
            bool variantSwapped = false;
            if (paintBlue != null && bodyMat != null)
            {
                foreach (Renderer r in bike.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.sharedMaterial == bodyMat)
                    {
                        swapped.Add(new KeyValuePair<Renderer, Material>(r, r.sharedMaterial));
                        r.sharedMaterial = paintBlue;
                    }
                }
                variantSwapped = swapped.Count > 0;
            }
            {
                var vShot = new Shot("08-车漆变体-蓝.png", new Vector3(2.15f, 1.08f, 1.70f), new Vector3(0f, 0.62f, 0.02f), 30f);
                cam.transform.position = vShot.Eye;
                cam.transform.LookAt(vShot.Target, Vector3.up);
                cam.fieldOfView = vShot.Fov;
                string vpath = outDir + "/" + vShot.File;
                ImgMetric vm;
                bool vok = RenderShot(cam, vpath, Width, Height, out vm);
                if (!vok) allShotsOk = false;
                Debug.Log(Marker + " shot " + vShot.File + " ok=" + vok + " bytes=" + vm.bytes + " meanLum=" + vm.meanLum.ToString("F1", CultureInfo.InvariantCulture));
                shotLines.Add(ShotJson(vShot, vpath, vok, vm));
            }
            foreach (var kv in swapped) kv.Key.sharedMaterial = kv.Value;

            bool pass = gates && allShotsOk && variantSwapped;
            WriteReport(outDir, pass, gates, allShotsOk, variantSwapped, hidden, matReport, meshReport, shotLines);
            Debug.Log(Marker + " done. pass=" + pass + " report=" + outDir + "/ebike-hero-probe.json");
            if (!pass && Application.isBatchMode) EditorApplication.Exit(3);
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " FAILED: " + e);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }

    private static Light CreateLightAt(string name, Vector3 pos, Vector3 target, Color color, float intensity, bool shadows)
    {
        var go = new GameObject(name);
        go.transform.position = pos;
        go.transform.LookAt(target, Vector3.up);
        Light l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.color = color;
        l.intensity = intensity;
        l.shadows = shadows ? LightShadows.Soft : LightShadows.None;
        l.shadowStrength = 0.82f;
        l.shadowBias = 0.03f;
        l.shadowNormalBias = 0.35f;
        return l;
    }

    private struct ImgMetric { public long bytes; public double meanLum; public double p95; public double darkRatio; public double edgeDensity; }

    private static void RenderCameraTo(Camera cam, RenderTexture rt)
    {
        // URP 下 Camera.Render() 可能回落到内置管线；优先通过 RenderPipeline.SubmitRenderRequest(StandardRequest)
        // 走当前活动的 URP 管线与后期。用反射调用以兼容不同 2022.3 小版本；失败则回退 Camera.Render。
        cam.targetTexture = rt;
        bool done = false;
        try
        {
            Type asm = typeof(RenderPipeline).Assembly.GetType("UnityEngine.Rendering.RenderPipeline+StandardRequest");
            if (asm == null) asm = typeof(RenderPipeline).Assembly.GetType("UnityEngine.Rendering.StandardRequest");
            if (asm != null && GraphicsSettings.currentRenderPipeline != null)
            {
                object req = Activator.CreateInstance(asm);
                var prop = asm.GetProperty("destination");
                if (prop != null && prop.CanWrite) prop.SetValue(req, rt);
                foreach (var mi in typeof(RenderPipeline).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                {
                    if (mi.Name == "SubmitRenderRequest" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 2)
                    {
                        mi.MakeGenericMethod(asm).Invoke(null, new object[] { cam, req });
                        done = true;
                        break;
                    }
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning(Marker + " StandardRequest 回退 Camera.Render: " + (e.InnerException != null ? e.InnerException.Message : e.Message));
            done = false;
        }
        if (!done)
        {
            Debug.LogWarning(Marker + " 使用 Camera.Render() 渲染（StandardRequest 不可用）");
            cam.Render();
        }
        cam.targetTexture = null;
    }

    private static bool RenderShot(Camera cam, string path, int w, int h, out ImgMetric m)
    {
        m = new ImgMetric();
        try
        {
            RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.antiAliasing = 4;
            rt.name = "EbikeHeroProbeRT";
            rt.Create();
            RenderCameraTo(cam, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            byte[] bytes = tex.EncodeToPNG();
            File.WriteAllBytes(path, bytes);
            Color32[] px = tex.GetPixels32();
            RenderTexture.active = prev;
            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            m = ComputeMetrics(px, w, h);
            m.bytes = bytes.Length;
            return bytes.Length > 20000;
        }
        catch (Exception e)
        {
            Debug.LogError(Marker + " shot failed " + path + ": " + e.Message);
            return false;
        }
    }

    private static ImgMetric ComputeMetrics(Color32[] px, int w, int h)
    {
        int n = px.Length;
        double sumL = 0; int dark = 0; int bright = 0;
        int[] hist = new int[256];
        double sumSat = 0;
        for (int i = 0; i < n; i++)
        {
            double r = px[i].r, g = px[i].g, b = px[i].b;
            double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            sumL += l; hist[(int)Math.Min(255, l)]++;
            if (l < 12.0) dark++;
            if (l > 235.0) bright++;
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            sumSat += (mx - mn);
        }
        int acc = 0, p95 = 255;
        int target = (int)(n * 0.95);
        for (int i = 0; i < 256; i++) { acc += hist[i]; if (acc >= target) { p95 = i; break; } }
        // 边缘密度 & 饱和度（粗粒度）
        double edge = 0;
        int samples = 0;
        for (int y = 4; y < h - 4; y += 2)
        {
            for (int x = 4; x < w - 4; x += 2)
            {
                int i0 = y * w + x;
                int i1 = (y + 2) * w + x;
                int i2 = y * w + (x + 2);
                double l0 = 0.2126 * px[i0].r + 0.7152 * px[i0].g + 0.0722 * px[i0].b;
                double l1 = 0.2126 * px[i1].r + 0.7152 * px[i1].g + 0.0722 * px[i1].b;
                double l2 = 0.2126 * px[i2].r + 0.7152 * px[i2].g + 0.0722 * px[i2].b;
                edge += Math.Abs(l0 - l1) + Math.Abs(l0 - l2);
                samples++;
            }
        }
        ImgMetric m = new ImgMetric();
        m.meanLum = sumL / n;
        m.p95 = p95;
        m.darkRatio = (double)dark / n;
        m.edgeDensity = samples > 0 ? edge / samples : 0;
        return m;
    }

    private static Dictionary<string, object> CollectMaterialReport(GameObject bike)
    {
        var rep = new Dictionary<string, object>();
        Func<string, Material> load = p => AssetDatabase.LoadAssetAtPath<Material>(p);
        Material body = load("Assets/Materials/EbikeDetail/EBDetail_Body.mat");
        Material dark = load("Assets/Materials/EbikeDetail/EBDetail_Dark.mat");
        Material metal = load("Assets/Materials/EbikeDetail/EBDetail_Metal.mat");
        Material tire = load("Assets/Materials/EbikeDetail/EBDetail_Tire.mat");
        Material plate = load("Assets/Materials/EbikeDetail/EBDetail_Plate.mat");
        Func<Material, bool> hasNormal = m => m != null && m.GetTexture("_BumpMap") != null && m.IsKeywordEnabled("_NORMALMAP");
        Func<Material, bool> hasMask = m => m != null && m.GetTexture("_MetallicGlossMap") != null && m.IsKeywordEnabled("_METALLICSPECGLOSSMAP");
        Func<Material, bool> hasBase = m => m != null && m.GetTexture("_BaseMap") != null;
        bool bodyOk = hasNormal(body);
        bool darkOk = hasNormal(dark) && hasMask(dark);
        bool metalOk = hasNormal(metal) && hasMask(metal);
        bool tireOk = hasNormal(tire);
        bool plateOk = hasBase(plate);
        int paintNormalCount = 0;
        string[] variants = { "Graphite", "Blue", "Red", "White", "Teal" };
        foreach (string v in variants)
        {
            Material pm = load("Assets/Materials/M0Art/M0Art_Paint_" + v + ".mat");
            if (hasNormal(pm)) paintNormalCount++;
        }
        // 实例上的渲染器检查
        int activeRenderers = 0; int untextured = 0;
        bool plateRenderer = false;
        foreach (Renderer r in bike.GetComponentsInChildren<Renderer>(true))
        {
            if (!r.gameObject.activeInHierarchy) continue;
            activeRenderers++;
            Material m = r.sharedMaterial;
            if (m == null) untextured++;
            if (r.gameObject.name == "EB_Plate" && m != null && m.name == "EBDetail_Plate") plateRenderer = true;
        }
        rep["bodyNormal"] = bodyOk;
        rep["darkNormalAndMask"] = darkOk;
        rep["metalNormalAndMask"] = metalOk;
        rep["tireNormal"] = tireOk;
        rep["plateBaseMap"] = plateOk;
        rep["plateRendererActive"] = plateRenderer;
        rep["paintVariantsNormalCount"] = paintNormalCount;
        rep["activeRenderersScooterOnly"] = activeRenderers;
        rep["missingMaterialCount"] = untextured;
        rep["gatesPass"] = bodyOk && darkOk && metalOk && tireOk && plateOk && plateRenderer && paintNormalCount == 5 && untextured == 0;
        return rep;
    }

    private static Dictionary<string, object> CollectMeshReport(GameObject bike)
    {
        var rep = new Dictionary<string, object>();
        int tris = 0, verts = 0;
        Transform eb = FindDeep(bike.transform, "EB_Body");
        Mesh ebMesh = eb != null ? eb.GetComponent<MeshFilter>().sharedMesh : null;
        bool shellOk = ebMesh != null && ebMesh.vertexCount >= 500 && ebMesh.triangles.Length / 3 >= 700
                       && ebMesh.bounds.size.z >= 1.2f && ebMesh.normals.Length == ebMesh.vertexCount;
        foreach (MeshFilter mf in bike.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            tris += mf.sharedMesh.triangles.Length / 3;
            verts += mf.sharedMesh.vertexCount;
        }
        rep["totalVertices"] = verts;
        rep["totalTriangles"] = tris;
        rep["ebBodyVertexCount"] = ebMesh != null ? ebMesh.vertexCount : 0;
        rep["ebBodyTriangles"] = ebMesh != null ? ebMesh.triangles.Length / 3 : 0;
        rep["ebBodyBoundsZ"] = ebMesh != null ? Math.Round(ebMesh.bounds.size.z, 3) : 0.0;
        rep["ebBodyNormalsMatch"] = ebMesh != null && ebMesh.normals.Length == ebMesh.vertexCount;
        rep["scooterShellOk"] = shellOk;
        rep["gatesPass"] = shellOk && tris > 20000 && tris <= 45000;
        return rep;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        for (int i = 0; i < root.childCount; i++)
        {
            Transform c = root.GetChild(i);
            if (c.name == name) return c;
            Transform r = FindDeep(c, name);
            if (r != null) return r;
        }
        return null;
    }

    private static string ShotJson(Shot s, string path, bool ok, ImgMetric m)
    {
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("    {\"file\": \"").Append(s.File).Append("\", \"rendered\": ").Append(ok ? "true" : "false")
          .Append(", \"bytes\": ").Append(m.bytes)
          .Append(", \"eye\": [").Append(s.Eye.x.ToString("0.###", ci)).Append(", ").Append(s.Eye.y.ToString("0.###", ci)).Append(", ").Append(s.Eye.z.ToString("0.###", ci)).Append("]")
          .Append(", \"target\": [").Append(s.Target.x.ToString("0.###", ci)).Append(", ").Append(s.Target.y.ToString("0.###", ci)).Append(", ").Append(s.Target.z.ToString("0.###", ci)).Append("]")
          .Append(", \"fov\": ").Append(s.Fov.ToString("0.##", ci))
          .Append(", \"meanLum\": ").Append(m.meanLum.ToString("0.0", ci))
          .Append(", \"p95\": ").Append(m.p95.ToString("0", ci))
          .Append(", \"darkRatio\": ").Append(m.darkRatio.ToString("0.000", ci))
          .Append(", \"edgeDensity\": ").Append(m.edgeDensity.ToString("0.0", ci))
          .Append("}");
        return sb.ToString();
    }

    private static void WriteReport(string outDir, bool pass, bool gates, bool allShotsOk, bool variantSwapped,
        int hidden, Dictionary<string, object> matReport, Dictionary<string, object> meshReport, List<string> shotLines)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"generatedBy\": \"EbikeHeroProbe（团结引擎编辑器批处理，Camera.Render 直出，非 Play 模式）\",\n");
        sb.Append("  \"date\": \"2026-12-19\",\n");
        sb.Append("  \"asset\": \"EB_电鸡精细（hero-v3-20261219）\",\n");
        sb.Append("  \"prefab\": \"").Append(PrefabPath).Append("\",\n");
        sb.Append("  \"scene\": \"临时空场景 + 四灯影棚（右前上暖主光/左前冷补光/左后上冷轮廓光/正面柔光）+ 实时反射探针 + ACES/Bloom/Vignette/ColorAdjustments 后期；地面深灰纯漫反射影棚地胶（关闭高光与环境反射）；首帧前预热两次渲染\",\n");
        sb.Append("  \"hiddenLegacyNodes\": ").Append(hidden).Append(",\n");
        sb.Append("  \"note\": \"仅拍电鸡本体：隐藏旧骑手 5 网格（运行时由 RiderAntony 替换）与外卖箱（配送变体才激活）；不影响 prefab 本身\",\n");
        sb.Append("  \"resolution\": [").Append(Width).Append(", ").Append(Height).Append("],\n");
        sb.Append("  \"materials\": {\n");
        int i = 0;
        foreach (var kv in matReport)
        {
            sb.Append("    \"").Append(kv.Key).Append("\": ");
            AppendValue(sb, kv.Value);
            sb.Append(++i < matReport.Count ? ",\n" : "\n");
        }
        sb.Append("  },\n");
        sb.Append("  \"mesh\": {\n");
        i = 0;
        foreach (var kv in meshReport)
        {
            sb.Append("    \"").Append(kv.Key).Append("\": ");
            AppendValue(sb, kv.Value);
            sb.Append(++i < meshReport.Count ? ",\n" : "\n");
        }
        sb.Append("  },\n");
        sb.Append("  \"paintVariantSwapped\": ").Append(variantSwapped ? "true" : "false").Append(",\n");
        sb.Append("  \"allShotsRendered\": ").Append(allShotsOk ? "true" : "false").Append(",\n");
        sb.Append("  \"shots\": [\n").Append(string.Join(",\n", shotLines)).Append("\n  ],\n");
        sb.Append("  \"pass\": ").Append(pass ? "true" : "false").Append("\n}\n");
        File.WriteAllText(outDir + "/ebike-hero-probe.json", sb.ToString(), new UTF8Encoding(false));
    }

    private static void AppendValue(StringBuilder sb, object v)
    {
        var ci = CultureInfo.InvariantCulture;
        if (v is bool) sb.Append(((bool)v) ? "true" : "false");
        else if (v is int) sb.Append(((int)v).ToString(ci));
        else if (v is double) sb.Append(((double)v).ToString("0.###", ci));
        else sb.Append("\"").Append(v).Append("\"");
    }

    private static void Finish(string outDir, bool pass, string reason, List<string> shots, object extra)
    {
        Debug.LogError(Marker + " early finish pass=" + pass + " reason=" + reason);
        if (Application.isBatchMode) EditorApplication.Exit(3);
    }
}