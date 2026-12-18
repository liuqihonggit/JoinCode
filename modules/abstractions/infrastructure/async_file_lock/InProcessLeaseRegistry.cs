namespace AsyncFileLock;

/// <summary>
/// 进程内租约登记表 — 用 <see cref="ConcurrentDictionary{TKey,TValue}"/> 原子占位表达"本进程已持有"，
/// 替代原 SemaphoreSlim(1,1) 防重入；等待方按退避轮询占位，无监视器/无信号量。
/// <para>跨进程互斥由 <see cref="CrossProcessLock"/> 的原子文件租约负责，本表只消除同进程内的无效跨进程竞争。</para>
/// <para>
/// 死锁防护：占位额外记录获取方的 async 调用链 ID。若同一条链（外层锁的续体/被调用方）
/// 再次抢同一把锁，立即抛出 <see cref="InvalidOperationException"/> 让业务降级，
/// 不再「等 5s/30s 后超时」——后者只是把自锁伪装成慢调用。
/// </para>
/// </summary>
internal static class InProcessLeaseRegistry {
    private sealed class Claim(HashSet<Guid> flowIds) {
        /// <summary>占锁时调用链上的活动节点；空集合表示调用方不带流上下文（兼容老路径）。</summary>
        public HashSet<Guid> FlowIds { get; } = flowIds;
    }

    private static readonly ConcurrentDictionary<string, Claim> Claims = new(StringComparer.Ordinal);

    /// <summary>非阻塞占位 — 已占用立即返回 false（调用方按业务降级）。</summary>
    public static bool TryClaim(string key) => Claims.TryAdd(key, new Claim([]));

    /// <summary>释放占位 — 幂等。</summary>
    public static void Release(string key) => Claims.TryRemove(key, out _);

    /// <summary>
    /// 阻塞等待占位 — 超时抛 <see cref="TimeoutException"/>；<see cref="TimeSpan.Zero"/> 只尝试一次。
    /// <para>同一 async 链重入时抛 <see cref="InvalidOperationException"/>，不做任何等待。</para>
    /// </summary>
    public static async ValueTask ClaimAsync(
        string key,
        TimeSpan timeout,
        CancellationToken ct,
        HashSet<Guid>? flowIds = null) {
        var chain = flowIds ?? [];
        if (Claims.TryAdd(key, new Claim(chain))) return;

        ThrowIfReentrant(key, chain);

        // 首次占位失败才算真实等待：记录等待时长/超时，看门狗据此判断锁是否卡住（ADR 0225）。
        var wait = Stopwatch.StartNew();
        FileLockWaitMetrics.WaitStarted();
        var timedOut = false;
        try {
            var deadline = timeout == Timeout.InfiniteTimeSpan ? DateTime.MaxValue : DateTime.UtcNow + timeout;
            var pollMs = 10;
            while (true) {
                ct.ThrowIfCancellationRequested();
                ThrowIfReentrant(key, chain);
                if (timeout <= TimeSpan.Zero || DateTime.UtcNow >= deadline) {
                    timedOut = true;
                    throw new TimeoutException($"进程内租约被占用 '{key}'（{timeout.TotalSeconds}s 内未释放）");
                }
                await Task.Delay(pollMs, ct).ConfigureAwait(false);
                pollMs = Math.Min(pollMs * 2, 50);
                if (Claims.TryAdd(key, new Claim(chain))) return;
            }
        } finally {
            FileLockWaitMetrics.WaitEnded(wait.Elapsed, timedOut);
        }
    }

    /// <summary>自锁判定 — 已占位的调用链与当前调用链有交集，说明是同一个外层持锁者派生出来的内层调用。</summary>
    private static void ThrowIfReentrant(string key, HashSet<Guid> chain) {
        if (chain.Count == 0) return;
        if (Claims.TryGetValue(key, out var claim) && claim.FlowIds.Overlaps(chain)) {
            throw new InvalidOperationException(
                $"检测到同一 async 调用链重入获取文件租约 '{key}'：外层已持有该文件锁，" +
                "内层不得再次加锁（请在调用点去掉外层锁，复用 IFileOperationService 自带的原子写入）");
        }
    }
}
