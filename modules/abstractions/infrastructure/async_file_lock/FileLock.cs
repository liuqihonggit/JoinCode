namespace AsyncFileLock;

/// <summary>
/// 异步文件锁 — 委托 NamedMutexMailboxLock 实现跨进程互斥。
/// <para>
/// 获取时同步压入一个 async 链节点（<see cref="LeaseFlowContext.Enter"/>）：同一条链内
/// 再次抢同一路径会被 <see cref="InProcessLeaseRegistry"/> 立即拒绝，避免自锁等待到超时。
/// </para>
/// </summary>
internal sealed class FileLock : System.IAsyncDisposable {
    private readonly NamedMutexMailboxLock _inner;
    private readonly LeaseFlowNode _flow;
    private int _disposed;

    /// <summary>已锁定的文件绝对路径</summary>
    public string FilePath { get; }

    private FileLock(NamedMutexMailboxLock inner, LeaseFlowNode flow) {
        _inner = inner;
        _flow = flow;
        FilePath = inner.FilePath;
    }

    /// <summary>
    /// 异步获取指定文件路径的锁，超时未获取则抛出 TimeoutException
    /// </summary>
    /// <param name="filePath">要锁定的文件路径</param>
    /// <param name="timeout">获取锁的超时时间</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="fs">业务文件所在的文件系统（租约文件写在同一处；null 走默认物理文件系统）</param>
    /// <returns>已获取的文件锁实例</returns>
    public static Task<FileLock> AcquireAsync(
        string filePath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        ILogger? logger = null,
        IFileSystem? fs = null) {
        // 必须在调用方 ExecutionContext 上同步压栈；放进 async 方法里压栈不会回传给调用方。
        var flow = LeaseFlowContext.Enter();
        return AcquireCoreAsync(filePath, timeout, cancellationToken, logger, fs, flow);
    }

    private static async Task<FileLock> AcquireCoreAsync(
        string filePath,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        ILogger? logger,
        IFileSystem? fs,
        LeaseFlowNode flow) {
        try {
            var inner = await NamedMutexMailboxLock
                .AcquireAsync(filePath, timeout, cancellationToken, logger, fs, flow.ActiveIds())
                .ConfigureAwait(false);
            return new FileLock(inner, flow);
        } catch {
            flow.Deactivate();
            throw;
        }
    }

    /// <summary>
    /// 异步释放文件锁
    /// </summary>
    public ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return ValueTask.CompletedTask;
        _flow.Deactivate();
        return _inner.DisposeAsync();
    }

    /// <summary>
    /// 同步释放文件锁，语义与 DisposeAsync 等价
    /// </summary>
    internal ValueTask Release() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return ValueTask.CompletedTask;
        _flow.Deactivate();
        _inner.Release();
        return ValueTask.CompletedTask;
    }
}
