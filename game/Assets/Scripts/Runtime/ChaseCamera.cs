using UnityEngine;

/// <summary>
/// 镜头系统：M0 追尾镜头 + P9 城市模式多机位 / 拍照 / 电影镜头（对齐 Web `main.js` `updateCamera`）。
///
/// 兼容性：
///   - 默认 `chase` 模式与 P8.1 及更早探针完全一致（baseOffset + 鼠标右键环视 + FOV 60→72）；
///   - P9 城市模式按 V 在「追尾 / 第一人称 / 远景」间切换，按 C 播放「电影·侧移 / 电影·迎面」≤3 s 后自动回原视角；
///   - 第一人称隐藏驾驶者与车壳（visualRoot），保留挂在 rider 根节点上的 3D 仪表（CityDashboard）；
///   - 拍照模式由 CityInteractionDirector 暂时禁用本组件并接管 Orbit 机位。
/// </summary>
public class ChaseCamera : MonoBehaviour
{
    public const string ModeChase = "chase";
    public const string ModeFirst = "first";
    public const string ModeFar = "far";
    public const string ModeCineSide = "cine-side";
    public const string ModeCineFront = "cine-front";
    public const float CinematicSecondsDefault = 3.0f;

    [Header("目标")]
    [Tooltip("跟随目标，一般填主角电鸡的根节点。")]
    public Transform target;

    [Header("机位")]
    [Tooltip("相对目标的机位偏移。Z 为负表示在车后。")]
    public Vector3 baseOffset = new Vector3(0f, 2.05f, -4.60f);

    [Tooltip("位置跟随的锐度，越大越紧。")]
    public float followSharpness = 10f;

    [Tooltip("朝向跟随的锐度，越大越紧。")]
    public float lookSharpness = 14f;

    [Header("鼠标环视")]
    public float mouseSensitivity = 3.2f;

    [Tooltip("水平环视角度上限，度。")]
    public float yawLimit = 120f;

    public float pitchMin = -8f;
    public float pitchMax = 32f;

    [Header("速度感")]
    public float fovAtRest = 60f;
    public float fovAtMaxSpeed = 72f;

    [Tooltip("FOV 换算用的最高车速，与车辆上限一致。")]
    public float maxSpeedKmh = 25f;

    private Camera _camera;
    private RiderController _rider;
    private float _yawOffset;
    private float _pitch = 8f;
    private float _bobPhase;
    private float _cinematicRemaining;
    private string _baseView = ModeChase;
    private bool _visualHidden;
    private readonly System.Collections.Generic.List<GameObject> _fpHidden = new System.Collections.Generic.List<GameObject>();

    /// <summary>当前机位：chase / first / far / cine-side / cine-front。</summary>
    public string ViewMode { get; private set; } = ModeChase;

    public string CameraLabel
    {
        get
        {
            switch (ViewMode)
            {
                case ModeFirst: return "第一人称";
                case ModeFar: return "远景追尾";
                case ModeCineSide: return "电影·侧移";
                case ModeCineFront: return "电影·迎面";
                default: return "追尾";
            }
        }
    }

    public bool IsCinematic
    {
        get { return ViewMode == ModeCineSide || ViewMode == ModeCineFront; }
    }

    public float CinematicRemaining { get { return _cinematicRemaining; } }

    private void Awake()
    {
        _camera = GetComponent<Camera>();
        if (target != null) _rider = target.GetComponent<RiderController>();
    }

    private void OnDisable()
    {
        RestoreVisualRoot();
    }

    private void OnDestroy()
    {
        RestoreVisualRoot();
    }

    /// <summary>立刻把机位/朝向贴到当前视角的构图点（探针传送取景/开场复位用，跳过指数平滑）。</summary>
    public void SnapToTarget()
    {
        if (target == null) return;
        _yawOffset = 0f;
        _pitch = 8f;
        Vector3 pos;
        Vector3 lookAt;
        float fov;
        ComputePose(true, out pos, out lookAt, out fov);
        transform.position = pos;
        transform.rotation = Quaternion.LookRotation(lookAt - pos, Vector3.up);
        if (_camera != null) _camera.fieldOfView = fov;
    }

    /// <summary>V 键：追尾 → 第一人称 → 远景 → 追尾。电影镜头期间忽略。</summary>
    public string CycleView()
    {
        if (IsCinematic) return ViewMode;
        string next = ViewMode == ModeChase ? ModeFirst : (ViewMode == ModeFirst ? ModeFar : ModeChase);
        SetCameraMode(next, 0f);
        return ViewMode;
    }

