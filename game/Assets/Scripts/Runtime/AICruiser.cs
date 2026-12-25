using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// AI 电动车巡航（M0 范围：10 个 AI，初版行为直行 / 跟车 / 避让 / 临停，需求 13.2）。
///
/// M0 不做行为树框架（技术架构设计里"行为树具体实现方式"还是未决项），
/// 这里用状态机把四种行为跑通，M1 换成正式行为树时这四种状态直接映射成节点，不用重写逻辑。
///
/// 感知用 SphereCast 而不是 OnTriggerEnter：M0 只有直路，前方锥形探测足够，
/// 而且不依赖碰撞体触发配置，自动化跑场景时行为可复现。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class AICruiser : MonoBehaviour
{
    /// <summary>AI 巡航状态。数字与直觉一致，方便日志比对。</summary>
    public enum CruiseState
    {
        /// <summary>直行：前方无阻挡，按巡航速度走。</summary>
        Cruise = 0,
        /// <summary>跟车：前方有车，降到前车速度并保持车距。</summary>
        Follow = 1,
        /// <summary>避让：前方阻挡且相邻车道空，横向偏移让行。</summary>
        Avoid = 2,
        /// <summary>临停：路边短停（M0 用随机触发模拟临停/等客）。</summary>
        Stop = 3
    }

    [Header("车道")]
    [Tooltip("本车道中心的世界 X 坐标。")]
    public float laneCenterX = 4.4f;

    [Tooltip("车道可用半宽，米。AI 在这个范围内微调横向位置。")]
    public float laneHalfWidth = 0.75f;

    [Tooltip("避让时横向偏移的幅度，米。正值向 +X（右）偏。")]
    public float avoidShiftM = 1.30f;

    [Header("速度")]
    [Tooltip("巡航速度，km/h。M0 不超过 25（与主角同一物理上限）。")]
    public float cruiseSpeedKmh = 18f;

    [Tooltip("加速能力，m/s²。")]
    public float accelMps2 = 2.0f;

    [Tooltip("减速能力，m/s²。")]
    public float brakeMps2 = 4.0f;

    [Header("感知")]
    [Tooltip("前方探测距离，米。")]
    public float detectDistanceM = 9f;

    [Tooltip("跟车时想保持的净车距，米。")]
    public float followGapM = 3.5f;

    [Tooltip("跟在主角身后保持的净车距，米。必须大于追尾相机后移距离（4.6 m）+ 车长，否则 AI 会停进相机里。")]
    public float playerFollowGapM = 6.0f;

    [Tooltip("探测节流间隔，秒。10 个 AI 每帧都 SphereCast 不值得。")]
    public float senseInterval = 0.08f;

    [Header("临停")]
    [Tooltip("每秒进入临停的概率。0 表示从不临停。")]
    [Range(0f, 1f)]
    public float stopChancePerSecond = 0.02f;

    public float stopDurationMinS = 1.5f;
    public float stopDurationMaxS = 3.0f;

    [Header("防重叠（运行时验收 2026-12-17 补：避让横移会让并排混行的 AI 互相穿模）")]
    [Tooltip("两车横向最小中心距，米（车宽 0.72 + 安全余量）。")]
    public float separationRadiusX = 0.86f;

    [Tooltip("纵向视为重叠的中心距，米（车长 1.9 + 安全余量）。")]
    public float separationRadiusZ = 2.15f;

    [Tooltip("横向让开的最大速度，m/s。")]
    public float separationSpeedMps = 2.4f;

    [Tooltip("AI 贴近相机到该半径内时隐藏（避免重生超车从追尾镜头前穿模成大头盔）。")]
    public float cameraHideRadiusM = 2.4f;

    [Header("道路与回收")]
    [Tooltip("道路长度，米。超过回收点就交给对象池重生。")]
    public float roadLengthM = 200f;

    [Tooltip("超过这个 Z 就回收。")]
    public float recycleZ = 205f;

    [Tooltip("所属对象池。留空则由场景生成器注入。")]
    public M0TrafficPool pool;

    // ---------------- 运行时状态 ----------------

    private float _speedMs;
    private float _targetSpeedMs;
    private float _lateralOffset;
    private float _avoidHoldTimer;
    private float _followTimer;
    private float _stopTimer;
    private float _senseTimer;
    private float _avoidStuckSecs;
    private int _avoidDir = 1;
    private CruiseState _state = CruiseState.Cruise;
    private System.Random _rng;
    private Rigidbody _rb;
    private Quaternion _baseRotation = Quaternion.identity;
    private RiderController _player;

    // 非机动车道（中心 4.4 m、净宽 1.8 m）居中约束：车宽 0.72 m，中心只能落在 [3.86, 4.94]。
    private bool IsBikeLane { get { return laneCenterX >= 3.5f && laneCenterX <= 5.3f; } }
    private float MinLaneX { get { return IsBikeLane ? 3.86f : laneCenterX - 1.60f; } }
    private float MaxLaneX { get { return IsBikeLane ? 4.94f : laneCenterX + 1.60f; } }
    private Renderer[] _renderers;
    private Camera _cam;
    private bool _hiddenNearCamera;

    /// <summary>运行时防重叠触发的累计次数（供日志/验收查询，不进每帧热路径日志）。</summary>
    public static int SeparationResolveCount { get; private set; }

    private static readonly RaycastHit[] HitBuffer = new RaycastHit[16];

    // ---------------- 对外只读状态（HUD 与验收日志读这里） ----------------

    public CruiseState State
    {
        get { return _state; }
    }

    public float SpeedKmh
    {
        get { return _speedMs * 3.6f; }
    }

    public float TargetSpeedKmh
    {
        get { return _targetSpeedMs * 3.6f; }
    }

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        if (_rb != null)
        {
            // AI 用运动学刚体：位置由脚本推，物理只负责让射线能打到、不参与求解。
            _rb.isKinematic = true;
            _rb.useGravity = false;
        }

        if (_rng == null) _rng = new System.Random(GetInstanceID());
        _baseRotation = transform.rotation;
        _renderers = GetComponentsInChildren<Renderer>(true);
        if (pool == null) pool = GetComponentInParent<M0TrafficPool>();

        // 初始摆放在场景里的 AI 不走 ResetForSpawn，_speedMs / _targetSpeedMs 默认 0 会让它们
        // 永远站着不动；这里用自身 cruiseSpeedKmh 初始化巡航速度（池重生时 ResetForSpawn 会覆盖）。
        float initialSpeedMs = Mathf.Clamp(cruiseSpeedKmh, 0f, 25f) / 3.6f;
        if (_speedMs <= 0f) _speedMs = initialSpeedMs;
        if (_targetSpeedMs <= 0f) _targetSpeedMs = initialSpeedMs;
    }

    /// <summary>对象池重生时调用：重置车道、位置、速度与状态机。</summary>
    public void ResetForSpawn(float laneX, float z, float speedKmh, int seed)
    {
        laneCenterX = laneX;
        transform.position = new Vector3(laneX, transform.position.y, z);
        _speedMs = Mathf.Clamp(speedKmh, 0f, 25f) / 3.6f;
        _targetSpeedMs = _speedMs;
        _lateralOffset = 0f;
        _avoidHoldTimer = 0f;
        _followTimer = 0f;
        _stopTimer = 0f;
        _senseTimer = 0f;
        _avoidStuckSecs = 0f;
        _state = CruiseState.Cruise;
        _rng = new System.Random(seed);
        _baseRotation = Quaternion.Euler(0f, 0f, 0f);
        transform.rotation = _baseRotation;
    }

    /// <summary>供对象池判断是否该回收。</summary>
    public bool NeedsRecycle
    {
        get { return transform.position.z >= recycleZ; }
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        _senseTimer -= dt;
        if (_senseTimer <= 0f)
        {
            _senseTimer = senseInterval;
            Sense(dt);
        }

        StepState(dt);
        Drive(dt);
        SeparateFromNeighbors(dt);
    }

    private void LateUpdate()
    {
        // 2026-12-17 WebGL/Windows 实跑：对象池在主角身后 z=-10 重生，AI 追尾超车会从
        // 追尾相机内部穿过去，画面底部角落出现半个巨大头盔/车身。贴近相机时整体隐藏，
        // 离开半径后恢复；只影响镜头穿模，不影响 3D 位置、感知与防重叠。
        if (_renderers == null || _renderers.Length == 0) return;
        if (_cam == null) _cam = Camera.main;
        if (_cam == null) return;
        Vector3 delta = transform.position + Vector3.up * 0.7f - _cam.transform.position;
        bool hide = delta.sqrMagnitude < cameraHideRadiusM * cameraHideRadiusM;
        if (hide == _hiddenNearCamera) return;
        _hiddenNearCamera = hide;
        for (int i = 0; i < _renderers.Length; i++)
            if (_renderers[i] != null) _renderers[i].enabled = !hide;
    }

    // ---------------- 感知 ----------------

    private void Sense(float dt)
    {
        Vector3 origin = transform.position + Vector3.up * 0.6f;
        // r9：AI 横移避让时车头带 yaw 偏角，沿 transform.forward 斜射会误锁相邻车道的车；车道感知统一用车道正前方 +Z。
        Vector3 dir = Vector3.forward;

        int count = Physics.SphereCastNonAlloc(origin, 0.35f, dir, HitBuffer, detectDistanceM, ~0, QueryTriggerInteraction.Ignore);

        float nearest = float.MaxValue;
        float nearestSpeedMs = 0f;
        bool blocked = false;
        float riderNearest = float.MaxValue;
        bool riderBlocked = false;

        for (int i = 0; i < count; i++)
        {
            Collider col = HitBuffer[i].collider;
            if (col == null) continue;
            if (col.transform.IsChildOf(transform)) continue;

            // 只把"别的车"当阻挡物：墙面、护栏、路灯不算需要跟车/避让的对象。
            AICruiser otherAi = col.GetComponentInParent<AICruiser>();
            RiderController otherRider = col.GetComponentInParent<RiderController>();
            if (otherAi == null && otherRider == null) continue;

            float d = HitBuffer[i].distance;
            if (otherRider != null && d < riderNearest)
            {
                riderNearest = d;
                riderBlocked = true;
            }
            if (d < nearest)
            {
                nearest = d;
                blocked = true;
                if (otherAi != null) nearestSpeedMs = otherAi.SpeedKmh / 3.6f;
                else if (otherRider != null) nearestSpeedMs = otherRider.SpeedKmh / 3.6f;
            }
        }

        if (!blocked)
        {
            _followTimer = 0f;
            // 2026-12-21 P7.2 修复：原来只把 Follow 复位成 Cruise，处于 Avoid（跟车超 1.2s 后进入）的车
            // 在前车离开探测圈后状态永远停在 Avoid、_targetSpeedMs 停在 0（或很小），整条车流会永久
            // 停死并把主角卡在后面（soak 第 4 轮起 10 辆 AI 全 0 km/h 死锁，rider 顶着前车动不了）。
            if (_state == CruiseState.Follow || _state == CruiseState.Avoid)
            {
                _state = CruiseState.Cruise;
                _targetSpeedMs = cruiseSpeedKmh / 3.6f;
            }
            return;
        }

        // 主角在同一车道前方：1.8 m 非机动车道没有并排超车的横向空间，不借道、不横移，
        // 按车距比例减速跟在主角身后，停在追尾相机（后移 4.55 m）之后；否则对象池重生
        // 的 AI 会从相机里穿过去，画面底部出现巨大头盔和车身。
        if (riderBlocked && riderNearest <= nearest + 0.25f)
        {
            float gap = Mathf.Max(0f, riderNearest - playerFollowGapM);
            _targetSpeedMs = Mathf.Min(cruiseSpeedKmh / 3.6f, gap * 0.9f);
            _followTimer = 0f;
            _avoidHoldTimer = 0f;
            _state = CruiseState.Follow;
            return;
        }

        // 太近就进跟车，跟车久了且旁道空就避让。
        if (nearest < detectDistanceM * 0.75f)
        {
            _followTimer += senseInterval;
            _state = _followTimer > 1.2f ? CruiseState.Avoid : CruiseState.Follow;

            if (_state == CruiseState.Avoid)
            {
                if (_avoidHoldTimer <= 0f)
                {
                    // 选一侧：优先向车道外侧让，再考虑内侧；两侧都挤就退回跟车。
                    _avoidDir = ChooseAvoidSide();
                    _avoidHoldTimer = 2.5f;
                }

                // r9：原公式 nearestSpeedMs*1.05 在前车停止(0)时把避让车目标速度也锁为 0，多车互看形成永久 0 速死结。
                // 净距 ≥2.3m 时给主动避让蠕行速度（≥13km/h）让车横移驶离；净距 <2.3m 时平滑减速拉开，不硬顶。
                if (nearest < 2.3f)
                {
                    float tightMs = Mathf.Clamp((nearest - 1.4f) * 1.2f, 0f, 2.0f);
                    _targetSpeedMs = Mathf.Max(tightMs, Mathf.Min(nearestSpeedMs, 1.2f));
                }
                else
                {
                    float creepMs = Mathf.Min(cruiseSpeedKmh, 13f) / 3.6f;
                    _targetSpeedMs = Mathf.Max(nearestSpeedMs * 1.05f, creepMs);
                }
            }
            else
            {
                // 跟车：比前车略慢，留出净车距；前车在停就停。
                float gapSpeed = nearestSpeedMs * 0.85f;
                if (nearest < followGapM) gapSpeed = 0f;
                _targetSpeedMs = Mathf.Max(0f, gapSpeed);
            }
        }
        else if (_state == CruiseState.Follow || _state == CruiseState.Avoid)
        {
            // 2026-12-21：阻挡物已退到 6.75–9 m 的探测远端，仍算 blocked 但不再刷新目标速度。
            // 必须显式回到巡航，否则 target 停留在上一次的 0，等前车驶出 9 m 时虽会走上面的 !blocked 分支，
            // 但在此期间车辆会先停死、后车读到的前车速度也是 0，形成连锁死锁。恢复巡航后由下一次探测再减速。
            _followTimer = 0f;
            _state = CruiseState.Cruise;
            _targetSpeedMs = cruiseSpeedKmh / 3.6f;
        }
    }

    private int ChooseAvoidSide()
    {
        // M0 简化：先试外侧（+X），被占则用内侧。
        Vector3 right = transform.right;
        Vector3 origin = transform.position + Vector3.up * 0.6f;
        bool outsideFree = !Physics.SphereCast(origin, 0.35f, right, out RaycastHit _, avoidShiftM + 0.8f, ~0, QueryTriggerInteraction.Ignore);
        if (outsideFree) return 1;

        bool insideFree = !Physics.SphereCast(origin, 0.35f, -right, out RaycastHit _, avoidShiftM + 0.8f, ~0, QueryTriggerInteraction.Ignore);
        if (insideFree) return -1;

        return 0;
    }

    // ---------------- 状态推进 ----------------

    private void StepState(float dt)
    {
        if (_avoidHoldTimer > 0f)
        {
            _avoidHoldTimer -= dt;
            _lateralOffset = Mathf.MoveTowards(_lateralOffset, _avoidDir * avoidShiftM, 1.6f * dt);
        }
        else
        {
            // 让完回正，再叠加一点车道内微抖，避免 10 个 AI 像轨道车一样整齐。
            float wobble = Mathf.Sin((Time.time + GetInstanceID() % 7) * 0.7f) * 0.08f;
            _lateralOffset = Mathf.MoveTowards(_lateralOffset, wobble, 1.2f * dt);
        }

        if (_state == CruiseState.Stop)
        {
            _stopTimer -= dt;
            _targetSpeedMs = 0f;
            if (_stopTimer <= 0f)
            {
                _state = CruiseState.Cruise;
                _targetSpeedMs = cruiseSpeedKmh / 3.6f;
            }
            return;
        }

        // 临停只在直行时触发，且概率按秒折算，帧率变化不影响平均频率。
        if (_state == CruiseState.Cruise && stopChancePerSecond > 0f)
        {
            if (_rng.NextDouble() < stopChancePerSecond * dt)
            {
                _state = CruiseState.Stop;
                _stopTimer = Mathf.Lerp(stopDurationMinS, stopDurationMaxS, (float)_rng.NextDouble());
                _targetSpeedMs = 0f;
            }
        }
    }

    // ---------------- 位移 ----------------

    private void Drive(float dt)
    {
        // r9：Avoid 静止自愈计时——持续低速 >3.5s 时换向重选横移，彻底消除残余对称互锁
        if (_state == CruiseState.Avoid && _speedMs < 0.35f) _avoidStuckSecs += dt;
        else _avoidStuckSecs = 0f;
        if (_avoidStuckSecs >= 3.5f)
        {
            _avoidStuckSecs = 0f;
            _avoidDir = -_avoidDir;
            _avoidHoldTimer = 2.0f;
            _followTimer = 0f;
            _state = CruiseState.Cruise;
            _targetSpeedMs = Mathf.Max(_targetSpeedMs, Mathf.Min(cruiseSpeedKmh, 14f) / 3.6f);
        }

        float vMax = 25f / 3.6f;
        _targetSpeedMs = Mathf.Clamp(_targetSpeedMs, 0f, vMax);

        if (_targetSpeedMs > _speedMs) _speedMs = Mathf.MoveTowards(_speedMs, _targetSpeedMs, accelMps2 * dt);
        else _speedMs = Mathf.MoveTowards(_speedMs, _targetSpeedMs, brakeMps2 * dt);

        // 横向：朝"车道中心 + 偏移"靠，速度方向保持车头；克制横移永远限制在本车道/本路面内，
        // 不允许被避让或分离推到人行道/护栏外侧。
        float targetX = laneCenterX + Mathf.Clamp(_lateralOffset, -laneHalfWidth - avoidShiftM, laneHalfWidth + avoidShiftM);
        targetX = Mathf.Clamp(targetX, MinLaneX, MaxLaneX);
        Vector3 pos = transform.position;
        float newX = Mathf.MoveTowards(pos.x, targetX, 2.2f * dt);
        float newZ = pos.z + _speedMs * dt;

        // r9 玩家安全包络：AI 为运动学刚体，若与玩家碰撞盒重叠会形成多点接触约束把玩家钉死。
        // 横向中心距 <1.08m 时强制保持纵向中心距 ≥2.30m（AI 只停/不主动倒退），绝不嵌进玩家车身。
        if (_player == null) _player = FindObjectOfType<RiderController>();
        if (_player != null && _player.gameObject.activeInHierarchy)
        {
            Vector3 pp = _player.transform.position;
            if (Mathf.Abs(newX - pp.x) < 1.08f)
            {
                if (pos.z <= pp.z)
                {
                    newZ = Mathf.Min(newZ, pp.z - 2.30f);
                    if (newZ < pos.z) newZ = pos.z;
                }
                else
                {
                    if (newZ < pp.z + 2.30f) newZ = Mathf.Max(pos.z, pp.z + 2.30f);
                }
                // 已被包络挡住无法前进时清零内速，避免轮子空转导致后车把 AI 当高速前车误跟
                if (Mathf.Abs(newZ - pos.z) < 0.0005f && _speedMs > 0.4f) _speedMs = 0f;
            }
        }

        transform.position = new Vector3(newX, pos.y, newZ);

        // 车头朝向随横向移动轻微偏一点，看起来像在变道而不是横着平移。
        float dx = newX - pos.x;
        float yaw = _speedMs > 0.05f ? Mathf.Atan2(dx, Mathf.Max(0.0001f, newZ - pos.z)) * Mathf.Rad2Deg : 0f;
        yaw = Mathf.Clamp(yaw, -25f, 25f);
        Quaternion targetRot = Quaternion.Euler(0f, yaw, 0f);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-6f * dt));

        if (NeedsRecycle && pool != null) pool.Recycle(this);
    }

    // ---------------- 防重叠（2026-12-17 运行时验收修复） ----------------
    //
    // 原逻辑只有前方 SphereCast 感知：并排 AI 各自向旁边避让时可能同时挤进同一横向位置，
    // 或者避让横移到另一辆车侧面，视觉上就是两辆车叠在一起。这里在 Drive 之后做一次
    // O(N²)（N=14）的确定性分离：横向互相推开；若自己在前且横向被边界/车流卡死，则跟速减速。

    private void SeparateFromNeighbors(float dt)
    {
        if (dt <= 0f || pool == null) return;
        if (_player == null) _player = FindObjectOfType<RiderController>();

        float push = 0f;
        bool blockedAhead = false;
        float blockSpeedMs = 0f;

        IReadOnlyList<AICruiser> all = pool.All;
        for (int i = 0; i < all.Count; i++)
        {
            AICruiser other = all[i];
            if (other == null || other == this || !other.gameObject.activeInHierarchy) continue;
            AccumulateOverlap(other.transform.position, other.SpeedKmh / 3.6f, ref push, ref blockedAhead, ref blockSpeedMs);
        }
        if (_player != null)
            AccumulateOverlap(_player.transform.position, _player.SpeedKmh / 3.6f, ref push, ref blockedAhead, ref blockSpeedMs);

        if (Mathf.Abs(push) > 0.0001f)
        {
            float step = Mathf.Clamp(push, -separationSpeedMps * dt, separationSpeedMps * dt);
            float minX = MinLaneX;
            float maxX = MaxLaneX;
            Vector3 pos = transform.position;
            float newX = Mathf.Clamp(pos.x + step, minX, maxX);
            float moved = newX - pos.x;
            if (Mathf.Abs(moved) > 0.00001f)
            {
                pos.x = newX;
                transform.position = pos;
                _lateralOffset = Mathf.Clamp(_lateralOffset + moved, minX - laneCenterX, maxX - laneCenterX);
                SeparationResolveCount++;
            }
            // 被推到车道可用范围边界还挤不开：按被遮挡处理，收油跟速，避免顶着前车走。
            if (blockedAhead && Mathf.Abs(moved) < Mathf.Abs(step) * 0.35f)
                DampForBlock(blockSpeedMs);
        }
        else if (blockedAhead)
        {
            DampForBlock(blockSpeedMs);
        }
    }

    private void AccumulateOverlap(Vector3 otherPos, float otherSpeedMs, ref float push, ref bool blockedAhead, ref float blockSpeedMs)
    {
        float dx = transform.position.x - otherPos.x;
        float dz = transform.position.z - otherPos.z;
        if (Mathf.Abs(dz) >= separationRadiusZ) return;
        float adx = Mathf.Abs(dx);
        if (adx >= separationRadiusX) return;

        // 前方车（z 更大）在同一横向带内：减速跟车，留出车距。
        if (dz < 0f && adx < 0.72f)
        {
            blockedAhead = true;
            blockSpeedMs = Mathf.Max(0f, otherSpeedMs);
        }

        // 横向推开：双方各自朝远离对方的一侧让，同 x 时按实例 ID 稳定分边防止抖动。
        float side = adx > 0.02f ? Mathf.Sign(dx) : ((GetInstanceID() & 1) == 0 ? 1f : -1f);
        push += side * (separationRadiusX - adx);
    }

    private void DampForBlock(float blockSpeedMs)
    {
        float cap = Mathf.Max(0f, blockSpeedMs * 0.85f);
        if (_speedMs > cap) _speedMs = Mathf.MoveTowards(_speedMs, cap, brakeMps2 * 2f * Time.deltaTime);
        if (_targetSpeedMs > cap) _targetSpeedMs = cap;
    }
}
