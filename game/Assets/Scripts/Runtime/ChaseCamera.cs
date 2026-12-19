using UnityEngine;

/// <summary>
/// M0 追尾镜头（需求 5.2 的最简版：跟车 + 鼠标右键环视 + 速度感）。
///
/// M0 只做"能看清路、速度感来源之一"，不做晃动、不做事件电影镜头（那是 M1 的镜头系统）。
/// FOV 随车速从 60 拉到 72，是验收表里"25 km/h 上限下仍要有速度感"的成本最低来源之一
/// （另外两个来源是路灯/建筑的近景掠过与电机声）。
/// </summary>
public class ChaseCamera : MonoBehaviour
{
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

    private void Awake()
    {
        _camera = GetComponent<Camera>();
        if (target != null) _rider = target.GetComponent<RiderController>();
    }

    /// <summary>立刻把机位/朝向贴到目标身后（探针传送取景/开场复位用，跳过指数平滑）。</summary>
    public void SnapToTarget()
    {
        if (target == null) return;
        _yawOffset = 0f;
        _pitch = 8f;
        float yaw = target.eulerAngles.y;
        Quaternion rot = Quaternion.Euler(_pitch, yaw, 0f);
        transform.position = target.position + rot * baseOffset;
        Vector3 lookAt = target.position + Vector3.up * 1.10f;
        transform.rotation = Quaternion.LookRotation(lookAt - transform.position, Vector3.up);
        if (_camera != null)
        {
            float speed01 = _rider != null ? Mathf.Clamp01(_rider.SpeedKmh / Mathf.Max(1f, maxSpeedKmh)) : 0f;
            _camera.fieldOfView = Mathf.Lerp(fovAtRest, fovAtMaxSpeed, speed01);
        }
    }

    private void LateUpdate()
    {
        if (target == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // 鼠标右键环视：松开后缓慢回正，避免镜头一直歪着。
        if (M0Input.LookHeld)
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

        // 镜头朝向 = 车头朝向 + 环视偏移，保证永远是追尾视角。
        float yaw = target.eulerAngles.y + _yawOffset;
        Quaternion rot = Quaternion.Euler(_pitch, yaw, 0f);
        Vector3 desired = target.position + rot * baseOffset;

        transform.position = Vector3.Lerp(transform.position, desired, 1f - Mathf.Exp(-followSharpness * dt));

        Vector3 lookAt = target.position + Vector3.up * 1.10f;
        Quaternion lookRot = Quaternion.LookRotation(lookAt - transform.position, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, lookRot, 1f - Mathf.Exp(-lookSharpness * dt));

        if (_camera != null)
        {
            float speed01 = _rider != null ? Mathf.Clamp01(_rider.SpeedKmh / Mathf.Max(1f, maxSpeedKmh)) : 0f;
            _camera.fieldOfView = Mathf.Lerp(fovAtRest, fovAtMaxSpeed, speed01);
        }
    }
}
