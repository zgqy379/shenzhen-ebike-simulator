using System;
using System.Collections.Generic;
using System.Globalization;
using SZDQ.Characters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// P6 · 人行道骨骼动画行人（Windows 同步 Web `web/play/src/characters.js` 的 loadPeople / createCityPedestrians）：
///   - 14 个行人（7 左 / 7 右，人行道 x 分别在 [-7.4,-6.0] 与 [6.0,7.5]，与 M0Demo 人行道 x∈[5.3,8.3] 对齐），
///     造型来自 9 个 Gobkit CC0 骨骼角色 GLB（13 关节，各带 Walk 1.033 s / Idle 2.033 s Legacy 动画），按 i%9 轮换；
///     运行时按目标身高 1.68 m × 身高系数（0.92–1.08）归一化（原始 glTF 单位约 0.15 m 高）；
///   - 每个角色 1 个 SkinnedMeshRenderer（Walk 循环由 prefab 自带 Legacy Animation 播放，speed 随步速）+ 1 个雨伞网格；
///     身体投影打开（P4 遗留 W-ART-07：占位胶囊 → 真实骨骼角色 + 投影），雨伞仍不投影控 ShadowCaster 绘制；
///   - 雨天撑伞：`ClimateDirector` 当前天气的 WeatherRain > 0.3 才显示雨伞（暴雨 0.88 / 雷暴 0.82 / 台风前 0.38 显示；
///     小雨 0.28 / 回南天 0.03 / 晴 / 阴 不显示 —— 与 Web 同阈值）；其中 i%7==0 的 2 人没带伞（12 人带伞）；
///   - 只做氛围，不参与碰撞；循环在玩家前后 ±90 m 内（Web 同逻辑）。
/// 确定性：mulberry32(7788)，与 Web 同种子同取数顺序。可用 -pedestrians-off 关闭。
/// </summary>
[DefaultExecutionOrder(160)]
public sealed class M0Pedestrians : MonoBehaviour
{
    public const int Count = 14;
    public const string OffFlag = "-pedestrians-off";
    public static M0Pedestrians Instance { get; private set; }

    public bool Visible { get; private set; } = true;
    public bool UmbrellaVisible { get; private set; }
    public int UmbrellaCarriers { get; private set; }
    public int BodyParts { get; private set; }
    public int SharedMaterials { get; private set; }
    public int SkeletalCount { get; private set; }
    public int WalkAnimCount { get; private set; }
    public float RainValue { get; private set; }
    public string LastStatus { get; private set; } = "not-ready";

    private sealed class Ped
    {
        public float x, z, dir, speed, phase, height, sway;
        // R-03 复核（2026-12-20）：baseX 为原本的人行道站位，dx 为给追尾镜头/骑手让路时的外移量（靠商铺一侧避让，回位平滑）
        public float baseX, dx;
        public bool umbrella;
        public Transform holder, model, umb;
        public Animation anim;
        public Transform sampleBone;
        public string modelName;
    }

    private readonly List<Ped> _peds = new List<Ped>();
    private Transform _root;
    private float _t;
    private RiderController _rider;
    private Camera _camCache;
    private bool _umbrellaOverride = true;
    private int _partMask = 15; // 位掩码：1/2/4 身体（骨骼网格一体）/ 8 雨伞；15 全开
    private static uint _rngState = 7788u;
    private const float YBase = 0.105f; // M0Demo 人行道顶面 y = -0.045 + 0.30/2

