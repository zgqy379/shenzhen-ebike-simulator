// P1 气候系统探针（Windows 同步 Web：四季 × 五时段 × 七天气）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinClimateProbe.Run -logFile <log>
//   （需要图形设备，不要加 -nographics；不要加 -quit，探针自己 Exit）
//
// 固定机位拍 9 个锚点（夏×白天×七天气 + 秋/冬×白天×晴），写 PNG 与 win-climate-probe.json。
// 判定（客观口径，不依赖主观观感）：
//   9 张图存在；每个锚点气候已应用且状态与 Web climate.js 口径一致（wetness / brakeMul / lightning）；
//   雾密度 暴雨、回南天 > 晴 ×2；主光强度 晴 > 阴 ×2、晴 > 暴雨 ×2；画面平均亮度 晴 > 阴、晴 > 暴雨；
//   季节树冠染色：秋 R > 夏 R 且 夏 G > 秋 G；雷暴/暴雨锚点确实触发过闪电计数。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WinClimateProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinClimate]";
    private const double TimeoutSeconds = 420.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;
    private const int SettleFrames = 14;
    private const int TimingFrames = 20;
    private const int AnchorCount = 9;

    private const string KeyActive = "WinClimateProbe.Active";
    private const string KeyStage = "WinClimateProbe.Stage";
    private const string KeyStartTicks = "WinClimateProbe.StartTicks";
    private const string KeyOk = "WinClimateProbe.Ok";
    private const string KeyStopTicks = "WinClimateProbe.StopTicks";

    private static readonly ClimateSeason[] ASeason =
    {
        ClimateSeason.Summer, ClimateSeason.Summer, ClimateSeason.Summer, ClimateSeason.Summer, ClimateSeason.Summer,
        ClimateSeason.Summer, ClimateSeason.Summer, ClimateSeason.Autumn, ClimateSeason.Winter
    };
    private static readonly ClimateTimeSlot[] ATime =
    {
        ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Day,
        ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Day
    };
    private static readonly ClimateWeather[] AWeather =
    {
        ClimateWeather.Clear, ClimateWeather.Cloudy, ClimateWeather.LightRain, ClimateWeather.Storm, ClimateWeather.Thunder,
        ClimateWeather.Typhoon, ClimateWeather.Humid, ClimateWeather.Clear, ClimateWeather.Clear
    };
    private static readonly string[] AFiles =
    {
        "01-夏-白天-晴.png", "02-夏-白天-阴.png", "03-夏-白天-小雨.png", "04-夏-白天-暴雨.png", "05-夏-白天-雷暴.png",
        "06-夏-白天-台风前.png", "07-夏-白天-回南天.png", "08-秋-白天-晴.png", "09-冬-白天-晴.png"
    };
    // Web climate.js CONDITIONS.brakeMul
    private static readonly float[] ExpectedBrakeMul = { 1.0f, 1.05f, 1.2f, 1.4f, 1.4f, 1.25f, 1.15f, 1.0f, 1.0f };
    // 湿路叠加层湿度：晴（白天 0.03）、阴 0.2、小雨 0.74、暴雨 1.0、雷暴 1.0、台风前 0.6、回南天 0.9
    private static readonly float[] ExpectedWetness = { 0.03f, 0.2f, 0.74f, 1.0f, 1.0f, 0.6f, 0.9f, 0.03f, 0.03f };
    private static readonly bool[] ExpectedLightning = { false, false, false, true, true, false, false, false, false };

    private static int _frame;
    private static int _anchor;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static CinematicLook _look;
    private static ClimateDirector _climate;
    private static string _lookStatus = "";
    private static string _lastStatus = "";

    private static readonly ImgMetrics[] _metrics = new ImgMetrics[AnchorCount];
    private static readonly bool[] _exists = new bool[AnchorCount];
    private static readonly string[] _labels = new string[AnchorCount];
    private static readonly float[] _sunIntensity = new float[AnchorCount];
    private static readonly float[] _fogDensity = new float[AnchorCount];
    private static readonly float[] _wetness = new float[AnchorCount];
    private static readonly float[] _brakeMul = new float[AnchorCount];
    private static readonly float[] _riderWet = new float[AnchorCount];
    private static readonly bool[] _lightning = new bool[AnchorCount];
    private static readonly int[] _flashes = new int[AnchorCount];
    private static readonly float[] _foliageR = new float[AnchorCount];
    private static readonly float[] _foliageG = new float[AnchorCount];
    private static readonly int[] _foliageMats = new int[AnchorCount];
    private static readonly bool[] _applied = new bool[AnchorCount];
    private static readonly float[] _postExposure = new float[AnchorCount];
    private static readonly float[] _rainRate = new float[AnchorCount];
    private static readonly int[] _rainParticles = new int[AnchorCount];
    private static readonly bool[] _rainActive = new bool[AnchorCount];
    private static readonly bool[] _weatherVolActive = new bool[AnchorCount];

    private sealed class ImgMetrics
    {
        public double meanLum, p5, p50, p95, contrast, darkRatio, brightRatio;
        public double saturation, colorfulness, warmCool, edgeDensity, meanR, meanG, meanB;
    }

    private static string OutDir
    {
        get
        {
            string overrideDir = Environment.GetEnvironmentVariable("SZDQ_CLIMATE_PROBE_DIR");
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P1-气候系统-20261218"));
        }
    }

    static WinClimateProbe()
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
            _rt.name = "WinClimateRT";
            _rt.antiAliasing = 1;
            _cam.targetTexture = _rt;

            _look = CinematicLook.Ensure();
            _lookStatus = _look != null ? _look.LastStatus : "ensure-null";

            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;

            _anchor = 0;
            _frame = 0;
            ApplyAnchor(0);
            SessionState.SetString(KeyStage, "capture");
            Debug.Log(Marker + " prepared; look=" + _lookStatus);
            return;
        }

        if (stage == "capture")
        {
            _frame++;
            if (_frame < SettleFrames + TimingFrames) return;

            RecordState(_anchor);
            _metrics[_anchor] = SaveRt(AFiles[_anchor], out _exists[_anchor]);
            Debug.Log(Marker + " anchor " + _anchor + " (" + _labels[_anchor] + ") captured; meanLum="
                      + (_metrics[_anchor] != null ? _metrics[_anchor].meanLum.ToString("F1", CultureInfo.InvariantCulture) : "null")
                      + "; sun=" + _sunIntensity[_anchor].ToString("F2", CultureInfo.InvariantCulture)
                      + "; fog=" + _fogDensity[_anchor].ToString("F4", CultureInfo.InvariantCulture)
                      + "; wetness=" + _wetness[_anchor].ToString("F2", CultureInfo.InvariantCulture)
                      + "; pe=" + _postExposure[_anchor].ToString("F2", CultureInfo.InvariantCulture)
                      + "; rain=" + _rainRate[_anchor].ToString("F2", CultureInfo.InvariantCulture)
                      + "/" + _rainParticles[_anchor]);

            _anchor++;
            _frame = 0;
            if (_anchor < AnchorCount)
            {
                ApplyAnchor(_anchor);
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

    private static void ApplyAnchor(int i)
    {
        _climate = ClimateDirector.Ensure(ASeason[i], ATime[i], AWeather[i]);
        _lastStatus = _climate != null ? _climate.LastStatus : "ensure-null";
        Debug.Log(Marker + " apply anchor " + i + ": " + _lastStatus);
    }

    private static void RecordState(int i)
    {
        if (_climate == null) return;
        _applied[i] = _climate.Applied;
        _labels[i] = _climate.Label;
        _sunIntensity[i] = _climate.EffectiveSunIntensity;
        _fogDensity[i] = _climate.EffectiveFogDensity;
        _wetness[i] = _climate.Wetness;
        _brakeMul[i] = _climate.BrakeMul;
        _lightning[i] = _climate.Lightning;
        _flashes[i] = _climate.Flashes;
        _foliageR[i] = _climate.FoliageColor.r;
        _foliageG[i] = _climate.FoliageColor.g;
        _foliageMats[i] = _climate.FoliageMaterials;
        _postExposure[i] = _climate.EffectivePostExposure;
        _rainRate[i] = _climate.RainRate;
        _rainParticles[i] = _climate.RainParticleCount;
        _rainActive[i] = _climate.RainActive;
        _weatherVolActive[i] = _climate.WeatherVolumeActive;
        RiderController rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        _riderWet[i] = rider != null ? rider.wetnessFactor : -1f;
        if (i == 3) LogRainDiagnostics();
    }

    private static void LogRainDiagnostics()
    {
        ParticleSystem ps = UnityEngine.Object.FindObjectOfType<ParticleSystem>();
        if (ps == null) { Debug.Log(Marker + " rainDiag: no ParticleSystem"); return; }
        ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
        Camera cam = Camera.main;
        var main = ps.main;
        var shape = ps.shape;
        string s = "rainDiag: isPlaying=" + ps.isPlaying + "; count=" + ps.particleCount
                   + "; isVisible=" + (r != null ? r.isVisible.ToString() : "null")
                   + "; enabled=" + (r != null ? r.enabled.ToString() : "null")
                   + "; boundsCenter=" + (r != null ? r.bounds.center.ToString("F2") : "-")
                   + "; boundsSize=" + (r != null ? r.bounds.size.ToString("F2") : "-")
                   + "; mat=" + (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null ? r.sharedMaterial.shader.name + "/q" + r.sharedMaterial.renderQueue : "null")
                   + "; renderMode=" + (r != null ? r.renderMode.ToString() + "/len" + r.lengthScale + "/vel" + r.velocityScale : "-")
                   + "; cam=" + (cam != null ? cam.transform.position.ToString("F2") : "null")
                   + "; psPos=" + ps.transform.position.ToString("F2")
                   + "; psScale=" + ps.transform.lossyScale.ToString("F2")
                   + "; psRot=" + ps.transform.eulerAngles.ToString("F1")
                   + "; speed=" + main.startSpeed.constant.ToString("F2")
                   + "; life=" + main.startLifetime.constant.ToString("F2")
                   + "; size=" + main.startSize.constant.ToString("F3")
                   + "; shapeScale=" + shape.scale.ToString("F2")
                   + "; shapeRot=" + shape.rotation.ToString("F1")
                   + "; shapePos=" + shape.position.ToString("F2")
                   + "; shapeType=" + shape.shapeType;
        ParticleSystem.Particle[] buf = new ParticleSystem.Particle[4];
        int n = ps.GetParticles(buf);
        for (int k = 0; k < Mathf.Min(n, 4); k++)
            s += " | p" + k + " pos=" + buf[k].position.ToString("F2") + " vel=" + buf[k].velocity.ToString("F2")
                 + " size=" + buf[k].GetCurrentSize(ps).ToString("F3") + " col=" + buf[k].startColor.ToString();
        Debug.Log(Marker + " " + s);
    }

    // ---------------- 截图与指标（与 WinTimeOfDayProbe 同口径） ----------------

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
        return ComputeMetrics(px, w, h);
    }

    private static double Luma(Color32 c) { return 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b; }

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
            sumL += l; sumL2 += l * l; sumR += r; sumG += g; sumB += b;
            if (l < 12.0) dark++;
            if (l > 235.0) bright++;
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

    private static bool Near(float a, float b, float eps) { return Math.Abs(a - b) <= eps; }

    private static bool WriteJson()
    {
        bool existOk = true;
        bool appliedOk = true;
        bool stateOk = true;
        for (int i = 0; i < AnchorCount; i++)
        {
            existOk &= _exists[i] && _metrics[i] != null;
            appliedOk &= _applied[i];
            stateOk &= Near(_wetness[i], ExpectedWetness[i], 0.011f)
                       && Near(_brakeMul[i], ExpectedBrakeMul[i], 0.011f)
                       && Near(_riderWet[i], ExpectedBrakeMul[i], 0.011f)
                       && _lightning[i] == ExpectedLightning[i];
        }
        bool fogDeepeningOk = existOk && _fogDensity[3] > _fogDensity[0] * 2.0f && _fogDensity[6] > _fogDensity[0] * 2.0f;
        bool sunDimOk = existOk && _sunIntensity[0] > _sunIntensity[1] * 2.0f && _sunIntensity[0] > _sunIntensity[3] * 2.0f;
        bool lumDimOk = existOk && _metrics[0].meanLum > _metrics[1].meanLum + 0.5 && _metrics[0].meanLum > _metrics[3].meanLum + 0.5;
        bool lightningOk = existOk && _flashes[3] > 0 && _flashes[4] > 0 && _flashes[0] == 0;
        bool seasonTintOk = existOk && _foliageMats[0] > 0 && _foliageMats[7] > 0
                            && _foliageR[7] > _foliageR[0] + 0.004f && _foliageG[0] > _foliageG[7] + 0.004f;
        bool distinctOk = existOk && Math.Abs(_metrics[0].meanLum - _metrics[2].meanLum) > 0.5
                          && Math.Abs(_metrics[0].meanLum - _metrics[3].meanLum) > 0.5;
        // v1.1 天气观感：有雨锚点（小雨/暴雨/雷暴/台风前）雨幕粒子在发射且有粒子；晴/阴/回南天无雨（切到无雨立即清空残留）
        bool rainOk = existOk
                      && _rainActive[2] && _rainParticles[2] > 0
                      && _rainActive[3] && _rainParticles[3] > 0
                      && _rainActive[4] && _rainParticles[4] > 0
                      && _rainActive[5] && _rainParticles[5] > 0
                      && !_rainActive[0] && _rainParticles[0] == 0
                      && !_rainActive[1]
                      && !_rainActive[6] && _rainParticles[6] == 0;
        // v1.1 天气调色：天气 Volume 已生效；暴雨曝光比晴低 0.2EV 以上、阴也比晴低
        bool gradingOk = existOk && _weatherVolActive[0] && _weatherVolActive[3]
                         && _postExposure[3] < _postExposure[0] - 0.2f
                         && _postExposure[1] < _postExposure[0] - 0.05f;

        bool pass = existOk && appliedOk && stateOk && fogDeepeningOk && sunDimOk && lumDimOk && lightningOk && seasonTintOk && distinctOk
                    && rainOk && gradingOk;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinClimateProbe（编辑器 Play 渲染到 RT，固定机位九锚点：夏×白天×七天气 + 秋/冬×白天×晴）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("scene", JsonValue.String(ScenePath));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("camera", JsonValue.String("固定机位 pos=(4.4,2.4,8) rot=(6,0,0) fov=62；禁用 ChaseCamera，隐藏 HUD"));
        root.Set("lookStatus", JsonValue.String(_lookStatus ?? ""));
        root.Set("lastStatus", JsonValue.String(_lastStatus ?? ""));
        root.Set("sourceOfTruth", JsonValue.String("web/play/src/climate.js（SEASONS / TIMES / CONDITIONS / applyCondition / applySeason）"));

        JsonValue anchors = JsonValue.NewArray();
        for (int i = 0; i < AnchorCount; i++)
        {
            JsonValue a = JsonValue.NewObject();
            a.Set("season", JsonValue.String(ClimateCatalog.SeasonIds[(int)ASeason[i]]));
            a.Set("time", JsonValue.String(ClimateCatalog.TimeIds[(int)ATime[i]]));
            a.Set("weather", JsonValue.String(ClimateCatalog.WeatherIds[(int)AWeather[i]]));
            a.Set("label", JsonValue.String(_labels[i] ?? ""));
            a.Set("file", JsonValue.String(AFiles[i]));
            a.Set("exists", JsonValue.Bool(_exists[i]));
            a.Set("applied", JsonValue.Bool(_applied[i]));
            a.Set("sunIntensity", JsonValue.Number(Math.Round(_sunIntensity[i], 3)));
            a.Set("fogDensity", JsonValue.Number(Math.Round(_fogDensity[i], 5)));
            a.Set("wetness", JsonValue.Number(Math.Round(_wetness[i], 3)));
            a.Set("brakeMul", JsonValue.Number(Math.Round(_brakeMul[i], 3)));
            a.Set("riderWetnessFactor", JsonValue.Number(Math.Round(_riderWet[i], 3)));
            a.Set("lightning", JsonValue.Bool(_lightning[i]));
            a.Set("flashes", JsonValue.Number(_flashes[i]));
            a.Set("foliageR", JsonValue.Number(Math.Round(_foliageR[i], 4)));
            a.Set("foliageG", JsonValue.Number(Math.Round(_foliageG[i], 4)));
            a.Set("foliageMaterials", JsonValue.Number(_foliageMats[i]));
            a.Set("weatherVolumeActive", JsonValue.Bool(_weatherVolActive[i]));
            a.Set("effectivePostExposure", JsonValue.Number(Math.Round(_postExposure[i], 3)));
            a.Set("rainRate", JsonValue.Number(Math.Round(_rainRate[i], 3)));
            a.Set("rainParticles", JsonValue.Number(_rainParticles[i]));
            a.Set("rainActive", JsonValue.Bool(_rainActive[i]));
            a.Set("metrics", MetricsToJson(_metrics[i]));
            anchors.Add(a);
        }
        root.Set("anchors", anchors);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("nineImagesExist", JsonValue.Bool(existOk));
        checks.Set("climateAppliedAll", JsonValue.Bool(appliedOk));
        checks.Set("stateMatchesWeb", JsonValue.Bool(stateOk));
        checks.Set("fogDeepeningStormHumid", JsonValue.Bool(fogDeepeningOk));
        checks.Set("sunDimmedCloudyStorm", JsonValue.Bool(sunDimOk));
        checks.Set("imageLumDimmedCloudyStorm", JsonValue.Bool(lumDimOk));
        checks.Set("lightningFiredStormThunder", JsonValue.Bool(lightningOk));
        checks.Set("seasonFoliageTint", JsonValue.Bool(seasonTintOk));
        checks.Set("anchorsDistinct", JsonValue.Bool(distinctOk));
        checks.Set("rainParticlesActive", JsonValue.Bool(rainOk));
        checks.Set("weatherGradingActive", JsonValue.Bool(gradingOk));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "win-climate-probe.json");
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