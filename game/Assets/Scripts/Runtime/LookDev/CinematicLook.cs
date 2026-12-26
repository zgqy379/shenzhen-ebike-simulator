using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// 城市黄昏 · 湿路电影感画质层（M0 Look-Dev）。
///
/// 设计意图：不改场景 YAML、不改既有 M0_* 材质资产，运行时统一叠加一层"电影感"，
/// 让 M0Demo / M1_Segment / S3MainRoad 以及 Windows / WebGL 构建都自动获得同一套观感：
///   1) HDRI 全景天空盒 + 环境光/反射来自天空（替掉纯色黑天）；
///   2) URP 后期 Volume（ACES 色调映射、Bloom、对比/饱和、白平衡、青橙分离色调、暗角、胶片颗粒）；
///   3) 主光/补光重调（低角度暖色夕阳 + 冷色补光 + 暖紫雾）；
///   4) 程序化 M0_* 材质替换为 CC0 扫描材质（道路/人行道/建筑）；
///   5) 建筑立面叠加自发光窗灯贴图（黄昏万家灯火）；
///   6) 电鸡尾灯改成红色自发光（配合 Bloom 出光晕）；
///   7) 反射探针按天空盒重抓（湿路面反射里能看到天空与灯光）。
///
/// 参数全部来自 Resources/LookDev/LookDevProfile.asset（由 M0LookDevSetup 生成）。
/// 可用启动参数 -m0-lookdev-off 关闭（A/B 对照用）；编辑器探针可通过 AutoInstallSuppressed 抑制自动安装。
/// </summary>
[DefaultExecutionOrder(-40)]
public sealed class CinematicLook : MonoBehaviour
{
    public const string ProfileResourcePath = "LookDev/LookDevProfile";
    public const string OffCommandLineArg = "-m0-lookdev-off";

    /// <summary>关闭后不再自动安装/应用（探针与 A/B 对照用）。</summary>
    public static bool Enabled = true;

    /// <summary>探针在编辑器 Play 前设为 true，避免自动安装干扰"升级前"基线截图。</summary>
    public static bool AutoInstallSuppressed = false;

    public static CinematicLook Instance { get; private set; }

    public bool Applied { get; private set; }
    public string LastStatus { get; private set; } = "not-applied";
    public LookDevProfile Profile { get; private set; }

    // ---- 还原用的现场备份 ----
    private bool _backedUp;
    private Material _oldSkybox;
    private AmbientMode _oldAmbientMode;
    private Color _oldAmbientLight;
    private float _oldAmbientIntensity;
    private DefaultReflectionMode _oldReflectionMode;
    private Texture _oldCustomReflection;
    private float _oldReflectionIntensity;
    private bool _oldFog;
    private FogMode _oldFogMode;
    private float _oldFogDensity;
    private Color _oldFogColor;

    private Light _sun;
    private Light _fill;
    private Quaternion _oldSunRotation;
    private Color _oldSunColor;
    private float _oldSunIntensity;
    private Color _oldFillColor;
    private float _oldFillIntensity;

    private Camera _camera;
    private CameraClearFlags _oldCameraClearFlags;
    private Color _oldCameraBackground;
    private bool _hadCameraData;
    private bool _oldCameraPost;

    private GameObject _volumeGo;
    private readonly List<RendererBackup> _rendererBackups = new List<RendererBackup>();
    private readonly List<Material> _runtimeMaterials = new List<Material>();
    private readonly List<ReflectionProbe> _probes = new List<ReflectionProbe>();
    private readonly List<ReflectionProbeClearFlags> _oldProbeClearFlags = new List<ReflectionProbeClearFlags>();
    private readonly List<GameObject> _lightPools = new List<GameObject>();
    private GameObject _batchedPoolGo;
    private Material _poolMat;

    private struct RendererBackup
    {
        public Renderer renderer;
        public Material[] materials;
    }

