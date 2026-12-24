using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// GPU Instancing 平台策略（2026-12-23 Android GLES3 白屏根因修复）。
///
/// 根因：GLES3 最低规范 GL_MAX_VERTEX_UNIFORM_VECTORS = 256。URP/Lit 开启 INSTANCING_ON 后，
/// 在 GLES3 交叉编译 GLSL 中，实例矩阵数组（ObjectToWorld 4 + WorldToObject 4 = 8 vec4/实例）
/// 与球谐数组（SHAr..SHC 共 7 vec4/实例）按动态索引寻址，合计约 15 vec4/实例；
/// 实例数组尺寸取到 16 即为 240 vec4，再加 MainLightWorldToShadow[20]、unity_MatrixVP 等固定约 27 vec4
/// 即达 267 &gt; 256，驱动报 "Vertex shader active uniforms exceed GL_MAX_VERTEX_UNIFORM_VECTORS (256)"，
/// 顶点着色器链接失败，所有使用该变体的城市 URP/Lit 网格 3D 纯白。
///
/// 策略：
/// - OpenGL / OpenGL ES 后端：关闭 GPU Instancing（材质 enableInstancing=false，DrawingSettings 同步关闭），
///   交由项目已开启的 SRP Batcher（m_UseSRPBatcher=1）负责非实例化合批，观感/材质属性不变；
/// - Direct3D / Vulkan 等其他后端：保持 W3 原有的 GPU Instancing 行为，不损失 Windows 端 dc 优化收益；
/// - 取证 A/B 可用命令行参数强制覆盖：-m0-instancing-on / -m0-instancing-off。
/// </summary>
public static class GpuInstancingPolicy
{
    public const string LogTag = "[GpuInstancingPolicy]";

    public static bool Enabled
    {
        get
        {
            string[] args = Environment.GetCommandLineArgs();
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.IsNullOrEmpty(a)) continue;
                    if (string.Equals(a, "-m0-instancing-on", StringComparison.OrdinalIgnoreCase)) return true;
                    if (string.Equals(a, "-m0-instancing-off", StringComparison.OrdinalIgnoreCase)) return false;
                }
            }

            GraphicsDeviceType api = SystemInfo.graphicsDeviceType;
            return !(api == GraphicsDeviceType.OpenGLES3 ||
                     api == GraphicsDeviceType.OpenGLES2 ||
                     api == GraphicsDeviceType.OpenGLCore);
        }
    }

    public static bool IsForceOnArg()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "-m0-instancing-on", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>把所有已加载材质（含缓存/克隆材质，不仅限于当前 Renderer 引用的）实例化开关强制对齐策略。</summary>
    public static int ForceDisableLoadedMaterials()
    {
        Material[] mats = Resources.FindObjectsOfTypeAll<Material>();
        int changed = 0;
        for (int i = 0; i < mats.Length; i++)
        {
            Material m = mats[i];
            if (m != null && m.enableInstancing)
            {
                m.enableInstancing = false;
                changed++;
            }
        }
        return changed;
    }
}
