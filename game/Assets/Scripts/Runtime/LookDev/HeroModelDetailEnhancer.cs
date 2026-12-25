using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using SZDQ.Characters;
using UnityEngine.Rendering;

/// <summary>
/// r9 主角电鸡与骑手高模细节增强（独立附加模块，不修改碰撞体、物理参数、载具换色与 LOD 代理逻辑）：
///   - 自动对主角 rider.visualRoot 装配（其它 NPC 电鸡不挂，确保 P8.1 帧预算 DC 不受线性放大）；
///   - 电鸡 7 项预注册细节：灯组透镜（反光碗+凸透镜+LED日行灯环+尾灯红罩）、碟刹盘（散热孔圈）+双活塞卡钳、
///     前后液压减震（镀铬内筒+外筒+三维螺旋弹簧+防尘胶圈）、左右后视镜（弯杆+关节螺母+镜壳+高反镜面）、
///     前后制动油管与线束（Catmull-Rom 样条连续圆管+铜接头）、车壳分缝与腰线镀铬条+脚踏防滑钉、
///     新国标立体牌照框+白绿牌+中文 TextMesh 字符+防盗螺丝帽；
///   - 骑手 5 项：圆润人体工学胸廓替换方块躯干（骑行服+反光条+拉链+立领）、头盔电镀深色全盔球壳面罩+下巴护颚+顶通风槽、
///     护膝护肘硬壳+绑带、握把位五指连指手套+护指壳、分层厚底运动鞋+鞋带；
///   - 运动学真实：碟盘挂轮胎节点随轮转动；卡钳/后视镜/手套挂转向骨随车头转向；车壳/车牌/骑手挂车身骨；
///   - 合并策略：按 (挂载骨骼 × 材质) 合并成单一 Mesh，所有部件同种材质共享实例。
/// 探针：传 -hd-detail-probe=&lt;dir&gt; 时自动在 City 中拍 6 张高清特写并输出 hd-model-evidence.json 后退出。
/// </summary>
public sealed class HeroModelDetailEnhancer : MonoBehaviour
{
    private const string RigRootName = "EB_HD_HeroRig";
    public static bool GlobalApplied { get; private set; }
    public static int LastTrianglesAdded { get; private set; }
    public static int LastRenderersAdded { get; private set; }
    public static Vector3 LastLampW, LastDiscW, LastPlateW, LastForkGoldMidW, LastBarCenterW;
        private static readonly Dictionary<string, Vector3> DiagAnchors = new Dictionary<string, Vector3>();
        private static Vector3 LastKneeRealL, LastKneeRealR;
    private static bool HasVisualCalib = false;
    private static bool ForceCleanRebuild = false;
    private static bool s_probeRunning = false;
    private static bool s_probeLaunched = false;
    private static Vector3 CalPalmL, CalPalmR, CalKneeL, CalKneeR, CalLamp;
        private static float LastRigPzL = 0.06f, LastRigFzL = 0.04f, LastRigPzR = 0.06f, LastRigFzR = 0.04f;
        private static Vector3 LastRigElbowCL, LastRigElbowCR;
        private static Transform LastRigHandBoneL, LastRigHandBoneR, LastRigKneeBoneL, LastRigKneeBoneR, LastRigElbowBoneL, LastRigElbowBoneR;
        private static Vector3 LastRigSeg2CL, LastRigSeg2CR, LastRigAxS1L, LastRigAxS1R, LastRigAxS2L, LastRigAxS2R, LastRigThumbCL, LastRigThumbCR, LastRigThumbAxL, LastRigThumbAxR, LastRigWristL, LastRigWristR, LastRigPalmDirL, LastRigPalmDirR;
        private static float LastRigFz2L, LastRigFz2R, LastRigSpanL, LastRigSpanR, LastRigThumbHalfL, LastRigThumbHalfR;
        private static Vector3 LastRigAnkleL, LastRigAnkleR, LastRigElbowPostL, LastRigElbowPostR, LastRigElbowUpL, LastRigElbowUpR;
        private static bool LastRigHasForeL, LastRigHasForeR;
        private static Vector3 LastRigPalmHalfAxesL, LastRigPalmHalfAxesR, LastRigSeg1AxesL, LastRigSeg1AxesR, LastRigSeg2AxesL, LastRigSeg2AxesR, LastRigSleeveDirL, LastRigSleeveDirR;
        private static float LastRigKneeHalfWL, LastRigKneeHalfWR;
        private static bool LastRigGloveL, LastRigGloveR;
        private static List<List<Vector3>> LastFingerCurvesL = new List<List<Vector3>>(), LastFingerCurvesR = new List<List<Vector3>>();
        private static List<float> LastFingerRadsL = new List<float>(), LastFingerRadsR = new List<float>();
        private static Vector3 LastThumbCurveStartL, LastThumbCurveEndL, LastThumbCurveStartR, LastThumbCurveEndR;
        private static Vector3 LastPalmShellCL, LastPalmShellCR, LastPalmShellAxL, LastPalmShellAxR, LastPalmShellUpL, LastPalmShellUpR;
        private static Vector3 LastRigPalmSeg2CL, LastRigPalmSeg2CR, LastRigPalmHalf2L, LastRigPalmHalf2R, LastRigPalmAx2L, LastRigPalmAx2R, LastRigPalmUp2L, LastRigPalmUp2R;
        private static Vector3 LastRigOBBTemp, LastRigPalmUpL, LastRigPalmUpR, LastRigSeg1UpL, LastRigSeg1UpR, LastRigSeg2UpL, LastRigSeg2UpR, LastRigThumbUpL, LastRigThumbUpStoreL, LastRigThumbUpStoreR, LastRigThumbLatStoreL, LastRigThumbLatStoreR, LastRigSleeveUpL, LastRigSleeveUpR;
        private static Vector2 LastRigSleeveHalfL, LastRigSleeveHalfR;
        private static float LastRigKneeHalfHL, LastRigKneeHalfHR;
        private static bool LastRigGloveOk = false, LastRigKneeOk = false, LastRigElbowOk = false;
        private static Vector3 LastRigPalmSegCL, LastRigPalmSegCR, LastRigFingerSegCL, LastRigFingerSegCR;
        private static Vector3 LastRigGloveAxisL, LastRigGloveAxisR, LastRigGloveUpL, LastRigGloveUpR;
        private static Vector3 LastRigKneeSurfL, LastRigKneeSurfR, LastRigKneeOutL, LastRigKneeOutR, LastRigKneeLatL, LastRigKneeLatR, LastRigKneeAxisL, LastRigKneeAxisR;
        private static float CalDistL = 0.09f, CalDistR = 0.09f;
    private static Vector3 TrueF_W, TrueR_W, TrueAxleF_W, TrueBaseGround_W;
    private static Vector3 CalFingerDirL, CalFingerDirR;
    private static bool HasSurfCalib = false;
    public static string LastTargetName { get; private set; }

    private static readonly string[] AllComponentKeys =
    {
        "lensHeadlight", "brakeDiscCaliper", "suspensionSprings", "mirrors", "brakeHoses", "bodyPanelSeamsTrim", "licensePlate3D",
        "riderTorsoSuit", "riderVisorHelmet", "riderProtectors", "riderGloves", "riderShoes"
    };

