using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// P8.1d · 城市模式程序化车流（独立附加模块，不改动 CityModeDirector 的场景生成）：
///   沿路线四条机动车道（同向 2 条 + 对向 2 条）循环投放 10 辆程序化车辆
///   （轿车 / 出租车 / 厢式货车 / 城市公交），每车 4 个子网格（车漆、深色件、前灯、尾灯），
///   按玩家 RouteS 前后窗口回收重生，保证主视角内始终有车流经过；不参与碰撞与判定。
/// 非城市模式、场景重载或带 -traffic-off / SZDQ_TRAFFIC_OFF=1 时安静退场。
/// </summary>
[DefaultExecutionOrder(655)]
public sealed class CityTrafficEnhancer : MonoBehaviour
{
    public static CityTrafficEnhancer Instance { get; private set; }

    public bool Applied { get; private set; }
    public int CarsBuilt { get; private set; }
    public int LanesBuilt { get; private set; }
    public int SceneTriangles { get; private set; }
    public int MeshTriangles { get; private set; }
    public string LastError { get; private set; }

    private const float SpawnAheadMax = 166f;
    private const float SpawnBehindMin = 30f;
    private const float RoadY = 0.045f;

    private sealed class LaneDef
    {
        public int dir;
        public float lat;
        public float speed;
        public int[] types;
        public float[] offsets;
    }

    // 机动车道：路面 ribbon lat -5..4，非机动车道 4.05..6.05；
    // 同向（+s，与骑手同方向）外侧 2.0..4.0 车道中心 3.0、内侧 0..2.0 中心 1.0；
    // 对向 -2.4..0 中心 -1.3、-5..-2.4 中心 -3.65。右侧通行，同向车靠非机动车道一侧。
    private static readonly LaneDef[] Lanes =
    {
        new LaneDef { dir = 1, lat = 3.00f, speed = 8.9f, types = new[] { 0, 2, 0 }, offsets = new[] { 22f, 78f, 132f } },
        new LaneDef { dir = 1, lat = 1.00f, speed = 7.6f, types = new[] { 1, 0 }, offsets = new[] { 48f, 114f } },
        new LaneDef { dir = -1, lat = -1.30f, speed = 8.6f, types = new[] { 0, 0, 0 }, offsets = new[] { 26f, 80f, 136f } },
        new LaneDef { dir = -1, lat = -3.65f, speed = 7.8f, types = new[] { 3, 0 }, offsets = new[] { 58f, 126f } },
    };

    private sealed class Car
    {
        public GameObject go;
        public Transform tf;
        public int type;
        public int laneId;
        public int dir;
        public float lat;
        public float speed;
        public float s;
        public bool active;
    }

    private sealed class MeshBuf
    {
        public readonly List<Vector3> V = new List<Vector3>();
        public readonly List<Vector3> N = new List<Vector3>();
        public readonly List<Vector2> U = new List<Vector2>();
        public readonly List<int> T = new List<int>();
        private static readonly Vector2 ZeroUv = new Vector2(0.5f, 0.5f);

        public int TriCount { get { return T.Count / 3; } }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
        {
            int i = V.Count;
            V.Add(a); V.Add(b); V.Add(c);
            N.Add(na); N.Add(nb); N.Add(nc);
            U.Add(ZeroUv); U.Add(ZeroUv); U.Add(ZeroUv);
            T.Add(i); T.Add(i + 1); T.Add(i + 2);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
        {
            int i = V.Count;
            V.Add(a); V.Add(b); V.Add(c); V.Add(d);
            N.Add(na); N.Add(nb); N.Add(nc); N.Add(nd);
            U.Add(ZeroUv); U.Add(ZeroUv); U.Add(ZeroUv); U.Add(ZeroUv);
            T.Add(i); T.Add(i + 1); T.Add(i + 2);
            T.Add(i); T.Add(i + 2); T.Add(i + 3);
        }

        public void QuadFlat(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            Quad(a, b, c, d, n, n, n, n);
        }
    }

    private sealed class CarMeshBuilder
    {
        public readonly MeshBuf body = new MeshBuf();
        public readonly MeshBuf dark = new MeshBuf();
        public readonly MeshBuf head = new MeshBuf();
        public readonly MeshBuf tail = new MeshBuf();

