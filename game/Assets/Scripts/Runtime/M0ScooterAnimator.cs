// M0 高细节电鸡/骑手程序化骑行动画（不依赖 Animator Controller，Windows/WebGL 通用）：
//   - 车轮随车速真实滚动（V = ω·r）；
//   - 转向把随转向输入/车身倾斜摆动，前轮与前叉一起转；
//   - 车身/骑手随加减速俯仰、随路面微颠；AI 车过弯时整车向弯内压；
//   - 骑手头部随速度/转向做细微的观察动作（低速张望、高速目视前方）。
// 由 EbikeDetailPipeline 装配 prefab 时写入骨骼引用，M0SceneBuilder 实例化后写入 rider/cruiser。
using UnityEngine;

public class M0ScooterAnimator : MonoBehaviour
{
    public RiderController rider;
    public AICruiser cruiser;

    public Transform bodyBone;
    public Transform steerBone;
    public Transform wheelFront;
    public Transform wheelRear;
    public Transform riderBone;
    public Transform headBone;

    private bool _bound;
    private bool _isPlayer;
    private float _phase;
    private float _wheelRadius = 0.238f;
    private float _spinDeg;
    private float _spinTotalDeg;
    private float _wheelTravelM;
    private float _steerDeg;
    private float _bodyBob;
    private float _headYaw;
    private float _prevSpeedMs;
    private float _pitch;
    private float _lean;
    private float _prevYaw;
    private Vector3 _bodyBasePos;
    private Quaternion _bodyBaseRot = Quaternion.identity;
    private Quaternion _steerBaseRot = Quaternion.identity;
    private Quaternion _wheelFBaseRot = Quaternion.identity;
    private Quaternion _wheelRBaseRot = Quaternion.identity;
    private Quaternion _headBaseRot = Quaternion.identity;
    private bool _logged;

    public bool Bound { get { return _bound; } }
    public float WheelAngleDeg { get { return _spinDeg; } }
    public float WheelAngleTotalDeg { get { return _spinTotalDeg; } }
    public float WheelTravelM { get { return _wheelTravelM; } }
    public float SteerAngleDeg { get { return _steerDeg; } }
    public float BodyBobM { get { return _bodyBob; } }
    public float HeadYawDeg { get { return _headYaw; } }
    public float LeanDeg { get { return _lean; } }
    public float PitchDeg { get { return _pitch; } }

    public void Bind(RiderController r = null, AICruiser c = null)
    {
        if (r != null) rider = r;
        if (c != null) cruiser = c;
        _isPlayer = rider != null;
        if (bodyBone == null) bodyBone = FindDeep(transform, "Bone_Body");
        if (steerBone == null) steerBone = FindDeep(transform, "Bone_Steer");
        if (wheelFront == null) wheelFront = FindDeep(transform, "Bone_Wheel_F");
        if (wheelRear == null) wheelRear = FindDeep(transform, "Bone_Wheel_R");
        if (riderBone == null) riderBone = FindDeep(transform, "Bone_Rider");
        if (headBone == null) headBone = FindDeep(transform, "Bone_Head");
        // 2026-12-17：原来用 GetInstanceID() 做相位，每次重建场景/编辑器会话实例 ID 都会变，
        // 同一场景两次探针的头部相位、颠簸相位不一致（验收不稳定）。改为按根节点名做稳定哈希。
        string phaseName = transform.parent != null ? transform.parent.name : transform.name;
        int stableHash = 17;
        for (int ci = 0; ci < phaseName.Length; ci++) stableHash = unchecked(stableHash * 31 + phaseName[ci]);
        _phase = (Mathf.Abs(stableHash) & 1023) * 0.137f;
        if (bodyBone != null)
        {
            _bodyBasePos = bodyBone.localPosition;
            _bodyBaseRot = bodyBone.localRotation;
        }
        if (steerBone != null) _steerBaseRot = steerBone.localRotation;
        if (wheelFront != null) _wheelFBaseRot = wheelFront.localRotation;
        if (wheelRear != null) _wheelRBaseRot = wheelRear.localRotation;
        if (headBone != null) _headBaseRot = headBone.localRotation;
        _prevYaw = transform.eulerAngles.y;
        _bound = bodyBone != null && steerBone != null && wheelFront != null && wheelRear != null;
        if (_bound && !_logged)
        {
            _logged = true;
            Debug.Log("[M0Art] 动画绑定 " + name + "：body=" + (bodyBone != null) + " steer=" + (steerBone != null)
                      + " wheelF=" + (wheelFront != null) + " wheelR=" + (wheelRear != null)
                      + " rider=" + (riderBone != null) + " head=" + (headBone != null)
                      + " 来源=" + (_isPlayer ? "玩家" : (cruiser != null ? "AI" : "静态")));
        }
    }

    private void Awake()
    {
        if (!_bound) Bind();
    }

