namespace AsyncFileLock;

/// <summary>
/// 进程级文件租约等待统计 — 无锁计数，只记录真实发生的等待（进程内占位或跨进程租约），不参与锁决策。
/// </summary>
internal static class FileLockWaitMetrics {
    private static int _activeWaiters;
    private static long _totalWaits;
    private static long _timeoutCount;
    private static long _maxWaitTicks;
    private static long _lastWaitUtcTicks;

    /// <summary>进入一次等待（首次占位/租约创建失败后开始轮询）。</summary>
    public static void WaitStarted() {
        Interlocked.Increment(ref _activeWaiters);
        Interlocked.Increment(ref _totalWaits);
        Interlocked.Exchange(ref _lastWaitUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
    }

    /// <summary>结束一次等待；<paramref name="timedOut"/> 表示以超时结束。</summary>
    /// <param name="elapsed">本次等待时长。</param>
    /// <param name="timedOut">是否超时。</param>
    public static void WaitEnded(TimeSpan elapsed, bool timedOut) {
        Interlocked.Decrement(ref _activeWaiters);
        if (timedOut)
            Interlocked.Increment(ref _timeoutCount);
        UpdateMaxWait(elapsed.Ticks);
    }

    /// <summary>读取当前统计快照。</summary>
    public static LockWaitEvidence Snapshot() {
        var lastTicks = Interlocked.Read(ref _lastWaitUtcTicks);
        return new LockWaitEvidence(
            Volatile.Read(ref _activeWaiters),
            Interlocked.Read(ref _totalWaits),
            Interlocked.Read(ref _timeoutCount),
            TimeSpan.FromTicks(Interlocked.Read(ref _maxWaitTicks)),
            lastTicks > 0 ? new DateTimeOffset(lastTicks, TimeSpan.Zero) : null);
    }

    private static void UpdateMaxWait(long ticks) {
        long current;
        while (ticks > (current = Interlocked.Read(ref _maxWaitTicks))) {
            if (Interlocked.CompareExchange(ref _maxWaitTicks, ticks, current) == current)
                return;
        }
    }
}

/// <summary>
/// 文件租约锁等待探针 — 把 <see cref="FileLockWaitMetrics"/> 暴露给看门狗（组装清单登记，ADR 0225）。
/// </summary>
public sealed class FileLockWaitProbe : ILockWaitProbe {
    /// <inheritdoc />
    public LockWaitEvidence? TryGetSnapshot() => FileLockWaitMetrics.Snapshot();
}