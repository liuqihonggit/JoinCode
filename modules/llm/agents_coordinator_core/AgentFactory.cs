namespace Core.Agents.Coordinator;

/// <summary>
/// Agent 工厂 — 对齐 TS 原版 createSubagentContext: fork AgentBase + 过滤工具
/// 所有子代理都是 AgentBase 实例，通过 SubAgentOptions.Tools 过滤工具集
/// variant 只影响系统提示词，不影响管道
/// </summary>
public sealed class AgentFactory : IAgentFactory {
    /// <summary>
    /// 创建 AgentBase 实例 — 主代理和子代理走同一个类、同一条管道
    /// 工具集通过 SubAgentOptions.Tools 过滤
    /// </summary>
    public IAgent Create(
        AgentCreateContext context,
        SubAgentOptions? options,
        IQueryEngine queryEngine,
        ILogger? logger,
        IClockService? clock = null,
        IChatContextManager? contextManager = null) {
        return new AgentBase(context, options: options, queryEngine: queryEngine, logger: logger, clock: clock, contextManager: contextManager);
    }
}
