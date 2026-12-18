using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// P4 · 气候特效（Windows 同步 Web `web/play/src/climate_fx.js`）：
///   - 春花瓣 / 秋落叶 / 台风碎屑 / 夏（及春晴）浮尘：4 套 ParticleSystem，粒子位置按 Web 的
///     「相机为中心 28×8.94×26 盒内取模循环」逐帧积分并 SetParticles；数量阈值与调色板逐项取自 Web；
///   - 雨后彩虹：程序化半圆环带（HSV 色相 0.78→0.0，边缘 alpha 渐隐），`SetRainbow(sec)` 或
///     「湿天气 → 晴/阴」自动触发 18 s；
///   - 闪电屏闪/补光在 ClimateDirector 里（FlashBoost 补曝光 + M0_FlashFill 补光），本文件只出特效。
/// 确定性：mulberry32(20261218) 随机序与 Web 完全同序（每套：先 1 次取色，再 wx,wy,wz,vx,vy,vz,phase,spin,size,sway 10 次）。
/// 全部 opt-in：由 ClimateDirector（-climate=season,time,weather）触发安装，不带参数时不影响原画面。
/// </summary>
[DefaultExecutionOrder(215)]
public sealed class ClimateFxDirector : MonoBehaviour
{
    public static ClimateFxDirector Instance { get; private set; }

    public const string RainbowArgPrefix = "-climate-rainbow";
    public const string FxOffFlag = "-climate-fx-off";

    // ---- 对外状态（探针 / HUD / 日志） ----
    public bool FxVisible { get; private set; }
    public int PetalCount { get; private set; }
    public int LeafCount { get; private set; }
    public int DebrisCount { get; private set; }
    public int MoteCount { get; private set; }
    public float Wind { get; private set; }
    public bool RainbowVisible { get; private set; }
    public float RainbowSec { get; private set; }
    public float RainbowOpacity { get; private set; }
    public string LastStatus { get; private set; } = "not-applied";

    private ClimateSeason _season = ClimateSeason.Summer;
    private ClimateTimeSlot _time = ClimateTimeSlot.Day;
    private ClimateWeather _weather = ClimateWeather.Clear;
    private bool _hasPrevWeather;
    private ClimateWeather _prevWeather = ClimateWeather.Clear;
    private bool _cliRainbowApplied;
    private float _timeSec;
    private float _rainbowTimer;
    private float _rainbowPeak = 18f;
    private float _appliedOpacity = -1f;

    private sealed class FxSet
    {
        public string name;
        public string mode;          // petal / leaf / debris / mote
        public int max;
        public int active;
        public float quadSize;
        public float opacity;
        public Color[] palette;
        public Vector3[] pos;
        public Vector3[] vel;
        public float[] phase;
        public float[] spin;
        public float[] size;
        public float[] sway;
        public int[] colorIdx;
        public ParticleSystem ps;
        public ParticleSystemRenderer renderer;
        public ParticleSystem.Particle[] buf;
    }

    private readonly List<FxSet> _sets = new List<FxSet>();
    private FxSet _petals, _leaves, _debris, _motes;
    private GameObject _rainbowGo;
    private Mesh _rainbowMesh;
    private Material _rainbowMat;
    private Color[] _rainbowBaseColors;

    private const float WrapW = 28f;
    private const float WrapH = 8.94f;
    private const float WrapD = 26f;
    private const float YMin = 0.06f;

    // ---------------- 自动安装 ----------------