    private static readonly string[] UmbrellaHex = { "#1c2f45", "#202226", "#d6a41e", "#7f93a4", "#7a2f2b", "#2c4d46", "#4d3a68" };
    private static bool _lookLogged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasFlag(OffFlag)) return;
        if (CityModeDirector.IsCityRequested) return; // P8 城市模式不生成 Q 版行人（避开 W-ART-10 近景撕裂）
        if (Instance != null) return;
        if (FindObjectOfType<RiderController>() == null) return;
        if (GameObject.Find("M0_Sidewalk") == null) return; // 只在带 M0 人行道的场景安装
        Ensure();
    }

    public static M0Pedestrians Ensure()
    {
        if (Instance != null) return Instance;
        M0Pedestrians p = FindObjectOfType<M0Pedestrians>();
        if (p == null)
        {
            GameObject go = new GameObject("M0_Pedestrians");
            p = go.AddComponent<M0Pedestrians>();
        }
        p.Build();
        return p;
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        if (_peds.Count == 0) Build();
    }

    private void Build()
    {
        if (_peds.Count > 0) return;
        _rngState = 7788u;

        CharactersLibrary lib = Resources.Load<CharactersLibrary>("Characters/CharactersLibrary");
        if (lib == null || lib.PedestrianCount == 0)
        {
            LastStatus = "no-characters-library";
            Debug.LogWarning("[Pedestrians] " + LastStatus);
            return;
        }

        Shader lit = null;
        Shader[] candidates = { Shader.Find("Universal Render Pipeline/Lit"), Shader.Find("Standard"), Shader.Find("Sprites/Default") };
        for (int i = 0; i < candidates.Length && lit == null; i++) lit = candidates[i];
        if (lit == null) { LastStatus = "no-shader"; return; }

        Material[] umbMats = new Material[UmbrellaHex.Length];
        for (int i = 0; i < umbMats.Length; i++)
        {
            umbMats[i] = MakeMat(lit, "M0_Ped_Umb_" + i, Hex(UmbrellaHex[i]));
            // 雨伞走普通不透明队列（2000）：MakeMat 默认压到 2990 是给骨骼/角色玻璃类材质避 SSAO 预通道的，
            // 雨伞放 2990 会被 URP 透明队列流程吞掉（isVisible=False，撑伞镜头看不到伞面）
            umbMats[i].renderQueue = 2000;
            umbMats[i].SetFloat("_Cull", 0f);
        }

        Mesh umbMesh = BuildUmbrellaMesh();
        HashSet<Material> sharedSet = new HashSet<Material>();
        for (int i = 0; i < umbMats.Length; i++) sharedSet.Add(umbMats[i]);

        GameObject rootGo = new GameObject("M0_Pedestrians_Root");
        _root = rootGo.transform;
        _root.SetParent(transform, false);

        int parts = 0;
        int skeletal = 0, walkAnims = 0;
        for (int i = 0; i < Count; i++)
        {
            Ped p = new Ped();
            bool left = i % 2 == 0; // Web: side = i%2===0 ? -1 : 1
            p.dir = Rng() < 0.5f ? 1f : -1f;
            // R-03 复核（2026-12-20）：原站位 [-7.4,-6.0] / [6.0,7.5] 离追尾镜头横向仅 ~1.6 m，Q 版大脑袋会糊在画面右下角；
            // 收窄到人行道靠商铺一侧（人行道 x∈[5.3,8.3]），并按行走方向分内/外两条线（同侧对向行人不再面对面重叠穿模）：
            //   右：朝 +z 走内线 [6.9,7.3]，朝 -z 走外线 [7.45,7.85]；左：朝 +z 走外线 [-7.85,-7.45]，朝 -z 走内线 [-7.3,-6.9]
            float x;
            if (left) x = p.dir > 0f ? -7.85f + Rng() * 0.4f : -7.3f + Rng() * 0.4f;
            else x = p.dir > 0f ? 6.9f + Rng() * 0.4f : 7.45f + Rng() * 0.4f;
            float z = 10f + (i / 2) * 27f + Rng() * 14f;
            if (z > 192f) z = 192f;
            p.x = x; p.baseX = x; p.dx = 0f; p.z = z;
            p.speed = 1.05f + Rng() * 0.55f;
            p.phase = Rng() * MathHelperTwoPi;
            p.height = 0.92f + Rng() * 0.16f;
            p.sway = Rng() * 0.4f;
            p.umbrella = i % 7 != 0;
            if (p.umbrella) UmbrellaCarriers++;

            int mi = i % lib.PedestrianCount;
            GameObject prefab = lib.pedestrianPrefabs[mi];
            if (prefab == null)
            {
                LastStatus = "missing-prefab-" + mi;
                return;
            }
            p.modelName = lib.pedestrianNames[mi];

            GameObject go = new GameObject("Ped_" + i.ToString("00", CultureInfo.InvariantCulture));
            go.transform.SetParent(_root, false);
            p.holder = go.transform;

            GameObject inst = Instantiate(prefab, go.transform, false);
            inst.name = "Model_" + p.modelName;
            p.model = inst.transform;
            float rawH = lib.pedestrianHeight[mi];
            float scale = (CharactersLibrary.PedestrianTargetHeight * p.height) / Mathf.Max(0.05f, rawH);
            inst.transform.localScale = Vector3.one * scale;
            Vector3 c = lib.pedestrianCenter[mi];
            inst.transform.localPosition = new Vector3(-c.x * scale, -lib.pedestrianMinY[mi] * scale, -c.z * scale);
            inst.transform.localRotation = Quaternion.identity;

            List<Material> mats = CharacterLook.Apply(inst, true);
            for (int k = 0; k < mats.Count; k++) sharedSet.Add(mats[k]);
            if (!_lookLogged && mats.Count > 0)
            {
                _lookLogged = true;
                Debug.Log("[Pedestrians] 角色材质已转 URP/Lit：" + p.modelName + " mats=" + mats.Count + " shader=" + mats[0].shader.name
                          + " tex=" + (mats[0].mainTexture != null ? mats[0].mainTexture.name + " " + mats[0].mainTexture.width + "x" + mats[0].mainTexture.height : "null"));
            }
            SkinnedMeshRenderer[] smrs = inst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (smrs.Length > 0) skeletal++;
            parts += inst.GetComponentsInChildren<Renderer>(true).Length;

            Animation anim = inst.GetComponent<Animation>();
            if (anim == null) anim = inst.GetComponentInChildren<Animation>(true);
            if (anim != null && anim["Walk"] != null)
            {
                anim.playAutomatically = false;
                AnimationState st = anim["Walk"];
                st.wrapMode = WrapMode.Loop;
                st.speed = Mathf.Clamp(p.speed / 1.15f, 0.72f, 1.45f);
                st.time = Mathf.Repeat(p.phase / MathHelperTwoPi, 1f) * st.length;
                st.enabled = true;
                st.weight = 1f;
                anim.Play("Walk");
                walkAnims++;
            }
            p.anim = anim;
            p.sampleBone = FindLowestBone(inst.transform);
            p.umb = MakeMeshPart(_root, "Umbrella", umbMesh, umbMats[i % umbMats.Length], ref parts); // 挂根节点：身体掩码关闭时不连带隐藏伞
            p.umb.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            _peds.Add(p);
            UpdatePed(p, 0f, false, 40f);
        }
        BodyParts = parts;
        SkeletalCount = skeletal;
        WalkAnimCount = walkAnims;
        SharedMaterials = sharedSet.Count;
        Visible = true;
        LastStatus = string.Format(CultureInfo.InvariantCulture,
            "peds(count={0}, umbrellaCarriers={1}, parts={2}, sharedMaterials={3}, skeletal={4}, walkAnims={5}, shader={6}, sidewalkX=[-7.85,-6.9]&[6.9,7.85] 靠商铺分向双线, cameraClear=3.0)",
            _peds.Count, UmbrellaCarriers, BodyParts, SharedMaterials, SkeletalCount, WalkAnimCount, lit.name);
        Debug.Log("[Pedestrians] " + LastStatus);
    }

    private static Transform FindLowestBone(Transform root)
    {
        Transform best = null;
        float bestY = float.MaxValue;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t == root) continue;
            if (!t.name.Equals("root", StringComparison.OrdinalIgnoreCase) && t.childCount > 2) continue;
            float y = t.position.y;
            if (y < bestY && t != root)
            {
                bestY = y;
                best = t;
            }
        }
        return best != null ? best : root;
    }

    private static Transform MakeMeshPart(Transform parent, string name, Mesh mesh, Material mat, ref int parts)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        MeshFilter mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;
        parts++;
        return go.transform;
    }

    private static Material MakeMat(Shader sh, string name, Color color)
    {
        Material m = new Material(sh);
        m.name = name;
        m.color = color;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        m.enableInstancing = GpuInstancingPolicy.Enabled;
        m.renderQueue = 2990;
        return m;
    }

    /// <summary>
    /// 雨伞网格（局部原点 = 伞面下沿圆心）：8 边锥形伞面 rim 半径 0.62、apex y=+0.24；
    /// 伞杆 6 边柱从 y=-0.81 到 y=+0.15、半径 0.024。单网格单材质 → 1 个渲染器。
    /// </summary>
    private static Mesh BuildUmbrellaMesh()
    {
        const int seg = 8;
        const float r = 0.62f, h = 0.24f;
        const int shaftSides = 6;
        const float shaftR = 0.024f, shaftTop = 0.15f, shaftBottom = -0.81f;
        List<Vector3> verts = new List<Vector3>();
        List<int> tris = new List<int>();
        verts.Add(new Vector3(0f, h, 0f));
        for (int s = 0; s < seg; s++)
        {
            float a = s / (float)seg * Mathf.PI * 2f;
            verts.Add(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
        }
        for (int s = 0; s < seg; s++)
        {
            int cur = 1 + s;
            int next = 1 + (s + 1) % seg;
            tris.Add(0); tris.Add(next); tris.Add(cur);
            // 伞面双面可见：从下方（相机在伞沿以下）也能看到伞底，否则暴雨撑伞镜头只剩伞柄
            tris.Add(0); tris.Add(cur); tris.Add(next);
        }
        int baseIdx = verts.Count;
        for (int s = 0; s < shaftSides; s++)
        {
            float a = s / (float)shaftSides * Mathf.PI * 2f;
            float cx = Mathf.Cos(a) * shaftR, cz = Mathf.Sin(a) * shaftR;
            verts.Add(new Vector3(cx, shaftTop, cz));
            verts.Add(new Vector3(cx, shaftBottom, cz));
        }
        for (int s = 0; s < shaftSides; s++)
        {
            int a0 = baseIdx + s * 2;
            int a1 = a0 + 1;
            int b0 = baseIdx + ((s + 1) % shaftSides) * 2;
            int b1 = b0 + 1;
            tris.Add(a0); tris.Add(b0); tris.Add(a1);
            tris.Add(a1); tris.Add(b0); tris.Add(b1);
            tris.Add(a0); tris.Add(a1); tris.Add(b0);
        }
        Mesh m = new Mesh();
        m.name = "M0_Ped_Umbrella";
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private const float MathHelperTwoPi = 6.2831853f;

    private static float Rng()
    {
        _rngState += 0x6D2B79F5u;
        uint t = _rngState;
        t = (t ^ (t >> 15)) * (1u | t);
        t ^= t + (t ^ (t >> 7)) * (61u | t);
        return (t ^ (t >> 14)) / 4294967296f;
    }

    private static Color Hex(string hex)
    {
        Color c;
        return ColorUtility.TryParseHtmlString(hex, out c) ? c : Color.white;
    }

    // ---------------- 逐帧 ----------------

    private void Update()
    {
        if (_peds.Count == 0) return;
        float dt = Mathf.Min(0.05f, Mathf.Max(0f, Time.deltaTime));
        _t += dt;

        ClimateDirector cd = ClimateDirector.Instance;
        RainValue = (cd != null && cd.Applied) ? ClimateCatalog.WeatherRain[(int)cd.Weather] : 0f;
        bool showUmb = _umbrellaOverride && RainValue > 0.3f;
        UmbrellaVisible = showUmb;

        float playerZ = 40f, playerX = 4.4f;
        if (_rider == null) _rider = FindObjectOfType<RiderController>();
        if (_rider != null) { playerZ = _rider.transform.position.z; playerX = _rider.transform.position.x; }
        else
        {
            if (_camCache == null) _camCache = Camera.main;
            if (_camCache != null) { playerZ = _camCache.transform.position.z; playerX = _camCache.transform.position.x; }
        }

        for (int i = 0; i < _peds.Count; i++) UpdatePed(_peds[i], dt, showUmb, playerZ, playerX);
    }

    private void UpdatePed(Ped p, float dt, bool showUmb, float playerZ, float playerX = 4.4f)
    {
        if (dt > 0f)
        {
            p.z += p.dir * p.speed * dt;
            bool behind = p.dir > 0f ? p.z > playerZ + 55f : p.z < playerZ - 62f;
            if (behind || Mathf.Abs(p.z - playerZ) > 96f)
            {
                p.z = p.dir > 0f ? playerZ - 58f - Rng() * 26f : playerZ + 46f + Rng() * 20f;
                p.z = Mathf.Clamp(p.z, 6f, 194f);
            }
            // R-03 复核：骑手/追尾镜头 9 m 内有行人时，让他靠商铺一侧让出 3.0 m 横向净空；离开后平滑回到原站位
            float side = p.baseX >= playerX ? 1f : -1f; // 同侧：行人在骑手右/左侧
            bool sameSide = (p.baseX >= 0f) == (playerX >= 0f);
            float targetDx = 0f;
            if (sameSide && Mathf.Abs(p.z - playerZ) < 9f)
            {
                float lateral = Mathf.Abs(p.baseX - playerX);
                if (lateral < 3.0f) targetDx = side * (3.0f - lateral);
                float limit = side > 0f ? 8.0f : -8.0f; // 不贴进商铺立面
                float nx = p.baseX + targetDx;
                if (side > 0f) nx = Mathf.Min(nx, limit); else nx = Mathf.Max(nx, limit);
                targetDx = nx - p.baseX;
            }
            p.dx = Mathf.MoveTowards(p.dx, targetDx, dt * (targetDx != 0f ? 2.2f : 0.9f));
        }

        float stride = Mathf.Sin(_t * p.speed * 4.2f + p.phase);
        float bob = Mathf.Abs(Mathf.Cos(_t * p.speed * 4.2f + p.phase)) * 0.012f;
        float ry = p.dir > 0f ? 0f : 180f;
        float px = p.baseX + p.dx;

        bool bodyOn = Visible && (_partMask & 7) != 0;
        SetGoActive(p.holder.gameObject, bodyOn);
        bool umbOn = showUmb && p.umbrella && Visible && (_partMask & 8) != 0;
        SetGoActive(p.umb.gameObject, umbOn);

        if (bodyOn)
        {
            float swayDeg = p.sway * 2.2f * Mathf.Sin(_t * 1.1f + p.phase);
            p.holder.position = new Vector3(px, YBase + bob, p.z);
            p.holder.rotation = Quaternion.Euler(0f, ry, swayDeg);
        }
        if (umbOn)
        {
            float tiltX = 0.07f * Mathf.Sin(_t * 2.2f + p.phase) + p.dir * 0.04f;
            float tiltZ = p.sway * 0.08f * Mathf.Sin(_t * 1.4f + p.phase);
            p.umb.position = new Vector3(px + 0.1f, YBase + 1.78f * p.height + bob - 0.10f, p.z + 0.06f * p.dir);
            p.umb.rotation = Quaternion.Euler(tiltX * Mathf.Rad2Deg, ry, tiltZ * Mathf.Rad2Deg);
        }
    }

    private static void SetGoActive(GameObject go, bool on)
    {
        if (go.activeSelf != on) go.SetActive(on);
    }

    /// <summary>消融/排查用：整组显示开关。</summary>
    public void SetVisible(bool visible)
    {
        Visible = visible;
        if (_root != null) _root.gameObject.SetActive(visible);
    }

    /// <summary>消融/排查用：强制不显示雨伞（不影响其余）。</summary>
    public void SetUmbrellaOverride(bool allow)
    {
        _umbrellaOverride = allow;
    }

    /// <summary>消融/排查用：按部位开关（位掩码 1/2/4 身体骨骼网格 / 8 雨伞；15 全开）。</summary>
    public void ApplyPartMask(int mask)
    {
        _partMask = mask;
    }

    public int PartMask { get { return _partMask; } }

    /// <summary>探针读取：第 index 个行人的位置（x, 0, z）。</summary>
    public Vector3 PositionAt(int index)
    {
        if (index < 0 || index >= _peds.Count) return Vector3.zero;
        return new Vector3(_peds[index].x, 0f, _peds[index].z);
    }

    public bool UmbrellaAt(int index)
    {
        if (index < 0 || index >= _peds.Count) return false;
        return _peds[index].umbrella;
    }

    /// <summary>P6 探针：第 index 个行人的角色名（9 角色轮换）。</summary>
    public string ModelNameAt(int index)
    {
        if (index < 0 || index >= _peds.Count) return "";
        return _peds[index].modelName ?? "";
    }

    /// <summary>P6 探针：第 index 个行人的 Walk 动画当前时间（秒）；无动画返回 -1。</summary>
    public float WalkTimeAt(int index)
    {
        if (index < 0 || index >= _peds.Count) return -1f;
        Animation a = _peds[index].anim;
        if (a == null || a["Walk"] == null) return -1f;
        return a["Walk"].time;
    }

    /// <summary>P6 探针：第 index 个行人脚部骨骼世界坐标（Walk 播放时随步态变化）。</summary>
    public Vector3 SampleBonePositionAt(int index)
    {
        if (index < 0 || index >= _peds.Count) return Vector3.zero;
        Transform t = _peds[index].sampleBone;
        return t != null ? t.position : Vector3.zero;
    }

    /// <summary>P6 探针：第 index 个行人模型实例（含 SkinnedMeshRenderer / Animation）。</summary>
    public Transform ModelAt(int index)
    {
        if (index < 0 || index >= _peds.Count) return null;
        return _peds[index].model;
    }

    private static bool HasFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++) if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}