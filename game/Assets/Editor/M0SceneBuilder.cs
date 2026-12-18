using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SZDQ.Characters;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// M0 技术 Demo 场景的程序化生成器（需求 13.2；M0-启动清单"Demo 场景"一节）。
///
/// 为什么用脚本生成而不是手工搭场景：
///   1. 场景是 200m 道路 + 路灯 + 20 栋建筑 + 10 个 AI 的重复结构，手工摆无法复现，也经不起重做；
///   2. 验收要求"每一步改动有可执行证据"，脚本生成意味着场景能一条命令重建，
///      改路面宽度只需要改这里的常量，不用手工挪几百个物体；
///   3. 批处理可跑（-executeMethod），后续接 CI 做每次提交的场景冒烟检查。
///
/// 批处理用法（在工程根目录，即 game/ 下执行）：
///   Unity.exe -batchmode -quit -projectPath &lt;工程路径&gt; -executeMethod M0SceneBuilder.BuildFromBatch -logFile &lt;日志路径&gt;
/// 成功退出码 0，失败 1，并往 Logs/m0-scene-build.json 写一份摘要。
///
/// 副作用声明（这份脚本会写盘，先说清楚）：
///   1. 新建/覆盖 Assets/Scenes/M0Demo.unity；
///   2. 写 Assets/Materials/M0/*.mat 与 Assets/Meshes/M0/*.asset（同名覆盖）；
///   3. 把 M0Demo.unity 插到 Build Settings 第 0 位；
///   4. 写 Logs/m0-scene-build.json 摘要。
///   不会改动任何既有脚本、既有场景、既有材质与美术资产；不新建 SampleScene 以外的场景引用。
/// </summary>
public static class M0SceneBuilder
{
    // ---------------- 资产路径 ----------------

    private const string SceneAssetPath = "Assets/Scenes/M0Demo.unity";
    private const string MaterialFolder = "Assets/Materials/M0";
    private const string MeshFolder = "Assets/Meshes/M0";

    // ---------------- 道路骨架尺寸（改这里等于改整个 Demo 的几何） ----------------

    /// <summary>道路总长，米。需求 13.2 指定 200m。</summary>
    private const float RoadLengthM = 200f;

    /// <summary>机动车道总宽，米（双向各一条 3.5m 车道）。</summary>
    private const float MotorLaneWidthM = 7f;

    /// <summary>非机动车道中心 X，米。需求要求 1.5–2m 宽，取 1.8。</summary>
    private const float NonMotorLaneCenterX = 4.4f;

    /// <summary>非机动车道宽度，米。</summary>
    private const float NonMotorLaneWidthM = 1.8f;

    /// <summary>机动车道与非机动车道之间的路缘 X，米。</summary>
    private const float CurbX = 3.5f;

    /// <summary>人行道中心 X，米。</summary>
    private const float SidewalkCenterX = 6.8f;

    /// <summary>人行道宽度，米。</summary>
    private const float SidewalkWidthM = 3f;

    /// <summary>路口中心 Z，米。需求 13.2 是"一条 200m 道路 + 一个路口"。</summary>
    private const float IntersectionZ = 100f;

    /// <summary>路口沿 Z 的宽度，米。</summary>
    private const float IntersectionWidthM = 12f;

    // ---------------- 规模 ----------------

    private const int AiActiveCount = 10;
    private const int AiPoolSpare = 4;
    private const int LampCount = 8;
    private const int BuildingCount = 20;
    private const int ProbeCount = 4;

    /// <summary>固定随机种子：同一份脚本在任何人机器上生成同一套建筑与车流。</summary>
    private const int Seed = 20261213;

    // ======================================================================
    // 入口
    // ======================================================================

    /// <summary>菜单入口：Tools/M0/生成 M0 Demo 场景。</summary>
    [MenuItem("Tools/M0/生成 M0 Demo 场景", false, 20)]
    public static void BuildFromMenu()
    {
        try
        {
            Build(true);
        }
        catch (Exception e)
        {
            Debug.LogError("[M0] 场景生成失败：" + e);
            EditorUtility.DisplayDialog("M0 场景生成失败", e.Message + "\n\n详见 Console。", "好");
        }
    }

    /// <summary>
    /// 批处理入口。用 -executeMethod M0SceneBuilder.BuildFromBatch 调用。
    /// 会显式 Exit，避免 batchmode 下挂住。
    /// </summary>
    public static void BuildFromBatch()
    {
        int exitCode = 0;
        try
        {
            if (!Build(false)) exitCode = 1;
        }
        catch (Exception e)
        {
            Debug.LogError("[M0] 场景生成异常：" + e);
            exitCode = 1;
        }

        Debug.Log("[M0] 批处理结束，退出码 " + exitCode);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }

    // ======================================================================
    // 主流程
    // ======================================================================

    /// <summary>生成 M0 场景。公开出来是为了让出包脚本能在同一进程里「重建场景 + 打包」。</summary>
    public static bool Build(bool interactive)
    {
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        StringBuilder log = new StringBuilder();
        System.Random rng = new System.Random(Seed);
        CharacterPipeline.BuildInternal(false);

        // ---- 0. 渲染管线确认：走 URP 就用 URP/Lit，没启用 URP 就退回 Standard，别生成粉色材质 ----
        bool srpActive = GraphicsSettings.currentRenderPipeline != null;
        string litShadeName = srpActive ? "Universal Render Pipeline/Lit" : "Standard";
        if (Shader.Find(litShadeName) == null)
        {
            litShadeName = "Standard";
            Debug.LogWarning("[M0] 找不到 URP/Lit，已退回 Standard shader。材质观感会与 URP 有差异。");
        }
        Debug.Log(string.Format("[M0] 渲染管线：{0}；shader：{1}", srpActive ? "SRP(URP)" : "内置管线", litShadeName));

        // ---- 1. 目录与材质（幂等） ----
        EnsureFolder("Assets/Scenes");
        EnsureFolder(MaterialFolder);
        EnsureFolder(MeshFolder);

        // 湿地面：低粗糙度 + 清漆，配合反射探针做出水面感。这是 M0 画面质感的第一优先级。
        Material mRoad = GetOrCreateLit(litShadeName, "M0_RoadWet", new Color(0.050f, 0.052f, 0.058f), 0.05f, 0.87f);
        ApplyClearCoat(mRoad, 0.55f, 0.90f);

        Material mSidewalk = GetOrCreateLit(litShadeName, "M0_Sidewalk", new Color(0.105f, 0.108f, 0.115f), 0.02f, 0.55f);
        Material mMarkingWhite = GetOrCreateLit(litShadeName, "M0_MarkingWhite", new Color(0.820f, 0.820f, 0.790f), 0.00f, 0.62f);
        Material mMarkingYellow = GetOrCreateLit(litShadeName, "M0_MarkingYellow", new Color(0.780f, 0.640f, 0.190f), 0.00f, 0.58f);
        Material mMetal = GetOrCreateLit(litShadeName, "M0_GuardrailMetal", new Color(0.215f, 0.225f, 0.235f), 0.85f, 0.62f);
        Material mPole = GetOrCreateLit(litShadeName, "M0_LampPole", new Color(0.150f, 0.158f, 0.168f), 0.80f, 0.50f);
        Material mBuildingA = GetOrCreateLit(litShadeName, "M0_BuildingA", new Color(0.130f, 0.132f, 0.140f), 0.05f, 0.42f);
        Material mBuildingB = GetOrCreateLit(litShadeName, "M0_BuildingB", new Color(0.175f, 0.168f, 0.160f), 0.05f, 0.38f);
        Material mBuildingC = GetOrCreateLit(litShadeName, "M0_BuildingC", new Color(0.098f, 0.104f, 0.118f), 0.05f, 0.46f);
        Material mScooterBody = GetOrCreateLit(litShadeName, "M0_ScooterBody", new Color(0.090f, 0.260f, 0.520f), 0.55f, 0.78f);
        Material mScooterDark = GetOrCreateLit(litShadeName, "M0_ScooterDark", new Color(0.052f, 0.052f, 0.058f), 0.30f, 0.45f);
        Material mRiderBody = GetOrCreateLit(litShadeName, "M0_RiderBody", new Color(0.300f, 0.320f, 0.360f), 0.02f, 0.35f);
        Material mAiBodyA = GetOrCreateLit(litShadeName, "M0_AiBodyA", new Color(0.520f, 0.140f, 0.120f), 0.55f, 0.72f);
        Material mAiBodyB = GetOrCreateLit(litShadeName, "M0_AiBodyB", new Color(0.180f, 0.180f, 0.190f), 0.55f, 0.72f);
        Material mLampHead = GetOrCreateLit(litShadeName, "M0_LampHead", new Color(1.000f, 0.930f, 0.800f), 0.00f, 0.40f);
        SetEmission(mLampHead, new Color(3.20f, 2.55f, 1.75f));
        Material mHeadLight = GetOrCreateLit(litShadeName, "M0_HeadLight", new Color(0.900f, 0.930f, 1.000f), 0.00f, 0.50f);
        SetEmission(mHeadLight, new Color(2.40f, 2.55f, 3.10f));

        AssetDatabase.SaveAssets();

        // ---- 2. 新建场景 ----
        // 先让用户处理未保存场景，避免"生成 Demo 把正在改的场景丢了"。
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[M0] 当前场景未保存且用户取消，已中止生成。");
            return false;
        }

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SetupEnvironment();

