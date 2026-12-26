using System.Collections.Generic;
using System.Globalization;
using SZDQ.Characters;
using UnityEngine;

/// <summary>
/// 2026-12-26 白领通勤「文案与场景一致」：为 T05（公交车进站，乘客下车横穿）补齐真实场景演出。
/// - 巴士停靠在非机动车道外侧的公交站带（不压 4.02m 护栏），乘客在巴士门口与外侧人行道之间横穿非机动车道；
/// - 所有演出对象 0 碰撞体（纯视觉），绝不阻挡或推挤骑手物理；跨线段封顶、限时兜底，事件结束立即销毁；
/// - 行人复用已登记台账的 CC0 CharactersLibrary 蒙皮角色（Walk 循环动画，正常成人身高比例）。
/// </summary>
[DefaultExecutionOrder(190)]
public sealed class CityEventStaging : MonoBehaviour
{
    public static CityEventStaging Instance { get; private set; }
    public static bool T05Active { get; private set; }
    public static int T05SpawnedBus { get; private set; }
    public static int T05ActiveCrossers { get; private set; }
    public static Vector3 T05BusWorldPos { get; private set; }

    private GameObject _root;
    private Transform _busT;
    private readonly List<Transform> _walkers = new List<Transform>();
    private readonly List<float> _phases = new List<float>();
    private float _elapsed;
    private float _nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        GameObject go = new GameObject("CityEventStaging");
        Instance = go.AddComponent<CityEventStaging>();
        DontDestroyOnLoad(go);
    }

    private void OnDestroy()
    {
        CleanupT05();
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (Time.unscaledTime < _nextScan) return;
        _nextScan = Time.unscaledTime + 0.15f;

        CityMainlineDirector ml = FindObjectOfType<CityMainlineDirector>();
        CityInteractionDirector it = FindObjectOfType<CityInteractionDirector>();
        bool ended = it != null && it.RideComplete;
        bool want = ml != null && ml.City != null && ml.City.Active && ml.City.Data != null && ml.Session != null
            && ml.Session.ActiveEventId == "T05" && !ended;
        if (want && _root == null)
        {
            SpawnT05(ml.City);
        }
        else if (!want && _root != null)
        {
            CleanupT05();
        }
    }

    private void LateUpdate()
    {
        if (_root == null || _walkers.Count == 0) return;
        _elapsed += Time.unscaledDeltaTime;
        if (_elapsed > 40f) { CleanupT05(); return; } // 超时兜底自清，绝不常驻残留

        CityMainlineDirector ml = FindObjectOfType<CityMainlineDirector>();
        if (ml == null || ml.City == null || ml.City.Data == null) { CleanupT05(); return; }
        CityRouteData data = ml.City.Data;
        float s0 = ml.City.RouteS + 16.5f;
        for (int i = 0; i < _walkers.Count; i++)
        {
            Transform w = _walkers[i];
            if (w == null) continue;
            float s = s0 + (i - 1) * 1.55f;
            CitySample sm = data.Sample(s);
            // lateral 4.6 ↔ 8.6 往返：完整穿过 4.05–6.05 非机动车道，不跨 4.02 护栏
            float phase = _elapsed * 0.52f + _phases[i];
            float u = Mathf.PingPong(phase, 2f) * 0.5f; // 0..1
            // smooth cosine ping-pong 让折返自然
            float eased = 0.5f - 0.5f * Mathf.Cos(u * Mathf.PI * 2f);
            float lat = Mathf.Lerp(4.6f, 8.6f, eased);
            float dirSign = Mathf.Sin(u * Mathf.PI * 2f) >= 0f ? 1f : -1f;
            Vector2 p2 = sm.pos + sm.right * lat;
            Vector2 moveDir = sm.right * dirSign;
            Vector3 nextPos = new Vector3(p2.x, 0.06f, p2.y);
            Vector3 fwd = new Vector3(moveDir.x, 0f, moveDir.y).normalized;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            w.position = nextPos;
            w.rotation = Quaternion.Slerp(w.rotation, Quaternion.LookRotation(fwd, Vector3.up), Mathf.Clamp01(Time.unscaledDeltaTime * 10f));
        }
        T05ActiveCrossers = CountAliveWalkers();
    }

    private static int CountAliveWalkers()
    {
        int n = 0;
        if (Instance == null) return 0;
        for (int i = 0; i < Instance._walkers.Count; i++) if (Instance._walkers[i] != null) n++;
        return n;
    }

    private void SpawnT05(CityModeDirector city)
    {
        CleanupT05();
        CityRouteData data = city.Data;
        float sBus = Mathf.Max(18f, city.RouteS + 19.5f);
        CitySample smB = data.Sample(sBus);
        _root = new GameObject("CityEventStaging_T05");
        _root.transform.SetParent(transform, false);

        // ---- 巴士（外侧公交站带 lateral=+8.55，平行路线，朝向 +tangent）----
        Vector3 tan3 = new Vector3(smB.tangent.x, 0f, smB.tangent.y).normalized;
        Vector2 busCenter2 = smB.pos + smB.right * 8.55f;
        Vector3 busPos = new Vector3(busCenter2.x, 0.08f, busCenter2.y);
        Quaternion busRot = Quaternion.LookRotation(tan3, Vector3.up);
        GameObject busGo = new GameObject("StageBus_T05");
        busGo.transform.SetParent(_root.transform, false);
        busGo.transform.position = busPos;
        busGo.transform.rotation = busRot;
        BuildBusMesh(busGo.transform);
        StripColliders(busGo);
        _busT = busGo.transform;
        T05BusWorldPos = busPos;
        T05SpawnedBus = 1;

        // ---- 3 名下车的行人（CC0 蒙皮角色 + Walk 动画，0 碰撞体）----
        CharactersLibrary lib = Resources.Load<CharactersLibrary>("Characters/CharactersLibrary");
        _walkers.Clear(); _phases.Clear();
        if (lib != null && lib.PedestrianCount > 0)
        {
            int[] picks = { 0, 2, 4 };
            for (int i = 0; i < 3; i++)
            {
                int mi = Mathf.Abs(picks[i]) % lib.PedestrianCount;
                GameObject prefab = lib.pedestrianPrefabs[mi];
                if (prefab == null) continue;
                GameObject holder = new GameObject("StageCrosser_T05_" + i.ToString(CultureInfo.InvariantCulture));
                holder.transform.SetParent(_root.transform, false);
                CitySample sm0 = data.Sample(sBus - 4.2f + i * 1.55f);
                Vector2 p0 = sm0.pos + sm0.right * (5.4f + i * 0.8f);
                holder.transform.position = new Vector3(p0.x, 0.06f, p0.y);
                holder.transform.rotation = Quaternion.LookRotation(new Vector3(sm0.right.x, 0f, sm0.right.y).normalized, Vector3.up);

                GameObject inst = Instantiate(prefab, holder.transform, false);
                inst.name = "Model_StageCrosser_" + i.ToString(CultureInfo.InvariantCulture);
                float scale = CharactersLibrary.PedestrianTargetHeight / Mathf.Max(0.05f, lib.pedestrianHeight[mi]);
                inst.transform.localScale = Vector3.one * scale;
                Vector3 c = lib.pedestrianCenter[mi];
                inst.transform.localPosition = new Vector3(-c.x * scale, -lib.pedestrianMinY[mi] * scale, -c.z * scale);
                StripColliders(inst);

                Animation anim = inst.GetComponent<Animation>();
                if (anim == null) anim = inst.GetComponentInChildren<Animation>(true);
                if (anim != null && anim["Walk"] != null)
                {
                    anim.playAutomatically = false;
                    AnimationState st = anim["Walk"];
                    st.wrapMode = WrapMode.Loop;
                    st.speed = 0.95f;
                    st.enabled = true; st.weight = 1f;
                    anim.Play("Walk");
                }
                _walkers.Add(holder.transform);
                _phases.Add(i * 0.85f + 0.4f);
            }
        }
        _elapsed = 0f;
        T05Active = true;
        Debug.Log("[EventStaging] T05 spawned bus=1 crossers=" + _walkers.Count.ToString(CultureInfo.InvariantCulture)
            + " busWorld=" + busPos.ToString("F1"));
    }

    private void CleanupT05()
    {
        if (_root != null) Destroy(_root);
        _root = null;
        _busT = null;
        _walkers.Clear();
        _phases.Clear();
        _elapsed = 0f;
        T05Active = false;
        T05ActiveCrossers = 0;
    }

    private static void StripColliders(GameObject go)
    {
        if (go == null) return;
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
        {
            c.enabled = false;
            Object.Destroy(c);
        }
    }

    private void BuildBusMesh(Transform parent)
    {
        // 深圳巴士：白车身 + 青绿腰线 + 深色车窗带 + 前挡风 + 车顶空调 + 四轮 + 暖色车内灯带（全部 12 面盒体，0 碰撞）
        Material body = MakeMat("StageBus_White", new Color(0.84f, 0.86f, 0.87f), 0.25f);
        Material teal = MakeMat("StageBus_TealStripe", new Color(0.08f, 0.52f, 0.48f), 0.3f);
        Material glass = MakeMat("StageBus_Window", new Color(0.08f, 0.12f, 0.16f), 0.72f);
        Material dark = MakeMat("StageBus_DarkUnder", new Color(0.08f, 0.085f, 0.09f), 0.35f);
        Material plate = MakeMat("StageBus_Plate", new Color(0.92f, 0.72f, 0.12f), 0.2f);

        // local Z 为车长方向（±5.0m），X 为宽 ±1.22m
        AddBox(parent, "BodyMain", new Vector3(0f, 1.75f, 0f), new Vector3(2.42f, 2.05f, 10.2f), body);
        AddBox(parent, "RoofCap", new Vector3(0f, 2.86f, 0f), new Vector3(2.30f, 0.18f, 10.0f), body);
        AddBox(parent, "ACUnit", new Vector3(0f, 3.06f, -0.6f), new Vector3(1.35f, 0.26f, 3.6f), body);
        AddBox(parent, "StripeL", new Vector3(-1.215f, 1.05f, 0f), new Vector3(0.03f, 0.32f, 10.0f), teal);
        AddBox(parent, "StripeR", new Vector3(1.215f, 1.05f, 0f), new Vector3(0.03f, 0.32f, 10.0f), teal);
        AddBox(parent, "WindowsL", new Vector3(-1.218f, 2.05f, -0.2f), new Vector3(0.03f, 0.78f, 8.8f), glass);
        AddBox(parent, "WindowsR", new Vector3(1.218f, 2.05f, -0.2f), new Vector3(0.03f, 0.78f, 8.8f), glass);
        AddBox(parent, "WindshieldFront", new Vector3(0f, 2.0f, 5.11f), new Vector3(2.18f, 0.95f, 0.04f), glass);
        AddBox(parent, "WindowRear", new Vector3(0f, 2.0f, -5.11f), new Vector3(2.18f, 0.95f, 0.04f), glass);
        AddBox(parent, "FrontFace", new Vector3(0f, 1.0f, 5.11f), new Vector3(2.36f, 1.0f, 0.04f), body);
        AddBox(parent, "PlateFront", new Vector3(0f, 0.62f, 5.14f), new Vector3(0.46f, 0.18f, 0.03f), plate);
        AddBox(parent, "UnderCarriage", new Vector3(0f, 0.48f, 0f), new Vector3(2.20f, 0.22f, 9.6f), dark);
        float[] wz = { 3.25f, -3.15f };
        foreach (float z in wz)
        {
            AddBox(parent, "WheelL", new Vector3(-1.12f, 0.40f, z), new Vector3(0.26f, 0.80f, 0.80f), dark);
            AddBox(parent, "WheelR", new Vector3(1.12f, 0.40f, z), new Vector3(0.26f, 0.80f, 0.80f), dark);
        }
    }

    private static Material MakeMat(string name, Color col, float smoothness)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        Material m = new Material(sh) { name = name };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
        if (m.HasProperty("_Color")) m.SetColor("_Color", col);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        return m;
    }

    private static void AddBox(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat)
    {
        GameObject b = GameObject.CreatePrimitive(PrimitiveType.Cube);
        b.name = name;
        b.transform.SetParent(parent, false);
        b.transform.localPosition = localPos;
        b.transform.localRotation = Quaternion.identity;
        b.transform.localScale = size;
        b.GetComponent<MeshRenderer>().sharedMaterial = mat;
        b.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        b.GetComponent<MeshRenderer>().receiveShadows = false;
        StripColliders(b);
    }
}