        public int TriCount
        {
            get { return body.TriCount + dark.TriCount + head.TriCount + tail.TriCount; }
        }

        public Mesh ToMesh(string name)
        {
            MeshBuf[] slots = { body, dark, head, tail };
            int totalV = 0;
            int totalT = 0;
            for (int s = 0; s < slots.Length; s++)
            {
                totalV += slots[s].V.Count;
                totalT += slots[s].T.Count;
            }
            List<Vector3> V = new List<Vector3>(totalV);
            List<Vector3> N = new List<Vector3>(totalV);
            List<Vector2> U = new List<Vector2>(totalV);
            int[][] tris = new int[slots.Length][];
            int vOff = 0;
            for (int s = 0; s < slots.Length; s++)
            {
                MeshBuf b = slots[s];
                V.AddRange(b.V);
                N.AddRange(b.N);
                U.AddRange(b.U);
                int[] t = new int[b.T.Count];
                for (int k = 0; k < t.Length; k++) t[k] = b.T[k] + vOff;
                tris[s] = t;
                vOff += b.V.Count;
            }
            Mesh m = new Mesh();
            m.name = name;
            if (totalV > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(V);
            m.SetNormals(N);
            m.SetUVs(0, U);
            m.subMeshCount = slots.Length;
            for (int s = 0; s < slots.Length; s++) m.SetTriangles(tris[s], s);
            m.RecalculateBounds();
            return m;
        }
    }

    private bool _disabled;
    private float _nextScan;
    private Transform _root;
    private Transform _trafficRoot;
    private CityModeDirector _boundInst;
    private CityRouteData _data;
    private readonly List<Car> _cars = new List<Car>();

    /// <summary>供主线碰撞判定读取当前画面里实际可见的活动车辆世界坐标（只读采样，不改车流驱动）。</summary>
    public int CollectActiveVehiclePositions(List<Vector3> output)
    {
        int n = 0;
        for (int i = 0; i < _cars.Count; i++)
        {
            Car c = _cars[i];
            if (c != null && c.active && c.tf != null && c.tf.gameObject.activeInHierarchy)
            {
                if (output != null) output.Add(c.tf.position);
                n++;
            }
        }
        return n;
    }

    /// <summary>活动车辆有向包围盒（OBB）只读快照：精确反映车身真实长宽与航向，替代旧版全向 1.85m 圆碰撞（圆半径会把同向车道车挤进非机动车道）。</summary>
    public struct VehicleObbSnapshot
    {
        public Vector3 position;
        public Vector2 forwardXZ;
        public float halfWidth;
        public float halfLength;
    }

    public static void GetVehicleHalfExtents(int type, out float halfW, out float halfL)
    {
        // 与 BuildSedanMesh / BuildVanMesh / BuildBusMesh 网格顶点 z/x 极值一致（type 0=轿车 1=出租车 2=面包车 3=公交）
        switch (type)
        {
            case 2: halfW = 0.99f; halfL = 2.50f; break;
            case 3: halfW = 1.12f; halfL = 4.55f; break;
            default: halfW = 0.90f; halfL = 2.12f; break;
        }
    }

    public int CollectActiveVehicleObbs(List<VehicleObbSnapshot> output)
    {
        if (output == null) return 0;
        for (int i = 0; i < _cars.Count; i++)
        {
            Car c = _cars[i];
            if (c != null && c.active && c.tf != null && c.tf.gameObject.activeInHierarchy)
            {
                Vector3 fwd = c.tf.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
                fwd.Normalize();
                float hw, hl;
                GetVehicleHalfExtents(c.type, out hw, out hl);
                output.Add(new VehicleObbSnapshot
                {
                    position = c.tf.position,
                    forwardXZ = new Vector2(fwd.x, fwd.z),
                    halfWidth = hw,
                    halfLength = hl
                });
            }
        }
        return output.Count;
    }
    private readonly List<Mesh> _ownedMeshes = new List<Mesh>();
    private readonly List<Material> _ownedMats = new List<Material>();
    private readonly Dictionary<string, Material> _bodyMats = new Dictionary<string, Material>();
    private System.Random _rng = new System.Random(20261220);
    private Material _darkMat;
    private Material _lightMat;
    private Material _tailMat;
    private Mesh _sedanMesh;
    private Mesh _taxiMesh;
    private Mesh _vanMesh;
    private Mesh _busMesh;
    private readonly int[] _typeTris = new int[4];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        EnsureRuntime();
    }

