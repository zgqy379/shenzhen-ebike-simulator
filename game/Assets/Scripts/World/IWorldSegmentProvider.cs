using SZDQ.Config;

namespace SZDQ.World
{
    /// <summary>
    /// 路段提供接口：上层（Game / 关卡流程）用这个接口拿路段，不碰具体实现。
    ///
    /// 有了它，「World 模块负责路段」这件事在总控那边就是一个可替换的服务，
    /// 而不是写死的静态调用；单测也能塞一个假实现。
    /// </summary>
    public interface IWorldSegmentProvider
    {
        /// <summary>
        /// 读一段 JSON 路段描述并生成几何计划。
        /// </summary>
        /// <param name="segmentPath">路段 JSON 路径。</param>
        /// <param name="schemaPath">schema 路径。</param>
        /// <param name="plan">成功时输出几何计划。</param>
        /// <param name="error">失败时输出错误原因。</param>
        /// <returns>成功返回 true；失败返回 false 且不抛异常。</returns>
        bool LoadPlan(string segmentPath, string schemaPath, out RoutePlan plan, out string error);
    }
}
