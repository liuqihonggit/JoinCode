namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// Agent 运行时端口 — 宿主/spawn 链注入的外部回调与通道。
/// <para>
/// 从 AgentBase 平铺字段中提纯：这些成员的共同点是「外部注入、Agent 只消费」，
/// 生命周期与 Agent 本身无关；集中一处后 AgentBase 不再被 7 个可选依赖撑爆，
/// 新增宿主能力时只需扩展本类，不动 AgentBase。
/// </para>
/// </summary>
public sealed class AgentRuntimePorts {
    /// <summary>用户输入转发队列 — 子代理运行期间用户追加的输入，每轮 LLM 调用前主动 TryDrain 消费。</summary>
    public JoinCode.Abstractions.Interfaces.IAgentInputForwardQueue? InputForwardQueue { get; set; }

    /// <summary>延迟邮件服务 — 每轮 LLM 调用前消费到期延迟邮件。</summary>
    public JoinCode.Abstractions.Interfaces.IDeferredMailService? DeferredMailService { get; set; }

    /// <summary>输出 channel 管理器 — 主代理/子代理统一输出入口。</summary>
    public JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager? OutputChannelManager { get; set; }

    /// <summary>契约变更通知队列 — 每轮 LLM 调用前消费，收到 ContractChanged 后通知 Worker 已同步主干。</summary>
    public ConcurrentQueue<string> ContractChangeNotifications { get; set; } = new();

    /// <summary>重试感知通知器 — 透传为 QueryOptions.OnRetry，重试退避前触发。</summary>
    public Action<QueryRetryNotification>? RetryNotifier { get; set; }

    /// <summary>步首注入器 — 后台通知等轮内输入写入查询实时历史。</summary>
    public Func<MessageList, CancellationToken, Task>? IterationStartInjector { get; set; }

    /// <summary>是否存在待处理轮内输入 — 透传为 QueryOptions.HasPendingIterationInput，阻止收尾丢掉后台回调。</summary>
    public Func<bool>? HasPendingIterationInput { get; set; }

    /// <summary>循环检测策略 — 主代理路径由 SessionController 从 DI 注入；null = 不启用。</summary>
    public JoinCode.Abstractions.LLM.Execution.ILoopDetectionStrategy? LoopDetectionStrategy { get; set; }
}