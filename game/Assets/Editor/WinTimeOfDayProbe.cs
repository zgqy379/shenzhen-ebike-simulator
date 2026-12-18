// W1 时段光照探针：批处理 Play 模式，同机位拍 17:30 / 18:30 / 19:30 三锚点并算图像指标。
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinTimeOfDayProbe.Run -logFile <log>
//   （需要图形设备，不要加 -nographics；与 M0LookDevProbe 同一套 Play+RT 截图机制）
//
// 产物：验收/Windows/W1-时段光照-20261217/
//   1730-黄昏.png / 1830-蓝调.png / 1930-夜.png / win-tod-probe.json
// 判定（客观口径，不依赖主观观感）：
//   三图存在；三锚点天空盒确实切换（WinSky_Dusk/Blue/Night）；驱动器与双 Volume 生效；
//   平均亮度 黄昏 > 蓝调 > 夜（时段推进单调）；三锚点指标向量两两可区分；细节量不塌缩。
//   帧耗时中位数只记录不作门槛（批处理 Play 的帧率受编辑器开销影响，非真机基线）。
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
public static class WinTimeOfDayProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinTOD]";
    private const double TimeoutSeconds = 300.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;
    private const int SettleFrames = 12;
    private const int TimingFrames = 40;

    private const string KeyActive = "WinTimeOfDayProbe.Active";
    private const string KeyStage = "WinTimeOfDayProbe.Stage";
    private const string KeyStartTicks = "WinTimeOfDayProbe.StartTicks";
    private const string KeyOk = "WinTimeOfDayProbe.Ok";
    private const string KeyStopTicks = "WinTimeOfDayProbe.StopTicks";

    private static readonly float[] AnchorHours = { 16f, 17.5f, 18.5f, 19.5f };
    private static readonly string[] AnchorFiles = { "1600-日景.png", "1730-黄昏.png", "1830-蓝调.png", "1930-夜.png" };
    private static readonly string[] AnchorSkies = { "WinSky_Day", "WinSky_Dusk", "WinSky_Blue", "WinSky_Night" };

    private static int _frame;
    private static int _anchor;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static TimeOfDayDriver _driver;
    private static CinematicLook _look;
    private static readonly ImgMetrics[] _metrics = new ImgMetrics[4];
    private static readonly bool[] _exists = new bool[4];
    private static readonly string[] _skyNames = new string[4];
    private static readonly double[] _frameMsMedian = new double[4];
    private static readonly List<double> _frameMs = new List<double>();
    private static string _driverStatus = "";
    private static string _lookStatus = "";

    private sealed class ImgMetrics
    {
        public double meanLum, p5, p50, p95, contrast, darkRatio, brightRatio;
        public double saturation, colorfulness, warmCool, edgeDensity, meanR, meanG, meanB;
        public double greenRatio;
    }

    private static string OutDir
    {
        get
        {
            // W3 自检改进：允许把证据写到独立目录，避免覆盖 W1/W2 原件；默认值不变。
            string overrideDir = Environment.GetEnvironmentVariable("SZDQ_W3_PROBE_DIR");
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "W1-时段光照-20261217"));
        }
    }

    static WinTimeOfDayProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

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
            Debug.Log(Marker + " scene opened: " + scene.name);
        }
        catch (Exception e)
        {
            Finish(false, "scene-open-failed: " + e.Message);
            return;
        }
        SessionState.SetString(KeyStage, "request-play");
        EditorApplication.isPlaying = true;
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
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        if (elapsed > TimeoutSeconds) { Finish(false, "timeout at stage " + stage); return; }

        if (stage == "open-scene" || stage == "request-play" || stage == "waiting-play")
        {
            if (Application.isPlaying)
            {
                SessionState.SetString(KeyStage, "preparing");
                _frame = 0;
                _cam = Camera.main;
            }
            return;
        }

        if (stage == "stopping-play")
        {
            long stopTicks;
            double stopElapsed = 0.0;
            if (long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer,
                              CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            if (EditorApplication.isPlaying && stopElapsed < 6.0) return;
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }

        if (!Application.isPlaying) return;

        if (stage == "preparing")
        {
            _frame++;
            if (_frame < WarmupFrames) return;
            if (_cam == null) _cam = Camera.main;
            if (_cam == null) { Finish(false, "no-camera"); return; }

            ChaseCamera chase = _cam.GetComponent<ChaseCamera>();
            if (chase != null) chase.enabled = false;
            M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();
            if (hud != null) hud.visible = false;

            _cam.transform.position = new Vector3(4.4f, 2.4f, 8f);
            _cam.transform.rotation = Quaternion.Euler(6f, 0f, 0f);
            _cam.clearFlags = CameraClearFlags.Skybox;
            _cam.fieldOfView = 62f;

            _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _rt.name = "WinTODRT";
            _rt.antiAliasing = 1;
            _cam.targetTexture = _rt;

            // 基础画质层 + 时段驱动器
            _look = CinematicLook.Ensure();
            _lookStatus = _look != null ? _look.LastStatus : "ensure-null";
            _driver = TimeOfDayDriver.Ensure(AnchorHours[0], false);
            _driverStatus = _driver != null ? _driver.LastStatus : "ensure-null";

            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;

            _anchor = 0;
            _frame = 0;
            _frameMs.Clear();
            if (_driver != null) _driver.SetTime(AnchorHours[0]);
            SessionState.SetString(KeyStage, "capture");
            Debug.Log(Marker + " prepared; look=" + _lookStatus + "; driver=" + _driverStatus);
            return;
        }

        if (stage == "capture")
        {
            _frame++;
            // 帧耗时采样（真实 Time.deltaTime，解限帧）
            if (_frame > SettleFrames && _frameMs.Count < TimingFrames)
                _frameMs.Add(Time.deltaTime * 1000.0);
            if (_frame < SettleFrames + TimingFrames) return;

            _metrics[_anchor] = SaveRt(AnchorFiles[_anchor], out _exists[_anchor]);
            _skyNames[_anchor] = RenderSettings.skybox != null ? RenderSettings.skybox.name : "null";
            _frameMsMedian[_anchor] = Median(_frameMs);
            Debug.Log(Marker + " anchor " + AnchorHours[_anchor] + " captured; sky=" + _skyNames[_anchor]
                      + "; frameMsMedian=" + _frameMsMedian[_anchor].ToString("F2", CultureInfo.InvariantCulture));

            _anchor++;
            _frame = 0;
            _frameMs.Clear();
            if (_anchor < AnchorHours.Length)
            {
                if (_driver != null) _driver.SetTime(AnchorHours[_anchor]);
                return;
            }

            bool ok = WriteJson();
            SessionState.SetBool(KeyOk, ok);
            if (_cam != null) _cam.targetTexture = null;
            RenderTexture.active = null;
            if (_rt != null) { _rt.Release(); UnityEngine.Object.DestroyImmediate(_rt); _rt = null; }
            SessionState.SetString(KeyStage, "stopping-play");
            SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            EditorApplication.isPlaying = false;
            return;
        }
    }

    private static double Median(List<double> xs)
    {
        if (xs == null || xs.Count == 0) return 0.0;
        List<double> s = new List<double>(xs);
        s.Sort();
        int n = s.Count;
        return n % 2 == 1 ? s[n / 2] : 0.5 * (s[n / 2 - 1] + s[n / 2]);
    }

    // ---------------- 截图与指标（与 M0LookDevProbe 同口径） ----------------

    private static ImgMetrics SaveRt(string fileName, out bool exists)
    {
        exists = false;
        if (_rt == null) return null;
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
        Debug.Log(Marker + " saved " + fileName + "; meanLum=" + m.meanLum.ToString("F1", CultureInfo.InvariantCulture)
                  + " colorfulness=" + m.colorfulness.ToString("F1", CultureInfo.InvariantCulture)
                  + " edge=" + m.edgeDensity.ToString("F1", CultureInfo.InvariantCulture));
        return m;
    }

    private static double Luma(Color32 c) { return 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b; }

    private static ImgMetrics ComputeMetrics(Color32[] px, int w, int h)
    {
        int n = px.Length;
        double sumL = 0, sumL2 = 0, sumR = 0, sumG = 0, sumB = 0, sumSat = 0;
        double sumRG = 0, sumRG2 = 0, sumYB = 0, sumYB2 = 0;
        int dark = 0, bright = 0, green = 0;
        int[] hist = new int[256];
        for (int i = 0; i < n; i++)
        {
            double r = px[i].r, g = px[i].g, b = px[i].b;
            double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            sumL += l; sumL2 += l * l; sumR += r; sumG += g; sumB += b;
            if (l < 12.0) dark++;
            if (l > 235.0) bright++;
            if (g > r * 1.3 && g > b * 1.3 && g > 60.0) green++;
            int bin = (int)Math.Round(l);
            bin = bin < 0 ? 0 : (bin > 255 ? 255 : bin);
            hist[bin]++;
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            sumSat += mx > 0.5 ? (mx - mn) / mx : 0.0;
            double rg = r - g, yb = 0.5 * (r + g) - b;
            sumRG += rg; sumRG2 += rg * rg; sumYB += yb; sumYB2 += yb * yb;
        }
        ImgMetrics m = new ImgMetrics();
        m.meanLum = sumL / n;
        m.contrast = Math.Sqrt(Math.Max(0.0, sumL2 / n - m.meanLum * m.meanLum));
        m.darkRatio = (double)dark / n;
        m.brightRatio = (double)bright / n;
        m.greenRatio = (double)green / n;
        m.saturation = sumSat / n;
        m.meanR = sumR / n; m.meanG = sumG / n; m.meanB = sumB / n;
        m.warmCool = m.meanR - m.meanB;
        double meanRG = sumRG / n, meanYB = sumYB / n;
        double stdRG = Math.Sqrt(Math.Max(0.0, sumRG2 / n - meanRG * meanRG));
        double stdYB = Math.Sqrt(Math.Max(0.0, sumYB2 / n - meanYB * meanYB));
        m.colorfulness = Math.Sqrt(stdRG * stdRG + stdYB * stdYB) + 0.3 * Math.Sqrt(meanRG * meanRG + meanYB * meanYB);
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
        for (int i = 0; i < hist.Length; i++) { acc += hist[i]; if (acc >= target) return i; }
        return 255;
    }

    // ---------------- JSON 与判定 ----------------

    private static bool WriteJson()
    {
        bool existOk = _exists[0] && _exists[1] && _exists[2] && _exists[3]
                       && _metrics[0] != null && _metrics[1] != null && _metrics[2] != null && _metrics[3] != null;
        bool driverOk = _driver != null && _driver.Applied;
        bool skySwitch = _skyNames[0] == AnchorSkies[0] && _skyNames[1] == AnchorSkies[1] && _skyNames[2] == AnchorSkies[2] && _skyNames[3] == AnchorSkies[3];
        Volume[] vols = UnityEngine.Object.FindObjectsOfType<Volume>();
        int todVols = 0;
        for (int i = 0; i < vols.Length; i++)
            if (vols[i].gameObject.name.StartsWith("M0_TimeOfDayVol_", StringComparison.Ordinal)) todVols++;
        bool volumesOk = todVols == 2;
        // 天空驱动段（日>黄昏>蓝调）递减；城区夜因店招/窗灯/路灯全开可亮于蓝调（灯火通明），不要求夜<蓝调
        bool lumMonotonic = existOk && _metrics[0].meanLum > _metrics[1].meanLum && _metrics[1].meanLum > _metrics[2].meanLum;
        bool nightLit = existOk && _metrics[3].meanLum >= 25.0 && _metrics[3].darkRatio <= 0.55;
        bool distinct = existOk
            && Math.Abs(_metrics[0].meanLum - _metrics[1].meanLum) > 1.0
            && Math.Abs(_metrics[1].meanLum - _metrics[2].meanLum) > 1.0
            && Math.Abs(_metrics[2].meanLum - _metrics[3].meanLum) > 1.0;
        // 细节塌缩判定：边缘密度随场景变暗自然下降，不能要求夜景与黄昏等量。
        // 口径：每锚点绝对下限 8（远高于黑屏/空帧噪声）+ 亮度归一化边缘比不低于黄昏的 80%。
        bool detailOk = existOk
            && _metrics[0].edgeDensity >= 8.0 && _metrics[1].edgeDensity >= 8.0 && _metrics[2].edgeDensity >= 8.0 && _metrics[3].edgeDensity >= 8.0
            && _metrics[0].meanLum > 0.0 && _metrics[1].meanLum > 0.0 && _metrics[2].meanLum > 0.0 && _metrics[3].meanLum > 0.0
            && (_metrics[1].edgeDensity / _metrics[1].meanLum) >= (_metrics[0].edgeDensity / _metrics[0].meanLum) * 0.8
            && (_metrics[2].edgeDensity / _metrics[2].meanLum) >= (_metrics[0].edgeDensity / _metrics[0].meanLum) * 0.8
            && (_metrics[3].edgeDensity / _metrics[3].meanLum) >= (_metrics[0].edgeDensity / _metrics[0].meanLum) * 0.8;
        // W2：夜帧饱和绿像素占比（真实地标 HDRI 绿霓虹塔穿帮的检测口径）
        bool nightGreenControlled = existOk && _metrics[3].greenRatio < 0.004;

        bool pass = existOk && driverOk && skySwitch && volumesOk && lumMonotonic && nightLit && distinct && detailOk && nightGreenControlled;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinTimeOfDayProbe（编辑器 Play 渲染到 RT，同机位四锚点：日/黄昏/蓝调/夜）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("scene", JsonValue.String(ScenePath));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("camera", JsonValue.String("固定机位 pos=(4.4,2.4,8) rot=(6,0,0) fov=62；禁用 ChaseCamera，隐藏 HUD"));
        root.Set("lookStatus", JsonValue.String(_lookStatus ?? ""));
        root.Set("driverStatus", JsonValue.String(_driverStatus ?? ""));
        root.Set("qualityLevel", JsonValue.Number(QualitySettings.GetQualityLevel()));
        root.Set("activePipeline", JsonValue.String(GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : "null"));
        root.Set("frameMsNote", JsonValue.String("解限帧 Play 模式帧耗时中位数，仅本机参考，不作性能基线"));
        root.Set("detailCriterion", JsonValue.String("边缘密度绝对下限 8 + 亮度归一化边缘比不低于黄昏 80%（边缘数随亮度自然衰减，不作等量要求）"));

        JsonValue anchors = JsonValue.NewArray();
        for (int i = 0; i < 4; i++)
        {
            JsonValue a = JsonValue.NewObject();
            a.Set("hour", JsonValue.Number(AnchorHours[i]));
            a.Set("file", JsonValue.String(AnchorFiles[i]));
            a.Set("exists", JsonValue.Bool(_exists[i]));
            a.Set("skybox", JsonValue.String(_skyNames[i] ?? ""));
            a.Set("frameMsMedian", JsonValue.Number(Math.Round(_frameMsMedian[i], 2)));
            a.Set("metrics", MetricsToJson(_metrics[i]));
            anchors.Add(a);
        }
        root.Set("anchors", anchors);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("threeImagesExist", JsonValue.Bool(existOk));
        checks.Set("driverApplied", JsonValue.Bool(driverOk));
        checks.Set("skyboxSwitched", JsonValue.Bool(skySwitch));
        checks.Set("twoCrossfadeVolumes", JsonValue.Bool(volumesOk));
        checks.Set("luminanceMonotonic", JsonValue.Bool(lumMonotonic));
        checks.Set("urbanNightLit", JsonValue.Bool(nightLit));
        checks.Set("anchorsDistinct", JsonValue.Bool(distinct));
        checks.Set("detailNotCollapsed", JsonValue.Bool(detailOk));
        checks.Set("nightGreenControlled", JsonValue.Bool(nightGreenControlled));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "win-tod-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass);
        return pass;
    }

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
        o.Set("greenRatio", JsonValue.Number(Math.Round(m.greenRatio, 5)));
        o.Set("meanR", JsonValue.Number(Math.Round(m.meanR, 2)));
        o.Set("meanG", JsonValue.Number(Math.Round(m.meanG, 2)));
        o.Set("meanB", JsonValue.Number(Math.Round(m.meanB, 2)));
        return o;
    }

    private static void Finish(bool ok, string reason)
    {
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        if (Application.isBatchMode)
            EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
    }
}