    public static ClimateFxDirector Ensure()
    {
        if (Instance != null) return Instance;
        ClimateFxDirector d = FindObjectOfType<ClimateFxDirector>();
        if (d == null)
        {
            GameObject go = new GameObject("M0_ClimateFx");
            d = go.AddComponent<ClimateFxDirector>();
        }
        return d;
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        FxVisible = !HasFlag(FxOffFlag);
        BuildSets();
        BuildRainbow();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_rainbowMesh != null) Destroy(_rainbowMesh);
        if (_rainbowMat != null) Destroy(_rainbowMat);
    }

    // ---------------- 应用 ----------------

    /// <summary>按「季节 × 时段 × 天气」刷新各套目标数量与风；湿天气转晴/阴自动挂 18 s 彩虹。</summary>
    public void Apply(ClimateSeason season, ClimateTimeSlot time, ClimateWeather weather)
    {
        if (_sets.Count == 0) { BuildSets(); BuildRainbow(); }
        _season = season; _time = time; _weather = weather;
        Wind = ClimateCatalog.WeatherWind[(int)weather];

        bool wetNow = weather == ClimateWeather.LightRain || weather == ClimateWeather.Storm
                      || weather == ClimateWeather.Thunder || weather == ClimateWeather.Typhoon;
        if (_hasPrevWeather && _prevWeather != weather)
        {
            ClimateWeather p = _prevWeather;
            bool wasWet = p == ClimateWeather.LightRain || p == ClimateWeather.Storm || p == ClimateWeather.Thunder || p == ClimateWeather.Typhoon;
            if (wasWet && (weather == ClimateWeather.Clear || weather == ClimateWeather.Cloudy)) SetRainbow(18f);
        }
        _prevWeather = weather;
        _hasPrevWeather = true;

        if (!_cliRainbowApplied)
        {
            float sec;
            if (TryReadFloatArg(RainbowArgPrefix, out sec) && sec > 0f) { SetRainbow(sec); _cliRainbowApplied = true; }
        }
        if (_timeSec <= 0f && _hasPrevWeather) _timeSec = 0f;

        UpdateCounts();
        // 立即铺满（探针/切气候后第一帧就有内容：Wrap 以相机为中心，SetParticles 在 LateUpdate 里做）
        LastStatus = string.Format(CultureInfo.InvariantCulture,
            "fx(season={0}, time={1}, weather={2}, wind={3:F2}, petals={4}, leaves={5}, debris={6}, motes={7}, visible={8})",
            ClimateCatalog.SeasonIds[(int)season], ClimateCatalog.TimeIds[(int)time], ClimateCatalog.WeatherIds[(int)weather],
            Wind, PetalCount, LeafCount, DebrisCount, MoteCount, FxVisible);
        Debug.Log("[ClimateFx] " + LastStatus);
    }

    /// <summary>消融/排查用：总开关（不影响目标数量记录）。</summary>
    public void SetFxVisible(bool visible)
    {
        FxVisible = visible;
        for (int i = 0; i < _sets.Count; i++)
        {
            FxSet s = _sets[i];
            if (s.renderer != null) s.renderer.enabled = visible;
        }
        if (_rainbowGo != null && !visible) _rainbowGo.SetActive(false);
    }

    /// <summary>雨后彩虹：显示 sec 秒（Web rainbowPeak / rainbowTimer 同口径）。</summary>
    public void SetRainbow(float sec)
    {
        _rainbowPeak = Mathf.Max(1f, sec);
        _rainbowTimer = _rainbowPeak;
    }

    public void ClearRainbow()
    {
        _rainbowTimer = 0f;
        RainbowOpacity = 0f;
        RainbowVisible = false;
        if (_rainbowGo != null) _rainbowGo.SetActive(false);
    }

    private void UpdateCounts()
    {
        int petalN = 0, leafN = 0, debrisN = 0, moteN = 0;
        bool dayOrGolden = _time == ClimateTimeSlot.Day || _time == ClimateTimeSlot.Golden;
        bool wet = _weather == ClimateWeather.Storm || _weather == ClimateWeather.Thunder || _weather == ClimateWeather.Typhoon;
        if (_season == ClimateSeason.Spring)
        {
            petalN = _weather == ClimateWeather.Clear ? 72 : _weather == ClimateWeather.Cloudy ? 58
                : _weather == ClimateWeather.LightRain ? 24 : _weather == ClimateWeather.Humid ? 20 : 0;
        }
        if (_season == ClimateSeason.Autumn)
        {
            leafN = (_weather == ClimateWeather.Clear || _weather == ClimateWeather.Cloudy) ? 54
                : _weather == ClimateWeather.LightRain ? 22 : wet ? 10 : 6;
        }
        if (_weather == ClimateWeather.Typhoon) debrisN = 46;
        else if (_weather == ClimateWeather.Storm) debrisN = 18;
        if (_season == ClimateSeason.Summer && dayOrGolden && (_weather == ClimateWeather.Clear || _weather == ClimateWeather.Cloudy)) moteN = 32;
        else if (_season == ClimateSeason.Spring && dayOrGolden && _weather == ClimateWeather.Clear) moteN = 20;

        _petals.active = Mathf.Clamp(petalN, 0, _petals.max);
        _leaves.active = Mathf.Clamp(leafN, 0, _leaves.max);
        _debris.active = Mathf.Clamp(debrisN, 0, _debris.max);
        _motes.active = Mathf.Clamp(moteN, 0, _motes.max);
        PetalCount = _petals.active; LeafCount = _leaves.active; DebrisCount = _debris.active; MoteCount = _motes.active;
    }

    // ---------------- 逐帧积分（对应 Web updateSet） ----------------

    private void LateUpdate()
    {
        float dt = Mathf.Min(0.05f, Mathf.Max(0f, Time.deltaTime));
        // 探针在一帧内连续调用 Apply 时 Time.deltaTime 可能为 0：仍要铺一次位置，时间步进交给 dt。
        _timeSec += dt;
        Camera cam = Camera.main;
        Vector3 camPos = cam != null ? cam.transform.position : new Vector3(0f, 0f, 0f);

        for (int si = 0; si < _sets.Count; si++)
        {
            FxSet s = _sets[si];
            if (s.ps == null) continue;
            int n = FxVisible ? Mathf.Clamp(s.active, 0, s.max) : 0;
            if (n <= 0) { s.ps.SetParticles(s.buf, 0); continue; }
            for (int i = 0; i < n; i++)
            {
                Vector3 p = s.pos[i];
                Vector3 v = s.vel[i];
                float ax = v.x, ay = v.y, az = v.z;
                if (s.mode == "debris")
                {
                    ax = 3.8f + v.x * 2.2f; ay = v.y * 0.35f; az = -1.1f + v.z * 1.4f;
                    p.x += (ax + Wind * 7.0f) * dt; p.z += az * dt; p.y += ay * dt;
                }
                else if (s.mode == "mote")
                {
                    p.x += (ax * 0.3f + Mathf.Sin(_timeSec * 0.7f + s.phase[i]) * 0.12f) * dt;
                    p.y += (ay * 0.15f + Mathf.Sin(_timeSec * 0.9f + s.phase[i] * 1.4f) * 0.16f) * dt;
                    p.z += az * 0.3f * dt;
                }
                else
                {
                    float wk = s.mode == "petal" ? 1.6f : 1.3f;
                    p.x += (ax + Wind * 7.5f * wk + Mathf.Sin(_timeSec * 1.6f + s.phase[i]) * s.sway[i]) * dt;
                    p.y += (ay + Mathf.Sin(_timeSec * 2.1f + s.phase[i] * 1.8f) * 0.28f) * dt;
                    p.z += (az + Mathf.Cos(_timeSec * 1.4f + s.phase[i]) * s.sway[i] * 0.8f - Wind * 1.8f) * dt;
                }
                // 以相机为中心 28×8.94×26 盒内取模循环（支持 teleport/高速移动后立即铺满）
                float x0 = camPos.x - 14f, z0 = camPos.z - 20f;
                p.x = x0 + Mod(p.x - x0, WrapW);
                p.z = z0 + Mod(p.z - z0, WrapD);
                p.y = YMin + Mod(p.y - YMin, WrapH);
                s.pos[i] = p;

                float sp = s.mode == "debris" ? 3.2f : s.mode == "mote" ? 0.25f : 1.0f;
                // 贴脸渐隐：距相机 0.8 m 内透明、2.2 m 外满强度（避免近处花瓣/落叶被放大成挡视线的白色大椭圆；Web 无此处理，属 Windows 侧观感修正）
                float ddx = p.x - camPos.x, ddy = p.y - camPos.y, ddz = p.z - camPos.z;
                float nearFade = Mathf.Clamp01((Mathf.Sqrt(ddx * ddx + ddy * ddy + ddz * ddz) - 0.8f) / 1.4f);
                ParticleSystem.Particle particle = s.buf[i];
                particle.position = p;
                particle.velocity = Vector3.zero;
                particle.remainingLifetime = 99999f;
                particle.startLifetime = 99999f;
                particle.startSize = s.quadSize * s.size[i];
                particle.startColor = new Color(s.palette[s.colorIdx[i]].r, s.palette[s.colorIdx[i]].g, s.palette[s.colorIdx[i]].b, s.opacity * nearFade);
                particle.rotation = (s.phase[i] + _timeSec * s.spin[i] * sp) * Mathf.Rad2Deg;
                s.buf[i] = particle;
            }
            s.ps.SetParticles(s.buf, n);
        }

        // 彩虹：Web 同口径 k = min(1,(peak-timer)/1.5) * min(1,timer/2.5)，透明度 0.85*k，位置 (cam.x,0,cam.z-105)
        if (_rainbowTimer > 0f)
        {
            _rainbowTimer = Mathf.Max(0f, _rainbowTimer - dt);
            float k = Mathf.Min(1f, (_rainbowPeak - _rainbowTimer) / 1.5f) * Mathf.Min(1f, _rainbowTimer / 2.5f);
            RainbowOpacity = Mathf.Max(0f, k) * 0.85f;
            RainbowVisible = FxVisible && _rainbowTimer > 0f;
            if (_rainbowGo != null)
            {
                if (RainbowVisible)
                {
                    if (!_rainbowGo.activeSelf) _rainbowGo.SetActive(true);
                    // 位置 (cam.x, 0, cam.z ± 105)：Web 相机朝 −z 所以放 z−105；本场景相机朝 +z，放到正前方 z+105
                    _rainbowGo.transform.position = new Vector3(camPos.x, 0f, camPos.z + 105f);
                    ApplyRainbowOpacity(RainbowOpacity);
                }
                else if (_rainbowGo.activeSelf) _rainbowGo.SetActive(false);
            }
        }
        else
        {
            RainbowOpacity = 0f;
            if (RainbowVisible) RainbowVisible = false;
            if (_rainbowGo != null && _rainbowGo.activeSelf) _rainbowGo.SetActive(false);
        }
        RainbowSec = _rainbowTimer;
    }

    private static float Mod(float v, float m)
    {
        return ((v % m) + m) % m;
    }

    // ---------------- 粒子系统与贴图 ----------------

    private void BuildSets()
    {
        if (_sets.Count > 0) return;
        _petals = MakeSet("petals", "petal", 88, 0.16f, 0.95f, 1.15f,
            new[] { "#ffc7d9", "#ffe1ec", "#ff9fbe", "#fff3f7", "#ff7fa8" });
        _leaves = MakeSet("leaves", "leaf", 64, 0.20f, 0.95f, 1.10f,
            new[] { "#d29a3a", "#b96a26", "#e0b14b", "#9a5522", "#c9882f" });
        _debris = MakeSet("debris", "debris", 52, 0.22f, 0.80f, 1.00f,
            new[] { "#e9e2d2", "#cfd6da", "#c8a25a", "#9aa5a8", "#ffd7a0" });
        _motes = MakeSet("motes", "mote", 40, 0.12f, 0.60f, 1.00f,
            new[] { "#ffe7a8", "#fff2c8", "#ffd98a" });
        _sets.Add(_petals); _sets.Add(_leaves); _sets.Add(_debris); _sets.Add(_motes);
    }

    private FxSet MakeSet(string name, string mode, int count, float quadSize, float opacity, float scale, string[] paletteHex)
    {
        FxSet s = new FxSet();
        s.name = name; s.mode = mode; s.max = count; s.active = 0; s.quadSize = quadSize; s.opacity = opacity;
        s.palette = new Color[paletteHex.Length];
        for (int i = 0; i < paletteHex.Length; i++) s.palette[i] = Hex(paletteHex[i]);
        s.pos = new Vector3[count]; s.vel = new Vector3[count];
        s.phase = new float[count]; s.spin = new float[count]; s.size = new float[count]; s.sway = new float[count];
        s.colorIdx = new int[count];
        s.buf = new ParticleSystem.Particle[count];

        // 与 Web climate_fx.js 完全同序：先取色（1 次），再 wx,wy,wz,vx,vy,vz,phase,spin,size,sway（10 次）
        for (int i = 0; i < count; i++)
        {
            s.colorIdx[i] = (int)(Rng() * s.palette.Length);
            if (s.colorIdx[i] >= s.palette.Length) s.colorIdx[i] = s.palette.Length - 1;
            float wx = (Rng() * 2f - 1f) * 16f;
            float wy = 0.3f + Rng() * 8.5f;
            float wz = -30f + Rng() * 34f;
            float vx = (Rng() * 2f - 1f) * 0.35f;
            float vy = -(0.35f + Rng() * 0.55f);
            float vz = (Rng() * 2f - 1f) * 0.25f;
            float phase = Rng() * 6.283f;
            float spin = 0.5f + Rng() * 1.7f;
            float size = scale * (0.7f + Rng() * 0.7f);
            float sway = 0.4f + Rng() * 0.7f;
            s.pos[i] = new Vector3(wx, wy, wz);
            s.vel[i] = new Vector3(vx, vy, vz);
            s.phase[i] = phase; s.spin[i] = spin; s.size[i] = size; s.sway[i] = sway;
        }

        GameObject go = new GameObject("M0_ClimateFx_" + name);
        go.transform.SetParent(transform, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = 99999f;
        main.startSpeed = 0f;
        main.startSize = quadSize;
        main.maxParticles = count;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0f;
        main.startRotation = 0f;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;
        ParticleSystemRenderer r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.alignment = ParticleSystemRenderSpace.View;
        Shader sprite = Shader.Find("Sprites/Default");
        Material mat = sprite != null ? new Material(sprite) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        mat.name = "M0_ClimateFx_" + name;
        mat.mainTexture = MakeParticleTexture(mode);
        mat.mainTextureScale = Vector2.one;
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.enabled = FxVisible;
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ps.Play();
        s.ps = ps; s.renderer = r;
        return s;
    }

    // mulberry32(20261218) —— 与 Web climate_fx.js 的 rand 同序同种子（每套各自从头？Web 是全局一个 rand 顺序取用）
    private static uint _rngState = 20261218u;
    private static float Rng()
    {
        _rngState += 0x6D2B79F5u;
        uint t = _rngState;
        t = (t ^ (t >> 15)) * (1u | t);
        t ^= t + (t ^ (t >> 7)) * (61u | t);
        return ((t ^ (t >> 14))) / 4294967296f;
    }

    private static Color Hex(string hex)
    {
        Color c;
        return ColorUtility.TryParseHtmlString(hex, out c) ? c : Color.white;
    }

    /// <summary>程序化粒子贴图（白色形状 + alpha；颜色由粒子 startColor 染）：petal / leaf / debris / mote。</summary>
    private static Texture2D MakeParticleTexture(string kind)
    {
        const int N = 64;
        Texture2D tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
        tex.name = "fx_" + kind;
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        Color[] px = new Color[N * N];
        for (int y = 0; y < N; y++)
        {
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f;   // -1..1
                float v = (y + 0.5f) / N * 2f - 1f;
                float a;
                if (kind == "petal")
                {
                    // 水滴形花瓣：|u| <= 0.56*(1-v)/2*sqrt(1-v^2) 形状（v 从 -1 底到 +1 尖）
                    float w = 0.58f * Mathf.Sqrt(Mathf.Max(0f, 1f - v * v)) * (0.55f + 0.45f * (1f - v) * 0.5f);
                    a = SmoothEdge(w, w - 0.10f, Mathf.Abs(u));
                    float vein = SmoothEdge(0.06f, 0f, Mathf.Abs(u)) * Mathf.Clamp01((v + 0.6f) * 2f);
                    a *= 1f - 0.22f * vein;
                }
                else if (kind == "leaf")
                {
                    float w = 0.52f * Mathf.Sqrt(Mathf.Max(0f, 1f - v * v));
                    a = SmoothEdge(w, w - 0.10f, Mathf.Abs(u));
                    float vein = SmoothEdge(0.05f, 0f, Mathf.Abs(u)) * Mathf.Clamp01(1f - Mathf.Abs(v) * 0.9f);
                    a *= 1f - 0.30f * vein;
                }
                else if (kind == "debris")
                {
                    // 不规则五边形：半径随角度扰动的多边形近似
                    float ang = Mathf.Atan2(v, u);
                    float rad = Mathf.Sqrt(u * u + v * v);
                    float lim = 0.62f + 0.16f * Mathf.Sin(ang * 3f + 0.7f) + 0.08f * Mathf.Sin(ang * 5f);
                    a = SmoothEdge(lim, lim - 0.12f, rad);
                }
                else
                {
                    float rad = Mathf.Sqrt(u * u + v * v);
                    a = SmoothEdge(0.95f, 0.15f, rad);
                    a = a * a;
                }
                px[y * N + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, false);
        return tex;
    }

    /// <summary>可反向 edge 的 smoothstep（Web GLSL smoothstep 的 clamp 语义）。</summary>
    private static float SmoothEdge(float edge0, float edge1, float x)
    {
        if (Mathf.Approximately(edge0, edge1)) return x < edge0 ? 0f : 1f;
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    // ---------------- 彩虹 ----------------

    private void BuildRainbow()
    {
        if (_rainbowGo != null) return;
        // 径向 7 圈（t=0..1）：顶点色 alpha 只能随顶点插值，径向渐隐必须落在多圈顶点上才看得见；
        // 每圈颜色/alpha = RainbowColor(t, u)（色相 0.78→0.0、边缘 t∈[0,0.08] 与 [0.92,1] 渐隐），弧两端 u 渐隐。
        const int seg = 56;
        const int rows = 7;
        const float inner = 26f, outer = 29.2f;
        int stride = rows;
        Vector3[] verts = new Vector3[(seg + 1) * rows];
        _rainbowBaseColors = new Color[(seg + 1) * rows];
        int[] tris = new int[seg * (rows - 1) * 6];
        for (int i = 0; i <= seg; i++)
        {
            float u = (float)i / seg;
            float th = Mathf.PI * (0.04f + 0.92f * u);
            float cx = Mathf.Cos(th), sy = Mathf.Sin(th);
            for (int k = 0; k < rows; k++)
            {
                float t = (float)k / (rows - 1);
                float r = Mathf.Lerp(inner, outer, t);
                verts[i * stride + k] = new Vector3(cx * r, sy * r, 0f);
                _rainbowBaseColors[i * stride + k] = RainbowColor(t, u);
            }
            if (i < seg)
            {
                for (int k = 0; k < rows - 1; k++)
                {
                    int a = i * stride + k;
                    int b = (i + 1) * stride + k;
                    int c = a + 1;
                    int d = b + 1;
                    int ti = (i * (rows - 1) + k) * 6;
                    tris[ti] = a; tris[ti + 1] = b; tris[ti + 2] = c;
                    tris[ti + 3] = c; tris[ti + 4] = b; tris[ti + 5] = d;
                }
            }
        }
        _rainbowMesh = new Mesh();
        _rainbowMesh.name = "M0_ClimateRainbowMesh";
        _rainbowMesh.vertices = verts;
        _rainbowMesh.colors = _rainbowBaseColors;
        _rainbowMesh.triangles = tris;
        _rainbowMesh.RecalculateBounds();

        _rainbowGo = new GameObject("M0_ClimateRainbow");
        _rainbowGo.transform.SetParent(transform, false);
        MeshFilter mf = _rainbowGo.AddComponent<MeshFilter>();
        mf.sharedMesh = _rainbowMesh;
        MeshRenderer mr = _rainbowGo.AddComponent<MeshRenderer>();
        Shader sprite = Shader.Find("Sprites/Default");
        _rainbowMat = sprite != null ? new Material(sprite) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        _rainbowMat.name = "M0_ClimateRainbowMat";
        _rainbowMat.mainTexture = Texture2D.whiteTexture;
        _rainbowMat.SetColor("_Color", Color.white);
        _rainbowMat.SetColor("_RendererColor", Color.white); // Sprites/Default 顶点色 = IN.color × _Color × _RendererColor；MeshRenderer 不会自动给 white
        _rainbowMat.renderQueue = 3000;
        mr.sharedMaterial = _rainbowMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        _rainbowGo.SetActive(false);
    }

    private static Color RainbowColor(float t, float u)
    {
        float h = Mathf.Lerp(0.78f, 0f, t);
        Color c = Color.HSVToRGB(Mathf.Repeat(h, 1f), 0.58f, 1f);
        float e = SmoothEdge(0f, 0.07f, u) * SmoothEdge(1f, 0.93f, u) * SmoothEdge(0f, 0.08f, t) * SmoothEdge(1f, 0.92f, t);
        c.a = Mathf.Clamp01(e);
        return c;
    }

    private void ApplyRainbowOpacity(float op)
    {
        if (_rainbowMesh == null || _rainbowBaseColors == null) return;
        if (Mathf.Abs(op - _appliedOpacity) < 0.004f) return;
        _appliedOpacity = op;
        Color[] cols = new Color[_rainbowBaseColors.Length];
        for (int i = 0; i < cols.Length; i++)
        {
            Color c = _rainbowBaseColors[i];
            c.a = _rainbowBaseColors[i].a * op;
            cols[i] = c;
        }
        _rainbowMesh.colors = cols;
    }

    // ---------------- 参数 ----------------

    private static bool HasFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++) if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool TryReadFloatArg(string prefix, out float value)
    {
        value = 0f;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith(prefix + "=", StringComparison.OrdinalIgnoreCase))
                return float.TryParse(args[i].Substring(prefix.Length + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
        return false;
    }
}