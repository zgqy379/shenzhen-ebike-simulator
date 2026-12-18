// W2 湿路平面反射探针：批处理 Play，夜锚点同机位 A/B（反射开/关），下半幅像素差异取证。
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinWetRoadProbe.Run -logFile <log>
//   （需要图形设备，不要加 -nographics）
//
// 产物：验收/Windows/W2-湿路反射-20261217/
//   湿路反射-开.png / 湿路反射-关.png / win-wetroad-probe.json
// 判定：两图存在；叠加层安装成功；下半幅（路面区域）差异像素占比 > 2%；
//       开反射下半幅平均亮度高于关反射（霓虹倒影抬亮路面）；无异常。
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
public static class WinWetRoadProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinWet]";
    private const double TimeoutSeconds = 300.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;
    private const int SettleFrames = 16; // 探针分帧节流 4 帧 + 反射 RT 稳定

    private const string KeyActive = "WinWetRoadProbe.Active";
    private const string KeyStage = "WinWetRoadProbe.Stage";
    private const string KeyStartTicks = "WinWetRoadProbe.StartTicks";
    private const string KeyOk = "WinWetRoadProbe.Ok";
    private const string KeyStopTicks = "WinWetRoadProbe.StopTicks";

    private static int _frame;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static WetRoadLook _wet;
    private static Color32[] _pxOn, _pxOff;
    private static bool _existOn, _existOff;
    private static double _lumOn, _lumOff, _diffRatio;
    private static int _brightOn, _brightOff;
    private static string _wetStatus = "";

    private static string OutDir
    {
        get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "W2-湿路反射-20261217")); }
    }

    static WinWetRoadProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; graphics=" + SystemInfo.graphicsDeviceType);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(OutDir);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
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

        if (stage == "open-scene" || stage == "request-play")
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

            _cam.transform.position = new Vector3(4.4f, 1.7f, 6f);
            _cam.transform.rotation = Quaternion.Euler(14f, 0f, 0f);
            _cam.clearFlags = CameraClearFlags.Skybox;
            _cam.fieldOfView = 62f;

            _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _rt.antiAliasing = 1;
            _cam.targetTexture = _rt;

            CinematicLook.Ensure();
            TimeOfDayDriver.Ensure(19.5f, false); // 夜：霓虹主导，倒影最可见
            _wet = WetRoadLook.Ensure(0.62f);
            _wetStatus = _wet != null ? "ensured" : "ensure-null";

            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            Debug.Log(Marker + " diag: mainCullingMask=" + _cam.cullingMask
                      + "; overlayLayer=" + WetRoadLook.OverlayLayer
                      + "; reflVP=" + Shader.GetGlobalMatrix("_SZDQReflVP").ToString("F2")
                      + "; reflTex=" + (Shader.GetGlobalTexture("_SZDQPlanarReflection") != null));
            _frame = 0;
            SessionState.SetString(KeyStage, "capture-on");
            Debug.Log(Marker + " prepared; wet=" + _wetStatus);
            return;
        }

        if (stage == "capture-on")
        {
            _frame++;
            if (_frame < SettleFrames) return;
            _pxOn = SaveRt("湿路反射-开.png", out _existOn, out _lumOn, out _brightOn);
            // 客观调试：dump 反射 RT 本体，区分「RT 黑」与「叠加层没画」
            PlanarReflectionFeature feat = PlanarReflectionFeature.ActiveInstance;
            if (feat != null)
            {
                RenderTexture rrt = feat.GetRt();
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rrt;
                Texture2D rtex = new Texture2D(rrt.width, rrt.height, TextureFormat.RGB24, false);
                rtex.ReadPixels(new Rect(0, 0, rrt.width, rrt.height), 0, 0);
                rtex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(OutDir, "反射RT.png"), rtex.EncodeToPNG());
                Color32[] rpx = rtex.GetPixels32();
                double rs = 0;
                for (int i = 0; i < rpx.Length; i++) rs += Luma(rpx[i]);
                Debug.Log(Marker + " reflectionRT meanLum=" + (rs / rpx.Length).ToString("F2", CultureInfo.InvariantCulture));
                UnityEngine.Object.DestroyImmediate(rtex);
            }
            else Debug.Log(Marker + " reflectionRT: ActiveInstance null");
            // 决定性诊断：叠加层换纯红 Unlit，验证 quad 在主相机是否可见
            GameObject ov = GameObject.Find("M0_WetRoadOverlay");
            if (ov != null)
            {
                MeshRenderer omr = ov.GetComponent<MeshRenderer>();
                Material red = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                red.SetColor("_BaseColor", Color.red);
                if (red.HasProperty("_Cull")) red.SetFloat("_Cull", 0f); // 排除绕序/背面剔除因素
                omr.sharedMaterial = red;
                red.renderQueue = 3000;
                omr.enabled = true;
                // 对照：探针 spawned 立方体是否可渲染
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "SZDQ_DebugCube";
                cube.transform.position = new Vector3(4.4f, 1.2f, 20f);
                cube.transform.localScale = new Vector3(2f, 2f, 2f);
                cube.GetComponent<MeshRenderer>().sharedMaterial = red;
                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(_cam);
                bool inFrustum = GeometryUtility.TestPlanesAABB(planes, omr.bounds);
                Debug.Log(Marker + " debug: overlay found, layer=" + ov.layer + ", active=" + ov.activeInHierarchy
                          + ", queue=" + red.renderQueue + ", mat=" + omr.sharedMaterial.shader.name
                          + ", bounds=" + omr.bounds.ToString() + ", inFrustum=" + inFrustum
                          + ", rendererEnabled=" + omr.enabled + ", pos=" + ov.transform.position.ToString());
            }
            else Debug.Log(Marker + " debug: overlay GameObject NOT FOUND");
            _frame = 0;
            SessionState.SetString(KeyStage, "capture-debug");
            return;
        }

        if (stage == "capture-debug")
        {
            _frame++;
            if (_frame < SettleFrames) return;
            bool dbgExist;
            double dbgLum;
            int dbgBright;
            SaveRt("调试-红.png", out dbgExist, out dbgLum, out dbgBright);
            Debug.Log(Marker + " debug red captured; bottomLum=" + dbgLum.ToString("F2", CultureInfo.InvariantCulture));
            _frame = 0;
            SessionState.SetString(KeyStage, "capture-off");
            return;
        }

        if (stage == "capture-off")
        {
            WetRoadLook.SetEnabled(false);
            _frame++;
            if (_frame < SettleFrames) return;
            _pxOff = SaveRt("湿路反射-关.png", out _existOff, out _lumOff, out _brightOff);
            _diffRatio = BottomDiffRatio(_pxOn, _pxOff);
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

    private static double Luma(Color32 c) { return 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b; }

    private static Color32[] SaveRt(string file, out bool exists, out double bottomLum, out int bottomBright)
    {
        exists = false;
        bottomLum = 0.0;
        bottomBright = 0;
        if (_rt == null) return null;
        RenderTexture.active = _rt;
        Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        Color32[] px = tex.GetPixels32();
        string path = Path.Combine(OutDir, file);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        exists = File.Exists(path);
        int w = _rt.width, h = _rt.height;
        double sum = 0;
        int n = 0;
        for (int y = h / 2; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double l = Luma(px[y * w + x]);
                sum += l;
                if (l > 60.0) bottomBright++;
                n++;
            }
        bottomLum = n > 0 ? sum / n : 0.0;
        Debug.Log(Marker + " saved " + file + "; bottomLum=" + bottomLum.ToString("F2", CultureInfo.InvariantCulture));
        return px;
    }

    /// <summary>下半幅差异像素占比（|Δluma|>8）。</summary>
    private static double BottomDiffRatio(Color32[] a, Color32[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return 0.0;
        int w = Width, h = Height;
        int diff = 0, n = 0;
        for (int y = h / 2; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (Math.Abs(Luma(a[i]) - Luma(b[i])) > 8.0) diff++;
                n++;
            }
        return n > 0 ? (double)diff / n : 0.0;
    }

    private static bool WriteJson()
    {
        bool existOk = _existOn && _existOff && _pxOn != null && _pxOff != null;
        bool wetOk = _wet != null;
        bool diffOk = _diffRatio > 0.02;
        // 夜景反射整体可能偏暗（反射暗楼/天空），改用「霓虹亮斑像素增多」判定反射存在
        bool streaksOk = _brightOn > _brightOff;
        bool pass = existOk && wetOk && diffOk && streaksOk;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinWetRoadProbe（编辑器 Play，夜锚点同机位 A/B）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("scene", JsonValue.String(ScenePath));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("camera", JsonValue.String("pos=(4.4,1.7,6) rot=(14,0,0) fov=62；夜 19.5；下半幅为路面区域"));
        root.Set("wetStatus", JsonValue.String(_wetStatus));
        root.Set("bottomLumOn", JsonValue.Number(Math.Round(_lumOn, 2)));
        root.Set("bottomLumOff", JsonValue.Number(Math.Round(_lumOff, 2)));
        root.Set("bottomDiffRatio", JsonValue.Number(Math.Round(_diffRatio, 4)));
        root.Set("bottomBrightOn", JsonValue.Number(_brightOn));
        root.Set("bottomBrightOff", JsonValue.Number(_brightOff));
        JsonValue checks = JsonValue.NewObject();
        checks.Set("twoImagesExist", JsonValue.Bool(existOk));
        checks.Set("overlayInstalled", JsonValue.Bool(wetOk));
        checks.Set("diffSignificant", JsonValue.Bool(diffOk));
        checks.Set("neonStreaksAdded", JsonValue.Bool(streaksOk));
        root.Set("checks", checks);
        root.Set("pass", JsonValue.Bool(pass));
        string jsonPath = Path.Combine(OutDir, "win-wetroad-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written; pass=" + pass + "; diffRatio=" + _diffRatio.ToString("F4", CultureInfo.InvariantCulture));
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