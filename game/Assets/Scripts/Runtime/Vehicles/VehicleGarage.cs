using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// 电鸡车库：给用户提供 10 款可选载具（鼠标/数字键/方向键选择，G 键随时开关，回车确认）。
/// - 全屏 OnGUI 界面 + 独立预览相机（RenderTexture 3D 实车预览，看到的即骑上的）；
/// - 确认后立即改写玩家实车外观套件与 RiderController 操控参数，并写入 PlayerPrefs 记住选择；
/// - 自动化命令行（-m0- / -city / -probe / -garage-evidence 等）默认不自动弹出，避免干扰既有取证；
/// - 只在含 RiderController 的场景启动；-garage-off 可整体关闭。
/// </summary>
public sealed class VehicleGarage : MonoBehaviour
{
    public const string PrefKey = "sv_vehicle_id_v1";
    public const string OptOutFlag = "-garage-off";
    public const int PreviewLayer = VehicleAppearance.PreviewLayer;

    public static VehicleGarage Instance { get; private set; }

    private VehicleCatalogData _catalog;
    private RiderController _rider;
    private Transform _visualRoot;

    private int _selected;
    private int _appliedIndex;
    private string _appliedId = "standard";
    private string _lastAppliedName = string.Empty;

    private bool _visible;
    private bool _interactiveMode;
    private float _prevTimeScale = 1f;
    private float _toastUntil;
    private float _hintUntil;
    private bool _uiLocked;      // 主菜单/暂停/子面板接管界面期间：不自动弹、不响应 G、不画自己的 OnGUI
    private bool _inlinePreview; // 角色与载具面板内嵌 3D 预览窗是否启用
    private bool _initialized;
    private bool _pendingReapply;

    // 3D 预览
    private GameObject _stageRoot;
    private GameObject _previewClone;
    private Camera _previewCam;
    private RenderTexture _previewRT;

    // UI
    private Texture2D _white;
    private Texture2D _texPanel;
    private Texture2D _texPanel2;
    private Texture2D _texPanelHover;
    private Texture2D _texSelected;
    private Texture2D _texAccent;
    private Texture2D _texAccentHover;
    private Texture2D _texAccentDim;
    private Texture2D _texBarBack;
    private Texture2D _texDarkButton;
    private GUIStyle _title;
    private GUIStyle _subtitle;
    private GUIStyle _cardNumber;
    private GUIStyle _cardNumberSel;
    private GUIStyle _cardName;
    private GUIStyle _cardNameSel;
    private GUIStyle _cardTag;
    private GUIStyle _cardMeta;
    private GUIStyle _detailName;
    private GUIStyle _detailTag;
    private GUIStyle _detailDesc;
    private GUIStyle _detailCategory;
    private GUIStyle _statLabel;
    private GUIStyle _statValue;
    private GUIStyle _tipsTitle;
    private GUIStyle _tipsLine;
    private GUIStyle _buttonPrimary;
    private GUIStyle _buttonSecondary;
    private GUIStyle _hintStyle;
    private GUIStyle _cardButton;
    private GUIStyle _cardButtonSelected;
    private bool _stylesReady;

    private static readonly Color Accent = new Color(0.28f, 0.86f, 0.76f, 1f);
    private static readonly Color TextMain = new Color(0.94f, 0.96f, 0.97f, 1f);
    private static readonly Color TextMuted = new Color(0.62f, 0.68f, 0.75f, 1f);
    private static readonly Color Warm = new Color(1.00f, 0.72f, 0.32f, 1f);

    public bool Visible { get { return _visible; } }
    public bool UiLocked { get { return _uiLocked; } }
    public bool InlinePreviewActive { get { return _inlinePreview && _previewCam != null && _previewCam.enabled; } }
    public RenderTexture PreviewTexture { get { return _previewRT; } }
    public static bool FlagDisabled { get { return HasFlag(OptOutFlag); } }
    public int SelectedIndex { get { return _selected; } }
    public int AppliedIndex { get { return _appliedIndex; } }
    public string SelectedId { get { return EntryAt(_selected) != null ? EntryAt(_selected).id : string.Empty; } }
    public string AppliedId { get { return _appliedId; } }
    public int CatalogCount { get { return _catalog != null && _catalog.vehicles != null ? _catalog.vehicles.Length : 0; } }
    public VehicleCatalogData Catalog { get { return _catalog; } }

