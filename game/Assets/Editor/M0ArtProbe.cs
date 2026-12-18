// M0 高细节 3D 世界 / 模型 / 骑行动画 验收探针（编辑器 Play 模式 + RenderTexture 截图）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod M0ArtProbe.Run -logFile <log>
// 产物：验收/M0/美术升级-20261217/01..08 截图 + art-probe.json
// 判定：8 张图存在/曝光/暗部/高光/细节量；10 辆 AI + 主角动画绑定；AI 位移+轮转；玩家转向时轮转/转把/倾斜/车身俯仰/头部动作。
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
public static class M0ArtProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[M0ArtProbe]";
    private const string OutRel = "验收/M0/图生3D-20261217";
    private const double TimeoutSeconds = 300.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 28;
    private const int AiObserveFrames = 32;
    private const int SettleFrames = 7;
    private const int DriveFrames = 100;

    private const string KeyActive = "M0ArtProbe.Active";
    private const string KeyStage = "M0ArtProbe.Stage";
    private const string KeyStartTicks = "M0ArtProbe.StartTicks";
    private const string KeyOk = "M0ArtProbe.Ok";
    private const string KeyStopTicks = "M0ArtProbe.StopTicks";

    private static int _frame;
    private static int _shotIndex;
    private static int _shotRetry;
    private static float _observeStartTime;
    private static float _driveStartTime;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static CinematicLook _look;
    private static string _lookStatus = "";
    private static M0ScooterAnimator _aiAnim;
    private static AICruiser _aiRef;
    private static Vector3 _aiPos0;
    private static float _aiTravel0;
    private static float _aiAngle0;
    private static float _aiPosDelta;
    private static float _aiTravelDelta;
    private static float _aiAngleDelta;
    private static RiderController _rider;
    private static M0ScooterAnimator _playerAnim;
    private static Vector3 _playerPos0;
    private static float _playerTravel0;
    private static float _playerAngle0;
    private static float _playerSpeed;
    private static float _playerLean;
    private static float _playerSteer;
    private static float _playerBob;
    private static float _playerHeadYaw;
    private static float _playerHeadYawPeak;
    private static float _playerPitch;
    private static string _failReason = "";

    private sealed class Shot
    {
        public string file;
        public Vector3 pos;
        public Vector3 euler;
        public Vector3 lookAt;
        public bool useLookAt;
        public float fov;
        public Shot(string f, Vector3 p, Vector3 eulerOrTarget, float fov, bool useTarget)
        {
            file = f; pos = p; this.fov = fov; useLookAt = useTarget;
            if (useTarget) { lookAt = eulerOrTarget; euler = Vector3.zero; }
            else { euler = eulerOrTarget; lookAt = Vector3.zero; }
        }
    }

    private static readonly List<Shot> Shots = new List<Shot>();
    private static readonly List<string> ShotFiles = new List<string>();
    private static readonly List<ImgMetrics> ShotMetrics = new List<ImgMetrics>();
    private static int _totalRenderers;
    private static long _totalTris;

    private sealed class ImgMetrics
    {
        public double meanLum, p5, p50, p95, contrast, darkRatio, brightRatio, saturation, colorfulness, edgeDensity;
    }

    static M0ArtProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batch=" + Application.isBatchMode + "; unity=" + Application.unityVersion);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "open-scene");
        SessionState.SetString(KeyStartTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        Shots.Clear(); ShotFiles.Clear(); ShotMetrics.Clear();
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
    }

    private static string OutDir
    {
        get
        {
            // W3 自检改进：可把探针产物写到独立目录，避免覆盖既有轮次证据；默认值不变。
            string overrideDir = Environment.GetEnvironmentVariable("SZDQ_W3_ART_PROBE_DIR");
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", OutRel));
        }
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;
        string stage = SessionState.GetString(KeyStage, "");
        if (stage == "done") return;
        long ticks;
        double elapsed = 0.0;
        if (long.TryParse(SessionState.GetString(KeyStartTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks > 0)
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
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
                Debug.Log(Marker + " PLAY ENTERED frame=" + Time.frameCount + "; scene=" + SceneManager.GetActiveScene().name);
                SessionState.SetString(KeyStage, "preparing");
                _frame = 0;
                _cam = Camera.main;
            }
            return;
        }

        if (stage == "stopping-play")
        {
            long stopTicks; double stopElapsed = 0;
            long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out stopTicks);
            if (stopTicks > 0) stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            if (EditorApplication.isPlaying && stopElapsed < 6.0) return;
            Debug.Log(Marker + " PLAY EXITED waited=" + stopElapsed.ToString("F1", CultureInfo.InvariantCulture));
            Finish(SessionState.GetBool(KeyOk, false), _failReason);
            return;
        }
        if (!Application.isPlaying) return;

        if (stage == "preparing")
        {
            _frame++;
            if (_frame < WarmupFrames) return;
            if (_cam == null) _cam = Camera.main;
            if (_cam == null) { Finish(false, "no-camera"); return; }

            // 统计场景渲染负载
            _totalRenderers = 0; _totalTris = 0;
            Renderer[] allR = UnityEngine.Object.FindObjectsOfType<Renderer>(true);
            for (int i = 0; i < allR.Length; i++)
            {
                _totalRenderers++;
                MeshFilter mf = allR[i].GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) _totalTris += mf.sharedMesh.triangles.Length / 3;
            }
            var anims = UnityEngine.Object.FindObjectsOfType<M0ScooterAnimator>(true);
            int bound = 0; foreach (var a in anims) if (a.Bound) bound++;
            Debug.Log(Marker + " scene stats: renderers=" + _totalRenderers + " tris=" + _totalTris
                      + " animators=" + anims.Length + " bound=" + bound);

            // AI 动画观测：取一辆活跃 AI
            AICruiser[] ais = UnityEngine.Object.FindObjectsOfType<AICruiser>();
            for (int i = 0; i < ais.Length && _aiRef == null; i++)
            {
                if (ais[i] == null || !ais[i].gameObject.activeInHierarchy) continue;
                M0ScooterAnimator a = ais[i].GetComponentInChildren<M0ScooterAnimator>(true);
                if (a != null && a.Bound) { _aiRef = ais[i]; _aiAnim = a; }
            }
            if (_aiRef != null)
            {
                _aiPos0 = _aiRef.transform.position;
                _aiTravel0 = _aiAnim.WheelTravelM;
                _aiAngle0 = _aiAnim.WheelAngleTotalDeg;
            }
            _frame = 0;
            _observeStartTime = Time.time;
            Debug.Log(Marker + " observe-ai start: t=" + Time.time.ToString("F2", CultureInfo.InvariantCulture) + " frame=" + Time.frameCount);
            SessionState.SetString(KeyStage, "observe-ai");
            return;
        }

        if (stage == "observe-ai")
        {
            _frame++;
            if (_frame < 8 || Time.time - _observeStartTime < 0.75f) return;
            if (_aiRef != null && _aiAnim != null)
            {
                _aiPosDelta = Vector3.Distance(_aiRef.transform.position, _aiPos0);
                _aiTravelDelta = _aiAnim.WheelTravelM - _aiTravel0;
                _aiAngleDelta = _aiAnim.WheelAngleTotalDeg - _aiAngle0;
            }
            Debug.Log(Marker + " observe-ai end: t=" + Time.time.ToString("F2", CultureInfo.InvariantCulture) + " dt="
                      + (Time.time - _observeStartTime).ToString("F2", CultureInfo.InvariantCulture));
            // 冻结 AI 并重排成利于取景的街景车队（动画观测已完成）
            AICruiser[] ais = UnityEngine.Object.FindObjectsOfType<AICruiser>(true);
            float[] showX = { 4.05f, 4.80f, 1.75f, 4.15f, 4.78f, -1.75f, 4.25f, 4.80f, 1.75f, 4.45f };
            float[] showZ = { 18f, 24f, 36f, 58f, 71f, 88f, 112f, 126f, 140f, 158f };
            int activeIdx = 0;
            for (int i = 0; i < ais.Length; i++)
            {
                if (ais[i] == null) continue;
                bool activeNow = ais[i].gameObject.activeInHierarchy && ais[i].enabled;
                if (activeNow)
                {
                    int k = activeIdx % showX.Length;
                    Vector3 p = new Vector3(showX[k], 0f, showZ[k]);
                    ais[i].transform.position = p;
                    ais[i].transform.rotation = Quaternion.Euler(0f, (k % 3 - 1) * 2.0f, 0f);
                    Rigidbody rb = ais[i].GetComponent<Rigidbody>();
                    if (rb != null) rb.position = p;
                    activeIdx++;
                }
                ais[i].enabled = false;
                M0ScooterAnimator a = ais[i].GetComponentInChildren<M0ScooterAnimator>(true);
                if (a != null) a.enabled = false;
            }
            Debug.Log(Marker + " repositioned active AI count=" + activeIdx);
            M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();
            if (hud != null) hud.visible = false;
            ChaseCamera chase = _cam.GetComponent<ChaseCamera>();
            if (chase != null) chase.enabled = false;
            _look = CinematicLook.Ensure();
            _lookStatus = _look != null ? _look.LastStatus : "null";
            Debug.Log(Marker + " look=" + _lookStatus + "; aiMoved=" + _aiPosDelta.ToString("F2", CultureInfo.InvariantCulture)
                      + "m aiTravel=" + _aiTravelDelta.ToString("F2", CultureInfo.InvariantCulture)
                      + "m aiWheels=" + _aiAngleDelta.ToString("F0", CultureInfo.InvariantCulture) + "deg");

            // 建立取景列表
            Shots.Clear();
            Shots.Add(new Shot("01-起点追尾-黄昏街道.png", new Vector3(3.55f, 2.10f, -1.20f), new Vector3(4.4f, 1.25f, 7.0f), 60f, true));
            Shots.Add(new Shot("02-街道中段-底商与公交站.png", new Vector3(3.35f, 2.45f, 44.0f), new Vector3(4.4f, 1.70f, 58f), 60f, true));
            Shots.Add(new Shot("03-路口-信号灯斑马线.png", new Vector3(3.05f, 2.50f, 88.0f), new Vector3(4.45f, 1.35f, 101f), 62f, true));
            Shots.Add(new Shot("04-施工围挡与天际线.png", new Vector3(3.35f, 3.00f, 177.0f), new Vector3(4.2f, 1.55f, 196f), 60f, true));
            Shots.Add(new Shot("05-主角电鸡-后四分之三近景.png", new Vector3(6.25f, 1.72f, 2.05f), new Vector3(4.4f, 1.02f, 4.05f), 36f, true));
            Shots.Add(new Shot("06-主角电鸡-前四分之三近景.png", new Vector3(2.75f, 1.55f, 6.15f), new Vector3(4.4f, 1.02f, 4.05f), 36f, true));
            // 外卖骑手近景：找激活了 Delivery_Box 的 AI
            Transform target = null;
            for (int i = 0; i < ais.Length; i++)
            {
                if (ais[i] == null || !ais[i].gameObject.activeInHierarchy) continue;
                Transform box = M0ScooterAnimator.FindDeep(ais[i].transform, "Delivery_Box");
                if (box != null && box.gameObject.activeSelf) { target = ais[i].transform; break; }
            }
            if (target == null && _aiRef != null && _aiRef.gameObject.activeInHierarchy) target = _aiRef.transform;
            if (target != null)
            {
                Vector3 p = target.position;
                // 机位放在车行道一侧（左后 3/4），避开人行道灯杆/行道树遮挡
                Shots.Add(new Shot("07-外卖骑手-近景.png", p + new Vector3(-1.95f, 1.45f, -2.40f), p + new Vector3(0f, 1.00f, 0.15f), 34f, true));
            }
            else
            {
                Shots.Add(new Shot("07-外卖骑手-近景.png", new Vector3(5.2f, 1.5f, 9.0f), new Vector3(4.4f, 0.9f, 11.5f), 34f, true));
            }

            _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _rt.name = "M0ArtProbeRT";
            _rt.antiAliasing = 4;
            _cam.targetTexture = _rt;
            _cam.nearClipPlane = 0.08f;
            _shotIndex = 0;
            _frame = 0;
            ApplyShot(Shots[0]);
            SessionState.SetString(KeyStage, "shots");
            return;
        }

        if (stage == "shots")
        {
            _frame++;
            if (_frame < SettleFrames) return;
            Shot s = Shots[_shotIndex];
            ImgMetrics m = SaveRt(s.file);
            if (m.meanLum < 2.0 && _shotRetry < 4)
            {
                _shotRetry++;
                _frame = 0;
                Debug.Log(Marker + " shot too dark, retry " + _shotRetry + " for " + s.file);
                return;
            }
            _shotRetry = 0;
            ShotFiles.Add(s.file); ShotMetrics.Add(m);
            _shotIndex++;
            _frame = 0;
            if (_shotIndex < Shots.Count) { ApplyShot(Shots[_shotIndex]); return; }
            // 开始骑行动画观测
            _rider = UnityEngine.Object.FindObjectOfType<RiderController>();
            if (_rider == null) { _failReason = "no-rider"; Finish(false, _failReason); return; }
            _playerAnim = _rider.visualRoot != null ? _rider.visualRoot.GetComponent<M0ScooterAnimator>() : null;
            _playerPos0 = _rider.transform.position;
            _playerTravel0 = _playerAnim != null ? _playerAnim.WheelTravelM : 0f;
            _playerAngle0 = _playerAnim != null ? _playerAnim.WheelAngleTotalDeg : 0f;
            _playerHeadYawPeak = 0f;
            _rider.SetAutoDrive(true, 1f, 0f, 0.85f);
            _frame = 0;
            _driveStartTime = Time.time;
            SessionState.SetString(KeyStage, "drive");
            Debug.Log(Marker + " drive start: anim=" + (_playerAnim != null) + " bound=" + (_playerAnim != null && _playerAnim.Bound)
                      + " t=" + Time.time.ToString("F2", CultureInfo.InvariantCulture) + " frame=" + Time.frameCount);
            return;
        }

        if (stage == "drive")
        {
            _frame++;
            // 相机 3/4 后追跟随，拍转向姿态
            Vector3 cp = _rider.transform.TransformPoint(new Vector3(0.85f, 1.45f, -3.55f));
            Vector3 lt = _rider.transform.TransformPoint(new Vector3(0f, 0.95f, 0.9f));
            _cam.transform.position = cp;
            _cam.transform.rotation = Quaternion.LookRotation(lt - cp, Vector3.up);
            _cam.fieldOfView = 48f;
            // 头部次级动作按峰值判定：单帧瞬时值会被「张望正弦」与转向抵消，跨次运行不稳定。
            if (_playerAnim != null) _playerHeadYawPeak = Mathf.Max(_playerHeadYawPeak, Mathf.Abs(_playerAnim.HeadYawDeg));
            if (_frame < 12 || Time.time - _driveStartTime < 1.9f) return;
            Debug.Log(Marker + " drive wait end: t=" + Time.time.ToString("F2", CultureInfo.InvariantCulture) + " dt="
                      + (Time.time - _driveStartTime).ToString("F2", CultureInfo.InvariantCulture) + " frames=" + _frame);

            _playerSpeed = _rider.SpeedKmh;
            _playerLean = _rider.LeanAngleDeg;
            if (_playerAnim != null)
            {
                _playerSteer = _playerAnim.SteerAngleDeg;
                _playerBob = _playerAnim.BodyBobM;
                _playerHeadYaw = _playerAnim.HeadYawDeg;
                _playerPitch = _playerAnim.PitchDeg;
            }
            float dist = Vector3.Distance(_rider.transform.position, _playerPos0);
            float travel = (_playerAnim != null ? _playerAnim.WheelTravelM : 0f) - _playerTravel0;
            float angle = (_playerAnim != null ? _playerAnim.WheelAngleTotalDeg : 0f) - _playerAngle0;
            Debug.Log(Marker + " drive end: dist=" + dist.ToString("F2", CultureInfo.InvariantCulture)
                      + "m speed=" + _playerSpeed.ToString("F1", CultureInfo.InvariantCulture)
                      + "km/h travel=" + travel.ToString("F2", CultureInfo.InvariantCulture)
                      + "m wheelDeg=" + angle.ToString("F0", CultureInfo.InvariantCulture)
                      + " steer=" + _playerSteer.ToString("F1", CultureInfo.InvariantCulture)
                      + " lean=" + _playerLean.ToString("F1", CultureInfo.InvariantCulture)
                      + " headYaw=" + _playerHeadYaw.ToString("F1", CultureInfo.InvariantCulture));
            ShotFiles.Add("08-骑行中-转向倾斜.png"); ShotMetrics.Add(SaveRt("08-骑行中-转向倾斜.png"));
            _rider.SetAutoDrive(false, 0f, 1f, 0f);
            _frame = 0;
            SessionState.SetString(KeyStage, "post-drive");
            return;
        }

        if (stage == "post-drive")
        {
            _frame++;
            if (_frame < 4) return;
            bool ok = WriteJson();
            SessionState.SetBool(KeyOk, ok);
            if (_cam != null) _cam.targetTexture = null;
            RenderTexture.active = null;
            if (_rt != null) { _rt.Release(); UnityEngine.Object.DestroyImmediate(_rt); _rt = null; }
            SessionState.SetString(KeyStage, "stopping-play");
            SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            EditorApplication.isPlaying = false;
            Debug.Log(Marker + " probe done jsonOk=" + ok + "; stop play requested");
            return;
        }
    }

    private static void ApplyShot(Shot s)
    {
        _cam.transform.position = s.pos;
        _cam.transform.rotation = s.useLookAt ? Quaternion.LookRotation(s.lookAt - s.pos, Vector3.up) : Quaternion.Euler(s.euler);
        _cam.fieldOfView = s.fov;
        _frame = 0;
        Debug.Log(Marker + " shot " + s.file + " pos=" + s.pos + " fov=" + s.fov);
    }

    private static ImgMetrics SaveRt(string fileName)
    {
        RenderTexture.active = _rt;
        Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        Color32[] px = tex.GetPixels32();
        string path = Path.Combine(OutDir, fileName);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        ImgMetrics m = ComputeMetrics(px, _rt.width, _rt.height);
        Debug.Log(Marker + " saved " + fileName + " (" + new FileInfo(path).Length + " bytes) meanLum="
                  + m.meanLum.ToString("F1", CultureInfo.InvariantCulture)
                  + " p95=" + m.p95.ToString("F0", CultureInfo.InvariantCulture)
                  + " dark=" + (m.darkRatio * 100.0).ToString("F1", CultureInfo.InvariantCulture) + "%"
                  + " edge=" + m.edgeDensity.ToString("F1", CultureInfo.InvariantCulture)
                  + " color=" + m.colorfulness.ToString("F1", CultureInfo.InvariantCulture));
        return m;
    }

    private static ImgMetrics ComputeMetrics(Color32[] px, int w, int h)
    {
        int n = px.Length;
        double sumL = 0, sumL2 = 0, sumSat = 0, sumRG = 0, sumRG2 = 0, sumYB = 0, sumYB2 = 0;
        int dark = 0, bright = 0;
        int[] hist = new int[256];
        for (int i = 0; i < n; i++)
        {
            double r = px[i].r, g = px[i].g, b = px[i].b;
            double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            sumL += l; sumL2 += l * l;
            if (l < 12.0) dark++;
            if (l > 235.0) bright++;
            int bin = Mathf.Clamp(Mathf.RoundToInt((float)l), 0, 255);
            hist[bin]++;
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            sumSat += mx > 0.5 ? (mx - mn) / mx : 0.0;
            double rg = r - g, yb = 0.5 * (r + g) - b;
            sumRG += rg; sumRG2 += rg * rg; sumYB += yb; sumYB2 += yb * yb;
        }
        ImgMetrics m = new ImgMetrics();
        m.meanLum = sumL / n;
        m.contrast = Math.Sqrt(Math.Max(0.0, sumL2 / n - m.meanLum * m.meanLum));
        m.darkRatio = (double)dark / n; m.brightRatio = (double)bright / n; m.saturation = sumSat / n;
        double meanRG = sumRG / n, meanYB = sumYB / n;
        double stdRG = Math.Sqrt(Math.Max(0.0, sumRG2 / n - meanRG * meanRG));
        double stdYB = Math.Sqrt(Math.Max(0.0, sumYB2 / n - meanYB * meanYB));
        m.colorfulness = Math.Sqrt(stdRG * stdRG + stdYB * stdYB) + 0.3 * Math.Sqrt(meanRG * meanRG + meanYB * meanYB);
        m.p5 = Percentile(hist, n, 0.05); m.p50 = Percentile(hist, n, 0.50); m.p95 = Percentile(hist, n, 0.95);
        double edgeSum = 0; long edgeCount = 0;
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
                edgeSum += Math.Sqrt(gx * gx + gy * gy); edgeCount++;
            }
        }
        m.edgeDensity = edgeCount > 0 ? edgeSum / edgeCount : 0.0;
        return m;
    }

    private static double Luma(Color32 c) { return 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b; }

    private static double Percentile(int[] hist, int n, double q)
    {
        int target = (int)Math.Ceiling(q * n); int acc = 0;
        for (int i = 0; i < hist.Length; i++) { acc += hist[i]; if (acc >= target) return i; }
        return 255;
    }

    private static JsonValue MetricsToJson(ImgMetrics m)
    {
        JsonValue o = JsonValue.NewObject();
        o.Set("meanLum", JsonValue.Number(Math.Round(m.meanLum, 2)));
        o.Set("p5", JsonValue.Number(Math.Round(m.p5, 1)));
        o.Set("p50", JsonValue.Number(Math.Round(m.p50, 1)));
        o.Set("p95", JsonValue.Number(Math.Round(m.p95, 1)));
        o.Set("contrast", JsonValue.Number(Math.Round(m.contrast, 2)));
        o.Set("darkRatio", JsonValue.Number(Math.Round(m.darkRatio, 4)));
        o.Set("brightRatio", JsonValue.Number(Math.Round(m.brightRatio, 4)));
        o.Set("saturation", JsonValue.Number(Math.Round(m.saturation, 4)));
        o.Set("colorfulness", JsonValue.Number(Math.Round(m.colorfulness, 2)));
        o.Set("edgeDensity", JsonValue.Number(Math.Round(m.edgeDensity, 3)));
        return o;
    }

    private static bool WriteJson()
    {
        bool volumeOn = UnityEngine.Object.FindObjectOfType<Volume>() != null;
        bool postOn = false;
        if (_cam != null && UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null)
        {
            var data = _cam.GetUniversalAdditionalCameraData();
            postOn = data != null && data.renderPostProcessing;
        }
        bool lookApplied = _look != null && _look.Applied;

        bool allImages = ShotFiles.Count == 8;
        bool imgOk = true, exposureOk = true, darkOk = true, p95Ok = true, edgeOk = true;
        JsonValue images = JsonValue.NewArray();
        for (int i = 0; i < ShotFiles.Count; i++)
        {
            string path = Path.Combine(OutDir, ShotFiles[i]);
            bool ex = File.Exists(path);
            long bytes = ex ? new FileInfo(path).Length : 0;
            ImgMetrics m = ShotMetrics[i];
            bool world = i < 4;
            if (!ex || bytes < 90000) imgOk = false;
            if (m.meanLum < (world ? 45.0 : 38.0) || m.meanLum > 165.0) exposureOk = false;
            if (m.darkRatio > 0.30) darkOk = false;
            if (m.p95 < (world ? 125.0 : 100.0)) p95Ok = false;
            if (world && m.edgeDensity < 22.0) edgeOk = false;
            if (!world && m.edgeDensity < 12.0) edgeOk = false;
            JsonValue o = JsonValue.NewObject();
            o.Set("file", JsonValue.String(ShotFiles[i]));
            o.Set("exists", JsonValue.Bool(ex));
            o.Set("bytes", JsonValue.Number(bytes));
            o.Set("metrics", MetricsToJson(m));
            images.Add(o);
        }

        bool aiMoved = _aiPosDelta > 0.10f;
        bool aiWheels = _aiTravelDelta > 0.10f && _aiAngleDelta > 30f;
        float playerDist = _rider != null ? Vector3.Distance(_rider.transform.position, _playerPos0) : 0f;
        float playerTravel = (_playerAnim != null ? _playerAnim.WheelTravelM : 0f) - _playerTravel0;
        float playerAngle = (_playerAnim != null ? _playerAnim.WheelAngleTotalDeg : 0f) - _playerAngle0;
        bool driveMoved = playerDist > 0.40f;
        bool driveWheels = playerTravel > 0.40f && playerAngle > 100f;
        bool driveSteer = Mathf.Abs(_playerSteer) >= 2.0f;
        bool driveLean = Mathf.Abs(_playerLean) >= 1.5f;
        bool driveHead = Mathf.Abs(_playerHeadYaw) >= 0.3f || _playerHeadYawPeak >= 1.5f;
        bool animBound = _playerAnim != null && _playerAnim.Bound;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("M0ArtProbe（编辑器 Play 模式 RT 截图 + 动画遥测）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));
        root.Set("lookStatus", JsonValue.String(_lookStatus ?? ""));
        root.Set("sceneRenderers", JsonValue.Number(_totalRenderers));
        root.Set("sceneTriangles", JsonValue.Number(_totalTris));
        JsonValue imagesNode = JsonValue.NewObject();
        for (int i = 0; i < ShotFiles.Count; i++)
        {
            JsonValue o = JsonValue.NewObject();
            string path = Path.Combine(OutDir, ShotFiles[i]);
            o.Set("exists", JsonValue.Bool(File.Exists(path)));
            o.Set("bytes", JsonValue.Number(File.Exists(path) ? new FileInfo(path).Length : 0));
            o.Set("metrics", MetricsToJson(ShotMetrics[i]));
            imagesNode.Set(ShotFiles[i], o);
        }
        root.Set("images", imagesNode);

        JsonValue anim = JsonValue.NewObject();
        JsonValue ai = JsonValue.NewObject();
        ai.Set("posDeltaM", JsonValue.Number(Math.Round(_aiPosDelta, 3)));
        ai.Set("wheelTravelDeltaM", JsonValue.Number(Math.Round(_aiTravelDelta, 3)));
        ai.Set("wheelAngleDeltaDeg", JsonValue.Number(Math.Round(_aiAngleDelta, 1)));
        anim.Set("ai", ai);
        JsonValue pl = JsonValue.NewObject();
        pl.Set("posDeltaM", JsonValue.Number(Math.Round(playerDist, 3)));
        pl.Set("speedKmh", JsonValue.Number(Math.Round(_playerSpeed, 2)));
        pl.Set("wheelTravelDeltaM", JsonValue.Number(Math.Round(playerTravel, 3)));
        pl.Set("wheelAngleDeltaDeg", JsonValue.Number(Math.Round(playerAngle, 1)));
        pl.Set("steerAngleDeg", JsonValue.Number(Math.Round(_playerSteer, 2)));
        pl.Set("riderLeanDeg", JsonValue.Number(Math.Round(_playerLean, 2)));
        pl.Set("bodyBobM", JsonValue.Number(Math.Round(_playerBob, 4)));
        pl.Set("headYawDeg", JsonValue.Number(Math.Round(_playerHeadYaw, 2)));
        pl.Set("headYawPeakDeg", JsonValue.Number(Math.Round(_playerHeadYawPeak, 2)));
        pl.Set("pitchDeg", JsonValue.Number(Math.Round(_playerPitch, 2)));
        anim.Set("playerDrive", pl);
        root.Set("animation", anim);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("eightImagesExistAndSized", JsonValue.Bool(allImages && imgOk));
        checks.Set("exposureBalanced", JsonValue.Bool(exposureOk));
        checks.Set("darkAreasControlled", JsonValue.Bool(darkOk));
        checks.Set("highlightsPresent", JsonValue.Bool(p95Ok));
        checks.Set("detailRichnessEdgeDensity", JsonValue.Bool(edgeOk));
        checks.Set("lookApplied", JsonValue.Bool(lookApplied && volumeOn && postOn));
        checks.Set("aiMoved", JsonValue.Bool(aiMoved));
        checks.Set("aiWheelsSpinWithTravel", JsonValue.Bool(aiWheels));
        checks.Set("playerMoved", JsonValue.Bool(driveMoved));
        checks.Set("playerWheelsSpinWithTravel", JsonValue.Bool(driveWheels));
        checks.Set("playerSteeringAnimates", JsonValue.Bool(driveSteer));
        checks.Set("playerLeansInTurn", JsonValue.Bool(driveLean));
        checks.Set("playerHeadSecondaryMotion", JsonValue.Bool(driveHead));
        checks.Set("animatorBound", JsonValue.Bool(animBound));
        root.Set("checks", checks);
        bool pass = allImages && imgOk && exposureOk && darkOk && p95Ok && edgeOk && lookApplied && volumeOn && postOn
                    && aiMoved && aiWheels && driveMoved && driveWheels && driveSteer && driveLean && driveHead && animBound;
        root.Set("pass", JsonValue.Bool(pass));
        string jsonPath = Path.Combine(OutDir, "art-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass);
        if (!pass) _failReason = "checks-failed";
        return pass;
    }

    private static void Finish(bool ok, string reason)
    {
        SessionState.SetBool(KeyActive, false);
        SessionState.SetString(KeyStage, "done");
        int exitCode = ok ? 0 : 2;
        Debug.Log(Marker + " FINISH exitCode=" + exitCode + "; reason=" + (reason ?? "none"));
        if (Application.isBatchMode) EditorApplication.delayCall += delegate { EditorApplication.Exit(exitCode); };
    }
}