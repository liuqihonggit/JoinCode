namespace AsyncFileLock;

/// <summary>
/// 跨进程文件租约 — 进程内占位 + 跨进程原子文件租约双重互斥，全仓唯一的公开租约类型。
/// <para>第1层：<see cref="InProcessLeaseRegistry"/> 原子占位 — 同进程并发获取按退避轮询排队。</para>
/// <para>第2层：<see cref="CrossProcessLock"/> 原子文件租约（CreateNew + token + TTL + 心跳）— 跨进程互斥，进程崩溃后 TTL 到期可接管。</para>
/// <para>获取顺序：先进程内占位再跨进程租约；释放顺序相反。</para>
/// <para>当调用方显式传入 <c>fs</c> 且该文件系统不跨进程共享（<see cref="IFileSystem.IsProcessShared"/> 为 false，
/// 内存/虚拟实现）时，只保留第 1 层进程内占位 — 跨进程租约在那里没有意义。</para>
/// <para>
/// 死锁防护在本类型内部完成：每次获取同步压入一个 async 链节点（<see cref="LeaseFlowContext.Enter"/>），
/// 占位时记录节点身份；同一条链再次抢同一路径会被 <see cref="InProcessLeaseRegistry"/> 立即拒绝，
/// 而不是等满超时。守卫放在这里而不是包装层，是为了让所有调用方
/// （文件服务、Agent 发现、邮箱 Actor、KV 租约）都得到同一份保护，没有「谁忘了包一层」的缺口。
/// </para>
/// <para>日志：获取/释放记录 token 与租约文件路径，多进程竞争时间线可审计。</para>
/// <para>类型名保留历史命名（内部已无 Mutex、也无 Mailbox）；重命名需动 7 个调用点与多处文档，
/// 与防死锁收益不相称，故本轮只在此说明，不做机械改名。</para>
/// </summary>
public sealed class NamedMutexMailboxLock : IAsyncDisposable {
    private readonly CrossProcessLock? _lease;
    private readonly string _registryKey;
    private readonly LeaseFlowNode _flow;
    private readonly ILogger? _logger;
    private int _disposed;

    /// <summary>已锁定的文件绝对路径</summary>
    public string FilePath { get; }

    private NamedMutexMailboxLock(
        CrossProcessLock? lease,
        string registryKey,
        string filePath,
        LeaseFlowNode flow,
        ILogger? logger) {
        _lease = lease;
        _registryKey = registryKey;
        FilePath = filePath;
        _flow = flow;
        _logger = logger;
    }

    /// <summary>
    /// 异步获取指定文件路径的锁，超时未获取则抛出 <see cref="TimeoutException"/>；
    /// 同一条 async 调用链重入同一路径抛 <see cref="InvalidOperationException"/>（不等待）。
    /// <para>进程内占位与跨进程租约共享同一个 timeout 预算，不会因为分两阶段而翻倍。</para>
    /// </summary>
    /// <param name="filePath">要锁定的文件路径</param>
    /// <param name="timeout">两阶段合计的获取超时上限</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="fs">可选文件系统（默认 PhysicalFileSystem，经 FileSystemFactory）；租约文件写在同一处</param>
    /// <returns>已获取的文件锁实例</returns>
    public static Task<NamedMutexMailboxLock> AcquireAsync(
        string filePath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        ILogger? logger = null,
        IFileSystem? fs = null) {
        // 必须在调用方 ExecutionContext 上同步压栈；放进 async 方法里压栈不会回传给调用方。
        var flow = LeaseFlowContext.Enter();
        return AcquireCoreAsync(filePath, timeout, cancellationToken, logger, fs, flow);
    }

    private static async Task<NamedMutexMailboxLock> AcquireCoreAsync(
        string filePath,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        ILogger? logger,
        IFileSystem? fs,
        LeaseFlowNode flow) {
        var fullPath = Path.GetFullPath(filePath);
        var lockKey = OperatingSystem.IsWindows() ? fullPath.ToLowerInvariant() : fullPath;
        var watch = System.Diagnostics.Stopwatch.StartNew();

        try {
            await InProcessLeaseRegistry
                .ClaimAsync(lockKey, Remaining(timeout, watch), cancellationToken, flow.ActiveIds())
                .ConfigureAwait(false);
        } catch {
            // 占位没抢到（他人持有或同链重入）：那不是我们的占位，绝不能释放
            flow.Deactivate();
            throw;
        }

        try {
            // 跨进程租约只在跨进程共享的存储上有意义：内存/虚拟文件系统另一个进程看不到这些字节，
            // 在那里写租约文件既无互斥作用，又会因为「内存流不可追加 / 目录不存在」把写入整条拖挂
            // （CI 上真实踩到：注入内存 fs 的路径 /test/xx.txt 在 Linux 上连目录都建不出来）。
            CrossProcessLock? lease = null;
            if (fs is null || fs.IsProcessShared) {
                lease = await CrossProcessLock
                    .AcquireAsync(lockKey, Remaining(timeout, watch), cancellationToken, logger, fs)
                    .ConfigureAwait(false);
                logger?.LogDebug("NamedMutexMailboxLock acquired: {FilePath} token={Token}", fullPath, lease.Token);
            } else {
                logger?.LogDebug("NamedMutexMailboxLock acquired (进程内): {FilePath}", fullPath);
            }

            return new NamedMutexMailboxLock(lease, lockKey, fullPath, flow, logger);
        } catch {
            InProcessLeaseRegistry.Release(lockKey);
            flow.Deactivate();
            throw;
        }
    }

    /// <summary>从统一截止时间里扣除已消耗时间，得到下一阶段还能等待多久。</summary>
    private static TimeSpan Remaining(TimeSpan timeout, System.Diagnostics.Stopwatch watch) {
        if (timeout == Timeout.InfiniteTimeSpan) return Timeout.InfiniteTimeSpan;
        var left = timeout - watch.Elapsed;
        return left <= TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    /// <summary>
    /// 异步释放锁 — 先释放跨进程租约再释放进程内占位
    /// </summary>
    public ValueTask DisposeAsync() {
        Release();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 同步释放锁 — 语义与 <see cref="DisposeAsync"/> 等价，供同步租约/适配层使用。
    /// </summary>
    public void Release() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        _lease?.Dispose();
        InProcessLeaseRegistry.Release(_registryKey);
        // 失效链节点：后续同一条流再取同一路径是「重新获取」，不该被当成重入
        _flow.Deactivate();
        _logger?.LogDebug("NamedMutexMailboxLock released: {FilePath}", FilePath);
    }
}
