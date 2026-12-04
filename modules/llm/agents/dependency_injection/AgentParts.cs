namespace JoinCode.Agents.DependencyInjection;

/// <summary>
/// Agents 装配的工厂零件（ADR 0182）——装配由 services/agents.yaml 声明，这里只负责「怎么造」。
/// </summary>
public static class AgentParts {
    /// <summary>
    /// <see cref="Lazy{T}"/> 别名 — 首次读取 <c>Value</c> 时才解析工作树管道，
    /// 打断 <c>AgentWorktreeService</c> 与管道中间件之间的构造期循环依赖。
    /// <para>
    /// 必须用委托重载 <c>new Lazy&lt;T&gt;(Func&lt;T&gt;)</c>：值重载会在创建时立即解析，
    /// 而管道中间件（如 <c>WorktreeConfigMiddleware</c>）本身依赖本 Lazy，
    /// 一旦在 AgentWorktreeService 构造期被解析就会无限递归。
    /// </para>
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>延迟解析的工作树管道操作。</returns>
    public static Lazy<IWorktreePipelineOperations> CreateLazyWorktreePipelineOperations(IServiceProvider services) =>
        new(() => services.GetRequiredService<IWorktreePipelineOperations>());
}
