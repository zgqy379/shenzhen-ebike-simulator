using System;
using System.Collections.Generic;
using System.IO;
using SZDQ.Config;

namespace SZDQ.World
{
    /// <summary>
    /// 路段加载入口：把一段 JSON 路段描述读成可实例化的几何计划。
    ///
    /// 与 Config 层的关系：
    ///   校验与解析仍由 <see cref="RouteSpec"/> / <see cref="RoutePlanBuilder"/> 做（纯 C#，可离线测），
    ///   World 这一层只负责「找文件 → 调它 → 把错误翻译成人话」。
    ///
    /// 失败一律返回 false + 错误文本，**不抛异常**：调用方（Game / 关卡流程）决定怎么降级。
    /// </summary>
    public sealed class RouteSegmentLoader : IWorldSegmentProvider
    {
        /// <summary>默认路段（相对 game/ 目录）。</summary>
        public const string DefaultSegmentRelative = "Config/Route/m0_equivalent.segment.json";

        /// <summary>默认 schema（相对 game/ 目录）。</summary>
        public const string DefaultSchemaRelative = "Config/Schema/route-segment.schema.json";

        /// <summary>从磁盘读一段路段描述并生成几何计划。</summary>
        /// <param name="segmentPath">路段 JSON 路径。</param>
        /// <param name="schemaPath">schema 路径。</param>
        /// <param name="plan">成功时输出几何计划。</param>
        /// <param name="error">失败时输出错误原因。</param>
        public bool LoadPlan(string segmentPath, string schemaPath, out RoutePlan plan, out string error)
        {
            plan = null;
            error = null;

            if (string.IsNullOrEmpty(segmentPath) || !File.Exists(segmentPath))
            {
                error = "找不到路段文件：" + segmentPath;
                return false;
            }
            if (string.IsNullOrEmpty(schemaPath) || !File.Exists(schemaPath))
            {
                error = "找不到路段 schema：" + schemaPath;
                return false;
            }

            List<string> errors;
            RouteSpec spec = RouteSpec.Load(segmentPath, schemaPath, out errors);
            if (spec == null)
            {
                error = "路段描述校验失败：" + string.Join("；", errors.ToArray());
                return false;
            }

            plan = RoutePlanBuilder.Build(spec);
            return true;
        }

        /// <summary>按 game 根目录拼默认相对路径再加载。</summary>
        public bool LoadDefaultPlan(string gameRoot, out RoutePlan plan, out string error)
        {
            string segment = Path.Combine(gameRoot, DefaultSegmentRelative.Replace('/', Path.DirectorySeparatorChar));
            string schema = Path.Combine(gameRoot, DefaultSchemaRelative.Replace('/', Path.DirectorySeparatorChar));
            return LoadPlan(segment, schema, out plan, out error);
        }
    }
}