    // ---------------- 生命周期与自动安装 ----------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!Enabled || AutoInstallSuppressed) return;
        if (HasCommandLineArg(OffCommandLineArg)) return;
#if UNITY_EDITOR
        // 编辑器画质探针：进入 Play 前就打好招呼，不自动安装，先拍"升级前"。
        if (UnityEditor.SessionState.GetBool("M0LookDevProbe.Active", false)) return;
#endif
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        EnsureInScene();
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!Enabled || AutoInstallSuppressed) return;
        if (HasCommandLineArg(OffCommandLineArg)) return;
        EnsureInScene();
    }

    private static void EnsureInScene()
    {
        if (FindObjectOfType<CinematicLook>() != null) return;
        GameObject go = new GameObject("M0_CinematicLook");
        go.AddComponent<CinematicLook>();
    }

    /// <summary>找到现有实例，没有就建一个并应用。</summary>
    public static CinematicLook Ensure()
    {
        CinematicLook existing = FindObjectOfType<CinematicLook>();
        if (existing == null)
        {
            GameObject go = new GameObject("M0_CinematicLook");
            existing = go.AddComponent<CinematicLook>();
        }
        if (!existing.Applied) existing.Apply();
        return existing;
    }

    public static bool HasCommandLineArg(string arg)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], arg, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private void Awake()
    {
        Instance = this;
        if (Enabled) Apply();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------- 应用 / 还原 ----------------

    public bool Apply()
    {
        if (Applied) return true;
        if (Profile == null) Profile = Resources.Load<LookDevProfile>(ProfileResourcePath);
        if (Profile == null)
        {
            LastStatus = "profile-missing";
            Debug.LogWarning("[CinematicLook] 找不到画质配置 Resources/" + ProfileResourcePath);
            return false;
        }

        BackupScene();

        // 1) 天空与环境
        if (Profile.skyboxMaterial != null)
        {
            RenderSettings.skybox = Profile.skyboxMaterial;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = Profile.ambientIntensity;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = Profile.reflectionIntensity;
        }
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = Profile.fogDensity;
        RenderSettings.fogColor = Profile.fogColor;

        // 2) 主光 / 补光
        if (_sun != null)
        {
            _sun.transform.rotation = Quaternion.Euler(Profile.sunEuler);
            _sun.color = Profile.sunColor;
            _sun.intensity = Profile.sunIntensity;
        }
        if (_fill != null)
        {
            _fill.color = Profile.fillColor;
            _fill.intensity = Profile.fillIntensity;
        }

        // 3) 后期 Volume（全局）
        if (Profile.volumeProfile != null)
        {
            _volumeGo = new GameObject("M0_LookDevVolume");
            _volumeGo.layer = 0;
            Volume volume = _volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.weight = 1f;
            volume.sharedProfile = Profile.volumeProfile;
        }

        // 4) 相机：天空盒清屏 + 打开后期
        if (_camera != null)
        {
            _camera.clearFlags = CameraClearFlags.Skybox;
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                UniversalAdditionalCameraData data = _camera.GetUniversalAdditionalCameraData();
                if (data != null) data.renderPostProcessing = true;
            }
        }

        // 5) 材质升级
        int swapped = SwapMaterials();

        // 6) 建筑窗灯
        int windows = ApplyWindowEmission();

        // 7) 尾灯
        int tails = ApplyTailLights();

        // 8) 环境光探针 + 反射探针重抓
        DynamicGI.UpdateEnvironment();
        int probes = RefreshProbes();

        // W3 修复（桌面 D3D/Vulkan）：M0Art 材质资产的 enableInstancing=0（56 个），重复网格（AI 车流/店铺道具）
        // 开启 GPU Instancing 后同一二进制 A/B 实测稳态 dc 中位 585→539，>600 样本 5.9%→4.5%。
        // 2026-12-23 GLES3 修复：OpenGL 系后端受 256 顶点 uniform 向量上限约束，实例矩阵+SH 数组叠加必超上限导致白屏，
        // 统一交由 GpuInstancingPolicy 判定（GL 后端关闭实例化并改走 SRP Batcher，同时清掉资产预置的 enableInstancing）。
        {
            bool allowInst = GpuInstancingPolicy.Enabled;
            HashSet<Material> seen = new HashSet<Material>();
            MeshRenderer[] all = FindObjectsOfType<MeshRenderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Material[] mats = all[i].sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    if (mats[j] != null && seen.Add(mats[j])) mats[j].enableInstancing = allowInst;
                }
            }
            int cleaned = allowInst ? 0 : GpuInstancingPolicy.ForceDisableLoadedMaterials();
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                allowInst
                    ? "[CinematicLook] W3 instancing enabled for {0} materials (api={1})"
                    : "[CinematicLook] W3 instancing disabled by GpuInstancingPolicy for {0} materials, extraCleaned={2} (api={1}, using SRP Batcher)",
                seen.Count, SystemInfo.graphicsDeviceType, cleaned));
        }

        // 9) 地面光斑（fake light，需求 9.3）：路灯 + 店招溢光，城区夜灯火通明
        int pools = ApplyLightPools();

        Applied = true;
        LastStatus = string.Format(
            "applied(skybox={0}, volume={1}, post={2}, mats={3}, windows={4}, tails={5}, probes={6}, pools={7})",
            RenderSettings.skybox != null,
            Profile.volumeProfile != null,
            _camera != null && _camera.clearFlags == CameraClearFlags.Skybox,
            swapped, windows, tails, probes, pools);
        Debug.Log("[CinematicLook] " + LastStatus);
        return true;
    }

    public void Revert()
    {
        if (!Applied && !_backedUp) return;

        for (int i = 0; i < _rendererBackups.Count; i++)
        {
            if (_rendererBackups[i].renderer != null) _rendererBackups[i].renderer.sharedMaterials = _rendererBackups[i].materials;
        }
        _rendererBackups.Clear();

        for (int i = 0; i < _runtimeMaterials.Count; i++)
        {
            if (_runtimeMaterials[i] != null) Destroy(_runtimeMaterials[i]);
        }
        _runtimeMaterials.Clear();

        for (int i = 0; i < _lightPools.Count; i++) if (_lightPools[i] != null) Destroy(_lightPools[i]);
        _lightPools.Clear();
        if (_batchedPoolGo != null) { Destroy(_batchedPoolGo); _batchedPoolGo = null; }
        if (_poolMat != null) { Destroy(_poolMat); _poolMat = null; }

        if (_volumeGo != null) Destroy(_volumeGo);
        _volumeGo = null;

        for (int i = 0; i < _probes.Count; i++)
        {
            if (_probes[i] != null && i < _oldProbeClearFlags.Count) _probes[i].clearFlags = _oldProbeClearFlags[i];
        }
        _probes.Clear();
        _oldProbeClearFlags.Clear();

        RenderSettings.skybox = _oldSkybox;
        RenderSettings.ambientMode = _oldAmbientMode;
        RenderSettings.ambientLight = _oldAmbientLight;
        RenderSettings.ambientIntensity = _oldAmbientIntensity;
        RenderSettings.defaultReflectionMode = _oldReflectionMode;
        RenderSettings.customReflectionTexture = _oldCustomReflection;
        RenderSettings.reflectionIntensity = _oldReflectionIntensity;
        RenderSettings.fog = _oldFog;
        RenderSettings.fogMode = _oldFogMode;
        RenderSettings.fogDensity = _oldFogDensity;
        RenderSettings.fogColor = _oldFogColor;

        if (_sun != null)
        {
            _sun.transform.rotation = _oldSunRotation;
            _sun.color = _oldSunColor;
            _sun.intensity = _oldSunIntensity;
        }
        if (_fill != null)
        {
            _fill.color = _oldFillColor;
            _fill.intensity = _oldFillIntensity;
        }
        if (_camera != null)
        {
            _camera.clearFlags = _oldCameraClearFlags;
            _camera.backgroundColor = _oldCameraBackground;
            if (_hadCameraData && GraphicsSettings.currentRenderPipeline != null)
            {
                UniversalAdditionalCameraData data = _camera.GetUniversalAdditionalCameraData();
                if (data != null) data.renderPostProcessing = _oldCameraPost;
            }
        }

        DynamicGI.UpdateEnvironment();
        Applied = false;
        _backedUp = false;
        LastStatus = "reverted";
        Debug.Log("[CinematicLook] reverted");
    }

    // ---------------- 内部步骤 ----------------

    private void BackupScene()
    {
        if (_backedUp) return;
        _backedUp = true;

        _oldSkybox = RenderSettings.skybox;
        _oldAmbientMode = RenderSettings.ambientMode;
        _oldAmbientLight = RenderSettings.ambientLight;
        _oldAmbientIntensity = RenderSettings.ambientIntensity;
        _oldReflectionMode = RenderSettings.defaultReflectionMode;
        _oldCustomReflection = RenderSettings.customReflectionTexture;
        _oldReflectionIntensity = RenderSettings.reflectionIntensity;
        _oldFog = RenderSettings.fog;
        _oldFogMode = RenderSettings.fogMode;
        _oldFogDensity = RenderSettings.fogDensity;
        _oldFogColor = RenderSettings.fogColor;

        Light[] lights = FindObjectsOfType<Light>(true);
        Light brightest = null;
        for (int i = 0; i < lights.Length; i++)
        {
            Light l = lights[i];
            if (l == null || l.type != LightType.Directional) continue;
            string n = l.gameObject.name;
            if (_sun == null && n.IndexOf("Sun", StringComparison.OrdinalIgnoreCase) >= 0) _sun = l;
            else if (_fill == null && n.IndexOf("Fill", StringComparison.OrdinalIgnoreCase) >= 0) _fill = l;
            if (brightest == null || l.intensity > brightest.intensity) brightest = l;
        }
        if (_sun == null) _sun = brightest;
        if (_sun != null)
        {
            _oldSunRotation = _sun.transform.rotation;
            _oldSunColor = _sun.color;
            _oldSunIntensity = _sun.intensity;
        }
        if (_fill != null)
        {
            _oldFillColor = _fill.color;
            _oldFillIntensity = _fill.intensity;
        }

        _camera = Camera.main != null ? Camera.main : FindObjectOfType<Camera>();
        if (_camera != null)
        {
            _oldCameraClearFlags = _camera.clearFlags;
            _oldCameraBackground = _camera.backgroundColor;
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                UniversalAdditionalCameraData data = _camera.GetUniversalAdditionalCameraData();
                _hadCameraData = data != null;
                if (data != null) _oldCameraPost = data.renderPostProcessing;
            }
        }
    }

    private void RecordRenderer(Renderer r)
    {
        for (int i = 0; i < _rendererBackups.Count; i++)
        {
            if (_rendererBackups[i].renderer == r) return;
        }
        _rendererBackups.Add(new RendererBackup { renderer = r, materials = r.sharedMaterials });
    }

    private int SwapMaterials()
    {
        Dictionary<string, Material> map = new Dictionary<string, Material>();
        AddMap(map, "M0_RoadWet", Profile.roadMaterial);
        AddMap(map, "M0_Sidewalk", Profile.sidewalkMaterial);
        AddMap(map, "M0_BuildingA", Profile.buildingAMaterial);
        AddMap(map, "M0_BuildingB", Profile.buildingBMaterial);
        AddMap(map, "M0_BuildingC", Profile.buildingCMaterial);

        int count = 0;
        MeshRenderer[] renderers = FindObjectsOfType<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer r = renderers[i];
            if (r == null || r.sharedMaterial == null) continue;
            Material dst;
            if (!map.TryGetValue(r.sharedMaterial.name, out dst) || dst == null) continue;
            RecordRenderer(r);
            r.sharedMaterial = dst;
            count++;
        }
        return count;
    }

    private static void AddMap(Dictionary<string, Material> map, string sourceName, Material target)
    {
        if (target != null) map[sourceName] = target;
    }

    private int ApplyWindowEmission()
    {
        if (Profile.windowEmissionMap == null) return 0;
        // W3 诊断开关：用于同一二进制内 A/B 定位 dc 增量来源，默认不影响既有行为。
        if (HasCommandLineArg("-cin-no-windows")) return 0;

        HashSet<string> buildingNames = new HashSet<string> { "M0_BuildingA", "M0_BuildingB", "M0_BuildingC", "M0Art_WallConcrete" };
        if (Profile.buildingAMaterial != null) buildingNames.Add(Profile.buildingAMaterial.name);
        if (Profile.buildingBMaterial != null) buildingNames.Add(Profile.buildingBMaterial.name);
        if (Profile.buildingCMaterial != null) buildingNames.Add(Profile.buildingCMaterial.name);

        Dictionary<Material, Material> lit = new Dictionary<Material, Material>();
        int count = 0;
        MeshRenderer[] renderers = FindObjectsOfType<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer r = renderers[i];
            if (r == null) continue;
            Material cur = r.sharedMaterial;
            if (cur == null || !buildingNames.Contains(cur.name)) continue;

            Material m;
            if (!lit.TryGetValue(cur, out m))
            {
                m = new Material(cur);
                m.name = cur.name + "_WindowLit";
                m.SetTexture("_EmissionMap", Profile.windowEmissionMap);
                m.SetColor("_EmissionColor", Profile.windowEmissionColor);
                m.EnableKeyword("_EMISSION");
                // W3 诊断开关：验证 RealtimeEmissive 标记是否触发额外 GI/probe 绘制。
                if (!HasCommandLineArg("-cin-no-gi-flag"))
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                _runtimeMaterials.Add(m);
                lit[cur] = m;
            }
            RecordRenderer(r);
            r.sharedMaterial = m;
            count++;
        }
        return count;
    }

    private int ApplyTailLights()
    {
        if (Profile.tailLightMaterial == null) return 0;
        int count = 0;
        MeshRenderer[] renderers = FindObjectsOfType<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer r = renderers[i];
            if (r == null) continue;
            if (!string.Equals(r.gameObject.name, "Tail", StringComparison.Ordinal)) continue;
            RecordRenderer(r);
            r.sharedMaterial = Profile.tailLightMaterial;
            count++;
        }
        return count;
    }

    private int ApplyLightPools()
    {
        Shader sh = Shader.Find("SZDQ/LightPool");
        if (sh == null) return 0;
        if (_poolMat == null) _poolMat = new Material(sh);
        for (int i = 0; i < _lightPools.Count; i++) if (_lightPools[i] != null) Destroy(_lightPools[i]);
        _lightPools.Clear();
        if (_batchedPoolGo != null) { Destroy(_batchedPoolGo); _batchedPoolGo = null; }
        float spacing = 200f / 9f;
        for (int i = 0; i < 8; i++)
        {
            float z = spacing * (i + 1);
            if (Mathf.Abs(z - 100f) < 15f) z += 6f;
            // 城区双侧路灯：右側真实灯头 + 左側补光池，覆盖非机动车道与部分机动车道
            SpawnPool(new Vector3(4.95f, 0.03f, z), new Vector3(11f, 11f, 1f), new Color(1f, 0.85f, 0.6f), 0.95f);
            SpawnPool(new Vector3(-4.95f, 0.03f, z), new Vector3(10f, 10f, 1f), new Color(1f, 0.88f, 0.66f), 0.75f);
        }
        SpawnPool(new Vector3(-7.2f, 0.03f, 100f), new Vector3(5f, 200f, 1f), new Color(0.9f, 0.95f, 1f), 0.35f);
        SpawnPool(new Vector3(7.2f, 0.03f, 100f), new Vector3(5f, 200f, 1f), new Color(1f, 0.9f, 0.75f), 0.35f);
        BatchLightPools(sh);
        // 返回逻辑光池数量（18），保持既有契约（外部门禁 pools>=18 检查光池系统已启用而非单 mesh 批次数）
        return _lightPools.Count;
    }

    // 2026-12-26 流畅档 DC 优化：18 个光池逻辑对象保留（_lightPools.Count==18），渲染合并为 1 个网格 1 次 DrawCall。
    // 逐顶点 color 预乘 tint*intensity，fragment 径向衰减公式与原 LightPool.shader 完全一致；原 quad 仅关闭 Renderer.enabled。
    private void BatchLightPools(Shader baseShader)
    {
        Shader bsh = Shader.Find("SZDQ/LightPoolBatch");
        if (bsh == null || !bsh.isSupported || _lightPools.Count == 0) return; // 缺 shader 时保持原 18 个 quad 照常工作
        List<Vector3> verts = new List<Vector3>(_lightPools.Count * 4);
        List<Vector2> uvs = new List<Vector2>(_lightPools.Count * 4);
        List<Color> cols = new List<Color>(_lightPools.Count * 4);
        List<int> tris = new List<int>(_lightPools.Count * 6);
        for (int i = 0; i < _lightPools.Count; i++)
        {
            GameObject q = _lightPools[i];
            if (q == null) continue;
            Vector3 p = q.transform.position;
            Vector3 s = q.transform.localScale; // local X -> world X, local Y -> world -Z（Euler(-90,0,0)）
            float hx = s.x * 0.5f, hz = s.y * 0.5f;
            int b = verts.Count;
            verts.Add(p + new Vector3(-hx, 0f, hz));
            verts.Add(p + new Vector3(-hx, 0f, -hz));
            verts.Add(p + new Vector3(hx, 0f, -hz));
            verts.Add(p + new Vector3(hx, 0f, hz));
            uvs.Add(new Vector2(0f, 1f)); uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f)); uvs.Add(new Vector2(1f, 1f));
            MeshRenderer mr = q.GetComponent<MeshRenderer>();
            Color tint = Color.white; float inten = 1f;
            if (mr != null && mr.sharedMaterial != null)
            {
                if (mr.sharedMaterial.HasProperty("_Color")) tint = mr.sharedMaterial.GetColor("_Color");
                if (mr.sharedMaterial.HasProperty("_Intensity")) inten = mr.sharedMaterial.GetFloat("_Intensity");
                mr.enabled = false;
            }
            Color vc = new Color(tint.r * inten, tint.g * inten, tint.b * inten, 1f);
            for (int k = 0; k < 4; k++) cols.Add(vc);
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
        }
        Mesh m = new Mesh();
        m.name = "M0_LightPool_BatchedMesh";
        m.SetVertices(verts); m.SetUVs(0, uvs); m.SetColors(cols); m.SetTriangles(tris, 0);
        m.RecalculateBounds();
        _batchedPoolGo = new GameObject("M0_LightPool_Batched");
        _batchedPoolGo.transform.SetParent(transform, false);
        _batchedPoolGo.AddComponent<MeshFilter>().sharedMesh = m;
        MeshRenderer bmr = _batchedPoolGo.AddComponent<MeshRenderer>();
        Material bm = new Material(bsh);
        bm.name = "M0_LightPool_BatchedMat";
        bmr.sharedMaterial = bm;
        bmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        bmr.receiveShadows = false;
    }

    private void SpawnPool(Vector3 pos, Vector3 scale, Color tint, float intensity)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = "M0_LightPool";
        q.layer = 0;
        Destroy(q.GetComponent<Collider>());
        q.transform.position = pos;
        q.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
        q.transform.localScale = scale;
        MeshRenderer mr = q.GetComponent<MeshRenderer>();
        Material m = new Material(_poolMat);
        m.SetColor("_Color", tint);
        m.SetFloat("_Intensity", intensity);
        mr.sharedMaterial = m;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        _lightPools.Add(q);
    }

    private int RefreshProbes()
    {
        _probes.Clear();
        _oldProbeClearFlags.Clear();
        // W3 诊断开关：排除反射探针重建对稳态 dc 的影响。
        if (HasCommandLineArg("-cin-no-probe")) return 0;
        ReflectionProbe[] all = FindObjectsOfType<ReflectionProbe>(true);
        for (int i = 0; i < all.Length; i++)
        {
            ReflectionProbe p = all[i];
            if (p == null) continue;
            _probes.Add(p);
            _oldProbeClearFlags.Add(p.clearFlags);
            p.clearFlags = ReflectionProbeClearFlags.Skybox;
        }
        // W2：分帧节流——每帧只重建一个探针，消除加载期单帧 draw call 峰值
        StartCoroutine(RenderProbesStaggered());
        return _probes.Count;
    }

    private IEnumerator RenderProbesStaggered()
    {
        for (int i = 0; i < _probes.Count; i++)
        {
            if (_probes[i] != null) _probes[i].RenderProbe();
            yield return null;
        }
    }
}
