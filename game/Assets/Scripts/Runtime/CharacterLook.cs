using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SZDQ.Characters
{
    /// <summary>
    /// P6 角色渲染外观：glTFast 导入给的是 Shader Graph（glTF-pbrMetallicRoughness）材质，
    /// 这里统一转成项目已在用的 URP/Lit 共享材质（贴图来自 glTF 的 baseColor 贴图），
    /// 并压到 renderQueue 2990（避开 URP/SSAO 的 DepthNormals 不透明预通道双绘制，与 M0Art 材质同口径）。
    /// 同一源材质只转一次（Dictionary 缓存），9 个行人 prefab 各 1 个材质 + 7 个雨伞材质 = 16 共享材质。
    /// </summary>
    public static class CharacterLook
    {
        private static readonly Dictionary<Material, Material> Cache = new Dictionary<Material, Material>();
        private static Shader _lit;

        public static Material Convert(Material src)
        {
            if (src == null) return null;
            Material cached;
            if (Cache.TryGetValue(src, out cached) && cached != null) return cached;
            if (_lit == null)
            {
                _lit = Shader.Find("Universal Render Pipeline/Lit");
                if (_lit == null) _lit = Shader.Find("Standard");
            }
            if (_lit == null) return src;
            Material m = new Material(_lit);
            m.name = src.name + "_URP";
            Texture tex = src.mainTexture;
            if (tex == null && src.HasProperty("baseColorTexture")) tex = src.GetTexture("baseColorTexture");
            Color col = Color.white;
            if (src.HasProperty("baseColorFactor"))
            {
                Color c = src.GetColor("baseColorFactor");
                if (c.a > 0.01f) col = c;
            }
            if (tex != null)
            {
                m.SetTexture("_BaseMap", tex);
                m.SetTexture("_MainTex", tex);
                m.mainTexture = tex;
            }
            m.SetColor("_BaseColor", col);
            m.SetColor("_Color", col);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Smoothness", 0.16f);
            m.SetFloat("_Cull", 0f); // 双面：头发/睫毛/裙摆等薄片避免单面剔除破洞
            m.enableInstancing = GpuInstancingPolicy.Enabled;
            m.renderQueue = 2990;
            Cache[src] = m;
            return m;
        }

        /// <summary>把 prefab 实例上的 glTFast 材质全部替换成 URP/Lit 共享材质；返回替换后的唯一材质列表。</summary>
        public static List<Material> Apply(GameObject root, bool castShadows)
        {
            List<Material> used = new List<Material>();
            Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < rends.Length; r++)
            {
                Renderer rend = rends[r];
                Material[] src = rend.sharedMaterials;
                if (src != null)
                {
                    for (int i = 0; i < src.Length; i++)
                    {
                        Material m = Convert(src[i]);
                        src[i] = m;
                        if (m != null && !used.Contains(m)) used.Add(m);
                    }
                    rend.sharedMaterials = src;
                }
                if (rend is SkinnedMeshRenderer smr)
                {
                    smr.updateWhenOffscreen = true;
                    smr.quality = SkinQuality.Bone4;
                }
                rend.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                rend.receiveShadows = true;
            }
            return used;
        }

        public static void ClearCache() { Cache.Clear(); }
    }
}