    /// <summary>C 键：在电影·侧移 / 电影·迎面间切换；从普通视角进入时先播「电影·侧移」。</summary>
    public bool NextCinematic()
    {
        if (IsCinematic)
        {
            string next = ViewMode == ModeCineSide ? ModeCineFront : ModeCineSide;
            SetCameraMode(next, CinematicSecondsDefault);
        }
        else
        {
            _baseView = ViewMode;
            SetCameraMode(ModeCineSide, CinematicSecondsDefault);
        }
        return true;
    }

    /// <summary>切换机位并立刻吸附。cinematicSeconds ≤ 0 表示常驻（探针/调试）。</summary>
    public void SetCameraMode(string mode, float cinematicSeconds)
    {
        string normalized = NormalizeMode(mode);
        bool wasCinematic = IsCinematic;
        if (!wasCinematic && (normalized == ModeCineSide || normalized == ModeCineFront))
            _baseView = ViewMode;
        ViewMode = normalized;
        _cinematicRemaining = IsCinematic ? Mathf.Max(0f, cinematicSeconds) : 0f;
        if (!IsCinematic) _baseView = normalized;
        ApplyVisualVisibility();
        SnapToTarget();
    }

    public void SetCameraMode(string mode)
    {
        SetCameraMode(mode, 0f);
    }

    private static string NormalizeMode(string mode)
    {
        if (string.IsNullOrEmpty(mode)) return ModeChase;
        switch (mode.Trim().ToLowerInvariant())
        {
            case ModeFirst: return ModeFirst;
            case ModeFar: return ModeFar;
            case ModeCineSide: return ModeCineSide;
            case ModeCineFront: return ModeCineFront;
            default: return ModeChase;
        }
    }

    private static bool IsFirstPersonRiderPart(string n)
    {
        return n == "Bone_Rider" || n == "Rider" || n == "RiderRig"
            || n == "Rider_Shirt" || n == "Rider_Pants" || n == "Rider_Dark_Merged"
            || n == "Rider_Skin" || n == "Rider_Helmet" || n.StartsWith("Antony", System.StringComparison.Ordinal);
    }

    private void RestoreFirstPersonParts()
    {
        for (int i = 0; i < _fpHidden.Count; i++)
            if (_fpHidden[i] != null) _fpHidden[i].SetActive(true);
        _fpHidden.Clear();
    }

