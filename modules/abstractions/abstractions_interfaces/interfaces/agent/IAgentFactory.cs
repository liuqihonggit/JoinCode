namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// Agent 工厂接口 — 创建 Agent 实例的抽象工厂
/// </summary>
public interface IAgentFactory {
    /// <summary>
    /// 创建 Agent 实例
    /// </summary>
    IAgent Create(
        AgentCreateContext context,
        SubAgentOptions? options,
        IQueryEngine queryEngine,
        ILogger? logger,
        IClockService? clock = null,
        IChatContextManager? contextManager = null);
}
