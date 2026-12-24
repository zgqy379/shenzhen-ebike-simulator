// 2026-12-23 GLES3 3D 白屏根因与 LUT 修复验证探针 v4（opt-in：仅 CLI -render-pipeline-diag 或外部 render_diag.flag 存在时启动）
// 背景：Pass 4 S1 证 postOff 恢复真 3D；Pass 5 P0..P7 证切 Tonemapping(None/Neutral) / Bloom(0/HQ off) 在 HDR LUT 下全无效，
//       切 LDR LUT 变为黑底+纯原色块崩坏，切回 HDR LUT 又纯白。URP ColorGradingLutPass.cs:113/255 用 ClearFlag.None +
//       BlitCameraTexture(internalLutTarget -> internalLutTarget)（source 与 destination 同一张纹理，GLES3 feedback loop）。
// v4 验证：
//   Mode 0 = 关闭重画（URP 原 LUT 路径原样保留）
//   Mode 1 = 在 LUT pass 之后立即用 URP 已配置好的 m_LutBuilderHdr/Ldr 材质，以 _BlitTexture=whiteTexture（不同纹理，绝无反馈绑定）重画进 _InternalGradingLut
//   Mode 2 = 用 CPU 精确生成 LogC->NeutralTonemap（HDR）或线性恒等（LDR）LUT，以独立 Texture2D 作为 source Blit 进 _InternalGradingLut
// 同时读出 _InternalGradingLut 的原始像素统计与可视图，定位 LUT 生成端 vs UberPost 采样端。
// 正常启动（无 flag）时仅 30 秒只读 File.Exists 轮询，零场景修改、零画质修改、超时自动销毁。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public sealed class LutFixRendererFeature : ScriptableRendererFeature
{
    public override void Create() { }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (RenderPipelineDiagProbe.CleanLutMode == 0) return;
        RenderPipelineDiagProbe.ActiveFeatureRenderer = renderer;
        renderer.EnqueuePass(RenderPipelineDiagProbe.SharedLutFixPass);
    }
}

public sealed class LutFixPass : ScriptableRenderPass
{
    private MaterialPropertyBlock _mpb = new MaterialPropertyBlock();

    public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
    {
        int mode = RenderPipelineDiagProbe.CleanLutMode;
        if (mode == 0) return;
        if (renderingData.cameraData.isPreviewCamera || renderingData.cameraData.renderType != CameraRenderType.Base) return;
        if (!renderingData.cameraData.postProcessEnabled) return;
        Camera cam = renderingData.cameraData.camera;
        if (cam == null || !cam.CompareTag("MainCamera")) return;

        RenderTexture lutRt = RenderPipelineDiagProbe.FindInternalLutRt(false);
        if (lutRt == null || !lutRt.IsCreated()) return;

        UniversalRenderPipelineAsset uasset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        bool hdrGrading = uasset != null && uasset.supportsHDR && uasset.colorGradingMode == ColorGradingMode.HighDynamicRange;

        CommandBuffer cmd = CommandBufferPool.Get("LutCleanRewrite");
        if (mode == 1)
        {
            Material m = RenderPipelineDiagProbe.GetLutBuilderMaterial(hdrGrading);
            if (m == null) { CommandBufferPool.Release(cmd); return; }
            CoreUtils.SetRenderTarget(cmd, (RenderTargetIdentifier)lutRt, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, ClearFlag.None, Color.clear);
            cmd.SetViewport(new Rect(0, 0, lutRt.width, lutRt.height));
            _mpb.Clear();
            _mpb.SetVector("_BlitScaleBias", new Vector4(1f, 1f, 0f, 0f));
            _mpb.SetVector("_BlitScaleBiasRt", new Vector4(1f, 1f, 0f, 0f));
            _mpb.SetFloat("_BlitMipLevel", 0f);
            _mpb.SetTexture("_BlitTexture", Texture2D.whiteTexture);
            cmd.DrawProcedural(Matrix4x4.identity, m, 0, MeshTopology.Triangles, 3, 1, _mpb);
            RenderPipelineDiagProbe.LastRewriteDetail = "m1 mat=" + m.name + " kw=[" + string.Join(",", m.shaderKeywords) + "]";
        }
        else if (mode == 2)
        {
            Texture2D cpuTex = RenderPipelineDiagProbe.GetOrBuildCpuLut(hdrGrading);
            if (cpuTex == null) { CommandBufferPool.Release(cmd); return; }
            cmd.Blit(cpuTex, lutRt);
            RenderPipelineDiagProbe.LastRewriteDetail = "m2 cpuTex hdr=" + hdrGrading;
        }

        context.ExecuteCommandBuffer(cmd);
        cmd.Clear();
        CommandBufferPool.Release(cmd);
        RenderPipelineDiagProbe.CleanLutDrawCount++;
    }
}

