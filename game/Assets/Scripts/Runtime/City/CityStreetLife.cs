using System;
using System.Collections.Generic;
using System.Globalization;
using SZDQ.Characters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// P9 城市街景生命（Windows 同步 Web city 模式）：在 7.8 km 真实路线两侧人行道放 10 个骨骼行人 +
/// 终点广场街道家具（花箱 / 长椅 / 护柱 / 停放的共享电鸡）。
///   - 行人来自现有 CharactersLibrary（Gobkit CC0，9 个骨骼角色，Walk 循环），不新增美术资产；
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
    }

    private readonly List<Ped> _peds = new List<Ped>();
    private CityModeDirector _city;
    private RiderController _rider;
    private Transform _root;
    private Material _woodMat, _stoneMat, _metalMat, _leafMat, _bikeMat, _tailMat, _warmMat;
    private float _t;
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
            // 2026-12-19 录屏审查 X-03：行人退到人行道里侧（原来 ±8.3..9.3 贴着路缘，几乎贴着镜头/车道，在写实街景里非常抢镜），
            // 体型略收小，并统一降饱和 + 压暗（见下），让卡通骨骼角色退到环境里、不再像亮橙气球。
            p.lateral = left ? -(10.1f + Rng() * 1.1f) : (10.1f + Rng() * 1.1f);
            p.dir = (i % 3 == 0) ? -1f : 1f;
            p.speed = 1.05f + Rng() * 0.55f;
            p.phase = Rng() * 6.2831853f;
            p.height = 0.80f + Rng() * 0.10f;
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
                        Mathf.Lerp(col.r, lum, 0.62f) * 0.72f,
                        Mathf.Lerp(col.g, lum, 0.62f) * 0.72f,
                        Mathf.Lerp(col.b, lum, 0.62f) * 0.72f, col.a));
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
    }

    private void AddBox(Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Collider col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        go.transform.SetParent(_root, false);
        go.transform.position = pos;
        go.transform.rotation = rot;
        go.transform.localScale = scale;
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.On;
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

    private void UpdatePed(Ped p, float dt)
    {
        if (dt > 0f)
        {
            p.offsetS += p.dir * p.speed * dt;
            if (p.offsetS > 95f) p.offsetS = -95f;
            if (p.offsetS < -95f) p.offsetS = 95f;
        }
        CityRouteData data = _city.Data;
        float s = Mathf.Clamp(_city.RouteS + p.offsetS, 8f, data.Total - 12f);
        CitySample sm = data.Sample(s);
        Vector2 p2 = sm.pos + sm.right * p.lateral;
        float bob = Mathf.Abs(Mathf.Cos(_t * p.speed * 4.2f + p.phase)) * 0.012f;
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