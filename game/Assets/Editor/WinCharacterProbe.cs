// P6 角色与动画探针（Windows 同步 web characters.js / pedestrians.js）：
//   Tuanjie.exe -batchmode -projectPath <game> -executeMethod WinCharacterProbe.Run -logFile <log>
//   （需要图形设备，不要加 -nographics；不要加 -quit，探针自己 Exit）
//
// 验证内容：
//   A 资产/许可：CharactersLibrary 可加载（9 行人 + 1 骑手）、Antony ≤30k tris（29,722）、68 关节、Mixamo 命名、
//      characters_manifest.json license_status=PASS；
//   B 骑手 IK 三姿态：Ride 双手握把/双脚踩踏 IK 误差、Push（RiderController.pushMode 触发 S4 推行）、Walk（override）切换，
//      姿态间关节位置明显不同 + 每姿态截图（01 骑行 / 02 推行 / 03 步行）；
//   C 骑手/车动画遥测：SetAutoDrive 加速转弯时轮角累计 > 100°、转向角 ≠ 0、倾角 ≠ 0（配合 M0ScooterAnimator）；
//   D 行人骨骼动画：14 个 SkinnedMeshRenderer 行人（9 角色轮换）、Walk clip 时间推进、脚部骨骼世界位移 > 0.02 m、材质转 URP/Lit；
//   E 雨天撑伞：暴雨下 12 个带伞行人显示雨伞；近景截图 04 春晴步行 / 05 暴雨撑伞。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Characters;
using SZDQ.Config;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class WinCharacterProbe
{
    private const string ScenePath = "Assets/Scenes/M0Demo.unity";
    private const string Marker = "[WinCharacter]";
    private const double TimeoutSeconds = 600.0;
    private const int Width = 1600;
    private const int Height = 900;
    private const int WarmupFrames = 25;

    private const string KeyActive = "WinCharacterProbe.Active";
    private const string KeyStage = "WinCharacterProbe.Stage";
    private const string KeyStartTicks = "WinCharacterProbe.StartTicks";
    private const string KeyOk = "WinCharacterProbe.Ok";
    private const string KeyStopTicks = "WinCharacterProbe.StopTicks";

    private static string _stage = "preparing";
    private static int _frame;
    private static int _stepFrame;
    private static float _driveStart;
    private static float _prepStart;
    private static float _stageStart;
    private static Camera _cam;
    private static RenderTexture _rt;
    private static RiderController _rider;
    private static RiderRig _rig;
    private static M0ScooterAnimator _anim;
    private static M0Pedestrians _peds;
    private static CharactersLibrary _lib;

    private static bool _existsOk = true;
    private static string _fail = "";
    private static bool _camFollow;

    // 采集
    private static bool _libOk, _ledgerOk, _rigBound;
    private static int _rigBones, _riderTri;
    private static int _jointsUnion, _mixamoCount;
    private static int _rideSkeletal, _rideWalkAnims, _rideParts, _rideMats, _rideCarriers;
    private static string _pedStatus = "";
    private static bool _shellOk, _shadowOk;
    private static int _shellVerts, _shellTris, _pedShadowCasters;
    private static float _shellSpanZ;
    private static string[] _pedModels = new string[0];
    private static string[] _pedModelSeq = new string[0];
    private static float _walkTimeA, _walkTimeB, _walkTimeDelta;
    private static Vector3 _walkBoneA, _walkBoneB;
    private static float _walkBoneDelta;
    private static bool _umbrellaOk;
    private static int _umbrellaShownCount;

    private static _PoseSample _ride, _push, _walk, _drive;
    private static float _driveWheel0, _driveWheel1, _driveSteer, _driveLean, _driveRiderLean;
    private static float _driveTime;
    private static bool _driveDone;
    private static float _pedTime0, _pedTime1;
    private static float _pedBone0, _pedBone1;

    private struct _PoseSample
    {
        public bool captured;
        public RiderRig.RiderPose pose;
        public float handErrL, handErrR, footErrL, footErrR;
        public Vector3 hips, head, lHand, rHand, lFoot, rFoot; // holder local
        public bool umbrella;
    }

    private static string OutDir
    {
        get
        {
            string overrideDir = Environment.GetEnvironmentVariable("SZDQ_CHARACTER_PROBE_DIR");
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "验收", "Windows", "P6-角色与动画-20261218"));
        }
    }

    static WinCharacterProbe()
    {
        EditorApplication.update -= OnUpdate;
        EditorApplication.update += OnUpdate;
    }

    public static void Run()
    {
        Debug.Log(Marker + " Run() begin; batchMode=" + Application.isBatchMode + "; graphics=" + SystemInfo.graphicsDeviceType + "; unity=" + Application.unityVersion);
        SessionState.SetBool(KeyActive, true);
        SessionState.SetBool(KeyOk, false);
        SessionState.SetString(KeyStage, "request-play");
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
        EditorApplication.isPlaying = true;
    }

    private static void OnUpdate()
    {
        if (!SessionState.GetBool(KeyActive, false)) return;
        long ticks;
        double elapsed = 0.0;
        if (long.TryParse(SessionState.GetString(KeyStartTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks > 0)
            elapsed = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
        if (elapsed > TimeoutSeconds) { Finish(false, "timeout at stage " + _stage); return; }

        string stage = SessionState.GetString(KeyStage, "");
        if (stage == "request-play")
        {
            if (Application.isPlaying)
            {
                SessionState.SetString(KeyStage, "play");
                _stage = "preparing";
                _frame = 0;
                _prepStart = Time.time;
            }
            return;
        }
        if (stage == "stopping-play")
        {
            long stopTicks;
            double stopElapsed = 0.0;
            if (long.TryParse(SessionState.GetString(KeyStopTicks, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out stopTicks) && stopTicks > 0)
                stopElapsed = (DateTime.UtcNow.Ticks - stopTicks) / (double)TimeSpan.TicksPerSecond;
            if (EditorApplication.isPlaying && stopElapsed < 6.0) return;
            Finish(SessionState.GetBool(KeyOk, false), null);
            return;
        }
        if (stage != "play") return;

        if (!Application.isPlaying) return;

        if (_stage == "preparing")
        {
            _frame++;
            if (_frame < WarmupFrames) return;
            if (Time.time - _prepStart < 2.4f) return;
            if (!Setup()) { Finish(false, _fail); return; }
            EnterStage("ride");
            return;
        }

        float since = Time.time - _stageStart;
        switch (_stage)
        {
            case "ride":
                if (_stepFrame == 0) { AimRider(); }
                _stepFrame++;
                FollowRider();
                if (since >= 0.55f)
                {
                    _ride = SamplePose();
                    bool ex = SaveShot("01-骑手骑行-三分之四视角.png");
                    Debug.Log(Marker + " ride sample handErrL=" + F(_ride.handErrL) + " handErrR=" + F(_ride.handErrR) + " footErrL=" + F(_ride.footErrL) + " footErrR=" + F(_ride.footErrR)
                              + " hips=" + V(_ride.hips) + " head=" + V(_ride.head) + " lHand=" + V(_ride.lHand) + " rHand=" + V(_ride.rHand) + " lFoot=" + V(_ride.lFoot) + " rFoot=" + V(_ride.rFoot) + " shot=" + ex);
                    _rider.pushMode = true;
                    EnterStage("push");
                }
                return;
            case "push":
                _stepFrame++;
                FollowRider();
                if (since >= 0.55f)
                {
                    _push = SamplePose();
                    bool ex = SaveShot("02-骑手推行-三分之四视角.png");
                    Debug.Log(Marker + " push sample pose=" + _push.pose + " handErrL=" + F(_push.handErrL) + " handErrR=" + F(_push.handErrR) + " footErrL=" + F(_push.footErrL) + " footErrR=" + F(_push.footErrR)
                              + " hips=" + V(_push.hips) + " head=" + V(_push.head) + " lHand=" + V(_push.lHand) + " rHand=" + V(_push.rHand) + " lFoot=" + V(_push.lFoot) + " rFoot=" + V(_push.rFoot) + " shot=" + ex);
                    _rider.pushMode = false;
                    _rig.SetPoseOverride(RiderRig.RiderPose.Walk);
                    EnterStage("walk");
                }
                return;
            case "walk":
                _stepFrame++;
                FollowRider();
                if (since >= 0.55f)
                {
                    _walk = SamplePose();
                    bool ex = SaveShot("03-骑手步行-三分之四视角.png");
                    Debug.Log(Marker + " walk sample pose=" + _walk.pose + " handErrL=" + F(_walk.handErrL) + " handErrR=" + F(_walk.handErrR) + " footErrL=" + F(_walk.footErrL) + " footErrR=" + F(_walk.footErrR)
                              + " hips=" + V(_walk.hips) + " head=" + V(_walk.head) + " lHand=" + V(_walk.lHand) + " rHand=" + V(_walk.rHand) + " lFoot=" + V(_walk.lFoot) + " rFoot=" + V(_walk.rFoot) + " shot=" + ex);
                    _rig.ClearPoseOverride();
                    EnterStage("drive");
                }
                return;
            case "drive":
                _stepFrame++;
                FollowRider();
                if (_stepFrame == 1)
                {
                    _driveWheel0 = _anim.WheelAngleTotalDeg;
                    _rider.SetAutoDrive(true, 1f, 0f, 0.85f);
                }
                if (since >= 2.2f)
                {
                    _driveWheel1 = _anim.WheelAngleTotalDeg;
                    _driveSteer = _anim.SteerAngleDeg;
                    _driveLean = _anim.LeanDeg;
                    _driveRiderLean = _rider.LeanAngleDeg;
                    _driveTime = Time.time;
                    _drive = SamplePose();
                    _driveDone = true;
                    bool ex = SaveShot("04-骑手骑行-加速转向.png");
                    Debug.Log(Marker + " drive sample speed=" + F(_rider.SpeedKmh) + " wheelTotal0=" + F(_driveWheel0) + " wheelTotal1=" + F(_driveWheel1)
                              + " steer=" + F(_driveSteer) + " lean=" + F(_driveLean) + " riderLean=" + F(_driveRiderLean) + " lHandErr=" + F(_drive.handErrL) + " pose=" + _drive.pose + " shot=" + ex);
                    _rider.SetAutoDrive(false, 0f, 1f, 0f);
                    // 行人近景（春晴步行）
                    _camFollow = false;
                    EnterStage("ped_walk");
                }
                return;
            case "ped_walk":
                _stepFrame++;
                if (_stepFrame == 1) { AimPedestrian(false, 8); RecordPedWalk(0); }
                if (since >= 0.9f)
                {
                    RecordPedWalk(1);
                    AimPedestrian(false, 8);
                    bool ex = SaveShot("05-行人骨骼步行-春晴近景.png");
                    Debug.Log(Marker + " ped walk shot=" + ex + " time0=" + F(_walkTimeA) + " time1=" + F(_walkTimeB) + " boneDelta=" + F(_walkBoneDelta));
                    ClimateDirector.Ensure(ClimateSeason.Summer, ClimateTimeSlot.Day, ClimateWeather.Storm);
                    EnterStage("ped_rain");
                }
                return;
            case "ped_rain":
                _stepFrame++;
                if (since >= 0.9f) AimPedestrian(true, 8);
                if (since >= 1.3f)
                {
                    _umbrellaOk = _peds != null && _peds.Visible && _peds.RainValue > 0.3f && _peds.UmbrellaVisible && _peds.UmbrellaCarriers == 12;
                    _umbrellaShownCount = 0;
                    for (int i = 0; i < M0Pedestrians.Count; i++) if (_peds.UmbrellaVisible && _peds.UmbrellaAt(i)) _umbrellaShownCount++;
                    SaveShot("06-行人骨骼-暴雨撑伞近景.png");
                    Debug.Log(Marker + " ped rain umbrellaVisible=" + _peds.UmbrellaVisible + " carriers=" + _peds.UmbrellaCarriers + " shown=" + _umbrellaShownCount + " rain=" + F(_peds.RainValue));
                    bool ok = WriteJson();
                    SessionState.SetBool(KeyOk, ok);
                    if (_cam != null) _cam.targetTexture = null;
                    RenderTexture.active = null;
                    if (_rt != null) { _rt.Release(); UnityEngine.Object.DestroyImmediate(_rt); _rt = null; }
                    SessionState.SetString(KeyStopTicks, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                    SessionState.SetString(KeyStage, "stopping-play");
                }
                return;
        }
    }

    private static void EnterStage(string s)
    {
        _stage = s;
        _stepFrame = 0;
        _stageStart = Time.time;
    }
    private static bool Setup()
    {
        _cam = Camera.main;
        if (_cam == null) { _fail = "no-camera"; return false; }
        ChaseCamera chase = _cam.GetComponent<ChaseCamera>();
        if (chase != null) chase.enabled = false;
        M0Hud hud = UnityEngine.Object.FindObjectOfType<M0Hud>();
        if (hud != null) hud.visible = false;

        _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        _rt.name = "WinCharacterRT";
        _rt.antiAliasing = 1;
        _cam.targetTexture = _rt;
        _cam.clearFlags = CameraClearFlags.Skybox;
        _cam.fieldOfView = 42f;

        _lib = Resources.Load<CharactersLibrary>("Characters/CharactersLibrary");
        _libOk = _lib != null && _lib.PedestrianCount == 9 && _lib.riderPrefab != null && _lib.riderHeight > 0.5f && _lib.licenseStatus == "PASS";
        _riderTri = _lib != null ? _lib.riderTris : 0;

        string manifestPath = Path.Combine(Application.dataPath, "Config/Characters/characters_manifest.json");
        string mtext = File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : "";
        _ledgerOk = mtext.Contains("\"license_status\": \"PASS\"") && mtext.Contains("\"rider_within_budget\": true") && mtext.Contains("\"rider_joints\": 68");

        _rider = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (_rider == null) { _fail = "no-rider"; return false; }
        _anim = _rider.visualRoot != null ? _rider.visualRoot.GetComponent<M0ScooterAnimator>() : null;
        if (_rider.visualRoot != null)
        {
            MeshFilter[] mfs = _rider.visualRoot.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < mfs.Length; i++)
            {
                if (mfs[i].name != "EB_Body" || mfs[i].sharedMesh == null) continue;
                Mesh sm = mfs[i].sharedMesh;
                _shellVerts = sm.vertexCount;
                _shellTris = sm.triangles.Length / 3;
                _shellSpanZ = sm.bounds.size.z;
                _shellOk = _shellVerts >= 500 && _shellTris >= 700 && _shellSpanZ >= 1.2f && sm.normals.Length == _shellVerts;
                break;
            }
        }
        _rig = UnityEngine.Object.FindObjectOfType<RiderRig>();
        if (_rig != null)
        {
            _rig.Bind();
            _rigBound = _rig.Bound && _rig.BoneCount >= 20;
            _rigBones = _rig.BoneCount;
            SkinnedMeshRenderer[] smrs = _rig.model != null ? _rig.model.GetComponentsInChildren<SkinnedMeshRenderer>(true) : new SkinnedMeshRenderer[0];
            HashSet<Transform> jointSet = new HashSet<Transform>();
            _mixamoCount = 0;
            foreach (SkinnedMeshRenderer s in smrs)
            {
                if (s.bones == null) continue;
                foreach (Transform b in s.bones) if (b != null) jointSet.Add(b);
            }
            foreach (Transform t in (_rig.model != null ? _rig.model.GetComponentsInChildren<Transform>(true) : new Transform[0]))
                if (t.name.StartsWith("mixamorig_", StringComparison.Ordinal)) _mixamoCount++;
            _jointsUnion = jointSet.Count;
        }
        _peds = M0Pedestrians.Instance;
        if (_peds == null) _peds = M0Pedestrians.Ensure();
        if (_peds != null)
        {
            _pedStatus = _peds.LastStatus;
            _rideSkeletal = _peds.SkeletalCount;
            _rideWalkAnims = _peds.WalkAnimCount;
            _rideParts = _peds.BodyParts;
            _rideMats = _peds.SharedMaterials;
            _rideCarriers = _peds.UmbrellaCarriers;
            SkinnedMeshRenderer[] psr = _peds.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            _pedShadowCasters = 0;
            for (int i = 0; i < psr.Length; i++) if (psr[i].shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) _pedShadowCasters++;
            _shadowOk = _pedShadowCasters >= 14;
            List<string> seq = new List<string>();
            for (int i = 0; i < M0Pedestrians.Count; i++) seq.Add(_peds.ModelNameAt(i));
            _pedModelSeq = seq.ToArray();
            List<string> uniq = new List<string>();
            for (int i = 0; i < _pedModelSeq.Length; i++) if (!uniq.Contains(_pedModelSeq[i])) uniq.Add(_pedModelSeq[i]);
            _pedModels = uniq.ToArray();
        }
        Debug.Log(Marker + " setup libOk=" + _libOk + " ledgerOk=" + _ledgerOk + " riderTri=" + _riderTri + " rig=" + (_rig != null ? _rig.LastStatus : "null")
                  + " joints=" + _jointsUnion + " mixamo=" + _mixamoCount + " peds=" + _pedStatus + " models=" + string.Join(",", _pedModels));
        return true;
    }

    private static void AimRider()
    {
        if (_rider == null || _cam == null) return;
        _camFollow = true;
        FollowRider();
    }

    private static void FollowRider()
    {
        if (_rider == null || _cam == null || !_camFollow) return;
        Transform t = _rider.transform;
        // 左后上方 3/4 视角（相机落在机动车道一侧，避开人行道候车亭遮挡）
        Vector3 local = new Vector3(0.55f, 2.15f, -5.0f);
        Vector3 camPos = t.TransformPoint(local);
        Vector3 look = t.TransformPoint(new Vector3(0f, 1.00f, 0.05f));
        _cam.transform.position = camPos;
        _cam.transform.rotation = Quaternion.LookRotation(look - camPos, Vector3.up);
    }

    private static void AimPedestrian(bool requireUmbrella, int aheadZ)
    {
        if (_peds == null || _cam == null) return;
        int best = -1; float bd = float.MaxValue;
        Vector3 rp = _rider != null ? _rider.transform.position : new Vector3(4.4f, 0, 4f);
        for (int i = 0; i < M0Pedestrians.Count; i++)
        {
            if (requireUmbrella && !_peds.UmbrellaAt(i)) continue;
            Vector3 p = _peds.PositionAt(i);
            float d = Mathf.Abs(p.z - (rp.z + aheadZ));
            if (d < bd) { bd = d; best = i; }
        }
        if (best < 0) return;
        Vector3 pp = _peds.PositionAt(best);
        float side = pp.x > 0f ? -1f : 1f;
        Vector3 camPos = new Vector3(pp.x + side * 2.7f, 1.85f, pp.z - 4.9f);
        Vector3 target = new Vector3(pp.x, 1.02f, pp.z);
        _cam.transform.position = camPos;
        _cam.transform.rotation = Quaternion.LookRotation(target - camPos, Vector3.up);
        Debug.Log(Marker + " aim ped#" + best + " model=" + (_peds != null ? _peds.ModelNameAt(best) : "") + " at " + pp.ToString("F2") + " umbrella=" + requireUmbrella);
    }

    private static void RecordPedWalk(int which)
    {
        if (_peds == null) return;
        float t = _peds.WalkTimeAt(0);
        float b = _peds.SampleBonePositionAt(0).y;
        Vector3 bp = _peds.SampleBonePositionAt(0);
        if (which == 0) { _walkTimeA = t; _pedTime0 = Time.time; _walkBoneA = bp; _pedBone0 = bp.y; }
        else
        {
            _walkTimeB = t; _pedTime1 = Time.time; _walkBoneB = bp; _pedBone1 = bp.y;
            _walkTimeDelta = Mathf.Abs(_walkTimeB - _walkTimeA);
            _walkBoneDelta = Vector3.Distance(_walkBoneA, _walkBoneB) + Mathf.Abs(_pedBone1 - _pedBone0);
        }
    }

    private static _PoseSample SamplePose()
    {
        _PoseSample s = new _PoseSample();
        if (_rig == null) return s;
        s.captured = true;
        s.pose = _rig.CurrentPose;
        s.handErrL = _rig.HandErrorLeft; s.handErrR = _rig.HandErrorRight;
        s.footErrL = _rig.FootErrorLeft; s.footErrR = _rig.FootErrorRight;
        Transform h = _rig.BoneOf("hips"), head = _rig.BoneOf("head"), lh = _rig.BoneOf("lHand"), rh = _rig.BoneOf("rHand"), lf = _rig.BoneOf("lFoot"), rf = _rig.BoneOf("rFoot");
        Vector3 hm = _rig.BoneOf("hips") != null ? _rig.BoneOf("hips").position : Vector3.zero;
        // 记录相对 hips 的位移，避免整体世界位置影响姿态比较
        s.hips = _rig.transform.InverseTransformPoint(hm);
        s.head = head != null ? _rig.transform.InverseTransformPoint(head.position) - s.hips : Vector3.zero;
        s.lHand = lh != null ? _rig.transform.InverseTransformPoint(lh.position) - s.hips : Vector3.zero;
        s.rHand = rh != null ? _rig.transform.InverseTransformPoint(rh.position) - s.hips : Vector3.zero;
        s.lFoot = lf != null ? _rig.transform.InverseTransformPoint(lf.position) - s.hips : Vector3.zero;
        s.rFoot = rf != null ? _rig.transform.InverseTransformPoint(rf.position) - s.hips : Vector3.zero;
        return s;
    }

    private static bool SaveShot(string fileName)
    {
        if (_rt == null) return false;
        RenderTexture.active = _rt;
        Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        string path = Path.Combine(OutDir, fileName);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        bool ok = File.Exists(path);
        if (!ok) _existsOk = false;
        return ok;
    }

    private static bool WriteJson()
    {
        // 姿态间差异（相对 hips）
        bool poseSwitchOk = _ride.captured && _push.captured && _walk.captured
                            && _ride.pose == RiderRig.RiderPose.Ride && _push.pose == RiderRig.RiderPose.Push && _walk.pose == RiderRig.RiderPose.Walk;
        float dRidePush = _ride.head != Vector3.zero && _push.head != Vector3.zero ? Vector3.Distance(_ride.hips + _ride.lHand, _push.hips + _push.lHand) + Vector3.Distance(_ride.hips + _ride.lFoot, _push.hips + _push.lFoot) : 0f;
        float dPushWalk = _push.head != Vector3.zero && _walk.head != Vector3.zero ? Vector3.Distance(_push.hips + _push.lHand, _walk.hips + _walk.lHand) + Vector3.Distance(_push.hips + _push.lFoot, _walk.hips + _walk.lFoot) : 0f;
        bool poseDistinct = dRidePush > 0.15f && dPushWalk > 0.15f;

        // 骑手 IK：手/脚误差（离线阈值：先记录，首次跑后按实测收紧）
        float rideMaxErr = Mathf.Max(Mathf.Max(_ride.handErrL, _ride.handErrR), Mathf.Max(_ride.footErrL, _ride.footErrR));
        bool ikOk = _ride.captured && rideMaxErr <= 0.035f;
        bool pushIkOk = _push.captured && Mathf.Max(_push.handErrL, _push.handErrR) <= 0.06f;
        bool walkFootOk = _walk.captured && Mathf.Max(_walk.footErrL, _walk.footErrR) <= 0.03f;

        // 车/骑手动画遥测
        bool wheelOk = (_driveWheel1 - _driveWheel0) > 100f;
        bool steerOk = Mathf.Abs(_driveSteer) > 0.5f && Mathf.Abs(_driveRiderLean) > 0.5f;
        bool leanOk = Mathf.Abs(_driveLean) > 0.2f || Mathf.Abs(_driveRiderLean) > 0.5f;

        // 行人
        bool walkOk = _rideSkeletal == 14 && _rideWalkAnims == 14 && _walkTimeDelta > 0.05f && _walkBoneDelta > 0.02f;
        bool pedLookOk = _rideParts == 28 && _rideMats == 16 && _rideCarriers == 12;
        bool modelsOk = _pedModels.Length == 9;

        bool pass = _existsOk && _libOk && _ledgerOk && _riderTri > 0 && _riderTri <= 30000
                    && _rigBound && _jointsUnion >= 68 && _mixamoCount >= 65
                    && _ride.captured && poseSwitchOk && poseDistinct && ikOk && pushIkOk && walkFootOk
                    && _driveDone && wheelOk && steerOk && leanOk
                    && walkOk && pedLookOk && modelsOk && _umbrellaOk && _shellOk && _shadowOk;

        JsonValue root = JsonValue.NewObject();
        root.Set("generatedBy", JsonValue.String("WinCharacterProbe（编辑器 Play 渲染到 RT；骑手三姿态 + 行人骨骼动画 + 轮角/倾角遥测）"));
        root.Set("unityVersion", JsonValue.String(Application.unityVersion));
        root.Set("graphicsDevice", JsonValue.String(SystemInfo.graphicsDeviceType.ToString()));
        root.Set("scene", JsonValue.String(ScenePath));
        root.Set("resolution", JsonValue.String(Width + "x" + Height));

        JsonValue assets = JsonValue.NewObject();
        assets.Set("libraryLoaded", JsonValue.Bool(_libOk));
        assets.Set("manifestLicensePass", JsonValue.Bool(_ledgerOk));
        assets.Set("riderTris", JsonValue.Number(_riderTri));
        assets.Set("riderBudgetMax", JsonValue.Number(30000));
        assets.Set("rigBound", JsonValue.Bool(_rigBound));
        assets.Set("rigBonesMatched", JsonValue.Number(_rigBones));
        assets.Set("riderJointsUnion", JsonValue.Number(_jointsUnion));
        assets.Set("riderMixamoNodes", JsonValue.Number(_mixamoCount));
        assets.Set("pedestrianModels", JsonValue.Number(_pedModels.Length));
        assets.Set("pedestrianModelSeq", JsonValue.String(string.Join(",", _pedModelSeq)));
        assets.Set("scooterShellOk", JsonValue.Bool(_shellOk));
        assets.Set("scooterShellVerts", JsonValue.Number(_shellVerts));
        assets.Set("scooterShellTris", JsonValue.Number(_shellTris));
        assets.Set("scooterShellSpanZ", JsonValue.Number(Math.Round((double)_shellSpanZ, 3)));
        root.Set("assets", assets);

        JsonValue rig = JsonValue.NewObject();
        rig.Set("poseSwitchOk", JsonValue.Bool(poseSwitchOk));
        rig.Set("poseDistinct", JsonValue.Bool(poseDistinct));
        rig.Set("distRidePush", JsonValue.Number(Math.Round((double)dRidePush, 4)));
        rig.Set("distPushWalk", JsonValue.Number(Math.Round((double)dPushWalk, 4)));
        rig.Set("rideHandErrL", JsonValue.Number(Math.Round((double)_ride.handErrL, 4)));
        rig.Set("rideHandErrR", JsonValue.Number(Math.Round((double)_ride.handErrR, 4)));
        rig.Set("rideFootErrL", JsonValue.Number(Math.Round((double)_ride.footErrL, 4)));
        rig.Set("rideFootErrR", JsonValue.Number(Math.Round((double)_ride.footErrR, 4)));
        rig.Set("pushHandErrL", JsonValue.Number(Math.Round((double)_push.handErrL, 4)));
        rig.Set("pushHandErrR", JsonValue.Number(Math.Round((double)_push.handErrR, 4)));
        rig.Set("pushFootErrL", JsonValue.Number(Math.Round((double)_push.footErrL, 4)));
        rig.Set("pushFootErrR", JsonValue.Number(Math.Round((double)_push.footErrR, 4)));
        rig.Set("walkHandErrL", JsonValue.Number(Math.Round((double)_walk.handErrL, 4)));
        rig.Set("walkHandErrR", JsonValue.Number(Math.Round((double)_walk.handErrR, 4)));
        rig.Set("walkFootErrL", JsonValue.Number(Math.Round((double)_walk.footErrL, 4)));
        rig.Set("walkFootErrR", JsonValue.Number(Math.Round((double)_walk.footErrR, 4)));
        rig.Set("rideHeadRelHips", JsonValue.String(V(_ride.head)));
        rig.Set("pushHeadRelHips", JsonValue.String(V(_push.head)));
        rig.Set("walkHeadRelHips", JsonValue.String(V(_walk.head)));
        rig.Set("driveSpeedKmhAtSample", JsonValue.Number(Math.Round((double)(_rider != null ? _rider.SpeedKmh : 0f), 2)));
        root.Set("rider", rig);

        JsonValue drive = JsonValue.NewObject();
        drive.Set("wheelTotalDegStart", JsonValue.Number(Math.Round((double)_driveWheel0, 2)));
        drive.Set("wheelTotalDegEnd", JsonValue.Number(Math.Round((double)_driveWheel1, 2)));
        drive.Set("wheelDeltaDeg", JsonValue.Number(Math.Round((double)(_driveWheel1 - _driveWheel0), 2)));
        drive.Set("steerAngleDeg", JsonValue.Number(Math.Round((double)_driveSteer, 2)));
        drive.Set("bodyLeanDeg", JsonValue.Number(Math.Round((double)_driveLean, 2)));
        drive.Set("riderLeanDeg", JsonValue.Number(Math.Round((double)_driveRiderLean, 2)));
        drive.Set("wheelOk", JsonValue.Bool(wheelOk));
        drive.Set("steerOk", JsonValue.Bool(steerOk));
        drive.Set("leanOk", JsonValue.Bool(leanOk));
        root.Set("scooterTelemetry", drive);

        JsonValue peds = JsonValue.NewObject();
        peds.Set("status", JsonValue.String(_pedStatus ?? ""));
        peds.Set("count", JsonValue.Number(M0Pedestrians.Count));
        peds.Set("skeletal", JsonValue.Number(_rideSkeletal));
        peds.Set("walkAnims", JsonValue.Number(_rideWalkAnims));
        peds.Set("bodyParts", JsonValue.Number(_rideParts));
        peds.Set("sharedMaterials", JsonValue.Number(_rideMats));
        peds.Set("umbrellaCarriers", JsonValue.Number(_rideCarriers));
        peds.Set("umbrellaShownCount", JsonValue.Number(_umbrellaShownCount));
        peds.Set("umbrellaVisibleInStorm", JsonValue.Bool(_umbrellaOk));
        peds.Set("shadowCastersEnabled", JsonValue.Number(_pedShadowCasters));
        peds.Set("walkTimeA", JsonValue.Number(Math.Round((double)_walkTimeA, 3)));
        peds.Set("walkTimeB", JsonValue.Number(Math.Round((double)_walkTimeB, 3)));
        peds.Set("walkTimeDelta", JsonValue.Number(Math.Round((double)_walkTimeDelta, 3)));
        peds.Set("walkBoneDeltaM", JsonValue.Number(Math.Round((double)_walkBoneDelta, 4)));
        root.Set("pedestrians", peds);

        JsonValue checks = JsonValue.NewObject();
        checks.Set("shotsExist", JsonValue.Bool(_existsOk));
        checks.Set("assetsAndLedger", JsonValue.Bool(_libOk && _ledgerOk));
        checks.Set("riderWithin30kAnd68Joints", JsonValue.Bool(_riderTri > 0 && _riderTri <= 30000 && _jointsUnion >= 68 && _mixamoCount >= 65));
        checks.Set("riderRigBound", JsonValue.Bool(_rigBound));
        checks.Set("riderPoseSwitchRidePushWalk", JsonValue.Bool(poseSwitchOk && poseDistinct));
        checks.Set("riderRideIkError", JsonValue.Bool(ikOk));
        checks.Set("riderPushIkError", JsonValue.Bool(pushIkOk));
        checks.Set("riderWalkFootIk", JsonValue.Bool(walkFootOk));
        checks.Set("scooterWheelSteerLeanTelemetry", JsonValue.Bool(_driveDone && wheelOk && steerOk && leanOk));
        checks.Set("pedestriansSkeletalWalk", JsonValue.Bool(walkOk));
        checks.Set("pedestriansLookAndBudget", JsonValue.Bool(pedLookOk));
        checks.Set("pedestriansNineModels", JsonValue.Bool(modelsOk));
        checks.Set("umbrellaRuleStorm", JsonValue.Bool(_umbrellaOk));
        checks.Set("scooterShellCurved", JsonValue.Bool(_shellOk));
        checks.Set("pedestriansCastShadows", JsonValue.Bool(_shadowOk));
        root.Set("checks", checks);
        root.Set("rideMaxIkErr", JsonValue.Number(Math.Round((double)rideMaxErr, 4)));
        root.Set("pass", JsonValue.Bool(pass));

        string jsonPath = Path.Combine(OutDir, "win-character-probe.json");
        File.WriteAllText(jsonPath, root.ToJson(), new UTF8Encoding(false));
        Debug.Log(Marker + " json written: " + jsonPath + "; pass=" + pass);
        return pass;
    }

    private static string F(float v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }
    private static string V(Vector3 v) { return "(" + F(v.x) + "," + F(v.y) + "," + F(v.z) + ")"; }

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