public sealed class RenderPipelineDiagProbe : MonoBehaviour
{
    public static int CleanLutMode = 0;
    public static int CleanLutDrawCount = 0;
    public static string LastRewriteDetail = "";
    public static ScriptableRenderer ActiveFeatureRenderer = null;
    private static ScriptableRenderPass _sharedPass;
    private static ScriptableRendererFeature _sharedFeature;

    public static ScriptableRenderPass SharedLutFixPass
    {
        get
        {
            if (_sharedPass == null)
            {
                _sharedPass = new LutFixPass();
                _sharedPass.renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPrePasses + 1);
            }
            return _sharedPass;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (HasCliFlag() || FlagExists(out _))
        {
            StartDiagObject();
            return;
        }
#if UNITY_ANDROID
        GameObject w = new GameObject("__RenderDiagFlagWatcher");
        DontDestroyOnLoad(w);
        w.AddComponent<RenderDiagFlagWatcher>();
#endif
    }

    private static bool HasCliFlag()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "-render-pipeline-diag", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static string ExternalFilesDir()
    {
        try
        {
            string id = Application.identifier;
            if (string.IsNullOrEmpty(id)) return "";
            return "/sdcard/Android/data/" + id + "/files";
        }
        catch { return ""; }
    }

    public static string FlagPath()
    {
        string ext = ExternalFilesDir();
        if (!string.IsNullOrEmpty(ext)) return ext + "/render_diag.flag";
        return Path.Combine(Application.persistentDataPath, "render_diag.flag");
    }

    private static bool FlagExists(out string hitPath)
    {
        hitPath = "";
        try
        {
            string extFlag = FlagPath();
            if (!string.IsNullOrEmpty(extFlag) && File.Exists(extFlag)) { hitPath = extFlag; return true; }
        }
        catch { }
        try
        {
            string p1 = Path.Combine(Application.persistentDataPath, "render_diag.flag");
            if (File.Exists(p1)) { hitPath = p1; return true; }
        }
        catch { }
        return false;
    }

    private static string ChooseOutputDir()
    {
        string ext = ExternalFilesDir();
        if (!string.IsNullOrEmpty(ext))
        {
            try
            {
                Directory.CreateDirectory(ext);
                string test = Path.Combine(ext, ".rdiag_write_test");
                File.WriteAllText(test, "ok");
                File.Delete(test);
                return ext;
            }
            catch (Exception e) { Debug.LogWarning("[RenderDiag] ext dir not writable, fallback: " + e.Message); }
        }
        return Application.persistentDataPath;
    }

    private static void StartDiagObject()
    {
        GameObject go = new GameObject("__RenderPipelineDiagProbe");
        DontDestroyOnLoad(go);
        go.AddComponent<RenderPipelineDiagProbe>();
    }

    private sealed class RenderDiagFlagWatcher : MonoBehaviour
    {
        private float _elapsed;
        private void Update()
        {
            _elapsed += Time.unscaledDeltaTime;
            string hit = "";
            if (HasCliFlag() || FlagExists(out hit))
            {
                try { if (!string.IsNullOrEmpty(hit)) File.Delete(hit); } catch { }
                StartDiagObject();
                Destroy(gameObject);
            }
            else if (_elapsed > 30f)
            {
                Destroy(gameObject);
            }
        }
    }

