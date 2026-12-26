using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 把一款载具配置（配色 + 配件套件 + 餐箱）套到任意电鸡视觉根节点上。
/// 玩家实车与车库 3D 预览共用同一套实现，保证「预览看到什么，骑上就是什么」。
/// 仅通过 MaterialPropertyBlock 改颜色/平滑度，不新建材质资产、不改原 prefab。
/// </summary>
public static class VehicleAppearance
{
    public const int PreviewLayer = 31;
    public const string AccessoriesRootName = "VehicleAccessories";
    private const string DarkMatName = "EBDetail_Dark";

    private static Material _glass;
    private static Material _ground;
    public static bool LastAppliedDeliveryBox { get; private set; } = false;
    public static bool LastDeliveryBoxApplied { get; private set; } = false;

    /// <summary>外层骨骼与内层网格同名 Delivery_Box 双层嵌套：统一处理全部匹配节点，杜绝只关一层或漏掉内层。</summary>
    public static void SetDeliveryBoxActive(Transform root, bool on)
    {
        LastAppliedDeliveryBox = on;
        LastDeliveryBoxApplied = true;
        if (root == null) return;
        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null) continue;
            string n = all[i].name;
            if (n == "Delivery_Box" || n == "Delivery_Box_SF3D")
                if (all[i].gameObject.activeSelf != on) all[i].gameObject.SetActive(on);
        }
    }

    public static int Apply(Transform visualRoot, VehicleEntry spec)
    {
        if (visualRoot == null || spec == null) return 0;

        DestroyAccessories(visualRoot);

        Renderer bodyRenderer = null;
        Renderer darkRenderer = null;
        Renderer metalRenderer = null;
        Renderer lightRenderer = null;
        Renderer redRenderer = null;
        int bodyCount = 0;

        Renderer[] renderers = visualRoot.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            string mn = r.sharedMaterial != null ? r.sharedMaterial.name : string.Empty;
            if (IsBodyMaterial(mn))
            {
                bodyCount++;
                if (bodyRenderer == null) bodyRenderer = r;
                ApplyOverride(r, spec.PaintColor, spec.smoothness);
            }
            else if (mn == DarkMatName) { if (darkRenderer == null) darkRenderer = r; }
            else if (mn == "EBDetail_Metal") { if (metalRenderer == null) metalRenderer = r; }
            else if (mn == "EBDetail_LightFront") { if (lightRenderer == null) lightRenderer = r; }
            else if (mn == "EBDetail_LightRear") { if (redRenderer == null) redRenderer = r; }
        }

        // 餐箱：复用 prefab 自带 Delivery_Box 节点。
        SetDeliveryBoxActive(visualRoot, spec.deliveryBox);

        Material paintMat = bodyRenderer != null ? bodyRenderer.sharedMaterial : null;
        Material darkMat = darkRenderer != null ? darkRenderer.sharedMaterial : paintMat;
        Material metalMat = metalRenderer != null ? metalRenderer.sharedMaterial : darkMat;
        Material lightMat = lightRenderer != null ? lightRenderer.sharedMaterial : paintMat;

        GameObject accGo = new GameObject(AccessoriesRootName);
        accGo.transform.SetParent(visualRoot, false);

        KitContext c = new KitContext();
        c.root = accGo.transform;
        c.paint = paintMat;
        c.dark = darkMat;
        c.metal = metalMat;
        c.light = lightMat;
        c.paintColor = spec.PaintColor;
        c.glass = GetGlass(darkMat);
        c.darkColor = new Color(0.026f, 0.028f, 0.032f, 1f);
        c.metalColor = new Color(0.62f, 0.64f, 0.68f, 1f);
        c.softDark = new Color(0.045f, 0.047f, 0.052f, 1f);
        BuildKit(c, spec);
        return bodyCount;
    }

    public static int CountAccessoryRenderers(Transform visualRoot)
    {
        if (visualRoot == null) return 0;
        Transform acc = visualRoot.Find(AccessoriesRootName);
        if (acc == null) return 0;
        return acc.GetComponentsInChildren<Renderer>(true).Length;
    }

    private static void BuildKit(KitContext c, VehicleEntry spec)
    {
        switch (spec.kit ?? string.Empty)
        {
            case "light_basket":
                Basket(c, "Light", new Vector3(0f, 0.705f, 0.675f), 0.30f, 0.215f, 0.175f, c.dark, c.darkColor);
                c.Cyl("Acc_LightStrutL", new Vector3(-0.10f, 0.50f, 0.60f), new Vector3(-0.085f, 0.62f, 0.645f), 0.009f, c.metal, c.metalColor);
                c.Cyl("Acc_LightStrutR", new Vector3(0.10f, 0.50f, 0.60f), new Vector3(0.085f, 0.62f, 0.645f), 0.009f, c.metal, c.metalColor);
                break;

            case "longrange_panniers":
                Pannier(c, -1f, false);
                Pannier(c, 1f, false);
                break;

            case "delivery_phone":
                PhoneMount(c);
                break;

            case "delivery_long":
                Pannier(c, -1f, false);
                PhoneMount(c);
                c.Box("Acc_DeliveryLongPack", new Vector3(-0.268f, 0.57f, -0.62f), new Vector3(0.022f, 0.20f, 0.25f), c.paint, c.paintColor);
                break;

            case "canopy":
                Canopy(c);
                break;

            case "used_patch":
                UsedPatch(c);
                break;

            case "fold_hinge":
                FoldKit(c);
                break;

            case "cargo_heavy":
                CargoKit(c);
                break;

            case "offroad_guard":
                OffroadKit(c);
                break;
        }
    }

    // ---------------- 套件 ----------------

    private static void PhoneMount(KitContext c)
    {
        c.Box("Acc_PhoneBody", new Vector3(0.108f, 1.066f, 0.512f), new Vector3(0.090f, 0.168f, 0.018f), c.dark, c.darkColor, new Vector3(-24f, 0f, -4f));
        c.Cyl("Acc_PhoneArm", new Vector3(0.080f, 0.986f, 0.474f), new Vector3(0.102f, 1.045f, 0.500f), 0.010f, c.metal, c.metalColor);
        c.Cyl("Acc_PhoneClamp", new Vector3(0.055f, 0.986f, 0.468f), new Vector3(0.115f, 0.986f, 0.468f), 0.016f, c.dark, c.darkColor);
    }

    private static void Pannier(KitContext c, float side, bool stripOnly)
    {
        if (stripOnly) return;
        float x = side * 0.208f;
        c.Box("Acc_PannierCase", new Vector3(x, 0.545f, -0.62f), new Vector3(0.095f, 0.300f, 0.340f), c.dark, c.darkColor);
        c.Box("Acc_PannierLid", new Vector3(side * 0.2575f, 0.668f, -0.62f), new Vector3(0.008f, 0.045f, 0.345f), c.paint, c.paintColor);
        c.Box("Acc_PannierStrapF", new Vector3(x, 0.545f, -0.492f), new Vector3(0.099f, 0.306f, 0.018f), c.metal, c.metalColor);
        c.Box("Acc_PannierStrapR", new Vector3(x, 0.545f, -0.748f), new Vector3(0.099f, 0.306f, 0.018f), c.metal, c.metalColor);
        c.Cyl("Acc_PannierArmTop", new Vector3(side * 0.140f, 0.760f, -0.56f), new Vector3(x, 0.698f, -0.56f), 0.010f, c.metal, c.metalColor);
        c.Cyl("Acc_PannierArmMid", new Vector3(side * 0.140f, 0.420f, -0.62f), new Vector3(x, 0.420f, -0.62f), 0.010f, c.metal, c.metalColor);
    }

    private static void Canopy(KitContext c)
    {
        float roofY = 1.94f;
        c.Box("Acc_CanopyRoof", new Vector3(0f, roofY, -0.15f), new Vector3(0.82f, 0.050f, 1.62f), c.dark, new Color(0.034f, 0.037f, 0.045f, 1f), new Vector3(2f, 0f, 0f));
        c.Box("Acc_CanopyRoofTrimF", new Vector3(0f, roofY - 0.004f, 0.652f), new Vector3(0.825f, 0.036f, 0.046f), c.paint, c.paintColor);
        c.Box("Acc_CanopyRoofTrimR", new Vector3(0f, roofY - 0.010f, -0.952f), new Vector3(0.825f, 0.036f, 0.046f), c.paint, c.paintColor);
        for (int s = -1; s <= 1; s += 2)
        {
            float sx = s;
            c.Cyl("Acc_CanopyPostFront", new Vector3(sx * 0.205f, 1.000f, 0.440f), new Vector3(sx * 0.300f, 1.915f, 0.360f), 0.016f, c.metal, c.metalColor);
            c.Cyl("Acc_CanopyPostRear", new Vector3(sx * 0.118f, 0.840f, -0.740f), new Vector3(sx * 0.270f, 1.915f, -0.760f), 0.016f, c.metal, c.metalColor);
            c.Cyl("Acc_CanopyRail", new Vector3(sx * 0.300f, 1.920f, 0.360f), new Vector3(sx * 0.270f, 1.920f, -0.760f), 0.012f, c.metal, c.metalColor);
            c.Cyl("Acc_CanopyPostLower", new Vector3(sx * 0.165f, 0.700f, 0.465f), new Vector3(sx * 0.205f, 1.000f, 0.440f), 0.013f, c.metal, c.metalColor);
            c.Box("Acc_CanopyCurtain", new Vector3(sx * 0.405f, 1.405f, -0.140f), new Vector3(0.012f, 0.640f, 0.880f), c.glass, new Color(1f, 1f, 1f, 1f), new Vector3(0f, 0f, sx * -5f));
        }
        c.Cyl("Acc_CanopyCrossF", new Vector3(-0.300f, 1.915f, 0.360f), new Vector3(0.300f, 1.915f, 0.360f), 0.012f, c.metal, c.metalColor);
        c.Cyl("Acc_CanopyCrossR", new Vector3(-0.270f, 1.915f, -0.760f), new Vector3(0.270f, 1.915f, -0.760f), 0.012f, c.metal, c.metalColor);
        c.Box("Acc_CanopyWindshield", new Vector3(0f, 1.475f, 0.520f), new Vector3(0.560f, 0.840f, 0.014f), c.glass, new Color(1f, 1f, 1f, 1f), new Vector3(-7f, 0f, 0f));
    }

    private static void UsedPatch(KitContext c)
    {
        c.Box("Acc_UsedPatch", new Vector3(0.1608f, 0.585f, -0.470f), new Vector3(0.010f, 0.235f, 0.440f), c.dark, new Color(0.060f, 0.060f, 0.065f, 1f));
        c.Box("Acc_UsedTapeA", new Vector3(0.1675f, 0.625f, -0.392f), new Vector3(0.004f, 0.044f, 0.250f), c.dark, new Color(0.020f, 0.020f, 0.022f, 1f), new Vector3(32f, 0f, 0f));
        c.Box("Acc_UsedTapeB", new Vector3(0.1678f, 0.560f, -0.540f), new Vector3(0.004f, 0.040f, 0.210f), c.dark, new Color(0.020f, 0.020f, 0.022f, 1f), new Vector3(-28f, 0f, 0f));
        // 后货架绑带 + 旧雨衣卷
        c.Cyl("Acc_UsedRoll", new Vector3(-0.130f, 0.885f, -0.640f), new Vector3(0.130f, 0.885f, -0.640f), 0.052f, c.dark, new Color(0.085f, 0.090f, 0.095f, 1f));
        c.Box("Acc_UsedStrapA", new Vector3(-0.060f, 0.885f, -0.640f), new Vector3(0.018f, 0.110f, 0.110f), c.dark, c.darkColor);
        c.Box("Acc_UsedStrapB", new Vector3(0.060f, 0.885f, -0.640f), new Vector3(0.018f, 0.110f, 0.110f), c.dark, c.darkColor);
    }

    private static void FoldKit(KitContext c)
    {
        // 折叠锁扣：装在前围底部背面，左右各露出一点
        c.Box("Acc_FoldHinge", new Vector3(0f, 0.405f, 0.425f), new Vector3(0.235f, 0.105f, 0.095f), c.dark, c.darkColor);
        c.Cyl("Acc_FoldPinA", new Vector3(-0.132f, 0.405f, 0.390f), new Vector3(0.132f, 0.405f, 0.390f), 0.022f, c.metal, c.metalColor);
        c.Cyl("Acc_FoldPinB", new Vector3(-0.132f, 0.405f, 0.460f), new Vector3(0.132f, 0.405f, 0.460f), 0.022f, c.metal, c.metalColor);
        c.Box("Acc_FoldLatch", new Vector3(0.130f, 0.410f, 0.425f), new Vector3(0.036f, 0.070f, 0.085f), c.paint, c.paintColor);
        // 车头卷口小包
        c.Cyl("Acc_FoldBag", new Vector3(-0.158f, 0.730f, 0.598f), new Vector3(0.158f, 0.730f, 0.598f), 0.080f, c.dark, new Color(0.050f, 0.054f, 0.060f, 1f));
        c.Box("Acc_FoldStrapA", new Vector3(-0.074f, 0.730f, 0.598f), new Vector3(0.020f, 0.168f, 0.168f), c.paint, c.paintColor);
        c.Box("Acc_FoldStrapB", new Vector3(0.074f, 0.730f, 0.598f), new Vector3(0.020f, 0.168f, 0.168f), c.paint, c.paintColor);
        c.Cyl("Acc_FoldBagBracket", new Vector3(-0.10f, 0.62f, 0.56f), new Vector3(-0.08f, 0.70f, 0.58f), 0.009f, c.metal, c.metalColor);
        c.Cyl("Acc_FoldBagBracket2", new Vector3(0.10f, 0.62f, 0.56f), new Vector3(0.08f, 0.70f, 0.58f), 0.009f, c.metal, c.metalColor);
    }

    private static void CargoKit(KitContext c)
    {
        Basket(c, "Cargo", new Vector3(0f, 0.765f, 0.705f), 0.43f, 0.30f, 0.25f, c.metal, new Color(0.30f, 0.32f, 0.35f, 1f));
        c.Box("Acc_CargoBasketBarA", new Vector3(0f, 0.700f, 0.857f), new Vector3(0.44f, 0.018f, 0.018f), c.metal, c.metalColor);
        c.Box("Acc_CargoBasketBarB", new Vector3(0f, 0.800f, 0.857f), new Vector3(0.44f, 0.018f, 0.018f), c.metal, c.metalColor);
        c.Cyl("Acc_CargoStrutL", new Vector3(-0.110f, 0.470f, 0.600f), new Vector3(-0.120f, 0.650f, 0.650f), 0.014f, c.metal, c.metalColor);
        c.Cyl("Acc_CargoStrutR", new Vector3(0.110f, 0.470f, 0.600f), new Vector3(0.120f, 0.650f, 0.650f), 0.014f, c.metal, c.metalColor);
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * 0.195f;
            c.Cyl("Acc_CargoGuardPostF", new Vector3(x, 0.500f, -0.480f), new Vector3(x, 0.885f, -0.480f), 0.013f, c.metal, c.metalColor);
            c.Cyl("Acc_CargoGuardPostR", new Vector3(x, 0.500f, -0.880f), new Vector3(x, 0.885f, -0.880f), 0.013f, c.metal, c.metalColor);
            c.Cyl("Acc_CargoGuardTop", new Vector3(x, 0.885f, -0.880f), new Vector3(x, 0.885f, -0.480f), 0.013f, c.metal, c.metalColor);
            c.Cyl("Acc_CargoGuardMid", new Vector3(x, 0.700f, -0.880f), new Vector3(x, 0.700f, -0.480f), 0.010f, c.metal, c.metalColor);
        }
        c.Box("Acc_CargoHazard", new Vector3(0f, 0.716f, -0.806f), new Vector3(0.170f, 0.040f, 0.012f), c.dark, new Color(0.90f, 0.70f, 0.08f, 1f));
        c.Box("Acc_CargoMudflap", new Vector3(0f, 0.205f, 0.845f), new Vector3(0.145f, 0.160f, 0.014f), c.dark, c.darkColor, new Vector3(-12f, 0f, 0f));
    }

    private static void OffroadKit(KitContext c)
    {
        for (int s = -1; s <= 1; s += 2)
        {
            float sx = s;
            float lx = sx * 0.100f;
            c.Cyl("Acc_OffroadLampHousing", new Vector3(lx, 0.735f, 0.556f), new Vector3(lx, 0.735f, 0.606f), 0.041f, c.metal, new Color(0.16f, 0.17f, 0.19f, 1f));
            c.Cyl("Acc_OffroadLampLens", new Vector3(lx, 0.735f, 0.606f), new Vector3(lx, 0.735f, 0.619f), 0.034f, c.light, new Color(1.00f, 0.95f, 0.82f, 1f));
            c.Cyl("Acc_OffroadCrashA", new Vector3(sx * 0.160f, 0.300f, 0.360f), new Vector3(sx * 0.190f, 0.770f, 0.460f), 0.014f, c.metal, c.metalColor);
            c.Cyl("Acc_OffroadCrashB", new Vector3(sx * 0.190f, 0.770f, 0.460f), new Vector3(sx * 0.190f, 0.770f, 0.250f), 0.014f, c.metal, c.metalColor);
            c.Cyl("Acc_OffroadCrashC", new Vector3(sx * 0.190f, 0.770f, 0.250f), new Vector3(sx * 0.160f, 0.300f, 0.180f), 0.014f, c.metal, c.metalColor);
        }
        // 大灯护网
        for (int k = -1; k <= 1; k++)
        {
            float gx = k * 0.07f;
            c.Cyl("Acc_OffroadGrillV", new Vector3(gx, 0.788f, 0.590f), new Vector3(gx, 0.862f, 0.590f), 0.0045f, c.metal, c.metalColor);
        }
        c.Cyl("Acc_OffroadGrillH1", new Vector3(-0.095f, 0.825f, 0.592f), new Vector3(0.095f, 0.825f, 0.592f), 0.0045f, c.metal, c.metalColor);
        c.Cyl("Acc_OffroadGrillH2", new Vector3(-0.095f, 0.855f, 0.592f), new Vector3(0.095f, 0.855f, 0.592f), 0.0045f, c.metal, c.metalColor);
        // 底部护板
        c.Box("Acc_OffroadSkid", new Vector3(0f, 0.218f, 0.060f), new Vector3(0.270f, 0.028f, 0.500f), c.metal, new Color(0.10f, 0.11f, 0.12f, 1f));
    }

    private static void Basket(KitContext c, string tag, Vector3 center, float w, float d, float h, Material mat, Color col)
    {
        float halfW = w * 0.5f;
        float halfD = d * 0.5f;
        float halfH = h * 0.5f;
        c.Box("Acc_" + tag + "BasketBottom", center + new Vector3(0f, -halfH, 0f), new Vector3(w, 0.012f, d), mat, col);
        c.Box("Acc_" + tag + "BasketRimF", center + new Vector3(0f, halfH, halfD), new Vector3(w + 0.012f, 0.014f, 0.012f), mat, col);
        c.Box("Acc_" + tag + "BasketRimB", center + new Vector3(0f, halfH, -halfD), new Vector3(w + 0.012f, 0.014f, 0.012f), mat, col);
        c.Box("Acc_" + tag + "BasketRimL", center + new Vector3(-halfW, halfH, 0f), new Vector3(0.012f, 0.014f, d), mat, col);
        c.Box("Acc_" + tag + "BasketRimR", center + new Vector3(halfW, halfH, 0f), new Vector3(0.012f, 0.014f, d), mat, col);
        for (int i = 0; i <= 4; i++)
        {
            float x = -halfW + w * i / 4f;
            c.Box("Acc_" + tag + "BasketSlatF" + i, center + new Vector3(x, 0f, halfD), new Vector3(0.010f, h, 0.010f), mat, col);
            c.Box("Acc_" + tag + "BasketSlatB" + i, center + new Vector3(x, 0f, -halfD), new Vector3(0.010f, h, 0.010f), mat, col);
        }
        for (int j = 1; j <= 2; j++)
        {
            float z = -halfD + d * j / 3f;
            c.Box("Acc_" + tag + "BasketSlatL" + j, center + new Vector3(-halfW, 0f, z), new Vector3(0.010f, h, 0.010f), mat, col);
            c.Box("Acc_" + tag + "BasketSlatR" + j, center + new Vector3(halfW, 0f, z), new Vector3(0.010f, h, 0.010f), mat, col);
        }
    }

    // ---------------- 材质与渲染工具 ----------------

    private static bool IsBodyMaterial(string materialName)
    {
        if (string.IsNullOrEmpty(materialName)) return false;
        return materialName.StartsWith("M0Art_Paint_") || materialName == "EBDetail_Body" || materialName.StartsWith("EBDetail_Body ");
    }

    public static void ApplyOverride(Renderer renderer, Color color, float smoothness)
    {
        if (renderer == null) return;
        MaterialPropertyBlock mpb = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(mpb);
        mpb.SetColor("_BaseColor", color);
        mpb.SetColor("_Color", color);
        if (smoothness >= 0f)
        {
            mpb.SetFloat("_Smoothness", smoothness);
            mpb.SetFloat("_Glossiness", smoothness);
        }
        renderer.SetPropertyBlock(mpb);
    }

    private static Material GetGlass(Material baseMat)
    {
        if (_glass != null) return _glass;
        if (baseMat == null) return null;
        _glass = new Material(baseMat);
        _glass.name = "VehicleGarage_Glass";
        _glass.SetFloat("_Surface", 1f);
        _glass.SetFloat("_Blend", 0f);
        _glass.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        _glass.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        _glass.SetFloat("_ZWrite", 0f);
        _glass.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        _glass.SetOverrideTag("RenderType", "Transparent");
        _glass.renderQueue = 3000;
        _glass.SetColor("_BaseColor", new Color(0.40f, 0.48f, 0.56f, 0.17f));
        _glass.SetColor("_Color", new Color(0.40f, 0.48f, 0.56f, 0.17f));
        _glass.SetFloat("_Smoothness", 0.9f);
        _glass.SetFloat("_Glossiness", 0.9f);
        return _glass;
    }

    public static Material GetPreviewGround(Material baseMat)
    {
        if (_ground != null) return _ground;
        if (baseMat == null) return null;
        _ground = new Material(baseMat);
        _ground.name = "VehicleGarage_Ground";
        _ground.SetColor("_BaseColor", new Color(0.055f, 0.060f, 0.070f, 1f));
        _ground.SetColor("_Color", new Color(0.055f, 0.060f, 0.070f, 1f));
        _ground.SetFloat("_Smoothness", 0.28f);
        _ground.SetFloat("_Glossiness", 0.28f);
        _ground.SetFloat("_Metallic", 0.05f);
        return _ground;
    }

    public static void SetLayerRecursive(GameObject go, int layer)
    {
        if (go == null) return;
        Transform[] all = go.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++) all[i].gameObject.layer = layer;
    }

    public static Transform FindDeep(Transform root, string name)
    {
        if (root == null) return null;
        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name == name) return all[i];
        }
        return null;
    }

    private static void DestroyAccessories(Transform visualRoot)
    {
        Transform acc = visualRoot.Find(AccessoriesRootName);
        if (acc == null) return;
        // 立刻改名再走 Destroy（帧末才真正销毁），避免新根节点创建后 Find 命中尚未销毁的旧根。
        acc.name = "__old_" + AccessoriesRootName;
        acc.gameObject.SetActive(false);
        DestroyNow(acc.gameObject);
    }

    public static void DestroyNow(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Object.Destroy(obj);
        else Object.DestroyImmediate(obj);
    }

    private sealed class KitContext
    {
        public Transform root;
        public Material paint;
        public Material dark;
        public Material metal;
        public Material light;
        public Material glass;
        public Color paintColor;
        public Color darkColor;
        public Color metalColor;
        public Color softDark;

        public GameObject Box(string name, Vector3 pos, Vector3 size, Material mat, Color color)
        {
            return Box(name, pos, size, mat, color, Vector3.zero);
        }

        public GameObject Box(string name, Vector3 pos, Vector3 size, Material mat, Color color, Vector3 euler)
        {
            return Make(PrimitiveType.Cube, name, pos, size, mat, color, euler);
        }

        public GameObject Cyl(string name, Vector3 p0, Vector3 p1, float radius, Material mat, Color color)
        {
            Vector3 delta = p1 - p0;
            float len = delta.magnitude;
            if (len < 0.0001f) return null;
            Vector3 mid = (p0 + p1) * 0.5f;
            GameObject go = Make(PrimitiveType.Cylinder, name, mid, new Vector3(radius * 2f, len * 0.5f, radius * 2f), mat, color, Vector3.zero);
            if (go != null) go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, delta.normalized);
            return go;
        }

        private GameObject Make(PrimitiveType type, string name, Vector3 pos, Vector3 size, Material mat, Color color, Vector3 euler)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Collider col = go.GetComponent<Collider>();
            if (col != null) DestroyNow(col);
            go.transform.SetParent(root, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = size;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                if (mat != null) r.sharedMaterial = mat;
                if (mat != glass) ApplyOverride(r, color, -1f);
            }
            return go;
        }
    }
}