using System;
using System.Collections.Generic;
using System.Globalization;
using SZDQ.Characters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// P9 城市街景生命（Windows 同步 Web city 模式）：在 7.8 km 真实路线两侧人行道放 10 个骨骼行人 +
/// 终点广场街道家具（花箱 / 长椅 / 护柱 / 停放的共享电鸡）。
///   - 行人来自现有 CharactersLibrary（CC0 写实比例上班族/店员/学生 9 个蒙皮角色，Walk 循环，许可已登记台账），不新增美术资产；
///   - 只在玩家前后 ±95 m 窗口内循环（同 M0Pedestrians 思路），不给 7.8 km 全程常驻 10 个；
///   - 与旧 M0Pedestrians 类型无关（城市模式仍不创建 M0Pedestrians，P8 隔离断言保持成立）；
///   - 仅为氛围，不参与碰撞；生成失败自动降级并记录状态，不阻塞城市模式。
/// </summary>
[DefaultExecutionOrder(170)]
public sealed class CityStreetLife : MonoBehaviour
{
    public static CityStreetLife Instance { get; private set; }

    public int PedestrianCount { get { return _peds.Count; } }
    public int BuiltCount { get; private set; }
    public int SkeletalCount { get; private set; }
    public int WalkAnimCount { get; private set; }
    public int PropCount { get; private set; }
    public string LastStatus { get; private set; } = "not-ready";

    private sealed class Ped
    {
        public Transform holder;
        public Animation anim;
        public float offsetS, lateral, dir, speed, phase, height, sway;
        public string modelName;
        public float curSpeed, yieldOffset;
        public int stateCode; // 0=行走, 1=驻足停留, 2=遇车避让
    }

    private readonly List<Ped> _peds = new List<Ped>();
    private CityModeDirector _city;
    private RiderController _rider;
    private Transform _root;
    private Material _woodMat, _stoneMat, _metalMat, _leafMat, _bikeMat, _tailMat, _warmMat;
    private float _t;
    private sealed class PropBox { public Vector3 pos, scale; public Quaternion rot; public Material mat; }
    private readonly List<PropBox> _propBoxes = new List<PropBox>();
    private static uint _rng = 20261219u;