    // ---------- 反射辅助：稳健定位 URP ColorGradingLutPass 与其材质 ----------

    private static object FindObjectByTypeName(object root, string typeName, int maxDepth)
    {
        if (root == null) return null;
        Type rt = root.GetType();
        if (rt.Name == typeName) return root;
        if (maxDepth <= 0) return null;
        var stack = new Stack<KeyValuePair<object, int>>();
        var visited = new HashSet<int>();
        stack.Push(new KeyValuePair<object, int>(root, 0));
        visited.Add(root.GetHashCode());
        while (stack.Count > 0)
        {
            var kv = stack.Pop();
            object cur = kv.Key;
            int d = kv.Value;
            if (cur == null || d >= maxDepth) continue;
            Type t = cur.GetType();
            if (t.IsPrimitive || t == typeof(string) || cur is UnityEngine.Object) continue;
            FieldInfo[] fields = t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            for (int i = 0; i < fields.Length; i++)
            {
                object v;
                try { v = fields[i].GetValue(cur); } catch { continue; }
                if (v == null) continue;
                if (v.GetType().Name == typeName) return v;
                if (!fields[i].FieldType.IsValueType && !(v is UnityEngine.Object) && !visited.Contains(v.GetHashCode()))
                {
                    visited.Add(v.GetHashCode());
                    stack.Push(new KeyValuePair<object, int>(v, d + 1));
                }
            }
        }
        return null;
    }

    private static object GetLutPassObj()
    {
        ScriptableRenderer sr = ActiveFeatureRenderer;
        if (sr == null)
        {
            UniversalRenderPipelineAsset ua = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (ua != null) sr = ua.scriptableRenderer;
        }
        return FindObjectByTypeName(sr, "ColorGradingLutPass", 4);
    }

    public static Material GetLutBuilderMaterial(bool hdr)
    {
        object lp = GetLutPassObj();
        if (lp == null) return null;
        string want = hdr ? "hdr" : "ldr";
        FieldInfo[] fs = lp.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        for (int i = 0; i < fs.Length; i++)
        {
            if (!typeof(Material).IsAssignableFrom(fs[i].FieldType)) continue;
            string n = fs[i].Name.ToLowerInvariant();
            if (n.Contains(want) && n.Contains("lut"))
            {
                try { return (Material)fs[i].GetValue(lp); } catch { }
            }
        }
        return null;
    }

    private static string HdrLutFormatInfo()
    {
        object lp = GetLutPassObj();
        if (lp == null) return "lpNull";
        FieldInfo[] fs = lp.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var sb = new StringBuilder();
        for (int i = 0; i < fs.Length; i++)
        {
            string n = fs[i].Name.ToLowerInvariant();
            if (n.Contains("format") && n.Contains("lut"))
            {
                try { sb.Append(fs[i].Name).Append("=").Append(fs[i].GetValue(lp)).Append(" "); } catch { }
            }
        }
        return sb.Length > 0 ? sb.ToString() : "noLutFmtField";
    }

    private static RenderTexture _cachedLutRt;

    public static RenderTexture FindInternalLutRt(bool forceRefresh)
    {
        if (!forceRefresh && _cachedLutRt != null && _cachedLutRt.IsCreated()) return _cachedLutRt;
        RenderTexture[] all = Resources.FindObjectsOfTypeAll<RenderTexture>();
        RenderTexture best = null;
        for (int i = 0; i < all.Length; i++)
        {
            RenderTexture rt = all[i];
            if (rt == null || !rt.IsCreated()) continue;
            bool nameMatch = rt.name == "_InternalGradingLut" || rt.name.Contains("InternalGradingLut");
            bool sizeMatch = rt.height >= 16 && rt.height <= 64 && rt.width == rt.height * rt.height;
            if (nameMatch || sizeMatch)
            {
                if (best == null || nameMatch) best = rt;
                if (nameMatch) { best = rt; break; }
            }
        }
        if (best != null) _cachedLutRt = best;
        return best;
    }

