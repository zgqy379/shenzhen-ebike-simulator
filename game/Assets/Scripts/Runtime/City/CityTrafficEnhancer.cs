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
        public float cruiseSpeed;
        public float baseLat;
        public float phase;
        public float desiredSpeed;
        public int stateCode; // 0=加速起步, 1=巡航, 2=跟车减速, 3=刹停让行
        public Renderer[] renderers;
        public bool renderOn = true;
    }

    /// <summary>供外部质量探针读取的车流个体行为快照（只读，不影响逻辑）。</summary>
    public struct TrafficAgentSample
    {
        public int index, type, dir, stateCode;
        public float speed, lat, desiredSpeed;
        public bool active;
    }

    public int SnapshotAgents(List<TrafficAgentSample> outList)
    {
        if (outList == null) return 0;
        for (int i = 0; i < _cars.Count; i++)
        {
            Car c = _cars[i];
            if (c == null || c.go == null) continue;
            outList.Add(new TrafficAgentSample
            {
                index = i, type = c.type, dir = c.dir, stateCode = c.stateCode,
                speed = c.speed, lat = c.lat, desiredSpeed = c.desiredSpeed, active = c.active
            });
        }
        return outList.Count;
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
        public readonly MeshBuf metal = new MeshBuf();
        public readonly MeshBuf glass = new MeshBuf();

        public int TriCount
        {
            get { return body.TriCount + dark.TriCount + head.TriCount + tail.TriCount + metal.TriCount + glass.TriCount; }
        }

        public Mesh ToMesh(string name)
        {
            MeshBuf[] slots = { body, dark, head, tail, metal, glass };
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
    private Material _metalMat;
    private Material _glassMat;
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
                    car.cruiseSpeed = lane.speed * (0.86f + (float)_rng.NextDouble() * 0.26f);
                    car.baseLat = lane.lat;
                    car.phase = (float)_rng.NextDouble() * 6.283185f;
                    car.speed = car.cruiseSpeed * (0.65f + 0.3f * (float)_rng.NextDouble());
                    car.desiredSpeed = car.cruiseSpeed;
                    car.go = CreateCarObject(li, ci, car.type, PickBodyMat(car.type, li, ci));
                    car.tf = car.go.transform;
                    car.renderers = car.go.GetComponentsInChildren<Renderer>(true);
                    car.renderOn = true;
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
        int n = _cars.Count;

        // 1) 先算期望速度（基于上一时刻的车间距与巡航微波动），避免遍历顺序偏置
        float[] prevS = new float[n];
        float[] prevSpd = new float[n];
        for (int i = 0; i < n; i++) { prevS[i] = _cars[i].s; prevSpd[i] = _cars[i].speed; }

        float tNow = Time.time;
        for (int i = 0; i < n; i++)
        {
            Car car = _cars[i];
            if (car.go == null) continue;
            float leadGap = 999f, leadSpd = 0f;
            for (int j = 0; j < n; j++)
            {
                if (i == j) continue;
                Car o = _cars[j];
                if (!o.active || o.laneId != car.laneId || o.dir != car.dir) continue;
                float gap = (prevS[j] - prevS[i]) * car.dir;
                if (gap > 0.5f && gap < leadGap) { leadGap = gap; leadSpd = prevSpd[j]; }
            }
            float cruiseMod = car.cruiseSpeed * (1f + 0.07f * Mathf.Sin(tNow * 0.31f + car.phase));
            float want = cruiseMod;
            int st = 1;
            if (leadGap < 6.8f) { want = 0f; st = 3; }
            else if (leadGap < 26f)
            {
                float ratio = Mathf.Clamp01((leadGap - 6.8f) / 19.2f);
                want = Mathf.Min(cruiseMod, leadSpd * ratio + cruiseMod * ratio * 0.35f);
                st = 2;
            }
            if (st == 1 && car.speed < car.desiredSpeed - 0.3f) st = 0; // 起步加速段
            car.desiredSpeed = want;
            car.stateCode = st;
        }

        // 2) 平滑加减速 + 位置积分 + 横向微偏摆
        for (int i = 0; i < n; i++)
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
                        car.speed = car.cruiseSpeed * 0.5f;
                    }
                    else continue;
                }
                float accel = car.speed < car.desiredSpeed ? 1.8f : 3.6f;
                car.speed = Mathf.MoveTowards(car.speed, car.desiredSpeed, accel * dt);
                car.s += car.speed * dt;
                if (car.s > total - 10f || car.s > playerS + SpawnAheadMax)
                {
                    if (playerS < total - 34f)
                    {
                        car.s = Mathf.Max(5f, playerS - 27f - (float)_rng.NextDouble() * 8f);
                        car.speed = car.cruiseSpeed * 0.6f;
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
                        car.speed = car.cruiseSpeed * 0.5f;
                    }
                    else continue;
                }
                float accel = car.speed < car.desiredSpeed ? 1.8f : 3.6f;
                car.speed = Mathf.MoveTowards(car.speed, car.desiredSpeed, accel * dt);
                car.s -= car.speed * dt;
                if (car.s < playerS - SpawnBehindMin)
                {
                    float ns = playerS + 128f + (float)_rng.NextDouble() * 36f;
                    if (ns < total - 8f)
                    {
                        car.s = ns;
                        car.speed = car.cruiseSpeed * 0.6f;
                    }
                    else
                    {
                        car.active = false;
                        car.go.SetActive(false);
                        continue;
                    }
                }
            }
            car.lat = car.baseLat + Mathf.Sin(tNow * 0.23f + car.phase) * 0.11f;
            PlaceCar(car);
            // 视距 Renderer 窗口（66m 内开启、78m 外关闭）：远处几像素小车关闭主 Pass 与阴影 Pass 批次，视觉无损并大幅降低峰值 DC
            float dS = Mathf.Abs(car.s - playerS);
            bool wantRender = car.renderOn ? (dS < 78f) : (dS < 66f);
            if (wantRender != car.renderOn && car.renderers != null)
            {
                car.renderOn = wantRender;
                for (int ri = 0; ri < car.renderers.Length; ri++)
                    if (car.renderers[ri] != null) car.renderers[ri].enabled = wantRender;
            }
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
        SetupMat(_darkMat, new Color(0.032f, 0.035f, 0.040f), 0.26f, 0.08f);
        _metalMat = CloneSourceMat(srcMetal, "City_Traffic_ChromeAlloy");
        SetupMat(_metalMat, new Color(0.80f, 0.82f, 0.85f), 0.88f, 0.90f);
        _glassMat = CloneSourceMat(srcMetal, "City_Traffic_Glass");
        SetupMat(_glassMat, new Color(0.055f, 0.075f, 0.105f), 0.94f, 0.52f);
        _lightMat = CloneSourceMat(srcLamp != null ? srcLamp : srcMetal, "City_Traffic_HeadLight");
        SetupMat(_lightMat, new Color(1f, 0.94f, 0.80f), 0.35f, 0f);
        EnableEmission(_lightMat, new Color(1f, 0.93f, 0.78f) * 2.2f);
        _tailMat = CloneSourceMat(srcMetal, "City_Traffic_TailLight");
        SetupMat(_tailMat, new Color(0.55f, 0.04f, 0.03f), 0.40f, 0f);
        EnableEmission(_tailMat, new Color(1f, 0.12f, 0.06f) * 2.4f);

        AddBodyMat(srcMetal, "white", new Color(0.82f, 0.84f, 0.86f), 0.70f, 0.20f);
        AddBodyMat(srcMetal, "silver", new Color(0.58f, 0.61f, 0.65f), 0.72f, 0.38f);
        AddBodyMat(srcMetal, "graphite", new Color(0.14f, 0.15f, 0.18f), 0.68f, 0.32f);
        AddBodyMat(srcMetal, "blue", new Color(0.11f, 0.24f, 0.46f), 0.70f, 0.24f);
        AddBodyMat(srcMetal, "taxi", new Color(0.04f, 0.50f, 0.47f), 0.70f, 0.20f);
        AddBodyMat(srcMetal, "bus", new Color(0.24f, 0.52f, 0.68f), 0.66f, 0.18f);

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
        mr.sharedMaterials = new[] { bodyMat, _darkMat, _lightMat, _tailMat, _metalMat, _glassMat };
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

    private static void AddCylinderZ(MeshBuf b, Vector3 c, float r, float len, int sides, Vector3 refCenter)
    {
        float zA = c.z - len * 0.5f, zB = c.z + len * 0.5f;
        for (int i = 0; i < sides; i++)
        {
            float a0 = (float)(i * Math.PI * 2.0 / sides), a1 = (float)((i + 1) * Math.PI * 2.0 / sides);
            float c0 = (float)Math.Cos(a0), s0 = (float)Math.Sin(a0), c1 = (float)Math.Cos(a1), s1 = (float)Math.Sin(a1);
            Vector3 n0 = new Vector3(c0, s0, 0f), n1 = new Vector3(c1, s1, 0f);
            Vector3 p0A = new Vector3(c.x + c0 * r, c.y + s0 * r, zA), p0B = new Vector3(c.x + c0 * r, c.y + s0 * r, zB);
            Vector3 p1A = new Vector3(c.x + c1 * r, c.y + s1 * r, zA), p1B = new Vector3(c.x + c1 * r, c.y + s1 * r, zB);
            b.Quad(p0A, p0B, p1B, p1A, n0, n0, n1, n1);
            Vector3 nB = Vector3.forward, nF = Vector3.back;
            b.Tri(new Vector3(c.x, c.y, zB), p0B, p1B, nB, nB, nB);
            b.Tri(new Vector3(c.x, c.y, zA), p0A, p1A, nF, nF, nF);
        }
    }

    private static void AddOrientedBox(MeshBuf b, Vector3 center, Vector3 axR, Vector3 axU, Vector3 axF, Vector3 size)
    {
        Vector3 r = axR.normalized * (size.x * 0.5f), u = axU.normalized * (size.y * 0.5f), f = axF.normalized * (size.z * 0.5f);
        Vector3 p000 = center - r - u - f, p100 = center + r - u - f, p110 = center + r + u - f, p010 = center - r + u - f;
        Vector3 p001 = center - r - u + f, p101 = center + r - u + f, p111 = center + r + u + f, p011 = center - r + u + f;
        Vector3 nR = axR.normalized, nU = axU.normalized, nF = axF.normalized;
        b.QuadFlat(p010, p110, p111, p011, nU); b.QuadFlat(p000, p001, p101, p100, -nU);
        b.QuadFlat(p100, p101, p111, p110, nR); b.QuadFlat(p000, p010, p011, p001, -nR);
        b.QuadFlat(p001, p011, p111, p101, nF); b.QuadFlat(p000, p100, p110, p010, -nF);
    }

    private static void AddRingX(MeshBuf b, Vector3 c, float rOut, float rIn, float thick, int sides)
    {
        float xF = c.x + thick * 0.5f, xB = c.x - thick * 0.5f;
        for (int i = 0; i < sides; i++)
        {
            float a0 = (float)(i * Math.PI * 2.0 / sides), a1 = (float)((i + 1) * Math.PI * 2.0 / sides);
            Vector3 n0 = new Vector3(0f, (float)Math.Cos(a0), (float)Math.Sin(a0));
            Vector3 n1 = new Vector3(0f, (float)Math.Cos(a1), (float)Math.Sin(a1));
            Vector3 o0F = new Vector3(xF, c.y + n0.y * rOut, c.z + n0.z * rOut), o1F = new Vector3(xF, c.y + n1.y * rOut, c.z + n1.z * rOut);
            Vector3 i0F = new Vector3(xF, c.y + n0.y * rIn, c.z + n0.z * rIn), i1F = new Vector3(xF, c.y + n1.y * rIn, c.z + n1.z * rIn);
            Vector3 o0B = new Vector3(xB, c.y + n0.y * rOut, c.z + n0.z * rOut), o1B = new Vector3(xB, c.y + n1.y * rOut, c.z + n1.z * rOut);
            Vector3 i0B = new Vector3(xB, c.y + n0.y * rIn, c.z + n0.z * rIn), i1B = new Vector3(xB, c.y + n1.y * rIn, c.z + n1.z * rIn);
            b.Quad(o0B, o0F, o1F, o1B, n0, n0, n1, n1);
            b.Quad(i0F, i0B, i1B, i1F, -n0, -n0, -n1, -n1);
            Vector3 nxF = Vector3.right, nxB = Vector3.left;
            b.QuadFlat(o0F, o1F, i1F, i0F, nxF);
            b.QuadFlat(o0B, o1B, i1B, i0B, nxB);
        }
    }

    private static void AddAlloyWheel(CarMeshBuilder b, Vector3 c, float tireR, float width, int sideSign, Vector3 refC)
    {
        // r9HD_Final7c：中空胎圈（外胎面 + 两侧环形胎唇），去掉挡住轮毂的实心黑色外端圆盘
        int sides = 32;
        float xL = c.x - width * 0.5f, xR = c.x + width * 0.5f;
        for (int i = 0; i < sides; i++)
        {
            float a0 = (float)(i * Math.PI * 2.0 / sides), a1 = (float)((i + 1) * Math.PI * 2.0 / sides);
            float c0 = (float)Math.Cos(a0), s0 = (float)Math.Sin(a0), c1 = (float)Math.Cos(a1), s1 = (float)Math.Sin(a1);
            Vector3 n0 = new Vector3(0f, c0, s0), n1 = new Vector3(0f, c1, s1);
            Vector3 p0L = new Vector3(xL, c.y + c0 * tireR, c.z + s0 * tireR);
            Vector3 p0R = new Vector3(xR, c.y + c0 * tireR, c.z + s0 * tireR);
            Vector3 p1L = new Vector3(xL, c.y + c1 * tireR, c.z + s1 * tireR);
            Vector3 p1R = new Vector3(xR, c.y + c1 * tireR, c.z + s1 * tireR);
            b.dark.Quad(p0L, p0R, p1R, p1L, n0, n0, n1, n1);
        }
        AddRingX(b.dark, new Vector3(xL + 0.006f, c.y, c.z), tireR, tireR * 0.66f, 0.016f, 32);
        AddRingX(b.dark, new Vector3(xR - 0.006f, c.y, c.z), tireR, tireR * 0.66f, 0.016f, 32);
        // 轮腔深处刹车碟与金属碟缘（透过辐条间隙可见）
        float xBrake = c.x + sideSign * (width * 0.5f - 0.056f);
        AddCylinderX(b.dark, new Vector3(xBrake, c.y, c.z), tireR * 0.62f, 0.012f, 28, refC);
        AddRingX(b.metal, new Vector3(xBrake + sideSign * 0.007f, c.y, c.z), tireR * 0.63f, tireR * 0.59f, 0.006f, 28);
        // 凸出于胎面外端的亮银铝合金唇圈（清晰可见）
        float xLip = c.x + sideSign * (width * 0.5f - 0.004f);
        AddRingX(b.metal, new Vector3(xLip, c.y, c.z), tireR * 0.69f, tireR * 0.575f, 0.018f, 32);
        // 10 根真实厚度镂空铝合金辐条（从中心盖一直延伸到轮圈内沿，前方零遮挡）
        float xSpoke = c.x + sideSign * (width * 0.5f - 0.016f);
        Vector3 hubSpokeC = new Vector3(xSpoke, c.y, c.z);
        Vector3 axX = Vector3.right * sideSign;
        for (int k = 0; k < 10; k++)
        {
            float a = (float)(k * Math.PI * 2.0 / 10.0);
            Vector3 rad = new Vector3(0f, (float)Math.Cos(a), (float)Math.Sin(a));
            Vector3 tan = new Vector3(0f, -(float)Math.Sin(a), (float)Math.Cos(a));
            AddOrientedBox(b.metal, hubSpokeC + rad * (tireR * 0.37f), axX, rad, tan, new Vector3(0.020f, tireR * 0.45f, tireR * 0.108f));
        }
        AddCylinderX(b.metal, new Vector3(xSpoke + sideSign * 0.006f, c.y, c.z), tireR * 0.175f, 0.030f, 20, refC);
        AddCylinderX(b.dark, new Vector3(xSpoke + sideSign * 0.023f, c.y, c.z), tireR * 0.070f, 0.010f, 14, refC);
    }

    private static float Catmull(float p0, float p1, float p2, float p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    // r9HD_Final7c 平滑圆角矩形多截面放样：Z 向 Catmull-Rom 加密 + 16 点圆角矩形截面 + 平滑顶点法线（侧直边保持竖直保证附件贴合）
    private static void LoftRounded(MeshBuf b, float[] zs, float[] yBot, float[] yTop, float[] halfW, Vector3 refCenter, float roundness, float topScale)
    {
        int n = zs.Length;
        if (n < 2) return;
        List<float> rz = new List<float>(), rb = new List<float>(), rt = new List<float>(), rw = new List<float>();
        for (int k = 0; k < n - 1; k++)
        {
            int k0 = Math.Max(0, k - 1), k1 = k, k2 = k + 1, k3 = Math.Min(n - 1, k + 2);
            int steps = (k == n - 2) ? 3 : 3;
            for (int s = 0; s < steps; s++)
            {
                float t = (float)s / steps;
                rz.Add(Catmull(zs[k0], zs[k1], zs[k2], zs[k3], t));
                rb.Add(Catmull(yBot[k0], yBot[k1], yBot[k2], yBot[k3], t));
                rt.Add(Catmull(yTop[k0], yTop[k1], yTop[k2], yTop[k3], t));
                rw.Add(Catmull(halfW[k0], halfW[k1], halfW[k2], halfW[k3], t));
            }
        }
        rz.Add(zs[n - 1]); rb.Add(yBot[n - 1]); rt.Add(yTop[n - 1]); rw.Add(halfW[n - 1]);
        int m = rz.Count;
        for (int i = 0; i < m; i++) if (rt[i] < rb[i] + 0.025f) rt[i] = rb[i] + 0.025f;

        Vector3[,] P = new Vector3[m, 16];
        Vector3[,] N = new Vector3[m, 16];
        const float c45 = 0.70710678f;
        for (int i = 0; i < m; i++)
        {
            float yb = rb[i], yt = rt[i], w = rw[i], z = rz[i];
            float yc = (yb + yt) * 0.5f, hh = (yt - yb) * 0.5f;
            float rc = Mathf.Min(roundness, Mathf.Min(w, hh) * 0.46f);
            float camber = Mathf.Min(0.022f, hh * 0.10f);
            Vector2[] q = new Vector2[16]
            {
                new Vector2(w - rc, yb),
                new Vector2(w - rc + rc * c45, yb + rc - rc * c45),
                new Vector2(w, yb + rc),
                new Vector2(w, yc),
                new Vector2(w, yt - rc),
                new Vector2(w - rc + rc * c45, yt - rc + rc * c45),
                new Vector2(w - rc, yt),
                new Vector2(0f, yt + camber),
                new Vector2(-w + rc, yt),
                new Vector2(-w + rc - rc * c45, yt - rc + rc * c45),
                new Vector2(-w, yt - rc),
                new Vector2(-w, yc),
                new Vector2(-w, yb + rc),
                new Vector2(-w + rc - rc * c45, yb + rc - rc * c45),
                new Vector2(-w + rc, yb),
                new Vector2(0f, yb)
            };
            for (int j = 0; j < 16; j++)
            {
                float x = q[j].x, y = q[j].y;
                if (y > yc && Mathf.Abs(topScale - 1f) > 1e-4f)
                {
                    float f = (y - yb) / Mathf.Max(0.001f, yt - yb);
                    x *= (1f - (1f - topScale) * f);
                }
                P[i, j] = new Vector3(x, y, z);
            }
        }
        for (int i = 0; i < m; i++)
        {
            int i0 = Math.Max(0, i - 1), i1 = Math.Min(m - 1, i + 1);
            float yc = (rb[i] + rt[i]) * 0.5f;
            for (int j = 0; j < 16; j++)
            {
                Vector3 dt = P[i, (j + 1) % 16] - P[i, (j + 15) % 16];
                Vector3 dz = P[i1, j] - P[i0, j];
                Vector3 nn = Vector3.Cross(dt, dz);
                if (nn.sqrMagnitude < 1e-10f) nn = new Vector3(P[i, j].x, P[i, j].y - yc, 0f);
                nn.Normalize();
                Vector3 radial = new Vector3(P[i, j].x, P[i, j].y - yc, 0f);
                if (Vector3.Dot(nn, radial) < 0f) nn = -nn;
                N[i, j] = nn;
            }
        }
        for (int i = 0; i + 1 < m; i++)
        {
            for (int j = 0; j < 16; j++)
            {
                int jn = (j + 1) % 16;
                b.Quad(P[i, j], P[i + 1, j], P[i + 1, jn], P[i, jn], N[i, j], N[i + 1, j], N[i + 1, jn], N[i, jn]);
            }
        }
        Vector3 cBack = new Vector3(0f, (rb[0] + rt[0]) * 0.5f, rz[0] - 0.005f);
        Vector3 nBack = new Vector3(0f, 0f, -1f);
        for (int j = 0; j < 16; j++) b.Tri(cBack, P[0, (j + 1) % 16], P[0, j], nBack, nBack, nBack);
        Vector3 cFront = new Vector3(0f, (rb[m - 1] + rt[m - 1]) * 0.5f, rz[m - 1] + 0.005f);
        Vector3 nFront = new Vector3(0f, 0f, 1f);
        for (int j = 0; j < 16; j++) b.Tri(cFront, P[m - 1, j], P[m - 1, (j + 1) % 16], nFront, nFront, nFront);
    }

    private static void AddWheels(CarMeshBuilder b, float[] zs, float[] xs, float y, float r, float width, Vector3 refCenter)
    {
        for (int i = 0; i < zs.Length; i++)
            for (int j = 0; j < xs.Length; j++)
            {
                int sideSign = xs[j] >= 0f ? 1 : -1;
                AddAlloyWheel(b, new Vector3(xs[j], y, zs[i]), r, width, sideSign, refCenter);
            }
    }

    private static void AddMirror(CarMeshBuilder b, Vector3 stemRoot, Vector3 shellCenter, Vector3 shellSize, Vector3 refC)
    {
        Vector3 mid = (stemRoot + shellCenter) * 0.5f;
        Vector3 dir = (shellCenter - stemRoot);
        float len = Mathf.Max(0.03f, dir.magnitude);
        Vector3 axF = dir.normalized;
        Vector3 axR = Vector3.Cross(Vector3.up, axF).normalized;
        Vector3 axU = Vector3.Cross(axF, axR).normalized;
        AddOrientedBox(b.dark, mid, axR, axU, axF, new Vector3(0.028f, 0.026f, len));
        // 车身同色流线椭球镜壳（平滑曲面）
        int lon = 14, lat = 8;
        Vector3 rad = shellSize * 0.55f;
        for (int j = 0; j < lat; j++)
        {
            float t0 = (float)(j * Math.PI / lat), t1 = (float)((j + 1) * Math.PI / lat);
            for (int i = 0; i < lon; i++)
            {
                float p0 = (float)(i * Math.PI * 2.0 / lon), p1 = (float)((i + 1) * Math.PI * 2.0 / lon);
                Vector3 q00 = EllipsoidPt(shellCenter, rad, t0, p0), q10 = EllipsoidPt(shellCenter, rad, t1, p0);
                Vector3 q11 = EllipsoidPt(shellCenter, rad, t1, p1), q01 = EllipsoidPt(shellCenter, rad, t0, p1);
                Vector3 n00 = EllipsoidN(shellCenter, rad, q00), n10 = EllipsoidN(shellCenter, rad, q10);
                Vector3 n11 = EllipsoidN(shellCenter, rad, q11), n01 = EllipsoidN(shellCenter, rad, q01);
                b.body.Quad(q00, q10, q11, q01, n00, n10, n11, n01);
            }
        }
        // 镜面（朝向车尾 -Z 的镜片）
        AddBox(b.glass, shellCenter + new Vector3(0f, 0f, -shellSize.z * 0.50f), new Vector3(shellSize.x * 0.72f, shellSize.y * 0.66f, 0.014f), refC);
    }

    private static Vector3 EllipsoidPt(Vector3 c, Vector3 rad, float t, float p)
    {
        return c + new Vector3(rad.x * (float)Math.Sin(t) * (float)Math.Cos(p), rad.y * (float)Math.Cos(t), rad.z * (float)Math.Sin(t) * (float)Math.Sin(p));
    }

    private static Vector3 EllipsoidN(Vector3 c, Vector3 rad, Vector3 p)
    {
        Vector3 d = p - c;
        return new Vector3(d.x / (rad.x * rad.x), d.y / (rad.y * rad.y), d.z / (rad.z * rad.z)).normalized;
    }

    private static void AddPlate(CarMeshBuilder b, Vector3 center, bool front, Vector3 refC)
    {
        float zf = center.z;
        float dz = front ? 1f : -1f;
        AddBox(b.dark, center, new Vector3(0.45f, 0.135f, 0.024f), refC);
        AddBox(b.metal, center + new Vector3(0f, 0f, dz * 0.010f), new Vector3(0.40f, 0.105f, 0.012f), refC);
        // 号牌黑字块（模拟一排字符）
        for (int k = 0; k < 5; k++)
            AddBox(b.dark, center + new Vector3(-0.13f + k * 0.065f, 0f, dz * 0.017f), new Vector3(0.032f, 0.056f, 0.005f), refC);
    }

    private Mesh BuildSedanMesh(bool taxi)
    {
        CarMeshBuilder b = new CarMeshBuilder();
        Vector3 refC = new Vector3(0f, 0.72f, 0f);
        // r9HD_Final7c：10 控制截面流线车身（Catmull-Rom 加密成 28 截面 + 圆角肩线平滑法线），侧直边保证门把手/侧裙贴合
        float[] zs = { -2.13f, -2.02f, -1.62f, -1.08f, 0.38f, 0.86f, 1.40f, 1.90f, 2.07f, 2.14f };
        float[] yb = { 0.45f, 0.33f, 0.28f, 0.28f, 0.28f, 0.28f, 0.29f, 0.32f, 0.35f, 0.36f };
        float[] yt = { 0.76f, 0.89f, 0.94f, 0.94f, 0.93f, 0.92f, 0.90f, 0.85f, 0.77f, 0.72f };
        float[] hw = { 0.75f, 0.85f, 0.895f, 0.90f, 0.90f, 0.90f, 0.885f, 0.85f, 0.79f, 0.72f };
        LoftRounded(b.body, zs, yb, yt, hw, refC, 0.055f, 1f);

        // 内倾斜面侧窗 + 全景天幕玻璃顶（顶宽为底宽 87%，流畅溜背造型）
        float[] cz = { -1.15f, -1.04f, -0.74f, -0.60f, -0.05f, 0.10f, 0.64f, 0.80f };
        float[] cb = { 0.93f, 0.93f, 0.93f, 0.93f, 0.93f, 0.93f, 0.93f, 0.93f };
        float[] ct = { 0.95f, 1.32f, 1.42f, 1.435f, 1.435f, 1.425f, 1.33f, 0.95f };
        float[] ch = { 0.79f, 0.785f, 0.78f, 0.78f, 0.78f, 0.78f, 0.785f, 0.79f };
        LoftRounded(b.glass, cz, cb, ct, ch, refC, 0.035f, 0.87f);

        AddMirror(b, new Vector3(-0.80f, 0.98f, 0.60f), new Vector3(-0.97f, 1.01f, 0.62f), new Vector3(0.19f, 0.11f, 0.22f), refC);
        AddMirror(b, new Vector3(0.80f, 0.98f, 0.60f), new Vector3(0.97f, 1.01f, 0.62f), new Vector3(0.19f, 0.11f, 0.22f), refC);
        AddWheels(b, new[] { -1.34f, 1.34f }, new[] { -0.83f, 0.83f }, 0.33f, 0.33f, 0.22f, refC);

        float[] lx = { -0.58f, 0.58f };
        for (int i = 0; i < lx.Length; i++)
        {
            AddBox(b.head, new Vector3(lx[i], 0.64f, 2.14f), new Vector3(0.34f, 0.11f, 0.10f), refC);
            AddBox(b.tail, new Vector3(lx[i] * 1.03f, 0.73f, -2.14f), new Vector3(0.38f, 0.10f, 0.10f), refC);
        }
        if (taxi) AddBox(b.head, new Vector3(0f, 1.57f, -0.10f), new Vector3(0.44f, 0.14f, 0.20f), refC);
        AddSedanDetails(b, refC);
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
        LoftRounded(b.body, zs, yb, yt, hw, refC, 0.085f, 1f);

        // 前挡风：贴合前倾顶面的深色面板
        QuadAuto(b.glass,
            new Vector3(-0.80f, 2.23f, 1.37f),
            new Vector3(0.80f, 2.23f, 1.37f),
            new Vector3(0.80f, 1.51f, 2.25f),
            new Vector3(-0.80f, 1.51f, 2.25f), refC);
        // 侧窗（前门）
        AddBox(b.glass, new Vector3(-1.01f, 1.68f, 0.50f), new Vector3(0.05f, 0.55f, 1.25f), refC);
        AddBox(b.glass, new Vector3(1.01f, 1.68f, 0.50f), new Vector3(0.05f, 0.55f, 1.25f), refC);
        AddMirror(b, new Vector3(-0.98f, 1.52f, 1.30f), new Vector3(-1.17f, 1.58f, 1.34f), new Vector3(0.16f, 0.18f, 0.18f), refC);
        AddMirror(b, new Vector3(0.98f, 1.52f, 1.30f), new Vector3(1.17f, 1.58f, 1.34f), new Vector3(0.16f, 0.18f, 0.18f), refC);
        // 后门中缝
        AddBox(b.dark, new Vector3(0f, 1.25f, -2.52f), new Vector3(0.05f, 1.50f, 0.06f), refC);
        AddWheels(b, new[] { -1.65f, 1.65f }, new[] { -0.90f, 0.90f }, 0.36f, 0.36f, 0.24f, refC);

        float[] hx = { -0.62f, 0.62f };
        for (int i = 0; i < hx.Length; i++)
        {
            AddBox(b.head, new Vector3(hx[i], 0.86f, 2.52f), new Vector3(0.34f, 0.12f, 0.09f), refC);
            AddBox(b.tail, new Vector3(hx[i] * 1.15f, 1.35f, -2.52f), new Vector3(0.16f, 0.48f, 0.09f), refC);
        }
        AddVanDetails(b, refC);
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
        LoftRounded(b.body, zs, yb, yt, hw, refC, 0.095f, 1f);

        // 侧窗带：三段深色玻璃，留出车身同色窗柱
        float[] winZ = { -2.55f, -0.50f, 1.55f };
        for (int i = 0; i < winZ.Length; i++)
        {
            AddBox(b.glass, new Vector3(-1.145f, 1.98f, winZ[i]), new Vector3(0.07f, 1.05f, 1.85f), refC);
            AddBox(b.glass, new Vector3(1.145f, 1.98f, winZ[i]), new Vector3(0.07f, 1.05f, 1.85f), refC);
        }
        // 前后风挡：凸出端面约 8cm，避免被车身端盖遮住
        AddBox(b.glass, new Vector3(0f, 2.02f, 4.58f), new Vector3(1.84f, 0.92f, 0.10f), refC);
        AddBox(b.glass, new Vector3(0f, 2.05f, -4.58f), new Vector3(1.80f, 0.95f, 0.10f), refC);
        AddBox(b.body, new Vector3(0f, 3.08f, -0.60f), new Vector3(1.55f, 0.16f, 2.30f), refC);
        AddWheels(b, new[] { -2.95f, 2.95f }, new[] { -1.00f, 1.00f }, 0.46f, 0.46f, 0.26f, refC);

        float[] hx = { -0.80f, 0.80f };
        for (int i = 0; i < hx.Length; i++)
        {
            AddBox(b.head, new Vector3(hx[i], 0.92f, 4.58f), new Vector3(0.28f, 0.12f, 0.09f), refC);
            AddBox(b.tail, new Vector3(hx[i] * 1.05f, 1.05f, -4.58f), new Vector3(0.20f, 0.42f, 0.09f), refC);
        }
        AddBox(b.head, new Vector3(0f, 2.66f, 4.47f), new Vector3(1.10f, 0.20f, 0.10f), refC);
        AddBusDetails(b, refC);
        Mesh m = b.ToMesh("City_Traffic_BusMesh");
        _ownedMeshes.Add(m);
        return m;
    }

    // r9HD_Final7 四轮车高模精修：6 个材质槽 (body/dark/head/tail/metal/glass)，仅新增 metal/glass 两个槽位，零新增 Renderer。
    private static void AddSedanDetails(CarMeshBuilder b, Vector3 refC)
    {
        for (int s = -1; s <= 1; s += 2)
        {
            // 镀铬门把手（外凸立体）
            AddBox(b.metal, new Vector3(s * 0.908f, 0.84f, 0.24f), new Vector3(0.034f, 0.028f, 0.14f), refC);
            AddBox(b.metal, new Vector3(s * 0.908f, 0.84f, -0.66f), new Vector3(0.034f, 0.028f, 0.14f), refC);
            // 黑色侧裙包围 + 车门下沿镀铬饰条
            AddBox(b.dark, new Vector3(s * 0.895f, 0.34f, -0.06f), new Vector3(0.036f, 0.055f, 3.10f), refC);
            AddBox(b.metal, new Vector3(s * 0.902f, 0.40f, -0.06f), new Vector3(0.018f, 0.016f, 2.95f), refC);
            // 车窗下沿镀铬水切条（贴合新玻璃座舱底沿 x≈0.78）
            AddBox(b.metal, new Vector3(s * 0.786f, 0.938f, -0.16f), new Vector3(0.020f, 0.018f, 1.86f), refC);
            // 黑色门缝细线（前/后门缝）
            AddBox(b.dark, new Vector3(s * 0.903f, 0.62f, 0.66f), new Vector3(0.010f, 0.42f, 0.014f), refC);
            AddBox(b.dark, new Vector3(s * 0.903f, 0.62f, -0.38f), new Vector3(0.010f, 0.42f, 0.014f), refC);
            // r9HD_Final9：移除轮眉外凸方块饰条（避免轮廓外缘出现齿轮状毛刺，保留 LoftRounded 平滑车身原生轮拱曲面）
            // 前大灯外框镀铬下眉 + 底部 LED 日行灯导光条（发光槽）
            AddBox(b.metal, new Vector3(s * 0.58f, 0.575f, 2.145f), new Vector3(0.35f, 0.018f, 0.03f), refC);
            AddBox(b.head, new Vector3(s * 0.58f, 0.565f, 2.152f), new Vector3(0.30f, 0.014f, 0.014f), refC);
        }
        // 前脸镀铬格栅外框 + 5 根镀铬横条 + 中央圆徽标
        AddBox(b.dark, new Vector3(0f, 0.565f, 2.128f), new Vector3(0.86f, 0.17f, 0.03f), refC);
        for (int k = 0; k < 5; k++) AddBox(b.metal, new Vector3(0f, 0.495f + k * 0.033f, 2.148f), new Vector3(0.80f, 0.013f, 0.018f), refC);
        AddBox(b.metal, new Vector3(0f, 0.565f, 2.16f), new Vector3(0.075f, 0.055f, 0.022f), refC);
        // 下格栅与镀铬前唇
        AddBox(b.dark, new Vector3(0f, 0.36f, 2.13f), new Vector3(1.20f, 0.075f, 0.06f), refC);
        AddBox(b.metal, new Vector3(0f, 0.318f, 2.155f), new Vector3(1.22f, 0.016f, 0.025f), refC);
        // 雾灯透镜（左右下格栅端）
        AddBox(b.head, new Vector3(-0.52f, 0.36f, 2.165f), new Vector3(0.085f, 0.034f, 0.016f), refC);
        AddBox(b.head, new Vector3(0.52f, 0.36f, 2.165f), new Vector3(0.085f, 0.034f, 0.016f), refC);
        // 前后白底黑字号牌
        AddPlate(b, new Vector3(0f, 0.49f, 2.16f), true, refC);
        AddPlate(b, new Vector3(0f, 0.58f, -2.155f), false, refC);
        // 镀铬双出排气尾喉（圆柱+内孔）与鲨鱼鳍天线、高位刹车灯、雨刮
        AddCylinderZ(b.metal, new Vector3(-0.58f, 0.30f, -2.14f), 0.043f, 0.13f, 18, refC);
        AddCylinderZ(b.dark, new Vector3(-0.58f, 0.30f, -2.145f), 0.031f, 0.14f, 14, refC);
        Loft(b.dark, new[] { -0.82f, -0.68f, -0.56f }, new[] { 1.46f, 1.46f, 1.46f }, new[] { 1.47f, 1.60f, 1.47f }, new[] { 0.012f, 0.030f, 0.012f }, refC);
        AddBox(b.tail, new Vector3(0f, 1.03f, -1.12f), new Vector3(0.34f, 0.026f, 0.05f), refC);
        AddBox(b.dark, new Vector3(-0.34f, 0.975f, 0.80f), new Vector3(0.52f, 0.018f, 0.022f), refC);
        AddBox(b.dark, new Vector3(0.32f, 0.975f, 0.80f), new Vector3(0.46f, 0.018f, 0.022f), refC);
    }

    private static void AddVanDetails(CarMeshBuilder b, Vector3 refC)
    {
        for (int s = -1; s <= 1; s += 2)
        {
            // 侧滑门导轨与亮铬门把手
            AddBox(b.dark, new Vector3(s * 1.00f, 1.34f, -0.45f), new Vector3(0.026f, 0.024f, 2.1f), refC);
            AddBox(b.metal, new Vector3(s * 1.015f, 1.44f, 0.55f), new Vector3(0.032f, 0.03f, 0.15f), refC);
            AddBox(b.metal, new Vector3(s * 1.015f, 1.44f, -0.15f), new Vector3(0.032f, 0.03f, 0.15f), refC);
            // 侧下包围防撞条 + 镀铬饰条
            AddBox(b.dark, new Vector3(s * 0.99f, 0.50f, -0.10f), new Vector3(0.04f, 0.07f, 3.5f), refC);
            AddBox(b.metal, new Vector3(s * 1.005f, 0.55f, -0.10f), new Vector3(0.016f, 0.014f, 3.3f), refC);
            // 侧窗下沿镀铬条
            AddBox(b.metal, new Vector3(s * 1.005f, 1.39f, 0.50f), new Vector3(0.02f, 0.018f, 1.24f), refC);
            // 大灯外框镀铬眉
            AddBox(b.metal, new Vector3(s * 0.62f, 0.79f, 2.555f), new Vector3(0.35f, 0.018f, 0.025f), refC);
        }
        // 车顶银铝合金行李架（带 6 个黑色支座，不悬空！）
        for (int k = 0; k < 3; k++)
        {
            float bz = -1.6f + k * 1.2f;
            AddBox(b.metal, new Vector3(0f, 2.34f, bz), new Vector3(1.78f, 0.036f, 0.048f), refC);
            AddBox(b.dark, new Vector3(-0.80f, 2.30f, bz), new Vector3(0.05f, 0.07f, 0.06f), refC);
            AddBox(b.dark, new Vector3(0.80f, 2.30f, bz), new Vector3(0.05f, 0.07f, 0.06f), refC);
        }
        AddBox(b.metal, new Vector3(-0.86f, 2.31f, -0.4f), new Vector3(0.04f, 0.035f, 3.1f), refC);
        AddBox(b.metal, new Vector3(0.86f, 2.31f, -0.4f), new Vector3(0.04f, 0.035f, 3.1f), refC);
        // 后双门竖拉手（镀铬）与后牌照框
        AddBox(b.metal, new Vector3(-0.14f, 1.18f, -2.53f), new Vector3(0.03f, 0.22f, 0.036f), refC);
        AddBox(b.metal, new Vector3(0.14f, 1.18f, -2.53f), new Vector3(0.03f, 0.22f, 0.036f), refC);
        // 前脸镀铬格栅横条 + 下格栅 + 前后牌照 + 排气尾喉
        AddBox(b.dark, new Vector3(0f, 0.72f, 2.505f), new Vector3(0.90f, 0.19f, 0.03f), refC);
        for (int k = 0; k < 4; k++) AddBox(b.metal, new Vector3(0f, 0.65f + k * 0.045f, 2.525f), new Vector3(0.86f, 0.016f, 0.018f), refC);
        AddBox(b.metal, new Vector3(0f, 0.72f, 2.535f), new Vector3(0.07f, 0.055f, 0.02f), refC);
        AddPlate(b, new Vector3(0f, 0.47f, 2.535f), true, refC);
        AddPlate(b, new Vector3(0f, 0.78f, -2.54f), false, refC);
        AddCylinderZ(b.metal, new Vector3(-0.66f, 0.34f, -2.53f), 0.042f, 0.12f, 18, refC);
        AddCylinderZ(b.dark, new Vector3(-0.66f, 0.34f, -2.535f), 0.030f, 0.13f, 14, refC);
    }

    private static void AddBusDetails(CarMeshBuilder b, Vector3 refC)
    {
        for (int s = -1; s <= 1; s += 2)
        {
            // 前后乘客门竖向玻璃门缝与门框立柱
            float[] doorZ = { 3.35f, -3.35f };
            for (int d = 0; d < doorZ.Length; d++)
            {
                AddBox(b.dark, new Vector3(s * 1.155f, 1.42f, doorZ[d]), new Vector3(0.04f, 1.80f, 0.045f), refC);
                AddBox(b.dark, new Vector3(s * 1.155f, 1.42f, doorZ[d] - 0.62f), new Vector3(0.04f, 1.80f, 0.045f), refC);
                AddBox(b.dark, new Vector3(s * 1.155f, 1.42f, doorZ[d] + 0.62f), new Vector3(0.04f, 1.80f, 0.045f), refC);
            }
            // 侧窗带上下镀铬饰条
            AddBox(b.metal, new Vector3(s * 1.155f, 2.52f, 0f), new Vector3(0.03f, 0.03f, 7.2f), refC);
            AddBox(b.metal, new Vector3(s * 1.155f, 1.44f, 0f), new Vector3(0.03f, 0.03f, 7.2f), refC);
            // 车身腰线下沿防擦条 + 镀铬饰条
            AddBox(b.dark, new Vector3(s * 1.135f, 0.56f, 0f), new Vector3(0.04f, 0.07f, 8.4f), refC);
            AddBox(b.metal, new Vector3(s * 1.15f, 0.61f, 0f), new Vector3(0.022f, 0.018f, 8.2f), refC);
            // 公交外伸大后视镜支架与圆润镜壳镜片
            AddBox(b.dark, new Vector3(s * 1.26f, 2.42f, 4.32f), new Vector3(0.32f, 0.045f, 0.045f), refC);
            AddMirror(b, new Vector3(s * 1.40f, 2.42f, 4.32f), new Vector3(s * 1.40f, 2.26f, 4.34f), new Vector3(0.12f, 0.36f, 0.18f), refC);
            // 侧转向灯小黄灯块
            AddBox(b.head, new Vector3(s * 1.145f, 1.16f, 4.10f), new Vector3(0.03f, 0.06f, 0.18f), refC);
        }
        // 车顶空调散热百叶槽、镀铬前保险杠下饰条、前格栅、雨刮、牌照、高位刹车灯
        for (int k = 0; k < 4; k++) AddBox(b.dark, new Vector3(0f, 3.165f, -1.40f + k * 0.52f), new Vector3(1.40f, 0.012f, 0.06f), refC);
        AddBox(b.dark, new Vector3(-0.42f, 1.56f, 4.635f), new Vector3(0.64f, 0.022f, 0.03f), refC);
        AddBox(b.dark, new Vector3(0.42f, 1.56f, 4.635f), new Vector3(0.64f, 0.022f, 0.03f), refC);
        for (int k = 0; k < 4; k++) AddBox(b.metal, new Vector3(0f, 0.86f + k * 0.06f, 4.595f), new Vector3(0.92f, 0.022f, 0.022f), refC);
        AddBox(b.metal, new Vector3(0f, 0.46f, 4.61f), new Vector3(1.60f, 0.03f, 0.03f), refC);
        AddPlate(b, new Vector3(0f, 0.66f, 4.61f), true, refC);
        AddBox(b.tail, new Vector3(0f, 2.52f, -4.62f), new Vector3(0.42f, 0.04f, 0.05f), refC);
    }
}