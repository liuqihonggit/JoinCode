namespace JoinCode.Abstractions.Interfaces;

/// <summary>子代理卡死信号 — 由 ADR 0106 L2 检测器转发给蜂群等上层，不含检测器实现细节。</summary>
/// <param name="AgentId">触发卡死的子代理。</param>
/// <param name="Kind">卡死类型（无输出/无进展/循环等）。</param>
/// <param name="LastActivityAt">最后一次观测到的活跃时刻。</param>
public sealed record SubAgentStallSignal(AgentId AgentId, string Kind, DateTimeOffset LastActivityAt);

/// <summary>子代理卡死监测契约 — 上层订阅 L2 检测结果，不依赖具体检测器。</summary>
public interface ISubAgentStallMonitor {
    /// <summary>订阅子代理卡死事件，返回取消订阅凭证。</summary>
    IDisposable SubscribeStalled(Action<SubAgentStallSignal> handler);
}