        Transform staticRoot = new GameObject("M0_StaticGeometry").transform;

        // ---- 3. 静态几何（每个材质合并成一个网格，降低 draw call） ----
        BuildRoadSurface(staticRoot, mRoad, mSidewalk, log);
        BuildMarkings(staticRoot, mMarkingWhite, mMarkingYellow, log);
        BuildGuardrail(staticRoot, mMetal, log);
        // 2026-12-17：旧黄色路缘边界墙（BuildRoadBounds）被新建筑底商/人行道取代，移除避免挡住店面 0.7m。
        BuildLamps(staticRoot, mPole, mLampHead, log);
        // 高细节城市世界（2026-12-17）：程序化建筑立面/底商店招/街道家具/路面细节/天际线，全部按材质合并。
        M0ArtWorldBuilder.BuildWorld(staticRoot, 20261217);
        // 湿路面后期收尾：运行时压低 CinematicLook 映射后的沥青法线/光滑度，消除反射星点噪点。
        staticRoot.gameObject.AddComponent<M0RoadPolish>();

        // ---- 4. 反射探针（湿地面反射的来源；M0 明确不用实时点光） ----
        BuildReflectionProbes(staticRoot, log);

        // ---- 5. 主角电鸡 + 追尾镜头 + HUD ----
        GameObject player = BuildPlayer(mScooterBody, mScooterDark, mRiderBody, mHeadLight, out RiderController rider, out MotorSound motor);

        // ---- 6. AI 车流 + 对象池 ----
        M0TrafficPool pool = BuildTraffic(mScooterBody, mScooterDark, mRiderBody, mHeadLight, mAiBodyA, mAiBodyB, rng, log);

        // HUD 要在 player 与 pool 都建好之后挂，才能一次接好引用。
        GameObject hudGo = new GameObject("M0_Hud");
        hudGo.transform.SetParent(player.transform.parent, false);
        M0Hud hud = hudGo.AddComponent<M0Hud>();
        hud.rider = rider;
        hud.motor = motor;
        hud.traffic = pool;

        // ---- 7. 保存场景 + 资产 ----
        EditorSceneManager.MarkSceneDirty(scene);
        bool saved = EditorSceneManager.SaveScene(scene, SceneAssetPath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        saved = saved && VerifySceneScriptRefs(log);

        RegisterInBuildSettings();

        sw.Stop();

        int staticObjects = CountChildren(staticRoot);
        Debug.Log(string.Format(
            "[M0] 场景生成完成：{0}（{1:F1}s）；静态对象 {2} 个（合并后 {3} 个网格）；AI {4} 活跃 / 池 {5}；反射探针 {6}",
            SceneAssetPath, sw.Elapsed.TotalSeconds, staticObjects, staticRoot.childCount, AiActiveCount, AiActiveCount + AiPoolSpare, ProbeCount));

        WriteBuildReport(log, sw, saved, srpActive);
        WriteObjectsDump();

        if (interactive)
        {
            EditorUtility.DisplayDialog("M0 场景生成完成",
                string.Format("{0}\n\nAI：{1} 活跃 + {2} 备用\n反射探针：{3}\n用时 {4:F1}s\n\n打开该场景按 Play，W 加速 / S 刹车 / A D 转向 / 右键环视。",
                    SceneAssetPath, AiActiveCount, AiPoolSpare, ProbeCount, sw.Elapsed.TotalSeconds), "好");
        }

        return saved;
    }

    // ======================================================================
    // 环境与光照
    // ======================================================================

    /// <summary>
    /// 黄昏 + 湿路面。刻意走"低环境光 + 暖色主光 + 雾"的组合：
    /// 湿地面反射需要暗环境才有对比，全亮的中午会让反光看不出来（这也是写实度验证图要的时段）。
    /// </summary>
    private static void SetupEnvironment()
    {
        RenderSettings.skybox = null;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.105f, 0.118f, 0.148f);
        RenderSettings.ambientIntensity = 1f;

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.0135f;
        RenderSettings.fogColor = new Color(0.185f, 0.180f, 0.205f);