    public void Init(CityModeDirector city, RiderController rider)
    {
        _city = city;
        _rider = rider;
        Instance = this;
        Build();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Build()
    {
        if (_city == null || _city.Data == null) { LastStatus = "no-city"; return; }
        if (_peds.Count > 0) return;
        _rng = 20261219u;
        GameObject rootGo = new GameObject("City_StreetLife_Root");
        _root = rootGo.transform;
        _root.SetParent(transform, false);

        BuildProps();
        BuildPedestrians();

        LastStatus = string.Format(CultureInfo.InvariantCulture,
            "streetLife(peds={0}, skeletal={1}, walkAnims={2}, props={3}, shader={4})",
            _peds.Count, SkeletalCount, WalkAnimCount, PropCount, "URP/Lit");
        Debug.Log("[CityP9] " + LastStatus);
    }

    private void BuildPedestrians()
    {
        CharactersLibrary lib = Resources.Load<CharactersLibrary>("Characters/CharactersLibrary");
        if (lib == null || lib.PedestrianCount == 0)
        {
            Debug.LogWarning("[CityP9] CharactersLibrary missing; city pedestrians skipped");
            return;
        }
        for (int i = 0; i < 10; i++)
        {
            int mi = i % lib.PedestrianCount;
            GameObject prefab = lib.pedestrianPrefabs[mi];
            if (prefab == null) continue;

            Ped p = new Ped();
            p.offsetS = -82f + i * 18.2f + (Rng() - 0.5f) * 8f;
            bool left = i % 2 == 0;
            // 2026-12-26 白领通勤修正：行人走在绿篱外侧与街道家具之间的真实步行带（路侧 7.7–8.5m），
            // 身高恢复成人 0.96–1.04 倍（1.61–1.75m），不再缩成 1.4m 小人退在远处像玩具。
            p.lateral = left ? -(8.25f + Rng() * 0.55f) : (8.20f + Rng() * 0.50f);
            p.dir = (i % 3 == 0) ? -1f : 1f;
            p.speed = 1.05f + Rng() * 0.55f;
            p.curSpeed = p.speed;
            p.yieldOffset = 0f;
            p.stateCode = 0;
            p.phase = Rng() * 6.2831853f;
            p.height = 0.96f + Rng() * 0.08f;
            p.sway = Rng() * 0.4f;
            p.modelName = lib.pedestrianNames[mi];

            GameObject go = new GameObject("CityPed_" + i.ToString("00", CultureInfo.InvariantCulture));
            go.transform.SetParent(_root, false);
            p.holder = go.transform;

            GameObject inst = Instantiate(prefab, go.transform, false);
            inst.name = "Model_" + p.modelName;
            float rawH = lib.pedestrianHeight[mi];
            float scale = (CharactersLibrary.PedestrianTargetHeight * p.height) / Mathf.Max(0.05f, rawH);
            inst.transform.localScale = Vector3.one * scale;
            Vector3 c = lib.pedestrianCenter[mi];
            inst.transform.localPosition = new Vector3(-c.x * scale, -lib.pedestrianMinY[mi] * scale, -c.z * scale);
            inst.transform.localRotation = Quaternion.identity;

            // X-03：Gobkit 卡通骨骼行人的皮肤/衣服在暖色街灯与霓虹下偏亮偏橙，统一降饱和 34% 并压暗约 20%（共享材质，整城一致）
            List<Material> used = CharacterLook.Apply(inst, true);
            if (used != null)
            {
                for (int mi2 = 0; mi2 < used.Count; mi2++)
                {
                    Material um = used[mi2];
                    if (um == null || !um.HasProperty("_BaseColor")) continue;
                    Color col = um.GetColor("_BaseColor");
                    float lum = col.r * 0.3f + col.g * 0.59f + col.b * 0.11f;
                    // 2026-12-23 W-ART-10 降噪：进一步降饱和 62% / 压暗 28%，避免 Q 版橙黄亮色与写实向街道抢视线
                    um.SetColor("_BaseColor", new Color(
                        Mathf.Lerp(col.r, lum, 0.35f) * 0.86f,
                        Mathf.Lerp(col.g, lum, 0.35f) * 0.86f,
                        Mathf.Lerp(col.b, lum, 0.35f) * 0.86f, col.a));
                }
            }
            if (inst.GetComponentInChildren<SkinnedMeshRenderer>(true) != null) SkeletalCount++;

            Animation anim = inst.GetComponent<Animation>();
            if (anim == null) anim = inst.GetComponentInChildren<Animation>(true);
            if (anim != null && anim["Walk"] != null)
            {
                anim.playAutomatically = false;
                AnimationState st = anim["Walk"];
                st.wrapMode = WrapMode.Loop;
                st.speed = Mathf.Clamp(p.speed / 1.15f, 0.72f, 1.45f);
                st.time = Mathf.Repeat(p.phase / 6.2831853f, 1f) * st.length;
                st.enabled = true;
                st.weight = 1f;
                anim.Play("Walk");
                WalkAnimCount++;
            }
            p.anim = anim;
            _peds.Add(p);
            UpdatePed(p, 0f);
        }
        BuiltCount = _peds.Count;
    }

    private void BuildProps()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) lit = Shader.Find("Standard");
        if (lit == null) return;
        _woodMat = MakeMat(lit, "CityP9_Wood", new Color(0.34f, 0.23f, 0.14f), 0.25f, 0f);
        _stoneMat = MakeMat(lit, "CityP9_Stone", new Color(0.47f, 0.45f, 0.41f), 0.18f, 0f);
        _metalMat = MakeMat(lit, "CityP9_Metal", new Color(0.30f, 0.33f, 0.37f), 0.5f, 0.4f);
        _leafMat = MakeMat(lit, "CityP9_Leaf", new Color(0.17f, 0.34f, 0.14f), 0.1f, 0f);
        _bikeMat = MakeMat(lit, "CityP9_Bike", new Color(0.96f, 0.72f, 0.16f), 0.35f, 0.1f);
        _tailMat = MakeMat(lit, "CityP9_Tail", new Color(0.6f, 0.1f, 0.08f), 0.3f, 0f);
        _warmMat = MakeMat(lit, "CityP9_WarmLight", new Color(1.0f, 0.72f, 0.38f), 0.2f, 0f, new Color(1.8f, 1.05f, 0.45f));

