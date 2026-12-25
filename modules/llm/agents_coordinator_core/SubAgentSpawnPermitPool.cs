namespace Core.Agents.Coordinator;

/// <summary>
/// 子代理执行许可池 — <see cref="PermitPool"/> 的 DI 单例包装，供 AgentCoordinator 与 AgentServiceImpl
/// 共享同一并发上限（spawn 与 execute 两阶段上限取小值，ADR 0048）；容量热重载由 <see cref="ISubAgentConcurrencyUpdater"/> 驱动。
/// </summary>
public sealed class SubAgentSpawnPermitPool : ServiceEntity, ISubAgentSpawnPermit {
    private readonly PermitPool _pool;

    /// <summary>按并发选项初始化许可池。</summary>
    public SubAgentSpawnPermitPool(SubAgentConcurrencyOptions options) {
        ArgumentNullException.ThrowIfNull(options);
        _pool = new PermitPool(EffectiveCapacity(options));
    }

    /// <inheritdoc />
    public int Capacity => _pool.Capacity;

    /// <inheritdoc />
    public ValueTask<IDisposable> AcquireAsync(CancellationToken cancellationToken = default) =>
        _pool.AcquireAsync(cancellationToken);

    /// <inheritdoc />
    public void UpdateConcurrencyOptions(SubAgentConcurrencyOptions options) {
        ArgumentNullException.ThrowIfNull(options);
        _pool.Resize(EffectiveCapacity(options));
    }

    private static int EffectiveCapacity(SubAgentConcurrencyOptions options) =>
        Math.Max(1, Math.Min(options.MaxConcurrentSpawns, options.MaxConcurrentExecutions));

    /// <inheritdoc />
    public override void Dispose() {
        _pool.Dispose();
        base.Dispose();
    }
}