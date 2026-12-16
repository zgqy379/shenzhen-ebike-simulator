using UnityEngine;

/// <summary>
/// 主角电鸡的键鼠驾驶控制（M0 手感原型，需求 5.3；验收标准 2.5）。
///
/// 交付口径：加速、刹车、转向参数全部可在 Inspector 调，默认值直接对着验收表：
///   最高速度 25 km/h（硬门槛，任何情况下不许超）
///   0→20 km/h 4.5 s ±15%
///   20 km/h 干地刹车 3.2 m ±15%（暴雨 ×1.4、小雨 ×1.2）
///   最小转弯半径 1.8 m ±10%
///   车身最大倾角 18° ±2°
///
/// 工程取舍（M0 专用，写在这里避免后面有人以为这是最终方案）：
///   M0 用"速度直控 + 横向加速度上限"来标定手感，不用轮胎模型与力驱动。
///   理由是验收要求脚本输入可复现，力驱动受物理求解步长与材质摩擦影响，同一份参数在不同机器上
///   跑出的刹车距离会漂；M1 换成力驱动 + WheelCollider / 自定义轮胎模型时，这里的参数应当作为目标值。
///
/// 倾角只作用在 visualRoot 上，不改碰撞体，避免视觉倾斜把车"插进"地面或撞到不该撞的东西。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class RiderController : MonoBehaviour
{
    [Header("速度上限（验收 2.5 硬门槛）")]
    [Tooltip("任何情况下不得超过。默认 25，来自需求 5.3。")]
    public float maxSpeedKmh = 25f;

    [Header("加速（0→20 km/h 4.5 s ±15%）")]
    [Tooltip("从 0 加速到 20 km/h 的秒数。加速度由该值反推，改这个值等于改线性加速度。")]
    public float zeroTo20Seconds = 4.5f;

    [Header("制动（20 km/h 干地 3.2 m ±15%）")]
    [Tooltip("20 km/h 干地满刹车到停的距离，米。减速度由 v²/(2s) 反推。")]
    public float brakeDistance20DryM = 3.2f;

    [Tooltip("松油门后的自然减速，m/s²。电鸡滑行阻力小，默认 0.40。")]
    public float rollingResistance = 0.40f;

    [Header("湿滑（需求 4.3）")]
    [Tooltip("路面湿滑系数：1.0 干地，1.2 小雨，1.4 暴雨。制动距离与横向抓地同乘该值。")]
    [Range(1f, 2f)]
    public float wetnessFactor = 1f;

    [Header("转向")]
    [Tooltip("低速满舵的最小转弯半径，米（验收 2.5：1.8 ±10%）。")]
    public float minTurnRadiusM = 1.8f;

    [Tooltip("干地横向加速度上限，m/s²。3.2 时对应约 18° 倾角，和倾角上限自洽。")]
    public float lateralAccelLimitDry = 3.2f;

    [Tooltip("转向输入到实际转向的一阶响应时间，秒。给一点迟滞，手感才不像开挂。")]
    public float steerResponseSeconds = 0.18f;

    [Header("倾角（验收 2.5：最大 18° ±2°）")]
    public float maxLeanDeg = 18f;

    [Tooltip("倾角跟随的响应时间，秒。")]
    public float leanResponseSeconds = 0.25f;

    [Header("视觉")]
    [Tooltip("要倾斜的视觉根节点。留空则用第一个子物体。")]
    public Transform visualRoot;

    [Header("电量（M0 演示用，真实数值见需求 8.2 待定）")]
    [Tooltip("每公里掉多少百分比电量。默认 5，跑完 200m 约掉 1%，HUD 上能看到变化。")]
    public float batteryDrainPercentPerKm = 5f;

    [Tooltip("初始电量百分比。")]
    [Range(0f, 100f)]
    public float batteryPercent = 100f;

    [Header("路段边界（M0 场景由生成器注入；默认关闭，M1 路段按需开启）")]
    [Tooltip("打开后把车限制在 boundsMinXZ..boundsMaxXZ 内；碰到边界速度清零，避免开出 200m 路段进入虚空。")]
    public bool clampToBounds = false;

    [Tooltip("边界最小值：x = 左边界，y = 起点 z。")]
    public Vector2 boundsMinXZ = new Vector2(-8f, 0.4f);

    [Tooltip("边界最大值：x = 右边界，y = 终点 z。")]
    public Vector2 boundsMaxXZ = new Vector2(8f, 199.6f);

    [Header("自动化测试（验收 2.5 要求脚本输入，不靠人手）")]
    [Tooltip("打开后忽略键鼠，改用下面三个值驱动，便于批处理跑加速/刹车/转弯标定。")]
    public bool autoDrive = false;

    [Range(0f, 1f)]
    public float autoThrottle = 0f;

    [Range(0f, 1f)]
    public float autoBrake = 0f;

    [Range(-1f, 1f)]
    public float autoSteer = 0f;

    // ---------------- 运行时状态 ----------------

    private Rigidbody _rb;
    private float _speedMs;         // 沿车头方向的速度，m/s
    private float _steerSmooth;     // 平滑后的转向输入，-1..1
    private float _leanDeg;         // 当前倾角，度
    private float _throttle;        // 本帧油门，0..1
    private float _brake;           // 本帧刹车，0..1
    private float _driveLoad;       // 本帧驱动负载，给电机声用
    private bool _configured;
    private float _initialBatteryPercent;

    // ---------------- 对外只读状态（HUD、电机声、验收脚本都读这里） ----------------

    /// <summary>当前车速，km/h。恒不超过 maxSpeedKmh。</summary>
    public float SpeedKmh
    {
        get { return _speedMs * 3.6f; }
    }

    /// <summary>本帧驱动负载，0–1。油门给油门量，滑行与刹车给 0（电机声据此只改音色不改音高）。</summary>
    public float DriveLoad01
    {
        get { return _driveLoad; }
    }

    /// <summary>当前倾角，度，带符号：正为向右倾。</summary>
    public float LeanAngleDeg
    {
        get { return _leanDeg; }
    }

    /// <summary>本帧油门输入，0–1。</summary>
    public float Throttle01
    {
        get { return _throttle; }
    }

    /// <summary>本帧刹车输入，0–1。</summary>
    public float Brake01
    {
        get { return _brake; }
    }

    /// <summary>累计里程，米。验收测刹车距离时取它的差值。</summary>
    public float DistanceMeters { get; private set; }

    /// <summary>当前电量百分比。</summary>
    public float BatteryPercent
    {
        get { return batteryPercent; }
    }

    /// <summary>理论加速度，m/s²。由 zeroTo20Seconds 反推，供验收核对。</summary>
    public float AccelMps2
    {
        get { return (20f / 3.6f) / Mathf.Max(0.05f, zeroTo20Seconds); }
    }

    /// <summary>干地制动减速度，m/s²。由 brakeDistance20DryM 反推，供验收核对。</summary>
    public float BrakeDecelMps2Dry
    {
        get
        {
            float v = 20f / 3.6f;
            return (v * v) / (2f * Mathf.Max(0.05f, brakeDistance20DryM));
        }
    }

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        if (visualRoot == null && transform.childCount > 0) visualRoot = transform.GetChild(0);
        _initialBatteryPercent = batteryPercent;
        ConfigureBody();
    }

    /// <summary>
    /// 复位本轮里程与电量（M0 五分钟闭环「再来一次」用）。
    /// 只回卷统计量，位置与速度复位由 <see cref="Teleport"/> 负责。
    /// </summary>
    public void ResetTrip()
    {
        DistanceMeters = 0f;
        batteryPercent = _initialBatteryPercent;
    }

    private void ConfigureBody()
    {
        if (_rb == null || _configured) return;
        // 平面运动：不解重力、锁定 Y 位置与 X/Z 旋转，只让 Yaw 自由。
        _rb.useGravity = false;
        _rb.constraints = RigidbodyConstraints.FreezePositionY
                          | RigidbodyConstraints.FreezeRotationX
                          | RigidbodyConstraints.FreezeRotationZ;
        _rb.interpolation = RigidbodyInterpolation.Interpolate;
        _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        _rb.drag = 0f;
        _rb.angularDrag = 0f;
        _configured = true;
    }

    /// <summary>设置路面湿滑系数。1.0 干地、1.2 小雨、1.4 暴雨（需求 4.3）。</summary>
    public void SetWetness(float factor)
    {
        wetnessFactor = Mathf.Clamp(factor, 1f, 2f);
    }

    /// <summary>切换自动化测试驱动。验收脚本用它替代键鼠输入。</summary>
    public void SetAutoDrive(bool on, float throttle, float brake, float steer)
    {
        autoDrive = on;
        autoThrottle = Mathf.Clamp01(throttle);
        autoBrake = Mathf.Clamp01(brake);
        autoSteer = Mathf.Clamp(steer, -1f, 1f);
    }

    /// <summary>把车瞬移到指定位置并清零速度，供自动化用例复位。</summary>
    public void Teleport(Vector3 position, Quaternion rotation)
    {
        // 非 kinematic 刚体必须改 rb.position / rb.rotation；只改 transform 会被物理步拉回原位。
        if (_rb != null)
        {
            _rb.position = position;
            _rb.rotation = rotation;
            _rb.velocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
        }
        transform.SetPositionAndRotation(position, rotation);
        _speedMs = 0f;
        _steerSmooth = 0f;
        _leanDeg = 0f;
        if (visualRoot != null) visualRoot.localRotation = Quaternion.identity;
    }

    private void Update()
    {
        // 输入采集放 Update（键鼠每帧都会变），物理推进放 FixedUpdate。
        if (autoDrive)
        {
            _throttle = autoThrottle;
            _brake = autoBrake;
        }
        else
        {
            _throttle = M0Input.Throttle;
            _brake = M0Input.Brake;
        }

        float steerInput = autoDrive ? autoSteer : M0Input.Steer;

        // 转向一阶迟滞：目标值朝输入靠，响应时间越小越"贼"。
        float steerRate = Time.deltaTime / Mathf.Max(0.02f, steerResponseSeconds);
        _steerSmooth = Mathf.MoveTowards(_steerSmooth, steerInput, steerRate);

        // 电机声的负载：只在真正给油时为正，滑行与刹车都是 0（离线结论：滑行 L=0）。
        _driveLoad = Mathf.Clamp01(_throttle);
    }

    private void FixedUpdate()
    {
        ConfigureBody();
        float dt = Time.fixedDeltaTime;
        if (dt <= 0f) return;

        // ---- 路段边界：M0 道路只有 200m，越界就停在边界并把速度清零 ----
        // 放在纵向推进之前：本帧若已在边界外，先把位置拉回并把速度归零，避免速度继续把车推出路面。
        if (clampToBounds && _rb != null)
        {
            Vector3 p = _rb.position;
            float cx = Mathf.Clamp(p.x, boundsMinXZ.x, boundsMaxXZ.x);
            float cz = Mathf.Clamp(p.z, boundsMinXZ.y, boundsMaxXZ.y);
            if (cx != p.x || cz != p.z)
            {
                _rb.position = new Vector3(cx, p.y, cz);
                _speedMs = 0f;
            }
        }

        float vMax = maxSpeedKmh / 3.6f;

        // ---- 纵向：加速 / 制动 / 滑行 ----
        if (_brake > 0f)
        {
            // 湿滑让制动距离变长：减速度按 wetnessFactor 折算，干地基准由验收表反推。
            float decel = (BrakeDecelMps2Dry / Mathf.Max(1f, wetnessFactor)) * _brake;
            _speedMs = Mathf.MoveTowards(_speedMs, 0f, decel * dt);
        }
        else if (_throttle > 0f)
        {
            _speedMs += AccelMps2 * _throttle * dt;
        }
        else
        {
            _speedMs = Mathf.MoveTowards(_speedMs, 0f, rollingResistance * dt);
        }

        // 硬门槛：任何情况不超上限（验收 2.5 把这条列为不可妥协的硬门槛）。
        if (_speedMs > vMax) _speedMs = vMax;
        if (_speedMs < 0f) _speedMs = 0f;

        // ---- 横向：转弯半径受横向加速度上限约束 ----
        // R = max(最小转弯半径, v²/a_lat_max)；低速时由最小转弯半径兜底，高速时由抓地力兜底。
        float aLatLimit = Mathf.Max(0.3f, lateralAccelLimitDry / Mathf.Max(1f, wetnessFactor));
        float radius = Mathf.Max(minTurnRadiusM, (_speedMs * _speedMs) / aLatLimit);
        float yawRate = (_steerSmooth * _speedMs) / Mathf.Max(0.05f, radius); // rad/s
        float yawDelta = yawRate * Mathf.Rad2Deg * dt;

        // ---- 位移与旋转 ----
        Vector3 forward = transform.forward;
        Vector3 velocity = forward * _speedMs;
        _rb.velocity = new Vector3(velocity.x, 0f, velocity.z);

        if (Mathf.Abs(yawDelta) > 0.0001f)
        {
            Quaternion targetRot = Quaternion.Euler(0f, yawDelta, 0f) * _rb.rotation;
            _rb.MoveRotation(targetRot);
        }

        // ---- 倾角：由侧向加速度决定，封顶 18° ----
        float aLat = _speedMs * Mathf.Abs(yawRate);
        float leanTarget = Mathf.Atan(aLat / 9.81f) * Mathf.Rad2Deg;
        leanTarget = Mathf.Min(leanTarget, maxLeanDeg);
        // 向右转（steer > 0）车身向右倾，绕本地 +Z 轴正角。
        leanTarget *= Mathf.Sign(_steerSmooth == 0f ? 1f : _steerSmooth);
        _leanDeg = Mathf.MoveTowards(_leanDeg, leanTarget, (maxLeanDeg * 2f / Mathf.Max(0.02f, leanResponseSeconds)) * dt);
        _leanDeg = Mathf.Clamp(_leanDeg, -maxLeanDeg, maxLeanDeg);

        if (visualRoot != null)
        {
            visualRoot.localRotation = Quaternion.Euler(0f, 0f, _leanDeg);
        }

        // ---- 里程与电量 ----
        DistanceMeters += _speedMs * dt;
        if (batteryDrainPercentPerKm > 0f)
        {
            batteryPercent = Mathf.Clamp(batteryPercent - (_speedMs * dt / 1000f) * batteryDrainPercentPerKm, 0f, 100f);
        }
    }
}
