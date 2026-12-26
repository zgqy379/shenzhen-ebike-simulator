using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// P9 第一人称 3D 仪表（Windows 同步 Web `main.js` 的 dashPlane / dashHousing）：
///   - 挂在主角车把前方的真实 3D 面板（256×128 动态贴图、URP Unlit，不随 HUD 缩放）；
///   - 第一人称镜头隐藏车壳后，仪表仍在画面下沿可见，随速度 / 电量 / 时钟实时刷新；
///   - 纯像素点阵绘制（不依赖中文字体），避免 OnGUI 贴图/CJK 缺字问题，也保证低分辨率下读数清楚。
/// 探针可读取 Updates / LastText / WorldCenter / RendererVisible 并投影到视口核对可见性。
/// </summary>
public sealed class CityDashboard : MonoBehaviour
{
    public const int TexWidth = 256;
    public const int TexHeight = 128;

    public bool RendererVisible { get { return _renderer != null && _renderer.enabled && _renderer.gameObject.activeInHierarchy; } }
    public int Updates { get; private set; }
    public string LastText { get; private set; } = "";
    public Vector3 WorldCenter { get { return _plane != null ? _plane.position : transform.position; } }
    public Texture2D Texture { get { return _tex; } }
    public Transform PlaneTransform { get { return _plane; } }
    public Transform HousingTransform { get { return _housing; } }

    private Texture2D _tex;
    private Color32[] _pixels;
    private Renderer _renderer;
    private Transform _plane;
    private Transform _housing;
    private Transform _stem;
    private Material _mat;
    private Mesh _mesh;
    private float _speedShown = -1f;
    private float _batteryShown = -1f;
    private int _clockShown = -1;
    private string _weatherShown = "";

    private static readonly Dictionary<char, string[]> Glyphs = BuildGlyphs();

    /// <summary>挂到 rider 根节点（不挂在 visualRoot 下，第一人称隐藏车壳时仍保留）。</summary>
    public static CityDashboard Create(Transform riderRoot)
    {
        if (riderRoot == null) return null;
        GameObject holder = new GameObject("City_Dashboard3D");
        holder.transform.SetParent(riderRoot, false);
        CityDashboard d = holder.AddComponent<CityDashboard>();
        d.Build();
        return d;
    }

    private void Build()
    {
        _tex = new Texture2D(TexWidth, TexHeight, TextureFormat.RGBA32, false, false);
        _tex.name = "CityDashboardTex";
        _tex.filterMode = FilterMode.Point;
        _tex.wrapMode = TextureWrapMode.Clamp;
        _pixels = new Color32[TexWidth * TexHeight];

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Unlit/Texture");
        if (unlit == null) unlit = Shader.Find("Sprites/Default");
        _mat = new Material(unlit != null ? unlit : Shader.Find("Standard"));
        _mat.name = "CityDashboardMat";
        if (unlit != null && unlit.name == "Universal Render Pipeline/Unlit")
        {
            if (_mat.HasProperty("_BaseMap")) _mat.SetTexture("_BaseMap", _tex);
            if (_mat.HasProperty("_BaseColor")) _mat.SetColor("_BaseColor", Color.white);
        }
        else
        {
            _mat.mainTexture = _tex;
        }
        if (_mat.HasProperty("_MainTex")) _mat.SetTexture("_MainTex", _tex);
        if (_mat.HasProperty("_Cull")) _mat.SetFloat("_Cull", 0f);

        GameObject planeGo = new GameObject("DashPlane");
        _plane = planeGo.transform;
        _plane.SetParent(transform, false);
        _plane.localPosition = Vector3.zero;
        _plane.localRotation = Quaternion.identity;
        _plane.localScale = Vector3.one;
        // 尺寸贴合原车把仪表壳（原壳宽 0.170m），旧版 0.205m 宽 + 放到 y=1.255 像一块插杆大广告牌。
        _mesh = BuildQuad(0.138f, 0.069f);
        planeGo.AddComponent<MeshFilter>().sharedMesh = _mesh;
        MeshRenderer mr = planeGo.AddComponent<MeshRenderer>();
        mr.sharedMaterial = _mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        _renderer = mr;

        // 仪表外壳（黑色塑料方盒）挂在面板后上方，给 3D 仪表一点厚度与遮挡关系。
        GameObject housingGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
        housingGo.name = "DashHousing";
        Collider col = housingGo.GetComponent<Collider>();
        if (col != null) Destroy(col);
        _housing = housingGo.transform;
        _housing.SetParent(transform, false);
        _housing.localPosition = Vector3.zero;
        _housing.localRotation = Quaternion.identity;
        _housing.localScale = new Vector3(0.150f, 0.081f, 0.012f);
        MeshRenderer hr = housingGo.GetComponent<MeshRenderer>();
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) lit = Shader.Find("Standard");
        Material hm = new Material(lit);
        hm.name = "CityDashboardHousingMat";
        hm.color = new Color(0.03f, 0.038f, 0.05f, 1f);
        if (hm.HasProperty("_BaseColor")) hm.SetColor("_BaseColor", new Color(0.03f, 0.038f, 0.05f, 1f));
        if (hm.HasProperty("_Smoothness")) hm.SetFloat("_Smoothness", 0.45f);
        if (hm.HasProperty("_Metallic")) hm.SetFloat("_Metallic", 0.35f);
        hr.sharedMaterial = hm;
        hr.shadowCastingMode = ShadowCastingMode.Off;