    public static void EnsureRuntime()
    {
        if (Instance != null) return;
        if (DisabledByCommandLine()) return;
        GameObject go = new GameObject("[CityTrafficEnhancer]");
        DontDestroyOnLoad(go);
        go.AddComponent<CityTrafficEnhancer>();
    }

    private static bool DisabledByCommandLine()
    {
        string env = Environment.GetEnvironmentVariable("SZDQ_TRAFFIC_OFF");
        if (env == "1" || string.Equals(env, "true", StringComparison.OrdinalIgnoreCase)) return true;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "-traffic-off") return true;
        }
        return false;
    }

    private void Awake()
    {
        Instance = this;
        if (DisabledByCommandLine())
        {
            _disabled = true;
            enabled = false;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_trafficRoot != null) Destroy(_trafficRoot.gameObject);
        for (int i = 0; i < _ownedMeshes.Count; i++)
        {
            if (_ownedMeshes[i] != null) Destroy(_ownedMeshes[i]);
        }
        for (int i = 0; i < _ownedMats.Count; i++)
        {
            if (_ownedMats[i] != null) Destroy(_ownedMats[i]);
        }
    }

    private void Update()
    {
        if (_disabled) return;
        CityModeDirector inst = CityModeDirector.Instance;
        bool ready = inst != null && inst.Active && inst.World != null && inst.World.root != null && inst.Data != null;
        if (!ready)
        {
            if (Applied) ResetTraffic();
            return;
        }
        if (Applied && _boundInst == inst && _trafficRoot != null)
        {
            UpdateTraffic(inst, Time.deltaTime);
            return;
        }
        if (Time.unscaledTime < _nextScan) return;
        _nextScan = Time.unscaledTime + 0.2f;
        ResetTraffic();
        TryApply(inst);
    }

    private void ResetTraffic()
    {
        if (_trafficRoot != null) Destroy(_trafficRoot.gameObject);
        _trafficRoot = null;
        _root = null;
        _cars.Clear();
        _boundInst = null;
        _data = null;
        Applied = false;
        CarsBuilt = 0;
        SceneTriangles = 0;
    }

    private void TryApply(CityModeDirector inst)
    {
        try
        {
            Transform worldRoot = inst.World.root.transform;
            if (worldRoot.Find("City_Mesh_ground") == null) return;
            EnsureAssets(worldRoot);
            _root = worldRoot;
            _boundInst = inst;
            _data = inst.Data;
            GameObject rootGo = new GameObject("City_Traffic");
            _trafficRoot = rootGo.transform;
            _trafficRoot.SetParent(worldRoot, false);

            float playerS = inst.RouteS;
            float total = _data.Total;
            int sceneTris = 0;
            int built = 0;
            for (int li = 0; li < Lanes.Length; li++)
            {
                LaneDef lane = Lanes[li];
                for (int ci = 0; ci < lane.types.Length; ci++)
                {
                    Car car = new Car();
                    car.type = lane.types[ci];
                    car.laneId = li;
                    car.dir = lane.dir;
                    car.lat = lane.lat;
                    car.speed = lane.speed;
                    car.go = CreateCarObject(li, ci, car.type, PickBodyMat(car.type, li, ci));
                    car.tf = car.go.transform;
                    float s0 = playerS + lane.offsets[Mathf.Min(ci, lane.offsets.Length - 1)];
                    bool active = true;
                    if (s0 > total - 8f) active = false;
                    car.s = Mathf.Clamp(s0, 5f, Mathf.Max(5f, total - 8f));
                    car.active = active;
                    car.go.SetActive(active);
                    _cars.Add(car);
                    PlaceCar(car);
                    sceneTris += _typeTris[car.type];
                    built++;
                }
            }
            CarsBuilt = built;
            LanesBuilt = Lanes.Length;
            SceneTriangles = sceneTris;
            Applied = true;
            _nextScan = 0f;
            Debug.Log("[CityTraffic] 城市车流已启用：cars=" + CarsBuilt + " lanes=" + LanesBuilt
                + " meshTris=" + MeshTriangles + " sceneTris=" + SceneTriangles
                + " speedKmh=" + Mathf.RoundToInt(Lanes[0].speed * 3.6f) + "-" + Mathf.RoundToInt(Lanes[1].speed * 3.6f));
        }
        catch (Exception e)
        {
            LastError = e.GetType().Name + ": " + e.Message;
            Debug.LogWarning("[CityTraffic] 车流启用失败（保留原场景）：" + LastError);
            ResetTraffic();
        }
    }

    private void UpdateTraffic(CityModeDirector inst, float dt)
    {
        if (_data == null || _trafficRoot == null) return;
        if (dt < 0f) dt = 0f;
        if (dt > 0.25f) dt = 0.25f;
        float playerS = inst.RouteS;
        float total = _data.Total;
        for (int i = 0; i < _cars.Count; i++)
        {
            Car car = _cars[i];
            if (car.go == null) continue;
            if (car.dir > 0)
            {
                if (!car.active)
                {
                    if (playerS < total - 34f)
                    {
                        car.active = true;
                        car.go.SetActive(true);
                        car.s = Mathf.Max(5f, playerS - 28f - (float)_rng.NextDouble() * 10f);
                    }
                    else continue;
                }
                car.s += car.speed * dt;
                if (car.s > total - 10f || car.s > playerS + SpawnAheadMax)
                {
                    if (playerS < total - 34f)
                    {
                        car.s = Mathf.Max(5f, playerS - 27f - (float)_rng.NextDouble() * 8f);
                    }
                    else
                    {
                        car.active = false;
                        car.go.SetActive(false);
                        continue;
                    }
                }
            }
            else
            {
                if (!car.active)
                {
                    if (playerS + 132f < total - 8f)
                    {
                        car.active = true;
                        car.go.SetActive(true);
                        car.s = playerS + 132f + (float)_rng.NextDouble() * 34f;
                    }
                    else continue;
                }
                car.s -= car.speed * dt;
                if (car.s < playerS - SpawnBehindMin)
                {
                    float ns = playerS + 128f + (float)_rng.NextDouble() * 36f;
                    if (ns < total - 8f)
                    {
                        car.s = ns;
                    }
                    else
                    {
                        car.active = false;
                        car.go.SetActive(false);
                        continue;
                    }
                }
            }
            PlaceCar(car);
        }
    }

    private void PlaceCar(Car car)
    {
        CityRouteData d = _data;
        Vector3 pos = SmoothedPos(d, car.s, car.lat);
        Vector3 fwd = SmoothedPos(d, car.s + 1.8f, car.lat) - SmoothedPos(d, car.s - 1.8f, car.lat);
        if (fwd.sqrMagnitude < 0.0004f)
        {
            CitySample sm = d.Sample(car.s);
            fwd = new Vector3(sm.tangent.x, 0f, sm.tangent.y);
        }
        if (car.dir < 0) fwd = -fwd;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
        car.tf.position = pos;
        car.tf.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);
    }

    private static Vector3 LanePoint(CityRouteData data, float s, float lat)
    {
        CitySample sm = data.Sample(s);
        Vector2 p = sm.pos + sm.right * lat;
        return new Vector3(p.x, RoadY, p.y);
    }

    private static Vector3 SmoothedPos(CityRouteData data, float s, float lat)
    {
        Vector3 a = LanePoint(data, s - 1.6f, lat);
        Vector3 b = LanePoint(data, s, lat);
        Vector3 c = LanePoint(data, s + 1.6f, lat);
        return a * 0.25f + b * 0.5f + c * 0.25f;
    }

    // ------------------------------------------------------------------ assets
    private void EnsureAssets(Transform worldRoot)
    {
        if (_sedanMesh != null && _darkMat != null) return;
        Material srcMetal = FindRootMaterial(worldRoot, "City_Mesh_metal");
        Material srcLamp = FindRootMaterial(worldRoot, "City_Mesh_lampHead");

        _darkMat = CloneSourceMat(srcMetal, "City_Traffic_Dark");
        SetupMat(_darkMat, new Color(0.03f, 0.045f, 0.06f), 0.78f, 0.18f);
        _lightMat = CloneSourceMat(srcLamp != null ? srcLamp : srcMetal, "City_Traffic_HeadLight");
        SetupMat(_lightMat, new Color(1f, 0.94f, 0.80f), 0.35f, 0f);
        EnableEmission(_lightMat, new Color(1f, 0.93f, 0.78f) * 2.2f);
        _tailMat = CloneSourceMat(srcMetal, "City_Traffic_TailLight");
        SetupMat(_tailMat, new Color(0.55f, 0.04f, 0.03f), 0.40f, 0f);
        EnableEmission(_tailMat, new Color(1f, 0.12f, 0.06f) * 2.4f);

        AddBodyMat(srcMetal, "white", new Color(0.80f, 0.82f, 0.84f), 0.58f, 0.22f);
        AddBodyMat(srcMetal, "silver", new Color(0.55f, 0.58f, 0.61f), 0.62f, 0.35f);
        AddBodyMat(srcMetal, "graphite", new Color(0.12f, 0.13f, 0.15f), 0.60f, 0.30f);
        AddBodyMat(srcMetal, "blue", new Color(0.12f, 0.22f, 0.40f), 0.58f, 0.22f);
        AddBodyMat(srcMetal, "taxi", new Color(0.04f, 0.47f, 0.45f), 0.58f, 0.18f);
        AddBodyMat(srcMetal, "bus", new Color(0.26f, 0.50f, 0.65f), 0.50f, 0.15f);

        _sedanMesh = BuildSedanMesh(false);
        _taxiMesh = BuildSedanMesh(true);
        _vanMesh = BuildVanMesh();
        _busMesh = BuildBusMesh();
        _typeTris[0] = CountMeshTris(_sedanMesh);
        _typeTris[1] = CountMeshTris(_taxiMesh);
        _typeTris[2] = CountMeshTris(_vanMesh);
        _typeTris[3] = CountMeshTris(_busMesh);
        MeshTriangles = _typeTris[0] + _typeTris[1] + _typeTris[2] + _typeTris[3];
    }

    private static int CountMeshTris(Mesh m)
    {
        int n = 0;
        for (int i = 0; i < m.subMeshCount; i++) n += (int)(m.GetIndexCount(i) / 3);
        return n;
    }

    private Material AddBodyMat(Material src, string key, Color c, float smoothness, float metallic)
    {
        Material m = CloneSourceMat(src, "City_Traffic_Body_" + key);
        SetupMat(m, c, smoothness, metallic);
        _bodyMats[key] = m;
        return m;
    }

    private Material PickBodyMat(int type, int laneId, int idx)
    {
        if (type == 1) return _bodyMats["taxi"];
        if (type == 3) return _bodyMats["bus"];
        if (type == 2) return _bodyMats[((laneId + idx) & 1) == 0 ? "white" : "silver"];
        string[] pal = { "white", "silver", "graphite", "blue" };
        return _bodyMats[pal[(laneId * 2 + idx) % pal.Length]];
    }

    private static Material FindRootMaterial(Transform root, string meshName)
    {
        Transform t = root.Find(meshName);
        if (t == null) return null;
        Renderer r = t.GetComponent<Renderer>();
        return r != null ? r.sharedMaterial : null;
    }

    private Material CloneSourceMat(Material src, string name)
    {
        Material m;
        if (src != null)
        {
            m = new Material(src);
        }
        else
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            m = new Material(sh);
        }
        m.name = name;
        _ownedMats.Add(m);
        return m;
    }

    private static void SetupMat(Material m, Color c, float smoothness, float metallic)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", null);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
        if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);
        m.DisableKeyword("_EMISSION");
    }

    private static void EnableEmission(Material m, Color c)
    {
        if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", c);
        if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", null);
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
    }

    private GameObject CreateCarObject(int laneId, int idx, int type, Material bodyMat)
    {
        GameObject go = new GameObject("City_Traffic_" + laneId + "_" + idx);
        go.transform.SetParent(_trafficRoot, false);
        go.AddComponent<MeshFilter>().sharedMesh = type == 1 ? _taxiMesh : (type == 2 ? _vanMesh : (type == 3 ? _busMesh : _sedanMesh));
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = new[] { bodyMat, _darkMat, _lightMat, _tailMat };
        mr.shadowCastingMode = ShadowCastingMode.On;
        mr.receiveShadows = true;
        return go;
    }

    // ------------------------------------------------------------------ geometry helpers
    private static void QuadAuto(MeshBuf b, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 refCenter)
    {
        Vector3 n = Vector3.Cross(p1 - p0, p3 - p0);
        if (n.sqrMagnitude < 1e-10f) return;
        n.Normalize();
        Vector3 mid = (p0 + p1 + p2 + p3) * 0.25f;
        if (Vector3.Dot(n, mid - refCenter) < 0f) n = -n;
        b.QuadFlat(p0, p1, p2, p3, n);
    }

    private static void Loft(MeshBuf b, float[] zs, float[] yBot, float[] yTop, float[] halfW, Vector3 refCenter, float xOff = 0f)
    {
        int n = zs.Length;
        for (int i = 0; i + 1 < n; i++)
        {
            float z0 = zs[i], z1 = zs[i + 1];
            float w0 = halfW[i], w1 = halfW[i + 1];
            Vector3 l0b = new Vector3(xOff - w0, yBot[i], z0);
            Vector3 r0b = new Vector3(xOff + w0, yBot[i], z0);
            Vector3 l0t = new Vector3(xOff - w0, yTop[i], z0);
            Vector3 r0t = new Vector3(xOff + w0, yTop[i], z0);
            Vector3 l1b = new Vector3(xOff - w1, yBot[i + 1], z1);
            Vector3 r1b = new Vector3(xOff + w1, yBot[i + 1], z1);
            Vector3 l1t = new Vector3(xOff - w1, yTop[i + 1], z1);
            Vector3 r1t = new Vector3(xOff + w1, yTop[i + 1], z1);
            QuadAuto(b, l0t, r0t, r1t, l1t, refCenter);
            QuadAuto(b, l0b, r0b, r1b, l1b, refCenter);
            QuadAuto(b, l0b, l0t, l1t, l1b, refCenter);
            QuadAuto(b, r0b, r0t, r1t, r1b, refCenter);
        }
        float zf = zs[0], zl = zs[n - 1];
        Vector3 lfb = new Vector3(xOff - halfW[0], yBot[0], zf);
        Vector3 rfb = new Vector3(xOff + halfW[0], yBot[0], zf);
        Vector3 lft = new Vector3(xOff - halfW[0], yTop[0], zf);
        Vector3 rft = new Vector3(xOff + halfW[0], yTop[0], zf);
        QuadAuto(b, lfb, rfb, rft, lft, refCenter);
        Vector3 llb = new Vector3(xOff - halfW[n - 1], yBot[n - 1], zl);
        Vector3 rlb = new Vector3(xOff + halfW[n - 1], yBot[n - 1], zl);
        Vector3 llt = new Vector3(xOff - halfW[n - 1], yTop[n - 1], zl);
        Vector3 rlt = new Vector3(xOff + halfW[n - 1], yTop[n - 1], zl);
        QuadAuto(b, llb, rlb, rlt, llt, refCenter);
    }

    private static void AddBox(MeshBuf b, Vector3 center, Vector3 size, Vector3 refCenter)
    {
        float hw = size.x * 0.5f;
        float z0 = center.z - size.z * 0.5f;
        float z1 = center.z + size.z * 0.5f;
        float yb = center.y - size.y * 0.5f;
        float yt = center.y + size.y * 0.5f;
        float[] zs = { z0, z1 };
        float[] yBot = { yb, yb };
        float[] yTop = { yt, yt };
        float[] halfW = { hw, hw };
        Loft(b, zs, yBot, yTop, halfW, refCenter, center.x);
    }

    private static void AddCylinderX(MeshBuf b, Vector3 c, float r, float width, int sides, Vector3 refCenter)
    {
        float xL = c.x - width * 0.5f;
        float xR = c.x + width * 0.5f;
        for (int i = 0; i < sides; i++)
        {
            float a0 = (float)(i * Math.PI * 2.0 / sides);
            float a1 = (float)((i + 1) * Math.PI * 2.0 / sides);
            float cy0 = (float)Math.Cos(a0), sy0 = (float)Math.Sin(a0);
            float cy1 = (float)Math.Cos(a1), sy1 = (float)Math.Sin(a1);
            Vector3 n0 = new Vector3(0f, cy0, sy0);
            Vector3 n1 = new Vector3(0f, cy1, sy1);
            Vector3 p0L = new Vector3(xL, c.y + cy0 * r, c.z + sy0 * r);
            Vector3 p0R = new Vector3(xR, c.y + cy0 * r, c.z + sy0 * r);
            Vector3 p1L = new Vector3(xL, c.y + cy1 * r, c.z + sy1 * r);
            Vector3 p1R = new Vector3(xR, c.y + cy1 * r, c.z + sy1 * r);
            b.Quad(p0L, p0R, p1R, p1L, n0, n0, n1, n1);
            // caps（双面材质，法线沿 ±X）
            Vector3 cL = new Vector3(xL, c.y, c.z);
            Vector3 cR = new Vector3(xR, c.y, c.z);
            Vector3 nxR = Vector3.right;
            Vector3 nxL = Vector3.left;
            b.Tri(cR, p0R, p1R, nxR, nxR, nxR);
            b.Tri(cL, p0L, p1L, nxL, nxL, nxL);
        }
    }

    private static void AddWheels(MeshBuf dark, float[] zs, float[] xs, float y, float r, float width, Vector3 refCenter)
    {
        for (int i = 0; i < zs.Length; i++)
        {
            for (int j = 0; j < xs.Length; j++)
            {
                AddCylinderX(dark, new Vector3(xs[j], y, zs[i]), r, width, 10, refCenter);
            }
        }
    }

    private Mesh BuildSedanMesh(bool taxi)
    {
        CarMeshBuilder b = new CarMeshBuilder();
        Vector3 refC = new Vector3(0f, 0.72f, 0f);
        float[] zs = { -2.12f, -1.92f, -1.10f, 0.82f, 1.92f, 2.12f };
        float[] yb = { 0.42f, 0.30f, 0.28f, 0.28f, 0.30f, 0.40f };
        float[] yt = { 0.80f, 0.94f, 0.95f, 0.92f, 0.85f, 0.70f };
        float[] hw = { 0.76f, 0.89f, 0.90f, 0.90f, 0.87f, 0.78f };
        Loft(b.body, zs, yb, yt, hw, refC);

        float[] cz = { -1.10f, -0.64f, 0.08f, 0.78f };
        float[] cb = { 0.94f, 0.94f, 0.94f, 0.93f };
        float[] ct = { 0.95f, 1.42f, 1.45f, 0.94f };
        float[] ch = { 0.80f, 0.69f, 0.70f, 0.80f };
        Loft(b.dark, cz, cb, ct, ch, refC);
        AddBox(b.body, new Vector3(0f, 1.44f, -0.28f), new Vector3(1.34f, 0.06f, 0.72f), refC);

        AddBox(b.dark, new Vector3(-0.95f, 0.98f, 0.60f), new Vector3(0.14f, 0.08f, 0.20f), refC);
        AddBox(b.dark, new Vector3(0.95f, 0.98f, 0.60f), new Vector3(0.14f, 0.08f, 0.20f), refC);
        AddWheels(b.dark, new[] { -1.34f, 1.34f }, new[] { -0.83f, 0.83f }, 0.33f, 0.33f, 0.22f, refC);

        float[] lx = { -0.58f, 0.58f };
        for (int i = 0; i < lx.Length; i++)
        {
            AddBox(b.head, new Vector3(lx[i], 0.64f, 2.14f), new Vector3(0.34f, 0.11f, 0.10f), refC);
            AddBox(b.tail, new Vector3(lx[i] * 1.03f, 0.73f, -2.14f), new Vector3(0.38f, 0.10f, 0.10f), refC);
        }
        if (taxi) AddBox(b.head, new Vector3(0f, 1.57f, -0.10f), new Vector3(0.44f, 0.14f, 0.20f), refC);
        Mesh m = b.ToMesh(taxi ? "City_Traffic_TaxiMesh" : "City_Traffic_SedanMesh");
        _ownedMeshes.Add(m);
        return m;
    }

    private Mesh BuildVanMesh()
    {
        CarMeshBuilder b = new CarMeshBuilder();
        Vector3 refC = new Vector3(0f, 1.10f, 0f);
        float[] zs = { -2.50f, -2.34f, -1.50f, 1.30f, 2.28f, 2.50f };
        float[] yb = { 0.44f, 0.32f, 0.32f, 0.32f, 0.34f, 0.44f };
        float[] yt = { 2.16f, 2.26f, 2.28f, 2.26f, 1.46f, 1.06f };
        float[] hw = { 0.86f, 0.98f, 0.99f, 0.99f, 0.96f, 0.88f };
        Loft(b.body, zs, yb, yt, hw, refC);

        // 前挡风：贴合前倾顶面的深色面板
        QuadAuto(b.dark,
            new Vector3(-0.80f, 2.23f, 1.37f),
            new Vector3(0.80f, 2.23f, 1.37f),
            new Vector3(0.80f, 1.51f, 2.25f),
            new Vector3(-0.80f, 1.51f, 2.25f), refC);
        // 侧窗（前门）
        AddBox(b.dark, new Vector3(-1.01f, 1.68f, 0.50f), new Vector3(0.05f, 0.55f, 1.25f), refC);
        AddBox(b.dark, new Vector3(1.01f, 1.68f, 0.50f), new Vector3(0.05f, 0.55f, 1.25f), refC);
        // 后门中缝
        AddBox(b.dark, new Vector3(0f, 1.25f, -2.52f), new Vector3(0.05f, 1.50f, 0.06f), refC);
        AddWheels(b.dark, new[] { -1.65f, 1.65f }, new[] { -0.90f, 0.90f }, 0.36f, 0.36f, 0.24f, refC);

        float[] hx = { -0.62f, 0.62f };
        for (int i = 0; i < hx.Length; i++)
        {
            AddBox(b.head, new Vector3(hx[i], 0.86f, 2.52f), new Vector3(0.34f, 0.12f, 0.09f), refC);
            AddBox(b.tail, new Vector3(hx[i] * 1.15f, 1.35f, -2.52f), new Vector3(0.16f, 0.48f, 0.09f), refC);
        }
        Mesh m = b.ToMesh("City_Traffic_VanMesh");
        _ownedMeshes.Add(m);
        return m;
    }

    private Mesh BuildBusMesh()
    {
        CarMeshBuilder b = new CarMeshBuilder();
        Vector3 refC = new Vector3(0f, 1.30f, 0f);
        float[] zs = { -4.55f, -4.35f, -3.0f, 3.0f, 4.35f, 4.55f };
        float[] yb = { 0.50f, 0.36f, 0.34f, 0.34f, 0.36f, 0.48f };
        float[] yt = { 2.92f, 3.00f, 3.02f, 3.02f, 2.88f, 2.50f };
        float[] hw = { 0.96f, 1.10f, 1.12f, 1.12f, 1.10f, 0.98f };
        Loft(b.body, zs, yb, yt, hw, refC);

        // 侧窗带：三段深色玻璃，留出车身同色窗柱
        float[] winZ = { -2.55f, -0.50f, 1.55f };
        for (int i = 0; i < winZ.Length; i++)
        {
            AddBox(b.dark, new Vector3(-1.145f, 1.98f, winZ[i]), new Vector3(0.07f, 1.05f, 1.85f), refC);
            AddBox(b.dark, new Vector3(1.145f, 1.98f, winZ[i]), new Vector3(0.07f, 1.05f, 1.85f), refC);
        }
        // 前后风挡：凸出端面约 8cm，避免被车身端盖遮住
        AddBox(b.dark, new Vector3(0f, 2.02f, 4.58f), new Vector3(1.84f, 0.92f, 0.10f), refC);
        AddBox(b.dark, new Vector3(0f, 2.05f, -4.58f), new Vector3(1.80f, 0.95f, 0.10f), refC);
        AddBox(b.body, new Vector3(0f, 3.08f, -0.60f), new Vector3(1.55f, 0.16f, 2.30f), refC);
        AddWheels(b.dark, new[] { -2.95f, 2.95f }, new[] { -1.00f, 1.00f }, 0.46f, 0.46f, 0.26f, refC);

        float[] hx = { -0.80f, 0.80f };
        for (int i = 0; i < hx.Length; i++)
        {
            AddBox(b.head, new Vector3(hx[i], 0.92f, 4.58f), new Vector3(0.28f, 0.12f, 0.09f), refC);
            AddBox(b.tail, new Vector3(hx[i] * 1.05f, 1.05f, -4.58f), new Vector3(0.20f, 0.42f, 0.09f), refC);
        }
        AddBox(b.head, new Vector3(0f, 2.66f, 4.47f), new Vector3(1.10f, 0.20f, 0.10f), refC);
        Mesh m = b.ToMesh("City_Traffic_BusMesh");
        _ownedMeshes.Add(m);
        return m;
    }
}