// P4 气候特效与街景生命探针（Windows 同步 Web climate_fx.js / pedestrians.js）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinClimateFxProbe.Run -logFile <log>
//   （需要图形设备，不要加 -nographics；不要加 -quit，探针自己 Exit）
//
// 固定机位（pos 4.4,2.4,8 / rot 6,0,0 / fov 62 / 1600×900 / 隐藏 HUD / 禁 ChaseCamera）拍 9 个锚点：
//   0 春晴（花瓣 72 + 浮尘 20） 1 夏晴（浮尘 32） 2 秋晴（落叶 54） 3 夏台风前（碎屑 46 + 雨伞开）
//   4 夏暴雨（碎屑 18 + 雨伞开） 5 夏雷暴（闪电瞬间补光/屏闪，加拍常态一张） 6 夏黄昏晴（雨后彩虹）
//   7 夏小雨（雨伞关：rain 0.28 ≤ 0.3） 8 冬晴（全 0 对照）
// 之后做消融与补充断言：
//   A 春晴 FX 开/关像素差；B 暴雨行人开/关像素差；C 自动彩虹（雷暴→晴 18 s）；
//   D draw call 增量（FX+行人都开 vs 都关，ProfilerRecorder Render/"Draw Calls Count"）；
//   E 粒子数量/盒内约束（相机为中心 28×8.94×26，越界 0）；F 行人 14 人 / 12 带伞 / 雨天才撑伞 / 在人行道上 / 步态在动。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Config;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WinClimateFxProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinClimateFx]";
    private const double TimeoutSeconds = 600.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;
    private const int AnchorCount = 9;
    private const int SettleFrames = 16;

    private const string KeyActive = "WinClimateFxProbe.Active";
    private const string KeyStage = "WinClimateFxProbe.Stage";
    private const string KeyStartTicks = "WinClimateFxProbe.StartTicks";
    private const string KeyOk = "WinClimateFxProbe.Ok";
    private const string KeyStopTicks = "WinClimateFxProbe.StopTicks";

    private static readonly ClimateSeason[] ASeason =
    {
        ClimateSeason.Spring, ClimateSeason.Summer, ClimateSeason.Autumn, ClimateSeason.Summer, ClimateSeason.Summer,
        ClimateSeason.Summer, ClimateSeason.Summer, ClimateSeason.Summer, ClimateSeason.Winter
    };
    private static readonly ClimateTimeSlot[] ATime =
    {
        ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Day, ClimateTimeSlot.Day,
        ClimateTimeSlot.Day, ClimateTimeSlot.Golden, ClimateTimeSlot.Day, ClimateTimeSlot.Day
    };
    private static readonly ClimateWeather[] AWeather =
    {
        ClimateWeather.Clear, ClimateWeather.Clear, ClimateWeather.Clear, ClimateWeather.Typhoon, ClimateWeather.Storm,
        ClimateWeather.Thunder, ClimateWeather.Clear, ClimateWeather.LightRain, ClimateWeather.Clear
    };
    private static readonly string[] AFiles =
    {
        "01-春-白天-晴-花瓣与浮尘.png", "02-夏-白天-晴-浮尘.png", "03-秋-白天-晴-落叶.png", "04-夏-白天-台风前-碎屑与雨伞.png",
        "05-夏-白天-暴雨-碎屑与雨伞.png", "06-夏-白天-雷暴-闪电瞬间.png", "07-夏-黄昏-晴-雨后彩虹.png",
        "08-夏-白天-小雨-雨幕无伞.png", "09-冬-白天-晴-对照无特效.png"
    };
    // 期望（与 Web climate_fx.js maxFor / pedestrians.js 同口径）
    private static readonly int[] ExpPetals = { 72, 0, 0, 0, 0, 0, 0, 0, 0 };
    private static readonly int[] ExpLeaves = { 0, 0, 54, 0, 0, 0, 0, 0, 0 };
    // 雷暴 debris 为 0（Web climate_fx.js：typhoon 46 / storm 18，其余 0）
    private static readonly int[] ExpDebris = { 0, 0, 0, 46, 18, 0, 0, 0, 0 };
    private static readonly int[] ExpMotes = { 20, 32, 0, 0, 0, 0, 32, 0, 0 };
    private static readonly bool[] ExpUmbrella = { false, false, false, true, true, true, false, false, false };
    private static readonly bool[] ExpRain = { false, false, false, true, true, true, false, true, false };
    private static readonly bool[] ExpLightning = { false, false, false, false, true, true, false, false, false };

    private static int _frame;
    private static int _anchor;
    private static int _sub;
    private static int _subFrames;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static CinematicLook _look;
    private static ClimateDirector _climate;
    private static ClimateFxDirector _fx;
    private static M0Pedestrians _peds;
    private static string _lookStatus = "";

    private static readonly bool[] _exists = new bool[AnchorCount];
    private static readonly string[] _labels = new string[AnchorCount];
    private static readonly bool[] _applied = new bool[AnchorCount];
    private static readonly int[] _petals = new int[AnchorCount];
    private static readonly int[] _leaves = new int[AnchorCount];
    private static readonly int[] _debris = new int[AnchorCount];
    private static readonly int[] _motes = new int[AnchorCount];
    private static readonly int[] _psPetals = new int[AnchorCount];
    private static readonly int[] _psLeaves = new int[AnchorCount];
    private static readonly int[] _psDebris = new int[AnchorCount];
    private static readonly int[] _psMotes = new int[AnchorCount];
    private static readonly float[] _wind = new float[AnchorCount];
    private static readonly bool[] _fxVisible = new bool[AnchorCount];
    private static readonly bool[] _rainbowVisible = new bool[AnchorCount];
    private static readonly float[] _rainbowOpacity = new float[AnchorCount];
    private static readonly float[] _rainbowSec = new float[AnchorCount];
    private static readonly float[] _flashBoost = new float[AnchorCount];
    private static readonly float[] _flashBoostPeak = new float[AnchorCount];
    private static readonly float[] _flashFillPeak = new float[AnchorCount];
    private static readonly float[] _postExposure = new float[AnchorCount];
    private static readonly bool[] _flashesAnchor = new bool[AnchorCount];
    private static readonly bool[] _rainActiveAnchor = new bool[AnchorCount];
    private static readonly int[] _flashCountAnchor = new int[AnchorCount];
    private static readonly int[] _pedCount = new int[AnchorCount];
    private static readonly bool[] _umbVisible = new bool[AnchorCount];
    private static readonly int[] _umbCarriers = new int[AnchorCount];
    private static readonly float[] _meanLum = new float[AnchorCount];
    private static readonly float[] _meanSat = new float[AnchorCount];

    private static bool _pedAutoInstalled;
    private static bool _pedCountOk;
    private static bool _pedCarriersOk;
    private static bool _pedSidewalkOk;
    private static bool _pedMovedOk;
    private static bool _pedGateOk;
    private static float _pedZRef;
    private static float _pedMoveDelta;

    private static int _boxViolations;
    private static int _boxChecked;
    private static bool _boxOk;
    private static readonly float[] _boxMin = { float.MaxValue, float.MaxValue, float.MaxValue };
    private static readonly float[] _boxMax = { float.MinValue, float.MinValue, float.MinValue };

    // 锚点 5 额外：常态 vs 闪电瞬间
    private static Color32[] _px5Normal;
    private static Color32[] _px5Flash;
    private static float _lum5Normal, _lum5Flash;

    // 消融
    private static Color32[] _pxA;
    private static float _ablSpringDiff, _ablSpringDiffRatio, _ablUmbrellaDiff, _ablUmbrellaDiffRatio;
    private static bool _ablSpringOk, _ablUmbrellaOk, _autoRainbowOk;
    private static float _autoRainbowSec;
    private static bool _closeupUmbrellaOk, _closeupSpringOk;
    private static bool _dcValid;
    private static float _dcOn = -1f, _dcOff = -1f, _dcFxOnly = -1f;
    private static float _dcAccum;
    private static int _dcFrames;
    private static bool _dcInit;
    private static int _dcStep;
    private static readonly float[] _dcByStep = new float[7]; // 0 全关 / 1 仅躯干 / 2 仅头 / 3 仅腿 / 4 行人全开 / 5 仅FX / 6 FX+行人
    private static ProfilerRecorder _dcRec;

    private sealed class ImgMetrics
    {
        public double meanLum, saturation;
    }

    private static string OutDir
    {
        get
        {
            string overrideDir = Environment.GetEnvironmentVariable("SZDQ_CLIMATEFX_PROBE_DIR");
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P4-气候特效与街景生命-20261218"));
        }
    }

    static WinClimateFxProbe()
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
        if (elapsed > TimeoutSeconds) { Finish(false, "timeout at stage " + stage + " anchor=" + _anchor); return; }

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
            if (_dcRec.Valid) _dcRec.Dispose();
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
            _rt.name = "WinClimateFxRT";
            _rt.antiAliasing = 1;
            _cam.targetTexture = _rt;

            _look = CinematicLook.Ensure();
            _lookStatus = _look != null ? _look.LastStatus : "ensure-null";

            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;

            _peds = M0Pedestrians.Instance;
            _pedAutoInstalled = _peds != null;
            if (_peds == null) _peds = M0Pedestrians.Ensure();
            _pedCountOk = _peds != null && _peds.BodyParts == 28 && _peds.SharedMaterials == 16;
            _pedCarriersOk = _peds != null && _peds.UmbrellaCarriers == 12;

            try { _dcRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count"); _dcValid = _dcRec.Valid; }
            catch (Exception) { _dcValid = false; }

            _anchor = 0; _frame = 0; _sub = 0; _subFrames = 0;
            ApplyAnchor(0);
            SessionState.SetString(KeyStage, "capture");
            Debug.Log(Marker + " prepared; look=" + _lookStatus + "; pedsAuto=" + _pedAutoInstalled
                      + "; peds=" + (_peds != null ? _peds.LastStatus : "null") + "; dcRecorderValid=" + _dcValid);
            return;
        }

        if (stage == "capture")
        {
            _frame++;
            if (_anchor == 5) { CaptureAnchor5(); return; }
            if (_anchor == 6)
            {
                bool ready = (_fx != null && _fx.RainbowOpacity > 0.45f && _frame >= SettleFrames) || _frame > 700;
                if (!ready) return;
                RainbowDiagnostics();
                CaptureAnchor(_anchor);
                return;
            }
            if (_frame < SettleFrames + 12) return;
            CaptureAnchor(_anchor);
            return;
        }

        if (stage == "ablation")
        {
            AblationUpdate();
            return;
        }
    }

    private static void ApplyAnchor(int i)
    {
        _climate = ClimateDirector.Ensure(ASeason[i], ATime[i], AWeather[i]);
        _fx = ClimateFxDirector.Instance;
        if (_fx != null && i != 6) _fx.ClearRainbow();
        _peds = M0Pedestrians.Instance;
        if (_peds != null && i == 0) _pedZRef = _peds.PositionAt(0).z;
        Debug.Log(Marker + " apply anchor " + i + ": " + (_climate != null ? _climate.LastStatus : "ensure-null")
                  + " | " + (_fx != null ? _fx.LastStatus : "fx-null"));
    }

    /// <summary>锚点 6 的彩虹诊断：对象是否激活、渲染器是否可见、材质/顶点色状态，帮定位「不可见」问题。</summary>
    private static void RainbowDiagnostics()
    {
        GameObject go = GameObject.Find("M0_ClimateRainbow");
        if (go == null) { Debug.Log(Marker + " rainbowDiag: object not found"); return; }
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        MeshFilter mf = go.GetComponent<MeshFilter>();
        string s = "rainbowDiag: activeSelf=" + go.activeSelf + "; activeInHierarchy=" + go.activeInHierarchy
                   + "; pos=" + go.transform.position.ToString("F2") + "; rot=" + go.transform.eulerAngles.ToString("F1")
                   + "; lossyScale=" + go.transform.lossyScale.ToString("F2");
        if (mr != null)
        {
            s += "; rendererEnabled=" + mr.enabled + "; isVisible=" + mr.isVisible
                 + "; boundsC=" + mr.bounds.center.ToString("F2") + "; boundsS=" + mr.bounds.size.ToString("F2");
            Material mat = mr.sharedMaterial;
            if (mat != null)
            {
                s += "; shader=" + mat.shader.name + "/q" + mat.renderQueue
                     + "; _Color=" + mat.GetColor("_Color").ToString("F2")
                     + "; _RendererColor=" + (mat.HasProperty("_RendererColor") ? mat.GetColor("_RendererColor").ToString("F2") : "no-prop")
                     + "; mainTex=" + (mat.mainTexture != null ? mat.mainTexture.name : "null");
            }
        }
        if (mf != null && mf.sharedMesh != null)
        {
            Mesh m = mf.sharedMesh;
            s += "; verts=" + m.vertexCount + "; tris=" + (m.triangles != null ? m.triangles.Length / 3 : 0);
            Color[] cols = m.colors;
            if (cols.Length > 57) s += "; colInnerMid=" + cols[57].ToString("F2") + "; colOuterMid=" + cols[58].ToString("F2");
            Vector3[] vs = m.vertices;
            if (vs.Length > 58) s += "; v57=" + vs[57].ToString("F2") + "; v58=" + vs[58].ToString("F2");
        }
        Debug.Log(Marker + " " + s);
    }

    private static void CaptureAnchor(int i)
    {
        // 暴雨锚点会随机闪电：落在闪电帧就等几帧再拍（雷暴锚点 5 单独处理）
        if (i == 4 && _climate != null && _climate.FlashBoost > 0.02f) return;
        RecordState(i);
        Color32[] px;
        ImgMetrics m = SaveRt(AFiles[i], out _exists[i], out px);
        if (m != null) { _meanLum[i] = (float)m.meanLum; _meanSat[i] = (float)m.saturation; }
        if (i == 0) CheckBoxAndCounts();
        if (i == 0 && _peds != null) { _pedMoveDelta = Math.Abs(_peds.PositionAt(0).z - _pedZRef); _pedMovedOk = _pedMoveDelta > 0.05f; }
        Debug.Log(Marker + " anchor " + i + " (" + _labels[i] + ") captured; petals=" + _petals[i] + "/" + _psPetals[i]
                  + " leaves=" + _leaves[i] + "/" + _psLeaves[i] + " debris=" + _debris[i] + "/" + _psDebris[i]
                  + " motes=" + _motes[i] + "/" + _psMotes[i] + " wind=" + _wind[i].ToString("F2", CultureInfo.InvariantCulture)
                  + " umb=" + _umbVisible[i] + " flashPeak=" + _flashBoostPeak[i].ToString("F2", CultureInfo.InvariantCulture)
                  + " lum=" + _meanLum[i].ToString("F2", CultureInfo.InvariantCulture));

        _anchor++;
        _frame = 0; _sub = 0; _subFrames = 0;
        if (_anchor < AnchorCount) { ApplyAnchor(_anchor); return; }
        SessionState.SetString(KeyStage, "ablation");
    }

    private static void CaptureAnchor5()
    {
        _subFrames++;
        if (_sub == 0)
        {
            // 常态帧：等一小段且不在闪电窗口
            if (_frame >= SettleFrames + 12 && _climate != null && _climate.FlashBoost < 0.05f)
            {
                bool ex;
                Color32[] px;
                ImgMetrics m = SaveRt("06a-夏-白天-雷暴-常态.png", out ex, out px);
                _px5Normal = px;
                _lum5Normal = m != null ? (float)m.meanLum : 0f;
                _sub = 1; _subFrames = 0;
                Debug.Log(Marker + " anchor 5 normal captured; lum=" + _lum5Normal.ToString("F2", CultureInfo.InvariantCulture));
            }
            else if (_subFrames > 1200)
            {
                Debug.Log(Marker + " anchor 5 normal wait timeout; proceed");
                _sub = 1; _subFrames = 0;
            }
            return;
        }
        if (_sub == 1)
        {
            bool flashNow = _climate != null && _climate.FlashBoost > 0.3f;
            if (flashNow || _subFrames > 1500)
            {
                RecordState(5);
                Color32[] px;
                ImgMetrics m = SaveRt(AFiles[5], out _exists[5], out px);
                _px5Flash = px;
                _lum5Flash = m != null ? (float)m.meanLum : 0f;
                if (m != null) { _meanLum[5] = (float)m.meanLum; _meanSat[5] = (float)m.saturation; }
                _flashBoost[5] = _climate != null ? _climate.FlashBoost : 0f;
                Debug.Log(Marker + " anchor 5 flash captured; boost=" + _flashBoost[5].ToString("F2", CultureInfo.InvariantCulture)
                          + " peak=" + _flashBoostPeak[5].ToString("F2", CultureInfo.InvariantCulture)
                          + " fillPeak=" + _flashFillPeak[5].ToString("F2", CultureInfo.InvariantCulture)
                          + " lumNormal=" + _lum5Normal.ToString("F2", CultureInfo.InvariantCulture)
                          + " lumFlash=" + _lum5Flash.ToString("F2", CultureInfo.InvariantCulture));
                _anchor++; _frame = 0; _sub = 0; _subFrames = 0;
                ApplyAnchor(6);
            }
        }
    }

    private static void RecordState(int i)
    {
        if (_climate != null)
        {
            _applied[i] = _climate.Applied;
            _labels[i] = _climate.Label;
            _postExposure[i] = _climate.EffectivePostExposure;
            _flashesAnchor[i] = _climate.Lightning;
            _rainActiveAnchor[i] = _climate.RainActive;
            _flashCountAnchor[i] = _climate.Flashes;
            _flashBoostPeak[i] = _climate.FlashBoostPeak;
            _flashFillPeak[i] = _climate.FlashFillPeak;
            if (_flashBoost[i] == 0f) _flashBoost[i] = _climate.FlashBoost;
        }
        if (_fx != null)
        {
            _petals[i] = _fx.PetalCount; _leaves[i] = _fx.LeafCount; _debris[i] = _fx.DebrisCount; _motes[i] = _fx.MoteCount;
            _wind[i] = _fx.Wind;
            _fxVisible[i] = _fx.FxVisible;
            _rainbowVisible[i] = _fx.RainbowVisible;
            _rainbowOpacity[i] = _fx.RainbowOpacity;
            _rainbowSec[i] = _fx.RainbowSec;
            _psPetals[i] = CountParticles("M0_ClimateFx_petals");
            _psLeaves[i] = CountParticles("M0_ClimateFx_leaves");
            _psDebris[i] = CountParticles("M0_ClimateFx_debris");
            _psMotes[i] = CountParticles("M0_ClimateFx_motes");
        }
        if (_peds != null)
        {
            _pedCount[i] = _peds.BodyParts;
            _umbVisible[i] = _peds.UmbrellaVisible;
            _umbCarriers[i] = _peds.UmbrellaCarriers;
        }
    }

    private static int CountParticles(string childName)
    {
        if (_fx == null) return 0;
        Transform t = _fx.transform.Find(childName);
        if (t == null) return 0;
        ParticleSystem ps = t.GetComponent<ParticleSystem>();
        return ps != null ? ps.particleCount : 0;
    }

    /// <summary>粒子数量与「相机为中心 28×8.94×26 盒」越界检查（锚点 0：春晴，花瓣+浮尘）、行人位置检查（此刻暴雨锚点4之前无伞，只查位置）。</summary>
    private static void CheckBoxAndCounts()
    {
        if (_fx == null || _cam == null) return;
        Vector3 c = _cam.transform.position;
        float x0 = c.x - 14f, x1 = c.x + 14f, z0 = c.z - 20f, z1 = c.z + 6f, y0 = 0.06f, y1 = 0.06f + 8.94f;
        _boxViolations = 0; _boxChecked = 0;
        _boxMin[0] = _boxMin[1] = _boxMin[2] = float.MaxValue;
        _boxMax[0] = _boxMax[1] = _boxMax[2] = float.MinValue;
        string[] names = { "M0_ClimateFx_petals", "M0_ClimateFx_leaves", "M0_ClimateFx_debris", "M0_ClimateFx_motes" };
        for (int s = 0; s < names.Length; s++)
        {
            Transform t = _fx.transform.Find(names[s]);
            if (t == null) continue;
            ParticleSystem ps = t.GetComponent<ParticleSystem>();
            if (ps == null) continue;
            ParticleSystem.Particle[] buf = new ParticleSystem.Particle[ps.particleCount];
            int n = ps.GetParticles(buf);
            for (int k = 0; k < n; k++)
            {
                Vector3 p = buf[k].position;
                _boxChecked++;
                if (p.x < x0 - 0.01f || p.x > x1 + 0.01f || p.z < z0 - 0.01f || p.z > z1 + 0.01f || p.y < y0 - 0.01f || p.y > y1 + 0.01f)
                    _boxViolations++;
                if (p.x < _boxMin[0]) _boxMin[0] = p.x; if (p.x > _boxMax[0]) _boxMax[0] = p.x;
                if (p.y < _boxMin[1]) _boxMin[1] = p.y; if (p.y > _boxMax[1]) _boxMax[1] = p.y;
                if (p.z < _boxMin[2]) _boxMin[2] = p.z; if (p.z > _boxMax[2]) _boxMax[2] = p.z;
            }
        }
        _boxOk = _boxChecked == 92 && _boxViolations == 0;
        Debug.Log(Marker + " boxCheck: checked=" + _boxChecked + " violations=" + _boxViolations
                  + " x=[" + _boxMin[0].ToString("F2", CultureInfo.InvariantCulture) + "," + _boxMax[0].ToString("F2", CultureInfo.InvariantCulture) + "]"
                  + " y=[" + _boxMin[1].ToString("F2", CultureInfo.InvariantCulture) + "," + _boxMax[1].ToString("F2", CultureInfo.InvariantCulture) + "]"
                  + " z=[" + _boxMin[2].ToString("F2", CultureInfo.InvariantCulture) + "," + _boxMax[2].ToString("F2", CultureInfo.InvariantCulture) + "]");

        // 行人位置：锚点 0（春晴，无伞）时检查左右人行道与 z 范围
        if (_peds != null)
        {
            bool ok = true;
            for (int i = 0; i < M0Pedestrians.Count; i++)
            {
                Vector3 p = _peds.PositionAt(i);
                bool right = p.x >= 5.99f && p.x <= 7.51f;
                bool left = p.x >= -7.41f && p.x <= -5.99f;
                if (!(right || left) || p.z < 6f || p.z > 194f) ok = false;
            }
            _pedSidewalkOk = ok;
        }
    }

    // ---------------- 消融步骤 ----------------

    private static void AblationUpdate()
    {
        _subFrames++;
        switch (_sub)
        {
            case 0: // 春晴 FX 开
                if (_subFrames == 1) { ApplyAnchor(0); _frame = 0; return; }
                if (_subFrames < 24) return;
                { bool ex; ImgMetrics m = SaveRt("10-消融-春晴-特效开.png", out ex, out _pxA); _ = m; }
                _fx.SetFxVisible(false);
                _sub = 1; _subFrames = 0;
                return;
            case 1: // 春晴 FX 关
                if (_subFrames < 10) return;
                {
                    bool ex; Color32[] px;
                    SaveRt("11-消融-春晴-特效关.png", out ex, out px);
                    DiffPixels(_pxA, px, out _ablSpringDiff, out _ablSpringDiffRatio);
                    _ablSpringOk = _ablSpringDiff > 0.20f;
                    Debug.Log(Marker + " ablation spring fx on/off diff=" + _ablSpringDiff.ToString("F3", CultureInfo.InvariantCulture)
                              + " ratio=" + _ablSpringDiffRatio.ToString("F4", CultureInfo.InvariantCulture));
                }
                _fx.SetFxVisible(true);
                _sub = 2; _subFrames = 0;
                return;
            case 2: // 暴雨：行人+雨伞开（避开闪电帧）
                if (_subFrames == 1) { ApplyAnchor(4); return; }
                if (_subFrames < 24) return;
                if (_climate != null && _climate.FlashBoost > 0.02f) return;
                {
                    bool ex; ImgMetrics m = SaveRt("12-消融-暴雨-行人开.png", out ex, out _pxA); _ = m;
                }
                _peds.SetVisible(false);
                _sub = 3; _subFrames = 0;
                return;
            case 3: // 暴雨：行人关（避开闪电帧）
                if (_subFrames < 10) return;
                if (_climate != null && _climate.FlashBoost > 0.02f) return;
                {
                    bool ex; Color32[] px;
                    SaveRt("13-消融-暴雨-行人关.png", out ex, out px);
                    DiffPixels(_pxA, px, out _ablUmbrellaDiff, out _ablUmbrellaDiffRatio);
                    _ablUmbrellaOk = _ablUmbrellaDiff > 0.20f; // 实测 0.47–2.46（取决于抓拍时视野内行人数量/远近）
                    Debug.Log(Marker + " ablation storm pedestrians on/off diff=" + _ablUmbrellaDiff.ToString("F3", CultureInfo.InvariantCulture)
                              + " ratio=" + _ablUmbrellaDiffRatio.ToString("F4", CultureInfo.InvariantCulture));
                }
                _peds.SetVisible(true);
                _sub = 4; _subFrames = 0; _dcAccum = 0; _dcFrames = 0;
                return;
            case 4: // draw call 分段测量：全关 → 仅躯干 → 仅头 → 仅腿 → 行人全开 → 仅 FX → FX+行人
                UpdateDrawCallSteps();
                return;
            case 5: // 自动彩虹：雷暴 → 夏晴（同帧切换，雨停 18 s 自动挂彩虹）
                if (_subFrames == 1) { ApplyAnchor(5); return; }
                if (_subFrames == 2)
                {
                    _climate = ClimateDirector.Ensure(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Clear);
                    return;
                }
                if (_subFrames < 8) return;
                _autoRainbowSec = _fx != null ? _fx.RainbowSec : 0f;
                _autoRainbowOk = _fx != null && _fx.RainbowVisible && _autoRainbowSec > 15f;
                Debug.Log(Marker + " ablation auto-rainbow after thunder->clear: visible=" + (_fx != null && _fx.RainbowVisible)
                          + " sec=" + _autoRainbowSec.ToString("F2", CultureInfo.InvariantCulture));
                if (_fx != null) _fx.ClearRainbow();
                _sub = 6; _subFrames = 0;
                return;
            case 6: // 行人特写：暴雨撑伞（机位挪到带伞行人后上方）
                if (_subFrames == 1) { ApplyAnchor(4); return; }
                if (_subFrames < 22) return;
                AimAtPedestrian(true);
                _sub = 7; _subFrames = 0;
                return;
            case 7:
                if (_subFrames < 8) return;
                {
                    bool ex; Color32[] px;
                    SaveRt("14-行人特写-暴雨雨伞.png", out ex, out px);
                    _closeupUmbrellaOk = ex && px != null;
                    Debug.Log(Marker + " closeup umbrella exists=" + ex);
                }
                ApplyAnchor(0);
                AimAtPedestrian(false);
                _sub = 8; _subFrames = 0;
                return;
            case 8:
                if (_subFrames < 12) return;
                {
                    bool ex; Color32[] px;
                    SaveRt("15-行人特写-春晴花瓣与浮尘.png", out ex, out px);
                    _closeupSpringOk = ex && px != null;
                    Debug.Log(Marker + " closeup spring exists=" + ex);
                }
                RestoreCamera();
                _sub = 9; _subFrames = 0;
                return;
            default:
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

    /// <summary>draw call 分段测量：7 个状态各等 12 帧再采样 12 帧（ProfilerRecorder Render/"Draw Calls Count" 帧均值）。</summary>
    private static void AimAtPedestrian(bool umbrella)
    {
        if (_peds == null || _cam == null) return;
        int best = -1; float bd = float.MaxValue;
        for (int i = 0; i < M0Pedestrians.Count; i++)
        {
            if (umbrella && !_peds.UmbrellaAt(i)) continue;
            Vector3 pp = _peds.PositionAt(i);
            float d = Mathf.Abs(pp.z - 34f);
            if (d < bd) { bd = d; best = i; }
        }
        if (best < 0) return;
        Vector3 p = _peds.PositionAt(best);
        float side = p.x > 0f ? -1f : 1f; // 从靠街心一侧看向行人
        Vector3 camPos = new Vector3(p.x + side * 1.5f, 1.5f, p.z - 4.0f);
        Vector3 target = new Vector3(p.x, 1.05f, p.z);
        _cam.transform.position = camPos;
        _cam.transform.rotation = Quaternion.LookRotation(target - camPos, Vector3.up);
        Debug.Log(Marker + " closeup cam at " + camPos.ToString("F2") + " -> ped#" + best + " at " + p.ToString("F2") + " umbrella=" + umbrella);
    }

    private static void RestoreCamera()
    {
        if (_cam == null) return;
        _cam.transform.position = new Vector3(4.4f, 2.4f, 8f);
        _cam.transform.rotation = Quaternion.Euler(6f, 0f, 0f);
    }

    private static void UpdateDrawCallSteps()
    {
        // 注意：_subFrames 由 AblationUpdate 顶部自增，这里不要再自增，否则偶数步进永远踩不到 ==25
        if (_subFrames == 1)
        {
            if (!_dcInit) { ApplyAnchor(0); _dcInit = true; }
            if (_dcStep == 0) Time.timeScale = 0f; // 冻结 AI 车流/行人步态，避免移动物体进出视锥导致 draw call 漂移（探针 f 版教训）
            switch (_dcStep)
            {
                case 0: _fx.SetFxVisible(false); _peds.SetVisible(false); break;
                case 1: _peds.SetVisible(true); _peds.ApplyPartMask(1); break;   // 仅身体（14 个骨骼网格）
                case 2: _peds.ApplyPartMask(8); break;                            // 仅雨伞（12 把）
                case 3: _peds.ApplyPartMask(15); break;                           // 身体 + 雨伞
                case 4: _peds.SetVisible(false); _fx.SetFxVisible(true); break;   // 仅特效
                case 5: _peds.SetVisible(true); _peds.ApplyPartMask(15); break;   // 特效 + 行人全开
            }
            _dcAccum = 0; _dcFrames = 0;
        }
        if (_subFrames >= 13 && _subFrames < 25) { DcSample(); return; }
        if (_subFrames == 25)
        {
            _dcByStep[_dcStep] = _dcFrames > 0 ? _dcAccum / _dcFrames : -1f;
            _dcStep++;
            _subFrames = 0;
            if (_dcStep >= 6)
            {
                _dcOff = _dcByStep[0]; _dcFxOnly = _dcByStep[4]; _dcOn = _dcByStep[5];
                Debug.Log(Marker + " ablation drawCalls off=" + _dcOff.ToString("F1", CultureInfo.InvariantCulture)
                          + " bodyOnly=" + _dcByStep[1].ToString("F1", CultureInfo.InvariantCulture)
                          + " umbrellaOnly=" + _dcByStep[2].ToString("F1", CultureInfo.InvariantCulture)
                          + " pedsBodyUmb=" + _dcByStep[3].ToString("F1", CultureInfo.InvariantCulture)
                          + " pedsAll=" + _dcByStep[4].ToString("F1", CultureInfo.InvariantCulture)
                          + " fxOnly=" + _dcFxOnly.ToString("F1", CultureInfo.InvariantCulture)
                          + " all=" + _dcOn.ToString("F1", CultureInfo.InvariantCulture)
                          + " totalDelta=" + (_dcOn - _dcOff).ToString("F1", CultureInfo.InvariantCulture)
                          + " valid=" + _dcValid);
                _dcStep = 0; _dcInit = false;
                Time.timeScale = 1f;
                _sub = 5; _subFrames = 0;
            }
        }
    }

    private static void DcSample()
    {
        if (_dcValid && _dcRec.LastValue > 0) { _dcAccum += _dcRec.LastValue; _dcFrames++; }
    }

    private static void DiffPixels(Color32[] a, Color32[] b, out float meanAbsDiff, out float ratio)
    {
        meanAbsDiff = 0f; ratio = 0f;
        if (a == null || b == null || a.Length != b.Length || a.Length == 0) return;
        double sum = 0; int changed = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double la = 0.2126 * a[i].r + 0.7152 * a[i].g + 0.0722 * a[i].b;
            double lb = 0.2126 * b[i].r + 0.7152 * b[i].g + 0.0722 * b[i].b;
            double d = Math.Abs(la - lb);
            sum += d;
            if (d > 6.0) changed++;
        }
        meanAbsDiff = (float)(sum / a.Length);
        ratio = (float)changed / a.Length;
    }

    // ---------------- 截图与指标 ----------------

    private static ImgMetrics SaveRt(string fileName, out bool exists, out Color32[] pxOut)
    {
        exists = false; pxOut = null;
        if (_rt == null) return null;
        RenderTexture.active = _rt;
        Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        Color32[] px = tex.GetPixels32();
        pxOut = px;
        string path = Path.Combine(OutDir, fileName);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        exists = File.Exists(path);
        double sumL = 0, sumSat = 0;
        for (int i = 0; i < px.Length; i++)
        {
            double r = px[i].r, g = px[i].g, b = px[i].b;
            sumL += 0.2126 * r + 0.7152 * g + 0.0722 * b;
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            sumSat += mx > 0.5 ? (mx - mn) / mx : 0.0;
        }
        ImgMetrics m = new ImgMetrics();
        m.meanLum = sumL / px.Length;
        m.saturation = sumSat / px.Length;
        return m;
    }

    // ---------------- JSON 与判定 ----------------

    private static bool WriteJson()
    {
        bool existOk = true;
        for (int i = 0; i < AnchorCount; i++) existOk &= _exists[i];
        bool appliedOk = true;
        for (int i = 0; i < AnchorCount; i++) appliedOk &= _applied[i];

        bool countsOk = true, psCountsOk = true, windOk = true, umbrellaOk = true, rainOk = true, rainbowOk = true;
        for (int i = 0; i < AnchorCount; i++)
        {
            countsOk &= _petals[i] == ExpPetals[i] && _leaves[i] == ExpLeaves[i] && _debris[i] == ExpDebris[i] && _motes[i] == ExpMotes[i];
            psCountsOk &= _psPetals[i] == _petals[i] && _psLeaves[i] == _leaves[i] && _psDebris[i] == _debris[i] && _psMotes[i] == _motes[i];
            float expWind = ClimateCatalog.WeatherWind[(int)AWeather[i]];
            windOk &= Math.Abs(_wind[i] - expWind) <= 0.001f;
            umbrellaOk &= _umbVisible[i] == ExpUmbrella[i] && _umbCarriers[i] == 12 && _pedCount[i] == 28;
            rainOk &= _rainActiveAnchor[i] == ExpRain[i];
            rainOk &= _flashesAnchor[i] == ExpLightning[i];
            if (i == 6) rainbowOk &= _rainbowVisible[i] && _rainbowOpacity[i] > 0.2f;
            else rainbowOk &= !_rainbowVisible[i] && _rainbowOpacity[i] <= 0.001f;
        }
        bool fxVisibleOk = true;
        for (int i = 0; i < AnchorCount; i++) fxVisibleOk &= _fxVisible[i];

        // 闪电：雷暴锚点补曝光包络峰值 > 0.75、补光峰值 > 1.8、闪电瞬间比常态亮；非闪电天气无包络
        // （包络首帧 = 1 - dt/0.10，60–120 fps 下峰值 0.83–0.92，故阈值取 0.75 而非 0.9）
        bool flashOk = existOk && _flashBoostPeak[5] > 0.75f && _flashFillPeak[5] > 1.8f
                       && _flashBoost[5] > 0.3f && _lum5Flash > _lum5Normal + 0.8f
                       && _flashBoostPeak[0] <= 0.001f && _flashFillPeak[0] <= 0.001f && _flashBoostPeak[4] <= 0.001f;
        // 天气调色基值不回退（P1 口径：暴雨曝光比晴低 0.2EV 以上）
        bool gradingOk = _postExposure[4] < _postExposure[1] - 0.2f;
        bool springAblOk = _ablSpringOk;      // 春晴 FX 开/关像素差 > 0.20
        bool umbAblOk = _ablUmbrellaOk;       // 暴雨行人开/关像素差 > 0.02
        bool pedOk = _pedAutoInstalled && _pedCountOk && _pedCarriersOk && _pedSidewalkOk && _pedMovedOk;
        bool boxOk = _boxOk;
        // draw call 预算：P4 增量（FX + 骨骼行人/雨伞，春晴全开）≤ 70 dc（P6 行人由占位胶囊改骨骼网格后实测口径；P7 三档画质统一收口）。
        // 注：Windows 端基线（影调/反射/SSAO/车流）本身已 ≥578 dc，超出路线里写的 ~600 预算 → 记 W-PERF-01（P7 三档画质收口）。
        float dcDelta = _dcOn - _dcOff;
        bool dcOk = _dcValid && _dcOn > 0f && _dcOff > 0f && dcDelta >= 0f && dcDelta <= 70f;

        bool pass = existOk && appliedOk && countsOk && psCountsOk && windOk && umbrellaOk && rainOk && rainbowOk && fxVisibleOk
                    && flashOk && gradingOk && springAblOk && umbAblOk && pedOk && boxOk && _autoRainbowOk && dcOk
                    && _closeupUmbrellaOk && _closeupSpringOk;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinClimateFxProbe（编辑器 Play 渲染到 RT，固定机位九锚点 + 消融：春晴 FX 开/关、暴雨行人开/关、自动彩虹、draw call 增量）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("scene", JsonValue.String(ScenePath));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("camera", JsonValue.String("固定机位 pos=(4.4,2.4,8) rot=(6,0,0) fov=62；禁用 ChaseCamera，隐藏 HUD"));
        root.Set("lookStatus", JsonValue.String(_lookStatus ?? ""));
        root.Set("sourceOfTruth", JsonValue.String("web/play/src/climate_fx.js + web/play/src/pedestrians.js（阈值/调色板/速度/数量逐项对齐）"));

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
            a.Set("petals", JsonValue.Number(_petals[i]));
            a.Set("leaves", JsonValue.Number(_leaves[i]));
            a.Set("debris", JsonValue.Number(_debris[i]));
            a.Set("motes", JsonValue.Number(_motes[i]));
            a.Set("psPetals", JsonValue.Number(_psPetals[i]));
            a.Set("psLeaves", JsonValue.Number(_psLeaves[i]));
            a.Set("psDebris", JsonValue.Number(_psDebris[i]));
            a.Set("psMotes", JsonValue.Number(_psMotes[i]));
            a.Set("wind", JsonValue.Number(Math.Round(_wind[i], 3)));
            a.Set("rainbowVisible", JsonValue.Bool(_rainbowVisible[i]));
            a.Set("rainbowOpacity", JsonValue.Number(Math.Round(_rainbowOpacity[i], 3)));
            a.Set("flashBoost", JsonValue.Number(Math.Round(_flashBoost[i], 3)));
            a.Set("flashBoostPeak", JsonValue.Number(Math.Round(_flashBoostPeak[i], 3)));
            a.Set("flashFillPeak", JsonValue.Number(Math.Round(_flashFillPeak[i], 2)));
            a.Set("rainActive", JsonValue.Bool(_rainActiveAnchor[i]));
            a.Set("lightning", JsonValue.Bool(_flashesAnchor[i]));
            a.Set("flashes", JsonValue.Number(_flashCountAnchor[i]));
            a.Set("effectivePostExposure", JsonValue.Number(Math.Round(_postExposure[i], 3)));
            a.Set("pedBodyParts", JsonValue.Number(_pedCount[i]));
            a.Set("umbrellaVisible", JsonValue.Bool(_umbVisible[i]));
            a.Set("umbrellaCarriers", JsonValue.Number(_umbCarriers[i]));
            a.Set("umbrellaExpected", JsonValue.Bool(ExpUmbrella[i]));
            a.Set("meanLum", JsonValue.Number(Math.Round(_meanLum[i], 2)));
            a.Set("meanSat", JsonValue.Number(Math.Round(_meanSat[i], 4)));
            anchors.Add(a);
        }
        root.Set("anchors", anchors);

        JsonValue flash = JsonValue.NewObject();
        flash.Set("lumNormal", JsonValue.Number(Math.Round(_lum5Normal, 2)));
        flash.Set("lumFlash", JsonValue.Number(Math.Round(_lum5Flash, 2)));
        flash.Set("boostPeak", JsonValue.Number(Math.Round(_flashBoostPeak[5], 3)));
        flash.Set("fillPeak", JsonValue.Number(Math.Round(_flashFillPeak[5], 2)));
        root.Set("lightningAnchor5", flash);

        JsonValue peds = JsonValue.NewObject();
        peds.Set("autoInstalled", JsonValue.Bool(_pedAutoInstalled));
        peds.Set("count", JsonValue.Number(M0Pedestrians.Count));
        peds.Set("bodyParts", JsonValue.Number(_peds != null ? _peds.BodyParts : 0));
        peds.Set("sharedMaterials", JsonValue.Number(_peds != null ? _peds.SharedMaterials : 0));
        peds.Set("umbrellaCarriers", JsonValue.Number(_peds != null ? _peds.UmbrellaCarriers : 0));
        peds.Set("sidewalkOk", JsonValue.Bool(_pedSidewalkOk));
        peds.Set("movedDelta", JsonValue.Number(Math.Round(_pedMoveDelta, 3)));
        root.Set("pedestrians", peds);

        JsonValue box = JsonValue.NewObject();
        box.Set("checked", JsonValue.Number(_boxChecked));
        box.Set("violations", JsonValue.Number(_boxViolations));
        box.Set("xMin", JsonValue.Number(Math.Round(_boxMin[0], 2)));
        box.Set("xMax", JsonValue.Number(Math.Round(_boxMax[0], 2)));
        box.Set("yMin", JsonValue.Number(Math.Round(_boxMin[1], 2)));
        box.Set("yMax", JsonValue.Number(Math.Round(_boxMax[1], 2)));
        box.Set("zMin", JsonValue.Number(Math.Round(_boxMin[2], 2)));
        box.Set("zMax", JsonValue.Number(Math.Round(_boxMax[2], 2)));
        root.Set("particleBox", box);

        JsonValue abl = JsonValue.NewObject();
        abl.Set("springFxOnOffDiff", JsonValue.Number(Math.Round(_ablSpringDiff, 3)));
        abl.Set("springFxOnOffRatio", JsonValue.Number(Math.Round(_ablSpringDiffRatio, 4)));
        abl.Set("umbrellaOnOffDiff", JsonValue.Number(Math.Round(_ablUmbrellaDiff, 3)));
        abl.Set("umbrellaOnOffRatio", JsonValue.Number(Math.Round(_ablUmbrellaDiffRatio, 4)));
        abl.Set("autoRainbowSec", JsonValue.Number(Math.Round(_autoRainbowSec, 2)));
        abl.Set("drawCallsOn", JsonValue.Number(Math.Round(_dcOn, 1)));
        abl.Set("drawCallsOff", JsonValue.Number(Math.Round(_dcOff, 1)));
        abl.Set("drawCallsBodyOnly", JsonValue.Number(Math.Round(_dcByStep[1], 1)));
        abl.Set("drawCallsUmbrellaOnly", JsonValue.Number(Math.Round(_dcByStep[2], 1)));
        abl.Set("drawCallsPedsBodyUmb", JsonValue.Number(Math.Round(_dcByStep[3], 1)));
        abl.Set("drawCallsPedsAll", JsonValue.Number(Math.Round(_dcByStep[4], 1)));
        abl.Set("drawCallsFxOnly", JsonValue.Number(Math.Round(_dcFxOnly, 1)));
        abl.Set("drawCallsFxDelta", JsonValue.Number(Math.Round(_dcFxOnly - _dcOff, 1)));
        abl.Set("drawCallsPedsDelta", JsonValue.Number(Math.Round(_dcOn - _dcFxOnly, 1)));
        abl.Set("drawCallsDelta", JsonValue.Number(Math.Round(dcDelta, 1)));
        abl.Set("drawCallsRecorderValid", JsonValue.Bool(_dcValid));
        root.Set("ablation", abl);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("anchorsImagesExist", JsonValue.Bool(existOk));
        checks.Set("climateAppliedAll", JsonValue.Bool(appliedOk));
        checks.Set("fxCountsMatchWeb", JsonValue.Bool(countsOk));
        checks.Set("particleSystemCountsMatch", JsonValue.Bool(psCountsOk));
        checks.Set("windMatchesWeather", JsonValue.Bool(windOk));
        checks.Set("umbrellaRulesMatchWeb", JsonValue.Bool(umbrellaOk));
        checks.Set("rainActiveMatchesWeather", JsonValue.Bool(rainOk));
        checks.Set("rainbowVisibleOnlyAnchor6", JsonValue.Bool(rainbowOk));
        checks.Set("fxVisibleAllAnchors", JsonValue.Bool(fxVisibleOk));
        checks.Set("lightningFlashBoostAndFill", JsonValue.Bool(flashOk));
        checks.Set("gradingBaselineNotRegressed", JsonValue.Bool(gradingOk));
        checks.Set("ablationSpringFxDiff", JsonValue.Bool(springAblOk));
        checks.Set("ablationUmbrellaDiff", JsonValue.Bool(umbAblOk));
        checks.Set("autoRainbowAfterWetToClear", JsonValue.Bool(_autoRainbowOk));
        checks.Set("pedestriansInstalledAndAnimated", JsonValue.Bool(pedOk));
        checks.Set("particlesInsideWrapBox", JsonValue.Bool(boxOk));
        checks.Set("drawCallDeltaWithinBudget", JsonValue.Bool(dcOk));
        checks.Set("pedestrianCloseupsExist", JsonValue.Bool(_closeupUmbrellaOk && _closeupSpringOk));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "win-climate-fx-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass);
        return pass;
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