    private void ApplyVisualVisibility()
    {
        if (_rider == null) _rider = target != null ? target.GetComponent<RiderController>() : null;
        Transform vr = _rider != null ? _rider.visualRoot : null;
        // 2026-12-26 白领通勤第一人称：不再把整个 visualRoot（含车壳/车把/后视镜）关掉只留孤立仪表，
        // 而是保留整车、只隐藏骑手身体/头盔网格，让车把、握把、后视镜和车头外壳自然进入下沿构图。
        if (vr != null && !vr.gameObject.activeSelf) vr.gameObject.SetActive(true);
        RestoreFirstPersonParts();
        _visualHidden = false;
        if (ViewMode == ModeFirst && vr != null)
        {
            Transform[] all = vr.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null || t == vr || !IsFirstPersonRiderPart(t.name)) continue;
                bool covered = false;
                for (int j = 0; j < _fpHidden.Count; j++)
                    if (_fpHidden[j] != null && t.IsChildOf(_fpHidden[j].transform)) { covered = true; break; }
                if (covered) continue;
                t.gameObject.SetActive(false);
                _fpHidden.Add(t.gameObject);
            }
            _visualHidden = true;
        }
    }

    private void RestoreVisualRoot()
    {
        RestoreFirstPersonParts();
        if (!_visualHidden) return;
        _visualHidden = false;
        if (_rider == null && target != null) _rider = target.GetComponent<RiderController>();
        Transform vr = _rider != null ? _rider.visualRoot : null;
        if (vr != null) vr.gameObject.SetActive(true);
    }

    private void LateUpdate()
    {
        if (target == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        bool cityActive = CityModeDirector.Instance != null && CityModeDirector.Instance.Active;
        if (cityActive && !M0Input.InputLocked)
        {
            if (M0Input.ViewCyclePressed) CycleView();
            if (M0Input.CinematicPressed) NextCinematic();
        }

        if (IsCinematic && _cinematicRemaining > 0f)
        {
            _cinematicRemaining -= dt;
            if (_cinematicRemaining <= 0f)
            {
                _cinematicRemaining = 0f;
                ViewMode = string.IsNullOrEmpty(_baseView) ? ModeChase : _baseView;
                ApplyVisualVisibility();
            }
        }

        // 鼠标右键环视只在追尾视角生效；松弛回正逻辑与 M0 一致。
        if (ViewMode == ModeChase && M0Input.LookHeld)
        {
            Vector2 d = M0Input.LookDelta;
            _yawOffset = Mathf.Clamp(_yawOffset + d.x * mouseSensitivity, -yawLimit, yawLimit);
            _pitch = Mathf.Clamp(_pitch - d.y * mouseSensitivity, pitchMin, pitchMax);
        }
        else
        {
            _yawOffset = Mathf.Lerp(_yawOffset, 0f, 1f - Mathf.Exp(-3f * dt));
            _pitch = Mathf.Lerp(_pitch, 8f, 1f - Mathf.Exp(-2f * dt));
        }

        Vector3 desired;
        Vector3 lookAt;
        float fov;
        ComputePose(false, out desired, out lookAt, out fov);

        transform.position = Vector3.Lerp(transform.position, desired, 1f - Mathf.Exp(-followSharpness * dt));
        Quaternion lookRot = Quaternion.LookRotation(lookAt - transform.position, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, lookRot, 1f - Mathf.Exp(-lookSharpness * dt));
        if (_camera != null) _camera.fieldOfView = fov;
    }

    private void ComputePose(bool immediate, out Vector3 pos, out Vector3 lookAt, out float fov)
    {
        float speed01 = _rider != null ? Mathf.Clamp01(_rider.SpeedKmh / Mathf.Max(1f, maxSpeedKmh)) : 0f;
        Vector3 tp = target.position;
        float yaw = target.eulerAngles.y;
        Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 fwd = yawRot * Vector3.forward;
        Vector3 right = yawRot * Vector3.right;
        _bobPhase += 0.12f;
        float bob = Mathf.Sin(_bobPhase) * 0.012f * speed01;

        switch (ViewMode)
        {
            case ModeFirst:
            {
                // 白领真实通勤第一人称：视点从骑手眼位看向道路，让原车把、握把、后视镜、车头壳与车把仪表落在画面下 1/4。
                Transform vr = _rider != null ? _rider.visualRoot : null;
                Vector3 barW = tp + fwd * 0.47f + Vector3.up * 1.045f;
                if (vr != null)
                {
                    Transform steer = FindDeepChild(vr, "Bone_Steer");
                    Transform mRoot = (steer != null && steer.parent != null) ? steer.parent : vr;
                    barW = mRoot.TransformPoint(new Vector3(0f, 1.045f, 0.47f));
                }
                Vector3 eye = barW - fwd * 0.34f + Vector3.up * (0.30f + bob * 0.6f);
                Vector3 toBar = (barW - eye).normalized;
                float barPitch = Mathf.Asin(Mathf.Clamp(-toBar.y, -1f, 1f));
                float camPitch = Mathf.Max(0.04f, barPitch - 22f * Mathf.Deg2Rad);
                Vector3 lookDir = yawRot * new Vector3(0f, -Mathf.Sin(camPitch), Mathf.Cos(camPitch));
                pos = eye;
                lookAt = eye + lookDir * 10f;
                fov = 66f + speed01 * 5f;
                break;
            }
            case ModeFar:
                pos = tp - fwd * (11.2f + speed01 * 0.8f) + right * 0.35f + Vector3.up * (4.8f + speed01 * 0.25f + bob);
                lookAt = tp + fwd * 12f + Vector3.up * 0.95f;
                fov = 55f + speed01 * 7f;
                break;
            case ModeCineSide:
                // 电影镜头 1：路侧（人行道侧，护栏内侧）侧向跟拍，避免护栏横梁横切主角车轮；低绿篱顶仅 0.3m 不挡视线
                pos = tp - right * 3.3f - fwd * 2.2f + Vector3.up * (1.22f + bob * 0.5f);
                lookAt = tp + fwd * 0.5f + Vector3.up * 0.96f;
                fov = 44f + speed01 * 2f;
                break;
            case ModeCineFront:
                // 电影镜头 2：车头前上方倒拍迎面镜头（≤3s）
                pos = tp + fwd * 6.4f + right * 1.25f + Vector3.up * 1.32f;
                lookAt = tp + fwd * 0.4f + Vector3.up * 1.05f;
                fov = 42f + speed01 * 2f;
                break;
            default:
                {
                    // M0 追尾视角：与原实现逐字一致。
                    float chaseYaw = yaw + _yawOffset;
                    Quaternion rot = Quaternion.Euler(_pitch, chaseYaw, 0f);
                    pos = tp + rot * baseOffset;
                    lookAt = tp + Vector3.up * 1.10f;
                    fov = Mathf.Lerp(fovAtRest, fovAtMaxSpeed, speed01);
                    break;
                }
        }
        if (immediate && _camera != null) _camera.fieldOfView = fov;
    }

    private static Transform FindDeepChild(Transform root, string name)
    {
        if (root == null) return null;
        foreach (Transform ch in root)
        {
            if (ch.name == name) return ch;
            Transform r = FindDeepChild(ch, name);
            if (r != null) return r;
        }
        return null;
    }
}