    private static Material _mChrome, _mAlloy, _mBlackPlastic, _mRubber, _mRedCaliper, _mGoldSpring, _mSpringBlue;
    private static Material _mLensGlass, _mLedWhite, _mTailRed, _mMirrorGlass, _mPlateBg, _mPlateGreen;
    private static Material _mVisor, _mReflective, _mTrimDark, _mSuitAccent, _mShoeSole;
    private static Material _mHelmetPearl;
    private static Material _mJacketFabric;
    private static Font _labelFont;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string probeDir = null;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != null && args[i].StartsWith("-hd-detail-probe=", StringComparison.Ordinal))
                probeDir = args[i].Substring("-hd-detail-probe=".Length);
        }
        GameObject go = new GameObject("[HeroModelDetailEnhancer]");
        DontDestroyOnLoad(go);
        HeroModelDetailEnhancer comp = go.AddComponent<HeroModelDetailEnhancer>();
        if (!string.IsNullOrEmpty(probeDir) && !s_probeLaunched) { s_probeLaunched = true; comp.StartCoroutine(comp.ProbeRoutine(Path.GetFullPath(probeDir))); }
    }

    private float _nextCheck;
    private Transform _appliedRoot;
    private static Dictionary<string, int> _lastPartTris = new Dictionary<string, int>();

    private void Update()
    {
        if (Time.realtimeSinceStartup < _nextCheck) return;
        _nextCheck = Time.realtimeSinceStartup + 1.5f;
        // 已装配且当前 visualRoot 下仍有高模件与标记：幂等跳过，绝不周期重刷
        if (_appliedRoot != null && _appliedRoot.Find(RigRootName) != null && HasHdParts(_appliedRoot))
        {
            GlobalApplied = true;
            return;
        }
        RiderController rider = ResolvePlayerRider();
        if (rider == null || rider.visualRoot == null) return;
        Transform vr = rider.visualRoot;
        if (vr.Find(RigRootName) != null && HasHdParts(vr))
        {
            _appliedRoot = vr;
            GlobalApplied = true;
            LastTargetName = vr.name;
            return;
        }
        // 主角 visualRoot 若切换重建或子网格尚未就绪，稍后再试
        Renderer[] rends = vr.GetComponentsInChildren<Renderer>(false);
        if (rends.Length < 4) return;
        EnsureMaterials();
        ApplyToVisualRoot(vr);
        if (vr.Find(RigRootName) != null)
        {
            _appliedRoot = vr;
            GlobalApplied = true;
            LastTargetName = vr.name;
        }
    }

    private static bool HasHdParts(Transform root)
    {
        if (root == null) return false;
        Transform[] chs = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < chs.Length; i++)
            if (chs[i] != null && chs[i].name.StartsWith("HD_Detail_Part_")) return true;
        return false;
    }

    private static RiderController ResolvePlayerRider()
    {
        RiderController[] all = FindObjectsOfType<RiderController>();
        if (all == null || all.Length == 0) return null;
        Camera cam = Camera.main;
        if (cam != null)
        {
            RiderController best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < all.Length; i++)
            {
                RiderController r = all[i];
                if (r == null || !r.gameObject.activeInHierarchy || r.visualRoot == null || !r.visualRoot.gameObject.activeInHierarchy) continue;
                Vector3 sp = cam.WorldToViewportPoint(r.transform.position + Vector3.up);
                if (sp.z <= 0.1f) continue;
                float d = (new Vector2(sp.x - 0.5f, sp.y - 0.5f)).sqrMagnitude;
                if (d < bestD) { bestD = d; best = r; }
            }
            if (best != null) return best;
        }
        for (int i = 0; i < all.Length; i++)
            if (all[i] != null && all[i].gameObject.activeInHierarchy) return all[i];
        return all[0];
    }

    private static void EnsureMaterials()
    {
        if (_mChrome != null) return;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) lit = Shader.Find("Standard");

        _mChrome = MakeMat(lit, "HD_Chrome", new Color(0.80f, 0.83f, 0.86f), 0.92f, 0.94f, Color.black);
        _mAlloy = MakeMat(lit, "HD_AlloySteel", new Color(0.56f, 0.58f, 0.61f), 0.85f, 0.78f, Color.black);
        _mBlackPlastic = MakeMat(lit, "HD_BlackSatin", new Color(0.055f, 0.058f, 0.065f), 0.05f, 0.36f, Color.black);
        _mRubber = MakeMat(lit, "HD_TireRubber", new Color(0.032f, 0.033f, 0.036f), 0.0f, 0.14f, Color.black);
        _mRedCaliper = MakeMat(lit, "HD_AnodizedRed", new Color(0.72f, 0.10f, 0.09f), 0.68f, 0.80f, new Color(0.08f, 0.01f, 0.01f));
        _mGoldSpring = MakeMat(lit, "HD_SpringGold", new Color(0.88f, 0.62f, 0.12f), 0.78f, 0.84f, Color.black);
        _mSpringBlue = MakeMat(lit, "HD_SpringRedRear", new Color(0.80f, 0.13f, 0.10f), 0.72f, 0.82f, Color.black);
        _mLensGlass = MakeMat(lit, "HD_ProjectorLens", new Color(0.74f, 0.86f, 0.96f), 0.35f, 0.98f, new Color(0.35f, 0.48f, 0.62f));
        _mLedWhite = MakeMat(lit, "HD_DRL_LedRing", new Color(0.92f, 0.97f, 1.0f), 0.1f, 0.9f, new Color(2.4f, 2.6f, 2.9f));
        _mTailRed = MakeMat(lit, "HD_TailLedLens", new Color(0.78f, 0.06f, 0.06f), 0.2f, 0.88f, new Color(1.5f, 0.08f, 0.05f));
        _mMirrorGlass = MakeMat(lit, "HD_MirrorGlass", new Color(0.86f, 0.90f, 0.94f), 0.98f, 0.99f, Color.black);
        _mPlateBg = MakeMat(lit, "HD_PlateBacking", new Color(0.93f, 0.97f, 0.94f), 0.1f, 0.65f, new Color(0.12f, 0.18f, 0.14f));
        _mPlateGreen = MakeMat(lit, "HD_PlateGreenInk", new Color(0.04f, 0.30f, 0.16f), 0.05f, 0.45f, Color.black);
        _mVisor = MakeMat(lit, "HD_VisorMirrorShield", new Color(0.05f, 0.085f, 0.13f), 0.88f, 0.97f, new Color(0.01f, 0.02f, 0.04f));
        _mReflective = MakeMat(lit, "HD_ReflectiveStrip", new Color(0.86f, 0.90f, 0.94f), 0.65f, 0.92f, new Color(0.22f, 0.25f, 0.28f));
        _mTrimDark = MakeMat(lit, "HD_PanelGapSeam", new Color(0.018f, 0.019f, 0.022f), 0.0f, 0.22f, Color.black);
        _mSuitAccent = MakeMat(lit, "HD_SuitAccent", new Color(0.10f, 0.42f, 0.52f), 0.1f, 0.48f, Color.black);
        _mShoeSole = MakeMat(lit, "HD_SneakerFoamSole", new Color(0.88f, 0.88f, 0.86f), 0.0f, 0.38f, Color.black);
        _mHelmetPearl = MakeMat(lit, "HD_HelmetPearlWhite", new Color(0.91f, 0.92f, 0.94f), 0.24f, 0.90f, Color.black);
        _mJacketFabric = MakeMat(lit, "HD_JacketFabric", new Color(0.13f, 0.145f, 0.17f), 0.02f, 0.34f, Color.black);

        _labelFont = Resources.Load<Font>("Fonts/SmileySans-Oblique");
        if (_labelFont == null) _labelFont = Resources.Load<Font>("Fonts/NotoSansSC-Regular");
    }

    private static Material MakeMat(Shader sh, string name, Color col, float metallic, float smoothness, Color emission)
    {
        Material m = new Material(sh);
        m.name = name;
        m.color = col;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
        if (m.HasProperty("_Color")) m.SetColor("_Color", col);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
        if (emission.maxColorComponent > 0.001f)
        {
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission);
        }
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
        m.enableInstancing = true;
        return m;
    }

    private sealed class Builder
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<Vector3> n = new List<Vector3>();
        public readonly List<int> t = new List<int>();
        public int vertCount { get { return v.Count; } }

        public void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            Vector3 nn = Vector3.Cross(b - a, c - a).normalized;
            n.Add(nn); n.Add(nn); n.Add(nn);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Tri(a, b, c); Tri(a, c, d);
        }

        // 平滑径向法线的圆台/圆柱
        public void Cyl(Vector3 p0, Vector3 p1, float r0, float r1, int sides, bool cap)
        {
            Vector3 axis = p1 - p0;
            float len = axis.magnitude;
            if (len < 1e-5f) return;
            Vector3 dir = axis / len;
            Vector3 refUp = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
            Vector3 ux = Vector3.Cross(dir, refUp).normalized;
            Vector3 uz = Vector3.Cross(ux, dir).normalized;
            for (int i = 0; i < sides; i++)
            {
                float a0 = (float)(i * Math.PI * 2.0 / sides);
                float a1 = (float)((i + 1) * Math.PI * 2.0 / sides);
                Vector3 d0 = ux * Mathf.Cos(a0) + uz * Mathf.Sin(a0);
                Vector3 d1 = ux * Mathf.Cos(a1) + uz * Mathf.Sin(a1);
                Vector3 q0 = p0 + d0 * r0, q1 = p0 + d1 * r0;
                Vector3 q2 = p1 + d1 * r1, q3 = p1 + d0 * r1;
                int idx = v.Count;
                v.Add(q0); v.Add(q1); v.Add(q2); v.Add(q3);
                n.Add(d0); n.Add(d1); n.Add(d1); n.Add(d0);
                t.Add(idx); t.Add(idx + 2); t.Add(idx + 1);
                t.Add(idx); t.Add(idx + 3); t.Add(idx + 2);
                if (cap)
                {
                    Tri(p0, q1, q0);
                    Tri(p1, q3, q2);
                }
            }
        }

        // 圆环管 Torus
        public void Torus(Vector3 center, Vector3 axis, float majorR, float minorR, int majorSeg, int minorSeg)
        {
            axis.Normalize();
            Vector3 refUp = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
            Vector3 ux = Vector3.Cross(axis, refUp).normalized;
            Vector3 uz = Vector3.Cross(ux, axis).normalized;
            for (int i = 0; i < majorSeg; i++)
            {
                float t0 = (float)(i * Math.PI * 2.0 / majorSeg), t1 = (float)((i + 1) * Math.PI * 2.0 / majorSeg);
                for (int j = 0; j < minorSeg; j++)
                {
                    float p0 = (float)(j * Math.PI * 2.0 / minorSeg), p1 = (float)((j + 1) * Math.PI * 2.0 / minorSeg);
                    Vector3 a = TorusPt(center, ux, uz, axis, majorR, minorR, t0, p0);
                    Vector3 b = TorusPt(center, ux, uz, axis, majorR, minorR, t1, p0);
                    Vector3 c = TorusPt(center, ux, uz, axis, majorR, minorR, t1, p1);
                    Vector3 d = TorusPt(center, ux, uz, axis, majorR, minorR, t0, p1);
                    Quad(a, d, c, b);
                }
            }
        }

        private static Vector3 TorusPt(Vector3 center, Vector3 ux, Vector3 uz, Vector3 axis, float R, float r, float tt, float pp)
        {
            Vector3 radial = ux * Mathf.Cos(tt) + uz * Mathf.Sin(tt);
            return center + radial * (R + r * Mathf.Cos(pp)) + axis * (r * Mathf.Sin(pp));
        }

        // 沿轴线的真实三维螺旋弹簧
        public void Helix(Vector3 p0, Vector3 p1, float coilR, float wireR, float turns, int segsPerTurn)
        {
            Vector3 axis = p1 - p0;
            float len = axis.magnitude;
            if (len < 1e-4f) return;
            Vector3 dir = axis / len;
            Vector3 refUp = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
            Vector3 ux = Vector3.Cross(dir, refUp).normalized;
            Vector3 uz = Vector3.Cross(ux, dir).normalized;
            int steps = Mathf.Max(12, Mathf.RoundToInt(turns * segsPerTurn));
            List<Vector3> pts = new List<Vector3>(steps + 1);
            for (int i = 0; i <= steps; i++)
            {
                float s = (float)i / steps;
                float ang = s * turns * (float)Math.PI * 2f;
                pts.Add(p0 + dir * (len * s) + (ux * Mathf.Cos(ang) + uz * Mathf.Sin(ang)) * coilR);
            }
            Tube(pts, wireR, 8);
        }

        // 沿折线/曲线点列的连续圆管（平行标架防翻转）
        public void Tube(List<Vector3> pts, float radius, int sides)
        {
            if (pts == null || pts.Count < 2) return;
            Vector3 prevU = Vector3.right;
            List<Vector3[]> rings = new List<Vector3[]>();
            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 tan = (i == 0 ? pts[1] - pts[0] : (i == pts.Count - 1 ? pts[i] - pts[i - 1] : pts[i + 1] - pts[i - 1])).normalized;
                if (tan.sqrMagnitude < 1e-8f) tan = Vector3.forward;
                Vector3 u = prevU - tan * Vector3.Dot(prevU, tan);
                if (u.sqrMagnitude < 1e-6f) u = Vector3.Cross(tan, Vector3.up).normalized;
                u.Normalize();
                prevU = u;
                Vector3 w = Vector3.Cross(tan, u).normalized;
                Vector3[] ring = new Vector3[sides];
                for (int j = 0; j < sides; j++)
                {
                    float a = (float)(j * Math.PI * 2.0 / sides);
                    ring[j] = pts[i] + (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * radius;
                }
                rings.Add(ring);
            }
            for (int i = 0; i + 1 < rings.Count; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    int jn = (j + 1) % sides;
                    Quad(rings[i][j], rings[i + 1][j], rings[i + 1][jn], rings[i][jn]);
                }
            }
        }

        // 超椭圆多截面圆润 Loft（用于胸廓、护具壳、手套、鞋底、镜壳）
        // ringsY: 距 baseCenter 的 y 偏移列表；scaleU/scaleV: 各层宽高缩放系数；底部与顶部自动封口
        public void RoundedStack(Vector3 baseCenter, Quaternion rot, float w, float h, float d, float[] levels, float[] su, float[] sv, float squareness)
        {
            int nLev = levels.Length;
            int sides = 16;
            Vector3 upAxis = rot * Vector3.up, rightAxis = rot * Vector3.right, fwdAxis = rot * Vector3.forward;
            List<Vector3[]> rings = new List<Vector3[]>();
            for (int r = 0; r < nLev; r++)
            {
                Vector3[] ring = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float ang = (float)(i * Math.PI * 2.0 / sides);
                    float cx = Mathf.Cos(ang), sz = Mathf.Sin(ang);
                    float ex = Mathf.Sign(cx) * Mathf.Pow(Mathf.Abs(cx), squareness);
                    float ez = Mathf.Sign(sz) * Mathf.Pow(Mathf.Abs(sz), squareness);
                    Vector3 localOff = new Vector3(ex * w * 0.5f * su[r], levels[r] * h, ez * d * 0.5f * sv[r]);
                    ring[i] = baseCenter + rightAxis * localOff.x + upAxis * localOff.y + fwdAxis * localOff.z;
                }
                rings.Add(ring);
            }
            for (int r = 0; r + 1 < rings.Count; r++)
            {
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    Quad(rings[r][i], rings[r + 1][i], rings[r + 1][j], rings[r][j]);
                }
            }
            // 上下封口（扇形）
            Vector3 botC = Vector3.zero, topC = Vector3.zero;
            for (int i = 0; i < sides; i++) { botC += rings[0][i]; topC += rings[rings.Count - 1][i]; }
            botC /= sides; topC /= sides;
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                Tri(botC, rings[0][i], rings[0][j]);
                Tri(topC, rings[rings.Count - 1][j], rings[rings.Count - 1][i]);
            }
        }

        // 球冠护目面罩（有厚度双层壳，外表面+内表面+边缘包边），朝向 localForward
        public void VisorShell(Vector3 center, Vector3 radii, Quaternion rot, float yawHalfDeg, float pitchMinDeg, float pitchMaxDeg, float thickness)
        {
            int ny = 14, np = 6;
            Quaternion yawBase = rot;
            Vector3 P(float yawDeg, float pitchDeg, float scaleR)
            {
                float ya = yawDeg * Mathf.Deg2Rad, pa = pitchDeg * Mathf.Deg2Rad;
                Vector3 local = new Vector3(Mathf.Sin(ya) * Mathf.Cos(pa) * radii.x, Mathf.Sin(pa) * radii.y, Mathf.Cos(ya) * Mathf.Cos(pa) * radii.z) * scaleR;
                return center + yawBase * local;
            }
            for (int iy = 0; iy < ny; iy++)
            {
                float y0 = Mathf.Lerp(-yawHalfDeg, yawHalfDeg, (float)iy / ny);
                float y1 = Mathf.Lerp(-yawHalfDeg, yawHalfDeg, (float)(iy + 1) / ny);
                for (int ip = 0; ip < np; ip++)
                {
                    float p0 = Mathf.Lerp(pitchMinDeg, pitchMaxDeg, (float)ip / np);
                    float p1 = Mathf.Lerp(pitchMinDeg, pitchMaxDeg, (float)(ip + 1) / np);
                    // 外表面（法线朝外）
                    QuadOut(P(y0, p0, 1f), P(y1, p0, 1f), P(y1, p1, 1f), P(y0, p1, 1f), center);
                    // 内表面（法线朝内）
                    Vector3 q0 = P(y0, p0, 1f) - (P(y0, p0, 1f) - center).normalized * thickness;
                    Vector3 q1 = P(y1, p0, 1f) - (P(y1, p0, 1f) - center).normalized * thickness;
                    Vector3 q2 = P(y1, p1, 1f) - (P(y1, p1, 1f) - center).normalized * thickness;
                    Vector3 q3 = P(y0, p1, 1f) - (P(y0, p1, 1f) - center).normalized * thickness;
                    QuadOut(q0, q3, q2, q1, center + (center - q0));
                    // 四周边框厚度封口
                    if (iy == 0 || iy == ny - 1 || ip == 0 || ip == np - 1)
                    {
                        if (ip == 0) QuadOut(P(y0, p0, 1f), q0, q1, P(y1, p0, 1f), P(y0, p0 - 20f, 1f));
                        if (ip == np - 1) QuadOut(P(y0, p1, 1f), P(y1, p1, 1f), q2, q3, P(y0, p1 + 20f, 1f));
                        if (iy == 0) QuadOut(P(y0, p0, 1f), P(y0, p1, 1f), q3, q0, center + yawBase * (Vector3.right * -radii.x));
                        if (iy == ny - 1) QuadOut(P(y1, p0, 1f), q1, q2, P(y1, p1, 1f), center + yawBase * (Vector3.right * radii.x));
                    }
                }
            }
        }

        private void QuadOut(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outwardRefPoint)
        {
            Vector3 mid = (a + b + c + d) * 0.25f;
            Vector3 normal = Vector3.Cross(b - a, c - a);
            Vector3 outwardDir = outwardRefPoint - mid;
            // 若 outwardRefPoint 指的是内部参考点（如 center），outwardDir 会指向内，需翻转判定
            if (normal.sqrMagnitude < 1e-12f) return;
            // 传入约定：outwardRefPoint 为外侧目标点，法线指向 (outwardRefPoint - mid) 同侧为外
            if (Vector3.Dot(normal, outwardDir) < 0f) Quad(d, c, b, a);
            else Quad(a, b, c, d);
        }

    }

    // ==================================================================
    // r9e 高模主体：全部围绕 RiderRig.BoneOf 真实骨骼与真实轮胎/转向锚点在世界空间建模，
    // 再精确转换到目标骨骼局部空间挂接（非uniform缩放同样由矩阵逆变换精确还原）。
    // ==================================================================

    private static readonly string[] AllKeys = new string[]
    {
        "lensHeadlight", "brakeDiscCaliper", "suspensionSprings", "mirrors", "brakeHoses", "bodyPanelSeamsTrim",
        "licensePlate3D", "riderTorsoSuit", "riderVisorHelmet", "riderProtectors", "riderGloves", "riderShoes"
    };
    private static readonly Dictionary<string, string> _lastBoneDiag = new Dictionary<string, string>();

    private sealed class GroupMesh
    {
        public Transform bone;
        public Material mat;
        public readonly Builder b = new Builder();
    }

    private static readonly Dictionary<string, GroupMesh> _groups = new Dictionary<string, GroupMesh>();

    private static int TotalTrisNow()
    {
        int sum = 0;
        foreach (KeyValuePair<string, GroupMesh> kv in _groups) sum += kv.Value.b.t.Count / 3;
        return sum;
    }

    private static Builder G(Transform bone, Material mat)
    {
        if (bone == null) bone = null;
        string ck = (bone != null ? bone.GetInstanceID().ToString() : "root") + "_" + mat.GetInstanceID().ToString();
        GroupMesh gm;
        if (!_groups.TryGetValue(ck, out gm))
        {
            gm = new GroupMesh { bone = bone, mat = mat };
            _groups[ck] = gm;
        }
        return gm.b;
    }

    private static Transform BOf(RiderRig rr, Transform vr, string key, string fallbackName)
    {
        Transform t = rr != null ? rr.BoneOf(key) : null;
        if (t == null && !string.IsNullOrEmpty(fallbackName)) t = FindDeep(vr, fallbackName);
        return t;
    }

    private static Vector3 POf(Transform t, Vector3 fallback)
    {
        return t != null ? t.position : fallback;
    }

    // 在包装层实现解析法线平滑椭球，直接写 Builder 的 v/n/t 索引缓冲，高光圆润无棱面
    // Superellipsoid rounded box (squareness < 1 bulges corners so convex OBB points are NEVER cut by corners)
    private static Vector3 handAxFallback(Vector3 a, Vector3 b) { Vector3 d = b - a; return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward; }
    private static void SuperEllipsoidBox(Builder b, Vector3 center, Vector3 radii, Quaternion rot, float sq, int segU, int segV)
    {
        int baseIdx = b.v.Count;
        for (int iv = 0; iv <= segV; iv++)
        {
            float v = (float)(iv * Math.PI / segV);
            float sv = Mathf.Sin(v), cv = Mathf.Cos(v);
            float cvS = Mathf.Sign(cv) * Mathf.Pow(Mathf.Abs(cv), sq);
            for (int iu = 0; iu <= segU; iu++)
            {
                float u = (float)(iu * 2.0 * Math.PI / segU);
                float cu = Mathf.Cos(u), su = Mathf.Sin(u);
                float lx = sv * Mathf.Sign(cu) * Mathf.Pow(Mathf.Abs(cu), sq);
                float lz = sv * Mathf.Sign(su) * Mathf.Pow(Mathf.Abs(su), sq);
                Vector3 local = new Vector3(lx * radii.x, cvS * radii.y, lz * radii.z);
                Vector3 nLocal = new Vector3(lx / Mathf.Max(0.0001f, radii.x), cvS / Mathf.Max(0.0001f, radii.y), lz / Mathf.Max(0.0001f, radii.z)).normalized;
                b.v.Add(center + rot * local);
                b.n.Add((rot * nLocal).normalized);
            }
        }
        int row = segU + 1;
        for (int iv = 0; iv < segV; iv++)
        {
            for (int iu = 0; iu < segU; iu++)
            {
                int a = baseIdx + iv * row + iu;
                int b2 = a + 1, c = a + row, d = c + 1;
                b.t.Add(a); b.t.Add(c); b.t.Add(b2);
                b.t.Add(b2); b.t.Add(c); b.t.Add(d);
            }
        }
    }

    private static void SmoothEllipsoid(Builder b, Vector3 center, Vector3 radii, Quaternion rot, int segU, int segV)
    {
        int baseIdx = b.v.Count;
        for (int iv = 0; iv <= segV; iv++)
        {
            float v = (float)(iv * Math.PI / segV);
            float sv = Mathf.Sin(v), cv = Mathf.Cos(v);
            for (int iu = 0; iu <= segU; iu++)
            {
                float u = (float)(iu * 2.0 * Math.PI / segU);
                float lx = sv * Mathf.Cos(u), ly = cv, lz = sv * Mathf.Sin(u);
                Vector3 local = new Vector3(lx * radii.x, ly * radii.y, lz * radii.z);
                Vector3 nLocal = new Vector3(
                    lx / Mathf.Max(0.0001f, radii.x),
                    ly / Mathf.Max(0.0001f, radii.y),
                    lz / Mathf.Max(0.0001f, radii.z)).normalized;
                b.v.Add(center + rot * local);
                b.n.Add((rot * nLocal).normalized);
            }
        }
        int row = segU + 1;
        for (int iv = 0; iv < segV; iv++)
        {
            for (int iu = 0; iu < segU; iu++)
            {
                int a = baseIdx + iv * row + iu;
                int b2 = a + 1, c = a + row, d = c + 1;
                b.t.Add(a); b.t.Add(c); b.t.Add(b2);
                b.t.Add(b2); b.t.Add(c); b.t.Add(d);
            }
        }
    }

    private static List<Vector3> SmoothCurve(List<Vector3> ctrl, int subdiv)
    {
        List<Vector3> outp = new List<Vector3>();
        if (ctrl == null || ctrl.Count == 0) return outp;
        if (ctrl.Count == 1) { for (int i = 0; i < 8; i++) outp.Add(ctrl[0]); return outp; }
        for (int i = 0; i < ctrl.Count - 1; i++)
        {
            Vector3 p0 = ctrl[Mathf.Max(0, i - 1)];
            Vector3 p1 = ctrl[i];
            Vector3 p2 = ctrl[i + 1];
            Vector3 p3 = ctrl[Mathf.Min(ctrl.Count - 1, i + 2)];
            for (int j = 0; j < subdiv; j++)
            {
                float t = (float)j / subdiv;
                float t2 = t * t, t3 = t2 * t;
                Vector3 pt = 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
                outp.Add(pt);
            }
        }
        outp.Add(ctrl[ctrl.Count - 1]);
        return outp;
    }

    private static void CurveTube(Builder b, List<Vector3> ctrl, float radius, int sides)
    {
        List<Vector3> pts = SmoothCurve(ctrl, 5);
        if (pts.Count >= 2) b.Tube(pts, radius, sides);
    }

    // Integrated smooth-normals closed capsule tube along a curve (single continuous mesh, zero overlap, zero flat-shading facets)
    private static void SmoothCapsuleTube(Builder b, List<Vector3> ctrl, float radius, int sides)
    {
        if (ctrl == null || ctrl.Count < 2 || radius <= 1e-4f) return;
        List<Vector3> sp = SmoothCurve(ctrl, 8);
        if (sp.Count < 2) return;

        // Uniform arc-length resampling for even spacing (no ring bunching)
        float[] cum = new float[sp.Count];
        for (int i = 1; i < sp.Count; i++) cum[i] = cum[i - 1] + Vector3.Distance(sp[i - 1], sp[i]);
        float total = cum[cum.Length - 1];
        if (total < 1e-4f) return;
        const int bodyN = 24;
        List<Vector3> cb = new List<Vector3>(bodyN);
        for (int i = 0; i < bodyN; i++)
        {
            float target = total * i / (bodyN - 1);
            int seg = 0;
            while (seg < cum.Length - 2 && cum[seg + 1] < target) seg++;
            float segLen = Mathf.Max(1e-6f, cum[seg + 1] - cum[seg]);
            float f = Mathf.Clamp01((target - cum[seg]) / segLen);
            cb.Add(Vector3.Lerp(sp[seg], sp[seg + 1], f));
        }

        // Parallel-transport frames along body centers
        Vector3[] bTan = new Vector3[bodyN], bU = new Vector3[bodyN], bW = new Vector3[bodyN];
        for (int i = 0; i < bodyN; i++)
        {
            Vector3 t0 = i == 0 ? (cb[1] - cb[0]) : (i == bodyN - 1 ? (cb[i] - cb[i - 1]) : (cb[i + 1] - cb[i - 1]));
            bTan[i] = t0.sqrMagnitude > 1e-10f ? t0.normalized : Vector3.forward;
        }
        Vector3 refUp = Mathf.Abs(Vector3.Dot(bTan[0], Vector3.up)) > 0.9f ? Vector3.right : Vector3.up;
        Vector3 u0 = (refUp - bTan[0] * Vector3.Dot(refUp, bTan[0])).normalized;
        bU[0] = u0; bW[0] = Vector3.Cross(bTan[0], u0).normalized;
        for (int i = 1; i < bodyN; i++)
        {
            Vector3 uu = (bU[i - 1] - bTan[i] * Vector3.Dot(bU[i - 1], bTan[i]));
            if (uu.sqrMagnitude < 1e-8f) uu = Vector3.Cross(bTan[i], Vector3.up);
            uu.Normalize(); bU[i] = uu; bW[i] = Vector3.Cross(bTan[i], uu).normalized;
        }

        // Build ring list: (center, u, w, tan, ringRadius, axialSinForNormal, capSign)
        List<Vector3> rC = new List<Vector3>(); List<Vector3> rU = new List<Vector3>(); List<Vector3> rW = new List<Vector3>();
        List<Vector3> rT = new List<Vector3>(); List<float> rRad = new List<float>(); List<float> rAx = new List<float>();
        const int capSeg = 6;
        // Start hemisphere cap rings (from near pole to equator, excluding equator itself which is body index 0)
        for (int j = 1; j < capSeg; j++)
        {
            float alpha = (float)(j * Math.PI * 0.5 / capSeg);
            rC.Add(cb[0] - bTan[0] * (radius * Mathf.Sin(alpha)));
            rU.Add(bU[0]); rW.Add(bW[0]); rT.Add(bTan[0]);
            rRad.Add(radius * Mathf.Cos(alpha)); rAx.Add(-Mathf.Sin(alpha)); // normal axial component along tan
        }
        // Body rings
        for (int i = 0; i < bodyN; i++)
        {
            rC.Add(cb[i]); rU.Add(bU[i]); rW.Add(bW[i]); rT.Add(bTan[i]);
            rRad.Add(radius); rAx.Add(0f);
        }
        // End hemisphere cap rings
        int li = bodyN - 1;
        for (int j = 1; j < capSeg; j++)
        {
            float alpha = (float)(j * Math.PI * 0.5 / capSeg);
            rC.Add(cb[li] + bTan[li] * (radius * Mathf.Sin(alpha)));
            rU.Add(bU[li]); rW.Add(bW[li]); rT.Add(bTan[li]);
            rRad.Add(radius * Mathf.Cos(alpha)); rAx.Add(Mathf.Sin(alpha));
        }

        int baseV = b.v.Count;
        // Start pole vertex
        b.v.Add(cb[0] - bTan[0] * radius); b.n.Add(-bTan[0]);
        int numRings = rC.Count;
        for (int i = 0; i < numRings; i++)
        {
            for (int j = 0; j < sides; j++)
            {
                float th = (float)(j * 2.0 * Math.PI / sides);
                Vector3 radial = rU[i] * Mathf.Cos(th) + rW[i] * Mathf.Sin(th);
                b.v.Add(rC[i] + radial * rRad[i]);
                Vector3 nrm = (radial * Mathf.Cos(Mathf.Asin(Mathf.Clamp(rAx[i], -1f, 1f))) + rT[i] * rAx[i]).normalized;
                b.n.Add(nrm);
            }
        }
        int endPoleIdx = b.v.Count;
        b.v.Add(cb[li] + bTan[li] * radius); b.n.Add(bTan[li]);

        // Indices: ring 0 attaches to start pole
        int firstRing = baseV + 1;
        for (int j = 0; j < sides; j++)
        {
            int jn = (j + 1) % sides;
            b.t.Add(baseV); b.t.Add(firstRing + jn); b.t.Add(firstRing + j);
        }
        for (int i = 0; i + 1 < numRings; i++)
        {
            int rA = baseV + 1 + i * sides;
            int rB = rA + sides;
            for (int j = 0; j < sides; j++)
            {
                int jn = (j + 1) % sides;
                b.t.Add(rA + j); b.t.Add(rA + jn); b.t.Add(rB + j);
                b.t.Add(rA + jn); b.t.Add(rB + jn); b.t.Add(rB + j);
            }
        }
        int lastRing = baseV + 1 + (numRings - 1) * sides;
        for (int j = 0; j < sides; j++)
        {
            int jn = (j + 1) % sides;
            b.t.Add(lastRing + j); b.t.Add(endPoleIdx); b.t.Add(lastRing + jn);
        }
    }

    // 有向长方体（用 RoundedStack 画保证封口与外表面绕序）
    private static void RBox(Builder b, Vector3 center, Vector3 axR, Vector3 axU, Vector3 size)
    {
        axR.Normalize(); axU.Normalize();
        Vector3 axF = Vector3.Cross(axR, axU).normalized;
        Quaternion rot = Quaternion.LookRotation(axF, axU);
        Vector3 baseC = center - axU * (size.y * 0.5f);
        b.RoundedStack(baseC, rot, size.x, size.y, size.z, new float[] { 0f, 0.5f, 1f }, new float[] { 1f, 1f, 1f }, new float[] { 1f, 1f, 1f }, 0.62f);
    }

    // 镂空碟刹外摩擦环（带厚度环片）
    private static void Annulus(Builder b, Vector3 center, Vector3 normalAxis, float rIn, float rOut, float halfThick, int seg)
    {
        Vector3 ax = normalAxis.normalized;
        Vector3 refUp = Mathf.Abs(Vector3.Dot(ax, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
        Vector3 ux = Vector3.Cross(ax, refUp).normalized;
        Vector3 uz = Vector3.Cross(ux, ax).normalized;
        for (int i = 0; i < seg; i++)
        {
            float a0 = (float)(i * Math.PI * 2.0 / seg), a1 = (float)((i + 1) * Math.PI * 2.0 / seg);
            Vector3 d0 = ux * Mathf.Cos(a0) + uz * Mathf.Sin(a0);
            Vector3 d1 = ux * Mathf.Cos(a1) + uz * Mathf.Sin(a1);
            Vector3 o0t = center + d0 * rOut + ax * halfThick, o1t = center + d1 * rOut + ax * halfThick;
            Vector3 i0t = center + d0 * rIn + ax * halfThick, i1t = center + d1 * rIn + ax * halfThick;
            Vector3 o0b = center + d0 * rOut - ax * halfThick, o1b = center + d1 * rOut - ax * halfThick;
            Vector3 i0b = center + d0 * rIn - ax * halfThick, i1b = center + d1 * rIn - ax * halfThick;
            b.Quad(i0t, o0t, o1t, i1t);
            b.Quad(i0b, i1b, o1b, o0b);
            b.Quad(o0t, o0b, o1b, o1t);
            b.Quad(i0t, i1t, i1b, i0b);
        }
    }

    private static Bounds WorldBoundsInAxes(Renderer r, Vector3 originW, Vector3 R, Vector3 F)
    {
        Bounds bb = r.bounds;
        Vector3 c = bb.center - originW;
        Vector3 e = bb.extents;
        float minU = float.MaxValue, maxU = float.MinValue, minY = float.MaxValue, maxY = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            float u = Vector3.Dot(p, R), y = p.y, v = Vector3.Dot(p, F);
            if (u < minU) minU = u; if (u > maxU) maxU = u;
            if (y < minY) minY = y; if (y > maxY) maxY = y;
            if (v < minV) minV = v; if (v > maxV) maxV = v;
        }
        Vector3 mn = originW + R * minU + Vector3.up * minY + F * minV;
        Vector3 mx = originW + R * maxU + Vector3.up * maxY + F * maxV;
        return new Bounds((mn + mx) * 0.5f, mx - mn);
    }

    // 用蒙皮网格当前帧真实烘焙顶点 + 骨骼权重，测量绑定在某根骨骼上的皮肤点云（世界坐标），彻底不猜骨骼 pivot 位置
    private static bool GetBoneSkinCloud(Transform anyRiderRoot, Transform bone, out Vector3 center, out Vector3 pMin, out Vector3 pMax, out List<Vector3> cloud)
    {
        center = Vector3.zero; pMin = Vector3.zero; pMax = Vector3.zero; cloud = new List<Vector3>();
        if (bone == null || anyRiderRoot == null) return false;
        SkinnedMeshRenderer[] smrs = anyRiderRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        if (smrs == null || smrs.Length == 0) smrs = UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>(true);
        SkinnedMeshRenderer best = null;
        for (int i = 0; i < smrs.Length; i++)
        {
            if (smrs[i] == null || smrs[i].sharedMesh == null || smrs[i].bones == null) continue;
            if (best == null || smrs[i].bones.Length > best.bones.Length) best = smrs[i];
        }
        if (best == null) return false;
        int bIdx = -1;
        for (int i = 0; i < best.bones.Length; i++) if (best.bones[i] == bone) { bIdx = i; break; }
        if (bIdx < 0)
        {
            for (int i = 0; i < best.bones.Length; i++) if (best.bones[i] != null && best.bones[i].name == bone.name) { bIdx = i; break; }
        }
        if (bIdx < 0)
        {
            float bestD = 0.025f;
            for (int i = 0; i < best.bones.Length; i++)
            {
                if (best.bones[i] == null) continue;
                float d = Vector3.Distance(best.bones[i].position, bone.position);
                if (d < bestD) { bestD = d; bIdx = i; }
            }
        }
        if (bIdx < 0) return false;

        Mesh baked = new Mesh();
        best.BakeMesh(baked);
        Vector3[] verts = baked.vertices;
        BoneWeight[] bws = best.sharedMesh.boneWeights;
        Matrix4x4 l2w = best.transform.localToWorldMatrix;
        Vector3 boneW = bone.position;
        Vector3 avgRaw = Vector3.zero, avgL2W = Vector3.zero;
        int sampleN = Mathf.Min(verts.Length, 512);
        for (int si = 0; si < sampleN; si++) { avgRaw += verts[si]; avgL2W += l2w.MultiplyPoint3x4(verts[si]); }
        avgRaw /= Mathf.Max(1, sampleN); avgL2W /= Mathf.Max(1, sampleN);
        bool useL2W = Vector3.Distance(avgL2W, boneW) <= Vector3.Distance(avgRaw, boneW);

        List<Vector3> allPts = new List<Vector3>();
        Vector3 sum = Vector3.zero;
        if (bws != null && bws.Length == verts.Length)
        {
            for (int i = 0; i < verts.Length; i++)
            {
                BoneWeight bw = bws[i];
                float w = bw.boneIndex0 == bIdx ? bw.weight0 : 0f;
                if (bw.boneIndex1 == bIdx) w += bw.weight1;
                if (bw.boneIndex2 == bIdx) w += bw.weight2;
                if (bw.boneIndex3 == bIdx) w += bw.weight3;
                if (w < 0.45f) continue;
                Vector3 wp = useL2W ? l2w.MultiplyPoint3x4(verts[i]) : verts[i];
                if (Vector3.Distance(wp, boneW) > 0.32f) continue; // 合理性保险：皮肤顶点不可能离所属骨骼 pivot 超过 32cm
                allPts.Add(wp); sum += wp;
            }
        }
        UnityEngine.Object.Destroy(baked);
        if (allPts.Count < 8) return false;
        center = sum / allPts.Count;
        pMin = center; pMax = center;
        for (int i = 0; i < allPts.Count; i++) { pMin = Vector3.Min(pMin, allPts[i]); pMax = Vector3.Max(pMax, allPts[i]); }
        cloud = allPts;
        return true;
    }

    // 取点云中沿指定方向投影落在末端比例区间的子集中心（用于在腿/臂点云里精确找膝盖或肘部位置）
    private static Vector3 SubsetEndCenter(List<Vector3> cloud, Vector3 dirUnit, float lowFrac, float highFrac, Vector3 fallback)
    {
        if (cloud == null || cloud.Count < 8) return fallback;
        float[] proj = new float[cloud.Count];
        for (int i = 0; i < cloud.Count; i++) proj[i] = Vector3.Dot(cloud[i], dirUnit);
        float[] sorted = (float[])proj.Clone();
        System.Array.Sort(sorted);
        float lo = sorted[Mathf.Clamp(Mathf.FloorToInt(sorted.Length * lowFrac), 0, sorted.Length - 1)];
        float hi = sorted[Mathf.Clamp(Mathf.FloorToInt(sorted.Length * highFrac), 0, sorted.Length - 1)];
        Vector3 s = Vector3.zero; int n = 0;
        for (int i = 0; i < cloud.Count; i++)
        {
            if (proj[i] >= lo && proj[i] <= hi + 1e-5f) { s += cloud[i]; n++; }
        }
        return n > 0 ? s / n : fallback;
    }

    // 从点云中取距离 refP 落在 [dMin, dMax] 的点平均；或取距离 refP 最远的 topFrac 比例点平均
    private static Vector3 PointsFarthestFrom(List<Vector3> cl, Vector3 refP, float topFrac, Vector3 fallback)
    {
        if (cl == null || cl.Count < 8) return fallback;
        float[] d = new float[cl.Count];
        for (int i = 0; i < cl.Count; i++) d[i] = Vector3.Distance(cl[i], refP);
        float[] sd = (float[])d.Clone(); System.Array.Sort(sd);
        int loIdx = Mathf.Clamp(Mathf.FloorToInt(sd.Length * (1f - topFrac)), 0, sd.Length - 1);
        float thr = sd[loIdx];
        Vector3 s = Vector3.zero; int n = 0;
        for (int i = 0; i < cl.Count; i++) if (d[i] >= thr - 1e-5f) { s += cl[i]; n++; }
        return n > 0 ? s / n : fallback;
    }

    private static Vector3 PointsBandFrom(List<Vector3> cl, Vector3 refP, float dMin, float dMax, Vector3 fallback, out List<Vector3> subset)
    {
        subset = new List<Vector3>();
        if (cl == null || cl.Count < 8) return fallback;
        Vector3 s = Vector3.zero;
        for (int i = 0; i < cl.Count; i++)
        {
            float d = Vector3.Distance(cl[i], refP);
            if (d >= dMin && d <= dMax) { subset.Add(cl[i]); s += cl[i]; }
        }
        return subset.Count >= 6 ? s / subset.Count : fallback;
    }

    // 直接读取主角真实可见的静态合并网格（Rider_Dark_Merged / Rider_Shirt / Rider_Pants）的世界顶点云
    private static List<Vector3> GetStaticMeshWorldPoints(Transform root, string[] nameKeys)
    {
        List<Vector3> pts = new List<Vector3>();
        if (root == null) return pts;
        MeshFilter[] mfs = root.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < mfs.Length; i++)
        {
            MeshFilter mf = mfs[i];
            if (mf == null || mf.sharedMesh == null) continue;
            string n = mf.name.ToLowerInvariant();
            bool hit = false;
            for (int k = 0; k < nameKeys.Length; k++) if (n.Contains(nameKeys[k].ToLowerInvariant())) { hit = true; break; }
            if (!hit) continue;
            Vector3[] vs = mf.sharedMesh.vertices;
            Matrix4x4 m = mf.transform.localToWorldMatrix;
            for (int j = 0; j < vs.Length; j++) pts.Add(m.MultiplyPoint3x4(vs[j]));
        }
        return pts;
    }

    // 纯一维投影 Top 比例重心（不受横向偏移干扰，专用于找最朝前凸出的膝盖尖）
    private static Vector3 TopProjectedCenter(List<Vector3> pts, Vector3 axisUnit, float topFrac, Vector3 fallback)
    {
        if (pts == null || pts.Count < 8) return fallback;
        float[] pr = new float[pts.Count];
        for (int i = 0; i < pts.Count; i++) pr[i] = Vector3.Dot(pts[i], axisUnit);
        float[] sp = (float[])pr.Clone(); System.Array.Sort(sp);
        float thr = sp[Mathf.Clamp(Mathf.FloorToInt(sp.Length * (1f - topFrac)), 0, sp.Length - 1)];
        Vector3 s = Vector3.zero; int n = 0;
        for (int i = 0; i < pts.Count; i++) if (pr[i] >= thr - 1e-5f) { s += pts[i]; n++; }
        return n > 0 ? s / n : fallback;
    }

    private static Transform FindFingerRoot(Transform handB)
    {
        if (handB == null) return null;
        Transform best = null;
        foreach (Transform ch in handB.GetComponentsInChildren<Transform>(true))
        {
            if (ch == handB) continue;
            string n = ch.name;
            if (n.IndexOf("Middle1", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Index1", StringComparison.OrdinalIgnoreCase) >= 0)
                return ch;
            if (best == null && (n.IndexOf("Finger", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0))
                best = ch;
        }
        return best;
    }


    private static Vector3[] _origTriWorld = null;
    private static Vector3[] SkinPtsW = null, PantsPtsW = null;
    private static Vector3[] PureHandVertsW = null, PurePantsVertsW = null;
    private static Vector3 TrueUlat_W = Vector3.zero;
    private static string[] _origTriSrc = null;

    private static bool IsTransparentMat(Material mat)
    {
        if (mat == null) return false;
        string mnm = mat.name.ToLowerInvariant();
        return mat.renderQueue >= 3000 || mnm.Contains("glass") || mnm.Contains("wind") || mnm.Contains("visor");
    }

    private static bool IsUnderHD(Transform t, Transform stopRoot)
    {
        Transform tp = t;
        while (tp != null && tp != stopRoot)
        {
            if (tp.name == RigRootName || tp.name.StartsWith("HD_")) return true;
            tp = tp.parent;
        }
        return false;
    }

    private static void AppendMeshTris(Mesh mesh, Matrix4x4 l2w, Material[] mats, Vector3 centerRef, string srcName,
                                       List<Vector3> tris, List<string> srcs, List<string> summary, string kind)
    {
        if (mesh == null) return;
        Vector3[] vs = mesh.vertices;
        Vector3[] ws = new Vector3[vs.Length];
        Vector3 bMin = new Vector3(1e9f, 1e9f, 1e9f), bMax = new Vector3(-1e9f, -1e9f, -1e9f);
        for (int v = 0; v < vs.Length; v++)
        {
            Vector3 w = l2w.MultiplyPoint3x4(vs[v]);
            ws[v] = w;
            if (w.x < bMin.x) bMin.x = w.x; if (w.y < bMin.y) bMin.y = w.y; if (w.z < bMin.z) bMin.z = w.z;
            if (w.x > bMax.x) bMax.x = w.x; if (w.y > bMax.y) bMax.y = w.y; if (w.z > bMax.z) bMax.z = w.z;
        }
        // 只保留整体包围盒离主角参考点 2.5m 以内的网格
        Vector3 bc = (bMin + bMax) * 0.5f;
        if (Vector3.Distance(bc, centerRef) > 2.5f) return;

        int startCount = tris.Count / 3;
        int subCount = Mathf.Max(1, mesh.subMeshCount);
        for (int sub = 0; sub < subCount; sub++)
        {
            Material mat = (mats != null && sub < mats.Length) ? mats[sub] : null;
            bool isRider = srcName.StartsWith("Rider_");
            if (!isRider && IsTransparentMat(mat)) continue;
            int[] ts = subCount > 1 ? mesh.GetTriangles(sub) : mesh.triangles;
            for (int t = 0; t + 2 < ts.Length; t += 3)
            {
                Vector3 a = ws[ts[t]], b1 = ws[ts[t + 1]], c = ws[ts[t + 2]];
                Vector3 tc = (a + b1 + c) / 3f;
                if (Vector3.Distance(tc, centerRef) > 2.2f) continue;
                tris.Add(a); tris.Add(b1); tris.Add(c);
                srcs.Add(srcName);
            }
        }
        int added = tris.Count / 3 - startCount;
        if (added > 0 || srcName.StartsWith("Rider_"))
        {
            string matInfo = "";
            if (mats != null && mats.Length > 0 && mats[0] != null) matInfo = mats[0].name + "/q=" + mats[0].renderQueue;
            System.Globalization.CultureInfo ic = System.Globalization.CultureInfo.InvariantCulture;
            summary.Add("{\"" + kind + ":" + srcName.Replace("\"", "") + " " + matInfo + "\", \"tris\": " + added +
                ", \"c\": [" + bc.x.ToString("F2", ic) + "," + bc.y.ToString("F2", ic) + "," + bc.z.ToString("F2", ic) + "]" +
                ", \"sz\": [" + (bMax.x - bMin.x).ToString("F3", ic) + "," + (bMax.y - bMin.y).ToString("F3", ic) + "," + (bMax.z - bMin.z).ToString("F3", ic) + "]}");
        }
    }

    private static void CaptureOriginalTriangles(Transform searchRoot)
    {
        Vector3 centerRef = searchRoot.position;
        List<Vector3> tris = new List<Vector3>(150000);
        List<string> srcs = new List<string>();
        List<string> summary = new List<string>();

        MeshFilter[] mfs = UnityEngine.Object.FindObjectsOfType<MeshFilter>();
        for (int i = 0; i < mfs.Length; i++)
        {
            MeshFilter mf = mfs[i];
            if (mf == null || mf.sharedMesh == null) continue;
            if (IsUnderHD(mf.transform, null)) continue;
            MeshRenderer mr = mf.GetComponent<MeshRenderer>();
            if (mr == null || !mr.enabled) continue;
            AppendMeshTris(mf.sharedMesh, mf.transform.localToWorldMatrix, mr.sharedMaterials, centerRef, mf.name, tris, srcs, summary, "MF");
        }

        List<Vector3> skinAccum = new List<Vector3>();
        List<Vector3> pantsAccum = new List<Vector3>();
        List<Vector3> pureHandAccum = new List<Vector3>();
        List<Vector3> purePantsAccum = new List<Vector3>();
        SkinnedMeshRenderer[] smrs = UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>();
        for (int i = 0; i < smrs.Length; i++)
        {
            SkinnedMeshRenderer smr = smrs[i];
            if (smr == null || smr.sharedMesh == null || !smr.enabled) continue;
            if (IsUnderHD(smr.transform, null)) continue;
            Mesh msh = smr.sharedMesh;
            Vector3[] vs = msh.vertices;
            BoneWeight[] bws = msh.boneWeights;
            Matrix4x4[] bind = msh.bindposes;
            Transform[] bns = smr.bones;
            if (bws == null || bws.Length != vs.Length || bind == null || bind.Length == 0 || bns == null || bns.Length == 0) continue;

            // 预计算每根骨骼的蒙皮矩阵 M_b = bone.localToWorldMatrix * bindpose_b
            Matrix4x4[] skinM = new Matrix4x4[bind.Length];
            for (int bIdx = 0; bIdx < bind.Length; bIdx++)
            {
                Transform bt = bIdx < bns.Length ? bns[bIdx] : null;
                if (bt == null && bns.Length > 0) bt = bns[0];
                skinM[bIdx] = (bt != null ? bt.localToWorldMatrix : Matrix4x4.identity) * bind[bIdx];
            }

            Vector3[] ws = new Vector3[vs.Length];
            Vector3 mn = new Vector3(1e9f, 1e9f, 1e9f), mx = new Vector3(-1e9f, -1e9f, -1e9f);
            for (int v = 0; v < vs.Length; v++)
            {
                Vector3 p0 = vs[v];
                BoneWeight bw = bws[v];
                Vector3 acc = Vector3.zero;
                float wsum = 0f;
                if (bw.weight0 > 0f && bw.boneIndex0 < skinM.Length) { acc += skinM[bw.boneIndex0].MultiplyPoint3x4(p0) * bw.weight0; wsum += bw.weight0; }
                if (bw.weight1 > 0f && bw.boneIndex1 < skinM.Length) { acc += skinM[bw.boneIndex1].MultiplyPoint3x4(p0) * bw.weight1; wsum += bw.weight1; }
                if (bw.weight2 > 0f && bw.boneIndex2 < skinM.Length) { acc += skinM[bw.boneIndex2].MultiplyPoint3x4(p0) * bw.weight2; wsum += bw.weight2; }
                if (bw.weight3 > 0f && bw.boneIndex3 < skinM.Length) { acc += skinM[bw.boneIndex3].MultiplyPoint3x4(p0) * bw.weight3; wsum += bw.weight3; }
                Vector3 w = wsum > 1e-5f ? (acc / wsum) : smr.transform.TransformPoint(p0);
                ws[v] = w;
                mn = Vector3.Min(mn, w); mx = Vector3.Max(mx, w);
            }

            // Export per-bone dominant vertex statistics (world skinned coords, authoritative)
            try
            {
                Dictionary<int, List<Vector3>> domPts = new Dictionary<int, List<Vector3>>();
                for (int v = 0; v < vs.Length; v++)
                {
                    Vector3 w = ws[v];
                    if (Vector3.Distance(w, centerRef) > 1.8f) continue;
                    BoneWeight bw = bws[v];
                    float bestW = bw.weight0; int bestI = bw.boneIndex0;
                    if (bw.weight1 > bestW) { bestW = bw.weight1; bestI = bw.boneIndex1; }
                    if (bw.weight2 > bestW) { bestW = bw.weight2; bestI = bw.boneIndex2; }
                    if (bw.weight3 > bestW) { bestW = bw.weight3; bestI = bw.boneIndex3; }
                    if (!domPts.ContainsKey(bestI)) domPts[bestI] = new List<Vector3>();
                    domPts[bestI].Add(w);
                }
                List<string> linesB = new List<string>();
                foreach (KeyValuePair<int, List<Vector3>> kv in domPts)
                {
                    int bi = kv.Key;
                    Transform bt = (bi >= 0 && bi < bns.Length) ? bns[bi] : null;
                    string bname = bt != null ? bt.name : ("idx" + bi);
                    List<Vector3> pl = kv.Value;
                    Vector3 c = Vector3.zero, mnB = new Vector3(1e9f,1e9f,1e9f), mxB = new Vector3(-1e9f,-1e9f,-1e9f);
                    foreach (Vector3 q in pl) { c += q; mnB = Vector3.Min(mnB, q); mxB = Vector3.Max(mxB, q); }
                    c /= Mathf.Max(1, pl.Count);
                    Vector3 sz = mxB - mnB;
                    Vector3 bp = bt != null ? bt.position : c;
                    linesB.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{{\"smr\":\"{0}\",\"bi\":{1},\"bone\":\"{2}\",\"n\":{3},\"cx\":{4:F4},\"cy\":{5:F4},\"cz\":{6:F4},\"sx\":{7:F3},\"sy\":{8:F3},\"sz\":{9:F3},\"bx\":{10:F4},\"by\":{11:F4},\"bz\":{12:F4}}}",
                        smr.name, bi, bname.Replace("\"", ""), pl.Count, c.x, c.y, c.z, sz.x, sz.y, sz.z, bp.x, bp.y, bp.z));
                }
                string dumpDir = Path.GetDirectoryName(Application.dataPath);
                File.WriteAllText(Path.Combine(dumpDir, "bone-dom-" + smr.name + ".json"), "[\n" + string.Join(",\n", linesB.ToArray()) + "\n]");
            }
            catch (System.Exception exB) { Debug.LogWarning("bone dump err: " + exB.Message); }

            Material[] sm = smr.sharedMaterials;
            string matTag = (sm != null && sm.Length > 0 && sm[0] != null) ? sm[0].name : smr.name;
            string srcBase = smr.name + "_" + matTag;
            // 直接按 CPU 蒙皮后的世界顶点 ws 建三角形（无需再乘任何矩阵）
            int subCount = Mathf.Max(1, msh.subMeshCount);
            int addedAll = 0;
            for (int sub = 0; sub < subCount; sub++)
            {
                Material mat = (sm != null && sub < sm.Length) ? sm[sub] : null;
                bool isSkinMat = matTag.Contains("Bodymat");
                if (!isSkinMat && IsTransparentMat(mat)) continue;
                int[] ts = subCount > 1 ? msh.GetTriangles(sub) : msh.triangles;
                for (int t = 0; t + 2 < ts.Length; t += 3)
                {
                    Vector3 a = ws[ts[t]], b1 = ws[ts[t + 1]], c = ws[ts[t + 2]];
                    Vector3 tc = (a + b1 + c) / 3f;
                    if (Vector3.Distance(tc, centerRef) > 3.0f) continue;
                    tris.Add(a); tris.Add(b1); tris.Add(c);
                    // 同一 SMR 多 subMesh 材质名可能不同，分别标注材质以便 Bodymat / Bottommat 过滤精确命中
                    string mSub = (sm != null && sub < sm.Length && sm[sub] != null) ? sm[sub].name : matTag;
                    srcs.Add(smr.name + "_" + mSub);
                    addedAll++;
                }
            }
            if (matTag.Contains("Bodymat")) skinAccum.AddRange(ws);
            if (matTag.Contains("Bottommat")) pantsAccum.AddRange(ws);
            if (srcBase.StartsWith("Object_10_") && matTag.Contains("Bodymat")) pureHandAccum.AddRange(ws);
            if (srcBase.StartsWith("Object_12_") && matTag.Contains("Bottommat")) purePantsAccum.AddRange(ws);
            Vector3 bc = (mn + mx) * 0.5f;
            System.Globalization.CultureInfo ic = System.Globalization.CultureInfo.InvariantCulture;
            summary.Add("{\"" + "SKINCPU:" + srcBase.Replace("\"", "") + "\", \"tris\": " + addedAll +
                ", \"c\": [" + bc.x.ToString("F3", ic) + "," + bc.y.ToString("F3", ic) + "," + bc.z.ToString("F3", ic) + "]" +
                ", \"sz\": [" + (mx.x - mn.x).ToString("F3", ic) + "," + (mx.y - mn.y).ToString("F3", ic) + "," + (mx.z - mn.z).ToString("F3", ic) + "]}");
        }

        SkinPtsW = skinAccum.ToArray();
        PantsPtsW = pantsAccum.ToArray();
        PureHandVertsW = pureHandAccum.ToArray();
        PurePantsVertsW = purePantsAccum.ToArray();
        _origTriWorld = tris.ToArray();
        _origTriSrc = srcs.ToArray();
        Debug.Log("[HD-Cal] total orig tris = " + (_origTriWorld.Length / 3));
        try
        {
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(UnityEngine.Application.dataPath), "hd_mesh_sources_dump.json"),
                "{\n  \"meshes\": [\n    " + string.Join(",\n    ", summary.ToArray()) + "\n  ]\n}");
        }
        catch (Exception) { }
    }

    private static bool RayHitOriginal(Vector3 ro, Vector3 rd, out Vector3 hitPt, out float hitT, out string hitSrc, string srcFilter = "")
    {
        hitPt = Vector3.zero; hitT = float.MaxValue; hitSrc = "";
        if (_origTriWorld == null) return false;
        Vector3[] T = _origTriWorld;
        float best = float.MaxValue;
        int bestIdx = -1;
        bool useF = !string.IsNullOrEmpty(srcFilter);
        for (int i = 0; i + 2 < T.Length; i += 3)
        {
            if (useF && (_origTriSrc == null || !_origTriSrc[i / 3].Contains(srcFilter))) continue;
            Vector3 a = T[i];
            Vector3 e1 = T[i + 1] - a, e2 = T[i + 2] - a;
            Vector3 p = Vector3.Cross(rd, e2);
            float det = Vector3.Dot(e1, p);
            if (det > -1e-7f && det < 1e-7f) continue;
            float inv = 1f / det;
            Vector3 sv = ro - a;
            float u = Vector3.Dot(sv, p) * inv;
            if (u < 0f || u > 1f) continue;
            Vector3 q = Vector3.Cross(sv, e1);
            float v = Vector3.Dot(rd, q) * inv;
            if (v < 0f || u + v > 1f) continue;
            float t = Vector3.Dot(e2, q) * inv;
            if (t > 0.03f && t < best) { best = t; bestIdx = i; }
        }
        if (bestIdx >= 0)
        {
            hitT = best; hitPt = ro + rd * best;
            hitSrc = _origTriSrc != null && (bestIdx / 3) < _origTriSrc.Length ? _origTriSrc[bestIdx / 3] : "?";
            return true;
        }
        return false;
    }

    public static Dictionary<string, int> ApplyToVisualRoot(Transform vr)
    {
        if (vr == null) return new Dictionary<string, int>();
        ForceCleanRebuild = false;
        // 只清理当前目标 vr 子层级内本脚本创建的 HD_Detail_Part_* 与标记节点（不误删 HD_BonePosePin 或其它骑手节点），
        // 并同步释放旧 Mesh 资产，杜绝重复调用时的网格内存泄漏。
        List<Transform> rm = new List<Transform>();
        Transform[] allCh = vr.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < allCh.Length; i++)
        {
            Transform ch = allCh[i];
            if (ch == null || ch == vr) continue;
            if (ch.name.StartsWith("HD_Detail_Part_") || ch.name == RigRootName) rm.Add(ch);
        }
        for (int i = 0; i < rm.Count; i++)
        {
            Transform t = rm[i];
            if (t == null) continue;
            MeshFilter mf = t.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("HD_DetailMesh"))
                UnityEngine.Object.Destroy(mf.sharedMesh);
            t.gameObject.SetActive(false);
            t.SetParent(null, false);
            UnityEngine.Object.Destroy(t.gameObject);
        }

        _groups.Clear();
        _lastPartTris.Clear();
        _lastBoneDiag.Clear();
        LastRenderersAdded = 0;
        for (int i = 0; i < AllKeys.Length; i++) _lastPartTris[AllKeys[i]] = 0;
        EnsureMaterials();

        RiderController rc = vr.GetComponentInParent<RiderController>();
        if (rc == null) rc = UnityEngine.Object.FindObjectOfType<RiderController>();
        RiderRig rr = rc != null ? rc.GetComponentInChildren<RiderRig>(true) : null;
        if (rr == null) rr = vr.GetComponentInChildren<RiderRig>(true);
        if (rr == null) rr = UnityEngine.Object.FindObjectOfType<RiderRig>();

        Transform tHead = BOf(rr, vr, "head", "Bone_Head");
        Transform tNeck = BOf(rr, vr, "neck", "Bone_Neck");
        Transform tHips = BOf(rr, vr, "hips", "Bone_Hips");
        Transform tSpine2 = BOf(rr, vr, "spine2", "Bone_Spine2") ?? tHips;
        Transform tLArm = BOf(rr, vr, "lArm", null);
        Transform tRArm = BOf(rr, vr, "rArm", null);
        Transform tLFA = BOf(rr, vr, "lForeArm", null);
        Transform tRFA = BOf(rr, vr, "rForeArm", null);
        Transform tLH = BOf(rr, vr, "lHand", null);
        Transform tRH = BOf(rr, vr, "rHand", null);
        Transform tLShin = BOf(rr, vr, "lLeg", null);
        Transform tRShin = BOf(rr, vr, "rLeg", null);
        Transform tLFoot = BOf(rr, vr, "lFoot", null);
        Transform tRFoot = BOf(rr, vr, "rFoot", null);

        _lastBoneDiag["head"] = tHead != null ? tHead.name : "null";
        _lastBoneDiag["lHand"] = tLH != null ? tLH.name : "null";
        _lastBoneDiag["rHand"] = tRH != null ? tRH.name : "null";
        _lastBoneDiag["lForeArm"] = tLFA != null ? tLFA.name : "null";
        _lastBoneDiag["rForeArm"] = tRFA != null ? tRFA.name : "null";
        _lastBoneDiag["lLeg"] = tLShin != null ? tLShin.name : "null";
        _lastBoneDiag["rLeg"] = tRShin != null ? tRShin.name : "null";
        _lastBoneDiag["lFoot"] = tLFoot != null ? tLFoot.name : "null";
        _lastBoneDiag["rFoot"] = tRFoot != null ? tRFoot.name : "null";
        _lastBoneDiag["boneCountBound"] = rr != null ? "rigFound" : "noRig";

        Transform boneSteer = FindDeep(vr, "Bone_Steer") ?? vr;
        Transform boneBody = FindDeep(vr, "Bone_Body") ?? vr;
        Transform boneHips = tHips != null ? tHips : (FindDeep(vr, "Bone_Rider") ?? vr);

        Renderer[] rends = vr.GetComponentsInChildren<Renderer>(true);
        Vector3 rcBase = rc != null ? rc.transform.position : vr.position;
        Vector3 groundW = new Vector3(rcBase.x, rcBase.y, rcBase.z);
        RaycastHit gh;
        if (Physics.Raycast(rcBase + Vector3.up * 0.8f, Vector3.down, out gh, 3.0f, ~0, QueryTriggerInteraction.Ignore))
            groundW.y = gh.point.y;
        float groundY = groundW.y;

        // 查找前后轮胎渲染器（兼容 Wheel_F/Tire_F/自定义命名）
        Renderer fwB = null, rwB = null;
        float bestF = float.MinValue, bestR = float.MaxValue;
        Vector3 f0Guess = rc != null ? rc.transform.forward : Vector3.forward; f0Guess.y = 0f;
        if (f0Guess.sqrMagnitude < 1e-4f) f0Guess = Vector3.forward;
        f0Guess.Normalize();
        for (int i = 0; i < rends.Length; i++)
        {
            Renderer r = rends[i];
            if (r == null || r.name.StartsWith("HD_")) continue;
            string rn = r.name.ToLowerInvariant();
            bool isWheelName = rn.Contains("wheel") || rn.Contains("tire") || rn.Contains("tyre") || rn.Contains("rim");
            if (!isWheelName || r.bounds.size.y < 0.25f || r.bounds.size.y > 0.95f) continue;
            float proj = Vector3.Dot(r.bounds.center - rcBase, f0Guess);
            if (proj > bestF) { bestF = proj; fwB = r; }
            if (proj < bestR) { bestR = proj; rwB = r; }
        }
        if (fwB == null) fwB = FindRend(rends, "Tire_F", "FrontWheel");
        if (rwB == null) rwB = FindRend(rends, "Tire_R", "RearWheel");

        Transform frontWheelBone = vr; // 碟刹盘挂电鸡视觉根，避免随轮胎滚动旋转
        Vector3 axF = fwB != null ? fwB.bounds.center : groundW + f0Guess * 0.56f + Vector3.up * 0.24f;
        Vector3 axR = rwB != null ? rwB.bounds.center : groundW - f0Guess * 0.58f + Vector3.up * 0.24f;
        float wheelR = Mathf.Clamp(fwB != null ? fwB.bounds.size.y * 0.5f : 0.24f, 0.20f, 0.29f);
        axF.y = groundY + wheelR;
        axR.y = groundY + wheelR;

        Vector3 F = axF - axR; F.y = 0f;
        if (F.magnitude < 0.45f || F.magnitude > 2.2f) F = f0Guess;
        F.Normalize();
        Vector3 R = Vector3.Cross(Vector3.up, F).normalized;
        Vector3 baseGround = new Vector3((axF.x + axR.x) * 0.5f, groundY, (axF.z + axR.z) * 0.5f);
        TrueF_W = F; TrueR_W = R; TrueAxleF_W = axF; TrueBaseGround_W = baseGround;

        // 车壳包围盒（用于腰线与分缝贴合）
        Renderer bodyR = FindRend(rends, "Body", "Shell") ?? FindRend(rends, "Frame", "Fairing");
        Bounds bodyB = bodyR != null ? WorldBoundsInAxes(bodyR, baseGround, R, F) : new Bounds(baseGround + Vector3.up * 0.45f, new Vector3(0.46f, 0.65f, 1.3f));
        float uHalf = Mathf.Clamp(bodyB.extents.x, 0.17f, 0.30f);
        float vBodyFront = Vector3.Dot(bodyB.center - baseGround, F) + bodyB.extents.z;
        float vBodyBack = Vector3.Dot(bodyB.center - baseGround, F) - bodyB.extents.z;

        // 把手与骑手骨骼真实点
        Vector3 barDirDefault = R;
        Vector3 wL = POf(tLH, baseGround + Vector3.up * 1.02f + F * 0.25f - R * 0.28f);
        Vector3 wR = POf(tRH, baseGround + Vector3.up * 1.02f + F * 0.25f + R * 0.28f);
        Vector3 barAxis = wR - wL; barAxis.y *= 0.35f;
        if (barAxis.magnitude < 0.25f || barAxis.magnitude > 0.95f) barAxis = R;
        barAxis.Normalize();
        Vector3 inDirL = Vector3.Dot(barAxis, wR - wL) > 0 ? barAxis : -barAxis; // 左手朝右指向车把中央
        Vector3 inDirR = -inDirL;
        // 握把中心：手腕前下方（手掌包裹把套的真实位置）
        Vector3 gripL = wL + F * 0.035f - Vector3.up * 0.018f;
        Vector3 gripR = wR + F * 0.035f - Vector3.up * 0.018f;
        Vector3 barMid = (gripL + gripR) * 0.5f;

        // 前叉几何轴线（后倾 23° 标准踏板车前叉角）
        Vector3 upFork = (-F * 0.39f + Vector3.up * 0.9205f).normalized;
        float forkSideOff = 0.088f;
        Vector3 forkBaseL = axF - R * forkSideOff;
        Vector3 forkBaseR = axF + R * forkSideOff;
        Vector3 steerTop = forkBaseL + upFork * 0.58f + R * forkSideOff;

        // ================= 1. lensHeadlight（车头大灯总成，挂 vr 固定根） =================
        Vector3 lampCW;
        {
            int _t0 = TotalTrisNow();
            Renderer lampR = null;
            float bestLampF = float.MinValue;
            for (int i = 0; i < rends.Length; i++)
            {
                if (rends[i] == null || rends[i].name.StartsWith("HD_")) continue;
                string ln = rends[i].name.ToLowerInvariant();
                bool isLamp = (ln.Contains("head") && ln.Contains("light")) || ln.Contains("headlight") || (ln.Contains("lamp") && !ln.Contains("tail"));
                if (!isLamp) continue;
                float pf = Vector3.Dot(rends[i].bounds.center - baseGround, F);
                if (pf > bestLampF) { bestLampF = pf; lampR = rends[i]; }
            }
            // 实测像素标定：原厂车头白色大灯中心 = axF + up*0.525 - F*0.01；圆环天使眼大灯贴在其正前方表面处
            Vector3 lampN = (F + Vector3.up * 0.10f).normalized;
            Vector3 lampC = HasSurfCalib ? (CalLamp + lampN * 0.016f) : (axF + Vector3.up * 0.533f - R * 0.018f + F * 0.005f);
            lampCW = lampC;
            Quaternion lampRot = Quaternion.LookRotation(lampN, Vector3.up);
            Vector3 lrX = lampRot * Vector3.right, lrY = lampRot * Vector3.up;

            Builder bBlack = G(vr, _mBlackPlastic);
            Builder bChr = G(vr, _mChrome);
            Builder bLed = G(vr, _mLedWhite);
            Builder bLens = G(vr, _mLensGlass);

            // 一体黑色烤漆圆角底座背板（完全覆盖原车长条白灯两端，仅露圆环天使眼主灯）
            SmoothEllipsoid(bBlack, lampC - lampN * 0.020f, new Vector3(0.108f, 0.052f, 0.012f), lampRot, 32, 16);
            // 圆筒灯壳（后置）与抛光金属外圈
            bBlack.Cyl(lampC - lampN * 0.026f, lampC + lampN * 0.008f, 0.066f, 0.062f, 36, true);
            bChr.Torus(lampC + lampN * 0.009f, lampN, 0.059f, 0.0058f, 48, 12);
            // 内部反光碗（浅锥台面）
            bChr.Cyl(lampC + lampN * 0.003f, lampC + lampN * 0.008f, 0.048f, 0.054f, 36, true);
            // 天使眼 LED 发光圆环（Torus 光环）
            bLed.Torus(lampC + lampN * 0.0115f, lampN, 0.045f, 0.0046f, 56, 10);
            // 中央主透镜凸球冠（玻璃材质）与 LED 内芯
            SmoothEllipsoid(bLens, lampC + lampN * 0.010f, new Vector3(0.027f, 0.027f, 0.015f), lampRot, 28, 18);
            SmoothEllipsoid(bLed, lampC + lampN * 0.009f, new Vector3(0.019f, 0.019f, 0.010f), lampRot, 22, 14);
            // 外圈 4 颗微型日行灯点
            for (int k = 0; k < 4; k++)
            {
                float a = (float)(k * Math.PI * 0.5 + Math.PI * 0.25);
                Vector3 dirK = (lrX * Mathf.Cos(a) + lrY * Mathf.Sin(a)).normalized;
                Vector3 posK = lampC + dirK * 0.0525f + lampN * 0.012f;
                bLed.Cyl(posK - lampN * 0.002f, posK + lampN * 0.002f, 0.0028f, 0.0028f, 10, true);
            }
            LastLampW = lampCW;
            _lastPartTris["lensHeadlight"] += TotalTrisNow() - _t0;
        }

                // ================= 2. brakeDiscCaliper（盘挂前轮骨，卡钳挂 boneSteer） =================
        Vector3 discC = axF - R * 0.078f;
        {
            int _t0 = TotalTrisNow();
            float rOut = wheelR * 0.54f; // ~0.13m
            float rIn = rOut * 0.73f;
            Builder bAl = G(vr, _mAlloy);
            Annulus(bAl, discC, R, rIn, rOut, 0.0026f, 48);
            Annulus(bAl, discC, R, 0.030f, 0.046f, 0.0032f, 28);
            // 6 根星形浮动支架辐条
            Builder bAlSpoke = bAl;
            for (int k = 0; k < 6; k++)
            {
                float a = (float)(k * Math.PI / 3.0);
                Vector3 dirK = (F * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)).normalized;
                Vector3 s0 = discC + dirK * 0.042f, s1 = discC + dirK * (rIn + 0.006f);
                bAlSpoke.Cyl(s0, s1, 0.0075f, 0.0065f, 8, true);
                // 6 颗浮动铆钉在 rIn 处
                Vector3 riv = discC + dirK * rIn;
                bAlSpoke.Cyl(riv - R * 0.006f, riv + R * 0.006f, 0.0055f, 0.0055f, 12, true);
            }
            // 散热钻孔（深色圆点在摩擦环面两侧，仿真打孔通风盘）
            Builder bHole = G(vr, _mTrimDark);
            int nHoles = 24;
            float holeR = (rIn + rOut) * 0.5f + 0.012f;
            for (int k = 0; k < nHoles; k++)
            {
                float a = (float)(k * Math.PI * 2.0 / nHoles);
                Vector3 dirK = F * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
                Vector3 hc = discC + dirK * holeR;
                bHole.Cyl(hc - R * 0.003f, hc + R * 0.003f, 0.0036f, 0.0036f, 8, true);
            }

            // 红色对向双活塞卡钳：跨在碟刹盘前下 4 点钟方向（避开前叉）
            Vector3 calDir = (F * 0.80f - Vector3.up * 0.60f).normalized;
            Vector3 calTan = Vector3.Cross(R, calDir).normalized;
            Vector3 calC = discC + calDir * (rOut * 0.86f);
            Builder bCal = G(vr, _mRedCaliper);
            // 两侧泵体（夹住碟盘，内片更贴近轮毂侧 -(-R) 即盘右方）
            Vector3 innerPumpC = calC + R * 0.015f, outerPumpC = calC - R * 0.015f;
            Quaternion calQ = Quaternion.LookRotation(R, calDir);
            SmoothEllipsoid(bCal, innerPumpC, new Vector3(0.047f, 0.012f, 0.032f), Quaternion.LookRotation(calTan, calDir), 24, 16);
            SmoothEllipsoid(bCal, outerPumpC, new Vector3(0.049f, 0.013f, 0.033f), Quaternion.LookRotation(calTan, calDir), 24, 16);
            // 外侧桥接筋跨过碟盘上方（外径侧）
            Vector3 bridgeC = calC + calDir * 0.028f;
            RBox(bCal, bridgeC, calTan, R, new Vector3(0.098f, 0.048f, 0.016f));
            // 活塞端盖圆饼 2 个在左外侧面
            for (int k = -1; k <= 1; k += 2)
            {
                Vector3 pc = outerPumpC - R * 0.012f + calTan * (k * 0.024f);
                bCal.Cyl(pc - R * 0.002f, pc - R * 0.008f, 0.0145f, 0.0145f, 22, true);
            }
            Builder bChrC = G(vr, _mChrome);
            for (int k = -1; k <= 1; k += 2)
            {
                Vector3 pc = outerPumpC - R * 0.010f + calTan * (k * 0.024f);
                bChrC.Cyl(pc - R * 0.001f, pc - R * 0.009f, 0.0125f, 0.0115f, 20, true);
            }
            // 活塞间铭牌银条与顶部放气嘴金属接头
            RBox(bChrC, outerPumpC - R * 0.0105f + calDir * 0.016f, calTan, R, new Vector3(0.052f, 0.003f, 0.011f));
            Vector3 bleedC = calC + Vector3.up * 0.042f - R * 0.006f;
            bChrC.Cyl(bleedC, bleedC + Vector3.up * 0.016f, 0.0065f, 0.0055f, 6, true);
                    LastDiscW = discC;
                    _lastPartTris["brakeDiscCaliper"] += TotalTrisNow() - _t0;
        }

        // ================= 3. suspensionSprings（直接锁定原车前叉黑筒 Renderer，实测中心与轴向同心绕簧） =================
        {
            int _t0 = TotalTrisNow();
            Builder bGold = G(vr, _mGoldSpring);
            Builder bForkBlk = G(vr, _mBlackPlastic);
            Builder bForkChr = G(vr, _mChrome);

            Vector3 goldMidL = axF - R * 0.10f + Vector3.up * 0.26f;
            Renderer forkL = null, forkRR = null;
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer ftr = rends[i];
                if (ftr == null || ftr.name.StartsWith("HD_")) continue;
                Vector3 c = ftr.bounds.center;
                float hAbove = c.y - axF.y;
                float horizD = Vector3.ProjectOnPlane(c - axF, Vector3.up).magnitude;
                Vector3 sz = ftr.bounds.size;
                float minHoriz = Mathf.Min(sz.x, sz.z);
                if (hAbove < 0.06f || hAbove > 0.48f || horizD > 0.22f) continue;
                if (sz.y < 0.18f || sz.y < minHoriz * 1.6f) continue;
                // 排除前轮挡泥板与挡风板大薄板（z 或 x 很宽的是挡泥板/车壳）
                Bounds fb = WorldBoundsInAxes(ftr, baseGround, R, F);
                if (fb.size.x > 0.13f || fb.size.z > 0.13f) continue;
                float lat = Vector3.Dot(c - axF, R);
                if (lat < -0.03f && (forkL == null || Mathf.Abs(lat + 0.10f) < Mathf.Abs(Vector3.Dot(forkL.bounds.center - axF, R) + 0.10f))) forkL = ftr;
                if (lat > 0.03f && (forkRR == null || Mathf.Abs(lat - 0.10f) < Mathf.Abs(Vector3.Dot(forkRR.bounds.center - axF, R) - 0.10f))) forkRR = ftr;
            }

            for (int side = -1; side <= 1; side += 2)
            {
                Renderer tubeR = side < 0 ? forkL : forkRR;
                Vector3 pB, upT, cMid;
                float spanLen = 0.24f;
                if (tubeR != null)
                {
                    cMid = tubeR.bounds.center;
                    Vector3 ax0 = tubeR.transform.up, ax1 = tubeR.transform.forward, ax2 = tubeR.transform.right;
                    upT = Mathf.Abs(Vector3.Dot(ax0, Vector3.up)) >= Mathf.Abs(Vector3.Dot(ax1, Vector3.up)) && Mathf.Abs(Vector3.Dot(ax0, Vector3.up)) >= Mathf.Abs(Vector3.Dot(ax2, Vector3.up)) ? ax0 :
                          (Mathf.Abs(Vector3.Dot(ax1, Vector3.up)) >= Mathf.Abs(Vector3.Dot(ax2, Vector3.up)) ? ax1 : ax2);
                    if (Vector3.Dot(upT, Vector3.up) < 0f) upT = -upT;
                    upT.Normalize();
                    Bounds fb = WorldBoundsInAxes(tubeR, baseGround, R, upT);
                    spanLen = Mathf.Clamp(Mathf.Max(fb.size.y * 0.62f, 0.18f), 0.18f, 0.26f);
                    // 让弹簧位于前叉筒中下段（外露部分）
                    pB = cMid - upT * (spanLen * 0.52f) + F * 0.012f;
                }
                else
                {
                    pB = axF + R * (side * 0.105f) + F * 0.03f;
                    upT = (-F * 0.39f + Vector3.up * 0.9205f).normalized;
                }
                Vector3 hp0 = pB + upT * 0.022f;
                Vector3 hp1 = hp0 + upT * spanLen;
                bGold.Helix(hp0, hp1, 0.038f, 0.0068f, 7.5f, 22);
                bGold.Cyl(hp0 - upT * 0.014f, hp0 + upT * 0.004f, 0.047f, 0.047f, 32, true);
                bGold.Cyl(hp1 - upT * 0.004f, hp1 + upT * 0.014f, 0.047f, 0.047f, 32, true);
                bGold.Torus(hp0 + upT * 0.008f, upT, 0.045f, 0.0038f, 28, 8);
                // 筒身防脱黑箍点缀
                bForkBlk.Torus(hp1 + upT * 0.018f, upT, 0.029f, 0.004f, 24, 8);
                if (side < 0) goldMidL = (hp0 + hp1) * 0.5f;
            }
            LastForkGoldMidW = goldMidL;
            _lastPartTris["suspensionSprings"] += TotalTrisNow() - _t0;
        }

                // ================= 4. 车把/后视镜/牛角油管/手套（全部基于真实可见静态网格顶点云 + 腕骨锚点，挂 vr） =================
        Transform riderSearchRoot = (rc != null ? rc.transform : vr);
        Vector3 wristWL = POf(tLH, baseGround + Vector3.up * 1.08f - R * 0.25f + F * 0.10f);
        Vector3 wristWR = POf(tRH, baseGround + Vector3.up * 1.08f + R * 0.25f + F * 0.10f);
        Vector3 wL_old = wristWL, wR_old = wristWR;

        // 静态合并身体网格（黑裤/黑鞋/裸手/皮肤在 Rider_Dark_Merged 与 Rider_Pants 中）的真实世界顶点
        List<Vector3> darkBodyPts = GetStaticMeshWorldPoints(riderSearchRoot, new string[] { "Rider_Dark_Merged", "Rider_Pants" });
        if (darkBodyPts.Count < 200) darkBodyPts = GetStaticMeshWorldPoints(vr, new string[] { "Rider_Dark", "Rider_Pants", "Pants", "Dark" });

        // 裸手真实点云：距手腕 1.5~20cm 且高度不高于手腕上方 2.5cm（排除袖子，只留下垂手掌与手指）
        List<Vector3> rawL, rawR;
        Vector3 palmL = PointsBandFrom(darkBodyPts, wristWL, 0.018f, 0.20f, wristWL + F * 0.04f - Vector3.up * 0.05f, out rawL);
        Vector3 palmR = PointsBandFrom(darkBodyPts, wristWR, 0.018f, 0.20f, wristWR + F * 0.04f - Vector3.up * 0.05f, out rawR);
        // 过滤明显偏高（袖子）或离身体中线太远的杂点
        List<Vector3> handPtsL = new List<Vector3>(), handPtsR = new List<Vector3>();
        for (int i = 0; i < rawL.Count; i++) if (rawL[i].y < wristWL.y + 0.022f) handPtsL.Add(rawL[i]);
        for (int i = 0; i < rawR.Count; i++) if (rawR[i].y < wristWR.y + 0.022f) handPtsR.Add(rawR[i]);
        if (handPtsL.Count >= 15) { Vector3 sL = Vector3.zero; for (int i = 0; i < handPtsL.Count; i++) sL += handPtsL[i]; palmL = sL / handPtsL.Count; }
        if (handPtsR.Count >= 15) { Vector3 sR = Vector3.zero; for (int i = 0; i < handPtsR.Count; i++) sR += handPtsR[i]; palmR = sR / handPtsR.Count; }

        // 像素闭环标定修正：去除黑裤杂点造成的 4.5cm 下坠与内外偏移，得到真实裸手中心
        palmL = palmL - R * 0.033f + Vector3.up * 0.045f;
        palmR = palmR + R * 0.033f + Vector3.up * 0.045f;
        if (HasVisualCalib)
        {
            palmL = CalPalmL;
            palmR = CalPalmR;
        }
        Vector3 barCenterW = (palmL + palmR) * 0.5f - Vector3.up * 0.028f;
        Vector3 handleL = palmL - Vector3.up * 0.024f + F * 0.008f;
        Vector3 handleR = palmR - Vector3.up * 0.024f + F * 0.008f;
        Vector3 bAxis = (handleR - handleL); bAxis.y *= 0.25f;
        if (bAxis.magnitude < 0.15f) bAxis = R * 0.5f; bAxis.Normalize();
        barMid = barCenterW;
        LastBarCenterW = barCenterW;
        Vector3 potBotL = handleL + bAxis * 0.060f + Vector3.up * 0.010f - F * 0.016f;

        {
            // --- 4a. mirrors：只画左右各一只精致后视镜总成（不叠画贯通大横杆，避免与原车把套重复叠罗汉） ---
            int _t0 = TotalTrisNow();
            Builder bBlk = G(vr, _mBlackPlastic);
            Builder bMir = G(vr, _mMirrorGlass);
            Builder bAl = G(vr, _mAlloy);

            for (int gi = 0; gi < 2; gi++)
            {
                Vector3 hC = gi == 0 ? handleL : handleR;
                Vector3 outD = gi == 0 ? -R : R; // 车外方向
                // 镜座在手掌外侧略上方，弯杆向外上方伸出，镜壳位于手掌外侧约 10cm、上方约 19cm（左右严格对称）
                Vector3 mb = hC + outD * 0.035f + Vector3.up * 0.020f;
                Vector3 mc = hC + outD * 0.155f + Vector3.up * 0.245f - F * 0.010f;
                bAl.Cyl(mb - Vector3.up * 0.008f, mb + Vector3.up * 0.014f, 0.011f, 0.010f, 8, true);
                CurveTube(bBlk, new List<Vector3> {
                    mb, mb + Vector3.up * 0.085f + outD * 0.030f, mb + Vector3.up * 0.175f + outD * 0.085f, mc - Vector3.up * 0.016f
                }, 0.0065f, 10);
                Vector3 headEye = POf(tHead, barCenterW + Vector3.up * 0.42f) + Vector3.up * 0.04f;
                Vector3 mNorm = (headEye - mc).normalized;
                Quaternion mRot = Quaternion.LookRotation(mNorm, Vector3.up);
                // 外壳 + 铬银包边圈 + 镜面
                SmoothEllipsoid(bBlk, mc, new Vector3(0.058f, 0.040f, 0.016f), mRot, 30, 20);
                bAl.Torus(mc + mNorm * 0.011f, mNorm, 0.042f, 0.0025f, 28, 6);
                SmoothEllipsoid(bMir, mc + mNorm * 0.012f, new Vector3(0.051f, 0.034f, 0.004f), mRot, 30, 20);
            }
            _lastPartTris["mirrors"] += TotalTrisNow() - _t0;
        }
        {
            // --- 4b. brakeHoses：牛角手柄、油壶、沿前叉后方下行的制动油管 ---
            int _t0 = TotalTrisNow();
            Builder bBlk = G(vr, _mBlackPlastic);
            Builder bChr = G(vr, _mChrome);
            Builder bAl = G(vr, _mAlloy);

            for (int gi = 0; gi < 2; gi++)
            {
                Vector3 hC = gi == 0 ? handleL : handleR;
                Vector3 inD = gi == 0 ? R : -R; // 朝中线方向
                Vector3 leverRoot = hC + inD * 0.035f + Vector3.up * 0.004f + F * 0.020f;
                CurveTube(bChr, new List<Vector3> {
                    leverRoot,
                    leverRoot - inD * 0.016f + F * 0.024f,
                    leverRoot - inD * 0.046f + F * 0.040f,
                    leverRoot - inD * 0.078f + F * 0.044f
                }, 0.0044f, 10);
                SmoothEllipsoid(bChr, leverRoot - inD * 0.078f + F * 0.044f, new Vector3(0.007f, 0.007f, 0.007f), Quaternion.identity, 14, 10);
                Vector3 potC = hC + inD * 0.045f + Vector3.up * 0.028f - F * 0.006f;
                RBox(bBlk, potC, R, Vector3.up, new Vector3(0.024f, 0.028f, 0.032f));
                RBox(bAl, potC + Vector3.up * 0.016f, R, Vector3.up, new Vector3(0.026f, 0.004f, 0.034f));
            }

            Vector3 calTop = discC + (F * 0.80f - Vector3.up * 0.60f).normalized * (wheelR * 0.54f * 0.86f) + Vector3.up * 0.042f - R * 0.026f - F * 0.040f;
            List<Vector3> hoseCtrl = new List<Vector3>
            {
                potBotL - F * 0.012f,
                potBotL + bAxis * 0.035f - Vector3.up * 0.028f - F * 0.040f,
                barCenterW - bAxis * 0.10f - Vector3.up * 0.055f - F * 0.070f,
                forkBaseL - R * 0.040f + upFork * 0.42f - F * 0.060f,
                forkBaseL - R * 0.042f + upFork * 0.24f - F * 0.058f,
                forkBaseL - R * 0.038f + upFork * 0.10f - F * 0.045f,
                calTop
            };
            CurveTube(bBlk, hoseCtrl, 0.0034f, 10);
            _lastPartTris["brakeHoses"] += TotalTrisNow() - _t0;
        }
        {
        // ===== Rig-based accessory anchors from actual Mixamo skin bones & bone-weighted vertex centroids =====
        LastRigGloveOk = LastRigKneeOk = LastRigElbowOk = false; LastRigGloveL = LastRigGloveR = false;
        LastRigPalmSegCL = LastRigPalmSegCR = new Vector3(float.NaN, 0f, 0f);
        try
        {
            if (rr == null) rr = UnityEngine.Object.FindObjectOfType<RiderRig>();
            if (rr != null)
            {
                for (int hi = 0; hi < 2; hi++)
                {
                    string side = hi == 0 ? "Left" : "Right";
                    Transform tH = BOf(rr, vr, hi == 0 ? "lHand" : "rHand", "mixamorig_" + side + "Hand");
                    Transform tF = BOf(rr, vr, hi == 0 ? "lForeArm" : "rForeArm", "mixamorig_" + side + "ForeArm");
                    if (tH == null || tF == null) continue;
                    Vector3 wPos = tH.position; // Exact IK-driven wrist world position (zero matrix math)

                    // Collect finger child joints under hand bone by joint index (1,2,3)
                    Dictionary<int, List<Vector3>> jGroups = new Dictionary<int, List<Vector3>>();
                    Dictionary<int, List<Vector3>> thGroups = new Dictionary<int, List<Vector3>>();
                    foreach (Transform ch in tH.GetComponentsInChildren<Transform>(true))
                    {
                        if (ch == tH) continue;
                        string cn = ch.name;
                        bool isThumb = cn.Contains("Thumb");
                        if (!isThumb && !(cn.Contains("Index") || cn.Contains("Middle") || cn.Contains("Ring") || cn.Contains("Pinky"))) continue;
                        int ji = 0;
                        string[] fpats = { "Thumb", "Index", "Middle", "Ring", "Pinky" };
                        foreach (string fp in fpats)
                        {
                            int fi = cn.IndexOf(fp, System.StringComparison.Ordinal);
                            if (fi >= 0 && fi + fp.Length < cn.Length)
                            {
                                char dc = cn[fi + fp.Length];
                                if (dc >= '1' && dc <= '3') ji = dc - '0';
                                break;
                            }
                        }
                        if (ji < 1) continue;
                        var dict = isThumb ? thGroups : jGroups;
                        if (!dict.ContainsKey(ji)) dict[ji] = new List<Vector3>();
                        dict[ji].Add(ch.position);
                    }
                    Func<List<Vector3>, Vector3> avgV = delegate(List<Vector3> pts)
                    {
                        Vector3 sv = Vector3.zero; for (int i = 0; i < pts.Count; i++) sv += pts[i];
                        return pts.Count > 0 ? sv / pts.Count : Vector3.zero;
                    };

                    Vector3 toElbow = (tF.position - wPos); // wrist -> forearm/elbow direction
                    if (toElbow.sqrMagnitude < 1e-6f) toElbow = Vector3.back;
                    toElbow.Normalize();
                    Vector3 fingerMainDir = -toElbow; // default finger direction away from wrist

                    Vector3 f1C = wPos + fingerMainDir * 0.085f, f2C = wPos + fingerMainDir * 0.135f, f3C = wPos + fingerMainDir * 0.178f;
                    if (jGroups.ContainsKey(1) && jGroups[1].Count >= 3) f1C = avgV(jGroups[1]);
                    if (jGroups.ContainsKey(2) && jGroups[2].Count >= 3) f2C = avgV(jGroups[2]);
                    else if (jGroups.ContainsKey(1) && jGroups[1].Count >= 3) f2C = f1C + (f1C - wPos).normalized * 0.042f;
                    if (jGroups.ContainsKey(3) && jGroups[3].Count >= 3) f3C = avgV(jGroups[3]);
                    else f3C = f2C + (f2C - f1C).normalized * 0.042f;

                    // Lateral axis from index1 vs pinky1 if available
                    Vector3 latRaw = Vector3.zero;
                    // Use hand lateral via cross with up or bN estimated from thumb direction
                    Vector3 thC = Vector3.zero, thMid = Vector3.zero; bool hasTh = false;
                    Vector3 thA = fingerMainDir; Vector3 thUpDir = Vector3.up;
                    if (thGroups.ContainsKey(1) && thGroups[1].Count > 0)
                    {
                        Vector3 th1 = avgV(thGroups[1]);
                        Vector3 thEnd = thGroups.ContainsKey(3) && thGroups[3].Count > 0 ? avgV(thGroups[3]) : (thGroups.ContainsKey(2) && thGroups[2].Count > 0 ? avgV(thGroups[2]) : th1 + fingerMainDir * 0.04f);
                        Vector3 thAxis0 = thEnd - th1;
                        if (thAxis0.magnitude > 0.015f) { thA = thAxis0.normalized; hasTh = true; thMid = (th1 + thEnd) * 0.5f; thC = th1 * 0.35f + thEnd * 0.65f; }
                    }

                    // Dorsal normal: for a gripping hand, palm wraps downward/inward around grip; back of hand faces UP & outward from forearm
                    Vector3 fDir1 = (f2C - f1C); if (fDir1.sqrMagnitude < 1e-6f) fDir1 = fingerMainDir; fDir1.Normalize();
                    // Back-of-hand normal must oppose palm-to-grip downward curve and point generally up/outward
                    Vector3 bN0 = Vector3.up - fDir1 * Vector3.Dot(Vector3.up, fDir1);
                    // Cross-check with finger 1 to finger 3 bend plane: normal of (f1 - wrist) x (f3 - f1)
                    Vector3 bendN = Vector3.Cross(f1C - wPos, f3C - f1C);
                    if (bendN.sqrMagnitude > 1e-6f)
                    {
                        bendN.Normalize();
                        // bendN orientation ambiguous; pick one closer to up/forearm cross axis
                        Vector3 upRef = Vector3.Cross(toElbow, Vector3.forward); // placeholder ref below
                        bN0 = (Vector3.up * 0.7f + Vector3.ProjectOnPlane(bendN, toElbow) * 0.3f);
                        bN0 = bN0 - fDir1 * Vector3.Dot(bN0, fDir1);
                    }
                    if (bN0.sqrMagnitude < 1e-4f) bN0 = Vector3.up;
                    bN0.Normalize();
                    // Orthogonal lateral axis across knuckles (thumb side vs pinky side)
                    if (hasTh)
                    {
                        Vector3 toTh = thC - ((wPos + f1C) * 0.5f);
                        Vector3 thLat = toTh - bN0 * Vector3.Dot(toTh, bN0) - fDir1 * Vector3.Dot(toTh, fDir1);
                        if (thLat.sqrMagnitude > 1e-5f)
                        {
                            Vector3 lCross = Vector3.Cross(bN0, fDir1).normalized;
                            if (Vector3.Dot(thLat, lCross) < 0f) lCross = -lCross; // thumb-side direction
                        }
                    }
                    Vector3 latP = Vector3.Cross(bN0, fingerMainDir).normalized;

                    // Build robust overlapping superellipsoid chain along skeleton joints (wrist -> palm -> F1 -> F2 -> tip+pad)
                    // Real hand axis from wrist to knuckles; finger cap extends past knuckles covering curled distal phalanges + pads
                    Vector3 handAx = (f1C - wPos); if (handAx.sqrMagnitude < 1e-6f) handAx = fingerMainDir; handAx.Normalize();
                    Vector3 tipDir = ((f1C - wPos).normalized * 0.82f + Vector3.down * 0.38f).normalized;
                    Vector3 fTip = f1C + tipDir * 0.096f; // knuckle -> full curled finger pad envelope (~7cm beyond knuckle along curl chord)
                    Vector3 segA = Vector3.Lerp(wPos, f1C, 0.20f);   // wrist-neck overlap inside cuff
                    Vector3 segB = Vector3.Lerp(wPos, f1C, 0.85f);  // mid palm
                    Vector3 segC = Vector3.Lerp(f1C, fTip, 0.35f);  // proximal/mid finger belly along curl
                    Vector3 segD = Vector3.Lerp(segC, fTip, 0.65f); // rounded boxing cap covering all four finger tips

                    Vector3 upA = (bN0 - fingerMainDir * Vector3.Dot(bN0, fingerMainDir)).normalized;
                    Vector3 dB = (segB - segA); Vector3 axB = dB.sqrMagnitude > 1e-6f ? dB.normalized : fingerMainDir;
                    Vector3 upB = (bN0 - axB * Vector3.Dot(bN0, axB)).normalized;
                    Vector3 dC = (segC - segB); Vector3 axC = dC.sqrMagnitude > 1e-6f ? dC.normalized : fingerMainDir;
                    Vector3 upC = (bN0 - axC * Vector3.Dot(bN0, axC)).normalized;
                    Vector3 dD = (segD - segC); Vector3 axD = dD.sqrMagnitude > 1e-6f ? dD.normalized : axC;
                    Vector3 upD = (upC - axD * Vector3.Dot(upC, axD)).normalized;

                    float wW = 0.048f, hW = 0.038f; // wrist-neck half extents (overlaps cuff interior, hidden inside sleeve)
                    float wP = 0.055f, hP = 0.037f; // palm half extents (total width 10.2cm, thick 6.6cm)
                    float wF = 0.056f, hF = 0.042f; // finger half extents

                    // Build per-finger exact bone curves (each finger follows its own Index/Middle/Ring/Pinky/Thumb 1-2-3 joints)
                    List<List<Vector3>> fCurves = new List<List<Vector3>>();
                    List<float> fRads = new List<float>();
                    string[] fNames = { "Index", "Middle", "Ring", "Pinky" };
                    float[] fR = { 0.0192f, 0.0198f, 0.0188f, 0.0168f };
                    for (int fi = 0; fi < 4; fi++)
                    {
                        string fp = fNames[fi];
                        Vector3[] jp = new Vector3[4]; bool[] hasJ = new bool[4];
                        foreach (Transform ch in tH.GetComponentsInChildren<Transform>(true))
                        {
                            if (ch == tH) continue;
                            int ci = ch.name.IndexOf(fp, System.StringComparison.Ordinal);
                            if (ci < 0 || ci + fp.Length >= ch.name.Length) continue;
                            char dc = ch.name[ci + fp.Length];
                            if (dc >= '1' && dc <= '3') { int ji = dc - '0'; jp[ji] = ch.position; hasJ[ji] = true; }
                        }
                        List<Vector3> cps = new List<Vector3>();
                        if (hasJ[1] && hasJ[2] && hasJ[3])
                        {
                            Vector3 p0c = Vector3.Lerp(wPos, jp[1], 0.25f); // deep inside palm shell
                            Vector3 p1c = Vector3.Lerp(jp[1], jp[2], 0.45f); // phalanx 1 body (skips sharp knuckle crease)
                            Vector3 p2c = Vector3.Lerp(jp[2], jp[3], 0.50f); // phalanx 2-3 body
                            Vector3 endD = jp[3] - jp[2]; if (endD.sqrMagnitude < 1e-6f) endD = p2c - p1c; endD.Normalize();
                            Vector3 p3c = jp[3] + endD * 0.024f; // beyond fingertip pad
                            // Enforce roughly even arc spacing (~3.4cm segments) along the finger path to guarantee smooth curvature
                            cps.Add(p0c); cps.Add(p1c); cps.Add(p2c); cps.Add(p3c);
                        }
                        else
                        {
                            Vector3 d0 = (f1C - wPos).normalized; cps.Add(wPos + d0 * 0.02f); cps.Add(wPos + d0 * 0.065f); cps.Add(wPos + d0 * 0.11f); cps.Add(wPos + d0 * 0.155f);
                        }
                        fCurves.Add(cps); fRads.Add(fR[fi]);
                    }
                    if (hi == 0)
                    {
                        LastFingerCurvesL = fCurves; LastFingerRadsL = fRads;
                        LastPalmShellCL = Vector3.Lerp(wPos, f1C, 0.58f); LastPalmShellAxL = new Vector3(0.057f, 0.034f, Vector3.Distance(wPos, f1C) * 0.5f + 0.028f); LastPalmShellUpL = upA;
                    }
                    else
                    {
                        LastFingerCurvesR = fCurves; LastFingerRadsR = fRads;
                        LastPalmShellCR = Vector3.Lerp(wPos, f1C, 0.58f); LastPalmShellAxR = new Vector3(0.057f, 0.034f, Vector3.Distance(wPos, f1C) * 0.5f + 0.028f); LastPalmShellUpR = upA;
                    }
                    if (hi == 0)
                    {
                        LastRigPalmSegCL = Vector3.Lerp(segA, segB, 0.5f); LastRigPalmHalfAxesL = new Vector3(wW, hW, Vector3.Distance(segA, segB) * 0.5f + 0.018f); LastRigPalmUpL = upA;
                        LastRigPalmSeg2CL = Vector3.Lerp(wPos, f1C, 0.68f); LastRigPalmHalf2L = new Vector3(wP, hP, Vector3.Distance(wPos, f1C) * 0.5f + 0.016f); LastRigPalmAx2L = (segC - segB).normalized; LastRigPalmUp2L = upB;
                        LastRigFingerSegCL = Vector3.Lerp(segC, fTip, 0.60f) - upD * 0.019f; LastRigSeg1AxesL = new Vector3(wF * 1.06f, hF * 1.36f, Vector3.Distance(segC, fTip) * 0.5f + 0.032f); LastRigAxS1L = axD; LastRigSeg1UpL = upD;
                        LastRigSeg2CL = Vector3.Lerp(f1C, fTip, 0.24f) - bN0 * 0.010f; LastRigSeg2AxesL = new Vector3(wF * 1.05f, hF * 1.12f, Vector3.Distance(segB, segC) * 0.5f + 0.026f); LastRigAxS2L = (fTip - f1C).normalized; LastRigSeg2UpL = (bN0 - LastRigAxS2L * Vector3.Dot(bN0, LastRigAxS2L)).normalized;
                        LastRigThumbCL = thC; LastRigThumbAxL = thA; LastRigThumbHalfL = hasTh ? 0.028f : 0f;
                        LastRigThumbUpStoreL = upB;
                        LastRigWristL = wPos - toElbow * 0.010f; LastRigSleeveDirL = toElbow; LastRigSleeveHalfL = new Vector2(0.044f, 0.044f); LastRigSleeveUpL = upA;
                        LastRigGloveL = true;
                    }
                    else
                    {
                        LastRigPalmSegCR = Vector3.Lerp(segA, segB, 0.5f); LastRigPalmHalfAxesR = new Vector3(wW, hW, Vector3.Distance(segA, segB) * 0.5f + 0.018f); LastRigPalmUpR = upA;
                        LastRigPalmSeg2CR = Vector3.Lerp(wPos, f1C, 0.68f); LastRigPalmHalf2R = new Vector3(wP, hP, Vector3.Distance(wPos, f1C) * 0.5f + 0.016f); LastRigPalmAx2R = (segC - segB).normalized; LastRigPalmUp2R = upB;
                        LastRigFingerSegCR = Vector3.Lerp(segC, fTip, 0.60f) - upD * 0.019f; LastRigSeg1AxesR = new Vector3(wF * 1.06f, hF * 1.36f, Vector3.Distance(segC, fTip) * 0.5f + 0.032f); LastRigAxS1R = axD; LastRigSeg1UpR = upD;
                        LastRigSeg2CR = Vector3.Lerp(f1C, fTip, 0.24f) - bN0 * 0.010f; LastRigSeg2AxesR = new Vector3(wF * 1.05f, hF * 1.12f, Vector3.Distance(segB, segC) * 0.5f + 0.026f); LastRigAxS2R = (fTip - f1C).normalized; LastRigSeg2UpR = (bN0 - LastRigAxS2R * Vector3.Dot(bN0, LastRigAxS2R)).normalized;
                        LastRigThumbCR = thC; LastRigThumbAxR = thA; LastRigThumbHalfR = hasTh ? 0.028f : 0f;
                        LastRigThumbUpStoreR = upB;
                        LastRigWristR = wPos - toElbow * 0.010f; LastRigSleeveDirR = toElbow; LastRigSleeveHalfR = new Vector2(0.044f, 0.044f); LastRigSleeveUpR = upA;
                        LastRigGloveR = true;
                    }
                    Debug.Log($"[HDDetail] BoneGlove {side}: wrist={wPos.ToString("F3")} f1={f1C.ToString("F3")} f3={f3C.ToString("F3")} fore={tF.position.ToString("F3")} jCnt={jGroups.Count}");
                }
            }
            LastRigGloveOk = LastRigGloveL && LastRigGloveR;

            // Knees from exact IK knee joints lLeg / rLeg (Mixamo Leg bone origin IS the knee joint!)
            for (int ki = 0; ki < 2; ki++)
            {
                Transform tK = BOf(rr, vr, ki == 0 ? "lLeg" : "rLeg", ki == 0 ? "mixamorig_LeftLeg" : "mixamorig_RightLeg");
                Transform tUp = BOf(rr, vr, ki == 0 ? "lUpLeg" : "rUpLeg", ki == 0 ? "mixamorig_LeftUpLeg" : "mixamorig_RightUpLeg");
                Transform tFt = BOf(rr, vr, ki == 0 ? "lFoot" : "rFoot", ki == 0 ? "mixamorig_LeftFoot" : "mixamorig_RightFoot");
                if (tK == null) continue;
                Vector3 kC = tK.position;
                Vector3 uDown = (tUp != null ? (kC - tUp.position).normalized : Vector3.down);
                Vector3 lDown = (tFt != null ? (tFt.position - kC).normalized : Vector3.down);
                Vector3 kOut = (uDown - lDown);
                kOut.y = 0f;
                if (kOut.sqrMagnitude < 1e-4f)
                {
                    // fallback: forward along bike front + slightly outward
                    Vector3 lf = FindDeep(vr, "EB_Steer_Light") != null ? (FindDeep(vr, "EB_Steer_Light").position - vr.position) : Vector3.forward;
                    lf.y = 0f; kOut = lf.normalized;
                }
                kOut.Normalize();
                Vector3 upK = (uDown - kOut * Vector3.Dot(uDown, kOut)).normalized; // along thigh toward hip (up-back), pad symmetry fine
                if (upK.sqrMagnitude < 1e-4f) upK = Vector3.up;
                float kLatOff = ki == 0 ? -0.012f : 0.012f;
                Vector3 kLatAx = Vector3.Cross(upK, kOut).normalized;
                Vector3 kSurf = kC + kOut * 0.050f + kLatAx * kLatOff - upK * 0.012f;
                if (ki == 0) { LastRigKneeSurfL = kSurf; LastRigKneeOutL = kOut; LastRigKneeAxisL = upK; LastRigKneeHalfWL = 0.044f; LastRigKneeHalfHL = 0.052f; LastRigAnkleL = tFt != null ? tFt.position : (kC + lDown * 0.3f); }
                else { LastRigKneeSurfR = kSurf; LastRigKneeOutR = kOut; LastRigKneeAxisR = upK; LastRigKneeHalfWR = 0.044f; LastRigKneeHalfHR = 0.052f; }
            }
            LastRigKneeOk = true;
            LastRigElbowOk = false;
        }
        catch (Exception exRig) { Debug.LogWarning("[HDDetail] BoneChain fit failed: " + exRig.Message); }

            // --- 4c. riderGloves：直接按真实裸手顶点云包络做连指拳套，100% 覆盖手掌与全部外露裸指 ---
            int _t0 = TotalTrisNow();
            for (int hi = 0; hi < 2; hi++)
            {
                Transform hbG = BOf(rr, vr, hi == 0 ? "lHand" : "rHand", null) ?? vr;
                Builder bGlv = G(hbG, _mBlackPlastic);
                Builder bRedG = G(hbG, _mRedCaliper);
                Builder bChr = G(hbG, _mChrome);

                if (hi == 0 ? LastRigGloveL : LastRigGloveR)
                {
                    bGlv = G(hbG, _mBlackPlastic);
                    bRedG = G(hbG, _mRedCaliper);
                    bChr = G(hbG, _mChrome);

                    // 1. Palm dorsal shell (covers wrist -> knuckles)
                    Vector3 pc = hi == 0 ? LastPalmShellCL : LastPalmShellCR;
                    Vector3 pax = hi == 0 ? LastPalmShellAxL : LastPalmShellAxR;
                    Vector3 pup = hi == 0 ? LastPalmShellUpL : LastPalmShellUpR;
                    Vector3 knuckles = pc + (pax.z) * Vector3.forward; // compute axis from stored direction via tip
                    Vector3 wristC = hi == 0 ? LastRigWristL : LastRigWristR;
                    Vector3 slD = hi == 0 ? LastRigSleeveDirL : LastRigSleeveDirR;
                    Vector3 wTrue = wristC + slD * 0.010f;
                    Vector3 pDir = (pc - wTrue); pDir = pDir.sqrMagnitude > 1e-6f ? pDir.normalized : Vector3.forward;
                    Quaternion qPalm = Quaternion.LookRotation(pDir, pup);
                    Vector3 upP = qPalm * Vector3.up;
                    SuperEllipsoidBox(bGlv, pc, pax, qPalm, 0.58f, 30, 22);

                    // 2. Four finger leather tubes following EACH finger's own exact bone chain (center line = bone!)
                    List<List<Vector3>> fcs = hi == 0 ? LastFingerCurvesL : LastFingerCurvesR;
                    List<float> frs = hi == 0 ? LastFingerRadsL : LastFingerRadsR;
                    for (int fi = 0; fi < fcs.Count; fi++)
                    {
                        List<Vector3> cpList = fcs[fi];
                        if (cpList == null || cpList.Count < 2) continue;
                        float rad = frs[fi];
                        SmoothCapsuleTube(bGlv, cpList, rad, 20);
                    }

                    // 3. Thumb cap along thumb chain
                    float thH = hi == 0 ? LastRigThumbHalfL : LastRigThumbHalfR;
                    if (thH > 0.01f)
                    {
                        Vector3 thC = hi == 0 ? LastRigThumbCL : LastRigThumbCR;
                        Vector3 thA = hi == 0 ? LastRigThumbAxL : LastRigThumbAxR;
                        List<Vector3> thPts = new List<Vector3> { Vector3.Lerp(wTrue, thC, 0.5f) - thA * 0.01f, thC, thC + thA * 0.024f };
                        SmoothCapsuleTube(bGlv, thPts, 0.019f, 18);
                    }

                    // 4. Dorsal carbon-style protector pad + red accent on top of palm shell (between knuckles, behind finger tubes)
                    Vector3 dPadC = pc + upP * (pax.y * 0.96f) - pDir * 0.004f;
                    SuperEllipsoidBox(bGlv, dPadC, new Vector3(0.031f, 0.005f, pax.z * 0.45f), qPalm, 0.52f, 20, 12);
                    SuperEllipsoidBox(bRedG, dPadC + upP * 0.0045f, new Vector3(0.015f, 0.0028f, pax.z * 0.25f), qPalm, 0.5f, 16, 10);

                    // 5. Continuous smooth forearm sleeve cuff (proven clean)
                    Vector3 slStart = wristC + slD * 0.004f;
                    Vector3 slU = hi == 0 ? LastRigSleeveUpL : LastRigSleeveUpR;
                    // Build quaternion where local +Y == -slD (from wrist toward forearm sleeve)
                    Vector3 sUpY = (-slD).normalized;
                    Vector3 sFwdZ = (slU - sUpY * Vector3.Dot(slU, sUpY));
                    if (sFwdZ.sqrMagnitude < 1e-6f) sFwdZ = Vector3.up - sUpY * sUpY.y;
                    sFwdZ.Normalize();
                    Quaternion qSl = Quaternion.LookRotation(sFwdZ, sUpY);
                    bGlv.RoundedStack(slStart, qSl, 0.088f, 0.068f, 0.084f,
                        new float[] { 0f, 0.15f, 0.45f, 0.80f, 1f },
                        new float[] { 0.86f, 0.95f, 1.0f, 1.06f, 1.08f },
                        new float[] { 0.86f, 0.95f, 1.0f, 1.06f, 1.08f }, 0.62f);
                    // Wrist strap band around cuff (local Z along arm slD, local Y along slU)
                    Vector3 sLat = Vector3.Cross(slU, slD).normalized;
                    Vector3 sUpOrtho = Vector3.Cross(slD, sLat).normalized;
                    Quaternion qBand = Quaternion.LookRotation(slD, sUpOrtho);
                    SuperEllipsoidBox(bGlv, slStart - slD * 0.030f, new Vector3(0.048f, 0.045f, 0.009f), qBand, 0.58f, 22, 14);
                    SuperEllipsoidBox(bRedG, slStart - slD * 0.030f + sUpOrtho * 0.043f, new Vector3(0.014f, 0.004f, 0.007f), qBand, 0.5f, 14, 10);
                    continue;
                }

                List<Vector3> hpts = hi == 0 ? handPtsL : handPtsR;
                Vector3 wrist = hi == 0 ? wristWL : wristWR;
                Vector3 palmC = hi == 0 ? palmL : palmR;
                Vector3 inD = hi == 0 ? R : -R;

                Vector3 inDD = hi == 0 ? R : -R;
                Vector3 outSideD = hi == 0 ? (-R) : R;
                if (HasSurfCalib && TrueBaseGround_W.sqrMagnitude > 0.1f)
                {
                    Vector3 pv = palmC - TrueBaseGround_W; pv.y = 0f;
                    Vector3 fK = TrueF_W.sqrMagnitude > 0.5f ? TrueF_W : F;
                    pv -= Vector3.Project(pv, fK);
                    if (pv.magnitude > 0.04f) outSideD = pv.normalized;
                }
                // 手指方向：自然下垂握把角（向下 0.60、向车头前 0.80），与解剖裸手四指一致
                Vector3 fingerDir = HasSurfCalib ? (hi == 0 ? CalFingerDirL : CalFingerDirR) : (Vector3.down * 0.80f - F * 0.15f + inDD * 0.45f).normalized;
                Vector3 backUp = HasSurfCalib ? (Vector3.up * 0.82f + outSideD * 0.44f) : (Vector3.up * 0.88f + outSideD * 0.42f);
                Vector3 upN = backUp - fingerDir * Vector3.Dot(backUp, fingerDir);
                upN.Normalize();
                Vector3 latAx = Vector3.Cross(upN, fingerDir).normalized;
                Quaternion gRot = Quaternion.LookRotation(fingerDir, upN);

                float distG = hi == 0 ? CalDistL : CalDistR;
        Vector3 hAxes = HasSurfCalib ? new Vector3(0.052f, 0.038f, 0.068f) : new Vector3(0.054f, 0.040f, 0.092f);
                Vector3 cH = HasSurfCalib ? (palmC + upN * 0.004f) : (palmC - fingerDir * 0.010f);
                SmoothEllipsoid(bGlv, cH, hAxes, gRot, 36, 24);
                // 指尖圆头封口球（进一步外探 0.065m，封死四指末端）
                SmoothEllipsoid(bGlv, cH + fingerDir * (HasSurfCalib ? 0.042f : 0.046f), HasSurfCalib ? new Vector3(0.048f, 0.034f, 0.034f) : new Vector3(0.049f, 0.036f, 0.046f), gRot, 28, 20);
                // 四道立体指背压纹
                for (int fk = 0; fk < 4; fk++)
                {
                    float offL = (fk - 1.5f) * 0.023f;
                    Vector3 rA = cH + latAx * offL + fingerDir * 0.020f + upN * 0.038f;
                    Vector3 rB = cH + latAx * offL + fingerDir * 0.088f + upN * 0.030f;
                    CurveTube(bGlv, new List<Vector3> { rA, (rA + rB) * 0.5f + upN * 0.002f, rB }, 0.0032f, 6);
                }
                // 拇指侧护套（在靠车中线侧 inDD）
                SmoothEllipsoid(bGlv, cH + inDD * 0.048f - upN * 0.008f - fingerDir * 0.014f, new Vector3(0.018f, 0.016f, 0.034f), gRot, 18, 12);
                // 手背红色立体护壳 + 2 颗银铆钉
                SmoothEllipsoid(bRedG, cH + upN * (hAxes.y * 0.97f) - fingerDir * 0.020f, new Vector3(0.022f, 0.008f, 0.032f), gRot, 22, 14);
                bChr.Cyl(cH + upN * (hAxes.y * 1.05f) - fingerDir * 0.030f - latAx * 0.008f, cH + upN * (hAxes.y * 1.05f + 0.004f) - fingerDir * 0.030f - latAx * 0.008f, 0.003f, 0.003f, 8, true);
                bChr.Cyl(cH + upN * (hAxes.y * 1.05f) - fingerDir * 0.030f + latAx * 0.008f, cH + upN * (hAxes.y * 1.05f + 0.004f) - fingerDir * 0.030f + latAx * 0.008f, 0.003f, 0.003f, 8, true);
                // 腕口皮质收口环
                bGlv.Torus(cH - fingerDir * (HasSurfCalib ? 0.062f : 0.066f), fingerDir, HasSurfCalib ? 0.039f : 0.033f, 0.0055f, 26, 8);
            }
            _lastPartTris["riderGloves"] += TotalTrisNow() - _t0;
        }

                // ================= 5. bodyPanelSeamsTrim（脚踏防滑垫防滑钉+射线贴面铭牌饰条+饱满后红减震，挂 vr） =================
        float pegY = Mathf.Clamp((POf(tLFoot, baseGround + Vector3.up * 0.15f).y + POf(tRFoot, baseGround + Vector3.up * 0.15f).y) * 0.5f - groundY - 0.085f, 0.20f, 0.36f);
        {
            int _t0 = TotalTrisNow();
            Builder bBlkB = G(vr, _mBlackPlastic);
            Builder bRubB = G(vr, _mRubber);
            Builder bAlB = G(vr, _mAlloy);
            Builder bChrB = G(vr, _mChrome);

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 padC = baseGround + R * (side * 0.165f) + Vector3.up * pegY + F * (-0.02f);
                Quaternion padRot = Quaternion.LookRotation(F, Vector3.up);
                bRubB.RoundedStack(padC - Vector3.up * 0.006f, padRot, 0.108f, 0.010f, 0.24f,
                    new float[] { 0f, 0.5f, 1f }, new float[] { 1f, 1f, 1f }, new float[] { 1f, 1f, 1f }, 0.45f);
                for (int ix = 0; ix < 3; ix++)
                {
                    for (int iz = 0; iz < 4; iz++)
                    {
                        Vector3 np = padC + R * ((ix - 1) * 0.028f) + F * ((iz - 1.5f) * 0.050f);
                        bAlB.Cyl(np, np + Vector3.up * 0.006f, 0.0040f, 0.0036f, 8, true);
                    }
                }
            }

            // 后双减震饱满红弹簧（coilR 加大、管径减小让红弹簧更醒目饱满）
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 rLow = axR + R * (side * 0.128f) + Vector3.up * 0.01f - F * 0.01f;
                Vector3 rDir = (-F * 0.42f + Vector3.up * 0.9075f).normalized;
                Vector3 rHigh = rLow + rDir * 0.30f;
                bBlkB.Cyl(rLow, rHigh, 0.016f, 0.016f, 16, true);
                Builder bRedB = G(vr, _mRedCaliper);
                bRedB.Helix(rLow + rDir * 0.045f, rLow + rDir * 0.265f, 0.031f, 0.0066f, 6.5f, 20);
                bRedB.Cyl(rLow + rDir * 0.034f, rLow + rDir * 0.048f, 0.037f, 0.037f, 24, true);
                bRedB.Cyl(rLow + rDir * 0.262f, rLow + rDir * 0.278f, 0.037f, 0.037f, 24, true);
            }
            _lastPartTris["bodyPanelSeamsTrim"] += TotalTrisNow() - _t0;
        }

                // ================= 6. licensePlate3D（紧贴原车牌照外表面的一体闭合 3D 圆角金属框+4 螺丝+支架，挂 vr） =================
        Vector3 plateAnchor;
        {
            int _t0 = TotalTrisNow();
            Renderer plateR = FindRend(rends, "Plate", "License");
            Vector3 pc = (plateR != null) ? plateR.bounds.center : (axR - F * 0.17f + Vector3.up * 0.56f);
            float plateH = Mathf.Clamp(pc.y - groundY, 0.34f, 0.95f);
            pc.y = groundY + plateH;
            Vector3 outDir = (-F).normalized;
            float fExtP = plateR != null ? (Mathf.Abs(plateR.bounds.extents.z * F.z) + Mathf.Abs(plateR.bounds.extents.x * F.x)) : 0.004f;
            plateAnchor = pc + outDir * (fExtP + 0.004f);

            Builder bBlkP = G(vr, _mBlackPlastic);
            Builder bChrP = G(vr, _mChrome);
            Builder bTailP = G(vr, _mTailRed);

            // 一体闭合圆角矩形外框（外黑框+内镀铬细亮条双线闭合，绝对无接缝错位）
            float fwW = 0.198f, fwH = 0.126f, crR = 0.016f;
            List<Vector3> outerLoop = new List<Vector3>();
            List<Vector3> innerLoop = new List<Vector3>();
            Vector2[] corners = { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(-1, -1), new Vector2(1, -1) };
            float[] startAng = { 0f, 90f, 180f, 270f };
            for (int ci = 0; ci < 4; ci++)
            {
                Vector2 sg = corners[ci];
                Vector3 cc = plateAnchor + R * (sg.x * (fwW * 0.5f - crR)) + Vector3.up * (sg.y * (fwH * 0.5f - crR));
                for (int k = 0; k <= 6; k++)
                {
                    float ang = (startAng[ci] + k * 15f) * Mathf.Deg2Rad;
                    Vector3 dirC = R * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang);
                    outerLoop.Add(cc + dirC * crR);
                }
            }
            // 闭合环：沿闭合点列直接画 Tube（首尾各补一点保证封口无缝）
            outerLoop.Add(outerLoop[0]);
            CurveTube(bBlkP, outerLoop, 0.0068f, 10);

            // 内圈 1mm 细镀铬内框
            float iwW = fwW - 0.022f, iwH = fwH - 0.022f, icr = 0.012f;
            for (int ci = 0; ci < 4; ci++)
            {
                Vector2 sg = corners[ci];
                Vector3 cc = plateAnchor + R * (sg.x * (iwW * 0.5f - icr)) + Vector3.up * (sg.y * (iwH * 0.5f - icr));
                for (int k = 0; k <= 5; k++)
                {
                    float ang = (startAng[ci] + k * 18f) * Mathf.Deg2Rad;
                    Vector3 dirC = R * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang);
                    innerLoop.Add(cc + dirC * icr + outDir * 0.004f);
                }
            }
            innerLoop.Add(innerLoop[0]);
            bChrP.Tube(SmoothCurve(innerLoop, 4), 0.0024f, 8);

            // 4 颗固定螺丝
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    Vector3 sc = plateAnchor + R * (sx * 0.078f) + Vector3.up * (sy * 0.044f) + outDir * 0.003f;
                    bChrP.Cyl(sc - outDir * 0.002f, sc + outDir * 0.0035f, 0.0046f, 0.0042f, 12, true);
                }
            }
            CurveTube(bBlkP, new List<Vector3> {
                plateAnchor + Vector3.up * 0.064f - F * 0.045f,
                plateAnchor + Vector3.up * 0.070f - F * 0.018f,
                plateAnchor + Vector3.up * 0.060f
            }, 0.007f, 8);
            bTailP.RoundedStack(plateAnchor + Vector3.up * (fwH * 0.5f - 0.002f) + outDir * 0.002f - Vector3.up * 0.004f, Quaternion.LookRotation(outDir, Vector3.up), 0.09f, 0.005f, 0.004f,
                new float[] { 0f, 1f }, new float[] { 1f, 1f }, new float[] { 1f, 1f }, 0.5f);
            LastPlateW = plateAnchor;
            _lastPartTris["licensePlate3D"] += TotalTrisNow() - _t0;
        }

                // ================= 7. riderTorsoSuit（挂 tSpine2 胸骨：加宽加厚机能骑行马甲完整包住格子衬衫，胸甲按表面精确贴合） =================
        {
            int _t0 = TotalTrisNow();
            Transform mountT = tSpine2 != null ? tSpine2 : boneHips;
            Vector3 hipsP = POf(tHips, baseGround + Vector3.up * 0.80f - F * 0.10f);
            Vector3 neckP = POf(tNeck, hipsP + Vector3.up * 0.48f);
            Vector3 shL = POf(tLArm, hipsP + Vector3.up * 0.40f - R * 0.20f);
            Vector3 shR = POf(tRArm, hipsP + Vector3.up * 0.40f + R * 0.20f);
            Vector3 upT = neckP - hipsP;
            if (upT.magnitude < 0.2f) upT = Vector3.up * 0.48f;
            upT.Normalize();
            Vector3 frontT = F - Vector3.Project(F, upT);
            if (frontT.sqrMagnitude < 1e-4f) frontT = Vector3.forward - Vector3.Project(Vector3.forward, upT);
            frontT.Normalize();
            Vector3 rightT = Vector3.Cross(upT, frontT).normalized;
            if (Vector3.Dot(rightT, shR - shL) < 0f) rightT = -rightT;
            Quaternion tRot = Quaternion.LookRotation(frontT, upT);

            Builder bSuit = G(mountT, _mJacketFabric);
            Builder bBlkS = G(mountT, _mBlackPlastic);
            Builder bRefS = G(mountT, _mReflective);
            Builder bAccS = G(mountT, _mSuitAccent);
            Builder bChrS = G(mountT, _mChrome);

            float torsoH = Vector3.Distance(neckP, hipsP);
            Vector3 baseC = hipsP - upT * 0.085f - frontT * 0.006f;
            float loftH = torsoH + 0.095f;
            float wChest = Mathf.Clamp(Vector3.Distance(shL, shR) * 1.30f, 0.48f, 0.60f);
            float dChest = 0.335f; // 足够包裹衬衫胸背厚度
            const float sq = 0.80f; // 超椭圆指数幂（接近圆角矩形）
            float[] levels = { 0f, 0.10f, 0.22f, 0.38f, 0.54f, 0.68f, 0.80f, 0.90f, 0.97f, 1.0f };
            float[] su = { 1.00f, 1.03f, 1.04f, 1.06f, 1.08f, 1.06f, 1.00f, 0.88f, 0.62f, 0.54f };
            float[] sv = { 1.00f, 1.02f, 1.05f, 1.08f, 1.10f, 1.08f, 1.02f, 0.92f, 0.74f, 0.64f };
            bSuit.RoundedStack(baseC, tRot, wChest, loftH, dChest, levels, su, sv, sq);

            // 立领（加大包住原格子衬衫领）
            bSuit.RoundedStack(neckP - upT * 0.028f - frontT * 0.005f, tRot, 0.182f, 0.068f, 0.178f,
                new float[] { 0f, 0.45f, 1f }, new float[] { 1.04f, 1f, 0.92f }, new float[] { 1.04f, 1f, 0.92f }, 0.80f);

            // 精确计算超椭圆某横向偏移 u 处的表面法向偏移距离（使胸甲与反光条严丝合缝贴在马甲壳面上）
            System.Func<float, float, float, float, float> surfDepthAt = (uOff, tH, baseD, dScale) =>
            {
                float halfWLoc = (wChest * InterpArr(levels, su, tH) * 0.5f);
                float ratio = Mathf.Clamp01(Mathf.Abs(uOff) / Mathf.Max(0.02f, halfWLoc));
                float p = 2f / sq;
                float inside = Mathf.Max(0.04f, 1f - Mathf.Pow(ratio, p));
                return (baseD * dScale * 0.5f) * Mathf.Pow(inside, 1f / p);
            };

            // 干净中开拉链细齿条 + 左胸上方一枚小巧金属徽标（避开白色反光条，不压条不挡视线）
            {
                Vector3 zBot = hipsP + frontT * (dChest * 0.50f + 0.003f);
                Vector3 zTop = neckP - upT * 0.04f + frontT * (dChest * 0.44f + 0.003f);
                CurveTube(bBlkS, new List<Vector3> { zBot, zTop }, 0.004f, 6);
                Vector3 tBadge = Vector3.Lerp(hipsP, neckP, 0.80f);
                Vector3 bPos = tBadge - rightT * (wChest * 0.17f) + frontT * (dChest * 0.49f);
                RBox(bChrS, bPos, rightT, upT, new Vector3(0.036f, 0.020f, 0.005f));
            }

            // 两道环绕整圈反光条（贴超椭圆外表面，仅比壳面外扩 4mm）
            float[] bandT = { 0.20f, 0.66f };
            for (int bi = 0; bi < bandT.Length; bi++)
            {
                float tB = bandT[bi];
                bRefS.RoundedStack(baseC + upT * (loftH * (tB - 0.012f / loftH)), tRot,
                    wChest * InterpArr(levels, su, tB) + 0.008f, 0.024f, dChest * InterpArr(levels, sv, tB) + 0.008f,
                    new float[] { 0f, 1f }, new float[] { 1f, 1f }, new float[] { 1f, 1f }, sq);
            }

            // 前中缝拉链与银色拉头（贴正中表面）
            float zSurf = dChest * InterpArr(levels, sv, 0.5f) * 0.5f + 0.004f;
            Vector3 z0 = baseC + frontT * (dChest * InterpArr(levels, sv, 0.08f) * 0.5f + 0.004f) + upT * (loftH * 0.08f);
            Vector3 z1 = baseC + frontT * (dChest * InterpArr(levels, sv, 0.50f) * 0.5f + 0.004f) + upT * (loftH * 0.50f);
            Vector3 z2 = baseC + frontT * (dChest * InterpArr(levels, sv, 0.92f) * 0.5f + 0.004f) + upT * (loftH * 0.92f);
            CurveTube(bBlkS, new List<Vector3> { z0, z1, z2 }, 0.0042f, 8);
            RBox(bChrS, z1 + upT * 0.03f, rightT, upT, new Vector3(0.011f, 0.020f, 0.007f));

            // 侧缝青蓝运动撞色嵌条
            for (int side = -1; side <= 1; side += 2)
            {
                List<Vector3> sidePts = new List<Vector3>();
                for (int k = 0; k <= 5; k++)
                {
                    float tt = 0.10f + k * 0.13f;
                    float hw = wChest * InterpArr(levels, su, tt) * 0.5f + 0.003f;
                    sidePts.Add(baseC + upT * (loftH * tt) + rightT * (side * hw) + frontT * 0.02f);
                }
                CurveTube(bAccS, sidePts, 0.0050f, 8);
            }
            _lastPartTris["riderTorsoSuit"] += TotalTrisNow() - _t0;
        }

                // ================= 8. riderVisorHelmet（挂 tHead 头骨：珍珠白全盔+电镀面罩+护颚+风道） =================
        Vector3 helmetCenterW = Vector3.zero;
        {
            int _t0 = TotalTrisNow();
            Vector3 headBase = POf(tHead, baseGround + Vector3.up * 1.40f + F * 0.12f);
            Vector3 neckBase = POf(tNeck, headBase - Vector3.up * 0.14f);
            Vector3 headUp = headBase - neckBase;
            if (headUp.magnitude < 0.05f) headUp = Vector3.up;
            headUp.Normalize();
            Vector3 headFwd = F - Vector3.Project(F, headUp);
            if (headFwd.sqrMagnitude < 1e-4f) headFwd = Vector3.ProjectOnPlane(Vector3.forward, headUp);
            headFwd.Normalize();
            Vector3 headRight = Vector3.Cross(headUp, headFwd).normalized;
            Quaternion headRot = Quaternion.LookRotation(headFwd, headUp);

            Vector3 hc = headBase + headUp * 0.104f + headFwd * 0.006f;
            helmetCenterW = hc;
            Vector3 radii = new Vector3(0.124f, 0.130f, 0.142f);

            Builder bHelm = G(tHead != null ? tHead : boneHips, _mHelmetPearl);
            Builder bVis = G(tHead != null ? tHead : boneHips, _mVisor);
            Builder bBlkH = G(tHead != null ? tHead : boneHips, _mBlackPlastic);
            Builder bChrH = G(tHead != null ? tHead : boneHips, _mChrome);
            Transform hBone = tHead != null ? tHead : boneHips;

            // 主盔壳（珍珠白高亮漆）
            SmoothEllipsoid(bHelm, hc, radii, headRot, 44, 32);

            // 电镀深色大面罩（贴合主壳球面外侧 3mm）
            Vector3 visC = hc + headFwd * 0.003f;
            Vector3 visR = new Vector3(radii.x + 0.003f, radii.y + 0.003f, radii.z + 0.003f);
            bVis.VisorShell(visC, visR, headRot, 63f, -20f, 24f, 0.004f);

            // 面罩上下沿黑胶包边（沿精确球冠经纬线采样画平滑细管）
            List<Vector3> topRim = new List<Vector3>(), botRim = new List<Vector3>();
            for (int k = 0; k <= 28; k++)
            {
                float yd = Mathf.Lerp(-63f, 63f, k / 28f) * Mathf.Deg2Rad;
                float pt = 24f * Mathf.Deg2Rad;
                Vector3 lp = new Vector3(Mathf.Sin(yd) * Mathf.Cos(pt) * visR.x, Mathf.Sin(pt) * visR.y, Mathf.Cos(yd) * Mathf.Cos(pt) * visR.z);
                topRim.Add(visC + headRot * lp);
                float pb = -20f * Mathf.Deg2Rad;
                Vector3 lb = new Vector3(Mathf.Sin(yd) * Mathf.Cos(pb) * visR.x, Mathf.Sin(pb) * visR.y, Mathf.Cos(yd) * Mathf.Cos(pb) * visR.z);
                botRim.Add(visC + headRot * lb);
            }
            CurveTube(bBlkH, topRim, 0.0028f, 6);
            CurveTube(bBlkH, botRim, 0.0032f, 6);
            // 镜片两侧快拆旋钮
            for (int side = -1; side <= 1; side += 2)
            {
                float yd = side * 63f * Mathf.Deg2Rad, pa = 4f * Mathf.Deg2Rad;
                Vector3 lp = new Vector3(Mathf.Sin(yd) * Mathf.Cos(pa) * visR.x, Mathf.Sin(pa) * visR.y, Mathf.Cos(yd) * Mathf.Cos(pa) * visR.z);
                Vector3 np = visC + headRot * lp;
                Vector3 nOut = (headRot * new Vector3(Mathf.Sin(yd), 0f, Mathf.Cos(yd))).normalized;
                bChrH.Cyl(np - nOut * 0.002f, np + nOut * 0.006f, 0.009f, 0.008f, 16, true);
            }

            // 下巴护颚前突壳（一体珍珠白运动全盔下巴）+ 三条进气黑格栅
            Vector3 jawC = hc + headFwd * 0.006f;
            Vector3 jawR = new Vector3(radii.x + 0.003f, radii.y - 0.002f, radii.z + 0.016f);
            bHelm.VisorShell(jawC + headFwd * 0.004f - headUp * 0.004f, jawR, headRot, 58f, -48f, -7f, 0.011f);
            // Clean chin bar without tiny vent tubes

            // 头顶双进风道、下巴帽檐沿与后部小尾翼
            // Smooth clean helmet crown (no protruding dark vent dots)
            Vector3 spoilerC = hc - headFwd * (radii.z * 0.94f) - headUp * 0.004f;
            SmoothEllipsoid(bBlkH, spoilerC, new Vector3(0.048f, 0.013f, 0.024f), headRot, 20, 12);
                    _lastPartTris["riderVisorHelmet"] += TotalTrisNow() - _t0;
        }

        // ================= 9. riderProtectors（护肘+护膝长款护具，挂骨盆骨，随骑行躯干稳定） =================
        Vector3 kneeLW = POf(tLShin, baseGround + Vector3.up * 0.60f + F * 0.18f - R * 0.15f);
        Vector3 footLW = POf(tLFoot, baseGround + Vector3.up * 0.13f - F * 0.02f - R * 0.18f);
        // ================= 9. riderProtectors（护肘/护膝全部用蒙皮皮肤点云定位真实关节表面，挂 vr） =================
        {
            int _t0 = TotalTrisNow();
            List<Vector3> pantsPts = GetStaticMeshWorldPoints(riderSearchRoot, new string[] { "Rider_Pants" });
            if (pantsPts.Count < 100) pantsPts = darkBodyPts;
            Vector3 midHips = Vector3.Lerp(wristWL, wristWR, 0.5f); // 用两手中心水平投影做左右分界参考
            Vector3 centerXZ = new Vector3((palmL.x + palmR.x) * 0.5f, groundY, (palmL.z + palmR.z) * 0.5f);

            pantsPts = GetStaticMeshWorldPoints(riderSearchRoot, new string[] { "Rider_Pants" });
            if (pantsPts.Count < 100) pantsPts = darkBodyPts;
            centerXZ = new Vector3((palmL.x + palmR.x) * 0.5f, groundY, (palmL.z + palmR.z) * 0.5f);

            for (int ei = 0; ei < 2; ei++)
            {
                Vector3 shP = POf(ei == 0 ? tLArm : tRArm, baseGround + Vector3.up * 1.35f + R * (ei == 0 ? -0.20f : 0.20f));
                Vector3 wrP = ei == 0 ? wristWL : wristWR;
                Vector3 latOut = R * (ei == 0 ? -1f : 1f);
                Vector3 elC = Vector3.Lerp(shP, wrP, 0.52f) + latOut * 0.026f - F * 0.012f;
                Vector3 foreAxis = (wrP - shP).normalized;
                Vector3 pushDir = (latOut * 0.72f - F * 0.45f + Vector3.up * 0.52f).normalized;
                Quaternion elRot = Quaternion.LookRotation(pushDir, foreAxis);
                Vector3 ec = elC + pushDir * 0.026f;
                if (LastRigElbowOk)
                {
                    ec = ei == 0 ? LastRigElbowCL : LastRigElbowCR;
                    pushDir = ei == 0 ? LastRigElbowPostL : LastRigElbowPostR;
                    Vector3 eUpR = ei == 0 ? LastRigElbowUpL : LastRigElbowUpR;
                    elRot = Quaternion.LookRotation(pushDir, eUpR);
                }
                Builder bBlkP = G(vr, _mBlackPlastic);
                Builder bRedP = G(vr, _mRedCaliper);
                if (LastRigElbowOk)
                {
                    Transform ebT = ei == 0 ? LastRigElbowBoneL : LastRigElbowBoneR;
                    if (ebT != null) { bBlkP = G(ebT, _mBlackPlastic); bRedP = G(ebT, _mRedCaliper); }
                }
                SmoothEllipsoid(bBlkP, ec, LastRigElbowOk ? new Vector3(0.034f, 0.045f, 0.018f) : new Vector3(0.038f, 0.048f, 0.020f), elRot, 28, 20);
                SmoothEllipsoid(bRedP, ec + pushDir * 0.018f, new Vector3(0.012f, 0.020f, 0.005f), elRot, 16, 10);
                // 贴壳一体边缘防滑压边（就在壳体自身平面内，不悬空）
                if (!LastRigElbowOk) SmoothEllipsoid(bBlkP, ec - pushDir * 0.010f, new Vector3(0.040f, 0.050f, 0.010f), elRot, 28, 16);
                DiagAnchors[ei == 0 ? "ElbowTmpL" : "ElbowTmpR"] = ec;
            }
            for (int ki = 0; ki < 2; ki++)
            {
                float sideSign = ki == 0 ? -1f : 1f; // 左腿在 -R，右腿在 +R
                Vector3 midGround = new Vector3(baseGround.x, groundY, baseGround.z);
                Vector3 footRef = POf(ki == 0 ? tLFoot : tRFoot, baseGround + Vector3.up * 0.14f);
                Vector3 kneeSurf = HasSurfCalib ? ((ki == 0) ? CalKneeL : CalKneeR) : ((ki == 0) ? LastKneeRealL : LastKneeRealR);
                if (!HasVisualCalib)
                    kneeSurf = midGround + R * (sideSign * 0.155f) + F * 0.27f + Vector3.up * 0.64f;
                Vector3 shinAxis = (kneeSurf - footRef).normalized;
                if (shinAxis.sqrMagnitude < 0.1f) shinAxis = Vector3.up;
                // 膝盖外法线：前向外侧水平方向 + 少许侧向
                Vector3 fUseK = HasSurfCalib && TrueF_W.sqrMagnitude > 0.5f ? TrueF_W : F;
                Vector3 rUseK = HasSurfCalib && TrueUlat_W.sqrMagnitude > 0.5f ? TrueUlat_W : R;
                Vector3 kLatOut = kneeSurf - TrueBaseGround_W; kLatOut.y = 0f;
                kLatOut -= Vector3.Project(kLatOut, fUseK);
                if (kLatOut.magnitude < 0.03f) kLatOut = rUseK * sideSign; else kLatOut.Normalize();
                Vector3 kOutRaw = HasSurfCalib ? (fUseK * 0.86f + kLatOut * 0.50f) : (fUseK * 0.78f + rUseK * (sideSign * 0.62f));
                Vector3 kOut = (kOutRaw - Vector3.Project(kOutRaw, shinAxis)).normalized;
                Quaternion kRot = Quaternion.LookRotation(kOut, shinAxis);
                Vector3 kc = kneeSurf + kOut * 0.020f; // 硬壳心位于膝盖裤面外 2.0cm
                    if (LastRigKneeOk)
                    {
                        Vector3 kS = ki == 0 ? LastRigKneeSurfL : LastRigKneeSurfR;
                        Vector3 kO = ki == 0 ? LastRigKneeOutL : LastRigKneeOutR;
                        Vector3 shA = ki == 0 ? LastRigKneeAxisL : LastRigKneeAxisR;
                        Vector3 upK = (shA - kO * Vector3.Dot(shA, kO)).normalized;
                        Quaternion kq = Quaternion.LookRotation(kO, upK);
                        Transform kbT = ki == 0 ? LastRigKneeBoneL : LastRigKneeBoneR;
                        Transform parentK = kbT != null ? kbT : vr;
                        Builder bBkR = G(parentK, _mBlackPlastic);
                        Builder bRdR = G(parentK, _mRedCaliper);
                        float wkF = ki == 0 ? LastRigKneeHalfWL : LastRigKneeHalfWR; if (wkF < 0.03f) wkF = 0.040f;
                        float khF = ki == 0 ? LastRigKneeHalfHL : LastRigKneeHalfHR; if (khF < 0.03f) khF = wkF * 1.12f;
                        SuperEllipsoidBox(bBkR, kS + kO * 0.003f, new Vector3(wkF, khF, 0.017f), kq, 0.58f, 28, 20);
                        SuperEllipsoidBox(bBkR, kS + kO * 0.011f, new Vector3(wkF * 0.82f, khF * 0.86f, 0.014f), kq, 0.58f, 28, 20);
                        SuperEllipsoidBox(bRdR, kS + kO * 0.023f, new Vector3(0.006f, khF * 0.55f, 0.004f), kq, 0.5f, 14, 10);
                        if (ki == 0) LastKneeRealL = kS; else LastKneeRealR = kS;
                        continue;
                    }
                Builder bBlkK = G(vr, _mBlackPlastic);
                Builder bRedK = G(vr, _mRedCaliper);
                // 软垫底圈（贴裤面）+ 立体主硬壳 + 下护胫翼 + 红中脊饰条
                SmoothEllipsoid(bBlkK, kneeSurf + kOut * 0.006f, new Vector3(0.056f, 0.072f, 0.016f), kRot, 28, 18);
                SmoothEllipsoid(bBlkK, kc, new Vector3(0.048f, 0.060f, 0.030f), kRot, 30, 22);
                SmoothEllipsoid(bBlkK, kneeSurf + kOut * 0.014f - shinAxis * 0.075f, new Vector3(0.040f, 0.052f, 0.022f), kRot, 24, 16);
                SmoothEllipsoid(bRedK, kc + kOut * 0.026f, new Vector3(0.015f, 0.034f, 0.006f), kRot, 18, 12);
                // 绑带环心往腿内收 4.2cm，半径贴合腿围不悬空
                // 去掉外绕 Torus 圆环，避免护膝绑带悬空飘出腿外
                if (ki == 0) LastKneeRealL = kc; else LastKneeRealR = kc;
            }
            _lastPartTris["riderProtectors"] += TotalTrisNow() - _t0;
        }

                // ================= 10. riderShoes（运动鞋挂各自脚骨 tLFoot/tRFoot，鞋底踩实脚踏高度） =================
        {
            int _t0 = TotalTrisNow();
            for (int si = 0; si < 2; si++)
            {
                Transform footB = si == 0 ? tLFoot : tRFoot;
                Transform bMount = footB != null ? footB : vr;
                Builder bShoeU = G(bMount, _mBlackPlastic);
                Builder bSole = G(bMount, _mShoeSole);
                Vector3 fa = POf(footB, footLW + (si == 1 ? R * 0.36f : Vector3.zero));
                Quaternion sRot = Quaternion.LookRotation(F, Vector3.up);
                float soleBot = Mathf.Max(groundY + 0.010f, Mathf.Max(pegY + 0.010f, fa.y - 0.086f));
                Vector3 soleC = new Vector3((fa + F * 0.052f).x, soleBot, (fa + F * 0.052f).z);
                bSole.RoundedStack(soleC, sRot, 0.084f, 0.020f, 0.248f,
                    new float[] { 0f, 0.3f, 0.85f, 1f }, new float[] { 0.92f, 1f, 1f, 0.98f }, new float[] { 0.92f, 1f, 1f, 0.99f }, 0.52f);
                Vector3 toeC = soleC + F * 0.068f + Vector3.up * 0.042f;
                Vector3 midC = soleC + F * 0.004f + Vector3.up * 0.058f;
                Vector3 heelC = soleC - F * 0.066f + Vector3.up * 0.078f;
                SmoothEllipsoid(bShoeU, toeC, new Vector3(0.044f, 0.033f, 0.066f), sRot, 24, 16);
                SmoothEllipsoid(bShoeU, midC, new Vector3(0.044f, 0.045f, 0.068f), sRot * Quaternion.Euler(11f, 0f, 0f), 24, 16);
                SmoothEllipsoid(bShoeU, heelC, new Vector3(0.042f, 0.062f, 0.048f), sRot, 24, 16);
                for (int lk = 0; lk < 3; lk++)
                {
                    Vector3 lc = soleC + F * (0.025f - lk * 0.023f) + Vector3.up * (0.092f + lk * 0.004f);
                    CurveTube(bSole, new List<Vector3> { lc - R * 0.028f - Vector3.up * 0.006f, lc, lc + R * 0.028f - Vector3.up * 0.006f }, 0.0034f, 8);
                }
                for (int side = -1; side <= 1; side += 2)
                {
                    CurveTube(bSole, new List<Vector3> {
                        soleC + R * (side * 0.043f) + F * 0.082f + Vector3.up * 0.030f,
                        soleC + R * (side * 0.045f) + F * 0.010f + Vector3.up * 0.038f,
                        soleC + R * (side * 0.041f) - F * 0.072f + Vector3.up * 0.045f
                    }, 0.0030f, 6);
                }
            }
            _lastPartTris["riderShoes"] += TotalTrisNow() - _t0;
        }

                // ================= 统一提交合并网格（严格使用完整 b.t 索引，顶点与法线转换到骨骼局部空间） =================
        int rendererAdded = 0;
        foreach (KeyValuePair<string, GroupMesh> kv in _groups)
        {
            GroupMesh gm = kv.Value;
            if (gm.b.t.Count == 0 || gm.b.v.Count == 0) continue;
            Transform bone = gm.bone != null ? gm.bone : vr;
            Mesh mesh = new Mesh();
            mesh.name = "HD_DetailMesh_" + rendererAdded;
            if (gm.b.v.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            Vector3[] vs = new Vector3[gm.b.v.Count];
            Vector3[] ns = new Vector3[gm.b.v.Count];
            for (int i = 0; i < gm.b.v.Count; i++)
            {
                vs[i] = bone.InverseTransformPoint(gm.b.v[i]);
                Vector3 nn = i < gm.b.n.Count ? gm.b.n[i] : Vector3.up;
                ns[i] = bone.InverseTransformDirection(nn).normalized;
            }
            int[] ts = new int[gm.b.t.Count];
            for (int i = 0; i < ts.Length; i++) ts[i] = gm.b.t[i];
            mesh.vertices = vs;
            mesh.normals = ns;
            mesh.triangles = ts;
            mesh.RecalculateBounds();

            GameObject go = new GameObject("HD_Detail_Part_" + rendererAdded.ToString("D2"));
            go.transform.SetParent(bone, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = gm.mat;
            // 高模小配件不投实时阴影（车身/骑手本体阴影已存在），省阴影 Pass 批次保 P8.1 DC 预算
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;

            int triCount = ts.Length / 3;
            rendererAdded++;
        }

        if (vr.Find(RigRootName) == null)
        {
            GameObject mark = new GameObject(RigRootName);
            mark.transform.SetParent(vr, false);
            mark.transform.localPosition = Vector3.zero;
            mark.transform.localRotation = Quaternion.identity;
            mark.transform.localScale = Vector3.one;
        }
        LastRenderersAdded = rendererAdded + 1; // +1 TextMesh 车牌文字

        int totalTris = 0;
        foreach (int v in _lastPartTris.Values) totalTris += v;
        Debug.Log($"[HDDetail] Applied r9e bone-anchored HD parts: meshes={LastRenderersAdded} tris={totalTris} riderBones={(tHead != null ? "ok" : "fallback")} handL={wL.ToString("F2")} footL={footLW.ToString("F2")}");
        // 诊断锚点登记（仅记录坐标，供特写探针输出屏幕像素坐标做客观核对）
        DiagAnchors.Clear();
        DiagAnchors["Lamp"] = LastLampW;
        DiagAnchors["ForkGoldL"] = LastForkGoldMidW;
        DiagAnchors["Disc"] = LastDiscW;
        DiagAnchors["BarCenter"] = LastBarCenterW;
        DiagAnchors["HandleL"] = handleL;
        DiagAnchors["HandleR"] = handleR;
        DiagAnchors["PalmL"] = palmL;
        DiagAnchors["PalmR"] = palmR;
        DiagAnchors["WristL"] = wristWL;
        DiagAnchors["WristR"] = wristWR;
        DiagAnchors["Plate"] = LastPlateW;
        DiagAnchors["AxleF"] = axF;
        DiagAnchors["Hips"] = vr.position + Vector3.up * 1.0f;
        DiagAnchors["Neck"] = vr.position + Vector3.up * 1.45f;
        DiagAnchors["FootL"] = POf(tLFoot, baseGround + Vector3.up * 0.13f);
        DiagAnchors["ShinBoneL"] = POf(tLShin, baseGround + Vector3.up * 0.5f);
        DiagAnchors["FA_L"] = POf(tLFA, baseGround + Vector3.up * 1.05f);
        DiagAnchors["PantsKneeProbeL"] = palmL;
        DiagAnchors["Neck2"] = POf(tHead, baseGround + Vector3.up * 1.5f);
        DiagAnchors["KneeRealL"] = LastKneeRealL;
        DiagAnchors["KneeRealR"] = LastKneeRealR;

        return new Dictionary<string, int>(_lastPartTris);
    }

    private static float InterpArr(float[] xs, float[] ys, float x)
    {
        if (x <= xs[0]) return ys[0];
        for (int i = 0; i + 1 < xs.Length; i++)
        {
            if (x <= xs[i + 1])
            {
                float t = (x - xs[i]) / Mathf.Max(1e-5f, xs[i + 1] - xs[i]);
                return Mathf.Lerp(ys[i], ys[i + 1], t);
            }
        }
        return ys[ys.Length - 1];
    }


    private static Renderer FindRend(Renderer[] rends, string key1, string key2)
    {
        Renderer best = null;
        for (int i = 0; i < rends.Length; i++)
        {
            Renderer r = rends[i];
            if (r == null || r.name.StartsWith("HD_") || r.transform.name == "VehicleAccessories") continue;
            string n = r.gameObject.name;
            if (key1 != null && n.IndexOf(key1, StringComparison.OrdinalIgnoreCase) >= 0) return r;
            if (key2 != null && key2.Length > 0 && n.IndexOf(key2, StringComparison.OrdinalIgnoreCase) >= 0 && best == null) best = r;
        }
        return best;
    }

    private static Renderer FindRendUnder(Transform root)
    {
        if (root == null) return null;
        Renderer[] rs = root.GetComponentsInChildren<Renderer>(false);
        float bestVol = -1f; Renderer best = null;
        for (int i = 0; i < rs.Length; i++)
        {
            if (rs[i] == null || rs[i].name.StartsWith("HD_")) continue;
            Vector3 s = rs[i].bounds.size;
            float v = s.x * s.y * s.z;
            if (v > bestVol) { bestVol = v; best = rs[i]; }
        }
        return best;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (root == null) return null;
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform r = FindDeep(root.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }


    // ==================================================================
    // 高清特写探针（-hd-detail-probe=<dir>）
    // ==================================================================

    [DefaultExecutionOrder(20000)]
    private sealed class BonePosePin : MonoBehaviour
    {
        private Transform[] _bones;
        private Vector3[] _pos;
        private Quaternion[] _rot;
        public void Setup(Transform[] bones)
        {
            _bones = bones;
            _pos = new Vector3[bones.Length];
            _rot = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                _pos[i] = bones[i] != null ? bones[i].position : Vector3.zero;
                _rot[i] = bones[i] != null ? bones[i].rotation : Quaternion.identity;
            }
        }
        private void LateUpdate()
        {
            if (_bones == null) return;
            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i] != null) _bones[i].SetPositionAndRotation(_pos[i], _rot[i]);
            }
        }
    }

    private bool _pinActive;
    private Vector3 _pinPos;
    private Quaternion _pinRot;
    private RiderController _pinRider;

    private void LateUpdate()
    {
        if (!_pinActive || _pinRider == null) return;
        _pinRider.transform.SetPositionAndRotation(_pinPos, _pinRot);
        _pinRider.SetAutoDrive(false, 0f, 0f, 0f);
        _pinRider.FreezeMotion();
    }

    private static void RenderOffscreenToFile(Camera cam, string filePath)
    {
        RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        rt.antiAliasing = 4;
        rt.Create();
        RenderTexture prevActive = RenderTexture.active;
        cam.targetTexture = rt;
        cam.aspect = 16f / 9f;
        cam.Render();
        RenderTexture.active = rt;
        Texture2D tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0f, 0f, 1920f, 1080f), 0, 0);
        tex.Apply(false, false);
        cam.targetTexture = null;
        RenderTexture.active = prevActive;
        File.WriteAllBytes(filePath, tex.EncodeToPNG());
        UnityEngine.Object.Destroy(tex);
        rt.Release();
        UnityEngine.Object.Destroy(rt);
    }

    private static Vector3 SafeCamPos(Vector3 tgt, Vector3 cp)
    {
        Vector3 cur = cp;
        for (int k = 0; k < 16; k++)
        {
            if (!Physics.CheckSphere(cur, 0.12f, ~0, QueryTriggerInteraction.Ignore)) return cur;
            cur = Vector3.MoveTowards(cur, tgt, Vector3.Distance(cp, tgt) * 0.07f);
        }
        return cur;
    }

    private IEnumerator ProbeRoutine(string dir)
    {
        if (s_probeRunning) yield break;
        s_probeRunning = true;
        Directory.CreateDirectory(dir);
        yield return new WaitForSecondsRealtime(4.0f);

        RiderController rider = FindObjectOfType<RiderController>();
        if (rider == null) { Debug.LogError("[HDDetail] no rider"); Application.Quit(2); yield break; }

        // 保持 timeScale=1：RiderRig LateUpdate 正常驱动手部握把与脚踩踏板 IK！
        Time.timeScale = 1f;
        _pinRider = rider;
        _pinPos = rider.transform.position;
        _pinRot = rider.transform.rotation;
        _pinActive = true;
        rider.SetAutoDrive(false, 0f, 0f, 0f);
        rider.FreezeMotion();

        CityMainlineDirector ml = CityMainlineDirector.Instance;
        if (ml != null) ml.enabled = false; // 防止探针期间弹出事件横幅

        // 清 UI
        Canvas[] canvases = FindObjectsOfType<Canvas>(true);
        for (int i = 0; i < canvases.Length; i++) if (canvases[i] != null) canvases[i].enabled = false;
        CityHud hud = FindObjectOfType<CityHud>();
        if (hud != null) hud.enabled = false;

        Transform vr = rider.visualRoot != null ? rider.visualRoot : rider.transform;
        // 先等骑行 IK、脚踩踏板、手部握把姿态完全稳定 2.2s，再冻结所有骨骼世界位姿后建模，建模与拍照零漂移
        yield return new WaitForSecondsRealtime(2.2f);
        RiderRig rigForPin = rider.GetComponentInChildren<RiderRig>(true) ?? FindObjectOfType<RiderRig>();
        List<Transform> pinList = new List<Transform>();
        string[] pinKeys = { "head", "neck", "hips", "spine1", "spine2", "lShoulder", "rShoulder", "lArm", "rArm", "lForeArm", "rForeArm", "lHand", "rHand", "lUpLeg", "rUpLeg", "lLeg", "rLeg", "lFoot", "rFoot" };
        for (int pk = 0; pk < pinKeys.Length; pk++)
        {
            Transform bt = rigForPin != null ? rigForPin.BoneOf(pinKeys[pk]) : null;
            if (bt != null && !pinList.Contains(bt)) pinList.Add(bt);
        }
        Transform pbSteer = FindDeep(vr, "Bone_Steer"); if (pbSteer != null && !pinList.Contains(pbSteer)) pinList.Add(pbSteer);
        Transform pbBody = FindDeep(vr, "Bone_Body"); if (pbBody != null && !pinList.Contains(pbBody)) pinList.Add(pbBody);
        foreach (Transform extraT in vr.GetComponentsInChildren<Transform>(true))
        {
            if (extraT != null && (extraT.name.IndexOf("Wheel", StringComparison.OrdinalIgnoreCase) >= 0 || extraT.name.IndexOf("Fork", StringComparison.OrdinalIgnoreCase) >= 0) && !pinList.Contains(extraT))
                pinList.Add(extraT);
        }
        GameObject pinGo = new GameObject("HD_BonePosePin");
        BonePosePin bpin = pinGo.AddComponent<BonePosePin>();
        bpin.Setup(pinList.ToArray());
        yield return null;
        yield return new WaitForEndOfFrame();

        // 导出主角 Renderer 清单（局部 R/up/F 坐标系，原点地面）
        try
        {
            Renderer[] allR = vr.GetComponentsInChildren<Renderer>(true);
            Vector3 baseG = new Vector3(rider.transform.position.x, vr.position.y, rider.transform.position.z);
            Vector3 fP = rider.transform.forward; fP.y = 0f; if (fP.sqrMagnitude < 1e-4f) fP = Vector3.forward; fP.Normalize();
            Vector3 rP = Vector3.Cross(Vector3.up, fP).normalized;
            List<string> itemsInv = new List<string>();
            for (int i = 0; i < allR.Length; i++)
            {
                Renderer rrr = allR[i];
                if (rrr == null || rrr.name.StartsWith("HD_")) continue;
                Vector3 c = rrr.bounds.center;
                Vector3 ex = rrr.transform.TransformVector(new Vector3(rrr.bounds.extents.x, 0, 0));
                Vector3 ey = rrr.transform.TransformVector(new Vector3(0, rrr.bounds.extents.y, 0));
                Vector3 ez = rrr.transform.TransformVector(new Vector3(0, 0, rrr.bounds.extents.z));
                float sx = Mathf.Abs(Vector3.Dot(ex, rP)) * 2f + Mathf.Abs(Vector3.Dot(ey, rP)) * 2f + Mathf.Abs(Vector3.Dot(ez, rP)) * 2f;
                float sy = Mathf.Abs(Vector3.Dot(ex, Vector3.up)) * 2f + Mathf.Abs(Vector3.Dot(ey, Vector3.up)) * 2f + Mathf.Abs(Vector3.Dot(ez, Vector3.up)) * 2f;
                float sf = Mathf.Abs(Vector3.Dot(ex, fP)) * 2f + Mathf.Abs(Vector3.Dot(ey, fP)) * 2f + Mathf.Abs(Vector3.Dot(ez, fP)) * 2f;
                float lx = Vector3.Dot(c - baseG, rP);
                float ly = c.y - baseG.y;
                float lz = Vector3.Dot(c - baseG, fP);
                itemsInv.Add(string.Format("{{\"name\":\"{0}\",\"type\":\"{1}\",\"on\":{2},\"posRFU\":[{3:F3},{4:F3},{5:F3}],\"sizeRFU\":[{6:F3},{7:F3},{8:F3}]}}",
                    rrr.name.Replace("\"", ""), rrr.GetType().Name, rrr.enabled ? "true" : "false", lx, ly, lz, sx, sy, sf));
            }
            File.WriteAllText(Path.Combine(dir, "hero-renderers-inventory.json"), "{\n  \"renderers\": [\n" + string.Join(",\n", itemsInv.ToArray()) + "\n  ]\n}");
        }
        catch (Exception exInv) { Debug.LogWarning("inv dump: " + exInv.Message); }

        CaptureOriginalTriangles(rider.transform);
        Dictionary<string, int> partTris = ApplyToVisualRoot(vr);
        yield return null;
        yield return new WaitForEndOfFrame();

        // 隐藏主角周围 10m 内非主角四轮交通车（避免公交/轿车入镜遮挡特写主体），拍完恢复
        List<Renderer> hiddenTraffic = new List<Renderer>();
        MeshRenderer[] mrs = FindObjectsOfType<MeshRenderer>();
        for (int i = 0; i < mrs.Length; i++)
        {
            if (mrs[i] == null || !mrs[i].enabled) continue;
            string n = mrs[i].name.ToLowerInvariant();
            bool isTraffic = n.Contains("city_traffic") || n.Contains("traffic_") || n.Contains("bus") || n.Contains("sedan") || n.Contains("vanmesh") || n.Contains("carmesh") || n.Contains("car_") || n.Contains("taxi");
            if (!isTraffic) continue;
            if (mrs[i].transform.IsChildOf(vr)) continue;
            if (Vector3.Distance(mrs[i].bounds.center, _pinPos) < 14f)
            {
                mrs[i].enabled = false;
                hiddenTraffic.Add(mrs[i]);
            }
        }

        Camera prevMain = Camera.main;
        Camera[] allCams = FindObjectsOfType<Camera>();
        for (int i = 0; i < allCams.Length; i++) if (allCams[i] != null && allCams[i] != prevMain) allCams[i].enabled = false;

        GameObject camGo = new GameObject("HD_ProbeCam");
        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.Skybox;
        cam.cullingMask = ~(1 << 5);
        cam.nearClipPlane = 0.06f;
        cam.farClipPlane = 120f;

        Light fill = null;
        GameObject fillGo = new GameObject("HD_FillLight");
        fill = fillGo.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.intensity = 1.15f;
        fill.color = new Color(1f, 0.97f, 0.92f);
        fill.shadows = LightShadows.None;

        // 重新计算当前骨骼锚点供 6 机位精确对准
        RiderRig rr = rider.GetComponentInChildren<RiderRig>(true) ?? FindObjectOfType<RiderRig>();
        Vector3 baseP = rider.transform.position;
        Vector3 gf = rider.transform.forward; gf.y = 0f;
        if (gf.sqrMagnitude < 1e-4f) gf = Vector3.forward;
        gf.Normalize();
        Vector3 R = Vector3.Cross(Vector3.up, gf).normalized;
        Vector3 F = gf;

        Transform tHead = BOf(rr, vr, "head", "Bone_Head");
        Transform tNeck = BOf(rr, vr, "neck", "Bone_Neck");
        Transform tLShin = BOf(rr, vr, "lLeg", null);
        Transform tLFoot = BOf(rr, vr, "lFoot", null);
        Transform tLH = BOf(rr, vr, "lHand", null);
        Transform tRH = BOf(rr, vr, "rHand", null);
        Transform tSpine2 = BOf(rr, vr, "spine2", "Bone_Spine2");

        Vector3 headBase = POf(tHead, baseP + F * 0.12f + Vector3.up * 1.40f);
        Vector3 neckP = POf(tNeck, headBase - Vector3.up * 0.14f);
        Vector3 headUp = headBase - neckP;
        if (headUp.magnitude < 0.05f) headUp = Vector3.up;
        headUp.Normalize();
        Vector3 hc = headBase + headUp * 0.104f;

        Vector3 handL = POf(tLH, baseP + F * 0.25f - R * 0.28f + Vector3.up * 1.02f);
        Vector3 handR = POf(tRH, baseP + F * 0.25f + R * 0.28f + Vector3.up * 1.02f);
        Vector3 barMid = (handL + handR) * 0.5f + F * 0.035f - Vector3.up * 0.018f;

        Vector3 axleF = baseP + F * 0.52f + Vector3.up * 0.24f;
        // 从轮 MeshRenderer 精确找前轮轴心
        Renderer fw = FindRend(vr.GetComponentsInChildren<Renderer>(true), "Tire_F", "FrontWheel");
        foreach (Renderer r in vr.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.name.StartsWith("HD_")) continue;
            string rn = r.name.ToLowerInvariant();
            if ((rn.Contains("wheel") || rn.Contains("tire") || rn.Contains("tyre")) && Vector3.Dot(r.bounds.center - baseP, F) > 0.15f)
            { fw = r; break; }
        }
        if (fw != null) axleF = fw.bounds.center;
        Vector3 discC = axleF - R * 0.078f;
        Vector3 upFork = (-F * 0.39f + Vector3.up * 0.9205f).normalized;
        Vector3 forkGoldMid = axleF - R * 0.088f + upFork * 0.27f;
        Vector3 lampC = axleF + upFork * 0.72f + F * 0.14f;

        Vector3 kneeL = POf(tLShin, baseP + R * (-0.16f) + F * 0.16f + Vector3.up * 0.60f);
        Vector3 footL = POf(tLFoot, baseP + R * (-0.17f) + Vector3.up * 0.13f);
        Vector3 chestP = POf(tSpine2, baseP + Vector3.up * 1.15f);

        Vector3[] tgts = new Vector3[6];
        Vector3[] cps = new Vector3[6];
        float[] fovs = new float[6];
        string[] names = new string[]
        {
            "01-headlight-lens-suspension-spring-fork.png",
            "02-brake-disc-caliper-front-wheel.png",
            "03-mirrors-brake-hose-handlebar.png",
            "04-body-seams-trim-plate-rear-shock.png",
            "05-rider-torso-visor-gloves-elbow.png",
            "06-rider-knee-pad-shoes-footpeg.png"
        };

        // 01 大灯天使眼透镜 + 左前叉外露金弹簧（左前外侧，避开右大腿）
        Vector3 fTru = TrueF_W.sqrMagnitude > 0.5f ? TrueF_W.normalized : F;
        Vector3 rTru = Vector3.Cross(Vector3.up, fTru).normalized;
        tgts[0] = LastLampW - Vector3.up * 0.01f;
        cps[0] = LastLampW + fTru * 0.85f + Vector3.up * 0.04f + rTru * 0.04f;
        fovs[0] = 34f;

        // 02 左碟刹盘 + 红卡钳外侧 3/4 特写（完整前轮+碟盘摩擦环+双活塞卡钳）
        tgts[1] = LastDiscW + Vector3.down * 0.01f;
        cps[1] = LastDiscW - R * 0.86f + F * 0.22f + Vector3.up * 0.08f;
        fovs[1] = 32f;

        // 03 左手把后视镜+把套+牛角+油壶+手套+油管下行（左前上方俯视，避开中央导航支架）
        // 03 机位用真实左手把位置（从 HandleL 投影锚点取，避免车后仰偏差），镜头位于左外侧平视略俯
        Vector3 leftGripReal = DiagAnchors.ContainsKey("HandleL") ? DiagAnchors["HandleL"] : (LastBarCenterW - R * 0.26f);
        if (LastRigGloveOk)
        {
            Vector3 gcL = LastRigPalmSegCL * 0.52f + LastRigFingerSegCL * 0.48f;
            tgts[2] = gcL;
            cps[2] = gcL + (LastRigGloveUpL * 0.86f + LastRigGloveAxisL * 0.44f).normalized * 0.40f;
            fovs[2] = 34f;
        }
        else
        {
            tgts[2] = leftGripReal + Vector3.up * 0.035f;
            cps[2] = tgts[2] - R * 0.50f + F * 0.58f + Vector3.up * 0.17f;
            fovs[2] = 37f;
        }

        // 04 车尾 3D 镂空牌框（露原车正字牌照）+ 左后红弹簧 + 腰线分缝饰条（左后 30°）
        tgts[3] = LastPlateW + Vector3.up * 0.02f;
        cps[3] = LastPlateW - F * 1.06f - R * 0.44f + Vector3.up * 0.16f;
        fovs[3] = 38f;

        // 05 头盔面罩+机能马甲胸甲反光条+护肘+手套（右前 40° 半身像）
        tgts[4] = Vector3.Lerp(chestP, hc, 0.44f) + Vector3.up * 0.03f;
        cps[4] = tgts[4] + F * 1.76f + R * 0.84f + Vector3.up * 0.14f;
        fovs[4] = 38f;

        // 06 右护膝壳绑带 + 运动鞋踩脚踏（正右侧偏后机位，避开前挡风立柱）
        Vector3 kneeR = POf(BOf(rr, vr, "lLeg", null), kneeL) + R * 0.31f;
        Transform tRShinCam = BOf(rr, vr, "rLeg", null);
        Transform tRFootCam = BOf(rr, vr, "rFoot", null);
        Vector3 kR = POf(tRShinCam, kneeR);
        Vector3 fR = POf(tRFootCam, footL + R * 0.34f);
        if (LastRigKneeOk)
        {
            // Pick knee whose lateral side best faces camera-outside without fairing occlusion
            tgts[5] = LastRigKneeSurfL - Vector3.up * 0.105f;
            Vector3 viewDirK = (LastRigKneeLatL * 0.86f + fTru * 0.42f).normalized;
            cps[5] = LastRigKneeSurfL + viewDirK * 0.74f + Vector3.up * 0.12f;
            fovs[5] = 40f;
        }
        else
        {
            tgts[5] = Vector3.Lerp(LastKneeRealR, fR, 0.46f);
            cps[5] = tgts[5] + R * 0.86f + F * 0.14f + Vector3.up * 0.16f;
            fovs[5] = 38f;
        }

        // ===== 固定标定机位（永不随标定变化，专供像素读取与标定射线共用） =====
        Vector3 bF = TrueF_W.sqrMagnitude > 0.5f ? TrueF_W : Vector3.forward;
        Vector3 bRight = Vector3.Cross(Vector3.up, bF).normalized; // Unity Cross(up,F)=车辆右方
        Vector3 bC = TrueBaseGround_W;
        Vector3 lampFix = LastLampW;
        Vector3 plateFix = LastPlateW;

        Vector3 benchT0 = lampFix + Vector3.up * 0.14f; Vector3 benchC0 = benchT0 + bF * 1.35f + Vector3.up * 0.16f;
        Vector3 benchT1 = TrueAxleF_W + Vector3.up * 0.05f - bF * 0.04f; Vector3 benchC1 = benchT1 + bF * 0.42f + bRight * 0.68f + Vector3.up * 0.16f;
        Vector3 benchT2 = bC + Vector3.up * 1.05f - bRight * 0.24f; Vector3 benchC2 = benchT2 - bRight * 1.05f + bF * 0.38f + Vector3.up * 0.12f;
        Vector3 benchT3 = bC + Vector3.up * 0.78f - bRight * 0.16f; Vector3 benchC3 = benchT3 - bF * 0.95f - bRight * 0.88f + Vector3.up * 0.26f;
        Vector3 benchT4 = bC + Vector3.up * 1.02f + bRight * 0.24f; Vector3 benchC4 = benchT4 + bRight * 1.05f + bF * 0.38f + Vector3.up * 0.12f;
        Vector3 benchT5 = bC + Vector3.up * 0.64f + bRight * 0.12f; Vector3 benchC5 = benchT5 + bRight * 1.35f + bF * 0.12f + Vector3.up * 0.10f;

        Vector3[] tgtsBench = new Vector3[] { benchT0, benchT1, benchT2, benchT3, benchT4, benchT5 };
        Vector3[] cpsBench = new Vector3[] { benchC0, benchC1, benchC2, benchC3, benchC4, benchC5 };
        float[] fovsBench = new float[] { 34f, 34f, 36f, 38f, 36f, 36f };

        List<string> benchDiag = new List<string>();
        Ray BenchRay(int idx, float px, float py)
        {
            Vector3 cp = SafeCamPos(tgtsBench[idx], cpsBench[idx]);
            Vector3 fwd = (tgtsBench[idx] - cp).normalized;
            Vector3 rgt = Vector3.Cross(Vector3.up, fwd).normalized;
            Vector3 upv = Vector3.Cross(fwd, rgt).normalized;
            cam.fieldOfView = fovsBench[idx];
            cam.aspect = 16f / 9f;
            camGo.transform.SetPositionAndRotation(cp, Quaternion.LookRotation(fwd, Vector3.up));
            // 纯算术针孔射线（与 WorldToViewportPoint 同一坐标系，cx=+1 为画面右方向用 rgt）
            float th = Mathf.Tan(fovsBench[idx] * 0.5f * Mathf.Deg2Rad);
            float nx = (px / (float)Screen.width - 0.5f) * 2f * (16f / 9f) * th;
            float ny = (0.5f - py / (float)Screen.height) * 2f * th;
            Vector3 rd = (fwd + rgt * nx + upv * ny).normalized;
            // 用 Camera 自带接口交叉校验方向：两者夹角记入诊断
            Ray cr = cam.ViewportPointToRay(new Vector3(px / (float)Screen.width, 1f - py / (float)Screen.height, 0f));
            float ang = Vector3.Angle(rd, cr.direction);
            benchDiag.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{{\"idx\":{0},\"px\":{1:F1},\"py\":{2:F1},\"manualOrigin\":[{3:F3},{4:F3},{5:F3}],\"camRayOrigin\":[{6:F3},{7:F3},{8:F3}],\"angDiffDeg\":{9:F3}}}", idx, px, py, cp.x, cp.y, cp.z, cr.origin.x, cr.origin.y, cr.origin.z, ang));
            return new Ray(cp, rd);
        }
        bool BenchHit(int idx, float px, float py, string matKey, float maxR, out Vector3 hp)
        {
            string hs; float ht;
            for (float rr = 0f; rr <= maxR; rr += 4f)
            {
                int n = rr < 1f ? 1 : 16;
                for (int a = 0; a < n; a++)
                {
                    float ang = a * Mathf.PI * 2f / Mathf.Max(1, n);
                    float qx = px + Mathf.Cos(ang) * rr, qy = py + Mathf.Sin(ang) * rr;
                    Ray r = BenchRay(idx, qx, qy);
                    if (RayHitOriginal(r.origin, r.direction, out hp, out ht, out hs, matKey))
                    {
                        // 用拍照同款 cam 矩阵验证该三维点投影到基准机位下的像素
                        Vector3 vp = cam.WorldToViewportPoint(hp);
                        float sx = vp.x * Screen.width, sy = (1f - vp.y) * Screen.height;
                        benchDiag.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{{\"hitIdx\":{0},\"req\":[{1:F1},{2:F1}],\"query\":[{3:F1},{4:F1}],\"projBack\":[{5:F1},{6:F1}],\"src\":\"{7}\"}}", idx, px, py, qx, qy, sx, sy, hs));
                        return true;
                    }
                }
            }
            hp = Vector3.zero; return false;
        }
        // 在固定基准图上拍摄纯原模型光照下参考图前，先构建当前基础高模（默认不启用标定）
        bool extMode = File.Exists(Path.Combine(dir, "external-calib.json"));
        HasVisualCalib = false; HasSurfCalib = false;
        ForceCleanRebuild = true;
        partTris = ApplyToVisualRoot(vr);

        if (extMode)
        {
            string ej = File.ReadAllText(Path.Combine(dir, "external-calib.json"));
            Func<string, float[]> getArr = key =>
            {
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(ej, "\"" + key + "\"\\s*:\\s*\\[([^\\]]+)\\]");
                if (!m.Success) return null;
                string[] parts = m.Groups[1].Value.Split(',');
                float[] vals = new float[parts.Length];
                for (int i = 0; i < parts.Length; i++) float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out vals[i]);
                return vals;
            };
            Func<string, string> getStr = key =>
            {
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(ej, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : "";
            };
            // 点位格式：[camIdx, px, py, searchRadiusPx]
            Vector3 palmBackL = Vector3.zero, tipL = Vector3.zero, palmBackR = Vector3.zero, tipR = Vector3.zero;
            Vector3 kneeLpt = Vector3.zero, kneeRpt = Vector3.zero, lampPt = lampFix;
            bool ok1 = false, ok2 = false, ok3 = false, ok4 = false, okKL = false, okKR = false, okLa = false;
            float[] a;
            a = getArr("palmBackL"); if (a != null && a.Length >= 3) ok1 = BenchHit((int)a[0], a[1], a[2], getStr("palmFilter"), a.Length > 3 ? a[3] : 18f, out palmBackL);
            a = getArr("tipL"); if (a != null && a.Length >= 3) ok2 = BenchHit((int)a[0], a[1], a[2], getStr("palmFilter"), a.Length > 3 ? a[3] : 18f, out tipL);
            a = getArr("palmBackR"); if (a != null && a.Length >= 3) ok3 = BenchHit((int)a[0], a[1], a[2], getStr("palmFilter"), a.Length > 3 ? a[3] : 18f, out palmBackR);
            a = getArr("tipR"); if (a != null && a.Length >= 3) ok4 = BenchHit((int)a[0], a[1], a[2], getStr("palmFilter"), a.Length > 3 ? a[3] : 18f, out tipR);
            a = getArr("kneeL"); if (a != null && a.Length >= 3) okKL = BenchHit((int)a[0], a[1], a[2], getStr("pantsFilter"), a.Length > 3 ? a[3] : 20f, out kneeLpt);
            a = getArr("kneeR"); if (a != null && a.Length >= 3) okKR = BenchHit((int)a[0], a[1], a[2], getStr("pantsFilter"), a.Length > 3 ? a[3] : 20f, out kneeRpt);
            a = getArr("lamp"); if (a != null && a.Length >= 3) okLa = BenchHit((int)a[0], a[1], a[2], "EB_Steer_Light", a.Length > 3 ? a[3] : 20f, out lampPt);

            // === Multi-camera pure pinhole raycast + 3D clustering for exact left/right riding hands & knees ===
            Ray makePinholeRay(Vector3 cp0, Vector3 tp0, float fv0, float px, float py)
            {
                Vector3 cpC = SafeCamPos(tp0, cp0);
                Vector3 fwdC = (tp0 - cpC).normalized;
                Vector3 rgtC = Vector3.Cross(Vector3.up, fwdC).normalized;
                Vector3 upC = Vector3.Cross(fwdC, rgtC).normalized;
                float th = Mathf.Tan(fv0 * 0.5f * Mathf.Deg2Rad);
                float nx = (px / (float)Screen.width - 0.5f) * 2f * (16f / 9f) * th;
                float ny = (0.5f - py / (float)Screen.height) * 2f * th;
                Vector3 rd = (fwdC + rgtC * nx + upC * ny).normalized;
                return new Ray(cpC, rd);
            }
            bool rayMat(Vector3 cp0, Vector3 tp0, float fv0, float px, float py, string matKey, out Vector3 hp)
            {
                Ray rr = makePinholeRay(cp0, tp0, fv0, px, py);
                float ht; string hs;
                return RayHitOriginal(rr.origin, rr.direction, out hp, out ht, out hs, matKey);
            }

            Vector3 bikeRef = okLa ? lampPt : lampFix;
            Vector3 fBike = bF.normalized;
            Vector3 latBike = Vector3.Cross(Vector3.up, fBike).normalized;

            List<Vector3> skinHits = new List<Vector3>();
            Vector3 hpTmp;
            // (a) Bench cam 2 hand region
            for (float px = 60f; px <= 320f; px += 20f)
                for (float py = 495f; py <= 670f; py += 20f)
                    if (rayMat(tgtsBench[2], cpsBench[2], fovsBench[2], px, py, "Bodymat_URP", out hpTmp)) skinHits.Add(hpTmp);
            // (b) Bench cam 4 hand region
            for (float px = 1590f; px <= 1860f; px += 20f)
                for (float py = 480f; py <= 680f; py += 20f)
                    if (rayMat(tgtsBench[4], cpsBench[4], fovsBench[4], px, py, "Bodymat_URP", out hpTmp)) skinHits.Add(hpTmp);
            // (c) Default final 05 camera (savedT[4]/cps[4] before anchor override): lower-left and lower-right hands
            for (float px = 775f; px <= 890f; px += 12f)
                for (float py = 1015f; py <= 1072f; py += 12f)
                    if (rayMat(tgts[4], cps[4], fovs[4], px, py, "Bodymat_URP", out hpTmp)) skinHits.Add(hpTmp);
            for (float px = 1330f; px <= 1490f; px += 14f)
                for (float py = 920f; py <= 1070f; py += 14f)
                    if (rayMat(tgts[4], cps[4], fovs[4], px, py, "Bodymat_URP", out hpTmp)) skinHits.Add(hpTmp);

            List<List<Vector3>> clusters = new List<List<Vector3>>();
            bool[] usedH = new bool[skinHits.Count];
            for (int i = 0; i < skinHits.Count; i++)
            {
                if (usedH[i]) continue;
                List<Vector3> comp = new List<Vector3>();
                Queue<int> q = new Queue<int>();
                q.Enqueue(i); usedH[i] = true;
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    Vector3 cpv = skinHits[cur];
                    comp.Add(cpv);
                    for (int j = 0; j < skinHits.Count; j++)
                    {
                        if (!usedH[j] && Vector3.Distance(skinHits[j], cpv) < 0.045f)
                        {
                            usedH[j] = true; q.Enqueue(j);
                        }
                    }
                }
                if (comp.Count >= 10) clusters.Add(comp);
            }
            List<Vector3> cands = new List<Vector3>();
            List<float> candLat = new List<float>();
            Debug.Log("[CalBike] bikeRef=" + bikeRef.ToString("F3") + " fBike=" + fBike.ToString("F3") + " latBike=" + latBike.ToString("F3") + " clusters=" + clusters.Count);
            for (int ci = 0; ci < clusters.Count; ci++)
            {
                Vector3 sm = Vector3.zero;
                foreach (Vector3 v in clusters[ci]) sm += v;
                Vector3 c = sm / clusters[ci].Count;
                Vector3 rel = c - bikeRef;
                float dy = rel.y;
                Vector3 flat = rel - fBike * Vector3.Dot(rel, fBike);
                float lat = Vector3.Dot(flat, latBike);
                float fwd = Vector3.Dot(flat, fBike);
                Debug.Log("[CalCluster] ci=" + ci + " n=" + clusters[ci].Count + " c=" + c.ToString("F3") + " dy=" + dy.ToString("F3") + " lat=" + lat.ToString("F3") + " fwd=" + fwd.ToString("F3"));
                if (dy > 0.10f && dy < 0.40f && Mathf.Abs(lat) > 0.14f && Mathf.Abs(lat) < 0.55f && fwd < 0.40f && fwd > -0.90f)
                {
                    cands.Add(c); candLat.Add(lat);
                }
            }
            Vector3 hA, hB;
            if (cands.Count >= 2)
            {
                int bestI = 0, bestJ = 1; float bestScore = -1f;
                for (int i = 0; i < cands.Count; i++)
                    for (int j = i + 1; j < cands.Count; j++)
                    {
                        float sep = Vector3.Distance(cands[i], cands[j]);
                        float score = sep + (candLat[i] * candLat[j] < 0f ? 1.0f : 0f);
                        if (score > bestScore) { bestScore = score; bestI = i; bestJ = j; }
                    }
                if (candLat[bestI] < candLat[bestJ]) { hA = cands[bestI]; hB = cands[bestJ]; }
                else { hA = cands[bestJ]; hB = cands[bestI]; }
            }
            else
            {
                hA = bikeRef + fBike * -0.22f - latBike * 0.32f + Vector3.up * 0.24f;
                hB = bikeRef + fBike * -0.22f + latBike * 0.32f + Vector3.up * 0.24f;
            }

            Vector3 dirLatA = Vector3.Dot(hA - bikeRef, latBike) < 0f ? -latBike : latBike;
            Vector3 dirLatB = Vector3.Dot(hB - bikeRef, latBike) < 0f ? -latBike : latBike;
            CalFingerDirL = (fBike * 0.72f + Vector3.down * 0.62f + dirLatA * 0.12f).normalized;
            CalFingerDirR = (fBike * 0.72f + Vector3.down * 0.62f + dirLatB * 0.12f).normalized;
            CalPalmL = hA + Vector3.up * (-0.008f) + CalFingerDirL * 0.006f;
            CalPalmR = hB + Vector3.up * (-0.008f) + CalFingerDirR * 0.006f;
            CalDistL = 0.095f; CalDistR = 0.095f;

            List<Vector3> kLA = new List<Vector3>(), kRA = new List<Vector3>();
            for (float px = 575f; px <= 640f; px += 8f)
                for (float py = 625f; py <= 665f; py += 8f)
                    if (rayMat(tgtsBench[0], cpsBench[0], fovsBench[0], px, py, "Bottommat", out hpTmp)) kLA.Add(hpTmp);
            for (float px = 1260f; px <= 1325f; px += 8f)
                for (float py = 625f; py <= 665f; py += 8f)
                    if (rayMat(tgtsBench[0], cpsBench[0], fovsBench[0], px, py, "Bottommat", out hpTmp)) kRA.Add(hpTmp);
            Vector3 meanOr(List<Vector3> l, Vector3 fb) { if (l.Count == 0) return fb; Vector3 sm = Vector3.zero; foreach (Vector3 v in l) sm += v; return sm / l.Count; }
            Vector3 kAvg1 = meanOr(kLA, bikeRef + fBike * 0.05f + Vector3.up * 0.01f - latBike * 0.28f);
            Vector3 kAvg2 = meanOr(kRA, bikeRef + fBike * 0.05f + Vector3.up * 0.01f + latBike * 0.28f);
            CalKneeL = kAvg1 + Vector3.up * 0.025f;
            CalKneeR = kAvg2 + Vector3.up * 0.025f;
            CalLamp = okLa ? lampPt : lampFix;
            TrueUlat_W = (CalPalmR - CalPalmL).normalized;
            if (TrueUlat_W.sqrMagnitude < 0.1f) TrueUlat_W = bRight;

            HasVisualCalib = true; HasSurfCalib = true;
            ForceCleanRebuild = true;
            partTris = ApplyToVisualRoot(vr);

            System.Globalization.CultureInfo invC = System.Globalization.CultureInfo.InvariantCulture;
            Func<Vector3, string> f3 = v => "[" + v.x.ToString("F4", invC) + "," + v.y.ToString("F4", invC) + "," + v.z.ToString("F4", invC) + "]";
            File.WriteAllText(Path.Combine(dir, "external-calib-result.json"),
                "{\n  \"ok\": [" + (ok1 ? 1 : 0) + "," + (ok2 ? 1 : 0) + "," + (ok3 ? 1 : 0) + "," + (ok4 ? 1 : 0) + "," + (okKL ? 1 : 0) + "," + (okKR ? 1 : 0) + "," + (okLa ? 1 : 0) + "]" +
                ",\n  \"palmBackL\": " + f3(palmBackL) + ", \"tipL\": " + f3(CalPalmL + CalFingerDirL * 0.06f) + ", \"palmBackR\": " + f3(palmBackR) + ", \"tipR\": " + f3(CalPalmR + CalFingerDirR * 0.06f) +
                ",\n  \"CalPalmL\": " + f3(CalPalmL) + ", \"CalPalmR\": " + f3(CalPalmR) +
                ", \"fDirL\": " + f3(CalFingerDirL) + ", \"fDirR\": " + f3(CalFingerDirR) +
                ",\n  \"kneeL\": " + f3(CalKneeL) + ", \"kneeR\": " + f3(CalKneeR) + ", \"lamp\": " + f3(CalLamp) + ", \"tipSphereA\": " + f3(CalPalmL + CalFingerDirL * 0.06f) + ", \"tipSphereB\": " + f3(CalPalmR + CalFingerDirR * 0.06f) + ", \"distAB\": [" + CalDistL.ToString("F4") + "," + CalDistR.ToString("F4") + "]" + "\n}");
        }

        File.WriteAllText(Path.Combine(dir, "bench-ray-diag.json"), "[\n" + string.Join(",\n", benchDiag.ToArray()) + "\n]");

        // 最终 6 机位：若 extMode，用 external-calib.json 中基于锚点的局部偏移摆相机；否则用固定基准机位
        if (extMode)
        {
            string ejOuter = File.ReadAllText(Path.Combine(dir, "external-calib.json"));
            Func<string, Vector3> anchorOf = nm =>
            {
                if (nm == "lamp") return CalLamp;
                if (nm == "palmL") return CalPalmL;
                if (nm == "palmR") return CalPalmR;
                if (nm == "kneeL") return LastKneeRealL;
                if (nm == "kneeR") return LastKneeRealR;
                if (nm == "disc") return LastDiscW;
                if (nm == "plate") return LastPlateW;
                if (nm == "torso") return bC + Vector3.up * 1.32f;
                return lampFix;
            };
            string[] anchors = new string[] { "lamp", "disc", "palmL", "plate", "torso", "kneeR" };
            for (int i = 0; i < 6; i++)
            {
                System.Text.RegularExpressions.Match mA = System.Text.RegularExpressions.Regex.Match(ejOuter, "\"anchor" + i + "\"\\s*:\\s*\"([^\"]*)\"");
                if (!mA.Success) continue;
                string an = mA.Groups[1].Value;
                Vector3 ancW = anchorOf(an);
                if (ancW.sqrMagnitude < 4f) ancW = lampFix; // 保护：绝不允许相机飞到世界原点
                System.Text.RegularExpressions.Match mO = System.Text.RegularExpressions.Regex.Match(ejOuter, "\"off" + i + "\"\\s*:\\s*\\[([^\\]]+)\\]");
                float ox = 0f, oy = 0f, oz = 0f;
                if (mO.Success)
                {
                    string[] pp = mO.Groups[1].Value.Split(',');
                    float.TryParse(pp[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ox);
                    float.TryParse(pp[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out oy);
                    float.TryParse(pp[2].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out oz);
                }
                Vector3 camW;
                Vector3 tgtCustom = ancW;
                if (an == "palmViewA" || an == "palmViewB")
                {
                    bool isA = an == "palmViewA";
                    Vector3 pc = isA ? CalPalmL : CalPalmR;
                    Vector3 fdv = isA ? CalFingerDirL : CalFingerDirR;
                    Vector3 outD = pc - bC; outD.y = 0f;
                    outD = outD.sqrMagnitude > 0.01f ? outD.normalized : (isA ? -bRight : bRight);
                    Vector3 upH = Vector3.up * 0.82f + outD * 0.44f;
                    upH = (upH - Vector3.Project(upH, fdv)).normalized;
                    tgtCustom = pc + fdv * 0.035f;
                    camW = tgtCustom + (upH * 0.78f + fdv * 0.42f + outD * 0.36f).normalized * 0.54f + bRight * ox + Vector3.up * oy + bF * oz;
                }
                else if (an == "kneeViewA")
                {
                    Vector3 kp = LastKneeRealL;
                    Vector3 kLat = kp - bC; kLat.y = 0f; kLat = kLat.normalized;
                    Vector3 ko = (bF * 0.80f + kLat * 0.60f).normalized;
                    tgtCustom = kp - Vector3.up * 0.04f;
                    camW = kp + ko * 0.66f + Vector3.up * (0.17f + oy) + bRight * ox + bF * oz;
                }
                else if (an == "kneeNear")
                {
                    Vector3 k1 = LastKneeRealL, k2 = LastKneeRealR;
                    Vector3 kp = Vector3.Distance(k1, cpsBench[5]) < Vector3.Distance(k2, cpsBench[5]) ? k1 : k2;
                    Vector3 kLat = kp - bC; kLat.y = 0f;
                    Vector3 kLatN = kLat.sqrMagnitude > 0.001f ? kLat.normalized : bRight;
                    Vector3 ko = (bF * 0.42f + kLatN * 0.88f).normalized;
                    tgtCustom = kp - Vector3.up * 0.105f;
                    camW = kp + ko * 0.62f + Vector3.up * (0.12f + oy) + bRight * ox + bF * oz;
                }
                else
                {
                    camW = ancW + bRight * ox + Vector3.up * oy + bF * oz;
                }
                // 视线目标可用 tgtUp 微调（默认看锚点略下）
                System.Text.RegularExpressions.Match mU = System.Text.RegularExpressions.Regex.Match(ejOuter, "\"lookUp" + i + "\"\\s*:\\s*(-?[0-9.]+)");
                float lu = 0f;
                if (mU.Success) float.TryParse(mU.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lu);
                tgts[i] = (an == "palmViewA" || an == "palmViewB" || an == "kneeViewA" || an == "kneeNear") ? (tgtCustom + Vector3.up * lu) : (ancW + Vector3.up * lu);
                cps[i] = camW;
                System.Text.RegularExpressions.Match mF = System.Text.RegularExpressions.Regex.Match(ejOuter, "\"fov" + i + "\"\\s*:\\s*([0-9.]+)");
                if (mF.Success) { float fv; if (float.TryParse(mF.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fv)) fovs[i] = fv; }
            }
        }
        else
        {
            // Non-ext mode uses the dedicated rig/lamp/disc/plate anchored cameras computed above.
        }

        // Pre-capture exact framing anchored on real joint positions
        try
        {
            if (LastRigGloveL && LastRigGloveR)
            {
                Vector3 lHand = LastRigPalmSegCL, rHand = LastRigPalmSegCR;
                Vector3 lW = LastRigWristL, rW = LastRigWristR;
                Vector3 midHands = (lW + rW) * 0.5f;

                // Rider facing direction from shoulder line perpendicular (cross of left-to-right wrist vector and up)
                Vector3 latW = (rW - lW); latW.y = 0f;
                Vector3 fwdR = latW.sqrMagnitude > 1e-5f ? Vector3.Cross(latW.normalized, Vector3.up).normalized : F;
                // Ensure fwdR points to front of bike (toward lamp)
                if (Vector3.Dot(fwdR, LastLampW - midHands) < 0f) fwdR = -fwdR;
                Vector3 rSide = Vector3.Cross(fwdR, Vector3.up).normalized;

                // 03: Left gloved hand dorsum + curved fingers closeup from outside-left-above (avoids central phone box)
                Vector3 tipRef3 = (LastFingerCurvesL.Count > 1 && LastFingerCurvesL[1].Count > 0) ? LastFingerCurvesL[1][LastFingerCurvesL[1].Count - 1] : LastRigFingerSegCL;
                Vector3 leftFoc = Vector3.Lerp(LastRigWristL, tipRef3, 0.58f);
                tgts[2] = leftFoc;
                Vector3 awayL = (leftFoc - midHands); awayL.y = 0f; if (awayL.sqrMagnitude < 1e-4f) awayL = -Vector3.Cross(Vector3.up, fwdR); awayL.Normalize();
                Vector3 c3 = leftFoc + LastRigPalmUpL * 0.26f + awayL * 0.22f - LastRigSleeveDirL * 0.20f;
                cps[2] = SafeCamPos(leftFoc, c3); fovs[2] = 35f;

                // 06: Left knee pad & shoe from front-outside (away from hand height)
                if (LastRigKneeOk)
                {
                    Vector3 kP = LastRigKneeSurfL;
                    Vector3 kMid = Vector3.Lerp(kP, LastRigAnkleL, 0.36f);
                    tgts[5] = kMid;
                    Vector3 c6 = kMid + LastRigKneeOutL * 0.24f + awayL * 0.50f + Vector3.up * 0.08f;
                    cps[5] = SafeCamPos(kMid, c6); fovs[5] = 38f;
                }

                // 05: Helmet + reflective vest + both gloved hands (3/4 front view, lowered target so gloves show cleanly)
                Vector3 vestC5 = Vector3.Lerp(lHand, rHand, 0.5f) + Vector3.up * 0.19f;
                tgts[4] = new Vector3(hc.x, Mathf.Lerp(hc.y, vestC5.y, 0.45f), hc.z);
                cps[4] = SafeCamPos(tgts[4], tgts[4] + fwdR * 1.66f - rSide * 0.50f + Vector3.up * 0.20f); fovs[4] = 40f;

                // 01: Headlight angel ring centered + handlebar gloves framing top corners
                Vector3 lampP = LastLampW;
                tgts[0] = Vector3.Lerp(lampP, midHands, 0.22f);
                cps[0] = SafeCamPos(tgts[0], tgts[0] + fwdR * 1.10f + Vector3.up * 0.10f); fovs[0] = 38f;

                // 02: Disc brake & red caliper face-on
                Vector3 dC = LastDiscW;
                Vector3 origOff = cps[1] - dC; origOff.y = 0f;
                Vector3 sideAx = Vector3.ProjectOnPlane(origOff, fwdR).normalized;
                if (sideAx.sqrMagnitude < 0.1f) sideAx = rSide;
                tgts[1] = dC;
                cps[1] = SafeCamPos(dC, dC + sideAx * 0.70f + fwdR * 0.12f + Vector3.up * 0.05f); fovs[1] = 35f;

                // 04: Rear plate and red shock straight from behind-left
                Vector3 plP = tgts[3];
                cps[3] = SafeCamPos(plP, plP - fwdR * 0.95f - rSide * 0.22f + Vector3.up * 0.16f); fovs[3] = 36f;
            }
        }
        catch (Exception exCam2) { Debug.LogWarning("[HDDetail] final cam refresh warn: " + exCam2.Message); }

        List<string> filesWritten = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            Vector3 tgt = tgts[i];
            Vector3 cp = SafeCamPos(tgt, cps[i]);
            cam.fieldOfView = fovs[i];
            camGo.transform.SetPositionAndRotation(cp, Quaternion.LookRotation((tgt - cp).normalized, Vector3.up));
            // 补光从镜头左上方柔和照向目标，确保黑色护具/皮革细节层次分明不死黑
            fillGo.transform.rotation = Quaternion.LookRotation((tgt - cp).normalized + Vector3.down * 0.45f + R * 0.3f, Vector3.up);
            yield return new WaitForSecondsRealtime(0.45f);
            // 记录本机位下所有关键锚点的屏幕像素坐标（1920x1080 下 x, yTop）
            try
            {
                List<string> anLines = new List<string>();
                foreach (KeyValuePair<string, Vector3> kv in DiagAnchors)
                {
                    Vector3 vp = cam.WorldToViewportPoint(kv.Value);
                    float px = vp.x * Screen.width, py = (1f - vp.y) * Screen.height;
                    anLines.Add(string.Format("{{\"name\":\"{0}\",\"screen\":[{1:F0},{2:F0}],\"inFront\":{3}}}", kv.Key, px, py, vp.z > 0f ? "true" : "false"));
                }
                File.WriteAllText(Path.Combine(dir, string.Format("proj-{0}.json", i + 1)), "{\"camPos\":[" + camGo.transform.position.x.ToString("F5") + "," + camGo.transform.position.y.ToString("F5") + "," + camGo.transform.position.z.ToString("F5") + "],\"tgt\":[" + tgt.x.ToString("F3") + "," + tgt.y.ToString("F3") + "," + tgt.z.ToString("F3") + "],\"points\":[" + string.Join(",", anLines.ToArray()) + "]}");
            }
            catch { }
            string full = Path.Combine(dir, names[i]);
            RenderOffscreenToFile(cam, full);
            bool ok = File.Exists(full) && new FileInfo(full).Length > 20000;
            filesWritten.Add(names[i] + ":" + (ok ? new FileInfo(full).Length.ToString() : "0"));
            Debug.Log($"[HDDetail] closeup {i + 1} saved ok={ok} cp={cp.ToString("F2")} tgt={tgt.ToString("F2")}");
        }

        for (int i = 0; i < hiddenTraffic.Count; i++) if (hiddenTraffic[i] != null) hiddenTraffic[i].enabled = true;
        _pinActive = false;
        if (ml != null) ml.enabled = true;

        // 写证据 JSON
        using (StreamWriter sw = new StreamWriter(Path.Combine(dir, "hd-model-evidence.json"), false))
        {
            sw.WriteLine("{");
            sw.WriteLine("  \"generator\": \"HeroModelDetailEnhancer-r9V0-multiview-cluster\",");
            sw.WriteLine("  \"timeScaleDuringCapture\": 1.0,");
            sw.WriteLine("  \"meshesGenerated\": " + LastRenderersAdded + ",");
            sw.WriteLine("  \"partTriangles\": {");
            for (int k = 0; k < AllKeys.Length; k++)
            {
                int v = _lastPartTris.ContainsKey(AllKeys[k]) ? _lastPartTris[AllKeys[k]] : 0;
                sw.WriteLine("    \"" + AllKeys[k] + "\": " + v + (k < AllKeys.Length - 1 ? "," : ""));
            }
            sw.WriteLine("  },");
            sw.WriteLine("  \"bones\": {");
            List<string> bKeys = new List<string>(_lastBoneDiag.Keys);
            for (int k = 0; k < bKeys.Count; k++)
            {
                sw.WriteLine("    \"" + bKeys[k] + "\": \"" + _lastBoneDiag[bKeys[k]] + "\"" + (k < bKeys.Count - 1 ? "," : ""));
            }
            sw.WriteLine("  },");
            sw.WriteLine("  \"images\": [");
            for (int i = 0; i < filesWritten.Count; i++)
                sw.WriteLine("    \"" + filesWritten[i] + "\"" + (i < filesWritten.Count - 1 ? "," : ""));
            sw.WriteLine("  ]");
            sw.WriteLine("}");
        }
        Debug.Log("[HDDetail] probe complete dir=" + dir);
        yield return new WaitForSecondsRealtime(0.3f);
        Application.Quit(0);
    }

    private static Vector3 axleR(Vector3 baseP, Vector3 F)
    {
        return baseP - F * 0.54f + Vector3.up * 0.24f;
    }

    private void Start()
    {
        string[] args = Environment.GetCommandLineArgs();
        string probeDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != null && args[i].StartsWith("-hd-detail-probe=", StringComparison.Ordinal))
                probeDir = args[i].Substring("-hd-detail-probe=".Length);
        }
        if (!string.IsNullOrEmpty(probeDir) && !s_probeLaunched) { s_probeLaunched = true; StartCoroutine(ProbeRoutine(Path.GetFullPath(probeDir))); }
    }
}
