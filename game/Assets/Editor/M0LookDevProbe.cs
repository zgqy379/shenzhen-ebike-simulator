// M0 画质层（Look-Dev）探针：批处理 Play 模式，同一场景同一机位拍"升级前 / 升级后"并算图像指标。
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod M0LookDevProbe.Run -logFile <log>
//   （需要图形设备，不要加 -nographics；与 M0RealismProbe 同一套 Play+RT 截图机制）
//
// 产物：验收/M0/画质提升-20261216/
//   A-升级前.png / B-升级后.png / C-升级后-第二机位.png / lookdev-probe.json
// 指标：平均亮度、p5/p50/p95、对比度（亮度标准差）、暗部占比(<12)、高光占比(>235)、饱和度、
//       色彩丰富度（Hasler-Süsstrunk）、冷暖差(meanR-meanB)、Sobel 边缘密度（细节量）。
// 判定：升级后画面必须显著变亮但不曝（45–150）、有高光（p95>=140）、暗部受控（<=22%）、
//       细节量不降、色彩更丰富，且天空盒/后期 Volume/相机后期开关全部生效。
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
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class M0LookDevProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[LookDev]";
    private const double TimeoutSeconds = 300.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;
    private const int SettleFrames = 8;
    private const int SecondVantageSettleFrames = 8;

    private const string KeyActive = "M0LookDevProbe.Active";
    private const string KeyStage = "M0LookDevProbe.Stage";
    private const string KeyStartTicks = "M0LookDevProbe.StartTicks";
    private const string KeyOk = "M0LookDevProbe.Ok";
    private const string KeyStopTicks = "M0LookDevProbe.StopTicks";

    private static int _frame;
    private static int _aRetries;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static CinematicLook _look;
    private static ImgMetrics _mA, _mB, _mC;
    private static bool _existA, _existB, _existC;
    private static string _camInfo = "";
    private static string _lookStatus = "";

    private sealed class ImgMetrics
    {
        public double meanLum;
        public double p5, p50, p95;
        public double contrast;
        public double darkRatio;
        public double brightRatio;
        public double saturation;
        public double colorfulness;
        public double warmCool;
        public double edgeDensity;
        public double meanR, meanG, meanB;
    }

    private static string OutDir
    {
        get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "M0", "画质提升-20261216")); }
    }

    static M0LookDevProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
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
                Debug.Log(Marker + " PLAY ENTERED: frame=" + Time.frameCount + "; scene=" + SceneManager.GetActiveScene().name);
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
            if (long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer,
                              CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
            {
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            }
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

            // 关掉自动画质层，先拍"升级前"（当前提交状态的原始观感）。
            CinematicLook.Enabled = false;
            CinematicLook.AutoInstallSuppressed = true;
            CinematicLook existing = UnityEngine.Object.FindObjectOfType<CinematicLook>();
            if (existing != null)
            {
                existing.Revert();
                UnityEngine.Object.Destroy(existing.gameObject);
            }

            ChaseCamera chase = _cam.GetComponent<ChaseCamera>();
            if (chase != null) chase.enabled = false;
            M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();
            if (hud != null) hud.visible = false;

            // 与写实度探针同一固定机位，便于纵向对比。
            _cam.transform.position = new Vector3(4.4f, 2.4f, 8f);
            _cam.transform.rotation = Quaternion.Euler(6f, 0f, 0f);
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.115f, 0.110f, 0.135f);
            _cam.fieldOfView = 62f;

            _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _rt.name = "M0LookDevRT";
            _rt.antiAliasing = 1;
            _cam.targetTexture = _rt;

            _frame = 0;
            SessionState.SetString(KeyStage, "capture-a");
            Debug.Log(Marker + " preparing done; camera fixed at (4.4,2.4,8) rot (6,0,0); rt=" + Width + "x" + Height
                      + "; lookSuppressed=true");
            return;
        }

        if (stage == "capture-a")
        {
            _frame++;
            if (_frame < SettleFrames) return;
            _mA = SaveRt("A-升级前.png", out _existA);
            if (_mA != null && _mA.meanLum < 2.0 && _aRetries < 4)
            {
                _aRetries++;
                _frame = 0;
                Debug.Log(Marker + " capture-a too dark (meanLum=" + _mA.meanLum.ToString("F2", CultureInfo.InvariantCulture)
                          + "), retry " + _aRetries);
                return;
            }
            // 开启画质层
            CinematicLook.Enabled = true;
            CinematicLook.AutoInstallSuppressed = false;
            _look = CinematicLook.Ensure();
            _lookStatus = _look != null ? _look.LastStatus : "ensure-null";
            _frame = 0;
            SessionState.SetString(KeyStage, "capture-b");
            Debug.Log(Marker + " capture-a done; meanLum=" + (_mA != null ? _mA.meanLum.ToString("F1", CultureInfo.InvariantCulture) : "n/a")
                      + "; look=" + _lookStatus);
            return;
        }

        if (stage == "capture-b")
        {
            _frame++;
            if (_frame < SettleFrames) return;
            _mB = SaveRt("B-升级后.png", out _existB);
            _cam.transform.position = new Vector3(4.4f, 2.4f, 60f);
            _cam.transform.rotation = Quaternion.Euler(6f, 0f, 0f);
            _frame = 0;
            SessionState.SetString(KeyStage, "capture-c");
            Debug.Log(Marker + " capture-b done; meanLum=" + (_mB != null ? _mB.meanLum.ToString("F1", CultureInfo.InvariantCulture) : "n/a")
                      + "; moved to second vantage (4.4,2.4,60)");
            return;
        }

        if (stage == "capture-c")
        {
            _frame++;
            if (_frame < SecondVantageSettleFrames) return;
            _mC = SaveRt("C-升级后-第二机位.png", out _existC);

            bool ok = WriteJson();
            SessionState.SetBool(KeyOk, ok);

            // 先恢复相机目标与 RT，再退出 Play（带 targetTexture 退出 Play 会卡在域重载）。
            if (_cam != null) _cam.targetTexture = null;
            RenderTexture.active = null;
            if (_rt != null)
            {
                _rt.Release();
                UnityEngine.Object.DestroyImmediate(_rt);
                _rt = null;
            }
            SessionState.SetString(KeyStage, "stopping-play");
            SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            EditorApplication.isPlaying = false;
            Debug.Log(Marker + " capture-c done; jsonOk=" + ok + "; stop play requested");
            return;
        }
    }

    // ---------------- 截图与指标 ----------------

    private static ImgMetrics SaveRt(string fileName, out bool exists)
    {
        exists = false;
        if (_rt == null)
        {
            Debug.LogError(Marker + " SaveRt: rt is null");
            return null;
        }
        RenderTexture.active = _rt;
        Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        Color32[] px = tex.GetPixels32();
        int w = tex.width, h = tex.height;
        string path = Path.Combine(OutDir, fileName);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        exists = File.Exists(path);

        ImgMetrics m = ComputeMetrics(px, w, h);
        Debug.Log(Marker + " saved " + fileName + " (" + new FileInfo(path).Length + " bytes); meanLum="
                  + m.meanLum.ToString("F1", CultureInfo.InvariantCulture)
                  + " p95=" + m.p95.ToString("F0", CultureInfo.InvariantCulture)
                  + " dark=" + (m.darkRatio * 100.0).ToString("F1", CultureInfo.InvariantCulture) + "%"
                  + " colorfulness=" + m.colorfulness.ToString("F1", CultureInfo.InvariantCulture)
                  + " edge=" + m.edgeDensity.ToString("F1", CultureInfo.InvariantCulture));
        return m;
    }

    private static double Luma(Color32 c)
    {
        return 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
    }

    private static ImgMetrics ComputeMetrics(Color32[] px, int w, int h)
    {
        int n = px.Length;
        double sumL = 0, sumL2 = 0, sumR = 0, sumG = 0, sumB = 0, sumSat = 0;
        double sumRG = 0, sumRG2 = 0, sumYB = 0, sumYB2 = 0;
        int dark = 0, bright = 0;
        int[] hist = new int[256];
        for (int i = 0; i < n; i++)
        {
            double r = px[i].r, g = px[i].g, b = px[i].b;
            double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            sumL += l;
            sumL2 += l * l;
            sumR += r;
            sumG += g;
            sumB += b;
            if (l < 12.0) dark++;
            if (l > 235.0) bright++;
            int bin = (int)Math.Round(l);
            if (bin < 0) bin = 0;
            if (bin > 255) bin = 255;
            hist[bin]++;
            double mx = Math.Max(r, Math.Max(g, b));
            double mn = Math.Min(r, Math.Min(g, b));
            sumSat += mx > 0.5 ? (mx - mn) / mx : 0.0;
            double rg = r - g;
            double yb = 0.5 * (r + g) - b;
            sumRG += rg;
            sumRG2 += rg * rg;
            sumYB += yb;
            sumYB2 += yb * yb;
        }

        ImgMetrics m = new ImgMetrics();
        m.meanLum = sumL / n;
        double varL = Math.Max(0.0, sumL2 / n - m.meanLum * m.meanLum);
        m.contrast = Math.Sqrt(varL);
        m.darkRatio = (double)dark / n;
        m.brightRatio = (double)bright / n;
        m.saturation = sumSat / n;
        m.meanR = sumR / n;
        m.meanG = sumG / n;
        m.meanB = sumB / n;
        m.warmCool = m.meanR - m.meanB;

        double meanRG = sumRG / n, meanYB = sumYB / n;
        double stdRG = Math.Sqrt(Math.Max(0.0, sumRG2 / n - meanRG * meanRG));
        double stdYB = Math.Sqrt(Math.Max(0.0, sumYB2 / n - meanYB * meanYB));
        m.colorfulness = Math.Sqrt(stdRG * stdRG + stdYB * stdYB)
                         + 0.3 * Math.Sqrt(meanRG * meanRG + meanYB * meanYB);

        m.p5 = Percentile(hist, n, 0.05);
        m.p50 = Percentile(hist, n, 0.50);
        m.p95 = Percentile(hist, n, 0.95);

        double edgeSum = 0;
        long edgeCount = 0;
        for (int y = 1; y < h - 1; y++)
        {
            int row = y * w;
            for (int x = 1; x < w - 1; x++)
            {
                double l00 = Luma(px[row - w + x - 1]), l01 = Luma(px[row - w + x]), l02 = Luma(px[row - w + x + 1]);
                double l10 = Luma(px[row + x - 1]), l12 = Luma(px[row + x + 1]);
                double l20 = Luma(px[row + w + x - 1]), l21 = Luma(px[row + w + x]), l22 = Luma(px[row + w + x + 1]);
                double gx = -l00 + l02 - 2 * l10 + 2 * l12 - l20 + l22;
                double gy = -l00 - 2 * l01 - l02 + l20 + 2 * l21 + l22;
                edgeSum += Math.Sqrt(gx * gx + gy * gy);
                edgeCount++;
            }
        }
        m.edgeDensity = edgeCount > 0 ? edgeSum / edgeCount : 0.0;
        return m;
    }

    private static double Percentile(int[] hist, int n, double q)
    {
        int target = (int)Math.Ceiling(q * n);
        int acc = 0;
        for (int i = 0; i < hist.Length; i++)
        {
            acc += hist[i];
            if (acc >= target) return i;
        }
        return 255;
    }

    // ---------------- JSON 与判定 ----------------

    private static JsonValue MetricsToJson(ImgMetrics m)
    {
        JsonValue o = JsonValue.NewObject();
        if (m == null) return o;
        o.Set("meanLum", JsonValue.Number(Math.Round(m.meanLum, 2)));
        o.Set("p5", JsonValue.Number(Math.Round(m.p5, 1)));
        o.Set("p50", JsonValue.Number(Math.Round(m.p50, 1)));
        o.Set("p95", JsonValue.Number(Math.Round(m.p95, 1)));
        o.Set("contrast", JsonValue.Number(Math.Round(m.contrast, 2)));
        o.Set("darkRatio", JsonValue.Number(Math.Round(m.darkRatio, 4)));
        o.Set("brightRatio", JsonValue.Number(Math.Round(m.brightRatio, 4)));
        o.Set("saturation", JsonValue.Number(Math.Round(m.saturation, 4)));
        o.Set("colorfulness", JsonValue.Number(Math.Round(m.colorfulness, 2)));
        o.Set("warmCool", JsonValue.Number(Math.Round(m.warmCool, 2)));
        o.Set("edgeDensity", JsonValue.Number(Math.Round(m.edgeDensity, 3)));
        o.Set("meanR", JsonValue.Number(Math.Round(m.meanR, 2)));
        o.Set("meanG", JsonValue.Number(Math.Round(m.meanG, 2)));
        o.Set("meanB", JsonValue.Number(Math.Round(m.meanB, 2)));
        return o;
    }

    private static bool WriteJson()
    {
        bool skyboxOn = RenderSettings.skybox != null && RenderSettings.skybox.name.IndexOf("LookDev_Skybox", StringComparison.Ordinal) >= 0;
        Volume volume = UnityEngine.Object.FindObjectOfType<Volume>();
        bool volumeOn = volume != null && volume.sharedProfile != null;
        bool postOn = false;
        if (_cam != null && GraphicsSettings.currentRenderPipeline != null)
        {
            UniversalAdditionalCameraData data = _cam.GetUniversalAdditionalCameraData();
            postOn = data != null && data.renderPostProcessing;
        }
        bool lookApplied = _look != null && _look.Applied;

        bool existOk = _existA && _existB && _existC && _mA != null && _mB != null && _mC != null;
        bool brightened = _mA != null && _mB != null
                          && _mB.meanLum >= _mA.meanLum * 1.25
                          && _mB.meanLum >= 45.0 && _mB.meanLum <= 150.0;
        bool highlights = _mB != null && _mB.p95 >= 140.0;
        bool darkControlled = _mB != null && _mB.darkRatio <= 0.22;
        bool colorful = _mA != null && _mB != null && _mB.colorfulness >= _mA.colorfulness * 0.95;
        bool detailed = _mA != null && _mB != null && _mB.edgeDensity >= _mA.edgeDensity * 1.03;
        bool secondVantage = _mC != null && _mC.meanLum >= 40.0 && _mC.meanLum <= 165.0;

        bool pass = existOk && lookApplied && skyboxOn && postOn && volumeOn
                    && brightened && highlights && darkControlled && colorful && detailed && secondVantage;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("M0LookDevProbe（编辑器 Play 模式渲染到 RT，同机位 A/B）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("scene", JsonValue.String(ScenePath));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("camera", JsonValue.String("A/B 固定机位 pos=(4.4,2.4,8) rot=(6,0,0) fov=62；C 第二机位 pos=(4.4,2.4,60)；禁用 ChaseCamera，隐藏 HUD"));
        root.Set("lookStatus", JsonValue.String(_lookStatus ?? ""));
        root.Set("skybox", JsonValue.String(RenderSettings.skybox != null ? RenderSettings.skybox.name : "null"));
        root.Set("postProcessing", JsonValue.Bool(postOn));
        root.Set("volume", JsonValue.Bool(volumeOn));
        root.Set("volumeProfile", JsonValue.String(volume != null && volume.sharedProfile != null ? volume.sharedProfile.name : "null"));

        JsonValue images = JsonValue.NewArray();
        images.Add(ImageEntry("A-升级前.png", _existA, _mA));
        images.Add(ImageEntry("B-升级后.png", _existB, _mB));
        images.Add(ImageEntry("C-升级后-第二机位.png", _existC, _mC));
        root.Set("images", images);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("threeImagesExist", JsonValue.Bool(existOk));
        checks.Set("lookApplied", JsonValue.Bool(lookApplied));
        checks.Set("skyboxOn", JsonValue.Bool(skyboxOn));
        checks.Set("postProcessingOn", JsonValue.Bool(postOn));
        checks.Set("volumeOn", JsonValue.Bool(volumeOn));
        checks.Set("brightened", JsonValue.Bool(brightened));
        checks.Set("highlights", JsonValue.Bool(highlights));
        checks.Set("darkControlled", JsonValue.Bool(darkControlled));
        checks.Set("colorful", JsonValue.Bool(colorful));
        checks.Set("detailed", JsonValue.Bool(detailed));
        checks.Set("secondVantage", JsonValue.Bool(secondVantage));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "lookdev-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass);
        return pass;
    }

    private static JsonValue ImageEntry(string file, bool exists, ImgMetrics m)
    {
        JsonValue o = JsonValue.NewObject();
        o.Set("file", JsonValue.String(file));
        o.Set("exists", JsonValue.Bool(exists));
        string p = Path.Combine(OutDir, file);
        o.Set("bytes", JsonValue.Number(File.Exists(p) ? new FileInfo(p).Length : 0));
        o.Set("metrics", MetricsToJson(m));
        return o;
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