        // 主光：低角度暖色，给湿地面留出长反光与长阴影。
        GameObject sunGo = new GameObject("M0_Sun_Dusk");
        sunGo.transform.rotation = Quaternion.Euler(13f, -42f, 0f);
        Light sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1.00f, 0.735f, 0.545f);
        sun.intensity = 1.18f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.85f;
        sun.shadowBias = 0.05f;
        sun.shadowNormalBias = 0.35f;
        // URP 的阴影距离、级联数在 URP Asset 里（Assets/Settings），本脚本不改那份既有配置。

        // 补一盏很弱的反向天光，避免车底与背光面全黑。
        GameObject fillGo = new GameObject("M0_Fill_Cool");
        fillGo.transform.rotation = Quaternion.Euler(28f, 140f, 0f);
        Light fill = fillGo.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.color = new Color(0.62f, 0.72f, 0.95f);
        fill.intensity = 0.22f;
        fill.shadows = LightShadows.None;

        // 反射探针抓景前给一个底色，避免天空盒为 null 时反射全黑。
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.customReflectionTexture = null;
    }

    // ======================================================================
    // 路面
    // ======================================================================

    private static void BuildRoadSurface(Transform root, Material mRoad, Material mSidewalk, StringBuilder log)
    {
        Transform gRoad = MakeTempGroup(root, "tmp_Road");
        Transform gWalk = MakeTempGroup(root, "tmp_Sidewalk");

        // 机动车道：整段铺过路口，路口横向路面会叠在上面（略低 5mm，避免 z-fighting）。
        CreateBox(gRoad, "MotorLane", new Vector3(0f, -0.10f, RoadLengthM * 0.5f),
            new Vector3(MotorLaneWidthM, 0.20f, RoadLengthM), mRoad, false);

        // 路口横向路面：宽 12m（沿 Z），纵向 60m（沿 X），让路口看起来通向两侧街区。
        CreateBox(gRoad, "Intersection", new Vector3(0f, -0.105f, IntersectionZ),
            new Vector3(60f, 0.20f, IntersectionWidthM), mRoad, false);

        // 非机动车道被路口断开，分两段。
        float half = IntersectionWidthM * 0.5f;
        AddSegments(gRoad, "NonMotorLane", new Vector3(NonMotorLaneCenterX, -0.096f, 0f),
            new Vector3(NonMotorLaneWidthM, 0.20f, 0f), mRoad, half);

        // 两侧人行道（右侧是与非机动车道相邻的主人行道，左侧给对向街区）。
        AddSegments(gWalk, "SidewalkRight", new Vector3(SidewalkCenterX, -0.045f, 0f),
            new Vector3(SidewalkWidthM, 0.30f, 0f), mSidewalk, half);
        AddSegments(gWalk, "SidewalkLeft", new Vector3(-SidewalkCenterX, -0.045f, 0f),
            new Vector3(SidewalkWidthM, 0.30f, 0f), mSidewalk, half);

        // 路缘石：机动车道与非机动车道之间，高 14cm，是"电鸡专用道"的边界依据。
        AddSegments(gWalk, "Curb", new Vector3(CurbX, -0.03f, 0f), new Vector3(0.16f, 0.34f, 0f), mSidewalk, half);
        AddSegments(gWalk, "CurbLeft", new Vector3(-CurbX, -0.03f, 0f), new Vector3(0.16f, 0.34f, 0f), mSidewalk, half);

        CombineGroup("M0_Road_Surface", gRoad, root, mRoad, false, log);
        CombineGroup("M0_Sidewalk", gWalk, root, mSidewalk, false, log);
    }

    /// <summary>
    /// 按路口把一条长条切成两段（2026-12-17 修：原来把缺口放在 z=0 两端，
    /// 导致非机动车道/人行道/路缘在路口 z=94..106 没有断开，反而在起点和终点各缺 12m）。
    /// sizeZ 留 0 表示由本方法按段长填。
    /// </summary>
    private static void AddSegments(Transform parent, string name, Vector3 centerBase, Vector3 size, Material mat, float halfGap)
    {
        float gapStart = IntersectionZ - halfGap;
        float gapEnd = IntersectionZ + halfGap;
        float lenA = gapStart;
        float lenB = RoadLengthM - gapEnd;
        float zA = lenA * 0.5f;
        float zB = gapEnd + lenB * 0.5f;

        Vector3 sA = size;
        Vector3 sB = size;
        if (sA.z <= 0f) { sA.z = lenA; sB.z = lenB; }

        CreateBox(parent, name + "_A", new Vector3(centerBase.x, centerBase.y, zA), sA, mat, false);
        CreateBox(parent, name + "_B", new Vector3(centerBase.x, centerBase.y, zB), sB, mat, false);
    }

    // ======================================================================
    // 标线
    // ======================================================================

    private static void BuildMarkings(Transform root, Material mWhite, Material mYellow, StringBuilder log)
    {
        Transform gWhite = MakeTempGroup(root, "tmp_MarkingWhite");
        Transform gYellow = MakeTempGroup(root, "tmp_MarkingYellow");

        float half = IntersectionWidthM * 0.5f;
        float segLen = RoadLengthM * 0.5f - half;
        float y = 0.004f; // 略高于路面，避免 z-fighting

        // 中心双黄实线，路口处断开。
        for (int side = 0; side < 2; side++)
        {
            float x = side == 0 ? -0.09f : 0.09f;
            CreateBox(gYellow, "CenterYellow_" + side + "_A", new Vector3(x, y, segLen * 0.5f), new Vector3(0.12f, 0.008f, segLen), mYellow, false);
            CreateBox(gYellow, "CenterYellow_" + side + "_B", new Vector3(x, y, RoadLengthM - segLen * 0.5f), new Vector3(0.12f, 0.008f, segLen), mYellow, false);
        }

        // 非机动车道两条边线（白），让人一眼看出电鸡道范围。
        float laneHalf = NonMotorLaneWidthM * 0.5f;
        for (int side = 0; side < 2; side++)
        {
            float x = NonMotorLaneCenterX + (side == 0 ? -laneHalf : laneHalf);
            CreateBox(gWhite, "BikeLaneEdge_" + side + "_A", new Vector3(x, y, segLen * 0.5f), new Vector3(0.08f, 0.008f, segLen), mWhite, false);
            CreateBox(gWhite, "BikeLaneEdge_" + side + "_B", new Vector3(x, y, RoadLengthM - segLen * 0.5f), new Vector3(0.08f, 0.008f, segLen), mWhite, false);
        }

        // 路口停止线：紧贴路口南北两侧各一条（2026-12-17 修：原来以 z=0 为基准，落到起点/终点附近，
        // 在出生点前方出现一条横贯车道的白条，而真正的路口反而没有停止线）。
        CreateBox(gWhite, "StopLine_A", new Vector3(0f, y, IntersectionZ - half - 0.35f), new Vector3(MotorLaneWidthM, 0.008f, 0.45f), mWhite, false);
        CreateBox(gWhite, "StopLine_B", new Vector3(0f, y, IntersectionZ + half + 0.35f), new Vector3(MotorLaneWidthM, 0.008f, 0.45f), mWhite, false);

        CombineGroup("M0_MarkingWhite", gWhite, root, mWhite, false, log);
        CombineGroup("M0_MarkingYellow", gYellow, root, mYellow, false, log);
    }

    // ======================================================================
    // 矮护栏（需求 13.2：矮护栏把机动车道与非机动车道分开）
    // ======================================================================

    private static void BuildGuardrail(Transform root, Material mMetal, StringBuilder log)
    {
        Transform g = MakeTempGroup(root, "tmp_Guardrail");

        float half = IntersectionWidthM * 0.5f;
        float[] segStarts = { 0f, half + IntersectionWidthM * 0.5f };
        int idx = 0;

        for (int s = 0; s < 2; s++)
        {
            float start = s == 0 ? 0f : IntersectionZ + half;
            float end = s == 0 ? IntersectionZ - half : RoadLengthM;
            float len = end - start;
            if (len <= 0.5f) continue;
            float cz = start + len * 0.5f;

            // 两道横杆：h = 0.62 与 0.34，方钢 5cm。
            CreateBox(g, "Rail_Top_" + idx, new Vector3(CurbX, 0.62f, cz), new Vector3(0.05f, 0.05f, len), mMetal, false);
            CreateBox(g, "Rail_Mid_" + idx, new Vector3(CurbX, 0.34f, cz), new Vector3(0.05f, 0.05f, len), mMetal, false);

            // 立柱每 4m 一根。
            int posts = Mathf.FloorToInt(len / 4f);
            for (int p = 0; p <= posts; p++)
            {
                float z = start + p * 4f;
                if (z > end) break;
                CreateBox(g, "Post_" + idx + "_" + p, new Vector3(CurbX, 0.35f, z), new Vector3(0.06f, 0.70f, 0.06f), mMetal, false);
            }
            idx++;
        }

        CombineGroup("M0_Guardrail", g, root, mMetal, false, log);
    }

    // ======================================================================
    // 路段边界（收口 200m 路段，避免开出去是虚空；物理钳制在 RiderController.clampToBounds）
    // ======================================================================

    private static void BuildRoadBounds(Transform root, Material mMetal, Material mMark, StringBuilder log)
    {
        Transform gWall = MakeTempGroup(root, "tmp_RoadBounds");
        Transform gMark = MakeTempGroup(root, "tmp_RoadBoundsMark");

        // 尽头（z = 200）横向围挡：盖住机动车道 + 非机动车道 + 两侧人行道，宽 17.4m（x = ±8.7）。
        // 起点（z = 0）不设围挡：AI 从身后重生进入路段，玩家由 clamp 挡在 z = 0.4。
        float endZ = RoadLengthM + 0.15f;
        CreateBox(gWall, "EndWall", new Vector3(0f, 0.6f, endZ), new Vector3(17.4f, 1.2f, 0.3f), mMetal, false);
        // 朝玩家一侧的黄色警示条（贴在围挡内表面，略高一点避免 z-fighting）。
        CreateBox(gMark, "EndStripe", new Vector3(0f, 1.02f, RoadLengthM - 0.01f), new Vector3(17.4f, 0.14f, 0.02f), mMark, false);

        // 两侧纵向围挡：x = ±8.55（建筑内沿在 ±8.8），高 1.2m，沿 z 从 0 到 200。
        for (int side = 0; side < 2; side++)
        {
            float x = side == 0 ? 8.55f : -8.55f;
            CreateBox(gWall, "SideWall_" + side, new Vector3(x, 0.6f, RoadLengthM * 0.5f),
                new Vector3(0.3f, 1.2f, RoadLengthM), mMetal, false);
            CreateBox(gMark, "SideStripe_" + side, new Vector3(x - (side == 0 ? 0.16f : -0.16f), 1.02f, RoadLengthM * 0.5f),
                new Vector3(0.02f, 0.14f, RoadLengthM), mMark, false);
        }

        CombineGroup("M0_RoadBounds", gWall, root, mMetal, false, log);
        CombineGroup("M0_RoadBoundsMark", gMark, root, mMark, false, log);
    }

    // ======================================================================
    // 路灯（需求 13.2：路灯 + 湿地面反射；不用实时点光，灯头只做自发光+探针反射）
    // ======================================================================

    private static void BuildLamps(Transform root, Material mPole, Material mHead, StringBuilder log)
    {
        Transform gPole = MakeTempGroup(root, "tmp_LampPole");
        Transform gHead = MakeTempGroup(root, "tmp_LampHead");

        float spacing = RoadLengthM / (LampCount + 1);
        for (int i = 0; i < LampCount; i++)
        {
            float z = spacing * (i + 1);
            // 路口附近不放灯杆，避免灯杆插在路口里。
            if (Mathf.Abs(z - IntersectionZ) < IntersectionWidthM * 0.5f + 2f) z += 6f;

            // 灯杆 8m，落在人行道上。
            CreateCylinder(gPole, "Pole_" + i, new Vector3(5.90f, 4.00f, z), 0.16f, 8.00f, Quaternion.identity, mPole, false);
            // 灯臂伸向非机动车道上方。
            CreateBox(gPole, "Arm_" + i, new Vector3(5.45f, 7.94f, z), new Vector3(1.10f, 0.09f, 0.09f), mPole, false);
            // 灯头：自发光，靠反射探针在地面留出一条竖向亮带。
            CreateBox(gHead, "Head_" + i, new Vector3(4.95f, 7.84f, z), new Vector3(0.72f, 0.12f, 0.30f), mHead, false);
        }

        CombineGroup("M0_LampPoles", gPole, root, mPole, false, log);
        CombineGroup("M0_LampHeads", gHead, root, mHead, false, log);
    }

    // ======================================================================
    // 建筑体块（只为提供"近景掠过"的参照物与反射内容，不做立面细节）
    // ======================================================================

    private static void BuildBuildings(Transform root, Material a, Material b, Material c, System.Random rng, StringBuilder log)
    {
        Transform gA = MakeTempGroup(root, "tmp_BuildingA");
        Transform gB = MakeTempGroup(root, "tmp_BuildingB");
        Transform gC = MakeTempGroup(root, "tmp_BuildingC");

        int placed = 0;
        float z = 8f;
        while (placed < BuildingCount && z < RoadLengthM - 6f)
        {
            for (int side = 0; side < 2 && placed < BuildingCount; side++)
            {
                float w = 7f + (float)rng.NextDouble() * 6f;    // 沿 X 的进深
                float d = 10f + (float)rng.NextDouble() * 7f;   // 沿 Z 的面宽
                float h = 12f + (float)rng.NextDouble() * 22f;  // 高度

                // 左右两侧各自贴人行道外沿摆放。
                float cx = side == 0 ? 8.80f + w * 0.5f : -8.80f - w * 0.5f;
                float cz = z + d * 0.5f;
                if (cz > RoadLengthM - 4f) break;

                Transform target = placed % 3 == 0 ? gA : (placed % 3 == 1 ? gB : gC);
                Material mat = placed % 3 == 0 ? a : (placed % 3 == 1 ? b : c);

                GameObject box = CreateBox(target, "Building_" + placed, new Vector3(cx, h * 0.5f, cz),
                    new Vector3(w, h, d), mat, true);

                // 楼顶加一层挑檐，让天际线不是纯方块。
                CreateBox(target, "Cornice_" + placed, new Vector3(cx, h + 0.35f, cz),
                    new Vector3(w + 0.5f, 0.7f, d + 0.5f), mat, true);

                if (box != null) placed++;
            }
            z += 18f;
        }

        CombineGroup("M0_Buildings_A", gA, root, a, true, log);
        CombineGroup("M0_Buildings_B", gB, root, b, true, log);
        CombineGroup("M0_Buildings_C", gC, root, c, true, log);
    }

    // ======================================================================
    // 反射探针
    // ======================================================================

    private static void BuildReflectionProbes(Transform root, StringBuilder log)
    {
        GameObject holder = new GameObject("M0_ReflectionProbes");
        holder.transform.SetParent(root, false);

        for (int i = 0; i < ProbeCount; i++)
        {
            float z = (RoadLengthM / ProbeCount) * (i + 0.5f);
            GameObject pgo = new GameObject("ReflectionProbe_" + i);
            pgo.transform.SetParent(holder.transform, false);
            pgo.transform.localPosition = new Vector3(1.0f, 3.2f, z);

            ReflectionProbe probe = pgo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            probe.resolution = 128;
            probe.hdr = true;
            probe.boxProjection = true;
            probe.importance = 1;
            probe.intensity = 1f;
            probe.blendDistance = 6f;
            probe.size = new Vector3(28f, 10f, RoadLengthM / ProbeCount);
            probe.center = Vector3.zero;
            probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
            probe.backgroundColor = new Color(0.115f, 0.110f, 0.135f);
            probe.cullingMask = ~0;

            // 逐物体清单：探针没有网格，用探针盒尺寸代表大小。
            Vector3 pp = pgo.transform.position;
            Vector3 ps = probe.size;
            StaticObjectDump.Add(string.Format(CultureInfo.InvariantCulture,
                "    {{\"name\": \"{0}\", \"group\": \"Probes\", \"pos\": [{1}, {2}, {3}], \"scale\": [{4}, {5}, {6}], \"rot\": [0, 0, 0]}}",
                pgo.name, F(pp.x), F(pp.y), F(pp.z), F(ps.x), F(ps.y), F(ps.z)));
        }

        log.AppendLine("  \"reflectionProbes\": " + ProbeCount + ",");
        Debug.Log(string.Format("[M0] 反射探针 {0} 个（Realtime / OnAwake / 128px / BoxProjection）", ProbeCount));
    }

    // ======================================================================
    // 主角
    // ======================================================================

    private static GameObject BuildPlayer(Material body, Material dark, Material riderMat, Material headLightMat,
        out RiderController rider, out MotorSound motor)
    {
        GameObject player = new GameObject("PlayerDianji");
        player.transform.position = new Vector3(NonMotorLaneCenterX, 0f, 4f);
        player.transform.rotation = Quaternion.identity;

        Rigidbody rb = player.AddComponent<Rigidbody>();
        rb.mass = 95f;
        rb.isKinematic = false;

        // 碰撞体：一个胶囊括住人与车，M0 不做逐部件碰撞。底部对齐 y=0，与路面接触。
        CapsuleCollider col = player.AddComponent<CapsuleCollider>();
        col.height = 1.70f;
        col.radius = 0.33f;
        col.center = new Vector3(0f, 0.85f, 0f);
        col.direction = 1;

        Transform visual = CreateDetailedScooterVisual(player.transform, "PlayerVisual", 0, true, 1f);

        rider = player.AddComponent<RiderController>();
        rider.visualRoot = visual;
        M0ScooterAnimator playerAnim = visual.GetComponent<M0ScooterAnimator>();
        if (playerAnim != null) playerAnim.Bind(rider);
        rider.maxSpeedKmh = 25f;
        rider.zeroTo20Seconds = 4.5f;
        rider.brakeDistance20DryM = 3.2f;
        rider.minTurnRadiusM = 1.8f;
        rider.maxLeanDeg = 18f;
        rider.wetnessFactor = 1f;
        // M0 路段边界：尽头围挡内沿 z=200，两侧围挡内沿 x=±8.4；留 0.4m 车长余量。
        rider.clampToBounds = true;
        rider.boundsMinXZ = new Vector2(-8.0f, 0.4f);
        rider.boundsMaxXZ = new Vector2(8.0f, RoadLengthM - 0.4f);

        AudioSource audio = player.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.loop = true;
        audio.spatialBlend = 0f; // 电机声是第一人称贴身音，M0 不做空间化
        audio.volume = 1f;

        motor = player.AddComponent<MotorSound>();
        motor.rider = rider;

        // 追尾相机 + 唯一 AudioListener
        GameObject camGo = new GameObject("ChaseCamera");
        camGo.transform.position = new Vector3(NonMotorLaneCenterX, 2.05f, 4f - 4.6f);
        camGo.transform.rotation = Quaternion.Euler(8f, 0f, 0f);
        camGo.tag = "MainCamera";

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.115f, 0.110f, 0.135f);
        cam.nearClipPlane = 0.15f;
        cam.farClipPlane = 240f;
        cam.fieldOfView = 62f;
        cam.allowHDR = true;
        cam.allowMSAA = true;

        camGo.AddComponent<AudioListener>();

        ChaseCamera chase = camGo.AddComponent<ChaseCamera>();
        chase.target = player.transform;
        chase.maxSpeedKmh = 25f;

        Debug.Log("[M0] 主角已创建：PlayerDianji（RiderController + MotorSound）/ ChaseCamera（ChaseCamera + AudioListener）");
        return player;
    }

    /// <summary>
    /// 电鸡视觉体：车身、踏板、立管、车把、前后轮、前灯，可选骑手。
    /// 尺寸按 1.85m 车长、0.40m 轮径搭（与电机声用的 WHEEL_DIAMETER_M 一致，方便后面接轮速）。
    /// </summary>
    private static readonly string[] PaintVariants = { "M0Art_Paint_Blue", "M0Art_Paint_Red", "M0Art_Paint_Graphite", "M0Art_Paint_White", "M0Art_Paint_Teal" };
    private static readonly string[] ShirtVariants = { "M0Art_Cloth_White", "M0Art_Cloth_LightBlue", "M0Art_Cloth_Navy", "M0Art_Cloth_Gray", "M0Art_Cloth_Black" };
    private static readonly string[] HelmetVariants = { "M0Art_Helmet_LightGray", "M0Art_Helmet_White", "M0Art_Helmet_Black", "M0Art_Helmet_Black" };

    /// <summary>
    /// 实例化高细节电鸡 prefab（Assets/Models/EbikeDetail/EB_电鸡精细.prefab），按变体替换车漆/上衣/头盔材质。
    /// 主角：石墨灰车漆 + 白衬衫 + 浅灰头盔；AI：轮换车漆/衣着，每 4 辆一辆黄衣外卖骑手+外卖箱。
    /// </summary>
    private static Transform CreateDetailedScooterVisual(Transform parent, string name, int variant, bool isPlayer, float scale)
    {
        const string prefabPath = "Assets/Models/EbikeDetail/EB_电鸡精细.prefab";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
        {
            throw new InvalidOperationException("缺少高细节电鸡 prefab：" + prefabPath + "，请先运行 EbikeDetailPipeline.Build");
        }
        GameObject go = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
        if (go == null) throw new InvalidOperationException("实例化高细节电鸡 prefab 失败：" + prefabPath);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one * scale;

        bool delivery = !isPlayer && variant % 4 == 0;
        string paintKey = isPlayer ? "M0Art_Paint_Graphite" : PaintVariants[variant % PaintVariants.Length];
        string shirtKey = isPlayer ? "M0Art_Cloth_White" : (delivery ? "M0Art_Cloth_Yellow" : ShirtVariants[variant % ShirtVariants.Length]);
        string helmetKey = isPlayer ? "M0Art_Helmet_LightGray" : (delivery ? "M0Art_Helmet_Yellow" : HelmetVariants[variant % HelmetVariants.Length]);
        Material paint = M0ArtWorldBuilder.Mat(paintKey);
        Material shirt = M0ArtWorldBuilder.Mat(shirtKey);
        Material helmet = M0ArtWorldBuilder.Mat(helmetKey);
        Material pants = M0ArtWorldBuilder.Mat("M0Art_Pants_Dark");
        if (paint == null || shirt == null || helmet == null || pants == null)
        {
            throw new InvalidOperationException("M0Art 变体材质缺失（先运行 M0ArtWorldBuilder 材质初始化）");
        }
        Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
        int overridden = 0;
        for (int i = 0; i < rends.Length; i++)
        {
            Renderer r = rends[i];
            if (r.sharedMaterial == null) continue;
            string mn = r.sharedMaterial.name;
            Material target = null;
            if (mn == "EBDetail_Body") target = paint;
            else if (mn == "EBDetail_Shirt") target = shirt;
            else if (mn == "EBDetail_Helmet") target = helmet;
            else if (mn == "EBDetail_Pants") target = pants;
            if (target != null)
            {
                r.sharedMaterial = target;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                overridden++;
            }
        }
        Transform box = M0ScooterAnimator.FindDeep(go.transform, "Delivery_Box");
        if (box != null) box.gameObject.SetActive(delivery);
        if (isPlayer) AttachRiderRig(go);
        Debug.Log("[M0Art] 电鸡实例 " + name + "：变体=" + (isPlayer ? "主角" : (delivery ? "外卖骑手#" + variant : "通勤#" + variant))
                  + "，车漆=" + paint.name + "，上衣=" + shirt.name + "，头盔=" + helmet.name
                  + "，材质替换=" + overridden + "，渲染器=" + rends.Length);
        return go.transform;
    }

    /// <summary>
    /// P6：主角换装高模骑手 Antony（CC BY 4.0，68 关节 Mixamo 骨架，29,722 tris）。
    ///   - 旧程序化骑手 5 个网格（Rider_Shirt/Pants/Dark_Merged/Skin/Helmet）保留在 prefab 里但 SetActive(false)（控 draw call、不破坏既有 prefab 校验）；
    ///   - 新骑手挂在 Bone_Rider 下的 RiderAntony/RiderRig：三姿态（Ride 骑行 / Push 推行 / Walk 步行）由 RiderRig 解析 IK 驱动；
    ///   - 材质转换（glTFast → URP/Lit 共享材质）在运行时 RiderRig.Bind 里做，避免把非资产 Material 写进场景。
    /// </summary>
    private static void AttachRiderRig(GameObject scooter)
    {
        const string libPath = "Assets/Resources/Characters/CharactersLibrary.asset";
        CharactersLibrary lib = AssetDatabase.LoadAssetAtPath<CharactersLibrary>(libPath);
        if (lib == null || lib.riderPrefab == null)
        {
            throw new InvalidOperationException("缺少 P6 角色资产库：" + libPath + "（先运行 CharacterPipeline.Build）");
        }
        string[] oldParts = { "Rider_Shirt", "Rider_Pants", "Rider_Dark_Merged", "Rider_Skin", "Rider_Helmet" };
        int hidden = 0;
        for (int i = 0; i < oldParts.Length; i++)
        {
            Transform old = M0ScooterAnimator.FindDeep(scooter.transform, oldParts[i]);
            if (old != null && old.gameObject.activeSelf) { old.gameObject.SetActive(false); hidden++; }
        }
        Transform riderBone = M0ScooterAnimator.FindDeep(scooter.transform, "Bone_Rider");
        Transform bodyBone = M0ScooterAnimator.FindDeep(scooter.transform, "Bone_Body");
        if (riderBone == null || bodyBone == null) throw new InvalidOperationException("电鸡 prefab 缺少 Bone_Rider / Bone_Body");

        GameObject holderGo = new GameObject("RiderAntony");
        holderGo.transform.SetParent(riderBone, false);
        GameObject inst = PrefabUtility.InstantiatePrefab(lib.riderPrefab) as GameObject;
        if (inst == null) throw new InvalidOperationException("实例化骑手 prefab 失败：" + lib.riderPrefab.name);
        inst.name = "Antony";
        inst.transform.SetParent(holderGo.transform, false);
        float s = CharactersLibrary.RiderTargetHeight / Mathf.Max(0.5f, lib.riderHeight);
        inst.transform.localScale = Vector3.one * s;
        inst.transform.localPosition = new Vector3(-lib.riderCenter.x * s, -lib.riderMinY * s, -lib.riderCenter.z * s);
        inst.transform.localRotation = Quaternion.identity;

        RiderRig rig = holderGo.AddComponent<RiderRig>();
        rig.model = inst.transform;
        rig.riderBone = riderBone;
        rig.bodyBone = bodyBone;
        Vector3 rb = riderBone.localPosition; // (0, 0.94, -0.15)
        rig.rideHolderLocalPos = new Vector3(0f, 0.03f - rb.y, -0.17f - rb.z);
        rig.pushHolderLocalPos = new Vector3(-0.24f, 0f - rb.y, 0.23f - rb.z);
        rig.walkHolderLocalPos = new Vector3(-0.62f, 0f - rb.y, 0.03f - rb.z);
        holderGo.transform.localPosition = rig.rideHolderLocalPos;

        Debug.Log("[M0Art] P6 骑手挂载：" + scooter.name + " → RiderAntony（Antony " + lib.riderTris + " tris / " + lib.riderJoints
                  + " joints，scale=" + s.ToString("0.0000", CultureInfo.InvariantCulture) + "，旧程序化骑手网格隐藏 " + hidden + " 个，holder=" + holderGo.transform.localPosition.ToString("F3") + "）");
    }

    private static Transform CreateScooterVisual(Transform parent, string name, Material body, Material dark, Material riderMat,
        Material headLightMat, bool withRider, float scale)
    {
        GameObject visualGo = new GameObject(name);
        visualGo.transform.SetParent(parent, false);
        Transform v = visualGo.transform;

        CreateBox(v, "Body", new Vector3(0f, 0.58f, 0.02f), new Vector3(0.30f, 0.28f, 1.20f) * scale, body, true);
        CreateBox(v, "Deck", new Vector3(0f, 0.34f, -0.06f), new Vector3(0.28f, 0.12f, 0.62f) * scale, dark, true);
        CreateBox(v, "Stem", new Vector3(0f, 0.84f, 0.50f), new Vector3(0.08f, 0.52f, 0.08f) * scale, dark, true);
        CreateBox(v, "Handlebar", new Vector3(0f, 1.08f, 0.50f), new Vector3(0.54f, 0.04f, 0.04f) * scale, dark, true);
        CreateBox(v, "HeadLight", new Vector3(0f, 0.80f, 0.60f), new Vector3(0.13f, 0.07f, 0.05f) * scale, headLightMat, false);
        CreateBox(v, "Tail", new Vector3(0f, 0.60f, -0.60f), new Vector3(0.18f, 0.10f, 0.04f) * scale, dark, true);

        CreateCylinder(v, "WheelFront", new Vector3(0f, 0.20f, 0.52f) * scale, 0.40f * scale, 0.10f * scale,
            Quaternion.Euler(0f, 0f, 90f), dark, true);
        CreateCylinder(v, "WheelRear", new Vector3(0f, 0.20f, -0.48f) * scale, 0.40f * scale, 0.10f * scale,
            Quaternion.Euler(0f, 0f, 90f), dark, true);

        if (withRider)
        {
            GameObject torso = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            torso.name = "RiderTorso";
            Collider tc = torso.GetComponent<Collider>();
            if (tc != null) UnityEngine.Object.DestroyImmediate(tc);
            torso.transform.SetParent(v, false);
            torso.transform.localPosition = new Vector3(0f, 1.16f, -0.10f) * scale;
            torso.transform.localScale = new Vector3(0.34f, 0.30f, 0.30f) * scale;
            ApplyMaterial(torso, riderMat, true);

            GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "RiderHead";
            Collider hc = head.GetComponent<Collider>();
            if (hc != null) UnityEngine.Object.DestroyImmediate(hc);
            head.transform.SetParent(v, false);
            head.transform.localPosition = new Vector3(0f, 1.53f, -0.04f) * scale;
            head.transform.localScale = new Vector3(0.20f, 0.22f, 0.20f) * scale;
            ApplyMaterial(head, riderMat, true);
        }

        return v;
    }

    // ======================================================================
    // AI 车流与对象池
    // ======================================================================

    private static M0TrafficPool BuildTraffic(Material body, Material dark, Material riderMat, Material headLightMat,
        Material aiA, Material aiB, System.Random rng, StringBuilder log)
    {
        GameObject poolGo = new GameObject("M0_TrafficPool");
        M0TrafficPool pool = poolGo.AddComponent<M0TrafficPool>();
        pool.targetActive = AiActiveCount;
        pool.randomSeed = Seed;
        pool.spawnZ = -10f;
        pool.spawnSpeedRangeKmh = new Vector2(12f, 22f);
        pool.laneCenterX = new float[] { NonMotorLaneCenterX - 0.45f, NonMotorLaneCenterX + 0.45f, 1.75f, -1.75f };

        // 出生车道分布（2026-12-14 调整）：原布局把 6 辆排在非机动车道同一条中心线上、间距固定 18 m，
        // 最近的 AI 在 z=18（距相机 18.6 m），62° FOV 下只占画面高度约 6.26%，显得又小又远。
        // 调整后非机动车道 6 辆（题材上电鸡主要走非机动车道），左右错开 ±0.45 m 还原并排混行，
        // 机动车道各 2 辆在画面两侧。
        // 需求 13.2 只要求「10 个 AI 电动车」，不限定车道配比。
        float[] lanes = new float[]
        {
            NonMotorLaneCenterX - 0.45f, NonMotorLaneCenterX + 0.45f,
            NonMotorLaneCenterX - 0.45f, NonMotorLaneCenterX + 0.45f,
            NonMotorLaneCenterX - 0.45f, NonMotorLaneCenterX + 0.45f,
            1.75f, 1.75f, -1.75f, -1.75f
        };

        // 纵向位置（2026-12-14 按可见性计算定）：主角在 z=4、相机在 z=-0.6、高 2.05 m，主角高 1.40 m。
        // 相机比主角头顶高 0.65 m，是越过头顶往下看，所以同车道 AI 并非被完全遮挡：
        //   距相机  6 m → 车身只露出 14%（离太近反而被挡）
        //   距相机 10 m → 露出 55%，占画面高 11.65%
        //   距相机 12 m → 露出 75%
        //   距相机 15 m 外 → 100% 可见
        // 所以最佳区间是距相机 10–20 m（z≈10–20），既不被主角挡住，又足够大。
        // 前 4 辆放在 z=11–19（距相机 11.6–19.6 m），其余沿路铺开到路口（z=100）之后。
        float[] zStarts = new float[] { 11f, 14f, 17f, 19f, 30f, 44f, 26f, 58f, 76f, 96f };

        int total = AiActiveCount + AiPoolSpare;
        for (int i = 0; i < total; i++)
        {
            bool active = i < AiActiveCount;
            float laneX = i < lanes.Length ? lanes[i] : NonMotorLaneCenterX;
            float z = i < zStarts.Length
                ? zStarts[i] + (float)rng.NextDouble() * 2f
                : 18f + i * 18f + (float)rng.NextDouble() * 6f;
            float speed = Mathf.Lerp(12f, 22f, (float)rng.NextDouble());

            GameObject aiGo = new GameObject("AI_Cruiser_" + i);
            aiGo.transform.position = new Vector3(laneX, 0f, z);
            aiGo.transform.rotation = Quaternion.identity;

            Rigidbody rb = aiGo.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;

            BoxCollider bc = aiGo.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, 0.70f, 0f);
            bc.size = new Vector3(0.72f, 1.40f, 1.90f);

            AICruiser cruiser = aiGo.AddComponent<AICruiser>();
            cruiser.laneCenterX = laneX;
            cruiser.cruiseSpeedKmh = speed;
            cruiser.roadLengthM = RoadLengthM;
            // 在尽头围挡前 2m 回收，避免运动学 AI 穿过围挡；重生在 z=-10 附近从身后进入路段。
            cruiser.recycleZ = RoadLengthM - 2f;
            cruiser.pool = pool;

            // 高细节电鸡 + 骑手：主角高级石墨灰，AI 按变体轮换车漆/衣着/头盔，每 4 辆安排 1 辆外卖骑手（黄衣黄盔+外卖箱）。
            Transform aiVisual = CreateDetailedScooterVisual(aiGo.transform, "Visual", i, false, 0.96f);
            M0ScooterAnimator aiAnim = aiVisual.GetComponent<M0ScooterAnimator>();
            if (aiAnim != null) aiAnim.Bind(null, cruiser);

            pool.Register(cruiser, active);
        }

        log.AppendLine("  \"aiActive\": " + AiActiveCount + ",");
        log.AppendLine("  \"aiPoolTotal\": " + total + ",");
        Debug.Log(string.Format("[M0] AI 已完成：{0} 活跃 + {1} 备用，对象池容量 {2}，布局在 X={3:F1}(非机动车道)、±1.75(机动车道)",
            AiActiveCount, AiPoolSpare, pool.Capacity, NonMotorLaneCenterX));

        return pool;
    }

    // ======================================================================
    // 几何工具
    // ======================================================================

    private static Transform MakeTempGroup(Transform root, string name)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(root, false);
        return go.transform;
    }

    private static int CountChildren(Transform t)
    {
        int n = 0;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform c = t.GetChild(i);
            n += 1 + CountChildren(c);
        }
        return n;
    }

    private static GameObject CreateBox(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat, bool castShadow)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        StripCollider(go);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = size;
        ApplyMaterial(go, mat, castShadow);
        RecordStaticObject(go, parent);
        return go;
    }

    private static GameObject CreateCylinder(Transform parent, string name, Vector3 localPos, float diameter, float height,
        Quaternion localRot, Material mat, bool castShadow)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        StripCollider(go);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        // Cylinder 原始高 2、直径 1：Y 轴缩放取一半高度。
        go.transform.localScale = new Vector3(diameter, height * 0.5f, diameter);
        ApplyMaterial(go, mat, castShadow);
        RecordStaticObject(go, parent);
        return go;
    }

    /// <summary>去掉内置 Collider：M0 的装饰几何不参与物理，省掉一堆无用的碰撞体。</summary>
    private static void StripCollider(GameObject go)
    {
        Collider c = go.GetComponent<Collider>();
        if (c != null) UnityEngine.Object.DestroyImmediate(c);
    }

    private static void ApplyMaterial(GameObject go, Material mat, bool castShadow)
    {
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        if (mr == null) return;
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = castShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
        mr.receiveShadows = true;
    }

    /// <summary>
    /// 把一个临时分组下的所有子网格合并成一个 Mesh 资产。
    /// 合并的意义：200m 道路的标线/护栏立柱加起来近两百个物体，不合并就是两百个 draw call。
    /// </summary>
    private static void CombineGroup(string name, Transform tempGroup, Transform finalParent, Material mat, bool castShadow, StringBuilder log)
    {
        int n = tempGroup.childCount;
        if (n == 0)
        {
            UnityEngine.Object.DestroyImmediate(tempGroup.gameObject);
            return;
        }

        CombineInstance[] combines = new CombineInstance[n];
        int valid = 0;
        for (int i = 0; i < n; i++)
        {
            Transform c = tempGroup.GetChild(i);
            MeshFilter mf = c.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            combines[valid].mesh = mf.sharedMesh;
            combines[valid].transform = c.localToWorldMatrix;
            valid++;
        }

        if (valid == 0)
        {
            UnityEngine.Object.DestroyImmediate(tempGroup.gameObject);
            return;
        }

        if (valid != n) Array.Resize(ref combines, valid);

        Mesh mesh = new Mesh();
        mesh.name = name;
        mesh.indexFormat = IndexFormat.UInt32;
        mesh.CombineMeshes(combines, true, true);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        string assetPath = MeshFolder + "/" + name + ".asset";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null) AssetDatabase.DeleteAsset(assetPath);
        AssetDatabase.CreateAsset(mesh, assetPath);
        FixMetaGuid(assetPath);

        GameObject go = new GameObject(name);
        go.transform.SetParent(finalParent, false);
        MeshFilter filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = castShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
        mr.receiveShadows = true;

        UnityEngine.Object.DestroyImmediate(tempGroup.gameObject);

        log.AppendLine(string.Format("  \"merged_{0}\": {1},", name, valid));
    }

    // ======================================================================
    // 材质工具
    // ======================================================================

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parent)) return;
        parent = parent.Replace("\\", "/");
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        string leaf = Path.GetFileName(path);
        AssetDatabase.CreateFolder(parent, leaf);
    }

    /// <summary>
    /// 团结 2022.3 的 AssetDatabase.CreateAsset 会把 .asset.meta 的 guid 写成 44 字符 Base64，
    /// 而场景里引用的是内存中的 32 位 hex（AssetDatabase.AssetPathToGUID）；重启编辑器后资产会断链
    /// （2026-12-15 实测：每次重生成场景都有 10+ 个 mesh 引用丢失）。
    /// 这里把 meta 的 guid 行改写成 AssetDatabase 给出的 hex，保证场景引用与 meta 一致。
    /// </summary>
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

        File.WriteAllText(metaPath, updated, new System.Text.UTF8Encoding(false));
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
    }

    private static Material GetOrCreateLit(string shaderName, string name, Color baseColor, float metallic, float smoothness)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            Shader sh = Shader.Find(shaderName);
            if (sh == null) sh = Shader.Find("Standard");
            m = new Material(sh);
            m.name = name;
            AssetDatabase.CreateAsset(m, path);
            FixMetaGuid(path);
        }

        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
        if (m.HasProperty("_Color")) m.SetColor("_Color", baseColor);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
        EditorUtility.SetDirty(m);
        return m;
    }

    /// <summary>URP Lit 的清漆层：湿沥青的"水膜"观感主要靠它 + 反射探针，而不是靠一张贴图。</summary>
    private static void ApplyClearCoat(Material m, float mask, float smoothness)
    {
        if (m == null || !m.HasProperty("_ClearCoatMask")) return;
        m.SetFloat("_ClearCoatMask", mask);
        if (m.HasProperty("_ClearCoatSmoothness")) m.SetFloat("_ClearCoatSmoothness", smoothness);
        m.EnableKeyword("_CLEARCOAT");
        EditorUtility.SetDirty(m);
    }

    private static void SetEmission(Material m, Color hdr)
    {
        if (m == null || !m.HasProperty("_EmissionColor")) return;
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        m.SetColor("_EmissionColor", hdr);
        EditorUtility.SetDirty(m);
    }

    // ======================================================================
    // 逐物体清单（供与 JSON 驱动的路段场景做逐项比对）
    // ======================================================================

    /// <summary>静态几何的逐物体记录（合并前的原始物体，合并后就没法逐个比了）。</summary>
    private static readonly List<string> StaticObjectDump = new List<string>();

    /// <summary>
    /// 记录一个静态物体。只有挂在 tmp_* 临时组下的才算静态几何；
    /// 主角与 AI 车流的零件也在同一个 CreateBox 里建，靠临时组名把它们排除掉。
    /// </summary>
    private static void RecordStaticObject(GameObject go, Transform parent)
    {
        if (parent == null) return;
        if (!parent.name.StartsWith("tmp_")) return;

        Vector3 p = go.transform.position;
        Vector3 s = go.transform.localScale;
        Vector3 r = go.transform.localEulerAngles;
        StaticObjectDump.Add(string.Format(CultureInfo.InvariantCulture,
            "    {{\"name\": \"{0}\", \"group\": \"{1}\", \"pos\": [{2}, {3}, {4}], \"scale\": [{5}, {6}, {7}], \"rot\": [{8}, {9}, {10}]}}",
            go.name, MapGroupName(parent.name), F(p.x), F(p.y), F(p.z), F(s.x), F(s.y), F(s.z), F(r.x), F(r.y), F(r.z)));
    }

    /// <summary>临时组名 → 材质组名（与 JSON 驱动的路段场景用同一套组名，便于逐项比对）。</summary>
    private static string MapGroupName(string tmpName)
    {
        switch (tmpName)
        {
            case "tmp_Road": return "Road";
            case "tmp_Sidewalk": return "Sidewalk";
            case "tmp_MarkingWhite": return "MarkingWhite";
            case "tmp_MarkingYellow": return "MarkingYellow";
            case "tmp_Guardrail": return "Metal";
            case "tmp_LampPole": return "Pole";
            case "tmp_LampHead": return "LampHead";
            case "tmp_BuildingA": return "BuildingA";
            case "tmp_BuildingB": return "BuildingB";
            case "tmp_BuildingC": return "BuildingC";
            default: return tmpName;
        }
    }

    private static string F(float v)
    {
        return v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>写逐物体清单到 Logs/m0-objects.json。</summary>
    private static void WriteObjectsDump()
    {
        try
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"source\": \"m0\",");
            sb.AppendLine("  \"objects\": [");
            for (int i = 0; i < StaticObjectDump.Count; i++)
            {
                sb.AppendLine(StaticObjectDump[i] + (i < StaticObjectDump.Count - 1 ? "," : ""));
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");

            string file = Path.Combine(dir, "m0-objects.json");
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            Debug.Log("[M0] 逐物体清单已写入 " + file + "（" + StaticObjectDump.Count + " 个物体）");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[M0] 写逐物体清单失败（不影响场景）：" + e.Message);
        }
    }

    // ======================================================================
    // Build Settings 与构建摘要
    // ======================================================================

    /// <summary>
    /// 场景保存后自检：m_Script 必须是 guid 引用（fileID 11500000 + guid）。
    /// Library 的 AssetDatabase 缓存脏时，AddComponent 保存会写出 {fileID: N} 本地引用，
    /// 运行时脚本丢失（2026-12-15 实测：RiderController 变成本地引用，主角不可控）。
    /// 发现本地引用返回 false，让批处理以失败退出。
    /// </summary>
    private static bool VerifySceneScriptRefs(StringBuilder log)
    {
        if (!File.Exists(SceneAssetPath))
        {
            log.AppendLine("  \"sceneLocalScriptRefs\": -1,");
            Debug.LogError("[M0] 场景自检失败：找不到 " + SceneAssetPath);
            return false;
        }
        string text = File.ReadAllText(SceneAssetPath);
        int localRefs = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"m_Script: \{fileID: (\d+)\}"))
        {
            if (m.Groups[1].Value != "11500000") localRefs++;
        }
        log.AppendLine("  \"sceneLocalScriptRefs\": " + localRefs + ",");
        if (localRefs > 0)
        {
            Debug.LogError("[M0] 场景自检失败：发现 " + localRefs + " 处本地 m_Script 引用（{fileID: N}），运行时会丢脚本；请清空 game/Library 后重建场景。");
        }
        return localRefs == 0;
    }

    private static void RegisterInBuildSettings()
    {
        List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        bool found = false;
        for (int i = 0; i < scenes.Count; i++)
        {
            if (scenes[i].path == SceneAssetPath)
            {
                // 已存在就确保它是启用状态并移到第 0 位。
                scenes[i] = new EditorBuildSettingsScene(SceneAssetPath, true);
                found = true;
                break;
            }
        }

        if (!found) scenes.Insert(0, new EditorBuildSettingsScene(SceneAssetPath, true));
        else
        {
            EditorBuildSettingsScene first = scenes[0];
            scenes[0] = new EditorBuildSettingsScene(SceneAssetPath, true);
            for (int i = 1; i < scenes.Count; i++)
            {
                if (scenes[i].path == SceneAssetPath)
                {
                    scenes[i] = new EditorBuildSettingsScene(first.path, first.enabled);
                    break;
                }
            }
        }

        EditorBuildSettings.scenes = scenes.ToArray();
        Debug.Log("[M0] 已把 " + SceneAssetPath + " 设为 Build Settings 第 0 个场景。");
    }

    private static void WriteBuildReport(StringBuilder log, System.Diagnostics.Stopwatch sw, bool saved, bool srpActive)
    {
        try
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"generatedAtUtc\": \"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\",");
            sb.AppendLine("  \"sceneAsset\": \"" + SceneAssetPath + "\",");
            sb.AppendLine("  \"saved\": " + (saved ? "true" : "false") + ",");
            sb.AppendLine("  \"srpActive\": " + (srpActive ? "true" : "false") + ",");
            sb.AppendLine("  \"roadLengthM\": " + RoadLengthM + ",");
            sb.AppendLine("  \"motorLaneWidthM\": " + MotorLaneWidthM + ",");
            sb.AppendLine("  \"nonMotorLaneWidthM\": " + NonMotorLaneWidthM + ",");
            sb.AppendLine("  \"intersectionZ\": " + IntersectionZ + ",");
            sb.AppendLine("  \"lampCount\": " + LampCount + ",");
            sb.Append(log);
            sb.AppendLine("  \"elapsedSeconds\": " + sw.Elapsed.TotalSeconds.ToString("F2"));
            sb.AppendLine("}");

            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "m0-scene-build.json");
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            Debug.Log("[M0] 构建摘要已写入 " + file);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[M0] 写构建摘要失败（不影响场景）：" + e.Message);
        }
    }
}
