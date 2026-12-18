using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SZDQ.Characters
{
    /// <summary>
    /// P6 高模骑手（Antony，Mixamo 68 关节）程序化姿态（Windows 移植自 web/play/src/characters.js）：
    ///   - 三姿态：Ride 骑行（双手握把 + 双脚踩踏板 IK + 躯干前倾 + 随速度/转向/倾角微动）；
    ///              Push 推行（S4 步行街 pushMode，骑手下车站到车侧后方、上身前倾推把、双腿交替迈步）；
    ///              Walk 步行（预留/探针：直立摆臂迈步）；
    ///   - 双骨解析 IK：上臂/大腿指向解析肘/膝点 → 前臂/小腿指向目标，目标定义在 holder 本地空间（归一化身高 1.78 m，脚底 y=0，面向 +Z）；
    ///   - 探针可读 CurrentPose / HandErrorM / FootErrorM / BoneOf(key)。挂在 RiderHolder 上，holder 子级是归一化后的 Antony prefab 实例。
    /// </summary>
    [DefaultExecutionOrder(210)]
    public sealed class RiderRig : MonoBehaviour
    {
        public enum RiderPose { Ride = 0, Push = 1, Walk = 2 }

        public Transform model;
        public Transform riderBone;
        public Transform bodyBone;
        public Vector3 rideHolderLocalPos = new Vector3(0f, -0.91f, -0.02f);
        public Vector3 pushHolderLocalPos = new Vector3(-0.24f, -0.94f, 0.23f);
        public Vector3 walkHolderLocalPos = new Vector3(-0.62f, -0.94f, 0.03f);

        public bool Bound { get { return _bound; } }
        public int BoneCount { get { return _matched; } }
        public int ExpectedBones { get { return 20; } }
        public RiderPose CurrentPose { get { return _pose; } }
        public string LastStatus { get { return _status; } }
        public float HandErrorLeft { get { return _handErrL; } }
        public float HandErrorRight { get { return _handErrR; } }
        public float FootErrorLeft { get { return _footErrL; } }
        public float FootErrorRight { get { return _footErrR; } }

        private static readonly string[] Keys =
        {
            "hips", "spine", "spine1", "spine2", "neck", "head", "lShoulder", "lArm", "lForeArm", "lHand",
            "rShoulder", "rArm", "rForeArm", "rHand", "lUpLeg", "lLeg", "lFoot", "rUpLeg", "rLeg", "rFoot"
        };
        private static readonly Dictionary<string, string> BoneNameMap = new Dictionary<string, string>
        {
            { "Hips", "hips" }, { "Spine", "spine" }, { "Spine1", "spine1" }, { "Spine2", "spine2" },
            { "Neck", "neck" }, { "Head", "head" },
            { "LeftShoulder", "lShoulder" }, { "LeftArm", "lArm" }, { "LeftForeArm", "lForeArm" }, { "LeftHand", "lHand" },
            { "RightShoulder", "rShoulder" }, { "RightArm", "rArm" }, { "RightForeArm", "rForeArm" }, { "RightHand", "rHand" },
            { "LeftUpLeg", "lUpLeg" }, { "LeftLeg", "lLeg" }, { "LeftFoot", "lFoot" },
            { "RightUpLeg", "rUpLeg" }, { "RightLeg", "rLeg" }, { "RightFoot", "rFoot" }
        };

        private readonly Dictionary<string, Transform> _bones = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Quaternion> _baseRot = new Dictionary<string, Quaternion>();
        private readonly Dictionary<string, Vector3> _basePos = new Dictionary<string, Vector3>();
        private RiderController _rider;
        private bool _bound;
        private int _matched;
        private RiderPose _pose = RiderPose.Ride;
        private RiderPose? _overridePose;
        private Vector3 _modelBasePos;
        private float _t;
        private float _walkPhase;
        private float _handErrL, _handErrR, _footErrL, _footErrR;
        private string _status = "not-bound";
        private bool _logged;
        private bool _lookLogged;

        public void ResetToBasePose()
        {
            if (!_bound && !Bind()) return;
            for (int i = 0; i < Keys.Length; i++)
            {
                Transform t;
                if (!_bones.TryGetValue(Keys[i], out t)) continue;
                t.localRotation = _baseRot[Keys[i]];
                t.localPosition = _basePos[Keys[i]];
            }
            if (model != null) model.localPosition = _modelBasePos;
        }

        public void SetPoseOverride(RiderPose pose) { _overridePose = pose; }
        public void ClearPoseOverride() { _overridePose = null; }
        public Transform BoneOf(string key) { Transform t; return _bones.TryGetValue(key, out t) ? t : null; }

        private void Awake() { Bind(); }

        private void Start() { Bind(); }

        public bool Bind()
        {
            if (_bound) return true;
            if (riderBone == null) riderBone = transform.parent;
            if (model == null) model = transform.childCount > 0 ? transform.GetChild(0) : null;
            _rider = GetComponentInParent<RiderController>();
            _bones.Clear(); _baseRot.Clear(); _basePos.Clear();
            if (model != null)
            {
                // glTFast 源材质 → URP/Lit 共享材质（运行时转换，9+5 个角色材质进静态缓存）
                System.Collections.Generic.List<Material> mats = CharacterLook.Apply(model.gameObject, true);
                if (!_lookLogged && mats.Count > 0)
                {
                    _lookLogged = true;
                    Debug.Log("[RiderRig] 骑手材质已转 URP/Lit：mats=" + mats.Count + " shader=" + mats[0].shader.name
                              + " tex0=" + (mats[0].mainTexture != null ? mats[0].mainTexture.name + " " + mats[0].mainTexture.width + "x" + mats[0].mainTexture.height : "null"));
                }
                _modelBasePos = model.localPosition;
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                {
                    string bn = BaseName(t.name);
                    string key;
                    if (BoneNameMap.TryGetValue(bn, out key) && !_bones.ContainsKey(key))
                    {
                        _bones[key] = t;
                        _baseRot[key] = t.localRotation;
                        _basePos[key] = t.localPosition;
                    }
                }
            }
            _matched = _bones.Count;
            _bound = _matched >= 16 && model != null;
            _status = string.Format(CultureInfo.InvariantCulture, "riderRig(bound={0}, bones={1}/{2}, model={3}, pose={4})",
                _bound, _matched, Keys.Length, model != null ? model.name : "null", _pose);
            if (!_bound) Debug.LogWarning("[RiderRig] " + _status);
            return _bound;
        }

        internal static string BaseName(string n)
        {
            const string prefix = "mixamorig_";
            if (n.StartsWith(prefix, System.StringComparison.Ordinal)) n = n.Substring(prefix.Length);
            int us = n.LastIndexOf('_');
            if (us > 0 && us < n.Length - 1)
            {
                bool allDigits = true;
                for (int i = us + 1; i < n.Length; i++) if (n[i] < '0' || n[i] > '9') { allDigits = false; break; }
                if (allDigits) n = n.Substring(0, us);
            }
            return n;
        }

        private void LateUpdate()
        {
            if (!_bound && !Bind()) return;
            RiderPose p = _overridePose ?? ((_rider != null && _rider.PushMode) ? RiderPose.Push : RiderPose.Ride);
            float dt = Mathf.Min(0.05f, Mathf.Max(0f, Time.deltaTime));
            _t += dt;
            _walkPhase += dt * (p == RiderPose.Ride ? 7.0f : 5.2f);
            ApplyPose(p, dt);
            if (p != _pose || !_logged)
            {
                _pose = p;
                if (!_logged)
                {
                    _logged = true;
                    _status = string.Format(CultureInfo.InvariantCulture, "riderRig(bound={0}, bones={1}/{2}, pose={3}, handErrL={4:F3}, handErrR={5:F3}, footErrL={6:F3}, footErrR={7:F3})",
                        _bound, _matched, Keys.Length, _pose, _handErrL, _handErrR, _footErrL, _footErrR);
                    Debug.Log("[RiderRig] " + _status);
                }
            }
        }

        private void ApplyPose(RiderPose pose, float dt)
        {
            // 1) 复位到基准姿态
            for (int i = 0; i < Keys.Length; i++)
            {
                Transform t;
                if (!_bones.TryGetValue(Keys[i], out t)) continue;
                t.localRotation = _baseRot[Keys[i]];
                t.localPosition = _basePos[Keys[i]];
            }

            // 2) holder / 模型根偏移
            Vector3 holderPos = pose == RiderPose.Ride ? rideHolderLocalPos : (pose == RiderPose.Push ? pushHolderLocalPos : walkHolderLocalPos);
            transform.localPosition = holderPos;
            Vector3 rootShift = pose == RiderPose.Ride ? new Vector3(0f, -0.07f, 0.10f)
                : (pose == RiderPose.Push ? new Vector3(0f, 0f, 0.04f) : new Vector3(0f, 0f, 0f));
            model.localPosition = _modelBasePos + rootShift;

            // 3) 姿态参数（转向/倾角/速度）
            float steer = 0f, lean = 0f, speedNorm = 0f;
            if (_rider != null)
            {
                steer = Mathf.Clamp(_rider.LeanAngleDeg / 18f, -1f, 1f);
                lean = steer;
                speedNorm = Mathf.Clamp01(_rider.SpeedKmh / 25f);
            }
            float bob = Mathf.Sin(_t * 5.2f) * 0.012f + Mathf.Sin(_t * 9.1f) * 0.006f * speedNorm;
            float sideL = SideSign("lArm");
            Transform hips;
            _bones.TryGetValue("hips", out hips);
            if (hips == null) return;

            // 4) 躯干局部旋转（欧拉 XYZ，单位度；与 web characters.js offsets 同口径，x 正 = 前倾）
            Vector3 pArmL, pArmR, pLegL, pLegR, poleArmL, poleArmR, poleLegL, poleLegR;
            float phase = _walkPhase;

            if (pose == RiderPose.Ride)
            {
                float deg = Mathf.Rad2Deg;
                SetTorso("hips", (0.14f + (steer * 0.05f)) * deg, 0f, 0f);
                SetTorso("spine", 0.16f * deg, 0f, 0f);
                SetTorso("spine1", (0.14f + bob * 0.6f) * deg, 0f, steer * 0.16f * deg);
                SetTorso("spine2", 0.10f * deg, steer * 0.10f * deg, -lean * 0.20f * deg);
                SetTorso("neck", -0.12f * deg, 0f, 0f);
                float headYaw = (Mathf.Sin(_t * 0.7f) * 0.13f + steer * 0.32f) * deg;
                float headNod = (-0.14f + Mathf.Sin(_t * 1.1f) * 0.03f) * deg;
                SetTorso("head", headNod, headYaw, 0f);

                float sway = steer * 0.05f;
                poleArmL = new Vector3(sideL * 0.9f, -0.5f, -0.55f);
                poleArmR = new Vector3(-sideL * 0.9f, -0.5f, -0.55f);
                poleLegL = new Vector3(sideL * 0.55f, 0.3f, 1.0f);
                poleLegR = new Vector3(-sideL * 0.55f, 0.3f, 1.0f);
                pArmL = new Vector3(sideL * 0.29f, 1.05f + bob * 0.3f, 0.55f + sway);
                pArmR = new Vector3(-sideL * 0.29f, 1.05f + bob * 0.3f, 0.55f + sway);
                pLegL = new Vector3(sideL * 0.21f, 0.44f, 0.17f);
                pLegR = new Vector3(-sideL * 0.21f, 0.44f, 0.17f);
            }
            else if (pose == RiderPose.Push)
            {
                float deg = Mathf.Rad2Deg;
                float stride = Mathf.Sin(phase);
                float liftL = Mathf.Max(0f, Mathf.Sin(phase + Mathf.PI * 0.5f)) * 0.07f;
                float liftR = Mathf.Max(0f, Mathf.Sin(phase + Mathf.PI * 1.5f)) * 0.07f;
                SetTorso("hips", 0.18f * deg, 0f, 0f);
                SetTorso("spine", 0.16f * deg, 0f, 0f);
                SetTorso("spine1", 0.16f * deg, 0f, 0f);
                SetTorso("spine2", 0.12f * deg, 0f, 0f);
                SetTorso("neck", -0.12f * deg, 0f, 0f);
                SetTorso("head", -0.16f * deg, Mathf.Sin(_t * 0.7f) * 6f, 0f);

                poleArmL = new Vector3(sideL * 0.8f, -0.55f, -0.45f);
                poleArmR = new Vector3(-sideL * 0.8f, -0.55f, -0.45f);
                poleLegL = new Vector3(sideL * 0.25f, 0.2f, 1.0f);
                poleLegR = new Vector3(-sideL * 0.25f, 0.2f, 1.0f);
                // 推把双手：车把在骑手身前（holder 本地 x 偏移 = -pushHolder.x + 车把握点 ±0.24）
                float cx = -pushHolderLocalPos.x;
                pArmL = new Vector3(cx + sideL * 0.24f, 1.045f, 0.37f);
                pArmR = new Vector3(cx - sideL * 0.24f, 1.045f, 0.37f);
                pLegL = new Vector3(sideL * 0.13f, 0.14f + liftL, 0.08f + stride * 0.12f);
                pLegR = new Vector3(-sideL * 0.13f, 0.14f + liftR, 0.08f - stride * 0.12f);
            }
            else
            {
                float deg = Mathf.Rad2Deg;
                float stride = Mathf.Sin(phase);
                float liftL = Mathf.Max(0f, Mathf.Sin(phase + Mathf.PI * 0.5f)) * 0.08f;
                float liftR = Mathf.Max(0f, Mathf.Sin(phase + Mathf.PI * 1.5f)) * 0.08f;
                SetTorso("hips", 0.02f * deg, 0f, 0f);
                SetTorso("spine", 0.02f * deg, 0f, 0f);
                SetTorso("spine1", 0.02f * deg, 0f, 0f);
                SetTorso("spine2", 0.02f * deg, 0f, 0f);
                SetTorso("neck", -0.02f * deg, 0f, 0f);
                SetTorso("head", 0f, Mathf.Sin(_t * 0.6f) * 7f, 0f);

                poleArmL = new Vector3(sideL * 0.4f, -0.3f, -1.0f);
                poleArmR = new Vector3(-sideL * 0.4f, -0.3f, -1.0f);
                poleLegL = new Vector3(sideL * 0.25f, 0.2f, 1.0f);
                poleLegR = new Vector3(-sideL * 0.25f, 0.2f, 1.0f);
                pArmL = new Vector3(sideL * 0.25f, 0.92f, 0.02f - stride * 0.16f);
                pArmR = new Vector3(-sideL * 0.25f, 0.92f, 0.02f + stride * 0.16f);
                pLegL = new Vector3(sideL * 0.12f, 0.14f + liftL, stride * 0.15f);
                pLegR = new Vector3(-sideL * 0.12f, 0.14f + liftR, -stride * 0.15f);
            }

            // 5) 双臂 / 双腿 IK（目标在 holder 本地空间）
            SolveIK("lArm", "lForeArm", "lHand", pArmL, poleArmL);
            SolveIK("rArm", "rForeArm", "rHand", pArmR, poleArmR);
            SolveIK("lUpLeg", "lLeg", "lFoot", pLegL, poleLegL);
            SolveIK("rUpLeg", "rLeg", "rFoot", pLegR, poleLegR);

            // 6) 误差遥测（holder 本地空间）
            _handErrL = ErrLocal("lHand", pArmL);
            _handErrR = ErrLocal("rHand", pArmR);
            _footErrL = ErrLocal("lFoot", pLegL);
            _footErrR = ErrLocal("rFoot", pLegR);
        }

        private void SetTorso(string key, float xDeg, float yDeg, float zDeg)
        {
            Transform t;
            if (!_bones.TryGetValue(key, out t)) return;
            t.localRotation = _baseRot[key] * Quaternion.Euler(xDeg, yDeg, zDeg);
        }

        private float SideSign(string armKey)
        {
            Transform arm = BoneOf(armKey), hips = BoneOf("hips");
            if (arm == null || hips == null) return -1f;
            Vector3 a = transform.InverseTransformPoint(arm.position);
            Vector3 h = transform.InverseTransformPoint(hips.position);
            return a.x >= h.x ? 1f : -1f;
        }

        private float ErrLocal(string endKey, Vector3 targetLocal)
        {
            Transform end = BoneOf(endKey);
            if (end == null) return 99f;
            return Vector3.Distance(transform.InverseTransformPoint(end.position), targetLocal);
        }

        private void SolveIK(string upperKey, string lowerKey, string endKey, Vector3 targetLocal, Vector3 poleLocal)
        {
            Transform upper = BoneOf(upperKey), lower = BoneOf(lowerKey), end = BoneOf(endKey);
            if (upper == null || lower == null || end == null) return;
            Vector3 S = upper.position;
            Vector3 E0 = lower.position;
            Vector3 W0 = end.position;
            float L1 = Vector3.Distance(S, E0);
            float L2 = Vector3.Distance(E0, W0);
            if (L1 < 1e-4f || L2 < 1e-4f) return;
            Vector3 T = transform.TransformPoint(targetLocal);
            Vector3 toT = T - S;
            float len = toT.magnitude;
            float dMax = L1 + L2 - 0.004f;
            float dMin = Mathf.Abs(L1 - L2) + 0.004f;
            float d = Mathf.Clamp(len, dMin, dMax);
            Vector3 dir = len > 1e-5f ? toT / len : Vector3.forward;
            float a = (L1 * L1 - L2 * L2 + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, L1 * L1 - a * a));
            Vector3 poleDir = transform.TransformDirection(poleLocal);
            Vector3 perp = poleDir - dir * Vector3.Dot(poleDir, dir);
            if (perp.sqrMagnitude < 1e-6f) perp = Vector3.down - dir * Vector3.Dot(Vector3.down, dir);
            perp.Normalize();
            Vector3 E = S + dir * a + perp * h;
            AimBone(upper, lower, E);
            Vector3 Tt = S + dir * d;
            AimBone(lower, end, Tt);
        }

        private void AimBone(Transform bone, Transform child, Vector3 targetWorld)
        {
            Vector3 S = bone.position;
            Vector3 C = child.position;
            Vector3 d = C - S;
            Vector3 D = targetWorld - S;
            if (d.sqrMagnitude < 1e-10f || D.sqrMagnitude < 1e-10f) return;
            Quaternion rot = Quaternion.FromToRotation(d.normalized, D.normalized);
            bone.rotation = rot * bone.rotation;
        }
    }
}