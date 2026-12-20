// M0 高细节 3D 世界生成器（编辑器工具，自制程序化几何 + 已有 CC0 贴图 + 自产无品牌店招）：
//   - 临街建筑：底商橱窗/门框/雨棚/店招、逐层窗框+玻璃+亮窗、阳台栏杆/晾衣/绿植、空调外机、雨水管、女儿墙、屋顶设备；
//   - 玻璃幕墙塔楼、路口交通信号灯、斑马线、车道箭头、非机动车道图标、井盖、排水篦、积水；
//   - 行道树/花坛、公交站、换电柜、共享单车、停放电动车、垃圾桶、电线杆与架空线、路口防撞柱、施工围挡与锥桶；
//   - 远景天际线剪影（自产发光窗格贴图）。
// 所有部件按材质合并成静态网格（每个材质 1 个 draw call），由 M0SceneBuilder 在生成场景时调用。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class M0ArtWorldBuilder
{
    private const string MatDir = "Assets/Materials/M0Art";
    private const string MeshDir = "Assets/Meshes/M0Art";
    private const string TexDir = "Assets/Textures/M0Art";
    private const string Marker = "[M0Art]";
    private const float FaceX = 8.8f;
    private const float GroundY = 0.105f;
    private const float InterZ0 = 94f;
    private const float InterZ1 = 106f;

    private static Dictionary<string, Material> _mats;
    private static Mesh _quadMesh;

    private class BuildingDef
    {
        public float z0, z1, h, depth;
        public int side;   // +1 右侧（+X），-1 左侧（-X）
        public int type;   // 0 城中村砖楼，1 涂料住宅/商住，2 玻璃幕墙塔楼，3 立面混搭
        public BuildingDef(float z0, float z1, float h, float depth, int side, int type)
        { this.z0 = z0; this.z1 = z1; this.h = h; this.depth = depth; this.side = side; this.type = type; }
    }

    private static readonly BuildingDef[] Buildings =
    {
        // 起点后侧两栋：补齐 z=-8..8，避免起点/近景背景露出建筑侧墙和悬空远景
        new BuildingDef(-8f, 8f, 18.0f, 12f, 1, 1),
        new BuildingDef(-8f, 8f, 26.0f, 13f, -1, 3),
        // 右侧（+X）：城中村砖楼 / 涂料楼为主，底商密集
        new BuildingDef(8f, 26f, 16.5f, 12f, 1, 0),
        new BuildingDef(26f, 44f, 19.0f, 11f, 1, 1),
        new BuildingDef(44f, 64f, 15.0f, 12f, 1, 0),
        new BuildingDef(64f, 82f, 22.0f, 13f, 1, 1),
        new BuildingDef(82f, 90f, 18.0f, 11f, 1, 0),
        new BuildingDef(110f, 130f, 24.0f, 12f, 1, 1),
        new BuildingDef(130f, 152f, 20.0f, 12f, 1, 0),
        new BuildingDef(152f, 174f, 18.0f, 12f, 1, 0),
        new BuildingDef(174f, 196f, 26.0f, 13f, 1, 1),
        // 左侧（-X）：玻璃幕墙塔楼 + 商住楼
        new BuildingDef(8f, 28f, 34.0f, 14f, -1, 2),
        new BuildingDef(28f, 50f, 24.0f, 13f, -1, 3),
        new BuildingDef(50f, 70f, 18.0f, 12f, -1, 1),
        new BuildingDef(70f, 90f, 30.0f, 14f, -1, 2),
        new BuildingDef(110f, 132f, 28.0f, 13f, -1, 3),
        new BuildingDef(132f, 154f, 22.0f, 12f, -1, 1),
        new BuildingDef(154f, 176f, 38.0f, 14f, -1, 2),
        new BuildingDef(176f, 196f, 20.0f, 12f, -1, 0),
    };

    // -----------------------------------------------------------------------
    // 对外入口
    // -----------------------------------------------------------------------
    public static void BuildWorld(Transform parent, int seed)
    {
        EnsureMaterials();
        var rng = new System.Random(seed);
        var b = new Batch();
        // 起点后方的地面补片（旧路面从 z=0 开始，避免起点背后出现悬空建筑/天空）
        b.Box(Mat("M0Art_GroundDark"), new Vector3(0f, -0.20f, -42f), new Vector3(160f, 0.40f, 84f));
        BuildBuildings(b, rng);
        BuildSkyline(b, rng);
        BuildStreetProps(b, rng);
        BuildRoadDetails(b, rng);
        BuildConstructionEnd(b);
        int groups;
        long tris;
        b.Combine(parent, out groups, out tris);
        Debug.Log(Marker + " 世界细节完成：合并网格组=" + groups + "，新增三角面=" + tris
                  + "，材质数=" + _mats.Count + "，覆盖建筑=" + Buildings.Length + " 栋");
    }

    public static Material Mat(string key)
    {
        if (_mats == null) EnsureMaterials();
        Material m;
        return _mats.TryGetValue(key, out m) ? m : null;
    }

    // -----------------------------------------------------------------------
    // 材质
    // -----------------------------------------------------------------------
    private static void EnsureMaterials()
    {
        if (_mats != null) return;
        _mats = new Dictionary<string, Material>();
        EnsureFolder(MatDir);
        EnsureFolder(TexDir);
        AssetDatabase.Refresh();

        // 店招/天际线贴图导入参数（Clamp，sRGB）
        ConfigureTexture(TexDir + "/sign_food.png", false, false, true);
        ConfigureTexture(TexDir + "/sign_tea.png", false, false, true);
        ConfigureTexture(TexDir + "/sign_service.png", false, false, true);
        ConfigureTexture(TexDir + "/sign_notice.png", false, false, true);
        ConfigureTexture(TexDir + "/sign_v_tea.png", false, false, true);
        ConfigureTexture(TexDir + "/sign_v_food.png", false, false, true);
        ConfigureTexture(TexDir + "/sign_v_service.png", false, false, true);
        ConfigureTexture(TexDir + "/sign_v_conv.png", false, false, true);
        ConfigureTexture(TexDir + "/skyline_windows.png", false, false, false);

        string cc0 = "Assets/Textures/CC0";
        MakeTextured("M0Art_WallBrick", cc0 + "/brick_wall_006/brick_wall_006_diff_1k.jpg",
            cc0 + "/brick_wall_006/brick_wall_006_nor_1k.jpg", cc0 + "/brick_wall_006/brick_wall_006_ao_1k.jpg",
            new Vector2(2.5f, 2.5f), new Color(0.78f, 0.74f, 0.72f), 0.28f, 0.0f);
        // 2026-12-17：CC0 painted_concrete 原图是绿色漆面，黄昏灯下呈迷彩锈斑；改用自制中性灰混凝土贴图。
        MakeSingleTextured("M0Art_WallConcrete", TexDir + "/concrete_wall.png", new Vector2(1.5f, 1.5f),
            new Color(0.90f, 0.92f, 0.96f), 0.30f, 0.0f);
        MakeTextured("M0Art_WallFacade", cc0 + "/Facade021A/Facade021A_1K_Color.jpg",
            cc0 + "/Facade021A/Facade021A_1K_NormalGL.jpg", cc0 + "/Facade021A/Facade021A_1K_AmbientOcclusion.jpg",
            new Vector2(2.5f, 2.5f), new Color(0.62f, 0.66f, 0.72f), 0.55f, 0.08f);

        Solid("M0Art_GlassDark", new Color(0.025f, 0.045f, 0.062f), 0.55f, 0.94f);
        MakeSingleTextured("M0Art_GlassLitWarm", TexDir + "/win_warm.png", Vector2.one,
            new Color(0.86f, 0.86f, 0.86f), 0.62f, 0.0f, 1.10f, new Color(1f, 0.96f, 0.90f));
        MakeSingleTextured("M0Art_GlassLitCool", TexDir + "/win_cool.png", Vector2.one,
            new Color(0.86f, 0.86f, 0.86f), 0.62f, 0.0f, 1.00f, new Color(0.94f, 0.98f, 1f));
        Solid("M0Art_FrameDark", new Color(0.045f, 0.050f, 0.055f), 0.65f, 0.52f);
        Solid("M0Art_TrimConcrete", new Color(0.36f, 0.37f, 0.385f), 0.0f, 0.28f);
        Solid("M0Art_TrimMetal", new Color(0.13f, 0.145f, 0.16f), 0.72f, 0.50f);
        MakeSingleTextured("M0Art_ShopLitWarm", TexDir + "/shop_warm.png", Vector2.one,
            new Color(0.82f, 0.82f, 0.82f), 0.60f, 0.0f, 1.05f, new Color(1f, 0.95f, 0.88f));
        MakeSingleTextured("M0Art_ShopLitCool", TexDir + "/shop_cool.png", Vector2.one,
            new Color(0.82f, 0.82f, 0.82f), 0.60f, 0.0f, 0.95f, new Color(0.94f, 0.98f, 1f));
        MakeSingleTextured("M0Art_ShopShutter", TexDir + "/shop_shutter.png", Vector2.one,
            new Color(0.86f, 0.86f, 0.86f), 0.36f, 0.25f);
        // 2026-12-17 深度优化：按业态区分橱窗（奶茶/餐饮/便利店/修车铺），打破整街重复书架感
        MakeSingleTextured("M0Art_ShopTea", TexDir + "/shop_tea.png", Vector2.one,
            new Color(0.84f, 0.84f, 0.84f), 0.58f, 0.0f, 1.00f, new Color(0.92f, 1f, 0.98f));
        MakeSingleTextured("M0Art_ShopFood", TexDir + "/shop_food.png", Vector2.one,
            new Color(0.84f, 0.82f, 0.80f), 0.56f, 0.0f, 1.15f, new Color(1f, 0.93f, 0.84f));
        MakeSingleTextured("M0Art_ShopConv", TexDir + "/shop_conv.png", Vector2.one,
            new Color(0.86f, 0.86f, 0.86f), 0.60f, 0.0f, 1.05f, new Color(0.96f, 1f, 1f));
        MakeSingleTextured("M0Art_ShopRepair", TexDir + "/shop_repair.png", Vector2.one,
            new Color(0.82f, 0.82f, 0.80f), 0.42f, 0.0f, 0.55f, new Color(1f, 0.94f, 0.84f));
        Solid("M0Art_FabricRed", new Color(0.40f, 0.07f, 0.055f), 0.0f, 0.30f);
        Solid("M0Art_FabricGreen", new Color(0.055f, 0.20f, 0.14f), 0.0f, 0.30f);
        Solid("M0Art_Wood", new Color(0.21f, 0.145f, 0.085f), 0.0f, 0.30f);
        Solid("M0Art_Foliage", new Color(0.065f, 0.145f, 0.060f), 0.0f, 0.22f);
        Solid("M0Art_FoliageLight", new Color(0.150f, 0.235f, 0.082f), 0.0f, 0.24f);
        MakePuddle("M0Art_Puddle");
        Solid("M0Art_SignalRed", new Color(0.35f, 0.03f, 0.02f), 0.0f, 0.45f, new Color(1.00f, 0.10f, 0.06f), 2.6f);
        Solid("M0Art_SignalGreen", new Color(0.04f, 0.30f, 0.12f), 0.0f, 0.45f, new Color(0.08f, 0.92f, 0.42f), 2.2f);
        Solid("M0Art_ReflectYellow", new Color(0.55f, 0.42f, 0.06f), 0.0f, 0.4f, new Color(0.85f, 0.66f, 0.12f), 0.55f);
        Solid("M0Art_ConeOrange", new Color(0.62f, 0.19f, 0.035f), 0.0f, 0.36f);
        Solid("M0Art_HoardingBlue", new Color(0.055f, 0.19f, 0.36f), 0.05f, 0.42f);
        Solid("M0Art_HoardingWhite", new Color(0.68f, 0.70f, 0.72f), 0.05f, 0.40f);
        Solid("M0Art_RoadPaint", new Color(0.72f, 0.73f, 0.72f), 0.0f, 0.46f);
        Solid("M0Art_GroundDark", new Color(0.045f, 0.050f, 0.058f), 0.0f, 0.35f);

        MakeSign("M0Art_SignFood", TexDir + "/sign_food.png");
        MakeSign("M0Art_SignTea", TexDir + "/sign_tea.png");
        MakeSign("M0Art_SignService", TexDir + "/sign_service.png");
        MakeSign("M0Art_SignConv", TexDir + "/sign_conv.png");
        MakeSign("M0Art_SignNotice", TexDir + "/sign_notice.png");
        MakeSign("M0Art_SignVTea", TexDir + "/sign_v_tea.png");
        MakeSign("M0Art_SignVFood", TexDir + "/sign_v_food.png");
        MakeSign("M0Art_SignVService", TexDir + "/sign_v_service.png");
        MakeSign("M0Art_SignVConv", TexDir + "/sign_v_conv.png");
        MakeSkyline("M0Art_Skyline", TexDir + "/skyline_windows.png");

        // 车漆 / 衣着 / 头盔变体（场景生成器实例化精细电鸡时替换材质）
        Solid("M0Art_Paint_Graphite", new Color(0.21f, 0.23f, 0.25f), 0.38f, 0.62f);
        Solid("M0Art_Paint_Blue", new Color(0.055f, 0.17f, 0.33f), 0.38f, 0.62f);
        Solid("M0Art_Paint_Red", new Color(0.40f, 0.065f, 0.055f), 0.38f, 0.62f);
        Solid("M0Art_Paint_White", new Color(0.70f, 0.71f, 0.70f), 0.28f, 0.62f);
        Solid("M0Art_Paint_Teal", new Color(0.045f, 0.26f, 0.25f), 0.38f, 0.62f);
        // 2026-12-19 主角电鸡 V2：车漆变体挂 HeroPaint_Normal 微法线（与 EBDetail_Body 同源，由 generate_ebike_detail_v2.py 生成）
        Texture2D heroPaintNormal = ConfigureTexture("Assets/Textures/EbikeDetail/HeroPaint_Normal.png", true, true, false);
        if (heroPaintNormal != null)
        {
            string[] heroPaintKeys = { "M0Art_Paint_Graphite", "M0Art_Paint_Blue", "M0Art_Paint_Red", "M0Art_Paint_White", "M0Art_Paint_Teal" };
            foreach (string hpk in heroPaintKeys)
            {
                Material hpm = Mat(hpk);
                hpm.SetTexture("_BumpMap", heroPaintNormal);
                hpm.SetFloat("_BumpScale", 0.32f);
                hpm.EnableKeyword("_NORMALMAP");
                EditorUtility.SetDirty(hpm);
            }
        }
        else
        {
            Debug.LogWarning(Marker + " HeroPaint_Normal.png 缺失：车漆变体暂无微法线，请先运行 game/Tools/Ebike/generate_ebike_detail_v2.py");
        }
        Solid("M0Art_Cloth_White", new Color(0.70f, 0.71f, 0.72f), 0.0f, 0.30f);
        Solid("M0Art_Cloth_LightBlue", new Color(0.34f, 0.47f, 0.61f), 0.0f, 0.30f);
        Solid("M0Art_Cloth_Navy", new Color(0.075f, 0.10f, 0.17f), 0.0f, 0.30f);
        Solid("M0Art_Cloth_Gray", new Color(0.33f, 0.34f, 0.36f), 0.0f, 0.30f);
        Solid("M0Art_Cloth_Yellow", new Color(0.82f, 0.60f, 0.075f), 0.0f, 0.32f);
        Solid("M0Art_Cloth_Black", new Color(0.03f, 0.032f, 0.036f), 0.0f, 0.28f);
        Solid("M0Art_Pants_Dark", new Color(0.065f, 0.08f, 0.11f), 0.0f, 0.28f);
        Solid("M0Art_Helmet_LightGray", new Color(0.55f, 0.57f, 0.60f), 0.06f, 0.64f);
        Solid("M0Art_Helmet_White", new Color(0.76f, 0.77f, 0.78f), 0.05f, 0.64f);
        Solid("M0Art_Helmet_Black", new Color(0.035f, 0.038f, 0.042f), 0.08f, 0.62f);
        Solid("M0Art_Helmet_Yellow", new Color(0.84f, 0.62f, 0.075f), 0.05f, 0.66f);
        AssetDatabase.SaveAssets();
        Debug.Log(Marker + " 材质就绪：" + _mats.Count + " 个，目录 " + MatDir);
    }

    private static Material NewMat(string key)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        string path = MatDir + "/" + key + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(sh);
            m.name = key;
            AssetDatabase.CreateAsset(m, path);
            FixMetaGuid(path);
        }
        m.shader = sh;
        _mats[key] = m;
        return m;
    }

    private static Material Solid(string key, Color baseCol, float metallic, float smoothness, Color? emission = null, float emissionIntensity = 1f)
    {
        Material m = NewMat(key);
        m.SetColor("_BaseColor", baseCol);
        m.SetColor("_Color", baseCol);
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Smoothness", smoothness);
        if (emission.HasValue)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission.Value * emissionIntensity);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        else
        {
            m.DisableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", Color.black);
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material MakeTextured(string key, string diffPath, string norPath, string aoPath, Vector2 tiling, Color tint, float smoothness, float metallic)
    {
        Texture2D diff = ConfigureTexture(diffPath, false, false, false);
        Texture2D nor = ConfigureTexture(norPath, true, true, false);
        Texture2D ao = ConfigureTexture(aoPath, false, true, false);
        Material m = NewMat(key);
        if (diff != null)
        {
            m.SetTexture("_BaseMap", diff);
            m.SetTexture("_MainTex", diff);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetTextureScale("_MainTex", tiling);
            m.SetTextureOffset("_BaseMap", Vector2.zero);
        }
        if (nor != null)
        {
            m.SetTexture("_BumpMap", nor);
            m.SetFloat("_BumpScale", 1f);
            m.EnableKeyword("_NORMALMAP");
            m.SetTextureScale("_BumpMap", new Vector2(1f, 1f));
        }
        if (ao != null)
        {
            m.SetTexture("_OcclusionMap", ao);
            m.SetFloat("_OcclusionStrength", 1f);
            m.EnableKeyword("_OCCLUSIONMAP");
        }
        m.SetColor("_BaseColor", tint);
        m.SetColor("_Color", tint);
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Smoothness", smoothness);
        m.DisableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.black);
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material MakeSingleTextured(string key, string texPath, Vector2 tiling, Color tint,
        float smoothness, float metallic, float emissionIntensity = 0f, Color? emissionTint = null)
    {
        Texture2D tex = ConfigureTexture(texPath, false, false, true);
        Material m = NewMat(key);
        if (tex != null)
        {
            m.SetTexture("_BaseMap", tex);
            m.SetTexture("_MainTex", tex);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetTextureScale("_MainTex", tiling);
            m.SetTextureOffset("_BaseMap", Vector2.zero);
            if (emissionIntensity > 0f)
            {
                m.SetTexture("_EmissionMap", tex);
                m.SetTextureScale("_EmissionMap", tiling);
                Color et = emissionTint ?? Color.white;
                m.SetColor("_EmissionColor", et * emissionIntensity);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                m.DisableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", Color.black);
            }
        }
        m.SetColor("_BaseColor", tint);
        m.SetColor("_Color", tint);
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material MakePuddle(string key)
    {
        Material m = NewMat(key);
        Color c = new Color(0.10f, 0.13f, 0.17f, 0.30f);
        m.SetColor("_BaseColor", c);
        m.SetColor("_Color", c);
        m.SetFloat("_Metallic", 0.06f);
        m.SetFloat("_Smoothness", 0.78f);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_AlphaClip", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.DisableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.black);
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material MakeSign(string key, string texPath)
    {
        Texture2D tex = ConfigureTexture(texPath, false, false, true);
        Material m = NewMat(key);
        m.SetTexture("_BaseMap", tex);
        m.SetTexture("_MainTex", tex);
        m.SetTextureScale("_BaseMap", Vector2.one);
        m.SetColor("_BaseColor", Color.white);
        m.SetColor("_Color", Color.white);
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Smoothness", 0.35f);
        m.SetTexture("_EmissionMap", tex);
        m.SetColor("_EmissionColor", new Color(1.55f, 1.55f, 1.55f));
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material MakeSkyline(string key, string texPath)
    {
        Texture2D tex = ConfigureTexture(texPath, false, false, false);
        Material m = NewMat(key);
        m.SetTexture("_BaseMap", tex);
        m.SetTexture("_MainTex", tex);
        m.SetTextureScale("_BaseMap", new Vector2(1.6f, 4.2f));
        m.SetTextureScale("_MainTex", new Vector2(1.6f, 4.2f));
        m.SetColor("_BaseColor", new Color(0.62f, 0.68f, 0.82f));
        m.SetColor("_Color", new Color(0.62f, 0.68f, 0.82f));
        m.SetFloat("_Metallic", 0.20f);
        m.SetFloat("_Smoothness", 0.50f);
        m.SetTexture("_EmissionMap", tex);
        m.SetTextureScale("_EmissionMap", new Vector2(1.6f, 4.2f));
        m.SetColor("_EmissionColor", new Color(0.55f, 0.53f, 0.48f));
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Texture2D ConfigureTexture(string assetPath, bool normal, bool linear, bool clamp)
    {
        if (!File.Exists(Path.GetFullPath(assetPath))) { Debug.LogWarning(Marker + " 贴图不存在: " + assetPath); return null; }
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        TextureImporter imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (imp != null)
        {
            bool changed = false;
            TextureImporterType tt = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != tt) { imp.textureType = tt; changed = true; }
            bool srgb = !normal && !linear;
            if (imp.sRGBTexture != srgb) { imp.sRGBTexture = srgb; changed = true; }
            TextureWrapMode wrap = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            if (imp.wrapMode != wrap) { imp.wrapMode = wrap; changed = true; }
            if (imp.maxTextureSize != 1024) { imp.maxTextureSize = 1024; changed = true; }
            if (!imp.mipmapEnabled) { imp.mipmapEnabled = true; changed = true; }
            if (changed) imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
    }

    // -----------------------------------------------------------------------
    // 批量几何合并
    // -----------------------------------------------------------------------
    private class Batch
    {
        private readonly List<Transform> _groups = new List<Transform>();
        private readonly Dictionary<string, Transform> _byMat = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Material> _matByKey = new Dictionary<string, Material>();
        private readonly Dictionary<string, int> _counts = new Dictionary<string, int>();
        private int _prims;

        private bool CastShadows(string key)
        {
            return !(key.Contains("Glass") || key.Contains("Sign") || key.Contains("Shop")
                     || key.Contains("Skyline") || key.Contains("Puddle") || key.Contains("RoadPaint")
                     || key.Contains("ReflectYellow"));
        }

        private Transform Group(Material m)
        {
            string key = m.name;
            Transform t;
            if (!_byMat.TryGetValue(key, out t))
            {
                var go = new GameObject("tmp_" + key);
                t = go.transform;
                _byMat[key] = t;
                _groups.Add(t);
                _matByKey[key] = m;
                _counts[key] = 0;
            }
            return t;
        }

        private void Prim(PrimitiveType type, Material m, Vector3 pos, Vector3 scale, Quaternion rot)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
            go.transform.SetParent(Group(m), false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = m;
            mr.shadowCastingMode = CastShadows(m.name) ? ShadowCastingMode.On : ShadowCastingMode.Off;
            mr.receiveShadows = true;
            string k = m.name;
            _counts[k] = _counts[k] + 1;
            _prims++;
        }

        public void Box(Material m, Vector3 pos, Vector3 size, Quaternion? rot = null)
        {
            Prim(PrimitiveType.Cube, m, pos, size, rot ?? Quaternion.identity);
        }

        public void Cyl(Material m, Vector3 pos, float diameter, float height, Quaternion? rot = null)
        {
            Prim(PrimitiveType.Cylinder, m, pos, new Vector3(diameter, height * 0.5f, diameter), rot ?? Quaternion.identity);
        }

        public void Sphere(Material m, Vector3 pos, Vector3 diameterScale)
        {
            Prim(PrimitiveType.Sphere, m, pos, diameterScale, Quaternion.identity);
        }

        public void Quad(Material m, Vector3 pos, Vector3 normal, float width, float height, float uvFlipX = 1f)
        {
            if (_quadMesh == null) _quadMesh = BuildQuadMesh();
            var go = new GameObject("tmp_quad_" + m.name);
            go.transform.SetParent(Group(m), false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.LookRotation(normal.normalized, Vector3.up);
            go.transform.localScale = new Vector3(width * uvFlipX, height, 1f);
            go.AddComponent<MeshFilter>().sharedMesh = _quadMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = m;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            _counts[m.name] = _counts[m.name] + 1;
            _prims++;
        }

        public void Combine(Transform parent, out int groups, out long tris)
        {
            EnsureFolder(MeshDir);
            var root = new GameObject("M0_ArtWorld").transform;
            root.SetParent(parent, false);
            groups = 0;
            tris = 0;
            var sb = new StringBuilder();
            foreach (Transform g in _groups)
            {
                if (g == null || g.childCount == 0) continue;
                MeshFilter[] filters = g.GetComponentsInChildren<MeshFilter>();
                CombineInstance[] combines = new CombineInstance[filters.Length];
                for (int i = 0; i < filters.Length; i++)
                {
                    combines[i] = new CombineInstance
                    {
                        mesh = filters[i].sharedMesh,
                        transform = g.worldToLocalMatrix * filters[i].transform.localToWorldMatrix,
                    };
                }
                string key = g.name.Substring(4);
                Mesh mesh = new Mesh();
                mesh.name = "M0Art_" + key;
                mesh.indexFormat = IndexFormat.UInt32;
                mesh.CombineMeshes(combines, true, true);
                mesh.RecalculateBounds();
                string assetPath = MeshDir + "/" + mesh.name + ".asset";
                AssetDatabase.DeleteAsset(assetPath);
                AssetDatabase.CreateAsset(mesh, assetPath);
                FixMetaGuid(assetPath);

                var go = new GameObject(mesh.name);
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _matByKey[key];
                mr.shadowCastingMode = CastShadows(key) ? ShadowCastingMode.On : ShadowCastingMode.Off;
                mr.receiveShadows = true;
                groups++;
                int t = mesh.triangles.Length / 3;
                tris += t;
                sb.Append(key).Append('=').Append(t).Append(_counts[key]).Append("*; ");
            }
            foreach (Transform g in _groups) if (g != null) UnityEngine.Object.DestroyImmediate(g.gameObject);
            // 注意：root（M0_ArtWorld）是最终保留节点，只销毁临时分组。
            Debug.Log(Marker + " 合并组明细（三角面*基础件数）：" + sb);
        }

        private static Mesh BuildQuadMesh()
        {
            var m = new Mesh();
            m.name = "M0Art_QuadUnit";
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
            };
            m.uv = new[] { new Vector2(1, 0), new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1) }; // 正面读字不镜像
            m.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            m.triangles = new[] { 0, 2, 3, 0, 1, 2 }; // 正向朝向 +Z，避免背面剔除导致店招/告示不可见
            m.RecalculateBounds();
            return m;
        }
    }

    // -----------------------------------------------------------------------
    // 建筑
    // -----------------------------------------------------------------------
    private static void BuildBuildings(Batch b, System.Random rng)
    {
        for (int bi = 0; bi < Buildings.Length; bi++)
        {
            BuildingDef d = Buildings[bi];
            BuildOneBuilding(b, d, rng, bi);
        }
    }

    private static void BuildOneBuilding(Batch b, BuildingDef d, System.Random rng, int index)
    {
        float width = d.z1 - d.z0;
        float zMid = (d.z0 + d.z1) * 0.5f;
        float xCenter = d.side * (FaceX + d.depth * 0.5f);
        float faceX = d.side * FaceX;

        Material wall = d.type == 0 ? Mat("M0Art_WallBrick") : (d.type == 1 ? Mat("M0Art_WallConcrete") : Mat("M0Art_WallFacade"));
        // 主体
        b.Box(wall, new Vector3(xCenter, d.h * 0.5f, zMid), new Vector3(d.depth, d.h, width));
        // 顶部女儿墙出挑 + 屋顶设备
        b.Box(Mat("M0Art_TrimConcrete"), new Vector3(xCenter, d.h + 0.20f, zMid), new Vector3(d.depth + 0.35f, 0.46f, width + 0.35f));
        b.Box(Mat("M0Art_TrimConcrete"), new Vector3(faceX + d.side * 0.12f, d.h + 0.55f, zMid), new Vector3(0.24f, 0.55f, width + 0.2f));
        if (d.type != 2)
        {
            // 屋顶水箱、空调机组、避雷针
            float rx = d.side * (FaceX + d.depth * 0.55f);
            b.Cyl(Mat("M0Art_TrimMetal"), new Vector3(rx, d.h + 1.45f, zMid + width * 0.12f), 1.55f, 1.9f);
            b.Box(Mat("M0Art_FrameDark"), new Vector3(rx + d.side * 1.4f, d.h + 0.95f, zMid - width * 0.15f), new Vector3(1.5f, 1.0f, 2.2f));
            b.Cyl(Mat("M0Art_FrameDark"), new Vector3(faceX + d.side * 0.4f, d.h + 2.6f, zMid - width * 0.36f), 0.06f, 3.6f);
        }
        else
        {
            // 玻璃塔楼冠部 + 天线
            b.Box(Mat("M0Art_TrimMetal"), new Vector3(xCenter, d.h + 1.2f, zMid), new Vector3(d.depth * 0.55f, 2.2f, width * 0.55f));
            b.Cyl(Mat("M0Art_FrameDark"), new Vector3(xCenter, d.h + 4.4f, zMid), 0.10f, 4.4f);
        }

        if (d.type == 2) BuildGlassTower(b, d, faceX, width, zMid, rng, index);
        else
        {
            BuildMasonryBuilding(b, d, faceX, width, zMid, rng, index);
            // 2026-12-17 运行时验收：路口两侧的 4 栋转角楼山墙（z=90 / z=110 的端面）
            // 原先是整块无窗素墙，在事件镜头里占掉半屏、像没做完；给临路口的端面补窗格/空调/管线。
            if (Mathf.Abs(d.z1 - 90f) < 0.05f) BuildGableFacade(b, d, d.z1, 1f, rng);
            if (Mathf.Abs(d.z0 - 110f) < 0.05f) BuildGableFacade(b, d, d.z0, -1f, rng);
        }
    }

    /// <summary>路口可见的楼栋端墙（山墙）立面细节：窗框+玻璃+窗台+空调+落水管+底部墙裙。</summary>
    private static void BuildGableFacade(Batch b, BuildingDef d, float zFace, float nz, System.Random rng)
    {
        Material frame = Mat("M0Art_FrameDark");
        Material trim = Mat("M0Art_TrimConcrete");
        float xMin = d.side > 0 ? FaceX + 0.85f : -(FaceX + d.depth - 0.85f);
        float span = d.depth - 1.7f;
        float xMid = xMin + span * 0.5f;
        int cols = Mathf.Max(2, Mathf.RoundToInt(span / 2.6f));
        float colW = span / cols;
        float floorH = 2.86f;
        int floors = Mathf.Max(1, Mathf.FloorToInt((d.h - 5.0f) / floorH));

        // 一层以上腰线，压住整面素墙的空白感。
        b.Box(trim, new Vector3(xMid, 4.34f, zFace + nz * 0.06f), new Vector3(span + 0.55f, 0.22f, 0.14f));
        for (int f = 0; f < floors; f++)
        {
            float yBase = 4.25f + f * floorH;
            float yc = yBase + 1.32f;
            for (int c = 0; c < cols; c++)
            {
                float x = xMin + colW * (c + 0.5f);
                b.Box(frame, new Vector3(x, yc, zFace + nz * 0.055f), new Vector3(1.42f, 1.46f, 0.10f));
                double r = rng.NextDouble();
                Material gm = r < 0.16 ? Mat("M0Art_GlassLitWarm") : (r < 0.24 ? Mat("M0Art_GlassLitCool") : Mat("M0Art_GlassDark"));
                b.Box(gm, new Vector3(x, yc, zFace + nz * 0.105f), new Vector3(1.24f, 1.28f, 0.045f));
                b.Box(frame, new Vector3(x, yc, zFace + nz * 0.13f), new Vector3(0.055f, 1.26f, 0.035f));
                b.Box(trim, new Vector3(x, yc - 0.78f, zFace + nz * 0.13f), new Vector3(1.54f, 0.08f, 0.16f));
                if (f > 0 && rng.NextDouble() < 0.30)
                {
                    float ax = x + (rng.NextDouble() < 0.5 ? 0.35f : -0.35f);
                    b.Box(frame, new Vector3(ax, yBase + 0.22f, zFace + nz * 0.24f), new Vector3(0.62f, 0.40f, 0.32f));
                    b.Box(trim, new Vector3(ax, yBase + 0.02f, zFace + nz * 0.20f), new Vector3(0.66f, 0.04f, 0.38f));
                }
            }
        }
        // 落水管与底部墙裙。
        for (int e = 0; e < 2; e++)
        {
            float px = e == 0 ? xMin + 0.18f : xMin + span - 0.18f;
            b.Cyl(Mat("M0Art_TrimMetal"), new Vector3(px, (d.h + 4.0f) * 0.5f, zFace + nz * 0.10f), 0.075f, d.h - 4.0f);
        }
        // 底层墙裙改为水泥压顶 + 一扇歇业卷闸（转角楼侧面常见状态），避免整块深色平板。
        b.Box(trim, new Vector3(xMid, 0.28f, zFace + nz * 0.05f), new Vector3(span + 0.2f, 0.56f, 0.10f));
        b.Box(trim, new Vector3(xMid, 3.78f, zFace + nz * 0.05f), new Vector3(span + 0.2f, 0.24f, 0.10f));
        float sx = xMin + span * 0.55f;
        b.Box(frame, new Vector3(sx, 1.85f, zFace + nz * 0.07f), new Vector3(4.60f, 2.90f, 0.10f));
        b.Box(Mat("M0Art_ShopShutter"), new Vector3(sx, 1.82f, zFace + nz * 0.125f), new Vector3(4.28f, 2.58f, 0.03f));
        b.Box(frame, new Vector3(xMin + span * 0.16f, 1.48f, zFace + nz * 0.08f), new Vector3(0.96f, 2.16f, 0.08f));
        b.Box(Mat("M0Art_Wood"), new Vector3(xMin + span * 0.16f, 1.48f, zFace + nz * 0.125f), new Vector3(0.78f, 1.98f, 0.03f));
        b.Box(Mat("M0Art_TrimMetal"), new Vector3(xMin + span - 0.9f, 1.72f, zFace + nz * 0.09f), new Vector3(0.62f, 0.85f, 0.10f));
        // 卷闸上方小侧招。
        b.Box(frame, new Vector3(xMin + span * 0.16f, 3.12f, zFace + nz * 0.075f), new Vector3(0.48f, 0.90f, 0.06f));
        b.Box(Mat("M0Art_SignVConv"), new Vector3(xMin + span * 0.16f, 3.12f, zFace + nz * 0.11f), new Vector3(0.40f, 0.80f, 0.03f));
    }

    private static Material ShopMaterial(int style)
    {
        if (style == 0) return Mat("M0Art_ShopTea");
        if (style == 1) return Mat("M0Art_ShopFood");
        if (style == 2) return Mat("M0Art_ShopConv");
        if (style == 3) return Mat("M0Art_ShopRepair");
        return Mat("M0Art_ShopShutter");
    }

    private static Material SignMaterial(int style)
    {
        if (style == 0) return Mat("M0Art_SignTea");
        if (style == 1) return Mat("M0Art_SignFood");
        if (style == 2) return Mat("M0Art_SignConv");
        return Mat("M0Art_SignService");
    }

    private static Material VerticalSignMaterial(int style)
    {
        if (style == 0) return Mat("M0Art_SignVTea");
        if (style == 1) return Mat("M0Art_SignVFood");
        if (style == 2) return Mat("M0Art_SignVConv");
        return Mat("M0Art_SignVService");
    }

    private static void BuildGlassTower(Batch b, BuildingDef d, float faceX, float width, float zMid, System.Random rng, int index)
    {
        float h = d.h;
        Material frame = Mat("M0Art_FrameDark");
        Material metal = Mat("M0Art_TrimMetal");
        Material trim = Mat("M0Art_TrimConcrete");
        // 底部 0~4.6m 商业裙房
        float podH = 4.6f;
        b.Box(Mat("M0Art_WallFacade"), new Vector3(faceX - d.side * 0.04f, podH * 0.5f, zMid), new Vector3(0.16f, podH, width - 0.3f));
        b.Box(trim, new Vector3(faceX - d.side * 0.45f, podH + 0.15f, zMid), new Vector3(0.90f, 0.22f, width + 0.15f)); // 雨棚挑檐
        int bays = Mathf.Max(3, Mathf.FloorToInt(width / 4.2f));
        float bw = width / bays;
        for (int i = 0; i < bays; i++)
        {
            float cz = d.z0 + bw * (i + 0.5f);
            int style = (i + index * 2) % 5;
            if (style == 4 && (i + index) % 2 == 0) style = 2; // 玻璃塔裙房少卷闸
            bool shutter = style == 4;
            Material glassMat = shutter ? Mat("M0Art_ShopShutter") : ShopMaterial(style);
            b.Box(glassMat, new Vector3(faceX - d.side * 0.15f, 1.85f, cz), new Vector3(0.08f, 2.9f, bw - 0.55f));
            b.Box(frame, new Vector3(faceX - d.side * 0.20f, 0.24f, cz), new Vector3(0.12f, 0.42f, bw - 0.42f));
            b.Box(frame, new Vector3(faceX - d.side * 0.20f, 3.42f, cz), new Vector3(0.12f, 0.28f, bw - 0.42f));
            b.Box(frame, new Vector3(faceX - d.side * 0.20f, 1.85f, cz), new Vector3(0.10f, 3.1f, 0.14f));
            if (i % 2 == 0 && !shutter)
            {
                // 橱窗海报/灯箱条（按业态选灯箱字）
                b.Box(Mat("M0Art_SignService"), new Vector3(faceX - d.side * 0.21f, 3.92f, cz), new Vector3(0.10f, 0.46f, bw - 1.3f));
                b.Quad(SignMaterial(style), new Vector3(faceX - d.side * 0.27f, 3.92f, cz), new Vector3(-d.side, 0f, 0f), bw - 1.36f, 0.42f);
            }
        }
        // 塔楼幕墙：按楼层、开间生成玻璃面板 + 竖梃 + 层间腰带
        float yStart = podH + 0.7f;
        float floorH = 3.25f;
        int floors = Mathf.Max(1, Mathf.FloorToInt((h - yStart - 0.8f) / floorH));
        int cols = Mathf.Max(3, Mathf.RoundToInt(width / 2.15f));
        float colW = width / cols;
        for (int f = 0; f < floors; f++)
        {
            float yBase = yStart + f * floorH;
            // 层间腰带
            b.Box(metal, new Vector3(faceX - d.side * 0.10f, yBase + 0.16f, zMid), new Vector3(0.16f, 0.32f, width - 0.1f));
            for (int c = 0; c < cols; c++)
            {
                float cz = d.z0 + colW * (c + 0.5f);
                double r = rng.NextDouble();
                Material gm = r < 0.13 ? Mat("M0Art_GlassLitWarm") : (r < 0.21 ? Mat("M0Art_GlassLitCool") : Mat("M0Art_GlassDark"));
                b.Box(gm, new Vector3(faceX - d.side * 0.14f, yBase + 1.62f, cz), new Vector3(0.07f, 2.45f, colW - 0.16f));
                // 竖梃
                if (c > 0)
                    b.Box(frame, new Vector3(faceX - d.side * 0.20f, yBase + 1.55f, d.z0 + colW * c), new Vector3(0.10f, floorH - 0.28f, 0.11f));
            }
        }
        // 建筑两侧转角竖向装饰条
        for (int e = 0; e < 2; e++)
        {
            float cz = e == 0 ? d.z0 + 0.35f : d.z1 - 0.35f;
            b.Box(trim, new Vector3(faceX - d.side * 0.22f, (h + podH) * 0.5f, cz), new Vector3(0.42f, h - podH, 0.42f));
        }
        // 裙房收口线
        b.Box(trim, new Vector3(faceX - d.side * 0.22f, podH - 0.1f, zMid), new Vector3(0.36f, 0.30f, width + 0.1f));
    }

    private static void BuildMasonryBuilding(Batch b, BuildingDef d, float faceX, float width, float zMid, System.Random rng, int index)
    {
        float h = d.h;
        Material frame = Mat("M0Art_FrameDark");
        Material trim = Mat("M0Art_TrimConcrete");
        Material metal = Mat("M0Art_TrimMetal");
        float groundH = 4.05f;
        // 底部勒脚
        b.Box(trim, new Vector3(faceX - d.side * 0.08f, 0.22f, zMid), new Vector3(0.18f, 0.44f, width));

        // -------- 底商 --------
        int bays = Mathf.Max(2, Mathf.RoundToInt(width / 4.6f));
        float bw = width / bays;
        for (int i = 0; i < bays; i++)
        {
            float cz = d.z0 + bw * (i + 0.5f);
            int[] shopCycle = { 0, 1, 2, 0, 3, 4 }; // 奶茶/餐饮/便利店为主，修车铺与卷闸各 1/6
            int style = shopCycle[(index * 2 + i) % shopCycle.Length];
            bool shut = style == 4;
            Material shopMat = ShopMaterial(style);
            // 橱窗/卷闸门
            b.Box(shopMat, new Vector3(faceX - d.side * 0.06f, 1.72f, cz), new Vector3(0.08f, 2.35f, bw - 0.95f));
            // 门框竖梃 / 门扇
            b.Box(frame, new Vector3(faceX - d.side * 0.10f, 1.72f, cz - bw * 0.5f + 0.36f), new Vector3(0.14f, 2.60f, 0.16f));
            b.Box(frame, new Vector3(faceX - d.side * 0.10f, 1.72f, cz + bw * 0.5f - 0.36f), new Vector3(0.14f, 2.60f, 0.16f));
            b.Box(frame, new Vector3(faceX - d.side * 0.10f, 2.86f, cz), new Vector3(0.14f, 0.18f, bw - 0.55f));
            b.Box(frame, new Vector3(faceX - d.side * 0.10f, 0.56f, cz), new Vector3(0.14f, 0.14f, bw - 0.55f));
            if (i % 2 == 1)
                b.Box(frame, new Vector3(faceX - d.side * 0.09f, 1.72f, cz + bw * 0.12f), new Vector3(0.09f, 2.44f, 0.10f));
            // 雨棚（卷闸歇业档口收起雨棚）
            if (!shut)
            {
                Material awn = style == 0 ? Mat("M0Art_FabricGreen") : (style == 1 ? Mat("M0Art_FabricRed") : ((index + i) % 2 == 0 ? Mat("M0Art_FabricGreen") : Mat("M0Art_FabricRed")));
                b.Box(awn, new Vector3(faceX - d.side * 0.38f, 3.03f, cz), new Vector3(0.78f, 0.065f, bw - 0.42f), Quaternion.Euler(0f, 0f, d.side * 12f));
            }
            // 店招底板 + 灯箱字
            b.Box(frame, new Vector3(faceX - d.side * 0.12f, 3.52f, cz), new Vector3(0.14f, 0.80f, bw - 0.54f));
            if (!shut)
            {
                Material signMat = SignMaterial(style);
                b.Quad(signMat, new Vector3(faceX - d.side * 0.20f, 3.52f, cz), new Vector3(-d.side, 0f, 0f), bw - 0.66f, 0.70f);
            }
            // 每两间加竖向侧招（竖排文字贴图 + 金属挑架）
            if (i % 2 == 0 && !shut)
            {
                float sz = cz - bw * 0.5f + 0.28f;
                float sx0 = faceX - d.side * 0.42f;
                // 双面独立 Quad（正读文字、两面朝向正确），外挑厚度由暗色边框盒提供
                b.Box(frame, new Vector3(sx0, 5.4f, sz), new Vector3(0.58f, 2.0f, 0.080f));
                Material vSign = VerticalSignMaterial(style);
                b.Quad(vSign, new Vector3(sx0, 5.4f, sz - 0.044f), new Vector3(0f, 0f, -1f), 0.52f, 1.90f);
                b.Quad(vSign, new Vector3(sx0, 5.4f, sz + 0.044f), new Vector3(0f, 0f, 1f), 0.52f, 1.90f);
                for (int bk = 0; bk < 2; bk++)
                    b.Box(metal, new Vector3(faceX - d.side * 0.20f, 4.86f + bk * 1.08f, sz), new Vector3(0.26f, 0.04f, 0.04f));
            }
        }

        // -------- 上部立面：窗格 + 阳台 + 空调 + 管线 --------
        float floorH = 2.86f;
        int floors = Mathf.Max(1, Mathf.FloorToInt((h - 4.6f) / floorH));
        int cols = Mathf.Max(2, Mathf.FloorToInt((width - 1.2f) / 2.55f));
        float colW = width / cols;
        bool brick = d.type == 0;
        for (int f = 0; f < floors; f++)
        {
            float yBase = 4.25f + f * floorH;
            int balconyCol = brick ? (index % 2 == 0 ? 1 : cols - 2) : -1;
            for (int c = 0; c < cols; c++)
            {
                float cz = d.z0 + colW * (c + 0.5f);
                if (c == balconyCol && f == 1 && floors > 2)
                {
                    // 保留第一层阳台位置，窗留到阳台门
                }
                bool hasBalcony = c == balconyCol && f >= 1 && (f % 2 == 1 || floors <= 3);
                if (hasBalcony)
                {
                    BuildBalcony(b, d, faceX, cz, yBase, colW, rng, f, index);
                    // 阳台门（亮/暗玻璃）
                    Material doorGlass = rng.NextDouble() < 0.35 ? Mat("M0Art_GlassLitWarm") : Mat("M0Art_GlassDark");
                    b.Box(doorGlass, new Vector3(faceX - d.side * 0.085f, yBase + 1.22f, cz), new Vector3(0.05f, 2.05f, 1.05f));
                    b.Box(frame, new Vector3(faceX - d.side * 0.06f, yBase + 1.22f, cz - 0.58f), new Vector3(0.10f, 2.15f, 0.10f));
                    b.Box(frame, new Vector3(faceX - d.side * 0.06f, yBase + 1.22f, cz + 0.58f), new Vector3(0.10f, 2.15f, 0.10f));
                    continue;
                }
                // 普通窗：外框 + 玻璃 + 窗台 + 上沿
                b.Box(frame, new Vector3(faceX - d.side * 0.055f, yBase + 1.32f, cz), new Vector3(0.10f, 1.50f, 1.58f));
                double r = rng.NextDouble();
                Material gm = r < 0.15 ? Mat("M0Art_GlassLitWarm") : (r < 0.23 ? Mat("M0Art_GlassLitCool") : Mat("M0Art_GlassDark"));
                b.Box(gm, new Vector3(faceX - d.side * 0.105f, yBase + 1.32f, cz), new Vector3(0.045f, 1.34f, 1.42f));
                // 中梃
                b.Box(frame, new Vector3(faceX - d.side * 0.13f, yBase + 1.32f, cz), new Vector3(0.035f, 1.32f, 0.055f));
                b.Box(trim, new Vector3(faceX - d.side * 0.15f, yBase + 0.54f, cz), new Vector3(0.16f, 0.08f, 1.68f));
                b.Box(trim, new Vector3(faceX - d.side * 0.12f, yBase + 2.10f, cz), new Vector3(0.12f, 0.08f, 1.68f));

                // 空调外机（约 22% 窗下）
                if (rng.NextDouble() < 0.22 && f > 0)
                {
                    float az = cz + (rng.NextDouble() < 0.5 ? 0.48f : -0.48f);
                    float ay = yBase + 0.15f;
                    b.Box(Mat("M0Art_TrimMetal"), new Vector3(faceX - d.side * 0.27f, ay, az), new Vector3(0.34f, 0.40f, 0.62f));
                    b.Box(frame, new Vector3(faceX - d.side * 0.44f, ay, az), new Vector3(0.03f, 0.30f, 0.50f));
                    b.Box(frame, new Vector3(faceX - d.side * 0.20f, ay - 0.24f, az), new Vector3(0.18f, 0.04f, 0.56f));
                }
            }
        }

        // 竖向雨水管
        for (int e = 0; e < 2; e++)
        {
            float pz = e == 0 ? d.z0 + 0.48f : d.z1 - 0.48f;
            b.Cyl(Mat("M0Art_TrimMetal"), new Vector3(faceX - d.side * 0.09f, (h + groundH) * 0.5f, pz), 0.09f, h - groundH);
            b.Box(frame, new Vector3(faceX - d.side * 0.09f, 0.42f, pz), new Vector3(0.16f, 0.26f, 0.22f));
        }
        // 外挑层间腰线
        if (brick || index % 2 == 0)
        {
            b.Box(trim, new Vector3(faceX - d.side * 0.10f, groundH + 0.22f, zMid), new Vector3(0.22f, 0.26f, width + 0.05f));
        }
    }

    private static void BuildBalcony(Batch b, BuildingDef d, float faceX, float cz, float yBase, float colW, System.Random rng, int floor, int index)
    {
        Material trim = Mat("M0Art_TrimConcrete");
        Material metal = Mat("M0Art_TrimMetal");
        float widthB = Mathf.Min(colW - 0.35f, 2.25f);
        float depthB = 0.78f;
        float bx = faceX - d.side * (depthB * 0.5f + 0.02f);
        // 底板 + 前缘厚度
        b.Box(trim, new Vector3(bx, yBase + 0.08f, cz), new Vector3(depthB, 0.14f, widthB));
        b.Box(trim, new Vector3(bx - d.side * 0.02f, yBase + 0.19f, cz), new Vector3(0.10f, 0.14f, widthB));
        // 正面栏杆：上扶手 + 下横杆 + 竖杆
        float railX = faceX - d.side * (depthB + 0.03f);
        b.Box(metal, new Vector3(railX, yBase + 1.04f, cz), new Vector3(0.055f, 0.055f, widthB));
        b.Box(metal, new Vector3(railX, yBase + 0.42f, cz), new Vector3(0.04f, 0.04f, widthB));
        int bars = Mathf.Max(3, Mathf.RoundToInt(widthB / 0.36f));
        for (int i = 0; i <= bars; i++)
        {
            float bz = cz - widthB * 0.5f + widthB * i / bars;
            b.Box(metal, new Vector3(railX, yBase + 0.66f, bz), new Vector3(0.035f, 0.66f, 0.035f));
        }
        // 侧栏杆
        for (int e = 0; e < 2; e++)
        {
            float sideZ = cz + (e == 0 ? -1f : 1f) * widthB * 0.5f;
            b.Box(metal, new Vector3(faceX - d.side * depthB * 0.5f, yBase + 1.04f, sideZ), new Vector3(depthB, 0.055f, 0.045f));
            b.Box(metal, new Vector3(faceX - d.side * depthB * 0.5f, yBase + 0.66f, sideZ), new Vector3(0.035f, 0.66f, 0.035f));
        }
        // 生活感：晾衣杆 + 衣物 + 盆栽（约 65%）
        if (rng.NextDouble() < 0.65)
        {
            Material clothA = (index + floor) % 3 == 0 ? Mat("M0Art_FabricRed") : Mat("M0Art_FabricGreen");
            Material clothB = (index + floor) % 3 == 1 ? Mat("M0Art_Cloth_LightBlue") : Mat("M0Art_Cloth_White");
            float cz2 = cz - widthB * 0.16f;
            b.Cyl(metal, new Vector3(bx, yBase + 1.62f, cz2), 0.035f, widthB * 0.86f, Quaternion.Euler(90f, 0f, 0f));
            b.Box(clothA, new Vector3(bx - d.side * 0.02f, yBase + 1.34f, cz2 - widthB * 0.17f), new Vector3(0.045f, 0.52f, 0.40f));
            b.Box(clothB, new Vector3(bx - d.side * 0.02f, yBase + 1.32f, cz2 + widthB * 0.13f), new Vector3(0.045f, 0.54f, 0.35f));
            b.Box(Mat("M0Art_Cloth_Navy"), new Vector3(bx - d.side * 0.02f, yBase + 1.38f, cz2 + widthB * 0.30f), new Vector3(0.04f, 0.40f, 0.26f));
        }
        if (rng.NextDouble() < 0.7)
        {
            float pz = cz + widthB * 0.32f;
            b.Cyl(Mat("M0Art_TrimConcrete"), new Vector3(bx, yBase + 0.38f, pz), 0.34f, 0.42f);
            b.Sphere(Mat("M0Art_Foliage"), new Vector3(bx, yBase + 0.74f, pz), new Vector3(0.52f, 0.50f, 0.52f));
        }
    }

    private static void BuildSkyline(Batch b, System.Random rng)
    {
        Material sky = Mat("M0Art_Skyline");
        Material dark = Mat("M0Art_FrameDark");
        // 远端（路口尽头/街道两侧背后）的高层剪影
        float[,] towers =
        {
            { -32f, 215f, 14f, 72f, 16f }, { -14f, 232f, 16f, 88f, 18f }, { 6f, 224f, 13f, 64f, 15f },
            { 25f, 236f, 17f, 92f, 18f }, { 44f, 218f, 14f, 70f, 16f }, { -50f, 228f, 18f, 78f, 20f },
            { -24f, 34f, 14f, 56f, 22f }, { -27f, 70f, 16f, 66f, 24f }, { -25f, 122f, 15f, 60f, 22f },
            { -29f, 160f, 16f, 72f, 24f }, { 27f, 40f, 14f, 50f, 22f }, { 30f, 86f, 16f, 62f, 24f },
            { 26f, 134f, 14f, 54f, 22f }, { 30f, 178f, 16f, 68f, 24f },
        };
        for (int i = 0; i < towers.GetLength(0); i++)
        {
            float x = towers[i, 0], z = towers[i, 1], w = towers[i, 2], h = towers[i, 3], d = towers[i, 4];
            b.Box(sky, new Vector3(x, h * 0.5f, z), new Vector3(w, h, d));
            // 顶部收分/设备层
            b.Box(dark, new Vector3(x, h + 1.2f, z), new Vector3(w * 0.55f, 2.4f, d * 0.55f));
            if (i % 3 == 0) b.Cyl(dark, new Vector3(x, h + 5.0f, z), 0.22f, 5.6f);
            // 楼身竖向灯带（极简，不抢主街）
            if (i % 4 == 0)
                b.Box(Mat("M0Art_GlassLitCool"), new Vector3(x, h * 0.55f, z - d * 0.5f - 0.05f), new Vector3(0.5f, h * 0.55f, 0.08f));
        }
        // 街道两端收口建筑：用真实立面构件（腰带/竖向分格/玻璃窗/屋顶设备）替代整面噪点贴图
        BuildEndCap(b, -19f, 206f, 22f, 44f, 14f, rng, 0);
        BuildEndCap(b, 19f, 208f, 22f, 52f, 14f, rng, 1);
        // 街道起点收口建筑后撤到 z=-22 以外，避免镜头后方/近景背景出现贴脸高楼
        BuildEndCap(b, -26f, -25f, 24f, 40f, 14f, rng, 2);
        BuildEndCap(b, 26f, -27f, 24f, 48f, 14f, rng, 3);
    }

    private static void BuildEndCap(Batch b, float x, float z, float w, float h, float depth, System.Random rng, int seed)
    {
        float face = z - depth * 0.5f;   // 朝向来路（-Z）的立面
        b.Box(Mat("M0Art_WallConcrete"), new Vector3(x, h * 0.5f, z), new Vector3(w, h, depth));
        // 屋顶女儿墙 + 设备层 + 天线
        b.Box(Mat("M0Art_TrimConcrete"), new Vector3(x, h + 0.35f, z), new Vector3(w + 0.4f, 0.7f, depth + 0.4f));
        b.Box(Mat("M0Art_WallConcrete"), new Vector3(x - w * 0.18f, h + 1.5f, z + 1.5f), new Vector3(w * 0.34f, 2.4f, depth * 0.42f));
        b.Cyl(Mat("M0Art_FrameDark"), new Vector3(x + w * 0.22f, h + 3.2f, z), 0.10f, 4.4f);
        // 立面：层间腰带 + 竖向分格 + 玻璃窗，形成有深度的楼身
        float y0 = 4.2f;
        int floors = Mathf.Max(2, Mathf.FloorToInt((h - y0 - 1.2f) / 3.15f));
        float fh = (h - y0 - 1.0f) / floors;
        int cols = Mathf.Max(3, Mathf.FloorToInt(w / 3.1f));
        float cw = w / cols;
        for (int f = 0; f <= floors; f++)
            b.Box(Mat("M0Art_TrimConcrete"), new Vector3(x, y0 + f * fh, face - 0.10f), new Vector3(w + 0.12f, 0.26f, 0.32f));
        for (int c = 0; c <= cols; c++)
        {
            float cx = x - w * 0.5f + c * cw;
            b.Box(Mat("M0Art_WallConcrete"), new Vector3(cx, (h + 3.4f) * 0.5f, face - 0.06f), new Vector3(0.42f, h - 3.4f, 0.26f));
        }
        for (int f = 0; f < floors; f++)
        {
            float wy = y0 + f * fh + fh * 0.55f;
            for (int c = 0; c < cols; c++)
            {
                float cx = x - w * 0.5f + (c + 0.5f) * cw;
                double r = rng.NextDouble();
                Material gm = r < 0.10 ? Mat("M0Art_GlassLitWarm") : (r < 0.17 ? Mat("M0Art_GlassLitCool") : Mat("M0Art_GlassDark"));
                b.Box(gm, new Vector3(cx, wy, face - 0.16f), new Vector3(cw * 0.68f, fh * 0.52f, 0.08f));
                // 窗框竖梃与窗台
                b.Box(Mat("M0Art_FrameDark"), new Vector3(cx, wy, face - 0.20f), new Vector3(0.06f, fh * 0.56f, 0.04f));
                b.Box(Mat("M0Art_TrimConcrete"), new Vector3(cx, wy - fh * 0.29f, face - 0.20f), new Vector3(cw * 0.76f, 0.07f, 0.12f));
            }
        }
        // 底层基座深色墙裙 + 少量亮窗
        b.Box(Mat("M0Art_WallConcrete"), new Vector3(x, y0 * 0.5f, face - 0.04f), new Vector3(w, y0, 0.10f));
        for (int c = 0; c < cols; c++)
        {
            float cx = x - w * 0.5f + (c + 0.5f) * cw;
            Material gm = ((c + seed) % 3 == 0) ? Mat("M0Art_GlassLitWarm") : Mat("M0Art_GlassDark");
            b.Box(gm, new Vector3(cx, 1.9f, face - 0.10f), new Vector3(cw * 0.62f, 2.4f, 0.08f));
        }
    }

    // -----------------------------------------------------------------------
    // 街道家具
    // -----------------------------------------------------------------------
    private static void BuildStreetProps(Batch b, System.Random rng)
    {
        // 行道树（避开路口、公交站、换电柜）
        float[] rightTrees = { 12f, 31f, 46f, 65f, 78f, 116f, 137f, 158f, 178f };
        float[] leftTrees = { 18f, 36f, 58f, 78f, 118f, 140f, 162f, 182f };
        for (int i = 0; i < rightTrees.Length; i++) BuildTree(b, 7.55f, rightTrees[i], rng, i);
        for (int i = 0; i < leftTrees.Length; i++) BuildTree(b, -7.55f, leftTrees[i], rng, i + 31);

        // 花坛/绿篱（左侧建筑前间隔分布）
        for (int i = 0; i < 5; i++)
        {
            float z = 28f + i * 34f;
            if (z > 84f && z < 114f) continue;
            float x = (i % 2 == 0) ? 7.95f : -7.95f;
            b.Box(Mat("M0Art_TrimConcrete"), new Vector3(x, GroundY + 0.18f, z), new Vector3(0.58f, 0.36f, 3.4f));
            b.Box(Mat("M0Art_Foliage"), new Vector3(x, GroundY + 0.48f, z), new Vector3(0.48f, 0.30f, 3.2f));
        }

        BuildBusStop(b, 7.1f, 54f);
        BuildChargingHub(b, 7.92f, 37.4f);
        BuildSharedBikes(b, -7.62f, 24f, 4);
        BuildParkedScooters(b, 7.58f, 15.2f, 6);
        BuildUtilityPoles(b, rng);

        // 垃圾桶
        float[] binZ = { 27f, 70f, 118f, 160f };
        for (int i = 0; i < binZ.Length; i++)
        {
            float x = i % 2 == 0 ? 7.82f : -7.82f;
            b.Box(Mat("M0Art_FabricGreen"), new Vector3(x, GroundY + 0.46f, binZ[i]), new Vector3(0.52f, 0.92f, 0.62f));
            b.Box(Mat("M0Art_FrameDark"), new Vector3(x, GroundY + 0.96f, binZ[i]), new Vector3(0.58f, 0.08f, 0.68f));
            b.Box(Mat("M0Art_TrimMetal"), new Vector3(x - Mathf.Sign(x) * 0.27f, GroundY + 0.74f, binZ[i]), new Vector3(0.025f, 0.18f, 0.34f));
        }

        // 路口防撞柱（四角）
        float[] bollardX = { -5.15f, -4.55f, 4.55f, 5.15f };
        float[] bollardZ = { 92.2f, 107.8f };
        for (int zi = 0; zi < 2; zi++)
        {
            for (int xi = 0; xi < bollardX.Length; xi++)
            {
                float x = bollardX[xi], z = bollardZ[zi];
                b.Cyl(Mat("M0Art_TrimMetal"), new Vector3(x, GroundY + 0.36f, z), 0.16f, 0.72f);
                b.Cyl(Mat("M0Art_ReflectYellow"), new Vector3(x, GroundY + 0.58f, z), 0.17f, 0.12f);
                b.Cyl(Mat("M0Art_FrameDark"), new Vector3(x, GroundY + 0.035f, z), 0.28f, 0.07f);
            }
        }

        // 路口四角行人信号灯 + 两组机动车信号灯
        BuildTrafficSignals(b);

        // 街道名牌/路名牌（无品牌）
        b.Cyl(Mat("M0Art_TrimMetal"), new Vector3(5.65f, GroundY + 1.05f, 109.5f), 0.09f, 2.1f);
        b.Box(Mat("M0Art_HoardingBlue"), new Vector3(5.65f, GroundY + 2.12f, 109.5f), new Vector3(1.4f, 0.42f, 0.07f));
        b.Box(Mat("M0Art_HoardingWhite"), new Vector3(5.65f, GroundY + 2.12f, 109.54f), new Vector3(1.15f, 0.07f, 0.02f));
    }

    private static void BuildTree(Batch b, float x, float z, System.Random rng, int seed)
    {
        float baseY = GroundY;
        // 树池
        b.Box(Mat("M0Art_TrimConcrete"), new Vector3(x, baseY + 0.035f, z), new Vector3(1.10f, 0.07f, 1.10f));
        b.Box(Mat("M0Art_Wood"), new Vector3(x, baseY + 0.075f, z), new Vector3(0.86f, 0.02f, 0.86f));
        // 树干
        float trunkH = 2.75f + (seed % 3) * 0.25f;
        b.Cyl(Mat("M0Art_Wood"), new Vector3(x, baseY + trunkH * 0.5f, z), 0.17f, trunkH);
        // 分叉枝干
        for (int i = 0; i < 3; i++)
        {
            float ang = (i * 120f + seed * 37f) * Mathf.Deg2Rad;
            float dx = Mathf.Cos(ang) * 0.42f, dz = Mathf.Sin(ang) * 0.42f;
            Vector3 p0 = new Vector3(x, baseY + trunkH - 0.25f, z);
            Vector3 p1 = new Vector3(x + dx, baseY + trunkH + 0.85f, z + dz);
            b.Cyl(Mat("M0Art_Wood"), (p0 + p1) * 0.5f, 0.085f, Vector3.Distance(p0, p1),
                Quaternion.FromToRotation(Vector3.up, (p1 - p0).normalized));
        }
        // 树池金属篦子（4 根横条）
        for (int g = -1; g <= 1; g++)
            b.Box(Mat("M0Art_FrameDark"), new Vector3(x, baseY + 0.092f, z + g * 0.24f), new Vector3(0.84f, 0.018f, 0.055f));
        // 树冠：9 团大小/冷暖错落的枝叶团块，打破「叠球」轮廓
        float cy = baseY + trunkH + 1.05f;
        float var = 0.86f + (seed % 5) * 0.055f;
        Vector3[] offsets =
        {
            new Vector3(0.02f, 0.28f, -0.05f), new Vector3(0.64f, -0.02f, 0.34f), new Vector3(-0.58f, 0.08f, 0.42f),
            new Vector3(0.18f, 0.52f, -0.48f), new Vector3(-0.34f, -0.42f, -0.34f), new Vector3(0.72f, -0.38f, -0.22f),
            new Vector3(-0.78f, -0.20f, -0.08f), new Vector3(-0.08f, -0.56f, 0.52f), new Vector3(0.36f, 0.12f, 0.68f),
        };
        float[] sizes = { 1.55f, 1.32f, 1.38f, 1.18f, 1.22f, 1.05f, 1.12f, 1.08f, 1.00f };
        for (int i = 0; i < offsets.Length; i++)
        {
            Vector3 p = new Vector3(x + offsets[i].x * var, cy + offsets[i].y * var, z + offsets[i].z * var);
            float dm = sizes[i] * var;
            Material leaf = (i == 0 || i == 3 || i == 6) ? Mat("M0Art_FoliageLight") : Mat("M0Art_Foliage");
            b.Sphere(leaf, p, new Vector3(dm * 1.06f, dm * 0.78f, dm * 1.02f));
            // 第二层小絮团增加轮廓起伏
            if (i < 4)
                b.Sphere(Mat("M0Art_Foliage"), p + new Vector3(0.16f * (i % 2 == 0 ? 1f : -1f), dm * 0.30f, -0.12f),
                    new Vector3(dm * 0.56f, dm * 0.48f, dm * 0.58f));
        }
    }

    private static void BuildBusStop(Batch b, float x, float zCenter)
    {
        Material frame = Mat("M0Art_FrameDark");
        Material metal = Mat("M0Art_TrimMetal");
        float len = 7.2f;
        float y0 = GroundY;
        // 顶棚 + 檐口
        b.Box(metal, new Vector3(x, y0 + 2.72f, zCenter), new Vector3(1.95f, 0.11f, len));
        b.Box(frame, new Vector3(x, y0 + 2.80f, zCenter), new Vector3(2.05f, 0.06f, len + 0.15f));
        b.Box(Mat("M0Art_HoardingBlue"), new Vector3(x - 0.98f, y0 + 2.62f, zCenter), new Vector3(0.05f, 0.22f, len));
        // 立柱
        for (int i = 0; i < 3; i++)
        {
            float pz = zCenter - len * 0.5f + 0.35f + i * (len - 0.7f) * 0.5f;
            b.Cyl(frame, new Vector3(x - 0.82f, y0 + 1.32f, pz), 0.10f, 2.64f);
            b.Cyl(frame, new Vector3(x + 0.82f, y0 + 1.32f, pz), 0.10f, 2.64f);
        }
        // 背板玻璃 + 边框
        for (int i = 0; i < 2; i++)
        {
            float gz = zCenter - len * 0.5f + 1.0f + i * 3.1f;
            b.Box(Mat("M0Art_GlassDark"), new Vector3(x + 0.86f, y0 + 1.52f, gz + 0.85f), new Vector3(0.045f, 1.78f, 2.35f));
            b.Box(frame, new Vector3(x + 0.86f, y0 + 2.46f, gz + 0.85f), new Vector3(0.07f, 0.08f, 2.42f));
            b.Box(frame, new Vector3(x + 0.86f, y0 + 0.58f, gz + 0.85f), new Vector3(0.07f, 0.08f, 2.42f));
        }
        // 广告灯箱（朝街）
        b.Box(frame, new Vector3(x + 0.78f, y0 + 1.50f, zCenter - len * 0.5f + 1.25f), new Vector3(0.10f, 1.95f, 1.15f));
        b.Box(Mat("M0Art_ShopLitCool"), new Vector3(x + 0.71f, y0 + 1.50f, zCenter - len * 0.5f + 1.25f), new Vector3(0.03f, 1.75f, 0.95f));
        b.Box(Mat("M0Art_SignTea"), new Vector3(x + 0.69f, y0 + 1.95f, zCenter - len * 0.5f + 1.25f), new Vector3(0.02f, 0.34f, 0.85f));
        // 顶棚灯带
        for (int i = 0; i < 3; i++)
        {
            float lz = zCenter - 2.1f + i * 2.1f;
            b.Box(Mat("M0Art_ShopLitWarm"), new Vector3(x, y0 + 2.64f, lz), new Vector3(0.32f, 0.035f, 0.95f));
        }
        // 长凳
        for (int i = 0; i < 4; i++)
            b.Box(Mat("M0Art_Wood"), new Vector3(x + 0.46f, y0 + 0.46f, zCenter + 0.45f - i * 0.19f), new Vector3(0.11f, 0.045f, 3.30f));
        for (int i = 0; i < 3; i++)
        {
            float lz = zCenter - 1.25f + i * 1.25f;
            b.Box(frame, new Vector3(x + 0.46f, y0 + 0.23f, lz), new Vector3(0.55f, 0.46f, 0.08f));
        }
        // 站牌杆
        b.Cyl(metal, new Vector3(x - 0.95f, y0 + 1.45f, zCenter + len * 0.5f + 0.45f), 0.09f, 2.9f);
        b.Box(Mat("M0Art_HoardingBlue"), new Vector3(x - 0.95f, y0 + 2.55f, zCenter + len * 0.5f + 0.45f), new Vector3(0.78f, 0.48f, 0.07f));
        b.Box(Mat("M0Art_HoardingWhite"), new Vector3(x - 0.95f, y0 + 2.55f, zCenter + len * 0.5f + 0.49f), new Vector3(0.60f, 0.09f, 0.02f));
        b.Box(Mat("M0Art_HoardingWhite"), new Vector3(x - 0.95f, y0 + 2.42f, zCenter + len * 0.5f + 0.49f), new Vector3(0.44f, 0.06f, 0.02f));
    }

    private static void BuildChargingHub(Batch b, float x, float zCenter)
    {
        Material frame = Mat("M0Art_FrameDark");
        Material metal = Mat("M0Art_TrimMetal");
        float y0 = GroundY;
        // 顶棚
        b.Box(metal, new Vector3(x - 0.05f, y0 + 2.18f, zCenter), new Vector3(0.95f, 0.09f, 3.0f));
        b.Box(Mat("M0Art_HoardingBlue"), new Vector3(x - 0.50f, y0 + 2.08f, zCenter), new Vector3(0.05f, 0.20f, 3.0f));
        b.Box(Mat("M0Art_ShopLitCool"), new Vector3(x - 0.10f, y0 + 2.105f, zCenter), new Vector3(0.14f, 0.025f, 2.2f));
        for (int i = 0; i < 3; i++)
        {
            float cz = zCenter - 0.98f + i * 0.98f;
            // 换电柜柜体
            b.Box(frame, new Vector3(x, y0 + 0.93f, cz), new Vector3(0.52f, 1.86f, 0.86f));
            b.Box(metal, new Vector3(x - 0.275f, y0 + 0.93f, cz), new Vector3(0.04f, 1.68f, 0.72f));
            // 6 个电池仓门缝
            for (int row = 0; row < 3; row++)
            {
                float ry = y0 + 0.45f + row * 0.52f;
                b.Box(frame, new Vector3(x - 0.30f, ry, cz - 0.18f), new Vector3(0.025f, 0.40f, 0.28f));
                b.Box(frame, new Vector3(x - 0.30f, ry, cz + 0.18f), new Vector3(0.025f, 0.40f, 0.28f));
                b.Box((i + row) % 3 == 0 ? Mat("M0Art_SignalGreen") : Mat("M0Art_ShopLitCool"),
                    new Vector3(x - 0.312f, ry + 0.13f, cz + 0.27f), new Vector3(0.012f, 0.045f, 0.08f));
            }
        }
        // 侧面操作屏
        b.Box(frame, new Vector3(x - 0.30f, y0 + 1.55f, zCenter + 1.40f), new Vector3(0.07f, 0.48f, 0.46f));
        b.Box(Mat("M0Art_ShopLitCool"), new Vector3(x - 0.34f, y0 + 1.55f, zCenter + 1.40f), new Vector3(0.02f, 0.34f, 0.32f));
        // 充电插头/线缆盒
        b.Box(frame, new Vector3(x + 0.28f, y0 + 0.7f, zCenter), new Vector3(0.16f, 0.30f, 2.7f));
    }

    private static void BuildSharedBikes(Batch b, float x, float zStart, int count)
    {
        Material frame = Mat("M0Art_FrameDark");
        Material metal = Mat("M0Art_TrimMetal");
        Material paintA = Mat("M0Art_Paint_White");
        Material paintB = Mat("M0Art_Cloth_Yellow");
        float y0 = GroundY;
        for (int i = 0; i < count; i++)
        {
            float z = zStart + i * 0.72f;
            float yaw = 82f + (i % 2) * 5f;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 basePos = new Vector3(x, y0, z);
            Vector3 local = new Vector3(0f, 0f, 0f);
            // 车身方向沿世界 Z 略微斜放；轮子圆柱默认竖直，绕 Z 转 90° 后轴沿 X
            Quaternion wheelRot = rot * Quaternion.Euler(0f, 0f, 90f);
            Vector3 w1 = basePos + rot * new Vector3(0f, 0.32f, 0.54f);
            Vector3 w2 = basePos + rot * new Vector3(0f, 0.32f, -0.54f);
            b.Cyl(frame, w1, 0.64f, 0.055f, wheelRot);
            b.Cyl(frame, w2, 0.64f, 0.055f, wheelRot);
            b.Cyl(metal, w1, 0.20f, 0.065f, wheelRot);
            b.Cyl(metal, w2, 0.20f, 0.065f, wheelRot);
            // 车架：下管、立管、上管、前叉、后叉
            Vector3 pRear = basePos + rot * new Vector3(0f, 0.34f, -0.52f);
            Vector3 pCrank = basePos + rot * new Vector3(0f, 0.34f, -0.05f);
            Vector3 pSeat = basePos + rot * new Vector3(0f, 0.82f, -0.20f);
            Vector3 pHead = basePos + rot * new Vector3(0f, 0.86f, 0.42f);
            Vector3 pFront = basePos + rot * new Vector3(0f, 0.34f, 0.54f);
            Tube(b, Mat("M0Art_Cloth_Yellow"), pCrank, pSeat, 0.045f);
            Tube(b, paintA, pCrank, pHead, 0.055f);
            Tube(b, paintA, pSeat, pHead, 0.045f);
            Tube(b, metal, pHead, pFront, 0.04f);
            Tube(b, frame, pSeat, pRear, 0.035f);
            Tube(b, frame, pCrank, pRear, 0.035f);
            // 车把、车座、车筐
            Vector3 pBar = basePos + rot * new Vector3(0f, 1.00f, 0.40f);
            b.Cyl(frame, pBar, 0.035f, 0.56f, rot * Quaternion.Euler(0f, 0f, 90f));
            b.Box(frame, (pSeat + pHead) * 0.5f + Vector3.up * 0.15f, new Vector3(0.06f, 0.13f, 0.36f), rot);
            Vector3 pBasket = basePos + rot * new Vector3(0f, 0.88f, 0.58f);
            b.Box(metal, pBasket, new Vector3(0.36f, 0.26f, 0.28f), rot);
            b.Box(frame, pBasket + Vector3.up * 0.12f, new Vector3(0.30f, 0.05f, 0.22f), rot);
            // 车位地面白线
            b.Box(Mat("M0Art_RoadPaint"), new Vector3(x - 0.42f, y0 + 0.006f, z), new Vector3(0.08f, 0.012f, 0.74f));
        }
    }

    private static void BuildParkedScooters(Batch b, float x, float zStart, int count)
    {
        Material dark = Mat("M0Art_FrameDark");
        Material metal = Mat("M0Art_TrimMetal");
        Material seat = Mat("M0Art_Cloth_Black");
        float y0 = GroundY;
        for (int i = 0; i < count; i++)
        {
            float z = zStart + i * 0.98f;
            float yaw = (i % 2 == 0 ? 68f : 112f) + (i % 3) * 4f - 6f;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 basePos = new Vector3(x, y0, z);
            Material paint = i % 3 == 0 ? Mat("M0Art_Paint_Red") : (i % 3 == 1 ? Mat("M0Art_Paint_Blue") : Mat("M0Art_Paint_Graphite"));
            Quaternion wheelRot = rot * Quaternion.Euler(0f, 0f, 90f);
            // 轮子：沿车体纵向 ±0.58
            b.Cyl(dark, basePos + rot * new Vector3(0f, 0.28f, 0.56f), 0.56f, 0.085f, wheelRot);
            b.Cyl(dark, basePos + rot * new Vector3(0f, 0.28f, -0.56f), 0.56f, 0.085f, wheelRot);
            b.Cyl(metal, basePos + rot * new Vector3(0f, 0.28f, 0.56f), 0.22f, 0.095f, wheelRot);
            b.Cyl(metal, basePos + rot * new Vector3(0f, 0.28f, -0.56f), 0.22f, 0.095f, wheelRot);
            // 车身/座垫/踏板
            b.Box(paint, basePos + rot * new Vector3(0f, 0.58f, -0.18f), new Vector3(0.34f, 0.30f, 0.92f), rot);
            b.Box(paint, basePos + rot * new Vector3(0f, 0.66f, 0.38f), new Vector3(0.32f, 0.56f, 0.12f), rot * Quaternion.Euler(-10f, 0f, 0f));
            b.Box(dark, basePos + rot * new Vector3(0f, 0.325f, 0.10f), new Vector3(0.29f, 0.05f, 0.48f), rot);
            b.Box(seat, basePos + rot * new Vector3(0f, 0.78f, -0.22f), new Vector3(0.33f, 0.11f, 0.68f), rot);
            // 车把/后视镜/尾箱
            b.Cyl(metal, basePos + rot * new Vector3(0f, 1.02f, 0.42f), 0.03f, 0.56f, rot * Quaternion.Euler(0f, 0f, 90f));
            b.Cyl(metal, basePos + rot * new Vector3(0f, 0.82f, 0.42f), 0.045f, 0.42f, rot * Quaternion.Euler(-12f, 0f, 0f));
            for (int sx = -1; sx <= 1; sx += 2)
            {
                Vector3 mp = basePos + rot * new Vector3(sx * 0.24f, 1.11f, 0.40f);
                b.Cyl(metal, mp, 0.014f, 0.24f, rot);
                b.Box(dark, mp + Vector3.up * 0.14f, new Vector3(0.10f, 0.065f, 0.025f), rot);
            }
            if (i % 2 == 0)
                b.Box(dark, basePos + rot * new Vector3(0f, 0.99f, -0.72f), new Vector3(0.40f, 0.36f, 0.36f), rot);
            else
                b.Box(metal, basePos + rot * new Vector3(0f, 0.88f, -0.62f), new Vector3(0.36f, 0.04f, 0.42f), rot);
            // 地面停车白线
            b.Box(Mat("M0Art_RoadPaint"), new Vector3(x, y0 + 0.006f, z - 0.46f), new Vector3(0.72f, 0.012f, 0.06f));
        }
    }

    private static void BuildUtilityPoles(Batch b, System.Random rng)
    {
        Material poleMat = Mat("M0Art_TrimConcrete");
        Material metal = Mat("M0Art_TrimMetal");
        Material wire = Mat("M0Art_FrameDark");
        float[] poleZ = { 15.5f, 43.5f, 74.0f, 120.5f, 150.5f, 180.5f };
        float y0 = GroundY;
        float x = 7.98f;
        for (int i = 0; i < poleZ.Length; i++)
        {
            float z = poleZ[i];
            b.Cyl(poleMat, new Vector3(x, y0 + 4.2f, z), 0.20f, 8.3f);
            // 横担（沿 X 方向）
            b.Box(metal, new Vector3(x - 0.28f, y0 + 7.45f, z), new Vector3(1.60f, 0.11f, 0.13f));
            b.Box(metal, new Vector3(x - 0.20f, y0 + 6.95f, z), new Vector3(1.15f, 0.10f, 0.12f));
            // 绝缘子
            for (int k = 0; k < 4; k++)
            {
                float ix = x - 1.0f + k * 0.48f;
                b.Cyl(Mat("M0Art_FrameDark"), new Vector3(ix, y0 + 7.62f, z), 0.075f, 0.22f);
            }
            // 变压器箱/接线箱
            if (i == 2 || i == 4)
            {
                b.Box(Mat("M0Art_TrimMetal"), new Vector3(x - 0.42f, y0 + 6.15f, z), new Vector3(0.62f, 0.82f, 0.48f));
                b.Cyl(Mat("M0Art_FrameDark"), new Vector3(x - 0.42f, y0 + 5.35f, z), 0.12f, 0.8f);
            }
            // 小号牌/反光条
            b.Box(Mat("M0Art_ReflectYellow"), new Vector3(x - 0.11f, y0 + 1.55f, z), new Vector3(0.025f, 0.34f, 0.22f));
            // 与下一根杆之间拉 4 条架空线（圆柱沿 Z 放倒）
            if (i < poleZ.Length - 1)
            {
                float zNext = poleZ[i + 1];
                float span = zNext - z;
                float midZ = (z + zNext) * 0.5f;
                for (int w = 0; w < 4; w++)
                {
                    float wx = x - 0.95f + w * 0.46f;
                    float wy = y0 + 7.72f - (w % 2) * 0.38f;
                    b.Cyl(wire, new Vector3(wx, wy, midZ), 0.024f, span, Quaternion.Euler(90f, 0f, 0f));
                }
                // 弱电线（更低，斜一点）
                b.Cyl(wire, new Vector3(x - 0.45f, y0 + 6.55f, midZ), 0.03f, span, Quaternion.Euler(90f, 0f, 0f));
                b.Cyl(wire, new Vector3(x - 0.16f, y0 + 6.32f, midZ), 0.03f, span, Quaternion.Euler(90f, 0f, 0f));
            }
        }
    }

    private static void BuildTrafficSignals(Batch b)
    {
        Material metal = Mat("M0Art_TrimMetal");
        Material frame = Mat("M0Art_FrameDark");
        Material red = Mat("M0Art_SignalRed");
        Material green = Mat("M0Art_SignalGreen");
        Material off = Mat("M0Art_FrameDark");
        float y0 = GroundY;
        // 近端（右侧，z=90.8）：悬臂式信号灯，面向来车（+Z 方向行驶的玩家看到灯面朝 -Z）
        BuildSignalMast(b, new Vector3(6.05f, y0, 90.6f), -1f, red, green, off, metal, frame, 0f);
        // 远端（左侧，z=109.4）：面向对向车辆，也朝玩家可见（灯面朝 +Z? 玩家从近处看到背面；主要为街道景观）
        BuildSignalMast(b, new Vector3(-6.05f, y0, 109.4f), 1f, red, green, off, metal, frame, 180f);

        // 四角行人信号柱
        float[] px = { -5.6f, 5.6f };
        float[] pz = { 91.6f, 108.4f };
        for (int i = 0; i < px.Length; i++)
        {
            for (int k = 0; k < pz.Length; k++)
            {
                b.Cyl(metal, new Vector3(px[i], y0 + 1.45f, pz[k]), 0.10f, 2.9f);
                b.Box(frame, new Vector3(px[i], y0 + 2.62f, pz[k]), new Vector3(0.32f, 0.60f, 0.26f));
                // 上红下绿
                b.Box(red, new Vector3(px[i], y0 + 2.76f, pz[k] - Mathf.Sign(pz[k] - 100f) * 0.135f), new Vector3(0.19f, 0.17f, 0.02f));
                b.Box(off, new Vector3(px[i], y0 + 2.49f, pz[k] - Mathf.Sign(pz[k] - 100f) * 0.135f), new Vector3(0.19f, 0.17f, 0.02f));
            }
        }
    }

    private static void BuildSignalMast(Batch b, Vector3 basePos, float armDirX, Material red, Material green, Material off, Material metal, Material frame, float extraYaw)
    {
        // 立杆 + 底座 + 横臂（伸向车道）
        b.Cyl(metal, basePos + new Vector3(0f, 3.15f, 0f), 0.22f, 6.3f);
        b.Cyl(Mat("M0Art_TrimConcrete"), basePos + new Vector3(0f, 0.22f, 0f), 0.48f, 0.44f);
        float armLen = 5.6f;
        Vector3 armCenter = basePos + new Vector3(armDirX * armLen * 0.5f, 5.95f, 0f);
        b.Box(metal, armCenter, new Vector3(armLen, 0.16f, 0.16f));
        b.Cyl(metal, basePos + new Vector3(armDirX * 1.0f, 5.35f, 0f), 0.07f, 1.65f,
            Quaternion.FromToRotation(Vector3.up, new Vector3(armDirX * 0.8f, 0.9f, 0f).normalized));
        // 横臂下悬挂 2 组三灯信号头，灯面朝 -Z（面向来车；extraYaw 用来给对向灯转 180°）
        Quaternion face = Quaternion.Euler(0f, extraYaw, 0f);
        for (int i = 0; i < 2; i++)
        {
            Vector3 hp = basePos + new Vector3(armDirX * (2.35f + i * 1.65f), 5.28f, 0f);
            b.Box(frame, hp, new Vector3(0.42f, 1.16f, 0.28f), face);
            // 遮光罩（上面三个短檐）
            Vector3 lampNormal = face * new Vector3(0f, 0f, -1f);
            for (int k = 0; k < 3; k++)
            {
                Vector3 lp = hp + new Vector3(0f, 0.34f - k * 0.34f, 0f) + lampNormal * 0.15f;
                Material lm = k == 0 ? red : (k == 1 ? off : green);
                // 近端只亮红灯（红灯长亮），远端把绿灯点亮
                if (extraYaw > 1f) lm = k == 2 ? green : off;
                b.Box(lm, lp, new Vector3(0.27f, 0.27f, 0.035f), face);
                b.Box(frame, lp + new Vector3(0f, 0.16f, 0f) + lampNormal * 0.12f, new Vector3(0.32f, 0.045f, 0.22f), face);
            }
        }
        // 街角监控/补光灯
        Vector3 camP = basePos + new Vector3(armDirX * 0.6f, 6.25f, 0f);
        b.Box(frame, camP, new Vector3(0.34f, 0.16f, 0.18f), face);
        b.Cyl(frame, camP + new Vector3(armDirX * -0.25f, 0.02f, 0f), 0.06f, 0.35f);
    }

    // -----------------------------------------------------------------------
    // 路面细节
    // -----------------------------------------------------------------------
    private static void BuildRoadDetails(Batch b, System.Random rng)
    {
        Material paint = Mat("M0Art_RoadPaint");
        Material dark = Mat("M0Art_FrameDark");
        Material metal = Mat("M0Art_TrimMetal");
        float roadY = 0.008f;

        // 斑马线：路口内两侧各 11 条（横跨机动车道+非机动车道）
        for (int side = 0; side < 2; side++)
        {
            float z = side == 0 ? 95.1f : 104.9f;
            for (int i = 0; i < 11; i++)
            {
                float x = -5.1f + i * 0.96f;
                b.Box(paint, new Vector3(x, roadY, z), new Vector3(0.46f, 0.012f, 3.0f));
            }
        }
        // 停止线（与场景既有位置一致，但做成完整宽条）
        b.Box(paint, new Vector3(0f, roadY, 93.55f), new Vector3(10.4f, 0.012f, 0.26f));
        b.Box(paint, new Vector3(0f, roadY, 106.45f), new Vector3(10.4f, 0.012f, 0.26f));

        // 车道导向箭头（直行箭头：箭杆 + 两片斜翼）
        float[] arrowZ = { 30f, 62f, 128f, 158f };
        for (int i = 0; i < arrowZ.Length; i++)
        {
            for (int lane = -1; lane <= 1; lane += 2)
            {
                float ax = lane * 1.7f;
                float az = arrowZ[i] + (lane > 0 ? 0f : 3.2f);
                b.Box(paint, new Vector3(ax, roadY, az), new Vector3(0.16f, 0.012f, 1.75f));
                b.Box(paint, new Vector3(ax, roadY, az + 1.02f), new Vector3(0.14f, 0.012f, 0.62f), Quaternion.Euler(0f, 28f, 0f));
                b.Box(paint, new Vector3(ax, roadY, az + 1.02f), new Vector3(0.14f, 0.012f, 0.62f), Quaternion.Euler(0f, -28f, 0f));
            }
        }
        // 非机动车道自行车图标（双轮 + 车架 + 车把，简化俯视图标）
        float[] bikeIconZ = { 32f, 72f, 132f, 170f };
        for (int i = 0; i < bikeIconZ.Length; i++)
        {
            float z = bikeIconZ[i];
            float x = 4.4f;
            b.Cyl(paint, new Vector3(x, roadY, z - 0.34f), 0.36f, 0.012f);
            b.Cyl(paint, new Vector3(x, roadY, z + 0.34f), 0.36f, 0.012f);
            b.Box(paint, new Vector3(x, roadY, z), new Vector3(0.07f, 0.012f, 0.58f));
            b.Box(paint, new Vector3(x, roadY, z + 0.10f), new Vector3(0.34f, 0.012f, 0.055f), Quaternion.Euler(0f, 24f, 0f));
            b.Box(paint, new Vector3(x, roadY, z - 0.10f), new Vector3(0.34f, 0.012f, 0.055f), Quaternion.Euler(0f, -24f, 0f));
            b.Box(paint, new Vector3(x, roadY, z - 0.40f), new Vector3(0.42f, 0.012f, 0.055f));
            b.Box(paint, new Vector3(x, roadY, z + 0.40f), new Vector3(0.46f, 0.012f, 0.055f));
        }

        // 排水篦（右侧路缘）
        float[] grateZ = { 18f, 43f, 67f, 124f, 148f, 172f };
        for (int i = 0; i < grateZ.Length; i++)
        {
            b.Box(dark, new Vector3(3.46f, 0.007f, grateZ[i]), new Vector3(0.38f, 0.012f, 0.86f));
            for (int k = 0; k < 4; k++)
                b.Box(metal, new Vector3(3.46f, 0.014f, grateZ[i] - 0.30f + k * 0.20f), new Vector3(0.30f, 0.008f, 0.045f));
        }
        // 检查井盖（非机动车道/路边）
        float[,] manholes =
        {
            { 4.55f, 22f }, { 1.9f, 52f }, { -1.8f, 78f }, { 4.4f, 126f }, { -2.0f, 146f }, { 4.5f, 176f },
        };
        for (int i = 0; i < manholes.GetLength(0); i++)
        {
            Vector3 p = new Vector3(manholes[i, 0], 0.008f, manholes[i, 1]);
            b.Cyl(metal, p, 0.70f, 0.018f);
            b.Cyl(dark, p + Vector3.up * 0.004f, 0.61f, 0.012f);
            b.Cyl(metal, p + Vector3.up * 0.006f, 0.30f, 0.014f);
            // 井盖表面小凸点/纹路
            for (int k = 0; k < 4; k++)
                b.Box(metal, p + new Vector3(0.16f * (k - 1.5f), 0.010f, 0f), new Vector3(0.035f, 0.012f, 0.44f));
        }
        // 积水（高光滑度椭圆水洼，路缘/非机动车道/人行道边）
        float[,] puddles =
        {
            { 4.95f, 27f, 1.25f, 2.1f }, { 3.75f, 57f, 0.85f, 1.5f }, { -4.85f, 75f, 1.05f, 1.8f },
            { 4.55f, 121f, 1.15f, 2.3f }, { -4.75f, 149f, 0.90f, 1.7f }, { 4.75f, 169f, 0.95f, 1.5f },
            { 6.62f, 45f, 0.70f, 1.25f }, { -6.78f, 131f, 0.85f, 1.45f }, { 1.25f, 84f, 0.95f, 1.6f },
        };
        for (int i = 0; i < puddles.GetLength(0); i++)
        {
            Vector3 p = new Vector3(puddles[i, 0], 0.011f, puddles[i, 1]);
            b.Sphere(Mat("M0Art_Puddle"), p, new Vector3(puddles[i, 2] * 0.72f, 0.008f, puddles[i, 3] * 0.72f));
        }
    }

    private static void BuildConstructionEnd(Batch b)
    {
        Material frame = Mat("M0Art_TrimMetal");
        Material dark = Mat("M0Art_FrameDark");
        Material blue = Mat("M0Art_HoardingBlue");
        Material white = Mat("M0Art_HoardingWhite");
        float y0 = 0.0f;
        float z = 199.05f;
        // 全宽施工围挡：蓝白交替板 + 上下横梁 + 立柱
        for (int i = 0; i < 9; i++)
        {
            float x = -7.6f + i * 1.9f;
            b.Box(i % 2 == 0 ? blue : white, new Vector3(x, y0 + 1.35f, z), new Vector3(1.82f, 2.4f, 0.10f));
        }
        b.Box(frame, new Vector3(0f, y0 + 2.55f, z), new Vector3(15.8f, 0.12f, 0.16f));
        b.Box(frame, new Vector3(0f, y0 + 0.14f, z), new Vector3(15.8f, 0.14f, 0.16f));
        for (int i = 0; i <= 8; i++)
        {
            float x = -7.6f + i * 1.9f;
            b.Cyl(frame, new Vector3(x, y0 + 1.35f, z + 0.06f), 0.09f, 2.7f);
        }
        // 围挡上方警示灯
        for (int i = 0; i < 5; i++)
        {
            float x = -6.4f + i * 3.2f;
            b.Box(Mat("M0Art_SignalRed"), new Vector3(x, y0 + 2.85f, z), new Vector3(0.16f, 0.12f, 0.12f));
            b.Cyl(dark, new Vector3(x, y0 + 2.68f, z), 0.05f, 0.22f);
        }
        // 正面提示牌（朝 -Z 面向玩家）
        b.Box(dark, new Vector3(0f, y0 + 1.65f, z - 0.10f), new Vector3(6.4f, 1.55f, 0.08f));
        b.Quad(Mat("M0Art_SignNotice"), new Vector3(0f, y0 + 1.65f, z - 0.15f), new Vector3(0f, 0f, -1f), 6.1f, 1.35f);
        // 脚手架钢管框架与绿网（围挡后上方的不规则施工感）
        for (int i = 0; i < 5; i++)
        {
            float x = -6.2f + i * 3.1f;
            b.Cyl(frame, new Vector3(x, y0 + 3.6f, z + 0.5f), 0.07f, 5.2f);
            b.Cyl(frame, new Vector3(x, y0 + 5.4f, z + 0.5f), 0.06f, 4.6f, Quaternion.Euler(0f, 90f, 0f));
        }
        b.Cyl(frame, new Vector3(0f, y0 + 4.6f, z + 0.5f), 0.06f, 12.4f, Quaternion.Euler(0f, 0f, 90f));
        b.Box(Mat("M0Art_FabricGreen"), new Vector3(0f, y0 + 4.4f, z + 0.58f), new Vector3(10.5f, 2.2f, 0.03f));
        // 锥桶 + 水马（路缘）
        BuildCone(b, 2.9f, 196.8f);
        BuildCone(b, 1.4f, 197.4f);
        BuildCone(b, 0.1f, 196.6f);
        BuildCone(b, -2.6f, 197.0f);
        BuildCone(b, 4.9f, 197.2f);
        // 水马（红白塑料隔离墩）
        for (int i = 0; i < 4; i++)
        {
            float x = -4.4f + i * 1.45f;
            b.Box(Mat("M0Art_ConeOrange"), new Vector3(x, y0 + 0.44f, 197.5f), new Vector3(1.25f, 0.82f, 0.42f), Quaternion.Euler(0f, 3f * (i - 1.5f), 0f));
            b.Box(white, new Vector3(x, y0 + 0.50f, 197.5f - 0.22f), new Vector3(1.0f, 0.18f, 0.03f), Quaternion.Euler(0f, 3f * (i - 1.5f), 0f));
        }
    }

    private static void BuildCone(Batch b, float x, float z)
    {
        float y0 = 0f;
        b.Box(Mat("M0Art_FrameDark"), new Vector3(x, y0 + 0.025f, z), new Vector3(0.38f, 0.05f, 0.38f));
        b.Cyl(Mat("M0Art_ConeOrange"), new Vector3(x, y0 + 0.24f, z), 0.25f, 0.42f);
        b.Cyl(Mat("M0Art_ConeOrange"), new Vector3(x, y0 + 0.52f, z), 0.14f, 0.24f);
        b.Cyl(Mat("M0Art_HoardingWhite"), new Vector3(x, y0 + 0.37f, z), 0.185f, 0.12f);
    }

    // -----------------------------------------------------------------------
    // 通用工具
    // -----------------------------------------------------------------------
    private static void Tube(Batch b, Material mat, Vector3 a, Vector3 c, float diameter)
    {
        Vector3 d = c - a;
        float len = d.magnitude;
        if (len < 1e-4f) return;
        b.Cyl(mat, (a + c) * 0.5f, diameter, len, Quaternion.FromToRotation(Vector3.up, d / len));
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace("\\", "/");
        if (string.IsNullOrEmpty(parent)) return;
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    private static void FixMetaGuid(string assetPath)
    {
        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (string.IsNullOrEmpty(guid) || guid.Length != 32) return;
        string metaPath = assetPath + ".meta";
        if (!File.Exists(metaPath)) return;
        string text = File.ReadAllText(metaPath);
        string updated = System.Text.RegularExpressions.Regex.Replace(
            text, @"^guid: .+$", "guid: " + guid, System.Text.RegularExpressions.RegexOptions.Multiline);
        if (updated == text) return;
        File.WriteAllText(metaPath, updated, new UTF8Encoding(false));
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
    }
}