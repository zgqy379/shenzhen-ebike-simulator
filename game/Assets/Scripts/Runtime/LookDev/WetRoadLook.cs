using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 湿路反射安装器（W2）：在路面上方铺一张透明叠加 quad（SZDQ/WetRoadOverlay），
/// 采样 PlanarReflectionFeature 的镜像 RT。opt-in：启动参数 -wet-road 或显式 Ensure()。
/// 叠加层放 layer 6，镜像相机 cullingMask 排除该层防自反馈。
/// </summary>
[DefaultExecutionOrder(-20)]
public sealed class WetRoadLook : MonoBehaviour
{
    public const string OffFlag = "-wet-road-off";
    public const string OnFlag = "-wet-road";
    public const int OverlayLayer = 6;

    public static bool Enabled { get; private set; }
    public static WetRoadLook Instance { get; private set; }

    private GameObject _overlay;
    private Material _mat;
    private float _wetness = 0.62f;

    /// <summary>运行期调湿度（0–1，气候驱动器按天气传入）。</summary>
    public float Wetness { get { return _wetness; } }

    public void SetWetness(float wetness)
    {
        _wetness = Mathf.Clamp01(wetness);
        if (_mat != null) _mat.SetFloat("_Wetness", _wetness);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (CinematicLook.HasCommandLineArg(OffFlag)) return;
        if (!CinematicLook.HasCommandLineArg(OnFlag)) return;
        Ensure(0.62f);
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Instance != null) Instance.Rebuild();
    }

    public static WetRoadLook Ensure(float wetness)
    {
        WetRoadLook w = Instance != null ? Instance : FindObjectOfType<WetRoadLook>();
        if (w == null)
        {
            GameObject go = new GameObject("M0_WetRoadLook");
            w = go.AddComponent<WetRoadLook>();
        }
        w._wetness = Mathf.Clamp01(wetness);
        Enabled = true;
        w.Rebuild();
        return w;
    }

    public static void SetEnabled(bool on)
    {
        Enabled = on;
        if (Instance != null && Instance._overlay != null) Instance._overlay.SetActive(on);
    }

    private void Awake() { Instance = this; }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_mat != null) Destroy(_mat);
    }

    public void Rebuild()
    {
        if (_overlay != null) Destroy(_overlay);
        Shader sh = Shader.Find("SZDQ/WetRoadOverlay");
        if (sh == null)
        {
            Debug.LogWarning("[WetRoad] 找不到 SZDQ/WetRoadOverlay shader");
            Enabled = false;
            return;
        }
        if (_mat == null) _mat = new Material(sh);
        _mat.SetFloat("_Wetness", _wetness);
        // P7.1 设计收口：Realistic wet asphalt, not a mirror lake (D-P7-02 / W-ART-12).
        _mat.SetFloat("_ReflStrength", 0.22f);
        _mat.SetFloat("_PuddleScale", 1.0f);

        _overlay = GameObject.CreatePrimitive(PrimitiveType.Quad);
        _overlay.name = "M0_WetRoadOverlay";
        // layer 0：避免 renderer layer mask 排除自定义层；y=0.02 低于镜像平面 0.03，
        // 反射斜近裁剪面会自动裁掉它（防自反馈），又高于路面 0.004（主相机可见）
        _overlay.layer = 0;
        Destroy(_overlay.GetComponent<Collider>());
        _overlay.transform.position = new Vector3(-0.25f, 0.02f, 100f);
        _overlay.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
        _overlay.transform.localScale = new Vector3(17.4f, 202f, 1f);
        MeshRenderer mr = _overlay.GetComponent<MeshRenderer>();
        mr.sharedMaterial = _mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        _overlay.SetActive(Enabled);
        Debug.Log("[WetRoad] overlay ready; wetness=" + _wetness.ToString("F2") + "; layer=" + OverlayLayer);
    }
}