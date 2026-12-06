namespace Core.Utils;

/// <summary>
/// Actor 运行时组件 — 输入/输出通道、背压、幂等门、等待图、重试引擎与在飞跟踪的单一持有者。
/// <para>从 ActorBase 平铺字段中提纯：这些组件共同构成 Actor 的运行时管道，生命周期一致、构造期一次装配。</para>
/// </summary>
/// <typeparam name="TCommand">命令类型。</typeparam>
/// <typeparam name="TOut">输出消息类型。</typeparam>
internal sealed class ActorRuntime<TCommand, TOut> {
    /// <summary>输入通道。</summary>
    public required Channel<MessageEnvelope<TCommand>> InputChannel { get; init; }

    /// <summary>输出通道。</summary>
    public required Channel<TOut> OutputChannel { get; init; }

    /// <summary>背压配置（null = 默认容量）。</summary>
    public required ActorBackpressure? Backpressure { get; init; }

    /// <summary>水位线监控（null = 未配置背压）。</summary>
    public required WatermarkMonitor? WatermarkMonitor { get; init; }

    /// <summary>幂等去重门。</summary>
    public required IdempotencyGate IdempotencyGate { get; init; }

    /// <summary>Ask 等待图追踪器。</summary>
    public required AskWaitGraphTracker WaitGraphTracker { get; init; }

    /// <summary>消息重试引擎。</summary>
    public required MessageRetryEngine<TCommand> RetryEngine { get; init; }

    /// <summary>在飞任务跟踪器。</summary>
    public required FireAndForgetTracker InFlightTracker { get; init; }

    /// <summary>取消令牌源。</summary>
    public required CancellationTokenSource Cts { get; init; }

    /// <summary>Consumer 循环任务（构造末尾赋值）。</summary>
    public Task? ConsumerTask { get; set; }
}