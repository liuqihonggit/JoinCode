namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 子代理执行许可契约 — 统一 spawn 与执行阶段的并发准入，底层复用 <c>PermitPool</c>（ADR 0048）。
/// </summary>
public interface ISubAgentSpawnPermit : ISubAgentConcurrencyUpdater {
    /// <summary>当前并发许可上限。</summary>
    int Capacity { get; }

    /// <summary>异步取得一个执行许可；Dispose 返回值即归还许可。</summary>
    ValueTask<IDisposable> AcquireAsync(CancellationToken cancellationToken = default);
}