using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 湿路平面反射 RendererFeature（W2）：在透明队列前把场景关于路面平面镜像渲染到 RT，
/// 供 SZDQ/WetRoadOverlay 叠加层采样。镜像相机用斜近裁剪面裁掉路面以下几何（含路面自身），
/// 并反转背面剔除；叠加层所在 layer 被镜像相机排除，避免自反馈。
/// 仅挂在 Cinema renderer 上；isActive 由 WetRoadLook.Enabled 控制（A/B 消融）。
/// </summary>
public sealed class PlanarReflectionFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public sealed class Settings
    {
        public int textureSize = 512;
        public float planeHeight = 0.02f;
        public int overlayLayer = 6;
    }

    public Settings settings = new Settings();
    public static PlanarReflectionFeature ActiveInstance { get; private set; }
    private PlanarReflectionPass _pass;
    private RenderTexture _rt;
    private Camera _reflCam;

    public override void Create()
    {
        ActiveInstance = this;
        _pass = new PlanarReflectionPass(this);
        _pass.renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (!WetRoadLook.Enabled) return;
        if (renderingData.cameraData.camera.name == PlanarReflectionPass.ReflCamName) return;
        if (renderingData.cameraData.camera.cameraType != CameraType.Game
            && renderingData.cameraData.camera.cameraType != CameraType.SceneView) return;
        renderer.EnqueuePass(_pass);
    }

    public RenderTexture GetRt()
    {
        if (_rt == null || _rt.width != settings.textureSize)
        {
            if (_rt != null) _rt.Release();
            _rt = new RenderTexture(settings.textureSize, settings.textureSize, 24, RenderTextureFormat.DefaultHDR);
            _rt.name = "SZDQPlanarReflectionRT";
            _rt.antiAliasing = 1;
            _rt.Create();
        }
        return _rt;
    }

    internal Camera GetReflCam()
    {
        if (_reflCam == null)
        {
            GameObject go = new GameObject(PlanarReflectionPass.ReflCamName);
            go.hideFlags = HideFlags.HideAndDontSave;
            _reflCam = go.AddComponent<Camera>();
            _reflCam.enabled = false;
            UniversalAdditionalCameraData data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            data.renderShadows = false;
        }
        return _reflCam;
    }

    protected override void Dispose(bool disposing)
    {
        if (_rt != null) { _rt.Release(); Object.DestroyImmediate(_rt); _rt = null; }
        if (_reflCam != null) Object.DestroyImmediate(_reflCam.gameObject);
        _reflCam = null;
    }

    private sealed class PlanarReflectionPass : ScriptableRenderPass
    {
        public const string ReflCamName = "SZDQ_ReflCam";
        private readonly PlanarReflectionFeature _owner;

        public PlanarReflectionPass(PlanarReflectionFeature owner) { _owner = owner; }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            Camera main = renderingData.cameraData.camera;
            if (main.name == ReflCamName) return;
            Camera refl = _owner.GetReflCam();
            RenderTexture rt = _owner.GetRt();
            float h = _owner.settings.planeHeight;

            refl.CopyFrom(main);
            refl.enabled = false;
            refl.targetTexture = rt;
            refl.clearFlags = CameraClearFlags.Skybox;
            refl.cullingMask = ~(1 << _owner.settings.overlayLayer);
            refl.allowHDR = true;
            refl.allowMSAA = false;
            UniversalAdditionalCameraData rd = refl.GetUniversalAdditionalCameraData();
            rd.renderPostProcessing = false;
            rd.renderShadows = false;

            // 镜像世界：V' = V * M，M 为关于 y=h 平面的镜像
            Matrix4x4 m = Matrix4x4.TRS(new Vector3(0f, 2f * h, 0f), Quaternion.identity, new Vector3(1f, -1f, 1f));
            refl.worldToCameraMatrix = main.worldToCameraMatrix * m;
            refl.ResetProjectionMatrix(); // 清掉上一帧 oblique，回到干净透视基（CalculateObliqueMatrix 以当前投影为基）

            // 斜近裁剪面：裁掉路面平面以下几何（含路面自身）。相机空间平面 = (V'^-1)^T * 世界平面
            Vector4 planeWS = new Vector4(0f, 1f, 0f, -h);
            Matrix4x4 invT = Matrix4x4.Transpose(Matrix4x4.Inverse(refl.worldToCameraMatrix));
            Vector4 planeCS = invT * planeWS;
            Vector4 keepCS = refl.worldToCameraMatrix * new Vector4(0f, h + 1f, 0f, 1f);
            if (Vector4.Dot(planeCS, keepCS) < 0f) planeCS = -planeCS;
            refl.projectionMatrix = refl.CalculateObliqueMatrix(planeCS);

            // 手动 Cull + DrawRenderers（不嵌套 RenderSingleCamera：共享 renderer 实例会被嵌套渲染破坏 renderBlocks）
            ScriptableCullingParameters cullParams;
            if (!refl.TryGetCullingParameters(out cullParams)) return;
            CullingResults cullResults = context.Cull(ref cullParams);

            // 反射不画阴影：暂存主相机阴影关键字，反射期间关闭，结束后恢复
            string[] shadowKws = { "_MAIN_LIGHT_SHADOWS", "_MAIN_LIGHT_SHADOWS_CASCADE", "_SHADOWS_SOFT", "_ADDITIONAL_LIGHT_SHADOWS" };
            bool[] kwState = new bool[shadowKws.Length];
            for (int i = 0; i < shadowKws.Length; i++) kwState[i] = Shader.IsKeywordEnabled(shadowKws[i]);

            CommandBuffer cmd = CommandBufferPool.Get("SZDQPlanarReflection");
            cmd.SetRenderTarget(rt);
            cmd.SetViewport(new Rect(0f, 0f, rt.width, rt.height));
            cmd.ClearRenderTarget(true, true, Color.black);
            cmd.SetInvertCulling(true); // 镜像翻转绕序
            for (int i = 0; i < shadowKws.Length; i++) cmd.DisableShaderKeyword(shadowKws[i]);
            context.ExecuteCommandBuffer(cmd);
            cmd.Clear();

            context.SetupCameraProperties(refl);
            context.DrawSkybox(refl);

            FilteringSettings filterOpaque = new FilteringSettings(RenderQueueRange.opaque, refl.cullingMask);
            SortingSettings sortOpaque = new SortingSettings(refl) { criteria = SortingCriteria.CommonOpaque };
            DrawingSettings drawOpaque = new DrawingSettings(new ShaderTagId("UniversalForward"), sortOpaque);
            drawOpaque.SetShaderPassName(1, new ShaderTagId("UniversalForwardOnly"));
            drawOpaque.perObjectData = PerObjectData.Lightmaps | PerObjectData.ReflectionProbes | PerObjectData.LightProbe;
            drawOpaque.enableInstancing = GpuInstancingPolicy.Enabled;
            context.DrawRenderers(cullResults, ref drawOpaque, ref filterOpaque);

            FilteringSettings filterTrans = new FilteringSettings(RenderQueueRange.transparent, refl.cullingMask);
            SortingSettings sortTrans = new SortingSettings(refl) { criteria = SortingCriteria.CommonTransparent };
            DrawingSettings drawTrans = new DrawingSettings(new ShaderTagId("UniversalForward"), sortTrans);
            drawTrans.SetShaderPassName(1, new ShaderTagId("UniversalForwardOnly"));
            drawTrans.perObjectData = PerObjectData.Lightmaps | PerObjectData.ReflectionProbes | PerObjectData.LightProbe;
            drawTrans.enableInstancing = GpuInstancingPolicy.Enabled;
            context.DrawRenderers(cullResults, ref drawTrans, ref filterTrans);

            cmd.SetInvertCulling(false);
            for (int i = 0; i < shadowKws.Length; i++)
                if (kwState[i]) cmd.EnableShaderKeyword(shadowKws[i]);
            cmd.SetGlobalTexture("_SZDQPlanarReflection", rt);
            cmd.SetGlobalMatrix("_SZDQReflVP", refl.projectionMatrix * refl.worldToCameraMatrix);
            // 恢复主相机渲染目标与视口：防止 SetRenderTarget(rt) 泄漏到后续 transparent block
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget, BuiltinRenderTextureType.Depth);
            cmd.SetViewport(new Rect(0f, 0f, main.pixelWidth, main.pixelHeight));
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);

            context.SetupCameraProperties(main); // 恢复主相机 shader _globals
        }
    }
}