    // ---------- CPU 精确 LUT 生成（模式 2 独立对照） ----------

    private static float LogCToLinear1(float x)
    {
        return (Mathf.Pow(10f, (x - 0.385537f) / 0.2471896f) - 0.052272f) / 5.555556f;
    }

    private static float NeutralCurve1(float x, float a, float b, float c, float d, float e, float f)
    {
        return ((x * (a * x + c * b) + d * e) / (x * (a * x + b) + d * f)) - e / f;
    }

    private static Vector3 NeutralTonemapV(Vector3 x)
    {
        const float a = 0.2f, b = 0.29f, c = 0.24f, d = 0.272f, e = 0.02f, f = 0.3f, whiteLevel = 5.3f, whiteClip = 1f;
        x = new Vector3(Mathf.Max(0f, x.x), Mathf.Max(0f, x.y), Mathf.Max(0f, x.z));
        x.x = Mathf.Min(x.x, 435.18712f); x.y = Mathf.Min(x.y, 435.18712f); x.z = Mathf.Min(x.z, 435.18712f);
        float ws = 1f / NeutralCurve1(whiteLevel, a, b, c, d, e, f);
        x = new Vector3(NeutralCurve1(x.x * ws, a, b, c, d, e, f), NeutralCurve1(x.y * ws, a, b, c, d, e, f), NeutralCurve1(x.z * ws, a, b, c, d, e, f)) * (ws / whiteClip);
        return x;
    }

    private static Texture2D _cpuLutHdr, _cpuLutLdr;

