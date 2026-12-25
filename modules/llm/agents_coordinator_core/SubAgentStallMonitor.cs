namespace Core.Agents.Coordinator.Liveness;

/// <summary>L2 卡死检测结果到抽象契约的适配器 — 供蜂群服务订阅 bee_stalled 告警。</summary>
public sealed class SubAgentStallMonitor : ServiceEntity, ISubAgentStallMonitor {
    private readonly SubAgentLivenessScanner _scanner;

    /// <summary>注入 L2 扫描器。</summary>
    public SubAgentStallMonitor(SubAgentLivenessScanner scanner) {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
    }

    /// <inheritdoc />
    public IDisposable SubscribeStalled(Action<SubAgentStallSignal> handler) {
        ArgumentNullException.ThrowIfNull(handler);
        return _scanner.SubscribeAgentStalled((_, e) =>
            handler(new SubAgentStallSignal(e.AgentId, e.Kind.ToString(), e.LastActivityAt)));
    }
}