namespace McpToolRegistry;

/// <summary>进程级 MCP 远程客户端重连统计 — 无锁计数，只记录真实发生的重连事件。</summary>
internal static class NetworkReconnectMetrics {
    private static long _attempts;
    private static long _successes;
    private static long _failures;
    private static long _giveUps;
    private static int _active;
    private static long _lastAttemptUtcTicks;

    /// <summary>重连循环开始。</summary>
    public static void LoopStarted() => Interlocked.Increment(ref _active);

    /// <summary>重连循环结束。</summary>
    public static void LoopEnded() => Interlocked.Decrement(ref _active);

    /// <summary>一次重连尝试开始。</summary>
    public static void AttemptStarted() {
        Interlocked.Increment(ref _attempts);
        Interlocked.Exchange(ref _lastAttemptUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
    }

    /// <summary>一次重连尝试成功。</summary>
    public static void Succeeded() => Interlocked.Increment(ref _successes);

    /// <summary>一次重连尝试失败。</summary>
    public static void AttemptFailed() => Interlocked.Increment(ref _failures);

    /// <summary>达到最大尝试次数后放弃。</summary>
    public static void GaveUp() => Interlocked.Increment(ref _giveUps);

    /// <summary>读取当前统计快照。</summary>
    public static NetworkReconnectEvidence Snapshot() {
        var lastTicks = Interlocked.Read(ref _lastAttemptUtcTicks);
        return new NetworkReconnectEvidence(
            Interlocked.Read(ref _attempts),
            Interlocked.Read(ref _successes),
            Interlocked.Read(ref _failures),
            Interlocked.Read(ref _giveUps),
            Volatile.Read(ref _active),
            lastTicks > 0 ? new DateTimeOffset(lastTicks, TimeSpan.Zero) : null);
    }
}

/// <summary>
/// MCP 远程客户端重连探针 — 把 <see cref="NetworkReconnectMetrics"/> 暴露给看门狗（组装清单登记，ADR 0225）。
/// </summary>
public sealed class McpReconnectProbe : INetworkReconnectProbe {
    /// <inheritdoc />
    public NetworkReconnectEvidence? TryGetSnapshot() => NetworkReconnectMetrics.Snapshot();
}