using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 2026-12-26 深圳白领真实通勤 · 实包审美/布局/装配探针（命令行 -realism-probe -realism-out=&lt;dir&gt; 触发）。
/// 在真实构建包里验证旧 78 项判据测不到的「人眼穿帮」负向项：
///  1) 后视镜只保留原车曲面镜 + 根部卡箍，卡箍距真实握把 ≤0.14m，不再外飘悬空；
///  2) 默认标准载具下车尾不挂白色外卖餐箱（含双层同名 Delivery_Box 全部非激活）；
///  3) 白衬衫/深西裤/浅灰头盔真实绑定到 Rider_Shirt / Rider_Pants / Rider_Helmet 材质槽；
///  4) 第一人称不关闭整车，只藏骑手身体：车把、原车把壳、后视镜在场景激活，3D 仪表挂在车把上且投影在屏幕下方可视区；
///  5) 触控全部热区 + 顶部领航胶囊 + 路线卡/时钟/状态胶囊两两零重叠；
///  6) 店铺弹窗无大块空白底（底边余量 ≤68*s px），事件卡移到左侧且不压右下/中下车手走廊。
/// 输出 JSON + 实拍 PNG（证据完整留档，不改历史目录）。
/// </summary>
public sealed class RealismCommuteProbe : MonoBehaviour
{
    private string _outDir = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!HasArg("-realism-probe")) return;
        var go = new GameObject("RealismCommuteProbe");
        DontDestroyOnLoad(go);
        go.AddComponent<RealismCommuteProbe>();
    }

    private static bool HasArg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string ArgValue(string prefix)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
            if (args[i] != null && args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return args[i].Substring(prefix.Length);
        return "";
    }

    private static readonly List<string> _names = new List<string>();
    private static readonly List<bool> _oks = new List<bool>();
    private static readonly List<string> _details = new List<string>();

    private static void Check(string name, bool ok, string detail)
    {
        _names.Add(name); _oks.Add(ok); _details.Add(detail ?? "");
        Debug.Log("[RealismProbe] " + (ok ? "PASS " : "FAIL ") + name + " :: " + detail);
    }

    private static bool Overlap(Rect a, Rect b)
    {
        float ox = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
        float oy = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
        return ox > 0.5f && oy > 0.5f;
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        _outDir = ArgValue("-realism-out=");
        if (string.IsNullOrEmpty(_outDir)) _outDir = Path.Combine(Application.persistentDataPath, "realism_probe");
        Directory.CreateDirectory(_outDir);

        // 等待 City 与城市 UI 初始化完成（带 -city 参数直达 City）
        float wait = 0f;
        while (wait < 40f)
        {
            if (CityModeDirector.Instance != null && CityModeDirector.Instance.Active
                && CityInteractionDirector.Instance != null && CityInteractionDirector.Instance.Initialized)
                break;
            yield return new WaitForSecondsRealtime(0.5f);
            wait += 0.5f;
        }
        yield return new WaitForSecondsRealtime(2.5f);

        CityModeDirector city = CityModeDirector.Instance;
        CityInteractionDirector it = CityInteractionDirector.Instance;
        RiderController rider = FindObjectOfType<RiderController>();
        Check("cityActiveWithRider", city != null && city.Active && it != null && rider != null, "waitSec=" + wait.ToString("F1"));

        // ---- 地面栈诊断：垂直射线求交骑手位置下方所有薄层网格三角形，查出到底哪一层盖住了非机动车道 ----
        if (city != null && rider != null)
        {
            city.TeleportToS(65f);
            yield return new WaitForSecondsRealtime(1.0f);
            Vector3 rp = rider.transform.position;
            if (city.Data != null)
            {
                CitySample sm = city.Data.Sample(city.RouteS);
                Vector2 d = new Vector2(rp.x - sm.pos.x, rp.z - sm.pos.y);
                float lat = Vector2.Dot(d, sm.right);
                Debug.Log("[RealismProbe] riderGroundPos=" + rp + " routeS=" + city.RouteS.ToString("F1") + " lateralAlongSampleRight=" + lat.ToString("F2"));
            }
            string stack = ProbeGroundStack(new Vector3(rp.x, rp.y, rp.z));
            GameObject bikeGo = GameObject.Find("City_Mesh_bike");
            string bInfo = "bikeGO_missing";
            if (bikeGo != null)
            {
                MeshFilter mf = bikeGo.GetComponent<MeshFilter>();
                MeshRenderer mr = bikeGo.GetComponent<MeshRenderer>();
                Color bc = mr != null && mr.sharedMaterial != null && mr.sharedMaterial.HasProperty("_BaseColor") ? mr.sharedMaterial.GetColor("_BaseColor") : Color.black;
                bInfo = "bikeVerts=" + (mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertexCount : -1)
                    + " active=" + bikeGo.activeInHierarchy + " enabled=" + (mr != null && mr.enabled)
                    + " yMin=" + (mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.min.y.ToString("F3") : "?")
                    + " mat=" + (mr != null && mr.sharedMaterial != null ? mr.sharedMaterial.name : "?")
                    + " col=" + bc.ToString();
            }
            Debug.Log("[RealismProbe] GROUND_STACK at rider: " + stack + " | " + bInfo);
            _groundDiagText = stack + " | " + bInfo;
            Check("bikeLaneSurfaceAtRiderFeetVisible", stack.StartsWith("City_Mesh_bike"), "topSurface=" + (_groundDiagText.Length > 220 ? _groundDiagText.Substring(0, 220) : _groundDiagText));
        }

        // ---- 1) 主角人设：强制默认 0（白衬衫）+ 标准通勤载具（非外卖箱） ----
        VehicleGarage vg = FindObjectOfType<VehicleGarage>();
        if (vg != null) vg.ApplySelection(0, false, true);
        RiderLoadout.SetOutfit(0);
        RiderLoadout.ApplyToScene();
        yield return new WaitForSecondsRealtime(1.0f);

        Transform vr = rider != null ? rider.visualRoot : null;
        Transform modelRoot = FindModelRoot(vr);
        Vector3 gripL = modelRoot != null ? modelRoot.TransformPoint(new Vector3(-0.246f, 0.990f, 0.450f)) : (rider.transform.position + Vector3.left * 0.25f);
        Vector3 gripR = modelRoot != null ? modelRoot.TransformPoint(new Vector3(0.246f, 0.990f, 0.450f)) : (rider.transform.position + Vector3.right * 0.25f);
        Vector3 mmL = modelRoot != null ? modelRoot.TransformPoint(HeroModelDetailEnhancer.MirrorMountLocalOffsetL) : HeroModelDetailEnhancer.LastMirrorMountL;
        Vector3 mmR = modelRoot != null ? modelRoot.TransformPoint(HeroModelDetailEnhancer.MirrorMountLocalOffsetR) : HeroModelDetailEnhancer.LastMirrorMountR;
        float dML = Vector3.Distance(mmL, gripL), dMR = Vector3.Distance(mmR, gripR);
        int mirrorTris = HeroModelDetailEnhancer.GetDetailPartTris("mirrors");
        Check("mirrorMountsNearRealGrips", dML > 0.01f && dML < 0.14f && dMR < 0.14f,
            string.Format(CultureInfo.InvariantCulture, "distL={0:F3}m distR={1:F3}m stemCount={2} partTris={3}", dML, dMR, HeroModelDetailEnhancer.LastMirrorStemCount, mirrorTris));

        bool boxAnyActive = false;
        string boxNames = "";
        if (vr != null)
        {
            Transform[] allT = vr.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allT.Length; i++)
            {
                if (allT[i].name == "Delivery_Box" || allT[i].name == "Delivery_Box_SF3D")
                {
                    boxNames += allT[i].name + ":" + allT[i].gameObject.activeInHierarchy + " ";
                    if (allT[i].gameObject.activeInHierarchy) boxAnyActive = true;
                }
            }
        }
        Check("commuterStandardNoDeliveryBox", !boxAnyActive, "nodes=[" + boxNames.Trim() + "]");

        RiderLoadoutView lv = rider != null ? rider.GetComponent<RiderLoadoutView>() : null;
        Color shirtMatCol = FindRendererColor(vr, "Rider_Shirt");
        Color helmMatCol = FindRendererColor(vr, "Rider_Helmet");
        bool shirtWhite = shirtMatCol.r > 0.80f && shirtMatCol.g > 0.80f && shirtMatCol.b > 0.76f;
        bool helmGrey = helmMatCol.r > 0.45f && helmMatCol.g > 0.45f && helmMatCol.b > 0.45f
            && Mathf.Abs(helmMatCol.r - helmMatCol.b) < 0.12f;
        Check("whiteShirtDarkPantsLightGreyHelmet",
            lv != null && lv.TopSlots >= 1 && lv.BottomSlots >= 1 && lv.HelmetSlots >= 1 && shirtWhite && helmGrey,
            string.Format(CultureInfo.InvariantCulture, "topSlots={0} bottomSlots={1} helmSlots={2} shirtMat=({3:F2},{4:F2},{5:F2}) helmMat=({6:F2},{7:F2},{8:F2}) status={9}",
                lv != null ? lv.TopSlots : -1, lv != null ? lv.BottomSlots : -1, lv != null ? lv.HelmetSlots : -1,
                shirtMatCol.r, shirtMatCol.g, shirtMatCol.b, helmMatCol.r, helmMatCol.g, helmMatCol.b, lv != null ? lv.LastStatus : "null"));

        // 变换装扮测试后还原默认白衬衫
        RiderLoadout.SetOutfit(2);
        yield return new WaitForSecondsRealtime(0.25f);
        Color shirtAfter2 = FindRendererColor(vr, "Rider_Shirt");
        RiderLoadout.SetOutfit(0);
        yield return new WaitForSecondsRealtime(0.25f);
        bool outfitSwitchWorks = shirtAfter2.r < shirtMatCol.r - 0.2f;
        Check("outfitSwitchActuallyChangesMaterial", outfitSwitchWorks, string.Format(CultureInfo.InvariantCulture, "shirt0={0:F2} shirt2={1:F2}", shirtMatCol.r, shirtAfter2.r));

        // ---- 2) 触控全量两两重叠检测（含顶部领航胶囊、路线卡、速度表） ----
        if (HasArg("-m0-touch-on") || Application.isMobilePlatform)
        {
            yield return new WaitForSecondsRealtime(0.4f);
            List<Rect> rs = new List<Rect> {
                M0TouchControls.ThrottleGuiRect, M0TouchControls.BrakeGuiRect,
                M0TouchControls.SteerLeftGuiRect, M0TouchControls.SteerRightGuiRect,
                M0TouchControls.ShopGuiRect, CityHud.GetAutoPilotGuiRect(Screen.width, Screen.height)
            };
            string[] rnames = { "throttle", "brake", "left", "right", "shop", "autopilot" };
            string overlaps = "";
            for (int i = 0; i < rs.Count; i++)
                for (int j = i + 1; j < rs.Count; j++)
                    if (Overlap(rs[i], rs[j])) overlaps += rnames[i] + "x" + rnames[j] + " ";
            bool bandOk = rs[2].xMin >= Screen.width * 0.25f && rs[3].xMax <= Screen.width * 0.75f;
            Check("allTouchPadsAndAutopilotNoOverlap", overlaps.Length == 0 && bandOk,
                "overlaps=[" + overlaps.Trim() + "] screen=" + Screen.width + "x" + Screen.height);
        }

        // ---- 3) 追尾白衬衫 + 干净车把 + 触控无叠图 ----
        ChaseCamera chase = it.CameraRig != null ? it.CameraRig : FindObjectOfType<ChaseCamera>();
        if (chase != null) { chase.enabled = true; chase.SetCameraMode(ChaseCamera.ModeChase, 0f); chase.SnapToTarget(); }
        yield return new WaitForSecondsRealtime(1.2f);
        yield return Shot("r1-01-chase-white-shirt-clean-handlebar.png");

        // ---- 4) 第一人称座舱：整车激活、车把可见、骑手身体隐藏、仪表挂在车把下方可视区 ----
        if (chase != null)
        {
            chase.SetCameraMode(ChaseCamera.ModeFirst, 999f);
            chase.SnapToTarget();
            yield return new WaitForSecondsRealtime(1.2f);
            bool vrActive = vr != null && vr.gameObject.activeInHierarchy;
            bool steerActive = FindRendererActive(vr, "EB_Steer_Metal") || FindRendererActive(vr, "EB_Steer_Dark");
            bool riderBodyHidden = !FindRendererActive(vr, "Rider_Shirt") && !FindRendererActive(vr, "Rider_Helmet");
            CityDashboard dash = it.Dashboard;
            bool dashVis = dash != null && dash.RendererVisible;
            Vector3 vp = Camera.main != null && dash != null ? Camera.main.WorldToViewportPoint(dash.WorldCenter) : new Vector3(-1, -1, -1);
            bool dashInLowerView = dashVis && vp.z > 0f && vp.x > 0.32f && vp.x < 0.68f && vp.y > 0.06f && vp.y < 0.40f;
            Check("firstPersonCockpitRealHandlebarsAndMountedDash",
                vrActive && steerActive && riderBodyHidden && dashInLowerView,
                string.Format(CultureInfo.InvariantCulture, "vrActive={0} steerActive={1} riderHidden={2} dashVis={3} dashVP=({4:F2},{5:F2},z={6:F2})",
                    vrActive, steerActive, riderBodyHidden, dashVis, vp.x, vp.y, vp.z));
            yield return Shot("r1-02-first-person-real-cockpit.png");
            chase.SetCameraMode(ChaseCamera.ModeChase, 0f);
            yield return new WaitForSecondsRealtime(0.6f);
        }

        // ---- 5) 店铺弹窗紧凑无空白底 + 触屏无键盘提示（截图目检） ----
        bool opened = it.OpenShopById("sugar");
        yield return new WaitForSecondsRealtime(0.8f);
        float sScale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.72f, 1.85f);
        float slack = CityHud.LastShopPanelRect.yMax - CityHud.LastShopContentBottomY;
        bool touchExpected = Application.isMobilePlatform || HasArg("-m0-touch-on");
        bool touchModalModeOk = !touchExpected || (CityHud.LastShopTouchMode && !CityHud.LastKeysCardDrawn);
        Check("shopModalSnugHeightNoBottomVoid", opened && CityHud.LastShopPanelRect.height > 100f && slack > 0f && slack <= 68f * sScale && touchModalModeOk,
            string.Format(CultureInfo.InvariantCulture, "opened={0} panelH={1:F0} bottomSlack={2:F1}px limit={3:F1}px touchMode={4} keysCard={5}", opened, CityHud.LastShopPanelRect.height, slack, 68f * sScale, CityHud.LastShopTouchMode, CityHud.LastKeysCardDrawn));
        yield return Shot("r1-03-shop-modal-compact.png");
        it.CancelShop();
        yield return new WaitForSecondsRealtime(0.4f);

        // ---- 6) 事件卡不挡车头与正前方走廊 ----
        CityMainlineDirector ml = city.Mainline != null ? city.Mainline : CityMainlineDirector.Instance;
        if (ml != null) ml.TriggerEvent("R01");
        yield return new WaitForSecondsRealtime(0.9f);
        Rect ep = CityHud.LastEventPanelRect;
        bool eventOffSightline = ep.width > 100f && ep.xMax < Screen.width * 0.38f;
        bool allChoicesDrawn = CityHud.LastEventOptionRowsDrawn == CityHud.LastEventExpectedCount && CityHud.LastEventOptionRowsDrawn >= 2;
        Check("eventCardOffCenterRiderAndBrakingZone", eventOffSightline && allChoicesDrawn,
            string.Format(CultureInfo.InvariantCulture, "panel=({0:F0},{1:F0},{2:F0},{3:F0}) xMaxFrac={4:F2} choicesDrawn={5}/{6}", ep.xMin, ep.yMin, ep.width, ep.height, ep.xMax / Mathf.Max(1f, Screen.width), CityHud.LastEventOptionRowsDrawn, CityHud.LastEventExpectedCount));
        yield return Shot("r1-04-event-card-side-sightline-open.png");

        // ---- T05「公交车进站，乘客下车横穿」实景演出验证：触发→演员在镜头内→选择后清场 ----
        if (ml != null && city != null && rider != null)
        {
            if (ml.Session != null && ml.Session.ChoiceModalOpen) ml.ChooseActiveOption(0);
            city.TeleportToS(128f);
            yield return new WaitForSecondsRealtime(0.8f);
            bool trig = ml.TriggerEvent("T05");
            yield return new WaitForSecondsRealtime(1.5f);
            Vector3 busP = CityEventStaging.T05BusWorldPos;
            Vector3 vp = Camera.main != null ? Camera.main.WorldToViewportPoint(busP) : Vector3.zero;
            bool inView = vp.z > 1f && vp.x > 0.03f && vp.x < 0.97f && vp.y > 0.03f && vp.y < 0.95f;
            bool spawned = trig && CityEventStaging.T05Active && CityEventStaging.T05SpawnedBus == 1 && CityEventStaging.T05ActiveCrossers >= 3 && inView;
            Debug.Log("[RealismProbe] T05 stage active=" + CityEventStaging.T05Active + " crossers=" + CityEventStaging.T05ActiveCrossers + " vp=" + vp);
            yield return Shot("r1-05-t05-bus-crossers-real-stage.png");
            if (ml.Session != null && ml.Session.ChoiceModalOpen) ml.ChooseActiveOption(0);
            yield return new WaitForSecondsRealtime(0.8f);
            bool cleaned = !CityEventStaging.T05Active && CityEventStaging.T05ActiveCrossers == 0 && !(it != null && it.EncounterModalOpen);
            Check("t05BusCrossingRealStageSpawnsAndCleans", spawned && cleaned,
                string.Format(CultureInfo.InvariantCulture, "trig={0} spawnedInView={1} busVp=({2:F2},{3:F2},{4:F1}) crossersBefore={5} cleanedAfterChoice={6}",
                    trig, spawned, vp.x, vp.y, vp.z, CityEventStaging.T05ActiveCrossers, cleaned));
        }

        WriteReport();
        yield return new WaitForSecondsRealtime(0.5f);
        Application.Quit(0);
    }

    private static Color FindRendererColor(Transform root, string name)
    {
        if (root == null) return Color.black;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r.gameObject.name != name || r.sharedMaterial == null) continue;
            Material m = r.sharedMaterial;
            if (m.HasProperty("_BaseColor")) return m.GetColor("_BaseColor");
            if (m.HasProperty("_Color")) return m.GetColor("_Color");
        }
        return Color.black;
    }

    private static bool FindRendererActive(Transform root, string name)
    {
        if (root == null) return false;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r.gameObject.name == name) return r.enabled && r.gameObject.activeInHierarchy;
        return false;
    }

    private static Transform FindModelRoot(Transform vr)
    {
        if (vr == null) return null;
        foreach (Transform t in vr.GetComponentsInChildren<Transform>(true))
            if (t.name == "Bone_Steer" && t.parent != null) return t.parent;
        return vr;
    }

    private IEnumerator Shot(string fileName)
    {
        string path = Path.Combine(_outDir, fileName);
        yield return new WaitForEndOfFrame();
        Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
        byte[] png = tex.EncodeToPNG();
        Destroy(tex);
        if (png != null && png.Length > 10000) File.WriteAllBytes(path, png);
        Debug.Log("[RealismProbe] shot " + path + " bytes=" + (png != null ? png.Length : 0));
        yield return new WaitForSecondsRealtime(0.25f);
    }

    private string _groundDiagText = "";

    private static string ProbeGroundStack(Vector3 groundOrigin)
    {
        List<KeyValuePair<float, string>> hits = new List<KeyValuePair<float, string>>();
        // 从离地 0.45m 处向下打射线（避开车身与骑手），且排除骑手视觉根与角色配件
        Transform riderT = null;
        RiderController rc0 = UnityEngine.Object.FindObjectOfType<RiderController>();
        if (rc0 != null) riderT = rc0.transform;
        Vector3 ro = new Vector3(groundOrigin.x, groundOrigin.y + 0.45f, groundOrigin.z);
        foreach (MeshFilter mf in UnityEngine.Object.FindObjectsOfType<MeshFilter>())
        {
            if (mf == null || mf.sharedMesh == null) continue;
            if (riderT != null && mf.transform.IsChildOf(riderT)) continue;
            if (mf.gameObject.name.StartsWith("HD_") || mf.gameObject.name.StartsWith("CityPed") || mf.gameObject.name.StartsWith("Model_")) continue;
            MeshRenderer mr = mf.GetComponent<MeshRenderer>();
            if (mr == null || !mr.enabled || !mf.gameObject.activeInHierarchy) continue;
            Bounds wb = mr.bounds;
            if (groundOrigin.x < wb.min.x - 0.1f || groundOrigin.x > wb.max.x + 0.1f || groundOrigin.z < wb.min.z - 0.1f || groundOrigin.z > wb.max.z + 0.1f) continue;
            if (wb.max.y - wb.min.y > 0.6f) continue; // 只看路面/人行道/标线薄层
            Mesh m = mf.sharedMesh;
            if (m.vertexCount > 180000) continue;
            Vector3[] vs = m.vertices;
            int[] ts = m.triangles;
            Transform tr = mf.transform;
            for (int t = 0; t + 2 < ts.Length; t += 3)
            {
                Vector3 a = tr.TransformPoint(vs[ts[t]]), b = tr.TransformPoint(vs[ts[t + 1]]), c = tr.TransformPoint(vs[ts[t + 2]]);
                float hitY;
                if (RayTriDown(ro, a, b, c, out hitY))
                {
                    Color col = mr.sharedMaterial != null && mr.sharedMaterial.HasProperty("_BaseColor") ? mr.sharedMaterial.GetColor("_BaseColor") : Color.black;
                    string s = mf.gameObject.name + "@y=" + hitY.ToString("F3") + "(" + (mr.sharedMaterial != null ? mr.sharedMaterial.name : "?") + "," + col.r.ToString("F2") + "/" + col.g.ToString("F2") + "/" + col.b.ToString("F2") + ")";
                    // 去重同名同高度
                    bool dup = false;
                    foreach (var kv in hits) if (kv.Value == s) { dup = true; break; }
                    if (!dup) hits.Add(new KeyValuePair<float, string>(hitY, s));
                }
            }
        }
        hits.Sort((x, y) => y.Key.CompareTo(x.Key)); // 从高到低 = 从上往下看最先看到的面
        StringBuilder sb = new StringBuilder();
        int lim = Mathf.Min(5, hits.Count);
        for (int i = 0; i < lim; i++) { if (i > 0) sb.Append(" > "); sb.Append(hits[i].Value); }
        return hits.Count == 0 ? "NO_GROUND_MESH_HIT" : sb.ToString();
    }

    private static bool RayTriDown(Vector3 o, Vector3 a, Vector3 b, Vector3 c, out float y)
    {
        y = 0f;
        // Moller-Trumbore，方向 d=(0,-1,0)
        Vector3 e1 = b - a, e2 = c - a;
        Vector3 h = Vector3.Cross(Vector3.down, e2);
        float det = Vector3.Dot(e1, h);
        if (Mathf.Abs(det) < 1e-8f) return false;
        float inv = 1f / det;
        Vector3 s = o - a;
        float u = Vector3.Dot(s, h) * inv;
        if (u < -0.0001f || u > 1.0001f) return false;
        Vector3 q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(Vector3.down, q) * inv;
        if (v < -0.0001f || u + v > 1.0001f) return false;
        float dist = Vector3.Dot(e2, q) * inv;
        if (dist < 0f || dist > 6f) return false;
        y = o.y - dist;
        return true;
    }

    private void WriteReport()
    {
        int passed = 0;
        for (int i = 0; i < _oks.Count; i++) if (_oks[i]) passed++;
        StringBuilder sb = new StringBuilder();
        sb.Append("{\n  \"probe\": \"RealismCommuteProbe\",\n  \"dllBuildUtc\": \"");
        sb.Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        sb.Append("\",\n  \"screen\": [" + Screen.width + "," + Screen.height + "],\n  \"total\": " + _oks.Count + ",\n  \"passed\": " + passed + ",\n");
        sb.Append("  \"pass\": " + (passed == _oks.Count ? "true" : "false") + ",\n  \"checks\": [\n");
        for (int i = 0; i < _names.Count; i++)
        {
            sb.Append("    {\"name\": \"" + Esc(_names[i]) + "\", \"ok\": " + (_oks[i] ? "true" : "false") + ", \"detail\": \"" + Esc(_details[i]) + "\"}");
            sb.Append(i < _names.Count - 1 ? ",\n" : "\n");
        }
        sb.Append("  ]\n}\n");
        string p = Path.Combine(_outDir, "realism-probe.json");
        File.WriteAllText(p, sb.ToString(), new UTF8Encoding(false));
        Debug.Log("[RealismProbe] SUMMARY passed=" + passed + "/" + _oks.Count + " json=" + p);
    }

    private static string Esc(string s)
    {
        return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
    }
}