    private void Update()
    {
        if (!_bound) return;
        float dt = Time.deltaTime;
        if (dt <= 0.0001f) return;

        float speedKmh = 0f;
        if (rider != null) speedKmh = Mathf.Max(0f, rider.SpeedKmh);
        else if (cruiser != null) speedKmh = Mathf.Max(0f, cruiser.SpeedKmh);

        float speedMs = speedKmh / 3.6f;
        float speedFactor = Mathf.Clamp01(speedKmh / 25f);
        float accel = (speedMs - _prevSpeedMs) / dt;
        _prevSpeedMs = speedMs;

        // 转向与车身姿态
        float targetSteer = 0f;
        float yawRate = 0f;
        if (cruiser != null && !_isPlayer)
        {
            float yaw = transform.eulerAngles.y;
            yawRate = Mathf.DeltaAngle(_prevYaw, yaw) / dt;
            _prevYaw = yaw;
            targetSteer = Mathf.Clamp(yawRate * 0.42f, -14f, 14f);
        }
        if (rider != null && _isPlayer)
        {
#if UNITY_2022_3_OR_NEWER
            targetSteer = Mathf.Clamp(rider.LeanAngleDeg * 0.55f, -12f, 12f);
#else
            targetSteer = Mathf.Clamp(rider.LeanAngleDeg * 0.55f, -12f, 12f);
#endif
        }
        _steerDeg = Mathf.Lerp(_steerDeg, targetSteer, 1f - Mathf.Exp(-10f * dt));
        steerBone.localRotation = _steerBaseRot * Quaternion.Euler(0f, _steerDeg, 0f);

        // 车轮滚动：角速度 = 车速 / 轮半径
        float omegaDeg = (speedMs / _wheelRadius) * Mathf.Rad2Deg;
        _spinTotalDeg += omegaDeg * dt;
        _wheelTravelM += speedMs * dt;
        _spinDeg = Mathf.Repeat(_spinTotalDeg, 360f);
        wheelFront.localRotation = _wheelFBaseRot * Quaternion.Euler(_spinDeg, 0f, 0f);
        wheelRear.localRotation = _wheelRBaseRot * Quaternion.Euler(_spinDeg, 0f, 0f);

        // 车身俯仰与微颠：加速微微抬头、刹车点头
        float targetPitch = Mathf.Clamp(-accel * 0.55f, -2.0f, 2.0f);
        _pitch = Mathf.Lerp(_pitch, targetPitch, 1f - Mathf.Exp(-8f * dt));
        float targetBob = speedKmh > 0.3f
            ? (Mathf.Sin(Time.time * (4.5f + speedFactor * 7f) + _phase) * 0.0022f
               + Mathf.Sin(Time.time * (11f + speedFactor * 12f) + _phase * 1.7f) * 0.0011f) * speedFactor
            : Mathf.Sin(Time.time * 1.4f + _phase) * 0.0012f;
        _bodyBob = Mathf.Lerp(_bodyBob, targetBob, 1f - Mathf.Exp(-12f * dt));

        float targetLean = 0f;
        if (!_isPlayer)
        {
            // AI 过弯压弯：横摆角速度 + 一点前轮转角
            targetLean = Mathf.Clamp(yawRate * 0.58f + _steerDeg * 0.25f, -7f, 7f);
        }
        _lean = Mathf.Lerp(_lean, targetLean, 1f - Mathf.Exp(-6f * dt));
        bodyBone.localPosition = _bodyBasePos + new Vector3(0f, _bodyBob, 0f);
        bodyBone.localRotation = _bodyBaseRot * Quaternion.Euler(_pitch, 0f, _lean);

        // 骑手/头部次级动作
        if (riderBone != null)
        {
            float idle = Mathf.Sin(Time.time * 1.8f + _phase * 0.7f) * 0.6f * (1f - speedFactor);
            riderBone.localRotation = Quaternion.Euler(idle * 0.4f, 0f, Mathf.Sin(Time.time * 1.1f + _phase) * 0.5f * (1f - speedFactor));
        }
        if (headBone != null)
        {
            float idleLook = Mathf.Sin(Time.time * 0.55f + _phase) * 8f * (1f - speedFactor * 0.82f);
            float targetYaw = idleLook - _steerDeg * 0.45f;
            // 行驶中头部随路面轻微稳定摆动
            targetYaw += Mathf.Sin(Time.time * 6.5f + _phase) * 0.4f * speedFactor;
            _headYaw = Mathf.Lerp(_headYaw, targetYaw, 1f - Mathf.Exp(-5f * dt));
            float nod = Mathf.Sin(Time.time * 0.8f + _phase) * 1.8f * (1f - speedFactor) - _pitch * 0.35f;
            headBone.localRotation = _headBaseRot * Quaternion.Euler(nod, _headYaw, 0f);
        }
    }

    public static Transform FindDeep(Transform root, string name)
    {
        if (root == null) return null;
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform t = FindDeep(root.GetChild(i), name);
            if (t != null) return t;
        }
        return null;
    }
}