    public static Texture2D GetOrBuildCpuLut(bool hdr)
    {
        if (hdr && _cpuLutHdr != null) return _cpuLutHdr;
        if (!hdr && _cpuLutLdr != null) return _cpuLutLdr;

        const int H = 32;
        const int W = H * H;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, true);
        tex.name = hdr ? "CpuLutHdr" : "CpuLutLdr";
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        var cols = new Color32[W * H];
        for (int py = 0; py < H; py++)
        {
            float g0 = py / (float)(H - 1);
            for (int px = 0; px < W; px++)
            {
                int slice = px / H;
                float r0 = (px % H) / (float)(H - 1);
                float b0 = slice / (float)(H - 1);
                Vector3 outLin;
                if (hdr)
                {
                    float rl = LogCToLinear1(r0);
                    float gl = LogCToLinear1(g0);
                    float bl = LogCToLinear1(b0);
                    outLin = NeutralTonemapV(new Vector3(rl, gl, bl));
                }
                else
                {
                    outLin = new Vector3(r0, g0, b0);
                }
                byte rr = (byte)Mathf.Clamp(Mathf.RoundToInt(outLin.x * 255f), 0, 255);
                byte gg = (byte)Mathf.Clamp(Mathf.RoundToInt(outLin.y * 255f), 0, 255);
                byte bb = (byte)Mathf.Clamp(Mathf.RoundToInt(outLin.z * 255f), 0, 255);
                cols[py * W + px] = new Color32(rr, gg, bb, 255);
            }
        }
        tex.SetPixels32(cols);
        tex.Apply(false, false);
        if (hdr) _cpuLutHdr = tex; else _cpuLutLdr = tex;
        return tex;
    }

    private static void RegisterFeatureOnAllPipes(out string report)
    {
        if (_sharedFeature == null)
        {
            _sharedFeature = ScriptableObject.CreateInstance<LutFixRendererFeature>();
            _sharedFeature.name = "RenderDiag_LutFixFeature";
            _sharedFeature.SetActive(true);
            _sharedFeature.Create();
        }
        var sb = new StringBuilder();
        var pipes = new List<UniversalRenderPipelineAsset>();
        try
        {
            UniversalRenderPipelineAsset[] resPipes = Resources.LoadAll<UniversalRenderPipelineAsset>("");
            for (int i = 0; i < resPipes.Length; i++) if (resPipes[i] != null) pipes.Add(resPipes[i]);
        }
        catch { }
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset cur) pipes.Add(cur);
        if (QualitySettings.renderPipeline is UniversalRenderPipelineAsset qp) pipes.Add(qp);

        FieldInfo rfField = typeof(ScriptableRenderer).GetField("m_RendererFeatures", BindingFlags.Instance | BindingFlags.NonPublic);
        var seen = new HashSet<int>();
        for (int i = 0; i < pipes.Count; i++)
        {
            UniversalRenderPipelineAsset p = pipes[i];
            if (p == null || seen.Contains(p.GetInstanceID())) continue;
            seen.Add(p.GetInstanceID());
            try
            {
                ScriptableRenderer sr = p.scriptableRenderer;
                var list = rfField.GetValue(sr) as IList;
                if (list != null && !list.Contains(_sharedFeature)) list.Add(_sharedFeature);
                sb.Append(p.name).Append("(srNull=").Append(sr == null ? "1" : "0").Append(",featCount=")
                  .Append(list != null ? list.Count : -1).Append(") ");
            }
            catch (Exception e) { sb.Append(p.name).Append("(ERR:").Append(e.Message).Append(") "); }
        }
        report = sb.ToString();
    }

    // ---------- 屏幕与 LUT 读取统计 ----------

    private struct Stats
    {
        public float meanR, meanG, meanB, stdL, whiteFrac, lumaMean;
    }

    private static Stats MeasureScreen(out string saveErr, string dir, string saveName)
    {
        saveErr = "";
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        tex.Apply();
        Color32[] px = tex.GetPixels32();
        int w = Screen.width, h = Screen.height;
        double sr = 0, sg = 0, sb = 0, sl = 0, sl2 = 0;
        int n = 0, white = 0;
        for (int y = (int)(h * 0.20f); y < (int)(h * 0.62f); y += 2)
        {
            for (int x = (int)(w * 0.24f); x < (int)(w * 0.76f); x += 2)
            {
                Color32 c = px[y * w + x];
                double l = 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
                sr += c.r; sg += c.g; sb += c.b; sl += l; sl2 += l * l;
                if (c.r > 247 && c.g > 247 && c.b > 247) white++;
                n++;
            }
        }
        double mean = sl / Math.Max(1, n);
        var st = new Stats
        {
            meanR = (float)(sr / Math.Max(1, n)),
            meanG = (float)(sg / Math.Max(1, n)),
            meanB = (float)(sb / Math.Max(1, n)),
            lumaMean = (float)mean,
            stdL = (float)Math.Sqrt(Math.Max(0.0, sl2 / Math.Max(1, n) - mean * mean)),
            whiteFrac = (float)white / Math.Max(1, n)
        };
        try
        {
            string p = Path.Combine(dir, saveName);
            File.WriteAllBytes(p, tex.EncodeToPNG());
            saveErr = "saved:" + new FileInfo(p).Length;
        }
        catch (Exception e) { saveErr = "saveErr:" + e.Message; }
        Destroy(tex);
        return st;
    }

    private static string DumpLutStrip(string label, string outDir)
    {
        RenderTexture rt = FindInternalLutRt(true);
        if (rt == null) return "LUT null not found";
        RenderTexture prev = RenderTexture.active;
        Texture2D t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, true);
        string info;
        try
        {
            RenderTexture.active = rt;
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            t.Apply();
            Color32[] px = t.GetPixels32();
            int w = rt.width, h = rt.height;
            double sr = 0, sg = 0, sb = 0, stepSum = 0; int ns = 0, white = 0, black = 0, n = 0;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color32 c = px[y * w + x];
                    sr += c.r; sg += c.g; sb += c.b; n++;
                    if (c.r > 250 && c.g > 250 && c.b > 250) white++;
                    if (c.r < 5 && c.g < 5 && c.b < 5) black++;
                    if (x + 1 < w && (x % 32) != 31)
                    {
                        Color32 d = px[y * w + x + 1];
                        stepSum += (Math.Abs(c.r - d.r) + Math.Abs(c.g - d.g) + Math.Abs(c.b - d.b)) / 3.0;
                        ns++;
                    }
                }
            }
            Color32 c00 = px[16 * w + 0];
            Color32 cR31 = px[0 * w + 31];
            Color32 cRend = px[16 * w + 1023];
            Color32 cMid = px[16 * w + 512];
            // 可视图：每像素原样（LDR 已是线性图，放大后方便目检条带连续性）
            var vis = new Texture2D(w, 128, TextureFormat.RGB24, false);
            for (int yy = 0; yy < 128; yy++)
            {
                for (int xx = 0; xx < w; xx++)
                {
                    Color32 c = px[(yy * h / 128) * w + xx];
                    vis.SetPixel(xx, yy, new Color(c.r / 255f, c.g / 255f, c.b / 255f, 1f));
                }
            }
            vis.Apply();
            File.WriteAllBytes(Path.Combine(outDir, "lutvis-" + label + ".png"), vis.EncodeToPNG());
            Destroy(vis);
            info = string.Format(CultureInfo.InvariantCulture,
                "LUT[{0}] size={1}x{2} fmt={3} meanRGB=({4:0.0},{5:0.0},{6:0.0}) whiteFrac={7:0.000} blackFrac={8:0.000} meanHorizStep={9:0.00} corners=({10},{11},{12}),({13},{14},{15}),({16},{17},{18}),mid=({19},{20},{21})",
                label, w, h, rt.graphicsFormat,
                sr / Math.Max(1, n), sg / Math.Max(1, n), sb / Math.Max(1, n),
                white / (double)Math.Max(1, n), black / (double)Math.Max(1, n), stepSum / Math.Max(1, ns),
                c00.r, c00.g, c00.b, cR31.r, cR31.g, cR31.b, cRend.r, cRend.g, cRend.b, cMid.r, cMid.g, cMid.b);
        }
        catch (Exception e) { info = "LUT read err " + label + ": " + e.Message; }
        finally
        {
            RenderTexture.active = prev;
            Destroy(t);
        }
        return info;
    }

    private static string CamInfo()
    {
        Camera c = Camera.main;
        if (c == null)
        {
            Camera[] cams = FindObjectsOfType<Camera>();
            for (int i = 0; i < cams.Length; i++) if (cams[i].name == "ChaseCamera") { c = cams[i]; break; }
        }
        UniversalRenderPipelineAsset p = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        string pipeName = p != null ? p.name : "null";
        string post = "na";
        if (c != null)
        {
            var uacd = c.GetComponent<UniversalAdditionalCameraData>();
            post = (uacd != null && uacd.renderPostProcessing).ToString();
        }
        return "cam=" + (c != null ? c.name : "null") + " post=" + post + " srpAsset=" + pipeName +
               " cg=" + (p != null ? p.colorGradingMode.ToString() : "na") + " ts=" + Time.timeScale.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string EnvAndStackInfo()
    {
        var sb = new StringBuilder();
        sb.Append("shaderLvl=").Append(SystemInfo.graphicsShaderLevel)
          .Append(" compute=").Append(SystemInfo.supportsComputeShaders)
          .Append(" fmtInfo=[").Append(HdrLutFormatInfo()).Append("]");
        string[] shNames = { "Hidden/Universal Render Pipeline/LutBuilderLdr", "Hidden/Universal Render Pipeline/LutBuilderHdr", "Hidden/Universal Render Pipeline/UberPost" };
        for (int i = 0; i < shNames.Length; i++)
        {
            Shader s = Shader.Find(shNames[i]);
            sb.Append(" sh[").Append((s != null ? (s.isSupported ? "ok" : "UNSUPPORTED") : "NULL") + ":" + shNames[i].Substring(shNames[i].LastIndexOf('/') + 1) + "]");
        }


        Volume[] allV = FindObjectsOfType<Volume>(true);
        sb.Append(" allVols(true)=").Append(allV.Length).Append(":");
        for (int i = 0; i < allV.Length; i++)
        {
            Volume v = allV[i];
            if (v == null) continue;
            sb.Append("[").Append(v.name)
              .Append(" self=").Append(v.gameObject.activeSelf ? 1 : 0)
              .Append(" hier=").Append(v.gameObject.activeInHierarchy ? 1 : 0)
              .Append(" en=").Append(v.enabled ? 1 : 0)
              .Append(" w=").Append(v.weight.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(" prio=").Append(v.priority.ToString("0", CultureInfo.InvariantCulture))
              .Append(" prof=").Append(v.sharedProfile != null ? v.sharedProfile.name : "null")
              .Append(" scene=").Append(v.gameObject.scene.name)
              .Append("]");
        }

        var stack = VolumeManager.instance.stack;
        if (stack != null)
        {
            var tone = stack.GetComponent<Tonemapping>();
            var bloom = stack.GetComponent<Bloom>();
            var ca = stack.GetComponent<ColorAdjustments>();
            sb.Append(" | stack Tone=").Append(tone.mode.value)
              .Append("(ov=").Append(tone.mode.overrideState ? 1 : 0).Append(")")
              .Append(" BloomInt=").Append(bloom.intensity.value.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(" CAExp=").Append(ca.postExposure.value.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(" CASat=").Append(ca.saturation.value.ToString("0.#", CultureInfo.InvariantCulture))
              .Append(" CACon=").Append(ca.contrast.value.ToString("0.#", CultureInfo.InvariantCulture));
        }
        Material lh = GetLutBuilderMaterial(true);
        Material ll = GetLutBuilderMaterial(false);
        sb.Append(" | lutHdrMat=").Append(lh != null ? lh.name + " kw=[" + string.Join(",", lh.shaderKeywords) + "]" : "null");
        sb.Append(" lutLdrMatKw=").Append(ll != null ? string.Join(",", ll.shaderKeywords) : "null");
        return sb.ToString();
    }

    private IEnumerator WaitFramesAfterRealtime(int minFrames, float minSeconds, float maxSeconds)
    {
        int f0 = Time.frameCount;
        float t0 = Time.realtimeSinceStartup;
        while (true)
        {
            yield return null;
            int df = Time.frameCount - f0;
            float dt = Time.realtimeSinceStartup - t0;
            if ((df >= minFrames && dt >= minSeconds) || dt >= maxSeconds) break;
        }
        yield return new WaitForEndOfFrame();
    }

    private IEnumerator CaptureStep(string name, string outDir, List<string> steps, string extra)
    {
        yield return WaitFramesAfterRealtime(4, 3.5f, 18f);
        string pngInfo;
        Stats s = MeasureScreen(out pngInfo, outDir, name + ".png");
        string lutInfo = DumpLutStrip(name, outDir);
        steps.Add("LUT-" + lutInfo);
        string line = string.Format(CultureInfo.InvariantCulture,
            "[RenderDiag] {0} meanRGB=({1:0.0},{2:0.0},{3:0.0}) luma={4:0.0} std={5:0.0} whiteFrac={6:0.000} draws={7} mode={8} {9} {10} {11} {12}",
            name, s.meanR, s.meanG, s.meanB, s.lumaMean, s.stdL, s.whiteFrac,
            CleanLutDrawCount, CleanLutMode, CamInfo(), pngInfo, LastRewriteDetail, extra);
        steps.Add(line);
        Debug.Log(line);
        Debug.Log("[RenderDiag] " + lutInfo);
        yield return new WaitForSecondsRealtime(0.5f);
    }

    private IEnumerator RunDiag()
    {
        yield return new WaitForSecondsRealtime(3f);
        string outDir = ChooseOutputDir();
        Debug.Log("[RenderDiag] probe active (v4 clean LUT rewrite), outDir=" + outDir + " screen=" + Screen.width + "x" + Screen.height);

        GameMenuController gm = GameMenuController.Instance;
        CityModeDirector oldCity = CityModeDirector.Instance;
        if (gm != null && gm.MainVisible)
        {
            Debug.Log("[RenderDiag] entering city via gm.StartCity()");
            gm.StartCity();
            float wt = 0f;
            bool entered = false;
            while (wt < 120f)
            {
                yield return new WaitForSecondsRealtime(2f);
                wt += 2f;
                CityModeDirector cur = CityModeDirector.Instance;
                if (cur != null && cur.Active && (oldCity == null || cur != oldCity) && gm != null && !gm.MainVisible)
                {
                    entered = true;
                    break;
                }
            }
            Debug.Log("[RenderDiag] city entered=" + entered + " waited=" + wt.ToString("0.0", CultureInfo.InvariantCulture));
        }
        yield return new WaitForSecondsRealtime(8f);

        CityModeDirector city = CityModeDirector.Instance;
        if (city != null && city.Mainline != null)
        {
            if (city.Interaction != null && city.Interaction.ShopOpen) city.Interaction.CancelShop();
            if (city.Mainline.Session != null && city.Mainline.Session.ChoiceModalOpen) city.Mainline.ChooseActiveOption(0);
            city.Mainline.SetSuppressForTest(true, false);
        }

        string regReport;
        RegisterFeatureOnAllPipes(out regReport);
        Debug.Log("[RenderDiag] feature registered: " + regReport);

        UniversalRenderPipelineAsset origPipe = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
        if (origPipe == null) origPipe = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        ColorGradingMode origGrading = origPipe != null ? origPipe.colorGradingMode : ColorGradingMode.HighDynamicRange;
        UniversalRenderPipelineAsset cinemaPipe = Resources.Load<UniversalRenderPipelineAsset>("Quality/URP_Cinema");

        string envInfo = EnvAndStackInfo();
        Debug.Log("[RenderDiag] env " + envInfo);

        var steps = new List<string> { "ENV " + envInfo };

        // Q0: 原样基线（模式0 关闭重画，HDR）
        CleanLutMode = 0;
        if (origPipe != null) { QualitySettings.renderPipeline = origPipe; origPipe.colorGradingMode = origGrading; }
        yield return CaptureStep("Q0-off-hdr", outDir, steps, "");

        // Q1: URP 自己的 LUT 材质 + 非反馈绑定（_BlitTexture=whiteTexture）重画进同一 _InternalGradingLut
        CleanLutMode = 1;
        yield return CaptureStep("Q1-urpLutMat-nofeedback", outDir, steps, "");

        // Q2: CPU 精确 LUT（LogC->NeutralTonemap 或 LDR 恒等）以独立 Texture2D 灌入
        CleanLutMode = 2;
        yield return CaptureStep("Q2-cpuLut-nofeedback", outDir, steps, "");

        // Q3: 再次关闭重画恢复 URP 原路径（A-B-A-B 因果复原控制）
        CleanLutMode = 0;
        yield return CaptureStep("Q3-off-restored", outDir, steps, "");

        // Q4: 模式1 切到 Cinema 管线资产验证跨管线有效性
        CleanLutMode = 1;
        if (cinemaPipe != null) QualitySettings.renderPipeline = cinemaPipe;
        if (QualitySettings.renderPipeline is UniversalRenderPipelineAsset pNow && origGrading == ColorGradingMode.HighDynamicRange)
            pNow.colorGradingMode = ColorGradingMode.HighDynamicRange;
        yield return CaptureStep("Q4-urpLutMat-cinemaPipe", outDir, steps, "");

        // Q5: 恢复初始管线 + 模式1 干净 LUT 终态验证
        if (origPipe != null) { QualitySettings.renderPipeline = origPipe; origPipe.colorGradingMode = origGrading; }
        CleanLutMode = 1;
        yield return CaptureStep("Q5-urpLutMat-final", outDir, steps, "");

        CleanLutMode = 0;

        try
        {
            File.WriteAllLines(Path.Combine(outDir, "render-diag-p6-summary.txt"), steps.ToArray(), new UTF8Encoding(false));
        }
        catch { }
        Debug.Log("[RenderDiag] ALL DONE steps=6 outDir=" + outDir);
        yield return new WaitForSecondsRealtime(4f);
        Application.Quit(0);
    }

    private void Start()
    {
        StartCoroutine(RunDiag());
    }
}
