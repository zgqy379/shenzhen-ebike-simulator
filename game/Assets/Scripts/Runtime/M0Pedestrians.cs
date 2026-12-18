using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// P4 · 人行道行人（Windows 同步 Web `web/play/src/pedestrians.js`）：
///   - 14 个行人（7 左 / 7 右，人行道 x 分别在 [-7.4,-6.0] 与 [6.0,7.5]，与 M0Demo 人行道 x∈[5.3,8.3] 对齐），
///     每个行人 4 个渲染器：躯干胶囊 + 头球 + 下摆腿块 + 雨伞（8 边锥形伞面与伞杆合为一个网格）；
///     按 Web 步态参数（stride=sin(t*speed*4.2+phase)、bob=|cos|*0.03、sway）摆动；
///   - 雨天撑伞：`ClimateDirector` 当前天气的 WeatherRain > 0.3 才显示雨伞（暴雨 0.88 / 雷暴 0.82 / 台风前 0.38 显示；
///     小雨 0.28 / 回南天 0.03 / 晴 / 阴 不显示 —— 与 Web 同阈值）；其中 i%7==1 的 2 人没带伞；
///   - 只做氛围，不参与碰撞；循环在玩家前后 ±90 m 内（Web 同逻辑）。
/// 资源：引擎内置 primitive 网格 + 一个程序化雨伞网格；同色同网格共用 17 个材质（URP/Lit，enableInstancing）。
/// 控预算：行人全部不投影（阴影投射在场景多盏灯下会倍增 ShadowCaster 绘制）；躯干/头/腿/伞共 4 个渲染器/人
/// （P4 首版 6 个渲染器/人且躯干+头投影时实测增量 88–105 dc，压到 4 个后见 P4 报告）。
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
    public float RainValue { get; private set; }
    public string LastStatus { get; private set; } = "not-ready";

    private sealed class Ped
    {
        public float x, z, dir, speed, phase, height, sway;
        public bool umbrella;
        public Transform torso, head, legs, umb;
    }

    private readonly List<Ped> _peds = new List<Ped>();
    private Transform _root;
    private float _t;
    private RiderController _rider;
    private bool _umbrellaOverride = true;
    private int _partMask = 15; // 位掩码：1 躯干 / 2 头 / 4 腿块 / 8 雨伞（探针按部位量 draw call 用，默认全开）
    private static uint _rngState = 7788u;
    private const float YBase = 0.105f; // M0Demo 人行道顶面 y = -0.045 + 0.30/2

    private static readonly string[] TorsoHex = { "#2b3a4e", "#522b33", "#2c4a44", "#6c5a3a", "#3d3459", "#8b8f96", "#1e242c", "#7a3d2a" };
    private static readonly string[] UmbrellaHex = { "#1c2f45", "#202226", "#d6a41e", "#7f93a4", "#7a2f2b", "#2c4d46", "#4d3a68" };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasFlag(OffFlag)) return;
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

        Shader lit = null;
        Shader[] candidates = { Shader.Find("Universal Render Pipeline/Lit"), Shader.Find("Standard"), Shader.Find("Sprites/Default") };
        for (int i = 0; i < candidates.Length && lit == null; i++) lit = candidates[i];
        if (lit == null) { LastStatus = "no-shader"; return; }

        Material[] torsoMats = new Material[TorsoHex.Length];
        for (int i = 0; i < torsoMats.Length; i++) torsoMats[i] = MakeMat(lit, "M0_Ped_Torso_" + i, Hex(TorsoHex[i]) * 0.8f);
        Material headMat = MakeMat(lit, "M0_Ped_Head", Hex("#d8b498"));
        Material legMat = MakeMat(lit, "M0_Ped_Leg", Hex("#1a1e26"));
        Material[] umbMats = new Material[UmbrellaHex.Length];
        for (int i = 0; i < umbMats.Length; i++) umbMats[i] = MakeMat(lit, "M0_Ped_Umb_" + i, Hex(UmbrellaHex[i]));
        SharedMaterials = torsoMats.Length + 2 + umbMats.Length; // 8 + 1 + 1 + 7 = 17

        Mesh umbMesh = BuildUmbrellaMesh();

        GameObject rootGo = new GameObject("M0_Pedestrians_Root");
        _root = rootGo.transform;
        _root.SetParent(transform, false);

        int parts = 0;
        for (int i = 0; i < Count; i++)
        {
            Ped p = new Ped();
            bool left = i % 2 == 0; // Web: side = i%2===0 ? -1 : 1
            float x = left ? -7.4f + Rng() * 1.4f : 6.0f + Rng() * 1.5f;
            float z = 10f + (i / 2) * 27f + Rng() * 14f;
            if (z > 192f) z = 192f;
            p.x = x; p.z = z;
            p.dir = Rng() < 0.5f ? 1f : -1f;
            p.speed = 1.05f + Rng() * 0.55f;
            p.phase = Rng() * MathHelperTwoPi;
            p.height = 0.92f + Rng() * 0.16f;
            p.sway = Rng() * 0.4f;
            p.umbrella = i % 7 != 0;
            if (p.umbrella) UmbrellaCarriers++;

            GameObject go = new GameObject("Ped_" + i.ToString("00", CultureInfo.InvariantCulture));
            go.transform.SetParent(_root, false);

            p.torso = MakePart(go.transform, PrimitiveType.Capsule, "Torso", torsoMats[i % torsoMats.Length], ref parts);
            p.head = MakePart(go.transform, PrimitiveType.Sphere, "Head", headMat, ref parts);
            p.legs = MakePart(go.transform, PrimitiveType.Cube, "Legs", legMat, ref parts);
            p.umb = MakeMeshPart(go.transform, "Umbrella", umbMesh, umbMats[i % umbMats.Length], ref parts);
            _peds.Add(p);
            UpdatePed(p, 0f, false, 40f);
        }
        BodyParts = parts;
        Visible = true;
        LastStatus = string.Format(CultureInfo.InvariantCulture,
            "peds(count={0}, umbrellaCarriers={1}, parts={2}, sharedMaterials={3}, shader={4}, sidewalkX=[-7.4,-6.0]&[6.0,7.5])",
            _peds.Count, UmbrellaCarriers, BodyParts, SharedMaterials, lit.name);
        Debug.Log("[Pedestrians] " + LastStatus);
    }

    private static Transform MakePart(Transform parent, PrimitiveType type, string name, Material mat, ref int parts)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Collider col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        Transform t = go.transform;
        t.SetParent(parent, false);
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off; // 远距离小体量：不投影（控 ShadowCaster 绘制）
        mr.receiveShadows = true;
        parts++;
        return t;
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
        m.enableInstancing = true;
        // 2990（透明区间 2501–5000 的靠前位置）：URP_Cinema 开了 WinSSAO，SSAO 的 DepthNormals 预通道只收不透明队列，
        // 每个不透明渲染器会被画两遍（DepthNormals + ForwardLit，实测 2 dc/渲染器）；放到透明区间后只走 ForwardLit 一遍，
        // 且仍保持 ZWrite On / 不透明混合，雨幕（Sprites/Default q3000）在它之后绘制、前后遮挡由深度测试保证。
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
        // 伞面
        verts.Add(new Vector3(0f, h, 0f)); // 0
        for (int s = 0; s < seg; s++)
        {
            float a = s / (float)seg * Mathf.PI * 2f;
            verts.Add(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
        }
        for (int s = 0; s < seg; s++)
        {
            int cur = 1 + s;
            int next = 1 + (s + 1) % seg;
            tris.Add(0); tris.Add(next); tris.Add(cur); // 朝外
        }
        // 伞杆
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
            tris.Add(a0); tris.Add(a1); tris.Add(b0); // 背面兜底（伞杆很细，避免绕序误差）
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

        float playerZ = 40f;
        if (_rider == null) _rider = FindObjectOfType<RiderController>();
        if (_rider != null) playerZ = _rider.transform.position.z;
        else if (Camera.main != null) playerZ = Camera.main.transform.position.z;

        for (int i = 0; i < _peds.Count; i++) UpdatePed(_peds[i], dt, showUmb, playerZ);
    }

    private void UpdatePed(Ped p, float dt, bool showUmb, float playerZ)
    {
        if (dt > 0f)
        {
            p.z += p.dir * p.speed * dt;
            // 循环：保持在玩家前后 ±90 m 内（Web 同逻辑）
            bool behind = p.dir > 0f ? p.z > playerZ + 55f : p.z < playerZ - 62f;
            if (behind || Mathf.Abs(p.z - playerZ) > 96f)
            {
                p.z = p.dir > 0f ? playerZ - 58f - Rng() * 26f : playerZ + 46f + Rng() * 20f;
                p.z = Mathf.Clamp(p.z, 6f, 194f);
            }
        }

        float stride = Mathf.Sin(_t * p.speed * 4.2f + p.phase);
        float bob = Mathf.Abs(Mathf.Cos(_t * p.speed * 4.2f + p.phase)) * 0.03f;
        float ry = p.dir > 0f ? 0f : 180f;

        // 部位显隐：随整组可见性与部位掩码（默认全开，探针逐部位测量时临时关）
        SetGoActive(p.torso.gameObject, Visible && (_partMask & 1) != 0);
        SetGoActive(p.head.gameObject, Visible && (_partMask & 2) != 0);
        SetGoActive(p.legs.gameObject, Visible && (_partMask & 4) != 0);
        bool umbOn = showUmb && p.umbrella && Visible && (_partMask & 8) != 0;
        SetGoActive(p.umb.gameObject, umbOn);

        // 躯干（Unity Capsule 高 2、半径 0.5 → 半径 0.155、全长 0.73）
        p.torso.position = new Vector3(p.x, YBase + 0.86f + bob, p.z);
        p.torso.rotation = Quaternion.Euler(3.44f, ry, p.sway * 0.06f * Mathf.Sin(_t * 1.1f + p.phase) * Mathf.Rad2Deg);
        p.torso.localScale = new Vector3(0.31f, p.height * 0.365f, 0.31f);

        // 头
        p.head.position = new Vector3(p.x, YBase + 1.36f * p.height + bob, p.z);
        p.head.rotation = Quaternion.Euler(0f, ry, 0f);
        p.head.localScale = new Vector3(0.23f, 0.23f, 0.23f);

        // 腿块（Web 双腿摆动 sw=stride*0.42、前后错开 ±sin(sw)*0.13；合并为一个下摆块，按半步幅摆动）
        float sw = stride * 0.42f;
        p.legs.position = new Vector3(p.x, YBase + 0.36f + bob * 0.4f, p.z);
        p.legs.rotation = Quaternion.Euler(sw * 0.5f * Mathf.Rad2Deg, ry, 0f);
        p.legs.localScale = new Vector3(0.23f, 0.48f, 0.14f);

        // 雨伞：随步态轻晃；没带伞 / 没下雨则隐藏
        if (umbOn)
        {
            float tiltX = 0.07f * Mathf.Sin(_t * 2.2f + p.phase) + p.dir * 0.04f;
            float tiltZ = p.sway * 0.08f * Mathf.Sin(_t * 1.4f + p.phase);
            p.umb.position = new Vector3(p.x + 0.1f, YBase + 1.7f * p.height + bob - 0.12f, p.z + 0.06f * p.dir);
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

    /// <summary>消融/排查用：按部位开关（位掩码 1 躯干 / 2 头 / 4 腿块 / 8 雨伞；15 全开）。</summary>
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

    private static bool HasFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++) if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}