    public VehicleEntry EntryAt(int index)
    {
        if (_catalog == null || _catalog.vehicles == null || index < 0 || index >= _catalog.vehicles.Length) return null;
        return _catalog.vehicles[index];
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasFlag(OptOutFlag)) return;
        if (Instance != null) return;
        if (FindObjectOfType<RiderController>() == null) return;
        EnsureInstance();
    }

    public static VehicleGarage EnsureInstance()
    {
        if (Instance != null) return Instance;
        VehicleGarage existing = FindObjectOfType<VehicleGarage>();
        if (existing != null) return existing;
        GameObject go = new GameObject("[VehicleGarage]");
        DontDestroyOnLoad(go);
        return go.AddComponent<VehicleGarage>();
    }

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_visible && Time.timeScale <= 0.001f) Time.timeScale = _prevTimeScale > 0f ? _prevTimeScale : 1f;
        if (_previewRT != null)
        {
            if (_previewCam != null) _previewCam.targetTexture = null;
            _previewRT.Release();
            Destroy(_previewRT);
            _previewRT = null;
        }
    }

    private IEnumerator Start()
    {
        yield return null;
        EnsureCatalog();
        _interactiveMode = !HasAutomationFlag();
        EnsureRider();
        ReapplyIfNeeded();
        _hintUntil = Time.unscaledTime + 9f;
        if (_interactiveMode && !_uiLocked && _rider != null && _visualRoot != null && CatalogCount > 0)
        {
            yield return new WaitForSecondsRealtime(0.45f);
            if (!_uiLocked && !_visible) ShowGarage();
        }
    }

    private void EnsureCatalog()
    {
        if (_catalog != null && _catalog.vehicles != null && _catalog.vehicles.Length > 0) return;
        _catalog = VehicleCatalog.Load();
    }

    private bool EnsureRider()
    {
        EnsureCatalog();
        RiderController found = _rider;
        if (found == null) found = FindObjectOfType<RiderController>();
        bool changed = false;
        if (found != _rider)
        {
            _rider = found;
            changed = true;
        }
        Transform root = null;
        if (_rider != null)
        {
            root = _rider.visualRoot;
            if (root == null)
            {
                Transform t = _rider.transform.Find("VisualRoot");
                if (t == null) t = _rider.transform.Find("Visual");
                if (t == null) t = _rider.transform.Find("Model");
                root = t;
            }
        }
        if (root != _visualRoot)
        {
            _visualRoot = root;
            changed = true;
        }
        if (changed && _rider != null && _visualRoot != null && CatalogCount > 0)
            _pendingReapply = true;
        return _rider != null && _visualRoot != null;
    }

    /// <summary>首次绑定或场景重载换到新骑手后，按已选/已存档载具重新套用（含配件与操控参数）。</summary>
    private void ReapplyIfNeeded()
    {
        if (!_pendingReapply || _rider == null || _visualRoot == null || CatalogCount == 0) return;
        _pendingReapply = false;
        int idx;
        if (!_initialized)
        {
            string saved = PlayerPrefs.GetString(PrefKey, "standard");
            idx = VehicleCatalog.IndexOfId(_catalog, saved);
            if (idx < 0) idx = 0;
            _selected = idx;
            _initialized = true;
        }
        else
        {
            idx = Mathf.Clamp(_appliedIndex, 0, CatalogCount - 1);
        }
        ApplyCurrent(idx, false, _visible);
        _toastUntil = 0f;
        _hintUntil = 0f;
        if (_visible && _previewCam != null)
        {
            _previewCam.enabled = true;
            UpdatePreview();
            _previewCam.Render();
        }
    }

    /// <summary>主菜单 / 暂停 / 子面板接管界面时锁住独立车库（不自动弹、不响应 G、不画全屏界面）。</summary>
    public void SetUiLocked(bool locked)
    {
        EnsureCatalog();
        if (_uiLocked == locked) return;
        _uiLocked = locked;
        if (locked)
        {
            if (_visible) HideGarage();
            _inlinePreview = false;
            if (_previewCam != null) _previewCam.enabled = false;
        }
        else
        {
            _inlinePreview = false;
            if (_previewCam != null && !_visible) _previewCam.enabled = false;
        }
        EnsureRider();
        ReapplyIfNeeded();
    }

    /// <summary>在「角色与载具」面板内嵌显示 3D 预览（只在 UiLocked 时可用）。</summary>
    public void SetInlinePreviewActive(bool active)
    {
        if (!_uiLocked) active = false;
        if (_inlinePreview == active && (!active || (_previewCam != null && _previewCam.enabled))) return;
        EnsureCatalog();
        EnsureRider();
        ReapplyIfNeeded();
        _inlinePreview = active;
        if (!active)
        {
            if (_previewCam != null && !_visible) _previewCam.enabled = false;
            return;
        }
        EnsurePreview();
        UpdatePreview();
        if (_previewCam != null)
        {
            _previewCam.enabled = true;
            _previewCam.Render();
        }
    }

    private void Update()
    {
        EnsureCatalog();
        if (_catalog == null) return;
        EnsureRider();
        ReapplyIfNeeded();

        if (_uiLocked)
        {
            if (_visible) HideGarage();
            return;
        }
        if (_visible)
        {
            HandleKeys();
            return;
        }

        if (Input.GetKeyDown(KeyCode.G) && _rider != null) ShowGarage();
    }

    private void HandleKeys()
    {
        int before = _selected;
        if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) _selected = 0;
        else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) _selected = 1;
        else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) _selected = 2;
        else if (Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.Keypad4)) _selected = 3;
        else if (Input.GetKeyDown(KeyCode.Alpha5) || Input.GetKeyDown(KeyCode.Keypad5)) _selected = 4;
        else if (Input.GetKeyDown(KeyCode.Alpha6) || Input.GetKeyDown(KeyCode.Keypad6)) _selected = 5;
        else if (Input.GetKeyDown(KeyCode.Alpha7) || Input.GetKeyDown(KeyCode.Keypad7)) _selected = 6;
        else if (Input.GetKeyDown(KeyCode.Alpha8) || Input.GetKeyDown(KeyCode.Keypad8)) _selected = 7;
        else if (Input.GetKeyDown(KeyCode.Alpha9) || Input.GetKeyDown(KeyCode.Keypad9)) _selected = 8;
        else if (Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.Keypad0)) _selected = 9;
        else if (Input.GetKeyDown(KeyCode.RightArrow)) _selected = (_selected + 1) % CatalogCount;
        else if (Input.GetKeyDown(KeyCode.LeftArrow)) _selected = (_selected + CatalogCount - 1) % CatalogCount;
        else if (Input.GetKeyDown(KeyCode.DownArrow)) _selected = (_selected + 2) % CatalogCount;
        else if (Input.GetKeyDown(KeyCode.UpArrow)) _selected = (_selected + CatalogCount - 2) % CatalogCount;

        if (_selected != before) SelectIndex(_selected);

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) ConfirmGarage();
        else if (Input.GetKeyDown(KeyCode.Escape)) CancelGarage();
        else if (Input.GetKeyDown(KeyCode.G)) CancelGarage();
    }

    // ---------------- 对外 API ----------------

    public void ShowGarage()
    {
        if (_catalog == null) _catalog = VehicleCatalog.Load();
        if (_uiLocked || CatalogCount == 0 || !EnsureRider()) return;
        if (_visible) return;
        _selected = _appliedIndex;
        EnsurePreview();
        _visible = true;
        _inlinePreview = false;
        _prevTimeScale = Time.timeScale > 0.001f ? Time.timeScale : 1f;
        Time.timeScale = 0f;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        if (_previewCam != null) _previewCam.enabled = true;
        UpdatePreview();
        if (_previewCam != null) _previewCam.Render();
    }

    public void HideGarage()
    {
        if (!_visible) return;
        _visible = false;
        if (_previewCam != null) _previewCam.enabled = _inlinePreview;
        Time.timeScale = _prevTimeScale > 0.001f ? _prevTimeScale : 1f;
    }

    public void CancelGarage()
    {
        _selected = _appliedIndex;
        HideGarage();
    }

    public void ConfirmGarage()
    {
        ApplySelection(_selected, true, true);
    }

    public void SelectIndex(int index)
    {
        if (CatalogCount == 0) return;
        int clamped = Mathf.Clamp(index, 0, CatalogCount - 1);
        _selected = clamped;
        UpdatePreview();
        if ((_visible || _inlinePreview) && _previewCam != null)
        {
            _previewCam.enabled = true;
            _previewCam.Render();
        }
    }

    /// <summary>供统一「角色与载具」面板切换预览（不提交）：仅移动选中项并刷新 3D 预览。</summary>
    public void PreviewSelect(int index)
    {
        if (CatalogCount == 0) return;
        int clamped = Mathf.Clamp(index, 0, CatalogCount - 1);
        _selected = clamped;
        if (!EnsurePreview())
        {
            UpdatePreview();
            return;
        }
        UpdatePreview();
        if ((_visible || _inlinePreview) && _previewCam != null)
        {
            _previewCam.enabled = true;
            _previewCam.Render();
        }
    }

    /// <summary>应用指定载具到玩家实车（persist 写 PlayerPrefs；closeGarage 是否收起界面）。返回校验是否通过。</summary>
    public bool ApplySelection(int index, bool persist, bool closeGarage)
    {
        if (CatalogCount == 0) EnsureCatalog();
        if (CatalogCount == 0) return false;
        int clamped = Mathf.Clamp(index, 0, CatalogCount - 1);
        _selected = clamped;
        _initialized = true;
        ApplyCurrent(clamped, persist, true);
        if (closeGarage) HideGarage();
        return string.IsNullOrEmpty(VerifyAppliedState(clamped));
    }

    private void ApplyCurrent(int index, bool persist, bool updatePreview)
    {
        VehicleEntry e = EntryAt(index);
        if (e == null) return;
        EnsureRider();
        if (_rider != null && _visualRoot != null)
        {
            VehicleAppearance.Apply(_visualRoot, e);
            _rider.maxSpeedKmh = e.maxSpeedKmh;
            _rider.zeroTo20Seconds = e.zeroTo20Seconds;
            _rider.brakeDistance20DryM = e.brakeDistance20DryM;
            _rider.minTurnRadiusM = e.minTurnRadiusM;
            _rider.maxLeanDeg = e.maxLeanDeg;
            _rider.wetnessFactor = e.wetnessFactor;
            _rider.batteryDrainPercentPerKm = e.batteryDrainPercentPerKm;
            Rigidbody rb = _rider.GetComponent<Rigidbody>();
            if (rb != null) rb.mass = e.massKg;
        }
        _appliedIndex = index;
        _appliedId = e.id;
        _lastAppliedName = e.name;
        _toastUntil = Time.unscaledTime + 2.8f;
        if (persist)
        {
            PlayerPrefs.SetString(PrefKey, e.id);
            PlayerPrefs.Save();
        }
        if (updatePreview) UpdatePreview();
    }

    /// <summary>核对玩家实车外观与 RiderController 参数是否与该款载具一致；空字符串表示通过。</summary>
    public string VerifyAppliedState(int index)
    {
        VehicleEntry e = EntryAt(index);
        if (e == null) return "entry_null";
        if (!EnsureRider()) return "rider_or_visual_missing";
        VehicleAppearance.SetLayerRecursive(_visualRoot.gameObject, _visualRoot.gameObject.layer);
        int bodyRenderers = CountBodyRenderers(_visualRoot);
        if (bodyRenderers == 0) return "body_material_not_found";
        if (!string.Equals(_appliedId, e.id, StringComparison.Ordinal)) return "applied_id=" + _appliedId + " expected=" + e.id;
        if (Mathf.Abs(_rider.maxSpeedKmh - e.maxSpeedKmh) > 0.01f) return "maxSpeedKmh_mismatch";
        if (Mathf.Abs(_rider.zeroTo20Seconds - e.zeroTo20Seconds) > 0.01f) return "zeroTo20Seconds_mismatch";
        if (Mathf.Abs(_rider.brakeDistance20DryM - e.brakeDistance20DryM) > 0.01f) return "brakeDistance_mismatch";
        if (Mathf.Abs(_rider.minTurnRadiusM - e.minTurnRadiusM) > 0.01f) return "minTurnRadius_mismatch";
        if (Mathf.Abs(_rider.maxLeanDeg - e.maxLeanDeg) > 0.01f) return "maxLeanDeg_mismatch";
        if (Mathf.Abs(_rider.wetnessFactor - e.wetnessFactor) > 0.01f) return "wetnessFactor_mismatch";
        if (Mathf.Abs(_rider.batteryDrainPercentPerKm - e.batteryDrainPercentPerKm) > 0.01f) return "batteryDrain_mismatch";
        Rigidbody rb = _rider.GetComponent<Rigidbody>();
        if (rb != null && Mathf.Abs(rb.mass - e.massKg) > 0.01f) return "mass_mismatch";
        if (!string.IsNullOrEmpty(e.kit) && e.kit != "standard")
        {
            if (VehicleAppearance.CountAccessoryRenderers(_visualRoot) == 0) return "accessories_missing";
        }
        Transform box = VehicleAppearance.FindDeep(_visualRoot, "Delivery_Box");
        if (box != null && box.gameObject.activeSelf != e.deliveryBox) return "delivery_box_state_mismatch";
        return string.Empty;
    }

    private static int CountBodyRenderers(Transform visualRoot)
    {
        int n = 0;
        Renderer[] rs = visualRoot.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rs.Length; i++)
        {
            if (rs[i] == null || rs[i].sharedMaterial == null) continue;
            if (rs[i].transform.IsChildOf(visualRoot.Find(VehicleAppearance.AccessoriesRootName))) continue;
            string mn = rs[i].sharedMaterial.name;
            if (mn.StartsWith("M0Art_Paint_") || mn == "EBDetail_Body") n++;
        }
        return n;
    }

    // ---------------- 3D 预览 ----------------

    private bool EnsurePreview()
    {
        if (_stageRoot != null && _previewClone != null) return true;
        if (!EnsureRider()) return false;

        if (_stageRoot == null)
        {
            _stageRoot = new GameObject("[VehicleGarageStage]");
            _stageRoot.transform.SetParent(transform, false);
            _stageRoot.transform.localPosition = new Vector3(0f, -80f, 0f);

            Material baseMat = FindBaseMaterial(_visualRoot);
            Material groundMat = VehicleAppearance.GetPreviewGround(baseMat);
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ground.name = "StageGround";
            Collider gc = ground.GetComponent<Collider>();
            if (gc != null) Destroy(gc);
            ground.transform.SetParent(_stageRoot.transform, false);
            ground.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            ground.transform.localScale = new Vector3(4.6f, 0.05f, 4.6f);
            Renderer gr = ground.GetComponent<Renderer>();
            if (gr != null && groundMat != null) gr.sharedMaterial = groundMat;
            VehicleAppearance.SetLayerRecursive(ground, PreviewLayer);

            AddPreviewLight("StageKey", new Vector3(42f, -32f, 0f), new Color(1.00f, 0.93f, 0.82f, 1f), 1.75f);
            AddPreviewLight("StageFill", new Vector3(18f, 130f, 0f), new Color(0.70f, 0.82f, 1.00f, 1f), 0.62f);
            AddPreviewLight("StageRim", new Vector3(22f, 196f, 0f), new Color(0.72f, 0.88f, 1.00f, 1f), 1.25f);
            AddPreviewLight("StageBottom", new Vector3(-70f, 20f, 0f), new Color(0.55f, 0.62f, 0.72f, 1f), 0.22f);

            _previewRT = new RenderTexture(1200, 660, 24, RenderTextureFormat.ARGB32);
            _previewRT.name = "VehicleGaragePreview";
            _previewRT.antiAliasing = 4;
            _previewRT.Create();

            GameObject camGo = new GameObject("PreviewCamera");
            camGo.transform.SetParent(_stageRoot.transform, false);
            camGo.transform.localPosition = new Vector3(1.42f, 1.00f, 3.60f);
            camGo.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, 0.80f, 0f) - camGo.transform.localPosition, Vector3.up);
            _previewCam = camGo.AddComponent<Camera>();
            _previewCam.clearFlags = CameraClearFlags.SolidColor;
            _previewCam.backgroundColor = new Color(0.115f, 0.128f, 0.148f, 1f); // 中灰蓝棚拍背景，深灰车身轮廓可读
            _previewCam.cullingMask = 1 << PreviewLayer;
            _previewCam.fieldOfView = 32f;
            _previewCam.aspect = 1200f / 660f;
            _previewCam.nearClipPlane = 0.1f;
            _previewCam.farClipPlane = 40f;
            _previewCam.allowHDR = true;
            _previewCam.allowMSAA = true;
            _previewCam.targetTexture = _previewRT;
            _previewCam.enabled = false;
        }

        if (_previewClone == null)
        {
            GameObject clone = Instantiate(_visualRoot.gameObject);
            clone.name = "PreviewVehicle";
            clone.transform.SetParent(_stageRoot.transform, false);
            clone.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            clone.transform.localRotation = Quaternion.identity;
            clone.transform.localScale = Vector3.one;
            MonoBehaviour[] behaviours = clone.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++) behaviours[i].enabled = false;
            StripRiders(clone.transform);
            _previewClone = clone;
        }
        return _previewClone != null;
    }

    private void AddPreviewLight(string name, Vector3 euler, Color color, float intensity)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(_stageRoot.transform, false);
        go.transform.localRotation = Quaternion.Euler(euler);
        Light l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.color = color;
        l.intensity = intensity;
        l.cullingMask = 1 << PreviewLayer;
        l.shadows = LightShadows.Soft;
    }

    private static void StripRiders(Transform root)
    {
        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            if (t == null || t == root) continue;
            string n = t.name;
            // 只隐藏骑手骨骼根与骑手部件，不误伤含 Rider 字样的车架/座垫零件
            if (n == "Bone_Rider" || n == "Rider" || n.StartsWith("Rider_", StringComparison.Ordinal) || n == "Helmet")
            {
                t.gameObject.SetActive(false);
            }
        }
    }

    private static Material FindBaseMaterial(Transform visualRoot)
    {
        if (visualRoot == null) return null;
        Renderer[] rs = visualRoot.GetComponentsInChildren<Renderer>(true);
        Material fallback = null;
        for (int i = 0; i < rs.Length; i++)
        {
            Material m = rs[i].sharedMaterial;
            if (m == null) continue;
            if (m.name == "EBDetail_Dark") return m;
            if (fallback == null) fallback = m;
        }
        return fallback;
    }

    private void UpdatePreview()
    {
        if (CatalogCount == 0) return;
        if (_stageRoot == null || _previewClone == null) EnsurePreview();
        if (_previewClone == null) return;
        VehicleEntry e = EntryAt(_selected);
        if (e == null) return;
        VehicleAppearance.Apply(_previewClone.transform, e);
        VehicleAppearance.SetLayerRecursive(_previewClone, PreviewLayer);
        if (_previewCam != null)
        {
            // 包围盒自适应取景：取预览体所有可见渲染器的真实包围盒 8 角点，精确算最小距离保证不裁顶/裁轮且留 16% 边距。
            Bounds b = new Bounds(Vector3.zero, Vector3.one);
            bool hasB = false;
            Renderer[] prs = _previewClone.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < prs.Length; i++)
            {
                if (prs[i] == null || !prs[i].enabled || !prs[i].gameObject.activeInHierarchy) continue;
                if (!hasB) { b = prs[i].bounds; hasB = true; } else b.Encapsulate(prs[i].bounds);
            }
            _previewCam.aspect = _previewRT != null ? (float)_previewRT.width / Mathf.Max(1, _previewRT.height) : (1200f / 660f);
            Vector3 center = hasB ? b.center : new Vector3(0f, 0.8f, 0f);
            Vector3 dir = new Vector3(1.30f, 0.58f, 2.05f).normalized; // 前侧 3/4 微俯视：同时看车把、前脸灯、侧壳与座尾
            Vector3 camRight = Vector3.Cross(Vector3.up, dir).normalized;
            Vector3 camUp = Vector3.Cross(dir, camRight).normalized;
            float tanY = Mathf.Tan(_previewCam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.88f;
            float tanX = tanY * _previewCam.aspect;
            float dist = 2.5f;
            if (hasB)
            {
                for (int ci = 0; ci < 8; ci++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((ci & 1) == 0 ? -1f : 1f, (ci & 2) == 0 ? -1f : 1f, (ci & 4) == 0 ? -1f : 1f));
                    Vector3 q = corner - center;
                    float qz = Vector3.Dot(q, dir);
                    float needY = Mathf.Abs(Vector3.Dot(q, camUp)) / Mathf.Max(0.05f, tanY) + qz;
                    float needX = Mathf.Abs(Vector3.Dot(q, camRight)) / Mathf.Max(0.05f, tanX) + qz;
                    dist = Mathf.Max(dist, Mathf.Max(needY, needX));
                }
            }
            Vector3 localCam = _stageRoot.transform.InverseTransformPoint(center + dir * dist);
            _previewCam.transform.localPosition = localCam;
            _previewCam.transform.localRotation = Quaternion.LookRotation(_stageRoot.transform.InverseTransformDirection(-dir), Vector3.up);
        }
    }

    // ---------------- OnGUI ----------------

    private Rect R(float x, float y, float w, float h)
    {
        float s = Mathf.Min(Screen.width / 1600f, Screen.height / 900f);
        float ox = (Screen.width - 1600f * s) * 0.5f;
        float oy = (Screen.height - 900f * s) * 0.5f;
        return new Rect(ox + x * s, oy + y * s, w * s, h * s);
    }

    private float U(float v)
    {
        return v * Mathf.Min(Screen.width / 1600f, Screen.height / 900f);
    }

    private void OnGUI()
    {
        if (_uiLocked || _catalog == null || CatalogCount == 0) return;
        EnsureStyles();
        GUI.depth = -950;

        if (!_visible)
        {
            if (!_interactiveMode) return;
            float now = Time.unscaledTime;
            if (now < _toastUntil && !string.IsNullOrEmpty(_lastAppliedName))
            {
                float a = Mathf.Clamp01((_toastUntil - now) / 0.5f);
                Rect tr = R(560f, 26f, 480f, 46f);
                Fill(tr, new Color(0.03f, 0.05f, 0.06f, 0.88f * a));
                Fill(R(560f, 26f, 4f, 46f), new Color(Accent.r, Accent.g, Accent.b, a));
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, a);
                GUI.Label(R(578f, 26f, 450f, 46f), "已换上：" + _lastAppliedName, _hintStyle);
                GUI.color = prev;
            }
            else if (now < _hintUntil)
            {
                float a = Mathf.Clamp01((_hintUntil - now) / 0.8f);
                Rect hr = R(620f, 26f, 360f, 44f);
                Fill(hr, new Color(0.03f, 0.05f, 0.06f, 0.82f * a));
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, a);
                GUI.Label(R(620f, 26f, 360f, 44f), "按 G 打开车库 · 10 款载具可选", _hintStyle);
                GUI.color = prev;
            }
            return;
        }

        // 全屏压暗
        Fill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.016f, 0.020f, 0.027f, 0.992f));
        Fill(R(0f, 0f, 1600f, 4f), Accent);

        GUI.Label(R(54f, 26f, 700f, 56f), "电鸡车库", _title);
        GUI.Label(R(56f, 78f, 1100f, 26f), "10 款合规座驾 · 最高 25 km/h · 数字键 1–0 / 鼠标点选 · 回车出发 · G 或 Esc 取消", _subtitle);

        // 左侧：10 张卡片（5 行 × 2 列）
        const float cardX = 54f;
        const float cardY = 120f;
        const float cardW = 268f;
        const float cardH = 104f;
        const float gapX = 14f;
        const float gapY = 10f;
        for (int i = 0; i < CatalogCount; i++)
        {
            VehicleEntry e = EntryAt(i);
            int col = i % 2;
            int row = i / 2;
            Rect card = R(cardX + col * (cardW + gapX), cardY + row * (cardH + gapY), cardW, cardH);
            GUIStyle btn = i == _selected ? _cardButtonSelected : _cardButton;
            if (GUI.Button(card, GUIContent.none, btn)) SelectIndex(i);
            bool sel = i == _selected;
            Color prev = GUI.contentColor;
            if (sel)
            {
                Fill(R(cardX + col * (cardW + gapX), cardY + row * (cardH + gapY), 4f, cardH), Accent);
            }
            GUI.Label(R(cardX + col * (cardW + gapX) + 16f, cardY + row * (cardH + gapY) + 14f, 46f, 34f),
                (i + 1).ToString("00"), sel ? _cardNumberSel : _cardNumber);
            GUI.Label(R(cardX + col * (cardW + gapX) + 64f, cardY + row * (cardH + gapY) + 12f, 196f, 28f),
                e.shortName + " · " + e.category, sel ? _cardNameSel : _cardName);
            GUI.Label(R(cardX + col * (cardW + gapX) + 64f, cardY + row * (cardH + gapY) + 42f, 198f, 22f),
                e.tag, _cardTag);
            GUI.Label(R(cardX + col * (cardW + gapX) + 64f, cardY + row * (cardH + gapY) + 70f, 200f, 22f),
                string.Format("{0:0} km/h · {1:0} km · {2:0} kg", e.maxSpeedKmh, e.RangeKm, e.massKg), _cardMeta);
            GUI.contentColor = prev;
        }

        // 左下方：玩法说明
        float tipsY = cardY + 5f * (cardH + gapY) + 16f;
        Fill(R(cardX, tipsY, 550f, 172f), new Color(0.075f, 0.090f, 0.112f, 0.94f));
        Fill(R(cardX, tipsY, 4f, 172f), new Color(Accent.r, Accent.g, Accent.b, 0.75f));
        GUI.Label(R(cardX + 22f, tipsY + 14f, 500f, 28f), "挑车小贴士", _tipsTitle);
        GUI.Label(R(cardX + 22f, tipsY + 48f, 512f, 24f), "· 全部合规，不改限速；差别在加速、制动、车重、续航与雨天稳定。", _tipsLine);
        GUI.Label(R(cardX + 22f, tipsY + 76f, 512f, 24f), "· 外卖版自带保温箱，长续航版带双电池包，雨棚版雨天少淋雨但怕侧风。", _tipsLine);
        GUI.Label(R(cardX + 22f, tipsY + 104f, 512f, 24f), "· 选中会立刻应用到实车；确认后写入存档，下次启动仍然骑它。", _tipsLine);
        GUI.Label(R(cardX + 22f, tipsY + 132f, 512f, 24f), "· 游戏中随时按 G 回来换车；当前座驾：" + (_lastAppliedName ?? string.Empty), _tipsLine);

        // 右侧：3D 预览 + 名称 + 参数
        VehicleEntry selE = EntryAt(_selected);
        if (selE == null) return;

        Fill(R(638f, 112f, 908f, 500f), new Color(0.045f, 0.055f, 0.070f, 0.98f));
        Fill(R(638f, 112f, 908f, 2f), new Color(Accent.r, Accent.g, Accent.b, 0.55f));
        if (_previewRT != null)
        {
            Rect rtRect = R(650f, 120f, 884f, 484f);
            GUI.DrawTexture(rtRect, _previewRT, ScaleMode.ScaleToFit, false);
        }
        else
        {
            GUI.Label(R(700f, 340f, 700f, 40f), "正在准备 3D 预览…", _subtitle);
        }

        // 名称区
        Color prevC = GUI.contentColor;
        float nx = 646f;
        Fill(R(nx, 630f, 5f, 70f), Accent);
        GUI.Label(R(nx + 18f, 622f, 760f, 44f), string.Format("{0:00}  {1}", _selected + 1, selE.name), _detailName);
        GUI.Label(R(nx + 18f, 666f, 880f, 24f), selE.category + "  ·  " + selE.tag, _detailTag);
        GUI.Label(R(nx + 18f, 692f, 892f, 24f), selE.description, _detailDesc);
        GUI.contentColor = prevC;

        // 六项参数条（2 列 × 3 行）
        float range01 = Mathf.Clamp01(selE.RangeKm / 30f);
        float speed01 = Mathf.Clamp01(selE.maxSpeedKmh / 25f);
        float accel01 = Mathf.Clamp01((5.8f - selE.zeroTo20Seconds) / 2.0f);
        float mass01 = Mathf.Clamp01(selE.massKg / 130f);
        float brake01 = Mathf.Clamp01((5.0f - selE.brakeDistance20DryM) / 2.0f);
        float wet01 = Mathf.Clamp01((1.35f - selE.wetnessFactor) / 0.55f);
        DrawStat(646f, 724f, 420f, "极速", string.Format("{0:0} km/h", selE.maxSpeedKmh), speed01, Accent);
        DrawStat(646f, 758f, 420f, "0–20 加速", string.Format("{0:0.00} s", selE.zeroTo20Seconds), accel01, Accent);
        DrawStat(646f, 792f, 420f, "满电续航", string.Format("{0:0} km", selE.RangeKm), range01, Warm);
        DrawStat(1090f, 724f, 446f, "整车质量", string.Format("{0:0} kg", selE.massKg), mass01, new Color(0.55f, 0.72f, 0.95f, 1f));
        DrawStat(1090f, 758f, 446f, "干地制动 20–0", string.Format("{0:0.00} m", selE.brakeDistance20DryM), brake01, Accent);
        DrawStat(1090f, 792f, 446f, "雨天适应", string.Format("{0:0}%", 100f / Mathf.Max(0.5f, selE.wetnessFactor)), wet01, new Color(0.55f, 0.85f, 0.98f, 1f));

        // 按钮
        if (GUI.Button(R(646f, 836f, 268f, 48f), "选它出发  Enter", _buttonPrimary))
        {
            ConfirmGarage();
        }
        if (GUI.Button(R(928f, 836f, 180f, 48f), "再看看  Esc", _buttonSecondary))
        {
            CancelGarage();
        }
        GUI.Label(R(1124f, 848f, 420f, 26f), "左/右/上/下方向键也能切换", _tipsLine);
    }

    private void DrawStat(float x, float y, float w, string label, string value, float fill01, Color barColor)
    {
        GUI.Label(R(x, y, w * 0.6f, 20f), label, _statLabel);
        Rect vr = R(x + w * 0.45f, y, w * 0.55f, 20f);
        GUIStyle right = _statValue;
        Color prev = GUI.contentColor;
        GUI.Label(vr, value, right);
        GUI.contentColor = prev;
        Fill(R(x, y + 24f, w, 5f), new Color(0.15f, 0.18f, 0.23f, 1f));
        Fill(R(x, y + 24f, w * Mathf.Clamp01(fill01), 5f), barColor);
    }

    private void Fill(Rect r, Color c)
    {
        Color prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, _white);
        GUI.color = prev;
    }

    private void EnsureStyles()
    {
        if (_stylesReady) return;
        _stylesReady = true;
        _white = MakeTex(Color.white);
        _texPanel = MakeTex(new Color(0.055f, 0.068f, 0.088f, 0.96f));
        _texPanel2 = MakeTex(new Color(0.080f, 0.098f, 0.125f, 0.98f));
        _texPanelHover = MakeTex(new Color(0.120f, 0.145f, 0.180f, 1f));
        _texSelected = MakeTex(new Color(0.075f, 0.155f, 0.160f, 1f));
        _texAccent = MakeTex(new Color(0.26f, 0.84f, 0.74f, 1f));
        _texAccentHover = MakeTex(new Color(0.36f, 0.94f, 0.84f, 1f));
        _texAccentDim = MakeTex(new Color(0.20f, 0.64f, 0.58f, 1f));
        _texBarBack = MakeTex(new Color(0.15f, 0.18f, 0.23f, 1f));
        _texDarkButton = MakeTex(new Color(0.10f, 0.12f, 0.15f, 1f));

        Font font = RuntimeFont.GetDisplay();
        _title = MakeLabel(font, 42, TextMain, FontStyle.Bold, TextAnchor.MiddleLeft);
        _subtitle = MakeLabel(font, 15, TextMuted, FontStyle.Normal, TextAnchor.MiddleLeft);
        _cardNumber = MakeLabel(font, 28, new Color(0.42f, 0.48f, 0.56f, 1f), FontStyle.Bold, TextAnchor.MiddleLeft);
        _cardNumberSel = MakeLabel(font, 28, Accent, FontStyle.Bold, TextAnchor.MiddleLeft);
        _cardName = MakeLabel(font, 19, TextMain, FontStyle.Normal, TextAnchor.MiddleLeft);
        _cardNameSel = MakeLabel(font, 19, Color.white, FontStyle.Bold, TextAnchor.MiddleLeft);
        _cardTag = MakeLabel(font, 14, Accent, FontStyle.Normal, TextAnchor.MiddleLeft);
        _cardMeta = MakeLabel(font, 13, TextMuted, FontStyle.Normal, TextAnchor.MiddleLeft);
        _detailName = MakeLabel(font, 32, TextMain, FontStyle.Bold, TextAnchor.MiddleLeft);
        _detailTag = MakeLabel(font, 15, Accent, FontStyle.Normal, TextAnchor.MiddleLeft);
        _detailDesc = MakeLabel(font, 15, TextMuted, FontStyle.Normal, TextAnchor.MiddleLeft);
        _detailCategory = MakeLabel(font, 14, TextMuted, FontStyle.Normal, TextAnchor.MiddleLeft);
        _statLabel = MakeLabel(font, 14, TextMuted, FontStyle.Normal, TextAnchor.MiddleLeft);
        _statValue = MakeLabel(font, 15, TextMain, FontStyle.Bold, TextAnchor.MiddleRight);
        _tipsTitle = MakeLabel(font, 19, TextMain, FontStyle.Bold, TextAnchor.MiddleLeft);
        _tipsLine = MakeLabel(font, 14, TextMuted, FontStyle.Normal, TextAnchor.MiddleLeft);
        _hintStyle = MakeLabel(font, 18, TextMain, FontStyle.Bold, TextAnchor.MiddleCenter);

        _buttonPrimary = new GUIStyle();
        _buttonPrimary.font = font;
        _buttonPrimary.fontSize = Mathf.RoundToInt(U(20f));
        _buttonPrimary.fontStyle = FontStyle.Bold;
        _buttonPrimary.alignment = TextAnchor.MiddleCenter;
        _buttonPrimary.normal.background = _texAccent;
        _buttonPrimary.hover.background = _texAccentHover;
        _buttonPrimary.active.background = _texAccentDim;
        _buttonPrimary.normal.textColor = new Color(0.02f, 0.07f, 0.07f, 1f);
        _buttonPrimary.hover.textColor = new Color(0.02f, 0.07f, 0.07f, 1f);
        _buttonPrimary.active.textColor = new Color(0.02f, 0.07f, 0.07f, 1f);

        _buttonSecondary = new GUIStyle(_buttonPrimary);
        _buttonSecondary.fontSize = Mathf.RoundToInt(U(17f));
        _buttonSecondary.normal.background = _texPanel2;
        _buttonSecondary.hover.background = _texPanelHover;
        _buttonSecondary.active.background = _texDarkButton;
        _buttonSecondary.normal.textColor = TextMain;
        _buttonSecondary.hover.textColor = Color.white;
        _buttonSecondary.active.textColor = TextMain;

        _cardButton = new GUIStyle();
        _cardButton.normal.background = _texPanel2;
        _cardButton.hover.background = _texPanelHover;
        _cardButton.active.background = _texSelected;
        _cardButton.border = new RectOffset(0, 0, 0, 0);

        _cardButtonSelected = new GUIStyle();
        _cardButtonSelected.normal.background = _texSelected;
        _cardButtonSelected.hover.background = _texSelected;
        _cardButtonSelected.active.background = _texSelected;
        _cardButtonSelected.border = new RectOffset(0, 0, 0, 0);
    }

    private Texture2D MakeTex(Color c)
    {
        Texture2D t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        t.SetPixel(0, 0, c);
        t.Apply();
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }

    private GUIStyle MakeLabel(Font font, int size, Color color, FontStyle fs, TextAnchor anchor)
    {
        GUIStyle s = new GUIStyle();
        s.font = font;
        s.fontSize = Mathf.Max(8, Mathf.RoundToInt(size * U(1f)));
        s.fontStyle = fs;
        s.alignment = anchor;
        s.normal.textColor = color;
        s.wordWrap = false;
        s.clipping = TextClipping.Overflow;
        s.richText = false;
        return s;
    }

    // ---------------- 命令行 ----------------

    private static bool HasFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == flag) return true;
        }
        return false;
    }

    private static bool HasAutomationFlag()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        string[] prefixes = { "-garage-evidence", "-batchmode", "-nographics", "-m0-", "-city", "-p9", "-winp", "-autom", "-tour", "-probe", "-shot", "-soak", "-test", "-benchmark", "-climate", "-quality" };
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.IsNullOrEmpty(a)) continue;
            for (int k = 0; k < prefixes.Length; k++)
            {
                if (a.StartsWith(prefixes[k], StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        return false;
    }
}