        CityRouteData data = _city.Data;
        float[] propS = { data.Total - 70f, data.Total - 42f, data.Total - 12f };
        for (int i = 0; i < propS.Length; i++)
        {
            CitySample sm = data.Sample(Mathf.Clamp(propS[i], 20f, data.Total - 5f));
            float side = i % 2 == 0 ? -1f : 1f;
            Vector2 c2 = sm.pos + sm.right * (side * 10.6f);
            Vector3 basePos = new Vector3(c2.x, 0f, c2.y);
            Quaternion rot = Quaternion.Euler(0f, sm.headingDeg, 0f);
            Vector3 right = rot * Vector3.right;
            Vector3 fwd = rot * Vector3.forward;

            // 花箱 + 灌木
            AddBox(basePos + Vector3.up * 0.35f, new Vector3(1.8f, 0.7f, 0.9f), rot, _stoneMat);
            AddBox(basePos + Vector3.up * 0.95f + fwd * 0.1f, new Vector3(1.5f, 0.7f, 0.6f), rot, _leafMat);
            AddBox(basePos + Vector3.up * 1.45f - fwd * 0.1f, new Vector3(0.8f, 0.45f, 0.45f), rot, _leafMat);
            PropCount += 3;

            // 长椅
            Vector3 benchPos = basePos + fwd * 2.4f - right * side * 0.4f;
            AddBox(benchPos + Vector3.up * 0.45f, new Vector3(1.6f, 0.08f, 0.45f), rot, _woodMat);
            AddBox(benchPos + Vector3.up * 0.75f - right * side * 0.2f, new Vector3(1.6f, 0.35f, 0.06f), rot, _woodMat);
            AddBox(benchPos + Vector3.up * 0.22f + right * 0.6f, new Vector3(0.08f, 0.44f, 0.4f), rot, _metalMat);
            AddBox(benchPos + Vector3.up * 0.22f - right * 0.6f, new Vector3(0.08f, 0.44f, 0.4f), rot, _metalMat);
            PropCount += 4;

            // 护柱 ×2 + 暖灯柱
            for (int b = 0; b < 2; b++)
            {
                AddBox(basePos + fwd * (4.2f + b * 1.6f) - right * side * 1.6f + Vector3.up * 0.4f, new Vector3(0.16f, 0.8f, 0.16f), rot, _metalMat);
                PropCount++;
            }
            AddBox(basePos - fwd * 2.0f - right * side * 0.8f + Vector3.up * 1.55f, new Vector3(0.10f, 3.1f, 0.10f), rot, _metalMat);
            AddBox(basePos - fwd * 2.0f - right * side * 0.8f + Vector3.up * 3.15f, new Vector3(0.30f, 0.22f, 0.30f), rot, _warmMat);
            PropCount += 2;

            // 终点广场并排停 2 辆共享电鸡（低模剪影，不参与物理）
            for (int k = 0; k < 2; k++)
            {
                Vector3 bp = basePos + fwd * (-3.0f - k * 1.0f) + right * side * 1.5f + Vector3.up * 0.05f;
                Quaternion br = Quaternion.Euler(0f, sm.headingDeg + 90f + (k == 0 ? 12f : -8f), 0f);
                AddBox(bp + Vector3.up * 0.55f, new Vector3(0.34f, 0.32f, 1.25f), br, _bikeMat);
                AddBox(bp + Vector3.up * 0.90f + br * Vector3.forward * 0.42f, new Vector3(0.34f, 0.08f, 0.55f), br, _metalMat);
                AddBox(bp + Vector3.up * 0.72f + br * Vector3.forward * 0.6f, new Vector3(0.04f, 0.72f, 0.05f), br, _metalMat);
                AddBox(bp + Vector3.up * 1.08f + br * Vector3.forward * 0.6f, new Vector3(0.48f, 0.05f, 0.05f), br, _metalMat);
                AddBox(bp + Vector3.up * 0.52f - br * Vector3.forward * 0.58f, new Vector3(0.24f, 0.12f, 0.05f), br, _tailMat);
                PropCount += 5;
            }
        }
        FlushMergedPropMeshes();
    }

    private void AddBox(Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
    {
        // r9：先登记盒子，BuildProps 末尾按共享材质合并为少量静态网格（材质/位置/尺寸/旋转/阴影完全一致，PropCount 不变）。
        PropBox b = new PropBox { pos = pos, scale = scale, rot = rot, mat = mat };
        _propBoxes.Add(b);
    }

    private void FlushMergedPropMeshes()
    {
        if (_propBoxes.Count == 0) return;
        Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        if (cube == null)
        {
            // 兜底：找不到内置网格时退回原始 CreatePrimitive 路径
            foreach (PropBox b in _propBoxes)
            {
                GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Collider col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
                go.transform.SetParent(_root, false);
                go.transform.position = b.pos;
                go.transform.rotation = b.rot;
                go.transform.localScale = b.scale;
                MeshRenderer mr0 = go.GetComponent<MeshRenderer>();
                mr0.sharedMaterial = b.mat;
                mr0.shadowCastingMode = ShadowCastingMode.On;
            }
            _propBoxes.Clear();
            return;
        }

        Vector3[] baseV = cube.vertices;
        Vector3[] baseN = cube.normals;
        Vector2[] baseUv = cube.uv;
        int[] baseT = cube.triangles;

        Dictionary<Material, List<PropBox>> groups = new Dictionary<Material, List<PropBox>>();
        foreach (PropBox b in _propBoxes)
        {
            List<PropBox> lst;
            if (!groups.TryGetValue(b.mat, out lst)) { lst = new List<PropBox>(); groups[b.mat] = lst; }
            lst.Add(b);
        }

        foreach (KeyValuePair<Material, List<PropBox>> kv in groups)
        {
            List<Vector3> vs = new List<Vector3>();
            List<Vector3> ns = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> ts = new List<int>();
            foreach (PropBox b in kv.Value)
            {
                Matrix4x4 m = Matrix4x4.TRS(b.pos, b.rot, b.scale);
                int baseIdx = vs.Count;
                for (int i = 0; i < baseV.Length; i++)
                {
                    vs.Add(m.MultiplyPoint3x4(baseV[i]));
                    Vector3 n = m.MultiplyVector(baseN[i]);
                    ns.Add(n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.up);
                    uvs.Add(i < baseUv.Length ? baseUv[i] : Vector2.zero);
                }
                for (int i = 0; i < baseT.Length; i++) ts.Add(baseIdx + baseT[i]);
            }
            Mesh merged = new Mesh();
            merged.name = "CityP9_Merged_" + (kv.Key != null ? kv.Key.name : "prop");
            merged.indexFormat = vs.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            merged.SetVertices(vs);
            merged.SetNormals(ns);
            merged.SetUVs(0, uvs);
            merged.SetTriangles(ts, 0);
            merged.RecalculateBounds();

            GameObject go = new GameObject("PropMerged_" + (kv.Key != null ? kv.Key.name : "Mat"));
            go.transform.SetParent(_root, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            go.AddComponent<MeshFilter>().sharedMesh = merged;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = kv.Key;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
        }
        _propBoxes.Clear();
    }

    private static Material MakeMat(Shader sh, string name, Color color, float smoothness, float metallic, Color? emission = null)
    {
        Material m = new Material(sh);
        m.name = name;
        m.color = color;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (emission.HasValue)
        {
            Color e = emission.Value;
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", e);
            m.EnableKeyword("_EMISSION");
        }
        return m;
    }

    private void Update()
    {
        if (_peds.Count == 0 || _city == null || _city.Data == null) return;
        float dt = Mathf.Min(0.05f, Mathf.Max(0f, Time.deltaTime));
        _t += dt;
        for (int i = 0; i < _peds.Count; i++) UpdatePed(_peds[i], dt);
    }

    private float _pedPlayerScan;

    /// <summary>供探针读取行人个体运动快照：[dir, curSpeed, lateralTotal, stateCode]。</summary>
    public int SnapshotPedestrians(List<Vector4> output)
    {
        if (output == null) return 0;
        for (int i = 0; i < _peds.Count; i++)
        {
            Ped p = _peds[i];
            if (p == null || p.holder == null || !p.holder.gameObject.activeInHierarchy) continue;
            output.Add(new Vector4(p.dir, p.curSpeed, p.lateral + p.yieldOffset, p.stateCode));
        }
        return output.Count;
    }

    private void UpdatePed(Ped p, float dt)
    {
        // 非机械仿生行为：低频 Perlin 噪声驱动的「行走→驻足看手机/买东西→再起步」，叠加玩家接近时的外侧退让
        float curDt = dt;
        if (curDt < 0f) curDt = 0f;
        float wave = Mathf.PerlinNoise(p.phase * 11.3f + 3.7f, _t * 0.21f);
        float targetSpeed = p.speed;
        int st = 0;
        if (wave < 0.30f)
        {
            // 慢步逛街/看橱窗，不停步定格成大跨步（旧 0.05 倍步速把 Walk 姿势冻成大劈叉像蹲坐）
            targetSpeed = p.speed * 0.45f;
            st = 1;
        }
        else if (wave < 0.37f)
        {
            targetSpeed = p.speed * 0.62f;
            st = 0;
        }

        float yieldTarget = 0f;
        if (dt > 0f && _rider != null)
        {
            Vector3 rp = _rider.transform.position;
            Vector3 hp = p.holder.position;
            float dx = hp.x - rp.x, dz = hp.z - rp.z;
            float d2 = dx * dx + dz * dz;
            if (d2 < 20f)
            {
                // 玩家车辆靠近 4.5m 内，向人行道外侧避让并放缓脚步
                float outSign = p.lateral >= 0f ? 1f : -1f;
                yieldTarget = outSign * 0.42f;
                if (targetSpeed > p.speed * 0.4f) targetSpeed = p.speed * 0.55f;
                st = 2;
            }
        }
        p.yieldOffset = Mathf.MoveTowards(p.yieldOffset, yieldTarget, Mathf.Max(0.01f, dt) * 0.9f);
        if (curDt > 0f)
        {
            p.curSpeed = Mathf.MoveTowards(p.curSpeed, targetSpeed, curDt * 1.4f);
            p.offsetS += p.dir * p.curSpeed * curDt;
            if (p.offsetS > 95f) p.offsetS = -95f;
            if (p.offsetS < -95f) p.offsetS = 95f;
        }
        p.stateCode = st;
        if (p.anim != null && p.anim["Walk"] != null)
            p.anim["Walk"].speed = Mathf.Clamp(p.curSpeed / Mathf.Max(0.25f, p.speed), 0.65f, 1.45f);

        CityRouteData data = _city.Data;
        float s = Mathf.Clamp(_city.RouteS + p.offsetS, 8f, data.Total - 12f);
        CitySample sm = data.Sample(s);
        float latTotal = p.lateral + p.yieldOffset;
        Vector2 p2 = sm.pos + sm.right * latTotal;
        float bob = Mathf.Abs(Mathf.Cos(_t * Mathf.Max(0.4f, p.curSpeed) * 4.2f + p.phase)) * 0.012f * Mathf.Clamp01(p.curSpeed / 0.6f);
        float sway = p.sway * 1.6f * Mathf.Sin(_t * 1.1f + p.phase);
        Vector3 dirVec = new Vector3(sm.tangent.x, 0f, sm.tangent.y) * p.dir;
        Quaternion rot = Quaternion.LookRotation(dirVec, Vector3.up) * Quaternion.Euler(0f, 0f, sway);
        p.holder.position = new Vector3(p2.x, 0.03f + bob, p2.y);
        p.holder.rotation = rot;
    }

    /// <summary>供主线碰撞判定读取当前画面可见行人的世界位置（只读采样）。</summary>
    public int CollectPedestrianPositions(List<Vector3> output)
    {
        int n = 0;
        for (int i = 0; i < _peds.Count; i++)
        {
            Ped p = _peds[i];
            if (p != null && p.holder != null && p.holder.gameObject.activeInHierarchy)
            {
                if (output != null) output.Add(p.holder.position);
                n++;
            }
        }
        return n;
    }

    private static float Rng()
    {
        _rng += 0x6D2B79F5u;
        uint t = _rng;
        t = (t ^ (t >> 15)) * (1u | t);
        t ^= t + (t ^ (t >> 7)) * (61u | t);
        return (t ^ (t >> 14)) / 4294967296f;
    }
}