        // 简易支架，连接到车把方向。
        GameObject stemGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
        stemGo.name = "DashStem";
        Collider scol = stemGo.GetComponent<Collider>();
        if (scol != null) Destroy(scol);
        stemGo.transform.SetParent(transform, false);
        _stem = stemGo.transform;
        stemGo.transform.localPosition = Vector3.zero;
        stemGo.transform.localRotation = Quaternion.identity;
        stemGo.transform.localScale = new Vector3(0.030f, 0.042f, 0.030f);
        stemGo.GetComponent<MeshRenderer>().sharedMaterial = hm;

        DrawDisplay(0f, 68f, 18 * 3600 + 20 * 60, false);
    }

    private static Mesh BuildQuad(float w, float h)
    {
        Mesh m = new Mesh();
        m.name = "CityDashboardQuad";
        float x = w * 0.5f, y = h * 0.5f;
        m.vertices = new[]
        {
            new Vector3(-x, y, 0f), new Vector3(x, y, 0f),
            new Vector3(-x, -y, 0f), new Vector3(x, -y, 0f),
        };
        m.uv = new[]
        {
            new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(0f, 0f), new Vector2(1f, 0f),
        };
        m.triangles = new[] { 0, 1, 2, 2, 1, 3 };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    /// <summary>Interaction 每帧调用；只有量化后的读数变了才重绘贴图。</summary>
    /// <summary>第一人称专属显隐：追尾/电影机位隐藏仪表，避免车把上多一块屏幕。</summary>
    public void SetVisible3D(bool on)
    {
        if (_plane != null && _plane.gameObject.activeSelf != on) _plane.gameObject.SetActive(on);
        if (_housing != null && _housing.gameObject.activeSelf != on) _housing.gameObject.SetActive(on);
        if (_stem != null && _stem.gameObject.activeSelf != on) _stem.gameObject.SetActive(on);
    }

    /// <summary>贴到电鸡原仪表壳表面（模型局部约 (0,1.055,0.46)），朝向骑手眼睛，挂在车把上不悬空。</summary>
    public void AlignToHandlebar()
    {
        if (_plane == null) return;
        RiderController rc = GetComponentInParent<RiderController>();
        if (rc == null) rc = FindObjectOfType<RiderController>();
        Transform vr = rc != null ? rc.visualRoot : null;
        Vector3 mountW;
        Quaternion rot;
        if (vr != null)
        {
            Transform steer = FindDeep(vr, "Bone_Steer");
            Transform mRoot = (steer != null && steer.parent != null) ? steer.parent : vr;
            mountW = mRoot.TransformPoint(new Vector3(0f, 1.056f, 0.456f));
            Quaternion rref = Quaternion.LookRotation(FlatDir(vr.forward, Vector3.forward), Vector3.up);
            rot = rref * Quaternion.Euler(22f, 0f, 0f);
        }
        else
        {
            mountW = transform.TransformPoint(new Vector3(0f, 1.056f, 0.456f));
            rot = transform.rotation * Quaternion.Euler(22f, 0f, 0f);
        }
        _plane.position = mountW;
        _plane.rotation = rot;
        if (_housing != null)
        {
            _housing.position = mountW + rot * new Vector3(0f, 0f, 0.0095f);
            _housing.rotation = rot;
        }
        if (_stem != null)
        {
            _stem.position = mountW + rot * new Vector3(0f, -0.040f, 0.026f);
            _stem.rotation = rot * Quaternion.Euler(10f, 0f, 0f);
        }
    }

    private static Vector3 FlatDir(Vector3 v, Vector3 fallback)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : fallback;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (root == null) return null;
        foreach (Transform ch in root)
        {
            if (ch.name == name) return ch;
            Transform r = FindDeep(ch, name);
            if (r != null) return r;
        }
        return null;
    }

    public void DrawDisplay(float speedKmh, float batteryPct, int clockSec, bool eco)
    {
        if (_plane != null && _plane.gameObject.activeSelf) AlignToHandlebar();
        int speedInt = Mathf.Clamp(Mathf.RoundToInt(speedKmh), 0, 99);
        int batInt = Mathf.Clamp(Mathf.RoundToInt(batteryPct), 0, 100);
        int minuteOfDay = ((clockSec % 86400) + 86400) % 86400 / 60;
        if (_speedShown == speedInt && Mathf.Abs(_batteryShown - batInt) < 0.5f && _clockShown == minuteOfDay)
            return;
        _speedShown = speedInt;
        _batteryShown = batInt;
        _clockShown = minuteOfDay;
        Updates++;
        LastText = string.Format(CultureInfo.InvariantCulture, "{0} km/h | {1}% | {2:00}:{3:00}", speedInt, batInt, minuteOfDay / 60, minuteOfDay % 60);

        Color32 bg = new Color32(5, 11, 18, 255);
        Color32 bgTop = new Color32(12, 30, 44, 255);
        for (int y = 0; y < TexHeight; y++)
        {
            float t = y / (float)(TexHeight - 1);
            Color32 row = Color32.Lerp(bg, bgTop, t);
            int rowOff = y * TexWidth;
            for (int x = 0; x < TexWidth; x++) _pixels[rowOff + x] = row;
        }
        // 细边框 + 顶部高光条
        Color32 border = new Color32(95, 216, 255, 235);
        DrawRect(3, 3, TexWidth - 6, 3, border);
        DrawRect(3, TexHeight - 6, TexWidth - 6, 3, border);
        DrawRect(3, 3, 3, TexHeight - 6, border);
        DrawRect(TexWidth - 6, 3, 3, TexHeight - 6, border);
        DrawRect(12, 10, TexWidth - 24, 2, new Color32(56, 150, 190, 150));

        // 大数字速度（右侧对齐到 x=158）
        Color32 cyan = new Color32(143, 230, 255, 255);
        DrawTextRight(speedInt.ToString(CultureInfo.InvariantCulture), 160, 32, 8, cyan);
        DrawText("km/h", 176, 65, 2, new Color32(127, 168, 196, 255));

        // 电量条（右上）
        int batW = 50;
        DrawRect(188, 18, batW + 6, 16, new Color32(60, 90, 110, 255));
        DrawRect(190, 20, batW + 2, 12, new Color32(16, 26, 36, 255));
        Color32 batCol = batInt <= 20 ? new Color32(255, 178, 80, 255) : (eco ? new Color32(255, 194, 102, 255) : new Color32(53, 214, 184, 255));
        int fill = Mathf.RoundToInt(batW * Mathf.Clamp01(batInt / 100f));
        if (fill > 0) DrawRect(192, 22, fill, 8, batCol);
        DrawText(batInt.ToString(CultureInfo.InvariantCulture) + "%", 184, 40, 2, new Color32(157, 176, 197, 255));

        // 时钟（左下）
        string clock = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", minuteOfDay / 60, minuteOfDay % 60);
        DrawText(clock, 14, 100, 3, new Color32(190, 214, 230, 255));

        // 速度>0 指示点 + 右侧三格信号条
        Color32 signal = speedInt > 0 ? new Color32(95, 216, 255, 255) : new Color32(53, 80, 106, 255);
        DrawRect(222, 92, 10, 10, signal);
        DrawRect(238, 86, 4, 16, new Color32(61, 107, 135, 255));
        DrawRect(244, 82, 4, 20, new Color32(61, 107, 135, 255));

        _tex.SetPixels32(_pixels);
        _tex.Apply(false, false);
    }

    private void DrawRect(int x, int y, int w, int h, Color32 c)
    {
        int x0 = Mathf.Clamp(x, 0, TexWidth);
        int y0 = Mathf.Clamp(y, 0, TexHeight);
        int x1 = Mathf.Clamp(x + w, 0, TexWidth);
        int y1 = Mathf.Clamp(y + h, 0, TexHeight);
        for (int yy = y0; yy < y1; yy++)
        {
            int off = yy * TexWidth;
            for (int xx = x0; xx < x1; xx++) _pixels[off + xx] = c;
        }
    }

    private void DrawText(string text, int x, int y, int scale, Color32 c)
    {
        for (int i = 0; i < text.Length; i++)
        {
            DrawGlyph(text[i], x + i * 6 * scale, y, scale, c);
        }
    }

    private void DrawTextRight(string text, int xRight, int y, int scale, Color32 c)
    {
        int w = text.Length * 6 * scale - scale;
        DrawText(text, xRight - w, y, scale, c);
    }

    private void DrawGlyph(char ch, int x, int y, int scale, Color32 c)
    {
        string[] rows;
        if (!Glyphs.TryGetValue(ch, out rows)) return;
        for (int ry = 0; ry < rows.Length; ry++)
        {
            // Texture2D 像素行 0 在底部（与 Quad 的 v=0 对应），字形表第 0 行是顶部，这里上下翻转，文字才正立。
            string row = rows[rows.Length - 1 - ry];
            for (int rx = 0; rx < row.Length; rx++)
            {
                if (row[rx] == '#') DrawRect(x + rx * scale, y + ry * scale, scale, scale, c);
            }
        }
    }

    private void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
        if (_mat != null) Destroy(_mat);
        if (_tex != null) Destroy(_tex);
    }

    private static Dictionary<char, string[]> BuildGlyphs()
    {
        Dictionary<char, string[]> d = new Dictionary<char, string[]>();
        d['0'] = new[] { ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###." };
        d['1'] = new[] { "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###." };
        d['2'] = new[] { ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####" };
        d['3'] = new[] { "####.", "....#", "....#", ".###.", "....#", "....#", "####." };
        d['4'] = new[] { "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#." };
        d['5'] = new[] { "#####", "#....", "####.", "....#", "....#", "#...#", ".###." };
        d['6'] = new[] { ".###.", "#....", "#....", "####.", "#...#", "#...#", ".###." };
        d['7'] = new[] { "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#..." };
        d['8'] = new[] { ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###." };
        d['9'] = new[] { ".###.", "#...#", "#...#", ".####", "....#", "....#", ".###." };
        d[':'] = new[] { ".....", "..#..", "..#..", ".....", "..#..", "..#..", "....." };
        d['%'] = new[] { "##..#", "##.#.", "...#.", "..#..", ".#...", ".#.##", "#..##" };
        d['/'] = new[] { "....#", "....#", "...#.", "..#..", ".#...", "#....", "#...." };
        d['k'] = new[] { "#....", "#....", "#..#.", "#.#..", "##...", "#.#..", "#..#." };
        d['m'] = new[] { ".....", ".....", "##.#.", "#.#.#", "#.#.#", "#.#.#", "#.#.#" };
        d['h'] = new[] { "#....", "#....", "#.##.", "##..#", "#...#", "#...#", "#...#" };
        d['C'] = new[] { ".###.", "#...#", "#....", "#....", "#....", "#...#", ".###." };
        d['L'] = new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" };
        d['E'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" };
        d['A'] = new[] { ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" };
        d['R'] = new[] { "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#" };
        d['I'] = new[] { ".###.", "..#..", "..#..", "..#..", "..#..", "..#..", ".###." };
        d['N'] = new[] { "#...#", "##..#", "##..#", "#.#.#", "#..##", "#..##", "#...#" };
        d['.'] = new[] { ".....", ".....", ".....", ".....", ".....", "..#..", "..#.." };
        d[' '] = new[] { ".....", ".....", ".....", ".....", ".....", ".....", "....." };
        return d;
    }
}