using System;
using System.Collections.Generic;
using SZDQ.Config;
using UnityEngine;
using UnityEngine.Rendering;

namespace SZDQ.World
{
    /// <summary>
    /// 把几何计划实例化成场景物体（运行时侧的唯一实现）。
    ///
    /// 为什么放在 World（运行时程序集）而不是编辑器脚本里：
    ///   编辑器版的 <c>SegmentSceneBuilder</c> 与这里的实例化逻辑本来是同一件事，
    ///   两份实现迟早会漂移。现在统一由这里产出物体，
    ///   编辑器版只负责「落场景资产 + 导出逐物体清单」这些编辑器专属的事。
    ///
    /// 材质：运行时拿不到 AssetDatabase，所以由调用方注入一个「组名 → 材质」的解析器；
    /// 不注入就用默认材质（几何照样对）。
    /// </summary>
    public static class RouteSegmentBuilder
    {
        /// <summary>材质组名 → 材质。</summary>
        public delegate Material MaterialResolver(string group);

        /// <summary>
        /// 实例化几何计划（含反射探针）。
        /// </summary>
        /// <param name="plan">几何计划。</param>
        /// <param name="parent">挂载点（null 则挂到场景根）。</param>
        /// <param name="materialResolver">材质解析器（可选）。</param>
        /// <param name="root">输出：生成的根物体。</param>
        /// <returns>生成的物体数量（网格 + 探针）。</returns>
        public static int Instantiate(RoutePlan plan, Transform parent, MaterialResolver materialResolver, out GameObject root)
        {
            root = null;
            if (plan == null) return 0;

            root = new GameObject("M1_Segment");
            if (parent != null) root.transform.SetParent(parent, false);

            Dictionary<string, Transform> groups = new Dictionary<string, Transform>();
            Dictionary<string, Material> materials = new Dictionary<string, Material>();

            for (int i = 0; i < plan.Objects.Count; i++)
            {
                RouteObject o = plan.Objects[i];

                Transform group;
                if (!groups.TryGetValue(o.Group, out group))
                {
                    GameObject groupGo = new GameObject(o.Group);
                    groupGo.transform.SetParent(root.transform, false);
                    group = groupGo.transform;
                    groups.Add(o.Group, group);
                }

                GameObject go = o.Shape == RouteShape.Cylinder
                    ? GameObject.CreatePrimitive(PrimitiveType.Cylinder)
                    : GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = o.Name;
                StripCollider(go);
                go.transform.SetParent(group, false);
                go.transform.localPosition = new Vector3(o.X, o.Y, o.Z);
                go.transform.localScale = new Vector3(o.SX, o.SY, o.SZ);

                if (materialResolver != null)
                {
                    Material mat;
                    if (!materials.TryGetValue(o.Group, out mat))
                    {
                        mat = materialResolver(o.Group);
                        materials.Add(o.Group, mat);
                    }
                    if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                }
            }

            for (int i = 0; i < plan.Probes.Count; i++)
            {
                RouteProbe p = plan.Probes[i];
                GameObject pgo = new GameObject(p.Name);
                pgo.transform.SetParent(root.transform, false);
                pgo.transform.localPosition = new Vector3(p.X, p.Y, p.Z);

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
                probe.size = new Vector3(p.SX, p.SY, p.SZ);
                probe.center = Vector3.zero;
                probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
                probe.backgroundColor = new Color(0.115f, 0.110f, 0.135f);
                probe.cullingMask = ~0;
            }

            return plan.Objects.Count + plan.Probes.Count;
        }

        private static void StripCollider(GameObject go)
        {
            Collider c = go.GetComponent<Collider>();
            if (c != null) UnityEngine.Object.DestroyImmediate(c);
        }
    }
}
