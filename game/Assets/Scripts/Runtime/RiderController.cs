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

    [Header("分路段规则（P2 · 由 SectionDirector 注入；默认关闭 = 仅新国标 25 km/h 硬上限）")]
    [Tooltip("分路段限速 km/h；<=0 表示不启用（仍受 maxSpeedKmh 硬上限约束）。")]
    public float sectionLimitKmh = 0f;

    [Tooltip("S4 步行街推行模式：电门无效，脚蹬自动 0.9 m/s² 加速到段限速，超限 4.5 m/s² 自然回落，刹车可停。")]
    public bool pushMode = false;

    [Tooltip("推行路段不耗电（true 时跳过电量扣减，Web sim.js 470–471 行）。")]
    public bool suppressBatteryDrain = false;

    [Tooltip("推行自动加速，m/s²（web/play/src/sim.js 440 行 0.9）。")]
    public float pushAccelMps2 = 0.9f;

    [Tooltip("推行时超限回落减速度，m/s²（web/play/src/sim.js 439 行 4.5）。")]
    public float pushOverLimitDecelMps2 = 4.5f;

    [Tooltip("步行推车速度上限 km/h（需求 4.2：推行是人在推车，不是车自己跑；默认 4 km/h）。")]
    public float pushWalkSpeedKmh = 4.0f;

    [Tooltip("推行时松开油门（不再往前推车）的减速度 m/s²：松手即停，绝不自走。")]
    public float pushIdleDecelMps2 = 1.5f;

    [Header("分路段横向钳制（P2 · S5 深巷收窄，Web sim.js 460–466 行）")]
    [Tooltip("打开后把车横向限制在 lateralMinX..lateralMaxX 内，碰边立刻限速 lateralEdgeSpeedCapMs。")]
    public bool lateralClampEnabled = false;

    public float lateralMinX = -8f;
    public float lateralMaxX = 8f;

    [Tooltip("碰到横向边界时的限速，m/s。Web 为 1.5 m/s（5.4 km/h）。")]
    public float lateralEdgeSpeedCapMs = 1.5f;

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

    [Header("电量与欠费规则（需求 4.2：电量 <15% 省电限速 15，0% 只能推车；钱包 <0 只能推车）")]
    public bool enforceBatteryRules = true;
    public float batteryEcoThreshold = 15f;
    public float batteryEcoSpeedLimitKmh = 15f;

    [Tooltip("钱包欠费（钱包 <0）时只能推车，由玩法层每帧写入。")]
    public bool walletDebtPush = false;

    [Tooltip("开启后给正前方加近距离障碍减速射线，避免速度直控硬顶墙面（City 主线开启；M0 默认关闭保持旧行为）。")]
    public bool obstacleSlowdownEnabled = false;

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
    private Vector3 _lastFixedPos; // 上一物理步的位置（里程/耗电按真实位移累计，不用内部车速积分）
    private float _lastImpactAt = -10f;
    private bool _pendingImpactStop;
    private float _autoReverseMs; // 仅自动循迹脱困使用：低速受控倒车速度（m/s），手动驾驶不触发

    /// <summary>硬碰撞回调（相对速度 ≥3.5 m/s 且距上次 ≥2 s）：参数为相对速度 m/s 与碰撞体名。</summary>
    public System.Action<float, string> HardImpact;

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

    /// <summary>当前生效的最高车速 km/h：新国标 25 硬上限、分路段限速、省电限速、步行推车限速取最小。</summary>
    public float EffectiveMaxSpeedKmh
    {
        get { return ComputeMaxSpeedMs() * 3.6f; }
    }

    public float ComputeMaxSpeedMs()
    {
        float vKmh = maxSpeedKmh;
        if (sectionLimitKmh > 0f) vKmh = Mathf.Min(vKmh, sectionLimitKmh);
        if (IsWalkPushOnly) vKmh = Mathf.Min(vKmh, pushWalkSpeedKmh);
        else if (IsBatteryEco) vKmh = Mathf.Min(vKmh, batteryEcoSpeedLimitKmh);
        return Mathf.Max(0f, Mathf.Min(25f, vKmh) / 3.6f);
    }

    public void SetBatteryPercent(float value)
    {
        batteryPercent = Mathf.Clamp(value, 0f, 100f);
    }

    /// <summary>走廊横向纠偏专用：只改位置与里程基准点，不清速度、不虚增里程。</summary>
    public void PlaceAtPosition(Vector3 pos)
    {
        if (_rb != null) _rb.position = pos;
        transform.position = pos;
        _lastFixedPos = pos;
    }

    public void DampenSpeed(float factor)
    {
        float f = Mathf.Clamp01(factor);
        _speedMs *= f;
        if (_rb != null) _rb.velocity = new Vector3(_rb.velocity.x * f, _rb.velocity.y, _rb.velocity.z * f);
    }

    /// <summary>是否处于步行推车状态（路段推行、0% 电量只能推车或钱包欠费只能推车）。</summary>
    public bool PushMode
    {
        get { return IsWalkPushOnly; }
    }

    public bool IsBatteryEco
    {
        get { return enforceBatteryRules && batteryPercent < batteryEcoThreshold && batteryPercent > 0.001f; }
    }

    public bool IsBatteryDepleted
    {
        get { return enforceBatteryRules && batteryPercent <= 0.001f; }
    }

    public bool IsWalkPushOnly
    {
        get { return pushMode || IsBatteryDepleted || walletDebtPush; }
    }

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        if (visualRoot == null && transform.childCount > 0) visualRoot = transform.GetChild(0);
        _initialBatteryPercent = batteryPercent;
        ConfigureBody();
        _lastFixedPos = _rb != null ? _rb.position : transform.position;
    }

    /// <summary>
    /// 复位本轮里程与电量（M0 五分钟闭环「再来一次」用）。
    /// 只回卷统计量，位置与速度复位由 <see cref="Teleport"/> 负责。
    /// </summary>
    public void ResetTrip()
    {
        DistanceMeters = 0f;
        batteryPercent = _initialBatteryPercent;
        _lastFixedPos = _rb != null ? _rb.position : transform.position;
    }

    private void ConfigureBody()
    {
        if (_rb == null || _configured) return;
        // 平面运动：不解重力、锁定 Y 位置与 X/Y/Z 旋转（绕 Y 偏航完全由 FixedUpdate 显式写 _rb.rotation 决定）。
        // 必须锁 FreezeRotationY：否则运动学 AI 碰撞盒在物理求解步内施加的接触角速度会在步内积分，
        // 让玩家被别一下后车头持续偏转撞死边界（2026-12-23 v4 实测在 x=8.00 以 0.1 km/h 顶死）。
        _rb.useGravity = false;
        _rb.constraints = RigidbodyConstraints.FreezePositionY
                          | RigidbodyConstraints.FreezeRotationX
                          | RigidbodyConstraints.FreezeRotationY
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

    // 环境湿滑独立乘数（City 主线天气事件写这里）：不覆盖 VehicleGarage 车辆预设的 wetnessFactor 基础属性。
    private float _environmentWetnessMul = 1f;

    public float EffectiveWetnessFactor
    {
        get { return Mathf.Max(1f, wetnessFactor * _environmentWetnessMul); }
    }

    public void SetEnvironmentWetness(float mul)
    {
        _environmentWetnessMul = Mathf.Clamp(mul, 1f, 2f);
    }

    /// <summary>
    /// 注入分路段规则（由 SectionDirector 在切段时调用；P2 五段章节）。
    /// limitKmh 与 maxSpeedKmh 取小作为硬上限；push=true 时走推行分支（电门无效）；drainBattery=false 时推行不耗电。
    /// </summary>
    public void SetSectionRule(float limitKmh, bool push, bool drainBattery)
    {
        sectionLimitKmh = Mathf.Max(0f, limitKmh);
        pushMode = push;
        suppressBatteryDrain = !drainBattery;
    }

    /// <summary>设置横向钳制（S5 深巷收窄）：enabled=false 时关闭并恢复整条路段边界。</summary>
    public void SetLateralClamp(bool enabled, float minX, float maxX, float edgeSpeedCapMs)
    {
        lateralClampEnabled = enabled;
        lateralMinX = enabled ? Mathf.Min(minX, maxX) : -8f;
        lateralMaxX = enabled ? Mathf.Max(minX, maxX) : 8f;
        lateralEdgeSpeedCapMs = Mathf.Max(0f, edgeSpeedCapMs);
    }

    /// <summary>切换自动化测试驱动。验收脚本用它替代键鼠输入。</summary>
    public void SetAutoDrive(bool on, float throttle, float brake, float steer)
    {
        autoDrive = on;
        autoThrottle = Mathf.Clamp01(throttle);
        autoBrake = Mathf.Clamp01(brake);
        autoSteer = Mathf.Clamp(steer, -1f, 1f);
        if (!on) _autoReverseMs = 0f;
    }

    /// <summary>自动循迹二级脱困专用低速倒车（0..1.4 m/s）。设正后 FixedUpdate 以负速度推进车头朝向倒车，手动驾驶恒为 0。</summary>
    public void SetAutoReverse(float reverseMs)
    {
        _autoReverseMs = Mathf.Clamp(reverseMs, 0f, 1.4f);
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
        _lastFixedPos = position;
        _speedMs = 0f;
        _steerSmooth = 0f;
        _leanDeg = 0f;
        if (visualRoot != null) visualRoot.localRotation = Quaternion.identity;
    }

    /// <summary>P9 拍照/菜单用：立即刹停（内速与刚体速度清零），避免打开叠层后车继续滑行。</summary>
    public void FreezeMotion()
    {
        _speedMs = 0f;
        _throttle = 0f;
        _brake = 1f;
        _steerSmooth = 0f;
        _autoReverseMs = 0f;
        if (_rb != null)
        {
            _rb.velocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
        }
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

        // 电机声的负载：只在真正给油时为正，滑行与刹车都是 0（离线结论：滑行 L=0）；S4 推行时电机不工作。
        _driveLoad = (IsWalkPushOnly || suppressBatteryDrain) ? 0f : Mathf.Clamp01(_throttle);

        // S5 收窄的显示帧兜底：FixedUpdate 开头钳一次，物理步进后还会越出 v*dt（约 3 cm），
        // 在 Update / LateUpdate 再拉回并把速度压到碰边限速，保证屏幕上的车不探出车道边线。
        ApplyLateralClamp();
    }

    private void LateUpdate()
    {
        ApplyLateralClamp();
    }

    /// <summary>S5 深巷收窄的横向钳制：越界拉回并把车速压到碰边限速（Web sim.js 460–466 行）。</summary>
    private void ApplyLateralClamp()
    {
        if (!lateralClampEnabled || _rb == null) return;
        Vector3 p = _rb.position;
        float cx = Mathf.Clamp(p.x, lateralMinX, lateralMaxX);
        if (cx != p.x)
        {
            _rb.position = new Vector3(cx, p.y, p.z);
            _speedMs = Mathf.Min(_speedMs, lateralEdgeSpeedCapMs);
        }
    }

    private void FixedUpdate()
    {
        ConfigureBody();
        float dt = Time.fixedDeltaTime;
        if (dt <= 0f) return;

        // ---- 真实位移（里程 / 耗电口径，2026-12-18 P2 打包实跑修复） ----
        // 问题：非机动车道被 AI 车流或围挡顶住时，内部车速 _speedMs 仍被油门顶在 25 km/h，
        // 旧口径 `DistanceMeters += _speedMs * dt` 会在原地空转里虚增里程（实测 HUD 240 m 而车停在 z=140.34），
        // 还会让 M0 事件闭环的终点结算提前误触发。
        // 口径：按刚体上一物理步的真实位移（水平面）累计；Teleport / ResetTrip 会同步基准点，不把瞬移算成里程。
        Vector3 curPos = _rb != null ? _rb.position : transform.position;
        Vector3 stepDelta = curPos - _lastFixedPos;
        stepDelta.y = 0f;
        // 里程只计车头正前方的净推进投影：横向走廊纠偏位移、被横推挤让与脱困倒车均不虚增里程与耗电。
        Vector3 fwdFlatM = transform.forward; fwdFlatM.y = 0f;
        fwdFlatM = fwdFlatM.sqrMagnitude > 0.0001f ? fwdFlatM.normalized : Vector3.forward;
        float movedM = Mathf.Max(0f, Vector3.Dot(stepDelta, fwdFlatM));
        _lastFixedPos = curPos;

        // ---- 分路段横向钳制（S5 深巷收窄；Web sim.js 460–466 行：x < xMin 或 x > xMax 时拉回并把速度压到 1.5 m/s） ----
        // 放在整段边界钳制之前：先把车收进车道内，再让路段边界兜底。
        ApplyLateralClamp();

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

        if (_pendingImpactStop)
        {
            _pendingImpactStop = false;
            _speedMs = 0f;
            if (_rb != null) _rb.velocity = Vector3.zero;
        }

        bool walkPush = IsWalkPushOnly;
        bool reversing = autoDrive && !walkPush && _autoReverseMs > 0.01f;
        float vMax = ComputeMaxSpeedMs();

        // ---- 纵向：加速 / 制动 / 滑行 / 步行推车（需求 4.2 + 5.3） ----
        if (reversing)
        {
            // 自动循迹二级脱困倒车：先把前向速度收净，位移在下方按负速度推进；电量/里程均不因倒车虚增。
            _speedMs = Mathf.MoveTowards(_speedMs, 0f, 8f * dt);
            if (_speedMs < 0.02f) _speedMs = 0f;
        }
        else if (walkPush)
        {
            // 修正旧逻辑「松手也按 0.9 m/s² 自动加速」的自走 bug：
            // 步行推车靠玩家往前推车（throttle>0 时按推车加速度逼近步行上限 pushWalkSpeedKmh），
            // 松开油门立刻按 pushIdleDecelMps2 减速到停；电机不工作、不耗电；电量 0% / 钱包欠费也只能走这个分支。
            if (_brake > 0f)
            {
                float decel = (BrakeDecelMps2Dry / Mathf.Max(1f, EffectiveWetnessFactor)) * _brake;
                _speedMs = Mathf.MoveTowards(_speedMs, 0f, decel * dt);
            }
            else if (_speedMs > vMax)
            {
                _speedMs = Mathf.MoveTowards(_speedMs, vMax, pushOverLimitDecelMps2 * dt);
            }
            else if (_throttle > 0f)
            {
                _speedMs = Mathf.Min(vMax, _speedMs + pushAccelMps2 * _throttle * dt);
            }
            else
            {
                _speedMs = Mathf.MoveTowards(_speedMs, 0f, Mathf.Max(rollingResistance, pushIdleDecelMps2) * dt);
            }
        }
        else if (_brake > 0f)
        {
            // 湿滑让制动距离变长：减速度按 wetnessFactor 折算，干地基准由验收表反推。
            float decel = (BrakeDecelMps2Dry / Mathf.Max(1f, EffectiveWetnessFactor)) * _brake;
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
        float aLatLimit = Mathf.Max(0.3f, lateralAccelLimitDry / Mathf.Max(1f, EffectiveWetnessFactor));
        float radius = Mathf.Max(minTurnRadiusM, (_speedMs * _speedMs) / aLatLimit);
        float yawRate = (_steerSmooth * (reversing ? -_autoReverseMs : _speedMs)) / Mathf.Max(0.05f, radius); // rad/s（倒车时轮转角符号自然反相）
        float yawDelta = yawRate * Mathf.Rad2Deg * dt;

        // ---- 位移与旋转 ----
        Vector3 forward = transform.forward;
        if (obstacleSlowdownEnabled && _rb != null && _speedMs > 0.05f)
        {
            // City 街墙/建筑碰撞体是静态刚体环境：给正前方加贴近障碍的减速保护，杜绝速度直控硬顶墙穿模。
            Vector3 origin = _rb.position + Vector3.up * 0.55f;
            float checkDist = Mathf.Max(0.9f, _speedMs * dt + 0.8f);
            RaycastHit hit;
            if (Physics.Raycast(origin, forward, out hit, checkDist, ~0, QueryTriggerInteraction.Ignore)
                && hit.transform != null && !hit.transform.IsChildOf(transform) && hit.rigidbody != _rb)
            {
                float allowedMs = Mathf.Max(0f, (hit.distance - 0.8f) / Mathf.Max(0.001f, dt));
                if (_speedMs > allowedMs) _speedMs = Mathf.MoveTowards(_speedMs, allowedMs, 30f * dt);
            }
        }
        float moveSpeedMs = reversing ? -_autoReverseMs : _speedMs;
        if (reversing && _rb != null)
        {
            // 后方 0.56 m 内有静态墙/建筑碰撞体时不继续倒退（防止脱困倒车把车倒进街墙/护栏）
            Vector3 backOrigin = _rb.position + Vector3.up * 0.55f;
            RaycastHit[] rHits = Physics.RaycastAll(backOrigin, -forward, 0.62f, ~0, QueryTriggerInteraction.Ignore);
            for (int ri = 0; ri < rHits.Length; ri++)
            {
                Collider rc = rHits[ri].collider;
                if (rc == null || rc.transform.IsChildOf(transform) || rc.attachedRigidbody == _rb) continue;
                if (rHits[ri].distance < 0.56f) { moveSpeedMs = 0f; break; }
            }
        }
        Vector3 velocity = forward * moveSpeedMs;
        // 速度直控模型下偏航只由转向输入决定：每物理步先清零物理碰撞残余的绕 Y 角速度。
        // 原因：angularDrag=0 且原代码只在 yawDelta!=0 时 MoveRotation，从不清理碰撞冲量带来的 angularVelocity.y，
        // 运动学 AI 碰撞盒（isKinematic=true）撞击后会让车永久自转画圈，按 |位移| 累计的假里程在 S2/S3 就提前触发终点结算。
        _rb.angularVelocity = Vector3.zero;
        _rb.velocity = new Vector3(velocity.x, 0f, velocity.z);

        if (Mathf.Abs(yawDelta) > 0.0001f)
        {
            // FreezeRotationY 约束下用显式位姿赋值（直接设 rotation 不受速度积分约束限制，同 Teleport 用法）。
            Quaternion targetRot = Quaternion.Euler(0f, yawDelta, 0f) * _rb.rotation;
            _rb.rotation = targetRot;
            transform.rotation = targetRot;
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

        // ---- 里程与电量（按真实位移，见 FixedUpdate 开头的 movedM） ----
        DistanceMeters += movedM;
        // 推行路段不耗电（Web sim.js 470–471 行：if (!sec.push) 才扣电量）。
        if (!suppressBatteryDrain && !walkPush && batteryDrainPercentPerKm > 0f)
        {
            batteryPercent = Mathf.Clamp(batteryPercent - (movedM / 1000f) * batteryDrainPercentPerKm, 0f, 100f);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (collision == null) return;
        float rv = collision.relativeVelocity.magnitude;
        if (rv >= 3.5f && Time.time - _lastImpactAt >= 2f)
        {
            _lastImpactAt = Time.time;
            _pendingImpactStop = true;
            if (HardImpact != null)
            {
                string other = collision.collider != null ? collision.collider.gameObject.name : "unknown";
                HardImpact.Invoke(rv, other);
            }
        }
    }
}
